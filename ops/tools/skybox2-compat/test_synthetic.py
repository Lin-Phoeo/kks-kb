"""Exercise the offline CLI using only scenes generated here, including their thumbnails."""
import json
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import unittest
import zlib

import msgpack
from kkloader import KoikatuSceneData

import migrate


HERE = Path(__file__).resolve().parent
GROUP, OLD, NEW = 119911, 2, 119911002
GUID = "Az.Studio.Skybox2"
RESOLVER = "com.bepis.sideloader.universalautoresolver"
ZERO = dict(x=0, y=0, z=0)
SCALE = dict(x=1, y=1, z=1)
INK = dict(r=0.25, g=0.5, b=1, a=0.75)
OPAQUE = b"fixture" + struct.pack("<3i", GROUP, OLD, 1)


def thumbnail():
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    header = struct.pack(">2I5B", 1, 1, 8, 6, 0, 0, 0)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header)
            + chunk(b"IDAT", zlib.compress(bytes([0, 63, 90, 175, 255]))) + chunk(b"IEND", b""))


def base_object(key):
    return dict(dicKey=key, treeState=1, visible=True, position=dict(x=key, y=2, z=-3),
                rotation=ZERO, scale=SCALE, child=[])


def item(key, slot, category=OLD, group=GROUP):
    material = dict(key=0, file_path="", clamp=True, uv=dict(x=0, y=0, z=1, w=1), rot=0)
    data = base_object(key)
    data.update(group=group, category=category, no=slot, anime_pattern=0, anime_speed=1.5,
                colors=[INK] * 8, patterns=[material] * 3, panel=material, alpha=0.625,
                line_color=INK, line_width=1, emission_color=INK, emission_power=0,
                light_cancel=0, bones={}, enable_fk=False, enable_dynamic_bone=False,
                anime_normalized_time=0.25)
    return dict(type=1, data=data)


def reference(key, slot, guid=GUID):
    return msgpack.packb(dict(SceneDicKey=key, Slot=slot, ModID=guid), use_bin_type=True)


def scene(children, records):
    data = KoikatuSceneData()
    data.image = thumbnail()
    folder = base_object(80)
    folder.update(name="Synthetic folder", child=children)
    data.objects = {80: dict(type=3, data=folder)}
    data.caMap = dict(pos=ZERO, rot=ZERO, scale=SCALE)
    camera = dict(position=ZERO, rotation=ZERO, distance=dict(x=0, y=0, z=-3), fieldOfView=50)
    data.cameraSaveData = camera
    data.cameraData = [camera] * 10
    light = dict(color=INK, intensity=0.5, rot=[0, 10], shadow=False)
    data.charaLight = light
    data.mapLight = dict(light, type=0)
    data.tail = "\u3010KStudio\u3011"
    if records is not None:
        data.mod_header = "KKEx"
        data.mod_unknown = 3
        data.mod_data = {
            "fixture.opaque": [1, {"example": msgpack.ExtType(27, OPAQUE)}],
            RESOLVER: [0, {"itemInfo": records, "extra": OPAQUE}],
        }
        data.mod_tail = b"\0trailer" + OPAQUE
    return bytes(data)


class MigrationTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(dir=HERE)
        self.addCleanup(self.temp.cleanup)
        self.source = Path(self.temp.name) / "input.png"
        self.output = self.source.with_name("copy.png")

    def cli(self, *args, expected_exit=0):
        run = subprocess.run([sys.executable, "-B", str(HERE / "migrate.py"), str(self.source), *map(str, args)],
                             capture_output=True, text=True, encoding="utf-8")
        self.assertEqual(run.returncode, expected_exit, run.stdout + run.stderr)
        return json.loads(run.stdout)

    def test_preview_write_repeat_and_preserve_other_records(self):
        # Old IDs, a v2-only ID, a different owner/group/category and an unattributed ID share a folder.
        controls = [item(21, 11), item(22, 14, NEW), item(23, 1), item(24, 1, group=77),
                    item(25, 1, category=9), item(26, 1)]
        records = [reference(i, i) for i in range(1, 11)] + [
            reference(21, 11), reference(22, 14), reference(23, 1, "fixture.other"),
            reference(24, 1), reference(25, 1),
        ]
        records.reverse()
        original = scene([item(i, i) for i in range(1, 11)] + controls, records)
        expected = scene([item(i, i, NEW) for i in range(1, 11)] + controls, records)
        self.source.write_bytes(original)
        report = self.cli()
        self.assertEqual(report["status"], "preview")
        self.assertEqual([(p["key"], p["slot"]) for p in report["patches"]], [(i, i) for i in range(1, 11)])
        self.assertFalse(self.output.exists())
        self.assertEqual(self.cli("-o", self.output)["status"], "created")
        self.assertEqual(self.output.read_bytes(), expected)
        self.assertEqual(self.source.read_bytes(), original)
        stamp = self.output.stat().st_mtime_ns
        self.assertEqual(self.cli("-o", self.output)["status"], "existing-identical")
        self.assertEqual(self.output.stat().st_mtime_ns, stamp)
        unused = self.output.with_name("second.png")
        self.assertEqual(migrate.migrate(self.output, unused)["status"], "unchanged")
        self.assertFalse(unused.exists())

    def test_no_resolver_does_not_migrate(self):
        self.source.write_bytes(scene([item(3, 1)], None))
        self.assertEqual(self.cli("-o", self.output)["status"], "unchanged")
        self.assertFalse(self.output.exists())

    def test_refusals_preserve_input_and_destination(self):
        valid = scene([item(4, 1)], [reference(4, 1)])
        self.source.write_bytes(valid)
        self.output.write_bytes(b"existing content")
        for path in (self.source, self.output):
            with self.subTest(destination=path.name):
                self.assertEqual(self.cli("-o", path, expected_exit=2)["status"], "refused")
        self.assertEqual(self.source.read_bytes(), valid)
        self.assertEqual(self.output.read_bytes(), b"existing content")
        with tempfile.TemporaryDirectory(dir=HERE.parent) as outside:
            other = Path(outside) / "copy.png"
            self.assertEqual(self.cli("-o", other, expected_exit=2)["status"], "refused")
            self.assertFalse(other.exists())

    def test_ambiguous_or_damaged_scenes(self):
        item4 = item(4, 1)
        good = scene([item4], [reference(4, 1)])
        wrong_version = good.replace(b"\x071.1.2.1", b"\x071.1.2.0", 1)
        bad_png = bytearray(good)
        bad_png[29] ^= 1
        cases = {
            "duplicate resolver key": scene([item4], [reference(4, 1)] * 2),
            "missing object": scene([item4], [reference(9, 1)]),
            "slot mismatch": scene([item4], [reference(4, 2)]),
            "duplicate object key": scene([item4, item4], [reference(4, 1)]),
            "wrong version": wrong_version, "PNG checksum": bad_png,
            "truncated extension": good[:good.index(b"\x04KKEx") + 8],
        }
        for label, data in cases.items():
            with self.subTest(case=label):
                self.source.write_bytes(data)
                self.assertEqual(self.cli("-o", self.output, expected_exit=2)["status"], "refused")
                self.assertFalse(self.output.exists())


if __name__ == "__main__":
    unittest.main()
