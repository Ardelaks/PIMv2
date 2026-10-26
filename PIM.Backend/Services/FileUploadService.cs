using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Oracle.ManagedDataAccess.Client;

namespace PIMExplorer.Services;

public record UploadResult(bool Success, string Message, string? FilePath = null);
public record ArchiveRequest(string FilePath);

public class FileUploadService
{
    private readonly IConfiguration _configuration;
    private readonly FileSystemService _fileSystemService;
    private readonly IOracleConnectionFactory _oracleFactory;
    private readonly ILogger<FileUploadService> _logger;

    // Strict whitelist of safe business extensions
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".docx", ".doc", ".xlsx", ".xls", ".xlsm", ".csv",
        ".jpg", ".jpeg", ".png", ".webp", ".tif", ".tiff",
        ".txt", ".json"
    };

    public FileUploadService(
        IConfiguration configuration, 
        FileSystemService fileSystemService, 
        IOracleConnectionFactory oracleFactory,
        ILogger<FileUploadService> logger)
    {
        _configuration = configuration;
        _fileSystemService = fileSystemService;
        _oracleFactory = oracleFactory;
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

    /// <summary>
    /// Processes file upload with strict whitelist, path traversal protection, server-side role validation, and archive history.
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
            return new UploadResult(false, $"Niedozwolony format pliku '{ext}'. Dozwolone rozszerzenia: PDF, DOCX, DOC, XLSX, XLS, CSV, JPG, PNG, WEBP, TIF, TXT, JSON.");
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
        catch (Exception ex)
        {
            return new UploadResult(false, $"Błąd walidacji katalogu docelowego: {ex.Message}");
        }

        try
        {
            var dirInfo = new DirectoryInfo(validTargetPath);
            string newFileName;

            bool isProductFolder = folderDepth >= 2;

            if (isProductFolder && !string.IsNullOrWhiteSpace(fileType))
            {
                // Sanitize fileType: strip invalid chars and separators
                string cleanType = SanitizeFileNamePart(fileType);
                string productCode = ExtractProductCode(dirInfo.Name);
                newFileName = $"{productCode}_{cleanType}{ext}";
            }
            else
            {
                // Supplier folder: keep sanitized safe filename
                newFileName = SanitizeFileNamePart(Path.GetFileNameWithoutExtension(safeFileName)) + ext;
            }

            string newFilePath = Path.Combine(dirInfo.FullName, newFileName);

            // Double check that newFilePath does not escape dirInfo.FullName
            string canonicalNewFilePath = Path.GetFullPath(newFilePath);
            if (!canonicalNewFilePath.StartsWith(dirInfo.FullName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                !canonicalNewFilePath.Equals(newFilePath, StringComparison.OrdinalIgnoreCase))
            {
                return new UploadResult(false, "Wykryto nieprawidłową nazwę pliku.");
            }

            string archiwumDir = Path.Combine(dirInfo.FullName, "ARCHIWUM");

            // Check if active file already exists in target folder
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

                // Target filename in Archiwum: NAZWA_YYYY_MM_DD_NOPR.ext
                string archiveFileName = $"{oldNameWithoutExt}_{dateStr}_{currentUser.Nopr}{oldExt}";
                string archiveFullPath = Path.Combine(archiwumDir, archiveFileName);

                int counter = 1;
                while (File.Exists(archiveFullPath))
                {
                    archiveFileName = $"{oldNameWithoutExt}_{dateStr}_{currentUser.Nopr}_{counter}{oldExt}";
                    archiveFullPath = Path.Combine(archiwumDir, archiveFileName);
                    counter++;
                }

                string oldFullPath = existingFileInfo.FullName;

                // Move existing file to Archiwum
                existingFileInfo.MoveTo(archiveFullPath);

                // Log move to Oracle PIM_TEST_LOG with authenticated NOPR
                LogToOracle(oldFullPath, archiveFullPath, currentUser.Nopr);
            }

            // Save newly uploaded file
            using (var stream = new FileStream(newFilePath, FileMode.Create))
            {
                file.CopyTo(stream);
            }

            _fileSystemService.ClearSearchCache();

            return new UploadResult(true, $"Plik '{newFileName}' został pomyślnie dodany.", newFilePath);
        }
        catch (Exception ex)
        {
            return new UploadResult(false, $"Błąd podczas wgrywania pliku: {ex.Message}");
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
        catch (Exception ex)
        {
            return new UploadResult(false, $"Błąd walidacji pliku: {ex.Message}");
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

            return new UploadResult(true, $"Plik '{fileInfo.Name}' został pomyślnie zarchiwizowany jako '{archiveFileName}'.", archiveFullPath);
        }
        catch (Exception ex)
        {
            return new UploadResult(false, $"Błąd podczas archiwizacji pliku: {ex.Message}");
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
                case ".xlsm":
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
            cmd.Parameters.Add(new OracleParameter("path_c", pathC));
            cmd.Parameters.Add(new OracleParameter("path_a", pathA));
            cmd.Parameters.Add(new OracleParameter("nprc", nprc));

            cmd.ExecuteNonQuery();
            _logger.LogInformation("Zapisano wpis audytowy w tabeli Oracle {AuditTable}: PATH_C={PathC}, PATH_A={PathA}, NPRC={Nprc}", auditTable, pathC, pathA, nprc);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas zapisu do Oracle PIM_TEST_LOG: PATH_C={PathC}, PATH_A={PathA}, NPRC={Nprc}", pathC, pathA, nprc);
        }
    }
}
