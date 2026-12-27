using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Shared.UI.Layout;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Vendors;

public sealed class Slice75VendorMarketplaceDataModelTests
{
    [Fact]
    public async Task GlobalQueryFilters_IsolateAllVenueScopedVendorEntitiesBetweenVenues()
    {
        // Arrange
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 12, 26, 18, 0, 0, TimeSpan.Zero);
        var venueAId = Guid.NewGuid();
        var venueBId = Guid.NewGuid();
        var vendorAccountId = Guid.NewGuid();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();

            var tenantA = CreateTenant(venueAId, "venue-a", "Venue A", now);
            var tenantB = CreateTenant(venueBId, "venue-b", "Venue B", now);
            setupDb.Tenants.AddRange(tenantA, tenantB);

            var vendorAccount = new VendorAccount
            {
                Id = vendorAccountId,
                BusinessName = "Sooner Catering Co.",
                ContactName = "Jamie Caterer",
                Email = "jamie@soonercatering.example",
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            setupDb.VendorAccounts.Add(vendorAccount);

            SeedVenueGraph(setupDb, venueAId, vendorAccountId, "Venue A", now);
            SeedVenueGraph(setupDb, venueBId, vendorAccountId, "Venue B", now);

            await setupDb.SaveChangesAsync();
        }

        var venueAContext = new TenantContext();
        venueAContext.SetTenant(CreateResolvedTenant(venueAId, "venue-a", "Venue A"));

        // Act
        await using var queryDb = new AppDbContext(options, venueAContext);
        var venueVendors = await queryDb.VenueVendors.AsNoTracking().ToListAsync();
        var invites = await queryDb.VendorInvites.AsNoTracking().ToListAsync();
        var offerings = await queryDb.VendorOfferings.AsNoTracking().ToListAsync();
        var legs = await queryDb.ReservationVendorLegs.AsNoTracking().ToListAsync();
        var rules = await queryDb.VenueRequirementRules.AsNoTracking().ToListAsync();
        var waivers = await queryDb.ReservationRequirementWaivers.AsNoTracking().ToListAsync();
        var docs = await queryDb.VendorDocuments.AsNoTracking().ToListAsync();
        var roster = await queryDb.VendorRosterPeople.AsNoTracking().ToListAsync();
        var settlement = await queryDb.SettlementLedgerEntries.AsNoTracking().ToListAsync();
        var accounts = await queryDb.VendorAccounts.AsNoTracking().ToListAsync();

