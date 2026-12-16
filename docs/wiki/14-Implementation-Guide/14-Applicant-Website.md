# 14 · Applicant Website — every endpoint the applicant portal calls

> **Engine:** OptimumCore (`/api/v1/core/applicant`) · **Gateway prefix:** `/api/v1/**` · **Direct host:**
> `http://127.0.0.1:5087` · **Policy:** `policy.applicant` (the token `sub` is the applicant; no applicant
> id ever travels in a body)
>
> **What this page is.** The complete request/response reference for the **31 endpoints** behind the
> applicant website: sign-up, two-step sign-in, password recovery, profile and dashboard, package
> discovery, per-check documents, drafts, acknowledgment, LOA signing, payment and case creation, and
> the follow-up screens. Chapter [13](13-Applicant-Case-Creation) tells the story of the flow; this
> page is the wire contract to build the pages against.

## At a glance

| # | Group | Endpoints | Auth |
|---|---|---|---|
| 1 | Onboarding & session (clients, identity types, MRZ scan, register, sign-in, OTP, passwords) | 9 | anonymous, except `password/change/request` (applicant token) |
| 2 | Profile, identity documents, dashboard | 4 | applicant token |
| 3 | Packages | 2 | applicant token |
| 4 | Case documents (per-check upload, list, fetch) | 3 | applicant token |
| 5 | Drafts (save, list, resume, validate, acknowledgment, LOA, signature, LOA PDF) | 8 | applicant token |
| 6 | Submit, case view, insufficiency upload, notifications, activity | 5 | applicant token |

Everything lives under **one path prefix**:

```
/api/v1/core/applicant
```

Send it to the gateway origin (`http://localhost:5080`) or straight to OptimumCore (`http://127.0.0.1:5087`).
The gateway forwards `/api/v1/core/**` unchanged; there is no rewrite to compensate for.

## Conventions on this page

**Success** is the v1 envelope:

```json
{ "success": true, "message": "OK", "data": { } }
```

**Failure** is the same envelope with `success: false`, a human `message`, and one `errors[]` entry per
unmet rule:

```json
{
  "success": false,
  "message": "One or more validation errors occurred.",
  "errors": [
    { "field": "email", "code": "validation_failed", "message": "A valid email address is required." }
  ]
}
```

- `field` is the **JSON request name** (`identityDocumentExpiry`, `signatureImageBase64`) so the form can
  red-line the input directly. A few endpoints supply a default field for failures that have no validation
  map: `/sign-in` → `password`, `/verify-otp` and `/password/change/confirm` → `otp`, `/password/forgot` →
  `email`, `/password/change/request` → `currentPassword`, `/identity-documents/scan`, `POST /case-documents`
  and the insufficiency upload → `contentBase64`, `POST /cases` → `payment`. On a `401`/`403`/`409`/`503`
  ignore `field` and branch on the HTTP status and `errors[0].code`.
- The HTTP status comes from `ErrorCodes.ToStatusCode`; the table under each endpoint names the status of
  every code that endpoint can answer.
- Raw JSON may include `"errors": null` on success or `"data": null` on failure. The samples here omit
  those nulls; parse by the `success` flag, not by key presence.
- **Lists are wrapped too.** `GET /drafts`, `GET /notifications`, `GET /case-documents` and `GET /packages`
  answer `data: [ ... ]` inside the same envelope, not the raw `{ items, page }` page the v0 endpoints use.
  Only `GET /activity` carries a page object, and it does so *inside* `data` (plus `chainValid`).
- **Signed-in calls** send `Authorization: Bearer <accessToken>`; the token is minted by `POST /verify-otp`,
  not by `/sign-in`. Its `sub` is the applicant id; roles are `["applicant"]` and there are no permission
  claims, so gate the UI on the applicant's own state (`isActive`, `loaSigned`, case status), not on
  permissions.
- **Dev echo (`isDev: 1`).** On a host with `OptimumCore:Auth:AllowDevOtpResponse = true` (the local
  `appsettings.json`), sending `isDev: 1` returns the one-time code in `data.otp` and the generated
  temporary password in `data.temporaryPassword`. On any other host it fails with
  `403 dev_otp_not_enabled`. Anything other than `1` is treated as not set.
- **Refresh.** When the access token expires, rotate it with the ordinary auth refresh call
  (`POST /api/v1/core/auth/refresh`, chapter [01](01-User-Management)); a password change revokes every live
  session, so the portal must sign the applicant out after `password/change/confirm` and
  `password/forgot` + confirm.

## How the steps fit

1. `GET /clients`, `GET /identity-document-types`, `POST /identity-documents/scan` → fill the sign-up form.
2. `POST /register` → account (`201`), then `POST /sign-in` → `POST /verify-otp` → tokens + dashboard.
3. `GET /packages`, `GET /packages/{packageCode}` → pick a package and read the check fields.
4. `POST /drafts` (no draft number) → `draftNumber`; autosave with the same call + `draftNumber`.
5. `POST /case-documents` per check → OCR preview → `POST /drafts` again with `checks[].documentIds`.
6. `POST /drafts/{draftNumber}/validate` → fix until `isValid: true`.
7. `GET /drafts/{draftNumber}/acknowledgment`, `GET /drafts/{draftNumber}/loa` → read before signing.
8. `POST /drafts/{draftNumber}/signature` → signed LOA PDF (sha256 + base64); later
   `GET /drafts/{draftNumber}/loa.pdf`.
9. `POST /cases` → **201** case (`B2C` clients must send the completed payment details).
10. `GET /cases/{referenceNumber}`, `GET /notifications`, `GET /activity`, and
    `POST /cases/{referenceNumber}/insufficiencies/{checkCode}/documents` during an insufficiency.

---

## 1 · Onboarding and session (anonymous)

### 1.1 `GET /clients` — the sign-up client picker

Lists the clients an applicant may register against: active **and published**.

```http
GET /api/v1/core/applicant/clients
```

```json
{
  "success": true,
  "message": "OK",
  "data": [
    {
      "clientCode": "ACME",
      "clientNameEn": "Acme Background Checks LLC",
      "clientNameAr": "أكمي",
      "countryCode": "AE"
    }
  ]
}
```

Answers `200` with `[]` when no client is published yet. No failures of its own.

**UI note:** the sign-up form starts here — the applicant never types a client code.

### 1.2 `GET /identity-document-types` — the sign-up document picker

Lists the reference-data identity-document types (`PASSPORT`, `NATIONAL_ID`, …).

```http
GET /api/v1/core/applicant/identity-document-types
```

```json
{
  "success": true,
  "message": "OK",
  "data": [
    { "code": "PASSPORT", "labelEn": "Passport", "labelAr": "جواز سفر" },
    { "code": "NATIONAL_ID", "labelEn": "National identity card", "labelAr": null }
  ]
}
```

The same codes gate `POST /register`, `POST /identity-documents` and the OCR expectations; an unknown code
answers `identity_document_type_not_allowed`.

### 1.3 `POST /identity-documents/scan` — read a passport MRZ in the browser

The portal reads the machine-readable zone in the browser (or pastes it) and posts the **text**. This build
ships no server-side OCR for the scan: an image payload is refused with `503 mrz_ocr_unavailable` rather
than guessed at. Send `mrzText` directly, or `contentBase64` of a `text/plain` payload.

```http
POST /api/v1/core/applicant/identity-documents/scan
Content-Type: application/json

{
  "mrzText": "P<UTOERIKSSON<<ANNA<MARIA<<<<<<<<<<<<<<<<<<<\nL898902C36UTO7408122F1204159ZE184226B<<<<<10"
}
```

```json
{
  "success": true,
  "message": "Document read.",
  "data": {
    "format": "Td3",
    "documentNumber": "L898902C3",
    "personalNumber": null,
    "nationality": "UTO",
    "dateOfBirth": "1974-08-12",
    "sex": "F",
    "expiryDate": "2012-04-15",
    "surname": "ERIKSSON",
    "givenNames": "ANNA MARIA",
    "fullName": "ANNA MARIA ERIKSSON",
    "expired": true
  }
}
```

`format` is `Td1`, `Td2` or `Td3`. An expired zone still answers `200` with `expired: true` — the scan only
reports facts; `POST /register` is where the expiry is enforced.

| Success | Failures |
|---|---|
| `200` — `{ format, documentNumber, personalNumber, nationality, dateOfBirth, sex, expiryDate, surname, givenNames, fullName, expired }` | `400 validation_failed` (missing `contentBase64`/`mrzText`, bad base64, empty payload) · `400 mrz_unreadable` / `mrz_invalid` (zone lines that do not parse or fail check digits) · `503 mrz_ocr_unavailable` (image payload sent) · `422 document_too_large` (payload over 5 MB) |

### 1.4 `POST /register` — self sign-up against a published client

Creates the applicant account. **No row is written until every check passes**: the client must exist, be
active and be published; the document type must be a reference-data identity-document type; the email and
document number must be unused **for that client** (one mailbox may be an applicant of two clients); a typed
password is judged by the platform password policy.

