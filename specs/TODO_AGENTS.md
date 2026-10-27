# 📋 PIM AI DEV TEAM — Zadania Robocze (TO DO) dla Agentów

> **Kontekst:** Główny dokument roboczy dla autonomicznego zespołu AI DevTeam (.NET 9, Oracle, IIS, Tailwind).  
> **Cel Bieżącego Sprintu (v2.6.0):** **ROZDZIELENIE WYSZUKIWANIA NA DWA OSOBNE OKNA (WYSZUKIWANIE W BAZIE ORACLE ERP POD KLAWISZEM / I PRZYCISKIEM BAZY DANYCH ORAZ DRUGIE OKNO Z KLASYCZNYM WYSZUKIWANIEM PLIKÓW NA DYSKU SMB) ORAZ NAPRAWA BŁĘDU NAWIGACJI I ODBLOKOWANIE PRZYCISKU 'W GÓRĘ' PRZY WEJŚCIU W TOWAR BEZ FOLDERU NA DYSKU Z INTELIGENTNYM PRZEKIEROWANIEM DO FOLDERU PRODUCENTA**.  
> **Zasady Współpracy:**  
> 1. **Architekt (Gemini Architect):** Definiuje architekturę, kontrakty API i specyfikację (`specs/architecture.md`, `specs/tasks.json`, `specs/TODO_AGENTS.md`).  
> 2. **Backend Developer (Gemini Backend Dev):** Implementuje kod w `PIM.Backend` (zadania `BE-NAV-PARENT-1`, `BE-PROD-PRODUCERPATH-1`, `BE-TEST-NAV-1`).  
> 3. **Frontend Developer (Gemini Frontend Dev):** Implementuje kod w `PIM.Frontend` (zadania `FE-UI-DUAL-SEARCH-1`, `FE-NAV-FAILSAFE-1`, `FE-UI-HOME-BTN-1`, `FE-PROD-FALLBACK-1`, `FE-KEYBINDINGS-1`, `FE-TEST-DUAL-SEARCH-1`).  
> 4. **Security QA (Claude Code QA - READ-ONLY):** Działa w **ścisłym trybie tylko do odczytu** (nie modyfikuje plików projektu). Przeprowadza weryfikację stabilności UI, testy regresyjne i sporządza raport w `specs/qa_security_report.md`.

---

## 📊 Matryca Odpowiedzialności i Status Zadań (Sprint v2.6.0)

