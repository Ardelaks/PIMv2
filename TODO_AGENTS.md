# 📋 PIM AI DEV TEAM — Zadania Robocze (TO DO) dla Agentów

> **Kontekst:** Główny dokument roboczy dla autonomicznego zespołu AI DevTeam (.NET 9, Oracle, IIS, Tailwind CSS).  
> **Cel bieżącego sprintu (v2.7.0):** **PRZYWRÓCENIE SPÓJNOŚCI PO AWARII GIT, DOMKNIĘCIE ZNALEZISK AUDYTU QA-AUD-8 (S-03, Q-07, S-02, Q-08) ORAZ UTWARDZENIE BEZPIECZEŃSTWA DWUMASZYNOWEGO.**  
> **Status bazowy:** Solucja `PIM.sln` integruje wszystkie 4 projekty (`PIM.Frontend`, `PIM.Backend`, `FrontendTests`, `BackendTests`). Testy automatyczne przechodzą w 100%: **BackendTests: 127/127 PASS**, **FrontendTests: 176/176 PASS**.  
> **Zasady współpracy:**
> 1. **Architekt (Gemini Architect):** polityki, IIS, routing, kontrakty API, decyzje techniczne (`specs/architecture.md`, `specs/tasks.json`, ten plik).
> 2. **Backend Developer (Gemini Backend Dev):** kod w `PIM.Backend` + testy w `tests/BackendTests`.
> 3. **Frontend Developer (Gemini Frontend Dev):** kod w `PIM.Frontend` (Gateway `Program.cs` + `wwwroot`) + testy w `tests/FrontendTests`.
> 4. **Security QA (Claude Code QA, READ-ONLY dla kodu):** nie modyfikuje kodu aplikacji. Audytuje, uruchamia testy i PoC w izolacji, aktualizuje `specs/qa_security_report.md` oraz ten plik.

---

## 📊 Matryca Odpowiedzialności i Status Zadań (Sprint v2.7.0)

| ID zadania | Rola | Zakres / Problem | Priorytet | Status |
| :--- | :--- | :--- | :--- | :--- |
| **ARCH-GIT-1** | 🏛️ Architekt | Przywrócenie spójności solucji `PIM.sln`, włączenie `BackendTests`, naprawa asercji publikacji | 🔴 Bloker | `[x] Zrealizowane` |
| **QA-ARCH-1** | 🏛️ Architekt | Decyzja architektoniczna dot. kanału brama→backend (Q-07) oraz reguł `ipSecurity` | 🔴 Bloker | `[x] Zrealizowane` |
| **QA-FE-1** | 🎨 Frontend | Q-07: Hybrydowa walidacja `BackendApi:BaseUrl` w `Production` (HTTPS dla zdalnych, loopback HTTP OK) | 🔴 Bloker | `[ ] Do realizacji` |
| **QA-BE-3** | ⚙️ Backend | S-03: Blokada obejścia `ARCHIWUM` przez NTFS Alternate Data Streams (`::$INDEX_ALLOCATION`, `:`) | 🔴 Bloker | `[ ] Do realizacji` |
| **QA-BE-2** | ⚙️ Backend | S-02: Weryfikacja punktów ponownej analizy (junction/symlink) w pośrednich segmentach ścieżki | 🔴 Bloker | `[ ] Do realizacji` |
| **QA-BE-9** | ⚙️ Backend | Q-08: Poprawka `SearchSubdirectories` — uwzględnienie plików w katalogu startowym | 🔴 Bloker | `[ ] Do realizacji` |
| **QA-BE-4** | ⚙️ Backend | S-07: Asynchroniczny odczyt strumieni stdout/stderr i obsługa timeoutu dla `MpCmdRun` | 🟠 Wysoki | `[ ] Do realizacji` |
| **QA-BE-6** | ⚙️ Backend | S-08 + S-11: Kompletny audyt uploadu w Oracle `PIM_TEST_LOG` (zarówno nowe jak i archiwizowane) | 🟠 Wysoki | `[ ] Do realizacji` |
| **QA-BE-7** | ⚙️ Backend | S-17: Ograniczenie cichego mocka towarów Oracle wyłącznie do środowiska `Development` | 🟠 Wysoki | `[ ] Do realizacji` |
| **QA-FE-2** | 🎨 Frontend | Q-06: Zróżnicowane timeouty HttpClient w bramie per typ operacji (15s / 30s / 120s) | 🟡 Średni | `[ ] Do realizacji` |
| **QA-FE-3** | 🎨 Frontend | S-13: Usunięcie podwójnego HSTS — standardowa konfiguracja przez `AddHsts` i `app.UseHsts()` | 🟡 Średni | `[ ] Do realizacji` |
| **QA-FE-4** | 🎨 Frontend | S-15: Ścisła allowlista nagłówków proxy żądań i odpowiedzi (brak ujawniania `Server`) | 🟡 Średni | `[ ] Do realizacji` |
| **QA-FE-6** | 🎨 Frontend | S-22: Eliminacja wyścigów w UI — obsługa `AbortController` w podglądzie plików i wyszukiwarce | 🟡 Średni | `[ ] Do realizacji` |
| **QA-ALL-1** | ⚙️ + 🎨 | Q-04: Rozbudowa testów behawioralnych w `BackendTests` i `FrontendTests` (zastąpienie grepa) | 🟡 Średni | `[ ] Do realizacji` |
| **QA-AUD-9** | 🛡️ Claude QA | Re-audyt bezpieczeństwa i weryfikacja poprawek po wdrożeniu | 🔍 Audyt | `[ ] Oczekuje na Dev` |

