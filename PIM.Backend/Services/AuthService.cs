using System;
using System.Collections.Generic;
using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Oracle.ManagedDataAccess.Client;
using PIMExplorer.Models;

namespace PIMExplorer.Services;

public record LoginRequest(string Login, string Password);
public record LoginResponse(bool Success, string Message, string? Username = null, string? Role = null, long? Nopr = null, string? Token = null, string? ErrorId = null);
public record AuthenticatedUser(string Username, string Role, long Nopr);

public class AuthService
{
    private readonly IConfiguration _configuration;
    private readonly IOracleConnectionFactory _oracleFactory;
    private readonly IMemoryCache _cache;
    private readonly ILogger<AuthService> _logger;
    private static readonly TimeSpan LockoutWindow = TimeSpan.FromMinutes(5);
    private const int MaxFailedAttempts = 5;

    public AuthService(
        IConfiguration configuration,
        IOracleConnectionFactory oracleFactory,
        IMemoryCache cache,
        ILogger<AuthService> logger)
    {
        _configuration = configuration;
        _oracleFactory = oracleFactory;
        _cache = cache;
        _logger = logger;
    }

    private byte[] GetJwtSecretKey()
    {
        var secret = _configuration["Backend:JwtSecret"];
        if (string.IsNullOrWhiteSpace(secret) || secret.Length < 32)
            throw new InvalidOperationException(
                "Krytyczny błąd konfiguracji: Backend:JwtSecret nie jest skonfigurowany lub jest krótszy niż 32 znaki.");
        return SHA256.HashData(Encoding.UTF8.GetBytes(secret));
    }

