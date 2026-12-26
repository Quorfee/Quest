using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

/// <summary>
/// Where the people of a generated settlement work: indoor trades in premises of their own (an inn,
/// a smithy), traders at the market in the middle, field hands out beyond the houses and fishers at
/// the water's edge, so nobody plies a trade in the street that belongs somewhere else.
/// </summary>
public sealed partial class PeopleService
{
    internal static readonly Id PremisesProp = Id.Of("base", "premises");

    /// <summary>The values an occupation's <c>works</c> can take.</summary>
    public static readonly IReadOnlyList<string> WorkSites = ["indoors", "outdoors", "market", "fields", "waterside"];

    /// <summary>The cell someone of an occupation works at, living in a given house.</summary>
    private BlockPos WorkSite(IslandGenerator island, Settlement settlement, IslandGenerator.Dwelling house, OccupationDefinition occupation, int variant) =>
        occupation.Works switch
        {
            "indoors" => house.Inside,
            "market" => island.StartIn(settlement),
            "fields" => island.FieldsBeyond(settlement, house, variant) ?? OutsideDoor(house),
            "waterside" => island.WatersideNear(settlement, house) ?? island.FieldsBeyond(settlement, house, variant) ?? OutsideDoor(house),
            _ => OutsideDoor(house),
        };

    /// <summary>Marks a house as the premises of a trade, which names and describes it, unless it already is one.</summary>
    private void OpenPremises(IslandGenerator.Dwelling house, OccupationDefinition occupation, Cause cause)
    {
        if (occupation.Premises is not { } premises || Game.World.Entities.Any(e => e.Kind == EntityKind.Place && e.Position == house.Inside && e.Property(PremisesProp) is not null))
        {
            return;
        }

        var marker = Game.MarkPlace(house.Inside, premises.Name, cause);
        Game.Ledger.SetProperty(marker.Id, PremisesProp, occupation.Id.ToString(), cause);
    }

    /// <summary>What sort of premises a place is, if someone's trade has made it one.</summary>
    public PremisesDefinition? PremisesOf(Place place) =>
        Game.World.Entities
            .Where(e => e.Kind == EntityKind.Place && e.Position is { } at && e.Property(PremisesProp) is not null && Game.Places.PlaceAt(at) == place)
            .Select(e => Game.Content.Occupations.GetValueOrDefault(Id.Parse(e.Property(PremisesProp)!))?.Premises)
            .FirstOrDefault(p => p is not null);

    /// <summary>
    /// Brings a game saved before people had looks and proper workplaces up to date: strangers get a
    /// look, trades move to where they belong, and anyone already met is still known by name.
    /// </summary>
    internal void BringUpToDate()
    {
        var cause = Cause.Of("the world catches up");
        var old = Game.World.Entities
            .Where(e => e.Kind == EntityKind.Npc && e.Property(LooksProp) is null && e.Property(EpithetProp) is null)
            .OrderBy(e => e.Id.Value)
            .ToList();
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var npc in old)
        {
            GiveLooks(npc, taken, cause);
            if (npc.Property(EpithetProp) is not null && Game.Gossip.Meetings(npc) > 0)
            {
                LearnName(npc, Learned.Called, cause);
            }

            if (TierOf(npc) != Tiers.Template || Game.Overland.Island is not { } island || OccupationOf(npc) is not { } occupation
                || npc.Property(HouseholdProp)?.Split('#') is not [var town, var number]
                || !int.TryParse(number, CultureInfo.InvariantCulture, out var h)
                || island.Plan.Settlements.FirstOrDefault(s => s.Name == town) is not { } settlement
                || island.HousesOf(settlement) is not { } houses || h >= houses.Count)
            {
                continue;
            }

            OpenPremises(houses[h], occupation, cause);
            Game.Ledger.SetProperty(npc.Id, WorkProp, FormatPos(WorkSite(island, settlement, houses[h], occupation, (int)npc.Id.Value)), cause);
            Game.Ledger.SetProperty(npc.Id, ActivityProp, null, cause);
        }
    }
}
