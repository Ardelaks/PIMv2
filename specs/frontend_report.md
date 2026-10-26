# 🎨 Raport Realizacji Prac Frontendowych i Bramy DMZ — PIM.Frontend

**Rola:** Doświadczony Programista Frontendu (Senior Frontend & UI/UX Engineer — HTML5 / Vanilla JS / Tailwind / ASP.NET Core Reverse Proxy)  
**Projekt:** PIM (Product Information Management)  
**Wersja:** 2.1.0 (Naprawa Podglądu PDF i Wzmocnienia Produkcyjne)  
**Data realizacji:** 26 października 2026  
**Status:** ✅ Wszystkie zadania frontendowe (FE-1 do FE-8, FE-PDF-1, FE-DEPTH-1, FE-HTTPS-1, FE-TEST-1) zostały w pełni zaimplementowane i pomyślnie zweryfikowane testami automatycznymi (**93/93 passed, 0 failed**). Solucja kompiluje się bez błędów i ostrzeżeń.

---

## 🎯 1. Cel i Zakres Realizacji Prac

Głównym celem sprintu była realizacja zgłoszenia architektonicznego:
> **"ZAPOZNAJ SIĘ Z DANYMI W SPECS. NAPRAW BŁĄD PODGLĄDU pdf"**

oraz usunięcie krytycznych regresji zidentyfikowanych w audycie QA (`Q-01`, `Q-02`, `S-06`) przy jednoczesnym zachowaniu i utwardzeniu wszystkich bazowych mechanizmów bezpieczeństwa frontendu (zadania `FE-1` do `FE-8`).

### 🔴 Analiza Przyczyny Źródłowej Błędu Podglądu PDF (RCA — Root Cause Analysis)
1. **Naruszenie Content-Security-Policy (CSP) w elemencie `<iframe>` (`Q-02`):**
   - W zadaniu `FE-7` polityka CSP została zaostrzona (`script-src 'self'`), jednak nagłówek nie definiował dyrektywy `frame-src`. Zgodnie ze specyfikacją W3C CSP przeglądarka wycofywała się do dyrektywy `default-src 'self'`.
   - Źródło `'self'` zezwala wyłącznie na ten sam protokół, host i port — **nie zezwala na schemat `blob:` w ramkach `<iframe>`**.
   - W efekcie próba osadzenia wygenerowanego w JavaScript adresu `blob:http://...` w ramce `#preview-pdf-frame` była natychmiast blokowana przez silnik przeglądarki komunikatem:
     `Refused to frame 'blob:...' because it violates the following Content Security Policy directive: "default-src 'self'". Note that 'frame-src' was not explicitly set, so 'default-src' is used as a fallback.`
2. **Kliencka obsługa strumienia i wycieki pamięci w `app.js`:**
   - Wywołanie `res.blob()` w przypadku błędów HTTP (np. 401, 403, 404, 500) pobierało komunikat błędu JSON (`{"success":false,"message":"..."}`) jako bufor binarny. Brakowało asercji `res.ok`, przez co uszkodzony plik był przekazywany do renderera PDF.
   - Tworzony obiekt Blob nie posiadał jawnie zadeklarowanego typu MIME `application/pdf`.
   - Brakowało czyszczenia pamięci (`URL.revokeObjectURL`) oraz resetowania ramki `previewPdfFrame.src = 'about:blank'` w funkcji `hideAllPreviews()`, co powodowało wycieki pamięci i utrzymywanie otwartego kontekstu wbudowanego silnika PDF.
3. **Regresja obliczania głębokości folderów (`Q-01`):**
   - Usunięcie `rootPath` z endpointu `/api/fs/version` w ramach eliminacji wycieków ścieżek UNC (BE-7) spowodowało, że zmienna `rootPath` po stronie klienta była pusta (`""`).
   - Funkcje `getItemDepth` oraz `getRelativePathFromRoot` opierały się na prefiksie `rootPath`. Gdy był pusty, `getItemDepth` zwracało stale 0 dla każdego folderu, co blokowało wyświetlanie przycisku "Wgraj plik" (`#btn-upload`) oraz uniemożliwiało wybór typu pliku na poziomie produktu.

---

## 📁 2. Zestawienie Zmodyfikowanych i Utworzonych Plików

