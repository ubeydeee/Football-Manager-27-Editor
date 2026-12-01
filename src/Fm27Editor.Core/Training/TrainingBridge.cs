using System.Globalization;
using Fm27Editor.Core.Game;

namespace Fm27Editor.Core.Training;

/// <summary>One fixture of the human team as the game plugin saw it on the game's own screens.</summary>
public sealed record TrainingFixture(DateOnly Date, int HomeTeamId, int AwayTeamId);

/// <summary>
/// Files shared with the in-game training plugin (BepInEx/plugins/FM27Editor.Antrenman.dll). The plugin reads commands from
/// komut.txt on the game's main thread and writes what it learns (fixtures, the plan it built) next to it. Nothing here touches
/// game memory; the plugin sends the same events the training screen sends when the user changes a session.
/// </summary>
public sealed class TrainingBridge
{
    public const string PluginFileName = "FM27Editor.Antrenman.dll";
    /// <summary>The first test build of the plugin; it reads the same commands, so it is switched off when the real one is installed.</summary>
    public const string OldPluginFileName = "FMAsistan.Recorder.dll";

    public string ContentDirectory { get; }
    public string BepInExDirectory => Path.Combine(ContentDirectory, "BepInEx");
    public string PluginsDirectory => Path.Combine(BepInExDirectory, "plugins");
    public string InteropDirectory => Path.Combine(BepInExDirectory, "interop");
    public string CoreDirectory => Path.Combine(BepInExDirectory, "core");
    public string RuntimeDirectory => Path.Combine(ContentDirectory, "dotnet");
    public string DataDirectory => Path.Combine(BepInExDirectory, "FMAsistan");
    public string PluginPath => Path.Combine(PluginsDirectory, PluginFileName);

    public bool HasBepInEx => Directory.Exists(CoreDirectory);
    /// <summary>BepInEx writes the interop assemblies on the first start of the game after it is installed.</summary>
    public bool HasInterop => File.Exists(Path.Combine(InteropDirectory, "FM.GamePlugin.dll"));
    public bool HasPlugin => File.Exists(PluginPath);

    TrainingBridge(string content) => ContentDirectory = content;

    /// <summary>The game's folder for the running game: next to fm.exe, or for Game Pass the writable XboxGames copy.</summary>
    public static TrainingBridge? For(GameProcess game, string? overrideFolder = null)
    {
        foreach (var candidate in Candidates(game.ExePath, overrideFolder))
            if (Directory.Exists(Path.Combine(candidate, "BepInEx")) || File.Exists(Path.Combine(candidate, "fm.exe")))
                return new TrainingBridge(candidate);
        return null;
    }

