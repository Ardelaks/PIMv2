# 🏛️ Architektura Techniczna Systemu PIM (System Architecture Specification)

**Projekt:** PIM (Product Information Management)  
**Wersja dokumentu:** 2.0.0 (Weryfikacja Bezpieczeństwa i Produkcyjności)  
**Data opracowania:** Październik 2026  
**Status:** Zatwierdzony do implementacji przez AI Dev Team  
**Autor:** Główny Architekt Oprogramowania & Tech Lead (Gemini Architect)  

---

## 📌 1. Podsumowanie Wymagań i Założeń Architektonicznych

### 1.1. Przeznaczenie Systemu
System **PIM (Product Information Management)** to korporacyjne rozwiązanie dedykowane do centralnego zarządzania dokumentacją techniczną, atestami, deklaracjami zgodności CE, kartami charakterystyki oraz plikami multimedialnymi powiązanymi z indeksami towarowymi. System integruje relacyjną bazę danych Oracle (system ERP/HURT) z centralnym zasobem plikowym Windows SMB (`\\srvfile\zasoby\Wspolne\PIM_TEST` / `\\srvfile\PRODUKTY`).

### 1.2. Wymogi Środowiska Produkcyjnego i Zasady Architektoniczne
1. **Obrona w głąb (Defense-in-Depth):** Każda warstwa (Brama DMZ, Magistrala wewnętrzna, Logika API, Baza Oracle, System Plików) posiada autonomiczne mechanizmy weryfikacji uprawnień.
2. **Architektura dwumaszynowa (Two-Tier Separation):** Całkowite fizyczne i logiczne odseparowanie serwera brzegowego (DMZ) od wewnętrznego serwera przetwarzania danych (LAN).
3. **Zasada minimalnych uprawnień (Least Privilege):** Pula aplikacji DMZ nie posiada uprawnień sieciowych do udziału SMB ani poświadczeń bazy danych Oracle.
4. **Zasada Fail-Closed:** Każdy błąd konfiguracji (brak klucza, brak zmiennej środowiskowej, wykrycie klucza `DEV-ONLY` na produkcji) skutkuje natychmiastowym przerwaniem uruchomienia procesu (Startup Guard). Wszelkie błędy sanityzacji treści HTML powodują zablokowanie wyświetlania zawartości.
5. **Zero-Trust w Komunikacji Między-Serwerowej:** Całość ruchu wewnętrznego pomiędzy bramą a API jest szyfrowana (HTTPS), uwierzytelniana kryptograficznym kluczem `X-API-Key` w stałym czasie oraz ograniczona na poziomie reguł IIS `ipSecurity` i Windows Firewall.
6. **Ochrona Tożsamości i Brak Wycieków Danych:** Klient przeglądarkowy nie ma bezpośredniego dostępu do surowego tokenu JWT (eliminacja kradzieży tożsamości przez XSS dzięki `HttpOnly` cookie). Błędy serwera nie ujawniają ścieżek fizycznych, zapytań SQL ani stosu wywołań (`errorId`).

---

## 🏗️ 2. Topologia Sieciowa, Stos Technologiczny i Konfiguracja IIS

### 2.1. Schemat Topologii Dwumaszynowej

