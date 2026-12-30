using System.Globalization;
using System.Net.Mail;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Notifications;

public sealed partial class NotificationService : INotificationService
{
    private const string NotificationsJsonSection = "Notifications";

    private static readonly HashSet<string> SupportedEmailProviders = new(StringComparer.Ordinal)
    {
        EmailProviders.MailDev,
        EmailProviders.Acs,
        EmailProviders.Stub
    };

    private static readonly HashSet<string> SupportedSmsProviders = new(StringComparer.Ordinal)
    {
        SmsProviders.Stub,
        SmsProviders.Acs
    };

    private static readonly HashSet<string> SupportedTemplates = new(StringComparer.Ordinal)
    {
        NotificationTemplates.AccountActivation,
        NotificationTemplates.TourConfirmation,
        NotificationTemplates.ReservationUpdate,
        NotificationTemplates.PaymentReceipt,
        NotificationTemplates.TestNotification,
        NotificationTemplates.VendorInvite,
        NotificationTemplates.VendorProfileAwaitingApproval,
        NotificationTemplates.VendorBookingRequest,
        NotificationTemplates.VendorLegAccepted,
        NotificationTemplates.VendorLegDeclined,
        NotificationTemplates.VendorLegExpired,
        NotificationTemplates.VendorDocumentReminder,
        NotificationTemplates.FinalCountDeadlineReminder,
        NotificationTemplates.VendorMarketplaceApplication,
        NotificationTemplates.VenueMarketplaceInvite,
        NotificationTemplates.VendorConnectionDecision,
        NotificationTemplates.MfaVerificationCode,
        NotificationTemplates.SetupGoLiveRequested,
        NotificationTemplates.SetupGoLiveApproved,
        NotificationTemplates.SetupGoLiveChangesRequested,
        NotificationTemplates.SetupDoneForYouRequested,
        NotificationTemplates.SetupStallReminder,
        NotificationTemplates.ReviewRequest,
        NotificationTemplates.ReviewReminder,
        NotificationTemplates.NewPendingReview
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly INotificationProviderFactory _providerFactory;
    private readonly INotificationTemplateRenderer _templateRenderer;
    private readonly NotificationOptions _options;
    private readonly IDataProtector _protector;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NotificationService> _logger;

    public NotificationService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        INotificationProviderFactory providerFactory,
        INotificationTemplateRenderer templateRenderer,
        IOptions<NotificationOptions> options,
        IDataProtectionProvider dataProtectionProvider,
        TimeProvider timeProvider,
        ILogger<NotificationService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(providerFactory);
        ArgumentNullException.ThrowIfNull(templateRenderer);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(dataProtectionProvider);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _providerFactory = providerFactory;
        _templateRenderer = templateRenderer;
        _options = options.Value;
        _protector = dataProtectionProvider.CreateProtector(NotificationProviderFactory.SecretProtectorPurpose);
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<NotificationResult<NotificationConfigResponse>> GetConfigAsync(
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, asNoTracking: true, cancellationToken);
        if (tenant is null)
        {
            return NotificationResult.Fail<NotificationConfigResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var config = ParseNotificationConfig(tenant.ProviderConfigJson);
        return NotificationResult.Ok(MapConfig(tenant, config));
    }

    public async Task<NotificationResult<NotificationConfigResponse>> UpdateConfigAsync(
        UpdateNotificationConfigRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, asNoTracking: false, cancellationToken);
        if (tenant is null)
        {
            return NotificationResult.Fail<NotificationConfigResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var emailProvider = request.EmailProvider?.Trim() ?? string.Empty;
        if (!SupportedEmailProviders.Contains(emailProvider))
        {
            return NotificationResult.Fail<NotificationConfigResponse>(
                StatusCodes.Status400BadRequest,
                "EmailProvider must be MailDev, Acs, or Stub.");
        }

        var smsProvider = request.SmsProvider?.Trim() ?? string.Empty;
        if (!SupportedSmsProviders.Contains(smsProvider))
        {
            return NotificationResult.Fail<NotificationConfigResponse>(
                StatusCodes.Status400BadRequest,
                "SmsProvider must be Stub or Acs.");
        }

        var fromEmail = NormalizeOptional(request.FromEmail);
        var fromName = NormalizeOptional(request.FromName);
        var replyToEmail = NormalizeOptional(request.ReplyToEmail);
        var fromPhoneNumber = NormalizeOptional(request.FromPhoneNumber);

        if (fromEmail is not null && !IsValidEmail(fromEmail))
        {
            return NotificationResult.Fail<NotificationConfigResponse>(
                StatusCodes.Status400BadRequest,
                "FromEmail must be a valid email address.");
        }

        if (replyToEmail is not null && !IsValidEmail(replyToEmail))
        {
            return NotificationResult.Fail<NotificationConfigResponse>(
                StatusCodes.Status400BadRequest,
                "ReplyToEmail must be a valid email address.");
        }

        if (fromName is not null && fromName.Length > 150)
        {
            return NotificationResult.Fail<NotificationConfigResponse>(
                StatusCodes.Status400BadRequest,
                "FromName must be 150 characters or fewer.");
        }

        if (fromPhoneNumber is not null && !IsValidE164Phone(fromPhoneNumber))
        {
            return NotificationResult.Fail<NotificationConfigResponse>(
                StatusCodes.Status400BadRequest,
                "FromPhoneNumber must be a valid E.164 phone number (e.g. +14055550199).");
        }

        var existing = ParseNotificationConfig(tenant.ProviderConfigJson);
        var protectedAcsConnectionString = !string.IsNullOrWhiteSpace(request.AcsConnectionString)
            ? _protector.Protect(request.AcsConnectionString.Trim())
            : existing?.ProtectedAcsConnectionString;

        if (emailProvider == EmailProviders.Acs &&
            (string.IsNullOrWhiteSpace(fromEmail) || string.IsNullOrWhiteSpace(protectedAcsConnectionString)))
        {
            return NotificationResult.Fail<NotificationConfigResponse>(
                StatusCodes.Status400BadRequest,
                "ACS email provider requires a valid FromEmail and ACS connection string.");
        }

        if (smsProvider == SmsProviders.Acs &&
            (string.IsNullOrWhiteSpace(fromPhoneNumber) || string.IsNullOrWhiteSpace(protectedAcsConnectionString)))
        {
            return NotificationResult.Fail<NotificationConfigResponse>(
                StatusCodes.Status400BadRequest,
                "ACS SMS provider requires a valid E.164 FromPhoneNumber and ACS connection string.");
        }

        var updatedConfig = new TenantNotificationConfig(
            EmailProvider: emailProvider,
            SmsProvider: smsProvider,
            FromEmail: fromEmail,
            FromName: fromName,
            ReplyToEmail: replyToEmail,
            FromPhoneNumber: fromPhoneNumber,
            ProtectedAcsConnectionString: protectedAcsConnectionString);

        tenant.ProviderConfigJson = MergeNotificationConfigJson(tenant.ProviderConfigJson, updatedConfig);
        await dbContext.SaveChangesAsync(cancellationToken);

        LogNotificationConfigUpdated(_logger, emailProvider, smsProvider, tenant.Slug);

        return NotificationResult.Ok(MapConfig(tenant, updatedConfig));
    }

    public async Task<NotificationResult<NotificationDispatchResponse>> SendTemplatedEmailAsync(
        SendTemplatedEmailRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        Tenant? tenant;
        await using (var readContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await GetActiveTenantAsync(readContext, asNoTracking: true, cancellationToken);
        }

        if (tenant is null)
        {
            return NotificationResult.Fail<NotificationDispatchResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        return await SendTemplatedEmailForResolvedTenantAsync(tenant, request, cancellationToken);
    }

    public async Task<NotificationResult<NotificationDispatchResponse>> SendTemplatedEmailForTenantAsync(
        Guid tenantId,
        SendTemplatedEmailRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        Tenant? tenant;
        await using (var readContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await readContext.Tenants
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
        }

        if (tenant is null)
        {
            return NotificationResult.Fail<NotificationDispatchResponse>(
                StatusCodes.Status404NotFound,
                "Target venue tenant was not found.");
        }

        return await SendTemplatedEmailForResolvedTenantAsync(tenant, request, cancellationToken);
    }

    public async Task<NotificationResult<NotificationDispatchResponse>> SendPlatformEmailAsync(
        SendTemplatedEmailRequest request,
        Guid? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (tenantId.HasValue)
        {
            await using var readContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
            var tenant = await readContext.Tenants
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == tenantId.Value && t.IsActive, cancellationToken);
            if (tenant is not null)
            {
                return await SendTemplatedEmailForResolvedTenantAsync(tenant, request, cancellationToken);
            }
        }

        var toEmail = request.ToEmail?.Trim() ?? string.Empty;
        if (!IsValidEmail(toEmail))
        {
            return NotificationResult.Fail<NotificationDispatchResponse>(
                StatusCodes.Status400BadRequest,
                "ToEmail must be a valid email address.");
        }

        var templateType = request.TemplateType?.Trim() ?? string.Empty;
        if (!SupportedTemplates.Contains(templateType))
        {
            return NotificationResult.Fail<NotificationDispatchResponse>(
                StatusCodes.Status400BadRequest,
                "Unsupported notification template type.");
        }

        var platformName = string.IsNullOrWhiteSpace(_options.DefaultFromName)
            ? "ZeroCoolVenue"
            : _options.DefaultFromName.Trim();

        var rendered = _templateRenderer.Render(
            templateType,
            platformName,
            request.Tokens ?? new Dictionary<string, string>());

        var payload = new EmailMessagePayload(
            FromEmail: _options.DefaultFromEmail,
            FromName: platformName,
            ToEmail: toEmail,
            ToName: NormalizeOptional(request.ToName),
            ReplyToEmail: null,
            Subject: rendered.Subject,
            PlainTextBody: rendered.PlainTextBody,
            HtmlBody: rendered.HtmlBody);

        var providerName = _options.DefaultEmailProvider;
        ProviderDeliveryResult delivery;
        try
        {
            var provider = _providerFactory.CreateEmailProvider(null);
            providerName = provider.ProviderName;
            delivery = await provider.SendAsync(payload, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogNotificationDeliveryFailed(_logger, NotificationChannels.Email, providerName, templateType, "platform", ex);
            delivery = new ProviderDeliveryResult(
                ProviderName: providerName,
                Succeeded: false,
                ExternalMessageId: null,
                ErrorMessage: Truncate(ex.Message, 500));
        }

        return NotificationResult.Ok(new NotificationDispatchResponse(
            LogId: Guid.NewGuid(),
            Channel: NotificationChannels.Email,
            Provider: delivery.ProviderName,
            TemplateType: templateType,
            Recipient: Truncate(toEmail, 256),
            Status: delivery.Succeeded ? "Sent" : "Failed",
            ExternalMessageId: NormalizeOptional(TruncateNullable(delivery.ExternalMessageId, 200)),
            ErrorMessage: NormalizeOptional(TruncateNullable(delivery.ErrorMessage, 500)),
            CreatedAtUtc: _timeProvider.GetUtcNow()));
    }

    private async Task<NotificationResult<NotificationDispatchResponse>> SendTemplatedEmailForResolvedTenantAsync(
        Tenant tenant,
        SendTemplatedEmailRequest request,
        CancellationToken cancellationToken)
    {

        var toEmail = request.ToEmail?.Trim() ?? string.Empty;
        if (!IsValidEmail(toEmail))
        {
            return NotificationResult.Fail<NotificationDispatchResponse>(
                StatusCodes.Status400BadRequest,
                "ToEmail must be a valid email address.");
        }

        var templateType = request.TemplateType?.Trim() ?? string.Empty;
        if (!SupportedTemplates.Contains(templateType))
        {
            return NotificationResult.Fail<NotificationDispatchResponse>(
                StatusCodes.Status400BadRequest,
                "Unsupported notification template type.");
        }

        var config = ParseNotificationConfig(tenant.ProviderConfigJson);
        var rendered = _templateRenderer.Render(
            templateType,
            tenant.Name,
            request.Tokens ?? new Dictionary<string, string>());

        var fromEmail = config?.FromEmail ?? _options.DefaultFromEmail;
        var fromName = config?.FromName ?? tenant.Name;
        var replyToEmail = config?.ReplyToEmail ?? (IsValidEmail(tenant.ContactEmail) ? tenant.ContactEmail : null);

        var payload = new EmailMessagePayload(
            FromEmail: fromEmail,
            FromName: fromName,
            ToEmail: toEmail,
            ToName: NormalizeOptional(request.ToName),
            ReplyToEmail: replyToEmail,
            Subject: rendered.Subject,
            PlainTextBody: rendered.PlainTextBody,
            HtmlBody: rendered.HtmlBody);

        var providerName = string.IsNullOrWhiteSpace(config?.EmailProvider)
            ? _options.DefaultEmailProvider
            : config.EmailProvider.Trim();

        ProviderDeliveryResult delivery;
        try
        {
            var provider = _providerFactory.CreateEmailProvider(config);
            providerName = provider.ProviderName;
            delivery = await provider.SendAsync(payload, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogNotificationDeliveryFailed(_logger, NotificationChannels.Email, providerName, templateType, tenant.Slug, ex);
            delivery = new ProviderDeliveryResult(
                ProviderName: providerName,
                Succeeded: false,
                ExternalMessageId: null,
                ErrorMessage: Truncate(ex.Message, 500));
        }

        var log = new NotificationLog
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            Channel = NotificationChannels.Email,
            Provider = delivery.ProviderName,
            TemplateType = templateType,
            Recipient = Truncate(toEmail, 256),
            Subject = Truncate(rendered.Subject, 250),
            Status = delivery.Succeeded ? "Sent" : "Failed",
            ExternalMessageId = NormalizeOptional(TruncateNullable(delivery.ExternalMessageId, 200)),
            ErrorMessage = NormalizeOptional(TruncateNullable(delivery.ErrorMessage, 500)),
            CreatedAtUtc = _timeProvider.GetUtcNow()
        };

        await using var writeContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        writeContext.NotificationLogs.Add(log);
        await writeContext.SaveChangesAsync(cancellationToken);

        return NotificationResult.Ok(MapDispatch(log));
    }

    public async Task<NotificationResult<NotificationDispatchResponse>> SendTemplatedSmsAsync(
        SendTemplatedSmsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        Tenant? tenant;
        await using (var readContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await GetActiveTenantAsync(readContext, asNoTracking: true, cancellationToken);
        }

        if (tenant is null)
        {
            return NotificationResult.Fail<NotificationDispatchResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        return await SendTemplatedSmsInternalAsync(tenant, request, cancellationToken);
    }

    public async Task<NotificationResult<NotificationDispatchResponse>> SendPlatformSmsAsync(
        SendTemplatedSmsRequest request,
        Guid? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        Tenant? tenant = null;
        if (tenantId.HasValue)
        {
            await using var readContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
            tenant = await readContext.Tenants
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == tenantId.Value && t.IsActive, cancellationToken);
        }

        return await SendTemplatedSmsInternalAsync(tenant, request, cancellationToken);
    }

    private async Task<NotificationResult<NotificationDispatchResponse>> SendTemplatedSmsInternalAsync(
        Tenant? tenant,
        SendTemplatedSmsRequest request,
        CancellationToken cancellationToken)
    {
        var toPhone = request.ToPhoneNumber?.Trim() ?? string.Empty;
        if (!IsValidE164Phone(toPhone))
        {
            return NotificationResult.Fail<NotificationDispatchResponse>(
                StatusCodes.Status400BadRequest,
                "ToPhoneNumber must be a valid E.164 phone number (e.g. +14055550101).");
        }

        var templateType = request.TemplateType?.Trim() ?? string.Empty;
        if (!SupportedTemplates.Contains(templateType))
        {
            return NotificationResult.Fail<NotificationDispatchResponse>(
                StatusCodes.Status400BadRequest,
                "Unsupported notification template type.");
        }

        var config = tenant is not null ? ParseNotificationConfig(tenant.ProviderConfigJson) : null;
        var senderName = tenant is not null
            ? tenant.Name
            : (string.IsNullOrWhiteSpace(_options.DefaultFromName) ? "ZeroCoolVenue" : _options.DefaultFromName.Trim());
        var rendered = _templateRenderer.Render(
            templateType,
            senderName,
            request.Tokens ?? new Dictionary<string, string>());

        if (await IsPhoneOptedOutOfSmsAsync(toPhone, cancellationToken))
        {
            var suppressedAt = _timeProvider.GetUtcNow();
            if (tenant is not null)
            {
                var suppressedLog = new NotificationLog
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenant.Id,
                    Channel = NotificationChannels.Sms,
                    Provider = "OptOut",
                    TemplateType = templateType,
                    Recipient = Truncate(toPhone, 256),
                    Subject = Truncate(rendered.Subject, 250),
                    Status = "Suppressed",
                    ExternalMessageId = null,
                    ErrorMessage = "Recipient has opted out of SMS notifications.",
                    CreatedAtUtc = suppressedAt
                };

                await using var logContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                logContext.NotificationLogs.Add(suppressedLog);
                await logContext.SaveChangesAsync(cancellationToken);
                return NotificationResult.Ok(MapDispatch(suppressedLog));
            }

            return NotificationResult.Ok(new NotificationDispatchResponse(
                LogId: Guid.NewGuid(),
                Channel: NotificationChannels.Sms,
                Provider: "OptOut",
                TemplateType: templateType,
                Recipient: Truncate(toPhone, 256),
                Status: "Suppressed",
                ExternalMessageId: null,
                ErrorMessage: "Recipient has opted out of SMS notifications.",
                CreatedAtUtc: suppressedAt));
        }

        var fromPhone = config?.FromPhoneNumber ?? _options.DefaultFromPhoneNumber;
        var payload = new SmsMessagePayload(
            FromPhoneNumber: fromPhone,
            ToPhoneNumber: toPhone,
            Body: rendered.SmsBody);

        var providerName = string.IsNullOrWhiteSpace(config?.SmsProvider)
            ? _options.DefaultSmsProvider
            : config.SmsProvider.Trim();

        ProviderDeliveryResult delivery;
        try
        {
            var provider = _providerFactory.CreateSmsProvider(config);
            providerName = provider.ProviderName;
            delivery = await provider.SendAsync(payload, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogNotificationDeliveryFailed(_logger, NotificationChannels.Sms, providerName, templateType, tenant?.Slug ?? "platform", ex);
            delivery = new ProviderDeliveryResult(
                ProviderName: providerName,
                Succeeded: false,
                ExternalMessageId: null,
                ErrorMessage: Truncate(ex.Message, 500));
        }

        var now = _timeProvider.GetUtcNow();
        if (tenant is not null)
        {
            var log = new NotificationLog
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                Channel = NotificationChannels.Sms,
                Provider = delivery.ProviderName,
                TemplateType = templateType,
                Recipient = Truncate(toPhone, 256),
                Subject = Truncate(rendered.Subject, 250),
                Status = delivery.Succeeded ? "Sent" : "Failed",
                ExternalMessageId = NormalizeOptional(TruncateNullable(delivery.ExternalMessageId, 200)),
                ErrorMessage = NormalizeOptional(TruncateNullable(delivery.ErrorMessage, 500)),
                CreatedAtUtc = now
            };

            await using var writeContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
            writeContext.NotificationLogs.Add(log);
            await writeContext.SaveChangesAsync(cancellationToken);

            return NotificationResult.Ok(MapDispatch(log));
        }

        return NotificationResult.Ok(new NotificationDispatchResponse(
            LogId: Guid.NewGuid(),
            Channel: NotificationChannels.Sms,
            Provider: delivery.ProviderName,
            TemplateType: templateType,
            Recipient: Truncate(toPhone, 256),
            Status: delivery.Succeeded ? "Sent" : "Failed",
            ExternalMessageId: NormalizeOptional(TruncateNullable(delivery.ExternalMessageId, 200)),
            ErrorMessage: NormalizeOptional(TruncateNullable(delivery.ErrorMessage, 500)),
            CreatedAtUtc: now));
    }

    private async Task<bool> IsPhoneOptedOutOfSmsAsync(
        string targetE164Phone,
        CancellationToken cancellationToken)
    {
        var normalizedTarget = NormalizePhoneForComparison(targetE164Phone);
        if (normalizedTarget is null)
        {
            return false;
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var optedOutNumbers = await dbContext.Users
            .AsNoTracking()
            .Where(u => u.SmsOptOut && (u.PhoneNumber != null || u.MfaPhoneNumber != null))
            .Select(u => new { u.PhoneNumber, u.MfaPhoneNumber })
            .ToListAsync(cancellationToken);

        foreach (var entry in optedOutNumbers)
        {
            if (string.Equals(NormalizePhoneForComparison(entry.MfaPhoneNumber), normalizedTarget, StringComparison.Ordinal)
                || string.Equals(NormalizePhoneForComparison(entry.PhoneNumber), normalizedTarget, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    internal static string? NormalizePhoneForComparison(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        var digits = new string(trimmed.Where(char.IsDigit).ToArray());
        if (digits.Length == 0)
        {
            return null;
        }

        if (trimmed.StartsWith('+'))
        {
            return "+" + digits;
        }

        if (digits.Length == 10)
        {
            return "+1" + digits;
        }

        if (digits.Length == 11 && digits.StartsWith('1'))
        {
            return "+" + digits;
        }

        return "+" + digits;
    }

    public Task<NotificationResult<NotificationDispatchResponse>> SendTestNotificationAsync(
        SendTestNotificationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var channel = request.Channel?.Trim() ?? string.Empty;
        var templateType = string.IsNullOrWhiteSpace(request.TemplateType)
            ? NotificationTemplates.TestNotification
            : request.TemplateType.Trim();

        var tokens = new Dictionary<string, string>
        {
            ["SentAtUtc"] = _timeProvider.GetUtcNow().ToString("u", CultureInfo.InvariantCulture),
            ["GuestName"] = "Venue Admin Test",
            ["TourDateTime"] = "Saturday at 2:00 PM",
            ["EventDate"] = "October 18, 2026",
            ["ReservationStatus"] = "DateHeld",
            ["AmountDisplay"] = "$500.00",
            ["PaymentReference"] = "TEST-REF-001"
        };

        if (string.Equals(channel, NotificationChannels.Email, StringComparison.Ordinal))
        {
            return SendTemplatedEmailAsync(
                new SendTemplatedEmailRequest(request.Recipient, templateType, tokens),
                cancellationToken);
        }

        if (string.Equals(channel, NotificationChannels.Sms, StringComparison.Ordinal))
        {
            return SendTemplatedSmsAsync(
                new SendTemplatedSmsRequest(request.Recipient, templateType, tokens),
                cancellationToken);
        }

        return Task.FromResult(NotificationResult.Fail<NotificationDispatchResponse>(
            StatusCodes.Status400BadRequest,
            "Channel must be Email or Sms."));
    }

    public async Task<NotificationResult<IReadOnlyList<NotificationLogResponse>>> GetRecentLogsAsync(
        int take = 25,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.TenantId.HasValue)
        {
            return NotificationResult.Fail<IReadOnlyList<NotificationLogResponse>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not resolved.");
        }

        var clampedTake = Math.Clamp(take, 1, 100);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        List<NotificationLog> entities;
        if (dbContext.Database.IsNpgsql())
        {
            entities = await dbContext.NotificationLogs
                .AsNoTracking()
                .OrderByDescending(l => l.CreatedAtUtc)
                .Take(clampedTake)
                .ToListAsync(cancellationToken);
        }
        else
        {
            var allLogs = await dbContext.NotificationLogs
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            entities = allLogs
                .OrderByDescending(l => l.CreatedAtUtc)
                .Take(clampedTake)
                .ToList();
        }

        IReadOnlyList<NotificationLogResponse> items = entities
            .Select(l => new NotificationLogResponse(
                Id: l.Id,
                Channel: l.Channel,
                Provider: l.Provider,
                TemplateType: l.TemplateType,
                Recipient: l.Recipient,
                Subject: l.Subject,
                Status: l.Status,
                ExternalMessageId: l.ExternalMessageId,
                ErrorMessage: l.ErrorMessage,
                CreatedAtUtc: l.CreatedAtUtc))
            .ToList();

        return NotificationResult.Ok(items);
    }

    private async Task<Tenant?> GetActiveTenantAsync(
        AppDbContext dbContext,
        bool asNoTracking,
        CancellationToken cancellationToken)
    {
        if (!_tenantContext.TenantId.HasValue)
        {
            return null;
        }

        var tenantId = _tenantContext.TenantId.Value;
        var query = asNoTracking
            ? dbContext.Tenants.AsNoTracking()
            : dbContext.Tenants;

        return await query.SingleOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
    }

    private NotificationConfigResponse MapConfig(Tenant tenant, TenantNotificationConfig? config)
    {
        if (config is null)
        {
            return new NotificationConfigResponse(
                EmailProvider: _options.DefaultEmailProvider,
                SmsProvider: _options.DefaultSmsProvider,
                FromEmail: _options.DefaultFromEmail,
                FromName: tenant.Name,
                ReplyToEmail: NormalizeOptional(tenant.ContactEmail),
                FromPhoneNumber: _options.DefaultFromPhoneNumber,
                HasAcsConnectionString: false,
                MailDevWebUiUrl: _options.MailDevWebUiUrl);
        }

        return new NotificationConfigResponse(
            EmailProvider: string.IsNullOrWhiteSpace(config.EmailProvider)
                ? _options.DefaultEmailProvider
                : config.EmailProvider,
            SmsProvider: string.IsNullOrWhiteSpace(config.SmsProvider)
                ? _options.DefaultSmsProvider
                : config.SmsProvider,
            FromEmail: config.FromEmail ?? _options.DefaultFromEmail,
            FromName: config.FromName ?? tenant.Name,
            ReplyToEmail: config.ReplyToEmail ?? NormalizeOptional(tenant.ContactEmail),
            FromPhoneNumber: config.FromPhoneNumber ?? _options.DefaultFromPhoneNumber,
            HasAcsConnectionString: !string.IsNullOrWhiteSpace(config.ProtectedAcsConnectionString),
            MailDevWebUiUrl: _options.MailDevWebUiUrl);
    }

    private static NotificationDispatchResponse MapDispatch(NotificationLog log) =>
        new(
            LogId: log.Id,
            Channel: log.Channel,
            Provider: log.Provider,
            TemplateType: log.TemplateType,
            Recipient: log.Recipient,
            Status: log.Status,
            ExternalMessageId: log.ExternalMessageId,
            ErrorMessage: log.ErrorMessage,
            CreatedAtUtc: log.CreatedAtUtc);

    private static TenantNotificationConfig? ParseNotificationConfig(string? providerConfigJson)
    {
        if (string.IsNullOrWhiteSpace(providerConfigJson))
        {
            return null;
        }

        try
        {
            var root = JsonNode.Parse(providerConfigJson) as JsonObject;
            var node = root?[NotificationsJsonSection];
            return node?.Deserialize<TenantNotificationConfig>();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string MergeNotificationConfigJson(string? existingJson, TenantNotificationConfig config)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(string.IsNullOrWhiteSpace(existingJson) ? "{}" : existingJson) as JsonObject
                ?? new JsonObject();
        }
        catch (JsonException)
        {
            root = new JsonObject();
        }

        root[NotificationsJsonSection] = JsonSerializer.SerializeToNode(config);
        return root.ToJsonString();
    }

    private static bool IsValidEmail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (trimmed.Length > 254 ||
            trimmed.Contains('\r', StringComparison.Ordinal) ||
            trimmed.Contains('\n', StringComparison.Ordinal))
        {
            return false;
        }

        return MailAddress.TryCreate(trimmed, out var parsed) &&
               string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsValidE164Phone(string? value) =>
        !string.IsNullOrWhiteSpace(value) && E164PhonePattern().IsMatch(value.Trim());

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private static string? TruncateNullable(string? value, int maxLength) =>
        value is null ? null : Truncate(value, maxLength);

    [GeneratedRegex(@"^\+[1-9]\d{7,14}$", RegexOptions.CultureInvariant)]
    private static partial Regex E164PhonePattern();

    [LoggerMessage(Level = LogLevel.Information, Message = "Updated notification providers (Email={EmailProvider}, Sms={SmsProvider}) for tenant {TenantSlug}")]
    private static partial void LogNotificationConfigUpdated(ILogger logger, string emailProvider, string smsProvider, string tenantSlug);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to send {Channel} notification via {Provider} (Template={TemplateType}) for tenant {TenantSlug}")]
    private static partial void LogNotificationDeliveryFailed(ILogger logger, string channel, string provider, string templateType, string tenantSlug, Exception exception);
}
