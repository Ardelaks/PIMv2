import re
import shutil
import subprocess
import sys
import time
from datetime import datetime
from pathlib import Path
from core.logger import RESET, BOLD, GREEN, RED, YELLOW, CYAN

def get_git_dirty_files(working_dir: Path) -> set:
    """Returns a set of files modified or untracked in git."""
    git_bin = shutil.which("git")
    if not git_bin:
        return set()
    try:
        res = subprocess.run(
            [git_bin, "status", "--porcelain"],
            cwd=str(working_dir),
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace"
        )
        if res.returncode == 0:
            lines = res.stdout.strip().splitlines()
            files = set()
            for line in lines:
                if len(line) > 3:
                    files.add(line[3:].strip().replace("/", "\\"))
            return files
    except Exception:
        pass
    return set()

def rollback_unauthorized_code_changes(working_dir: Path, before_files: set, allowed_folders: list):
    """
    Ensures Security QA only writes to allowed folders (like specs/).
    Any modifications to codebase (PIM.Backend, PIM.Frontend, *.sln, etc.) are reverted.
    """
    git_bin = shutil.which("git")
    if not git_bin:
        return

    after_files = get_git_dirty_files(working_dir)
    changed = after_files - before_files

    for rel_path in changed:
        norm = rel_path.replace("/", "\\")
        is_allowed = any(norm.lower().startswith(f.lower()) for f in allowed_folders) or norm.lower().endswith("todo_agents.md")
        if not is_allowed:
            print(f"\n{YELLOW}[SECURITY GUARD] Wykryto próbę modyfikacji kodu w: {rel_path}. Wycofywanie zmiany (Code Read-Only)...{RESET}")
            full_path = working_dir / rel_path
            # Check if tracked
            try:
                subprocess.run([git_bin, "checkout", "--", rel_path], cwd=str(working_dir), capture_output=True)
                if full_path.exists() and rel_path in after_files:
                    # Untracked file created by agent in code dir
                    if full_path.is_file():
                        full_path.unlink()
                print(f"{GREEN}[SECURITY GUARD] Zmiana w {rel_path} została pomyślnie wycofana.{RESET}")
            except Exception as e:
                print(f"{RED}[SECURITY GUARD] Błąd przy wycofywaniu {rel_path}: {e}{RESET}")

