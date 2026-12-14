// Live search for the course catalogue (/courses). Debounced, cancellable, falls back to the normal form submit without JS.
// The card template mirrors Views/Shared/Components/_CourseCard.cshtml: change both together.
import { spriteUrl } from "./icon-sprite.js";
import { pluralForm } from "./plural.js";
import { fillSavedState, saveButtonHtml } from "./save-courses.js";
const searchInput = document.getElementById("liveSearchQueryInput");
const categoryInput = document.getElementById("liveCategoryInput");
const grid = document.getElementById("liveCoursesGrid");
const totalBadge = document.getElementById("liveTotalCount");
const status = document.getElementById("liveSearchStatus");
const spinner = document.getElementById("liveSearchSpinner");
const pills = document.getElementById("categoryFilterPills");
const form = document.getElementById("catalogFilterForm");
const paginationBar = document.getElementById("catalogPaginationBar");
// Set only on a page whose language came from ?culture= (en, the English address, or the ar override; CultureFormTagHelper
// adds this field): the visitor may have no language cookie, so the results, the address and the card links must carry it.
// A bare Arabic page has no field and adds nothing.
const urlCulture = document.querySelector('#catalogFilterForm input[name="culture"]')?.value || "";
const cultureQuery = urlCulture ? `?culture=${encodeURIComponent(urlCulture)}` : "";

const esc = (v) => String(v ?? "").replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
const icon = (name) => `<svg class="ic ic--sm" aria-hidden="true" focusable="false"><use href="${esc(spriteUrl())}#${name}"></use></svg>`;

// The rule lives in plural.js (mirrors Helpers/ArabicPlural.cs); the four localized phrases come from data attributes on the badge.
const countText = (n) => (totalBadge?.dataset?.[pluralForm(n)] || "{0}").replace("{0}", String(n));

const card = (c) => {
    const slug = esc(c.slug);
    const price = c.isFree ? esc(grid.dataset.free) : `<bdi dir="ltr" class="num">${esc(c.formattedPrice)}</bdi>`;
    return `<li><article class="course-card">
        <div class="cover" data-vt="cover-${slug}"><img src="${esc(c.thumbnailUrl)}" alt="" width="640" height="320" loading="lazy" decoding="async" />${saveButtonHtml(grid, c.id, c.title)}</div>
        <div class="course-card__body">
            <span class="chip">${esc(c.categoryName)}</span>
            <h3 data-vt="title-${slug}"><a href="${esc((c.href || `/courses/${c.slug}`) + cultureQuery)}">${esc(c.title)}</a></h3>
            <div class="course-card__meta">
                <span>${icon("user-round")}${esc(c.instructorName)}</span>
                <span>${icon("clock")}<bdi class="num">${esc(c.formattedLength)}</bdi></span>
                <span class="price">${price}</span>
            </div>
        </div></article></li>`;
};

if (searchInput && grid) {
    let timer = 0;
    let controller = null;

    const run = async () => {
        const q = searchInput.value.trim();
        const category = categoryInput ? categoryInput.value.trim() : "";
        controller?.abort();
        const mine = (controller = new AbortController());
        if (spinner) spinner.hidden = false;

        const params = new URLSearchParams();
        if (category) params.set("category", category);
        if (q) params.set("q", q);
        // Price and sort ride along (the defaults are never written, like the server's links).
        const price = form?.elements.price?.value;
        const sort = form?.elements.sort?.value;
        if (price && price !== "all") params.set("price", price);
        if (sort && sort !== "newest") params.set("sort", sort);
        if (urlCulture) params.set("culture", urlCulture);
        history.replaceState({}, "", params.toString() ? `/courses?${params}` : "/courses");

        try {
            const res = await fetch(`/courses/live-search?${params}`, { headers: { Accept: "application/json" }, signal: mine.signal });
            if (!res.ok) throw new Error(`live search ${res.status}`);
            const data = await res.json();
            if (totalBadge) totalBadge.textContent = countText(data.totalCount ?? 0);
            if (paginationBar) paginationBar.hidden = true;
            grid.innerHTML = data.courses?.length
                ? data.courses.map(card).join("")
                : `<li class="grid-empty"><p class="empty__title">${esc(grid.dataset.empty)}</p></li>`;
            fillSavedState(grid);
            if (status) status.textContent = data.courses?.length ? "" : grid.dataset.empty || "";
        } catch (e) {
            if (e.name === "AbortError") return;
            // Say so instead of leaving the previous results under a query they do not match (429, 500, offline).
            console.error(e);
            if (totalBadge) totalBadge.textContent = "";
            grid.innerHTML = `<li class="grid-empty"><p class="empty__title">${esc(grid.dataset.error)}</p></li>`;
            if (status) status.textContent = grid.dataset.error || ""; // screen readers hear the failure, not silence
        } finally {
            if (spinner && controller === mine) spinner.hidden = true; // an aborted request must not hide the newer one's spinner
        }
    };

    searchInput.addEventListener("input", () => { clearTimeout(timer); timer = setTimeout(run, 250); });
    // Enter inside the field searches live too instead of reloading the page.
    document.getElementById("catalogFilterForm")?.addEventListener("submit", (e) => { e.preventDefault(); clearTimeout(timer); run(); });

    // A radio or the sort list changes the result at once; without script the Apply button does it.
    form?.querySelectorAll('input[name="price"], select[name="sort"]').forEach((el) => el.addEventListener("change", () => { clearTimeout(timer); run(); }));

    pills?.querySelectorAll("[data-category-slug]").forEach((pill) => {
        pill.addEventListener("click", (e) => {
            e.preventDefault();
            if (categoryInput) categoryInput.value = pill.getAttribute("data-category-slug") || "";
            pills.querySelectorAll("[data-category-slug]").forEach((p) => {
                p.removeAttribute("aria-current");
            });
            pill.setAttribute("aria-current", "page");
            run();
        });
    });
}
