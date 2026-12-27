# Slice 81: Compliance Document Tracking & Named-Individual Licenses (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(handles private compliance document uploads outside `wwwroot` with magic-byte validation and role/tenant-scoped downloads, enforces Policy Default #2 `CompanyAndNamedIndividual` bartender license confirmation guard, evaluates document expiry against event dates, sends T-45/30/14/7 reminders via a background worker, and presents human venue verification checklists with non-legal-certification disclaimers)*
- **Owner / Stage**: Stage 2 (Gemini High override for Claude Opus 5.5) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini High override for Claude Sonnet 5.5) -> Stage 5 (`verify-slice.ps1 -SkipVisual`) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b` + Pass-2 Audit)

---

## 1. Scope & Target Files

### In Scope
- **Shared Compliance Models & Pure Event-Date Evaluator (`VendorComplianceModels.cs`)**:
  - DTOs: `VendorDocumentDto`, `VendorRosterPersonDto`, `UpsertVendorRosterPersonRequest`, `VerifyVendorDocumentRequest` (human checklist booleans: `DocumentReadable`, `BusinessOrPersonMatches`, `CoverageOrLicenseTypeMatches`, `ExpiryDateConfirmed`, plus `Approve`, `RejectionReason`, `Notes`), `VerifyRosterPersonRequest`, `UpcomingEventComplianceItemDto`, `UpcomingEventLegComplianceDto`, `DocumentReminderSweepResult`, `VendorComplianceOverviewDto`.
  - Pure deterministic `VendorDocumentComplianceEvaluator`:
    - `EvaluateDocumentAgainstEventDate(verificationStatus, expiresOn, eventDate)` -> flags `ExpiredBeforeEvent` whenever `expiresOn.HasValue && expiresOn.Value < eventDate` (even if valid on upload date), `ValidForEvent` only when `Verified` and `expiresOn == null || expiresOn >= eventDate`.
    - `ResolveReminderThreshold(daysUntilEvent, thresholds)` -> resolves T-45 / T-30 / T-14 / T-7 thresholds deterministically.
    - `ValidateMagicBytes(fileName, contentType, headerBytes)` -> allows only PDF (`%PDF-`), PNG (`89 50 4E 47`), and JPEG (`FF D8 FF`).
- **Private Compliance Document Storage & Service (`VendorComplianceService.cs`, `VendorComplianceEndpoints.cs`, `VendorDocumentReminderBackgroundService.cs`)**:
  - Stores uploaded compliance files privately **outside `wwwroot`** (`App_Data/vendor-documents/{tenantId}/{venueVendorId}/{docId}{ext}` — configurable via `VendorMarketplace:PrivateDocumentRootPath`), max 10 MB, magic-byte verified.
  - Authorized private download (`GET /api/vendor-documents/{documentId}/download`): accessible only to `VenueAdmin` of the resolved tenant or the owning `Vendor` (`Content-Disposition: attachment`, `X-Content-Type-Options: nosniff`); cross-vendor and cross-tenant downloads return `403`/`404`.
  - Company documents (`CertificateOfInsurance`, `LiquorLiability`, `OtherLicense` + `CustomTypeLabel`) and named-individual roster (`VendorRosterPerson`: `FullName`, `RoleOrLicenseType`, `LicenseNumber`, `LicenseExpiresOn`) CRUD for both Vendor (`/api/vendor/documents`, `/api/vendor/roster`) and VenueAdmin on behalf of vendors (`/api/admin/vendors/{venueVendorId}/documents`, `/api/admin/vendors/{venueVendorId}/roster`).
  - Human venue verification with explicit checklist (`POST /api/admin/vendor-documents/{documentId}/verify`, `POST /api/admin/vendors/{venueVendorId}/roster/{personId}/verify`): no OCR or auto-verification; approving a document requires all 4 human checklist flags; rejecting requires a reason.
  - Incomplete-requirements view per upcoming event (`GET /api/admin/vendors/compliance/upcoming`): evaluates every upcoming reservation's vendor legs against `EventDate` (missing required docs, docs expiring before `EventDate`, unverified docs, and named-individual bartender license readiness).
  - T-45 / T-30 / T-14 / T-7 reminders (`NotificationTemplates.VendorDocumentReminder`): idempotent per `(reservation, vendor/document, threshold)` notifying both vendor and venue; manual trigger (`POST /api/admin/vendors/compliance/send-reminders`) + `VendorDocumentReminderBackgroundService`.
- **Policy Default #2 (`CompanyAndNamedIndividual`) Bartending Confirmation Guard (`VendorBookingRequestModels.cs`, `VendorBookingRequestService.cs`)**:
  - Extend `VendorLegDecisionRequest` and `VendorLegTokenDecisionRequest` with optional `Guid? AssignedRosterPersonId = null`.
  - When accepting a `Bartending` leg under `CredentialPolicyModes.CompanyAndNamedIndividual`:
    - Require an assigned active `VendorRosterPerson` belonging to that vendor with `VerificationStatus == Verified` and `LicenseExpiresOn == null || LicenseExpiresOn >= reservation.EventDate` (persisting `leg.AssignedRosterPersonId`), **or** a logged venue waiver for the Bartending rule on that reservation.
    - When `CredentialPolicyMode == CredentialPolicyModes.CompanyOnly`, bypass the named-individual check.
- **Notifications (`NotificationModels.cs`, `NotificationService.cs`, `NotificationTemplateRenderer.cs`)**:
  - Add `NotificationTemplates.VendorDocumentReminder`.
- **Shared Razor UI (`VendorDocumentsPortal.razor/.css`, `VenueAdminVendorCompliance.razor/.css`, nav links)**:
  - `VendorDocumentsPortal.razor` + `.razor.css` (`@page "/vendor/documents"`, `RequireVendor`): manage named-individual bartender roster and view/upload company & license documents.
  - `VenueAdminVendorCompliance.razor` + `.razor.css` (`@page "/admin/vendors/compliance"`, `RequireVenueAdmin`): non-legal-certification disclaimer, upcoming-event incomplete-requirements view, due reminder trigger, human document verification checklist queue, and roster license verification.
  - Activate `/vendor/documents` link in `VendorPortal.razor`, `VendorOfferingsPortal.razor`, `VendorRequestsPortal.razor`, and add `Compliance & Docs` link on `VenueAdminVendors.razor` (leaving `VenueAdminNav` at 13 links).

### Out of Scope
- OCR or automated third-party insurance/license verification; per-guest final count adjustments and settlement export (Slice 82).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorComplianceModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorComplianceService.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorComplianceEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorDocumentReminderBackgroundService.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorDocumentsPortal.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorDocumentsPortal.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendorCompliance.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendorCompliance.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/Vendors/Slice81ComplianceDocumentTrackingTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorMarketplaceConstants.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorBookingRequestModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorBookingRequestService.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Notifications/NotificationModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Notifications/NotificationService.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/NotificationTemplateRenderer.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorPortal.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorOfferingsPortal.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorRequestsPortal.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendors.razor`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Reference, Contracts & Design Tokens

