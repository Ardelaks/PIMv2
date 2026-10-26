# 🤖 PIM AI DEV TEAM (3x Gemini + 1x Claude Code READ-ONLY)

Autonomiczny, 4-osobowy zespół programistyczny AI zintegrowany z projektem **PIM (.NET 9 / ASP.NET Core / Oracle / IIS)**.
Architektura łączy moc modeli **Gemini** (Google Antigravity CLI) do planowania i implementacji kodu oraz **Claude Code** (Anthropic) jako dedykowanego, niezależnego audytora bezpieczeństwa i jakości w trybie **READ-ONLY**.

---

## 👥 Skład Zespołu i Podział Uprawnień

| Agent | Silnik | Model | Uprawnienia | Rola i Odpowiedzialność |
| :--- | :--- | :--- | :--- | :--- |
| **Architekt Systemowy** | `agy` (Gemini) | Gemini 3.8 Flash High | **Pełne (Zapis/Edycja)** | Projektowanie architektury, separacji 2-maszynowej IIS, specyfikacji API i kontraktów sesji w `specs/architecture.md` i `specs/tasks.json`. |
| **Backend Developer** | `agy` (Gemini) | Gemini 3.8 Flash High | **Pełne (Zapis/Edycja)** | Implementacja logiki biznesowej w `PIM.Backend`: startup guards, obsługa BFLA, ochrona uploadu (Defender), obsługa Oracle i kontrolerów API. |
| **Frontend Developer** | `agy` (Gemini) | Gemini 3.8 Flash High | **Pełne (Zapis/Edycja)** | Rozwój interfejsu i bramy w `PIM.Frontend`: sanityzacja HTML fail-closed (DOMPurify), migracja z inline JS do `app.js`, zaostrzenie CSP i obsługa ciasteczek sesyjnych. |
| **Security & QA Lead** | `claude` (Claude Code) | Claude Sonnet / Opus | 🔒 **Kod: READ-ONLY / specs: ZAPIS** | **Niezależny audyt bezpieczeństwa i jakości.** Agent nie modyfikuje kodu źródłowego (PIM.Backend, PIM.Frontend). Posiada uprawnienia do zapisu raportów i zadań w katalogu `specs/`. Analizuje luki (OWASP Top 10, CWE) i tworzy listę zadań naprawczych (TO DO) dla programistów w `specs/TODO_AGENTS.md` oraz raport w `specs/qa_security_report.md`. |

---

## 🏗️ Przepływ Pracy Zespołu (Workflow)

```mermaid
flowchart TD
    User["Polecenie Użytkownika / Wymaganie"] --> Arch["1. Gemini Architect\nPlanuje architekturę i aktualizuje specs/ & tasks.json"]
    Arch --> BE["2. Gemini Backend Dev\nWdraża zmiany w PIM.Backend (C# / .NET 9)"]
    BE --> FE["3. Gemini Frontend Dev\nWdraża zmiany w PIM.Frontend (UI / Gateway)"]
    FE --> QA["4. Claude Code Security & QA (READ-ONLY)\nAudytuje kod, sprawdza luki i generuje listę zadań TO DO"]
    QA --> Output["Gotowy, przetestowany i zweryfikowany system PIM"]
```

---

## 📂 Struktura Katalogów i Narzędzi w PIM

```
PIM/
├── devteam.py              # Główny punkt wejściowy CLI dla zespołu AI
├── config.py               # Konfiguracja silników, modeli i uprawnień (Read-Only QA)
├── TODO_AGENTS.md          # Lista zadań roboczych (TO DO) dla Architekta, Backendu i Frontendu
├── README.md               # Dokumentacja systemu AI DevTeam w PIM
├── core/
│   ├── logger.py           # Logowanie ze streamingiem i kolorami ANSI
│   ├── prompts.py          # Dedykowane szablony promptów z restrykcjami Read-Only dla QA
│   ├── runner.py           # Egzekutor CLI wymuszający --permission-mode plan dla Security QA
│   └── pipeline.py         # Zarządzanie 4-etapowym cyklem wytwórczym
├── specs/                  # Dokumentacja techniczna i raporty:
│   ├── architecture.md     # Architektura systemu i integracji IIS
│   ├── tasks.json          # Zadaniowy plik JSON dla modułów backend i frontend
│   ├── TODO_AGENTS.md      # Szczegółowe instrukcje zadań implementacyjnych
│   ├── backend_report.md   # Raport z wdrożenia backendu
│   ├── frontend_report.md  # Raport z wdrożenia frontendu
│   └── qa_security_report.md # Raport z audytu bezpieczeństwa i testów
├── logs/                   # Logi i pełne transkrypty z sesji agentów
├── PIM.Backend/            # Projekt C# ASP.NET Core (kod źródłowy backendu)
└── PIM.Frontend/           # Projekt C# / HTML / JS (kod źródłowy frontendu i bramy)
```

---

## 💻 Instrukcja Użycia

### 1. Sprawdzenie statusu zespołu, narzędzi i uprawnień
```powershell
python devteam.py status
```
Polecenie wyświetli dostępność `agy` i `claude`, konfigurację ról oraz potwierdzi status **[READ-ONLY]** dla Security QA.

### 2. Uruchomienie pełnego cyklu (Wszyscy 4 agenci)
```powershell
python devteam.py build "Wdróż zadania bezpieczeństwa z specs/TODO_AGENTS.md"
```

### 3. Tryb krok-po-kroku (pytanie o potwierdzenie przed każdym kolejnym agentem)
```powershell
python devteam.py build "Wdrożenie poprawek produkcyjnych" --step-by-step
```

### 4. Uruchomienie pojedynczego agenta
Możesz w dowolnym momencie zlecić zadanie konkretnemu specjaliście:

```powershell
# Uruchomienie Architekta
python devteam.py agent architect "Zaprojektuj bezpieczny przepływ tokenów sesji przez ciasteczko __Host-pim"

# Uruchomienie Backend Developera
python devteam.py agent backend "Zaimplementuj filtr Archiwum (BFLA) w FileSystemService.cs"

# Uruchomienie Frontend Developera
python devteam.py agent frontend "Wydziel skrypty JS z index.html do wwwroot/js/app.js i wdróż sanitizeOrFail"

# Uruchomienie Audytora Security & QA (Działa w trybie READ-ONLY)
python devteam.py agent qa_security "Przeprowadź audyt podatności OWASP i przygotuj listę TO DO"
```
