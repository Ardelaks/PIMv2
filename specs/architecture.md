# 🏛️ Architektura Techniczna Systemu PIM (System Architecture Specification)

**Projekt:** PIM (Product Information Management)  
**Wersja dokumentu:** 2.1.0 (Architektura Podglądu PDF i Wzmocnienia Produkcyjnego)  
**Data opracowania:** Październik 2026  
**Status:** Zatwierdzony do implementacji przez AI Dev Team  
**Autor:** Główny Architekt Oprogramowania & Tech Lead (Gemini Architect)  

---

## 📌 1. Podsumowanie Wymagań i Założeń Architektonicznych

### 1.1. Przeznaczenie Systemu
System **PIM (Product Information Management)** to korporacyjne rozwiązanie dedykowane do centralnego zarządzania dokumentacją techniczną, atestami, kartami charakterystyki, deklaracjami zgodności CE oraz plikami multimedialnymi powiązanymi z indeksami towarowymi. System integruje relacyjną bazę danych Oracle (system ERP/HURT) z centralnym zasobem plikowym Windows SMB (`\\srvfile\zasoby\Wspolne\PIM_TEST` / `\\srvfile\PRODUKTY`).

### 1.2. Wymogi Środowiska Produkcyjnego i Zasady Architektoniczne
1. **Obrona w głąb (Defense-in-Depth):** Każda warstwa (Brama DMZ, Magistrala wewnętrzna, Logika API, Baza Oracle, System Plików) posiada autonomiczne mechanizmy weryfikacji uprawnień.
2. **Architektura dwumaszynowa (Two-Tier Separation):** Całkowite fizyczne i logiczne odseparowanie serwera brzegowego (DMZ) od wewnętrznego serwera przetwarzania danych (LAN).
3. **Zasada minimalnych uprawnień (Least Privilege):** Pula aplikacji DMZ nie posiada uprawnień sieciowych do udziału SMB ani poświadczeń bazy danych Oracle.
4. **Zasada Fail-Closed:** Każdy błąd konfiguracji (brak klucza, brak zmiennej środowiskowej, wykrycie klucza `DEV-ONLY` na produkcji) skutkuje natychmiastowym przerwaniem uruchomienia procesu (Startup Guard). Wszelkie błędy sanityzacji treści HTML powodują zablokowanie wyświetlania zawartości.
5. **Zero-Trust w Komunikacji Między-Serwerowej:** Całość ruchu wewnętrznego pomiędzy bramą a API jest szyfrowana (HTTPS), uwierzytelniana kryptograficznym kluczem `X-API-Key` w stałym czasie oraz ograniczona na poziomie reguł IIS `ipSecurity` i Windows Firewall.
6. **Ochrona Tożsamości i Brak Wycieków Danych:** Klient przeglądarkowy nie ma bezpośredniego dostępu do surowego tokenu JWT (eliminacja kradzieży tożsamości przez XSS dzięki `HttpOnly` cookie). Błędy serwera nie ujawniają ścieżek fizycznych, zapytań SQL ani stosu wywołań (`errorId`).

### 1.3. Analiza Przyczyny Źródłowej i Architektura Naprawy Błędu Podglądu PDF (RCA & PDF Architecture)

W wyniku analizy zgłoszenia błędu podglądu PDF oraz audytu bezpieczeństwa zidentyfikowano następujące przyczyny źródłowe awarii podglądu dokumentów PDF:

1. **Restrykcja Content-Security-Policy (CSP) w Bramie DMZ (`PIM.Frontend/Program.cs`):**
   - Po zaostrzeniu polityki CSP w zadaniu `FE-7` usunięto reguły domyślne, pozostawiając m.in. `default-src 'self'`.
   - Podgląd PDF w aplikacji SPA wykorzystuje element `<iframe id="preview-pdf-frame">`, do którego wstrzykiwany jest adres URI bloba (`blob:https://...`).
   - W specyfikacji W3C CSP brak jawnej dyrektywy `frame-src` powoduje cofnięcie się silnika przeglądarki do `default-src` (`'self'`).
   - Źródło `'self'` dopuszcza wyłącznie tożsamą domenę, protokół i port – **nie dopuszcza schematu `blob:`**.
   - Skutek: Przeglądarka natychmiast blokuje załadowanie ramki z komunikatem:
     `Refused to frame 'blob:...' because it violates the following Content Security Policy directive: "default-src 'self'". Note that 'frame-src' was not explicitly set, so 'default-src' is used as a fallback.`
   - Rozwiązanie architektoniczne: Rozbudowa nagłówka CSP o jawne dyrektywy:
     `frame-src 'self' blob:; worker-src 'self' blob:;` (ponieważ wbudowany silnik podglądu PDF przeglądarek opartych na Chromium oraz PDF.js korzysta z procesów Web Worker operujących na bloburl).

