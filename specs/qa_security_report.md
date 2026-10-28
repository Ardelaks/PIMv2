# 🛡️ Raport QA-AUD-8: audyt bezpieczeństwa i jakości PIM (rewizja `e49eba6`)

> **Data:** 2026-10-27 · **Audytor:** Claude Code QA (tryb READ-ONLY dla kodu) · **Poprzedni audyt:** QA-AUD (rewizja `d9a9421`)
> **Zakres:** `PIM.Backend`, `PIM.Frontend` (Gateway + SPA), `web.config`, `appsettings*.json`, `tests/*`, status `SECURITY_TODO.md` i `PRODUCTION_READINESS_TODO.md`, zakres QA-AUD-7 (sprint v2.6.0).

**Jak prowadzono audyt:**
- Przeczytano w całości cały kod serwerowy (`Program.cs` ×2, `AuthService`, `FileSystemService`, `FileUploadService`, `AmsiScanner`, `OracleConnectionFactory`), konfigurację oraz istotne fragmenty `app.js` / `index.html`.
- Oba zestawy testów zbudowano i uruchomiono z `--artifacts-path` w `%TEMP%`, więc w katalogach kodu nie powstały żadne `bin/obj`.
- Hipotezy S-02, S-03 i Q-08 sprawdzono PoC-ami na skompilowanym `PIM.Backend.dll`. PoC działały w izolowanym katalogu `%TEMP%` (lokalny NTFS), który potem usunięto.
- **Czego nie sprawdzono:** działającej instancji pod IIS, udziału `\\srvfile` (SMB), bazy Oracle ani przeglądarki (E2E).

---

## 📊 Wynik ogólny

| Obszar | Ocena | Zmiana vs `d9a9421` |
|---|---|---|
| **Bezpieczeństwo ogółem** | **6.5 / 10** | = (4 poprawki, ale S-03 potwierdzony i podniesiony do 🟠) |
| Sesja (JWT, cookie, CSRF) | 8.5 / 10 | ↑ (osobny cache bezpieczeństwa, S-04) |
| Dostęp do plików (traversal, BFLA) | 5 / 10 | = (S-01 naprawiony; S-02 i S-03 potwierdzone PoC) |
| Upload / AV | 6.5 / 10 | = |
| Nagłówki HTTP / CSP | 8.5 / 10 | ↑ (`frame-src`, `worker-src`) |
| **Gotowość do wydania (QA)** | **4.5 / 10: NIE GOTOWE** | ↑ (Q-01, Q-02 naprawione; nowy bloker Q-07) |

**Podsumowanie:**
- Tę rewizję zamknięto cztery znaleziska poprzedniego audytu: S-01 (path traversal w wyszukiwarce), Q-01 (upload nieosiągalny w UI), Q-02 (zablokowany podgląd PDF) i S-04 (współdzielony cache bezpieczeństwa).
- **Wydanie wciąż blokują dwa problemy:**
  1. **S-03 (🟠, potwierdzony PoC):** użytkownik bez roli admin czyta i listuje zawartość `ARCHIWUM`, podając ścieżkę `ARCHIWUM::$INDEX_ALLOCATION`.
  2. **Q-07 (🟠, nowy):** po zaostrzeniu walidacji `BackendApi:BaseUrl` Frontend nie wystartuje w trybie `Production` z konfiguracją z repozytorium i z instrukcji IIS (HTTP 500.30).
- Wszystkie testy przechodzą (**303/303**), ale nie wykrywają żadnego z powyższych problemów: 151 ze 177 asercji frontendu tylko sprawdza, czy w kodzie źródłowym są określone ciągi znaków.

---

## 🔍 Znaleziska — rewizja `e49eba6`

### Otwarte

