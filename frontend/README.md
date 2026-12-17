# OptimaFY back-office SPA

React 18 + TypeScript (strict) + Vite + Ant Design 5, TanStack Query, React Hook Form + Zod,
i18next (English / العربية, RTL). This is the staff console; the roadmap lives in
[`docs/wiki/17-Frontend-Roadmap.md`](../docs/wiki/17-Frontend-Roadmap.md).

## Wave status

| Wave | Scope | Status |
| ---- | ----- | ------ |
| 0 | Login (FR-01…FR-09), auth/session/i18n/theme foundations | shipped |
| 1 | Shell: sidebar from `menu.ts`, breadcrumbs, topbar, shared widgets, session/offline UX (FR-10…FR-16) | shipped — the bell states the B7 gap instead of fetching notifications; global search is disabled until a cross-entity endpoint exists |
| 2 | Dashboards (`/dashboard`, `/kam`, `/operations`) | shipped — admin and operations boards live; KAM slices that need the review queue (B3) render `—` with the gap named |
| 3 | Clients (`/clients`, `/clients/:clientId`, `/clients/new`) | shipped — list, 8-tab workspace and 5-step wizard live. The onboarding-status filter is disabled with the `B4` gap tag; the workflow composer is JSON + starter template (no visual designer, `B2`); the publication snapshot viewer is live but trash/restore waits on `B13` |

## Prerequisites

- Node 20+ (npm).
- Local infra and hosts from [`docs/wiki/02-Getting-Started.md`](../docs/wiki/02-Getting-Started.md):
  `./scripts/dev-up.sh`, then OptimumCore on `:5087` and the Gateway on `:5080`.
  The backend configures no CORS, so the browser only ever talks to the Vite origin and the dev
  server proxies `/api` and `/health` to the gateway.

## Run

```bash
npm install
npm run dev        # http://localhost:5173/login
```

Seeded administrator: employee code `EMP-1001`, password `OptimaFY#2026`.

`/login` is the internal staff console only — it always sends `userType: "Internal"` and has no
user-type selector. PRO and Applicant sign-in are separate screens mapped by subdomain.

| Script | What it does |
| ------ | ------------ |
| `npm run dev` | Vite dev server on `:5173` with the `/api` → gateway proxy |
| `npm run build` | `tsc --noEmit` then the production bundle in `dist/` |
| `npm run typecheck` | `tsc --noEmit` only |
| `npm test` | Vitest (jsdom) once; `test:watch` for watch mode |
| `npm run preview` | Serve `dist/` on `:4173` |

## Environment

Committed defaults live in `.env`; override locally in `.env.local` (git-ignored). Nothing secret
belongs in either file — tokens live in browser storage, never in configuration.

| Variable | Default | Meaning |
| -------- | ------- | ------- |
| `VITE_APP_NAME` | `OptimaFY` | Product name shown in the UI |
| `VITE_DATA_MODE` | `mixed` | `live` / `mixed` / `mock`. Sample-backed widgets are badged and name the blocking gap `B*`; there is no silent fallback |
| `VITE_DEV_OTP_STEP` | `false` | `true` enables the second sign-in step (see below) |
| `VITE_DEV_PROXY_TARGET` | `http://localhost:5080` | Gateway the dev server proxies `/api` to (read by `vite.config.ts`) |

### The optional OTP step

`VITE_DEV_OTP_STEP=false` (default): the password step is the whole sign-in, the host answers with
tokens only, and the SPA lands the user on their route.

`VITE_DEV_OTP_STEP=true`: the SPA sends `isDev: 1` with the password. On a host with
`OptimumCore:Auth:AllowDevOtpResponse=true` the response carries tokens **and** a freshly issued
challenge in `data.otp` (`challengeId`, `code`, `expiresAt`, `expiresInSeconds`). Because a challenge
is present, the SPA opens `/login/verify` (FR-06) and only stores the session after
`POST /api/v1/core/auth/verify-otp` succeeds. The code is never rendered, logged, or put in a URL —
read it from the network response while wiring the step up. A replayed code answers
`otp_already_used`. On a host without the flag the login answers `dev_otp_not_enabled`.

## Security behaviour

