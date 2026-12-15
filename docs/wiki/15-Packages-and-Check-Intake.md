# Packages and check intake

The platform used to run exactly three checks per case, because the hub-and-spoke figure it was built from
had exactly three spokes. A client buys a *package* of checks, that package can hold one check or nine, and
two of them may belong to the same family. This page is the design that removes the "three" from the code,
the data and the wire — and it is the record of what has already been done, so the migration does not have
to be reconstructed from memory.

> **Status.** Phases **P0–P7 are implemented and tested** (592 tests green); **P8** is this documentation pass.
> The one deliberate gap is on the record below: intake documents are validated, counted and hashed, but the
> bytes are not persisted yet - an object store is a later phase, not a silent omission.

## The model in one picture

```
OptimumCore (definitions & configuration)                 CaseEngine (execution)
─────────────────────────────────────────                ──────────────────────
CheckDefinition (global catalogue)                         resolve → pin → create checks
   code, family, version, schema, price                      │
        │  client copies (frozen per version)                │  1 case = 1 package + 0..N extra checks
        ▼                                                    ▼
ClientCheckDefinition ──┐                              CaseCheck rows, keyed by checkCode
CheckPackage           ─┼──►  POST /internal/intake/resolve  ──►  1..N rows per case
  (1..N checks, price)  │        (read-only, cacheable,            │
ClientCheckKeyword     ─┘         fails closed)                   ▼
                                                          SpokeEngine runs each check
                                                          (same stage machine as today)
```

The only cross-service call in the new flow is `POST /internal/intake/resolve`. CaseEngine remains the
executor **and** the validator of a case; it does not call back into OptimumCore to validate an intake.

## Decisions

| # | Decision | Why |
|---|---|---|
| D1 | The check **code** is the identity. The **family** is open metadata, not a closed list. | A client may define a check the platform has never heard of; adding one must not need a deployment. |
| D2 | CaseEngine both executes and validates a case. No validation round trip. | The checks and their stage machines already live there; a second call could only disagree. |
| D3 | Documents are **base64 in the intake payload** from day one. | The applicant portal has no object store in the flow yet; size limits are handled at the edge, not by adding a hop. |
| D4 | An optional check carries **its own price**. | A package price plus per-check prices is what the client's order form actually says. |
| D5 | Check keywords are **client-scoped**, unique on `(ClientId, KeywordNormalized)`. | Two clients may use the same word for different checks; a global vocabulary would collide. |
| D6 | A case is **1 package + 0..N extra checks**. | The package is the sold unit; extras are the ad-hoc additions a KAM agrees with the client. |

## Ownership split

| Service | Owns |
|---|---|
| **OptimumCore** | Definitions and configuration: the check catalogue, per-client frozen copies, packages, keywords, rules-as-data, prices. |
| **OptimaFY.Core** | Shared, pure validation primitives (`CheckDefinitionSchema`, `CheckDataValidator`) and the check vocabulary (`CheckFamily`, `CheckPlan`). |
| **CaseEngine** | resolve → validate → create → pin → lifecycle and BPM. It is the only place a case changes state. |
| **SpokeEngine** | Runs one check and reports its stage machine. It never decides which checks exist. |

## What P0 changed (implemented)

**Identity.** `SpokeType` is no longer the identity of a check anywhere in the pipeline.

| Before | After |
|---|---|
| `SpokeCheck.Type : SpokeType` | `CaseCheck.CheckCode : string` + `Family : string` |
| key `(CaseId, Type)` on `CaseSpokeChecks` | key `(CaseId, CheckCode)` on `CaseChecks` |
| `CaseFile.SpokesToRun : IReadOnlyList<SpokeType>` | `CaseFile.ChecksToRun : IReadOnlyList<CheckPlan>` |
| `CaseSpokeUpdatedPayload.Spoke` | `CaseCheckUpdatedPayload.CheckCode` + `Family` |
| `CaseChecksStartedPayload.Spokes : SpokeType[]` | `CaseChecksStartedPayload.Checks : { CheckCode, Family }[]` |
| `SpokeStartRequestedPayload.Spoke` | `…CheckCode` + `Family` |
| `CaseAggregation.Aggregate((SpokeType, CheckResult)[])` | `Aggregate((string CheckCode, CheckResult)[])` |
| `CaseResponse.SpokeChecks[] { spoke }` | `CaseResponse.Checks[] { checkCode, family }` |
| `/internal/cases/{id}/spokes/{spoke}/result` | `/internal/cases/{id}/checks/{checkCode}/result` |
| `/api/spokes/{id}/{spoke}/…` | `/api/checks/{id}/checks/{checkCode}/…` |