| ID | Krytyczność | Problem | Lokalizacja | Weryfikacja |
|---|---|---|---|---|
| **S-03** | 🟠 Wysoki | Obejście BFLA dla `ARCHIWUM` przez strumień NTFS `::$INDEX_ALLOCATION` | `PIM.Backend/Services/FileSystemService.cs:60-133, 141-159, 312-321` | ✅ PoC |
| **Q-07** | 🟠 Wysoki (bloker) | Frontend nie startuje w `Production`: walidacja wymaga HTTPS, a `appsettings.json` i instrukcja IIS dają `http://localhost:50086` | `PIM.Frontend/Program.cs:108-117`, `PIM.Frontend/appsettings.json:10`, `IIS_DEPLOYMENT_GUIDE.md` | Analiza statyczna |
| **S-02** | 🟡 Średni | Junction/symlink w **pośrednim** segmencie ścieżki wyprowadza poza `RootPath` (F-17 niedomknięte) | `PIM.Backend/Services/FileSystemService.cs:90-115` | ✅ PoC |
| **Q-08** | 🟡 Średni | `/search` pomija pliki leżące bezpośrednio w katalogu startowym, jeśli ma on podkatalogi | `PIM.Backend/Services/FileSystemService.cs:494-534` | ✅ PoC |
| S-05 | 🟡 Średni | Blokada logowania liczona per (IP, login), brak limitu per konto (brute-force rozproszony, password spraying) | `PIM.Backend/Services/AuthService.cs:294` | Statyczna |
| S-07 | 🟡 Średni | `ReadToEnd()` przed `WaitForExit(30000)`: timeout nie działa, możliwe zakleszczenie na stderr, wiszący skaner nie jest zabijany | `PIM.Backend/Services/FileUploadService.cs:197-199` | Statyczna |
| S-08 | 🟡 Średni | Audyt w Oracle tylko przy nadpisaniu (archiwizacji). Nowe uploady nie są audytowane, a błąd audytu tylko się loguje | `PIM.Backend/Services/FileUploadService.cs:412, 415-427, 635-669` | Statyczna |
| S-17 | 🟡 Średni | `SearchProducts` w **każdym** środowisku przechodzi na mock (fałszywy „Towar Testowy”), gdy brak connection stringa. Brak bramki `IsDevelopment` | `PIM.Backend/Services/FileSystemService.cs:612-615, 800-812` | Statyczna |
| S-18 | 🟡 Średni | Biała lista uploadu dopuszcza `.doc` i `.xls` (OLE), które mogą zawierać makra VBA, wbrew komentarzowi „bez formatów makro” | `PIM.Backend/Services/FileUploadService.cs:26-32, 579-582` | Statyczna |
| Q-03 | 🟡 Średni | `ipSecurity`: IP bramy zakomentowane (403 w układzie 2-maszynowym); sekcja domyślnie zablokowana w IIS (500.19) | `PIM.Backend/web.config:28-35` | Statyczna |
| Q-04 | 🟡 Średni | Testy FE są w 85% „grepem” po źródle (151/177). Brak testów behawioralnych bramy (cookie, CSRF 403, 429) | `tests/FrontendTests/Program.cs` | Pomiar |
| Q-06 | 🟡 Średni | `/search` bez `CancellationToken` i bez timeoutu; równoległe przeszukiwanie SMB (8 wątków, głębokość 10). HttpClient bramy ma timeout 10 min | `FileSystemService.cs:496-529`, `PIM.Frontend/Program.cs:41` | Statyczna |
| S-09 | 🔵 Niski | Błąd AMSI (`AmsiInitialize`/`AmsiScanBuffer` ≠ 0, wyjątek) = „czysto” (fail-open); plik wczytywany i skanowany dwukrotnie | `AmsiScanner.cs:52-56, 60-64, 75-79`, `FileUploadService.cs:160-163, 315-318` | Statyczna |
| S-10 | 🔵 Niski | `folderDepth` i `fileType` pochodzą od klienta; `fileType` nie jest weryfikowany względem słownika SLZ | `PIM.Backend/Program.cs:232-234`, `FileUploadService.cs:356-362` | Statyczna |
| S-11 | 🔵 Niski | Stara wersja trafia do `ARCHIWUM`, zanim zapisze się nowa. Jeśli zapis się nie uda, w katalogu nie zostaje żadna wersja | `FileUploadService.cs:385-420` | Statyczna |
| S-12 | 🔵 Niski | `FormatRelativePath` porównuje prefiks bez separatora, a dla ścieżek spoza root zwraca pełną ścieżkę (UNC). `ResolveProductFolderPath` nie odrzuca rootowanej nazwy producenta (np. `C:`) z ERP | `FileSystemService.cs:182, 190, 710-719` | Statyczna |
| S-13 | 🔵 Niski | HSTS wysyłany podwójnie (`UseHsts()` + ręczny `Append`) | `PIM.Frontend/Program.cs:136, 147` | Statyczna |
| S-14 | 🔵 Niski | Stare sekrety jawnie w `SECURITY_TODO.md:40-41` i w historii git; brak potwierdzenia rotacji | `SECURITY_TODO.md:38-41` | Statyczna |
| S-15 | 🔵 Niski | Brama przekazuje backendowi wszystkie nagłówki klienta i kopiuje wszystkie nagłówki odpowiedzi (w tym `Server`, `Connection`, `Keep-Alive`) | `PIM.Frontend/Program.cs:248-259, 355-362` | Statyczna |
| S-19 | 🔵 Niski | Dedykowany `securityCache` bez `SizeLimit`; wpisy `login_attempts_*` mają `NeverRemove`, więc losowe loginy powiększają pamięć (łagodzi to limit 3/min/IP) | `PIM.Backend/Program.cs:28`, `AuthService.cs:270-279` | Statyczna |
| S-21 | 🔵 Niski | `/sha256` liczy synchronicznie do 100 MB na żądanie (dowolny user). Podgląd wideo/audio/PDF pobiera **cały** plik do bloba w pamięci przeglądarki, bez limitu rozmiaru | `PIM.Backend/Program.cs:401-425`, `FileSystemService.cs:1031-1050`, `app.js:1339-1392` | Statyczna |
| S-22 | 🔵 Niski | Wyścig w podglądzie: brak `AbortController`, więc spóźniona odpowiedź może wyrenderować podgląd poprzednio zaznaczonego pliku | `PIM.Frontend/wwwroot/js/app.js:1263-1298` | Statyczna |
| S-23 | 🔵 Niski | Rola w JWT obowiązuje przez 60 min po odebraniu jej w `RLP`; brak serwerowej rewalidacji sesji | `AuthService.cs:65, 172-177` | Statyczna |
| S-25 | 🔵 Niski | `AllowedHosts: "*"` we wszystkich `appsettings*.json` (F-15 w `SECURITY_TODO` oznaczone jako `[x]`) | `PIM.Backend/appsettings.json:8`, `PIM.Frontend/appsettings.json:8` | Statyczna |
| S-26 | 🔵 Niski | Artefakty legacy: śledzony `Properties/launchSettings.json` (bind `0.0.0.0`), lokalny `bin/Debug/net9.0/PIM.dll` | `/Properties/launchSettings.json`, `/bin` | Statyczna |
| S-27 | 🔵 Niski | CSP: `style-src 'unsafe-inline'`; brak `Permissions-Policy` i `Cross-Origin-Opener-Policy`; Kestrel bez `AddServerHeader = false` (nagłówek `Server: Kestrel` poza IIS) | `PIM.Frontend/Program.cs:93-96, 141-163` | Statyczna |
| S-28 | 🔵 Niski | Znaki `%` i `_` w `q` nie są escapowane w `LIKE`, więc fraza `__` dopasowuje wszystko (pełny skan `TWR`) | `FileSystemService.cs:622-624` | Statyczna |