```http
POST /api/v1/core/applicant/register
Content-Type: application/json

{
  "customerId": "ACME",
  "email": "anna.eriksson@example.com",
  "password": "CorrectHorse#2026",
  "firstName": "Anna Maria",
  "lastName": "Eriksson",
  "fatherName": "Erik",
  "phoneNumber": "+46701234567",
  "dateOfBirth": "1974-08-12",
  "gender": "F",
  "nationality": "UTO",
  "identityDocumentType": "PASSPORT",
  "identityDocumentNumber": "L898902C3",
  "identityDocumentExpiry": "2032-04-15"
}
```

```json
{
  "success": true,
  "message": "Applicant anna.eriksson@example.com registered.",
  "data": {
    "applicantId": "3f9c1a52-7b1e-4d0a-9c42-5e7a8d1b2c34",
    "customerId": "ACME",
    "email": "anna.eriksson@example.com",
    "fullName": "ANNA MARIA ERIKSSON",
    "mustChangePassword": false,
    "warnings": []
  }
}
```

- **Status `201`.** The applicant is *not* signed in — follow with `POST /sign-in`.
- **`password` is optional.** Omitted (or blank) → the platform generates a temporary password and answers
  `mustChangePassword: true`; the applicant receives it by email (and the portal gets it in
  `data.temporaryPassword` only on a dev host with `isDev: 1`).
- **`mrzText` is optional** and only cross-checks: differences and unreadable zones become entries in
  `data.warnings`, never a refusal on their own. The typed expiry *is* enforced (`dateOfBirth` past,
  `identityDocumentExpiry` in the future).
- **`gender`** is `M` or `F`; **`nationality`** is a 2- or 3-letter country code.

| Success | Failures |
|---|---|
| `201` — `{ applicantId, customerId, email, fullName, mustChangePassword, warnings[], temporaryPassword? }` | `400 validation_failed` (all required fields, field-named: `customerId`, `email`, `firstName`, `lastName`, `dateOfBirth`, `gender`, `nationality`, `identityDocumentType`, `identityDocumentNumber`, `identityDocumentExpiry`, `phoneNumber`) · `400 password_policy` · `400 mrz_unreadable` / `mrz_invalid` (supplied `mrzText` unreadable) · `400 identity_document_type_not_allowed` · `403 dev_otp_not_enabled` (`isDev: 1` on a host that refuses it) · `404 client_not_found` · `409 client_inactive` · `409 client_not_published` · `409 duplicate_applicant` (email or document number already used for this client) |

### 1.5 `POST /sign-in` — step 1: password → one-time code

Applicant sign-in is **always two steps**. This call proves the password and sends a 6-digit code to the
applicant's mailbox; it never mints a token.

```http
POST /api/v1/core/applicant/sign-in
Content-Type: application/json

{
  "customerId": "ACME",
  "email": "anna.eriksson@example.com",
  "password": "CorrectHorse#2026"
}
```

```json
{
  "success": true,
  "message": "A one-time code has been sent to your email.",
  "data": {
    "challengeId": "otp_9f3a1c2e",
    "expiresAt": "2026-12-16T10:35:00+00:00",
    "expiresInSeconds": 300,
    "purpose": "sign-in",
    "mustChangePassword": false
  }
}
```

- `challengeId` looks like `otp_` + 8 hex characters; it is **not** the code. If an earlier challenge for the
  applicant was pending it is dropped first, so only the newest code works.
- An unknown client/email answers exactly like a wrong password
  (`401 invalid_credentials`, "The client, email or password is incorrect.") — do not tell the applicant
  which part was wrong.
- Too many failed attempts lock the credential for the configured window (`403 account_locked`, the message
  carries the time to retry).

| Success | Failures |
|---|---|
| `200` — `{ challengeId, expiresAt, expiresInSeconds, purpose: "sign-in", mustChangePassword, otp? }` | `400 validation_failed` (`customerId`, `email`, `password`) · `401 invalid_credentials` · `403 account_locked` · `403 account_inactive` (account or its client deactivated) · `403 dev_otp_not_enabled` |

### 1.6 `POST /verify-otp` — step 2: code → tokens + dashboard

Exchanges the challenge and the emailed code for the session. This is the **only** call that returns an
applicant access token.

```http
POST /api/v1/core/applicant/verify-otp
Content-Type: application/json

{ "challengeId": "otp_9f3a1c2e", "otp": "482915" }
```

```json
{
  "success": true,
  "message": "Authentication successful.",
  "data": {
    "accessToken": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIzZjljMWE1MiJ9.c2lnbmF0dXJl",
    "tokenType": "Bearer",
    "expiresAt": "2026-12-16T11:05:00+00:00",
    "user": {
      "applicantId": "3f9c1a52-7b1e-4d0a-9c42-5e7a8d1b2c34",
      "customerId": "ACME",
      "email": "anna.eriksson@example.com",
      "fullName": "ANNA MARIA ERIKSSON",
      "roles": ["applicant"]
    },
    "sessionId": "sess_8f4c1a9d3b6e2f70",
    "refreshToken": "rt_9c1f7a3e5b2d4c68a1f0e2d3c7b59a84d6e8f01c2b3a4d5e6f708192a3b4c5d",
    "refreshExpiresAt": "2026-12-16T19:05:00+00:00",
    "mustChangePassword": false,
    "dashboard": { "profile": { }, "hasCaseInProgress": false, "casesUnavailable": false, "cases": [], "documents": [], "paymentType": "B2B" }
  }
}
```

- **`data.dashboard` is the same object `GET /dashboard` returns** (section 2.4) — render the landing page
  straight from the sign-in response, then refresh it with the GET.
- A code is single-use. A consumed, expired or wrong code is a `400`; after the configured number of wrong
  tries the challenge is burned and the next attempt answers `429 otp_attempts_exceeded`.
- `mustChangePassword: true` → redirect to the change-password screen before the portal.

| Success | Failures |
|---|---|
| `200` — `{ accessToken, tokenType, expiresAt, user, sessionId, refreshToken, refreshExpiresAt, mustChangePassword, dashboard }` | `400 validation_failed` (`challengeId`, `otp`) · `400 otp_invalid` (unknown challenge or wrong code — indistinguishable on purpose) · `400 otp_expired` · `400 otp_already_used` · `429 otp_attempts_exceeded` · `403 account_inactive` |

### 1.7 `POST /password/change/request` — signed-in: prove current password → code

```http
POST /api/v1/core/applicant/password/change/request
Authorization: Bearer <accessToken>
Content-Type: application/json

{ "currentPassword": "CorrectHorse#2026" }
```

```json
{
  "success": true,
  "message": "A one-time code has been sent to your email.",
  "data": {
    "challengeId": "otp_4b7d0e11",
    "expiresAt": "2026-12-16T10:41:00+00:00",
    "expiresInSeconds": 300,
    "purpose": "password-change",
    "mustChangePassword": false
  }
}
```

This is the one password endpoint that needs the token: the `sub` names the account; `customerId`/`email`
are not sent. Continue with `POST /password/change/confirm` (1.8).

| Success | Failures |
|---|---|
| `200` — challenge (`purpose: "password-change"`) | `400 validation_failed` (`currentPassword` required) · `400 current_password_invalid` · `403 applicant_inactive` · `403 dev_otp_not_enabled` |

### 1.8 `POST /password/change/confirm` — set the new password

Anonymous; the challenge proves who the caller is. Ends **both** the change flow (1.7) and, in practice,
the forgot flow (1.9) — both issue the same `password_reset` challenge purpose.

```http
POST /api/v1/core/applicant/password/change/confirm
Content-Type: application/json

{
  "challengeId": "otp_4b7d0e11",
  "otp": "906255",
  "newPassword": "NewCorrectHorse#2027",
  "confirmPassword": "NewCorrectHorse#2027"
}
```

```json
{
  "success": true,
  "message": "Password changed.",
  "data": {
    "applicantId": "3f9c1a52-7b1e-4d0a-9c42-5e7a8d1b2c34",
    "changedAt": "2026-12-16T10:39:12+00:00",
    "sessionsRevoked": 2
  }
}
```

- **Every live session is revoked** (`sessionsRevoked`), including the one that requested the change — the
  portal must send the applicant back to `/sign-in`. This is deliberate: a password change is when a stolen
  token must stop working.
- `confirmPassword` is optional; when sent it must equal `newPassword` byte-for-byte.
- The password policy is judged **before** the code is redeemed, so a weak password does not burn a valid
  challenge; a failed confirmation leaves the code usable until it expires.

| Success | Failures |
|---|---|
| `200` — `{ applicantId, changedAt, sessionsRevoked }` | `400 validation_failed` (`challengeId`, `otp`, `newPassword`) · `400 password_mismatch` · `400 password_policy` · `400 otp_invalid` / `otp_expired` / `otp_already_used` · `429 otp_attempts_exceeded` · `403 applicant_inactive` |

