# 15 · The corporate (PRO) portal and the IMS corporate screens

> **Status: built (roadmap item 19, slice 1).** Registration, review, sign-in, profile, the wallet ledger and the
> corporate users are implemented and tested. The B2B case submission with its three payment methods and the
> corporate password reset are **not built yet** — see [What is not built](#what-is-not-built-yet).

Two surfaces share one record: a **corporate** (the PRO / business-partner organisation, `Corporates`) and its
**users** (`Pros` rows that carry `CorporateId`, Q20). The portal lives under `/api/v1/core/corporate` and is
anonymous for registration and the demo request, `pro`-token for everything else. The IMS surface lives under
`/api/v1/core/corporates` and is gated on `corporates.*` permissions.

## The flow

```
POST /api/v1/core/corporate/register   → corporate Pending, primary owner created (email + password)
IMS: POST /api/v1/core/corporates/{id}/review { reviewStatus, paymentMethod, remarks } → Active
POST /api/v1/core/corporate/sign-in     → challenge + one-time code emailed
POST /api/v1/core/corporate/verify-otp  → access + refresh token (role: pro), profile
GET  /api/v1/core/corporate/profile|wallet
```

### `POST /api/v1/core/corporate/register`

```http
POST /api/v1/core/corporate/register
Content-Type: application/json

{
  "corporateName": "Al Noor Trading Est.",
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
    "corporateName": "Al Noor Trading Est.",
    "email": "layla@alnoor.example",
    "reviewStatus": "pending"
  },
  "errors": null
}
```

The registering person becomes the corporate's **primary owner**: a `Pro` row with `CorporateId` set and a
credential under `userType = Pro` keyed by the email. Refusals: `validation_failed` (a missing field),
`password_policy` (one error per unmet rule), `duplicate_corporate_email` (the mailbox already belongs to a
staff member, a PRO or another corporate's user).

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
      "roles": ["pro"]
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
rebuilds a `pro` token (a corporate suspended in the meantime cannot refresh its way back in).

## The portal endpoints

| Method and path | Auth | What it answers |
|---|---|---|
| `POST /api/v1/core/corporate/register` | anonymous | Registers the corporate (Pending) and its primary owner |
| `POST /api/v1/core/corporate/sign-in` | anonymous | Password step: emails a one-time code |
| `POST /api/v1/core/corporate/verify-otp` | anonymous | Code step: tokens + profile |
| `POST /api/v1/core/corporate/demo-requests` | anonymous | "Request for demo" — `{ fullName, email, phoneNumber?, corporateName?, message? }` |
| `GET /api/v1/core/corporate/profile` | `pro` token | The corporate profile (see below) |
| `PUT /api/v1/core/corporate/profile` | `pro` token | Partial edit of the profile; an omitted field keeps its value |
| `GET /api/v1/core/corporate/wallet` | `pro` token | The wallet header and its entries |

The profile shape (`GET /profile`, also the `profile` of the verified session):

```json
{
  "id": "…",
  "corporateCode": "CORP-1A2B3C4D",
  "corporateName": "Al Noor Trading Est.",
  "corporateRegistrationId": "CR-1010101010",
  "corporateType": "LIMITED_LIABILITY",
  "sponsor": "OptimaFY",
  "logoUrl": null,
  "contactName": "Layla Hassan",
  "email": "layla@alnoor.example",
  "phoneNumber": "966500000111",
  "contactType": "OWNER",
  "address": "Riyadh",
  "paymentMethod": "wallet_top_up",
  "reviewStatus": "active",
  "remarks": "KYC checked.",
  "createdAt": "2026-12-17T09:00:00+00:00",
  "updatedAt": "2026-12-17T09:10:00+00:00",
  "reviewedAt": "2026-12-17T09:10:00+00:00"
}
```

`paymentMethod` is one of `wallet_top_up`, `monthly_invoice`, `pay_on_submit` (null until Finance decides it);
`reviewStatus` is `pending`, `active`, `suspended` or `rejected`.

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

## The IMS endpoints (`/api/v1/core/corporates`)

| Method and path | Permission | What it does |
|---|---|---|
| `GET /` | `corporates.read` | List Corporate: `search`, `status`, `corporateType`, `paymentMethod`, `email`, `phoneNumber`, paged; each row carries `profile`, `memberCount`, `pendingInvitations`, `walletBalance`, `walletCurrency` |
| `GET /summary` | `corporates.read` | The KPI strip: `totalCorporates`, `pendingCorporates`, `totalCorporateUsers`, `totalWalletBalance`, `totalDemoRequests` |
| `GET /{corporateId}` | `corporates.read` | One corporate profile |
| `PUT /{corporateId}` | `corporates.write` | Edit the profile |
| `POST /{corporateId}/review` | `corporates.review` | `{ reviewStatus, paymentMethod?, remarks? }` — status + payment method is the approval |
| `GET /{corporateId}/users` | `corporates.read` | CorpPro Users List, each with `isPrimaryOwner`, `isActive`, `invitationPending` |
| `POST /{corporateId}/users` | `corporates.write` | Add a user: creates the `Pro` row and invites it (no password until set) |
| `PUT /{corporateId}/users/{proId}` | `corporates.write` | Edit name/phone, activate or deactivate |
| `DELETE /{corporateId}/users/{proId}` | `corporates.write` | Remove a user (the primary owner is refused) |
| `POST /{corporateId}/users/{proId}/resend-invite` | `corporates.write` | Fresh invitation hash + set-password flag |
| `GET /{corporateId}/wallet` | `corporates.read` | The wallet header and its entries |
| `POST /{corporateId}/wallet/top-ups` | `corporates.wallet` | `{ amount, currency, reference?, note? }` — Finance records the payment |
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
| `corporate_not_active` | 403 | The corporate is suspended or rejected |
| `corporate_review_invalid` | 400 | A review status or payment method outside the accepted vocabulary |
| `corporate_wallet_currency_mismatch` | 409 | A movement in another currency than the wallet's |
| `corporate_wallet_insufficient` | 409 | A draw-down would take the balance below zero |
| `corporate_demo_request_not_found` | 404 | No demo request with that id |

## What is not built yet

- **B2B case submission and the three payment methods' draw-down** (`wallet_top_up` debits the ledger,
  `monthly_invoice` records the submission for month-end invoicing, `pay_on_submit` holds the submission for
  a payment reference). The payment method is stored and enforced at sign-in; no submission consumes it yet.
- **Corporate password change and reset** (the portal has sign-in, not yet `password/change` or `password/forgot`).
- **The client gate on the two client switches** (Q24: *Enable business partners*, *Auto-approve business
  partners*) — those fields are roadmap item 18. Today every registration lands Pending.
- **Logo upload** — `logoUrl` is a link; the solution has no object store for corporate logos yet.
- **Filter by Services** (Form Type / Service Type) on List Corporate — the corporate is not yet bound to a client
  or a service, so those two filters have nothing to read.

