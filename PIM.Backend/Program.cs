using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PIMExplorer.Models;
using PIMExplorer.Services;

var builder = WebApplication.CreateBuilder(args);

// Register services
builder.Services.AddMemoryCache(options => options.SizeLimit = 2000);
builder.Services.AddSingleton<IOracleConnectionFactory, OracleConnectionFactory>();
builder.Services.AddSingleton<AmsiScanner>();
builder.Services.AddSingleton<FileSystemService>();
builder.Services.AddSingleton<AuthService>(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var oracleFactory = sp.GetRequiredService<IOracleConnectionFactory>();
    var logger = sp.GetRequiredService<ILogger<AuthService>>();
    // Dedykowana, odizolowana instancja cache bezpieczeństwa dla tokenów JWT i blokad logowania (BE-CACHE-1 / S-04)
    var securityCache = new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());
    return new AuthService(config, oracleFactory, securityCache, logger);
});
builder.Services.AddSingleton<FileUploadService>();

builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 100 * 1024 * 1024; // 100 MB
});

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 100 * 1024 * 1024; // 100 MB
});

var app = builder.Build();

// 1. Global Exception Handler jako pierwszy middleware w potoku ASP.NET Core (BE-2)
app.UseExceptionHandler(exceptionHandlerApp =>
{
    exceptionHandlerApp.Run(async context =>
    {
        var errorId = Guid.NewGuid().ToString("N")[..8];
        var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
        var exceptionFeature = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
        if (exceptionFeature != null)
        {
            logger.LogError(exceptionFeature.Error, "Nieobsłużony błąd serwera. ErrorId={ErrorId}", errorId);
        }

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsJsonAsync(new
        {
            success = false,
            message = "Wystąpił wewnętrzny błąd serwera. Skontaktuj się z administratorem.",
            errorId = errorId
        });
    });
});

// 2. Walidacja konfiguracji bezpieczeństwa przy starcie aplikacji (Startup Guards / Fail-Closed) (BE-1)
var configuredJwtSecret = app.Configuration["Backend:JwtSecret"];
if (string.IsNullOrWhiteSpace(configuredJwtSecret) || configuredJwtSecret.Length < 32)
{
    throw new InvalidOperationException("Krytyczny błąd konfiguracji: 'Backend:JwtSecret' nie jest skonfigurowany lub jest krótszy niż 32 znaki. Skonfiguruj zmienną środowiskową 'Backend__JwtSecret'.");
}

var configuredBackendApiKey = app.Configuration["Backend:ApiKey"];
if (string.IsNullOrWhiteSpace(configuredBackendApiKey) || configuredBackendApiKey.Length < 16)
{
    throw new InvalidOperationException("Krytyczny błąd konfiguracji: 'Backend:ApiKey' nie jest skonfigurowany lub jest krótszy niż 16 znaków. Skonfiguruj zmienną środowiskową 'Backend__ApiKey'.");
}

var configuredRootPath = app.Configuration["FileSystem:RootPath"];
if (string.IsNullOrWhiteSpace(configuredRootPath))
{
    throw new InvalidOperationException("Krytyczny błąd konfiguracji: 'FileSystem:RootPath' nie jest skonfigurowany. Zdefiniuj ścieżkę do udziału plików w konfiguracji lub zmiennej środowiskowej 'FileSystem__RootPath'.");
}

