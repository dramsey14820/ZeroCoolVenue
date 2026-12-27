using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web.Features.Auth;

namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

public sealed class TenantCircuitHandler : CircuitHandler
{
    private readonly ITenantContext _tenantContext;
    private readonly ITenantHostResolver _hostResolver;
    private readonly NavigationManager _navigationManager;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly AuthenticationStateProvider _authenticationStateProvider;
    private readonly ICircuitUserAccessor _circuitUserAccessor;
    private readonly ILanguageContext? _languageContext;
    private readonly ILocalizationService? _localizationService;
    private readonly IUiStringLocalizer? _uiStringLocalizer;
    private readonly ITenantResolver? _tenantResolver;
    private readonly IVenueMembershipService? _membershipService;
    private bool _languageInitialized;
    private bool _venueOverrideChecked;

    public TenantCircuitHandler(
        ITenantContext tenantContext,
        ITenantHostResolver hostResolver,
        NavigationManager navigationManager,
        IHttpContextAccessor httpContextAccessor,
        AuthenticationStateProvider authenticationStateProvider,
        ICircuitUserAccessor circuitUserAccessor,
        ILanguageContext? languageContext = null,
        ILocalizationService? localizationService = null,
        IUiStringLocalizer? uiStringLocalizer = null,
        ITenantResolver? tenantResolver = null,
        IVenueMembershipService? membershipService = null)
    {
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(hostResolver);
        ArgumentNullException.ThrowIfNull(navigationManager);
        ArgumentNullException.ThrowIfNull(httpContextAccessor);
        ArgumentNullException.ThrowIfNull(authenticationStateProvider);
        ArgumentNullException.ThrowIfNull(circuitUserAccessor);

        _tenantContext = tenantContext;
        _hostResolver = hostResolver;
        _navigationManager = navigationManager;
        _httpContextAccessor = httpContextAccessor;
        _authenticationStateProvider = authenticationStateProvider;
        _circuitUserAccessor = circuitUserAccessor;
        _languageContext = languageContext;
        _localizationService = localizationService;
        _uiStringLocalizer = uiStringLocalizer;
        _tenantResolver = tenantResolver;
        _membershipService = membershipService;
    }

