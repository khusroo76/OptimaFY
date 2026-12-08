# 10 · Packages & Check Intake — what a case runs, and how it is submitted

> **Engines:** `OptimaFY.OptimumCore` (definitions, client packages, prices, keywords) · `OptimaFY.CaseEngine`
> (the intake) · **Gateway prefixes:** `/api/v1/core` and `/api/cases` · **Swagger:** `/swagger` on both hosts
>
> Business flow: a client does not run "three checks", it sells a **package**. A package holds 1..N checks,
> may carry optional members with a price of their own, and is priced once per currency it is offered in.
> An applicant then submits an **intake**: who they are, which package, the documents that evidence each
> check and the values that fill each check's frozen schema. CaseEngine resolves the package, validates
> everything, creates the case **only after every check passes**, pins the versions it started under and
> dispatches one work item per check.
>
> The *design* — why the check code is the identity, why families are open metadata, why a package is the
> sold unit — is in [15 · Packages and check intake](../15-Packages-and-Check-Intake). This page is the
> contract the SPA is built against. The client master and the catalogue CRUD are
> [09 · Client Management](09-Client-Management-Frontend); releasing a client's configuration is
> [11 · Client Onboarding](11-Client-Onboarding).

## Four records, two writers

| Record | Written by | Route group | Read by |
|---|---|---|---|
| Catalogue package (`check-packages`) | platform designer (admin, team leader) | `/api/v1/core/check-packages` | the adoption picker on the client screen |
| Client package + its prices | key account manager (or admin) | `/api/v1/core/clients/{clientId}/packages` | the client screen, the quote, the onboarding review |
| Client check keywords | admin, team leader | `/api/v1/core/clients/{clientId}/check-keywords` | the portal's free-text apply box |
| Case intake | the applicant | `POST /api/cases/intake` | the case screen → [02](02-Client-Module) |

A catalogue package is the standing offer; a client package is the copy that client actually sells on. The
copy is **copy-on-adopt**: adopting replaces the client's copy of that code, so a running case keeps the
version it started with. Nothing in this chapter edits a client's copied JSON in place.

## Permission matrix — build the nav from these

| Capability | Permission | `admin` | `key_account_manager` | `team_leader` |
|---|---|---|---|---|
| Read the package catalogue, the client's packages, a quote | `checks.read` / `clients.read` | yes | yes | yes |
| Adopt a catalogue package · author/revise/retire a client package | `packages.write` | yes | **yes** | no |
| Maintain a package's prices, one per currency | `prices.write` | yes | **yes** | no |
| Author/publish/retire a **catalogue** package | `checks.write` | yes | **no** | yes |
| Maintain the client's check keywords | `checks.write` | yes | **no** | yes |

Two consequences worth designing around rather than discovering in QA:

1. **A key account manager cannot adopt a check** (`POST …/checks` is `checks.write`), so a package can only
   name checks somebody else adopted first. See *What is deliberately not in this build*.
2. **Keywords are gated on `checks.write`** too, so the vocabulary screen is a designer/admin screen in this
   build, not a KAM screen. Hide the entry from a KAM token; it would only 403.

## Screen map

| Screen | Routes it needs |
|---|---|
| **Package catalogue** | `GET` · `POST /api/v1/core/check-packages`, `GET …/{packageId}`, `POST …/{packageId}/versions`, `POST …/{packageId}/retire` |
| **Client packages** (offers) | `GET` · `POST /api/v1/core/clients/{clientId}/packages`, `POST …/packages/adopt`, `PUT` · `DELETE …/packages/{packageId}` |
| **Price list** | `PUT` · `DELETE …/packages/{packageId}/prices/{currencyCode}`, `GET /api/v1/core/lookups/currencies` |
| **Quote calculator** | `POST …/packages/quote` |
| **Keyword vocabulary** | `GET` · `POST` · `DELETE /api/v1/core/clients/{clientId}/check-keywords` |
| **Applicant apply screen** | `POST /api/cases/intake` (portal, `applicant` token) |

## Two envelopes on this page

