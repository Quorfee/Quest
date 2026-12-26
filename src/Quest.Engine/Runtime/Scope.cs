using Quest.Engine.Parsing;
using Quest.Engine.State;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

/// <summary>Builds the list of things the player can refer to right now.</summary>
public sealed class ScopeBuilder(GameSession game)
{
    public IReadOnlyList<Referent> Build(Entity actor)
    {
        var items = game.Items;
        var referents = new List<Referent>();
        var place = game.PlaceOf(actor);
        var canSee = game.Light.CanSee(actor);

        // What you carry you can always feel for, even in the dark.
        foreach (var item in items.Contents(actor))
        {
            var slot = item.Flag(Props.Worn) ? "worn" : item.Flag(Props.Wielded) ? "right hand" : null;
            referents.Add(ItemReferent(item, salience: 2) with { Slot = slot });
            if (items.IsOpenContainer(item))
            {
                referents.AddRange(items.AllCarried(item).Select(i => ItemReferent(i, 1)));
            }
        }

        if (place is null || !canSee)
        {
            return referents;
        }

        foreach (var item in items.ItemsIn(place))
        {
            referents.Add(ItemReferent(item, 0));
            if (items.IsOpenContainer(item))
            {
                referents.AddRange(items.AllCarried(item).Select(i => ItemReferent(i, -1)));
            }
        }

        // Doors hung in this place's doorways, seen from either side.
        foreach (var door in place.Portals.Select(game.Doors.DoorOn).OfType<Entity>().Distinct())
        {
            referents.Add(ItemReferent(door, -1));
        }

        foreach (var being in game.BeingsIn(place).Where(b => b != actor))
        {
            referents.Add(new Referent(
                $"e{being.Id.Value}",
                being.Kind == EntityKind.Npc && being.Flag(Props.Proper) && !game.People.KnowsName(being) ? game.People.Label(being) : being.Name,
                game.People.Nouns(being),
                game.People.Adjectives(being))
            {
                Proper = being.Flag(Props.Proper) && (being.Kind != EntityKind.Npc || game.People.KnowsName(being)),
                Entity = being.Id,
                Animate = true,
                Salience = 1,
            });
        }

        foreach (var feature in game.FeaturesOf(place))
        {
            referents.Add(new Referent($"f{feature.Key}", feature.Name, feature.Nouns, feature.Adjectives) { Salience = -2 });
        }

        referents.Add(PlaceReferent(place, -1, here: true));
        foreach (var other in game.VisiblePlaces(actor))
        {
            referents.Add(PlaceReferent(other, -3, here: false));
        }

        return referents;

        Referent ItemReferent(Entity item, int salience) =>
            Referent.ForEntity(item, items.Nouns(item), items.Adjectives(item)) with { Salience = salience };
    }

    private static Referent PlaceReferent(Place place, int salience, bool here)
    {
        var words = place.Name.Split(' ').Where(w => w is not ("the" or "a" or "an" or "of")).ToList();
        var nouns = (place.Area?.Nouns ?? []).Concat(words.Count > 0 ? [words[^1]] : []);
        if (here)
        {
            nouns = nouns.Append("here").Append(place.Kind == PlaceKind.Room ? "room" : place.Kind.ToString().ToLowerInvariant());
        }

        return new Referent($"p{place.Key}", place.Name, [.. nouns.Distinct()], words) { Salience = salience };
    }
}
