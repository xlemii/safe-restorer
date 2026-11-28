"""Generates the Safe Restorer icon (app.ico + icon.png) using only the Python standard library.

Usage:  python tools/make_icon.py
"""
import math
import struct
import zlib
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ICO = ROOT / "src" / "SafeRestorer.App" / "Assets" / "app.ico"
PNG = ROOT / "docs" / "icon.png"
APP_PNG = ROOT / "src" / "SafeRestorer.App" / "Assets" / "app.png"  # sharp in-app logo

C1 = (47, 111, 235)   # blue
C2 = (124, 92, 255)   # violet
SS = 4                # supersampling per axis


def inside_rounded_rect(x, y, s, r):
    cx = min(max(x, r), s - r)
    cy = min(max(y, r), s - r)
    return (x - cx) ** 2 + (y - cy) ** 2 <= r * r


def in_triangle(px, py, a, b, c):
    def sign(p1, p2, p3):
        return (p1[0] - p3[0]) * (p2[1] - p3[1]) - (p2[0] - p3[0]) * (p1[1] - p3[1])
    d1, d2, d3 = sign((px, py), a, b), sign((px, py), b, c), sign((px, py), c, a)
    neg = d1 < 0 or d2 < 0 or d3 < 0
    pos = d1 > 0 or d2 > 0 or d3 > 0
    return not (neg and pos)


def render(s):
    r = s * 0.22
    cx = cy = s / 2
    ring_r = s * 0.23
    ring_w = s * 0.09
    gap_start, gap_end = -110.0, -50.0           # degrees, gap at the top right of the ring
    head_angle = math.radians(gap_end)
    hx, hy = cx + ring_r * math.cos(head_angle), cy + ring_r * math.sin(head_angle)
    h = s * 0.16
    # Arrow head: a triangle pointing against the ring direction, centred on the gap edge.
    nx, ny = math.cos(head_angle), math.sin(head_angle)        # outward normal
    tx, ty = -math.sin(head_angle), math.cos(head_angle)       # tangent
    tri = (
        (hx + nx * h * 0.75, hy + ny * h * 0.75),
        (hx - nx * h * 0.75, hy - ny * h * 0.75),
        (hx - tx * h * 0.95, hy - ty * h * 0.95),
    )
    dot_r = s * 0.075

    rows = []
    for y in range(s):
        row = bytearray()
        for x in range(s):
            acc = [0.0, 0.0, 0.0, 0.0]
            for sy in range(SS):
                for sx in range(SS):
                    px = x + (sx + 0.5) / SS
                    py = y + (sy + 0.5) / SS
                    if not inside_rounded_rect(px, py, s, r):
                        continue
                    t = (px + py) / (2 * s)
                    col = [C1[i] + (C2[i] - C1[i]) * t for i in range(3)]
                    dx, dy = px - cx, py - cy
                    dist = math.hypot(dx, dy)
                    ang = math.degrees(math.atan2(dy, dx))
                    on_ring = abs(dist - ring_r) <= ring_w / 2 and not (gap_start <= ang <= gap_end)
                    if on_ring or in_triangle(px, py, *tri) or dist <= dot_r:
                        col = [255, 255, 255]
                    acc[0] += col[0]
                    acc[1] += col[1]
                    acc[2] += col[2]
                    acc[3] += 255
            n = SS * SS
            alpha = acc[3] / n
            if alpha > 0:
                rgb = [int(round(acc[i] / (acc[3] / 255))) for i in range(3)]
            else:
                rgb = [0, 0, 0]
            row += bytes([min(255, rgb[0]), min(255, rgb[1]), min(255, rgb[2]), int(round(alpha))])
        rows.append(bytes(row))
    return rows


def png_bytes(s, rows):
    raw = b"".join(b"\x00" + row for row in rows)

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)

    return (b"\x89PNG\r\n\x1a\n"
            + chunk(b"IHDR", struct.pack(">IIBBBBB", s, s, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(raw, 9))
            + chunk(b"IEND", b""))


def main():
    sizes = [16, 24, 32, 48, 64, 128, 256]
    images = [(s, png_bytes(s, render(s))) for s in sizes]
    PNG.parent.mkdir(parents=True, exist_ok=True)
    PNG.write_bytes(images[-1][1])
    APP_PNG.write_bytes(images[-1][1])

    header = struct.pack("<HHH", 0, 1, len(images))
    offset = 6 + 16 * len(images)
    entries = b""
    for s, data in images:
        dim = 0 if s >= 256 else s
        entries += struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
    ICO.parent.mkdir(parents=True, exist_ok=True)
    ICO.write_bytes(header + entries + b"".join(d for _, d in images))
    print(f"wrote {ICO}, {PNG} and {APP_PNG}")


if __name__ == "__main__":
    main()
