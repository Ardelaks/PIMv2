using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;
using PIMExplorer.Models;

namespace PIMExplorer.Services;

/// <summary>
/// Shared in-memory catalog index loaded from the 5-column SQL view (PRODUCENT, TOWAR, PLIK, ARCH, ADMIN)
/// and refreshed every 5 minutes or on manual request. Disk is accessed only for individual file previews/downloads.
/// </summary>
public class CatalogService
{
    private readonly IConfiguration _configuration;
    private readonly IOracleConnectionFactory _oracleFactory;
    private readonly FileSystemService _fileSystemService;
    private readonly ILogger<CatalogService> _logger;
    private readonly IHostEnvironment? _env;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    private volatile CatalogSnapshot _snapshot = CatalogSnapshot.Empty;
    private volatile bool _isRefreshing;

    public CatalogService(
        IConfiguration configuration,
        IOracleConnectionFactory oracleFactory,
        FileSystemService fileSystemService,
        ILogger<CatalogService> logger,
        IHostEnvironment? env = null)
    {
        _configuration = configuration;
        _oracleFactory = oracleFactory;
        _fileSystemService = fileSystemService;
        _logger = logger;
        _env = env;
    }

    public CatalogStatusDto GetStatus()
    {
        var snap = _snapshot;
        return new CatalogStatusDto(
            TotalRecords: snap.Records.Count,
            LastRefreshedUtc: snap.LastRefreshedUtc == DateTime.MinValue ? null : snap.LastRefreshedUtc,
            IsRefreshing: _isRefreshing,
            LastError: snap.LastError
        );
    }

