# 📋 PIM AI DEV TEAM — Zadania Robocze (TO DO) dla Agentów

> **Kontekst:** Główny dokument roboczy dla autonomicznego zespołu AI DevTeam (.NET 9, Oracle, IIS, Tailwind).  
> Pełna wersja specyfikacji oraz wytyczne techniczne znajdują się w: `specs/TODO_AGENTS.md` oraz `specs/architecture.md`.

---

## 📊 Matryca Odpowiedzialności i Status Zadań

| ID Zadania | Rola Wykonawcza | Moduł / Obszar | Priorytet | Status |
| :--- | :--- | :--- | :--- | :--- |
| **ARCH-1** | 🏛️ Gemini Architect | Architektura 2-Maszynowa IIS (DMZ / LAN) | 🟠 Wysoki | `[x] Zrealizowane` |
| **ARCH-2** | 🏛️ Gemini Architect | Nowy model autentykacji (HTTP-Only Cookie + CSRF) | 🟠 Wysoki | `[x] Zrealizowane` |
| **ARCH-3** | 🏛️ Gemini Architect | Szyfrowanie magistrali Frontend ➔ Backend (HTTPS) | 🟠 Wysoki | `[x] Zrealizowane` |
| **BE-1**   | ⚙️ Gemini Backend Dev | Startup Guards i blokada sekretów `DEV-ONLY` | 🟠 Wysoki | `[ ] Do wdrożenia` |
| **BE-2**   | ⚙️ Gemini Backend Dev | Globalna obsługa wyjątków (`errorId`) bez stack trace | 🟠 Wysoki | `[ ] Do wdrożenia` |
| **BE-3**   | ⚙️ Gemini Backend Dev | Serwerowa blokada BFLA (katalog `ARCHIWUM` dla `user`) | 🟠 Wysoki | `[ ] Do wdrożenia` |
| **BE-4**   | ⚙️ Gemini Backend Dev | Poprawka Account Lockout DoS (`X-PIM-Client-IP`) | 🟠 Wysoki | `[ ] Do wdrożenia` |
| **BE-5**   | ⚙️ Gemini Backend Dev | Kwarantanna i skan antywirusowy uploadu (Defender/AMSI)| 🟠 Wysoki | `[ ] Do wdrożenia` |
| **BE-6**   | ⚙️ Gemini Backend Dev | Utwardzenie tokenów JWT (HS256, typ, iss, aud, exp 60m)| 🟡 Średni | `[ ] Do wdrożenia` |
| **BE-7**   | ⚙️ Gemini Backend Dev | Eliminacja wycieków pełnych ścieżek fizycznych UNC | 🟡 Średni | `[ ] Do wdrożenia` |
| **BE-8**   | ⚙️ Gemini Backend Dev | Plik utwardzający `PIM.Backend/web.config` pod IIS | 🟠 Wysoki | `[ ] Do wdrożenia` |
| **FE-1**   | 🎨 Gemini Frontend Dev | Sanityzacja HTML fail-closed (`sanitizeOrFail` DOMPurify)| 🟠 Wysoki | `[ ] Do wdrożenia` |
| **FE-2**   | 🎨 Gemini Frontend Dev | Ekstrakcja inline JS z `index.html` do `wwwroot/js/app.js`| 🟠 Wysoki | `[ ] Do wdrożenia` |
| **FE-3**   | 🎨 Gemini Frontend Dev | Zastąpienie `onsubmit` zdarzeniami `addEventListener` | 🟡 Średni | `[ ] Do wdrożenia` |
| **FE-4**   | 🎨 Gemini Frontend Dev | Usunięcie tokenu JWT z `sessionStorage` (tylko profil) | 🟠 Wysoki | `[ ] Do wdrożenia` |
| **FE-5**   | 🎨 Gemini Frontend Dev | Ochrona CSRF: nagłówek `X-Requested-With: pim` w POST | 🟠 Wysoki | `[ ] Do wdrożenia` |
| **FE-6**   | 🎨 Gemini Frontend Dev | Obsługa ciasteczka `__Host-pim` i translacja w Gateway | 🟠 Wysoki | `[ ] Do wdrożenia` |
| **FE-7**   | 🎨 Gemini Frontend Dev | Zaostrzenie nagłówka CSP (usunięcie `'unsafe-inline'`) | 🟠 Wysoki | `[ ] Do wdrożenia` |
| **FE-8**   | 🎨 Gemini Frontend Dev | Plik utwardzający `PIM.Frontend/web.config` pod IIS | 🟠 Wysoki | `[ ] Do wdrożenia` |
| **QA-AUD** | 🛡️ Claude Code QA (RO) | Całościowy audyt bezpieczeństwa OWASP i raport końcowy | 🔍 Audyt | `[ ] Oczekuje na implementację` |

---

Szczegółowy opis techniczny, kontrakty REST API oraz diagramy sekwencji znajdują się w:
- `specs/architecture.md`
- `specs/tasks.json`
- `specs/TODO_AGENTS.md`
