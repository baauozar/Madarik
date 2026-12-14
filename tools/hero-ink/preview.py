"""Render the reveal at 0/20/40/60/80/100 % with headless Chrome and compose a contact sheet.
Usage: preview.py <ink.svg> <ink-strokes.json> <out dir> <chrome.exe> <work dir> [font.ttf]
With a font file it also overlays the real Aref Ruqaa text (red) on the final frame to check the trace."""
import sys, json, re, subprocess, os
from PIL import Image, ImageDraw
svg_path, js_path, out, CH, work = sys.argv[1:6]
font = sys.argv[6] if len(sys.argv) > 6 else None
svg = open(svg_path, encoding="utf-8").read()
meta = json.load(open(js_path, encoding="utf-8"))
VB = (150, 275, 290, 115); SC = 3
def frame(p, name, extra=""):
    s = svg
    def fix(m):
        t0, t1 = float(m.group(1)), float(m.group(2))
        f = min(1, max(0, (p - t0) / (t1 - t0)))
        return f'{m.group(0)[:-1]} stroke-dasharray="1 2" stroke-dashoffset="{1 - f:.4f}">' if False else m.group(0)
    # add dash attributes on each mask path
    def add(m):
        t0, t1 = float(m.group(2)), float(m.group(3))
        f = min(1, max(0, (p - t0) / (t1 - t0)))
        return f'{m.group(1)} stroke-dasharray="1 2" stroke-dashoffset="{1 - f:.4f}"'
    s = re.sub(r'(<path pathLength="1"[^>]*?data-t0="([\d.]+)" data-t1="([\d.]+)")', add, s)
    s = s.replace('viewBox="0 0 584 906"', f'viewBox="{VB[0]} {VB[1]} {VB[2]} {VB[3]}" width="{VB[2]*SC}" height="{VB[3]*SC}"', 1)
    if extra: s = s.replace("</svg>", extra + "</svg>")
    html = f'<body style="margin:0;background:#FBF8F3">{s}</body>'
    f = os.path.join(work, name + ".html"); open(f, "w", encoding="utf-8").write(html)
    png = os.path.join(work, name + ".png")
    subprocess.run([CH, "--headless", "--disable-gpu", "--allow-file-access-from-files", "--virtual-time-budget=4000", f"--screenshot={png}", f"--window-size={VB[2]*SC},{VB[3]*SC+120}",
                    "file:///" + f.replace("\\", "/")], capture_output=True)
    return Image.open(png).convert("RGB").crop((0, 0, VB[2] * SC, VB[3] * SC))
pcts = [0, 20, 40, 60, 80, 100]
fr = [frame(p / 100, f"f{p}") for p in pcts]
w, h = fr[0].size
pad, lab = 12, 26
sheet = Image.new("RGB", (3 * w + 4 * pad, 2 * (h + lab) + 3 * pad), "#EAE3D6")
d = ImageDraw.Draw(sheet)
for i, (p, im) in enumerate(zip(pcts, fr)):
    x = pad + (i % 3) * (w + pad); y = pad + (i // 3) * (h + lab + pad)
    d.text((x + 4, y + 6), f"{p}%", fill="#222831")
    sheet.paste(im, (x, y + lab))
os.makedirs(out, exist_ok=True)
sheet.save(os.path.join(out, "ink-strip.png"))
fr[-1].save(os.path.join(out, "ink-final.png"))
if font:
    ff = font.replace("\\", "/")
    css = f'<defs><style>@font-face{{font-family:AR;src:url("file:///{ff}")}}</style></defs>'
    txt = '<text x="292" y="380" text-anchor="middle" font-family="AR" font-size="128" fill="none" stroke="#d00" stroke-width="0.5">\u0645\u062f\u0627\u0631\u0643</text>'
    im = frame(1.0, "ref", css + txt)
    im.save(os.path.join(out, "ink-vs-font.png"))
print("ok")
