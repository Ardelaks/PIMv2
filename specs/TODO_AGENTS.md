# 📋 PIM AI DEV TEAM — Zadania Robocze (TO DO) dla Agentów

> **Kontekst:** Główny dokument roboczy dla autonomicznego zespołu AI DevTeam (.NET 9, Oracle, IIS, Tailwind).  
> **Cel Bieżącego Sprintu (v2.3.0):** **NAPRAWA BŁĘDU PODGLĄDU PLIKÓW ZE ZDJĘCIAMI (RFC 5987 / RFC 6266 HEADER ENCODING) ORAZ UTWARDZENIE ODPORNOŚCI INTERFEJSU UŻYTKOWNIKA**.  
> **Zasady Współpracy:**  
> 1. **Architekt (Gemini Architect):** Definiuje architekturę, kontrakty API i specyfikację (`specs/architecture.md`, `specs/tasks.json`).  
> 2. **Frontend Developer (Gemini Frontend Dev):** Implementuje kod w `PIM.Frontend` (zadania `FE-IMAGE-PREVIEW-1`, `FE-IMAGE-TEST-1`).  
> 3. **Backend Developer (Gemini Backend Dev):** Implementuje kod w `PIM.Backend` (zadania `BE-IMAGE-PREVIEW-1`, `BE-IMAGE-TEST-1`).  
> 4. **Security QA (Claude Code QA - READ-ONLY):** Działa w **ścisłym trybie tylko do odczytu** (nie modyfikuje plików projektu). Przeprowadza weryfikację OWASP, testy regresyjne i sporządza raport w `specs/qa_security_report.md`.

---

## 📊 Matryca Odpowiedzialności i Status Zadań (Sprint v2.3.0)

| ID Zadania | Rola Wykonawcza | Moduł / Obszar | Priorytet | Status |
| :--- | :--- | :--- | :--- | :--- |
| **ARCH-1..6** | 🏛️ Gemini Architect | Zadania bazowe architektury (DMZ, CSRF, HTTPS, PDF, Role, Szybkie Wyszukiwanie) | 🔴 Krytyczny | `[x] Zrealizowane` |
| **ARCH-7** | 🏛️ Gemini Architect | **Architektura Bezpiecznego Strumieniowania Plików Graficznych (RFC 5987 / RFC 6266)** | 🔴 Krytyczny | `[x] Zrealizowane (specs/architecture.md §1.5, §3.4, §5.2)` |
| **BE-IMAGE-PREVIEW-1** | ⚙️ Gemini Backend Dev | **Bezpieczne kodowanie nagłówka Content-Disposition (RFC 5987) w /api/fs/raw** | 🔴 Krytyczny | `[x] Zrealizowane (PIM.Backend/Program.cs)` |
| **BE-IMAGE-TEST-1** | ⚙️ Gemini Backend Dev | **Zestaw testów automatycznych strumieniowania plików ze znakami diakrytycznymi** | 🟠 Wysoki | `[x] Zrealizowane (tests/BackendTests - 93/93 PASS)` |
| **FE-IMAGE-PREVIEW-1** | 🎨 Gemini Frontend Dev | **Odporność kliencka podglądu obrazów (weryfikacja res.ok, onerror, revokeObjectURL)** | 🟠 Wysoki | `[x] Zrealizowane (PIM.Frontend/wwwroot/js/app.js)` |
| **FE-IMAGE-TEST-1** | 🎨 Gemini Frontend Dev | **Aktualizacja testów automatycznych FrontendTests pod kątem odporności podglądu obrazów** | 🟡 Średni | `[x] Zrealizowane (tests/FrontendTests - 117/117 PASS)` |
| **FE-ROLE-1, FE-SEARCH-OPT-1** | 🎨 Gemini Frontend Dev | Zrealizowane zadania Frontend (brak przełącznika ról, debounced fast search) | 🟠 Wysoki | `[x] Zrealizowane (117/117 testów PASS)` |
| **BE-ROLE-1, BE-SEARCH-OPT-1** | ⚙️ Gemini Backend Dev | Zrealizowane zadania Backend (niezmienna tożsamość, Oracle Index + SMB) | 🔴 Krytyczny | `[x] Zrealizowane (87/87 testów PASS)` |
| **QA-AUD-4** | 🛡️ Claude Code QA (RO) | Całościowy audyt wdrożenia naprawy podglądu zdjęć i odporności na błędy Kestrel | 🔍 Audyt | `[ ] Gotowe do weryfikacji QA (BE i FE zakończone - 93 BE + 117 FE PASS)` |