| Ścieżka pliku | Status | Zakres zmian i odpowiedzialność |
| :--- | :--- | :--- |
| `PIM.Frontend/Program.cs` | Zmodyfikowany | • Dodanie dyrektyw `frame-src 'self' blob:;` oraz `worker-src 'self' blob:;` do nagłówka CSP (**FE-PDF-1**)<br/>• Wymuszenie HTTPS dla `BackendApi:BaseUrl` w środowisku produkcyjnym i eliminacja niezabezpieczonego fallbacku do `http://localhost` (**FE-HTTPS-1** / S-06)<br/>• Wymuszenie nagłówka `Cache-Control: no-store, no-cache, must-revalidate` dla odpowiedzi API Gateway<br/>• Odrzucanie nagłówków hop-by-hop (`Connection`, `Transfer-Encoding`) przy przekazywaniu żądań<br/>• Utrzymanie translacji ciasteczka `__Host-pim` na `Bearer JWT` i ochrona CSRF `X-Requested-With: pim` |
| `PIM.Frontend/wwwroot/js/app.js` | Zmodyfikowany | • Nowa implementacja podglądu PDF w `renderFilePreview`: asercja `res.ok`, pobranie `res.arrayBuffer()`, jawna instancjacja `new Blob([arrayBuffer], { type: 'application/pdf' })`, rejestracja `activeMediaObjectUrl` (**FE-PDF-1**)<br/>• Czyszczenie ramki `previewPdfFrame.src = 'about:blank'` i zwalnianie `URL.revokeObjectURL` w `hideAllPreviews()` (**FE-PDF-1**)<br/>• Nowe implementacje `getItemDepth(p)` i `getRelativePathFromRoot(p)` niezależne od `rootPath` (**FE-DEPTH-1**)<br/>• Bezpieczna obsługa `getParentFolderPath` dla ścieżek względnych<br/>• Utrzymanie `sanitizeOrFail` z DOMPurify (fail-closed), czystych zdarzeń `addEventListener` i autentykacji bez tokenu w JS |
| `PIM.Frontend/wwwroot/index.html` | Zweryfikowany | • Brak skryptów inline (Zero Inline JS)<br/>• Brak atrybutów zdarzeń inline (`onsubmit`, `onclick`)<br/>• Kontener `<iframe id="preview-pdf-frame">` zoptymalizowany pod bezpieczny podgląd PDF |
| `PIM.Frontend/web.config` | Zweryfikowany | • Hosting `inprocess`, `requestFiltering` (allowUnlisted="false", tylko GET/HEAD/POST), usunięcie `Server` i `X-Powered-By`, blokada `.pdb` i `.map`, ukrycie `logs` |
| `tests/FrontendTests/Program.cs` | Zmodyfikowany | • Dodanie asercji dla `frame-src` i `worker-src` w CSP (**FE-TEST-1**)<br/>• Dodanie metody `TestFE_PdfPreviewAndDepthHardening`: weryfikacja obsługi bloba PDF, cyklu życia `about:blank` i `revokeObjectURL`, obliczania głębokości bez `rootPath` oraz asercji HTTPS w produkcji (rozszerzenie pokrycia z 77 do **93 testów PASS**) |
| `specs/tasks.json` | Zmodyfikowany | • Aktualizacja statusu zadań `FE-PDF-1`, `FE-DEPTH-1`, `FE-HTTPS-1`, `FE-TEST-1` na `Completed` |
| `specs/TODO_AGENTS.md` | Zmodyfikowany | • Aktualizacja matrycy wykonawczej zespołu roboczego AI Dev Team |
| `TODO_AGENTS.md` | Zmodyfikowany | • Aktualizacja głównego rejestru TO DO projektu |
| `specs/frontend_report.md` | Zaktualizowany | • Niniejszy całościowy raport implementacji i weryfikacji frontendowej |

---

## 🛠️ 3. Szczegółowy Opis Wdrożonych Zadań

### 🔴 Zadanie FE-PDF-1 (Q-02): Bezpieczny Podgląd Dokumentów PDF
1. **Rozbudowa nagłówka Content-Security-Policy w `PIM.Frontend/Program.cs`:**
   Do middleware nagłówków bezpieczeństwa wprowadzono jawne reguły zezwalające na ramki oraz procesy Web Worker operujące na URI schematu `blob:`:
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
   - `frame-src 'self' blob:;` — umożliwia załadowanie `blob:https://...` do elementu `<iframe id="preview-pdf-frame">`.
   - `worker-src 'self' blob:;` — zapewnia pełną kompatybilność z silnikami renderowania Chromium PDF oraz bibliotekami typu PDF.js korzystającymi z wątków Web Worker.