### 1.9 `POST /password/forgot` — anonymous: client + email → code

```http
POST /api/v1/core/applicant/password/forgot
Content-Type: application/json

{ "customerId": "ACME", "email": "anna.eriksson@example.com" }
```

```json
{
  "success": true,
  "message": "A one-time code has been sent to your email.",
  "data": {
    "challengeId": "otp_c2a8f703",
    "expiresAt": "2026-12-16T10:45:00+00:00",
    "expiresInSeconds": 300,
    "purpose": "password-reset",
    "mustChangePassword": false
  }
}
```

Then call `POST /password/change/confirm` (1.8) with the new password. Unlike `/sign-in`, this endpoint
**does** answer `404 applicant_not_found` when no account matches the client and email — it is a recovery
form, not a credential oracle.

| Success | Failures |
|---|---|
| `200` — challenge (`purpose: "password-reset"`) | `400 validation_failed` (`customerId`, `email`) · `404 applicant_not_found` · `403 applicant_inactive` · `403 dev_otp_not_enabled` |

---

## 2 · Profile, identity documents and dashboard (signed in)

### 2.1 `GET /profile` — the applicant's own record

```http
GET /api/v1/core/applicant/profile
Authorization: Bearer <accessToken>
```

```json
{
  "success": true,
  "message": "OK",
  "data": {
    "id": "3f9c1a52-7b1e-4d0a-9c42-5e7a8d1b2c34",
    "customerId": "ACME",
    "email": "anna.eriksson@example.com",
    "fullName": "ANNA MARIA ERIKSSON",
    "firstName": "Anna Maria",
    "lastName": "Eriksson",
    "fatherName": "Erik",
    "phoneNumber": "+46701234567",
    "dateOfBirth": "1974-08-12",
    "gender": "F",
    "nationality": "UTO",
    "identityDocumentType": "PASSPORT",
    "identityDocumentNumber": "L898902C3",
    "identityDocumentExpiry": "2032-04-15",
    "isActive": true,
    "registeredAt": "2026-12-16T09:58:04+00:00",
    "updatedAt": null
  }
}
```

| Success | Failures |
|---|---|
| `200` — profile | `403 applicant_inactive` · `404 applicant_not_found` (token whose account was removed) |

### 2.2 `PUT /profile` — edit the editable fields

Omitted members keep their value. **Email, customer and the identity document are not editable here** —
the document is what the case validates, so it changes by upload, not by typing. The edit is **locked while
a case is open** (`hasCaseInProgress` on the dashboard / `hasOpenCase` from CaseEngine); the lock fails
closed: if CaseEngine cannot be read the edit is refused with `503 dependency_unavailable`.

```http
PUT /api/v1/core/applicant/profile
Authorization: Bearer <accessToken>
Content-Type: application/json

{
  "fullName": "Anna Maria Eriksson",
  "fatherName": "Erik",
  "phoneNumber": "+46701234567",
  "dateOfBirth": "1974-08-12",
  "gender": "F",
  "nationality": "UTO"
}
```

```json
{
  "success": true,
  "message": "Profile updated.",
  "data": { "id": "3f9c1a52-7b1e-4d0a-9c42-5e7a8d1b2c34", "fullName": "Anna Maria Eriksson", "updatedAt": "2026-12-16T10:12:40+00:00", "…": "…" }
}
```

`data` is the full profile (2.1) after the edit.

| Success | Failures |
|---|---|
| `200` — profile | `400 validation_failed` (`fullName` ≤ 200, `firstName`/`lastName`/`fatherName` ≤ 100, `phoneNumber` ≤ 32, `dateOfBirth` past, `gender` `M`/`F`, `nationality` 2–3 letters) · `403 applicant_inactive` · `404 applicant_not_found` · `409 case_in_progress` · `503 dependency_unavailable` |

### 2.3 `POST /identity-documents` — store a supporting identity document

Uploads the applicant's own identity/verification document (PDF, JPEG or PNG, ≤ 5 MB, base64 with or
without a `data:…;base64,` prefix). The list returned on the dashboard never carries bytes.

```http
POST /api/v1/core/applicant/identity-documents
Authorization: Bearer <accessToken>
Content-Type: application/json

{
  "documentType": "PASSPORT",
  "fileName": "passport-front.pdf",
  "contentType": "application/pdf",
  "contentBase64": "JVBERi0xLjQKJcfsj6IK"
}
```

```json
{
  "success": true,
  "message": "Identity document uploaded.",
  "data": {
    "id": "0c5b2a41-2f4e-4f7a-9b1a-6d2f9e4c7a10",
    "documentType": "PASSPORT",
    "fileName": "passport-front.pdf",
    "contentType": "application/pdf",
    "sizeBytes": 184223,
    "sha256": "9c1f7a3e5b2d4c68a1f0e2d3c7b59a84d6e8f01c2b3a4d5e6f708192a3b4c5d",
    "uploadedAt": "2026-12-16T10:15:22+00:00"
  }
}
```

| Success | Failures |
|---|---|
| `201` — `{ id, documentType, fileName, contentType, sizeBytes, sha256, uploadedAt }` | `400 validation_failed` (`documentType`, `fileName` ≤ 200, `contentBase64` required, bad base64, empty payload) · `422 document_type_not_allowed` (not PDF/JPEG/PNG) · `400 identity_document_type_not_allowed` · `422 document_too_large` (> 5 MB) · `403 applicant_inactive` · `404 applicant_not_found` |

### 2.4 `GET /dashboard` — the landing page composition

Returns the profile, whether a case is in flight, the applicant's cases, and the uploaded identity documents.
**`paymentType`** (`B2B` / `B2C`, inherited from the applicant's client) decides whether the submit screen
collects payment — `B2C` requires payment details on `POST /cases`, `B2B` must omit them.

```http
GET /api/v1/core/applicant/dashboard
Authorization: Bearer <accessToken>
```

```json
{
  "success": true,
  "message": "OK",
  "data": {
    "profile": { "id": "3f9c1a52-7b1e-4d0a-9c42-5e7a8d1b2c34", "customerId": "ACME", "email": "anna.eriksson@example.com", "fullName": "ANNA MARIA ERIKSSON", "isActive": true },
    "hasCaseInProgress": true,
    "casesUnavailable": false,
    "cases": [
      {
        "caseId": "8b1d2c3e-4f5a-4b6c-8d7e-9f0a1b2c3d4e",
        "referenceNumber": "122026-ACME-000001",
        "stage": "InProgress",
        "status": "ParallelChecksRunning",
        "portalStatus": "ApplicationInProgress",
        "packageCode": "GOLD",
        "submittedAt": "2026-12-16T10:45:10+00:00",
        "lastTransitionAt": "2026-12-16T10:45:12+00:00",
        "closedAt": null,
        "isOpen": true
      }
    ],
    "documents": [
      { "id": "0c5b2a41-2f4e-4f7a-9b1a-6d2f9e4c7a10", "documentType": "PASSPORT", "fileName": "passport-front.pdf", "contentType": "application/pdf", "sizeBytes": 184223, "sha256": "9c1f…", "uploadedAt": "2026-12-16T10:15:22+00:00" }
    ],
    "paymentType": "B2C"
  }
}
```

- **`profile`** is the complete 2.1 object (shortened in the sample).
- **`casesUnavailable: true`** means CaseEngine could not be read. The dashboard still answers `200` with the
  profile and documents, but `cases` is empty — show "your cases are temporarily unavailable", never "you
  have no cases".
- **`hasCaseInProgress: true`** is the profile lock (see 2.2).

| Success | Failures |
|---|---|
| `200` — `{ profile, hasCaseInProgress, casesUnavailable, cases[], documents[], paymentType }` | `403 applicant_inactive` · `404 applicant_not_found` |

---

## 3 · Packages

### 3.1 `GET /packages` — what the applicant's client offers

Lists the **active** packages of the applicant's client (resolved from the account's `customerId`), each
with its check members and frozen prices. The price and currency come from the client's package record —
never from the master package.

```http
GET /api/v1/core/applicant/packages
Authorization: Bearer <accessToken>
```

```json
{
  "success": true,
  "message": "OK",
  "data": [
    {
      "packageCode": "GOLD",
      "packageNameEn": "Gold Employment Screening",
      "packageNameAr": "الفحص الذهبي",
      "descriptionEn": "Identity, employment and education for one subject.",
      "descriptionAr": null,
      "price": 450.00,
      "currency": "AED",
      "isPriceInclusiveWithTax": true,
      "version": 3,
      "checks": [
        {
          "checkCode": "EMPLOYMENT",
          "checkNameEn": "Employment verification",
          "checkNameAr": null,
          "family": "Employment",
          "isOptional": false,
          "unitCost": 200.00,
          "descriptionEn": null
        },
        {
          "checkCode": "EDUCATION",
          "checkNameEn": "Education verification",
          "checkNameAr": null,
          "family": "Education",
          "isOptional": true,
          "unitCost": 150.00,
          "descriptionEn": "Optional degree check."
        }
      ]
    }
  ]
}
```

