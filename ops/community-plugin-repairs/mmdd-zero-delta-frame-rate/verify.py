"""Run extracted MMDD/dispatcher/frame-gate functions with synthetic collaborators."""
from pathlib import Path
import argparse
import hashlib
import json
import os
import re
import subprocess
import sys
from types import SimpleNamespace

from patch import CANDIDATE, ORIGINAL, new_output, sha

HERE = Path(__file__).resolve().parent
ENGINE = '399c2b79cd3885b3c76d0ff35e33796b884ff07a0736e553d1810d74bcab2fe3'
PLAYLIST = '971467e4bdd7c8ac4b821ebca10c52eab9051dc39045e78f514f495e7d828f40'


def extract(path, signature, indent='', selector=None):
    lines = path.read_text(encoding='utf-8-sig').splitlines()
    starts = [i for i, line in enumerate(lines) if line == indent + signature]
    if selector:
        starts = [i for i in starts if selector in '\n'.join(lines[i:i+5])]
    if len(starts) != 1:
        raise ValueError('Expected one source function: ' + signature)
    start = starts[0]
    end = len(lines)
    for index in range(start + 1, len(lines)):
        line = lines[index]
        if line.strip() and not line.lstrip().startswith('#') and len(line) - len(line.lstrip()) <= len(indent):
            end = index
            break
    text = '\n'.join(lines[start:end]) + '\n'
    return text, start + 1


class TimeSource:
    def __init__(self, delta):
        self.value = delta
        self.reads = 0

    @property
    def deltaTime(self):
        self.reads += 1
        return self.value

    @property
    def unscaledDeltaTime(self):
        raise AssertionError('Frame-rate stability gate must continue using scaled time.')


class SyntheticMotion:
    isPlaying = False

    def __init__(self):
        self.start_calls = 0
        self.verify_calls = 0

    def start(self):
        self.start_calls += 1

    def verify(self):
        self.verify_calls += 1


def build_scope(script, engine, playlist):
    hook, line = extract(script, 'def hook_update(game, evid, u_param):')
    update, _ = extract(engine, 'def Update(self):', '    ', 'BaseController.Update(self)')
    dispatch, _ = extract(engine, 'def event_dispatch(self, eventid, param):', '    ')
    gate, _ = extract(playlist, 'def startAfterFpsStable(game, param):')
    scope = {'BaseController': SimpleNamespace(Update=lambda game: None),
             'time': SimpleNamespace(clock=lambda: 100.0),
             'Input': SimpleNamespace(GetMouseButtonDown=lambda button: False)}
    exec(compile('\n' * (line - 1) + hook, str(script), 'exec'), scope)
    exec(compile('class SyntheticEngine(object):\n' + update + dispatch, str(engine), 'exec'), scope)
    exec(compile(gate, str(playlist), 'exec'), scope)
    return scope


def make_game(scope, delta, old_fps=60.0):
    scope['Time'] = TimeSource(delta)
    game = scope['SyntheticEngine']()
    game.gdata = SimpleNamespace(mmdd=SyntheticMotion(), mmdd_config=SimpleNamespace(autoBackup=False),
                                 mmdd_suspendShortcut=True, mmdd_frame=0, mmdd_fps=old_fps)
    game.scenedata = SimpleNamespace(autoVerifyTimer=100.0)
    game.visible = False
    game.updFunc = None
    game.updFuncJob = []
    game.timers = []
    game.UpdateKeyChecks = lambda: None
    game.listener_calls = 0

    def listener(game, event, param):
        game.listener_calls += 1

    game._eventListenerDic = {'update': [(scope['hook_update'], 'mmdd_update'), (listener, 'sentinel')]}
    return game


