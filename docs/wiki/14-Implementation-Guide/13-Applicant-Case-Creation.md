# 13 · Applicant Case Creation — package → documents → draft → LOA → case

> **Engine:** OptimumCore (`/api/v1/core/applicant`) · **Gateway prefix:** `/api/v1/**` · **Direct host:**
> `http://127.0.0.1:5087` · **Policy:** `policy.applicant` (token `sub` is the applicant; no applicant id in a body)
>
> **Full wire reference:** [14 · Applicant Website](14-Applicant-Website) lists every one of the 31
> applicant endpoints (onboarding, sign-in, profile, dashboard, packages, documents, drafts, LOA, submit,
> case view, insufficiency upload, notifications, activity) with its request, response and failure table.
> This page tells the story of the flow; chapter 14 is the contract to build against.

## The flow

1. **Discover** the client's published packages and frozen check field definitions:
   `GET /packages`, `GET /packages/{packageCode}`.
2. **Auto-save a draft** to obtain its number: `POST /drafts { packageCode, selectedOptionalChecks? }` →
   `draftNumber: "DRF-MMYYYY-{SHORT}-000001"`.
3. **Upload each check's document** against that draft:
   `POST /case-documents { applicationNumber, checkReference, checkCode, fileName, contentType, contentBase64 }`
   → sha256 + OCR answer (`detectedDocumentType`, `expectedDocumentType`, `documentTypeFlagged`,
   `extractedFields`, `ocrFlags`). List metadata with `GET /case-documents`, fetch base64 with
   `GET /case-documents/{documentId}`.
4. **Save the draft data**:
   `POST /drafts { draftNumber, packageCode, data: { persona, identity, checks: [{ checkReference, checkCode,
   values, documentIds[] }] } }`. Untouched drafts receive `case.draft-reminder` emails with a deep link; a
   save resets the reminder window.
5. **Validate**: `POST /drafts/{draftNumber}/validate` → `{ isValid, errors, checks, quoteTotal, currency }`.
   Invalid drafts answer `errors` keyed by check (`SALARY.employeeName`, `SALARY.documents`).
6. **Acknowledge** and read the **LOA HTML**: `GET /drafts/{draftNumber}/acknowledgment`,
   `GET /drafts/{draftNumber}/loa`.
7. **Sign**: `POST /drafts/{draftNumber}/signature { signerName, signatureImageBase64?,
   signatureContentType? }` (JPEG ≤ 1 MB or a typed name) → signed LOA PDF (sha256 + base64); fetch later
   with `GET /drafts/{draftNumber}/loa.pdf`.
8. **Submit**: `POST /cases { draftNumber, subjectName?, payment? }` → **201** case. For a `B2C` client
   `payment` is required: `{ paymentReference, paidAt, amount, currency?, packageCode?, packageCost?,
   additionalChecks[]?, checkCount?, total? }` — details of a payment already completed on the frontend, not
   a charge request. `B2B` clients omit it. The dashboard (`GET /dashboard`) returns `paymentType`.
9. **Follow up**: `GET /cases/{referenceNumber}` (status, checks, payment, documents, insufficiency),
   `POST /cases/{referenceNumber}/insufficiencies/{checkCode}/documents`, `GET /notifications` (delivery
   states `Delivered`/`Failed`/`Pending`), `GET /activity` (ALCOA+ log with `chainValid`).

## Rules worth knowing

- Case references are `MMYYYY-{SHORT}-000001` (`SHORT` = `Client.ClientCode`, `GEN` when absent); the sequence
  counter resets on 1 January.
- A payment reference is unique: reusing one already recorded answers `409 conflict`; a payment rejected
  because CaseEngine refused the case can be retried with the same reference.
- A submitted draft is read-only; an insufficiency document requires an open insufficiency and a check the
  case runs (`409`/404 or `intake_check_unresolved` otherwise).
- All errors use the v1 envelope; field errors use the JSON field name.
