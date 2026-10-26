# 📋 PIM AI DEV TEAM — Zadania Robocze (TO DO) dla Agentów

> **Kontekst:** Główny dokument roboczy dla autonomicznego zespołu AI DevTeam (.NET 9, Oracle, IIS, Tailwind).  
> **Cel Bieżącego Sprintu (v2.2.0):** **WYŁĄCZENIE PRZEŁĄCZANIA RÓL W UI ORAZ ARCHITEKTURA SZYBKIEGO WYSZUKIWANIA TOWARÓW (ORACLE INDEX + DIRECT SMB PATH)**.  
> **Zasady Współpracy:**  
> 1. **Architekt (Gemini Architect):** Definiuje architekturę, kontrakty API i specyfikację (`specs/architecture.md`, `specs/tasks.json`).  
> 2. **Frontend Developer (Gemini Frontend Dev):** Implementuje kod w `PIM.Frontend` (zadania `FE-ROLE-1`, `FE-ROLE-TEST-1`, `FE-SEARCH-OPT-1`).  
> 3. **Backend Developer (Gemini Backend Dev):** Implementuje kod w `PIM.Backend` (zadania `BE-ROLE-1`, `BE-SEARCH-OPT-1`, `BE-SEARCH-CACHE-1`).  
> 4. **Security QA (Claude Code QA - READ-ONLY):** Działa w **ścisłym trybie tylko do odczytu** (nie modyfikuje plików projektu). Przeprowadza weryfikację OWASP, testy regresyjne i sporządza raport w `specs/qa_security_report.md`.

---

## 📊 Matryca Odpowiedzialności i Status Zadań

| ID Zadania | Rola Wykonawcza | Moduł / Obszar | Priorytet | Status |
| :--- | :--- | :--- | :--- | :--- |
| **ARCH-1..4** | 🏛️ Gemini Architect | Zadania bazowe architektury (DMZ, CSRF, HTTPS, PDF) | 🔴 Krytyczny | `[x] Zrealizowane` |
| **ARCH-5** | 🏛️ Gemini Architect | **Architektura Niezmienności Ról i Wyłączenia Przełącznika w UI** | 🟠 Wysoki | `[x] Zrealizowane (specs/architecture.md §1.3)` |
| **ARCH-6** | 🏛️ Gemini Architect | **Analiza i Architektura Szybkiego Wyszukiwania Towarów (Oracle+SMB)** | 🔴 Krytyczny | `[x] Zrealizowane (specs/architecture.md §1.4, §3.3)` |
| **FE-ROLE-1** | 🎨 Gemini Frontend Dev | **Wyłączenie możliwości przełączania ról w UI (zamiana na statyczny badge)** | 🟠 Wysoki | `[x] Zrealizowane (PIM.Frontend)` |
| **FE-ROLE-TEST-1** | 🎨 Gemini Frontend Dev | **Aktualizacja testów automatycznych FrontendTests pod brak przełącznika ról** | 🟡 Średni | `[x] Zrealizowane (FrontendTests: 112/112 PASS)` |
| **FE-SEARCH-OPT-1** | 🎨 Gemini Frontend Dev | **Optymalizacja interfejsu wyszukiwania (Debounce 300ms i Szybkie Wyszukiwanie)**| 🟠 Wysoki | `[x] Zrealizowane (PIM.Frontend + Gateway)` |
| **BE-ROLE-1** | ⚙️ Gemini Backend Dev | **Gwarancja serwerowa niezmienności tożsamości i ról w sesji** | 🟠 Wysoki | `[x] Zrealizowane (PIM.Backend + BackendTests)` |
| **BE-SEARCH-OPT-1** | ⚙️ Gemini Backend Dev | **Nowy endpoint szybkiego wyszukiwania /api/fs/products/search (Oracle Index)** | 🔴 Krytyczny | `[x] Zrealizowane (PIM.Backend + BackendTests)` |
| **BE-SEARCH-CACHE-1**| ⚙️ Gemini Backend Dev | **Buforowanie pamięciowe wyników wyszukiwania towarów (RAM Search Cache)** | 🟡 Średni | `[x] Zrealizowane (PIM.Backend + BackendTests)` |
| **FE-1..8, PDF-1** | 🎨 Gemini Frontend Dev | Zrealizowane zadania bazowe Frontend (DOMPurify, CSRF, cookie, PDF) | 🟠 Wysoki | `[x] Zrealizowane (112/112 testów PASS)` |
| **BE-1..8, RAW, S-1, S-OPT**| ⚙️ Gemini Backend Dev | Zrealizowane zadania Backend (BFLA, upload, JWT, web.config, /raw, /products/search)| 🟠 Wysoki | `[x] Zrealizowane (87/87 testów PASS)` |
| **QA-AUD-3** | 🛡️ Claude Code QA (RO) | Całościowy audyt wdrożenia niezmienności ról oraz szybkiego wyszukiwania | 🔍 Audyt | `[ ] Gotowe do audytu (Frontend i Backend 100% zrealizowane)` |

