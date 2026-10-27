# 🏛️ Architektura Techniczna Systemu PIM (System Architecture Specification)

**Projekt:** PIM (Product Information Management)  
**Wersja dokumentu:** 2.5.0 (Naprawa Błędu Wiązania Zmiennych Oracle ORA-01008, Utwardzenie Fallbacku Bazy Danych oraz Żelazna Architektura Defensive CSS Popovera Wyszukiwarki)  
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
6. **Ochrona Tożsamości i Niezmienność Ról:** Klient przeglądarkowy nie ma bezpośredniego dostępu do surowego tokenu JWT (eliminacja kradzieży tożsamości przez XSS dzięki `HttpOnly` cookie). Rola użytkownika jest ściśle powiązana z kryptograficznie podpisaną tożsamością w JWT i niezmienna w ramach sesji.
7. **Wydajność Skalowalna (High-Performance Search):** Zapytania o towary nie mogą blokować serwera plików SMB rekurencyjnymi skanami drzewa. Wyszukiwanie towarowe bazuje na zindeksowanych strukturach relacyjnych bazy Oracle i pamięci podręcznej serwera backendu.
8. **Ścisła Zgodność ze Standardami HTTP (RFC 7230 / RFC 6266 / RFC 5987):** Wszelkie nagłówki HTTP generowane przez serwer (w szczególności `Content-Disposition` dla plików zawierających polskie znaki diakrytyczne) muszą ściśle przestrzegać reguł kodowania ASCII z parametrem `filename*`.
9. **Żelazna Odporność Interfejsu Użytkownika (Defensive CSS & Popover Isolation):** Układ interfejsu użytkownika (CSS Grid, Flexbox, paski narzędziowe i dropdowny) nie może polegać wyłącznie na dynamicznie kompilowanych utility classes. Elementy warstwy popover/dropdown muszą posiadać bezwzględne reguły CSS (`position: absolute !important`, `max-height !important`), uniemożliwiające rozpychanie kontenerów flexbox i zepchnięcie widoku głównego poza ekran.
10. **Precyzja Wiązania Parametrów w Sterowniku Bazy Danych (ODP.NET BindByName):** Wszelkie sparametryzowane komendy SQL wysyłane do bazy Oracle za pośrednictwem `OracleCommand` muszą bezwzględnie posiadać ustawioną właściwość `BindByName = true`, gwarantując poprawne wiązanie powtarzających się parametrów nazwanych w klauzulach `WHERE` oraz `ORDER BY`.

---

### 1.3. Analiza Przyczyn Źródłowych Zgłoszonych Błędów

Użytkownik zgłosił błąd:
> *"błąd ui przedstawiony na zrzucie ekranu blad_ui_wyszukiwanie.png bład z backend w blad_backend.txt"*

Szczegółowy audyt techniczny kodu, logów oraz zrzutu ekranu ujawnił powiązany łańcuch przyczynowo-skutkowy obejmujący zarówno backend ODP.NET, jak i warstwę arkuszy stylów CSS.

#### 1.3.1. Błąd Backendowy: ORA-01008 w `PIMExplorer.Services.FileSystemService.SearchProducts`
* **Zarejestrowany log błędu (`blad_backend.txt`):**
  ```
  fail: PIMExplorer.Services.FileSystemService[0]
        Błąd wykonania zapytania wyszukiwania towarów w bazie Oracle. Query=392, ErrorId=cb857936
        Oracle.ManagedDataAccess.Client.OracleException (0x80004005): ORA-01008: nie wszystkie zmienne zostały związane
           at Oracle.ManagedDataAccess.Client.OracleCommand.ExecuteReader()
           at PIMExplorer.Services.FileSystemService.SearchProducts(String query, Int32 limit) in C:\Gemini\PIM\PIM.Backend\Services\FileSystemService.cs:line 629
  ```
