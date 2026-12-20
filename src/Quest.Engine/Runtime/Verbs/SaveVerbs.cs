using Quest.Engine.Core;

namespace Quest.Engine.Runtime.Verbs;

/// <summary>Saving and restoring, and the save policies a pack can choose between.</summary>
internal sealed class SaveVerbs : IEngineModule
{
    public void Register(HandlerRegistry registry)
    {
        registry.Register<IVerbHandler>(BuiltIns.Base("save"), new Verb(Save));
        registry.Register<IVerbHandler>(BuiltIns.Base("restore"), new Verb(Restore));
        registry.Register<ISavePolicy>(BuiltIns.Base("on-demand"), new OnDemandSaves());
        registry.Register<ISavePolicy>(BuiltIns.Base("sleep"), new PlaceTagSaves(["bed", "inn"], "You can only save where you can sleep: a bed or an inn."));
        registry.Register<ISavePolicy>(BuiltIns.Base("shrine"), new ShrineSaves());
    }

    /// <summary>Where a named save lives. Names are reduced to letters, digits and hyphens.</summary>
    internal static string? PathFor(GameSession game, string? name)
    {
        if (game.SaveDirectory is null)
        {
            return null;
        }

        var clean = new string((name ?? "quest").ToLowerInvariant().Select(ch => char.IsAsciiLetterOrDigit(ch) ? ch : '-').ToArray()).Trim('-');
        return Path.Combine(game.SaveDirectory, (clean.Length == 0 ? "quest" : clean) + SaveGame.Extension);
    }

    private static void Save(ActionContext c)
    {
        var game = c.Game;
        var path = PathFor(game, c.Frame.Topic);
        if (path is null)
        {
            c.Fail("Saving is turned off.");
            return;
        }

        if (game.Over)
        {
            c.Fail("The story is over; there's nothing to save.");
            return;
        }

        var policy = game.Handlers.Resolve<ISavePolicy>(Id.Qualify(game.Content.Setting("save-policy") ?? "on-demand", "base"));
        if (policy.WhyNot(game) is { } reason)
        {
            c.Fail(reason);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        SaveGame.Write(game, path);
        c.Say($"Saved as \"{Path.GetFileNameWithoutExtension(path)}\".");
    }

    private static void Restore(ActionContext c)
    {
        var game = c.Game;
        var path = PathFor(game, c.Frame.Topic);
        if (path is null)
        {
            c.Fail("Saving is turned off, so there's nothing to restore.");
            return;
        }

        try
        {
            SaveGame.Read(game, path);
        }
        catch (SaveGameException e)
        {
            c.Fail(e.Message);
            return;
        }

        c.Say("Restored.");
        game.Describer.Describe(game.Player, c.Output, full: true);
    }
}

/// <summary>Save whenever you like.</summary>
internal sealed class OnDemandSaves : ISavePolicy
{
    public string? WhyNot(GameSession game) => null;
}

/// <summary>Save only in places with one of the given tags.</summary>
internal sealed class PlaceTagSaves(string[] tags, string refusal) : ISavePolicy
{
    public string? WhyNot(GameSession game) =>
        game.CurrentPlace?.Area?.Tags.Any(tags.Contains) == true ? null : refusal;
}

/// <summary>Save only at a shrine: a place tagged shrine, a faith's shrine or holy site, or a priest's house.</summary>
internal sealed class ShrineSaves : ISavePolicy
{
    public string? WhyNot(GameSession game) =>
        game.CurrentPlace?.Area?.Tags.Contains("shrine") == true || game.Factions.ShrineHere() is not null ? null : "You can only save at a shrine.";
}
