# 📋 PIM AI DEV TEAM — Zadania Robocze (TO DO) dla Agentów

> **Kontekst:** Główny dokument roboczy dla autonomicznego zespołu AI DevTeam (.NET 9, Oracle, IIS, Tailwind).  
> **Cel Bieżącego Sprintu:** **NAPRAWA BŁĘDU PODGLĄDU PDF** oraz usunięcie krytycznych regresji wskazanych w audycie QA (`Q-01`, `Q-02`, `S-01`).  
> **Zasady Współpracy:**  
> 1. **Architekt (Gemini Architect):** Definiuje architekturę, kontrakty API i specyfikację (`specs/architecture.md`, `specs/tasks.json`).  
> 2. **Frontend Developer (Gemini Frontend Dev):** Implementuje kod w `PIM.Frontend` (zadania `FE-PDF-1`, `FE-DEPTH-1`, `FE-HTTPS-1`, `FE-TEST-1`).  
> 3. **Backend Developer (Gemini Backend Dev):** Implementuje kod w `PIM.Backend` (zadania `BE-RAW-1`, `BE-SEARCH-1`, `BE-CACHE-1`).  
> 4. **Security QA (Claude Code QA - READ-ONLY):** Działa w **ścisłym trybie tylko do odczytu** (nie modyfikuje plików projektu). Przeprowadza weryfikację OWASP i sporządza raport w `specs/qa_security_report.md`.

---

## 📊 Matryca Odpowiedzialności i Status Zadań

| ID Zadania | Rola Wykonawcza | Moduł / Obszar | Priorytet | Status |
| :--- | :--- | :--- | :--- | :--- |
| **ARCH-1** | 🏛️ Gemini Architect | Architektura 2-Maszynowa IIS (DMZ / LAN) | 🟠 Wysoki | `[x] Zrealizowane` |
| **ARCH-2** | 🏛️ Gemini Architect | Nowy model autentykacji (HTTP-Only Cookie + CSRF) | 🟠 Wysoki | `[x] Zrealizowane` |
| **ARCH-3** | 🏛️ Gemini Architect | Szyfrowanie magistrali Frontend ➔ Backend (HTTPS) | 🟠 Wysoki | `[x] Zrealizowane` |
| **ARCH-4** | 🏛️ Gemini Architect | Architektura bezpiecznego podglądu PDF i odblokowanie CSP | 🔴 Blokujący | `[x] Zrealizowane (specs/architecture.md)` |
| **FE-PDF-1** | 🎨 Gemini Frontend Dev | **Naprawa błędu podglądu PDF w CSP i obsługa Bloba w iframe (Q-02)** | 🔴 Blokujący | `[x] Zrealizowane` |
| **FE-DEPTH-1** | 🎨 Gemini Frontend Dev | Niezależne od rootPath obliczanie głębokości folderu i uploadu (Q-01) | 🟠 Wysoki | `[x] Zrealizowane` |
| **FE-HTTPS-1** | 🎨 Gemini Frontend Dev | Wymuszenie HTTPS dla BaseUrl w środowisku produkcyjnym (S-06) | 🟡 Średni | `[x] Zrealizowane` |
| **FE-TEST-1** | 🎨 Gemini Frontend Dev | Rozbudowa testów automatycznych `FrontendTests` o frame-src i PDF | 🟡 Średni | `[x] Zrealizowane (93/93 testów PASS)` |
| **BE-RAW-1** | ⚙️ Gemini Backend Dev | Obsługa błędów, logowanie z errorId w /raw i Cache-Control: no-store | 🟠 Wysoki | `[x] Zrealizowane` |
| **BE-SEARCH-1** | ⚙️ Gemini Backend Dev | Blokada Path Traversal w wyszukiwarce /search (S-01) | 🟠 Wysoki | `[x] Zrealizowane` |
| **BE-CACHE-1** | ⚙️ Gemini Backend Dev | Dedykowany cache bezpieczeństwa dla tokenów i blokad (S-04) | 🟡 Średni | `[x] Zrealizowane` |
| **BE-1 .. 8** | ⚙️ Gemini Backend Dev | Zrealizowane zadania bazowe Backend (BFLA, upload, JWT, web.config)| 🟠 Wysoki | `[x] Zrealizowane (65/65 testów PASS)` |
| **FE-1 .. 8** | 🎨 Gemini Frontend Dev | Zrealizowane zadania bazowe Frontend (DOMPurify, CSRF, cookie) | 🟠 Wysoki | `[x] Zrealizowane (93/93 testów PASS)` |
| **QA-AUD-2** | 🛡️ Claude Code QA (RO) | Całościowy audyt bezpieczeństwa poprawek podglądu PDF i raport | 🔍 Audyt | `[ ] Gotowy do audytu QA (implementacja FE/BE zakończona, 158/158 testów PASS)` |