---

## 🏛️ 1. DECYZJE ARCHITEKTONICZNE (Gemini Architect)

### ✅ ARCH-5: Niezmienność Ról w Sesji i Likwidacja Przełącznika w UI
- **Uzasadnienie techniczne:** Uprawnienia pracownika wynikają z rekordów bazy Oracle (`RLP`, uprawnienie `168` = administrator, `167` = użytkownik standardowy). Rola jest stałym atrybutem tożsamości pracownika w danej sesji (podpisanym kryptograficznie w JWT).
- **Decyzja:** Usunięcie przycisku przełączania ról z interfejsu. Zastąpienie go statycznym wskaźnikiem informacyjnym `<div id="user-role-badge">`. Ujednolicenie stanu w JavaScript — jedynym źródłem prawdy o uprawnieniach w UI jest `currentUser.role`.

### ✅ ARCH-6: Architektura Szybkiego Wyszukiwania Towarów
- **Diagnoza problemu:** Rekurencyjny skan udziału SMB (`FastSearchDirectory`) przy tysiącach katalogów trwa od 10 do 45 sekund, generuje zatory I/O i pomija dane asortymentowe ERP Oracle (np. pełne nazwy z `TWR.NAZW`, kody `NU01`).
- **Wybrany Wariant:** Hybrydowe Wyszukiwanie Oracle Index + Bezpośredni Skok Ścieżki SMB (Direct Path Jump).
- **Zysk wydajnościowy:** Spadek czasu odpowiedzi z kilkunastu sekund do **10–35 ms** (~1000x szybciej), bez obciążania serwera SMB rekurencyjnymi skanami.

---

## 🎨 2. WYTYCZNE DLA FRONTEND DEVELOPERA (Gemini Frontend Dev)

### 🟠 Zadanie FE-ROLE-1: Wyłączenie Możliwości Przełączania Ról w UI

- **Lokalizacja:** `PIM.Frontend/wwwroot/index.html`, `PIM.Frontend/wwwroot/js/app.js`
- **Priorytet:** Wysoki
- **Kroki do wdrożenia:**

1. **W `PIM.Frontend/wwwroot/index.html` (około linii 206):**
   Zastąpić klikalny element `<button id="btn-role-toggle">`:
   ```html
   <!-- Zastąp poniższy przycisk: -->
   <!-- <button id="btn-role-toggle" ...> ... </button> -->
   
   <!-- Nowym statycznym elementem informacyjnym: -->
   <div id="user-role-badge" title="Rola przypisana w systemie ERP" class="px-2.5 py-1.5 bg-slate-800 text-slate-300 rounded border border-slate-700 text-xs font-semibold flex items-center gap-1.5 select-none whitespace-nowrap">
       <span id="role-label"><i class="fa-solid fa-user text-blue-400"></i> Rola: Użytkownik</span>
   </div>
   ```