**Families are data.** `CheckFamily` (in `OptimaFY.Core.Domain.Spokes`) seeds `Education`, `Employment`,
`Certification` and treats any other value as valid (trimmed, `Other` when empty). A definition that
predates families gets its family derived from its code prefix (`DEGREE_ATTESTATION` → `Education`), so an
already-pinned case still groups correctly.

**Compatibility, deliberately kept:**

* The legacy route shapes stay as aliases. `SpokeType` survives, frozen, as the vocabulary of those aliases;
  it maps onto a check code (`Education` → `EDUCATION`) and nothing else.
* Published event type names did **not** change (`case.checks-started`, `case.spoke-updated`, `spoke.*`).
  Only their payloads gained `checkCode`/`family`. Consumers also still read a legacy `spoke` integer, so a
  message produced before the deploy is projected instead of dropped.

**The platform default is now a named constant, not a fallback identity.** A case whose client has no
configuration (or no client at all) runs `PlatformCheckCatalog.Defaults` — the same three checks it always
ran. *Planned:* P6 makes pinning mandatory for a client intake, at which point this constant stops being
reachable from the intake path.

**Schema.** CaseEngine and SpokeEngine now have EF migrations (`InitialCaseChecks`, `InitialSpokeChecks`) and
a design-time factory each. Local development still uses `EnsureCreated`; a deployed environment should set
`Database:Migrate=true` against a **fresh** database, because a database created by `EnsureCreated` has no
migration history and cannot be baselined automatically.

## The 1..N rule

| Layer | Rule |
|---|---|
| Cases | `CaseFile.Checks` is keyed by `(CaseId, CheckCode)`. One row per check, any number of rows. |
| Aggregation | `CaseAggregation` was already N-agnostic: any `Negative` wins, else any `Utv`, else `Positive`; empty or non-terminal is `Pending`. |
| Reporting | Group by `Family`; never assume one row per family. |
| Dispatch | One `spoke.checks-started` command per check, each carrying its own code. |
| Closure | `MarkSufficient` requires every check to be terminal, whatever the count. |

## Check definitions *(implemented — P1/P2)*

A definition is a code, a family, a version and a JSON schema of the evidence it needs. Publishing a new
version freezes a copy for every client that adopted the check, so a running case never sees a definition
change under it.

* The structural types and validators live in **`OptimaFY.Core.Validation`** (`CheckDefinitionSchema`,
  `CheckDefinitionValidator`, `CheckDataValidator`), so OptimumCore authors and CaseEngine validates with the
  same code. That is what makes D2 (no validation round trip) possible rather than aspirational.
* `ErrorCatalog` (also in Core) describes every code in `ErrorCodes`; a test reflects over the constants and
  fails when one is added without a description.
* Data validation runs `CheckDataValidator` against the client's frozen copy; failures are reported per
  field, not as a single string.
* **Families are data but publishing needs one.** A check is created with a family (or gets one at publish);
  publishing without one is `400 check_family_missing`. The family is frozen onto the version row and copied
  to `ClientCheckDefinition.Family`, so a case reports under the heading it started with.

## Packages *(implemented — P3)*

A package is a named, priced set of checks with 1..N members. It is what a client subscribes to; a case
always names one package and may add extra checks on top (D6). Optional members carry their own price (D4),
so a package quote is `packagePrice + Σ(selected optionalUnitCost)`.

| Layer | Shape |
|---|---|
| Catalogue | `CoreCheckPackages` + immutable `CoreCheckPackageVersions` (canonical JSON, fingerprint, price, currency, member count) |
| Publish gates | `package_has_no_checks` · `duplicate_check_in_package` · `optional_check_needs_price` · `check_package_invalid` (unknown member) · `check_not_published` (retired or unpublished member) |
| Client copy | `CoreClientCheckPackages` - one active per client, frozen price, cascade-adopts every member check |
| Quote | `price + Σ(unitCost of the optional members actually dispatched)` |
| Retire guard | `check_package_in_use` while an in-flight case still runs one of its checks |

