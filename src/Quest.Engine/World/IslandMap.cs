using System.Text;

namespace Quest.Engine.World;

/// <summary>
/// A character map of an island plan, one character per cell, north at the top: for previewing a seed
/// and for debugging. Settlements are letters (C city, T town, V village, h hamlet), roads '+', crossings
/// '=' (bridge), ':' (ford) and '~' (ferry), set pieces '*'.
/// </summary>
public static class IslandMap
{
    public const string Key =
        "Key: . sea  ~ lake  , coast  \" grass  & forest  ; heath  m moor  _ marsh  n hills  ^ mountains  " +
        "| river  + road  = bridge  : ford  ~ ferry  C city  T town  V village  h hamlet  * set piece";

    public static string Render(IslandPlan plan, int step = 1)
    {
        var roads = plan.Roads.SelectMany(r => r.Cells).ToHashSet();
        var crossings = plan.Crossings.ToDictionary(c => c.Cell, c => c.Kind);
        var settlements = plan.Settlements.ToDictionary(s => s.Cell);
        var pieces = plan.SetPieces.Select(p => p.Cell).ToHashSet();
        var text = new StringBuilder();
        for (var y = plan.Size - 1; y >= 0; y -= step)
        {
            for (var x = 0; x < plan.Size; x += step)
            {
                var c = new PlanCell(x, y);
                text.Append(
                    settlements.TryGetValue(c, out var s) ? s.Kind switch { SettlementKind.City => 'C', SettlementKind.Town => 'T', SettlementKind.Village => 'V', _ => 'h' }
                    : pieces.Contains(c) ? '*'
                    : crossings.TryGetValue(c, out var k) ? k switch { CrossingKind.Bridge => '=', CrossingKind.Ford => ':', _ => '~' }
                    : roads.Contains(c) ? '+'
                    : plan.IsRiver(c) ? '|'
                    : plan.BiomeAt(c) switch
                    {
                        Biome.Ocean => '.',
                        Biome.Lake => '~',
                        Biome.Coast => ',',
                        Biome.Grassland => '"',
                        Biome.Forest => '&',
                        Biome.Heath => ';',
                        Biome.Moor => 'm',
                        Biome.Marsh => '_',
                        Biome.Hills => 'n',
                        _ => '^',
                    });
            }

            text.Append('\n');
        }

        return text.ToString();
    }
}
