"""Generate a precise Pose Browser backup guard and verify actual CIL in isolated files."""
from pathlib import Path
import argparse
import hashlib
import json
import os
import shutil
import subprocess

HERE = Path(__file__).resolve().parent
ORIGINAL = '2447acc863c7e858de85c3504f8db34bb2aedfe48aafbc1c91901be099dd1bca'
CANDIDATE = '69416bc1404c0c49a84ac6ee15dc0e8b20e36203a86f2167f9a5578b1cb20fff'


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def linked(path):
    return any(p.is_symlink() or getattr(p, 'is_junction', lambda: False)()
               for p in [path, *path.parents])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ('original', 'cecil', 'output'):
        parser.add_argument('--' + name, type=Path, required=True)
    args = parser.parse_args()
    original, cecil = args.original.resolve(strict=True), args.cecil.resolve(strict=True)
    raw_output, output = args.output.absolute(), args.output.resolve()
    if raw_output.exists() or output.exists() or linked(raw_output):
        parser.error('A new output outside linked directories is required.')
    for parent in [output, *output.parents]:
        if (parent / '.git').exists() or parent.name.casefold() in ('bepinex', 'userdata', 'mods', 'abdata') or parent.name.casefold().endswith('_data'):
            parser.error('Output cannot be inside repository, runtime or content directories.')
        if (parent / 'CharaStudio.exe').is_file() and output.relative_to(parent).parts[0] != '.scratch':
            parser.error('Only private scratch output is permitted inside a game installation.')
    if sha(original) != ORIGINAL:
        parser.error('Exact original KKS Pose Browser 2.6.2 SHA-256 required.')
    cecil_hash = sha(cecil)
    output.mkdir(parents=True)

    def run(command, label, expected=0):
        result = subprocess.run(command, capture_output=True, text=True, encoding='utf-8', errors='replace')
        (output / (label + '.log')).write_text(result.stdout + result.stderr, encoding='utf-8')
        if result.returncode != expected:
            raise RuntimeError(label + ': unexpected exit ' + str(result.returncode))

    build = output / 'build'
    for project in ['tool/Tool.csproj', 'tests/Probe.csproj']:
        run(['dotnet', 'build', str(HERE / project), '-c', 'Release', '--artifacts-path', str(build),
             '-p:CecilPath=' + str(cecil), '--nologo'], 'build-' + Path(project).stem)
    tool = build / 'bin/Tool/release/Tool.dll'
    fixture = build / 'bin/Probe/release/Probe.dll'
    candidate = output / 'candidate/KKSSandbox.PoseBrowser.dll'
    run(['dotnet', str(tool), 'patch', str(original), '-', str(candidate)], 'patch')
    if sha(candidate) != CANDIDATE:
        raise RuntimeError('Unexpected candidate hash; do not install.')
    results = {}
    for label, binary, failures in [('original', original, 21), ('candidate', candidate, 0)]:
        probe = output / label / 'Probe.dll'
        run(['dotnet', str(tool), 'extract', str(binary), str(fixture), str(probe)], 'extract-' + label)
        shutil.copyfile(fixture.with_suffix('.runtimeconfig.json'), probe.with_suffix('.runtimeconfig.json'))
        result_path = output / label / 'result.json'
        run(['dotnet', str(probe), str(output / ('temp-files-' + label)), str(result_path)],
            'probe-' + label, expected=1 if failures else 0)
        result = json.loads(result_path.read_text(encoding='utf-8'))
        if result['passed'] + result['failed'] != 37 or result['failed'] != failures:
            raise RuntimeError('Unexpected actual-CIL comparison: ' + label)
        results[label] = {k: result[k] for k in ['passed', 'failed']}

    guards = []
    for label, mode, source, aux, target in [
        ('unknown-original', 'patch', fixture, '-', output/'unknown.dll'),
        ('repatch', 'patch', candidate, '-', output/'twice.dll'),
        ('in-place', 'patch', original, '-', original),
        ('existing-output', 'patch', original, '-', candidate),
        ('runtime-output', 'patch', original, '-', output/'BepInEx/plugins/DO_NOT_CREATE.dll'),
        ('content-output', 'patch', original, '-', output/'UserData/DO_NOT_CREATE.dll'),
        ('repository-output', 'patch', original, '-', HERE/'DO_NOT_CREATE.dll'),
        ('unknown-extraction', 'extract', fixture, fixture, output/'unreviewed-probe.dll')]:
        before = sha(target) if target.is_file() else None
        result = subprocess.run(['dotnet', str(tool), mode, str(source), str(aux), str(target)], capture_output=True)
        after = sha(target) if target.is_file() else None
        if result.returncode == 0 or before != after or (before is None and target.exists()):
            raise RuntimeError('Refusal failed: ' + label)
        guards.append(label)
    link = output / 'dangling-output-link'
    absent_target = output / 'must-stay-absent'
    os.symlink(absent_target, link, target_is_directory=True)
    if not linked(link / 'candidate.dll'):
        raise RuntimeError('Wrapper did not reject a dangling link.')
    result = subprocess.run(['dotnet', str(tool), 'patch', str(original), '-',
                             str(link / 'candidate.dll')], capture_output=True)
    if result.returncode == 0 or absent_target.exists():
        raise RuntimeError('Direct tool did not reject a dangling link.')
    guards.extend(['wrapper-dangling-link', 'direct-tool-dangling-link'])
    if sha(original) != ORIGINAL or sha(cecil) != cecil_hash:
        raise RuntimeError('An input changed during verification.')
    receipt = json.loads(Path(str(candidate) + '.receipt.json').read_text(encoding='utf-8'))
    report = {**receipt, 'actualCilMethods': 9, 'checks': results, 'refusalChecks': guards,
              'installed': False, 'runtimeVerified': False,
              'scope': 'Real temporary System.IO and nine extracted CIL methods; synthetic logger, tag database, pose serialization and Unity collaborators. No real user poses or capture/repair UI execution.'}
    (output/'verification-summary.json').write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    print(json.dumps(report, indent=2))


if __name__ == '__main__':
    main()