Adopting a package is deliberately **one** write path: it copies the package and adopts its checks through
the same replace-don't-edit rule a single check adoption uses, so a package can never name a check the client
does not actually have.

## Keywords *(implemented — P4)*

Check keywords let an applicant's free-text request ("I need my degree attested") map onto a check code.
They are client-scoped and unique per client (D5), which means every keyword lookup needs a client in
context — in the portal apply flow and in the admin vocabulary screen alike. A keyword that maps to no check
of the client is a configuration error (`409 check_not_configured_for_client`), surfaced in the client screen
rather than silently ignored. Matching is normalised (trimmed, whitespace collapsed, case-folded) and the
longest match wins, so "degree attestation" is not also reported as "degree".

## Intake *(implemented — P5/P6)*

```
POST /internal/intake/resolve      (OptimumCore; read-only, cacheable, fails closed)
  { clientCode, packageCode?, requestedChecks[]?, selectedOptionalChecks[]?, freeText?, locale? }
    → { packageCode, packageVersion, packageFingerprint, packagePrice, currency,
        checks: [{ checkCode, family, version, fingerprint, isOptional, unitCost, inPackage, definitionJson }],
        quoteTotal, matchedKeywords }
```

`definitionJson` travels with the answer precisely so CaseEngine validates without a second call (D2).

CaseEngine then runs **resolve → validate → create → pin → dispatch** at `POST /api/cases/intake`:

| Step | Rule |
|---|---|
| Resolve | an unready/inactive/unknown client, a wrong package, a duplicate or unadopted check is a refusal — never an empty resolution |
| Validate | ≥ 1 document per check (`intake_document_missing`); PDF/JPEG/PNG (`document_type_not_allowed`); base64 (`validation_failed`); ≤ 5 MiB each and ≤ 20 per intake (`document_too_large`, `document_limit_exceeded`); values validated against the frozen schema, reported per field as `CHECK.field` |
| Create | the case row is written **after** every check above passes, so a refusal leaves nothing behind |
| Pin | `CaseConfigurationSnapshot` + `CasePackageSnapshot`: the workflow, package and check fingerprints the case started under |
| Dispatch | `CaseFile.Activate` raises `case.activated`, `case.checks-started` and one `spoke.checks-started` per check, and requests the `case.intake-received` notification in the same outbox transaction |

A resolve that fails closed is a refusal to start the case — never a case that runs with no checks.

## Applicant case creation *(implemented)*

The applicant portal drives the same pipeline from OptimumCore (`/api/v1/core/applicant`):

1. **Discover** — `GET /packages` and `GET /packages/{packageCode}` expose only the packages and frozen check
   schemas the applicant's own client has adopted.
2. **Upload per check** — `POST /case-documents` stores the bytes in `ApplicantCaseDocuments` (applicant +
   application number + check reference), hashes them and runs `IDocumentOcrEngine`. The stub parses MRZ zone
   text (`PassportMrz`) deterministically; an HTTP provider is configured with `Ocr:Provider|Endpoint|ApiKey`.
   A detected document type outside the check's expected `documentTypes` (optional `ocrExtract` object; MRZ
   types by default) is flagged.
3. **Draft + reminder** — `POST /drafts` auto-saves `{ persona, identity, checks: [{ checkReference, checkCode,
   values, documentIds[] }] }` under a `DRF-MMYYYY-{SHORT}-NNNNNN` number; untouched drafts get a
   `case.draft-reminder` email with a resume deep link, and saving resets the reminder window.
4. **Validate → acknowledge → LOA → sign** — validation runs the frozen schema and requires a document per
   check; the acknowledgment, LOA HTML, signature (JPEG ≤1 MB or typed name) and signed LOA PDF
   (`SimpleLoaPdfRenderer`, dependency-free `%PDF-1.4`) follow in order.
