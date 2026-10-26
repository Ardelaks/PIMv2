# 📋 PIM AI DEV TEAM — Zadania Robocze (TO DO) dla Agentów

> **Kontekst:** Główny dokument roboczy dla autonomicznego zespołu AI DevTeam (.NET 9, Oracle, IIS, Tailwind).  
> **Zasady Współpracy:**  
> 1. **Architekt (Gemini Architect):** Definiuje architekturę, kontrakty API i specyfikację (`specs/architecture.md`, `specs/tasks.json`).  
> 2. **Backend Developer (Gemini Backend Dev):** Implementuje kod w `PIM.Backend` (zadania `BE-1` do `BE-8`).  
> 3. **Frontend Developer (Gemini Frontend Dev):** Implementuje kod w `PIM.Frontend` (zadania `FE-1` do `FE-8`).  
> 4. **Security QA (Claude Code QA - READ-ONLY):** Działa w **ścisłym trybie tylko do odczytu** (nie modyfikuje plików projektu). Przeprowadza weryfikację OWASP i sporządza raport w `specs/qa_security_report.md`.

---

## 📊 Matryca Odpowiedzialności i Status Zadań

| ID Zadania | Rola Wykonawcza | Moduł / Obszar | Priorytet | Status |
| :--- | :--- | :--- | :--- | :--- |
| **ARCH-1** | 🏛️ Gemini Architect | Architektura 2-Maszynowa IIS (DMZ / LAN) | 🟠 Wysoki | `[x] Zrealizowane` |
| **ARCH-2** | 🏛️ Gemini Architect | Nowy model autentykacji (HTTP-Only Cookie + CSRF) | 🟠 Wysoki | `[x] Zrealizowane` |
| **ARCH-3** | 🏛️ Gemini Architect | Szyfrowanie magistrali Frontend ➔ Backend (HTTPS) | 🟠 Wysoki | `[x] Zrealizowane` |
| **BE-1**   | ⚙️ Gemini Backend Dev | Startup Guards i blokada sekretów `DEV-ONLY` | 🟠 Wysoki | `[x] Zrealizowane` |
| **BE-2**   | ⚙️ Gemini Backend Dev | Globalna obsługa wyjątków (`errorId`) bez stack trace | 🟠 Wysoki | `[x] Zrealizowane` |
| **BE-3**   | ⚙️ Gemini Backend Dev | Serwerowa blokada BFLA (katalog `ARCHIWUM` dla `user`) | 🟠 Wysoki | `[x] Zrealizowane` |
| **BE-4**   | ⚙️ Gemini Backend Dev | Poprawka Account Lockout DoS (`X-PIM-Client-IP`) | 🟠 Wysoki | `[x] Zrealizowane` |
| **BE-5**   | ⚙️ Gemini Backend Dev | Kwarantanna i skan antywirusowy uploadu (Defender/AMSI)| 🟠 Wysoki | `[x] Zrealizowane` |
| **BE-6**   | ⚙️ Gemini Backend Dev | Utwardzenie tokenów JWT (HS256, typ, iss, aud, exp 60m)| 🟡 Średni | `[x] Zrealizowane` |
| **BE-7**   | ⚙️ Gemini Backend Dev | Eliminacja wycieków pełnych ścieżek fizycznych UNC | 🟡 Średni | `[x] Zrealizowane` |
| **BE-8**   | ⚙️ Gemini Backend Dev | Plik utwardzający `PIM.Backend/web.config` pod IIS | 🟠 Wysoki | `[x] Zrealizowane` |
| **FE-1**   | 🎨 Gemini Frontend Dev | Sanityzacja HTML fail-closed (`sanitizeOrFail` DOMPurify)| 🟠 Wysoki | `[ ] Do wdrożenia` |
| **FE-2**   | 🎨 Gemini Frontend Dev | Ekstrakcja inline JS z `index.html` do `wwwroot/js/app.js`| 🟠 Wysoki | `[ ] Do wdrożenia` |
| **FE-3**   | 🎨 Gemini Frontend Dev | Zastąpienie `onsubmit` zdarzeniami `addEventListener` | 🟡 Średni | `[ ] Do wdrożenia` |
| **FE-4**   | 🎨 Gemini Frontend Dev | Usunięcie tokenu JWT z `sessionStorage` (tylko profil) | 🟠 Wysoki | `[ ] Do wdrożenia` |
| **FE-5**   | 🎨 Gemini Frontend Dev | Ochrona CSRF: nagłówek `X-Requested-With: pim` w POST | 🟠 Wysoki | `[ ] Do wdrożenia` |
| **FE-6**   | 🎨 Gemini Frontend Dev | Obsługa ciasteczka `__Host-pim` i translacja w Gateway | 🟠 Wysoki | `[ ] Do wdrożenia` |
| **FE-7**   | 🎨 Gemini Frontend Dev | Zaostrzenie nagłówka CSP (usunięcie `'unsafe-inline'`) | 🟠 Wysoki | `[ ] Do wdrożenia` |
| **FE-8**   | 🎨 Gemini Frontend Dev | Plik utwardzający `PIM.Frontend/web.config` pod IIS | 🟠 Wysoki | `[ ] Do wdrożenia` |
| **QA-AUD** | 🛡️ Claude Code QA (RO) | Całościowy audyt bezpieczeństwa OWASP i raport końcowy | 🔍 Audyt | `[ ] Oczekuje na implementację` |

