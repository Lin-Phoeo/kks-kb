"""Offline regression; default/CI mode uses generated fixtures, never game inputs."""

import argparse
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import uuid


def sha(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def require(condition, message):
    if not condition:
        raise AssertionError(message)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cecil", type=Path, required=True, help="Existing Mono.Cecil.dll; nothing is downloaded")
    parser.add_argument("--local-acceptance", action="store_true", help="Enable explicitly supplied private metadata inputs")
    parser.add_argument("--original", type=Path)
    parser.add_argument("--r28", type=Path)
    parser.add_argument("--r31", type=Path)
    parser.add_argument("--ci", action="store_true", help="Forbid all private assembly inputs")
    parser.add_argument("--report", type=Path, help="JSON report; default is inside the ignored run directory")
    args = parser.parse_args()
    private_inputs = {key: value.resolve() for key in ("original", "r28", "r31") if (value := getattr(args, key))}
    if (args.ci or os.environ.get("CI", "").lower() not in ("", "0", "false")) and (private_inputs or args.local_acceptance):
        parser.error("Public CI must not use --local-acceptance or private game assemblies.")
    if private_inputs and not args.local_acceptance:
        parser.error("Private inputs require --local-acceptance.")
    if args.local_acceptance and "original" not in private_inputs:
        parser.error("--local-acceptance requires --original.")
    for path in (args.cecil, *private_inputs.values()):
        if not path.is_file():
            parser.error(f"Explicitly supplied input does not exist: {path}")

    tests = Path(__file__).resolve().parent
    component = tests.parent
    started = datetime.now(timezone.utc)
    run = tests / "private" / (started.strftime("%Y%m%dT%H%M%SZ-") + uuid.uuid4().hex[:8])
    run.mkdir(parents=True)
    report_path = args.report.resolve() if args.report else run / "report.json"
    if report_path.exists():
        shutil.copy2(report_path, run / "previous-report.json")
    source_paths = [*sorted((component / "tool").glob("*.cs")), component / "tool/Tool.csproj",
                    tests / "OfflineRegressionProbe.cs", tests / "OfflineRegressionProbe.csproj",
                    tests / "NuGet.Config", Path(__file__).resolve(), component / ".gitignore"]
    source_hashes = {p.relative_to(component).as_posix(): sha(p) for p in source_paths}
    input_hashes = {name: {"path": str(path), "sha256": sha(path)} for name, path in private_inputs.items()}
    results, commands = [], []
    environment = dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1", DOTNET_NOLOGO="1")

    def command(argv):
        argv = [str(v) for v in argv]
        completed = subprocess.run(argv, capture_output=True, text=True, encoding="utf-8", errors="replace",
                                   cwd=run, env=environment, timeout=120)
        index = len(commands)
        log = run / f"command-{index:02d}.txt"
        log.write_text(completed.stdout + "\n--- stderr ---\n" + completed.stderr, encoding="utf-8")
        commands.append({"argv": argv, "exit_code": completed.returncode, "log": str(log), "log_sha256": sha(log)})
        return completed

    def checked(argv):
        result = command(argv)
        require(result.returncode == 0, f"Command failed ({result.returncode}); see {commands[-1]['log']}")
        return result

    def case(name, action):
        first_command = len(commands)
        try:
            details = action()
            results.append({"name": name, "status": "passed", "details": details, "commands": list(range(first_command, len(commands)))})
            print(f"PASS {name}", flush=True)
            return details
        except Exception as error:
            results.append({"name": name, "status": "failed", "error": f"{type(error).__name__}: {error}",
                            "commands": list(range(first_command, len(commands)))})
            print(f"FAIL {name}: {error}", flush=True)
            return None

    try:
        sdk = checked(["dotnet", "--version"]).stdout.strip()
        artifacts = run / "build"
        snapshot = run / "source"
        for directory in ("tool", "probe"):
            (snapshot / directory).mkdir(parents=True)
        for path in source_paths:
            if path.parent == component / "tool":
                shutil.copy2(path, snapshot / "tool" / path.name)
        for name in ("OfflineRegressionProbe.cs", "OfflineRegressionProbe.csproj"):
            shutil.copy2(tests / name, snapshot / "probe" / name)
        for project in (snapshot / "tool/Tool.csproj", snapshot / "probe/OfflineRegressionProbe.csproj"):
            common = [str(project), "--artifacts-path", str(artifacts), f"-p:CecilPath={args.cecil.resolve()}", "-p:NuGetAudit=false"]
            checked(["dotnet", "restore", *common, "--configfile", tests / "NuGet.Config"])
            checked(["dotnet", "build", *common, "--no-restore", "--configuration", "Release", "--nologo"])
        tool = next(artifacts.glob("bin/Tool/release/Tool.dll"))
        probe = next(artifacts.glob("bin/OfflineRegressionProbe/release/OfflineRegressionProbe.dll"))
        fixtures = run / "fixtures"
        fixture_result = case("synthetic_actual_tool_functions", lambda: json.loads(checked([
            "dotnet", probe, "synthetic", tool, fixtures]).stdout))
        if fixture_result:
            require(fixture_result["Passed"], "Synthetic probe returned failure.")
            results.extend({"name": "synthetic/" + item["Name"], "status": item["Status"],
                            "details": item["Details"], "error": item["Error"]} for item in fixture_result["Cases"])
        sandbox = run / "sandbox"
        sandbox.mkdir()
        game = sandbox / "game"
        game.mkdir()
        malformed = sandbox / "malformed.dll"
        malformed.write_bytes(b"Not a PE or a managed assembly.\n")

        def rejected(name, argv, marker, preserved=(), absent=()):
            def action():
                before = {str(path): sha(path) for path in preserved}
                result = command(["dotnet", tool, *argv])
                require(result.returncode != 0, "Tool unexpectedly accepted the input.")
                require(marker in result.stdout + result.stderr, f"Wrong rejection; expected {marker!r}.")
                require(all(sha(path) == value for path, value in before.items()), "A rejected command changed an existing file.")
                require(all(not path.exists() for path in absent), "A rejected command created its output.")
                return {"exit_code": result.returncode, "expected_diagnostic": marker,
                        "preserved_hashes": before, "absent_outputs": [str(path) for path in absent]}
            return case(name, action)

        wrong_output = sandbox / "wrong-hash" / "output.dll"
        rejected("wrong_hash_rejected_before_output_creation", ["patch", fixtures / "unrelated.dll", game, wrong_output],
                 "Exact KKS", [fixtures / "unrelated.dll"], [wrong_output.parent])
        rejected("missing_input_rejected", ["analyze", sandbox / "missing.dll"], "Input assembly is missing")
        rejected("malformed_assembly_rejected", ["analyze", malformed], "BadImageFormatException", [malformed])
        rejected("unrelated_assembly_rejected", ["analyze", fixtures / "unrelated.dll"], "KKS plugin type missing")

        def analyze(path):
            return json.loads(checked(["dotnet", tool, "analyze", path]).stdout)

        def valid_analysis(path):
            data = analyze(path)
            require(data["Passed"] and not data["InvalidBranchTargets"], "Saved candidate analysis did not pass.")
            return data

        def references(original, candidate):
            data = json.loads(checked(["dotnet", probe, "references", original, candidate]).stdout)
            require(data["Passed"], "CLR assembly or type reference preservation failed.")
            return data

        if args.local_acceptance:
            source_dir = sandbox / "source"
            source_dir.mkdir()
            original = source_dir / "original.dll"
            shutil.copyfile(private_inputs["original"], original)
            sentinel = sandbox / "existing.dll"
            sentinel.write_bytes(b"existing-output-must-not-change")
            existing_dir = sandbox / "existing-dir"
            existing_dir.mkdir()
            (existing_dir / "sentinel").write_bytes(b"directory-must-not-change")
            rejected("existing_output_file_rejected", ["patch", original, game, sentinel], "Output must be new", [original, sentinel])
            rejected("existing_output_directory_rejected", ["patch", original, game, existing_dir], "Output must be new", [existing_dir / "sentinel"])
            for name, output in (("source", source_dir / "nested/output.dll"), ("game", game / "nested/output.dll")):
                rejected(f"output_inside_{name}_rejected", ["patch", original, game, output], "Output must be new", [original], [output.parent])
            rejected("input_overwrite_rejected", ["patch", original, game, original], "Output must be new", [original])
            output = sandbox / "game-sibling" / "fresh-candidate.dll"

            def patch():
                data = json.loads(checked(["dotnet", tool, "patch", original, game, output]).stdout)
                require(output.is_file() and data["candidateSha256"] == sha(output), "Reported hash does not match the saved output.")
                require(data["analysis"]["Passed"], "Patcher's post-write analysis failed.")
                return {"candidate": str(output), "sha256": sha(output), "patch_result": data}

            generated = case("fresh_patch_saved_outside_source_and_game", patch)
            if generated:
                case("fresh_saved_candidate_analyzed_in_new_process", lambda: valid_analysis(output))
                case("fresh_candidate_uses_original_clr_references", lambda: references(original, output))
                repatch = sandbox / "repatch" / "candidate.dll"
                rejected("fresh_candidate_repatch_rejected", ["patch", output, game, repatch], "Exact KKS", [output], [repatch.parent])
            if "r28" in private_inputs:
                def bad_branch():
                    data = analyze(private_inputs["r28"])
                    require(not data["Passed"] and len(data["InvalidBranchTargets"]) > 0, "r28's invalid branch was not detected.")
                    return data
                case("r28_bad_branch_detected_by_actual_tool", bad_branch)
            if "r31" in private_inputs:
                case("r31_saved_candidate_passes_actual_tool", lambda: valid_analysis(private_inputs["r31"]))
                case("r31_uses_original_clr_references", lambda: references(original, private_inputs["r31"]))
                r31_output = sandbox / "r31-repatch" / "candidate.dll"
                rejected("r31_repatch_rejected", ["patch", private_inputs["r31"], game, r31_output], "Exact KKS", [private_inputs["r31"]], [r31_output.parent])
        else:
            results.append({"name": "private_local_acceptance", "status": "skipped", "reason": "No private inputs in public/default CI mode."})
        for name in ("r28", "r31"):
            if args.local_acceptance and name not in private_inputs:
                results.append({"name": f"{name}_optional_comparison", "status": "skipped", "reason": "No explicit input supplied."})
        require(all(sha(path) == source_hashes[path.relative_to(component).as_posix()] for path in source_paths),
                "Tool/test source changed while running; rerun against the new snapshot.")
        require(all(sha(path) == input_hashes[name]["sha256"] for name, path in private_inputs.items()), "A private input changed.")
        results.append({"name": "source_and_private_input_hashes_unchanged", "status": "passed"})
    except Exception as error:
        results.append({"name": "runner", "status": "failed", "error": f"{type(error).__name__}: {error}"})
    finally:
        report = {"started_utc": started.isoformat(), "completed_utc": datetime.now(timezone.utc).isoformat(),
                  "passed": all(item["status"] != "failed" for item in results), "mode": "local-acceptance" if args.local_acceptance else "public-synthetic",
                  "source_hashes": source_hashes, "inputs": input_hashes, "cecil": {"path": str(args.cecil.resolve()), "sha256": sha(args.cecil)},
                  "sdk": locals().get("sdk"), "results": results, "commands": commands, "evidence_directory": str(run),
                  "limits": ["No Studio, game process, desktop or real game writes.",
                             "Only structural metadata and isolated CLI behavior; no claim of real shader/material behavior.",
                             "InvalidBranches is not a full IL stack, exception-region or CLR verifier.",
                             "Public CI excludes all private game inputs; no dependency downloads."]}
        report_path.parent.mkdir(parents=True, exist_ok=True)
        report_path.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        print(f"Report: {report_path}")
    return 0 if report["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
