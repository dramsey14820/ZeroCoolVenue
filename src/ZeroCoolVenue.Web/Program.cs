using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Calendar;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Mobile;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.PackageModeler;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Platform;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Shared.UI.Features.Portal;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.SitePublishing;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Shared.UI.Layout;
using ZeroCoolVenue.Web.Components;
using ZeroCoolVenue.Web.Features.Auth;
using ZeroCoolVenue.Web.Features.Calendar;
using ZeroCoolVenue.Web.Features.Cms;
using ZeroCoolVenue.Web.Features.EventSheets;
using ZeroCoolVenue.Web.Features.Gallery;
using ZeroCoolVenue.Web.Features.Health.GetHealth;
using ZeroCoolVenue.Web.Features.Homepage;
using ZeroCoolVenue.Web.Features.Localization;
using ZeroCoolVenue.Web.Features.Notifications;
using ZeroCoolVenue.Web.Features.PackageModeler;
using ZeroCoolVenue.Web.Features.Payments;
using ZeroCoolVenue.Web.Features.Pipeline;
using ZeroCoolVenue.Web.Features.Platform;
using ZeroCoolVenue.Web.Features.PlatformAdmin;
using ZeroCoolVenue.Web.Features.Portal;
using ZeroCoolVenue.Web.Features.Reviews;
using ZeroCoolVenue.Web.Features.Setup;
using ZeroCoolVenue.Web.Features.SitePublishing;
using ZeroCoolVenue.Web.Features.Storefront;
using ZeroCoolVenue.Web.Features.Theming;
using ZeroCoolVenue.Web.Features.Tours;
using ZeroCoolVenue.Web.Features.VenueAdmin;
using ZeroCoolVenue.Web.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Calendar;
using ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;
using ZeroCoolVenue.Web.Infrastructure.Providers.Payments;
using ZeroCoolVenue.Web.Infrastructure.Providers.Storage;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web;

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddMemoryCache();
        builder.Services.AddDataProtection();
        builder.Services.AddCascadingAuthenticationState();
        builder.Services.Configure<DatabaseBootstrapOptions>(
            builder.Configuration.GetSection(DatabaseBootstrapOptions.SectionName));
        builder.Services.Configure<TenancyOptions>(
            builder.Configuration.GetSection(TenancyOptions.SectionName));

        var tenancyOptions = builder.Configuration
            .GetSection(TenancyOptions.SectionName)
            .Get<TenancyOptions>() ?? new TenancyOptions();

        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor
                | ForwardedHeaders.XForwardedProto
                | ForwardedHeaders.XForwardedHost;
            options.ForwardLimit = 2;
            if (tenancyOptions.TrustForwardedHeaders)
            {
                options.KnownIPNetworks.Clear();
                options.KnownProxies.Clear();
            }
        });
        builder.Services.Configure<MediaStorageOptions>(
            builder.Configuration.GetSection(MediaStorageOptions.SectionName));
        builder.Services.Configure<NotificationOptions>(
            builder.Configuration.GetSection(NotificationOptions.SectionName));
        builder.Services.Configure<CalendarOptions>(
            builder.Configuration.GetSection(CalendarOptions.SectionName));
        builder.Services.Configure<PaymentOptions>(
            builder.Configuration.GetSection(PaymentOptions.SectionName));
        builder.Services.Configure<VendorMarketplacePolicyOptions>(
            builder.Configuration.GetSection(VendorMarketplacePolicyOptions.SectionName));
        builder.Services.Configure<MultiVenueOptions>(
            builder.Configuration.GetSection(MultiVenueOptions.SectionName));
        builder.Services.Configure<SaasBillingOptions>(
            builder.Configuration.GetSection(SaasBillingOptions.SectionName));
        builder.Services.Configure<SelfServeSetupPolicyOptions>(
            builder.Configuration.GetSection(SelfServeSetupPolicyOptions.SectionName));
        builder.Services.Configure<ReviewPolicyOptions>(
            builder.Configuration.GetSection(ReviewPolicyOptions.SectionName));
        builder.Services.Configure<EventSheetPolicyOptions>(
            builder.Configuration.GetSection(EventSheetPolicyOptions.SectionName));

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
            {
                var path = httpContext.Request.Path;
                var isReviewSubmitPath = path.StartsWithSegments("/api/reviews/submit", StringComparison.OrdinalIgnoreCase)
                    || path.StartsWithSegments("/reviews/submit", StringComparison.OrdinalIgnoreCase)
                    || path.StartsWithSegments("/api/reviews/opt-out", StringComparison.OrdinalIgnoreCase)
                    || path.StartsWithSegments("/reviews/opt-out", StringComparison.OrdinalIgnoreCase);

                if (!isReviewSubmitPath)
                {
                    return RateLimitPartition.GetNoLimiter("non-review");
                }

                var reviewPolicy = httpContext.RequestServices
                    .GetRequiredService<IOptions<ReviewPolicyOptions>>()
                    .Value;

                if (!reviewPolicy.RateLimitingEnabled)
                {
                    return RateLimitPartition.GetNoLimiter("reviews-disabled");
                }

                var rawToken = httpContext.Request.RouteValues.TryGetValue("token", out var tokenVal)
                    ? tokenVal?.ToString()
                    : null;

                if (string.IsNullOrWhiteSpace(rawToken))
                {
                    var segments = (path.Value ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries);
                    if (segments.Length >= 3)
                    {
                        rawToken = segments[^1];
                    }
                }

                if (string.IsNullOrWhiteSpace(rawToken))
                {
                    return RateLimitPartition.GetNoLimiter("review-no-token");
                }

                var trimmedToken = rawToken.Trim();
                if (trimmedToken.Length > 256)
                {
                    trimmedToken = trimmedToken[..256];
                }

                var tokenPartition = $"review-tok:{ReviewTokenUtility.HashToken(trimmedToken)[..16]}";
                var limit = Math.Max(1, reviewPolicy.PublicTokenPermitLimitPerMinute);
                return RateLimitPartition.GetFixedWindowLimiter(
                    tokenPartition,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = limit,
                        Window = TimeSpan.FromMinutes(1),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
            });

            options.AddPolicy(ReviewRateLimitPolicies.PublicRead, httpContext =>
            {
                var reviewPolicy = httpContext.RequestServices
                    .GetRequiredService<IOptions<ReviewPolicyOptions>>()
                    .Value;

                if (!reviewPolicy.RateLimitingEnabled)
                {
                    return RateLimitPartition.GetNoLimiter("review-read-disabled");
                }

                var ipKey = $"review-read-ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
                var limit = Math.Max(1, reviewPolicy.PublicReadPermitLimitPerMinute);
                return RateLimitPartition.GetFixedWindowLimiter(
                    ipKey,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = limit,
                        Window = TimeSpan.FromMinutes(1),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
            });

            options.AddPolicy(ReviewRateLimitPolicies.PublicSubmit, httpContext =>
            {
                var reviewPolicy = httpContext.RequestServices
                    .GetRequiredService<IOptions<ReviewPolicyOptions>>()
                    .Value;

                if (!reviewPolicy.RateLimitingEnabled)
                {
                    return RateLimitPartition.GetNoLimiter("review-submit-disabled");
                }

                var ipKey = $"review-submit-ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
                var limit = Math.Max(1, reviewPolicy.PublicSubmitPermitLimitPerMinute);
                return RateLimitPartition.GetFixedWindowLimiter(
                    ipKey,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = limit,
                        Window = TimeSpan.FromMinutes(1),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
            });
        });

        var paymentOptions = builder.Configuration
            .GetSection(PaymentOptions.SectionName)
            .Get<PaymentOptions>() ?? new PaymentOptions();

        builder.Services.AddHttpClient(StripePaymentProvider.HttpClientName, client =>
        {
            client.BaseAddress = new Uri(paymentOptions.StripeApiBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(15);
        });

        var calendarOptions = builder.Configuration
            .GetSection(CalendarOptions.SectionName)
            .Get<CalendarOptions>() ?? new CalendarOptions();

        builder.Services.AddHttpClient(GoogleCalendarProvider.HttpClientName, client =>
        {
            client.BaseAddress = new Uri(calendarOptions.GoogleCalendarBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        builder.Services.AddHttpClient(MicrosoftGraphCalendarProvider.HttpClientName, client =>
        {
            client.BaseAddress = new Uri(calendarOptions.MicrosoftGraphBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        builder.Services.AddHttpClient(DohDnsRecordLookup.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/dns-json");
        });

        builder.Services.AddSingleton<IDnsRecordLookup, DohDnsRecordLookup>();
        builder.Services.AddScoped<ITenantContext, TenantContext>();
        builder.Services.AddScoped<ILanguageContext, LanguageContext>();
        builder.Services.AddScoped<ITenantResolver, TenantResolver>();
        builder.Services.AddScoped<ITenantHostResolver, TenantHostResolver>();
        builder.Services.AddScoped<ICircuitUserAccessor, CircuitUserAccessor>();
        builder.Services.AddScoped<CircuitHandler, TenantCircuitHandler>();
        builder.Services.AddScoped<ITenantThemeService, TenantContextThemeService>();

        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
        builder.Services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(connectionString));
        builder.Services.AddScoped<IDbContextFactory<AppDbContext>, ScopedAppDbContextFactory>();

        builder.Services
            .AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.SignIn.RequireConfirmedAccount = false;
                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = false;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddClaimsPrincipalFactory<ApplicationUserClaimsPrincipalFactory>()
            .AddDefaultTokenProviders();

        builder.Services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = "ZeroCoolVenue.Auth";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;
            options.LoginPath = "/login";
            options.AccessDeniedPath = "/access-denied";
            options.Events.OnRedirectToLogin = context =>
            {
                if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                }

                context.Response.Redirect(context.RedirectUri);
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                }

                context.Response.Redirect(context.RedirectUri);
                return Task.CompletedTask;
            };
        });

        builder.Services.AddScoped<IAuthorizationHandler, SameTenantAuthorizationHandler>();
        builder.Services.AddScoped<IAuthorizationHandler, VenueRoleAuthorizationHandler>();
        builder.Services.AddScoped<IAuthorizationHandler, VendorAccessAuthorizationHandler>();
        builder.Services.AddScoped<IAuthorizationHandler, VendorAccountAuthorizationHandler>();
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(AppPolicies.RequireAdministrator, policy =>
                policy.RequireAuthenticatedUser()
                    .RequireRole(AppRoles.Administrator)
                    .AddRequirements(new SameTenantRequirement()))
            .AddPolicy(AppPolicies.RequireVenueAdmin, policy =>
                policy.RequireAuthenticatedUser()
                    .AddRequirements(new VenueRoleRequirement(VenueMembershipRoles.Manager)))
            .AddPolicy(AppPolicies.RequireVenueReadOnly, policy =>
                policy.RequireAuthenticatedUser()
                    .AddRequirements(new VenueRoleRequirement(VenueMembershipRoles.ReadOnly)))
            .AddPolicy(AppPolicies.RequireVenueManager, policy =>
                policy.RequireAuthenticatedUser()
                    .AddRequirements(new VenueRoleRequirement(VenueMembershipRoles.Manager)))
            .AddPolicy(AppPolicies.RequireVenueOwner, policy =>
                policy.RequireAuthenticatedUser()
                    .AddRequirements(new VenueRoleRequirement(VenueMembershipRoles.Owner)))
            .AddPolicy(AppPolicies.RequireVenueCustomer, policy =>
                policy.RequireAuthenticatedUser()
                    .RequireRole(AppRoles.VenueCustomer)
                    .AddRequirements(new SameTenantRequirement()))
            .AddPolicy(AppPolicies.RequireVendor, policy =>
                policy.RequireAuthenticatedUser()
                    .RequireRole(AppRoles.Vendor)
                    .AddRequirements(new VendorAccessRequirement()))
            .AddPolicy(AppPolicies.RequireVendorAccount, policy =>
                policy.RequireAuthenticatedUser()
                    .RequireRole(AppRoles.Vendor)
                    .AddRequirements(new VendorAccountRequirement()))
            .AddPolicy(AppPolicies.RequireTenantAccess, policy =>
                policy.RequireAuthenticatedUser()
                    .AddRequirements(new SameTenantRequirement()));

        builder.Services.AddScoped<ICurrentUserService, HttpCurrentUserService>();
        builder.Services.AddScoped<IVenueMembershipService, VenueMembershipService>();
        builder.Services.AddScoped<IMfaService, MfaService>();
        builder.Services.AddScoped<IAuthService, AuthService>();
        builder.Services.AddScoped<IPlatformAdminService, PlatformAdminService>();
        builder.Services.AddScoped<IVenueSelfRegistrationService, VenueSelfRegistrationService>();
        builder.Services.AddScoped<IPlatformDirectoryService, PlatformDirectoryService>();
        builder.Services.AddScoped<ISaasBillingService, SaasBillingService>();
        builder.Services.AddScoped<IPlatformMultiVenueService, PlatformMultiVenueService>();
        builder.Services.AddScoped<IPlatformLanguageService, PlatformLanguageService>();
        builder.Services.AddScoped<IDomainVerificationService, DomainVerificationService>();
        builder.Services.AddScoped<IVenueAdminService, VenueAdminService>();
        builder.Services.AddScoped<IReviewSettingsService, ReviewSettingsService>();
        builder.Services.AddScoped<IReviewSchedulerService, ReviewSchedulerService>();
        builder.Services.AddSingleton<IReviewCaptchaVerifier, NoOpReviewCaptchaVerifier>();
        builder.Services.AddSingleton<IReviewPhotoSanitizer, SkiaReviewPhotoSanitizer>();
        builder.Services.AddScoped<IReviewPhotoStorageService, ReviewPhotoStorageService>();
        builder.Services.AddScoped<IReviewSubmissionService, ReviewSubmissionService>();
        builder.Services.AddScoped<IReviewDispatchService, ReviewDispatchService>();
        builder.Services.AddScoped<IReviewModerationService, ReviewModerationService>();
        builder.Services.AddScoped<IPublicReviewsService, PublicReviewsService>();
        builder.Services.AddScoped<IReviewRetentionService, ReviewRetentionService>();
        builder.Services.AddScoped<ISetupChecklistService, SetupChecklistService>();
        builder.Services.AddScoped<ISetupGuidedMediaService, SetupGuidedMediaService>();
        builder.Services.AddScoped<ISetupPresetProvider, UnavailableSetupPresetProvider>();
        builder.Services.AddScoped<ISetupDesignService, SetupDesignService>();
        builder.Services.AddScoped<ISetupPackagesService, SetupPackagesService>();
        builder.Services.AddScoped<ISetupContractService, SetupContractService>();
        builder.Services.AddScoped<ISetupLanguagesService, SetupLanguagesService>();
        builder.Services.AddSingleton<ISetupExternalNavigationPolicy, DefaultSetupExternalNavigationPolicy>();
        builder.Services.AddSingleton<IStripeConnectClient, StripeConnectClient>();
        builder.Services.AddScoped<ISetupPaymentsService, SetupPaymentsService>();
        builder.Services.AddScoped<ISetupVendorsService, SetupVendorsService>();
        builder.Services.AddScoped<ISetupGoLiveService, SetupGoLiveService>();
        builder.Services.AddScoped<IPlatformGoLiveReviewService, PlatformGoLiveReviewService>();
        builder.Services.AddScoped<ISetupDoneForYouService, SetupDoneForYouService>();
        builder.Services.AddScoped<IPlatformDoneForYouService, PlatformDoneForYouService>();
        builder.Services.AddScoped<IAdminAssistService, AdminAssistService>();
        builder.Services.AddScoped<IOnboardingMetricsService, OnboardingMetricsService>();
        builder.Services.AddScoped<ISupportTouchService, SupportTouchService>();
        builder.Services.AddScoped<ISetupStallReminderService, SetupStallReminderService>();
        builder.Services.AddScoped<ISitePreviewContext, SitePreviewContext>();
        builder.Services.AddScoped<ISitePublishingService, SitePublishingService>();
        builder.Services.AddScoped<IAdminVenueContextService, AdminVenueContextService>();
        builder.Services.AddScoped<IOwnerRollupService, OwnerRollupService>();
        builder.Services.AddScoped<ISelfServeLocationService, SelfServeLocationService>();
        builder.Services.AddScoped<IVenueCloneService, VenueCloneService>();
        builder.Services.AddSingleton<IMediaStorageProviderFactory, MediaStorageProviderFactory>();
        builder.Services.AddScoped<IGalleryMediaService, GalleryMediaService>();
        builder.Services.AddSingleton<INotificationProviderFactory, NotificationProviderFactory>();
        builder.Services.AddSingleton<INotificationTemplateRenderer, NotificationTemplateRenderer>();
        builder.Services.AddScoped<INotificationService, NotificationService>();
        builder.Services.AddSingleton<StubCalendarStore>();
        builder.Services.AddSingleton<ICalendarProviderFactory, CalendarProviderFactory>();
        builder.Services.AddScoped<ICalendarSyncService, CalendarSyncService>();
        builder.Services.AddScoped<IStorefrontCatalogService, StorefrontCatalogService>();
        builder.Services.AddScoped<IOwnerLocationsDirectoryService, OwnerLocationsDirectoryService>();
        builder.Services.AddScoped<IHomePageService, HomePageService>();
        builder.Services.AddScoped<ICmsService, CmsService>();
        builder.Services.AddScoped<ILocalizationService, LocalizationService>();
        builder.Services.AddScoped<IUiStringLocalizer, UiStringLocalizer>();
        builder.Services.AddSingleton<ITourSlotEngine, TourSlotEngine>();
        builder.Services.AddScoped<ITourBookingService, TourBookingService>();
        builder.Services.AddScoped<IPipelineService, PipelineService>();
        builder.Services.AddScoped<IEventSheetLifecycleService, EventSheetLifecycleService>();
        builder.Services.AddScoped<IEventSheetService, EventSheetService>();
        builder.Services.AddScoped<IEventSheetVendorService, EventSheetVendorService>();
        builder.Services.AddScoped<IEventSheetConflictService, EventSheetConflictService>();
        builder.Services.AddScoped<IEventSheetCoupleService, EventSheetCoupleService>();
        builder.Services.AddScoped<IEventSheetVendorViewService, EventSheetVendorViewService>();
        builder.Services.AddScoped<IEventSheetShareService, EventSheetShareService>();
        builder.Services.AddSingleton<IEventSheetTemplateSeedProvider, DefaultEventSheetTemplateSeedProvider>();
        builder.Services.AddScoped<IEventSheetTemplateService, EventSheetTemplateService>();
        builder.Services.AddSingleton<IPaymentProviderFactory, PaymentProviderFactory>();
        builder.Services.AddScoped<IPaymentService, PaymentService>();
        builder.Services.AddScoped<IPackageModelerService, PackageModelerService>();
        builder.Services.AddScoped<ICustomerPortalService, CustomerPortalService>();
        builder.Services.AddScoped<IVendorManagementService, VendorManagementService>();
        builder.Services.AddScoped<IVendorMarketplaceService, VendorMarketplaceService>();
        builder.Services.AddScoped<IVendorConnectionService, VendorConnectionService>();
        builder.Services.AddScoped<IVendorAvailabilityService, VendorAvailabilityService>();
        builder.Services.AddScoped<ISharedVendorRelationshipService, SharedVendorRelationshipService>();
        builder.Services.AddScoped<IVendorOfferingService, VendorOfferingService>();
        builder.Services.AddScoped<IVendorCatalogService, VendorCatalogService>();
        builder.Services.AddScoped<IVenueRequirementRuleService, VenueRequirementRuleService>();
        builder.Services.AddScoped<IVendorComplianceService, VendorComplianceService>();
        builder.Services.AddScoped<IVendorSettlementService, VendorSettlementService>();
        builder.Services.AddScoped<IVendorBookingRequestService, VendorBookingRequestService>();
        builder.Services.AddHostedService<VendorHoldExpiryBackgroundService>();
        builder.Services.AddHostedService<VendorDocumentReminderBackgroundService>();
        builder.Services.AddHostedService<SetupStallReminderBackgroundService>();
        builder.Services.AddHostedService<ReviewSchedulerBackgroundService>();

        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents();

        var app = builder.Build();

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        app.UseForwardedHeaders();
        app.UseStaticFiles();
        app.UseMiddleware<TenantResolutionMiddleware>();
        app.UseMiddleware<LanguageResolutionMiddleware>();
        app.UseAuthentication();
        app.UseMiddleware<AdminVenueContextMiddleware>();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.UseMiddleware<SitePreviewMiddleware>();
        app.UseMiddleware<UnpublishedVenueGuardMiddleware>();
        app.UseAntiforgery();

        app.MapHealthEndpoint();
        app.MapAuthEndpoints();
        app.MapMfaEndpoints();
        app.MapPlatformAdminEndpoints();
        app.MapVenueSelfRegistrationEndpoints();
        app.MapPlatformMultiVenueEndpoints();
        app.MapVenueAdminEndpoints();
        app.MapReviewSettingsEndpoints();
        app.MapReviewSubmissionEndpoints();
        app.MapReviewDispatchEndpoints();
        app.MapReviewModerationEndpoints();
        app.MapPublicReviewsEndpoints();
        app.MapSetupChecklistEndpoints();
        app.MapSetupGuidedMediaEndpoints();
        app.MapSetupDesignEndpoints();
        app.MapSetupPackagesEndpoints();
        app.MapSetupContractEndpoints();
        app.MapSetupLanguagesEndpoints();
        app.MapSetupPaymentsEndpoints();
        app.MapSetupVendorsEndpoints();
        app.MapSetupGoLiveEndpoints();
        app.MapSetupDoneForYouEndpoints();
        app.MapSetupOnboardingMetricsEndpoints();
        app.MapSitePublishingEndpoints();
        app.MapOwnerRollupEndpoints();
        app.MapSelfServeLocationEndpoints();
        app.MapVenueCloneEndpoints();
        app.MapGalleryEndpoints();
        app.MapNotificationEndpoints();
        app.MapCalendarEndpoints();
        app.MapStorefrontEndpoints();
        app.MapOwnerLocationsEndpoints();
        app.MapHomePageEndpoints();
        app.MapCmsEndpoints();
        app.MapTourEndpoints();
        app.MapPipelineEndpoints();
        app.MapEventSheetEndpoints();
        app.MapEventSheetVendorEndpoints();
        app.MapEventSheetConflictEndpoints();
        app.MapEventSheetCoupleEndpoints();
        app.MapEventSheetVendorViewEndpoints();
        app.MapEventSheetShareEndpoints();
        app.MapEventSheetTemplateEndpoints();
        app.MapPaymentEndpoints();
        app.MapPackageModelerEndpoints();
        app.MapCustomerPortalEndpoints();
        app.MapVendorManagementEndpoints();
        app.MapVendorMarketplaceEndpoints();
        app.MapVendorConnectionEndpoints();
        app.MapVendorAvailabilityEndpoints();
        app.MapSharedVendorEndpoints();
        app.MapVendorOfferingEndpoints();
        app.MapVendorCatalogEndpoints();
        app.MapVenueRequirementRuleEndpoints();
        app.MapVendorComplianceEndpoints();
        app.MapVendorSettlementEndpoints();
        app.MapVendorBookingRequestEndpoints();
        app.MapStaticAssets();
        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode()
            .AddAdditionalAssemblies(typeof(MainLayout).Assembly);

        await DatabaseInitializer.InitializeAsync(app.Services);
        await app.RunAsync();
    }
}
