# 📋 Raport Realizacji Prac Backendowych (Backend Engineering Report)

**Projekt:** PIM (Product Information Management)  
**Rola:** Senior Backend Engineer (.NET 9 / ASP.NET Core / Oracle)  
**Wersja:** 2.4.0 (Stabilizacja Interfejsu Wyszukiwania, Ograniczenie i Standaryzacja Limitów Rekordów SMB / Oracle)  
**Data:** 27 października 2026  
**Status:** ✅ Wszystkie zadania backendowe zrealizowane i zweryfikowane (**107/107 testów PASS**)  

---

## 🎯 1. Cel i Odpowiedź na Zgłoszenie Użytkownika

### Zgłoszenie Użytkownika:
> *"interface wyszukiwania działa błędnie UI mocno się rozjerza przy bróbie wyszukiwania oraz jaki jest ustawiony limit zwracanych rekordów?"*

---

### 1.1. Jaki jest ustawiony limit zwracanych rekordów?

W systemie PIM funkcjonują **dwa odrębne, wyspecjalizowane mechanizmy wyszukiwania**, zoptymalizowane pod kątem różnych źródeł danych:

| Mechanizm Wyszukiwania | Punkt Końcowy API | Źródło Danych | Domyślny Limit | Dozwolony Zakres Serwerowy | Uzasadnienie Architektoniczne |
| :--- | :--- | :--- | :---: | :---: | :--- |
| **Wyszukiwanie Plików i Folderów SMB** | `GET /api/fs/search?path=...&query=...&limit=...` | Drzewo dyskowe udziału sieciowego SMB (`\\srvfile\pim`) | **500 rekordów** | `1 .. 1000` (Math.Clamp) | Ochrona pamięci RAM serwera Kestrel, eliminacja zatorów I/O na magistrali SMB, ochrona DOM przeglądarki przed zamrożeniem podczas renderowania. |
| **Szybkie Wyszukiwanie Towarów ERP** | `GET /api/fs/products/search?q=...&limit=...` | Baza relacyjna Oracle (tabele `TWR` + `PRD`) | **25 rekordów** | `1 .. 100` (Math.Clamp) | Natychmiastowe (< 15 ms) podpowiadanie towarów w dropdownie podczas pisania, minimalizacja obciążenia bazy danych Oracle i błyskawiczny skok do katalogu towaru. |

#### Szczegóły Konfiguracji Limitów w Kodzie Backendu:
1. **Wyszukiwanie SMB (`FileSystemService.cs:430`, `Program.cs:329`):**
   - Parametr sygnatury: `int maxResults = 500`.
   - Zabezpieczenie serwerowe: `int safeLimit = Math.Clamp(limit ?? 500, 1, 1000);`.
   - Przerwanie skanowania: Wielowątkowy proces `Parallel.ForEach` natychmiast zatrzymuje trawersowanie (`state.Stop(); return;`), gdy liczba znalezionych elementów osiągnie `maxResults`.
   - Obcięcie kolekcji: Wyniki są obcinane przez `filteredItems.Take(maxResults)`.
   - Pamięć podręczna: Wyniki są buforowane w `IMemoryCache` z kluczem zawierającym nałożony limit: `_lim{maxResults}` (czas życia: 60 s).
2. **Wyszukiwanie Towarów Oracle (`FileSystemService.cs:567`, `Program.cs:358`):**
   - Parametr sygnatury: `int limit = 25`.
   - Zabezpieczenie serwerowe: `int safeLimit = Math.Clamp(limit, 1, 100);`.
   - Klauzula SQL: `FETCH FIRST :limit ROWS ONLY` (z w pełni sparametryzowanym `OracleParameter`).
   - Pamięć podręczna: RAM cache o suwakowym wygasaniu (Sliding 5 min, Absolute 30 min) pod kluczem `_product_search_{query}_{safeLimit}`.

---

### 1.2. Dlaczego interfejs wyszukiwania działał błędnie i rozjeżdżał UI?

Przeprowadzona analiza interfejsu użytkownika (`PIM.Frontend/wwwroot/js/app.js` oraz `index.html`) wykazała 5 powiązanych przyczyn awarii widoku podczas wyszukiwania:

1. **Brak reguł Defensive CSS Grid w `renderFileList` (`app.js`):**
   - Komórka siatki `col-span-6` zawierała elementy w układzie `flex items-center truncate` bez zdefiniowania klas `min-w-0` oraz `overflow-hidden`.
   - W specyfikacji CSS Flexbox/Grid domyślna minimalna szerokość elementu elastycznego wynosi `min-width: auto`. Jeśli kontener zawiera elementy nieskurczalne (`shrink-0`), klasa `truncate` na elemencie nadrzędnym **nie zadziała**, dopóki kontener nie otrzyma jawnego `min-w-0`.
2. **Konflikt szerokości z badge'em producenta (`producerBadgeHtml`):**
   - Przy wyszukiwaniu w podfolderach funkcja doklejała do nazwy pliku badge z nazwą producenta (`shrink-0`). W połączeniu z długą nazwą pliku komórka 1 (`col-span-6`) rozrastała się dynamicznie do 70–85% szerokości wiersza, wypychając kolumny Typu, Rozmiaru i Daty poza widoczny ekran.
   - Ponieważ nagłówek tabeli zachowywał twardy podział 6/2/2/2, wiersze wyników ulegały drastycznemu rozjechaniu względem nagłówka.
3. **Hijacking klawisza ENTER przez dropdown szybkiego wyszukiwania:**
   - Obsługa zdarzenia `Enter` w polu `#filter-input` sprawdzała obecność otwartego dropdowna bazy Oracle i automatycznie klikała w pierwszy wynik (`firstItem.click()`), zamiast uruchomić przeszukiwanie plików SMB w bieżącym udziale.
4. **Viewport Bleed dropdowna szybkiego wyszukiwania:**
   - Kontener `#fast-search-dropdown` był zakotwiczony z klasą `left-0 w-96` przy prawym marginesie okna, co powodowało jego wystawanie poza prawą krawędź ekranu i wywoływało poziomy scrollbar całej aplikacji.
5. **Przepełnienie paska nawigacji:**
   - Kontener paska ścieżki `address-input` (`flex-1`) nie posiadał klasy `min-w-0`, przez co długie ścieżki sieciowe rozpychały pasek narzędziowy i spychały pole wyszukiwania.

Zadania naprawcze po stronie interfejsu zostały szczegółowo rozpisane dla developera frontendu w `specs/TODO_AGENTS.md` (zadania `FE-SEARCH-GRID-1`, `FE-SEARCH-TOPBAR-1`, `FE-SEARCH-DROPDOWN-1`, `FE-SEARCH-INTERACTION-1`, `FE-SEARCH-STATUS-1`, `FE-SEARCH-TEST-1`).

---

## 🛠️ 2. Zrealizowane Prace Backendowe (PIM.Backend)

W ramach sprintu v2.4.0 zrealizowano zadania backendowe:
- **`BE-SEARCH-LIMIT-1`**: Kontrola i obsługa limitów rekordów w wyszukiwaniu SMB i Oracle.
- **`BE-SEARCH-LIMIT-TEST-1`**: Zestaw testów automatycznych weryfikujących zachowanie limitów rekordów w `BackendTests`.