Everything under `/api/v1/core` answers the **v1 envelope** ([09](09-Client-Management-Frontend)):

```json
{ "success": true, "message": "OK", "data": { }, "errors": null }
```

```json
{
  "success": false,
  "message": "Client 'ACME' runs package 'SILVER', not 'GOLD'.",
  "data": null,
  "errors": [ { "field": null, "code": "package_not_configured_for_client", "message": "Client 'ACME' runs package 'SILVER', not 'GOLD'." } ]
}
```

`POST /api/cases/intake` is a **CaseEngine** route and keeps the v0 wrapper the rest of `/api/cases` speaks:

```json
{ "success": true, "status": { "code": 201, "description": "OK" }, "value": { } }
```

Branch on `errors[0].code` (v1) or `status.code` + `errors[0].code` (v0). Never branch on a message.

## §A — the package catalogue

| Method | Path | Permission | Body / query |
|---|---|---|---|
| `GET` | `/api/v1/core/check-packages` | `checks.read` | `?search=&status=Draft\|Published\|Retired&pageNumber=&pageSize=` |
| `POST` | `/api/v1/core/check-packages` | `checks.write` | `{ packageCode, packageNameEn, descriptionEn, packageNameAr?, descriptionAr? }` |
| `GET` | `/api/v1/core/check-packages/{packageId}` | `checks.read` | — |
| `POST` | `/api/v1/core/check-packages/{packageId}/versions` | `checks.write` | `{ definitionJson }` — the body **as a string** |
| `GET` | `/api/v1/core/check-packages/{packageId}/versions/{version}` | `checks.read` | — |
| `POST` | `/api/v1/core/check-packages/{packageId}/retire` | `checks.write` | — |

A catalogue package is a header plus immutable versions. Paged list rows are `{ items[], pagination{
pageNumber, pageSize, totalRecords, totalPages } }`:

```json
{
  "success": true,
  "message": "OK",
  "data": {
    "items": [
      {
        "id": "0f2a9c14-6b1d-4d0e-9f3a-5c7b8e2d1a44",
        "packageCode": "GOLD",
        "packageNameEn": "Gold verification pack",
        "packageNameAr": "باقة التحقق الذهبية",
        "descriptionEn": "Three checks, one price.",
        "descriptionAr": null,
        "status": "Published",
        "currentVersion": 2,
        "currentPrice": 850.00,
        "currentCurrency": "SAR",
        "currentCheckCount": 3,
        "checks": [
          { "checkCode": "DEGREE_ATTESTATION", "isOptional": false, "unitCost": null },
          { "checkCode": "EMPLOYMENT_LETTER", "isOptional": false, "unitCost": null },
          { "checkCode": "SALARY", "isOptional": true, "unitCost": 120.00 }
        ],
        "createdAt": "2026-12-07T09:00:00+00:00",
        "updatedAt": "2026-12-07T09:10:00+00:00"
      }
    ],
    "pagination": { "pageNumber": 1, "pageSize": 25, "totalRecords": 1, "totalPages": 1 }
  },
  "errors": null
}
```

The version body is `{ "code", "title", "titleAr", "price", "currency", "checks[]" }`, and it is sent as a
JSON **string** — serialise the object on the client:

```http
POST /api/v1/core/check-packages/0f2a9c14-6b1d-4d0e-9f3a-5c7b8e2d1a44/versions
Authorization: Bearer eyJ...
Content-Type: application/json

{ "definitionJson": "{\"code\":\"GOLD\",\"title\":\"Gold verification pack\",\"titleAr\":\"باقة التحقق الذهبية\",\"price\":850,\"currency\":\"SAR\",\"checks\":[{\"checkCode\":\"DEGREE_ATTESTATION\"},{\"checkCode\":\"EMPLOYMENT_LETTER\"},{\"checkCode\":\"SALARY\",\"isOptional\":true,\"unitCost\":120}]}" }
```

201 with `{ packageDefinitionId, packageCode, version, fingerprint, checkCount, price, currency, checks[],
definitionJson, publishedAt, publishedBy }`. The body is stored in canonical form, so re-publishing an
unchanged package yields the same `fingerprint`.