def execute_agent(agent_config: dict, prompt: str, working_dir: Path, logs_dir: Path) -> bool:
    """
    Executes an AI agent via CLI (agy for Gemini, claude for Claude Code).
    Streams stdout in real-time with agent prefix and logs to file.
    Security QA has write access to specs/ and logs/, but codebase is strictly Read-Only.
    """
    engine = agent_config.get("engine", "agy")
    agent_id = agent_config.get("id", "agent")
    agent_name = agent_config.get("name", "Agent")
    color = agent_config.get("color", CYAN)
    model = agent_config.get("model")
    read_only_code = agent_config.get("read_only_code", False) or (agent_id == "qa_security")
    
    timestamp = datetime.now().strftime("%Y%m%d_%H%M%S")
    log_filename = logs_dir / f"{timestamp}_{agent_id}.log"

    # Both agy and claude need --dangerously-skip-permissions to write reports in headless mode
    if engine == "agy":
        cmd = ["agy", "-p", prompt, "--dangerously-skip-permissions"]
        if model and model != "default":
            cmd.extend(["--model", model])
    elif engine == "claude":
        cmd = ["claude", "-p", prompt, "--dangerously-skip-permissions"]
        if model and model not in ("default", "claude-code-default"):
            cmd.extend(["--model", model])
    else:
        raise ValueError(f"Nieznany silnik agenta: {engine}")

    prefix = f"{color}[{agent_name}]{RESET} "
    perm_status = (
        f"{YELLOW}KOD: READ-ONLY | SPECS: WRITE (Zapis raportów w specs/ dozwolony){RESET}"
        if read_only_code else
        f"{GREEN}PEŁNE (Zapis, edycja kodu i uruchamianie){RESET}"
    )
    
    print(f"{CYAN}-> Uruchamianie silnika {BOLD}{engine}{RESET} dla agenta {BOLD}{agent_name}{RESET}...")
    print(f"   Katalog roboczy : {working_dir}")
    print(f"   Uprawnienia     : {perm_status}")
    print(f"   Plik logów      : {log_filename}\n")

    start_time = time.time()
    success = False

    # Resolve executable path for Windows compatibility (.cmd / .exe)
    resolved_bin = shutil.which(cmd[0])
    if resolved_bin:
        cmd[0] = resolved_bin

    is_windows = sys.platform == "win32"
    use_shell = is_windows and (cmd[0].lower().endswith(".cmd") or cmd[0].lower().endswith(".bat"))

    before_git_files = get_git_dirty_files(working_dir) if read_only_code else set()
    console_lines = []

    with open(log_filename, "w", encoding="utf-8") as log_file:
        log_file.write(f"=== AGENT RUN: {agent_name} ({engine}) ===\n")
        log_file.write(f"Timestamp: {timestamp}\n")
        log_file.write(f"Working Dir: {working_dir}\n")
        log_file.write(f"Code Read-Only: {read_only_code}\n")
        log_file.write(f"Command: {' '.join(cmd)}\n")
        log_file.write(f"Prompt:\n{prompt}\n\n")
        log_file.write("=== CONSOLE OUTPUT ===\n")

        try:
            process = subprocess.Popen(
                cmd,
                cwd=str(working_dir),
                stdin=subprocess.DEVNULL,
                stdout=subprocess.PIPE,
                stderr=subprocess.STDOUT,
                text=True,
                encoding="utf-8",
                errors="replace",
                shell=use_shell
            )

            for line in iter(process.stdout.readline, ""):
                print(f"{prefix}{line}", end="", flush=True)
                console_lines.append(line)
                log_file.write(line)
                log_file.flush()

            process.stdout.close()
            return_code = process.wait()

            duration = round(time.time() - start_time, 1)
            if return_code == 0:
                print(f"\n{GREEN}[OK] Agent {BOLD}{agent_name}{RESET}{GREEN} zakończył pracę z sukcesem w {duration}s!{RESET}\n")
                success = True
            else:
                print(f"\n{RED}[ERROR] Agent {BOLD}{agent_name}{RESET}{RED} zakończył pracę z kodem błędu {return_code} po {duration}s!{RESET}\n")
                success = False

        except Exception as e:
            print(f"\n{RED}[ERROR] Błąd wykonania procesu agenta {agent_name}: {e}{RESET}\n")
            log_file.write(f"\nFATAL EXCEPTION: {e}\n")
            success = False

    # Security Guard: revert any accidental code edits by Security QA
    if read_only_code:
        rollback_unauthorized_code_changes(
            working_dir=working_dir,
            before_files=before_git_files,
            allowed_folders=["specs", "logs"]
        )

        # Fail-safe: if Claude outputted report to console but didn't write to disk, write it
        qa_report_path = working_dir / "specs" / "qa_security_report.md"
        if not qa_report_path.exists() or qa_report_path.stat().st_size == 0:
            full_out = "".join(console_lines)
            if "# " in full_out and ("Raport QA" in full_out or "audyt bezpieczeństwa" in full_out.lower()):
                # Extract markdown block
                match = re.search(r"(#\s+.*Raport.*)", full_out, re.DOTALL)
                if match:
                    qa_report_path.parent.mkdir(parents=True, exist_ok=True)
                    with open(qa_report_path, "w", encoding="utf-8") as f:
                        f.write(match.group(1).strip())
                    print(f"{GREEN}[FALLBACK] Zapisano wygenerowany raport do {qa_report_path}{RESET}")

    return success