---

## 🏛️ 1. ZREALIZOWANE ZADANIA ARCHITEKTONICZNE (Gemini Architect)

### ✅ Zadanie ARCH-1: Architektura 2-Maszynowa IIS (DMZ / LAN)
- Zdefiniowano pełną separację: Maszyna 1 (DMZ) `PIM.Frontend` na puli `PIM_Frontend_Pool` oraz Maszyna 2 (LAN) `PIM.Backend` na puli `PIM_Backend_Pool` (konto domenowe gMSA).
- Wyeliminowano dostęp do poświadczeń Oracle i udziału sieciowego z poziomu serwera DMZ.
- Szczegóły zawarto w pliku `specs/architecture.md §2`.

### ✅ Zadanie ARCH-2: Architektura sesji (HTTP-Only Cookie + CSRF)
- Opracowano model sesji oparty o ciasteczko `__Host-pim` z flagami `HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=3600`.
- Zdefiniowano translację w Gateway: przeglądarka wysyła ciasteczko, brama wstrzykuje nagłówek `Authorization: Bearer <token>` do żądania backendowego.
- Zdefiniowano wymóg nagłówka antyspoofingowego `X-Requested-With: pim` dla wszystkich mutujących zapytań HTTP POST.

### ✅ Zadanie ARCH-3: Szyfrowanie magistrali Frontend ➔ Backend
- Zdefiniowano wymóg szyfrowania HTTPS dla połączeń wewnętrznych pomiędzy Maszyną 1 a Maszyną 2.
- Wymuszono stałoczasową weryfikację nagłówka `X-API-Key` oraz reguły zapory Windows Firewall / IIS `ipSecurity`.

---

## ⚙️ 2. ZREALIZOWANE ZADANIA DLA BACKEND DEVELOPERA (Gemini Backend Dev)

### ✅ Zadanie BE-1: Startup Guards i blokada sekretów DEV-ONLY
- **Lokalizacja:** `PIM.Backend/PIM.Backend.csproj`, `PIM.Backend/Program.cs`.
- **Status:** Zrealizowane i zweryfikowane testami automatycznymi.
- **Wymagania:**
  - W `PIM.Backend.csproj` wykluczyć pliki deweloperskie z publikacji Release:
    ```xml
    <ItemGroup>
      <Content Update="appsettings.Development.json;appsettings.Example.json" CopyToPublishDirectory="Never" />
    </ItemGroup>
    <PropertyGroup Condition="'$(Configuration)' == 'Release'">
      <DebugType>none</DebugType>
    </PropertyGroup>
    ```
  - W `Program.cs` dodać asercję sprawdzającą, czy w środowisku produkcyjnym `Backend:JwtSecret` lub `Backend:ApiKey` nie zawierają ciągu `DEV-ONLY` ani wartości pustych. Jeśli tak – przerwać start aplikacji wyjątkiem krytycznym `InvalidOperationException`.

