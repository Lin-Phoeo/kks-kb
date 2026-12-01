"""Generate the FYUV test image and compare a PNG or a Unity HALF RGBA EXR export."""
import argparse
import io
from pathlib import Path
import struct

from PIL import Image, ImageOps


SIZE = (48, 32)


def pattern():
    image = Image.new("RGBA", SIZE)
    for y in range(image.height):
        for x in range(image.width):
            alpha = round(255 * x / (image.width - 1))
            rgb = (30 + 3*x, 24 + 6*y, 200 - 2*x)
            if (7 <= x < 30 and 10 <= y <= 13) or (25 <= x <= 36 and abs(y-11) <= 36-x):
                rgb = (243, 175, 28)
            if x >= 40 and y < 6:
                rgb = (238, 26, 61)
            if x >= 38 and y >= 24:
                rgb = (17, 218, 87)
            if 3 <= x <= 8 and y >= 25:
                rgb, alpha = (63, 69, 235), 255
            image.putpixel((x, y), (*rgb, alpha) if alpha else (0, 0, 0, 0))
    return image


def check_png(path, image):
    with Image.open(path) as actual:
        if actual.format != "PNG" or actual.size != image.size:
            raise ValueError(f"expected a {image.size[0]} x {image.size[1]} PNG")
        pixels = actual.convert("RGBA").tobytes()
    reference = image.tobytes()
    if pixels != reference:
        wrong = sum(pixels[i:i+4] != reference[i:i+4] for i in range(0, len(pixels), 4))
        raise ValueError(f"{wrong} pixels differ in RGBA")


def read_exact(stream, count):
    data = stream.read(count)
    if len(data) != count:
        raise ValueError("truncated EXR")
    return data


def cstring(stream):
    name = bytearray()
    while len(name) <= 255:
        char = read_exact(stream, 1)
        if char == b"\0":
            return bytes(name)
        name.extend(char)
    raise ValueError("invalid EXR name")


def check_exr(stream, image):
    """Read only the uncompressed, single-part scanline format produced by this patch."""
    if struct.unpack("<II", read_exact(stream, 8)) != (20000630, 2):
        raise ValueError("expected a single-part scanline EXR v2")
    attrs = {}
    while key := cstring(stream):
        kind = cstring(stream)
        size, = struct.unpack("<I", read_exact(stream, 4))
        if key in attrs or size > 65536:
            raise ValueError("duplicate or oversized EXR attribute")
        attrs[key] = kind, read_exact(stream, size)
    width, height = image.size
    window = b"box2i", struct.pack("<4i", 0, 0, width - 1, height - 1)
    if (attrs.get(b"dataWindow") != window or attrs.get(b"displayWindow") != window
            or attrs.get(b"compression") != (b"compression", b"\0")):
        raise ValueError("unexpected EXR dimensions or compression")
    kind, data = attrs.get(b"channels", (b"", b""))
    channels = []
    fields = io.BytesIO(data)
    while channel := cstring(fields):
        if struct.unpack("<i4xii", read_exact(fields, 16)) != (1, 1, 1):
            raise ValueError("expected full-resolution HALF channels")
        channels.append(channel)
    if kind != b"chlist" or channels != [b"A", b"B", b"G", b"R"] or fields.read():
        raise ValueError("expected exactly HALF R, G, B and A")

    offsets = struct.unpack(f"<{height}Q", read_exact(stream, height * 8))
    first_row = stream.tell()
    row_size = width * 8
    ordered = sorted(offsets)
    if ordered[0] < first_row or any(b < a + 8 + row_size for a, b in zip(ordered, ordered[1:])):
        raise ValueError("overlapping EXR scanlines")
    for y, offset in enumerate(offsets):
        stream.seek(offset)
        if struct.unpack("<ii", read_exact(stream, 8)) != (y, row_size):
            raise ValueError(f"invalid EXR scanline {y}")
        for channel in channels:
            index = b"RGBA".index(channel)
            values = [image.getpixel((x, y))[index] / 255 for x in range(width)]
            if channel != b"A":
                values = [s / 12.92 if s <= 0.04045 else ((s + 0.055) / 1.055) ** 2.4 for s in values]
            if read_exact(stream, width * 2) != struct.pack(f"<{width}e", *values):
                raise ValueError(f"HALF bits differ at row {y}, channel {channel.decode()}")


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    sub = cli.add_subparsers(dest="mode", required=True)
    fixture = sub.add_parser("fixture", help="create an input PNG at a new path")
    fixture.add_argument("path", type=Path)
    fixture.add_argument("--clear", action="store_true", help="create the transparent base layer")
    for mode in ("png", "exr"):
        cmd = sub.add_parser(mode, help=f"check one exported {mode.upper()}")
        cmd.add_argument("path", type=Path)
        cmd.add_argument("--flipped", action="store_true", help="expect a horizontal mirror")
    args = cli.parse_args()
    image = pattern()
    try:
        if args.mode == "fixture":
            if args.clear:
                image = Image.new("RGBA", SIZE)
            with args.path.open("xb") as output:
                image.save(output, format="PNG")
            return
        if args.flipped:
            image = ImageOps.mirror(image)
        if args.mode == "png":
            check_png(args.path, image)
            print("PASS: 1536 identical RGBA pixels")
        else:
            with args.path.open("rb") as stream:
                check_exr(stream, image)
            print("PASS: 6144 bit-identical HALF RGBA samples")
    except (OSError, ValueError, OverflowError) as exc:
        cli.exit(1, f"FAIL: {exc}\n")


if __name__ == "__main__":
    main()