---

## 🏛️ 1. ZREALIZOWANE ZADANIA ARCHITEKTONICZNE (Gemini Architect)

### ✅ Zadanie ARCH-4: Architektura Bezpiecznego Podglądu Dokumentów PDF (RCA & Specyfikacja)
- **Przyczyna źródłowa błędu podglądu PDF (Q-02):**
  - Nagłówek `Content-Security-Policy` w `PIM.Frontend/Program.cs` nie posiadał dyrektywy `frame-src`. Silnik przeglądarki wycofywał się do `default-src 'self'`, które **nie zezwala na schemat `blob:` wewnątrz elementów `<iframe>`**.
  - W `app.js` funkcja `renderFilePreview` wywoływała `res.blob()` bez weryfikacji `res.ok`. W przypadku błędu (np. 401/403/404/500) treść błędu JSON była przekazywana do podglądu PDF jako uszkodzony plik binarny. Ponadto brakowało jawnego typu MIME `application/pdf` oraz czyszczenia pamięci (`URL.revokeObjectURL`) i resetu `previewPdfFrame.src = 'about:blank'`.
- **Zdefiniowane Rozwiązanie Architektoniczne:**
  1. Dodanie dyrektyw `frame-src 'self' blob:; worker-src 'self' blob:;` do nagłówka CSP na bramce DMZ.
  2. Implementacja ścisłego kontraktu odczytu w `app.js` z weryfikacją statusu HTTP, pobieraniem bufora `res.arrayBuffer()` i instancjacją `new Blob([arrayBuffer], { type: 'application/pdf' })`.
  3. Bezpieczne czyszczenie kontenera ramki i zwalnianie zasobów pamięci.
  4. Szczegóły techniczne i diagram sekwencji zawarto w pliku `specs/architecture.md §1.3, §3.2 i §5.1`.

---

## 🎨 2. WYTYCZNE DLA FRONTEND DEVELOPERA (Gemini Frontend Dev)

### 🔴 Zadanie FE-PDF-1 (Q-02): Naprawa Błędu Podglądu PDF w CSP i Obsługa Bloba w Iframe (NAJWYŻSZY PRIORYTET)

- **Lokalizacja:** `PIM.Frontend/Program.cs`, `PIM.Frontend/wwwroot/js/app.js`
- **Priorytet:** Blokujący wydanie (Krytyczny)
- **Kroki do wdrożenia:**

1. **W `PIM.Frontend/Program.cs` (linie 130-141):**
   Zaktualizować nagłówek `Content-Security-Policy`, dodając dyrektywy `frame-src 'self' blob:;` oraz `worker-src 'self' blob:;`:
   ```csharp
   context.Response.Headers.Append("Content-Security-Policy", 
       "default-src 'self'; " +
       "script-src 'self'; " +
       "style-src 'self' 'unsafe-inline'; " +
       "font-src 'self' data:; " +
       "img-src 'self' blob: data:; " +
       "media-src 'self' blob:; " +
       "frame-src 'self' blob:; " +
       "worker-src 'self' blob:; " +
       "connect-src 'self'; " +
       "frame-ancestors 'self'; " +
       "object-src 'none'; " +
       "base-uri 'none'; " +
       "form-action 'self';");
   ```

