// Renders the PNG icons and the share image from their SVG sources (wwwroot/img), with the self-hosted fonts,
// so Latin text is Geist and Arabic is Readex Pro (never a system fallback such as Arial).
// Run after `npm run build` in src/Madarik.WebUI (it copies the fonts), from tests/e2e:  node tools/render-brand-images.cjs
const path = require('path');
const fs = require('fs');
const os = require('os');
const { pathToFileURL } = require('url');
const { chromium } = require('playwright');

const web = path.resolve(__dirname, '../../../src/Madarik.WebUI/wwwroot');
const img = path.join(web, 'img') + path.sep;
const fonts = pathToFileURL(path.join(web, 'fonts')).href + '/';
// The full Geist (the site serves a Latin subset; this tool's range is wider).
const vendored = pathToFileURL(path.resolve(__dirname, '../../../src/Madarik.WebUI/Styles/fonts')).href + '/';

const css = `
@font-face { font-family: "Madarik Sans"; src: url("${fonts}ReadexPro-Arabic.woff2") format("woff2"); font-weight: 160 700; unicode-range: U+0600-06FF, U+0750-077F, U+08A0-08FF, U+FB50-FDFF, U+FE70-FEFF; }
@font-face { font-family: "Madarik Sans"; src: url("${vendored}Geist-Variable.woff2") format("woff2"); font-weight: 100 900; unicode-range: U+0000-024F; }
@font-face { font-family: "Geist"; src: url("${vendored}Geist-Variable.woff2") format("woff2"); font-weight: 100 900; }
html, body { margin: 0; padding: 0; background: transparent; }
svg { display: block; }`;

async function render(page, svgFile, out, w, h) {
  const svg = fs.readFileSync(img + svgFile, 'utf8')
    .replace(/<svg([^>]*?)\swidth="\d+"\sheight="\d+"/, '<svg$1')
    .replace('<svg ', `<svg width="${w}" height="${h}" `);
  await page.setViewportSize({ width: w, height: h });
  // A private folder of our own, never a predictable name in the shared temp dir (CodeQL js/insecure-temporary-file).
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'madarik-render-'));
  const htmlFile = path.join(dir, out + '.html');
  fs.writeFileSync(htmlFile, `<!doctype html><html><head><meta charset="utf-8"><style>${css}</style></head><body>${svg}</body></html>`);
  await page.goto(pathToFileURL(htmlFile).href);
  await page.evaluate(async () => {
    await document.fonts.load('500 40px "Madarik Sans"', 'Madarik');
    await document.fonts.load('500 40px Geist', 'Madarik');
    await document.fonts.load('600 40px "Madarik Sans"', 'مدارك');
    await document.fonts.ready;
    await new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)));
  });
  const loaded = await page.evaluate(() => [...document.fonts].filter(f => f.status === 'loaded').map(f => f.family));
  await page.screenshot({ path: img + out, clip: { x: 0, y: 0, width: w, height: h }, omitBackground: true });
  fs.rmSync(dir, { recursive: true, force: true });
  console.log(out, w + 'x' + h, loaded.length ? 'fonts: ' + [...new Set(loaded)].join(', ') : '');
}

(async () => {
  const browser = await chromium.launch();
  const page = await browser.newPage({ deviceScaleFactor: 1 });
  await render(page, 'og-default.svg', 'og-default.png', 1200, 630);
  await render(page, 'logo-mark.svg', 'icon-512.png', 512, 512);
  await render(page, 'logo-mark.svg', 'icon-192.png', 192, 192);
  await render(page, 'logo-mark.svg', 'apple-touch-icon.png', 180, 180);
  await browser.close();
})();
