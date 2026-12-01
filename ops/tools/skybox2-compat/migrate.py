"""Copy a KKS Studio scene with only confirmed Skybox2 v1 category fields patched."""

import argparse
import hashlib
import io
import json
import os
from pathlib import Path
import struct
import sys
import tempfile
import zlib
from dataclasses import asdict, dataclass
from importlib.metadata import version as package_version

sys.dont_write_bytecode = True
import msgpack
from kkloader.KoikatuSceneObjectLoader import KoikatuSceneObjectLoader


ROOT = Path(__file__).resolve().parent
GUID = "Az.Studio.Skybox2"
UAR = "com.bepis.sideloader.universalautoresolver"
GROUP, OLD, NEW = 119911, 2, 119911002
PREFABS = {
    1: "cloudy_drinking", 2: "go_above", 3: "grimm_night", 4: "ice_world",
    5: "interstellar", 6: "miramar", 7: "peace_water", 8: "stormy_days",
    9: "toon_star", 10: "violent_days",
}
SCENE_VERSION = "1.1.2.1"
LIMIT = 192 * 1024 * 1024
I32 = struct.Struct("<i")
BASE_SIZE = struct.calcsize("<i9fi?")


class Refused(ValueError):
    pass


def require(condition, reason):
    if not condition:
        raise Refused(reason)


def digest(data):
    return hashlib.sha256(data).hexdigest()


@dataclass(frozen=True)
class Item:
    key: int
    group: int
    category: int
    slot: int
    offset: int


class Reader(io.BytesIO):
    def __init__(self, data):
        super().__init__(data)
        self.size = len(data)
        self.keys = set()
        self.items = {}

    def read(self, size=-1):
        data = super().read(size)
        require(size == -1 or len(data) == size, "Truncated binary field")
        return data

    def integer(self):
        return I32.unpack(self.read(4))[0]

    def skip(self, size):
        require(0 <= size <= self.size - self.tell(), "Invalid binary length")
        self.seek(size, io.SEEK_CUR)

    def string(self):
        length = 0
        for shift in range(0, 35, 7):
            b = self.read(1)[0]
            length |= (b & 127) << shift
            if b < 128:
                require(length <= self.size - self.tell(), "Invalid string length")
                return self.read(length)
        raise Refused("Invalid .NET string length")


class Objects(KoikatuSceneObjectLoader):
    @classmethod
    def _dispatch_load(cls, stream, kind, obj, version):
        start = stream.tell()  # just after ObjectInfo.kind, including for nested children
        super()._dispatch_load(stream, kind, obj, version)
        info = obj["data"]
        key = info["dicKey"]
        require(key >= 0 and key not in stream.keys, "Duplicate or invalid object key")
        stream.keys.add(key)
        if kind == 1:
            group_at = start + BASE_SIZE
            raw = struct.unpack_from("<iii", stream.getbuffer(), group_at)
            require(raw == (info["group"], info["category"], info["no"]),
                    "Object parser and on-disk field layout disagree")
            stream.items[key] = Item(key, *raw, group_at + 4)


def png_end(data):
    require(data.startswith(b"\x89PNG\r\n\x1a\n"), "Missing PNG signature")
    view = memoryview(data)
    pos = 8
    while pos + 12 <= len(data):
        size, kind = struct.unpack_from(">I4s", data, pos)
        end = pos + 8 + size
        require(end + 4 <= len(data), "Truncated PNG chunk")
        crc = struct.unpack_from(">I", data, end)[0]
        require(zlib.crc32(view[pos + 4:end]) == crc, "PNG checksum mismatch")
        pos = end + 4
        if kind == b"IEND":
            require(size == 0, "Invalid IEND")
            return pos
    raise Refused("Missing IEND")