```mermaid
flowchart TD
    subgraph Internet_Intranet["Przeglądarki Użytkowników (Strefa Korporacyjna)"]
        UserBrowser["Przeglądarka Klienta (SPA)\n- Ciasteczko __Host-pim (HttpOnly, Secure, SameSite=Strict)\n- Nagłówek CSRF X-Requested-With: pim\n- Zero tokenów w sessionStorage"]
    end

    subgraph Machine1["Maszyna 1: Serwer Brzegowy DMZ (PIM.Frontend)"]
        FE_IIS["IIS 10.0 (Port 443 HTTPS)\n- Pula: PIM_Frontend_Pool (ApplicationPoolIdentity)\n- Statyczny Web Server (wwwroot/index.html + js/app.js)\n- Nagłówki CSP: script-src 'self' (brak unsafe-inline)\n- Multi-tier Rate Limiting (login: 20/min, upload: 60/min, global: 600/min)\n- HTTP-Only Cookie ➔ Bearer JWT Translation\n- CSRF Header Validation\n- ForwardedHeadersOptions (X-Forwarded-For)"]
    end

    subgraph Machine2["Maszyna 2: Serwer Aplikacji i Danych LAN (PIM.Backend)"]
        BE_IIS["IIS 10.0 (Port 443 HTTPS - Tylko Wewnętrzny IP)\n- Pula: PIM_Backend_Pool (Domenowe gMSA)\n- Constant-Time ApiKey Auth (X-API-Key)\n- Trusted Client IP Resolver (X-PIM-Client-IP)\n- JWT HS256 Token Engine (60 min TTL, claims: iss, aud, exp, jti)\n- Token Blacklist Revocation (IMemoryCache)\n- Server-side BFLA Guard (Blokada folderu ARCHIWUM dla user)\n- Antivirus Scan Pipeline (MpCmdRun / Defender w %TEMP%)\n- Path Traversal & Junction Resolver (F-17)\n- Global Exception Handler (Unikalny errorId)"]
    end

    subgraph Storage_DB["Zasoby Danych Firmowych"]
        OracleDB[("Baza Danych Oracle\n- Port 1521 TCP\n- Tabele: SOPR, RLP, SLZ, TWR, PRD\n- Tabela audytu: PIM_TEST_LOG / PIM_AUDIT_LOG")]
        FileShare[("Udział Plikowy Windows SMB\n- Port 445 TCP\n- Ścieżka: \\srvfile\\zasoby\\Wspolne\\PIM_TEST\n- Uprawnienia NTFS wyłącznie dla konta gMSA")]
    end

    UserBrowser -->|HTTPS 443\nCiasteczko __Host-pim| FE_IIS
    FE_IIS -->|HTTPS 443 (LAN)\nX-API-Key + X-PIM-Client-IP + Bearer JWT| BE_IIS
    BE_IIS -->|TCP 1521 (ODP.NET)| OracleDB
    BE_IIS -->|TCP 445 (SMB gMSA)| FileShare
```

### 2.2. Stos Technologiczny

| Warstwa / Moduł | Technologia | Wersja | Rola w Systemie |
| :--- | :--- | :--- | :--- |
| **Brama Brzegowa (Frontend Gateway)** | ASP.NET Core Web SDK | .NET 9.0 | Reverse proxy, translacja sesji, ochrona CSRF i Rate Limiting |
| **Interfejs Użytkownika (UI)** | HTML5, JavaScript (ES6+), Tailwind CSS | Standalone | Responsywny interfejs użytkownika bez zewnętrznych zależności CDN |
| **Sanityzacja HTML (Client)** | DOMPurify | 3.2.4 | Ścisła sanityzacja podglądów DOCX, XLSX i opisów towarów |
| **Komponenty Podglądu** | Mammoth.js, SheetJS, Prism.js | Lokalne biblioteki | Renderowanie formatów Office i plików źródłowych |
| **Serwer Aplikacji (Backend API)** | ASP.NET Core Web API | .NET 9.0 | Logika biznesowa, kontrola dostępu BFLA, kwarantanna i upload |
| **Sterownik Bazy Danych** | Oracle.ManagedDataAccess.Core | 23.26.301 | Dostęp do relacyjnej bazy Oracle (ODP.NET Managed) |
| **Silnik Kwarantanny Antywirusowej** | Windows Defender (`MpCmdRun.exe`) / AMSI | Systemowy | Skanowanie plików tymczasowych przed zapisem na dysk sieciowy |
| **Serwer WWW / Reverse Proxy** | Microsoft IIS (Internet Information Services) | 10.0+ | Hosting procesów w trybie In-Process (`AspNetCoreModuleV2`) |

### 2.3. Konfiguracja i Podział Ról IIS

Wdrożenie produkcyjne wymaga **dwóch niezależnych witryn i dwóch niezależnych pul aplikacji IIS**:

#### 1. Maszyna 1 (DMZ) — Witryna `PIM.Frontend`:
- **Pula aplikacji:** `PIM_Frontend_Pool`
- **Tożsamość puli:** `ApplicationPoolIdentity` (lokalne konto systemowe, bez dostępu do sieci wewnętrznej).
- **Katalog witryny:** `C:\inetpub\wwwroot\PIM.Frontend`
- **Uprawnienia NTFS:** Odczyt i Wykonanie dla `IIS AppPool\PIM_Frontend_Pool`.
- **Wymagane zmienne środowiskowe puli:**
  - `ASPNETCORE_ENVIRONMENT` = `Production`
  - `BackendApi__BaseUrl` = `https://<adres_wewnetrzny_maszyny_2>` (Wymagany protokół HTTPS).
  - `BackendApi__ApiKey` = `<Silny_Klucz_API_256bit_Wspolny_Z_Backendem>`

#### 2. Maszyna 2 (LAN) — Witryna `PIM.Backend`:
- **Pula aplikacji:** `PIM_Backend_Pool`
- **Tożsamość puli:** Dedykowane konto domenowe gMSA (np. `DOMENA\svc-pim-api$`) posiadające:
  - Uprawnienia odczytu i zapisu (NTFS) do udziału sieciowego `\\srvfile\zasoby\Wspolne\PIM_TEST`.
  - Uprawnienia do tworzenia plików w katalogu kwarantanny `%TEMP%\PIM_Quarantine`.
- **Katalog witryny:** `C:\inetpub\wwwroot\PIM.Backend`
- **Wymagane zmienne środowiskowe puli:**
  - `ASPNETCORE_ENVIRONMENT` = `Production`
  - `Backend__ApiKey` = `<Silny_Klucz_API_256bit_Wspolny_Z_Frontendem>`
  - `Backend__JwtSecret` = `<Klucz_Podpisu_JWT_HMAC_SHA256_Minimum_32_Znaki>`
  - `OracleDb__Host` = `192.168.100.4` (lub nazwa serwera Oracle)
  - `OracleDb__Port` = `1521`
  - `OracleDb__ServiceName` = `polmhurt`
  - `OracleDb__UserId` = `HURT` (lub dedykowany użytkownik `PIM_APP`)
  - `OracleDb__Password` = `<Tajne_Haslo_Do_Oracle>`
  - `OracleDb__AuditTable` = `PIM_TEST_LOG` (lub produkcyjna tabela audytu)
  - `FileSystem__RootPath` = `\\srvfile\zasoby\Wspolne\PIM_TEST`

### 2.4. Zabezpieczenia Sieciowe (Windows Firewall i IIS ipSecurity)
1. **Reguły Zapory (Machine 2):**
   - Port 443 (HTTPS) na Maszynie 2 zezwala na połączenia przychodzące **wyłącznie** ze statycznego adresu IP Maszyny 1 (Frontend Gateway).
   - Wszystkie inne próby połączenia z portem backendu są natychmiast odrzucane (`DROP`).
2. **Restrykcje IIS `ipSecurity` (`PIM.Backend/web.config`):**
   - Zastosowanie reguły `allowUnlisted="false"` z dozwolonym tylko adresem IP Maszyny 1. Wywołanie API z innego hosta skutkuje kodem HTTP 403 Forbidden.

---

## 🔐 3. Schemat Uwierzytelniania, Sesji i Przepływu Żądań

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
    Note over BE: Weryfikacja X-API-Key w stałym czasie<br/>Sprawdzenie licznika Lockout per Client IP + Login
    BE->>Ora: SELECT SKRT, STRN, NOPR FROM SOPR WHERE UPPER(SKRT) = ...
    Ora-->>BE: Rekord użytkownika ze skrótem hasła STRN
    Note over BE: Weryfikacja hasła (ComputeOracleStrnHash w stałym czasie)
    BE->>Ora: SELECT DISTINCT NRLE FROM RLP WHERE NPRC = :nopr AND NRLE IN (168, 167)
    Ora-->>BE: Role użytkownika (168=admin, 167=user)
    Note over BE: Wygenerowanie tokenu JWT (HS256, TTL 60m)<br/>Payload: sub, role, nopr, jti, iss, aud, exp, iat
    BE-->>FE: HTTP 200 OK<br/>Body: {"success": true, "username": "...", "role": "admin", "nopr": 1234, "token": "ey..."}
    Note over FE: Przechwycenie tokenu sesyjnego.<br/>Usunięcie pola 'token' z JSON response.<br/>Ustawienie ciasteczka __Host-pim
    FE-->>Użytkownik: HTTP 200 OK<br/>Set-Cookie: __Host-pim=ey...; HttpOnly; Secure; SameSite=Strict; Path=/<br/>Body: {"success": true, "username": "...", "role": "admin", "nopr": 1234}
    Note over Użytkownik: Zapis w sessionStorage wyłącznie: username, role, nopr.<br/>Brak tokenu JWT w pamięci skryptu!
