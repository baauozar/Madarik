// Adds ?v=<content hash> to every /fonts/ and /img/hero/ URL in the built wwwroot/css/app.css. The hash is the one ASP.NET
// Core's asp-append-version computes (base64url SHA-256 of the file, no padding), so the font preloads in the layouts and
// the hero <img> in the home view request exactly the URL the CSS uses (the cover face and the two pages are CSS
// backgrounds: one URL means one download), and the server can send them as immutable (Program.cs static file options).
import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";

const root = process.cwd();
const cssFile = path.join(root, "wwwroot", "css", "app.css");
const css = fs.readFileSync(cssFile, "utf8");

let missing = false;
const versioned = css.replace(/url\((["']?)(\/(?:fonts|img\/hero)\/[^"')?#]+)\1\)/g, (_, quote, url) => {
    const file = path.join(root, "wwwroot", url);
    if (!fs.existsSync(file)) {
        console.error(`MISSING asset for CSS: ${url}`);
        missing = true;
        return `url(${quote}${url}${quote})`;
    }
    const hash = crypto.createHash("sha256").update(fs.readFileSync(file)).digest("base64url");
    return `url(${quote}${url}?v=${hash}${quote})`;
});

if (missing) process.exit(1);
fs.writeFileSync(cssFile, versioned);
console.log("Versioned font and hero image URLs in wwwroot/css/app.css");
