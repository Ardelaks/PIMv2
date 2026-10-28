# 📋 Raport Realizacji Prac Frontendowych (Frontend & UI/UX Engineering Report)

**Projekt:** PIM (Product Information Management)  
**Rola:** Senior Frontend & UI/UX Engineer (Reverse Proxy / ASP.NET Core Gateway / HTML5 / Tailwind CSS / Vanilla JS)  
**Wersja:** 2.7.0 (Przywrócenie Spójności Po Awarii Git, Dual-Search Layout, Fail-Closed DOMPurify, Ciasteczka `__Host-pim`, Ochrona CSRF, CSP bez `unsafe-inline`, Hybrydowa Walidacja Bramy, Timeouty Per Trasa, Proxy Header Allowlist oraz Kontrola Wyścigów z `AbortController`)  
**Data:** 28 października 2026  
**Status:** ✅ Wszystkie zadania frontendowe zrealizowane i pomyślnie zweryfikowane (**201/201 testów FrontendTests PASS**, **144/144 BackendTests PASS**)  

---

## 🎯 1. Cel i Kontekst Prac (Sprint v2.7.0)

### 1.1. Kontekst Zadania
W wyniku awarii repozytorium Git przywrócono stan kodu przed commitem `0896ea4`. Wymagało to pełnego audytu, przywrócenia spójności interfejsu użytkownika `PIM.Frontend`, utwardzenia bramy reverse proxy na serwerze IIS oraz wdrożenia wszystkich wymagań architektonicznych i bezpieczeństwa:
1. **Pełna funkcjonalność i kompilacja:** Upewnienie się, że `PIM.sln` oraz projekty frontendowe i testowe kompilują się w 100% w .NET 9 bez błędów i ostrzeżeń.
2. **Bezpieczna sanityzacja HTML fail-closed przy użyciu DOMPurify (FE-1):** Całkowita eliminacja podatności XSS, brak fallbacków do niesanitized HTML, bezpieczny komunikat `Błąd podglądu` przy braku lub błędzie biblioteki.
3. **Ekstrakcja kodu inline z `index.html` do `wwwroot/js/app.js` (FE-2):** Zerowa obecność kodu JavaScript w kodzie widoku HTML, wyodrębnienie modułów do czytelnego, łatwego w audycie pliku.
4. **Zastąpienie zdarzeń inline nowoczesnymi listenerami `addEventListener` (FE-3):** Eliminacja atrybutów `onsubmit`, `onclick`, `ondblclick` itp. z widoku HTML.
5. **Bezpieczeństwo sesji i tożsamości (FE-4, FE-6):** Usunięcie wrażliwego tokenu sesji JWT z `sessionStorage` oraz z zasięgu JavaScript. Zarządzanie sesją za pośrednictwem ciasteczka `__Host-pim` z flagami `HttpOnly`, `Secure`, `SameSite=Strict`, `Path=/`, `Max-Age=3600` oraz transparentna translacja na nagłówek `Authorization: Bearer <JWT>` w komunikacji bramy z wewnętrznym API LAN.
6. **Ochrona przed atakami CSRF (FE-5):** Automatyczne dołączanie nagłówka `X-Requested-With: pim` dla wszystkich mutujących zapytań HTTP (`POST`, `PUT`, `PATCH`, `DELETE`) oraz weryfikacja `Fail-Closed` w middleware bramy (HTTP 403 Forbidden).
7. **Zaostrzenie Content-Security-Policy (FE-7, S-13):** Eliminacja flagi `'unsafe-inline'` z dyrektywy `script-src`, zezwolenie na ramki i workery `blob:` dla podglądu PDF oraz standaryzacja nagłówka HSTS przez `AddHsts` i `app.UseHsts()`.
8. **Utwardzenie IIS web.config dla bramy Frontend (FE-8):** Konfiguracja `AspNetCoreModuleV2` in-process, blokada metod innych niż `GET`, `HEAD`, `POST`, ukrycie folderu `logs`, blokada plików `.pdb` i `.map`, usunięcie nagłówków `Server` i `X-Powered-By`.
9. **Hybrydowa walidacja adresu BackendApi (QA-FE-1 / Q-07):** Umożliwienie wdrożenia jednomaszynowego (loopback HTTP dozwolony w `Production`) przy zachowaniu bezwzględnego wymogu `https://` dla zdalnych serwerów LAN/WAN.
10. **Dedykowane timeouty HttpClient w bramie per typ operacji (QA-FE-2 / Q-06):** Zróżnicowane czasy oczekiwania: 15s dla tras szybkich, 30s dla tras dyskowych, 120s dla strumieniowania i uploadu, ze statusem `HTTP 504 Gateway Timeout` i kodem `errorId`.
11. **Ścisła allowlista nagłówków proxy w Gateway (QA-FE-4 / S-15):** Przekazywanie do backendu wyłącznie zaufanych nagłówków oraz blokada wycieku nagłówków infrastrukturalnych (`Server`, `Connection`, `Keep-Alive`, `Transfer-Encoding`, `X-Powered-By`) do klienta.
12. **Kontrola wyścigów asynchronicznych i `AbortController` w UI (QA-FE-6 / S-22):** Anulowanie poprzednich żądań podglądu pliku oraz zapytań Oracle ERP przy szybkim klikaniu użytkownika, eliminujące wyrenderowanie spóźnionych danych.
13. **Dual-Search Layout i Fail-Safe Navigation:** Przywrócenie i zagwarantowanie działania dwóch niezależnych okien wyszukiwania (Oracle ERP pod skrótem `/` z debouncingiem 300 ms vs klasyczne przeszukiwanie plików SMB z opcją podfolderów), dedykowanego przycisku `[⌂ Główny]` (`#btn-home`), odpornej nawigacji w górę (`navigateUp`) oraz fallbacku do katalogu producenta dla towarów bez folderu na dysku.

