# Gateway — front-end implementation guide

> **Engine:** `OptimaFY.Gateway` (YARP) · **Base URL for every call** · **Direct host:** `http://127.0.0.1:5080` ·
> **IIS site:** `OptimaFY-Gateway` (UAT)
>
> The browser talks to the gateway and nothing else. It forwards to the engine that owns the path, so the
> SPA has **one origin** — which matters, because there is no CORS configuration in this release.

## Configuration for the SPA

```bash
# .env.development
VITE_API_BASE=http://localhost:5080

# .env.uat  (whatever the UAT server's gateway binding is)
VITE_API_BASE=http://uat-optimafy:5080
```

Rules:

- **One base URL, path prefixes as documented.** Never call an engine port from the browser: in UAT the
  engine ports are internal, and from a laptop they will simply fail.
- **Serve the SPA from the same origin** as the gateway (IIS virtual directory, or the gateway proxying the
  static site). Cross-origin calls fail at preflight because no `Access-Control-Allow-Origin` is emitted.
  If the SPA must live on another host, CORS has to be added to the backend first — it is not a front-end
  setting.
- **Forward the bearer token as-is.** The gateway passes `Authorization` through; each engine validates
  the signature itself, so a token minted by OptimumCore works on every route.
- **Send `X-Correlation-Id`** (a UUID per request) and keep the value the response echoes: it is how the
  backend log is searched when a tester reports "it failed".

## Routing table

| Path prefix | Engine | Port |
|---|---|---|
| `/api/cases/{**catch-all}` | CaseEngine | 5081 |
| `/api/spokes/{**catch-all}` | SpokeEngine | 5082 |
| `/api/insufficiencies/{**catch-all}` | InsuffEngine | 5083 |
| `/api/sla/{**catch-all}` | CaseSlaEngine | 5084 |
| `/api/notifications/{**catch-all}` | NotificationEngine | 5085 |
| `/api/auth/{**catch-all}` | OptimumCore | 5087 |
| `/api/agents/{**catch-all}` | OptimumCore | 5087 |
| `/api/core/{**catch-all}` | OptimumCore | 5087 |

`GET /gateway/routes` is **anonymous** and returns the live table — the quickest way to confirm that a
fresh environment is wired correctly:

```json
{
  "gateway": "OptimaFY",
  "routes": [
    { "name": "auth", "path": "/api/auth/{**catch-all}", "cluster": "optimum-core" },
    { "name": "cases", "path": "/api/cases/{**catch-all}", "cluster": "case-engine" },
    { "name": "core", "path": "/api/core/{**catch-all}", "cluster": "optimum-core" }
  ]
}
```

Two paths that are **not** routed, because they belong to the gateway itself:

| Path | What it is |
|---|---|
| `/health/live`, `/health/ready` | the gateway's own probes |
| `/swagger` | the gateway's Swagger UI (each engine also serves its own) |
| `/gateway/routes` | the table above |

`/api/notification-templates` is served by NotificationEngine but there is no dedicated route for it: it
falls through to no cluster. Call it on the notification-engine host (or add a route). **Known gap** — see
the note below.

## Reading a gateway error

| Response | Meaning | What the SPA should do |
|---|---|---|
| `502 Bad Gateway` | The engine is down or its app pool is stopped | Back off, show "service unavailable", retry with jitter |
| `504 Gateway Timeout` | The engine accepted the request but did not answer in time | Retry once for a read; never auto-retry a command |
| `404` with an HTML body | The path did not match any route | A typo in the path, or a route that does not exist yet |
| `200` with HTML | The request hit IIS, not the gateway (default site) | Wrong port/host in `VITE_API_BASE` |
| `401` / `403` with an empty body | Engine rejected the token/claims | Re-issue the token (401) or hide the action (403) |

A `502` from one prefix while the others work is always the owning engine's site, not the gateway: check
`Get-WebAppPoolState -Name OptimaFY-<Engine>` on the server (see
[Deployment](11-Deployment#step-w6--harden-before-handing-uat-to-testers)).

## What the gateway does not do

- **No aggregation.** There is no "case 360" route that fans out; the SPA composes case + spokes + SLA +
  insufficiencies + notifications with parallel requests.
- **No caching and no response rewriting.** ETags, `Cache-Control` and compression come from each engine
  (IIS adds static/dynamic compression for the SPA itself).
- **No rate limiting.** Do not build a UI that depends on one; if you need throttling, it belongs in the
  IIS/proxy layer.
- **No CORS** (see above).

## A parallel load helper

The case screen needs five calls; fire them together and fail soft, because a missing SLA or notification
history is not a reason to blank the page:

```ts
const [caseFile, spokes, insufficiencies, timers, messages] = await Promise.all([
  command<CaseResponse>(`/api/cases/${caseId}`, token),
  page<never>(`/api/spokes/case/${caseId}`, token).catch(() => []),
  page<never>(`/api/insufficiencies/case/${caseId}`, token).catch(() => []),
  page<never>(`/api/sla/${caseId}`, token).catch(() => []),
  page<never>(`/api/notifications/case/${caseId}`, token).catch(() => []),
])
```

(The three array endpoints return bare arrays, so read them with a plain `fetch` + `response.json()`; the
`page()` helper above is only shown to keep the example short.)

## Known gaps to design around

- **`/api/notification-templates` is not routed.** There is no `notification-templates` entry in
  `ReverseProxy:Routes`, so through the gateway that path matches nothing. Until the route is added, the
  template admin screen must be served by NotificationEngine's own host, or the route must be added to
  `appsettings.<Env>.json` on the gateway:

  ```json
  "notification-templates": {
    "ClusterId": "notification-engine",
    "Match": { "Path": "/api/notification-templates/{**catch-all}" }
  }
  ```

- **No CORS.** Serve the SPA from the gateway origin.
- **Swagger is exposed on every host.** Block `/swagger` at the gateway/proxy for shared environments.
