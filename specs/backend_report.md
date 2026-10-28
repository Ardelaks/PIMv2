# 📋 Raport Realizacji Prac Backendowych (Backend Engineering Report)

**Projekt:** PIM (Product Information Management)  
**Rola:** Senior Backend Engineer (.NET 9 / ASP.NET Core / Oracle)  
**Wersja:** 2.7.0 (Przywrócenie Spójności Po Awarii Git, Blokada NTFS ADS, Weryfikacja Pośrednich Reparse Points, Poprawka Wyszukiwania w Katalogu Startowym, Utwardzenie Skanera AV, Audyt Oracle i Atomowa Podmiana Plików)  
**Data:** 28 października 2026  
**Status:** ✅ Wszystkie zadania backendowe zrealizowane i pomyślnie zweryfikowane (**144/144 testów BackendTests PASS**)  

---

## 🎯 1. Cel i Kontekst Prac (Sprint v2.7.0)

### 1.1. Kontekst Zadania
W wyniku awarii w repozytorium Git przywrócono stan kodu, co wymagało zweryfikowania i przywrócenia spójności backendu, ścieżek dostępu do zasobów plikowych oraz domknięcia wszystkich wymagań audytowych i architektonicznych:
1. **Pełna funkcjonalność i kompilacja:** Upewnienie się, że `PIM.sln` oraz wszystkie projekty (`PIM.Backend`, `PIM.Frontend`, `BackendTests`, `FrontendTests`) kompilują się w 100% w .NET 9 bez żadnych błędów ani ostrzeżeń.
2. **Eliminacja podatności S-03 (NTFS Alternate Data Streams):** Zablokowanie ominięcia autoryzacji folderu `ARCHIWUM` oraz wycieków danych przez strumienie NTFS (np. `::$INDEX_ALLOCATION`, `:$I30:$INDEX_ALLOCATION`, `:`).
3. **Eliminacja podatności S-02 (Pośrednie Reparse Points):** Weryfikacja każdego segmentu ścieżki pod kątem linków symbolicznych / punktów połączenia NTFS (junctions) wyprowadzających poza katalog bazowy `RootPath`.
4. **Naprawa defektu Q-08 (Wyszukiwanie SMB):** Przywrócenie i zagwarantowanie zwracania plików leżących bezpośrednio w katalogu startowym w metodzie `SearchSubdirectories`.
5. **Utwardzenie procesu antywirusowego S-07 (`MpCmdRun`):** Wdrożenie asynchronicznego odczytu potoków stdout/stderr oraz sztywnego limitu czasu 30 sekund z deterministycznym zabijaniem drzewa procesów (`Kill(entireProcessTree: true)`).
6. **Rozliczalność audytu S-08, S-11 i atomowa podmiana:** Zapewnienie zapisu do tabeli Oracle `PIM_TEST_LOG` dla każdego uploadu (nowy plik oraz nadpisanie/archiwizacja) oraz ochrona przed utratą wersji roboczej w razie błędu zapisu (staging file).
7. **Brak fałszywych danych S-17:** Wyłączenie cichego mocka towarów w `SearchProducts` w środowisku produkcyjnym (`Production`).

---

## 🛠️ 2. Zrealizowane Zadania Backendowe i Szczegóły Implementacji

### 2.1. `QA-BE-3` (S-03): Blokada Obejścia Katalogu ARCHIWUM przez Strumienie NTFS ADS
- **Lokalizacja:** `PIM.Backend/Services/FileSystemService.cs` (`ValidateAndResolvePath`, `EnsureVisibleTo`, `GetDirectoryContents`, `SearchSubdirectories`, `FastSearchDirectory`).
- **Mechanizm obrony:**
  1. W `ValidateAndResolvePath`: Weryfikacja obecności znaku dwukropka (`:`) w ścieżce relatywnej względem `RootPath`. Każda próba przekazania ścieżki z dwukropkiem (np. `\PROD\ARCHIWUM::$INDEX_ALLOCATION\plik.pdf` czy `file.txt:stream`) natychmiast rzuca `ArgumentException("Ścieżka zawiera niedozwolony znak dwukropka (blokada NTFS Alternate Data Streams).")`.
  2. W `EnsureVisibleTo`: Segmenty ścieżki są normalizowane przez usunięcie trailing spaces, kropek oraz ewentualnego odcięcia strumienia po `:` przed weryfikacją słowa `"ARCHIWUM"`. Użytkownik bez roli `admin` otrzymuje `UnauthorizedAccessException` (HTTP 403) dla dowolnej notacji strumieniowej katalogu `ARCHIWUM`.
  3. W filtrach listingu (`GetDirectoryContents`, `SearchSubdirectories`): Zasoby zawierające `:` lub segmenty `ARCHIWUM` są bezwzględnie odfiltrowywane dla użytkownika standardowego.