2. **Obsługa Binarnego Strumienia i Obsługa Błędów w Skrypcie Klienckim (`app.js`):**
   - W module `app.js` wywołanie `const res = await authenticatedFetch(rawUrl)` w przypadku odpowiedzi o kodzie błędu (np. `401 Unauthorized`, `403 Forbidden`, `404 Not Found`, `500 Server Error`) nie rzuca wyjątku JavaScript.
   - Wywołanie `res.blob()` w takiej sytuacji pobierało treść komunikatu błędu w formacie JSON (`{"success":false,"message":"..."}`) jako ciąg bajtów i tworzyło z niego obiekt Blob.
   - Iframe otrzymywał obiekt blob zawierający tekst JSON z nieprawidłowym lub brakującym typem MIME `application/pdf`, co prowadziło do zawieszenia wbudowanego podglądu PDF lub pustego białego ekranu.
   - Rozwiązanie architektoniczne:
     - Jawna asercja stanu odpowiedzi: `if (!res.ok) throw new Error(...)`.
     - Pobranie surowych bajtów poprzez `await res.arrayBuffer()`.
     - Jawna instancjacja typu MIME w obiekcie Blob: `new Blob([arrayBuffer], { type: 'application/pdf' })`.
     - Pełny cykl życia zasobów pamięci: wywołanie `URL.revokeObjectURL(activeMediaObjectUrl)` oraz resetowanie `previewPdfFrame.src = 'about:blank'` przy zamykaniu podglądu i przed załadowaniem kolejnego pliku.

3. **Logika Strumieniowania na Backendzie (`/api/fs/raw`) i Pamięć Podręczna:**
   - W endpointcie `/api/fs/raw` cichy blok `catch {}` zwracał kod 404 bez logowania błędów wejścia/wyjścia (I/O SMB) ani identyfikatora `errorId`.
   - Brak nagłówków zapobiegających buforowaniu poufnych dokumentów technicznych w pamięciach podręcznych pośrednich.
   - Rozwiązanie architektoniczne: Wprowadzenie ustrukturyzowanego logowania z `errorId`, jawnych statusów HTTP (403 dla BFLA, 404 dla braku pliku, 500 dla awarii I/O) oraz nagłówka `Cache-Control: no-store, no-cache, must-revalidate` dla wszystkich zasobów binarnych.

4. **Korekta Obliczania Głębokości Folderu w UI (Regresja Q-01 po usunięciu `rootPath`):**
   - Eliminacja ujawniania fizycznej ścieżki `rootPath` w `/api/fs/version` spowodowała, że skrypt kliencki otrzymywał pustą ścieżkę bazową, co zerowało obliczanie głębokości folderu (`getItemDepth`) i uniemożliwiało wyświetlenie przycisku wgrywania pliku.
   - Rozwiązanie architektoniczne: Obliczanie głębokości wyłącznie w oparciu o ścieżkę względną:
     `function getItemDepth(p) { return p ? p.split(/[\\/]+/).filter(Boolean).length : 0; }`

---

## 🏗️ 2. Topologia Sieciowa, Stos Technologiczny i Konfiguracja IIS

### 2.1. Schemat Topologii Dwumaszynowej