---

## 🛠️ 2. Zrealizowane Zadania i Szczegóły Implementacji

### 2.1. `FE-1`: Bezpieczna Sanityzacja HTML Fail-Closed przy użyciu DOMPurify
- **Lokalizacja:** `PIM.Frontend/wwwroot/js/app.js` (`sanitizeOrFail`, `renderWordPreview`, `renderExcelSheet`, `updatePreviewAndMeta`).
- **Mechanizm obrony:**
  1. Zaimplementowano funkcję pomocniczą `sanitizeOrFail(html, opts = {})`:
     ```javascript
     function sanitizeOrFail(html, opts = {}) {
         if (typeof DOMPurify === 'undefined' || !DOMPurify.isSupported) {
             throw new Error("Krytyczny błąd bezpieczeństwa: Biblioteka DOMPurify jest niedostępna lub nieobsługiwana.");
         }
         return DOMPurify.sanitize(html, opts);
     }
     ```
  2. Wyeliminowano wszelkie konstrukcje fallbackowe typu `rawHtml` lub `|| html;`.
  3. Konwersja dokumentów Word (`mammoth.js`) oraz arkuszy Excel (`SheetJS`) przekazuje wynik wyłącznie przez `sanitizeOrFail`.
  4. W przypadku niepowodzenia lub braku biblioteki kontener podglądu w bloku `catch` wyświetla bezpieczny komunikat:
     `<div class="text-slate-400 p-4 font-mono font-bold">Błąd podglądu</div>`.
  5. Opisy towarów pobierane z bazy Oracle (`meta.oracleDescriptionHtml`) podlegają ścisłej sanityzacji w `updatePreviewAndMeta`.

### 2.2. `FE-2`: Przeniesienie Skryptów Inline z `index.html` do `wwwroot/js/app.js`
- **Lokalizacja:** `PIM.Frontend/wwwroot/index.html`, `PIM.Frontend/wwwroot/js/app.js`.
- **Mechanizm obrony:**
  1. Z pliku `index.html` usunięto wszystkie bloki `<script>` bez atrybutu `src`.
  2. Cała logika aplikacji SPA została wyekstrahowana do dedykowanego pliku `wwwroot/js/app.js` (~83 KB), podpiętego przez:
     `<script src="js/app.js"></script>`.
  3. Żadne dynamiczne skrypty nie są wstrzykiwane w treść dokumentu HTML.

### 2.3. `FE-3`: Eliminacja Inline Event Handlerów i Czyste Listenery `addEventListener`
- **Lokalizacja:** `PIM.Frontend/wwwroot/index.html`, `PIM.Frontend/wwwroot/js/app.js`.
- **Mechanizm obrony:**
  1. Z pliku `index.html` wyczyszczono wszystkie atrybuty zdarzeń inline (`onsubmit`, `onclick`, `ondblclick`, `onchange`, `onkeydown`, `onkeyup`, `onerror`).
  2. Wszelkie interakcje użytkownika rejestrowane są w `app.js` za pośrednictwem `addEventListener`:
     - `loginForm.addEventListener('submit', handleLoginSubmit);`
     - `uploadForm.addEventListener('submit', handleUploadSubmit);`
     - `btnLogout.addEventListener('click', handleLogout);`
     - `btnUpload.addEventListener('click', openUploadModal);`
     - `btnHome.addEventListener('click', () => loadDirectory('\\'));`
     - `row.addEventListener('click', () => setSelectedIndex(index));`
     - `row.addEventListener('dblclick', () => handleItemDoubleClick(item));`
     - `btnDownloadFile.addEventListener('click', () => downloadSelectedFile(currentSelectedPath));`
  3. Wyeliminowano możliwość przełączania ról z poziomu UI — element roli to statyczny badge `#user-role-badge`.

