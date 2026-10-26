import os
from pathlib import Path

BASE_DIR = Path(__file__).resolve().parent

# W strukturze PIM cały projekt znajduje się w bieżącym katalogu (PIM.Backend, PIM.Frontend, PIM.sln)
WORKSPACE_DIR = BASE_DIR
SPECS_DIR = BASE_DIR / "specs"
LOGS_DIR = BASE_DIR / "logs"

# Ensure runtime directories exist
for directory in [SPECS_DIR, LOGS_DIR]:
    directory.mkdir(parents=True, exist_ok=True)

# ==============================================================================
# KONFIGURACJA AGENTÓW I MODELI W PROJEKCIE PIM
# ==============================================================================
# Dostępne modele Gemini (engine: 'agy'):
#   - 'gemini-3.8-flash-high'   (Zalecany: maksymalna głębokość myślenia)
#   - 'gemini-3.8-flash-medium' (Szybki, zbalansowany)
#   - 'gemini-3.8-flash-low'    (Najszybszy)
#   - 'claude-sonnet-4-6'       (Dostępny przez Antigravity)
#
# Dostępne modele Claude Code (engine: 'claude'):
#   - 'claude-code-default'     (Domyślny model skonfigurowany w Twoim Claude Code)
#   - 'sonnet' lub 'claude-3-7-sonnet-20250219'
#   - 'opus'   lub 'claude-3-opus-20240229'
#   - 'haiku'  lub 'claude-3-5-haiku-20241022'
# ==============================================================================

AGENTS_CONFIG = {
    "architect": {
        "id": "architect",
        "name": "Gemini Architect",
        "engine": "agy",
        "model": "gemini-3.8-flash-high",
        "role": "System Architect & Tech Lead",
        "icon": "[ARCH]",
        "color": "\033[96m",  # Cyan
        "read_only": False,
    },
    "backend": {
        "id": "backend",
        "name": "Gemini Backend Dev",
        "engine": "agy",
        "model": "gemini-3.8-flash-high",
        "role": "Senior Backend Engineer (C# / .NET 9 / Oracle)",
        "icon": "[BACKEND]",
        "color": "\033[94m",  # Blue
        "read_only": False,
    },
    "frontend": {
        "id": "frontend",
        "name": "Gemini Frontend Dev",
        "engine": "agy",
        "model": "gemini-3.8-flash-high",
        "role": "Senior Frontend Engineer (Tailwind / JS / Gateway)",
        "icon": "[FRONTEND]",
        "color": "\033[95m",  # Magenta
        "read_only": False,
    },
    "qa_security": {
        "id": "qa_security",
        "name": "Claude Code Security & QA",
        "engine": "claude",
        "model": "claude-code-default",
        "role": "Security Auditor & QA Lead (Code: Read-Only | Specs: Write)",
        "icon": "[QA/SEC]",
        "color": "\033[93m",  # Yellow
        "read_only": False,   # Pozwala na zapis raportów i zadań w specs/
        "read_only_code": True, # Chroni kod źródłowy (PIM.Backend, PIM.Frontend) przed modyfikacjami
    },
}
