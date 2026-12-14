// The icon sprite URL with its ?v= content hash, read from an icon the server already rendered (IconTagHelper), so icons
// built in JS use the same cached file. Falls back to the plain path when the page has no server icon.
let sprite = "";

export function spriteUrl() {
    if (!sprite) {
        const rendered = document.querySelector("svg.ic use")?.getAttribute("href") || "";
        sprite = rendered.split("#")[0] || "/img/icons.svg";
    }
    return sprite;
}
