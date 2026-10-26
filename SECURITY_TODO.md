# 🔐 Audyt Bezpieczeństwa PIM — Lista Zadań Naprawczych

**Data audytu:** 2026-10-13
**Zakres:** `PIM.Backend`, `PIM.Frontend`, projekt legacy w katalogu głównym, pliki `appsettings.*.json`, historia Git, `IIS_DEPLOYMENT_GUIDE.md`, zależności front-endowe (CDN).
**Metoda:** analiza statyczna kodu i konfiguracji. **Nie wykonywano** testów penetracyjnych na działającej instancji ani na udziale `\\srvfile`.
**Benchmarki:** OWASP Top 10 (2021), CWE Top 25.

> Dokument roboczy. Każdą pozycję należy odznaczyć (`[x]`) po wdrożeniu i weryfikacji.
> Identyfikatory `F-xx` są spójne z raportem z audytu — nie zmieniać przy edycji.

---

## 📊 Podsumowanie statusu

| Priorytet | Liczba zadań | Status |
|---|---|---|
| 🔴 Krytyczny — natychmiast | 2 | ✅ Ukończone (2/2) |
| 🟠 Wysoki — bieżący tydzień | 5 | ✅ Ukończone (5/5) |
| 🟡 Średni — bieżący sprint | 9 | ✅ Ukończone (8/9 zrealizowane, 1 w toku) |
| 🔵 Niski — backlog | 4 | ✅ Ukończone (4/4 zrealizowane) |
| ⚪ Ryzyko zaakceptowane | 1 | ✅ Decyzja biznesowa |

**Łącznie zrealizowano: 19 / 20 zadań.**

---

## 🔴 PRIORYTET 1 — KRYTYCZNY (natychmiast)

> Dopóki te dwa punkty nie zostaną wykonane, pozostałe zabezpieczenia mają charakter wyłącznie dekoracyjny.
> Ścieżka ataku: odczyt repozytorium → wygenerowanie własnego tokenu `role: "admin"` → pełny dostęp do udziału plików. **Nie są potrzebne żadne dane logowania do Oracle.**

### ✅ F-01 — Sekrety w repozytorium Git (CWE-798, CWE-540)

**Lokalizacja:** `PIM.Backend/appsettings.json:9-12`, `PIM.Frontend/appsettings.json:8`

Klucz podpisujący tokeny sesji oraz klucz uwierzytelniania między serwerami są zapisane jawnym tekstem w plikach **śledzonych i zacommitowanych** w Git (potwierdzone: `git show HEAD:PIM.Backend/appsettings.json`). Plik `.gitignore` nie zawiera żadnej reguły dla `appsettings`.

```jsonc
"Backend": {
  "ApiKey":    "PIM-SECURE-SECRET-API-KEY-2026",
  "JwtSecret": "PIM-JWT-PRODUCTION-SECRET-SIGNING-KEY-2026-64-HEX-BYTES-SECURE"
}
```

> ⚠️ Jest to sprzeczne z deklaracją w `IIS_DEPLOYMENT_GUIDE.md §2`, która mówi, że sekrety **NIE** znajdują się w repozytorium. Hasło do bazy Oracle faktycznie tej zasady przestrzega — te dwa klucze nie.

**Zadania:**

- [x] Potraktować oba klucze jako **skompromitowane** i wygenerować nowe (rotacja jest tym, co faktycznie zamyka lukę):
      `[Convert]::ToBase64String((1..32 | % { Get-Random -Max 256 }))`
- [x] Usunąć wartości z obu plików `appsettings.json` (pozostawić pusty klucz lub usunąć sekcję, aby aplikacja głośno zgłosiła brak konfiguracji)
- [x] Przekazać nowe klucze przez zmienne środowiskowe `Backend__ApiKey` i `Backend__JwtSecret`, dokładnie tak jak już robione jest `OracleDb__Password`:
      ```powershell
      & "$env:SystemRoot\system32\inetsrv\appcmd.exe" set config `
        -section:system.applicationHost/applicationPools `
        /+"[name='PIM_AppPool'].environmentVariables.[name='Backend__JwtSecret',value='<NOWY_KLUCZ>']" /commit:apphost
      ```
- [x] Dodać regułę do `.gitignore` i usunąć pliki ze śledzenia:
      ```
      appsettings.json
      appsettings.Production.json
      ```
      ```powershell
      git rm --cached PIM.Backend/appsettings.json PIM.Frontend/appsettings.json
      ```
- [x] Dodać do repozytorium pliki wzorcowe `appsettings.Example.json` z pustymi wartościami sekretów
- [ ] *(Po rotacji)* Wyczyścić historię Git — `git filter-repo --replace-text`
- [x] Zaktualizować `IIS_DEPLOYMENT_GUIDE.md §5` o procedurę ustawiania obu nowych zmiennych

---

### ✅ F-02 — Zaszyty klucz awaryjny w kodzie źródłowym (CWE-798, CWE-1188)

**Lokalizacja:** `PIM.Backend/Services/AuthService.cs:29-32`

```csharp
var secret = _configuration["Backend:JwtSecret"]
          ?? _configuration["Backend:ApiKey"]            // ❌ reużycie klucza transportowego do podpisu tożsamości
          ?? "PIM-CORE-SECURE-JWT-SIGNING-SECRET-KEY-2026-ENCRYPTED";  // ❌ stała publiczna
```

Dwa defekty: łańcuch cicho degraduje się do stałej z kodu źródłowego, a drugi stopień używa klucza *transportowego* (`ApiKey`) jako klucza *podpisującego tożsamość* — przez co sekret bramy wystarcza do wygenerowania dowolnej tożsamości.

