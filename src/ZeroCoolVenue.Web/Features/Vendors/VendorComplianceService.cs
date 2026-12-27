using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Vendors;

public sealed partial class VendorComplianceService : IVendorComplianceService
{
    public const string LegalComplianceDisclaimer =
        "Notice: Document and license tracking supports venue policy administration only and does not certify legal or insurance compliance. Venue staff perform human verification; have policies reviewed by your attorney and insurer before launch.";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly INotificationService _notificationService;
    private readonly IVenueRequirementRuleService _requirementRuleService;
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly IWebHostEnvironment _environment;
    private readonly VendorMarketplacePolicyOptions _policyDefaults;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<VendorComplianceService> _logger;
    private readonly IVenueMembershipService? _membershipService;

    public VendorComplianceService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        INotificationService notificationService,
        IVenueRequirementRuleService requirementRuleService,
        IServiceScopeFactory serviceScopeFactory,
        IWebHostEnvironment environment,
        IOptions<VendorMarketplacePolicyOptions> policyOptions,
        TimeProvider timeProvider,
        ILogger<VendorComplianceService> logger,
        IVenueMembershipService? membershipService = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(requirementRuleService);
        ArgumentNullException.ThrowIfNull(serviceScopeFactory);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _notificationService = notificationService;
        _requirementRuleService = requirementRuleService;
        _serviceScopeFactory = serviceScopeFactory;
        _environment = environment;
        _policyDefaults = policyOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
        _membershipService = membershipService;
    }

    public async Task<VendorResult<VendorComplianceOverviewDto>> GetMyComplianceOverviewAsync(
        CancellationToken cancellationToken = default)
    {
        var vendorUserId = ResolveAuthenticatedVendorUserId();
        if (!vendorUserId.HasValue)
        {
            return VendorResult.Fail<VendorComplianceOverviewDto>(
                StatusCodes.Status403Forbidden,
                "Vendor authentication is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (!await HasActiveTenantAsync(dbContext, cancellationToken))
        {
            return VendorResult.Fail<VendorComplianceOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var myVendor = await dbContext.VenueVendors
            .AsNoTracking()
            .Include(v => v.VendorAccount)
            .FirstOrDefaultAsync(
                v => v.VendorAccount != null
                     && v.VendorAccount.UserId == vendorUserId.Value
                     && v.ApprovalStatus != VenueVendorApprovalStatuses.Removed,
                cancellationToken);

        if (myVendor is null)
        {
            return VendorResult.Fail<VendorComplianceOverviewDto>(
                StatusCodes.Status404NotFound,
                "Vendor profile not found for this venue.");
        }

        return await LoadOverviewForVendorAsync(dbContext, myVendor.Id, cancellationToken);
    }

    public async Task<VendorResult<VendorComplianceOverviewDto>> GetAdminComplianceOverviewAsync(
        Guid? venueVendorId = null,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (!await HasActiveTenantAsync(dbContext, cancellationToken))
        {
            return VendorResult.Fail<VendorComplianceOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        return await LoadOverviewForVendorAsync(dbContext, venueVendorId, cancellationToken);
    }

    public async Task<VendorResult<VendorDocumentDto>> UploadMyDocumentAsync(
        UploadVendorDocumentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var vendorUserId = ResolveAuthenticatedVendorUserId();
        if (!vendorUserId.HasValue)
        {
            return VendorResult.Fail<VendorDocumentDto>(
                StatusCodes.Status403Forbidden,
                "Vendor authentication is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<VendorDocumentDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var myVendor = await dbContext.VenueVendors
            .AsNoTracking()
            .Include(v => v.VendorAccount)
            .FirstOrDefaultAsync(
                v => v.VendorAccount != null
                     && v.VendorAccount.UserId == vendorUserId.Value
                     && v.ApprovalStatus != VenueVendorApprovalStatuses.Removed,
                cancellationToken);

        if (myVendor is null)
        {
            return VendorResult.Fail<VendorDocumentDto>(
                StatusCodes.Status404NotFound,
                "Vendor profile not found for this venue.");
        }

        return await SaveDocumentInternalAsync(dbContext, tenant.Id, myVendor, request, vendorUserId, cancellationToken);
    }

    public async Task<VendorResult<VendorDocumentDto>> UploadDocumentAsAdminAsync(
        Guid venueVendorId,
        UploadVendorDocumentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<VendorDocumentDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var vendor = await dbContext.VenueVendors
            .AsNoTracking()
            .Include(v => v.VendorAccount)
            .FirstOrDefaultAsync(v => v.Id == venueVendorId, cancellationToken);

        if (vendor is null)
        {
            return VendorResult.Fail<VendorDocumentDto>(
                StatusCodes.Status404NotFound,
                "Vendor not found for this venue.");
        }

        return await SaveDocumentInternalAsync(dbContext, tenant.Id, vendor, request, _currentUserService.UserId, cancellationToken);
    }

    public async Task<VendorResult<DownloadedComplianceDocument>> DownloadDocumentAsync(
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUserService.IsAuthenticated)
        {
            return VendorResult.Fail<DownloadedComplianceDocument>(
                StatusCodes.Status401Unauthorized,
                "Authentication is required to download compliance documents.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (!await HasActiveTenantAsync(dbContext, cancellationToken))
        {
            return VendorResult.Fail<DownloadedComplianceDocument>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var doc = await dbContext.VendorDocuments
            .AsNoTracking()
            .Include(d => d.VenueVendor)
            .ThenInclude(v => v!.VendorAccount)
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken);

        if (doc is null)
        {
            return VendorResult.Fail<DownloadedComplianceDocument>(
                StatusCodes.Status404NotFound,
                "Compliance document not found.");
        }

        var isPlatformAdmin = _currentUserService.IsAdministrator;
        var isAuthorizedVenueMember = false;
        if (!isPlatformAdmin && _tenantContext.TenantId.HasValue && _currentUserService.UserId.HasValue)
        {
            if (_membershipService is not null)
            {
                isAuthorizedVenueMember = await _membershipService.HasAccessAsync(
                    _currentUserService.UserId.Value,
                    _tenantContext.TenantId.Value,
                    VenueMembershipRoles.ReadOnly,
                    cancellationToken);
            }
            else
            {
                isAuthorizedVenueMember = _currentUserService.IsInRole(AppRoles.VenueAdmin)
                    && _currentUserService.TenantId.HasValue
                    && _currentUserService.TenantId == _tenantContext.TenantId;
            }
        }

        if (!isPlatformAdmin && !isAuthorizedVenueMember)
        {
            var isOwningVendor = _currentUserService.IsInRole(AppRoles.Vendor)
                && !_currentUserService.TenantId.HasValue
                && _currentUserService.UserId.HasValue
                && doc.VenueVendor?.VendorAccount?.UserId == _currentUserService.UserId.Value;

            if (!isOwningVendor)
            {
                return VendorResult.Fail<DownloadedComplianceDocument>(
                    StatusCodes.Status403Forbidden,
                    "You do not have permission to access this compliance document.");
            }
        }

        var fullPath = ResolveSafePrivatePath(doc.StorageKey);
        if (fullPath is null || !File.Exists(fullPath))
        {
            return VendorResult.Fail<DownloadedComplianceDocument>(
                StatusCodes.Status404NotFound,
                "Stored compliance document file was not found.");
        }

        var bytes = await File.ReadAllBytesAsync(fullPath, cancellationToken);
        return VendorResult.Ok(new DownloadedComplianceDocument(bytes, doc.ContentType, doc.OriginalFileName));
    }

    public async Task<VendorResult<VendorDocumentDto>> VerifyDocumentAsAdminAsync(
        Guid documentId,
        VerifyVendorDocumentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Approve
            && (!request.DocumentReadable
                || !request.BusinessOrPersonMatches
                || !request.CoverageOrLicenseTypeMatches
                || !request.ExpiryDateConfirmed))
        {
            return VendorResult.Fail<VendorDocumentDto>(
                StatusCodes.Status400BadRequest,
                "All human verification checklist items must be confirmed before approving a compliance document.");
        }

        if (!request.Approve
            && (string.IsNullOrWhiteSpace(request.RejectionReason) || request.RejectionReason.Trim().Length < 3))
        {
            return VendorResult.Fail<VendorDocumentDto>(
                StatusCodes.Status400BadRequest,
                "A rejection reason (at least 3 characters) is required when rejecting a compliance document.");
        }

        VendorDocumentDto dto;
        List<Guid> affectedReservationIds;

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            if (!await HasActiveTenantAsync(dbContext, cancellationToken))
            {
                return VendorResult.Fail<VendorDocumentDto>(
                    StatusCodes.Status404NotFound,
                    "Active venue tenant was not found.");
            }

            var doc = await dbContext.VendorDocuments
                .Include(d => d.VenueVendor)
                .ThenInclude(v => v!.VendorAccount)
                .Include(d => d.VendorRosterPerson)
                .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken);

            if (doc is null)
            {
                return VendorResult.Fail<VendorDocumentDto>(
                    StatusCodes.Status404NotFound,
                    "Compliance document not found for this venue.");
            }

            var now = _timeProvider.GetUtcNow();
            var checklist = new VendorDocumentVerificationChecklistDto(
                request.DocumentReadable,
                request.BusinessOrPersonMatches,
                request.CoverageOrLicenseTypeMatches,
                request.ExpiryDateConfirmed,
                NormalizeOptional(request.Notes, 500));

            doc.VerificationChecklistJson = JsonSerializer.Serialize(checklist);
            doc.VerificationStatus = request.Approve
                ? VendorDocumentStatuses.Verified
                : VendorDocumentStatuses.Rejected;
            doc.RejectionReason = request.Approve ? null : NormalizeOptional(request.RejectionReason, 500);
            doc.VerifiedByUserId = _currentUserService.UserId;
            doc.VerifiedAtUtc = now;

            if (request.Approve && doc.VendorRosterPerson is not null)
            {
                doc.VendorRosterPerson.VerificationStatus = VendorDocumentStatuses.Verified;
                doc.VendorRosterPerson.VerifiedByUserId = _currentUserService.UserId;
                doc.VendorRosterPerson.VerifiedAtUtc = now;
                if (doc.ExpiresOn.HasValue && !doc.VendorRosterPerson.LicenseExpiresOn.HasValue)
                {
                    doc.VendorRosterPerson.LicenseExpiresOn = doc.ExpiresOn;
                }

                doc.VendorRosterPerson.UpdatedAtUtc = now;
            }

            await dbContext.SaveChangesAsync(cancellationToken);

            affectedReservationIds = await dbContext.ReservationVendorLegs
                .AsNoTracking()
                .Where(l => l.VenueVendorId == doc.VenueVendorId
                            && (l.LegStatus == VendorLegStatuses.PendingVendorConfirmation || l.LegStatus == VendorLegStatuses.Confirmed))
                .Select(l => l.ReservationId)
                .Distinct()
                .ToListAsync(cancellationToken);

            dto = MapDocument(doc);
        }

        foreach (var reservationId in affectedReservationIds)
        {
            await _requirementRuleService.EvaluateReservationAsync(reservationId, persistStatus: true, cancellationToken);
        }

        return VendorResult.Ok(dto);
    }

    public async Task<VendorResult<VendorRosterPersonDto>> AddMyRosterPersonAsync(
        UpsertVendorRosterPersonRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var vendorUserId = ResolveAuthenticatedVendorUserId();
        if (!vendorUserId.HasValue)
        {
            return VendorResult.Fail<VendorRosterPersonDto>(
                StatusCodes.Status403Forbidden,
                "Vendor authentication is required.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<VendorRosterPersonDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var myVendor = await dbContext.VenueVendors
            .AsNoTracking()
            .Include(v => v.VendorAccount)
            .FirstOrDefaultAsync(
                v => v.VendorAccount != null
                     && v.VendorAccount.UserId == vendorUserId.Value
                     && v.ApprovalStatus != VenueVendorApprovalStatuses.Removed,
                cancellationToken);

        if (myVendor is null)
        {
            return VendorResult.Fail<VendorRosterPersonDto>(
                StatusCodes.Status404NotFound,
                "Vendor profile not found for this venue.");
        }

        return await AddRosterPersonInternalAsync(dbContext, tenant.Id, myVendor, request, cancellationToken);
    }

    public async Task<VendorResult<VendorRosterPersonDto>> AddRosterPersonAsAdminAsync(
        Guid venueVendorId,
        UpsertVendorRosterPersonRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<VendorRosterPersonDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var vendor = await dbContext.VenueVendors
            .AsNoTracking()
            .Include(v => v.VendorAccount)
            .FirstOrDefaultAsync(v => v.Id == venueVendorId, cancellationToken);

        if (vendor is null)
        {
            return VendorResult.Fail<VendorRosterPersonDto>(
                StatusCodes.Status404NotFound,
                "Vendor not found for this venue.");
        }

        return await AddRosterPersonInternalAsync(dbContext, tenant.Id, vendor, request, cancellationToken);
    }

    public async Task<VendorResult<VendorRosterPersonDto>> VerifyRosterPersonAsAdminAsync(
        Guid venueVendorId,
        Guid personId,
        VerifyRosterPersonRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (!await HasActiveTenantAsync(dbContext, cancellationToken))
        {
            return VendorResult.Fail<VendorRosterPersonDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var person = await dbContext.VendorRosterPeople
            .Include(p => p.VenueVendor)
            .ThenInclude(v => v!.VendorAccount)
            .FirstOrDefaultAsync(p => p.Id == personId && p.VenueVendorId == venueVendorId, cancellationToken);

        if (person is null)
        {
            return VendorResult.Fail<VendorRosterPersonDto>(
                StatusCodes.Status404NotFound,
                "Rostered individual not found for this vendor.");
        }

        var now = _timeProvider.GetUtcNow();
        person.VerificationStatus = request.Approve
            ? VendorDocumentStatuses.Verified
            : VendorDocumentStatuses.Rejected;
        person.VerifiedByUserId = _currentUserService.UserId;
        person.VerifiedAtUtc = now;
        person.UpdatedAtUtc = now;

        await dbContext.SaveChangesAsync(cancellationToken);
        return VendorResult.Ok(MapRosterPerson(person));
    }

    public async Task<VendorResult<IReadOnlyList<UpcomingEventComplianceItemDto>>> GetUpcomingIncompleteEventsAsync(
        bool incompleteOnly = false,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return VendorResult.Fail<IReadOnlyList<UpcomingEventComplianceItemDto>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var evaluated = await EvaluateUpcomingEventsInternalAsync(dbContext, tenant, cancellationToken);
        var filtered = incompleteOnly
            ? evaluated.Where(e => e.Item.HasIncompleteRequirements).Select(e => e.Item).ToList()
            : evaluated.Select(e => e.Item).ToList();

        return VendorResult.Ok<IReadOnlyList<UpcomingEventComplianceItemDto>>(filtered);
    }

    public async Task<VendorResult<DocumentReminderSweepResult>> SendDueRemindersForCurrentTenantAsync(
        CancellationToken cancellationToken = default)
    {
        Tenant? tenant;
        var notificationsToSend = new List<(string Email, string? ToName, string VendorName, DateOnly EventDate, string ThresholdLabel, string IssuesSummary)>();
        var eventsInspected = 0;

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await GetActiveTenantAsync(dbContext, cancellationToken);
            if (tenant is null)
            {
                return VendorResult.Fail<DocumentReminderSweepResult>(
                    StatusCodes.Status404NotFound,
                    "Active venue tenant was not found.");
            }

            var policy = VendorCatalogService.ResolveVenuePolicy(tenant.VendorPolicyJson, _policyDefaults);
            var thresholds = policy.DocumentReminderDaysBeforeEvent is { Length: > 0 }
                ? policy.DocumentReminderDaysBeforeEvent
                : [45, 30, 14, 7];

            var now = _timeProvider.GetUtcNow();
            var upcoming = await EvaluateUpcomingEventsInternalAsync(dbContext, tenant, cancellationToken);
            eventsInspected = upcoming.Count;

            var existingReminderSubjects = (await dbContext.NotificationLogs
                .AsNoTracking()
                .Where(n => n.TemplateType == NotificationTemplates.VendorDocumentReminder)
                .Select(n => new { n.Recipient, n.Subject })
                .ToListAsync(cancellationToken))
                .Select(n => $"{n.Recipient}|{n.Subject}")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in upcoming)
            {
                if (!entry.Item.HasIncompleteRequirements)
                {
                    continue;
                }

                var threshold = VendorDocumentComplianceEvaluator.ResolveReminderThreshold(entry.Item.DaysUntilEvent, thresholds);
                if (!threshold.HasValue)
                {
                    continue;
                }

                var thresholdLabel = $"T-{threshold.Value}";
                var eventDateStr = entry.Item.EventDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

                foreach (var leg in entry.Item.Legs.Where(l => l.HasIncompleteItems))
                {
                    var issuesSummary = string.Join("; ", leg.Issues);
                    var expectedSubjectPrefix = $"Document Reminder ({thresholdLabel}) for {eventDateStr} — {leg.VendorName}";

                    var vendorEmail = entry.VendorEmails.GetValueOrDefault(leg.VenueVendorId);
                    var sentAnyForLeg = false;

                    if (!string.IsNullOrWhiteSpace(vendorEmail)
                        && !AlreadySentReminder(existingReminderSubjects, vendorEmail, expectedSubjectPrefix))
                    {
                        notificationsToSend.Add((vendorEmail, leg.VendorName, leg.VendorName, entry.Item.EventDate, thresholdLabel, issuesSummary));
                        existingReminderSubjects.Add($"{vendorEmail}|{expectedSubjectPrefix} — {tenant.Name}");
                        sentAnyForLeg = true;
                    }

                    if (!string.IsNullOrWhiteSpace(tenant.ContactEmail)
                        && !AlreadySentReminder(existingReminderSubjects, tenant.ContactEmail, expectedSubjectPrefix))
                    {
                        notificationsToSend.Add((tenant.ContactEmail, tenant.Name, leg.VendorName, entry.Item.EventDate, thresholdLabel, issuesSummary));
                        existingReminderSubjects.Add($"{tenant.ContactEmail}|{expectedSubjectPrefix} — {tenant.Name}");
                        sentAnyForLeg = true;
                    }

                    if (sentAnyForLeg)
                    {
                        var vendorDocs = await dbContext.VendorDocuments
                            .Where(d => d.VenueVendorId == leg.VenueVendorId)
                            .ToListAsync(cancellationToken);

                        foreach (var doc in vendorDocs)
                        {
                            var eval = VendorDocumentComplianceEvaluator.EvaluateDocumentAgainstEventDate(
                                doc.VerificationStatus,
                                doc.ExpiresOn,
                                entry.Item.EventDate,
                                doc.DocumentType);
                            if (!eval.IsValidForEvent
                                && (!doc.LastReminderDaysThreshold.HasValue || doc.LastReminderDaysThreshold.Value > threshold.Value))
                            {
                                doc.LastReminderSentAtUtc = now;
                                doc.LastReminderDaysThreshold = threshold.Value;
                            }
                        }
                    }
                }
            }

            if (notificationsToSend.Count > 0)
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        var sentCount = 0;
        foreach (var item in notificationsToSend)
        {
            try
            {
                var dispatch = await _notificationService.SendTemplatedEmailAsync(
                    new SendTemplatedEmailRequest(
                        ToEmail: item.Email,
                        TemplateType: NotificationTemplates.VendorDocumentReminder,
                        Tokens: new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["VendorName"] = item.VendorName,
                            ["EventDate"] = item.EventDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                            ["ThresholdLabel"] = item.ThresholdLabel,
                            ["IssuesSummary"] = item.IssuesSummary
                        },
                        ToName: item.ToName),
                    cancellationToken);

                if (dispatch.Succeeded)
                {
                    sentCount++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogReminderDispatchFailed(_logger, item.Email, ex);
            }
        }

        return VendorResult.Ok(new DocumentReminderSweepResult(sentCount, eventsInspected));
    }

    public async Task<DocumentReminderSweepResult> SendDueRemindersForAllTenantsAsync(
        CancellationToken cancellationToken = default)
    {
        List<Tenant> activeTenants;
        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            activeTenants = await dbContext.Tenants
                .AsNoTracking()
                .Where(t => t.IsActive)
                .ToListAsync(cancellationToken);
        }

        var totalSent = 0;
        var totalInspected = 0;

        foreach (var tenant in activeTenants)
        {
            using var scope = _serviceScopeFactory.CreateScope();
            var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
            tenantContext.SetTenant(new ResolvedTenant(
                tenant.Id,
                tenant.Slug,
                tenant.Name,
                tenant.TimeZoneId,
                tenant.IsActive,
                new TenantThemeSnapshot(tenant.Name, string.Empty, "#093d2f", "#faf7f2", "#a98754", "#000000", "serif", "sans-serif")));

            var scopedService = scope.ServiceProvider.GetRequiredService<IVendorComplianceService>();
            var result = await scopedService.SendDueRemindersForCurrentTenantAsync(cancellationToken);
            if (result.Succeeded && result.Value is not null)
            {
                totalSent += result.Value.RemindersSent;
                totalInspected += result.Value.UpcomingEventsInspected;
            }
        }

        return new DocumentReminderSweepResult(totalSent, totalInspected);
    }

    private static async Task<VendorResult<VendorComplianceOverviewDto>> LoadOverviewForVendorAsync(
        AppDbContext dbContext,
        Guid? venueVendorId,
        CancellationToken cancellationToken)
    {
        IQueryable<VendorDocument> docsQuery = dbContext.VendorDocuments
            .AsNoTracking()
            .Include(d => d.VenueVendor)
            .ThenInclude(v => v!.VendorAccount)
            .Include(d => d.VendorRosterPerson);

        IQueryable<VendorRosterPerson> rosterQuery = dbContext.VendorRosterPeople
            .AsNoTracking()
            .Include(p => p.VenueVendor)
            .ThenInclude(v => v!.VendorAccount);

        if (venueVendorId.HasValue)
        {
            docsQuery = docsQuery.Where(d => d.VenueVendorId == venueVendorId.Value);
            rosterQuery = rosterQuery.Where(p => p.VenueVendorId == venueVendorId.Value);
        }

        var docs = (await docsQuery.ToListAsync(cancellationToken))
            .OrderByDescending(d => d.UploadedAtUtc)
            .Select(MapDocument)
            .ToList();

        var roster = (await rosterQuery.ToListAsync(cancellationToken))
            .OrderBy(p => p.FullName, StringComparer.OrdinalIgnoreCase)
            .Select(MapRosterPerson)
            .ToList();

        return VendorResult.Ok(new VendorComplianceOverviewDto(docs, roster));
    }

    private async Task<VendorResult<VendorDocumentDto>> SaveDocumentInternalAsync(
        AppDbContext dbContext,
        Guid tenantId,
        VenueVendor vendor,
        UploadVendorDocumentRequest request,
        Guid? uploadedByUserId,
        CancellationToken cancellationToken)
    {
        if (!VendorDocumentComplianceEvaluator.IsAllowedDocumentType(request.DocumentType))
        {
            return VendorResult.Fail<VendorDocumentDto>(
                StatusCodes.Status400BadRequest,
                "DocumentType must be CertificateOfInsurance, LiquorLiability, BartenderLicense, or OtherLicense.");
        }

        var fileValidation = VendorDocumentComplianceEvaluator.ValidateFileMagicBytes(request.OriginalFileName, request.FileBytes);
        if (!fileValidation.IsValid)
        {
            return VendorResult.Fail<VendorDocumentDto>(
                StatusCodes.Status400BadRequest,
                fileValidation.ErrorMessage ?? "Invalid compliance document file.");
        }

        var docType = request.DocumentType.Trim();
        VendorRosterPerson? rosterPerson = null;
        if (request.VendorRosterPersonId.HasValue)
        {
            rosterPerson = await dbContext.VendorRosterPeople
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    p => p.Id == request.VendorRosterPersonId.Value && p.VenueVendorId == vendor.Id,
                    cancellationToken);

            if (rosterPerson is null)
            {
                return VendorResult.Fail<VendorDocumentDto>(
                    StatusCodes.Status400BadRequest,
                    "Selected rostered individual does not belong to this vendor.");
            }
        }

        var credentialScope = request.VendorRosterPersonId.HasValue
            || string.Equals(docType, VendorDocumentTypes.BartenderLicense, StringComparison.Ordinal)
            ? VendorCredentialScopes.NamedIndividual
            : VendorCredentialScopes.Company;

        var docId = Guid.NewGuid();
        var storageKey = Path.Combine(
            tenantId.ToString("N"),
            vendor.Id.ToString("N"),
            $"{docId:N}{fileValidation.Extension}");

        var fullPath = ResolveSafePrivatePath(storageKey);
        if (fullPath is null)
        {
            return VendorResult.Fail<VendorDocumentDto>(
                StatusCodes.Status500InternalServerError,
                "Unable to resolve private document storage path.");
        }

        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllBytesAsync(fullPath, request.FileBytes, cancellationToken);

        var safeOriginalName = SanitizeFileName(request.OriginalFileName, $"document{fileValidation.Extension}");
        var now = _timeProvider.GetUtcNow();

        var entity = new VendorDocument
        {
            Id = docId,
            TenantId = tenantId,
            VenueVendorId = vendor.Id,
            VendorRosterPersonId = rosterPerson?.Id,
            DocumentType = docType,
            CustomTypeLabel = NormalizeOptional(request.CustomTypeLabel, 100),
            CredentialScope = credentialScope,
            OriginalFileName = safeOriginalName,
            ContentType = fileValidation.CanonicalContentType,
            StorageKey = storageKey.Replace('\\', '/'),
            ExpiresOn = request.ExpiresOn,
            VerificationStatus = VendorDocumentStatuses.Uploaded,
            VerificationChecklistJson = "{}",
            UploadedByUserId = uploadedByUserId,
            UploadedAtUtc = now
        };

        dbContext.VendorDocuments.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        entity.VenueVendor = vendor;
        entity.VendorRosterPerson = rosterPerson;

        return VendorResult.Ok(MapDocument(entity), StatusCodes.Status201Created);
    }

    private async Task<VendorResult<VendorRosterPersonDto>> AddRosterPersonInternalAsync(
        AppDbContext dbContext,
        Guid tenantId,
        VenueVendor vendor,
        UpsertVendorRosterPersonRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.FullName) || request.FullName.Trim().Length < 2 || request.FullName.Trim().Length > 150)
        {
            return VendorResult.Fail<VendorRosterPersonDto>(
                StatusCodes.Status400BadRequest,
                "Full name must be between 2 and 150 characters.");
        }

        var roleType = string.IsNullOrWhiteSpace(request.RoleOrLicenseType)
            ? VendorDocumentTypes.BartenderLicense
            : NormalizeOptional(request.RoleOrLicenseType, 80)!;

        var now = _timeProvider.GetUtcNow();
        var person = new VendorRosterPerson
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            VenueVendorId = vendor.Id,
            FullName = request.FullName.Trim(),
            RoleOrLicenseType = roleType,
            LicenseNumber = NormalizeOptional(request.LicenseNumber, 100),
            LicenseExpiresOn = request.LicenseExpiresOn,
            VerificationStatus = VendorDocumentStatuses.Uploaded,
            IsActive = request.IsActive,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        dbContext.VendorRosterPeople.Add(person);
        await dbContext.SaveChangesAsync(cancellationToken);

        person.VenueVendor = vendor;
        return VendorResult.Ok(MapRosterPerson(person), StatusCodes.Status201Created);
    }

    private async Task<List<(UpcomingEventComplianceItemDto Item, Dictionary<Guid, string?> VendorEmails)>> EvaluateUpcomingEventsInternalAsync(
        AppDbContext dbContext,
        Tenant tenant,
        CancellationToken cancellationToken)
    {
        var policy = VendorCatalogService.ResolveVenuePolicy(tenant.VendorPolicyJson, _policyDefaults);
        var todayLocal = GetVenueLocalDate(_timeProvider.GetUtcNow(), tenant.TimeZoneId);

        var reservations = await dbContext.EventReservations
            .AsNoTracking()
            .Include(r => r.Lead)
            .Where(r => r.EventDate >= todayLocal && r.Status != ReservationStatuses.Cancelled)
            .ToListAsync(cancellationToken);

        if (reservations.Count == 0)
        {
            return [];
        }

        var reservationIds = reservations.Select(r => r.Id).ToList();
        var legs = await dbContext.ReservationVendorLegs
            .AsNoTracking()
            .Include(l => l.VenueVendor)
            .ThenInclude(v => v!.VendorAccount)
            .Include(l => l.AssignedRosterPerson)
            .Where(l => reservationIds.Contains(l.ReservationId)
                        && (l.LegStatus == VendorLegStatuses.PendingVendorConfirmation || l.LegStatus == VendorLegStatuses.Confirmed))
            .ToListAsync(cancellationToken);

        if (legs.Count == 0)
        {
            return [];
        }

        var vendorIds = legs.Select(l => l.VenueVendorId).Distinct().ToList();
        var docs = await dbContext.VendorDocuments
            .AsNoTracking()
            .Where(d => vendorIds.Contains(d.VenueVendorId))
            .ToListAsync(cancellationToken);

        var rosterPersons = await dbContext.VendorRosterPeople
            .AsNoTracking()
            .Where(p => vendorIds.Contains(p.VenueVendorId) && p.IsActive)
            .ToListAsync(cancellationToken);

        var activeDocRules = await dbContext.VenueRequirementRules
            .AsNoTracking()
            .Where(r => r.IsActive && r.RequirementType == RequirementRuleRequirementTypes.RequireDocument)
            .ToListAsync(cancellationToken);

        var waivers = await dbContext.ReservationRequirementWaivers
            .AsNoTracking()
            .Where(w => reservationIds.Contains(w.ReservationId))
            .ToListAsync(cancellationToken);

        var activeBartendRules = await dbContext.VenueRequirementRules
            .AsNoTracking()
            .Where(r => r.IsActive
                        && r.RequirementType == RequirementRuleRequirementTypes.RequireCategory
                        && r.RequiredCategory == VendorCategories.Bartending)
            .Select(r => r.Id)
            .ToListAsync(cancellationToken);

        var docsByVendor = docs.GroupBy(d => d.VenueVendorId).ToDictionary(g => g.Key, g => g.ToList());
        var rosterByVendor = rosterPersons.GroupBy(p => p.VenueVendorId).ToDictionary(g => g.Key, g => g.ToList());
        var legsByReservation = legs.GroupBy(l => l.ReservationId).ToDictionary(g => g.Key, g => g.ToList());
        var waiversByReservation = waivers.GroupBy(w => w.ReservationId).ToDictionary(g => g.Key, g => g.Select(w => w.RuleId).ToHashSet());

        var results = new List<(UpcomingEventComplianceItemDto, Dictionary<Guid, string?>)>();

        foreach (var reservation in reservations.OrderBy(r => r.EventDate))
        {
            if (!legsByReservation.TryGetValue(reservation.Id, out var resLegs) || resLegs.Count == 0)
            {
                continue;
            }

            var waivedRuleIds = waiversByReservation.GetValueOrDefault(reservation.Id) ?? [];
            var storedAcks = VenueRequirementRuleService.ParseStoredAcknowledgments(reservation.RuleAcknowledgmentsJson);
            var activeCategories = resLegs.Select(l => l.CategorySnapshot).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var hasBartendWaiver = activeBartendRules.Any(id => waivedRuleIds.Contains(id));

            var triggeredDocRules = activeDocRules
                .Where(r => !waivedRuleIds.Contains(r.Id)
                            && (string.Equals(r.TriggerType, RequirementRuleTriggerTypes.Always, StringComparison.Ordinal)
                                || (string.Equals(r.TriggerType, RequirementRuleTriggerTypes.GuestCountExceeds, StringComparison.Ordinal)
                                    && r.TriggerGuestCountThreshold.HasValue
                                    && (reservation.GuestCount ?? 0) > r.TriggerGuestCountThreshold.Value)
                                || (string.Equals(r.TriggerType, RequirementRuleTriggerTypes.CategorySelected, StringComparison.Ordinal)
                                    && !string.IsNullOrWhiteSpace(r.TriggerCategory)
                                    && (activeCategories.Contains(r.TriggerCategory)
                                        || (storedAcks.IncludesAlcoholService && string.Equals(r.TriggerCategory, VendorCategories.Bartending, StringComparison.OrdinalIgnoreCase))))))
                .ToList();

            var legDtos = new List<UpcomingEventLegComplianceDto>();
            var vendorEmails = new Dictionary<Guid, string?>();

            foreach (var leg in resLegs)
            {
                vendorEmails[leg.VenueVendorId] = leg.VenueVendor?.VendorAccount?.Email;
                var vendorDocs = docsByVendor.GetValueOrDefault(leg.VenueVendorId) ?? [];
                var issues = new List<string>();
                var checkedDocTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // 1. Check triggered RequireDocument rules
                foreach (var rule in triggeredDocRules)
                {
                    var appliesToLeg = !string.Equals(rule.TriggerType, RequirementRuleTriggerTypes.CategorySelected, StringComparison.Ordinal)
                        || string.Equals(rule.TriggerCategory, leg.CategorySnapshot, StringComparison.OrdinalIgnoreCase);
                    if (!appliesToLeg)
                    {
                        continue;
                    }

                    var reqDocType = rule.RequiredDocumentType ?? VendorDocumentTypes.CertificateOfInsurance;
                    checkedDocTypes.Add(reqDocType);

                    var matchingDocs = vendorDocs
                        .Where(d => string.Equals(d.DocumentType, reqDocType, StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    if (matchingDocs.Count == 0)
                    {
                        issues.Add($"Missing required {reqDocType} for event on {reservation.EventDate:yyyy-MM-dd}.");
                        continue;
                    }

                    var anyValid = matchingDocs.Any(d =>
                        VendorDocumentComplianceEvaluator.EvaluateDocumentAgainstEventDate(
                            d.VerificationStatus, d.ExpiresOn, reservation.EventDate, reqDocType).IsValidForEvent);

                    if (!anyValid)
                    {
                        var latest = matchingDocs.OrderByDescending(d => d.UploadedAtUtc).First();
                        var eval = VendorDocumentComplianceEvaluator.EvaluateDocumentAgainstEventDate(
                            latest.VerificationStatus, latest.ExpiresOn, reservation.EventDate, reqDocType);
                        issues.Add(eval.Message);
                    }
                }

                // 2. Always flag any uploaded company doc expiring before EventDate (even without an explicit rule)
                foreach (var docGroup in vendorDocs
                             .Where(d => string.Equals(d.CredentialScope, VendorCredentialScopes.Company, StringComparison.Ordinal))
                             .GroupBy(d => d.DocumentType, StringComparer.OrdinalIgnoreCase))
                {
                    if (checkedDocTypes.Contains(docGroup.Key))
                    {
                        continue;
                    }

                    var anyValid = docGroup.Any(d =>
                        VendorDocumentComplianceEvaluator.EvaluateDocumentAgainstEventDate(
                            d.VerificationStatus, d.ExpiresOn, reservation.EventDate, docGroup.Key).IsValidForEvent);

                    if (!anyValid)
                    {
                        var latest = docGroup.OrderByDescending(d => d.UploadedAtUtc).First();
                        var eval = VendorDocumentComplianceEvaluator.EvaluateDocumentAgainstEventDate(
                            latest.VerificationStatus, latest.ExpiresOn, reservation.EventDate, docGroup.Key);
                        issues.Add(eval.Message);
                    }
                }

                // 3. Policy Default #2: Named-individual bartender license check
                if (string.Equals(leg.CategorySnapshot, VendorCategories.Bartending, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(policy.CredentialPolicyMode, CredentialPolicyModes.CompanyAndNamedIndividual, StringComparison.Ordinal)
                    && !hasBartendWaiver)
                {
                    var vendorRoster = rosterByVendor.GetValueOrDefault(leg.VenueVendorId) ?? [];
                    if (leg.AssignedRosterPersonId.HasValue)
                    {
                        var assigned = vendorRoster.FirstOrDefault(p => p.Id == leg.AssignedRosterPersonId.Value);
                        if (assigned is null)
                        {
                            issues.Add("Assigned rostered bartender is inactive or missing.");
                        }
                        else
                        {
                            var eval = VendorDocumentComplianceEvaluator.EvaluateDocumentAgainstEventDate(
                                assigned.VerificationStatus,
                                assigned.LicenseExpiresOn,
                                reservation.EventDate,
                                $"Bartender license ({assigned.FullName})");
                            if (!eval.IsValidForEvent)
                            {
                                issues.Add(eval.Message);
                            }
                        }
                    }
                    else
                    {
                        var hasAnyEligible = vendorRoster.Any(p =>
                            VendorDocumentComplianceEvaluator.EvaluateDocumentAgainstEventDate(
                                p.VerificationStatus, p.LicenseExpiresOn, reservation.EventDate, "Bartender license").IsValidForEvent);

                        if (!hasAnyEligible)
                        {
                            issues.Add($"No verified rostered bartender with license valid on {reservation.EventDate:yyyy-MM-dd}.");
                        }
                        else if (string.Equals(leg.LegStatus, VendorLegStatuses.Confirmed, StringComparison.Ordinal))
                        {
                            issues.Add("Bartending leg is confirmed without an assigned rostered individual.");
                        }
                    }
                }

                legDtos.Add(new UpcomingEventLegComplianceDto(
                    LegId: leg.Id,
                    VenueVendorId: leg.VenueVendorId,
                    VendorName: leg.VendorNameSnapshot,
                    OfferingName: leg.OfferingNameSnapshot,
                    Category: leg.CategorySnapshot,
                    LegStatus: leg.LegStatus,
                    AssignedRosterPersonId: leg.AssignedRosterPersonId,
                    AssignedRosterPersonName: leg.AssignedRosterPerson?.FullName,
                    HasIncompleteItems: issues.Count > 0,
                    Issues: issues));
            }

            var hasIncomplete = legDtos.Any(l => l.HasIncompleteItems)
                || string.Equals(reservation.ComplianceStatus, ReservationComplianceStatuses.NonCompliant, StringComparison.Ordinal)
                || string.Equals(reservation.ComplianceStatus, ReservationComplianceStatuses.ActionRequired, StringComparison.Ordinal);

            results.Add((
                new UpcomingEventComplianceItemDto(
                    ReservationId: reservation.Id,
                    EventDate: reservation.EventDate,
                    DaysUntilEvent: reservation.EventDate.DayNumber - todayLocal.DayNumber,
                    PackageName: reservation.PackageName,
                    CustomerName: reservation.Lead?.FullName ?? "Event Host",
                    ComplianceStatus: reservation.ComplianceStatus,
                    HasIncompleteRequirements: hasIncomplete,
                    Legs: legDtos),
                vendorEmails));
        }

        return results;
    }

    private string? ResolveSafePrivatePath(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey))
        {
            return null;
        }

        var root = string.IsNullOrWhiteSpace(_policyDefaults.PrivateDocumentRootPath)
            ? Path.Combine(_environment.ContentRootPath, "App_Data", "vendor-documents")
            : _policyDefaults.PrivateDocumentRootPath;

        var fullRoot = Path.GetFullPath(root);
        var normalizedKey = storageKey.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        var combined = Path.GetFullPath(Path.Combine(fullRoot, normalizedKey));

        return combined.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? combined
            : null;
    }

    private static bool AlreadySentReminder(HashSet<string> existingKeys, string recipient, string expectedSubjectPrefix)
    {
        var prefix = $"{recipient}|{expectedSubjectPrefix}";
        return existingKeys.Any(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    private Guid? ResolveAuthenticatedVendorUserId()
    {
        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return null;
        }

        return _currentUserService.IsInRole(AppRoles.Vendor) ? _currentUserService.UserId.Value : null;
    }

    private async Task<bool> HasActiveTenantAsync(AppDbContext dbContext, CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return false;
        }

        var tenantId = _tenantContext.TenantId.Value;
        return await dbContext.Tenants.AsNoTracking().AnyAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
    }

    private async Task<Tenant?> GetActiveTenantAsync(AppDbContext dbContext, CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return null;
        }

        var tenantId = _tenantContext.TenantId.Value;
        return await dbContext.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
    }

    private static DateOnly GetVenueLocalDate(DateTimeOffset utcNow, string timeZoneId)
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, tz).DateTime);
        }
        catch (TimeZoneNotFoundException)
        {
            return DateOnly.FromDateTime(utcNow.UtcDateTime);
        }
        catch (InvalidTimeZoneException)
        {
            return DateOnly.FromDateTime(utcNow.UtcDateTime);
        }
    }

    private static VendorDocumentDto MapDocument(VendorDocument d)
    {
        VendorDocumentVerificationChecklistDto? checklist = null;
        if (!string.IsNullOrWhiteSpace(d.VerificationChecklistJson) && d.VerificationChecklistJson != "{}")
        {
            try
            {
                checklist = JsonSerializer.Deserialize<VendorDocumentVerificationChecklistDto>(d.VerificationChecklistJson, JsonOptions);
            }
            catch (JsonException)
            {
                checklist = null;
            }
        }

        var vendorName = !string.IsNullOrWhiteSpace(d.VenueVendor?.DisplayNameOverride)
            ? d.VenueVendor!.DisplayNameOverride!
            : d.VenueVendor?.VendorAccount?.BusinessName ?? "Vendor";

        return new VendorDocumentDto(
            d.Id,
            d.VenueVendorId,
            vendorName,
            d.VendorRosterPersonId,
            d.VendorRosterPerson?.FullName,
            d.DocumentType,
            d.CustomTypeLabel,
            d.CredentialScope,
            d.OriginalFileName,
            d.ContentType,
            d.ExpiresOn,
            d.VerificationStatus,
            checklist,
            d.RejectionReason,
            d.UploadedByUserId,
            d.UploadedAtUtc,
            d.VerifiedByUserId,
            d.VerifiedAtUtc,
            d.LastReminderSentAtUtc,
            d.LastReminderDaysThreshold);
    }

    private static VendorRosterPersonDto MapRosterPerson(VendorRosterPerson p)
    {
        var vendorName = !string.IsNullOrWhiteSpace(p.VenueVendor?.DisplayNameOverride)
            ? p.VenueVendor!.DisplayNameOverride!
            : p.VenueVendor?.VendorAccount?.BusinessName ?? "Vendor";

        return new VendorRosterPersonDto(
            p.Id,
            p.VenueVendorId,
            vendorName,
            p.FullName,
            p.RoleOrLicenseType,
            p.LicenseNumber,
            p.LicenseExpiresOn,
            p.VerificationStatus,
            p.VerifiedByUserId,
            p.VerifiedAtUtc,
            p.IsActive,
            p.CreatedAtUtc,
            p.UpdatedAtUtc);
    }

    private static string SanitizeFileName(string? rawName, string fallback)
    {
        var name = Path.GetFileName(rawName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return fallback;
        }

        var cleanChars = name.Where(c => !char.IsControl(c) && c != '"' && c != '\\' && c != '/').ToArray();
        var cleaned = new string(cleanChars);
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return fallback;
        }

        return cleaned.Length <= 200 ? cleaned : cleaned[..200];
    }

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to dispatch VendorDocumentReminder to {Email}.")]
    private static partial void LogReminderDispatchFailed(ILogger logger, string email, Exception ex);
}