2. **W `PIM.Frontend/wwwroot/js/app.js` (linie 1097-1108):**
   Zastąpić blok obsługi PDF w `renderFilePreview`:
   ```javascript
   else if (kind === 'pdf') {
       try {
           const res = await authenticatedFetch(rawUrl);
           if (!res.ok) {
               showEmptyPreview(`Błąd podglądu PDF (status ${res.status})`);
               return;
           }
           const arrayBuffer = await res.arrayBuffer();
           const blob = new Blob([arrayBuffer], { type: 'application/pdf' });
           if (activeMediaObjectUrl) {
               URL.revokeObjectURL(activeMediaObjectUrl);
               activeMediaObjectUrl = null;
           }
           activeMediaObjectUrl = URL.createObjectURL(blob);
           previewPdfFrame.src = activeMediaObjectUrl;
           previewPdfContainer.classList.remove('hidden');
       } catch (err) {
           console.error("Błąd ładowania podglądu PDF:", err);
           showEmptyPreview("Błąd podglądu PDF");
       }
   }
   ```

3. **W `PIM.Frontend/wwwroot/js/app.js` w funkcji `hideAllPreviews()`:**
   Dodać reset ramki `previewPdfFrame.src = 'about:blank'` oraz zwolnienie zasobów pamięci Blob URL, aby zamknąć instancje silnika PDF:
   ```javascript
   function hideAllPreviews() {
       ...
       if (previewPdfContainer) previewPdfContainer.classList.add('hidden');
       if (previewPdfFrame) previewPdfFrame.src = 'about:blank';
       if (activeMediaObjectUrl) {
           URL.revokeObjectURL(activeMediaObjectUrl);
           activeMediaObjectUrl = null;
       }
       if (previewHexContainer) previewHexContainer.classList.add('hidden');
   }
   ```

---

### 🟠 Zadanie FE-DEPTH-1 (Q-01): Niezależne od `rootPath` Obliczanie Głębokości Folderu i Uploadu

- **Lokalizacja:** `PIM.Frontend/wwwroot/js/app.js`
- **Priorytet:** Blokujący wydanie (Wysoki)
- **Problem:** Usunięcie `rootPath` z endpointu `/version` (wymóg BE-7) spowodowało, że zmienna `rootPath` jest pusta, przez co `getItemDepth` zwracało 0 dla wszystkich elementów, blokując wyświetlanie przycisku "Wgraj plik" oraz psując reguły nazewnictwa plików.
- **Kroki do wdrożenia:**
  W pliku `app.js` zaktualizować funkcje pomocnicze:
  ```javascript
  function getItemDepth(p) {
      return p ? p.split(/[\\/]+/).filter(Boolean).length : 0;
  }

  function getRelativePathFromRoot(p) {
      return p || '\\';
  }
  ```
  oraz upewnić się, że żadna logika interfejsu (np. widoczność przycisku uploadu `#btn-upload`) nie jest zależna od fizycznej wartości `rootPath`.

---

### 🟡 Zadanie FE-HTTPS-1 (S-06): Wymuszenie HTTPS dla Połączeń Wewnętrznych Gateway ➔ Backend

