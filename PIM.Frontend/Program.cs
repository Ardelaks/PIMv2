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

builder.Services.AddHttpClient("BackendClient", (sp, client) =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var env = sp.GetRequiredService<IWebHostEnvironment>();
    var baseUrl = config["BackendApi:BaseUrl"];
    if (string.IsNullOrWhiteSpace(baseUrl))
    {
        if (env.IsProduction())
        {
            throw new InvalidOperationException("Krytyczny błąd konfiguracji produkcyjnej: BackendApi:BaseUrl musi być skonfigurowany jako poprawny adres HTTPS.");
        }
        baseUrl = "http://localhost:50086";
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

var configuredBackendBaseUrl = app.Configuration["BackendApi:BaseUrl"];
if (app.Environment.IsProduction())
{
    if (string.IsNullOrWhiteSpace(configuredBackendBaseUrl) || 
        !Uri.TryCreate(configuredBackendBaseUrl, UriKind.Absolute, out var uri) || 
        uri.Scheme != Uri.UriSchemeHttps)
    {
        throw new InvalidOperationException(
            "Krytyczny błąd konfiguracji produkcyjnej: BackendApi:BaseUrl musi być poprawnym adresem HTTPS.");
    }
}
else if (string.IsNullOrWhiteSpace(configuredBackendBaseUrl) && !app.Environment.IsDevelopment())
{
    throw new InvalidOperationException("Krytyczny błąd konfiguracji: 'BackendApi:BaseUrl' nie jest skonfigurowany.");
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
    context.Response.Headers.Append("Strict-Transport-Security", "max-age=31536000; includeSubDomains");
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
        if (app.Environment.IsProduction())
        {
            throw new InvalidOperationException("Krytyczny błąd konfiguracji produkcyjnej: BackendApi:BaseUrl musi być poprawnym adresem HTTPS.");
        }
        backendBaseUrl = "http://localhost:50086";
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

    // Forward incoming request headers except Host, Cookie, Authorization, and hop-by-hop headers
    foreach (var header in context.Request.Headers)
    {
        if (header.Key.Equals("Host", StringComparison.OrdinalIgnoreCase) ||
            header.Key.Equals("Cookie", StringComparison.OrdinalIgnoreCase) ||
            header.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase) ||
            header.Key.Equals("Connection", StringComparison.OrdinalIgnoreCase) ||
            header.Key.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
        {
            continue;
        }
        requestMessage.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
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
    }

    try
    {
        using var responseMessage = await client.SendAsync(requestMessage, HttpCompletionOption.ResponseHeadersRead, context.RequestAborted);

        // FE-6: Specjalna obsługa logowania (/api/fs/login):
        // Pobranie tokenu z JSON, usunięcie pola 'token' z ciała odpowiedzi i ustawienie ciasteczka __Host-pim
        if (path == "/api/fs/login" && responseMessage.IsSuccessStatusCode)
        {
            var responseContent = await responseMessage.Content.ReadAsStringAsync(context.RequestAborted);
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
                    await context.Response.WriteAsync(jsonObj.ToJsonString(), context.RequestAborted);
                    return;
                }
            }
            catch (Exception)
            {
                // W razie błędu parsowania przekaż oryginalną treść
            }

            context.Response.StatusCode = (int)responseMessage.StatusCode;
            context.Response.ContentType = responseMessage.Content.Headers.ContentType?.ToString() ?? "application/json; charset=utf-8";
            await context.Response.WriteAsync(responseContent, context.RequestAborted);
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

        foreach (var header in responseMessage.Headers)
        {
            context.Response.Headers[header.Key] = header.Value.ToArray();
        }
        foreach (var header in responseMessage.Content.Headers)
        {
            context.Response.Headers[header.Key] = header.Value.ToArray();
        }

        context.Response.Headers.Remove("transfer-encoding");
        if (!context.Response.Headers.ContainsKey("Cache-Control"))
        {
            context.Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
        }

        await responseMessage.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
    }
    catch (Exception ex)
    {
        var errorId = Guid.NewGuid().ToString("N")[..8];
        app.Logger.LogError(ex, "Błąd komunikacji z serwerem API (Backend). ErrorId={ErrorId}", errorId);
        context.Response.StatusCode = StatusCodes.Status502BadGateway;
        await context.Response.WriteAsJsonAsync(new
        {
            success = false,
            message = $"Błąd komunikacji z wewnętrznym serwerem API (Gateway 502). Kod: {errorId}"
        });
    }
}).RequireRateLimiting("GatewayLimiter");

app.Run();
