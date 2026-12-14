// Tripwire: fails if a Tailwind class used in Views/Areas/TagHelpers is missing from wwwroot/css/app.css.
// Catches the "someone overwrote Styles/app.css and every token utility vanished" regression.
import fs from "node:fs";
import path from "node:path";

const root = process.cwd();
const cssPath = path.join(root, "wwwroot", "css", "app.css");
if (!fs.existsSync(cssPath)) {
    console.error("wwwroot/css/app.css not found. Run `npm run build:css` first.");
    process.exit(2);
}
const css = fs.readFileSync(cssPath, "utf8");

const escapeClass = (tok) =>
    [...tok]
        .map((ch, i) => (/[A-Za-z0-9_-]/.test(ch) ? (i === 0 && /\d/.test(ch) ? `\\3${ch} ` : ch) : `\\${ch}`))
        .join("");

function* walk(dir) {
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
        const full = path.join(dir, entry.name);
        if (entry.isDirectory()) yield* walk(full);
        else yield full;
    }
}

const used = new Map();
for (const base of ["Views", "Areas", "TagHelpers"]) {
    const dir = path.join(root, base);
    if (!fs.existsSync(dir)) continue;
    for (const file of walk(dir)) {
        if (!/\.(cshtml|cs)$/.test(file)) continue;
        const text = fs.readFileSync(file, "utf8");
        for (const m of text.matchAll(/class\s*=\s*"([^"]*(?:"[^"]*"[^"]*)*?)"(?=[\s>/])/g)) {
            const raw = m[1];
            const quoted = [...raw.matchAll(/"([^"]+)"/g)].map((x) => x[1]);
            const baseText = raw.replace(/@\([^)]*\)/g, " ");
            for (const chunk of [baseText, ...quoted]) {
                for (const tok of chunk.match(/[^\s"'`<>={};?@]+/g) ?? []) {
                    if (tok.endsWith(":")) continue;
                    if (!/^[A-Za-z0-9_:\-[\]/.%#!,()'+*]+$/.test(tok)) continue;
                    if (!/[a-z]-|:/.test(tok)) continue; // skips Razor variables (badgeClasses), markers (group, peer)
                    if (!used.has(tok)) used.set(tok, path.relative(root, file));
                }
            }
        }
    }
}

const missing = [...used].filter(([tok]) => !css.includes("." + escapeClass(tok.replace(/^!/, ""))));
if (missing.length === 0) {
    console.log(`OK: all ${used.size} utility classes are present in app.css`);
    process.exit(0);
}
console.error(`FAIL: ${missing.length} class(es) used in views but missing from app.css:`);
for (const [tok, file] of missing.slice(0, 60)) console.error(`  ${tok}   (${file})`);
process.exit(1);
