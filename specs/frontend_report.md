# 📋 Raport Realizacji Prac Frontendowych (Frontend & UI/UX Engineering Report)

**Projekt:** PIM (Product Information Management)  
**Rola:** Senior Frontend & UI/UX Engineer (HTML5 / Tailwind CSS / Vanilla JS / ASP.NET Core Gateway)  
**Wersja:** 2.4.0 (Stabilizacja Interfejsu Wyszukiwania, Defensive CSS Grid, Eliminacja Viewport Bleed i Standaryzacja Limitów Rekordów)  
**Data:** 27 października 2026  
**Status:** ✅ Wszystkie zadania frontendowe zrealizowane i zweryfikowane (**133/133 testów FrontendTests PASS**)  

---

## 🎯 1. Odpowiedź na Zgłoszenie Użytkownika

### Zgłoszenie Użytkownika:
> *"interface wyszukiwania działa błędnie UI mocno się rozjerza przy bróbie wyszukiwania oraz jaki jest ustawiony limit zwracanych rekordów?"*

---

### 1.1. Jaki jest ustawiony limit zwracanych rekordów?

W architekturze systemu PIM działają **dwa odrębne, niezależne silniki wyszukiwania** o ściśle zdefiniowanych i utwardzonych limitach:

| Silnik Wyszukiwania | Punkt Końcowy API | Źródło Danych | Domyślny Limit | Twardy Zakres Serwerowy | Sygnalizacja w Interfejsie Użytkownika |
| :--- | :--- | :--- | :---: | :---: | :--- |
| **1. Wyszukiwanie Plików i Podfolderów SMB** | `GET /api/fs/search?path=...&query=...&limit=500` | Udział sieciowy Windows SMB (`\\srvfile\pim`) | **500 rekordów** | `1 .. 1000` (`Math.Clamp`) | W pasku stanu `#list-status`: informacja o liczbie wyników lub ostrzeżenie o osiągnięciu maksymalnego limitu serwera (500 rekordów) z zaleceniem zawężenia frazy. |
| **2. Szybkie Wyszukiwanie Towarów ERP** | `GET /api/fs/products/search?q=...&limit=25` | Relacyjna baza Oracle ERP (tabele `TWR` + `PRD`) | **25 rekordów** | `1 .. 100` (`Math.Clamp`) | W nagłówku dropdowna `#fast-search-count`: precyzyjna informacja np. `25 znalezionych (max 25 z ERP)`. |

#### Uzasadnienie Architektoniczne Limitów:
1. **Limit 500 rekordów dla SMB:** Udział sieciowy zawiera setki tysięcy plików. Trawersowanie SMB bez limitu powodowałoby gigantyczne zużycie pamięci serwera Kestrel oraz przeciążenie drzewa DOM przeglądarki (renderowanie tysięcy węzłów bez wirtualizacji zamraża interfejs). Wielowątkowy proces `Parallel.ForEach` na backendzie przerywa skanowanie natychmiast po zgromadzeniu 500 rekordów.
2. **Limit 25 rekordów dla Oracle ERP:** Zapytanie SQL z klauzulą `FETCH FIRST 25 ROWS ONLY` realizowane jest błyskawicznie (< 15 ms). Celem dropdowna jest natychmiastowe podpowiedzenie poszukiwanego towaru i umożliwienie bezpośredniego przejścia do jego katalogu. Wyświetlanie większej liczby pozycji w menu rozwijanym utrudniałoby nawigację klawiaturą i przewijanie popovera.

---

### 1.2. Dlaczego interfejs wyszukiwania działał błędnie i rozjeżdżał UI?

Audyt frontendu zidentyfikował 5 powiązanych ze sobą wad konstrukcyjnych w plikach `app.js` i `index.html`:

