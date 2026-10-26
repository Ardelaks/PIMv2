# 📋 Raport Realizacji Prac Backendowych (Backend Engineering Report)

**Projekt:** PIM (Product Information Management)  
**Rola:** Senior Backend Engineer (.NET 9 / ASP.NET Core / Oracle)  
**Data:** 26 października 2026  
**Status:** ✅ Wszystkie zadania backendowe zrealizowane i zweryfikowane (65/65 testów PASS)  

---

## 🎯 1. Podsumowanie Wdrożenia

W ramach sprintu zrealizowano kompleksowy zestaw prac programistycznych i zabezpieczających w warstwie serwera aplikacji **PIM.Backend** (.NET 9) zgodnie z wytycznymi architektonicznymi (`specs/architecture.md`), rejestrem zadań (`specs/tasks.json`, `specs/TODO_AGENTS.md`) oraz planami audytu bezpieczeństwa (`PRODUCTION_READINESS_TODO.md`, `SECURITY_TODO.md`).

Główny nacisk położono na:
1. **Wsparcie i naprawę architektury podglądu dokumentów PDF (`BE-RAW-1`, RCA PDF Preview):**
   - Eliminację cichego bloku `catch {}` w endpointzie `/api/fs/raw`, który maskował błędy odczytu plików binarnych i zwracał niesformatowany kod 404 bez logów.
   - Wdrożenie jawnej obsługi braku pliku (`FileNotFoundException` ➔ HTTP 404 JSON) oraz awarii I/O SMB (`Exception` ➔ HTTP 500 JSON z unikalnym identyfikatorem incydentu `errorId`).
   - Wstrzykiwanie nagłówków zapobiegających buforowaniu poufnych dokumentów: `Cache-Control: no-store, no-cache, must-revalidate`.
   - Jawne deklarowanie nagłówka `Content-Disposition: inline; filename="..."` dla bezpiecznych plików podglądu wraz z `Content-Type: application/pdf` i `enableRangeProcessing: true`.
