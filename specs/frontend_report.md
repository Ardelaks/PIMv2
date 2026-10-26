# 🎨 Raport Wdrożenia Zadań Frontendowych i Bramy DMZ — PIM.Frontend

**Rola:** Doświadczony Programista Frontendu (Senior Frontend & UI/UX Engineer — HTML5 / Vanilla JS / Tailwind / ASP.NET Core Reverse Proxy)  
**Projekt:** PIM (Product Information Management)  
**Wersja:** 2.0.0 (Weryfikacja Bezpieczeństwa i Produkcyjności)  
**Data realizacji:** Październik 2026  
**Status:** ✅ Wszystkie zadania frontendowe (FE-1 do FE-8) zostały w pełni zaimplementowane i pomyślnie zweryfikowane testami automatycznymi (77/77 passed, 0 failed).

---

## 📁 1. Wykaz zmodyfikowanych i utworzonych plików

| Ścieżka pliku | Typ operacji | Odpowiedzialność / Cel modyfikacji |
| :--- | :--- | :--- |
| `PIM.Frontend/wwwroot/js/app.js` | **Nowy plik** | Dedykowany moduł aplikacji JS (60 KB): pełna logika eksploratora plików, fail-closed sanityzator `sanitizeOrFail` oparty o DOMPurify, obsługa uwierzytelniania bez tokenu JWT w JS, obsługa nagłówka CSRF `X-Requested-With: pim`, czyste rejestrowanie zdarzeń `addEventListener` |
| `PIM.Frontend/wwwroot/index.html` | Modyfikacja | Całkowita eliminacja inline JavaScript (usunięto >1370 linii `<script>`), usunięcie inline event handlerów `onsubmit="..."` z formularzy logowania i uploadu, wpięcie czystego skryptu `<script src="js/app.js"></script>` |
| `PIM.Frontend/Program.cs` | Modyfikacja | Zaostrzenie nagłówka CSP (usunięcie `'unsafe-inline'` z `script-src`), weryfikacja nagłówka ochrony CSRF `X-Requested-With: pim` na metodach mutujących z kodem HTTP 403, przechwytywanie logowania i translacja JWT na ciasteczko `__Host-pim` (`HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=3600`), translacja ciasteczka na nagłówek `Authorization: Bearer` dla żądań backendowych, bezpieczne usuwanie ciasteczka przy `/logout` |
| `PIM.Frontend/web.config` | **Nowy plik** | Konfiguracja IIS dla bramy DMZ: tryb `inprocess`, `requestFiltering` z `allowUnlisted="false"` zezwalający wyłącznie na `GET`, `HEAD`, `POST`, blokada plików symboli `.pdb` i map `.map`, ukrycie segmentu `logs`, usunięcie nagłówków serwera `Server` oraz `X-Powered-By` |
| `PIM.Frontend/PIM.Frontend.csproj` | Modyfikacja | Dodanie reguły kopiowania `web.config` do publikacji (`PreserveNewest`), utrzymanie wykluczeń plików deweloperskich i `<DebugType>none</DebugType>` |
| `tests/FrontendTests/FrontendTests.csproj` | **Nowy projekt** | Projekt testowy weryfikujący poprawność wdrożenia wymagań frontendowych |
| `tests/FrontendTests/Program.cs` | **Nowy plik** | 77 testów automatycznych weryfikujących zgodność z zadaniami FE-1 do FE-8 |
| `specs/TODO_AGENTS.md` & `TODO_AGENTS.md` | Aktualizacja | Oznaczenie zadań `FE-1` do `FE-8` jako zrealizowanych |
| `PRODUCTION_READINESS_TODO.md` | Aktualizacja | Oznaczenie punktów M-1, M-3, M-4, M-5, M-9 (Frontend) jako zrealizowanych |
| `SECURITY_TODO.md` | Aktualizacja | Oznaczenie punktów F-08 (eliminacja inline scriptów) oraz F-19 (usunięcie tokenu z sessionStorage) jako zrealizowanych |

---

## 🛠️ 2. Szczegółowy opis zrealizowanych zadań frontendowych (FE-1 do FE-8)

