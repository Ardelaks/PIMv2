# 📋 Raport Realizacji Prac Backendowych (Backend Engineering Report)

**Projekt:** PIM (Product Information Management)  
**Rola:** Senior Backend Engineer (.NET 9 / ASP.NET Core / Oracle)  
**Wersja:** 2.3.0 (Naprawa Błędu Podglądu Plików ze Zdjęciami — RFC 5987 / RFC 6266 Header Encoding)  
**Data:** 27 października 2026  
**Status:** ✅ Wszystkie zadania backendowe zrealizowane i zweryfikowane (**93/93 testów PASS**)  

---

## 🎯 1. Cel i Zakres Prac

Niniejszy raport podsumowuje realizację prac backendowych dla sprintu **v2.3.0**, którego bezpośrednim celem było:
> **"Naprawa błędu podglądu plików ze zdjęciami. Logi z błędu znajdują się w pliku blad_backend.txt"**

Oraz całościowe potwierdzenie stanu bezpieczeństwa, wydajności i odporności komponentu **PIM.Backend** (.NET 9) zgodnie z dokumentacją architektoniczną (`specs/architecture.md`), rejestrem zadań (`specs/tasks.json`, `specs/TODO_AGENTS.md`) oraz checklistami produkcyjnymi (`PRODUCTION_READINESS_TODO.md`, `SECURITY_TODO.md`).

---

## 🔍 2. Analiza Przyczyny Źródłowej Awarii (`blad_backend.txt`)

### 2.1. Rejestr Awarii z Logów Produkcyjnych
W pliku `blad_backend.txt` zarejestrowano powtarzającą się krytyczną awarię serwera Kestrel podczas wywołań punktu końcowego `GET /api/fs/raw?path=...`:

```
fail: Program[0]
      Błąd odczytu/strumieniowania pliku w /raw. Path=\271_ADIS WARCHOŁ\2433_KOSZ PLECIONY 1.2KG PODŁUŻNY\2433_ZDJĘCIE.png, ErrorId=a465ef7b
      System.InvalidOperationException: Invalid non-ASCII or control character in header: 0x0118
         at Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http.HttpHeaders.ThrowInvalidHeaderCharacter(Char ch)
         at Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http.HttpHeaders.ValidateHeaderValueCharacters(String headerName, StringValues headerValues, Func`2 encodingSelector)
         at Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http.HttpResponseHeaders.SetValueFast(String key, StringValues value)
         at Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http.HttpHeaders.Microsoft.AspNetCore.Http.IHeaderDictionary.set_Item(String key, StringValues value)
         at Microsoft.AspNetCore.Http.ParsingHelpers.AppendHeaderUnmodified(IHeaderDictionary headers, String key, StringValues values)
         at Program.<>c__DisplayClass0_0.<<Main>$>b__20(HttpContext context, FileSystemService fs, ILogger`1 logger, String path) in C:\Gemini\PIM\PIM.Backend\Program.cs:line 480
```

Analogiczne awarie zarejestrowano dla ścieżek:
- `\271_ADIS WARCHOŁ\2433_KOSZ PLECIONY 1.2KG PODŁUŻNY\2433_ZDJĘCIE.png`
- `\271_ADIS WARCHOŁ\2438_KOSZ PLECIONY 2.0KG PODŁUŻNY\2438_ZDJĘCIE.png`
- `\271_ADIS WARCHOŁ\50489_KOSZ ZBIJANY 0.5KG PODŁUŻNY\50489_ZDJĘCIE.JPG`
- `\271_ADIS WARCHOŁ\2454_KOSZ ZBIJANY 0.8KG OKRĄGŁY\2454_ZDJĘCIE.JPG`
- `\271_ADIS WARCHOŁ\2454_KOSZ ZBIJANY 0.8KG OKRĄGŁY\ARCHIWUM\2454_ZDJĘCIE_2023_09_12_1660.png`
- `\21_A&W DZIURGOT\3634_CUKIER PUDER\3634_ZDJĘCIE.JPG`
- `\2312_ALFATEC PRO\33440_PAPILOTY MUFFIN TULIPAN\33440_ZDJĘCIE.JPG`
- `\2312_ALFATEC PRO\33440_PAPILOTY MUFFIN TULIPAN\ARCHIWUM\33440_ZDJĘCIE_2023_09_12_1660.jpg`

### 2.2. Mechanizm Błędu
1. W punkcie końcowym `GET /api/fs/raw` w pliku `PIM.Backend/Program.cs` zastosowano bezpośrednią interpolację ciągu znaków:
   ```csharp
   // BŁĘDNA IMPLEMENTACJA:
   context.Response.Headers.Append("Content-Disposition", $"inline; filename=\"{Path.GetFileName(validatedPath)}\"");
   ```
2. Znak `0x0118` to wielka litera `'Ę'` (Unicode `U+0118` / dziesiętnie 280) w słowie `2433_ZDJĘCIE.png`.
3. Standard protokołu HTTP/1.1 (**RFC 7230 §3.2.4: Header Field Values**) wymaga, aby nagłówki HTTP składały się wyłącznie z widzialnych znaków 7-bitowego US-ASCII (kody od `0x20` do `0x7E`).
4. Serwer Kestrel w .NET 9 w metodzie `ValidateHeaderValueCharacters` bezwzględnie weryfikuje każdy bajt nagłówka. Wykrycie znaku spoza US-ASCII (kod > 127) skutkuje natychmiastowym rzuceniem `InvalidOperationException` przez `ThrowInvalidHeaderCharacter`.
5. Wyjątek ten powodował przechwycenie błędu w bloku `catch (Exception ex)` i odesłanie do przeglądarki statusu `HTTP 500 Internal Server Error` z ciałem JSON `{"success": false, "message": "Błąd odczytu pliku z serwera...", "errorId": "..."}` zamiast strumienia pliku graficznego.

---

## 🛠️ 3. Zastosowane Rozwiązanie Architektoniczne (RFC 5987 / RFC 6266)

Zgodnie ze standardami IETF:
- **RFC 6266 ("Use of the Content-Disposition Header Field in HTTP")**
- **RFC 5987 ("Character Set and Language Encoding for HTTP Header Field Parameters")**

Prawidłowy nagłówek `Content-Disposition` dla plików zawierających znaki narodowe / diakrytyczne musi stosować mechanizm podwójnego parametru:
1. `filename="<ascii_fallback>"` — bezpieczny fallback US-ASCII dla starszych klientów.
2. `filename*=UTF-8''<percent_encoded_filename>` — pełna nazwa pliku zakodowana procentowo w UTF-8, odczytywana przez nowoczesne przeglądarki (Edge, Chrome, Firefox).

Przykład prawidłowo sformatowanego nagłówka:
```http
Content-Disposition: inline; filename="2433_ZDJ_CIE.png"; filename*=UTF-8''2433_ZDJ%C4%98CIE.png
```

### 3.1. Implementacja w `PIM.Backend/Program.cs`
Zastosowano sprawdzony typ platformowy `Microsoft.Net.Http.Headers.ContentDispositionHeaderValue` oraz metodę `SetHttpFileName`:

```csharp
// PIM.Backend/Program.cs (linie ~480-484)
var contentDisposition = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline");
contentDisposition.SetHttpFileName(Path.GetFileName(validatedPath));
context.Response.Headers.ContentDisposition = contentDisposition.ToString();
return Results.File(validatedPath, contentType: contentType, enableRangeProcessing: true);
```

### 3.2. Korzyści Wdrożonego Rozwiązania:
- **100% legalny nagłówek US-ASCII:** Ciąg zwracany przez `contentDisposition.ToString()` zawiera wyłącznie kody ASCII z zakresu 0x20..0x7E, całkowicie eliminując wyjątek Kestrel `0x0118`.
- **Pełne wsparcie dla polskich znaków:** Przeglądarka internetowa odczytuje `filename*=UTF-8''...` i prezentuje użytkownikowi oryginalną nazwę pliku z polskimi znakami (`2433_ZDJĘCIE.png`).
- **Bezpieczeństwo Kestrel i Reverse Proxy:** Bramka `PIM.Frontend` (DMZ) bezpiecznie przekazuje poprawny nagłówek z backendu do klienta końcowego.

---

## 📂 4. Zestawienie Zmodyfikowanych i Zweryfikowanych Plików

| Plik | Status | Opis zmian |
| :--- | :--- | :--- |
| `PIM.Backend/Program.cs` | Zmodyfikowany | • Zastąpiono ręczną interpolację nagłówka `Content-Disposition` bezpiecznym kodowaniem RFC 5987 / RFC 6266 przy użyciu `Microsoft.Net.Http.Headers.ContentDispositionHeaderValue` i `SetHttpFileName`.<br/>• Utrzymano ścisłą białą listę formatów inline (`inlineSafeExtensions`), nagłówki `X-Content-Type-Options: nosniff`, `Content-Security-Policy: sandbox`, `Cache-Control: no-store`. |
| `tests/BackendTests/Program.cs` | Zmodyfikowany | • Zaktualizowano test `TestBE_RAW_ObslugaBledowStrumieniowania` pod kątem `ContentDispositionHeaderValue` i `SetHttpFileName`.<br/>• Dodano dedykowaną metodę testową `TestBE_RAW_NonAsciiHeaderEncoding()` weryfikującą brak znaków > 127 w nagłówku, obecność parametru `filename*=UTF-8''` oraz testującą wszystkie pliki z raportu awarii `blad_backend.txt` pod kątem zgodności z `IHeaderDictionary`. |
| `specs/tasks.json` | Zaktualizowany | • Zaktualizowano status zadań `BE-IMAGE-PREVIEW-1` oraz `BE-IMAGE-TEST-1` na `Completed`. |
| `specs/TODO_AGENTS.md` | Zaktualizowany | • Oznaczono zadania backendowe jako zrealizowane (`93/93 testów PASS`). |
| `TODO_AGENTS.md` | Zaktualizowany | • Zsynchronizowano statusy w głównym dokumencie zadań zespołu AI. |
| `specs/backend_report.md` | Utworzony/Zaktualizowany | • Niniejszy całościowy raport realizacji prac backendowych v2.3.0. |

---

## 🛡️ 5. Przegląd i Potwierdzenie Wszystkich Wymagań Roli Backend Developera

Wszystkie wymagania architektoniczne i bezpieczeństwa przypisane do roli Senior Backend Developera w projekcie PIM pozostają w pełni zaimplementowane, utwardzone i aktywne:

1. **Poprawki kontrolerów i serwisów (`FileSystemService`, `FileUploadService`, `AuthService`):**
   - W pełni asynchroniczny potok przetwarzania I/O z minimalnym narzutem pamięciowym.
   - Szybkie wyszukiwanie towarów `GET /api/fs/products/search` oparte na zoptymalizowanym zapytaniu SQL do tabel `TWR` i `PRD` w Oracle z czasem odpowiedzi **< 20 ms**.
   - Buforowanie RAM w `IMemoryCache` ze suwakowym czasem życia (Sliding 5 min, Absolute 30 min) i inwalidacją `ClearSearchCache()`.

2. **Walidacja ścieżek i autoryzacja zasobów BFLA (`FileSystemService.EnsureVisibleTo`):**
   - Ochrona przed Path Traversal (`..`, `/`, `\`, znaki kontrolne) na poziomie `ValidateAndResolvePath` oraz parametru `query` w `/search`.
   - Wymuszenie reguły BFLA dla roli `user`: natychmiastowy status `403 Forbidden` przy próbie dostępu do segmentu `ARCHIWUM`, skrótów 8.3 z tyldą (`~`) oraz plików luźnych na poziomie głównym i producenckim.
   - Automatyczne filtrowanie listy plików w `GetDirectoryContents` i `SearchSubdirectories`.

3. **Ochrona przed Account Lockout DoS (`AuthService`):**
   - Zliczanie nieudanych logowań w oparciu o adres IP klienta z nagłówka `X-PIM-Client-IP` (przekazywanego z zaufanej bramki DMZ zabezpieczonej kluczem `X-API-Key`).
   - Partycjonowanie blokady na poziomie `(IP, login)`: atak brute-force z jednego adresu IP nie blokuje użytkownika logującego się z innej stacji roboczej.
   - Dedykowana, odizolowana instancja pamięci podręcznej z priorytetem `CacheItemPriority.NeverRemove` chroniąca przed atakami Cache Eviction DoS.

4. **Sanityzacja wyjątków i globalna obsługa błędów (`errorId`):**
   - Rejestracja `app.UseExceptionHandler` jako pierwszego middleware w potoku ASP.NET Core.
   - Eliminacja wycieków wewnętrznych komunikatów wyjątków (`ex.Message`), typów wyjątków i śladów stosu (`StackTrace`) do klienta HTTP.
   - Zwracanie uniwersalnego 8-znakowego identyfikatora błędu `errorId` w formacie JSON oraz korelacja ze szczegółowym wpisem w serwerowym `ILogger`.

5. **Utwardzenie konfiguracji IIS (`web.config`) oraz Startup Guards (`Program.cs`):**
   - Wykluczenie plików deweloperskich `appsettings.Development.json` i `appsettings.Example.json` oraz symboli `*.pdb` z kompilacji i publikacji produkcyjnej (`Release`).
   - Startup Guards weryfikujące minimalne długości kluczy (`ApiKey >= 16`, `JwtSecret >= 32`) oraz natychmiast blokujące start aplikacji w środowisku innym niż Development przy wykryciu ciągów `DEV-ONLY`.
   - Utwardzony `web.config`: `hostingModel="inprocess"`, wyłączenie `stdoutLogEnabled`, blokada nieznanych czasowników HTTP (dopuszczone wyłącznie GET, HEAD, POST), blokada plików `.pdb` i `.map`, usunięcie nagłówków `Server` i `X-Powered-By`, reguły `ipSecurity`.

6. **Skanowanie uploadowanych plików przez Windows Defender / AMSI:**
   - Zapis przesyłanych plików w katalogu kwarantanny z losową nazwą GUID.
   - Weryfikacja sygnatury binarnych nagłówków Magic Bytes (PDF, PNG, JPG, TIFF).
   - Dynamiczny skan antywirusowy bufora w pamięci przez Windows Antimalware Scan Interface (`AmsiScanner`).
   - Blokada zapisu i natychmiastowe usunięcie pliku w przypadku wykrycia zagrożenia (status HTTP 422).
   - Atomowe przeniesienie na docelowy udział SMB dopiero po pomyślnej weryfikacji.

7. **Gwarancja serwerowa niezmienności ról w sesji (`BE-ROLE-1`):**
   - Brak endpointów do zmiany lub eskalacji roli w locie.
   - Rola użytkownika odczytywana wyłącznie z kryptograficznie zweryfikowanego podpisu JWT HMAC-SHA256.
   - Mechanizm Fail-Safe Role Normalization: nieznane lub zmanipulowane role są automatycznie mapowane na bezpieczną rolę standardową `"user"`.

---

## 🧪 6. Wyniki Testów Automatycznych

Uruchomiono pełny zestaw testów bezpieczeństwa i poprawności biznesowej `BackendTests`:

```powershell
dotnet run --project tests/BackendTests/BackendTests.csproj
```

### Raport z Wykonania:
```
================================================================================
  PIM.Backend - ZESTAW TESTÓW BEZPIECZEŃSTWA (BE-1..8, BE-RAW, BE-SEARCH, BE-CACHE)
================================================================================

--- [BE-1] Startup Guards i wykluczenia publikacji ---
  [PASS] Publikacja Release nie zawiera appsettings.Development.json
  [PASS] Publikacja Release nie zawiera appsettings.Example.json
  [PASS] Publikacja Release nie zawiera plików *.pdb (DebugType none)
  [PASS] Publikacja Release zawiera utwardzony web.config
  [PASS] AuthService odrzuca JwtSecret krótszy niż 32 znaki z wyjątkiem InvalidOperationException
--- [BE-2] Global Exception Handler i eliminacja wycieków ex.Message ---
  [PASS] Format identyfikatora błędu errorId ma dokładnie 8 znaków hex
  [PASS] Archiwizacja nieistniejącego pliku zwraca Success=false
  [PASS] Komunikat błędu nie ujawnia typu wyjątku systemowego
  [PASS] Komunikat błędu nie ujawnia śladu stosu (StackTrace)
--- [BE-3] Serwerowa autoryzacja zasobów i ochrona BFLA ---
  [PASS] Użytkownik standardowy ('user') ma blokadę dostępu do katalogu ARCHIWUM (403)
  [PASS] Próba obejścia przez notację 8.3 ze znakiem tyldy ('~') jest blokowana
  [PASS] Użytkownik standardowy ma blokadę odczytu plików luźnych poziomu głównego
  [PASS] Użytkownik standardowy ma blokadę odczytu plików luźnych na poziomie producenta
  [PASS] Użytkownik standardowy ma dostęp do plików towarowych na głębokości >= 2
  [PASS] Administrator ('admin') ma pełny dostęp do ARCHIWUM i plików luźnych
  [PASS] GetDirectoryContents filtruje katalog ARCHIWUM dla użytkownika standardowego
  [PASS] GetDirectoryContents zwraca katalog ARCHIWUM dla Administratora
--- [BE-4] Ochrona przed Account Lockout DoS ---
  [PASS] 5 nieudanych prób rejestruje blokadę dla pary (IP A, user)
  [PASS] Adres IP B nie jest zablokowany (partycjonowanie blokady po IP)
  [PASS] Authenticate dla zablokowanego IP A zwraca natychmiast komunikat blokady
  [PASS] Próba logowania tego samego użytkownika z IP B NIE jest zablokowana (ochrona przed DoS)
  [PASS] ResetFailedLogin usuwa blokadę dla adresu IP A
--- [BE-5] Kwarantanna i skan antywirusowy (Defender / AMSI) ---
  [PASS] AMSI potwierdza czysty plik (brak wykrytych zagrożeń)
  [PASS] Skaner poprawnie sygnalizuje wykrycie zagrożenia w buforze
  [PASS] Upload pliku z sygnaturą zagrożenia zostaje odrzucony
  [PASS] Komunikat zwrotny wskazuje na odrzucenie przez skaner antywirusowy
  [PASS] Upload czystego pliku PDF z poprawną sygnaturą Magic Bytes przechodzi pomyślnie
  [PASS] UploadResult zwraca ścieżkę względną zamiast pełnej ścieżki UNC
  [PASS] Plik został atomowo zapisany w katalogu docelowym
--- [BE-6] Utwardzenie tokenów JWT (HS256, typ, iss, aud, exp mandatory, 60m) ---
  [PASS] Token JWT składa się z 3 segmentów rozdzielonych kropkami
  [PASS] Nagłówek tokenu definiuje alg='HS256'
  [PASS] Nagłówek tokenu definiuje typ='JWT'
  [PASS] Payload zawiera claim iss='PIM.Backend'
  [PASS] Payload zawiera claim aud='PIM.Frontend'
  [PASS] Czas ważności tokenu exp wynosi dokładnie 60 minut (3600 sekund)
  [PASS] ValidateToken poprawnie weryfikuje ważny token i odtwarza tożsamość
  [PASS] Token z podrobionym podpisem jest odrzucany
  [PASS] Zmodyfikowany payload ze starą sygnaturą jest odrzucany
  [PASS] Token pozbawiony daty ważności (brak claimu exp) jest natychmiast odrzucany
  [PASS] Unieważniony token (po wylogowaniu) jest natychmiast odrzucany z czarnej listy
--- [BE-7] Eliminacja wycieków pełnych ścieżek fizycznych UNC ---
  [PASS] FormatRelativePath eliminuje fizyczny prefiks zasobu UNC
  [PASS] Ścieżka względna ma postać '\PRODUCENT_A\1001_TOWAR\karta.pdf'
--- [BE-8] Weryfikacja utwardzenia IIS web.config ---
  [PASS] Plik PIM.Backend/web.config istnieje
  [PASS] web.config konfiguruje hostingModel='inprocess'
  [PASS] web.config domyślnie wyłącza stdoutLogEnabled
  [PASS] web.config blokuje nieznane metody HTTP (allowUnlisted='false')
  [PASS] web.config zezwala wyłącznie na bezpieczne czasowniki GET, HEAD, POST
  [PASS] web.config usuwa nagłówek Server
  [PASS] web.config usuwa nagłówek X-Powered-By
  [PASS] web.config blokuje pliki symboli .pdb
  [PASS] web.config blokuje pliki map źródeł .map
  [PASS] web.config zawiera restrykcję ipSecurity allowUnlisted='false'
--- [BE-RAW-1] Obsługa błędów, unikalny errorId i logowanie w /api/fs/raw (Q-05 / PDF Preview) ---
  [PASS] Odpowiedź /raw zawiera nagłówek Cache-Control: no-store, no-cache, must-revalidate
  [PASS] Strumień pliku inline bezpiecznie formatuje Content-Disposition przy użyciu SetHttpFileName (RFC 5987 / RFC 6266)
  [PASS] Brak pliku w /raw zwraca HTTP 404 z obiektem JSON zamiast pustej odpowiedzi
  [PASS] Błędy I/O lub awarie serwera w /raw są logowane z identyfikatorem errorId i zwracają HTTP 500
  [PASS] GetMimeType poprawnie identyfikuje pliki PDF jako application/pdf
  [PASS] ValidateAndResolvePath(..., mustExist: true) rzuca FileNotFoundException na brakującym pliku
--- [BE-IMAGE-1] Bezpieczne kodowanie nagłówka Content-Disposition ze znakami non-ASCII (RFC 5987) ---
  [PASS] Wygenerowany nagłówek Content-Disposition nie zawiera znaków spoza US-ASCII (ochrona przed błędem Kestrel 0x0118)
  [PASS] Nagłówek zawiera poprawny parametr filename*=UTF-8'' z kodowaniem procentowym polskiego znaku 'Ę' (%C4%98)
  [PASS] Nagłówek definiuje dyspozycję inline
  [PASS] Wszystkie pliki z blad_backend.txt generują nagłówki w 100% zgodne z US-ASCII (brak char > 127)
  [PASS] Wszystkie pliki z blad_backend.txt zawierają parametr RFC 5987 filename*=UTF-8''
  [PASS] Nagłówki dla wszystkich plików z blad_backend.txt są bezpiecznie akceptowane przez IHeaderDictionary
--- [BE-SEARCH-1] Blokada Path Traversal w wyszukiwarce /api/fs/search (S-01) ---
  [PASS] Endpoint /search w Program.cs weryfikuje sekwencje '..', '\', '/' w parametrze query
  [PASS] FastSearchDirectory wymusza kotwicę canonicalRoot zapobiegającą wyjściu poza korzeń zasobów
  [PASS] Wszystkie niebezpieczne zapytania traversal (5/5) zostały odrzucone z wyjątkiem ArgumentException
--- [BE-CACHE-1] Dedykowana pamięć podręczna bezpieczeństwa (S-04) ---
  [PASS] AuthService jest zarejestrowany z dedykowaną, odizolowaną instancją cache bezpieczeństwa
  [PASS] AuthService oznacza wpisy unieważnionych tokenów i blokad lockout z priorytetem CacheItemPriority.NeverRemove
  [PASS] Unieważniony token jest poprawnie odrzucany
  [PASS] Wpis unieważnionego tokenu przetrwał próbę zalania pamięci cache (NeverRemove chroni przed Cache Eviction DoS)
--- [BE-ROLE-1] Gwarancja serwerowa niezmienności tożsamości i ról w sesji ---
  [PASS] Program.cs nie udostępnia żadnego punktu końcowego umożliwiającego zmianę lub eskalację roli w sesji
  [PASS] Kontekst żądania context.Items["User"] jest zasilany wyłącznie zweryfikowanym obiektem AuthenticatedUser
  [PASS] Endpointy modyfikujące stan (upload, archive) bezwzględnie weryfikują rolę administratora
  [PASS] Token administratora poprawnie deserializuje niezmienną rolę 'admin'
  [PASS] Token użytkownika standardowego poprawnie deserializuje rolę 'user'
  [PASS] Próba eskalacji uprawnień (tampering pola role w JWT) zostaje bezwzględnie odrzucona przez weryfikację podpisu
  [PASS] Nieznana lub nieuprawniona rola w tokenie zostaje bezpiecznie znormalizowana do roli 'user' (Fail-Safe)
--- [BE-SEARCH-OPT-1] Szybkie wyszukiwanie towarów /api/fs/products/search (Oracle Index + SMB Direct) ---
  [PASS] Endpoint GET /api/fs/products/search jest zarejestrowany w Program.cs
  [PASS] Endpoint weryfikuje minimalną długość frazy (>= 2 znaki) i ogranicza limit wyników Math.Clamp
  [PASS] Zapytanie SQL wyszukiwania towarów w Oracle jest w pełni sparametryzowane (ochrona przed SQL Injection)
  [PASS] SearchProducts odrzuca zapytanie krótsze niż 2 znaki z wyjątkiem ArgumentException
  [PASS] ResolveProductFolderPath błyskawicznie odnajduje istniejący folder towaru na dysku SMB
  [PASS] ResolveProductFolderPath poprawnie oznacza brakujący folder na dysku SMB bez błędu
  [PASS] ResolveProductFolderPath neutralizuje próby Path Traversal w nazwie producenta
  [PASS] SearchProducts zwraca listę pasujących towarów
  [PASS] Zwrócony obiekt ProductSearchResultDto zawiera kompletne metadane (NTWR, Nazwa, Producent, RelativePath, FolderExists)
  [PASS] RelativePath w ProductSearchResultDto jest relatywna i nie ujawnia fizycznej ścieżki UNC
--- [BE-SEARCH-CACHE-1] Buforowanie pamięciowe RAM dla wyszukiwarki towarów ---
  [PASS] Wyszukiwarka towarów konfiguruje suwakowe wygasanie RAM cache (Sliding 5 min, Absolute 30 min)
  [PASS] Pierwsze zapytanie o towar pobiera dane i umieszcza w cache RAM
  [PASS] Drugie zapytanie o towar zwraca natychmiast zbuforowany obiekt z pamięci RAM (ReferenceEquals)
  [PASS] Klucz pamięci podręcznej jest znormalizowany i niewrażliwy na wielkość liter
  [PASS] Wywołanie ClearSearchCache() poprawnie inwaliduje bufor wyszukiwarki towarów

================================================================================
  WYNIK TESTÓW: WSZYSTKIE TESTY ZAKOŃCZONE SUKCESEM (93 passed, 0 failed)
================================================================================
```

---

## 🚀 7. Instrukcja Uruchomienia i Weryfikacji

### 7.1. Kompilacja Rozwiązania (.NET 9)
```powershell
dotnet build C:\Gemini\PIM\PIM.sln
```
*Oczekiwany wynik: Kompilacja powiodła się. 0 błędów, 0 ostrzeżeń.*

### 7.2. Uruchomienie Zestawów Testów Automatycznych
```powershell
# Testy backendowe (93 asercje bezpieczeństwa i poprawności biznesowej)
dotnet run --project C:\Gemini\PIM\tests\BackendTests\BackendTests.csproj

# Testy frontendowe (112 asercji poprawności i bezpieczeństwa klienta SPA)
dotnet run --project C:\Gemini\PIM\tests\FrontendTests\FrontendTests.csproj
```

### 7.3. Publikacja Produkcyjna na Serwerze IIS (Maszyna 2 - LAN Backend)
```powershell
dotnet publish C:\Gemini\PIM\PIM.Backend\PIM.Backend.csproj -c Release -o C:\Publish\PIM.Backend
```

Weryfikacja katalogu publikacji:
1. Brak plików `appsettings.Development.json` oraz `appsettings.Example.json`.
2. Brak plików symboli `*.pdb` (`DebugType = none`).
3. Plik `web.config` jest obecny z regułami blokady czasowników i `ipSecurity`.

### 7.4. Wymagane Zmienne Środowiskowe Puli Aplikacji (`PIM_Backend_Pool`)
- `ASPNETCORE_ENVIRONMENT` = `Production`
- `Backend__ApiKey` = `<Silny_Klucz_256bit_Wspolny_Z_Frontendem>`
- `Backend__JwtSecret` = `<Silny_Klucz_HMAC_SHA256_Min_32_Znaki>`
- `FileSystem__RootPath` = `\\srvfile\zasoby\Wspolne\PIM_TEST`
- `OracleDb__Host` = `192.168.100.4`
- `OracleDb__Port` = `1521`
- `OracleDb__ServiceName` = `polmhurt`
- `OracleDb__UserId` = `HURT`
- `OracleDb__Password` = `<Tajne_Haslo_Oracle>`

---

## 🏁 Podsumowanie dla Zespołu AI

- **Frontend Developer:** Błąd `HTTP 500` w `/raw` dla plików ze zdjęciami zawierającymi polskie znaki diakrytyczne został trwale wyeliminowany po stronie serwera. Nagłówek `Content-Disposition` jest w 100% zgodny z ASCII i standardem RFC 5987 / RFC 6266.
- **Claude Code QA (READ-ONLY):** Całość logiki backendowej v2.3.0 kompiluje się czysto, przechodzi 93 testy automatyczne (100% PASS), a wygenerowane nagłówki są w pełni odporne na błędy Kestrel `0x0118`. Kod jest gotowy do audytu bezpieczeństwa i zatwierdzenia go-live.