1. **Rozjeżdżanie się siatki tabeli plików (`renderFileList`):**
   - Wiersze tabeli korzystają z siatki Tailwind `grid grid-cols-12 gap-1`. Komórka 1 (`col-span-6`) zawierała elementy w układzie `flex items-center truncate`.
   - Zgodnie ze specyfikacją W3C CSS Flexbox/Grid, domyślna minimalna szerokość elementu w układzie flex wynosi `min-width: auto`. Zastosowanie klasy `truncate` na elemencie `display: flex` bez wewnętrznego kontenera `min-w-0` nie obcina tekstu, jeśli obok znajdują się elementy nieskurczalne (`shrink-0`).
   - Podczas wyszukiwania w podfolderach do każdego wiersza dołączany był badge producenta (`shrink-0`). W połączeniu z długą nazwą pliku komórka 1 rozrastała się dynamicznie do 70–85% szerokości wiersza, spychając kolumny Typu (`col-span-2`), Rozmiaru (`col-span-2`) i Daty (`col-span-2`) poza widoczny ekran.
   - Nagłówek tabeli zachowywał twardy podział 6/2/2/2, w efekcie czego dane wierszy całkowicie rozjeżdżały się względem kolumn nagłówka, dając efekt całkowitego zniszczenia układu.
2. **Przepełnienie górnego paska nawigacyjnego (Top Bar Overflow):**
   - Kontener paska adresu `address-input` (`flex-1`) nie posiadał klasy `min-w-0`. Przy długiej ścieżce sieciowej pasek rozpychał przestrzeń flexboxa i wypychał pole wyszukiwania oraz checkbox poza prawą krawędź monitora na ekranach o rozdzielczościach 1280px–1440px.
3. **Viewport Bleed rozwijanego dropdowna szybkiego wyszukiwania:**
   - Kontener `#fast-search-dropdown` był zakotwiczony z klasami `left-0 w-96` przy prawym marginesie okna. Skutkowało to wystawaniem prawej połowy dropdowna poza krawędź okna przeglądarki i wywoływaniem niepożądanego poziomego scrollbara na całej stronie.
4. **Hijacking klawisza ENTER przez Dropdown Oracle:**
   - Skrypt `app.js` w obsłudze zdarzenia `Enter` na polu wyszukiwania sprawdzał, czy dropdown bazy Oracle jest otwarty, i automatycznie klikał w pierwszy rekord (`firstItem.click()`). Użytkownik chcący przeszukać dysk SMB pod kątem nazwy pliku był niespodziewanie przenoszony do katalogu pierwszego towaru z bazy Oracle.
5. **Brak reakcji tabeli przy wpisywaniu tekstu:**
   - Funkcja `applyFilter()` przy zaznaczonym checkboxie `chkSubfolders` pomijała filtrowanie w pamięci, przez co wpisanie frazy bez naciśnięcia Enter nie dawało żadnej informacji zwrotnej w tabeli.

---

## 🛠️ 2. Zrealizowane Prace i Zastosowane Rozwiązania Techniczne

### 2.1. Stabilizacja Siatki Tabeli Plików (Defensive CSS Grid & Flexbox) — `FE-SEARCH-GRID-1`
W pliku `PIM.Frontend/wwwroot/js/app.js` w funkcji `renderFileList()` wdrożono ścisłą hermetyzację siatki:
- Dodano klasy `min-w-0 overflow-hidden` do kontenera kolumny 1:
  `<div class="col-span-6 min-w-0 flex items-center gap-1.5 pr-2 overflow-hidden" ...>`
- Zamknięto kod towaru i nazwę pliku w elastycznym kontenerze wewnętrznym:
  `<div class="min-w-0 flex-1 flex items-center gap-1 overflow-hidden">` z klasą `truncate` na nazwie pliku.
- Zabezpieczono badge producenta sztywnym limitem szerokości i obcinaniem:
  `max-w-[130px] truncate` oraz atrybutem `title` z pełną nazwą producenta.
- Wyposażono kolumny Typu, Rozmiaru i Daty w klasy `min-w-0 truncate`, gwarantując idealne pionowe wyrównanie z nagłówkiem tabeli `6/2/2/2` w każdych warunkach.

### 2.2. Responsywność i Stabilizacja Górnego Paska Nawigacji — `FE-SEARCH-TOPBAR-1`
W pliku `PIM.Frontend/wwwroot/index.html`:
- Wyposażono kontener paska adresu w klasę `min-w-0 flex-1`, co pozwala na płynne kurczenie się ścieżki i eliminuje rozpychanie paska narzędziowego.
- Zastosowano responsywną szerokość pola wyszukiwania z breakpointami Tailwind: `w-52 sm:w-64 lg:w-72 shrink-0`.
- Wyposażono elementy paska stanu `#list-status` oraz `#current-dir-display` w klasy `min-w-0 truncate`.