def skip_scene_settings(r):
    # SceneInfo.Save order in the pinned KKS build. Strings use .NET 7-bit lengths.
    r.skip(4 + 36 + 4 + 1 + 4 + 4 + 1)  # map through enableAOE
    r.string()  # aoeColor
    r.skip(4 + 1 + 12 + 1 + 8 + 1 + 1)  # radius through enableFog
    r.string()  # fogColor
    r.skip(8 + 1)
    r.string()
    r.string()  # sunThresholdColor, sunColor
    r.skip(4 + 3 + 4)
    r.string()  # ambientShadow
    r.skip(16)
    r.skip(r.integer())  # skyInfo
    for _ in range(11):  # active camera and ten presets
        camera_version = r.integer()
        require(camera_version in (1, 2), "Unsupported camera format")
        r.skip(24 + (4 if camera_version == 1 else 12) + 4)
    for _ in range(2):  # character and map light
        r.string()
        r.skip(13)
    r.skip(4 + 9 + 9 + 4)  # map light type, BGM, ENV, outside sound repeat
    r.string()
    r.skip(1)
    r.string()  # background
    r.string()  # frame
    require(r.string() == "\u3010KStudio\u3011".encode(), "Invalid Studio scene footer")


def unique_map(pairs):
    result = dict(pairs)
    require(len(result) == len(pairs), "Duplicate resolver field")
    return result


def resolver_records(payload):
    """Skip unrecognised plugin values as opaque MessagePack, including extension types."""
    u = msgpack.Unpacker(io.BytesIO(payload), raw=False, strict_map_key=False,
                         max_buffer_size=LIMIT)
    records = {}
    plugins = set()
    for _ in range(u.read_map_header()):
        plugin = u.unpack()
        require(isinstance(plugin, str) and plugin not in plugins, "Invalid plugin key")
        plugins.add(plugin)
        if plugin != UAR:
            u.skip()
            continue
        require(u.read_array_header() == 2, "Unknown UAR PluginData layout")
        v = u.unpack()
        require(type(v) is int and v == 0, "Unsupported UAR PluginData version")
        fields = set()
        for _ in range(u.read_map_header()):
            name = u.unpack()
            require(isinstance(name, str) and name not in fields, "Invalid UAR field")
            fields.add(name)
            if name != "itemInfo":
                u.skip()
                continue
            for _ in range(u.read_array_header()):
                blob = u.unpack()
                require(isinstance(blob, bytes), "Invalid itemInfo entry")
                ref = msgpack.unpackb(blob, raw=False, object_pairs_hook=unique_map)
                require(isinstance(ref, dict), "Invalid resolver entry")
                key, slot, guid = ref.get("SceneDicKey"), ref.get("Slot"), ref.get("ModID")
                require(type(key) is int and key >= 0 and key not in records and
                        type(slot) is int and isinstance(guid, str), "Ambiguous resolver entry")
                records[key] = (guid, slot)
    require(u.tell() == len(payload), "Extra data inside the KKEx payload")
    return records, sorted(plugins)


