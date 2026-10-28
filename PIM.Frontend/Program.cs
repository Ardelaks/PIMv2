using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Configure Forwarded Headers for reverse proxy / IIS / ARR support (F-03)
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    // Nie czyścimy KnownNetworks ani KnownProxies - domyślnie ufamy wyłącznie pętli zwrotnej (localhost).
    // Opcjonalne dodatkowe zaufane adresy IP proxy z konfiguracji:
    var configuredProxies = builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>();
    if (configuredProxies != null)
    {
        foreach (var p in configuredProxies)
        {
            if (System.Net.IPAddress.TryParse(p, out var ip))
                options.KnownProxies.Add(ip);
        }
    }
});

// QA-FE-3 (S-13): Standardowa konfiguracja nagłówka HSTS (Strict-Transport-Security)
builder.Services.AddHsts(options =>
{
    options.MaxAge = TimeSpan.FromDays(365);
    options.IncludeSubDomains = true;
});

// QA-FE-1 (Q-07): Hybrydowa konfiguracja HttpClient dla Gateway
builder.Services.AddHttpClient("BackendClient", (sp, client) =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var baseUrl = config["BackendApi:BaseUrl"];
    if (string.IsNullOrWhiteSpace(baseUrl))
    {
        throw new InvalidOperationException("Brak skonfigurowanego adresu BackendApi:BaseUrl.");
    }
    client.BaseAddress = new Uri(baseUrl);
    client.Timeout = TimeSpan.FromMinutes(10);
});

// Configure Rate Limiting (F-04: Multi-tier GatewayLimiter with configurable thresholds)
builder.Services.AddRateLimiter(options =>
{
    var rateLimitConfig = builder.Configuration.GetSection("RateLimiting");
    int globalLimit = rateLimitConfig.GetValue<int>("GlobalLimitPerMinute", 600);
    int uploadLimit = rateLimitConfig.GetValue<int>("UploadLimitPerMinute", 60);
    int loginLimit = rateLimitConfig.GetValue<int>("LoginLimitPerMinute", 3);
    int searchLimit = rateLimitConfig.GetValue<int>("SearchLimitPerMinute", 60);

    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        await context.HttpContext.Response.WriteAsJsonAsync(new
        {
            success = false,
            message = "Przekroczono limit zapytań do serwera (Rate Limiting). Spróbuj ponownie za chwilę."
        }, token);
    };

    options.AddPolicy("GatewayLimiter", httpContext =>
    {
        var ip = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var path = httpContext.Request.Path.Value?.ToLowerInvariant() ?? "";

        var (prefix, limit) = path switch
        {
            "/api/fs/login" => ("login", loginLimit),
            "/api/fs/upload" => ("upload", uploadLimit),
            var p when p.StartsWith("/api/fs/products/search") || p.StartsWith("/api/fs/search") => ("search", searchLimit),
            _ => ("global", globalLimit)
        };

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: $"{prefix}_{ip}",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
    });
});

builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 100 * 1024 * 1024; // 100 MB
});

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 100 * 1024 * 1024; // 100 MB
});

var app = builder.Build();

// Walidacja konfiguracji bezpieczeństwa przy starcie aplikacji (Fail-Closed)
var configuredFrontendApiKey = app.Configuration["BackendApi:ApiKey"];
if (string.IsNullOrWhiteSpace(configuredFrontendApiKey) || configuredFrontendApiKey.Length < 16)
{
    throw new InvalidOperationException("Krytyczny błąd konfiguracji: 'BackendApi:ApiKey' nie jest skonfigurowany lub jest krótszy niż 16 znaków. Skonfiguruj zmienną środowiskową 'BackendApi__ApiKey'.");
}

// QA-FE-1 (Q-07): Hybrydowa walidacja adresu BackendApi:BaseUrl w środowisku produkcyjnym
var configuredBackendBaseUrl = app.Configuration["BackendApi:BaseUrl"];
if (string.IsNullOrWhiteSpace(configuredBackendBaseUrl))
{
    throw new InvalidOperationException("Brak skonfigurowanego adresu BackendApi:BaseUrl.");
}

