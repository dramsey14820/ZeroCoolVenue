# Repository Map (Auto-Generated)

> Compact signature-only index for Stage 2 slice planning. Regenerate after commits via `.\.ai\update-repo-map.ps1`.

## C# Types & Interfaces
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/AuthConstants.cs`: public static class AppRoles; public static class AppPolicies; public static class AppClaimTypes
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/AuthModels.cs`: public sealed record RegisterCustomerRequest(; public sealed record LoginRequest(; public sealed record AuthUserResponse(; public sealed record AuthResult(; public interface IAuthService; public interface ICurrentUserService
- `src/ZeroCoolVenue.Shared.UI/Features/Gallery/GalleryModels.cs`: public static class MediaStorageProviders; public sealed record GalleryMediaItemResponse(; public sealed record UploadGalleryMediaRequest(; public sealed record UpdateGalleryMediaRequest(; public sealed record StorageProviderConfigResponse(; public sealed record UpdateStorageProviderConfigRequest(; public sealed record GalleryResult(bool Succeeded, int StatusCode, string? ErrorMessage); public sealed record GalleryResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);; public interface IGalleryMediaService
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/PlatformAdminModels.cs`: public sealed record TenantDomainResponse(Guid Id, string HostName, bool IsPrimary, bool SslVerified);; public sealed record TenantSummaryResponse(; public sealed record TenantDetailResponse(; public sealed record PlatformOverviewResponse(; public sealed record ProvisionTenantRequest(; public sealed record UpdateTenantRequest(; public sealed record SetTenantStatusRequest(bool IsActive);; public sealed record AddTenantDomainRequest(string HostName, bool IsPrimary = false, bool SslVerified = false);; public sealed record PlatformResult(bool Succeeded, int StatusCode, string? ErrorMessage); public sealed record PlatformResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);; public interface IPlatformAdminService
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/StorefrontModels.cs`: public sealed record VenueSpaceResponse(; public sealed record UpsertVenueSpaceRequest(; public sealed record EventPackageResponse(; public sealed record UpsertEventPackageRequest(; public sealed record StorefrontVenueProfileResponse(; public sealed record StorefrontSnapshotResponse(; public sealed record StorefrontResult(bool Succeeded, int StatusCode, string? ErrorMessage); public sealed record StorefrontResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);; public interface IStorefrontCatalogService
- `src/ZeroCoolVenue.Shared.UI/Features/Theming/ITenantThemeService.cs`: public interface ITenantThemeService
- `src/ZeroCoolVenue.Shared.UI/Features/Theming/TenantThemeSnapshot.cs`: public sealed record TenantThemeSnapshot(
- `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminModels.cs`: public sealed record VenueBrandingDto(; public sealed record VenueBookingRulesDto(; public sealed record VenuePaymentRulesDto(; public sealed record VenueSettingsResponse(; public sealed record UpdateVenueSettingsRequest(; public sealed record VenueTeamMemberResponse(; public sealed record VenueTeamResponse(; public sealed record AddVenueAdminRequest(; public sealed record SetVenueAdminStatusRequest(bool IsActive);; public sealed record VenueAdminResult(bool Succeeded, int StatusCode, string? ErrorMessage); public sealed record VenueAdminResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);; public interface IVenueAdminService
- `src/ZeroCoolVenue.Web/Features/Auth/AuthEndpoints.cs`: public static class AuthEndpoints
- `src/ZeroCoolVenue.Web/Features/Auth/AuthService.cs`: public sealed class AuthService : IAuthService
- `src/ZeroCoolVenue.Web/Features/Auth/HttpCurrentUserService.cs`: public sealed class HttpCurrentUserService : ICurrentUserService
- `src/ZeroCoolVenue.Web/Features/Gallery/GalleryEndpoints.cs`: public static class GalleryEndpoints
- `src/ZeroCoolVenue.Web/Features/Gallery/GalleryMediaService.cs`: public sealed partial class GalleryMediaService : IGalleryMediaService
- `src/ZeroCoolVenue.Web/Features/Health/GetHealth/HealthEndpoint.cs`: public sealed record HealthResponse(; public static class HealthEndpoint
- `src/ZeroCoolVenue.Web/Features/PlatformAdmin/PlatformAdminEndpoints.cs`: public static class PlatformAdminEndpoints
- `src/ZeroCoolVenue.Web/Features/PlatformAdmin/PlatformAdminService.cs`: public sealed partial class PlatformAdminService : IPlatformAdminService
- `src/ZeroCoolVenue.Web/Features/Storefront/StorefrontCatalogService.cs`: public sealed partial class StorefrontCatalogService : IStorefrontCatalogService
- `src/ZeroCoolVenue.Web/Features/Storefront/StorefrontEndpoints.cs`: public static class StorefrontEndpoints
- `src/ZeroCoolVenue.Web/Features/Theming/DefaultTenantThemeService.cs`: public sealed class DefaultTenantThemeService : ITenantThemeService
- `src/ZeroCoolVenue.Web/Features/Theming/TenantContextThemeService.cs`: public sealed class TenantContextThemeService : ITenantThemeService
- `src/ZeroCoolVenue.Web/Features/VenueAdmin/VenueAdminEndpoints.cs`: public static class VenueAdminEndpoints
- `src/ZeroCoolVenue.Web/Features/VenueAdmin/VenueAdminService.cs`: public sealed partial class VenueAdminService : IVenueAdminService
- `src/ZeroCoolVenue.Web/Infrastructure/Identity/ApplicationUserClaimsPrincipalFactory.cs`: public sealed class ApplicationUserClaimsPrincipalFactory(
- `src/ZeroCoolVenue.Web/Infrastructure/Identity/IdentitySeeder.cs`: public static class IdentitySeeder
- `src/ZeroCoolVenue.Web/Infrastructure/Identity/SameTenantGuard.cs`: public sealed class SameTenantRequirement : IAuthorizationRequirement;; public sealed class SameTenantAuthorizationHandler : AuthorizationHandler<SameTenantRequirement>
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`: public class AppDbContext : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/ApplicationUser.cs`: public sealed class ApplicationUser : IdentityUser<Guid>
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/EventPackage.cs`: public sealed class EventPackage : ITenantEntity
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/GalleryMedia.cs`: public sealed class GalleryMedia : ITenantEntity
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/Tenant.cs`: public sealed class Tenant
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/TenantDomain.cs`: public sealed class TenantDomain
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VenueSpace.cs`: public sealed class VenueSpace : ITenantEntity
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/OasisGrandHallSeeder.cs`: public static class OasisGrandHallSeeder
- `src/ZeroCoolVenue.Web/Infrastructure/Providers/Storage/AzureBlobMediaStorageProvider.cs`: public sealed class AzureBlobMediaStorageProvider : IMediaStorageProvider
- `src/ZeroCoolVenue.Web/Infrastructure/Providers/Storage/LocalDiskMediaStorageProvider.cs`: public sealed class LocalDiskMediaStorageProvider : IMediaStorageProvider
- `src/ZeroCoolVenue.Web/Infrastructure/Providers/Storage/MediaStorageContracts.cs`: public sealed record MediaStorageUploadRequest(; public sealed record MediaStorageUploadResult(; public sealed record TenantStorageConfig(; public sealed class MediaStorageOptions; public interface IMediaStorageProvider; public interface IMediaStorageProviderFactory; public static partial class MediaStorageKeyBuilder
- `src/ZeroCoolVenue.Web/Infrastructure/Providers/Storage/MediaStorageProviderFactory.cs`: public sealed class MediaStorageProviderFactory : IMediaStorageProviderFactory
- `src/ZeroCoolVenue.Web/Infrastructure/Providers/Storage/S3CompatibleMediaStorageProvider.cs`: public sealed class S3CompatibleMediaStorageProvider : IMediaStorageProvider
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/ITenantContext.cs`: public interface ITenantContext
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/ITenantEntity.cs`: public interface ITenantEntity
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/ITenantResolver.cs`: public interface ITenantResolver
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantContext.cs`: public sealed class TenantContext : ITenantContext
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantResolutionMiddleware.cs`: public sealed class TenantResolutionMiddleware
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantResolver.cs`: public sealed class TenantResolver : ITenantResolver
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantSettingsModels.cs`: public sealed record TenantThemeConfig(; public sealed record TenantBookingRules(; public sealed record TenantPaymentRules(; public sealed record ResolvedTenant(; public sealed class TenancyOptions
- `src/ZeroCoolVenue.Web/Program.cs`: public class Program
- `tests/ZeroCoolVenue.Tests/Features/Auth/AuthFlowAndCrossTenantTests.cs`: public sealed class AuthFlowAndCrossTenantTests : IAsyncLifetime, IAsyncDisposable
- `tests/ZeroCoolVenue.Tests/Features/Gallery/GalleryEndpointsTests.cs`: public sealed class GalleryEndpointsTests : IAsyncLifetime, IAsyncDisposable
- `tests/ZeroCoolVenue.Tests/Features/Gallery/VenueAdminGalleryTests.cs`: public sealed class VenueAdminGalleryTests : TestContext
- `tests/ZeroCoolVenue.Tests/Features/Health/GetHealth/HealthEndpointTests.cs`: public sealed class HealthEndpointTests
- `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/PlatformAdminEndpointsTests.cs`: public sealed class PlatformAdminEndpointsTests : IAsyncLifetime, IAsyncDisposable
- `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/SuperAdminDashboardTests.cs`: public sealed class SuperAdminDashboardTests : TestContext
- `tests/ZeroCoolVenue.Tests/Features/Storefront/Home/HomeTests.cs`: public sealed class HomeTests : TestContext
- `tests/ZeroCoolVenue.Tests/Features/Storefront/StorefrontEndpointsTests.cs`: public sealed class StorefrontEndpointsTests : IAsyncLifetime, IAsyncDisposable
- `tests/ZeroCoolVenue.Tests/Features/Storefront/StorefrontPagesTests.cs`: public sealed class StorefrontPagesTests : TestContext
- `tests/ZeroCoolVenue.Tests/Features/VenueAdmin/VenueAdminDashboardTests.cs`: public sealed class VenueAdminDashboardTests : TestContext
- `tests/ZeroCoolVenue.Tests/Features/VenueAdmin/VenueAdminEndpointsTests.cs`: public sealed class VenueAdminEndpointsTests : IAsyncLifetime, IAsyncDisposable
- `tests/ZeroCoolVenue.Tests/Infrastructure/Identity/AuthorizationGuardTests.cs`: public sealed class AuthorizationGuardTests
- `tests/ZeroCoolVenue.Tests/Infrastructure/Persistence/TenantIsolationAndSeedTests.cs`: public sealed class TenantIsolationAndSeedTests
- `tests/ZeroCoolVenue.Tests/Infrastructure/Providers/Storage/MediaStorageProviderFactoryTests.cs`: public sealed class MediaStorageProviderFactoryTests : IDisposable
- `tests/ZeroCoolVenue.Tests/Infrastructure/Tenancy/TenantResolutionTests.cs`: public sealed class TenantResolutionTests : IAsyncLifetime, IAsyncDisposable
- `tests/ZeroCoolVenue.Tests/Layout/MainLayoutTests.cs`: public sealed class MainLayoutTests : TestContext

## Razor Components
- `src/ZeroCoolVenue.Shared.UI/_Imports.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/AccessDenied.razor`: @page "/access-denied"
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/Login.razor`: @page "/login" | @inject IAuthService AuthService | @inject NavigationManager NavigationManager
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/Register.razor`: @page "/register" | @inject IAuthService AuthService | @inject NavigationManager NavigationManager
- `src/ZeroCoolVenue.Shared.UI/Features/Gallery/VenueAdminGallery.razor`: @page "/admin/gallery" | @inject IGalleryMediaService GalleryMediaService
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminDashboard.razor`: @page "/superadmin" | @inject IPlatformAdminService PlatformAdminService
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantDetail.razor`: @page "/superadmin/tenants/{TenantId:guid}" | @inject IPlatformAdminService PlatformAdminService
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/About.razor`: @page "/about" | @inject IStorefrontCatalogService StorefrontCatalogService
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/Home.razor`: @page "/" | @inject ITenantThemeService TenantThemeService | @inject IStorefrontCatalogService StorefrontCatalogService
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/PublicGallery.razor`: @page "/gallery" | @inject IGalleryMediaService GalleryMediaService | @inject IStorefrontCatalogService StorefrontCatalogService
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/StorefrontSeoHead.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/VenueAdminCatalog.razor`: @page "/admin/catalog" | @inject IStorefrontCatalogService StorefrontCatalogService
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/WeddingsEvents.razor`: @page "/weddings-events" | @inject IStorefrontCatalogService StorefrontCatalogService
- `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminDashboard.razor`: @page "/admin" | @inject IVenueAdminService VenueAdminService
- `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`: @inject ITenantThemeService TenantThemeService
- `src/ZeroCoolVenue.Web/Components/_Imports.razor`
- `src/ZeroCoolVenue.Web/Components/App.razor`
- `src/ZeroCoolVenue.Web/Components/Routes.razor`

## SQL Schema
- *(none yet)*