* **Mechanizm błędu w kodzie:**
  W pliku `PIM.Backend/Services/FileSystemService.cs` (linie 606-628) zdefiniowano zapytanie SQL:
  ```sql
  SELECT twr.ntwr, twr.nazw towar, prd.nazw producent
  FROM twr
  LEFT JOIN prd ON prd.nprd = twr.nprd
  WHERE (UPPER(twr.ntwr) LIKE '%' || UPPER(:q) || '%'
     OR UPPER(twr.nazw) LIKE '%' || UPPER(:q) || '%'
     OR UPPER(prd.nazw) LIKE '%' || UPPER(:q) || '%')
  ORDER BY 
    CASE 
      WHEN UPPER(twr.ntwr) = UPPER(:q) THEN 1
      WHEN UPPER(twr.nazw) LIKE UPPER(:q) || '%' THEN 2
      ELSE 3 
    END
  FETCH FIRST :limit ROWS ONLY
  ```
  W kodzie C# wykonano:
  ```csharp
  using var cmd = new OracleCommand(sql, conn);
  cmd.Parameters.Add(new OracleParameter("q", cleanQuery));
  cmd.Parameters.Add(new OracleParameter("limit", safeLimit));
  using var reader = cmd.ExecuteReader();
  ```
* **Dlaczego dochodzi do awarii ORA-01008:**
  1. W sterowniku Oracle Data Provider for .NET (`Oracle.ManagedDataAccess.Client`), właściwość `OracleCommand.BindByName` ma domyślną wartość **`false`**!
  2. Gdy `BindByName = false`, sterownik ODP.NET wiąże parametry **wyłącznie na podstawie kolejności pozycyjnej** w tekście SQL, całkowicie ignorując nazwy przekazane w parametrach (`"q"`, `"limit"`).
  3. W powyższym zapytaniu SQL parametr `:q` występuje **5 razy** (3 razy w sekcji `WHERE` oraz 2 razy w sekcji `ORDER BY CASE`), a parametr `:limit` występuje **1 raz**. W tekście SQL występuje łącznie **6 pozycji zmiennych powiązanych**.
  4. Do kolekcji `cmd.Parameters` dodano jedynie **2 obiekty**.
  5. Sterownik powiązał 1. pozycję `:q` z parametrem "q", a 2. pozycję `:q` z parametrem "limit"! Dla pozycji 3, 4, 5 oraz 6 zabrakło parametrów powiązania.
  6. Silnik bazy danych Oracle rzucił natychmiast błąd: `ORA-01008: nie wszystkie zmienne zostały związane` (`not all variables bound`).
* **Skutek uboczny (Silent Masking Fallback):**
  Wyjątek wpadł w blok `catch (Exception ex)`, który zapisał błąd w logu serwera, a następnie wywołał metodę rezerwową:
  `results = SearchProductsMock(cleanQuery, safeLimit);`.
  Metoda `SearchProductsMock` przeszukała katalogi na dysku lokalnym/SMB i zwróciła do interfejsu listę 25 elementów z dysku, maskując przed użytkownikiem awarię bazy danych Oracle.

---

#### 1.3.2. Błąd Interfejsu UI (`blad_ui_wyszukiwanie.png`)
* **Objawy widoczne na zrzucie ekranu:**
  1. Pasek narzędziowy (`<- W górę`, `SMILEWICZ NOPR: 1660`, `Rola: Administrator`, `Wgraj plik`, `\1033_THERMOHAUSER`, input `cukier`) znajduje się dokładnie w połowie wysokości okna przeglądarki (Y ≈ 500px na 1032px wysokości).
  2. Nad paskiem narzędziowym oraz pod nim znajduje się całkowita ciemna pustka (brak tabeli z plikami, brak okna podglądu, brak dolnej stopki ze skrótami).
  3. Po prawej stronie okna (od samej góry Y ≈ 20px aż do dołu Y ≈ 1020px) rozciąga się olbrzymia kolumna wyników: `⚡ Szybkie wyszukiwanie towarów (Oracle ERP) 25 znalezionych (max 25 z ERP)`.