    public override async Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        await EnsureCircuitContextAsync(cancellationToken);
        await base.OnCircuitOpenedAsync(circuit, cancellationToken);
    }

    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(
        Func<CircuitInboundActivityContext, Task> next)
    {
        ArgumentNullException.ThrowIfNull(next);

        return async context =>
        {
            await EnsureCircuitContextAsync(CancellationToken.None);
            await next(context);
        };
    }

    private async Task EnsureCircuitContextAsync(CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved && !_tenantContext.IsPlatformRoot)
        {
            var host = ResolveCircuitHost();
            if (!string.IsNullOrWhiteSpace(host))
            {
                var resolution = await _hostResolver.ResolveAsync(host, cancellationToken);
                if (resolution.IsPlatformRoot)
                {
                    _tenantContext.SetPlatformRoot();
                }
                else if (resolution.Tenant is not null)
                {
                    _tenantContext.SetTenant(resolution.Tenant);
                }
            }
        }

        if (_circuitUserAccessor.User is null)
        {
            var authState = await _authenticationStateProvider.GetAuthenticationStateAsync();
            _circuitUserAccessor.User = authState.User;
        }

        await EnsureCircuitAdminVenueOverrideAsync(cancellationToken);
        await EnsureCircuitLanguageAsync(cancellationToken);
    }

    private async Task EnsureCircuitAdminVenueOverrideAsync(CancellationToken cancellationToken)
    {
        if (_venueOverrideChecked || _tenantResolver is null || _membershipService is null)
        {
            return;
        }

        var fullUri = ResolveCircuitUri();
        var path = ResolveCircuitPath();
        if (string.IsNullOrWhiteSpace(fullUri) || string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        _venueOverrideChecked = true;

        if (!AdminVenueUrlHelper.IsAdminUiPath(path) || !AdminVenueUrlHelper.HasVenueQueryParameter(fullUri))
        {
            return;
        }

        var user = _circuitUserAccessor.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            return;
        }

        if (!AdminVenueUrlHelper.TryGetRequestedVenueSlug(fullUri, out var slug))
        {
            _tenantContext.ClearTenant();
            return;
        }

        var targetTenant = await _tenantResolver.ResolveBySlugAsync(slug, cancellationToken);
        if (targetTenant is null || !targetTenant.IsActive)
        {
            _tenantContext.ClearTenant();
            return;
        }

        var isGlobalAdmin = user.IsInRole(AppRoles.Administrator)
            && !user.HasClaim(c => c.Type == AppClaimTypes.TenantId);

        var hasAccess = isGlobalAdmin;
        if (!hasAccess)
        {
            var userIdClaim = user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (Guid.TryParse(userIdClaim, out var userId))
            {
                hasAccess = await _membershipService.HasAccessAsync(
                    userId,
                    targetTenant.TenantId,
                    VenueMembershipRoles.ReadOnly,
                    cancellationToken);
            }
        }

        if (hasAccess)
        {
            _tenantContext.SetTenant(targetTenant);
        }
        else
        {
            _tenantContext.ClearTenant();
        }
    }

    private string? ResolveCircuitUri()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(_navigationManager.Uri))
            {
                return _navigationManager.Uri;
            }
        }
        catch (InvalidOperationException)
        {
            // NavigationManager may not yet be initialized when OnCircuitOpenedAsync fires.
        }

        var req = _httpContextAccessor.HttpContext?.Request;
        return req is null ? null : $"{req.Path}{req.QueryString}";
    }

    private async Task EnsureCircuitLanguageAsync(CancellationToken cancellationToken)
    {
        if (_languageContext is null
            || _localizationService is null
            || !_tenantContext.IsResolved
            || !_tenantContext.TenantId.HasValue)
        {
            return;
        }

        if (_languageInitialized)
        {
            LanguageResolutionMiddleware.ApplyThreadCulture(_languageContext.CurrentCultureCode);
            return;
        }

        var relativePath = ResolveCircuitPath();
        if (relativePath is null)
        {
            return;
        }

        var enabledResult = await _localizationService.GetTenantEnabledLanguagesAsync(
            _tenantContext.TenantId.Value,
            cancellationToken);

        var enabledLanguages = enabledResult.Succeeded && enabledResult.Value is { Count: > 0 }
            ? enabledResult.Value
            : [LanguageContext.DefaultEnglishLanguage];

        var parsed = LocalizationPathHelper.ParsePath(relativePath, enabledLanguages);
        _languageContext.SetLanguage(parsed.Language, enabledLanguages, isInvalidLanguagePrefix: false);
        LanguageResolutionMiddleware.ApplyThreadCulture(parsed.Language.CultureCode);
        if (_uiStringLocalizer is not null)
        {
            await _uiStringLocalizer.PreloadAsync(cancellationToken);
        }

        _languageInitialized = true;
    }

    private string? ResolveCircuitPath()
    {
        try
        {
            if (Uri.TryCreate(_navigationManager.Uri, UriKind.Absolute, out var uri))
            {
                return uri.AbsolutePath;
            }
        }
        catch (InvalidOperationException)
        {
            // NavigationManager may not yet be initialized when OnCircuitOpenedAsync fires.
        }

        return _httpContextAccessor.HttpContext?.Request.Path.Value;
    }

    private string? ResolveCircuitHost()
    {
        try
        {
            if (Uri.TryCreate(_navigationManager.BaseUri, UriKind.Absolute, out var baseUri)
                && !string.IsNullOrWhiteSpace(baseUri.Host))
            {
                return baseUri.Host;
            }
        }
        catch (InvalidOperationException)
        {
            // NavigationManager may not yet be initialized when OnCircuitOpenedAsync fires.
        }

        return _httpContextAccessor.HttpContext?.Request.Host.Host;
    }
}