```

### 3.2. Przebieg Zapytań Chronionych (np. Wgrywanie Pliku)

```mermaid
sequenceDiagram
    autonumber
    actor Użytkownik as Przeglądarka Klienta
    participant FE as PIM.Frontend (DMZ Gateway)
    participant BE as PIM.Backend (Core API)
    participant Defender as Antywirus (MpCmdRun / Defender)
    participant SMB as Udział Sieciowy SMB

    Użytkownik->>FE: POST /api/fs/upload (multipart/form-data)<br/>Cookie: __Host-pim=ey...<br/>Header: X-Requested-With: pim
    Note over FE: 1. Weryfikacja nagłówka CSRF (X-Requested-With)<br/>2. Rate Limiting (upload partition: 60/min)<br/>3. Odczyt ciasteczka __Host-pim
    FE->>BE: POST /api/fs/upload<br/>Headers: Authorization: Bearer ey..., X-API-Key, X-PIM-Client-IP<br/>Body: multipart/form-data
    Note over BE: 1. Weryfikacja X-API-Key<br/>2. Weryfikacja JWT (podpis, exp, jti blacklist, iss, aud)<br/>3. Asercja roli admin (currentUser.Role == 'admin')<br/>4. Walidacja rozszerzenia (whitelist) i Magic Bytes<br/>5. Zapis do katalogu kwarantanny (%TEMP%\PIM_Quarantine)
    BE->>Defender: Skanowanie pliku: MpCmdRun.exe -Scan -ScanType 3 -File ...
    Defender-->>BE: Kod wyjścia: 0 (Plik czysty)
    Note over BE: 6. Walidacja i kanonizacja ścieżki docelowej<br/>7. Sprawdzenie istniejącej wersji pliku
    opt Istnieje poprzednia wersja pliku
        BE->>SMB: Przeniesienie pliku do folderu ARCHIWUM<br/>(NAZWA_YYYY_MM_DD_NOPR.ext)
    end
    BE->>SMB: Atomowy zapis nowego pliku (FileMode.CreateNew)
    BE-->>FE: HTTP 200 OK<br/>Body: {"success": true, "message": "Plik został pomyślnie dodany", "relativePath": "\\PRODUCENT\\KOD\\plik.pdf"}
    FE-->>Użytkownik: HTTP 200 OK<br/>Body: {"success": true, "message": "Plik został pomyślnie dodany", "relativePath": "..."}