### ✅ Zadanie BE-2: Global Exception Handler (`errorId`) i eliminacja `ex.Message`
- **Lokalizacja:** `PIM.Backend/Program.cs`, `PIM.Backend/Services/FileUploadService.cs`, `PIM.Backend/Services/FileSystemService.cs`.
- **Status:** Zrealizowane i zweryfikowane testami automatycznymi.
- **Wymagania:**
  - Upewnić się, że `app.UseExceptionHandler()` jest zarejestrowany jako pierwszy middleware w potoku.
  - W `FileUploadService.cs` (w metodach `ProcessFileUpload` i `ArchiveFile`) zastąpić zwracanie `ex.Message` uniwersalnym komunikatem błędu z identyfikatorem GUID `errorId`:
    ```csharp
    var errorId = Guid.NewGuid().ToString("N")[..8];
    _logger.LogError(ex, "Błąd operacji na pliku. ErrorId={ErrorId}", errorId);
    return new UploadResult(false, $"Wystąpił błąd serwera podczas operacji na pliku. Kod: {errorId}");
    ```

### ✅ Zadanie BE-3: Serwerowa autoryzacja zasobów i ochrona BFLA (katalog ARCHIWUM)
- **Lokalizacja:** `PIM.Backend/Services/FileSystemService.cs`, `PIM.Backend/Program.cs`.
- **Status:** Zrealizowane i zweryfikowane testami automatycznymi (w tym partycjonowanie cache per rola).
- **Wymagania:**
  - W metodzie `FileSystemService.EnsureVisibleTo(string resolvedPath, AuthenticatedUser? user)`:
    - Dla roli `user` zabronić dostępu do jakiejkolwiek ścieżki zawierającej segment `ARCHIWUM` lub znak tyldy `~` (zabezpieczenie przed notacją DOS 8.3, np. `ARCHIW~1`).
    - Dla roli `user` zabronić dostępu do plików luźnych na poziomie głównym i poziomie producenta (głębokość <= 2).
  - Podpiąć weryfikację pod endpointy `/ls`, `/search`, `/meta`, `/text`, `/sha256`, `/raw`.
  - W przypadku naruszenia reguły zwracać kod **HTTP 403 Forbidden**.

### ✅ Zadanie BE-4: Ochrona przed Account Lockout DoS (`X-PIM-Client-IP`)
- **Lokalizacja:** `PIM.Backend/Program.cs`, `PIM.Backend/Services/AuthService.cs`.
- **Status:** Zrealizowane i zweryfikowane testami automatycznymi.
- **Wymagania:**
  - W endpointcie `/api/fs/login` odczytywać nagłówek `X-PIM-Client-IP` przekazany przez zaufaną bramę Gateway (która weryfikuje `X-API-Key`).
  - W `AuthService.Authenticate(login, password, clientIp)` klucz blokady tworzyć jako:
    ```csharp
    string lockKey = $"{clientIp}_{login.Trim().ToUpperInvariant()}";
    ```
  - Po pomyślnym logowaniu wywoływać `ResetFailedLogin(lockKey)`.

