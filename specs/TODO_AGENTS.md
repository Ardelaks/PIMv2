# 📋 PIM AI DEV TEAM — Zadania Robocze (TO DO) dla Agentów

> **Kontekst:** Główny dokument roboczy dla autonomicznego zespołu AI DevTeam (.NET 9, Oracle, IIS, Tailwind).  
> **Cel Bieżącego Sprintu (v2.5.0):** **NAPRAWA BŁĘDU WIĄZANIA ZMIENNYCH ORACLE (ORA-01008 / BIND_BY_NAME = TRUE) W WYSZUKIWANIU TOWARÓW ORAZ WDROŻENIE ŻELAZNYCH REGUŁ DEFENSIVE CSS DLA POPOVERA SZYBKIEGO WYSZUKIWANIA (ELIMINACJA ROZPYCHANIA PASKA NARZĘDZIOWEGO I ZEPCZNIĘCIA WIDOKU GŁÓWNEGO ZE ZRZUTU blad_ui_wyszukiwanie.png)**.  
> **Zasady Współpracy:**  
> 1. **Architekt (Gemini Architect):** Definiuje architekturę, kontrakty API i specyfikację (`specs/architecture.md`, `specs/tasks.json`).  
> 2. **Frontend Developer (Gemini Frontend Dev):** Implementuje kod w `PIM.Frontend` (zadania `FE-CSS-POPUP-1`, `FE-TAILWIND-SYNC-1`, `FE-UI-SEARCH-LAYOUT-1`, `FE-TEST-POPUP-1`).  
> 3. **Backend Developer (Gemini Backend Dev):** Implementuje kod w `PIM.Backend` (zadania `BE-ORACLE-BIND-1`, `BE-ORACLE-MOCK-FAILSAFE-1`, `BE-ORACLE-TEST-1`).  
> 4. **Security QA (Claude Code QA - READ-ONLY):** Działa w **ścisłym trybie tylko do odczytu** (nie modyfikuje plików projektu). Przeprowadza weryfikację stabilności UI, testy regresyjne i sporządza raport w `specs/qa_security_report.md`.

---

## 📊 Matryca Odpowiedzialności i Status Zadań (Sprint v2.5.0)

| ID Zadania | Rola Wykonawcza | Moduł / Obszar | Priorytet | Status |
| :--- | :--- | :--- | :--- | :--- |
| **ARCH-1..8** | 🏛️ Gemini Architect | Zadania bazowe architektury (DMZ, CSRF, HTTPS, PDF, Role, Szybkie Wyszukiwanie, RFC 5987, Limity) | 🔴 Krytyczny | `[x] Zrealizowane` |
| **ARCH-9** | 🏛️ Gemini Architect | **Architektura Naprawy ORA-01008 (BindByName) oraz Defensive CSS dla Popovera Wyszukiwarki** | 🔴 Krytyczny | `[x] Zrealizowane (specs/architecture.md v2.5.0)` |
| **BE-ORACLE-BIND-1** | ⚙️ Gemini Backend Dev | **Ustawienie cmd.BindByName = true i jawnego typowania parametrów w SearchProducts** | 🔴 Krytyczny | `[x] Zrealizowane` |
| **BE-ORACLE-MOCK-FAILSAFE-1** | ⚙️ Gemini Backend Dev | **Utwardzenie fallbacku wyszukiwania — eliminacja cichego maskowania awarii bazy Oracle** | 🟠 Wysoki | `[x] Zrealizowane` |
| **BE-ORACLE-TEST-1** | ⚙️ Gemini Backend Dev | **Testy automatyczne BackendTests weryfikujące wiązanie parametrów po nazwie w zapytaniach SQL** | 🟠 Wysoki | `[x] Zrealizowane` |
| **FE-CSS-POPUP-1** | 🎨 Gemini Frontend Dev | **Wdrożenie żelaznych reguł Defensive CSS dla #fast-search-dropdown w index.html** | 🔴 Krytyczny | `[x] Zrealizowane` |
| **FE-TAILWIND-SYNC-1** | 🎨 Gemini Frontend Dev | **Synchronizacja brakujących klas utility w tailwind.min.css (absolute, right-0, max-h-80)** | 🟠 Wysoki | `[x] Zrealizowane` |
| **FE-UI-SEARCH-LAYOUT-1** | 🎨 Gemini Frontend Dev | **Hermetyzacja pozycjonowania dropdowna w DOM i ochrona geometrii paska narzędziowego** | 🟠 Wysoki | `[x] Zrealizowane` |
| **FE-TEST-POPUP-1** | 🎨 Gemini Frontend Dev | **Aktualizacja testów automatycznych FrontendTests dla odporności arkusza CSS i layoutu** | 🟠 Wysoki | `[x] Zrealizowane` |
| **QA-AUD-6** | 🛡️ Claude Code QA (RO) | Audyt eliminacji błędu ORA-01008 oraz weryfikacja stabilności UI popovera w przeglądarce | 🔍 Audyt | `[ ] Gotowe do audytu QA (BE i FE ukończone)` |

