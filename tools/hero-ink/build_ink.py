"""Build the ink word asset: ink.svg, ink-strokes.json, _DeskInk.cshtml.draft.
Usage: build_ink.py <glyphs.json from shape.py> <out dir>"""
import sys, json, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import strokes as ST

glyphs = json.load(open(sys.argv[1], encoding="utf-8"))["glyphs"]
out = sys.argv[2]
WIDTHS = {"mim": 23, "dal": 22.5, "alif": 16, "ra": 28, "kaf-body": 24.5, "kaf-top": 16.5}
LIFT_JOINED = 3      # pen stays on the paper between mim and dal (joined letters): short beat
LIFT = 12            # pen lift between letters, in centre-line length units

outline = "".join(g["d"] for g in glyphs)
rows, t = [], 0.0
for sid, letter, gi, pts, lift in ST.STROKES:
    segs = ST.bezier_path(pts)
    ln = ST.length(segs)
    t += lift
    rows.append({"id": sid, "letter": letter, "glyphVisualIndex": gi, "d": ST.to_d(segs), "length": round(ln, 1),
                 "width": WIDTHS[sid], "liftBefore": lift, "_t0": t})
    t += ln
total = t
for r in rows:
    r["weight"] = round(r["length"] / total, 4)
    r["liftWeight"] = round(r["liftBefore"] / total, 4)
    r["t0"] = round(r["_t0"] / total, 4)
    r["t1"] = round((r["_t0"] + r["length"]) / total, 4)
    del r["_t0"]

def mask_paths(indent):
    return "\n".join('%s<path pathLength="1" stroke-width="%s" data-t0="%s" data-t1="%s" d="%s"/>'
                     % (indent, fmt(r["width"]), r["t0"], r["t1"], r["d"]) for r in rows)
fmt = ST.fmt

def body(indent, mask_id):
    return (f'{indent}<defs>\n{indent}  <mask id="{mask_id}" maskUnits="userSpaceOnUse" x="120" y="260" width="340" height="140">\n'
            f'{indent}    <g fill="none" stroke="#fff" stroke-linecap="round" stroke-linejoin="round">\n'
            + mask_paths(indent + "      ") + "\n"
            f'{indent}    </g>\n{indent}  </mask>\n{indent}</defs>\n'
            f'{indent}<path mask="url(#{mask_id})" fill="currentColor" d="{outline}"/>\n')

svg = ('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 584 906" color="#222831" aria-hidden="true" focusable="false">\n'
       + body("  ", "ink-pen") + "</svg>\n")
open(os.path.join(out, "ink.svg"), "w", encoding="utf-8").write(svg)

draft = ("@* Ink word of the home desk hero: the outline of the Arabic brand word (Aref Ruqaa Bold, SIL OFL 1.1, outlines only) revealed by\n"
         "   pen-order mask strokes. Fragment for the page SVG (viewBox 0 0 584 906) in Views/Shared/_DeskInk.cshtml: place it where the demo's\n"
         "   <text id=\"ink\"> was. Static state = fully drawn (reduced motion and no-JS need nothing). desk.js hides it with\n"
         "   stroke-dasharray=\"1 2\" + stroke-dashoffset=1 on each [data-t0] path and animates dashoffset to 0 in t0..t1 order.\n"
         "   Colour comes from CSS `color` on the svg or the <g>. Source: tools/hero-ink/, design/source/hero-ink/. *@\n"
         '<g class="desk-ink" data-desk-ink>\n' + body("  ", "desk-ink-pen") + "</g>\n")
open(os.path.join(out, "_DeskInk.cshtml.draft"), "w", encoding="utf-8").write(draft)

meta = {"viewBox": "0 0 584 906", "word": "\u0645\u062f\u0627\u0631\u0643", "font": "Aref Ruqaa Bold (SIL OFL 1.1), 128px, x=292 baseline y=380, anchor middle",
        "timeline": "fractions of the ink window (demo 4.4-6.6): stroke i draws between t0 and t1; liftBefore is the pen lift pause",
        "hidden": 'stroke-dasharray "1 2" and stroke-dashoffset 1 (pathLength=1)', "total": round(total, 1),
        "strokes": [{k: v for k, v in r.items() if k != "d"} for r in rows]}
json.dump(meta, open(os.path.join(out, "ink-strokes.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print(len(svg), "bytes svg;", [(r["id"], r["t0"], r["t1"]) for r in rows])
