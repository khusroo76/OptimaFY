# 12 · Reference & Master Data — the sets every screen borrows from

> **Engine:** `OptimaFY.OptimumCore` · **Gateway prefix:** `/api/v1/core` · **Direct host (internal):**
> `http://127.0.0.1:5087` · **Swagger:** `/swagger`
>
> Business flow: an administrator maintains the vocabularies the platform runs on — countries, currencies and
> their exchange-rate history, document types, genders, marital statuses and languages. A check body or a form
> then **borrows** a list instead of retyping it, and whatever borrows a value **freezes** what the master said at
> that moment. That is the whole rule: one set, many readers, and no reader ever changes because somebody edited
> the master afterwards.
>
> Two houses, one contract. *Countries* and *currencies* are **typed masters**: their rows live in a table with
> invariants of their own (an ISO shape, a decimal precision, a dialling code). *Document types, genders, marital
> statuses and languages* are **flat sets** in `CoreReferenceDataItems`, keyed `(setCode, code)`. Both answer in
> the same shape, so the admin screen renders one table for all six.

## The six sets

| Set key | Name | Shape | Deletable | Who reads it |
|---|---|---|---|---|
| `countries` | Countries | typed master | **no** — deactivate | client country, onboarding, reports |
| `currencies` | Currencies | typed master | **no** — deactivate | package prices, quotes, FX rates |
| `document-types` | Document types | flat set | yes, while unused | `optionsFrom` in check bodies, intake |
| `genders` | Genders | flat set | yes, while unused | personal-data fields, staff records |
| `marital-statuses` | Marital statuses | flat set | yes, while unused | personal-data fields |
| `languages` | Languages | flat set | yes, while unused | client preferences, correspondence |

A set key is **closed**: `GET /reference-data/shoe-sizes` answers `lookup_set_unknown` rather than inventing a
table nobody asked for. The rows are **open data**: a market that needs another document type adds one through the
admin route, which is why nothing in the code branches on these codes.

## Permission matrix — build the nav from these

| Capability | Permission | `admin` | `key_account_manager` | `team_leader` |
|---|---|---|---|---|
| Read a set, a row, a usage list, a rate | `lookups.read` | yes | yes | yes |
| Create, rename, reorder, activate/deactivate, delete a row | `lookups.write` | yes | **no** | no |
| Record a currency rate | `lookups.write` | yes | **no** | no |
| Read / author / revise / retire a client's **own** check | `checks.read` / `checks.write` | yes | no | yes |

A client's author points at a value; only an administrator mints one. Hide the maintenance screen from a KAM
token — it would only 403.

## Screen map

| Screen | Routes it needs |
|---|---|
| **Reference-data landing** | `GET /api/v1/core/reference-data` (the six sets with `totalItems` / `activeItems`) |
| **Set editor** | `GET` · `POST /api/v1/core/reference-data/{set}`, `GET` · `PUT` · `DELETE …/{set}/{code}`, `PATCH …/{set}/{code}/active` |
| **Row detail / refusal dialog** | `GET …/{set}/{code}/usage` |
| **Rate history** | `GET /api/v1/core/reference-data/currencies/rates?currencyCode=SAR&baseCurrencyCode=USD`, `POST …/currencies/{code}/rates`, `GET …/currencies/{code}/rates/as-of` |
| **Legacy pickers (already in the SPA)** | `GET /api/v1/core/lookups/countries`, `GET /api/v1/core/lookups/currencies` — still served |

The legacy `/lookups/countries` and `/lookups/currencies` routes stay where they are: they are what the client
form and the price list already call, and this module is the same tables behind a wider door. Replacing them
would be a frontend change disguised as a backend one.

## The items API — one table for six sets

### `GET /api/v1/core/reference-data`

The landing screen: every set with what it holds.

```json
{ "success": true, "message": "OK", "data": [
  { "code": "countries", "nameEn": "Countries", "nameAr": "الدول",
    "description": "ISO 3166-1 alpha-2 country master, with the international dialling code.",
    "isTyped": true, "isSystem": true, "allowsDelete": false, "totalItems": 12, "activeItems": 12 },
  { "code": "document-types", "nameEn": "Document types", "nameAr": "أنواع المستندات",
    "description": "What a case document may be. A type carries the MIME list and the size cap intake enforces.",
    "isTyped": false, "isSystem": true, "allowsDelete": true, "totalItems": 10, "activeItems": 10 }
], "errors": null }
```

`allowsDelete` is the service answering the question the delete button will ask; `isTyped` tells the screen to
say *deactivate* instead.

### `GET /api/v1/core/reference-data/{set}?includeInactive=false`

The rows, in picker order (`displayOrder`, then label). One row shape for both houses:

```json
{ "setCode": "document-types", "code": "PASSPORT", "labelEn": "Passport", "labelAr": "جواز السفر",
  "description": null, "displayOrder": 10, "attributesJson": null, "isActive": true, "isSystem": true,
  "canDelete": true, "createdAt": "2026-04-01T08:00:00+00:00", "updatedAt": null }
```