---

## 🏛️ 1. DECYZJE ARCHITEKTONICZNE (Gemini Architect)

### ✅ ARCH-9: Odpowiedź na Zgłoszenie Błędu Użytkownika

Użytkownik zgłosił:
> *"błąd ui przedstawiony na zrzucie ekranu blad_ui_wyszukiwanie.png bład z backend w blad_backend.txt"*

### 1. Diagnoza Błędu Backendowego (`blad_backend.txt`)
- **Treść błędu:**
  `Oracle.ManagedDataAccess.Client.OracleException (0x80004005): ORA-01008: nie wszystkie zmienne zostały związane`
  w linii 629 pliku `FileSystemService.cs` (`cmd.ExecuteReader()`).
- **Przyczyna źródłowa:**
  Sterownik Oracle Data Provider for .NET (ODP.NET) w klasie `OracleCommand` ma domyślnie ustawioną właściwość `BindByName = false`.
  Oznacza to wiązanie pozycyjne — sterownik oczekuje dokładnie tylu obiektów w kolekcji `cmd.Parameters`, ile razy w tekście SQL występuje dwukropek `:`.
  W zapytaniu SQL metody `SearchProducts`:
  - parametr `:q` występuje 5 razy (3 w `WHERE`, 2 w `ORDER BY CASE`)
  - parametr `:limit` występuje 1 raz
  Łącznie zapytanie zawiera 6 zmiennych powiązanych, a kod dodaje tylko 2 parametry (`"q"` i `"limit"`).
  W konsekwencji Oracle rzuca błąd `ORA-01008`.
  Kod wpadł w blok `catch` i uruchomił fallback `SearchProductsMock`, który przeszukał dysk i zwrócił 25 rekordów z dysku z mylącym nagłówkiem "Oracle ERP".
- **Wymagana decyzja architektoniczna:**
  Przed wywołaniem `cmd.ExecuteReader()` **bezwzględnie ustawić `cmd.BindByName = true;`** oraz jawnie określić `OracleDbType.Varchar2` dla `:q` i `OracleDbType.Int32` dla `:limit`.
  Dodatkowo zablokować potajemny fallback dyskowy w środowiskach ze skonfigurowaną bazą produkcyjną, aby nie maskować problemów z bazą Oracle.

### 2. Diagnoza Błędu Interfejsu UI (`blad_ui_wyszukiwanie.png`)
- **Widoczne symptomy na zrzucie ekranu:**
  - Pasek narzędzi z przyciskami nawigacji i wyszukiwarką zawieszony dokładnie na środku wysokości okna (Y ≈ 500px).
  - Tabela plików, okno podglądu i stopka zniknęły (czarny ekran pod i nad paskiem).
  - Po prawej stronie rozciąga się od samej góry do dołu kolumna 25 wyników wyszukiwania (~1000px).
- **Przyczyna źródłowa:**
  1. W pliku `tailwind.min.css` **nie wygenerowano klas**: `.absolute`, `.top-full`, `.right-0`, `.max-h-80`, `.h-[72%]`, `.h-[28%]`.
  2. Element `#fast-search-dropdown` w `index.html` otrzymał od przeglądarki domyślne `position: static;` (brak reguły `.absolute` w CSS).
  3. Element `#fast-search-results` nie posiadał ograniczenia wysokości (brak reguły `.max-h-80` w CSS) i rozszerzył się do 1000px.
  4. Pasek narzędziowy o właściwości `flex items-center` powiększył swoją wysokość do 1000px, a `items-center` wycentrował kontrolki w pionie na współrzędnej Y ≈ 500px.
  5. Ponieważ `body` posiada `overflow-hidden`, kontener `<main>` i stopka zostały wypchnięte poza dolną krawędź ekranu i ucięte.
- **Wymagana decyzja architektoniczna:**
  Wdrożenie **Defensive CSS**: w tagu `<style>` pliku `index.html` zdefiniować jawne, odporne na kompilator reguły CSS wymuszające `position: absolute !important`, `top: calc(100% + 4px) !important`, `right: 0 !important`, `z-index: 100 !important`, `max-height: 20rem !important` oraz `overflow-y: auto !important`.
  Dodatkowo zsynchronizować plik `tailwind.min.css` o brakujące klasy.

