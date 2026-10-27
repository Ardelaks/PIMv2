# 🏛️ Architektura Techniczna Systemu PIM (System Architecture Specification)

**Projekt:** PIM (Product Information Management)  
**Wersja dokumentu:** 2.3.0 (Naprawa i Utwardzenie Podglądu Plików Multimedialnych i Zdjęć — RFC 5987 / RFC 6266 Header Encoding oraz Kliencka Odporność Podglądu)  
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

#### 1.4.2. Wybrana Architektura Docelowa (Decyzja Architektoniczna ARCH-6)
Zatwierdzono **Model Hybrydowy Trójstopniowy (Oracle Index + SMB Direct Path Jump + Debounced Frontend)**:
1. **Stopień 1 — Dedykowany Endpoint `/api/fs/products/search`:** Zoptymalizowane zapytanie SQL do tabel `TWR` i `PRD` w Oracle z klauzulą `FETCH FIRST :limit ROWS ONLY` (< 15 ms).
2. **Stopień 2 — Bezpośrednie Mapowanie Ścieżki SMB (Direct Path Resolution):** Weryfikacja pojedynczego podfolderu towarowego na udziale SMB bez rekurencyjnego skanu (< 1 ms).
3. **Stopień 3 — Buforowanie Pamięciowe RAM i Debounce (300 ms):** Suwakowy cache w `IMemoryCache` (Sliding TTL 5 min, Absolute 30 min) oraz opóźnienie zapytań w UI.

---

### 1.5. Architektura Podglądu Plików Multimedialnych i Zdjęć (Image Preview Hardening & RFC 5987 / RFC 6266 Header Encoding)

#### 1.5.1. Geneza Problemu: Analiza Błędu 0x0118 w Kestrel (`blad_backend.txt`)
W logach produkcyjnych zarejestrowano powtarzający się błąd krytyczny podczas próby podglądu plików graficznych i zdjęć:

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

**Przyczyna Techniczna Awarii:**
1. W punkcie końcowym `GET /api/fs/raw` w pliku `PIM.Backend/Program.cs` linia 480 zastosowano bezpośrednią interpolację ciągu znaków:
   ```csharp
   context.Response.Headers.Append("Content-Disposition", $"inline; filename=\"{Path.GetFileName(validatedPath)}\"");
   ```
2. Gdy nazwa żądanego pliku zawiera polskie znaki diakrytyczne (np. `2433_ZDJĘCIE.png`, `50489_ZDJĘCIE.JPG`, `KOSZ_ŁĄKA.png`), interpolowany ciąg zawiera znaki Unicode spoza zakresu US-ASCII (np. znak `'Ę'` o kodzie `0x0118` / dziesiętnie 280).
3. Serwer **Kestrel** w .NET 9 ściśle egzekwuje standard protokołu HTTP/1.1 (RFC 7230 sekcja 3.2.4: *Header Field Values*), zgodnie z którym wartości nagłówków HTTP mogą składać się wyłącznie z widzialnych znaków ASCII (kody od `0x20` do `0x7E`).
4. Wykrycie znaku `0x0118` natychmiast powoduje rzucenie `InvalidOperationException` przez metodę Kestrel `ThrowInvalidHeaderCharacter`.
5. W konsekwencji endpoint `/raw` przerywa przetwarzanie, przechwytuje wyjątek i zwraca do bramki `PIM.Frontend` status `HTTP 500 Internal Server Error` z ciałem JSON `{"success": false, "message": "Błąd odczytu pliku z serwera...", "errorId": "..."}`.
6. Co gorsza, po stronie klienta (`app.js`), funkcja `renderFilePreview` w bloku `kind === 'image'` nie weryfikowała statusu `res.ok`, lecz natychmiast wykonywała `await res.blob()`. W rezultacie obiekt JSON błędu 500 był konwertowany na Blob i wstrzykiwany jako źródło obrazka (`previewImg.src = activeMediaObjectUrl`), powodując wyświetlenie uszkodzonego / pustego podglądu zamiast czytelnego komunikatu o błędzie.

