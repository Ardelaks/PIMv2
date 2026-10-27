# 🏛️ Architektura Techniczna Systemu PIM (System Architecture Specification)

**Projekt:** PIM (Product Information Management)  
**Wersja dokumentu:** 2.4.0 (Naprawa i Utwardzenie Interfejsu Wyszukiwania, Stabilizacja Układu UI oraz Specyfikacja Limitów Rekordów)  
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
8. **Ścisła Zgodność ze Standardami HTTP (RFC 7230 / RFC 6266 / RFC 5987):** Wszelkie nagłówki HTTP generowane przez serwer (w szczególności `Content-Disposition` dla plików zawierających polskie znaki diakrytyczne lub znaki międzynarodowe w nazwach) muszą ściśle przestrzegać reguł kodowania ASCII z parametrem `filename*`, zapobiegając awariom serwera Kestrel.
9. **Odporność Interfejsu Użytkownika (Defensive UI Layout & Predictable Search UX):** Układ interfejsu użytkownika (CSS Grid, Flexbox, paski narzędziowe i dropdowny) musi być w 100% odporny na długie ciągi znaków, skrajne liczby wyników i zmienne rozdzielczości ekranu. Interfejs wyszukiwania musi precyzyjnie rozróżniać intencje wyszukiwania w strukturze dyskowej SMB od szybkiego skoku do kartoteki ERP Oracle oraz jednoznacznie informować użytkownika o nałożonych limitach rekordów.

---

### 1.3. Specyfikacja Limitów Zwracanych Rekordów (Record Limits Specification)

W systemie PIM funkcjonują **dwa niezależne silniki wyszukiwania**, zoptymalizowane pod kątem odmiennych źródeł danych i przypadków użycia. Każdy z silników posiada precyzyjnie zdefiniowane limity chroniące stabilność serwerów i przeglądarki klienta:

```mermaid
flowchart TD
    subgraph ClientUI["Interfejs Użytkownika (PIM.Frontend)"]
        Input["Pole wyszukiwania (#filter-input)"]
        Input -->|Wpisanie frazy >= 2 znaki (debounce 300ms)| Dropdown["Szybki Dropdown Oracle (#fast-search-dropdown)"]
        Input -->|Klawisz Enter lub kliknięcie Lupy| SubfolderSearch["Tabela Plików SMB (#file-list-body)"]
    end

    subgraph SearchEngineOracle["1. Silnik Wyszukiwania ERP (Oracle SQL)"]
        Dropdown -->|GET /api/fs/products/search?q=...&limit=25| EndpointOracle["PIM.Backend: /products/search"]
        EndpointOracle -->|FETCH FIRST 25 ROWS ONLY (max safeLimit: 100)| DBOracle[(Baza Oracle SQL: TWR + PRD)]
        EndpointOracle -.->|Wynik: Domyślnie max 25 rekordów| Dropdown
    end

    subgraph SearchEngineSMB["2. Silnik Przeszukiwania Zasobów Plikowych (SMB Tree)"]
        SubfolderSearch -->|GET /api/fs/search?path=...&query=...| EndpointSMB["PIM.Backend: /search"]
        EndpointSMB -->|Parallel.ForEach EnumerateFileSystemInfos| SMBShare["Udział sieciowy SMB (\\srvfile)"]
        EndpointSMB -->|filteredItems.Take(500)| LimitSMB["Obcięcie do max 500 wyników"]
        LimitSMB -.->|Wynik: Dokładnie max 500 rekordów (pliki + katalogi)| SubfolderSearch
    end
```

#### 1.3.1. Silnik Wyszukiwania Plików i Podfolderów SMB (`GET /api/fs/search`)
- **Ustawiony limit:** **500 rekordów** (plików i folderów łącznie).
- **Lokalizacja w kodzie backendu:**
  - `PIM.Backend/Services/FileSystemService.cs:430`:
    ```csharp
    public DirectoryListResult SearchSubdirectories(string? startPath, string query, AuthenticatedUser? user = null, int maxResults = 500)
    ```
  - `PIM.Backend/Services/FileSystemService.cs:534`:
    ```csharp
    var sortedItems = filteredItems.Take(maxResults)...
    ```
- **Uzasadnienie architektoniczne:**
  1. **Ochrona pamięci operacyjnej serwera Kestrel:** Udział SMB zawiera setki tysięcy plików. Przeszukiwanie bez limitu przy ogólnej frazie (np. `a`, `kat`, `pdf`) alokowałoby gigabajty pamięci w obiekcie `ConcurrentBag<FileItemDto>`.
  2. **Wydajność sieci i protokołu SMB:** Wielowątkowy skan (`Parallel.ForEach` z `MaxDegreeOfParallelism = 8`) zostaje przerwany natychmiast po zgromadzeniu limitu rekordów (`if (items.Count >= maxResults) return;`), co zapobiega wysyceniu łącza do serwera plików `\\srvfile`.
  3. **Wydajność przeglądarki (DOM Tree Stability):** Renderowanie powyżej 500 węzłów wirtualnego drzewa HTML w jednym kontenerze bez wirtualizacji powoduje zauważalne zacięcia (UI lag) w silnikach Blink i Gecko.