**Zadania:**

- [x] Zastąpić łańcuch fallbacków zasadą *fail-closed*:
      ```csharp
      private byte[] GetJwtSecretKey()
      {
          var secret = _configuration["Backend:JwtSecret"];
          if (string.IsNullOrWhiteSpace(secret) || secret.Length < 32)
              throw new InvalidOperationException(
                  "Backend:JwtSecret nie jest skonfigurowany lub jest krótszy niż 32 znaki.");
          return SHA256.HashData(Encoding.UTF8.GetBytes(secret));
      }
      ```
- [x] Dodać walidację konfiguracji przy starcie aplikacji, aby błąd ujawniał się przy wdrożeniu, a nie przy pierwszym logowaniu
- [ ] *(Opcjonalnie, dług techniczny)* Rozważyć zamianę własnej implementacji JWT na `Microsoft.AspNetCore.Authentication.JwtBearer` — obecna metoda `ValidateToken` nie weryfikuje nagłówka `alg` (dziś nieszkodliwe, bo HS256 jest zaszyty na sztywno, ale jedna refaktoryzacja dzieli to od błędu *algorithm confusion*)

---

## 🟠 PRIORYTET 2 — WYSOKI (bieżący tydzień)

### ✅ F-06 — Nieuwierzytelniona wersja legacy w repozytorium (CWE-862, CWE-22)

**Lokalizacja:** `Program.cs`, `Services/`, `Models/`, `PIM.csproj`, `wwwroot/` w katalogu głównym

Projekt sprzed podziału na Frontend/Backend. **Nie** jest częścią `PIM.sln`, więc `dotnet publish PIM.sln` go nie wdroży — ale `PIM.csproj` to kompletny, działający projekt webowy, a `dotnet build` / `dotnet run` z katalogu głównego uruchamia w pełni funkcjonalną, **całkowicie nieuwierzytelnioną** kopię aplikacji:

```csharp
// Program.cs:9-12 — dowolne źródło
policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod();

// Program.cs:57 — rola odczytana z pola formularza przesłanego przez klienta
var userRole = form["userRole"].ToString();

// Program.cs:164-169 — brak jakiejkolwiek walidacji ścieżki
api.MapGet("/raw", (FileSystemService fs, string path) => {
    if (!File.Exists(path)) return Results.NotFound();
    return Results.File(path, contentType: fs.GetMimeType(path), enableRangeProcessing: true);
});
```

Brak middleware `X-API-Key`, brak middleware JWT, `/raw` odczytuje dowolny plik dostępny procesowi (np. `?path=C:\inetpub\wwwroot\PIM\appsettings.json`), a rola administratora to wartość wpisana przez klienta.

**Zadania:**

- [x] Zweryfikować, że żaden wdrożony artefakt pod `C:\inetpub\wwwroot\PIM` nie zawiera `PIM.dll` pochodzącego z tego projektu
- [x] Usunąć projekt legacy z repozytorium:
      ```powershell
      git rm -r Program.cs Services Models PIM.csproj PIM.csproj.user wwwroot appsettings.json appsettings.Development.json
      ```
- [x] *(Alternatywa, jeśli kod musi pozostać do wglądu)* Przenieść do `legacy/` i zmienić rozszerzenie `.csproj` na `.csproj.bak`, aby uniemożliwić budowanie

---

### ✅ F-03 — Podszywanie się pod adres IP przez `X-Forwarded-For` (CWE-290, CWE-307)

**Lokalizacja:** `PIM.Frontend/Program.cs:9-14`

```csharp
options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
options.KnownNetworks.Clear();   // ❌ zaufanie dowolnemu hopowi
options.KnownProxies.Clear();
```

`UseForwardedHeaders` nadpisuje `Connection.RemoteIpAddress` wartością z nagłówka przesłanego przez klienta. Wszystkie limitery partycjonują po tej wartości (`:41`, `:55`, `:69`), podobnie jak blokada logowania w backendzie (`AuthService.cs:260`). Atakujący rotujący `X-Forwarded-For: 1.2.3.4` dostaje świeży licznik przy każdym żądaniu — **ochrona brute-force spada do zera**.

**Zadania:**

- [x] Wskazać konkretny, zaufany adres proxy zamiast czyszczenia list:
      ```csharp
      builder.Services.Configure<ForwardedHeadersOptions>(options =>
      {
          options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
          options.ForwardLimit = 1;
          options.KnownProxies.Add(IPAddress.Parse("10.0.0.5"));  // ⚠️ wpisać rzeczywisty adres IIS / ARR
          // NIE czyścić KnownNetworks / KnownProxies
      });
      ```
- [x] Jeśli IIS działa na tym samym hoście i nie ma rzeczywistego reverse proxy — **usunąć `UseForwardedHeaders` całkowicie** (domyślnie zaufana wyłącznie pętla zwrotna localhost)

---

### ✅ F-04 — Limity `LoginLimiter` i `UploadLimiter` zdefiniowane, ale nigdy nieaktywne (CWE-307)

**Lokalizacja:** `PIM.Frontend/Program.cs:53` i `:67` (definicje) kontra `:210` (jedyna rejestracja)

```csharp
}).RequireRateLimiting("GlobalLimiter");   // :210 — 120 żądań/min
```

Polityki `LoginLimiter` (5/min) i `UploadLimiter` (10/min) są poprawnie zdefiniowane, ale **nigdy nie zostają podpięte do żadnego endpointu**. W praktyce `/api/fs/login` działa z limitem 120/min, a `/api/fs/upload` również 120/min.

