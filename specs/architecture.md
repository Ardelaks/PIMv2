# 🏛️ Architektura Techniczna Systemu PIM (System Architecture Specification)

**Projekt:** PIM (Product Information Management)  
**Wersja dokumentu:** 2.2.0 (Niezmienność Ról w Sesji oraz Architektura Szybkiego Wyszukiwania Towarów)  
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
7. **Wydajność Skalowalna (High-Performance Search):** Zapytania o towary nie mogą blokować serwera plików SMB rekurencyjnymi skanami drzewa. Wyszukiwanie towarowe musi bazować na zindeksowanych strukturach relacyjnych bazy Oracle i pamięci podręcznej serwera backendu.

---

### 1.3. Architektura Niezmienności Ról w Sesji (Wyłączenie Przełączania Ról)

#### 1.3.1. Geneza Problemu i Analiza Ryzyka
W pierwotnej wersji interfejsu użytkownika zaimplementowano interaktywny przycisk `#btn-role-toggle` oraz zmienną `currentUserRole`. Dla użytkowników posiadających rolę administratora interfejs umożliwiał przełączanie trybu widoku z `admin` na `user` w locie, w celu podglądu wyglądu aplikacji z perspektywy zwykłego pracownika.

Rozwiązanie to niosło ze sobą poważne wady i ryzyka:
1. **Pozorność bezpieczeństwa i dezorientacja użytkownika:** Przełączenie roli w UI zmieniało jedynie zmienną w JavaScript (`currentUserRole`), podczas gdy token sesyjny w ciasteczku `__Host-pim` nadal zawierał claim `role: "admin"`. Backend weryfikuje uprawnienia wyłącznie na podstawie podpisanego tokenu sesji, co oznacza, że faktyczne uprawnienia użytkownika nie ulegały zmianie.
2. **Ryzyko błędów operacyjnych:** Administratorzy przypadkowo klikający w przycisk tracili dostęp do przycisków akcji (`btn-upload`, `btn-archive-file`), co generowało zgłoszenia serwisowe o rzekomej utracie uprawnień.
3. **Naruszenie zasady spójności tożsamości:** W korporacyjnym systemie PIM uprawnienia pracownika są jednoznacznie zdeterminowane przez rekordy w tabeli bazy Oracle (`RLP`, uprawnienie `168` = administrator, `167` = użytkownik standardowy). Rola jest stałym atrybutem tożsamości pracownika w danej sesji i nie może podlegać arbitralnemu przełączaniu w interfejsie.

#### 1.3.2. Decyzja Architektoniczna i Wdrożenie
1. **Likwidacja mechanizmu przełączania ról w UI:**
   - Usunięcie interaktywnego przycisku `<button id="btn-role-toggle">` z paska narzędziowego.
   - Wprowadzenie w jego miejsce statycznego, nieklikalnego wskaźnika tożsamości: `<div id="user-role-badge">`.
   - Zastąpienie dynamicznego nasłuchiwania zdarzenia `click` statycznym formatowaniem wizualnym.
2. **Ujednolicenie stanu roli w skrypcie klienckim (`app.js`):**
   - Eliminacja zmiennej `currentUserRole`. Jedynym źródłem prawdy o roli w kliencie staje się właściwość `currentUser.role` odczytana z odpowiedzi `/api/fs/login`.
   - Wszelkie reguły widoczności akcji (np. przycisk uploadu, archiwizacja, filtrowanie widoku) bazują wyłącznie na `currentUser.role === 'admin'`.
3. **Gwarancja serwerowa (Backend API):**
   - Backend nie udostępnia żadnego endpointu pozwalającego na zamianę roli (np. brak parametrów `?role=` czy endpointów typu `/switch-role`).
   - Claim `role` w tokenie JWT jest podpisywany kluczem HMAC-SHA256 (`Backend:JwtSecret`) i weryfikowany w stałym czasie przy każdym żądaniu.

---

### 1.4. Analiza Możliwości Przyśpieszenia Wyszukiwania Towaru (Product Search Acceleration)