- **Wymóg UX i sygnalizacja limitu:**
  Jeśli liczba znalezionych elementów w wyniku wynosi dokładnie 500, interfejs użytkownika w pasku statusu **bezwzględnie musi poinformować użytkownika**, że osiągnięto maksymalny limit serwera (np. `Znaleziono 500 wyników (osiągnięto limit 500 rekordów — zawęź frazę)`).

#### 1.3.2. Silnik Szybkiego Wyszukiwania Towarów ERP Oracle (`GET /api/fs/products/search`)
- **Ustawiony limit domyślny:** **25 rekordów**.
- **Twardy limit serwerowy:** **100 rekordów** (`Math.Clamp(limit ?? 25, 1, 100)`).
- **Lokalizacja w kodzie backendu:**
  - `PIM.Backend/Program.cs:358`:
    ```csharp
    int safeLimit = Math.Clamp(limit ?? 25, 1, 100);
    var results = fs.SearchProducts(q.Trim(), safeLimit);
    ```
  - `PIM.Backend/Services/FileSystemService.cs:580, 611`:
    ```csharp
    int safeLimit = Math.Clamp(limit, 1, 100);
    // ...
    cmd.CommandText = @"... FETCH FIRST :limit ROWS ONLY";
    ```
  - Wywołanie w frontendzie (`PIM.Frontend/wwwroot/js/app.js:194`):
    ```javascript
    const res = await authenticatedFetch(`/api/fs/products/search?q=${encodeURIComponent(trimmed)}&limit=25`);
    ```
- **Uzasadnienie architektoniczne:**
  1. Zapytanie bazodanowe realizowane jest w czasie rzeczywistym (< 15 ms).
  2. Celem szybkiego dropdowna jest natychmiastowe podpowiedzenie konkretnego towaru (identyfikacja po NTWR, indeksie lub nazwie) i bezpośredni skok do jego folderu.
  3. Wyświetlanie więcej niż 25 rekordów w rozwijanym dropdownie utrudnia nawigację klawiaturą i powoduje nadmierne przewijanie elementu popover.
- **Wymóg UX i sygnalizacja limitu:**
  W nagłówku dropdowna `#fast-search-dropdown` wyświetlana jest informacja: np. `25 znalezionych (pokazano pierwsze 25)` lub `Brak pasujących towarów w bazie Oracle dla "..."`.

---

### 1.4. Analiza Przyczyn Źródłowych Błędów Interfejsu i Rozjeżdżania się UI

Użytkownik zgłosił:
> *"interface wyszukiwania działa błędnie UI mocno się rozjerza przy bróbie wyszukiwania oraz jaki jest ustawiony limit zwracanych rekordów?"*

Przeprowadzony audyt kodu frontendowego i stylów CSS ujawnił **5 powiązanych ze sobą wad konstrukcyjnych**:

#### Błąd 1: Rozjeżdżanie się siatki tabeli plików (CSS Grid Column Distortion)
* **Mechanizm błędu:**
  Wiersze tabeli plików generowane w `renderFileList()` w pliku `app.js` używają siatki Tailwind `grid grid-cols-12 gap-1`.
  - Kolumna 1 (Nazwa + Kody): `<div class="col-span-6 flex items-center truncate pr-2">`
  - Kolumny 2, 3, 4: `<div class="col-span-2 text-right ...">`
* **Dlaczego dochodzi do rozjechania:**
  1. Zgodnie ze specyfikacją W3C CSS Grid oraz Flexbox, komórka siatki domyślnie posiada właściwość `min-width: auto`.
  2. Klasa `truncate` zaaplikowana na elemencie o `display: flex` **nie działa poprawnie** na jego elementach potomnych, jeśli żaden z nich nie ma nadanej właściwości `min-width: 0` (`min-w-0`).
  3. Podczas wyszukiwania w podfolderach (`chkSubfolders = true`), każdy zwrócony plik pochodzi z głębszej ścieżki (np. `\271_ADIS WARCHOŁ\2433_KOSZ...\plik.pdf`).
  4. Wówczas w wierszu generowany jest badge producenta:
     ```javascript
     producerBadgeHtml = `<span class="ml-auto text-[10px] bg-blue-950/80 ... shrink-0 flex items-center gap-1 shadow-sm">...</span>`;
     ```
  5. Dodatkowo dla administratora generowany jest badge `badgeHtml` ("Plik producenta" / "Archiwum").
  6. W rezultacie suma szerokości: Ikona + Kod ID (`shrink-0`) + Pełna nazwa pliku + Badge Producenta (`shrink-0`) + Badge Stanu przekracza 50% szerokości tabeli. Komórka `col-span-6` rozpycha siatkę CSS do 70-85% szerokości wiersza!
  7. Kolumny Typu (`col-span-2`), Rozmiaru (`col-span-2`) i Daty modyfikacji (`col-span-2`) zostają zepchnięte w prawo, wychodzą poza prawy margines panelu lub zawijają się pod spód.
  8. Jednocześnie nagłówek tabeli (`col-sort-name`, `col-sort-code`, `col-sort-size`, `col-sort-date`) pozostaje w sztywnych proporcjach 6 / 2 / 2 / 2. **Dane wierszy przestają pokrywać się z nagłówkiem tabeli, sprawiając wrażenie całkowicie zniszczonego interfejsu**.

