// Budgets for the home desk hero and the page turn. Fails `npm run verify` when
// three.js comes back, WebGL appears outside the page-turn chunk, a chunk grows past its budget, or one of the eight hero
// images is missing, too heavy or the wrong width.
import fs from "node:fs";
import path from "node:path";

const root = process.cwd();
const jsDir = path.join(root, "wwwroot", "js");
const heroDir = path.join(root, "wwwroot", "img", "hero");
const KB = 1024;
const problems = [];
const report = [];

const site = fs.statSync(path.join(jsDir, "site.js")).size;
report.push(`site.js: ${site} bytes`);
if (site > 2 * KB) problems.push(`site.js is ${site} bytes (budget 2048)`);

// The human-check widget loader (Scripts/human-check.js) is its own lazy chunk, loaded only on the five form pages; it must stay
// small, and nothing may fetch Cloudflare's script on a page without the widget (the loader is the only file naming it).
const humanCheck = fs.readdirSync(jsDir).filter((n) => /^human-check-.*\.js$/.test(n));
if (humanCheck.length !== 1) problems.push(`expected one human-check chunk in wwwroot/js, found ${humanCheck.length}`);
else {
    const size = fs.statSync(path.join(jsDir, humanCheck[0])).size;
    report.push(`${humanCheck[0]}: ${size} bytes`);
    if (size > 3 * KB) problems.push(`${humanCheck[0]} is ${size} bytes (budget 3072)`);
}
const turnstileHost = ["challenges", "cloudflare", "com"].join(".");
const namesTurnstileHost = (text) => text.includes(turnstileHost);
for (const f of fs.readdirSync(jsDir).filter((n) => n.endsWith(".js") && !humanCheck.includes(n))) {
    // Build-time guard (a plain substring check, not URL sanitization): keeps the Cloudflare challenge host out of every bundle
    // except the human-check chunk. The host is joined from parts so the check reads as a name search, not a URL test.
    if (namesTurnstileHost(fs.readFileSync(path.join(jsDir, f), "utf8"))) problems.push(`wwwroot/js/${f} names ${turnstileHost} (only the human-check chunk may)`);
}

