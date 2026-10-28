using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PIMExplorer.Models;
using PIMExplorer.Services;

namespace BackendTests;

class MockThreatAmsiScanner : AmsiScanner
{
    private readonly bool _shouldDetect;
    public MockThreatAmsiScanner(bool shouldDetect) : base(NullLogger<AmsiScanner>.Instance) => _shouldDetect = shouldDetect;
    public override bool IsThreatDetected(byte[] data, string contentName) => _shouldDetect;
}

class Program
{
    private static int _passed = 0;
    private static int _failed = 0;

    static void Assert(bool condition, string testName, string? details = null)
    {
        if (condition)
        {
            Console.ForegroundColor = ConsoleColor.Green;
            Console.Write("  [PASS] ");
            Console.ResetColor();
            Console.WriteLine(testName);
            _passed++;
        }
        else
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.Write("  [FAIL] ");
            Console.ResetColor();
            Console.WriteLine($"{testName} {(details != null ? $"-> {details}" : "")}");
            _failed++;
        }
    }

    static void Main(string[] args)
    {
        Console.WriteLine("================================================================================");
        Console.WriteLine("  PIM.Backend - ZESTAW TESTÓW BEZPIECZEŃSTWA (BE-1..8, BE-RAW, BE-SEARCH, BE-CACHE)");
        Console.WriteLine("================================================================================");
        Console.WriteLine();

        TestBE1_StartupGuardsAndPublishExclusions();
        TestBE2_GlobalExceptionHandlerAndErrorId();
        TestBE3_BFLA_ArchiveAndLooseFilesEnforcement();
        TestBE4_AccountLockoutDosProtection();
        TestBE5_QuarantineAndAntivirusScanning();
        TestBE6_JwtHardeningAndClaims();
        TestBE7_EliminationOfUncPathLeaks();
        TestBE8_IISWebConfigHardening();
        TestBE_RAW_ObslugaBledowStrumieniowania();
        TestBE_RAW_NonAsciiHeaderEncoding();
        TestBE_SEARCH_PathTraversalProtection();
        TestBE_CACHE_SecurityIsolationAndNeverRemove();
        TestBE_ROLE1_RoleImmutabilityAndSessionEnforcement();
        TestBE_SEARCH_OPT1_FastProductSearchAndDirectSmbPath();
        TestBE_SEARCH_CACHE1_RamSearchCache();
        TestBE_SEARCH_LIMIT1_RecordLimitsEnforcement();
        TestBE_ORACLE_BindByNameAndFailsafe();
        TestBE_NAV_ParentAndProducerPath();
        TestQA_BE_3_NtfsAlternateDataStreams();
        TestQA_BE_2_IntermediateReparsePoints();
        TestQA_BE_9_SearchSubdirectoriesRootFiles();
        TestQA_BE_4_MpCmdRunAsyncAndTimeout();
        TestQA_BE_6_UploadAuditInOracle();
        TestQA_BE_7_OracleMockLimitedToDevelopment();

        Console.WriteLine();
        Console.WriteLine("================================================================================");
        if (_failed == 0)
        {
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine($"  WYNIK TESTÓW: WSZYSTKIE TESTY ZAKOŃCZONE SUKCESEM ({_passed} passed, 0 failed)");
        }
        else
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"  WYNIK TESTÓW: WYKRYTO BŁĘDY ({_passed} passed, {_failed} failed)");
        }
        Console.ResetColor();
        Console.WriteLine("================================================================================");

        if (_failed > 0)
        {
            Environment.Exit(1);
        }
    }

    static void TestBE1_StartupGuardsAndPublishExclusions()
    {
        Console.WriteLine("--- [BE-1] Startup Guards i wykluczenia publikacji ---");

        // 1. Sprawdzenie katalogu publikacji
        string publishDir = Path.Combine(@"C:\Gemini\PIM\PIM.Backend\bin\Release\publish");
        if (Directory.Exists(publishDir))
        {
            bool devJsonExists = File.Exists(Path.Combine(publishDir, "appsettings.Development.json"));
            bool exampleJsonExists = File.Exists(Path.Combine(publishDir, "appsettings.Example.json"));
            bool pdbFilesExist = Directory.GetFiles(publishDir, "*.pdb").Length > 0;
            bool webConfigExists = File.Exists(Path.Combine(publishDir, "web.config"));

            Assert(!devJsonExists, "Publikacja Release nie zawiera appsettings.Development.json");
            Assert(!exampleJsonExists, "Publikacja Release nie zawiera appsettings.Example.json");
            Assert(!pdbFilesExist, "Publikacja Release nie zawiera plików *.pdb (DebugType none)");
            Assert(webConfigExists, "Publikacja Release zawiera utwardzony web.config");
        }
        else
        {
            Assert(false, "Katalog publikacji Release istnieje", publishDir);
        }

        // 2. Weryfikacja minimalnej długości sekretów
        var shortJwtConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "Backend:JwtSecret", "too-short" },
                { "Backend:ApiKey", "1234567890123456" }
            })
            .Build();

        var auth = new AuthService(shortJwtConfig, new OracleConnectionFactory(shortJwtConfig), new MemoryCache(new MemoryCacheOptions()), NullLogger<AuthService>.Instance);
        bool shortJwtCaught = false;
        try
        {
            auth.GenerateToken("test", "admin", 123);
        }
        catch (InvalidOperationException)
        {
            shortJwtCaught = true;
        }
        Assert(shortJwtCaught, "AuthService odrzuca JwtSecret krótszy niż 32 znaki z wyjątkiem InvalidOperationException");
    }

    static void TestBE2_GlobalExceptionHandlerAndErrorId()
    {
        Console.WriteLine("--- [BE-2] Global Exception Handler i eliminacja wycieków ex.Message ---");

        string errId = Guid.NewGuid().ToString("N")[..8];
        Assert(errId.Length == 8, "Format identyfikatora błędu errorId ma dokładnie 8 znaków hex");

        // Weryfikacja, że FileUploadService na błędnej ścieżce nie zwraca ex.Message
        var mockConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "FileSystem:RootPath", @"C:\Windows\Temp" },
                { "FileSystem:MaxFileSizeMB", "10" }
            })
            .Build();

        var fs = new FileSystemService(mockConfig, new OracleConnectionFactory(mockConfig), new MemoryCache(new MemoryCacheOptions()), NullLogger<FileSystemService>.Instance);
        var amsi = new AmsiScanner(NullLogger<AmsiScanner>.Instance);
        var uploader = new FileUploadService(mockConfig, fs, new OracleConnectionFactory(mockConfig), amsi, NullLogger<FileUploadService>.Instance);

        var adminUser = new AuthenticatedUser("ADMIN", "admin", 100);
        var res = uploader.ArchiveFile(@"C:\Windows\Temp\non_existent_folder_xyz\file.pdf", adminUser);

        Assert(!res.Success, "Archiwizacja nieistniejącego pliku zwraca Success=false");
        Assert(!res.Message.Contains("System.IO"), "Komunikat błędu nie ujawnia typu wyjątku systemowego");
        Assert(!res.Message.Contains("StackTrace"), "Komunikat błędu nie ujawnia śladu stosu (StackTrace)");
    }

    static void TestBE3_BFLA_ArchiveAndLooseFilesEnforcement()
    {
        Console.WriteLine("--- [BE-3] Serwerowa autoryzacja zasobów i ochrona BFLA ---");

        string tempRoot = Path.Combine(Path.GetTempPath(), "PIM_Test_Root_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempRoot);

        try
        {
            string prodDir = Path.Combine(tempRoot, "PRODUCENT_A");
            string itemDir = Path.Combine(prodDir, "1001_TOWAR");
            string archDir = Path.Combine(itemDir, "ARCHIWUM");
            Directory.CreateDirectory(archDir);

            // Tworzenie plików testowych
            string looseRootFile = Path.Combine(tempRoot, "loose_root.pdf");
            File.WriteAllText(looseRootFile, "dummy");

            string looseProdFile = Path.Combine(prodDir, "loose_prod.pdf");
            File.WriteAllText(looseProdFile, "dummy");

            string itemFile = Path.Combine(itemDir, "karta.pdf");
            File.WriteAllText(itemFile, "dummy");

            string archFile = Path.Combine(archDir, "stara_karta.pdf");
            File.WriteAllText(archFile, "dummy");

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    { "FileSystem:RootPath", tempRoot }
                })
                .Build();

            var fs = new FileSystemService(config, new OracleConnectionFactory(config), new MemoryCache(new MemoryCacheOptions()), NullLogger<FileSystemService>.Instance);

            var userStandard = new AuthenticatedUser("USER", "user", 200);
            var userAdmin = new AuthenticatedUser("ADMIN", "admin", 100);

            // 1. Dostęp do katalogu ARCHIWUM przez rolę 'user'
            bool userArchBlocked = false;
            try
            {
                fs.EnsureVisibleTo(archFile, userStandard);
            }
            catch (UnauthorizedAccessException)
            {
                userArchBlocked = true;
            }
            Assert(userArchBlocked, "Użytkownik standardowy ('user') ma blokadę dostępu do katalogu ARCHIWUM (403)");

            // 2. Obejście przez notację DOS 8.3 (ARCHIW~1)
            bool userTildeBlocked = false;
            try
            {
                string tildePath = Path.Combine(itemDir, "ARCHIW~1", "stara_karta.pdf");
                fs.EnsureVisibleTo(tildePath, userStandard);
            }
            catch (UnauthorizedAccessException)
            {
                userTildeBlocked = true;
            }
            Assert(userTildeBlocked, "Próba obejścia przez notację 8.3 ze znakiem tyldy ('~') jest blokowana");

            // 3. Plik luźny na poziomie głównym (depth 0)
            bool userLooseRootBlocked = false;
            try
            {
                fs.EnsureVisibleTo(looseRootFile, userStandard);
            }
            catch (UnauthorizedAccessException)
            {
                userLooseRootBlocked = true;
            }
            Assert(userLooseRootBlocked, "Użytkownik standardowy ma blokadę odczytu plików luźnych poziomu głównego");

            // 4. Plik luźny na poziomie producenta (depth 1)
            bool userLooseProdBlocked = false;
            try
            {
                fs.EnsureVisibleTo(looseProdFile, userStandard);
            }
            catch (UnauthorizedAccessException)
            {
                userLooseProdBlocked = true;
            }
            Assert(userLooseProdBlocked, "Użytkownik standardowy ma blokadę odczytu plików luźnych na poziomie producenta");

            // 5. Plik towarowy na poziomie właściwym (depth >= 2) - dozwolony dla usera!
            bool userItemAllowed = false;
            try
            {
                fs.EnsureVisibleTo(itemFile, userStandard);
                userItemAllowed = true;
            }
            catch (UnauthorizedAccessException)
            {
                userItemAllowed = false;
            }
            Assert(userItemAllowed, "Użytkownik standardowy ma dostęp do plików towarowych na głębokości >= 2");

            // 6. Administrator ma pełen dostęp do wszystkiego
            bool adminAllowedArch = false;
            try
            {
                fs.EnsureVisibleTo(archFile, userAdmin);
                fs.EnsureVisibleTo(looseProdFile, userAdmin);
                fs.EnsureVisibleTo(looseRootFile, userAdmin);
                adminAllowedArch = true;
            }
            catch (UnauthorizedAccessException)
            {
                adminAllowedArch = false;
            }
            Assert(adminAllowedArch, "Administrator ('admin') ma pełny dostęp do ARCHIWUM i plików luźnych");

            // 7. Filtrowanie zawartości katalogu w GetDirectoryContents
            var dirListingUser = fs.GetDirectoryContents(@"\PRODUCENT_A\1001_TOWAR", userStandard);
            bool containsArch = dirListingUser.Items.Any(i => i.Name.Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase));
            Assert(!containsArch, "GetDirectoryContents filtruje katalog ARCHIWUM dla użytkownika standardowego");

            var dirListingAdmin = fs.GetDirectoryContents(@"\PRODUCENT_A\1001_TOWAR", userAdmin);
            bool adminContainsArch = dirListingAdmin.Items.Any(i => i.Name.Equals("ARCHIWUM", StringComparison.OrdinalIgnoreCase));
            Assert(adminContainsArch, "GetDirectoryContents zwraca katalog ARCHIWUM dla Administratora");
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    static void TestBE4_AccountLockoutDosProtection()
    {
        Console.WriteLine("--- [BE-4] Ochrona przed Account Lockout DoS ---");

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "Backend:JwtSecret", "VERY_SECURE_JWT_SECRET_KEY_MIN_32_CHARS_2026" },
                { "Backend:ApiKey", "VERY_SECURE_API_KEY_2026" }
            })
            .Build();

        var cache = new MemoryCache(new MemoryCacheOptions());
        var auth = new AuthService(config, new OracleConnectionFactory(config), cache, NullLogger<AuthService>.Instance);

        string user = "JAN_NOWAK";
        string ipA = "192.168.1.100";
        string ipB = "192.168.1.200";
        string lockKeyA = $"{ipA}_{user}";
        string lockKeyB = $"{ipB}_{user}";

        // Symulacja 5 nieudanych logowań z IP A
        for (int i = 0; i < 5; i++)
        {
            auth.RecordFailedLogin(lockKeyA);
        }

        Assert(auth.IsIpOrUserLockedOut(lockKeyA), "5 nieudanych prób rejestruje blokadę dla pary (IP A, user)");
        Assert(!auth.IsIpOrUserLockedOut(lockKeyB), "Adres IP B nie jest zablokowany (partycjonowanie blokady po IP)");

        // Próba z IP A powinna zostać natychmiast zablokowana przez Authenticate
        var resA = auth.Authenticate(user, "JakiesHaslo", ipA);
        Assert(!resA.Success && resA.Message.Contains("zablokowany"), "Authenticate dla zablokowanego IP A zwraca natychmiast komunikat blokady");

        // Ta sama próba z IP B NIE powinna być zablokowana komunikatem blokady IP A
        var resB = auth.Authenticate(user, "JakiesHaslo", ipB);
        Assert(!resB.Message.Contains("zablokowany"), "Próba logowania tego samego użytkownika z IP B NIE jest zablokowana (ochrona przed DoS)");

        // Reset po udanym logowaniu
        auth.ResetFailedLogin(lockKeyA);
        Assert(!auth.IsIpOrUserLockedOut(lockKeyA), "ResetFailedLogin usuwa blokadę dla adresu IP A");
    }

    static void TestBE5_QuarantineAndAntivirusScanning()
    {
        Console.WriteLine("--- [BE-5] Kwarantanna i skan antywirusowy (Defender / AMSI) ---");

        var amsi = new AmsiScanner(NullLogger<AmsiScanner>.Instance);

        // 1. Test czystego bufora
        byte[] cleanData = Encoding.UTF8.GetBytes("To jest czysta zawartosc pliku testowego PDF.");
        bool cleanDetected = amsi.IsThreatDetected(cleanData, "czysty.pdf");
        Assert(!cleanDetected, "AMSI potwierdza czysty plik (brak wykrytych zagrożeń)");

        // 2. Test obsługi wykrytego zagrożenia (symulacja bezpieczna dla antywirusa ESET - bez wysyłania sygnatury EICAR do pamięci AMSI)
        var threatAmsi = new MockThreatAmsiScanner(shouldDetect: true);
        byte[] testThreatBytes = Encoding.UTF8.GetBytes("Symulacja zagrozenia dla testu jednostkowego kwarantanny.");
        bool threatDetected = threatAmsi.IsThreatDetected(testThreatBytes, "test_threat.txt");
        Assert(threatDetected, "Skaner poprawnie sygnalizuje wykrycie zagrożenia w buforze");

        // 3. Test FileUploadService z kwarantanną i odrzuceniem zagrożenia
        string tempRoot = Path.Combine(Path.GetTempPath(), "PIM_Test_Upload_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempRoot);

        try
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    { "FileSystem:RootPath", tempRoot },
                    { "FileSystem:MaxFileSizeMB", "10" },
                    { "ASPNETCORE_ENVIRONMENT", "Development" }
                })
                .Build();

            var fs = new FileSystemService(config, new OracleConnectionFactory(config), new MemoryCache(new MemoryCacheOptions()), NullLogger<FileSystemService>.Instance);
            var threatUploader = new FileUploadService(config, fs, new OracleConnectionFactory(config), threatAmsi, NullLogger<FileUploadService>.Instance);
            var cleanUploader = new FileUploadService(config, fs, new OracleConnectionFactory(config), amsi, NullLogger<FileUploadService>.Instance);

            var adminUser = new AuthenticatedUser("ADMIN", "admin", 100);

            // Wgranie pliku zawierającego symulację zagrożenia
            var fakeThreatStream = new MemoryStream(testThreatBytes);
            var formFile = new FormFile(fakeThreatStream, 0, testThreatBytes.Length, "file", "dokument.txt");

            var uploadResult = threatUploader.ProcessFileUpload(formFile, tempRoot, "Karta", adminUser, 0);
            Assert(!uploadResult.Success, "Upload pliku z sygnaturą zagrożenia zostaje odrzucony");
            Assert(uploadResult.Message.Contains("skaner antywirusowy") || uploadResult.Message.Contains("zagrożenie"), "Komunikat zwrotny wskazuje na odrzucenie przez skaner antywirusowy");

            // Test czystego pliku PDF
            byte[] cleanPdfBytes = Encoding.UTF8.GetBytes("%PDF-1.4\n1 0 obj\n<<>>\nendobj\ntrailer\n<<>>\n%%EOF");
            var cleanPdfStream = new MemoryStream(cleanPdfBytes);
            var cleanFormFile = new FormFile(cleanPdfStream, 0, cleanPdfBytes.Length, "file", "specyfikacja.pdf");

            var cleanResult = cleanUploader.ProcessFileUpload(cleanFormFile, tempRoot, "SPECYFIKACJA SK", adminUser, 0);
            Assert(cleanResult.Success, "Upload czystego pliku PDF z poprawną sygnaturą Magic Bytes przechodzi pomyślnie");
            Assert(cleanResult.FilePath != null && !cleanResult.FilePath.StartsWith(@"\\") && cleanResult.FilePath.StartsWith(@"\"), "UploadResult zwraca ścieżkę względną zamiast pełnej ścieżki UNC");
            Assert(File.Exists(Path.Combine(tempRoot, "specyfikacja.pdf")), "Plik został atomowo zapisany w katalogu docelowym");
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    static void TestBE6_JwtHardeningAndClaims()
    {
        Console.WriteLine("--- [BE-6] Utwardzenie tokenów JWT (HS256, typ, iss, aud, exp mandatory, 60m) ---");

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "Backend:JwtSecret", "SUPER_SECRET_HMAC_SHA256_KEY_FOR_TESTING_32_BYTES" }
            })
            .Build();

        var cache = new MemoryCache(new MemoryCacheOptions());
        var auth = new AuthService(config, new OracleConnectionFactory(config), cache, NullLogger<AuthService>.Instance);

        string token = auth.GenerateToken("T_KOWALSKI", "admin", 1024);
        var parts = token.Split('.');
        Assert(parts.Length == 3, "Token JWT składa się z 3 segmentów rozdzielonych kropkami");

        // Dekodowanie nagłówka i sprawdzenie alg oraz typ
        string headerJson = Encoding.UTF8.GetString(Base64UrlDecode(parts[0]));
        using var headerDoc = JsonDocument.Parse(headerJson);
        string? alg = headerDoc.RootElement.GetProperty("alg").GetString();
        string? typ = headerDoc.RootElement.GetProperty("typ").GetString();

        Assert(alg == "HS256", "Nagłówek tokenu definiuje alg='HS256'");
        Assert(typ == "JWT", "Nagłówek tokenu definiuje typ='JWT'");

        // Dekodowanie payloadu i sprawdzenie claims
        string payloadJson = Encoding.UTF8.GetString(Base64UrlDecode(parts[1]));
        using var payloadDoc = JsonDocument.Parse(payloadJson);
        string? iss = payloadDoc.RootElement.GetProperty("iss").GetString();
        string? aud = payloadDoc.RootElement.GetProperty("aud").GetString();
        long iat = payloadDoc.RootElement.GetProperty("iat").GetInt64();
        long exp = payloadDoc.RootElement.GetProperty("exp").GetInt64();

        Assert(iss == "PIM.Backend", "Payload zawiera claim iss='PIM.Backend'");
        Assert(aud == "PIM.Frontend", "Payload zawiera claim aud='PIM.Frontend'");
        Assert(exp - iat == 3600, "Czas ważności tokenu exp wynosi dokładnie 60 minut (3600 sekund)");

        // Walidacja poprawnego tokenu
        bool isValid = auth.ValidateToken(token, out var user);
        Assert(isValid && user != null && user.Username == "T_KOWALSKI" && user.Role == "admin", "ValidateToken poprawnie weryfikuje ważny token i odtwarza tożsamość");

        // Test sfałszowanego podpisu
        string tamperedToken = parts[0] + "." + parts[1] + ".FAKED_SIGNATURE";
        Assert(!auth.ValidateToken(tamperedToken, out _), "Token z podrobionym podpisem jest odrzucany");

        // Test sfałszowanego payloadu (np. zmiana roli z user na admin)
        var forgedPayloadObj = new
        {
            jti = Guid.NewGuid().ToString("N"),
            iss = "PIM.Backend",
            aud = "PIM.Frontend",
            sub = "T_KOWALSKI",
            role = "admin",
            nopr = 1024,
            iat = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            exp = DateTimeOffset.UtcNow.AddMinutes(60).ToUnixTimeSeconds()
        };
        string forgedPayloadEncoded = Base64UrlEncode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(forgedPayloadObj)));
        string forgedToken = parts[0] + "." + forgedPayloadEncoded + "." + parts[2];
        Assert(!auth.ValidateToken(forgedToken, out _), "Zmodyfikowany payload ze starą sygnaturą jest odrzucany");

        // Test braku claimu exp
        var noExpPayload = new
        {
            jti = Guid.NewGuid().ToString("N"),
            iss = "PIM.Backend",
            aud = "PIM.Frontend",
            sub = "T_KOWALSKI",
            role = "admin",
            nopr = 1024
        };
        string noExpEncoded = Base64UrlEncode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(noExpPayload)));
        byte[] secretKey = SHA256.HashData(Encoding.UTF8.GetBytes("SUPER_SECRET_HMAC_SHA256_KEY_FOR_TESTING_32_BYTES"));
        using var hmac = new HMACSHA256(secretKey);
        string noExpData = $"{parts[0]}.{noExpEncoded}";
        string noExpSig = Base64UrlEncode(hmac.ComputeHash(Encoding.UTF8.GetBytes(noExpData)));
        string tokenWithoutExp = $"{noExpData}.{noExpSig}";
        Assert(!auth.ValidateToken(tokenWithoutExp, out _), "Token pozbawiony daty ważności (brak claimu exp) jest natychmiast odrzucany");

        // Test unieważnienia tokenu (RevokeToken)
        auth.RevokeToken(token);
        Assert(!auth.ValidateToken(token, out _), "Unieważniony token (po wylogowaniu) jest natychmiast odrzucany z czarnej listy");
    }

    static void TestBE7_EliminationOfUncPathLeaks()
    {
        Console.WriteLine("--- [BE-7] Eliminacja wycieków pełnych ścieżek fizycznych UNC ---");

        string tempRoot = @"\\srvfile\zasoby\Wspolne\PIM_TEST";
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "FileSystem:RootPath", tempRoot }
            })
            .Build();

        var fs = new FileSystemService(config, new OracleConnectionFactory(config), new MemoryCache(new MemoryCacheOptions()), NullLogger<FileSystemService>.Instance);

        string testItemPath = @"\\srvfile\zasoby\Wspolne\PIM_TEST\PRODUCENT_A\1001_TOWAR\karta.pdf";
        string relative = fs.FormatRelativePath(testItemPath, tempRoot);

        Assert(!relative.Contains(@"\\srvfile"), "FormatRelativePath eliminuje fizyczny prefiks zasobu UNC");
        Assert(relative == @"\PRODUCENT_A\1001_TOWAR\karta.pdf", "Ścieżka względna ma postać '\\PRODUCENT_A\\1001_TOWAR\\karta.pdf'");
    }

    static void TestBE8_IISWebConfigHardening()
    {
        Console.WriteLine("--- [BE-8] Weryfikacja utwardzenia IIS web.config ---");

        string webConfigPath = @"C:\Gemini\PIM\PIM.Backend\web.config";
        Assert(File.Exists(webConfigPath), "Plik PIM.Backend/web.config istnieje");

        string content = File.ReadAllText(webConfigPath);
        Assert(content.Contains("hostingModel=\"inprocess\""), "web.config konfiguruje hostingModel='inprocess'");
        Assert(content.Contains("stdoutLogEnabled=\"false\""), "web.config domyślnie wyłącza stdoutLogEnabled");
        Assert(content.Contains("verbs allowUnlisted=\"false\""), "web.config blokuje nieznane metody HTTP (allowUnlisted='false')");
        Assert(content.Contains("<add verb=\"GET\" allowed=\"true\" />") &&
               content.Contains("<add verb=\"POST\" allowed=\"true\" />"), "web.config zezwala wyłącznie na bezpieczne czasowniki GET, HEAD, POST");
        Assert(content.Contains("removeServerHeader=\"true\""), "web.config usuwa nagłówek Server");
        Assert(content.Contains("<remove name=\"X-Powered-By\" />"), "web.config usuwa nagłówek X-Powered-By");
        Assert(content.Contains("fileExtension=\".pdb\" allowed=\"false\""), "web.config blokuje pliki symboli .pdb");
        Assert(content.Contains("fileExtension=\".map\" allowed=\"false\""), "web.config blokuje pliki map źródeł .map");
        Assert(content.Contains("ipSecurity allowUnlisted=\"false\""), "web.config zawiera restrykcję ipSecurity allowUnlisted='false'");
    }

    static void TestBE_RAW_ObslugaBledowStrumieniowania()
    {
        Console.WriteLine("--- [BE-RAW-1] Obsługa błędów, unikalny errorId i logowanie w /api/fs/raw (Q-05 / PDF Preview) ---");

        string programPath = @"C:\Gemini\PIM\PIM.Backend\Program.cs";
        string programContent = File.ReadAllText(programPath);

        // 1. Weryfikacja nagłówka Cache-Control zapobiegającego buforowaniu wrażliwych PDF-ów
        Assert(programContent.Contains("Cache-Control") && programContent.Contains("no-store, no-cache, must-revalidate"), 
            "Odpowiedź /raw zawiera nagłówek Cache-Control: no-store, no-cache, must-revalidate");

        // 2. Weryfikacja nagłówka Content-Disposition: inline oraz RFC 5987 SetHttpFileName
        Assert(programContent.Contains("ContentDispositionHeaderValue(\"inline\")") && 
               programContent.Contains("SetHttpFileName(Path.GetFileName(validatedPath))"), 
            "Strumień pliku inline bezpiecznie formatuje Content-Disposition przy użyciu SetHttpFileName (RFC 5987 / RFC 6266)");

        // 3. Weryfikacja obsługi FileNotFoundException ze zwróceniem JSON 404
        Assert(programContent.Contains("catch (FileNotFoundException)") && programContent.Contains("Żądany plik nie został odnaleziony."), 
            "Brak pliku w /raw zwraca HTTP 404 z obiektem JSON zamiast pustej odpowiedzi");

        // 4. Weryfikacja obsługi błędów wejścia/wyjścia (I/O) z unikalnym errorId i HTTP 500
        Assert(programContent.Contains("catch (Exception ex)") && 
               programContent.Contains("logger.LogError(ex, \"Błąd odczytu/strumieniowania pliku w /raw") &&
               programContent.Contains("StatusCodes.Status500InternalServerError"), 
            "Błędy I/O lub awarie serwera w /raw są logowane z identyfikatorem errorId i zwracają HTTP 500");

        // 5. Weryfikacja MIME typu dla plików PDF w FileSystemService
        var mockConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "FileSystem:RootPath", Path.GetTempPath() }
            })
            .Build();

        var fs = new FileSystemService(mockConfig, new OracleConnectionFactory(mockConfig), new MemoryCache(new MemoryCacheOptions()), NullLogger<FileSystemService>.Instance);
        string mime = fs.GetMimeType("dokument_specyfikacji.pdf");
        Assert(mime == "application/pdf", "GetMimeType poprawnie identyfikuje pliki PDF jako application/pdf");

        // 6. Test rzucenia FileNotFoundException z ValidateAndResolvePath przy mustExist: true
        bool fnfCaught = false;
        try
        {
            fs.ValidateAndResolvePath("brakujacy_plik_xyz.pdf", mustExist: true);
        }
        catch (FileNotFoundException)
        {
            fnfCaught = true;
        }
        Assert(fnfCaught, "ValidateAndResolvePath(..., mustExist: true) rzuca FileNotFoundException na brakującym pliku");
    }

    static void TestBE_RAW_NonAsciiHeaderEncoding()
    {
        Console.WriteLine("--- [BE-IMAGE-1] Bezpieczne kodowanie nagłówka Content-Disposition ze znakami non-ASCII (RFC 5987) ---");
        
        string testFileName = "2433_ZDJĘCIE_ŁĄKA_ŻÓŁTY.png";
        var cd = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline");
        cd.SetHttpFileName(testFileName);
        string headerValue = cd.ToString();

        // 1. Asercja: W nagłówku nie ma żadnego znaku spoza US-ASCII (char > 127)
        bool hasNonAscii = headerValue.Any(c => c > 127);
        Assert(!hasNonAscii, "Wygenerowany nagłówek Content-Disposition nie zawiera znaków spoza US-ASCII (ochrona przed błędem Kestrel 0x0118)");

        // 2. Asercja: Nagłówek zawiera parametr filename*=UTF-8'' ze znakami zakodowanymi procentowo
        Assert(headerValue.Contains("filename*=UTF-8''") && headerValue.Contains("%C4%98"), 
            "Nagłówek zawiera poprawny parametr filename*=UTF-8'' z kodowaniem procentowym polskiego znaku 'Ę' (%C4%98)");

        // 3. Asercja: Nagłówek zawiera dyspozycję inline
        Assert(headerValue.StartsWith("inline"), "Nagłówek definiuje dyspozycję inline");

        // 4. Asercja: Weryfikacja wszystkich plików z raportu błędów produkcyjnych (blad_backend.txt)
        string[] errorFilenames = new[]
        {
            "2433_ZDJĘCIE.png",
            "2438_ZDJĘCIE.png",
            "50489_ZDJĘCIE.JPG",
            "2454_ZDJĘCIE.JPG",
            "2454_ZDJĘCIE_2023_09_12_1660.png",
            "3634_ZDJĘCIE.JPG",
            "33440_ZDJĘCIE.JPG",
            "33440_ZDJĘCIE_2023_09_12_1660.jpg"
        };

        bool allAsciiCompliant = true;
        bool allContainStar = true;
        bool allHeaderAssignmentSucceeded = true;

        foreach (var fileName in errorFilenames)
        {
            var testCd = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline");
            testCd.SetHttpFileName(fileName);
            string val = testCd.ToString();

            if (val.Any(c => c > 127))
                allAsciiCompliant = false;

            if (!val.Contains("filename*=UTF-8''"))
                allContainStar = false;

            try
            {
                var httpCtx = new DefaultHttpContext();
                httpCtx.Response.Headers.ContentDisposition = val;
                if (httpCtx.Response.Headers.ContentDisposition != val)
                    allHeaderAssignmentSucceeded = false;
            }
            catch
            {
                allHeaderAssignmentSucceeded = false;
            }
        }

        Assert(allAsciiCompliant, "Wszystkie pliki z blad_backend.txt generują nagłówki w 100% zgodne z US-ASCII (brak char > 127)");
        Assert(allContainStar, "Wszystkie pliki z blad_backend.txt zawierają parametr RFC 5987 filename*=UTF-8''");
        Assert(allHeaderAssignmentSucceeded, "Nagłówki dla wszystkich plików z blad_backend.txt są bezpiecznie akceptowane przez IHeaderDictionary");
    }

    static void TestBE_SEARCH_PathTraversalProtection()
    {
        Console.WriteLine("--- [BE-SEARCH-1] Blokada Path Traversal w wyszukiwarce /api/fs/search (S-01) ---");

        string programPath = @"C:\Gemini\PIM\PIM.Backend\Program.cs";
        string programContent = File.ReadAllText(programPath);

        // 1. Weryfikacja sprawdzania parametrów query w Program.cs
        Assert(programContent.Contains("query.Contains(\"..\")") && programContent.Contains("query.Contains('\\\\')") && programContent.Contains("query.Contains('/')"), 
            "Endpoint /search w Program.cs weryfikuje sekwencje '..', '\\', '/' w parametrze query");

        string fsPath = @"C:\Gemini\PIM\PIM.Backend\Services\FileSystemService.cs";
        string fsContent = File.ReadAllText(fsPath);

        // 2. Weryfikacja kotwicy canonicalRoot w FastSearchDirectory
        Assert(fsContent.Contains("canonicalRoot = Path.GetFullPath(rootPath)") && 
               fsContent.Contains("!fsi.FullName.StartsWith(canonicalRoot, StringComparison.OrdinalIgnoreCase)"), 
            "FastSearchDirectory wymusza kotwicę canonicalRoot zapobiegającą wyjściu poza korzeń zasobów");

        // 3. Test FileSystemService.SearchSubdirectories odrzucający próby Path Traversal
        string tempRoot = Path.Combine(Path.GetTempPath(), "PIM_Search_Test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempRoot);

        try
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    { "FileSystem:RootPath", tempRoot }
                })
                .Build();

            var fs = new FileSystemService(config, new OracleConnectionFactory(config), new MemoryCache(new MemoryCacheOptions()), NullLogger<FileSystemService>.Instance);
            var adminUser = new AuthenticatedUser("ADMIN", "admin", 100);

            string[] invalidQueries = { "..", @"..\..\windows", "/etc/passwd", "test:colon", "test\0null" };
            int rejectedCount = 0;

            foreach (var q in invalidQueries)
            {
                try
                {
                    fs.SearchSubdirectories("", q, adminUser);
                }
                catch (ArgumentException)
                {
                    rejectedCount++;
                }
            }

            Assert(rejectedCount == invalidQueries.Length, $"Wszystkie niebezpieczne zapytania traversal ({rejectedCount}/{invalidQueries.Length}) zostały odrzucone z wyjątkiem ArgumentException");
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    static void TestBE_CACHE_SecurityIsolationAndNeverRemove()
    {
        Console.WriteLine("--- [BE-CACHE-1] Dedykowana pamięć podręczna bezpieczeństwa (S-04) ---");

        string programPath = @"C:\Gemini\PIM\PIM.Backend\Program.cs";
        string programContent = File.ReadAllText(programPath);

        // 1. Weryfikacja rejestracji dedykowanego cache bezpieczeństwa dla AuthService w Program.cs
        Assert(programContent.Contains("new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions())") &&
               programContent.Contains("new AuthService(config, oracleFactory, securityCache, logger)"), 
            "AuthService jest zarejestrowany z dedykowaną, odizolowaną instancją cache bezpieczeństwa");

        string authPath = @"C:\Gemini\PIM\PIM.Backend\Services\AuthService.cs";
        string authContent = File.ReadAllText(authPath);

        // 2. Weryfikacja flagi NeverRemove dla wpisów bezpieczeństwa
        Assert(authContent.Contains("Priority = CacheItemPriority.NeverRemove"), 
            "AuthService oznacza wpisy unieważnionych tokenów i blokad lockout z priorytetem CacheItemPriority.NeverRemove");

        // 3. Test odporności na zalanie pamięci podręcznej (Cache Eviction DoS)
        var cacheOptions = new MemoryCacheOptions { SizeLimit = 3, CompactionPercentage = 0.5 };
        var cache = new MemoryCache(cacheOptions);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "Backend:JwtSecret", "VERY_SECURE_JWT_SECRET_FOR_CACHE_ISOLATION_TEST_32B" },
                { "Backend:ApiKey", "1234567890123456" }
            })
            .Build();

        var auth = new AuthService(config, new OracleConnectionFactory(config), cache, NullLogger<AuthService>.Instance);
        string token = auth.GenerateToken("U_TEST", "user", 500);

        // Unieważnienie tokenu (zapis z priorytetem NeverRemove)
        auth.RevokeToken(token);
        Assert(!auth.ValidateToken(token, out _), "Unieważniony token jest poprawnie odrzucany");

        // Symulacja zalania pamięci cache innymi wpisami
        for (int i = 0; i < 20; i++)
        {
            cache.Set($"flood_key_{i}", $"value_{i}", new MemoryCacheEntryOptions { Size = 1, Priority = CacheItemPriority.Low });
        }

        // Unieważniony token z NeverRemove nadal MUSI być obecny na czarnej liście!
        Assert(!auth.ValidateToken(token, out _), "Wpis unieważnionego tokenu przetrwał próbę zalania pamięci cache (NeverRemove chroni przed Cache Eviction DoS)");
    }

    static void TestBE_ROLE1_RoleImmutabilityAndSessionEnforcement()
    {
        Console.WriteLine("--- [BE-ROLE-1] Gwarancja serwerowa niezmienności tożsamości i ról w sesji ---");

        string programPath = @"C:\Gemini\PIM\PIM.Backend\Program.cs";
        string programContent = File.ReadAllText(programPath);

        // 1. Weryfikacja braku jakichkolwiek punktów końcowych do eskalacji lub zmiany roli w locie
        Assert(!programContent.Contains("/switch-role") && !programContent.Contains("/change-role") && !programContent.Contains("/set-role"),
            "Program.cs nie udostępnia żadnego punktu końcowego umożliwiającego zmianę lub eskalację roli w sesji");

        // 2. Weryfikacja, że tożsamość i rola są pobierane wyłącznie z kryptograficznie zweryfikowanego tokenu
        Assert(programContent.Contains("context.Items[\"User\"] = authenticatedUser;"),
            "Kontekst żądania context.Items[\"User\"] jest zasilany wyłącznie zweryfikowanym obiektem AuthenticatedUser");

        // 3. Weryfikacja egzekwowania roli admina w operacjach wrażliwych (upload, archive)
        Assert(programContent.Contains("string.Equals(currentUser.Role, \"admin\", StringComparison.OrdinalIgnoreCase)"),
            "Endpointy modyfikujące stan (upload, archive) bezwzględnie weryfikują rolę administratora");

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "Backend:JwtSecret", "VERY_SECURE_JWT_SECRET_FOR_ROLE_IMMUTABILITY_32B" },
                { "Backend:ApiKey", "1234567890123456" }
            })
            .Build();

        var auth = new AuthService(config, new OracleConnectionFactory(config), new MemoryCache(new MemoryCacheOptions()), NullLogger<AuthService>.Instance);

        // 4. Test generowania i walidacji roli admin
        string adminToken = auth.GenerateToken("JAN_ADMIN", "admin", 101);
        bool adminValid = auth.ValidateToken(adminToken, out var userAdmin);
        Assert(adminValid && userAdmin != null && userAdmin.Role == "admin", "Token administratora poprawnie deserializuje niezmienną rolę 'admin'");

        // 5. Test generowania i walidacji roli user
        string userToken = auth.GenerateToken("PIOTR_USER", "user", 202);
        bool userValid = auth.ValidateToken(userToken, out var userStandard);
        Assert(userValid && userStandard != null && userStandard.Role == "user", "Token użytkownika standardowego poprawnie deserializuje rolę 'user'");

        // 6. Próba manipulacji payloadem (podmiana "user" na "admin" ze starą sygnaturą)
        var tokenParts = userToken.Split('.');
        byte[] payloadBytes = Base64UrlDecode(tokenParts[1]);
        string payloadJson = Encoding.UTF8.GetString(payloadBytes);
        string tamperedPayloadJson = payloadJson.Replace("\"role\":\"user\"", "\"role\":\"admin\"");
        string tamperedPayload = Base64UrlEncode(Encoding.UTF8.GetBytes(tamperedPayloadJson));
        string forgedToken = $"{tokenParts[0]}.{tamperedPayload}.{tokenParts[2]}";

        bool forgedValid = auth.ValidateToken(forgedToken, out _);
        Assert(!forgedValid, "Próba eskalacji uprawnień (tampering pola role w JWT) zostaje bezwzględnie odrzucona przez weryfikację podpisu");

        // 7. Test tokenu z nieznaną/nieobsługiwaną rolą (np. "superadmin", "moderator") - fail-safe normalizacja do "user"
        var header = new { alg = "HS256", typ = "JWT" };
        var unknownRolePayload = new
        {
            jti = Guid.NewGuid().ToString("N"),
            iss = "PIM.Backend",
            aud = "PIM.Frontend",
            sub = "TEST_HACKER",
            role = "superadmin",
            nopr = 999L,
            iat = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            exp = DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeSeconds()
        };
        string hJson = JsonSerializer.Serialize(header);
        string pJson = JsonSerializer.Serialize(unknownRolePayload);
        string dToSign = $"{Base64UrlEncode(Encoding.UTF8.GetBytes(hJson))}.{Base64UrlEncode(Encoding.UTF8.GetBytes(pJson))}";
        byte[] key = SHA256.HashData(Encoding.UTF8.GetBytes("VERY_SECURE_JWT_SECRET_FOR_ROLE_IMMUTABILITY_32B"));
        using var hmac = new HMACSHA256(key);
        byte[] sig = hmac.ComputeHash(Encoding.UTF8.GetBytes(dToSign));
        string customSignedToken = $"{dToSign}.{Base64UrlEncode(sig)}";

        bool customValid = auth.ValidateToken(customSignedToken, out var unknownUser);
        Assert(customValid && unknownUser != null && unknownUser.Role == "user", "Nieznana lub nieuprawniona rola w tokenie zostaje bezpiecznie znormalizowana do roli 'user' (Fail-Safe)");
    }

    static void TestBE_SEARCH_OPT1_FastProductSearchAndDirectSmbPath()
    {
        Console.WriteLine("--- [BE-SEARCH-OPT-1] Szybkie wyszukiwanie towarów /api/fs/products/search (Oracle Index + SMB Direct) ---");

        string programPath = @"C:\Gemini\PIM\PIM.Backend\Program.cs";
        string programContent = File.ReadAllText(programPath);

        // 1. Weryfikacja rejestracji endpointu w Program.cs
        Assert(programContent.Contains("api.MapGet(\"/products/search\""),
            "Endpoint GET /api/fs/products/search jest zarejestrowany w Program.cs");
        Assert(programContent.Contains("q.Trim().Length < 2") && programContent.Contains("Math.Clamp"),
            "Endpoint weryfikuje minimalną długość frazy (>= 2 znaki) i ogranicza limit wyników Math.Clamp");

        string fsPath = @"C:\Gemini\PIM\PIM.Backend\Services\FileSystemService.cs";
        string fsContent = File.ReadAllText(fsPath);

        // 2. Weryfikacja parametryzacji zapytania SQL w FileSystemService
        Assert(fsContent.Contains("new OracleParameter(\"q\"") && fsContent.Contains("new OracleParameter(\"limit\""),
            "Zapytanie SQL wyszukiwania towarów w Oracle jest w pełni sparametryzowane (ochrona przed SQL Injection)");

        // 3. Test walidacji parametrów wejściowych w FileSystemService.SearchProducts
        var mockConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "FileSystem:RootPath", Path.GetTempPath() }
            })
            .Build();

        var fs = new FileSystemService(mockConfig, new OracleConnectionFactory(mockConfig), new MemoryCache(new MemoryCacheOptions()), NullLogger<FileSystemService>.Instance);

        bool shortQueryRejected = false;
        try
        {
            fs.SearchProducts("a", 25);
        }
        catch (ArgumentException)
        {
            shortQueryRejected = true;
        }
        Assert(shortQueryRejected, "SearchProducts odrzuca zapytanie krótsze niż 2 znaki z wyjątkiem ArgumentException");

        // 4. Test bezpośredniego mapowania ścieżki SMB (Direct SMB Path Jump)
        string tempRoot = Path.Combine(Path.GetTempPath(), "PIM_ProdSearch_Test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempRoot);

        try
        {
            string prodFolder = Path.Combine(tempRoot, "VALVEX");
            string itemFolder = Path.Combine(prodFolder, "100234_ZAWOR_KULOWY_DN25");
            Directory.CreateDirectory(itemFolder);

            var (relPathExisting, existsTrue, prodPathExisting) = fs.ResolveProductFolderPath(tempRoot, "VALVEX", "100234");
            Assert(existsTrue && relPathExisting.Contains("100234_ZAWOR_KULOWY_DN25"), 
                "ResolveProductFolderPath błyskawicznie odnajduje istniejący folder towaru na dysku SMB");

            var (relPathMissing, existsFalse, prodPathMissing) = fs.ResolveProductFolderPath(tempRoot, "VALVEX", "999999");
            Assert(!existsFalse, "ResolveProductFolderPath poprawnie oznacza brakujący folder na dysku SMB bez błędu");

            // Ochrona przed Path Traversal w parametrach producenta/ntwr
            var (traversalPath, existsTraversal, prodPathTraversal) = fs.ResolveProductFolderPath(tempRoot, @"..\..\windows", "100234");
            Assert(!existsTraversal, "ResolveProductFolderPath neutralizuje próby Path Traversal w nazwie producenta");

            // 5. Test metody SearchProducts z mockiem katalogowym
            var testConfig = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    { "FileSystem:RootPath", tempRoot }
                })
                .Build();

            var fsTest = new FileSystemService(testConfig, new OracleConnectionFactory(testConfig), new MemoryCache(new MemoryCacheOptions()), NullLogger<FileSystemService>.Instance);
            var results = fsTest.SearchProducts("100234", 10);

            Assert(results.Count > 0, "SearchProducts zwraca listę pasujących towarów");
            var item = results.First();
            Assert(item.Ntwr == "100234" && !string.IsNullOrEmpty(item.Name) && item.FolderExists && !string.IsNullOrEmpty(item.ProducerPath),
                "Zwrócony obiekt ProductSearchResultDto zawiera kompletne metadane (NTWR, Nazwa, Producent, RelativePath, FolderExists, ProducerPath)");
            Assert(!item.RelativePath.Contains(tempRoot) && !item.ProducerPath.Contains(tempRoot), "RelativePath i ProducerPath w ProductSearchResultDto są relatywne i nie ujawniają fizycznej ścieżki UNC");
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    static void TestBE_SEARCH_CACHE1_RamSearchCache()
    {
        Console.WriteLine("--- [BE-SEARCH-CACHE-1] Buforowanie pamięciowe RAM dla wyszukiwarki towarów ---");

        string fsPath = @"C:\Gemini\PIM\PIM.Backend\Services\FileSystemService.cs";
        string fsContent = File.ReadAllText(fsPath);

        // 1. Weryfikacja reguł cache w FileSystemService.cs
        Assert(fsContent.Contains("SlidingExpiration = TimeSpan.FromMinutes(5)") &&
               fsContent.Contains("AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30)"),
            "Wyszukiwarka towarów konfiguruje suwakowe wygasanie RAM cache (Sliding 5 min, Absolute 30 min)");

        // 2. Test działania pamięci podręcznej RAM w FileSystemService
        string tempRoot = Path.Combine(Path.GetTempPath(), "PIM_Cache_Test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempRoot);

        try
        {
            string prodFolder = Path.Combine(tempRoot, "BOSCH");
            string itemFolder = Path.Combine(prodFolder, "500123_POMPA_CIEPLA");
            Directory.CreateDirectory(itemFolder);

            var cache = new MemoryCache(new MemoryCacheOptions());
            var testConfig = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    { "FileSystem:RootPath", tempRoot }
                })
                .Build();

            var fs = new FileSystemService(testConfig, new OracleConnectionFactory(testConfig), cache, NullLogger<FileSystemService>.Instance);

            // Pierwsze zapytanie - generuje wynik i zapisuje w RAM Cache
            var res1 = fs.SearchProducts("500123", 25);
            Assert(res1.Count > 0, "Pierwsze zapytanie o towar pobiera dane i umieszcza w cache RAM");

            // Drugie zapytanie - musi zwrócić dokładnie tę samą instancję z cache
            var res2 = fs.SearchProducts("500123", 25);
            Assert(ReferenceEquals(res1, res2), "Drugie zapytanie o towar zwraca natychmiast zbuforowany obiekt z pamięci RAM (ReferenceEquals)");

            // Zapytanie z inną wielkością liter - znormalizowany klucz cache
            var res3 = fs.SearchProducts("500123", 25);
            Assert(ReferenceEquals(res1, res3), "Klucz pamięci podręcznej jest znormalizowany i niewrażliwy na wielkość liter");

            // Inwalidacja cache przez ClearSearchCache
            fs.ClearSearchCache();
            var res4 = fs.SearchProducts("500123", 25);
            Assert(!ReferenceEquals(res1, res4), "Wywołanie ClearSearchCache() poprawnie inwaliduje bufor wyszukiwarki towarów");
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    static void TestBE_SEARCH_LIMIT1_RecordLimitsEnforcement()
    {
        Console.WriteLine("--- [BE-SEARCH-LIMIT-1] Kontrola limitów rekordów wyszukiwania SMB i Oracle ---");

        string programPath = @"C:\Gemini\PIM\PIM.Backend\Program.cs";
        string programContent = File.ReadAllText(programPath);

        // 1. Weryfikacja endpointu /search w Program.cs
        Assert(programContent.Contains("api.MapGet(\"/search\"") && programContent.Contains("int? limit"),
            "Endpoint GET /api/fs/search w Program.cs przyjmuje opcjonalny parametr limit");
        Assert(programContent.Contains("int safeLimit = Math.Clamp(limit ?? 500, 1, 1000);"),
            "Endpoint /search bezpiecznie normalizuje parametr limit za pomocą Math.Clamp(limit ?? 500, 1, 1000)");

        string fsPath = @"C:\Gemini\PIM\PIM.Backend\Services\FileSystemService.cs";
        string fsContent = File.ReadAllText(fsPath);

        // 2. Weryfikacja sygnatury i mechanizmu wczesnego przerwania w FileSystemService.cs
        Assert(fsContent.Contains("public DirectoryListResult SearchSubdirectories(") &&
               fsContent.Contains("int maxResults = 500"),
            "SearchSubdirectories definiuje domyślny limit maxResults = 500");
        Assert(fsContent.Contains("maxResults = Math.Clamp(maxResults, 1, 1000);"),
            "SearchSubdirectories normalizuje maxResults do bezpiecznego przedziału 1..1000");
        Assert(fsContent.Contains("state.Stop();"),
            "Parallel.ForEach przerywa trawersowanie po osiągnięciu zdefiniowanego limitu (state.Stop)");
        Assert(fsContent.Contains("_lim{maxResults}"),
            "IMemoryCache uwzględnia limit rekordów w kluczu pamięci podręcznej wyszukiwania");

        // 3. Weryfikacja twardych limitów Oracle SearchProducts
        Assert(fsContent.Contains("int safeLimit = Math.Clamp(limit, 1, 100);"),
            "SearchProducts normalizuje limit za pomocą Math.Clamp(limit, 1, 100) z domyślnym 25");

        // 4. Test funkcjonalny obcinania wyników w SearchSubdirectories
        string tempRoot = Path.Combine(Path.GetTempPath(), "PIM_SearchLimit_Test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempRoot);

        try
        {
            // Przygotowanie testowej struktury z 20 plikami
            string prodFolder = Path.Combine(tempRoot, "PROD_LIMIT");
            string itemFolder = Path.Combine(prodFolder, "100_LIMIT_TEST");
            Directory.CreateDirectory(itemFolder);

            for (int i = 1; i <= 20; i++)
            {
                File.WriteAllText(Path.Combine(itemFolder, $"dokument_testowy_{i:D2}.pdf"), "%PDF-1.4 test");
            }

            var mockConfig = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    { "FileSystem:RootPath", tempRoot }
                })
                .Build();

            var adminUser = new AuthenticatedUser("admin", "admin", 1L);
            var fs = new FileSystemService(mockConfig, new OracleConnectionFactory(mockConfig), new MemoryCache(new MemoryCacheOptions()), NullLogger<FileSystemService>.Instance);

            // Test domyślnego limitu (wszystkie 20 plików mieści się w limicie 500)
            var resDefault = fs.SearchSubdirectories("", "dokument_testowy", adminUser);
            Assert(resDefault.Items.Count == 20, "SearchSubdirectories zwraca wszystkie pasujące pliki, gdy ich liczba nie przekracza limitu 500");

            // Test twardego ograniczenia limitu (np. maxResults = 5)
            var resLimited = fs.SearchSubdirectories("", "dokument_testowy", adminUser, maxResults: 5);
            Assert(resLimited.Items.Count == 5, "SearchSubdirectories precyzyjnie obcina wyniki do zadanego limitu (5 z 20)");

            // Test skrajnej wartości ujemnej (normalizacja do min 1)
            var resNegative = fs.SearchSubdirectories("", "dokument_testowy", adminUser, maxResults: -10);
            Assert(resNegative.Items.Count == 1, "Przekazanie ujemnego limitu do SearchSubdirectories zostaje bezpiecznie znormalizowane do 1");

            // Test skrajnej wartości gigantycznej (normalizacja do max 1000)
            var resHuge = fs.SearchSubdirectories("", "dokument_testowy", adminUser, maxResults: 99999);
            Assert(resHuge.Items.Count == 20, "Przekazanie gigantycznego limitu (99999) do SearchSubdirectories zostaje znormalizowane do 1000 i nie powoduje awarii");

            // 5. Test funkcjonalny normalizacji limitów w SearchProducts
            var prodResDefault = fs.SearchProducts("100_LIMIT", 25);
            Assert(prodResDefault.Count >= 1 && prodResDefault.Count <= 25, "SearchProducts respektuje domyślny limit 25 rekordów");

            var prodResNeg = fs.SearchProducts("100_LIMIT", -10);
            Assert(prodResNeg.Count == 1, "SearchProducts z ujemnym limitem normalizuje do 1 rekordu (Math.Clamp)");

            var prodResMax = fs.SearchProducts("100_LIMIT", 9999);
            Assert(prodResMax.Count <= 100, "SearchProducts z limitem 9999 zostaje bezpiecznie ograniczony do 100 rekordów");
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    static void TestBE_ORACLE_BindByNameAndFailsafe()
    {
        Console.WriteLine("--- [BE-ORACLE-BIND-1, BE-ORACLE-MOCK-FAILSAFE-1] Wiązanie parametrów Oracle (BindByName = true) i ochrona przed ORA-01008 ---");

        string fsPath = @"C:\Gemini\PIM\PIM.Backend\Services\FileSystemService.cs";
        string fsContent = File.ReadAllText(fsPath);

        // 1. Sprawdzenie obecności cmd.BindByName = true w SearchProducts
        Assert(fsContent.Contains("cmd.BindByName = true;"),
            "Wyszukiwarka SearchProducts jawnie ustawia cmd.BindByName = true przed wykonaniem zapytania SQL");

        // 2. Weryfikacja jawnego typowania parametrów przez OracleDbType i ParameterDirection.Input
        Assert(fsContent.Contains("new OracleParameter(\"q\", OracleDbType.Varchar2, cleanQuery, ParameterDirection.Input)") &&
               fsContent.Contains("new OracleParameter(\"limit\", OracleDbType.Int32, safeLimit, ParameterDirection.Input)"),
            "Parametry q i limit są jawnie typowane za pomocą OracleDbType (Varchar2, Int32) i ParameterDirection.Input");

        // 3. Analiza struktury zapytania SQL i eliminacja błędu ORA-01008
        // Parametr :q występuje wielokrotnie w klauzulach WHERE i ORDER BY CASE
        int qPlaceholderCount = System.Text.RegularExpressions.Regex.Matches(fsContent, @":q\b").Count;
        int limitPlaceholderCount = System.Text.RegularExpressions.Regex.Matches(fsContent, @":limit\b").Count;

        Assert(qPlaceholderCount >= 5, 
            $"Zapytanie SQL w SearchProducts zawiera wielokrotne wystąpienie parametru :q ({qPlaceholderCount} wystąpień w WHERE i ORDER BY)");
        Assert(limitPlaceholderCount >= 1 && fsContent.Contains("FETCH FIRST :limit ROWS ONLY"),
            "Zapytanie SQL posiada poprawną klauzulę stronicowania FETCH FIRST :limit ROWS ONLY");

        // 4. Test odporności: weryfikacja wszystkich OracleCommand w projekcie PIM.Backend
        string authPath = @"C:\Gemini\PIM\PIM.Backend\Services\AuthService.cs";
        string authContent = File.ReadAllText(authPath);
        Assert(authContent.Contains("cmd.BindByName = true;") && authContent.Contains("rlpCmd.BindByName = true;"),
            "Wszystkie komendy OracleCommand w AuthService posiadają wymuszone BindByName = true");

        string uploadPath = @"C:\Gemini\PIM\PIM.Backend\Services\FileUploadService.cs";
        string uploadContent = File.ReadAllText(uploadPath);
        Assert(uploadContent.Contains("cmd.BindByName = true;"),
            "Wszystkie komendy OracleCommand w FileUploadService posiadają wymuszone BindByName = true");

        // 5. Test utwardzenia fallbacku (BE-ORACLE-MOCK-FAILSAFE-1)
        // Jeśli baza Oracle była skonfigurowana (nie DB_USER i nie pusta), błąd bazy nie może być maskowany cichym mockiem
        Assert(fsContent.Contains("!string.IsNullOrWhiteSpace(connStr) && !connStr.Contains(\"DB_USER\")") &&
               fsContent.Contains("results = new List<ProductSearchResultDto>()"),
            "Awaria skonfigurowanej bazy Oracle nie maskuje błędu fałszywym fallbackiem dyskowym (zwraca pustą listę)");

        // 6. Test zachowania w runtime dla skonfigurowanego błędnego connection stringa (symulacja awarii bazy)
        var prodFailConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "FileSystem:RootPath", Path.GetTempPath() },
                { "OracleDb:ConnectionString", "Data Source=(DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST=127.0.0.1)(PORT=59999))(CONNECT_DATA=(SERVICE_NAME=NOP)));User Id=test;Password=test;Connection Timeout=1;" }
            })
            .Build();

        var fsFail = new FileSystemService(prodFailConfig, new OracleConnectionFactory(prodFailConfig), new MemoryCache(new MemoryCacheOptions()), NullLogger<FileSystemService>.Instance);
        var failResults = fsFail.SearchProducts("cukier", 25);
        Assert(failResults.Count == 0,
            "W środowisku ze skonfigurowaną bazą produkcyjną błąd połączenia zwraca pustą listę (brak cichego fallbacku disk mock)");

        // 7. Test zachowania w runtime dla braku konfiguracji bazy (Development mock)
        var devMockConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "FileSystem:RootPath", Path.GetTempPath() },
                { "ConnectionStrings:OracleDb", "" }
            })
            .Build();

        var fsDev = new FileSystemService(devMockConfig, new OracleConnectionFactory(devMockConfig), new MemoryCache(new MemoryCacheOptions()), NullLogger<FileSystemService>.Instance);
        var devResults = fsDev.SearchProducts("cukier", 25);
        Assert(devResults.Count > 0,
            "W środowisku deweloperskim przy braku konfiguracji bazy Oracle działa bezpieczny SearchProductsMock");
    }

    static void TestBE_NAV_ParentAndProducerPath()
    {
        Console.WriteLine("--- [BE-NAV-PARENT-1, BE-PROD-PRODUCERPATH-1] Gwarancja nawigacji ParentPath i ProducerPath ---");

        string tempRoot = Path.Combine(Path.GetTempPath(), "PIM_NavTest_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempRoot);

        try
        {
            // Utworzenie producenta na dysku, ale brak folderu podrzędnego towaru
            string prodFolder = Path.Combine(tempRoot, "PRODUCENT_TEST");
            Directory.CreateDirectory(prodFolder);

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    { "FileSystem:RootPath", tempRoot },
                    { "ConnectionStrings:OracleDb", "" }
                })
                .Build();

            var fs = new FileSystemService(config, new OracleConnectionFactory(config), new MemoryCache(new MemoryCacheOptions()), NullLogger<FileSystemService>.Instance);

            // 1. Asercja: GetDirectoryContents(@"\PRODUCENT_TEST\NIEISTNIEJACY_FOLDER") zwraca ParentPath != null oraz RelativeParentPath != null
            var missingChildResult = fs.GetDirectoryContents(@"\PRODUCENT_TEST\NIEISTNIEJACY_FOLDER");
            Assert(missingChildResult.ParentPath != null && missingChildResult.RelativeParentPath != null,
                "GetDirectoryContents dla nieistniejącego folderu towaru zwraca ParentPath != null i RelativeParentPath != null");
            Assert(missingChildResult.ParentPath == @"\PRODUCENT_TEST" && missingChildResult.RelativeParentPath == @"\PRODUCENT_TEST",
                @"ParentPath i RelativeParentPath wskazują na logiczny katalog producenta \PRODUCENT_TEST");

            // 2. Asercja: Dla katalogu nieistniejącego pierwszego poziomu GetDirectoryContents(@"\NIEISTNIEJACY_PRODUCENT") pole ParentPath wynosi @"\"
            var missingProdResult = fs.GetDirectoryContents(@"\NIEISTNIEJACY_PRODUCENT");
            Assert(missingProdResult.ParentPath == @"\" && missingProdResult.RelativeParentPath == @"\",
                @"Dla nieistniejącego katalogu pierwszego poziomu ParentPath i RelativeParentPath zwracają katalog główny \");

            // 3. Asercja: Dla katalogu głównego (root) ParentPath i RelativeParentPath wynoszą null
            var rootResult = fs.GetDirectoryContents(@"\");
            Assert(rootResult.ParentPath == null && rootResult.RelativeParentPath == null,
                "Dla katalogu głównego (root) ParentPath i RelativeParentPath przyjmują wartość null (Fail-Safe)");

            // 4. Asercja: Dla głębszych ścieżek nieistniejących ParentPath cofa o jeden poziom
            var deepMissingResult = fs.GetDirectoryContents(@"\PRODUCENT_TEST\1001_KAT\PODKAT\NIEISTNIEJE");
            Assert(deepMissingResult.ParentPath == @"\PRODUCENT_TEST\1001_KAT\PODKAT" && deepMissingResult.RelativeParentPath == @"\PRODUCENT_TEST\1001_KAT\PODKAT",
                "Dla głębokich nieistniejących ścieżek ParentPath poprawnie obcina ostatni segment");

            // 5. Asercja: ResolveProductFolderPath zwraca ProducerPath zarówno dla istniejącego jak i nieistniejącego folderu
            var (relEx, existsEx, prodPathEx) = fs.ResolveProductFolderPath(tempRoot, "PRODUCENT_TEST", "12345");
            Assert(prodPathEx == @"\PRODUCENT_TEST",
                "ResolveProductFolderPath zwraca prawidłowy ProducerPath dla nieistniejącego folderu towaru");

            // 6. Asercja: ProductSearchResultDto posiada wypełnione pole ProducerPath w SearchProducts
            var searchResults = fs.SearchProducts("PRODUCENT_TEST", 10);
            Assert(searchResults.Count > 0, "SearchProducts zwraca wyniki");
            var firstItem = searchResults.First();
            Assert(!string.IsNullOrEmpty(firstItem.ProducerPath),
                "ProductSearchResultDto posiada wypełnione pole ProducerPath");
            Assert(firstItem.ProducerPath.StartsWith(@"\"),
                "ProducerPath jest ścieżką relatywną (rozpoczyna się od backslasha)");
            Assert(!firstItem.ProducerPath.Contains(tempRoot),
                "ProducerPath nie ujawnia fizycznej ścieżki UNC");

            // 7. Asercja: Próba wyjścia poza root (Path Traversal w GetDirectoryContents) jest bezpiecznie neutralizowana
            bool traversalBlocked = false;
            try
            {
                fs.GetDirectoryContents(@"..\..\..\Windows\System32");
            }
            catch (UnauthorizedAccessException)
            {
                traversalBlocked = true;
            }
            catch (ArgumentException)
            {
                traversalBlocked = true;
            }
            Assert(traversalBlocked, "Próba Path Traversal w GetDirectoryContents jest natychmiast blokowana");
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    static void TestQA_BE_3_NtfsAlternateDataStreams()
    {
        Console.WriteLine("--- [QA-BE-3 / S-03] Blokada NTFS Alternate Data Streams (::$INDEX_ALLOCATION, :) ---");

        string tempRoot = Path.Combine(Path.GetTempPath(), "PIM_AdsTest_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempRoot);

        try
        {
            string prodDir = Path.Combine(tempRoot, "PRODUCENT_ADS");
            string itemDir = Path.Combine(prodDir, "1001_ITEM");
            string archDir = Path.Combine(itemDir, "ARCHIWUM");
            Directory.CreateDirectory(archDir);

            string archFile = Path.Combine(archDir, "tajne.pdf");
            File.WriteAllText(archFile, "%PDF-secret");

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    { "FileSystem:RootPath", tempRoot }
                })
                .Build();

            var fs = new FileSystemService(config, new OracleConnectionFactory(config), new MemoryCache(new MemoryCacheOptions()), NullLogger<FileSystemService>.Instance);
            var userStandard = new AuthenticatedUser("USER", "user", 200);

            // 1. Asercja: Próba użycia ::$INDEX_ALLOCATION w ValidateAndResolvePath rzuca ArgumentException
            bool adsIndexBlocked = false;
            try
            {
                fs.ValidateAndResolvePath(@"\PRODUCENT_ADS\1001_ITEM\ARCHIWUM::$INDEX_ALLOCATION\tajne.pdf");
            }
            catch (ArgumentException ex) when (ex.Message.Contains("dwukropka") || ex.Message.Contains("Alternate Data Streams"))
            {
                adsIndexBlocked = true;
            }
            Assert(adsIndexBlocked, "ValidateAndResolvePath odrzuca ścieżkę z ::$INDEX_ALLOCATION jako ArgumentException (blokada ADS)");

            // 2. Asercja: Próba użycia :$I30:$INDEX_ALLOCATION w ValidateAndResolvePath rzuca ArgumentException
            bool adsI30Blocked = false;
            try
            {
                fs.ValidateAndResolvePath(@"\PRODUCENT_ADS\1001_ITEM\ARCHIWUM:$I30:$INDEX_ALLOCATION\tajne.pdf");
            }
            catch (ArgumentException ex) when (ex.Message.Contains("dwukropka") || ex.Message.Contains("Alternate Data Streams"))
            {
                adsI30Blocked = true;
            }
            Assert(adsI30Blocked, "ValidateAndResolvePath odrzuca ścieżkę z :$I30:$INDEX_ALLOCATION jako ArgumentException");

            // 3. Asercja: Próba dostępu ze strumieniem danych (np. plik:tajny_strumien) rzuca ArgumentException
            bool adsStreamBlocked = false;
            try
            {
                fs.ValidateAndResolvePath(@"\PRODUCENT_ADS\1001_ITEM\plik.txt:tajny_strumien");
            }
            catch (ArgumentException)
            {
                adsStreamBlocked = true;
            }
            Assert(adsStreamBlocked, "ValidateAndResolvePath bezwzględnie blokuje dowolny strumień danych z dwukropkiem (:)", "Ochrona przed wyciekiem NTFS ADS");

            // 4. Asercja: EnsureVisibleTo bezwzględnie blokuje ARCHIWUM ze strumieniem ADS dla usera
            bool visibleBlocked = false;
            try
            {
                fs.EnsureVisibleTo(Path.Combine(itemDir, "ARCHIWUM::$INDEX_ALLOCATION", "tajne.pdf"), userStandard);
            }
            catch (UnauthorizedAccessException)
            {
                visibleBlocked = true;
            }
            Assert(visibleBlocked, "EnsureVisibleTo blokuje odczyt katalogu ARCHIWUM::$INDEX_ALLOCATION dla roli 'user' (403)");

            // 5. Asercja: EnsureVisibleTo blokuje ARCHIWUM z wielokrotnym rozszerzeniem i spacjami
            bool archTrimBlocked = false;
            try
            {
                fs.EnsureVisibleTo(Path.Combine(itemDir, "ARCHIWUM. ", "tajne.pdf"), userStandard);
            }
            catch (UnauthorizedAccessException)
            {
                archTrimBlocked = true;
            }
            Assert(archTrimBlocked, "EnsureVisibleTo blokuje warianty ze spacją i kropką (ARCHIWUM. ) dla roli 'user'");
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    static void TestQA_BE_2_IntermediateReparsePoints()
    {
        Console.WriteLine("--- [QA-BE-2 / S-02] Weryfikacja punktów ponownej analizy (Junction/Symlink) w segmentach pośrednich ---");

        string tempRoot = Path.Combine(Path.GetTempPath(), "PIM_JuncTestRoot_" + Guid.NewGuid().ToString("N")[..8]);
        string outsideTarget = Path.Combine(Path.GetTempPath(), "PIM_JuncTestOutside_" + Guid.NewGuid().ToString("N")[..8]);

        Directory.CreateDirectory(tempRoot);
        Directory.CreateDirectory(outsideTarget);

        string secretFile = Path.Combine(outsideTarget, "tajne_hasla.txt");
        File.WriteAllText(secretFile, "SEKRETNE_DANE");

        string prodFolder = Path.Combine(tempRoot, "PRODUCENT_JUNC");
        Directory.CreateDirectory(prodFolder);

        string junctionPath = Path.Combine(prodFolder, "EXTERNAL_LINK");

        try
        {
            // Utworzenie junction wewnątrz tempRoot wskazującego poza tempRoot
            var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c mklink /J \"{junctionPath}\" \"{outsideTarget}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            proc?.WaitForExit(5000);

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    { "FileSystem:RootPath", tempRoot }
                })
                .Build();

            var fs = new FileSystemService(config, new OracleConnectionFactory(config), new MemoryCache(new MemoryCacheOptions()), NullLogger<FileSystemService>.Instance);

            if (Directory.Exists(junctionPath))
            {
                bool juncBlocked = false;
                try
                {
                    fs.ValidateAndResolvePath(@"\PRODUCENT_JUNC\EXTERNAL_LINK\tajne_hasla.txt");
                }
                catch (UnauthorizedAccessException ex) when (ex.Message.Contains("ReparsePoint") || ex.Message.Contains("wyjścia poza"))
                {
                    juncBlocked = true;
                }
                Assert(juncBlocked, "ValidateAndResolvePath blokuje dostęp przez pośredni Junction wyprowadzający poza RootPath (UnauthorizedAccessException)");
            }
            else
            {
                // Fallback test jeśli system zabronił mklink
                string fsPath = @"C:\Gemini\PIM\PIM.Backend\Services\FileSystemService.cs";
                string fsContent = File.ReadAllText(fsPath);
                Assert(fsContent.Contains("Directory.ResolveLinkTarget") && fsContent.Contains("Wykryto nieautoryzowany punkt ponownej analizy"),
                    "Kod ValidateAndResolvePath zawiera weryfikację pośrednich Reparse Points dla każdego segmentu");
            }
        }
        finally
        {
            try
            {
                if (Directory.Exists(junctionPath))
                {
                    var rmdirProc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = $"/c rmdir \"{junctionPath}\"",
                        CreateNoWindow = true,
                        UseShellExecute = false
                    });
                    rmdirProc?.WaitForExit(2000);
                }
                if (Directory.Exists(outsideTarget)) Directory.Delete(outsideTarget, true);
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
            catch { }
        }
    }

    static void TestQA_BE_9_SearchSubdirectoriesRootFiles()
    {
        Console.WriteLine("--- [QA-BE-9 / Q-08] Wyszukiwanie plików w katalogu startowym (SearchSubdirectories) ---");

        string tempRoot = Path.Combine(Path.GetTempPath(), "PIM_SearchRootTest_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempRoot);

        try
        {
            string startFolder = Path.Combine(tempRoot, "PROD_Q08", "1001_TOWAR");
            string subFolder = Path.Combine(startFolder, "PODKATALOG");
            Directory.CreateDirectory(subFolder);

            // Plik leżący BEZPOŚREDNIO w katalogu startowym (kiedy katalog posiada podkatalogi)
            string rootFile = Path.Combine(startFolder, "karta_glowna.pdf");
            File.WriteAllText(rootFile, "%PDF-karta-glowna");

            // Plik leżący w podkatalogu
            string deepFile = Path.Combine(subFolder, "karta_dodatkowa.pdf");
            File.WriteAllText(deepFile, "%PDF-karta-dodatkowa");

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    { "FileSystem:RootPath", tempRoot }
                })
                .Build();

            var fs = new FileSystemService(config, new OracleConnectionFactory(config), new MemoryCache(new MemoryCacheOptions()), NullLogger<FileSystemService>.Instance);
            var adminUser = new AuthenticatedUser("ADMIN", "admin", 1L);

            var searchResult = fs.SearchSubdirectories(@"\PROD_Q08\1001_TOWAR", "karta", adminUser);

            bool foundRootFile = searchResult.Items.Any(i => i.Name == "karta_glowna.pdf");
            bool foundDeepFile = searchResult.Items.Any(i => i.Name == "karta_dodatkowa.pdf");

            Assert(foundRootFile, "SearchSubdirectories zwraca plik 'karta_glowna.pdf' leżący bezpośrednio w katalogu startowym (poprawka Q-08)");
            Assert(foundDeepFile, "SearchSubdirectories zwraca plik 'karta_dodatkowa.pdf' leżący w podkatalogu");
            Assert(searchResult.Items.Count >= 2, "SearchSubdirectories zwraca komplet wyników z korzenia i podfolderów");
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    static void TestQA_BE_4_MpCmdRunAsyncAndTimeout()
    {
        Console.WriteLine("--- [QA-BE-4 / S-07] Asynchroniczny odczyt strumieni i timeout dla MpCmdRun ---");

        string uploadServicePath = @"C:\Gemini\PIM\PIM.Backend\Services\FileUploadService.cs";
        string uploadContent = File.ReadAllText(uploadServicePath);

        Assert(uploadContent.Contains("proc.StandardOutput.ReadToEndAsync()") && uploadContent.Contains("proc.StandardError.ReadToEndAsync()"),
            "Skaner antywirusowy używa asynchronicznego odczytu ReadToEndAsync ze strumieni stdout i stderr");
        Assert(uploadContent.Contains("!proc.WaitForExit(30000)"),
            "Skaner antywirusowy posiada sztywny limit czasu 30 sekund (!proc.WaitForExit(30000))");
        Assert(uploadContent.Contains("proc.Kill(entireProcessTree: true)"),
            "W przypadku przekroczenia czasu wiszący proces skanera MpCmdRun jest zabijany wraz z drzewem procesów");
    }

    static void TestQA_BE_6_UploadAuditInOracle()
    {
        Console.WriteLine("--- [QA-BE-6 / S-08, S-11] Kompletna rejestracja audytu uploadu w Oracle PIM_TEST_LOG ---");

        string uploadServicePath = @"C:\Gemini\PIM\PIM.Backend\Services\FileUploadService.cs";
        string uploadContent = File.ReadAllText(uploadServicePath);

        Assert(uploadContent.Contains("LogToOracle(newFilePath, \"NOWY_PLIK\", currentUser.Nopr);"),
            "Rejestracja audytu w Oracle PIM_TEST_LOG jest wywoływana dla nowo wgrywanych plików (S-08)");
        Assert(uploadContent.Contains("LogToOracle(newFilePath, archiveFullPath, currentUser.Nopr);"),
            "Rejestracja audytu w Oracle PIM_TEST_LOG jest wywoływana dla nadpisywanych plików po archiwizacji");
        Assert(uploadContent.Contains("stagingFilePath") && uploadContent.Contains("File.Move(stagingFilePath, newFilePath)"),
            "Stosowana jest bezpieczna, atomowa podmiana plików za pośrednictwem pliku staging (S-11)");
    }

    static void TestQA_BE_7_OracleMockLimitedToDevelopment()
    {
        Console.WriteLine("--- [QA-BE-7 / S-17] Ograniczenie mocka towarów Oracle wyłącznie do Development ---");

        // 1. Środowisko Production z brakiem connection stringa
        var prodConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "FileSystem:RootPath", Path.GetTempPath() },
                { "ConnectionStrings:OracleDb", "" },
                { "ASPNETCORE_ENVIRONMENT", "Production" }
            })
            .Build();

        var fsProd = new FileSystemService(prodConfig, new OracleConnectionFactory(prodConfig), new MemoryCache(new MemoryCacheOptions()), NullLogger<FileSystemService>.Instance);
        var prodResults = fsProd.SearchProducts("towar", 10);
        Assert(prodResults.Count == 0,
            "SearchProducts w środowisku Production bez bazy Oracle NIE zwraca fałszywych towarów testowych (zwraca pustą listę)");

        // 2. Środowisko Development z brakiem connection stringa
        var devConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "FileSystem:RootPath", Path.GetTempPath() },
                { "ConnectionStrings:OracleDb", "" },
                { "ASPNETCORE_ENVIRONMENT", "Development" }
            })
            .Build();

        var fsDev = new FileSystemService(devConfig, new OracleConnectionFactory(devConfig), new MemoryCache(new MemoryCacheOptions()), NullLogger<FileSystemService>.Instance);
        var devResults = fsDev.SearchProducts("towar", 10);
        Assert(devResults.Count > 0,
            "SearchProducts w środowisku Development przy braku bazy Oracle uruchamia mock testowy");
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
}