```mermaid
flowchart TD
    subgraph Internet_Intranet["Przeglądarki Użytkowników (Strefa Korporacyjna)"]
        UserBrowser["Przeglądarka Klienta (SPA)\n- Ciasteczko __Host-pim (HttpOnly, Secure, SameSite=Strict)\n- Nagłówek CSRF X-Requested-With: pim\n- Podgląd PDF w <iframe> za pośrednictwem URL.createObjectURL(blob)\n- Zero tokenów w sessionStorage"]
    end

    subgraph Machine1["Maszyna 1: Serwer Brzegowy DMZ (PIM.Frontend)"]
        FE_IIS["IIS 10.0 (Port 443 HTTPS)\n- Pula: PIM_Frontend_Pool (ApplicationPoolIdentity)\n- Statyczny Web Server (wwwroot/index.html + js/app.js)\n- Nagłówki CSP: script-src 'self'; frame-src 'self' blob:; worker-src 'self' blob:;\n- Multi-tier Rate Limiting (login: 20/min, upload: 60/min, global: 600/min)\n- HTTP-Only Cookie ➔ Bearer JWT Translation\n- CSRF Header Validation (X-Requested-With: pim)\n- Cache-Control: no-store dla strumieni API"]
    end

    subgraph Machine2["Maszyna 2: Serwer Aplikacji i Danych LAN (PIM.Backend)"]
        BE_IIS["IIS 10.0 (Port 443 HTTPS - Wewnętrzny IP Maszyny 2)\n- Pula: PIM_Backend_Pool (Domenowe gMSA: DOMENA\\svc-pim-api$)\n- Constant-Time ApiKey Auth (X-API-Key)\n- Trusted Client IP Resolver (X-PIM-Client-IP)\n- JWT HS256 Token Engine (60 min TTL, claims: iss, aud, exp, jti)\n- Dedykowany Cache Bezpieczeństwa (IMemoryCache Priority.NeverRemove)\n- Endpoint /api/fs/raw ze strumieniowaniem Range, MIME application/pdf\n- Server-side BFLA Guard (Blokada folderu ARCHIWUM dla user)\n- Antivirus Scan Pipeline (MpCmdRun / Defender w %TEMP%)\n- Search Query Traversal Guard (Eliminacja ataków .. i symboli wieloznacznych)"]
    end

    subgraph Storage_DB["Zasoby Danych Firmowych"]
        OracleDB[("Baza Danych Oracle\n- Port 1521 TCP\n- Tabele: SOPR, RLP, SLZ, TWR, PRD\n- Tabela audytu: PIM_TEST_LOG / PIM_AUDIT_LOG")]
        FileShare[("Udział Plikowy Windows SMB\n- Port 445 TCP\n- Ścieżka: \\srvfile\\zasoby\\Wspolne\\PIM_TEST\n- Uprawnienia NTFS wyłącznie dla konta gMSA")]
    end

    UserBrowser -->|HTTPS 443\nCiasteczko __Host-pim| FE_IIS
    FE_IIS -->|HTTPS 443 (Szyfrowana sieć LAN)\nX-API-Key + X-PIM-Client-IP + Bearer JWT| BE_IIS
    BE_IIS -->|TCP 1521 (ODP.NET)| OracleDB
    BE_IIS -->|TCP 445 (SMB gMSA)| FileShare
```

### 2.2. Stos Technologiczny

| Warstwa / Moduł | Technologia | Wersja | Rola w Systemie |
| :--- | :--- | :--- | :--- |
| **Brama Brzegowa (Frontend Gateway)** | ASP.NET Core Web SDK | .NET 9.0 | Reverse proxy, translacja ciasteczka na Bearer JWT, ochrona CSRF, CSP i nagłówki ramek |
| **Interfejs Użytkownika (UI)** | HTML5, Vanilla JavaScript (ES6+), Tailwind CSS | Standalone | Responsywny interfejs użytkownika bez zewnętrznych zależności CDN |
| **Podgląd Dokumentów PDF** | Przeglądarkowy silnik PDF w `<iframe>` + Blob URL | W3C / HTML5 | Bezpieczny podgląd w odizolowanym kontenerze z dynamicznym tworzeniem i zwalnianiem pamięci Blob |
| **Sanityzacja HTML (Client)** | DOMPurify | 3.2.4 | Ścisła sanityzacja podglądów DOCX, XLSX i opisów towarów w trybie Fail-Closed |
| **Komponenty Podglądu Office / Kod** | Mammoth.js, SheetJS, Prism.js | Lokalne biblioteki | Renderowanie formatów Office i plików źródłowych |
| **Serwer Aplikacji (Backend API)** | ASP.NET Core Web API | .NET 9.0 | Logika biznesowa, autoryzacja BFLA, kwarantanna uploadu, bezpieczne strumieniowanie `/raw` |
| **Sterownik Bazy Danych** | Oracle.ManagedDataAccess.Core | 23.26.301 | Dostęp do relacyjnej bazy Oracle (ODP.NET Managed) |
| **Silnik Kwarantanny Antywirusowej** | Windows Defender (`MpCmdRun.exe`) / AMSI | Systemowy | Asynchroniczny skan procesowy z limitem czasu przed zapisem na dysk SMB |
| **Serwer WWW / Reverse Proxy** | Microsoft IIS (Internet Information Services) | 10.0+ | Hosting procesów w trybie In-Process (`AspNetCoreModuleV2`) |

