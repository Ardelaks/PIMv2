# 📋 PIM AI DEV TEAM — Zadania Robocze (TO DO) dla Agentów

> **Kontekst:** Główny dokument roboczy dla autonomicznego zespołu AI DevTeam (.NET 9, Oracle, IIS, Tailwind).  
> **Cel Bieżącego Sprintu (v2.4.0):** **NAPRAWA BŁĘDÓW DZIAŁANIA I ROZJEŻDŻANIA SIĘ INTERFEJSU WYSZUKIWANIA (DEFENSIVE GRID LAYOUT, ROZDZIELENIE KLAWISZA ENTER VS ARROWDOWN, POZYCJONOWANIE DROPDOWNA RIGHT-0) ORAZ STANDARYZACJA I KOMUNIKACJA LIMITÓW REKORDÓW (500 SMB / 25-100 ORACLE)**.  
> **Zasady Współpracy:**  
> 1. **Architekt (Gemini Architect):** Definiuje architekturę, kontrakty API i specyfikację (`specs/architecture.md`, `specs/tasks.json`).  
> 2. **Frontend Developer (Gemini Frontend Dev):** Implementuje kod w `PIM.Frontend` (zadania `FE-SEARCH-GRID-1`, `FE-SEARCH-TOPBAR-1`, `FE-SEARCH-DROPDOWN-1`, `FE-SEARCH-INTERACTION-1`, `FE-SEARCH-STATUS-1`, `FE-SEARCH-TEST-1`).  
> 3. **Backend Developer (Gemini Backend Dev):** Implementuje kod w `PIM.Backend` (zadania `BE-SEARCH-LIMIT-1`, `BE-SEARCH-LIMIT-TEST-1`).  
> 4. **Security QA (Claude Code QA - READ-ONLY):** Działa w **ścisłym trybie tylko do odczytu** (nie modyfikuje plików projektu). Przeprowadza weryfikację stabilności UI, testy regresyjne i sporządza raport w `specs/qa_security_report.md`.

---

## 📊 Matryca Odpowiedzialności i Status Zadań (Sprint v2.4.0)

