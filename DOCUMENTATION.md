# Dokumentacja Architektury, Bezpieczeństwa i Kodu Projektu PIM (Product Information Management)

Dokumentacja techniczna dla deweloperów oraz administratorów systemów przeznaczona do utrzymania, bezpiecznego wdrażania i dalszego rozwoju systemu PIM.

---

## 🏛️ 1. Przegląd Architektury Systemu

Aplikacja została zaprojektowana w nowoczesnej, dwumaszynowej architekturze mikroserwisowej z podziałem na **Frontend Gateway (Maszyna 1)** oraz **Core Backend API (Maszyna 2)**:

```mermaid
flowchart TD
    subgraph Maszyna 1: Strefa Web / DMZ (PIM.Frontend)
        Client Browser["Przeglądarka Użytkownika (SPA HTML/JS)"] -->|HTTP / HTTPS + Bearer JWT| Gateway["PIM.Frontend Gateway (Port 50085)\n- Static Web Server (wwwroot)\n- Multi-Tier Rate Limiting (Global / Login / Upload)\n- Security Headers (X-Frame, No-Sniff, Referrer)\n- Gateway Auth Inspection & Reverse Proxy"]
    end

    subgraph Maszyna 2: Sieć Wewnętrzna (PIM.Backend)
        Gateway -->|HTTP/HTTPS + Header X-API-Key + Bearer JWT| Backend["PIM.Backend Core API (Port 50086)\n- Inter-Server ApiKey Middleware (Constant-Time)\n- JWT Session & Role Validation Middleware\n- Path Traversal & Boundary Validation Guard\n- File Whitelist & Sanitization Engine\n- In-Memory RAM Cache (30s / 60s)\n- Active Directory & Oracle Integration"]
        Backend -->|SMB / UNC Share| SMBShare["\\srvfile\zasoby\Wspolne\PIM_TEST"]
        Backend -->|Oracle SQL| OracleDB["Baza Oracle SQL (SOPR, RLP, SLZ, TWR, PIM_TEST_LOG)"]
    end
```

---

## 🛡️ 2. Zastosowane Mechanizmy Bezpieczeństwa (Security Architecture)

W wyniku przeprowadzonego audytu bezpieczeństwa zaimplementowano kompleksowy model ochrony **Defense-in-Depth (Obrona w głąb)**:

### 2.1. Uwierzytelnianie i Zarządzanie Sesją (JWT Bearer Auth & Revocation)
1. **Wydawanie tokenów (`POST /api/fs/login`)**:
   * Po weryfikacji hasła w bazie Oracle serwer generuje podpisany kryptograficznie token **JWT (HS256)** o 8-godzinnym czasie ważności.
   * Token zawiera tożsamość użytkownika (`sub`), przypisaną rolę (`role`: `user` lub `admin`), numer pracownika (`nopr`) oraz unikalny identyfikator tokenu (`jti`).
2. **Weryfikacja i unieważnianie tokenów (`POST /api/fs/logout`)**:
   * Wszystkie endpointy biznesowe backendu (`/ls`, `/search`, `/meta`, `/text`, `/raw`, `/upload`, `/archive`, `/upload-types`) bezwzględnie wymagają obecności ważnego tokenu w nagłówku `Authorization: Bearer <token>`.
   * **Czarna lista tokenów (Token Revocation)**: Wywołanie `POST /api/fs/logout` rejestruje unikalny identyfikator `jti` (lub sygnaturę tokenu) w pamięci podręcznej unieważnionych tokenów (`IMemoryCache` z limitem rozmiaru), uniemożliwiając jego ponowne użycie przed wygaśnięciem TTL.
   * Prawa do modyfikacji plików (upload i archiwizacja) są sprawdzane **wyłącznie w oparciu o rolę i numer NOPR odczytane z kryptograficznie zweryfikowanego tokenu**. Parametry klienta nie mają wpływu na uprawnienia.
3. **Bezpieczne przechowywanie sesji w przeglądarce**:
   * Zrezygnowano z `localStorage` na rzecz `sessionStorage` (czyszczonego automatycznie przy zamknięciu karty lub wylogowaniu).
   * Usunięto modal podglądu i kopiowania surowego tokenu JWT z interfejsu.