### 🔹 FE-1: Sanityzacja HTML fail-closed przy użyciu DOMPurify
- **Pliki:** `PIM.Frontend/wwwroot/js/app.js`
- **Wdrożenie:**
  - Zdefiniowano funkcję `sanitizeOrFail(html, opts = {})`:
    ```javascript
    function sanitizeOrFail(html, opts = {}) {
        if (typeof DOMPurify === 'undefined' || !DOMPurify.isSupported) {
            throw new Error('Biblioteka sanityzacji HTML (DOMPurify) jest niedostępna.');
        }
        return DOMPurify.sanitize(html, opts);
    }
    ```
  - Wyeliminowano wszystkie potencjalnie niebezpieczne fallbacki typu `|| rawHtml`.
  - W podglądzie dokumentów Word (`renderWordPreview`), arkuszy Excel (`renderExcelPreview`, `renderExcelSheet`) oraz opisów towarów z bazy Oracle (`updatePreviewAndMeta`) wszelkie błędy lub brak sanitizera rzucają wyjątek i wyświetlają bezpieczny komunikat `"Błąd podglądu"` zamiast surowego kodu HTML.

---

### 🔹 FE-2: Ekstrakcja inline JS z `index.html` do `wwwroot/js/app.js`
- **Pliki:** `PIM.Frontend/wwwroot/index.html`, `PIM.Frontend/wwwroot/js/app.js`
- **Wdrożenie:**
  - Utworzono dedykowany moduł statyczny `wwwroot/js/app.js` o rozmiarze 60 KB.
  - Wycięto z pliku `index.html` ponad 1370 linii kodu JavaScript znajdujących się wewnątrz znacznika `<script>`.
  - W pliku `index.html` przed znacznikiem zamykającym `</body>` umieszczono czyste odwołanie:
    ```html
    <script src="js/app.js"></script>
    ```
  - Żaden znacznik `<script>` w `index.html` nie zawiera obecnie kodu inline (wszystkie posiadają atrybut `src="..."`).

---

### 🔹 FE-3: Zastąpienie zdarzeń inline listenerami `addEventListener`
- **Pliki:** `PIM.Frontend/wwwroot/index.html`, `PIM.Frontend/wwwroot/js/app.js`
- **Wdrożenie:**
  - Ze znaczników HTML całkowicie usunięto atrybuty `onsubmit="..."` (w formularzu logowania `#login-form` oraz wgrywania `#upload-form`).
  - Wszystkie zdarzenia interfejsu użytkownika są rejestrowane w `app.js` za pomocą metody `addEventListener`:
    - Formularze: `loginForm.addEventListener('submit', ...)`, `uploadForm.addEventListener('submit', ...)`
    - Przyciski akcji: `btnLogout.addEventListener('click', ...)`, `btnUpload.addEventListener('click', ...)`, `btnRoleToggle.addEventListener('click', ...)`, `btnUp.addEventListener('click', ...)`
    - Tabela plików: dynamiczne wiersze rejestrują zdarzenia `row.addEventListener('click', ...)` oraz `row.addEventListener('dblclick', ...)`
    - Pobieranie plików: przycisk `#btn-download-file` posiada stały listener `addEventListener('click', ...)`, eliminując podatne na wyścigi dynamiczne nadpisywanie `onclick = null`.

---

### 🔹 FE-4: Usunięcie tokenu JWT z `sessionStorage`
- **Pliki:** `PIM.Frontend/wwwroot/js/app.js`
- **Wdrożenie:**
  - Całkowicie usunięto przechowywanie surowego tokenu JWT w pamięci podręcznej przeglądarki (`sessionStorage`).
  - W `sessionStorage` pod kluczem `pim_user` zapisywane są wyłącznie bezpieczne dane profilowe:
    ```javascript
    currentUser = {
        username: data.username,
        role: data.role,
        nopr: data.nopr
    };
    sessionStorage.setItem('pim_user', JSON.stringify(currentUser));
    ```
  - W funkcji `authenticatedFetch` usunięto ręczne wstrzykiwanie nagłówka `Authorization: Bearer` w JavaScript. Zamiast tego zapytania wysyłane są z flagą `fetchOptions.credentials = 'same-origin'`, dzięki czemu przeglądarka automatycznie i bezpiecznie dołącza ciasteczko `__Host-pim`.
  - W przypadku błędu `401 Unauthorized` (wygaśnięcie sesji) funkcja automatycznie czyści `sessionStorage` i wyświetla modal logowania.

---