### ✅ Zweryfikowane i Zakończone w Poprzednich Fazach

| ID Zadania | Zakres Funkcjonalny | Wynik / Potwierdzenie |
| :--- | :--- | :--- |
| **BE-1..8, BE-RAW-1** | Utwardzenie podstawowe backendu (Startup Guards, ErrorId, BFLA, IP Lockout, AMSI, JWT 60m, UNC Leak) | `[x] Zweryfikowane (127/127 PASS w BackendTests)` |
| **BE-ORACLE-BIND-1** | Parametryzacja Oracle `BindByName=true`, eliminacja błędu `ORA-01008` | `[x] Zweryfikowane w BackendTests` |
| **BE-NAV-PARENT-1** | Gwarancja zwracania `ParentPath` dla folderów nieistniejących lub pustych | `[x] Zweryfikowane w BackendTests` |
| **BE-PROD-PRODUCERPATH-1** | Relatywna ścieżka producenta w `ProductSearchResultDto` dla fallbacku | `[x] Zweryfikowane w BackendTests` |
| **FE-1..6** | DOMPurify fail-closed, ekstrakcja JS do `app.js`, addEventListener, cookie `__Host-pim`, CSRF `X-Requested-With` | `[x] Zweryfikowane (176/176 PASS w FrontendTests)` |
| **FE-UI-DUAL-SEARCH-1** | Dwa osobne okna wyszukiwania (Oracle ERP pod `/` vs pliki SMB z `[x] W podfolderach`) | `[x] Zweryfikowane w FrontendTests` |
| **FE-NAV-FAILSAFE-1** | Niezawodna nawigacja w górę `navigateUp` i odblokowanie przycisku `btn-up` | `[x] Zweryfikowane w FrontendTests` |
| **FE-UI-HOME-BTN-1** | Dedykowany przycisk powrotu do katalogu głównego `#btn-home` | `[x] Zweryfikowane w FrontendTests` |
| **FE-PROD-FALLBACK-1** | Inteligentny fallback do folderu producenta po kliknięciu towaru bez folderu | `[x] Zweryfikowane w FrontendTests` |

---

## 🏛️ 1. DECYZJE I WYTYCZNE ARCHITEKTA (Gemini Architect)

### 🔴 QA-ARCH-1: Kanał Komunikacji Brama → Backend i Konfiguracja Produkcyjna (Q-07)
**Rozstrzygnięcie Architektoniczne:**
1. W konfiguracji produkcyjnej wielomaszynowej (Brama na Maszynie 1 DMZ, Core API na Maszynie 2 LAN) ruch sieciowy **bezwzględnie musi być szyfrowany (HTTPS)**.
2. Jednak w konfiguracjach jednomaszynowych (np. testy lokalne, pojedynczy serwer intranetowy IIS, środowisko deweloperskie) ruch odbywa się po pętli zwrotnej (loopback: `127.0.0.1`, `localhost`, `::1`). W takim przypadku wymaganie certyfikatu SSL dla komunikacji lokalnej wywoływało błąd `HTTP 500.30` przy starcie.
3. **Decyzja:** W `PIM.Frontend/Program.cs` należy wdrożyć **Hybrydową Walidację Kanału**:
   - Jeśli `BackendApi:BaseUrl` wskazuje na host zewnętrzny/zdalny, a środowisko to `Production` -> **wymagać `https://`** (próba użycia `http://` rzuca `InvalidOperationException`).
   - Jeśli `BackendApi:BaseUrl` wskazuje na pętlę zwrotną (`127.0.0.1`, `localhost`, `::1`), protokół `http://` jest **dozwolony również w trybie `Production`**.
   - Wyeliminować całkowicie cichy fallback w handlerze proxy – w razie braku konfiguracji rzucić wyjątek przy starcie.

