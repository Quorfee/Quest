using System.Globalization;
using Microsoft.Data.Sqlite;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Time;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

/// <summary>A saved game could not be read.</summary>
public sealed class SaveGameException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>What a saved game is of: which story, which seed's world, and the time in it.</summary>
public sealed record SaveInfo(string Story, int Seed, GameTime Time);

/// <summary>
/// Saves a game as one SQLite file: the world's entities, facts and stats, the clock, and only the
/// chunks the player has changed. Everything else is regenerated from the packs and the seed.
/// </summary>
public static class SaveGame
{
    public const int FormatVersion = 1;
    public const string Extension = ".questsave";

    public static void Write(GameSession game, string path)
    {
        ArgumentNullException.ThrowIfNull(game);
        var temporary = path + ".tmp";
        File.Delete(temporary);
        using (var connection = Open(temporary))
        {
            Execute(connection, Schema);
            using var transaction = connection.BeginTransaction();
            var meta = new Dictionary<string, string>
            {
                ["format"] = Text(FormatVersion),
                ["story"] = game.StoryId,
                ["seed"] = Text(game.Seed),
                ["packs"] = string.Join(',', game.Content.Packs.Select(p => $"{p.Id}@{p.Version}")),
                ["time"] = Text(game.Clock.Now.TotalSeconds),
                ["tier"] = game.Clock.Tier.ToString(),
                ["next-entity"] = Text(game.World.NextEntityId),
                ["sequence"] = Text(game.Ledger.Sequence),
                ["player"] = Text(game.Player.Id.Value),
                ["over"] = game.Over ? "true" : "false",
                ["saved"] = game.Clock.Now.ToString(),
            };
            foreach (var (key, value) in meta)
            {
                Insert(connection, "INSERT INTO meta VALUES ($a, $b)", key, value);
            }

            foreach (var entity in game.World.Entities)
            {
                WriteEntity(connection, entity);
            }

            foreach (var (key, value) in game.World.Facts)
            {
                Insert(connection, "INSERT INTO facts VALUES ($a, $b, $c, $d)", key.Fact.ToString(), key.Subject.Value, key.Other.Value, value);
            }

            foreach (var chunk in game.Blocks.ModifiedChunks)
            {
                Insert(connection, "INSERT INTO chunks VALUES ($a, $b, $c, $d)", chunk.Position.X, chunk.Position.Y, chunk.Position.Z, chunk.Encode(game.Blocks.Palette));
            }

            transaction.Commit();
        }

        SqliteConnection.ClearAllPools();
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Reads what a save is of, without loading it: its story and world, and when in the story it was made.</summary>
    public static SaveInfo Inspect(string path)
    {
        if (!File.Exists(path))
        {
            throw new SaveGameException("There's no saved game by that name.");
        }

        try
        {
            using var connection = Open(path, readOnly: true);
            var meta = ReadMeta(connection);
            CheckFormat(meta);
            return new SaveInfo(meta["story"], int.Parse(meta["seed"], CultureInfo.InvariantCulture), new GameTime(long.Parse(meta["time"], CultureInfo.InvariantCulture)));
        }
        catch (Exception e) when (e is SqliteException or FormatException or OverflowException or KeyNotFoundException or InvalidCastException)
        {
            throw new SaveGameException("That file isn't a saved game, or it is damaged.", e);
        }
    }

    private static Dictionary<string, string> ReadMeta(SqliteConnection connection)
    {
        var meta = new Dictionary<string, string>(StringComparer.Ordinal);
        using var reader = Query(connection, "SELECT key, value FROM meta");
        while (reader.Read())
        {
            meta[reader.GetString(0)] = reader.GetString(1);
        }

        return meta;
    }

    private static void CheckFormat(Dictionary<string, string> meta)
    {
        if (meta.GetValueOrDefault("format") != Text(FormatVersion))
        {
            throw new SaveGameException("That save was made by a different version of the game.");
        }
    }

    /// <summary>Replaces the running game's state with the saved one.</summary>
    public static void Read(GameSession game, string path)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (!File.Exists(path))
        {
            throw new SaveGameException("There's no saved game by that name.");
        }

        try
        {
            using var connection = Open(path, readOnly: true);
            var meta = ReadMeta(connection);
            CheckFormat(meta);

            if (meta.GetValueOrDefault("story") != game.StoryId || meta.GetValueOrDefault("seed") != Text(game.Seed))
            {
                throw new SaveGameException("That save belongs to a different story or world.");
            }

            var world = game.World;
            world.Clear();
            ReadEntities(connection, world);
            using (var reader = Query(connection, "SELECT fact, subject, other, value FROM facts"))
            {
                while (reader.Read())
                {
                    world.SetFact(new FactKey(Id.Parse(reader.GetString(0)), new EntityId(reader.GetInt64(1)), new EntityId(reader.GetInt64(2))), reader.GetString(3));
                }
            }

            game.Blocks.Reset();
            using (var reader = Query(connection, "SELECT x, y, z, data FROM chunks"))
            {
                while (reader.Read())
                {
                    var position = new ChunkPos(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2));
                    game.Blocks.Load(Chunk.Decode(position, (byte[])reader["data"], game.Blocks.Palette));
                }
            }

            world.NextEntityId = Math.Max(world.NextEntityId, long.Parse(meta["next-entity"], CultureInfo.InvariantCulture));
            game.Clock.Restore(new GameTime(long.Parse(meta["time"], CultureInfo.InvariantCulture)));
            game.Clock.Tier = Enum.Parse<TravelTier>(meta["tier"]);
            game.Ledger.Restore(long.Parse(meta["sequence"], CultureInfo.InvariantCulture));
            game.Restored(new EntityId(long.Parse(meta["player"], CultureInfo.InvariantCulture)), meta.GetValueOrDefault("over") == "true");
        }
        catch (SqliteException e)
        {
            throw new SaveGameException("That file isn't a saved game, or it is damaged.", e);
        }
        catch (Exception e) when (e is FormatException or KeyNotFoundException or InvalidDataException or ArgumentException)
        {
            throw new SaveGameException("That saved game is damaged.", e);
        }
    }

    private static void WriteEntity(SqliteConnection connection, Entity e)
    {
        Insert(
            connection,
            "INSERT INTO entities VALUES ($a, $b, $c, $d, $e, $f, $g, $h)",
            e.Id.Value,
            e.Kind.ToString(),
            e.Template.ToString(),
            e.Name,
            e.Location.Value,
            e.Position?.X,
            e.Position?.Y,
            e.Position?.Z);
        foreach (var (key, value) in e.Properties)
        {
            Insert(connection, "INSERT INTO properties VALUES ($a, $b, $c)", e.Id.Value, key.ToString(), value);
        }

        foreach (var (skill, xp) in e.SkillXp)
        {
            Insert(connection, "INSERT INTO skills VALUES ($a, $b, $c)", e.Id.Value, skill.ToString(), xp);
        }

        foreach (var (key, value) in e.Stats.BaseValues)
        {
            Insert(connection, "INSERT INTO stats VALUES ($a, $b, $c, $d)", e.Id.Value, key.Stat.ToString(), key.Towards.Value, value);
        }

        var order = 0;
        foreach (var m in e.Stats.Modifiers)
        {
            Insert(
                connection,
                "INSERT INTO modifiers VALUES ($a, $b, $c, $d, $e, $f, $g, $h, $i, $j, $k, $l, $m, $n)",
                e.Id.Value,
                order++,
                m.Id,
                m.Key.Stat.ToString(),
                m.Key.Towards.Value,
                m.Amount,
                m.Op.ToString(),
                m.Duration.Kind.ToString(),
                m.Duration.Until.TotalSeconds,
                m.Duration.Condition.ToString(),
                m.Cause.Text,
                m.Cause.Kind.ToString(),
                m.Cause.Agent.Value,
                m.Source.Value);
        }
    }

    private static void ReadEntities(SqliteConnection connection, WorldState world)
    {
        using (var reader = Query(connection, "SELECT id, kind, template, name, location, x, y, z FROM entities ORDER BY id"))
        {
            while (reader.Read())
            {
                var entity = new Entity(new EntityId(reader.GetInt64(0)), Enum.Parse<EntityKind>(reader.GetString(1)), reader.GetString(3))
                {
                    Template = OptionalId(reader.GetString(2)),
                    Location = new EntityId(reader.GetInt64(4)),
                    Position = reader.IsDBNull(5) ? null : new BlockPos(reader.GetInt32(5), reader.GetInt32(6), reader.GetInt32(7)),
                };
                world.Add(entity);
            }
        }

        using (var reader = Query(connection, "SELECT entity, key, value FROM properties"))
        {
            while (reader.Read())
            {
                world[new EntityId(reader.GetInt64(0))].Properties[Id.Parse(reader.GetString(1))] = reader.GetString(2);
            }
        }

        using (var reader = Query(connection, "SELECT entity, skill, xp FROM skills"))
        {
            while (reader.Read())
            {
                world[new EntityId(reader.GetInt64(0))].SkillXp[Id.Parse(reader.GetString(1))] = reader.GetDouble(2);
            }
        }

        using (var reader = Query(connection, "SELECT entity, stat, towards, value FROM stats"))
        {
            while (reader.Read())
            {
                world[new EntityId(reader.GetInt64(0))].Stats.SetBase(new StatKey(Id.Parse(reader.GetString(1)), new EntityId(reader.GetInt64(2))), reader.GetDouble(3));
            }
        }

        using (var reader = Query(connection, "SELECT entity, id, stat, towards, amount, op, duration, until, condition, cause, cause_kind, agent, source FROM modifiers ORDER BY entity, position"))
        {
            while (reader.Read())
            {
                var duration = new Duration(
                    Enum.Parse<DurationKind>(reader.GetString(6)),
                    new GameTime(reader.GetInt64(7)),
                    OptionalId(reader.GetString(8)));
                var modifier = new Modifier(
                    reader.GetInt64(1),
                    new StatKey(Id.Parse(reader.GetString(2)), new EntityId(reader.GetInt64(3))),
                    reader.GetDouble(4),
                    Enum.Parse<ModifierOp>(reader.GetString(5)),
                    duration,
                    new Cause(reader.GetString(9), OptionalId(reader.GetString(10)), new EntityId(reader.GetInt64(11))),
                    new EntityId(reader.GetInt64(12)));
                world[new EntityId(reader.GetInt64(0))].Stats.AddModifier(modifier);
            }
        }
    }

    private static Id OptionalId(string text) => text.Length == 0 ? default : Id.Parse(text);

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static SqliteConnection Open(string path, bool readOnly = false)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        };
        var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        return connection;
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>Runs a query. The command must outlive the reader, so it goes when the connection does.</summary>
    private static SqliteDataReader Query(SqliteConnection connection, string sql)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteReader();
    }

    private static void Insert(SqliteConnection connection, string sql, params object?[] values)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        for (var i = 0; i < values.Length; i++)
        {
            command.Parameters.AddWithValue("$" + (char)('a' + i), values[i] ?? DBNull.Value);
        }

        command.ExecuteNonQuery();
    }

    private const string Schema = """
        CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
        CREATE TABLE entities (id INTEGER PRIMARY KEY, kind TEXT NOT NULL, template TEXT NOT NULL, name TEXT NOT NULL,
            location INTEGER NOT NULL, x INTEGER, y INTEGER, z INTEGER);
        CREATE TABLE properties (entity INTEGER NOT NULL, key TEXT NOT NULL, value TEXT NOT NULL, PRIMARY KEY (entity, key));
        CREATE TABLE skills (entity INTEGER NOT NULL, skill TEXT NOT NULL, xp REAL NOT NULL, PRIMARY KEY (entity, skill));
        CREATE TABLE stats (entity INTEGER NOT NULL, stat TEXT NOT NULL, towards INTEGER NOT NULL, value REAL NOT NULL,
            PRIMARY KEY (entity, stat, towards));
        CREATE TABLE modifiers (entity INTEGER NOT NULL, position INTEGER NOT NULL, id INTEGER NOT NULL, stat TEXT NOT NULL,
            towards INTEGER NOT NULL, amount REAL NOT NULL, op TEXT NOT NULL, duration TEXT NOT NULL, until INTEGER NOT NULL,
            condition TEXT NOT NULL, cause TEXT NOT NULL, cause_kind TEXT NOT NULL, agent INTEGER NOT NULL, source INTEGER NOT NULL,
            PRIMARY KEY (entity, position));
        CREATE TABLE facts (fact TEXT NOT NULL, subject INTEGER NOT NULL, other INTEGER NOT NULL, value TEXT NOT NULL,
            PRIMARY KEY (fact, subject, other));
        CREATE TABLE chunks (x INTEGER NOT NULL, y INTEGER NOT NULL, z INTEGER NOT NULL, data BLOB NOT NULL, PRIMARY KEY (x, y, z));
        """;
}