* **Mechanizm błędu w kodzie i arkuszu stylów CSS:**
  1. **Brak kluczowych klas pozycjonujących w `tailwind.min.css`:**
     Plik `tailwind.min.css` w projekcie jest statycznym zminifikowanym plikiem wygenerowanym wcześniej, w którym **nie wygenerowano** klas dodanych podczas rozbudowy dropdowna:
     - `.absolute` (`position: absolute;`) — **BRAK w CSS**
     - `.top-full` (`top: 100%;`) — **BRAK w CSS**
     - `.right-0` (`right: 0px;`) — **BRAK w CSS**
     - `.max-h-80` (`max-height: 20rem;`) — **BRAK w CSS**
     - `.h-[72%]` / `.h-[28%]` — **BRAK w CSS**
  2. **Zachowanie przeglądarki przy braku klasy `.absolute`:**
     W pliku `index.html` zdefiniowano:
     ```html
     <div id="fast-search-dropdown" class="hidden absolute top-full mt-1 right-0 w-80 sm:w-96 ...">
     ```
     Gdy skrypt usunął klasę `hidden`, brak klasy `.absolute` w CSS spowodował, że przeglądarka zinterpretowała element zgodnie z domyślną wartością CSS: **`position: static;`**!
     Element `#fast-search-dropdown` **nie został wyjęty z normalnego strumienia dokumentu (normal flow)**.
  3. **Katastrofa układu Flexbox w pasku narzędzi:**
     Kontener dropdowna znajduje się wewnątrz elementu:
     `<div class="flex items-center gap-2 relative">`, który sam jest elementem elastycznym paska nawigacyjnego:
     `<div class="bg-slate-900/90 border-b border-slate-800 p-2 flex items-center gap-2 shrink-0">`.
     - Ponieważ klasa `max-h-80` również nie istniała w CSS, kontener `#fast-search-results` rozrósł się do pełnej wysokości wszystkich 25 wyrenderowanych elementów (~1000px).
     - Cały pasek nawigacyjny powiększył swoją fizyczną wysokość z 40px do 1000px!
     - Właściwość flexboxa `items-center` na pasku nawigacyjnym automatycznie **wycentrowała w pionie** wszystkie sąsiednie kontrolki (przyciski nawigacji, badge użytkownika, pole adresu, input wyszukiwania) dokładnie w połowie 1000px — czyli na współrzędnej **Y ≈ 500px**!
  4. **Zepchnięcie i obcięcie widoku głównego (`<main>` i `<footer>`):**
     Główny element `<body>` posiada style:
     `<body class="h-full flex flex-col font-sans overflow-hidden select-none bg-slate-950">`.
     Gdy pasek nawigacyjny zajął 100% wysokości okna (1000px), kontener `<main class="flex-1 flex overflow-hidden">` (tabela plików, podgląd) oraz `<footer>` zostały zepchnięte poniżej dolnej krawędzi ekranu i obcięte przez właściwość `overflow: hidden;` na elemencie `body`.

---

## 🏗️ 2. Topologia Sieciowa, Stos Technologiczny i Konfiguracja IIS

### 2.1. Fizyczna i Logiczna Separacja Maszyn

```mermaid
flowchart LR
    subgraph Strefa Klienta / DMZ (Maszyna 1 - IIS DMZ Gateway)
        Browser["Przeglądarka Klienta (SPA HTML/JS)"] -->|HTTPS :443\nCiasteczko __Host-pim\nNagłówek CSRF X-Requested-With| IISDMZ["IIS 10.0 / ASP.NET Core 9 Module\nSite: PIM_Frontend\nPool: PIM_Frontend_Pool (AppPoolIdentity)"]
        IISDMZ --> Gateway["PIM.Frontend.dll (Kestrel Port 50085)\n- Static Files (wwwroot: HTML, CSS, JS)\n- Multi-Tier Rate Limiting\n- Cookie to Bearer JWT Translation\n- CSRF Guard Validation\n- HTTP Reverse Proxy Client"]
    end

    subgraph Wewnętrzna Sieć LAN (Maszyna 2 - IIS Core API)
        Gateway -->|HTTPS :50086 (Internal TLS / mTLS)\nNagłówek X-API-Key\nNagłówek Authorization: Bearer JWT\nNagłówek X-PIM-Client-IP| IISLAN["IIS 10.0 / ASP.NET Core 9 Module\nSite: PIM_Backend\nPool: PIM_Backend_Pool (gMSA / Domain Account)"]
        IISLAN --> Backend["PIM.Backend.dll (Kestrel Port 50086)\n- ApiKey Constant-Time Validation\n- JWT Claims & Expiry Verification\n- Path Traversal & Canonical Boundary Guard\n- In-Memory RAM Cache\n- Oracle ODP.NET (BindByName = true)\n- Windows Defender / AMSI Quarantine"]
        Backend -->|SMB 2.x / 3.x (Port 445)| SMBShare["\\srvfile\zasoby\Wspolne\PIM_TEST"]
        Backend -->|Oracle SQL (Port 1521)| OracleDB["Oracle DB 19c (SOPR, RLP, SLZ, TWR, PRD)"]
    end
```