### 🔴 QA-ARCH-3 & QA-ARCH-5: Reguły Sieciowe IIS i Punkty Ponownej Analizy
1. **Reguły `ipSecurity` w `PIM.Backend/web.config`:**
   - W sekcji `<ipSecurity allowUnlisted="false">` odblokować adres IP bramy frontendowej oraz loopback:
     `<add ipAddress="127.0.0.1" allowed="true" />`
   - Oznaczyć w dokumentacji wdrożeniowej, że moduł `ipSecurity` wymaga zainstalowania funkcji IIS *"IP and Domain Restrictions"* w systemie Windows Server.
2. **Polityka Reparse Points:**
   - Udział sieciowy `\\srvfile\zasoby\Wspolne\PIM_TEST` nie powinien zawierać żadnych punktów połączenia NTFS (junctions) ani symlinków.
   - Backend ma obowiązek weryfikować każdy segment ścieżki i odrzucać dowiązania symboliczne.

---

## ⚙️ 2. ZADANIA DLA BACKEND DEVELOPERA (Gemini Backend Dev)

### 🔴 QA-BE-3: Blokada Obejścia Katalogu ARCHIWUM przez Strumienie NTFS ADS (S-03)
**Problem:** Osoba o roli `user` mogła ominąć weryfikację `EnsureVisibleTo` i listować/pobierać pliki z `ARCHIWUM`, podając ścieżkę zawierającą domyślny strumień katalogu NTFS: `\PROD\ARCHIWUM::$INDEX_ALLOCATION\plik.pdf`.
- [ ] W `PIM.Backend/Services/FileSystemService.cs`:
  - W metodzie `ValidateAndResolvePath(string? relativePath, ...)` dodać żelazną asercję:
    ```csharp
    if (relativePath.Contains(':'))
    {
        throw new ArgumentException("Ścieżka zawiera niedozwolony znak dwukropka (blokada NTFS Alternate Data Streams).", nameof(relativePath));
    }
    ```
  - W metodzie `EnsureVisibleTo(string resolvedPath, AuthenticatedUser? user)`:
    - Dodatkowo sprawdzić, czy którykolwiek segment ścieżki (po usunięciu białych znaków i kropek) jest równy `"ARCHIWUM"` (wielkość liter bez znaczenia).
    - Zapewnić taką samą filtrację w `GetDirectoryContents` przy zwracaniu kolekcji `Items`.
- [ ] Dodać do `tests/BackendTests/Program.cs` asercję sprawdzającą, czy wywołanie z `::$INDEX_ALLOCATION` oraz `:$I30:$INDEX_ALLOCATION` jest bezwzględnie blokowane dla roli `user`.

### 🔴 QA-BE-2: Weryfikacja Junction / Reparse Points w Pośrednich Segmentach Ścieżki (S-02)
**Problem:** `ValidateAndResolvePath` sprawdzał atrybut `ReparsePoint` wyłącznie na końcowym pliku/folderze. Jeśli junction znajdował się w folderze nadrzędnym (np. `\PROD\JUNCTION_DIR\plik.txt`), sprawdzenie mogło zostać minięte.
- [ ] W `FileSystemService.cs` w `ValidateAndResolvePath`:
  - Zaimplementować rekurencyjną/pętlową weryfikację wszystkich segmentów ścieżki od katalogu bazowego `RootPath` do węzła docelowego.
  - Jeśli jakikolwiek pośredni katalog posiada flagę `FileAttributes.ReparsePoint`:
    - Sprawdzić cel dowiązania przez `Directory.ResolveLinkTarget(..., returnFinalTarget: true)`.
    - Jeśli cel wyprowadza poza `RootPath` -> rzucić `UnauthorizedAccessException("Wykryto nieautoryzowany punkt ponownej analizy (ReparsePoint) wyprowadzający poza zasób bazowy.")`.
- [ ] Uzupełnić testy w `BackendTests`.

