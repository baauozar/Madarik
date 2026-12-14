// Removes build outputs that the current sources no longer produce, so old files are never served or published:
// wwwroot/js keeps only boot.js (hand-written, tracked); everything else there is rebuilt by esbuild right after this.
import fs from "node:fs";
import path from "node:path";

const jsDir = path.join(process.cwd(), "wwwroot", "js");
const keep = new Set(["boot.js"]);
if (fs.existsSync(jsDir)) {
    for (const file of fs.readdirSync(jsDir)) {
        if (keep.has(file)) continue;
        fs.rmSync(path.join(jsDir, file), { recursive: true, force: true });
    }
}
