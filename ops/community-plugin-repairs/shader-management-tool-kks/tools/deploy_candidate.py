"""Back up/install an SMT candidate, observe a manual start, and record validation.

Python 3.12+ and psutil are required. No downloads, process launches or deletions.
Examples (paths are supplied by the operator):
  py deploy_candidate.py install --game-root GAME --candidate DLL --evidence-dir NEW
  py deploy_candidate.py observe-start --receipt NEW/receipt.json --pid PID
  py deploy_candidate.py record-validation --receipt NEW/receipt.json --verified-report JSON
  py deploy_candidate.py rollback --receipt NEW/receipt.json

install (alias: stage) does not require a passing report before real testing.
An optional --verified-report must pass and match the candidate SHA-256.
Receipts, snapshots and backups contain local paths/data: keep them private.
"""

from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import shutil
import sys
import time
from datetime import datetime, timezone
from uuid import uuid4

import psutil


DLL = Path("BepInEx/plugins/KKS_ShaderManagementTool.dll")
PRESET = Path("BepInEx/plugins/ShaderManagementTool.sav")
CONFIG = Path("BepInEx/config")


def now():
    return datetime.now(timezone.utc).isoformat()


def sha256(path):
    with Path(path).open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest().upper()


def game_path(root, relative):
    path = root
    for part in relative.parts:
        path = path / part
        if path.is_symlink() or path.is_junction():
            raise ValueError(f"Linked game path is not supported: {path}")
    if not path.resolve().is_relative_to(root):
        raise ValueError("Game path escapes the selected installation.")
    return path


def process_snapshot(root):
    """Observe only CharaStudio; never signal it. Unknown Studio identity blocks writes."""
    expected = (root / "CharaStudio.exe").resolve()
    matches, unknown = [], []
    psutil.process_iter.cache_clear()
    for cached in psutil.process_iter():
        try:
            process = psutil.Process(cached.pid)
            if process.name().casefold() != "charastudio.exe":
                continue
            exe = process.exe()
            if not exe:
                unknown.append({"pid": process.pid, "reason": "Executable path unavailable"})
                continue
            if Path(exe).resolve() != expected:
                continue
            created = process.create_time()
            if process.is_running():
                matches.append({"pid": process.pid, "exe": str(Path(exe).resolve()), "createTime": created})
        except psutil.NoSuchProcess:
            continue
        except psutil.AccessDenied:
            # A denied name cannot identify a Studio process; a denied Studio path can.
            try:
                if cached.name().casefold() == "charastudio.exe":
                    unknown.append({"pid": cached.pid, "reason": "AccessDenied"})
            except psutil.NoSuchProcess:
                pass
            except psutil.AccessDenied:
                unknown.append({"pid": cached.pid, "reason": "Process name unavailable"})
    return {"checkedAt": now(), "matches": matches, "unknown": unknown}


def require_stopped(root, receipt):
    observed = process_snapshot(root)
    receipt.setdefault("processChecks", []).append(observed)
    if observed["matches"] or observed["unknown"]:
        raise RuntimeError("CharaStudio is running at this game path, or its identity cannot be checked. Close it manually.")


def checkpoint(evidence, receipt, status):
    receipt["status"] = status
    receipt["updatedAt"] = now()
    receipt.setdefault("history", []).append({"status": status, "at": receipt["updatedAt"]})
    payload = json.dumps(receipt, ensure_ascii=False, indent=2) + "\n"
    history = evidence / "checkpoints"
    history.mkdir(exist_ok=True)
    token = uuid4().hex
    with (history / f"{token}.json").open("x", encoding="utf-8") as stream:
        stream.write(payload)
    pending = evidence / f"receipt-{token}.pending"
    with pending.open("x", encoding="utf-8") as stream:
        stream.write(payload)
    pending.replace(evidence / "receipt.json")


def copy_verified(source, destination, expected=None):
    expected = expected or sha256(source)
    destination.parent.mkdir(parents=True, exist_ok=True)
    with destination.open("xb"):
        pass
    shutil.copy2(source, destination)
    if sha256(destination) != expected or sha256(source) != expected:
        raise RuntimeError(f"Copy/source hash mismatch: {destination}")
    return expected


def user_files(root):
    files = []
    preset = game_path(root, PRESET)
    if preset.exists():
        if not preset.is_file():
            raise ValueError("Preset path is not a file.")
        files.append(preset)
    config = game_path(root, CONFIG)
    if config.exists():
        if not config.is_dir():
            raise ValueError("Config path is not a directory.")
        for path in sorted(config.rglob("*")):
            checked = game_path(root, path.relative_to(root))
            if checked.is_file():
                files.append(checked)
    return {path.relative_to(root).as_posix(): sha256(path) for path in files}


