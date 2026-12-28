using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;

namespace ZeroCoolVenue.Web.Features.Auth;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/auth");

        group.MapPost("/register", async (
            RegisterCustomerRequest request,
            IAuthService authService,
            CancellationToken cancellationToken) =>
        {
            var result = await authService.RegisterCustomerAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Registration failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Created("/api/auth/me", result.User);
        }).AllowAnonymous();

        group.MapPost("/login", async (
            LoginRequest request,
            IAuthService authService,
            CancellationToken cancellationToken) =>
        {
            var result = await authService.LoginAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "Authentication failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            if (result.RequiresMfa)
            {
                return Results.Ok(new MfaLoginChallengeResponse(
                    RequiresMfa: true,
                    ChallengeToken: result.MfaChallengeToken ?? string.Empty,
                    AvailableMethods: result.AvailableMfaMethods ?? [],
                    DefaultMethod: result.DefaultMfaMethod ?? MfaMethods.Authenticator,
                    MaskedEmail: result.MfaMaskedEmail,
                    MaskedPhoneNumber: result.MfaMaskedPhoneNumber));
            }

            return Results.Ok(result.User);
        }).AllowAnonymous();

        group.MapPost("/logout", async (
            IAuthService authService,
            CancellationToken cancellationToken) =>
        {
            await authService.LogoutAsync(cancellationToken);
            return Results.Ok();
        }).AllowAnonymous();

        endpoints.MapPost("/logout", async (
            IAuthService authService,
            CancellationToken cancellationToken) =>
        {
            await authService.LogoutAsync(cancellationToken);
            return Results.LocalRedirect("/");
        }).AllowAnonymous();

        group.MapGet("/me", (ICurrentUserService currentUser) =>
        {
            if (!currentUser.IsAuthenticated || !currentUser.UserId.HasValue)
            {
                return Results.Unauthorized();
            }

            var response = new AuthUserResponse(
                currentUser.UserId.Value,
                currentUser.Email ?? string.Empty,
                currentUser.FullName ?? string.Empty,
                currentUser.TenantId,
                currentUser.Roles.ToArray());

            return Results.Ok(response);
        }).RequireAuthorization(AppPolicies.RequireTenantAccess);

        group.MapGet("/venues", async (
            IAdminVenueContextService adminVenueContext,
            CancellationToken cancellationToken) =>
        {
            var state = await adminVenueContext.GetAdminVenueContextAsync(cancellationToken);
            return Results.Ok(state);
        }).RequireAuthorization();

        return endpoints;
    }
}