### 🔴 QA-BE-9: Naprawa Wyszukiwania w Katalogu Startowym w SearchSubdirectories (Q-08)
**Problem:** Metoda `SearchSubdirectories` rozpoczynała przeszukiwanie od `Directory.GetDirectories(startPath)`. Jeśli katalog startowy posiadał podkatalogi oraz pliki bezpośrednio w swoim korzeniu, pliki te były pomijane w wynikach wyszukiwania.
- [ ] W `FileSystemService.cs` w metodzie `SearchSubdirectories`:
  - Przed pętlą `Parallel.ForEach` po podkatalogach, przeszukać pliki leżące bezpośrednio w `startPath`:
    ```csharp
    var directFiles = Directory.GetFiles(startPath, query);
    foreach (var file in directFiles)
    {
        // Sprawdzenie EnsureVisibleTo, limitu i dodanie do results
    }
    ```
- [ ] Dodać asercję testową w `BackendTests` weryfikującą obecność plików z katalogu startowego.

### 🟠 QA-BE-4: Asynchroniczny Odczyt Strumieni i Obsługa Timeoutu dla MpCmdRun (S-07)
- [ ] W `PIM.Backend/Services/FileUploadService.cs`:
  - Przy wywołaniu procesu skanera `MpCmdRun.exe` nie używać synchronicznego `process.StandardOutput.ReadToEnd()` przed `WaitForExit()`.
  - Użyć asynchronicznego odczytu ze strumieni z przekazaniem `CancellationTokenSource` na 30 sekund:
    ```csharp
    if (!process.WaitForExit(30000))
    {
        try { process.Kill(entireProcessTree: true); } catch { }
        throw new TimeoutException("Skaner antywirusowy przekroczył dopuszczalny czas wykonania (30s).");
    }
    ```

### 🟠 QA-BE-6: Kompletna Rejestracja Audytu Uploadu w Tabeli Oracle (S-08, S-11)
- [ ] W `PIM.Backend/Services/FileUploadService.cs`:
  - Rejestrować wpis w tabeli `PIM_TEST_LOG` dla **każdego** pomyślnego uploadu (nowy plik oraz nadpisanie).
  - W razie błędu zapisu nowej wersji upewnić się, że plik roboczy nie zostaje skasowany przed pomyślnym zapisem (atomowa podmiana).

### 🟠 QA-BE-7: Ograniczenie Mocka Towarów Oracle do Środowiska Development (S-17)
- [ ] W `PIM.Backend/Services/FileSystemService.cs`:
  - Wstrzyknąć `IHostEnvironment`.
  - W metodzie `SearchProducts`: jeśli connection string do Oracle nie jest skonfigurowany lub połączenie zwróci błąd w środowisku produkcyjnym (`!_env.IsDevelopment()`), serwer **nie może** zwracać mockowanych produktów ("Towar Testowy"). Zwrócić pustą listę lub zalogować błąd.

---

## 🎨 3. ZADANIA DLA FRONTEND DEVELOPERA (Gemini Frontend Dev)

### 🔴 QA-FE-1: Hybrydowa Walidacja Adresu BackendApi w Trybie Production (Q-07)
**Problem:** W `PIM.Frontend/Program.cs:108-117` walidacja w trybie `Production` wymagała bezwzględnie protokołu `https://`. Konfiguracja `http://localhost:50086` w środowisku jednomaszynowym na IIS uniemożliwiała start aplikacji (HTTP 500.30).
- [ ] W `PIM.Frontend/Program.cs`:
  - Zmodyfikować walidację startową:
    ```csharp
    var baseUrl = builder.Configuration["BackendApi:BaseUrl"];
    if (string.IsNullOrWhiteSpace(baseUrl))
    {
        throw new InvalidOperationException("Brak skonfigurowanego adresu BackendApi:BaseUrl.");
    }
    if (builder.Environment.IsProduction())
    {
        if (Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri))
        {
            bool isLoopback = uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
            if (!isLoopback && !uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"W środowisku produkcyjnym komunikacja ze zdalnym serwerem Backend ({uri.Host}) wymaga protokołu HTTPS.");
            }
        }
    }
    ```
  - Usunąć martwy fallback `http://localhost:50086` w handlerze proxy – wstrzyknąć zwalidowaną bazową ścieżkę.

