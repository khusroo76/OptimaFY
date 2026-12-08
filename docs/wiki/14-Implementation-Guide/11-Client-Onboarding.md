# 11 · Client Onboarding — the ladder that releases a client

> **Engine:** `OptimaFY.OptimumCore` · **Gateway prefix:** `/api/v1/core` · **Direct host (internal):**
> `http://127.0.0.1:5087` · **Swagger:** `/swagger`
>
> Business flow: a client record is authored (client master, country, workflow, checks, packages, prices,
> personal-data fields — [09](09-Client-Management-Frontend) and [10](10-Packages-and-Check-Intake)), then
> **submitted** for review, **approved or rejected** by a reviewer, and **published**. Publication writes an
> immutable snapshot of the configuration, so an auditor compares the live record against the exact bytes
> that were released.
>
> The design rationale — why onboarding is a second axis next to `Client.Status`, what each decision names,
> why the snapshot is rebuilt on every publish — is in
> [16 · Client onboarding](../16-Client-Onboarding). This page is the contract the SPA is built against.

## The ladder

```
Draft ──submit──► Submitted ──approve──► Approved ──publish──► Published
  ▲                   │                                            │
  │                   └──reject (reason)──► Rejected ──submit──┐    │
  └──────────── edit ◄──────────────────────────────────────────────┘
```

`onboardingStatus` is one of `Draft`, `Submitted`, `Rejected`, `Approved`, `Published` (enum values 1-5).
Four rules the UI has to honour:

| Rule | What it means on screen |
|---|---|
| Every decision names the **configuration version** it was taken on | always render `configurationVersion` next to the status; a decision without a version is not explainable |
| **Any** configuration change bumps `configurationVersion` and drops a submitted/approved/published record back to `Draft` | after any write in chapters 09/10, refetch the record — the Submit button comes back and the pending review is void |
| `publishedVersion` is kept when the live version moves | a live client that was edited shows `Published` + `hasUnpublishedChanges: true`, not `Draft` |
| Each decision is an immutable row in the history | `GET …/history` is the authority; do not reconstruct it from the timestamps on the record |

## Permission matrix — three different jobs

| Capability | Permission | `admin` | `key_account_manager` | `team_leader` |
|---|---|---|---|---|
| Read the record, the history, the publication, the client audit | `clients.read` / `clientaudit.read` | yes | yes | yes |
| Open the reviewer's screen | `clients.review` | yes | yes | **yes** |
| Submit (and resubmit) for review | `clients.onboarding.submit` | yes | **yes** | no |
| Approve / reject | `clients.review` | yes | yes | **yes** |
| Publish | `clients.publish` | yes | yes | no |
| Maintain personal-data fields | `personaldata.write` | yes | **yes** | no |
| Maintain countries and currencies | `lookups.write` | yes | **no** | no |
| Read the onboarding dashboard | `clients.reports.read` | yes | yes | yes |

Authoring, deciding and releasing are three separate grants on purpose. The seeded KAM role happens to hold
all three **and** the reviewer's screen — so in a single-operator deployment one person can walk the whole
ladder. A deployment that wants a four-eyes review takes `clients.review` away from the KAM role; the API
needs no change for that.

## Screen map

| Screen | Routes it needs |
|---|---|
| **Onboarding board** (dashboard) | `GET /api/v1/core/reports/onboarding`, `GET /api/v1/core/clients` |
| **Onboarding record** (author) | `GET` · `POST …/submit` on `/api/v1/core/clients/{clientId}/onboarding` |
| **Review screen** (reviewer) | `GET …/onboarding/review`, `POST …/onboarding/approve`, `POST …/onboarding/reject`, `POST …/onboarding/publish` |
| **Release view** (auditor) | `GET …/onboarding/publication`, `GET …/onboarding/history` |
| **Client history** | `GET /api/v1/core/clients/{clientId}/audit` |
| **Personal data** | `GET` · `POST` · `PUT` · `DELETE /api/v1/core/clients/{clientId}/personal-data` |
| **Reference data** | `GET` · `POST` · `PUT` · `PATCH /api/v1/core/lookups/countries` and `…/currencies` |