2. **W `PIM.Frontend/wwwroot/js/app.js`:**
   - Usunąć zmienną `btnRoleToggle` i odwołanie do `document.getElementById('btn-role-toggle')`.
   - Zastąpić referencją do `const userRoleBadge = document.getElementById('user-role-badge');`.
   - Usunąć listener kliknięcia:
     ```javascript
     // USUNĄĆ CAŁKOWICIE:
     if (btnRoleToggle) {
         btnRoleToggle.addEventListener('click', () => { ... });
     }
     ```
   - Zlikwidować niezależną zmienną `currentUserRole`. Wszędzie w kodzie odwoływać się bezpośrednio do `currentUser && currentUser.role === 'admin'`.
   - Zaktualizować funkcję `applyUserRole(role)` do postaci statycznego formatowania badge'a:
     ```javascript
     function applyUserRole(role) {
         const userRoleBadge = document.getElementById('user-role-badge');
         const roleLabel = document.getElementById('role-label');
         const isUserAdmin = currentUser && currentUser.role === 'admin';
         
         if (userRoleBadge && roleLabel) {
             if (isUserAdmin) {
                 userRoleBadge.className = "px-2.5 py-1.5 bg-amber-950/70 text-amber-300 rounded border border-amber-700/60 text-xs font-semibold flex items-center gap-1.5 select-none whitespace-nowrap";
                 roleLabel.innerHTML = '<i class="fa-solid fa-user-shield text-amber-400"></i> Rola: Administrator';
             } else {
                 userRoleBadge.className = "px-2.5 py-1.5 bg-slate-800 text-slate-300 rounded border border-slate-700 text-xs font-semibold flex items-center gap-1.5 select-none whitespace-nowrap";
                 roleLabel.innerHTML = '<i class="fa-solid fa-user text-blue-400"></i> Rola: Użytkownik';
             }
         }
         updateTopBarButtons();
     }
     ```
   - Zaktualizować `updateTopBarButtons()` tak, aby `const isRoleAdmin = currentUser && currentUser.role === 'admin'`.
   - W `applyFilter()` zastąpić sprawdzanie `currentUserRole === 'user'` sprawdzaniem `(!currentUser || currentUser.role !== 'admin')`.

---

### 🟡 Zadanie FE-ROLE-TEST-1: Aktualizacja Testów Automatycznych `FrontendTests`

- **Lokalizacja:** `tests/FrontendTests/Program.cs`
- **Priorytet:** Średni
- **Kroki do wdrożenia:**
  W pliku `tests/FrontendTests/Program.cs` w metodzie `TestFE3_EventListenerRegistration`:
  - Usunąć starą asercję:
    `Assert(jsContent.Contains("btnRoleToggle.addEventListener('click'"), "Przełącznik ról zarejestrowany przez addEventListener('click')");`
  - Zastąpić nowymi asercjami bezpieczeństwa:
    ```csharp
    Assert(!jsContent.Contains("btnRoleToggle.addEventListener('click'"), 
        "Wyeliminowano możliwość przełączania ról z poziomu interfejsu (brak listenera click dla zmiany roli)");
    Assert(indexContent.Contains("id=\"user-role-badge\""), 
        "Plik index.html zawiera statyczny wskaźnik roli user-role-badge zamiast interaktywnego przycisku");
    ```
  - Upewnić się, że po modyfikacji `dotnet run --project tests/FrontendTests/FrontendTests.csproj` zwraca 100% testów PASS.

---

### 🟠 Zadanie FE-SEARCH-OPT-1: Optymalizacja Interfejsu Wyszukiwania Towaru (Debounce 300ms)