| ID Zadania | Rola Wykonawcza | Moduł / Obszar | Priorytet | Status |
| :--- | :--- | :--- | :--- | :--- |
| **ARCH-1..9** | 🏛️ Gemini Architect | Zadania bazowe architektury (DMZ, CSRF, HTTPS, PDF, Role, Szybkie Wyszukiwanie, ORA-01008, Defensive CSS) | 🔴 Krytyczny | `[x] Zrealizowane` |
| **ARCH-10** | 🏛️ Gemini Architect | **Architektura Dwóch Okien Wyszukiwania oraz Fail-Safe Navigation dla Brakujących Folderów** | 🔴 Krytyczny | `[x] Zrealizowane (specs/architecture.md v2.6.0)` |
| **BE-NAV-PARENT-1** | ⚙️ Gemini Backend Dev | **Gwarancja obliczania ParentPath i RelativeParentPath dla ścieżek nieistniejących/pustych w GetDirectoryContents** | 🔴 Krytyczny | `[ ] Do wykonania (Pending)` |
| **BE-PROD-PRODUCERPATH-1** | ⚙️ Gemini Backend Dev | **Rozszerzenie ProductSearchResultDto i ResolveProductFolderPath o ProducerPath** | 🟠 Wysoki | `[ ] Do wykonania (Pending)` |
| **BE-TEST-NAV-1** | ⚙️ Gemini Backend Dev | **Rozbudowa BackendTests o weryfikację ParentPath dla brakujących folderów i ProducerPath** | 🟠 Wysoki | `[ ] Do wykonania (Pending)` |
| **FE-UI-DUAL-SEARCH-1** | 🎨 Gemini Frontend Dev | **Rozdzielenie paska narzędziowego na dwa osobne okna: Oracle ERP (skrót /) vs Pliki SMB (checkbox podfoldery)** | 🔴 Krytyczny | `[ ] Do wykonania (Pending)` |
| **FE-NAV-FAILSAFE-1** | 🎨 Gemini Frontend Dev | **Odporna nawigacja w górę (Fail-Safe Navigation) w app.js i odblokowanie przycisku 'W górę'** | 🔴 Krytyczny | `[ ] Do wykonania (Pending)` |
| **FE-UI-HOME-BTN-1** | 🎨 Gemini Frontend Dev | **Dodanie dedykowanego przycisku powrotu do katalogu głównego (btn-home) w pasku narzędziowym** | 🟠 Wysoki | `[ ] Do wykonania (Pending)` |
| **FE-PROD-FALLBACK-1** | 🎨 Gemini Frontend Dev | **Inteligentny fallback po wyborze towaru z bazy Oracle bez folderu (otwarcie folderu producenta + toast informacyjny)** | 🟠 Wysoki | `[ ] Do wykonania (Pending)` |
| **FE-KEYBINDINGS-1** | 🎨 Gemini Frontend Dev | **Obsługa skrótów klawiaturowych (klawisz / dla Oracle ERP, ESC, Backspace/ArrowLeft w górę)** | 🟡 Średni | `[ ] Do wykonania (Pending)` |
| **FE-TEST-DUAL-SEARCH-1** | 🎨 Gemini Frontend Dev | **Rozbudowa FrontendTests o asercje dwóch okien wyszukiwania, przycisku Home i niezawodności nawigacji** | 🟠 Wysoki | `[ ] Do wykonania (Pending)` |
| **QA-AUD-7** | 🛡️ Claude Code QA (RO) | Audyt eliminacji uwięzienia w pustym folderze, spójności dwóch okien wyszukiwania i stabilności layoutu | 🔍 Audyt | `[ ] Oczekuje na wdrożenie BE i FE` |

---

## 🏛️ 1. DECYZJE ARCHITEKTONICZNE (Gemini Architect)

### ✅ ARCH-10: Odpowiedź na Zgłoszenie Użytkownika

Użytkownik zgłosił:
> *"błąd w wyszukiwaniu. po wejściu w towar, którego nie ma w strukturze folderu nie jesteśmy w stanie cofnąć się do pełnej struktury folderów- nie dział przycisk w górę. Możemy podzielić wyszukiwanie na dwa osobne okna wyszukiwanie pod przyciskiem / w oracle jako zapytanie do bazy danych oraz drugie okno obok z wyszukiwaniem klasycznym w plikach?"*

### 1. Diagnoza Błędu Nawigacji (Zablokowanie przycisku "W górę" i uwięzienie w folderze)
* **Przyczyna w kodzie Backendu (`FileSystemService.cs` linia 208-219):**
  W metodzie `GetDirectoryContents(requestedPath, user)`:
  Gdy użytkownik zażąda ścieżki, która nie istnieje fizycznie na dysku (`!Directory.Exists(currentPath)`), backend zwraca:
  ```csharp
  return new DirectoryListResult(
      CurrentPath: relCurrent,
      RelativePath: relCurrent,
      ParentPath: null,         // <--- BŁĄD! Zwracanie null uniemożliwia nawigację w górę!
      RelativeParentPath: null,
      ...
  );
  ```