if (!Uri.TryCreate(configuredBackendBaseUrl, UriKind.Absolute, out var uri))
{
    throw new InvalidOperationException("Krytyczny błąd konfiguracji: BackendApi:BaseUrl musi być poprawnym adresem URI.");
}

if (app.Environment.IsProduction())
{
    bool isLoopback = uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
    if (!isLoopback && uri.Scheme != Uri.UriSchemeHttps)
    {
        throw new InvalidOperationException(
            $"W środowisku produkcyjnym komunikacja ze zdalnym serwerem Backend ({uri.Host}) wymaga protokołu HTTPS.");
    }
}

if (!app.Environment.IsDevelopment())
{
    if (configuredFrontendApiKey.Contains("DEV-ONLY", StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException("Krytyczny błąd bezpieczeństwa: Wykryto deweloperski klucz (DEV-ONLY) 'BackendApi:ApiKey' w środowisku innym niż Development. Zdefiniuj bezpieczny klucz produkcyjny w zmiennej środowiskowej 'BackendApi__ApiKey'.");
    }
}

// Forwarded Headers Middleware (must be first to ensure correct Client IP for Rate Limiting)
app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

// Security Headers Middleware (OWASP Defense-in-Depth)
app.Use(async (context, next) =>
{
    context.Response.Headers.Append("X-Frame-Options", "SAMEORIGIN");
    context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
    context.Response.Headers.Append("Referrer-Policy", "strict-origin-when-cross-origin");
    context.Response.Headers.Append("X-XSS-Protection", "0");
    // QA-FE-3 (S-13): Nagłówek Strict-Transport-Security zarządzany przez app.UseHsts()
    context.Response.Headers.Append("Content-Security-Policy", 
        "default-src 'self'; " +
        "script-src 'self'; " +
        "style-src 'self' 'unsafe-inline'; " +
        "font-src 'self' data:; " +
        "img-src 'self' blob: data:; " +
        "media-src 'self' blob:; " +
        "frame-src 'self' blob:; " +
        "worker-src 'self' blob:; " +
        "connect-src 'self'; " +
        "frame-ancestors 'self'; " +
        "object-src 'none'; " +
        "base-uri 'none'; " +
        "form-action 'self';");
    await next();
});

app.UseRateLimiter();
app.UseDefaultFiles();
app.UseStaticFiles();

// Gateway Reverse Proxy Endpoint for /api/fs/*
app.Map("/api/fs/{**catchAll}", async (HttpContext context, IHttpClientFactory httpClientFactory, IConfiguration config) =>
{
    var path = context.Request.Path.Value?.ToLowerInvariant() ?? "";

    // FE-5: Ochrona CSRF - weryfikacja nagłówka X-Requested-With: pim dla wszystkich metod mutujących stan
    if (HttpMethods.IsPost(context.Request.Method) || 
        HttpMethods.IsPut(context.Request.Method) || 
        HttpMethods.IsPatch(context.Request.Method) || 
        HttpMethods.IsDelete(context.Request.Method))
    {
        var csrf = context.Request.Headers["X-Requested-With"].FirstOrDefault();
        if (csrf != "pim")
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new 
            { 
                success = false, 
                message = "Brak wymaganego nagłówka ochrony CSRF." 
            });
            return;
        }
    }

    // FE-6: Sprawdzenie sesji dla endpointów chronionych (wszystkich oprócz /login i /version)
    string? sessionToken = null;
    if (path != "/api/fs/login" && path != "/api/fs/version")
    {
        // Odczyt ciasteczka __Host-pim
        sessionToken = context.Request.Cookies["__Host-pim"];
        var authHeader = context.Request.Headers["Authorization"].FirstOrDefault();

        // Jeśli brak ciasteczka i brak nagłówka Authorization -> 401 Unauthorized
        if (string.IsNullOrWhiteSpace(sessionToken) &&
            (string.IsNullOrWhiteSpace(authHeader) || !authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new
            {
                success = false,
                message = "Brak autoryzacji użytkownika. Zaloguj się, aby uzyskać dostęp."
            });
            return;
        }
    }
    else
    {
        // Dla /version lub /login pobierz ciasteczko, jeśli zostało przesłane
        sessionToken = context.Request.Cookies["__Host-pim"];
    }

    var backendBaseUrl = config["BackendApi:BaseUrl"];
    if (string.IsNullOrWhiteSpace(backendBaseUrl))
    {
        throw new InvalidOperationException("Krytyczny błąd konfiguracji: brak zdefiniowanego adresu BackendApi:BaseUrl.");
    }
    var apiKey = config["BackendApi:ApiKey"];
    if (string.IsNullOrWhiteSpace(apiKey))
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new
        {
            success = false,
            message = "Błąd konfiguracji Gateway: brak zdefiniowanego klucza BackendApi:ApiKey."
        });
        return;
    }

    var requestPathAndQuery = context.Request.Path + context.Request.QueryString;
    var targetUri = new Uri(new Uri(backendBaseUrl), requestPathAndQuery);

    var client = httpClientFactory.CreateClient("BackendClient");
    using var requestMessage = new HttpRequestMessage(new HttpMethod(context.Request.Method), targetUri);

    // QA-FE-4 (S-15): Ścisła allowlista nagłówków żądań przesyłanych do Backendu
    var allowedRequestHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Accept",
        "Accept-Language",
        "Range",
        "If-None-Match",
        "If-Modified-Since",
        "X-Requested-With"
    };

    foreach (var header in context.Request.Headers)
    {
        if (allowedRequestHeaders.Contains(header.Key))
        {
            requestMessage.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
        }
    }

    // FE-6: Wstrzyknięcie nagłówka Authorization: Bearer <token> na podstawie ciasteczka __Host-pim
    if (!string.IsNullOrWhiteSpace(sessionToken))
    {
        requestMessage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sessionToken);
    }
    else
    {
        // Jeśli przyszedł bezpośredni nagłówek Authorization, przekaż go
        var authHeader = context.Request.Headers["Authorization"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(authHeader))
        {
            requestMessage.Headers.TryAddWithoutValidation("Authorization", authHeader);
        }
    }

    // Attach X-API-Key header for Backend auth
    requestMessage.Headers.Remove("X-API-Key");
    requestMessage.Headers.Add("X-API-Key", apiKey);

    // Attach trusted client IP header for Backend lockout/audit (M-5)
    requestMessage.Headers.Remove("X-PIM-Client-IP");
    requestMessage.Headers.Add("X-PIM-Client-IP", context.Connection.RemoteIpAddress?.ToString() ?? "unknown");

    // Copy body for POST / PUT / PATCH
    if (HttpMethods.IsPost(context.Request.Method) || HttpMethods.IsPut(context.Request.Method) || HttpMethods.IsPatch(context.Request.Method))
    {
        requestMessage.Content = new StreamContent(context.Request.Body);
        if (context.Request.ContentType != null)
        {
            requestMessage.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(context.Request.ContentType);
        }
        if (context.Request.ContentLength != null)
        {
            requestMessage.Content.Headers.ContentLength = context.Request.ContentLength;
        }
    }

    // QA-FE-2 (Q-06): Dedykowane timeouty HttpClient w Gateway per typ operacji:
    // 15s dla tras szybkich (/ls, /meta, /text, /products/search), 30s dla dyskowych (/search), 120s dla transmisji (/raw, /upload)
    var timeout = path switch
    {
        var p when p.StartsWith("/api/fs/raw") || p.StartsWith("/api/fs/upload") => TimeSpan.FromSeconds(120),
        var p when p.StartsWith("/api/fs/search") && !p.StartsWith("/api/fs/products/search") => TimeSpan.FromSeconds(30),
        _ => TimeSpan.FromSeconds(15)
    };

    using var timeoutCts = new CancellationTokenSource(timeout);
    using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, timeoutCts.Token);

    try
    {
        using var responseMessage = await client.SendAsync(requestMessage, HttpCompletionOption.ResponseHeadersRead, linkedCts.Token);

        // FE-6: Specjalna obsługa logowania (/api/fs/login):
        // Pobranie tokenu z JSON, usunięcie pola 'token' z ciała odpowiedzi i ustawienie ciasteczka __Host-pim
        if (path == "/api/fs/login" && responseMessage.IsSuccessStatusCode)
        {
            var responseContent = await responseMessage.Content.ReadAsStringAsync(linkedCts.Token);
            try
            {
                var jsonNode = JsonNode.Parse(responseContent);
                if (jsonNode is JsonObject jsonObj && jsonObj.ContainsKey("token"))
                {
                    var tokenValue = jsonObj["token"]?.ToString();
                    jsonObj.Remove("token"); // Usunięcie tokenu z odpowiedzi dla przeglądarki

                    if (!string.IsNullOrWhiteSpace(tokenValue))
                    {
                        context.Response.Cookies.Append("__Host-pim", tokenValue, new CookieOptions
                        {
                            HttpOnly = true,
                            Secure = true,
                            SameSite = SameSiteMode.Strict,
                            Path = "/",
                            MaxAge = TimeSpan.FromHours(1)
                        });
                    }

                    context.Response.StatusCode = (int)responseMessage.StatusCode;
                    context.Response.ContentType = "application/json; charset=utf-8";
                    await context.Response.WriteAsync(jsonObj.ToJsonString(), linkedCts.Token);
                    return;
                }
            }
            catch (Exception)
            {
                // W razie błędu parsowania przekaż oryginalną treść
            }

            context.Response.StatusCode = (int)responseMessage.StatusCode;
            context.Response.ContentType = responseMessage.Content.Headers.ContentType?.ToString() ?? "application/json; charset=utf-8";
            await context.Response.WriteAsync(responseContent, linkedCts.Token);
            return;
        }

        // FE-6: Obsługa wylogowania (/api/fs/logout) i wygasłych sesji:
        // Czyszczenie ciasteczka __Host-pim z przeglądarki
        if (path == "/api/fs/logout" || responseMessage.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            context.Response.Cookies.Delete("__Host-pim", new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                Path = "/"
            });
        }

        context.Response.StatusCode = (int)responseMessage.StatusCode;

        // QA-FE-4 (S-15): Ścisła allowlista nagłówków odpowiedzi kopiowanych do klienta (blokada nagłówków infrastrukturalnych)
        var blockedResponseHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Server",
            "Connection",
            "Keep-Alive",
            "Transfer-Encoding",
            "X-Powered-By"
        };

        foreach (var header in responseMessage.Headers)
        {
            if (!blockedResponseHeaders.Contains(header.Key))
            {
                context.Response.Headers[header.Key] = header.Value.ToArray();
            }
        }
        foreach (var header in responseMessage.Content.Headers)
        {
            if (!blockedResponseHeaders.Contains(header.Key))
            {
                context.Response.Headers[header.Key] = header.Value.ToArray();
            }
        }

        if (!context.Response.Headers.ContainsKey("Cache-Control"))
        {
            context.Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
        }

        await responseMessage.Content.CopyToAsync(context.Response.Body, linkedCts.Token);
    }
    catch (OperationCanceledException ex) when (!context.RequestAborted.IsCancellationRequested)
    {
        var errorId = Guid.NewGuid().ToString("N")[..8];
        app.Logger.LogWarning(ex, "Przekroczono limit czasu oczekiwania na odpowiedź serwera Backend (Gateway Timeout 504) dla ścieżki {Path}. ErrorId={ErrorId}", path, errorId);
        if (!context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status504GatewayTimeout;
            await context.Response.WriteAsJsonAsync(new
            {
                success = false,
                message = $"Przekroczono limit czasu oczekiwania na odpowiedź serwera Backend (Gateway Timeout 504). Kod: {errorId}",
                errorId = errorId
            });
        }
    }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
    {
        // Żądanie zostało przerwane przez przeglądarkę (np. nawigacja lub AbortController w UI)
    }
    catch (Exception ex)
    {
        var errorId = Guid.NewGuid().ToString("N")[..8];
        app.Logger.LogError(ex, "Błąd komunikacji z serwerem API (Backend). ErrorId={ErrorId}", errorId);
        if (!context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
            await context.Response.WriteAsJsonAsync(new
            {
                success = false,
                message = $"Błąd komunikacji z wewnętrznym serwerem API (Gateway 502). Kod: {errorId}",
                errorId = errorId
            });
        }
    }
}).RequireRateLimiting("GatewayLimiter");

app.Run();