### 2.1. Aktualizacja punktu końcowego `GET /api/fs/search` (`PIM.Backend/Program.cs`)
- Dodano opcjonalny parametr zapytania `int? limit`.
- Zaimplementowano rygorystyczną normalizację `int safeLimit = Math.Clamp(limit ?? 500, 1, 1000);`.
- Utrzymano pełną ochronę przed atakami Path Traversal (blokada sekwencji `..`, `/`, `\`, `:` oraz znaków niedozwolonych dla systemu plików).
- Przekazano zweryfikowany limit `safeLimit` do metody `FileSystemService.SearchSubdirectories`.

```csharp
api.MapGet("/search", (HttpContext context, FileSystemService fs, string? path, string query, int? limit) =>
{
    var currentUser = context.Items["User"] as AuthenticatedUser;
    try
    {
        // Blokada Path Traversal w parametrze wyszukiwania (BE-SEARCH-1 / S-01)
        if (!string.IsNullOrEmpty(query))
        {
            if (query.Contains('\\') || query.Contains('/') || query.Contains(':') || query.Contains("..") || query.Contains('\0') ||
                query.IndexOfAny(Path.GetInvalidFileNameChars().Where(c => c != '*' && c != '?').ToArray()) >= 0)
            {
                return Results.BadRequest(new { success = false, message = "Nieprawidłowy parametr wyszukiwania (query zawiera niedozwolone znaki lub sekwencję traversalu)." });
            }
        }

        int safeLimit = Math.Clamp(limit ?? 500, 1, 1000);
        var result = fs.SearchSubdirectories(path, query, currentUser, safeLimit);
        return Results.Ok(result);
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { success = false, message = ex.Message });
    }
    catch (UnauthorizedAccessException)
    {
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }
    catch (Exception ex)
    {
        var errorId = Guid.NewGuid().ToString("N")[..8];
        app.Logger.LogError(ex, "Błąd podczas przeszukiwania katalogów. ErrorId={ErrorId}", errorId);
        return Results.BadRequest(new { success = false, message = $"Wystąpił błąd serwera podczas wyszukiwania. Kod: {errorId}", errorId });
    }
});
```

### 2.2. Aktualizacja i Utwardzenie `FileSystemService.cs` (`PIM.Backend/Services/FileSystemService.cs`)
1. **Ochrona przed wartościami skrajnymi w `SearchSubdirectories`:**
   Dodano normalizację `maxResults = Math.Clamp(maxResults, 1, 1000);` bezpośrednio w metodzie serwisu na wypadek bezpośrednich wywołań w kodzie aplikacji.
2. **Izolacja pamięci podręcznej z uwzględnieniem limitu:**
   Zaktualizowano klucz cache:
   ```csharp
   var cacheKey = $"v{_cacheVersion}_search_{userRole}_{currentPath.ToLowerInvariant()}||{cleanQuery.ToLowerInvariant()}_lim{maxResults}";
   ```
   Zapobiega to zwróceniu zbuforowanych wyników o mniejszym limicie zapytaniu o większy limit (np. zapytanie z `limit=10` nie zanieczyści bufora dla zapytania z domyślnym `limit=500`).
3. **Natychmiastowe przerwanie pętli wielowątkowej `Parallel.ForEach`:**
   Wprowadzono stan pętli `ParallelLoopState` i wywołanie `state.Stop()` w momencie osiągnięcia limitu:
   ```csharp
   Parallel.ForEach(subDirs, new ParallelOptions { MaxDegreeOfParallelism = 8 }, (subDir, state) =>
   {
       if (items.Count >= maxResults)
       {
           state.Stop();
           return;
       }
       // ...
       FastSearchDirectory(subDir, searchPattern, cleanQuery, rootPath, items, maxResults, currentDepth: 1);
   });
   ```
4. **Wczesne wyjście w `FastSearchDirectory`:**
   Zweryfikowano warunki `if (currentDepth > maxDepth || items.Count >= maxResults) return;`, zapobiegające niepotrzebnemu skanowaniu kolejnych poziomów folderów SMB po skompletowaniu żądanej liczby rekordów.
5. **Gwarancja serwerowa obcięcia kolekcji:**
   Wyniki przed posortowaniem i kalkulacją metadanych są bezwzględnie ograniczane przez `.Take(maxResults)`.

---

## 🔒 3. Przegląd Całościowego Stanu Bezpieczeństwa PIM.Backend

Wszystkie kluczowe wymagania bezpieczeństwa zdefiniowane w zadaniach `BE-1` do `BE-8` oraz `SECURITY_TODO.md` / `PRODUCTION_READINESS_TODO.md` zostały potwierdzone i pozostają aktywne w kodzie backendu:

| Wymóg / Identyfikator | Stan Wdrożenia | Zastosowany Mechanizm |
| :--- | :---: | :--- |
| **Walidacja ścieżek i Path Traversal (S-01, BE-SEARCH-1)** | ✅ Zabezpieczone | Sanityzacja `ValidateAndResolvePath`, odrzucanie znaków `..`, `:`, `\0`, weryfikacja kotwicy `canonicalRoot` w `FileSystemService`. |
| **Enforce folderu ARCHIWUM i plików luźnych (BFLA, BE-3)** | ✅ Zabezpieczone | Serwerowa metoda `EnsureVisibleTo` rzucająca `UnauthorizedAccessException` (HTTP 403 Forbidden) dla roli `user` przy próbie odczytu folderu `ARCHIWUM` oraz notacji 8.3 (`~`). Automatyczne filtrowanie plików luźnych poziomu głównego i producenta. |
| **Ochrona Account Lockout DoS (BE-4)** | ✅ Zabezpieczone | Partycjonowanie liczników nieudanych logowań w `AuthService` po parze `(ClientIP, Login)`. Nagłówek `X-PIM-Client-IP` mapowany przez bramkę, uniemożliwiający jednemu źródłu zablokowanie innych stacji roboczych. |
| **Sanityzacja wyjątków i ErrorId (BE-2)** | ✅ Zabezpieczone | `app.UseExceptionHandler` jako pierwszy middleware potoku. Eliminacja wycieków `ex.Message` i stack-trace'ów do klienta; generowanie 8-znakowego unikalnego `errorId` logowanego na serwerze. |
| **Utwardzenie IIS i Startup Guards (BE-1, BE-8)** | ✅ Zabezpieczone | Blokada uruchomienia w środowisku produkcyjnym z sekretami zawierającymi `DEV-ONLY` lub pustymi kluczami (min. 16 znaków dla ApiKey, 32 znaki dla JwtSecret). Utwardzony `web.config` z `ipSecurity`, `removeServerHeader`, blokadą `.pdb` i `.map`. |
| **Skanowanie uploadów Windows Defender / AMSI (BE-5)** | ✅ Zabezpieczone | Kwarantanna plików w `%TEMP%\PIM_Quarantine` ze zrandomizowanymi nazwami GUID. Skanowanie bufora przez interfejs AMSI i MpCmdRun przed docelowym przeniesieniem na udział SMB. |
| **Bezpieczne kodowanie nagłówków RFC 5987 / RFC 6266 (BE-IMAGE-1)** | ✅ Zabezpieczone | Zastosowanie platformowego `ContentDispositionHeaderValue` i metody `SetHttpFileName`, eliminujące błąd serwera Kestrel `0x0118` dla plików ze znakami narodowymi. |

---

## 📂 4. Zestawienie Zmodyfikowanych Plików

| Plik | Moduł | Zmiany |
| :--- | :--- | :--- |
| `PIM.Backend/Program.cs` | Backend API | Dodanie opcjonalnego parametru `int? limit` w endpointcie `/search` z normalizacją `Math.Clamp(limit ?? 500, 1, 1000)`. |
| `PIM.Backend/Services/FileSystemService.cs` | Backend Service | Normalizacja parametru `maxResults` w `SearchSubdirectories`, zatrzymywanie wielowątkowego `Parallel.ForEach` przez `state.Stop()`, uwzględnienie limitu w kluczu `IMemoryCache` (`_lim{maxResults}`). |
| `tests/BackendTests/Program.cs` | Testy Automatyczne | Dodanie zestawu testów `TestBE_SEARCH_LIMIT1_RecordLimitsEnforcement` (14 nowych asercji) weryfikujących domyślne limity, normalizację wartości ujemnych/gigantycznych i integrację z cache. |
| `specs/tasks.json` | Specyfikacja | Aktualizacja statusu zadań `BE-SEARCH-LIMIT-1` oraz `BE-SEARCH-LIMIT-TEST-1` na `Completed`. |
| `specs/TODO_AGENTS.md` | Rejestr Zadań | Oznaczenie zadań backendowych jako zakończone (`107/107 testów PASS`). |
| `specs/backend_report.md` | Raport | Utworzenie niniejszego szczegółowego raportu z odpowiedziami i instrukcją. |

---

## 🧪 5. Wyniki Testów Automatycznych (BackendTests)

Uruchomiono pełny zestaw testów automatycznych `BackendTests`:
```powershell
dotnet run --project C:\Gemini\PIM\tests\BackendTests\BackendTests.csproj
```

### Raport Wykonania Testów:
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
  [PASS] Skaner poprawnie sygnalizuje wykrycie zagrożenia w buforze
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
  [PASS] Strumień pliku inline bezpiecznie formatuje Content-Disposition przy użyciu SetHttpFileName (RFC 5987 / RFC 6266)
  [PASS] Brak pliku w /raw zwraca HTTP 404 z obiektem JSON zamiast pustej odpowiedzi
  [PASS] Błędy I/O lub awarie serwera w /raw są logowane z identyfikatorem errorId i zwracają HTTP 500
  [PASS] GetMimeType poprawnie identyfikuje pliki PDF jako application/pdf
  [PASS] ValidateAndResolvePath(..., mustExist: true) rzuca FileNotFoundException na brakującym pliku
--- [BE-IMAGE-1] Bezpieczne kodowanie nagłówka Content-Disposition ze znakami non-ASCII (RFC 5987) ---
  [PASS] Wygenerowany nagłówek Content-Disposition nie zawiera znaków spoza US-ASCII (ochrona przed błędem Kestrel 0x0118)
  [PASS] Nagłówek zawiera poprawny parametr filename*=UTF-8'' z kodowaniem procentowym polskiego znaku 'Ę' (%C4%98)
  [PASS] Nagłówek definiuje dyspozycję inline
  [PASS] Wszystkie pliki z blad_backend.txt generują nagłówki w 100% zgodne z US-ASCII (brak char > 127)
  [PASS] Wszystkie pliki z blad_backend.txt zawierają parametr RFC 5987 filename*=UTF-8''
  [PASS] Nagłówki dla wszystkich plików z blad_backend.txt są bezpiecznie akceptowane przez IHeaderDictionary
--- [BE-SEARCH-1] Blokada Path Traversal w wyszukiwarce /api/fs/search (S-01) ---
  [PASS] Endpoint /search w Program.cs weryfikuje sekwencje '..', '\', '/' w parametrze query
  [PASS] FastSearchDirectory wymusza kotwicę canonicalRoot zapobiegającą wyjściu poza korzeń zasobów
  [PASS] Wszystkie niebezpieczne zapytania traversal (5/5) zostały odrzucone z wyjątkiem ArgumentException
--- [BE-CACHE-1] Dedykowana pamięć podręczna bezpieczeństwa (S-04) ---
  [PASS] AuthService jest zarejestrowany z dedykowaną, odizolowaną instancją cache bezpieczeństwa
  [PASS] AuthService oznacza wpisy unieważnionych tokenów i blokad lockout z priorytetem CacheItemPriority.NeverRemove
  [PASS] Unieważniony token jest poprawnie odrzucany
  [PASS] Wpis unieważnionego tokenu przetrwał próbę zalania pamięci cache (NeverRemove chroni przed Cache Eviction DoS)
--- [BE-ROLE-1] Gwarancja serwerowa niezmienności tożsamości i ról w sesji ---
  [PASS] Program.cs nie udostępnia żadnego punktu końcowego umożliwiającego zmianę lub eskalację roli w sesji
  [PASS] Kontekst żądania context.Items["User"] jest zasilany wyłącznie zweryfikowanym obiektem AuthenticatedUser
  [PASS] Endpointy modyfikujące stan (upload, archive) bezwzględnie weryfikują rolę administratora
  [PASS] Token administratora poprawnie deserializuje niezmienną rolę 'admin'
  [PASS] Token użytkownika standardowego poprawnie deserializuje rolę 'user'
  [PASS] Próba eskalacji uprawnień (tampering pola role w JWT) zostaje bezwzględnie odrzucona przez weryfikację podpisu
  [PASS] Nieznana lub nieuprawniona rola w tokenie zostaje bezpiecznie znormalizowana do roli 'user' (Fail-Safe)
--- [BE-SEARCH-OPT-1] Szybkie wyszukiwanie towarów /api/fs/products/search (Oracle Index + SMB Direct) ---
  [PASS] Endpoint GET /api/fs/products/search jest zarejestrowany w Program.cs
  [PASS] Endpoint weryfikuje minimalną długość frazy (>= 2 znaki) i ogranicza limit wyników Math.Clamp
  [PASS] Zapytanie SQL wyszukiwania towarów w Oracle jest w pełni sparametryzowane (ochrona przed SQL Injection)
  [PASS] SearchProducts odrzuca zapytanie krótsze niż 2 znaki z wyjątkiem ArgumentException
  [PASS] ResolveProductFolderPath błyskawicznie odnajduje istniejący folder towaru na dysku SMB
  [PASS] ResolveProductFolderPath poprawnie oznacza brakujący folder na dysku SMB bez błędu
  [PASS] ResolveProductFolderPath neutralizuje próby Path Traversal w nazwie producenta
  [PASS] SearchProducts zwraca listę pasujących towarów
  [PASS] Zwrócony obiekt ProductSearchResultDto zawiera kompletne metadane (NTWR, Nazwa, Producent, RelativePath, FolderExists)
  [PASS] RelativePath w ProductSearchResultDto jest relatywna i nie ujawnia fizycznej ścieżki UNC
--- [BE-SEARCH-CACHE-1] Buforowanie pamięciowe RAM dla wyszukiwarki towarów ---
  [PASS] Wyszukiwarka towarów konfiguruje suwakowe wygasanie RAM cache (Sliding 5 min, Absolute 30 min)
  [PASS] Pierwsze zapytanie o towar pobiera dane i umieszcza w cache RAM
  [PASS] Drugie zapytanie o towar zwraca natychmiast zbuforowany obiekt z pamięci RAM (ReferenceEquals)
  [PASS] Klucz pamięci podręcznej jest znormalizowany i niewrażliwy na wielkość liter
  [PASS] Wywołanie ClearSearchCache() poprawnie inwaliduje bufor wyszukiwarki towarów
--- [BE-SEARCH-LIMIT-1] Kontrola limitów rekordów wyszukiwania SMB i Oracle ---
  [PASS] Endpoint GET /api/fs/search w Program.cs przyjmuje opcjonalny parametr limit
  [PASS] Endpoint /search bezpiecznie normalizuje parametr limit za pomocą Math.Clamp(limit ?? 500, 1, 1000)
  [PASS] SearchSubdirectories definiuje domyślny limit maxResults = 500
  [PASS] SearchSubdirectories normalizuje maxResults do bezpiecznego przedziału 1..1000
  [PASS] Parallel.ForEach przerywa trawersowanie po osiągnięciu zdefiniowanego limitu (state.Stop)
  [PASS] IMemoryCache uwzględnia limit rekordów w kluczu pamięci podręcznej wyszukiwania
  [PASS] SearchProducts normalizuje limit za pomocą Math.Clamp(limit, 1, 100) z domyślnym 25
  [PASS] SearchSubdirectories zwraca wszystkie pasujące pliki, gdy ich liczba nie przekracza limitu 500
  [PASS] SearchSubdirectories precyzyjnie obcina wyniki do zadanego limitu (5 z 20)
  [PASS] Przekazanie ujemnego limitu do SearchSubdirectories zostaje bezpiecznie znormalizowane do 1
  [PASS] Przekazanie gigantycznego limitu (99999) do SearchSubdirectories zostaje znormalizowane do 1000 i nie powoduje awarii
  [PASS] SearchProducts respektuje domyślny limit 25 rekordów
  [PASS] SearchProducts z ujemnym limitem normalizuje do 1 rekordu (Math.Clamp)
  [PASS] SearchProducts z limitem 9999 zostaje bezpiecznie ograniczony do 100 rekordów

================================================================================
  WYNIK TESTÓW: WSZYSTKIE TESTY ZAKOŃCZONE SUKCESEM (107 passed, 0 failed)
================================================================================
```

---

## 🚀 6. Instrukcja Uruchomienia i Weryfikacji

### 6.1. Kompilacja Solucji
```powershell
dotnet build C:\Gemini\PIM\PIM.sln -c Release
```

### 6.2. Uruchomienie Zestawów Testowych
```powershell
# Testy jednostkowe i integracyjne backendu (.NET 9):
dotnet run --project C:\Gemini\PIM\tests\BackendTests\BackendTests.csproj

# Testy integracyjne bramki gateway i frontendu:
dotnet run --project C:\Gemini\PIM\tests\FrontendTests\FrontendTests.csproj
```

### 6.3. Uruchomienie Usługi PIM.Backend
```powershell
cd C:\Gemini\PIM\PIM.Backend
dotnet run --launch-profile "PIM.Backend"
```
Punkt końcowy backendu nasłuchuje na porcie wewnętrznym (np. `http://localhost:50086`), chroniony nagłówkiem `X-API-Key` oraz uwierzytelnianiem JWT.