### ✅ Zadanie BE-5: Kwarantanna i skan antywirusowy uploadowanych plików
- **Lokalizacja:** `PIM.Backend/Services/FileUploadService.cs`, `PIM.Backend/Services/AmsiScanner.cs`.
- **Status:** Zrealizowane i zweryfikowane testami automatycznymi (AMSI + MpCmdRun).
- **Wymagania:**
  - W metodzie `ProcessFileUpload`:
    1. Utworzyć katalog kwarantanny `%TEMP%\PIM_Quarantine` jeśli nie istnieje.
    2. Zapisać plik tymczasowy pod unikalną nazwą GUID (np. `Path.Combine(quarantineDir, $"{Guid.NewGuid():N}.tmp")`).
    3. Wywołać skan Windows Defender przez proces:
       ```csharp
       var psi = new ProcessStartInfo
       {
           FileName = @"C:\Program Files\Windows Defender\MpCmdRun.exe",
           Arguments = $"-Scan -ScanType 3 -File \"{tempFilePath}\" -DisableRemediation",
           RedirectStandardOutput = true,
           RedirectStandardError = true,
           UseShellExecute = false,
           CreateNoWindow = true
       };
       ```
    4. Jeśli kod wyjścia procesu jest różny od 0: usunąć plik tymczasowy, zarejestrować ostrzeżenie w logach i zwrócić `new UploadResult(false, "Plik został odrzucony przez skaner antywirusowy serwera.")`.
    5. Jeśli kod wyjścia == 0: bezpiecznie przenieść plik z kwarantanny na udział docelowy za pomocą `FileStream` z `FileMode.CreateNew`.

### ✅ Zadanie BE-6: Utwardzenie tokenów JWT
- **Lokalizacja:** `PIM.Backend/Services/AuthService.cs`.
- **Status:** Zrealizowane i zweryfikowane testami automatycznymi.
- **Wymagania:**
  - Skrócić czas życia tokenu z 8 godzin do **60 minut**:
    ```csharp
    exp = now.AddMinutes(60).ToUnixTimeSeconds()
    ```
  - Dodać claims: `iss = "PIM.Backend"`, `aud = "PIM.Frontend"`.
  - W metodzie `ValidateToken`:
    - Wymusić nagłówek `alg == "HS256"` oraz `typ == "JWT"`.
    - Wymusić obecność claimu `exp` (odrzucać tokeny, które nie posiadają pola `exp`).
    - Weryfikować claims `iss` i `aud`.

### ✅ Zadanie BE-7: Eliminacja wycieków pełnych ścieżek fizycznych UNC
- **Lokalizacja:** `PIM.Backend/Program.cs`, `PIM.Backend/Services/FileUploadService.cs`, `PIM.Backend/Services/FileSystemService.cs`, `PIM.Backend/DTOs/FileSystemModels.cs`.
- **Status:** Zrealizowane i zweryfikowane testami automatycznymi.
- **Wymagania:**
  - W endpointcie `/api/fs/version` usunąć pole `rootPath`.
  - W obiekcie `FileItemDto` ustawiać pole `Path` jako ścieżkę względną (zgodną z `RelativePath`), eliminując wyciek fizycznego zasobu `\\srvfile\zasoby\...`.
  - W `UploadResult` zwracać ścieżkę względną zapisanego pliku.

### ✅ Zadanie BE-8: Plik utwardzający `PIM.Backend/web.config` pod IIS
- **Lokalizacja:** `PIM.Backend/web.config`.
- **Status:** Zrealizowane i zweryfikowane testami automatycznymi.
- **Wymagania:**
  - Utworzyć plik `web.config` z konfiguracją:
    - Moduł `aspNetCore` z `hostingModel="inprocess"`, `stdoutLogEnabled="false"`.
    - `requestFiltering`: `verbs allowUnlisted="false"` zezwalające tylko na `GET`, `HEAD`, `POST`.
    - Usunięcie nagłówków serwera: `removeServerHeader="true"` oraz `<remove name="X-Powered-By" />`.
    - Blokada segmentu `logs` oraz rozszerzeń `.pdb` i `.map`.
    - Restrykcja `ipSecurity allowUnlisted="false"` dopuszczająca wyłącznie adres IP serwera Frontend.

---

## 🎨 3. ZADANIA DLA FRONTEND DEVELOPERA (Gemini Frontend Dev)

