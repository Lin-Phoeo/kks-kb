"""Run one explicitly armed Studio acceptance session and retain its evidence."""

import argparse
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import time

import psutil


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-root", type=Path, required=True)
    parser.add_argument("--harness", type=Path, required=True)
    parser.add_argument("--candidate", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--timeout", type=int, default=240)
    args = parser.parse_args()
    root = args.game_root.resolve(strict=True)
    out = args.out.resolve()
    exe = root / "CharaStudio.exe"
    installed = root / "BepInEx/plugins/KKS_ShaderManagementTool.dll"
    preset = root / "BepInEx/plugins/ShaderManagementTool.sav"
    harness = root / "BepInEx/plugins/Codex.ShaderManagementTool.RuntimeHarness.dll"
    for process in psutil.process_iter(["name", "exe"]):
        if process.info["name"].lower() == "charastudio.exe":
            raise RuntimeError("Close the existing Studio instance before this acceptance run.")
    if harness.exists():
        raise RuntimeError("An acceptance harness is already installed; inspect it before another run.")
    candidate_sha = digest(args.candidate)
    if digest(installed) != candidate_sha:
        raise RuntimeError("Installed plugin does not match the requested candidate.")
    out.mkdir(parents=True, exist_ok=False)
    shutil.copy2(preset, out / "preset-before.bin")
    shutil.copy2(args.harness, out / "harness.dll")
    harness_sha = digest(args.harness)
    (out / "request.txt").write_text(candidate_sha + "\n" + digest(preset) + "\n", encoding="ascii")
    env = dict(os.environ, KKS_SMT_ACCEPTANCE_DIR=str(out))
    receipt = {
        "startedUtc": datetime.now(timezone.utc).isoformat(),
        "candidateSha256": candidate_sha,
        "harnessSha256": harness_sha,
        "presetBeforeSha256": digest(preset),
        "status": "prepared",
    }
    process = None
    live = None
    try:
        shutil.copy2(args.harness, harness)
        if digest(harness) != harness_sha:
            raise RuntimeError("Harness copy mismatch.")
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = 0
        log = out / "unity.log"
        process = subprocess.Popen(
            [str(exe), "-force-d3d11", "-screen-fullscreen", "0", "-screen-width", "1280", "-screen-height", "720", "-logFile", str(log)],
            cwd=root, env=env, startupinfo=startup, creationflags=subprocess.DETACHED_PROCESS,
        )
        live = psutil.Process(process.pid)
        receipt.update(pid=process.pid, exe=live.exe(), createTime=live.create_time(), commandLine=live.cmdline(), status="running")
        if Path(live.exe()).resolve() != exe or str(log) not in " ".join(live.cmdline()):
            raise RuntimeError("Unexpected Studio process identity.")
        (out / "launch.json").write_text(json.dumps(receipt, indent=2), encoding="utf-8")
        print(json.dumps({"started": process.pid, "out": str(out)}, ensure_ascii=False), flush=True)
        deadline = time.monotonic() + args.timeout
        while process.poll() is None and not (out / "result.json").exists() and time.monotonic() < deadline:
            time.sleep(1)
        if (out / "result.json").exists():
            result = json.loads((out / "result.json").read_text(encoding="utf-8-sig"))
            if result.get("candidateSha256", "").lower() != candidate_sha or result.get("processId") != process.pid:
                raise RuntimeError("Result does not belong to the launched process and candidate.")
            receipt["resultStatus"] = result.get("status")
            receipt["resultSha256"] = digest(out / "result.json")
            receipt["status"] = "completed"
            print(json.dumps(result, ensure_ascii=False), flush=True)
        else:
            receipt["status"] = "no_result"
            raise RuntimeError("Studio did not produce an acceptance result; inspect the retained log.")
    finally:
        if process is not None and process.poll() is None:
            try:
                process.wait(timeout=8)
                receipt["forcedExit"] = False
            except subprocess.TimeoutExpired:
                owned = psutil.Process(process.pid)
                if Path(owned.exe()).resolve() != exe or abs(owned.create_time() - receipt["createTime"]) > 0.05:
                    raise RuntimeError("Studio process identity changed; refusing to terminate it.")
                owned.terminate()
                process.wait(timeout=15)
                receipt["forcedExit"] = True
        if process is not None:
            receipt["exitCode"] = process.returncode
        if harness.exists():
            if digest(harness) != harness_sha:
                raise RuntimeError("Harness changed; refusing to archive an unrecognized file.")
            shutil.move(str(harness), str(out / "harness-loaded.dll"))
        receipt["presetAfterSha256"] = digest(preset)
        receipt["presetUnchanged"] = receipt["presetAfterSha256"] == receipt["presetBeforeSha256"]
        receipt["finishedUtc"] = datetime.now(timezone.utc).isoformat()
        (out / "completion.json").write_text(json.dumps(receipt, indent=2), encoding="utf-8")
    return 0 if receipt.get("resultStatus") == "pass" and receipt["presetUnchanged"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
