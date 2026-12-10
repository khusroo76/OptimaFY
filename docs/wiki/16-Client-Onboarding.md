# Client onboarding (Stage 1)

Stage 1 turns a client record from "a row a KAM created" into "a configuration somebody reviewed and the
platform released". Everything the SPA's onboarding screen needs is here: the ladder, the reviewer's single
screen, per-currency prices, the personal-data fields pinned to a case, the client's own audit trail and the
country/currency masters those features point at.

> **Status.** Implemented and tested — `dotnet build OptimaFY.slnx` is clean and the suite is green at
> **489 tests** (the ladder, the blockers, per-currency pricing, the audit separation and the reference-data
> seed are covered in `OptimumCore/ClientOnboardingTests`, `ClientPackagePriceTests` and
> `ReferenceDataAdminTests`). The migration is `Stage1ClientOnboarding`.

## The ladder

```
Draft ──submit──► Submitted ──approve──► Approved ──publish──► Published
  ▲                   │                                            │
  │                   └──reject (reason)──► Rejected ──submit──┐    │
  └────────────── edit ◄──────────────────────────────────── ┘    │
                  └───────────── edit (bumps the version) ─────────┘
```

| Rule | Why |
|---|---|
| Onboarding is a **second axis** next to `Client.Status`. | `Status` answers "may we do business with this client at all?" and is load-bearing (cases, KAM scope, the client list). Onboarding answers "has its configuration been reviewed and released?". Conflating them would make a rejected client look deactivated. |
| Every decision **names the configuration version** it was taken on. | "Approve what I saw" stays true after the record moves on. |
| Any configuration change **bumps `ConfigurationVersion`** and drops a submitted/approved/published record back to `Draft`. | An approval can never describe a configuration nobody reviewed. |
| `PublishedVersion` is kept when the live version moves. | A case that started under the release is still explainable after the next edit. |
| Each decision is an **immutable row** in `CoreClientApprovals`. | The review screen, the notification trail and the audit report all read the same history. |

## What blocks a release

`PublishAsync` validates the live tables - never a cached flag - and the review screen calls the same
method, so the screen cannot promise a release the publish call then refuses. Each blocker is a stable
code the UI maps to a sentence:

| Code | Rule |
|---|---|
| `client-inactive` | The client is deactivated. |
| `country` | No country is set, or the country is not in the active country master. |
| `caseflow` | The client has no active workflow binding. |
| `checks` | The client has adopted no check. |
| `packages` | The client offers no active package. |
| `package-price` | A package exists but carries no amount in any currency. |
| `personal-data` | The client pins no personal-data field, so a case would have nothing to capture. |

A refused publication answers `client_publish_blocked` (409) with the codes in the message; the review
screen returns them as `blockingIssues` alongside everything that *would* be released.

## The release itself

`POST /onboarding/publish` writes one immutable `CoreClientPublications` row: the serialised configuration
(`snapshotJson`), a SHA-256 `fingerprint` of those exact bytes, the version they were approved at, who
released them and a monotonic per-client `publicationNumber`. The snapshot is rebuilt from the live tables
on every publish - never copied from the previous release - so re-publishing after a change cannot silently
reuse stale bytes. An auditor compares the live record against the release, by value.

## Packages and per-currency prices

A client may offer **several** packages (decision 4); each code has one active version, and each version
carries **one amount per currency** (decision 13) in `CoreClientPackagePrices`, unique on
`(ClientPackageId, CurrencyCode)`.

- Re-pricing a currency **updates that row**; adding a currency adds one. Nothing converts, anywhere: a
  converted price is a commercial decision, not an arithmetic result.
- The **last** currency cannot be removed - a package with no amount cannot be quoted, and publication
  would refuse it anyway.
- A currency must exist in the master and be active. Its `DecimalPlaces` (0-4) is what amounts in it are
  rendered at: KWD is 3, JPY is 0.
- An **authored** package may only name checks the client has already adopted, so a package can never
  promise a check the validator would refuse. A **catalogue** package is still adopted copy-on-adopt
  (`POST /packages/adopt`), which also adopts its member checks.