### 2.2. Izolacja Sekretów i Przypisanie do Pul IIS

| Sekret / Parametr Konfiguracyjny | Pula Frontend (`PIM_Frontend_Pool`) | Pula Backend (`PIM_Backend_Pool`) | Mechanizm Izolacji i Zasady Bezpieczeństwa |
| :--- | :---: | :---: | :--- |
| `BackendApi__ApiKey` | **TAK** | NIE | Klucz bramki do uwierzytelniania wzajemnego z Maszyną 2 |
| `Backend__ApiKey` | NIE | **TAK** | Wzorzec klucza do weryfikacji nagłówka `X-API-Key` w stałym czasie |
| `Backend__JwtSecret` | **BRAK DOSTĘPU** | **TAK** | Klucz kryptograficzny HMAC-SHA256 (min. 32 znaki). DMZ nie ma możliwości generowania tokenów. |
| `OracleDb__Password` | **BRAK DOSTĘPU** | **TAK** | Hasło techniczne do bazy Oracle. Pula DMZ nie posiada dostępu do bazy ERP. |
| Dostęp sieciowy do udziału SMB | **BRAK DOSTĘPU** | **TAK (gMSA)** | Pula DMZ nie ma praw NTFS ani sieciowych (port 445 zablokowany). |
| Czas życia ciasteczka sesyjnego | **1 godzina** | — | Ciasteczko `__Host-pim` z flagami `HttpOnly`, `Secure`, `SameSite=Strict`. |

---

## 🔄 3. Schematy Przepływu Danych i Uwierzytelniania

### 3.1. Przepływ Uwierzytelniania i Ochrony Sesji (HttpOnly + CSRF)

```mermaid
sequenceDiagram
    autonumber
    actor Użytkownik as Przeglądarka Klienta
    participant Brama as PIM.Frontend (DMZ)
    participant API as PIM.Backend (LAN)
    participant DB as Baza Oracle SQL

    Użytkownik->>Brama: POST /api/fs/login { login, password }<br/>[X-Requested-With: pim]
    Brama->>Brama: Weryfikacja nagłówka CSRF + Rate Limiter (20 prób / min)
    Brama->>API: POST /api/fs/login [X-API-Key, X-PIM-Client-IP]
    API->>API: Weryfikacja blokady Account Lockout (max 5 błędów per IP/user)
    API->>DB: Weryfikacja hasła w SOPR + ról w RLP (168=admin, 167=user)
    DB-->>API: Prawidłowe poświadczenia (NOPR, Role)
    API->>API: Generowanie JWT (HS256, exp: 60m, jti, nopr, role)
    API-->>Brama: 200 OK { success: true, token: "...", username, role, nopr }
    Brama->>Brama: Wycięcie pola 'token' z obiektu JSON (ochrona przed XSS)
    Brama-->>Użytkownik: 200 OK { success: true, username, role, nopr }<br/>Set-Cookie: __Host-pim=<token>; HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=3600
```

### 3.2. Przepływ Szybkiego Wyszukiwania Towarów z Poprawnym Wiązaniem Oracle

