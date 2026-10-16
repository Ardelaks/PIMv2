# Plan Architektury Dwumaszynowej (PIM)

## 🏗️ Ogólny Schemat Architektury

```mermaid
flowchart LR
    subgraph Strefa Klienta / DMZ (Maszyna 1)
        Browser["Przeglądarka Użytkownika\n(Frontend JS)"] -->|HTTP/HTTPS| FrontendApp["PIM.Frontend (Gateway API)\n- Serves index.html\n- Rate Limiting (Ochrona przed DDoS)\n- Proxy HTTP Client"]
    end

    subgraph Wewnętrzna Sieć Firmowa (Maszyna 2)
        FrontendApp -->|HTTP z X-API-Key| BackendApp["PIM.Backend (Core API)\n- ApiKey Auth Middleware\n- System.DirectoryServices (LDAP)\n- Oracle.ManagedDataAccess\n- SMB FileSystem"]
        BackendApp -->|SMB| SMBShare["\\srvfile\zasoby\Wspolne\PIM_TEST"]
        BackendApp -->|LDAP| ActiveDirectory["Active Directory (HURT)"]
        BackendApp -->|Oracle SQL| OracleDB["Baza Danych Oracle"]
    end
```

---

## 🛠️ Zastosowane Mechanizmy Bezpieczeństwa

### 1. Autoryzacja Między-Serwerowa (`X-API-Key`)
* **Maszyna 1 (`PIM.Frontend`)**: Do każdego wychodzącego zapytania do Maszyny 2 automatycznie dokleja nagłówek:
  `X-API-Key: <Secure_Secret_Token>`
* **Maszyna 2 (`PIM.Backend`)**: Posiada Middleware autoryzacyjny. Jeśli przychodzące zapytanie nie zawiera poprawnego klucza API, zostaje natychmiast odrzucone z kodem **HTTP 401 Unauthorized**. Dzięki temu nikt nie wywoła Maszyny 2 z ominięciem bramki Maszyny 1.

### 2. Limity i Ochrona (`Rate Limiting` w .NET 9)
* Na Maszynie 1 (`PIM.Frontend`) zostaje włączony wbudowany moduł `Microsoft.AspNetCore.RateLimiting`:
  * **Globalny Limit**: Max **60 zapytań / minutę** per IP użytkownika.
  * **Limit Wgrywania Plików**: Max **5 wgrywań / minutę** per IP.
  * **Limit Wielkości Żądania**: Maszyna 1 odrzuca pliki > 100 MB zanim w ogóle obciążą sieć wewnętrzną.

---

## 📂 Nowa Struktura Projektów w Rozwiązaniu (`PIM.sln`)

1. **`PIM.Backend`** (`C:\Gemini\PIM\PIM.Backend`):
   * Działa na Maszynie 2.
   * Zawiera całą logikę dostępową: `FileSystemService`, `AuthService`, `FileUploadService`.
   * Posiada weryfikację `ApiKeyMiddleware`.
   * Łączy się z `\\srvfile`, LDAP oraz bazą Oracle.

2. **`PIM.Frontend`** (`C:\Gemini\PIM\PIM.Frontend`):
   * Działa na Maszynie 1.
   * Zawiera folder `wwwroot/index.html` (Interfejs użytkownika).
   * Zawiera lekki `GatewayController` / Minimal API przekazujący zapytania (`/api/fs/*`) do Maszyny 2 przy użyciu `HttpClient` z doklejonym kluczem `X-API-Key`.
   * Posiada skonfigurowany `RateLimiter`.

---

## 🚀 Krok Po Kroku – Plan Wdrożenia

1. **Reorganizacja struktury plików**:
   * Utworzenie podfolderów `PIM.Backend` oraz `PIM.Frontend`.
   * Przeniesienie obecnego kodu backendu do `PIM.Backend`.
   * Utworzenie lekkiego projektu `PIM.Frontend`.
2. **Implementacja Middleware `X-API-Key` w `PIM.Backend`**:
   * Dodanie weryfikacji nagłówka w `Program.cs` lub osobnym Middleware.
3. **Implementacja Gateway Proxy & Rate Limiting w `PIM.Frontend`**:
   * Konfiguracja `HttpClient` wskazującego na adres Maszyny 2.
   * Dodanie wdrożeniowego `appsettings.json` na obu maszynach.
4. **Weryfikacja Kompilacji i Testy**:
   * Sprawdzenie czystości kompilacji obu projektów za pomocą `dotnet build`.