### 📌 Zadanie FE-1: Sanityzacja HTML fail-closed przy użyciu DOMPurify
- **Lokalizacja:** `PIM.Frontend/wwwroot/index.html`, `PIM.Frontend/wwwroot/js/app.js`.
- **Wymagania:**
  - Zdefiniować i stosować funkcję pomocniczą w trybie Fail-Closed:
    ```javascript
    function sanitizeOrFail(html, opts = {}) {
        if (typeof DOMPurify === 'undefined' || !DOMPurify.isSupported) {
            throw new Error('Biblioteka sanityzacji HTML (DOMPurify) jest niedostępna.');
        }
        return DOMPurify.sanitize(html, opts);
    }
    ```
  - Usunąć wszelkie konstrukcje fallbackowe do niesanitized kodu `rawHtml`. W przypadku błędu podglądu wyświetlać bezpieczny komunikat o błędzie.

### 📌 Zadanie FE-2: Ekstrakcja inline JS z `index.html` do `wwwroot/js/app.js`
- **Lokalizacja:** `PIM.Frontend/wwwroot/index.html`, `PIM.Frontend/wwwroot/js/app.js`.
- **Wymagania:**
  - Utworzyć plik `PIM.Frontend/wwwroot/js/app.js`.
  - Przenieść do niego całą logikę ze znaczników `<script>` w `index.html` (ponad 1200 linii).
  - W `index.html` pozostawić jedynie czyste odwołanie: `<script src="js/app.js"></script>`.

### 📌 Zadanie FE-3: Zastąpienie zdarzeń inline `onsubmit`/`onclick` listenerami
- **Lokalizacja:** `PIM.Frontend/wwwroot/index.html`, `PIM.Frontend/wwwroot/js/app.js`.
- **Wymagania:**
  - Usunąć ze znaczników HTML wszystkie atrybuty zdarzeń: `onsubmit="..."`, `onclick="..."`.
  - W pliku `app.js` podpiąć zdarzenia za pomocą standardowego `addEventListener`:
    - Formularz logowania: `document.getElementById('login-form').addEventListener('submit', handleLoginSubmit);`
    - Formularz wyszukiwania: `document.getElementById('search-form').addEventListener('submit', handleSearchSubmit);`
    - Przyciski nawigacji i uploadu: `document.getElementById(...).addEventListener('click', ...);`

### 📌 Zadanie FE-4: Usunięcie tokenu JWT z `sessionStorage`
- **Lokalizacja:** `PIM.Frontend/wwwroot/js/app.js`.
- **Wymagania:**
  - W kodzie JavaScript całkowicie usunąć odwołania do `currentUser.token` oraz pole `token` z obiektu `currentUser`.
  - W `sessionStorage` pod kluczem `pim_user` przechowywać wyłącznie:
    ```javascript
    currentUser = {
        username: data.username,
        role: data.role,
        nopr: data.nopr
    };
    ```
  - W funkcji `authenticatedFetch` usunąć ręczne dodawanie nagłówka `Authorization: Bearer` (sesję obsługuje ciasteczko `__Host-pim` wysyłane automatycznie przez przeglądarkę).

