using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.SitePublishing;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web.Features.Auth;
using ZeroCoolVenue.Web.Features.SitePublishing;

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
    private readonly ISitePreviewContext? _sitePreviewContext;
    private readonly IAuthorizationService? _authorizationService;
    private readonly ISitePublishingService? _sitePublishingService;
    private bool _languageInitialized;
    private bool _venueOverrideChecked;
    private bool _previewInitialized;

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
        IVenueMembershipService? membershipService = null,
        ISitePreviewContext? sitePreviewContext = null,
        IAuthorizationService? authorizationService = null,
        ISitePublishingService? sitePublishingService = null)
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
        _sitePreviewContext = sitePreviewContext;
        _authorizationService = authorizationService;
        _sitePublishingService = sitePublishingService;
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
        await EnsureCircuitSitePreviewAsync(cancellationToken);
        await EnsureCircuitLanguageAsync(cancellationToken);
    }

    private async Task EnsureCircuitSitePreviewAsync(CancellationToken cancellationToken)
    {
        if (_previewInitialized
            || _sitePreviewContext is null
            || _authorizationService is null
            || _sitePublishingService is null
            || !_tenantContext.IsResolved
            || _tenantContext.IsPlatformRoot
            || !_tenantContext.TenantId.HasValue)
        {
            return;
        }

        _previewInitialized = true;

        var fullUri = ResolveCircuitUri();
        var previewRequested = IsCircuitPreviewRequested(fullUri, _httpContextAccessor.HttpContext?.Request);
        if (!previewRequested)
        {
            return;
        }

        var user = _circuitUserAccessor.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            return;
        }

        var authResult = await _authorizationService.AuthorizeAsync(
            user,
            resource: null,
            policyName: AppPolicies.RequireVenueReadOnly);

        if (!authResult.Succeeded)
        {
            return;
        }

        var tenantId = _tenantContext.TenantId.Value;
        var draftSnapshot = await _sitePublishingService.GetAuthorizedDraftSnapshotAsync(tenantId, cancellationToken);
        if (draftSnapshot is not null)
        {
            var draftTheme = SitePublishingService.BuildDraftThemeSnapshot(draftSnapshot);
            var draftHomePage = SitePublishingService.BuildDraftHomePageResponse(
                tenantId,
                _tenantContext.Slug ?? string.Empty,
                draftSnapshot);
            _sitePreviewContext.SetPreview(draftSnapshot, draftTheme, draftHomePage);
        }
        else
        {
            _sitePreviewContext.SetPreview(null, null, null);
        }
    }

    private static bool IsCircuitPreviewRequested(string? fullUri, HttpRequest? initialRequest)
    {
        if (!string.IsNullOrWhiteSpace(fullUri))
        {
            var queryStart = fullUri.IndexOf('?');
            if (queryStart >= 0 && queryStart < fullUri.Length - 1)
            {
                var query = fullUri[(queryStart + 1)..];
                var fragmentStart = query.IndexOf('#');
                if (fragmentStart >= 0)
                {
                    query = query[..fragmentStart];
                }

                foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    var eq = pair.IndexOf('=');
                    if (eq <= 0)
                    {
                        continue;
                    }

                    var key = pair[..eq].Trim();
                    if (!string.Equals(key, SitePublishingConstants.PreviewQueryParam, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var val = pair[(eq + 1)..].Trim();
                    if (string.Equals(val, "false", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(val, "0", StringComparison.Ordinal))
                    {
                        return false;
                    }

                    if (string.Equals(val, "true", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(val, "1", StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }
        }

        return initialRequest is not null
            && initialRequest.Cookies.TryGetValue(SitePublishingConstants.PreviewCookieName, out var cookieVal)
            && string.Equals(cookieVal?.Trim(), "1", StringComparison.Ordinal);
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
