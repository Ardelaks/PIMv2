using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;
using PIMExplorer.Models;

namespace PIMExplorer.Services;

public class FileSystemService
{
    private readonly FileExtensionContentTypeProvider _contentTypeProvider = new();
    private readonly IConfiguration _configuration;
    private readonly IOracleConnectionFactory _oracleFactory;
    private readonly IMemoryCache _cache;
    private readonly ILogger<FileSystemService> _logger;
    private readonly IHostEnvironment? _env;
    private static int _cacheVersion = 0;

    public void ClearSearchCache()
    {
        Interlocked.Increment(ref _cacheVersion);
    }

    public FileSystemService(
        IConfiguration configuration,
        IOracleConnectionFactory oracleFactory,
        IMemoryCache cache,
        ILogger<FileSystemService> logger,
        IHostEnvironment? env = null)
    {
        _configuration = configuration;
        _oracleFactory = oracleFactory;
        _cache = cache;
        _logger = logger;
        _env = env;
    }

    private bool IsDevelopmentEnvironment()
    {
        if (_env != null)
        {
            return _env.IsDevelopment();
        }
        var envVal = _configuration["ASPNETCORE_ENVIRONMENT"];
        if (string.IsNullOrWhiteSpace(envVal))
        {
            return true; // Domyślnie w testach jednostkowych bez skonfigurowanego środowiska
        }
        return string.Equals(envVal, "Development", StringComparison.OrdinalIgnoreCase);
    }