if (!app.Environment.IsDevelopment())
{
    if (configuredJwtSecret.Contains("DEV-ONLY", StringComparison.OrdinalIgnoreCase) ||
        configuredBackendApiKey.Contains("DEV-ONLY", StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException("Krytyczny błąd bezpieczeństwa: Wykryto deweloperskie klucze (DEV-ONLY) w środowisku produkcyjnym. Zdefiniuj silne klucze produkcyjne w zmiennych środowiskowych serwera.");
    }
}

// 3. Nagłówki bezpieczeństwa Defense-in-depth dla Backend API (F-15)
app.Use(async (context, next) =>
{
    context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
    context.Response.Headers.Append("X-Frame-Options", "DENY");
    context.Response.Headers.Append("Referrer-Policy", "no-referrer");
    await next();
});

// 4. Uwierzytelnianie między-serwerowe w stałym czasie za pomocą nagłówka X-API-Key
app.Use(async (context, next) =>
{
    var configuredApiKey = app.Configuration["Backend:ApiKey"];
    if (string.IsNullOrWhiteSpace(configuredApiKey))
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new { success = false, message = "Błąd konfiguracji serwera: brak zdefiniowanego Backend:ApiKey." });
        return;
    }

    if (!context.Request.Headers.TryGetValue("X-API-Key", out var extractedApiKey))
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(new { success = false, message = "Brak nagłówka autoryzacji serwerowej (X-API-Key)." });
        return;
    }

    byte[] configuredBytes = Encoding.UTF8.GetBytes(configuredApiKey);
    byte[] extractedBytes = Encoding.UTF8.GetBytes(extractedApiKey.ToString());

    if (configuredBytes.Length != extractedBytes.Length || !CryptographicOperations.FixedTimeEquals(configuredBytes, extractedBytes))
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(new { success = false, message = "Nieprawidłowy klucz API (X-API-Key)." });
        return;
    }

    await next();
});

// 5. Uwierzytelnianie sesji użytkownika za pomocą JWT Bearer dla chronionych endpointów
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value?.ToLowerInvariant() ?? "";

    // Publiczne endpointy, które nie wymagają tokenu Bearer (logowanie oraz wersja API)
    if (path == "/api/fs/login" || path == "/api/fs/version")
    {
        await next();
        return;
    }

    var authService = context.RequestServices.GetRequiredService<AuthService>();
    string? authHeader = context.Request.Headers["Authorization"].FirstOrDefault();
    string? token = null;

    if (!string.IsNullOrWhiteSpace(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
    {
        token = authHeader.Substring("Bearer ".Length).Trim();
    }

    if (string.IsNullOrWhiteSpace(token) || !authService.ValidateToken(token, out var authenticatedUser) || authenticatedUser == null)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(new
        {
            success = false,
            message = "Wymagane uwierzytelnienie użytkownika. Zaloguj się ponownie (Brak lub wygasły token sesji)."
        });
        return;
    }

    context.Items["User"] = authenticatedUser;
    await next();
});

// Grupa endpointów API
var api = app.MapGroup("/api/fs");

api.MapPost("/login", (HttpContext context, AuthService auth, LoginRequest req) =>
{
    // Odczyt zweryfikowanego adresu IP klienta przekazanego z bramki Frontend (BE-4 / M-5)
    var clientIp = context.Request.Headers["X-PIM-Client-IP"].FirstOrDefault();
    if (string.IsNullOrWhiteSpace(clientIp))
    {
        clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }

    var res = auth.Authenticate(req.Login, req.Password, clientIp);
    if (res.Success)
    {
        return Results.Ok(res);
    }
    return Results.BadRequest(res);
});