    /// <summary>
    /// Generates a signed, tamper-proof Bearer token (JWT HS256) valid for 60 minutes with unique jti, iss and aud (BE-6).
    /// </summary>
    public string GenerateToken(string username, string role, long nopr)
    {
        var header = new { alg = "HS256", typ = "JWT" };
        var now = DateTimeOffset.UtcNow;
        var payload = new
        {
            jti = Guid.NewGuid().ToString("N"),
            iss = "PIM.Backend",
            aud = "PIM.Frontend",
            sub = username,
            role = role,
            nopr = nopr,
            iat = now.ToUnixTimeSeconds(),
            exp = now.AddMinutes(60).ToUnixTimeSeconds() // 60 min TTL (BE-6)
        };

        string headerJson = JsonSerializer.Serialize(header);
        string payloadJson = JsonSerializer.Serialize(payload);

        string headerEncoded = Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson));
        string payloadEncoded = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));

        string dataToSign = $"{headerEncoded}.{payloadEncoded}";
        byte[] key = GetJwtSecretKey();
        using var hmac = new HMACSHA256(key);
        byte[] signature = hmac.ComputeHash(Encoding.UTF8.GetBytes(dataToSign));
        string signatureEncoded = Base64UrlEncode(signature);

        return $"{dataToSign}.{signatureEncoded}";
    }

    /// <summary>
    /// Validates Bearer token signature, expiration (mandatory exp), iss, aud, alg and revocation in constant time (BE-6).
    /// </summary>
    public bool ValidateToken(string? token, out AuthenticatedUser? user)
    {
        user = null;
        if (string.IsNullOrWhiteSpace(token)) return false;

        var parts = token.Split('.');
        if (parts.Length != 3) return false;

        string headerEncoded = parts[0];
        string payloadEncoded = parts[1];
        string signatureEncoded = parts[2];

        try
        {
            // 1. Walidacja nagłówka JWT (alg == HS256, typ == JWT) (BE-6)
            byte[] headerBytes = Base64UrlDecode(headerEncoded);
            using var headerDoc = JsonDocument.Parse(headerBytes);
            var headerRoot = headerDoc.RootElement;

            if (!headerRoot.TryGetProperty("alg", out var algProp) || !string.Equals(algProp.GetString(), "HS256", StringComparison.Ordinal))
            {
                return false;
            }

            if (!headerRoot.TryGetProperty("typ", out var typProp) || !string.Equals(typProp.GetString(), "JWT", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // 2. Stałoczasowa weryfikacja kryptograficznego podpisu HMAC-SHA256
            string dataToSign = $"{headerEncoded}.{payloadEncoded}";
            byte[] key = GetJwtSecretKey();
            using var hmac = new HMACSHA256(key);
            byte[] expectedSigBytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(dataToSign));
            byte[] providedSigBytes = Base64UrlDecode(signatureEncoded);

            if (expectedSigBytes.Length != providedSigBytes.Length ||
                !CryptographicOperations.FixedTimeEquals(expectedSigBytes, providedSigBytes))
            {
                return false;
            }

            // 3. Walidacja claims w payloadzie (iss, aud, exp) (BE-6)
            byte[] payloadBytes = Base64UrlDecode(payloadEncoded);
            using var doc = JsonDocument.Parse(payloadBytes);
            var root = doc.RootElement;

            // Wymuszona walidacja claimu iss ("PIM.Backend")
            if (!root.TryGetProperty("iss", out var issProp) || !string.Equals(issProp.GetString(), "PIM.Backend", StringComparison.Ordinal))
            {
                return false;
            }

            // Wymuszona walidacja claimu aud ("PIM.Frontend")
            if (!root.TryGetProperty("aud", out var audProp) || !string.Equals(audProp.GetString(), "PIM.Frontend", StringComparison.Ordinal))
            {
                return false;
            }

            // Wymuszona obecność i walidacja claimu exp (mandatory exp claim)
            if (!root.TryGetProperty("exp", out var expProp))
            {
                return false; // Odrzucenie tokenu bez exp (BE-6)
            }

            long exp = expProp.GetInt64();
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (now > exp)
            {
                return false; // Token wygasł
            }

            // 4. Sprawdzenie unieważnienia na czarnej liście IMemoryCache (po jti lub sygnaturze)
            if (root.TryGetProperty("jti", out var jtiProp))
            {
                string jti = jtiProp.GetString() ?? "";
                if (!string.IsNullOrEmpty(jti) && _cache.TryGetValue($"revoked_jti_{jti}", out _))
                {
                    return false;
                }
            }
            else if (_cache.TryGetValue($"revoked_{signatureEncoded}", out _))
            {
                return false;
            }

            string sub = root.GetProperty("sub").GetString() ?? "unknown";
            string rawRole = root.TryGetProperty("role", out var rProp) ? (rProp.GetString() ?? "user") : "user";
            string role = string.Equals(rawRole, "admin", StringComparison.OrdinalIgnoreCase) ? "admin" : "user";
            long nopr = root.TryGetProperty("nopr", out var noprProp) ? noprProp.GetInt64() : 0;

            user = new AuthenticatedUser(sub, role, nopr);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Revokes an active Bearer token and stores its jti/signature in bounded memory cache until token expiration (BE-6).
    /// </summary>
    public void RevokeToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return;
        var parts = token.Split('.');
        if (parts.Length != 3) return;

        try
        {
            string signatureEncoded = parts[2];
            byte[] payloadBytes = Base64UrlDecode(parts[1]);
            using var doc = JsonDocument.Parse(payloadBytes);

            DateTimeOffset expiry = DateTimeOffset.UtcNow.AddMinutes(60);
            if (doc.RootElement.TryGetProperty("exp", out var expProp))
            {
                expiry = DateTimeOffset.FromUnixTimeSeconds(expProp.GetInt64());
            }

            var timeToLive = expiry - DateTimeOffset.UtcNow;
            if (timeToLive > TimeSpan.Zero)
            {
                string revokeKey = doc.RootElement.TryGetProperty("jti", out var jtiProp) && !string.IsNullOrEmpty(jtiProp.GetString())
                    ? $"revoked_jti_{jtiProp.GetString()}"
                    : $"revoked_{signatureEncoded}";

                _cache.Set(revokeKey, true, new MemoryCacheEntryOptions
                {
                    Size = 1,
                    AbsoluteExpirationRelativeToNow = timeToLive,
                    Priority = CacheItemPriority.NeverRemove
                });
            }
        }
        catch
        {
            // Ignore format errors during revocation
        }
    }

    private static string Base64UrlEncode(byte[] input)
    {
        return Convert.ToBase64String(input)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static byte[] Base64UrlDecode(string input)
    {
        string incoming = input.Replace('-', '+').Replace('_', '/');
        switch (incoming.Length % 4)
        {
            case 2: incoming += "=="; break;
            case 3: incoming += "="; break;
        }
        return Convert.FromBase64String(incoming);
    }

    /// <summary>
    /// Computes UPPER(SHA1(UPPER(login) + UPPER(password))) matching Oracle ENCRYPT_STRN logic.
    /// </summary>
    public static string ComputeOracleStrnHash(string login, string password)
    {
        if (string.IsNullOrEmpty(login) || string.IsNullOrEmpty(password))
            return string.Empty;

        string rawInput = login.Trim().ToUpperInvariant() + password.Trim().ToUpperInvariant();
        byte[] bytes = Encoding.UTF8.GetBytes(rawInput);
        byte[] hashBytes = SHA1.HashData(bytes);
        return Convert.ToHexString(hashBytes).ToUpperInvariant();
    }

    public bool IsIpOrUserLockedOut(string key)
    {
        if (_cache.TryGetValue($"login_attempts_{key}", out int attempts) && attempts >= MaxFailedAttempts)
        {
            return true;
        }
        return false;
    }

    public void RecordFailedLogin(string key)
    {
        int attempts = _cache.TryGetValue($"login_attempts_{key}", out int existing) ? existing + 1 : 1;
        _cache.Set($"login_attempts_{key}", attempts, new MemoryCacheEntryOptions
        {
            Size = 1,
            AbsoluteExpirationRelativeToNow = LockoutWindow,
            Priority = CacheItemPriority.NeverRemove
        });
    }

    public void ResetFailedLogin(string key)
    {
        _cache.Remove($"login_attempts_{key}");
    }

    public LoginResponse Authenticate(string login, string password, string clientIp = "")
    {
        if (string.IsNullOrWhiteSpace(login) || string.IsNullOrWhiteSpace(password))
        {
            return new LoginResponse(false, "Login i hasło są wymagane.");
        }

        string safeClientIp = string.IsNullOrWhiteSpace(clientIp) ? "unknown" : clientIp.Trim();
        string lockKey = $"{safeClientIp}_{login.Trim().ToUpperInvariant()}";

        if (IsIpOrUserLockedOut(lockKey))
        {
            return new LoginResponse(false, "Zbyt wiele nieudanych prób logowania. Dostęp z tego adresu IP został tymczasowo zablokowany na 5 minut.");
        }

        var connStr = _oracleFactory.GetConnectionString();

        if (string.IsNullOrWhiteSpace(connStr))
        {
            _logger.LogError("Błąd konfiguracji: brak połączenia z bazą Oracle w AuthService.");
            return new LoginResponse(false, "Brak skonfigurowanego połączenia z bazą danych Oracle.");
        }

        try
        {
            var calculatedHash = ComputeOracleStrnHash(login, password);

            using var conn = new OracleConnection(connStr);
            conn.Open();

            string query = "SELECT SKRT, STRN, NOPR FROM SOPR WHERE UPPER(SKRT) = UPPER(:login)";
            using var cmd = new OracleCommand(query, conn);
            cmd.BindByName = true;
            cmd.Parameters.Add(new OracleParameter("login", OracleDbType.Varchar2, login.Trim(), ParameterDirection.Input));

            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                var dbSkrt = reader["SKRT"]?.ToString();
                var dbStrn = reader["STRN"]?.ToString()?.Trim()?.ToUpperInvariant();
                var dbNopr = reader["NOPR"];

                byte[] dbHashBytes = Encoding.UTF8.GetBytes(dbStrn ?? "");
                byte[] calcHashBytes = Encoding.UTF8.GetBytes(calculatedHash);

                if (dbHashBytes.Length == calcHashBytes.Length && CryptographicOperations.FixedTimeEquals(dbHashBytes, calcHashBytes))
                {
                    if (dbNopr == null || dbNopr == DBNull.Value)
                    {
                        return new LoginResponse(false, "Brak przypisanego numeru pracownika (NOPR).");
                    }

                    long noprValue = Convert.ToInt64(dbNopr);

                    // Pobieramy konkretne role (NRLE) użytkownika zamiast COUNT(*) (F-22)
                    string rlpQuery = "SELECT DISTINCT NRLE FROM RLP WHERE NPRC = :nopr AND NRLE IN (168, 167)";
                    using var rlpCmd = new OracleCommand(rlpQuery, conn);
                    rlpCmd.BindByName = true;
                    rlpCmd.Parameters.Add(new OracleParameter("nopr", OracleDbType.Int64, noprValue, ParameterDirection.Input));

                    var assignedRoles = new HashSet<int>();
                    using (var rlpReader = rlpCmd.ExecuteReader())
                    {
                        while (rlpReader.Read())
                        {
                            if (rlpReader["NRLE"] != null && rlpReader["NRLE"] != DBNull.Value)
                            {
                                assignedRoles.Add(Convert.ToInt32(rlpReader["NRLE"]));
                            }
                        }
                    }

                    ResetFailedLogin(lockKey);
                    string userSkrt = dbSkrt ?? login.ToUpperInvariant();

                    if (assignedRoles.Contains(168))
                    {
                        string token = GenerateToken(userSkrt, "admin", noprValue);
                        return new LoginResponse(true, "Zalogowano pomyślnie", userSkrt, "admin", noprValue, token);
                    }
                    else if (assignedRoles.Contains(167))
                    {
                        string token = GenerateToken(userSkrt, "user", noprValue);
                        return new LoginResponse(true, "Zalogowano pomyślnie", userSkrt, "user", noprValue, token);
                    }
                    else
                    {
                        return new LoginResponse(false, "Brak wymaganych uprawnień w systemie (brak roli 167 lub 168 w RLP).");
                    }
                }
            }

            RecordFailedLogin(lockKey);
            return new LoginResponse(false, "Nieprawidłowy login lub hasło.");
        }
        catch (Exception ex)
        {
            var errorId = Guid.NewGuid().ToString("N")[..8];
            _logger.LogError(ex, "Błąd weryfikacji tożsamości w bazie Oracle. ErrorId={ErrorId}", errorId);
            return new LoginResponse(false, $"Wystąpił błąd podczas weryfikacji tożsamości w bazie danych (kod: {errorId}). Spróbuj ponownie lub skontaktuj się z administratorem.", ErrorId: errorId);
        }
    }
}