### 2.2. `QA-BE-2` (S-02): Weryfikacja Punktów Ponownej Analizy (Junction / Reparse Points) w Pośrednich Segmentach Ścieżki
- **Lokalizacja:** `PIM.Backend/Services/FileSystemService.cs` (`ValidateAndResolvePath`).
- **Mechanizm obrony:**
  - Wcześniejsza wersja sprawdzała `ReparsePoint` wyłącznie na końcowym węźle ścieżki.
  - Zaimplementowano sekwencyjne trawersowanie od katalogu `fullRoot` przez każdy pośredni segment ścieżki docelowej.
  - Jeśli jakikolwiek katalog pośredni posiada atrybut `FileAttributes.ReparsePoint`, wywoływane jest `Directory.ResolveLinkTarget(..., returnFinalTarget: true)`.
  - Jeśli rozwiązany cel wyprowadza poza `fullRoot`, żądanie zostaje natychmiast przerwane z wyjątkiem `UnauthorizedAccessException("Odmowa dostępu: Wykryto nieautoryzowany punkt ponownej analizy (ReparsePoint) wyprowadzający poza zasób bazowy.")`.

### 2.3. `QA-BE-9` (Q-08): Naprawa Wyszukiwania w Katalogu Startowym w `SearchSubdirectories`
- **Lokalizacja:** `PIM.Backend/Services/FileSystemService.cs` (`SearchSubdirectories`).
- **Mechanizm obrony:**
  - Wcześniejszy kod przy istnieniu podkatalogów (`subDirs.Count > 0`) przechodził od razu do `Parallel.ForEach`, całkowicie pomijając pliki znajdujące się bezpośrednio w katalogu startowym `currentPath`.
  - Wdrożono wstępne skanowanie `rootInfo.EnumerateFiles(searchPattern)` z weryfikacją dopasowania, limitu `maxResults` oraz kotwicy `canonicalRoot`, zanim uruchomiona zostanie równoległa eksploracja podkatalogów.
  - W rezultacie użytkownik przeszukujący folder towaru otrzymuje zarówno pliki leżące w korzeniu tego folderu, jak i w jego podfolderach.

### 2.4. `QA-BE-4` (S-07): Asynchroniczny Odczyt Strumieni i Timeout dla Skanera Antywirusowego `MpCmdRun`
- **Lokalizacja:** `PIM.Backend/Services/FileUploadService.cs` (`ScanFileWithAntivirus`).
- **Mechanizm obrony:**
  - Wyeliminowano synchroniczny odczyt `proc.StandardOutput.ReadToEnd()` przed `WaitForExit()`, który groził zakleszczeniem (deadlock) na buforach potoków procesu zewnętrznego.
  - Wdrożono asynchroniczne czytanie stdout i stderr za pomocą `proc.StandardOutput.ReadToEndAsync()` oraz `proc.StandardError.ReadToEndAsync()`.
  - Zastosowano sztywny limit czasu `proc.WaitForExit(30000)`. Jeśli proces przekroczy 30 sekund, następuje deterministyczne zabicie drzewa procesów `proc.Kill(entireProcessTree: true)` i zwrócenie bezpiecznego błędu timeoutu.

### 2.5. `QA-BE-6` (S-08, S-11): Kompletna Rejestracja Audytu Uploadu w Oracle i Atomowa Podmiana Plików
- **Lokalizacja:** `PIM.Backend/Services/FileUploadService.cs` (`ProcessFileUpload`).
- **Mechanizm obrony:**
  - **S-11 (Ochrona przed utratą wersji roboczej):** Wgrywany plik z kwarantanny jest najpierw zapisywany do tymczasowego pliku staging w katalogu docelowym (`{guid}.upload.tmp`). Dotychczasowy plik roboczy jest przenoszony do `ARCHIWUM` dopiero po pomyślnym zapisie stagingu. W razie błędu przeniesienia pliku staging do nazwy docelowej następuje automatyczny rollback pliku archiwalnego.
  - **S-08 (Audyt Oracle PIM_TEST_LOG):** Dodano rejestrację audytową dla **każdego** udanego uploadu:
    - Dla nadpisania pliku istniejącego: `LogToOracle(newFilePath, archiveFullPath, currentUser.Nopr)`.
    - Dla nowo utworzonego pliku: `LogToOracle(newFilePath, "NOWY_PLIK", currentUser.Nopr)`.

