using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence;

public sealed record EventSheetTemplateSeedItemDefinition(
    string AnchorType,
    int OffsetMinutes,
    int DurationMinutes,
    string Title,
    string TitleLocalizationKey,
    string Category,
    string DefaultOwnerType,
    bool IsExclusive,
    string Visibility);

public sealed record EventSheetTemplateSeedDefinition(
    Guid Id,
    string EventType,
    string Name,
    string NameLocalizationKey,
    string? DefaultLayoutNotes,
    IReadOnlyList<EventSheetTemplateSeedItemDefinition> Items);

/// <summary>
/// Seam for platform event-type template seeds so Starter Presets can plug in later without a competing preset system.
/// </summary>
public interface IEventSheetTemplateSeedProvider
{
    IReadOnlyList<EventSheetTemplateSeedDefinition> GetPlatformSeeds();
}

public sealed class DefaultEventSheetTemplateSeedProvider : IEventSheetTemplateSeedProvider
{
    public static readonly Guid WeddingTemplateId = Guid.Parse("70000000-0000-0000-0000-000000000001");
    public static readonly Guid QuinceaneraTemplateId = Guid.Parse("70000000-0000-0000-0000-000000000002");
    public static readonly Guid CorporateTemplateId = Guid.Parse("70000000-0000-0000-0000-000000000003");
    public static readonly Guid PartyTemplateId = Guid.Parse("70000000-0000-0000-0000-000000000004");
    public static readonly Guid BlankTemplateId = Guid.Parse("70000000-0000-0000-0000-000000000005");

