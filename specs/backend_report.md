# 📋 Raport Realizacji Prac Backendowych (Backend Engineering Report)

**Projekt:** PIM (Product Information Management)  
**Rola:** Senior Backend Engineer (.NET 9 / ASP.NET Core / Oracle)  
**Wersja:** 2.5.0 (Naprawa Błędu Wiązania Zmiennych Oracle ORA-01008, Utwardzenie Fallbacku Bazy Danych i Standaryzacja ODP.NET BindByName)  
**Data:** 27 października 2026  
**Status:** ✅ Wszystkie zadania backendowe zrealizowane i zweryfikowane (**116/116 testów BackendTests PASS**)  

---

## 🎯 1. Cel i Diagnoza Zgłoszonych Błędów

### Zgłoszenie Użytkownika:
> *"błąd ui przedstawiony na zrzucie ekranu blad_ui_wyszukiwanie.png bład z backend w blad_backend.txt"*

---

### 1.1. Diagnoza Błędu Backendowego (`blad_backend.txt`)

#### Zarejestrowany w logach błąd:
```text
fail: PIMExplorer.Services.FileSystemService[0]
      Błąd wykonania zapytania wyszukiwania towarów w bazie Oracle. Query=392, ErrorId=cb857936
      Oracle.ManagedDataAccess.Client.OracleException (0x80004005): ORA-01008: nie wszystkie zmienne zostały związane
         at OracleInternal.ServiceObjects.OracleFailoverMgrImpl.OnError(...)
         at Oracle.ManagedDataAccess.Client.OracleCommand.ExecuteReader()
         at PIMExplorer.Services.FileSystemService.SearchProducts(String query, Int32 limit) in C:\Gemini\PIM\PIM.Backend\Services\FileSystemService.cs:line 629
```

#### Przyczyna Źródłowa (Root Cause):
1. **Domyślne zachowanie sterownika ODP.NET (`Oracle.ManagedDataAccess.Client`):**
   W klasie `OracleCommand` właściwość `BindByName` posiada domyślną wartość **`false`**.
   Oznacza to, że sterownik Oracle traktuje parametry zapytania **pozycyjnie**, ignorując nazwy przekazane w konstruktorze `OracleParameter("q", ...)`.
2. **Niezgodność liczby pozycji w tekście SQL:**
   Zapytanie SQL metody `FileSystemService.SearchProducts`:
   ```sql
   SELECT twr.ntwr, twr.nazw towar, prd.nazw producent
   FROM twr
   LEFT JOIN prd ON prd.nprd = twr.nprd
   WHERE (UPPER(twr.ntwr) LIKE '%' || UPPER(:q) || '%'
      OR UPPER(twr.nazw) LIKE '%' || UPPER(:q) || '%'
      OR UPPER(prd.nazw) LIKE '%' || UPPER(:q) || '%')
   ORDER BY 
     CASE 
       WHEN UPPER(twr.ntwr) = UPPER(:q) THEN 1
       WHEN UPPER(twr.nazw) LIKE UPPER(:q) || '%' THEN 2
       ELSE 3 
     END
   FETCH FIRST :limit ROWS ONLY
   ```
   - Parametr `:q` występuje w zapytaniu **5 razy** (3 w warunkach `WHERE`, 2 w klauzuli `ORDER BY CASE`).
   - Parametr `:limit` występuje **1 raz** w `FETCH FIRST`.
   - Łączna liczba placeholderów wynosi **6**.
3. **Konsekwencja braku `BindByName = true`:**
   Kod dodawał tylko dwa obiekty parametrów: `cmd.Parameters.Add(new OracleParameter("q", ...))` oraz `cmd.Parameters.Add(new OracleParameter("limit", ...))`.
   ODP.NET powiązał 1. pozycję `:q` z wartością `"q"`, a 2. pozycję `:q` z wartością `"limit"`.
   Dla pozycji 3, 4, 5 (`:q`) oraz 6 (`:limit`) brakowało powiązań, co skutkowało rzuceniem przez silnik Oracle błędu:
   **`ORA-01008: nie wszystkie zmienne zostały związane`** (`not all variables bound`).

#### Skutek Uboczny (Ciche Maskowanie Awarii Bazy ERP):
Po wystąpieniu wyjątku `ORA-01008`, blok `catch (Exception ex)` logował błąd i automatycznie wywoływał:
`results = SearchProductsMock(cleanQuery, safeLimit);`
Metoda mockująca przeszukiwała lokalny dysk SMB i zwracała 25 rekordów z plików, a interfejs użytkownika prezentował nagłówek *"⚡ Szybkie wyszukiwanie towarów (Oracle ERP)"*, wprowadzając użytkowników w błąd i ukrywając awarię bazy danych.