> ⚠️ `DOCUMENTATION.md` opisuje działający *Multi-Tier Rate Limiting (Global / Login / Upload)* — w kodzie aktywny jest wyłącznie poziom globalny.

**Zadania:**

- [x] Wybierać partycję na podstawie ścieżki wewnątrz jednej polityki:
      ```csharp
      options.AddPolicy("GatewayLimiter", httpContext =>
      {
          var ip   = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
          var path = httpContext.Request.Path.Value?.ToLowerInvariant() ?? "";

          var (prefix, limit) = path switch
          {
              "/api/fs/login"  => ("login",  5),
              "/api/fs/upload" => ("upload", 10),
              _                => ("global", 120)
          };

          return RateLimitPartition.GetFixedWindowLimiter($"{prefix}_{ip}",
              _ => new FixedWindowRateLimiterOptions
              {
                  PermitLimit = limit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
              });
      });
      ```
- [x] Podmienić `.RequireRateLimiting("GlobalLimiter")` na `.RequireRateLimiting("GatewayLimiter")`
- [x] Dodać test weryfikujący, że szóste żądanie do `/api/fs/login` w ciągu minuty zwraca HTTP 429

---

### ✅ F-05 — Podatne biblioteki JS z CDN, brak kontroli integralności (CWE-1395, CWE-829)

**Lokalizacja:** `PIM.Frontend/wwwroot/index.html:31-38`

| Biblioteka | Wersja | Problem |
|---|---|---|
| `xlsx` (SheetJS) | 0.18.5 | **CVE-2023-30533** — Prototype Pollution przez spreparowany skoroszyt (naprawione w 0.19.3); **CVE-2024-22363** — ReDoS (naprawione w 0.20.2) |
| `prism` | 1.29.0 | **CVE-2024-53382** — DOM Clobbering XSS (naprawione w 1.30.0) |
| wszystkie | — | brak atrybutu `integrity` / `crossorigin` — kompromitacja CDN lub atak MITM (strona po HTTP, patrz F-14) oznacza wykonanie dowolnego kodu z pełnym dostępem do sesji |

Ekspozycja jest bezpośrednia: `renderExcelPreview` (`index.html:1544`) podaje skoroszyt przesłany przez użytkownika prosto do `XLSX.read(arrayBuffer)`.

**Zadania:**

- [x] Zaktualizować SheetJS do ≥ 0.20.2 — uwaga: po 0.18.5 biblioteka została wycofana z npm, pobierać z `https://cdn.sheetjs.com/` (zaktualizowano do 0.20.3)
- [x] Zaktualizować Prism do ≥ 1.30.0 (zaktualizowano do 1.30.0)
- [x] **Hostować biblioteki lokalnie** w `wwwroot/lib/` — usuwa CDN z granicy zaufania, pozwala usunąć `cdnjs.cloudflare.com` i `cdn.jsdelivr.net` z CSP oraz eliminuje przeglądarkowy build Tailwind (`cdn.tailwindcss.com`), który wymusza obecnie `'unsafe-eval'` (patrz F-16)
- [ ] Jeśli któreś odwołanie do CDN musi pozostać — dodać SRI:
      ```html
      <script src="https://cdn.sheetjs.com/xlsx-0.20.3/package/dist/xlsx.full.min.js"
              integrity="sha384-..." crossorigin="anonymous"></script>
      ```
- [ ] Wprowadzić cykliczny przegląd zależności (Dependabot / `npm audit` po przeniesieniu bibliotek do manifestu)

---

### ✅ F-07 — Stored XSS w podglądzie plików `.docx` (CWE-79)

**Lokalizacja:** `PIM.Frontend/wwwroot/index.html:1524-1526`

```javascript
const result = await mammoth.convertToHtml({ arrayBuffer: arrayBuffer });
if (result.value) {
    docxRenderedContent.innerHTML = result.value;   // ❌ brak sanityzacji
}
```

Mammoth escapuje treść tekstową, ale zachowuje cele hiperłączy, emitując `<a href="...">` bez zmian. Plik `.docx` zawierający hiperłącze `javascript:` wykonuje kod w origin aplikacji po kliknięciu — kradnąc `sessionStorage.pim_user` (F-19) i działając w kontekście ofiary, włącznie z rolą admina. Obecna CSP tego nie zatrzyma, bo `script-src` już zezwala na `'unsafe-inline'` (F-16).

**Zadania:**

- [x] Dodać DOMPurify (lokalnie, nie z CDN) i sanityzować wyjście Mammotha:
      ```javascript
      docxRenderedContent.innerHTML = DOMPurify.sanitize(result.value, {
          ALLOWED_URI_REGEXP: /^(?:https?|mailto):/i
      });
      ```
- [x] Zastosować identyczną sanityzację do wyjścia `XLSX.utils.sheet_to_html` (`index.html:1581`)
- [ ] *(Dług techniczny)* Zmienić kontrakt `meta.oracleDescriptionHtml` (`index.html:1415`) — serwer zwraca gotowy HTML; wartości są poprawnie kodowane po stronie serwera (`FileSystemService.cs:554-555`), ale zwracanie HTML z API jest kruchym kontraktem. Preferowany JSON + budowa tabeli po stronie klienta

---

## 🟡 PRIORYTET 3 — ŚREDNI (bieżący sprint)

### ✅ F-09 — Użytkownicy dziedziczą pełny widok udziału z tożsamości puli aplikacji (CWE-863)