def inspect(data):
    require(len(data) <= LIMIT, "Scene exceeds the 192 MiB offline limit")
    require(package_version("kkloader") == "0.1.24", "Requires kkloader 0.1.24")
    start = png_end(data)
    r = Reader(data)
    r.seek(start)
    require(r.string() == SCENE_VERSION.encode(), "Unsupported SceneInfo version")
    root_count = r.integer()
    require(0 <= root_count <= (len(data) - r.tell()) // (8 + BASE_SIZE),
            "Invalid root count")
    for _ in range(root_count):
        key, kind = r.integer(), r.integer()
        obj = {"type": kind}
        Objects._dispatch_load(r, kind, obj, SCENE_VERSION)
        require(key == obj["data"]["dicKey"], "Root dictionary and object key disagree")
    skip_scene_settings(r)
    ext_start = r.tell()
    refs, plugins = {}, []
    if ext_start < len(data):
        require(r.string() == b"KKEx" and r.integer() == 3, "Unsupported scene extension")
        length = r.integer()
        require(0 < length <= len(data) - r.tell(), "Invalid KKEx payload length")
        refs, plugins = resolver_records(r.read(length))
        # Later bytes (including other plugins' private trailers) stay byte-for-byte intact.
    require(refs.keys() <= r.keys, "Sideloader references an absent object key")
    patches, unchanged = [], []
    for key, item in sorted(r.items.items()):
        ref = refs.get(key)
        if item.group != GROUP or item.category not in (OLD, NEW):
            continue
        if ref is None or ref[0] != GUID:
            unchanged.append({"key": key, "reason": "unrelated-or-unattributed"})
        elif item.slot != ref[1]:
            raise Refused(f"Skybox slot disagrees with the resolver at key {key}")
        elif item.category == NEW:
            unchanged.append({"key": key, "reason": "already-v2", "slot": item.slot})
        elif item.slot not in PREFABS:
            unchanged.append({"key": key, "reason": "unknown-v1-slot", "slot": item.slot})
        else:
            patches.append({**asdict(item), "new_category": NEW, "prefab": PREFABS[item.slot]})
    return {
        "version": SCENE_VERSION, "root_count": root_count, "object_count": len(r.keys),
        "plugins": plugins, "png_end": start, "png_sha256": digest(memoryview(data)[:start]),
        "extension_offset": ext_start, "extension_sha256": digest(memoryview(data)[ext_start:]),
        "patches": patches, "unchanged_candidates": unchanged,
    }


def patched_bytes(data, inspection):
    result = bytearray(data)
    for p in inspection["patches"]:
        offset = p["offset"]
        require(I32.unpack_from(data, offset)[0] == OLD, "Expected the v1 category")
        I32.pack_into(result, offset, NEW)
    return result


def publish(output, content):
    def already_there():
        require(not output.is_symlink() and output.is_file() and
                output.stat().st_size == len(content) and output.read_bytes() == content,
                "Output exists with different content or is not a regular file")
        return "existing-identical"

    if os.path.lexists(output):
        return already_there()
    # NTFS/POSIX hard link publishes a finished file atomically and refuses replacement.
    with tempfile.NamedTemporaryFile(dir=output.parent, prefix=".skybox2-", delete=False) as f:
        tmp = Path(f.name)
        try:
            f.write(content)
            f.flush()
            os.fsync(f.fileno())
            f.close()
            try:
                os.link(tmp, output)
            except FileExistsError:
                return already_there()
            return "created"
        finally:
            f.close()
            tmp.unlink(missing_ok=True)


def migrate(source, output=None):
    source = Path(source).resolve(strict=True)
    require(source.suffix.lower() == ".png" and source.is_file(), "Expected a scene .png")
    if output is not None:
        output = Path(output)
        parent = output.parent.resolve(strict=True)
        require(parent.is_relative_to(ROOT) and output.suffix.lower() == ".png" and
                not output.is_symlink(), "Choose a new .png inside skybox2-compat")
        output = parent / output.name
        require(output != source and not (output.exists() and output.samefile(source)),
                "Input and output must be different files")
    with source.open("rb") as f:
        require(os.fstat(f.fileno()).st_size <= LIMIT, "Scene exceeds the 192 MiB offline limit")
        data = f.read(LIMIT + 1)
    info = inspect(data)
    before = digest(data)
    report = {"source": str(source), "source_sha256": before, "bytes": len(data),
              "status": "unchanged", **info}
    if info["patches"]:
        result = patched_bytes(data, info)
        report["migrated_sha256"] = digest(result)
        report["status"] = "preview" if output is None else publish(output, result)
        if output is not None:
            report["output"] = str(output)
    return report


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("source", type=Path)
    cli.add_argument("-o", "--output", type=Path, help="new PNG in this tool's directory tree")
    args = cli.parse_args()
    try:
        print(json.dumps(migrate(args.source, args.output), indent=2, ensure_ascii=True))
    except Exception as error:
        print(json.dumps({"status": "refused", "error": f"{type(error).__name__}: {error}"}))
        sys.exit(2)
