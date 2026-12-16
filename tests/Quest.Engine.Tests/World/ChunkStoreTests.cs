using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Tests.Support;
using Quest.Engine.Time;
using Quest.Engine.World;

namespace Quest.Engine.Tests.World;

public class ChunkStoreTests
{
    [Fact]
    public void Positions_split_into_chunks_and_local_coordinates_including_negatives()
    {
        var p = new BlockPos(-1, 17, 0);

        Assert.Equal(new ChunkPos(-1, 1, 0), p.Chunk);
        Assert.Equal((15, 1, 0), p.Local);
    }

    [Fact]
    public void A_uniform_chunk_stores_no_array_until_it_changes()
    {
        var chunk = new Chunk(new ChunkPos(0, 0, 0), fill: 3);
        Assert.True(chunk.IsUniform);

        chunk.Set(1, 2, 3, 3);
        Assert.True(chunk.IsUniform);

        chunk.Set(1, 2, 3, 5);
        Assert.False(chunk.IsUniform);
        Assert.Equal(5, chunk[1, 2, 3]);
        Assert.Equal(3, chunk[0, 0, 0]);
    }

    [Fact]
    public void Generated_chunks_are_not_modified_and_only_changed_ones_are()
    {
        var world = Build.World();
        Assert.Equal(world.Palette.IndexOf(Id.Parse("base:grass")), world[new BlockPos(5, 5, 0)]);
        Assert.Empty(world.ModifiedChunks);

        world.SetRaw(new BlockPos(5, 5, 1), world.Palette.IndexOf(Id.Parse("base:stone")));

        Assert.Equal(new ChunkPos(0, 0, 0), Assert.Single(world.ModifiedChunks).Position);
    }

    [Fact]
    public void Chunks_round_trip_through_compressed_blobs_by_material_id()
    {
        var world = Build.World();
        var chunk = world.ChunkAt(new ChunkPos(0, 0, 0));
        chunk.Set(4, 4, 4, world.Palette.IndexOf(Id.Parse("base:clay")));

        var blob = chunk.Encode(world.Palette);
        var copy = Chunk.Decode(chunk.Position, blob, world.Palette);

        Assert.True(blob.Length < 400, $"blob is {blob.Length} bytes");
        for (var i = 0; i < 16; i++)
        {
            Assert.Equal(chunk[i, 4, 4], copy[i, 4, 4]);
            Assert.Equal(chunk[4, i, 0], copy[4, i, 0]);
        }

        Assert.True(copy.Modified);
    }

    [Fact]
    public void Decoding_survives_a_material_whose_pack_is_gone()
    {
        var world = Build.World();
        var chunk = new Chunk(new ChunkPos(0, 0, 0), world.Palette.IndexOf(Id.Parse("base:clay")));
        var blob = chunk.Encode(world.Palette);
        var smaller = new MaterialPalette(BasePack.Content.Materials.Values.Where(m => m.Id.Name != "clay"));

        var copy = Chunk.Decode(chunk.Position, blob, smaller);

        Assert.Equal(0, copy[0, 0, 0]);
    }

    [Fact]
    public void Setting_a_block_is_a_ledger_change_that_undoes_and_announces_itself()
    {
        var events = new EventBus();
        var blocks = Build.World();
        var state = new WorldState(events, new GameClock(events, default)) { Blocks = blocks };
        var ledger = new Ledger.Ledger(state, new Quest.Engine.Stats.StatCatalogue(TestWorld.CoreStatDefinitions()));
        var changed = new List<BlockPos>();
        events.Subscribe<BlocksChanged>(e => changed.AddRange(e.Positions));
        var p = new BlockPos(3, 3, 0);

        ledger.BeginTurn();
        ledger.SetBlock(p, MaterialPalette.Air, Cause.Of("you dig"));
        Assert.True(blocks.IsOpen(p));
        Assert.Single(blocks.ModifiedChunks);

        ledger.UndoTurn();
        Assert.Equal("grass", blocks.MaterialAt(p).Id.Name);
        Assert.Empty(blocks.ModifiedChunks);
        Assert.Equal([p, p], changed);
    }
}
