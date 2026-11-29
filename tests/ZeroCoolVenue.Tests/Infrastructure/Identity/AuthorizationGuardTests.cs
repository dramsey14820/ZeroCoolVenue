using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web.Features.Auth;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Infrastructure.Identity;

public sealed class AuthorizationGuardTests
{
    [Fact]
    public async Task SameTenantAuthorizationHandler_GlobalAdministrator_GrantsAdminAndVenueAdminAcrossTenants()
    {
        // Arrange
        var tenantId = Guid.NewGuid();
        var (authService, _) = BuildAuthorizationService(tenantId);
        var adminPrincipal = CreatePrincipal(Guid.NewGuid(), "admin@zerocoolvenue.com", "Platform Owner", tenantId: null, AppRoles.Administrator);

        // Act
        var superAdminResult = await authService.AuthorizeAsync(adminPrincipal, AppPolicies.RequireAdministrator);
        var venueAdminResult = await authService.AuthorizeAsync(adminPrincipal, AppPolicies.RequireVenueAdmin);
        var tenantAccessResult = await authService.AuthorizeAsync(adminPrincipal, AppPolicies.RequireTenantAccess);

        // Assert
        superAdminResult.Succeeded.Should().BeTrue();
        venueAdminResult.Succeeded.Should().BeTrue();
        tenantAccessResult.Succeeded.Should().BeTrue();
    }

    [Theory]
    [InlineData(AppRoles.VenueAdmin)]
    [InlineData(AppRoles.VenueCustomer)]
    public async Task AuthorizationPolicies_TenantRoles_FailRequireAdministrator(string role)
    {
        // Arrange
        var tenantId = Guid.NewGuid();
        var (authService, _) = BuildAuthorizationService(tenantId);
        var principal = CreatePrincipal(Guid.NewGuid(), "user@oasisgrandhall.com", "Venue User", tenantId, role);

        // Act
        var result = await authService.AuthorizeAsync(principal, AppPolicies.RequireAdministrator);

        // Assert
        result.Succeeded.Should().BeFalse();
    }

    [Fact]
    public async Task SameTenantAuthorizationHandler_WhenTenantMatches_AllowsSameTenantAndBlocksDifferentTenant()
    {
        // Arrange
        var oasisId = Guid.NewGuid();
        var grandviewId = Guid.NewGuid();
        var tenantContext = new TenantContext();
        tenantContext.SetTenant(CreateResolvedTenant(oasisId, "oasis-grand-hall", "Oasis Grand Hall"));

        var handler = new SameTenantAuthorizationHandler(tenantContext);
        var requirement = new SameTenantRequirement();

        var sameTenantPrincipal = CreatePrincipal(Guid.NewGuid(), "admin@oasisgrandhall.com", "Oasis Admin", oasisId, AppRoles.VenueAdmin);
        var otherTenantPrincipal = CreatePrincipal(Guid.NewGuid(), "admin@grandviewmanor.com", "Grandview Admin", grandviewId, AppRoles.VenueAdmin);
        var missingClaimPrincipal = CreatePrincipal(Guid.NewGuid(), "broken@oasisgrandhall.com", "Broken User", tenantId: null, AppRoles.VenueAdmin);

        var sameContext = new AuthorizationHandlerContext([requirement], sameTenantPrincipal, resource: null);
        var otherContext = new AuthorizationHandlerContext([requirement], otherTenantPrincipal, resource: null);
        var missingClaimContext = new AuthorizationHandlerContext([requirement], missingClaimPrincipal, resource: null);

        // Act
        await handler.HandleAsync(sameContext);
        await handler.HandleAsync(otherContext);
        await handler.HandleAsync(missingClaimContext);

        // Assert
        sameContext.HasSucceeded.Should().BeTrue();
        otherContext.HasSucceeded.Should().BeFalse();
        missingClaimContext.HasSucceeded.Should().BeFalse();
    }

