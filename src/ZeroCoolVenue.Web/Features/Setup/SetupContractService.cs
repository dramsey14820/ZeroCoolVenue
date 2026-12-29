using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed partial class SetupContractService : ISetupContractService
{
    private const int MaxFileNameLength = 200;

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly IWebHostEnvironment _environment;
    private readonly SelfServeSetupPolicyOptions _policyOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SetupContractService> _logger;

    public SetupContractService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        IWebHostEnvironment environment,
        IOptions<SelfServeSetupPolicyOptions> policyOptions,
        TimeProvider timeProvider,
        ILogger<SetupContractService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _environment = environment;
        _policyOptions = policyOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<SetupResult<SetupContractOverviewDto>> GetOverviewAsync(
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupContractOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await BuildOverviewAsync(dbContext, tenantId, cancellationToken);
    }

    public async Task<SetupResult<ContractTemplateVersionDto>> UploadContractTemplateAsync(
        UploadContractTemplateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<ContractTemplateVersionDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (isOwner, canEdit, actorRole) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<ContractTemplateVersionDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to upload contract templates for this venue.");
        }

        var validation = ContractTemplateFileValidator.Validate(request.OriginalFileName, request.FileBytes);
        if (!validation.IsValid)
        {
            return SetupResult.Fail<ContractTemplateVersionDto>(
                StatusCodes.Status400BadRequest,
                validation.ErrorMessage ?? "Invalid contract template file.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<ContractTemplateVersionDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var existingVersions = await dbContext.ContractTemplates
            .IgnoreQueryFilters()
            .Where(c => c.TenantId == tenantId)
            .OrderByDescending(c => c.VersionNumber)
            .ToListAsync(cancellationToken);

        var currentVersions = existingVersions.Where(c => c.IsCurrent).ToList();
        var isReplacement = currentVersions.Count > 0;
        var canReplace = isOwner || _policyOptions.StaffCanCommitOwnerActions;

        if (isReplacement && !canReplace)
        {
            return SetupResult.Fail<ContractTemplateVersionDto>(
                StatusCodes.Status403Forbidden,
                "Only a Venue Owner can replace an existing active contract template.");
        }

        var nextVersionNumber = existingVersions.Count == 0
            ? 1
            : existingVersions[0].VersionNumber + 1;

        var templateId = Guid.NewGuid();
        var storageKey = $"{tenantId:N}/{templateId:N}{validation.Extension}";
        var fullPath = ResolveSafePrivatePath(storageKey);
        if (fullPath is null)
        {
            return SetupResult.Fail<ContractTemplateVersionDto>(
                StatusCodes.Status500InternalServerError,
                "Unable to resolve private contract storage path.");
        }

        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllBytesAsync(fullPath, request.FileBytes, cancellationToken);

        var nowUtc = _timeProvider.GetUtcNow();
        var safeFileName = SanitizeFileName(
            request.OriginalFileName,
            $"contract-v{nextVersionNumber}{validation.Extension}");

        var newEntity = new ContractTemplate
        {
            Id = templateId,
            TenantId = tenantId,
            VersionNumber = nextVersionNumber,
            FileName = safeFileName,
            ContentType = validation.CanonicalContentType,
            StorageProvider = "LocalDisk",
            StorageKey = storageKey,
            FileSizeBytes = request.FileBytes.LongLength,
            UploadedByUserId = _currentUserService.UserId,
            UploadedAtUtc = nowUtc,
            SupersededByTemplateId = null,
            IsCurrent = true
        };

        var replacedId = currentVersions.FirstOrDefault()?.Id;
        foreach (var prior in currentVersions)
        {
            prior.IsCurrent = false;
            prior.SupersededByTemplateId = templateId;
        }

        dbContext.ContractTemplates.Add(newEntity);

        var progress = await dbContext.VenueSetupProgress
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.TenantId == tenantId, cancellationToken);
        if (progress is not null)
        {
            progress.ContractDeferred = false;
            progress.ContractDeferredAtUtc = null;
            progress.ContractDeferredByUserId = null;
            progress.LastActivityAtUtc = nowUtc;
            progress.UpdatedAtUtc = nowUtc;
        }

        var stepState = await dbContext.VenueSetupStepStates
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(
                s => s.TenantId == tenantId && s.StepKey == SetupStepKeys.Contract,
                cancellationToken);
        if (stepState is not null && string.Equals(stepState.Status, SetupStepStatuses.Skipped, StringComparison.Ordinal))
        {
            stepState.Status = SetupStepStatuses.Complete;
            stepState.CompletionSource = SetupCompletionSources.Automatic;
            stepState.CompletedAtUtc = nowUtc;
            stepState.AttestationNote = null;
            stepState.UpdatedAtUtc = nowUtc;
        }

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = isReplacement ? "SetupContractReplaced" : "SetupContractUploaded",
            TargetType = "ContractTemplate",
            TargetKey = templateId.ToString("D"),
            Summary = isReplacement
                ? $"Replaced active contract template with version {nextVersionNumber} ('{safeFileName}')."
                : $"Uploaded initial contract template version {nextVersionNumber} ('{safeFileName}').",
            MetadataJson = JsonSerializer.Serialize(new
            {
                templateId,
                versionNumber = nextVersionNumber,
                fileName = safeFileName,
                contentType = validation.CanonicalContentType,
                fileSizeBytes = request.FileBytes.LongLength,
                replacedTemplateId = replacedId
            }),
            CreatedAtUtc = nowUtc
        });

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            TryDeleteOrphanFile(fullPath);
            throw;
        }

        LogContractUploaded(_logger, tenant.Slug, nextVersionNumber, safeFileName, isReplacement);
        return SetupResult.Ok(MapVersion(newEntity), StatusCodes.Status201Created);
    }

    public async Task<SetupResult<SetupContractOverviewDto>> DeferContractAsync(
        DeferContractTemplateRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupContractOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (_, canEdit, actorRole) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupContractOverviewDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to defer the contract setup step for this venue.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<SetupContractOverviewDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var hasCurrent = await dbContext.ContractTemplates
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(c => c.TenantId == tenantId && c.IsCurrent, cancellationToken);
        if (hasCurrent)
        {
            return SetupResult.Fail<SetupContractOverviewDto>(
                StatusCodes.Status400BadRequest,
                "A current contract template is already uploaded; deferral is not needed.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var note = NormalizeOptional(request?.Note, SetupContractCopy.MaxDeferralNoteLength);

        var progress = await dbContext.VenueSetupProgress
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.TenantId == tenantId, cancellationToken);
        if (progress is null)
        {
            progress = new VenueSetupProgress
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                State = tenant.IsSitePublished ? SetupProgressStates.Live : SetupProgressStates.InSetup,
                ProgressPercent = tenant.IsSitePublished ? 100 : 0,
                StartedAtUtc = tenant.CreatedAtUtc,
                LastActivityAtUtc = nowUtc,
                ContractDeferred = true,
                ContractDeferredAtUtc = nowUtc,
                ContractDeferredByUserId = _currentUserService.UserId,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            };
            dbContext.VenueSetupProgress.Add(progress);
        }
        else
        {
            progress.ContractDeferred = true;
            progress.ContractDeferredAtUtc = nowUtc;
            progress.ContractDeferredByUserId = _currentUserService.UserId;
            progress.LastActivityAtUtc = nowUtc;
            progress.UpdatedAtUtc = nowUtc;
        }

        var stepState = await dbContext.VenueSetupStepStates
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(
                s => s.TenantId == tenantId && s.StepKey == SetupStepKeys.Contract,
                cancellationToken);
        if (stepState is null)
        {
            dbContext.VenueSetupStepStates.Add(new VenueSetupStepState
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                StepKey = SetupStepKeys.Contract,
                Status = SetupStepStatuses.Skipped,
                CompletionSource = SetupCompletionSources.ManualAttestation,
                CompletedAtUtc = nowUtc,
                CompletedByUserId = _currentUserService.UserId,
                CompletedByRole = actorRole,
                AttestationNote = note,
                UpdatedAtUtc = nowUtc
            });
        }
        else
        {
            stepState.Status = SetupStepStatuses.Skipped;
            stepState.CompletionSource = SetupCompletionSources.ManualAttestation;
            stepState.CompletedAtUtc = nowUtc;
            stepState.CompletedByUserId = _currentUserService.UserId;
            stepState.CompletedByRole = actorRole;
            stepState.AttestationNote = note;
            stepState.UpdatedAtUtc = nowUtc;
        }

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "SetupContractDeferred",
            TargetType = "VenueSetupProgress",
            TargetKey = SetupStepKeys.Contract,
            Summary = "Explicitly deferred rental contract template upload until after launch.",
            MetadataJson = JsonSerializer.Serialize(new { note }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        LogContractDeferred(_logger, tenant.Slug);
        return await BuildOverviewAsync(dbContext, tenantId, cancellationToken);
    }

    public async Task<SetupResult<SetupContractOverviewDto>> ClearDeferralAsync(
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupContractOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (_, canEdit, actorRole) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupContractOverviewDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to update the contract setup step for this venue.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<SetupContractOverviewDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var progress = await dbContext.VenueSetupProgress
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.TenantId == tenantId, cancellationToken);
        if (progress is not null)
        {
            progress.ContractDeferred = false;
            progress.ContractDeferredAtUtc = null;
            progress.ContractDeferredByUserId = null;
            progress.LastActivityAtUtc = nowUtc;
            progress.UpdatedAtUtc = nowUtc;
        }

        var stepState = await dbContext.VenueSetupStepStates
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(
                s => s.TenantId == tenantId && s.StepKey == SetupStepKeys.Contract,
                cancellationToken);
        if (stepState is not null && string.Equals(stepState.Status, SetupStepStatuses.Skipped, StringComparison.Ordinal))
        {
            stepState.Status = SetupStepStatuses.NotStarted;
            stepState.CompletionSource = null;
            stepState.CompletedAtUtc = null;
            stepState.CompletedByUserId = null;
            stepState.CompletedByRole = null;
            stepState.AttestationNote = null;
            stepState.UpdatedAtUtc = nowUtc;
        }

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "SetupContractDeferralCleared",
            TargetType = "VenueSetupProgress",
            TargetKey = SetupStepKeys.Contract,
            Summary = "Cleared rental contract template deferral.",
            MetadataJson = "{}",
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        return await BuildOverviewAsync(dbContext, tenantId, cancellationToken);
    }

    public async Task<SetupResult<DownloadedContractTemplate>> DownloadVersionAsync(
        Guid templateId,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUserService.IsAuthenticated)
        {
            return SetupResult.Fail<DownloadedContractTemplate>(
                StatusCodes.Status401Unauthorized,
                "Authentication is required to download contract templates.");
        }

        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<DownloadedContractTemplate>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var canRead = await ResolveReadCapabilityAsync(tenantId, cancellationToken);
        if (!canRead)
        {
            return SetupResult.Fail<DownloadedContractTemplate>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to download contract templates for this venue.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var template = await dbContext.ContractTemplates
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(
                c => c.Id == templateId && c.TenantId == tenantId,
                cancellationToken);

        if (template is null)
        {
            return SetupResult.Fail<DownloadedContractTemplate>(
                StatusCodes.Status404NotFound,
                "Contract template version was not found for this venue.");
        }

        var fullPath = ResolveSafePrivatePath(template.StorageKey);
        if (fullPath is null || !File.Exists(fullPath))
        {
            return SetupResult.Fail<DownloadedContractTemplate>(
                StatusCodes.Status404NotFound,
                "Stored contract template file was not found.");
        }

        var bytes = await File.ReadAllBytesAsync(fullPath, cancellationToken);
        return SetupResult.Ok(new DownloadedContractTemplate(bytes, template.ContentType, template.FileName));
    }

    private async Task<SetupResult<SetupContractOverviewDto>> BuildOverviewAsync(
        AppDbContext dbContext,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<SetupContractOverviewDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var versions = await dbContext.ContractTemplates
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId)
            .OrderByDescending(c => c.VersionNumber)
            .ToListAsync(cancellationToken);

        var progress = await dbContext.VenueSetupProgress
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.TenantId == tenantId, cancellationToken);

        var stepState = await dbContext.VenueSetupStepStates
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(
                s => s.TenantId == tenantId && s.StepKey == SetupStepKeys.Contract,
                cancellationToken);

        var (isOwner, canEdit, _) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        var mappedVersions = versions.Select(MapVersion).ToList();
        var current = mappedVersions.FirstOrDefault(v => v.IsCurrent);
        var isDeferred = current is null && (progress?.ContractDeferred ?? false);
        var canReplace = isOwner || _policyOptions.StaffCanCommitOwnerActions;

        return SetupResult.Ok(new SetupContractOverviewDto(
            VenueName: tenant.Name,
            IsOwner: isOwner,
            CanEdit: canEdit,
            CanUploadInitial: canEdit,
            CanReplaceContract: canReplace,
            CanDefer: canEdit && current is null,
            IsStepComplete: current is not null,
            IsDeferred: isDeferred,
            DeferredAtUtc: isDeferred ? progress?.ContractDeferredAtUtc : null,
            DeferredByUserId: isDeferred ? progress?.ContractDeferredByUserId : null,
            DeferredNote: isDeferred ? stepState?.AttestationNote : null,
            LegalDisclaimerTitle: SetupContractCopy.LegalDisclaimerTitle,
            LegalDisclaimerBody: SetupContractCopy.LegalDisclaimerBody,
            BookingAttachmentNote: SetupContractCopy.BookingAttachmentNote,
            CurrentTemplate: current,
            Versions: mappedVersions));
    }

    private string? ResolveSafePrivatePath(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey))
        {
            return null;
        }

        var root = string.IsNullOrWhiteSpace(_policyOptions.PrivateContractRootPath)
            ? Path.Combine(_environment.ContentRootPath, "App_Data", "contract-templates")
            : _policyOptions.PrivateContractRootPath;

        var fullRoot = Path.GetFullPath(root);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        // Defense in depth: never allow private contracts inside webroot (wwwroot)
        if (!string.IsNullOrWhiteSpace(_environment.WebRootPath))
        {
            var fullWebRoot = Path.GetFullPath(_environment.WebRootPath);
            if (string.Equals(fullRoot, fullWebRoot, comparison)
                || fullRoot.StartsWith(fullWebRoot + Path.DirectorySeparatorChar, comparison))
            {
                return null;
            }
        }

        var normalizedKey = storageKey.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        var combined = Path.GetFullPath(Path.Combine(fullRoot, normalizedKey));

        return combined.StartsWith(fullRoot + Path.DirectorySeparatorChar, comparison)
            ? combined
            : null;
    }

    private static ContractTemplateVersionDto MapVersion(ContractTemplate entity) =>
        new(
            Id: entity.Id,
            VersionNumber: entity.VersionNumber,
            FileName: entity.FileName,
            ContentType: entity.ContentType,
            FileSizeBytes: entity.FileSizeBytes,
            UploadedByUserId: entity.UploadedByUserId,
            UploadedAtUtc: entity.UploadedAtUtc,
            SupersededByTemplateId: entity.SupersededByTemplateId,
            IsCurrent: entity.IsCurrent,
            DownloadUrl: $"/api/admin/setup/contract/{entity.Id:D}/download");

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

        return cleaned.Length <= MaxFileNameLength ? cleaned : cleaned[..MaxFileNameLength];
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

    private static void TryDeleteOrphanFile(string fullPath)
    {
        try
        {
            if (File.Exists(fullPath))
            {
                File.Delete(fullPath);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup of newly written file when DB save fails
        }
    }

    private bool TryGetTenantId(out Guid tenantId)
    {
        if (!_tenantContext.IsResolved || _tenantContext.IsPlatformRoot || !_tenantContext.TenantId.HasValue)
        {
            tenantId = Guid.Empty;
            return false;
        }

        tenantId = _tenantContext.TenantId.Value;
        return true;
    }

    private async Task<bool> ResolveReadCapabilityAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        if (_currentUserService.IsAdministrator)
        {
            return true;
        }

        if (!_currentUserService.UserId.HasValue)
        {
            return false;
        }

        return await _membershipService.HasAccessAsync(
            _currentUserService.UserId.Value,
            tenantId,
            VenueMembershipRoles.ReadOnly,
            cancellationToken);
    }

    private async Task<(bool IsOwner, bool CanEdit, string ActorRole)> ResolveActorCapabilitiesAsync(
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.IsAdministrator)
        {
            return (IsOwner: true, CanEdit: true, ActorRole: AppRoles.Administrator);
        }

        if (_currentUserService.UserId is not Guid userId)
        {
            return (IsOwner: false, CanEdit: false, ActorRole: VenueMembershipRoles.ReadOnly);
        }

        var membership = await _membershipService.GetMembershipAsync(userId, tenantId, cancellationToken);
        if (membership is null || !membership.IsActive)
        {
            return (IsOwner: false, CanEdit: false, ActorRole: VenueMembershipRoles.ReadOnly);
        }

        return (
            IsOwner: VenueMembershipRoles.IsOwner(membership.Role),
            CanEdit: VenueMembershipRoles.CanWrite(membership.Role),
            ActorRole: membership.Role);
    }

    [LoggerMessage(
        EventId = 11101,
        Level = LogLevel.Information,
        Message = "Stored contract template v{VersionNumber} ('{FileName}') for venue {VenueSlug} (replacement={IsReplacement})")]
    private static partial void LogContractUploaded(
        ILogger logger,
        string venueSlug,
        int versionNumber,
        string fileName,
        bool isReplacement);

    [LoggerMessage(
        EventId = 11102,
        Level = LogLevel.Information,
        Message = "Recorded explicit contract template deferral for venue {VenueSlug}")]
    private static partial void LogContractDeferred(ILogger logger, string venueSlug);
}
