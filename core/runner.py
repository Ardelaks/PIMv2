import shutil
import subprocess
import sys
import time
from datetime import datetime
from pathlib import Path
from core.logger import RESET, BOLD, GREEN, RED, YELLOW, CYAN

def execute_agent(agent_config: dict, prompt: str, working_dir: Path, logs_dir: Path) -> bool:
    """
    Executes an AI agent via CLI (agy for Gemini, claude for Claude Code).
    Streams stdout in real-time with agent prefix and logs to file.
    Enforces read-only permissions for Security QA.
    """
    engine = agent_config.get("engine", "agy")
    agent_id = agent_config.get("id", "agent")
    agent_name = agent_config.get("name", "Agent")
    color = agent_config.get("color", CYAN)
    model = agent_config.get("model")
    read_only = agent_config.get("read_only", False) or (agent_id == "qa_security")
    
    timestamp = datetime.now().strftime("%Y%m%d_%H%M%S")
    log_filename = logs_dir / f"{timestamp}_{agent_id}.log"

    if engine == "agy":
        cmd = ["agy", "-p", prompt]
        if read_only:
            # W trybie Read-Only uruchamiamy agy w trybie plan
            cmd.extend(["--mode", "plan"])
        else:
            cmd.extend(["--dangerously-skip-permissions"])
        if model and model != "default":
            cmd.extend(["--model", model])

    elif engine == "claude":
        cmd = ["claude", "-p", prompt]
        if read_only:
            # W trybie Read-Only uruchamiamy Claude Code z ograniczeniem do trybu plan (brak modyfikacji plików)
            cmd.extend(["--permission-mode", "plan"])
        else:
            cmd.extend(["--dangerously-skip-permissions"])
        if model and model not in ("default", "claude-code-default"):
            cmd.extend(["--model", model])
    else:
        raise ValueError(f"Nieznany silnik agenta: {engine}")

    prefix = f"{color}[{agent_name}]{RESET} "
    perm_status = f"{YELLOW}READ-ONLY (Brak uprawnień do zapisu/edycji kodu){RESET}" if read_only else f"{GREEN}PEŁNE (Zapis, edycja i uruchamianie){RESET}"
    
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

    with open(log_filename, "w", encoding="utf-8") as log_file:
        log_file.write(f"=== AGENT RUN: {agent_name} ({engine}) ===\n")
        log_file.write(f"Timestamp: {timestamp}\n")
        log_file.write(f"Working Dir: {working_dir}\n")
        log_file.write(f"Read-Only Mode: {read_only}\n")
        log_file.write(f"Command: {' '.join(cmd)}\n")
        log_file.write(f"Prompt:\n{prompt}\n\n")
        log_file.write("=== CONSOLE OUTPUT ===\n")

        try:
            # stdin=DEVNULL avoids interactive stdin pauses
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

            # Stream output in real time
            for line in iter(process.stdout.readline, ""):
                print(f"{prefix}{line}", end="", flush=True)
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

    return success
