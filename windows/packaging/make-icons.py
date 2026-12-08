#!/usr/bin/env python3
"""Generates the Windows app's MSIX logo assets and tray icons.

    python3 windows/packaging/make-icons.py

Inputs (from the Mac app, the single source of the artwork):
  Salon/Resources/Assets.xcassets/AppIcon.appiconset/icon_512x512@2x.png
  Salon/Resources/Assets.xcassets/MenuBarIcon.imageset/MenuBarIcon.svg (redrawn below)

Outputs (committed, so the build needs no Python):
  windows/src/Salon.App/Assets/*.png      MSIX logos (scale-* and targetsize-* variants)
  windows/src/Salon.App/Assets/Tray*.ico  tray icons, 16/20/24/32 px, for light and dark taskbars

Needs Pillow (pip install pillow).
"""
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[2]
APP_ICON = ROOT / "Salon/Resources/Assets.xcassets/AppIcon.appiconset/icon_512x512@2x.png"
OUT = ROOT / "windows/src/Salon.App/Assets"


def app_icon() -> Image.Image:
    """The macOS icon cropped to its visible squircle (with its soft shadow), made square."""
    icon = Image.open(APP_ICON).convert("RGBA")
    left, top, right, bottom = icon.getchannel("A").getbbox()
    side = max(right - left, bottom - top)
    cx, cy = (left + right) // 2, (top + bottom) // 2
    return icon.crop((cx - side // 2, cy - side // 2, cx + side // 2, cy + side // 2))


def fit(icon: Image.Image, width: int, height: int, share: float = 1.0) -> Image.Image:
    """The icon centred on a transparent canvas, its side `share` of the shorter edge."""
    side = max(1, round(min(width, height) * share))
    canvas = Image.new("RGBA", (width, height), (0, 0, 0, 0))
    canvas.alpha_composite(icon.resize((side, side), Image.LANCZOS), ((width - side) // 2, (height - side) // 2))
    return canvas


def write_logos() -> None:
    icon = app_icon()
    scales = {100: 1.0, 125: 1.25, 150: 1.5, 200: 2.0, 400: 4.0}
    # Square44x44Logo: taskbar, Start list, title bar.
    for scale, factor in scales.items():
        side = round(44 * factor)
        fit(icon, side, side).save(OUT / f"Square44x44Logo.scale-{scale}.png")
    for size in (16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256):
        image = fit(icon, size, size)
        image.save(OUT / f"Square44x44Logo.targetsize-{size}.png")
        image.save(OUT / f"Square44x44Logo.targetsize-{size}_altform-unplated.png")
        image.save(OUT / f"Square44x44Logo.targetsize-{size}_altform-lightunplated.png")
    # Tiles and the Store logo: the icon with some breathing room.
    for scale, factor in scales.items():
        side = round(150 * factor)
        fit(icon, side, side, 0.66).save(OUT / f"Square150x150Logo.scale-{scale}.png")
        fit(icon, round(310 * factor), round(150 * factor), 0.66).save(OUT / f"Wide310x150Logo.scale-{scale}.png")
        side = round(71 * factor)
        fit(icon, side, side, 0.8).save(OUT / f"SmallTile.scale-{scale}.png")
        side = round(310 * factor)
        fit(icon, side, side, 0.6).save(OUT / f"LargeTile.scale-{scale}.png")
        side = round(50 * factor)
        fit(icon, side, side).save(OUT / f"StoreLogo.scale-{scale}.png")
        fit(icon, round(620 * factor), round(300 * factor), 0.5).save(OUT / f"SplashScreen.scale-{scale}.png")
    # The unscaled names the manifest points at resolve to these.
    fit(icon, 256, 256).save(OUT / "AppIcon.png")
    icon.resize((256, 256), Image.LANCZOS).save(
        OUT / "AppIcon.ico", sizes=[(16, 16), (20, 20), (24, 24), (32, 32), (48, 48), (64, 64), (256, 256)]
    )


def tray_glyph(size: int, color: tuple[int, int, int, int]) -> Image.Image:
    """MenuBarIcon.svg (an 18 × 18 frame on a hook), drawn at 16× and downsampled."""
    s = 16 * size / 18  # px per SVG unit, supersampled
    big = Image.new("RGBA", (16 * size, 16 * size), (0, 0, 0, 0))
    d = ImageDraw.Draw(big)

    def p(x: float, y: float) -> tuple[float, float]:
        return (x * s, y * s)

    def line(a, b, width):
        d.line([p(*a), p(*b)], fill=color, width=round(width * s))
        for x, y in (a, b):  # round caps
            r = width * s / 2
            d.ellipse([x * s - r, y * s - r, x * s + r, y * s + r], fill=color)

    def rect(x, y, w, h, rx, width):
        d.rounded_rectangle([p(x, y), p(x + w, y + h)], radius=rx * s, outline=color, width=round(width * s))

    # Slightly heavier than the SVG's 1.3 so the 16 px icon stays crisp on Windows.
    stroke = 1.3 if size >= 24 else 1.5
    line((9, 2.2), (4.6, 7), stroke)
    line((9, 2.2), (13.4, 7), stroke)
    d.ellipse([p(9 - 0.55, 2.2 - 0.55), p(9 + 0.55, 2.2 + 0.55)], fill=color)
    rect(2.65, 7, 12.7, 9, 0.6, stroke)
    rect(5.6, 9.6, 6.8, 3.8, 0.2, 1.1 if size >= 24 else 1.3)
    return big.resize((size, size), Image.LANCZOS)


def write_tray_icons() -> None:
    sizes = (16, 20, 24, 32)
    # A light taskbar needs a dark glyph and vice versa (Windows uses white on dark).
    for name, color in (("TrayIconLight", (0, 0, 0, 255)), ("TrayIconDark", (255, 255, 255, 255))):
        images = [tray_glyph(size, color) for size in sizes]
        images[-1].save(OUT / f"{name}.ico", sizes=[(n, n) for n in sizes], append_images=images[:-1])
        images[-1].save(OUT / f"{name}.png")


if __name__ == "__main__":
    OUT.mkdir(parents=True, exist_ok=True)
    write_logos()
    write_tray_icons()
    print(f"Wrote {len(list(OUT.glob('*')))} files to {OUT.relative_to(ROOT)}")