| ID Zadania | Rola Wykonawcza | Moduł / Obszar | Priorytet | Status |
| :--- | :--- | :--- | :--- | :--- |
| **ARCH-1..7** | 🏛️ Gemini Architect | Zadania bazowe architektury (DMZ, CSRF, HTTPS, PDF, Role, Szybkie Wyszukiwanie, RFC 5987) | 🔴 Krytyczny | `[x] Zrealizowane` |
| **ARCH-8** | 🏛️ Gemini Architect | **Architektura Interfejsu Wyszukiwania, Stabilizacji Układu UI i Limitów Rekordów** | 🔴 Krytyczny | `[x] Zrealizowane (specs/architecture.md §1.3, §1.4, §1.5, §4)` |
| **BE-SEARCH-LIMIT-1** | ⚙️ Gemini Backend Dev | **Kontrola i obsługa limitów rekordów w wyszukiwaniu SMB (/search) i Oracle (/products/search)** | 🔴 Krytyczny | `[ ] Gotowe do implementacji` |
| **BE-SEARCH-LIMIT-TEST-1** | ⚙️ Gemini Backend Dev | **Testy automatyczne limitów rekordów w BackendTests** | 🟠 Wysoki | `[ ] Gotowe do implementacji` |
| **FE-SEARCH-GRID-1** | 🎨 Gemini Frontend Dev | **Stabilizacja siatki wierszy tabeli plików (Defensive CSS Grid & Flexbox) w renderFileList** | 🔴 Krytyczny | `[ ] Gotowe do implementacji` |
| **FE-SEARCH-TOPBAR-1** | 🎨 Gemini Frontend Dev | **Stabilizacja i responsywność górnego paska nawigacyjnego (Top Bar min-w-0)** | 🟠 Wysoki | `[ ] Gotowe do implementacji` |
| **FE-SEARCH-DROPDOWN-1** | 🎨 Gemini Frontend Dev | **Eliminacja Viewport Bleed i pozycjonowanie dropdowna szybkiego wyszukiwania (right-0)** | 🟠 Wysoki | `[ ] Gotowe do implementacji` |
| **FE-SEARCH-INTERACTION-1**| 🎨 Gemini Frontend Dev | **Rozdzielenie klawisza Enter (wyszukiwanie plików SMB) vs ArrowDown (Oracle) i lokalny filtr** | 🔴 Krytyczny | `[ ] Gotowe do implementacji` |
| **FE-SEARCH-STATUS-1** | 🎨 Gemini Frontend Dev | **Sygnalizacja limitów rekordów w pasku statusu tabeli (#list-status) i w dropdownie** | 🟡 Średni | `[ ] Gotowe do implementacji` |
| **FE-SEARCH-TEST-1** | 🎨 Gemini Frontend Dev | **Aktualizacja testów automatycznych FrontendTests dla interfejsu wyszukiwania i UI** | 🟠 Wysoki | `[ ] Gotowe do implementacji` |
| **QA-AUD-5** | 🛡️ Claude Code QA (RO) | Audyt i weryfikacja wdrożenia naprawy wyszukiwania, stabilności UI i limitów rekordów | 🔍 Audyt | `[ ] Oczekuje na realizację BE i FE` |

---

## 🏛️ 1. DECYZJE ARCHITEKTONICZNE (Gemini Architect)

### ✅ ARCH-8: Odpowiedź na Zgłoszenie Użytkownika i Architektura Naprawy

#### 1. Jaki jest ustawiony limit zwracanych rekordów?
W systemie PIM funkcjonują **dwa odrębne mechanizmy wyszukiwania**:
1. **Wyszukiwanie Plików i Podfolderów na Udziałach Sieciowych SMB (`GET /api/fs/search`)**:
   - **Ustawiony limit:** **500 rekordów** (`maxResults = 500`).
   - Kod: `PIM.Backend/Services/FileSystemService.cs:430` i `:534` (`filteredItems.Take(maxResults)`).
   - Cel: Ochrona pamięci RAM serwera Kestrel, zapobieganie przeciążeniu magistrali SMB i uniknięcie zablokowania renderowania w przeglądarce klienta.
2. **Szybkie Wyszukiwanie Towarów w Bazie Relacyjnej Oracle ERP (`GET /api/fs/products/search`)**:
   - **Ustawiony limit domyślny:** **25 rekordów**.
   - **Maksymalny limit serwerowy:** **100 rekordów** (`Math.Clamp(limit ?? 25, 1, 100)`).
   - Kod: `PIM.Backend/Program.cs:358` oraz `PIM.Backend/Services/FileSystemService.cs:580, 611` (`FETCH FIRST :limit ROWS ONLY`).
   - Cel: Natychmiastowe (< 15 ms) podpowiadanie towaru i bezpośredni skok do jego folderu.

#### 2. Dlaczego interfejs wyszukiwania działał błędnie i dlaczego UI się rozjeżdżało?
1. **Rozjeżdżanie się siatki tabeli plików (`renderFileList`):**
   - Komórka siatki `col-span-6` nie posiadała `min-w-0` ani `overflow-hidden`.
   - Zastosowanie klasy `truncate` na elemencie `display: flex` bez wewnętrznego kontenera `min-w-0` powodowało, że `min-width: auto` rozpychało komórkę 1.
   - Podczas wyszukiwania w podfolderach dla każdego wyniku generowany był badge producenta `producerBadgeHtml` (`shrink-0`). W połączeniu z długą nazwą pliku komórka `col-span-6` rozrastała się do 70-85% wiersza, spychając kolumny Typu, Rozmiaru i Daty poza widoczny ekran!
   - Nagłówek tabeli pozostawał w proporcjach 6/2/2/2, co powodowało natychmiastowe i drastyczne rozjechanie wierszy względem nagłówka.
2. **Przepełnienie paska nawigacyjnego:**
   - Kontener paska adresu `address-input` (`flex-1`) nie posiadał `min-w-0`. Przy długich ścieżkach pasek rozpychał całe okno i wypychał pole wyszukiwania poza prawy margines.
3. **Wypadanie dropdowna poza ekran (Viewport Bleed):**
   - `#fast-search-dropdown` był zakotwiczony przez `left-0 w-96` przy prawej krawędzi okna, co sprawiało, że wystawał poza ekran w prawo i powodował poziomy scrollbar.
4. **Hijacking klawisza ENTER przez Dropdown Oracle:**
   - Wciśnięcie klawisza Enter w polu wyszukiwania automatycznie klikało w pierwszy wynik rozwijanego dropdowna Oracle (`firstItem.click()`), zamiast uruchomić przeszukiwanie plików SMB!
5. **Brak reakcji tabeli przy wpisywaniu tekstu:**
   - Przy zaznaczonym checkboxie `chkSubfolders` funkcja `applyFilter()` pomijała lokalne filtrowanie, oczekując zapytania serwerowego, którego `input` samoczynnie nie wywoływał.

---

## ⚙️ 2. WYTYCZNE DLA BACKEND DEVELOPERA (Gemini Backend Dev)

### 🔴 Zadanie BE-SEARCH-LIMIT-1: Kontrola i obsługa limitów rekordów w wyszukiwaniu SMB i Oracle

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Backend\Program.cs` oraz `C:\Gemini\PIM\PIM.Backend\Services\FileSystemService.cs`
- **Priorytet:** Krytyczny
- **Kroki do wdrożenia:**

1. W pliku `PIM.Backend/Program.cs` zaktualizować rejestrację endpointu `/search` (około linii 314-332):
   - Dodać opcjonalny parametr zapytania `int? limit`:
     ```csharp
     api.MapGet("/search", (HttpContext context, FileSystemService fs, string? path, string query, int? limit) =>
     {
         // Blokada Path Traversal w parametrze wyszukiwania (BE-SEARCH-1 / S-01)
         if (query.Contains('\\') || query.Contains('/') || query.Contains(':') || query.Contains("..") || query.Contains('\0'))
         {
             return Results.BadRequest(new { success = false, message = "Nieprawidłowy parametr wyszukiwania." });
         }

         int safeLimit = Math.Clamp(limit ?? 500, 1, 1000);
         var currentUser = context.Items["User"] as AuthenticatedUser;
         var result = fs.SearchSubdirectories(path, query, currentUser, safeLimit);
         return Results.Ok(result);
     });
     ```

2. W pliku `PIM.Backend/Services/FileSystemService.cs`:
   - Zweryfikować, że metoda `SearchSubdirectories` poprawnie przyjmuje `int maxResults = 500`:
     ```csharp
     public DirectoryListResult SearchSubdirectories(string? startPath, string query, AuthenticatedUser? user = null, int maxResults = 500)
     ```
   - Upewnić się, że `FastSearchDirectory` respektuje przekazany limit `maxResults`:
     ```csharp
     FastSearchDirectory(subDir, searchPattern, cleanQuery, rootPath, items, maxResults, currentDepth: 1);
     ```
   - Upewnić się, że `sortedItems = filteredItems.Take(maxResults)...` precyzyjnie obcina wyniki do zadanego limitu.

3. W endpointcie `/products/search`:
   - Potwierdzić zachowanie `safeLimit = Math.Clamp(limit ?? 25, 1, 100);` i klauzuli SQL `FETCH FIRST :limit ROWS ONLY`.

---

### 🟠 Zadanie BE-SEARCH-LIMIT-TEST-1: Zestaw Testów Automatycznych w `tests/BackendTests`

- **Lokalizacja:** `C:\Gemini\PIM\tests\BackendTests\Program.cs`
- **Priorytet:** Wysoki
- **Kroki do wdrożenia:**
1. Dodać dedykowaną sekcję testową: `--- [BE-SEARCH-LIMIT-1] Kontrola limitów rekordów wyszukiwania SMB i Oracle ---`.
2. Dodać testy weryfikujące:
   - Domyślny limit `SearchSubdirectories` wynosi 500 rekordów.
   - Metoda `SearchProducts` ogranicza limit za pomocą `Math.Clamp` (domyślnie 25, min 1, max 100).
   - Przekazanie wartości ujemnej lub bardzo dużej (np. `limit = -10` lub `limit = 99999`) jest bezpiecznie normalizowane.
3. Uruchomić `dotnet run --project tests/BackendTests/BackendTests.csproj` i upewnić się, że wszystkie asercje kończą się wynikiem PASS.

---

## 🎨 3. WYTYCZNE DLA FRONTEND DEVELOPERA (Gemini Frontend Dev)

### 🔴 Zadanie FE-SEARCH-GRID-1: Stabilizacja siatki wierszy tabeli plików (`renderFileList`)

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Frontend\wwwroot\js\app.js` (w funkcji `renderFileList`, około linii 940-1015)
- **Priorytet:** Krytyczny
- **Kroki do wdrożenia:**

1. W funkcji `renderFileList()` zaktualizować generowanie wiersza `row`:
   ```javascript
   row.className = `file-row grid grid-cols-12 gap-1 px-3 py-1 items-center cursor-pointer transition text-xs border-b border-slate-800/30 ${index === selectedIndex ? 'selected' : 'hover:bg-slate-800/60'}`;
   ```

2. Zaktualizować formatowanie `producerBadgeHtml`:
   Ograniczyć maksymalną szerokość badga producenta za pomocą `max-w-[130px] truncate`:
   ```javascript
   let producerBadgeHtml = '';
   if (parts.length > 1) {
       const producerName = parts[0];
       producerBadgeHtml = `<span class="ml-auto text-[10px] bg-blue-950/80 text-blue-300 border border-blue-700/60 px-1.5 py-0.5 rounded font-mono shrink-0 flex items-center gap-1 shadow-sm max-w-[130px] truncate" title="Producent: ${escapeHtml(producerName)}"><i class="fa-solid fa-industry text-blue-400 text-[9px] shrink-0"></i> <span class="truncate">${escapeHtml(producerName)}</span></span>`;
   }
   ```

3. Zaktualizować strukturę kolumny 1 w `row.innerHTML`:
   Dodać `min-w-0 overflow-hidden` na kontenerze `col-span-6` oraz zamknąć nazwę w elastycznym kontenerze `min-w-0 flex-1`:
   ```javascript
   row.innerHTML = `
       <div class="col-span-6 min-w-0 flex items-center gap-1.5 pr-2 overflow-hidden" title="${escapeHtml(displayRelPath)}">
           <span class="shrink-0 flex items-center">${icon}</span>
           <div class="min-w-0 flex-1 flex items-center gap-1 overflow-hidden">
               ${parsed.codeStr ? `<span class="bg-slate-800 text-amber-300 font-bold border border-slate-700 px-1.5 py-0.5 rounded text-[11px] font-mono shrink-0 shadow-sm" title="Kod: ${escapeHtml(parsed.codeStr)}">${escapeHtml(parsed.codeStr)}</span>` : ''}
               <span class="truncate ${item.isDirectory ? 'font-semibold text-slate-100' : 'text-slate-300'}">${escapeHtml(parsed.cleanName)}</span>
           </div>
           ${producerBadgeHtml}
           ${badgeHtml}
       </div>
       <div class="col-span-2 min-w-0 text-right text-slate-400 uppercase text-[11px] truncate">${item.isDirectory ? 'KATALOG' : escapeHtml(item.extension)}</div>
       <div class="col-span-2 min-w-0 text-right text-slate-400 text-[11px] font-mono truncate">${item.formattedSize}</div>
       <div class="col-span-2 min-w-0 text-right text-slate-400 text-[10px] font-mono truncate">${formatDate(item.dateModified)}</div>
   `;
   ```

---

### 🟠 Zadanie FE-SEARCH-TOPBAR-1: Stabilizacja paska nawigacyjnego (`index.html`)

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Frontend\wwwroot\index.html` (około linii 192-248)
- **Priorytet:** Wysoki
- **Kroki do wdrożenia:**

1. W linii 215 kontener paska adresu wyposażyć w klasę `min-w-0`:
   ```html
   <div class="flex-1 min-w-0 flex items-center bg-slate-950 border border-slate-700 rounded px-2 focus-within:border-blue-500 transition">
       <i class="fa-solid fa-folder text-slate-500 text-xs mr-2 shrink-0"></i>
       <input id="address-input" type="text" readonly class="w-full bg-transparent text-xs py-1.5 text-slate-200 outline-none font-mono cursor-default truncate" placeholder="Ścieżka...">
   </div>
   ```

2. Kontener pola wyszukiwania (linia 222) wyposażyć w responsywną szerokość i `shrink-0`:
   ```html
   <div class="w-52 sm:w-64 lg:w-72 shrink-0 flex items-center bg-slate-950 border border-slate-700 rounded px-2 focus-within:border-blue-500 transition relative">
   ```

---

### 🟠 Zadanie FE-SEARCH-DROPDOWN-1: Eliminacja Viewport Bleed w `#fast-search-dropdown`

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Frontend\wwwroot\index.html` (linia 230)
- **Priorytet:** Wysoki
- **Kroki do wdrożenia:**

1. Zastąpić `left-0 w-96` klasami zakotwiczenia do prawej krawędzi i responsywnym limitem szerokości:
   ```html
   <div id="fast-search-dropdown" class="hidden absolute top-full mt-1 right-0 w-80 sm:w-96 max-w-[calc(100vw-2rem)] bg-slate-900/98 backdrop-blur-md border border-slate-700 rounded-lg shadow-2xl z-50 overflow-hidden font-sans">
   ```

---

### 🔴 Zadanie FE-SEARCH-INTERACTION-1: Rozdzielenie klawisza Enter vs ArrowDown i obsługa filtrowania

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Frontend\wwwroot\js\app.js` (około linii 1474-1506 oraz `applyFilter`)
- **Priorytet:** Krytyczny
- **Kroki do wdrożenia:**

1. W obsłudze zdarzenia klawiatury dla `filterInput` (linie 1474-1487):
   - **Usunąć automatyczne klikanie w pierwszy element dropdowna przy Enter!**
   - Klawisz Enter ma zawsze uruchamiać wyszukiwanie plików SMB i ukrywać dropdown:
     ```javascript
     if (e.key === 'Enter') {
         e.preventDefault();
         const dropdown = document.getElementById('fast-search-dropdown');
         if (dropdown) dropdown.classList.add('hidden');
         loadDirectory(currentDirectoryData ? currentDirectoryData.currentPath : addressInput.value);
         if (fileListContainer) fileListContainer.focus();
         return;
     }
     ```
   - Klawisz `ArrowDown` z pola tekstowego ma umożliwiać przejście do pozycji dropdowna Oracle:
     ```javascript
     if (e.key === 'ArrowDown') {
         e.preventDefault();
         const dropdown = document.getElementById('fast-search-dropdown');
         if (dropdown && !dropdown.classList.contains('hidden')) {
             const firstItem = dropdown.querySelector('[role="button"]');
             if (firstItem) {
                 firstItem.focus();
                 return;
             }
         }
         if (fileListContainer) {
             fileListContainer.focus();
             if (filteredItems.length > 0) {
                 setSelectedIndex(selectedIndex >= 0 ? selectedIndex : 0);
             }
         }
         return;
     }
     ```

2. W funkcji `applyFilter()`:
   - Jeśli `chkSubfolders` nie jest zaznaczony, a `queryText.length > 0`, natychmiast filtrować lokalną listę plików w pamięci:
     ```javascript
     if (!isSearchingSubfolders && queryText.length > 0) {
         baseList = currentDirectoryData.items.filter(item =>
             item.name.toLowerCase().includes(queryText) ||
             item.extension.toLowerCase().includes(queryText)
         );
     }
     ```

---

### 🟡 Zadanie FE-SEARCH-STATUS-1: Sygnalizacja limitów rekordów w pasku statusu i dropdownie

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Frontend\wwwroot\js\app.js` (w `loadDirectory` oraz `performFastProductSearch`)
- **Priorytet:** Średni
- **Kroki do wdrożenia:**

1. W funkcji `loadDirectory()` (około linii 851-856):
   - Dodać weryfikację osiągnięcia limitu 500 wyników:
     ```javascript
     if (chkSubfolders && chkSubfolders.checked && queryText.length > 0) {
         if (filteredItems.length >= 500) {
             listStatus.textContent = `Wyszukiwanie w podfolderach: znaleziono 500 wyników (osiągnięto maksymalny limit serwera 500 rekordów — zawęź frazę)`;
         } else {
             listStatus.textContent = `Wyszukiwanie w podfolderach: znaleziono ${filteredItems.length} wyników dla "${queryText}"`;
         }
     }
     ```

2. W funkcji `performFastProductSearch()`:
   - Zaktualizować informację o liczbie znalezionych towarów w dropdownie:
     ```javascript
     if (countLabel) {
         countLabel.textContent = `${products.length} znalezionych (max 25 z ERP)`;
     }
     ```

3. W `index.html`:
   - Dodać klasę `min-w-0 truncate` do kontenerów `#list-status` oraz `#current-dir-display` w pasku stanu, aby długie komunikaty nie rozpychały paska.

---

### 🟠 Zadanie FE-SEARCH-TEST-1: Aktualizacja testów automatycznych w `FrontendTests`

- **Lokalizacja:** `C:\Gemini\PIM\tests\FrontendTests\Program.cs`
- **Priorytet:** Wysoki
- **Kroki do wdrożenia:**
1. Dodać dedykowany zestaw testów: `--- [FE-SEARCH-GRID-1, FE-SEARCH-INTERACTION-1] Interfejs wyszukiwania i odporność UI ---`.
2. Dodać asercje sprawdzające:
   - Obecność klas `min-w-0`, `overflow-hidden` i wewnętrznego kontenera nazwy w `renderFileList`.
   - Kotwiczenie `right-0` dla `fast-search-dropdown` w `index.html`.
   - Klasę `min-w-0 flex-1` na kontenerze paska adresu.
   - Brak automatycznego klikania `firstItem.click()` przy zdarzeniu Enter w `filterInput`.
   - Sygnalizację limitu 500 rekordów w `listStatus`.
3. Uruchomić `dotnet run --project tests/FrontendTests/FrontendTests.csproj` i upewnić się, że testy kończą się wynikiem PASS (0 failed).

---

## 🛡️ 4. WYTYCZNE DLA SECURITY QA (Claude Code QA - READ-ONLY)

1. **Rola:** Ścisły tryb tylko do odczytu (brak bezpośredniej modyfikacji plików kodu).
2. **Zakres weryfikacji:**
   - Sprawdzenie kompilacji solucji `PIM.sln`.
   - Uruchomienie i weryfikacja pełnego zestawu testów `BackendTests` oraz `FrontendTests`.
   - Weryfikacja odporności na błędy Layout Breaking, Path Traversal w parametrach wyszukiwania oraz poprawnego zachowania limitów rekordów.
   - Sporządzenie raportu weryfikacyjnego w pliku `specs/qa_security_report.md`.