## Personal-data fields

`CoreClientPersonalDataFields` hangs off the **client**, not off a check: a check may be optional or
retired, but the applicant's identity and contact details have to exist before a case can be worked at all.
A field is `Text | Number | Date | Boolean | Email | Phone`, carries a display order, and is **versioned
rather than edited**: every write freezes the body into `CoreClientPersonalDataFieldVersions` with a
fingerprint, so a case that captured v2 is still explainable after the field was revised to v3 and retired.
A code stays taken after retirement - a case that stored a value under it must never point at a different
field.

## Two audit trails, on purpose

| Trail | Table | Answers | Filtered by |
|---|---|---|---|
| Staff audit | `CoreAuditEntries` | "What did this member of staff do?" | actor |
| **Client audit** | `CoreClientAudit` | "What happened to this client, in order, and under which configuration version?" | client |

The client trail survives the actor leaving the company and is readable by the key account manager
(`clientaudit.read`). Its vocabulary (`ClientAuditActions`) is API contract: add, never rename.

## Reference data

Countries (ISO 3166-1 alpha-2) and currencies (ISO 4217) are **data, not enums**: a client points at a
country, a price points at a currency, and neither may be invented by the client's author. They have their
own master tables, their own routes and their own grants (`lookups.read` / `lookups.write`).

`LookupSeeder` lays down 20 countries and 20 currencies on start-up, **idempotently**: a row that already
exists is left exactly as it is, so an operator's rename or deactivation is never undone by a restart.
Rows are deactivated, never deleted - a retired currency still explains an amount that was quoted in it.

## Routes

| Method & path | Permission | What it does |
|---|---|---|
| `GET /api/v1/core/clients/{id}/onboarding` | `clients.read` | Current rung of the ladder |
| `POST /api/v1/core/clients/{id}/onboarding/submit` | `clients.onboarding.submit` | Submit, or resubmit after a rejection |
| `POST /api/v1/core/clients/{id}/onboarding/approve` | `clients.review` | Approve the submitted version |
| `POST /api/v1/core/clients/{id}/onboarding/reject` | `clients.review` | Reject with a required reason |
| `POST /api/v1/core/clients/{id}/onboarding/publish` | `clients.publish` | Release; validated, blocker-named |
| `GET /api/v1/core/clients/{id}/onboarding/review` | `clients.review` | Everything a reviewer needs in one answer |
| `GET /api/v1/core/clients/{id}/onboarding/history` | `clients.read` | Decisions, newest first |
| `GET /api/v1/core/clients/{id}/onboarding/publication` | `clients.read` | The live release and its fingerprint |
| `GET /api/v1/core/clients/{id}/audit` | `clientaudit.read` | The client's own trail (paged, filterable) |
| `GET /api/v1/core/clients/{id}/packages` | `clients.read` | Offered packages with their prices |
| `POST /api/v1/core/clients/{id}/packages` | `packages.write` | Author a client package |
| `POST /api/v1/core/clients/{id}/packages/adopt` | `packages.write` | Adopt a catalogue package |
| `POST /api/v1/core/clients/{id}/packages/quote` | `clients.read` | Package price plus selected optional members |
| `PUT /api/v1/core/clients/{id}/packages/{packageId}` | `packages.write` | Revise (new version, prices carried over) |
| `DELETE /api/v1/core/clients/{id}/packages/{packageId}` | `packages.write` | Retire the offer |
| `PUT /api/v1/core/clients/{id}/packages/{packageId}/prices/{currency}` | `prices.write` | Set or re-price one currency |
| `DELETE /api/v1/core/clients/{id}/packages/{packageId}/prices/{currency}` | `prices.write` | Remove one currency |
| `GET /api/v1/core/clients/{id}/personal-data` | `clients.read` | Fields pinned to a case |
| `POST /api/v1/core/clients/{id}/personal-data` | `personaldata.write` | Add a field |
| `PUT /api/v1/core/clients/{id}/personal-data/{fieldId}` | `personaldata.write` | Revise a field (new version) |
| `DELETE /api/v1/core/clients/{id}/personal-data/{fieldId}` | `personaldata.write` | Retire a field |
| `GET /api/v1/core/lookups/countries` · `POST` · `PUT /{code}` · `PATCH /{code}/active` | `lookups.read` / `lookups.write` | Country master |
| `GET /api/v1/core/lookups/currencies` · `POST` · `PUT /{code}` · `PATCH /{code}/active` | `lookups.read` / `lookups.write` | Currency master and its precision |
| `GET /api/v1/core/reports/onboarding` | `clients.reports.read` | Dashboard counters, from one grouped query |