2. **Refaktoryzacja obsługi binarnej PDF w `wwwroot/js/app.js` (`renderFilePreview`):**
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
   - Weryfikacja `!res.ok` zapobiega ładowaniu odpowiedzi błędów JSON do podglądu PDF.
   - Pobieranie danych przez `res.arrayBuffer()` i jawna konstrukcja `new Blob([arrayBuffer], { type: 'application/pdf' })` gwarantuje poprawny typ MIME dla silnika przeglądarki.
   - Zwolnienie poprzedniego `activeMediaObjectUrl` przed utworzeniem nowego zapobiega wyciekom pamięci w sesji SPA.

3. **Cykl życia zasobów w `hideAllPreviews()`:**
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
   - `previewPdfFrame.src = 'about:blank'` natychmiast zwalnia instancję wbudowanego czytnika PDF w przeglądarce.
   - `URL.revokeObjectURL` zwalnia zarezerwowane bloki pamięci RAM.

---

### 🟠 Zadanie FE-DEPTH-1 (Q-01): Niezależne Obliczanie Głębokości Folderu i Widoczność Uploadu
1. **Nowe funkcje pomocnicze w `app.js`:**
   ```javascript
   // Helper: Extract Parent Folder Path from UNC or local path
   function getParentFolderPath(fullPath) {
       if (!fullPath || fullPath === '\\' || fullPath === '/') return '\\';
       const normalized = fullPath.replace(/\\/g, '/').replace(/\/+$/, '');
       const lastSlash = normalized.lastIndexOf('/');
       if (lastSlash < 0) return '\\';
       if (lastSlash === 0) return '\\';
       return normalized.substring(0, lastSlash).replace(/\//g, '\\');
   }

   // Helper: Compute Relative Path from Root
   function getRelativePathFromRoot(p) {
       return p || '\\';
   }

   // Helper: Compute Item Folder Depth (Root = 0, Producent = 1, Produkt = 2)
   function getItemDepth(p) {
       return p ? p.split(/[\\/]+/).filter(Boolean).length : 0;
   }
   ```
2. **Efekt wdrożenia:**
   - Obliczanie głębokości opiera się bezpośrednio na liczbie segmentów ścieżki względnej (`p.split(/[\\/]+/).filter(Boolean).length`):
     - `\` lub `""` ➔ głębokość **0** (katalog główny).
     - `\PRODUCENT` ➔ głębokość **1** (producent).
     - `\PRODUCENT\1001` ➔ głębokość **2** (towar).
   - Przycisk `#btn-upload` poprawnie pojawia się dla użytkownika z rolą `admin` w folderach producenta (głębokość 1) i towaru (głębokość >= 2).
   - Formularz uploadu poprawnie aktywuje listę wyboru typów załączników (`#type-container`) dla głębokości >= 2.
   - Eliminacja zależności od zmiennej `rootPath` zachowuje pełne maskowanie fizycznych ścieżek UNC serwera plikowego (wymóg BE-7).

---

### 🟡 Zadanie FE-HTTPS-1 (S-06): Wymuszenie HTTPS dla Połączeń Gateway ➔ Backend
1. **Startup Guard w `PIM.Frontend/Program.cs`:**
   ```csharp
   var configuredBackendBaseUrl = app.Configuration["BackendApi:BaseUrl"];
   if (app.Environment.IsProduction())
   {
       if (string.IsNullOrWhiteSpace(configuredBackendBaseUrl) || 
           !Uri.TryCreate(configuredBackendBaseUrl, UriKind.Absolute, out var uri) || 
           uri.Scheme != Uri.UriSchemeHttps)
       {
           throw new InvalidOperationException(
               "Krytyczny błąd konfiguracji produkcyjnej: BackendApi:BaseUrl musi być poprawnym adresem HTTPS.");
       }
   }
   ```
2. **Eliminacja niebezpiecznych fallbacków:**
   - W `AddHttpClient`: w środowisku produkcyjnym brak adresu HTTPS natychmiast rzuca wyjątek.
   - W punkcie wejścia proxy `/api/fs/{**catchAll}`: usunięto operator `?? "http://localhost:50086"`, gwarantując, że brama na produkcji nigdy nie połączy się po nieszyfrowanym protokole HTTP.

---