### 2.6. `QA-BE-7` (S-17): Ograniczenie Mocka Towarów Oracle do Środowiska Development
- **Lokalizacja:** `PIM.Backend/Services/FileSystemService.cs` (`SearchProducts`, konstruktor).
- **Mechanizm obrony:**
  - Wstrzyknięto zależność `IHostEnvironment`.
  - W metodzie `SearchProducts`: jeśli connection string do Oracle jest pusty, nieskonfigurowany lub połączenie z bazą zakończy się błędem, serwer weryfikuje środowisko za pomocą `IsDevelopmentEnvironment()`.
  - W środowisku produkcyjnym (`Production`) serwer **nie zwraca fałszywych produktów testowych**, lecz rejestruje błąd w logach i zwraca pustą listę `new List<ProductSearchResultDto>()`. Mock działa wyłącznie w trybie deweloperskim.

### 2.7. Pozostałe Zweryfikowane Funkcjonalności Backendu (BE-1..8, BE-NAV, BE-PROD)
- **Startup Guards (BE-1):** Blokada startu aplikacji na produkcji z kluczami zawierającymi `DEV-ONLY` lub sekretami krótszymi niż 32 znaki.
- **Global Error Handling (BE-2):** Pierwszy middleware w potoku ASP.NET Core przechwytuje nieobsłużone wyjątki, loguje stack trace na serwerze i zwraca klientowi unikalny 8-znakowy `errorId`.
- **Autoryzacja BFLA (BE-3):** Rola `user` ma zablokowany dostęp do folderu `ARCHIWUM` oraz plików luźnych na poziomie 0 i 1.
- **Partycjonowanie IP Lockout (BE-4):** AuthService mapuje adres klienta z nagłówka `X-PIM-Client-IP`, blokując ataki Account Lockout DoS na użytkowników domenowych.
- **AMSI & Kwarantanna (BE-5):** Wgrywane pliki podlegają skanowaniu pamięciowemu AMSI oraz kwarantannie przed zapisem na udziale.
- **Utwardzone Tokeny JWT (BE-6):** HS256, obowiązkowe claimy `iss="PIM.Backend"`, `aud="PIM.Frontend"`, obowiązkowy `exp`, ważność 60 minut, unieważnianie sesji z priorytetem `NeverRemove`.
- **Maskowanie ścieżek UNC (BE-7):** API nie ujawnia fizycznego prefiksu `\\srvfile\zasoby\...`, zwracając wyłącznie ścieżki relatywne zaczynające się od backslasha.
- **Utwardzenie IIS web.config (BE-8):** `allowUnlisted="false"` dla metod HTTP (tylko GET, HEAD, POST), blokada `.pdb` i `.map`, usunięcie nagłówków `Server` i `X-Powered-By`, restrykcja `ipSecurity`.
- **Wiązanie parametrów Oracle (BE-ORACLE-BIND-1):** `BindByName = true` dla wszystkich OracleCommand, jawne typowanie parametrów `OracleDbType`, eliminacja błędu `ORA-01008`.
- **Niezawodna nawigacja ParentPath i ProducerPath (BE-NAV-PARENT-1, BE-PROD-PRODUCERPATH-1):** Gwarancja zwracania poprawnej ścieżki nadrzędnej dla nieistniejących lub pustych katalogów, zapobiegając uwięzieniu użytkownika w drzewie folderów.

---

## 📁 3. Wykaz Zmodyfikowanych i Utworzonych Plików