- **Lokalizacja:** `PIM.Frontend/wwwroot/js/app.js`
- **Priorytet:** Wysoki
- **Kroki do wdrożenia:**
  1. Dodać funkcję pomocniczą `debounce`:
     ```javascript
     function debounce(func, waitMs) {
         let timeout;
         return function executedFunction(...args) {
             const later = () => {
                 clearTimeout(timeout);
                 func(...args);
             };
             clearTimeout(timeout);
             timeout = setTimeout(later, waitMs);
         };
     }
     ```
  2. Zintegrować dynamiczne wyszukiwanie towarów:
     Gdy użytkownik wpisuje frazę w `#filter-input`:
     - Jeśli fraza ma długość >= 2 znaki: po 300 ms wywołać szybki endpoint `/api/fs/products/search?q=${encodeURIComponent(queryText)}`.
     - Jeśli znaleziono towary, wyświetlić listę podpowiedzi/towarów z nazwami, kodem NTWR i producentem.
     - Kliknięcie w znaleziony towar natychmiast wywołuje `loadDirectory(product.relativePath)`, przenosząc użytkownika wprost do dokumentacji wybranego produktu.

---

## ⚙️ 3. WYTYCZNE DLA BACKEND DEVELOPERA (Gemini Backend Dev)

### 🔴 Zadanie BE-SEARCH-OPT-1: Endpoint Szybkiego Wyszukiwania Towarów `/api/fs/products/search` (NAJWYŻSZY PRIORYTET)

- **Lokalizacja:** `PIM.Backend/Services/FileSystemService.cs`, `PIM.Backend/Program.cs`
- **Priorytet:** Krytyczny
- **Kroki do wdrożenia:**

1. **Zdefiniować model DTO:**
   ```csharp
   public record ProductSearchResultDto(
       string Ntwr,
       string Name,
       string Producer,
       string IndexCode,
       string RelativePath,
       bool FolderExists
   );
   ```

2. **W `FileSystemService.cs` zaimplementować metodę `SearchProducts(string query, int limit = 25)`:**
   - Walidacja frazy: minimalna długość 2 znaki, przycięcie do 64 znaków.
   - Zapytanie SQL do bazy Oracle (parametryzowane przez `OracleParameter`):
     ```sql
     SELECT twr.ntwr, twr.nazw towar, prd.nazw producent, twr.nu01 indeks
     FROM twr
     LEFT JOIN prd ON prd.nprd = twr.nprd
     WHERE (UPPER(twr.ntwr) LIKE '%' || UPPER(:q) || '%'
        OR UPPER(twr.nu01) LIKE '%' || UPPER(:q) || '%'
        OR UPPER(twr.nazw) LIKE '%' || UPPER(:q) || '%'
        OR UPPER(prd.nazw) LIKE '%' || UPPER(:q) || '%')
     ORDER BY 
       CASE 
         WHEN UPPER(twr.ntwr) = UPPER(:q) THEN 1
         WHEN UPPER(twr.nu01) = UPPER(:q) THEN 2
         WHEN UPPER(twr.nazw) LIKE UPPER(:q) || '%' THEN 3
         ELSE 4 
       END
     FETCH FIRST :limit ROWS ONLY
     ```
   - **Błyskawiczne mapowanie ścieżki SMB:**
     Dla każdego znalezionego rekordu:
     Sprawdzić folder na dysku SMB:
     ```csharp
     var rootPath = GetHardcodedRootPath();
     var prodFolder = Path.Combine(rootPath, producer);
     string relPath = "";
     bool exists = false;
     
     if (Directory.Exists(prodFolder))
     {
         var matchingDir = Directory.EnumerateDirectories(prodFolder, $"{ntwr}*", SearchOption.TopDirectoryOnly).FirstOrDefault();
         if (matchingDir != null)
         {
             relPath = FormatRelativePath(matchingDir, rootPath);
             exists = true;
         }
         else
         {
             relPath = FormatRelativePath(Path.Combine(prodFolder, ntwr), rootPath);
         }
     }
     ```
   - Zwrócić listę `List<ProductSearchResultDto>`.

