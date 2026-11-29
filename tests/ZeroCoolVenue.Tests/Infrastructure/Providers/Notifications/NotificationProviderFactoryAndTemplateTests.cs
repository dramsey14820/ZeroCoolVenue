using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;

namespace ZeroCoolVenue.Tests.Infrastructure.Providers.Notifications;

public sealed class NotificationProviderFactoryAndTemplateTests
{
    private const string SampleAcsConnectionString =
        "endpoint=https://zerocool-test.communication.azure.com/;accesskey=dGVzdC1hY2Nlc3Mta2V5LWJhc2U2NA==";

    private static (NotificationProviderFactory Factory, IDataProtector Protector) CreateFactory(
        string defaultEmailProvider = EmailProviders.MailDev,
        string defaultSmsProvider = SmsProviders.Stub)
    {
        var options = Options.Create(new NotificationOptions
        {
            DefaultEmailProvider = defaultEmailProvider,
            DefaultSmsProvider = defaultSmsProvider,
            SmtpHost = "localhost",
            SmtpPort = 1025,
            MailDevWebUiUrl = "http://localhost:1080",
            DefaultFromEmail = "noreply@zerocoolvenue.local",
            DefaultFromName = "ZeroCoolVenue",
            DefaultFromPhoneNumber = "+15550000000"
        });

        var dataProtection = new EphemeralDataProtectionProvider();
        var protector = dataProtection.CreateProtector(NotificationProviderFactory.SecretProtectorPurpose);
        var factory = new NotificationProviderFactory(options, dataProtection, NullLoggerFactory.Instance);
        return (factory, protector);
    }

    [Fact]
    public void CreateEmailProvider_WithMailDevAcsAndStub_ResolvesExpectedProviders()
    {
        // Arrange
        var (factory, protector) = CreateFactory();
        var protectedConn = protector.Protect(SampleAcsConnectionString);

        // Act
        var defaultProvider = factory.CreateEmailProvider(null);
        var mailDevProvider = factory.CreateEmailProvider(new TenantNotificationConfig(EmailProviders.MailDev, SmsProviders.Stub));
        var stubProvider = factory.CreateEmailProvider(new TenantNotificationConfig(EmailProviders.Stub, SmsProviders.Stub));
        var acsProvider = factory.CreateEmailProvider(new TenantNotificationConfig(
            EmailProvider: EmailProviders.Acs,
            SmsProvider: SmsProviders.Stub,
            FromEmail: "events@oasisgrandhall.com",
            ProtectedAcsConnectionString: protectedConn));

        // Assert
        defaultProvider.Should().BeOfType<MailDevSmtpEmailProvider>();
        defaultProvider.ProviderName.Should().Be(EmailProviders.MailDev);
        mailDevProvider.Should().BeOfType<MailDevSmtpEmailProvider>();
        stubProvider.Should().BeOfType<StubEmailProvider>();
        stubProvider.ProviderName.Should().Be(EmailProviders.Stub);
        acsProvider.Should().BeOfType<AcsEmailProvider>();
        acsProvider.ProviderName.Should().Be(EmailProviders.Acs);
    }

    [Fact]
    public void CreateSmsProvider_WithStubAndAcs_ResolvesExpectedProviders()
    {
        // Arrange
        var (factory, protector) = CreateFactory();
        var protectedConn = protector.Protect(SampleAcsConnectionString);

        // Act
        var defaultProvider = factory.CreateSmsProvider(null);
        var stubProvider = factory.CreateSmsProvider(new TenantNotificationConfig(EmailProviders.MailDev, SmsProviders.Stub));
        var acsProvider = factory.CreateSmsProvider(new TenantNotificationConfig(
            EmailProvider: EmailProviders.MailDev,
            SmsProvider: SmsProviders.Acs,
            FromPhoneNumber: "+14055550199",
            ProtectedAcsConnectionString: protectedConn));

        // Assert
        defaultProvider.Should().BeOfType<StubSmsProvider>();
        defaultProvider.ProviderName.Should().Be(SmsProviders.Stub);
        stubProvider.Should().BeOfType<StubSmsProvider>();
        acsProvider.Should().BeOfType<AcsSmsProvider>();
        acsProvider.ProviderName.Should().Be(SmsProviders.Acs);
    }

    [Fact]
    public void CreateProviders_WhenAcsLacksCredentials_ThrowsInvalidOperationException()
    {
        // Arrange
        var (factory, _) = CreateFactory();
        var missingEmailCreds = new TenantNotificationConfig(EmailProviders.Acs, SmsProviders.Stub);
        var missingSmsCreds = new TenantNotificationConfig(EmailProviders.Stub, SmsProviders.Acs);

        // Act
        var emailAct = () => factory.CreateEmailProvider(missingEmailCreds);
        var smsAct = () => factory.CreateSmsProvider(missingSmsCreds);

        // Assert
        emailAct.Should().Throw<InvalidOperationException>();
        smsAct.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Render_TourConfirmationWithHtmlInjectionToken_HtmlEncodesTokensAndStripsSubjectNewlines()
    {
        // Arrange
        var renderer = new NotificationTemplateRenderer();
        var tokens = new Dictionary<string, string>
        {
            ["GuestName"] = "<script>alert(1)</script>",
            ["TourDateTime"] = "Saturday, May 16 at 2:00 PM"
        };

        // Act
        var rendered = renderer.Render(
            NotificationTemplates.TourConfirmation,
            "Oasis Grand Hall\r\nInjected",
            tokens);

        // Assert
        rendered.Subject.Should().NotContain("\r").And.NotContain("\n");
        rendered.Subject.Should().Contain("Oasis Grand Hall");
        rendered.HtmlBody.Should().NotContain("<script>alert(1)</script>");
        rendered.HtmlBody.Should().Contain("&lt;script&gt;alert(1)&lt;/script&gt;");
        rendered.HtmlBody.Should().Contain("Oasis Grand Hall");
        rendered.PlainTextBody.Should().Contain("Saturday, May 16 at 2:00 PM");
        rendered.SmsBody.Should().NotBeNullOrWhiteSpace();
    }
}