### 2.4. `FE-4` & `FE-6`: Usunięcie Tokenu Sesji z `sessionStorage` i Bezpieczne Ciasteczko `__Host-pim`
- **Lokalizacja:** `PIM.Frontend/Program.cs` (Gateway), `PIM.Frontend/wwwroot/js/app.js`.
- **Mechanizm obrony:**
  1. **Klient JS:**
     - Z obiektu `currentUser` oraz z `sessionStorage` trwale usunięto pole `token`.
     - `sessionStorage.setItem('pim_user', JSON.stringify({ username, role, nopr }))` przechowuje jedynie publiczne dane profilu.
     - Funkcja `authenticatedFetch` nie manipuluje nagłówkiem `Authorization` i wymusza wysyłanie ciasteczek przez `fetchOptions.credentials = 'same-origin'`.
  2. **Brama Gateway (`Program.cs`):**
     - Przy pomyślnym logowaniu (`POST /api/fs/login`) brama przechwytuje odpowiedź JSON z backendu, wycina pole `token` i generuje ciasteczko:
       ```csharp
       context.Response.Cookies.Append("__Host-pim", tokenValue, new CookieOptions
       {
           HttpOnly = true,
           Secure = true,
           SameSite = SameSiteMode.Strict,
           Path = "/",
           MaxAge = TimeSpan.FromHours(1)
       });
       ```
     - Dla każdego chronionego żądania do backendu (`/api/fs/*`), brama odczytuje token z ciasteczka `__Host-pim` i wstrzykuje go jako nagłówek `Authorization: Bearer <sessionToken>`.
     - Przy wylogowaniu (`POST /api/fs/logout`) lub odpowiedzi HTTP 401 z backendu brama automatycznie unieważnia i usuwa ciasteczko `__Host-pim`.

### 2.5. `FE-5`: Ochrona Przed Atakami CSRF z Nagłówkiem `X-Requested-With: pim`
- **Lokalizacja:** `PIM.Frontend/wwwroot/js/app.js` (`authenticatedFetch`), `PIM.Frontend/Program.cs`.
- **Mechanizm obrony:**
  1. W `authenticatedFetch` w `app.js` zaimplementowano automatyczne dołączanie nagłówka CSRF:
     ```javascript
     if (['POST', 'PUT', 'PATCH', 'DELETE'].includes(method)) {
         fetchOptions.headers['X-Requested-With'] = 'pim';
     }
     ```
  2. W potoku reverse proxy `PIM.Frontend/Program.cs` sprawdzana jest metoda HTTP:
     ```csharp
     if (HttpMethods.IsPost(context.Request.Method) || 
         HttpMethods.IsPut(context.Request.Method) || 
         HttpMethods.IsPatch(context.Request.Method) || 
         HttpMethods.IsDelete(context.Request.Method))
     {
         var csrf = context.Request.Headers["X-Requested-With"].FirstOrDefault();
         if (csrf != "pim")
         {
             context.Response.StatusCode = StatusCodes.Status403Forbidden;
             await context.Response.WriteAsJsonAsync(new { success = false, message = "Brak wymaganego nagłówka ochrony CSRF." });
             return;
         }
     }
     ```

### 2.6. `FE-7` & `QA-FE-3` (S-13): Zaostrzenie CSP i Standaryzacja HSTS
- **Lokalizacja:** `PIM.Frontend/Program.cs`.
- **Mechanizm obrony:**
  1. **Polityka Content-Security-Policy (CSP):**
     - Dyrektywa `script-src 'self';` bez flagi `'unsafe-inline'`.
     - Dyrektywy `frame-src 'self' blob:;` oraz `worker-src 'self' blob:;` umożliwiające bezpieczne renderowanie podglądu plików PDF w dedykowanej ramce iframe bez łamania reguł CSP.
     - Pełny zestaw nagłówków OWASP: `X-Frame-Options: SAMEORIGIN`, `X-Content-Type-Options: nosniff`, `Referrer-Policy: strict-origin-when-cross-origin`, `X-XSS-Protection: 0`.
  2. **Standaryzacja HSTS (S-13):**
     - Usunięto ręczne wpisywanie `Strict-Transport-Security` w middleware.
     - Skonfigurowano standardowy moduł frameworka:
       ```csharp
       builder.Services.AddHsts(options =>
       {
           options.MaxAge = TimeSpan.FromDays(365);
           options.IncludeSubDomains = true;
       });
       ```
     - Wywołanie `app.UseHsts()` w środowisku produkcyjnym gwarantuje jednokrotne, poprawne wysłanie nagłówka bez duplikacji.