    public IReadOnlyList<EventSheetTemplateSeedDefinition> GetPlatformSeeds() =>
    [
        new(
            Id: WeddingTemplateId,
            EventType: EventTemplateTypes.Wedding,
            Name: "Wedding",
            NameLocalizationKey: UiStringKeys.EventSheetTemplateNameWedding,
            DefaultLayoutNotes: "Ceremony seating + reception rounds, sweetheart table, gift & cake tables.",
            Items:
            [
                new(TemplateAnchorTypes.RentalStart, 0, 120, "Venue Opens & Vendor Load-In", UiStringKeys.EventSheetTemplateItemVenueOpensLoadIn, TimelineCategories.LoadIn, TimelineOwnerTypes.Venue, false, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.EventStart, -90, 60, "Room Setup & Final Walkthrough", UiStringKeys.EventSheetTemplateItemRoomSetupWalkthrough, TimelineCategories.Setup, TimelineOwnerTypes.Venue, false, TimelineVisibilities.VenueOnly),
                new(TemplateAnchorTypes.EventStart, -30, 30, "Guest Arrival & Seating", UiStringKeys.EventSheetTemplateItemGuestArrivalSeating, TimelineCategories.Setup, TimelineOwnerTypes.Venue, false, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.EventStart, 0, 45, "Ceremony", UiStringKeys.EventSheetTemplateItemCeremony, TimelineCategories.Ceremony, TimelineOwnerTypes.Couple, true, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.EventStart, 45, 60, "Cocktail Hour & Photos", UiStringKeys.EventSheetTemplateItemCocktailHourPhotos, TimelineCategories.Reception, TimelineOwnerTypes.Couple, false, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.EventStart, 105, 90, "Grand Entrance & Dinner Service", UiStringKeys.EventSheetTemplateItemDinnerService, TimelineCategories.MealService, TimelineOwnerTypes.Vendor, true, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.EventStart, 195, 120, "Toasts, Cake & Dancing", UiStringKeys.EventSheetTemplateItemToastsDancing, TimelineCategories.Entertainment, TimelineOwnerTypes.Vendor, false, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.RentalEnd, -60, 60, "Last Call, Teardown & Clear-Out", UiStringKeys.EventSheetTemplateItemTeardownClearOut, TimelineCategories.Teardown, TimelineOwnerTypes.Venue, false, TimelineVisibilities.Shared)
            ]),
        new(
            Id: QuinceaneraTemplateId,
            EventType: EventTemplateTypes.Quinceanera,
            Name: "Quinceañera",
            NameLocalizationKey: UiStringKeys.EventSheetTemplateNameQuinceanera,
            DefaultLayoutNotes: "Main dance floor, honor court seating, cake display, and gift table.",
            Items:
            [
                new(TemplateAnchorTypes.RentalStart, 0, 120, "Venue Opens & Vendor Load-In", UiStringKeys.EventSheetTemplateItemVenueOpensLoadIn, TimelineCategories.LoadIn, TimelineOwnerTypes.Venue, false, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.EventStart, -30, 30, "Guest Arrival & Seating", UiStringKeys.EventSheetTemplateItemGuestArrivalSeating, TimelineCategories.Setup, TimelineOwnerTypes.Venue, false, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.EventStart, 0, 30, "Court Presentation & Grand Entrance", UiStringKeys.EventSheetTemplateItemCourtPresentation, TimelineCategories.Ceremony, TimelineOwnerTypes.Couple, true, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.EventStart, 30, 60, "Waltz, Changing of Shoes & Toast", UiStringKeys.EventSheetTemplateItemWaltzToast, TimelineCategories.Ceremony, TimelineOwnerTypes.Couple, true, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.EventStart, 90, 90, "Dinner Service", UiStringKeys.EventSheetTemplateItemDinnerService, TimelineCategories.MealService, TimelineOwnerTypes.Vendor, false, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.EventStart, 180, 150, "Surprise Dance & Open Dancing", UiStringKeys.EventSheetTemplateItemOpenDancing, TimelineCategories.Entertainment, TimelineOwnerTypes.Vendor, false, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.RentalEnd, -60, 60, "Last Call, Teardown & Clear-Out", UiStringKeys.EventSheetTemplateItemTeardownClearOut, TimelineCategories.Teardown, TimelineOwnerTypes.Venue, false, TimelineVisibilities.Shared)
            ]),
        new(
            Id: CorporateTemplateId,
            EventType: EventTemplateTypes.Corporate,
            Name: "Corporate Event",
            NameLocalizationKey: UiStringKeys.EventSheetTemplateNameCorporate,
            DefaultLayoutNotes: "Registration desk, A/V podium & screen, theater or classroom seating.",
            Items:
            [
                new(TemplateAnchorTypes.RentalStart, 0, 90, "Venue Opens & A/V Load-In", UiStringKeys.EventSheetTemplateItemAvLoadIn, TimelineCategories.LoadIn, TimelineOwnerTypes.Venue, false, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.EventStart, -30, 30, "Registration & Check-In", UiStringKeys.EventSheetTemplateItemRegistrationCheckIn, TimelineCategories.Setup, TimelineOwnerTypes.Venue, false, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.EventStart, 0, 90, "Welcome & Keynote Session", UiStringKeys.EventSheetTemplateItemKeynoteSession, TimelineCategories.Reception, TimelineOwnerTypes.Other, true, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.EventStart, 90, 60, "Networking & Meal Service", UiStringKeys.EventSheetTemplateItemNetworkingMeal, TimelineCategories.MealService, TimelineOwnerTypes.Vendor, false, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.EventStart, 150, 90, "Program Wrap-Up & Closing Remarks", UiStringKeys.EventSheetTemplateItemClosingRemarks, TimelineCategories.Other, TimelineOwnerTypes.Other, false, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.RentalEnd, -60, 60, "Teardown & Clear-Out", UiStringKeys.EventSheetTemplateItemTeardownClearOut, TimelineCategories.Teardown, TimelineOwnerTypes.Venue, false, TimelineVisibilities.Shared)
            ]),
        new(
            Id: PartyTemplateId,
            EventType: EventTemplateTypes.Party,
            Name: "Private Party",
            NameLocalizationKey: UiStringKeys.EventSheetTemplateNameParty,
            DefaultLayoutNotes: "Cocktail tables, buffet/bar stations, and open mingling floor.",
            Items:
            [
                new(TemplateAnchorTypes.RentalStart, 0, 90, "Venue Opens & Vendor Load-In", UiStringKeys.EventSheetTemplateItemVenueOpensLoadIn, TimelineCategories.LoadIn, TimelineOwnerTypes.Venue, false, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.EventStart, 0, 45, "Guest Arrival & Welcome Drinks", UiStringKeys.EventSheetTemplateItemWelcomeDrinks, TimelineCategories.Reception, TimelineOwnerTypes.Venue, false, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.EventStart, 45, 75, "Food Service & Toasts", UiStringKeys.EventSheetTemplateItemDinnerService, TimelineCategories.MealService, TimelineOwnerTypes.Vendor, false, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.EventStart, 120, 120, "Music & Open Dancing", UiStringKeys.EventSheetTemplateItemOpenDancing, TimelineCategories.Entertainment, TimelineOwnerTypes.Vendor, false, TimelineVisibilities.Shared),
                new(TemplateAnchorTypes.RentalEnd, -60, 60, "Last Call, Teardown & Clear-Out", UiStringKeys.EventSheetTemplateItemTeardownClearOut, TimelineCategories.Teardown, TimelineOwnerTypes.Venue, false, TimelineVisibilities.Shared)
            ]),
        new(
            Id: BlankTemplateId,
            EventType: EventTemplateTypes.Blank,
            Name: "Blank Event Sheet",
            NameLocalizationKey: UiStringKeys.EventSheetTemplateNameBlank,
            DefaultLayoutNotes: null,
            Items: [])
    ];
}