Publish is gated, and every gate is a stable code:

| Refusal | Code | What the author must fix |
|---|---|---|
| no members | `package_has_no_checks` | a package is 1..N checks, never zero |
| the same check twice | `duplicate_check_in_package` | each check appears once |
| an optional member with no `unitCost` | `optional_check_needs_price` | price it, or make it required |
| a member the catalogue does not hold | `check_package_invalid` | the message names the code |
| a member that is retired or unpublished | `check_not_published` | publish the check version first |
| a body that does not parse | `validation_failed` | fix the JSON; the message names the reason |

`currentVersion` is `0` on a draft: render "publish a version first" and disable Adopt. Retiring a catalogue
package answers **409 `check_package_in_use`** while a case is still in flight on one of its member checks,
and **503 `dependency_unavailable`** when the case engine cannot be asked — a refusal, never a silent retire.

## §B — the packages a client offers

| Method | Path | Permission | Body |
|---|---|---|---|
| `GET` | `/api/v1/core/clients/{clientId}/packages` | `clients.read` | — |
| `POST` | `/api/v1/core/clients/{clientId}/packages` | `packages.write` | `{ packageCode, packageNameEn, checkCodes[], prices[], packageNameAr?, descriptionEn?, descriptionAr?, isPriceInclusiveWithTax? }` |
| `POST` | `/api/v1/core/clients/{clientId}/packages/adopt` | `packages.write` | `{ packageDefinitionId, version? }` — omit `version` for the newest published |
| `PUT` | `/api/v1/core/clients/{clientId}/packages/{packageId}` | `packages.write` | `{ packageNameEn, checkCodes[], packageNameAr?, descriptionEn?, descriptionAr?, isPriceInclusiveWithTax? }` |
| `DELETE` | `/api/v1/core/clients/{clientId}/packages/{packageId}` | `packages.write` | — (retire) |

**Authoring and adopting are two different acts, on purpose.** `POST …/packages` writes a new package that
belongs to the client (`origin: "Authored"`); `POST …/packages/adopt` copies a published catalogue package
onto the client (`origin: "Catalog"`) **and adopts its member checks with it**. If you are porting a
screen written before this split, the old `POST /packages` that took a `packageDefinitionId` is now
`POST /packages/adopt`.

An authored package may only name checks the client has already adopted — a package can never promise a
check the validator would refuse:

```http
POST /api/v1/core/clients/6c1f…/packages
Authorization: Bearer eyJ...
Content-Type: application/json

{
  "packageCode": "GOLD",
  "packageNameEn": "Gold verification pack",
  "checkCodes": ["DEGREE_ATTESTATION", "EMPLOYMENT_LETTER", "SALARY"],
  "prices": [
    { "currencyCode": "SAR", "amount": 850.00 },
    { "currencyCode": "AED", "amount": 830.00, "isPriceInclusiveWithTax": true }
  ]
}
```

201 with the offer row the screen renders:

```json
{
  "success": true,
  "message": "Package GOLD authored at v1 in 2 currencies.",
  "data": {
    "id": "d41f0c8a-…",
    "packageCode": "GOLD",
    "packageNameEn": "Gold verification pack",
    "packageNameAr": null,
    "version": 1,
    "origin": "Authored",
    "status": "Active",
    "price": 850.00,
    "currency": "SAR",
    "isPriceInclusiveWithTax": false,
    "checkCodes": ["DEGREE_ATTESTATION", "EMPLOYMENT_LETTER", "SALARY"],
    "prices": [
      { "currencyCode": "AED", "amount": 830.00, "isPriceInclusiveWithTax": true,  "decimalPlaces": 2, "updatedAt": "2026-12-08T10:00:00+00:00" },
      { "currencyCode": "SAR", "amount": 850.00, "isPriceInclusiveWithTax": false, "decimalPlaces": 2, "updatedAt": "2026-12-08T10:00:00+00:00" }
    ],
    "createdAt": "2026-12-08T10:00:00+00:00",
    "updatedAt": null
  },
  "errors": null
}
```