    [Fact]
    public void CanAccessCustomerRecord_EnforcesTenantAndUserOwnershipRules()
    {
        // Arrange
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var customer1Id = Guid.NewGuid();
        var customer2Id = Guid.NewGuid();
        var venueAdminId = Guid.NewGuid();
        var platformAdminId = Guid.NewGuid();

        var customer1Service = CreateCurrentUserService(
            CreatePrincipal(customer1Id, "c1@oasisgrandhall.com", "Customer One", tenantA, AppRoles.VenueCustomer));
        var venueAdminService = CreateCurrentUserService(
            CreatePrincipal(venueAdminId, "admin@oasisgrandhall.com", "Oasis Admin", tenantA, AppRoles.VenueAdmin));
        var platformAdminService = CreateCurrentUserService(
            CreatePrincipal(platformAdminId, "owner@zerocoolvenue.com", "Platform Owner", tenantId: null, AppRoles.Administrator));
        var anonymousService = CreateCurrentUserService(new ClaimsPrincipal(new ClaimsIdentity()));

        // Act & Assert
        customer1Service.CanAccessCustomerRecord(customer1Id, tenantA).Should().BeTrue();
        customer1Service.CanAccessCustomerRecord(customer2Id, tenantA).Should().BeFalse();
        customer1Service.CanAccessCustomerRecord(customer1Id, tenantB).Should().BeFalse();

        venueAdminService.CanAccessCustomerRecord(customer2Id, tenantA).Should().BeTrue();
        venueAdminService.CanAccessCustomerRecord(customer2Id, tenantB).Should().BeFalse();

        platformAdminService.CanAccessCustomerRecord(customer2Id, tenantB).Should().BeTrue();
        anonymousService.CanAccessCustomerRecord(customer1Id, tenantA).Should().BeFalse();
    }

    private static (IAuthorizationService AuthService, TenantContext TenantContext) BuildAuthorizationService(Guid tenantId)
    {
        var tenantContext = new TenantContext();
        tenantContext.SetTenant(CreateResolvedTenant(tenantId, "oasis-grand-hall", "Oasis Grand Hall"));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ITenantContext>(_ => tenantContext);
        services.AddScoped<IAuthorizationHandler, SameTenantAuthorizationHandler>();
        services.AddAuthorizationBuilder()
            .AddPolicy(AppPolicies.RequireAdministrator, policy =>
                policy.RequireAuthenticatedUser()
                    .RequireRole(AppRoles.Administrator)
                    .AddRequirements(new SameTenantRequirement()))
            .AddPolicy(AppPolicies.RequireVenueAdmin, policy =>
                policy.RequireAuthenticatedUser()
                    .RequireRole(AppRoles.VenueAdmin, AppRoles.Administrator)
                    .AddRequirements(new SameTenantRequirement()))
            .AddPolicy(AppPolicies.RequireVenueCustomer, policy =>
                policy.RequireAuthenticatedUser()
                    .RequireRole(AppRoles.VenueCustomer)
                    .AddRequirements(new SameTenantRequirement()))
            .AddPolicy(AppPolicies.RequireTenantAccess, policy =>
                policy.RequireAuthenticatedUser()
                    .AddRequirements(new SameTenantRequirement()));

        var provider = services.BuildServiceProvider();
        return (provider.GetRequiredService<IAuthorizationService>(), tenantContext);
    }

    private static HttpCurrentUserService CreateCurrentUserService(ClaimsPrincipal principal)
    {
        var accessor = Substitute.For<IHttpContextAccessor>();
        accessor.HttpContext.Returns(new DefaultHttpContext { User = principal });
        return new HttpCurrentUserService(accessor);
    }

    private static ClaimsPrincipal CreatePrincipal(
        Guid userId,
        string email,
        string fullName,
        Guid? tenantId,
        params string[] roles)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Email, email),
            new(ClaimTypes.Name, email),
            new(AppClaimTypes.FullName, fullName)
        };

        if (tenantId.HasValue)
        {
            claims.Add(new Claim(AppClaimTypes.TenantId, tenantId.Value.ToString()));
        }

        foreach (var role in roles)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "TestAuth"));
    }

    private static ResolvedTenant CreateResolvedTenant(Guid id, string slug, string name) =>
        new(
            id,
            slug,
            name,
            "America/Chicago",
            true,
            new TenantThemeSnapshot(name, "Tagline", "#1B365D", "#F8F5F0", "#C5A059", "#222222", "serif", "sans-serif"));
}