def test_script(script, engine, playlist):
    scope = build_scope(script, engine, playlist)
    checks = []

    def check(name, passed):
        checks.append({'name': name, 'passed': bool(passed)})

    for label, delta, fps in [('zero', 0.0, 0), ('negative', -.02, 0), ('positive', .02, 50.0),
                              ('signed-zero', -0.0, 0), ('positive-fast', .008, 125.0)]:
        game = make_game(scope, delta)
        error = None
        try:
            game.Update()
        except Exception as exc:
            error = type(exc).__name__
        check(label + ': no frame-rate exception', error is None)
        check(label + ': exact frame rate', game.gdata.mmdd_fps == fps)
        check(label + ': dispatcher continues', game.listener_calls == 1)
        check(label + ': one frame and one time sample', game.gdata.mmdd_frame == 1 and scope['Time'].reads == 1)

    game = make_game(scope, .02)
    game.Update()
    scope['Time'].value = 0.0
    zero_error = None
    try:
        game.Update()
    except Exception as exc:
        zero_error = type(exc).__name__
    params = [game.gdata.mmdd, 2, True, 9, 2]
    done = scope['startAfterFpsStable'](game, params)
    check('pause clears stale positive fps', zero_error is None and game.gdata.mmdd_fps == 0)
    check('actual playlist gate stays pending and resets count', not done and params[4] == 0 and game.gdata.mmdd.start_calls == 0)
    scope['Time'].value = .02
    for _ in range(3):
        game.Update()
        done = scope['startAfterFpsStable'](game, params)
    check('actual playlist gate resumes after positive samples', done and game.gdata.mmdd.start_calls == 1)

    game = make_game(scope, 0.0)
    game.scenedata.autoVerifyTimer = 97.0
    error = None
    try:
        game.Update()
    except Exception as exc:
        error = type(exc).__name__
    check('zero frame continues existing MMDD housekeeping', error is None and game.gdata.mmdd.verify_calls == 1)
    game = make_game(scope, .02)

    def unrelated_failure(game, event, param):
        raise RuntimeError('synthetic unrelated callback error')

    game._eventListenerDic['update'].append((unrelated_failure, 'unrelated'))
    error = None
    try:
        game.Update()
    except Exception as exc:
        error = type(exc).__name__
    check('unrelated callback error not swallowed', error == 'RuntimeError')
    return {'passed': sum(x['passed'] for x in checks), 'failed': sum(not x['passed'] for x in checks), 'checks': checks}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ['original', 'engine', 'playlist', 'output']:
        parser.add_argument('--' + name, type=Path, required=True)
    args = parser.parse_args()
    inputs = [args.original.resolve(strict=True), args.engine.resolve(strict=True), args.playlist.resolve(strict=True)]
    if [sha(path.read_bytes()) for path in inputs] != [ORIGINAL, ENGINE, PLAYLIST]:
        parser.error('Exact reviewed original, engine and playlist scripts required.')
    output = new_output(args.output, *inputs)
    output.mkdir(parents=True)
    candidate = output / 'candidate/mmddirector.py'
    result = subprocess.run([sys.executable, '-B', str(HERE/'patch.py'), '--original', str(inputs[0]), '--output', str(candidate)], capture_output=True)
    (output/'patch.log').write_bytes(result.stdout + result.stderr)
    if result.returncode != 0 or sha(candidate.read_bytes()) != CANDIDATE:
        raise RuntimeError('Patch generation failed.')
    outcomes = {}
    for label, script in [('original', inputs[0]), ('candidate', candidate)]:
        outcomes[label] = test_script(script, inputs[1], inputs[2])
        (output/(label+'-result.json')).write_text(json.dumps(outcomes[label], indent=2)+'\n', encoding='utf-8')
    if (outcomes['original']['passed'], outcomes['original']['failed'],
            outcomes['candidate']['passed'], outcomes['candidate']['failed']) != (14, 11, 25, 0):
        raise RuntimeError('Actual-source red/green comparison failed.')
    refusals = []
    cases = [('unknown', inputs[1], output/'unknown.py'), ('repatch', candidate, output/'twice.py'),
             ('same-file', inputs[0], inputs[0]), ('existing', inputs[0], candidate),
             ('runtime', inputs[0], output/'BepInEx/plugins/never.py'),
             ('content', inputs[0], output/'UserData/never.py'), ('repository', inputs[0], HERE/'never.py')]
    link = output/'dangling-output';absent = output/'absent'
    os.symlink(absent, link, target_is_directory=True)
    cases.append(('dangling-link', inputs[0], link/'never.py'))
    for label, original, target in cases:
        before = sha(target.read_bytes()) if target.is_file() else None
        result = subprocess.run([sys.executable, '-B', str(HERE/'patch.py'), '--original', str(original), '--output', str(target)], capture_output=True)
        after = sha(target.read_bytes()) if target.is_file() else None
        if result.returncode == 0 or before != after or (before is None and target.exists()):
            raise RuntimeError('Refusal failed: ' + label)
        refusals.append(label)
    if absent.exists() or [sha(p.read_bytes()) for p in inputs] != [ORIGINAL, ENGINE, PLAYLIST]:
        raise RuntimeError('Inputs or linked destination changed.')
    report = {'originalSha256': ORIGINAL, 'outputSha256': CANDIDATE,
              'checks': {k:{n:v[n] for n in ['passed','failed']} for k,v in outcomes.items()},
              'refusalChecks': refusals, 'actualSourceFunctions': 4,
              'runtime': 'CPython with actual extracted function text and synthetic collaborators',
              'originalModulesImported': False, 'installed': False, 'nativeIronPythonVerified': False,
              'scope': 'Full MMDD hook, engine Update/dispatch and playlist wait function; zero/scaled semantics and callback continuation only.'}
    (output/'verification-summary.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
    print(json.dumps(report,indent=2))


if __name__ == '__main__':
    main()
