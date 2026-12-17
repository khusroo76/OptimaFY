# 09 · Client Management & Configuration — front-end guide

> **Engine:** `OptimaFY.OptimumCore` · **Gateway prefix:** `/api/v1/core` · **Direct host (internal):**
> `http://127.0.0.1:5087` · **Swagger:** `/swagger`
>
> What this module is: the client master, who owns each client, which workflow a client runs, which
> checks it has adopted, and the global design catalogues those are copied from. Everything the BRD calls
> "client configuration" is on this page, endpoint by endpoint, with the states the UI must render.
>
> The design rationale — the authoring/materialisation split, why a client gets a copy rather than a
> pointer, the versioning lifecycle — is in [13 · OptimumCore](../13-OptimumCore#client-master-and-configuration).
> This page is the contract the SPA is built against.
>
> **Scope.** This chapter is the client master, the workflow binding, check adoption and the design
> catalogues. The packages and per-currency prices a client sells on are
> [10 · Packages & Check Intake](10-Packages-and-Check-Intake); the onboarding ladder that releases the
> configuration is [11 · Client Onboarding](11-Client-Onboarding). A client screen needs all three.

## Permission matrix — build the nav from these

Every route below is `RequirePermission`, so **the token's `permission` claims are the source of truth**
for which buttons and which menu entries exist. Do not infer rights from the role name.

| Capability | Permission | `admin` | `key_account_manager` | `team_leader` |
|---|---|---|---|---|
| List and read clients | `clients.read` | yes | **yes** | yes |
| Register / edit a client | `clients.write` | yes | **yes** | no |
| Activate / deactivate a client | `clients.deactivate` | yes | no | no |
| Move a client to another KAM · read the KAM picker | `clients.kam` | yes | no | no |
| Bind/migrate a client's workflow | `clients.caseflow` | yes | **yes** | no |
| Adopt/retire a check · validate check data | `checks.write` | yes | **no** | yes |
| Read the workflow catalogue | `workflows.read` | yes | **yes** | yes |
| Author/publish a workflow version | `workflows.write` | yes | no | yes |
| Read the check catalogue | `checks.read` | yes | **yes** | yes |
| Author/publish a check version | `checks.write` | yes | no | yes |
| Packages and prices ([10](10-Packages-and-Check-Intake)) | `packages.write` / `prices.write` | yes | **yes** | no |
| Onboarding submit / review / publish ([11](11-Client-Onboarding)) | `clients.onboarding.submit` / `clients.review` / `clients.publish` | yes | **yes** | review only |
| Personal-data fields ([11](11-Client-Onboarding)) | `personaldata.write` | yes | **yes** | no |
| Country and currency masters ([11](11-Client-Onboarding)) | `lookups.read` / `lookups.write` | yes | read only | read only |
| Client audit trail · onboarding dashboard ([11](11-Client-Onboarding)) | `clientaudit.read` / `clients.reports.read` | yes | **yes** | yes |

`validation_agent` and `imt_agent` hold only `users.read`, `org.read`, `lookups.read` and `clients.read`:
their client screens are read-only, so hide every write control rather than letting them reach a 403.

The key account manager is the **author of its clients' configuration**: it registers and edits the client,
binds the workflow, offers packages and prices them, keeps the personal-data fields, submits the record for
review and publishes it. Two things it may **not** do — move a client between owners or deactivate it
(`clients.kam`, `clients.deactivate`), and adopt a check or author a catalogue definition (`checks.write`),
which stays with the team leader and the administrator. The practical consequence: **a KAM can build a
package only from checks somebody else has already adopted.**

## Screen map

| Screen | Routes it needs |
|---|---|
| **Clients** (list + filters) | `GET /api/v1/core/clients`, `GET /api/v1/core/key-account-managers` (for the owner filter) |
| **Client detail / edit** | `GET` · `PUT /api/v1/core/clients/{clientId}`, `PATCH …/activate`, `PATCH …/deactivate`, `PUT …/key-account-manager` |
| **Client configuration** | `GET /api/v1/core/clients/{clientId}/configuration?includeHistory=true`, `PUT …/caseflow`, `POST` · `DELETE …/checks`, `POST …/checks/{checkCode}/validate` |
| **Workflow catalogue** | `GET` · `POST /api/v1/core/workflow-definitions`, `GET` · `POST …/{definitionId}/versions` |
| **Check catalogue / builder** | `GET` · `POST /api/v1/core/check-definitions`, `GET` · `POST …/{checkDefinitionId}/versions` |
| **Client packages + price list** ([10](10-Packages-and-Check-Intake)) | `GET` · `POST` · `PUT` · `DELETE /api/v1/core/clients/{clientId}/packages`, `POST …/packages/adopt`, `PUT` · `DELETE …/packages/{packageId}/prices/{currencyCode}`, `POST …/packages/quote` |
| **Package catalogue** ([10](10-Packages-and-Check-Intake)) | `GET` · `POST /api/v1/core/check-packages`, `GET …/{packageId}`, `POST …/{packageId}/versions` |
| **Onboarding record + review** ([11](11-Client-Onboarding)) | `GET /api/v1/core/clients/{clientId}/onboarding`, `POST …/submit`, `GET …/review`, `POST …/approve`, `POST …/reject`, `POST …/publish` |
| **Client history · personal data · lookups** ([11](11-Client-Onboarding)) | `GET /api/v1/core/clients/{clientId}/audit`, `GET` · `POST` · `PUT` · `DELETE …/personal-data`, `GET /api/v1/core/lookups/countries`, `…/currencies` |

## The envelope

Every v1 route answers the v1 envelope — **not** the v0 `{ success, status, value }` the case routes use:

```json
{ "success": true, "message": "OK", "data": { }, "errors": null }
```

```json
{
  "success": false,
  "message": "One or more validation errors occurred.",
  "data": null,
  "errors": [ { "field": "clientCode", "code": "validation_failed", "message": "A client code is 2-10 letters, digits or dashes." } ]
}
```

`errors[].field` is the **camelCase JSON name** the form collects (`clientCode`, not `ClientCode`), so
you can attach messages to inputs directly. `errors[].code` is the stable token — branch on it, never on
`message`.

Paged reads return `{ items[], pagination{ pageNumber, pageSize, totalRecords, totalPages } }` inside
`data`. Build the pager from `pagination`, and clamp `pageSize` to 200 yourself: the server silently
falls back to 25 when you send something out of range.

## §G — endpoint catalogue

### Client master

| Method | Path | Permission | Body / query |
|---|---|---|---|
| `GET` | `/api/v1/core/clients` | `clients.read` | `?search=&kamAgentId=&status=Active\|Inactive&serviceProvider=&serviceType=&paymentGateway=&smsGateway=&authenticationMethod=&enableBusinessPartners=&autoApproveBusinessPartners=&enableReferenceBasedRegistration=&enableFeedback=&sort=&direction=&pageNumber=&pageSize=` |
| `GET` | `/api/v1/core/clients/export` | `clients.read` | the same filters and sort, unpaged — a `text/csv` download (`clients-YYYYMMDD-HHmmss.csv`); columns `clientCode, clientNameEn, clientNameAr, aliasName, urlName, status, countryCode, paymentType, serviceProvider, serviceType, paymentGateway, smsGateway, authenticationMethod, enableBusinessPartners, autoApproveBusinessPartners, enableReferenceBasedRegistration, enableFeedback, kamName, createdAt, updatedAt` |
| `POST` | `/api/v1/core/clients` | `clients.write` | `{ clientCode, clientNameEn, clientAddressEn, kamAgentId?, clientNameAr?, clientAddressAr? }` |
| `GET` | `/api/v1/core/clients/{clientId}` | `clients.read` | — |
| `PUT` | `/api/v1/core/clients/{clientId}` | `clients.write` | `{ clientNameEn?, clientAddressEn?, clientNameAr?, clientAddressAr? }` |
| `PUT` | `/api/v1/core/clients/{clientId}/profile` | `clients.write` | `{ aliasName?, urlName?, serviceProvider?, serviceType?, paymentGateway?, smsGateway?, authenticationMethod?, enableReferenceBasedRegistration?, enableFeedback?, descriptionEn?, descriptionAr?, baseUrl?, homePageUrl?, supportUrl?, aboutUsUrl?, privacyPolicyUrl?, termsOfUseUrl?, pricingUrl?, youTubeUrl? }` — omitted keeps, `""` clears; links must be absolute http(s) URLs (`validation_failed` naming the field) |
| `PATCH` | `/api/v1/core/clients/{clientId}/activate` | `clients.deactivate` | — |
| `PATCH` | `/api/v1/core/clients/{clientId}/deactivate` | `clients.deactivate` | — |
| `PUT` | `/api/v1/core/clients/{clientId}/key-account-manager` | `clients.kam` | `{ kamAgentId }` (null clears the owner) |
| `PUT` | `/api/v1/core/clients/{clientId}/country` | `clients.write` | `{ countryCode }` (null clears it); freezes `countrySnapshotJson` — see [12](12-Reference-Data-and-Lookups#snapshot-on-use-a-clients-country) |
| `GET` · `POST` | `/api/v1/core/clients/{clientId}/check-definitions` | `checks.read` · `checks.write` | the client's **own** checks — [12](12-Reference-Data-and-Lookups#client-level-checks--a-check-a-client-writes-for-itself) |
| `GET` · `PUT` · `DELETE` | `/api/v1/core/clients/{clientId}/check-definitions/{checkCode}[/revisions]` | `checks.read` · `checks.write` | read / revise / retire an authored check |
| `GET` | `/api/v1/core/key-account-managers` | `clients.kam` | `?search=&includeInactive=&pageNumber=&pageSize=` |
| `GET` | `/api/v1/core/clients/{clientId}/counters` | `clients.read` | — (the eight counters; not part of the client row — see below) |
| `GET` · `POST` | `/api/v1/core/clients/{clientId}/reference-codes` | `clients.read` · `clients.write` | `{ code?, label? }` — `code` omitted generates `REF-XXXXXXXX`; a sent code is canonicalised (trimmed, upper case, 4-40 letters / digits / `-` / `_`) |
| `POST` | `/api/v1/core/clients/{clientId}/reference-codes/{codeId}/revoke` | `clients.write` | — |

A client row (`data` of every client route):

```json
{
  "id": "9b2f8a1c-…",
  "clientCode": "ACME",
  "clientNameEn": "Almarai",
  "clientNameAr": "المراعي",
  "clientAddressEn": "Riyadh, KSA",
  "clientAddressAr": null,
  "kamAgentId": "0b9f3a6e-…",
  "kamName": "Sara Al-Otaibi",
  "status": "Active",
  "checkCount": 3,
  "caseflow": {
    "definitionId": "optimafy-case-lifecycle",
    "version": 2,
    "description": "Case lifecycle v2",
    "effectiveFrom": "2026-12-07T09:15:00+00:00",
    "updateAvailable": false
  },
  "createdAt": "2026-12-01T08:00:00+00:00",
  "updatedAt": "2026-12-07T09:15:00+00:00",
  "deactivatedAt": null,
  "ready": true,
  "missing": [],
  "aliasName": "Al Noor",
  "urlName": "ACME-B2B",
  "serviceProvider": "OptimaFY",
  "serviceType": "Verification",
  "paymentGateway": "BankTransfer",
  "smsGateway": "Unifonic",
  "authenticationMethod": "OTP",
  "enableBusinessPartners": true,
  "autoApproveBusinessPartners": false,
  "enableReferenceBasedRegistration": false,
  "enableFeedback": false,
  "descriptionEn": "Identity checks for the Gulf.",
  "descriptionAr": null,
  "baseUrl": "https://portal.acme.example",
  "homePageUrl": "https://acme.example",
  "supportUrl": null,
  "aboutUsUrl": null,
  "privacyPolicyUrl": null,
  "termsOfUseUrl": null,
  "pricingUrl": null,
  "youTubeUrl": null
}
```

`status` is the string `"Active"` or `"Inactive"`. `caseflow` is `null` until the client adopts a
workflow — render the configuration screen's "no workflow bound" state, not an error.

`ready` is the answer to *"can this client receive a case?"*: active **and** a workflow adopted **and** at
least one check adopted. `missing` lists what is still absent — `"client-inactive"`, `"caseflow"`,
`"checks"` — so the list can render one badge and one tooltip instead of three booleans. It is the same
rule the case engine applies before it starts a case, so a client the UI calls *ready* is exactly one that
will not be refused at activation.

The list filters on `search`, `kamAgentId`, `status`, the five service-configuration fields
(`serviceProvider`, `serviceType`, `paymentGateway`, `smsGateway`, `authenticationMethod` — folded, so the
match is case-insensitive on every provider) and the four portal switches (`enableBusinessPartners`,
`autoApproveBusinessPartners`, `enableReferenceBasedRegistration`, `enableFeedback`). `sort` is one of
`clientCode` (default), `clientName`, `createdAt`, `updatedAt`, `serviceProvider`, `paymentGateway`;
`direction` is `asc` (default) or `desc`; an unknown key falls back to `clientCode` rather than answering
an error, and every ordering ends on the client code so paging is stable. `GET /clients/export` takes the
same query without paging and returns the rows as CSV (cells quoted when they carry a comma, a quote or a
line break).

Two rules the UI must not try to work around, both answered by the case engine and both **409**:

| Action | Refusal | Meaning |
|---|---|---|
| `PUT …/key-account-manager` with `kamAgentId: null` | `client_has_open_cases` | the client still has cases in flight; close them or hand the client to another KAM instead of orphaning it |
| `PATCH …/deactivate` | `dependency_unavailable` | the case engine could not be told to cancel the client's in-flight cases, so the client was **left active** |

Deactivation is a cascade: the client's in-flight cases are cancelled first (`case.cancelled`, stage
`Cancelled`), and only then does the client go inactive. Moving a client from one KAM to another is not
blocked by in-flight cases — that is a migration, and it is recorded on the client's timeline as
`ClientUpdated`, exactly like a rename or a deactivation.

### Counters and reference codes (item 18)

The eight List-client counters are a **separate read** (`GET /api/v1/core/clients/{clientId}/counters`), not
fields on the client row: two of them come from CaseEngine and are read on demand.

```json
{
  "forms": 3,
  "applications": 12,
  "applicationsInProgress": 4,
  "businessPartners": 5,
  "clientUsers": 9,
  "referenceCodes": 2,
  "feedback": 7,
  "lastReferenceCodeUsedAt": "2026-12-17T10:15:00+00:00"
}
```

| Counter | What it counts |
|---|---|
| `forms` | the client's **active** adopted checks |
| `applications` | every case of the client (CaseEngine) |
| `applicationsInProgress` | the cases still in flight — the same terminal-stage guard as the in-flight filter, so the two never disagree |
| `businessPartners` | the corporates bound to the client |
| `clientUsers` | the portal users (`Pro` rows) of those corporates |
| `referenceCodes` | the client's **live** codes — revoked ones are not counted |
| `feedback` | the feedback rows the partner portal collected for the client |
| `lastReferenceCodeUsedAt` | the newest redemption across **all** the client's codes, revoked included; `null` until a code is used |

An unreachable CaseEngine reads `applications: 0, applicationsInProgress: 0` — the row still renders, so do
not treat zeros as "no data" unless the other counters are zero too. The counters are only as fresh as the
refetch: read them again after a registration, a code issue/revoke or a case transition.

A code row (`GET` and both `POST` answers):

```json
{
  "id": "5c1d2e3f-…",
  "code": "SPRING-2026",
  "label": "Chamber of Commerce partners",
  "isActive": true,
  "useCount": 2,
  "createdAt": "2026-12-01T08:00:00+00:00",
  "createdBy": "sara.alotaibi",
  "revokedAt": null,
  "lastUsedAt": "2026-12-17T10:15:00+00:00"
}
```

Codes are unique **platform-wide** (`409 reference_code_exists`), so a duplicate is another client's code as
likely as this one's — say so in the message. Revoking keeps the row (`isActive: false`, `revokedAt` set) and
revoking again answers the unchanged row, so a double click is harmless. Issuing and revoking are what the
portal's reference-based registration reads: the client must also have *Reference-based registration* on in
its portal features, and a partner who registers with the code is bound to the client that issued it.
`reference_code_not_found` (404) means the code is not one of this client's.

### Client configuration

| Method | Path | Permission | Body |
|---|---|---|---|
| `GET` | `/api/v1/core/clients/{clientId}/configuration` | `clients.read` | `?includeHistory=true` |
| `PUT` | `/api/v1/core/clients/{clientId}/caseflow` | `clients.caseflow` | `{ definitionId, version? }` — omit `version` for the newest published |
| `POST` | `/api/v1/core/clients/{clientId}/checks` | `checks.write` | `{ checkDefinitionId, version? }` |
| `DELETE` | `/api/v1/core/clients/{clientId}/checks/{checkCode}` | `checks.write` | — |
| `POST` | `/api/v1/core/clients/{clientId}/checks/{checkCode}/validate` | `checks.write` | `{ data: { fieldCode: value } }` |

```json
{
  "client": { },
  "caseflow": {
    "id": "3f5a…",
    "definitionId": "optimafy-case-lifecycle",
    "version": 2,
    "latestVersion": 3,
    "updateAvailable": true,
    "description": "Case lifecycle v2",
    "status": "Active",
    "effectiveFrom": "2026-12-07T09:15:00+00:00",
    "createdBy": "Test Administrator",
    "workflowJson": "{\"activities\":[ … ]}"
  },
  "checks": [
    {
      "id": "8c1d…",
      "checkCode": "SALARY",
      "checkNameEn": "Salary certificate",
      "checkNameAr": null,
      "version": 1,
      "latestVersion": 1,
      "updateAvailable": false,
      "status": "Active",
      "definitionJson": "{ \"code\":\"SALARY\", … }",
      "createdAt": "2026-12-07T09:20:00+00:00"
    }
  ],
  "history": [
    {
      "id": "…",
      "configurationType": "caseflow",
      "referenceCode": "optimafy-case-lifecycle",
      "fromVersion": 1,
      "toVersion": 2,
      "changeType": "Migrated",
      "changedAt": "2026-12-07T09:15:00+00:00",
      "changedBy": "Test Administrator"
    }
  ]
}
```

`version` is what the client **runs**; `latestVersion` is what the catalogue **offers**. Render the pair,
never just one: "v2 (v3 available)" is the whole point of the screen.

`changeType` is `Adopted` (`fromVersion: 0`), `Migrated`, or `Retired` (`toVersion: 0`). `history` is
empty unless you send `includeHistory=true`; the snapshots are deliberately not in the response.

### Workflow catalogue

| Method | Path | Permission | Body |
|---|---|---|---|
| `GET` | `/api/v1/core/workflow-definitions` | `workflows.read` | `?search=&status=Draft\|Published&pageNumber=&pageSize=` |
| `POST` | `/api/v1/core/workflow-definitions` | `workflows.write` | `{ definitionId, workflowName, description }` |
| `GET` | `/api/v1/core/workflow-definitions/{definitionId}` | `workflows.read` | — |
| `POST` | `/api/v1/core/workflow-definitions/{definitionId}/versions` | `workflows.write` | `{ workflowJson }` |
| `GET` | `/api/v1/core/workflow-definitions/{definitionId}/versions/{version}` | `workflows.read` | — |
| `POST` | `/api/v1/core/workflow-definitions/{definitionId}/retire` | `workflows.write` | — |

### Check catalogue

| Method | Path | Permission | Body |
|---|---|---|---|
| `GET` | `/api/v1/core/check-definitions` | `checks.read` | `?search=&status=&pageNumber=&pageSize=` |
| `POST` | `/api/v1/core/check-definitions` | `checks.write` | `{ checkCode, checkNameEn, descriptionEn, checkNameAr?, descriptionAr? }` |
| `GET` | `/api/v1/core/check-definitions/{checkDefinitionId}` | `checks.read` | — |
| `POST` | `/api/v1/core/check-definitions/{checkDefinitionId}/versions` | `checks.write` | `{ definitionJson }` |
| `GET` | `/api/v1/core/check-definitions/{checkDefinitionId}/versions/{version}` | `checks.read` | — |
| `POST` | `/api/v1/core/check-definitions/{checkDefinitionId}/retire` | `checks.write` | — |

`retire` is a withdrawal, not a delete: versions stay, adoption stops. It answers **409
`definition_in_use`** while a case is still in flight on the definition (or cannot prove which one it
runs), and **503 `dependency_unavailable`** when the case engine cannot be asked. Only `Published`
definitions can be adopted, so a retired one is refused with `workflow_not_assignable`.

Both catalogues are **append-only**. A `POST …/versions` answers **201** with the new version, and there
is no update or delete route: the version a client already adopted must never move underneath it. If the
author needs to change a published body, that is a **new version**, and the clients migrate when they
choose.

A definition row carries every version, newest first:

```json
{
  "definitionId": "optimafy-case-lifecycle",
  "workflowName": "Case lifecycle",
  "description": "The code-first lifecycle.",
  "status": "Published",
  "currentVersion": 2,
  "versions": [
    { "version": 2, "fingerprint": "9f2c…", "activityCount": 3, "publishedAt": "2026-12-07T09:10:00+00:00", "publishedBy": "Test Administrator" },
    { "version": 1, "fingerprint": "1ab4…", "activityCount": 2, "publishedAt": "2026-12-01T08:00:00+00:00", "publishedBy": "Test Administrator" }
  ],
  "createdAt": "2026-12-01T07:55:00+00:00",
  "updatedAt": "2026-12-07T09:10:00+00:00",
  "publishedAt": "2026-12-07T09:10:00+00:00"
}
```

`status` is `Draft` until the first version is published, then `Published`. `currentVersion` is `0` on a
draft — bind it to no adopter and show "publish a version first" instead of an Adopt button.

Check rows are the same shape plus `checkCode`, `checkNameEn`, `checkNameAr`, `descriptionEn`,
`descriptionAr`, and `versions[]` carrying `fieldCount` instead of `activityCount`. Send `checkNameAr` on
create — the *body* is required bilingual while this header pair stays optional, so a definition created
before the rule still lists. Where the header has no Arabic, fall back to the body's `titleAr`.

## The `updateAvailable` hook

`updateAvailable` is **derived on the server on every read** — never cache it, never compute it from
`version`/`latestVersion` yourself. One hook, used by the client configuration card, the client list's
workflow column, and the dashboard's "needs attention" tile:

```tsx
type Caseflow = { version: number; latestVersion: number; updateAvailable: boolean };

const useUpdateAvailable = (caseflow?: Caseflow | null) =>
  caseflow?.updateAvailable ?? false;

// list column
{clients.map(c => (
  <td key={c.id}>
    {c.caseflow ? `v${c.caseflow.version}` : '—'}
    {useUpdateAvailable(c.caseflow) && <Badge tone="warning">v{c.caseflow!.latestVersion} available</Badge>}
  </td>
))}
```

Refresh policy:

| Screen | When to refetch the configuration |
|---|---|
| Client configuration | on mount, after every adopt/migrate/retire, and on **window focus** |
| Client list | on mount and on user action |
| Catalogue screens | after every publish |

Do **not** poll. `updateAvailable` only changes when somebody publishes, and a publish is always a
deliberate act in this same console — focus refresh is enough and costs nothing.

## Adopt and migrate

Two different confirmations, because one is reversible and one is not:

| Situation | Request | Dialog |
|---|---|---|
| No workflow bound | `PUT …/caseflow { definitionId }` | "Bind *Case lifecycle* v3 to ACME?" |
| Bound, `updateAvailable: true` | `PUT …/caseflow { definitionId }` (no `version`) | "ACME runs v2; migrate to v3? New cases use v3 immediately. Cases already open keep the version they started with." — this is a **warning** dialog |
| Bound, pinned to an older version on purpose | `PUT …/caseflow { definitionId, version: 2 }` | show the version picker; label it "pin to v2" |

The server treats "already on this version" as success and returns the current row unchanged, so a
double-click is harmless — but still disable the button while the request is in flight, because the
response is what you render from.

Migration **retires** the previous copy rather than deleting it: the history timeline must show the move,
and a case that started under v2 must still be explainable. Render that timeline from
`history[]` and label `Adopted` / `Migrated` / `Retired`.

Checks work the same way, keyed by `checkCode`: `POST …/checks { checkDefinitionId }` adopts or migrates,
`DELETE …/checks/{checkCode}` retires. Retiring a check is a **danger** action — a client can no longer
submit that check, and historical submissions are only visible in the audit trail.

## The check builder — seven data types, no more

A check body is `{ code, title, titleAr, fields[] }`. `code` **must equal** the definition's `checkCode`
(the server rejects a mismatch), 1-200 fields, at most 64 KiB. The builder offers exactly these types:

| `dataType` | Input in the builder | Extra properties | Rejected when |
|---|---|---|---|
| `text` | single-line text | `minLength`, `maxLength` (1-2000), `pattern` | bounds out of range; `minLength > maxLength` |
| `number` | numeric | `min`, `max` (decimals) | `min > max` |
| `date` | date picker | — | — |
| `boolean` | checkbox | — | — |
| `email` | email input | `minLength`, `maxLength`, `pattern` | same as `text` |
| `dropdown` | single select | `options[]` (1-100, unique by value) | no options |
| `multiselect` | multi select | `options[]` (1-100, unique by value) | no options |

### Every label comes in both languages

`titleAr` and a `labelAr` on **every** field are required — the person filling the check in reads
Arabic, so an English-only definition is refused at publish with `validation_failed` on `titleAr` or
`fields[{index}]`. Both halves are ≤200 characters. Give the builder two inputs per label and do not let
it submit a blank one; a version published before this rule existed comes back with `labelAr: null`, so
render `labelAr ?? label` and never assume the key is there.

Arabic labels may not contain bidirectional override characters (U+202A–U+202E, U+2066–U+2069): they
reorder text invisibly, so a label could read on screen as something other than what was stored. Strip
them rather than showing the error if the author pastes text from a Word document.

### Options: a value, and optionally a label per language

An option is either a bare string when its label is its value, or an object when it needs translating:

```json
"options": [ { "value": "A", "labelEn": "Grade A", "labelAr": "الفئة أ" }, "B" ]
```

**Submit `value`, never the label.** The server matches submissions against `value` only, so
`{ "grade": "A" }` validates and `{ "grade": "الفئة أ" }` answers *"'الفئة أ' is not an option of Grade."*
Display `labelAr ?? labelEn ?? value` — that chain is what the screen should show, and it means a
value-only option still renders as something.

Everything else is rejected per field, keyed `fields[{index}]` so you can highlight the row:

```json
{
  "success": false,
  "errors": [ { "field": "fields[2]", "code": "validation_failed", "message": "Field type 'file' does not accept options." } ]
}
```

**The `pattern` field is not a general regex box.** It is compiled with `RegexOptions.NonBacktracking`
and a 200 ms timeout, so lookarounds (`(?=…)`, `(?!…)`), backreferences (`\1`) and atomic groups
(`(?>…)`) are rejected outright with *"The pattern is not a supported regular expression."* That is
deliberate — an unbounded user regex is a denial-of-service vector. Show that sentence in the builder's
help text so authors are not surprised, and let the server be the judge rather than pre-validating.

A field body as the builder should emit it — every label paired, options translated where they differ
from their value:

```json
{
  "code": "SALARY",
  "title": "Salary certificate",
  "titleAr": "شهادة الراتب",
  "fields": [
    { "code": "employeeName", "label": "Employee name", "labelAr": "اسم الموظف", "dataType": "text", "required": true, "maxLength": 200 },
    { "code": "basicSalary",  "label": "Basic salary",  "labelAr": "الراتب الأساسي", "dataType": "number", "required": true, "min": 0, "max": 1000000 },
    { "code": "issueDate",    "label": "Issue date",    "labelAr": "تاريخ الإصدار", "dataType": "date", "required": false },
    { "code": "confirmed",    "label": "Confirmed",     "labelAr": "مؤكد", "dataType": "boolean", "required": true },
    { "code": "contact",      "label": "Contact email", "labelAr": "البريد الإلكتروني", "dataType": "email", "required": false },
    { "code": "grade",        "label": "Grade",         "labelAr": "الفئة", "dataType": "dropdown", "required": false,
      "options": [ { "value": "A", "labelAr": "الفئة أ" }, { "value": "B", "labelAr": "الفئة ب" }, { "value": "C", "labelAr": "الفئة ج" } ] },
    { "code": "skills",       "label": "Skills",        "labelAr": "المهارات", "dataType": "multiselect", "required": false,
      "options": [ { "value": "X", "labelAr": "مهارة X" }, { "value": "Y", "labelAr": "مهارة Y" } ] }
  ]
}
```

`POST …/versions { definitionJson }` takes that **JSON as a string** (serialise the object on the client),
answers 201 with `{ version, fingerprint, fieldCount, definitionJson, publishedAt, publishedBy }`, and
stores the canonical form — so re-publishing an unchanged schema yields the same `fingerprint`.

## Validating submitted check data

The client-facing data-entry form does **not** validate locally as the source of truth: it posts to
`POST …/checks/{checkCode}/validate` with `{ data: { fieldCode: value } }` and renders what comes back.

```json
{
  "success": true,
  "data": { "checkCode": "SALARY", "version": 1, "values": { "employeeName": "Noura", "basicSalary": "750.5" } }
}
```

```json
{
  "success": false,
  "data": null,
  "errors": [
    { "field": "employeeName", "code": "validation_failed", "message": "Employee name is required." },
    { "field": "basicSalary",  "code": "validation_failed", "message": "Basic salary must be at most 1000." },
    { "field": "surprise",     "code": "validation_failed", "message": "'surprise' is not a field of check 'SALARY'." }
  ]
}
```

Rules the form must respect:

- **Only fields the client adopted.** A check the client has not adopted answers
  `check_not_configured_for_client` (409) — render "this check is not enabled for this client", not
  "invalid input".
- **Every value comes back as a string** in `values` — that is the stored form. Numbers come back
  invariant-formatted (`"750.5"`), dates as ISO-8601, booleans as `"true"`/`"false"`, and a multiselect
  as a `|`-joined string. Do not re-parse them for display; render them as given.
- **Unknown keys are errors**, not warnings: the submitted map must match the adopted schema exactly.
- Field codes are camelCase-friendly (`employeeName`); the error `field` matches the schema's `code`.

## The key account manager experience

A KAM token carries `clients.read`, `clients.write`, `clients.caseflow`, `clients.onboarding.submit`,
`clients.review`, `clients.publish`, `workflows.read`, `checks.read`, `packages.write`, `prices.write`,
`personaldata.write`, `lookups.read`, `clients.reports.read` and `clientaudit.read`. It does **not** carry
`clients.kam`, `clients.deactivate`, `checks.write` or `lookups.write` — those are the four controls to hide.

| Screen | What a KAM sees |
|---|---|
| Clients | only the clients where `kamAgentId` is itself; the list is filtered by the server |
| Client detail | editable (`clients.write`), but **hide** Activate/Deactivate and the KAM picker |
| Client configuration | the workflow and checks it runs; `PUT …/caseflow` works, **Adopt/Retire check does not** (`checks.write`) — show the catalogue read-only and leave adoption to a team leader |
| Packages and prices | fully editable, including author, adopt, revise, retire and every currency |
| Onboarding | the author's and the reviewer's side: submit, review, approve/reject, publish, personal data, client audit |
| Lookups | read-only pickers; the country and currency masters are an administrator's screen |
| Case worklist (`/api/cases`) | only cases whose `customerId` is one of its client codes |
| Case detail | **404** for any case outside its clients — render "not found", never "forbidden" |
| Catalogues | readable; no publish buttons |

Two behaviours that are easy to get wrong:

1. **There is no client filter to send.** The scoping is applied inside the case engine from the client
   master. Passing `clientId=` or `kamAgentId=` to `/api/cases` changes nothing.
2. **401/404 is the intended answer, not a bug.** If a KAM opens a stale deep link to a case that has
   since moved to another client's owner, it gets 404. Show the same "case not found" state as a
   genuinely missing reference.

If the client master is unreachable, a KAM sees **no cases at all** rather than all of them — the scope
fails closed on purpose. Surface it as an empty worklist with a retry, not as an error page.

## Error codes → what the screen does

Branch on `errors[0].code`. Every one of these is stable; the message text is not.

| `code` | HTTP | Screen behaviour |
|---|---|---|
| `validation_failed` | 400 | attach each `message` to the input named by `field` — a malformed client code, a blank name, an invalid check field or a missing Arabic label (`titleAr`, `fields[{index}]`) all arrive this way |
| `duplicate_client_code` | 409 | red-line the code input — the code is taken, whatever its case |
| `reference_code_exists` | 409 | the code is already issued somewhere on the platform — red-line the code input and ask for another |
| `reference_code_not_found` | 404 | the code is not one of this client's — refetch the list |
| `client_not_found` | 404 | "client not found", offer back to the list |
| `client_inactive` | 409 | banner: "this client is deactivated — reactivate it before binding configuration" |
| `kam_not_found` | 404 | the selected owner no longer exists; refresh the picker |
| `kam_not_eligible` | 400 | the selected user does not hold `key_account_manager` — refresh the picker, it is stale |
| `kam_inactive` | 400 | the selected owner is deactivated; offer another |
| `caseflow_not_found` | 404 | the client has no workflow bound; show the adopt state |
| `workflow_definition_not_found` | 404 | the definition was removed; refetch the catalogue |
| `workflow_definition_exists` | 409 | `definitionId` is taken — pick another slug |
| `workflow_not_assignable` | 400 | the definition has no published version; **disable Adopt** and say why |
| `workflow_version_unknown` | 400 | the pinned version does not exist; refresh the version list |
| `unsupported_activity_type` | 400 | highlight the offending activity in the JSON editor; the message lists the vocabulary |
| `check_definition_not_found` | 404 | refetch the catalogue |
| `check_code_exists` | 409 | the check code is taken (case-insensitive) |
| `check_definition_invalid` | 400 | the stored copy is unreadable — a data-integrity alarm, escalate |
| `check_definition_version_unknown` | 400 | refetch the version list |
| `check_not_configured_for_client` | 409 | "this check is not enabled for this client" — offer Adopt, not Retry |
| `forbidden` | 403 | hide the control that produced it; a 403 means the permission claim was missing |

Everything else a form can get wrong — a bad field type, a regex that needs backtracking, a range that
runs backwards — comes back as **`validation_failed`** keyed `fields[{index}]`, not as a distinct code.
That is deliberate: one shape for the form to handle, and the message names the reason.

The codes for packages, prices and the intake are in [10](10-Packages-and-Check-Intake#the-package-codes--what-the-screen-does);
the ones for the onboarding ladder, personal data and the lookups are in
[11](11-Client-Onboarding#error-codes--what-the-screen-does). Nothing on this page is duplicated there.


## Form rules the client side should mirror

Mirroring these turns a round trip into instant feedback. The **server is still the judge** — do not skip
the request because the client thinks it is valid.

| Field | Rule |
|---|---|
| `clientCode` | 2-10 characters; `A-Z`, `0-9`, `-`; cannot start or end with `-`; **immutable after create** — render it read-only on edit |
| `clientNameEn`, `clientAddressEn` | required, ≤200 / ≤400 characters |
| `clientNameAr`, `clientAddressAr` | optional, ≤200 / ≤400 characters |
| `kamAgentId` | must come from `GET /api/v1/core/key-account-managers`; never a free-text id |
| `definitionId` | 1-100 characters; letters, digits, `-`, `_`, `.`; immutable after create |
| `checkCode` | starts with a letter; ≤50 characters; letters, digits, `_`, `-`, `.`; unique platform-wide; immutable after create |
| workflow `workflowJson` | object with a non-empty `activities[]`, ≤200 entries, ≤256 KiB |
| check `definitionJson` | `{ code, title, titleAr, fields[] }`, 1-200 fields, ≤64 KiB, `code` == `checkCode`; `titleAr` and every `labelAr` required (≤200 chars) |
| check labels (`titleAr`, `labelAr`, option labels) | ≤200 characters, no bidirectional override characters (U+202A–U+202E, U+2066–U+2069) |

Codes are **conformed, not rejected**: `acme` is stored as `ACME` and `acme` again answers
`duplicate_client_code`. Upper-case the input as the user types so what they see is what is stored.

## What is deliberately not in this build

Set expectations in the UI rather than leaving gaps:

| Not available | Why |
|---|---|
| Editing a client's copied JSON | the copy is the isolation mechanism; a change is a new global version and an explicit migrate |
| Deleting a version | adopted copies reference it; retire is the closest operation |
| Deleting a client | deactivate is audit-trailed and reversible; delete is not |
| A drag-and-drop workflow designer | the publish endpoint accepts JSON and validates it against the pinned vocabulary; a designer is welcome as long as it emits that |
| Executing the JSON | **5a stores and serves it; the executor is still code-first.** Running a client's JSON is 5b, gated on the Elsa proof (R7) |
| Per-client SLA/agreement screens | the `customerId` string still drives the per-customer SLA profile in InsuffEngine; agreements are not modelled yet |

The last row is the one to put in front of a product owner: **the client's workflow JSON is a
configuration record today, not the thing that runs.** The case engine still runs the code-first
lifecycle. That is the accepted 5a split, and the wiki records it in
[13 · OptimumCore](../13-OptimumCore#reaching-the-executor-is-deferred-behind-a-gate-5a--5b).

## Checklist before you call a screen done

1. The nav entry and every action are gated on the **permission claim**, not the role name.
2. Every 409/400 code in the table above has a message, not a generic "something went wrong".
3. `version` and `latestVersion` are both rendered; `updateAvailable` drives exactly one badge.
4. Migrate and Retire are behind a confirm dialog that names the versions.
5. A KAM token renders the whole section read-only, and a case outside its clients shows "not found".
6. Refetch after every mutation; never patch local state from the request, always from the response.
7. The client's **country** is picked from `/api/v1/core/lookups/countries`, saved through
   `PUT …/country`, and rendered from `countrySnapshotJson` — never from the master's current label, which may
   have been renamed since the client was registered.
8. Any dropdown in a **check body** is authored with `optionsFrom`, not with a copied list: the picker it
   renders on the applicant side is the frozen copy in the published body
   ([12](12-Reference-Data-and-Lookups#borrowing-a-list-in-a-check-body-optionsfrom)).
