# Shape «مدارك» with Aref Ruqaa Bold and dump per-glyph SVG outlines in demo coordinates.
import sys, json
import uharfbuzz as hb
from fontTools.ttLib import TTFont
from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.pens.transformPen import TransformPen
font_path, out = sys.argv[1], sys.argv[2]
SIZE, CX, BASE = 128, 292, 380
blob = hb.Blob.from_file_path(font_path); face = hb.Face(blob); f = hb.Font(face)
buf = hb.Buffer(); buf.add_str("مدارك"); buf.guess_segment_properties()
hb.shape(f, buf, {"kern": True, "liga": True})
tt = TTFont(font_path); gs = tt.getGlyphSet(); order = tt.getGlyphOrder(); upem = tt["head"].unitsPerEm
s = SIZE / upem
total = sum(p.x_advance for p in buf.glyph_positions)
x = CX - total * s / 2   # buffer is in visual (left-to-right) order
glyphs = []
for info, pos in zip(buf.glyph_infos, buf.glyph_positions):
    name = order[info.codepoint]
    ox = x + pos.x_offset * s; oy = BASE - pos.y_offset * s
    pen = SVGPathPen(gs, ntos=lambda v: ("%.1f" % v).rstrip("0").rstrip("."))
    gs[name].draw(TransformPen(pen, (s, 0, 0, -s, ox, oy)))
    glyphs.append({"glyph": name, "cluster": info.cluster, "adv": pos.x_advance * s, "x": ox, "d": pen.getCommands()}); x += pos.x_advance * s
json.dump({"upem": upem, "total": total * s, "glyphs": glyphs}, open(out, "w"), ensure_ascii=False, indent=1)
print([(g["glyph"], g["cluster"]) for g in glyphs], total * s)
