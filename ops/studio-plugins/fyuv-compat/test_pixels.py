"""Synthetic controls for the comparison tools. Run with python -B test_pixels.py."""
import hashlib
import io
from pathlib import Path
import struct
import tempfile
import unittest

from PIL import Image, ImageOps

from verify_pixels import check_exr, check_png, pattern


def one_pixel_exr():
    def attr(name, kind, data):
        return name + b"\0" + kind + b"\0" + struct.pack("<I", len(data)) + data

    channel = struct.pack("<i4xii", 1, 1, 1)
    channels = b"".join(c + b"\0" + channel for c in (b"A", b"B", b"G", b"R")) + b"\0"
    window = struct.pack("<4i", 0, 0, 0, 0)
    header = b"".join((
        struct.pack("<II", 20000630, 2),
        attr(b"channels", b"chlist", channels),
        attr(b"compression", b"compression", b"\0"),
        attr(b"dataWindow", b"box2i", window),
        attr(b"displayWindow", b"box2i", window),
        attr(b"lineOrder", b"lineOrder", b"\0"),
        attr(b"pixelAspectRatio", b"float", struct.pack("<f", 1)),
        attr(b"screenWindowCenter", b"v2f", bytes(8)),
        attr(b"screenWindowWidth", b"float", struct.pack("<f", 1)), b"\0",
    ))
    # RGBA8 = (255, 128, 32, 64); four independently specified IEEE binary16 words in ABGR order.
    row = struct.pack("<ii4H", 0, 8, 0x3404, 0x2365, 0x32E8, 0x3C00)
    return header + struct.pack("<Q", len(header) + 8) + row


class PixelTests(unittest.TestCase):
    def test_direction_and_alpha(self):
        image = pattern()
        mirrored = ImageOps.mirror(image)
        self.assertEqual(hashlib.sha256(image.tobytes()).hexdigest(),
                         "dea0d636c15fc4d270fda315ded018dd006d4ad83baa44d88e51e08668972cb7")
        self.assertEqual(hashlib.sha256(mirrored.tobytes()).hexdigest(),
                         "c1d2ccd6a2f7b660b09bba57a8f50ea024d02cd4ec936c71187f4a78e1b7feb4")
        opaque = image.copy()
        opaque.putalpha(255)
        damaged = image.copy()
        r, g, b, a = damaged.getpixel((7, 11))
        damaged.putpixel((7, 11), (r - 1, g, b, a))
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "export.png"
            for good in (image, mirrored):
                good.save(path)
                check_png(path, good)
            for label, wrong in (("direction", mirrored), ("vertical", ImageOps.flip(image)),
                                 ("alpha", opaque), ("one bit", damaged)):
                with self.subTest(label=label), self.assertRaises(ValueError):
                    wrong.save(path)
                    check_png(path, image)

    def test_linear_rgb_straight_alpha_and_half_bits(self):
        image = Image.new("RGBA", (1, 1), (255, 128, 32, 64))
        data = one_pixel_exr()
        check_exr(io.BytesIO(data), image)
        for name, position, word in (("gamma RGB", -4, 0x3804), ("opaque alpha", -8, 0x3C00),
                                     ("one HALF bit", -4, 0x32E9)):
            with self.subTest(name=name), self.assertRaises(ValueError):
                changed = bytearray(data)
                struct.pack_into("<H", changed, len(changed) + position, word)
                check_exr(io.BytesIO(changed), image)
        with self.assertRaises(ValueError):
            check_exr(io.BytesIO(data[:-1]), image)


if __name__ == "__main__":
    unittest.main()