### 2.3. Konfiguracja i Podział Ról IIS

Wdrożenie produkcyjne wymaga **dwóch niezależnych witryn i dwóch niezależnych pul aplikacji IIS**:

#### 1. Maszyna 1 (DMZ) — Witryna `PIM.Frontend`:
- **Pula aplikacji:** `PIM_Frontend_Pool`
- **Tożsamość puli:** `ApplicationPoolIdentity` (lokalne konto systemowe o minimalnych uprawnieniach, bez dostępu do sieci wewnętrznej).
- **Katalog witryny:** `C:\inetpub\wwwroot\PIM.Frontend`
- **Uprawnienia NTFS:** Odczyt i Wykonanie dla `IIS AppPool\PIM_Frontend_Pool`.
- **Wymagane zmienne środowiskowe puli:**
  - `ASPNETCORE_ENVIRONMENT` = `Production`
  - `BackendApi__BaseUrl` = `https://<adres_wewnetrzny_maszyny_2>` (Wymuszony protokół HTTPS; brak fallbacku do HTTP).
  - `BackendApi__ApiKey` = `<Silny_Klucz_API_256bit_Wspolny_Z_Backendem>`

#### 2. Maszyna 2 (LAN) — Witryna `PIM.Backend`:
- **Pula aplikacji:** `PIM_Backend_Pool`
- **Tożsamość puli:** Dedykowane konto domenowe gMSA (np. `DOMENA\svc-pim-api$`) posiadające:
  - Uprawnienia odczytu i modyfikacji (NTFS) do udziału sieciowego `\\srvfile\zasoby\Wspolne\PIM_TEST`.
  - Uprawnienia do tworzenia i usuwania plików w katalogu kwarantanny `%TEMP%\PIM_Quarantine`.
- **Katalog witryny:** `C:\inetpub\wwwroot\PIM.Backend`
- **Wymagane zmienne środowiskowe puli:**
  - `ASPNETCORE_ENVIRONMENT` = `Production`
  - `Backend__ApiKey` = `<Silny_Klucz_API_256bit_Wspolny_Z_Frontendem>`
  - `Backend__JwtSecret` = `<Klucz_Podpisu_JWT_HMAC_SHA256_Minimum_32_Znaki>`
  - `OracleDb__Host` = `192.168.100.4`
  - `OracleDb__Port` = `1521`
  - `OracleDb__ServiceName` = `polmhurt`
  - `OracleDb__UserId` = `HURT`
  - `OracleDb__Password` = `<Tajne_Haslo_Do_Oracle>`
  - `OracleDb__AuditTable` = `PIM_TEST_LOG`
  - `FileSystem__RootPath` = `\\srvfile\zasoby\Wspolne\PIM_TEST`

### 2.4. Zabezpieczenia Sieciowe (Windows Firewall i IIS ipSecurity)
1. **Reguły Zapory Windows Firewall (Maszyna 2):**
   - Port 443 (HTTPS) na Maszynie 2 zezwala na ruch przychodzący **wyłącznie** ze statycznego adresu IP Maszyny 1 (Brama DMZ).
   - Wszelkie inne pakiety są bezwzględnie odrzucane (`DROP`).
2. **Restrykcje IIS `ipSecurity` (`PIM.Backend/web.config`):**
   - Wymaga zainstalowanego składnika Windows: `Web-IP-Security`.
   - Zastosowanie dyrektywy `allowUnlisted="false"` z wpisem `<add ipAddress="<IP_MASZYNY_1>" allowed="true" />`. Próby wywołania API z jakiegokolwiek innego źródła skutkują statusem **HTTP 403 Forbidden**.

---

## 🔐 3. Schematy Przepływu Danych, Uwierzytelniania i Podglądu PDF

### 3.1. Przebieg Procesu Logowania i Wydawania Sesji