| Success | Failures |
|---|---|
| `200` — array of packages (empty when the client has no active package) | `403 applicant_inactive` · `404 applicant_not_found` · `404 client_not_found` (account not linked to a client) · `409 client_inactive` |

### 3.2 `GET /packages/{packageCode}` — one package with its check field definitions

Returns `{ package, checks[] }`, where every check carries the frozen field definitions the draft form
renders (`fields[]`) and the identity-document types OCR expects for it (`documentTypes[]`).

```http
GET /api/v1/core/applicant/packages/GOLD
Authorization: Bearer <accessToken>
```

```json
{
  "success": true,
  "message": "OK",
  "data": {
    "package": {
      "packageCode": "GOLD",
      "packageNameEn": "Gold Employment Screening",
      "packageNameAr": "الفحص الذهبي",
      "descriptionEn": "Identity, employment and education for one subject.",
      "descriptionAr": null,
      "price": 450.00,
      "currency": "AED",
      "isPriceInclusiveWithTax": true,
      "version": 3,
      "checks": [
        { "checkCode": "EMPLOYMENT", "checkNameEn": "Employment verification", "checkNameAr": null, "family": "Employment", "isOptional": false, "unitCost": 200.00, "descriptionEn": null }
      ]
    },
    "checks": [
      {
        "checkCode": "EMPLOYMENT",
        "checkNameEn": "Employment verification",
        "checkNameAr": null,
        "family": "Employment",
        "isOptional": false,
        "unitCost": 200.00,
        "version": 3,
        "definitionJson": "{ \"fields\": [ … ] }",
        "fields": [
          {
            "code": "employerName",
            "label": "Employer name",
            "labelAr": "اسم جهة العمل",
            "dataType": "Text",
            "required": true,
            "options": null,
            "pattern": null,
            "minLength": 2,
            "maxLength": 120,
            "min": null,
            "max": null,
            "optionsFrom": null
          }
        ],
        "documentTypes": ["EMPLOYMENT_LETTER", "PAYSLIP"]
      }
    ]
  }
}
```

**UI note:** `fields[]` is the authoritative form schema — `dataType`, `required`, `options`, `pattern`,
`minLength`/`maxLength`, `min`/`max`, `optionsFrom` all come from the frozen check definition. `optionsFrom`
names a lookup set; resolve its items from chapter [12](12-Reference-Data-and-Lookups).

| Success | Failures |
|---|---|
| `200` — `{ package, checks[] }` | `400 validation_failed` (blank `packageCode`) · `403 applicant_inactive` · `404 applicant_not_found` · `404 client_package_not_found` (package not offered to this client) |

---

## 4 · Case documents (per-check upload, list, fetch)

A document is uploaded **against the draft** (or, during an insufficiency, against the case; see 6.3). The
`applicationNumber` is therefore the draft number until the draft becomes a case — the stored row then keeps
its `applicationNumber` and gains a `caseReference`. Upload is what produces the OCR preview; the response
gives the OCR verdict back so the applicant can re-shoot a wrong document before submitting.

Limits: **PDF / JPEG / PNG only**, **≤ 5 MB per document**, **≤ 20 documents per application** (kept across
draft and case for the same application number).

### 4.1 `POST /case-documents` — upload one check document

```http
POST /api/v1/core/applicant/case-documents
Authorization: Bearer <accessToken>
Content-Type: application/json

{
  "applicationNumber": "DRF-122026-ACME-000001",
  "checkReference": "CHK-1",
  "checkCode": "EMPLOYMENT",
  "fileName": "employment-letter.pdf",
  "contentType": "application/pdf",
  "contentBase64": "JVBERi0xLjQKJcfsj6IK"
}
```

```json
{
  "success": true,
  "message": "Document uploaded.",
  "data": {
    "documentId": "5d2e8c71-9a3b-4f6e-b8c2-1d4a7e9f0b23",
    "applicationNumber": "DRF-122026-ACME-000001",
    "checkReference": "CHK-1",
    "checkCode": "EMPLOYMENT",
    "fileName": "employment-letter.pdf",
    "contentType": "application/pdf",
    "sizeBytes": 248117,
    "sha256": "4a7d1ed414474e4033ac29ccb8653d9b2f5c6a8e1d3c7b9f0a2e4d6c8b1f3a5d",
    "uploadedAt": "2026-12-16T10:22:31+00:00",
    "purpose": "Application",
    "caseReference": null,
    "detectedDocumentType": "EMPLOYMENT_LETTER",
    "expectedDocumentType": "EMPLOYMENT_LETTER",
    "documentTypeFlagged": false,
    "ocrSucceeded": true,
    "ocrError": null,
    "extractedFields": { "employerName": "Northwind AB", "startDate": "2021-03-01" },
    "ocrFlags": []
  }
}
```

- **`201`**; `purpose` is `Application` here and `Insufficiency` for 6.3.
- `expectedDocumentType` is the first document type the check's definition declares; `documentTypeFlagged` is
  `true` when OCR detected a type that is not in that list — a **warning for the applicant**, not a refusal.
- OCR failure is not an upload failure: `ocrSucceeded: false` with `ocrError` and no `extractedFields`.
- After submission the same document appears with `caseReference` set (4.2 / 6.2).
- `contentBase64` accepts a `data:…;base64,` prefix as well as raw base64.

| Success | Failures |
|---|---|
| `201` — document with OCR verdict | `400 validation_failed` (`applicationNumber`, `checkReference`, `checkCode`, `fileName` ≤ 200, `contentBase64` required, bad base64, empty payload) · `422 document_type_not_allowed` · `422 document_too_large` (> 5 MB) · `422 document_limit_exceeded` (> 20 for the application number) · `403 applicant_inactive` · `404 applicant_not_found` |

### 4.2 `GET /case-documents` — metadata list (no bytes)

```http
GET /api/v1/core/applicant/case-documents?applicationNumber=DRF-122026-ACME-000001
Authorization: Bearer <accessToken>
```

`applicationNumber` is optional and matches either the stored `applicationNumber` (draft number) **or** a
`caseReference`, so the same call lists a draft's documents and a case's documents. Newest first.

```json
{
  "success": true,
  "message": "OK",
  "data": [
    {
      "documentId": "5d2e8c71-9a3b-4f6e-b8c2-1d4a7e9f0b23",
      "applicationNumber": "DRF-122026-ACME-000001",
      "checkReference": "CHK-1",
      "checkCode": "EMPLOYMENT",
      "fileName": "employment-letter.pdf",
      "contentType": "application/pdf",
      "sizeBytes": 248117,
      "sha256": "4a7d1ed414474e4033ac29ccb8653d9b2f5c6a8e1d3c7b9f0a2e4d6c8b1f3a5d",
      "uploadedAt": "2026-12-16T10:22:31+00:00",
      "purpose": "Application",
      "caseReference": "122026-ACME-000001",
      "detectedDocumentType": "EMPLOYMENT_LETTER",
      "expectedDocumentType": "EMPLOYMENT_LETTER",
      "documentTypeFlagged": false,
      "ocrSucceeded": true,
      "ocrError": null,
      "extractedFields": null,
      "ocrFlags": null
    }
  ]
}
```

`extractedFields` and `ocrFlags` are **always `null` in the list** — fetch one document (4.3) for the
extraction. `ocrSucceeded` is still reported.

| Success | Failures |
|---|---|
| `200` — array of document metadata (never carries bytes) | None of its own; an inactive/deleted account is refused by the policy or answers an empty list |

### 4.3 `GET /case-documents/{documentId}` — one document with bytes and OCR fields

```http
GET /api/v1/core/applicant/case-documents/5d2e8c71-9a3b-4f6e-b8c2-1d4a7e9f0b23
Authorization: Bearer <accessToken>
```

```json
{
  "success": true,
  "message": "OK",
  "data": {
    "document": {
      "documentId": "5d2e8c71-9a3b-4f6e-b8c2-1d4a7e9f0b23",
      "applicationNumber": "DRF-122026-ACME-000001",
      "checkReference": "CHK-1",
      "checkCode": "EMPLOYMENT",
      "fileName": "employment-letter.pdf",
      "contentType": "application/pdf",
      "sizeBytes": 248117,
      "sha256": "4a7d1ed414474e4033ac29ccb8653d9b2f5c6a8e1d3c7b9f0a2e4d6c8b1f3a5d",
      "uploadedAt": "2026-12-16T10:22:31+00:00",
      "purpose": "Application",
      "caseReference": null,
      "detectedDocumentType": "EMPLOYMENT_LETTER",
      "expectedDocumentType": "EMPLOYMENT_LETTER",
      "documentTypeFlagged": false,
      "ocrSucceeded": true,
      "ocrError": null,
      "extractedFields": { "employerName": "Northwind AB", "startDate": "2021-03-01" },
      "ocrFlags": []
    },
    "contentBase64": "JVBERi0xLjQKJcfsj6IK"
  }
}
```