`POST /packages` used to be the catalogue adoption route; it is now `POST /packages/adopt`, and
`POST /packages` authors a client package. That is a deliberate break while the surface is unreleased.

## Error codes

| Code | Status | Meaning |
|---|---|---|
| `client_onboarding_state_invalid` | 409 | The action does not apply to the current rung |
| `client_rejection_reason_required` | 400 | A rejection must say why |
| `client_publish_blocked` | 409 | Approved but not runnable; the message names the blockers |
| `client_not_published` | 409 | No release exists yet |
| `client_package_not_found` | 404 | No active package with that id |
| `client_package_code_exists` | 409 | The client already offers that code |
| `client_package_invalid` | 400 | The package names no adopted checks |
| `client_package_price_missing` | 409 | No amount, or the last currency would be removed |
| `client_package_currency_not_priced` | 409 | That currency has no amount on this package |
| `personal_data_field_not_found` / `_exists` / `_invalid` | 404 / 409 / 400 | Field code and type rules |
| `country_not_found` / `country_code_exists` / `country_inactive` | 404 / 409 / 400 | Country master |
| `currency_not_found` / `currency_code_exists` / `currency_inactive` / `currency_precision_invalid` | 404 / 409 / 400 / 400 | Currency master and its 0-4 decimals |

Every one of them is described in `ErrorCatalog`, and `ErrorCatalogTests` fails the build when a constant is
added without a description.

## Deliberate gaps (on the record)

- **No authored-check admin route yet.** A client check can still only be *adopted* from the catalogue
  (`POST /clients/{id}/checks`). The tables for authored checks and their frozen versions exist
  (`ClientCheckDefinitionVersion`, `Origin.Authored`), so the gap is a route and a service, not a schema.
- **The price list is per package version, not per version history.** A revision copies the amounts onto the
  new row and the retired row keeps its own, so an old quote stays explainable, but there is no
  "price timeline" screen.
- **No notification on a decision.** The history row is written; who is told about it is the notification
  engine's job and is not wired yet.
- **A client's country cannot be set through the API.** `Client.CountryCode` exists, `Client.SetCountry`
  exists, and `country` is one of the publish blockers — but no route writes it: `POST`/`PUT
  /api/v1/core/clients` neither accept nor return it. A client created through the SPA therefore cannot clear
  the `country` blocker, so `publish` refuses it until the row is seeded out of band. The fix is one route
  (`PUT /api/v1/core/clients/{id}/country { countryCode }`) over the method that already exists.
- **Publication does not gate the intake.** `publish` is the last rung and `client_not_published` exists, but
  `ClientReadiness` (`client-inactive` / `caseflow` / `checks`) never consults the release, so a case can start
  for an unpublished-but-ready client. Closing it means adding a `published` term to readiness once every
  active client has been published once.

## See also

* [11 · Client Onboarding](14-Implementation-Guide/11-Client-Onboarding) — the front-end contract for the
  ladder, the review screen, the release view, personal data and the two masters, endpoint by endpoint.
* [10 · Packages & Check Intake](14-Implementation-Guide/10-Packages-and-Check-Intake) — the packages and
  per-currency prices a release covers, and the intake a released client receives.
* [09 · Client Management](14-Implementation-Guide/09-Client-Management-Frontend) — the client master,
  workflow binding and check adoption the ladder reviews.