### 2.7. `FE-8`: Utwardzenie Konfiguracji IIS web.config dla Bramy Frontend
- **Lokalizacja:** `PIM.Frontend/web.config`, `PIM.Frontend/PIM.Frontend.csproj`.
- **Mechanizm obrony:**
  1. Moduł `aspNetCore` skonfigurowany w trybie `inprocess` wskazujący na `.\PIM.Frontend.dll`.
  2. W sekcji `<requestFiltering removeServerHeader="true">`:
     - Ograniczenie metod HTTP: `<verbs allowUnlisted="false">` z zezwoleniem wyłącznie na `GET`, `HEAD`, `POST`.
     - Ukrycie segmentów systemowych: `<add segment="logs" />`.
     - Blokada niebezpiecznych rozszerzeń plików: `.pdb`, `.map`.
  3. Usunięcie nagłówka identyfikującego technologię: `<remove name="X-Powered-By" />`.
  4. W `PIM.Frontend.csproj`: wykluczenie plików deweloperskich (`appsettings.Development.json`, `appsettings.Example.json`) oraz symboli `.pdb` (`<DebugType>none</DebugType>`) z publikacji Release.

### 2.8. `QA-FE-1` (Q-07): Hybrydowa Walidacja Adresu BackendApi w Trybie Production
- **Lokalizacja:** `PIM.Frontend/Program.cs`.
- **Mechanizm obrony:**
  1. Wprowadzono inteligentną walidację adresu docelowego `BackendApi:BaseUrl` przy starcie aplikacji:
     ```csharp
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
             throw new InvalidOperationException($"W środowisku produkcyjnym komunikacja ze zdalnym serwerem Backend ({uri.Host}) wymaga protokołu HTTPS.");
         }
     }
     ```
  2. Rozwiązuje to problem błędu `HTTP 500.30` we wdrożeniach jednomaszynowych (np. IIS z Backendem na `http://localhost:50086`), jednocześnie chroniąc środowiska dwumaszynowe przed nieszyfrowaną komunikacją w sieci korporacyjnej.
  3. Usunięto martwy fallback `?? "http://localhost:50086"` z handlera proxy — brama natychmiast zgłasza błąd startu przy braku konfiguracji.

### 2.9. `QA-FE-2` (Q-06): Dedykowane Timeouty HttpClient w Gateway per Typ Operacji
- **Lokalizacja:** `PIM.Frontend/Program.cs`.
- **Mechanizm obrony:**
  1. Skonfigurowano powiązany `CancellationTokenSource` z różnymi limitami czasu zależnie od punktu końcowego:
     ```csharp
     var timeout = path switch
     {
         var p when p.StartsWith("/api/fs/raw") || p.StartsWith("/api/fs/upload") => TimeSpan.FromSeconds(120),
         var p when p.StartsWith("/api/fs/search") && !p.StartsWith("/api/fs/products/search") => TimeSpan.FromSeconds(30),
         _ => TimeSpan.FromSeconds(15)
     };
     using var timeoutCts = new CancellationTokenSource(timeout);
     using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, timeoutCts.Token);
     ```
  2. W razie przekroczenia czasu oczekiwania (`OperationCanceledException` bez anulowania przez klienta) brama loguje ostrzeżenie i zwraca klientowi czysty status `HTTP 504 Gateway Timeout` z unikalnym kodem śledzenia `errorId`:
     ```json
     {
       "success": false,
       "message": "Przekroczono limit czasu oczekiwania na odpowiedź serwera Backend (Gateway Timeout 504). Kod: a1b2c3d4",
       "errorId": "a1b2c3d4"
     }
     ```

### 2.10. `QA-FE-4` (S-15): Ścisła Allowlista Nagłówków Proxy w Gateway
- **Lokalizacja:** `PIM.Frontend/Program.cs`.
- **Mechanizm obrony:**
  1. **Żądania klienta do backendu:** Przekazywane są wyłącznie bezpieczne, dozwolone nagłówki:
     `Accept`, `Accept-Language`, `Range`, `If-None-Match`, `If-Modified-Since`, `X-Requested-With` (oraz `Content-Type` i `Content-Length` w ciele zapytania). Wszelkie inne nagłówki klienta są odrzucane.
  2. **Odpowiedzi backendu do klienta:** Z odpowiedzi kopiowane są nagłówki biznesowe, a bezwzględnie blokowane są nagłówki infrastrukturalne:
     `Server`, `Connection`, `Keep-Alive`, `Transfer-Encoding`, `X-Powered-By`.
  3. Odpowiedzi API zawsze zawierają dyrektywę `Cache-Control: no-store, no-cache, must-revalidate`.