`price`/`currency` are the **headline** of the frozen body — the first entry of `prices` in the request.
`prices[]` is what a quote actually reads, and `decimalPlaces` comes from the currency master (KWD 3,
JPY 0): render with exactly that many decimals.

Revising replaces the row and moves the version on (`PUT …/packages/{packageId}` → `version: 2`); the
previous version stays on disk, and the response `message` says `revised to v2`. Adopt answers 201 with a
**different** shape (`ClientPackageResponse`), which carries the catalogue comparison the screen needs:

```json
{
  "id": "3a8e…", "packageCode": "GOLD", "packageNameEn": "Gold verification pack", "packageNameAr": null,
  "version": 2, "latestVersion": 3, "updateAvailable": true,
  "price": 850.00, "currency": "SAR", "status": "Active",
  "checks": [ { "checkCode": "DEGREE_ATTESTATION", "isOptional": false, "unitCost": null } ],
  "definitionJson": "{…}",
  "createdAt": "2026-12-08T10:00:00+00:00"
}
```

`version` is what the client **sells on**; `latestVersion` is what the catalogue **offers**. Render the pair
("v2 — v3 available"), never just one. Re-adopting is how a client migrates; re-adopting the version it is
already on is harmless.


### Prices

| Method | Path | Permission | Body |
|---|---|---|---|
| `PUT` | `/api/v1/core/clients/{clientId}/packages/{packageId}/prices/{currencyCode}` | `prices.write` | `{ amount, isPriceInclusiveWithTax? }` |
| `DELETE` | `/api/v1/core/clients/{clientId}/packages/{packageId}/prices/{currencyCode}` | `prices.write` | — |

One amount per currency, unique on `(packageId, currencyCode)`. Re-pricing **updates that row**; adding a
currency adds one. Nothing converts, anywhere — a converted price is a commercial decision, not arithmetic:

```http
PUT /api/v1/core/clients/6c1f…/packages/d41f0c8a-…/prices/kwd
Authorization: Bearer eyJ...
Content-Type: application/json

{ "amount": 690.500, "isPriceInclusiveWithTax": false }
```

Both routes answer `200` with the whole package row (the `GET …/packages` shape). The last currency cannot
be deleted — `client_package_price_missing` (409) — because a package with no amount cannot be quoted and
publication would refuse it. A currency must exist in the master and be active, or the answer is
`currency_not_found` (404) / `currency_inactive` (400). `{currencyCode}` is case-insensitive; `kwd` and
`KWD` are the same currency.

### The quote

| Method | Path | Permission | Body |
|---|---|---|---|
| `POST` | `/api/v1/core/clients/{clientId}/packages/quote` | `clients.read` | `{ selectedOptionalChecks[] }` — may be omitted |

```json
{ "selectedOptionalChecks": ["SALARY"] }
```

```json
{
  "success": true,
  "message": "Quote total 970.00 SAR.",
  "data": {
    "packageCode": "GOLD",
    "version": 1,
    "packagePrice": 850.00,
    "currency": "SAR",
    "lines": [
      { "checkCode": "DEGREE_ATTESTATION", "family": "Education",  "isOptional": false, "unitCost": null,   "selected": true },
      { "checkCode": "EMPLOYMENT_LETTER",  "family": "Employment", "isOptional": false, "unitCost": null,   "selected": true },
      { "checkCode": "SALARY",             "family": "Employment", "isOptional": true,  "unitCost": 120.00, "selected": true }
    ],
    "total": 970.00
  },
  "errors": null
}
```

`total = packagePrice + Σ(unitCost of the optional members that are selected)`. A required member never adds
to it — its cost is already inside the package price. The quote reads the client's **newest active package**;
to quote an older offer, quote before adopting a newer one.

## §C — check keywords

| Method | Path | Permission | Body |
|---|---|---|---|
| `GET` | `/api/v1/core/clients/{clientId}/check-keywords` | `clients.read` | — |
| `POST` | `/api/v1/core/clients/{clientId}/check-keywords` | `checks.write` | `{ checkCode, keyword, language? }` |
| `DELETE` | `/api/v1/core/clients/{clientId}/check-keywords/{keyword}` | `checks.write` | — |