```mermaid
sequenceDiagram
    autonumber
    actor Użytkownik as Przeglądarka Klienta
    participant FE as PIM.Frontend (DMZ Gateway)
    participant BE as PIM.Backend (Core API)
    participant Ora as Baza Danych Oracle (SOPR/RLP)

    Użytkownik->>FE: POST /api/fs/login<br/>Body: {"login": "...", "password": "..."}<br/>Header: X-Requested-With: pim
    Note over FE: Weryfikacja nagłówka CSRF (X-Requested-With)<br/>Rate Limiting: login partition (max 20/min per IP)
    FE->>BE: POST /api/fs/login (HTTPS)<br/>Headers: X-API-Key, X-PIM-Client-IP<br/>Body: {"login": "...", "password": "..."}
    Note over BE: Weryfikacja X-API-Key w stałym czasie<br/>Weryfikacja licznika Lockout per Client IP oraz per Login
    BE->>Ora: SELECT SKRT, STRN, NOPR FROM SOPR WHERE UPPER(SKRT) = ...
    Ora-->>BE: Rekord użytkownika ze skrótem hasła STRN
    Note over BE: Stałoczasowa weryfikacja hasła (ComputeOracleStrnHash)
    BE->>Ora: SELECT DISTINCT NRLE FROM RLP WHERE NPRC = :nopr AND NRLE IN (168, 167)
    Ora-->>BE: Role użytkownika (168=admin, 167=user)
    Note over BE: Generowanie tokenu JWT (HS256, TTL 60m)<br/>Claims: sub, role, nopr, jti, iss, aud, exp
    BE-->>FE: HTTP 200 OK<br/>Body: {"success": true, "username": "...", "role": "admin", "nopr": 1234, "token": "ey..."}
    Note over FE: Przechwycenie tokenu sesyjnego.<br/>Usunięcie pola 'token' z JSON response.<br/>Ustawienie ciasteczka __Host-pim
    FE-->>Użytkownik: HTTP 200 OK<br/>Set-Cookie: __Host-pim=ey...; HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=3600<br/>Body: {"success": true, "username": "...", "role": "admin", "nopr": 1234}
    Note over Użytkownik: Zapis w sessionStorage wyłącznie: username, role, nopr.<br/>Brak tokenu JWT w pamięci skryptu!
```

### 3.2. Przebieg Bezpiecznego Pobierania i Podglądu Dokumentu PDF

Poniższy diagram ilustruje architekturę rozwiązania problemu podglądu PDF — od wyboru pliku przez użytkownika, przez autoryzację i walidację, aż po renderowanie w odizolowanej ramce iframe:

```mermaid
sequenceDiagram
    autonumber
    actor Użytkownik as Przeglądarka Klienta (SPA)
    participant JS as Moduł Kliencki (app.js)
    participant Iframe as Kontener <iframe id="preview-pdf-frame">
    participant FE as PIM.Frontend (Gateway DMZ)
    participant BE as PIM.Backend (Core API)
    participant SMB as Udział Sieciowy SMB

    Użytkownik->>JS: Wybór pliku z listy (np. ATEST_JAKOSCI.pdf)
    Note over JS: 1. hideAllPreviews()<br/>2. Revoke poprzedniego URL.revokeObjectURL()<br/>3. Reset iframe.src = 'about:blank'
    JS->>FE: GET /api/fs/raw?path=\PRODUCENT\INDEKS\ATEST_JAKOSCI.pdf<br/>Cookie: __Host-pim=ey...
    Note over FE: 1. Weryfikacja obecności ciasteczka __Host-pim (lub 401)<br/>2. Wstrzyknięcie nagłówka Authorization: Bearer <token><br/>3. Dołączenie X-API-Key oraz X-PIM-Client-IP
    FE->>BE: GET /api/fs/raw?path=... (HTTPS)<br/>Headers: Authorization, X-API-Key, X-PIM-Client-IP
    Note over BE: 1. Weryfikacja X-API-Key i JWT<br/>2. ValidateAndResolvePath (ochrona Path Traversal)<br/>3. EnsureVisibleTo (sprawdzenie BFLA dla roli user)<br/>4. GetMimeType -> 'application/pdf'<br/>5. Weryfikacja białej listy podglądu inline
    BE->>SMB: Odczyt strumienia pliku z udziału sieciowego
    SMB-->>BE: Strumień binarny pliku PDF
    BE-->>FE: HTTP 200 OK (lub 206 Partial Content)<br/>Content-Type: application/pdf<br/>Content-Disposition: inline; filename="ATEST_JAKOSCI.pdf"<br/>X-Content-Type-Options: nosniff<br/>Content-Security-Policy: sandbox; default-src 'none'<br/>Cache-Control: no-store
    FE-->>JS: HTTP 200 OK (strumień binarny pliku PDF)
    Note over JS: 1. Asercja: if (!res.ok) throw Error(...)<br/>2. Pobranie bufora: await res.arrayBuffer()<br/>3. Jawny typ: new Blob([buf], { type: 'application/pdf' })<br/>4. Utworzenie adresu: activeMediaObjectUrl = URL.createObjectURL(blob)
    JS->>Iframe: previewPdfFrame.src = activeMediaObjectUrl (blob:https://...)
    Note over Iframe: Silnik przeglądarki weryfikuje CSP dokumentu głównego (index.html):<br/>Dyrektywa frame-src 'self' blob: zezwala na schemat blob:<br/>Dyrektywa worker-src 'self' blob: zezwala na PDF Worker
    Iframe-->>Użytkownik: Prawidłowe wyrenderowanie interaktywnego podglądu PDF!
```