### ✅ Zamknięte w tej rewizji (zweryfikowane)

| ID | Problem z poprzedniego audytu | Dowód naprawy |
|---|---|---|
| S-01 | Path traversal przez `query` w `/search` | Walidacja `\ / : .. \0` i znaków niedozwolonych w nazwie: `Program.cs:320-327`, `FileSystemService.cs:457-461`; kotwica `canonicalRoot` w `FastSearchDirectory` (`:353-382`) |
| Q-01 | `getItemDepth()` zawsze 0, przycisk uploadu niewidoczny | `app.js:903-910` liczy głębokość ze ścieżki względnej |
| Q-02 | PDF `blob:` blokowany przez CSP | `frame-src 'self' blob:` (`PIM.Frontend/Program.cs:155`), `Blob` z typem `application/pdf` (`app.js:1385-1392`) |
| S-04 | Unieważnienia JWT w współdzielonym, wymiatanym cache | Osobna instancja `MemoryCache` (`Program.cs:28`), `Priority = NeverRemove` (`AuthService.cs:218`). Pozostałość: S-19 |
| S-16 | Brak `Cache-Control: no-store` na API | Brama dodaje `no-store` domyślnie (`PIM.Frontend/Program.cs:365-368`) |
| Q-05 | `catch {}` bez logowania w `/raw` | `Program.cs:494-499` loguje z `errorId` |
| S-06 | Brak wymuszenia HTTPS brama→backend | ⚠️ **Częściowo:** walidacja istnieje, ale wywołała Q-07; martwy fallback `http://localhost` w handlerze (`PIM.Frontend/Program.cs:221-228`) |