Keywords turn the applicant's free text into check codes. They are **client-scoped** and unique per client:
two clients may use the same word for different checks, and every lookup needs a client in context.

```json
[
  { "id": "8b1e…", "checkCode": "DEGREE_ATTESTATION", "keyword": "degree attestation", "language": "en", "createdAt": "2026-12-08T10:05:00+00:00", "createdBy": "Sara Al-Otaibi" }
]
```

Matching is normalised (trimmed, whitespace collapsed, case-folded) and the **longest match wins**, so
"degree attestation" is not also reported as "degree". A keyword that names a check this client has not
adopted is refused with **409 `check_not_configured_for_client`** — the failure to show on the vocabulary
screen, because it is a configuration error and not a typo. A duplicate answers **409
`check_keyword_exists`**; `DELETE` answers `{ keyword, status: "Removed" }` whether or not the row existed.


## §D — the applicant intake

`POST /api/cases/intake` with an **applicant** token (`Policies.Applicant`, the same policy as
`POST /api/cases`). This is the pinned path: unlike the legacy submit it names a client and a package, and
the case runs exactly the checks the resolve returns.

```http
POST /api/cases/intake
Authorization: Bearer eyJ...            # applicant token
Content-Type: application/json
```

```json
{
  "applicantId": "APL-1",
  "applicantName": "Noor Al-Harbi",
  "applicantEmail": "noor@example.com",
  "applicantPhone": "+966500000000",
  "subjectName": "Noor Al-Harbi",
  "clientCode": "ACME",
  "packageCode": "GOLD",
  "selectedOptionalChecks": ["SALARY"],
  "freeText": "I need my degree attested",
  "locale": "en",
  "documents": [
    {
      "checkCode": "DEGREE_ATTESTATION",
      "fileName": "degree.pdf",
      "contentType": "application/pdf",
      "contentBase64": "JVBERi0xLjQK…",
      "values": { "universityName": "King Saud University", "graduationYear": 2019 }
    },
    {
      "checkCode": "EMPLOYMENT_LETTER",
      "fileName": "employment.jpg",
      "contentType": "image/jpeg",
      "contentBase64": "/9j/4AAQSkZJRg…",
      "values": { "employerName": "Almarai", "issueDate": "2026-11-30" }
    }
  ]
}
```

| Field | Required | Notes |
|---|---|---|
| `applicantId`, `applicantName`, `applicantEmail` | yes | the email must contain `@`; it is where every notification goes |
| `clientCode` | yes | **a case is never unpinned** — this is what makes the case resolvable |
| `packageCode` | no | when sent it must be the package the client actually runs, or `package_not_configured_for_client` |
| `requestedChecks` | no | explicit check codes; wins over the package selection |
| `selectedOptionalChecks` | no | the optional members the applicant ticked — never the required ones |
| `freeText` | no | matched against the client's keywords; a match is reported in the resolve, it does not add checks |
| `documents` | yes in practice | ≥ 1 per check the case runs; ≤ 20 per intake |
| `applicantPhone` | no | ≤ 32 characters |
| `subjectName` | no | the person the check is about, when it is not the applicant |

One document carries four things: the check it evidences, the file (`fileName`, `contentType`,
`contentBase64`) and the field values for that check. `values` may be spread over several documents of the
same check — they are merged, with the last value winning.


201 with the full `CaseResponse` ([02](02-Client-Module)) — the case is already pinned, so the package
fields are populated:

```json
{
  "success": true,
  "status": { "code": 201, "description": "OK" },
  "value": {
    "id": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "referenceNumber": "PSV-2026-000148",
    "applicantId": "APL-1",
    "applicantName": "Noor Al-Harbi",
    "applicantEmail": "noor@example.com",
    "subjectName": "Noor Al-Harbi",
    "stage": "Submitted",
    "status": "None",
    "portalStatus": "ApplicationInProgress",
    "outcome": "Unset",
    "reportOutcome": "Pending",
    "ownerAgentId": null,
    "submittedAt": "2026-12-08T10:20:00+00:00",
    "lastTransitionAt": "2026-12-08T10:20:00+00:00",
    "configurationDefinitionId": "optimafy-case-lifecycle",
    "configurationVersion": 2,
    "configurationFingerprint": "9f2c…",
    "configurationCheckCodes": ["DEGREE_ATTESTATION", "EMPLOYMENT_LETTER", "SALARY"],
    "packageCode": "GOLD",
    "packageVersion": 1,
    "packagePrice": 850.00,
    "packageCurrency": "SAR",
    "quoteTotal": 970.00,
    "checks": [
      { "checkCode": "DEGREE_ATTESTATION", "family": "Education",  "stage": "DataValidation", "status": "None", "result": "None", "startedAt": "2026-12-08T10:20:00+00:00", "completedAt": null },
      { "checkCode": "EMPLOYMENT_LETTER",  "family": "Employment", "stage": "DataValidation", "status": "None", "result": "None", "startedAt": "2026-12-08T10:20:00+00:00", "completedAt": null },
      { "checkCode": "SALARY",             "family": "Employment", "stage": "DataValidation", "status": "None", "result": "None", "startedAt": "2026-12-08T10:20:00+00:00", "completedAt": null }
    ]
  }
}
```

`quoteTotal` is the `packagePrice` plus the optional members that were dispatched. Show it on the applicant's
confirmation screen: it is the number the acknowledgement email carries.

### What happens, in order

| Step | Rule the caller can trip |
|---|---|
| 1 · shape | `applicantId`, `applicantName`, `applicantEmail`, `clientCode` are required → `validation_failed` per field |
| 2 · document count | more than 20 documents in one intake → `document_limit_exceeded` |
| 3 · resolve | client unknown, inactive or unready; wrong package; duplicate or unadopted check → the resolve's own code, passed through unchanged |
| 4 · workflow | the client has no active workflow binding → `client_not_found` / `dependency_unavailable` |
| 5 · documents | a document names a check the case does not run → `intake_check_unresolved`; a resolved check with no document → `intake_document_missing`; a type outside PDF/JPEG/PNG → `document_type_not_allowed`; more than 5 MiB decoded → `document_too_large`; bad base64 → `validation_failed` on `documents[{CHECK}]` |
| 6 · values | validated against that check's **frozen** schema, reported per field as `CHECK.field` |
| 7 · create | the case row is written **after** every step above passes, so a refusal leaves nothing behind |
| 8 · pin | `CaseConfigurationSnapshot` + `CasePackageSnapshot`: the workflow, package and check fingerprints it started under |
| 9 · dispatch | `case.activated`, `case.checks-started`, one `spoke.checks-started` per check, and a `case.intake-received` notification request — all in the same outbox transaction |

**The intake is not idempotent.** Posting the same body twice creates two cases and sends two
acknowledgements: disable the button on submit and never retry a 201.

**Nothing is stored from the request but the file's identity.** Each document is hashed (SHA-256) and its
name, type and size are kept on the case; the bytes themselves are validated and dropped — see
*What is deliberately not in this build*.


### The failure strings, by code

| `code` | HTTP | What the screen does |
|---|---|---|
| `validation_failed` | 400 | attach each `message` to the field named by `field` — `applicantEmail`, `clientCode`, `documents[{CHECK}]`, or `CHECK.field` for a bad value |
| `intake_check_unresolved` | 400 | a document names a check this case does not run; refresh the package, it changed |
| `intake_document_missing` | 400 | the message names the check; ask for that document, do not resubmit the whole set |
| `intake_duplicate_check` | 400 | `requestedChecks` names the same code twice |
| `document_type_not_allowed` | 400 | name the file and the accepted types (PDF, JPEG, PNG) |
| `document_too_large` | 400 | name the file and the limit (5 MiB) |
| `document_limit_exceeded` | 400 | at most 20 documents per intake |
| `client_not_found` | 404 | the client code is wrong, or the client was removed |
| `client_inactive` | 409 | the client is deactivated; the applicant cannot submit at all |
| `client_not_ready` | 409 | the client is missing configuration (the message names it) — a deployment problem to escalate, not a form error |
| `package_not_configured_for_client` | 409 | the client runs a different package; refetch the offer list |
| `check_not_configured_for_client` | 409 | the check is not enabled for this client |
| `check_definition_invalid` | 400 | the frozen definition is unreadable — a data-integrity alarm, escalate |
| `dependency_unavailable` | 503 | OptimumCore could not be asked; **retry is safe** because no case was created |