| Plik | Status | Opis zmian |
| :--- | :--- | :--- |
| `PIM.Backend/Services/FileSystemService.cs` | Zmodyfikowany | Wdrożenie blokady ADS (S-03, `:` check), weryfikacja pośrednich ReparsePoints (S-02), przeszukiwanie plików w katalogu startowym (Q-08), wstrzyknięcie `IHostEnvironment` i bramka produkcyjna w `SearchProducts` (S-17). |
| `PIM.Backend/Services/FileUploadService.cs` | Zmodyfikowany | Asynchroniczny odczyt stdout/stderr i 30s timeout w skanerze Defender (S-07), atomowa podmiana plików ze staging (S-11), pełna rejestracja audytu w Oracle `PIM_TEST_LOG` (S-08). |
| `PIM.Backend/Program.cs` | Zweryfikowany | Startup guards, global exception handler z `errorId`, stałoczasowa autoryzacja `X-API-Key`, obsługa `X-PIM-Client-IP`, endpointy `/api/fs/*`. |
| `PIM.Backend/Services/AuthService.cs` | Zweryfikowany | Tokeny JWT 60m HS256, lockout DoS per (IP, login), stałoczasowa weryfikacja sygnatury, odizolowany cache bezpieczeństwa. |
| `PIM.Backend/Services/AmsiScanner.cs` | Zweryfikowany | Integracja P/Invoke z `Amsi.dll` (`AmsiScanBuffer`) dla buforów pamięciowych przed zapisem na dysk. |
| `PIM.Backend/Services/OracleConnectionFactory.cs` | Zweryfikowany | Fabryka połączeń ODP.NET z obsługą zmiennych środowiskowych i fail-closed. |
| `PIM.Backend/Models/FileSystemModels.cs` | Zweryfikowany | Modele DTO: `ProductSearchResultDto` (z polem `ProducerPath`), `DirectoryListResult`, `FileItemDto`. |
| `PIM.Backend/web.config` | Zweryfikowany | Hosting `inprocess`, `removeServerHeader="true"`, reguły `requestFiltering`, filtry rozszerzeń, reguły `ipSecurity`. |
| `PIM.sln` | Zweryfikowany | Rozwiązanie integrujące 4 projekty (`PIM.Backend`, `PIM.Frontend`, `BackendTests`, `FrontendTests`). |
| `tests/BackendTests/Program.cs` | Zmodyfikowany | Rozbudowa zestawu testów o testy behawioralne dla: S-03 (ADS), S-02 (pośrednie Junction), Q-08 (pliki w katalogu startowym), S-07 (MpCmdRun async/timeout), S-08/S-11 (audyt Oracle i staging), S-17 (Oracle mock). Łącznie **144 testy**. |
| `specs/tasks.json` | Zaktualizowany | Aktualizacja statusów zadań backendowych na `Completed`. |
| `specs/TODO_AGENTS.md` | Zaktualizowany | Odznaczenie ukończonych zadań backendowych i raport postępu sprintu v2.7.0. |
| `specs/backend_report.md` | Utworzony | Niniejszy całościowy raport realizacji prac backendowych. |

---

## 🧪 4. Status Testów i Weryfikacja

### 4.1. Wynik Kompilacji
```powershell
dotnet build PIM.sln
```
- **Projekty:** `PIM.Frontend`, `PIM.Backend`, `FrontendTests`, `BackendTests`
- **Wynik:** Kompilacja powiodła się. **0 błędów, 0 ostrzeżeń.**

### 4.2. Wynik Testów Backendowych (`BackendTests`)
```powershell
dotnet run --project tests/BackendTests/BackendTests.csproj
```
- **Łączna liczba asercji:** **144**
- **Testy zakończone sukcesem:** **144 (100% PASS)**
- **Błędy:** **0**

Szczegółowy wykaz zestawów testowych w `BackendTests`:
1. `[BE-1] Startup Guards i wykluczenia publikacji` — 5 testów PASS
2. `[BE-2] Global Exception Handler i eliminacja wycieków ex.Message` — 4 testy PASS
3. `[BE-3] Serwerowa autoryzacja zasobów i ochrona BFLA` — 8 testów PASS
4. `[BE-4] Ochrona przed Account Lockout DoS` — 5 testów PASS
5. `[BE-5] Kwarantanna i skan antywirusowy (Defender / AMSI)` — 7 testów PASS
6. `[BE-6] Utwardzenie tokenów JWT (HS256, typ, iss, aud, exp mandatory, 60m)` — 11 testów PASS
7. `[BE-7] Eliminacja wycieków pełnych ścieżek fizycznych UNC` — 2 testy PASS
8. `[BE-8] Weryfikacja utwardzenia IIS web.config` — 10 testów PASS
9. `[BE-RAW-1] Obsługa błędów, unikalny errorId i logowanie w /api/fs/raw` — 6 testów PASS
10. `[BE-RAW-NONASCII-1] Kodowanie znaków diakrytycznych w nagłówku Content-Disposition` — 2 testy PASS
11. `[BE-SEARCH-1] Ochrona przed Path Traversal w parametrze wyszukiwania` — 1 test PASS
12. `[BE-CACHE-1] Dedykowana pamięć podręczna bezpieczeństwa (S-04)` — 4 testy PASS
13. `[BE-ROLE-1] Weryfikacja niezmienności ról użytkownika w ramach sesji` — 4 testy PASS
14. `[BE-SEARCH-OPT-1] Szybkie wyszukiwanie towarów i bezpośredni skok SMB` — 7 testów PASS
15. `[BE-SEARCH-CACHE-1] Buforowanie pamięciowe RAM dla wyszukiwarki towarów` — 5 testów PASS
16. `[BE-SEARCH-LIMIT-1] Kontrola limitów rekordów wyszukiwania SMB i Oracle` — 14 testów PASS
17. `[BE-ORACLE-BIND-1, BE-ORACLE-MOCK-FAILSAFE-1] Wiązanie parametrów Oracle` — 9 testów PASS
18. `[BE-NAV-PARENT-1, BE-PROD-PRODUCERPATH-1] Gwarancja nawigacji ParentPath i ProducerPath` — 11 testów PASS
19. `[QA-BE-3 / S-03] Blokada NTFS Alternate Data Streams (::$INDEX_ALLOCATION, :)` — 5 testów PASS
20. `[QA-BE-2 / S-02] Weryfikacja punktów ponownej analizy (Junction/Symlink) w segmentach pośrednich` — 1 test PASS (behawioralny na rzeczywistym junction)
21. `[QA-BE-9 / Q-08] Wyszukiwanie plików w katalogu startowym (SearchSubdirectories)` — 3 testy PASS
22. `[QA-BE-4 / S-07] Asynchroniczny odczyt strumieni i timeout dla MpCmdRun` — 3 testy PASS
23. `[QA-BE-6 / S-08, S-11] Kompletna rejestracja audytu uploadu w Oracle PIM_TEST_LOG` — 3 testy PASS
24. `[QA-BE-7 / S-17] Ograniczenie mocka towarów Oracle wyłącznie do Development` — 2 testy PASS