`canDelete` is the row's answer, not a guess: it is false while anything holds the value (`GET …/usage` lists
who) and always false for a typed master.

### `POST /api/v1/core/reference-data/{set}` · `PUT …/{set}/{code}` · `PATCH …/{set}/{code}/active`

```http
POST /api/v1/core/reference-data/document-types
{ "code": "TITLE_DEED", "labelEn": "Title deed", "labelAr": "صك الملكية", "displayOrder": 110 }
```

```json
{ "success": true, "message": "document-types item TITLE_DEED added.", "data": { "code": "TITLE_DEED", "isActive": true }, "errors": null }
```

A code is the business key: it starts with a letter, holds up to 50 letters/digits/`-`/`_`, is stored upper-case
and **never changes** — a rename moves the label, not the meaning of a submission that already stored the code.
`PUT` is partial: an omitted member keeps its value. `PATCH …/active` turns a row on or off.

### `DELETE /api/v1/core/reference-data/{set}/{code}`

Only a flat set, and only while nothing holds the value. Two refusals, both deliberate:

| Answer | When | On screen |
|---|---|---|
| `lookup_in_use` (409) | a client, a price, a check or a field holds the value | show the holders from `GET …/{code}/usage`; offer **deactivate** |
| `lookup_delete_not_supported` (409) | the set is a typed master | offer **deactivate** only |

Deactivation is refused the same way while the row is held: a picker that no longer offers a currency the price
list still quotes cannot explain itself. An unused row deactivates freely, and stays in `includeInactive=true`
so it can come back.

### `GET /api/v1/core/reference-data/{set}/{code}/usage`

```json
{ "success": true, "message": "OK", "data": [
  { "setCode": "countries", "itemCode": "SA", "usedByType": "client", "usedById": "…",
    "usedByLabel": "ACME", "snapshotJson": "{\"setCode\":\"countries\",\"code\":\"SA\",\"labelEn\":\"Saudi Arabia\"}",
    "recordedAt": "2026-04-01T08:00:00+00:00", "recordedBy": "admin@optimafy" }
], "errors": null }
```

The usage register is written in the *same unit of work* as the thing that took the value, so the two can never
disagree — and `snapshotJson` is what the master said at that moment, which is what an audit replays.

## Exchange rates — append-only, resolved as of a date

A price is quoted in one currency; a *conversion* is a commercial decision. So the platform never converts on the
fly: it records the rate that was in force and freezes it onto the row that quoted it.

### `POST /api/v1/core/reference-data/currencies/{code}/rates`

```http
POST /api/v1/core/reference-data/currencies/SAR/rates
{ "baseCurrencyCode": "USD", "rate": 3.75, "effectiveFrom": "2026-01-01T00:00:00+00:00" }
```

```json
{ "success": true, "message": "SAR recorded at 3.75 USD.",
  "data": { "currencyCode": "SAR", "baseCurrencyCode": "USD", "rate": 3.75,
            "effectiveFrom": "2026-01-01T00:00:00+00:00", "recordedAt": "2026-04-01T08:00:00+00:00",
            "recordedBy": "admin@optimafy" }, "errors": null }
```

`effectiveFrom` is when the **market** said so, not when it was typed: a rate entered late still applies to the
day it describes. The table is append-only — a correction is a second row recorded later, never an edit — and a
duplicate `(currency, base, effectiveFrom)` is a `currency_rate_exists` (409). Both currencies must exist
(`currency_not_found`, 404).

### `GET …/currencies/{code}/rates/as-of?baseCurrencyCode=USD&asOf=2026-02-15T00:00:00Z`

The newest row **effective on or before** that date — never the newest row. No row yet is
`currency_rate_missing` (400), not a zero: an unknown rate is not a rate of 1.

### `GET …/currencies/rates?currencyCode=SAR&baseCurrencyCode=USD`

The history, newest first — what the rate screen lists.

## Borrowing a list in a check body: `optionsFrom`

A `dropdown` or `multiselect` field may name a set instead of carrying its own options:

```json
{ "code": "IDENTITY", "title": "Identity", "titleAr": "الهوية", "fields": [
  { "code": "documentType", "label": "Document type", "labelAr": "نوع المستند",
    "dataType": "dropdown", "required": true, "optionsFrom": "document-types" } ] }
```

At **publish** — and only at publish — the publisher reads the set once, writes the active rows into the field and
keeps the set key beside them as provenance. What is stored therefore looks like this, and a later rename in the
master cannot change what this version asks:

```json
{ "code": "documentType", "dataType": "dropdown", "optionsFrom": "document-types",
  "options": [
    { "value": "PASSPORT", "labelEn": "Passport", "labelAr": "جواز السفر" },
    { "value": "NATIONAL_ID", "labelEn": "National ID", "labelAr": "الهوية الوطنية" } ] }
```

The option **value is the code**, never the label: a submission that stored `PASSPORT` survives any rename.
Three rules fall out of this, and each is a failure string a form has to render:

| Answer | When |
|---|---|
| `lookup_set_unknown` (400) | the set key is not one of the six, **or** it holds no active rows — publishing is refused rather than freezing an empty picker |
| `check_definition_invalid` / field error | a field declares **both** `optionsFrom` and `options` — publication accepts one or the other |
| — | an **already published** body that carries both keeps validating forever: readers accept every document ever written, writers enforce today's rules |

The same resolution runs on the client-level authoring path below, so a dropdown reads identically whether the
check came from the catalogue or from the client.

## Client-level checks — a check a client writes for itself

Adoption from the catalogue stays at `PUT /clients/{clientId}/configuration/checks`: it moves a published copy.
These routes write a check that has **no catalogue row behind it** — authored by the client's own operators for a
question only that client asks. Both land in the same frozen-copy table, so validation, intake and case snapshots
never learn the difference; only `origin` remembers (`Catalog` / `Authored`).

| Route | Permission | What it does |
|---|---|---|
| `GET /clients/{clientId}/check-definitions?includeRetired=false` | `checks.read` | every check the client holds, catalogue copies and authored alike |
| `GET …/check-definitions/{checkCode}` | `checks.read` | one check, with the body the validator currently reads |
| `GET …/check-definitions/{checkCode}/revisions` | `checks.read` | every recorded revision, newest first |
| `POST …/check-definitions` | `checks.write` | author v1 |
| `PUT …/check-definitions/{checkCode}` | `checks.write` | revise to v+1, in place |
| `DELETE …/check-definitions/{checkCode}` | `checks.write` | retire — never delete |

```http
POST /api/v1/core/clients/{clientId}/check-definitions
{ "checkCode": "IDENTITY", "checkNameEn": "Identity check", "checkNameAr": "فحص الهوية",
  "family": "Education", "definitionJson": "{ … the body with optionsFrom … }" }
```

```json
{ "success": true, "message": "Check IDENTITY authored at v1.",
  "data": { "id": "…", "checkCode": "IDENTITY", "checkNameEn": "Identity check", "family": "Education",
            "origin": "Authored", "version": 1, "status": "Active", "fieldCount": 2,
            "definitionJson": "{ …options frozen… }", "createdAt": "2026-04-01T08:00:00+00:00",
            "retiredAt": null }, "errors": null }
```

The body is put through **the same validator and the same option resolution** as a catalogue publish, so
`lookup_set_unknown` and the field-level rules above apply here unchanged. `family` is required: a check with no
family cannot be grouped in a report.

A revision keeps the row's identity — nothing that pinned the check changes — while the previous body survives in
the revision log. A **catalogue copy has no revision path here**: `client_check_not_authored` (409) tells the
screen to re-adopt a newer published version instead. Retiring stops the check being offered to intake; the row
and its revisions stay, so a submission already validated against it is still explainable.

Audit actions: `client.check-authored`, `client.check-revised`, `client.check-retired`.

## Snapshot on use: a client's country

`PUT /api/v1/core/clients/{clientId}/country` with `{ "countryCode": "SA" }` (or `null` to clear it) is
`clients.write`. The service reads the master, refuses an unknown code (`country_not_found`) or a deactivated one
(`country_inactive`), then freezes what the master said onto the client:

```json
{ "countryCode": "SA",
  "countrySnapshotJson": "{\"code\":\"SA\",\"labelEn\":\"Saudi Arabia\",\"labelAr\":\"المملكة العربية السعودية\",\"phoneCode\":\"966\",\"capturedAt\":\"2026-04-01T08:00:00+00:00\"}" }
```

`countryCode` stays the key — it is what reports group on and what a picker re-selects; the snapshot is what the
screen prints, frozen so an administrator renaming the master tomorrow cannot rewrite the address block of a
client registered today. The same call registers the value in the usage register, which is exactly why that
country row answers `lookup_in_use` to a delete or a deactivation while a client sits in it.

## Failure strings on this page

| Code | Status | Meaning |
|---|---|---|
| `lookup_set_unknown` | 400 | no such set, or the set has no active rows |
| `lookup_item_not_found` | 404 | the set holds no row with that code |
| `lookup_item_exists` | 409 | the set already holds that code |
| `lookup_in_use` | 409 | something holds the value — deactivate, do not delete |
| `lookup_delete_not_supported` | 409 | typed master: deactivate, do not delete |
| `currency_rate_exists` | 409 | a rate for that currency, base and effective moment is already on record |
| `currency_rate_missing` | 400 | no rate on record as of that date |
| `currency_not_found` / `country_not_found` | 404 | the master does not hold that code |
| `country_inactive` / `currency_inactive` | 409 | the row is deactivated; reactivate it first |
| `client_check_not_authored` | 409 | the check was adopted from the catalogue; re-adopt a version instead |
| `client_check_code_exists` | 409 | the client already has an active check with that code |

## Seeds — and why an edit survives a restart

Start-up inserts the six sets' starter rows (`document-types` 10, `genders` 2, `marital-statuses` 4,
`languages` 2, plus the country and currency masters) **only when missing**. A rename, a reordering or a
deactivation an administrator made is never undone by a restart, which is what makes the admin screen worth
trusting. A failed seed never stops the host: these are data, and the missing row can be added through the routes
above.