3. **W `PIM.Backend/Program.cs` zarejestrować endpoint:**
   ```csharp
   api.MapGet("/products/search", (HttpContext context, FileSystemService fs, string? q, int? limit) =>
   {
       if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2)
       {
           return Results.BadRequest(new { success = false, message = "Fraza wyszukiwania musi zawierać co najmniej 2 znaki." });
       }
       
       int safeLimit = Math.Clamp(limit ?? 25, 1, 100);
       var results = fs.SearchProducts(q.Trim(), safeLimit);
       return Results.Ok(results);
   });
   ```

---

### 🟡 Zadanie BE-SEARCH-CACHE-1: Buforowanie Pamięciowe RAM dla Wyszukiwarki Towarów

- **Lokalizacja:** `PIM.Backend/Services/FileSystemService.cs`
- **Priorytet:** Średni
- **Kroki do wdrożenia:**
  W metodzie `SearchProducts` dodać buforowanie w `IMemoryCache`:
  ```csharp
  var cacheKey = $"product_search_{query.ToLowerInvariant().Trim()}_{limit}";
  if (_cache.TryGetValue(cacheKey, out List<ProductSearchResultDto>? cached) && cached != null)
  {
      return cached;
  }
  
  // Po wykonaniu zapytania i zmapowaniu ścieżek:
  _cache.Set(cacheKey, results, new MemoryCacheEntryOptions
  {
      Size = 1,
      SlidingExpiration = TimeSpan.FromMinutes(5),
      AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30)
  });
  ```

---

### 🟠 Zadanie BE-ROLE-1: Gwarancja Serwerowa Niezmienności Ról

- **Lokalizacja:** `PIM.Backend/Program.cs`, `PIM.Backend/Services/AuthService.cs`
- **Priorytet:** Wysoki
- **Kroki do wdrożenia:**
  - Upewnić się, że `AuthenticatedUser` jest instancjonowany wyłącznie na podstawie kryptograficznie zweryfikowanego tokenu sesyjnego.
  - Żaden punkt końcowy API nie przyjmuje parametru roli ani nie zezwala na zmianę tożsamości w trakcie sesji.
  - Role użytkownika (`admin` / `user`) są trwale zablokowane i niezmienne do momentu wygaśnięcia sesji lub ponownego logowania.

---

## 🛡️ 4. WYTYCZNE DLA AUDYTORA SECURITY & QA (Claude Code - READ-ONLY)

1. **Tryb Działania:** Agent działa w **ścisłym trybie READ-ONLY** (`permission_mode: "plan"`).
2. **Kryteria Akceptacji Wdrożenia:**
   - [ ] Rozwiązanie kompiluje się czysto: `dotnet build PIM.sln` zwraca 0 błędów i 0 ostrzeżeń.
   - [ ] Wszystkie testy automatyczne przechodzą:
     - `dotnet run --project tests/BackendTests/BackendTests.csproj` -> 100% PASS.
     - `dotnet run --project tests/FrontendTests/FrontendTests.csproj` -> 100% PASS.
   - [ ] Weryfikacja Niezmienności Ról:
     - W `index.html` brak przycisku `#btn-role-toggle`.
     - W konsoli przeglądarki wywołanie `applyUserRole('admin')` przez zwykłego użytkownika nie odblokowuje żadnych akcji serwerowych.
     - Statyczny badge informuje o bieżącej roli bez możliwości kliknięcia.
   - [ ] Weryfikacja Szybkiego Wyszukiwania Towarów:
     - Endpoint `/api/fs/products/search?q=...` zwraca wyniki w czasie < 50 ms.
     - Zapytanie SQL do Oracle jest w pełni sparametryzowane (brak podatności SQL Injection).
     - Wyszukiwanie z poziomu katalogu głównego nie zawiesza serwera plików SMB.
   - [ ] Sporządzenie zaktualizowanego raportu końcowego w `specs/qa_security_report.md`.
