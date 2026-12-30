using System.Net;
using ZeroCoolVenue.Shared.UI.Features.Notifications;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;

public sealed class NotificationTemplateRenderer : INotificationTemplateRenderer
{
    public RenderedNotificationTemplate Render(
        string templateType,
        string venueName,
        IReadOnlyDictionary<string, string> tokens)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateType);
        ArgumentNullException.ThrowIfNull(tokens);

        var safeVenuePlain = SanitizeHeader(string.IsNullOrWhiteSpace(venueName) ? "ZeroCoolVenue" : venueName);
        var safeVenueHtml = WebUtility.HtmlEncode(safeVenuePlain);

        return templateType.Trim() switch
        {
            NotificationTemplates.AccountActivation => RenderAccountActivation(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.TourConfirmation => RenderTourConfirmation(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.ReservationUpdate => RenderReservationUpdate(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.PaymentReceipt => RenderPaymentReceipt(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.TestNotification => RenderTestNotification(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.VendorInvite => RenderVendorInvite(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.VendorProfileAwaitingApproval => RenderVendorProfileAwaitingApproval(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.VendorBookingRequest => RenderVendorBookingRequest(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.VendorLegAccepted => RenderVendorLegDecision(safeVenuePlain, safeVenueHtml, tokens, "Confirmed", "Vendor Confirmed Booking Add-On"),
            NotificationTemplates.VendorLegDeclined => RenderVendorLegDecision(safeVenuePlain, safeVenueHtml, tokens, "Declined", "Vendor Declined Booking Add-On (Refund Issued)"),
            NotificationTemplates.VendorLegExpired => RenderVendorLegDecision(safeVenuePlain, safeVenueHtml, tokens, "Expired", "Vendor Hold Expired (Refund Issued)"),
            NotificationTemplates.VendorDocumentReminder => RenderVendorDocumentReminder(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.FinalCountDeadlineReminder => RenderFinalCountDeadlineReminder(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.VendorMarketplaceApplication => RenderVendorMarketplaceApplication(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.VenueMarketplaceInvite => RenderVenueMarketplaceInvite(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.VendorConnectionDecision => RenderVendorConnectionDecision(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.MfaVerificationCode => RenderMfaVerificationCode(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.SetupGoLiveRequested => RenderSetupGoLiveRequested(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.SetupGoLiveApproved => RenderSetupGoLiveApproved(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.SetupGoLiveChangesRequested => RenderSetupGoLiveChangesRequested(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.SetupDoneForYouRequested => RenderSetupDoneForYouRequested(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.SetupStallReminder => RenderSetupStallReminder(safeVenuePlain, safeVenueHtml, tokens),
            NotificationTemplates.ReviewRequest => RenderReviewEmail(safeVenuePlain, safeVenueHtml, tokens, isReminder: false),
            NotificationTemplates.ReviewReminder => RenderReviewEmail(safeVenuePlain, safeVenueHtml, tokens, isReminder: true),
            NotificationTemplates.NewPendingReview => RenderNewPendingReview(safeVenuePlain, safeVenueHtml, tokens),
            _ => throw new ArgumentException($"Unsupported notification template '{templateType}'.", nameof(templateType))
        };
    }

    private static RenderedNotificationTemplate RenderAccountActivation(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var namePlain = GetToken(tokens, "GuestName", "Guest");
        var actionUrlPlain = GetToken(tokens, "ActionUrl", string.Empty);

        var subject = SanitizeHeader($"Welcome to {venuePlain} — Activate Your Account");
        var plain = string.IsNullOrWhiteSpace(actionUrlPlain)
            ? $"Hello {namePlain},\n\nWelcome to {venuePlain}. Your portal account is ready."
            : $"Hello {namePlain},\n\nWelcome to {venuePlain}. Activate your account here: {actionUrlPlain}";

        var html = BuildHtmlShell(
            venueHtml,
            $"Welcome to {venueHtml}",
            $"<p>Hello {WebUtility.HtmlEncode(namePlain)},</p>" +
            $"<p>Your account with <strong>{venueHtml}</strong> is ready.</p>" +
            (string.IsNullOrWhiteSpace(actionUrlPlain)
                ? string.Empty
                : $"<p>Activation link: {WebUtility.HtmlEncode(actionUrlPlain)}</p>"));

        var sms = TruncateSms($"{venuePlain}: Welcome {namePlain}! Your account is ready.");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderTourConfirmation(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var guestPlain = GetToken(tokens, "GuestName", "Guest");
        var tourDateTimePlain = GetToken(tokens, "TourDateTime", "your scheduled time");
        var addressPlain = GetToken(tokens, "VenueAddress", string.Empty);

        var subject = SanitizeHeader($"Private Tour Confirmed — {venuePlain}");
        var plain = $"Hello {guestPlain},\n\nYour private tour at {venuePlain} is confirmed for {tourDateTimePlain}." +
            (string.IsNullOrWhiteSpace(addressPlain) ? string.Empty : $"\nLocation: {addressPlain}");

        var html = BuildHtmlShell(
            venueHtml,
            "Private Tour Confirmed",
            $"<p>Hello {WebUtility.HtmlEncode(guestPlain)},</p>" +
            $"<p>Your private tour at <strong>{venueHtml}</strong> is confirmed for <strong>{WebUtility.HtmlEncode(tourDateTimePlain)}</strong>.</p>" +
            (string.IsNullOrWhiteSpace(addressPlain)
                ? string.Empty
                : $"<p>Location: {WebUtility.HtmlEncode(addressPlain)}</p>"));

        var sms = TruncateSms($"{venuePlain}: Private tour confirmed for {tourDateTimePlain}. We look forward to hosting you!");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderReservationUpdate(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var guestPlain = GetToken(tokens, "GuestName", "Guest");
        var eventDatePlain = GetToken(tokens, "EventDate", "your event date");
        var statusPlain = GetToken(tokens, "ReservationStatus", "Updated");

        var subject = SanitizeHeader($"Reservation Update ({statusPlain}) — {venuePlain}");
        var plain = $"Hello {guestPlain},\n\nYour reservation at {venuePlain} for {eventDatePlain} is now: {statusPlain}.";

        var html = BuildHtmlShell(
            venueHtml,
            "Event Reservation Update",
            $"<p>Hello {WebUtility.HtmlEncode(guestPlain)},</p>" +
            $"<p>Your reservation at <strong>{venueHtml}</strong> for <strong>{WebUtility.HtmlEncode(eventDatePlain)}</strong> has been updated to: <strong>{WebUtility.HtmlEncode(statusPlain)}</strong>.</p>");

        var sms = TruncateSms($"{venuePlain}: Reservation for {eventDatePlain} status is now {statusPlain}.");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderPaymentReceipt(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var guestPlain = GetToken(tokens, "GuestName", "Guest");
        var amountPlain = GetToken(tokens, "AmountDisplay", "$0.00");
        var referencePlain = GetToken(tokens, "PaymentReference", "N/A");

        var subject = SanitizeHeader($"Payment Receipt ({amountPlain}) — {venuePlain}");
        var plain = $"Hello {guestPlain},\n\nThank you for your payment of {amountPlain} to {venuePlain}.\nReference: {referencePlain}";

        var html = BuildHtmlShell(
            venueHtml,
            "Payment Receipt",
            $"<p>Hello {WebUtility.HtmlEncode(guestPlain)},</p>" +
            $"<p>We received your payment of <strong>{WebUtility.HtmlEncode(amountPlain)}</strong> for <strong>{venueHtml}</strong>.</p>" +
            $"<p>Reference: {WebUtility.HtmlEncode(referencePlain)}</p>");

        var sms = TruncateSms($"{venuePlain}: Payment receipt for {amountPlain} (Ref: {referencePlain}). Thank you!");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderTestNotification(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var sentAtPlain = GetToken(tokens, "SentAtUtc", string.Empty);
        var subject = SanitizeHeader($"Test Notification — {venuePlain}");
        var plain = string.IsNullOrWhiteSpace(sentAtPlain)
            ? $"This is a test notification from {venuePlain}."
            : $"This is a test notification from {venuePlain} sent at {sentAtPlain}.";

        var html = BuildHtmlShell(
            venueHtml,
            "Test Notification",
            $"<p>This is a test notification from <strong>{venueHtml}</strong>.</p>" +
            (string.IsNullOrWhiteSpace(sentAtPlain)
                ? string.Empty
                : $"<p>Timestamp (UTC): {WebUtility.HtmlEncode(sentAtPlain)}</p>"));

        var sms = TruncateSms($"{venuePlain}: Test SMS notification delivered successfully.");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderVendorInvite(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var inviteePlain = GetToken(tokens, "InviteeName", "Vendor Partner");
        var categoryPlain = GetToken(tokens, "Category", "Event Services");
        var inviteUrlPlain = GetToken(tokens, "InviteUrl", string.Empty);
        var expiresPlain = GetToken(tokens, "ExpiresAtUtc", string.Empty);

        var subject = SanitizeHeader($"You Are Invited as a Preferred Vendor — {venuePlain}");
        var plain = $"Hello {inviteePlain},\n\n{venuePlain} has invited you to set up your vendor profile ({categoryPlain})." +
            (string.IsNullOrWhiteSpace(inviteUrlPlain) ? string.Empty : $"\nAccept invitation: {inviteUrlPlain}") +
            (string.IsNullOrWhiteSpace(expiresPlain) ? string.Empty : $"\nThis single-use link expires on {expiresPlain}.");

        var html = BuildHtmlShell(
            venueHtml,
            $"Vendor Invitation — {venueHtml}",
            $"<p>Hello {WebUtility.HtmlEncode(inviteePlain)},</p>" +
            $"<p><strong>{venueHtml}</strong> has invited you to join their curated vendor catalog ({WebUtility.HtmlEncode(categoryPlain)}).</p>" +
            (string.IsNullOrWhiteSpace(inviteUrlPlain)
                ? string.Empty
                : $"<p>Accept your single-use invitation: <a href=\"{WebUtility.HtmlEncode(inviteUrlPlain)}\">{WebUtility.HtmlEncode(inviteUrlPlain)}</a></p>") +
            (string.IsNullOrWhiteSpace(expiresPlain)
                ? string.Empty
                : $"<p>Expires: {WebUtility.HtmlEncode(expiresPlain)}</p>"));

        var sms = TruncateSms($"{venuePlain}: You have been invited to set up your vendor profile.");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderVendorProfileAwaitingApproval(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var businessPlain = GetToken(tokens, "BusinessName", "A vendor");
        var categoryPlain = GetToken(tokens, "Category", "Event Services");

        var subject = SanitizeHeader($"Vendor Profile Awaiting Approval: {businessPlain} — {venuePlain}");
        var plain = $"Hello {venuePlain} team,\n\n{businessPlain} ({categoryPlain}) has completed their vendor setup and is awaiting your review and approval in Venue Admin.";

        var html = BuildHtmlShell(
            venueHtml,
            "Vendor Profile Awaiting Approval",
            $"<p><strong>{WebUtility.HtmlEncode(businessPlain)}</strong> ({WebUtility.HtmlEncode(categoryPlain)}) has completed their vendor profile and is ready for review in Venue Admin.</p>" +
            "<p>Nothing appears publicly on your site until you approve this vendor.</p>");

        var sms = TruncateSms($"{venuePlain}: Vendor {businessPlain} is awaiting your approval.");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderVendorBookingRequest(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var vendorPlain = GetToken(tokens, "VendorName", "Vendor Partner");
        var offeringPlain = GetToken(tokens, "OfferingName", "Event Service");
        var eventDatePlain = GetToken(tokens, "EventDate", "upcoming event");
        var amountPlain = GetToken(tokens, "AmountDisplay", "$0.00");
        var expiresPlain = GetToken(tokens, "HoldExpiresAtUtc", "within 48 hours");
        var respondUrlPlain = GetToken(tokens, "RespondUrl", string.Empty);

        var subject = SanitizeHeader($"Action Required: New Booking Request ({eventDatePlain}) — {venuePlain}");
        var plain = $"Hello {vendorPlain},\n\nYou have a new booking request at {venuePlain} for {offeringPlain} on {eventDatePlain} ({amountPlain})." +
            $"\nPlease accept or decline before {expiresPlain}." +
            (string.IsNullOrWhiteSpace(respondUrlPlain) ? string.Empty : $"\nRespond here: {respondUrlPlain}");

        var html = BuildHtmlShell(
            venueHtml,
            "New Vendor Booking Request",
            $"<p>Hello {WebUtility.HtmlEncode(vendorPlain)},</p>" +
            $"<p>You have a new request-to-book add-on at <strong>{venueHtml}</strong>:</p>" +
            $"<p><strong>{WebUtility.HtmlEncode(offeringPlain)}</strong> on <strong>{WebUtility.HtmlEncode(eventDatePlain)}</strong> ({WebUtility.HtmlEncode(amountPlain)}).</p>" +
            $"<p>Please accept or decline before <strong>{WebUtility.HtmlEncode(expiresPlain)}</strong>. Unanswered holds expire automatically.</p>" +
            (string.IsNullOrWhiteSpace(respondUrlPlain)
                ? string.Empty
                : $"<p>Respond now: <a href=\"{WebUtility.HtmlEncode(respondUrlPlain)}\">{WebUtility.HtmlEncode(respondUrlPlain)}</a></p>"));

        var sms = TruncateSms($"{venuePlain}: New booking request for {offeringPlain} on {eventDatePlain}. Respond before {expiresPlain}.");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderVendorLegDecision(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens,
        string statusLabel,
        string heading)
    {
        var vendorPlain = GetToken(tokens, "VendorName", "Vendor");
        var offeringPlain = GetToken(tokens, "OfferingName", "Add-on service");
        var eventDatePlain = GetToken(tokens, "EventDate", "your event");
        var refundPlain = GetToken(tokens, "RefundDisplay", string.Empty);
        var reasonPlain = GetToken(tokens, "DecisionReason", string.Empty);

        var subject = SanitizeHeader($"Vendor Add-On {statusLabel}: {offeringPlain} — {venuePlain}");
        var plain = $"Update from {venuePlain}:\n\n{vendorPlain} ({offeringPlain}) for {eventDatePlain} is now {statusLabel}." +
            (string.IsNullOrWhiteSpace(refundPlain) ? string.Empty : $"\nRefund issued: {refundPlain}.") +
            (string.IsNullOrWhiteSpace(reasonPlain) ? string.Empty : $"\nNote: {reasonPlain}");

        var html = BuildHtmlShell(
            venueHtml,
            WebUtility.HtmlEncode(heading),
            $"<p><strong>{WebUtility.HtmlEncode(vendorPlain)}</strong> — {WebUtility.HtmlEncode(offeringPlain)} for <strong>{WebUtility.HtmlEncode(eventDatePlain)}</strong> is now <strong>{WebUtility.HtmlEncode(statusLabel)}</strong>.</p>" +
            (string.IsNullOrWhiteSpace(refundPlain) ? string.Empty : $"<p>Refund issued to original payment method: <strong>{WebUtility.HtmlEncode(refundPlain)}</strong>.</p>") +
            (string.IsNullOrWhiteSpace(reasonPlain) ? string.Empty : $"<p>Note: {WebUtility.HtmlEncode(reasonPlain)}</p>"));

        var sms = TruncateSms($"{venuePlain}: {vendorPlain} ({offeringPlain}) for {eventDatePlain} is now {statusLabel}.");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderVendorDocumentReminder(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var vendorPlain = GetToken(tokens, "VendorName", "Vendor Partner");
        var eventDatePlain = GetToken(tokens, "EventDate", "upcoming event");
        var thresholdPlain = GetToken(tokens, "ThresholdLabel", "T-14");
        var issuesPlain = GetToken(tokens, "IssuesSummary", "Missing or expiring compliance document.");

        var subject = SanitizeHeader($"Document Reminder ({thresholdPlain}) for {eventDatePlain} — {vendorPlain} — {venuePlain}");
        var plain = $"Compliance document reminder ({thresholdPlain}) from {venuePlain}:\n\n" +
            $"Vendor: {vendorPlain}\nEvent Date: {eventDatePlain}\nAction Needed: {issuesPlain}\n\n" +
            "Please upload valid insurance/license documents covering the event date so the venue can verify them. Software tracks documents only and does not certify legal or insurance compliance.";

        var html = BuildHtmlShell(
            venueHtml,
            $"Compliance Document Reminder ({WebUtility.HtmlEncode(thresholdPlain)})",
            $"<p>This is a <strong>{WebUtility.HtmlEncode(thresholdPlain)}</strong> document reminder for <strong>{WebUtility.HtmlEncode(vendorPlain)}</strong> at <strong>{venueHtml}</strong>.</p>" +
            $"<p><strong>Event Date:</strong> {WebUtility.HtmlEncode(eventDatePlain)}</p>" +
            $"<p><strong>Items Needing Attention:</strong> {WebUtility.HtmlEncode(issuesPlain)}</p>" +
            "<p>Documents must be valid through the event date and verified by the venue. Software tracks documents only and does not certify legal or insurance compliance.</p>");

        var sms = TruncateSms($"{venuePlain} ({thresholdPlain}): {vendorPlain} has missing/expiring docs for {eventDatePlain}.");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderFinalCountDeadlineReminder(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var hostPlain = GetToken(tokens, "CustomerName", "Event Host");
        var eventDatePlain = GetToken(tokens, "EventDate", "your event");
        var deadlinePlain = GetToken(tokens, "DeadlineDate", "soon");
        var currentCountPlain = GetToken(tokens, "CurrentGuestCount", "current guest count");

        var subject = SanitizeHeader($"Final Guest Count Deadline Approaching ({deadlinePlain}) — {venuePlain}");
        var plain = $"Hello {hostPlain},\n\nThe final guest count deadline for your {venuePlain} event on {eventDatePlain} is {deadlinePlain} (currently {currentCountPlain} guests). Please finalize your per-guest count before the deadline so catering and staffing totals are accurate.";

        var html = BuildHtmlShell(
            venueHtml,
            "Final Guest Count Deadline Approaching",
            $"<p>Hello {WebUtility.HtmlEncode(hostPlain)},</p>" +
            $"<p>Your final guest count deadline for <strong>{venueHtml}</strong> on <strong>{WebUtility.HtmlEncode(eventDatePlain)}</strong> is <strong>{WebUtility.HtmlEncode(deadlinePlain)}</strong>.</p>" +
            $"<p>Current guest count on file: <strong>{WebUtility.HtmlEncode(currentCountPlain)}</strong>. Please update your final headcount before the deadline.</p>");

        var sms = TruncateSms($"{venuePlain}: Final guest count for {eventDatePlain} is due {deadlinePlain}.");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderVendorMarketplaceApplication(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var vendorPlain = GetToken(tokens, "VendorName", "A marketplace vendor");
        var categoryPlain = GetToken(tokens, "Category", "Event Services");
        var messagePlain = GetToken(tokens, "Message", string.Empty);
        var approveUrlPlain = GetToken(tokens, "ActionUrl", string.Empty);
        var expiresPlain = GetToken(tokens, "ExpiresAtUtc", string.Empty);

        var subject = SanitizeHeader($"Vendor Application: {vendorPlain} ({categoryPlain}) — {venuePlain}");
        var plain = $"Hello {venuePlain} team,\n\n{vendorPlain} ({categoryPlain}) has requested to serve events at {venuePlain} as an approved package add-on vendor." +
            (string.IsNullOrWhiteSpace(messagePlain) ? string.Empty : $"\n\nMessage from vendor:\n{messagePlain}") +
            (string.IsNullOrWhiteSpace(approveUrlPlain) ? string.Empty : $"\n\nReview & approve or decline: {approveUrlPlain}") +
            (string.IsNullOrWhiteSpace(expiresPlain) ? string.Empty : $"\nThis single-use link expires on {expiresPlain}.");

        var html = BuildHtmlShell(
            venueHtml,
            "New Vendor Application",
            $"<p><strong>{WebUtility.HtmlEncode(vendorPlain)}</strong> ({WebUtility.HtmlEncode(categoryPlain)}) has applied to serve events at <strong>{venueHtml}</strong> as a package add-on vendor.</p>" +
            (string.IsNullOrWhiteSpace(messagePlain)
                ? string.Empty
                : $"<p><em>\"{WebUtility.HtmlEncode(messagePlain)}\"</em></p>") +
            (string.IsNullOrWhiteSpace(approveUrlPlain)
                ? string.Empty
                : $"<p>Review &amp; approve or decline: <a href=\"{WebUtility.HtmlEncode(approveUrlPlain)}\">{WebUtility.HtmlEncode(approveUrlPlain)}</a></p>") +
            (string.IsNullOrWhiteSpace(expiresPlain)
                ? string.Empty
                : $"<p>Single-use link expires: {WebUtility.HtmlEncode(expiresPlain)}</p>"));

        var sms = TruncateSms($"{venuePlain}: {vendorPlain} ({categoryPlain}) applied to serve your venue.");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderVenueMarketplaceInvite(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var vendorPlain = GetToken(tokens, "VendorName", "Vendor Partner");
        var categoryPlain = GetToken(tokens, "Category", "Event Services");
        var messagePlain = GetToken(tokens, "Message", string.Empty);
        var acceptUrlPlain = GetToken(tokens, "ActionUrl", string.Empty);
        var expiresPlain = GetToken(tokens, "ExpiresAtUtc", string.Empty);

        var subject = SanitizeHeader($"{venuePlain} Invited You to Provide Services ({categoryPlain})");
        var plain = $"Hello {vendorPlain},\n\n{venuePlain} discovered your business in the ZeroCoolVenue Marketplace and invited you to provide {categoryPlain} services for their events." +
            (string.IsNullOrWhiteSpace(messagePlain) ? string.Empty : $"\n\nMessage from {venuePlain}:\n{messagePlain}") +
            (string.IsNullOrWhiteSpace(acceptUrlPlain) ? string.Empty : $"\n\nAccept or decline invitation: {acceptUrlPlain}") +
            (string.IsNullOrWhiteSpace(expiresPlain) ? string.Empty : $"\nThis single-use link expires on {expiresPlain}.");

        var html = BuildHtmlShell(
            venueHtml,
            $"Invitation to Serve {venueHtml}",
            $"<p>Hello {WebUtility.HtmlEncode(vendorPlain)},</p>" +
            $"<p><strong>{venueHtml}</strong> invited you from the ZeroCoolVenue Marketplace to offer <strong>{WebUtility.HtmlEncode(categoryPlain)}</strong> services as an approved venue add-on.</p>" +
            (string.IsNullOrWhiteSpace(messagePlain)
                ? string.Empty
                : $"<p><em>\"{WebUtility.HtmlEncode(messagePlain)}\"</em></p>") +
            (string.IsNullOrWhiteSpace(acceptUrlPlain)
                ? string.Empty
                : $"<p>Accept or decline: <a href=\"{WebUtility.HtmlEncode(acceptUrlPlain)}\">{WebUtility.HtmlEncode(acceptUrlPlain)}</a></p>") +
            (string.IsNullOrWhiteSpace(expiresPlain)
                ? string.Empty
                : $"<p>Single-use link expires: {WebUtility.HtmlEncode(expiresPlain)}</p>"));

        var sms = TruncateSms($"{venuePlain} invited you from the marketplace to provide {categoryPlain} services.");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderVendorConnectionDecision(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var vendorPlain = GetToken(tokens, "VendorName", "Vendor Partner");
        var decisionPlain = GetToken(tokens, "Decision", "Updated");
        var notePlain = GetToken(tokens, "ResponseNote", string.Empty);

        var subject = SanitizeHeader($"Vendor Connection {decisionPlain}: {vendorPlain} — {venuePlain}");
        var plain = $"Update regarding {vendorPlain} and {venuePlain}:\n\nThe venue connection request was {decisionPlain}." +
            (string.IsNullOrWhiteSpace(notePlain) ? string.Empty : $"\nNote: {notePlain}");

        var html = BuildHtmlShell(
            venueHtml,
            $"Vendor Connection {WebUtility.HtmlEncode(decisionPlain)}",
            $"<p>The connection request between <strong>{WebUtility.HtmlEncode(vendorPlain)}</strong> and <strong>{venueHtml}</strong> has been marked <strong>{WebUtility.HtmlEncode(decisionPlain)}</strong>.</p>" +
            (string.IsNullOrWhiteSpace(notePlain)
                ? string.Empty
                : $"<p>Note: {WebUtility.HtmlEncode(notePlain)}</p>"));

        var sms = TruncateSms($"{venuePlain}: Connection with {vendorPlain} was {decisionPlain}.");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderMfaVerificationCode(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var codePlain = GetToken(tokens, "Code", "000000");
        var expiresMinutesPlain = GetToken(tokens, "ExpiresMinutes", "10");
        var actionLabelPlain = GetToken(tokens, "ActionLabel", "sign in");

        var subject = SanitizeHeader($"Your Security Verification Code — {venuePlain}");
        var plain = $"Use verification code {codePlain} to {actionLabelPlain} on {venuePlain}.\n\n" +
            $"This code expires in {expiresMinutesPlain} minutes. If you did not request this code, ignore this message and change your password.";

        var html = BuildHtmlShell(
            venueHtml,
            "Security Verification Code",
            $"<p>Use the verification code below to {WebUtility.HtmlEncode(actionLabelPlain)} on <strong>{venueHtml}</strong>:</p>" +
            $"<p style=\"font-size:28px;font-weight:700;letter-spacing:0.25em;margin:16px 0;\">{WebUtility.HtmlEncode(codePlain)}</p>" +
            $"<p>This code expires in <strong>{WebUtility.HtmlEncode(expiresMinutesPlain)} minutes</strong>. If you did not request it, ignore this message.</p>");

        var sms = TruncateSms($"{venuePlain}: Your security code is {codePlain}. Expires in {expiresMinutesPlain} min.");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderSetupGoLiveRequested(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var submittedVenuePlain = GetToken(tokens, "VenueName", venuePlain);
        var warningsSummaryPlain = GetToken(tokens, "WarningsSummary", "No warnings");
        var submissionNotePlain = GetToken(tokens, "SubmissionNote", string.Empty);
        var reviewUrlPlain = GetToken(tokens, "ReviewQueueUrl", "/superadmin/go-live");

        var subject = SanitizeHeader($"Go-Live Review Requested: {submittedVenuePlain}");
        var plain = $"{submittedVenuePlain} has submitted their venue website for go-live review.\n\n" +
            $"Warnings Summary: {warningsSummaryPlain}" +
            (string.IsNullOrWhiteSpace(submissionNotePlain) ? string.Empty : $"\nOwner Note: {submissionNotePlain}") +
            $"\nReview Queue: {reviewUrlPlain}";

        var html = BuildHtmlShell(
            venueHtml,
            $"Go-Live Review Requested: {WebUtility.HtmlEncode(submittedVenuePlain)}",
            $"<p><strong>{WebUtility.HtmlEncode(submittedVenuePlain)}</strong> is ready for go-live review.</p>" +
            $"<p><strong>Warnings Summary:</strong> {WebUtility.HtmlEncode(warningsSummaryPlain)}</p>" +
            (string.IsNullOrWhiteSpace(submissionNotePlain)
                ? string.Empty
                : $"<p><strong>Owner Note:</strong> {WebUtility.HtmlEncode(submissionNotePlain)}</p>") +
            $"<p>Open the Platform Admin Go-Live Review Queue: {WebUtility.HtmlEncode(reviewUrlPlain)}</p>");

        var sms = TruncateSms($"Go-live review requested for {submittedVenuePlain}.");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderSetupGoLiveApproved(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var reviewerNotePlain = GetToken(tokens, "ReviewerNote", string.Empty);
        var siteUrlPlain = GetToken(tokens, "SiteUrl", string.Empty);

        var subject = SanitizeHeader($"Your Venue Website Is Live — {venuePlain}");
        var plain = $"Congratulations!\n\n{venuePlain} has been approved and is now live for public visitors and bookings." +
            (string.IsNullOrWhiteSpace(siteUrlPlain) ? string.Empty : $"\nLive Site: {siteUrlPlain}") +
            (string.IsNullOrWhiteSpace(reviewerNotePlain) ? string.Empty : $"\nReviewer Note: {reviewerNotePlain}");

        var html = BuildHtmlShell(
            venueHtml,
            "Your Venue Website Is Live",
            $"<p>Congratulations! <strong>{venueHtml}</strong> has been approved and is now live for public visitors, tours, and bookings.</p>" +
            (string.IsNullOrWhiteSpace(siteUrlPlain)
                ? string.Empty
                : $"<p>Live Site: <a href=\"{WebUtility.HtmlEncode(siteUrlPlain)}\">{WebUtility.HtmlEncode(siteUrlPlain)}</a></p>") +
            (string.IsNullOrWhiteSpace(reviewerNotePlain)
                ? string.Empty
                : $"<p><strong>Reviewer Note:</strong> {WebUtility.HtmlEncode(reviewerNotePlain)}</p>"));

        var sms = TruncateSms($"{venuePlain}: Your venue website is approved and now live!");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderSetupGoLiveChangesRequested(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var reviewerNotePlain = GetToken(tokens, "ReviewerNote", "Please review the requested updates in your Setup Checklist.");
        var setupUrlPlain = GetToken(tokens, "SetupUrl", "/admin/setup/go-live");

        var subject = SanitizeHeader($"Go-Live Review Feedback — {venuePlain}");
        var plain = $"Before {venuePlain} goes live, please address the following feedback from your reviewer:\n\n" +
            $"{reviewerNotePlain}\n\n" +
            $"Once updated, resubmit from your Go-Live step: {setupUrlPlain}";

        var html = BuildHtmlShell(
            venueHtml,
            "Go-Live Review Feedback",
            $"<p>Before <strong>{venueHtml}</strong> goes live, please address the reviewer feedback below:</p>" +
            $"<p><strong>Reviewer Notes:</strong> {WebUtility.HtmlEncode(reviewerNotePlain)}</p>" +
            $"<p>Once you have made these updates, resubmit from your Go-Live page ({WebUtility.HtmlEncode(setupUrlPlain)}).</p>");

        var sms = TruncateSms($"{venuePlain}: Go-live changes requested. Check your email or Setup Checklist for details.");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderSetupDoneForYouRequested(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var requestedVenuePlain = GetToken(tokens, "VenueName", venuePlain);
        var scopeSummaryPlain = GetToken(tokens, "ScopeSummary", "WholeSetup");
        var contactSummaryPlain = GetToken(tokens, "ContactSummary", "See queue");
        var notesPlain = GetToken(tokens, "Notes", string.Empty);
        var queueUrlPlain = GetToken(tokens, "QueueUrl", "/superadmin/done-for-you");

        var subject = SanitizeHeader($"Done-For-You Setup Requested: {requestedVenuePlain}");
        var plain = $"{requestedVenuePlain} requested Done-For-You setup assistance.\n\n" +
            $"Scope: {scopeSummaryPlain}\n" +
            $"Preferred Contact: {contactSummaryPlain}" +
            (string.IsNullOrWhiteSpace(notesPlain) ? string.Empty : $"\nOwner Notes: {notesPlain}") +
            $"\nQueue: {queueUrlPlain}";

        var html = BuildHtmlShell(
            venueHtml,
            $"Done-For-You Requested: {WebUtility.HtmlEncode(requestedVenuePlain)}",
            $"<p><strong>{WebUtility.HtmlEncode(requestedVenuePlain)}</strong> has requested Done-For-You setup assistance.</p>" +
            $"<p><strong>Scope:</strong> {WebUtility.HtmlEncode(scopeSummaryPlain)}</p>" +
            $"<p><strong>Preferred Contact:</strong> {WebUtility.HtmlEncode(contactSummaryPlain)}</p>" +
            (string.IsNullOrWhiteSpace(notesPlain)
                ? string.Empty
                : $"<p><strong>Owner Notes:</strong> {WebUtility.HtmlEncode(notesPlain)}</p>") +
            $"<p>Manage this request in the Platform Admin Done-For-You Queue: {WebUtility.HtmlEncode(queueUrlPlain)}</p>");

        var sms = TruncateSms($"Done-For-You setup requested by {requestedVenuePlain} ({scopeSummaryPlain}).");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderSetupStallReminder(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var progressPlain = GetToken(tokens, "ProgressPercent", "0");
        var nextStepPlain = GetToken(tokens, "NextStepTitle", "Continue your Venue Setup Checklist");
        var setupUrlPlain = GetToken(tokens, "SetupUrl", "/admin/setup");
        var reminderNumberPlain = GetToken(tokens, "ReminderNumber", "1");
        var totalRemindersPlain = GetToken(tokens, "TotalReminders", "2");

        var subject = SanitizeHeader($"Continue Setting Up {venuePlain} ({progressPlain}% Complete)");
        var plain = $"Hello {venuePlain} team,\n\n" +
            $"Your venue website setup is {progressPlain}% complete. Your next recommended step is: {nextStepPlain}.\n\n" +
            $"Sign in to pick up right where you left off: {setupUrlPlain}\n\n" +
            $"This is reminder {reminderNumberPlain} of {totalRemindersPlain}. Reminders stop automatically after {totalRemindersPlain} messages, or you can opt out anytime on your Setup Checklist.";

        var html = BuildHtmlShell(
            venueHtml,
            $"Continue Setting Up {venueHtml}",
            $"<p>Your venue website setup for <strong>{venueHtml}</strong> is currently <strong>{WebUtility.HtmlEncode(progressPlain)}% complete</strong>.</p>" +
            $"<p><strong>Next Recommended Step:</strong> {WebUtility.HtmlEncode(nextStepPlain)}</p>" +
            $"<p>Sign in to continue where you left off: <a href=\"{WebUtility.HtmlEncode(setupUrlPlain)}\">{WebUtility.HtmlEncode(setupUrlPlain)}</a></p>" +
            $"<p>This is reminder {WebUtility.HtmlEncode(reminderNumberPlain)} of {WebUtility.HtmlEncode(totalRemindersPlain)}. Reminders stop automatically after {WebUtility.HtmlEncode(totalRemindersPlain)} messages, or you can opt out anytime on your Setup Checklist.</p>");

        var sms = TruncateSms($"{venuePlain}: Your setup is {progressPlain}% complete. Sign in at {setupUrlPlain} to continue.");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderReviewEmail(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens,
        bool isReminder)
    {
        var localePlain = GetToken(tokens, "Locale", "en-US");
        var dirPlain = string.Equals(GetToken(tokens, "Direction", "ltr"), "rtl", StringComparison.OrdinalIgnoreCase)
            ? "rtl"
            : "ltr";

        var defaultSubject = isReminder
            ? $"Reminder: Share your experience at {venuePlain}"
            : $"Share your experience at {venuePlain}";
        var defaultHeading = isReminder
            ? $"A quick reminder to share your review for {venuePlain}"
            : $"How was your event at {venuePlain}?";

        var subject = SanitizeHeader(GetToken(tokens, "Subject", defaultSubject));
        var headingPlain = GetToken(tokens, "Heading", defaultHeading);
        var greetingPlain = GetToken(tokens, "Greeting", "Hello,");
        var bodyPlain = GetToken(tokens, "BodyText", $"Thank you for celebrating with us at {venuePlain}.");
        var packageLinePlain = GetToken(tokens, "PackageLine", string.Empty);
        var ctaLabelPlain = GetToken(tokens, "CtaLabel", "Leave a Verified Review");
        var reviewUrlPlain = SanitizeHttpUrl(GetToken(tokens, "ReviewUrl", string.Empty));
        var expiryNotePlain = GetToken(tokens, "ExpiryNote", string.Empty);
        var reminderFooterPlain = isReminder ? GetToken(tokens, "ReminderFooterNote", string.Empty) : string.Empty;
        var optOutIntroPlain = GetToken(tokens, "OptOutIntro", "Prefer not to receive review requests from this venue?");
        var optOutLinkLabelPlain = GetToken(tokens, "OptOutLinkLabel", "Opt out of review requests");
        var optOutUrlPlain = SanitizeHttpUrl(GetToken(tokens, "OptOutUrl", string.Empty));

        var plainParts = new List<string>
        {
            greetingPlain,
            string.Empty,
            bodyPlain
        };
        if (!string.IsNullOrWhiteSpace(packageLinePlain))
        {
            plainParts.Add(packageLinePlain);
        }

        if (!string.IsNullOrWhiteSpace(reviewUrlPlain))
        {
            plainParts.Add(string.Empty);
            plainParts.Add($"{ctaLabelPlain}: {reviewUrlPlain}");
        }

        if (!string.IsNullOrWhiteSpace(expiryNotePlain))
        {
            plainParts.Add(expiryNotePlain);
        }

        if (!string.IsNullOrWhiteSpace(reminderFooterPlain))
        {
            plainParts.Add(reminderFooterPlain);
        }

        if (!string.IsNullOrWhiteSpace(optOutUrlPlain))
        {
            plainParts.Add(string.Empty);
            plainParts.Add($"{optOutIntroPlain} {optOutLinkLabelPlain}: {optOutUrlPlain}");
        }

        var plain = string.Join("\n", plainParts);

        var htmlBody = $"<p>{WebUtility.HtmlEncode(greetingPlain)}</p>" +
            $"<p>{WebUtility.HtmlEncode(bodyPlain)}</p>" +
            (string.IsNullOrWhiteSpace(packageLinePlain)
                ? string.Empty
                : $"<p>{WebUtility.HtmlEncode(packageLinePlain)}</p>") +
            (string.IsNullOrWhiteSpace(reviewUrlPlain)
                ? string.Empty
                : $"<p style=\"margin:20px 0;\"><a href=\"{WebUtility.HtmlEncode(reviewUrlPlain)}\" style=\"display:inline-block;padding:12px 20px;background:#093d2f;color:#ffffff;text-decoration:none;border-radius:6px;font-weight:600;\">{WebUtility.HtmlEncode(ctaLabelPlain)}</a></p>" +
                  $"<p style=\"font-size:13px;word-break:break-all;\">{WebUtility.HtmlEncode(reviewUrlPlain)}</p>") +
            (string.IsNullOrWhiteSpace(expiryNotePlain)
                ? string.Empty
                : $"<p style=\"font-size:13px;color:#4b5563;\">{WebUtility.HtmlEncode(expiryNotePlain)}</p>") +
            (string.IsNullOrWhiteSpace(reminderFooterPlain)
                ? string.Empty
                : $"<p style=\"font-size:13px;color:#4b5563;\">{WebUtility.HtmlEncode(reminderFooterPlain)}</p>") +
            (string.IsNullOrWhiteSpace(optOutUrlPlain)
                ? string.Empty
                : $"<p style=\"font-size:12px;color:#6b7280;margin-top:20px;\">{WebUtility.HtmlEncode(optOutIntroPlain)} <a href=\"{WebUtility.HtmlEncode(optOutUrlPlain)}\">{WebUtility.HtmlEncode(optOutLinkLabelPlain)}</a></p>");

        var html = $"<!DOCTYPE html><html lang=\"{WebUtility.HtmlEncode(localePlain)}\" dir=\"{dirPlain}\"><body style=\"font-family:sans-serif;color:#1f2421;line-height:1.55;\">" +
            $"<div style=\"max-width:600px;margin:0 auto;padding:24px;border:1px solid #e5e7eb;border-radius:8px;\">" +
            $"<h2 style=\"margin-top:0;\">{WebUtility.HtmlEncode(headingPlain)}</h2>" +
            $"{htmlBody}" +
            $"<hr style=\"border:none;border-top:1px solid #e5e7eb;margin:24px 0;\" />" +
            $"<p style=\"font-size:12px;color:#6b7280;\">{venueHtml}</p>" +
            $"</div></body></html>";

        var sms = TruncateSms($"{venuePlain}: {headingPlain}");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static RenderedNotificationTemplate RenderNewPendingReview(
        string venuePlain,
        string venueHtml,
        IReadOnlyDictionary<string, string> tokens)
    {
        var ratingPlain = GetToken(tokens, "Rating", "—");
        var authorPlain = GetToken(tokens, "AuthorDisplayName", "Verified Guest");
        var eventDatePlain = GetToken(tokens, "EventDate", string.Empty);
        var packagePlain = GetToken(tokens, "PackageName", string.Empty);
        var spamSummaryPlain = GetToken(tokens, "SpamSignalSummary", string.Empty);
        var isLowRating = string.Equals(GetToken(tokens, "NeedsLowRatingFollowUp", "false"), "true", StringComparison.OrdinalIgnoreCase);
        var queueUrlPlain = SanitizeHttpUrl(GetToken(tokens, "QueueUrl", string.Empty));

        var subject = isLowRating
            ? SanitizeHeader($"New Pending {ratingPlain}-Star Review (Follow-Up Suggested) — {venuePlain}")
            : SanitizeHeader($"New Pending {ratingPlain}-Star Review Ready for Moderation — {venuePlain}");

        const string followUpGuidance =
            "Service Follow-Up Suggested (2 stars or below): Consider reaching out kindly to understand the guest's experience and improve future events — without pressuring them to change or remove their review.";

        var plainParts = new List<string>
        {
            $"A new verified post-event review is waiting in your moderation queue for {venuePlain}.",
            string.Empty,
            $"Rating: {ratingPlain} / 5",
            $"Author: {authorPlain}"
        };
        if (!string.IsNullOrWhiteSpace(eventDatePlain))
        {
            plainParts.Add($"Event Date: {eventDatePlain}");
        }

        if (!string.IsNullOrWhiteSpace(packagePlain))
        {
            plainParts.Add($"Package: {packagePlain}");
        }

        if (!string.IsNullOrWhiteSpace(spamSummaryPlain))
        {
            plainParts.Add($"Spam Signals Flagged: {spamSummaryPlain}");
        }

        if (isLowRating)
        {
            plainParts.Add(string.Empty);
            plainParts.Add(followUpGuidance);
        }

        if (!string.IsNullOrWhiteSpace(queueUrlPlain))
        {
            plainParts.Add(string.Empty);
            plainParts.Add($"Review in Moderation Queue: {queueUrlPlain}");
        }

        plainParts.Add(string.Empty);
        plainParts.Add("Reminder: Customer words and star ratings are never editable. Approve or reject with an internal reason code.");

        var plain = string.Join("\n", plainParts);

        var htmlBody = $"<p>A new verified post-event review is waiting in your moderation queue for <strong>{venueHtml}</strong>.</p>" +
            $"<p><strong>Rating:</strong> {WebUtility.HtmlEncode(ratingPlain)} / 5 &middot; <strong>Author:</strong> {WebUtility.HtmlEncode(authorPlain)}" +
            (string.IsNullOrWhiteSpace(eventDatePlain) ? string.Empty : $" &middot; <strong>Event Date:</strong> {WebUtility.HtmlEncode(eventDatePlain)}") +
            (string.IsNullOrWhiteSpace(packagePlain) ? string.Empty : $" &middot; <strong>Package:</strong> {WebUtility.HtmlEncode(packagePlain)}") +
            "</p>" +
            (string.IsNullOrWhiteSpace(spamSummaryPlain)
                ? string.Empty
                : $"<p style=\"padding:10px 12px;background:#fef2f2;border:1px solid #fecaca;border-radius:6px;\"><strong>Spam Signals Flagged:</strong> {WebUtility.HtmlEncode(spamSummaryPlain)}</p>") +
            (isLowRating
                ? $"<p style=\"padding:10px 12px;background:#fffbeb;border:1px solid #fde68a;border-radius:6px;\">{WebUtility.HtmlEncode(followUpGuidance)}</p>"
                : string.Empty) +
            (string.IsNullOrWhiteSpace(queueUrlPlain)
                ? string.Empty
                : $"<p style=\"margin:18px 0;\"><a href=\"{WebUtility.HtmlEncode(queueUrlPlain)}\" style=\"display:inline-block;padding:10px 18px;background:#093d2f;color:#ffffff;text-decoration:none;border-radius:6px;font-weight:600;\">Open Moderation Queue</a></p>") +
            "<p style=\"font-size:12px;color:#6b7280;\">Customer words and star ratings are never editable. Approve or reject with an internal reason code.</p>";

        var html = BuildHtmlShell(venueHtml, "New Pending Review", htmlBody);
        var sms = TruncateSms($"{venuePlain}: New pending {ratingPlain}-star review ready in your moderation queue.");
        return new RenderedNotificationTemplate(subject, plain, html, sms);
    }

    private static string BuildHtmlShell(string venueHtml, string headingHtml, string bodyHtml) =>
        $"<!DOCTYPE html><html lang=\"en\"><body style=\"font-family:sans-serif;color:#1f2421;line-height:1.5;\">" +
        $"<div style=\"max-width:600px;margin:0 auto;padding:24px;border:1px solid #e5e7eb;border-radius:8px;\">" +
        $"<h2 style=\"margin-top:0;\">{headingHtml}</h2>" +
        $"{bodyHtml}" +
        $"<hr style=\"border:none;border-top:1px solid #e5e7eb;margin:24px 0;\" />" +
        $"<p style=\"font-size:12px;color:#6b7280;\">{venueHtml}</p>" +
        $"</div></body></html>";

    private static string GetToken(IReadOnlyDictionary<string, string> tokens, string key, string fallback) =>
        tokens.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : fallback;

    private static string SanitizeHttpUrl(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var trimmed = value.Trim();
        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
               && (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            ? trimmed
            : string.Empty;
    }

    private static string SanitizeHeader(string value)
    {
        var sanitized = value.Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Trim();
        return sanitized.Length <= 250 ? sanitized : sanitized[..250];
    }

    private static string TruncateSms(string value)
    {
        var cleaned = value.Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Trim();
        return cleaned.Length <= 320 ? cleaned : cleaned[..320];
    }
}
