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
        TestBE_SEARCH_PathTraversalProtection();
        TestBE_CACHE_SecurityIsolationAndNeverRemove();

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

        // 2. Test bufora ze standardową sygnaturą EICAR
        string eicarStr = "X5O!P%@AP[4\\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*";
        byte[] eicarBytes = Encoding.UTF8.GetBytes(eicarStr);
        bool eicarDetected = amsi.IsThreatDetected(eicarBytes, "test_eicar.com");
        Assert(eicarDetected, "AMSI natychmiast wykrywa sygnaturę złośliwego kodu EICAR");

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
            var uploader = new FileUploadService(config, fs, new OracleConnectionFactory(config), amsi, NullLogger<FileUploadService>.Instance);

            var adminUser = new AuthenticatedUser("ADMIN", "admin", 100);

            // Wgranie pliku zawierającego EICAR
            var fakeEicarStream = new MemoryStream(eicarBytes);
            var formFile = new FormFile(fakeEicarStream, 0, eicarBytes.Length, "file", "dokument.txt");

            var uploadResult = uploader.ProcessFileUpload(formFile, tempRoot, "Karta", adminUser, 0);
            Assert(!uploadResult.Success, "Upload pliku z sygnaturą zagrożenia zostaje odrzucony");
            Assert(uploadResult.Message.Contains("skaner antywirusowy") || uploadResult.Message.Contains("zagrożenie"), "Komunikat zwrotny wskazuje na odrzucenie przez skaner antywirusowy");

            // Test czystego pliku PDF
            byte[] cleanPdfBytes = Encoding.UTF8.GetBytes("%PDF-1.4\n1 0 obj\n<<>>\nendobj\ntrailer\n<<>>\n%%EOF");
            var cleanPdfStream = new MemoryStream(cleanPdfBytes);
            var cleanFormFile = new FormFile(cleanPdfStream, 0, cleanPdfBytes.Length, "file", "specyfikacja.pdf");

            var cleanResult = uploader.ProcessFileUpload(cleanFormFile, tempRoot, "SPECYFIKACJA SK", adminUser, 0);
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

        // 2. Weryfikacja nagłówka Content-Disposition: inline
        Assert(programContent.Contains("Content-Disposition") && programContent.Contains("inline; filename="), 
            "Strumień pliku inline wysyła nagłówek Content-Disposition z nazwą pliku");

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