---

## 🔬 Szczegóły znalezisk o wysokim i średnim priorytecie

### 🟠 S-03: obejście BFLA dla `ARCHIWUM` przez `::$INDEX_ALLOCATION` (CWE-863, CWE-22)

**Mechanizm:**
- `EnsureVisibleTo` (`FileSystemService.cs:153-159`) porównuje każdy segment ścieżki z literałem `ARCHIWUM` i odrzuca segmenty z `~`.
- `ValidateAndResolvePath` nie odrzuca jednak dwukropka. Segment `ARCHIWUM::$INDEX_ALLOCATION` nie równa się `ARCHIWUM`, ale NTFS otwiera go jako ten sam katalog (`$INDEX_ALLOCATION` to domyślny strumień katalogu).
- Filtr listingu (`:312-321`) ma ten sam defekt.

**PoC** (rola `user`, skompilowany `PIM.Backend.dll`, lokalny NTFS):
```
[BLOCKED] baseline:              \PROD\ARCHIWUM\1001_TOWAR\tajne.txt               -> UnauthorizedAccessException
[BYPASS]  ADS $INDEX_ALLOCATION: \PROD\ARCHIWUM::$INDEX_ALLOCATION\1001_TOWAR\tajne.txt -> SEKRET-ARCHIWUM
[BYPASS]  ls ADS:                GetDirectoryContents(...) -> 1 items: tajne.txt
[BLOCKED] trailing dot / trailing space (poprawnie)
```

Odpowiednik HTTP:
```
GET /api/fs/raw?path=%5CPROD%5CARCHIWUM%3A%3A%24INDEX_ALLOCATION%5C1001_TOWAR%5Ctajne.txt
```

> ⚠️ PoC wykonano na lokalnym NTFS. Zachowanie przez SMB (`\\srvfile`) zależy od serwera plików i **wymaga potwierdzenia na środowisku testowym**. Do czasu potwierdzenia traktować jako podatne.

**Rekomendacja:** w `ValidateAndResolvePath` odrzucać `:` w części ścieżki **po** `RootPath`, dla wszystkich ról. Segmenty porównywać po normalizacji (`TrimEnd('.', ' ')`, odcięcie wszystkiego od `:`). Kod jest w zadaniu QA-BE-3 w `TODO_AGENTS.md`.