```mermaid
sequenceDiagram
    autonumber
    actor Użytkownik as Przeglądarka Klienta
    participant Brama as PIM.Frontend (DMZ)
    participant API as PIM.Backend (LAN)
    participant DB as Baza Oracle SQL
    participant SMB as Udział SMB (\\srvfile)

    Użytkownik->>Użytkownik: Wprowadzenie frazy "cukier" (debounce 300 ms)
    Użytkownik->>Brama: GET /api/fs/products/search?q=cukier&limit=25<br/>[Cookie: __Host-pim]
    Brama->>Brama: Weryfikacja ciasteczka __Host-pim + translacja do Bearer JWT
    Brama->>API: GET /api/fs/products/search?q=cukier&limit=25<br/>[Authorization: Bearer JWT, X-API-Key]
    API->>API: Sprawdzenie IMemoryCache (v{ver}_product_search_cukier_25)
    alt Pamięć podręczna (Cache Hit)
        API-->>Brama: 200 OK [lista zbuforowana]
    else Odpytanie bazy Oracle (Cache Miss)
        API->>API: OracleCommand: cmd.BindByName = true;<br/>cmd.Parameters.Add("q", OracleDbType.Varchar2, "cukier");<br/>cmd.Parameters.Add("limit", OracleDbType.Int32, 25);
        API->>DB: Wykonanie SQL z wiązaniem po nazwie (Brak błędu ORA-01008!)
        DB-->>API: Zwrócenie do 25 rekordów towarowych z tabel TWR i PRD
        loop Dla każdego towaru
            API->>SMB: Szybka weryfikacja istnienia folderu (TopDirectoryOnly)
            SMB-->>API: (ścieżka relatywna, czy_istnieje)
        end
        API->>API: Zapis w buforze RAM (Sliding 5m, Absolute 30m)
        API-->>Brama: 200 OK [ProductSearchResultDto[]]
    end
    Brama-->>Użytkownik: 200 OK [ProductSearchResultDto[]]
    Użytkownik->>Użytkownik: Renderowanie w #fast-search-dropdown<br/>(Defensive CSS: position: absolute !important, max-height: 20rem !important)<br/>Układ strony pozostaje w 100% stabilny!
```

---

## 📋 4. Ścisłe Kontrakty Danych i Specyfikacja REST API

### 4.1. `GET /api/fs/products/search?q={query}&limit={limit}`
* **Cel:** Błyskawiczne wyszukiwanie kartotek towarowych w bazie relacyjnej Oracle ERP powiązane z bezpośrednią ścieżką do folderu towaru.
* **Uwierzytelnienie:** Wymagane (`__Host-pim` / Bearer token).
* **Parametry żądania (Query string):**
  - `q` (string, wymagany, min. 2 znaki, max. 64 znaki) — kod NTWR, fragment nazwy towaru lub producenta.
  - `limit` (int, opcjonalny, domyślnie `25`, bezpieczny przedział `1..100`).
* **Implementacja w bazie Oracle:**
  - Wymóg: `OracleCommand.BindByName = true`.
  - Parametry: `:q` (Varchar2), `:limit` (Int32).
* **Format odpowiedzi (HTTP 200 OK):**
  ```json
  [
    {
      "ntwr": "16090",
      "name": "16090_WOREK CUKIERNICZY 46CM 13040",
      "producer": "1033_THERMOHAUSER",
      "indexCode": "IND-16090",
      "relativePath": "\\1033_THERMOHAUSER\\16090_WOREK CUKIERNICZY 46CM 13040",
      "folderExists": true
    }
  ]
  ```
* **Kody błędów:**
  - `400 Bad Request` — `q` < 2 znaki lub zapytanie puste:
    ```json
    { "success": false, "message": "Fraza wyszukiwania musi zawierać co najmniej 2 znaki." }
    ```
  - `401 Unauthorized` — brak sesji lub wygaśnięcie tokenu.
  - `500 Internal Server Error` — błąd bazy Oracle (zwracany z unikalnym `errorId`, bez wycieku stack trace).

---

### 4.2. `GET /api/fs/search?path={path}&query={query}&limit={limit}`
* **Cel:** Rekurencyjne wyszukiwanie plików i katalogów w drzewie zasobów sieciowych SMB.
* **Uwierzytelnienie:** Wymagane (`__Host-pim` / Bearer token).
* **Parametry żądania:**
  - `path` (string, opcjonalny) — katalog startowy (względny).
  - `query` (string, wymagany, min. 1 znak) — nazwa szukanego pliku lub rozszerzenie.
  - `limit` (int, opcjonalny, domyślnie `500`, max. `1000`).
