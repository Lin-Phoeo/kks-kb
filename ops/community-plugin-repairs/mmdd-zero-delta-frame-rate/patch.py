"""Guard one exact MMDD frame-rate calculation without changing scaled-time semantics."""
from pathlib import Path
import argparse
import hashlib
import json

ORIGINAL = 'f222143ecf24c4346c0b6f3e9f668bf0dc3f79c88a4bf69f94ca46c07d03f182'
CANDIDATE = '3b586c90f4aa2c9c6725ba0b9550b7a8ba44f1bf663bfadaee454bfe685ee09b'
OLD = b'    game.gdata.mmdd_fps = 1 / Time.deltaTime'
NEW = (b'    frame_delta = Time.deltaTime\r\n'
       b'    game.gdata.mmdd_fps = 1 / frame_delta if frame_delta > 0 else 0')


def sha(raw):
    return hashlib.sha256(raw).hexdigest()


def new_output(path, *inputs):
    raw = path.absolute()
    for item in [raw, *raw.parents]:
        if item.is_symlink() or getattr(item, 'is_junction', lambda: False)():
            raise ValueError('Linked output is not allowed.')
    output = raw.resolve()
    if output.exists() or output in [p.resolve() for p in inputs]:
        raise ValueError('A new distinct output is required.')
    for parent in [output, *output.parents]:
        if ((parent / '.git').exists() or parent.name.casefold() in
                ('bepinex', 'userdata', 'mods', 'abdata') or parent.name.casefold().endswith('_data')):
            raise ValueError('Repository, runtime and content output is not allowed.')
        if (parent / 'CharaStudio.exe').is_file() and output.relative_to(parent).parts[0] != '.scratch':
            raise ValueError('Only private scratch output is allowed within a game installation.')
    return output


def patch_bytes(raw):
    if sha(raw) != ORIGINAL:
        raise ValueError('Unsupported original script SHA-256.')
    if raw.count(OLD) != 1:
        raise ValueError('Unexpected frame-rate assignment count.')
    offset = raw.index(OLD)
    candidate = raw[:offset] + NEW + raw[offset + len(OLD):]
    if sha(candidate) != CANDIDATE:
        raise ValueError('Unexpected candidate SHA-256.')
    if candidate[:offset] != raw[:offset] or candidate[offset + len(NEW):] != raw[offset + len(OLD):]:
        raise ValueError('Unrelated bytes changed.')
    return candidate, offset


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--original', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    source = args.original.resolve(strict=True)
    output = new_output(args.output, source)
    receipt = new_output(Path(str(output) + '.receipt.json'), source)
    raw = source.read_bytes()
    candidate, offset = patch_bytes(raw)
    output.parent.mkdir(parents=True, exist_ok=True)
    with output.open('xb') as stream:
        stream.write(candidate)
    result = {'originalSha256': sha(raw), 'outputSha256': sha(candidate), 'replacedAssignments': 1,
              'originalLine': raw[:offset].count(b'\n') + 1, 'lineDelta': 1,
              'otherBytesUnchanged': True, 'scaledTimePreserved': True,
              'nonpositiveFrameRate': 0, 'installed': False, 'nativeVerified': False}
    with receipt.open('x', encoding='utf-8') as stream:
        json.dump(result, stream, indent=2)
        stream.write('\n')
    print(json.dumps(result, indent=2))


if __name__ == '__main__':
    main()
