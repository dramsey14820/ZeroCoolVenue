using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Reviews;

public sealed class ReviewSettingsService : IReviewSettingsService
{
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUser;
    private readonly IVenueMembershipService _membershipService;
    private readonly ReviewPolicyOptions _policyOptions;
    private readonly TimeProvider _timeProvider;

    public ReviewSettingsService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUser,
        IVenueMembershipService membershipService,
        IOptions<ReviewPolicyOptions> policyOptions,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUser = currentUser;
        _membershipService = membershipService;
        _policyOptions = policyOptions.Value;
        _timeProvider = timeProvider;
    }

    public async Task<ReviewResult<VenueReviewSettingsResponse>> GetSettingsAsync(
        CancellationToken cancellationToken = default)
    {
        var authResult = await AuthorizeAsync(requireWrite: false, cancellationToken);
        if (!authResult.Succeeded)
        {
            return ReviewResult.Fail<VenueReviewSettingsResponse>(authResult.StatusCode, authResult.ErrorMessage!);
        }

        var tenantId = _tenantContext.TenantId!.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var entity = await dbContext.VenueReviewSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId, cancellationToken);

        return ReviewResult.Ok(MapResponse(tenantId, entity));
    }

    public async Task<ReviewResult<VenueReviewSettingsResponse>> UpdateSettingsAsync(
        UpdateVenueReviewSettingsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var authResult = await AuthorizeAsync(requireWrite: true, cancellationToken);
        if (!authResult.Succeeded)
        {
            return ReviewResult.Fail<VenueReviewSettingsResponse>(authResult.StatusCode, authResult.ErrorMessage!);
        }

        var validationError = ValidateRequest(request);
        if (validationError is not null)
        {
            return ReviewResult.Fail<VenueReviewSettingsResponse>(StatusCodes.Status400BadRequest, validationError);
        }

        var tenantId = _tenantContext.TenantId!.Value;
        var now = _timeProvider.GetUtcNow();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var existing = await dbContext.VenueReviewSettings
            .FirstOrDefaultAsync(s => s.TenantId == tenantId, cancellationToken);

        var previousEnabled = existing?.Enabled ?? false;

        if (existing is null)
        {
            existing = new VenueReviewSettings
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                CreatedAtUtc = now
            };
            dbContext.VenueReviewSettings.Add(existing);
        }

        existing.Enabled = request.Enabled;
        existing.RequestDelayDays = request.RequestDelayDays;
        existing.ReminderEnabled = request.ReminderEnabled;
        existing.ReminderDelayDays = request.ReminderDelayDays;
        existing.TokenExpiryDays = request.TokenExpiryDays;
        existing.AutoPublish = request.AutoPublish;
        existing.PhotosAllowed = request.PhotosAllowed;
        existing.HideWhenEmpty = request.HideWhenEmpty;
        existing.ShowAggregateRating = request.ShowAggregateRating;
        existing.ShowRatingDistribution = request.ShowRatingDistribution;
        existing.UpdatedByUserId = _currentUser.UserId;
        existing.UpdatedAtUtc = now;

        var auditMetadata = JsonSerializer.Serialize(new
        {
            request.Enabled,
            request.RequestDelayDays,
            request.ReminderEnabled,
            request.ReminderDelayDays,
            request.TokenExpiryDays,
            request.AutoPublish,
            request.PhotosAllowed,
            request.HideWhenEmpty,
            request.ShowAggregateRating,
            request.ShowRatingDistribution
        });

        dbContext.ReviewAuditEntries.Add(new ReviewAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUser.UserId,
            ActorRole = authResult.ActorRole!,
            Action = ReviewAuditActions.SettingsUpdated,
            FromStatus = previousEnabled ? "Enabled" : "Disabled",
            ToStatus = request.Enabled ? "Enabled" : "Disabled",
            Summary = request.Enabled
                ? $"Review settings saved (enabled, T+{request.RequestDelayDays}d request)."
                : "Review settings saved (disabled).",
            MetadataJson = auditMetadata,
            CreatedAtUtc = now
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        return ReviewResult.Ok(MapResponse(tenantId, existing));
    }

    private string? ValidateRequest(UpdateVenueReviewSettingsRequest request)
    {
        if (request.RequestDelayDays < _policyOptions.MinRequestDelayDays
            || request.RequestDelayDays > _policyOptions.MaxRequestDelayDays)
        {
            return $"RequestDelayDays must be between {_policyOptions.MinRequestDelayDays} and {_policyOptions.MaxRequestDelayDays}.";
        }

        if (request.TokenExpiryDays < _policyOptions.MinTokenExpiryDays
            || request.TokenExpiryDays > _policyOptions.MaxTokenExpiryDays)
        {
            return $"TokenExpiryDays must be between {_policyOptions.MinTokenExpiryDays} and {_policyOptions.MaxTokenExpiryDays}.";
        }

        if (request.ReminderEnabled)
        {
            if (request.ReminderDelayDays <= request.RequestDelayDays)
            {
                return "ReminderDelayDays must be greater than RequestDelayDays when reminders are enabled.";
            }

            if (request.ReminderDelayDays >= request.TokenExpiryDays)
            {
                return "ReminderDelayDays must be less than TokenExpiryDays when reminders are enabled.";
            }
        }
        else if (request.ReminderDelayDays < 0 || request.ReminderDelayDays > _policyOptions.MaxTokenExpiryDays)
        {
            return $"ReminderDelayDays must be between 0 and {_policyOptions.MaxTokenExpiryDays}.";
        }

        return null;
    }

    private async Task<(bool Succeeded, int StatusCode, string? ErrorMessage, string? ActorRole)> AuthorizeAsync(
        bool requireWrite,
        CancellationToken cancellationToken)
    {
        if (!_currentUser.IsAuthenticated || !_currentUser.UserId.HasValue)
        {
            return (false, StatusCodes.Status401Unauthorized, "Authentication is required.", null);
        }

        if (!_tenantContext.TenantId.HasValue)
        {
            return (false, StatusCodes.Status400BadRequest, "An active venue context is required.", null);
        }

        if (_currentUser.IsInRole(AppRoles.Vendor) || _currentUser.IsInRole(AppRoles.VenueCustomer))
        {
            return (false, StatusCodes.Status403Forbidden, "You do not have permission to access venue review settings.", null);
        }

        if (_currentUser.IsAdministrator)
        {
            return (true, StatusCodes.Status200OK, null, AppRoles.Administrator);
        }

        var membership = await _membershipService.GetMembershipAsync(
            _currentUser.UserId.Value,
            _tenantContext.TenantId.Value,
            cancellationToken);

        if (membership is null || !membership.IsActive || !VenueMembershipRoles.CanRead(membership.Role))
        {
            return (false, StatusCodes.Status403Forbidden, "You do not have access to this venue.", null);
        }

        if (requireWrite && !VenueMembershipRoles.MeetsMinimum(membership.Role, VenueMembershipRoles.Manager))
        {
            return (false, StatusCodes.Status403Forbidden, "Manager or Owner role is required to update review settings.", null);
        }

        return (true, StatusCodes.Status200OK, null, membership.Role);
    }

    private VenueReviewSettingsResponse MapResponse(Guid tenantId, VenueReviewSettings? entity)
    {
        if (entity is null)
        {
            return new VenueReviewSettingsResponse(
                TenantId: tenantId,
                IsPersisted: false,
                Enabled: false,
                RequestDelayDays: _policyOptions.DefaultRequestDelayDays,
                ReminderEnabled: true,
                ReminderDelayDays: _policyOptions.DefaultReminderDelayDays,
                TokenExpiryDays: _policyOptions.DefaultTokenExpiryDays,
                AutoPublish: _policyOptions.DefaultAutoPublish,
                PhotosAllowed: false,
                HideWhenEmpty: _policyOptions.DefaultHideWhenEmpty,
                ShowAggregateRating: true,
                ShowRatingDistribution: true,
                MinRequestDelayDays: _policyOptions.MinRequestDelayDays,
                MaxRequestDelayDays: _policyOptions.MaxRequestDelayDays,
                MinTokenExpiryDays: _policyOptions.MinTokenExpiryDays,
                MaxTokenExpiryDays: _policyOptions.MaxTokenExpiryDays,
                RetentionMonths: _policyOptions.RetentionMonths,
                UpdatedAtUtc: null);
        }

        return new VenueReviewSettingsResponse(
            TenantId: entity.TenantId,
            IsPersisted: true,
            Enabled: entity.Enabled,
            RequestDelayDays: entity.RequestDelayDays,
            ReminderEnabled: entity.ReminderEnabled,
            ReminderDelayDays: entity.ReminderDelayDays,
            TokenExpiryDays: entity.TokenExpiryDays,
            AutoPublish: entity.AutoPublish,
            PhotosAllowed: entity.PhotosAllowed,
            HideWhenEmpty: entity.HideWhenEmpty,
            ShowAggregateRating: entity.ShowAggregateRating,
            ShowRatingDistribution: entity.ShowRatingDistribution,
            MinRequestDelayDays: _policyOptions.MinRequestDelayDays,
            MaxRequestDelayDays: _policyOptions.MaxRequestDelayDays,
            MinTokenExpiryDays: _policyOptions.MinTokenExpiryDays,
            MaxTokenExpiryDays: _policyOptions.MaxTokenExpiryDays,
            RetentionMonths: _policyOptions.RetentionMonths,
            UpdatedAtUtc: entity.UpdatedAtUtc);
    }
}
