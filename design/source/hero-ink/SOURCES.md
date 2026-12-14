# Ink word sources

- Font: Aref Ruqaa Bold, version 1.003, from the official google/fonts repository
  https://github.com/google/fonts/raw/main/ofl/arefruqaa/ArefRuqaa-Bold.ttf
  SHA-256 247071015b7eefd63f94d6e47949c5d10294ed31bd432f809ba9a219d93f91bb
- Licence: SIL Open Font License 1.1, copyright 2015-2020 The Aref Ruqaa Project Authors
  (https://github.com/alif-type/aref-ruqaa), Reserved Font Name EURM10. Licence text: `font/OFL.txt`.
  Only glyph outlines are embedded in the artwork; the font file is not shipped (`font/` is git-ignored).
- Downloaded 2026-12-13, never executed; read only by fontTools/HarfBuzz (`python -I`) and headless Chrome for the preview.
- Rebuild: `tools/hero-ink/shape.py` (HarfBuzz shaping, outlines in demo space) then `tools/hero-ink/build_ink.py`
  (strokes in `strokes.py`, widths checked by `fit_widths.py`), preview with `tools/hero-ink/preview.py`.
- The shipped markup is `src/Madarik.WebUI/Views/Home/_DeskInk.cshtml` (the source of truth; the first draft of it,
  `_DeskInk.cshtml.draft`, was removed on 2026-12-13). `build_ink.py` still writes that draft as a starting point; it is
  git-ignored, and a rebuild is merged into the view by hand.