    private bool IsDevelopmentEnvironment()
    {
        if (_env != null) return _env.IsDevelopment();
        var envVal = _configuration["ASPNETCORE_ENVIRONMENT"];
        return string.IsNullOrWhiteSpace(envVal) || string.Equals(envVal, "Development", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<CatalogStatusDto> RefreshAsync(CancellationToken ct = default)
    {
        await _refreshLock.WaitAsync(ct);
        _isRefreshing = true;
        try
        {
            var connStr = _oracleFactory.GetConnectionString();
            List<CatalogRecord> records;

            if (string.IsNullOrWhiteSpace(connStr) || connStr.Contains("DB_USER"))
            {
                if (IsDevelopmentEnvironment())
                {
                    records = LoadDevelopmentMockRecords();
                    _snapshot = BuildSnapshot(records, lastError: null);
                    _logger.LogInformation("Załadowano {Count} rekordów katalogu (tryb Development mock).", records.Count);
                    return GetStatus();
                }

                const string msg = "Brak konfiguracji połączenia Oracle w środowisku produkcyjnym dla odświeżenia katalogu.";
                _logger.LogError(msg);
                _snapshot = _snapshot with { LastError = msg };
                return GetStatus();
            }

            string query = _configuration["OracleDb:CatalogQuery"]
                ?? "SELECT PRODUCENT, TOWAR, PLIK, ARCH, ADMIN, ADRES FROM POLMARKUS_PIM_TEST2";

            records = await Task.Run(() => FetchRecordsFromOracle(connStr, query, ct), ct);
            _snapshot = BuildSnapshot(records, lastError: null);
            _logger.LogInformation("Odświeżono wspólny cache katalogu z Oracle: {Count} rekordów.", records.Count);
        }
        catch (Exception ex)
        {
            var errorId = Guid.NewGuid().ToString("N")[..8];
            _logger.LogError(ex, "Błąd odświeżania katalogu z bazy Oracle. ErrorId={ErrorId}", errorId);
            _snapshot = _snapshot with { LastError = $"Błąd odświeżania katalogu (kod: {errorId})" };
        }
        finally
        {
            _isRefreshing = false;
            _refreshLock.Release();
        }

        return GetStatus();
    }

    private static List<CatalogRecord> FetchRecordsFromOracle(string connStr, string query, CancellationToken ct)
    {
        var list = new List<CatalogRecord>(capacity: 16384);
        using var conn = new OracleConnection(connStr);
        conn.Open();
        using var cmd = new OracleCommand(query, conn);
        cmd.BindByName = true;
        cmd.FetchSize = 1024 * 1024; // Optimize bulk 100k row fetch

        using var reader = cmd.ExecuteReader();
        int idxProd = reader.GetOrdinal("PRODUCENT");
        int idxTow = reader.GetOrdinal("TOWAR");
        int idxPlik = reader.GetOrdinal("PLIK");
        int idxArch = reader.GetOrdinal("ARCH");
        int idxAdmin = reader.GetOrdinal("ADMIN");
        int idxAdres = -1;
        try { idxAdres = reader.GetOrdinal("ADRES"); } catch (IndexOutOfRangeException) { }

        while (reader.Read())
        {
            ct.ThrowIfCancellationRequested();

            string producer = reader.IsDBNull(idxProd) ? "" : reader.GetString(idxProd).Trim();
            string product = reader.IsDBNull(idxTow) ? "" : reader.GetString(idxTow).Trim();
            string fileName = reader.IsDBNull(idxPlik) ? "" : reader.GetString(idxPlik).Trim();
            string archFlag = reader.IsDBNull(idxArch) ? "N" : reader.GetString(idxArch).Trim();
            string adminFlag = reader.IsDBNull(idxAdmin) ? "N" : reader.GetString(idxAdmin).Trim();
            string address = (idxAdres >= 0 && !reader.IsDBNull(idxAdres)) ? reader.GetString(idxAdres).Trim() : "";

            if (string.IsNullOrEmpty(producer) || string.IsNullOrEmpty(fileName))
                continue;

            list.Add(new CatalogRecord(
                Producer: producer,
                Product: product,
                FileName: fileName,
                IsArchived: string.Equals(archFlag, "T", StringComparison.OrdinalIgnoreCase),
                IsAdminOnly: string.Equals(adminFlag, "T", StringComparison.OrdinalIgnoreCase),
                Address: address
            ));
        }

        return list;
    }

    private List<CatalogRecord> LoadDevelopmentMockRecords()
    {
        var records = new List<CatalogRecord>();
        try
        {
            var rootPath = _fileSystemService.GetHardcodedRootPath();
            if (Directory.Exists(rootPath))
            {
                var rootDir = new DirectoryInfo(rootPath);
                foreach (var prodDir in rootDir.EnumerateDirectories())
                {
                    if (prodDir.Name.Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase)) continue;

                    foreach (var file in prodDir.EnumerateFiles())
                    {
                        records.Add(new CatalogRecord(prodDir.Name, "", file.Name, IsArchived: false, IsAdminOnly: false));
                    }

                    foreach (var itemDir in prodDir.EnumerateDirectories())
                    {
                        bool isArchDir = itemDir.Name.Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase);
                        if (isArchDir)
                        {
                            foreach (var archFile in itemDir.EnumerateFiles())
                            {
                                records.Add(new CatalogRecord(prodDir.Name, "", archFile.Name, IsArchived: true, IsAdminOnly: true));
                            }
                            continue;
                        }

                        foreach (var file in itemDir.EnumerateFiles())
                        {
                            records.Add(new CatalogRecord(prodDir.Name, itemDir.Name, file.Name, IsArchived: false, IsAdminOnly: false));
                        }

                        var subArch = Path.Combine(itemDir.FullName, "ARCHIWUM");
                        if (Directory.Exists(subArch))
                        {
                            foreach (var archFile in new DirectoryInfo(subArch).EnumerateFiles())
                            {
                                records.Add(new CatalogRecord(prodDir.Name, itemDir.Name, archFile.Name, IsArchived: true, IsAdminOnly: true));
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Nie udało się przeskanować RootPath dla mocka Development.");
        }

        if (records.Count == 0)
        {
            records.AddRange(new[]
            {
                new CatalogRecord("1033_THERMOHAUSER", "", "katalog_thermo.pdf", false, false),
                new CatalogRecord("1033_THERMOHAUSER", "", "cennik_hurt_poufny.xlsx", false, true),
                new CatalogRecord("1033_THERMOHAUSER", "", "stary_katalog_2024.pdf", true, true),
                new CatalogRecord("1033_THERMOHAUSER", "16090_WOREK_CUKIERNICZY", "specyfikacja_16090.pdf", false, false),
                new CatalogRecord("1033_THERMOHAUSER", "16090_WOREK_CUKIERNICZY", "deklaracja_ce_16090.pdf", false, false),
                new CatalogRecord("1033_THERMOHAUSER", "16090_WOREK_CUKIERNICZY", "specyfikacja_16090_2024.pdf", true, false),
                new CatalogRecord("1050_POLMARKUS", "20045_BLACHA_PIEKARNICZA", "karta_produktu.docx", false, false),
                new CatalogRecord("1050_POLMARKUS", "20045_BLACHA_PIEKARNICZA", "atest_pzh.pdf", false, true)
            });
        }

        return records;
    }

    public void LoadRecordsForTesting(IEnumerable<CatalogRecord> records)
    {
        _snapshot = BuildSnapshot(records.ToList(), lastError: null);
    }

    private static CatalogSnapshot BuildSnapshot(List<CatalogRecord> records, string? lastError)
    {
        var producers = new Dictionary<string, ProducerNode>(StringComparer.OrdinalIgnoreCase);

        foreach (var rec in records)
        {
            if (!producers.TryGetValue(rec.Producer, out var prodNode))
            {
                prodNode = new ProducerNode(rec.Producer);
                producers[rec.Producer] = prodNode;
            }

            if (string.IsNullOrWhiteSpace(rec.Product))
            {
                prodNode.Files.Add(rec);
            }
            else
            {
                if (!prodNode.Products.TryGetValue(rec.Product, out var productFiles))
                {
                    productFiles = new List<CatalogRecord>();
                    prodNode.Products[rec.Product] = productFiles;
                }
                productFiles.Add(rec);
            }
        }

        return new CatalogSnapshot(records, producers, DateTime.UtcNow, lastError);
    }

    public DirectoryListResult GetDirectoryContents(string? requestedPath, AuthenticatedUser? user)
    {
        bool isAdmin = IsAdmin(user);
        var segments = ParseAndValidateSegments(requestedPath, isAdmin);
        var snap = _snapshot;

        if (segments.Length == 0)
        {
            var items = new List<FileItemDto>();
            foreach (var prod in snap.Producers.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (!HasAnyVisibleRecord(prod, isAdmin)) continue;
                var rel = $"\\{prod.Name}";
                items.Add(CreateDirItem(prod.Name, rel));
            }

            return new DirectoryListResult("\\", "\\", null, null, items, 0, items.Count, "0 B");
        }

        string producerName = segments[0];
        if (!snap.Producers.TryGetValue(producerName, out var prodNode))
        {
            return EmptyDirectoryResult(segments);
        }

        // \PRODUCENT
        if (segments.Length == 1)
        {
            var items = new List<FileItemDto>();

            if (isAdmin && prodNode.Files.Any(f => f.IsArchived))
            {
                items.Add(CreateDirItem("ARCHIWUM", $"\\{prodNode.Name}\\ARCHIWUM", isArchived: true, isAdminOnly: true));
            }

            foreach (var kvp in prodNode.Products.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (!isAdmin && !kvp.Value.Any(f => !f.IsArchived && !f.IsAdminOnly)) continue;
                items.Add(CreateDirItem(kvp.Key, $"\\{prodNode.Name}\\{kvp.Key}"));
            }

            foreach (var f in prodNode.Files.Where(f => !f.IsArchived && (isAdmin || !f.IsAdminOnly))
                         .OrderBy(f => f.FileName, StringComparer.OrdinalIgnoreCase))
            {
                items.Add(CreateFileItem(f, $"\\{prodNode.Name}\\{f.FileName}"));
            }

            return BuildDirectoryResult($"\\{prodNode.Name}", "\\", items);
        }

        // \PRODUCENT\ARCHIWUM (virtual archive folder at producer level)
        if (segments.Length == 2 && segments[1].Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase))
        {
            if (!isAdmin)
                throw new UnauthorizedAccessException("Odmowa dostępu: Katalog ARCHIWUM jest dostępny wyłącznie dla Administratora.");

            var items = prodNode.Files
                .Where(f => f.IsArchived)
                .OrderBy(f => f.FileName, StringComparer.OrdinalIgnoreCase)
                .Select(f => CreateFileItem(f, $"\\{prodNode.Name}\\ARCHIWUM\\{f.FileName}"))
                .ToList();

            return BuildDirectoryResult($"\\{prodNode.Name}\\ARCHIWUM", $"\\{prodNode.Name}", items);
        }

        string productName = segments[1];
        if (!prodNode.Products.TryGetValue(productName, out var prodFiles))
        {
            return EmptyDirectoryResult(segments);
        }

        // \PRODUCENT\TOWAR
        if (segments.Length == 2)
        {
            var items = new List<FileItemDto>();

            if (isAdmin && prodFiles.Any(f => f.IsArchived))
            {
                items.Add(CreateDirItem("ARCHIWUM", $"\\{prodNode.Name}\\{productName}\\ARCHIWUM", isArchived: true, isAdminOnly: true));
            }

            foreach (var f in prodFiles.Where(f => !f.IsArchived && (isAdmin || !f.IsAdminOnly))
                         .OrderBy(f => f.FileName, StringComparer.OrdinalIgnoreCase))
            {
                items.Add(CreateFileItem(f, $"\\{prodNode.Name}\\{productName}\\{f.FileName}"));
            }

            return BuildDirectoryResult($"\\{prodNode.Name}\\{productName}", $"\\{prodNode.Name}", items);
        }

        // \PRODUCENT\TOWAR\ARCHIWUM (virtual archive folder at product level)
        if (segments.Length == 3 && segments[2].Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase))
        {
            if (!isAdmin)
                throw new UnauthorizedAccessException("Odmowa dostępu: Katalog ARCHIWUM jest dostępny wyłącznie dla Administratora.");

            var items = prodFiles
                .Where(f => f.IsArchived)
                .OrderBy(f => f.FileName, StringComparer.OrdinalIgnoreCase)
                .Select(f => CreateFileItem(f, $"\\{prodNode.Name}\\{productName}\\ARCHIWUM\\{f.FileName}"))
                .ToList();

            return BuildDirectoryResult($"\\{prodNode.Name}\\{productName}\\ARCHIWUM", $"\\{prodNode.Name}\\{productName}", items);
        }

        return EmptyDirectoryResult(segments);
    }

    public DirectoryListResult SearchCatalog(string? startPath, string query, AuthenticatedUser? user, int maxResults = 300)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return GetDirectoryContents(startPath, user);
        }

        if (query.Contains('\\') || query.Contains('/') || query.Contains(':') || query.Contains("..") || query.Contains('\0'))
        {
            throw new ArgumentException("Nieprawidłowy parametr wyszukiwania.", nameof(query));
        }

        bool isAdmin = IsAdmin(user);
        var scopeSegments = ParseAndValidateSegments(startPath, isAdmin);
        string? scopeProducer = scopeSegments.Length >= 1 ? scopeSegments[0] : null;
        string? scopeProduct = scopeSegments.Length >= 2 && !scopeSegments[1].Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase)
            ? scopeSegments[1]
            : null;

        string cleanQuery = query.Trim();
        if (cleanQuery.Length > 128) cleanQuery = cleanQuery[..128];

        int clampedLimit = Math.Clamp(maxResults, 1, 1000);
        var snap = _snapshot;
        var items = new List<FileItemDto>();

        foreach (var rec in snap.Records)
        {
            if (!isAdmin && (rec.IsArchived || rec.IsAdminOnly)) continue;
            if (scopeProducer != null && !rec.Producer.Equals(scopeProducer, StringComparison.OrdinalIgnoreCase)) continue;
            if (scopeProduct != null && !rec.Product.Equals(scopeProduct, StringComparison.OrdinalIgnoreCase)) continue;

            if (rec.FileName.Contains(cleanQuery, StringComparison.OrdinalIgnoreCase) ||
                rec.Product.Contains(cleanQuery, StringComparison.OrdinalIgnoreCase) ||
                rec.Producer.Contains(cleanQuery, StringComparison.OrdinalIgnoreCase))
            {
                string virtualPath = BuildVirtualFilePath(rec);
                items.Add(CreateFileItem(rec, virtualPath));
                if (items.Count >= clampedLimit) break;
            }
        }

        string currentRel = scopeSegments.Length == 0 ? "\\" : "\\" + string.Join("\\", scopeSegments);
        return BuildDirectoryResult(currentRel, currentRel, items);
    }