---

## 📜 4. Ścisłe Kontrakty Danych i Specyfikacja REST API

Wszystkie odpowiedzi API zwracają nagłówek `Content-Type: application/json; charset=utf-8` (z wyjątkiem strumieni binarnych w punkcie `/raw`).

### 4.1. Uniwersalny Format Błędu (Error Contract)
W środowisku produkcyjnym serwer pod żadnym pozorem nie zwraca komunikatów wyjątków systemowych (`ex.Message`), ścieżek fizycznych dysków serwera ani stack trace'a.

```json
{
  "success": false,
  "message": "Opis błędu zrozumiały dla użytkownika.",
  "errorId": "a1b2c3d4"
}
```
*Gdzie `errorId` to 8-znakowy identyfikator hex incydentu rejestrowany w wewnętrznych logach serwera dla celów diagnostycznych.*

### 4.2. Zestawienie Punktów Końcowych REST API

#### 1. `POST /api/fs/login`
- **Dostęp:** Publiczny (Rate Limiting: max 20/min per IP).
- **Nagłówek CSRF:** Wymagany `X-Requested-With: pim`.
- **Request Body:**
  ```json
  {
    "login": "jnowak",
    "password": "TajneHaslo123!"
  }
  ```
- **Response HTTP 200 (z Gateway do Przeglądarki):**
  - Nagłówek: `Set-Cookie: __Host-pim=<token>; HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=3600`
  - Body:
    ```json
    {
      "success": true,
      "message": "Zalogowano pomyślnie",
      "username": "JNOWAK",
      "role": "admin",
      "nopr": 1054
    }
    ```
- **Kody błędów:** 
  - `400 Bad Request` (Błędne dane uwierzytelniające lub zablokowane konto).
  - `403 Forbidden` (Brak nagłówka CSRF).
  - `429 Too Many Requests` (Przekroczony limit prób logowania).

#### 2. `POST /api/fs/logout`
- **Dostęp:** Wymaga ważnej sesji (`__Host-pim` / Bearer token).
- **Nagłówek CSRF:** Wymagany `X-Requested-With: pim`.
- **Działanie:** 
  - Gateway przesyła token do Backend API, który umieszcza `jti` na czarnej liście w dedykowanym cache bezpieczeństwa.
  - Gateway czyści ciasteczko: `Set-Cookie: __Host-pim=; HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=0; Expires=Thu, 01 Jan 1970 00:00:00 GMT`.
- **Response HTTP 200:**
  ```json
  {
    "success": true,
    "message": "Sesja została pomyślnie zakończona."
  }
  ```

#### 3. `GET /api/fs/version`
- **Dostęp:** Uwierzytelniony (sesja). *Uwaga: Zgodnie z BE-7 wyeliminowano pole `rootPath`.*
- **Response HTTP 200:**
  ```json
  {
    "version": "1.3.0",
    "lastModified": "2026-10-26 12:00:00",
    "buildName": "PIM.Backend",
    "maxFileSizeMB": 10
  }
  ```

