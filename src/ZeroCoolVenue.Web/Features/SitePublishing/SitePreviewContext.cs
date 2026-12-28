using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.SitePublishing;
using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Web.Features.SitePublishing;

public sealed class SitePreviewContext : ISitePreviewContext
{
    public bool IsPreviewActive { get; private set; }
    public bool HasDraft => DraftSnapshot is not null;
    public SiteSnapshotPayload? DraftSnapshot { get; private set; }
    public TenantThemeSnapshot? DraftTheme { get; private set; }
    public HomePageResponse? DraftHomePage { get; private set; }

    public void SetPreview(
        SiteSnapshotPayload? draftSnapshot,
        TenantThemeSnapshot? draftTheme,
        HomePageResponse? draftHomePage)
    {
        IsPreviewActive = true;
        DraftSnapshot = draftSnapshot;
        DraftTheme = draftTheme;
        DraftHomePage = draftHomePage;
    }

    public void Clear()
    {
        IsPreviewActive = false;
        DraftSnapshot = null;
        DraftTheme = null;
        DraftHomePage = null;
    }
}