    static IEnumerable<string> Candidates(string? exePath, string? overrideFolder)
    {
        if (!string.IsNullOrWhiteSpace(overrideFolder)) yield return overrideFolder;
        if (Path.GetDirectoryName(exePath) is { Length: > 0 } dir)
        {
            // Game Pass runs fm.exe from WindowsApps, which other processes cannot write; the same files are under XboxGames.
            if (!dir.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase)) yield return dir;
        }
        if (OperatingSystem.IsWindows())
            foreach (var drive in DriveInfo.GetDrives())
            {
                string root;
                try { if (drive.DriveType != DriveType.Fixed) continue; root = drive.RootDirectory.FullName; }
                catch (IOException) { continue; }
                yield return Path.Combine(root, "XboxGames", "Football Manager 27", "Content");
                yield return Path.Combine(root, "Program Files (x86)", "Steam", "steamapps", "common", "Football Manager 27");
                yield return Path.Combine(root, "SteamLibrary", "steamapps", "common", "Football Manager 27");
            }
    }

    void EnsureData() => Directory.CreateDirectory(DataDirectory);

    /// <summary>Queues command lines for the plugin; it reads and deletes komut.txt about twice a second while the game runs.</summary>
    public void Send(params string[] lines)
    {
        EnsureData();
        string path = Path.Combine(DataDirectory, "komut.txt");
        File.AppendAllLines(path, lines);
    }

    public bool CommandPending => File.Exists(Path.Combine(DataDirectory, "komut.txt"));

    /// <summary>Plans <paramref name="days"/> days from <paramref name="start"/>; with <paramref name="apply"/> the plugin also changes the sessions.</summary>
    public void RequestPlan(DateOnly start, int days, bool apply) =>
        Send($"{(apply ? "otoplan" : "planla")} {start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} {days.ToString(CultureInfo.InvariantCulture)}");

    /// <summary>Tactical Understanding per training session area (0 Passing Style … 7 Out Of Possession Shape), 0-100.</summary>
    public void WriteTacticalUnderstanding(IReadOnlyDictionary<int, int> values)
    {
        EnsureData();
        File.WriteAllLines(Path.Combine(DataDirectory, "yatkinlik.txt"),
            values.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key.ToString(CultureInfo.InvariantCulture)}\t{kv.Value.ToString(CultureInfo.InvariantCulture)}"));
    }

    public void WriteMood(bool low)
    {
        EnsureData();
        File.WriteAllText(Path.Combine(DataDirectory, "mutluluk.txt"), low ? "dusuk" : "iyi");
    }

    /// <summary>Difficulty of each match: "zor", "normal" or "kolay".</summary>
    public void WriteDifficulty(IEnumerable<(DateOnly Date, string Level)> matches)
    {
        EnsureData();
        File.WriteAllLines(Path.Combine(DataDirectory, "zorluk.txt"),
            matches.Select(m => $"{m.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}\t{m.Level}"));
    }

    public DateTime? PlanTime => File.Exists(Path.Combine(DataDirectory, "plan.txt")) ? File.GetLastWriteTimeUtc(Path.Combine(DataDirectory, "plan.txt")) : null;

    /// <summary>The last plan the plugin built, one line per day.</summary>
    public IReadOnlyList<string> ReadPlan()
    {
        string path = Path.Combine(DataDirectory, "plan.txt");
        return File.Exists(path) ? File.ReadAllLines(path) : [];
    }

    /// <summary>The human team's id and fixtures the plugin collected; the team id is null when not known yet.</summary>
    public (int? TeamId, IReadOnlyList<TrainingFixture> Fixtures) ReadFixtures()
    {
        string path = Path.Combine(DataDirectory, "fikstur.txt");
        int? team = null;
        var list = new List<TrainingFixture>();
        if (!File.Exists(path)) return (team, list);
        foreach (var line in File.ReadAllLines(path))
        {
            var p = line.Split('\t');
            if (p.Length == 2 && p[0] == "takim" && int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int t)) { team = t; continue; }
            if (p.Length >= 4 && int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int home)
                && int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int away)
                && DateOnly.TryParseExact(p[3], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                list.Add(new TrainingFixture(date, home, away));
        }
        return (team, list.OrderBy(f => f.Date).ToList());
    }

    /// <summary>The plugin's own log, last lines first.</summary>
    public IReadOnlyList<string> ReadLog(int lines)
    {
        string path = Path.Combine(DataDirectory, "gunluk.log");
        if (!File.Exists(path)) return [];
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var all = new List<string>();
            while (reader.ReadLine() is { } l) all.Add(l);
            return all.Skip(Math.Max(0, all.Count - lines)).Reverse().ToList();
        }
        catch (IOException) { return []; }
    }

    /// <summary>The players (game person numbers) on the game's Opposition screen, as the plugin last saw it; empty when
    /// the screen has not been opened since the game started.</summary>
    public IReadOnlySet<long> ReadOppositionPlayers()
    {
        var path = Path.Combine(DataDirectory, "rakip.txt");
        var set = new HashSet<long>();
        try { foreach (var l in File.ReadAllLines(path)) if (long.TryParse(l.Split('\t')[0].Trim(), out var v)) set.Add(v); } catch { }
        return set;
    }

    /// <summary>The position the game gives each player of its predicted eleven on the Opposition screen, as position bits
    /// (1 GK, 4 DR, 8 DL, 16 DC, 32 WBR, 64 WBL, 128 DM, 256 MR, 512 ML, 1024 MC, 2048 AMR, 4096 AML, 8192 AMC, 16384 ST;
    /// 2^20 and 2^21 mark the left and right one of a pair).</summary>
    public IReadOnlyDictionary<long, long> ReadOppositionPositions()
    {
        var path = Path.Combine(DataDirectory, "rakip.txt");
        var map = new Dictionary<long, long>();
        try
        {
            foreach (var l in File.ReadAllLines(path))
            {
                var p = l.Split('\t');
                if (p.Length == 2 && long.TryParse(p[0], out var id) && long.TryParse(p[1], out var pos)) map[id] = pos;
            }
        }
        catch { }
        return map;
    }

    /// <summary>The team instructions of the tactic in the game, as the plugin last read them from the Team Instructions
    /// screen (card name to the value the card shows), with the time of that reading; empty when never read.</summary>
    public (DateTime? ReadAt, IReadOnlyDictionary<string, string> Values) ReadTactic()
    {
        var path = Path.Combine(DataDirectory, "taktik.txt");
        var values = new Dictionary<string, string>();
        var cardLines = new Dictionary<string, string>();
        DateTime? at = null;
        string? ipSeq = null, oop = null, oopPart = null;
        try
        {
            foreach (var l in File.ReadAllLines(path))
            {
                var p = l.Split('\t');
                // The block lines start with '#' too, so they are taken before the time stamp line.
                if (p.Length == 2 && p[0] == "#OOP") { oop = p[1]; continue; }
                if (p.Length == 2 && p[0] == "#IPSEQ") { ipSeq = p[1]; continue; }
                if (p.Length == 2 && p[0] == "#OOPPART") { oopPart = p[1]; continue; }
                if (l.StartsWith('#')) { if (DateTime.TryParse(l[1..].Trim(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t)) at = t; continue; }
                if (p.Length != 2 || p[0].Length == 0) continue;
                if (TacticInstructions.IsOption(p[0], p[1])) cardLines[p[0]] = p[1];
            }
        }
        catch { }
        // The plugin's per-card in-possession lines are its own line-up of the same sequence; when the sequence is there it
        // is lined up here instead, and a card it cannot place stays unknown rather than taking the plugin's guess.
        foreach (var kv in cardLines)
            if (ipSeq is null || !TacticInstructions.All.Any(c => c.Name == kv.Key && c.Phase == "Topa Sahipken")) values[kv.Key] = kv.Value;
        if (oop is not null) foreach (var kv in TacticInstructions.AlignOutOfPossession(oop.Split('|'))) values[kv.Key] = kv.Value;
        // A later refresh of a few out-of-possession rows: a label only one card has can only be that card's newer value.
        if (oopPart is not null)
            foreach (var label in oopPart.Split('|'))
            {
                var owners = TacticInstructions.All.Where(c => c.Phase == "Top Rakipteyken" && TacticInstructions.IsOption(c.Name, label)).ToList();
                if (owners.Count == 1) values[owners[0].Name] = TacticInstructions.OptionOf(owners[0].Name, label)!;
            }
        if (ipSeq is not null) foreach (var kv in TacticInstructions.AlignInPossession(ipSeq.Split('|'))) values[kv.Key] = kv.Value;
        return (at, values);
    }

    /// <summary>Our eleven as the game's Team Structure screen shows it, read by the plugin: person number, position bits,
    /// in-possession role bits, out-of-possession role bits, in slot order; empty when never read.</summary>
    public IReadOnlyList<(long Person, long Position, ulong InPossessionRole, ulong OutOfPossessionRole)> ReadOwnEleven()
    {
        var path = Path.Combine(DataDirectory, "kadro.txt");
        var rows = new List<(int Slot, long Person, long Position, ulong Ip, ulong Oop)>();
        try
        {
            foreach (var l in File.ReadAllLines(path))
            {
                var p = l.Split('\t');
                if (p.Length == 5 && long.TryParse(p[0], out var person) && long.TryParse(p[1], out var pos) && ulong.TryParse(p[2], out var ip)
                    && ulong.TryParse(p[3], out var oop) && int.TryParse(p[4], out var slot))
                    rows.Add((slot, person, pos, ip, oop));
            }
        }
        catch { }
        return rows.OrderBy(r => r.Slot).Select(r => (r.Person, r.Position, r.Ip, r.Oop)).ToList();
    }

    /// <summary>Role names the plugin collected from the game's role drop-downs: phase ("TS", "TR" or "?" when the
    /// menu did not say), role bits, short name (may be empty) and the full name the game shows.</summary>
    public IReadOnlyList<(string Phase, ulong Bits, string Short, string Name)> ReadRoleNames()
    {
        var path = Path.Combine(DataDirectory, "roller.txt");
        var list = new List<(string, ulong, string, string)>();
        try
        {
            foreach (var l in File.ReadAllLines(path))
            {
                var p = l.Split('\t');
                if (p.Length == 4 && ulong.TryParse(p[1], out var bits)) list.Add((p[0], bits, p[2], p[3]));
            }
        }
        catch { }
        return list;
    }
}