A `503` is the only retryable answer on this route: every other refusal happens before the case exists, so
retrying reproduces it exactly.

## §E — the resolve (services only)

`POST /internal/intake/resolve` on OptimumCore is what CaseEngine calls before it validates anything. The
browser never calls it — it requires the internal key (`internal` policy), not a user token. It is documented
here because it is the authority on *which* checks a case runs.

```http
POST http://127.0.0.1:5087/internal/intake/resolve
X-Internal-Api-Key: <configured key>
Content-Type: application/json

{ "clientCode": "ACME", "packageCode": "GOLD", "selectedOptionalChecks": ["SALARY"], "freeText": "degree attestation", "locale": "en" }
```

```json
{
  "clientCode": "ACME",
  "packageCode": "GOLD",
  "packageVersion": 1,
  "packageFingerprint": "5b8c…",
  "packagePrice": 850.00,
  "currency": "SAR",
  "checks": [
    {
      "checkCode": "DEGREE_ATTESTATION", "checkNameEn": "Degree attestation", "checkNameAr": null,
      "family": "Education", "version": 3, "fingerprint": "a71e…",
      "isOptional": false, "unitCost": null, "inPackage": true,
      "definitionJson": "{\"code\":\"DEGREE_ATTESTATION\",…}"
    }
  ],
  "quoteTotal": 970.00,
  "matchedKeywords": [ { "checkCode": "DEGREE_ATTESTATION", "keyword": "degree attestation" } ]
}
```

`definitionJson` travels with the answer precisely so CaseEngine validates without a second call. The call is
read-only, cacheable and **fails closed**: a resolve that cannot name the checks is a refusal to start the
case, never a case that runs with none. Its refusals are the codes in the table above — `client_not_found`,
`client_inactive`, `client_not_ready`, `package_not_configured_for_client`, `check_not_configured_for_client`,
`intake_duplicate_check`, `intake_check_unresolved` — answered as an RFC 7807 problem with `code` set.

When the selection is empty of explicit requests, the resolve picks, in order: the package's required
members plus the optional members the applicant selected; otherwise — for a client with **no** package yet —
everything the client adopted. That last branch is the legacy three-spoke behaviour, kept so a client
configured before packages existed still runs.


## The package codes → what the screen does

| `code` | HTTP | Screen behaviour |
|---|---|---|
| `validation_failed` | 400 | attach each `message` to the input named by `field` (`packageCode`, `packageNameEn`, `prices`, `definitionJson`) |
| `client_package_code_exists` | 409 | the client already offers that code — a code is taken per client, not per platform |
| `client_package_not_found` | 404 | the package was retired; refetch the list |
| `client_package_invalid` | 400 | the package body is unreadable, or it names no check |
| `client_check_not_found` | 404 | the package names a check the client has not adopted — offer Adopt, not Retry |
| `client_package_price_missing` | 409 | no amount in any currency; add one before release (and you cannot delete the last one) |
| `client_package_currency_not_priced` | 409 | that currency has no amount on this package |
| `currency_not_found` | 404 | the currency is not in the master; refetch `GET /lookups/currencies` |
| `currency_inactive` | 400 | the currency was deactivated; it cannot be quoted |
| `client_inactive` | 409 | the client is deactivated; nothing about its offer can change |
| `check_package_exists` | 409 | a catalogue package code is taken platform-wide |
| `check_package_in_use` | 409 | a case still runs one of its checks; retry after they close |
| `check_keyword_exists` | 409 | the client already uses that word |
| `check_not_configured_for_client` | 409 | the keyword maps to a check this client has not adopted |
| `dependency_unavailable` | 503 | the case engine could not be asked (retire guards); retry |