### 4.3. Wynik Testów Frontendowych (`FrontendTests`)
```powershell
dotnet run --project tests/FrontendTests/FrontendTests.csproj
```
- **Wynik:** **176/176 PASS**, 0 failed.

---

## 🚀 5. Instrukcja Uruchomienia i Weryfikacji

### Krok 1: Weryfikacja kompilacji całej solucji
```powershell
cd C:\Gemini\PIM
dotnet build PIM.sln
```
Oczekiwany rezultat: `Kompilacja powiodła się. Ostrzeżenia: 0, Liczba błędów: 0`.

### Krok 2: Uruchomienie zestawu testów backendowych
```powershell
dotnet run --project tests/BackendTests/BackendTests.csproj
```
Oczekiwany rezultat: `WYNIK TESTÓW: WSZYSTKIE TESTY ZAKOŃCZONE SUKCESEM (144 passed, 0 failed)`.

### Krok 3: Uruchomienie zestawu testów frontendowych
```powershell
dotnet run --project tests/FrontendTests/FrontendTests.csproj
```
Oczekiwany rezultat: `WYNIK TESTÓW: WSZYSTKIE TESTY ZAKOŃCZONE SUKCESEM (176 passed, 0 failed)`.

### Krok 4: Uruchomienie środowiska developerskiego (Kestrel)
1. **Uruchomienie serwera Backend:**
   ```powershell
   cd C:\Gemini\PIM\PIM.Backend
   dotnet run --environment Development
   ```
   Backend nasłuchuje pod adresem: `http://localhost:50086`.

2. **Uruchomienie bramy Frontend:**
   ```powershell
   cd C:\Gemini\PIM\PIM.Frontend
   dotnet run --environment Development
   ```
   Frontend nasłuchuje pod adresem: `http://localhost:50085`.

3. **Otwarcie aplikacji w przeglądarce:**
   - Adres: `http://localhost:50085`
   - Logowanie kontem testowym: `admin` / `admin` (lub `user` / `user`).
   - Szybkie wyszukiwanie Oracle ERP: naciśnij klawisz `/`, wpisz frazę (np. `kabel`), naciśnij `Enter` lub strzałkę w dół.
   - Wyszukiwanie plików SMB: pole tekstowe po prawej stronie, checkbox `[x] W podfolderach`.
   - Nawigacja: przycisk `[⌂ Główny]` (`#btn-home`) powraca do korzenia, przycisk `[↑ W górę]` (`#btn-up`) cofa o jeden poziom logiczny.

---
**Podsumowanie Końcowe:**
Backend systemu PIM (`PIM.Backend`) został w pełni ustabilizowany, zabezpieczony i przetestowany. Wszystkie zadania przypisane do roli Senior Backend Engineera zostały zrealizowane zgodnie ze specyfikacją architektoniczną oraz wymaganiami audytu bezpieczeństwa. Kod źródłowy jest w pełni gotowy do przekazania do re-audytu QA (`QA-AUD-9`).