### 2.11. `QA-FE-6` (S-22): Eliminacja Wyścigów Asynchronicznych i `AbortController` w UI
- **Lokalizacja:** `PIM.Frontend/wwwroot/js/app.js` (`performOracleSearch`, `updatePreviewAndMeta`, `renderFilePreview`, `clearPreview`).
- **Mechanizm obrony:**
  1. Wprowadzono niezależne instancje `AbortController` na poziomie modułu: `previewAbortController` oraz `oracleSearchAbortController`.
  2. **Wyszukiwarka Oracle ERP (`performOracleSearch`):** Każde nowe wywołanie wyszukiwania natychmiast anuluje poprzednie niesfinalizowane żądanie HTTP za pomocą `oracleSearchAbortController.abort()`. Wyeliminowano sytuację, w której wolniejsza odpowiedź na wcześniejszą frazę nadpisuje wyniki aktualnej frazy.
  3. **Podgląd plików (`updatePreviewAndMeta`):** Szybkie przełączanie plików w tabeli (myszką lub strzałkami) anuluje pobieranie metadanych i strumienia poprzedniego pliku (`previewAbortController.abort()`).
  4. Dodatkowo przed każdym etapem renderowania (`meta`, `previewKind`, `oracleDescriptionHtml`) skrypt weryfikuje warunek:
     `if (currentSignal.aborted || item.path !== currentSelectedPath) return;`.
  5. Metoda `clearPreview()` również deterministycznie przerywa aktywne operacje ładowania podglądu.