#### 4. `GET /api/fs/ls?path={relativePath}`
- **Dostęp:** Wymaga ważnej sesji.
- **Autoryzacja (BFLA):** Użytkownik o roli `user` nie ma wglądu w katalog `ARCHIWUM` ani w pliki luźne poziomu 0 i 1.
- **Parametry query:** `path` — ścieżka względna katalogu (np. `\PRODUCENT_A\INDEKS_123`).
- **Response HTTP 200:** Zwraca listę obiektów `FileItemDto` ze ścieżkami względnymi.
- **Kody błędów:** `401 Unauthorized`, `403 Forbidden` (naruszenie BFLA lub próba Path Traversal).

#### 5. `GET /api/fs/search?path={relativePath}&query={query}`
- **Dostęp:** Wymaga ważnej sesji.
- **Bezpieczeństwo (S-01):** Parametr `query` podlega ścisłej walidacji:
  - Odrzucane są znaki `\`, `/`, `:`, `*`, `?`, `\0` oraz sekwencja `..`.
  - Wyszukiwarka ignoruje wyniki leżące poza katalogiem głównym zasobów.
- **Rate Limiting:** Max 20 zapytań / minutę per IP.
- **Response HTTP 200:** Tablica pasujących plików `FileItemDto`.

#### 6. `GET /api/fs/meta?path={relativePath}`
- **Dostęp:** Wymaga ważnej sesji + sprawdzenie `EnsureVisibleTo`.
- **Response HTTP 200:** Metadane pliku wraz ze zsanityzowanym opisem Oracle.

#### 7. `GET /api/fs/raw?path={relativePath}` (Specyfikacja Strumieniowania PDF i Plików)
- **Dostęp:** Wymaga ważnej sesji + sprawdzenie `EnsureVisibleTo`.
- **Kontrakt Strumieniowania dla Plików PDF:**
  - **Nagłówek `Content-Type`:** `application/pdf`
  - **Nagłówek `Content-Disposition`:** `inline; filename="<nazwa_pliku.pdf>"` (dla formatów z białej listy inline; dla pozostałych `attachment`).
  - **Nagłówek `X-Content-Type-Options`:** `nosniff`
  - **Nagłówek `Content-Security-Policy`:** `sandbox; default-src 'none'`
  - **Nagłówek `Cache-Control`:** `no-store, no-cache, must-revalidate`
  - **Obsługa Range:** `enableRangeProcessing: true` (umożliwia stronicowanie dużych dokumentów PDF ze statusem `HTTP 206 Partial Content`).
- **Kody błędów:**
  - `401 Unauthorized` (Brak sesji).
  - `403 Forbidden` (Brak uprawnień do pliku, np. `ARCHIWUM` dla roli `user`).
  - `404 Not Found` (Plik nie istnieje — zwrot z obiektem JSON `{"success": false, "message": "Plik nie został odnaleziony."}`).
  - `500 Internal Server Error` (Awaria odczytu I/O z udziału SMB — logowana z `errorId`).

#### 8. `POST /api/fs/upload`
- **Dostęp:** Wymaga roli `admin` (zweryfikowanej w tokenie sesji).
- **Nagłówek CSRF:** Wymagany `X-Requested-With: pim`.
- **Body:** `multipart/form-data` zawierający: plik, `targetPath`, `fileType`, `folderDepth`.
- **Pipeline:** Kwarantanna `%TEMP%\PIM_Quarantine` ➔ Skan Defender ➔ Atomowy zapis `FileMode.CreateNew` ➔ Audyt Oracle.

#### 9. `POST /api/fs/archive`
- **Dostęp:** Wymaga roli `admin`.
- **Nagłówek CSRF:** Wymagany `X-Requested-With: pim`.
- **Request Body:** `{"filePath": "\\PRODUCENT_A\\INDEKS_123\\STARY.pdf"}`.

---

## 🛡️ 5. Standardy Bezpieczeństwa Implementacji (Security Guidelines)

### 5.1. Standard Bezpieczeństwa Podglądu Dokumentów PDF i Kontenerów Ramkowych (Iframe & CSP)

Aby zagwarantować pełne bezpieczeństwo przed atakami typu Clickjacking, XSS oraz kompromitacją kontekstu SPA, architektura podglądu PDF opiera się na 4 filarach:

1. **Konfiguracja Content-Security-Policy (CSP) w `PIM.Frontend/Program.cs`:**
   Nagłówek CSP na serwerze brzegowym musi jawnie dopuszczać ładowanie bloba w ramkach i obsłużyć workery:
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
   *Uwaga: Dyrektywa `frame-src 'self' blob:;` jest krytyczna dla odblokowania podglądu PDF.*

2. **Kliencki Kontrakt Obsługi Bloba i Cyklu Życia Pamięci (`app.js`):**
   Implementacja funkcji podglądu PDF w `app.js` musi spełniać poniższy wzorzec:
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
   oraz czyszczenie ramki w `hideAllPreviews()`:
   ```javascript
   function hideAllPreviews() {
       ...
       if (previewPdfContainer) previewPdfContainer.classList.add('hidden');
       if (previewPdfFrame) previewPdfFrame.src = 'about:blank';
       if (activeMediaObjectUrl) {
           URL.revokeObjectURL(activeMediaObjectUrl);
           activeMediaObjectUrl = null;
       }
   }
   ```

3. **Backendowe Bezpieczeństwo Serwowania Strumieni (`PIM.Backend/Program.cs`):**
   Endpoint `/raw` chroni przed atakami MIME Confusion za pomocą `X-Content-Type-Options: nosniff` oraz izoluje surową treść nagłówkiem `Content-Security-Policy: sandbox; default-src 'none'`. Wyjątki I/O są rejestrowane z kodem `errorId`, eliminując puste bloki `catch {}`.

4. **Niezależne Obliczanie Głębokości Folderu w UI:**
   Po usunięciu ścieżki fizycznej `rootPath` z API w zadaniu BE-7, skrypt UI oblicza głębokość bezpośrednio ze ścieżki względnej:
   ```javascript
   function getItemDepth(p) {
       return p ? p.split(/[\\/]+/).filter(Boolean).length : 0;
   }
   function getRelativePathFromRoot(p) {
       return p || '\\';
   }
   ```

### 5.2. Ochrona przed Path Traversal w Wyszukiwarce Plików (Zadanie S-01)
- W metodzie `FastSearchDirectory` oraz endpointcie `/search`:
  - Parametr `query` jest sprawdzany pod kątem niedozwolonych znaków: `\`, `/`, `:`, `..`, `\0`.
  - Wyszukiwanie jest odrzucane z kodem HTTP 400 Bad Request w przypadku wykrycia prób manipulacji ścieżką.
  - Każdy odnaleziony plik jest weryfikowany kotwicą separatora katalogu: `f.FullName.StartsWith(canonicalRoot + Path.DirectorySeparatorChar)`.

### 5.3. Izolacja Pamięci Podręcznej Bezpieczeństwa (Security Cache Isolation)
- W `PIM.Backend`:
  - Tokeny unieważnione (`jti`) oraz liczniki prób logowania przechowywane są w dedykowanej instancji pamięci z flagą `Priority = CacheItemPriority.NeverRemove`.
  - Zapobiega to atakom typu Cache Eviction DoS, w których zalanie serwera unikalnymi zapytaniami usuwało wpisy blokad lub odblokowywało unieważnione tokeny.

---

## 🎯 6. Podsumowanie Wdrożenia dla Zespołu Programistycznego

1. **Frontend Developer:**
   - Wdrożenie poprawki CSP w `PIM.Frontend/Program.cs` (`frame-src 'self' blob:; worker-src 'self' blob:;`).
   - Refaktoryzacja `renderFilePreview` w `PIM.Frontend/wwwroot/js/app.js` (weryfikacja `res.ok`, pobranie `arrayBuffer`, `new Blob([arrayBuffer], { type: 'application/pdf' })`, reset `src = 'about:blank'`).
   - Zastąpienie zależności od `rootPath` w `app.js` funkcją `getItemDepth`.
   - Wymuszenie HTTPS dla `BaseUrl` w środowisku produkcyjnym bramki DMZ.
   - Aktualizacja testów automatycznych `FrontendTests` (weryfikacja `frame-src`).

2. **Backend Developer:**
   - Obsługa błędów i logowanie w `/api/fs/raw` z unikalnym `errorId` oraz nagłówkiem `Cache-Control: no-store`.
   - Walidacja parametru `query` w `FileSystemService` pod kątem eliminacji Path Traversal.
   - Izolacja pamięci podręcznej dla unieważnień tokenów sesyjnych.

3. **Audytor Security & QA (Claude Code - READ-ONLY):**
   - Weryfikacja działania podglądu PDF i braku naruszeń CSP w konsoli deweloperskiej.
   - Potwierdzenie usunięcia podatności Q-01, Q-02 oraz S-01.