        // Assert
        accounts.Should().ContainSingle(a => a.Id == vendorAccountId);
        venueVendors.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        invites.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        offerings.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        legs.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        rules.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        waivers.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        docs.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        roster.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        settlement.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
    }

    [Fact]
    public async Task ExistingReservationsWithZeroVendorLegs_PersistAndLoadWithBackwardCompatibleDefaults()
    {
        // Arrange
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 12, 26, 18, 0, 0, TimeSpan.Zero);
        var venueId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();

        var tenantContext = new TenantContext();
        tenantContext.SetTenant(CreateResolvedTenant(venueId, "oasis", "Oasis Grand Hall"));

        await using (var db = new AppDbContext(options, tenantContext))
        {
            await db.Database.EnsureCreatedAsync();
            db.Tenants.Add(CreateTenant(venueId, "oasis", "Oasis Grand Hall", now));
            db.Leads.Add(new Lead
            {
                Id = leadId,
                TenantId = venueId,
                FullName = "Alex Guest",
                Email = "alex@example.com",
                Source = LeadSources.Inquiry,
                Status = LeadStatuses.New,
                CreatedAtUtc = now
            });
            db.EventReservations.Add(new EventReservation
            {
                Id = reservationId,
                TenantId = venueId,
                LeadId = leadId,
                EventDate = new DateOnly(2027, 6, 12),
                PackageName = "Grand Celebration",
                Status = ReservationStatuses.DateHeld,
                TotalContractCents = 450000,
                DepositPaidCents = 50000,
                CreatedAtUtc = now
            });
            await db.SaveChangesAsync();
        }

        // Act
        await using var verifyDb = new AppDbContext(options, tenantContext);
        var loaded = await verifyDb.EventReservations
            .AsNoTracking()
            .Include(r => r.VendorLegs)
            .FirstAsync(r => r.Id == reservationId);

        // Assert
        loaded.ComplianceStatus.Should().Be(ReservationComplianceStatuses.NotApplicable);
        loaded.ComplianceSummary.Should().BeNull();
        loaded.AcceptedRuleSetVersion.Should().BeNull();
        loaded.RuleAcknowledgmentsJson.Should().Be("[]");
        loaded.GuestCount.Should().BeNull();
        loaded.EventDurationHours.Should().BeNull();
        loaded.VendorLegs.Should().BeEmpty();
    }

    [Fact]
    public async Task VendorAccessAuthorizationHandler_GrantsOnlyNonRemovedVendorsOfResolvedVenueAndBlocksOtherRolesAndVenues()
    {
        // Arrange
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 12, 26, 18, 0, 0, TimeSpan.Zero);
        var venueAId = Guid.NewGuid();
        var venueBId = Guid.NewGuid();
        var venueCId = Guid.NewGuid();
        var vendorUserId = Guid.NewGuid();
        var vendorAccountId = Guid.NewGuid();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();

            setupDb.Tenants.AddRange(
                CreateTenant(venueAId, "venue-a", "Venue A", now),
                CreateTenant(venueBId, "venue-b", "Venue B", now),
                CreateTenant(venueCId, "venue-c", "Venue C", now));

            setupDb.Users.Add(new ApplicationUser
            {
                Id = vendorUserId,
                UserName = "vendor@example.com",
                NormalizedUserName = "VENDOR@EXAMPLE.COM",
                Email = "vendor@example.com",
                NormalizedEmail = "VENDOR@EXAMPLE.COM",
                FullName = "Vendor Owner",
                TenantId = null,
                IsActive = true,
                CreatedAtUtc = now
            });

            setupDb.VendorAccounts.Add(new VendorAccount
            {
                Id = vendorAccountId,
                UserId = vendorUserId,
                BusinessName = "Red River Bartending",
                ContactName = "Vendor Owner",
                Email = "vendor@example.com",
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });

            setupDb.VenueVendors.AddRange(
                new VenueVendor
                {
                    Id = Guid.NewGuid(),
                    TenantId = venueAId,
                    VendorAccountId = vendorAccountId,
                    PrimaryCategory = VendorCategories.Bartending,
                    ApprovalStatus = VenueVendorApprovalStatuses.Approved,
                    IsVisibleOnStorefront = true,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                },
                new VenueVendor
                {
                    Id = Guid.NewGuid(),
                    TenantId = venueBId,
                    VendorAccountId = vendorAccountId,
                    PrimaryCategory = VendorCategories.Bartending,
                    ApprovalStatus = VenueVendorApprovalStatuses.Removed,
                    IsVisibleOnStorefront = false,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                });

            await setupDb.SaveChangesAsync();
        }

        var vendorPrincipal = CreatePrincipal(vendorUserId, "vendor@example.com", "Vendor Owner", tenantId: null, AppRoles.Vendor);
        var venueAdminPrincipal = CreatePrincipal(Guid.NewGuid(), "admin@venue-a.com", "Venue Admin", venueAId, AppRoles.VenueAdmin);

        // Act
        var venueAAuth = BuildAuthorizationService(options, venueAId, "venue-a", "Venue A");
        var venueBAuth = BuildAuthorizationService(options, venueBId, "venue-b", "Venue B");
        var venueCAuth = BuildAuthorizationService(options, venueCId, "venue-c", "Venue C");

        var vendorOnA = await venueAAuth.AuthorizeAsync(vendorPrincipal, AppPolicies.RequireVendor);
        var vendorOnB = await venueBAuth.AuthorizeAsync(vendorPrincipal, AppPolicies.RequireVendor);
        var vendorOnC = await venueCAuth.AuthorizeAsync(vendorPrincipal, AppPolicies.RequireVendor);
        var venueAdminAsVendor = await venueAAuth.AuthorizeAsync(venueAdminPrincipal, AppPolicies.RequireVendor);

        var vendorAsSuperAdmin = await venueAAuth.AuthorizeAsync(vendorPrincipal, AppPolicies.RequireAdministrator);
        var vendorAsVenueAdmin = await venueAAuth.AuthorizeAsync(vendorPrincipal, AppPolicies.RequireVenueAdmin);
        var vendorAsCustomer = await venueAAuth.AuthorizeAsync(vendorPrincipal, AppPolicies.RequireVenueCustomer);
        var vendorAsTenantAccess = await venueAAuth.AuthorizeAsync(vendorPrincipal, AppPolicies.RequireTenantAccess);

        // Assert
        vendorOnA.Succeeded.Should().BeTrue();
        vendorOnB.Succeeded.Should().BeFalse();
        vendorOnC.Succeeded.Should().BeFalse();
        venueAdminAsVendor.Succeeded.Should().BeFalse();

        vendorAsSuperAdmin.Succeeded.Should().BeFalse();
        vendorAsVenueAdmin.Succeeded.Should().BeFalse();
        vendorAsCustomer.Succeeded.Should().BeFalse();
        vendorAsTenantAccess.Succeeded.Should().BeFalse();
    }

    [Fact]
    public async Task VendorRoleSeedingPolicyDefaultsAndNavigationHelpers_WorkCleanly()
    {
        // Arrange
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ITenantContext, TenantContext>();
        services.AddDbContext<AppDbContext>(opt => opt.UseSqlite(connection));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>();

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        // Act
        await IdentitySeeder.SeedRolesAsync(roleManager);
        var vendorRoleExists = await roleManager.RoleExistsAsync(AppRoles.Vendor);

        var invalidVendorWithTenant = async () => await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            TimeProvider.System,
            "badvendor@example.com",
            "Password123",
            "Bad Vendor",
            AppRoles.Vendor,
            tenantId: Guid.NewGuid());

        var policyOptions = new VendorMarketplacePolicyOptions();
        var vendorPrincipal = CreatePrincipal(Guid.NewGuid(), "vendor@example.com", "Vendor Owner", tenantId: null, AppRoles.Vendor);
        var accountMenuUser = AccountMenuHelper.Create(vendorPrincipal, allowSuperAdminRoute: false);

        // Assert
        vendorRoleExists.Should().BeTrue();
        await invalidVendorWithTenant.Should().ThrowAsync<ArgumentException>();

        policyOptions.PartialFailurePolicy.Should().Be(PartialFailurePolicies.VenueConfirmedVendorLegsPending);
        policyOptions.VendorConfirmationHoldHours.Should().Be(48);
        policyOptions.CredentialPolicyMode.Should().Be(CredentialPolicyModes.CompanyAndNamedIndividual);
        policyOptions.DefaultCancellationPolicy.FullRefundMinDaysBeforeEvent.Should().Be(30);
        policyOptions.DefaultCancellationPolicy.PartialRefundMinDaysBeforeEvent.Should().Be(14);
        policyOptions.DefaultCancellationPolicy.PartialRefundPercent.Should().Be(50);
        policyOptions.DefaultCancellationPolicy.InsideWindowRefundPercent.Should().Be(0);
        policyOptions.DefaultCancellationPolicy.VendorInitiatedAlwaysFullRefund.Should().BeTrue();
        policyOptions.DocumentReminderDaysBeforeEvent.Should().Equal([45, 30, 14, 7]);

        AuthNavigationHelper.GetDefaultLandingPath([AppRoles.Vendor]).Should().Be("/vendor");
        AuthNavigationHelper.ResolvePostLoginPath([AppRoles.Vendor], "/vendor/requests").Should().Be("/vendor/requests");
        AuthNavigationHelper.ResolvePostLoginPath([AppRoles.Vendor], "/admin").Should().Be("/vendor");
        AuthNavigationHelper.ResolvePostLoginPath([AppRoles.VenueCustomer], "/vendor").Should().Be("/portal");
        AuthNavigationHelper.ResolvePostLoginPath([AppRoles.VenueAdmin], "/vendor").Should().Be("/admin");

        accountMenuUser.Should().NotBeNull();
        accountMenuUser!.RoleLabel.Should().Be("Vendor");
        accountMenuUser.DashboardHref.Should().Be("/vendor");
        accountMenuUser.DashboardLabel.Should().Be("Vendor Portal");
        AccountMenuHelper.ShouldHidePrimaryCta("/vendor").Should().BeTrue();
    }

    [Fact]
    public void NpgsqlVendorMarketplaceSchemaStatements_FormatCleanlyAndIncludeAllTablesAndAdditiveColumns()
    {
        // Arrange
        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;
        using var dbContext = new AppDbContext(options, new TenantContext());
        var rawSqlBuilder = dbContext.GetService<IRawSqlCommandBuilder>();

        // Act
        var formattedCommands = new List<string>();
        foreach (var statement in DatabaseInitializer.NpgsqlVendorMarketplaceSchemaStatements)
        {
            var act = () => rawSqlBuilder.Build(statement, Array.Empty<object>(), dbContext.Model);
            var rawCommand = act.Should().NotThrow().Subject;
            formattedCommands.Add(rawCommand.RelationalCommand.CommandText);
        }

        var combined = string.Join("\n", formattedCommands);

        // Assert
        formattedCommands.Should().NotBeEmpty();
        combined.Should().Contain("ALTER TABLE tenants ADD COLUMN IF NOT EXISTS vendor_policy_json");
        combined.Should().Contain("ALTER TABLE event_reservations ADD COLUMN IF NOT EXISTS guest_count");
        combined.Should().Contain("ALTER TABLE event_reservations ADD COLUMN IF NOT EXISTS event_duration_hours");
        combined.Should().Contain("ALTER TABLE event_reservations ADD COLUMN IF NOT EXISTS compliance_status");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS vendor_accounts");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS venue_vendors");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS vendor_invites");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS vendor_offerings");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS reservation_vendor_legs");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS venue_requirement_rules");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS reservation_requirement_waivers");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS vendor_documents");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS vendor_roster_people");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS settlement_ledger_entries");
    }

    private static IAuthorizationService BuildAuthorizationService(
        DbContextOptions<AppDbContext> dbOptions,
        Guid tenantId,
        string slug,
        string name)
    {
        var tenantContext = new TenantContext();
        tenantContext.SetTenant(CreateResolvedTenant(tenantId, slug, name));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ITenantContext>(_ => tenantContext);
        services.AddScoped<IDbContextFactory<AppDbContext>>(_ => new TestDbContextFactory(dbOptions, tenantContext));
        services.AddScoped<IAuthorizationHandler, SameTenantAuthorizationHandler>();
        services.AddScoped<IAuthorizationHandler, VendorAccessAuthorizationHandler>();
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
            .AddPolicy(AppPolicies.RequireVendor, policy =>
                policy.RequireAuthenticatedUser()
                    .RequireRole(AppRoles.Vendor)
                    .AddRequirements(new VendorAccessRequirement()))
            .AddPolicy(AppPolicies.RequireTenantAccess, policy =>
                policy.RequireAuthenticatedUser()
                    .AddRequirements(new SameTenantRequirement()));

        return services.BuildServiceProvider().GetRequiredService<IAuthorizationService>();
    }

    private static void SeedVenueGraph(
        AppDbContext db,
        Guid tenantId,
        Guid vendorAccountId,
        string label,
        DateTimeOffset now)
    {
        var venueVendorId = Guid.NewGuid();
        var offeringId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var legId = Guid.NewGuid();
        var ruleId = Guid.NewGuid();
        var rosterId = Guid.NewGuid();

        db.VenueVendors.Add(new VenueVendor
        {
            Id = venueVendorId,
            TenantId = tenantId,
            VendorAccountId = vendorAccountId,
            PrimaryCategory = VendorCategories.Catering,
            ApprovalStatus = VenueVendorApprovalStatuses.Approved,
            IsVisibleOnStorefront = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.VendorInvites.Add(new VendorInvite
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            VenueVendorId = venueVendorId,
            InviteeName = $"Invite {label}",
            Category = VendorCategories.Catering,
            InviteeEmail = $"invite-{tenantId:N}@example.com",
            TokenHash = $"hash-{tenantId:N}",
            Status = VendorInviteStatuses.Accepted,
            ExpiresAtUtc = now.AddDays(7),
            CreatedAtUtc = now
        });

        db.VendorOfferings.Add(new VendorOffering
        {
            Id = offeringId,
            TenantId = tenantId,
            VenueVendorId = venueVendorId,
            Name = $"{label} Buffet",
            Description = "Full buffet service",
            Category = VendorCategories.Catering,
            PricingModel = VendorPricingModels.PerGuest,
            UnitPriceCents = 4500,
            MinimumGuestCount = 50,
            LeadTimeDays = 14,
            IsVisibleOnStorefront = true,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.Leads.Add(new Lead
        {
            Id = leadId,
            TenantId = tenantId,
            FullName = $"{label} Host",
            Email = $"host-{tenantId:N}@example.com",
            Source = LeadSources.Inquiry,
            Status = LeadStatuses.Booked,
            CreatedAtUtc = now
        });

        db.EventReservations.Add(new EventReservation
        {
            Id = reservationId,
            TenantId = tenantId,
            LeadId = leadId,
            EventDate = new DateOnly(2027, 7, 20),
            PackageName = "Classic",
            Status = ReservationStatuses.DateHeld,
            GuestCount = 100,
            EventDurationHours = 6m,
            TotalContractCents = 800000,
            DepositPaidCents = 800000,
            CreatedAtUtc = now
        });

        db.ReservationVendorLegs.Add(new ReservationVendorLeg
        {
            Id = legId,
            TenantId = tenantId,
            ReservationId = reservationId,
            VenueVendorId = venueVendorId,
            VendorOfferingId = offeringId,
            OfferingNameSnapshot = $"{label} Buffet",
            VendorNameSnapshot = "Sooner Catering Co.",
            CategorySnapshot = VendorCategories.Catering,
            PricingModelSnapshot = VendorPricingModels.PerGuest,
            UnitPriceCentsSnapshot = 4500,
            Quantity = 1,
            GuestCountSnapshot = 100,
            SubtotalCents = 450000,
            LegStatus = VendorLegStatuses.PendingVendorConfirmation,
            HoldExpiresAtUtc = now.AddHours(48),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.VenueRequirementRules.Add(new VenueRequirementRule
        {
            Id = ruleId,
            TenantId = tenantId,
            Name = $"{label} Alcohol Rule",
            TriggerType = RequirementRuleTriggerTypes.CategorySelected,
            TriggerCategory = VendorCategories.Bartending,
            RequirementType = RequirementRuleRequirementTypes.RequireCategory,
            RequiredCategory = VendorCategories.Security,
            Severity = RequirementRuleSeverities.HardBlock,
            MinimumQuantity = 1,
            RuleVersion = 1,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.ReservationRequirementWaivers.Add(new ReservationRequirementWaiver
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ReservationId = reservationId,
            RuleId = ruleId,
            WaivedByUserId = Guid.NewGuid(),
            WaivedByName = "Venue Admin",
            Reason = "Private family luncheon",
            WaivedAtUtc = now
        });

        db.VendorRosterPeople.Add(new VendorRosterPerson
        {
            Id = rosterId,
            TenantId = tenantId,
            VenueVendorId = venueVendorId,
            FullName = "Jordan Pour",
            RoleOrLicenseType = VendorDocumentTypes.BartenderLicense,
            LicenseNumber = "ABLE-2026-001",
            LicenseExpiresOn = new DateOnly(2027, 12, 31),
            VerificationStatus = VendorDocumentStatuses.Verified,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.VendorDocuments.Add(new VendorDocument
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            VenueVendorId = venueVendorId,
            VendorRosterPersonId = null,
            DocumentType = VendorDocumentTypes.CertificateOfInsurance,
            CredentialScope = VendorCredentialScopes.Company,
            OriginalFileName = "coi.pdf",
            ContentType = "application/pdf",
            StorageKey = $"private/tenants/{tenantId:N}/vendor-docs/coi.pdf",
            ExpiresOn = new DateOnly(2027, 12, 31),
            VerificationStatus = VendorDocumentStatuses.Verified,
            UploadedAtUtc = now
        });

        db.SettlementLedgerEntries.Add(new SettlementLedgerEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ReservationId = reservationId,
            VenueVendorId = venueVendorId,
            ReservationVendorLegId = legId,
            EntryType = SettlementEntryTypes.LegCharge,
            AmountCents = 450000,
            Description = $"{label} Buffet leg charge",
            IsPaid = false,
            CreatedAtUtc = now
        });
    }

    private static Tenant CreateTenant(Guid id, string slug, string name, DateTimeOffset now) =>
        new()
        {
            Id = id,
            Slug = slug,
            Name = name,
            IsActive = true,
            CreatedAtUtc = now
        };

    private static ResolvedTenant CreateResolvedTenant(Guid id, string slug, string name) =>
        new(
            id,
            slug,
            name,
            "America/Chicago",
            true,
            new TenantThemeSnapshot(name, "Tagline", "#1B365D", "#F8F5F0", "#C5A059", "#222222", "serif", "sans-serif"));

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

    private sealed class TestDbContextFactory(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
        : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options, tenantContext);
    }
}

public sealed class Slice75VendorLoginIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandview.zerocoolvenue.com";
    private const string VendorEmail = "caterer@soonercatering.example";
    private const string VendorPassword = "VendorPass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        await db.Database.EnsureCreatedAsync();
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);

        var oasis = await db.Tenants.AsNoTracking().SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        var now = timeProvider.GetUtcNow();

        var grandviewId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = grandviewId,
            Name = "Grandview Manor",
            Slug = "grandview-manor",
            IsActive = true,
            CreatedAtUtc = now,
            Domains =
            [
                new TenantDomain
                {
                    Id = Guid.NewGuid(),
                    TenantId = grandviewId,
                    HostName = GrandviewHost,
                    IsPrimary = true,
                    SslVerified = true
                }
            ]
        });

        var vendorUser = await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            VendorEmail,
            VendorPassword,
            "Jamie Caterer",
            AppRoles.Vendor,
            tenantId: null);

        var accountId = Guid.NewGuid();
        db.VendorAccounts.Add(new VendorAccount
        {
            Id = accountId,
            UserId = vendorUser.Id,
            BusinessName = "Sooner Catering Co.",
            ContactName = "Jamie Caterer",
            Email = VendorEmail,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.VenueVendors.AddRange(
            new VenueVendor
            {
                Id = Guid.NewGuid(),
                TenantId = oasis.Id,
                VendorAccountId = accountId,
                PrimaryCategory = VendorCategories.Catering,
                ApprovalStatus = VenueVendorApprovalStatuses.Approved,
                IsVisibleOnStorefront = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            },
            new VenueVendor
            {
                Id = Guid.NewGuid(),
                TenantId = grandviewId,
                VendorAccountId = accountId,
                PrimaryCategory = VendorCategories.Catering,
                ApprovalStatus = VenueVendorApprovalStatuses.Removed,
                IsVisibleOnStorefront = false,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task VendorLogin_SucceedsOnApprovedVenue_BlocksRemovedVenue_AndCannotAccessAdminOrCustomerApis()
    {
        // Arrange
        using var oasisClient = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri($"https://{OasisHost}"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        using var grandviewClient = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri($"https://{GrandviewHost}"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var loginPayload = new LoginRequest(VendorEmail, VendorPassword, RememberMe: false);

        // Act
        var oasisLogin = await oasisClient.PostAsJsonAsync("/api/auth/login", loginPayload);
        var grandviewLogin = await grandviewClient.PostAsJsonAsync("/api/auth/login", loginPayload);
        var adminSettingsResponse = await oasisClient.GetAsync("/api/admin/settings");
        var customerPortalResponse = await oasisClient.GetAsync("/api/portal/overview");

        // Assert
        oasisLogin.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await oasisLogin.Content.ReadFromJsonAsync<AuthUserResponse>();
        body.Should().NotBeNull();
        body!.TenantId.Should().BeNull();
        body.Roles.Should().Contain(AppRoles.Vendor);

        grandviewLogin.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        adminSettingsResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        customerPortalResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();
}
