# Repository Map (Auto-Generated)

> Compact signature-only index for Stage 2 slice planning. Regenerate after commits via `.\.ai\update-repo-map.ps1`.

## C# Types & Interfaces
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/AuthConstants.cs`: public static class AppRoles; public static class AppPolicies; public static class AppClaimTypes
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/AuthModels.cs`: public sealed record RegisterCustomerRequest(; public sealed record LoginRequest(; public sealed record AuthUserResponse(; public sealed record AuthResult(; public interface IAuthService; public interface ICurrentUserService
- `src/ZeroCoolVenue.Shared.UI/Features/Theming/ITenantThemeService.cs`: public interface ITenantThemeService
- `src/ZeroCoolVenue.Shared.UI/Features/Theming/TenantThemeSnapshot.cs`: public sealed record TenantThemeSnapshot(
- `src/ZeroCoolVenue.Web/Features/Auth/AuthEndpoints.cs`: public static class AuthEndpoints
- `src/ZeroCoolVenue.Web/Features/Auth/AuthService.cs`: public sealed class AuthService : IAuthService
- `src/ZeroCoolVenue.Web/Features/Auth/HttpCurrentUserService.cs`: public sealed class HttpCurrentUserService : ICurrentUserService
- `src/ZeroCoolVenue.Web/Features/Health/GetHealth/HealthEndpoint.cs`: public sealed record HealthResponse(; public static class HealthEndpoint
- `src/ZeroCoolVenue.Web/Features/Theming/DefaultTenantThemeService.cs`: public sealed class DefaultTenantThemeService : ITenantThemeService
- `src/ZeroCoolVenue.Web/Features/Theming/TenantContextThemeService.cs`: public sealed class TenantContextThemeService : ITenantThemeService
- `src/ZeroCoolVenue.Web/Infrastructure/Identity/ApplicationUserClaimsPrincipalFactory.cs`: public sealed class ApplicationUserClaimsPrincipalFactory(
- `src/ZeroCoolVenue.Web/Infrastructure/Identity/IdentitySeeder.cs`: public static class IdentitySeeder
- `src/ZeroCoolVenue.Web/Infrastructure/Identity/SameTenantGuard.cs`: public sealed class SameTenantRequirement : IAuthorizationRequirement;; public sealed class SameTenantAuthorizationHandler : AuthorizationHandler<SameTenantRequirement>
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`: public class AppDbContext : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/ApplicationUser.cs`: public sealed class ApplicationUser : IdentityUser<Guid>
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/Tenant.cs`: public sealed class Tenant
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/TenantDomain.cs`: public sealed class TenantDomain
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/OasisGrandHallSeeder.cs`: public static class OasisGrandHallSeeder
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/ITenantContext.cs`: public interface ITenantContext
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/ITenantEntity.cs`: public interface ITenantEntity
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/ITenantResolver.cs`: public interface ITenantResolver
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantContext.cs`: public sealed class TenantContext : ITenantContext
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantResolutionMiddleware.cs`: public sealed class TenantResolutionMiddleware
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantResolver.cs`: public sealed class TenantResolver : ITenantResolver
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantSettingsModels.cs`: public sealed record TenantThemeConfig(; public sealed record TenantBookingRules(; public sealed record TenantPaymentRules(; public sealed record ResolvedTenant(; public sealed class TenancyOptions
- `src/ZeroCoolVenue.Web/Program.cs`: public class Program
- `tests/ZeroCoolVenue.Tests/Features/Auth/AuthFlowAndCrossTenantTests.cs`: public sealed class AuthFlowAndCrossTenantTests : IAsyncLifetime, IAsyncDisposable
- `tests/ZeroCoolVenue.Tests/Features/Health/GetHealth/HealthEndpointTests.cs`: public sealed class HealthEndpointTests
- `tests/ZeroCoolVenue.Tests/Features/Storefront/Home/HomeTests.cs`: public sealed class HomeTests : TestContext
- `tests/ZeroCoolVenue.Tests/Infrastructure/Identity/AuthorizationGuardTests.cs`: public sealed class AuthorizationGuardTests
- `tests/ZeroCoolVenue.Tests/Infrastructure/Persistence/TenantIsolationAndSeedTests.cs`: public sealed class TenantIsolationAndSeedTests
- `tests/ZeroCoolVenue.Tests/Infrastructure/Tenancy/TenantResolutionTests.cs`: public sealed class TenantResolutionTests : IAsyncLifetime, IAsyncDisposable
- `tests/ZeroCoolVenue.Tests/Layout/MainLayoutTests.cs`: public sealed class MainLayoutTests : TestContext

## Razor Components
- `src/ZeroCoolVenue.Shared.UI/_Imports.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/AccessDenied.razor`: @page "/access-denied"
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/Login.razor`: @page "/login" | @inject IAuthService AuthService | @inject NavigationManager NavigationManager
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/Register.razor`: @page "/register" | @inject IAuthService AuthService | @inject NavigationManager NavigationManager
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/Home.razor`: @page "/" | @inject ITenantThemeService TenantThemeService
- `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`: @inject ITenantThemeService TenantThemeService
- `src/ZeroCoolVenue.Web/Components/_Imports.razor`
- `src/ZeroCoolVenue.Web/Components/App.razor`
- `src/ZeroCoolVenue.Web/Components/Routes.razor`

## SQL Schema
- *(none yet)*

