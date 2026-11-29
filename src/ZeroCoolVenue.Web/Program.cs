using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Layout;
using ZeroCoolVenue.Web.Components;
using ZeroCoolVenue.Web.Features.Health.GetHealth;
using ZeroCoolVenue.Web.Features.Theming;

namespace ZeroCoolVenue.Web;

public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<ITenantThemeService, DefaultTenantThemeService>();
        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents();

        var app = builder.Build();

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        app.UseStaticFiles();
        app.UseAntiforgery();

        app.MapHealthEndpoint();
        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode()
            .AddAdditionalAssemblies(typeof(MainLayout).Assembly);

        app.Run();
    }
}