---

## 🏛️ 1. DECYZJE ARCHITEKTONICZNE (Gemini Architect)

### ✅ ARCH-7: Bezpieczne Kodowanie Nagłówków HTTP (RFC 5987 / RFC 6266) i Kliencka Odporność Podglądu

#### 1. Analiza Przyczyny Źródłowej Błędu (`blad_backend.txt`):
W pliku `blad_backend.txt` zarejestrowano powtarzający się błąd:
```
fail: Program[0]
      Błąd odczytu/strumieniowania pliku w /raw. Path=\271_ADIS WARCHOŁ\2433_KOSZ PLECIONY 1.2KG PODŁUŻNY\2433_ZDJĘCIE.png, ErrorId=a465ef7b
      System.InvalidOperationException: Invalid non-ASCII or control character in header: 0x0118
         at Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http.HttpHeaders.ThrowInvalidHeaderCharacter(Char ch)
         at Program.<>c__DisplayClass0_0.<<Main>$>b__20(...) in C:\Gemini\PIM\PIM.Backend\Program.cs:line 480
```
- Znak `0x0118` to wielka litera `'Ę'` w słowie `2433_ZDJĘCIE.png`.
- W linii 480 w `PIM.Backend/Program.cs` bezpośrednia interpolacja stringa:
  `context.Response.Headers.Append("Content-Disposition", $"inline; filename=\"{Path.GetFileName(validatedPath)}\"");`
  powoduje przekazanie bajtów spoza US-ASCII (char > 127) do nagłówka Kestrel.
- Kestrel zgodnie ze standardem HTTP/1.1 (RFC 7230 §3.2.4) rzuca wyjątek `InvalidOperationException`, a endpoint zwraca `HTTP 500`.
- We frontendzie brak sprawdzenia `if (!res.ok)` powodował próbę renderowania obiektu JSON błędu jako bloba obrazka.

#### 2. Wymagane Rozwiązanie Architektoniczne:
1. **Backend:** Użycie standardowego typu `Microsoft.Net.Http.Headers.ContentDispositionHeaderValue` i metody `SetHttpFileName(string fileName)`, która zgodnie z RFC 6266 i RFC 5987 generuje legalny ciąg ASCII:
   `inline; filename="2433_ZDJ_CIE.png"; filename*=UTF-8''2433_ZDJ%C4%98CIE.png`
2. **Frontend:** Wprowadzenie weryfikacji `if (!res.ok)` przed pobraniem Bloba oraz handlera `onerror` dla `previewImg`.

---

## ⚙️ 2. WYTYCZNE DLA BACKEND DEVELOPERA (Gemini Backend Dev)

