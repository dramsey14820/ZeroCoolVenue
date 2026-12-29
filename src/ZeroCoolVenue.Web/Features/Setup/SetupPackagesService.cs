using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed partial class SetupPackagesService : ISetupPackagesService
{
    private const int MaxPackageNameLength = 150;
    private const int MaxSlugLength = 100;
    private const int MaxGuestTierLength = 100;
    private const int MaxDurationLength = 100;
    private const int MaxDescriptionLength = 2000;
    private const int MaxPriceDisplayLength = 100;
    private const int MaxAddOnNameLength = 200;
    private const int MaxAddOnDescriptionLength = 1000;
    private const int MaxListItems = 30;
    private const int MaxListItemLength = 150;
    private const int MaxDepositCents = 100_000_000;
    private const int MaxBalanceDueDays = 365;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly TenantPaymentRules DefaultPaymentRules = new(
        DepositAmountCents: 50000,
        DepositNonRefundable: true,
        BalanceDueDaysBeforeEvent: 30);

    private static readonly HashSet<string> AllowedAddOnPricingModels = new(StringComparer.Ordinal)
    {
        VendorPricingModels.Flat,
        VendorPricingModels.PerHour,
        VendorPricingModels.PerGuest,
        VendorPricingModels.Quantity
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SetupPackagesService> _logger;

    public SetupPackagesService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        TimeProvider timeProvider,
        ILogger<SetupPackagesService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<SetupResult<SetupPackagesOverviewDto>> GetOverviewAsync(
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupPackagesOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await BuildOverviewAsync(dbContext, tenantId, cancellationToken);
    }

    public async Task<SetupResult<SetupPackageItemDto>> CreatePackageAsync(
        SaveSetupPackageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupPackageItemDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupPackageItemDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to manage packages for this venue.");
        }

        var validationError = ValidatePackageRequest(
            request,
            out var trimmedName,
            out var guestTierLabel,
            out var durationLabel,
            out var description,
            out var priceDisplay,
            out var includedSpaces,
            out var features);
        if (validationError is not null)
        {
            return SetupResult.Fail<SetupPackageItemDto>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<SetupPackageItemDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var slugResult = await ResolveUniqueSlugAsync(
            dbContext,
            tenantId,
            request.Slug,
            trimmedName,
            excludePackageId: null,
            cancellationToken);
        if (!slugResult.Succeeded || string.IsNullOrWhiteSpace(slugResult.Value))
        {
            return SetupResult.Fail<SetupPackageItemDto>(
                slugResult.StatusCode,
                slugResult.ErrorMessage ?? "Invalid package slug.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var entity = new EventPackage
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Slug = slugResult.Value,
            Name = trimmedName,
            GuestTierLabel = guestTierLabel,
            DurationLabel = durationLabel,
            Description = description,
            IncludedSpacesJson = JsonSerializer.Serialize(includedSpaces),
            FeaturesJson = JsonSerializer.Serialize(features),
            PresentationJson = "{}",
            PriceDisplay = priceDisplay,
            PriceCents = request.PriceCents,
            SortOrder = request.SortOrder,
            IsActive = request.IsActive,
            IsSample = request.IsSample,
            IsDraft = request.IsDraft
        };

        dbContext.EventPackages.Add(entity);
        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "SetupPackageCreated",
            TargetType = "EventPackage",
            TargetKey = entity.Id.ToString("D"),
            Summary = $"Created event package '{entity.Name}' (draft={entity.IsDraft}, sample={entity.IsSample}).",
            MetadataJson = JsonSerializer.Serialize(new
            {
                packageId = entity.Id,
                slug = entity.Slug,
                isDraft = entity.IsDraft,
                isSample = entity.IsSample,
                isActive = entity.IsActive,
                priceCents = entity.PriceCents
            }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        var tenantSlug = tenant.Slug;
        LogPackageSaved(_logger, tenantSlug, entity.Slug, entity.IsDraft, entity.IsSample);

        return SetupResult.Ok(MapPackage(entity), StatusCodes.Status201Created);
    }

    public async Task<SetupResult<SetupPackageItemDto>> UpdatePackageAsync(
        Guid packageId,
        SaveSetupPackageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupPackageItemDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupPackageItemDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to update packages for this venue.");
        }

        var validationError = ValidatePackageRequest(
            request,
            out var trimmedName,
            out var guestTierLabel,
            out var durationLabel,
            out var description,
            out var priceDisplay,
            out var includedSpaces,
            out var features);
        if (validationError is not null)
        {
            return SetupResult.Fail<SetupPackageItemDto>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await dbContext.EventPackages
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Id == packageId && p.TenantId == tenantId, cancellationToken);
        if (entity is null)
        {
            return SetupResult.Fail<SetupPackageItemDto>(
                StatusCodes.Status404NotFound,
                "Event package not found for this venue.");
        }

        var slugResult = await ResolveUniqueSlugAsync(
            dbContext,
            tenantId,
            string.IsNullOrWhiteSpace(request.Slug) ? entity.Slug : request.Slug,
            trimmedName,
            excludePackageId: packageId,
            cancellationToken);
        if (!slugResult.Succeeded || string.IsNullOrWhiteSpace(slugResult.Value))
        {
            return SetupResult.Fail<SetupPackageItemDto>(
                slugResult.StatusCode,
                slugResult.ErrorMessage ?? "Invalid package slug.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        entity.Slug = slugResult.Value;
        entity.Name = trimmedName;
        entity.GuestTierLabel = guestTierLabel;
        entity.DurationLabel = durationLabel;
        entity.Description = description;
        entity.IncludedSpacesJson = JsonSerializer.Serialize(includedSpaces);
        entity.FeaturesJson = JsonSerializer.Serialize(features);
        entity.PriceDisplay = priceDisplay;
        entity.PriceCents = request.PriceCents;
        entity.SortOrder = request.SortOrder;
        entity.IsActive = request.IsActive;
        entity.IsSample = request.IsSample;
        entity.IsDraft = request.IsDraft;

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "SetupPackageUpdated",
            TargetType = "EventPackage",
            TargetKey = entity.Id.ToString("D"),
            Summary = $"Updated event package '{entity.Name}' (draft={entity.IsDraft}, sample={entity.IsSample}).",
            MetadataJson = JsonSerializer.Serialize(new
            {
                packageId = entity.Id,
                slug = entity.Slug,
                isDraft = entity.IsDraft,
                isSample = entity.IsSample,
                isActive = entity.IsActive,
                priceCents = entity.PriceCents
            }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        return SetupResult.Ok(MapPackage(entity));
    }

    public async Task<SetupResult<SetupPackagesOverviewDto>> DeletePackageAsync(
        Guid packageId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupPackagesOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupPackagesOverviewDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to delete packages for this venue.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await dbContext.EventPackages
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Id == packageId && p.TenantId == tenantId, cancellationToken);
        if (entity is null)
        {
            return SetupResult.Fail<SetupPackagesOverviewDto>(
                StatusCodes.Status404NotFound,
                "Event package not found for this venue.");
        }

        var removedName = entity.Name;
        var nowUtc = _timeProvider.GetUtcNow();

        dbContext.EventPackages.Remove(entity);
        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "SetupPackageDeleted",
            TargetType = "EventPackage",
            TargetKey = packageId.ToString("D"),
            Summary = $"Deleted event package '{removedName}'.",
            MetadataJson = JsonSerializer.Serialize(new { packageId, name = removedName }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        LogPackageDeleted(_logger, tenantId, packageId);
        return await BuildOverviewAsync(dbContext, tenantId, cancellationToken);
    }

    public async Task<SetupResult<SetupPaymentRulesDto>> UpdatePaymentRulesAsync(
        UpdateSetupPaymentRulesRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupPaymentRulesDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupPaymentRulesDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to update deposit and balance rules for this venue.");
        }

        if (request.DepositAmountCents is < 0 or > MaxDepositCents)
        {
            return SetupResult.Fail<SetupPaymentRulesDto>(
                StatusCodes.Status400BadRequest,
                "Deposit amount must be zero or a positive dollar amount.");
        }

        if (request.BalanceDueDaysBeforeEvent is < 0 or > MaxBalanceDueDays)
        {
            return SetupResult.Fail<SetupPaymentRulesDto>(
                StatusCodes.Status400BadRequest,
                "Balance due days before event must be between 0 and 365.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<SetupPaymentRulesDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var rules = new TenantPaymentRules(
            DepositAmountCents: request.DepositAmountCents,
            DepositNonRefundable: request.DepositNonRefundable,
            BalanceDueDaysBeforeEvent: request.BalanceDueDaysBeforeEvent);

        var nowUtc = _timeProvider.GetUtcNow();
        tenant.PaymentRulesJson = JsonSerializer.Serialize(rules);

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "SetupPaymentRulesUpdated",
            TargetType = "TenantPaymentRules",
            TargetKey = tenantId.ToString("D"),
            Summary = "Updated venue deposit and balance due policy.",
            MetadataJson = JsonSerializer.Serialize(new
            {
                depositAmountCents = rules.DepositAmountCents,
                depositNonRefundable = rules.DepositNonRefundable,
                balanceDueDaysBeforeEvent = rules.BalanceDueDaysBeforeEvent
            }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        LogPaymentRulesUpdated(_logger, tenant.Slug, rules.DepositAmountCents, rules.BalanceDueDaysBeforeEvent);

        return SetupResult.Ok(new SetupPaymentRulesDto(
            rules.DepositAmountCents,
            rules.DepositNonRefundable,
            rules.BalanceDueDaysBeforeEvent));
    }

    public async Task<SetupResult<SetupAddOnItemDto>> CreateAddOnAsync(
        SaveSetupAddOnRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupAddOnItemDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupAddOnItemDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to manage venue add-ons for this venue.");
        }

        var validationError = ValidateAddOnRequest(
            request,
            out var trimmedName,
            out var description,
            out var pricingModel);
        if (validationError is not null)
        {
            return SetupResult.Fail<SetupAddOnItemDto>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenantExists = await dbContext.Tenants
            .AsNoTracking()
            .AnyAsync(t => t.Id == tenantId, cancellationToken);
        if (!tenantExists)
        {
            return SetupResult.Fail<SetupAddOnItemDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var entity = new VenueAddOn
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Name = trimmedName,
            Description = description,
            PricingModel = pricingModel,
            UnitPriceCents = request.UnitPriceCents,
            IsSample = request.IsSample,
            IsDraft = request.IsDraft,
            IsActive = request.IsActive,
            SortOrder = request.SortOrder,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };

        dbContext.VenueAddOns.Add(entity);
        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "SetupAddOnCreated",
            TargetType = "VenueAddOn",
            TargetKey = entity.Id.ToString("D"),
            Summary = $"Created venue extra '{entity.Name}' ({entity.PricingModel}).",
            MetadataJson = JsonSerializer.Serialize(new
            {
                addOnId = entity.Id,
                pricingModel = entity.PricingModel,
                unitPriceCents = entity.UnitPriceCents,
                isDraft = entity.IsDraft,
                isSample = entity.IsSample,
                isActive = entity.IsActive
            }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        LogAddOnSaved(_logger, tenantId, entity.Name, entity.PricingModel);
        return SetupResult.Ok(MapAddOn(entity), StatusCodes.Status201Created);
    }

    public async Task<SetupResult<SetupAddOnItemDto>> UpdateAddOnAsync(
        Guid addOnId,
        SaveSetupAddOnRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupAddOnItemDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupAddOnItemDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to update venue add-ons for this venue.");
        }

        var validationError = ValidateAddOnRequest(
            request,
            out var trimmedName,
            out var description,
            out var pricingModel);
        if (validationError is not null)
        {
            return SetupResult.Fail<SetupAddOnItemDto>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await dbContext.VenueAddOns
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.Id == addOnId && a.TenantId == tenantId, cancellationToken);
        if (entity is null)
        {
            return SetupResult.Fail<SetupAddOnItemDto>(
                StatusCodes.Status404NotFound,
                "Venue add-on not found for this venue.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        entity.Name = trimmedName;
        entity.Description = description;
        entity.PricingModel = pricingModel;
        entity.UnitPriceCents = request.UnitPriceCents;
        entity.IsSample = request.IsSample;
        entity.IsDraft = request.IsDraft;
        entity.IsActive = request.IsActive;
        entity.SortOrder = request.SortOrder;
        entity.UpdatedAtUtc = nowUtc;

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "SetupAddOnUpdated",
            TargetType = "VenueAddOn",
            TargetKey = entity.Id.ToString("D"),
            Summary = $"Updated venue extra '{entity.Name}' ({entity.PricingModel}).",
            MetadataJson = JsonSerializer.Serialize(new
            {
                addOnId = entity.Id,
                pricingModel = entity.PricingModel,
                unitPriceCents = entity.UnitPriceCents,
                isDraft = entity.IsDraft,
                isSample = entity.IsSample,
                isActive = entity.IsActive
            }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        return SetupResult.Ok(MapAddOn(entity));
    }

    public async Task<SetupResult<SetupPackagesOverviewDto>> DeleteAddOnAsync(
        Guid addOnId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupPackagesOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (canEdit, actorRole) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupPackagesOverviewDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to delete venue add-ons for this venue.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await dbContext.VenueAddOns
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.Id == addOnId && a.TenantId == tenantId, cancellationToken);
        if (entity is null)
        {
            return SetupResult.Fail<SetupPackagesOverviewDto>(
                StatusCodes.Status404NotFound,
                "Venue add-on not found for this venue.");
        }

        var removedName = entity.Name;
        var nowUtc = _timeProvider.GetUtcNow();

        dbContext.VenueAddOns.Remove(entity);
        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "SetupAddOnDeleted",
            TargetType = "VenueAddOn",
            TargetKey = addOnId.ToString("D"),
            Summary = $"Deleted venue extra '{removedName}'.",
            MetadataJson = JsonSerializer.Serialize(new { addOnId, name = removedName }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        LogAddOnDeleted(_logger, tenantId, addOnId);
        return await BuildOverviewAsync(dbContext, tenantId, cancellationToken);
    }

    private async Task<SetupResult<SetupPackagesOverviewDto>> BuildOverviewAsync(
        AppDbContext dbContext,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<SetupPackagesOverviewDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var packages = await dbContext.EventPackages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId)
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.Name)
            .ToListAsync(cancellationToken);

        var addOns = await dbContext.VenueAddOns
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId)
            .OrderBy(a => a.SortOrder)
            .ThenBy(a => a.Name)
            .ToListAsync(cancellationToken);

        var realActivePackages = packages.Count(p => p.IsActive && !p.IsSample && !p.IsDraft);
        var draftOrSamplePackages = packages.Count(p => p.IsSample || p.IsDraft);
        var realActiveAddOns = addOns.Count(a => a.IsActive && !a.IsSample && !a.IsDraft);
        var draftOrSampleAddOns = addOns.Count(a => a.IsSample || a.IsDraft);

        var paymentRules = DeserializePaymentRules(tenant.PaymentRulesJson);
        var (canEdit, _) = await ResolveWriteCapabilityAsync(tenantId, cancellationToken);

        return SetupResult.Ok(new SetupPackagesOverviewDto(
            VenueName: tenant.Name,
            CanEdit: canEdit,
            IsPackagesStepComplete: realActivePackages > 0,
            IsAddOnsStepComplete: realActiveAddOns > 0,
            RealActivePackageCount: realActivePackages,
            DraftOrSamplePackageCount: draftOrSamplePackages,
            RealActiveAddOnCount: realActiveAddOns,
            DraftOrSampleAddOnCount: draftOrSampleAddOns,
            FeeDisclosureTitle: SetupPackageExamples.FeeDisclosureTitle,
            FeeDisclosureBody: SetupPackageExamples.FeeDisclosureBody,
            PaymentRules: new SetupPaymentRulesDto(
                paymentRules.DepositAmountCents,
                paymentRules.DepositNonRefundable,
                paymentRules.BalanceDueDaysBeforeEvent),
            Packages: packages.Select(MapPackage).ToList(),
            AddOns: addOns.Select(MapAddOn).ToList(),
            PackageExamples: SetupPackageExamples.Packages,
            AddOnExamples: SetupPackageExamples.AddOns));
    }

    private static async Task<SetupResult<string>> ResolveUniqueSlugAsync(
        AppDbContext dbContext,
        Guid tenantId,
        string? requestedSlug,
        string packageName,
        Guid? excludePackageId,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(requestedSlug))
        {
            var normalizedExplicit = requestedSlug.Trim().ToLowerInvariant();
            if (normalizedExplicit.Length > MaxSlugLength || !SlugRegex().IsMatch(normalizedExplicit))
            {
                return SetupResult.Fail<string>(
                    StatusCodes.Status400BadRequest,
                    "Package slug must be lowercase letters, numbers, and single hyphens (max 100 characters).");
            }

            var taken = await dbContext.EventPackages
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(
                    p => p.TenantId == tenantId
                         && p.Slug == normalizedExplicit
                         && (!excludePackageId.HasValue || p.Id != excludePackageId.Value),
                    cancellationToken);

            if (taken)
            {
                return SetupResult.Fail<string>(
                    StatusCodes.Status409Conflict,
                    $"A package with slug '{normalizedExplicit}' already exists for this venue.");
            }

            return SetupResult.Ok(normalizedExplicit);
        }

        var baseSlug = GenerateSlugFromName(packageName);
        var existingSlugs = await dbContext.EventPackages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId && (!excludePackageId.HasValue || p.Id != excludePackageId.Value))
            .Select(p => p.Slug)
            .ToListAsync(cancellationToken);

        var slugSet = new HashSet<string>(existingSlugs, StringComparer.OrdinalIgnoreCase);
        if (!slugSet.Contains(baseSlug))
        {
            return SetupResult.Ok(baseSlug);
        }

        for (var suffix = 2; suffix < 1000; suffix++)
        {
            var suffixText = string.Create(CultureInfo.InvariantCulture, $"-{suffix}");
            var maxBaseLen = MaxSlugLength - suffixText.Length;
            var candidate = (baseSlug.Length > maxBaseLen ? baseSlug[..maxBaseLen].TrimEnd('-') : baseSlug) + suffixText;
            if (!slugSet.Contains(candidate))
            {
                return SetupResult.Ok(candidate);
            }
        }

        return SetupResult.Ok($"{baseSlug[..Math.Min(baseSlug.Length, 60)]}-{Guid.NewGuid().ToString("N")[..8]}");
    }

    private static string? ValidatePackageRequest(
        SaveSetupPackageRequest request,
        out string trimmedName,
        out string guestTierLabel,
        out string? durationLabel,
        out string? description,
        out string priceDisplay,
        out List<string> includedSpaces,
        out List<string> features)
    {
        trimmedName = (request.Name ?? string.Empty).Trim();
        guestTierLabel = (request.GuestTierLabel ?? string.Empty).Trim();
        durationLabel = NormalizeOptional(request.DurationLabel, MaxDurationLength);
        description = NormalizeOptional(request.Description, MaxDescriptionLength);
        priceDisplay = (request.PriceDisplay ?? string.Empty).Trim();
        includedSpaces = [];
        features = [];

        if (string.IsNullOrWhiteSpace(trimmedName) || trimmedName.Length > MaxPackageNameLength)
        {
            return "Package name is required and must be 150 characters or fewer.";
        }

        if (request.PriceCents.HasValue && (request.PriceCents.Value < 0 || request.PriceCents.Value > MaxDepositCents))
        {
            return "Package price must be between $0 and $1,000,000.";
        }

        var isPublishedReal = request.IsActive && !request.IsDraft && !request.IsSample;
        if (isPublishedReal)
        {
            if (string.IsNullOrWhiteSpace(guestTierLabel))
            {
                return "Guest capacity tier (e.g. 'Up to 150 guests') is required for published packages.";
            }

            if (!request.PriceCents.HasValue && string.IsNullOrWhiteSpace(priceDisplay))
            {
                return "A package price is required before publishing as a bookable package.";
            }
        }
        else if (string.IsNullOrWhiteSpace(guestTierLabel))
        {
            guestTierLabel = "Guest count TBD";
        }

        if (guestTierLabel.Length > MaxGuestTierLength)
        {
            return "Guest tier label must be 100 characters or fewer.";
        }

        if (string.IsNullOrWhiteSpace(priceDisplay))
        {
            priceDisplay = FormatPriceDisplay(request.PriceCents);
        }

        if (priceDisplay.Length > MaxPriceDisplayLength)
        {
            return "Price display must be 100 characters or fewer.";
        }

        var spacesError = CleanStringList(request.IncludedSpaces, "IncludedSpaces", out includedSpaces);
        if (spacesError is not null)
        {
            return spacesError;
        }

        return CleanStringList(request.Features, "Features", out features);
    }

    private static string? ValidateAddOnRequest(
        SaveSetupAddOnRequest request,
        out string trimmedName,
        out string description,
        out string pricingModel)
    {
        trimmedName = (request.Name ?? string.Empty).Trim();
        description = (request.Description ?? string.Empty).Trim();
        pricingModel = (request.PricingModel ?? VendorPricingModels.Flat).Trim();

        if (string.IsNullOrWhiteSpace(trimmedName) || trimmedName.Length > MaxAddOnNameLength)
        {
            return "Add-on name is required and must be 200 characters or fewer.";
        }

        if (description.Length > MaxAddOnDescriptionLength)
        {
            return "Add-on description must be 1000 characters or fewer.";
        }

        if (!AllowedAddOnPricingModels.Contains(pricingModel))
        {
            return "PricingModel must be Flat, PerHour, PerGuest, or Quantity.";
        }

        if (request.UnitPriceCents is < 0 or > MaxDepositCents)
        {
            return "Add-on unit price must be between $0 and $1,000,000.";
        }

        return null;
    }

    private static string? CleanStringList(
        IReadOnlyList<string>? items,
        string fieldName,
        out List<string> cleaned)
    {
        cleaned = [];
        if (items is null)
        {
            return null;
        }

        foreach (var item in items)
        {
            var trimmed = item?.Trim() ?? string.Empty;
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed.Length > MaxListItemLength)
            {
                return $"Each entry in {fieldName} must be {MaxListItemLength} characters or fewer.";
            }

            cleaned.Add(trimmed);
            if (cleaned.Count > MaxListItems)
            {
                return $"{fieldName} cannot contain more than {MaxListItems} entries.";
            }
        }

        return null;
    }

    private static SetupPackageItemDto MapPackage(EventPackage entity) =>
        new(
            Id: entity.Id,
            Slug: entity.Slug,
            Name: entity.Name,
            GuestTierLabel: entity.GuestTierLabel,
            DurationLabel: entity.DurationLabel,
            Description: entity.Description,
            IncludedSpaces: DeserializeStringList(entity.IncludedSpacesJson),
            Features: DeserializeStringList(entity.FeaturesJson),
            PriceDisplay: entity.PriceDisplay,
            PriceCents: entity.PriceCents,
            SortOrder: entity.SortOrder,
            IsActive: entity.IsActive,
            IsSample: entity.IsSample,
            IsDraft: entity.IsDraft,
            IsBookable: entity.IsActive && !entity.IsSample && !entity.IsDraft);

    private static SetupAddOnItemDto MapAddOn(VenueAddOn entity) =>
        new(
            Id: entity.Id,
            Name: entity.Name,
            Description: entity.Description,
            PricingModel: entity.PricingModel,
            UnitPriceCents: entity.UnitPriceCents,
            IsSample: entity.IsSample,
            IsDraft: entity.IsDraft,
            IsActive: entity.IsActive,
            SortOrder: entity.SortOrder,
            UpdatedAtUtc: entity.UpdatedAtUtc);

    private static string FormatPriceDisplay(int? priceCents)
    {
        if (!priceCents.HasValue)
        {
            return "Pricing TBD";
        }

        var dollars = priceCents.Value / 100m;
        return priceCents.Value % 100 == 0
            ? string.Create(CultureInfo.InvariantCulture, $"${dollars:N0}")
            : string.Create(CultureInfo.InvariantCulture, $"${dollars:N2}");
    }

    private static string GenerateSlugFromName(string name)
    {
        var sb = new StringBuilder(name.Length);
        var lastWasDash = false;

        foreach (var ch in name.ToLowerInvariant())
        {
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                sb.Append(ch);
                lastWasDash = false;
            }
            else if (!lastWasDash && sb.Length > 0)
            {
                sb.Append('-');
                lastWasDash = true;
            }
        }

        var slug = sb.ToString().Trim('-');
        if (slug.Length == 0)
        {
            return "event-package";
        }

        return slug.Length <= MaxSlugLength ? slug : slug[..MaxSlugLength].TrimEnd('-');
    }

    private static TenantPaymentRules DeserializePaymentRules(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return DefaultPaymentRules;
        }

        try
        {
            return JsonSerializer.Deserialize<TenantPaymentRules>(json, JsonOptions) ?? DefaultPaymentRules;
        }
        catch (JsonException)
        {
            return DefaultPaymentRules;
        }
    }

    private static List<string> DeserializeStringList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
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

    private async Task<(bool CanEdit, string ActorRole)> ResolveWriteCapabilityAsync(
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.IsAdministrator)
        {
            return (true, AppRoles.Administrator);
        }

        if (_currentUserService.UserId is not Guid userId)
        {
            return (false, VenueMembershipRoles.ReadOnly);
        }

        var membership = await _membershipService.GetMembershipAsync(userId, tenantId, cancellationToken);
        if (membership is null)
        {
            return (false, VenueMembershipRoles.ReadOnly);
        }

        return (VenueMembershipRoles.CanWrite(membership.Role), membership.Role);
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

    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugRegex();

    [LoggerMessage(
        EventId = 11001,
        Level = LogLevel.Information,
        Message = "Saved guided event package {PackageSlug} for venue {VenueSlug} (draft={IsDraft}, sample={IsSample})")]
    private static partial void LogPackageSaved(
        ILogger logger,
        string venueSlug,
        string packageSlug,
        bool isDraft,
        bool isSample);

    [LoggerMessage(
        EventId = 11002,
        Level = LogLevel.Information,
        Message = "Deleted guided event package {PackageId} for tenant {TenantId}")]
    private static partial void LogPackageDeleted(ILogger logger, Guid tenantId, Guid packageId);

    [LoggerMessage(
        EventId = 11003,
        Level = LogLevel.Information,
        Message = "Updated deposit rules for venue {VenueSlug} (depositCents={DepositAmountCents}, balanceDueDays={BalanceDueDays})")]
    private static partial void LogPaymentRulesUpdated(
        ILogger logger,
        string venueSlug,
        int depositAmountCents,
        int balanceDueDays);

    [LoggerMessage(
        EventId = 11004,
        Level = LogLevel.Information,
        Message = "Saved venue extra '{AddOnName}' ({PricingModel}) for tenant {TenantId}")]
    private static partial void LogAddOnSaved(
        ILogger logger,
        Guid tenantId,
        string addOnName,
        string pricingModel);

    [LoggerMessage(
        EventId = 11005,
        Level = LogLevel.Information,
        Message = "Deleted venue extra {AddOnId} for tenant {TenantId}")]
    private static partial void LogAddOnDeleted(ILogger logger, Guid tenantId, Guid addOnId);
}