2. **Ochronę przed atakami Path Traversal w wyszukiwarce (`BE-SEARCH-1` / S-01):**
   - Ścisłą walidację parametru `query` odrzucającą sekwencje `..`, `\`, `/`, `:`, `\0` oraz znaki niedozwolone w systemie plików (HTTP 400 Bad Request).
   - Wymuszenie kotwicy `canonicalRoot` w metodzie `FastSearchDirectory` oraz `SearchSubdirectories`, uniemożliwiające uwzględnienie plików leżących poza dozwolonym katalogiem korzenia.
3. **Izolację pamięci podręcznej bezpieczeństwa (`BE-CACHE-1` / S-04):**
   - Rozdzielenie pamięci podręcznej: `AuthService` otrzymał dedykowaną, odizolowaną instancję `MemoryCache`, niezależną od pamięci podręcznej eksploratora plików (`SizeLimit = 2000`).
   - Rejestrację wpisów unieważnionych tokenów sesyjnych (`revoked_jti_*`) oraz liczników nieudanych logowań (`login_attempts_*`) z priorytetem `CacheItemPriority.NeverRemove`, co całkowicie neutralizuje ataki typu **Cache Eviction DoS**.
4. **Weryfikację i utrzymanie bazowych mechanizmów bezpieczeństwa (Zadania BE-1 do BE-8):**
   - Startup Guards i blokadę sekretów `DEV-ONLY` w środowisku produkcyjnym (`BE-1`).
   - Globalną obsługę błędów `UseExceptionHandler` z unikalnym 8-znakowym `errorId` bez wycieku stack trace'a (`BE-2`).
   - Autoryzację BFLA: blokadę katalogu `ARCHIWUM`, skrótów 8.3 (`~`) oraz plików luźnych dla roli `user` (`BE-3`).
   - Ochronę przed Account Lockout DoS poprzez partycjonowanie blokad po adresie IP z nagłówka `X-PIM-Client-IP` (`BE-4`).
   - Kwarantannę i skan antywirusowy uploadowanych plików przez AMSI i Windows Defender (`BE-5`).
   - Utwardzenie JWT HS256: 60 min TTL, wymagany claim `exp`, walidacja `iss`, `aud`, `alg` (`BE-6`).
   - Eliminację wycieków fizycznych ścieżek UNC w API (`BE-7`).
   - Utwardzenie konfiguracji IIS `web.config` (`BE-8`).

---

## 📂 2. Zestawienie Zmodyfikowanych Plików

| Plik | Status | Zakres zmian |
| :--- | :--- | :--- |
| `PIM.Backend/Program.cs` | Zmodyfikowany | • Rejestracja odizolowanej instancji cache dla `AuthService` (S-04)<br/>• Refaktoryzacja `/api/fs/raw`: `Cache-Control: no-store`, `Content-Disposition: inline`, `FileNotFoundException` ➔ 404 JSON, `errorId` + logowanie ➔ 500 JSON (BE-RAW-1)<br/>• Walidacja `query` w `/api/fs/search` pod kątem eliminacji Path Traversal (BE-SEARCH-1) |
| `PIM.Backend/Services/FileSystemService.cs` | Zmodyfikowany | • Weryfikacja niedozwolonych znaków (`..`, `\`, `/`, `:`, `\0`) w `SearchSubdirectories`<br/>• Wymuszenie kotwicy `canonicalRoot` w `FastSearchDirectory` i pętli wyszukiwania (BE-SEARCH-1) |
| `PIM.Backend/Services/AuthService.cs` | Zmodyfikowany | • Oznaczenie wpisów unieważnień `jti` oraz blokad lockout flagą `CacheItemPriority.NeverRemove` (BE-CACHE-1) |
| `tests/BackendTests/Program.cs` | Zmodyfikowany | • Dodanie nowych zestawów testowych: `TestBE_RAW_ObslugaBledowStrumieniowania`, `TestBE_SEARCH_PathTraversalProtection`, `TestBE_CACHE_SecurityIsolationAndNeverRemove` (rozszerzenie pokrycia z 52 do 65 testów PASS) |
| `specs/tasks.json` | Zmodyfikowany | • Aktualizacja statusu zadań `BE-RAW-1`, `BE-SEARCH-1`, `BE-CACHE-1` na `Completed` |
| `specs/TODO_AGENTS.md` | Zmodyfikowany | • Aktualizacja tabeli statusów wykonawczych zespołu AI Dev Team |
| `TODO_AGENTS.md` | Zmodyfikowany | • Aktualizacja statusów w głównym dokumencie zadań projektu |
| `specs/backend_report.md` | Nowy | • Niniejszy raport podsumowujący prace backendowe |

---

## 🔍 3. Szczegółowy Opis Wdrożonych Zadań

### 3.1. Zadanie BE-RAW-1 (Q-05 / RCA Podglądu PDF)
- **Problem:** Endpoint `/api/fs/raw` zawierał pusty blok `catch {}` zwracający pusty kod `Results.NotFound()`. W przypadku problemów I/O na udziale sieciowym SMB lub braku uprawnień procesowych błędy nie były rejestrowane w logach serwera, a przeglądarka otrzymywała status 404 bez informacji diagnostycznej. Ponadto brakowało nagłówków zabraniających buforowania odpowiedzi binarnej.
- **Wdrożone rozwiązanie:**
  1. Dodano wstrzykiwanie nagłówków:
     ```csharp
     context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
     context.Response.Headers.Append("Content-Security-Policy", "sandbox; default-src 'none'");
     context.Response.Headers.Append("Cache-Control", "no-store, no-cache, must-revalidate");
     ```
  2. Zapewniono nagłówek `Content-Disposition: inline; filename="..."` dla bezpiecznych plików podglądu (w tym PDF).
  3. Rozróżniono statusy błędów:
     - `UnauthorizedAccessException` ➔ HTTP 403 Forbidden.
     - `FileNotFoundException` ➔ HTTP 404 Not Found z obiektem JSON: `{"success": false, "message": "Żądany plik nie został odnaleziony."}`.
     - `Exception ex` ➔ generowanie 8-znakowego unikalnego `errorId`, logowanie szczegółów błędu w `ILogger<Program>` oraz zwrot HTTP 500 z JSON zawierającym kod błędu dla użytkownika.

### 3.2. Zadanie BE-SEARCH-1 (S-01: Blokada Path Traversal w Wyszukiwarce)
- **Problem:** W parametrze `query` endpointu `/api/fs/search` atakujący mógł przesłać sekwencje takie jak `..\..\` lub znaki separatora ścieżki, które w połączeniu z szablonem `*{query}*` w systemowych metodach wyszukiwania mogły prowadzić do ujawnienia plików spoza katalogu głównego.
- **Wdrożone rozwiązanie:**
  1. Zarówno w `Program.cs`, jak i w `FileSystemService.SearchSubdirectories` wprowadzono walidację wejściową:
     ```csharp
     if (query.Contains('\\') || query.Contains('/') || query.Contains(':') || query.Contains("..") || query.Contains('\0') ||
         query.IndexOfAny(Path.GetInvalidFileNameChars().Where(c => c != '*' && c != '?').ToArray()) >= 0)
     {
         return Results.BadRequest(new { success = false, message = "Nieprawidłowy parametr wyszukiwania (query zawiera niedozwolone znaki lub sekwencję traversalu)." });
     }
     ```
  2. W metodzie `FastSearchDirectory` dodano bezwzględną asercję kotwicy separatora korzenia:
     ```csharp
     var canonicalRoot = Path.GetFullPath(rootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
     if (!fsi.FullName.StartsWith(canonicalRoot, StringComparison.OrdinalIgnoreCase))
     {
         continue; // Pominięcie każdego wpisu spoza dozwolonego korzenia
     }
     ```

### 3.3. Zadanie BE-CACHE-1 (S-04: Dedykowana Pamięć Podręczna Bezpieczeństwa)
- **Problem:** Wcześniejsza implementacja współdzieliła pojedynczą instancję `IMemoryCache` z limitem rozmiaru `SizeLimit = 2000` pomiędzy mechanizmy bezpieczeństwa (unieważnione tokeny sesji, blokady brute-force) a pamięć podręczną zapytań eksploratora plików i wyszukiwarki. Zalanie serwera losowymi zapytaniami `/search?query=...` mogło doprowadzić do eksmisji unieważnionych tokenów (Cache Eviction DoS).
- **Wdrożone rozwiązanie:**
  1. W `Program.cs` utworzono odrębną, niezależną instancję `MemoryCache` przekazywaną bezpośrednio do `AuthService`.
  2. W `AuthService.RevokeToken` oraz `AuthService.RecordFailedLogin` wpisy tworzone są z flagą:
     ```csharp
     Priority = CacheItemPriority.NeverRemove
     ```
  3. Nawet przy zapełnieniu pamięci podręcznej wpisy bezpieczeństwa nie mogą zostać usunięte przed upływem ich czasu ważności TTL.

---

## 🧪 4. Status Testów Automatycznych

Zestaw testów automatycznych został rozbudowany o dedykowane asercje dla nowo wdrożonych mechanizmów.

Polecenie wykonania testów backendu:
```powershell
dotnet run --project tests/BackendTests/BackendTests.csproj
```

### Wyniki Wykonania (BackendTests):
```
================================================================================
  PIM.Backend - ZESTAW TESTÓW BEZPIECZEŃSTWA (BE-1..8, BE-RAW, BE-SEARCH, BE-CACHE)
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
--- [BE-RAW-1] Obsługa błędów, unikalny errorId i logowanie w /api/fs/raw (Q-05 / PDF Preview) ---
  [PASS] Odpowiedź /raw zawiera nagłówek Cache-Control: no-store, no-cache, must-revalidate
  [PASS] Strumień pliku inline wysyła nagłówek Content-Disposition z nazwą pliku
  [PASS] Brak pliku w /raw zwraca HTTP 404 z obiektem JSON zamiast pustej odpowiedzi
  [PASS] Błędy I/O lub awarie serwera w /raw są logowane z identyfikatorem errorId i zwracają HTTP 500
  [PASS] GetMimeType poprawnie identyfikuje pliki PDF jako application/pdf
  [PASS] ValidateAndResolvePath(..., mustExist: true) rzuca FileNotFoundException na brakującym pliku
--- [BE-SEARCH-1] Blokada Path Traversal w wyszukiwarce /api/fs/search (S-01) ---
  [PASS] Endpoint /search w Program.cs weryfikuje sekwencje '..', '\', '/' w parametrze query
  [PASS] FastSearchDirectory wymusza kotwicę canonicalRoot zapobiegającą wyjściu poza korzeń zasobów
  [PASS] Wszystkie niebezpieczne zapytania traversal (5/5) zostały odrzucone z wyjątkiem ArgumentException
--- [BE-CACHE-1] Dedykowana pamięć podręczna bezpieczeństwa (S-04) ---
  [PASS] AuthService jest zarejestrowany z dedykowaną, odizolowaną instancją cache bezpieczeństwa
  [PASS] AuthService oznacza wpisy unieważnionych tokenów i blokad lockout z priorytetem CacheItemPriority.NeverRemove
  [PASS] Unieważniony token jest poprawnie odrzucany
  [PASS] Wpis unieważnionego tokenu przetrwał próbę zalania pamięci cache (NeverRemove chroni przed Cache Eviction DoS)

================================================================================
  WYNIK TESTÓW: WSZYSTKIE TESTY ZAKOŃCZONE SUKCESEM (65 passed, 0 failed)
================================================================================
```

---

## 🚀 5. Instrukcja Uruchomienia i Weryfikacji

### 5.1. Kompilacja i Uruchomienie Testów Automatycznych
```powershell
# 1. Kompilacja całego rozwiązania
dotnet build C:\Gemini\PIM\PIM.sln

# 2. Uruchomienie zestawu testów backendowych (65 testów)
dotnet run --project C:\Gemini\PIM\tests\BackendTests\BackendTests.csproj

# 3. Uruchomienie zestawu testów frontendowych (77 testów)
dotnet run --project C:\Gemini\PIM\tests\FrontendTests\FrontendTests.csproj
```

### 5.2. Publikacja Produkcyjna (Wdrożenie Dwumaszynowe)
Zgodnie z wymogami `PRODUCTION_READINESS_TODO.md` publikacja wykonywana jest do dedykowanego katalogu:
```powershell
dotnet publish C:\Gemini\PIM\PIM.Backend\PIM.Backend.csproj -c Release -o C:\Publish\PIM.Backend
```
Weryfikacja katalogu publikacji:
- `appsettings.Development.json` oraz `appsettings.Example.json` nie znajdują się w katalogu wynikowym.
- Brak jakichkolwiek plików symboli `*.pdb`.
- Plik `web.config` jest obecny i skonfigurowany pod kątem IIS In-Process.

### 5.3. Wymagane Zmienne Środowiskowe w IIS (`PIM_Backend_Pool`)
W konfiguracji produkcyjnej serwer wymaga ustawienia następujących zmiennych puli:
- `ASPNETCORE_ENVIRONMENT` = `Production`
- `Backend__ApiKey` = `<Silny_Klucz_256bit>` (min. 16 znaków, zakaz ciągu `DEV-ONLY`)
- `Backend__JwtSecret` = `<Klucz_Podpisu_HMAC_SHA256>` (min. 32 znaki, zakaz ciągu `DEV-ONLY`)
- `FileSystem__RootPath` = `\\srvfile\zasoby\Wspolne\PIM_TEST`
- `OracleDb__Password` = `<Tajne_Haslo_Do_Oracle>`

---

## 📌 Podsumowanie dla Pozostałych Ról Zespołu AI

- **Frontend Developer:** Warstwa backendowa w pełni wspiera bezpieczny podgląd PDF (`/api/fs/raw`) poprzez nagłówek `Cache-Control: no-store, no-cache, must-revalidate`, nagłówek `Content-Disposition: inline; filename="..."` oraz ustrukturyzowany kontrakt błędu JSON (`404` dla braku pliku, `500` z kodem `errorId` przy awarii I/O). Gotowe do konsumpcji przez `app.js` i iframe.
- **Claude Code QA (READ-ONLY):** Kod backendu jest w pełni utwardzony i gotowy do audytu weryfikacyjnego. Wszystkie testy automatyczne (65/65 PASS) przechodzą bezbłędnie.