#### 1.5.2. Standard RFC 6266 oraz RFC 5987: Bezpieczne Kodowanie Nagłówków HTTP
Zgodnie z oficjalnymi specyfikacjami IETF:
* **RFC 6266 ("Use of the Content-Disposition Header Field in HTTP")**: Określa, w jaki sposób nagłówek `Content-Disposition` powinien przekazywać nazwy plików zawierające znaki międzynarodowe / Unicode.
* **RFC 5987 ("Character Set and Language Encoding for HTTP Header Field Parameters")**: Definiuje mechanizm podwójnego parametru:
  1. `filename="<safe_ascii_fallback>"` — wersja zgodna z 7-bitowym ASCII dla starszych parserów i nagłówków Kestrel.
  2. `filename*=UTF-8''<url_encoded_value>` — pełna, poprawnie zakodowana procentowo (Percent-Encoding) nazwa w UTF-8, którą odczytują wszystkie nowoczesne przeglądarki (Edge, Chrome, Firefox).

Przykład prawidłowo sformatowanego nagłówka dla pliku `2433_ZDJĘCIE.png`:
```http
Content-Disposition: inline; filename="2433_ZDJ_CIE.png"; filename*=UTF-8''2433_ZDJ%C4%98CIE.png
```
W powyższym nagłówku **wszystkie znaki należą do dozwolonego zbioru US-ASCII**, dzięki czemu Kestrel nigdy nie rzuca wyjątku, a przeglądarka pobiera lub renderuje plik z pełną oryginalną nazwą `2433_ZDJĘCIE.png`.

#### 1.5.3. Architektura Rozwiązania Po Stronie Backend API
W ASP.NET Core platforma udostępnia dedykowany, sprawdzony typ nagłówkowy: `Microsoft.Net.Http.Headers.ContentDispositionHeaderValue`:

```csharp
// Prawidłowa implementacja w PIM.Backend/Program.cs:
var contentDisposition = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline");
contentDisposition.SetHttpFileName(Path.GetFileName(validatedPath));
context.Response.Headers.ContentDisposition = contentDisposition.ToString();
```

Metoda `SetHttpFileName`:
1. Automatycznie sprawdza, czy nazwa pliku zawiera znaki non-ASCII.
2. Tworzy parametr `FileName` z bezpiecznym zamiennikiem ASCII.
3. Tworzy parametr `FileNameStar` ze ściśle sformatowanym kodowaniem `UTF-8''...` zgodnym z RFC 5987.
4. Generuje wynikowy string w 100% legalny dla parsera Kestrel.

#### 1.5.4. Odporność i Obsługa Błędów Po Stronie Interfejsu Użytkownika (Frontend Fail-Safe)
W pliku `PIM.Frontend/wwwroot/js/app.js` funkcja `renderFilePreview` zostaje zabezpieczona pod kątem odporności na błędy sieciowe i odpowiedzi serwera:
1. **Weryfikacja `res.ok` przed deserializacją binarnego strumienia:**
   - Zarówno dla obrazów (`kind === 'image'`), jak i wideo (`kind === 'video'`) oraz audio (`kind === 'audio'`), kod weryfikuje `if (!res.ok)`.
   - W przypadku statusu błędu (401, 403, 404, 500) interfejs natychmiast wywołuje `showEmptyPreview(...)` z kodem błędu, nie tworząc uszkodzonego Bloba z treści błędu JSON.
2. **Obsługa błędów dekodowania (`previewImg.onerror`):**
   - Dodanie zabezpieczenia na wypadek, gdyby plik graficzny na serwerze był uszkodzony binarnie.
3. **Zarządzanie cyklem życia zasobów pamięci (Memory Lifecycle):**
   - Wywołanie `URL.revokeObjectURL(activeMediaObjectUrl)` przed utworzeniem nowego adresu i przy zamykaniu podglądu (`hideAllPreviews`), zapobiegając wyciekom pamięci przeglądarki przy intensywnym przeglądaniu galerii zdjęć.

---

## 🏗️ 2. Topologia Sieciowa, Stos Technologiczny i Konfiguracja IIS