```

### 3.3. Specyfikacja Ciasteczka Sesyjnego i Ochrony CSRF
- **Nazwa ciasteczka:** `__Host-pim`
  - Prefiks `__Host-` gwarantuje w standardzie W3C/IETF, że ciasteczko:
    1. Może być ustawione wyłącznie przez HTTPS (`Secure`).
    2. Jest ograniczone do bieżącej domeny hosta (brak subdomen).
    3. Musi posiadać atrybut `Path=/`.
- **Flagi ciasteczka:**
  - `HttpOnly`: Całkowicie uniemożliwia odczyt ciasteczka przez JavaScript (`document.cookie` zwraca pusty ciąg), uniemożliwiając kradzież sesji przy atakach XSS.
  - `Secure`: Wymusza przesyłanie ciasteczka wyłącznie przez szyfrowany kanał HTTPS.
  - `SameSite=Strict`: Przeglądarka nie dołącza ciasteczka do jakichkolwiek zapytań pochodzących z domen zewnętrznych (w tym kliknięć w linki zewnętrzne).
  - `Max-Age=3600`: 60 minut ważności (spójne z czasem życia JWT).
- **Nagłówek CSRF:**
  - Każde żądanie mutujące stan serwera (`POST`, `PUT`, `DELETE`) musi zawierać nagłówek:
    `X-Requested-With: pim`
  - Gateway weryfikuje nagłówek przed przetworzeniem żądania. W przypadku braku nagłówka natychmiast zwraca `HTTP 403 Forbidden` (`{"success": false, "message": "Brak wymaganego nagłówka ochrony CSRF."}`).

---

## 📜 4. Ścisłe Kontrakty Danych i Specyfikacja REST API

Wszystkie odpowiedzi API zwracają nagłówek `Content-Type: application/json; charset=utf-8` (z wyjątkiem strumieni plików w `/raw`).

### 4.1. Uniwersalny Format Błędu (Error Contract)
W środowisku produkcyjnym serwer pod żadnym pozorem nie zwraca komunikatów wyjątków systemowych (`ex.Message`), ścieżek fizycznych dysków serwera ani stack trace'a.

```json
{
  "success": false,
  "message": "Opis błędu zrozumiały dla użytkownika.",
  "errorId": "a1b2c3d4"
}
```
*Gdzie `errorId` to 8-znakowy identyfikator GUID incydentu rejestrowany w wewnętrznych logach serwera dla celów diagnostycznych.*

### 4.2. Zestawienie Punktów Końcowych REST API

#### 1. `POST /api/fs/login`
- **Dostęp:** Publiczny (z ochroną Rate Limiting: max 20/min per IP).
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
  - Gateway przesyła token do Backend API, który umieszcza `jti` na czarnej liście w pamięci podręcznej RAM.
  - Gateway czyści ciasteczko: `Set-Cookie: __Host-pim=; HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=0; Expires=Thu, 01 Jan 1970 00:00:00 GMT`.
- **Response HTTP 200:**
  ```json
  {
    "success": true,
    "message": "Sesja została pomyślnie zakończona."
  }
  ```

#### 3. `GET /api/fs/version`
- **Dostęp:** Uwierzytelniony (sesja). *Uwaga: Usunięto wyciek `rootPath`.*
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
- **Autoryzacja (BFLA):** Użytkownik o roli `user` nie ma wglądu w katalog `ARCHIWUM` ani w pliki luźne poziomu 0 i 1 (filtry serwerowe).
- **Parametry query:** `path` — ścieżka względna katalogu (np. `\PRODUCENT_A\INDEKS_123`).
- **Response HTTP 200:**
  ```json
  {
    "currentPath": "\\PRODUCENT_A\\INDEKS_123",
    "relativePath": "\\PRODUCENT_A\\INDEKS_123",
    "parentPath": "\\PRODUCENT_A",
    "relativeParentPath": "\\PRODUCENT_A",
    "items": [
      {
        "name": "KARTA_PRODUKTU.pdf",
        "path": "\\PRODUCENT_A\\INDEKS_123\\KARTA_PRODUKTU.pdf",
        "relativePath": "\\PRODUCENT_A\\INDEKS_123\\KARTA_PRODUKTU.pdf",
        "isDirectory": false,
        "extension": "pdf",
        "sizeBytes": 245120,
        "formattedSize": "239.4 KB",
        "dateModified": "2026-10-15T09:30:00Z",
        "dateCreated": "2026-10-10T14:15:00Z",
        "isHidden": false
      }
    ],
    "totalFiles": 1,
    "totalDirectories": 0,
    "totalSizeFormatted": "239.4 KB"
  }
  ```
- **Kody błędów:** `401 Unauthorized`, `403 Forbidden` (Próba wejścia do `ARCHIWUM` przez `user` lub Path Traversal).

#### 5. `GET /api/fs/search?path={relativePath}&query={query}`
- **Dostęp:** Wymaga ważnej sesji.
- **Rate Limiting:** Dedykowany limit na bramie: max 20 zapytań / minutę per IP.
- **Response HTTP 200:** Zwraca listę pasujących obiektów `FileItemDto` (z zamaskowanymi ścieżkami UNC).

#### 6. `GET /api/fs/meta?path={relativePath}`
- **Dostęp:** Wymaga ważnej sesji + sprawdzenie `EnsureVisibleTo`.
- **Response HTTP 200:**
  ```json
  {
    "fileName": "INDEKS_123_Karta.pdf",
    "relativePath": "\\PRODUCENT_A\\INDEKS_123_Karta.pdf",
    "extension": "pdf",
    "sizeBytes": 1048576,
    "formattedSize": "1.0 MB",
    "dateCreated": "2026-09-01T10:00:00Z",
    "dateModified": "2026-10-12T11:20:00Z",
    "attributes": "Archive",
    "oracleDescriptionHtml": "<b>Opis pobrany z bazy Oracle</b>"
  }
  ```

#### 7. `GET /api/fs/raw?path={relativePath}`
- **Dostęp:** Wymaga ważnej sesji + sprawdzenie `EnsureVisibleTo`.
- **Nagłówki bezpieczeństwa odpowiedzi:**
  - `X-Content-Type-Options: nosniff`
  - `Content-Security-Policy: sandbox; default-src 'none'`
  - Dla plików z białej listy podglądu inline (`.pdf`, `.jpg`, `.png`, `.txt`): `Content-Disposition: inline`.
  - Dla pozostałych plików: wymuszone pobranie `Content-Disposition: attachment; filename="..."`.

#### 8. `POST /api/fs/upload`
- **Dostęp:** Wymaga roli `admin` (zweryfikowanej w tokenie sesji).
- **Nagłówek CSRF:** Wymagany `X-Requested-With: pim`.
- **Body:** `multipart/form-data` zawierający:
  - `file`: Binarny strumień pliku.
  - `targetPath`: Ścieżka docelowa względna.
  - `fileType`: Typ pliku (zgodny ze słownikiem Oracle `SLZ`).
  - `folderDepth`: Głębokość struktury katalogów.
- **Response HTTP 200:**
  ```json
  {
    "success": true,
    "message": "Plik 'INDEKS_123_SPECYFIKACJA.pdf' został pomyślnie dodany.",
    "filePath": "\\PRODUCENT_A\\INDEKS_123\\INDEKS_123_SPECYFIKACJA.pdf"
  }
  ```

#### 9. `POST /api/fs/archive`
- **Dostęp:** Wymaga roli `admin`.
- **Nagłówek CSRF:** Wymagany `X-Requested-With: pim`.
- **Request Body:**
  ```json
  {
    "filePath": "\\PRODUCENT_A\\INDEKS_123\\STARY_DOKUMENT.pdf"
  }
  ```
- **Response HTTP 200:**
  ```json
  {
    "success": true,
    "message": "Plik został pomyślnie zarchiwizowany.",
    "filePath": "\\PRODUCENT_A\\INDEKS_123\\ARCHIWUM\\STARY_DOKUMENT_2026_10_26_1054.pdf"
  }
  ```

---

## 🛡️ 5. Standardy Bezpieczeństwa Implementacji (Security Guidelines)

### 5.1. Ochrona BFLA (Broken Function Level Authorization) na Serwerze
- Reguła biznesowa: Katalog `ARCHIWUM` zawiera historyczne wersje dokumentów, umowy oraz dane z numerami pracowniczymi (NOPR). Zwykli pracownicy (`role: "user"`) nie mogą mieć wglądu ani możliwości pobrania tych plików.
- **Implementacja w `FileSystemService.EnsureVisibleTo`:**
  - Weryfikacja każdego segmentu ścieżki pod kątem frazy `ARCHIWUM` (oraz notacji krótkich nazw DOS 8.3, np. `ARCHIW~1`).
  - Weryfikacja plików luźnych na poziomie głównym i poziomie producenta (głębokość <= 2 segmenty).
  - W przypadku niespełnienia kryteriów: natychmiastowe rzucenie `UnauthorizedAccessException` i zwrócenie kodu **HTTP 403 Forbidden**.

### 5.2. Pipeline Kwarantanny Antywirusowej (Malicious Upload Protection)
Każdy plik wgrywany przez `POST /api/fs/upload` musi przejść sekwencję weryfikacji:
1. **Weryfikacja deklarowanego rozszerzenia:** Sprawdzenie z białą listą bezpiecznych formatów biznesowych (`.pdf`, `.docx`, `.doc`, `.xlsx`, `.xls`, `.csv`, `.jpg`, `.jpeg`, `.png`, `.webp`, `.tif`, `.tiff`, `.txt`, `.json`). Rozszerzenia wykonywalne (`.exe`, `.bat`, `.ps1`, `.vbs`, `.js`, `.dll`) są natychmiast odrzucane.
2. **Weryfikacja binarna Magic Bytes:** Weryfikacja początkowych bajtów nagłówka pliku pod kątem zgodności z deklarowanym typem.
3. **Zapis do kwarantanny:** Zapis pliku do odizolowanego folderu tymczasowego `%TEMP%\PIM_Quarantine\<GUID>.tmp`.
4. **Skan Windows Defender (lub AMSI):**
   ```powershell
   MpCmdRun.exe -Scan -ScanType 3 -File "%TEMP%\PIM_Quarantine\<GUID>.tmp" -DisableRemediation
   ```
5. **Decyzja skanera:**
   - Jeśli kod wyjścia != 0 (zagrożenie wykryte lub błąd skanu): natychmiastowe fizyczne usunięcie pliku tymczasowego, zapis ostrzeżenia w logu audytowym i zwrot błędu **HTTP 400 Bad Request**.
   - Jeśli kod wyjścia == 0: bezpieczne atomowe przeniesienie z kwarantanny do katalogu docelowego z użyciem `FileMode.CreateNew`.

### 5.3. Utwardzenie Interfejsu Użytkownika i Polityki CSP
1. **Całkowita eliminacja inline JavaScript:**
   - Wszystkie bloki `<script>` z `PIM.Frontend/wwwroot/index.html` zostają przeniesione do zewnętrznego pliku `PIM.Frontend/wwwroot/js/app.js`.
   - W pliku `index.html` pozostaje wyłącznie czyste odwołanie `<script src="js/app.js"></script>`.
2. **Eliminacja atrybutów inline onsubmit/onclick:**
   - Wszystkie formularze logowania i wyszukiwania rejestrują zdarzenia wyłącznie za pomocą `document.getElementById(...).addEventListener(...)`.
3. **Zaostrzenie Content Security Policy (CSP):**
   - Z nagłówka CSP usunięta zostaje flaga `'unsafe-inline'`. Nowa dyrektywa skryptów:
     `script-src 'self';`
4. **Sanityzacja Fail-Closed (`sanitizeOrFail`):**
   - Wszystkie podglądy HTML (DOCX z biblioteki Mammoth, tabele arkuszy z SheetJS, opisy towarów z Oracle) muszą korzystać wyłącznie z helpera:
     ```javascript
     function sanitizeOrFail(html, opts = {}) {
         if (typeof DOMPurify === 'undefined' || !DOMPurify.isSupported) {
             throw new Error('Sanitizer unavailable: DOMPurify nie jest załadowany.');
         }
         return DOMPurify.sanitize(html, opts);
     }
     ```
   - Jeśli biblioteka DOMPurify z jakiegokolwiek powodu nie jest załadowana, skrypt rzuca błąd i wyświetla komunikat "Błąd podglądu" zamiast renderować niesprawdzony kod HTML.

### 5.4. Utwardzenie Plików Konfiguracyjnych IIS `web.config`
W obu projektach (`PIM.Frontend` i `PIM.Backend`) tworzone są dedykowane pliki `web.config`:
- Wyłączenie nagłówka `Server` oraz `X-Powered-By`.
- Ograniczenie metod HTTP: dopuszczenie wyłącznie `GET`, `HEAD`, `POST` (`verbs allowUnlisted="false"`).
- Ochrona plików wrażliwych (`.pdb`, `.map`, folder `logs`).
- Dla `PIM.Backend`: reguła `ipSecurity allowUnlisted="false"` dopuszczająca wyłącznie adres IP serwera Frontend.

---

## 🎯 6. Podsumowanie Weryfikacji dla Zespołu Programistycznego

W oparciu o powyższą specyfikację:
- **Backend Developer** implementuje zadania `BE-1` do `BE-8` w `PIM.Backend`.
- **Frontend Developer** implementuje zadania `FE-1` do `FE-7` w `PIM.Frontend`.
- **Security & QA Lead (Claude Code - READ-ONLY)** przeprowadza końcowy audyt weryfikacyjny OWASP bez wprowadzania modyfikacji kodu.