* **Przyczyna w kodzie Frontendu (`app.js`):**
  1. `loadDirectory`: gdy `!currentDirectoryData.parentPath`, kod ustawia:
     `btnUp.disabled = true; btnUp.classList.add('opacity-50', 'cursor-not-allowed');`
  2. `navigateUp`: funkcja sprawdza `if (currentDirectoryData && currentDirectoryData.parentPath)` — gdy `parentPath` to `null`, funkcja natychmiast wychodzi, nie podejmując żadnej akcji!
  3. Wybór towaru z Oracle: przy `folderExists === false` skrypt ładował ścieżkę do nieistniejącego folderu produktu zamiast otworzyć katalog producenta lub zasygnalizować brak folderu.
* **Rozwiązanie Architektoniczne:**
  - **Backend:** ZAWSZE wylicza `ParentPath` oraz `RelativeParentPath` w odniesieniu do `rootPath` (obcinając ostatni segment ścieżki). Dla ścieżek pierwszego poziomu rodzicem jest katalog główny `\`. Wartość `null` jest dopuszczalna **wyłącznie dla samego roota**!
  - **Frontend:**
    - Przycisk `btnUp` jest aktywny dla każdej ścieżki innej niż root (`\`).
    - W `navigateUp()`: w przypadku braku `parentPath` z API działa kliencki algorytm odzyskiwania (obcięcie segmentu ze stringa ścieżki).
    - Dodanie dedykowanego przycisku `btn-home` (`[⌂ Główny]`), który zawsze jednym kliknięciem przywraca katalog główny `\`.
    - Po wybraniu z bazy Oracle towaru bez folderu (`folderExists === false`), aplikacja otwiera katalog producenta (`prod.producerPath`) i wyświetla przyjazny toast informacyjny.

---

### 2. Architektura Podziału na Dwa Osobne Okna Wyszukiwania

Dotychczasowe pojedyncze pole wyszukiwania łączyło dwa różne światy (live search bazy Oracle z filtrowaniem dyskowym), wprowadzając zamieszanie u użytkowników. Nowa architektura wprowadza **pełną separację kontrolek i przepływów danych**:

1. **Okno 1: Dedykowane Wyszukiwanie Towarów w Bazie Oracle ERP (`#oracle-search-input`):**
   - **Wyróżnik wizualny:** Ikona bazy danych `fa-database`, obramowanie i akcenty w kolorze bursztynowym (`border-amber-600/50`, `text-amber-400`), badge ze skrótem klawiszowym `/`.
   - **Placeholder:** `"Oracle ERP (towar, kod, /)..."`.
   - **Skrót klawiszowy:** Naciśnięcie klawisza `/` (slash) w dowolnym miejscu aplikacji poza polami tekstowymi natychmiast przenosi kursor/fokus do tego pola.
   - **Zachowanie:**
     - Zapytanie live search: `GET /api/fs/products/search?q={query}&limit=25` (z debounce 300ms przy długości frazy >= 2 znaki).
     - Wyniki wyświetlane w dedykowanym popoverze `#oracle-search-dropdown` z metadanymi: NTWR, Nazwa towaru, Producent, Badge statusu (`Na dysku` / `Brak folderu`).
     - Wybranie towaru: jeśli istnieje na dysku -> wejście do folderu towaru; jeśli nie istnieje -> przejście do folderu producenta + toast informacyjny.
     - **Nie wpływa na lokalną listę plików ani nie uruchamia wyszukiwania dyskowego.**

2. **Okno 2: Klasyczne Wyszukiwanie w Plikach na Dysku SMB (`#file-search-input`):**
   - **Wyróżnik wizualny:** Ikona lupy/folderu `fa-magnifying-glass`, obramowanie neutralne/błękitne (`focus-within:border-blue-500`, `text-blue-400`), badge `ESC`.
   - **Placeholder:** `"Szukaj plików na dysku..."`.
   - **Kontrolka powiązana:** Checkbox `#chk-subfolders` (`[x] W podfolderach`).
   - **Zachowanie:**
     - Gdy "W podfolderach" jest **odznaczone**: natychmiastowy filtr lokalny (in-memory) listy plików i folderów w bieżącym katalogu.
     - Gdy "W podfolderach" jest **zaznaczone**: po wciśnięciu `Enter` lub kliknięciu ikony lupy następuje odpytanie backendu `GET /api/fs/search?path={currentPath}&query={query}&limit=500`.
     - **Nie otwiera dropdowna bazy Oracle ERP.**