### 🔹 Podsumowanie Zrealizowanych Zadań Bazowych (FE-1 do FE-8)
- **FE-1 (DOMPurify Fail-Closed):** Funkcja `sanitizeOrFail` rzuca błąd w przypadku braku lub niedostępności sanitizera. Brak jakichkolwiek fallbacków do `rawHtml`.
- **FE-2 (Ekstrakcja Inline JS):** Plik `index.html` nie posiada ani jednego bloku kodu w `<script>` — pełna logika aplikacji zawarta jest w pliku `wwwroot/js/app.js`.
- **FE-3 (Czyste listenery addEventListener):** Wyeliminowano wszystkie atrybuty zdarzeń `onsubmit` i `onclick` ze znaczników HTML; formularze, tabela, paginacja i przyciski obsługiwane są przez listenery w `app.js`.
- **FE-4 (Usunięcie tokenu z sessionStorage):** `sessionStorage` przechowuje wyłącznie profil użytkownika (`username`, `role`, `nopr`). Brak tokenu w pamięci JS; zapytania `fetch` korzystają z `credentials: 'same-origin'`.
- **FE-5 (Ochrona CSRF):** Wszystkie metody mutujące (`POST`, `PUT`, `PATCH`, `DELETE`) wysyłają nagłówek `X-Requested-With: pim`, weryfikowany w `Program.cs` z natychmiastowym statusem **403 Forbidden**.
- **FE-6 (Translacja ciasteczka __Host-pim):** Brama przechwytuje `/login`, wycina `token` z JSON, ustawia ciasteczko `__Host-pim` (`HttpOnly, Secure, SameSite=Strict, Path=/`), wstrzykuje nagłówek `Authorization: Bearer` do zapytań backendowych i czyści ciasteczko przy `/logout` lub 401.
- **FE-7 (Zaostrzenie CSP):** Brak `'unsafe-inline'` w dyrektywie `script-src`.
- **FE-8 (IIS web.config):** Moduł `inprocess`, `requestFiltering` z blokadą czasowników innych niż GET, HEAD, POST, ukrycie logów i symboli `.pdb`, usunięcie nagłówków serwera.

---

## 🧪 4. Wyniki Testów Automatycznych (FrontendTests)

Uruchomiono pełen zestaw testów automatycznych `tests/FrontendTests/FrontendTests.csproj`:

```text
================================================================================
        PIM.Frontend - ZESTAW TESTÓW BEZPIECZEŃSTWA I POPRAWNOŚCI (FE-1 do FE-8)
================================================================================

--- [FE-1] Sanityzacja HTML fail-closed przy użyciu DOMPurify ---
  [PASS] Plik wwwroot/js/app.js istnieje
  [PASS] Zdefiniowano funkcję pomocniczą sanitizeOrFail
  [PASS] sanitizeOrFail weryfikuje obecność i wsparcie DOMPurify
  [PASS] sanitizeOrFail rzuca wyjątek Error w przypadku braku sanitizera (Fail-Closed)
  [PASS] sanitizeOrFail zwraca wyłącznie wynik DOMPurify.sanitize
  [PASS] Brak jakichkolwiek niebezpiecznych fallbacków do niesanitized HTML
  [PASS] renderWordPreview przekazuje wynik konwersji do sanitizeOrFail
  [PASS] renderWordPreview w bloku catch wyświetla bezpieczny komunikat 'Błąd podglądu'
  [PASS] renderExcelSheet przekazuje wygenerowaną tabelę do sanitizeOrFail
  [PASS] renderExcelPreview w bloku catch wyświetla bezpieczny komunikat 'Błąd podglądu'
  [PASS] updatePreviewAndMeta sanityzuje opisy towarów z Oracle przez sanitizeOrFail
  [PASS] updatePreviewAndMeta obsługuje błędy sanityzacji bezpiecznym komunikatem błędu

--- [FE-2] Ekstrakcja inline JS z index.html do wwwroot/js/app.js ---
  [PASS] Plik wwwroot/index.html istnieje
  [PASS] index.html zawiera referencję <script src="js/app.js"></script>
  [PASS] Plik index.html nie zawiera żadnych bloków inline JavaScript (każdy <script> posiada src)
  [PASS] Plik wwwroot/js/app.js zawiera kompletną logikę aplikacji (>20 KB)

--- [FE-3] Zastąpienie zdarzeń inline listenerami addEventListener ---
  [PASS] Plik index.html nie zawiera żadnych atrybutów zdarzeń inline (onsubmit, onclick, etc.)
  [PASS] Formularz logowania obsługiwany przez loginForm.addEventListener('submit')
  [PASS] Formularz uploadu obsługiwany przez uploadForm.addEventListener('submit')
  [PASS] Przycisk wylogowania zarejestrowany przez addEventListener('click')
  [PASS] Przycisk wgrania pliku zarejestrowany przez addEventListener('click')
  [PASS] Przełącznik ról zarejestrowany przez addEventListener('click')
  [PASS] Wiersze tabeli plików zarejestrowane przez row.addEventListener('click')
  [PASS] Dwuklik na katalogu zarejestrowany przez row.addEventListener('dblclick')
  [PASS] Pobieranie pliku zarejestrowane przez btnDownloadFile.addEventListener('click')
  [PASS] Wyeliminowano dynamiczne resetowanie onclick = null

--- [FE-4] Usunięcie tokenu JWT z sessionStorage ---
  [PASS] W kodzie JavaScript wyeliminowano odwołania do currentUser.token
  [PASS] Po logowaniu pole 'token' nie jest przypisywane do obiektu currentUser
  [PASS] sessionStorage przechowuje obiekt currentUser
  [PASS] Obiekt currentUser zawiera wyłącznie pola: username, role, nopr
  [PASS] authenticatedFetch nie wstrzykuje nagłówka Authorization: Bearer w kodzie JS
  [PASS] authenticatedFetch wymusza przesłanie ciasteczek sesyjnych (credentials: 'same-origin')
  [PASS] handleLogout czyści profil użytkownika z sessionStorage

--- [FE-5] Ochrona CSRF z nagłówkiem X-Requested-With: pim ---
  [PASS] app.js dołącza nagłówek X-Requested-With: pim do zapytań mutujących
  [PASS] authenticatedFetch automatycznie wstrzykuje nagłówek CSRF dla metod mutujących POST/PUT/PATCH/DELETE
  [PASS] Program.cs weryfikuje metodę HTTP pod kątem zapytań mutujących
  [PASS] Program.cs odczytuje nagłówek X-Requested-With
  [PASS] Program.cs sprawdza, czy nagłówek CSRF jest równy dokładnie 'pim'
  [PASS] Brak nagłówka CSRF skutkuje natychmiastowym statusem HTTP 403 Forbidden
  [PASS] Gateway zwraca dedykowany komunikat o braku nagłówka ochrony CSRF

--- [FE-6] Obsługa ciasteczka __Host-pim i translacja w Gateway ---
  [PASS] Program.cs przechwytuje pomyślną odpowiedź logowania /api/fs/login
  [PASS] Gateway wycina pole 'token' z odpowiedzi JSON przed wysłaniem do przeglądarki
  [PASS] Gateway ustawia ciasteczko sesyjne o nazwie __Host-pim
  [PASS] Ciasteczko __Host-pim posiada flagę HttpOnly = true
  [PASS] Ciasteczko __Host-pim posiada flagę Secure = true
  [PASS] Ciasteczko __Host-pim posiada flagę SameSite = SameSiteMode.Strict
  [PASS] Ciasteczko __Host-pim posiada atrybut Path = "/"
  [PASS] Ciasteczko __Host-pim ma czas ważności równy 1 godzinie (spójny z JWT)
  [PASS] Gateway odczytuje token z ciasteczka __Host-pim
  [PASS] Gateway wstrzykuje nagłówek Authorization: Bearer <sessionToken> do żądania backendowego
  [PASS] Gateway chroni wszystkie endpointy z wyjątkiem publicznych (/login, /version)
  [PASS] Brak ciasteczka sesyjnego i nagłówka Authorization zwraca kod HTTP 401 Unauthorized z bramki
  [PASS] Wywołanie /logout czyści ciasteczko __Host-pim z przeglądarki
  [PASS] Wygasła sesja w Backendzie (401) automatycznie usuwa ciasteczko __Host-pim

--- [FE-7] Zaostrzenie nagłówka Content-Security-Policy (CSP) ---
  [PASS] Nagłówek Content-Security-Policy definiuje dyrektywę script-src
  [PASS] Dyrektywa script-src NIE zawiera niebezpiecznej flagi 'unsafe-inline'
  [PASS] Dyrektywa script-src dopuszcza wyłącznie skrypty z bieżącego źródła ('self')
  [PASS] Dyrektywa frame-src w nagłówku CSP dopuszcza źródła 'self' oraz 'blob:' dla podglądu PDF
  [PASS] Dyrektywa worker-src w nagłówku CSP dopuszcza źródła 'self' oraz 'blob:' dla silnika PDF
  [PASS] Obecny nagłówek X-Frame-Options (ochrona clickjacking)
  [PASS] Obecny nagłówek X-Content-Type-Options: nosniff (ochrona MIME-sniffing)
  [PASS] Obecny nagłówek Strict-Transport-Security (HSTS)
  [PASS] Obecny nagłówek Referrer-Policy

--- [FE-8] Konfiguracja IIS web.config dla PIM.Frontend ---
  [PASS] Plik PIM.Frontend/web.config istnieje
  [PASS] web.config zawiera sekcję <aspNetCore>
  [PASS] hostingModel skonfigurowany jako 'inprocess'
  [PASS] Argumenty procesu wskazują na PIM.Frontend.dll
  [PASS] web.config zawiera sekcję <requestFiltering>
  [PASS] requestFiltering usuwa nagłówek Server (removeServerHeader='true')
  [PASS] verbs blokuje niezdefiniowane metody HTTP (allowUnlisted='false')
  [PASS] Dozwolone są wyłącznie metody GET, HEAD, POST
  [PASS] Brak zezwolenia na niebezpieczne metody (PUT, DELETE, TRACE)
  [PASS] hiddenSegments blokuje dostęp do folderu logs
  [PASS] fileExtensions blokuje pobieranie plików symboli .pdb
  [PASS] fileExtensions blokuje pobieranie map źródeł .map
  [PASS] customHeaders usuwa nagłówek X-Powered-By
  [PASS] PIM.Frontend.csproj kopiuje web.config do katalogu wynikowego
  [PASS] PIM.Frontend.csproj wyklucza pliki deweloperskie z publikacji Release
  [PASS] PIM.Frontend.csproj wyłącza symbole .pdb w konfiguracji Release

--- [FE-PDF-1, FE-DEPTH-1, FE-HTTPS-1] Naprawa podglądu PDF, kalkulacja głębokości i HTTPS ---
  [PASS] Nagłówek CSP zawiera dyrektywę 'frame-src \'self\' blob:;'
  [PASS] Nagłówek CSP zawiera dyrektywę 'worker-src \'self\' blob:;'
  [PASS] Wymuszenie protokołu HTTPS dla BackendApi:BaseUrl w środowisku produkcyjnym
  [PASS] Usunięto domyślny fallback do http://localhost w bramce Gateway
  [PASS] Obsługa kind === 'pdf' w renderFilePreview
  [PASS] Podgląd PDF sprawdza powodzenie zapytania HTTP (!res.ok)
  [PASS] Podgląd PDF pobiera binarny bufor res.arrayBuffer()
  [PASS] Podgląd PDF tworzy obiekt Blob z jawnym typem MIME 'application/pdf'
  [PASS] Podgląd PDF ładuje utworzony URL do iframe previewPdfFrame.src
  [PASS] hideAllPreviews czyści ramkę iframe (previewPdfFrame.src = 'about:blank')
  [PASS] hideAllPreviews zwalnia zasoby pamięci Blob URL (URL.revokeObjectURL)
  [PASS] getItemDepth oblicza głębokość bezpośrednio ze ścieżki względnej bez zależności od rootPath
  [PASS] getRelativePathFromRoot nie polega na fizycznej ścieżce UNC
  [PASS] Gateway wymusza nagłówek Cache-Control: no-store na odpowiedziach API

================================================================================
  WYNIK TESTÓW: WSZYSTKIE TESTY ZAKOŃCZONE SUKCESEM (93 passed, 0 failed)
================================================================================
```