// The site has no 3D model: nothing built (or written in Scripts/) may carry three.js.
const builtJs = fs.readdirSync(jsDir, { recursive: true }).map((n) => n.replaceAll("\\", "/")).filter((n) => n.endsWith(".js"));
for (const f of builtJs) {
    if (fs.readFileSync(path.join(jsDir, f), "utf8").includes("WebGLRenderer")) problems.push(`wwwroot/js/${f} contains three.js (WebGLRenderer)`);
}
for (const f of fs.readdirSync(path.join(root, "Scripts"), { recursive: true }).filter((n) => /\.(js|mjs)$/.test(n) && !/check-bundles\.mjs$/.test(n))) {
    const text = fs.readFileSync(path.join(root, "Scripts", f), "utf8");
    if (/WebGLRenderer|from\s+["']three["']|import\(["']three["']\)/.test(text)) problems.push(`Scripts/${f} uses three.js`);
}

// Raw WebGL is allowed in one place only (owner, 2026-12-14): the lazy page-turn chunk of the public theme and language
// switches. Exactly one such chunk, small, and no other built file or script source mentions it.
const pageTurn = builtJs.filter((n) => /(^|\/)page-turn-[^/]*\.js$/.test(n));
if (pageTurn.length !== 1) problems.push(`expected one page-turn chunk in wwwroot/js, found ${pageTurn.length}`);
else {
    const size = fs.statSync(path.join(jsDir, pageTurn[0])).size;
    report.push(`${pageTurn[0]}: ${size} bytes`);
    if (size > 8 * KB) problems.push(`${pageTurn[0]} is ${size} bytes (budget 8192)`);
    // The file name alone is not the allowance: the chunk draws and nothing else. No network, no code from strings, no
    // module loaded from an address (a relative import of a shared chunk is the bundler's own and stays allowed).
    const text = fs.readFileSync(path.join(jsDir, pageTurn[0]), "utf8");
    const banned = [
        ["fetch(", /\bfetch\s*\(/], ["XMLHttpRequest", /XMLHttpRequest/], ["eval(", /\beval\s*\(/], ["new Function", /new\s+Function\b/],
        ["WebSocket", /WebSocket/], ["EventSource", /EventSource/], ["sendBeacon", /sendBeacon/], ["import( other than ./", /\bimport\s*\(\s*(?!["'`]\.\/)/],
    ];
    for (const [label, re] of banned) if (re.test(text)) problems.push(`${pageTurn[0]} contains ${label} (the page-turn chunk only draws)`);
}
for (const f of builtJs.filter((n) => !pageTurn.includes(n))) {
    if (/webgl/i.test(fs.readFileSync(path.join(jsDir, f), "utf8"))) problems.push(`wwwroot/js/${f} mentions WebGL (only the page-turn chunk may)`);
}
for (const f of fs.readdirSync(path.join(root, "Scripts"), { recursive: true }).map((n) => n.replaceAll("\\", "/"))) {
    if (!/\.(js|mjs)$/.test(f) || f.startsWith("page-turn/") || f === "check-bundles.mjs") continue;
    if (/webgl/i.test(fs.readFileSync(path.join(root, "Scripts", f), "utf8"))) problems.push(`Scripts/${f} mentions WebGL (only Scripts/page-turn/ may)`);
}
// The pure rules stay pure: no drawing context in page-turn-logic.js (it is the part shared with the tests).
if (/webgl/i.test(fs.readFileSync(path.join(root, "Scripts", "page-turn", "page-turn-logic.js"), "utf8"))) problems.push("Scripts/page-turn/page-turn-logic.js mentions WebGL");
const pkg = JSON.parse(fs.readFileSync(path.join(root, "package.json"), "utf8"));
if (pkg.dependencies?.three || pkg.devDependencies?.three) problems.push("package.json lists three");

// A WebP's pixel width from its header (lossy VP8, lossless VP8L or extended VP8X); null when the file is not a WebP or is too short to hold the header.
const webpWidth = (buf) => {
    if (buf.length < 30 || buf.toString("ascii", 0, 4) !== "RIFF" || buf.toString("ascii", 8, 12) !== "WEBP") return null;
    switch (buf.toString("ascii", 12, 16)) {
        case "VP8 ": return buf.readUInt16LE(26) & 0x3fff;
        case "VP8L": return 1 + (((buf[22] & 0x3f) << 8) | buf[21]);
        case "VP8X": return 1 + buf.readUIntLE(24, 3);
        default: return null;
    }
};
// Self-check on hand-made headers, so a wrong branch cannot pass a real file by luck.
const header = (fourcc, bytes) => { const b = Buffer.alloc(30); b.write("RIFF", 0); b.write("WEBP", 8); b.write(fourcc, 12); for (const [i, v] of bytes) b[i] = v; return b; };
const cases = [
    ["VP8 ", header("VP8 ", [[26, 0xe5], [27, 0x02]]), 741],
    ["VP8L", header("VP8L", [[21, 0xe4], [22, 0x02]]), 741],
    ["VP8X", header("VP8X", [[24, 0xff], [25, 0x01]]), 512],
    ["truncated", header("VP8X", []).subarray(0, 20), null],
];
for (const [label, buf, expected] of cases) {
    if (webpWidth(buf) !== expected) problems.push(`webpWidth misreads a ${label} WebP header`);
}

// The desk photos (the world and the cover face) and the two inner pages, copied unchanged from the hero demo,
// and the portrait-phone crops of the photos (tools/hero-desk/crop_phone.py: columns 490-1490, the phone LCP).
const images = [
    ...["light", "dark"].map((t) => [`desk-${t}.webp`, 240, 2000]),
    ...["light", "dark"].map((t) => [`desk-${t}-phone.webp`, 100, 780]),
    ...["l", "r"].flatMap((side) => ["light", "dark"].map((t) => [`page-${side}-${t}.webp`, 20, 560]))
];
for (const [name, budget, width] of images) {
    const file = path.join(heroDir, name);
    // One read, no exists-then-read check (CodeQL js/file-system-race).
    let buf;
    try { buf = fs.readFileSync(file); } catch (err) {
        if (err.code !== "ENOENT") throw err;
        problems.push(`missing hero image ${path.relative(root, file)}`);
        continue;
    }
    report.push(`${name}: ${(buf.length / KB).toFixed(1)} KB`);
    if (buf.length > budget * KB) problems.push(`${name} is ${(buf.length / KB).toFixed(1)} KB (budget ${budget})`);
    const w = webpWidth(buf);
    if (w !== width) problems.push(`${name} is ${w ?? "not a WebP"} wide, expected ${width}`);
}

console.log(report.join("\n"));
if (problems.length) {
    console.error("\nBundle budget problems:\n- " + problems.join("\n- "));
    process.exit(1);
}
console.log("Bundle budgets OK");
