#!/usr/bin/env python3
import sys
import argparse
import shutil
from pathlib import Path
import config
from core.logger import (
    print_banner, log_info, log_success, log_warning,
    log_error, CYAN, GREEN, YELLOW, RED, RESET, BOLD
)
from core.pipeline import DevTeamPipeline

def cmd_status(pipeline: DevTeamPipeline):
    print_banner()
    print(f"{BOLD}Stan konfiguracji zespołu dla projektu PIM:{RESET}\n")
    
    # Check engines
    agy_path = shutil.which("agy")
    claude_path = shutil.which("claude")

    print("Dostępne narzędzia CLI:")
    print(f"  * agy (Gemini CLI)    : {GREEN + 'Dostępny (' + agy_path + ')' if agy_path else RED + 'Brak w PATH'}{RESET}")
    print(f"  * claude (Claude Code): {GREEN + 'Dostępny (' + claude_path + ')' if claude_path else RED + 'Brak w PATH'}{RESET}")
    print()

    print("Członkowie PIM AI DEV TEAM:")
    for key, agent in config.AGENTS_CONFIG.items():
        icon = agent.get("icon", "[*]")
        name = agent.get("name")
        engine = agent.get("engine")
        model = agent.get("model", "default")
        role = agent.get("role")
        read_only_code = agent.get("read_only_code", False)
        mode_badge = f"{YELLOW}[CODE: READ-ONLY | SPECS: WRITE]{RESET}" if read_only_code else f"{GREEN}[FULL-ACCESS]{RESET}"
        print(f"  {icon} {BOLD}{name:26}{RESET} | Silnik: {engine:6} | Model: {model:22} | Uprawnienia: {mode_badge} | Rola: {role}")

    print("\nŚcieżki robocze:")
    print(f"  * Główny katalog PIM  : {config.WORKSPACE_DIR}")
    print(f"  * Specyfikacje/Raporty: {config.SPECS_DIR}")
    print(f"  * Logi z sesji        : {config.LOGS_DIR}")

    pipeline.print_artifacts_summary()

def main():
    parser = argparse.ArgumentParser(
        description="PIM AI Dev Team - 3x Gemini + 1x Claude Code (Read-Only QA)",
        formatter_class=argparse.RawTextHelpFormatter
    )

    subparsers = parser.add_subparsers(dest="subcommand", help="Dostępne polecenia")

    # Command: build
    build_parser = subparsers.add_parser("build", help="Uruchom pełny cykl wytwórczy (4 agentów)")
    build_parser.add_argument("goal", type=str, help="Opis projektu lub zadanie do zrealizowania")
    build_parser.add_argument("--step-by-step", "-s", action="store_true", help="Pytaj o zatwierdzenie przed każdym kolejnym krokiem")
    build_parser.add_argument("--workspace", "-w", type=str, default=None, help="Własny katalog roboczy na projekt (domyślnie katalog PIM)")

    # Command: agent
    agent_parser = subparsers.add_parser("agent", help="Uruchom pojedynczego agenta")
    agent_parser.add_argument(
        "role",
        choices=["architect", "backend", "frontend", "qa_security"],
        help="Wybierz agenta: architect, backend, frontend, qa_security"
    )
    agent_parser.add_argument("goal", type=str, help="Zadanie dla wybranego agenta")
    agent_parser.add_argument("--workspace", "-w", type=str, default=None, help="Własny katalog roboczy na projekt (domyślnie katalog PIM)")

    # Command: status
    subparsers.add_parser("status", help="Sprawdź status zespołu, uprawnień narzędzi i utworzonych artefaktów")

    args = parser.parse_args()

    workspace_dir = Path(args.workspace).resolve() if getattr(args, "workspace", None) else config.WORKSPACE_DIR
    workspace_dir.mkdir(parents=True, exist_ok=True)

    pipeline = DevTeamPipeline(
        agents_config=config.AGENTS_CONFIG,
        workspace_dir=workspace_dir,
        specs_dir=config.SPECS_DIR,
        logs_dir=config.LOGS_DIR
    )

    if args.subcommand == "status" or not args.subcommand:
        cmd_status(pipeline)
    elif args.subcommand == "build":
        print_banner()
        auto_confirm = not args.step_by_step
        pipeline.run_full_pipeline(args.goal, auto_confirm=auto_confirm)
    elif args.subcommand == "agent":
        print_banner()
        pipeline.run_step(args.role, args.goal)

if __name__ == "__main__":
    main()