api.MapPost("/logout", (HttpContext context, AuthService auth) =>
{
    string? authHeader = context.Request.Headers["Authorization"].FirstOrDefault();
    if (!string.IsNullOrWhiteSpace(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
    {
        var token = authHeader.Substring("Bearer ".Length).Trim();
        auth.RevokeToken(token);
    }
    return Results.Ok(new { success = true, message = "Sesja została pomyślnie unieważniona." });
});

api.MapGet("/upload-types", (FileUploadService uploadService) =>
{
    var types = uploadService.GetAllowedFileTypes();
    return Results.Ok(types);
});

api.MapPost("/upload", async (HttpContext context, FileUploadService uploadService) =>
{
    if (!context.Request.HasFormContentType)
    {
        return Results.BadRequest(new { success = false, message = "Nieprawidłowy format żądania (wymagany multipart/form-data)." });
    }

    var currentUser = context.Items["User"] as AuthenticatedUser;
    if (currentUser == null)
    {
        return Results.Unauthorized();
    }

    if (!string.Equals(currentUser.Role, "admin", StringComparison.OrdinalIgnoreCase))
    {
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    try
    {
        var form = await context.Request.ReadFormAsync();
        var file = form.Files.FirstOrDefault();
        var targetPath = form["targetPath"].ToString();
        var fileType = form["fileType"].ToString();
        int folderDepth = int.TryParse(form["folderDepth"].ToString(), out var d) ? d : 0;

        if (file == null)
        {
            return Results.BadRequest(new { success = false, message = "Brak pliku do przesłania." });
        }

        var result = uploadService.ProcessFileUpload(file, targetPath, fileType, currentUser, folderDepth);
        if (result.Success)
        {
            return Results.Ok(result);
        }
        return Results.BadRequest(result);
    }
    catch (BadHttpRequestException)
    {
        int maxMb = uploadService.GetMaxFileSizeMB();
        return Results.BadRequest(new { success = false, message = $"Plik jest zbyt duży. Maksymalny rozmiar pliku to {maxMb} MB." });
    }
    catch (Exception ex)
    {
        var errorId = Guid.NewGuid().ToString("N")[..8];
        app.Logger.LogError(ex, "Błąd podczas przesyłania pliku. ErrorId={ErrorId}", errorId);
        return Results.BadRequest(new { success = false, message = $"Błąd serwera podczas przesyłania pliku. Kod błędu: {errorId}", errorId });
    }
});

api.MapPost("/archive", (HttpContext context, ArchiveRequest req, FileUploadService uploadService) =>
{
    var currentUser = context.Items["User"] as AuthenticatedUser;
    if (currentUser == null)
    {
        return Results.Unauthorized();
    }

    if (!string.Equals(currentUser.Role, "admin", StringComparison.OrdinalIgnoreCase))
    {
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    var result = uploadService.ArchiveFile(req.FilePath, currentUser);
    if (result.Success)
    {
        return Results.Ok(result);
    }
    return Results.BadRequest(result);
});

// Endpoint wersji API bez ujawniania fizycznej ścieżki zasobów rootPath (BE-7)
api.MapGet("/version", (IConfiguration config, FileUploadService uploadService) =>
{
    return Results.Ok(new
    {
        version = config["AppInfo:Version"] ?? "1.3.0",
        lastModified = config["AppInfo:LastModified"] ?? "2026-10-26 12:00:00",
        buildName = config["AppInfo:BuildName"] ?? "PIM.Backend",
        maxFileSizeMB = uploadService.GetMaxFileSizeMB()
    });
});

api.MapGet("/ls", (HttpContext context, FileSystemService fs, string? path) =>
{
    var currentUser = context.Items["User"] as AuthenticatedUser;
    try
    {
        var result = fs.GetDirectoryContents(path, currentUser);
        return Results.Ok(result);
    }
    catch (UnauthorizedAccessException)
    {
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }
    catch (Exception ex)
    {
        var errorId = Guid.NewGuid().ToString("N")[..8];
        app.Logger.LogError(ex, "Błąd podczas odczytu zawartości katalogu. ErrorId={ErrorId}", errorId);
        return Results.BadRequest(new { success = false, message = $"Wystąpił błąd serwera podczas odczytu katalogu. Kod: {errorId}", errorId });
    }
});

api.MapGet("/search", (HttpContext context, FileSystemService fs, string? path, string query, int? limit) =>
{
    var currentUser = context.Items["User"] as AuthenticatedUser;
    try
    {
        // Blokada Path Traversal w parametrze wyszukiwania (BE-SEARCH-1 / S-01)
        if (!string.IsNullOrEmpty(query))
        {
            if (query.Contains('\\') || query.Contains('/') || query.Contains(':') || query.Contains("..") || query.Contains('\0') ||
                query.IndexOfAny(Path.GetInvalidFileNameChars().Where(c => c != '*' && c != '?').ToArray()) >= 0)
            {
                return Results.BadRequest(new { success = false, message = "Nieprawidłowy parametr wyszukiwania (query zawiera niedozwolone znaki lub sekwencję traversalu)." });
            }
        }

        int safeLimit = Math.Clamp(limit ?? 500, 1, 1000);
        var result = fs.SearchSubdirectories(path, query, currentUser, safeLimit);
        return Results.Ok(result);
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { success = false, message = ex.Message });
    }
    catch (UnauthorizedAccessException)
    {
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }
    catch (Exception ex)
    {
        var errorId = Guid.NewGuid().ToString("N")[..8];
        app.Logger.LogError(ex, "Błąd podczas przeszukiwania katalogów. ErrorId={ErrorId}", errorId);
        return Results.BadRequest(new { success = false, message = $"Wystąpił błąd serwera podczas wyszukiwania. Kod: {errorId}", errorId });
    }
});

// Endpoint szybkiego wyszukiwania towarów w bazie Oracle z bezpośrednim skokiem SMB (BE-SEARCH-OPT-1, BE-SEARCH-CACHE-1)
api.MapGet("/products/search", (HttpContext context, FileSystemService fs, string? q, int? limit) =>
{
    if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2)
    {
        return Results.BadRequest(new { success = false, message = "Fraza wyszukiwania musi zawierać co najmniej 2 znaki." });
    }

    try
    {
        int safeLimit = Math.Clamp(limit ?? 25, 1, 100);
        var results = fs.SearchProducts(q.Trim(), safeLimit);
        return Results.Ok(results);
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { success = false, message = ex.Message });
    }
    catch (Exception ex)
    {
        var errorId = Guid.NewGuid().ToString("N")[..8];
        app.Logger.LogError(ex, "Błąd szybkiego wyszukiwania towarów. Query={Query}, ErrorId={ErrorId}", q, errorId);
        return Results.Json(new { success = false, message = $"Wystąpił błąd serwera podczas wyszukiwania towarów. Kod: {errorId}", errorId }, statusCode: StatusCodes.Status500InternalServerError);
    }
});

api.MapGet("/meta", (HttpContext context, FileSystemService fs, string path) =>
{
    var currentUser = context.Items["User"] as AuthenticatedUser;
    try
    {
        string validatedPath = fs.ValidateAndResolvePath(path);
        fs.EnsureVisibleTo(validatedPath, currentUser);
        var meta = fs.GetFileMetadata(validatedPath);
        return Results.Ok(meta);
    }
    catch (UnauthorizedAccessException)
    {
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }
    catch (FileNotFoundException)
    {
        return Results.NotFound(new { success = false, message = "Wskazany plik nie istnieje." });
    }
    catch (Exception ex)
    {
        var errorId = Guid.NewGuid().ToString("N")[..8];
        app.Logger.LogError(ex, "Błąd pobierania metadanych pliku. ErrorId={ErrorId}", errorId);
        return Results.NotFound(new { success = false, message = $"Nie znaleziono pliku lub wystąpił błąd serwera. Kod: {errorId}", errorId });
    }
});

api.MapGet("/sha256", (HttpContext context, FileSystemService fs, string path) =>
{
    var currentUser = context.Items["User"] as AuthenticatedUser;
    try
    {
        string validatedPath = fs.ValidateAndResolvePath(path, mustExist: true);
        fs.EnsureVisibleTo(validatedPath, currentUser);
        var hash = fs.ComputeSha256(validatedPath);
        return Results.Ok(new { hash });
    }
    catch (UnauthorizedAccessException)
    {
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }
    catch (FileNotFoundException)
    {
        return Results.NotFound(new { success = false, message = "Wskazany plik nie istnieje." });
    }
    catch (Exception ex)
    {
        var errorId = Guid.NewGuid().ToString("N")[..8];
        app.Logger.LogError(ex, "Błąd obliczania skrótu SHA-256. ErrorId={ErrorId}", errorId);
        return Results.BadRequest(new { success = false, message = $"Błąd serwera podczas obliczania sumy kontrolnej. Kod: {errorId}", errorId });
    }
});

api.MapGet("/text", (HttpContext context, FileSystemService fs, string path) =>
{
    var currentUser = context.Items["User"] as AuthenticatedUser;
    try
    {
        string validatedPath = fs.ValidateAndResolvePath(path, mustExist: true);
        fs.EnsureVisibleTo(validatedPath, currentUser);
        var (content, isTruncated) = fs.ReadTextPreview(validatedPath);
        return Results.Ok(new { content, isTruncated });
    }
    catch (UnauthorizedAccessException)
    {
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }
    catch (FileNotFoundException)
    {
        return Results.NotFound(new { success = false, message = "Wskazany plik nie istnieje." });
    }
    catch (Exception ex)
    {
        var errorId = Guid.NewGuid().ToString("N")[..8];
        app.Logger.LogError(ex, "Błąd podglądu tekstu. ErrorId={ErrorId}", errorId);
        return Results.BadRequest(new { success = false, message = $"Błąd serwera podczas odczytu pliku. Kod: {errorId}", errorId });
    }
});

// Ścisła biała lista formatów bezpiecznych do bezpośredniego podglądu inline w przeglądarce (F-12)
var inlineSafeExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    ".pdf", ".jpg", ".jpeg", ".png", ".webp", ".gif", ".tif", ".tiff",
    ".txt", ".csv", ".json", ".mp3", ".mp4", ".webm"
};