### 🟠 Q-07: Frontend nie startuje w produkcji (regresja S-06 / ARCH-3)

**Mechanizm:**
- `web.config` ustawia `ASPNETCORE_ENVIRONMENT=Production`.
- `appsettings.json:10` zawiera `"BaseUrl": "http://localhost:50086"`.
- Walidacja `PIM.Frontend/Program.cs:108-117` rzuca `InvalidOperationException`, gdy schemat ≠ `https`.
- `IIS_DEPLOYMENT_GUIDE.md` nie wspomina o `BackendApi__BaseUrl`.

**Skutek:** wdrożenie zgodne z instrukcją kończy się **HTTP 500.30**. W układzie 1-maszynowym (backend na pętli zwrotnej) wymaga to certyfikatu TLS dla `localhost`, czego architektura nie przewiduje.

**Rekomendacja:** dopuścić `http` wyłącznie dla adresu loopback (`uri.IsLoopback`), dla pozostałych wymagać `https`. Architekt powinien udokumentować `BackendApi__BaseUrl` w instrukcji wdrożenia.

### 🟡 S-02: junction w segmencie pośrednim (F-17 niedomknięte)

**Mechanizm:**
- `File/Directory.ResolveLinkTarget` (`:94-101`) rozwiązuje tylko **ostatni** element ścieżki.
- `ROOT\PROD2\LINK(→poza root)\sub\plik.txt` ma ostatni element niebędący linkiem, więc kontrola granicy (`:117-125`) porównuje nierozwiązaną ścieżkę i przepuszcza żądanie.
- Dodatkowo `catch {}` (`:112-115`) w razie błędu przepuszcza ścieżkę nierozwiązaną.

**PoC:** `[BYPASS] junction (intermediate): \PROD2\LINK\sub\poza_root.txt -> SEKRET-POZA-ROOT`.

**Warunek:** junction musi istnieć na udziale. Wystarczy, że utworzy go dowolna osoba z prawem zapisu do `\\srvfile\...\PIM`. Upload przez PIM go nie utworzy.

**Rekomendacja:** przejść ścieżkę segment po segmencie od `RootPath` i odrzucać każdy `ReparsePoint` (zadanie QA-BE-2). Architekt powinien wykonać inwentaryzację reparse pointów na udziale (QA-ARCH-5).

### 🟡 Q-08: `/search` gubi pliki z katalogu startowego

**Mechanizm:** gdy `currentPath` ma podkatalogi (`subDirs.Count > 0`, `:494`), kod iteruje wyłącznie po podkatalogach (`:496-529`) i nigdy nie dopasowuje plików leżących bezpośrednio w `currentPath`.

**PoC:** wyszukiwanie `szukana` w `\PROD\1001_TOWAR` zwróciło tylko `\PROD\1001_TOWAR\SUB\karta_szukana_glebiej.pdf`. Pominęło `\PROD\1001_TOWAR\karta_szukana.pdf`.

To najczęstszy scenariusz użycia (szukanie w folderze towaru), a użytkownik nie dostaje żadnego sygnału o pominiętych wynikach.

### 🟡 S-05, S-07, S-08, S-17, S-18
- **S-05:** `lockKey = "{IP}_{LOGIN}"`. Atakujący z N adresów ma N×5 prób na 5 min dla jednego konta, a password spraying (1 hasło × wiele kont) w ogóle nie jest limitowany na backendzie. Limit bramy `3/min/IP` nie chroni przed rozproszeniem.
- **S-07:**
  - `proc.StandardOutput.ReadToEnd()` blokuje do zakończenia procesu, więc `WaitForExit(30000)` nigdy nie działa jako timeout.
  - Sekwencyjne czytanie stdout, a potem stderr, grozi zakleszczeniem przy zapełnionym buforze stderr.
  - Wiszący `MpCmdRun` blokuje wątek żądania bez ograniczenia czasu.
