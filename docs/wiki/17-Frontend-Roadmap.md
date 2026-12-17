# Frontend roadmap — the OptimaFY back-office

> **Name.** The product is **OptimaFY**. The working title `IMS_UI` is retired: it appears nowhere in the
> folder name, the npm package, the browser title or the UI copy. The app lives in `frontend/` at the
> repository root, package `optimafy-frontend`, and is served from the gateway origin so `/api` stays
> same-origin — the backend configures no CORS ([Deployment](11-Deployment)).

> **Why this page exists.** Every tile, tab, wizard step, queue and cross-cutting behaviour of the
> back-office is a numbered roadmap item (`FR-*`). **Every item of every dashboard is a roadmap row** —
> a widget is not "part of the dashboard screen", it is an item that is `⬜`, `🟡` or `✅` on its own.
> A screen is done when its items are done; nothing ships implicitly.

## Status legend

| Mark | Meaning |
|---|---|
| ✅ | Built, wired to a live endpoint, covered by a test |
| 🟡 | Built against live endpoints, with a part backed by a clearly labelled sample (`Sample` chip) |
| ⬜ | Planned — not yet built |
| 🚫 | Blocked on a backend gap (`B*`, listed below) |
| ➖ | Deliberately out of scope for the back-office SPA |

## Status at a glance

| Wave | Theme | Items | Done | State |
|---|---|---|---|---|
| 0 | Login (scaffold, tokens, HTTP, session, sign-in, OTP, guards) | FR-01 … FR-09 | 9 / 9 | ✅ delivered |
| 1 | Application shell (sidebar, topbar, breadcrumbs, shared widgets) | FR-10 … FR-16 | 7 / 7 | ✅ delivered |
| 2 | Dashboards — admin, KAM, operations (every tile numbered) | FR-DA, FR-DK, FR-DO | 27 / 33 | ✅ delivered (6 tiles 🚫 on B3 / B5 / B6 / B14) |
| 3 | Client management & onboarding wizard | FR-CL-01 … FR-CL-18 | 16 / 18 | ✅ delivered (FR-CL-02 🚫 B4; FR-CL-18 snapshot viewer live, trash/restore 🚫 B13) |
| 4 | Configuration & catalogues | FR-CF-01 … FR-CF-12 | 0 / 12 | ⬜ |
| 5 | Users, roles, organisation | FR-UM-01 … FR-UM-11 | 0 / 11 | ⬜ |
| 6 | PSV operations (cases, validation, insuff, QA) | FR-OP-01 … FR-OP-12 | 0 / 12 | ⬜ |
| 7 | Audit, reports, master data, system | FR-AD-01 … FR-AD-08 | 0 / 8 | ⬜ |
| X | Cross-cutting (i18n, mock label, states, a11y, tests, security) | FR-X-01 … FR-X-10 | 4 / 10 | 🟡 standing |

## Waves

| Wave | Theme | Exit criterion |
|---|---|---|
| 0 | Login | A seeded staff user signs in at `/login`, lands on the signed-in shell, survives a reload via refresh, signs out; tokens never appear in the DOM or console |
| 1 | Shell | Sidebar + topbar + breadcrumbs render from one `menu.ts`, every entry permission-gated; shared widgets exist for Waves 2–7 |
| 2 | Dashboards | Admin, KAM and operations dashboards render every tile below with live data where an endpoint exists and a labelled sample where `B*` blocks it |
| 3 | Clients | List → workspace (8 tabs) → wizard steps 1–5 → submit / approve / reject / publish round trip |
| 4 | Configuration | Packages, check definitions, pricing, personal data, masters and workflow catalogue are editable |
| 5 | Users & org | User lifecycle, role permissions, org tree, teams, calendars |
| 6 | Operations | Case workspace and the validation → insuff → QA loop from the browser |
| 7 | Audit & admin | Audit explorer, reports, lookups, system health |

## Wave 0 — Login ✅

Routes `/login`, `/login/verify`. API: `POST /api/v1/core/auth/login`, `POST /api/v1/core/auth/verify-otp`,
`POST /api/v1/core/auth/refresh`, `POST /api/v1/core/auth/logout`, `GET /api/v1/core/auth/password-policy`.