* **Format odpowiedzi (HTTP 200 OK):**
  ```json
  {
    "currentPath": "\\1033_THERMOHAUSER",
    "relativePath": "\\1033_THERMOHAUSER",
    "parentPath": "\\1033_THERMOHAUSER",
    "relativeParentPath": "\\1033_THERMOHAUSER",
    "items": [
      {
        "name": "16090_ATEST_PZH.pdf",
        "path": "\\1033_THERMOHAUSER\\16090_WOREK\\16090_ATEST_PZH.pdf",
        "relativePath": "\\1033_THERMOHAUSER\\16090_WOREK\\16090_ATEST_PZH.pdf",
        "isDirectory": false,
        "extension": ".pdf",
        "sizeBytes": 204800,
        "formattedSize": "200.0 KB",
        "dateModified": "2026-09-15T12:00:00",
        "dateCreated": "2026-09-10T10:00:00",
        "isHidden": false
      }
    ],
    "totalFiles": 1,
    "totalDirectories": 0,
    "totalSizeFormatted": "200.0 KB"
  }
  ```

---

### 4.3. Zestawienie Wszystkich Endpointów API PIM

| Metoda | Endpoint | Rola / Uprawnienia | Ochrona CSRF | Zabezpieczenia |
| :---: | :--- | :---: | :---: | :--- |
| `POST` | `/api/fs/login` | Publiczny | **TAK** | Rate limit 20/min, IP Lockout DoS guard |
| `POST` | `/api/fs/logout` | Użytkownik / Admin | **TAK** | Wpis na czarną listę unieważnionych tokenów (TTL) |
| `GET` | `/api/fs/version` | Publiczny | NIE | Brak danych wrażliwych |
| `GET` | `/api/fs/ls` | Użytkownik / Admin | NIE | Filtrowanie folderu ARCHIWUM dla roli user |
| `GET` | `/api/fs/search` | Użytkownik / Admin | NIE | Twardy limit 500 rekordów, Path Traversal guard |
| `GET` | `/api/fs/products/search` | Użytkownik / Admin | NIE | Limit 25-100, ODP.NET BindByName = true |
| `GET` | `/api/fs/meta` | Użytkownik / Admin | NIE | Sanityzacja HTML opisów z bazy Oracle |
| `GET` | `/api/fs/text` | Użytkownik / Admin | NIE | Limit rozmiaru 500 KB, kodowanie UTF-8/Win-1250 |
| `GET` | `/api/fs/raw` | Użytkownik / Admin | NIE | Inline streaming RFC 5987 / RFC 6266 (SetHttpFileName) |
| `POST` | `/api/fs/upload` | **Tylko Administrator**| **TAK** | Kwarantanna Defender/AMSI, Magic Bytes, limit 100MB |
| `POST` | `/api/fs/archive` | **Tylko Administrator**| **TAK** | Atomowe przeniesienie do podfolderu ARCHIWUM |
| `GET` | `/api/fs/upload-types` | **Tylko Administrator**| NIE | Odczyt słownika załączników SLZ z Oracle |

---

## 🛡️ 5. Standardy Architektoniczne i Wytyczne Wdrożenia

### 5.1. Standard Bazodanowy ODP.NET (Oracle Database)
1. **Bezwzględny nakaz `cmd.BindByName = true;`:**
   Każda instancja `OracleCommand` wykonująca sparametryzowane zapytanie SQL musi jawnie ustawiać:
   ```csharp
   cmd.BindByName = true;
   ```
   Zabrania się polegania na domyślnej wartości `BindByName`, która w ODP.NET wynosi `false` i prowadzi do błędów `ORA-01008`.
2. **Jawne typowanie parametrów Oracle:**
   Parametry muszą być dodawane z jawnym typem danych `OracleDbType`:
   ```csharp
   cmd.Parameters.Add(new OracleParameter("q", OracleDbType.Varchar2, cleanQuery, ParameterDirection.Input));
   cmd.Parameters.Add(new OracleParameter("limit", OracleDbType.Int32, safeLimit, ParameterDirection.Input));
   ```
