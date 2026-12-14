# مدارك · Madarik

A bilingual (Arabic right-to-left and English) online academy, built as a portfolio project. It covers the whole path:
browse the catalog, enroll through a demo checkout, learn in a classroom, pass section quizzes and get a PDF certificate
that anyone can verify by code or QR link.

The product name visitors see is **Madarik** (the logo reads «مدارك»); the solution, the projects and the namespaces use the
same name, and the English UI shows it only as a small "Madarik" beside the Arabic logo.

Payments run in demo mode by design: orders get a `DEMO-` reference and no card data is collected.

## Contents

- [Features](#features)
- [Tech stack](#tech-stack)
- [Architecture](#architecture)
- [Security](#security)
- [Diagrams](#diagrams)
- [Design and motion](#design-and-motion)
- [Repository layout](#repository-layout)
- [Getting started](#getting-started)
- [Everyday commands](#everyday-commands)
- [Testing and CI](#testing-and-ci)
- [Configuration for production](#configuration-for-production)
- [Observability](#observability)
- [License](#license)

## Features

**Visitors**
- Searchable catalog (Arabic search ignores diacritics and letter variants), course pages, instructor pages and a journal (blog).
- Free preview lessons, public certificate verification by code or QR link, sitemap, structured data and per-course share images.
- A contact form that feeds one admin inbox.

**Students**
- Sign-up with email confirmation, optional authenticator-app two-factor authentication, data export and account deletion.
- Demo checkout with promo codes, free-course enrollment in one post, a saved-courses list.
- Classroom: video lessons (YouTube-nocookie and Vimeo embeds only), timestamped notes, section quizzes, questions to the
  instructor, a live course chat (SignalR), an optional final project and a PDF certificate.
- A "this week" study card with a weekly goal, a notification inbox with live notices, and a messages page for writing to the staff.

**Instructors**
- Apply from the sign-up form; build courses with sections, lessons, quizzes and attachments, then send them for review.
- Answer lesson questions, post announcements, review final-project submissions and see drop-off and demo earnings.
- Profile edits are proposals: the public text changes only when an admin approves them.

**Admins**
- Review courses and instructor applications and profile changes, manage users and roles, refund orders, moderate reviews,
  comments and reports.
- A staff inbox with an official-email composer (previewed, single-use send token, stored encrypted), an activity log and
  ledger, the mail outbox and the health checks.

## Tech stack

- .NET 10, ASP.NET Core MVC with Razor views and areas (`Admin`, `Instructor`, `Student`)
- EF Core 10 on SQL Server, ASP.NET Core Identity
- `Mediator` (source-generated, not MediatR) for CQRS, FluentValidation
- SignalR (live notices and the course lounge), optional Redis for several servers
- MailKit for email through an outbox, QuestPDF for certificates, SkiaSharp / HarfBuzz / Svg.Skia for share images
- Serilog and OpenTelemetry (OTLP export when configured)
- Tailwind CSS v4, Alpine.js (CSP build), GSAP and Lenis, bundled with esbuild
- xUnit with EF Core InMemory and SQLite, Node's test runner for the browser scripts, Playwright and axe-core for end-to-end tests

## Architecture

Clean Architecture in four projects; dependencies point inward only.

| Project | Holds |
|---|---|
| `Madarik.Domain` | Entities that enforce their own invariants (UUID v7 ids, audit fields, soft delete), domain events, value objects, pure helpers (slugs, Arabic search normalizer, video allowlist, certificate codes). |
| `Madarik.Application` | CQRS with `Mediator`: commands and queries grouped by feature (`Features/<Area>/...`), each with its validator and handler, and interfaces for everything external (`IAppDbContext`, read repositories, services). |
| `Madarik.Infrastructure` | `AppDbContext` with global soft-delete filters, the audit and outbox interceptor, Identity, read repositories, email, certificates, payments (demo), SignalR hubs, background services, seeding. |
| `Madarik.WebUI` | Thin MVC controllers, Razor views, middleware, rate limiting, localization, the frontend sources (`Styles/`, `Scripts/`). |

Conventions that tests enforce (see `tests/Madarik.IntegrationTests/Conventions`):
- Controllers never inject the DbContext; they send commands and queries through Mediator.
- Every Mediator message is a command (changes state) or a query (reads only). The pipeline runs telemetry, input
  sanitization, validation and public-cache invalidation in a fixed order.
- Time comes from an injected `TimeProvider`; handlers never set audit fields (the interceptor does).
- Access rules are named policies (`AdminOnly`, `InstructorOnly`, `StudentOnly`), never role strings in attributes.
- Cross-user access is answered as "not found", never "forbidden".
- Forms that several people can edit carry a row version, and a stale form is refused.
- Emails are written to an outbox in the same transaction as the change and sent by a background service with retries and dead letters.
- Output caching serves anonymous visitors only; commands that change public content invalidate it by tag.
- Every UI string lives in `Resources/SharedResource.{ar,en}.resx`; both files must have the same keys.

## Security

- ASP.NET Identity with strong-password rules (including a common-password blocklist), email confirmation, lockout, and
  authenticator-app two-factor authentication with recovery codes; used authenticator codes cannot be replayed. Two-factor
  is required for staff outside Development.
- Ending a session (lock, delete, role removal, 2FA reset) signs the person out everywhere and also closes their live WebSocket connections.
- Strict Content-Security-Policy (no inline scripts, event handlers, `unsafe-eval` or external origins), HSTS, secure headers,
  `__Host-` cookies on a live deployment, antiforgery on every post.
- Rate limiting for sign-in, search, certificate PDFs and certificate verification, a per-account and per-network coupon
  attempt budget, request throttles for duplicate posts, and optional Redis for limits shared across servers.
- Cloudflare Turnstile human check on the anonymous forms (register, resend confirmation, forgot password, contact) and on
  sign-in after repeated failures; if Cloudflare is unreachable the default is to fail open and log (`Security:Turnstile:OnOutage`).
- Personal data at rest: phone numbers, contact-message bodies, official emails, 2FA secrets and audit archives are encrypted
  with Data Protection keys, which are themselves protected by a certificate and stored in the database.
- Uploads are re-encoded (no EXIF), served from a folder outside the publish directory, and attachment downloads use signed links.
- Soft delete everywhere plus an admin audit log written by the interceptor; old audit rows are archived (encrypted) and then removed.
- Input is sanitized, user-supplied HTML is cleaned on the server, CSV exports neutralize formula injection, and
  user-supplied URLs go through an allowlist.
- CI fails on vulnerable or deprecated NuGet packages and on high npm advisories, and CodeQL scans the C# code.

## Diagrams

Mermaid diagrams, rendered by GitHub. They describe the code as it is today.

### Layers and dependency direction

```mermaid
flowchart LR
  WebUI["WebUI: controllers, views, middleware"]
  Infra["Infrastructure: EF Core, Identity, email, PDF, SignalR, jobs"]
  App["Application: commands, queries, validators, interfaces"]
  Domain["Domain: entities, events, value objects"]
  WebUI --> App
  WebUI --> Infra
  Infra --> App
  App --> Domain
  Infra --> Domain
```

Dependencies point inward. Domain depends on nothing, Application depends on Domain only, and Infrastructure never
references WebUI. WebUI references Infrastructure only to register it at startup. A convention test fails the build if
a project breaks these rules.

### Request flow

```mermaid
sequenceDiagram
  actor B as Browser
  participant M as Middleware
  participant C as Controller
  participant P as Mediator pipeline
  participant H as Handler
  participant D as DbContext or read repository
  participant S as SQL Server
  B->>M: HTTPS request
  Note over M: forwarded headers, error handling, security headers, static files, localization, routing
  Note over M: authentication, session tracking, rate limiter, authorization, output cache
  M->>C: routed request
  C->>P: send command or query
  Note over P: telemetry, then input sanitization, then validation, then public cache invalidation
  P->>H: validated message
  H->>D: read or write
  D->>S: SQL
  S-->>D: rows
  D-->>H: result
  H-->>P: result
  P-->>C: result
  C-->>B: view or redirect
```

The middleware order is fixed in `Program.cs`, and a test pins it. Controllers never touch the database: they send a
command or a query through Mediator. Commands go through `IAppDbContext`, while read-heavy pages use read
repositories. The cache step runs after a successful command that changes public content, and it evicts the
output cache by tag.

### Roles and access

```mermaid
flowchart TB
  V["Visitor"]
  S["Student"]
  I["Instructor"]
  A["Admin"]
  Pub["Catalog, course and instructor pages, journal, certificate verification, contact form, sign-up"]
  Stu["Student area and classroom, policy StudentOnly"]
  Ins["Instructor studio, policy InstructorOnly"]
  Adm["Admin back office, policy AdminOnly"]
  Hub["SignalR hubs, policy HubAccess"]
  V --> Pub
  S --> Pub
  S --> Stu
  S --> Hub
  I --> Pub
  I --> Ins
  I --> Hub
  A --> Pub
  A --> Stu
  A --> Ins
  A --> Adm
  A --> Hub
```

Access rules are named policies, never role strings in attributes. The Admin role satisfies every policy, and the
instructor and student policies each also accept it. The hubs need a signed-in user, and staff accounts need two-factor
authentication when enforcement is on. Access to someone else's data is answered as "not found".

### Student journey

```mermaid
flowchart LR
  R["Register with age and terms consent"] --> E["Confirm email"]
  E --> Br["Browse and preview free lessons"]
  Br --> Q{"Free course?"}
  Q -->|yes| En["Enroll in one post"]
  Q -->|no| Co["Checkout with optional promo code"]
  Co --> Pay["Demo payment, DEMO- reference"]
  Pay --> En
  En --> L["Classroom: lessons, notes, questions"]
  L --> Qz["Section quizzes"]
  Qz --> FP["Optional final project"]
  FP --> Ce["Course completed, certificate code issued"]
  Ce --> Ve["Anyone verifies by code or QR link, PDF download"]
```

A student signs up, confirms the email address and then follows one path to a certificate. Paid courses use the demo
checkout, so no card data is collected. The certificate gets its verification code when progress reaches
completion, and the public verify page and the PDF are rate limited.

### Course and profile review

```mermaid
stateDiagram-v2
  [*] --> Draft
  Draft --> PendingReview: instructor submits
  Archived --> PendingReview: instructor submits
  PendingReview --> Published: admin publishes
  PendingReview --> Draft: admin rejects with notes
  Published --> PendingReview: instructor edits content
  Published --> Archived: admin archives
```

```mermaid
flowchart LR
  Ed["Instructor edits profile"] --> CR["Change request saved as Pending"]
  CR --> Rv["Admin reviews"]
  Rv -->|approve| Pr["Public profile text updated"]
  Rv -->|reject| Kp["Public profile unchanged"]
```

An instructor never publishes. A course needs at least one section with one lesson before it can be submitted, and
only an admin can publish it. Any instructor edit to a published course sends it back to review. Profile edits follow
the same idea: they are saved as one pending proposal per profile, and the public text changes only when an admin
approves it.

### Security layers

```mermaid
flowchart TB
  Req["Incoming request"] --> Px["Trusted proxy and forwarded headers, HTTPS, HSTS"]
  Px --> Hd["Security headers and strict CSP with a nonce"]
  Hd --> Rl["Rate limiting per IP, per account, per network"]
  Rl --> Tu["Turnstile human check on anonymous forms"]
  Tu --> Au["Identity: lockout, 2FA, session cutoffs, antiforgery"]
  Au --> Az["Named authorization policies"]
  Az --> Va["Input sanitization and validation"]
  Va --> Wr["Handler writes"]
  Wr --> Au2["Audit log rows and outbox rows in the same transaction"]
  Au2 --> En["Personal data encrypted with Data Protection keys"]
  Au2 --> Ob["Background service sends mail with retries and dead letters"]
```

Each layer assumes the one before it can fail. Anonymous forms get the Turnstile check, and sign-in asks for it only
after repeated failures. Ending a session also closes the person's live WebSocket connections. Phone numbers, contact
messages, official emails, 2FA secrets and audit archives are encrypted, and the keys are protected by a
certificate. The interceptor writes audit and outbox rows in the same save as the change, so mail is never lost or
sent for a change that failed.

### Database

```mermaid
erDiagram
  USER ||--o| INSTRUCTOR_PROFILE : has
  USER ||--o{ INSTRUCTOR_APPLICATION : submits
  INSTRUCTOR_PROFILE ||--o{ INSTRUCTOR_PROFILE_CHANGE_REQUEST : proposes
  INSTRUCTOR_PROFILE ||--o{ COURSE : teaches
  CATEGORY ||--o{ CATEGORY : parent
  CATEGORY ||--o{ COURSE : groups
  COURSE ||--o{ COURSE_SECTION : has
  COURSE_SECTION ||--o{ COURSE_LECTURE : has
  COURSE_SECTION ||--o{ COURSE_QUIZ : has
  COURSE_QUIZ ||--o{ QUIZ_QUESTION : has
  COURSE_QUIZ ||--o{ QUIZ_ATTEMPT : records
  COURSE_LECTURE ||--o{ LECTURE_QUESTION : asks
  LECTURE_QUESTION ||--o{ LECTURE_ANSWER : answers
  COURSE ||--o{ COURSE_REVIEW : receives
  USER ||--o{ ENROLLMENT : owns
  COURSE ||--o{ ENROLLMENT : has
  ENROLLMENT ||--o{ LECTURE_COMPLETION : tracks
  COURSE_LECTURE ||--o{ LECTURE_COMPLETION : completed
  ENROLLMENT ||--o{ PROJECT_SUBMISSION : submits
  USER ||--o{ ORDER : places
  COURSE ||--o{ ORDER : sold
  CONTACT_MESSAGE ||--o{ OFFICIAL_EMAIL : replies
  ORDER |o--o{ CONTACT_MESSAGE : mentioned
```

The main entities and their foreign keys, without the supporting tables (blog, notices, reports, coupons, saved courses,
study goals, chat, the audit log and the outbox). Rows are soft deleted, so a delete keeps the row and sets a flag.
Some tables keep the student id as plain text instead of a foreign key, such as quiz attempts, so account deletion can
replace it with a placeholder without losing the course statistics.

### Deployment

```mermaid
flowchart LR
  Br["Browser"] -->|HTTPS| Px["Reverse proxy, TLS"]
  Px -->|HTTP 8080| Web["Web app container, non-root"]
  Web --> Db[("SQL Server")]
  Web -.->|optional| Rd[("Redis")]
  Web --> Up[("Uploads and audit archive volumes")]
  Web -->|SMTP| Sm["SMTP provider"]
  Web -->|verify token| Tf["Cloudflare Turnstile"]
  Br -->|widget| Tf
  Web -.->|optional OTLP| Ot["Telemetry collector"]
```

The image listens on port 8080 behind a reverse proxy whose address is listed as a trusted proxy. Production never
migrates on start: the idempotent migration script runs first. Redis is needed only when more than one server runs,
and then it carries the shared cache, throttles, session cutoffs and the SignalR backplane. Uploads and audit
archives are volumes, so back them up together with the database.

### Frontend build

```mermaid
flowchart LR
  Css["Styles/app.css with tokens, base, components, pages"] --> Tw["Tailwind CLI"]
  Tw --> Out["wwwroot/css/app.css"]
  Js["Scripts: main, site, catalog, realtime, lounge"] --> Es["esbuild"]
  Es --> Bu["wwwroot/js bundles"]
  Es --> Ch["Lazy chunks: classroom, editor, motion, page turn, human check"]
  Out --> Ve["npm run verify"]
  Bu --> Ve
  Ch --> Ve
  Ve --> Ck["Class check, size budgets, script tests"]
```

Tailwind builds the stylesheet and esbuild builds one bundle per entry point. Heavy parts such as the classroom, the
editor, the home motion and the page turn load lazily, and phones and visitors without JavaScript never fetch the
motion code. `npm run verify` fails the build if a class used in a view is missing from the CSS or a bundle goes over
its size budget.

## Design and motion

- The look is "الدفتر" (Studio Notebook): faint notebook rules and a thin margin line over a graphite and sand palette,
  light and dark, following the system theme with a manual toggle.
- One font family, "Madarik Sans": Readex Pro for Arabic and Geist for Latin, split by `unicode-range` and self-hosted.
  Western digits and Gregorian dates in both languages. Logical CSS properties only, so every layout works right-to-left.
- Icons are an SVG sprite rendered by a tag helper; form fields are a single `<form-field>` tag helper.
- Motion is layered: public pages get the home "desk story" (a GSAP ScrollTrigger scrub over photos, desktop only), the
  ink-written brand word, cross-document View Transitions and a lazy WebGL page-turn for the theme and language switches.
  Dashboards stay quiet. Everything is off under `prefers-reduced-motion`, and phones and no-JS visitors get a static first frame.
- Size budgets for the bundles and hero images are checked by `npm run verify`.

## Repository layout

```
src/
  Madarik.Domain/          entities, events, value objects
  Madarik.Application/     commands, queries, validators, interfaces
  Madarik.Infrastructure/  EF Core, Identity, email, PDF, SignalR, jobs, seeding, migrations
  Madarik.WebUI/           MVC, views, middleware, Styles/, Scripts/, wwwroot/
tests/
  Madarik.IntegrationTests/  xUnit: Handlers, Security, Web, Localization, Conventions, Infrastructure
  e2e/                        Playwright + axe-core (see its README)
design/source/hero-ink/     sources of the traced ink word on the home hero
tools/                      hand-run producer tools for the hero images and the ink word
.github/workflows/          CI and CodeQL; dependabot.yml
Dockerfile                  multi-stage, non-root image listening on 8080
docker-compose.observability.yml   local OpenTelemetry dashboard
```

NuGet versions live only in `Directory.Packages.props` (central package management).

## Getting started

### Prerequisites

- .NET 10 SDK (see `global.json`)
- Node.js 22 or newer (frontend build)
- SQL Server (LocalDB, Express or full)
- Optional: Docker (for the image, a Redis for the Redis tests and a SQL Server for the end-to-end run)

### First run

```powershell
cd src/Madarik.WebUI

# 1. Secrets (never put these in appsettings files)
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=YOUR_SERVER;Database=MadarikDev;Trusted_Connection=True;TrustServerCertificate=True"
dotnet user-secrets set "Seed:AdminEmail" "admin@example.com"
dotnet user-secrets set "Seed:AdminPassword" "<a strong password, 12+ characters>"

# optional demo accounts (the demo catalogue needs Seed:DemoData=true, which appsettings.Development.json sets)
dotnet user-secrets set "Seed:InstructorEmail" "instructor@example.com"
dotnet user-secrets set "Seed:InstructorPassword" "<12+ characters>"
dotnet user-secrets set "Seed:StudentEmail" "student@example.com"
dotnet user-secrets set "Seed:StudentPassword" "<12+ characters>"

# optional: signs attachment download links (32+ characters)
dotnet user-secrets set "Security:AttachmentSigningKey" "<32+ random characters>"

# optional: real email through an SMTP relay (host, port and sender name are in appsettings.json under Email:Smtp)
dotnet user-secrets set "Email:Smtp:User" "<SMTP login>"
dotnet user-secrets set "Email:Smtp:Password" "<SMTP key>"
dotnet user-secrets set "Email:Smtp:FromAddress" "<sender on a domain you control>"

# optional: Cloudflare Turnstile (without the keys the check is off in Development)
dotnet user-secrets set "Security:Turnstile:SiteKey" "<site key>"
dotnet user-secrets set "Security:Turnstile:SecretKey" "<secret key>"

# 2. Frontend assets (a dotnet build also runs this unless -p:SkipAssets=true)
npm install
npm run verify

# 3. Run: Development applies migrations and seeds automatically
dotnet run
```

The site is served at https://localhost:7150.

Notes for development:
- The admin account is created only if both `Seed:AdminEmail` and `Seed:AdminPassword` are set and no admin exists yet.
- Without SMTP settings, emails are saved to `src/Madarik.WebUI/App_Data/dev-emails/` and shown at `/dev/mailbox`
  (Development only); the console prints each link's address without its query as `[DEV EMAIL LINK]`.
- With `Seed:DemoData=true` the first start fills the site with 12 courses built from public YouTube playlists (each course
  page credits its channel), fictional instructors, journal articles, testimonials, coupons (`WELCOME20`, `MADARIK30`,
  `STUDENT50`) and demo learners that cannot sign in. Outside Development it needs `Seed:AllowDemoDataOutsideDevelopment=true`
  as well, and then only the catalogue and one demo student are created.
- Staff two-factor enforcement is off in Development unless `Security:EnforceStaffTwoFactor=true`.

## Everyday commands

```powershell
# Build (the WebUI build also runs `npm run build` unless -p:SkipAssets=true)
dotnet build Madarik.slnx
dotnet build Madarik.slnx -c Release -p:SkipAssets=true    # warnings are errors, as in CI

# Tests
dotnet test Madarik.slnx
dotnet test Madarik.slnx --filter "FullyQualifiedName~CqrsBoundaryTests"
$env:REDIS_TEST_CONNECTION='localhost:6379'; dotnet test Madarik.slnx --filter "FullyQualifiedName~RedisScaleOutTests"   # needs Redis

# Formatting
dotnet format Madarik.slnx

# Frontend (from src/Madarik.WebUI)
npm install
npm run verify     # fonts, CSS, JS, class check, bundle budgets, browser-script tests
npm run dev:css    # Tailwind watch

# EF Core
dotnet ef migrations add <Name> -p src/Madarik.Infrastructure -s src/Madarik.WebUI
dotnet ef database drop --force -p src/Madarik.Infrastructure -s src/Madarik.WebUI    # reset the dev database, then dotnet run
dotnet ef migrations script --idempotent -p src/Madarik.Infrastructure -s src/Madarik.WebUI -o migrate.sql

# End-to-end (against a running Development site; details in tests/e2e/README.md)
cd tests/e2e
npm install
npx playwright install chromium
npx playwright test specs/public.spec.js
```

The generated folders `wwwroot/css`, `wwwroot/js` and `wwwroot/fonts` are build output and git-ignored; only
`wwwroot/js/boot.js` and `wwwroot/css/view-transitions.css` are hand-written and tracked.

## Testing and CI

- `dotnet test` runs the xUnit suite (EF Core InMemory and SQLite; the Redis tests run when `REDIS_TEST_CONNECTION` is set).
  It includes rendered-page tests against an in-process site, security tests, localization tests and convention tests that
  scan the source tree (architecture boundaries, vocabulary, resource files, caching rules).
- `npm run verify` builds the assets, fails if a Tailwind class used in a view is missing from the CSS, checks bundle size
  budgets and runs the browser-script tests with Node's test runner.
- `tests/e2e` holds Playwright specs (including axe-core accessibility checks in Arabic and English, light and dark).
- GitHub Actions (`.github/workflows/ci.yml`): frontend install, build and class check; `npm audit`; restore; `dotnet format`
  check; Debug build and tests; Release build with warnings as errors; vulnerable and deprecated package checks; a Docker
  image build; then the Playwright job against SQL Server in a container (it also runs the idempotent migration script twice)
  and a Production-mode smoke test with Redis. CodeQL runs in `.github/workflows/codeql.yml`. Dependabot is configured in
  `.github/dependabot.yml`.

## Configuration for production

The `Dockerfile` builds a non-root image listening on port 8080 behind a reverse proxy. Outside Development the site
refuses to start until it is configured safely. Provide these as environment variables or a secrets volume, never in git:

| Setting | Purpose |
|---|---|
| `ConnectionStrings__DefaultConnection` | SQL Server. Production never migrates on start: apply the idempotent script (`migrate.sql`) first. The string must use `Encrypt` and must not trust the server certificate. |
| `App__PublicBaseUrl` | Absolute https URL; canonical, sitemap, email and certificate links come from it. |
| `App__TrustedProxies` (or `App__NoReverseProxy=true`) | IPs/CIDRs of the reverse proxy, used for the client IP and rate limits. |
| `AllowedHosts` | Your domain; `*` is refused. |
| `DataProtection__CertificatePath`, `DataProtection__CertificatePassword` | PFX that encrypts the Data Protection key ring (keys live in the database). |
| `Security__AttachmentSigningKey` | 32+ random characters. |
| `Security__Turnstile__SiteKey`, `Security__Turnstile__SecretKey` | Human check; a live deployment refuses to start without them unless `Security__Turnstile__Enabled=false`. |
| `Email__Smtp__User`, `Email__Smtp__Password`, `Email__Smtp__FromAddress` | Outgoing mail; use a sender on a domain with SPF/DKIM set up. |
| `Seed__AdminEmail`, `Seed__AdminPassword` | Creates the first admin once; remove the password afterwards and enable 2FA. |
| `Storage__UploadsPath` | Folder for uploaded images, outside the publish directory (the Dockerfile uses `/app/data/uploads`). |
| `ConnectionStrings__Redis` (optional) | Needed when more than one server runs: shared cache, throttles, session cutoffs, SignalR backplane, output cache. |
| `Seed__DemoData=true` with `Seed__AllowDemoDataOutsideDevelopment=true` (optional) | Fills a showcase with the fictional catalogue; leave both off for a real site. |

Health checks are at `/health/live` and `/health/ready` (the latter also fails while migrations are pending).
Uploads and audit archives are volumes in the image: include them in backups together with the database.

## Observability

Traces and metrics are always collected in-process and exported over OTLP only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set.

```powershell
docker compose -f docker-compose.observability.yml up -d      # Aspire dashboard
cd src/Madarik.WebUI
dotnet user-secrets set "OTEL_EXPORTER_OTLP_ENDPOINT" "http://localhost:4317"
dotnet run                                                     # then open http://localhost:18888
```

Logs go through Serilog (JSON to the console) and carry trace and span ids.

## License

MIT, see [LICENSE.txt](LICENSE.txt).

Third-party parts keep their own licenses: NuGet packages are listed in `Directory.Packages.props` (QuestPDF is used under
its Community license; check that your own use is eligible) and npm packages in `src/Madarik.WebUI/package.json`. The
fonts are under the SIL Open Font License 1.1, with the license file next to each copy (Geist, Geist Mono and Readex Pro).
