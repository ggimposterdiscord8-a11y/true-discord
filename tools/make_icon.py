"""Rebuild assets/app-icon/app.ico from original.png. Needs Pillow."""
import io, struct
from pathlib import Path
from PIL import Image

root = Path(__file__).resolve().parent.parent / "assets" / "app-icon"
src = Image.open(root / "original.png").convert("RGBA")
# Ignore near-invisible haze (alpha < 8) when finding the artwork's edges.
art = src.crop(src.getchannel("A").point(lambda a: 255 if a >= 8 else 0).getbbox())

def frame(size):
    side = max(art.size)
    square = Image.new("RGBA", (side, side), (0, 0, 0, 0))
    square.paste(art, ((side - art.width) // 2, (side - art.height) // 2))
    # Resize with premultiplied alpha so edges get no dark or light fringe.
    return square.convert("RGBa").resize((size, size), Image.LANCZOS).convert("RGBA")

def encode(img):
    s = img.width
    if s == 256:
        out = io.BytesIO(); img.save(out, "PNG", optimize=True); return out.getvalue()
    header = struct.pack("<IiiHHIIiiII", 40, s, s * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    pixels = img.transpose(Image.FLIP_TOP_BOTTOM).tobytes("raw", "BGRA")
    mask = bytes(((s + 31) // 32) * 4 * s)  # alpha channel carries transparency
    return header + pixels + mask

sizes = [16, 24, 32, 48, 64, 128, 256]
data = [encode(frame(s)) for s in sizes]
offset, entries = 6 + 16 * len(sizes), b""
for s, d in zip(sizes, data):
    entries += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(d), offset)
    offset += len(d)
(root / "app.ico").write_bytes(struct.pack("<HHH", 0, 1, len(sizes)) + entries + b"".join(data))
print("wrote", root / "app.ico", offset, "bytes")