def save_report(source, evidence, candidate_sha, require_pass):
    source = Path(source).resolve(strict=True)
    raw = source.read_bytes()
    report = json.loads(raw.decode("utf-8-sig"))
    if not isinstance(report, dict) or str(report.get("candidateSha256", "")).upper() != candidate_sha:
        raise ValueError("Verification report candidateSha256 does not match this installation.")
    status = report.get("status")
    if status not in {"pass", "fail", "error"} or (require_pass and status != "pass"):
        raise ValueError("Install report must have status pass; validation records accept pass/fail/error.")
    relative = Path("reports") / f"{uuid4().hex}.json"
    target = evidence / relative
    target.parent.mkdir(exist_ok=True)
    with target.open("xb") as stream:
        stream.write(raw)
    return {"path": relative.as_posix(), "sha256": sha256(target), "status": status, "recordedAt": now()}


def swap_dll(root, source, expected_current, expected_new, receipt):
    target = game_path(root, DLL)
    pending = target.with_name(f".{target.name}.{uuid4().hex}.pending")
    copy_verified(source, pending, expected_new)
    require_stopped(root, receipt)
    if sha256(target) != expected_current:
        raise RuntimeError("Current DLL changed; refusing to overwrite it.")
    pending.replace(target)
    if sha256(target) != expected_new:
        raise RuntimeError("Installed DLL hash mismatch.")


def install(args):
    root = Path(args.game_root).resolve(strict=True)
    candidate = Path(args.candidate).resolve(strict=True)
    evidence = Path(args.evidence_dir).resolve()
    target = game_path(root, DLL)
    if not root.is_dir() or not target.is_file() or not candidate.is_file():
        raise ValueError("Game root, existing SMT DLL and candidate file are required.")
    if candidate.samefile(target):
        raise ValueError("Candidate must be a separate file from the installed DLL.")
    if evidence.is_relative_to(root) or candidate.is_relative_to(evidence):
        raise ValueError("Evidence must be new, outside the game and separate from the candidate.")
    evidence.mkdir(parents=True, exist_ok=False)
    receipt = {"schemaVersion": 1, "gameRoot": str(root), "target": DLL.as_posix(),
               "candidate": str(candidate), "createdAt": now(), "validation": {"status": "pending"},
               "coldStart": {"status": "pending"}, "userFilesPolicy": "backup-only; never restored or overwritten"}
    replacing = False
    try:
        checkpoint(evidence, receipt, "preparing")
        require_stopped(root, receipt)
        receipt["candidateSha256"] = sha256(candidate)
        if args.verified_report:
            receipt["validation"] = save_report(args.verified_report, evidence, receipt["candidateSha256"], True)
        receipt["beforeDllSha256"] = sha256(target)
        receipt["beforeUserFiles"] = user_files(root)
        checkpoint(evidence, receipt, "backing_up")
        copy_verified(target, evidence / "before" / DLL, receipt["beforeDllSha256"])
        for relative, digest in receipt["beforeUserFiles"].items():
            copy_verified(game_path(root, Path(relative)), evidence / "before" / relative, digest)
        copy_verified(candidate, evidence / "candidate.dll", receipt["candidateSha256"])
        if user_files(root) != receipt["beforeUserFiles"]:
            raise RuntimeError("Preset/config changed during backup; nothing was installed.")
        checkpoint(evidence, receipt, "backed_up")
        receipt["installedAtEpoch"] = time.time()
        checkpoint(evidence, receipt, "installing")
        replacing = True
        swap_dll(root, evidence / "candidate.dll", receipt["beforeDllSha256"], receipt["candidateSha256"], receipt)
        receipt["installedSha256"] = receipt["candidateSha256"]
        checkpoint(evidence, receipt, "validated" if args.verified_report else "staged")
        return receipt
    except (Exception, KeyboardInterrupt) as error:
        receipt["error"] = f"{type(error).__name__}: {error}"
        state = "install_failed"
        if replacing:
            try:
                current = sha256(target)
                if current == receipt["candidateSha256"]:
                    swap_dll(root, evidence / "before" / DLL, current, receipt["beforeDllSha256"], receipt)
                elif current != receipt["beforeDllSha256"]:
                    raise RuntimeError("DLL changed externally; backups retained, automatic restore refused.")
                receipt["recovery"] = "original DLL present; preset/config untouched"
                state = "install_failed_restored"
            except (Exception, KeyboardInterrupt) as recovery_error:
                receipt["recoveryError"] = f"{type(recovery_error).__name__}: {recovery_error}"
                state = "recovery_required"
        checkpoint(evidence, receipt, state)
        raise


