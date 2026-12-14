// The iframe check in classroom.js and main.js accepts only the two player forms VideoEmbedAllowlist.cs stores.
import test from "node:test";
import assert from "node:assert/strict";
import { embedUrl } from "../embed-url.js";

test("the two real embed forms pass unchanged", () => {
    for (const url of ["https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ", "https://player.vimeo.com/video/76979871?h=8272103f6e"]) {
        assert.equal(embedUrl(url), url);
    }
});

test("other schemes, plain http and look-alike hosts fail", () => {
    for (const url of [
        "javascript:alert(1)",
        "data:text/html,<script>alert(1)</script>",
        "http://www.youtube-nocookie.com/embed/dQw4w9WgXcQ",
        "https://www.youtube-nocookie.com.evil.example/embed/x",
        "https://evil.example/https://www.youtube-nocookie.com/embed/x",
        "https://player.vimeo.com.evil.example/video/1",
        "https://www.youtube.com/embed/dQw4w9WgXcQ",
        " https://www.youtube-nocookie.com/embed/x",
        "",
        null
    ]) assert.equal(embedUrl(url), null, String(url));
});

test("the classroom's YouTube query and a Vimeo link without a hash pass unchanged", () => {
    for (const url of [
        "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ?enablejsapi=1&playsinline=1&hl=ar&cc_lang_pref=ar&origin=https%3A%2F%2Flocalhost%3A7150",
        "https://player.vimeo.com/video/76979871"
    ]) assert.equal(embedUrl(url), url);
});

test("a path tail, extra segment, bad id, fragment or unknown query fails", () => {
    for (const url of [
        "https://www.youtube-nocookie.com/embed/../x",
        "https://www.youtube-nocookie.com/embed/%2e%2e/dQw4w9WgXcQ",
        "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ/../../evil",
        "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ/extra",
        "https://www.youtube-nocookie.com/embed/",
        "https://www.youtube-nocookie.com/embed/abc",
        "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ#x",
        "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ?autoplay=1",
        "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ?origin=javascript:alert(1)",
        "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ?hl=ar&hl=en",
        "https://player.vimeo.com/video/76979871/extra",
        "https://player.vimeo.com/video/abc",
        "https://player.vimeo.com/video/76979871?h=NOTHEX",
        "https://player.vimeo.com/video/76979871?h=8272103f6e&enablejsapi=1",
        "https://player.vimeo.com/video/../../evil",
        "https://www.youtube-nocookie.com/embed/../embex/dQw4w9WgXcQ"
    ]) assert.equal(embedUrl(url), null, url);
});

// Each origin is written as Uri.EscapeDataString writes it in _Player.cshtml, so the rebuilt address must match byte for byte.
const yt = (origin) => `https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ?enablejsapi=1&playsinline=1&hl=en&cc_lang_pref=en&origin=${origin}`;

test("an IPv6 or underscore host origin passes unchanged", () => {
    for (const origin of ["https%3A%2F%2F%5B%3A%3A1%5D%3A7150", "http%3A%2F%2F%5B2001%3Adb8%3A%3A1%5D", "https%3A%2F%2Fmy_host.local%3A7150"]) {
        assert.equal(embedUrl(yt(origin)), yt(origin), origin);
    }
});

test("an origin with a path, user info, query, fragment, other scheme or non-canonical form fails", () => {
    for (const origin of [
        "https://localhost:7150/",
        "https://localhost:7150/evil",
        "https://user:pw@localhost:7150",
        "https://localhost?x=1",
        "https://localhost#x",
        "ftp://localhost",
        "https://LOCALHOST",
        "https://localhost:443",
        "https://[::0001]",
        "https://[not-ipv6]"
    ]) assert.equal(embedUrl(yt(encodeURIComponent(origin))), null, origin);
});