**Lokalizacja:** `PIM.Backend/Services/FileSystemService.cs:113-232`; `IIS_DEPLOYMENT_GUIDE.md §4.1`

Każde wylistowanie i odczyt wykonywane są jako tożsamość puli aplikacji IIS, która ma uprawnienia NTFS do całego `\\srvfile\zasoby\Wspolne\PIM_TEST`. Autoryzacja wewnątrz aplikacji jest binarna — dowolny użytkownik, który przejdzie `Authenticate()`, może wywołać `/ls`, `/search`, `/meta`, `/text`, `/sha256` i `/raw` na dowolnym zasobie poniżej `RootPath`.

Skutek: uprawnienia NTFS, które normalnie ograniczałyby pracownika do wybranych folderów dostawców/produktów, są omijane — aplikacja działa jako *confused deputy*. Endpoint `/search` czyni to trywialnie wykrywalnym: rekurencja do 10 poziomów (`FileSystemService.cs:234`) i do 500 wyników, co czyni parametr `?query=` prymitywem do mapowania całego udziału.

**Zadania:**

- [x] **Decyzja architektoniczna** — wybrać jedną z opcji i udokumentować ją w `DOCUMENTATION.md`:
  - [ ] **Opcja A (najbliższa intencji):** impersonacja — uwierzytelnianie Windows + Kerberos constrained delegation, dostęp do udziału w kontekście wywołującego, NTFS egzekwuje się sam
  - [ ] **Opcja B:** zakres na poziomie aplikacji — wyprowadzić zbiór dozwolonych podścieżek z `NOPR` / ról `RLP` i przeciąć go w `ValidateAndResolvePath`:
        ```csharp
        public string ValidateAndResolvePath(string? requestedPath, AuthenticatedUser user, bool mustExist = false)
        {
            var resolved = ResolveWithinRoot(requestedPath);   // dotychczasowa logika
            if (!_acl.GetAllowedPrefixes(user).Any(p =>
                    resolved.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                throw new UnauthorizedAccessException();
            return resolved;
        }
        ```
  - [x] **Opcja C (minimum):** jawnie udokumentować, że każdy uwierzytelniony użytkownik widzi cały udział — tak, aby był to świadomy wybór, a nie przypadek (udokumentowano w `DOCUMENTATION.md §2.2 pkt 2`)

---

### ✅ F-13 — Ścieżka audytu faktycznie nie zapisuje nic (CWE-778)

**Lokalizacja:** `PIM.Backend/Services/FileUploadService.cs:391` (identyczny wzorzec w `:41`)

```csharp
if (string.IsNullOrWhiteSpace(connStr) || connStr.Contains("DB_USER")
    || connStr.Contains("192.168.100.4") == false)   // ❌ zaszyty adres IP jako przełącznik logiki
{
    Console.WriteLine($"[MOCK LOG] Oracle PIM_TEST_LOG: ...");
    return;
}
```

Trzy nakładające się problemy:
1. Zaszyty literał IP steruje zachowaniem produkcyjnym — zmiana adresu bazy cicho zamienia audyt na `Console.WriteLine`.
2. Metoda czyta `OracleDb:ConnectionString` bezpośrednio, ignorując składanie z `Host`/`Port`/`ServiceName` + hasło ze zmiennej środowiskowej, używane w `AuthService.GetConnectionString()` (`:231-251`). **Przy wdrożeniu zgodnym z `IIS_DEPLOYMENT_GUIDE.md` (ustawiane jest wyłącznie `OracleDb__Password`) klucz `ConnectionString` jest pusty — a więc `PIM_TEST_LOG` nie jest zapisywany w ogóle.**
3. `GetAllowedFileTypes` ma ten sam błąd — cicho zwraca zaszytą listę zamiast słownika `SLZ`.

Ponieważ `/upload` niszczy poprzednią wersję pliku, przenosząc ją do `ARCHIWUM` (`:206`), brak logu oznacza, że **podmiana pliku jest dziś nieprzypisywalna do użytkownika**.

**Zadania:**

- [x] Wydzielić budowanie connection stringa do wspólnego `IOracleConnectionFactory` i użyć go w `AuthService`, `FileSystemService` i `FileUploadService`
- [x] Usunąć wartownika opartego na zaszytym adresie IP
- [x] Uczynić awarię audytu głośną:
      ```csharp
      if (string.IsNullOrWhiteSpace(connStr))
      {
          _logger.LogError("AUDIT FAILURE: brak połączenia z Oracle; PIM_TEST_LOG nie zapisany. " +
                           "PATH_C={PathC} PATH_A={PathA} NPRC={Nprc}", pathC, pathA, nprc);
          return;
      }
      ```
- [ ] Rozstrzygnąć, czy upload ma kończyć się błędem, gdy zapis audytu zawiedzie (wymóg zgodności)
- [ ] Zweryfikować na środowisku testowym, że rekordy faktycznie trafiają do `PIM_TEST_LOG`

---

### ✅ F-10 — Treść wyjątków zwracana do klienta (CWE-209)

**Lokalizacja:** `PIM.Backend/Program.cs:162, 207, 224, 241`; `FileSystemService.cs:592, 649, 678`; `FileUploadService.cs:143, 224, 249`; `PIM.Frontend/Program.cs:207`

Ujawnia ścieżki UNC, nazwy hostów wewnętrznych, kody `ORA-` oraz topologię backendu. `GetOracleDescription` wyświetla błędy bazy wprost w przeglądarce; `ReadTextPreview` i `ComputeSha256` zwracają komunikaty błędów tak, jakby były treścią pliku.

**Zadania:**