def load_receipt(path):
    path = Path(path).resolve(strict=True)
    receipt = json.loads(path.read_text(encoding="utf-8-sig"))
    if receipt.get("schemaVersion") != 1 or receipt.get("target") != DLL.as_posix():
        raise ValueError("Unsupported receipt/target.")
    root = Path(receipt["gameRoot"]).resolve(strict=True)
    game_path(root, DLL)
    return path.parent, root, receipt


def current_candidate(root, receipt):
    if receipt.get("status") not in {"staged", "validated", "validation_failed", "installing", "recovery_required", "rolling_back", "rollback_failed"}:
        raise ValueError("Receipt is not an installed candidate or interrupted installation.")
    if sha256(game_path(root, DLL)) != receipt["candidateSha256"]:
        raise RuntimeError("Current DLL differs from installed candidate; refusing this operation.")


def rollback(args):
    evidence, root, receipt = load_receipt(args.receipt)
    try:
        backup = evidence / "before" / DLL
        if sha256(backup) != receipt["beforeDllSha256"]:
            raise RuntimeError("Original DLL backup hash mismatch.")
        require_stopped(root, receipt)
        already_restored = (receipt.get("status") in {"rolling_back", "rollback_failed", "rolled_back", "install_failed_restored", "installing", "recovery_required"}
                            and sha256(game_path(root, DLL)) == receipt["beforeDllSha256"])
        if not already_restored:
            current_candidate(root, receipt)
            checkpoint(evidence, receipt, "rolling_back")
            swap_dll(root, backup, receipt["candidateSha256"], receipt["beforeDllSha256"], receipt)
        receipt["restoredSha256"] = receipt["beforeDllSha256"]
        checkpoint(evidence, receipt, "rolled_back")
        return receipt
    except (Exception, KeyboardInterrupt) as error:
        receipt["error"] = f"{type(error).__name__}: {error}"
        checkpoint(evidence, receipt, "rollback_failed")
        raise


def observe_start(args):
    evidence, root, receipt = load_receipt(args.receipt)
    current_candidate(root, receipt)
    observed = process_snapshot(root)
    matches = [process for process in observed["matches"] if process["pid"] == args.pid]
    if len(matches) != 1 or matches[0]["createTime"] < receipt["installedAtEpoch"]:
        raise RuntimeError("PID is not a new CharaStudio process at this game's executable path.")
    receipt["coldStart"] = {"status": "observed", "observedAt": now(), **matches[0]}
    checkpoint(evidence, receipt, receipt["status"])
    return receipt


def record_validation(args):
    evidence, root, receipt = load_receipt(args.receipt)
    current_candidate(root, receipt)
    receipt["validation"] = save_report(args.verified_report, evidence, receipt["candidateSha256"], False)
    checkpoint(evidence, receipt, "validated" if receipt["validation"]["status"] == "pass" else "validation_failed")
    return receipt


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    stage = commands.add_parser("install", aliases=["stage"], help="Back up and install only; no Studio launch")
    for flag in ("game-root", "candidate", "evidence-dir"):
        stage.add_argument(f"--{flag}", required=True)
    stage.add_argument("--verified-report", help="Optional pre-existing passing report matching candidate SHA")
    stage.set_defaults(action=install)
    for name, action, description in (
        ("rollback", rollback, "Restore only the original DLL; never restore preset/config"),
        ("observe-start", observe_start, "Record a manually started PID; this does not mark validation passed"),
        ("record-validation", record_validation, "Attach a real pass/fail/error report to the installed candidate"),
    ):
        command = commands.add_parser(name, help=description)
        command.add_argument("--receipt", required=True)
        if name == "observe-start":
            command.add_argument("--pid", type=int, required=True)
        if name == "record-validation":
            command.add_argument("--verified-report", required=True)
        command.set_defaults(action=action)
    args = parser.parse_args(argv)
    try:
        receipt = args.action(args)
        print(json.dumps({key: receipt.get(key) for key in ("status", "candidateSha256", "validation", "coldStart")}, ensure_ascii=False))
        return 0
    except (Exception, KeyboardInterrupt) as error:
        print(json.dumps({"status": "error", "error": f"{type(error).__name__}: {error}"}, ensure_ascii=False), file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