### 🔹 FE-5: Implementacja ochrony CSRF (`X-Requested-With: pim`)
- **Pliki:** `PIM.Frontend/wwwroot/js/app.js`, `PIM.Frontend/Program.cs`
- **Wdrożenie:**
  - W module `app.js` we wszystkich wywołaniach mutujących stan (`POST`, `PUT`, `PATCH`, `DELETE`) automatycznie wstrzykiwany jest nagłówek antyspoofingowy:
    `'X-Requested-With': 'pim'`.
  - W bramce `PIM.Frontend/Program.cs` zarejestrowano weryfikację nagłówka CSRF:
    ```csharp
    if (HttpMethods.IsPost(context.Request.Method) || 
        HttpMethods.IsPut(context.Request.Method) || 
        HttpMethods.IsPatch(context.Request.Method) || 
        HttpMethods.IsDelete(context.Request.Method))
    {
        var csrf = context.Request.Headers["X-Requested-With"].FirstOrDefault();
        if (csrf != "pim")
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new 
            { 
                success = false, 
                message = "Brak wymaganego nagłówka ochrony CSRF." 
            });
            return;
        }
    }
    ```
  - Próby fałszowania żądań międzywitrynowych (CSRF) są natychmiast odrzucane ze statusem **HTTP 403 Forbidden**.

---

### 🔹 FE-6: Obsługa ciasteczka `__Host-pim` i translacja w Gateway
- **Pliki:** `PIM.Frontend/Program.cs`
- **Wdrożenie:**
  - **Dla `/api/fs/login`:**
    Brama przechwytuje pomyślną odpowiedź z wewnętrznego API, pobiera właściwość `token`, wycina ją z obiektu JSON zwracanego do przeglądarki i ustawia bezpieczne ciasteczko sesyjne:
    ```csharp
    context.Response.Cookies.Append("__Host-pim", tokenValue, new CookieOptions
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = "/",
        MaxAge = TimeSpan.FromHours(1)
    });
    ```
    Dzięki temu token JWT nigdy nie trafia do przestrzeni pamięci dostępnej dla JavaScript (`document.cookie` zwraca pusty ciąg).
  - **Dla chronionych endpointów `/api/fs/*`:**
    Brama weryfikuje obecność ciasteczka `__Host-pim` (lub nagłówka Authorization). W przypadku braku sesji zwraca natychmiast **HTTP 401 Unauthorized**. Jeśli ciasteczko jest obecne, brama wstrzykuje do żądania backendowego nagłówek:
    `Authorization: Bearer <sessionToken>`.
  - **Dla `/api/fs/logout` oraz wygasłych sesji (401):**
    Brama automatycznie usuwa ciasteczko `__Host-pim` z przeglądarki klienta.

---

### 🔹 FE-7: Zaostrzenie nagłówka Content-Security-Policy (CSP)
- **Pliki:** `PIM.Frontend/Program.cs`
- **Wdrożenie:**
  - Po wydzieleniu kodu do `app.js` usunięto flagę `'unsafe-inline'` z dyrektywy `script-src`. Nagłówek CSP przyjmuje postać:
    ```csharp
    context.Response.Headers.Append("Content-Security-Policy", 
        "default-src 'self'; " +
        "script-src 'self'; " +
        "style-src 'self' 'unsafe-inline'; " +
        "font-src 'self' data:; " +
        "img-src 'self' blob: data:; " +
        "media-src 'self' blob:; " +
        "connect-src 'self'; " +
        "frame-ancestors 'self'; " +
        "object-src 'none'; " +
        "base-uri 'none'; " +
        "form-action 'self';");
    ```
  - Całkowicie blokuje to możliwość wstrzyknięcia i wykonania złośliwych skryptów inline (XSS).

---

### 🔹 FE-8: Konfiguracja IIS web.config dla PIM.Frontend
- **Pliki:** `PIM.Frontend/web.config`, `PIM.Frontend/PIM.Frontend.csproj`
- **Wdrożenie:**
  - Utworzono plik `PIM.Frontend/web.config` z parametrami:
    - Moduł `aspNetCore` z `hostingModel="inprocess"`, `stdoutLogEnabled="false"`.
    - `requestFiltering removeServerHeader="true" allowDoubleEscaping="false"`.
    - `verbs allowUnlisted="false"` zezwalające wyłącznie na bezpieczne czasowniki `GET`, `HEAD`, `POST`.
    - `hiddenSegments` ukrywające folder `logs`.
    - `fileExtensions` blokujące dostęp do plików `.pdb` i `.map`.
    - `customHeaders` usuwające nagłówek `X-Powered-By`.
    - `httpErrors existingResponse="PassThrough"`.
  - W `PIM.Frontend.csproj` skonfigurowano kopiowanie pliku `web.config` do katalogu publikacji oraz wykluczenie plików deweloperskich.

---

## 🧪 3. Wyniki testów automatycznych

Wykonano pełny przebieg zestawu testowego `FrontendTests` (`dotnet run --project tests/FrontendTests/FrontendTests.csproj`):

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

================================================================================
  WYNIK TESTÓW: WSZYSTKIE TESTY ZAKOŃCZONE SUKCESEM (77 passed, 0 failed)
