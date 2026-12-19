using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Notifications;

namespace ZeroCoolVenue.Tests.Features.Notifications;

public sealed class VenueAdminNotificationsTests : TestContext
{
    [Fact]
    public void VenueAdminNotifications_WhenConfigAndLogsReturned_RendersProviderBadgesMailDevHintAndLogs()
    {
        // Arrange
        var notificationService = Substitute.For<INotificationService>();

        var config = new NotificationConfigResponse(
            EmailProvider: EmailProviders.MailDev,
            SmsProvider: SmsProviders.Stub,
            FromEmail: "events@oasisgrandhall.com",
            FromName: "Oasis Grand Hall",
            ReplyToEmail: "concierge@oasisgrandhall.com",
            FromPhoneNumber: "+14055550199",
            HasAcsConnectionString: false,
            MailDevWebUiUrl: "http://localhost:1080");

        IReadOnlyList<NotificationLogResponse> logs =
        [
            new NotificationLogResponse(
                Id: Guid.NewGuid(),
                Channel: NotificationChannels.Email,
                Provider: EmailProviders.MailDev,
                TemplateType: NotificationTemplates.TourConfirmation,
                Recipient: "guest@example.com",
                Subject: "Your Private Tour at Oasis Grand Hall",
                Status: "Sent",
                ExternalMessageId: "maildev-001",
                ErrorMessage: null,
                CreatedAtUtc: new DateTimeOffset(2026, 3, 1, 15, 0, 0, TimeSpan.Zero)),
            new NotificationLogResponse(
                Id: Guid.NewGuid(),
                Channel: NotificationChannels.Sms,
                Provider: SmsProviders.Stub,
                TemplateType: NotificationTemplates.PaymentReceipt,
                Recipient: "+14055550101",
                Subject: "Payment Receipt",
                Status: "Failed",
                ExternalMessageId: null,
                ErrorMessage: "Simulated delivery error",
                CreatedAtUtc: new DateTimeOffset(2026, 3, 1, 14, 0, 0, TimeSpan.Zero))
        ];

        notificationService.GetConfigAsync(Arg.Any<CancellationToken>())
            .Returns(NotificationResult.Ok(config));
        notificationService.GetRecentLogsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(NotificationResult.Ok(logs));

        Services.AddSingleton(notificationService);

        // Act
        var cut = RenderComponent<VenueAdminNotifications>();

        // Assert
        cut.Markup.Should().Contain(EmailProviders.MailDev);
        cut.Markup.Should().Contain(SmsProviders.Stub);
        cut.Markup.Should().Contain("http://localhost:1080");
        cut.Markup.Should().Contain("guest@example.com");
        cut.Markup.Should().Contain("+14055550101");
        cut.Markup.Should().Contain("Sent");
        cut.Markup.Should().Contain("Failed");
        cut.Find(".eyebrow").TextContent.Should().Contain("Venue Administration");
        cut.Find("[data-testid='venue-admin-notifications-hero']").Should().NotBeNull();
        cut.Find("[data-testid='venue-admin-nav']").QuerySelectorAll("a").Should().HaveCount(10);
        cut.FindAll("button.btn-luxury[type='submit']")
            .Select(b => b.TextContent.Trim())
            .Should()
            .Contain(["Save Notification Settings", "Send Test Notification"]);
    }
}
