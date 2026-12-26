"""Patch exact Kokyu Studio readers and compare actual CIL against synthetic objects."""
from pathlib import Path
import argparse
import hashlib
import json
import os
import shutil
import subprocess

HERE = Path(__file__).resolve().parent
ORIGINAL = 'ad2751af5be75e6a3b0274d6cc31ede1b80b889758845fc2f3c0802d7815faf4'
CANDIDATE = '52a24a99d9825e630f48a341a24a1be9a4de2c81dbcd3349a5f0de57ffb68029'


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def linked(path):
    return any(p.is_symlink() or getattr(p, 'is_junction', lambda: False)()
               for p in [path, *path.parents])


def output_allowed(path):
    raw = path.absolute()
    if raw.exists() or linked(raw):
        return False
    output = raw.resolve()
    for parent in [output, *output.parents]:
        if (parent / '.git').exists() or parent.name.casefold() in (
                'bepinex', 'userdata', 'mods', 'abdata') or parent.name.casefold().endswith('_data'):
            return False
        if (parent / 'CharaStudio.exe').is_file() and output.relative_to(parent).parts[0] != '.scratch':
            return False
    return True


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ['original', 'cecil', 'output']:
        parser.add_argument('--' + name, type=Path, required=True)
    args = parser.parse_args()
    original = args.original.resolve(strict=True)
    cecil = args.cecil.resolve(strict=True)
    if not output_allowed(args.output):
        parser.error('A new unlinked output outside repositories, runtime and content is required.')
    if sha(original) != ORIGINAL:
        parser.error('Exact reviewed KKS_Kokyu.dll original SHA-256 required.')
    output = args.output.resolve()
    cecil_hash = sha(cecil)
    output.mkdir(parents=True)

    def run(command, label, expected=0):
        result = subprocess.run(command, capture_output=True)
        (output / (label + '.log')).write_bytes(result.stdout + result.stderr)
        if result.returncode != expected:
            raise RuntimeError(label + ': unexpected exit ' + str(result.returncode))

    build = output / 'build'
    for project in ['tool/Tool.csproj', 'tests/Probe.csproj']:
        run(['dotnet', 'build', str(HERE / project), '-c', 'Release', '--artifacts-path', str(build),
             '-p:CecilPath=' + str(cecil), '--nologo'], 'build-' + Path(project).stem)
    tool = build / 'bin/Tool/release/Tool.dll'
    fixture = build / 'bin/Probe/release/Probe.dll'
    candidate = output / 'candidate/KKS_Kokyu.dll'
    results = {}

    def probe(label, binary, failures):
        target = output / label / 'Probe.dll'
        run(['dotnet', str(tool), 'extract', str(binary), str(fixture), str(target)], 'extract-' + label)
        shutil.copyfile(fixture.with_suffix('.runtimeconfig.json'), target.with_suffix('.runtimeconfig.json'))
        result_path = target.parent / 'result.json'
        run(['dotnet', str(target), str(result_path)], 'probe-' + label, expected=1 if failures else 0)
        result = json.loads(result_path.read_text(encoding='utf-8'))
        if result['passed'] + result['failed'] != 20 or result['failed'] != failures:
            raise RuntimeError('Unexpected actual-CIL comparison: ' + label)
        results[label] = {key: result[key] for key in ['passed', 'failed']}

    probe('original', original, 10)
    run(['dotnet', str(tool), 'patch', str(original), str(candidate)], 'patch')
    if sha(candidate) != CANDIDATE:
        raise RuntimeError('Unexpected candidate SHA-256; do not install.')
    probe('candidate', candidate, 0)

    guards = []
    for label, command, target in [
        ('unknown-input', ['patch', str(fixture), str(output / 'unknown.dll')], output / 'unknown.dll'),
        ('repatch', ['patch', str(candidate), str(output / 'twice.dll')], output / 'twice.dll'),
        ('in-place', ['patch', str(original), str(original)], original),
        ('existing-output', ['patch', str(original), str(candidate)], candidate),
        ('runtime-output', ['patch', str(original), str(output / 'BepInEx/plugins/never.dll')], output / 'BepInEx/plugins/never.dll'),
        ('content-output', ['patch', str(original), str(output / 'UserData/never.dll')], output / 'UserData/never.dll'),
        ('repository-output', ['patch', str(original), str(HERE / 'never.dll')], HERE / 'never.dll'),
        ('unknown-extract', ['extract', str(fixture), str(fixture), str(output / 'bad-probe.dll')], output / 'bad-probe.dll'),
        ('extract-over-fixture', ['extract', str(original), str(fixture), str(fixture)], fixture),
    ]:
        before = sha(target) if target.is_file() else None
        result = subprocess.run(['dotnet', str(tool), *command], capture_output=True)
        after = sha(target) if target.is_file() else None
        if result.returncode == 0 or before != after or (before is None and target.exists()):
            raise RuntimeError('Refusal failed: ' + label)
        guards.append(label)
    link = output / 'dangling-output-link'
    absent = output / 'must-stay-absent'
    os.symlink(absent, link, target_is_directory=True)
    if output_allowed(link / 'candidate.dll'):
        raise RuntimeError('Wrapper accepted dangling output link.')
    rejected = subprocess.run(['dotnet', str(tool), 'patch', str(original), str(link / 'candidate.dll')], capture_output=True)
    if rejected.returncode == 0 or absent.exists():
        raise RuntimeError('Tool accepted dangling output link.')
    guards += ['wrapper-dangling-link', 'tool-dangling-link']
    if sha(original) != ORIGINAL or sha(cecil) != cecil_hash:
        raise RuntimeError('An input changed during verification.')
    receipt = json.loads(Path(str(candidate) + '.receipt.json').read_text(encoding='utf-8'))
    report = {**receipt, 'actualCilMethods': 3, 'checks': results, 'refusalChecks': guards,
              'fixtureScope': 'Actual reader CIL; synthetic Studio/Unity/controller properties, no game dependencies or original module initialization.',
              'runtimeVerified': False, 'installed': False}
    (output / 'verification-summary.json').write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    print(json.dumps(report, indent=2))


if __name__ == '__main__':
    main()
