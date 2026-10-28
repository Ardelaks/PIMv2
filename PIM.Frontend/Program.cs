using System.Net.Http.Headers;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Forwarded Headers for reverse proxy / IIS / ARR support (F-03)
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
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

// Standard HSTS configuration (S-13)
builder.Services.AddHsts(options =>
{
    options.MaxAge = TimeSpan.FromDays(365);
    options.IncludeSubDomains = true;
});

// Razor Pages + Cookie Auth + Session (DoPolmarkus pattern)
builder.Services.AddRazorPages();
builder.Services.AddAuthentication("PimCookieAuth")
    .AddCookie("PimCookieAuth", options =>
    {
        options.Cookie.Name = "PimCookieAuth";
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/AccessDenied";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.ExpireTimeSpan = TimeSpan.FromMinutes(60);
        options.SlidingExpiration = true;
    });

builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.Cookie.Name = ".PIM.Session";
    options.IdleTimeout = TimeSpan.FromMinutes(60);
    options.Cookie.IsEssential = true;
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
});
builder.Services.AddHttpContextAccessor();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
});

// Hybrid BackendClient configuration (Q-07)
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

// Multi-tier Rate Limiting (F-04)
builder.Services.AddRateLimiter(options =>
{
    var rateLimitConfig = builder.Configuration.GetSection("RateLimiting");
    int globalLimit = rateLimitConfig.GetValue<int>("GlobalLimitPerMinute", 600);
    int uploadLimit = rateLimitConfig.GetValue<int>("UploadLimitPerMinute", 60);
    int loginLimit = rateLimitConfig.GetValue<int>("LoginLimitPerMinute", 5);
    int searchLimit = rateLimitConfig.GetValue<int>("SearchLimitPerMinute", 120);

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
            "/account/login" or "/api/fs/login" => ("login", loginLimit),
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
    options.MultipartBodyLengthLimit = 100 * 1024 * 1024;
});

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 100 * 1024 * 1024;
});

var app = builder.Build();

// Startup Guards (Fail-Closed)
var configuredFrontendApiKey = app.Configuration["BackendApi:ApiKey"];
if (string.IsNullOrWhiteSpace(configuredFrontendApiKey) || configuredFrontendApiKey.Length < 16)
{
    throw new InvalidOperationException("Krytyczny błąd konfiguracji: 'BackendApi:ApiKey' nie jest skonfigurowany lub jest krótszy niż 16 znaków. Skonfiguruj zmienną środowiskową 'BackendApi__ApiKey'.");
}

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
        throw new InvalidOperationException("Krytyczny błąd bezpieczeństwa: Wykryto deweloperski klucz (DEV-ONLY) 'BackendApi:ApiKey' w środowisku innym niż Development.");
    }
}

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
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
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseSession();

app.MapRazorPages().RequireRateLimiting("GatewayLimiter");

// BFF API Proxy Endpoint for /api/fs/* (reads JWT from server-side HttpContext.Session)
app.Map("/api/fs/{**catchAll}", async (HttpContext context, IHttpClientFactory httpClientFactory, IConfiguration config) =>
{
    var path = context.Request.Path.Value?.ToLowerInvariant() ?? "";

    // CSRF protection for mutating API requests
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

    string? sessionToken = context.Session.GetString("TokenJWT");
    if (path != "/api/fs/version")
    {
        if (context.User.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(sessionToken))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new
            {
                success = false,
                message = "Brak autoryzacji użytkownika. Zaloguj się ponownie."
            });
            return;
        }
    }

    var backendBaseUrl = config["BackendApi:BaseUrl"]
        ?? throw new InvalidOperationException("Brak zdefiniowanego adresu BackendApi:BaseUrl.");
    var apiKey = config["BackendApi:ApiKey"];
    if (string.IsNullOrWhiteSpace(apiKey))
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new { success = false, message = "Błąd konfiguracji Gateway." });
        return;
    }

    var requestPathAndQuery = context.Request.Path + context.Request.QueryString;
    var targetUri = new Uri(new Uri(backendBaseUrl), requestPathAndQuery);

    var client = httpClientFactory.CreateClient("BackendClient");
    using var requestMessage = new HttpRequestMessage(new HttpMethod(context.Request.Method), targetUri);

    var allowedRequestHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Accept", "Accept-Language", "Range", "If-None-Match", "If-Modified-Since", "X-Requested-With"
    };

    foreach (var header in context.Request.Headers)
    {
        if (allowedRequestHeaders.Contains(header.Key))
        {
            requestMessage.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
        }
    }

    if (!string.IsNullOrWhiteSpace(sessionToken))
    {
        requestMessage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sessionToken);
    }

    requestMessage.Headers.Remove("X-API-Key");
    requestMessage.Headers.Add("X-API-Key", apiKey);

    requestMessage.Headers.Remove("X-PIM-Client-IP");
    requestMessage.Headers.Add("X-PIM-Client-IP", context.Connection.RemoteIpAddress?.ToString() ?? "unknown");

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

    var timeout = path switch
    {
        var p when p.StartsWith("/api/fs/raw") || p.StartsWith("/api/fs/upload") || p.StartsWith("/api/fs/catalog/refresh") => TimeSpan.FromSeconds(120),
        var p when p.StartsWith("/api/fs/search") && !p.StartsWith("/api/fs/products/search") => TimeSpan.FromSeconds(30),
        _ => TimeSpan.FromSeconds(15)
    };

    using var timeoutCts = new CancellationTokenSource(timeout);
    using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, timeoutCts.Token);

    try
    {
        using var responseMessage = await client.SendAsync(requestMessage, HttpCompletionOption.ResponseHeadersRead, linkedCts.Token);

        context.Response.StatusCode = (int)responseMessage.StatusCode;

        var blockedResponseHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Server", "Connection", "Keep-Alive", "Transfer-Encoding", "X-Powered-By"
        };

        foreach (var header in responseMessage.Headers)
        {
            if (!blockedResponseHeaders.Contains(header.Key))
                context.Response.Headers[header.Key] = header.Value.ToArray();
        }
        foreach (var header in responseMessage.Content.Headers)
        {
            if (!blockedResponseHeaders.Contains(header.Key))
                context.Response.Headers[header.Key] = header.Value.ToArray();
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
        app.Logger.LogWarning(ex, "Gateway Timeout 504 dla ścieżki {Path}. ErrorId={ErrorId}", path, errorId);
        if (!context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status504GatewayTimeout;
            await context.Response.WriteAsJsonAsync(new
            {
                success = false,
                message = $"Przekroczono limit czasu oczekiwania na odpowiedź serwera Backend (504). Kod: {errorId}",
                errorId
            });
        }
    }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
    {
        // Cancelled by client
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
                message = $"Błąd komunikacji z wewnętrznym serwerem API (502). Kod: {errorId}",
                errorId
            });
        }
    }
}).RequireRateLimiting("GatewayLimiter");

app.Run();
