# Instrukcja Wdrożenia Aplikacji PIM na IIS

Niniejszy dokument opisuje krok po kroku proces konfiguracji i publikacji aplikacji PIM na serwerze z systemem Windows i serwerem IIS (Internet Information Services).

---

## 1. Wymagania wstępne na serwerze IIS

Przed wdrożeniem upewnij się, że na serwerze zainstalowano:
1. **Rola IIS** (Internet Information Services) wraz z obsługą WebSocket (jeśli wymagane).
2. **.NET 9.0 Hosting Bundle (ASP.NET Core Runtime + IIS Module)**:
   - Pobierz i zainstaluj z oficjalnej strony Microsoft: [.NET 9 Hosting Bundle](https://dotnet.microsoft.com/download/dotnet/9.0)
   - Po instalacji wykonaj restart IIS w konsoli PowerShell (Administrator):
     ```powershell
     net stop was /y
     net start w3svc
     ```
3. **Dostęp sieciowy do bazy Oracle:**
   - Serwer IIS musi mieć otwarty port `1521` do serwera Oracle `192.168.100.4`.
   - Test połączenia (PowerShell):
     ```powershell
     Test-NetConnection 192.168.100.4 -Port 1521
     ```

---

## 2. Architektura konfiguracji i sekretów

Wszystkie poufne parametry i klucze kryptograficzne są rozdzielone od kodu:
- **Konfiguracja ogólna** (`Host`, `Port`, `ServiceName`, `UserId`, `RootPath`): Zapisana w plikach `appsettings.json` (lub szablonach `appsettings.Example.json`).
- **Sekrety i klucze uwierzytelniania** (**NIE** znajdują się w repozytorium Git):
  1. `OracleDb__Password` – Hasło techniczne do bazy Oracle.
  2. `Backend__ApiKey` / `BackendApi__ApiKey` – Klucz uwierzytelniania wzajemnego Gateway (Frontend) ↔ Backend API (`X-API-Key`).
  3. `Backend__JwtSecret` – Klucz kryptograficzny HMAC-SHA256 (minimum 32 znaki / 256 bitów) do podpisywania tokenów sesji JWT w `PIM.Backend`.

Wszystkie powyższe sekrety są przekazywane przez zmienne środowiskowe procesu IIS (`environmentVariables`).

---

## 3. Publikacja aplikacji (Build / Publish)

Na maszynie deweloperskiej lub w procesie CI/CD wygeneruj paczkę wdrożeniową:

```powershell
# Z poziomu głównego katalogu projektu:
dotnet publish PIM.sln -c Release -o "C:\Publikacja\PIM"
```

Skopiuj zawartość folderu `C:\Publikacja\PIM` do docelowego folderu na serwerze IIS, np. `C:\inetpub\wwwroot\PIM`.

---

## 4. Konfiguracja w IIS Manager

1. **Utwórz Pulę Aplikacji (Application Pool):**
   - Nazwa: `PIM_AppPool`
   - .NET CLR Version: **Brak zarządzanego kodu (No Managed Code)**
   - Tryb potoku (Pipeline mode): **Zintegrowany (Integrated)**
   - W sekcji *Advanced Settings* -> *Process Model* -> *Identity* ustaw odpowiednie konto (np. `ApplicationPoolIdentity` lub konto domenowe z dostępem do zasobów sieciowych `\\\\srvfile\\zasoby\\...`).

2. **Dodaj Witrynę / Aplikację:**
   - Site name: `PIM`
   - Application pool: `PIM_AppPool`
   - Physical path: `C:\inetpub\wwwroot\PIM`
   - Skonfiguruj odpowiednie powiązania (Binding), np. port 80 / 443.

3. **Uprawnienia do katalogów:**
   - Nadaj użytkownikowi puli (np. `IIS AppPool\PIM_AppPool`) uprawnienia do odczytu katalogu `C:\inetpub\wwwroot\PIM`.
   - Jeśli aplikacja korzysta z zasobów sieciowych (SMB / udział sieciowy `\\\\srvfile\\zasoby\\Wspolne\\PIM_TEST`), upewnij się, że tożsamość Puli Aplikacji ma uprawnienia NTFS i dostęp sieciowy do tego udziału.

---

## 5. Bezpieczne przekazanie Sekretów i Kluczy na IIS

Aplikacja wymaga skonfigurowania zmiennych środowiskowych:
1. `OracleDb__Password` — Hasło do bazy danych Oracle.
2. `Backend__ApiKey` (dla Backend) oraz `BackendApi__ApiKey` (dla Frontend) — Współdzielony klucz API do komunikacji wewnętrznej.
3. `Backend__JwtSecret` — Klucz do podpisu tokenów sesji (minimum 32 znaki).

### Generowanie silnych kluczy kryptograficznych (PowerShell)
Przed wdrożeniem wygeneruj nowe unikalne klucze kryptograficzne:
```powershell
# Generowanie 256-bitowego losowego klucza Base64:
[Convert]::ToBase64String((1..32 | % { Get-Random -Max 256 }))
```

### Sposób A: Przypisanie zmiennych do Puli Aplikacji (Rekomendowane)
Zmienne są odizolowane i widoczne wyłącznie dla procesu danej puli aplikacji w IIS.

Otwórz PowerShell jako Administrator na serwerze i uruchom:
```powershell
# 1. Hasło Oracle (dla puli Backend):
& "$env:SystemRoot\system32\inetsrv\appcmd.exe" set config `
  -section:system.applicationHost/applicationPools `
  /+"[name='PIM_AppPool'].environmentVariables.[name='OracleDb__Password',value='<HASLO_ORACLE>']" /commit:apphost

# 2. Klucz wewnętrzny API dla Backend:
& "$env:SystemRoot\system32\inetsrv\appcmd.exe" set config `
  -section:system.applicationHost/applicationPools `
  /+"[name='PIM_AppPool'].environmentVariables.[name='Backend__ApiKey',value='<WYGENEROWANY_KLUCZ_API>']" /commit:apphost

# 3. Klucz podpisu tokenów JWT dla Backend:
& "$env:SystemRoot\system32\inetsrv\appcmd.exe" set config `
  -section:system.applicationHost/applicationPools `
  /+"[name='PIM_AppPool'].environmentVariables.[name='Backend__JwtSecret',value='<WYGENEROWANY_KLUCZ_JWT>']" /commit:apphost

# 4. Klucz wewnętrzny API dla Frontend (jeśli Frontend i Backend dzielą pulę lub mają osobne):
& "$env:SystemRoot\system32\inetsrv\appcmd.exe" set config `
  -section:system.applicationHost/applicationPools `
  /+"[name='PIM_AppPool'].environmentVariables.[name='BackendApi__ApiKey',value='<WYGENEROWANY_KLUCZ_API>']" /commit:apphost
```

### Sposób B: Konfiguracja w `web.config` na serwerze (lokalnie, poza gitem)
W pliku `web.config` na serwerze IIS:
```xml
<configuration>
  <system.webServer>
    <aspNetCore processPath="dotnet" arguments=".\PIM.Backend.dll" stdoutLogEnabled="false" stdoutLogFile=".\logs\stdout" hostingModel="inprocess">
      <environmentVariables>
        <environmentVariable name="ASPNETCORE_ENVIRONMENT" value="Production" />
        <environmentVariable name="OracleDb__Password" value="<HASLO_ORACLE>" />
        <environmentVariable name="Backend__ApiKey" value="<KLUCZ_API>" />
        <environmentVariable name="Backend__JwtSecret" value="<KLUCZ_JWT>" />
      </environmentVariables>
    </aspNetCore>
  </system.webServer>
</configuration>
```

---

## 6. Weryfikacja i diagnostyka

1. Uruchom przeglądarkę i wejdź na skonfigurowany adres witryny (np. `http://localhost:80/` lub `http://twoj-serwer-iis/`).
2. Spróbuj zalogować się danymi użytkownika z bazy Oracle.
3. W przypadku problemów z uruchomieniem:
   - Włącz logi stdout w pliku `web.config`: zmień `stdoutLogEnabled="true"`.
   - Logi powstaną w folderze `logs/` w katalogu aplikacji.
   - Sprawdź Podgląd zdarzeń Windows (*Event Viewer*) -> *Windows Logs* -> *Application*.