    public List<ProductSearchResultDto> SearchProducts(string query, AuthenticatedUser? user, int limit = 25)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 2)
        {
            throw new ArgumentException("Fraza wyszukiwania musi zawierać co najmniej 2 znaki.", nameof(query));
        }

        bool isAdmin = IsAdmin(user);
        string cleanQuery = query.Trim();
        if (cleanQuery.Length > 64) cleanQuery = cleanQuery[..64];
        int safeLimit = Math.Clamp(limit, 1, 100);

        var snap = _snapshot;
        var results = new List<ProductSearchResultDto>();

        foreach (var prod in snap.Producers.Values)
        {
            foreach (var kvp in prod.Products)
            {
                if (!isAdmin && !kvp.Value.Any(f => !f.IsArchived && !f.IsAdminOnly)) continue;

                string productName = kvp.Key;
                if (productName.Contains(cleanQuery, StringComparison.OrdinalIgnoreCase) ||
                    prod.Name.Contains(cleanQuery, StringComparison.OrdinalIgnoreCase))
                {
                    int idx = productName.IndexOf('_');
                    string ntwr = idx > 0 ? productName[..idx] : productName;

                    results.Add(new ProductSearchResultDto(
                        Ntwr: ntwr,
                        Name: productName,
                        Producer: prod.Name,
                        IndexCode: "",
                        RelativePath: $"\\{prod.Name}\\{productName}",
                        FolderExists: true,
                        ProducerPath: $"\\{prod.Name}"
                    ));

                    if (results.Count >= safeLimit) return results;
                }
            }
        }

        return results;
    }

    /// <summary>
    /// Maps a virtual catalog path (including virtual ARCHIWUM folders) to the physical file on disk
    /// and enforces role-based visibility and path-traversal / ADS / ReparsePoint guards.
    /// </summary>
    public string ResolvePhysicalFilePath(string virtualPath, AuthenticatedUser? user, bool mustExist = true)
    {
        bool isAdmin = IsAdmin(user);
        var segments = ParseAndValidateSegments(virtualPath, isAdmin);
        if (segments.Length < 2)
        {
            throw new UnauthorizedAccessException("Nieprawidłowa ścieżka pliku.");
        }

        bool requestsArchive = segments.Any(s => s.Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase));
        if (requestsArchive && !isAdmin)
        {
            throw new UnauthorizedAccessException("Odmowa dostępu: Katalog ARCHIWUM jest dostępny wyłącznie dla Administratora.");
        }

        // Physical path from ADRES column in SQL (RootPath\ADRES), or fallback to virtual segments
        var physicalSegments = segments
            .Where(s => !s.Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (physicalSegments.Length < 2)
        {
            throw new UnauthorizedAccessException("Nieprawidłowa ścieżka pliku.");
        }

        string? matchedAddress = null;
        var snap = _snapshot;
        if (snap.Records.Count > 0)
        {
            string producer = physicalSegments[0];
            string product = physicalSegments.Length >= 3 ? physicalSegments[1] : "";
            string fileName = physicalSegments[^1];

            if (snap.Producers.TryGetValue(producer, out var prodNode))
            {
                IEnumerable<CatalogRecord> candidates = string.IsNullOrEmpty(product)
                    ? prodNode.Files
                    : (prodNode.Products.TryGetValue(product, out var pf) ? pf : Enumerable.Empty<CatalogRecord>());

                var match = candidates.FirstOrDefault(r =>
                    r.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase) &&
                    r.IsArchived == requestsArchive);

                match ??= candidates.FirstOrDefault(r => r.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase));

                if (match != null)
                {
                    if (!isAdmin && (match.IsArchived || match.IsAdminOnly))
                    {
                        throw new UnauthorizedAccessException("Odmowa dostępu: Plik wymaga uprawnień Administratora.");
                    }
                    matchedAddress = match.Address;
                }
            }
        }

        string relPhysical = !string.IsNullOrWhiteSpace(matchedAddress)
            ? "\\" + matchedAddress.TrimStart('\\', '/')
            : "\\" + string.Join("\\", physicalSegments);

        return _fileSystemService.ValidateAndResolvePath(relPhysical, mustExist: mustExist);
    }

    private static string BuildVirtualFilePath(CatalogRecord rec)
    {
        if (string.IsNullOrEmpty(rec.Product))
        {
            return rec.IsArchived
                ? $"\\{rec.Producer}\\ARCHIWUM\\{rec.FileName}"
                : $"\\{rec.Producer}\\{rec.FileName}";
        }

        return rec.IsArchived
            ? $"\\{rec.Producer}\\{rec.Product}\\ARCHIWUM\\{rec.FileName}"
            : $"\\{rec.Producer}\\{rec.Product}\\{rec.FileName}";
    }

    private static string[] ParseAndValidateSegments(string? requestedPath, bool isAdmin)
    {
        if (string.IsNullOrWhiteSpace(requestedPath) || requestedPath == "\\" || requestedPath == "/")
        {
            return Array.Empty<string>();
        }

        if (requestedPath.Contains(':'))
        {
            throw new ArgumentException("Ścieżka zawiera niedozwolony znak dwukropka.", nameof(requestedPath));
        }

        var rawSegments = requestedPath.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var seg in rawSegments)
        {
            if (seg == "." || seg == "..")
            {
                throw new UnauthorizedAccessException("Odmowa dostępu: Niedozwolona sekwencja ścieżki.");
            }
            if (!isAdmin && seg.Contains('~'))
            {
                throw new UnauthorizedAccessException("Odmowa dostępu.");
            }
        }

        return rawSegments;
    }

    private static bool IsAdmin(AuthenticatedUser? user) =>
        user != null && string.Equals(user.Role, "admin", StringComparison.OrdinalIgnoreCase);

    private static bool HasAnyVisibleRecord(ProducerNode prod, bool isAdmin)
    {
        if (isAdmin) return prod.Files.Count > 0 || prod.Products.Count > 0;
        if (prod.Files.Any(f => !f.IsArchived && !f.IsAdminOnly)) return true;
        return prod.Products.Values.Any(list => list.Any(f => !f.IsArchived && !f.IsAdminOnly));
    }

    private static FileItemDto CreateDirItem(string name, string relPath, bool isArchived = false, bool isAdminOnly = false) =>
        new(name, relPath, relPath, true, "", null, "<DIR>", DateTime.MinValue, DateTime.MinValue, false, isArchived, isAdminOnly);

    private static FileItemDto CreateFileItem(CatalogRecord rec, string relPath)
    {
        var ext = Path.GetExtension(rec.FileName).TrimStart('.').ToLowerInvariant();
        return new FileItemDto(
            Name: rec.FileName,
            Path: relPath,
            RelativePath: relPath,
            IsDirectory: false,
            Extension: ext,
            SizeBytes: null,
            FormattedSize: "-",
            DateModified: DateTime.MinValue,
            DateCreated: DateTime.MinValue,
            IsHidden: false,
            IsArchived: rec.IsArchived,
            IsAdminOnly: rec.IsAdminOnly
        );
    }

    private static DirectoryListResult BuildDirectoryResult(string currentRel, string? parentRel, List<FileItemDto> items) =>
        new(
            CurrentPath: currentRel,
            RelativePath: currentRel,
            ParentPath: parentRel,
            RelativeParentPath: parentRel,
            Items: items,
            TotalFiles: items.Count(i => !i.IsDirectory),
            TotalDirectories: items.Count(i => i.IsDirectory),
            TotalSizeFormatted: $"{items.Count(i => !i.IsDirectory)} plików"
        );

    private static DirectoryListResult EmptyDirectoryResult(string[] segments)
    {
        string currentRel = "\\" + string.Join("\\", segments);
        string parentRel = segments.Length <= 1 ? "\\" : "\\" + string.Join("\\", segments[..^1]);
        return new DirectoryListResult(currentRel, currentRel, parentRel, parentRel, new List<FileItemDto>(), 0, 0, "0 plików");
    }

    private sealed record CatalogSnapshot(
        List<CatalogRecord> Records,
        Dictionary<string, ProducerNode> Producers,
        DateTime LastRefreshedUtc,
        string? LastError)
    {
        public static readonly CatalogSnapshot Empty = new(
            new List<CatalogRecord>(),
            new Dictionary<string, ProducerNode>(StringComparer.OrdinalIgnoreCase),
            DateTime.MinValue,
            null);
    }

    private sealed class ProducerNode(string name)
    {
        public string Name { get; } = name;
        public List<CatalogRecord> Files { get; } = new();
        public Dictionary<string, List<CatalogRecord>> Products { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