#### Błąd 2: Przepełnienie górnego paska narzędziowego (Top Navigation Bar Overflow)
* **Mechanizm błędu:**
  Pasek nawigacyjny (`index.html:192`) zdefiniowano jako:
  `<div class="bg-slate-900/90 border-b border-slate-800 p-2 flex items-center gap-2 shrink-0">`
  W jednym poziomym wierszu flexbox bez zawijania (`flex-nowrap`) umieszczono:
  - Przycisk nawigacji w górę `btn-up` (~95px)
  - Badge użytkownika `user-info-badge` (~180px, `shrink-0`)
  - Badge roli `user-role-badge` (~140px, `whitespace-nowrap`)
  - Przycisk uploadu `btn-upload` (~110px, `whitespace-nowrap`)
  - Pasek ścieżki bieżącej `div.flex-1` z `address-input`
  - Kontener wyszukiwania z polem `w-72` (288px) oraz checkboxem "W podfolderach" (~135px)
* **Dlaczego dochodzi do rozjechania:**
  Kontener paska adresu ma klasę `flex-1`, ale **nie posiada `min-w-0`**. Przy długiej ścieżce relatywnej w polu adresu, element `flex-1` nie może skurczyć się poniżej minimalnego rozmiaru tekstu.
  Na monitorach o standardowej szerokości biurowej (1280px, 1366px, 1440px) suma elementów przekracza szerokość okna. Blok wyszukiwania i checkbox zostają wypchnięte poza prawy brzeg ekranu lub wymuszają poziomy pasek przewijania okna.

#### Błąd 3: Wypadanie dropdowna szybkiego wyszukiwania poza krawędź ekranu (Dropdown Viewport Bleed)
* **Mechanizm błędu:**
  Kontener `#fast-search-dropdown` posiadał klasy:
  `class="hidden absolute top-full mt-1 left-0 w-96 ... z-50"`
* **Dlaczego dochodzi do rozjechania:**
  Blok wyszukiwania znajduje się przy samej prawej krawędzi paska nawigacji. Pozycjonowanie `left-0` o stałej szerokości `w-96` (384px) sprawia, że prawa połowa dropdowna wychodzi poza prawy krawędź okna przeglądarki (`viewport right margin`), wywołując poziomy scrollbar na całej stronie i ucinając przyciski wyboru towarów.

#### Błąd 4: Przejęcie klawisza ENTER przez Dropdown Oracle (Enter Hijacking Bug)
* **Mechanizm błędu:**
  W pliku `app.js` (linie 1474-1487):
  ```javascript
  if (e.key === 'Enter') {
      e.preventDefault();
      const dropdown = document.getElementById('fast-search-dropdown');
      if (dropdown && !dropdown.classList.contains('hidden')) {
          const firstItem = dropdown.querySelector('[role="button"]');
          if (firstItem) {
              firstItem.click(); // Przejście do pierwszego towaru z bazy Oracle!
              return;
          }
      }
      loadDirectory(...);
  }
  ```
* **Dlaczego interfejs działa błędnie z punktu widzenia użytkownika:**
  1. Użytkownik wpisuje w pole wyszukiwania nazwę szukanego pliku lub dokumentu (np. `deklaracja`).
  2. Po 300 ms automatycznie otwiera się dropdown z bazy Oracle z propozycjami towarów.
  3. Użytkownik widzi zaznaczony checkbox "W podfolderach" i naciska klawisz ENTER, oczekując przeszukania dysku SMB pod kątem plików o nazwie "deklaracja".
  4. Skrypt natychmiast przechwytuje Enter i **klika w pierwszy z brzegu rekord z bazy Oracle**, przenosząc użytkownika do niespodziewanego folderu towaru! Wyszukiwanie plików w podfolderach w ogóle się nie wykonuje!

#### Błąd 5: Niespójność lokalnego filtrowania vs wyszukiwania serwerowego
* **Mechanizm błędu:**
  W `app.js` w funkcji `applyFilter()`:
  ```javascript
  const isSearchingSubfolders = chkSubfolders && chkSubfolders.checked && queryText.length > 0;
  if (isSearchingSubfolders) {
      baseList = currentDirectoryData.items; // BRAK FILTROWANIA!
  }
  ```