- **S-08:** `LogToOracle` jest wywoływane wyłącznie w gałęzi `File.Exists(newFilePath)`, więc nowe pliki nie zostawiają śladu w `PIM_TEST_LOG`. Wyjątki zapisu audytu są połykane (`:666-669`). Narusza to wymóg rozliczalności (OWASP A09).
- **S-17:** produkcja bez konfiguracji Oracle zwraca użytkownikowi fałszywe dane „Towar Testowy (…)” zamiast błędu. To fail-open dla danych biznesowych. `GetOracleDescription` ma bramkę `Development` (`:931-935`), a `SearchProducts` jej nie ma.
- **S-18:** `.doc` i `.xls` (CFBF) są klasycznymi nośnikami makr VBA. Defender łagodzi ryzyko, ale nie wykrywa makr niesygnaturowych. Potrzebna decyzja biznesowa (QA-ARCH-6).

---

## 🧪 Weryfikacja testów

| Zestaw | Build | Wynik | Asercje „grep po źródle” |
|---|---|---|---|
| `tests/BackendTests` | ✅ 0 ostrzeżeń, 0 błędów | ✅ **127 passed, 0 failed** | 37 / 129 (29%) |
| `tests/FrontendTests` | ✅ 0 ostrzeżeń, 0 błędów | ✅ **176 passed, 0 failed** | 151 / 177 (85%) |

**Ocena jakości testów:**
- Testy backendu dla BFLA, JWT, lockoutu i uploadu są behawioralne i wartościowe. Brakuje jednak przypadków negatywnych, które potwierdziły się w PoC: `::$INDEX_ALLOCATION` (S-03), junction pośredni (S-02) i plik w katalogu startowym wyszukiwania (Q-08).
- `TestBE1` sprawdza **zaszyty** katalog `C:\Gemini\PIM\PIM.Backend\bin\Release\publish`, czyli artefakt, który mógł powstać dawno temu. Nie weryfikuje bieżącego builda i nie przejdzie na innej maszynie ani w CI.
- Testy frontendu prawie wyłącznie sprawdzają obecność łańcuchów w `app.js` i `Program.cs`. Brama (CSRF 403, wycinanie tokenu, cookie `__Host-pim`, 429, nagłówki) nie jest testowana w działaniu.
- **Rozbieżność:** `SECURITY_TODO.md` F-04 deklaruje `[x] Dodać test weryfikujący, że szóste żądanie do /api/fs/login zwraca HTTP 429`, a w `tests/FrontendTests/Program.cs` nie ma żadnej asercji na 429.

---

## 🧾 Nagłówki HTTP

| Nagłówek | Frontend (Gateway) | Backend API | Uwagi |
|---|---|---|---|
| `Content-Security-Policy` | ✅ `script-src 'self'`, `object-src 'none'`, `base-uri 'none'`, `frame-ancestors 'self'`, `form-action 'self'` | ✅ `/raw`: `sandbox; default-src 'none'` | 🔵 `style-src 'unsafe-inline'` (S-27) |
| `Strict-Transport-Security` | ⚠️ podwójny (S-13) | n/d (wewnętrzny) | |
| `X-Content-Type-Options: nosniff` | ✅ | ✅ | |
| `X-Frame-Options` | ✅ `SAMEORIGIN` | ✅ `DENY` | |
| `Referrer-Policy` | ✅ `strict-origin-when-cross-origin` | ✅ `no-referrer` | |
| `Cache-Control: no-store` (API) | ✅ (domyślnie w bramie) | ✅ `/raw` | |
| `Server` | ✅ IIS `removeServerHeader` | ✅ IIS | 🔵 Kestrel standalone wysyła `Server` (S-27); brama kopiuje nagłówki backendu (S-15) |
| `X-Powered-By` | ✅ usunięty | ✅ usunięty | |
| `Permissions-Policy`, `COOP` | ❌ brak | — | S-27 |

---

## 🔐 Autoryzacja ról (admin vs user)