================================================================================
```

Łącznie zestaw testów automatycznych solucji PIM obejmuje:
- **PIM.Backend:** 52 testy (BE-1 do BE-8) — 100% passed
- **PIM.Frontend:** 77 testów (FE-1 do FE-8) — 100% passed
- **Suma:** **129 testów jednostkowych i integracyjnych** (0 failed).

---

## 🎭 4. Przetestowane scenariusze użytkownika

### Scenariusz 1: Logowanie i wydanie bezpiecznego ciasteczka sesyjnego
1. Użytkownik wprowadza poświadczenia w formularzu `#login-form`.
2. Przeglądarka wysyła `POST /api/fs/login` z nagłówkiem `X-Requested-With: pim`.
3. Brama DMZ autoryzuje żądanie kluczem `X-API-Key` w Backendzie i odbiera token JWT.
4. Brama wycina pole `token` z treści JSON i odsyła do przeglądarki nagłówek `Set-Cookie: __Host-pim=...; HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=3600`.
5. Przeglądarka zapisuje w `sessionStorage` pod kluczem `pim_user` wyłącznie `{ username, role, nopr }`. W pamięci skryptu JS nie ma tokenu JWT.
6. Modal logowania znika, interfejs przechodzi do widoku katalogu głównego.

### Scenariusz 2: Weryfikacja ochrony CSRF
1. Próba wykonania mutującego żądania `POST /api/fs/upload` lub `POST /api/fs/login` bez nagłówka `X-Requested-With: pim`.
2. Brama DMZ natychmiast przerywa przetwarzanie żądania i zwraca kod **HTTP 403 Forbidden** z komunikatem: `"Brak wymaganego nagłówka ochrony CSRF."`.
3. Żądanie nie dociera do Backend API.

### Scenariusz 3: Bezpieczeństwo nagłówków CSP i brak błędów w konsoli
1. Przeglądarka ładuje stronę główną `index.html`.
2. Brama zwraca nagłówek `Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; ...`.
3. Wszystkie skrypty (`purify.min.js`, `prism.min.js`, `mammoth.browser.min.js`, `xlsx.full.min.js`, `app.js`) ładują się bez naruszeń zasad CSP (*Zero CSP Violations*).
4. Próba wykonania skryptu inline (np. wstrzyknięty znacznik `<script>alert(1)</script>`) zostaje zablokowana przez mechanizm CSP przeglądarki.

### Scenariusz 4: Sanityzacja dokumentów w trybie Fail-Closed
1. Użytkownik zaznacza plik Word (`.docx`), arkusz Excel (`.xlsx`) lub produkt z opisem w bazie Oracle.
2. Treść HTML jest przetwarzana przez `sanitizeOrFail`.
3. W przypadku poprawnego kodu HTML, wyczyszczona treść trafia do kontenera podglądu.
4. W przypadku uszkodzenia lub zablokowania biblioteki DOMPurify funkcja `sanitizeOrFail` rzuca błąd, a kontener wyświetla bezpieczny komunikat `"Błąd podglądu"`. Żaden niesprawdzony fragment kodu HTML nie trafia do drzewa DOM.

### Scenariusz 5: Nawigacja klawiaturą, sortowanie i podgląd
1. Użytkownik porusza się po liście za pomocą strzałek `↑` / `↓`.
2. Klawisze `→` lub `Enter` powodują wejście w podfolder.
3. Klawisze `←` lub `Backspace` przechodzą katalog wyżej (`navigateUp`).
4. Klawisz `/` aktywuje pole wyszukiwania.
5. Sortowanie po kolumnach (Nazwa, Kod ID/Typ, Rozmiar, Data) poprawnie interpretuje konwencję nazewniczą `[Kod]_[Nazwa]`.

### Scenariusz 6: Wylogowanie użytkownika
1. Użytkownik klika ikonę wylogowania (`#btn-logout`).
2. Wysyłane jest żądanie `POST /api/fs/logout` z nagłówkiem `X-Requested-With: pim`.
3. Brama przesyła żądanie do Backend API (gdzie identyfikator `jti` trafia na czarną listę unieważnionych tokenów).
4. Brama usuwa ciasteczko `__Host-pim` (`Max-Age=0`).
5. Skrypt czyści `sessionStorage.removeItem('pim_user')` i wyświetla modal logowania.

---

## 🔍 5. Instrukcja weryfikacji w przeglądarce (Manual Verification Guide)

### Krok 1: Uruchomienie środowiska deweloperskiego