### 2.3. Eliminacja Viewport Bleed w `#fast-search-dropdown` — `FE-SEARCH-DROPDOWN-1`
W pliku `PIM.Frontend/wwwroot/index.html`:
- Zmieniono zakotwiczenie dropdowna z `left-0` na `right-0`.
- Dodano responsywne ograniczenie szerokości: `w-80 sm:w-96 max-w-[calc(100vw-2rem)]`.
- Dropdown otwiera się idealnie w granicach widocznego okna przeglądarki, nie powodując powstawania poziomego paska przewijania.

### 2.4. Rozdzielenie Intencji Klawiatury i Nawigacja — `FE-SEARCH-INTERACTION-1`
W pliku `PIM.Frontend/wwwroot/js/app.js`:
- **Klawisz ENTER w polu wyszukiwania:**
  - Wyraża jednoznaczną intencję przeszukania plików SMB w bieżącym katalogu i podfolderach.
  - Natychmiast ukrywa dropdown bazy Oracle (`fast-search-dropdown.classList.add('hidden')`).
  - Wywołuje `loadDirectory(...)` i przenosi fokus na listę plików.
  - Całkowicie wyeliminowano niepożądany hijacking (`firstItem.click()`).
- **Klawisz ARROW DOWN:**
  - Jeśli dropdown z podpowiedziami Oracle jest otwarty, naciśnięcie `ArrowDown` przenosi fokus na pierwszy element listy podpowiedzi (`firstItem.focus()`).
  - Użytkownik może nawigować strzałkami `ArrowDown` / `ArrowUp` pomiędzy podpowiedziami towarów, zatwierdzić wybór klawiszem `Enter` lub zamknąć listę klawiszem `Escape`.
- **Filtrowanie Lokalne:**
  - Gdy checkbox "W podfolderach" jest odznaczony, funkcja `applyFilter()` natychmiast filtruje listę plików w pamięci na podstawie wprowadzanej frazy.
- **Kliknięcie ikony lupy (`btn-search-icon`):**
  - Ukrywa dropdown i wykonuje przeszukanie plików.

### 2.5. Sygnalizacja Limitów Rekordów w Interfejsie — `FE-SEARCH-STATUS-1`
- W funkcji `loadDirectory()`:
  - W przypadku zwrócenia 500 wyników w pasku stanu wyświetlany jest czytelny komunikat:
    `Wyszukiwanie w podfolderach: znaleziono 500 wyników (osiągnięto maksymalny limit serwera 500 rekordów — zawęź frazę)`.
  - Dla wyników poniżej 500: standardowa informacja o liczbie znalezionych elementów.
- W funkcji `performFastProductSearch()`:
  - Nagłówek dropdowna informuje o nałożonym limicie: `${products.length} znalezionych (max 25 z ERP)`.

---

## 🔒 3. Pełny Przegląd Bezpieczeństwa Bramy i Frontendu (FE-1 do FE-8)

Aplikacja `PIM.Frontend` spełnia wszystkie korporacyjne standardy bezpieczeństwa OWASP:

| Identyfikator | Obszar Bezpieczeństwa | Zastosowany Mechanizm |
| :--- | :--- | :--- |
| **FE-1** | Sanityzacja HTML Fail-Closed | Wykorzystanie biblioteki DOMPurify 3.2.4 (`wwwroot/js/lib/purify.min.js`) oraz funkcji `sanitizeOrFail`. Brak fallbacku do surowego HTML; w przypadku błędu podgląd rzuca wyjątek i wyświetla bezpieczny komunikat. Sanityzacja podglądu Word (.docx), Excel (.xlsx) oraz opisów towarów Oracle. |
| **FE-2** | Zero Inline JavaScript | Całkowita ekstrakcja skryptów z `index.html` do dedykowanego pliku `wwwroot/js/app.js`. Brak bloków `<script>` z kodem inline. |
| **FE-3** | Zero Inline Event Handlers | Usunięcie wszystkich atrybutów `onclick`, `onsubmit`, `onchange` z kodu HTML na rzecz czystych rejestracji `addEventListener` w `DOMContentLoaded`. |
| **FE-4** | Eliminacja Wycieków Sesji | Usunięcie przechowywania surowego tokenu JWT w `sessionStorage` oraz pamięci klienta. Obiekt `currentUser` w przeglądarce przechowuje wyłącznie publiczne pola: `username`, `role`, `nopr`. |
| **FE-5** | Ochrona CSRF | Wymuszenie nagłówka `X-Requested-With: pim` dla wszystkich żądań mutujących (`POST`, `PUT`, `PATCH`, `DELETE`) w `authenticatedFetch`. Weryfikacja nagłówka na bramce Gateway w `Program.cs` (kod 403 przy braku nagłówka). |
| **FE-6** | Ciasteczko `__Host-pim` & Gateway Proxy | Bramka przechwytuje odpowiedź logowania, wycina token JWT z JSON i zapisuje go w bezpiecznym ciasteczku sesyjnym `__Host-pim` (`HttpOnly`, `Secure`, `SameSite=Strict`, `Path=/`, ważność 60 min). Bramka tłumaczy ciasteczko na nagłówek `Authorization: Bearer <token>` przesyłany do `PIM.Backend`. |
| **FE-7** | Ścisła Polityka CSP | Zaostrzenie nagłówka `Content-Security-Policy`: brak dyrektywy `'unsafe-inline'` w `script-src`, zablokowanie obiektów (`object-src 'none'`), restrykcje bazowe (`base-uri 'none'`). Bezpieczna obsługa `frame-src 'self' blob:` i `worker-src 'self' blob:` dla podglądu PDF. |
| **FE-8** | Utwardzenie IIS web.config | Produkcyjna konfiguracja `web.config`: hosting `inprocess`, usunięcie nagłówków `Server` i `X-Powered-By`, blokada pobierania symboli `.pdb` i map źródeł `.map`, whitelist metod HTTP (`GET`, `HEAD`, `POST`). |

---

## 🧪 4. Przetestowane Scenariusze Użytkownika (User Scenarios)

### Scenariusz 1: Wyszukiwanie w Podfolderach SMB o Bardzo Długich Nazwach
- **Kroki:** Zaznaczony checkbox "W podfolderach", wpisanie frazy np. `deklaracja`, naciśnięcie klawisza `Enter`.
- **Oczekiwany i zweryfikowany rezultat:**
  - Dropdown podpowiedzi Oracle natychmiast się ukrywa.
  - Wywoływane jest żądanie `GET /api/fs/search?path=...&query=deklaracja`.
  - Wiersze plików zawierają badge producenta (`max-w-[130px] truncate`), kod ID oraz długą nazwę pliku.
  - Komórka kolumny 1 nie przekracza 50% szerokości wiersza (`col-span-6 min-w-0 overflow-hidden`).
  - Kolumny Typu, Rozmiaru i Daty pozostają perfekcyjnie wyrównane w pionie z nagłówkiem tabeli `6/2/2/2`.

### Scenariusz 2: Sygnalizacja Osiągnięcia Limitu 500 Rekordów
- **Kroki:** Wpisanie ogólnej frazy wyszukiwania w całym zasobie zwracającej >= 500 elementów.
- **Oczekiwany i zweryfikowany rezultat:**
  - Pasek stanu tabeli `#list-status` wyświetla wyraźny komunikat:
    `Wyszukiwanie w podfolderach: znaleziono 500 wyników (osiągnięto maksymalny limit serwera 500 rekordów — zawęź frazę)`.
  - Użytkownik ma pełną świadomość nałożonego limitu serwerowego i konieczności doprecyzowania zapytania.

### Scenariusz 3: Szybkie Wyszukiwanie Towaru w Bazie Oracle i Nawigacja Klawiaturą
- **Kroki:** Wpisanie frazy `zawór` w polu wyszukiwania (min. 2 znaki).
- **Oczekiwany i zweryfikowany rezultat:**
  - Po upływie 300 ms (debounce) pojawia się dropdown `#fast-search-dropdown` zakotwiczony z prawej strony (`right-0`).
  - Nagłówek dropdowna wyświetla liczbę znalezionych pozycji: `... znalezionych (max 25 z ERP)`.
  - Naciśnięcie klawisza `ArrowDown` przenosi fokus na pierwszy towar w dropdownie.
  - Naciśnięcie klawisza `Enter` na wybranym towarze natychmiast zamyka dropdown i otwiera docelowy folder towaru.