| Operacja | Egzekwowanie po stronie serwera | Ocena |
|---|---|---|
| `POST /upload`, `POST /archive` | Rola sprawdzana w endpointach (`Program.cs:223, 269`) i ponownie w serwisie (`FileUploadService.cs:230, 470`) | ✅ |
| `ARCHIWUM` dla `user` | `EnsureVisibleTo` + filtr listingu i wyszukiwania | ❌ **obejście S-03** |
| Pliki luźne (głębokość ≤ 1) dla `user` | `EnsureVisibleTo` (`:162-166`) + filtry | ✅ |
| Rola w tokenie | Normalizowana do `admin`/`user` (`AuthService.cs:174`); podpis HS256, `alg`/`typ`/`iss`/`aud`/`exp` wymagane | ✅ (S-23: brak rewalidacji) |
| Filtr klienta (`app.js:1039-1074`) | Tylko prezentacja; serwer jest źródłem prawdy | ✅ |

## 🧯 Odporność na błędy (fail-closed, timeouty, wyjątki)

- ✅ Globalny `UseExceptionHandler` zwraca JSON z `errorId`, bez stack trace. Wszystkie endpointy logują z `errorId` i nie ujawniają `ex.Message` (wyjątek: `ArgumentException` w `/search` i `/products/search` zwraca kontrolowany komunikat walidacji).
- ✅ Walidacja startowa: `JwtSecret` ≥ 32, `ApiKey` ≥ 16, `RootPath` wymagany, w produkcji brak kluczy `DEV-ONLY`.
- ✅ Defender niedostępny w produkcji powoduje odrzucenie uploadu (fail-closed).
- ✅ DOMPurify: tryb fail-closed (`sanitizeOrFail`).
- ❌ AMSI: fail-open (S-09). Mock produktów: fail-open (S-17). Audyt: fail-open (S-08).
- ❌ Timeouty: skaner AV (S-07), wyszukiwanie SMB (Q-06), HttpClient bramy 10 min (Q-06).

---

## 📋 Status `SECURITY_TODO.md` i `PRODUCTION_READINESS_TODO.md`

**Pozycje oznaczone `[x]`, które audyt podważa (należy je ponownie otworzyć):**

| Pozycja | Deklaracja | Stan faktyczny |
|---|---|---|
| F-17 | Dowiązania rozwiązywane przed sprawdzeniem granicy `[x]` | Tylko ostatni segment, PoC S-02 |
| F-15 | `AllowedHosts` na rzeczywistą nazwę hosta `[x]` | `"*"` w obu projektach (S-25) |
| F-04 | Test 6. żądania → 429 `[x]` | Brak takiego testu (Q-04) |
| F-13 | „Uczynić awarię audytu głośną” `[x]` | Tylko log; nowe uploady w ogóle nieaudytowane (S-08) |
| M-2 (PRR) | BFLA wymuszone na serwerze | Obejście S-03 |

**Otwarte pozycje potwierdzone w kodzie:**
- F-01: historia git i sekrety jawnie w `SECURITY_TODO.md:40-41` (S-14).
- F-14: binding 443 i certyfikat.
- F-20: TTL tokenu 60 min, brak refresh i trwałej revokacji.
- F-07 dług: HTML z API w `oracleDescriptionHtml`.
- F-12: osobny origin dla treści użytkownika.
- **PRR:**
  - H-1 i H-2 (osobne pule, HTTPS brama→backend) otwarte.
  - M-7: `RootPath` wskazuje `PIM_TEST`, tabela audytu ma domyślnie `PIM_TEST_LOG`, mock w `SearchProducts`.
  - M-8: konto Oracle `HURT`.
  - M-9 częściowo: `ipSecurity` (Q-03).
  - L-4: allowlista nagłówków (S-15).
  - L-5: artefakty legacy (S-26).
  - L-7: HSTS i `AllowedHosts`.

