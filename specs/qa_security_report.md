# 🛡️ Raport QA-AUD: audyt bezpieczeństwa i jakości PIM (rewizja `d9a9421`)

**Nie zapisałem raportu do `specs/qa_security_report.md` ani `specs/TODO_AGENTS.md`, bo nie dostałem zgody na zapis.** Poniżej jest jego pełna treść. Jeśli zezwolisz na zapis do `specs/`, zapiszę oba pliki. Kodu projektu nie zmieniałem.

**Czego nie sprawdziłem:**
- Nie uruchomiłem `dotnet build PIM.sln` ani testów (brak zgody), więc kompilacja nie jest potwierdzona.
- Nie uruchomiłem PoC dla S-01 (brak zgody na zapis poza repo), dlatego S-01 oznaczam jako **prawdopodobne**.
- Nie testowałem działającej instancji, IIS, udziału ani bazy Oracle.

## 📊 Wynik

| Obszar | Ocena |
|---|---|
| **Bezpieczeństwo ogółem** | **6.5 / 10** |
| Sesja (JWT, cookie, CSRF) | 8 / 10 |
| Dostęp do plików (traversal, BFLA) | 5 / 10 |
| **Gotowość do wydania (QA)** | **4 / 10: nie gotowe** |

Model sesji, CSP i sanityzacja HTML są zrobione dobrze. Wydanie blokują jednak dwie regresje, które wprowadziły same poprawki bezpieczeństwa (Q-01, Q-02), oraz prawdopodobny path traversal w wyszukiwarce (S-01). Obecne testy żadnego z tych problemów nie wykrywają.

## 🔍 Znaleziska

| ID | Krytyczność | Problem | Lokalizacja |
|---|---|---|---|
| **S-01** | 🟠 Wysoki | `query` trafia do wzorca `*{query}*`. .NET przenosi część katalogową wzorca do ścieżki i redukuje `..`, więc `query=\..\..\..\..\` wylistowuje pliki **poza `RootPath`** z pominięciem `ValidateAndResolvePath`. Dla takich plików odpowiedź zawiera pełne ścieżki UNC (obchodzi BE-7) | `FileSystemService.cs:424-445, 352` |
| **Q-01** | 🟠 Blokuje wydanie | BE-7 usunął `rootPath` z `/version`, więc `rootPath=''`, a `getItemDepth()` zawsze zwraca 0. **Przycisk „Wgraj plik” nigdy się nie pokazuje**, `folderDepth` jest zawsze 0 (nazewnictwo `{kod}_{typ}` nie działa), znaczek „Plik producenta” jest przy każdym pliku | `app.js:15, 480, 681-690, 125` |
| **Q-02** | 🟠 Blokuje wydanie | Podgląd PDF ładuje `blob:` do `<iframe>`, a CSP nie ma `frame-src`. Obowiązuje wtedy `default-src 'self'`, które nie obejmuje `blob:`, więc **podgląd PDF jest zablokowany** | `Frontend/Program.cs:130-141`, `app.js:1103` |
| S-02 | 🟡 Średni | F-17 nie jest domknięte: `ResolveLinkTarget` sprawdza tylko ostatni segment. Junction w środku ścieżki (`ROOT\X(→C:\)\win.ini`) przechodzi kontrolę granicy | `FileSystemService.cs:90-116` |
| S-03 | 🟡 Średni | Blokada ARCHIWUM to czarna lista nazw. Prawdopodobne obejście przez `ARCHIWUM::$INDEX_ALLOCATION` albo dowiązanie o innej nazwie | `FileSystemService.cs:152-158` |
| S-04 | 🟡 Średni | Unieważnienia tokenów i liczniki blokad leżą w tym samym `IMemoryCache` (limit 2000 wpisów) co cache `ls`/`search`. Zalanie cache unikalnymi wyszukiwaniami usuwa te wpisy: **wylogowany token znów działa**, a blokada logowania przestaje działać | `Program.cs:18`, `AuthService.cs:212, 270` |
| S-05 | 🟡 Średni | Blokada liczona per (IP, login), bez limitu per konto. Otwiera to brute-force z wielu IP i password spraying | `AuthService.cs:289-290` |
| S-06 | 🟡 Średni | ARCH-3 nie jest wymuszone w kodzie: Gateway akceptuje `http://` jako adres backendu w produkcji i ma fallback na `http://localhost` | `Frontend/Program.cs:30, 96-103, 200` |
| S-07 | 🟡 Średni | `ReadToEnd()` przed `WaitForExit(30000)` sprawia, że timeout nie działa. Grozi zakleszczenie na stderr, a zawieszony proces skanera nie jest zabijany | `FileUploadService.cs:195-199` |
| S-08 | 🟡 Średni | Audyt w Oracle zapisuje się tylko przy przeniesieniu do ARCHIWUM; nowe uploady nie są audytowane. Błąd zapisu audytu jest tylko logowany, a operacja kończy się sukcesem | `FileUploadService.cs:410, 633-667` |
| Q-03 | 🟡 Średni | W `ipSecurity` adres IP bramy jest zakomentowany, więc w układzie 2-maszynowym każde żądanie dostanie 403. Sekcja jest domyślnie zablokowana w IIS, co daje 500.19 | `Backend/web.config:28-35` |
| Q-04 | 🟡 Średni | Testy frontendu tylko sprawdzają, czy w kodzie są określone ciągi znaków (`jsContent.Contains(...)`), a nie jak kod działa. Dlatego nie wykryły Q-01 ani Q-02 | `tests/FrontendTests/Program.cs` |
| S-09 | 🔵 Niski | Każdy błąd AMSI jest traktowany jak „czysty plik”; plik jest też podwójnie wczytywany i podwójnie skanowany | `AmsiScanner.cs:52-79` |
| S-10 | 🔵 Niski | `folderDepth` i `fileType` pochodzą od klienta, a `fileType` nie jest sprawdzany względem słownika SLZ | `Program.cs:226`, `FileUploadService.cs:354` |
| S-11 | 🔵 Niski | Stary plik trafia do ARCHIWUM, zanim zapisze się nowy. Jeśli zapis się nie uda, w katalogu nie zostaje żadna wersja | `FileUploadService.cs:383-418` |
| S-12 | 🔵 Niski | `FormatRelativePath` porównuje prefiks bez separatora i dla ścieżek spoza root zwraca pełną ścieżkę UNC | `FileSystemService.cs:181, 189` |
| S-13 | 🔵 Niski | HSTS jest wysyłany dwa razy (`UseHsts()` i ręczny `Append`) | `Frontend/Program.cs:118, 129` |
| S-14 | 🔵 Niski | Stare sekrety są w historii git (`d14048b`) i jawnie przytoczone w `SECURITY_TODO.md:40-41`. Trzeba potwierdzić, że zostały zrotowane | — |
| S-15/16 | 🔵 Niski | Gateway przekazuje backendowi wszystkie nagłówki klienta, a odpowiedzi API nie mają `Cache-Control: no-store` | `Frontend/Program.cs:220-229` |
| Q-05/06 | 🔵 Niski | `/raw` ma `catch {}` bez logowania; `/search` nie ma anulowania ani timeoutu przy przeszukiwaniu po SMB | `Program.cs:437`, `FileSystemService.cs:448-490` |