* **Dlaczego interfejs działa błędnie:**
  Checkbox `chkSubfolders` jest domyślnie zaznaczony (`checked`). Wpisywanie znaków w polu wyszukiwania uruchamiało `debouncedSearch -> applyFilter()`, ale `applyFilter()` nie robiło nic z listą plików, ponieważ oczekiwało zapytania sieciowego do `/api/fs/search`. Użytkownik pisał frazę i widział brak jakiejkolwiek reakcji tabeli, co sprawiało wrażenie zawieszonego interfejsu.

---

### 1.5. Architektura Naprawy Układu i Obsługi Wyszukiwania (Search UX & Layout Architecture)

W celu wyeliminowania rozjeżdżania się interfejsu i zapewnienia płynnego, przewidywalnego działania wyszukiwarki zatwierdzono następujące zasady konstrukcyjne:

#### 1.5.1. Reguły "Defensive CSS Grid & Flexbox" w Tabeli Plików
1. **Wymuszenie zerowego minimalnego wymiaru siatki:**
   Każda komórka siatki w wierszu tabeli otrzymuje klasę `min-w-0` oraz właściwość zapobiegającą rozpychaniu:
   - Kolumna 1: `<div class="col-span-6 min-w-0 flex items-center pr-2 overflow-hidden" ...>`
   - Kolumny 2, 3, 4: `<div class="col-span-2 min-w-0 text-right ... truncate">`
2. **Izolacja kontenera nazwy i tekstu w kolumnie 1:**
   Wewnątrz kolumny 1 tworzona jest ścisła hierarchia flexbox:
   ```html
   <div class="col-span-6 min-w-0 flex items-center gap-1.5 pr-2 overflow-hidden">
       <!-- Ikona (stała) -->
       <span class="shrink-0">${icon}</span>
       
       <!-- Blok nazwy i kodu z obcinaniem ellipsis -->
       <div class="min-w-0 flex-1 flex items-center gap-1 overflow-hidden">
           ${parsed.codeStr ? `<span class="shrink-0 bg-slate-800 ...">${code}</span>` : ''}
           <span class="truncate font-semibold text-slate-100">${cleanName}</span>
       </div>
       
       <!-- Badge Producenta ze sztywnym limitem szerokości -->
       ${producerName ? `<span class="shrink-0 max-w-[130px] truncate text-[10px] bg-blue-950/80 text-blue-300 border border-blue-700/60 px-1.5 py-0.5 rounded font-mono" title="Producent: ${producerName}"><i class="fa-solid fa-industry text-[9px]"></i> ${producerName}</span>` : ''}
       
       <!-- Ewentualny badge statusu roli -->
       ${badgeHtml}
   </div>
   ```
3. **Gwarancja spójności z nagłówkiem tabeli:**
   Dzięki zastosowaniu `min-w-0 flex-1` na elemencie nazwy i `max-w-[130px] truncate` na badge producenta, komórka `col-span-6` **nigdy nie przekroczy 50% szerokości wiersza**. Kolumny Typu, Rozmiaru i Daty pozostają perfekcyjnie wyrównane w pionie z nagłówkami `col-sort-name`, `col-sort-code`, `col-sort-size`, `col-sort-date`.

#### 1.5.2. Responsywna Architektura Górnego Paska Narzędziowego
1. **Zabezpieczenie paska adresu:** Kontener `address-input` otrzymuje klasę `min-w-0 flex-1`, co pozwala na płynne zmniejszanie pola ścieżki w przypadku braku miejsca.
2. **Responsywna szerokość pola wyszukiwania:** Kontener pola wyszukiwania otrzymuje klasy szerokości zależne od breakpointów ekranu: `w-52 sm:w-64 lg:w-72 shrink-0`, zapobiegając rozpychaniu sąsiednich kontrolek.
3. **Elastyczność odznak tożsamości:** Etykiety roli i tożsamości otrzymują `shrink-0` oraz precyzyjne limity maksymalnej szerokości tekstu (`max-w-[120px] truncate`).

#### 1.5.3. Pozycjonowanie i Ograniczenia Dropdowna Szybkiego Wyszukiwania
1. **Kotwiczenie do prawej krawędzi (`right-0`):** Kontener `#fast-search-dropdown` zostaje zakotwiczony z prawej strony kontrolki wyszukiwania:
   `class="hidden absolute top-full mt-1 right-0 w-80 sm:w-96 max-w-[calc(100vw-2rem)] bg-slate-900/98 backdrop-blur-md border border-slate-700 rounded-lg shadow-2xl z-50 overflow-hidden font-sans"`
2. **Eliminacja Viewport Bleed:** Dzięki `right-0` oraz `max-w-[calc(100vw-2rem)]` dropdown nigdy nie wystaje poza prawą krawędź ekranu, eliminując niepożądany poziomy scrollbar.

#### 1.5.4. Rozdzielenie Intencji Klawiatury (Enter vs ArrowDown)
1. **Naciśnięcie ENTER w polu wyszukiwania:**
   - Wyraża jednoznaczną intencję: **"Przeszukaj zasoby dyskowe / bieżący katalog i podfoldery"**.
   - Natychmiast ukrywa `#fast-search-dropdown`.
   - Wywołuje `loadDirectory(currentDirectoryData ? currentDirectoryData.currentPath : addressInput.value)`.
   - Przenosi fokus klawiatury na listę plików (`fileListContainer.focus()`).