## ✅ QA-AUD-7: weryfikacja sprintu v2.6.0

| Kryterium | Wynik |
|---|---|
| `GET /ls?path=\PRODUCENT\BRAK_FOLDERU` zwraca `ParentPath != null` | ✅ `FileSystemService.cs:211-234` + test BE (PASS) |
| `btnUp` aktywny poza root, klient ma fallback | ✅ `app.js:920-969` |
| Rozdzielenie wyszukiwarek Oracle i SMB | ✅ `filterInput === fileSearchInput` (`app.js` init), więc gałąź legacy jest nieaktywna. Input SMB wywołuje tylko `applyFilter`, a input Oracle tylko `debouncedSearch` |
| Skróty `/`, `Esc`, `ArrowDown` | ✅ `app.js:1599-1700` |
| Fallback do folderu producenta | ✅ `app.js:329-338` (toast przez `textContent`, bez XSS) |
| Testy automatyczne | ✅ 303/303. ⚠️ Pokrycie behawioralne słabe (Q-04) |

## 👍 Mechanizmy ocenione pozytywnie (zachować)

- **SQL:** wszystkie zapytania są parametryzowane z `BindByName = true`. Nazwa tabeli audytu jest walidowana regexem. **Brak SQLi.**
- **Porównania w stałym czasie:** `X-API-Key`, sygnatura JWT i hash hasła (`CryptographicOperations.FixedTimeEquals`).
- **Sesja i CSRF:**
  - Cookie `__Host-pim` ma flagi `HttpOnly`, `Secure`, `SameSite=Strict`, `Path=/`.
  - Token jest wycinany z JSON logowania i nie trafia do JS ani `sessionStorage`.
  - CSRF jest wymuszany na bramie przez `X-Requested-With: pim`.
- **XSS:**
  - Mammoth i SheetJS idą przez DOMPurify (fail-closed).
  - `escapeHtml` escapuje także apostrof.
  - Dane z API trafiają do DOM przez `escapeHtml` albo `textContent`.
  - Tekst jest podglądany przez `textContent` + Prism.
- **`/raw`:** allowlista inline, pozostałe typy idą jako `octet-stream` attachment. Nagłówki `nosniff` i `CSP sandbox`. `Content-Disposition` zgodny z RFC 5987.
- **Upload:**
  - Biała lista rozszerzeń i weryfikacja magic bytes.
  - Kwarantanna w `%TEMP%`, skan AMSI + Defender (fail-closed w produkcji).
  - Zapis przez `FileMode.CreateNew`, sanityzacja nazwy, kontrola kanonicznej ścieżki docelowej.
- **Biblioteki lokalne:** DOMPurify 3.2.4, SheetJS 0.20.3, Prism 1.30, bez CDN.
- **IIS:** `requestFiltering` z allowlistą metod, `hiddenSegments`, blokadą `.pdb`/`.map` i `DebugType none` w Release.

---

## 🗺️ Kolejność napraw

1. **Przed wydaniem (blokujące):** QA-BE-3 (S-03), QA-FE-1 + QA-ARCH-1 (Q-07), QA-BE-2 + QA-ARCH-5 (S-02), QA-BE-9 (Q-08), QA-ARCH-3 (Q-03), QA-ARCH-4 (S-14).
2. **Bieżący sprint:** QA-BE-4 (S-07), QA-BE-5 (S-05), QA-BE-6 (S-08/S-11), QA-BE-7 (S-17), QA-BE-10 (Q-06), QA-ARCH-2, QA-ARCH-6, QA-ALL-1 (Q-04).
3. **Backlog:** pozostałe pozycje 🔵.

Po poprawkach potrzebny jest ponowny audyt S-02, S-03, Q-07 i Q-08 z PoC na udziale SMB (`\\srvfile`) oraz uruchomienie nowych testów negatywnych.

Szczegółowe zadania techniczne: **`specs/TODO_AGENTS.md`**.
