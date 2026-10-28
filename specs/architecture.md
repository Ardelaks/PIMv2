# 🏛️ Architektura Techniczna Systemu PIM (System Architecture Specification)

**Projekt:** PIM (Product Information Management)  
**Wersja dokumentu:** 2.7.0 (Przywrócenie Spójności Po Awarii Git, Dual-Search, Utwardzenie Bezpieczeństwa DMZ/LAN, Ochrona NTFS ADS oraz Hybrydowa Walidacja HTTPS/Loopback)  
**Data opracowania:** Październik 2026  
**Status:** Zatwierdzony do implementacji przez AI Dev Team  
**Autor:** Główny Architekt Oprogramowania & Tech Lead (Gemini Architect)  

---

## 📌 1. Podsumowanie Wymagań i Założeń Architektonicznych

### 1.1. Przeznaczenie Systemu
System **PIM (Product Information Management)** to korporacyjne rozwiązanie klasy Enterprise dedykowane do centralnego zarządzania dokumentacją techniczną, atestami, kartami charakterystyki, deklaracjami zgodności CE oraz plikami multimedialnymi powiązanymi z indeksami towarowymi. System integruje relacyjną bazę danych Oracle (system ERP/HURT) z centralnym zasobem plikowym Windows SMB (`\\srvfile\zasoby\Wspolne\PIM_TEST` / `\\srvfile\PRODUKTY`).

### 1.2. Kontekst Naprawy Po Awarii Git i Przywrócenia Pełnej Funkcjonalności
1. **Przywrócenie utraconych funkcjonalności z ostatnich prac:**
   - Przywrócono kompletny, zoptymalizowany interfejs Frontend Gateway (`PIM.Frontend`) zawierający układ **Dual-Search Layout** (niezależne okno szybkiego wyszukiwania Oracle ERP pod skrótem `/` oraz klasyczne przeszukiwanie zasobów dyskowych SMB).
   - Przywrócono implementację dedykowanego przycisku powrotu do korzenia `[⌂ Główny]` (`#btn-home`), odporną nawigację w górę (`navigateUp`), inteligentny fallback do katalogu producenta dla towarów bez fizycznego podfolderu na dysku (`prod.producerPath`) oraz mechanizmy Defensive CSS.
   - Do solucji `PIM.sln` włączono projekt testów backendowych `tests\BackendTests\BackendTests.csproj` obok `tests\FrontendTests\FrontendTests.csproj`, zapewniając natychmiastową, pełną kompilację całej solucji bez ostrzeżeń i błędów.
   - Potwierdzono, że zestaw testów przechodzi w 100% (BackendTests: 127/127 PASS, FrontendTests: 176/176 PASS).