2. **Klawisze Strzałek (`ArrowDown` / `ArrowUp`):**
   - Jeśli `#fast-search-dropdown` jest otwarty, naciśnięcie `ArrowDown` z pola tekstowego przenosi fokus do listy podpowiedzi Oracle.
   - Dopiero gdy użytkownik podświetli element z dropdowna i wciśnie Enter, następuje wybór towaru z bazy Oracle.
3. **Klawisz ESC:**
   - Natychmiast zamyka `#fast-search-dropdown`, czyści pole wyszukiwania i przywraca pełną listę plików bieżącego katalogu.

#### 1.5.5. Sygnalizacja Limitów i Stanu Wyszukiwania w UI
1. **Pasek stanu tabeli (`#list-status`):**
   - Wyszukiwanie zakończone normalnie (< 500 wyników):
     `Wyszukiwanie w podfolderach: znaleziono 42 wyniki dla "kabel"`
   - Wyszukiwanie osiągnęło limit serwera (== 500 wyników):
     `Znaleziono 500 wyników (osiągnięto maksymalny limit 500 rekordów — zawęź zapytanie)`
2. **Nagłówek Dropdowna Oracle (`#fast-search-count`):**
   - Wyświetla: np. `25 znalezionych (max 25 z Oracle ERP)`.

---

## 🏗️ 2. Topologia Sieciowa, Stos Technologiczny i Konfiguracja IIS

### 2.1. Fizyczna i Logiczna Separacja Maszyn

```mermaid
flowchart LR
    subgraph Strefa Klienta / DMZ (Maszyna 1 - IIS DMZ Gateway)
        Browser["Przeglądarka Klienta (SPA)"] -->|HTTPS :443\nCiasteczko __Host-pim\nNagłówek CSRF X-Requested-With| IISDMZ["IIS 10.0 / ASP.NET Core 9 Module\nSite: PIM_Frontend\nPool: PIM_Frontend_Pool (AppPoolIdentity)"]
        IISDMZ --> Gateway["PIM.Frontend.dll (Kestrel Port 50085)\n- Static Files (wwwroot: HTML, Tailwind, JS)\n- Multi-Tier Rate Limiting\n- Cookie to Bearer JWT Translation\n- CSRF Guard Validation\n- HTTP Reverse Proxy Client"]
    end

    subgraph Wewnętrzna Sieć LAN (Maszyna 2 - IIS Core API)
        Gateway -->|HTTPS :50086 (mTLS / Internal TLS)\nNagłówek X-API-Key\nNagłówek Authorization: Bearer JWT\nNagłówek X-PIM-Client-IP| IISLAN["IIS 10.0 / ASP.NET Core 9 Module\nSite: PIM_Backend\nPool: PIM_Backend_Pool (gMSA / Domain Account)"]
        IISLAN --> Backend["PIM.Backend.dll (Kestrel Port 50086)\n- ApiKey Constant-Time Validation\n- JWT Claims & Expiry Verification\n- Path Traversal & Canonical Boundary Guard\n- In-Memory RAM Cache (Sliding & Eviction Protected)\n- Windows Defender / AMSI Quarantine"]
        Backend -->|SMB 2.x / 3.x (Port 445)| SMBShare["\\srvfile\zasoby\Wspolne\PIM_TEST"]
        Backend -->|Oracle SQL (Port 1521)| OracleDB["Oracle DB 19c (SOPR, RLP, SLZ, TWR, PRD)"]
    end
```

### 2.2. Izolacja Sekretów i Przypisanie do Pul IIS (H-1)

| Sekret / Zmienna | Pula Aplikacji Frontend (`PIM_Frontend_Pool`) | Pula Aplikacji Backend (`PIM_Backend_Pool`) | Uzasadnienie Bezpieczeństwa |
| :--- | :---: | :---: | :--- |
| `BackendApi__ApiKey` | **TAK** | NIE | Klucz bramki do autoryzacji zapytań w warstwie LAN |
| `Backend__ApiKey` | NIE | **TAK** | Wzorzec klucza do weryfikacji w Backendzie |
| `Backend__JwtSecret` | **BRAK DOSTĘPU** | **TAK** | Klucz podpisu sesji HMAC-SHA256 (DMZ nie może fałszować tokenów) |
| `OracleDb__Password` | **BRAK DOSTĘPU** | **TAK** | Hasło bazy Oracle (brama DMZ nie ma dostępu do bazy ERP) |
| Uprawnienia NTFS/SMB do udziału | **BRAK UPRAWNIEŃ** | **TAK (gMSA)** | Brama DMZ nie posiada uprawnień sieciowych do dysku `\\srvfile` |

---