### 2.1. Schemat Topologii Dwumaszynowej

```mermaid
flowchart TD
    subgraph Internet_Intranet["Przeglądarki Użytkowników (Strefa Korporacyjna)"]
        UserBrowser["Przeglądarka Klienta (SPA)\n- Ciasteczko __Host-pim (HttpOnly, Secure, SameSite=Strict)\n- Nagłówek CSRF X-Requested-With: pim\n- Statyczny Badge Roli (Administrator / Użytkownik)\n- Szybkie Wyszukiwanie Towaru z Debounce 300ms\n- Podgląd PDF w <iframe> via URL.createObjectURL(blob)\n- Podgląd Obrazów w <img> z weryfikacją res.ok i RFC 5987"]
    end

    subgraph Machine1["Maszyna 1: Serwer Brzegowy DMZ (PIM.Frontend)"]
        FE_IIS["IIS 10.0 (Port 443 HTTPS)\n- Pula: PIM_Frontend_Pool (ApplicationPoolIdentity)\n- Statyczny Web Server (wwwroot/index.html + js/app.js)\n- Nagłówki CSP: default-src 'self'; img-src 'self' blob: data:;\n- Multi-tier Rate Limiting (login: 20/min, search: 60/min, global: 600/min)\n- HTTP-Only Cookie ➔ Bearer JWT Translation\n- CSRF Header Validation (X-Requested-With: pim)\n- Przekazywanie nagłówków Content-Disposition RFC 5987"]
    end

    subgraph Machine2["Maszyna 2: Serwer Aplikacji i Danych LAN (PIM.Backend)"]
        BE_IIS["IIS 10.0 (Port 443 HTTPS - Wewnętrzny IP Maszyny 2)\n- Pula: PIM_Backend_Pool (Domenowe gMSA: DOMENA\\svc-pim-api$)\n- Constant-Time ApiKey Auth (X-API-Key)\n- Trusted Client IP Resolver (X-PIM-Client-IP)\n- JWT HS256 Token Engine (Niezmienna rola: claim 'role')\n- Fast Product Search Engine (/api/fs/products/search)\n- In-Memory RAM Product Cache (Sliding TTL 5 min)\n- Direct Path Resolver dla SMB (brak rekurencyjnego skanu)\n- Strumieniowanie /api/fs/raw z RFC 5987 SetHttpFileName i Cache-Control: no-store"]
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
| **Interfejs Użytkownika (UI)** | HTML5, Vanilla JavaScript (ES6+), Tailwind CSS | Standalone | Responsywny interfejs SPA, statyczny badge roli, debounced search, odporny podgląd multimediów |
| **Podgląd Obrazów i Zdjęć** | HTML5 `<img>` + Blob URL z RFC 5987 | W3C / HTML5 | Bezpieczny podgląd zdjęć produktowych (`.png`, `.jpg`, `.jpeg`, `.webp`) z obsługą znaków diakrytycznych |
| **Podgląd Dokumentów PDF** | Przeglądarkowy silnik PDF w `<iframe>` + Blob URL | W3C / HTML5 | Bezpieczny podgląd w odizolowanym kontenerze z dynamicznym tworzeniem i zwalnianiem pamięci Blob |
| **Sanityzacja HTML (Client)** | DOMPurify | 3.2.4 | Ścisła sanityzacja opisów towarów i dokumentów Office w trybie Fail-Closed |
| **Komponenty Podglądu Office / Kod** | Mammoth.js, SheetJS, Prism.js | Lokalne biblioteki | Renderowanie formatów Office i plików źródłowych |
| **Serwer Aplikacji (Backend API)** | ASP.NET Core Web API | .NET 9.0 | Logika biznesowa, szybka wyszukiwarka towarowa, autoryzacja BFLA, kwarantanna uploadu, bezpieczne nagłówki HTTP |
| **Formatowanie Nagłówków HTTP** | Microsoft.Net.Http.Headers | Wbudowane (.NET 9) | Kodowanie nagłówków Content-Disposition zgodnie z RFC 5987 / RFC 6266 |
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

## 🔐 3. Schematy Przepływu Danych, Uwierzytelniania i Obsługi Plików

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
    Note over BE: 1. Weryfikacja X-API-Key i JWT<br/>2. ValidateAndResolvePath (ochrona Path Traversal)<br/>3. EnsureVisibleTo (sprawdzenie BFLA dla roli user)<br/>4. GetMimeType -> 'application/pdf'<br/>5. SetHttpFileName -> RFC 5987 Content-Disposition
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
    BE-->>FE: HTTP 200 OK<br/>[{"ntwr": "100234", "name": "ZAWÓR KULOWY DN25", "producer": "BOSCH", "relativePath": "\\BOSCH\\100234_ZAWOR", "folderExists": true}]
    FE-->>JS: HTTP 200 OK (Lista pasujących towarów)
    JS-->>Użytkownik: Wyświetlenie listy dopasowań w czasie < 40 ms!<br/>Kliknięcie natychmiast przenosi do folderu towaru.
```