3. **Eliminacja cichego maskowania awarii bazy danych:**
   W metodzie `SearchProducts`: jeśli connection string do bazy Oracle jest skonfigurowany i nie jest atrapą (`!connStr.Contains("DB_USER")`), błąd bazy Oracle musi być zalogowany, a metoda powinna zwrócić pustą listę lub zgłosić błąd, zamiast potajemnie wykonywać fallback do `SearchProductsMock` i prezentować wyniki z dysku jako dane z Oracle ERP.

---

### 5.2. Standard Defensive CSS i Izolacji Popovera (Frontend)
1. **Niezależność od Purge/Build narzędzi CSS:**
   Kluczowe właściwości pozycjonowania popoverów i wymiarowania siatki nie mogą polegać wyłącznie na arbitralnych klasach generowanych przez kompilator Tailwind. W pliku `index.html` w sekcji `<style>` (lub w arkuszu `search-dropdown.css`) muszą znaleźć się jawne reguły:
   ```css
   /* Żelazne reguły Defensive CSS dla kontenera wyszukiwania szybkiego Oracle */
   #fast-search-dropdown {
       position: absolute !important;
       top: calc(100% + 4px) !important;
       right: 0 !important;
       width: 26rem !important;
       max-width: calc(100vw - 2rem) !important;
       z-index: 100 !important;
   }

   #fast-search-results {
       max-height: 20rem !important;
       overflow-y: auto !important;
   }

   /* Sztywne podziały paneli bocznych */
   .panel-files-section {
       height: 72% !important;
   }
   .panel-oracle-section {
       height: 28% !important;
   }
   ```
2. **Synchronizacja `tailwind.min.css`:**
   Plik `PIM.Frontend/wwwroot/css/tailwind.min.css` musi zostać zaktualizowany o brakujące klasy utility:
   - `.absolute { position: absolute; }`
   - `.top-full { top: 100%; }`
   - `.right-0 { right: 0px; }`
   - `.max-h-80 { max-height: 20rem; }`
   - `.h-\[72\%\] { height: 72%; }`
   - `.h-\[28\%\] { height: 28%; }`
3. **Odporność Paska Narzędziowego:**
   Kontener paska narzędziowego `bg-slate-900/90` nie może zmieniać swojej wysokości bazowej przy otwarciu dropdowna. Wymuszenie `position: absolute` na dropdownie gwarantuje, że nie bierze on udziału w obliczaniu geometrii wiersza flexbox, a przyciski nawigacji nie przesuwają się w pionie.

---

## 🎯 6. Plan Wdrożenia dla Zespołu Programistycznego (Sprint v2.5.0)

### Zadania dla Backend Developera (`PIM.Backend`):
1. **`BE-ORACLE-BIND-1`:** Ustawienie `cmd.BindByName = true` oraz jawne typowanie parametrów w `FileSystemService.SearchProducts`.
2. **`BE-ORACLE-MOCK-FAILSAFE-1`:** Poprawa obsługi błędów w `SearchProducts` — eliminacja cichego maskowania awarii bazy Oracle w środowisku ze skonfigurowanym połączeniem produkcyjnym.
3. **`BE-ORACLE-TEST-1`:** Rozbudowa testów w `tests/BackendTests` o weryfikację wiązania parametrów po nazwie w zapytaniach SQL Oracle oraz symulację odporności na błąd ORA-01008.

### Zadania dla Frontend Developera (`PIM.Frontend`):
1. **`FE-CSS-POPUP-1`:** Wprowadzenie reguł Defensive CSS dla `#fast-search-dropdown` oraz `#fast-search-results` w tagu `<style>` w `index.html`.
2. **`FE-TAILWIND-SYNC-1`:** Uzupełnienie pliku `PIM.Frontend/wwwroot/css/tailwind.min.css` o brakujące klasy: `.absolute`, `.top-full`, `.right-0`, `.max-h-80`, `.h-[72%]`, `.h-[28%]`.
3. **`FE-UI-SEARCH-LAYOUT-1`:** Weryfikacja kontenera `relative` i paska narzędziowego w celu zagwarantowania, że otwarcie szybkiego wyszukiwania nie wpływa na pozycję w pionie przycisków nawigacji i tabeli plików.
4. **`FE-TEST-POPUP-1`:** Rozbudowa testów w `tests/FrontendTests` o asercje sprawdzające obecność klas CSS i reguł `position: absolute !important` dla dropdowna.
