import os
from pathlib import Path
from typing import Optional
from core.logger import (
    log_step, log_agent_header, log_info, log_success,
    log_warning, log_error, BOLD, GREEN, YELLOW, RESET, CYAN
)
from core.runner import execute_agent
from core.prompts import (
    get_architect_prompt,
    get_backend_prompt,
    get_frontend_prompt,
    get_qa_security_prompt,
)

class DevTeamPipeline:
    def __init__(self, agents_config: dict, workspace_dir: Path, specs_dir: Path, logs_dir: Path):
        self.agents_config = agents_config
        self.workspace_dir = workspace_dir
        self.specs_dir = specs_dir
        self.logs_dir = logs_dir

    def _maybe_git_commit(self, agent_name: str, step_title: str):
        """Creates an automatic git commit if a git repo is initialized."""
        import subprocess
        import shutil
        git_exe = shutil.which("git")
        if not git_exe:
            return

        # Check if workspace or parent is inside a git repo
        try:
            res = subprocess.run(
                [git_exe, "rev-parse", "--is-inside-work-tree"],
                cwd=str(self.workspace_dir),
                capture_output=True,
                text=True
            )
            if res.returncode != 0:
                return

            subprocess.run([git_exe, "add", "-A"], cwd=str(self.workspace_dir), capture_output=True)
            commit_msg = f"[PIM AI Dev Team] {agent_name}: {step_title}"
            commit_res = subprocess.run(
                [git_exe, "commit", "-m", commit_msg],
                cwd=str(self.workspace_dir),
                capture_output=True,
                text=True
            )
            if commit_res.returncode == 0:
                log_info(f"Git commit automatyczny: \"{commit_msg}\"")
        except Exception:
            pass

    def run_step(self, step_key: str, goal: str) -> bool:
        """Run a single agent step."""
        if step_key not in self.agents_config:
            log_error(f"Nieznany krok / agent: {step_key}")
            return False

        agent = self.agents_config[step_key]
        ws_str = str(self.workspace_dir).replace("\\", "/")
        specs_str = str(self.specs_dir).replace("\\", "/")

        if step_key == "architect":
            prompt = get_architect_prompt(goal, ws_str, specs_str)
            title = "Architektura & Specyfikacja PIM"
        elif step_key == "backend":
            prompt = get_backend_prompt(goal, ws_str, specs_str)
            title = "Implementacja Backendu (PIM.Backend)"
        elif step_key == "frontend":
            prompt = get_frontend_prompt(goal, ws_str, specs_str)
            title = "Implementacja Frontendu & Gateway (PIM.Frontend)"
        elif step_key == "qa_security":
            prompt = get_qa_security_prompt(goal, ws_str, specs_str)
            title = "Audyt Bezpieczeństwa & Raport QA (Read-Only)"
        else:
            log_error(f"Brak zdefiniowanego promptu dla kroku {step_key}")
            return False

        log_agent_header(agent, title)
        success = execute_agent(
            agent_config=agent,
            prompt=prompt,
            working_dir=self.workspace_dir,
            logs_dir=self.logs_dir
        )
        # Security QA zapisuje tylko dokumentację w specs/, nie tworzy commitów zmian kodu
        if success and not agent.get("read_only_code", False) and step_key != "qa_security":
            self._maybe_git_commit(agent.get("name", "Agent"), title)
        return success

    def run_full_pipeline(self, goal: str, auto_confirm: bool = True) -> bool:
        """
        Runs the full 4-stage pipeline for PIM:
        Gemini Architect -> Gemini Backend -> Gemini Frontend -> Claude Code QA/Security (Code: Read-Only, Specs: Write)
        """
        steps = [
            ("architect", "Architektura i planowanie (Gemini)"),
            ("backend", "Implementacja warstwy serwera / API (Gemini)"),
            ("frontend", "Implementacja interfejsu i integracja bramy (Gemini)"),
            ("qa_security", "Audyt bezpieczeństwa i analiza QA (Claude Code — Code: Read-Only, Specs: Write)"),
        ]

        total = len(steps)
        log_info(f"Rozpoczynanie cyklu wytwórczego PIM dla zadania:\n   \"{goal}\"\n")

        for idx, (step_key, step_title) in enumerate(steps, 1):
            log_step(idx, total, step_title)

            if not auto_confirm and idx > 1:
                ans = input(f"\nCzy kontynuować do kroku {idx} ({step_title})? [T/n]: ").strip().lower()
                if ans in ["n", "no", "nie"]:
                    log_warning(f"Zatrzymano pipeline przed krokiem {idx}.")
                    return False

            success = self.run_step(step_key, goal)
            if not success:
                log_error(f"Krok {idx} ({step_title}) nie powiódł się. Zatrzymywanie pipeline.")
                return False

        print("\n" + "=" * 70)
        print(f"{BOLD}{GREEN}=== SUKCES! Wszyscy 4 agenci ukończyli swoje zadania! ==={RESET}")
        print("=" * 70)
        self.print_artifacts_summary()
        return True

    def print_artifacts_summary(self):
        print(f"\n{BOLD}{CYAN}Wytworzone artefakty, zadania i raporty PIM:{RESET}")
        specs = [
            ("Architektura", self.specs_dir / "architecture.md"),
            ("Zadania JSON", self.specs_dir / "tasks.json"),
            ("TO DO dla agentów", self.specs_dir / "TODO_AGENTS.md"),
            ("Raport Backend", self.specs_dir / "backend_report.md"),
            ("Raport Frontend", self.specs_dir / "frontend_report.md"),
            ("Raport QA/Security (Read-Only)", self.specs_dir / "qa_security_report.md"),
        ]
        for name, path in specs:
            status = f"{GREEN}Istnieje{RESET}" if path.exists() else f"{YELLOW}Brak{RESET}"
            print(f"  * {name:30}: [{status}] {path}")

        print(f"\n{BOLD}{CYAN}Katalog projektu PIM:{RESET} {self.workspace_dir}\n")