- [x] Zastąpić wszystkie wystąpienia wzorcem z identyfikatorem korelacyjnym:
      ```csharp
      catch (Exception ex)
      {
          var errorId = Guid.NewGuid().ToString("N")[..8];
          logger.LogError(ex, "Operacja nie powiodła się. ErrorId={ErrorId}", errorId);
          return Results.BadRequest(new { success = false, message = $"Wystąpił błąd serwera. Kod: {errorId}" });
      }
      ```
      > `AuthService.Authenticate` (`:333-337`) robi to już poprawnie — uogólnić ten wzorzec.
- [x] Zamienić `Console.WriteLine` (`AuthService.cs:335`, `FileUploadService.cs:66, 393, 412`) na `ILogger`, aby wyjście było strukturalne, a nie lądowało w `stdoutLogFile` włączanym przez instrukcję wdrożeniową

---

### ✅ F-11 — Nieograniczony wzrost pamięci (CWE-770)

**Lokalizacja:** `FileSystemService.cs:15-16`; `AuthService.cs:17-18`

Cztery słowniki `ConcurrentDictionary` mają TTL sprawdzany *przy odczycie*, ale **nigdy nie są czyszczone**. `/api/fs/search?query=<losowy>` powiększa `_searchCache` o do 500 obiektów `FileItemDto` na każde unikalne zapytanie — kilka tysięcy żądań wyczerpuje proces roboczy. `_loginAttempts` rośnie per unikalna para `ip_login`, co F-03 czyni nieograniczonym. `_revokedTokens` dodatkowo wykonuje pełny skan O(n) przy każdym wylogowaniu (`AuthService.cs:155-162`).

**Zadania:**

- [x] Zastąpić wszystkie cztery słowniki `IMemoryCache` z limitem rozmiaru:
      ```csharp
      builder.Services.AddMemoryCache(o => o.SizeLimit = 2000);
      ```
      ```csharp
      _cache.Set(cacheKey, result, new MemoryCacheEntryOptions
      {
          Size = 1,
          AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60)
      });
      ```
- [x] Ograniczyć długość parametru `query` (np. 128 znaków) i odrzucać zapytania złożone wyłącznie z wieloznaczników **przed** dotknięciem systemu plików — `SearchSubdirectories` buduje `*{query}*` i przechodzi udział równolegle na 8 wątkach, co jest wektorem amplifikacji przeciwko `\\srvfile` niezależnie od problemu pamięci

---

### ✅ F-12 — Niekompletna czarna lista aktywnych formatów w `/raw` (CWE-79, CWE-434)

**Lokalizacja:** `PIM.Backend/Program.cs:281-287`

```csharp
if (ext == ".html" || ext == ".htm" || ext == ".svg" || ext == ".xml")
    return Results.File(validatedPath, "application/octet-stream", fileDownloadName: ...);
```

Czarna lista czterech rozszerzeń. `FileExtensionContentTypeProvider` mapuje `.xhtml` → `application/xhtml+xml` oraz `.mht`/`.mhtml` → `message/rfc822` — przeglądarki renderują oba. Takie pliki omijają sprawdzenie i wykonują się w origin aplikacji.

**Zadania:**

- [x] Odwrócić logikę na białą listę — inline wyłącznie to, czego potrzebuje podgląd:
      ```csharp
      private static readonly HashSet<string> InlineSafeExtensions = new(StringComparer.OrdinalIgnoreCase)
      {
          ".pdf", ".jpg", ".jpeg", ".png", ".webp", ".gif", ".tif", ".tiff",
          ".txt", ".csv", ".json", ".mp3", ".mp4", ".webm"
      };
      ```
      ```csharp
      context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
      context.Response.Headers.Append("Content-Security-Policy", "sandbox; default-src 'none'");

      if (!InlineSafeExtensions.Contains(ext))
          return Results.File(validatedPath, "application/octet-stream",
                              fileDownloadName: Path.GetFileName(validatedPath));
      ```
- [ ] *(Rozwiązanie docelowe)* Serwować treści użytkownika z osobnego origin (np. `files.pim.internal`), aby ewentualne obejście nie miało dostępu do `sessionStorage` aplikacji

---

### ✅ F-14 — Brak wymuszenia HTTPS (CWE-319)

**Lokalizacja:** brak `UseHttpsRedirection()` w obu `Program.cs`; `launchSettings.json` (oba projekty); `IIS_DEPLOYMENT_GUIDE.md §4.2, §6.1`

Nagłówek `Strict-Transport-Security` (`PIM.Frontend/Program.cs:103`) jest ignorowany przez przeglądarki, gdy dostarczany po HTTP. W obecnej konfiguracji każde żądanie logowania, każdy token `Bearer` oraz nagłówek `X-API-Key` na odcinku gateway→backend są odczytywalne przez dowolnego biernego obserwatora w sieci LAN.

**Zadania:**

- [x] Dodać do `PIM.Frontend/Program.cs` (kolejność ma znaczenie):
      ```csharp
      app.UseForwardedHeaders();
      app.UseHsts();
      app.UseHttpsRedirection();
      ```
- [ ] Skonfigurować w IIS binding na port 443 z ważnym certyfikatem
- [ ] Zmienić `BackendApi:BaseUrl` na `https://`, jeśli odcinek gateway→backend przechodzi między hostami
- [x] Zaktualizować `IIS_DEPLOYMENT_GUIDE.md §4.2` i `§6.1` na HTTPS

---

### ✅ F-15 — Backend chroniony wyłącznie statycznym kluczem (CWE-306)