---

## ⚙️ 2. WYTYCZNE DLA BACKEND DEVELOPERA (Gemini Backend Dev)

### 🔴 Zadanie BE-NAV-PARENT-1: Gwarancja obliczania ParentPath i RelativeParentPath dla ścieżek nieistniejących/pustych

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Backend\Services\FileSystemService.cs` (linie 205-225)
- **Priorytet:** Krytyczny
- **Wytyczne implementacyjne:**
  Zastąpić dotychczasowy blok obsługi `!Directory.Exists(currentPath)` w metodzie `GetDirectoryContents`:

  ```csharp
  // BE-NAV-PARENT-1: Gwarancja obliczania ParentPath dla ścieżek nieistniejących lub pustych
  if (!Directory.Exists(currentPath))
  {
      string? parentPath = null;
      string? relParent = null;

      if (!string.Equals(currentPath.TrimEnd('\\', '/'), rootPath.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
      {
          var parentDir = Directory.GetParent(currentPath)?.FullName ?? rootPath;
          if (!parentDir.StartsWith(rootPath, StringComparison.OrdinalIgnoreCase))
          {
              parentDir = rootPath;
          }
          parentPath = parentDir;
          relParent = FormatRelativePath(parentPath, rootPath);
      }

      return new DirectoryListResult(
          CurrentPath: relCurrent,
          RelativePath: relCurrent,
          ParentPath: relParent,          // ZAWSZE zwracamy relatywną ścieżkę do katalogu nadrzędnego!
          RelativeParentPath: relParent,  // ZAWSZE zwracamy relatywną ścieżkę do katalogu nadrzędnego!
          Items: new List<FileItemDto>(),
          TotalFiles: 0,
          TotalDirectories: 0,
          TotalSizeFormatted: "0 B (Brak zawartości lub folder nie istnieje)"
      );
  }
  ```

---

### 🟠 Zadanie BE-PROD-PRODUCERPATH-1: Rozszerzenie ProductSearchResultDto i ResolveProductFolderPath o ProducerPath

- **Lokalizacja:** 
  1. `C:\Gemini\PIM\PIM.Backend\Models\FileSystemModels.cs` (linie 51-61)
  2. `C:\Gemini\PIM\PIM.Backend\Services\FileSystemService.cs` (linie 640-730)
- **Priorytet:** Wysoki
- **Wytyczne implementacyjne:**
  1. W `FileSystemModels.cs`:
     ```csharp
     public record ProductSearchResultDto(
         string Ntwr,
         string Name,
         string Producer,
         string IndexCode,
         string RelativePath,
         bool FolderExists,
         string ProducerPath = "" // BE-PROD-PRODUCERPATH-1: Relatywna ścieżka do katalogu producenta
     )
     {
         public string Path => RelativePath;
     }
     ```
  2. W `FileSystemService.cs` w sygnaturze i ciele metody `ResolveProductFolderPath`:
     Zwracać krotkę `(string relativePath, bool exists, string producerPath)`.
     Dla znanego producenta `producerPath` to `FormatRelativePath(prodFolder, rootPath)` (np. `\1033_THERMOHAUSER`).
  3. Zaktualizować tworzenie obiektów `ProductSearchResultDto` w `SearchProducts` oraz `SearchProductsMock` z przekazaniem `ProducerPath: producerPath`.

---

### 🟠 Zadanie BE-TEST-NAV-1: Rozbudowa BackendTests o asercje ParentPath i ProducerPath

- **Lokalizacja:** `C:\Gemini\PIM\tests\BackendTests\Program.cs`
- **Priorytet:** Wysoki
- **Wytyczne implementacyjne:**
  Dodać dedykowaną sekcję testową:
  `--- [BE-NAV-PARENT-1, BE-PROD-PRODUCERPATH-1] Gwarancja nawigacji ParentPath i ProducerPath ---`
  1. Asercja: `GetDirectoryContents(@"\PRODUCENT_TEST\NIEISTNIEJACY_FOLDER")` zwraca `ParentPath != null` oraz `RelativeParentPath != null`.
  2. Asercja: Dla katalogu nieistniejącego pierwszego poziomu `GetDirectoryContents(@"\NIEISTNIEJACY_PRODUCENT")` pole `ParentPath` wynosi `"\\"`.
  3. Asercja: `ProductSearchResultDto` posiada wypełnione pole `ProducerPath`.
  4. Uruchomienie `dotnet run --project tests/BackendTests` musi zakończyć się statusem powodzenia (wszystkie testy PASS).

---

## 🎨 3. WYTYCZNE DLA FRONTEND DEVELOPERA (Gemini Frontend Dev)

### 🔴 Zadanie FE-UI-DUAL-SEARCH-1: Rozdzielenie paska narzędziowego na dwa osobne okna wyszukiwania

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Frontend\wwwroot\index.html` oraz `PIM.Frontend/wwwroot/js/app.js`
- **Priorytet:** Krytyczny
- **Wytyczne implementacyjne:**
  1. W `index.html` zastąpić dotychczasowy pojedynczy kontener wyszukiwarki dwoma odrębnymi oknami:
     - **Okno 1 (Oracle ERP):**
       Kontener z inputem `#oracle-search-input` (placeholder: `"Oracle ERP (towar, kod, /)..."`), ikoną `#btn-oracle-search-icon` (`fa-solid fa-database text-amber-400`), spinnerem `#oracle-search-spinner`, wskaźnikiem skrótu `/` oraz popoverem `#oracle-search-dropdown` zawierającym nagłówek `#oracle-search-count` i listę `#oracle-search-results`.
     - **Okno 2 (Pliki SMB):**
       Kontener z inputem `#file-search-input` (placeholder: `"Szukaj plików na dysku..."`), ikoną `#btn-file-search-icon` (`fa-solid fa-magnifying-glass text-blue-400`), spinnerem `#file-search-spinner`, wskaźnikiem `ESC` oraz etykietą checkboxa `#chk-subfolders` (`W podfolderach`).
  2. W sekcji `<style>` w `index.html`:
     Zaktualizować reguły Defensive CSS dla `#oracle-search-dropdown`:
     ```css
     #oracle-search-dropdown {
         position: absolute !important;
         top: calc(100% + 4px) !important;
         right: 0 !important;
         width: 26rem !important;
         max-width: calc(100vw - 2rem) !important;
         z-index: 100 !important;
     }
     #oracle-search-results {
         max-height: 20rem !important;
         overflow-y: auto !important;
     }
     ```
  3. W `app.js`:
     Rozdzielić zmienne referencji DOM:
     - `oracleSearchInput`, `oracleSearchDropdown`, `oracleSearchResults`, `oracleSearchCount`, `oracleSearchSpinner`, `btnOracleSearchIcon`
     - `fileSearchInput`, `fileSearchSpinner`, `btnFileSearchIcon`, `chkSubfolders`

---

### 🔴 Zadanie FE-NAV-FAILSAFE-1: Odporna nawigacja w górę (Fail-Safe Navigation) i odblokowanie przycisku

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Frontend\wwwroot\js\app.js`
- **Priorytet:** Krytyczny
- **Wytyczne implementacyjne:**
  1. W funkcji aktualizującej przyciski nawigacyjne:
     ```javascript
     function updateNavigationButtons() {
         const p = currentDirectoryData ? (currentDirectoryData.relativePath || currentDirectoryData.currentPath || '') : '';
         const clean = p.replace(/[\\/]+$/, '').trim();
         const isAtRoot = clean === '' || clean === '\\' || clean === '/';

         if (btnUp) {
             btnUp.disabled = isAtRoot;
             if (isAtRoot) {
                 btnUp.classList.add('opacity-50', 'cursor-not-allowed');
             } else {
                 btnUp.classList.remove('opacity-50', 'cursor-not-allowed');
             }
         }
     }
     ```
  2. W funkcji `navigateUp()`:
     ```javascript
     function navigateUp() {
         const p = currentDirectoryData ? (currentDirectoryData.relativePath || currentDirectoryData.currentPath || '') : '';
         const clean = p.replace(/[\\/]+$/, '').trim();
         if (clean === '' || clean === '\\' || clean === '/') return;

         if (fileSearchInput) fileSearchInput.value = '';

         // 1. Sprawdzamy czy backend zwrócił prawidłowy parentPath
         if (currentDirectoryData && currentDirectoryData.parentPath && currentDirectoryData.parentPath !== currentDirectoryData.currentPath) {
             loadDirectory(currentDirectoryData.parentPath);
             return;
         }

         // 2. Kliencki mechanizm odzyskiwania (Fail-Safe fallback)
         const current = (currentDirectoryData ? currentDirectoryData.currentPath : (addressInput ? addressInput.value : '')) || '';
         const parts = current.split(/[\\/]+/).filter(Boolean);
         if (parts.length > 1) {
             parts.pop();
             loadDirectory('\\' + parts.join('\\'));
         } else {
             loadDirectory('\\');
         }
     }
     ```

---

### 🟠 Zadanie FE-UI-HOME-BTN-1: Dedykowany przycisk powrotu do katalogu głównego (Home / Root)

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Frontend\wwwroot\index.html` oraz `app.js`
- **Priorytet:** Wysoki
- **Wytyczne implementacyjne:**
  1. W `index.html` obok `#btn-up` dodać przycisk:
     ```html
     <button id="btn-home" class="bg-slate-800 hover:bg-slate-700 text-slate-200 px-2.5 py-1.5 rounded flex items-center gap-1 transition border border-slate-700 font-semibold" title="Katalog główny (\)">
         <i class="fa-solid fa-house text-emerald-400"></i>
         <span class="hidden sm:inline text-xs">Główny</span>
     </button>
     ```
  2. W `app.js` zarejestrować listener:
     ```javascript
     const btnHome = document.getElementById('btn-home');
     if (btnHome) {
         btnHome.addEventListener('click', () => {
             if (fileSearchInput) fileSearchInput.value = '';
             loadDirectory('\\');
         });
     }
     ```

---

### 🟠 Zadanie FE-PROD-FALLBACK-1: Inteligentny fallback po wyborze towaru bez folderu

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Frontend\wwwroot\js\app.js` (w funkcji obsługującej wybór towaru z dropdowna Oracle)
- **Priorytet:** Wysoki
- **Wytyczne implementacyjne:**
  Po kliknięciu w element towaru:
  ```javascript
  const handleSelect = () => {
      if (oracleSearchDropdown) oracleSearchDropdown.classList.add('hidden');
      if (oracleSearchInput) oracleSearchInput.value = '';

      if (prod.folderExists && prod.relativePath) {
          loadDirectory(prod.relativePath);
      } else if (prod.producerPath || prod.producer) {
          const targetProducer = prod.producerPath || ('\\' + prod.producer);
          loadDirectory(targetProducer);
          showToast(`Towar [${prod.ntwr}] "${prod.name}" nie posiada jeszcze własnego katalogu. Otwarto katalog producenta: ${prod.producer}`, 'info');
      } else {
          loadDirectory('\\');
          showToast(`Katalog dla towaru [${prod.ntwr}] nie istnieje w zasobach plikowych.`, 'warning');
      }
      if (fileListContainer) fileListContainer.focus();
  };
  ```

---

### 🟡 Zadanie FE-KEYBINDINGS-1: Obsługa skrótów klawiaturowych (Klawisz /, ESC, Nawigacja)

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Frontend\wwwroot\js\app.js`
- **Priorytet:** Średni
- **Wytyczne implementacyjne:**
  1. Globalny listener klawiatury (`window.addEventListener('keydown')`):
     - Jeśli wciśnięto klawisz `/` i aktywny element nie jest polem tekstowym (`input`, `textarea`, `select`):
       `e.preventDefault(); oracleSearchInput.focus(); oracleSearchInput.select();`
     - Jeśli wciśnięto `Escape`:
       Ukryć `#oracle-search-dropdown`. Jeśli fokus był w `#file-search-input`, wyczyścić jego wartość i odświeżyć listę.
     - Jeśli wciśnięto `ArrowLeft` lub `Backspace` poza polami tekstowymi:
       Wywołać `navigateUp()`.
  2. W `#oracle-search-input`:
     - Klawisz `ArrowDown` przenosi fokus na pierwszy wynik w liście `#oracle-search-results`.

---

### 🟠 Zadanie FE-TEST-DUAL-SEARCH-1: Rozbudowa FrontendTests o asercje dwóch okien wyszukiwania i nawigacji

- **Lokalizacja:** `C:\Gemini\PIM\tests\FrontendTests\Program.cs`
- **Priorytet:** Wysoki
- **Wytyczne implementacyjne:**
  Dodać testy automatyczne weryfikujące:
  1. Obecność elementu `#oracle-search-input` z atrybutami i placeholderem ERP.
  2. Obecność elementu `#file-search-input` z etykietą plików.
  3. Obecność elementu `#btn-home` (przycisk katalogu głównego).
  4. Obecność i poprawność reguł Defensive CSS dla `#oracle-search-dropdown`.
  5. Poprawność logiki odblokowania przycisku `btnUp` w `app.js` dla katalogów nieistniejących.
  6. Uruchomienie `dotnet run --project tests/FrontendTests` musi zakończyć się kodem wyjścia 0 (wszystkie testy PASS).

---

## 🛡️ 4. WYTYCZNE DLA SECURITY QA (Claude Code QA - READ-ONLY)

> ⚠️ **ŚCISŁY TRYB TYLKO DO ODCZYTU:** Agent QA **nie modyfikuje żadnych plików projektu**. Przeprowadza wyłącznie inspekcję kodu, uruchamia zestawy testów automatycznych i tworzy raport podsumowujący w `specs/qa_security_report.md`.

### Zakres audytu weryfikacyjnego:
1. **Weryfikacja Kontraktu Nawigacji:** Sprawdzenie, czy żądanie `GET /api/fs/ls?path=\PRODUCENT\BRAK_FOLDERU` zwraca pole `ParentPath != null`.
2. **Weryfikacja Odporności UI:** Sprawdzenie, czy po wejściu w nieistniejącą ścieżkę przycisk `btnUp` nie jest wyłączony (`disabled = false`) i czy kliknięcie cofa użytkownika w strukturze drzewa.
3. **Weryfikacja Rozdzielenia Wyszukiwania:** Potwierdzenie, że wpisanie tekstu w `#file-search-input` nie otwiera popovera bazy Oracle ERP, a wpisanie w `#oracle-search-input` nie filtruje lokalnej tabeli plików.
4. **Weryfikacja Skrótów Klawiaturowych:** Potwierdzenie obsługi klawisza `/`, `ESC` i `ArrowDown`.
5. **Wykonanie Testów Automatycznych:**
   - `dotnet run --project tests/BackendTests`
   - `dotnet run --project tests/FrontendTests`
6. **Raport Końcowy:** Sporządzenie audytu w `specs/qa_security_report.md`.
