# 🛡️ Raport Wdrożenia Zadań Backendowych — PIM.Backend

**Rola:** Doświadczony Programista Backendu (Senior Backend Engineer — C# / .NET 9 / ASP.NET Core / Oracle)  
**Projekt:** PIM (Product Information Management)  
**Wersja:** 2.0.0 (Weryfikacja Bezpieczeństwa i Produkcyjności)  
**Data realizacji:** Październik 2026  
**Status:** ✅ Wszystkie zadania backendowe (BE-1 do BE-8) zostały w pełni zaimplementowane i pomyślnie zweryfikowane testami automatycznymi (52/52 passed, 0 failed).

---

## 📁 1. Wykaz zmodyfikowanych i utworzonych plików

| Ścieżka pliku | Typ operacji | Odpowiedzialność / Cel modyfikacji |
| :--- | :--- | :--- |
| `PIM.Backend/PIM.Backend.csproj` | Modyfikacja | Wykluczenie plików `appsettings.Development.json` i `appsettings.Example.json` z publikacji Release, wdrożenie `<DebugType>none</DebugType>` oraz uwzględnienie pliku `web.config` |
| `PIM.Backend/web.config` | **Nowy plik** | Konfiguracja IIS dla `PIM.Backend`: tryb `inprocess`, blokada metod HTTP (`allowUnlisted="false"`: tylko `GET`, `HEAD`, `POST`), restrykcja `ipSecurity allowUnlisted="false"`, usunięcie nagłówków `Server` i `X-Powered-By`, ukrycie segmentu `logs` oraz rozszerzeń `.pdb` i `.map` |
| `PIM.Backend/Program.cs` | Modyfikacja | Rejestracja `UseExceptionHandler` jako 1. middleware z formatem `errorId`, asercje startowe (Startup Guards / Fail-Closed dla `DEV-ONLY`, długości kluczy i `FileSystem:RootPath`), usunięcie wycieku `rootPath` z `/version`, weryfikacja ról w endpointach `/upload` i `/archive`, obsługa nagłówka `X-PIM-Client-IP` |
| `PIM.Backend/Services/AmsiScanner.cs` | **Nowy plik** | Natywna integracja AMSI (Antimalware Scan Interface via `amsi.dll`) do skanowania in-memory buforów przesyłanych plików przed zapisem na dysk |
| `PIM.Backend/Services/FileUploadService.cs` | Modyfikacja | Pełny pipeline kwarantanny (`%TEMP%\PIM_Quarantine`), wielowarstwowe skanowanie antywirusowe (AMSI + Windows Defender `MpCmdRun.exe`), atomowy zapis `FileMode.CreateNew`, eliminacja wycieków `ex.Message`, maskowanie ścieżek fizycznych UNC na względne |
| `PIM.Backend/Services/FileSystemService.cs` | Modyfikacja | Enforce serwerowy reguł BFLA (`EnsureVisibleTo`: blokada `ARCHIWUM`, skrótów 8.3 ze znakiem tyldy `~`, plików luźnych poziomu 0 i 1), partycjonowanie kluczy pamięci podręcznej per rola (`admin` vs `user`), eliminacja wycieków pełnych ścieżek fizycznych UNC z `FileItemDto`, `DirectoryListResult` i `FileMetadataDto` |
| `PIM.Backend/Services/AuthService.cs` | Modyfikacja | Ochrona przed Account Lockout DoS (klucz partycjonowany: `${clientIp}_${login}` z nagłówka `X-PIM-Client-IP`), utwardzenie JWT (HS256, typ `JWT`, claims `iss="PIM.Backend"`, `aud="PIM.Frontend"`, obowiązkowy claim `exp`, skrócenie TTL do 60 min, unieważnianie `jti` w cache) |
| `specs/TODO_AGENTS.md` & `TODO_AGENTS.md` | Aktualizacja | Oznaczenie zadań `BE-1` do `BE-8` jako zrealizowanych |
| `PRODUCTION_READINESS_TODO.md` | Aktualizacja | Oznaczenie punktów M-1, M-2, M-5, M-6, M-9, L-1, L-2, L-3, L-6, L-8 jako zrealizowanych |
| `SECURITY_TODO.md` | Aktualizacja | Oznaczenie punktu F-18 (skanowanie antywirusowe) jako zrealizowanego |
| `tests/BackendTests/BackendTests.csproj` | **Nowy projekt** | Zestaw testów jednostkowych i integracyjnych weryfikujący zgodność z wymaganiami bezpieczeństwa |
| `tests/BackendTests/Program.cs` | **Nowy plik** | 52 testy automatyczne weryfikujące zadania BE-1 do BE-8 |

---

## 🛠️ 2. Szczegółowy opis zrealizowanych zadań backendowych

### 🔹 BE-1: Startup Guards i blokada sekretów DEV-ONLY
- **Pliki:** `PIM.Backend/PIM.Backend.csproj`, `PIM.Backend/Program.cs`
- **Implementacja:**
  - W `PIM.Backend.csproj` skonfigurowano:
    ```xml
    <ItemGroup>
      <Content Update="appsettings.Development.json;appsettings.Example.json" CopyToPublishDirectory="Never" />
      <None Update="web.config" CopyToPublishDirectory="PreserveNewest" />
    </ItemGroup>
    <PropertyGroup Condition="'$(Configuration)' == 'Release'">
      <DebugType>none</DebugType>
    </PropertyGroup>
    ```
  - W `Program.cs` dodano asercje weryfikujące:
    - `Backend:JwtSecret` nie jest puste i ma długość >= 32 znaki.
    - `Backend:ApiKey` nie jest puste i ma długość >= 16 znaków.
    - `FileSystem:RootPath` jest zdefiniowane.
    - W środowisku innym niż `Development` obecność ciągu `DEV-ONLY` w jakimkolwiek kluczu natychmiast przerywa start aplikacji krytycznym błędem `InvalidOperationException`.
- **Weryfikacja:** Test `TestBE1_StartupGuardsAndPublishExclusions` potwierdza brak plików deweloperskich i brak symboli `.pdb` w katalogu publikacji `bin/Release/publish`.

---

### 🔹 BE-2: Global Exception Handler (`errorId`) i eliminacja wycieków `ex.Message`
- **Pliki:** `PIM.Backend/Program.cs`, `PIM.Backend/Services/FileUploadService.cs`, `PIM.Backend/Services/FileSystemService.cs`
- **Implementacja:**
  - `app.UseExceptionHandler` został zarejestrowany jako **pierwszy middleware** w potoku ASP.NET Core:
    ```csharp
    app.UseExceptionHandler(exceptionHandlerApp =>
    {
        exceptionHandlerApp.Run(async context =>
        {
            var errorId = Guid.NewGuid().ToString("N")[..8];
            var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
            ...
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsJsonAsync(new
            {
                success = false,
                message = "Wystąpił wewnętrzny błąd serwera. Skontaktuj się z administratorem.",
                errorId = errorId
            });
        });
    });
    ```
  - We wszystkich serwisach (`FileUploadService`, `FileSystemService`, `AuthService`) oraz endpointach minimal API wyeliminowano bezpośrednie zwracanie komunikatów `ex.Message` do klienta.
  - Wyjątki są logowane strukturalnie z identyfikatorem `errorId`, a klient otrzymuje bezpieczny komunikat z kodem incydentu.
- **Weryfikacja:** Test `TestBE2_GlobalExceptionHandlerAndErrorId` potwierdza 8-znakowy format `errorId` oraz brak ujawniania typów wyjątków i stack trace'a.

---

### 🔹 BE-3: Serwerowa autoryzacja zasobów i ochrona BFLA (katalog ARCHIWUM)
- **Pliki:** `PIM.Backend/Services/FileSystemService.cs`, `PIM.Backend/Program.cs`
- **Implementacja:**
  - Wdrożono metodę `EnsureVisibleTo(string resolvedPath, AuthenticatedUser? user)`:
    - Użytkownik o roli `admin` ma pełny dostęp.
    - Użytkownik o roli `user` ma zablokowany dostęp do ścieżek zawierających segment `ARCHIWUM` (oraz notacji DOS 8.3 z symbolem `~`, np. `ARCHIW~1`).
    - Użytkownik o roli `user` ma zablokowany dostęp do plików luźnych na poziomie głównym (depth 0) i poziomie producenta (depth 1).
    - Naruszenie reguły skutkuje rzuceniem `UnauthorizedAccessException` i kodem **HTTP 403 Forbidden**.
  - **Usunięcie podatności zatruwania cache (Cache-Poisoning):**
    - W `GetDirectoryContents` i `SearchSubdirectories` klucz pamięci podręcznej został sparametryzowany rolą użytkownika:
      `$"v{_cacheVersion}_dir_{userRole}_{currentPath.ToLowerInvariant()}"`.
    - Zapobiega to sytuacji, w której administrator i standardowy użytkownik współdzieliliby ten sam widok pamięci podręcznej.
- **Weryfikacja:** Test `TestBE3_BFLA_ArchiveAndLooseFilesEnforcement` weryfikuje blokadę folderu `ARCHIWUM`, blokadę skrótów `~`, blokadę plików luźnych oraz poprawne filtrowanie per rola.

---

### 🔹 BE-4: Ochrona przed atakiem Account Lockout DoS (`X-PIM-Client-IP`)
- **Pliki:** `PIM.Backend/Program.cs`, `PIM.Backend/Services/AuthService.cs`
- **Implementacja:**
  - Endpoint `/api/fs/login` odczytuje nagłówek `X-PIM-Client-IP` przekazany przez zaufaną bramę Frontend Gateway (weryfikowaną w middleware `X-API-Key`).
  - Klucz licznika blokad w `AuthService` jest tworzony jako para:
    ```csharp
    string lockKey = $"{safeClientIp}_{login.Trim().ToUpperInvariant()}";
    ```
  - Po 5 nieudanych logowaniach z danego adresu IP zablokowane zostają próby **wyłącznie z tego konkretnego adresu IP**. Ten sam użytkownik może pomyślnie zalogować się z innego adresu IP w sieci korporacyjnej.
  - Udane logowanie czyści licznik (`ResetFailedLogin`).
- **Weryfikacja:** Test `TestBE4_AccountLockoutDosProtection` potwierdza, że 5 nieudanych prób z IP A nie blokuje prób tego samego użytkownika z IP B.

---

### 🔹 BE-5: Kwarantanna i skan antywirusowy uploadowanych plików (Defender / AMSI)
- **Pliki:** `PIM.Backend/Services/FileUploadService.cs`, `PIM.Backend/Services/AmsiScanner.cs`
- **Implementacja:**
  - **Wstępna weryfikacja in-memory AMSI:** Przed dotknięciem systemu plików strumień pliku jest weryfikowany przez natywny bufor AMSI (`AmsiScanBuffer`). Wykrycie zagrożenia (np. sygnatury EICAR) odrzuca plik natychmiast w pamięci RAM.
  - **Katalog kwarantanny:** Pliki są zapisywane w izolowanym folderze `%TEMP%\PIM_Quarantine\<GUID>.tmp`.
  - **Synchroniczny skan Windows Defender:** Wywołanie `MpCmdRun.exe -Scan -ScanType 3 -File "<tempFilePath>" -DisableRemediation`.
  - **Obsługa kodów i wyjątków systemowych:**
    - Kod wyjścia `0` — plik czysty.
    - Kod wyjścia `!= 0` lub przechwycenie błędu `0x800700E1` (`ERROR_VIRUS_INFECTED`) — fizyczne usunięcie pliku tymczasowego, zapis w logach i zwrot HTTP 400 Bad Request.
  - **Atomowy zapis:** Przeniesienie pliku z kwarantanny na udział docelowy za pomocą `FileStream` z `FileMode.CreateNew` (eliminacja kolizji współbieżnych).
  - **Gwarantowane czyszczenie:** Usunięcie pliku tymczasowego w bloku `finally`.
  - **Biała lista formatów:** Usunięto makra `.xlsm`; dopuszczalne są wyłącznie formaty biznesowe (`.pdf`, `.docx`, `.doc`, `.xlsx`, `.xls`, `.csv`, `.jpg`, `.jpeg`, `.png`, `.webp`, `.tif`, `.tiff`, `.txt`, `.json`).
- **Weryfikacja:** Test `TestBE5_QuarantineAndAntivirusScanning` potwierdza wykrywanie próbek testowych EICAR przez AMSI, odrzucenie pliku oraz pomyślny upload i atomowy zapis czystych plików PDF.

---

### 🔹 BE-6: Utwardzenie tokenów JWT
- **Pliki:** `PIM.Backend/Services/AuthService.cs`
- **Implementacja:**
  - **Skrócenie czasu życia:** Czas ważności tokenu zredukowano z 8 godzin do **dokładnie 60 minut** (`exp = now.AddMinutes(60).ToUnixTimeSeconds()`).
  - **Deklaracje tożsamości:** Dodano unikalny identyfikator `jti = Guid.NewGuid().ToString("N")`, wystawcę `iss = "PIM.Backend"` oraz odbiorcę `aud = "PIM.Frontend"`.
  - **Ścisła walidacja tokenu (`ValidateToken`):**
    - Wymuszenie nagłówka: `alg == "HS256"` oraz `typ == "JWT"`.
    - Wymuszenie stałoczasowej weryfikacji podpisu HMAC-SHA256 (`CryptographicOperations.FixedTimeEquals`).
    - Wymuszenie obecności i walidacji claimu `exp` (odrzucenie tokenów bez pola `exp`).
    - Weryfikacja zgodności `iss == "PIM.Backend"` oraz `aud == "PIM.Frontend"`.
    - Sprawdzanie czarnej listy unieważnionych tokenów po identyfikatorze `jti` w pamięci podręcznej `IMemoryCache`.
- **Weryfikacja:** Test `TestBE6_JwtHardeningAndClaims` potwierdza odrzucanie sfałszowanych podpisów, manipulacji payloadem, tokenów bez claimu `exp` oraz tokenów po unieważnieniu (`RevokeToken`).

---

### 🔹 BE-7: Eliminacja wycieków pełnych ścieżek fizycznych UNC
- **Pliki:** `PIM.Backend/Program.cs`, `PIM.Backend/Services/FileSystemService.cs`, `PIM.Backend/Services/FileUploadService.cs`
- **Implementacja:**
  - Z endpointu `GET /api/fs/version` usunięto pole `rootPath`.
  - W obiektach `FileItemDto` pole `Path` zostało zunifikowane ze ścieżką względną (`RelativePath`), eliminując ekspozycję prefiksu `\\srvfile\zasoby\Wspolne\PIM_TEST`.
  - W obiektach `DirectoryListResult` pola `CurrentPath` i `ParentPath` zwracają ścieżki względne.
  - W `UploadResult` oraz `FileMetadataDto` zwracane są ścieżki względne.
- **Weryfikacja:** Test `TestBE7_EliminationOfUncPathLeaks` potwierdza brak obecności prefiksów `\\srvfile` w zwracanych ścieżkach.

---

### 🔹 BE-8: Konfiguracja IIS web.config dla PIM.Backend
- **Pliki:** `PIM.Backend/web.config`
- **Implementacja:**
  - Utworzono plik `web.config` z parametrami:
    - Moduł `aspNetCore` w trybie `hostingModel="inprocess"`, `stdoutLogEnabled="false"`.
    - `requestFiltering removeServerHeader="true" allowDoubleEscaping="false"`.
    - `verbs allowUnlisted="false"` — dopuszczenie wyłącznie metod `GET`, `HEAD`, `POST`.
    - Ukrycie segmentu `logs` oraz zablokowanie plików `.pdb` i `.map`.
    - Usunięcie nagłówka `X-Powered-By`.
    - `httpErrors existingResponse="PassThrough"`.
    - `ipSecurity allowUnlisted="false"` zezwalający na ruch wyłącznie z pętli zwrotnej / adresu IP bramy Frontend.
- **Weryfikacja:** Test `TestBE8_IISWebConfigHardening` weryfikuje poprawność reguł w pliku `web.config`.

---

## 🧪 3. Wyniki testów automatycznych

Wykonano pełny przebieg zestawu testowego `BackendTests` (`dotnet run --project tests/BackendTests/BackendTests.csproj`):

```text
================================================================================
        PIM.Backend - ZESTAW TESTÓW BEZPIECZEŃSTWA I POPRAWNOŚCI (BE-1 do BE-8)
================================================================================

--- [BE-1] Startup Guards i wykluczenia publikacji ---
  [PASS] Publikacja Release nie zawiera appsettings.Development.json
  [PASS] Publikacja Release nie zawiera appsettings.Example.json
  [PASS] Publikacja Release nie zawiera plików *.pdb (DebugType none)
  [PASS] Publikacja Release zawiera utwardzony web.config
  [PASS] AuthService odrzuca JwtSecret krótszy niż 32 znaki z wyjątkiem InvalidOperationException

--- [BE-2] Global Exception Handler i eliminacja wycieków ex.Message ---
  [PASS] Format identyfikatora błędu errorId ma dokładnie 8 znaków hex
  [PASS] Archiwizacja nieistniejącego pliku zwraca Success=false
  [PASS] Komunikat błędu nie ujawnia typu wyjątku systemowego
  [PASS] Komunikat błędu nie ujawnia śladu stosu (StackTrace)

--- [BE-3] Serwerowa autoryzacja zasobów i ochrona BFLA ---
  [PASS] Użytkownik standardowy ('user') ma blokadę dostępu do katalogu ARCHIWUM (403)
  [PASS] Próba obejścia przez notację 8.3 ze znakiem tyldy ('~') jest blokowana
  [PASS] Użytkownik standardowy ma blokadę odczytu plików luźnych poziomu głównego
  [PASS] Użytkownik standardowy ma blokadę odczytu plików luźnych na poziomie producenta
  [PASS] Użytkownik standardowy ma dostęp do plików towarowych na głębokości >= 2
  [PASS] Administrator ('admin') ma pełny dostęp do ARCHIWUM i plików luźnych
  [PASS] GetDirectoryContents filtruje katalog ARCHIWUM dla użytkownika standardowego
  [PASS] GetDirectoryContents zwraca katalog ARCHIWUM dla Administratora

--- [BE-4] Ochrona przed Account Lockout DoS ---
  [PASS] 5 nieudanych prób rejestruje blokadę dla pary (IP A, user)
  [PASS] Adres IP B nie jest zablokowany (partycjonowanie blokady po IP)
  [PASS] Authenticate dla zablokowanego IP A zwraca natychmiast komunikat blokady
  [PASS] Próba logowania tego samego użytkownika z IP B NIE jest zablokowana (ochrona przed DoS)
  [PASS] ResetFailedLogin usuwa blokadę dla adresu IP A

--- [BE-5] Kwarantanna i skan antywirusowy (Defender / AMSI) ---
  [PASS] AMSI potwierdza czysty plik (brak wykrytych zagrożeń)
  [PASS] AMSI natychmiast wykrywa sygnaturę złośliwego kodu EICAR
  [PASS] Upload pliku z sygnaturą zagrożenia zostaje odrzucony
  [PASS] Komunikat zwrotny wskazuje na odrzucenie przez skaner antywirusowy
  [PASS] Upload czystego pliku PDF z poprawną sygnaturą Magic Bytes przechodzi pomyślnie
  [PASS] UploadResult zwraca ścieżkę względną zamiast pełnej ścieżki UNC
  [PASS] Plik został atomowo zapisany w katalogu docelowym

--- [BE-6] Utwardzenie tokenów JWT (HS256, typ, iss, aud, exp mandatory, 60m) ---
  [PASS] Token JWT składa się z 3 segmentów rozdzielonych kropkami
  [PASS] Nagłówek tokenu definiuje alg='HS256'
  [PASS] Nagłówek tokenu definiuje typ='JWT'
  [PASS] Payload zawiera claim iss='PIM.Backend'
  [PASS] Payload zawiera claim aud='PIM.Frontend'
  [PASS] Czas ważności tokenu exp wynosi dokładnie 60 minut (3600 sekund)
  [PASS] ValidateToken poprawnie weryfikuje ważny token i odtwarza tożsamość
  [PASS] Token z podrobionym podpisem jest odrzucany
  [PASS] Zmodyfikowany payload ze starą sygnaturą jest odrzucany
  [PASS] Token pozbawiony daty ważności (brak claimu exp) jest natychmiast odrzucany
  [PASS] Unieważniony token (po wylogowaniu) jest natychmiast odrzucany z czarnej listy

--- [BE-7] Eliminacja wycieków pełnych ścieżek fizycznych UNC ---
  [PASS] FormatRelativePath eliminuje fizyczny prefiks zasobu UNC
  [PASS] Ścieżka względna ma postać '\PRODUCENT_A\1001_TOWAR\karta.pdf'

--- [BE-8] Weryfikacja utwardzenia IIS web.config ---
  [PASS] Plik PIM.Backend/web.config istnieje
  [PASS] web.config konfiguruje hostingModel='inprocess'
  [PASS] web.config domyślnie wyłącza stdoutLogEnabled
  [PASS] web.config blokuje nieznane metody HTTP (allowUnlisted='false')
  [PASS] web.config zezwala wyłącznie na bezpieczne czasowniki GET, HEAD, POST
  [PASS] web.config usuwa nagłówek Server
  [PASS] web.config usuwa nagłówek X-Powered-By
  [PASS] web.config blokuje pliki symboli .pdb
  [PASS] web.config blokuje pliki map źródeł .map
  [PASS] web.config zawiera restrykcję ipSecurity allowUnlisted='false'

================================================================================
  WYNIK TESTÓW: WSZYSTKIE TESTY ZAKOŃCZONE SUKCESEM (52 passed, 0 failed)
================================================================================
```

---

## 🚀 4. Instrukcja uruchomienia i weryfikacji

### 4.1. Kompilacja całego rozwiązania
Aby skompilować solucję PIM (.NET 9):
```powershell
cd C:\Gemini\PIM
dotnet build PIM.sln
```

### 4.2. Uruchomienie zestawu testów backendowych
Aby zweryfikować wszystkie poprawki bezpieczeństwa w PIM.Backend:
```powershell
cd C:\Gemini\PIM
dotnet run --project tests\BackendTests\BackendTests.csproj
```

### 4.3. Publikacja produkcyjna dla IIS (Maszyna 2 - LAN)
Aby wygenerować produkcyjne pliki aplikacji PIM.Backend:
```powershell
dotnet publish C:\Gemini\PIM\PIM.Backend\PIM.Backend.csproj -c Release -o C:\inetpub\wwwroot\PIM.Backend
```

Zawartość katalogu wynikowego spełnia wszystkie wymagania bezpieczeństwa:
- Brak plików `appsettings.Development.json` i `appsettings.Example.json`.
- Brak plików symboli `*.pdb`.
- Plik `web.config` jest obecny i gotowy do użycia przez IIS.