- The access/refresh tokens are stored per the remember-me box: `localStorage` when checked,
  `sessionStorage` otherwise. They are never rendered, logged, or placed in a URL.
- Every request carries a fresh `X-Correlation-Id`; a `401` triggers one single-flight refresh
  retry, and a failed refresh clears the session and returns to `/login`.
- Server error codes (`invalid_credentials`, `account_locked`, `otp_expired`, …) are mapped to
  bilingual copy in `src/i18n/locales/*.json`; an unknown code falls back to the host's message.
- The one-time code input accepts six digits only and is never echoed back.
- `RequireGuest` remembers the attempted route and returns there after sign-in (FR-08).

## Layout

```
src/
  app/            App root, router (lazy routes), AuthProvider (token rotation, storage-event sync),
                  route guards, landing map, permission wrappers (useCan / <Can>), session timing
                  rules, useOnline hook
  components/     shared UI (wordmark, language switch, field, error state, sample badge, KpiTile,
                  GapTag, query helpers, PageHeader, EmptyState, StatusTag, DataTable,
                  ErrorBoundary, OfflineBanner, layout/{AppShell, SessionWatch})
  config/         env reader (build-time only)
  i18n/           i18next bootstrap + en/ar locale JSON (key parity is tested)
  modules/        auth/ (pages, zod schemas, error mapping), home/ (fallback landing),
                  dashboard/ (admin board + hooks), kam/ (KAM board), operations/ (board + hooks),
                  clients/ (list page, 8-tab workspace + tabs/, 5-step wizard, hooks.ts with
                  per-module query keys + mutations, components/{WorkflowLookup,WorkflowComposer},
                  workflowRules.ts mirroring the host's authoring contract)
  routes/         menu.ts — the one menu tree (sections, entries, permissions, breadcrumbs)
  services/       session store, axios instance + envelope handling, auth API, Wave 2 reads
                  (coreApi, operationsApi), Wave 3 clients/catalogue APIs (clientsApi, catalogueApi)
  styles/         design tokens (CSS variables) and global CSS
  test/           Vitest setup (jsdom polyfills, storage shim)
  theme/          design tokens (TS) + Ant Design theme
  types/          V1 contract types
```

## Tests

`npm test` runs 185 tests in 27 files: session storage/expiry, envelope/error mapping, en/ar key
parity, zod schemas, role → landing map, the Wave 2 service reads, an integration test of the login +
OTP flow (including the return-to-attempted-route guard), route-guard tests (`RequirePermission` /
`RequireAuth` / `RequireGuest` against the real `AuthProvider`, plus cross-tab sign-out through the
`storage` event), the menu tree (`routes/menu.test.ts`), the shell (`components/layout/AppShell.test.tsx`
— visible entries, breadcrumbs, navigation, disabled search, B7 bell, sign-out), the idle guard
(`SessionWatch`), the shared widgets (`DataTable`, `StatusTag`, `ErrorBoundary`, `OfflineBanner`,
`queryHelpers`), `useCan` / `<Can>`, the session timing rules, and render suites for the three
dashboards (tile values, permission-gated queries that never fire without the code, and the gap copy
that replaces sample rows). Wave 3 adds `workflowRules.test.ts` (the client-side mirror of
`WorkflowDefinitionRules`) and render suites for the client list (server params, the disabled `B4`
onboarding filter + gap tag, `clients.write` / `clients.kam` gating), the workspace (8 tabs via
`?tab=`, the `B13` snapshot viewer, the `clientaudit.read` gate on the audit tab) and the wizard
(step validation, `clients.onboarding.submit` gating, and the create → bind → submit sequence).

Two environment notes for anyone extending the tests:

- **Node 26** exposes an unusable global `localStorage` unless started with `--localstorage-file`,
  which stops Vitest's jsdom environment from installing its own. `src/test/setup.ts` therefore
  installs in-memory `Storage` shims when they are missing.
- **Ant Design 5.29** `Input` forwards an imperative handle (`focus`, `blur`, …) rather than the DOM
  node, which breaks RHF's ref-based `register()` value read. Every Ant Design field goes through
  `<Controller>` — see `src/modules/auth/pages/LoginPage.tsx`.
