# E2E tests (Playwright)

Run against a live Madarik site in **Development** (the account-lifecycle spec reads `/dev/mailbox`).

```bash
# 1) start the site (separate terminal) with the seed accounts you want to test with
dotnet run --project src/Madarik.WebUI

# 2) run the tests
cd tests/e2e
npm install
npx playwright install chromium firefox   # firefox runs the public and classroom specs only
BASE_URL=https://localhost:7150 \
E2E_ADMIN_EMAIL=admin@... E2E_ADMIN_PASSWORD=... \
E2E_STUDENT_EMAIL=student@... E2E_STUDENT_PASSWORD=... \
E2E_INSTRUCTOR_EMAIL=instructor@... E2E_INSTRUCTOR_PASSWORD=... \
npx playwright test
```

PowerShell: set each variable first, e.g. `$env:E2E_ADMIN_EMAIL="admin@..."`.

Restart the site after any `npm run build`: the home page is output-cached, and cached HTML still names the old hashed chunks, so lazy imports (motion, the home desk story) fail until the cache is gone. Each run has its own id (`run-id.js`, or set `E2E_RUN_ID`): sign-in files go to `.auth/<run>/` (deleted by `global-teardown.js` when the run ends), traces to `test-results/<run>/` and the CI report to `playwright-report/<run>/`, so two runs can overlap. Specs are repeatable on a reused database: data a spec creates is named with `unique()` from `helpers.js`, and the student spec enrolls in a free course or, when a previous run already did, opens that classroom.

Language: a bare URL is the Arabic page and English is `?culture=en`. Most specs read English text, so the default state in `playwright.config.js` and the sign-in files from `global-setup.js` carry the English language cookie (`.AspNetCore.Culture=c=en|uic=en`, `englishCookie` and `CULTURE_COOKIE` in `helpers.js`; the name of a Development site, a live deployment uses `__Host-Madarik.Culture`). A spec that needs Arabic opens `?culture=ar` (the URL beats the cookie); `language.spec.js` clears the cookie to test the Arabic default. A context made with `browser.newContext()` and no `storageState` has no cookie, so its bare URLs are Arabic.

| Spec | Covers |
|---|---|
| `public.spec.js` | Public pages return 200, no JS/CSP errors, JSON-LD + PNG OG image on course pages, sitemap/robots, canonical and hreflang (Arabic bare, English `?culture=en`) |
| `language.spec.js` | No cookie: bare `/` is Arabic RTL; the switch goes to `?culture=en` and back to the bare address in one hop each; with the English cookie the bare `/` stays English; on a course page it lands on the other language's slug in one hop |
| `security.spec.js` | Area redirects, security headers (no `unsafe-eval`), sensitive files, CSRF, open redirect, reflected XSS |
| `admin.spec.js` | Every admin sidebar page loads cleanly; 2FA page; the blog HTML editor preview drops what the server strips and rebuilds new-tab `rel` (English and Arabic) |
| `student.spec.js` | Student pages, role isolation, checkout → classroom, data export |
| `realtime-refusal.spec.js` | Live notices connect; a 403 at hub negotiate (the staff two-factor refusal, simulated) stops after one try, and the lounge shows the two-factor link with its form disabled |
| `account-lifecycle.spec.js` | Register → open the mailed link and click Confirm → sign in → enable authenticator 2FA → sign in with TOTP |
| `instructor.spec.js` | Every instructor sidebar page loads; edit page of an own course; an unknown course id answers 404 |
| `profile-review.spec.js` | An instructor's profile edit waits for review (banner, public list keeps the old name), the admin approves from the side-by-side Review page (opened by its address) and the new name is public; a too-short rejection reason keeps the admin on the page, a real one is read by the instructor; the original name is restored (needs the admin and instructor accounts) |
| `hero-desk.spec.js` | The home desk story: plays forward and back with the scroll, the cards land clickable, keyboard focus jumps (to the cards, back to the title), reload at the end, the 1366x680 title clearance and centred zoom; static frame 0 under reduced motion, on a phone (one crop of the photo) and without script |
| `a11y.spec.js` | axe-core (WCAG 2.2 A/AA) on public pages and every dashboard area, Arabic and English, light and dark; the admin overview's review table needs a course waiting for review: it always submits its own course and rejects exactly that one afterwards, so the queue is left as it was (needs the admin and instructor accounts) |

`tools/` holds producer tools (`hero-desk-proof.mjs`: the home desk story's screenshots, reduced-motion sheets, videos and frame strips; `render-brand-images.cjs`), run by hand against a running site, not in CI.

Staff 2FA enforcement is off in Development unless `Security:EnforceStaffTwoFactor=true`; keep it off for the admin login here.
In CI these run in the `e2e` job of `.github/workflows/ci.yml` against SQL Server in a container.
