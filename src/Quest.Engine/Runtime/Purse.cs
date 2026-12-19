using System.Globalization;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;

namespace Quest.Engine.Runtime;

/// <summary>
/// Coins as money: what a purse is worth in the smallest coin, paying with change given, and
/// saying sums the way people do ("2 silver and 4 copper"). Coin values come from each coin stat's
/// <c>worth</c>, so packs can mint their own.
/// </summary>
public sealed class Purse(GameSession game)
{
    private IReadOnlyList<StatDefinition> Coins =>
        [.. game.Stats.Catalogue.All.Where(s => s.Kind == StatKind.Coin && s.Worth > 0).OrderByDescending(s => s.Worth)];

    /// <summary>Everything the entity carries, in the smallest coin.</summary>
    public double Total(Entity who) => Coins.Sum(c => Math.Floor(game.Stats.Value(who.Id, c.Id)) * c.Worth);

    public bool CanAfford(Entity who, double amount) => Total(who) >= amount;

    /// <summary>Pays an amount, taking whole coins and getting change back. False if they can't afford it.</summary>
    public bool Pay(Entity who, double amount, Cause cause)
    {
        var total = Total(who);
        if (amount <= 0)
        {
            return true;
        }

        if (total < amount)
        {
            return false;
        }

        Set(who, total - amount, cause);
        return true;
    }

    /// <summary>Gives an amount, as the fewest coins.</summary>
    public void Give(Entity who, double amount, Cause cause) => Set(who, Total(who) + amount, cause);

    private void Set(Entity who, double total, Cause cause)
    {
        var left = Math.Round(total);
        foreach (var coin in Coins)
        {
            var count = Math.Floor(left / coin.Worth);
            left -= count * coin.Worth;
            if (game.Stats.Value(who.Id, coin.Id) != count)
            {
                game.Ledger.SetBase(who.Id, coin.Id, count, cause);
            }
        }
    }

    /// <summary>"2 silver and 4 copper", "a copper", "nothing".</summary>
    public string Describe(double amount)
    {
        var left = Math.Round(amount);
        var parts = new List<string>();
        foreach (var coin in Coins)
        {
            var count = (int)Math.Floor(left / coin.Worth);
            left -= count * coin.Worth;
            if (count > 0)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{count} {coin.Name.ToLowerInvariant()}"));
            }
        }

        return parts.Count == 0 ? "nothing" : Text.List(parts);
    }

    /// <summary>Reads "3 silver, 10 copper" into an amount in the smallest coin.</summary>
    public double Parse(string text)
    {
        var total = 0.0;
        foreach (var part in text.Split([',', '&'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var words = part.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 2 && double.TryParse(words[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var count) &&
                Coins.FirstOrDefault(c => c.Name.Equals(words[1].TrimEnd('s'), StringComparison.OrdinalIgnoreCase) || c.Id.Name == words[1]) is { } coin)
            {
                total += count * coin.Worth;
            }
        }

        return total;
    }
}