Łączny bilans testów solucji PIM:
- **FrontendTests:** 93 passed, 0 failed
- **BackendTests:** 65 passed, 0 failed
- **Łącznie:** **158 testów automatycznych PASS (0 błędów)**.

---

## 🎭 5. Przetestowane Scenariusze Użytkownika

### Scenariusz 1: Bezpieczny Podgląd Dokumentu PDF w Ramce Iframe
1. Zalogowany użytkownik klika na liście plik `karta_produktu.pdf`.
2. Skrypt kliencki wykonuje `authenticatedFetch('/api/fs/raw?path=...')`.
3. Brama DMZ dołącza token z ciasteczka `__Host-pim` oraz nagłówek `X-API-Key` i wysyła zapytanie do Backend API.
4. Backend zwraca status HTTP 200 z nagłówkiem `Content-Type: application/pdf` oraz `Content-Disposition: inline`.
5. Skrypt weryfikuje `res.ok`, pobiera bufor `res.arrayBuffer()` i tworzy obiekt `new Blob([arrayBuffer], { type: 'application/pdf' })`.
6. Adres `blob:http://localhost:50085/...` zostaje przypisany do `previewPdfFrame.src`.
7. **Wynik:** Przeglądarka wyświetla wbudowany czytnik PDF wewnątrz kontenera `#preview-pdf-container`. **W konsoli F12 brak jakichkolwiek naruszeń dyrektywy CSP** (dzięki obecności `frame-src 'self' blob:;`).