    public string GetHardcodedRootPath()
    {
        var configuredPath = _configuration["FileSystem:RootPath"];
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            return configuredPath;
        }
        throw new InvalidOperationException("Krytyczny błąd konfiguracji: Brak zdefiniowanej ścieżki głównej zasobów 'FileSystem:RootPath' w konfiguracji serwera.");
    }

    /// <summary>
    /// Strict path canonicalization and boundary verification ensuring requested path cannot escape RootPath.
    /// Resolves symlinks/junctions (F-17) and throws UnauthorizedAccessException if path traversal attempt is detected.
    /// </summary>
    public string ValidateAndResolvePath(string? requestedPath, bool mustExist = false)
    {
        var rawRoot = GetHardcodedRootPath();
        var fullRoot = Path.GetFullPath(rawRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (string.IsNullOrWhiteSpace(requestedPath) || requestedPath == "\\" || requestedPath == "/")
        {
            return fullRoot;
        }

        // QA-BE-3 / S-03: Blokada Alternate Data Streams (NTFS ADS) - bezwzględne odrzucenie znaku dwukropka w części ścieżki
        if (Path.IsPathRooted(requestedPath) && requestedPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
        {
            var relPortion = requestedPath.Substring(fullRoot.Length);
            if (relPortion.Contains(':'))
            {
                throw new ArgumentException("Ścieżka zawiera niedozwolony znak dwukropka (blokada NTFS Alternate Data Streams).", nameof(requestedPath));
            }
        }
        else
        {
            if (requestedPath.Contains(':'))
            {
                throw new ArgumentException("Ścieżka zawiera niedozwolony znak dwukropka (blokada NTFS Alternate Data Streams).", nameof(requestedPath));
            }
        }

        string fullRequested;
        try
        {
            if (Path.IsPathRooted(requestedPath) && requestedPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            {
                fullRequested = Path.GetFullPath(requestedPath);
            }
            else
            {
                var cleanRel = requestedPath.TrimStart('\\', '/');
                fullRequested = Path.GetFullPath(Path.Combine(fullRoot, cleanRel));
            }
        }
        catch (Exception ex)
        {
            throw new ArgumentException("Nieprawidłowa ścieżka zasobu.", nameof(requestedPath), ex);
        }

        fullRequested = fullRequested.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        // Rozwiązanie punktów ponownej analizy (reparse points / symlinks / junctions) (F-17)
        string resolved = fullRequested;
        try
        {
            if (File.Exists(fullRequested))
            {
                resolved = File.ResolveLinkTarget(fullRequested, returnFinalTarget: true)?.FullName ?? fullRequested;
            }
            else if (Directory.Exists(fullRequested))
            {
                resolved = Directory.ResolveLinkTarget(fullRequested, returnFinalTarget: true)?.FullName ?? fullRequested;
            }
            else
            {
                var parent = Path.GetDirectoryName(fullRequested);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                {
                    var resolvedParent = Directory.ResolveLinkTarget(parent, returnFinalTarget: true)?.FullName ?? parent;
                    resolved = Path.Combine(resolvedParent, Path.GetFileName(fullRequested));
                }
            }
        }
        catch
        {
            // Ignorujemy błędy rozwiązywania linku w przypadku braku uprawnień
        }

        resolved = Path.GetFullPath(resolved).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        bool isWithinRoot = string.Equals(resolved, fullRoot, StringComparison.OrdinalIgnoreCase) ||
                            resolved.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        if (!isWithinRoot)
        {
            throw new UnauthorizedAccessException("Odmowa dostępu: Próba wyjścia poza dozwolony katalog główny zasobów (Path Traversal / Symbolic Link).");
        }

        // QA-BE-2 / S-02: Weryfikacja pośrednich segmentów ścieżki pod kątem Reparse Points (junction/symlink)
        string relativePortion = resolved.Length > fullRoot.Length
            ? resolved.Substring(fullRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : string.Empty;

        if (!string.IsNullOrEmpty(relativePortion))
        {
            var segments = relativePortion.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
            string currentCheckPath = fullRoot;

            foreach (var segment in segments)
            {
                currentCheckPath = Path.Combine(currentCheckPath, segment);

                try
                {
                    if (Directory.Exists(currentCheckPath))
                    {
                        var di = new DirectoryInfo(currentCheckPath);
                        if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                        {
                            var linkTarget = Directory.ResolveLinkTarget(currentCheckPath, returnFinalTarget: true);
                            if (linkTarget != null)
                            {
                                string targetFull = Path.GetFullPath(linkTarget.FullName).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                                bool targetWithinRoot = string.Equals(targetFull, fullRoot, StringComparison.OrdinalIgnoreCase) ||
                                                        targetFull.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

                                if (!targetWithinRoot)
                                {
                                    throw new UnauthorizedAccessException("Odmowa dostępu: Wykryto nieautoryzowany punkt ponownej analizy (ReparsePoint) wyprowadzający poza zasób bazowy.");
                                }
                            }
                        }
                    }
                    else if (File.Exists(currentCheckPath))
                    {
                        var fi = new FileInfo(currentCheckPath);
                        if ((fi.Attributes & FileAttributes.ReparsePoint) != 0)
                        {
                            var linkTarget = File.ResolveLinkTarget(currentCheckPath, returnFinalTarget: true);
                            if (linkTarget != null)
                            {
                                string targetFull = Path.GetFullPath(linkTarget.FullName).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                                bool targetWithinRoot = string.Equals(targetFull, fullRoot, StringComparison.OrdinalIgnoreCase) ||
                                                        targetFull.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

                                if (!targetWithinRoot)
                                {
                                    throw new UnauthorizedAccessException("Odmowa dostępu: Wykryto nieautoryzowany punkt ponownej analizy (ReparsePoint) wyprowadzający poza zasób bazowy.");
                                }
                            }
                        }
                    }
                }
                catch (UnauthorizedAccessException)
                {
                    throw;
                }
                catch
                {
                    // Ignorujemy inne błędy IO
                }
            }
        }

        if (mustExist && !File.Exists(resolved) && !Directory.Exists(resolved))
        {
            throw new FileNotFoundException("Wskazany plik lub katalog nie istnieje.", resolved);
        }

        return resolved;
    }

    /// <summary>
    /// Enforces BFLA visibility rules on the server (BE-3 / M-2):
    /// - Admin: full visibility
    /// - User: cannot access any path containing an "ARCHIWUM" segment (or short-name ~ bypass)
    /// - User: cannot access loose files located at Root (depth 0) or Producer level (depth 1)
    /// </summary>
    public void EnsureVisibleTo(string resolvedPath, AuthenticatedUser? user)
    {
        if (user != null && string.Equals(user.Role, "admin", StringComparison.OrdinalIgnoreCase))
        {
            return; // Admin has full visibility
        }

        var rootPath = GetHardcodedRootPath();
        var rel = FormatRelativePath(resolvedPath, rootPath).Trim('\\', '/');
        var segments = rel.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);

        // Segment inspection for ARCHIWUM or 8.3 short-name bypass (e.g. ARCHIW~1) or ADS (QA-BE-3)
        foreach (var seg in segments)
        {
            var cleanSeg = seg.Trim().TrimEnd('.', ' ');
            int colonIdx = cleanSeg.IndexOf(':');
            if (colonIdx >= 0)
            {
                cleanSeg = cleanSeg.Substring(0, colonIdx);
            }

            if (cleanSeg.Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase) ||
                seg.Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase) ||
                seg.Contains('~') ||
                seg.Contains(':'))
            {
                throw new UnauthorizedAccessException("Odmowa dostępu: Katalog ARCHIWUM jest dostępny wyłącznie dla Administratora.");
            }
        }

        // Loose files at root (depth 0, i.e. 1 segment) or producer level (depth 1, i.e. 2 segments)
        bool isFile = File.Exists(resolvedPath) || (!Directory.Exists(resolvedPath) && Path.HasExtension(resolvedPath));
        if (isFile && segments.Length <= 2)
        {
            throw new UnauthorizedAccessException("Odmowa dostępu: Pliki luźne w katalogu głównym i folderach producentów są widoczne tylko dla Administratora.");
        }
    }

    public string FormatRelativePath(string fullPath, string rootPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || string.IsNullOrWhiteSpace(rootPath))
            return "\\";

        try
        {
            var normFull = Path.GetFullPath(fullPath).TrimEnd('\\', '/');
            var normRoot = Path.GetFullPath(rootPath).TrimEnd('\\', '/');

            if (string.Equals(normFull, normRoot, StringComparison.OrdinalIgnoreCase))
                return "\\";

            if (normFull.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
            {
                var relative = normFull.Substring(normRoot.Length).TrimStart('\\', '/');
                return "\\" + relative;
            }
        }
        catch { }

        return fullPath;
    }

    public DirectoryListResult GetDirectoryContents(string? requestedPath, AuthenticatedUser? user = null)
    {
        var currentPath = ValidateAndResolvePath(requestedPath);
        EnsureVisibleTo(currentPath, user);
        var rootPath = GetHardcodedRootPath();

        var userRole = user != null && string.Equals(user.Role, "admin", StringComparison.OrdinalIgnoreCase) ? "admin" : "user";
        var cacheKey = $"v{_cacheVersion}_dir_{userRole}_{currentPath.ToLowerInvariant()}";
        if (_cache.TryGetValue(cacheKey, out DirectoryListResult? cached) && cached != null)
        {
            return cached;
        }

        var relCurrent = FormatRelativePath(currentPath, rootPath);
        string? parentPath = null;
        string? relParent = null;

        // BE-NAV-PARENT-1: Gwarancja obliczania ParentPath dla ścieżek nieistniejących lub pustych
        if (!Directory.Exists(currentPath))
        {
            if (!string.Equals(currentPath.TrimEnd('\\', '/'), rootPath.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            {
                var parentDir = Directory.GetParent(currentPath)?.FullName ?? rootPath;
                if (!parentDir.StartsWith(rootPath, StringComparison.OrdinalIgnoreCase))
                {
                    parentDir = rootPath;
                }
                parentPath = parentDir;
                relParent = FormatRelativePath(parentPath, rootPath);
            }

            return new DirectoryListResult(
                CurrentPath: relCurrent,
                RelativePath: relCurrent,
                ParentPath: relParent,          // ZAWSZE zwracamy relatywną ścieżkę do katalogu nadrzędnego!
                RelativeParentPath: relParent,  // ZAWSZE zwracamy relatywną ścieżkę do katalogu nadrzędnego!
                Items: new List<FileItemDto>(),
                TotalFiles: 0,
                TotalDirectories: 0,
                TotalSizeFormatted: "0 B (Brak zawartości lub folder nie istnieje)"
            );
        }

        var dirInfo = new DirectoryInfo(currentPath);

        if (!string.Equals(currentPath.TrimEnd('\\', '/'), rootPath.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
        {
            parentPath = dirInfo.Parent?.FullName;
            if (parentPath != null && !parentPath.StartsWith(rootPath, StringComparison.OrdinalIgnoreCase))
            {
                parentPath = rootPath;
            }
            if (parentPath != null)
            {
                relParent = FormatRelativePath(parentPath, rootPath);
            }
        }

        var items = new List<FileItemDto>();
        long totalSizeBytes = 0;
        int dirCount = 0;
        int fileCount = 0;

        try
        {
            foreach (var dir in dirInfo.EnumerateDirectories())
            {
                try
                {
                    var relDirPath = FormatRelativePath(dir.FullName, rootPath);
                    items.Add(new FileItemDto(
                        Name: dir.Name,
                        Path: relDirPath, // Masking physical UNC path (BE-7)
                        RelativePath: relDirPath,
                        IsDirectory: true,
                        Extension: "",
                        SizeBytes: null,
                        FormattedSize: "<DIR>",
                        DateModified: dir.LastWriteTime,
                        DateCreated: dir.CreationTime,
                        IsHidden: (dir.Attributes & FileAttributes.Hidden) != 0
                    ));
                    dirCount++;
                }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (UnauthorizedAccessException) { }

        try
        {
            foreach (var file in dirInfo.EnumerateFiles())
            {
                try
                {
                    totalSizeBytes += file.Length;
                    fileCount++;
                    var relFilePath = FormatRelativePath(file.FullName, rootPath);
                    items.Add(new FileItemDto(
                        Name: file.Name,
                        Path: relFilePath, // Masking physical UNC path (BE-7)
                        RelativePath: relFilePath,
                        IsDirectory: false,
                        Extension: file.Extension.TrimStart('.').ToLowerInvariant(),
                        SizeBytes: file.Length,
                        FormattedSize: FormatFileSize(file.Length),
                        DateModified: file.LastWriteTime,
                        DateCreated: file.CreationTime,
                        IsHidden: (file.Attributes & FileAttributes.Hidden) != 0
                    ));
                }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (UnauthorizedAccessException) { }

        var filteredItems = items;
        if (user == null || !string.Equals(user.Role, "admin", StringComparison.OrdinalIgnoreCase))
        {
            filteredItems = items.Where(i =>
            {
                var rel = i.RelativePath.Trim('\\', '/');
                var segments = rel.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                if (segments.Any(s =>
                {
                    var cleanSeg = s.Trim().TrimEnd('.', ' ');
                    int colonIdx = cleanSeg.IndexOf(':');
                    if (colonIdx >= 0) cleanSeg = cleanSeg.Substring(0, colonIdx);
                    return cleanSeg.Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase) ||
                           s.Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase) ||
                           s.Contains('~') ||
                           s.Contains(':');
                }))
                    return false;
                if (!i.IsDirectory && segments.Length <= 2)
                    return false;
                return true;
            }).ToList();
        }

        var sortedItems = filteredItems
            .OrderByDescending(i => i.IsDirectory)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var result = new DirectoryListResult(
            CurrentPath: relCurrent,
            RelativePath: relCurrent,
            ParentPath: relParent,
            RelativeParentPath: relParent,
            Items: sortedItems,
            TotalFiles: sortedItems.Count(i => !i.IsDirectory),
            TotalDirectories: sortedItems.Count(i => i.IsDirectory),
            TotalSizeFormatted: FormatFileSize(sortedItems.Where(i => !i.IsDirectory).Sum(i => i.SizeBytes ?? 0))
        );

        _cache.Set(cacheKey, result, new MemoryCacheEntryOptions
        {
            Size = 1,
            AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30)
        });
        return result;
    }

    private void FastSearchDirectory(DirectoryInfo dir, string searchPattern, string cleanQuery, string rootPath, ConcurrentBag<FileItemDto> items, int maxResults, int currentDepth, int maxDepth = 10)
    {
        if (items.Count >= maxResults || currentDepth > maxDepth) return;

        // Canonical root anchor verification (BE-SEARCH-1 / S-01)
        var canonicalRoot = Path.GetFullPath(rootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        // Skip junctions / symlinks to prevent loops
        if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) return;

        // Skip if directory escapes canonical root
        if (!dir.FullName.StartsWith(canonicalRoot, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(dir.FullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), canonicalRoot.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string dirCleanName = dir.Name.Trim().TrimEnd('.', ' ');
        int dirColonIdx = dirCleanName.IndexOf(':');
        if (dirColonIdx >= 0) dirCleanName = dirCleanName.Substring(0, dirColonIdx);

        if (dirCleanName.Equals("Archiwum", StringComparison.OrdinalIgnoreCase) ||
            dir.Name.Equals("Archiwum", StringComparison.OrdinalIgnoreCase) ||
            dir.Name.Contains('~') ||
            dir.Name.Contains(':'))
        {
            return;
        }

        try
        {
            foreach (var fsi in dir.EnumerateFileSystemInfos(searchPattern, new EnumerationOptions { IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive }))
            {
                if (items.Count >= maxResults) return;

                // Bezwzględne pominięcie każdego wpisu leżącego poza canonicalRoot (BE-SEARCH-1 / S-01)
                if (!fsi.FullName.StartsWith(canonicalRoot, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (fsi is DirectoryInfo subDir)
                {
                    if (!subDir.Name.Equals("Archiwum", StringComparison.OrdinalIgnoreCase) &&
                        !subDir.Name.Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase) &&
                        !subDir.Name.Contains('~'))
                    {
                        var relDirPath = FormatRelativePath(subDir.FullName, rootPath);
                        items.Add(new FileItemDto(
                            Name: subDir.Name,
                            Path: relDirPath, // Masking physical UNC path (BE-7)
                            RelativePath: relDirPath,
                            IsDirectory: true,
                            Extension: "",
                            SizeBytes: null,
                            FormattedSize: "<DIR>",
                            DateModified: subDir.LastWriteTime,
                            DateCreated: subDir.CreationTime,
                            IsHidden: (subDir.Attributes & FileAttributes.Hidden) != 0
                        ));
                    }
                }
                else if (fsi is FileInfo file)
                {
                    var relFilePath = FormatRelativePath(file.FullName, rootPath);
                    items.Add(new FileItemDto(
                        Name: file.Name,
                        Path: relFilePath, // Masking physical UNC path (BE-7)
                        RelativePath: relFilePath,
                        IsDirectory: false,
                        Extension: file.Extension.TrimStart('.').ToLowerInvariant(),
                        SizeBytes: file.Length,
                        FormattedSize: FormatFileSize(file.Length),
                        DateModified: file.LastWriteTime,
                        DateCreated: file.CreationTime,
                        IsHidden: (file.Attributes & FileAttributes.Hidden) != 0
                    ));
                }
            }

            foreach (var subDir in dir.EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true }))
            {
                if (items.Count >= maxResults) return;

                if ((subDir.Attributes & FileAttributes.ReparsePoint) != 0) continue;

                if (!subDir.FullName.StartsWith(canonicalRoot, StringComparison.OrdinalIgnoreCase)) continue;

                if (!subDir.Name.Equals("Archiwum", StringComparison.OrdinalIgnoreCase) &&
                    !subDir.Name.Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase) &&
                    !subDir.Name.Contains('~'))
                {
                    FastSearchDirectory(subDir, searchPattern, cleanQuery, rootPath, items, maxResults, currentDepth + 1, maxDepth);
                }
            }
        }
        catch { }
    }

    public DirectoryListResult SearchSubdirectories(string? startPath, string query, AuthenticatedUser? user = null, int maxResults = 500)
    {
        var currentPath = ValidateAndResolvePath(startPath);
        EnsureVisibleTo(currentPath, user);
        var rootPath = GetHardcodedRootPath();
        if (!Directory.Exists(currentPath)) return GetDirectoryContents(startPath, user);

        maxResults = Math.Clamp(maxResults, 1, 1000);

        if (string.IsNullOrWhiteSpace(query))
        {
            return GetDirectoryContents(startPath, user);
        }

        // Blokada Path Traversal w parametrze wyszukiwania (BE-SEARCH-1 / S-01)
        if (query.Contains('\\') || query.Contains('/') || query.Contains(':') || query.Contains("..") || query.Contains('\0') ||
            query.IndexOfAny(Path.GetInvalidFileNameChars().Where(c => c != '*' && c != '?').ToArray()) >= 0)
        {
            throw new ArgumentException("Nieprawidłowy parametr wyszukiwania (query zawiera niedozwolone znaki lub sekwencję traversalu).", nameof(query));
        }

        var cleanQuery = query.Trim();
        if (cleanQuery.Length > 128)
        {
            cleanQuery = cleanQuery[..128];
        }

        // Odrzucenie zapytań złożonych wyłącznie ze znaków wieloznacznych (F-11)
        if (cleanQuery.All(c => c == '*' || c == '?' || char.IsWhiteSpace(c)))
        {
            return GetDirectoryContents(startPath, user);
        }

        var userRole = user != null && string.Equals(user.Role, "admin", StringComparison.OrdinalIgnoreCase) ? "admin" : "user";
        var cacheKey = $"v{_cacheVersion}_search_{userRole}_{currentPath.ToLowerInvariant()}||{cleanQuery.ToLowerInvariant()}_lim{maxResults}";

        if (_cache.TryGetValue(cacheKey, out DirectoryListResult? cached) && cached != null)
        {
            return cached;
        }

        var items = new ConcurrentBag<FileItemDto>();
        var searchPattern = $"*{cleanQuery}*";
        var rootInfo = new DirectoryInfo(currentPath);
        var canonicalRoot = Path.GetFullPath(rootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        try
        {
            // QA-BE-9 / Q-08: Skanowanie plików leżących bezpośrednio w katalogu startowym rootInfo
            foreach (var file in rootInfo.EnumerateFiles(searchPattern, new EnumerationOptions { IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive }))
            {
                if (items.Count >= maxResults) break;

                if (!file.FullName.StartsWith(canonicalRoot, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var relFilePath = FormatRelativePath(file.FullName, rootPath);
                items.Add(new FileItemDto(
                    Name: file.Name,
                    Path: relFilePath, // Masking physical UNC path (BE-7)
                    RelativePath: relFilePath,
                    IsDirectory: false,
                    Extension: file.Extension.TrimStart('.').ToLowerInvariant(),
                    SizeBytes: file.Length,
                    FormattedSize: FormatFileSize(file.Length),
                    DateModified: file.LastWriteTime,
                    DateCreated: file.CreationTime,
                    IsHidden: (file.Attributes & FileAttributes.Hidden) != 0
                ));
            }

            var subDirs = rootInfo.EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true })
                .Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0 && d.FullName.StartsWith(canonicalRoot, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (subDirs.Count > 0 && items.Count < maxResults)
            {
                Parallel.ForEach(subDirs, new ParallelOptions { MaxDegreeOfParallelism = 8 }, (subDir, state) =>
                {
                    if (items.Count >= maxResults)
                    {
                        state.Stop();
                        return;
                    }

                    string subDirClean = subDir.Name.Trim().TrimEnd('.', ' ');
                    int cIdx = subDirClean.IndexOf(':');
                    if (cIdx >= 0) subDirClean = subDirClean.Substring(0, cIdx);

                    if (subDirClean.Equals("Archiwum", StringComparison.OrdinalIgnoreCase) ||
                        subDir.Name.Equals("Archiwum", StringComparison.OrdinalIgnoreCase) ||
                        subDir.Name.Contains('~') ||
                        subDir.Name.Contains(':'))
                    {
                        return;
                    }

                    if (subDir.Name.Contains(cleanQuery, StringComparison.OrdinalIgnoreCase))
                    {
                        var relDirPath = FormatRelativePath(subDir.FullName, rootPath);
                        items.Add(new FileItemDto(
                            Name: subDir.Name,
                            Path: relDirPath, // Masking physical UNC path (BE-7)
                            RelativePath: relDirPath,
                            IsDirectory: true,
                            Extension: "",
                            SizeBytes: null,
                            FormattedSize: "<DIR>",
                            DateModified: subDir.LastWriteTime,
                            DateCreated: subDir.CreationTime,
                            IsHidden: (subDir.Attributes & FileAttributes.Hidden) != 0
                        ));
                    }

                    FastSearchDirectory(subDir, searchPattern, cleanQuery, rootPath, items, maxResults, currentDepth: 1);
                });
            }
        }
        catch { }

        var filteredItems = items.AsEnumerable();
        if (user == null || !string.Equals(user.Role, "admin", StringComparison.OrdinalIgnoreCase))
        {
            filteredItems = filteredItems.Where(i =>
            {
                var rel = i.RelativePath.Trim('\\', '/');
                var segments = rel.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                if (segments.Any(s =>
                {
                    var cleanSeg = s.Trim().TrimEnd('.', ' ');
                    int colonIdx = cleanSeg.IndexOf(':');
                    if (colonIdx >= 0) cleanSeg = cleanSeg.Substring(0, colonIdx);
                    return cleanSeg.Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase) ||
                           s.Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase) ||
                           s.Contains('~') ||
                           s.Contains(':');
                }))
                    return false;
                if (!i.IsDirectory && segments.Length <= 2)
                    return false;
                return true;
            });
        }

        var sortedItems = filteredItems
            .Take(maxResults)
            .OrderByDescending(i => i.IsDirectory)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int dirCount = sortedItems.Count(i => i.IsDirectory);
        int fileCount = sortedItems.Count(i => !i.IsDirectory);
        long totalSizeBytes = sortedItems.Where(i => !i.IsDirectory).Sum(i => i.SizeBytes ?? 0);

        var relCurrentSearch = FormatRelativePath(currentPath, rootPath);

        var result = new DirectoryListResult(
            CurrentPath: relCurrentSearch, // Relative path (BE-7)
            RelativePath: relCurrentSearch,
            ParentPath: relCurrentSearch,
            RelativeParentPath: relCurrentSearch,
            Items: sortedItems,
            TotalFiles: fileCount,
            TotalDirectories: dirCount,
            TotalSizeFormatted: FormatFileSize(totalSizeBytes)
        );

        _cache.Set(cacheKey, result, new MemoryCacheEntryOptions
        {
            Size = 1,
            AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60)
        });
        return result;
    }

    /// <summary>
    /// Fast product search engine using indexed Oracle DB query + direct SMB folder resolution (BE-SEARCH-OPT-1, BE-SEARCH-CACHE-1).
    /// </summary>
    public List<ProductSearchResultDto> SearchProducts(string query, int limit = 25)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 2)
        {
            throw new ArgumentException("Fraza wyszukiwania musi zawierać co najmniej 2 znaki.", nameof(query));
        }

        string cleanQuery = query.Trim();
        if (cleanQuery.Length > 64)
        {
            cleanQuery = cleanQuery.Substring(0, 64);
        }

        int safeLimit = Math.Clamp(limit, 1, 100);

        // BE-SEARCH-CACHE-1: In-memory RAM cache check
        var cacheKey = $"v{_cacheVersion}_product_search_{cleanQuery.ToLowerInvariant()}_{safeLimit}";
        if (_cache.TryGetValue(cacheKey, out List<ProductSearchResultDto>? cached) && cached != null)
        {
            return cached;
        }

        var results = new List<ProductSearchResultDto>();
        var connStr = _oracleFactory.GetConnectionString();

        if (string.IsNullOrWhiteSpace(connStr) || connStr.Contains("DB_USER"))
        {
            if (IsDevelopmentEnvironment())
            {
                results = SearchProductsMock(cleanQuery, safeLimit);
            }
            else
            {
                _logger.LogError("Brak konfiguracji bazy Oracle w środowisku produkcyjnym dla wyszukiwania produktów.");
                results = new List<ProductSearchResultDto>();
            }
        }
        else
        {
            string sql = @"
                SELECT twr.ntwr, twr.nazw towar, prd.nazw producent
                FROM twr
                LEFT JOIN prd ON prd.nprd = twr.nprd
                WHERE (UPPER(twr.ntwr) LIKE '%' || UPPER(:q) || '%'
                   OR UPPER(twr.nazw) LIKE '%' || UPPER(:q) || '%'
                   OR UPPER(prd.nazw) LIKE '%' || UPPER(:q) || '%')
                ORDER BY 
                  CASE 
                    WHEN UPPER(twr.ntwr) = UPPER(:q) THEN 1
                    WHEN UPPER(twr.nazw) LIKE UPPER(:q) || '%' THEN 2
                    ELSE 3 
                  END
                FETCH FIRST :limit ROWS ONLY";

            bool isDbError = false;
            try
            {
                using var conn = new OracleConnection(connStr);
                conn.Open();
                using var cmd = new OracleCommand(sql, conn);
                // KLUCZOWA POPRAWKA (BE-ORACLE-BIND-1): Wymuszenie powiązania parametrów po nazwie zamiast po pozycji (eliminuje błąd ORA-01008)
                cmd.BindByName = true;
                cmd.Parameters.Add(new OracleParameter("q", OracleDbType.Varchar2, cleanQuery, ParameterDirection.Input));
                cmd.Parameters.Add(new OracleParameter("limit", OracleDbType.Int32, safeLimit, ParameterDirection.Input));

                using var reader = cmd.ExecuteReader();
                var rootPath = GetHardcodedRootPath();

                while (reader.Read())
                {
                    string ntwr = reader["NTWR"]?.ToString()?.Trim() ?? "";
                    string name = reader["TOWAR"]?.ToString()?.Trim() ?? "";
                    string producer = reader["PRODUCENT"]?.ToString()?.Trim() ?? "";

                    var (relPath, folderExists, producerPath) = ResolveProductFolderPath(rootPath, producer, ntwr);

                    results.Add(new ProductSearchResultDto(
                        Ntwr: ntwr,
                        Name: name,
                        Producer: producer,
                        IndexCode: "",
                        RelativePath: relPath,
                        FolderExists: folderExists,
                        ProducerPath: producerPath
                    ));
                }
            }
            catch (Exception ex)
            {
                isDbError = true;
                var errorId = Guid.NewGuid().ToString("N")[..8];
                _logger.LogError(ex, "Błąd wykonania zapytania wyszukiwania towarów w bazie Oracle. Query={Query}, ErrorId={ErrorId}", cleanQuery, errorId);

                // BE-ORACLE-MOCK-FAILSAFE-1 / QA-BE-7 (S-17): Jeśli połączenie było realną bazą danych (a nie mockiem), nie ukrywamy awarii bazy cichym fallbackiem
                if (!string.IsNullOrWhiteSpace(connStr) && !connStr.Contains("DB_USER"))
                {
                    // Zwracamy pustą listę — błąd został zarejestrowany w logach z ErrorId, nie maskujemy awarii bazy ERP
                    results = new List<ProductSearchResultDto>();
                }
                else if (IsDevelopmentEnvironment())
                {
                    results = SearchProductsMock(cleanQuery, safeLimit);
                }
                else
                {
                    results = new List<ProductSearchResultDto>();
                }
            }

            if (isDbError && !string.IsNullOrWhiteSpace(connStr) && !connStr.Contains("DB_USER"))
            {
                // Nie buforujemy pustego wyniku wywołanego awarią bazy danych
                return results;
            }
        }

        // BE-SEARCH-CACHE-1: Buforowanie w IMemoryCache (Sliding: 5 min, Absolute: 30 min)
        _cache.Set(cacheKey, results, new MemoryCacheEntryOptions
        {
            Size = 1,
            SlidingExpiration = TimeSpan.FromMinutes(5),
            AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30)
        });

        return results;
    }

    public (string relativePath, bool exists, string producerPath) ResolveProductFolderPath(string rootPath, string producer, string ntwr)
    {
        if (string.IsNullOrWhiteSpace(producer) || string.IsNullOrWhiteSpace(ntwr))
        {
            return ("\\", false, "\\");
        }

        // Sanityzacja znaków pod kątem Path Traversal
        if (producer.Contains("..") || producer.Contains('/') || producer.Contains('\\') ||
            ntwr.Contains("..") || ntwr.Contains('/') || ntwr.Contains('\\'))
        {
            return ("\\", false, "\\");
        }

        string relProdPath;
        try
        {
            var prodFolder = Path.Combine(rootPath, producer);
            relProdPath = FormatRelativePath(prodFolder, rootPath);
            if (Directory.Exists(prodFolder))
            {
                var matchingDir = Directory.EnumerateDirectories(prodFolder, $"{ntwr}*", SearchOption.TopDirectoryOnly).FirstOrDefault();
                if (matchingDir != null)
                {
                    return (FormatRelativePath(matchingDir, rootPath), true, relProdPath);
                }
                return (FormatRelativePath(Path.Combine(prodFolder, ntwr), rootPath), false, relProdPath);
            }
            else
            {
                return (FormatRelativePath(Path.Combine(rootPath, producer, ntwr), rootPath), false, relProdPath);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Błąd weryfikacji folderu towaru SMB dla {Producer}/{Ntwr}", producer, ntwr);
            relProdPath = "\\" + producer.Trim('\\', '/');
            return (FormatRelativePath(Path.Combine(rootPath, producer, ntwr), rootPath), false, relProdPath);
        }
    }

    private List<ProductSearchResultDto> SearchProductsMock(string cleanQuery, int limit)
    {
        var results = new List<ProductSearchResultDto>();
        string rootPath;
        try
        {
            rootPath = GetHardcodedRootPath();
        }
        catch
        {
            rootPath = "";
        }

        if (!string.IsNullOrEmpty(rootPath) && Directory.Exists(rootPath))
        {
            try
            {
                var rootDir = new DirectoryInfo(rootPath);
                foreach (var prodDir in rootDir.EnumerateDirectories())
                {
                    if (prodDir.Name.Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase) || prodDir.Name.Contains('~'))
                        continue;

                    foreach (var itemDir in prodDir.EnumerateDirectories())
                    {
                        if (itemDir.Name.Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase) || itemDir.Name.Contains('~'))
                            continue;

                        bool matches = itemDir.Name.Contains(cleanQuery, StringComparison.OrdinalIgnoreCase) ||
                                       prodDir.Name.Contains(cleanQuery, StringComparison.OrdinalIgnoreCase);

                        if (matches)
                        {
                            var ntwr = ExtractNtwrCode(itemDir.FullName) ?? itemDir.Name.Split('_')[0];
                            var relPath = FormatRelativePath(itemDir.FullName, rootPath);
                            var relProdPath = FormatRelativePath(prodDir.FullName, rootPath);
                            results.Add(new ProductSearchResultDto(
                                Ntwr: ntwr,
                                Name: itemDir.Name,
                                Producer: prodDir.Name,
                                IndexCode: "IND-" + ntwr,
                                RelativePath: relPath,
                                FolderExists: true,
                                ProducerPath: relProdPath
                            ));

                            if (results.Count >= limit)
                            {
                                return results;
                            }
                        }
                    }
                }
            }
            catch { }
        }

        if (results.Count == 0)
        {
            string mockNtwr = long.TryParse(cleanQuery, out _) ? cleanQuery : "100234";
            results.Add(new ProductSearchResultDto(
                Ntwr: mockNtwr,
                Name: $"Towar Testowy ({cleanQuery})",
                Producer: "PROD_TEST",
                IndexCode: $"IND-{mockNtwr}",
                RelativePath: $"\\PROD_TEST\\{mockNtwr}_TOWAR",
                FolderExists: false,
                ProducerPath: "\\PROD_TEST"
            ));
        }

        return results;
    }

    public string? ExtractNtwrCode(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        var rootPath = GetHardcodedRootPath();
        var relPath = FormatRelativePath(path, rootPath);
        if (string.IsNullOrWhiteSpace(relPath) || relPath == "\\") return null;

        var parts = relPath.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null;

        if (parts.Any(p => string.Equals(p, "Archiwum", StringComparison.OrdinalIgnoreCase) || p.Contains('~')))
        {
            return null;
        }

        var towarFolder = parts[1];
        var underscoreIdx = towarFolder.IndexOf('_');
        var codeCandidate = underscoreIdx > 0
            ? towarFolder.Substring(0, underscoreIdx).Trim()
            : towarFolder.Trim();

        if (!long.TryParse(codeCandidate, out _))
        {
            return null;
        }

        return codeCandidate;
    }

    public FileMetadataDto GetFileMetadata(string targetPath)
    {
        var validatedPath = ValidateAndResolvePath(targetPath, mustExist: true);
        var rootPath = GetHardcodedRootPath();

        bool isDir = Directory.Exists(validatedPath);
        bool isFile = File.Exists(validatedPath);

        string name;
        string ext = "";
        long size = 0;
        DateTime dateCreated, dateModified, dateAccessed;
        string attributes;
        string mimeType;
        string previewKind;

        if (isDir)
        {
            var di = new DirectoryInfo(validatedPath);
            name = di.Name;
            dateCreated = di.CreationTime;
            dateModified = di.LastWriteTime;
            dateAccessed = di.LastAccessTime;
            attributes = di.Attributes.ToString();
            mimeType = "inode/directory";
            previewKind = "directory";
        }
        else
        {
            var fi = new FileInfo(validatedPath);
            name = fi.Name;
            ext = fi.Extension;
            size = fi.Length;
            dateCreated = fi.CreationTime;
            dateModified = fi.LastWriteTime;
            dateAccessed = fi.LastAccessTime;
            attributes = fi.Attributes.ToString();
            mimeType = GetMimeType(validatedPath);
            previewKind = DeterminePreviewKind(ext, mimeType);
        }

        var relPath = FormatRelativePath(validatedPath, rootPath);
        var extraInfo = new Dictionary<string, string>
        {
            { "Nazwa", name },
            { "Typ", isDir ? "Katalog" : "Plik" },
            { "Rozszerzenie", string.IsNullOrWhiteSpace(ext) ? "(brak)" : ext },
            { "Ścieżka względna", relPath },
            { "Modyfikacja", dateModified.ToString("yyyy-MM-dd HH:mm:ss") }
        };

        var oracleHtml = GetOracleDescription(validatedPath);

        return new FileMetadataDto(
            Name: name,
            Path: relPath, // Masking physical UNC path (BE-7)
            Extension: ext,
            SizeBytes: size,
            FormattedSize: isDir ? "<DIR>" : FormatFileSize(size),
            DateCreated: dateCreated,
            DateModified: dateModified,
            DateAccessed: dateAccessed,
            Attributes: attributes,
            MimeType: mimeType,
            HashSha256: "-",
            LineCount: null,
            PreviewKind: previewKind,
            ExtraInfo: extraInfo,
            OracleDescriptionHtml: oracleHtml
        );
    }

    public string GetOracleDescription(string targetPath)
    {
        var ntwrCode = ExtractNtwrCode(targetPath);
        if (string.IsNullOrWhiteSpace(ntwrCode))
        {
            return "<div class='text-slate-500 italic p-3 bg-slate-950 rounded border border-slate-800 text-xs font-sans'> </div>";
        }

        var connStr = _oracleFactory.GetConnectionString();

        if (string.IsNullOrWhiteSpace(connStr) || connStr.Contains("DB_USER"))
        {
            var env = _configuration["ASPNETCORE_ENVIRONMENT"];
            if (string.Equals(env, "Development", StringComparison.OrdinalIgnoreCase))
            {
                return GetOracleDescriptionMock(ntwrCode);
            }

            return "<div class='text-slate-500 italic p-3 bg-slate-950 rounded border border-slate-800 text-xs font-sans'>Brak aktywnego połączenia z bazą towarową Oracle.</div>";
        }

        string query = _configuration["OracleDb:ProductQuery"] ?? "SELECT twr.ntwr nr_twr, twr.nazw towar, prd.nazw producent FROM twr left join prd on prd.nprd = twr.nprd WHERE ntwr = :ntwr";

        try
        {
            using var conn = new OracleConnection(connStr);
            conn.Open();

            using var cmd = new OracleCommand(query, conn);
            cmd.BindByName = true;
            cmd.Parameters.Add(new OracleParameter("ntwr", OracleDbType.Varchar2, ntwrCode, ParameterDirection.Input));

            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                var rowsHtml = new StringBuilder();
                for (int i = 0; i < reader.FieldCount; i++)
                {
                    var colName = reader.GetName(i);
                    var colVal = reader.IsDBNull(i) ? "-" : reader.GetValue(i)?.ToString() ?? "-";

                    string safeName = System.Net.WebUtility.HtmlEncode(colName.ToUpperInvariant());
                    string safeVal = System.Net.WebUtility.HtmlEncode(colVal);

                    string valueClass = safeName == "NAZW" || safeName == "TOWAR" ? "text-slate-100 font-sans font-medium" :
                                        safeName == "NTWR" || safeName == "NR_TWR" ? "text-amber-400 font-semibold" : "text-slate-300";

                    rowsHtml.Append($"""
                    <tr class="hover:bg-slate-800/40">
                        <td class="p-1.5 border border-slate-800 text-slate-400 font-semibold font-mono">{safeName}</td>
                        <td class="p-1.5 border border-slate-800 {valueClass}">{safeVal}</td>
                    </tr>
                    """);
                }

                return $"""
                <div class="text-xs font-sans">
                    <table class="w-full border-collapse border border-slate-800 text-[11px]">
                        <tbody class="divide-y divide-slate-800 text-slate-300 font-mono">
                            {rowsHtml}
                        </tbody>
                    </table>
                </div>
                """;
            }

            return $"<div class='text-slate-500 italic p-3 bg-slate-950 rounded border border-slate-800 text-xs font-sans'>Brak rekordu w bazie Hurt dla towaru <strong class='text-amber-400 font-mono'>NTWR = '{System.Net.WebUtility.HtmlEncode(ntwrCode)}'</strong>.</div>";
        }
        catch (Exception ex)
        {
            var errorId = Guid.NewGuid().ToString("N")[..8];
            _logger.LogError(ex, "Błąd odczytu danych towaru z bazy Oracle dla NTWR={NtwrCode}. ErrorId={ErrorId}", ntwrCode, errorId);
            return $"""
            <div class="p-2 bg-red-950/40 border border-red-800/60 text-red-300 rounded text-xs font-mono">
                <i class="fa-solid fa-circle-exclamation mr-1"></i> Błąd połączenia z bazą towarową (kod: {errorId})
            </div>
            """;
        }
    }

    public string GetOracleDescriptionMock(string ntwrCode)
    {
        string safeCode = System.Net.WebUtility.HtmlEncode(ntwrCode);

        return $"""
        <div class="text-xs font-sans">
            <table class="w-full border-collapse border border-slate-800 text-[11px]">
                <thead>
                    <tr class="bg-slate-800/80 text-slate-300 font-semibold text-left">
                        <th class="p-1.5 border border-slate-700 w-1/3">Pole SQL</th>
                        <th class="p-1.5 border border-slate-700">Wartość w bazie (TWR)</th>
                    </tr>
                </thead>
                <tbody class="divide-y divide-slate-800 text-slate-300 font-mono">
                    <tr class="hover:bg-slate-800/40">
                        <td class="p-1.5 border border-slate-800 text-slate-400 font-semibold">NTWR</td>
                        <td class="p-1.5 border border-slate-800 font-semibold text-amber-400">{safeCode}</td>
                    </tr>
                    <tr class="hover:bg-slate-800/40">
                        <td class="p-1.5 border border-slate-800 text-slate-400 font-semibold">NAZW</td>
                        <td class="p-1.5 border border-slate-800 text-slate-200 font-sans font-medium">Przykładowy Towar Testowy dla NTWR = {safeCode}</td>
                    </tr>
                    <tr class="hover:bg-slate-800/40">
                        <td class="p-1.5 border border-slate-800 text-slate-400 font-semibold">PRODUCENT</td>
                        <td class="p-1.5 border border-slate-800 text-slate-300">PROD-1024</td>
                    </tr>
                </tbody>
            </table>
        </div>
        """;
    }

    public string ComputeSha256(string filePath)
    {
        var validatedPath = ValidateAndResolvePath(filePath, mustExist: true);
        var fi = new FileInfo(validatedPath);
        if (fi.Length > 100 * 1024 * 1024) return "(plik > 100MB, pominięto SHA-256)";

        try
        {
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(validatedPath);
            var hashBytes = sha.ComputeHash(stream);
            return Convert.ToHexStringLower(hashBytes);
        }
        catch (Exception ex)
        {
            var errorId = Guid.NewGuid().ToString("N")[..8];
            _logger.LogError(ex, "Błąd obliczania skrótu SHA-256 dla pliku. ErrorId={ErrorId}", errorId);
            return $"(błąd serwera: {errorId})";
        }
    }

    public (string content, bool isTruncated) ReadTextPreview(string filePath, int maxBytes = 500 * 1024)
    {
        var validatedPath = ValidateAndResolvePath(filePath, mustExist: true);
        var fi = new FileInfo(validatedPath);
        bool truncated = fi.Length > maxBytes;

        try
        {
            using var stream = new FileStream(validatedPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            byte[] buffer = new byte[Math.Min(fi.Length, maxBytes)];
            int bytesRead = stream.Read(buffer, 0, buffer.Length);
            
            for (int i = 0; i < Math.Min(bytesRead, 1000); i++)
            {
                if (buffer[i] == 0)
                {
                    return ("[Plik binarny - wybrano podgląd Hex lub metadanych]", false);
                }
            }

            var content = System.Text.Encoding.UTF8.GetString(buffer, 0, bytesRead);
            return (content, truncated);
        }
        catch (Exception ex)
        {
            var errorId = Guid.NewGuid().ToString("N")[..8];
            _logger.LogError(ex, "Błąd podczas odczytu pliku. ErrorId={ErrorId}", errorId);
            return ($"Błąd podczas odczytu pliku (kod błędu: {errorId})", false);
        }
    }

    public string GetMimeType(string filePath)
    {
        if (!_contentTypeProvider.TryGetContentType(filePath, out var contentType))
        {
            contentType = "application/octet-stream";
        }
        return contentType;
    }

    public string DeterminePreviewKind(string ext, string mimeType)
    {
        ext = ext.TrimStart('.').ToLowerInvariant();

        if (ext == "docx" || ext == "doc") return "docx";
        if (ext == "xlsx" || ext == "xls" || ext == "xlsm" || ext == "csv") return "excel";

        if (mimeType.StartsWith("image/")) return "image";
        if (mimeType.StartsWith("audio/")) return "audio";
        if (mimeType.StartsWith("video/")) return "video";
        if (mimeType == "application/pdf" || ext == "pdf") return "pdf";
        if (ext == "json") return "json";

        var textExtensions = new HashSet<string>
        {
            "txt", "md", "log", "cs", "js", "ts", "html", "css", "xml", "json", "yml", "yaml",
            "ini", "conf", "sql", "sh", "bat", "ps1", "py", "java", "cpp", "c", "h", "hpp",
            "dockerfile", "gitignore", "env", "editorconfig", "csproj", "sln", "jsonl"
        };

        if (textExtensions.Contains(ext) || mimeType.StartsWith("text/"))
        {
            return "text";
        }

        return "hex";
    }

    private static string FormatFileSize(long bytes)
    {
        string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
        int counter = 0;
        decimal number = bytes;
        while (Math.Round(number / 1024) >= 1)
        {
            number /= 1024;
            counter++;
            if (counter >= suffixes.Length - 1) break;
        }
        return $"{number:n1} {suffixes[counter]}";
    }
}