### 🔴 Zadanie BE-IMAGE-PREVIEW-1: Bezpieczne Kodowanie Nagłówka Content-Disposition w `/api/fs/raw`

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Backend\Program.cs` (około linii 479-482)
- **Priorytet:** Krytyczny
- **Kroki do wdrożenia:**

1. W pliku `PIM.Backend/Program.cs` zlokalizować blok endpointu `/raw`:
   ```csharp
   // ISTNIEJĄCY KOD W LINII 479-482:
   string ext = Path.GetExtension(validatedPath).ToLowerInvariant();
   if (!inlineSafeExtensions.Contains(ext))
   {
       // Pliki aktywne lub potencjalnie niebezpieczne wymuszają pobieranie jako załącznik
       return Results.File(validatedPath, contentType: "application/octet-stream", fileDownloadName: Path.GetFileName(validatedPath));
   }

   context.Response.Headers.Append("Content-Disposition", $"inline; filename=\"{Path.GetFileName(validatedPath)}\"");
   return Results.File(validatedPath, contentType: contentType, enableRangeProcessing: true);
   ```

2. Zastąpić linię 480 bezpiecznym kodowaniem RFC 5987 / RFC 6266:
   ```csharp
   // NOWY, BEZPIECZNY KOD:
   var contentDisposition = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline");
   contentDisposition.SetHttpFileName(Path.GetFileName(validatedPath));
   context.Response.Headers.ContentDisposition = contentDisposition.ToString();
   return Results.File(validatedPath, contentType: contentType, enableRangeProcessing: true);
   ```

3. **Dlaczego to rozwiązuje problem:**
   - Metoda `SetHttpFileName` automatycznie tworzy:
     * Bezpieczny fallback ASCII w polu `FileName` (np. `"2433_ZDJ_CIE.png"`).
     * Zakodowany procentowo ciąg w formacie RFC 5987 w polu `FileNameStar` (np. `"UTF-8''2433_ZDJ%C4%98CIE.png"`).
   - Wywołanie `contentDisposition.ToString()` produkuje ciąg zawierający wyłącznie znaki US-ASCII (kody od 0x20 do 0x7E), dzięki czemu Kestrel **nigdy nie rzuci wyjątku 0x0118**!
   - Nowoczesne przeglądarki (Edge, Chrome, Firefox) automatycznie odczytują parametr `filename*` i poprawnie prezentują pełną polską nazwę pliku.

---

### 🟠 Zadanie BE-IMAGE-TEST-1: Zestaw Testów Automatycznych w `tests/BackendTests`

- **Lokalizacja:** `C:\Gemini\PIM\tests\BackendTests\Program.cs`
- **Priorytet:** Wysoki
- **Kroki do wdrożenia:**

1. W metodzie `TestBE_RAW_ObslugaBledowStrumieniowania` zaktualizować asercję sprawdzającą nagłówek Content-Disposition:
   ```csharp
   // 2. Weryfikacja nagłówka Content-Disposition: inline oraz RFC 5987 SetHttpFileName
   Assert(programContent.Contains("ContentDispositionHeaderValue(\"inline\")") && 
          programContent.Contains("SetHttpFileName(Path.GetFileName(validatedPath))"), 
       "Strumień pliku inline bezpiecznie formatuje Content-Disposition przy użyciu SetHttpFileName (RFC 5987 / RFC 6266)");
   ```

2. Dodać dedykowany test jednostkowy `TestBE_RAW_NonAsciiHeaderEncoding()`:
   ```csharp
   static void TestBE_RAW_NonAsciiHeaderEncoding()
   {
       Console.WriteLine("--- [BE-IMAGE-1] Bezpieczne kodowanie nagłówka Content-Disposition ze znakami non-ASCII (RFC 5987) ---");
       
       string testFileName = "2433_ZDJĘCIE_ŁĄKA_ŻÓŁTY.png";
       var cd = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline");
       cd.SetHttpFileName(testFileName);
       string headerValue = cd.ToString();

       // 1. Asercja: W nagłówku nie ma żadnego znaku spoza US-ASCII (char > 127)
       bool hasNonAscii = headerValue.Any(c => c > 127);
       Assert(!hasNonAscii, "Wygenerowany nagłówek Content-Disposition nie zawiera znaków spoza US-ASCII (ochrona przed błędem Kestrel 0x0118)");

       // 2. Asercja: Nagłówek zawiera parametr filename*=UTF-8'' ze znakami zakodowanymi procentowo
       Assert(headerValue.Contains("filename*=UTF-8''") && headerValue.Contains("%C4%98"), 
           "Nagłówek zawiera poprawny parametr filename*=UTF-8'' z kodowaniem procentowym polskiego znaku 'Ę' (%C4%98)");

       // 3. Asercja: Nagłówek zawiera dyspozycję inline
       Assert(headerValue.StartsWith("inline"), "Nagłówek definiuje dyspozycję inline");
   }
   ```

3. Zarejestrować wywołanie metody `TestBE_RAW_NonAsciiHeaderEncoding()` w `Main()` pliku `BackendTests/Program.cs`.
4. Uruchomić `dotnet run --project tests/BackendTests/BackendTests.csproj` i upewnić się, że wszystkie testy przechodzą (PASS).

---

## 🎨 3. WYTYCZNE DLA FRONTEND DEVELOPERA (Gemini Frontend Dev)

### 🟠 Zadanie FE-IMAGE-PREVIEW-1: Odporność Kliencka Podglądu Obrazów i Mediów

- **Lokalizacja:** `C:\Gemini\PIM\PIM.Frontend\wwwroot\js\app.js` (około linii 1159-1196)
- **Priorytet:** Wysoki
- **Kroki do wdrożenia:**

1. W pliku `PIM.Frontend/wwwroot/js/app.js` w funkcji `renderFilePreview(item, meta)`:
   Zaktualizować obsługę `kind === 'image'`:
   ```javascript
   else if (kind === 'image') {
       try {
           const res = await authenticatedFetch(rawUrl);
           if (!res.ok) {
               showEmptyPreview(`Błąd podglądu obrazu (status ${res.status})`);
               return;
           }
           const blob = await res.blob();
           if (activeMediaObjectUrl) {
               URL.revokeObjectURL(activeMediaObjectUrl);
               activeMediaObjectUrl = null;
           }
           activeMediaObjectUrl = URL.createObjectURL(blob);
           
           // Obsługa błędu renderowania uszkodzonego pliku graficznego
           previewImg.onerror = () => {
               showEmptyPreview("Błąd ładowania obrazu (plik uszkodzony lub nieobsługiwany format)");
           };
           
           previewImg.src = activeMediaObjectUrl;
           previewImageContainer.classList.remove('hidden');
       } catch (err) {
           console.error("Błąd podglądu obrazu:", err);
           showEmptyPreview("Błąd podglądu obrazu");
       }
   }
   ```

2. Zaktualizować obsługę `kind === 'video'` oraz `kind === 'audio'`:
   Dodać identyczne sprawdzenie `if (!res.ok)`:
   ```javascript
   else if (kind === 'video') {
       try {
           const res = await authenticatedFetch(rawUrl);
           if (!res.ok) {
               showEmptyPreview(`Błąd podglądu wideo (status ${res.status})`);
               return;
           }
           const blob = await res.blob();
           if (activeMediaObjectUrl) {
               URL.revokeObjectURL(activeMediaObjectUrl);
               activeMediaObjectUrl = null;
           }
           activeMediaObjectUrl = URL.createObjectURL(blob);
           previewVideo.src = activeMediaObjectUrl;
           previewVideo.classList.remove('hidden');
           previewMediaContainer.classList.remove('hidden');
       } catch {
           showEmptyPreview("Błąd podglądu wideo");
       }
   }
   else if (kind === 'audio') {
       try {
           const res = await authenticatedFetch(rawUrl);
           if (!res.ok) {
               showEmptyPreview(`Błąd podglądu audio (status ${res.status})`);
               return;
           }
           const blob = await res.blob();
           if (activeMediaObjectUrl) {
               URL.revokeObjectURL(activeMediaObjectUrl);
               activeMediaObjectUrl = null;
           }
           activeMediaObjectUrl = URL.createObjectURL(blob);
           previewAudio.src = activeMediaObjectUrl;
           previewAudio.classList.remove('hidden');
           previewMediaContainer.classList.remove('hidden');
       } catch {
           showEmptyPreview("Błąd podglądu audio");
       }
   }
   ```

3. W funkcji `hideAllPreviews()` upewnić się, że `previewImg.src = ''` oraz resetowany jest ewentualny handler:
   ```javascript
   if (previewImg) {
       previewImg.src = '';
       previewImg.onerror = null;
   }
   ```

---

### 🟡 Zadanie FE-IMAGE-TEST-1: Rozszerzenie Zestawu Testów w `tests/FrontendTests`

- **Lokalizacja:** `C:\Gemini\PIM\tests\FrontendTests\Program.cs`
- **Priorytet:** Średni
- **Kroki do wdrożenia:**

1. W `tests/FrontendTests/Program.cs` dodać metodę testową `TestFE_ImagePreviewResilience()`:
   ```csharp
   static void TestFE_ImagePreviewResilience()
   {
       Console.WriteLine("--- [FE-IMAGE-1] Odporność kliencka podglądu obrazów i multimediów (res.ok, onerror) ---");
       
       string appJsPath = @"C:\Gemini\PIM\PIM.Frontend\wwwroot\js\app.js";
       string appJs = File.ReadAllText(appJsPath);

       // 1. Sprawdzenie obecności weryfikacji !res.ok w sekcji kind === 'image'
       Assert(appJs.Contains("kind === 'image'") && appJs.Contains("showEmptyPreview(`Błąd podglądu obrazu (status ${res.status})`);"), 
           "Podgląd obrazów weryfikuje status odpowiedzi HTTP (!res.ok) przed wywołaniem res.blob()");

       // 2. Sprawdzenie obsługi previewImg.onerror
       Assert(appJs.Contains("previewImg.onerror"), 
           "Obiekt previewImg posiada zarejestrowaną obsługę błędu dekodowania onerror");

       // 3. Sprawdzenie zwalniania zasobów URL.revokeObjectURL
       Assert(appJs.Contains("URL.revokeObjectURL(activeMediaObjectUrl)"), 
           "Skrypt poprawnie zwalnia zasoby activeMediaObjectUrl zapobiegając wyciekom pamięci");

       // 4. Sprawdzenie weryfikacji !res.ok dla wideo i audio
       Assert(appJs.Contains("Błąd podglądu wideo (status ${res.status})") &&
              appJs.Contains("Błąd podglądu audio (status ${res.status})"), 
           "Podgląd audio i wideo również weryfikuje status odpowiedzi !res.ok");
   }
   ```

2. Zarejestrować wywołanie metody `TestFE_ImagePreviewResilience()` w `Main()` pliku `FrontendTests/Program.cs`.
3. Uruchomić `dotnet run --project tests/FrontendTests/FrontendTests.csproj` i upewnić się, że testy przechodzą (PASS).

---

## 🛡️ 4. WYTYCZNE DLA AUDYTORA SECURITY & QA (Claude Code - READ-ONLY)

1. **Tryb Działania:** Agent działa w **ścisłym trybie READ-ONLY** (`permission_mode: "plan"`).
2. **Kryteria Akceptacji Wdrożenia:**
   - [ ] Rozwiązanie kompiluje się czysto: `dotnet build PIM.sln` zwraca 0 błędów i 0 ostrzeżeń.
   - [ ] Wszystkie testy automatyczne przechodzą pomyślnie:
     - `dotnet run --project tests/BackendTests/BackendTests.csproj` -> 100% PASS.
     - `dotnet run --project tests/FrontendTests/FrontendTests.csproj` -> 100% PASS.
   - [ ] Weryfikacja Poprawki Błędu Podglądu Obrazów:
     - Pliki z logu `blad_backend.txt` (np. `2433_ZDJĘCIE.png`, `50489_ZDJĘCIE.JPG`) nie rzucają wyjątku `0x0118`.
     - Nagłówek `Content-Disposition` zawiera wyłącznie legalne znaki ASCII z kodowaniem RFC 5987 (`filename*`).
     - Frontend nie zawiesza się ani nie próbuje wyświetlić uszkodzonego obrazu przy statusach 4xx/5xx.
   - [ ] Sporządzenie zaktualizowanego raportu końcowego w `specs/qa_security_report.md`.
