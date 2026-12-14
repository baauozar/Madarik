# The phone crops of the home desk photo: the same 2000 x 1125 photo, columns 490-1490
# (x 24.5% to 74.5%, full height), resampled to 780 x 878 (a 390px phone at 2x), so a portrait phone downloads only what it shows.
# Producer tool, not run in CI. Run from the repo root: python tools/hero-desk/crop_phone.py
from pathlib import Path

from PIL import Image

HERO = Path("src/Madarik.WebUI/wwwroot/img/hero")
LEFT, RIGHT = 490, 1490  # 24.5% and 74.5% of 2000
OUT_SIZE = (780, 878)  # 390 css px at 2x; resampled from the 1000 x 1125 crop, same pixels otherwise
QUALITY = 80  # lossy WebP, the same family as the full photos

for theme in ("light", "dark"):
    with Image.open(HERO / f"desk-{theme}.webp") as im:
        if im.size != (2000, 1125):
            raise SystemExit(f"desk-{theme}.webp is {im.size}, expected (2000, 1125)")
        crop = im.convert("RGB").crop((LEFT, 0, RIGHT, 1125)).resize(OUT_SIZE, Image.LANCZOS)
        out = HERO / f"desk-{theme}-phone.webp"
        crop.save(out, "WEBP", quality=QUALITY, method=6)
        print(out, out.stat().st_size // 1024, "KB")
