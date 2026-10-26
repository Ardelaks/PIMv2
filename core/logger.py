import sys
from datetime import datetime
from pathlib import Path

# Force utf-8 encoding on standard streams to avoid cp1250 issues on Windows
if sys.stdout and hasattr(sys.stdout, "reconfigure"):
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass
if sys.stderr and hasattr(sys.stderr, "reconfigure"):
    try:
        sys.stderr.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

# ANSI escape codes
RESET = "\033[0m"
BOLD = "\033[1m"
DIM = "\033[2m"

RED = "\033[91m"
GREEN = "\033[92m"
YELLOW = "\033[93m"
BLUE = "\033[94m"
MAGENTA = "\033[95m"
CYAN = "\033[96m"
WHITE = "\033[97m"

def print_banner():
    banner = f"""
{BOLD}{CYAN}========================================================================
                      [PIM AI DEV TEAM ORCHESTRATOR]
        3x Gemini (Architect, Backend, Frontend) + 1x Claude Code
                   (Security & QA Lead - READ-ONLY)
========================================================================{RESET}
"""
    print(banner)

def log_agent_header(agent_config: dict, step_name: str):
    icon = agent_config.get("icon", "[*]")
    color = agent_config.get("color", CYAN)
    name = agent_config.get("name", "Agent")
    role = agent_config.get("role", "")
    read_only_code = agent_config.get("read_only_code", False)
    perm_label = f"{YELLOW}[CODE: READ-ONLY | SPECS: WRITE]{RESET}" if read_only_code else f"{GREEN}[FULL-ACCESS]{RESET}"
    
    print(f"\n{color}{BOLD}------------------------------------------------------------------------")
    print(f"  {icon} [{name}] - {role} {perm_label}")
    print(f"  -> Zadanie: {step_name}")
    print(f"------------------------------------------------------------------------{RESET}\n")

def log_info(msg: str):
    print(f"{CYAN}[INFO]{RESET} {msg}")

def log_success(msg: str):
    print(f"{GREEN}[OK]{RESET} {msg}")

def log_warning(msg: str):
    print(f"{YELLOW}[WARN]{RESET} {msg}")

def log_error(msg: str):
    print(f"{RED}[ERROR]{RESET} {msg}")

def log_step(step_num: int, total_steps: int, title: str):
    print(f"\n{BOLD}{WHITE}>>> KROK {step_num}/{total_steps}: {title} <<<{RESET}\n")