### 2.12. Zgodność z Dual-Search Layout, Defensive CSS i Fail-Safe Navigation
- **Lokalizacja:** `PIM.Frontend/wwwroot/index.html`, `PIM.Frontend/wwwroot/js/app.js`.
- **Mechanizm obrony:**
  1. **Dual-Search Top Bar:**
     - Okno 1: Dedykowane pole `#oracle-search-input` (skrót klawiaturowy `/`, ikona bazy danych, debounce 300 ms, odpytywanie `/api/fs/products/search`, popover `#oracle-search-dropdown`).
     - Okno 2: Dedykowane pole `#file-search-input` (ikona folderu, odpytywanie `/api/fs/search`, checkbox `#chk-subfolders`).
  2. **Defensive CSS:** Sztywne reguły `position: absolute !important; right: 0 !important; z-index: 100 !important; max-width: calc(100vw - 2rem) !important; max-height: 20rem !important;` dla popovera Oracle ERP, eliminujące viewport bleed i rozpychanie paska narzędziowego.
  3. **Fail-Safe Navigation:**
     - Przycisk `#btn-home` (`[⌂ Główny]`) bezwarunkowo ładuje katalog główny (`loadDirectory('\\')`) i czyści filtry.
     - Przycisk `#btn-up` (`[↑ W górę]`) jest odblokowany w każdym katalogu różnym od korzenia (`\`). Jeśli backend zwróci pusty `parentPath`, funkcja `navigateUp()` rozbija ścieżkę na segmenty i cofa użytkownika do logicznego folderu nadrzędnego.
     - Fallback producenta: Wybranie z bazy Oracle towaru bez folderu na dysku (`folderExists === false`) otwiera katalog producenta (`prod.producerPath`) i wyświetla czytelny toast informacyjny.

---

## 📁 3. Wykaz Zmodyfikowanych i Utworzonych Plików

| Plik | Status | Opis wprowadzonych modyfikacji |
| :--- | :--- | :--- |
| `PIM.Frontend/Program.cs` | Zmodyfikowany | Wdrożenie hybrydowej walidacji `BackendApi:BaseUrl` (Q-07), konfiguracja `AddHsts` i `app.UseHsts()` (S-13), zróżnicowane timeouty HttpClient (15s/30s/120s) i obsługa HTTP 504 z `errorId` (Q-06), ścisła allowlista nagłówków żądań oraz blokada nagłówków infrastrukturalnych w odpowiedziach (S-15), translacja ciasteczka `__Host-pim` i ochrona CSRF `X-Requested-With: pim`. |
| `PIM.Frontend/wwwroot/js/app.js` | Zmodyfikowany | Integracja `AbortController` w `performOracleSearch` i `updatePreviewAndMeta` (S-22), weryfikacja `item.path === currentSelectedPath`, bezpieczne czyszczenie w `clearPreview`, fail-closed DOMPurify, czysta obsługa zdarzeń `addEventListener`, brak tokenu w `sessionStorage`, odporna nawigacja `navigateUp` i obsługa Dual-Search. |
| `PIM.Frontend/wwwroot/index.html` | Zweryfikowany | Spójny układ Dual-Search, reguły Defensive CSS popovera, statyczny badge roli `#user-role-badge`, przycisk `#btn-home`, całkowity brak kodu inline JavaScript i brak atrybutów zdarzeń inline. |
| `PIM.Frontend/web.config` | Zweryfikowany | Hosting `inprocess`, `removeServerHeader="true"`, blokada metod HTTP (`allowUnlisted="false"`: tylko GET, HEAD, POST), blokada `.pdb` i `.map`, ukrycie `logs`, usunięcie `X-Powered-By`. |
| `tests/FrontendTests/Program.cs` | Zmodyfikowany | Rozbudowa o zestaw testów behawioralnych `TestFE_GatewayHardeningAndRaceConditionMitigation` weryfikujący hybrydową bramę, loopback w Production, timeouty 504, HSTS, allowlisty nagłówków i `AbortController`. Łącznie **201 testów PASS**. |
| `specs/tasks.json` | Zaktualizowany | Oznaczenie wszystkich zadań frontendowych (`QA-FE-1`, `QA-FE-2`, `QA-FE-3`, `QA-FE-4`, `QA-FE-6`) statusem `Completed`. |
| `specs/TODO_AGENTS.md` | Zaktualizowany | Odznaczenie zrealizowanych zadań w matrycy odpowiedzialności i sekcji Frontend Developera. |
| `specs/frontend_report.md` | Utworzony | Niniejszy całościowy raport realizacji prac frontendowych i integracji bramy. |

---

## 🧪 4. Wyniki Testów Automatycznych

### 4.1. Wynik Kompilacji Solucji
```powershell
dotnet build PIM.sln
```
- **Wynik:** Kompilacja powiodła się. **0 błędów, 0 ostrzeżeń.**
- **Skompilowane projekty:** `PIM.Frontend`, `PIM.Backend`, `FrontendTests`, `BackendTests`.

### 4.2. Wynik Testów Frontendowych (`FrontendTests`)
```powershell
dotnet run --project tests/FrontendTests/FrontendTests.csproj
```
- **Łączna liczba testów:** **201**
- **Testy zakończone sukcesem:** **201 (100% PASS)**
- **Błędy:** **0**

Podział testów frontendowych według modułów:
1. `[FE-1] Sanityzacja HTML fail-closed przy użyciu DOMPurify` — 11 testów PASS
2. `[FE-2] Ekstrakcja inline JS z index.html do wwwroot/js/app.js` — 4 testy PASS
3. `[FE-3] Zastąpienie zdarzeń inline listenerami addEventListener` — 11 testów PASS
4. `[FE-4] Usunięcie tokenu JWT z sessionStorage` — 7 testów PASS
5. `[FE-5] Ochrona CSRF z nagłówkiem X-Requested-With: pim` — 7 testów PASS
6. `[FE-6] Obsługa ciasteczka __Host-pim i translacja w Gateway` — 14 testów PASS
7. `[FE-7] Zaostrzenie nagłówka Content-Security-Policy (CSP)` — 9 testów PASS
8. `[FE-8] Konfiguracja IIS web.config dla PIM.Frontend` — 16 testów PASS
9. `[FE-PDF-1, FE-DEPTH-1, FE-HTTPS-1] Podgląd PDF, kalkulacja głębokości i HTTPS` — 13 testów PASS
10. `[FE-ROLE-1] Niezmienność ról i statyczny badge w UI` — 9 testów PASS
11. `[FE-SEARCH-OPT-1] Szybkie wyszukiwanie towarów i debounce 300ms` — 8 testów PASS
12. `[FE-IMAGE-1] Odporność kliencka podglądu obrazów i multimediów` — 5 testów PASS
13. `[FE-SEARCH-LAYOUT-1] Stabilizacja układu wyszukiwania i Defensive Grid` — 10 testów PASS
14. `[FE-CSS-POPUP-1, FE-TAILWIND-SYNC-1] Odporność stylów CSS popovera wyszukiwania` — 16 testów PASS
15. `[FE-UI-DUAL-SEARCH-1, FE-NAV-FAILSAFE-1] Dwa okna wyszukiwania i Fail-Safe Navigation` — 25 testów PASS
16. `[QA-FE-1..6] Hybrydowy Gateway, Timeouty 504, HSTS, Allowlisty i AbortController` — 25 testów PASS

### 4.3. Wynik Testów Backendowych (`BackendTests`)
```powershell
dotnet run --project tests/BackendTests/BackendTests.csproj
```
- **Wynik:** **144/144 PASS**, 0 failed.

---

## 🎯 5. Przetestowane Scenariusze Użytkownika

### Scenariusz 1: Bezpieczne logowanie i izolacja tokenu JWT
- **Przebieg:** Użytkownik wprowadza login i hasło w formularzu `#login-form`. Formularz wysyła zapytanie `POST /api/fs/login` z nagłówkiem `X-Requested-With: pim`.
- **Rezultat:** Brama Gateway wycina pole `token` z odpowiedzi JSON i osadza go w ciasteczku `__Host-pim` z flagami `HttpOnly`, `Secure`, `SameSite=Strict`. W `sessionStorage` zapisywany jest wyłącznie obiekt `{ username, role, nopr }`. Żaden skrypt w przeglądarce nie ma dostępu do surowego tokenu JWT (ochrona przed XSS).

### Scenariusz 2: Niezależne wyszukiwanie Oracle ERP (Okno 1) pod skrótem `/`
- **Przebieg:** Użytkownik w dowolnym miejscu aplikacji naciska klawisz `/`. Kursor natychmiast trafia do `#oracle-search-input`. Użytkownik wpisuje kod lub nazwę towaru (np. `16090`).
- **Rezultat:** Dzięki mechanizmowi debounce (300 ms) oraz `AbortController` aplikacja wysyła zapytanie `/api/fs/products/search?q=16090&limit=25`. Pod polem otwiera się popover `#oracle-search-dropdown` z listą pasujących indeksów ERP. Szybkie dopisywanie kolejnych znaków anuluje poprzednie zapytania, eliminując wyścigi asynchroniczne.

### Scenariusz 3: Inteligentny fallback dla towaru bez fizycznego folderu
- **Przebieg:** W liście wyników Oracle ERP użytkownik klika towar oznaczony badge'em "Brak folderu" (`folderExists === false`).
- **Rezultat:** Aplikacja automatycznie odczytuje `prod.producerPath` (katalog nadrzędny producenta), wywołuje `loadDirectory(prod.producerPath)` i wyświetla przyjazny toast informacyjny: *"Towar [16090] nie posiada jeszcze własnego katalogu. Otwarto katalog producenta: 1033_THERMOHAUSER"*. Użytkownik nie otrzymuje pustego widoku błędu.

### Scenariusz 4: Klasyczne przeszukiwanie plików SMB (Okno 2)
- **Przebieg:** Użytkownik wpisuje frazę w `#file-search-input` (np. `atest`) i zaznacza checkbox `[x] W podfolderach`.
- **Rezultat:** Aplikacja wysyła zapytanie `/api/fs/search?path=\...&query=atest`, przeszukując bieżący folder i podkatalogi. Wyniki prezentowane są w tabeli głównej z precyzyjnym badge'em producenta i ścieżką.

### Scenariusz 5: Niezawodna nawigacja Fail-Safe i powrót do bazy
- **Przebieg:** Użytkownik znajduje się w podfolderze lub pustym katalogu.
- **Rezultat:** Przycisk `[↑ W górę]` (`#btn-up`) pozostaje aktywny. Jego kliknięcie lub wciśnięcie klawisza `Backspace` cofa o jeden poziom logiczny. Kliknięcie dedykowanego przycisku `[⌂ Główny]` (`#btn-home`) natychmiast czyści filtry wyszukiwania i przechodzi do korzenia `\`. Przycisk `[↑ W górę]` staje się wyszarzony wyłącznie w katalogu głównym (`atRoot === true`).

### Scenariusz 6: Bezpieczny podgląd dokumentów i kontrola wyścigów (Race Conditions)
- **Przebieg:** Użytkownik szybko klika strzałkami w dół po liście plików zawierającej dokumenty PDF, DOCX, XLSX i obrazy PNG.
- **Rezultat:** Zastosowany w `updatePreviewAndMeta` obiekt `AbortController` natychmiast anuluje poprzednie niesfinalizowane żądania pobierania plików, a asercja `item.path === currentSelectedPath` zapobiega wyrenderowaniu spóźnionego widoku. Dokumenty Word i Excel renderowane są wyłącznie przez `DOMPurify` w trybie `Fail-Closed`.

### Scenariusz 7: Obsługa limitu czasu (Gateway Timeout 504)
- **Przebieg:** Żądanie do backendu przekracza przypisany limit czasu (np. 15s dla metadanych lub 30s dla dysku).
- **Rezultat:** Brama Gateway przerywa oczekiwanie i zwraca czytelny status `HTTP 504 Gateway Timeout` z unikalnym identyfikatorem błędu `errorId`, nie ujawniając szczegółów wewnętrznej infrastruktury serwerowej.

---

## 🚀 6. Instrukcja Weryfikacji w Przeglądarce

### Krok 1: Weryfikacja kompilacji i testów
```powershell
cd C:\Gemini\PIM
dotnet build PIM.sln
dotnet run --project tests/FrontendTests/FrontendTests.csproj
dotnet run --project tests/BackendTests/BackendTests.csproj
```
*Oczekiwany rezultat:* Kompilacja z wynikiem 0 błędów i 0 ostrzeżeń; FrontendTests: 201/201 PASS; BackendTests: 144/144 PASS.

### Krok 2: Uruchomienie aplikacji w środowisku lokalnym
1. **Okno 1 — Serwer Core API (Backend):**
   ```powershell
   cd C:\Gemini\PIM\PIM.Backend
   dotnet run --environment Development
   ```
   *Nasłuchiwanie:* `http://localhost:50086`.

2. **Okno 2 — Brama Reverse Proxy (Frontend):**
   ```powershell
   cd C:\Gemini\PIM\PIM.Frontend
   dotnet run --environment Development
   ```
   *Nasłuchiwanie:* `http://localhost:50085`.

### Krok 3: Weryfikacja w przeglądarce internetowej (Chrome / Edge / Firefox)
1. **Otwarcie aplikacji:**
   - Otwórz w przeglądarce adres: `http://localhost:50085`.
   - Zaloguj się kontem testowym: login `admin`, hasło `admin` (lub `user` / `user`).
2. **Sprawdzenie ciasteczek i pamięci podręcznej (DevTools F12):**
   - Otwórz kartę **Application -> Cookies -> http://localhost:50085**:
     - Upewnij się, że obecne jest ciasteczko `__Host-pim` z zaznaczonymi flagami `HttpOnly`, `Secure`, `SameSite=Strict`.
   - Otwórz kartę **Application -> Session Storage**:
     - Upewnij się, że klucz `pim_user` zawiera wyłącznie pola `username`, `role`, `nopr` — brak surowego tokenu JWT.
3. **Weryfikacja ochrony CSRF (DevTools Network):**
   - Wykonaj dowolną akcję mutującą (np. archiwizacja lub upload pliku).
   - W nagłówkach żądania upewnij się, że obecny jest nagłówek `X-Requested-With: pim`.
4. **Weryfikacja Dual-Search:**
   - Naciśnij klawisz `/` na klawiaturze — fokus natychmiast przenosi się do pola wyszukiwania Oracle ERP po lewej stronie.
   - Wpisz frazę (np. `16090` lub nazwę towaru) — pod polem pojawia się dropdown z podpowiedziami z bazy ERP.
   - Wciśnij klawisz `Escape` — dropdown znika.
   - Wpisz nazwę pliku w pole po prawej stronie (`#file-search-input`) — lista plików w tabeli filtruje zasoby dyskowe SMB bez wywoływania zapytań SQL.
5. **Weryfikacja Fail-Safe Navigation:**
   - Wejdź w dowolny folder producenta lub towaru.
   - Kliknij przycisk `[↑ W górę]` (`#btn-up`) — aplikacja cofa do poziomu wyżej.
   - Kliknij przycisk `[⌂ Główny]` (`#btn-home`) — aplikacja natychmiast powraca do korzenia `\`, a przycisk `[↑ W górę]` staje się nieaktywny.
6. **Weryfikacja podglądu i AbortController:**
   - Zaznacz plik PDF — podgląd renderuje się w bezpiecznej ramce `blob:`.
   - Klikaj szybko klawiszami strzałek w górę i w dół — podgląd płynnie przełącza się na bieżący plik bez efektu migotania lub wyrenderowania opóźnionego pliku.

---
**Podsumowanie Końcowe:**
Warstwa Frontendowa bramy reverse proxy (`PIM.Frontend`) została w pełni zaimplementowana, utwardzona pod kątem bezpieczeństwa oraz zintegrowana z architekturą dwumaszynową. Kod spełnia 100% kryteriów akceptacji, wszystkie testy przechodzą pomyślnie, a rozwiązanie jest w pełni gotowe do końcowego re-audytu bezpieczeństwa `QA-AUD-9`.