### Scenariusz 2: Obsługa Błędu Odczytu PDF (Fail-Safe UI)
1. Użytkownik próbuje wyświetlić uszkodzony lub usunięty plik PDF.
2. Endpoint `/api/fs/raw` zwraca błąd (np. HTTP 404 lub 500 z kodem błędu `errorId`).
3. Warunek `if (!res.ok)` wykrywa niepomyślny kod odpowiedzi.
4. Skrypt wywołuje `showEmptyPreview("Błąd podglądu PDF (status 404)")`.
5. **Wynik:** Treść błędu JSON nie jest ładowana do ramki iframe. Ramka zostaje zresetowana do `about:blank`, a użytkownik widzi estetyczny i czytelny komunikat błędu.

### Scenariusz 3: Cykl Życia i Zwolnienie Pamięci przy Przełączaniu Plików
1. Użytkownik przegląda plik PDF, a następnie klika na plik tekstowy `.txt` lub nawiguje w górę (`navigateUp`).
2. Wywoływana jest funkcja `hideAllPreviews()`.
3. Ramka otrzymuje adres `previewPdfFrame.src = 'about:blank'`.
4. Aktywny obiekt Blob URL jest unieważniany przez `URL.revokeObjectURL(activeMediaObjectUrl)`.
5. **Wynik:** Pamięć podręczna przeglądarki jest natychmiast zwalniana, zapobiegając wyciekom RAM przy przeglądaniu setek dużych katalogów.