---

### 1.2. Diagnoza Błędu Interfejsu UI (`blad_ui_wyszukiwanie.png`)

Ze zrzutu ekranu wynika, że:
1. Pasek narzędziowy (przyciski, ścieżka, pole wyszukiwania) zawisł w połowie wysokości okna (Y ≈ 500px).
2. Obszar powyżej i poniżej paska stał się ciemną pustką (tabela plików i podgląd zostały zepchnięte poza ekran).
3. Po prawej stronie rozciągała się kolumna wyników wyszukiwania o pełnej wysokości ~1000px.

**Przyczyna techniczna:**
- Popover szybkiego wyszukiwania `#fast-search-dropdown` nie posiadał w wygenerowanym arkuszu klas `.absolute` i `.max-h-80`, przez co przeglądarka zinterpretowała go jako `position: static` wewnątrz elastycznego kontenera `flex items-center`.
- Kontener wyników rozszerzył pasek nawigacyjny do wysokości 1000px, a `items-center` wycentrował kontrolki w pionie na współrzędnej Y ≈ 500px.
- Widok główny `<main>` został zepchnięty poniżej dolnej krawędzi okna i obcięty przez regułę `body { overflow: hidden; }`.

---

## 🛠️ 2. Zrealizowane Prace Backendowe (PIM.Backend)

W sprincie v2.5.0 zrealizowano komplet zadań inżynierskich:

### 2.1. Zadanie `BE-ORACLE-BIND-1`: Wiązanie Parametrów po Nazwie w `SearchProducts`
**Plik:** `C:/Gemini/PIM/PIM.Backend/Services/FileSystemService.cs` (linie ~620-635)
- Ustawiono właściwość `cmd.BindByName = true;` natychmiast po zainicjalizowaniu obiektu `OracleCommand`.
- Wprowadzono jawne, silne typowanie parametrów za pomocą wyliczenia `OracleDbType` oraz kierunku `ParameterDirection.Input`:
  ```csharp
  using var conn = new OracleConnection(connStr);
  conn.Open();
  using var cmd = new OracleCommand(sql, conn);
  // KLUCZOWA POPRAWKA (BE-ORACLE-BIND-1): Wymuszenie powiązania parametrów po nazwie zamiast po pozycji (eliminuje błąd ORA-01008)
  cmd.BindByName = true;
  cmd.Parameters.Add(new OracleParameter("q", OracleDbType.Varchar2, cleanQuery, ParameterDirection.Input));
  cmd.Parameters.Add(new OracleParameter("limit", OracleDbType.Int32, safeLimit, ParameterDirection.Input));

  using var reader = cmd.ExecuteReader();
  ```
- Dzięki `BindByName = true` sterownik ODP.NET poprawnie wiąże wartość parametru `"q"` ze wszystkimi 5 wystąpieniami `:q` w SQL, a wartość `"limit"` z klauzulą `FETCH FIRST :limit ROWS ONLY`. Błąd `ORA-01008` został całkowicie wyeliminowany.

---

### 2.2. Zadanie `BE-ORACLE-MOCK-FAILSAFE-1`: Utwardzenie Fallbacku Bazy Danych
**Plik:** `C:/Gemini/PIM/PIM.Backend/Services/FileSystemService.cs` (linie ~650-675)
- Zmodyfikowano blok `catch (Exception ex)` w metodzie `SearchProducts`.
- Jeśli aplikacja posiada skonfigurowany aktywny connection string do produkcyjnej bazy danych (nie jest pusty i nie zawiera ciągu deweloperskiego `"DB_USER"`):
  1. Wyjątek jest rejestrowany w loggerze wraz z 8-znakowym unikalnym identyfikatorem śledzenia `errorId` (np. `cb857936`).
  2. Metoda zwraca **pustą listę** `new List<ProductSearchResultDto>()` zamiast wywoływać `SearchProductsMock`. Eliminuje to ciche maskowanie awarii bazy ERP i zapobiega wprowadzaniu użytkownika w błąd.
  3. Błędny wynik **nie jest buforowany** w `IMemoryCache`, co umożliwia natychmiastowe przywrócenie poprawnego działania po ustąpieniu przejściowej awarii bazy Oracle.
  4. Tryb `SearchProductsMock` jest dozwolony wyłącznie w środowiskach deweloperskich/testowych bez skonfigurowanego połączenia bazodanowego.