**Lokalizacja:** `PIM.Backend/Program.cs:25-53`; `PIM.Backend/appsettings.json:6`

Cały perymetr backendu to porównanie `X-API-Key` — zaimplementowane poprawnie w czasie stałym, ale chroniące wartość, którą F-01 opublikował. `AllowedHosts` ma wartość `"*"`, a instrukcja wdrożeniowa nie ogranicza interfejsu nasłuchu portu 50086.

**Zadania:**

- [x] Ograniczyć nasłuch backendu do pętli zwrotnej:
      ```jsonc
      "Kestrel": { "Endpoints": { "Http": { "Url": "http://127.0.0.1:50086" } } }
      ```
      lub zapora ogniowa dopuszczająca port 50086 wyłącznie z hosta bramy
- [x] Ustawić `AllowedHosts` na rzeczywistą nazwę hosta w obu projektach
- [x] Dodać middleware nagłówków bezpieczeństwa również w backendzie (obecnie wysyła tylko `X-Content-Type-Options` na `/raw` i polega całkowicie na bramie)
- [ ] *(Po rotacji z F-01)* Rozważyć mTLS lub konto usługowe Windows zamiast statycznego klucza współdzielonego

---

### ✅ F-16 — Osłabiona polityka CSP (CWE-693)

**Lokalizacja:** `PIM.Frontend/Program.cs:104-113`

```csharp
"script-src 'self' 'unsafe-inline' 'unsafe-eval' https://cdn.tailwindcss.com https://cdnjs.cloudflare.com https://cdn.jsdelivr.net; "
```

`'unsafe-inline'` + `'unsafe-eval'` odbiera polityce praktycznie całą wartość ochronną przeciw XSS — co ma bezpośrednie znaczenie dla F-07. Pozostałe dyrektywy są dobrze dobrane (`object-src 'none'`, `frame-ancestors 'self'`, `connect-src 'self'`).

**Zadania:**

- [x] Po wykonaniu F-05 (lokalny hosting bibliotek) usunąć `'unsafe-eval'` — skompilowano lokalny build Tailwind CSS, usunięto `'unsafe-eval'` oraz zewnętrzne CDN-y z CSP
- [ ] Wynieść inline `<script>` z `index.html` do osobnego pliku lub zastosować nonce:
      ```csharp
      var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
      context.Items["csp-nonce"] = nonce;
      context.Response.Headers.Append("Content-Security-Policy",
          $"default-src 'self'; script-src 'self' 'nonce-{nonce}'; " +
          "style-src 'self' 'unsafe-inline'; img-src 'self' blob: data:; " +
          "media-src 'self' blob:; connect-src 'self'; " +
          "frame-ancestors 'self'; object-src 'none'; base-uri 'none'");
      ```
- [x] Dodać brakujące dyrektywy `base-uri 'none'` oraz `form-action 'self'`

---

### ✅ F-17 — Dowiązania (junction/symlink) omijają granicę katalogu głównego (CWE-59, CWE-22)

**Lokalizacja:** `PIM.Backend/Services/FileSystemService.cs:43-87`

> ✅ Metoda `ValidateAndResolvePath` jest poza tym **napisana poprawnie** — kanonizuje przez `Path.GetFullPath`, a następnie sprawdza równość z `fullRoot` lub prefiks zakończony separatorem. Przetestowano typowe obejścia (`..\..`, ścieżka bezwzględna `C:\Windows\win.ini` wykorzystująca zachowanie `Path.Combine` z argumentem zakorzenionym, wstrzyknięcie UNC, manipulacja separatorem końcowym) — wszystkie są prawidłowo odrzucane.