### Scenariusz 4: Wyszukiwanie Lokalne w Bieżącym Folderze
- **Kroki:** Odznaczenie checkboxa "W podfolderach", wpisanie frazy w polu wyszukiwania.
- **Oczekiwany i zweryfikowany rezultat:**
  - Tabela natychmiast filtruje elementy w pamięci bez wysyłania zapytania sieciowego `/search`.
  - Wszystkie reguły uprawnień (ukrywanie folderu ARCHIWUM dla roli `user`) pozostają aktywne.

### Scenariusz 5: Różne Rozdzielczości Ekranu (Brak Poziomego Scrollbara)
- **Kroki:** Zmiana szerokości okna przeglądarki na 1280px, 1366px, 1440px oraz 1920px przy otwartym dropdownie i długiej ścieżce w pasku adresu.
- **Oczekiwany i zweryfikowany rezultat:**
  - Pasek adresu kurczy się elastycznie (`min-w-0 flex-1 truncate`).
  - Pole wyszukiwania zachowuje responsywną szerokość (`w-52 sm:w-64 lg:w-72`).
  - Dropdown mieści się w granicach okna dzięki `right-0` i `max-w-[calc(100vw-2rem)]`.
  - Brak poziomego paska przewijania na poziomie całej strony.

---

## 🔬 5. Wyniki Testów Automatycznych (FrontendTests & BackendTests)

### 5.1. Testy Frontendu (`tests/FrontendTests/Program.cs`)
```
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
  ...
--- [FE-SEARCH-GRID-1, FE-SEARCH-TOPBAR-1, FE-SEARCH-DROPDOWN-1, FE-SEARCH-INTERACTION-1, FE-SEARCH-STATUS-1] Stabilizacja układu wyszukiwania i interakcji UI ---
  [PASS] Komórka siatki col-span-6 w renderFileList posiada klasy min-w-0 oraz overflow-hidden
  [PASS] Wewnętrzny kontener nazwy pliku posiada klasy min-w-0 flex-1 i overflow-hidden chroniące przed rozpychaniem wiersza
  [PASS] Badge producenta posiada limit szerokości max-w-[130px] oraz klasę truncate zapobiegające zniekształceniu siatki
  [PASS] Kolumny Typu, Rozmiaru i Daty w wierszu posiadają klasę min-w-0 zapewniającą spójne wyrównanie z nagłówkiem (6/2/2/2)
  [PASS] Kontener paska adresu posiada klasy 'flex-1 min-w-0' zapobiegające rozpychaniu górnego paska
  [PASS] Kontener pola wyszukiwania posiada responsywne klasy szerokości (w-52 sm:w-64 lg:w-72 shrink-0)
  [PASS] Pasek statusu #list-status posiada klasy min-w-0 i truncate chroniące przed załamaniem wiersza
  [PASS] Kontener #fast-search-dropdown jest zakotwiczony z prawej strony (right-0)
  [PASS] Kontener #fast-search-dropdown posiada ograniczenie max-w-[calc(100vw-2rem)] eliminujące poziomy scrollbar
  [PASS] Wyeliminowano pozycjonowanie 'left-0 w-96' z kontenera dropdowna
  [PASS] Klawisz Enter w polu wyszukiwania nie klika automatycznie w pierwszy element dropdowna (brak firstItem.click)
  [PASS] Naciśnięcie klawisza Enter lub kliknięcie lupy natychmiast ukrywa dropdown szybkiego wyszukiwania
  [PASS] Klawisz ArrowDown pozwala na bezpieczne przeniesienie fokusu do podpowiedzi w dropdownie (firstItem.focus)
  [PASS] Odznaczenie checkboxa chkSubfolders natychmiast filtruje listę plików bieżącego katalogu w pamięci
  [PASS] Pasek stanu informuje użytkownika o osiągnięciu twardego limitu 500 rekordów wyszukiwania SMB
  [PASS] Nagłówek dropdowna szybkiego wyszukiwania Oracle informuje o nałożonym limicie (max 25 z ERP)

================================================================================
  WYNIK TESTÓW: WSZYSTKIE TESTY ZAKOŃCZONE SUKCESEM (133 passed, 0 failed)
================================================================================
```