### 1.3. Filary Architektury Bezpieczeństwa (Defense-in-Depth & Zero-Trust)
1. **Obrona w głąb (Defense-in-Depth):** Każda warstwa (Brama DMZ, Magistrala wewnętrzna, Logika API, Baza Oracle, System Plików) posiada autonomiczne mechanizmy weryfikacji uprawnień.
2. **Architektura dwumaszynowa (Two-Tier Separation):** Całkowite fizyczne i logiczne odseparowanie serwera brzegowego (DMZ) od wewnętrznego serwera przetwarzania danych (LAN).
3. **Zasada minimalnych uprawnień (Least Privilege):** Pula aplikacji DMZ nie posiada uprawnień sieciowych do udziału SMB ani poświadczeń bazy danych Oracle. Pula backendowa działa na koncie serwisowym z prawami wyłącznie do określonych tabel i udziału.
4. **Zasada Fail-Closed:** Każdy błąd konfiguracji (brak klucza, brak zmiennej środowiskowej, wykrycie klucza `DEV-ONLY` na produkcji) skutkuje natychmiastowym przerwaniem uruchomienia procesu (Startup Guard). Wszelkie błędy sanityzacji treści HTML w przeglądarce powodują zablokowanie wyświetlania zawartości.
5. **Zero-Trust w Komunikacji Między-Serwerowej:** Całość ruchu wewnętrznego pomiędzy bramą a API jest szyfrowana (HTTPS dla maszyn zdalnych lub loopback HTTP z walidacją dla wdrożeń jednomaszynowych), uwierzytelniana kryptograficznym kluczem `X-API-Key` w stałym czasie oraz ograniczona na poziomie reguł IIS `ipSecurity` i Windows Firewall.
6. **Ochrona Tożsamości i Niezmienność Ról:** Klient przeglądarkowy nie ma bezpośredniego dostępu do surowego tokenu JWT (eliminacja kradzieży tożsamości przez XSS dzięki ciasteczku `__Host-pim` z flagami `HttpOnly`, `Secure`, `SameSite=Strict`). W komunikacji mutującej stan wymagany jest nagłówek CSRF `X-Requested-With: pim`. Rola użytkownika jest ściśle powiązana z kryptograficznie podpisaną tożsamością w JWT i niezmienna w ramach sesji.
7. **Niezawodna Nawigacja w Drzewie Folderów (Fail-Safe Navigation):** Użytkownik **nigdy nie może zostać zablokowany** w ścieżce, która fizycznie nie istnieje lub jest pusta. Każdy stan nawigacyjny w aplikacji gwarantuje możliwość powrotu w górę (`ParentPath`) aż do korzenia zasobu (`\`).
8. **Odporność na Podstępne Ścieżki NTFS (NTFS Alternate Data Streams & Reparse Points):** Ścisła neutralizacja obejść uprawnień przez alternatywne strumienie danych NTFS (np. `::$INDEX_ALLOCATION`, `:$I30:$INDEX_ALLOCATION`), notację 8.3 (`~`) oraz punkty ponownej analizy w dowolnym segmencie ścieżki.

---

## 🌐 2. Stos Technologiczny i Konfiguracja Sieciowa / IIS

### 2.1. Model Separacji Dwumaszynowej (Two-Tier Model)

```mermaid
flowchart TD
    subgraph ClientZone["Strefa Klienta (Intranet / VPN)"]
        UserBrowser["Przeglądarka Pracownika\n(HTML5 / ES6 SPA / Tailwind CSS)"]
    end

    subgraph Machine1["Maszyna 1: Strefa DMZ / Web Gateway (PIM.Frontend)"]
        IISFront["Serwer IIS 10+\nPula: PIM_Frontend_Pool\nTożsamość: ApplicationPoolIdentity\nPort: 443 HTTPS / 50085"]
        FrontApp["PIM.Frontend (.NET 9 Web App)\n- Serwowanie zasobów statycznych (wwwroot)\n- Terminacja ciasteczka __Host-pim\n- Weryfikacja CSRF (X-Requested-With: pim)\n- Rate Limiting (Multi-Tier)\n- Reverse Proxy HTTP Client"]
        IISFront --> FrontApp
    end

    subgraph Machine2["Maszyna 2: Strefa Wewnętrzna LAN (PIM.Backend)"]
        IISBack["Serwer IIS 10+\nPula: PIM_Backend_Pool\nTożsamość: Konto domenowe (gMSA / Domain User)\nPort: 50086 (HTTPS LAN / Loopback)"]
        BackApp["PIM.Backend (.NET 9 Web API)\n- Stałoczasowa autoryzacja X-API-Key\n- Weryfikacja tożsamości i ról JWT (HS256)\n- Server-side BFLA & NTFS ADS Guard\n- Bezpieczny dostęp do SMB i Oracle SQL\n- Skaner antywirusowy AMSI / Defender"]
        IISBack --> BackApp
    end

    subgraph InternalResources["Wewnętrzne Zasoby Korporacyjne"]
        SMBShare[("Udział Plikowy Windows SMB\n\\\\srvfile\\zasoby\\Wspolne\\PIM_TEST")]
        OracleDB[("Baza Danych Oracle SQL 19c+\n192.168.100.4:1521 (TWR, PRD, RLP, SOPR)")]
    end

    UserBrowser -->|HTTPS + __Host-pim Cookie + X-Requested-With| IISFront
    FrontApp -->|HTTPS LAN / Loopback + X-API-Key + Bearer JWT| IISBack
    BackApp -->|SMB 3.1.1 (NTFS ACL)| SMBShare
    BackApp -->|ODP.NET TCP 1521 (BindByName=true)| OracleDB
```

### 2.2. Podział Ról, Pul Aplikacji i Uprawnień IIS

| Cecha / Uprawnienie | Maszyna 1: `PIM.Frontend` (DMZ Gateway) | Maszyna 2: `PIM.Backend` (Core API) |
| :--- | :--- | :--- |
| **Główny cel** | Brama brzegowa, serwowanie SPA, ochrona sesji i CSRF | Core API, dostęp do plików dyskowych i bazy Oracle |
| **Technologia** | ASP.NET Core (.NET 9) + Kestrel pod IIS In-Process | ASP.NET Core (.NET 9 Web API) pod IIS In-Process |
| **Pula IIS** | `PIM_Frontend_Pool` | `PIM_Backend_Pool` |
| **Wersja .NET CLR** | No Managed Code | No Managed Code |
| **Tożsamość puli** | `ApplicationPoolIdentity` (lokalna, bez praw sieciowych) | Dedykowane konto domenowe / gMSA (`HURT\svc_pim_app`) |
| **Dostęp do SMB (`\\srvfile`)** | ❌ **BEZWZGLĘDNIE ZABLOKOWANY** | ✅ Odczyt/Zapis na udziale sieciowym (NTFS ACL) |
| **Dostęp do Oracle (Port 1521)** | ❌ **BEZWZGLĘDNIE ZABLOKOWANY** | ✅ Otwarty port 1521 do bazy `192.168.100.4` |
| **Sekrety w puli** | `BackendApi__ApiKey` (wyłącznie klucz transportowy) | `Backend__ApiKey`, `Backend__JwtSecret`, `OracleDb__Password` |
| **Logi i diagnostyka** | `stdoutLogEnabled="false"`, brak plików `.pdb` | `stdoutLogEnabled="false"`, globalny exception handler z `errorId` |

### 2.3. Polityka Kanału Komunikacji Brama → Backend (Rozstrzygnięcie QA-ARCH-1 / Q-07)
Weryfikacja środowiskowa w `PIM.Frontend/Program.cs` musi wspierać zarówno wieloserwerowe środowisko produkcyjne, jak i jednomaszynowe instancje wdrożeniowe (np. wdrożenie na jednym serwerze IIS w sieci wewnętrznej lub lab testowy):
1. **Zasada Bezpiecznego Kanału Hybrydowego (Fail-Safe Environment Validation):**
   - Jeśli adres docelowy `BackendApi:BaseUrl` wskazuje na **adres zewnętrzny/zdalny** (nazwa hosta, IP sieci LAN inne niż pętla zwrotna):
     - W środowisku `Production` adres **BEZWZGLĘDNIE MUSI** rozpoczynać się od protokołu `https://`. Próba konfiguracji nieszyfrowanego `http://` do zdalnego serwera skutkuje natychmiastowym przerwaniem startu aplikacji (`InvalidOperationException`).
   - Jeśli adres docelowy `BackendApi:BaseUrl` wskazuje na **pętlę zwrotną (Loopback / Localhost)**:
     - Dopuszczalny jest protokół `http://` (np. `http://127.0.0.1:50086` lub `http://localhost:50086`), ponieważ ruch nie opuszcza stosu sieciowego jądra systemu operacyjnego danej maszyny.
   - Adres `BackendApi:BaseUrl` **nie może być pusty** – usunięto ciche podstawianie domyślnych portów w kodzie źródłowym.
2. **Filtracja `ipSecurity` w IIS (`PIM.Backend/web.config`):**
   - W środowisku dwumaszynowym, witryna `PIM.Backend` posiada w sekcji `<ipSecurity allowUnlisted="false">` wpis zezwalający wyłącznie na adres IP Maszyny 1 (Bramy DMZ):
     `<add ipAddress="192.168.1.10" allowed="true" />` (oraz `127.0.0.1` dla celów lokalnych testów integracyjnych).
   - Wszystkie inne adresy IP próbujące bezpośrednio wywołać Backend API otrzymują natychmiast **HTTP 403.6 IP Address Rejected**.

---

## 🔒 3. Schemat Przepływu Danych i Uwierzytelniania

### 3.1. Przepływ Uwierzytelniania i Ochrona Sesji Ciasteczkiem `__Host-pim`

```mermaid
sequenceDiagram
    autonumber
    actor Użytkownik as Przeglądarka SPA
    participant Brama as PIM.Frontend (DMZ)
    participant Backend as PIM.Backend (LAN)
    participant Oracle as Baza Oracle (SOPR / RLP)

    Użytkownik->>Brama: POST /api/fs/login { username, password }
    Note over Brama: Rate Limiter (20 prób / min / IP)
    Brama->>Backend: POST /api/fs/login (z nagłówkiem X-API-Key)
    Note over Backend: Stałoczasowa weryfikacja X-API-Key
    Backend->>Oracle: SELECT hasło z tabeli SOPR, role z RLP
    Oracle-->>Backend: Hash hasła, dane pracownika (NOPR, role)
    Note over Backend: Weryfikacja hasła (PBKDF2/SHA512)
    Backend-->>Brama: 200 OK { success: true, token: "JWT...", user: { username, role, nopr } }
    
    Note over Brama: GATEWAY TRANSLATION:<br/>1. Wycina pole 'token' z ciała odpowiedzi JSON<br/>2. Tworzy ciasteczko: __Host-pim=<JWT><br/>HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=3600
    Brama-->>Użytkownik: 200 OK + Set-Cookie: __Host-pim=... { success: true, user: { username, role, nopr } }
    Note over Użytkownik: Obiekt 'user' trafia do sessionStorage.<br/>Token JWT NIE JEST dostępny dla JS!
```

### 3.2. Przepływ Żądania Mutującego z Ochroną CSRF

```mermaid
sequenceDiagram
    autonumber
    actor Użytkownik as Przeglądarka SPA
    participant Brama as PIM.Frontend (DMZ)
    participant Backend as PIM.Backend (LAN)
    participant Defender as Skaner AMSI / Defender
    participant SMB as Udział SMB (\\srvfile)

    Użytkownik->>Brama: POST /api/fs/upload (multipart/form-data)<br/>Nagłówki: Cookie: __Host-pim=... + X-Requested-With: pim
    
    Note over Brama: CSRF GUARD:<br/>Weryfikacja czy X-Requested-With === "pim".<br/>Brak -> Natychmiast HTTP 403 Forbidden!
    Note over Brama: RATE LIMITER:<br/>Limit uploadu (60/min/IP)
    Note over Brama: SESSION RESOLVER:<br/>Odczyt JWT z ciasteczka __Host-pim -> Doklejenie Authorization: Bearer <JWT>
    
    Brama->>Backend: POST /api/fs/upload<br/>Nagłówki: X-API-Key + Authorization: Bearer <JWT>
    
    Note over Backend: AUTORYZACJA:<br/>Weryfikacja podpisu JWT (HS256) i roli 'admin'
    Note over Backend: WALIDACJA ŚCIEŻKI & PLIKU:<br/>1. Magic Bytes whitelist (PDF, DOCX, XLSX, itp.)<br/>2. Blokada Path Traversal i Alternate Data Streams (::$)<br/>3. Zapis do izolowanego folderu kwarantanny (%TEMP%)
    
    Backend->>Defender: Skan bufora w pamięci / pliku kwarantanny przez AMSI
    Defender-->>Backend: Wynik skanu: Czysty (AmsiResult.Clean)
    
    alt Poprzednia wersja istnieje w folderze docelowym
        Backend->>SMB: Kopia do \ARCHIWUM\NAZWA_YYYY_MM_DD_NOPR.ext
    end

    Backend->>SMB: Atomowe przeniesienie File.Move(overwrite: true)
    Backend->>Backend: Zapis audytu w Oracle PIM_TEST_LOG
    Backend-->>Brama: 200 OK { success: true, relativePath: "\\PROD\\TOWAR\\plik.pdf" }
    Brama-->>Użytkownik: 200 OK { success: true, relativePath: "\\PROD\\TOWAR\\plik.pdf" }
```

### 3.3. Architektura Dwóch Trybów Wyszukiwania (Dual-Search Architecture)

```mermaid
flowchart LR
    subgraph UI["Interfejs Użytkownika (Top Bar)"]
        direction TB
        InputOracle["[Okno 1] Wyszukiwarka Oracle ERP\n- Skrót klawiaturowy '/'\n- Input: #oracle-search-input\n- Ikona: fa-database"]
        InputSMB["[Okno 2] Wyszukiwarka Plików SMB\n- Input: #file-search-input\n- Ikona: fa-folder-open\n- Checkbox: [x] W podfolderach"]
    end

    subgraph Gateway["Frontend Gateway (BFF)"]
        ProxyOracle["Endpoint: /api/fs/products/search\n- Rate Limit: 120 / min\n- Ciasteczko __Host-pim"]
        ProxySMB["Endpoint: /api/fs/search\n- Rate Limit: 300 / min\n- Ciasteczko __Host-pim"]
    end

    subgraph Backend["Core Backend API"]
        direction TB
        ServiceOracle["FileSystemService.SearchProducts\n- cmd.BindByName = true (Brak ORA-01008)\n- IMemoryCache (Sliding 5m, Abs 30m)\n- Domyślny limit: 25 (max 100)\n- Wyliczenie: ProducerPath"]
        ServiceSMB["FileSystemService.SearchSubdirectories\n- Przeszukiwanie bieżącego folderu i podkatalogów\n- Pomijanie folderu ARCHIWUM dla ról 'user'\n- Blokada ADS (::$) i ReparsePoints\n- Limit: 500 (max 1000)"]
    end

    subgraph Sources["Źródła Danych"]
        DBSource[("Baza Oracle ERP\nTWR / PRD")]
        FileSource[("Udział Plikowy SMB\nDrzewo folderów towarowych")]
    end

    InputOracle -->|Debounce 300ms| ProxyOracle
    InputSMB -->|Enter / Ikona Szukaj| ProxySMB

    ProxyOracle -->|X-API-Key + JWT| ServiceOracle
    ProxySMB -->|X-API-Key + JWT| ServiceSMB

    ServiceOracle --> DBSource
    ServiceOracle -.->|Weryfikacja istnienia folderu| FileSource
    ServiceSMB --> FileSource
```

---

## 📋 4. Ścisłe Kontrakty Danych i Specyfikacja API (REST)

Wszystkie punkty końcowe API komunikują się w formacie JSON (`Content-Type: application/json; charset=utf-8`), za wyjątkiem strumieni plików inline (`/raw`) oraz uploadu wieloczęściowego (`/upload`). Błędy biznesowe i techniczne zwracają ujednolicony model błędu z identyfikatorem śledzenia `errorId` (8 znaków hex).

### 4.1. Model Ujednoliconej Odpowiedzi Błędu
W przypadku niepowodzenia (kody 400, 401, 403, 404, 429, 500, 504), API zwraca:
```json
{
  "success": false,
  "message": "Opis błędu bezpieczny dla klienta (bez ujawniania ścieżek UNC i typów wyjątków systemowych)",
  "errorId": "f4a1c2e8"
}
```

### 4.2. Wykaz Punktów Końcowych API

#### A. Endpoint `POST /api/fs/login` (Uwierzytelnianie)
- **Dostęp:** Publiczny (chroniony przez Rate Limiter na Bramie).
- **Żądanie:**
  ```json
  {
    "username": "jan.kowalski",
    "password": "TajneHaslo123!"
  }
  ```
- **Odpowiedź Bramy do Przeglądarki (HTTP 200 OK):**
  - Nagłówek `Set-Cookie: __Host-pim=<JWT_TOKEN>; Path=/; Secure; HttpOnly; SameSite=Strict; Max-Age=3600`
  - Ciało odpowiedzi:
  ```json
  {
    "success": true,
    "user": {
      "username": "jan.kowalski",
      "role": "user",
      "nopr": "12345"
    }
  }
  ```

#### B. Endpoint `POST /api/fs/logout` (Unieważnienie Sesji)
- **Dostęp:** Wymaga aktywnej sesji (`__Host-pim`).
- **Żądanie:** Puste lub `{}`.
- **Odpowiedź (HTTP 200 OK):**
  - Nagłówek `Set-Cookie: __Host-pim=; Path=/; Secure; HttpOnly; SameSite=Strict; Max-Age=0`
  ```json
  {
    "success": true,
    "message": "Sesja została pomyślnie zakończona."
  }
  ```

#### C. Endpoint `GET /api/fs/ls` (Odczyt Zawartości Katalogu)
- **Parametry zapytania:**
  - `path` (string, opcjonalny): Ścieżka relatywna, np. `\1033_THERMOHAUSER\16090`.
- **Gwarancja Kontraktu Fail-Safe Navigation (Żelazna Reguła v2.7.0):**
  - Wartości `parentPath` i `relativeParentPath` **NIGDY NIE MOGĄ BYĆ NULL**, o ile bieżący folder nie jest katalogiem głównym `\`.
  - Dla folderów fizycznie nieistniejących lub pustych, backend ZAWSZE oblicza ścieżkę do logicznego folderu nadrzędnego.
- **Odpowiedź (HTTP 200 OK):**
  ```json
  {
    "currentPath": "\\1033_THERMOHAUSER\\16090",
    "relativePath": "\\1033_THERMOHAUSER\\16090",
    "parentPath": "\\1033_THERMOHAUSER",
    "relativeParentPath": "\\1033_THERMOHAUSER",
    "items": [
      {
        "name": "specyfikacja_16090.pdf",
        "path": "\\1033_THERMOHAUSER\\16090\\specyfikacja_16090.pdf",
        "relativePath": "\\1033_THERMOHAUSER\\16090\\specyfikacja_16090.pdf",
        "isDirectory": false,
        "sizeBytes": 204850,
        "sizeFormatted": "200.0 KB",
        "modified": "2026-10-25T14:30:00Z",
        "extension": ".pdf",
        "category": "spec"
      }
    ],
    "totalFiles": 1,
    "totalDirectories": 0,
    "totalSizeFormatted": "200.0 KB"
  }
  ```

#### D. Endpoint `GET /api/fs/products/search` (Wyszukiwanie Towarów w Bazie Oracle ERP)
- **Parametry zapytania:**
  - `q` (string, wymagany, min. 2 znaki, max. 128 znaków): Fraza wyszukiwania (kod NTWR, nazwa towaru, nazwa producenta).
  - `limit` (int, opcjonalny, domyślnie 25, znormalizowany do zakresu `1..100`).
- **Wymogi Bazy Oracle:**
  - Zapytanie SQL z parametrami `:q` i `:limit`.
  - Jawne wymuszenie `cmd.BindByName = true` przed wykonaniem zapytania (ochrona przed błędem `ORA-01008`).
  - Escapowanie znaków wieloznacznych SQL `%` oraz `_` w parametrze `:q`.
- **Odpowiedź (HTTP 200 OK):**
  ```json
  [
    {
      "ntwr": "16090",
      "name": "WOREK CUKIERNICZY 46CM",
      "producer": "1033_THERMOHAUSER",
      "indexCode": "",
      "relativePath": "\\1033_THERMOHAUSER\\16090",
      "folderExists": false,
      "producerPath": "\\1033_THERMOHAUSER"
    }
  ]
  ```

#### E. Endpoint `GET /api/fs/search` (Przeszukiwanie Plików i Podfolderów SMB)
- **Parametry zapytania:**
  - `path` (string, opcjonalny): Katalog startowy przeszukiwania.
  - `query` (string, wymagany, min. 1 znak): Wzorzec wyszukiwania plików.
  - `limit` (int, opcjonalny, domyślnie 500, znormalizowany do `1..1000`).
- **Wymogi Odporności (Poprawka Q-08):**
  - Przeszukiwanie obejmuje pliki w bieżącym katalogu startowym ORAZ pliki w jego podkatalogach.
  - Pomijanie folderu `ARCHIWUM` dla użytkowników o roli `user`.
  - Blokada znaków traversal i strumieni NTFS (`::`).

#### F. Endpoint `GET /api/fs/raw` (Bezpieczne Serwowanie Pliku Inline)
- **Parametry zapytania:**
  - `path` (string, wymagany): Względna ścieżka pliku.
- **Nagłówki odpowiedzi:**
  - `Content-Type`: Właściwy typ MIME (np. `application/pdf`, `image/png`).
  - `Content-Disposition`: `inline; filename="plik.pdf"; filename*=UTF-8''plik.pdf` (formatowanie RFC 5987 / RFC 6266).
  - `Cache-Control`: `no-store, no-cache, must-revalidate`.
  - `X-Content-Type-Options`: `nosniff`.
  - `Content-Security-Policy`: `sandbox; default-src 'none'`.

#### G. Endpoint `POST /api/fs/upload` (Wgrywanie Pliku)
- **Wymagane uprawnienia:** Rola `admin` zweryfikowana na serwerze z tokenu sesji.
- **Wymagany nagłówek:** `X-Requested-With: pim` (CSRF Guard).
- **Przebieg:**
  1. Walidacja formatu Magic Bytes.
  2. Zapis tymczasowy w folderze kwarantanny.
  3. Skan antywirusowy AMSI / Windows Defender.
  4. Jeśli plik o tej samej nazwie istnieje: archiwizacja starej wersji do `ARCHIWUM\NAZWA_YYYY_MM_DD_NOPR.ext`.
  5. Atomowe przeniesienie nowego pliku `File.Move(overwrite: true)`.
  6. Rejestracja wpisu audytowego w tabeli Oracle `PIM_TEST_LOG`.

---

## 🛡️ 5. Wytyczne Bezpieczeństwa dla Deweloperów

### 5.1. Zadania dla Backend Developera (`PIM.Backend` & `tests/BackendTests`)
1. **Ochrona BFLA dla `ARCHIWUM` i blokada NTFS ADS (S-03):**
   - W `FileSystemService.cs` w metodzie `ValidateAndResolvePath` oraz `EnsureVisibleTo`:
     - Bezwzględnie odrzucać ścieżki zawierające dwukropek `:` (zapobiega to wywołaniom typu `ARCHIWUM::$INDEX_ALLOCATION` oraz `$DATA`). Znak dwukropka jest niedozwolony w prawidłowych nazwach plików i folderów Windows NTFS.
     - Kanonizować segmenty ścieżki i sprawdzać, czy którykolwiek segment po usunięciu ewentualnych białych znaków i kropek jest równy `ARCHIWUM` (dla użytkowników bez uprawnień `admin`).
2. **Eliminacja obejścia przez punkty ponownej analizy (S-02):**
   - Podczas walidacji ścieżki weryfikować nie tylko element końcowy, ale **każdy segment pośredni** ścieżki od korzenia `FileSystem:RootPath` do pliku docelowego pod kątem atrybutu `FileAttributes.ReparsePoint`. Jeśli którykolwiek folder pośredni jest dowiązaniem wyprowadzającym poza `RootPath`, natychmiast rzucić `UnauthorizedAccessException`.
3. **Kompletność wyszukiwania w katalogu startowym (Q-08):**
   - W metodzie `SearchSubdirectories` w `FileSystemService.cs`:
     - Przed rozpoczęciem rekurencji po podkatalogach (`Directory.GetDirectories`) należy w pierwszej kolejności sprawdzić i dodać do wyników pasujące pliki znajdujące się **bezpośrednio w katalogu startowym** (`Directory.GetFiles(startPath, ...)`).
4. **Odporność na błędy Oracle i bezpieczne escapowanie (BE-ORACLE-BIND-1 & S-28):**
   - Utrzymać `cmd.BindByName = true` dla każdego `OracleCommand`.
   - Zapewnić escapowanie znaków `%` i `_` w parametrach zapytań `LIKE`.
5. **Kwarantanna i obsługa timeoutu skanera (S-07):**
   - W przypadku wywołań zewnętrznego skanera `MpCmdRun.exe` w `FileUploadService.cs` zapewnić asynchroniczne odczytywanie strumieni stdout/stderr przed `WaitForExit` z timeoutem maksymalnie 30 sekund i natychmiastowym zabiciem procesu (`process.Kill()`) w razie przekroczenia czasu.

### 5.2. Zadania dla Frontend Developera (`PIM.Frontend` & `tests/FrontendTests`)
1. **Hybrydowa walidacja adresu BackendApi (Q-07):**
   - W `PIM.Frontend/Program.cs`:
     - Sprawdzić, czy `BackendApi:BaseUrl` nie jest puste.
     - Jeżeli środowisko to `Production`:
       - Sprawdzić, czy host to loopback (`127.0.0.1`, `localhost`, `::1`). Jeśli host jest lokalny, zezwolić na `http://`.
       - Jeśli host jest zdalny (adres sieciowy LAN/WAN), bezwzględnie wymusić protokół `https://`.
     - Wyeliminować martwy fallback w handlerze proxy – w razie braku konfiguracji rzucić czytelny wyjątek przy starcie.
2. **Prawidłowa konfiguracja nagłówków HSTS (S-13):**
   - Usunąć ręczny zapis `response.Headers.Append("Strict-Transport-Security", ...)` w middleware.
   - Skonfigurować standardowy moduł ASP.NET Core `builder.Services.AddHsts(options => { options.MaxAge = TimeSpan.FromDays(365); options.IncludeSubDomains = true; })` i używać `app.UseHsts()`.
3. **Allowlista nagłówków żądań i odpowiedzi (S-15):**
   - W proxy gateway przekazywać do backendu wyłącznie bezpieczne nagłówki: `Accept`, `Accept-Language`, `Content-Type`, `Content-Length`, `Range`, `If-None-Match`, `If-Modified-Since`, `X-Requested-With`.
   - Nie kopiować z backendu nagłówków infrastrukturalnych: `Server`, `Connection`, `Keep-Alive`, `Transfer-Encoding`, `X-Powered-By`.
4. **Odporność UI i obsługa wyścigów (S-22):**
   - W `app.js` zintegrować `AbortController` przy szybkim przełączaniu plików i wyszukiwaniu Oracle ERP, anulując poprzednie nierozstrzygnięte żądania asynchroniczne.
5. **Utrzymanie pełnej zgodności Dual-Search i nawigacji:**
   - Nie zmieniać działających selektorów `#oracle-search-input`, `#file-search-input`, `#btn-home`, `#btn-up` ani logiki `navigateUp`.

---

## 🚀 6. Zestawienie Zadań i Procedury Wdrożeniowej

1. **Kompilacja i Weryfikacja Solucji:**
   ```powershell
   dotnet build PIM.sln
   ```
2. **Uruchomienie Pełnego Zestawu Testów Behawioralnych:**
   ```powershell
   dotnet run --project tests/BackendTests/BackendTests.csproj
   dotnet run --project tests/FrontendTests/FrontendTests.csproj
   ```
3. **Niezależna Publikacja dla IIS:**
   ```powershell
   dotnet publish PIM.Backend\PIM.Backend.csproj  -c Release -o C:\Publikacja\PIM.Backend
   dotnet publish PIM.Frontend\PIM.Frontend.csproj -c Release -o C:\Publikacja\PIM.Frontend
   ```
4. **Konfiguracja IIS:**
   - Utworzenie odrębnych pul `PIM_Frontend_Pool` i `PIM_Backend_Pool`.
   - Przypisanie sekretów środowiskowych do procesu puli backendu (`Backend__JwtSecret`, `Backend__ApiKey`, `OracleDb__Password`) oraz frontendu (`BackendApi__ApiKey`).