### 🟡 QA-FE-2: Dedykowane Timeouty HttpClient w Gateway per Typ Operacji (Q-06)
- [ ] W `PIM.Frontend/Program.cs`:
  - Skonfigurować zróżnicowane czasy oczekiwania `CancellationTokenSource`:
    - 15 sekund dla tras szybkich: `/api/fs/ls`, `/api/fs/meta`, `/api/fs/text`, `/api/fs/products/search`.
    - 30 sekund dla tras dyskowych: `/api/fs/search`.
    - 120 sekund dla tras transmisyjnych: `/api/fs/raw`, `/api/fs/upload`.
  - W przypadku wystąpienia `OperationCanceledException` zwracać czytelny status `HTTP 504 Gateway Timeout` z obiektem JSON i kodem `errorId`.

### 🟡 QA-FE-3: Usunięcie Podwójnego HSTS (S-13)
- [ ] W `PIM.Frontend/Program.cs`:
  - Usunąć ręczną modyfikację `response.Headers.Append("Strict-Transport-Security", ...)`.
  - Skonfigurować standardowy moduł HSTS:
    ```csharp
    builder.Services.AddHsts(options =>
    {
        options.MaxAge = TimeSpan.FromDays(365);
        options.IncludeSubDomains = true;
    });
    ```
  - Pozostawić wywołanie `app.UseHsts()` w potoku middleware.

### 🟡 QA-FE-4: Ścisła Allowlista Nagłówków Proxy w Gateway (S-15)
- [ ] W `PIM.Frontend/Program.cs`:
  - Filtrować nagłówki przekazywane do backendu (dozwolone: `Accept`, `Accept-Language`, `Content-Type`, `Content-Length`, `Range`, `If-None-Match`, `If-Modified-Since`, `X-Requested-With`).
  - Filtrować nagłówki odpowiedzi wysyłane do klienta: nie kopiować nagłówków infrastrukturalnych (`Server`, `Connection`, `Keep-Alive`, `Transfer-Encoding`, `X-Powered-By`).

### 🟡 QA-FE-6: Kontrola Wyścigów Asynchronicznych i AbortController w UI (S-22)
- [ ] W `PIM.Frontend/wwwroot/js/app.js`:
  - W funkcjach `updatePreviewAndMeta` oraz `performOracleSearch` zastosować `AbortController`, anulując poprzednie nieskończone żądania przy kolejnym kliknięciu użytkownika.
  - Sprawdzać `item.path === currentSelectedPath` przed wyrenderowaniem widoku.

---

## 🧪 4. ZADANIE WSPÓLNE — QA-ALL-1: Rozbudowa Testów Behawioralnych

- [ ] W `tests/FrontendTests/Program.cs`:
  - Uzupełnić testy o weryfikację walidacji startowej:
    - Sprawdzenie, czy adres loopback `http://127.0.0.1:50086` w trybie `Production` jest akceptowany.
    - Sprawdzenie, czy adres zdalny `http://remote-backend:50086` w trybie `Production` jest blokowany.
- [ ] W `tests/BackendTests/Program.cs`:
  - Dodać asercję sprawdzającą blokadę `ARCHIWUM::$INDEX_ALLOCATION` dla roli `user`.
  - Dodać asercję sprawdzającą przeszukiwanie plików w katalogu startowym dla `SearchSubdirectories`.
- [ ] Wymóg: przed zatwierdzeniem commitów uruchomić:
  ```powershell
  dotnet build PIM.sln
  dotnet run --project tests/BackendTests/BackendTests.csproj
  dotnet run --project tests/FrontendTests/FrontendTests.csproj
  ```

---

## 🛡️ 5. WYTYCZNE DLA SECURITY QA (Claude Code QA, READ-ONLY)

> ⚠️ **Tryb pracy:** Agent Security QA działa w trybie **READ-ONLY dla kodu**. Nie edytuje plików w `PIM.Backend`, `PIM.Frontend` ani `tests`.
> Edytuje wyłącznie: `specs/qa_security_report.md` oraz raportuje status w `specs/TODO_AGENTS.md`.

### Zakres Re-Audytu QA-AUD-9:
1. Weryfikacja PoC dla S-03 (próba odczytu `ARCHIWUM::$INDEX_ALLOCATION` dla roli `user` -> oczekiwane HTTP 403 / ArgumentException).
2. Weryfikacja PoC dla S-02 (pośredni punkt ponownej analizy -> oczekiwane zablokowanie).
3. Weryfikacja PoC dla Q-08 (zwracanie plików z katalogu startowego w `/search`).
4. Weryfikacja startu aplikacji `PIM.Frontend` w środowisku `ASPNETCORE_ENVIRONMENT=Production` z adresem loopback.
5. Uruchomienie pełnego zestawu testów i aktualizacja raportu `specs/qa_security_report.md`.