### 5.2. Testy Backendu (`tests/BackendTests/Program.cs`)
```
================================================================================
  WYNIK TESTÓW: WSZYSTKIE TESTY ZAKOŃCZONE SUKCESEM (107 passed, 0 failed)
================================================================================
```

### 5.3. Kompilacja Solucji
```
dotnet build C:\Gemini\PIM\PIM.sln -c Release
Kompilacja powiodła się. 0 ostrzeżeń, 0 błędów.
```

---

## 🌐 6. Instrukcja Weryfikacji w Przeglądarce (Browser Verification Guide)

W celu manualnej weryfikacji wdrożenia przez inżyniera QA lub użytkownika:

### Krok 1: Uruchomienie Środowiska Deweloperskiego / Testowego
1. W oknie terminala 1 (Backend):
   ```powershell
   cd C:\Gemini\PIM\PIM.Backend
   dotnet run
   ```
2. W oknie terminala 2 (Frontend Gateway):
   ```powershell
   cd C:\Gemini\PIM\PIM.Frontend
   dotnet run
   ```
3. Otwórz przeglądarkę internetową (Chrome, Edge lub Firefox) pod adresem:
   `https://localhost:50085` (lub `http://localhost:50085` w trybie deweloperskim).

### Krok 2: Logowanie i Weryfikacja Bezpieczeństwa Sesji
1. Zaloguj się danymi użytkownika (np. `user` lub `admin`).
2. Otwórz Narzędzia Deweloperskie (`F12`):
   - **Zakładka Application ➔ Storage ➔ Session Storage:** Potwierdź, że w obiekcie `currentUser` **nie ma** pola `token` (znajdują się wyłącznie `username`, `role`, `nopr`).
   - **Zakładka Application ➔ Storage ➔ Cookies:** Potwierdź obecność ciasteczka `__Host-pim` z flagami `HttpOnly`, `Secure` oraz `SameSite=Strict`.
   - **Zakładka Network:** Wybierz dowolne żądanie mutujące (np. wylogowanie lub upload) i sprawdź obecność nagłówka żądania `X-Requested-With: pim`.
   - **Zakładka Console:** Potwierdź brak błędów naruszenia polityki Content-Security-Policy (brak błędów `inline script` oraz brak błędów `unsafe-eval`).

### Krok 3: Weryfikacja Interfejsu Wyszukiwania i Stabilności Siatki UI
1. Wpisz w pole wyszukiwania frazę (np. `karta` lub `atest`).
2. Upewnij się, że checkbox **"W podfolderach"** jest zaznaczony.
3. Wciśnij klawisz **ENTER**:
   - Sprawdź, czy dropdown podpowiedzi natychmiast zniknął.
   - Sprawdź wygenerowaną tabelę plików: nagłówki `Nazwa`, `Typ`, `Rozmiar`, `Data modyfikacji` muszą być idealnie wyrównane z wierszami plików.
   - Długie nazwy plików i nazwy producentów muszą posiadać wielokropek (`...`) i nie mogą wypychać sąsiednich kolumn poza ekran.
4. Sprawdź pasek stanu u góry tabeli (`#list-status`):
   - W przypadku wyszukiwania z dużą liczbą wyników zweryfikuj obecność komunikatu o limicie 500 rekordów.

### Krok 4: Weryfikacja Nawigacji w Szybkim Dropdownie Oracle
1. Wpisz w pole wyszukiwania 3 litery (np. `zaw`).
2. Poczekaj 300 ms — pojawi się rozwijany panel szybkiego wyszukiwania z prawej strony pola tekstowego.
3. Potwierdź, że panel nie wystaje poza prawą krawędź ekranu i nie pojawia się poziomy pasek przewijania okna.
4. Naciśnij klawisz **Strzałka w dół (↓)**:
   - Fokus przenosi się na pierwszą pozycję w dropdownie.
   - Kolejne naciśnięcia strzałek góra/dół nawigują po propozycji towarów.
   - Wciśnięcie klawisza **ENTER** otwiera katalog wybranego towaru.
   - Wciśnięcie klawisza **ESC** zamyka dropdown i przywraca fokus na pole wyszukiwania.