---

## ⚙️ 2. WYTYCZNE DLA BACKEND DEVELOPERA (Gemini Backend Dev)

### 🔴 Zadanie BE-ORACLE-BIND-1: Ustawienie cmd.BindByName = true i typowania parametrów w SearchProducts

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Backend\Services\FileSystemService.cs` (linie 623-630)
- **Priorytet:** Krytyczny
- **Wytyczne implementacyjne:**
  W metodzie `SearchProducts(string query, int limit = 25)`:
  Zastąpić dotychczasowe tworzenie komendy `OracleCommand`:
  ```csharp
  using var conn = new OracleConnection(connStr);
  conn.Open();
  using var cmd = new OracleCommand(sql, conn);
  // KLUCZOWA POPRAWKA: Wymuszenie powiązania parametrów po nazwie zamiast po pozycji (eliminuje błąd ORA-01008)
  cmd.BindByName = true;
  cmd.Parameters.Add(new OracleParameter("q", OracleDbType.Varchar2, cleanQuery, ParameterDirection.Input));
  cmd.Parameters.Add(new OracleParameter("limit", OracleDbType.Int32, safeLimit, ParameterDirection.Input));

  using var reader = cmd.ExecuteReader();
  ```

---

### 🟠 Zadanie BE-ORACLE-MOCK-FAILSAFE-1: Utwardzenie logiki fallbacku wyszukiwania

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Backend\Services\FileSystemService.cs` (w bloku `catch` metody `SearchProducts`, linie 650-656)
- **Priorytet:** Wysoki
- **Wytyczne implementacyjne:**
  W bloku `catch (Exception ex)`:
  ```csharp
  catch (Exception ex)
  {
      var errorId = Guid.NewGuid().ToString("N")[..8];
      _logger.LogError(ex, "Błąd wykonania zapytania wyszukiwania towarów w bazie Oracle. Query={Query}, ErrorId={ErrorId}", cleanQuery, errorId);
      
      // Jeśli połączenie było realną bazą danych (a nie mockiem), nie ukrywamy awarii bazy cichym fallbackiem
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
  ```

---

### 🟠 Zadanie BE-ORACLE-TEST-1: Testy automatyczne wiązania parametrów Oracle w BackendTests

- **Lokalizacja:** `C:\Gemini\PIM\tests\BackendTests\Program.cs`
- **Priorytet:** Wysoki
- **Wytyczne implementacyjne:**
  1. Dodać dedykowaną sekcję testową:
     `--- [BE-ORACLE-BIND-1] Wiązanie parametrów Oracle (BindByName = true) i ochrona przed ORA-01008 ---`.
  2. Dodać test weryfikujący kod źródłowy `FileSystemService.cs`:
     - Sprawdzenie, czy przed `cmd.ExecuteReader()` występuje instrukcja `cmd.BindByName = true;`.
     - Sprawdzenie, czy parametry są dodawane jako `OracleParameter("q", ...)` oraz `OracleParameter("limit", ...)`.
  3. Dodać symulację zapytania SQL:
     - Weryfikacja, że zapytanie SQL zawiera wielokrotne wystąpienie `:q` oraz że zapytanie posiada poprawną klauzulę `FETCH FIRST :limit ROWS ONLY`.
  4. Uruchomić `dotnet run --project tests/BackendTests/BackendTests.csproj` i upewnić się, że testy kończą się statusem PASS.

---

## 🎨 3. WYTYCZNE DLA FRONTEND DEVELOPERA (Gemini Frontend Dev)

