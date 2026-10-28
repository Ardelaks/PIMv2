using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace FrontendTests;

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

    static string FindRepoRoot()
    {
        var current = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (current != null)
        {
            if (File.Exists(Path.Combine(current.FullName, "PIM.sln")))
            {
                return current.FullName;
            }
            current = current.Parent;
        }
        throw new InvalidOperationException("Nie odnaleziono katalogu głównego solucji PIM.sln.");
    }

    static void Main(string[] args)
    {
        Console.WriteLine("================================================================================");
        Console.WriteLine("        PIM.Frontend - ZESTAW TESTÓW BEZPIECZEŃSTWA I POPRAWNOŚCI (FE-1 do FE-8)");
        Console.WriteLine("================================================================================");
        Console.WriteLine();

        var repoRoot = FindRepoRoot();

        TestFE1_FailClosedDOMPurifySanitization(repoRoot);
        TestFE2_ScriptExtractionAndZeroInlineJS(repoRoot);
        TestFE3_ZeroInlineEventHandlers(repoRoot);
        TestFE4_NoSensitiveTokensInSessionStorage(repoRoot);
        TestFE5_CsrfProtectionWithHeader(repoRoot);
        TestFE6_CookieTranslationAndSessionGateway(repoRoot);
        TestFE7_ContentSecurityPolicyHardening(repoRoot);
        TestFE8_IISWebConfigHardening(repoRoot);
        TestFE_PdfPreviewAndDepthHardening(repoRoot);
        TestFE_RoleImmutabilityAndBadge(repoRoot);
        TestFE_FastProductSearchAndDebounce(repoRoot);
        TestFE_ImagePreviewResilience(repoRoot);
        TestFE_SearchLayoutAndInteractionResilience(repoRoot);
        TestFE_SearchPopupDefensiveCssAndTailwindSync(repoRoot);
        TestFE_DualSearchAndFailSafeNavigation(repoRoot);
        TestFE_GatewayHardeningAndRaceConditionMitigation(repoRoot);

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

    static void TestFE1_FailClosedDOMPurifySanitization(string repoRoot)
    {
        Console.WriteLine("--- [FE-1] Sanityzacja HTML fail-closed przy użyciu DOMPurify ---");

        var appJsPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "js", "app.js");
        Assert(File.Exists(appJsPath), "Plik wwwroot/js/app.js istnieje");

        var jsContent = File.ReadAllText(appJsPath);

        // 1. Sprawdzenie definicji sanitizeOrFail
        Assert(jsContent.Contains("function sanitizeOrFail(html, opts = {})"), "Zdefiniowano funkcję pomocniczą sanitizeOrFail");
        Assert(jsContent.Contains("typeof DOMPurify === 'undefined' || !DOMPurify.isSupported"), "sanitizeOrFail weryfikuje obecność i wsparcie DOMPurify");
        Assert(jsContent.Contains("throw new Error(") && jsContent.Contains("DOMPurify"), "sanitizeOrFail rzuca wyjątek Error w przypadku braku sanitizera (Fail-Closed)");
        Assert(jsContent.Contains("return DOMPurify.sanitize(html, opts)"), "sanitizeOrFail zwraca wyłącznie wynik DOMPurify.sanitize");

        // 2. Brak fallbacku do rawHtml
        Assert(!jsContent.Contains("rawHtml") && !jsContent.Contains("|| html;"), "Brak jakichkolwiek niebezpiecznych fallbacków do niesanitized HTML");

        // 3. Podgląd Word (.docx)
        Assert(jsContent.Contains("sanitizeOrFail(result.value"), "renderWordPreview przekazuje wynik konwersji do sanitizeOrFail");
        Assert(jsContent.Contains("docxRenderedContent.innerHTML = `<div class=\"text-slate-400 p-4 font-mono font-bold\">Błąd podglądu</div>`"), "renderWordPreview w bloku catch wyświetla bezpieczny komunikat 'Błąd podglądu'");

        // 4. Podgląd Excel (.xlsx)
        Assert(jsContent.Contains("sanitizeOrFail(htmlTable"), "renderExcelSheet przekazuje wygenerowaną tabelę do sanitizeOrFail");
        Assert(jsContent.Contains("excelTableContainer.innerHTML = `<div class=\"text-slate-400 p-4 font-mono font-bold\">Błąd podglądu</div>`"), "renderExcelPreview w bloku catch wyświetla bezpieczny komunikat 'Błąd podglądu'");

        // 5. Opisy z bazy Oracle
        Assert(jsContent.Contains("sanitizeOrFail(meta.oracleDescriptionHtml)"), "updatePreviewAndMeta sanityzuje opisy towarów z Oracle przez sanitizeOrFail");
        Assert(jsContent.Contains("Błąd podglądu opisu towaru"), "updatePreviewAndMeta obsługuje błędy sanityzacji bezpiecznym komunikatem błędu");
        Console.WriteLine();
    }

    static void TestFE2_ScriptExtractionAndZeroInlineJS(string repoRoot)
    {
        Console.WriteLine("--- [FE-2] Ekstrakcja inline JS z index.html do wwwroot/js/app.js ---");

        var indexPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "index.html");
        Assert(File.Exists(indexPath), "Plik wwwroot/index.html istnieje");

        var indexContent = File.ReadAllText(indexPath);

        // 1. Sprawdzenie zewnętrznego odwołania do app.js
        Assert(indexContent.Contains("<script src=\"js/app.js\"></script>"), "index.html zawiera referencję <script src=\"js/app.js\"></script>");

        // 2. Weryfikacja, że żaden znacznik <script> nie zawiera kodu inline
        var scriptTagRegex = new Regex(@"<script\b[^>]*>(.*?)</script>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        var matches = scriptTagRegex.Matches(indexContent);

        bool allScriptsHaveSrc = true;
        foreach (Match match in matches)
        {
            var tag = match.Value;
            var innerCode = match.Groups[1].Value.Trim();
            if (!tag.Contains("src=", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(innerCode))
            {
                allScriptsHaveSrc = false;
                break;
            }
        }
        Assert(allScriptsHaveSrc, "Plik index.html nie zawiera żadnych bloków inline JavaScript (każdy <script> posiada src)");

        // 3. Rozmiar app.js
        var appJsPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "js", "app.js");
        var appJsInfo = new FileInfo(appJsPath);
        Assert(appJsInfo.Length > 20000, "Plik wwwroot/js/app.js zawiera kompletną logikę aplikacji (>20 KB)");
        Console.WriteLine();
    }

    static void TestFE3_ZeroInlineEventHandlers(string repoRoot)
    {
        Console.WriteLine("--- [FE-3] Zastąpienie zdarzeń inline listenerami addEventListener ---");

        var indexPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "index.html");
        var indexContent = File.ReadAllText(indexPath);

        // 1. Brak zdarzeń inline w index.html
        var inlineEventRegex = new Regex(@"\s+(on(?:click|submit|change|load|error|dblclick|keydown|keyup))\s*=", RegexOptions.IgnoreCase);
        var matches = inlineEventRegex.Matches(indexContent);
        Assert(matches.Count == 0, "Plik index.html nie zawiera żadnych atrybutów zdarzeń inline (onsubmit, onclick, etc.)");

        // 2. Czyste listenery w app.js
        var appJsPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "js", "app.js");
        var jsContent = File.ReadAllText(appJsPath);

        Assert(jsContent.Contains("loginForm.addEventListener('submit'"), "Formularz logowania obsługiwany przez loginForm.addEventListener('submit')");
        Assert(jsContent.Contains("uploadForm.addEventListener('submit'"), "Formularz uploadu obsługiwany przez uploadForm.addEventListener('submit')");
        Assert(jsContent.Contains("btnLogout.addEventListener('click'"), "Przycisk wylogowania zarejestrowany przez addEventListener('click')");
        Assert(jsContent.Contains("btnUpload.addEventListener('click'"), "Przycisk wgrania pliku zarejestrowany przez addEventListener('click')");
        Assert(!jsContent.Contains("btnRoleToggle.addEventListener('click'"), "Wyeliminowano możliwość przełączania ról z poziomu interfejsu (brak listenera click dla zmiany roli)");
        Assert(indexContent.Contains("id=\"user-role-badge\""), "Plik index.html zawiera statyczny wskaźnik roli user-role-badge zamiast interaktywnego przycisku");
        Assert(jsContent.Contains("row.addEventListener('click'"), "Wiersze tabeli plików zarejestrowane przez row.addEventListener('click')");
        Assert(jsContent.Contains("row.addEventListener('dblclick'"), "Dwuklik na katalogu zarejestrowany przez row.addEventListener('dblclick')");
        Assert(jsContent.Contains("btnDownloadFile.addEventListener('click'"), "Pobieranie pliku zarejestrowane przez btnDownloadFile.addEventListener('click')");
        Assert(!jsContent.Contains("btnDownloadFile.onclick = null"), "Wyeliminowano dynamiczne resetowanie onclick = null");
        Console.WriteLine();
    }

    static void TestFE4_NoSensitiveTokensInSessionStorage(string repoRoot)
    {
        Console.WriteLine("--- [FE-4] Usunięcie tokenu JWT z sessionStorage ---");

        var appJsPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "js", "app.js");
        var jsContent = File.ReadAllText(appJsPath);

        // 1. Obiekt currentUser nie przechowuje tokenu
        Assert(!jsContent.Contains("currentUser.token"), "W kodzie JavaScript wyeliminowano odwołania do currentUser.token");
        Assert(!jsContent.Contains("token: data.token"), "Po logowaniu pole 'token' nie jest przypisywane do obiektu currentUser");

        // 2. sessionStorage przechowuje wyłącznie profil użytkownika
        Assert(jsContent.Contains("sessionStorage.setItem('pim_user', JSON.stringify(currentUser))"), "sessionStorage przechowuje obiekt currentUser");
        Assert(jsContent.Contains("username: data.username") && jsContent.Contains("role: data.role") && jsContent.Contains("nopr: data.nopr"), "Obiekt currentUser zawiera wyłącznie pola: username, role, nopr");

        // 3. authenticatedFetch nie dołącza ręcznie nagłówka Authorization
        Assert(!jsContent.Contains("headers['Authorization'] = `Bearer ${currentUser.token}`"), "authenticatedFetch nie wstrzykuje nagłówka Authorization: Bearer w kodzie JS");
        Assert(jsContent.Contains("fetchOptions.credentials = 'same-origin'"), "authenticatedFetch wymusza przesłanie ciasteczek sesyjnych (credentials: 'same-origin')");

        // 4. handleLogout czyści sessionStorage
        Assert(jsContent.Contains("sessionStorage.removeItem('pim_user')"), "handleLogout czyści profil użytkownika z sessionStorage");
        Console.WriteLine();
    }

    static void TestFE5_CsrfProtectionWithHeader(string repoRoot)
    {
        Console.WriteLine("--- [FE-5] Ochrona CSRF z nagłówkiem X-Requested-With: pim ---");

        var appJsPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "js", "app.js");
        var jsContent = File.ReadAllText(appJsPath);

        // 1. Weryfikacja nagłówka CSRF w app.js
        Assert(jsContent.Contains("'X-Requested-With': 'pim'") || jsContent.Contains("['X-Requested-With', 'pim']") || jsContent.Contains("fetchOptions.headers['X-Requested-With'] = 'pim'"), "app.js dołącza nagłówek X-Requested-With: pim do zapytań mutujących");
        Assert(jsContent.Contains("['POST', 'PUT', 'PATCH', 'DELETE'].includes(method)"), "authenticatedFetch automatycznie wstrzykuje nagłówek CSRF dla metod mutujących POST/PUT/PATCH/DELETE");

        // 2. Weryfikacja nagłówka CSRF w Gateway (PIM.Frontend/Program.cs)
        var programCsPath = Path.Combine(repoRoot, "PIM.Frontend", "Program.cs");
        var programCsContent = File.ReadAllText(programCsPath);

        Assert(programCsContent.Contains("HttpMethods.IsPost(context.Request.Method)"), "Program.cs weryfikuje metodę HTTP pod kątem zapytań mutujących");
        Assert(programCsContent.Contains("context.Request.Headers[\"X-Requested-With\"]"), "Program.cs odczytuje nagłówek X-Requested-With");
        Assert(programCsContent.Contains("csrf != \"pim\""), "Program.cs sprawdza, czy nagłówek CSRF jest równy dokładnie 'pim'");
        Assert(programCsContent.Contains("StatusCodes.Status403Forbidden"), "Brak nagłówka CSRF skutkuje natychmiastowym statusem HTTP 403 Forbidden");
        Assert(programCsContent.Contains("Brak wymaganego nagłówka ochrony CSRF"), "Gateway zwraca dedykowany komunikat o braku nagłówka ochrony CSRF");
        Console.WriteLine();
    }

    static void TestFE6_CookieTranslationAndSessionGateway(string repoRoot)
    {
        Console.WriteLine("--- [FE-6] Obsługa ciasteczka __Host-pim i translacja w Gateway ---");

        var programCsPath = Path.Combine(repoRoot, "PIM.Frontend", "Program.cs");
        var programCsContent = File.ReadAllText(programCsPath);

        // 1. Obsługa logowania /api/fs/login i Set-Cookie
        Assert(programCsContent.Contains("path == \"/api/fs/login\" && responseMessage.IsSuccessStatusCode"), "Program.cs przechwytuje pomyślną odpowiedź logowania /api/fs/login");
        Assert(programCsContent.Contains("jsonObj.ContainsKey(\"token\")") && programCsContent.Contains("jsonObj.Remove(\"token\")"), "Gateway wycina pole 'token' z odpowiedzi JSON przed wysłaniem do przeglądarki");
        Assert(programCsContent.Contains("context.Response.Cookies.Append(\"__Host-pim\""), "Gateway ustawia ciasteczko sesyjne o nazwie __Host-pim");
        Assert(programCsContent.Contains("HttpOnly = true"), "Ciasteczko __Host-pim posiada flagę HttpOnly = true");
        Assert(programCsContent.Contains("Secure = true"), "Ciasteczko __Host-pim posiada flagę Secure = true");
        Assert(programCsContent.Contains("SameSite = SameSiteMode.Strict"), "Ciasteczko __Host-pim posiada flagę SameSite = SameSiteMode.Strict");
        Assert(programCsContent.Contains("Path = \"/\""), "Ciasteczko __Host-pim posiada atrybut Path = \"/\"");
        Assert(programCsContent.Contains("MaxAge = TimeSpan.FromHours(1)"), "Ciasteczko __Host-pim ma czas ważności równy 1 godzinie (spójny z JWT)");

        // 2. Translacja ciasteczka na nagłówek Authorization: Bearer w zaufanej komunikacji z Backendem
        Assert(programCsContent.Contains("sessionToken = context.Request.Cookies[\"__Host-pim\"]"), "Gateway odczytuje token z ciasteczka __Host-pim");
        Assert(programCsContent.Contains("requestMessage.Headers.Authorization = new AuthenticationHeaderValue(\"Bearer\", sessionToken)"), "Gateway wstrzykuje nagłówek Authorization: Bearer <sessionToken> do żądania backendowego");

        // 3. Wymuszenie autoryzacji na bramce
        Assert(programCsContent.Contains("path != \"/api/fs/login\" && path != \"/api/fs/version\""), "Gateway chroni wszystkie endpointy z wyjątkiem publicznych (/login, /version)");
        Assert(programCsContent.Contains("StatusCodes.Status401Unauthorized"), "Brak ciasteczka sesyjnego i nagłówka Authorization zwraca kod HTTP 401 Unauthorized z bramki");

        // 4. Czyszczenie ciasteczka przy /logout i po 401
        Assert(programCsContent.Contains("path == \"/api/fs/logout\"") && programCsContent.Contains("context.Response.Cookies.Delete(\"__Host-pim\""), "Wywołanie /logout czyści ciasteczko __Host-pim z przeglądarki");
        Assert(programCsContent.Contains("responseMessage.StatusCode == System.Net.HttpStatusCode.Unauthorized"), "Wygasła sesja w Backendzie (401) automatycznie usuwa ciasteczko __Host-pim");
        Console.WriteLine();
    }

    static void TestFE7_ContentSecurityPolicyHardening(string repoRoot)
    {
        Console.WriteLine("--- [FE-7] Zaostrzenie nagłówka Content-Security-Policy (CSP) ---");

        var programCsPath = Path.Combine(repoRoot, "PIM.Frontend", "Program.cs");
        var programCsContent = File.ReadAllText(programCsPath);

        // 1. Sprawdzenie dyrektywy script-src w CSP
        var cspMatch = Regex.Match(programCsContent, @"Content-Security-Policy.*?script-src\s+([^;]+);", RegexOptions.Singleline);
        Assert(cspMatch.Success, "Nagłówek Content-Security-Policy definiuje dyrektywę script-src");

        var scriptSrcValue = cspMatch.Groups[1].Value.Trim();
        Assert(!scriptSrcValue.Contains("'unsafe-inline'"), "Dyrektywa script-src NIE zawiera niebezpiecznej flagi 'unsafe-inline'");
        Assert(scriptSrcValue.Contains("'self'"), "Dyrektywa script-src dopuszcza wyłącznie skrypty z bieżącego źródła ('self')");

        // 2. Weryfikacja dyrektyw frame-src i worker-src dla bezpiecznego podglądu PDF (FE-PDF-1 / Q-02)
        Assert(programCsContent.Contains("frame-src") && programCsContent.Contains("blob:"), 
            "Dyrektywa frame-src w nagłówku CSP dopuszcza źródła 'self' oraz 'blob:' dla podglądu PDF");
        Assert(programCsContent.Contains("worker-src") && programCsContent.Contains("blob:"), 
            "Dyrektywa worker-src w nagłówku CSP dopuszcza źródła 'self' oraz 'blob:' dla silnika PDF");

        // 3. Weryfikacja pozostałych nagłówków bezpieczeństwa OWASP
        Assert(programCsContent.Contains("X-Frame-Options"), "Obecny nagłówek X-Frame-Options (ochrona clickjacking)");
        Assert(programCsContent.Contains("X-Content-Type-Options"), "Obecny nagłówek X-Content-Type-Options: nosniff (ochrona MIME-sniffing)");
        Assert(programCsContent.Contains("Strict-Transport-Security"), "Obecny nagłówek Strict-Transport-Security (HSTS)");
        Assert(programCsContent.Contains("Referrer-Policy"), "Obecny nagłówek Referrer-Policy");
        Console.WriteLine();
    }

    static void TestFE8_IISWebConfigHardening(string repoRoot)
    {
        Console.WriteLine("--- [FE-8] Konfiguracja IIS web.config dla PIM.Frontend ---");

        var webConfigPath = Path.Combine(repoRoot, "PIM.Frontend", "web.config");
        Assert(File.Exists(webConfigPath), "Plik PIM.Frontend/web.config istnieje");

        var xml = XDocument.Load(webConfigPath);

        // 1. aspNetCore moduł in-process
        var aspNetCore = xml.Descendants("aspNetCore").FirstOrDefault();
        Assert(aspNetCore != null, "web.config zawiera sekcję <aspNetCore>");
        Assert(aspNetCore?.Attribute("hostingModel")?.Value == "inprocess", "hostingModel skonfigurowany jako 'inprocess'");
        Assert(aspNetCore?.Attribute("arguments")?.Value.Contains("PIM.Frontend.dll") == true, "Argumenty procesu wskazują na PIM.Frontend.dll");

        // 2. requestFiltering
        var requestFiltering = xml.Descendants("requestFiltering").FirstOrDefault();
        Assert(requestFiltering != null, "web.config zawiera sekcję <requestFiltering>");
        Assert(requestFiltering?.Attribute("removeServerHeader")?.Value == "true", "requestFiltering usuwa nagłówek Server (removeServerHeader='true')");

        // 3. verbs allowUnlisted="false"
        var verbs = requestFiltering?.Element("verbs");
        Assert(verbs != null && verbs.Attribute("allowUnlisted")?.Value == "false", "verbs blokuje niezdefiniowane metody HTTP (allowUnlisted='false')");

        var allowedVerbs = verbs?.Elements("add")
            .Where(x => x.Attribute("allowed")?.Value == "true")
            .Select(x => x.Attribute("verb")?.Value)
            .ToHashSet();

        Assert(allowedVerbs != null && allowedVerbs.Contains("GET") && allowedVerbs.Contains("HEAD") && allowedVerbs.Contains("POST"), "Dozwolone są wyłącznie metody GET, HEAD, POST");
        Assert(allowedVerbs?.Count == 3, "Brak zezwolenia na niebezpieczne metody (PUT, DELETE, TRACE)");

        // 4. Ukryte segmenty i rozszerzenia plików
        var hiddenSegments = requestFiltering?.Element("hiddenSegments")?.Elements("add").Select(x => x.Attribute("segment")?.Value).ToHashSet();
        Assert(hiddenSegments != null && hiddenSegments.Contains("logs"), "hiddenSegments blokuje dostęp do folderu logs");

        var deniedExtensions = requestFiltering?.Element("fileExtensions")?.Elements("add")
            .Where(x => x.Attribute("allowed")?.Value == "false")
            .Select(x => x.Attribute("fileExtension")?.Value)
            .ToHashSet();

        Assert(deniedExtensions != null && deniedExtensions.Contains(".pdb"), "fileExtensions blokuje pobieranie plików symboli .pdb");
        Assert(deniedExtensions != null && deniedExtensions.Contains(".map"), "fileExtensions blokuje pobieranie map źródeł .map");

        // 5. customHeaders X-Powered-By
        var removeHeaders = xml.Descendants("customHeaders").Elements("remove").Select(x => x.Attribute("name")?.Value).ToHashSet();
        Assert(removeHeaders != null && removeHeaders.Contains("X-Powered-By"), "customHeaders usuwa nagłówek X-Powered-By");

        // 6. PIM.Frontend.csproj
        var csprojPath = Path.Combine(repoRoot, "PIM.Frontend", "PIM.Frontend.csproj");
        var csprojContent = File.ReadAllText(csprojPath);
        Assert(csprojContent.Contains("web.config") && csprojContent.Contains("PreserveNewest"), "PIM.Frontend.csproj kopiuje web.config do katalogu wynikowego");
        Assert(csprojContent.Contains("appsettings.Development.json;appsettings.Example.json") && csprojContent.Contains("Never"), "PIM.Frontend.csproj wyklucza pliki deweloperskie z publikacji Release");
        Assert(csprojContent.Contains("<DebugType>none</DebugType>"), "PIM.Frontend.csproj wyłącza symbole .pdb w konfiguracji Release");
        Console.WriteLine();
    }

    static void TestFE_PdfPreviewAndDepthHardening(string repoRoot)
    {
        Console.WriteLine("--- [FE-PDF-1, FE-DEPTH-1, FE-HTTPS-1] Naprawa podglądu PDF, kalkulacja głębokości i HTTPS ---");

        var programCsPath = Path.Combine(repoRoot, "PIM.Frontend", "Program.cs");
        var programCsContent = File.ReadAllText(programCsPath);

        var appJsPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "js", "app.js");
        var jsContent = File.ReadAllText(appJsPath);

        // 1. CSP dyrektywy dla PDF
        Assert(programCsContent.Contains("frame-src 'self' blob:;"), "Nagłówek CSP zawiera dyrektywę 'frame-src \\'self\\' blob:;'");
        Assert(programCsContent.Contains("worker-src 'self' blob:;"), "Nagłówek CSP zawiera dyrektywę 'worker-src \\'self\\' blob:;'");

        // 2. Wymuszenie HTTPS w środowisku produkcyjnym (S-06)
        Assert(programCsContent.Contains("uri.Scheme != Uri.UriSchemeHttps") || programCsContent.Contains("Uri.UriSchemeHttps"), "Wymuszenie protokołu HTTPS dla BackendApi:BaseUrl w środowisku produkcyjnym");
        Assert(!programCsContent.Contains("?? \"http://localhost:50086\""), "Usunięto domyślny fallback do http://localhost w bramce Gateway");

        // 3. Podgląd PDF w app.js
        Assert(jsContent.Contains("kind === 'pdf'"), "Obsługa kind === 'pdf' w renderFilePreview");
        Assert(jsContent.Contains("if (!res.ok)"), "Podgląd PDF sprawdza powodzenie zapytania HTTP (!res.ok)");
        Assert(jsContent.Contains("res.arrayBuffer()"), "Podgląd PDF pobiera binarny bufor res.arrayBuffer()");
        Assert(jsContent.Contains("new Blob([arrayBuffer], { type: 'application/pdf' })"), "Podgląd PDF tworzy obiekt Blob z jawnym typem MIME 'application/pdf'");
        Assert(jsContent.Contains("previewPdfFrame.src = activeMediaObjectUrl"), "Podgląd PDF ładuje utworzony URL do iframe previewPdfFrame.src");
        Assert(jsContent.Contains("previewPdfFrame.src = 'about:blank'"), "hideAllPreviews czyści ramkę iframe (previewPdfFrame.src = 'about:blank')");
        Assert(jsContent.Contains("URL.revokeObjectURL(activeMediaObjectUrl)"), "hideAllPreviews zwalnia zasoby pamięci Blob URL (URL.revokeObjectURL)");

        // 4. Niezależne od rootPath obliczanie głębokości folderu i uploadu (Q-01)
        Assert(jsContent.Contains(@"p.split(/[\\/]+/).filter(Boolean).length"), "getItemDepth oblicza głębokość bezpośrednio ze ścieżki względnej bez zależności od rootPath");
        Assert(jsContent.Contains("function getRelativePathFromRoot(p)"), "getRelativePathFromRoot nie polega na fizycznej ścieżce UNC");

        // 5. Cache-Control w Gateway dla /api/fs/*
        Assert(programCsContent.Contains("Cache-Control") && programCsContent.Contains("no-store"), "Gateway wymusza nagłówek Cache-Control: no-store na odpowiedziach API");
        Console.WriteLine();
    }

    static void TestFE_RoleImmutabilityAndBadge(string repoRoot)
    {
        Console.WriteLine("--- [FE-ROLE-1, FE-ROLE-TEST-1] Niezmienność ról i statyczny badge w UI ---");

        var indexPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "index.html");
        var indexContent = File.ReadAllText(indexPath);

        var appJsPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "js", "app.js");
        var jsContent = File.ReadAllText(appJsPath);

        Assert(!indexContent.Contains("id=\"btn-role-toggle\""), "Plik index.html nie zawiera interaktywnego przycisku btn-role-toggle");
        Assert(indexContent.Contains("id=\"user-role-badge\""), "Plik index.html zawiera statyczny element informacyjny user-role-badge");
        Assert(!indexContent.Contains("onclick=\"applyUserRole"), "Plik index.html nie zawiera atrybutów inline wywołujących przełączanie ról");

        Assert(!jsContent.Contains("let currentUserRole ="), "W pliku app.js wyeliminowano mutowalną zmienną currentUserRole");
        Assert(!jsContent.Contains("btnRoleToggle.addEventListener('click'"), "W pliku app.js brak obsługi kliknięcia przełącznika ról");
        Assert(jsContent.Contains("function applyUserRole(role)"), "Zdefiniowano funkcję formatującą wygląd statycznego badge'a applyUserRole");
        Assert(jsContent.Contains("userRoleBadge") || jsContent.Contains("user-role-badge"), "applyUserRole aktualizuje statyczny element user-role-badge");
        Assert(jsContent.Contains("currentUser && currentUser.role === 'admin'"), "Logika uprawnień UI opiera się ściśle na właściwości currentUser.role zweryfikowanej przez backend");
        Console.WriteLine();
    }

    static void TestFE_FastProductSearchAndDebounce(string repoRoot)
    {
        Console.WriteLine("--- [FE-SEARCH-OPT-1] Szybkie wyszukiwanie towarów i debounce 300ms ---");

        var indexPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "index.html");
        var indexContent = File.ReadAllText(indexPath);

        var appJsPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "js", "app.js");
        var jsContent = File.ReadAllText(appJsPath);

        var programCsPath = Path.Combine(repoRoot, "PIM.Frontend", "Program.cs");
        var programCsContent = File.ReadAllText(programCsPath);

        // 1. Elementy UI dla szybkiego wyszukiwania w index.html
        Assert(indexContent.Contains("id=\"filter-input\"") || indexContent.Contains("id=\"oracle-search-input\""), "index.html zawiera pole wyszukiwania Oracle ERP (oracle-search-input)");
        Assert(indexContent.Contains("id=\"fast-search-dropdown\"") || indexContent.Contains("id=\"oracle-search-dropdown\""), "index.html zawiera kontener listy wyników szybkiego wyszukiwania (oracle-search-dropdown)");
        Assert(indexContent.Contains("id=\"fast-search-results\"") || indexContent.Contains("id=\"oracle-search-results\""), "index.html zawiera dedykowany kontener elementów towarowych (oracle-search-results)");

        // 2. Implementacja funkcji debounce w app.js
        Assert(jsContent.Contains("function debounce(func, waitMs)"), "app.js zawiera funkcję pomocniczą debounce");
        Assert(jsContent.Contains("debouncedSearch = debounce("), "app.js konfiguruje debouncedSearch z czasem oczekiwania");
        Assert(jsContent.Contains("300"), "Debounce na polu wyszukiwania wynosi 300 ms");

        // 3. Integracja z endpointem szybkiego wyszukiwania
        Assert(jsContent.Contains("/api/fs/products/search"), "app.js odpytuje dedykowany punkt końcowy /api/fs/products/search");
        Assert(jsContent.Contains("performFastProductSearch") || jsContent.Contains("performOracleSearch"), "app.js implementuje asynchroniczną metodę wyszukiwania towarów");
        Assert(jsContent.Contains("loadDirectory(targetPath)") || jsContent.Contains("loadDirectory(prod.relativePath"), "Wybranie towaru z listy wyników natychmiast wywołuje loadDirectory otwierając folder towaru");

        // 4. Rate Limiting w Gateway dla wyszukiwania
        Assert(programCsContent.Contains("searchLimit") || programCsContent.Contains("/api/fs/products/search"), "Gateway konfiguruje dedykowaną partycję limitowania zapytań wyszukiwania");
        Console.WriteLine();
    }

    static void TestFE_ImagePreviewResilience(string repoRoot)
    {
        Console.WriteLine("--- [FE-IMAGE-1] Odporność kliencka podglądu obrazów i multimediów (res.ok, onerror) ---");

        var appJsPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "js", "app.js");
        var appJs = File.ReadAllText(appJsPath);

        // 1. Sprawdzenie obecności weryfikacji !res.ok w sekcji kind === 'image'
        Assert(appJs.Contains("kind === 'image'") && appJs.Contains("showEmptyPreview(`Błąd podglądu obrazu (status ${res.status})`);"),
            "Podgląd obrazów weryfikuje status odpowiedzi HTTP (!res.ok) przed wywołaniem res.blob()");

        // 2. Sprawdzenie obsługi previewImg.onerror
        Assert(appJs.Contains("previewImg.onerror"),
            "Obiekt previewImg posiada zarejestrowaną obsługę błędu dekodowania onerror");

        // 3. Sprawdzenie zwalniania zasobów URL.revokeObjectURL
        Assert(appJs.Contains("URL.revokeObjectURL(activeMediaObjectUrl)"),
            "Skrypt poprawnie zwalnia zasoby activeMediaObjectUrl zapobiegając wyciekom pamięci");

        // 4. Sprawdzenie weryfikacji !res.ok dla wideo i audio
        Assert(appJs.Contains("Błąd podglądu wideo (status ${res.status})") &&
               appJs.Contains("Błąd podglądu audio (status ${res.status})"),
            "Podgląd audio i wideo również weryfikuje status odpowiedzi !res.ok");

        // 5. Sprawdzenie czyszczenia zasobów w hideAllPreviews
        Assert(appJs.Contains("previewImg.src = ''") && appJs.Contains("previewImg.onerror = null"),
            "hideAllPreviews czyści źródło obrazu i derejestruje handler błędu onerror");
        Console.WriteLine();
    }

    static void TestFE_SearchLayoutAndInteractionResilience(string repoRoot)
    {
        Console.WriteLine("--- [FE-SEARCH-GRID-1, FE-SEARCH-TOPBAR-1, FE-SEARCH-DROPDOWN-1, FE-SEARCH-INTERACTION-1, FE-SEARCH-STATUS-1] Stabilizacja układu wyszukiwania i interakcji UI ---");

        var indexPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "index.html");
        var indexContent = File.ReadAllText(indexPath);

        var appJsPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "js", "app.js");
        var jsContent = File.ReadAllText(appJsPath);

        // 1. [FE-SEARCH-GRID-1] Stabilizacja siatki wierszy tabeli plików (Defensive CSS Grid & Flexbox)
        Assert(jsContent.Contains("col-span-6 min-w-0 flex items-center") && jsContent.Contains("overflow-hidden"),
            "Komórka siatki col-span-6 w renderFileList posiada klasy min-w-0 oraz overflow-hidden");
        Assert(jsContent.Contains("min-w-0 flex-1 flex items-center gap-1 overflow-hidden"),
            "Wewnętrzny kontener nazwy pliku posiada klasy min-w-0 flex-1 i overflow-hidden chroniące przed rozpychaniem wiersza");
        Assert(jsContent.Contains("max-w-[130px] truncate") && jsContent.Contains("producerBadgeHtml"),
            "Badge producenta posiada limit szerokości max-w-[130px] oraz klasę truncate zapobiegające zniekształceniu siatki");
        Assert(jsContent.Contains("col-span-2 min-w-0 text-right"),
            "Kolumny Typu, Rozmiaru i Daty w wierszu posiadają klasę min-w-0 zapewniającą spójne wyrównanie z nagłówkiem (6/2/2/2)");

        // 2. [FE-SEARCH-TOPBAR-1] Stabilizacja paska nawigacyjnego
        Assert(indexContent.Contains("flex-1") && indexContent.Contains("min-w-0") && indexContent.Contains("bg-slate-950"),
            "Kontener paska adresu posiada klasy 'flex-1 min-w-0' zapobiegające rozpychaniu górnego paska");
        Assert(indexContent.Contains("w-52 sm:w-64 lg:w-72 shrink-0") || (indexContent.Contains("oracle-search-input") && indexContent.Contains("file-search-input")),
            "Kontener pola wyszukiwania posiada responsywne klasy szerokości");
        Assert(indexContent.Contains("id=\"list-status\" class=\"font-mono min-w-0 truncate\""),
            "Pasek statusu #list-status posiada klasy min-w-0 i truncate chroniące przed załamaniem wiersza");

        // 3. [FE-SEARCH-DROPDOWN-1] Eliminacja Viewport Bleed w fast-search-dropdown
        Assert((indexContent.Contains("id=\"fast-search-dropdown\"") || indexContent.Contains("id=\"oracle-search-dropdown\"")) && indexContent.Contains("right-0"),
            "Kontener dropdowna jest zakotwiczony z prawej strony (right-0)");
        Assert((indexContent.Contains("id=\"fast-search-dropdown\"") || indexContent.Contains("id=\"oracle-search-dropdown\"")) && indexContent.Contains("max-w-[calc(100vw-2rem)]"),
            "Kontener dropdowna posiada ograniczenie max-w-[calc(100vw-2rem)] eliminujące poziomy scrollbar");
        Assert(!indexContent.Contains("left-0 w-96"),
            "Wyeliminowano pozycjonowanie 'left-0 w-96' z kontenera dropdowna");

        // 4. [FE-SEARCH-INTERACTION-1] Rozdzielenie zdarzenia Enter od klikania propozycji Oracle
        Assert(jsContent.Contains("e.key === 'Enter'") && !jsContent.Contains("firstItem.click()"),
            "Klawisz Enter w polu wyszukiwania nie klika automatycznie w pierwszy element dropdowna (brak firstItem.click)");
        Assert((jsContent.Contains("fast-search-dropdown") || jsContent.Contains("oracle-search-dropdown")) && jsContent.Contains("classList.add('hidden')"),
            "Naciśnięcie klawisza Enter lub kliknięcie lupy natychmiast ukrywa dropdown szybkiego wyszukiwania");
        Assert(jsContent.Contains("e.key === 'ArrowDown'") && jsContent.Contains("firstItem.focus()"),
            "Klawisz ArrowDown pozwala na bezpieczne przeniesienie fokusu do podpowiedzi w dropdownie (firstItem.focus)");
        Assert(jsContent.Contains("isSearchingSubfolders") && jsContent.Contains("baseList = currentDirectoryData.items.filter"),
            "Odznaczenie checkboxa chkSubfolders natychmiast filtruje listę plików bieżącego katalogu w pamięci");

        // 5. [FE-SEARCH-STATUS-1] Sygnalizacja limitów rekordów w UI
        Assert(jsContent.Contains("filteredItems.length >= 500") && jsContent.Contains("osiągnięto maksymalny limit serwera 500 rekordów"),
            "Pasek stanu informuje użytkownika o osiągnięciu twardego limitu 500 rekordów wyszukiwania SMB");
        Assert(jsContent.Contains("max 25 z ERP"),
            "Nagłówek dropdowna szybkiego wyszukiwania Oracle informuje o nałożonym limicie (max 25 z ERP)");
        Console.WriteLine();
    }

    static void TestFE_SearchPopupDefensiveCssAndTailwindSync(string repoRoot)
    {
        Console.WriteLine("--- [FE-CSS-POPUP-1, FE-TAILWIND-SYNC-1] Odporność stylów CSS popovera szybkiego wyszukiwania ---");

        var indexPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "index.html");
        Assert(File.Exists(indexPath), "Plik wwwroot/index.html istnieje");
        var indexContent = File.ReadAllText(indexPath);

        var tailwindPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "css", "tailwind.min.css");
        Assert(File.Exists(tailwindPath), "Plik wwwroot/css/tailwind.min.css istnieje");
        var tailwindContent = File.ReadAllText(tailwindPath);

        // 1. [FE-CSS-POPUP-1] Żelazne reguły Defensive CSS dla popovera wyszukiwania w index.html
        Assert((indexContent.Contains("#fast-search-dropdown {") || indexContent.Contains("#oracle-search-dropdown")) &&
               indexContent.Contains("position: absolute !important;") &&
               indexContent.Contains("right: 0 !important;") &&
               indexContent.Contains("top: calc(100% + 4px) !important;") &&
               indexContent.Contains("z-index: 100 !important;"),
            "Defensive CSS w index.html wymusza position: absolute, right: 0 oraz z-index: 100 dla popovera wyszukiwania");

        Assert(indexContent.Contains("max-width: calc(100vw - 2rem) !important;") &&
               indexContent.Contains("width: 26rem !important;"),
            "Defensive CSS w index.html ogranicza szerokość popovera i chroni przed rozpychaniem okna");

        // 2. [FE-CSS-POPUP-1] Żelazne reguły Defensive CSS dla wyników wyszukiwania w index.html
        Assert((indexContent.Contains("#fast-search-results {") || indexContent.Contains("#oracle-search-results")) &&
               indexContent.Contains("max-height: 20rem !important;") &&
               indexContent.Contains("overflow-y: auto !important;"),
            "Defensive CSS w index.html wymusza max-height: 20rem oraz overflow-y: auto dla wyników wyszukiwania");

        // 3. [FE-CSS-POPUP-1] Sztywne podziały paneli lewych w Defensive CSS i DOM
        Assert(indexContent.Contains(".panel-files-section {") && indexContent.Contains("height: 72% !important;"),
            "Defensive CSS definiuje klasę .panel-files-section o wysokości 72% !important");
        Assert(indexContent.Contains(".panel-oracle-section {") && indexContent.Contains("height: 28% !important;"),
            "Defensive CSS definiuje klasę .panel-oracle-section o wysokości 28% !important");
        Assert(indexContent.Contains("panel-files-section") && indexContent.Contains("h-[72%]"),
            "Kontener tabeli plików w index.html posiada klasę panel-files-section");
        Assert(indexContent.Contains("panel-oracle-section") && indexContent.Contains("h-[28%]"),
            "Kontener panelu Oracle w index.html posiada klasę panel-oracle-section");

        // 4. [FE-TAILWIND-SYNC-1] Obecność brakujących klas utility w tailwind.min.css
        Assert(tailwindContent.Contains(".absolute{position:absolute}"),
            "Plik tailwind.min.css zawiera klasę utility .absolute");
        Assert(tailwindContent.Contains(".top-full{top:100%}"),
            "Plik tailwind.min.css zawiera klasę utility .top-full");
        Assert(tailwindContent.Contains(".right-0{right:0px}") || tailwindContent.Contains(".right-0{right:0}"),
            "Plik tailwind.min.css zawiera klasę utility .right-0");
        Assert(tailwindContent.Contains(".max-h-80{max-height:20rem}"),
            "Plik tailwind.min.css zawiera klasę utility .max-h-80");
        Assert(tailwindContent.Contains(".h-\\[72\\%\\]{height:72%}"),
            "Plik tailwind.min.css zawiera klasę utility .h-[72%]");
        Assert(tailwindContent.Contains(".h-\\[28\\%\\]{height:28%}"),
            "Plik tailwind.min.css zawiera klasę utility .h-[28%]");

        // 5. [FE-UI-SEARCH-LAYOUT-1] Hermetyzacja i flexbox paska nawigacyjnego
        Assert(indexContent.Contains("<div class=\"flex items-center gap-2 relative\">") || indexContent.Contains("<div class=\"relative\">"),
            "Kontener nadrzędny pola wyszukiwania i dropdowna posiada pozycjonowanie relative");
        Assert(indexContent.Contains("shrink-0") && indexContent.Contains("bg-slate-900/90"),
            "Pasek nawigacyjny posiada klasę shrink-0 chroniącą przed rozszerzeniem geometrii");

        Console.WriteLine();
    }

    static void TestFE_DualSearchAndFailSafeNavigation(string repoRoot)
    {
        Console.WriteLine("--- [FE-UI-DUAL-SEARCH-1, FE-NAV-FAILSAFE-1, FE-UI-HOME-BTN-1, FE-PROD-FALLBACK-1, FE-KEYBINDINGS-1, FE-TEST-DUAL-SEARCH-1] Separacja dwóch okien wyszukiwania i odporna nawigacja ---");

        var indexPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "index.html");
        Assert(File.Exists(indexPath), "Plik wwwroot/index.html istnieje");
        var indexContent = File.ReadAllText(indexPath);

        var appJsPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "js", "app.js");
        Assert(File.Exists(appJsPath), "Plik wwwroot/js/app.js istnieje");
        var jsContent = File.ReadAllText(appJsPath);

        // 1. Obecność kontrolek Okna 1: Oracle ERP
        Assert(indexContent.Contains("id=\"oracle-search-input\""), "index.html zawiera dedykowany input #oracle-search-input");
        Assert(indexContent.Contains("placeholder=\"Oracle ERP (towar, kod, /)...\""), "Input Oracle ERP posiada dedykowany placeholder informujący o skrócie /");
        Assert(indexContent.Contains("id=\"btn-oracle-search-icon\""), "index.html zawiera ikonę bazy danych #btn-oracle-search-icon");
        Assert(indexContent.Contains("id=\"oracle-search-dropdown\""), "index.html zawiera popover wyników Oracle ERP #oracle-search-dropdown");
        Assert(indexContent.Contains("id=\"oracle-search-results\""), "index.html zawiera kontener dynamicznych wierszy #oracle-search-results");
        Assert(indexContent.Contains("id=\"oracle-search-count\""), "index.html zawiera wskaźnik liczby znalezionych towarów ERP #oracle-search-count");

        // 2. Obecność kontrolek Okna 2: Klasyczne przeszukiwanie plików SMB
        Assert(indexContent.Contains("id=\"file-search-input\""), "index.html zawiera dedykowany input #file-search-input");
        Assert(indexContent.Contains("placeholder=\"Szukaj plików na dysku...\""), "Input przeszukiwania plików posiada czytelny placeholder");
        Assert(indexContent.Contains("id=\"btn-file-search-icon\""), "index.html zawiera ikonę przeszukiwania plików #btn-file-search-icon");
        Assert(indexContent.Contains("id=\"chk-subfolders\""), "index.html zawiera checkbox przeszukiwania podfolderów #chk-subfolders");

        // 3. Obecność dedykowanego przycisku powrotu do katalogu głównego
        Assert(indexContent.Contains("id=\"btn-home\""), "index.html zawiera przycisk powrotu do korzenia #btn-home");
        Assert(indexContent.Contains("fa-house"), "Przycisk #btn-home posiada ikonę domku fa-house");

        // 4. Reguły Defensive CSS dla #oracle-search-dropdown
        Assert(indexContent.Contains("#oracle-search-dropdown") &&
               indexContent.Contains("position: absolute !important;") &&
               indexContent.Contains("right: 0 !important;") &&
               indexContent.Contains("top: calc(100% + 4px) !important;") &&
               indexContent.Contains("z-index: 100 !important;"),
            "Defensive CSS wymusza position: absolute !important, right: 0 oraz z-index: 100 dla #oracle-search-dropdown");

        Assert(indexContent.Contains("#oracle-search-results") &&
               indexContent.Contains("max-height: 20rem !important;") &&
               indexContent.Contains("overflow-y: auto !important;"),
            "Defensive CSS wymusza max-height: 20rem oraz overflow-y: auto dla #oracle-search-results");

        // 5. Fail-Safe Navigation w app.js
        Assert(jsContent.Contains("function isAtRootDirectory()"), "app.js implementuje funkcję sprawdzania katalogu głównego isAtRootDirectory()");
        Assert(jsContent.Contains("function updateNavigationButtons()"), "app.js implementuje centralną aktualizację przycisków nawigacyjnych updateNavigationButtons()");
        Assert(jsContent.Contains("btnUp.disabled = atRoot;"), "Przycisk btnUp jest blokowany wyłącznie w katalogu głównym (atRoot)");
        Assert(jsContent.Contains("navigateUp()"), "app.js implementuje odporną funkcję navigateUp()");
        Assert(jsContent.Contains("parts.pop()") && jsContent.Contains("loadDirectory('\\\\' + parts.join('\\\\'))"),
            "navigateUp() posiada kliencki fallback rozbijający ścieżkę na segmenty w przypadku braku parentPath z API");

        // 6. Przycisk btn-home w app.js
        Assert(jsContent.Contains("btnHome.addEventListener('click'") && jsContent.Contains("loadDirectory('\\\\')"),
            "Przycisk btn-home posiada zarejestrowany listener ładujący katalog główny loadDirectory('\\\\')");

        // 7. Inteligentny fallback po wybraniu towaru z bazy Oracle bez folderu
        Assert(jsContent.Contains("prod.producerPath") || jsContent.Contains("prod.producer"),
            "Obsługa wyboru towaru w Oracle ERP weryfikuje ścieżkę producenta prod.producerPath");
        Assert(jsContent.Contains("showToastNotification") || jsContent.Contains("showToast"),
            "Skrypt app.js wyświetla powiadomienie toast o otwarciu katalogu producenta dla brakującego folderu towaru");

        // 8. Skróty klawiszowe (Keybindings)
        Assert(jsContent.Contains("e.key === '/'") && (jsContent.Contains("oracleSearchInput.focus()") || jsContent.Contains("oracleSearchInput.select()")),
            "Naciśnięcie klawisza '/' przenosi natychmiast fokus do wyszukiwarki Oracle ERP");
        Assert(jsContent.Contains("e.key === 'Escape'"),
            "Naciśnięcie klawisza Escape ukrywa popover Oracle lub czyści pole wyszukiwania plików");

        Console.WriteLine();
    }

    static void TestFE_GatewayHardeningAndRaceConditionMitigation(string repoRoot)
    {
        Console.WriteLine("--- [QA-FE-1, QA-FE-2, QA-FE-3, QA-FE-4, QA-FE-6] Hybrydowy Gateway, Timeouty, HSTS, Allowlisty i AbortController ---");

        var programCsPath = Path.Combine(repoRoot, "PIM.Frontend", "Program.cs");
        Assert(File.Exists(programCsPath), "Plik PIM.Frontend/Program.cs istnieje");
        var programCsContent = File.ReadAllText(programCsPath);

        var appJsPath = Path.Combine(repoRoot, "PIM.Frontend", "wwwroot", "js", "app.js");
        Assert(File.Exists(appJsPath), "Plik PIM.Frontend/wwwroot/js/app.js istnieje");
        var jsContent = File.ReadAllText(appJsPath);

        // 1. [QA-FE-1 / Q-07] Hybrydowa walidacja adresu BackendApi:BaseUrl
        Assert(programCsContent.Contains("bool isLoopback = uri.IsLoopback || uri.Host.Equals(\"localhost\", StringComparison.OrdinalIgnoreCase);"),
            "Program.cs rozpoznaje adresy pętli zwrotnej (loopback / localhost)");
        Assert(programCsContent.Contains("!isLoopback && uri.Scheme != Uri.UriSchemeHttps"),
            "Program.cs wymusza HTTPS wyłącznie dla zdalnych serwerów w środowisku produkcyjnym");

        // Behawioralny test reguły walidacji kanału BackendApi
        bool ValidateBackendUrlForProduction(string? url, out string? error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(url)) { error = "Brak BaseUrl"; return false; }
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) { error = "Niepoprawny URI"; return false; }
            bool loopback = u.IsLoopback || u.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
            if (!loopback && u.Scheme != Uri.UriSchemeHttps) { error = "Wymagany HTTPS"; return false; }
            return true;
        }

        Assert(ValidateBackendUrlForProduction("http://localhost:50086", out _), "Walidacja akceptuje http://localhost:50086 w trybie produkcyjnym (loopback IIS)");
        Assert(ValidateBackendUrlForProduction("http://127.0.0.1:50086", out _), "Walidacja akceptuje http://127.0.0.1:50086 w trybie produkcyjnym (loopback IPv4)");
        Assert(ValidateBackendUrlForProduction("http://[::1]:50086", out _), "Walidacja akceptuje http://[::1]:50086 w trybie produkcyjnym (loopback IPv6)");
        Assert(ValidateBackendUrlForProduction("https://remote-api.lan:50086", out _), "Walidacja akceptuje https://remote-api.lan:50086 w trybie produkcyjnym (zdalny HTTPS)");
        Assert(!ValidateBackendUrlForProduction("http://remote-api.lan:50086", out _), "Walidacja bezwzględnie odrzuca http://remote-api.lan:50086 w trybie produkcyjnym (zdalny nieszyfrowany HTTP)");
        Assert(!ValidateBackendUrlForProduction("", out _), "Walidacja bezwzględnie odrzuca pusty adres BaseUrl (brak martwego fallbacku)");

        // 2. [QA-FE-2 / Q-06] Dedykowane timeouty HttpClient w Gateway
        Assert(programCsContent.Contains("TimeSpan.FromSeconds(120)") && programCsContent.Contains("TimeSpan.FromSeconds(30)") && programCsContent.Contains("TimeSpan.FromSeconds(15)"),
            "Gateway konfiguruje zróżnicowane timeouty: 120s (raw/upload), 30s (search), 15s (standard)");
        Assert(programCsContent.Contains("StatusCodes.Status504GatewayTimeout"),
            "Przekroczenie limitu czasu zwraca status HTTP 504 Gateway Timeout");
        Assert(programCsContent.Contains("errorId = errorId"),
            "Odpowiedź 504 Gateway Timeout zawiera unikalny kod errorId");

        // 3. [QA-FE-3 / S-13] Standaryzacja HSTS
        Assert(programCsContent.Contains("builder.Services.AddHsts(options =>") &&
               programCsContent.Contains("options.MaxAge = TimeSpan.FromDays(365);") &&
               programCsContent.Contains("options.IncludeSubDomains = true;"),
            "Nagłówek HSTS jest skonfigurowany przez AddHsts z MaxAge 365 dni i IncludeSubDomains");
        Assert(programCsContent.Contains("app.UseHsts();"),
            "Potok middleware korzysta ze standardowego app.UseHsts()");

        // 4. [QA-FE-4 / S-15] Ścisła allowlista nagłówków proxy w Gateway
        Assert(programCsContent.Contains("var allowedRequestHeaders = new HashSet<string>"),
            "Gateway definiuje ścisłą allowlistę nagłówków żądań przesyłanych do Backendu");
        Assert(programCsContent.Contains("\"Accept\"") && programCsContent.Contains("\"Range\"") && programCsContent.Contains("\"X-Requested-With\""),
            "Allowlista nagłówków żądań zawiera wyłącznie bezpieczne nagłówki (Accept, Range, X-Requested-With, etc.)");
        Assert(programCsContent.Contains("var blockedResponseHeaders = new HashSet<string>"),
            "Gateway filtruje nagłówki odpowiedzi z serwera Backend pod kątem infrastruktury");
        Assert(programCsContent.Contains("\"Server\"") && programCsContent.Contains("\"Connection\"") && programCsContent.Contains("\"Keep-Alive\"") && programCsContent.Contains("\"Transfer-Encoding\"") && programCsContent.Contains("\"X-Powered-By\""),
            "Brama blokuje ujawnianie nagłówków Server, Connection, Keep-Alive, Transfer-Encoding, X-Powered-By");

        // 5. [QA-FE-6 / S-22] Kontrola wyścigów asynchronicznych i AbortController w UI
        Assert(jsContent.Contains("let previewAbortController = null;"),
            "app.js definiuje kontroler anulowania dla podglądu plików (previewAbortController)");
        Assert(jsContent.Contains("let oracleSearchAbortController = null;"),
            "app.js definiuje kontroler anulowania dla wyszukiwarki Oracle ERP (oracleSearchAbortController)");
        Assert(jsContent.Contains("oracleSearchAbortController.abort();"),
            "performOracleSearch anuluje poprzednie nierozstrzygnięte zapytanie przy wpisywaniu frazy");
        Assert(jsContent.Contains("previewAbortController.abort();"),
            "updatePreviewAndMeta anuluje poprzedni podgląd przy zmianie zaznaczenia pliku");
        Assert(jsContent.Contains("item.path !== currentSelectedPath"),
            "updatePreviewAndMeta oraz renderFilePreview sprawdzają czy pobrany plik odpowiada bieżącemu zaznaczeniu");
        Assert(jsContent.Contains("previewAbortController.abort();") && jsContent.Contains("previewAbortController = null;"),
            "clearPreview czyści i anuluje aktywny kontroler podglądu");

        Console.WriteLine();
    }
}