## 🔄 3. Schematy Przepływu Danych, Uwierzytelniania i Wyszukiwania

### 3.1. Przepływ Uwierzytelniania i Wydania Sesji (HttpOnly + CSRF)

```mermaid
sequenceDiagram
    autonumber
    actor Użytkownik as Przeglądarka Klienta
    participant Brama as PIM.Frontend (DMZ)
    participant API as PIM.Backend (LAN)
    participant DB as Baza Oracle SQL

    Użytkownik->>Brama: POST /api/fs/login { login, password }<br/>[X-Requested-With: pim]
    Brama->>Brama: Weryfikacja CSRF + Rate Limiter (20/min)
    Brama->>API: POST /api/fs/login [X-API-Key, X-PIM-Client-IP]
    API->>API: Weryfikacja Lockout IP (max 5 prób / 5 min)
    API->>DB: Weryfikacja hasła (SOPR) + ról (RLP: 168=admin, 167=user)
    DB-->>API: Autoryzacja poprawna (NOPR, role)
    API->>API: Generowanie JWT (HS256, exp: 60m, jti, nopr, role)
    API-->>Brama: 200 OK { success, token, username, role, nopr }
    Brama->>Brama: Usunięcie pola 'token' z JSON response
    Brama-->>Użytkownik: 200 OK { success, username, role, nopr }<br/>Set-Cookie: __Host-pim=<token>; HttpOnly; Secure; SameSite=Strict; Path=/; Max-Age=3600
```

### 3.2. Przepływ Szybkiego Wyszukiwania Towarów ERP (`/api/fs/products/search`)

```mermaid
sequenceDiagram
    autonumber
    actor Użytkownik as Przeglądarka Klienta
    participant Brama as PIM.Frontend (DMZ)
    participant API as PIM.Backend (LAN)
    participant DB as Baza Oracle SQL
    participant SMB as Udział SMB (\\srvfile)

    Użytkownik->>Użytkownik: Wprowadzenie frazy "zawór 25" (debounce 300 ms)
    Użytkownik->>Brama: GET /api/fs/products/search?q=zaw%C3%B3r+25&limit=25<br/>[Cookie: __Host-pim]
    Brama->>Brama: Rate Limiter (Search Partition) + Weryfikacja ciasteczka
    Brama->>API: GET /api/fs/products/search?q=zaw%C3%B3r+25&limit=25<br/>[Authorization: Bearer <token>, X-API-Key]
    API->>API: Sprawdzenie RAM Cache (v{ver}_product_search_zawór 25_25)
    alt Trafienie w pamięć podręczną (Cache Hit)
        API-->>Brama: 200 OK [zbuforowana lista max 25 towarów]
    else Brak w pamięci podręcznej (Cache Miss)
        API->>DB: SELECT NTWR, NAZW, PRD_NAZW, INDEKS FROM TWR ... FETCH FIRST 25 ROWS ONLY
        DB-->>API: Lista wyników (rekordy z Oracle)
        loop Dla każdego towaru
            API->>SMB: Weryfikacja istnienia folderu (TopDirectoryOnly, < 1ms)
            SMB-->>API: Potwierdzenie ścieżki względnej
        end
        API->>API: Zapis w IMemoryCache (Sliding 5m, Absolute 30m)
        API-->>Brama: 200 OK [lista ProductSearchResultDto]
    end
    Brama-->>Użytkownik: 200 OK [JSON z produktami]
    Użytkownik->>Użytkownik: Prezentacja w #fast-search-dropdown (zakotwiczonym right-0)
```

### 3.3. Przepływ Wyszukiwania w Podfolderach SMB (`/api/fs/search`)

```mermaid
sequenceDiagram
    autonumber
    actor Użytkownik as Przeglądarka Klienta
    participant Brama as PIM.Frontend (DMZ)
    participant API as PIM.Backend (LAN)
    participant SMB as Udział SMB (\\srvfile)

    Użytkownik->>Użytkownik: Klawisz ENTER w polu wyszukiwania (lub kliknięcie lupy)
    Użytkownik->>Użytkownik: Ukrycie #fast-search-dropdown
    Użytkownik->>Brama: GET /api/fs/search?path=&query=deklaracja<br/>[Cookie: __Host-pim]
    Brama->>API: GET /api/fs/search?path=&query=deklaracja<br/>[Authorization: Bearer <token>, X-API-Key]
    API->>API: Walidacja znaków Path Traversal (S-01)
    API->>SMB: Parallel.ForEach EnumerateFileSystemInfos (maxDepth: 10)
    Note over API,SMB: Zatrzymanie przeszukiwania natychmiast po zebraniu 500 rekordów
    API->>API: Filtrowanie BFLA dla roli 'user' (pominięcie ARCHIWUM)
    API->>API: Posortowanie i obcięcie do max 500 rekordów (Take(500))
    API-->>Brama: 200 OK DirectoryListResult (Items: max 500, TotalFiles, TotalDirectories)
    Brama-->>Użytkownik: 200 OK DirectoryListResult
    Użytkownik->>Użytkownik: renderFileList() z klasami min-w-0 i stabilną siatką 12-kolumnową
    Użytkownik->>Użytkownik: Sprawdzenie Items.length == 500 -> komunikat o limicie w #list-status
```