| ID | Item | What it delivers | State |
|---|---|---|---|
| FR-01 | Workspace scaffold | `frontend/` — Vite + React 18 + TypeScript (strict), `@/` alias, scripts `dev` / `build` / `typecheck` / `test` / `preview`, dev proxy `/api` → gateway `:5080` | ✅ |
| FR-02 | Design tokens & Ant Design theme | OptimaFY palette (`#174A7E` primary, `#159D9A` accent, `#F5F7FA` layout), radius, spacing, shadows, Inter; one `ConfigProvider` theme; light theme only | ✅ |
| FR-03 | i18n `en` + `ar` + RTL | i18next + react-i18next, `dir="rtl"` flip, AntD locale swap, persisted language choice, parity test on the key sets | ✅ |
| FR-04 | HTTP client | Same-origin `/api`, Bearer injection, V1 envelope unwrap (`{success,message,data,errors[]}`), `ApiError{status,code,message,errors[]}`, field-error mapping, single-flight `refresh` on 401 + one retry, sign-out when refresh fails | ✅ |
| FR-05 | Session store | Access + refresh pair, expiry, user snapshot (`roleCodes`, `permissions`, `employeeCode`, `orgUnitId`); "remember me" → `localStorage`, otherwise `sessionStorage`; rehydrate on boot; tokens never rendered or logged | ✅ |
| FR-06 | Sign-in screen | Employee code, password, remember-me (no user-type choice — the screen sends `userType: "Internal"`; PRO and Applicant get their own sign-in screens mapped by subdomain); RHF + Zod; server `errors[].field` red-lines the matching input; lockout / inactive / invalid-credentials banners | ✅ |
| FR-07 | OTP challenge screen | `/login/verify` — challenge from `data.otp.challengeId` (only when the host echoes it; `VITE_DEV_OTP_STEP=true` sends `isDev: 1`), 6-digit input, `otp` field errors, "use a different account". The code is **never** displayed on screen | ✅ |
| FR-08 | Route guards & role landing | `RequireAuth` / `RequireGuest`, post-login landing per role (table under Wave 2), return to the attempted route | ✅ |
| FR-09 | Signed-in landing & minimal shell | `/home`: topbar with typographic **OptimaFY** wordmark, language switch, user menu (name, employee code, roles, sign out), a shortcut card to the role's dashboard and the permission-aware nav from `navPathsFor`. Sidebar belongs to Wave 1 | ✅ |

**Guardrails carried by Wave 0**

- Tokens, OTP codes and passwords are never written into the DOM, `console` or the URL.
- The OTP step is entered only when the host answers with a challenge; on a host without
  `AllowDevOtpResponse` the password step is a complete sign-in
  ([04 · Login & Dashboards](14-Implementation-Guide/04-Login-and-Dashboards)).