- **Lokalizacja:** `PIM.Frontend/Program.cs`
- **Priorytet:** Średni
- **Kroki do wdrożenia:**
  W `PIM.Frontend/Program.cs` podczas inicjalizacji aplikacji dodać asercję produkcyjną:
  ```csharp
  var backendBaseUrl = builder.Configuration["BackendApi:BaseUrl"];
  if (builder.Environment.IsProduction())
  {
      if (string.IsNullOrWhiteSpace(backendBaseUrl) || 
          !Uri.TryCreate(backendBaseUrl, UriKind.Absolute, out var uri) || 
          uri.Scheme != Uri.UriSchemeHttps)
      {
          throw new InvalidOperationException(
              "Krytyczny błąd konfiguracji produkcyjnej: BackendApi:BaseUrl musi być poprawnym adresem HTTPS.");
      }
  }
  ```
  oraz w endpointzie proxy usunąć domyślny fallback do niezabezpieczonego `http://localhost:50086`.

---

### 🟡 Zadanie FE-TEST-1: Rozbudowa Testów Automatycznych `FrontendTests`

- **Lokalizacja:** `tests/FrontendTests/Program.cs`
- **Kroki do wdrożenia:**
  W metodzie `TestFE7_ContentSecurityPolicyHardening` dodać asercje:
  ```csharp
  Assert(programCsContent.Contains("frame-src") && programCsContent.Contains("blob:"), 
      "Dyrektywa frame-src w nagłówku CSP dopuszcza źródła 'self' oraz 'blob:' dla podglądu PDF");
  Assert(programCsContent.Contains("worker-src") && programCsContent.Contains("blob:"), 
      "Dyrektywa worker-src w nagłówku CSP dopuszcza źródła 'self' oraz 'blob:' dla silnika PDF");
  ```
  oraz dodać test sprawdzający, czy w `app.js` podgląd PDF sprawdza `res.ok`, pobiera `arrayBuffer()` i tworzy obiekt `new Blob([arrayBuffer], { type: 'application/pdf' })`.

---

## ⚙️ 3. ZADANIA DLA BACKEND DEVELOPERA (Gemini Backend Dev)

### 🟠 Zadanie BE-RAW-1 (Q-05): Obsługa Błędów w `/api/fs/raw`, Kod `errorId` i Nagłówek `Cache-Control: no-store`

- **Lokalizacja:** `PIM.Backend/Program.cs`
- **Priorytet:** Wysoki
- **Kroki do wdrożenia:**
  Zrefaktoryzować endpoint `/raw` w `PIM.Backend/Program.cs`:
  ```csharp
  api.MapGet("/raw", (HttpContext context, FileSystemService fs, ILogger<Program> logger, string path) =>
  {
      var currentUser = context.Items["User"] as AuthenticatedUser;
      try
      {
          string validatedPath = fs.ValidateAndResolvePath(path, mustExist: true);
          fs.EnsureVisibleTo(validatedPath, currentUser);
          var contentType = fs.GetMimeType(validatedPath);

          // Nagłówki bezpieczeństwa dla serwowanej zawartości (OWASP / F-12)
          context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
          context.Response.Headers.Append("Content-Security-Policy", "sandbox; default-src 'none'");
          context.Response.Headers.Append("Cache-Control", "no-store, no-cache, must-revalidate");

          string ext = Path.GetExtension(validatedPath).ToLowerInvariant();
          if (!inlineSafeExtensions.Contains(ext))
          {
              return Results.File(validatedPath, contentType: "application/octet-stream", fileDownloadName: Path.GetFileName(validatedPath));
          }

          return Results.File(validatedPath, contentType: contentType, enableRangeProcessing: true);
      }
      catch (UnauthorizedAccessException)
      {
          return Results.StatusCode(StatusCodes.Status403Forbidden);
      }
      catch (FileNotFoundException)
      {
          return Results.NotFound(new { success = false, message = "Żądany plik nie został odnaleziony." });
      }
      catch (Exception ex)
      {
          var errorId = Guid.NewGuid().ToString("N")[..8];
          logger.LogError(ex, "Błąd odczytu/strumieniowania pliku w /raw. Path={Path}, ErrorId={ErrorId}", path, errorId);
          return Results.Json(new { success = false, message = $"Błąd odczytu pliku z serwera. Kod błędu: {errorId}", errorId }, statusCode: StatusCodes.Status500InternalServerError);
      }
  });
  ```