---

## 📋 4. Ścisłe Kontrakty Danych i Specyfikacja REST API

### 4.1. `GET /api/fs/products/search?q={query}&limit={limit}` (Szybkie Wyszukiwanie ERP)
- **Uwierzytelnianie:** Wymagane (`__Host-pim` / Bearer token).
- **Parametry Query:**
  - `q` (string, wymagany, min. 2 znaki, max. 128 znaków) — fraza wyszukiwania (NTWR, nazwa towaru, indeks, producent).
  - `limit` (int, opcjonalny, domyślnie `25`, dozwolony zakres `1..100`).
- **Ograniczenia Serwerowe:** `Math.Clamp(limit ?? 25, 1, 100)`.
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
    }
  ]
  ```
- **Kody błędów:**
  - `400 Bad Request` — brak parametru `q` lub długość < 2 znaki.
  - `401 Unauthorized` — brak aktywnej sesji użytkownika.

---

### 4.2. `GET /api/fs/search?path={path}&query={query}&limit={limit}` (Wyszukiwanie Plików SMB)
- **Uwierzytelnianie:** Wymagane (`__Host-pim` / Bearer token).
- **Parametry Query:**
  - `path` (string, opcjonalny) — ścieżka początkowa wyszukiwania (np. `\VALVEX` lub pusta dla całego zasobu).
  - `query` (string, wymagany, min. 1 znak, max. 128 znaków) — poszukiwana nazwa pliku lub katalogu.
  - `limit` (int, opcjonalny, domyślnie `500`, maksymalnie `1000`).
- **Ochrona Bezpieczeństwa (S-01):** Odrzucenie znaków `\`, `/`, `:`, `..`, `\0` oraz symboli spoza dozwolonego zestawu znaków nazw plików.
- **Response HTTP 200 (`DirectoryListResult`):**
  ```json
  {
    "currentPath": "\\VALVEX",
    "relativePath": "\\VALVEX",
    "parentPath": "\\VALVEX",
    "relativeParentPath": "\\VALVEX",
    "items": [
      {
        "name": "2433_DEKLARACJA_CE.pdf",
        "path": "\\VALVEX\\100234_ZAWOR\\2433_DEKLARACJA_CE.pdf",
        "relativePath": "\\VALVEX\\100234_ZAWOR\\2433_DEKLARACJA_CE.pdf",
        "isDirectory": false,
        "extension": ".pdf",
        "sizeBytes": 145020,
        "formattedSize": "141.6 KB",
        "dateModified": "2026-09-15T10:30:00",
        "dateCreated": "2026-09-10T08:15:00",
        "isHidden": false
      }
    ],
    "totalFiles": 1,
    "totalDirectories": 0,
    "totalSizeFormatted": "141.6 KB"
  }
  ```
- **Kody błędów:**
  - `400 Bad Request` — próba Path Traversal lub zapytanie złożone z samych znaków `*`.
  - `401 Unauthorized` — brak sesji.
  - `403 Forbidden` — próba wyszukiwania w folderze niedozwolonym (np. `ARCHIWUM` dla zwykłego użytkownika).

---

### 4.3. Zestawienie Wszystkich Punktów Końcowych API PIM

| Metoda | Endpoint | Wymagane Uwierzytelnienie | Ochrona CSRF | Opis / Cel Biznesowy |
| :---: | :--- | :---: | :---: | :--- |
| `POST` | `/api/fs/login` | Publiczny (Rate Limiting) | Wymagana | Uwierzytelnienie w Oracle, wydanie ciasteczka `__Host-pim` |
| `POST` | `/api/fs/logout` | Wymagane | Wymagana | Unieważnienie tokenu (Revocation Cache) i czyszczenie cookie |
| `GET` | `/api/fs/version` | Publiczny | Nie | Informacja o wersji systemu i limitach rozmiaru pliku |
| `GET` | `/api/fs/ls` | Wymagane | Nie | Odczyt zawartości katalogu z filtrowaniem BFLA |
| `GET` | `/api/fs/search` | Wymagane | Nie | Wyszukiwanie plików w podfolderach SMB (limit 500) |
| `GET` | `/api/fs/products/search`| Wymagane | Nie | Szybkie wyszukiwanie towarów Oracle ERP (limit 25-100) |
| `GET` | `/api/fs/meta` | Wymagane | Nie | Pobranie metadanych pliku i opisu technicznego z Oracle |
| `GET` | `/api/fs/text` | Wymagane | Nie | Podgląd zawartości tekstowej pliku (max 500 KB) |
| `GET` | `/api/fs/raw` | Wymagane | Nie | Bezpieczne strumieniowanie pliku (RFC 5987 / RFC 6266) |
| `POST` | `/api/fs/upload` | Wymagane (Tylko Admin) | Wymagana | Bezpieczny upload pliku z kwarantanną i skanem Defender |
| `POST` | `/api/fs/archive` | Wymagane (Tylko Admin) | Wymagana | Przeniesienie pliku do podfolderu ARCHIWUM |
| `GET` | `/api/fs/upload-types` | Wymagane (Tylko Admin) | Nie | Pobranie dozwolonych typów plików z bazy Oracle |

---

## 🛡️ 5. Standardy Bezpieczeństwa Implementacji (Security Guidelines)

### 5.1. Bezpieczeństwo Interfejsu i Odporność na Ataki XSS / Layout Breaking
1. **Sanityzacja Fail-Closed:**
   Każda treść generowana dynamicznie w drzewie DOM (`renderWordPreview`, `renderExcelPreview`, opisy Oracle) musi bezwzględnie przechodzić przez funkcję `sanitizeOrFail()` korzystającą z biblioteki DOMPurify. W przypadku niedostępności DOMPurify aplikacja rzuca wyjątek i blokuje renderowanie.
2. **Defensive CSS Grid & Flexbox Layouts:**
   Wszystkie kontenery tabelaryczne i elastyczne z obcinaniem tekstu (`truncate`) muszą posiadać jawną deklarację `min-w-0` oraz `overflow-hidden`. Żaden element nie może polegać na domyślnym `min-width: auto`, aby nie dopuścić do zniekształcenia układu przy długich ciągach znaków.
3. **Izolacja Zdarzeń i Bezpieczeństwo Klawiatury:**
   Zdarzenia klawisza ENTER nie mogą automatycznie zatwierdzać niechcianych akcji bez wyraźnego wyboru użytkownika. Skróty klawiszowe (ESC, ArrowDown, Enter) muszą posiadać precyzyjne `e.preventDefault()` i walidację stanu widoczności kontenerów.

### 5.2. Zgodność ze Standardami HTTP (RFC 5987 / RFC 6266 / RFC 7230)
1. Nagłówki odpowiedzi Kestrel nie mogą zawierać znaków spoza US-ASCII (kody > 127).
2. Formatowanie nagłówka `Content-Disposition` dla plików o polskich nazwach musi korzystać z klasy `Microsoft.Net.Http.Headers.ContentDispositionHeaderValue` oraz metody `.SetHttpFileName()`.
3. Przeglądarka klienta musi weryfikować status `res.ok` przed deserializacją odpowiedzi do Bloba, chroniąc przed błędem interpretacji obiektów JSON jako plików graficznych.

---

## 🎯 6. Podsumowanie Wdrożenia dla Zespołu Programistycznego (Sprint v2.4.0)

W bieżącym sprincie v2.4.0 zespół programistyczny realizuje następujące kluczowe zadania:

### Dla Backend Developera (`PIM.Backend`):
1. **Obsługa limitu w `/api/fs/search`:** Umożliwienie przekazania opcjonalnego parametru `limit` z bezpiecznym zakresem `Math.Clamp(limit ?? 500, 1, 1000)` w endpointcie `/search`.
2. **Utrzymanie stabilności limitów:** Gwarancja, że domyślny limit wyników dla wyszukiwania SMB wynosi **500**, a dla wyszukiwania towarów ERP wynosi **25** (z limitem maksymalnym 100).
3. **Zestaw testów automatycznych:** Aktualizacja `BackendTests` o weryfikację zachowania limitów i odporności na przepełnienie.

### Dla Frontend Developera (`PIM.Frontend`):
1. **Stabilizacja siatki wierszy tabeli plików (`renderFileList`):** Wprowadzenie `min-w-0 overflow-hidden` na `col-span-6`, zamknięcie nazwy w wewnętrznym kontenerze z `truncate` oraz ograniczenie szerokości badga producenta `max-w-[130px] truncate`.
2. **Responsywność paska nawigacji:** Dodanie `min-w-0` do kontenera `address-input` oraz responsywnych reguł szerokości dla pola wyszukiwania (`w-52 sm:w-64 lg:w-72`).
3. **Pozycjonowanie dropdowna szybkiego wyszukiwania:** Zmiana kotwiczenia na `right-0` oraz dodanie `max-w-[calc(100vw-2rem)]` zapobiegających wypadaniu poza ekran.
4. **Naprawa zachowania klawisza ENTER:** Klawisz Enter uruchamia przeszukiwanie plików SMB i chowa dropdown; nawigacja do pozycji dropdowna Oracle wymaga celowego przejścia strzałką `ArrowDown`.
5. **Sygnalizacja limitów rekordów w UI:** Wyświetlanie ostrzeżenia w `#list-status` o osiągnięciu maksymalnego limitu 500 wyników oraz informacja w `#fast-search-count` o limicie bazy danych Oracle.
6. **Zestaw testów automatycznych:** Aktualizacja `FrontendTests` o testy sprawdzające stabilność układu i logikę wyszukiwania.