### 3.4. Przebieg Bezpiecznego Strumieniowania i Podglądu Zdjęć ze Znakami Diakrytycznymi (RFC 5987 / RFC 6266)

```mermaid
sequenceDiagram
    autonumber
    actor Użytkownik as Przeglądarka Klienta (SPA)
    participant JS as Moduł Kliencki (app.js)
    participant Img as Kontener <img id="preview-img">
    participant FE as PIM.Frontend (DMZ Gateway)
    participant BE as PIM.Backend (Core API)
    participant SMB as Udział Sieciowy SMB

    Użytkownik->>JS: Wybór pliku ze zdjęciem (np. 2433_ZDJĘCIE.png)
    Note over JS: 1. hideAllPreviews()<br/>2. Revoke poprzedniego URL.revokeObjectURL()<br/>3. previewImg.src = ''
    JS->>FE: GET /api/fs/raw?path=\ADIS\2433_KOSZ\2433_ZDJĘCIE.png<br/>Cookie: __Host-pim=ey...
    Note over FE: Weryfikacja sesji, doklejenie Authorization: Bearer, X-API-Key
    FE->>BE: GET /api/fs/raw?path=... (HTTPS)
    Note over BE: 1. ValidateAndResolvePath + EnsureVisibleTo<br/>2. GetMimeType -> 'image/png'<br/>3. cd = new ContentDispositionHeaderValue("inline")<br/>4. cd.SetHttpFileName("2433_ZDJĘCIE.png")<br/>-> Generuje bezpieczny ASCII fallback + RFC 5987 filename*<br/>5. Brak wyjątku 0x0118 w Kestrel!
    BE->>SMB: Bezpośredni odczyt strumienia pliku z udziału sieciowego
    SMB-->>BE: Strumień binarny pliku PNG
    BE-->>FE: HTTP 200 OK<br/>Content-Type: image/png<br/>Content-Disposition: inline; filename="2433_ZDJ_CIE.png"; filename*=UTF-8''2433_ZDJ%C4%98CIE.png<br/>Cache-Control: no-store, no-cache, must-revalidate<br/>X-Content-Type-Options: nosniff
    FE-->>JS: HTTP 200 OK (strumień binarny obrazu)
    Note over JS: 1. Weryfikacja odporności: if (!res.ok) throw ...<br/>2. Pobranie Bloba: await res.blob()<br/>3. activeMediaObjectUrl = URL.createObjectURL(blob)<br/>4. previewImg.src = activeMediaObjectUrl
    JS->>Img: Ładowanie źródła obrazu
    Img-->>Użytkownik: Prawidłowe i błyskawiczne wyrenderowanie podglądu zdjęcia!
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

#### 3. `GET /api/fs/products/search?q={query}&limit={limit}` (Szybkie Wyszukiwanie Towaru)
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

#### 7. `GET /api/fs/raw?path={relativePath}` (Bezpieczne Strumieniowanie i Podgląd Plików)
- **Dostęp:** Wymaga ważnej sesji + sprawdzenie `EnsureVisibleTo`.
- **Kontrakt Strumieniowania dla Plików Bezpiecznych Inline (`inlineSafeExtensions`):**
  - Dotyczy rozszerzeń: `.pdf`, `.jpg`, `.jpeg`, `.png`, `.webp`, `.gif`, `.tif`, `.tiff`, `.txt`, `.csv`, `.json`, `.mp3`, `.mp4`, `.webm`.
  - **Nagłówek `Content-Type`:** Właściwy typ MIME pliku (np. `image/png`, `image/jpeg`, `application/pdf`, `video/mp4`).
  - **Nagłówek `Content-Disposition` (Standard RFC 5987 / RFC 6266):**
    ```http
    Content-Disposition: inline; filename="<safe_ascii_name>"; filename*=UTF-8''<url_encoded_utf8_name>
    ```
    *Wymuszone użycie `Microsoft.Net.Http.Headers.ContentDispositionHeaderValue` z metodą `SetHttpFileName`, gwarantujące brak znaków non-ASCII (eliminacja błędu 0x0118 w Kestrel).*
  - **Nagłówek `X-Content-Type-Options`:** `nosniff`
  - **Nagłówek `Content-Security-Policy`:** `sandbox; default-src 'none'`
  - **Nagłówek `Cache-Control`:** `no-store, no-cache, must-revalidate`
  - **Obsługa Range:** `enableRangeProcessing: true` (umożliwia przewijanie wideo, audio oraz stronicowanie PDF ze statusem `HTTP 206 Partial Content`).
- **Kontrakt dla Plików Poza Białą Listą:**
  - Wymuszone bezpieczne pobieranie jako załącznik (`Content-Disposition: attachment; filename=...`, typ `application/octet-stream`).
- **Kody błędów:**
  - `401 Unauthorized` (Brak lub wygaśnięcie sesji).
  - `403 Forbidden` (Brak uprawnień do pliku, np. katalog `ARCHIWUM` dla zwykłego użytkownika).
  - `404 Not Found` (Plik nie istnieje — zwrot z obiektem JSON `{"success": false, "message": "Żądany plik nie został odnaleziony."}`).
  - `500 Internal Server Error` (Awaria odczytu I/O z udziału SMB — logowana z unikalnym 8-znakowym `errorId`).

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

### 5.2. Standard Bezpieczeństwa Podglądu Obrazów i Multimedialnych (Image Preview Hardening)
1. **Formatowanie Nagłówka `Content-Disposition` (Backend):**
   - Zakaz jakiejkolwiek bezpośredniej konkatenacji lub interpolacji stringów z surową nazwą pliku w nagłówkach HTTP.
   - Bezwzględny wymóg używania metody `SetHttpFileName` z biblioteki `Microsoft.Net.Http.Headers`, która generuje format RFC 5987 / RFC 6266:
     ```csharp
     var cd = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline");
     cd.SetHttpFileName(Path.GetFileName(validatedPath));
     context.Response.Headers.ContentDisposition = cd.ToString();
     ```
2. **Kliencka Odporność Podglądu w `app.js` (Frontend):**
   - W sekcjach `kind === 'image'`, `kind === 'video'`, `kind === 'audio'` w funkcji `renderFilePreview`:
     ```javascript
     const res = await authenticatedFetch(rawUrl);
     if (!res.ok) {
         showEmptyPreview(`Błąd podglądu obrazu (status ${res.status})`);
         return;
     }
     const blob = await res.blob();
     if (activeMediaObjectUrl) URL.revokeObjectURL(activeMediaObjectUrl);
     activeMediaObjectUrl = URL.createObjectURL(blob);
     previewImg.src = activeMediaObjectUrl;
     previewImageContainer.classList.remove('hidden');
     ```
   - Rejestracja obsługi błędu dekodowania `previewImg.onerror = () => { showEmptyPreview("Błąd ładowania obrazu"); };`.
   - Resetowanie `previewImg.src = ''` oraz zwalnianie `URL.revokeObjectURL` w `hideAllPreviews()`.

### 5.3. Standard Niezmienności Ról w Sesji (Brak Przełączania Ról)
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

### 5.4. Standard Bezpieczeństwa i Wydajności Zapytań Oracle (Search Security)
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

### 6.1. Zadania dla Backend Developera (Gemini Backend Dev)
1. **Wdrożenie RFC 5987 / RFC 6266 Header Encoding w `/api/fs/raw` (`BE-IMAGE-PREVIEW-1`):**
   - W pliku `PIM.Backend/Program.cs` zastąpić linię 480:
     ```csharp
     var cd = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline");
     cd.SetHttpFileName(Path.GetFileName(validatedPath));
     context.Response.Headers.ContentDisposition = cd.ToString();
     ```
   - Upewnić się, że nagłówek `Content-Disposition` dla plików zawierających polskie znaki diakrytyczne (np. `2433_ZDJĘCIE.png`) nie zawiera bajtów spoza US-ASCII i nie rzuca `InvalidOperationException: Invalid non-ASCII or control character in header: 0x0118`.
2. **Rozbudowa Zestawu Testów Backendowych (`BE-IMAGE-TEST-1`):**
   - W `tests/BackendTests/Program.cs` zaktualizować metodę `TestBE_RAW_ObslugaBledowStrumieniowania` oraz dodać asercje testujące:
     - Poprawne generowanie nagłówka `Content-Disposition` przez `SetHttpFileName` dla nazw zawierających polskie znaki diakrytyczne (`Ę`, `Ó`, `Ą`, `Ś`, `Ł`, `Ż`, `Ź`, `Ć`, `Ń`).
     - Potwierdzenie, że string nagłówka zawiera wyłącznie znaki z zakresu US-ASCII (brak znaków > 127).
     - Weryfikację obecności parametru `filename*` z kodowaniem UTF-8 (np. `filename*=UTF-8''...`).

### 6.2. Zadania dla Frontend Developera (Gemini Frontend Dev)
1. **Odporność Kliencka Podglądu Mediów w `app.js` (`FE-IMAGE-PREVIEW-1`):**
   - W `PIM.Frontend/wwwroot/js/app.js` w funkcji `renderFilePreview`:
     - Dla `kind === 'image'`: dodać sprawdzenie `if (!res.ok) { showEmptyPreview(`Błąd podglądu obrazu (status ${res.status})`); return; }`.
     - Dla `kind === 'video'` oraz `kind === 'audio'`: dodać identyczne asercje `if (!res.ok)`.
     - Zarejestrować listener błędu obrazu `previewImg.onerror` zapobiegający wyświetlaniu ikon uszkodzonego pliku.
     - Zagwarantować czyszczenie `activeMediaObjectUrl` w `hideAllPreviews()`.
2. **Aktualizacja i Rozszerzenie Testów Frontendowych (`FE-IMAGE-TEST-1`):**
   - W `tests/FrontendTests/Program.cs` dodać testy weryfikujące:
     - Obecność sprawdzania `res.ok` dla podglądu obrazów (`kind === 'image'`), audio i wideo.
     - Prawidłowe zwalnianie zasobów Blob URL przy zamykaniu podglądu.

### 6.3. Zadania dla Audytora Security & QA (Claude Code QA - READ-ONLY)
1. **Weryfikacja Podglądu Plików ze Znakami Diakrytycznymi (`QA-AUD-4`):**
   - Przetestowanie endpointu `/api/fs/raw` ze ścieżkami z pliku `blad_backend.txt` (np. `\271_ADIS WARCHOŁ\2433_KOSZ PLECIONY 1.2KG PODŁUŻNY\2433_ZDJĘCIE.png`).
   - Potwierdzenie braku błędów `0x0118` w logach serwera Kestrel.
   - Weryfikacja nagłówków odpowiedzi HTTP (obecność `X-Content-Type-Options: nosniff`, `Content-Security-Policy: sandbox; default-src 'none'`, `Cache-Control: no-store` oraz prawidłowo sformatowanego `Content-Disposition`).
2. **Weryfikacja Odporności Klienckiej UI:**
   - Symulacja błędu 404/500 przy odpytywaniu obrazu i potwierdzenie, że UI wyświetla czytelny komunikat błędu zamiast zepsutej ramki obrazu.