public static class EventSheetTemplateSeeder
{
    public static async Task<int> SeedPlatformTemplatesAsync(
        AppDbContext dbContext,
        TimeProvider timeProvider,
        IEventSheetTemplateSeedProvider? seedProvider = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var provider = seedProvider ?? new DefaultEventSheetTemplateSeedProvider();
        var definitions = provider.GetPlatformSeeds();
        if (definitions.Count == 0)
        {
            return 0;
        }

        var existingIds = (await dbContext.EventSheetTemplates
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.IsPlatformSeed && t.TenantId == null)
            .Select(t => t.Id)
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var nowUtc = timeProvider.GetUtcNow();
        var createdCount = 0;

        foreach (var def in definitions)
        {
            if (existingIds.Contains(def.Id))
            {
                continue;
            }

            var template = new EventSheetTemplate
            {
                Id = def.Id,
                TenantId = null,
                IsPlatformSeed = true,
                Name = def.Name,
                NameLocalizationKey = def.NameLocalizationKey,
                EventType = def.EventType,
                DefaultPackageId = null,
                DefaultLayoutNotes = def.DefaultLayoutNotes,
                DefaultContactPromptsJson = "[]",
                IsActive = true,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            };

            for (var i = 0; i < def.Items.Count; i++)
            {
                var item = def.Items[i];
                template.Items.Add(new EventSheetTemplateItem
                {
                    Id = Guid.NewGuid(),
                    TenantId = null,
                    TemplateId = template.Id,
                    AnchorType = item.AnchorType,
                    OffsetMinutes = item.OffsetMinutes,
                    DurationMinutes = item.DurationMinutes,
                    Title = item.Title,
                    TitleLocalizationKey = item.TitleLocalizationKey,
                    Category = item.Category,
                    DefaultOwnerType = item.DefaultOwnerType,
                    IsExclusive = item.IsExclusive,
                    Visibility = item.Visibility,
                    SortOrder = i
                });
            }

            dbContext.EventSheetTemplates.Add(template);
            createdCount++;
        }

        if (createdCount > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return createdCount;
    }
}