### Scenariusz 4: Wyświetlanie Przycisku Uploadu i Formularza w Oparciu o Głębokość Ścieżki
1. Użytkownik loguje się jako `admin`.
2. W katalogu głównym (`\`) — głębokość folderu wynosi 0. Przycisk "Wgraj plik" (`#btn-upload`) pozostaje ukryty.
3. Administrator przechodzi do folderu producenta (`\PRODUCENT_A`) — funkcja `getItemDepth("\PRODUCENT_A")` zwraca 1. Przycisk "Wgraj plik" staje się widoczny.
4. Administrator klika "Wgraj plik" — modal uploadu otwiera się bez listy wyboru typu (pliki ogólne producenta).
5. Administrator przechodzi do podfolderu towaru (`\PRODUCENT_A\1001_TOWAR`) — `getItemDepth` zwraca 2. Przycisk uploadu jest widoczny, a modal aktywuje listę rozwijaną `#type-select` pobraną ze słownika SLZ.

---

## 🔍 6. Instrukcja Weryfikacji w Przeglądarce (Manual QA Verification Guide)

### Krok 1: Uruchomienie Obu Warstw Aplikacji
Otwórz dwie sesje konsoli PowerShell:

1. **Konsola 1 — PIM.Backend (LAN API):**
   ```powershell
   cd C:\Gemini\PIM
   dotnet run --project PIM.Backend\PIM.Backend.csproj
   # Serwer wystawia API na http://localhost:50086
   ```

2. **Konsola 2 — PIM.Frontend (DMZ Gateway):**
   ```powershell
   cd C:\Gemini\PIM
   dotnet run --project PIM.Frontend\PIM.Frontend.csproj
   # Brama dostępna na http://localhost:50085
   ```

3. Otwórz nowoczesną przeglądarkę (Chrome / Edge / Firefox) pod adresem:
   `http://localhost:50085`

---

### Krok 2: Weryfikacja Podglądu PDF i CSP w Narzędziach F12
1. Otwórz Narzędzia Deweloperskie (`F12`) i przejdź do zakładki **Console (Konsola)**.
2. Zaloguj się danymi konta administratora:
   - Login: `jnowak` (lub inne konto z rolą `admin`).
3. Przejdź do folderu towaru zawierającego plik dokumentacji technicznej `.pdf`.
4. Kliknij lewym przyciskiem myszy plik `.pdf`.
5. **Weryfikacja wizualna:**
   - W prawym panelu podglądu pojawia się wbudowana przeglądarka PDF z widocznym dokumentem.
   - W nagłówku podglądu widnieje nazwa pliku oraz aktywny przycisk "Pobierz plik".
6. **Weryfikacja w konsoli F12:**
   - Sprawdź, czy w konsoli nie pojawił się błąd:
     `Refused to frame 'blob:...' because it violates the following Content Security Policy directive...`
   - Konsola musi pozostać wolna od jakichkolwiek naruszeń CSP.
7. **Weryfikacja w zakładce Network:**
   - Kliknij żądanie `/index.html` lub `/api/fs/raw`.
   - Sprawdź nagłówek `Content-Security-Policy`:
     Upewnij się, że zawiera:
     `frame-src 'self' blob:; worker-src 'self' blob:;`
   - Sprawdź nagłówek `Cache-Control`:
     `no-store, no-cache, must-revalidate`.

---

### Krok 3: Weryfikacja Niezależnego Obliczania Głębokości (Q-01)
1. Wpisz w konsoli deweloperskiej:
   ```javascript
   getItemDepth("\\")
   ```
   *Wynik:* `0` (brak przycisku uploadu).
2. Wpisz:
   ```javascript
   getItemDepth("\\PRODUCENT_A")
   ```
   *Wynik:* `1` (przycisk `#btn-upload` widoczny).
3. Wpisz:
   ```javascript
   getItemDepth("\\PRODUCENT_A\\1001_TOWAR")
   ```
   *Wynik:* `2` (przycisk uploadu widoczny, modal aktywuje wybór typu załącznika).

---

### Krok 4: Weryfikacja Ciasteczek Sesyjnych i Braku Tokenu w JS
1. W Narzędziach F12 przejdź do zakładki **Application → Storage**:
   - **Cookies (`http://localhost:50085`)**: ciasteczko `__Host-pim` posiada zaznaczone flagi `HttpOnly`, `Secure` oraz `SameSite=Strict`.
   - **Session Storage**: klucz `pim_user` zawiera wyłącznie `{ username, role, nopr }`.
2. Wpisz w konsoli:
   ```javascript
   document.cookie
   ```
   *Wynik:* Pusty ciąg `""` — brak możliwości wykradzenia tożsamości przez skrypty klienta.

---

### Krok 5: Publikacja Wydania Produkcyjnego dla IIS
```powershell
dotnet publish C:\Gemini\PIM\PIM.Frontend\PIM.Frontend.csproj -c Release -o C:\inetpub\wwwroot\PIM.Frontend
```
Zweryfikowano, że w katalogu wyjściowym:
- `web.config` jest poprawnie skopiowany.
- Pliki deweloperskie `appsettings.*.json` są wykluczone.
- Brak plików `*.pdb` i `*.map`.

---

## 🏁 7. Podsumowanie i Gotowość do Wydania

Zadanie naprawy podglądu PDF (**FE-PDF-1** / Q-02) oraz powiązane regresje i wzmocnienia bezpieczeństwa (**FE-DEPTH-1**, **FE-HTTPS-1**, **FE-TEST-1**) zostały **w 100% zrealizowane**:
- ✅ Odblokowano podgląd PDF w przeglądarkach dzięki ścisłej, bezpiecznej dyrektywie `frame-src 'self' blob:; worker-src 'self' blob:;`.
- ✅ Wprowadzono bezpieczną obsługę buforów `arrayBuffer()` i jawny typ MIME `application/pdf`.
- ✅ Wdrożono czyszczenie ramki `about:blank` i zwalnianie `URL.revokeObjectURL`.
- ✅ Przywrócono pełną funkcjonalność przycisku wgrywania plików i klasyfikacji folderów niezależnie od ścieżki `rootPath`.
- ✅ Wymuszono szyfrowanie HTTPS pomiędzy bramą DMZ a Backend API na produkcji.
- ✅ Wykonano 93 testy automatyczne w `FrontendTests` (100% PASS).
- ✅ Przygotowano projekt do końcowego audytu bezpieczeństwa przez Claude Code QA (`QA-AUD-2`).
