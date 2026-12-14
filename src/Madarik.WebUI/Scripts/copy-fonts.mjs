// Copies the exact font subsets that Styles/app.css expects. Fails loudly if a source file is missing.
import fs from "node:fs";
import path from "node:path";

const root = process.cwd();
const fontsDir = path.join(root, "wwwroot", "fonts");
fs.mkdirSync(fontsDir, { recursive: true });

const readex = (file) => path.join(root, "node_modules", "@fontsource-variable", "readex-pro", "files", file);
// Geist ships only inside the "geist" npm package, which pulls in Next.js, React and sharp. The two variable files are
// vendored in Styles/fonts instead (SIL OFL 1.1, see Styles/fonts/Geist-OFL.txt).
// The site serves the *-Latin.woff2 subsets (half the bytes, the phone LCP image shares the first second's bandwidth with
// them): the full variable files cut to exactly the unicode-range of their @font-face in Styles/fonts.css, all layout
// features kept, so every glyph the browser may take from them is the same. Made with fontTools (not a build dependency):
//   pyftsubset Geist-Variable.woff2 --unicodes="<Geist range in fonts.css>" --layout-features="*" --name-IDs="*" --notdef-outline --flavor=woff2 --output-file=Geist-Latin.woff2
//   (the same for GeistMono-Variable.woff2 with the Madarik Mono range). Remake both when fonts.css changes a range.
// The full files stay for the certificate TTF and the brand-image tool (tests/e2e/tools/render-brand-images.cjs).
const geist = (file) => path.join(root, "Styles", "fonts", file);
// Madarik Sans = Readex Pro (Arabic) + Geist (Latin); Madarik Mono = Geist Mono (+ Readex Arabic so letters still join).
const jobs = [
    { from: readex("readex-pro-arabic-wght-normal.woff2"), to: "ReadexPro-Arabic.woff2" },
    { from: geist("Geist-Latin.woff2"), to: "Geist-Latin.woff2" },
    { from: geist("GeistMono-Latin.woff2"), to: "GeistMono-Latin.woff2" },
    // The SIL OFL asks that the licence travel with the fonts: both licences are served next to the files.
    { from: geist("Geist-OFL.txt"), to: "Geist-OFL.txt" },
    { from: path.join(root, "node_modules", "@fontsource-variable", "readex-pro", "LICENSE"), to: "ReadexPro-OFL.txt" }
];

// Fonts from older builds (or older designs) are removed: only the files above are served.
const wanted = new Set(jobs.map((j) => j.to));
for (const file of fs.readdirSync(fontsDir)) {
    if (!wanted.has(file)) fs.rmSync(path.join(fontsDir, file), { force: true });
}

let failed = false;
for (const job of jobs) {
    if (!fs.existsSync(job.from)) {
        console.error(`MISSING font source: ${job.from}`);
        failed = true;
        continue;
    }
    fs.copyFileSync(job.from, path.join(fontsDir, job.to));
    console.log(`Copied ${path.basename(job.from)} -> wwwroot/fonts/${job.to}`);
}
if (failed) process.exit(1);