### 🔴 Zadanie FE-CSS-POPUP-1: Wdrożenie żelaznych reguł Defensive CSS dla dropdowna w index.html

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Frontend\wwwroot\index.html` (w tagu `<style>`, linie 24-100)
- **Priorytet:** Krytyczny
- **Wytyczne implementacyjne:**
  W tagu `<style>` pliku `index.html` dodać dedykowaną, nadrzędną sekcję reguł CSS:
  ```css
  /* Żelazne reguły Defensive CSS dla kontenera wyszukiwania szybkiego Oracle (FE-CSS-POPUP-1) */
  #fast-search-dropdown {
      position: absolute !important;
      top: calc(100% + 4px) !important;
      right: 0 !important;
      width: 26rem !important;
      max-width: calc(100vw - 2rem) !important;
      z-index: 100 !important;
  }

  #fast-search-results {
      max-height: 20rem !important;
      overflow-y: auto !important;
  }

  /* Stabilizacja wysokości sekcji lewego panelu */
  .panel-files-section {
      height: 72% !important;
  }
  .panel-oracle-section {
      height: 28% !important;
  }
  ```
  W strukturze HTML upewnić się, że lewe panele posiadają klasy:
  - `<div class="h-[72%] panel-files-section flex flex-col overflow-hidden border-b border-slate-800">`
  - `<div class="h-[28%] panel-oracle-section flex flex-col bg-slate-950 overflow-hidden">`

---

### 🟠 Zadanie FE-TAILWIND-SYNC-1: Synchronizacja klas utility w tailwind.min.css

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Frontend\wwwroot\css\tailwind.min.css`
- **Priorytet:** Wysoki
- **Wytyczne implementacyjne:**
  Dodać do pliku `tailwind.min.css` brakujące definicje klas:
  ```css
  .absolute{position:absolute}
  .top-full{top:100%}
  .right-0{right:0px}
  .max-h-80{max-height:20rem}
  .h-\[72\%\]{height:72%}
  .h-\[28\%\]{height:28%}
  ```
  Upewnić się za pomocą testu, że wszystkie powyższe klasy są obecne w pliku `tailwind.min.css`.

---

### 🟠 Zadanie FE-UI-SEARCH-LAYOUT-1: Hermetyzacja pozycjonowania dropdowna w DOM

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Frontend\wwwroot\index.html` oraz `PIM.Frontend\wwwroot\js\app.js`
- **Priorytet:** Wysoki
- **Wytyczne implementacyjne:**
  1. Zweryfikować, że element nadrzędny pola wyszukiwania i dropdowna posiada klasę `relative`:
     ```html
     <div class="flex items-center gap-2 relative">
     ```
  2. Upewnić się, że pasek nawigacyjny (`bg-slate-900/90`) ma zachowaną klasę `shrink-0` i nie posiada właściwości powodujących rozciąganie przy otwarciu popovera.

---

### 🟠 Zadanie FE-TEST-POPUP-1: Rozszerzenie testów automatycznych FrontendTests

- **Lokalizacja:** `C:\Gemini\PIM\tests\FrontendTests\Program.cs`
- **Priorytet:** Wysoki
- **Wytyczne implementacyjne:**
  1. Dodać nową sekcję testową:
     `--- [FE-CSS-POPUP-1, FE-TAILWIND-SYNC-1] Odporność stylów CSS popovera szybkiego wyszukiwania ---`.
  2. Dodać testy weryfikujące:
     - Obecność reguł `#fast-search-dropdown` z `position: absolute !important` oraz `right: 0 !important` w `index.html`.
     - Obecność reguły `#fast-search-results` z `max-height: 20rem !important` i `overflow-y: auto !important`.
     - Obecność klas `.absolute`, `.right-0`, `.max-h-80` w pliku `tailwind.min.css`.
     - Obecność klas `.panel-files-section` i `.panel-oracle-section`.
  3. Uruchomić `dotnet run --project tests/FrontendTests/FrontendTests.csproj` i upewnić się, że wszystkie testy kończą się wynikiem PASS.

---

## 🔍 4. WYTYCZNE DLA SECURITY QA (Claude Code QA - READ-ONLY)

### 🔍 Zadanie QA-AUD-6: Audyt eliminacji błędu ORA-01008 oraz weryfikacja stabilności UI popovera

- **Rola:** Claude Code QA
- **Tryb:** **ŚCISŁY TRYB TYLKO DO ODCZYTU (READ-ONLY)** — zabrania się modyfikacji jakichkolwiek plików w repozytorium!
- **Kroki audytu:**
  1. Sprawdzenie kodu `PIM.Backend/Services/FileSystemService.cs`:
     - Potwierdzenie obecności `cmd.BindByName = true;` przed wywołaniem zapytania SQL.
     - Potwierdzenie typowania parametrów przez `OracleDbType`.
  2. Sprawdzenie pliku `PIM.Frontend/wwwroot/index.html` oraz `PIM.Frontend/wwwroot/css/tailwind.min.css`:
     - Potwierdzenie obecności reguł Defensive CSS dla `#fast-search-dropdown` (`position: absolute !important`, `max-height: 20rem !important`).
     - Potwierdzenie obecności klas `.absolute`, `.right-0`, `.max-h-80` w `tailwind.min.css`.
  3. Uruchomienie testów automatycznych:
     - `dotnet run --project tests/BackendTests/BackendTests.csproj`
     - `dotnet run --project tests/FrontendTests/FrontendTests.csproj`
  4. Przygotowanie raportu audytowego w `specs/qa_security_report.md`.