### Visual & CSS Gate Compliance
- **Route(s)**: `/vendor/documents`, `/admin/vendors/compliance` *(verified via deterministic CSS checks ZC1001–ZC1005 + bUnit; existing Oasis storefront routes untouched)*
- **Scope blocks**: Vendor documents & roster portal, Venue Admin compliance verification & incomplete-requirements view
- **Viewports**: mobile 375, tablet 768, desktop 1280
- **Tokens to use** (`wwwroot/css/app.css`): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--brand-error`, `--font-heading`, `--font-body`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--container-max`, `--card-radius`, `--btn-radius`.

---

## 3. Behavior (Gherkin Scenarios)

```gherkin
Feature: Vendor Compliance Document Tracking, Named-Individual Licenses, and Event-Date Reminders

  Scenario: Document expiry is checked against the event date rather than upload date
    Given a COI uploaded today that is valid today but expires before the event date (2027-06-15)
    When evaluated against EventDate 2027-06-15
    Then it is flagged ExpiredBeforeEvent and appears in the venue incomplete-requirements view
    And a verified COI expiring on or after 2027-06-15 is marked ValidForEvent and is not flagged

  Scenario: Private compliance document upload validates magic bytes and restricts downloads to owning vendor or venue admin
    Given Vendor A uploads a valid PDF COI stored outside wwwroot
    When Vendor A or Venue A Admin requests GET /api/vendor-documents/{id}/download
    Then the PDF downloads with Content-Disposition attachment
    And Vendor B attempting to download Vendor A's document receives 403/404
    And uploading a spoofed .pdf with non-PDF magic bytes fails with 400 Bad Request

  Scenario: Human venue verification checklist and named-individual bartender confirmation guard (Policy Default #2)
    Given Venue A uses default CredentialPolicyMode = CompanyAndNamedIndividual
    And a bartending vendor has an unverified or missing rostered bartender license
    When the bartender tries to accept a Bartending leg without a verified rostered individual valid on EventDate (and without a venue waiver)
    Then acceptance is blocked with 400 Bad Request
    And once the vendor adds a rostered bartender, Venue Admin verifies their license with expiry >= EventDate, and the vendor accepts assigning that person
    Then the leg confirms and records AssignedRosterPersonId

  Scenario: T-45, T-30, T-14, and T-7 reminders fire idempotently for missing or expiring-before-event documents
    Given an upcoming reservation with a missing or expiring-before-event COI
    When the reminder sweep runs at T-45, T-30, T-14, and T-7 days before the event
    Then VendorDocumentReminder emails are sent to both the vendor and venue once per threshold
    And running the sweep twice at the same threshold does not duplicate reminders

  Scenario: VenueAdminVendorCompliance and VendorDocumentsPortal UI render required sections via bUnit
    Given VenueAdminVendorCompliance and VendorDocumentsPortal rendered with bUnit
    Then VenueAdminVendorCompliance displays VenueAdminNav (13 links), the non-legal-certification notice, upcoming incomplete events, and verification checklist
    And VendorDocumentsPortal displays the vendor nav with active Documents & Licenses link, roster list, and document list
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 81 scoped (`slice-81.md`, `Type: UI`, `Risk: High`, private storage, event-date expiry, human checklist, named-individual bartender guard, T-45/30/14/7 reminders, UI, Gherkin)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement compliance models, private document service, endpoints, bartender confirmation guard, reminder worker, notification template, and UI pages
- [x] **Stage 5 (Verify)**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-81.md -SkipVisual` (build `-warnaserror`, full `dotnet test`, CSS checks ZC1001–ZC1005)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local reviews (`qwen3:8b` `16384` + `gemma4:e4b`), Pass-2 audit (`Risk: High`), commit `slice-81`, and refresh `.ai/repo-map.md`
