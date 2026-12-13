# Offline regression

Requirements: an installed .NET 10 SDK, Python 3.8+ and an existing Mono.Cecil 0.10.4 DLL. No packages are downloaded; restore uses an empty package source list. Source snapshots, build output, synthetic binaries, private candidates and command receipts stay under the ignored `tests/private/` directory.

From this directory, the public/default suite is:

```powershell
py run_offline.py --ci --cecil <path-to-existing-Mono.Cecil.dll>
```

This generates its own IL fixtures and invokes the compiled production `InvalidBranches` and `PromoteShortBranches` functions through reflection. It checks signed branch boundaries, disk round trips, dangling branch/switch targets and promotion preservation, then runs the real CLI against bad inputs. It does not clone the production analysis algorithm. Branch fixtures test metadata addresses, not stack correctness or executable game behavior.

Private acceptance is opt-in and forbidden with `--ci` or a truthy `CI` environment variable:

```powershell
py run_offline.py --cecil <path-to-existing-Mono.Cecil.dll> --local-acceptance --original <original-plugin.dll> --r28 <bad-candidate.dll> --r31 <reference-candidate.dll> --report <local-report.json>
```

`--r28` and `--r31` are optional. An explicitly supplied missing file fails instead of silently skipping. The original is copied into an isolated source folder; overwrite and game-directory protection tests use simulated directories there. The suite writes a fresh candidate, analyzes it in another process, rejects repatching and checks assembly/type-reference scopes against the original CLR. External input files are only read and their hashes must remain unchanged.

`analyze` may exit zero while its JSON says `Passed: false`; assertions check the JSON. A caught r28 branch, a passing r31 analysis and a passing fresh candidate are separate results. Reports include current source hashes, input hashes and command receipts; an earlier report is retained privately when replaced. Neither game binaries nor these private reports belong in public CI artifacts. Passing does not establish shader rendering, preset application or Studio compatibility.
