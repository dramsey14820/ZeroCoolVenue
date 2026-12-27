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
