using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Layout;
using ZeroCoolVenue.Web.Components;
using ZeroCoolVenue.Web.Features.Health.GetHealth;
using ZeroCoolVenue.Web.Features.Theming;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web;

public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddMemoryCache();
        builder.Services.Configure<TenancyOptions>(
            builder.Configuration.GetSection(TenancyOptions.SectionName));

        builder.Services.AddScoped<ITenantContext, TenantContext>();
        builder.Services.AddScoped<ITenantResolver, TenantResolver>();
        builder.Services.AddScoped<ITenantThemeService, TenantContextThemeService>();

        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
        builder.Services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(connectionString));

        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents();

        var app = builder.Build();

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        app.UseStaticFiles();
        app.UseMiddleware<TenantResolutionMiddleware>();
        app.UseAntiforgery();

        app.MapHealthEndpoint();
        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode()
            .AddAdditionalAssemblies(typeof(MainLayout).Assembly);

        app.Run();
    }
}