api.MapGet("/raw", (HttpContext context, FileSystemService fs, ILogger<Program> logger, string path) =>
{
    var currentUser = context.Items["User"] as AuthenticatedUser;
    try
    {
        string validatedPath = fs.ValidateAndResolvePath(path, mustExist: true);
        fs.EnsureVisibleTo(validatedPath, currentUser);
        var contentType = fs.GetMimeType(validatedPath);

        // Nagłówki bezpieczeństwa i ochrony buforowania dla serwowanej zawartości (OWASP / F-12 / BE-RAW-1)
        context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
        context.Response.Headers.Append("Content-Security-Policy", "sandbox; default-src 'none'");
        context.Response.Headers.Append("Cache-Control", "no-store, no-cache, must-revalidate");

        string ext = Path.GetExtension(validatedPath).ToLowerInvariant();
        if (!inlineSafeExtensions.Contains(ext))
        {
            // Pliki aktywne lub potencjalnie niebezpieczne wymuszają pobieranie jako załącznik
            return Results.File(validatedPath, contentType: "application/octet-stream", fileDownloadName: Path.GetFileName(validatedPath));
        }

        var contentDisposition = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline");
        contentDisposition.SetHttpFileName(Path.GetFileName(validatedPath));
        context.Response.Headers.ContentDisposition = contentDisposition.ToString();
        return Results.File(validatedPath, contentType: contentType, enableRangeProcessing: true);
    }
    catch (UnauthorizedAccessException)
    {
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }
    catch (FileNotFoundException)
    {
        return Results.NotFound(new { success = false, message = "Żądany plik nie został odnaleziony." });
    }
    catch (Exception ex)
    {
        var errorId = Guid.NewGuid().ToString("N")[..8];
        logger.LogError(ex, "Błąd odczytu/strumieniowania pliku w /raw. Path={Path}, ErrorId={ErrorId}", path, errorId);
        return Results.Json(new { success = false, message = $"Błąd odczytu pliku z serwera. Kod błędu: {errorId}", errorId }, statusCode: StatusCodes.Status500InternalServerError);
    }
});

app.Run();
