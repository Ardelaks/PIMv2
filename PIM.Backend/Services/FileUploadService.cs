using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;
using PIMExplorer.Models;

namespace PIMExplorer.Services;

public record UploadResult(bool Success, string Message, string? FilePath = null);
public record ArchiveRequest(string FilePath);

public class FileUploadService
{
    private readonly IConfiguration _configuration;
    private readonly FileSystemService _fileSystemService;
    private readonly IOracleConnectionFactory _oracleFactory;
    private readonly AmsiScanner _amsiScanner;
    private readonly ILogger<FileUploadService> _logger;

    // Strict whitelist of safe business extensions (without executable/macro formats)
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".docx", ".doc", ".xlsx", ".xls", ".csv",
        ".jpg", ".jpeg", ".png", ".webp", ".tif", ".tiff",
        ".txt", ".json"
    };

    public FileUploadService(
        IConfiguration configuration, 
        FileSystemService fileSystemService, 
        IOracleConnectionFactory oracleFactory,
        AmsiScanner amsiScanner,
        ILogger<FileUploadService> logger)
    {
        _configuration = configuration;
        _fileSystemService = fileSystemService;
        _oracleFactory = oracleFactory;
        _amsiScanner = amsiScanner;
        _logger = logger;
    }

    /// <summary>
    /// Fetches allowed file types from Oracle table SLZ where KLCZ = 'ZLNGRTWR'
    /// </summary>
    public List<string> GetAllowedFileTypes()
    {
        var connStr = _oracleFactory.GetConnectionString();
        var result = new List<string>();

        if (!string.IsNullOrWhiteSpace(connStr))
        {
            try
            {
                using var conn = new OracleConnection(connStr);
                conn.Open();

                string query = "SELECT NAZW FROM SLZ WHERE KLCZ = 'ZLNGRTWR'";
                using var cmd = new OracleCommand(query, conn);
                cmd.BindByName = true;
                using var reader = cmd.ExecuteReader();

                while (reader.Read())
                {
                    var val = reader["NAZW"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        result.Add(val.Trim());
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Błąd pobierania słownika typów załączników SLZ z bazy Oracle");
            }
        }

        if (result.Count == 0)
        {
            var env = _configuration["ASPNETCORE_ENVIRONMENT"];
            if (string.Equals(env, "Development", StringComparison.OrdinalIgnoreCase))
            {
                result.AddRange(new[] { "SPECYFIKACJA SK", "Karta Gwarancyjna", "Instrukcja Obsługi", "Certyfikat", "Deklaracja CE" });
            }
            else
            {
                _logger.LogError("Nie udało się pobrać słownika dozwolonych typów plików (SLZ) z bazy Oracle w środowisku produkcyjnym.");
            }
        }

        return result;
    }

    public int GetMaxFileSizeMB()
    {
        if (int.TryParse(_configuration["FileSystem:MaxFileSizeMB"], out int mb) && mb > 0)
        {
            return mb;
        }
        return 10;
    }

    private string? ResolveMpCmdRunPath()
    {
        var configuredPath = _configuration["Antivirus:ScannerPath"];
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
        {
            return configuredPath;
        }

        const string standardPath = @"C:\Program Files\Windows Defender\MpCmdRun.exe";
        if (File.Exists(standardPath))
        {
            return standardPath;
        }

        const string platformDir = @"C:\ProgramData\Microsoft\Windows Defender\Platform";
        if (Directory.Exists(platformDir))
        {
            var platformExe = Directory.EnumerateFiles(platformDir, "MpCmdRun.exe", SearchOption.AllDirectories)
                .OrderByDescending(f => f)
                .FirstOrDefault();
            if (!string.IsNullOrEmpty(platformExe) && File.Exists(platformExe))
            {
                return platformExe;
            }
        }

        return null;
    }

    private (bool Clean, string? ErrorMessage) ScanFileWithAntivirus(string tempFilePath, string fileName)
    {
        // 1. AMSI in-memory buffer scan (BE-5 / AMSI)
        try
        {
            byte[] fileBytes;
            using (var fs = new FileStream(tempFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                int bytesToRead = (int)Math.Min(fs.Length, 50 * 1024 * 1024);
                fileBytes = new byte[bytesToRead];
                int read = fs.Read(fileBytes, 0, bytesToRead);
                if (read < bytesToRead)
                {
                    Array.Resize(ref fileBytes, read);
                }
            }

            if (_amsiScanner.IsThreatDetected(fileBytes, fileName))
            {
                _logger.LogWarning("Zagrożenie złośliwym oprogramowaniem wykryte przez AMSI dla pliku: {FileName}", fileName);
                return (false, "Plik został odrzucony przez skaner antywirusowy serwera (wykryto zagrożenie).");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas weryfikacji AMSI dla pliku: {FileName}", fileName);
        }

        // 2. Windows Defender MpCmdRun.exe scan (BE-5 / Windows Defender)
        var scannerPath = ResolveMpCmdRunPath();
        if (string.IsNullOrEmpty(scannerPath))
        {
            _logger.LogWarning("Nie odnaleziono pliku MpCmdRun.exe na serwerze.");
            var isDev = string.Equals(_configuration["ASPNETCORE_ENVIRONMENT"], "Development", StringComparison.OrdinalIgnoreCase);
            if (isDev)
            {
                return (true, null);
            }
            return (false, "Skaner antywirusowy jest niedostępny na serwerze produkcyjnym.");
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = scannerPath,
                Arguments = $"-Scan -ScanType 3 -File \"{tempFilePath}\" -DisableRemediation",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null)
            {
                _logger.LogError("Nie udało się uruchomić procesu skanera MpCmdRun.exe.");
                return (false, "Błąd uruchomienia skanera antywirusowego serwera.");
            }

            // QA-BE-4 / S-07: Asynchroniczny odczyt strumieni przed WaitForExit(30000) zapobiegający zakleszczeniu na potokach
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();

            if (!proc.WaitForExit(30000))
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch (Exception killEx)
                {
                    _logger.LogWarning(killEx, "Błąd podczas próby zatrzymania wiszącego procesu skanera MpCmdRun.");
                }
                _logger.LogWarning("Skaner antywirusowy MpCmdRun przekroczył dopuszczalny czas wykonania (30s) dla pliku: {FileName}", fileName);
                return (false, "Skaner antywirusowy przekroczył dopuszczalny czas wykonania (30s).");
            }

            string stdout = stdoutTask.GetAwaiter().GetResult();
            string stderr = stderrTask.GetAwaiter().GetResult();

            if (proc.ExitCode == 0)
            {
                _logger.LogInformation("Skan Windows Defender zakończony sukcesem (plik czysty): {FileName}", fileName);
                return (true, null);
            }

            var isDev = string.Equals(_configuration["ASPNETCORE_ENVIRONMENT"], "Development", StringComparison.OrdinalIgnoreCase);
            if (isDev && (stdout.Contains("Product/Feature disabled") || stderr.Contains("Product/Feature disabled") || stdout.Contains("0x80004005")))
            {
                _logger.LogWarning("Skaner Windows Defender MpCmdRun jest wyłączony w lokalnym środowisku deweloperskim. Skan AMSI nie wykrył zagrożeń.");
                return (true, null);
            }

            _logger.LogWarning("Plik odrzucony przez Windows Defender. ExitCode={ExitCode}, StdOut={StdOut}, StdErr={StdErr}", proc.ExitCode, stdout, stderr);
            return (false, "Plik został odrzucony przez skaner antywirusowy serwera.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Wyjątek podczas uruchamiania skanera antywirusowego Windows Defender dla pliku: {FileName}", fileName);
            return (false, "Błąd wykonania skanu antywirusowego na serwerze.");
        }
    }

    /// <summary>
    /// Processes file upload with strict whitelist, path traversal protection, server-side role validation,
    /// quarantine isolation, antivirus scanning (Defender/AMSI), and archive history.
    /// </summary>
    public UploadResult ProcessFileUpload(IFormFile file, string targetPath, string fileType, AuthenticatedUser currentUser, int folderDepth)
    {
        if (currentUser == null || !string.Equals(currentUser.Role, "admin", StringComparison.OrdinalIgnoreCase))
        {
            return new UploadResult(false, "Brak uprawnień. Tylko Administrator może wgrywać pliki.");
        }

        if (file == null || file.Length == 0 || string.IsNullOrWhiteSpace(file.FileName))
        {
            return new UploadResult(false, "Brak pliku do przesłania.");
        }

        string safeFileName = Path.GetFileName(file.FileName);
        string ext = "";
        try
        {
            ext = Path.GetExtension(safeFileName) ?? "";
        }
        catch
        {
            ext = "";
        }

        if (string.IsNullOrEmpty(ext) || !AllowedExtensions.Contains(ext))
        {
            return new UploadResult(false, $"Niedozwolony format pliku '{ext}'. Dozwolone rozszerzenia biznesowe: PDF, DOCX, DOC, XLSX, XLS, CSV, JPG, PNG, WEBP, TIF, TXT, JSON.");
        }

        if (!ValidateFileSignature(file, ext))
        {
            return new UploadResult(false, $"Sygnatura binarna pliku (Magic Bytes) nie odpowiada deklarowanemu formatowi '{ext}'. Plik został odrzucony ze względów bezpieczeństwa.");
        }

        int maxMb = GetMaxFileSizeMB();
        long maxSizeBytes = maxMb * 1024L * 1024L;

        if (file.Length > maxSizeBytes)
        {
            double mb = file.Length / (1024.0 * 1024.0);
            return new UploadResult(false, $"Plik jest zbyt duży ({mb:F1} MB). Maksymalny dopuszczalny rozmiar to {maxMb} MB.");
        }

        // Validate that target directory is within RootPath and exists
        string validTargetPath;
        try
        {
            validTargetPath = _fileSystemService.ValidateAndResolvePath(targetPath, mustExist: true);
            if (!Directory.Exists(validTargetPath))
            {
                return new UploadResult(false, "Wskazana ścieżka docelowa nie jest katalogiem.");
            }
        }
        catch (UnauthorizedAccessException)
        {
            return new UploadResult(false, "Odmowa dostępu do wskazanego katalogu docelowego.");
        }
        catch (Exception ex)
        {
            var errId = Guid.NewGuid().ToString("N")[..8];
            _logger.LogError(ex, "Błąd walidacji katalogu docelowego. ErrorId={ErrorId}", errId);
            return new UploadResult(false, $"Błąd walidacji katalogu docelowego (kod: {errId}).");
        }

        // 1. Skan in-memory bufora przez AMSI przed zapisem na dysk (BE-5)
        try
        {
            using var memStream = file.OpenReadStream();
            int bytesToRead = (int)Math.Min(file.Length, 50 * 1024 * 1024);
            byte[] initialBytes = new byte[bytesToRead];
            int totalRead = 0;
            while (totalRead < bytesToRead)
            {
                int r = memStream.Read(initialBytes, totalRead, bytesToRead - totalRead);
                if (r <= 0) break;
                totalRead += r;
            }
            if (totalRead < bytesToRead)
            {
                Array.Resize(ref initialBytes, totalRead);
            }

            if (_amsiScanner.IsThreatDetected(initialBytes, safeFileName))
            {
                _logger.LogWarning("Zagrożenie złośliwym oprogramowaniem wykryte przez AMSI dla pliku: {FileName}", safeFileName);
                return new UploadResult(false, "Plik został odrzucony przez skaner antywirusowy serwera (wykryto zagrożenie).");
            }
        }
        catch (Exception amsiEx)
        {
            _logger.LogError(amsiEx, "Błąd podczas wstępnej weryfikacji AMSI dla pliku: {FileName}", safeFileName);
        }

        // 2. Zapis do izolowanego katalogu kwarantanny (%TEMP%\PIM_Quarantine) (BE-5)
        string quarantineDir = Path.Combine(Path.GetTempPath(), "PIM_Quarantine");
        try
        {
            if (!Directory.Exists(quarantineDir))
            {
                Directory.CreateDirectory(quarantineDir);
            }
        }
        catch (Exception ex)
        {
            var errId = Guid.NewGuid().ToString("N")[..8];
            _logger.LogError(ex, "Nie można utworzyć katalogu kwarantanny. ErrorId={ErrorId}", errId);
            return new UploadResult(false, $"Błąd serwera podczas przygotowywania kwarantanny (kod: {errId}).");
        }

        string tempFilePath = Path.Combine(quarantineDir, $"{Guid.NewGuid():N}.tmp");
        string newFilePath = string.Empty;

        try
        {
            using (var tempStream = new FileStream(tempFilePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.CopyTo(tempStream);
            }

            // 3. Synchroniczny skan antywirusowy Windows Defender / AMSI (BE-5)
            var (isClean, avError) = ScanFileWithAntivirus(tempFilePath, safeFileName);
            if (!isClean)
            {
                return new UploadResult(false, avError ?? "Plik został odrzucony przez skaner antywirusowy serwera.");
            }

            // 4. Przygotowanie docelowej nazwy i weryfikacja granic (L-6)
            var dirInfo = new DirectoryInfo(validTargetPath);
            string newFileName;
            bool isProductFolder = folderDepth >= 2;

            if (isProductFolder && !string.IsNullOrWhiteSpace(fileType))
            {
                string cleanType = SanitizeFileNamePart(fileType);
                string productCode = ExtractProductCode(dirInfo.Name);
                newFileName = $"{productCode}_{cleanType}{ext}";
            }
            else
            {
                newFileName = SanitizeFileNamePart(Path.GetFileNameWithoutExtension(safeFileName)) + ext;
            }

            string baseName = Path.GetFileNameWithoutExtension(newFileName);
            if (string.IsNullOrWhiteSpace(baseName))
            {
                return new UploadResult(false, "Nieprawidłowa nazwa pliku (pusta nazwa bazowa).");
            }

            newFilePath = Path.Combine(dirInfo.FullName, newFileName);
            string canonicalNewFilePath = Path.GetFullPath(newFilePath);
            if (!canonicalNewFilePath.StartsWith(dirInfo.FullName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return new UploadResult(false, "Wykryto nieprawidłową nazwę lub ścieżkę pliku (Path Traversal).");
            }

            string archiwumDir = Path.Combine(dirInfo.FullName, "ARCHIWUM");
            string stagingFilePath = Path.Combine(dirInfo.FullName, $"{Guid.NewGuid():N}.upload.tmp");

            // 4. Bezpieczny zapis z kwarantanny do pliku tymczasowego w katalogu docelowym (S-11)
            using (var sourceStream = new FileStream(tempFilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            using (var stagingStream = new FileStream(stagingFilePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                sourceStream.CopyTo(stagingStream);
            }

            try
            {
                string? archiveFullPath = null;

                // 5. Jeśli plik już istnieje, przenieś go do ARCHIWUM
                if (File.Exists(newFilePath))
                {
                    if (!Directory.Exists(archiwumDir))
                    {
                        Directory.CreateDirectory(archiwumDir);
                    }

                    var existingFileInfo = new FileInfo(newFilePath);
                    string oldNameWithoutExt = Path.GetFileNameWithoutExtension(existingFileInfo.Name);
                    string oldExt = existingFileInfo.Extension;
                    string dateStr = DateTime.Now.ToString("yyyy_MM_dd");

                    string archiveFileName = $"{oldNameWithoutExt}_{dateStr}_{currentUser.Nopr}{oldExt}";
                    archiveFullPath = Path.Combine(archiwumDir, archiveFileName);

                    int counter = 1;
                    while (File.Exists(archiveFullPath))
                    {
                        archiveFileName = $"{oldNameWithoutExt}_{dateStr}_{currentUser.Nopr}_{counter}{oldExt}";
                        archiveFullPath = Path.Combine(archiwumDir, archiveFileName);
                        counter++;
                    }

                    existingFileInfo.MoveTo(archiveFullPath);

                    // Podmiana atomowa: przeniesienie pliku ze staging do newFilePath (S-11)
                    try
                    {
                        File.Move(stagingFilePath, newFilePath);
                    }
                    catch
                    {
                        // Rollback w przypadku błędu podmiany - przywrócenie pliku z archiwum
                        try { File.Move(archiveFullPath, newFilePath); } catch { }
                        throw;
                    }

                    // QA-BE-6 / S-08, S-11: Zapis audytu w Oracle z rolą i NOPR dla nadpisania/archiwizacji
                    LogToOracle(newFilePath, archiveFullPath, currentUser.Nopr);
                }
                else
                {
                    // Nowy plik: atomowe przeniesienie ze staging do newFilePath
                    File.Move(stagingFilePath, newFilePath);

                    // QA-BE-6 / S-08, S-11: Zapis audytu w Oracle dla nowego uploadu
                    LogToOracle(newFilePath, "NOWY_PLIK", currentUser.Nopr);
                }
            }
            finally
            {
                try
                {
                    if (File.Exists(stagingFilePath))
                    {
                        File.Delete(stagingFilePath);
                    }
                }
                catch { }
            }

            _fileSystemService.ClearSearchCache();

            var rootPath = _fileSystemService.GetHardcodedRootPath();
            var relativeFilePath = _fileSystemService.FormatRelativePath(newFilePath, rootPath);

            return new UploadResult(true, $"Plik '{newFileName}' został pomyślnie dodany.", relativeFilePath);
        }
        catch (IOException ioEx) when (File.Exists(newFilePath))
        {
            var errId = Guid.NewGuid().ToString("N")[..8];
            _logger.LogError(ioEx, "Kolizja zapisu pliku: plik docelowy już istnieje. ErrorId={ErrorId}", errId);
            return new UploadResult(false, $"Plik o wskazanej nazwie już istnieje w katalogu docelowym (kod: {errId}).");
        }
        catch (Exception ex) when (ex.HResult == -2147024671 /* ERROR_VIRUS_INFECTED 0x800700E1 */ ||
                                   ex.Message.Contains("virus", StringComparison.OrdinalIgnoreCase) ||
                                   ex.Message.Contains("wirus", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning(ex, "Plik zablokowany przez ochronę antywirusową systemu. FileName={FileName}", safeFileName);
            return new UploadResult(false, "Plik został odrzucony przez skaner antywirusowy serwera (wykryto zagrożenie).");
        }
        catch (Exception ex)
        {
            var errId = Guid.NewGuid().ToString("N")[..8];
            _logger.LogError(ex, "Błąd podczas wgrywania pliku. ErrorId={ErrorId}", errId);
            return new UploadResult(false, $"Wystąpił błąd serwera podczas operacji na pliku. Kod: {errId}");
        }
        finally
        {
            // Zawsze posprzątaj plik z kwarantanny
            try
            {
                if (File.Exists(tempFilePath))
                {
                    File.Delete(tempFilePath);
                }
            }
            catch (Exception cleanupEx)
            {
                _logger.LogWarning(cleanupEx, "Nie udało się usunąć pliku kwarantanny: {TempPath}", tempFilePath);
            }
        }
    }

    /// <summary>
    /// Manually archives a selected file by moving it to Archiwum folder and renaming to NAZWA_YYYY_MM_DD_NOPR.ext
    /// </summary>
    public UploadResult ArchiveFile(string filePath, AuthenticatedUser currentUser)
    {
        if (currentUser == null || !string.Equals(currentUser.Role, "admin", StringComparison.OrdinalIgnoreCase))
        {
            return new UploadResult(false, "Brak uprawnień. Tylko Administrator może archiwizować pliki.");
        }

        string validFilePath;
        try
        {
            validFilePath = _fileSystemService.ValidateAndResolvePath(filePath, mustExist: true);
            if (!File.Exists(validFilePath))
            {
                return new UploadResult(false, "Wskazana ścieżka nie jest plikiem.");
            }
        }
        catch (UnauthorizedAccessException)
        {
            return new UploadResult(false, "Odmowa dostępu do wskazanego pliku.");
        }
        catch (Exception ex)
        {
            var errId = Guid.NewGuid().ToString("N")[..8];
            _logger.LogError(ex, "Błąd walidacji pliku do archiwizacji. ErrorId={ErrorId}", errId);
            return new UploadResult(false, $"Błąd walidacji pliku (kod: {errId}).");
        }

        try
        {
            var fileInfo = new FileInfo(validFilePath);
            var parentDir = fileInfo.Directory;

            if (parentDir == null)
            {
                return new UploadResult(false, "Nie można ustalić katalogu nadrzędnego.");
            }

            string archiwumDir = Path.Combine(parentDir.FullName, "ARCHIWUM");
            if (!Directory.Exists(archiwumDir))
            {
                Directory.CreateDirectory(archiwumDir);
            }

            string nameWithoutExt = Path.GetFileNameWithoutExtension(fileInfo.Name);
            string ext = fileInfo.Extension;
            string dateStr = DateTime.Now.ToString("yyyy_MM_dd");

            // Format: NAZWA_PLIKU_YYYY_MM_DD_NOPR.ext
            string archiveFileName = $"{nameWithoutExt}_{dateStr}_{currentUser.Nopr}{ext}";
            string archiveFullPath = Path.Combine(archiwumDir, archiveFileName);

            int counter = 1;
            while (File.Exists(archiveFullPath))
            {
                archiveFileName = $"{nameWithoutExt}_{dateStr}_{currentUser.Nopr}_{counter}{ext}";
                archiveFullPath = Path.Combine(archiwumDir, archiveFileName);
                counter++;
            }

            string oldFullPath = fileInfo.FullName;

            // Move file to Archiwum
            fileInfo.MoveTo(archiveFullPath);

            // Log entry to Oracle PIM_TEST_LOG
            LogToOracle(oldFullPath, archiveFullPath, currentUser.Nopr);

            _fileSystemService.ClearSearchCache();

            var rootPath = _fileSystemService.GetHardcodedRootPath();
            var relativeArchivePath = _fileSystemService.FormatRelativePath(archiveFullPath, rootPath);

            return new UploadResult(true, $"Plik '{fileInfo.Name}' został pomyślnie zarchiwizowany jako '{archiveFileName}'.", relativeArchivePath);
        }
        catch (Exception ex)
        {
            var errId = Guid.NewGuid().ToString("N")[..8];
            _logger.LogError(ex, "Błąd podczas archiwizacji pliku. ErrorId={ErrorId}", errId);
            return new UploadResult(false, $"Wystąpił błąd serwera podczas archiwizacji pliku. Kod: {errId}");
        }
    }

    private static bool ValidateFileSignature(IFormFile file, string ext)
    {
        try
        {
            using var stream = file.OpenReadStream();
            byte[] header = new byte[16];
            int read = stream.Read(header, 0, header.Length);
            if (read < 12) return false;

            ext = ext.ToLowerInvariant();
            switch (ext)
            {
                case ".pdf":
                    // %PDF
                    return header[0] == 0x25 && header[1] == 0x50 && header[2] == 0x44 && header[3] == 0x46;

                case ".png":
                    return read >= 8 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47 &&
                           header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A;

                case ".jpg":
                case ".jpeg":
                    return header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;

                case ".docx":
                case ".xlsx":
                    // ZIP format: PK\x03\x04
                    return header[0] == 0x50 && header[1] == 0x4B && header[2] == 0x03 && header[3] == 0x04;

                case ".doc":
                case ".xls":
                    // OLE CFBF: D0 CF 11 E0 A1 B1 1A E1
                    return read >= 8 && header[0] == 0xD0 && header[1] == 0xCF && header[2] == 0x11 && header[3] == 0xE0;

                case ".webp":
                    // RIFF....WEBP
                    return read >= 12 && header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46 &&
                           header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50;

                case ".tif":
                case ".tiff":
                    return (header[0] == 0x49 && header[1] == 0x49 && header[2] == 0x2A && header[3] == 0x00) ||
                           (header[0] == 0x4D && header[1] == 0x4D && header[2] == 0x00 && header[3] == 0x2A);

                case ".txt":
                case ".csv":
                case ".json":
                    // Text format: check that header contains no binary null bytes
                    for (int i = 0; i < read; i++)
                    {
                        if (header[i] == 0x00) return false;
                    }
                    return true;

                default:
                    return false;
            }
        }
        catch
        {
            return false;
        }
    }

    private static string SanitizeFileNamePart(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;

        var invalidChars = Path.GetInvalidFileNameChars();
        var chars = input.Trim().Where(c => !invalidChars.Contains(c) && c != '/' && c != '\\' && c != ':').ToArray();
        string clean = new string(chars).Trim();
        return clean.Replace("..", "");
    }

    private string ExtractProductCode(string folderName)
    {
        if (string.IsNullOrWhiteSpace(folderName)) return string.Empty;
        int idx = folderName.IndexOf('_');
        if (idx > 0)
        {
            return folderName.Substring(0, idx).Trim();
        }
        return folderName.Trim();
    }

    private void LogToOracle(string pathC, string pathA, long nprc)
    {
        var connStr = _oracleFactory.GetConnectionString();
        if (string.IsNullOrWhiteSpace(connStr))
        {
            _logger.LogError("AUDIT FAILURE: Brak skonfigurowanego połączenia z bazą Oracle. Zdarzenie uploadu nie zostało zapisane w PIM_TEST_LOG! PATH_C={PathC}, PATH_A={PathA}, NPRC={Nprc}", pathC, pathA, nprc);
            return;
        }

        try
        {
            using var conn = new OracleConnection(connStr);
            conn.Open();

            var auditTable = _configuration["OracleDb:AuditTable"] ?? "PIM_TEST_LOG";
            // Sanitize audit table name (alphanumeric and underscores only to prevent injection)
            if (!System.Text.RegularExpressions.Regex.IsMatch(auditTable, @"^[A-Za-z0-9_]+$"))
            {
                auditTable = "PIM_TEST_LOG";
            }

            string query = $"INSERT INTO {auditTable}(DATA, PATH_C, PATH_A, NPRC) VALUES (SYSDATE, :path_c, :path_a, :nprc)";
            using var cmd = new OracleCommand(query, conn);
            cmd.BindByName = true;
            cmd.Parameters.Add(new OracleParameter("path_c", OracleDbType.Varchar2, pathC, ParameterDirection.Input));
            cmd.Parameters.Add(new OracleParameter("path_a", OracleDbType.Varchar2, pathA, ParameterDirection.Input));
            cmd.Parameters.Add(new OracleParameter("nprc", OracleDbType.Int64, nprc, ParameterDirection.Input));

            cmd.ExecuteNonQuery();
            _logger.LogInformation("Zapisano wpis audytowy w tabeli Oracle {AuditTable}: PATH_C={PathC}, PATH_A={PathA}, NPRC={Nprc}", auditTable, pathC, pathA, nprc);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas zapisu do Oracle PIM_TEST_LOG: PATH_C={PathC}, PATH_A={PathA}, NPRC={Nprc}", pathC, pathA, nprc);
        }
    }
}
