using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Offsets;

namespace Fm27Editor.Core.Players;

/// <summary>Which of the player's season records to read: one competition group, or the game's own sums.</summary>
public enum StatsScope { League, Cups, Continental, Competitive, All }

/// <summary>
/// Where the season statistics hang off a player (profile section <c>playerStats</c>). The player holds a pointer at
/// <see cref="Link"/>; <see cref="ToObject"/> past its target is the stats object, which holds one pointer per scope to a
/// season entry. The entry holds the totals (appearances, goals, ratings…) and, at <see cref="Detail"/>, a pointer to the
/// detailed record (passes, shots, xG…). Entry and record offsets are named; every value is unsigned.
/// </summary>
public sealed class PlayerStatsOffsets
{
    public required int Link { get; init; }
    public required int ToObject { get; init; }
    public required IReadOnlyDictionary<StatsScope, int> Scopes { get; init; }
    public required int Detail { get; init; }
    /// <summary>Entry fields: name to offset. ratingSum and minutes are 16-bit, the rest 8-bit.</summary>
    public required IReadOnlyList<(string Name, int Offset)> Entry { get; init; }
    /// <summary>Detail record fields: name to offset, all 16-bit.</summary>
    public required IReadOnlyList<(string Name, int Offset)> Record { get; init; }

    public static readonly string[] WideEntryFields = ["ratingSum", "minutes"];
}

/// <summary>One scope of one player's season. Null fields could not be read; a player with no games has an all-zero entry.</summary>
public sealed record PlayerSeasonStats(StatsScope Scope, IReadOnlyDictionary<string, int> Entry, IReadOnlyDictionary<string, int>? Record)
{
    int Get(string name) => Entry.TryGetValue(name, out var v) ? v : 0;
    public int Starts => Get("starts");
    public int Substitute => Get("substitute");
    public int Appearances => Starts + Substitute;
    public int Minutes => Get("minutes");
    public int Goals => Get("goals");
    public int Assists => Get("assists");
    public int PlayerOfTheMatch => Get("playerOfTheMatch");
    public int Yellow => Get("yellow");
    public int Red => Get("red");
    public int CleanSheets => Get("cleanSheets");
    public int Conceded => Get("conceded");
    /// <summary>The average match rating: the stored sum is ratings × 10 over the rated appearances; null with none.</summary>
    public double? AverageRating => Get("rated") is > 0 and var n ? Get("ratingSum") / (10.0 * n) : null;
    public int? Detail(string name) => Record is not null && Record.TryGetValue(name, out var v) ? v : null;
    /// <summary>Expected goals; the record keeps hundredths.</summary>
    public double? ExpectedGoals => Detail("xg100") / 100.0;
    public double? ExpectedAssists => Detail("xa100") / 100.0;
    public double Per90(int value) => Minutes > 0 ? value * 90.0 / Minutes : 0;
}

/// <summary>Reads a player's season statistics; read-only. Returns null when the build has no stats section or the chain breaks.</summary>
public sealed class PlayerStatsReader(IProcessMemory memory, OffsetProfile profile)
{
    public bool Available => profile.PlayerStats is not null;

    public PlayerSeasonStats? Read(PlayerRecord player, StatsScope scope)
    {
        if (profile.PlayerStats is not { } o || !o.Scopes.TryGetValue(scope, out int slot)) return null;
        if (!Pointer(profile.PlayerField(player, o.Link), out var link) || link == 0) return null;
        if (!Pointer(link + (ulong)o.ToObject + (ulong)slot, out var entryAddress) || entryAddress == 0) return null;
        int entrySize = o.Entry.Max(e => e.Offset) + 2;
        var entry = new byte[Math.Max(entrySize, o.Detail + 8)];
        if (!memory.TryRead(entryAddress, entry)) return null;
        var values = new Dictionary<string, int>();
        foreach (var (name, offset) in o.Entry)
            values[name] = PlayerStatsOffsets.WideEntryFields.Contains(name) ? BitConverter.ToUInt16(entry, offset) : entry[offset];
        Dictionary<string, int>? record = null;
        ulong recordAddress = BitConverter.ToUInt64(entry, o.Detail);
        if (recordAddress != 0 && o.Record.Count > 0)
        {
            var bytes = new byte[o.Record.Max(r => r.Offset) + 2];
            if (memory.TryRead(recordAddress, bytes))
            {
                record = [];
                foreach (var (name, offset) in o.Record) record[name] = BitConverter.ToUInt16(bytes, offset);
            }
        }
        return new PlayerSeasonStats(scope, values, record);
    }

    bool Pointer(ulong address, out ulong value)
    {
        Span<byte> bytes = stackalloc byte[8];
        bool ok = address != 0 && memory.TryRead(address, bytes);
        value = ok ? BitConverter.ToUInt64(bytes) : 0;
        return ok;
    }
}
