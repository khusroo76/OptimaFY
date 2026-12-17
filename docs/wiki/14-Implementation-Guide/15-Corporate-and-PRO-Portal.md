# 15 · The corporate (PRO) portal and the IMS corporate screens

> **Status: built (roadmap item 19, slices 1-10, plus the slice 11 monthly invoice sweep).** Registration
> against a client (the item-18 business-partner switches), review, the two-step sign-in, password change and
> reset, profile, the wallet ledger, the corporate users, the corporate permission flags (with the portal's own
> `/users` surface), the B2B case submission with the case dashboard (portal and IMS), the insufficiency
> document upload and the notification log, the three payment methods' draw-down, the invoices / Finance
> dashboard, the monthly invoice sweep and the IMS List Corporate catch-up are implemented and tested; the
> corporate emails use their own `corporate.*` templates. See
> [What is not built](#what-is-not-built-yet) for the remainder.

Two surfaces share one record: a **corporate** (the PRO / business-partner organisation, `Corporates`) and its
**users** (`Pros` rows that carry `CorporateId`, Q20). The portal lives under `/api/v1/core/corporate` and is
anonymous for registration and the demo request, `pro`-token for everything else. The IMS surface lives under
`/api/v1/core/corporates` and is gated on `corporates.*` permissions.

## The flow

```
GET  /api/v1/core/corporate/clients    → the clients that accept business partners (the form's picker)
POST /api/v1/core/corporate/register   → corporate bound to the client, Pending - or Active when the client auto-approves
IMS: POST /api/v1/core/corporates/{id}/review { reviewStatus, paymentMethod, remarks } → Active
POST /api/v1/core/corporate/sign-in     → challenge + one-time code emailed
POST /api/v1/core/corporate/verify-otp  → access + refresh token (role: pro), profile
GET  /api/v1/core/corporate/profile|wallet
POST /api/v1/core/corporate/password/change/request → code; /password/change/confirm → new password
POST /api/v1/core/corporate/password/forgot          → code (also how an invited user sets a first password)
```

### `POST /api/v1/core/corporate/register`

```http
POST /api/v1/core/corporate/register
Content-Type: application/json

{
  "clientCode": "ACME",
  "corporateName": "Al Noor Trading Est.",
  "tradeName": "Al Noor",
  "businessActivity": "Trading",
  "website": "https://alnoor.example",
  "countryOfRegistration": "SA",
  "countryOfOperation": "SA",
  "city": "Riyadh",
  "contactName": "Layla Hassan",
  "email": "layla@alnoor.example",
  "password": "Optima#2026-corporate",
  "phoneNumber": "966500000111",
  "corporateRegistrationId": "CR-1010101010",
  "corporateType": "LIMITED_LIABILITY",
  "sponsor": "OptimaFY",
  "contactType": "OWNER",
  "address": "Riyadh",
  "logoUrl": null
}
```

```json
{
  "success": true,
  "message": "Corporate Al Noor Trading Est. registered.",
  "data": {
    "corporateId": "…",
    "corporateCode": "CORP-1A2B3C4D",
    "clientCode": "ACME",
    "corporateName": "Al Noor Trading Est.",
    "email": "layla@alnoor.example",
    "reviewStatus": "pending"
  },
  "errors": null
}
```

`clientCode` is the item-18 gate: the client must exist (`validation_failed` on `clientCode` otherwise), be
active, published, and have *Enable business partners* on. When any of those does not hold the registration is
refused with `403 corporate_registration_closed`. When the client also has *Auto-approve business partners* on,
the corporate lands **Active** with no payment method (remark says it was auto-approved) and the response's
`reviewStatus` reads `active` instead of `pending`.

`referenceCode` is the alternative for a client that hands its partners a code: the code **is** the client
selector, so the form may send it instead of `clientCode`. The code is canonicalised (trimmed, upper case) and
must be a live code some client issued — an unknown or revoked code answers `400 reference_code_invalid`
*before* the client's switches are read, so a caller cannot probe which clients exist. The client that issued
the code must have *Reference-based registration* on (`403 corporate_registration_closed` otherwise), and a
`clientCode` sent alongside the code must name the same client (`validation_failed` on `referenceCode`). A
redemption (`useCount`, `lastUsedAt`) is recorded on the same save as the corporate it admitted, so a refused
registration never uses a code up. Sending neither field is a `validation_failed` on `clientCode`.

The registering person becomes the corporate's **primary owner**: a `Pro` row with `CorporateId` set and a
credential under `userType = Pro` keyed by the email. Refusals: `validation_failed` (a missing field),
`password_policy` (one error per unmet rule), `duplicate_corporate_email` (the mailbox already belongs to a
staff member, a PRO or another corporate's user), `corporate_registration_closed` (client not accepting
business partners).

### `POST /api/v1/core/corporate/sign-in` and `/verify-otp`

Two steps, exactly like the applicant portal: the password returns a challenge and emails a one-time code
(`isDev: 1` echoes the code on a host with `OptimumCore:Auth:AllowDevOtpResponse=true`), and only the code
returns the tokens.

```http
POST /api/v1/core/corporate/sign-in
Content-Type: application/json

{ "email": "layla@alnoor.example", "password": "Optima#2026-corporate", "isDev": 1 }
```

```json
{
  "success": true,
  "message": "A one-time code has been sent to your email.",
  "data": {
    "challengeId": "otp_9f3a1c2b",
    "expiresAt": "2026-12-17T10:05:00+00:00",
    "expiresInSeconds": 300,
    "purpose": "sign-in"
  }
}
```

`POST /api/v1/core/corporate/verify-otp { challengeId, otp }` answers the session:

```json
{
  "success": true,
  "message": "Authentication successful.",
  "data": {
    "accessToken": "…",
    "tokenType": "Bearer",
    "expiresAt": "2026-12-17T11:00:00+00:00",
    "user": {
      "userId": "…",
      "corporateId": "…",
      "corporateCode": "CORP-1A2B3C4D",
      "corporateName": "Al Noor Trading Est.",
      "email": "layla@alnoor.example",
      "fullName": "Layla Hassan",
      "reviewStatus": "active",
      "roles": ["pro"],
      "permissions": ["create_case", "view_billing", "view_all_cases", "manage_users"]
    },
    "sessionId": "…",
    "refreshToken": "…",
    "refreshExpiresAt": "2026-12-17T18:00:00+00:00",
    "profile": { "…": "same shape as GET /profile" }
  },
  "errors": null
}
```

A **Pending** corporate may sign in and see its status; a **Suspended** or **Rejected** one is refused with
`corporate_not_active` (403). The refresh token rotates on the shared `/api/v1/core/auth/refresh` route and
rebuilds a `pro` token (a corporate suspended in the meantime cannot refresh its way back in); the refresh
re-reads the permissions from the `Pro` row, so a grant or a revoke reaches the next token.

### Corporate permissions

A corporate user holds any combination of four flags (roadmap item 19, slice 4): `create_case` (submit a B2B
case), `view_billing` (wallet, charges, invoices), `view_all_cases` (every case the corporate submitted, not
only the caller's own) and `manage_users` (the portal's `/users` surface). The primary owner holds **all four
implicitly** and cannot be demoted or removed; its response prints every code. A new invited user holds none
until one is granted.

- On the wire the set is a list of codes on the member (`permissions`) and a full replacement on an edit -
  omitting `permissions` keeps what the user has; an unknown code is `validation_failed` (field
  `permissions`).
- The token carries one `corporate_permission` claim per code and keeps the single role `pro` - the role is
  what `CaseActorRoles.ToActor` maps, so the actor stays `CaseActor.Pro`.
- Every trade action passes the gate (`CorporateGate`): the account is active (`account_inactive`), the
  corporate is **Active** (`corporate_not_active` - a Pending one reads "pending review"), and the caller holds
  the permission the action needs (`corporate_permission_denied`, 403). Profile and status stay readable to a
  Pending corporate; user management does not.
- The portal's `/users` routes share one implementation (`CorporateMembers`) with the IMS CorpPro Users List,
  scoped to the corporate of the token's subject - the corporate id never comes from the body.

### Passwords: change and reset

A bearer token alone never replaces a password: the mailbox proves itself with a one-time code, exactly as on
the applicant portal.

| Step | Route | Body | Answers |
|---|---|---|---|
| 1 | `POST /api/v1/core/corporate/password/change/request` (`pro` token) | `{ currentPassword, isDev? }` | `challengeId` + a code emailed (`purpose: "password-change"`) |
| 2 | `POST /api/v1/core/corporate/password/change/confirm` (anonymous) | `{ challengeId, otp, newPassword, confirmPassword? }` | `{ proId, corporateId, changedAt, sessionsRevoked }` |
| 1' | `POST /api/v1/core/corporate/password/forgot` (anonymous) | `{ email, isDev? }` | `challengeId` + a code emailed (`purpose: "password-reset"`) |

Both flows end at the same confirm route. The gates, in order:

- the change request needs the **current password** (`current_password_invalid` otherwise), and an unknown
  mailbox on the forgot route answers `corporate_user_not_found`;
- the confirmation judges the new password against the **policy before the code is redeemed**, so a weak
  password (`password_policy`, field `newPassword`) or a mismatch (`password_mismatch`) does not burn the
  challenge;
- only a `password-reset` challenge can be redeemed - a sign-in code answers `otp_invalid`;
- a **Suspended** or **Rejected** corporate cannot replace a password (`corporate_not_active`), and a
  deactivated user answers `account_inactive`;
- on success every live session of the user is revoked (`revokedReason = password-changed`), the change is
  audited as `corporate.password-changed`, and `auth.password-changed` is queued to the mailbox.

**An invited user** (added by the IMS, `mustSetPassword = true`) has an unusable hash, so no password opens the
account: the first password is set through `password/forgot` - the code proves the mailbox, and the
confirmation replaces the hash and clears the flag. The portal must sign the user out after a confirmed
change, because the session that asked for it is revoked too.

## The portal endpoints

| Method and path | Auth | What it answers |
|---|---|---|
| `GET /api/v1/core/corporate/clients` | anonymous | The registration picker: active, published clients with *Enable business partners* on, each with `clientCode`, `clientNameEn`, `clientNameAr`, `countryCode`, `autoApprove` |
| `POST /api/v1/core/corporate/register` | anonymous | Registers the corporate against a client (Pending, or Active when the client auto-approves) and its primary owner |
| `POST /api/v1/core/corporate/sign-in` | anonymous | Password step: emails a one-time code |
| `POST /api/v1/core/corporate/verify-otp` | anonymous | Code step: tokens + profile |
| `POST /api/v1/core/corporate/password/change/request` | `pro` token | Change password, step 1: proves the current password and emails a code |
| `POST /api/v1/core/corporate/password/change/confirm` | anonymous | Change password, step 2: code + new password → every session revoked |
| `POST /api/v1/core/corporate/password/forgot` | anonymous | Forgot password (also an invited user's first password): emails a code |
| `POST /api/v1/core/corporate/demo-requests` | anonymous | "Request for demo" — `{ fullName, email, phoneNumber?, corporateName?, message? }` |
| `POST /api/v1/core/corporate/feedback` | `pro` token | The feedback form: `{ rating, comment? }` → **201** `{ id, clientId, rating, comment, submittedAt }` for the client the caller's corporate is bound to |
| `GET /api/v1/core/corporate/profile` | `pro` token | The corporate profile (see below) |
| `PUT /api/v1/core/corporate/profile` | `pro` token | Partial edit of the profile; an omitted field keeps its value |
| `GET /api/v1/core/corporate/wallet` | `pro` token | The wallet header and its entries |
| `GET /api/v1/core/corporate/users` | `pro` token + `manage_users` | The corporate's users, each with `permissions` codes |
| `POST /api/v1/core/corporate/users` | `pro` token + `manage_users` | Invite a user: `{ fullName, email, phoneNumber?, permissions? }` |
| `PUT /api/v1/core/corporate/users/{proId}` | `pro` token + `manage_users` | Edit name/phone, replace `permissions`, activate or deactivate |
| `DELETE /api/v1/core/corporate/users/{proId}` | `pro` token + `manage_users` | Remove a user (the primary owner is refused) |
| `POST /api/v1/core/corporate/users/{proId}/resend-invite` | `pro` token + `manage_users` | Fresh invitation hash + set-password flag |
| `GET /api/v1/core/corporate/packages` | `pro` token (Active) | The packages of the corporate's client, each with its checks and prices |
| `GET /api/v1/core/corporate/packages/{packageCode}` | `pro` token (Active) | One package with the frozen field schema of each check |
| `POST /api/v1/core/corporate/cases` | `pro` token + `create_case` | B2B submission on behalf of an applicant → **201**; charged under the corporate's payment method |
| `POST /api/v1/core/corporate/submissions/{submissionId}/payment` | `pro` token + `create_case` | Records the payment reference of a held `pay_on_submit` submission → its case is created and released |
| `GET /api/v1/core/corporate/cases` | `pro` token (Active) | Case dashboard: cards, filtered rows, paging |
| `GET /api/v1/core/corporate/cases/{referenceNumber}` | `pro` token (Active) | One case view |
| `GET /api/v1/core/corporate/billing/summary` | `pro` token + `view_billing` | The Finance dashboard summary |
| `GET /api/v1/core/corporate/invoices` | `pro` token + `view_billing` | The invoices, `status` filter, paged |
| `GET /api/v1/core/corporate/invoices/{invoiceId}` | `pro` token + `view_billing` | One invoice with its lines |

The profile shape (`GET /profile`, also the `profile` of the verified session):

```json
{
  "id": "…",
  "corporateCode": "CORP-1A2B3C4D",
  "clientId": "…",
  "clientCode": "ACME",
  "clientName": "Acme Identity Services",
  "corporateName": "Al Noor Trading Est.",
  "tradeName": "Al Noor",
  "corporateRegistrationId": "CR-1010101010",
  "corporateType": "LIMITED_LIABILITY",
  "businessActivity": "Trading",
  "website": "https://alnoor.example",
  "sponsor": "OptimaFY",
  "logoUrl": null,
  "contactName": "Layla Hassan",
  "email": "layla@alnoor.example",
  "phoneNumber": "966500000111",
  "contactType": "OWNER",
  "address": "Riyadh",
  "countryOfRegistration": "SA",
  "countryOfOperation": "SA",
  "city": "Riyadh",
  "paymentMethod": "wallet_top_up",
  "reviewStatus": "active",
  "remarks": "KYC checked.",
  "createdAt": "2026-12-17T09:00:00+00:00",
  "updatedAt": "2026-12-17T09:10:00+00:00",
  "reviewedAt": "2026-12-17T09:10:00+00:00",
  "reviewedBy": "…",
  "reviewedByName": "Sara Al-Otaibi"
}
```

`paymentMethod` is one of `wallet_top_up`, `monthly_invoice`, `pay_on_submit` (null until Finance decides it);
`reviewStatus` is `pending`, `active`, `suspended` or `rejected`. `clientCode` / `clientName` are the client
the corporate is bound to (null only on rows created before the binding existed). `reviewedByName` resolves
`reviewedBy` when the agent row still exists. `PUT /profile` edits the profile fields including
`tradeName`, `businessActivity`, `website`, `countryOfRegistration`, `countryOfOperation` and `city`, and
**refuses `clientId`** when it differs from the bound client: a corporate does not rebind itself (IMS does).

The wallet is the sum of its ledger, never a stored number:

```json
{
  "corporateId": "…",
  "currency": "SAR",
  "totalToppedUp": 1500.00,
  "totalUsed": 0.00,
  "balance": 1500.00,
  "entries": [
    {
      "id": "…",
      "entryType": "TopUp",
      "amount": 1500.00,
      "signedAmount": 1500.00,
      "currency": "SAR",
      "reference": "BANK-001",
      "note": "Initial top-up",
      "occurredAt": "2026-12-17T09:20:00+00:00",
      "recordedBy": "…"
    }
  ]
}
```

### B2B case submission and the case dashboard

A corporate user with `create_case` submits **on behalf of a person** - the applicant:

```http
POST /api/v1/core/corporate/cases

{
  "applicantName": "Huda Nasser",
  "applicantEmail": "huda@example.com",
  "applicantPhone": "966500000333",
  "subjectName": null,
  "packageCode": "PACK_STANDARD",
  "selectedOptionalChecks": [],
  "documents": [
    { "checkCode": "SALARY", "fileName": "salary.pdf", "contentType": "application/pdf", "contentBase64": "JVBERi…" }
  ]
}
```

The handler runs the trade gate (`create_case`, Active corporate, `corporate_client_missing` when the corporate
has no client), resolves the package against the corporate's client (`IntakeResolution`), finds or creates the
applicant row for `{CLIENTCODE}:{email}` under that client, and sends the intake to CaseEngine with
`submittedByCorporateId` / `submittedByUserId` / `submittedByUserName` stamped on the case. The applicant gets a
`case.created` activity; the case creation is audited as `corporate.case-submitted`. A refused intake leaves no
applicant row behind. Documents are validated by CaseEngine's intake (the same frozen-schema check the
applicant portal gets).

`GET /api/v1/core/corporate/cases` answers the dashboard:

```json
{
  "cards": { "total": 3, "pending": 1, "inProgress": 1, "closed": 1 },
  "rows": [
    {
      "caseId": "…",
      "referenceNumber": "032026-ACME-000001",
      "clientCode": "ACME",
      "clientName": "Acme Identity Services",
      "applicantName": "Huda Nasser",
      "packageCode": "PACK_STANDARD",
      "stage": "InProgress",
      "status": "InProgress",
      "portalStatus": "InProgress",
      "submittedByUserId": "…",
      "submittedByUserName": "Layla Hassan",
      "submittedAt": "2026-12-17T09:00:00+00:00",
      "lastTransitionAt": "2026-12-17T09:00:00+00:00",
      "closedAt": null,
      "isOpen": true
    }
  ],
  "totalCount": 3,
  "page": 1,
  "pageSize": 25
}
```

Query filters: `status` (`pending` for Submitted, `in_progress` for the active stages, `closed` for
Finalised / HandedToQa / Cancelled), `keyword` (reference, client code, package, submitter), `from` / `to` (the
submitted-date window) and `pageNumber` / `pageSize`. The cards always describe the caller's scoped set, before
the filters. **A user without `view_all_cases` sees only the cases they submitted themselves** - in the rows,
the cards and the detail (another user's reference answers 404).

`GET /api/v1/core/corporate/cases/{referenceNumber}` returns the case view (stage, checks, package, quote) for
a case the corporate submitted; any other reference answers 404.

An open insufficiency is answered on the same view through `POST
/api/v1/core/corporate/cases/{referenceNumber}/insufficiencies/{checkCode}/documents` (slice 10, gate
`create_case`). The rules mirror the applicant portal: the corporate must own the case (a non-submitter
without `view_all_cases` gets 404), the insufficiency must be open (`409 insufficiency_not_found`), the check
must be one the case runs (`intake_check_unresolved`) and the applicant row must be the one the corporate's
client owns (`404 applicant_not_found`). The document is stored with purpose `Insufficiency` (OCR and the
`document.uploaded` activity run exactly as on the applicant side), the audit row is
`corporate.insufficiency-document-uploaded`, and **the confirmation email goes to the uploader** - template
`corporate.case.insufficiency-document-uploaded`, so the applicant is never told they uploaded something they
did not.

`GET /api/v1/core/corporate/notifications` is the signed-in user's own notification history - the corporate
mirror of the applicant portal's `/notifications`: the same `IApplicantNotificationGateway` over the
notification engine's recipient history, filtered to the token's mailbox, with the same delivery-state mapping
(`Sent → Delivered`, `Failed/Abandoned → Failed`, otherwise `Pending`).

### The payment methods and their charges

The corporate's payment method (set by the IMS review) decides how a submission is charged (`CorporateCharge`):
an Active corporate with no method answers `409 corporate_payment_method_required`.

| Method | What the submission does | Charge | Response |
|---|---|---|---|
| `wallet_top_up` | checks the wallet balance against the quote (another wallet currency → `409 corporate_wallet_currency_mismatch`; a short balance → `409 corporate_wallet_insufficient`), creates the case, writes a `Usage` ledger entry with the case reference | `paid_wallet` | `status: "submitted"` |
| `monthly_invoice` | creates the case at once and records the price for month-end invoicing | `unbilled` | `status: "submitted"` |
| `pay_on_submit` | **holds** the submission in `CorporatePendingSubmissions` - nothing reaches CaseEngine and no applicant row is created | `awaiting_payment` | `status: "awaiting_payment"` with `pendingSubmission { submissionId, amount, currency, paymentInstructions, createdAt }` |

A held submission is released by `POST /api/v1/core/corporate/submissions/{submissionId}/payment`:

```json
{ "paymentReference": "BANK-001", "paidAt": "2026-12-17T09:30:00+00:00", "amount": 250.00 }
```

The reference must be present and must not settle another charge
(`400 corporate_payment_reference_invalid`), `amount` (when given) must cover the held price
(`validation_failed`, field `amount`), `paidAt` cannot be in the future, and an already-released submission
answers `validation_failed`. On success the case is created (stamped with the **original** submitter, even
when someone else records the payment), the charge turns `paid_on_submit` with the reference and the payment
date, and the submission records the case id and reference. An unknown or another corporate's submission
answers `404 corporate_pending_submission_not_found`.

### Invoices and the Finance dashboard

A `monthly_invoice` submission leaves an `Unbilled` charge. `POST /api/v1/core/corporates/{id}/invoices/generate`
collects the corporate's unbilled charges of a period (`{ "period": "2026-04" }`, the current month when
omitted) into one invoice:

- the number is `INV-MMYYYY-000001`, from a month-scoped counter;
- each charge becomes a line (case reference, description, amount) and turns `Invoiced` with the invoice id;
- the invoice is issued with `dueAt` = the period's end + 14 days;
- a second run for the same period finds no unbilled charge and answers `validation_failed` (field `period`).

**The monthly sweep (slice 11).** `CorporateInvoiceSchedulerJob` (hosted by
`CorporateInvoiceSchedulerHostedService`, the same `PeriodicTimer` shape as the draft reminder sweep, and the
same long-lived-host caveat) bills the **previous UTC month** for every Active `monthly_invoice` corporate that
still holds `Unbilled` charges once the day of the month is at or past `CorporateInvoices:IssueDay` (default
`1`). It calls the same `CorporateBilling.GenerateAsync` Finance triggers by hand, so the numbering, the
`corporate.invoice-issued` audit row and the due date are identical; a repeated tick finds the charges
`Invoiced` and bills nothing. Settings live under `CorporateInvoices` in `appsettings.json`:
`Enabled` (default `true`), `IntervalMinutes` (default `60`) and `IssueDay` (default `1`, clamped to 1-28).
Turning the section off leaves generation to the IMS call only.

`POST /api/v1/core/corporates/{id}/invoices/{invoiceId}/pay { paymentReference?, paidAt?, notes? }` marks the
invoice `paid` (audited `corporate.invoice-paid`); paying again answers `validation_failed`. Invoices are
records only - there is no PDF.

The portal's Finance dashboard is `GET /api/v1/core/corporate/billing/summary` (gate `view_billing`):

```json
{
  "currency": "SAR",
  "walletBalance": 1250.00,
  "totalToppedUp": 1500.00,
  "totalUsed": 250.00,
  "remainingCredit": 1250.00,
  "outstandingTotal": 500.00,
  "outstandingInvoices": 2,
  "monthToDateSpend": 500.00
}
```

`outstandingTotal` / `outstandingInvoices` count the `issued` and `overdue` invoices; `monthToDateSpend` is the
sum of the month's charges (void ones excluded); the wallet figures are sums of the ledger, like the wallet
endpoint itself. The Credit Transactions tab stays on `GET /api/v1/core/corporate/wallet`.

## The IMS endpoints (`/api/v1/core/corporates`)

| Method and path | Permission | What it does |
|---|---|---|
| `GET /` | `corporates.read` | List Corporate: `search`, `status`, `corporateType`, `paymentMethod`, `email`, `phoneNumber`, `clientCode`, `corporateName`, paged; each row carries `profile`, `memberCount`, `pendingInvitations`, `walletBalance`, `walletCurrency`, `applicationsCount` (read from CaseEngine per row, 0 when it is unreachable) |
| `GET /summary` | `corporates.read` | The KPI strip: `totalCorporates`, `pendingCorporates`, `activeCorporates`, `suspendedCorporates`, `totalCorporateUsers`, `totalWalletBalance`, `totalDemoRequests` |
| `GET /{corporateId}` | `corporates.read` | One corporate profile |
| `PUT /{corporateId}` | `corporates.write` | Edit the profile; `clientId` rebinds the corporate to another existing client (`validation_failed` when unknown) |
| `POST /{corporateId}/review` | `corporates.review` | `{ reviewStatus, paymentMethod?, remarks? }` — status + payment method is the approval |
| `GET /{corporateId}/users` | `corporates.read` | CorpPro Users List, each with `isPrimaryOwner`, `isActive`, `invitationPending`, `permissions` |
| `POST /{corporateId}/users` | `corporates.write` | Add a user: creates the `Pro` row, invites it (no password until set) and grants `permissions` |
| `PUT /{corporateId}/users/{proId}` | `corporates.write` | Edit name/phone, replace `permissions`, activate or deactivate |
| `DELETE /{corporateId}/users/{proId}` | `corporates.write` | Remove a user (the primary owner is refused) |
| `POST /{corporateId}/users/{proId}/resend-invite` | `corporates.write` | Fresh invitation hash + set-password flag |
| `GET /{corporateId}/wallet` | `corporates.read` | The wallet header and its entries |
| `POST /{corporateId}/wallet/top-ups` | `corporates.wallet` | `{ amount, currency, reference?, note? }` — Finance records the payment |
| `GET /{corporateId}/applications` | `corporates.read` | The corporate's Applications tab: the four cards and the rows (with `submittedByUserName`), filters `status`, `keyword`, `from`, `to`, paging |
| `GET /{corporateId}/applications/summary` | `corporates.read` | The four cards only |
| `GET /{corporateId}/invoices[/{invoiceId}]` | `corporates.read` | The corporate's invoices and one invoice with its lines |
| `POST /{corporateId}/invoices/generate` | `corporates.wallet` | `{ period? }` — collects the period's unbilled charges into one invoice |
| `POST /{corporateId}/invoices/{invoiceId}/pay` | `corporates.wallet` | `{ paymentReference?, paidAt?, notes? }` — marks the invoice paid |
| `GET /demo-requests` | `corporates.read` | The demo requests, `status` filter (`new`, `contacted`, `closed`) |
| `PATCH /demo-requests/{id}` | `corporates.write` | `{ status, notes? }` |

Grants seeded with the migration: `finance` holds `corporates.read`, `corporates.review`,
`corporates.wallet`, `clients.read`, `lookups.read`; `key_account_manager` adds `corporates.read`,
`corporates.write`, `corporates.review`; `team_leader` reads; `admin` holds all four.

### The error codes this chapter adds

| Code | HTTP | Meaning |
|---|---|---|
| `duplicate_corporate_email` | 409 | The mailbox already belongs to a staff member, a PRO or another corporate's user |
| `corporate_not_found` | 404 | No corporate with that id |
| `corporate_member_not_found` | 404 | No user in that corporate with that id |
| `corporate_user_not_found` | 404 | No corporate user has that email (forgot password) |
| `corporate_not_active` | 403 | The corporate is pending, suspended or rejected and the action is a trade action |
| `corporate_permission_denied` | 403 | The corporate user does not hold the permission the action needs |
| `corporate_client_missing` | 409 | The corporate is not bound to a client yet, so it has no packages to submit against |
| `corporate_payment_method_required` | 409 | The corporate is Active but has no payment method yet |
| `corporate_pending_submission_not_found` | 404 | No held submission with that id belongs to this corporate |
| `corporate_payment_reference_invalid` | 400 | The payment reference is missing or already settles another charge |
| `corporate_review_invalid` | 400 | A review status or payment method outside the accepted vocabulary |
| `corporate_registration_closed` | 403 | The client named by `clientCode` is inactive, unpublished or does not enable business partners |
| `corporate_feedback_closed` | 403 | The client's *Enable feedback* switch is off, so the portal's feedback form is closed |
| `reference_code_invalid` | 400 | The registration's `referenceCode` is unknown or revoked |
| `reference_code_exists` | 409 | An IMS issue named a code that is already issued (codes are unique platform-wide) |
| `reference_code_not_found` | 404 | The client has no such reference code |
| `corporate_wallet_currency_mismatch` | 409 | A movement in another currency than the wallet's |
| `corporate_wallet_insufficient` | 409 | A draw-down would take the balance below zero |
| `corporate_demo_request_not_found` | 404 | No demo request with that id |

## What is not built yet

- **Logo upload** — `logoUrl` is a link; the solution has no object store for corporate logos yet.
- **Filter by Services** (Form Type / Service Type) on List Corporate — the corporate is now bound to a client
  (roadmap item 18), but not to a service or a form type, so those two filters have nothing to read yet.