4. **Ochrona przed atakami Brute-Force**:
   * Zaimplementowano blokadę logowania po 5 nieudanych próbach na okres 5 minut (per para IP/użytkownik) w `AuthService` oraz restrykcyjny rate limiting na poziomie Gateway.

### 2.2. Ochrona przed Path Traversal i Arbitralnym Dostępem do Plików
1. **Centralny moduł walidacji ścieżek (`ValidateAndResolvePath`)**:
   * Każda żądana ścieżka (dla odczytu, zapisu, archiwizacji, podglądu i sumy kontrolnej) jest kanonizowana za pomocą `Path.GetFullPath`.
   * Rozwiązywane są cele dowiązań symbolicznych i punktów ponownej analizy (`File.ResolveLinkTarget` / Reparse Points), zapobiegając ucieczce z udziału przez junctiony (F-17).
   * System weryfikuje, czy ostateczna ścieżka bezwzględnie zawiera się wewnątrz zdefiniowanego katalogu bazowego `FileSystem:RootPath` (`\\srvfile\zasoby\Wspolne\PIM_TEST`).
   * Usunięto niebezpieczny fallback do katalogu domowego dewelopera – w przypadku braku ścieżki w konfiguracji serwer rzuca wyjątek krytyczny.
   * Jakakolwiek próba przekazania ścieżki zewnętrznej (np. `C:\Windows\...`, `..\..\appsettings.json`, nieautoryzowany junction) jest natychmiast odrzucana z kodem **HTTP 403 Forbidden**.
2. **Model Uprawnień do Udziału Sieciowego (Share Access Model - F-09)**:
   * Aplikacja PIM działa w modelu centralnego depozytorium informacji produktowych. Wszyscy uwierzytelnieni pracownicy mają wgląd (odczyt, podgląd, wyszukiwanie) do całego katalogu bazowego `FileSystem:RootPath` w oparciu o tożsamość puli aplikacji IIS.
   * Operacje modyfikujące (zapis plików `/upload`, archiwizacja `/archive`) są ściśle ograniczone do użytkowników posiadających rolę `admin` zweryfikowaną po stronie serwera w oparciu o tabele uprawnień Oracle `RLP`.

### 2.3. Bezpieczne Wgrywanie Plików (Strict Whitelist, Magic Bytes & Sanitization)
1. **Ścisła biała lista rozszerzeń i weryfikacja binarna (Magic Bytes)**:
   * Dozwolone są wyłącznie formaty biznesowe: `.pdf`, `.docx`, `.doc`, `.xlsx`, `.xls`, `.xlsm`, `.csv`, `.jpg`, `.jpeg`, `.png`, `.webp`, `.tif`, `.tiff`, `.txt`, `.json`.
   * Każdy przesłany plik jest weryfikowany pod kątem sygnatury nagłówka binarnego (*Magic Bytes*), co zapobiega maskowaniu plików wykonywalnych/skryptów pod rozszerzeniami `.pdf` czy `.xlsx`.