### 📌 Zadanie FE-5: Implementacja ochrony CSRF (`X-Requested-With: pim`)
- **Lokalizacja:** `PIM.Frontend/wwwroot/js/app.js`, `PIM.Frontend/Program.cs`.
- **Wymagania:**
  - W pliku `app.js` w każdym wywołaniu `fetch` o metodzie `POST` (logowanie, wylogowanie, upload, archiwizacja) dołączyć nagłówek:
    `'X-Requested-With': 'pim'`
  - W `PIM.Frontend/Program.cs` w endpointcie bramki dodać weryfikację:
    ```csharp
    if (HttpMethods.IsPost(context.Request.Method))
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

### 📌 Zadanie FE-6: Obsługa ciasteczka `__Host-pim` i translacja w Gateway
- **Lokalizacja:** `PIM.Frontend/Program.cs`.
- **Wymagania:**
  - **Dla `/api/fs/login`:**
    - Po odebraniu sukcesu z Backendu, pobrać `token` z odpowiedzi JSON.
    - Ustawić ciasteczko odpowiedzi:
      ```csharp
      context.Response.Cookies.Append("__Host-pim", token, new CookieOptions
      {
          HttpOnly = true,
          Secure = true,
          SameSite = SameSiteMode.Strict,
          Path = "/",
          MaxAge = TimeSpan.FromHours(1)
      });
      ```
    - Usunąć właściwość `token` z JSON-a zwracanego do przeglądarki.
  - **Dla chronionych endpointów `/api/fs/*`:**
    - Odczytać ciasteczko: `var token = context.Request.Cookies["__Host-pim"];`
    - Jeśli brak ciasteczka i brak nagłówka Authorization – zwrócić HTTP 401 Unauthorized.
    - Przekazać do backendu nagłówek: `Authorization: Bearer <token>`.
  - **Dla `/api/fs/logout`:**
    - Przekazać token do backendu w celu unieważnienia `jti`.
    - Usunąć ciasteczko z przeglądarki:
      ```csharp
      context.Response.Cookies.Delete("__Host-pim", new CookieOptions
      {
          HttpOnly = true,
          Secure = true,
          SameSite = SameSiteMode.Strict,
          Path = "/"
      });
      ```

### 📌 Zadanie FE-7: Zaostrzenie nagłówka Content-Security-Policy (CSP)
- **Lokalizacja:** `PIM.Frontend/Program.cs`.
- **Wymagania:**
  - Po wydzieleniu `app.js` usunąć `'unsafe-inline'` z dyrektywy `script-src`:
    ```csharp
    context.Response.Headers.Append("Content-Security-Policy",
        "default-src 'self'; " +
        "script-src 'self'; " +
        "style-src 'self' 'unsafe-inline'; " +
        "font-src 'self' data:; " +
        "img-src 'self' blob: data:; " +
        "media-src 'self' blob:; " +
        "connect-src 'self'; " +
        "frame-ancestors 'self'; " +
        "object-src 'none'; " +
        "base-uri 'none'; " +
        "form-action 'self';");
    ```

### 📌 Zadanie FE-8: Plik utwardzający `PIM.Frontend/web.config` pod IIS
- **Lokalizacja:** `PIM.Frontend/web.config`.
- **Wymagania:**
  - Utworzyć plik `web.config` z konfiguracją:
    - Moduł `aspNetCore` z `hostingModel="inprocess"`.
    - `requestFiltering`: dozwolone tylko metody `GET`, `HEAD`, `POST`.
    - Ukrycie folderu `logs` oraz plików `.pdb`, `.map`.
    - Usunięcie nagłówków `Server` i `X-Powered-By`.

---

## 🛡️ 4. WYTYCZNE DLA AUDYTORA SECURITY & QA (Claude Code - READ-ONLY)

1. **Charakter Roli:**
   - Agent **Security QA** działa w **ścisłym trybie READ-ONLY** (`permission_mode: "plan"`).
   - Nie modyfikuje bezpośrednio kodu źródłowego ani plików konfiguracyjnych.
2. **Procedura Weryfikacji:**
   - Sprawdzenie poprawności kompilacji obu projektów (`dotnet build PIM.sln`).
   - Statyczna analiza kodu pod kątem podatności OWASP Top 10 (SQLi, XSS, Path Traversal, BFLA, CSRF).
   - Weryfikacja usunięcia tokenu z `sessionStorage` i poprawnego ustawiania ciasteczka `__Host-pim`.
   - Weryfikacja działania mechanizmu kwarantanny antywirusowej w `FileUploadService`.
   - Uruchomienie zestawu testów backendowych `dotnet run --project tests/BackendTests/BackendTests.csproj`.
   - Przygotowanie raportu końcowego w pliku `specs/qa_security_report.md`.