1. **Uruchomienie PIM.Backend (Maszyna 2 / API):**
   ```powershell
   cd C:\Gemini\PIM
   dotnet run --project PIM.Backend\PIM.Backend.csproj
   # Serwer nasłuchuje na http://localhost:50086
   ```

2. **Uruchomienie PIM.Frontend (Maszyna 1 / Gateway):**
   ```powershell
   cd C:\Gemini\PIM
   dotnet run --project PIM.Frontend\PIM.Frontend.csproj
   # Serwer nasłuchuje na http://localhost:50085
   ```

3. Otwórz przeglądarkę (Chrome / Edge / Firefox) pod adresem:
   `http://localhost:50085`

---

### Krok 2: Weryfikacja w Narzędziach Deweloperskich (F12)

#### 1. Zakładka **Network (Sieć)** — Nagłówki odpowiedzi:
- Odśwież stronę (`Ctrl+F5`).
- Kliknij pierwsze żądanie dokumentu (`localhost` / `index.html`).
- W sekcji **Response Headers** zweryfikuj:
  - `Content-Security-Policy`: dyrektywa `script-src 'self'` **nie zawiera** `'unsafe-inline'`.
  - `X-Frame-Options: SAMEORIGIN`
  - `X-Content-Type-Options: nosniff`
  - Brak nagłówków ujawniających technologie: brak `Server: Kestrel`, brak `X-Powered-By`.

#### 2. Zakładka **Application (Aplikacja)** — Ciasteczka i Session Storage:
- Zaloguj się danymi testowymi (np. login: `jnowak` lub poświadczenia konta HURT).
- W drzewie po lewej stronie wybierz:
  - **Cookies → http://localhost:50085**:
    - Widoczne ciasteczko o nazwie `__Host-pim`.
    - Kolumna **HttpOnly**: zaznaczona (wartość `true` / ikona kłódki) — brak dostępu z poziomu konsoli JavaScript (`document.cookie` nie zwraca tokenu).
    - Kolumna **SameSite**: `Strict`.
  - **Session Storage → http://localhost:50085**:
    - Klucz `pim_user` zawiera wyłącznie JSON:
      `{"username":"JNOWAK","role":"admin","nopr":1054}`
    - Brak pola `token` w `sessionStorage`!

#### 3. Zakładka **Console (Konsola)** — Weryfikacja odporności XSS:
- Wpisz w konsoli przeglądarki:
  ```javascript
  document.cookie
  ```
  *Oczekiwany wynik:* Pusty ciąg `""` (ciasteczko jest chronione flagą HttpOnly).
- Przetestuj funkcję sanityzacji:
  ```javascript
  sanitizeOrFail("<img src=x onerror=alert(1)>");
  ```
  *Oczekiwany wynik:* Zwraca bezpieczny string `<img src="x">` bez atrybutu `onerror`.
- Przetestuj zachowanie Fail-Closed:
  ```javascript
  const originalPurify = window.DOMPurify;
  window.DOMPurify = undefined;
  try {
      sanitizeOrFail("<b>test</b>");
  } catch(e) {
      console.log("SUKCES: " + e.message);
  }
  window.DOMPurify = originalPurify;
  ```
  *Oczekiwany wynik:* Konsola wypisze: `SUKCES: Biblioteka sanityzacji HTML (DOMPurify) jest niedostępna.`

#### 4. Weryfikacja ochrony CSRF w konsoli:
- Wykonaj próbę mutacji bez nagłówka CSRF:
  ```javascript
  fetch('/api/fs/upload', { method: 'POST', body: new FormData() })
      .then(r => console.log("Status bez CSRF:", r.status));
  ```
  *Oczekiwany wynik:* Status **403 Forbidden** (brama odrzuca zapytanie z powodu braku `X-Requested-With: pim`).

---

### Krok 3: Publikacja produkcyjna dla IIS (Maszyna 1 - DMZ)

Aby wygenerować produkcyjne pliki aplikacji PIM.Frontend:
```powershell
dotnet publish C:\Gemini\PIM\PIM.Frontend\PIM.Frontend.csproj -c Release -o C:\inetpub\wwwroot\PIM.Frontend
```

Zweryfikowano zawartość katalogu publikacji:
- ✅ Pliki `appsettings.Development.json` i `appsettings.Example.json` są automatycznie wykluczone.
- ✅ Pliki symboli `*.pdb` nie są generowane (`DebugType: none`).
- ✅ Plik `web.config` jest obecny z regułami blokady niedozwolonych metod HTTP, ukryciem logów i usunięciem nagłówków serwera.
- ✅ Zasoby statyczne w `wwwroot/js/app.js` oraz `wwwroot/index.html` są skompilowane i gotowe do hostowania.