2. **Sanityzacja nazw plików (`SanitizeFileNamePart`)**:
   * Parametr `fileType` oraz nazwy plików są oczyszczane ze znaków specjalnych i separatorów ścieżki (`/`, `\`, `..`), uniemożliwiając manipulację strukturą folderów.

### 2.4. Ochrona przed Stored XSS i Bezpieczne Serwowanie Plików
1. **Sanityzacja danych z bazy Oracle oraz podglądu dokumentów**:
   * Dane pobierane z bazy Oracle (`twr.nazw`) są zawsze poddawane bezpiecznemu kodowaniu HTML (`WebUtility.HtmlEncode`) przed zwróceniem do interfejsu użytkownika.
   * Podgląd plików `.docx` (Mammoth) oraz arkuszy `.xlsx` (SheetJS) jest poddawany ścisłej sanityzacji za pomocą **DOMPurify** z dozwolonymi wyłącznie bezpiecznymi protokołami URL (`https:`, `mailto:`), co eliminuje ataki typu Stored XSS z poziomu zawartości plików (F-07).
   * Wszystkie funkcje pomocnicze formatowania tekstu w UI bezpiecznie kodują encje HTML (w tym apostrofy `&#39;`).
   * Komunikaty błędów bazy danych są maskowane przed klientem API (unikalny identyfikator błędu `ErrorId`, a szczegóły techniczne trafiają wyłącznie do logów serwera).
2. **Nagłówki serwowania plików (`/api/fs/raw`)**:
   * Zwracany jest nagłówek `X-Content-Type-Options: nosniff` oraz `Content-Security-Policy: sandbox; default-src 'none'`.
   * Zastosowano ścisłą białą listę bezpiecznych formatów podglądu inline (`InlineSafeExtensions`). Wszelkie inne pliki są wymuszane do bezpiecznego pobrania jako załącznik (`Content-Disposition: attachment; filename=...`).

### 2.5. Wielopoziomowy Rate Limiting, Forwarded Headers i Nagłówki HTTP (Frontend Gateway)
1. **Obsługa Reverse Proxy (`X-Forwarded-For`)**:
   * Skonfigurowano `ForwardedHeadersOptions` na bramce `PIM.Frontend` z limitem przeskoków (`ForwardLimit = 1`) i zaufaniem wyłącznie dla pętli zwrotnej / skonfigurowanych proxy, zapobiegając podszywaniu się pod IP (F-03).
2. **Polityki Rate Limiter**:
   * Zaimplementowano konfigurowalną politykę `GatewayLimiter` (sekcja `RateLimiting` w konfiguracji) partycjonującą po ścieżce i IP:
     * `/api/fs/login`: Domyślnie **20 prób / minutę** per IP (`LoginLimitPerMinute`).
     * `/api/fs/upload`: Domyślnie **60 wgrywań / minutę** per IP (`UploadLimitPerMinute`).
     * Pozostałe ścieżki (przeglądanie, podgląd, wyszukiwanie): Domyślnie **600 zapytań / minutę** per IP (`GlobalLimitPerMinute`), z możliwością dalszego dostosowania w `appsettings.json`.
3. **Kompleksowe Nagłówki Bezpieczeństwa**:
   * `Content-Security-Policy`: W pełni samowystarczalna polityka bez zależności od zewnętrznych CDN i bez `'unsafe-eval'` (`default-src 'self'; script-src 'self' 'unsafe-inline'; ...`).
   * `Strict-Transport-Security`: `max-age=31536000; includeSubDomains` (wymuszenie HTTPS).
   * `X-Frame-Options: SAMEORIGIN` (ochrona przed Clickjackingiem).
   * `X-Content-Type-Options: nosniff`.
   * `Referrer-Policy: strict-origin-when-cross-origin`.

---

## 📁 3. Przegląd Projektu `PIM.Frontend` (Maszyna 1)

Folder: `C:\Gemini\PIM\PIM.Frontend`

### Pliki w projekcie `PIM.Frontend`:

* **`PIM.Frontend.csproj`**
  * Projekt .NET 9 Web SDK.
* **`appsettings.json`**
  * Konfiguracja adresu docelowego Maszyny 2 (`BackendApi:BaseUrl` -> `http://localhost:50086`) oraz klucza API (`BackendApi:ApiKey`).
* **`Program.cs`**
  * Punkt startowy serwera Gateway:
    * Rejestruje polityki Rate Limiting (`GlobalLimiter`, `LoginLimiter`, `UploadLimiter`).
    * Wstrzykuje nagłówki bezpieczeństwa HTTP do każdego żądania.
    * Sprawdza obecność nagłówka `Authorization: Bearer` dla tras chronionych.
    * Przesyła zapytania do Maszyny 2 z dołączonym nagłówkiem `X-API-Key`.
* **`wwwroot/index.html`**
  * Interfejs użytkownika SPA (HTML5, JS ES6, Tailwind CSS).
  * Bezpieczna komunikacja za pomocą funkcji `authenticatedFetch` automatycznie przekazującej token JWT i obsługującej wygaśnięcie sesji (HTTP 401).
  * Bezpieczny podgląd plików binarnych i multimediów z wykorzystaniem jednorazowych obiektów `Blob` i `URL.createObjectURL`.

---

## 📁 4. Przegląd Projektu `PIM.Backend` (Maszyna 2)

Folder: `C:\Gemini\PIM\PIM.Backend`

### Pliki w projekcie `PIM.Backend`:

* **`PIM.Backend.csproj`**
  * Projekt .NET 9 Web API z zależnością do `Oracle.ManagedDataAccess.Core`.
* **`appsettings.json`**
  * Konfiguracja środowiskowa: `Backend:ApiKey`, `Backend:JwtSecret`, `FileSystem:RootPath`, `FileSystem:MaxFileSizeMB`, `OracleDb:ConnectionString`.
* **`Program.cs`**
  * Middleware weryfikacji klucza API w stałym czasie (`CryptographicOperations.FixedTimeEquals`).
  * Middleware autoryzacji JWT Bearer – deserializuje tożsamość zalogowanego pracownika do `context.Items["User"]`.
  * Chronione punkty końcowe REST API (`/api/fs/*`).
* **`Services/AuthService.cs`**
  * Generowanie i weryfikacja kryptograficzna tokenów JWT (HS256).
  * Autoryzacja w bazie Oracle (tabela `SOPR`, role w tabeli `RLP`).
  * Ochrona przed atakami słownikowymi / brute-force (licznik nieudanych prób).
* **`Services/FileSystemService.cs`**
  * Odczyt i przeszukiwanie struktury plików z walidacją `ValidateAndResolvePath`.
  * Zabezpieczenie przed pętlami dowiązań symbolicznych (`ReparsePoint`) i kontrola głębokości rekurencji.
  * Pamięć podręczna RAM Cache (30s dla katalogów, 60s dla wyszukiwarki).
  * Bezpieczne formatowanie opisów towarów SQL.
* **`Services/FileUploadService.cs`**
  * Walidacja białej listy rozszerzeń plików.
  * Weryfikacja uprawnień administratora na podstawie tokenu sesji.
  * Archiwizacja wersji poprzednich do folderu `ARCHIWUM` (`NAZWA_YYYY_MM_DD_NOPR.ext`).
  * Rejestracja wpisów w tabeli `PIM_TEST_LOG`.

---

## 🚀 5. Instrukcja Uruchomienia i Wdrożenia

### Uruchomienie lokalne (Development):
1. **Uruchom serwer Backend API (Maszyna 2)**:
   ```powershell
   dotnet run --project C:\Gemini\PIM\PIM.Backend\PIM.Backend.csproj
   ```
   *(Działa na porcie `50086`)*.

2. **Uruchom serwer Frontend Gateway (Maszyna 1)**:
   ```powershell
   dotnet run --project C:\Gemini\PIM\PIM.Frontend\PIM.Frontend.csproj
   ```
   *(Działa na porcie `50085`)*.

3. **Dostęp**: Otwórz przeglądarkę pod adresem `http://localhost:50085`.
   * Logowanie odbywa się wyłącznie na podstawie kont w bazie Oracle (tabela `SOPR` i uprawnienia `RLP`). Konta testowe/mock zostały wyłączone.

### Bezpieczna Konfiguracja Produkcyjna (Production Hardening):
1. **Zmienne Środowiskowe**:
   * Hasło do bazy Oracle oraz klucze JWT nie powinny być przechowywane w plikach `appsettings.json`. Należy ustawić je w zmiennych środowiskowych serwera:
     * `OracleDb__ConnectionString="Data Source=...;User Id=HURT;Password=<SilneHaslo>;"`
     * `Backend__ApiKey="<UnikalnyKluczAPI256Bit>"`
     * `Backend__JwtSecret="<UnikalnyKluczPodpisuJWT256Bit>"`
2. **Konto Domenowe Puli IIS**:
   * Aplikacja `PIM.Backend` powinna być uruchomiona w dedykowanej Puli Aplikacji IIS na koncie domenowym posiadającym uprawnienia wyłącznie do wskazanego folderu `FileSystem:RootPath` oraz połączenia z bazą Oracle.
