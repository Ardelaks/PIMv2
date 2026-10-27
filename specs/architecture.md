# 🏛️ Architektura Techniczna Systemu PIM (System Architecture Specification)

**Projekt:** PIM (Product Information Management)  
**Wersja dokumentu:** 2.6.0 (Separacja Dwóch Trybów Wyszukiwania: Oracle ERP vs Pliki SMB oraz Żelazna Naprawa Nawigacji i Blokady Przycisku 'W górę' dla Brakujących Folderów Towarowych)  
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
6. **Ochrona Tożsamości i Niezmienność Ról:** Klient przeglądarkowy nie ma bezpośredniego dostępu do surowego tokenu JWT (eliminacja kradzieży tożsamości przez XSS dzięki ciasteczku `__Host-pim` z flagami `HttpOnly`, `Secure`, `SameSite=Strict`). W komunikacji mutującej stan wymagany jest nagłówek CSRF `X-Requested-With: pim`. Rola użytkownika jest ściśle powiązana z kryptograficznie podpisaną tożsamością w JWT i niezmienna w ramach sesji.
7. **Niezawodna Nawigacja w Drzewie Folderów (Fail-Safe Navigation):** Użytkownik **nigdy nie może zostać zablokowany** w ścieżce, która fizycznie nie istnieje lub jest pusta. Każdy stan nawigacyjny w aplikacji musi gwarantować możliwość powrotu w górę (`ParentPath`) aż do korzenia zasobu (`\`).
8. **Czysta Separacja Wyszukiwania Danych (Dual-Search Architecture):** Wyszukiwanie danych produktowych w relacyjnej bazie Oracle ERP oraz przeszukiwanie zasobów plikowych na dysku SMB stanowią dwa odrębne procesy biznesowe i techniczne, wymagające odseparowanych kontrolek UI, różnych zachowań i dedykowanych punktów końcowych API.

---

## 🔍 2. Analiza Problemu Zgłoszonego przez Użytkownika

### 2.1. Treść Zgłoszenia Użytkownika
> *"błąd w wyszukiwaniu. po wejściu w towar, którego nie ma w strukturze folderu nie jesteśmy w stanie cofnąć się do pełnej struktury folderów- nie dział przycisk w górę. Możemy podzielić wyszukiwanie na dwa osobne okna wyszukiwanie pod przyciskiem / w oracle jako zapytanie do bazy danych oraz drugie okno obok z wyszukiwaniem klasycznym w plikach?"*

### 2.2. Diagnoza Przyczyny Źródłowej Błędu Nawigacji (Uwięzienie w nieistniejącym folderze)

#### A. Wektor błędu po stronie Backendu (`PIM.Backend/Services/FileSystemService.cs`):
W metodzie `GetDirectoryContents(string? requestedPath, AuthenticatedUser? user)`:
```csharp
if (!Directory.Exists(currentPath))
{
    return new DirectoryListResult(
        CurrentPath: relCurrent,
        RelativePath: relCurrent,
        ParentPath: null,            // ❌ KRYTYCZNY BŁĄD ARCHITEKTONICZNY: Zwracanie null dla ParentPath!
        RelativeParentPath: null,    // ❌ KRYTYCZNY BŁĄD ARCHITEKTONICZNY: Zwracanie null dla RelativeParentPath!
        Items: new List<FileItemDto>(),
        TotalFiles: 0,
        TotalDirectories: 0,
        TotalSizeFormatted: "0 B (Brak dostępu lub folder nie istnieje)"
    );
}
```
Gdy użytkownik wybrał z listy towarów Oracle indeks, który nie posiada jeszcze katalogu na dysku (np. `\1033_THERMOHAUSER\16090`), backend stwierdzał `!Directory.Exists` i zwracał `ParentPath: null`.

#### B. Wektor błędu po stronie Frontendu (`PIM.Frontend/wwwroot/js/app.js`):
1. W metodzie `loadDirectory`:
   ```javascript
   if (btnUp) {
       if (!currentDirectoryData.parentPath) {
           btnUp.disabled = true;
           btnUp.classList.add('opacity-50', 'cursor-not-allowed'); // ❌ Przycisk zostaje zablokowany i wyszarzony!
       } else {
           btnUp.disabled = false;
           btnUp.classList.remove('opacity-50', 'cursor-not-allowed');
       }
   }
   ```
2. W metodzie `navigateUp`:
   ```javascript
   if (currentDirectoryData && currentDirectoryData.parentPath) {
       targetSelectPath = currentDirectoryData.currentPath;
       if (filterInput) filterInput.value = '';
       loadDirectory(currentDirectoryData.parentPath);
   }
   // ❌ Gdy parentPath jest null, funkcja natychmiast kończy działanie i nic nie robi!
   ```
3. W obsłudze wyboru z dropdowna (`handleSelect` w `performFastProductSearch`):
   Skrypt bezwarunkowo wywoływał `loadDirectory(prod.relativePath)` nawet wtedy, gdy `prod.folderExists === false`. Użytkownik był przenoszony w "czarną dziurę" (pusty ekran z komunikatem błędu), a wyłączenie przycisku "W górę" uniemożliwiało powrót bez odświeżenia całej aplikacji (klawisz F5).

---

## 🏗️ 3. Docelowa Architektura Rozwiązania (Sprint v2.6.0)

Nowa architektura wprowadza dwa kluczowe filary:
1. **Żelazną Architekturę Nawigacji Fail-Safe (Gwarancja Odzyskiwalności Stanu):**
   - Backend ZAWSZE oblicza prawidłową ścieżkę nadrzędną (`ParentPath` / `RelativeParentPath`) aż do korzenia `\`, nawet dla ścieżek fizycznie nieistniejących.
   - Frontend posiada trójstopniowy mechanizm awaryjny (Fail-Safe Navigation):
     a) Przycisk `btnUp` jest aktywny zawsze, o ile bieżąca ścieżka nie jest korzeniem `\`.
     b) Gdy `parentPath` z API jest puste, frontend sam wylicza folder nadrzędny obcinając ostatni segment ścieżki.
     c) Dodano dedykowany przycisk powrotu do katalogu głównego `[⌂ Katalog główny]` (`btnHome`).
     d) Inteligentny fallback towarów Oracle: wybranie towaru bez folderu (`folderExists == false`) przenosi użytkownika do folderu producenta i wyświetla przyjazny toast informacyjny, zapobiegając wchodzeniu w pusty nieistniejący katalog.
2. **Separację Wyszukiwania na Dwa Osobne Moduły UI/API (Dual-Search Layout):**
   - **Moduł 1 (Oracle ERP):** Dedykowane pole wyszukiwania w bazie danych Oracle (pod skrótem `/` oraz dedykowanym przyciskiem z ikoną bazy `fa-database`), wyszukujące po NTWR, nazwie towaru i producencie. Wyniki prezentowane w dedykowanym popoverze z metadanymi i wskaźnikiem obecności na dysku.
   - **Moduł 2 (Pliki & Foldery SMB):** Klasyczne pole wyszukiwania plików na dysku (z ikoną `fa-folder-open` i filtrem lokalnym w pamięci), z dedykowanym przełącznikiem `[x] W podfolderach` uruchamiającym skanowanie dyskowe `/api/fs/search`.

```mermaid
flowchart TD
    User["Użytkownik w Przeglądarce"] --> TopBar["Nowy Top Bar z Separacją Wyszukiwania"]
    
    subgraph TopBar["Top Bar: Pasek Narzędziowy & Wyszukiwarki"]
        NavGroup["Nawigacja:\n[<- W górę] [⌂ Główny]\n[User Badge] [Wgraj plik]"]
        PathBar["Pasek Ścieżki:\n[ \\PRODUCENT\\TOWAR ]"]
        SearchOracle["Okno 1: Baza Oracle ERP (Skrót /)\n- Input: #oracle-search-input\n- Ikona: fa-database (Bursztyn)\n- Popover wyników ERP (#oracle-search-dropdown)"]
        SearchFiles["Okno 2: Wyszukiwarka Plików SMB\n- Input: #file-search-input\n- Ikona: fa-folder-open (Błękit)\n- Checkbox: [x] W podfolderach"]
    end

    SearchOracle -->|GET /api/fs/products/search?q=...| GatewayOracle["Frontend Gateway (BFF)"]
    SearchFiles -->|GET /api/fs/search?path=...&query=...| GatewayFiles["Frontend Gateway (BFF)"]

    GatewayOracle -->|HTTPS + X-API-Key| BackendCore["PIM.Backend (Maszyna 2 LAN)"]
    GatewayFiles -->|HTTPS + X-API-Key| BackendCore

    BackendCore -->|ODP.NET BindByName=true| OracleDB[("Baza Oracle SQL\n(TWR, PRD, ERP)")]
    BackendCore -->|Bezpieczny SMB Provider| DiskSMB[("Udział Plikowy SMB\n(\\srvfile\zasoby\Wspolne\PIM_TEST)")]
```

---

## 🌐 4. Stos Technologiczny i Konfiguracja Sieciowa / IIS

### 4.1. Separacja Dwumaszynowa (Two-Tier Model)

| Parametr | Maszyna 1 (Strefa Zewnętrzna / DMZ) | Maszyna 2 (Strefa Bezpieczna / LAN) |
| :--- | :--- | :--- |
| **Rola serwera** | Frontend Web Gateway (BFF / Reverse Proxy) | Core Backend API & Integrations |
| **Aplikacja** | `PIM.Frontend` (.NET 9 ASP.NET Core) | `PIM.Backend` (.NET 9 ASP.NET Core) |
| **Pula IIS** | `PIM_AppPool_Frontend` (No Managed Code) | `PIM_AppPool_Backend` (No Managed Code) |
| **Tożsamość Puli** | `ApplicationPoolIdentity` (Brak praw domenowych) | Konto domenowe (Dostęp do SMB i Oracle) |
| **Port nasłuchu** | `50085` (HTTP/HTTPS) | `50086` (HTTPS wewnętrzny) |
| **Zasoby SMB** | ❌ **Brak dostępu sieciowego** | ✅ Pełny dostęp do `\\srvfile\zasoby\...` |
| **Baza Oracle** | ❌ **Brak dostępu sieciowego** | ✅ Port 1521 do Oracle DB `192.168.100.4` |

### 4.2. Polityka Uwierzytelniania i Ochrony Sesji
1. **Bezpieczne Ciasteczko Sesyjne (`__Host-pim`):**
   - Po poprawnym uwierzytelnieniu w Oracle (`POST /api/fs/login`), Gateway odbiera token JWT z backendu, wycina go z ciała odpowiedzi i umieszcza w nagłówku `Set-Cookie`:
     `Set-Cookie: __Host-pim=<JWT>; Path=/; Secure; HttpOnly; SameSite=Strict; Max-Age=3600`
   - Żaden skrypt w przeglądarce nie ma dostępu do tokenu sesyjnego, co całkowicie neutralizuje ryzyko kradzieży tożsamości w przypadku Stored XSS.
2. **Ochrona przed CSRF (`X-Requested-With: pim`):**
   - Każde żądanie modyfikujące stan systemu (`POST`, `PUT`, `DELETE`, w tym upload i archiwizacja) musi posiadać nagłówek `X-Requested-With: pim`.
   - Żądania mutujące pozbawione tego nagłówka są natychmiast odrzucane przez bramkę ze statusem **HTTP 403 Forbidden**.
3. **Weryfikacja Między-Serwerowa (`X-API-Key`):**
   - Wszystkie żądania z Maszyny 1 do Maszyny 2 posiadają nagłówek `X-API-Key`.
   - Backend weryfikuje klucz w stałym czasie (`CryptographicOperations.FixedTimeEquals`), blokując próby ataku timing attack.

---

## 📋 5. Ścisłe Kontrakty Danych i API (REST Specifications)

### 5.1. Endpoint `GET /api/fs/ls` (Odczyt Zawartości Katalogu)
- **Cel:** Zwrócenie listy plików i podfolderów w zadanym katalogu oraz metadanych nawigacji.
- **Parametry zapytania:**
  - `path` (string, opcjonalny): Ścieżka względna katalogu (np. `\1033_THERMOHAUSER`).
- **Gwarancja Architektoniczna Kontraktu (Żelazna Reguła v2.6.0):**
  - Jeżeli `path` wskazuje na katalog, który fizycznie nie istnieje lub jest pusty, pole `ParentPath` oraz `RelativeParentPath` **NIE MOGĄ BYĆ NULL** (chyba że aktualny katalog to katalog główny `\`).
  - Wartość `ParentPath` musi wskazywać na logiczny katalog nadrzędny (obcięty o jeden segment ścieżki).
- **Format Odpowiedzi JSON (HTTP 200 OK):**
```json
{
  "currentPath": "\\1033_THERMOHAUSER\\16090",
  "relativePath": "\\1033_THERMOHAUSER\\16090",
  "parentPath": "\\1033_THERMOHAUSER",
  "relativeParentPath": "\\1033_THERMOHAUSER",
  "items": [],
  "totalFiles": 0,
  "totalDirectories": 0,
  "totalSizeFormatted": "0 B (Brak zawartości lub folder nie istnieje)"
}
```

### 5.2. Endpoint `GET /api/fs/products/search` (Wyszukiwanie Towarów w Bazie Oracle ERP)
- **Cel:** Błyskawiczne przeszukiwanie zindeksowanych towarów w bazie Oracle SQL z dołączeniem informacji o producencie i statusie folderu na dysku.
- **Parametry zapytania:**
  - `q` (string, wymagany, min. 2 znaki, max. 128 znaków): Fraza wyszukiwania (kod NTWR, nazwa towaru, producent).
  - `limit` (int, opcjonalny, domyślnie 25, min 1, max 100): Maksymalna liczba zwracanych rekordów.
- **Wymogi Bazy Danych:**
  - `cmd.BindByName = true` w ODP.NET (eliminacja błędu ORA-01008).
  - Wykorzystanie pamięci podręcznej RAM (`IMemoryCache`) z kluczem uwzględniającym zapytanie i limit.
- **Format Odpowiedzi JSON (HTTP 200 OK):**
```json
[
  {
    "ntwr": "16090",
    "name": "WOREK CUKIERNICZY 46CM 13040",
    "producer": "1033_THERMOHAUSER",
    "indexCode": "IND-16090",
    "relativePath": "\\1033_THERMOHAUSER\\16090",
    "folderExists": false,
    "producerPath": "\\1033_THERMOHAUSER"
  }
]
```
- **Kody Błędów:**
  - `HTTP 400 Bad Request`: Gdy parametr `q` jest pusty lub krótszy niż 2 znaki (`{ "success": false, "message": "Fraza wyszukiwania musi zawierać co najmniej 2 znaki." }`).
  - `HTTP 401 Unauthorized`: Brak aktywnej sesji JWT / ciasteczka `__Host-pim`.
  - `HTTP 500 Internal Server Error`: W przypadku awarii serwera (`{ "success": false, "message": "Błąd serwera...", "errorId": "a1b2c3d4" }`).

### 5.3. Endpoint `GET /api/fs/search` (Klasyczne Przeszukiwanie Plików i Podfolderów SMB)
- **Cel:** Rekurencyjne przeszukiwanie drzewa katalogów dyskowych SMB pod kątem nazw plików i folderów.
- **Parametry zapytania:**
  - `path` (string, opcjonalny): Ścieżka bazowa do przeszukania (np. `\1033_THERMOHAUSER` lub puste dla korzenia).
  - `query` (string, wymagany): Wzorzec nazwy pliku / folderu (np. `*.pdf`, `atest`, `cukier`).
  - `limit` (int, opcjonalny, domyślnie 500, max 1000).
- **Zabezpieczenia:**
  - Blokada znaków traversalu (`..`, `/`, `\`, null-byte).
  - Ochrona przed skanowaniem folderu `ARCHIWUM` dla użytkowników standardowych.
  - Wyłączenie reparse points / junction points (`FileAttributes.ReparsePoint`).
- **Format Odpowiedzi JSON (HTTP 200 OK):** Zgodny ze strukturą `DirectoryListResult`.

---

## 🎨 6. Specyfikacja Interfejsu Użytkownika i Kontrolek UI (Dual-Search & Fail-Safe Navigation)

### 6.1. Nowy Układ Paska Narzędziowego (Top Bar Layout)
Pasek narzędziowy w `index.html` otrzymuje precyzyjną, odporną strukturę flexbox:

```html
<div class="bg-slate-900/90 border-b border-slate-800 px-3 py-2 flex flex-wrap lg:flex-nowrap items-center justify-between gap-2 text-xs shrink-0 select-none">
    <!-- Grupa 1: Przyciski Nawigacyjne i Stan Użytkownika -->
    <div class="flex items-center gap-1.5 shrink-0">
        <button id="btn-up" class="bg-slate-800 hover:bg-slate-700 text-slate-200 px-2.5 py-1.5 rounded flex items-center gap-1.5 transition border border-slate-700 font-semibold" title="Katalog w górę (<- lub Backspace)">
            <i class="fa-solid fa-arrow-left text-blue-400"></i>
            <span>W górę</span>
        </button>
        <button id="btn-home" class="bg-slate-800 hover:bg-slate-700 text-slate-200 px-2 py-1.5 rounded flex items-center gap-1 transition border border-slate-700 font-semibold" title="Katalog główny (\)">
            <i class="fa-solid fa-house text-emerald-400"></i>
        </button>
        <div id="user-info-pill" class="flex items-center gap-1 bg-slate-950 px-2 py-1.5 rounded border border-slate-800 text-slate-300">
            <i class="fa-solid fa-circle-user text-emerald-400"></i>
            <span id="user-name" class="font-bold"></span>
            <span id="user-nopr" class="text-slate-500 font-mono text-[10px]"></span>
            <button id="btn-logout" class="ml-1 text-slate-400 hover:text-red-400 transition" title="Wyloguj"><i class="fa-solid fa-power-off text-[11px]"></i></button>
        </div>
        <div id="user-role-badge" class="px-2 py-1.5 rounded text-[11px] font-bold border flex items-center gap-1">
            <i class="fa-solid fa-shield-halved text-xs"></i>
            <span id="role-label"></span>
        </div>
        <button id="btn-upload" class="hidden bg-emerald-600 hover:bg-emerald-500 text-white px-2.5 py-1.5 rounded font-semibold flex items-center gap-1.5 shadow transition">
            <i class="fa-solid fa-cloud-arrow-up"></i>
            <span>Wgraj plik</span>
        </button>
    </div>

    <!-- Grupa 2: Pasek Ścieżki / Adresu (Breadcrumbs) -->
    <div class="flex-1 min-w-[140px] flex items-center bg-slate-950 border border-slate-700 rounded px-2 py-1 text-slate-300 font-mono text-xs">
        <i class="fa-solid fa-folder text-amber-400 mr-2 shrink-0"></i>
        <input id="address-input" type="text" class="w-full bg-transparent outline-none text-slate-200 font-mono text-xs" placeholder="\">
    </div>

    <!-- Grupa 3: Dwa Osobne Okna Wyszukiwania -->
    <div class="flex items-center gap-2 shrink-0">
        <!-- OKNO 1: Wyszukiwarka Oracle ERP (Zapytanie do bazy danych) -->
        <div class="relative">
            <div class="w-48 sm:w-56 lg:w-64 flex items-center bg-slate-950 border border-amber-600/50 rounded px-2 focus-within:border-amber-400 transition relative">
                <i id="btn-oracle-search-icon" class="fa-solid fa-database text-amber-400 text-xs mr-2 cursor-pointer hover:text-amber-300 transition" title="Wyszukiwanie towarów w bazie Oracle ERP (skrót /)"></i>
                <input id="oracle-search-input" type="text" class="w-full bg-transparent text-xs py-1.5 text-slate-200 outline-none placeholder:text-amber-200/50" placeholder="Oracle ERP (towar, kod, /)..." autocomplete="off">
                <span id="oracle-search-spinner" class="hidden text-amber-400 mr-1 text-[11px]"><i class="fa-solid fa-spinner fa-spin"></i></span>
                <span class="text-[10px] bg-amber-950/80 text-amber-400 border border-amber-800/60 px-1 rounded select-none font-mono">/</span>
            </div>

            <!-- Popover Wyników Oracle ERP -->
            <div id="oracle-search-dropdown" class="hidden absolute top-full mt-1 right-0 w-80 sm:w-96 max-w-[calc(100vw-2rem)] bg-slate-900/98 backdrop-blur-md border border-amber-500/40 rounded-lg shadow-2xl z-50 overflow-hidden font-sans">
                <div class="bg-slate-950 px-3 py-1.5 border-b border-slate-800 flex justify-between items-center text-[11px] font-semibold text-amber-300">
                    <span class="flex items-center gap-1.5">
                        <i class="fa-solid fa-database text-amber-400 text-xs"></i> Wyniki z bazy Oracle ERP
                    </span>
                    <span id="oracle-search-count" class="font-mono text-slate-400 text-[10px]"></span>
                </div>
                <div id="oracle-search-results" class="max-h-80 overflow-y-auto divide-y divide-slate-800/60 font-mono text-xs">
                    <!-- Dynamiczne wiersze towarów -->
                </div>
            </div>
        </div>

        <!-- OKNO 2: Klasyczne Wyszukiwanie w Plikach na Dysku -->
        <div class="flex items-center gap-1.5">
            <div class="w-44 sm:w-52 lg:w-60 flex items-center bg-slate-950 border border-slate-700 rounded px-2 focus-within:border-blue-500 transition relative">
                <i id="btn-file-search-icon" class="fa-solid fa-magnifying-glass text-blue-400 text-xs mr-2 cursor-pointer hover:text-blue-300 transition" title="Wyszukaj pliki (Enter)"></i>
                <input id="file-search-input" type="text" class="w-full bg-transparent text-xs py-1.5 text-slate-200 outline-none" placeholder="Szukaj plików na dysku..." autocomplete="off">
                <span id="file-search-spinner" class="hidden text-blue-400 mr-1 text-[11px]"><i class="fa-solid fa-spinner fa-spin"></i></span>
                <span class="text-[10px] bg-slate-800 text-slate-400 px-1 rounded select-none font-mono">ESC</span>
            </div>
            <label class="flex items-center gap-1.5 text-xs text-slate-300 bg-slate-800/80 px-2 py-1.5 rounded border border-slate-700 cursor-pointer hover:bg-slate-700 transition shrink-0 select-none">
                <input id="chk-subfolders" type="checkbox" checked class="rounded border-slate-700 bg-slate-900 text-blue-500 focus:ring-0">
                <span class="text-[11px] font-semibold text-blue-300">W podfolderach</span>
            </label>
        </div>
    </div>
</div>
```

### 6.2. Logika Nawigacji i Odzyskiwania Stanu (Fail-Safe Navigation Logic)

```javascript
// 1. Sprawdzenie czy użytkownik znajduje się w katalogu głównym (Root)
function isAtRootDirectory() {
    const p = currentDirectoryData ? (currentDirectoryData.relativePath || currentDirectoryData.currentPath || '') : '';
    const clean = p.replace(/[\\/]+$/, '').trim();
    return clean === '' || clean === '\\' || clean === '/';
}

// 2. Aktualizacja stanu przycisków nawigacyjnych (W górę i Główny)
function updateNavigationButtons() {
    const atRoot = isAtRootDirectory();
    if (btnUp) {
        btnUp.disabled = atRoot;
        if (atRoot) {
            btnUp.classList.add('opacity-50', 'cursor-not-allowed');
        } else {
            btnUp.classList.remove('opacity-50', 'cursor-not-allowed');
        }
    }
}

// 3. Odporna funkcja powrotu w górę (navigateUp)
function navigateUp() {
    if (isAtRootDirectory()) return;

    // A. Jeśli backend dostarczył parentPath, używamy go
    if (currentDirectoryData && currentDirectoryData.parentPath && currentDirectoryData.parentPath !== currentDirectoryData.currentPath) {
        loadDirectory(currentDirectoryData.parentPath);
        return;
    }

    // B. Mechanizm awaryjny (Kliencki Fallback): Obliczanie rodzica z aktualnej ścieżki
    const current = (currentDirectoryData ? currentDirectoryData.currentPath : (addressInput ? addressInput.value : '')) || '';
    const parts = current.split(/[\\/]+/).filter(Boolean);
    if (parts.length > 1) {
        parts.pop(); // Usunięcie ostatniego segmentu
        const parentFolder = '\\' + parts.join('\\');
        loadDirectory(parentFolder);
    } else {
        loadDirectory('\\'); // Powrót do roota
    }
}

// 4. Inteligentna obsługa wyboru towaru z Oracle ERP
function handleOracleProductSelection(prod) {
    hideOracleSearchDropdown();
    if (oracleSearchInput) oracleSearchInput.value = '';

    if (prod.folderExists && prod.relativePath) {
        // Towar posiada dedykowany folder -> przechodzimy do niego
        loadDirectory(prod.relativePath);
    } else if (prod.producerPath || prod.producer) {
        // Towar nie ma folderu na dysku, ale znamy producenta -> otwieramy folder producenta
        const targetProducer = prod.producerPath || ('\\' + prod.producer);
        loadDirectory(targetProducer);
        showToastNotification(`Towar [${prod.ntwr}] nie posiada jeszcze własnego katalogu. Otwarto katalog producenta: ${prod.producer}`, 'info');
    } else {
        // Brak folderu towaru i brak producenta -> powrót do roota z informacją
        loadDirectory('\\');
        showToastNotification(`Katalog towaru [${prod.ntwr}] nie istnieje w zasobach plikowych.`, 'warning');
    }
}
```

---

## 🔒 7. Wytyczne Bezpieczeństwa i Zgodności (Security Checklist)

1. **Brak SQL Injection:** Wszystkie parametry wyszukiwania towarów w bazie Oracle (`:q`, `:limit`) muszą być przekazywane wyłącznie przez `OracleParameter` z włączoną właściwością `cmd.BindByName = true`.
2. **Brak Path Traversal:** Parametr `path` i `query` w endpointach `/api/fs/ls` oraz `/api/fs/search` podlegają ścisłej weryfikacji przed znakami `..`, separatorem ścieżek w zapytaniu oraz weryfikacji kanonizacji `Path.GetFullPath` wewnątrz `FileSystem:RootPath`.
3. **Brak Stored XSS:** Wyniki z bazy Oracle (`nazwa`, `producent`) oraz nazwy plików są kodowane HTML (`escapeHtml` / `WebUtility.HtmlEncode`) oraz sanityzowane przez DOMPurify.
4. **Brak Wycieku Ścieżek Fizycznych UNC:** Backend w żadnym punkcie końcowym nie ujawnia fizycznej ścieżki zasobu dyskowego (`\\srvfile\zasoby\...`), zwracając wyłącznie znormalizowane ścieżki relatywne (`\PRODUCENT\TOWAR`).
5. **Niezmienna Rola w JWT:** Uprawnienia modyfikujące (upload, archiwizacja) opierają się wyłącznie na podpisanej kryptograficznie roli w sesji JWT zweryfikowanej przez backend.

---

## 🚀 8. Plan Implementacji dla Zespołu Programistycznego (Sprint v2.6.0)

### 8.1. Zadania dla Backend Developera (`PIM.Backend`):
1. **`BE-NAV-PARENT-1`:** Poprawka metody `FileSystemService.GetDirectoryContents` — gwarancja, że dla ścieżek nieistniejących lub pustych pole `ParentPath` oraz `RelativeParentPath` jest wyliczane poprawnie względem `rootPath` i zwraca ścieżkę do katalogu nadrzędnego (lub `\` dla pierwszego poziomu), zamiast `null`.
2. **`BE-PROD-PRODUCERPATH-1`:** Rozszerzenie `ProductSearchResultDto` oraz metody `ResolveProductFolderPath` o pole `ProducerPath` (relatywna ścieżka do katalogu producenta), umożliwiające frontendowi płynną nawigację fallbackową.
3. **`BE-TEST-NAV-1`:** Rozbudowa testów w `tests/BackendTests` weryfikujących:
   - Zwracanie niepustego `ParentPath` dla zapytań o katalogi nieistniejące.
   - Prawidłowe wyliczanie `ProducerPath` w `SearchProducts`.
   - Poprawne wiązanie `BindByName = true` w zapytaniach SQL Oracle.

### 8.2. Zadania dla Frontend Developera (`PIM.Frontend`):
1. **`FE-UI-DUAL-SEARCH-1`:** Rozdzielenie kontrolek wyszukiwania w `index.html` na dwa osobne pola:
   - Okno 1: Dedykowane wyszukiwanie towarów Oracle ERP (`#oracle-search-input`, ikona `fa-database`, akcent bursztynowy, popover `#oracle-search-dropdown`).
   - Okno 2: Klasyczne wyszukiwanie plików SMB (`#file-search-input`, ikona `fa-folder-open`, akcent błękitny, checkbox `#chk-subfolders`).
2. **`FE-NAV-FAILSAFE-1`:** Zaimplementowanie odporności nawigacji w `app.js`:
   - Odblokowanie przycisku `btnUp` dla każdego katalogu innego niż root.
   - Implementacja klienckiego fallbacku w `navigateUp()` w przypadku braku `parentPath` z API.
   - Dodanie przycisku `btnHome` (`[⌂ Główny]`) bezwarunkowo przywracającego widok katalogu głównego `\`.
3. **`FE-PROD-FALLBACK-1`:** Inteligentne przekierowanie po wybraniu towaru z bazy Oracle ERP:
   - Gdy `folderExists === false`: automatyczne otwarcie katalogu producenta (`prod.producerPath`) z wyświetleniem czytelnego komunikatu informacyjnego (toast/status).
4. **`FE-KEYBINDINGS-1`:** Obsługa skrótów klawiaturowych:
   - Klawisz `/`: natychmiastowy fokus w polu wyszukiwania Oracle ERP.
   - Klawisz `ESC`: zamknięcie popovera Oracle lub wyczyszczenie filtra plików.
   - Klawisz `Backspace` / `ArrowLeft`: nawigacja w górę drzewa katalogów (gdy żaden input nie ma fokusu).
5. **`FE-TEST-DUAL-SEARCH-1`:** Aktualizacja i rozbudowa zestawu testów automatycznych w `tests/FrontendTests` weryfikujących obecność obu okien wyszukiwania, logikę odblokowania przycisku `W górę` oraz asercje odporności nawigacji.