5. **Payment** — `B2C` clients submit details of a payment already completed on the frontend (reference,
   `paidAt`, amount, optional itemisation); the backend validates it against the resolved quote and stores one
   `ApplicantPayments` row per reference (`409` on reuse; a rejected row is retryable). `B2B` clients skip
   payment. Nothing calls a payment gateway.
6. **Create** — submission calls CaseEngine's internal intake; the case reference is
   `MMYYYY-{SHORT}-{000001}` (customer short name = `Client.ClientCode`, yearly reset). Documents and payment
   are attached to that reference, the draft becomes `Submitted`, and the acknowledgement carries the
   reference and case date.
7. **After creation** — case view, insufficiency document upload (for a check the case runs, while an
   insufficiency is open), notification history and the ALCOA+ activity log are all served from the applicant
   vertical.

## Deliberate gaps on the record

| Gap | Why it is acceptable now | What closes it |
|---|---|---|
| Document bytes are validated and hashed, not stored | The portal has no object store in the flow (D3); `CaseDocuments` keeps file name, type, size and SHA-256, so the evidence is identifiable | an object-store writer plus a `StoredUri` column |
| `ClientReadiness` still requires a package-free configuration to be "ready" | existing clients were configured before packages existed; requiring one would take them all offline | a migration that assigns a package to every active client, then a readiness rule that requires it |
| The package retire guard asks about the package's member checks | the in-flight surface is keyed by check code; a package is exactly its members | a `packageCode` filter on `GET /internal/cases/in-flight` |
| `PlatformCheckCatalog.Defaults` is still reachable for a case with no client | legacy `POST /api/cases/` still accepts a case without a client code | P6 follow-up: refuse an unpinned case at submission, not at activation |


## Phases

| Phase | Scope | Estimate | Status |
|---|---|---|---|
| P0 | Check identity: rename, `Family`, migrations, delete the default-spoke identity | 1.5 d | **done** |
| P1 | Validators and `ErrorCatalog` in `OptimaFY.Core` | 1.5 d | **done** |
| P2 | Check definitions (catalogue, versions, client copies, publish gates) | 1.5 d | **done** |
| P3 | Packages (1..N checks, prices, optional members) | 2 d | **done** |
| P4 | Client adoption and keywords (client-scoped) | 1 d | **done** |
| P5 | `POST /internal/intake/resolve` | 1.5 d | **done** |
| P6 | Intake pipeline (base64 documents → validation → case → pin → dispatch) | 3 d | **done** |
| P7 | Notification for the new events (`case.intake-received`, `case.intake-rejected`) | 0.5 d | **done** |
| P8 | Wiki and runbooks (this page, `04`, `13`, `10`, `09`) | 1 d | **done** |

≈ 13.5 dev days, delivered in order. The gaps that remain are listed above, with what closes each one.

## Risks on record

| Risk | Handling |
|---|---|
| Base64 documents inflate the intake payload | Cap the body at the gateway and validate size per document before decoding; a rejected document is a validation error, never a partial case. |
| Client-scoped keywords force a client into every lookup | The client is already mandatory for a pinned case; the admin screen filters by client by default. |
| Client-specific checks weaken catalogue governance | Families and codes stay in the catalogue; a client copy can only freeze a version, never fork the meaning of a code. |
| `EnsureCreated` → migrations needs coordination | Ship the baseline migrations, drop local databases once, and set `Migrate=true` only against a fresh database. |

## See also

* [10 · Packages & Check Intake](14-Implementation-Guide/10-Packages-and-Check-Intake) — the front-end
  contract for the catalogue, the client packages, the prices, the keywords and the pinned intake, endpoint
  by endpoint with its request and response strings.
* [Case lifecycle](03-Case-Lifecycle) — the stage machine each check still walks.
* [API reference](04-API-Reference) — the new package, keyword, resolve and intake routes and payloads.
* [Messaging and outbox](05-Messaging-and-Outbox) — the frozen event type names, the inbox/outbox pattern and
  the `notification.requested` the intake writes.
* [OptimumCore](13-OptimumCore) — where definitions, clients, packages and keywords live.
* [Roadmap and known gaps](10-Roadmap-and-Known-Gaps) — what the pipeline still does not do (object store,
  package-aware readiness).