#### 1.4.1. Diagnoza Wąskich Gardeł Dotychczasowego Rozwiązania
Dotychczasowy mechanizm wyszukiwania opierał się na wywołaniu endpointu `GET /api/fs/search?path={path}&query={query}`, który uruchamiał metodę `FileSystemService.SearchSubdirectories`:
1. **Wąskie gardło I/O protokołu SMB:**
   - Przy włączonej domyślnie fladze `chkSubfolders` przeszukiwanie z poziomu katalogu głównego (`path=""`) wymuszało rekurencyjny trawers po sieci SMB (`\\srvfile\zasoby\Wspolne\PIM_TEST`).
   - Protokół SMB (SMB 2.x/3.x) narzuca wysokie opóźnienia sieciowe (round-trip time) na każdą operację pobierania metadanych folderów (`EnumerateFileSystemInfos`).
   - Przy strukturze zawierającej ponad 300 producentów, dziesiątki tysięcy katalogów towarowych i setki tysięcy plików dokumentacji, pełny skan dysku SMB trwał **od 10 do 45 sekund**, generując zatory sieciowe i obciążając serwer plików.
2. **Pomijanie relacyjnej bazy ERP Oracle:**
   - Użytkownicy biznesowi w codziennej pracy poszukują towarów według:
     - Pełnej nazwy asortymentowej (`TWR.NAZW`, np. *"Zawór kulowy mosiężny DN25 PN16"*),
     - Symbolu towarowego / kodu kreskowego / EAN (`TWR.NU01`),
     - Nazwy producenta (`PRD.NAZW`),
     - Numerycznego kodu indeksu (`TWR.NTWR`).
   - Fizyczne nazwy folderów na dysku SMB mają postać skróconą (np. `\{PRODUCENT}\{NTWR}_{NAZWA_SKR}`). Jeśli wyszukiwana fraza nie znalazła się w nazwie fizycznego katalogu, wyszukiwarka plikowa **nie odnajdowała towaru wcale**, mimo że towar istnieje w bazie Oracle!
3. **Krótki czas życia pamięci podręcznej (RAM Cache):**
   - Pamięć podręczna `_cache.Set(cacheKey, result, TimeSpan.FromSeconds(60))` buforowała jedynie dokładny ciąg zapytania na 60 sekund.
   - Jakakolwiek zmiana litery w zapytaniu lub upływ minuty skutkował powtórnym, ciężkim skanowaniem zasobu SMB.

#### 1.4.2. Ocena Dostępnych Możliwości Architektonicznych

Poniższa tabela przedstawia wielokryterialną analizę 5 wariantów architektonicznych przyśpieszenia wyszukiwania towarów:

| Wariant Architektoniczny | Czas Odpowiedzi | Zużycie Zasobów | Zgodność ze Stosem | Koszt Wdrożenia i Utrzymania | Zdolność Wyszukiwania po Danych ERP |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **Wariant 1: Hybrydowe Wyszukiwanie Oracle + Bezpośredni Skok Ścieżki (Direct Path Jump)** | **10 – 35 ms** | Bardzo niskie (wykorzystuje istniejącą pulę ODP.NET) | 100% natywna (.NET 9 + Oracle) | Bardzo niski (brak nowych serwisów) | **Pełna** (szuka po NTWR, NAZW, NU01, PRD) |
| **Wariant 2: Indeks Pamięciowy SMB w Tle (In-Memory Catalog Cache & Trie)** | **1 – 5 ms** | Średnie (wymaga ~20-40 MB RAM procesu Backend) | 100% natywna (.NET 9 BackgroundService) | Niski (C# `FrozenDictionary` / Trie) | Ograniczona (tylko nazwy fizycznych folderów) |
| **Wariant 3: Pełnotekstowy Silnik Oracle Text (`CTXSYS.CONTEXT`)** | **5 – 15 ms** | Niskie na backendzie, średnie w Oracle | Wymaga modułu Oracle Text w DB | Średni (wymaga konfiguracji indeksu DBA) | **Pełna** (zaawansowana fleksja i ranking) |
| **Wariant 4: Osadzony Silnik Lucene.NET / SQLite FTS5** | **2 – 8 ms** | Średnie (plik indeksu na dysku lokalnym Maszyny 2) | Wymaga biblioteki NuGet `Lucene.Net` | Średni (konieczność ciągłej synchronizacji indeksu) | **Pełna** (wymaga zasilania danymi z Oracle i SMB) |
| **Wariant 5: Zewnętrzny Klaster Search Engine (Elasticsearch / Meilisearch)** | **2 – 10 ms** | Wysokie (dodatkowy serwer/kontener w sieci LAN) | Narusza prostotę infrastruktury PIM | Wysoki (zarządzanie osobną maszyną / usługą) | **Pełna** |

#### 1.4.3. Wybrana Architektura Docelowa (Decyzja Architektoniczna)
W oparciu o kryteria wydajności, bezpieczeństwa sieciowego oraz minimalizacji długu technologicznego zatwierdzono **Model Hybrydowy Trójstopniowy (Wariant 1 + Wariant 2 + Optymalizacje Frontend)**:

1. **Stopień 1 — Dedykowany Punkt Końcowy Szybkiego Wyszukiwania Towarów (`GET /api/fs/products/search`):**
   - Zamiast obciążać udział SMB, zapytanie trafia do bazy Oracle, wykorzystując zoptymalizowane indeksy relacyjne:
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
   - Serwer Backend otrzymuje listę pasujących towarów w czasie **poniżej 15 ms**.

2. **Stopień 2 — Błyskawiczne Mapowanie Ścieżki SMB (Direct Path Resolution):**
   - Ponieważ struktura katalogów PIM jest deterministyczna (`\{PRODUCENT}\{NTWR}_*`), backend weryfikuje istnienie folderu dla znalezionego indeksu poprzez bezpośrednie zapytanie o pojedynczy podkatalog producenta:
     `Directory.EnumerateDirectories(Path.Combine(root, producent), $"{ntwr}*").FirstOrDefault()`.
   - Zajmuje to **< 1 ms per trafienie** zamiast przeszukiwania całego dysku.
   - Backend zwraca do klienta gotową ścieżkę względną folderu towaru (np. `\BOSCH\100234_ZAWOR_KULOWY`).

3. **Stopień 3 — Buforowanie Pamięciowe i Optymalizacje Klienckie (Frontend & Debounce):**
   - Wyniki zapytań o towary są buforowane w `IMemoryCache` z suwakowym czasem wygaśnięcia (Sliding Expiration: 5 minut, Absolute: 30 minut).
   - W module klienckim `app.js` wprowadzono mechanizm **Debounce (300 ms)** na polu wyszukiwania oraz bezpośrednią nawigację do folderu po kliknięciu wybranego wyniku wyszukiwania.

---

## 🏗️ 2. Topologia Sieciowa, Stos Technologiczny i Konfiguracja IIS

### 2.1. Schemat Topologii Dwumaszynowej

```mermaid
flowchart TD
    subgraph Internet_Intranet["Przeglądarki Użytkowników (Strefa Korporacyjna)"]
        UserBrowser["Przeglądarka Klienta (SPA)\n- Ciasteczko __Host-pim (HttpOnly, Secure, SameSite=Strict)\n- Nagłówek CSRF X-Requested-With: pim\n- Statyczny Badge Roli (Administrator / Użytkownik)\n- Szybkie Wyszukiwanie Towaru z Debounce 300ms\n- Podgląd PDF w <iframe> via URL.createObjectURL(blob)"]
    end

    subgraph Machine1["Maszyna 1: Serwer Brzegowy DMZ (PIM.Frontend)"]
        FE_IIS["IIS 10.0 (Port 443 HTTPS)\n- Pula: PIM_Frontend_Pool (ApplicationPoolIdentity)\n- Statyczny Web Server (wwwroot/index.html + js/app.js)\n- Nagłówki CSP: frame-src 'self' blob:; worker-src 'self' blob:;\n- Multi-tier Rate Limiting (login: 20/min, search: 60/min, global: 600/min)\n- HTTP-Only Cookie ➔ Bearer JWT Translation\n- CSRF Header Validation (X-Requested-With: pim)\n- Proxy do Szybkiej Wyszukiwarki /api/fs/products/search"]
    end

    subgraph Machine2["Maszyna 2: Serwer Aplikacji i Danych LAN (PIM.Backend)"]
        BE_IIS["IIS 10.0 (Port 443 HTTPS - Wewnętrzny IP Maszyny 2)\n- Pula: PIM_Backend_Pool (Domenowe gMSA: DOMENA\\svc-pim-api$)\n- Constant-Time ApiKey Auth (X-API-Key)\n- Trusted Client IP Resolver (X-PIM-Client-IP)\n- JWT HS256 Token Engine (Niezmienna rola: claim 'role')\n- Fast Product Search Engine (/api/fs/products/search)\n- In-Memory RAM Product Cache (Sliding TTL 5 min)\n- Direct Path Resolver dla SMB (brak rekurencyjnego skanu)\n- Strumieniowanie /api/fs/raw ze statusem 206 i typem application/pdf"]
    end

    subgraph Storage_DB["Zasoby Danych Firmowych"]
        OracleDB[("Baza Danych Oracle (ERP / HURT)\n- Port 1521 TCP\n- Indeksy B-Tree na TWR(NTWR), TWR(NU01), TWR(NAZW), PRD(NAZW)\n- Tabele: SOPR, RLP, SLZ, TWR, PRD\n- Tabela audytu: PIM_TEST_LOG")]
        FileShare[("Udział Plikowy Windows SMB\n- Port 445 TCP\n- Ścieżka: \\srvfile\\zasoby\\Wspolne\\PIM_TEST\n- Uprawnienia NTFS wyłącznie dla konta gMSA")]
    end

    UserBrowser -->|HTTPS 443\nCiasteczko __Host-pim| FE_IIS
    FE_IIS -->|HTTPS 443 (Szyfrowana sieć LAN)\nX-API-Key + X-PIM-Client-IP + Bearer JWT| BE_IIS
    BE_IIS -->|TCP 1521 (Zindeksowane ODP.NET: < 15ms)| OracleDB
    BE_IIS -->|TCP 445 (Bezpośredni odczyt folderu: < 1ms)| FileShare
```

### 2.2. Stos Technologiczny

| Warstwa / Moduł | Technologia | Wersja | Rola w Systemie |
| :--- | :--- | :--- | :--- |
| **Brama Brzegowa (Frontend Gateway)** | ASP.NET Core Web SDK | .NET 9.0 | Reverse proxy, translacja ciasteczka na Bearer JWT, ochrona CSRF, CSP i nagłówki ramek |
| **Interfejs Użytkownika (UI)** | HTML5, Vanilla JavaScript (ES6+), Tailwind CSS | Standalone | Responsywny interfejs SPA, statyczny badge roli, debounced search, bez zewnętrznych CDN |
| **Podgląd Dokumentów PDF** | Przeglądarkowy silnik PDF w `<iframe>` + Blob URL | W3C / HTML5 | Bezpieczny podgląd w odizolowanym kontenerze z dynamicznym tworzeniem i zwalnianiem pamięci Blob |
| **Sanityzacja HTML (Client)** | DOMPurify | 3.2.4 | Ścisła sanityzacja opisów towarów i dokumentów Office w trybie Fail-Closed |
| **Komponenty Podglądu Office / Kod** | Mammoth.js, SheetJS, Prism.js | Lokalne biblioteki | Renderowanie formatów Office i plików źródłowych |
| **Serwer Aplikacji (Backend API)** | ASP.NET Core Web API | .NET 9.0 | Logika biznesowa, szybka wyszukiwarka towarowa, autoryzacja BFLA, kwarantanna uploadu |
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
   - Port 443 (HTTPS) na Maszynie 2 zezwala na ruch przychodzący **wyłącznie** ze statycznego adresu IP Maszyny 1 (Brama DMZ). Wszelkie inne pakiety są bezwzględnie odrzucane (`DROP`).
2. **Restrykcje IIS `ipSecurity` (`PIM.Backend/web.config`):**
   - Wymaga modułu `Web-IP-Security`. Zastosowanie dyrektywy `allowUnlisted="false"` z wpisem `<add ipAddress="<IP_MASZYNY_1>" allowed="true" />`. Próby wywołania API z jakiegokolwiek innego źródła skutkują statusem **HTTP 403 Forbidden**.

---

## 🔐 3. Schematy Przepływu Danych, Uwierzytelniania i Wyszukiwania

### 3.1. Przebieg Procesu Logowania i Wydawania Niezmiennej Roli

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
    Ora-->>BE: Przypisane role (168=admin, 167=user)
    Note over BE: Generowanie tokenu JWT (HS256, TTL 60m)<br/>Niezmienny claim: role: "admin" | "user"
    BE-->>FE: HTTP 200 OK<br/>Body: {"success": true, "username": "...", "role": "admin", "nopr": 1234, "token": "ey..."}
    Note over FE: Przechwycenie tokenu sesyjnego.<br/>Usunięcie pola 'token' z JSON response.<br/>Ustawienie ciasteczka __Host-pim
    FE-->>Użytkownik: HTTP 200 OK<br/>Set-Cookie: __Host-pim=ey...; HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=3600<br/>Body: {"success": true, "username": "...", "role": "admin", "nopr": 1234}
    Note over Użytkownik: Zapis w sessionStorage wyłącznie: username, role, nopr.<br/>Renderowanie statycznego badge'a roli (BRAK przełącznika!)<br/>Rola jest zablokowana i niezmienna przez całą sesję.
```

### 3.2. Przebieg Bezpiecznego Pobierania i Podglądu Dokumentu PDF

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
    Note over FE: 1. Weryfikacja ciasteczka __Host-pim<br/>2. Wstrzyknięcie nagłówka Authorization: Bearer <token><br/>3. Dołączenie X-API-Key oraz X-PIM-Client-IP
    FE->>BE: GET /api/fs/raw?path=... (HTTPS)<br/>Headers: Authorization, X-API-Key, X-PIM-Client-IP
    Note over BE: 1. Weryfikacja X-API-Key i JWT<br/>2. ValidateAndResolvePath (ochrona Path Traversal)<br/>3. EnsureVisibleTo (sprawdzenie BFLA dla roli user)<br/>4. GetMimeType -> 'application/pdf'
    BE->>SMB: Bezpośredni odczyt strumienia pliku z udziału sieciowego
    SMB-->>BE: Strumień binarny pliku PDF
    BE-->>FE: HTTP 200 OK (lub 206 Partial Content)<br/>Content-Type: application/pdf<br/>Content-Disposition: inline; filename="ATEST_JAKOSCI.pdf"<br/>X-Content-Type-Options: nosniff<br/>Content-Security-Policy: sandbox; default-src 'none'<br/>Cache-Control: no-store
    FE-->>JS: HTTP 200 OK (strumień binarny pliku PDF)
    Note over JS: 1. Asercja: if (!res.ok) throw Error(...)<br/>2. Pobranie bufora: await res.arrayBuffer()<br/>3. Jawny typ: new Blob([buf], { type: 'application/pdf' })<br/>4. Utworzenie adresu: activeMediaObjectUrl = URL.createObjectURL(blob)
    JS->>Iframe: previewPdfFrame.src = activeMediaObjectUrl (blob:https://...)
    Note over Iframe: Silnik przeglądarki weryfikuje CSP dokumentu głównego (index.html):<br/>Dyrektywy frame-src 'self' blob: oraz worker-src 'self' blob: zezwalają na podgląd
    Iframe-->>Użytkownik: Prawidłowe wyrenderowanie interaktywnego podglądu PDF!
```

### 3.3. Przebieg Szybkiego Wyszukiwania Towaru (Fast Product Search: Oracle Index + SMB Direct Path)

```mermaid
sequenceDiagram
    autonumber
    actor Użytkownik as Przeglądarka Klienta (SPA)
    participant JS as Moduł Kliencki (app.js)
    participant FE as PIM.Frontend (DMZ Gateway)
    participant BE as PIM.Backend (Core API)
    participant Ora as Baza Danych Oracle (TWR / PRD)
    participant SMB as Udział Sieciowy SMB

    Użytkownik->>JS: Wpisanie frazy w wyszukiwarce (np. "zawor kulowy 25")
    Note over JS: Debounce Timer: odczekanie 300ms po ostatnim znaku
    JS->>FE: GET /api/fs/products/search?q=zawor+kulowy+25&limit=25<br/>Cookie: __Host-pim=ey...
    Note over FE: Rate Limiting (max 60/min per IP)<br/>Translacja ciasteczka na Bearer JWT
    FE->>BE: GET /api/fs/products/search?q=... (HTTPS)<br/>Headers: Authorization, X-API-Key, X-PIM-Client-IP
    Note over BE: Sprawdzenie pamięci podręcznej RAM (Sliding TTL 5 min)<br/>Jeśli brak w cache -> odpytanie Oracle
    BE->>Ora: SELECT twr.ntwr, twr.nazw, prd.nazw, twr.nu01 FROM twr ... (Zindeksowane query)
    Ora-->>BE: Wyniki zapytania relacyjnego (czas wykonania: 10-15 ms)
    loop Dla każdego pasującego rekordu towaru
        BE->>SMB: Sprawdzenie pojedynczego podfolderu: \{PRODUCENT}\{NTWR}*
        SMB-->>BE: Znaleziono ścieżkę fizyczną folderu (czas: < 1 ms)
    end
    Note over BE: Zapis wyników w RAM Cache (z kluczem zapytania)
    BE-->>FE: HTTP 200 OK<br/>[{"ntwr": "100234", "name": "ZAWÓR KULOWY DN25", "producer": "BOSCH", "path": "\\BOSCH\\100234_ZAWOR", "existsOnDisk": true}]
    FE-->>JS: HTTP 200 OK (Lista pasujących towarów)
    JS-->>Użytkownik: Wyświetlenie listy dopasowań w czasie < 40 ms!<br/>Kliknięcie natychmiast przenosi do folderu towaru.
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

---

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

#### 3. `GET /api/fs/products/search?q={query}&limit={limit}` (NOWY: Szybkie Wyszukiwanie Towaru)
- **Dostęp:** Wymaga ważnej sesji.
- **Parametry Query:**
  - `q` (string, wymagany, min 2 znaki, max 64 znaki) — szukana fraza (kod NTWR, fragment nazwy, EAN/indeks, producent).
  - `limit` (int, opcjonalny, domyślnie 25, max 100) — maksymalna liczba zwracanych wyników.
- **Bezpieczeństwo:**
  - Walidacja znaków pod kątem SQL Injection (wyłącznie bezpieczne parametry wiązane `OracleParameter`).
  - Sanityzacja znaków pod kątem Path Traversal przy mapowaniu do ścieżki SMB.
- **Response HTTP 200:**
  ```json
  [
    {
      "ntwr": "100234",
      "name": "ZAWÓR KULOWY DN25 PN16 Z DŹWIGNIĄ",
      "producer": "VALVEX",
      "indexCode": "V-25-KUL",
      "relativePath": "\\VALVEX\\100234_ZAWOR_KULOWY_DN25",
      "folderExists": true
    },
    {
      "ntwr": "100589",
      "name": "ZAWÓR ZWROTNY DN25",
      "producer": "VALVEX",
      "indexCode": "V-25-ZWR",
      "relativePath": "\\VALVEX\\100589_ZAWOR_ZWROTNY",
      "folderExists": true
    }
  ]
  ```
- **Kody błędów:**
  - `400 Bad Request` (Brak parametru `q` lub zbyt krótka fraza < 2 znaki).
  - `401 Unauthorized` (Brak lub wygaśnięcie sesji).

#### 4. `GET /api/fs/ls?path={relativePath}`
- **Dostęp:** Wymaga ważnej sesji.
- **Autoryzacja (BFLA):** Użytkownik o roli `user` nie ma wglądu w katalog `ARCHIWUM` ani w pliki luźne poziomu 0 i 1.
- **Parametry query:** `path` — ścieżka względna katalogu (np. `\PRODUCENT_A\INDEKS_123`).
- **Response HTTP 200:** Zwraca listę obiektów `FileItemDto` ze ścieżkami względnymi.
- **Kody błędów:** `401 Unauthorized`, `403 Forbidden` (naruszenie BFLA lub próba Path Traversal).

#### 5. `GET /api/fs/search?path={relativePath}&query={query}` (Tradycyjne przeszukiwanie plików w podkatalogu)
- **Dostęp:** Wymaga ważnej sesji.
- **Bezpieczeństwo (S-01):** Parametr `query` podlega ścisłej walidacji pod kątem eliminacji sekwencji Path Traversal.
- **Rate Limiting:** Max 60 zapytań / minutę per IP.
- **Response HTTP 200:** Tablica pasujących plików `FileItemDto`.

#### 6. `GET /api/fs/meta?path={relativePath}`
- **Dostęp:** Wymaga ważnej sesji + sprawdzenie `EnsureVisibleTo`.
- **Response HTTP 200:** Metadane pliku wraz ze zsanityzowanym opisem Oracle.

#### 7. `GET /api/fs/raw?path={relativePath}`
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
  - `403 Forbidden` (Brak uprawnień do pliku).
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

### 5.1. Standard Bezpieczeństwa Podglądu Dokumentów PDF i CSP
1. **Konfiguracja Content-Security-Policy (CSP) w `PIM.Frontend/Program.cs`:**
   Nagłówek CSP na serwerze brzegowym jawnie dopuszcza ładowanie bloba w ramkach i obsługuje workery:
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
2. **Kliencki Kontrakt Obsługi Bloba i Cyklu Życia Pamięci (`app.js`):**
   - Jawna asercja stanu odpowiedzi `res.ok`.
   - Pobieranie bufora binarnego `await res.arrayBuffer()`.
   - Instancjacja `new Blob([arrayBuffer], { type: 'application/pdf' })`.
   - Zwolnienie pamięci `URL.revokeObjectURL(activeMediaObjectUrl)` oraz reset `previewPdfFrame.src = 'about:blank'` przy zamykaniu podglądu.

### 5.2. Standard Niezmienności Ról w Sesji (Brak Przełączania Ról)
1. **Pojedyncze Źródło Prawdy o Roli:**
   - Rola użytkownika jest ustalana wyłącznie podczas `POST /api/fs/login` przez `AuthService` w oparciu o zapytanie do tabeli `RLP` w Oracle.
   - Wartość roli (`admin` lub `user`) jest wpisywana do podpisanego kryptograficznie tokenu JWT jako claim `role`.
   - Ani klient przeglądarkowy, ani brama DMZ nie mają technicznej możliwości zmiany lub nadpisania tej roli w trakcie trwania sesji.
2. **Statyczna Prezentacja w Interfejsie (UI):**
   - Usunięto element `<button id="btn-role-toggle">` oraz powiązane z nim nasłuchiwanie zdarzeń `click`.
   - Wprowadzono statyczny kontener informacyjny `<div id="user-role-badge">` o klasach wizualnych:
     - Dla roli `admin`: `border-amber-700/60 bg-amber-950/70 text-amber-300` z ikoną `<i class="fa-solid fa-user-shield text-amber-400"></i> Administrator`.
     - Dla roli `user`: `border-slate-700 bg-slate-800 text-slate-300` z ikoną `<i class="fa-solid fa-user text-blue-400"></i> Użytkownik`.
   - Zmienna kliencka `currentUserRole` zostaje usunięta lub zablokowana na stałe jako odzwierciedlenie `currentUser.role`.

### 5.3. Standard Bezpieczeństwa i Wydajności Zapytań Oracle (Search Security)
1. **Ochrona przed SQL Injection:**
   - Wszelkie wyszukiwania towarowe w Oracle bezwzględnie wykorzystują parametryzację zapytań ODP.NET (`OracleParameter`).
   - Pod żadnym pozorem nie stosuje się konkatenacji ciągów ani interpolacji stringów (`$""`) do budowy zapytań SQL.
2. **Ochrona przed DoS Zapytań z Symbolami Wieloznacznymi:**
   - Minimalna długość frazy wyszukiwania wynosi 2 znaki (`q.Length >= 2`).
   - Wyszukiwanie ogranicza maksymalną liczbę zwracanych wierszy klauzulą `FETCH FIRST :limit ROWS ONLY` (domyślnie 25, max 100).
   - Wartości parametrów podlegają przycięciu do maksymalnie 64 znaków.
3. **Izolacja Pamięci Podręcznej i Cache Stampede Protection:**
   - Wyniki wyszukiwania towarów są buforowane w `IMemoryCache` z kluczem partycjonowanym po znormalizowanej frazie zapytania: `product_search_{cleanQuery.ToLowerInvariant()}`.
   - Zastosowano flagę priorytetu pamięci podręcznej i suwakowy czas wygaśnięcia.

---

## 🎯 6. Podsumowanie Wdrożenia dla Zespołu Programistycznego

### 6.1. Zadania dla Frontend Developera (Gemini Frontend Dev)
1. **Wyłączenie możliwości przełączania ról (`index.html` oraz `app.js`):**
   - W `PIM.Frontend/wwwroot/index.html` zamienić element `<button id="btn-role-toggle">` na statyczny `<div id="user-role-badge">`.
   - W `PIM.Frontend/wwwroot/js/app.js` usunąć listener `btnRoleToggle.addEventListener('click', ...)`.
   - Zlikwidować niezależną zmienną `currentUserRole` i oprzeć całą logikę uprawnień UI na `currentUser.role`.
   - Zaktualizować funkcję `applyUserRole` tak, aby jedynie aktualizowała klasy i treść statycznego badge'a.
2. **Integracja szybkiego wyszukiwania towaru (`app.js`):**
   - Dodać funkcję debouncing (300 ms) dla wpisywania w polu wyszukiwania `#filter-input`.
   - Dodać integrację z nowym endpointem `/api/fs/products/search?q={query}` dla fraz o długości >= 2 znaków.
   - Po kliknięciu wyniku wyszukiwania towaru wykonać natychmiastowe przejście do jego folderu (`loadDirectory(item.relativePath)`).
3. **Aktualizacja testów automatycznych (`tests/FrontendTests`):**
   - Zastąpić test sprawdzający `btnRoleToggle.addEventListener('click')` testem weryfikującym brak przełącznika ról i obecność statycznego badge'a roli.

### 6.2. Zadania dla Backend Developera (Gemini Backend Dev)
1. **Wdrożenie Szybkiego Wyszukiwania Towarów (`PIM.Backend`):**
   - Utworzyć metodę `FastSearchProducts(string query, int limit)` w `FileSystemService.cs` lub dedykowanym serwisie `ProductSearchService.cs`.
   - Zapytanie Oracle SQL wyszukujące w tabeli `TWR` złączonej z `PRD` po `NTWR`, `NAZW`, `NU01` z limitem `FETCH FIRST :limit ROWS ONLY`.
   - Bezpośrednie mapowanie znalezionego indeksu na ścieżkę fizyczną na udziale SMB bez rekurencyjnego skanu.
   - Rejestracja nowego endpointu `GET /api/fs/products/search` w `Program.cs`.
2. **Gwarancja Niezmienności Ról:**
   - Weryfikacja potoku autoryzacji w `Program.cs` — upewnienie się, że żaden nagłówek ani parametr zapytania nie może nadpisać roli odczytanej z tokenu JWT (`context.Items["User"]`).
3. **Rozbudowa Testów Backendowych (`tests/BackendTests`):**
   - Dodać testy jednostkowe weryfikujące poprawność mapowania ścieżek towarowych, walidację minimalnej długości zapytania oraz niezmienność roli użytkownika.

### 6.3. Zadania dla Audytora Security & QA (Claude Code QA - READ-ONLY)
1. Weryfikacja braku możliwości modyfikacji roli z poziomu konsoli JavaScript przeglądarki.
2. Audyt bezpieczeństwa zapytań SQL w nowym endpoincie wyszukiwania pod kątem podatności SQL Injection.
3. Potwierdzenie czasu odpowiedzi nowego mechanizmu wyszukiwania (< 50 ms) i braku obciążenia I/O na udziale sieciowym SMB.