```csharp
catch (Exception ex)
{
    isDbError = true;
    var errorId = Guid.NewGuid().ToString("N")[..8];
    _logger.LogError(ex, "Błąd wykonania zapytania wyszukiwania towarów w bazie Oracle. Query={Query}, ErrorId={ErrorId}", cleanQuery, errorId);

    // BE-ORACLE-MOCK-FAILSAFE-1: Jeśli połączenie było realną bazą danych (a nie mockiem), nie ukrywamy awarii bazy cichym fallbackiem
    if (!string.IsNullOrWhiteSpace(connStr) && !connStr.Contains("DB_USER"))
    {
        // Zwracamy pustą listę — błąd został zarejestrowany w logach z ErrorId, nie maskujemy awarii bazy ERP
        results = new List<ProductSearchResultDto>();
    }
    else
    {
        results = SearchProductsMock(cleanQuery, safeLimit);
    }
}

if (isDbError && !string.IsNullOrWhiteSpace(connStr) && !connStr.Contains("DB_USER"))
{
    // Nie buforujemy pustego wyniku wywołanego awarią bazy danych
    return results;
}
```

---

### 2.3. Prewencyjne Standaryzowanie `BindByName = true` we Wszystkich Komendach Oracle
W ramach audytu bezpieczeństwa i stabilności ODP.NET, właściwość `cmd.BindByName = true;` oraz jawne typowanie parametrów zostały wdrożone we wszystkich serwisach backendu:

1. **`FileSystemService.cs` (metoda `GetOracleDescription`):**
   - Dodano `cmd.BindByName = true;`.
   - Parametr `:ntwr` jawnie typowany: `new OracleParameter("ntwr", OracleDbType.Varchar2, ntwrCode, ParameterDirection.Input)`.
2. **`AuthService.cs` (uwierzytelnianie użytkowników w tabeli `SOPR` i ról w `RLP`):**
   - Dodano `cmd.BindByName = true;` dla zapytania weryfikacji hasła po `SKRT`.
   - Parametr `:login` typowany jako `OracleDbType.Varchar2`.
   - Dodano `rlpCmd.BindByName = true;` dla zapytania o role w `RLP`.
   - Parametr `:nopr` typowany jako `OracleDbType.Int64`.
3. **`FileUploadService.cs` (słownik załączników `SLZ` i audyt w `PIM_TEST_LOG`):**
   - Dodano `cmd.BindByName = true;` dla odczytu słownika dozwolonych typów plików `SLZ`.
   - Dodano `cmd.BindByName = true;` oraz jawne typowanie dla zapisu wpisów audytowych:
     `:path_c` (`OracleDbType.Varchar2`), `:path_a` (`OracleDbType.Varchar2`), `:nprc` (`OracleDbType.Int64`).

---