Another applicant's document id answers **`404 identity_document_not_found`** ("No document exists with that
id.") — not `not_found`; branch on the `404`, not on the code string.

| Success | Failures |
|---|---|
| `200` — `{ document, contentBase64 }` | `404 identity_document_not_found` (unknown id or another applicant's document) |

---

## 5 · Drafts — save, resume, validate, acknowledge, LOA, sign

A draft is the application before it becomes a case. It owns the draft number (`DRF-MMYYYY-{SHORT}-000001`,
`SHORT` = the client code, `GEN` when absent; counter resets on 1 January), the per-check references the
documents hang off, the signature and the signed LOA PDF. **A submitted draft is read-only**: saving answers
`409 conflict` ("A submitted application is read-only.") and signing answers `409 conflict` ("A submitted
application can no longer be re-signed."); the read calls — resume, validate, acknowledgment, LOA HTML/PDF —
keep working.

### 5.1 `POST /drafts` — create or update the draft (the auto-save call)

- **No `draftNumber`** → creates a new draft and answers **`201`** with `message: "Draft created."`
- **With `draftNumber`** → updates the owned draft in place and answers **`200`** with
  `message: "Draft saved."`
- `packageCode` is **required on every call** (including updates). `selectedOptionalChecks` replaces the
  previous selection — omitting it clears it, so always send the full current list.
- Saving resets the unused-draft reminder window (`reminderCount` / `lastReminderAt` stay on the record;
  `case.draft-reminder` emails carry a deep link back into the draft).

```http
POST /api/v1/core/applicant/drafts
Authorization: Bearer <accessToken>
Content-Type: application/json

{
  "draftNumber": "DRF-122026-ACME-000001",
  "packageCode": "GOLD",
  "selectedOptionalChecks": ["EDUCATION"],
  "data": {
    "persona": {
      "fullName": "Anna Maria Eriksson",
      "email": "anna.eriksson@example.com",
      "phoneNumber": "+46701234567",
      "dateOfBirth": "1974-08-12",
      "nationality": "UTO",
      "gender": "F"
    },
    "identity": { "passportNumber": "L898902C3" },
    "checks": [
      {
        "checkReference": "CHK-1",
        "checkCode": "EMPLOYMENT",
        "values": { "employerName": "Northwind AB", "startDate": "2021-03-01" },
        "documentIds": ["5d2e8c71-9a3b-4f6e-b8c2-1d4a7e9f0b23"]
      },
      {
        "checkReference": "CHK-2",
        "checkCode": "EDUCATION",
        "values": { "institutionName": "Uppsala University" },
        "documentIds": ["7a1f3c92-2b4d-4e6f-9c8a-0d1e2f3a4b5c"]
      }
    ]
  }
}
```

```json
{
  "success": true,
  "message": "Draft saved.",
  "data": {
    "id": "d4c2b1a0-9e8f-4d7c-8b6a-5f4e3d2c1b0a",
    "draftNumber": "DRF-122026-ACME-000001",
    "packageCode": "GOLD",
    "selectedOptionalChecks": ["EDUCATION"],
    "data": {
      "persona": { "fullName": "Anna Maria Eriksson", "email": "anna.eriksson@example.com", "phoneNumber": "+46701234567", "dateOfBirth": "1974-08-12", "nationality": "UTO", "gender": "F" },
      "identity": { "passportNumber": "L898902C3" },
      "checks": [
        { "checkReference": "CHK-1", "checkCode": "EMPLOYMENT", "values": { "employerName": "Northwind AB", "startDate": "2021-03-01" }, "documentIds": ["5d2e8c71-9a3b-4f6e-b8c2-1d4a7e9f0b23"] },
        { "checkReference": "CHK-2", "checkCode": "EDUCATION", "values": { "institutionName": "Uppsala University" }, "documentIds": ["7a1f3c92-2b4d-4e6f-9c8a-0d1e2f3a4b5c"] }
      ]
    },
    "status": "Draft",
    "caseId": null,
    "caseReference": null,
    "createdAt": "2026-12-16T10:18:02+00:00",
    "updatedAt": "2026-12-16T10:24:55+00:00",
    "submittedAt": null,
    "reminderCount": 0,
    "lastReminderAt": null,
    "signerName": null,
    "signedAt": null,
    "loaSigned": false,
    "loaPdfSha256": null
  }
}
```

**What save rejects (field keys):**

| Key | Rule |
|---|---|
| `packageCode` | required; must be an active package of the applicant's client (`404 client_package_not_found`) |
| `selectedOptionalChecks` | every code must be an **optional** member of the package (`400 validation_failed`) |
| `checks` | every check needs a `checkReference`; references must be unique |
| `checks.{CODE}` | the check code must be a member of the package or a selected optional check |
| `checks.{CODE}.documents` | every document id must belong to **this application** and to **this check code** |
| `data` field errors | surfaced later by `/validate`, not by save (save stores draft data as typed) |

| Success | Failures |
|---|---|
| `201` (create) / `200` (update) — draft | `400 validation_failed` · `403 applicant_inactive` · `404 applicant_not_found` · `404 client_not_found` / `404 client_package_not_found` / `404 not_found` (unknown `draftNumber`) · `409 client_inactive` · `409 conflict` (draft already submitted) |

### 5.2 `GET /drafts` — the applicant's drafts

```http
GET /api/v1/core/applicant/drafts
Authorization: Bearer <accessToken>
```

```json
{
  "success": true,
  "message": "OK",
  "data": [
    {
      "id": "d4c2b1a0-9e8f-4d7c-8b6a-5f4e3d2c1b0a",
      "draftNumber": "DRF-122026-ACME-000001",
      "packageCode": "GOLD",
      "status": "Draft",
      "caseReference": null,
      "createdAt": "2026-12-16T10:18:02+00:00",
      "updatedAt": "2026-12-16T10:24:55+00:00",
      "submittedAt": null,
      "reminderCount": 0,
      "loaSigned": false
    }
  ]
}
```

Summaries only (no `data` payload), newest `updatedAt` first. `status` is `Draft` or `Submitted`.

| Success | Failures |
|---|---|
| `200` — array of draft summaries | Account state is enforced by the policy |

### 5.3 `GET /drafts/{draftNumber}` — resume one draft

```http
GET /api/v1/core/applicant/drafts/DRF-122026-ACME-000001
Authorization: Bearer <accessToken>
```

Answers `data` exactly as 5.1 does (`ApplicantDraftResponse`, including the stored `data`, signature stamps
and `loaPdfSha256`).

| Success | Failures |
|---|---|
| `200` — draft | `404 not_found` (unknown or another applicant's draft) |

### 5.4 `POST /drafts/{draftNumber}/validate` — the validation gate

Re-resolves the client's pinned intake for the draft's package (including the selected optional checks),
validates every check's values against its frozen definition, checks each check has a document, and quotes
the total. **Always `200`** when the draft exists: `isValid: false` with a populated `errors` map is a normal
answer, not an HTTP error. A passing run is written to the activity log.

```http
POST /api/v1/core/applicant/drafts/DRF-122026-ACME-000001/validate
Authorization: Bearer <accessToken>
```

```json
{
  "success": true,
  "message": "OK",
  "data": {
    "isValid": false,
    "draftNumber": "DRF-122026-ACME-000001",
    "packageCode": "GOLD",
    "quoteTotal": 450.00,
    "currency": "AED",
    "errors": {
      "EMPLOYMENT": ["This check has not been filled in."],
      "EDUCATION.institutionName": ["The institution name is required."],
      "EDUCATION.documents": ["At least one document is required for this check."]
    },
    "checks": [
      { "checkCode": "EMPLOYMENT", "checkNameEn": "Employment verification", "isOptional": false, "hasDocument": true, "documentCount": 1, "valuesValid": true },
      { "checkCode": "EDUCATION", "checkNameEn": "Education verification", "isOptional": true, "hasDocument": false, "documentCount": 0, "valuesValid": false }
    ],
    "signerName": null,
    "signedAt": null
  }
}
```

**`errors` keys:** `{CHECK}` (check missing, or definition unreadable), `{CHECK}.{field}` (field-level
message from `CheckDataValidator`, e.g. `SALARY.employeeName`), `{CHECK}.documents` (no document, or a
document attached to a different check), and `package` (the pinned intake could not be resolved — the quote
is then `0` and `currency` is empty).

`checks[]` is the per-check checklist for the UI: `hasDocument`, `documentCount`, `valuesValid`.

| Success | Failures |
|---|---|
| `200` — validation result (valid or not) | `403 applicant_inactive` · `404 applicant_not_found` · `404 not_found` (unknown draft) |

### 5.5 `GET /drafts/{draftNumber}/acknowledgment` — the text shown before the LOA

Only a **valid** draft gets an acknowledgment: an invalid one answers `400 validation_failed` with the same
`errors` map `/validate` gave (keys `{CHECK}`, `{CHECK}.{field}`, `{CHECK}.documents`, `package`).
Generating one is appended to the activity log.

```http
GET /api/v1/core/applicant/drafts/DRF-122026-ACME-000001/acknowledgment
Authorization: Bearer <accessToken>
```

```json
{
  "success": true,
  "message": "OK",
  "data": {
    "draftNumber": "DRF-122026-ACME-000001",
    "applicantName": "Anna Maria Eriksson",
    "clientCode": "ACME",
    "packageCode": "GOLD",
    "checks": ["Employment verification", "Education verification"],
    "quoteTotal": 450.00,
    "currency": "AED",
    "generatedAt": "2026-12-16T10:31:08+00:00",
    "declaration": "I confirm that the information and documents submitted with this application are true and complete to the best of my knowledge. I authorise OptimaFY and its client to verify the information provided and to run the checks listed above.",
    "acknowledgmentText": "Application DRF-122026-ACME-000001 for Acme Background Checks LLC: Employment verification, Education verification. Quoted total 450.00 AED. I confirm that the information and documents submitted with this application are true and complete to the best of my knowledge. I authorise OptimaFY and its client to verify the information provided and to run the checks listed above."
  }
}
```

`checks` holds the **display names** (falling back to the check code); `declaration` is the fixed sentence
the applicant is confirming; `acknowledgmentText` is the full paragraph for the screen.

| Success | Failures |
|---|---|
| `200` — acknowledgment | `400 validation_failed` (draft not valid yet; same `errors` map) · `403 applicant_inactive` · `404 applicant_not_found` · `404 not_found` |

### 5.6 `GET /drafts/{draftNumber}/loa` — the LOA as HTML (unsigned or signed)

Renders the Letter of Authorization for a valid draft. Before signing `signed: false` and `signedAt: null`;
after signing the same HTML carries the signer and date.

```http
GET /api/v1/core/applicant/drafts/DRF-122026-ACME-000001/loa
Authorization: Bearer <accessToken>
```

```json
{
  "success": true,
  "message": "OK",
  "data": {
    "draftNumber": "DRF-122026-ACME-000001",
    "html": "<!doctype html><html><head><meta charset=\"utf-8\"><title>Letter of Authorization</title></head><body>…</body></html>",
    "signed": false,
    "signedAt": null
  }
}
```

**UI note:** `html` is a complete document; render it in a sandboxed iframe rather than injecting it into the
portal DOM. Regenerate it after signing — the server rebuilds it from the stored signature.

| Success | Failures |
|---|---|
| `200` — `{ draftNumber, html, signed, signedAt }` | `400 validation_failed` (draft not valid yet) · `403 applicant_inactive` · `404 applicant_not_found` · `404 not_found` |

### 5.7 `POST /drafts/{draftNumber}/signature` — sign the LOA and render the signed PDF

Records the signature (a JPEG image **or** just a typed name), renders the signed LOA PDF, stores both on the
draft and logs `loa.signed`. The case is still **not** created here.

```http
POST /api/v1/core/applicant/drafts/DRF-122026-ACME-000001/signature
Authorization: Bearer <accessToken>
Content-Type: application/json

{
  "signerName": "Anna Maria Eriksson",
  "signatureImageBase64": "data:image/jpeg;base64,/9j/4AAQSkZJRgABAQAAAQABAAD…",
  "signatureContentType": "image/jpeg"
}
```

```json
{
  "success": true,
  "message": "LOA signed.",
  "data": {
    "draftNumber": "DRF-122026-ACME-000001",
    "signerName": "Anna Maria Eriksson",
    "signedAt": "2026-12-16T10:36:44+00:00",
    "loaPdfSha256": "1b4e28ba2b8f4e7c9a6d3f2e1c0b9a8f7e6d5c4b3a2f1e0d9c8b7a6f5e4d3c2b",
    "loaPdfBase64": "JVBERi0xLjQKJcfsj6IK"
  }
}
```

- **`signerName` is required** (`400 validation_failed`, field `signerName`).
- The draft must already be **valid** — an invalid draft answers `400 validation_failed` with the validation
  `errors` map (same keys as 5.4).
- **`signatureImageBase64` is optional.** Omitted or blank → the LOA is signed with the typed name only.
  When present it must be a readable JPEG of **≤ 1 MB** (raw base64 or a `data:image/jpeg;base64,…` URI);
  `signatureContentType` defaults to `image/jpeg` and must be `image/jpeg` or `image/jpg`.
- **Field-name gotcha:** the request member is `signatureContentType`, but the error entry for a wrong image
  type carries `field: "signatureImageContentType"` (and image size/base64/read failures carry
  `field: "signatureImageBase64"`). Match image errors by those two names, or just show `message`.
- Re-signing a **draft** is allowed and replaces the stored signature/PDF; after submission it is a
  `409 conflict`.
- `loaPdfSha256` is lower-case hex of the PDF bytes; the portal can verify the download against it (5.8).

| Success | Failures |
|---|---|
| `200` — `{ draftNumber, signerName, signedAt, loaPdfSha256, loaPdfBase64 }` | `400 validation_failed` (`signerName` missing, draft not valid yet, `signatureImageContentType`, `signatureImageBase64` not base64 / empty / > 1 MB / not a readable JPEG) · `403 applicant_inactive` · `404 applicant_not_found` · `404 not_found` (unknown draft) · `409 conflict` (already submitted) |

### 5.8 `GET /drafts/{draftNumber}/loa.pdf` — fetch the signed LOA PDF

```http
GET /api/v1/core/applicant/drafts/DRF-122026-ACME-000001/loa.pdf
Authorization: Bearer <accessToken>
```

```json
{
  "success": true,
  "message": "OK",
  "data": {
    "draftNumber": "DRF-122026-ACME-000001",
    "loaPdfSha256": "1b4e28ba2b8f4e7c9a6d3f2e1c0b9a8f7e6d5c4b3a2f1e0d9c8b7a6f5e4d3c2b",
    "loaPdfBase64": "JVBERi0xLjQKJcfsj6IK",
    "signedAt": "2026-12-16T10:36:44+00:00"
  }
}
```

Unsigned draft → **`409 conflict`** ("The LOA has not been signed yet."). Once submitted, the draft keeps
answering its stored PDF.

| Success | Failures |
|---|---|
| `200` — `{ draftNumber, loaPdfSha256, loaPdfBase64, signedAt }` | `404 not_found` (unknown draft) · `409 conflict` (not signed yet) |

---

## 6 · Submit and follow up

### 6.1 `POST /cases` — turn a signed draft into a case

Re-validates the draft, requires the signature, resolves the pinned intake, records the payment (B2C only),
sends the intake to CaseEngine and finalises: the draft becomes `Submitted`, its documents are re-labelled
with the case reference, the payment is attached to the case and a confirmation notification is queued.
Answers **`201`**.

```http
POST /api/v1/core/applicant/cases
Authorization: Bearer <accessToken>
Content-Type: application/json

{
  "draftNumber": "DRF-122026-ACME-000001",
  "subjectName": "Anna Maria Eriksson",
  "payment": {
    "paymentReference": "PAY-2026-000148",
    "paidAt": "2026-12-16T10:44:02+00:00",
    "amount": 450.00,
    "currency": "AED",
    "packageCode": "GOLD",
    "packageCost": 300.00,
    "additionalChecks": [{ "code": "EDUCATION", "unitCost": 150.00 }],
    "checkCount": 2,
    "total": 450.00
  }
}
```

```json
{
  "success": true,
  "message": "Case created.",
  "data": {
    "caseId": "8b1d2c3e-4f5a-4b6c-8d7e-9f0a1b2c3d4e",
    "referenceNumber": "122026-ACME-000001",
    "draftNumber": "DRF-122026-ACME-000001",
    "clientCode": "ACME",
    "applicantId": "3f9c1a52-7b1e-4d0a-9c42-5e7a8d1b2c34",
    "applicantName": "Anna Maria Eriksson",
    "stage": "InProgress",
    "status": "ParallelChecksRunning",
    "portalStatus": "ApplicationInProgress",
    "packageCode": "GOLD",
    "quoteTotal": 450.00,
    "currency": "AED",
    "paymentType": "B2C",
    "paymentReference": "PAY-2026-000148",
    "paymentStatus": "Recorded",
    "submittedAt": "2026-12-16T10:45:10+00:00",
    "notificationQueued": true
  }
}
```

**Payment (`payment`) — required for `B2C`, ignored for `B2B`.** It is the receipt of a payment the
applicant already completed on the payment page, not a charge request: the backend never calls a gateway.
Required: `paymentReference`, `paidAt`, `amount`. Optional itemisation, validated against the resolved quote
when sent: `currency`, `packageCode`, `packageCost`, `additionalChecks[]`, `checkCount`, `total`.

| Payment field | Rule |
|---|---|
| `paymentReference` | required, ≤ 120 chars; **unique** — reusing an active reference answers `409 conflict` |
| `paidAt` | required, not in the future beyond the configured skew, within the capture window (7 days by default) |
| `amount` | required, > 0, **must equal the quoted total** |
| `currency` / `packageCode` | when sent, must match the quote |
| `packageCost` / `checkCount` / `total` | when sent, must match the quote (`total` must equal `amount`) |
| `additionalChecks[]` | when sent, must match the quote's optional checks (code + unit cost) |

A payment recorded for a submission that CaseEngine then refuses is marked `Rejected` (`paymentStatus`) and
**can be retried with the same reference**; only an active (`Recorded`) reference collides with `409`.

**B2B example** — same call without `payment`. `paymentReference`/`paymentStatus` come back `null`,
`paymentType: "B2B"`.

| Success | Failures |
|---|---|
| `201` — `{ caseId, referenceNumber, draftNumber, clientCode, applicantId, applicantName, stage, status, portalStatus, packageCode, quoteTotal, currency, paymentType, paymentReference, paymentStatus, submittedAt, notificationQueued }` | `400 validation_failed` (`draftNumber` required; draft not valid yet with the validation `errors` map; `signature` — "The application must be signed before it is submitted."; `payment` — "Payment details are required for a B2C application."; payment field keys `paymentReference`, `paidAt`, `amount`, `currency`, `packageCode`, `packageCost`, `additionalChecks`, `checkCount`, `total`) · `403 applicant_inactive` · `404 applicant_not_found` · `404 not_found` (unknown draft) · `404 client_not_found` (applicant's client inactive) · `409 conflict` (draft already submitted; payment reference already recorded) · `503 dependency_unavailable` / CaseEngine intake refusals (`400`, e.g. `intake_check_unresolved`) |

### 6.2 `GET /cases/{referenceNumber}` — the applicant's view of one case

Composes the case as the applicant may see it: stage/status, per-check progress, the open insufficiency (if
any), the recorded payment and every document the applicant uploaded, in one call.

```http
GET /api/v1/core/applicant/cases/122026-ACME-000001
Authorization: Bearer <accessToken>
```

```json
{
  "success": true,
  "message": "OK",
  "data": {
    "caseId": "8b1d2c3e-4f5a-4b6c-8d7e-9f0a1b2c3d4e",
    "referenceNumber": "122026-ACME-000001",
    "applicantId": "3f9c1a52-7b1e-4d0a-9c42-5e7a8d1b2c34",
    "applicantName": "Anna Maria Eriksson",
    "subjectName": "Anna Maria Eriksson",
    "stage": "Pending",
    "status": "RaisedToApplicant",
    "portalStatus": "PendingActionRequired",
    "packageCode": "GOLD",
    "quoteTotal": 450.00,
    "currency": "AED",
    "submittedAt": "2026-12-16T10:45:10+00:00",
    "activatedAt": "2026-12-16T10:45:12+00:00",
    "lastTransitionAt": "2026-12-16T11:02:33+00:00",
    "closedAt": null,
    "insufficiency": { "isOpen": true, "reason": "Employment letter could not be verified; please upload a signed letter on letterhead." },
    "payment": {
      "paymentId": "a1b2c3d4-5e6f-4a7b-8c9d-0e1f2a3b4c5d",
      "paymentType": "B2C",
      "paymentReference": "PAY-2026-000148",
      "paidAt": "2026-12-16T10:44:02+00:00",
      "amount": 450.00,
      "currency": "AED",
      "status": "Recorded",
      "caseReference": "122026-ACME-000001",
      "packageCode": "GOLD",
      "packageCost": 300.00,
      "additionalChecks": [{ "code": "EDUCATION", "unitCost": 150.00 }],
      "checkCount": 2,
      "total": 450.00,
      "recordedAt": "2026-12-16T10:45:09+00:00",
      "rejectedAt": null,
      "rejectionReason": null
    },
    "documents": [
      {
        "documentId": "5d2e8c71-9a3b-4f6e-b8c2-1d4a7e9f0b23",
        "applicationNumber": "DRF-122026-ACME-000001",
        "checkReference": "CHK-1",
        "checkCode": "EMPLOYMENT",
        "fileName": "employment-letter.pdf",
        "contentType": "application/pdf",
        "sizeBytes": 248117,
        "sha256": "4a7d1ed414474e4033ac29ccb8653d9b2f5c6a8e1d3c7b9f0a2e4d6c8b1f3a5d",
        "uploadedAt": "2026-12-16T10:22:31+00:00",
        "purpose": "Application",
        "caseReference": "122026-ACME-000001",
        "detectedDocumentType": "EMPLOYMENT_LETTER",
        "expectedDocumentType": "EMPLOYMENT_LETTER",
        "documentTypeFlagged": false,
        "ocrSucceeded": true,
        "ocrError": null,
        "extractedFields": null,
        "ocrFlags": null
      }
    ],
    "checks": [
      {
        "checkCode": "EMPLOYMENT",
        "family": "Employment",
        "stage": "Insufficiency",
        "status": "ApplicantFixes",
        "result": "None",
        "mlrGapReason": null,
        "startedAt": "2026-12-16T10:45:24+00:00",
        "completedAt": null
      }
    ]
  }
}
```

- **`insufficiency`** is `{ isOpen, reason }`; when no insufficiency is open it is `{ isOpen: false, reason: null }`.
  A non-null `reason` is the applicant-facing explanation to show next to the upload button (6.3).
- **`payment`** is `null` for a `B2B` client.
- **`documents`** is the same metadata shape as 4.2 — fetch bytes (and OCR fields) with 4.3.
- **`portalStatus`** is the simplified status designed for the applicant's screens; `stage`/`status` are the
  operational pair.
- An unknown reference, or one belonging to another applicant, answers **`404 not_found`**; a CaseEngine
  outage answers **`503 dependency_unavailable`** (unlike the dashboard, this call fails rather than degrade).

| Success | Failures |
|---|---|
| `200` — case view | `403 applicant_inactive` · `404 applicant_not_found` · `404 not_found` (case unknown or not this applicant's) · `503 dependency_unavailable` (CaseEngine unreachable / not configured) |

### 6.3 `POST /cases/{referenceNumber}/insufficiencies/{checkCode}/documents` — answer an insufficiency

Attaches an additional document to a check of a case that has an **open** insufficiency. The path carries
the case and the check; the body only carries the file. The server fills `applicationNumber` with the case
reference, `checkReference` with `INSUFF-{CHECKCODE}` and `purpose` with `Insufficiency`, queues an applicant
notification and answers **`201`** with the stored document and its OCR verdict.

```http
POST /api/v1/core/applicant/cases/122026-ACME-000001/insufficiencies/EMPLOYMENT/documents
Authorization: Bearer <accessToken>
Content-Type: application/json

{
  "fileName": "employment-letter-signed.pdf",
  "contentType": "application/pdf",
  "contentBase64": "JVBERi0xLjQKJcfsj6IK"
}
```

```json
{
  "success": true,
  "message": "Document uploaded.",
  "data": {
    "documentId": "e6f7a8b9-0c1d-4e2f-9a3b-4c5d6e7f8a9b",
    "applicationNumber": "122026-ACME-000001",
    "checkReference": "INSUFF-EMPLOYMENT",
    "checkCode": "EMPLOYMENT",
    "fileName": "employment-letter-signed.pdf",
    "contentType": "application/pdf",
    "sizeBytes": 263004,
    "sha256": "0b1c2d3e4f5a6b7c8d9e0f1a2b3c4d5e6f7a8b9c0d1e2f3a4b5c6d7e8f9a0b1c",
    "uploadedAt": "2026-12-16T11:20:15+00:00",
    "purpose": "Insufficiency",
    "caseReference": "122026-ACME-000001",
    "detectedDocumentType": "EMPLOYMENT_LETTER",
    "expectedDocumentType": "EMPLOYMENT_LETTER",
    "documentTypeFlagged": false,
    "ocrSucceeded": true,
    "ocrError": null,
    "extractedFields": { "employerName": "Northwind AB" },
    "ocrFlags": []
  }
}
```

- The body's `applicationNumber`, `checkReference` and `checkCode` are **overwritten** — send only
  `fileName`, `contentType`, `contentBase64` (sending the others is harmless).
- Refusals: no open insufficiency → **`409 insufficiency_not_found`** ("This case has no open insufficiency.");
  a check the case does not run → **`400 intake_check_unresolved`**; another applicant's or unknown case →
  **`404 not_found`**.
- Same file limits as 4.1 (PDF/JPEG/PNG, ≤ 5 MB, ≤ 20 documents per application number).

| Success | Failures |
|---|---|
| `201` — document with OCR verdict | `400 validation_failed` (`fileName` ≤ 200, `contentBase64` required, bad base64, empty payload) · `400 intake_check_unresolved` (check not part of this case) · `422 document_type_not_allowed` · `422 document_too_large` · `422 document_limit_exceeded` · `403 applicant_inactive` · `404 applicant_not_found` · `404 not_found` (case unknown or not this applicant's) · `409 insufficiency_not_found` (no open insufficiency) · `503 dependency_unavailable` (CaseEngine unreachable) |

### 6.4 `GET /notifications` — what the applicant has been sent

The applicant's notification history (matched on the account email), with the delivery state per message:
`Pending`, `Delivered` or `Failed` (`attempts`, `lastError` explain a failure).

```http
GET /api/v1/core/applicant/notifications
Authorization: Bearer <accessToken>
```

```json
{
  "success": true,
  "message": "OK",
  "data": [
    {
      "id": "2a3b4c5d-6e7f-4a8b-9c0d-1e2f3a4b5c6d",
      "caseId": "8b1d2c3e-4f5a-4b6c-8d7e-9f0a1b2c3d4e",
      "recipient": "anna.eriksson@example.com",
      "channel": "Email",
      "templateKey": "case.created",
      "subject": "Your application 122026-ACME-000001 has been received",
      "body": "Dear Anna Maria Eriksson, …",
      "status": "Sent",
      "deliveryStatus": "Delivered",
      "attempts": 1,
      "createdAt": "2026-12-16T10:45:10+00:00",
      "sentAt": "2026-12-16T10:45:11+00:00",
      "lastError": null
    }
  ]
}
```

`status` is the queue record state (`Pending`, `Sent`, `Failed`, `Abandoned`); **`deliveryStatus`** is the one
the portal shows — `Sent` → `Delivered`, `Failed`/`Abandoned` → `Failed` (with `lastError`), anything else →
`Pending`. Template keys and wording live in chapter [08](08-Templates-and-Messages).

| Success | Failures |
|---|---|
| `200` — array of notifications | `403 applicant_inactive` · `404 applicant_not_found` · `503 dependency_unavailable` (NotificationEngine not configured or unreachable) |

### 6.5 `GET /activity` — the applicant's ALCOA+ activity log

Append-only audit of everything the applicant did, each row carrying its ALCOA+ attributes (actor, server
UTC timestamp, contemporaneous summary) plus a per-applicant sequence and hash chain. `chainValid` is the
server's recomputation of the whole chain; `chainBrokenAtSequence` names the first broken row when it is
`false`.

```http
GET /api/v1/core/applicant/activity?page=1&pageSize=50
Authorization: Bearer <accessToken>
```

```json
{
  "success": true,
  "message": "OK",
  "data": {
    "items": [
      {
        "id": "7c8d9e0f-1a2b-4c3d-8e4f-5a6b7c8d9e0f",
        "sequence": 7,
        "action": "case.created",
        "entityType": "Case",
        "entityId": "8b1d2c3e-4f5a-4b6c-8d7e-9f0a1b2c3d4e",
        "applicationNumber": "DRF-122026-ACME-000001",
        "caseReference": "122026-ACME-000001",
        "summary": "Case 122026-ACME-000001 created from draft DRF-122026-ACME-000001.",
        "detailsJson": null,
        "actor": "3f9c1a52-7b1e-4d0a-9c42-5e7a8d1b2c34",
        "occurredAt": "2026-12-16T10:45:10+00:00",
        "correlationId": "00-8f4c1a9d3b6e2f70-…-00",
        "previousHash": "3b2a1c0d…",
        "hash": "9f8e7d6c…"
      }
    ],
    "page": 1,
    "pageSize": 50,
    "totalCount": 7,
    "chainValid": true,
    "chainBrokenAtSequence": null
  }
}
```

- `action` values: `document.uploaded`, `draft.saved`, `draft.validated`, `acknowledgment.generated`,
  `loa.signed`, `payment.recorded`, `payment.rejected`, `case.created`, `insufficiency.document-uploaded`,
  `draft.reminder-sent`.
- `page` defaults to 1; `pageSize` defaults to 50, and a value outside `1…200` falls back to 50.
- `totalCount` counts all rows; `items` is one page, **ordered by `sequence` ascending**.

| Success | Failures |
|---|---|
| `200` — `{ items[], page, pageSize, totalCount, chainValid, chainBrokenAtSequence }` | `403 applicant_inactive` · `404 applicant_not_found` |

---

## Endpoint index — all 31 calls

| # | Method & path (under `/api/v1/core/applicant`) | Auth | Answer |
|---|---|---|---|
| 1 | `GET /clients` | — | `200` client picker |
| 2 | `GET /identity-document-types` | — | `200` document-type picker |
| 3 | `POST /identity-documents/scan` | — | `200` MRZ fields |
| 4 | `POST /register` | — | `201` account |
| 5 | `POST /sign-in` | — | `200` challenge + code sent |
| 6 | `POST /verify-otp` | — | `200` tokens + dashboard |
| 7 | `POST /password/change/request` | bearer | `200` challenge + code sent |
| 8 | `POST /password/change/confirm` | — | `200` password changed, sessions revoked |
| 9 | `POST /password/forgot` | — | `200` challenge + code sent |
| 10 | `GET /profile` | bearer | `200` profile |
| 11 | `PUT /profile` | bearer | `200` profile (409 while a case is open) |
| 12 | `POST /identity-documents` | bearer | `201` supporting document |
| 13 | `GET /dashboard` | bearer | `200` landing page composition |
| 14 | `GET /packages` | bearer | `200` packages |
| 15 | `GET /packages/{packageCode}` | bearer | `200` package + check fields |
| 16 | `POST /case-documents` | bearer | `201` document + OCR verdict |
| 17 | `GET /case-documents` | bearer | `200` document metadata list |
| 18 | `GET /case-documents/{documentId}` | bearer | `200` document + base64 |
| 19 | `POST /drafts` | bearer | `201` create / `200` update |
| 20 | `GET /drafts` | bearer | `200` draft summaries |
| 21 | `GET /drafts/{draftNumber}` | bearer | `200` draft |
| 22 | `POST /drafts/{draftNumber}/validate` | bearer | `200` validation result |
| 23 | `GET /drafts/{draftNumber}/acknowledgment` | bearer | `200` acknowledgment text |
| 24 | `GET /drafts/{draftNumber}/loa` | bearer | `200` LOA HTML |
| 25 | `POST /drafts/{draftNumber}/signature` | bearer | `200` signed LOA PDF |
| 26 | `GET /drafts/{draftNumber}/loa.pdf` | bearer | `200` signed LOA PDF |
| 27 | `POST /cases` | bearer | `201` case |
| 28 | `GET /cases/{referenceNumber}` | bearer | `200` case view |
| 29 | `POST /cases/{referenceNumber}/insufficiencies/{checkCode}/documents` | bearer | `201` document + OCR verdict |
| 30 | `GET /notifications` | bearer | `200` notification history |
| 31 | `GET /activity` | bearer | `200` activity page + chain check |

## Gotchas that cost a debugging hour

1. **The token comes from `/verify-otp`, never from `/sign-in`.** `/sign-in` answers a challenge; only the
   code exchange mints `accessToken`.
2. **`POST /password/change/confirm` and `POST /password/forgot` are anonymous**; only
   `/password/change/request` needs the bearer token.
3. **Everything is an envelope**, including lists (`data: [...]`) and the activity page (`data: { items… }`).
4. **`POST /drafts` requires `packageCode` even on update**, and an omitted `selectedOptionalChecks` clears the
   selection.
5. **Document fetch answers `404 identity_document_not_found`** for an unknown or foreign document id — the
   code is not `not_found`.
6. **Signature field names differ between request and error**: request `signatureContentType`, error
   `signatureImageContentType` (and image problems always carry `signatureImageBase64`).
7. **`POST /cases` requires payment for `B2C` only**, and the payment must match the resolved quote to the
   currency unit; a previously `Rejected` reference can be reused, a `Recorded` one cannot (`409`).
8. **`GET /dashboard` degrades, `GET /cases/{reference}` fails**: a CaseEngine outage gives
   `casesUnavailable: true` on the dashboard but `503 dependency_unavailable` (or a `503` message) on the case
   view and insufficiency upload.
9. **A field-lock**: `PUT /profile` refuses with `409 case_in_progress` while any case is open, and fails
   closed with `503 dependency_unavailable` if CaseEngine cannot be asked.
10. **`isDev: 1` is a local-host affordance**: on any host with `AllowDevOtpResponse` off it answers
    `403 dev_otp_not_enabled`, not the code.

The business narrative for the same flow — with the rules that explain *why* each step exists — is chapter
[13](13-Applicant-Case-Creation). Shared sign-in, token and error plumbing lives on the
[Implementation Guide](../14-Implementation-Guide) landing page; the condensed route tables are in
[API Reference § v1 applicant self-service](../04-API-Reference#v1-applicant-self-service--apiv1coreapplicant)
and [§ v1 applicant case creation](../04-API-Reference#v1-applicant-case-creation--apiv1coreapplicant), and
the credential/role background is in [01 · User Management](01-User-Management#the-applicant-path--shipped).