---

### 🟠 Zadanie BE-SEARCH-1 (S-01): Blokada Path Traversal w Wyszukiwarce `/api/fs/search`

- **Lokalizacja:** `PIM.Backend/Services/FileSystemService.cs`, `PIM.Backend/Program.cs`
- **Priorytet:** Wysoki
- **Problem:** Przekazanie w parametrze `query` znaków `..` lub separatorów ścieżki w połączeniu ze wzorcem `*{query}*` w systemowej metodzie `EnumerateFileSystemInfos` umożliwiało ucieczkę poza `RootPath`.
- **Kroki do wdrożenia:**
  1. W endpointzie `/search` weryfikować `query` — jeśli zawiera `\`, `/`, `:`, `..`, `\0` lub niedozwolone znaki z `Path.GetInvalidFileNameChars()`, zwracać **HTTP 400 Bad Request**.
  2. W metodzie `FastSearchDirectory` w `FileSystemService.cs` dodać bezwzględne sprawdzenie kotwicy separatora:
     ```csharp
     var canonicalRoot = Path.GetFullPath(rootPath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
     // W pętli enumeracji plików:
     if (!f.FullName.StartsWith(canonicalRoot, StringComparison.OrdinalIgnoreCase))
     {
         continue; // Bezwzględne pominięcie każdego pliku leżącego poza root
     }
     ```

---

### 🟡 Zadanie BE-CACHE-1 (S-04): Dedykowana Pamięć Podręczna Bezpieczeństwa dla Tokenów i Blokad

- **Lokalizacja:** `PIM.Backend/Services/AuthService.cs`, `PIM.Backend/Program.cs`
- **Priorytet:** Średni
- **Kroki do wdrożenia:**
  Zabezpieczyć wpisy unieważnionych tokenów (`jti`) przed usunięciem w wyniku zalania pamięci cache (Cache Eviction DoS), ustawiając priorytet:
  ```csharp
  var cacheOptions = new MemoryCacheEntryOptions
  {
      AbsoluteExpirationRelativeToNow = ttl,
      Priority = CacheItemPriority.NeverRemove
  };
  _cache.Set(cacheKey, true, cacheOptions);
  ```

---

## 🛡️ 4. WYTYCZNE DLA AUDYTORA SECURITY & QA (Claude Code - READ-ONLY)

1. **Tryb Działania:** Agent działa w **ścisłym trybie READ-ONLY** (`permission_mode: "plan"`).
2. **Kryteria Akceptacji Wdrożenia:**
   - [ ] Rozwiązanie kompiluje się czysto: `dotnet build PIM.sln` zwraca 0 błędów i 0 ostrzeżeń.
   - [ ] Wszystkie testy automatyczne w obu projektach testowych przechodzą:
     - `dotnet run --project tests/BackendTests/BackendTests.csproj` -> Wszystkie PASS.
     - `dotnet run --project tests/FrontendTests/FrontendTests.csproj` -> Wszystkie PASS.
   - [ ] Podgląd PDF:
     - Nagłówek CSP zawiera `frame-src 'self' blob:; worker-src 'self' blob:;`.
     - Skrypt `app.js` pobiera bufor przez `arrayBuffer()`, tworzy `new Blob(..., { type: 'application/pdf' })` i obsługuje kody błędu.
     - W konsoli brak ostrzeżeń CSP dotyczących blokowania zasobów `blob:`.
   - [ ] Wyszukiwarka: Próba przesłania `query=..\..\` zwraca kod HTTP 400 i nie ujawnia plików zewnętrznych.
   - [ ] Obliczanie głębokości folderów (`getItemDepth`) działa prawidłowo bez fizycznej ścieżki `rootPath`.
   - [ ] Sporządzenie zaktualizowanego raportu końcowego w `specs/qa_security_report.md`.