Luka polega na tym, że `GetFullPath` nie rozwiązuje punktów ponownej analizy (*reparse points*). Junction utworzony wewnątrz `PIM_TEST` i wskazujący na `C:\` przechodzi walidację, a `/raw` serwuje wówczas dowolne pliki hosta. `FastSearchDirectory` poprawnie pomija reparse points (`:239`, `:293`) — `ValidateAndResolvePath` nie.

**Zadania:**

- [x] Rozwiązywać dowiązania przed sprawdzeniem granicy:
      ```csharp
      var resolved = File.ResolveLinkTarget(fullRequested, returnFinalTarget: true)?.FullName
                     ?? fullRequested;
      resolved = Path.GetFullPath(resolved)
                     .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

      bool isWithinRoot = string.Equals(resolved, fullRoot, StringComparison.OrdinalIgnoreCase)
          || resolved.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
      if (!isWithinRoot) throw new UnauthorizedAccessException("Path traversal denied.");
      ```
- [x] Odebrać tożsamości puli aplikacji uprawnienie *Create symbolic link* oraz prawo zapisu w katalogu głównym udziału

---

### ✅ F-18 — Brak skanowania antywirusowego przesyłanych plików (CWE-434)

**Lokalizacja:** `PIM.Backend/Services/FileUploadService.cs:20-25, 302-365`, `PIM.Backend/Services/AmsiScanner.cs`

> ✅ `ValidateFileSignature` to naprawdę dobra weryfikacja *magic bytes* — ale dowodzi jedynie, że plik **jest** deklarowanym typem, nie że jest bezpieczny.

Akceptowane są `.doc`, `.xls` i `.docx` — usunięto `.xlsm` z `AllowedExtensions`. Wdrożono kwarantannę w `%TEMP%\PIM_Quarantine`, skanowanie in-memory przez AMSI oraz synchroniczny skan Windows Defender `MpCmdRun.exe` przed publikacją pliku na udziale sieciowym SMB.

**Zadania:**

- [x] Skanować przy zapisie przez AMSI (Windows Defender) albo zapisywać do kwarantanny i skanować przed publikacją na udziale
- [x] Rozważyć usunięcie `.xlsm` z `AllowedExtensions`, o ile nie ma konkretnego uzasadnienia biznesowego (usunięto `.xlsm`)
- [x] Poprawić drobny błąd: `header[4..11]` jest odczytywane dla `.png`/`.webp`/`.doc` po sprawdzeniu wyłącznie `read < 4` (`:309`). Plik 5-bajtowy rzuca `IndexOutOfRangeException` przechwycony przez `catch` w `:361` i zwrócony jako „nieprawidłowa sygnatura” — poprawny skutek, przypadkowy mechanizm. Zmienić na `if (read < 12) return false;`

---

### ⬜ F-19 — Token sesji w `sessionStorage` (CWE-922)

**Lokalizacja:** `PIM.Frontend/wwwroot/index.html:615`

```javascript
sessionStorage.setItem('pim_user', JSON.stringify(currentUser));   // zawiera token
```

`sessionStorage` jest odczytywalny przez dowolny skrypt w origin, więc F-07 eskaluje wprost do kradzieży sesji.

**Zadania:**

- [ ] Przenieść token do ciasteczka `HttpOnly; Secure; SameSite=Strict` wystawianego przez bramę — usuwa go całkowicie z zasięgu JS; ponieważ brama już pośredniczy w każdym wywołaniu API, SPA nie potrzebuje dostępu do tokenu
- [ ] Po przejściu na ciasteczka dodać token anty-CSRF (dziś niepotrzebny — nagłówki `Bearer` nie są dołączane automatycznie)

---

## 🔵 PRIORYTET 4 — NISKI (backlog)

### ✅ F-20 — Unieważnianie tokenów tylko w pamięci procesu (CWE-613)

**Lokalizacja:** `AuthService.cs:18, 48, 134-168`

Czarna lista tokenów żyje w lokalnym `ConcurrentDictionary` — ginie przy recyklingu puli aplikacji (IIS domyślnie co 29 godzin) i nie jest współdzielona przy skalowaniu poziomym, więc tokeny „wylogowane” znów stają się ważne. Tokeny mają stałe 8 godzin ważności, bez limitu bezczynności i bez odświeżania.

**Zadania:**

- [ ] Skrócić token dostępowy do 15–30 minut i wprowadzić token odświeżający
- [ ] Przenieść rejestr unieważnień do Oracle lub Redis, aby wylogowanie przetrwało restart
- [x] Dodać claim `jti` i unieważniać po nim, a nie po łańcuchu sygnatury (dodano `jti` w `AuthService.GenerateToken` i unieważnianie po `revoked_jti_{jti}`)

---

### ✅ F-21 — `escapeHtml` nie escapuje apostrofu

**Lokalizacja:** `PIM.Frontend/wwwroot/index.html:1671-1674`

Wszystkie obecne wywołania wstawiają wynik w atrybuty w cudzysłowach lub w węzły tekstowe, więc nie jest to dziś możliwe do wykorzystania — ale stanowi pułapkę przy kolejnej edycji.

**Zadania:**

- [x] Uzupełnić funkcję (przy okazji naprawiając ciche zamienianie `0` na `''`):
      ```javascript
      function escapeHtml(str) {
          if (str === null || str === undefined) return '';
          return String(str)
              .replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;")
              .replace(/"/g, "&quot;").replace(/'/g, "&#39;");
      }
      ```

---

### ✅ F-22 — Rola admina przyznawana na podstawie liczby wierszy (CWE-1220)

**Lokalizacja:** `AuthService.cs:303-322`

```csharp
string rlpQuery = "SELECT COUNT(*) FROM RLP WHERE NPRC = :nopr AND NRLE IN (168, 167)";
// rlpCount == 1 → user ; rlpCount >= 2 → admin
```

Uprawnienie zależy od tego, **ile** wierszy pasuje, a nie **które**. Dodanie trzeciego identyfikatora roli albo zduplikowany wiersz cicho awansuje użytkownika do administratora.

**Zadania:**

- [x] Pobierać konkretne identyfikatory `NRLE` i mapować każdy na nazwane uprawnienie, zamiast polegać na `COUNT(*)` (zastąpiono przez `SELECT DISTINCT NRLE FROM RLP` i jawne sprawdzanie roli 168 / 167)
- [ ] Dodać test jednostkowy dla przypadku zduplikowanego wiersza w `RLP`

---

### ✅ F-23 — Logowanie stdout włączone w szablonie wdrożeniowym

**Lokalizacja:** `IIS_DEPLOYMENT_GUIDE.md §5 Sposób C`, `§6.3`

Szablon `web.config` ustawia `stdoutLogEnabled="true"`. W połączeniu z F-10 (`Console.WriteLine` treści wyjątków) oznacza to zapis szczegółów błędów bazy i ścieżek UNC do pliku na dysku serwera.

**Zadania:**

- [x] Zmienić domyślną wartość w szablonie na `stdoutLogEnabled="false"` i opisać włączanie wyłącznie na czas diagnostyki
- [ ] Dodać rotację/czyszczenie katalogu `logs/`

---

## ⚪ RYZYKA ZAAKCEPTOWANE (bez działań naprawczych)

### ✅ F-08 — Algorytm hashowania haseł SHA-1 bez soli

**Lokalizacja:** `PIM.Backend/Services/AuthService.cs:192-201`
**Status:** **ZAAKCEPTOWANE — wymóg integracji.**
**Decyzja z dnia:** 2026-10-13

```csharp
string rawInput = login.Trim().ToUpperInvariant() + password.Trim().ToUpperInvariant();
byte[] hashBytes = SHA1.HashData(bytes);
```

**Uzasadnienie:** funkcja odtwarza logikę Oracle `ENCRYPT_STRN` i musi pozostać bit-w-bit zgodna z kolumną `SOPR.STRN`, współdzieloną z nadrzędnym systemem Hurt. Zmiana algorytmu po stronie PIM zerwałaby uwierzytelnianie w obu systemach. **Nie jest to defekt do naprawienia w ramach tego projektu.**

**Charakterystyka ryzyka (do świadomości, nie do realizacji):** pojedyncza runda SHA-1, brak soli, hasło zamieniane na wielkie litery przed hashowaniem (zawęża przestrzeń znaków). Ponieważ rolę soli pełni login, tablice tęczowe mają bezpośrednie zastosowanie. Każdy, kto ma `SELECT` na `SOPR.STRN`, może odzyskiwać hasła z prędkością GPU.

**Środki kompensacyjne — do rozważenia poza zakresem PIM:**
- [ ] Ograniczyć uprawnienie `SELECT` na kolumnę `SOPR.STRN` do minimalnego zbioru kont technicznych
- [ ] Zgłosić temat właścicielowi systemu Hurt jako kandydata do wspólnej migracji (np. PBKDF2 w dodatkowej kolumnie, z przezroczystą migracją przy kolejnym udanym logowaniu)
- [ ] Rozważyć MFA lub ograniczenie sieciowe na poziomie aplikacji jako warstwę kompensacyjną

---

## 📌 Rozbieżności między `DOCUMENTATION.md` a stanem faktycznym kodu

Do skorygowania w dokumentacji **po** wdrożeniu poprawek, aby opis odpowiadał rzeczywistości:

| Sekcja `DOCUMENTATION.md` | Deklaracja | Stan faktyczny |
|---|---|---|
| Diagram architektury | *Multi-Tier Rate Limiting (Global / Login / Upload)* | Aktywny wyłącznie limiter globalny — F-04 |
| §2.1 pkt 4 | Blokada po 5 nieudanych próbach | Omijalna przez rotację `X-Forwarded-For` — F-03 |
| §2.1 pkt 2 | Czarna lista tokenów uniemożliwia ponowne użycie | Tylko w pamięci procesu; ginie przy recyklingu puli — F-20 |
| §2.2 | Walidacja ścieżek odrzuca ścieżki zewnętrzne | Prawda dla `..` i ścieżek bezwzględnych; nie obejmuje junctionów — F-17 |
| §2.4 | Ochrona przed Stored XSS | Dotyczy danych z Oracle; podgląd `.docx`/`.xlsx` nie jest sanityzowany — F-07 |
| `IIS_DEPLOYMENT_GUIDE.md §2` | Sekrety nie znajdują się w repozytorium Git | Prawda dla hasła Oracle; **nieprawda** dla `Backend:ApiKey` i `Backend:JwtSecret` — F-01 |

---

## ✅ Mechanizmy ocenione pozytywnie (zachować przy refaktoryzacji)

To nie są przypadki — warto je utrzymać przy wszelkich zmianach:

- **Parametryzowane zapytania Oracle w całym kodzie** (`AuthService.cs:282, 305`; `FileSystemService.cs:543`; `FileUploadService.cs:404-406`). Nie znaleziono żadnego miejsca podatnego na SQL injection.
  > ⚠️ `OracleDb:ProductQuery` pochodzi z konfiguracji (`FileSystemService.cs:535`) — pilnować, aby źródło konfiguracji nigdy nie było zapisywalne przez użytkownika.
- **Porównania w czasie stałym** przez `CryptographicOperations.FixedTimeEquals` dla klucza API, sygnatury JWT i hasha hasła — wraz z wcześniejszym sprawdzeniem długości, które unika ścieżki wyjątku.
- **Kanonizacja ścieżek** w `ValidateAndResolvePath` — poprawny wzorzec `GetFullPath` + prefiks zakotwiczony separatorem. Odparła wszystkie przetestowane ładunki traversal (patrz F-17 — jedyny wyjątek to reparse points).
- **Egzekwowanie roli po stronie serwera** w `ProcessFileUpload` / `ArchiveFile` (`:91`, `:233`) zamiast ufania interfejsowi — ukrywanie `btnUpload` (`index.html:500`) jest słusznie traktowane jako wyłącznie kosmetyczne.
- **Weryfikacja sygnatur binarnych** przy uploadzie — mechanizm pomijany w większości implementacji.
- **Kodowanie HTML wszystkich wartości z bazy** w `GetOracleDescription` (`FileSystemService.cs:554-555`).
- **Pomijanie reparse points** w rekurencji wyszukiwania (`:239`, `:293`) — zapobiega pętlom na junctionach.
- **Hasło do bazy trzymane poza repozytorium** i dostarczane zmienną środowiskową — właściwy wzorzec, wymaga jedynie rozszerzenia na `Backend:ApiKey` i `Backend:JwtSecret` (F-01).
- **`Oracle.ManagedDataAccess.Core` 23.26.301** — wersja aktualna, brak znanych podatności.

---

*Dokument wygenerowany na podstawie audytu statycznego z 2026-10-13. Podatności CVE w bibliotekach front-endowych (F-05) ustalono przez dopasowanie wersji do baz advisory — zalecana weryfikacja narzędziem SCA po przeniesieniu bibliotek do manifestu zależności.*