- A failure never blanks the screen: field errors stay on the field, unexpected failures show a retry
  affordance ([rules that apply to every recipe](14-Implementation-Guide/04-Login-and-Dashboards#rules-that-apply-to-every-recipe)).
- On `isDev: 1` the host completes the password step and attaches the echoed challenge to the **same**
  response (`data.accessToken` and `data.otp` together). The SPA still opens `/login/verify` and stores
  nothing until `verify-otp` succeeds; leaving the step discards that response.

**Delivered slice (2026-12-17)** — source in `frontend/src`: `app/{App,router,AuthProvider,guards,landing}`,
`services/{session,http,authApi}`, `modules/auth/*` (zod schemas, per-code error map, `LoginPage`,
`VerifyOtpPage`), `modules/home/pages/HomePage`, `components/*` (wordmark, language switch, field, error
state, sample badge, shell), `i18n/*` (`en.json` / `ar.json` + bootstrap), `theme/*`, `styles/*`,
`types/api.ts`, `test/setup.ts` and 7 test files (53 tests: session, envelope/errors, key parity, schemas,
landing map, login + OTP integration incl. return-to-route). `npm run typecheck`, `npm run build` and
`npm test` are clean. Verified live through the gateway: login → 200 with no `data.otp`; wrong password →
401 `invalid_credentials` (field `password`); `isDev: 1` → 200 with `data.otp {challengeId, code,
expiresAt, expiresInSeconds}`; `verify-otp` → 200; replayed code → 400 `otp_already_used`.

## Wave 1 — Application shell ✅

| ID | Item | What it delivers | State |
|---|---|---|---|
| FR-10 | Sidebar from `menu.ts` | One menu tree (`src/routes/menu.ts`: section → item → route → required permission) drives the sidebar groups, the breadcrumbs and the route-level 403 (`menuPermissionFor` read by `<RequirePermission>` in `router.tsx`); entries the user cannot read are hidden, never dead links. `/operations` is deliberately open to every signed-in staff member (its tiles self-gate); `/dashboard` (`clients.reports.read`) and `/kam` (`clients.read`) are gated | ✅ |
| FR-11 | Topbar | Breadcrumbs (Home › Section › Entry, ancestors linked), global search entry — an honestly disabled control with the gap tooltip until a cross-entity search endpoint exists — notification bell (`🚫 B7`: shows the gap chip, fetches nothing), language switch, user menu (name, employee code, sign out) | ✅ 🚫 |
| FR-12 | Permission helpers | `useAuth().can(permission)` stays the provider rule; `useCan(permission)` and `<Can permission fallback>` (`src/app/permissions.tsx`) wrap it for tiles and buttons and the three boards read `useCan`; route-level `<RequirePermission>` shows "not available for your role" + the missing code instead of a 403 wall; tile/button 403 copy comes from the same keys (never a sign-out) | ✅ |
| FR-13 | Shared widgets | `PageHeader`, `DataTable` (loading, shared empty state, error + retry, column-visibility menu that never hides the last column, server-side paging / sort passthrough), `KpiTile`, `StatusTag` (client / caseStage / caseStatus / insufficiency / band, unknown value falls back to the wire code), `EmptyState`, `ErrorState`, `MockBadge` (`Sample` chip). All three Wave 2 boards use `PageHeader` / `DataTable` / `StatusTag` | ✅ |
| FR-14 | Session lifecycle | Proactive refresh before `expiresAt` (`msUntilRefresh`, 60 s lead, re-armed after each rotation), `SessionWatch` idle guard (warning after 25 idle minutes with "Stay signed in", sign-out at 30, activity restarts the window), cross-tab sign-out through the `storage` event (`subscribeToSession`) | ✅ |
| FR-15 | Error & offline UX | `ErrorBoundary` keyed by pathname around the shell outlet, per-widget failure isolation + retry (query failure → `ErrorState` / `DataTable` `error`), `OfflineBanner` on `navigator.onLine` + the window's `online` / `offline` events, correlation id appended to 5xx copy by `queryErrorText` | ✅ |
| FR-16 | Accessibility baseline | Skip link to `#of-main` (AntD `Content` is the page's single `<main>` and the focus target), labelled nav landmark, `aria-expanded` on the sider toggle, labelled search and bell, keyboard-operable AntD menus and the idle dialog, AA palette from the theme tokens, `dir="rtl"` flip with the AntD locale | ✅ |

**Delivered slice (2026-12-17)** — source in `frontend/src`: `routes/menu.ts` (the one tree + `canOpen`,
`visibleMenu`, `menuPaths`, `menuItemFor`, `menuPermissionFor`, `breadcrumbTrail`),
`app/{permissions,sessionTiming,useOnline}`, `components/{PageHeader,EmptyState,StatusTag,DataTable,ErrorBoundary,OfflineBanner}`,
`components/layout/SessionWatch`, the rewritten `components/layout/AppShell` (collapsible sider from
`visibleMenu`, breadcrumbs from `breadcrumbTrail`, disabled search with the gap tooltip, B7 bell popover,
account menu), the menu-driven `app/router.tsx` (lazy page chunks per route) and the refreshed
`app/AuthProvider` (proactive refresh timer, storage-event session sync). The three Wave 2 boards were
retrofitted onto the shared widgets in the same pass (no raw `Table` / `Tag` on a dashboard any more).
Tests added: `routes/menu.test.ts`, `app/{permissions,sessionTiming}.test.*`, `components/{DataTable,StatusTag,ErrorBoundary,OfflineBanner,queryHelpers}.test.*`,
`components/layout/{AppShell,SessionWatch}.test.tsx` and a cross-tab sign-out case in `app/guards.test.tsx`
— `npm run typecheck`, `npm run build` and `npm test` are clean (160 tests, 23 files).

## Wave 2 — Dashboards ✅

There is **no dashboard endpoint** — a dashboard is a recipe of read calls
([04 · Login & Dashboards](14-Implementation-Guide/04-Login-and-Dashboards)). Each tile below is its own
roadmap item so a tile can be `✅` while its neighbour is still `🚫`.

**Delivered slice (2026-12-17)** — source in `frontend/src`: `modules/dashboard` (admin board + `hooks.ts`),
`modules/kam/pages/KamDashboardPage`, `modules/operations` (board + `hooks.ts`), `components/{KpiTile,GapTag,queryHelpers}`,
`services/{coreApi,operationsApi}` (the Wave 2 reads), `app/{guards,landing,router}` (`RequirePermission`, `navPathsFor`,
the three routes) and the permission-aware topbar navigation in `components/layout/AppShell`. Tests: `dashboard`,
`kam` and `operations` render suites plus the service tests — `npm run typecheck`, `npm run build` and `npm test` are
clean (91 tests, 13 files). Every partial or missing source is named (`GapTag` / `B*` hint) and no screen prints a
sample number: a tile with no endpoint renders `—`.

### 2.1 Admin dashboard — route `/dashboard` (permission `clients.reports.read`, + `audit.read` for the feed)

Primary source: `GET /api/v1/core/reports/onboarding` → `{draft, submitted, rejected, approved, published,
total, awaitingReview, liveWithUnpublishedChanges, activePackages, pricedCurrencies}`.

| ID | Dashboard item | Source | State |
|---|---|---|---|
| FR-DA-01 | **Total clients** KPI tile | report `total` | ✅ |
| FR-DA-02 | **Draft clients** KPI tile | report `draft` | ✅ |
| FR-DA-03 | **Awaiting KAM review** KPI tile | report `awaitingReview` | ✅ |
| FR-DA-04 | **Rejected clients** KPI tile | report `rejected` | ✅ |
| FR-DA-05 | **Approved clients** KPI tile | report `approved` | ✅ |
| FR-DA-06 | **Published clients** KPI tile | report `published` | ✅ |
| FR-DA-07 | **Live with unpublished changes** KPI tile | report `liveWithUnpublishedChanges` | ✅ |
| FR-DA-08 | **Recently updated clients** table | `GET /api/v1/core/clients?sort=updatedAt&direction=desc&pageSize=5`; the `onboardingStatus` column waits on `B4` and the card carries a `B4` gap tag | ✅ |
| FR-DA-09 | **Pending administrative actions** list | Four counted lines from the live report (`draft`, `awaitingReview`, `rejected`, `liveWithUnpublishedChanges`); the per-client "next action" column is `🚫 B3/B4`, so the card names the gap instead of printing sample rows | ✅ 🚫 |
| FR-DA-10 | **Client onboarding status** breakdown | report `draft / submitted / rejected / approved / published` with the share of `total` | ✅ |
| FR-DA-11 | **Recent activity** feed | `GET /api/v1/core/audit?pageSize=8` gated on `audit.read` (never requested without it) | ✅ |
| FR-DA-12 | **Quick actions** (add client, onboard client, invite user) | Buttons gated by `clients.write` / `users.write`; disabled with a Wave 3 / Wave 5 tooltip until those routes register | ✅ |
| FR-DA-13 | **Configuration coverage** tiles (active packages, priced currencies) | report `activePackages`, `pricedCurrencies` | ✅ |

### 2.2 KAM dashboard — route `/kam` (role `key_account_manager`, permission `clients.read`)

| ID | Dashboard item | Source | State |
|---|---|---|---|
| FR-DK-01 | **Awaiting my review** KPI tile | `GET /api/v1/core/reports/onboarding` `awaitingReview`; the whole report is organisation-wide (`🚫 B3`: not yet scoped to the signed-in KAM), the tile says so | ✅ 🚫 |
| FR-DK-02 | **Approved — configuration pending** KPI tile | report `liveWithUnpublishedChanges`; per-KAM scoping `🚫 B3` | ✅ 🚫 |
| FR-DK-03 | **Packages incomplete** KPI tile | `GET /api/v1/core/clients` + `GET /api/v1/core/client-packages` composition; server-side count is `🚫 B3`, so the tile renders `—` with the gap named — no sample figure | 🚫 |
| FR-DK-04 | **Pricing incomplete** KPI tile | `GET /api/v1/core/client-packages` + priced currencies; server-side count `🚫 B3`, tile renders `—` with the gap named | 🚫 |
| FR-DK-05 | **Ready for publication** KPI tile | Derived from report counters; exact rule lands with `🚫 B3`, tile renders `—` with the gap named | 🚫 |
| FR-DK-06 | **Published clients** KPI tile | report `published` | ✅ |
| FR-DK-07 | **My review queue** table — client, code, country, submitted date, status, next action | No queue endpoint exists (`🚫 B3`); the card names the gap instead of rendering sample rows | 🚫 |
| FR-DK-08 | **Recently actioned by me** list | `GET /api/v1/core/clients/{id}/audit` per client is the only trail today; cross-client "by me" is `🚫 B3/B4`, the card names the gap | 🚫 |

### 2.3 Operations dashboard — route `/operations` (any staff token; tiles gated per permission)

| ID | Dashboard item | Source | State |
|---|---|---|---|
| FR-DO-01 | **Total cases** KPI tile | `GET /api/cases?page=1&pageSize=1` → `totalCount`; only for the `CaseDeskRead` roles (`🚫 B14`) | ✅ 🚫 |
| FR-DO-02 | **Cases under validation** KPI tile | `GET /api/cases?stage=Pending&pageSize=1` → `totalCount` | ✅ |
| FR-DO-03 | **Insufficiency pending** KPI tile | `GET /api/insufficiencies?open=true` → `totals.open` | ✅ |
| FR-DO-04 | **Verification in progress** KPI tile | The roadmap's `status` filter is not bound by the list endpoint (`🚫 B6`), so the tile counts the live `InProgress` stage; one aggregate is still `🚫 B5` → composed from the filtered `totalCount` | ✅ 🚫 |
| FR-DO-05 | **Awaiting QA** KPI tile | `GET /api/insufficiencies?status=HandedToQa` (repeatable `status` filter) | ✅ |
| FR-DO-06 | **Completed cases** KPI tile | `GET /api/cases?open=false` → `totalCount` | ✅ |
| FR-DO-07 | **SLA pressure by band** tile | `GET /api/insufficiencies?open=true` → `totals.byBand` (Green/Amber/Red/Purple/Black) | ✅ |
| FR-DO-08 | **My worklist** table | `GET /api/cases?ownerAgentId={userId}&open=true&pageSize=25` | ✅ |
| FR-DO-09 | **Unassigned insufficiencies** triage column | `GET /api/insufficiencies?unassigned=true&open=true&pageSize=25` (host allows any staff token; shown on the board) | ✅ |
| FR-DO-10 | **Team caseload board** | `GET /api/v1/core/users?roleCode=validation_agent&pageSize=50` → `openCaseload` per row, gated on `users.read` | ✅ |
| FR-DO-11 | **Applications waiting on the applicant** table | `GET /api/cases?stage=Pending&page=1&pageSize=25` (the same read as FR-DO-02) | ✅ |
| FR-DO-12 | **Cases summary aggregate** (`/api/cases/summary`) | `🚫 B5` — one call instead of the per-tile filtered counts; blocked until the backend adds it, the board header names the gap | 🚫 |

### 2.4 Landing by role (FR-08 map)

| Role (`roleCodes`) | Land after sign-in on | First call |
|---|---|---|
| `admin` (or `isSuperAdmin`) | `/dashboard` → falls back to `/operations` if `clients.reports.read` is absent | `GET /api/v1/core/reports/onboarding` |
| `key_account_manager` | `/kam` | `GET /api/v1/core/reports/onboarding` |
| `team_leader` | `/operations` | `GET /api/core/users?role=validation_agent` |
| `validation_agent` | `/operations` | `GET /api/cases?ownerAgentId={sub}&open=true` |
| `imt_agent` | `/operations` | `GET /api/insufficiencies?open=true&sort=dueDate&order=asc` |
| `finance` | `/home` until Wave 7 (`🚫 B12` financial reports) | — |
| any other / no role | `/home` | — |

## Wave 3 — Client management

| ID | Item | Route | State |
|---|---|---|---|
| FR-CL-01 | All clients list — search, status, KAM filter, server paging/sort, row → workspace | `/clients` | ✅ (country is a live column; the host binds no country filter) |
| FR-CL-02 | `onboardingStatus` filter and `nextAction` column | `/clients` | ⬜ 🚫 B4 (the filter renders disabled beside its `B4` gap tag) |
| FR-CL-03 | Client workspace shell with 8 tabs and header summary | `/clients/:id` | ✅ (`?tab=` deep link; KAM assign `clients.kam`, activate/deactivate `clients.deactivate`) |
| FR-CL-04 | Overview tab | `/clients/:id` | ✅ (eight live counters + readiness summary) |
| FR-CL-05 | Basic information tab (edit `clients.write`) | `/clients/:id` | ✅ (name/address edit + country picker) |
| FR-CL-06 | Onboarding / workflow tab (status ladder, submit, review, history, publication) | `/clients/:id` | ✅ (ladder + configuration version always together; actions per permission) |
| FR-CL-07 | Packages tab (client packages, active flag, completeness) | `/clients/:id` | ✅ (adopt `packages.write`, author, retire) |
| FR-CL-08 | Pricing tab (per-currency prices) | `/clients/:id` | ✅ (set/remove price `prices.write` + package quote) |
| FR-CL-09 | Personal-data fields tab | `/clients/:id` | ✅ (add/edit/retire `personaldata.write`, include-retired) |
| FR-CL-10 | Checks tab (check definitions configured for the client) | `/clients/:id` | ✅ (adopt, update to latest, retire `checks.write`) |
| FR-CL-11 | Audit / history tab (`GET /api/v1/core/clients/{id}/audit`) | `/clients/:id` | ✅ (`clientaudit.read`; denied notice without it) |
| FR-CL-12 | Add Client wizard step 1 — Basic Info | `/clients/new` | ✅ |
| FR-CL-13 | Add Client wizard step 2 — Workflow Config | `/clients/new` | ✅ JSON composer + starter template 🚫 B2 (no visual ELSA designer) |
| FR-CL-14 | Add Client wizard step 3 — Check Config | `/clients/new` | ✅ (`checks.write` picker) |
| FR-CL-15 | Add Client wizard step 4 — Review | `/clients/new` | ✅ |
| FR-CL-16 | Add Client wizard step 5 — Save Draft / Submit | `/clients/new` | ✅ (`clients.onboarding.submit` for submit; save draft always) |
| FR-CL-17 | KAM actions — approve, reject (reason), publish, reject-publication | `/clients/:id` | ✅ (approve/reject with reason `clients.review`, publish `clients.publish`; no reject-publication route exists on the host) |
| FR-CL-18 | Publication snapshot viewer + trash/restore | `/clients/:id` | 🟡 🚫 B13 (live snapshot + fingerprint viewer; no trash/restore endpoint) |

## Wave 4 — Configuration & catalogues

| ID | Item | Route | State |
|---|---|---|---|
| FR-CF-01 | Packages catalogue list/create/edit | `/configuration/packages` | ⬜ |
| FR-CF-02 | Package → checks editor | `/configuration/packages/:id` | ⬜ |
| FR-CF-03 | Check definitions catalogue (per family) | `/configuration/checks` | ⬜ |
| FR-CF-04 | Check parameter editor (JSON + `DefinitionJson` hints) | `/configuration/checks/:id` | ⬜ 🚫 B9 |
| FR-CF-05 | Pricing catalogue (per client, per currency) | `/configuration/pricing` | ⬜ |
| FR-CF-06 | Personal-data field catalogue | `/configuration/personal-data` | ⬜ |
| FR-CF-07 | Client-scoped keywords | `/configuration/keywords` | ⬜ |
| FR-CF-08 | Countries and currencies masters | `/configuration/masters` | ⬜ |
| FR-CF-09 | Workflow definitions catalogue + JSON editor | `/configuration/workflows` | ⬜ 🚫 B2 (visual designer) |
| FR-CF-10 | Issuing authorities / accreditors | `/configuration/authorities` | ⬜ 🚫 B12 |
| FR-CF-11 | Attachment templates | `/configuration/attachments` | ⬜ 🚫 B12 |
| FR-CF-12 | Survey templates | `/configuration/surveys` | ⬜ 🚫 B12 |

## Wave 5 — Users, roles & organisation

| ID | Item | Route | State |
|---|---|---|---|
| FR-UM-01 | Users list — filters (role, status, office, team), search, paging | `/users` | ⬜ |
| FR-UM-02 | Create / edit user | `/users/new`, `/users/:id` | ⬜ |
| FR-UM-03 | Deactivate / reactivate (`users.deactivate`) | `/users/:id` | ⬜ |
| FR-UM-04 | Reset password / force change | `/users/:id` | ⬜ |
| FR-UM-05 | Roles catalogue (read) | `/access/roles` | ⬜ |
| FR-UM-06 | Role → permission editor (`roles.write`) | `/access/roles/:id` | ⬜ |
| FR-UM-07 | Organisation tree — departments, offices, teams | `/organisation` | ⬜ |
| FR-UM-08 | Teams and members | `/organisation/teams` | ⬜ |
| FR-UM-09 | Per-office calendars and holidays | `/organisation/calendars` | ⬜ |
| FR-UM-10 | "Reporting to" manager field | `/users/:id` | ⬜ 🚫 B11 |
| FR-UM-11 | Applicant accounts administration | `/applicants` | ⬜ 🚫 B12 |

## Wave 6 — PSV operations

| ID | Item | Route | State |
|---|---|---|---|
| FR-OP-01 | Case list with stage/status/owner filters | `/cases` | ⬜ |
| FR-OP-02 | Case workspace shell + header (`portalStatus` branch) | `/cases/:id` | ⬜ |
| FR-OP-03 | Check panel (education / employment / certification) | `/cases/:id` | ⬜ |
| FR-OP-04 | Validation actions (approve check / raise insuff) | `/cases/:id` | ⬜ |
| FR-OP-05 | Insufficiency loop — raise, follow-up 1/2, resolve, return | `/cases/:id` | ⬜ |
| FR-OP-06 | Evidence viewer (documents, hashes, links) | `/cases/:id` | ⬜ |
| FR-OP-07 | SLA rings (`elapsed`/`band` rendered, never recomputed) | `/cases/:id` | ⬜ |
| FR-OP-08 | QA hand-off and outcome | `/cases/:id` | ⬜ |
| FR-OP-09 | Case notification history | `/cases/:id` | ⬜ |
| FR-OP-10 | Assignment & caseload actions (assign, reassign, unassign) | `/cases` | ⬜ |
| FR-OP-11 | Notification templates list + editor | `/messaging/templates` | ⬜ 🚫 B7 (route not proxied yet) |
| FR-OP-12 | Queue-only work views (assignment, verification, QA queues) | `/queues/*` | ⬜ 🚫 B6 |

## Wave 7 — Audit, reports, master data, system

| ID | Item | Route | State |
|---|---|---|---|
| FR-AD-01 | Audit log explorer (filters, actor, entity, diff viewer) | `/audit` | ⬜ |
| FR-AD-02 | Onboarding report page (full report + drill-down) | `/reports/onboarding` | ⬜ |
| FR-AD-03 | Financial reports | `/reports/finance` | ⬜ 🚫 B12 |
| FR-AD-04 | Lookup / reference-data administration | `/admin/lookups` | ⬜ |
| FR-AD-05 | Global personal-data & pricing catalogue | `/admin/catalogues` | ⬜ 🚫 B8 |
| FR-AD-06 | Background-jobs dashboard (Hangfire) | `/admin/jobs` | ⬜ 🚫 B12 |
| FR-AD-07 | Service health tiles (gateway + host `/health`) | `/admin/system` | ⬜ |
| FR-AD-08 | My notifications inbox | `/inbox` | ⬜ 🚫 B7 |

## Cross-cutting items

| ID | Item | State |
|---|---|---|
| FR-X-01 | **Data modes** — `VITE_DATA_MODE=live\|mixed\|mock`; any sample-backed widget wears a `Sample` chip (`MockBadge`) and names its `B*` gap. A silent fallback is a defect | ✅ |
| FR-X-02 | Widget states — skeleton, empty, error + retry, 403 "not available for your role" for every tile and table | 🟡 (`KpiTile` + `DataTable` / `EmptyState` / `ErrorState` ship skeleton / empty / error + retry / 403 copy from `queryErrorText`; all Wave 2 boards use them and the shared widgets are ready for Waves 3–7) |
| FR-X-03 | Tests — unit for schemas, session and error mapping; component smoke per form; route smoke per registered screen | 🟡 (160 tests in 23 files: Wave 0 unit/integration, Wave 1 menu / shell / widget / session-timing suites, Wave 2 service reads and dashboard render suites; per-screen tests arrive with each wave) |
| FR-X-04 | Accessibility — labels, focus order, AA contrast, keyboard dialogs | ✅ (Wave 1 baseline: skip link, single `<main>` landmark, labelled controls, keyboard AntD menus / dialog, AA token palette; no automated axe run yet) |
| FR-X-05 | Performance — route-level code splitting, query `staleTime`, table virtualization above 200 rows | 🟡 (pages load through dynamic `import()` per route (`AdminDashboardPage` 35 kB, `OperationsDashboardPage` 8.6 kB, `KamDashboardPage` 2.1 kB, `HomePage` 12 kB chunks); the shared vendor chunk is still 1.08 MB raw / 342 kB gzip; queries carry `staleTime`; virtualization above 200 rows still ⬜) |
| FR-X-06 | Security — no token/OTP/password in DOM, console or URL; `localStorage` only on "remember me"; OTP code never rendered | ✅ |
| FR-X-07 | i18n parity gate — `en` and `ar` key sets must match (test) | ✅ |
| FR-X-08 | Polling policy — lists 30–60 s while focused, detail 15–30 s, paused when hidden | ⬜ |
| FR-X-09 | Layout breakpoints — desktop first (≥1280), collapses to 1024 tablet, no phone layout for back-office | ⬜ (the shell sider auto-collapses below `lg`; no dedicated 1024 layout pass yet) |
| FR-X-10 | Error observability — correlation id surfaced on 5xx with copy-to-clipboard | 🟡 (the correlation id is appended to every 5xx message by `queryErrorText`; copy-to-clipboard is not built) |

## Backend gaps this front-end depends on

| Gap | Missing capability | Effect on the roadmap |
|---|---|---|
| B1 | No CORS / static hosting on the gateway | Dev uses the Vite proxy `/api` → `:5080`; production must serve the built SPA from the gateway origin under `/` |
| B2 | Elsa API and studio not exposed (`Workflows:Enabled=false`, no `/elsa` route) | FR-CF-09 and the FR-CL-13 wizard step are a lookup + JSON composer (`WorkflowComposer`, starter template, client-side mirror of `WorkflowDefinitionRules`); no visual designer |
| B3 | No KAM review queue / readiness endpoint | FR-DK-01 … FR-DK-08, FR-DA-09 rely on badged samples for per-KAM and "next action" slices |
| B4 | Client list lacks `onboardingStatus` filter and `nextAction` | FR-CL-02 (the filter renders disabled with the `B4` gap tag), FR-DA-08 filter column |
| B5 | No `/api/cases/summary` aggregate | FR-DO-04, FR-DO-12 compose per-filter counts |
| B6 | `/api/cases` filter set is limited; no assignment / verification / QA queue routes | FR-OP-12 |
| B7 | `/api/notification-templates` not routed; no "my notifications" endpoint | FR-OP-11, FR-AD-08, FR-11 bell |
| B8 | No global personal-data / pricing catalogue endpoint | FR-AD-05 |
| B9 | `DefinitionJson` is opaque — no form-schema contract | FR-CF-04 is a JSON editor with guidance, not generated forms |
| B10 | Role slugs `super_admin`, `verification_agent`, `qa_user`, `reporting_user` do not exist | UI gates on permissions and the existing slugs (`admin`, `key_account_manager`, `validation_agent`, `imt_agent`, `team_leader`, `finance`, `pro`, `applicant`, `integration`, `internal`) — never on a missing slug |
| B11 | No "Reporting To" manager field on users | FR-UM-10 |
| B12 | No backend for issuing authorities, attachment templates, surveys, financial reports, drafts/trash, applicant accounts, Hangfire | FR-CF-10 … FR-CF-12, FR-AD-03, FR-AD-06, FR-UM-11 |
| B13 | No soft-delete / trash | FR-CL-18 snapshot viewer is live; trash/restore has no endpoint |
| B14 | `GET /api/cases` requires the `CaseDeskRead` policy (`validation_agent`, `admin`, `key_account_manager`); `team_leader` and `imt_agent` get a 403 | FR-DO-01/02/04/06/08/11 gate the case tiles on the policy's roles (`canReadCaseDesk`) and show the insufficiencies board to the other roles |

## Conventions and guardrails

1. **One menu tree.** `menu.ts` is the only place a route, its label and its required permission are
   declared; sidebar, breadcrumbs and 403s read it.
2. **Envelope rules.** `/api/v1/core/**` answers `{success,message,data}` / `{success,message,errors[]}`
   and the client unwraps it; engine lists answer bare pages (`items`, `page`, `pageSize`, `totalCount`,
   `totalPages`, `hasNext`). One helper per shape, no ad-hoc parsing in components.
3. **Tokens are storage, not UI.** Nothing renders or logs them. Sign-out calls
   `POST /api/v1/core/auth/logout` with the refresh token and clears storage even if the call fails.
4. **Labels, not codes.** Enum values from the wire (`PendingActionRequired`, `FollowUp2Issued`, …) are
   shown through i18n label maps; raw enum text never reaches a heading.
5. **Clock arithmetic is the server's.** `elapsed`, `band`, `dueAt`, `remainingDays` are rendered, never
   recomputed ([rule 6](14-Implementation-Guide/04-Login-and-Dashboards#rules-that-apply-to-every-recipe)).
6. **No silent mock.** Sample data is badged and traceable to a `B*` gap.

## Definition of done (per item)

The route is registered and guarded; it calls a live endpoint — or shows a badged sample naming its
`B*` gap; `en` and `ar` strings exist; loading / empty / error / 403 states exist; the permission gate is
declared in `menu.ts`; a unit or smoke test covers it; this page says ✅ with the wave's changelog row.

## Out of scope for this SPA

- The applicant portal and the PRO / corporate portal — separate front-ends served under
  `/api/v1/core/applicant` and the applicant guides (chapters 13 and 14); they get their own sign-in
  screens mapped by subdomain, so the staff `/login` carries no user-type selector.
- The SCE portal — external system.
- Elsa Studio — until B2 is closed, no browser-reachable designer exists.
- Dark theme, mobile-first layouts.

## Change log

| Date | Change |
|---|---|
| 2026-12-17 | Page created. Wave 0 (FR-01 … FR-09) marked ✅ with the first delivered slice; every Wave 2 dashboard tile registered as its own item (FR-DA-01 … FR-DA-13, FR-DK-01 … FR-DK-08, FR-DO-01 … FR-DO-12); waves 3–7 and cross-cutting items registered as ⬜; backend gaps B1–B13 attached |
| 2026-12-17 | Wave 0 slice delivered and verified: `frontend/` source + 53 tests (typecheck, build, tests clean); live smoke through the gateway confirmed the login contract, `isDev: 1` echo (tokens **and** `data.otp`), `verify-otp` and `otp_already_used` replay. FR-X-03 raised to 53 Wave 0 tests; FR-X-05 notes the Wave 0 bundle size (code splitting with the Wave 1 router). Getting Started and `frontend/README.md` document how to run the SPA on `:5173` |
| 2026-12-17 | FR-06 amended per product direction: the user-type selector is gone from `/login`; the screen is the internal console only and sends `userType: "Internal"`. PRO / Applicant sign-in will be separate screens mapped by subdomain (54 tests) |
| 2026-12-17 | Wave 2 delivered: `/dashboard` (FR-DA-01 … FR-DA-13 ✅; FR-DA-09 partial 🚫 B3/B4), `/kam` (FR-DK-01/02/06 ✅ with the B3 scoping gap named, FR-DK-03/04/05/07/08 🚫) and `/operations` (FR-DO-01 … FR-DO-11 ✅; FR-DO-04 partial 🚫 B5/B6, FR-DO-12 🚫 B5). Gaps render `—` or a gap name, never sample rows; quick actions stay disabled until Wave 3 / Wave 5. Added gap B14 (`CaseDeskRead` roles on `GET /api/cases`). Topbar gains the permission-aware navigation from `navPathsFor`, and sign-in now lands on the role's dashboard (85 tests, typecheck and build clean) |
| 2026-12-17 | Route-guard tests added (`app/guards.test.tsx`, 6 tests against the real `AuthProvider`): `RequirePermission` passes with the code or a super admin and shows the role notice naming the missing code otherwise; `RequireAuth` bounces anonymous visitors; `RequireGuest` forwards signed-in users to their landing board. FR-12 raised to 🟡 (route-level `RequirePermission` shipped), FR-X-02/FR-X-03 notes refreshed (91 tests, 13 files) |
| 2026-12-17 | Wave 1 delivered: FR-10 … FR-16 ✅ (FR-11 🚫 on B7 for the bell). One menu tree in `src/routes/menu.ts` drives the sidebar, breadcrumbs and the 403 guard; the shell gains a collapsible sider, breadcrumbs, the disabled-with-gap search and the B7 bell popover; `useCan` / `<Can>` wrap `can()`; shared `PageHeader` / `DataTable` / `StatusTag` / `EmptyState` / `ErrorBoundary` / `OfflineBanner` land and the three Wave 2 boards are retrofitted onto them; `SessionWatch` supplies the idle warning / sign-out and `AuthProvider` rotates the token 60 s before `expiresAt` and follows the `storage` event across tabs; pages load as lazy route chunks. Wave 2's six `🚫` tiles (FR-DK-03/04/05/07/08 on B3, FR-DO-12 on B5) stay blocked, so Wave 2 shows 27 / 33. FR-X-04 ✅ (a11y baseline), FR-X-05 / FR-X-10 🟡. 160 tests in 23 files; typecheck, build and tests clean |
| 2026-12-17 | Wave 3 delivered: `/clients` (FR-CL-01, server paging/sort, search + status + KAM filters; the onboarding filter renders disabled with `B4`), `/clients/:clientId` (FR-CL-03 … FR-CL-11, FR-CL-17: 8 tabs with `?tab=` deep links, header status tags, KAM assign `clients.kam`, activate/deactivate `clients.deactivate`, and the `clientaudit.read` gate on the audit tab) and `/clients/new` (FR-CL-12 … FR-CL-16: 5-step wizard, submit gated on `clients.onboarding.submit`). `WorkflowLookup` (cards + search + All/Published/Retired) and `WorkflowComposer` (JSON editor, starter template, client-side mirror of `WorkflowDefinitionRules` in `workflowRules.ts`) are shared with Wave 4; the composer carries the `B2` gap tag. FR-CL-18 is 🟡: the snapshot viewer reads the live publication, trash/restore stays blocked on `B13`. New `clientsApi` / `catalogueApi`, Wave 3 contract types, `status.onboarding` / `status.configuration` tags and en/ar copy (545 keys each). FR-CL-13 needs no designer until B2 closes. 185 tests in 27 files; typecheck, build and tests clean |