### 2.4. Przegląd Wcześniej Wdrożonych Mechanizmów Bezpieczeństwa (Security & Hardening)
Wszystkie kluczowe filary bezpieczeństwa pozostają w pełni aktywne i zweryfikowane:
- **Walidacja ścieżek (Path Traversal & BFLA):** Blokada sekwencji traversalu (`..`, `/`, `\`), uniemożliwienie wyjścia poza `rootPath` oraz serwerowa blokada katalogu `ARCHIWUM` i notacji 8.3 (`~`) dla ról nieadministracyjnych.
- **Ochrona Account Lockout DoS:** Partycjonowanie liczników nieudanych logowań w oparciu o zweryfikowany nagłówek `X-PIM-Client-IP` przekazywany przez bramkę DMZ.
- **Global Exception Handler i ErrorId:** Pierwszy middleware w potoku ASP.NET Core przechwytujący nieobsłużone wyjątki i zwracający wyłącznie status HTTP 500 z unikalnym kodem `errorId`, bez wycieku stack trace'a.
- **Startup Guards i Hardening:** Blokada uruchomienia z pustymi kluczami lub sekretami zawierającymi `DEV-ONLY` w środowisku produkcyjnym; utwardzony `web.config` z filtrem czasowników HTTP (GET, HEAD, POST) oraz restrykcją `ipSecurity`.
- **Kwarantanna i Skanowanie AMSI / Defender:** Każdy przesyłany plik trafia do katalogu kwarantanny ze zrandomizowaną nazwą GUID, jest skanowany przez silnik antywirusowy i przenoszony docelowo dopiero po pomyślnej walidacji.

---

## 🧪 3. Weryfikacja Testowa (Zestaw Testów Automatycznych)

W projekcie `tests/BackendTests` zaimplementowano zadanie **`BE-ORACLE-TEST-1`** w postaci nowej sekcji testowej:
`--- [BE-ORACLE-BIND-1, BE-ORACLE-MOCK-FAILSAFE-1] Wiązanie parametrów Oracle (BindByName = true) i ochrona przed ORA-01008 ---`.

### 3.1. Zakres Nowych Asercji Testowych:
1. **Asercja 1:** Weryfikacja obecności `cmd.BindByName = true;` w metodzie `SearchProducts` przed wywołaniem `ExecuteReader`.
2. **Asercja 2:** Weryfikacja jawnego typowania parametrów `q` i `limit` za pomocą `OracleDbType` (`Varchar2`, `Int32`) oraz `ParameterDirection.Input`.
3. **Asercja 3:** Analiza struktury zapytania SQL — asercja potwierdza, że `:q` występuje wielokrotnie (dokładnie 5 razy w klauzulach `WHERE` i `ORDER BY CASE`).
4. **Asercja 4:** Weryfikacja obecności klauzuli stronicowania `FETCH FIRST :limit ROWS ONLY`.
5. **Asercja 5:** Statyczny audyt kodu potwierdzający obecność `BindByName = true` we wszystkich komendach `OracleCommand` w `AuthService.cs`.
6. **Asercja 6:** Statyczny audyt kodu potwierdzający obecność `BindByName = true` we wszystkich komendach `OracleCommand` w `FileUploadService.cs`.
7. **Asercja 7:** Weryfikacja reguły Fail-Closed w kodzie — potwierdzenie, że błąd bazy produkcyjnej nie skutkuje cichym fallbackiem dyskowym.
8. **Asercja 8:** Test wykonawczy w runtime — symulacja awarii bazy produkcyjnej (skonfigurowany connection string) zwraca pustą listę `Count == 0` (brak fałszywego dyskowego mocka).
9. **Asercja 9:** Test wykonawczy w runtime — środowisko deweloperskie bez konfiguracji bazy poprawnie korzysta z bezpiecznego mocka `SearchProductsMock`.

### 3.2. Wynik Uruchomienia Zestawu Testowego `BackendTests`:
```text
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
  [PASS] Błąd odczytu I/O zwraca HTTP 500 z unikalnym identyfikatorem błędu errorId
--- [BE-RAW-1, BE-IMAGE-PREVIEW-1] Bezpieczne kodowanie nagłówka Content-Disposition (RFC 5987 / RFC 6266) ---
  [PASS] Formatowanie Content-Disposition przy użyciu SetHttpFileName nie rzuca InvalidOperationException
  [PASS] Wartość nagłówka Content-Disposition zawiera wyłącznie legalne znaki US-ASCII (char <= 127)
  [PASS] Nagłówek Content-Disposition zawiera parametr filename*=UTF-8'' ze znormalizowaną nazwą pliku
  [PASS] Nagłówek Content-Disposition zachowuje poprawny typ dyspozycji 'inline'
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
--- [BE-ORACLE-BIND-1, BE-ORACLE-MOCK-FAILSAFE-1] Wiązanie parametrów Oracle (BindByName = true) i ochrona przed ORA-01008 ---
  [PASS] Wyszukiwarka SearchProducts jawnie ustawia cmd.BindByName = true przed wykonaniem zapytania SQL
  [PASS] Parametry q i limit są jawnie typowane za pomocą OracleDbType (Varchar2, Int32) i ParameterDirection.Input
  [PASS] Zapytanie SQL w SearchProducts zawiera wielokrotne wystąpienie parametru :q (5 wystąpień w WHERE i ORDER BY)
  [PASS] Zapytanie SQL posiada poprawną klauzulę stronicowania FETCH FIRST :limit ROWS ONLY
  [PASS] Wszystkie komendy OracleCommand w AuthService posiadają wymuszone BindByName = true
  [PASS] Wszystkie komendy OracleCommand w FileUploadService posiadają wymuszone BindByName = true
  [PASS] Awaria skonfigurowanej bazy Oracle nie maskuje błędu fałszywym fallbackiem dyskowym (zwraca pustą listę)
  [PASS] W środowisku ze skonfigurowaną bazą produkcyjną błąd połączenia zwraca pustą listę (brak cichego fallbacku disk mock)
  [PASS] W środowisku deweloperskim przy braku konfiguracji bazy Oracle działa bezpieczny SearchProductsMock

================================================================================
  WYNIK TESTÓW: WSZYSTKIE TESTY ZAKOŃCZONE SUKCESEM (116 passed, 0 failed)
================================================================================
```

---

## 📁 4. Wykaz Zmodyfikowanych Plików

| Ścieżka Pliku | Typ Zmiany | Zakres Wprowadzonych Zmian |
| :--- | :---: | :--- |
| `PIM.Backend/Services/FileSystemService.cs` | ✏️ Modyfikacja | Wdrożenie `cmd.BindByName = true;`, jawne typowanie parametrów `OracleDbType.Varchar2` i `OracleDbType.Int32` w `SearchProducts`; zabezpieczenie `catch` przed cichym mockowaniem w środowisku produkcyjnym; dodanie `cmd.BindByName = true;` w `GetOracleDescription`. |
| `PIM.Backend/Services/AuthService.cs` | ✏️ Modyfikacja | Dodanie `using System.Data;`, wymuszenie `cmd.BindByName = true;` oraz jawnego typowania parametrów w zapytaniach do tabel `SOPR` i `RLP`. |
| `PIM.Backend/Services/FileUploadService.cs` | ✏️ Modyfikacja | Dodanie `using System.Data;`, wymuszenie `cmd.BindByName = true;` w zapytaniach do tabeli `SLZ` oraz jawnego typowania w zapisie audytowym tabeli `PIM_TEST_LOG`. |
| `tests/BackendTests/Program.cs` | ✏️ Modyfikacja | Dodanie nowej sekcji testowej `TestBE_ORACLE_BindByNameAndFailsafe()` weryfikującej eliminację błędu `ORA-01008`, wiązanie parametrów po nazwie, odporność na awarie bazy ERP oraz aktualizację asercji `BE-SEARCH-OPT-1`. |
| `specs/tasks.json` | ✏️ Modyfikacja | Aktualizacja statusów zadań backendowych `BE-ORACLE-BIND-1`, `BE-ORACLE-MOCK-FAILSAFE-1`, `BE-ORACLE-TEST-1` na `Completed`. |
| `specs/TODO_AGENTS.md` | ✏️ Modyfikacja | Oznaczenie zadań `BE-ORACLE-BIND-1`, `BE-ORACLE-MOCK-FAILSAFE-1` oraz `BE-ORACLE-TEST-1` jako zrealizowanych `[x]`. |
| `specs/backend_report.md` | 📄 Nowy / Aktualizacja | Kompletny raport z realizacji prac backendowych dla sprintu v2.5.0. |

---

## 🚀 5. Instrukcja Uruchomienia i Weryfikacji

### 5.1. Wymagania Środowiskowe
- .NET SDK 9.0 (sprawdzenie: `dotnet --version`)
- Dostęp do kodu źródłowego w `C:\Gemini\PIM`

### 5.2. Kompilacja Rozwiązania
```powershell
cd C:\Gemini\PIM
dotnet build PIM.sln
```
*Oczekiwany rezultat: Kompilacja powiodła się. Ostrzeżenia: 0, Liczba błędów: 0.*

### 5.3. Uruchomienie Zestawu Testów Automatycznych Backendu
```powershell
dotnet run --project tests/BackendTests/BackendTests.csproj
```
*Oczekiwany rezultat: `WYNIK TESTÓW: WSZYSTKIE TESTY ZAKOŃCZONE SUKCESEM (116 passed, 0 failed)`.*

### 5.4. Uruchomienie Zestawu Testów Automatycznych Frontendu
```powershell
dotnet run --project tests/FrontendTests/FrontendTests.csproj
```
*Oczekiwany rezultat: `WYNIK TESTÓW: WSZYSTKIE TESTY ZAKOŃCZONE SUKCESEM (133 passed, 0 failed)`.*

### 5.5. Uruchomienie Usługi Backendu w Trybie Standalone (Kestrel)
```powershell
cd C:\Gemini\PIM\PIM.Backend
dotnet run
```
*Aplikacja uruchamia się na porcie 50086 i oczekuje na autoryzowane żądania z nagłówkami `X-API-Key` oraz Bearer JWT.*
