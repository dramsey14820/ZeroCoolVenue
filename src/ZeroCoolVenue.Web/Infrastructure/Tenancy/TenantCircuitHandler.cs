using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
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

    public TenantCircuitHandler(
        ITenantContext tenantContext,
        ITenantHostResolver hostResolver,
        NavigationManager navigationManager,
        IHttpContextAccessor httpContextAccessor,
        AuthenticationStateProvider authenticationStateProvider,
        ICircuitUserAccessor circuitUserAccessor)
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