Everything here answers the **v1 envelope** ([09](09-Client-Management-Frontend#the-envelope)); paged reads
are `{ items[], pagination{ pageNumber, pageSize, totalRecords, totalPages } }` inside `data`.

## §A — the record and the ladder

| Method | Path | Permission | Body |
|---|---|---|---|
| `GET` | `/api/v1/core/clients/{clientId}/onboarding` | `clients.read` | — |
| `POST` | `/api/v1/core/clients/{clientId}/onboarding/submit` | `clients.onboarding.submit` | — |
| `POST` | `/api/v1/core/clients/{clientId}/onboarding/approve` | `clients.review` | — |
| `POST` | `/api/v1/core/clients/{clientId}/onboarding/reject` | `clients.review` | `{ reason }` |
| `POST` | `/api/v1/core/clients/{clientId}/onboarding/publish` | `clients.publish` | — |
| `GET` | `/api/v1/core/clients/{clientId}/onboarding/history` | `clients.read` | — |
| `GET` | `/api/v1/core/clients/{clientId}/onboarding/publication` | `clients.read` | — |

Every write answers the same record projection, so the screen renders one shape:

```http
GET /api/v1/core/clients/6c1f7d20-…/onboarding
Authorization: Bearer eyJ...
```

```json
{
  "success": true,
  "message": "OK",
  "data": {
    "clientId": "6c1f7d20-…",
    "clientCode": "ACME",
    "onboardingStatus": "Submitted",
    "configurationVersion": 7,
    "publishedVersion": 5,
    "submittedAt": "2026-12-08T09:40:00+00:00",
    "approvedAt": null,
    "rejectedAt": "2026-12-07T16:02:00+00:00",
    "rejectionReason": "Package GOLD is not priced in AED.",
    "publishedAt": "2026-12-06T11:15:00+00:00",
    "hasUnpublishedChanges": true
  },
  "errors": null
}
```

The `message` of a write says what just happened and is safe to toast verbatim: *"Submitted for review at
configuration v7."*, *"Approved at configuration v7."*, *"Rejected; the author edits and resubmits."*,
*"Published release 3 at configuration v7."*

```http
POST /api/v1/core/clients/6c1f7d20-…/onboarding/reject
Authorization: Bearer eyJ...
Content-Type: application/json

{ "reason": "Package GOLD is not priced in AED." }
```

A rejection **requires** a reason (400 `validation_failed` on `reason`), because the reason *is* the
instruction the author works from. Render `rejectionReason` prominently on a `Rejected` record instead of a
bare badge; the next `submit` clears it.

`submit` is also the **resubmission** after a rejection — the history records which one it was.

`onboardingStatus` and `status` are two axes: `Rejected` is "the configuration was not accepted",
`Inactive` is "do not do business with this client". Never render one as the other.

### History and the release

`GET …/onboarding/history` is a bare array of decisions, newest first:

```json
[
  { "id": "9d31…", "action": "Submitted",  "configurationVersion": 7, "reason": null,                              "actorName": "Sara Al-Otaibi", "occurredAt": "2026-12-08T09:40:00+00:00" },
  { "id": "7c02…", "action": "Rejected",   "configurationVersion": 6, "reason": "Package GOLD is not priced in AED.", "actorName": "Faisal Al-Amri", "occurredAt": "2026-12-07T16:02:00+00:00" },
  { "id": "5a19…", "action": "Submitted",  "configurationVersion": 6, "reason": null,                              "actorName": "Sara Al-Otaibi", "occurredAt": "2026-12-07T15:20:00+00:00" }
]
```

`action` is `Submitted`, `Resubmitted`, `Approved` or `Rejected`. `reason` is present on a rejection and on
nothing else.

`GET …/onboarding/publication` is the release that is **live** — the newest one, by `publicationNumber`:

```json
{
  "clientId": "6c1f7d20-…",
  "clientCode": "ACME",
  "publicationNumber": 3,
  "configurationVersion": 5,
  "fingerprint": "4b7d9f0c2e…",
  "publishedBy": "Faisal Al-Amri",
  "publishedAt": "2026-12-06T11:15:00+00:00",
  "snapshotJson": "{\"clientCode\":\"ACME\",\"countryCode\":\"SA\",…}"
}
```

A client that was never published answers **409 `client_not_published`** — render "not released yet", not an
error page. `snapshotJson` is large and is meant for a diff/download, not for a table cell: an auditor
compares it with the live configuration **by value**, and `fingerprint` is the short string to show.


## §B — the review screen

`GET /api/v1/core/clients/{clientId}/onboarding/review` (`clients.review`) answers everything a reviewer needs
in one call: the record, what a publication would release, and — when something is missing — exactly which
rule blocks it. It runs the **same validation** as `publish`, so the screen can never promise a release the
publish call then refuses.

```json
{
  "success": true,
  "message": "Review blocked: country, packages.",
  "data": {
    "onboarding": { "onboardingStatus": "Submitted", "configurationVersion": 7, "…": "…" },
    "countryCode": null,
    "countryName": null,
    "caseflowDefinitionId": "optimafy-case-lifecycle",
    "caseflowVersion": 2,
    "checks": [
      { "checkCode": "DEGREE_ATTESTATION", "checkNameEn": "Degree attestation", "family": "Education", "version": 3, "origin": "Catalog" }
    ],
    "packages": [
      {
        "packageId": "d41f0c8a-…", "packageCode": "GOLD", "packageNameEn": "Gold verification pack",
        "version": 1, "origin": "Authored",
        "prices": [ { "currencyCode": "SAR", "amount": 850.00, "isPriceInclusiveWithTax": false, "decimalPlaces": 2 } ]
      }
    ],
    "personalDataFields": [
      { "fieldCode": "nationalId", "labelEn": "National ID", "fieldType": "Text", "version": 1, "isRequired": true }
    ],
    "blockingIssues": ["country", "packages"],
    "history": [ { "action": "Submitted", "configurationVersion": 7, "…": "…" } ]
  },
  "errors": null
}
```

`blockingIssues` is empty when the record would publish. Each entry is a **stable rule code** the UI maps to a
sentence and a link to the screen that fixes it:

| Code | Rule | Where the author fixes it |
|---|---|---|
| `client-inactive` | the client is deactivated | reactivate on the client screen |
| `country` | no country set, or the country is not in the active master | the client's country — see *What is deliberately not in this build* |
| `caseflow` | no active workflow binding | `PUT …/caseflow` ([09](09-Client-Management-Frontend)) |
| `checks` | the client has adopted no check | `POST …/checks` ([09](09-Client-Management-Frontend)) |
| `packages` | the client offers no active package | `POST …/packages/adopt` or author one ([10](10-Packages-and-Check-Intake)) |
| `package-price` | a package carries no amount in any currency | the price list ([10](10-Packages-and-Check-Intake)) |
| `personal-data` | the client pins no personal-data field | §D below |

`publish` refuses with **409 `client_publish_blocked`** and the same codes in its message:
*"Client 'ACME' cannot be published: country, packages."* Show that message as a checklist, not as a failure.

Two states worth handling explicitly:

* `onboardingStatus != "Approved"` → `publish` answers **409 `client_onboarding_state_invalid`**. Hide the
  Publish button unless the record is `Approved`; do not let the reviewer discover it by clicking.
* The record changed while the reviewer was reading it (`configurationVersion` moved) → the decision is taken
  on the **current** version, and the history records that. Refetch on window focus so the reviewer sees it.

## §C — the client's own audit trail

| Method | Path | Permission | Query |
|---|---|---|---|
| `GET` | `/api/v1/core/clients/{clientId}/audit` | `clientaudit.read` | `?action=&entityType=&pageNumber=&pageSize=` |

```json
{
  "success": true,
  "message": "OK",
  "data": {
    "items": [
      {
        "id": "c1a2…",
        "action": "package.authored",
        "entityType": "package",
        "entityId": "d41f0c8a-…",
        "entityLabel": "GOLD",
        "configurationVersion": 7,
        "summary": "ACME authored package 'GOLD' v1 with 3 checks in 2 currencies.",
        "detailJson": "{\"code\":\"GOLD\",…}",
        "actorName": "Sara Al-Otaibi",
        "occurredAt": "2026-12-08T09:30:00+00:00"
      }
    ],
    "pagination": { "pageNumber": 1, "pageSize": 25, "totalRecords": 1, "totalPages": 1 }
  },
  "errors": null
}
```

This is **not** `GET /api/v1/audit`: that one is filtered by actor and answers "what did this member of staff
do?", this one is filtered by client and answers "what happened to this client, in order, and under which
configuration version?". It survives the actor leaving the company, and a KAM may read it. `action` and
`entityLabel` are API contract — add, never rename — so a filter built on them keeps working.

`entityType` is one of `client`, `onboarding`, `caseflow`, `check`, `package`, `price`, `personal-data`.
`action` is dotted and stable: `client.created` / `client.updated` / `client.country-changed`,
`onboarding.submitted` / `onboarding.resubmitted` / `onboarding.approved` / `onboarding.rejected` /
`onboarding.published`, `caseflow.bound`, `check.added` / `check.authored` / `check.updated` /
`check.retired`, `package.authored` / `package.updated` / `package.checks-updated` / `package.retired`,
`price.set` / `price.removed`, `personaldata.added` / `personaldata.updated` / `personaldata.retired`.


## §D — personal-data fields

The fields every case for this client must carry. They hang off the **client**, not off a check: a check may
be optional or retired, but the applicant's identity and contact details have to exist before a case can be
worked at all.

| Method | Path | Permission | Body / query |
|---|---|---|---|
| `GET` | `/api/v1/core/clients/{clientId}/personal-data` | `clients.read` | `?includeRetired=true` |
| `POST` | `/api/v1/core/clients/{clientId}/personal-data` | `personaldata.write` | `{ fieldCode, labelEn, fieldType?, isRequired?, labelAr?, displayOrder? }` |
| `PUT` | `/api/v1/core/clients/{clientId}/personal-data/{fieldId}` | `personaldata.write` | `{ labelEn, fieldType?, isRequired?, labelAr?, displayOrder? }` |
| `DELETE` | `/api/v1/core/clients/{clientId}/personal-data/{fieldId}` | `personaldata.write` | — (retire) |

```http
POST /api/v1/core/clients/6c1f…/personal-data
Authorization: Bearer eyJ...
Content-Type: application/json

{ "fieldCode": "nationalId", "labelEn": "National ID", "labelAr": "رقم الهوية", "fieldType": "Text", "isRequired": true, "displayOrder": 1 }
```

201 → `"Field nationalId added at v1."`, and the row:

```json
{
  "id": "5e8a…",
  "fieldCode": "nationalId",
  "labelEn": "National ID",
  "labelAr": "رقم الهوية",
  "fieldType": "Text",
  "isRequired": true,
  "version": 1,
  "displayOrder": 1,
  "status": "Active",
  "createdAt": "2026-12-08T09:20:00+00:00",
  "updatedAt": null
}
```

`fieldType` is `Text`, `Number`, `Date`, `Boolean`, `Email` or `Phone` (case-insensitive; omitted means
`Text`). A field is **versioned rather than edited**: every write freezes the body into a version row with a
fingerprint, so a case that captured v2 is still explainable after the field was revised to v3 and retired.
`PUT` therefore answers `"Field nationalId revised to v2."`, and `version` on the row is what a case pins.

`DELETE` retires; it never deletes (`{ fieldId, status: "Retired" }`). **A code stays taken after retirement**
— re-adding `nationalId` answers **409 `personal_data_field_exists`** — because a case that stored a value
under that code must never point at a different field. List with `?includeRetired=true` to show retired rows
greyed out; the default list is active only, ordered by `displayOrder` then `fieldCode`.

## §E — reference data

Countries (ISO 3166-1 alpha-2) and currencies (ISO 4217) are **data, not enums**: a client points at a
country, a price points at a currency, and neither may be invented by a client's author.

| Method | Path | Permission | Body / query |
|---|---|---|---|
| `GET` | `/api/v1/core/lookups/countries` | `lookups.read` | `?includeInactive=true` |
| `POST` | `/api/v1/core/lookups/countries` | `lookups.write` | `{ code, nameEn, nameAr?, phoneCode? }` |
| `PUT` | `/api/v1/core/lookups/countries/{code}` | `lookups.write` | `{ nameEn, nameAr?, phoneCode? }` |
| `PATCH` | `/api/v1/core/lookups/countries/{code}/active` | `lookups.write` | `{ isActive }` |
| `GET` | `/api/v1/core/lookups/currencies` | `lookups.read` | `?includeInactive=true` |
| `POST` | `/api/v1/core/lookups/currencies` | `lookups.write` | `{ code, nameEn, decimalPlaces?, nameAr?, symbol? }` |
| `PUT` | `/api/v1/core/lookups/currencies/{code}` | `lookups.write` | `{ nameEn, decimalPlaces?, nameAr?, symbol? }` |
| `PATCH` | `/api/v1/core/lookups/currencies/{code}/active` | `lookups.write` | `{ isActive }` |

```json
[
  { "code": "SA", "nameEn": "Saudi Arabia", "nameAr": "السعودية", "phoneCode": "+966", "isActive": true,  "createdAt": "2026-12-08T08:00:00+00:00", "updatedAt": null },
  { "code": "AE", "nameEn": "United Arab Emirates", "nameAr": "الإمارات", "phoneCode": "+971", "isActive": false, "createdAt": "2026-12-08T08:00:00+00:00", "updatedAt": "2026-12-08T08:30:00+00:00" }
]
```

```json
[
  { "code": "SAR", "nameEn": "Saudi Riyal", "nameAr": "ريال سعودي", "symbol": "ر.س", "decimalPlaces": 2, "isActive": true, "createdAt": "2026-12-08T08:00:00+00:00", "updatedAt": null },
  { "code": "KWD", "nameEn": "Kuwaiti Dinar", "nameAr": "دينار كويتي", "symbol": "د.ك", "decimalPlaces": 3, "isActive": true, "createdAt": "2026-12-08T08:00:00+00:00", "updatedAt": null }
]
```

- **Codes are conformed, not rejected**: `sa` is stored `SA` and `sa` again answers 409 `country_code_exists`
  (`currency_code_exists` for currencies). A country code is exactly two letters, a currency code exactly
  three; anything else is `validation_failed`.
- `decimalPlaces` is 0-4 (default 2) and is the precision **every** amount in that currency renders at: KWD 3,
  JPY 0. A bad value is `currency_precision_invalid`.
- A row is **never deleted** — clients and prices point at it. `PATCH …/active` is the only off switch, and
  the response says `"Country SA activated."` / `"Currency KWD deactivated."`. Deactivating a currency stops
  new prices in it; it does not re-price anything that already exists.
- `LookupSeeder` lays down 20 countries and 20 currencies on start-up, **idempotently**: a row that already
  exists is left exactly as it is, so an operator's rename or deactivation is never undone by a restart.


## §F — the onboarding dashboard

| Method | Path | Permission |
|---|---|---|
| `GET` | `/api/v1/core/reports/onboarding` | `clients.reports.read` |

```json
{
  "success": true,
  "message": "OK",
  "data": {
    "draft": 12,
    "submitted": 3,
    "rejected": 1,
    "approved": 2,
    "published": 40,
    "total": 58,
    "awaitingReview": 3,
    "liveWithUnpublishedChanges": 5,
    "activePackages": 71,
    "pricedCurrencies": 4
  },
  "errors": null
}
```

Every counter is computed from one grouped query, never stored, so a tile can never disagree with the record it
counts. `awaitingReview` is the same number as `submitted` — it is the tile the reviewer works from.
`liveWithUnpublishedChanges` is the number that needs attention: those clients are live **and** their
configuration moved since the release, so what an auditor would compare is already behind.

## Error codes → what the screen does

| `code` | HTTP | Screen behaviour |
|---|---|---|
| `validation_failed` | 400 | attach each `message` to the input named by `field` (`reason`, `fieldCode`, `labelEn`, `fieldType`, `code`, `decimalPlaces`) |
| `client_not_found` | 404 | back to the list |
| `client_inactive` | 409 | banner: reactivate before submitting |
| `client_onboarding_state_invalid` | 409 | the ladder step does not apply now; refetch the record and render only the legal actions |
| `client_publish_blocked` | 409 | render the blocker codes as a checklist with a link to each fixing screen |
| `client_not_published` | 409 | "not released yet" on the release view, not an error |
| `client_rejection_reason_required` | 400 | the reject dialog must not submit empty |
| `personal_data_field_invalid` | 400 | the field type or the code is not valid |
| `personal_data_field_exists` | 409 | the code is taken, including by a retired field |
| `personal_data_field_not_found` | 404 | refetch the field list |
| `country_not_found` / `currency_not_found` | 404 | the row was removed from the master; refetch the picker |
| `country_code_exists` / `currency_code_exists` | 409 | the code is taken (case-insensitive) |
| `country_inactive` / `currency_inactive` | 400 | the row is deactivated; reactivate it before pointing at it |
| `currency_precision_invalid` | 400 | `decimalPlaces` is outside 0-4 |
| `forbidden` | 403 | hide the control that produced it — the permission claim was missing |

## Form rules to mirror

| Field | Rule |
|---|---|
| `reason` (reject) | required, trimmed, non-empty; it is shown to the author verbatim |
| personal-data `fieldCode` | 1-50 letters, digits, `-`, `_`; unique per client **including retired**; immutable after create |
| personal-data `labelEn` | required; `labelAr` optional (the reviewer sees both) |
| `fieldType` | one of `Text`, `Number`, `Date`, `Boolean`, `Email`, `Phone`; omit for `Text` |
| `displayOrder` | integer; the list sorts by it, then by `fieldCode` |
| country `code` | exactly two letters, stored upper-case |
| currency `code` | exactly three letters, stored upper-case |
| currency `decimalPlaces` | 0-4, default 2; the render precision for every amount in that currency |


## What is deliberately not in this build

| Not available | Why it matters on screen | What closes it |
|---|---|---|
| **Setting a client's country through the API** | `Client.CountryCode` exists and `country` is a publish blocker, but no route writes it — `POST`/`PUT /clients` do not accept it, `Client.SetCountry` has no caller. A client created through the SPA therefore **cannot clear `country`**, so `publish` refuses | a `PUT /api/v1/core/clients/{clientId}/country { countryCode }` route — the domain method already exists |
| A notification when a decision is taken | an approve or reject reaches the author only through the client audit trail; there is no message | a `notification.requested` in the same unit of work, like `case.intake-received` |
| Publication gating the intake | `publish` is the last rung and `client_not_published` exists, but readiness (`client-inactive` / `caseflow` / `checks`) never consults the release, so a case can start for an unpublished-but-ready client | a `published` term in `ClientReadiness` once every active client has been published once |
| A price timeline | a price is the *current* amount per package version; there is no "what did it cost in March?" | a price-history table keyed `(packageId, currencyCode, effectiveFrom)` |
| Deleting a client, a package or a lookup row | retire/deactivate is audit-trailed and reversible; delete is not | — (deliberate) |

The first row is the one to raise with a product owner: **the ladder is complete, but a client created
through the SPA has no way to acquire a country — and `country` blocks publication.** Until that route exists,
the country has to be seeded out of band.

## Checklist before you call a screen done

1. Every action is gated on the **permission claim** (`clients.onboarding.submit`, `clients.review`,
   `clients.publish`), not on the role name — and an illegal ladder step is not rendered at all.
2. `configurationVersion` is visible next to the status, and any configuration write refetches the record.
3. `Published` + `hasUnpublishedChanges: true` renders as "live, with changes not yet released", not "Draft".
4. The reject dialog requires a reason, and a rejected record shows `rejectionReason` prominently.
5. `blockingIssues` render as a checklist with a link to the screen that clears each one.
6. The release view shows `publicationNumber`, `configurationVersion`, `fingerprint`, who and when — and
   offers `snapshotJson` as a download, not as a table cell.
7. A retired personal-data field is still listed with `?includeRetired=true` and cannot be re-created.
8. Nothing on this page is rendered for a token without `clients.read`.

## See also

* [09 · Client Management](09-Client-Management-Frontend) — the client master, workflow binding, check
  adoption and the design catalogues.
* [10 · Packages & Check Intake](10-Packages-and-Check-Intake) — the packages and prices a release covers, and
  the intake a released client receives.
* [16 · Client onboarding](../16-Client-Onboarding) — the design record for the ladder, the blockers and the
  publication snapshot.
* [13 · OptimumCore](../13-OptimumCore) — roles and permissions as data, audit trail, migrations.
* [API reference](../04-API-Reference) — the raw contract and the whole error catalogue.