**PoC dla S-01 (do uruchomienia przez Backend Deva w osobnym projekcie):**
```csharp
var dir = new DirectoryInfo(@"<ROOT>\Prod\Towar");
foreach (var f in dir.EnumerateFileSystemInfos(@"*\..\..\..\..\SECRET\*",
         new EnumerationOptions { IgnoreInaccessible = true }))
    Console.WriteLine(f.FullName);   // podatność = wypisanie plików spoza <ROOT>
```

## ✅ Weryfikacja BE/FE

- **Potwierdzone:** BE-1, BE-2, BE-6, FE-1 … FE-6, FE-8.
- **Częściowo:** BE-3 (S-01, S-03), BE-4 (S-04, S-05), BE-5 (S-07, S-09, S-11), BE-7 (wywołało Q-01), BE-8 (Q-03), FE-7 (Q-02).
- **Niezrealizowane w kodzie:** ARCH-3 (S-06).

**Do zachowania:** wszystkie zapytania SQL są parametryzowane (brak SQLi). Klucze, sygnatury i hashe są porównywane w stałym czasie. Ciasteczko `__Host-pim` ma flagi `HttpOnly`, `Secure` i `SameSite=Strict`, a token jest wycinany z odpowiedzi JSON. CSRF jest wymuszany na bramie. `/raw` ma allowlistę typów oraz `nosniff` i CSP `sandbox`. Upload sprawdza magic bytes i zapisuje przez `CreateNew`. Biblioteki są lokalne i aktualne (DOMPurify 3.2.4, SheetJS 0.20.3, Prism 1.30.0).

## 🛠️ Zadania naprawcze (TO DO)

### 🎨 Frontend Developer
- **QA-FE-1 (Q-01, blokujące):** liczyć głębokość bezpośrednio ze ścieżki względnej i usunąć `rootPath`:
  ```javascript
  function getItemDepth(p) { return p ? p.split(/[\\/]+/).filter(Boolean).length : 0; }
  function getRelativePathFromRoot(p) { return p || '\\'; }
  ```
