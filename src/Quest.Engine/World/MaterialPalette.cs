using Quest.Engine.Content;
using Quest.Engine.Core;

namespace Quest.Engine.World;

/// <summary>
/// Numbers every loaded material so chunks can store compact indices. Index 0 is always air.
/// Saves store material ids, not indices, so packs can change without breaking old saves.
/// </summary>
public sealed class MaterialPalette
{
    public static readonly Id Air = Id.Of("base", "air");

    private readonly List<MaterialDefinition> _materials = [];
    private readonly Dictionary<Id, ushort> _indices = [];

    public MaterialPalette(IEnumerable<MaterialDefinition> materials)
    {
        var all = materials.ToList();
        var air = all.FirstOrDefault(m => m.Id == Air) ?? new MaterialDefinition { Id = Air, Name = "air", Solid = false, Diggable = false };
        Add(air);
        foreach (var material in all.Where(m => m.Id != Air).OrderBy(m => m.Id))
        {
            Add(material);
        }
    }

    public int Count => _materials.Count;

    public MaterialDefinition this[ushort index] => _materials[index];

    public MaterialDefinition this[Id id] => _materials[IndexOf(id)];

    public ushort IndexOf(Id id) =>
        _indices.TryGetValue(id, out var index) ? index : throw new KeyNotFoundException($"Unknown material '{id}'.");

    public bool Contains(Id id) => _indices.ContainsKey(id);

    /// <summary>Blocks movement: solid and not liquid.</summary>
    public bool IsSolid(ushort index) => _materials[index].Solid;

    /// <summary>Blocks sight: solid and not transparent.</summary>
    public bool IsOpaque(ushort index) => _materials[index] is { Solid: true, Transparent: false };

    public bool IsLiquid(ushort index) => _materials[index].Liquid;

    /// <summary>You can stand in it: not solid and not liquid.</summary>
    public bool IsOpen(ushort index) => _materials[index] is { Solid: false, Liquid: false };

    private void Add(MaterialDefinition material)
    {
        if (_materials.Count >= ushort.MaxValue)
        {
            throw new InvalidOperationException("Too many materials.");
        }

        _indices[material.Id] = (ushort)_materials.Count;
        _materials.Add(material);
    }
}