## Form rules to mirror

Mirroring these turns a round trip into instant feedback. The server is still the judge.

| Field | Rule |
|---|---|
| package `packageCode` | 1-30 letters, digits, `-`, `.`, `_`; case-folded to upper; unique per client (client packages) or platform-wide (catalogue) |
| `packageNameEn` | required on author; ≤200 characters |
| `checkCodes[]` | ≥ 1; each an **adopted, active** check of this client; no duplicates |
| `prices[]` | ≥ 1; `amount` ≥ 0; one entry per currency; each `currencyCode` active in the master |
| `amount` | rendered with the currency's `decimalPlaces` (0-4). Do not round on the client — send what the user typed |
| quote `selectedOptionalChecks[]` | only codes that appear as optional members; a required code adds nothing |
| keyword `keyword` | 2-100 characters; normalised (trimmed, case-folded, whitespace collapsed) before uniqueness |
| intake `contentType` | `application/pdf`, `image/jpeg`, `image/png` — lower-case, exactly |
| intake `contentBase64` | the raw file, base64-encoded, ≤ 5 MiB **decoded**; ≤ 20 documents per intake |
| intake `values` | keys must be fields of that check's frozen schema; unknown keys are errors, not warnings |

Files at the edge: reject before upload when the browser can see the size. A 5 MiB file is ~6.7 MiB of
base64 in the JSON body, so a gateway body limit below ~8 MiB rejects the request before the engine can
answer with `document_too_large`.

## What is deliberately not in this build

Set expectations in the UI rather than leaving gaps:

| Not available | Why | What closes it |
|---|---|---|
| Storing the uploaded bytes | the intake flow has no object store (decision D3); the case keeps name, type, size and SHA-256 | an object-store writer plus a stored-uri column |
| A KAM adopting a check | `POST …/checks` and the keyword routes are gated on `checks.write`, which a KAM does not hold | gate client-side adoption on `clients.write`, or add a `clients.checks.adopt` grant |
| A price timeline per currency | a price is one current amount per package version; a change is a new version | a price-history table keyed `(packageId, currencyCode, effectiveFrom)` |
| A package-aware retire guard | the guard asks whether any in-flight case runs one of the package's member checks | a `packageCode` filter on `GET /internal/cases/in-flight` |
| Quoting an older offer | the quote reads the client's newest active package | `packageId` in `QuotePackageRequest` |
| The platform default catalogue | a legacy `POST /api/cases` with no client still runs the three built-in checks | refuse an unpinned case at submission |

## Checklist before you call a screen done

1. The nav entry and every action are gated on the **permission claim** (`packages.write`, `prices.write`,
   `checks.write`), not on the role name.
2. Author and Adopt are two buttons, and the copy names the difference: one writes a new offer, one copies a
   standing one and adopts its checks.
3. `version` and `latestVersion` are both rendered; `updateAvailable` drives exactly one badge.
4. Prices render at the currency's `decimalPlaces`, and the last currency has no Delete button.
5. Every publish gate in §A has a message, not a generic "invalid package".
6. The apply screen disables Submit while in flight and never retries a 201.
7. A refused intake shows which check needed which document, not "upload failed".

## See also

* [09 · Client Management](09-Client-Management-Frontend) — the client master, workflow binding, check
  adoption and the design catalogues packages are built from.
* [11 · Client Onboarding](11-Client-Onboarding) — the ladder that releases a client's packages and prices
  before a case may run.
* [02 · Client Module](02-Client-Module) — the case the intake creates, assignment and transitions.
* [03 · Check Creation](03-Check-Creation) — the stage machine each created check walks.
* [15 · Packages and check intake](../15-Packages-and-Check-Intake) — the design record (D1-D6, P0-P8).
* [API reference](../04-API-Reference) — the raw contract and the whole error catalogue.