- **QA-FE-2 (Q-02, blokujące):** dodać do CSP `"frame-src 'self' blob:; worker-src 'self' blob:; "` i jawnie wymusić typ bloba: `new Blob([await res.arrayBuffer()], { type: 'application/pdf' })`.
- **QA-FE-3 (S-06):** w produkcji odrzucać przy starcie `BaseUrl` inny niż HTTPS (`Uri.TryCreate(...) && Scheme == https`), usunąć fallbacki `http://localhost`.
- **QA-FE-4 … 6:** jeden HSTS przez `AddHsts(...)`; allowlista nagłówków przekazywanych przez Gateway (bez hop-by-hop); `Cache-Control: no-store` na `/api/fs/*`.

### ⚙️ Backend Developer
- **QA-BE-1 (S-01, blokujące):** odrzucać `query` zawierające `\ / : \0`, `..` lub znaki niedozwolone w nazwie pliku i zwracać 400. Dodatkowo w `FastSearchDirectory` pomijać każdy wynik spoza `root + "\"`.
- **QA-BE-2 (S-02):** przejść ścieżkę segment po segmencie od root i odrzucać każdy `ReparsePoint` (403). Usunąć `catch {}`, które przy błędzie przepuszcza ścieżkę.
- **QA-BE-3 (S-03):** odrzucać `:` w ścieżkach względnych dla wszystkich ról; segmenty porównywać po `TrimEnd('.', ' ')`.
- **QA-BE-4 (S-04):** osobny `IMemoryCache` bez limitu (keyed service `"security"`) na stan bezpieczeństwa, wpisy unieważnień z `Priority = NeverRemove`.
- **QA-BE-5 (S-05):** dodatkowy licznik per konto (`acct_{LOGIN}`, np. 20 prób w 15 min) z `LogWarning` przy przekroczeniu.
- **QA-BE-6 (S-07):** czytać stdout i stderr asynchronicznie (`ReadToEndAsync`), wołać `WaitForExit(TimeSpan)`, przy timeoucie `Kill(entireProcessTree: true)` i odrzucić plik.
- **QA-BE-7 (S-08, S-11):** audytować każdy upload; jeśli zapis audytu się nie powiedzie, operacja modyfikująca kończy się błędem. Podmiana pliku: zapis do `.partial`, archiwizacja starej wersji, potem `File.Move`, z rollbackiem przy błędzie.
- **QA-BE-8 … 11:** AMSI zwraca trzy stany (`Clean`, `Detected`, `Unavailable`) i skanuje raz; głębokość liczona na serwerze plus walidacja `fileType` względem SLZ; `FormatRelativePath` z kotwicą separatora, który nigdy nie zwraca UNC; logowanie z `errorId` w `/raw`; `CancellationToken` z timeoutem 15 s w `/search`.

### 🏛️ Architekt
- **QA-ARCH-1 (S-06):** HTTPS (z docelowym mTLS) na odcinku brama → backend oraz `sslFlags="Ssl"` w backendzie.
- **QA-ARCH-2 (S-08):** decyzja o polityce audytu (rekomendacja: fail-closed) i kolumny `OPERATION` oraz IP w tabeli audytu.
- **QA-ARCH-3 (Q-03, blokujące):** `Install-WindowsFeature Web-IP-Security`, odblokować sekcję `ipSecurity`, wpisać IP Maszyny 1, dodać to do instrukcji wdrożenia.
- **QA-ARCH-4 (S-14):** pisemne potwierdzenie rotacji sekretów, zamaskowanie ich w `SECURITY_TODO.md`, `git filter-repo`.

### 🧪 Wszyscy
- **QA-ALL-1 (Q-04):** testy oparte na `WebApplicationFactory` dla S-01, S-02, S-04, S-07 oraz Gateway (cookie, CSRF 403, nagłówek CSP). Testy E2E w Playwright dla uploadu i podglądu PDF. Build i testy w CI przy każdym PR.

**Kolejność:**
1. Przed wydaniem: QA-FE-1, QA-FE-2, QA-BE-1, QA-ARCH-3, QA-ARCH-4.
2. Bieżący sprint: QA-BE-2 … 7, QA-FE-3, QA-ARCH-1, QA-ARCH-2, QA-ALL-1.
3. Później: reszta zadań.

Po poprawkach potrzebny jest ponowny audyt S-01, S-02, S-03, Q-01 i Q-02, razem z buildem i testami.

W `specs/TODO_AGENTS.md` wiersz **QA-AUD** powinien dostać status `[x] Zrealizowane (raport: specs/qa_security_report.md)`, a do macierzy trzeba dopisać zadania QA-* wymienione powyżej.