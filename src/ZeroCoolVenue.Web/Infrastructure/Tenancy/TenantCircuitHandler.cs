using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using ZeroCoolVenue.Shared.UI.Features.Localization;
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
    private bool _languageInitialized;

    public TenantCircuitHandler(
        ITenantContext tenantContext,
        ITenantHostResolver hostResolver,
        NavigationManager navigationManager,
        IHttpContextAccessor httpContextAccessor,
        AuthenticationStateProvider authenticationStateProvider,
        ICircuitUserAccessor circuitUserAccessor,
        ILanguageContext? languageContext = null,
        ILocalizationService? localizationService = null,
        IUiStringLocalizer? uiStringLocalizer = null)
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

        await EnsureCircuitLanguageAsync(cancellationToken);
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
