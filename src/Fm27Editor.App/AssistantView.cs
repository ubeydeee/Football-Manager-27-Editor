using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>
/// Asistan: iki takımın ilk 11'ini (elle değiştirilebilir) özelliklerine göre karşılaştırır; zaaflar, güçlü yanlar, eşleşmeler,
/// kadro ve taktik önerisi, duran top planı ve rakip oyuncu talimatları verir. Fikstür ve maç istatistikleri editörden okunamaz.
/// </summary>
public sealed partial class MainWindow
{
    internal enum Line { Goalkeeper, Defence, Midfield, Attack }

    sealed record ClubChoice(ulong Address, string Name, int Count)
    {
        public override string ToString() => $"{Name}  ({Count} oyuncu)";
    }

    sealed record Formation(string Name, PlayerPosition[] Slots)
    {
        public override string ToString() => Name;
    }

    // Condition and sharpness in percent, jadedness as the game stores it (-500…1000), morale 1-20; null when unreadable.
    internal sealed record SquadPlayer(PlayerRecord Player, string? Injury, int? Condition = null, int? Sharpness = null, int? Jaded = null, int? Morale = null)
    {
        public bool Tired => Condition is < TiredCondition || Jaded is >= JadedLimit;
        public override string ToString() =>
            $"{Player.DisplayName}  ·  CA {Player.CurrentAbility}  ·  {Player.PositionSummary}" +
            (Condition is { } c ? $"  ·  kond. %{c}" : "") + (Injury is null ? "" : $"  ·  SAKAT ({Injury})") + (Tired && Injury is null ? "  ·  YORGUN" : "");
    }

    const int TiredCondition = 85, JadedLimit = 500, LowSharpness = 70, LowMorale = 8;
    static bool skipTiredInAuto = true;

    internal sealed record Squad(List<(PlayerRecord Player, PlayerPosition Position)> Eleven, List<SquadPlayer> All);

    const PlayerPosition GK = PlayerPosition.Goalkeeper, DL = PlayerPosition.DefenderLeft, DC = PlayerPosition.DefenderCentral,
        DR = PlayerPosition.DefenderRight, DM = PlayerPosition.DefensiveMidfielder, ML = PlayerPosition.MidfielderLeft,
        MC = PlayerPosition.MidfielderCentral, MR = PlayerPosition.MidfielderRight, AML = PlayerPosition.AttackingMidLeft,
        AMC = PlayerPosition.AttackingMidCentral, AMR = PlayerPosition.AttackingMidRight, ST = PlayerPosition.Striker,
        WBL = PlayerPosition.WingBackLeft, WBR = PlayerPosition.WingBackRight;

    static readonly Formation[] Formations =
    [
        new("4-3-3", [GK, DL, DC, DC, DR, DM, MC, MC, AML, ST, AMR]),
        new("4-2-3-1", [GK, DL, DC, DC, DR, DM, DM, AML, AMC, AMR, ST]),
        new("4-4-2", [GK, DL, DC, DC, DR, ML, MC, MC, MR, ST, ST]),
        new("4-1-4-1", [GK, DL, DC, DC, DR, DM, ML, MC, MC, MR, ST]),
        new("4-4-1-1", [GK, DL, DC, DC, DR, ML, MC, MC, MR, AMC, ST]),
        new("4-3-1-2", [GK, DL, DC, DC, DR, DM, MC, MC, AMC, ST, ST]),
        new("3-5-2", [GK, DC, DC, DC, WBL, MC, DM, MC, WBR, ST, ST]),
        new("3-4-3", [GK, DC, DC, DC, ML, MC, MC, MR, AML, ST, AMR]),
        new("5-3-2", [GK, WBL, DC, DC, DC, WBR, MC, DM, MC, ST, ST]),
        new("5-4-1", [GK, WBL, DC, DC, DC, WBR, ML, MC, MC, MR, ST]),
        new("3-2-4-1", [GK, DC, DC, DC, DM, DM, AML, AMC, AMC, AMR, ST]),
        new("3-4-2-1", [GK, DC, DC, DC, WBL, MC, MC, WBR, AMC, AMC, ST]),
        new("3-4-1-2", [GK, DC, DC, DC, WBL, MC, MC, WBR, AMC, ST, ST]),
        new("3-1-4-2", [GK, DC, DC, DC, DM, WBL, MC, MC, WBR, ST, ST]),
        new("4-2-2-2", [GK, DL, DC, DC, DR, DM, DM, AML, AMR, ST, ST]),
        new("4-3-2-1", [GK, DL, DC, DC, DR, MC, DM, MC, AMC, AMC, ST]),
        new("4-2-4", [GK, DL, DC, DC, DR, MC, MC, AML, ST, ST, AMR]),
        new("5-2-3", [GK, WBL, DC, DC, DC, WBR, MC, MC, AML, ST, AMR]),
    ];

    // Who usually faces a player in this slot, best match first (the opponent's left is our right).
    static readonly Dictionary<PlayerPosition, PlayerPosition[]> Opposite = new()
    {
        [DL] = [AMR, MR, WBR, ST], [DR] = [AML, ML, WBL, ST], [WBL] = [AMR, MR, WBR, DR], [WBR] = [AML, ML, WBL, DL],
        [DC] = [ST, AMC], [DM] = [AMC, MC, ST], [MC] = [MC, DM, AMC], [ML] = [MR, WBR, DR, AMR], [MR] = [ML, WBL, DL, AML],
        [AMC] = [DM, MC], [AML] = [DR, WBR, MR], [AMR] = [DL, WBL, ML], [ST] = [DC],
    };

    static PlayerPosition BestPosition(PlayerRecord p) =>
        Enum.GetValues<PlayerPosition>().Where(x => (int)x < p.Positions.Length).MaxBy(x => p.Position(x));

    static Line LineOf(PlayerPosition position) => position switch
    {
        GK => Line.Goalkeeper,
        DL or DC or DR or WBL or WBR => Line.Defence,
        DM or ML or MC or MR => Line.Midfield,
        _ => Line.Attack,
    };

    static string LineTr(Line line) => line switch
    {
        Line.Goalkeeper => "Kaleci", Line.Defence => "Savunma", Line.Midfield => "Orta saha", _ => "Hücum",
    };

    static bool IsFullBack(PlayerPosition p) => p is DL or DR or WBL or WBR;

    static int Familiarity(PlayerRecord p, PlayerPosition slot) => (int)slot < p.Positions.Length ? p.Position(slot) : 0;

    /// <summary>How well the player fits a slot: CA, minus a penalty for an unfamiliar position.</summary>
    static double SlotScore(PlayerRecord p, PlayerPosition slot) => p.CurrentAbility - Math.Max(0, 18 - Familiarity(p, slot)) * 6;

    List<SquadPlayer> ReadClubPlayers(ulong club)
    {
        var session = backend.Session;
        var today = session.ReadGameDate();
        var result = new List<SquadPlayer>();
        var seen = new HashSet<int>();
        foreach (var record in backend.Data?.Players ?? [])
        {
            if (record.Club?.Address != club || record.Id is not { } id || !seen.Add(id)) continue;
            var fresh = session.Players.Reload(record.Address);
            var p = fresh is not null && fresh.Id == id ? fresh : record;
            // A player out on loan plays for the other club: he is not in this squad.
            try { if (session.ReadCurrentLoan(p).Status == Fm27Editor.Core.Players.CurrentLoanStatus.Present) continue; } catch (Exception) { }
            string? injury = null;
            try
            {
                foreach (var i in session.ReadInjuries(p))
                {
                    if (i.Start is not { } start || today is not { } t) { injury ??= i.Name ?? "sakat"; continue; }
                    int left = start.AddDays(i.MinimumDays).DayNumber - t.DayNumber;
                    if (left > 0) injury = $"{i.Name ?? "sakat"}, ~{left} gün";
                }
            }
            catch (Exception) { }
            int? Percent(PlayerField f) { try { return session.PlayerFields.Read(p, f) is { } v ? (int)(v / 100) : null; } catch (Exception) { return null; } }
            int? Raw(PlayerField f) { try { return session.PlayerFields.Read(p, f) is { } v ? (int)v : null; } catch (Exception) { return null; } }
            result.Add(new SquadPlayer(p, injury, Percent(PlayerField.Condition), Percent(PlayerField.MatchSharpness), Raw(PlayerField.Jadedness), Raw(PlayerField.Morale)));
        }
        return result.OrderByDescending(x => x.Player.CurrentAbility).ToList();
    }

    /// <summary>An eleven for the formation: slot by slot, the fittest player who is not injured. With <paramref name="prefer"/>
    /// (the game's own predicted eleven), those players fill the slots first, as the game listed them, injured or not.</summary>
    static List<SquadPlayer?> AutoEleven(List<SquadPlayer> squad, Formation formation, IReadOnlySet<int>? prefer = null, IReadOnlyDictionary<int, PlayerPosition>? gamePositions = null)
    {
        var used = new HashSet<int>();
        var eleven = new List<SquadPlayer?>();
        if (prefer is not null)
        {
            var (_, picks) = AssignEleven(squad.Where(x => prefer.Contains(x.Player.Id!.Value)).ToList(), formation, gamePositions);
            foreach (var pk in picks) if (pk is not null) used.Add(pk.Player.Id!.Value);
            for (int i = 0; i < picks.Length; i++)
                if (picks[i] is null)
                {
                    var fill = squad.Where(x => x.Injury is null && !used.Contains(x.Player.Id!.Value) && (formation.Slots[i] == GK) == (BestPosition(x.Player) == GK))
                        .OrderByDescending(x => SlotScore(x.Player, formation.Slots[i])).FirstOrDefault();
                    if (fill is not null) { used.Add(fill.Player.Id!.Value); picks[i] = fill; }
                }
            return [.. picks];
        }
        foreach (var slot in formation.Slots)
        {
            var options = squad.Where(x => x.Injury is null && !used.Contains(x.Player.Id!.Value) && (slot == GK) == (BestPosition(x.Player) == GK)).ToList();
            var fresh = skipTiredInAuto ? options.Where(x => !x.Tired).ToList() : options;
            var pick = (fresh.Count > 0 ? fresh : options).OrderByDescending(x => SlotScore(x.Player, slot)).FirstOrDefault();
            if (pick is not null) used.Add(pick.Player.Id!.Value);
            eleven.Add(pick);
        }
        return eleven;
    }

    /// <summary>Role bits of the game's Team Structure screen (one bit per role, a separate numbering in each phase), as
    /// the game's own role drop-downs listed them on 30-11-2026 (Game Pass 27.1.1, every position opened), matched to the
    /// editor's roles by the name the game shows. All 40 in-possession and 39 out-of-possession roles.</summary>
    static readonly Dictionary<ulong, string> InPossessionRoleBits = new()
    {
        [1UL << 0] = "Goalkeeper", [1UL << 1] = "CentreBack", [1UL << 2] = "FullBack", [1UL << 3] = "WingBack",
        [1UL << 4] = "DefensiveMidfielder", [1UL << 5] = "CentralMidfielder", [1UL << 7] = "Winger", [1UL << 9] = "AttackingMidfielder",
        [1UL << 10] = "DeepLyingForward", [1UL << 11] = "CentreForward", [1UL << 12] = "BallPlayingGoalkeeper", [1UL << 14] = "AdvancedCentreBack",
        [1UL << 15] = "DeepLyingPlaymaker", [1UL << 17] = "AdvancedPlaymaker", [1UL << 18] = "TargetForward", [1UL << 19] = "Poacher",
        [1UL << 24] = "BallPlayingCentreBack", [1UL << 27] = "InsideForward", [1UL << 29] = "NoNonsenseCentreBack", [1UL << 31] = "ChannelForward",
        [1UL << 35] = "HalfBack", [1UL << 40] = "FalseNine", [1UL << 43] = "PlaymakingWinger", [1UL << 44] = "InsideWingBack",
        [1UL << 45] = "WideForward", [1UL << 48] = "WideCentralMidfielder", [1UL << 49] = "InsideWinger", [1UL << 52] = "InsideFullBack",
        [1UL << 53] = "NoNonsenseGoalkeeper", [1UL << 55] = "PlaymakingWingBack", [1UL << 56] = "ChannelMidfielder", [1UL << 57] = "MidfieldPlaymaker",
        [1UL << 6] = "WideMidfielder", [1UL << 16] = "BoxToBoxMidfielder", [1UL << 32] = "FreeRole", [1UL << 38] = "AdvancedWingBack",
        [1UL << 41] = "SecondStriker", [1UL << 46] = "BoxToBoxPlaymaker", [1UL << 51] = "WideCentreBack", [1UL << 54] = "OverlappingCentreBack",
    };

    /// <summary>The same for the out-of-possession roles.</summary>
    static readonly Dictionary<ulong, string> OutOfPossessionRoleBits = new()
    {
        [1UL << 0] = "Goalkeeper", [1UL << 1] = "SweeperKeeper", [1UL << 2] = "LineHoldingKeeper", [1UL << 3] = "CentreBack",
        [1UL << 4] = "StoppingCentreBack", [1UL << 5] = "CoveringCentreBack", [1UL << 9] = "FullBack", [1UL << 10] = "PressingFullBack",
        [1UL << 11] = "HoldingFullBack", [1UL << 15] = "DefensiveMidfielder", [1UL << 16] = "DroppingDefensiveMidfielder",
        [1UL << 18] = "ScreeningDefensiveMidfielder", [1UL << 20] = "CentralMidfielder", [1UL << 27] = "PressingCentralMidfielder",
        [1UL << 28] = "ScreeningCentralMidfielder", [1UL << 29] = "WideCoveringCentralMidfielder", [1UL << 30] = "AttackingMidfielder",
        [1UL << 31] = "TrackingAttackingMidfielder", [1UL << 32] = "CentralOutletAttackingMidfielder", [1UL << 33] = "SplittingOutletAttackingMidfielder",
        [1UL << 38] = "Winger", [1UL << 39] = "TrackingWinger", [1UL << 40] = "InsideOutletWinger", [1UL << 41] = "WideOutletWinger",
        [1UL << 42] = "CentreForward", [1UL << 43] = "TrackingCentreForward", [1UL << 44] = "CentralOutletCentreForward",
        [1UL << 6] = "WideCentreBack", [1UL << 12] = "WingBack", [1UL << 13] = "PressingWingBack", [1UL << 14] = "HoldingWingBack",
        [1UL << 17] = "PressingDefensiveMidfielder", [1UL << 19] = "WideCoveringDefensiveMidfielder", [1UL << 35] = "WideMidfielder",
        [1UL << 36] = "TrackingWideMidfielder", [1UL << 37] = "WideOutletWideMidfielder", [1UL << 45] = "SplittingOutletCentreForward",
        // The game calls these "Dar Alanda Oynayan Stoper" and "Geniş Alanda Oynayan Stoper"; matched to the editor's two
        // wide centre-back defending roles by meaning, not by name.
        [1UL << 7] = "CoveringWideCentreBack", [1UL << 8] = "StoppingWideCentreBack",
    };

    /// <summary>The editor's role ID for in-possession role bits: by the name the game's own drop-down gave those bits
    /// (collected by the plugin), else from the bits read from the user's tactic.</summary>
    static string? RoleFromBits(Fm27Editor.Core.Training.TrainingBridge bridge, ulong bits)
    {
        if (InPossessionRoleBits.TryGetValue(bits, out var known)) return known;
        // The same bits name a different role in each phase, so only names of in-possession roles count.
        var ipIds = Catalog() is { } cat ? cat.Roles.Where(r => r.Phase == PossessionPhase.InPossession).Select(r => r.Id).ToHashSet() : null;
        foreach (var named in bridge.ReadRoleNames().Where(x => x.Bits == bits && x.Phase != "TR"))
        {
            var id = RoleNamesTr.FirstOrDefault(kv => string.Equals(kv.Value, named.Name, StringComparison.OrdinalIgnoreCase)).Key;
            if (id is not null && (ipIds is null || ipIds.Contains(id))) return id;
        }
        return InPossessionRoleBits.TryGetValue(bits, out var role) ? role : null;
    }

    /// <summary>The editor position for the game's position bits (the low 16 bits; the high ones only say left or right).</summary>
    static PlayerPosition? GamePosition(long bits) => (bits & 0xFFFF) switch
    {
        1 => GK, 4 => DR, 8 => DL, 16 => DC, 32 => WBR, 64 => WBL, 128 => DM, 256 => MR, 512 => ML, 1024 => MC,
        2048 => AMR, 4096 => AML, 8192 => AMC, 16384 => ST, _ => null,
    };

    /// <summary>The game's position for each of the opponent's players in its predicted eleven (editor ID), when known.</summary>
    Dictionary<int, PlayerPosition> GameElevenPositions(List<SquadPlayer> squad)
    {
        var result = new Dictionary<int, PlayerPosition>();
        try
        {
            if (Fm27Editor.Core.Training.TrainingBridge.For(backend.Session.Game) is not { HasPlugin: true } bridge) return result;
            var pos = bridge.ReadOppositionPositions();
            if (pos.Count == 0) return result;
            foreach (var sp in squad)
                if (sp.Player.Id is int id && GamePersonId(sp.Player) is long g && pos.TryGetValue(g, out var bits) && GamePosition(bits) is { } p)
                    result[id] = p;
        }
        catch { }
        return result;
    }

    /// <summary>Puts the given players (the game's predicted eleven) into the formation's slots: the pairs where a player
    /// knows the position best go first, so every player lands where the game would play him. The score (the summed
    /// position familiarity) tells which formation the eleven fits.</summary>
    static (double Score, SquadPlayer?[] Picks) AssignEleven(List<SquadPlayer> pool, Formation formation, IReadOnlyDictionary<int, PlayerPosition>? gamePositions = null)
    {
        if (gamePositions is { Count: > 0 })
        {
            // The game said where each one plays: a player goes to a slot of exactly that position (score 100 each).
            var placed = new SquadPlayer?[formation.Slots.Length];
            var taken = new HashSet<int>();
            double exact = 0;
            for (int i = 0; i < formation.Slots.Length; i++)
            {
                var sp = pool.FirstOrDefault(x => !taken.Contains(x.Player.Id!.Value) && gamePositions.TryGetValue(x.Player.Id!.Value, out var gp) && gp == formation.Slots[i]);
                if (sp is null) continue;
                placed[i] = sp; taken.Add(sp.Player.Id!.Value); exact += 100;
            }
            var rest = pool.Where(x => !taken.Contains(x.Player.Id!.Value)).ToList();
            var (restScore, restPicks) = AssignEleven(rest, formation);
            for (int i = 0; i < placed.Length; i++)
                if (placed[i] is null && restPicks[i] is { } p && !taken.Contains(p.Player.Id!.Value)) { placed[i] = p; taken.Add(p.Player.Id!.Value); }
            return (exact + restScore / 10, placed);
        }
        var picks = new SquadPlayer?[formation.Slots.Length];
        var used = new HashSet<int>();
        var pairs = (from i in Enumerable.Range(0, formation.Slots.Length)
                     from sp in pool
                     where (formation.Slots[i] == GK) == (BestPosition(sp.Player) == GK)
                     select (i, sp, fam: Familiarity(sp.Player, formation.Slots[i])))
                    .OrderByDescending(x => x.fam).ThenByDescending(x => x.sp.Player.CurrentAbility).ToList();
        double score = 0;
        foreach (var (i, sp, fam) in pairs)
        {
            if (picks[i] is not null || used.Contains(sp.Player.Id!.Value)) continue;
            picks[i] = sp; used.Add(sp.Player.Id!.Value); score += fam;
        }
        return (score, picks);
    }

    static double Avg(IEnumerable<(PlayerRecord Player, PlayerPosition Position)> players, params PlayerAttribute[] attributes)
    {
        var list = players.ToList();
        return list.Count == 0 ? 0 : list.Average(x => attributes.Average(a => (double)x.Player.Attribute(a)));
    }

    static double One(PlayerRecord p, params PlayerAttribute[] attributes) => attributes.Average(a => (double)p.Attribute(a));
    static double Speed(PlayerRecord p) => One(p, PlayerAttribute.Pace, PlayerAttribute.Acceleration);
    static double Air(PlayerRecord p) => One(p, PlayerAttribute.Heading, PlayerAttribute.JumpingReach);
    static double AerialThreat(PlayerRecord p) => One(p, PlayerAttribute.Heading, PlayerAttribute.JumpingReach, PlayerAttribute.Strength, PlayerAttribute.Bravery) + (p.Height - 180) / 5.0;

    bool HasMove(PlayerRecord p, int bit) => focusMovesReader?.Invoke(p) is { } bits && ((bits >> bit) & 1) == 1;

    static string BestRoleName(PlayerRecord p, PlayerPosition slot)
    {
        var role = RoleChoicesFor(p).Where(c => c.Role.Phase == PossessionPhase.InPossession && PhaseRoleRatings.Group(c.Position) == PhaseRoleRatings.Group(slot))
            .Select(c => (c, Score: RoleScoreOf(c, p, null))).OrderByDescending(x => x.Score).FirstOrDefault();
        return role.c is null ? "" : $"{RoleNameTr(role.c.Role.Id)} {role.Score:0}";
    }

    (List<string> Weak, List<string> Strong) TeamReport(Squad squad)
    {
        var weak = new List<string>();
        var strong = new List<string>();
        var xi = squad.Eleven;
        var gk = xi.Where(x => x.Position == GK).ToList();
        var def = xi.Where(x => LineOf(x.Position) == Line.Defence).ToList();
        var centre = def.Where(x => x.Position == DC).ToList();
        var full = def.Where(x => IsFullBack(x.Position)).ToList();
        var mid = xi.Where(x => LineOf(x.Position) == Line.Midfield).ToList();
        var att = xi.Where(x => LineOf(x.Position) == Line.Attack).ToList();
        string Names(IEnumerable<(PlayerRecord Player, PlayerPosition Position)> l) => string.Join(", ", l.Select(x => x.Player.DisplayName));

        if (def.Count > 0)
        {
            double speed = Avg(def, PlayerAttribute.Pace, PlayerAttribute.Acceleration);
            if (speed <= 11.5) weak.Add($"Savunma yavaş (Hız/Hızlanma ort. {speed:0.0}): savunma arkasına derin koşular ve ara paslar, hızlı forvet oynat.");
            else if (speed >= 15) strong.Add($"Savunma hızlı (Hız/Hızlanma ort. {speed:0.0}): arkaya atılan toplar az işe yarar, ayağa pas ve kombinasyon oyna.");
            var air = centre.Count > 0 ? centre : def;
            double aerial = Avg(air, PlayerAttribute.Heading, PlayerAttribute.JumpingReach);
            if (aerial <= 11.5) weak.Add($"Stoperler havada zayıf (Kafa/Erişim ort. {aerial:0.0}): kanatlardan orta, duran toplarda uzun boylularını kaleye gönder.");
            else if (aerial >= 15) strong.Add($"Stoperler havada güçlü (Kafa/Erişim ort. {aerial:0.0}): yüksek orta yerine yerden kesme ve geri pas tercih et.");
            double calm = Avg(def, PlayerAttribute.Composure, PlayerAttribute.Decisions);
            if (calm <= 10.5) weak.Add($"Savunma baskıda hata yapar (Soğukkanlılık/Karar ort. {calm:0.0}): önde pres ve yüksek baskı çizgisi.");
            double mark = Avg(centre.Count > 0 ? centre : def, PlayerAttribute.Marking, PlayerAttribute.Positioning, PlayerAttribute.Concentration);
            if (mark <= 11) weak.Add($"Savunma organizasyonu zayıf (Markaj/Pozisyon/Konsantrasyon ort. {mark:0.0}): ceza sahasına koşu yapan orta saha ve ikinci forvet etkili olur.");
            else if (mark >= 15) strong.Add($"Savunma organizasyonu iyi (Markaj/Pozisyon/Konsantrasyon ort. {mark:0.0}): sabırlı top dolaştır, uzaktan şut fırsatlarını kolla.");
            if (full.Count > 0)
            {
                double fb = Avg(full, PlayerAttribute.Marking, PlayerAttribute.Positioning, PlayerAttribute.Tackling);
                if (fb <= 11) weak.Add($"Bekler savunmada zayıf ({Names(full)}, ort. {fb:0.0}): kanat oyuncularını bire bire sok, bindiren bek kullan.");
                if (Avg(full, PlayerAttribute.Stamina, PlayerAttribute.WorkRate) >= 15)
                    strong.Add($"Bekler çok koşar ({Names(full)}): hücuma çıktıklarında arkalarında boşluk kalır; kontra atakta kanatları kullan.");
            }
        }
        if (mid.Count > 0)
        {
            double engine = Avg(mid, PlayerAttribute.Stamina, PlayerAttribute.WorkRate);
            if (engine <= 11.5) weak.Add($"Orta saha çabuk yorulur (Dayanıklılık/Çalışkanlık ort. {engine:0.0}): tempolu oyna, ikinci yarı dinç orta saha sok.");
            double pass = Avg(mid, PlayerAttribute.Passing, PlayerAttribute.Composure, PlayerAttribute.FirstTouch);
            if (pass <= 11) weak.Add($"Orta saha topla zayıf (Pas/Soğukkanlılık/İlk Kontrol ort. {pass:0.0}): orta sahada pres, top kazanınca hızlı geçiş.");
            else if (pass >= 15) strong.Add($"Orta saha topu iyi kullanır (ort. {pass:0.0}): oyun kurucularına yakın markaj, pas yollarını kapat.");
            double win = Avg(mid, PlayerAttribute.Tackling, PlayerAttribute.Anticipation, PlayerAttribute.Positioning);
            if (win <= 10.5) weak.Add($"Orta saha savunmada zayıf (Top Kapma/Önsezi/Pozisyon ort. {win:0.0}): savunma önündeki boşluğa 10 numara ve içe kat eden kanat.");
            if (Avg(mid, PlayerAttribute.Strength, PlayerAttribute.Balance) <= 10)
                weak.Add("Orta saha fiziksel olarak zayıf: güçlü orta saha oyuncularıyla ikili mücadeleye gir.");
        }
        if (att.Count > 0)
        {
            double speed = Avg(att, PlayerAttribute.Pace, PlayerAttribute.Acceleration);
            if (speed >= 15) strong.Add($"Hücum hattı hızlı (ort. {speed:0.0}): savunma çizgisini biraz geri çek, arkada boşluk bırakma.");
            double finish = Avg(att, PlayerAttribute.Finishing, PlayerAttribute.Composure);
            if (finish >= 15) strong.Add($"Bitiriciler etkili (Bitiricilik/Soğukkanlılık ort. {finish:0.0}): ceza sahası içinde boş adam bırakma.");
            else if (finish <= 10.5) weak.Add($"Hücumda bitiricilik zayıf (ort. {finish:0.0}): derin savunup pozisyon vermeyi göze alabilirsin.");
            if (Avg(att, PlayerAttribute.Heading, PlayerAttribute.JumpingReach) >= 15)
                strong.Add("Forvetleri havada güçlü: orta açılmasını engelle, kanat oyuncularına yakın baskı.");
            double press = Avg(att, PlayerAttribute.WorkRate, PlayerAttribute.Stamina);
            if (press <= 10) weak.Add($"Forvetler pres yapmaz (Çalışkanlık/Dayanıklılık ort. {press:0.0}): geriden rahatça oyun kurabilirsin.");
        }
        foreach (var (p, _) in gk)
        {
            if (p.Attribute(PlayerAttribute.AerialReach) <= 11 || p.Attribute(PlayerAttribute.CommandOfArea) <= 11)
                weak.Add($"Kaleci {p.DisplayName} hava toplarında zayıf: köşe vuruşlarında kaleciyi perdele, ceza sahasına yüksek orta.");
            if (p.Attribute(PlayerAttribute.OneOnOnes) <= 11) weak.Add($"Kaleci {p.DisplayName} bire birde zayıf: ara paslarla bire bir pozisyon ara.");
            if (p.Attribute(PlayerAttribute.Handling) <= 11) weak.Add($"Kaleci {p.DisplayName} topu tutamayabilir: uzaktan şut çek, dönen toplara koşu yap.");
            if (p.Attribute(PlayerAttribute.Reflexes) >= 16) strong.Add($"Kaleci {p.DisplayName} refleksleri çok iyi: yakın mesafede plase ya da kaleciyi çalımlama.");
            if (p.Attribute(PlayerAttribute.Kicking) <= 10 && p.Attribute(PlayerAttribute.Passing) <= 10)
                weak.Add($"Kaleci {p.DisplayName} ayakla zayıf: kale vuruşlarında ve geri paslarda kaleciye baskı.");
        }
        if (xi.Count > 0)
        {
            double temper = xi.Average(x => (double)x.Player.PersonalityValue(PersonalityAttribute.Temperament));
            if (temper <= 9) weak.Add($"Takımın mizacı düşük (ort. {temper:0.0}): sert ve agresif oyna, kart görebilirler.");
            double important = xi.Average(x => (double)x.Player.Attribute(PlayerAttribute.ImportantMatches));
            if (important <= 9) weak.Add($"Büyük maçlarda düşüş yaşayabilirler (Önemli Maçlar ort. {important:0.0}).");
            double consistency = xi.Average(x => (double)x.Player.Attribute(PlayerAttribute.Consistency));
            if (consistency <= 9) weak.Add($"İstikrarsız bir takım (İstikrar ort. {consistency:0.0}): kötü günlerine denk gelebilirsin, erken baskı kur.");
        }
        return (weak, strong);
    }

    /// <summary>The opposition instructions for the opponent's eleven, judged against ours (see <see cref="OppositionTips"/>).</summary>
    List<(PlayerRecord Player, PlayerPosition Position, List<string> Tips)> PlayerTips(Squad theirs, Squad mine, string ourLoe, IReadOnlyDictionary<int, string>? theirRoles) =>
        OppositionTips(theirs, mine, ourLoe, theirRoles, HasMove);

    List<string> CompareSquads(Squad mine, Squad theirs)
    {
        var lines = new List<string>();
        foreach (var line in new[] { Line.Goalkeeper, Line.Defence, Line.Midfield, Line.Attack })
        {
            var a = mine.Eleven.Where(x => LineOf(x.Position) == line).ToList();
            var b = theirs.Eleven.Where(x => LineOf(x.Position) == line).ToList();
            if (a.Count == 0 || b.Count == 0) continue;
            double caA = a.Average(x => (double)x.Player.CurrentAbility), caB = b.Average(x => (double)x.Player.CurrentAbility);
            string verdict = caA - caB >= 5 ? "üstünüz" : caB - caA >= 5 ? "rakip üstün" : "denk";
            lines.Add($"{LineTr(line)}: CA {caA:0} - {caB:0} ({verdict}) · hız {Avg(a, PlayerAttribute.Pace, PlayerAttribute.Acceleration):0.0} - {Avg(b, PlayerAttribute.Pace, PlayerAttribute.Acceleration):0.0} · hava {Avg(a, PlayerAttribute.Heading, PlayerAttribute.JumpingReach):0.0} - {Avg(b, PlayerAttribute.Heading, PlayerAttribute.JumpingReach):0.0}");
        }
        return lines;
    }

    /// <summary>Each of our players against the opponent who usually faces him. Anticipation counts on both sides of a duel:
    /// FM27 gives defenders' Marking and Anticipation, and attackers' movement, more weight.</summary>
    static List<(string Text, int Verdict)> Matchups(Squad mine, Squad theirs)
    {
        var result = new List<(string, int)>();
        foreach (var (p, slot) in mine.Eleven)
        {
            if (!Opposite.TryGetValue(slot, out var wanted)) continue;
            var rival = wanted.SelectMany(w => theirs.Eleven.Where(x => x.Position == w)).Select(x => x.Player).FirstOrDefault();
            if (rival is null) continue;
            var notes = new List<string>();
            int score = 0;
            double speed = Speed(p) - Speed(rival);
            if (Math.Abs(speed) >= 2.5) { notes.Add($"hız {(speed > 0 ? "+" : "")}{speed:0.0}"); score += Math.Sign(speed); }
            double strength = p.Attribute(PlayerAttribute.Strength) - rival.Attribute(PlayerAttribute.Strength);
            if (Math.Abs(strength) >= 3) { notes.Add($"güç {(strength > 0 ? "+" : "")}{strength:0}"); score += Math.Sign(strength); }
            double air = Air(p) - Air(rival);
            if (Math.Abs(air) >= 3 && (slot == DC || slot == ST)) { notes.Add($"hava {(air > 0 ? "+" : "")}{air:0.0}"); score += Math.Sign(air); }
            double duel = LineOf(slot) == Line.Defence
                ? One(p, PlayerAttribute.Marking, PlayerAttribute.Tackling, PlayerAttribute.Positioning, PlayerAttribute.Anticipation) - One(rival, PlayerAttribute.Dribbling, PlayerAttribute.OffTheBall, PlayerAttribute.Technique, PlayerAttribute.Anticipation)
                : LineOf(slot) == Line.Attack
                    ? One(p, PlayerAttribute.Dribbling, PlayerAttribute.OffTheBall, PlayerAttribute.Technique, PlayerAttribute.Anticipation) - One(rival, PlayerAttribute.Marking, PlayerAttribute.Tackling, PlayerAttribute.Positioning, PlayerAttribute.Anticipation)
                    : One(p, PlayerAttribute.Passing, PlayerAttribute.Tackling, PlayerAttribute.WorkRate) - One(rival, PlayerAttribute.Passing, PlayerAttribute.Tackling, PlayerAttribute.WorkRate);
            if (Math.Abs(duel) >= 2) { notes.Add($"{(LineOf(slot) == Line.Defence ? "savunma/çalım" : LineOf(slot) == Line.Attack ? "çalım/savunma" : "orta saha")} {(duel > 0 ? "+" : "")}{duel:0.0}"); score += Math.Sign(duel); }
            string verdict = score >= 2 ? "AVANTAJ" : score <= -2 ? "RİSK" : "dengeli";
            result.Add(($"{PositionTr(slot)}: {p.DisplayName} – {rival.DisplayName}  ·  {verdict}{(notes.Count > 0 ? "  (" + string.Join(", ", notes) + ")" : "")}", Math.Sign(score)));
        }
        return result;
    }

    /// <summary>For each slot, a player of ours who suits this opponent better than the one picked.</summary>
    static List<string> SquadAdvice(Squad mine, Squad theirs)
    {
        var advice = new List<string>();
        var theirDef = theirs.Eleven.Where(x => LineOf(x.Position) == Line.Defence).ToList();
        var theirAtt = theirs.Eleven.Where(x => LineOf(x.Position) == Line.Attack).ToList();
        bool slowDefence = theirDef.Count > 0 && Avg(theirDef, PlayerAttribute.Pace, PlayerAttribute.Acceleration) <= 12;
        bool weakAirDefence = theirDef.Count > 0 && Avg(theirDef, PlayerAttribute.Heading, PlayerAttribute.JumpingReach) <= 12;
        bool fastAttack = theirAtt.Count > 0 && Avg(theirAtt, PlayerAttribute.Pace, PlayerAttribute.Acceleration) >= 14;
        bool airAttack = theirAtt.Count > 0 && Avg(theirAtt, PlayerAttribute.Heading, PlayerAttribute.JumpingReach) >= 14;
        double Bonus(PlayerRecord p, PlayerPosition slot) => LineOf(slot) switch
        {
            Line.Attack => (slowDefence ? Speed(p) * 2 : 0) + (weakAirDefence && slot == ST ? Air(p) * 2 : 0),
            Line.Defence => (fastAttack ? Speed(p) * 2 : 0) + (airAttack && slot == DC ? Air(p) * 2 : 0),
            _ => 0,
        };
        var picked = mine.Eleven.Select(x => x.Player.Id).ToHashSet();
        foreach (var (current, slot) in mine.Eleven)
        {
            if (slot == GK) continue;
            double now = SlotScore(current, slot) + Bonus(current, slot);
            var better = mine.All.Where(x => x.Injury is null && !picked.Contains(x.Player.Id) && Familiarity(x.Player, slot) >= 13)
                .Select(x => (x.Player, Score: SlotScore(x.Player, slot) + Bonus(x.Player, slot))).OrderByDescending(x => x.Score).FirstOrDefault();
            if (better.Player is null || better.Score < now + 4) continue;
            string why = LineOf(slot) == Line.Attack && slowDefence ? $"rakip savunma yavaş, hızı {Speed(better.Player):0.0}"
                : LineOf(slot) == Line.Attack && weakAirDefence ? $"rakip havada zayıf, hava topu {Air(better.Player):0.0}"
                : LineOf(slot) == Line.Defence && fastAttack ? $"rakip forvetler hızlı, hızı {Speed(better.Player):0.0}"
                : LineOf(slot) == Line.Defence && airAttack ? $"rakip havada güçlü, hava topu {Air(better.Player):0.0}"
                : "bu mevkide daha uygun";
            advice.Add($"{PositionTr(slot)}: {current.DisplayName} yerine {better.Player.DisplayName} ({why}).");
        }
        var injured = mine.All.Where(x => x.Injury is not null).Select(x => $"{x.Player.DisplayName} ({x.Injury})").ToList();
        if (injured.Count > 0) advice.Add($"Sakatlar: {string.Join(", ", injured)}.");
        if (advice.Count == 0) advice.Add("Seçtiğin 11 bu rakibe uygun görünüyor.");
        return advice;
    }

    internal sealed record Instruction(string Section, string Name, string Value, string Reason);

    /// <summary>
    /// FM27 team instructions (Takım Talimatları) for this opponent, worded as the game words them. The attacking plan, the
    /// line of engagement and the build-up are decided first and the other cards follow them; a card with no clear reason
    /// stays at the game's middle value. With <paramref name="fixedAnchors"/> (the user's own tactic) the dependent cards
    /// follow the user's decisions, the anchor cards still carry the assistant's own view (shown as a thought, never
    /// applied), and cards bound to the user's plan stay neutral. Thresholds are the FM Scout FM26 guide's unless noted.
    /// </summary>
    internal static List<Instruction> TeamInstructions(Squad mine, Squad theirs, Anchors? fixedAnchors, out Anchors used)
    {
        var list = new List<Instruction>();
        const string InPos = "Topa Sahipken", OutPos = "Top Rakipteyken";
        List<(PlayerRecord Player, PlayerPosition Position)> Of(Squad s, Func<PlayerPosition, bool> f) => s.Eleven.Where(x => f(x.Position)).ToList();
        var myDef = Of(mine, p => LineOf(p) == Line.Defence); var myMid = Of(mine, p => LineOf(p) == Line.Midfield);
        var myAtt = Of(mine, p => LineOf(p) == Line.Attack); var myCb = Of(mine, p => p == DC);
        var myWide = Of(mine, p => p is AML or AMR or ML or MR or WBL or WBR or DL or DR);
        var myGk = Of(mine, p => p == GK);
        var myLeft = Of(mine, p => p is AML or ML or WBL or DL); var myRight = Of(mine, p => p is AMR or MR or WBR or DR);
        var thDef = Of(theirs, p => LineOf(p) == Line.Defence); var thMid = Of(theirs, p => LineOf(p) == Line.Midfield);
        var thAtt = Of(theirs, p => LineOf(p) == Line.Attack); var thCb = Of(theirs, p => p == DC);
        var thGk = Of(theirs, p => p == GK);
        var thLeft = Of(theirs, p => p is DL or WBL); var thRight = Of(theirs, p => p is DR or WBR);
        var thWide = Of(theirs, p => p is AML or AMR or ML or MR or WBL or WBR or DL or DR);
        double A(List<(PlayerRecord Player, PlayerPosition Position)> l, params PlayerAttribute[] a) => l.Count == 0 ? 10 : Avg(l, a);
        var P = PlayerAttribute.Pace; var Ac = PlayerAttribute.Acceleration;
        var fig = Figures(mine, theirs);

        double ca = mine.Eleven.Count > 0 && theirs.Eleven.Count > 0
            ? mine.Eleven.Average(x => (double)x.Player.CurrentAbility) - theirs.Eleven.Average(x => (double)x.Player.CurrentAbility) : 0;
        double myAttSpeed = A(myAtt, P, Ac), thDefSpeed = A(thDef, P, Ac), thAttSpeed = A(thAtt, P, Ac), myDefSpeed = A(myDef, P, Ac);
        double thCbAir = A(thCb.Count > 0 ? thCb : thDef, PlayerAttribute.Heading, PlayerAttribute.JumpingReach);
        double thAttAir = A(thAtt, PlayerAttribute.Heading, PlayerAttribute.JumpingReach), myCbAir = fig.CentreBackAir;
        double myEngine = fig.PressUnitEngine, thEngine = A(thMid, PlayerAttribute.Stamina, PlayerAttribute.WorkRate);
        double myMidTech = A(myMid, PlayerAttribute.Passing, PlayerAttribute.FirstTouch, PlayerAttribute.Composure);
        double thBuild = A(thDef.Concat(thMid).ToList(), PlayerAttribute.Passing, PlayerAttribute.Composure, PlayerAttribute.FirstTouch);
        double thMidPass = A(thMid, PlayerAttribute.Passing, PlayerAttribute.Vision);
        double thWidePass = A(thWide, PlayerAttribute.Passing, PlayerAttribute.Crossing);
        var attack = myMid.Concat(myAtt).ToList();
        double myCreative = A(attack, PlayerAttribute.Flair, PlayerAttribute.Vision, PlayerAttribute.Dribbling), myDecisions = A(attack, PlayerAttribute.Decisions);
        double myLongTop = attack.Select(x => (double)x.Player.Attribute(PlayerAttribute.LongShots)).OrderByDescending(x => x).Take(3).DefaultIfEmpty(10).Average();
        double myLong = A(attack, PlayerAttribute.LongShots);
        double myCross = A(myWide, PlayerAttribute.Crossing);
        double myDribble = A(myAtt, PlayerAttribute.Dribbling, PlayerAttribute.Flair, PlayerAttribute.Agility), myDribbleOnly = A(myAtt, PlayerAttribute.Dribbling);
        double myAttTech = A(myAtt, PlayerAttribute.Technique, PlayerAttribute.FirstTouch);
        double thMark = A(thCb.Count > 0 ? thCb : thDef, PlayerAttribute.Marking, PlayerAttribute.Positioning, PlayerAttribute.Concentration);
        double myCbBuild = A(myCb.Concat(myGk).ToList(), PlayerAttribute.Passing, PlayerAttribute.Composure, PlayerAttribute.FirstTouch);
        double thPress = A(thAtt, PlayerAttribute.WorkRate, PlayerAttribute.Stamina);
        double thAttDribble = A(thAtt, PlayerAttribute.Dribbling, PlayerAttribute.Agility);
        double thLeftDef = A(thLeft, PlayerAttribute.Marking, PlayerAttribute.Positioning, PlayerAttribute.Tackling, Ac);
        double thRightDef = A(thRight, PlayerAttribute.Marking, PlayerAttribute.Positioning, PlayerAttribute.Tackling, Ac);
        double thCentreDef = A(thMid, PlayerAttribute.Tackling, PlayerAttribute.Anticipation, PlayerAttribute.Positioning);
        double myLeftAtt = A(myLeft, PlayerAttribute.Crossing, PlayerAttribute.Dribbling, P, Ac), myRightAtt = A(myRight, PlayerAttribute.Crossing, PlayerAttribute.Dribbling, P, Ac);
        double thCross = A(thWide, PlayerAttribute.Crossing);
        double thGkHands = thGk.Count == 0 ? 12 : One(thGk[0].Player, PlayerAttribute.Handling, PlayerAttribute.Reflexes);
        double thGkAir = thGk.Count == 0 ? 12 : One(thGk[0].Player, PlayerAttribute.AerialReach, PlayerAttribute.CommandOfArea);
        double ourSetPiece = mine.Eleven.Where(x => x.Position != GK).Select(x => AerialThreat(x.Player)).OrderByDescending(x => x).Take(4).DefaultIfEmpty(0).Average();
        double theirSetPiece = theirs.Eleven.Where(x => x.Position != GK).Select(x => AerialThreat(x.Player)).OrderByDescending(x => x).Take(4).DefaultIfEmpty(0).Average();
        int bestCorners = mine.Eleven.Select(x => x.Player.Attribute(PlayerAttribute.Corners)).DefaultIfEmpty(0).Max();
        double runGap = myAttSpeed - thDefSpeed, defGap = thAttSpeed - myDefSpeed;
        void Add(string section, string name, string value, string reason) => list.Add(new Instruction(section, name, Canon(name, value), reason));
        string F(double v) => v.ToString("0.0");

        // The assistant's own view of the three decisions.
        bool counterChance = (ca <= -8 || runGap >= 2) && myAttSpeed >= 14;
        Plan prefPlan = counterChance ? Plan.Counter : ca >= 8 && myMidTech >= 13 ? Plan.Control : Plan.Balanced;
        string prefPlanWhy = prefPlan switch
        {
            Plan.Counter => ca <= -8 ? $"rakip ortalamada {F(-ca)} CA güçlü ve forvetlerin hızlı ({F(myAttSpeed)})" : $"forvetlerin rakip savunmadan {F(runGap)} hızlı",
            Plan.Control => $"üstünsün (CA +{F(ca)}) ve orta sahan teknik ({F(myMidTech)})",
            _ => ca <= -8 ? $"rakip güçlü ama forvetlerin kontra için yavaş ({F(myAttSpeed)}; 14+ gerekir)" : "denk güçler",
        };
        bool highPressFits = thBuild <= 11.5 && myEngine >= 13.5 && fig.CentreBackPace >= 12 && defGap < 2.5;
        string prefLoe = highPressFits ? "Önde Pres" : ca <= -8 || defGap >= 2.5 ? "Derinde Pres" : "Orta Bölgede Pres";
        string prefLoeWhy = prefLoe switch
        {
            "Önde Pres" => $"rakip geriden topla zayıf ({F(thBuild)}), pres birimin dayanıklı ({F(myEngine)}), stoperlerin yeterince hızlı ({F(fig.CentreBackPace)})",
            "Derinde Pres" => defGap >= 2.5 ? $"rakip forvetler savunmandan {F(defGap)} hızlı; arkada alan bırakma" : "güçlü rakibe karşı alan verme",
            _ => thBuild <= 11.5 ? $"rakip geriden zayıf ama önde pres için pres birimi {F(myEngine)} (13,5+) ve stoper hızı {F(fig.CentreBackPace)} (12+) gerekir" : $"rakibin oyun kurma ort. {F(thBuild)}",
        };
        string prefBuild = thPress >= 14 && myCbBuild >= 13 && fig.CentreBackBuildMin >= 12 ? "Presi Paslaşarak Kır" : thPress >= 14 || myCbBuild <= 10.5 ? "Presi Uzun Topla Kır" : "Dengeli";
        string prefBuildWhy = prefBuild switch
        {
            "Presi Paslaşarak Kır" => $"rakip forvetler çok pres yapar ({F(thPress)}), stoper ve kalecin topla iyi ({F(myCbBuild)})",
            "Presi Uzun Topla Kır" => thPress >= 14 ? $"rakip çok pres yapar ({F(thPress)}), stoperlerin baskıda riskli (en zayıfı {F(fig.CentreBackBuildMin)})" : $"stoper ve kaleci topla zayıf ({F(myCbBuild)})",
            _ => "-",
        };
        Plan plan = fixedAnchors?.Plan ?? prefPlan;
        string loe = fixedAnchors?.Loe ?? prefLoe, build = fixedAnchors?.BuildUp ?? prefBuild;
        used = new Anchors(plan, loe, build);
        bool planIsUsers = fixedAnchors is not null && plan != Plan.Balanced;
        const string usersPlan = "planın senin taktiğinden; buna dokunulmaz";

        // Topa sahipken
        string pass = planIsUsers ? "Standart" : plan == Plan.Counter ? "Dikine Uzun Paslı" : plan == Plan.Control ? (myMidTech >= 13 ? "Kısa Pas" : "Standart")
            : runGap >= 2 ? "Dikine Uzun Paslı" : myMidTech >= 14 && thEngine <= 12.5 ? "Kısa Pas" : "Standart";
        Add(InPos, "Pas Anlayışı", pass, planIsUsers ? usersPlan : plan == Plan.Counter ? "kontra planı: top kazanınca direkt oyna"
            : plan == Plan.Control ? (pass == "Kısa Pas" ? $"topa sahip olma planı, orta sahan teknik ({F(myMidTech)})" : $"kısa pas için orta sahada Pas/İlk Kontrol/Soğukkanlılık 13+ gerekir ({F(myMidTech)})")
            : runGap >= 2 ? $"forvetlerin rakip savunmadan {F(runGap)} hızlı" : pass == "Kısa Pas" ? $"orta sahan topu iyi kullanıyor ({F(myMidTech)}), rakip orta saha yorulur" : "belirgin bir üstünlük yok");
        string tempo = planIsUsers ? "Standart" : plan == Plan.Counter ? (fig.TeamStamina >= 13 ? "Yüksek" : "Standart")
            : plan == Plan.Control ? (thEngine - myEngine >= 2 ? "Düşük" : "Standart")
            : myEngine - thEngine >= 2 && fig.TeamStamina >= 13 ? "Yüksek" : "Standart";
        Add(InPos, "Tempo", tempo, planIsUsers ? usersPlan
            : plan == Plan.Counter ? (tempo == "Yüksek" ? "kontra yüksek tempoyla gider" : $"kontra için yüksek tempo ister ama takımın Dayanıklılığı {F(fig.TeamStamina)} (13+ gerekir)")
            : tempo == "Düşük" ? $"rakip orta saha daha dayanıklı ({F(thEngine)} - {F(myEngine)}); topu tut, ritmi düşür"
            : tempo == "Yüksek" ? $"takımın daha dayanıklı ({F(myEngine)} - {F(thEngine)})" : "dayanıklılık yakın");
        bool flankWeak = Math.Min(thLeftDef, thRightDef) <= 11.5 || (thCbAir <= 12 && myCross >= 13);
        Add(InPos, "Hücum Genişliği", flankWeak && myWide.Count >= 2 ? "Geniş Alan" : thCentreDef + 1 < Math.Min(thLeftDef, thRightDef) ? "Dar Alan" : "Standart",
            flankWeak ? "rakibin kanat savunması ya da hava topu zayıf" : thCentreDef + 1 < Math.Min(thLeftDef, thRightDef) ? $"rakibin merkezi daha zayıf ({F(thCentreDef)})" : "kanat ve merkez dengeli");
        string transition = fixedAnchors is not null ? (plan == Plan.Balanced && counterChance ? "Kontratak" : "Standart")
            : plan == Plan.Counter ? "Kontratak" : plan == Plan.Control ? "Dağılımı Koru" : "Standart";
        Add(InPos, "Hücum Geçişi", transition, transition == "Kontratak" ? prefPlanWhy + "; kontra 14+ hızlı forvet ister" : transition == "Dağılımı Koru" ? prefPlanWhy : "-");
        Add(InPos, "Maç İçindeki Serbestlik", myCreative >= 14 && myDecisions >= 13 && plan != Plan.Control ? "Daha Yaratıcı" : myCreative <= 10.5 ? "Daha Disiplinli" : "Dengeli",
            $"hücum ve orta sahanın Özel Yetenek/Vizyon/Dripling ort. {F(myCreative)}, Karar {F(myDecisions)}");
        bool earlyCross = fig.TargetAir >= thCbAir + 2 && myCross >= 13;
        bool workIn = !earlyCross && thMark >= 15 && plan != Plan.Counter && pass is not ("Dikine Uzun Paslı" or "İleri Şişir") && myAttTech >= 13;
        Add(InPos, "Sabır", earlyCross ? "Fazla Bekletmeden Orta Aç" : workIn ? "Rakip Ceza Alanına Paslaşarak Gir" : "Standart",
            earlyCross ? $"ceza sahası hedefin havada rakip stoperlerden üstün ({F(fig.TargetAir)} - {F(thCbAir)}), kanatların orta yapar ({F(myCross)})"
            : workIn ? $"rakip savunma iyi organize ({F(thMark)}), hücumcuların teknik ({F(myAttTech)}); sabırla aç" : "-");
        Add(InPos, "Uzaktan Şutlar", myLongTop >= 15 ? "Cesaretlendir" : myLong <= 12 ? "Vazgeçir" : "Dengeli",
            (myLongTop >= 15 ? $"en iyi 3 şutçunun Uzaktan Şut ort. {F(myLongTop)}" : myLong <= 12 ? $"orta saha ve hücumun Uzaktan Şut ort. {F(myLong)} (13 altı top kaybettirir)" : "-")
            + (thGkHands <= 11.5 ? $"; not: rakip kaleci topu tutmakta zayıf ({F(thGkHands)})" : ""));
        Add(InPos, "Orta Açış Şekli", fig.TargetIsAerial && fig.TargetAir > thCbAir ? "Havadan Orta Yap" : "Yerden Orta Yap",
            fig.TargetIsAerial && fig.TargetAir > thCbAir ? $"hedef forvetin havada güçlü ve rakip stoperlerden üstün ({F(fig.TargetAir)} - {F(thCbAir)})"
            : "havadan orta için forvette Kafa 16+, Zıplama 14+, Güç 13+ gerekir; yerden orta ve geriye çevirme daha verimli" + (thGkAir <= 11.5 ? $" (not: rakip kaleci havada zayıf, {F(thGkAir)})" : ""));
        Add(InPos, "Dripling", myDribble >= 14 ? "Teşvik et" : myDribbleOnly <= 10.5 ? "Vazgeçir" : "Dengeli",
            $"hücumcuların Dripling/Özel Yetenek/Çeviklik ort. {F(myDribble)}");
        double leftScore = myLeftAtt - thRightDef, rightScore = myRightAtt - thLeftDef;
        string side = thLeft.Count == 0 || thRight.Count == 0 || myLeft.Count == 0 || myRight.Count == 0 ? "Dengeli"
            : Math.Max(thLeftDef, thRightDef) <= 11.5 && Math.Abs(leftScore - rightScore) < 1.5 ? "Her İki Kanat"
            : leftScore - rightScore >= 1.5 ? "Sol" : rightScore - leftScore >= 1.5 ? "Sağ" : "Dengeli";
        string sideReason = side switch
        {
            "Sol" => $"bizim sol kanat ({F(myLeftAtt)}) rakibin sağ bekine ({F(thRightDef)}) karşı daha avantajlı",
            "Sağ" => $"bizim sağ kanat ({F(myRightAtt)}) rakibin sol bekine ({F(thLeftDef)}) karşı daha avantajlı",
            "Her İki Kanat" => "rakibin iki beki de zayıf",
            _ => "iki kanatta belirgin fark yok",
        };
        bool centreWeak = side == "Dengeli" && thCentreDef + 1 < Math.Min(thLeftDef, thRightDef);
        Add(InPos, "Oynanacak Bölge", centreWeak ? "Orta" : side, centreWeak ? $"rakibin merkezi daha zayıf ({F(thCentreDef)})" : sideReason);
        Add(InPos, "Destek Koşuları", side, sideReason);
        Add(InPos, "Pas Karşılama", myAttSpeed >= 14 && thDefSpeed <= 12.5 ? "Koşu Yoluna Pas Yap" : thDefSpeed >= 15 ? "Ayağa Pas Ver" : "Dengeli",
            myAttSpeed >= 14 && thDefSpeed <= 12.5 ? "hızlı forvet, yavaş savunma" : thDefSpeed >= 15 ? "rakip savunma hızlı, boşluğa atılan toplar kesilir" : "-");
        Add(InPos, "Oyun Kurulumu Stratejisi", prefBuild, prefBuildWhy);
        string gkTarget = build == "Presi Paslaşarak Kır" ? "Stoperler"
            : build == "Presi Uzun Topla Kır" ? (fig.TargetAir >= 15 && fig.TargetAir >= thCbAir ? "Pivot Santrafor" : fig.TargetPace >= 15 ? "Rakip Defansın Arkasına" : fig.WidePace >= 14 ? "Kanatlar" : "Dengeli")
            : "Dengeli";
        Add(InPos, "Kalecinin Topu Oyuna Sokması", gkTarget, gkTarget switch
        {
            "Stoperler" => "presi pasla kırmak için kaleci stoperlere dağıtsın",
            "Pivot Santrafor" => $"uzun oyunda hedef havada üstün forvetin ({F(fig.TargetAir)})",
            "Rakip Defansın Arkasına" => $"uzun oyunda hedef hızlı forvetin koşusu ({F(fig.TargetPace)})",
            "Kanatlar" => $"uzun oyunda hedef hızlı kanatların ({F(fig.WidePace)})",
            _ => "-",
        });
        Add(InPos, "Kalecinin Topu Oyuna Sokması (Hız)", planIsUsers ? "Dengeli" : plan == Plan.Counter ? "Topu Hızlıca Çıkar" : "Dengeli",
            planIsUsers ? usersPlan : plan == Plan.Counter ? "top kalecideyken hızlı kontra" : "-");
        Add(InPos, "Duran Top Kazanmaya Çalış", ourSetPiece - theirSetPiece >= 1.5 && bestCorners >= 14 ? "Duran Top Kazanmaya Çalış" : "Top Oyun İçinde Kalsın",
            $"hava topu gücü (en iyi 4): biz {F(ourSetPiece)} - rakip {F(theirSetPiece)}, en iyi kornerci {bestCorners}");
        Add(InPos, "Aut Atışları", build == "Presi Paslaşarak Kır" ? "Kısa" : build == "Presi Uzun Topla Kır" ? "Uzun" : "Karışık",
            build == "Presi Paslaşarak Kır" ? "presi pasla kırmak kısa kale vuruşuyla başlar" : build == "Presi Uzun Topla Kır" ? "presi uzun topla geçmek uzun kale vuruşu ister" : "dengeli oyun kurulumu");
        Add(InPos, "Zaman Geçirme", "Standart", "öne geçince Daha Sık, geride kalınca Daha Seyrek yap");

        // Top rakipteyken
        Add(OutPos, "Baskı Hattı", prefLoe, prefLoeWhy);
        string defLine = loe switch
        {
            "Önde Pres" => fig.CentreBackPace - thAttSpeed >= 1 ? "Çok Önde" : "Önde",
            "Derinde Pres" => defGap >= 4 ? "Çok Geride" : "Geride",
            _ => defGap >= 2.5 ? "Geride" : defGap <= -2 ? "Önde" : "Standart",
        };
        Add(OutPos, "Savunma Hattı", defLine, loe switch
        {
            "Önde Pres" => "Önde Pres önde bir hat ister" + (defLine == "Çok Önde" ? $"; stoperlerin rakip forvetlerden hızlı ({F(fig.CentreBackPace)} - {F(thAttSpeed)})" : ""),
            "Derinde Pres" => "Derinde Pres geride bir hat ister" + (defLine == "Çok Geride" ? $"; rakip forvetler {F(defGap)} puan hızlı" : ""),
            _ => $"rakip forvetlerin hızı {F(thAttSpeed)}, savunmanınki {F(myDefSpeed)}",
        });
        Add(OutPos, "Savunma Hattı Hareketliliği", defLine is "Önde" or "Çok Önde" ? "Daha Sık Önde Savun" : defLine is "Geride" or "Çok Geride" ? "Daha Sık Geriye Yaslan" : "Dengeli",
            defLine is "Önde" or "Çok Önde" ? "hat önde, çizgiyi önde tut" : defLine is "Geride" or "Çok Geride" ? "arkada boşluk bırakma" : "-");
        string pressing = loe switch
        {
            "Önde Pres" => myEngine >= 15 ? "Yüksek Şiddetli" : "Çok Şiddetli",
            "Derinde Pres" => "Düşük Şiddetli",
            _ => myEngine <= 11 ? "Düşük Şiddetli" : "Standart",
        };
        Add(OutPos, "Pres Şiddeti", pressing, pressing switch
        {
            "Yüksek Şiddetli" => $"önde pres ve elit dayanıklılık ({F(myEngine)})",
            "Çok Şiddetli" => myEngine >= 15 ? "önde pres" : $"önde pres; en üst kademe için pres birimi 15+ ister ({F(myEngine)})",
            "Düşük Şiddetli" => loe == "Derinde Pres" ? "derin blokta pres oyuncuları yerinden çeker" : $"takımın dayanıklılığı düşük ({F(myEngine)})",
            _ => "-",
        });
        double counterPressNeed = loe == "Önde Pres" ? 15 : 14;
        string defTransition = loe == "Derinde Pres" ? "Kademeye Dön" : myEngine >= counterPressNeed && thBuild <= 12.5 ? "Karşı Pres" : defGap >= 2 || ca <= -6 ? "Kademeye Dön" : "Standart";
        Add(OutPos, "Savunma Geçişi", defTransition, defTransition switch
        {
            "Karşı Pres" => $"top kaybında hemen bas: rakip baskıda zorlanır, pres birimin dayanıklı ({F(myEngine)})",
            "Kademeye Dön" => loe == "Derinde Pres" ? "derin blokta top kaybında yerine dön" : defGap >= 2 ? "rakibin hızlı kontrasına karşı hemen yerleş" : "güçlü rakibe karşı önce yerleş",
            _ => "-",
        });
        double myDefTackle = A(myDef, PlayerAttribute.Tackling), myDefAggression = A(myDef, PlayerAttribute.Aggression);
        bool getStuckIn = myDefTackle >= 15 && thAttDribble <= 12 && myDefAggression < 16;
        Add(OutPos, "Topa Müdahale Ederken", thAttDribble >= 15 ? "Ayakta Savun" : getStuckIn ? "Topa Dal" : "Standart",
            thAttDribble >= 15 ? $"rakip hücumcular çalımcı ({F(thAttDribble)})" : getStuckIn ? "savunman top kapmada iyi, rakip çalımda zayıf"
            : myDefTackle >= 15 && thAttDribble <= 12 ? $"savunman agresif ({F(myDefAggression)}); topa dalmak kart getirir" : "-");
        double thBackPass = A(thCb.Concat(thGk).ToList(), PlayerAttribute.Passing, PlayerAttribute.Composure);
        bool shortGk = loe == "Önde Pres" && thBackPass <= 12 && fig.ForwardPace >= 13 && fig.ForwardWorkRate >= 13
            && (fig.TheirStrikerAir is not { } stAir || myCbAir >= stAir - 1) && fig.HasHoldingMidfielder;
        Add(OutPos, "Kaleci Top Dağıtımı - Kısa", shortGk ? "Evet" : "Hayır",
            shortGk ? $"rakibin stoper ve kalecisi topla zayıf ({F(thBackPass)}); kaleci top tutarken bas, uzun topa ya da riskli pasa zorla"
            : loe != "Önde Pres" ? "kısa dağıtımı engellemek yalnızca Önde Pres'le işe yarar" : $"rakibin stoper ve kalecisi topla iyi ya da pres koşulları yok ({F(thBackPass)})");
        bool aerialThreat = fig.TheirStrikerAir is { } threatAir && threatAir - myCbAir >= 2;
        Add(OutPos, "Pres Odağı", aerialThreat ? "Rakibi Merkezden Oynamaya Zorla" : thWidePass + 1 < thMidPass ? "Rakibi Kanatlardan Oynamaya Zorla" : thMidPass + 1 < thWidePass ? "Rakibi Merkezden Oynamaya Zorla" : "Dengeli",
            aerialThreat ? $"rakip forvet havada stoperlerinden güçlü ({F(fig.TheirStrikerAir!.Value)} - {F(myCbAir)}); oyunu kanada itmek ona orta taşır"
            : thWidePass + 1 < thMidPass ? $"rakibin merkezi topu daha iyi kullanıyor ({F(thMidPass)} - kanat {F(thWidePass)})" : thMidPass + 1 < thWidePass ? $"rakibin kanatları daha tehlikeli ({F(thWidePass)} - merkez {F(thMidPass)})" : "-");
        Add(OutPos, "Rakibe Orta Fırsatı", thAttAir >= 14 || thCross >= 14 ? "Ortaları Engelle" : thAttAir <= 11.5 && myCbAir >= 14 ? "Rakibin Orta Yapmasına İzin Ver" : "Dengeli",
            thAttAir >= 14 ? $"rakip forvetler havada güçlü ({F(thAttAir)})" : thCross >= 14 ? $"rakibin ortaları iyi ({F(thCross)})" : thAttAir <= 11.5 && myCbAir >= 14 ? "rakip havada zayıf, stoperlerin güçlü" : "-");

        // Zihniyet: the plan's usual mentality, one step either way for a clear gap, never an extreme one before kick-off
        // (FM27's styles start at these; FM-Arena's mentality series found small differences).
        string mentality = ShiftMentality(plan switch { Plan.Counter => "Temkinli", Plan.Control => "Pozitif Futbol", _ => "Dengeli" }, ca >= 12 ? 1 : ca <= -12 ? -1 : 0);
        bool stacked = loe == "Önde Pres" && tempo is "Yüksek" or "Daha Yüksek" && defLine is "Önde" or "Çok Önde";
        if (stacked && Array.IndexOf(MatchMentalities, mentality) > Array.IndexOf(MatchMentalities, "Pozitif Futbol")) mentality = "Pozitif Futbol";
        list.Insert(0, new Instruction("Zihniyet", "Zihniyet", mentality,
            $"ilk 11'lerin CA farkı {(ca >= 0 ? "+" : "")}{ca:0}" + (stacked ? "; önde pres, yüksek tempo ve önde hat zaten riskli, Pozitif'in üstüne çıkma" : "")));
        return list;
    }

    static readonly (string Section, string Name, string Neutral)[] InstructionKeys =
    [
        ("Topa Sahipken", "Pas Anlayışı", "Standart"), ("Topa Sahipken", "Tempo", "Standart"),
        ("Topa Sahipken", "Hücum Genişliği", "Standart"), ("Topa Sahipken", "Hücum Geçişi", "Standart"),
        ("Topa Sahipken", "Maç İçindeki Serbestlik", "Dengeli"), ("Topa Sahipken", "Sabır", "Standart"),
        ("Topa Sahipken", "Uzaktan Şutlar", "Dengeli"), ("Topa Sahipken", "Orta Açış Şekli", "Dengeli"),
        ("Topa Sahipken", "Dripling", "Dengeli"), ("Topa Sahipken", "Oynanacak Bölge", "Dengeli"),
        ("Topa Sahipken", "Destek Koşuları", "Dengeli"), ("Topa Sahipken", "Pas Karşılama", "Dengeli"),
        ("Topa Sahipken", "Oyun Kurulumu Stratejisi", "Dengeli"), ("Topa Sahipken", "Kalecinin Topu Oyuna Sokması", "Dengeli"),
        ("Topa Sahipken", "Kalecinin Topu Oyuna Sokması (Hız)", "Dengeli"), ("Topa Sahipken", "Duran Top Kazanmaya Çalış", "Top Oyun İçinde Kalsın"),
        ("Topa Sahipken", "Aut Atışları", "Karışık"), ("Topa Sahipken", "Zaman Geçirme", "Standart"),
        ("Top Rakipteyken", "Baskı Hattı", "Orta Bölgede Pres"), ("Top Rakipteyken", "Savunma Hattı", "Standart"),
        ("Top Rakipteyken", "Savunma Hattı Hareketliliği", "Dengeli"), ("Top Rakipteyken", "Pres Şiddeti", "Standart"),
        ("Top Rakipteyken", "Savunma Geçişi", "Standart"), ("Top Rakipteyken", "Topa Müdahale Ederken", "Standart"),
        ("Top Rakipteyken", "Kaleci Top Dağıtımı - Kısa", "Hayır"), ("Top Rakipteyken", "Pres Odağı", "Dengeli"),
        ("Top Rakipteyken", "Rakibe Orta Fırsatı", "Dengeli"),
    ];

    static string NeutralOf(string name) => name == "Zihniyet" ? "Dengeli" : InstructionKeys.FirstOrDefault(k => k.Name == name).Neutral ?? "Standart";

    // FM27's ten ready-made styles with the mentality and the instructions each sets, as All Things How's FM27 tactics guide
    // lists them (in the game's wording). Out-of-possession settings are given only where the guide states them; the
    // game's own preset applies everything else, so applying a preset sends only these cards.
    static readonly Dictionary<string, Dictionary<string, string>> Systems = new()
    {
        ["Topa Sahip Ol"] = new() { ["Zihniyet"] = "Pozitif Futbol", ["Pas Anlayışı"] = "Kısa Pas", ["Oyun Kurulumu Stratejisi"] = "Presi Paslaşarak Kır",
            ["Kalecinin Topu Oyuna Sokması"] = "Stoperler", ["Aut Atışları"] = "Kısa", ["Tempo"] = "Düşük", ["Savunma Hattı"] = "Önde" },
        ["Gegenpress"] = new() { ["Zihniyet"] = "Dengeli", ["Oyun Kurulumu Stratejisi"] = "Presi Paslaşarak Kır", ["Kalecinin Topu Oyuna Sokması"] = "Stoperler",
            ["Tempo"] = "Daha Yüksek", ["Hücum Genişliği"] = "Dar Alan", ["Hücum Geçişi"] = "Kontratak",
            ["Baskı Hattı"] = "Önde Pres", ["Savunma Hattı"] = "Önde", ["Savunma Hattı Hareketliliği"] = "Daha Sık Önde Savun", ["Savunma Geçişi"] = "Karşı Pres" },
        ["Tiki-Taka"] = new() { ["Zihniyet"] = "Pozitif Futbol", ["Pas Anlayışı"] = "Aşırı Kısa Pas", ["Pas Karşılama"] = "Ayağa Pas Ver",
            ["Oyun Kurulumu Stratejisi"] = "Presi Paslaşarak Kır", ["Orta Açış Şekli"] = "Yerden Orta Yap", ["Kalecinin Topu Oyuna Sokması"] = "Stoperler",
            ["Kalecinin Topu Oyuna Sokması (Hız)"] = "Topu Hızlıca Çıkar", ["Aut Atışları"] = "Kısa" },
        ["Dikey Tiki-Taka"] = new() { ["Zihniyet"] = "Dengeli", ["Pas Anlayışı"] = "Kısa Pas", ["Hücum Genişliği"] = "Dar Alan" },
        ["Kanat Oyunu"] = new() { ["Zihniyet"] = "Dengeli", ["Pas Anlayışı"] = "Dikine Uzun Paslı", ["Oynanacak Bölge"] = "Her İki Kanat",
            ["Kalecinin Topu Oyuna Sokması"] = "Bekler", ["Tempo"] = "Yüksek", ["Hücum Genişliği"] = "Çok Geniş Alan" },
        ["Uzun Top"] = new() { ["Zihniyet"] = "Dengeli", ["Pas Anlayışı"] = "İleri Şişir", ["Oyun Kurulumu Stratejisi"] = "Presi Uzun Topla Kır",
            ["Sabır"] = "Fazla Bekletmeden Orta Aç", ["Duran Top Kazanmaya Çalış"] = "Duran Top Kazanmaya Çalış", ["Maç İçindeki Serbestlik"] = "Daha Disiplinli" },
        ["Akıcı Kontra Atak"] = new() { ["Zihniyet"] = "Temkinli", ["Pas Anlayışı"] = "Kısa Pas", ["Pas Karşılama"] = "Koşu Yoluna Pas Yap",
            ["Kalecinin Topu Oyuna Sokması (Hız)"] = "Topu Hızlıca Çıkar", ["Tempo"] = "Yüksek", ["Hücum Geçişi"] = "Kontratak", ["Savunma Hattı"] = "Geride" },
        ["Hızlı Kontra Atak"] = new() { ["Zihniyet"] = "Temkinli", ["Pas Anlayışı"] = "Dikine Uzun Paslı", ["Pas Karşılama"] = "Koşu Yoluna Pas Yap",
            ["Oyun Kurulumu Stratejisi"] = "Presi Uzun Topla Kır", ["Kalecinin Topu Oyuna Sokması (Hız)"] = "Topu Hızlıca Çıkar", ["Tempo"] = "Yüksek",
            ["Hücum Geçişi"] = "Kontratak" },
        ["Catenaccio"] = new() { ["Zihniyet"] = "Savunma Ağırlıklı", ["Pas Anlayışı"] = "Dikine Uzun Paslı", ["Oyun Kurulumu Stratejisi"] = "Presi Uzun Topla Kır",
            ["Duran Top Kazanmaya Çalış"] = "Duran Top Kazanmaya Çalış", ["Maç İçindeki Serbestlik"] = "Daha Disiplinli",
            ["Kalecinin Topu Oyuna Sokması (Hız)"] = "Tempoyu Düşür", ["Tempo"] = "Düşük" },
        ["Kaleye Otobüs Çek"] = new() { ["Zihniyet"] = "Savunma Ağırlıklı", ["Pas Anlayışı"] = "Dikine Uzun Paslı", ["Pas Karşılama"] = "Koşu Yoluna Pas Yap",
            ["Oyun Kurulumu Stratejisi"] = "Presi Uzun Topla Kır", ["Sabır"] = "Fazla Bekletmeden Orta Aç", ["Duran Top Kazanmaya Çalış"] = "Duran Top Kazanmaya Çalış" },
    };

    /// <summary>The ready-made style that suits our eleven, with its instructions. A style that needs what the squad lacks
    /// (stamina and centre-back pace for Gegenpress, 13+ passing, first touch and composure for possession) loses a point.</summary>
    static (string System, List<string> Reasons, List<Instruction> Values) MainTactic(Squad mine)
    {
        List<(PlayerRecord Player, PlayerPosition Position)> Of(Func<PlayerPosition, bool> f) => mine.Eleven.Where(x => f(x.Position)).ToList();
        double A(List<(PlayerRecord Player, PlayerPosition Position)> l, params PlayerAttribute[] a) => l.Count == 0 ? 10 : Avg(l, a);
        var def = Of(p => LineOf(p) == Line.Defence); var mid = Of(p => LineOf(p) == Line.Midfield || p == AMC);
        var att = Of(p => LineOf(p) == Line.Attack); var outfield = Of(p => p != GK);
        var wide = Of(p => p is AML or AMR or ML or MR or WBL or WBR); var strikers = Of(p => p == ST);
        var cb = Of(p => p == DC);
        double pass = A(mid.Concat(att).ToList(), PlayerAttribute.Passing, PlayerAttribute.FirstTouch, PlayerAttribute.Technique, PlayerAttribute.Composure, PlayerAttribute.Vision);
        double tech = A(mid, PlayerAttribute.Passing, PlayerAttribute.FirstTouch, PlayerAttribute.Composure);
        double defPass = A(def, PlayerAttribute.Passing, PlayerAttribute.Composure);
        double engine = A(outfield, PlayerAttribute.Stamina, PlayerAttribute.WorkRate, PlayerAttribute.Teamwork);
        double stamina = A(outfield, PlayerAttribute.Stamina);
        double press = A(mid.Concat(att).ToList(), PlayerAttribute.Aggression, PlayerAttribute.WorkRate, PlayerAttribute.Acceleration);
        double attSpeed = A(att, PlayerAttribute.Pace, PlayerAttribute.Acceleration);
        double defSpeed = A(def, PlayerAttribute.Pace, PlayerAttribute.Acceleration);
        double cbSpeed = A(cb.Count > 0 ? cb : def, PlayerAttribute.Pace, PlayerAttribute.Acceleration);
        double wideCross = A(wide.Count > 0 ? wide : att, PlayerAttribute.Crossing, PlayerAttribute.Dribbling);
        double stAir = A(strikers.Count > 0 ? strikers : att, PlayerAttribute.Heading, PlayerAttribute.JumpingReach, PlayerAttribute.Strength);
        double defOrg = A(def, PlayerAttribute.Marking, PlayerAttribute.Positioning, PlayerAttribute.Concentration);
        double ca = mine.Eleven.Count == 0 ? 130 : mine.Eleven.Average(x => (double)x.Player.CurrentAbility);
        double strong = ca >= 150 ? 0.6 : ca >= 140 ? 0.3 : 0, weak = ca <= 120 ? 0.6 : ca <= 130 ? 0.3 : 0;
        double gegenpressFit = (stamina >= 13 ? 0 : -1) + (cbSpeed >= 12 ? 0 : -1), possessionFit = tech >= 13 ? 0 : -1;
        var scores = new Dictionary<string, (double Score, string Why)>
        {
            ["Topa Sahip Ol"] = ((pass + defPass) / 2 + strong + possessionFit, $"topla oynama ort. {pass:0.0}, defansın pası {defPass:0.0}, orta saha tekniği {tech:0.0}"),
            ["Tiki-Taka"] = ((pass + defPass) / 2 + strong - 0.3 + possessionFit, $"topla oynama ort. {pass:0.0}, orta saha tekniği {tech:0.0}"),
            ["Gegenpress"] = ((engine + press) / 2 + (defSpeed >= 13 ? 0.4 : -0.4) + strong / 2 + gegenpressFit, $"koşu/çalışkanlık {engine:0.0}, Dayanıklılık {stamina:0.0}, pres gücü {press:0.0}, stoper hızı {cbSpeed:0.0}"),
            ["Dikey Tiki-Taka"] = ((pass + attSpeed) / 2 - 0.3, $"topla oynama {pass:0.0}, hücum hızı {attSpeed:0.0}"),
            ["Kanat Oyunu"] = ((wideCross + stAir) / 2 - 0.3, $"kanatların orta/çalım {wideCross:0.0}, forvetin hava/güç {stAir:0.0}"),
            ["Uzun Top"] = (stAir - 1.2 + weak / 2, $"forvetin hava/güç {stAir:0.0}"),
            ["Akıcı Kontra Atak"] = ((attSpeed + pass) / 2 - 0.6 + weak / 2, $"hücum hızı {attSpeed:0.0}, topla oynama {pass:0.0}"),
            ["Hızlı Kontra Atak"] = ((attSpeed + engine) / 2 - 0.6 + weak, $"hücum hızı {attSpeed:0.0}, koşu {engine:0.0}"),
            ["Catenaccio"] = ((defOrg + engine) / 2 - 1.2 + weak, $"savunma organizasyonu {defOrg:0.0}"),
            ["Kaleye Otobüs Çek"] = ((defOrg + engine) / 2 - 1.4 + weak * 1.2, $"savunma organizasyonu {defOrg:0.0}, koşu {engine:0.0}"),
        };
        var ranked = scores.OrderByDescending(x => x.Value.Score).ToList();
        string system = ranked[0].Key;
        var reasons = new List<string> { $"neden {system}: {ranked[0].Value.Why}", $"ardından: {string.Join(", ", ranked.Skip(1).Take(2).Select(x => x.Key))}" };
        var preset = Systems[system];
        var values = new List<Instruction> { new("Zihniyet", "Zihniyet", preset.GetValueOrDefault("Zihniyet", "Dengeli"), $"{system} stilinin zihniyeti") };
        foreach (var (section, name, neutral) in InstructionKeys)
            values.Add(new Instruction(section, name, Canon(name, preset.GetValueOrDefault(name, neutral)), preset.ContainsKey(name) ? system : "-"));
        return (system, reasons, values);
    }

    sealed record RoleItem(PhaseRole? Role, string Text)
    {
        public override string ToString() => Text;
    }

    static readonly HashSet<string> InsideWideRoles = ["InsideForward", "InsideWinger", "PlaymakingWinger"];
    static readonly HashSet<string> TrueWideRoles = ["Winger", "WideForward", "WideMidfielder"];

    static bool IsWideAttack(PlayerPosition p) => p is AML or AMR or ML or MR;

    /// <summary>Adjusts team instructions to the in-possession roles chosen in the line-ups. The build-up rules run before the
    /// target-forward rule, so a ball-playing back line is never paired with long kicks to a target man.</summary>
    static void ApplyRoles(List<Instruction> list, Squad mine, Dictionary<int, PhaseRole> myRoles, Squad? theirs, Dictionary<int, PhaseRole>? theirRoles)
    {
        string? Get(string name) => list.FirstOrDefault(x => x.Name == name)?.Value;
        void Set(string name, string value, string reason)
        {
            int i = list.FindIndex(x => x.Name == name);
            if (i >= 0) list[i] = list[i] with { Value = Canon(name, value), Reason = reason };
        }
        string? RoleOf(PlayerRecord p, Dictionary<int, PhaseRole>? roles) => p.Id is { } id && roles is not null && roles.TryGetValue(id, out var r) ? r.Id : null;
        var fig = Figures(mine, theirs);
        bool fastForwards = fig.ForwardPace >= 14;
        bool aerialThreat = fig.TheirStrikerAir is { } threat && threat - fig.CentreBackAir >= 2;
        var wide = mine.Eleven.Where(x => IsWideAttack(x.Position)).Select(x => RoleOf(x.Player, myRoles)).Where(x => x is not null).ToList();
        int inside = wide.Count(x => InsideWideRoles.Contains(x!)), outside = wide.Count(x => TrueWideRoles.Contains(x!));
        if (inside > 0 && inside >= outside)
        {
            const string why = "kanatların içe kat eden rollerde; genişliği bekler vermeli";
            if (Get("Hücum Genişliği") is "Geniş Alan" or "Çok Geniş Alan") Set("Hücum Genişliği", "Standart", why);
            if (Get("Orta Açış Şekli") is "Havadan Orta Yap") Set("Orta Açış Şekli", "Dengeli", why);
            if (Get("Sabır") is "Fazla Bekletmeden Orta Aç") Set("Sabır", "Standart", why);
            if (Get("Kalecinin Topu Oyuna Sokması") is "Kanatlar") Set("Kalecinin Topu Oyuna Sokması", "Dengeli", why);
            if (Get("Destek Koşuları") is "Dengeli") Set("Destek Koşuları", "Her İki Kanat", "kanat forvetler içe kat edince bekler bindirsin");
        }
        else if (outside > 0)
        {
            const string why = "kanatların çizgide oynayan rollerde";
            if (Get("Hücum Genişliği") is "Standart" or "Dar Alan") Set("Hücum Genişliği", "Geniş Alan", why);
        }
        List<(PlayerRecord Player, PlayerPosition Position, string? Role)> At(Squad sq, Dictionary<int, PhaseRole>? roles, Func<PlayerPosition, bool> f) =>
            sq.Eleven.Where(x => f(x.Position)).Select(x => (x.Player, x.Position, RoleOf(x.Player, roles))).ToList();

        // Stoper ve kaleci, then the midfield playmakers: they decide the build-up.
        var cbs = At(mine, myRoles, p => p == DC);
        var gk = At(mine, myRoles, p => p == GK).FirstOrDefault();
        bool ballPlayers = cbs.Any(x => x.Role is "BallPlayingCentreBack" or "AdvancedCentreBack") || gk.Role == "BallPlayingGoalkeeper";
        bool noNonsense = cbs.Count > 0 && cbs.All(x => x.Role is "NoNonsenseCentreBack") || gk.Role == "NoNonsenseGoalkeeper";
        if (ballPlayers)
        {
            if (Get("Oyun Kurulumu Stratejisi") is "Dengeli") Set("Oyun Kurulumu Stratejisi", "Presi Paslaşarak Kır", "stoper ya da kaleci topla oynayan rolde");
            if (Get("Kalecinin Topu Oyuna Sokması") is "Dengeli") Set("Kalecinin Topu Oyuna Sokması", "Stoperler", "Ayağı İyi Stoper / Kaleci geriden kursun");
        }
        else if (noNonsense)
        {
            if (Get("Oyun Kurulumu Stratejisi") is "Presi Paslaşarak Kır") Set("Oyun Kurulumu Stratejisi", "Presi Uzun Topla Kır", "stoper/kaleci risksiz rollerde, geriden kısa oyun riskli");
            if (Get("Kalecinin Topu Oyuna Sokması") is "Stoperler") Set("Kalecinin Topu Oyuna Sokması", "Dengeli", "stoperler risksiz rollerde");
        }
        var mids = At(mine, myRoles, p => LineOf(p) == Line.Midfield || p == AMC);
        int playmakers = mids.Count(x => x.Role is "DeepLyingPlaymaker" or "MidfieldPlaymaker" or "AdvancedPlaymaker" or "BoxToBoxPlaymaker" or "HalfBack");
        int runners = mids.Count(x => x.Role is "BoxToBoxMidfielder" or "ChannelMidfielder" or "AttackingMidfielder" or "SecondStriker" or "FreeRole");
        if (playmakers > 0)
        {
            if (Get("Oyun Kurulumu Stratejisi") is "Dengeli") Set("Oyun Kurulumu Stratejisi", "Presi Paslaşarak Kır", "orta sahada oyun kurucu rol var");
            if (Get("Pas Anlayışı") is "İleri Şişir") Set("Pas Anlayışı", "Dikine Uzun Paslı", "oyun kurucunu oyun dışı bırakma");
        }
        if (mids.Any(x => x.Role == "HalfBack") && Get("Kalecinin Topu Oyuna Sokması") is "Dengeli")
            Set("Kalecinin Topu Oyuna Sokması", "Stoperler", "Gizli Libero stoperlerin arasına düşüp üçlü kurar");
        if (runners >= 2 && Get("Sabır") is "Rakip Ceza Alanına Paslaşarak Gir")
            Set("Sabır", "Standart", "orta sahan ceza sahasına koşan rollerde; aşırı paslaşma koşuları boşa çıkarır");
        if (playmakers == 0 && runners >= 2 && fastForwards && Get("Hücum Geçişi") is "Standart")
            Set("Hücum Geçişi", "Kontratak", $"oyun kurucu yok, koşan orta sahalar ve hızlı forvetler ({fig.ForwardPace:0.0}) geçişte etkili");

        // Forvetler
        var strikers = mine.Eleven.Where(x => x.Position == ST).Select(x => (x.Player, Role: RoleOf(x.Player, myRoles))).ToList();
        if (strikers.FirstOrDefault(x => x.Role == "TargetForward") is { Player: not null } target)
        {
            if (Get("Kalecinin Topu Oyuna Sokması") is "Dengeli" && Get("Oyun Kurulumu Stratejisi") is not "Presi Paslaşarak Kır")
                Set("Kalecinin Topu Oyuna Sokması", "Pivot Santrafor", $"{target.Player.DisplayName} Pivot Santrafor rolünde");
            bool aerial = target.Player.Attribute(PlayerAttribute.Heading) >= 16 && target.Player.Attribute(PlayerAttribute.JumpingReach) >= 14 && target.Player.Attribute(PlayerAttribute.Strength) >= 13;
            if (aerial && Get("Orta Açış Şekli") is "Dengeli" or "Yerden Orta Yap" && inside < outside + 1)
                Set("Orta Açış Şekli", "Havadan Orta Yap", $"{target.Player.DisplayName} Pivot Santrafor rolünde ve havada güçlü");
        }
        if (strikers.Any(x => x.Role is "ChannelForward" or "Poacher") && Get("Pas Karşılama") is "Dengeli")
            Set("Pas Karşılama", "Koşu Yoluna Pas Yap", "forvetin derine koşan bir rolde");
        if (strikers.Any(x => x.Role is "FalseNine" or "DeepLyingForward") && Get("Pas Anlayışı") is "Dikine Uzun Paslı" or "İleri Şişir")
            Set("Pas Anlayışı", "Standart", "forvetin geriye gelip oyuna katılan bir rolde, uzun top ona uymaz");

        // Bekler
        var backs = At(mine, myRoles, p => IsFullBack(p));
        bool LeftSide(PlayerPosition p) => p is DL or WBL;
        var attackingBacks = backs.Where(x => x.Role is "WingBack" or "AdvancedWingBack" or "PlaymakingWingBack").ToList();
        var invertedBacks = backs.Where(x => x.Role is "InsideFullBack" or "InsideWingBack").ToList();
        if (attackingBacks.Count > 0 && invertedBacks.Count == 0)
        {
            bool left = attackingBacks.Any(x => LeftSide(x.Position)), right = attackingBacks.Any(x => !LeftSide(x.Position));
            string side = left && right ? "Her İki Kanat" : left ? "Sol" : "Sağ";
            if (Get("Destek Koşuları") is "Dengeli" or "Her İki Kanat" || side == "Her İki Kanat")
                Set("Destek Koşuları", side, "beklerin hücuma çıkan rollerde (Kanat Bek / Ofansif Bek)");
            if (outside > 0 && Get("Hücum Genişliği") is "Standart" or "Geniş Alan")
                Set("Hücum Genişliği", "Çok Geniş Alan", "hem kanatlar hem bekler çizgide oynuyor");
        }
        if (invertedBacks.Count > 0)
        {
            if (Get("Destek Koşuları") is "Her İki Kanat")
                Set("Destek Koşuları", invertedBacks.Count >= 2 ? "Dengeli" : invertedBacks.Any(x => LeftSide(x.Position)) ? "Sağ" : "Sol",
                    "beklerinden biri içeri kayan rolde (Stoperleşen Bek / İç Koridorda Oynayan Kanat Bek)");
            if (inside > 0 && Get("Hücum Genişliği") is "Dar Alan" or "Çok Dar Alan" or "Standart")
                Set("Hücum Genişliği", "Geniş Alan", "hem kanatlar hem bekler içe kayıyor; kenarda kimse kalmamasın diye geniş oyna ya da bir kanadı çizgi rolüne al");
        }

        if (theirs is null || theirRoles is null) return;
        var theirMids = At(theirs, theirRoles, p => LineOf(p) == Line.Midfield || p == AMC);
        var theirPlaymaker = theirMids.FirstOrDefault(x => x.Role is "DeepLyingPlaymaker" or "MidfieldPlaymaker" or "AdvancedPlaymaker" or "BoxToBoxPlaymaker" or "HalfBack");
        // A striker who beats our centre backs in the air comes first: forcing play wide would feed him crosses.
        if (theirPlaymaker.Player is not null && !aerialThreat && Get("Pres Odağı") is "Dengeli")
            Set("Pres Odağı", "Rakibi Kanatlardan Oynamaya Zorla", $"rakibin oyun kurucusu {theirPlaymaker.Player.DisplayName} merkezde; oyunu kanada it");
        var theirBacks = At(theirs, theirRoles, p => IsFullBack(p));
        if (fastForwards && theirBacks.Count(x => x.Role is "WingBack" or "AdvancedWingBack" or "PlaymakingWingBack") >= 2 && Get("Hücum Geçişi") is "Standart" or "Dağılımı Koru")
            Set("Hücum Geçişi", "Kontratak", $"rakip bekler hücuma çıkan rollerde, arkalarında boşluk kalır; forvetlerin hızlı ({fig.ForwardPace:0.0})");
        var theirWide = theirs.Eleven.Where(x => IsWideAttack(x.Position)).Select(x => RoleOf(x.Player, theirRoles)).Where(x => x is not null).ToList();
        int thInside = theirWide.Count(x => InsideWideRoles.Contains(x!)), thOutside = theirWide.Count(x => TrueWideRoles.Contains(x!));
        if (thInside > thOutside && !aerialThreat && Get("Pres Odağı") is "Dengeli")
            Set("Pres Odağı", "Rakibi Kanatlardan Oynamaya Zorla", "rakip kanatları içe kat eden rollerde, onları çizgiye it");
        if (thOutside > thInside && Get("Rakibe Orta Fırsatı") is "Dengeli")
            Set("Rakibe Orta Fırsatı", "Ortaları Engelle", "rakip kanatlar çizgide oynayıp orta yapan rollerde");
    }

    static List<string> SetPiecePlan(Squad mine, Squad theirs)
    {
        var plan = new List<string>();
        var ourAir = mine.Eleven.Where(x => x.Position != GK).Select(x => x.Player).OrderByDescending(AerialThreat).ToList();
        var theirAir = theirs.Eleven.Where(x => x.Position != GK).Select(x => x.Player).OrderByDescending(AerialThreat).ToList();
        if (ourAir.Count >= 3)
            plan.Add($"Hücum duran toplarında kaleye git: {string.Join(", ", ourAir.Take(3).Select(p => $"{p.DisplayName} (Kafa {p.Attribute(PlayerAttribute.Heading)}, {p.Height} cm)"))}.");
        var corner = mine.Eleven.Select(x => x.Player).Where(p => !ourAir.Take(3).Contains(p)).OrderByDescending(p => p.Attribute(PlayerAttribute.Corners)).FirstOrDefault();
        if (corner is not null) plan.Add($"Korner: {corner.DisplayName} (Korner {corner.Attribute(PlayerAttribute.Corners)}).");
        var freeKick = mine.Eleven.Select(x => x.Player).OrderByDescending(p => p.Attribute(PlayerAttribute.FreeKicks)).FirstOrDefault();
        if (freeKick is not null) plan.Add($"Serbest vuruş: {freeKick.DisplayName} (Serbest Vuruş {freeKick.Attribute(PlayerAttribute.FreeKicks)}).");
        var penalty = mine.Eleven.Select(x => x.Player).OrderByDescending(p => p.Attribute(PlayerAttribute.PenaltyTaking) + p.Attribute(PlayerAttribute.Composure) / 2.0).FirstOrDefault();
        if (penalty is not null) plan.Add($"Penaltı: {penalty.DisplayName} (Penaltı {penalty.Attribute(PlayerAttribute.PenaltyTaking)}, Soğukkanlılık {penalty.Attribute(PlayerAttribute.Composure)}).");
        var markers = ourAir.Where(p => mine.Eleven.Any(x => x.Player == p && LineOf(x.Position) != Line.Attack)).ToList();
        for (int i = 0; i < Math.Min(3, Math.Min(theirAir.Count, markers.Count)); i++)
            plan.Add($"Savunma duran toplarında {theirAir[i].DisplayName} (Kafa {theirAir[i].Attribute(PlayerAttribute.Heading)}, {theirAir[i].Height} cm) → {markers[i].DisplayName} tutsun.");
        var longThrow = theirs.Eleven.Select(x => x.Player).Where(p => p.Attribute(PlayerAttribute.LongThrows) >= 15).ToList();
        if (longThrow.Count > 0) plan.Add($"Dikkat: {string.Join(", ", longThrow.Select(p => p.DisplayName))} uzun taç atar; taçlar da duran top gibi savunulmalı.");
        return plan;
    }

    /// <summary>The best FM27 role for the player in a slot and phase, scored by the bundled role catalog (0-100).</summary>
    static (PhaseRole? Role, double Score) BestRoleAt(PlayerRecord p, PlayerPosition slot, PossessionPhase phase)
    {
        if (Catalog() is not { } catalog) return (null, 0);
        int familiarity = Math.Clamp(Familiarity(p, slot), 1, 20);
        PhaseRole? best = null;
        double bestScore = 0;
        foreach (var role in catalog.At(slot, phase))
        {
            double score = catalog.Score(p.RawAttributes, p.AttributeScale, slot, familiarity, role) ?? 0;
            if (score > bestScore) { bestScore = score; best = role; }
        }
        return (best, bestScore);
    }

    sealed record FormationPlan(Formation Formation, List<(SquadPlayer? Player, PlayerPosition Slot)> Eleven, double Score, double Fit, List<string> Reasons);

    /// <summary>
    /// Scores a formation for our squad: the average fit of the best eleven (roles in and out of possession, familiarity)
    /// plus a few points where the shape answers this opponent.
    /// </summary>
    FormationPlan ScoreFormation(List<SquadPlayer> squad, Formation formation, Squad theirs)
    {
        var eleven = AutoEleven(squad, formation);
        double fit = 0;
        int count = 0;
        for (int i = 0; i < eleven.Count; i++)
        {
            if (eleven[i] is not { } sp) { fit -= 30; count++; continue; }
            var inPos = BestRoleAt(sp.Player, formation.Slots[i], PossessionPhase.InPossession).Score;
            var outPos = BestRoleAt(sp.Player, formation.Slots[i], PossessionPhase.OutOfPossession).Score;
            fit += inPos * 0.6 + outPos * 0.4;
            count++;
        }
        fit = count == 0 ? 0 : fit / count;
        var reasons = new List<string>();
        double bonus = 0;
        int centreBacks = formation.Slots.Count(x => x == DC);
        int holding = formation.Slots.Count(x => x == DM);
        int midfield = formation.Slots.Count(x => LineOf(x) == Line.Midfield) + formation.Slots.Count(x => x == AMC);
        int strikers = formation.Slots.Count(x => x == ST);
        int wide = formation.Slots.Count(x => x is AML or AMR or ML or MR or WBL or WBR);
        var theirAtt = theirs.Eleven.Where(x => LineOf(x.Position) == Line.Attack).ToList();
        var theirMid = theirs.Eleven.Where(x => LineOf(x.Position) == Line.Midfield).ToList();
        var theirDef = theirs.Eleven.Where(x => LineOf(x.Position) == Line.Defence).ToList();
        int theirStrikers = theirs.Eleven.Count(x => x.Position == ST);
        int theirMidCount = theirMid.Count + theirs.Eleven.Count(x => x.Position == AMC);
        if (theirAtt.Count > 0 && Avg(theirAtt, PlayerAttribute.Pace, PlayerAttribute.Acceleration) >= 14 && centreBacks >= 3)
        { bonus += 2; reasons.Add("3 stoper hızlı rakip hücuma karşı güvence verir"); }
        if (theirStrikers >= 2 && centreBacks >= 3) { bonus += 1.5; reasons.Add("rakibin 2 forvetine karşı fazladan stoper"); }
        if (theirStrikers <= 1 && centreBacks >= 3) { bonus -= 1; }
        if (theirMid.Count > 0 && Avg(theirMid, PlayerAttribute.Passing, PlayerAttribute.Vision) >= 14 && holding >= 2)
        { bonus += 2; reasons.Add("iki ön libero rakibin oyun kurucularını keser"); }
        if (midfield >= theirMidCount + 1) { bonus += 1; reasons.Add("orta sahada sayısal üstünlük"); }
        else if (midfield + 1 <= theirMidCount) { bonus -= 1.5; reasons.Add("orta sahada sayıca az kalırsın"); }
        if (theirDef.Count > 0 && Avg(theirDef, PlayerAttribute.Pace, PlayerAttribute.Acceleration) <= 12 && (strikers >= 2 || wide >= 2))
        { bonus += 1.5; reasons.Add("yavaş savunmaya karşı derin koşu yapan forvet/kanatlar"); }
        var theirFull = theirDef.Where(x => IsFullBack(x.Position)).ToList();
        if (theirFull.Count > 0 && Avg(theirFull, PlayerAttribute.Marking, PlayerAttribute.Positioning, PlayerAttribute.Tackling) <= 11.5 && wide >= 2)
        { bonus += 1.5; reasons.Add("zayıf beklerin üstüne kanat oyuncuları"); }
        if (eleven.Count(x => x is not null && Familiarity(x.Player, formation.Slots[eleven.IndexOf(x)]) < 13) is var misfits && misfits > 0)
            reasons.Add($"{misfits} oyuncu alışık olmadığı mevkide");
        return new FormationPlan(formation, eleven.Select((x, i) => (x, formation.Slots[i])).ToList(), fit + bonus, fit, reasons);
    }

    /// <summary>Who to rest, who needs minutes and who replaces the tired starters.</summary>
    static (List<string> Mine, List<string> Theirs) Rotation(Squad mine, Squad theirs)
    {
        var lines = new List<string>();
        SquadPlayer? Info(Squad sq, PlayerRecord p) => sq.All.FirstOrDefault(x => x.Player.Id == p.Id);
        var inEleven = mine.Eleven.Select(x => x.Player.Id).ToHashSet();
        foreach (var (p, slot) in mine.Eleven)
        {
            if (Info(mine, p) is not { } sp) continue;
            var problems = new List<string>();
            if (sp.Condition is < TiredCondition) problems.Add($"kondisyon %{sp.Condition}");
            if (sp.Jaded is >= JadedLimit) problems.Add("sezon yorgunluğu var (dinlenmeye ihtiyacı)");
            if (sp.Sharpness is < LowSharpness) problems.Add($"maç formu %{sp.Sharpness}");
            if (sp.Morale is <= LowMorale) problems.Add($"morali düşük ({sp.Morale}/20)");
            if (problems.Count == 0) continue;
            var sub = mine.All.Where(x => x.Injury is null && !x.Tired && !inEleven.Contains(x.Player.Id) && Familiarity(x.Player, slot) >= 13)
                .OrderByDescending(x => SlotScore(x.Player, slot)).FirstOrDefault();
            bool rest = sp.Tired;
            string advice = rest
                ? sub is null ? "yerine uygun dinç oyuncu yok, oynatırsan erken değiştir" : $"dinlendir, yerine {sub.Player.DisplayName} (CA {sub.Player.CurrentAbility}, kond. %{sub.Condition?.ToString() ?? "?"})"
                : "oynayabilir; formu ve morali için maç iyi gelir";
            lines.Add($"{PositionTr(slot)}: {p.DisplayName} · {string.Join(", ", problems)} → {advice}");
        }
        var needMinutes = mine.All.Where(x => x.Injury is null && !inEleven.Contains(x.Player.Id) && x.Sharpness is < LowSharpness && x.Condition is >= 95)
            .OrderByDescending(x => x.Player.CurrentAbility).Take(6).ToList();
        if (needMinutes.Count > 0)
            lines.Add("Maça ihtiyacı olanlar (yedekten sok ya da kupa maçında oynat): " +
                      string.Join(", ", needMinutes.Select(x => $"{x.Player.DisplayName} (form %{x.Sharpness})")));
        var lowMorale = mine.All.Where(x => x.Morale is <= LowMorale && !inEleven.Contains(x.Player.Id)).Select(x => $"{x.Player.DisplayName} ({x.Morale}/20)").ToList();
        if (lowMorale.Count > 0) lines.Add("Morali düşük yedekler (birebir konuşma iyi gelebilir): " + string.Join(", ", lowMorale));
        if (lines.Count == 0) lines.Add("İlk 11'de yorgun, formsuz ya da morali düşük oyuncu yok.");

        var theirLines = new List<string>();
        foreach (var (p, slot) in theirs.Eleven)
            if (Info(theirs, p) is { Tired: true } sp)
                theirLines.Add($"{PositionTr(slot)}: {p.DisplayName} yorgun (kond. %{sp.Condition?.ToString() ?? "?"}) · oynamayabilir ya da erken düşer; o bölgeye yüklen");
        var theirOut = theirs.All.Where(x => x.Injury is null && x.Tired && theirs.Eleven.All(e => e.Player.Id != x.Player.Id))
            .OrderByDescending(x => x.Player.CurrentAbility).Take(3).Select(x => x.Player.DisplayName).ToList();
        if (theirOut.Count > 0) theirLines.Add("Rakibin yorgun olduğu için ilk 11'e alınmayan önemli oyuncuları: " + string.Join(", ", theirOut));
        return (lines, theirLines);
    }

    void ShowAssistant()
    {
        if (backend.Data is not { } data) { FocusSay("Önce Load Game ile kariyeri yükle."); return; }
        EnsureMovesReader();
        var clubs = data.Players.Where(p => p.Club is { Address: not 0 }).GroupBy(p => p.Club!.Address)
            .Select(g => new ClubChoice(g.Key, g.First().ClubName, g.Count())).OrderBy(c => c.Name, StringComparer.CurrentCulture).ToList();

        var mine = new ComboBox { ItemsSource = clubs, HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 420 };
        mine.SelectedIndex = MyClubAddress() is { } m ? clubs.FindIndex(c => c.Address == m) : -1;
        var search = new TextBox { Watermark = "Rakip kulübü ara (en az 2 harf)" };
        var found = new ListBox { Height = 200, Background = Brushes.Transparent };
        var foundClubs = new List<ClubChoice>();
        string filtered = "";
        var recent = new WrapPanel();
        var myFormation = new ComboBox { ItemsSource = Formations, SelectedIndex = 0, Width = 110 };
        var theirFormation = new ComboBox { ItemsSource = Formations, SelectedIndex = 0, Width = 110 };
        bool pickingFormation = false;
        var note = new TextBox { Watermark = "Notların (rakip raporundan…)", AcceptsReturn = true, Height = 70, TextWrapping = TextWrapping.Wrap };

        var lineups = new Grid { RowDefinitions = new RowDefinitions("Auto,14,Auto") };
        var myBoxes = new List<ComboBox>();
        var theirBoxes = new List<ComboBox>();
        var myRoleBoxes = new List<ComboBox>();
        var theirRoleBoxes = new List<ComboBox>();
        var mySlots = new List<PlayerPosition>();
        var theirSlots = new List<PlayerPosition>();
        var report = new StackPanel { Spacing = 0 };
        var reportText = new StringBuilder();
        ClubChoice? opponent = null;
        Window? window = null;

        void FillRecent()
        {
            recent.Children.Clear();
            foreach (var name in Store().RecentOpponents.Take(8))
            {
                var club = clubs.FirstOrDefault(c => c.Name == name);
                if (club is null) continue;
                var b = new Button { Content = name, Margin = new Thickness(0, 0, 6, 6), FontSize = 12 };
                b.Click += (_, _) => PickOpponent(club);
                recent.Children.Add(b);
            }
        }

        StackPanel Lineup(string title, ClubChoice club, Formation formation, List<ComboBox> boxes, List<PlayerPosition> slots, List<ComboBox> roleBoxes,
            string? saveKey = null, bool freshPlayers = false)
        {
            var squad = ReadClubPlayers(club.Address);
            if (saveKey is null && club.Address != MyClubAddress()) AddGameElevenPlayers(squad);
            // My eleven as it stands in the game, when the plugin has read it and it fits this formation.
            var gameOwn = club.Address == MyClubAddress() && !freshPlayers ? GameOwnEleven(squad) : null;
            if (gameOwn is not null && !gameOwn.Select(x => x.Position).OrderBy(x => x).SequenceEqual(formation.Slots.OrderBy(x => x))) gameOwn = null;
            var auto = saveKey is null && club.Address != MyClubAddress() && GameOppositionEleven(squad) is { } onScreen
                ? AutoEleven(squad, formation, onScreen, GameElevenPositions(squad))
                : AutoEleven(squad, formation);
            boxes.Clear(); slots.Clear(); roleBoxes.Clear();

            // My saved eleven for this formation: positions and roles always, players unless asked for a fresh suggestion.
            var saved = new List<(int? Id, PlayerPosition? Position, string? Role)>();
            if (saveKey is not null && Store().MyLineups.TryGetValue(saveKey, out var raw) && raw.Count == formation.Slots.Length)
                foreach (var entry in raw)
                {
                    var parts = entry.Split('|');
                    int? id = parts.Length > 0 && int.TryParse(parts[0], out int pid) ? pid : null;
                    PlayerPosition? position = parts.Length > 1 && int.TryParse(parts[1], out int pos) && Enum.IsDefined(typeof(PlayerPosition), pos) ? (PlayerPosition)pos : null;
                    saved.Add((id, position, parts.Length > 2 && parts[2].Length > 0 ? parts[2] : null));
                }
            var picks = new SquadPlayer?[formation.Slots.Length];
            if (gameOwn is not null)
            {
                // Slot by slot, the game's player for that position, with his role from the game.
                saved.Clear();
                var left = gameOwn.ToList();
                for (int i = 0; i < picks.Length; i++)
                {
                    int k = left.FindIndex(x => x.Position == formation.Slots[i]);
                    if (k < 0) continue;
                    picks[i] = left[k].Player;
                    saved.Add((left[k].Player.Player.Id, left[k].Position, left[k].Role));
                    left.RemoveAt(k);
                }
                if (saved.Count != picks.Length) { saved.Clear(); gameOwn = null; }
            }
            if (gameOwn is not null) { }
            else if (saved.Count > 0)
            {
                var used = new HashSet<int>();
                if (!freshPlayers)
                    for (int i = 0; i < picks.Length; i++)
                    {
                        var keep = squad.FirstOrDefault(x => x.Player.Id == saved[i].Id && x.Injury is null && !(skipTiredInAuto && x.Tired));
                        if (keep is not null && used.Add(keep.Player.Id!.Value)) picks[i] = keep;
                    }
                for (int i = 0; i < picks.Length; i++)
                {
                    if (picks[i] is not null) continue;
                    var at = saved[i].Position ?? formation.Slots[i];
                    var options = squad.Where(x => x.Injury is null && !used.Contains(x.Player.Id!.Value) && (at == GK) == (BestPosition(x.Player) == GK)).ToList();
                    var rested = skipTiredInAuto ? options.Where(x => !x.Tired).ToList() : options;
                    var pick = (rested.Count > 0 ? rested : options).OrderByDescending(x => SlotScore(x.Player, at)).FirstOrDefault();
                    if (pick is not null) { used.Add(pick.Player.Id!.Value); picks[i] = pick; }
                }
            }
            else
                for (int i = 0; i < picks.Length; i++) picks[i] = auto[i];

            var panel = new StackPanel { Spacing = 4 };
            panel.Children.Add(DevText(title, 14, UiKit.TextPrimary, true));
            for (int i = 0; i < formation.Slots.Length; i++)
            {
                var slot = saved.Count > 0 && saved[i].Position is { } sp ? sp : formation.Slots[i];
                var box = new ComboBox { ItemsSource = squad, SelectedItem = picks[i], Width = 300, MaxDropDownHeight = 420, FontSize = 12 };
                boxes.Add(box); slots.Add(slot);
                var positionBox = new ComboBox
                {
                    ItemsSource = Enum.GetValues<PlayerPosition>().Select(PositionTr).ToList(),
                    SelectedIndex = (int)slot, Width = 150, FontSize = 12, MaxDropDownHeight = 420,
                };
                ToolTip.SetTip(positionBox, "Bu oyuncunun oynadığı mevki; dizilişi elle düzeltmek için değiştir.");
                int index = i;
                var roleBox = new ComboBox { Width = 210, FontSize = 12, MaxDropDownHeight = 420 };
                ToolTip.SetTip(roleBox, "Topa sahipken rolü; otomatik = bu oyuncuya en uygun rol. Seçimin bu diziliş için hatırlanır.");
                roleBoxes.Add(roleBox);
                string? wanted = saved.Count > 0 ? saved[i].Role : null;
                void FillRoles()
                {
                    // Keep the slot's role when the player changes: the role belongs to the tactic, not to the player.
                    var keepRole = (roleBox.SelectedItem as RoleItem)?.Role?.Id ?? wanted;
                    wanted = null;
                    var p = (box.SelectedItem as SquadPlayer)?.Player;
                    var at = slots[index];
                    var items = new List<RoleItem> { new(null, "Rol: otomatik") };
                    if (Catalog() is { } cat)
                        foreach (var r in cat.At(at, PossessionPhase.InPossession))
                        {
                            double score = p is null ? 0 : cat.Score(p.RawAttributes, p.AttributeScale, at, Math.Clamp(Familiarity(p, at), 1, 20), r) ?? 0;
                            items.Add(new RoleItem(r, $"{RoleNameTr(r.Id)} {score:0}"));
                        }
                    roleBox.ItemsSource = items;
                    roleBox.SelectedIndex = Math.Max(0, items.FindIndex(x => x.Role?.Id == keepRole && keepRole is not null));
                }
                FillRoles();
                box.SelectionChanged += (_, _) => FillRoles();
                positionBox.SelectionChanged += (_, _) =>
                {
                    if (positionBox.SelectedIndex >= 0) slots[index] = (PlayerPosition)positionBox.SelectedIndex;
                    FillRoles();
                };
                panel.Children.Add(FocusRow(positionBox, box, roleBox));
            }
            return panel;
        }

        void SaveMyLineup()
        {
            if (myFormation.SelectedItem is not Formation f || myBoxes.Count != f.Slots.Length) return;
            Store().MyLineups[f.Name] = myBoxes.Select((box, i) =>
                $"{(box.SelectedItem as SquadPlayer)?.Player.Id}|{(int)mySlots[i]}|{(myRoleBoxes[i].SelectedItem as RoleItem)?.Role?.Id}").ToList();
            SaveFocus();
        }

        void LoadLineups(bool freshPlayers = false)
        {
            lineups.Children.Clear();
            if (mine.SelectedItem is not ClubChoice myClub || opponent is null) return;
            // My formation is the game's when the plugin has read my eleven from the Team Structure screen.
            if (!pickingFormation && !freshPlayers && myClub.Address == MyClubAddress() && GameOwnEleven(ReadClubPlayers(myClub.Address)) is { } own)
            {
                var shape = own.Select(x => x.Position).OrderBy(x => x).ToList();
                var match = Formations.FirstOrDefault(f => f.Slots.OrderBy(x => x).SequenceEqual(shape));
                if (match is not null && !ReferenceEquals(match, myFormation.SelectedItem))
                {
                    pickingFormation = true;
                    myFormation.SelectedItem = match;
                    pickingFormation = false;
                }
            }
            var formation = (Formation)myFormation.SelectedItem!;
            string? key = myClub.Address == MyClubAddress() ? formation.Name : null;
            var left = Lineup($"{myClub.Name} ({formation})", myClub, formation, myBoxes, mySlots, myRoleBoxes, key, freshPlayers);
            // When the game's predicted eleven is known, the opponent's formation is the one that eleven fits best.
            var opponentSquad = ReadClubPlayers(opponent.Address);
            AddGameElevenPlayers(opponentSquad);
            if (!pickingFormation && GameOppositionEleven(opponentSquad) is { } gameEleven)
            {
                var pool = opponentSquad.Where(x => gameEleven.Contains(x.Player.Id!.Value)).ToList();
                // Ties (a central midfielder fits a holding slot almost as well) go to the formation where more players
                // stand in their own best position.
                var gamePositions = GameElevenPositions(opponentSquad);
                var best = Formations.OrderByDescending(f =>
                {
                    var (score, picks) = AssignEleven(pool, f, gamePositions);
                    return score + 3 * Enumerable.Range(0, picks.Length).Count(i => picks[i] is { } sp && BestPosition(sp.Player) == f.Slots[i]);
                }).First();
                if (!ReferenceEquals(best, theirFormation.SelectedItem))
                {
                    pickingFormation = true;
                    theirFormation.SelectedItem = best;
                    pickingFormation = false;
                }
            }
            var right = Lineup($"{opponent.Name} ({theirFormation.SelectedItem})", opponent, (Formation)theirFormation.SelectedItem!, theirBoxes, theirSlots, theirRoleBoxes);
            Grid.SetRow(right, 2);
            lineups.Children.Add(left);
            lineups.Children.Add(right);
        }

        Squad SquadFrom(List<ComboBox> boxes, List<PlayerPosition> slots)
        {
            var eleven = new List<(PlayerRecord Player, PlayerPosition Position)>();
            var all = boxes.FirstOrDefault()?.ItemsSource as List<SquadPlayer> ?? [];
            for (int i = 0; i < boxes.Count; i++)
                if (boxes[i].SelectedItem is SquadPlayer sp && eleven.All(x => x.Player.Id != sp.Player.Id)) eleven.Add((sp.Player, slots[i]));
            return new Squad(eleven, all);
        }

        // Player ID to the in-possession role: the one picked, or the best one for that slot.
        Dictionary<int, PhaseRole> RolesFrom(List<ComboBox> boxes, List<ComboBox> roleBoxes, List<PlayerPosition> slots)
        {
            var roles = new Dictionary<int, PhaseRole>();
            for (int i = 0; i < boxes.Count; i++)
            {
                if (boxes[i].SelectedItem is not SquadPlayer sp || sp.Player.Id is not { } id) continue;
                var picked = i < roleBoxes.Count ? (roleBoxes[i].SelectedItem as RoleItem)?.Role : null;
                var role = picked ?? BestRoleAt(sp.Player, slots[i], PossessionPhase.InPossession).Role;
                if (role is not null) roles[id] = role;
            }
            return roles;
        }

        Control Bullets(IEnumerable<string> items, IBrush color, string heading)
        {
            reportText.AppendLine().AppendLine(heading.ToUpperInvariant());
            var panel = new StackPanel { Spacing = 4 };
            foreach (var item in items)
            {
                panel.Children.Add(DevText("• " + item, 13, color));
                reportText.AppendLine("- " + item);
            }
            return panel;
        }

        void AddCard(string title, IEnumerable<string> items, IBrush color, string empty)
        {
            var list = items.ToList();
            report.Children.Add(DevCard(title, list.Count == 0 ? Bullets([empty], UiKit.TextMuted, title) : Bullets(list, color, title)));
        }

        void Analyze()
        {
            if (mine.SelectedItem is not ClubChoice myClub || opponent is null) { FocusSay("Kulübünü ve rakibi seç."); return; }
            if (myBoxes.Count == 0 || theirBoxes.Count == 0) LoadLineups();
            var my = SquadFrom(myBoxes, mySlots);
            var their = SquadFrom(theirBoxes, theirSlots);
            var myRoles = RolesFrom(myBoxes, myRoleBoxes, mySlots);
            if (myClub.Address == MyClubAddress()) SaveMyLineup();
            var theirRoles = RolesFrom(theirBoxes, theirRoleBoxes, theirSlots);
            if (my.Eleven.Count < 7 || their.Eleven.Count < 7) { FocusSay("İlk 11'lerde en az 7 oyuncu seçili olmalı."); return; }
            var (weak, strong) = TeamReport(their);
            var (myWeak, _) = TeamReport(my);

            report.Children.Clear();
            reportText.Clear();
            reportText.AppendLine($"{myClub.Name} – {opponent.Name}");
            report.Children.Add(DevText($"{myClub.Name}  –  {opponent.Name}", 22, UiKit.TextPrimary, true));

            var roles = their.Eleven.Where(x => x.Position != GK)
                .Select(x => $"{PositionTr(x.Position)}: {x.Player.DisplayName} · CA {x.Player.CurrentAbility} · {BestRoleName(x.Player, x.Position)}").ToList();
            AddCard("Rakip ilk 11 ve en uygun rolleri", roles, UiKit.TextSecondary, "-");
            AddCard("Rakibin zaafları ve nasıl kullanılır", weak, DevGreen, "Belirgin bir zaaf bulunamadı.");
            AddCard("Rakibin güçlü yanları ve önlemler", strong, DevAmber, "Öne çıkan bir güçlü yan yok.");
            // ---------- Ana taktik ----------
            var squadMine = ReadClubPlayers(myClub.Address);
            var noOpponent = new Squad([], []);
            var bestShape = Formations.Select(f => ScoreFormation(squadMine, f, noOpponent)).OrderByDescending(x => x.Fit).First();
            var myShape = (Formation)myFormation.SelectedItem!;
            var userEleven = my.Eleven.Select(x => ((SquadPlayer?)new SquadPlayer(x.Player, null), x.Position)).ToList();
            double userFit = my.Eleven.Count == 0 ? 0 : my.Eleven.Average(x =>
            {
                double inScore = x.Player.Id is { } id && myRoles.TryGetValue(id, out var r) && Catalog() is { } cat
                    ? cat.Score(x.Player.RawAttributes, x.Player.AttributeScale, x.Position, Math.Clamp(Familiarity(x.Player, x.Position), 1, 20), r) ?? 0
                    : BestRoleAt(x.Player, x.Position, PossessionPhase.InPossession).Score;
                return inScore * 0.6 + BestRoleAt(x.Player, x.Position, PossessionPhase.OutOfPossession).Score * 0.4;
            });
            var mainPlan = new FormationPlan(myShape, userEleven, userFit, userFit, []);
            var (system, systemReasons, mainValues) = MainTactic(my);
            ApplyRoles(mainValues, my, myRoles, null, null);
            int pressingRoles = PressingRolesInGame();
            var mainWarnings = new List<string>();
            HarmonizeList(mainValues, AnchorsOf(mainValues), Figures(my, null, pressingRoles), mainWarnings);

            Control RolesTable(FormationPlan plan)
            {
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("150,230,*,*"), Margin = new Thickness(0, 6, 0, 0) };
                int row = 0;
                void Cell(string text, int column, IBrush color, bool bold = false)
                {
                    var t = DevText(text, 12.5, color, bold);
                    t.Margin = new Thickness(0, 2, 8, 2);
                    Grid.SetRow(t, row); Grid.SetColumn(t, column);
                    grid.Children.Add(t);
                }
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                Cell("Mevki", 0, DevPurple, true); Cell("Oyuncu", 1, DevPurple, true); Cell("Topa sahipken rolü", 2, DevPurple, true); Cell("Top rakipteyken rolü", 3, DevPurple, true);
                foreach (var (sp, slot) in plan.Eleven)
                {
                    row++;
                    grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                    if (sp is null) { Cell(PositionTr(slot), 0, UiKit.TextMuted); Cell("uygun oyuncu yok", 1, UiKit.TextMuted); continue; }
                    var (inRole, inScore) = BestRoleAt(sp.Player, slot, PossessionPhase.InPossession);
                    if (ReferenceEquals(plan, mainPlan) && sp.Player.Id is { } pid && myRoles.TryGetValue(pid, out var chosen) && Catalog() is { } catalog)
                    {
                        inRole = chosen;
                        inScore = catalog.Score(sp.Player.RawAttributes, sp.Player.AttributeScale, slot, Math.Clamp(Familiarity(sp.Player, slot), 1, 20), chosen) ?? 0;
                    }
                    var (outRole, outScore) = BestRoleAt(sp.Player, slot, PossessionPhase.OutOfPossession);
                    string inText = inRole is null ? "-" : $"{RoleNameTr(inRole.Id)} ({inScore:0})";
                    string outText = outRole is null ? "-" : $"{RoleNameTr(outRole.Id)} ({outScore:0})";
                    Cell(PositionTr(slot), 0, UiKit.TextMuted);
                    Cell($"{sp.Player.DisplayName} · {sp.Player.CurrentAbility}", 1, UiKit.TextPrimary);
                    Cell(inText, 2, UiKit.TextSecondary);
                    Cell(outText, 3, UiKit.TextSecondary);
                    reportText.AppendLine($"- {PositionTr(slot)}: {sp.Player.DisplayName} | topa sahipken {inText} | top rakipteyken {outText}");
                }
                return grid;
            }

            var main = new StackPanel { Spacing = 6 };
            reportText.AppendLine().AppendLine("ANA TAKTİK (SEZON BOYU)");
            string mentality = mainValues[0].Value;
            main.Children.Add(DevText($"Oyun sistemi: {system}  ·  Zihniyet: {mentality}  ·  Diziliş: {mainPlan.Formation.Name} (uyum {mainPlan.Fit:0.0}/100)", 15, DevGreen, true));
            reportText.AppendLine($"Oyun sistemi: {system} · Zihniyet: {mentality} · Diziliş: {mainPlan.Formation.Name}");
            foreach (var r in systemReasons) { main.Children.Add(DevText(r, 12.5, UiKit.TextMuted)); reportText.AppendLine(r); }
            main.Children.Add(DevText("Senin seçtiğin 11, diziliş ve rollerle hesaplandı. Bu bir öneri: sen oyunda kendi taktiğin yapmadıkça maç önerileri oyundaki taktiğine göre verilir.", 12.5, UiKit.TextMuted));
            foreach (var w in mainWarnings) { main.Children.Add(DevText("Uyarı: " + w, 12.5, DevAmber)); reportText.AppendLine("Uyarı: " + w); }
            if (bestShape.Formation != myShape && bestShape.Fit >= userFit + 2)
            {
                string tip = $"Not: kadrona en uygun diziliş {bestShape.Formation.Name} görünüyor (uyum {bestShape.Fit:0.0}, seçtiğin {userFit:0.0}).";
                main.Children.Add(DevText(tip, 12.5, DevAmber));
                reportText.AppendLine(tip);
            }
            main.Children.Add(DevText($"Oyunda: Oyun Sistemi listesinden '{system}' seç, zihniyeti '{mentality}' yap, sonra aşağıdaki değerleri kontrol et (oyunun hazır ayarı küçük farklar gösterebilir).", 12.5, UiKit.TextSecondary));
            main.Children.Add(RolesTable(mainPlan));
            foreach (var section in new[] { "Topa Sahipken", "Top Rakipteyken" })
            {
                var changed = mainValues.Where(v => v.Section == section && v.Value != NeutralOf(v.Name)).ToList();
                main.Children.Add(DevText($"Takım Talimatları · {section} (yazılmayanlar Standart/Dengeli)", 14, DevPurple, true));
                reportText.AppendLine($"{section}:");
                foreach (var v in changed) reportText.AppendLine($"- {v.Name}: {v.Value}");
                if (changed.Count == 0) main.Children.Add(DevText("Hepsi oyunun varsayılan değerinde.", 12.5, UiKit.TextMuted));
                else main.Children.Add(InstructionTable(new[] { new[] { "Talimat", "Değer" } }.Concat(changed.Select(v => new[] { v.Name, v.Value })), "260,*"));
            }
            main.Children.Add(FocusButton("Ana taktiğin talimatlarını oyuna uygula", () => ApplyInstructions(mainValues, "Ana taktik")));
            if (PickPreset(system, mainPlan.Formation.Name) is { } mainPreset)
                main.Children.Add(FocusButton($"Dizilişi ve talimatları oyuna kur ({mainPreset.Style}: {mainPreset.Name})",
                    () => ApplyInstructions(mainValues, "Ana taktik", mainPreset)));
            if (bestShape.Formation != myShape)
                main.Children.Add(FocusButton($"{bestShape.Formation.Name} dizilişini dene", () =>
                {
                    myFormation.SelectedItem = bestShape.Formation;
                    LoadLineups();
                    FocusSay($"İlk 11 {bestShape.Formation.Name} dizilişine göre yeniden kuruldu. Tekrar Analiz et.");
                }));
            report.Children.Add(DevCard("Ana taktik (sezon boyu)", main));

            // ---------- Bu maça özel ----------
            var plans = Formations.Select(f => ScoreFormation(squadMine, f, their)).OrderByDescending(x => x.Score).ToList();
            var bestPlan = plans[0];
            var matchCard = new StackPanel { Spacing = 6 };
            reportText.AppendLine().AppendLine($"BU MAÇA ÖZEL ({opponent.Name})");
            var mainForMatch = plans.First(x => x.Formation == mainPlan.Formation);
            // A new shape for one match costs Tactical Understanding (Sports Interactive), so it must win clearly.
            if (bestPlan.Formation == mainPlan.Formation || bestPlan.Score < mainForMatch.Score + 5)
            {
                string why = mainForMatch.Reasons.Count > 0 ? "  ·  " + string.Join(", ", mainForMatch.Reasons) : "";
                matchCard.Children.Add(DevText($"Diziliş: ana diziliş ({mainPlan.Formation.Name}) bu rakibe de uygun{why}", 14, DevGreen, true));
                reportText.AppendLine($"Diziliş: ana diziliş {mainPlan.Formation.Name} kalsın");
            }
            else
            {
                matchCard.Children.Add(DevText($"Diziliş: {mainPlan.Formation.Name} yerine {bestPlan.Formation.Name}  ·  {string.Join(", ", bestPlan.Reasons)}", 14, DevAmber, true));
                reportText.AppendLine($"Diziliş: {mainPlan.Formation.Name} yerine {bestPlan.Formation.Name} ({string.Join(", ", bestPlan.Reasons)})");
                matchCard.Children.Add(RolesTable(bestPlan));
                matchCard.Children.Add(FocusButton($"{bestPlan.Formation.Name} dizilişini ilk 11'e uygula", () =>
                {
                    myFormation.SelectedItem = bestPlan.Formation;
                    LoadLineups();
                    FocusSay($"İlk 11 {bestPlan.Formation.Name} dizilişine göre yeniden kuruldu. Tekrar Analiz et.");
                }));
            }
            var tacticBridge = Fm27Editor.Core.Training.TrainingBridge.For(backend.Session.Game);
            var (tacticReadAt, userTactic) = tacticBridge is { HasPlugin: true } ? tacticBridge.ReadTactic() : (null, new Dictionary<string, string>());
            TeamInstructions(my, their, null, out var chosenAnchors);
            const string whereAdvice = "Talimatlar: bu maç için öneriler oyundaki taktiğine göre aşağıdaki 'Senin taktiğin' kartında. Ana taktik yalnızca öneri.";
            matchCard.Children.Add(DevText(whereAdvice, 12.5, UiKit.TextMuted));
            report.Children.Add(DevCard($"Bu maça özel ({opponent.Name})", matchCard));

            // ---------- Senin taktiğin (oyundaki) ----------
            var figures = Figures(my, their, pressingRoles);
            report.Children.Add(DevCard($"Senin taktiğin (oyundaki) · {opponent.Name} maçına göre",
                OwnTacticCard(my, their, myRoles, theirRoles, userTactic, tacticReadAt, chosenAnchors, figures, reportText)));

            // ---------- Kadro derinliği ----------
            var depth = new List<string>();
            double BenchCa(Squad sq) => sq.All.Where(x => x.Injury is null && sq.Eleven.All(e => e.Player.Id != x.Player.Id))
                .Select(x => (double)x.Player.CurrentAbility).OrderByDescending(x => x).Take(7).DefaultIfEmpty(0).Average();
            double benchMine = BenchCa(my), benchTheirs = BenchCa(their);
            depth.Add($"Yedeklerin ortalama CA'sı (en iyi 7): biz {benchMine:0} - rakip {benchTheirs:0}.");
            depth.Add(benchMine >= benchTheirs + 5 ? "Yedeklerin daha güçlü: 60. dakikadan sonra taze oyuncularla baskıyı artır, değişikliklerle farkı aç."
                : benchTheirs >= benchMine + 5 ? "Rakibin yedekleri daha güçlü: maçı erken koparmaya çalış, son dakikalarda dikkatli ol."
                : "Yedek kalitesi yakın.");
            var theirInjured = their.All.Where(x => x.Injury is not null).Select(x => $"{x.Player.DisplayName} ({x.Injury})").ToList();
            if (theirInjured.Count > 0) depth.Add($"Rakibin sakatları: {string.Join(", ", theirInjured)}.");
            AddCard("Kadro derinliği", depth, UiKit.TextSecondary, "-");

            var matchups = Matchups(my, their);
            var matchPanel = new StackPanel { Spacing = 4 };
            reportText.AppendLine().AppendLine("EŞLEŞMELER");
            foreach (var (text, verdict) in matchups)
            {
                matchPanel.Children.Add(DevText("• " + text, 13, verdict > 0 ? DevGreen : verdict < 0 ? UiKit.Brush("#EF4444") : UiKit.TextSecondary));
                reportText.AppendLine("- " + text);
            }
            report.Children.Add(DevCard("Eşleşmeler (bizim oyuncu – karşısındaki rakip)", matchups.Count == 0 ? DevText("-", 13) : matchPanel));

            var (rotMine, rotTheirs) = Rotation(my, their);
            AddCard("Rotasyon ve kondisyon", rotMine, UiKit.TextPrimary, "-");
            if (rotTheirs.Count > 0) AddCard("Rakibin yorgun oyuncuları", rotTheirs, DevGreen, "-");
            AddCard("Kadro önerisi", SquadAdvice(my, their), UiKit.TextPrimary, "-");
            AddCard("Duran top planı", SetPiecePlan(my, their), UiKit.TextSecondary, "-");

            var theirRoleIds = theirRoles.ToDictionary(kv => kv.Key, kv => kv.Value.Id);
            string ourLoe = userTactic.TryGetValue("Baskı Hattı", out var loeValue) ? Canon("Baskı Hattı", loeValue) : chosenAnchors.Loe;
            var tips = PlayerTips(their, my, ourLoe, theirRoleIds);
            var tipPanel = new StackPanel { Spacing = 8 };
            reportText.AppendLine().AppendLine("RAKİP OYUNCU TALİMATLARI");
            foreach (var (p, position, list) in tips)
            {
                tipPanel.Children.Add(DevText($"{p.DisplayName}  ·  {PositionTr(position)}  ·  CA {p.CurrentAbility}", 13.5, UiKit.TextPrimary, true));
                reportText.AppendLine($"{p.DisplayName} ({PositionTr(position)})");
                var inner = new StackPanel { Spacing = 3 };
                foreach (var t in list) { inner.Children.Add(DevText("• " + t, 13, UiKit.TextSecondary)); reportText.AppendLine("  - " + t); }
                tipPanel.Children.Add(inner);
            }
            if (tips.Count > 0)
                tipPanel.Children.Add(FocusButton("Rakip talimatlarını oyuna uygula", () => ApplyOpposition(tips, their, s => PlayerTips(s, my, ourLoe, theirRoleIds))));
            report.Children.Add(DevCard($"Rakip oyuncu talimatları (en tehlikeli {MaxOppositionPlayers} oyuncu, en fazla {MaxTipsPerPlayer} talimat; baskı hattın: {ourLoe})", tips.Count == 0 ? DevText("Özel talimat gerektiren oyuncu yok.", 13) : tipPanel));
            AddCard("Karşılaştırma (biz – rakip)", CompareSquads(my, their), UiKit.TextSecondary, "-");
            if (myWeak.Count > 0) AddCard("Kendi takımının zaafları (rakip bunları kullanabilir)", myWeak, UiKit.TextMuted, "-");
            if (!string.IsNullOrWhiteSpace(note.Text)) AddCard("Notların", [note.Text!], UiKit.TextSecondary, "-");

            var recentList = Store().RecentOpponents;
            recentList.Remove(opponent.Name);
            recentList.Insert(0, opponent.Name);
            if (recentList.Count > 12) recentList.RemoveRange(12, recentList.Count - 12);
            SaveFocus();
            FillRecent();
            FocusSay($"Asistan: {opponent.Name} analizi hazır.");
        }

        // The list is filled right away when a club is picked for the user: the box raises TextChanged later, and a
        // selection made before the list is refilled is lost (the next opponent showed in the box but was not chosen).
        void ShowMatches(string text)
        {
            if (text == filtered) return;
            filtered = text;
            foundClubs = text.Length < 2 ? new List<ClubChoice>() : clubs.Where(c => c.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)).Take(40).ToList();
            found.ItemsSource = foundClubs;
        }
        void PickOpponent(ClubChoice club)
        {
            search.Text = club.Name;
            ShowMatches(club.Name);
            found.SelectedIndex = foundClubs.FindIndex(c => c.Address == club.Address);
        }
        search.TextChanged += (_, _) => ShowMatches((search.Text ?? "").Trim());
        found.SelectionChanged += (_, _) =>
        {
            if (found.SelectedIndex < 0 || found.SelectedIndex >= foundClubs.Count) return;
            opponent = foundClubs[found.SelectedIndex];
            LoadLineups();
            report.Children.Clear();
        };
        myFormation.SelectionChanged += (_, _) => { if (!pickingFormation) LoadLineups(); };
        theirFormation.SelectionChanged += (_, _) => { if (!pickingFormation) LoadLineups(); };
        mine.SelectionChanged += (_, _) => LoadLineups();

        Button Wide(Button b) { b.HorizontalAlignment = HorizontalAlignment.Stretch; b.HorizontalContentAlignment = HorizontalAlignment.Center; return b; }
        var analyze = Wide(FocusButton("Analiz et", Analyze));
        analyze.Classes.Add("accent");
        var analyzeTop = FocusButton("Analiz et", Analyze);
        analyzeTop.Classes.Add("accent");
        var resetXi = FocusButton("İlk 11'leri yeniden öner", () => LoadLineups(true));
        var copy = FocusButtonAsync("Raporu kopyala", async () =>
        {
            if (reportText.Length == 0) { FocusSay("Önce analiz et."); return; }
            if (window is not null && TopLevel.GetTopLevel(window)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(reportText.ToString());
                FocusSay("Rapor panoya kopyalandı.");
            }
        });

        var leftPanel = new StackPanel { Spacing = 8, Margin = new Thickness(12) };
        leftPanel.Children.Add(DevText("ASİSTAN", 15, DevPurple, true));
        leftPanel.Children.Add(DevText("Kulübüm", 11.5, UiKit.TextMuted));
        leftPanel.Children.Add(mine);
        leftPanel.Children.Add(FocusRow(FocusLabel("Dizilişim"), myFormation));
        leftPanel.Children.Add(DevText("Rakip", 11.5, UiKit.TextMuted));
        leftPanel.Children.Add(search);
        leftPanel.Children.Add(found);
        leftPanel.Children.Add(DevText("Son analizler", 11.5, UiKit.TextMuted));
        leftPanel.Children.Add(recent);
        leftPanel.Children.Add(FocusRow(FocusLabel("Rakip dizilişi"), theirFormation));
        leftPanel.Children.Add(note);
        var skipTired = new CheckBox { Content = $"Yorgunları (kond. %{TiredCondition} altı) ilk 11'e önerme", IsChecked = skipTiredInAuto };
        skipTired.IsCheckedChanged += (_, _) => { skipTiredInAuto = skipTired.IsChecked == true; LoadLineups(); };
        leftPanel.Children.Add(skipTired);
        leftPanel.Children.Add(analyze);
        leftPanel.Children.Add(DevText("İlk 11'ler sağda; istediğin oyuncuyu değiştirip yeniden analiz et. Sakatlar otomatik çıkarılır.", 11.5, UiKit.TextMuted));

        var rightPanel = new StackPanel { Spacing = 10, Margin = new Thickness(16, 12) };
        rightPanel.Children.Add(DevCard("İlk 11'ler (değiştirebilirsin)", new StackPanel { Spacing = 8, Children = { lineups, FocusRow(analyzeTop, resetXi, copy) } }));
        rightPanel.Children.Add(report);

        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("320,*") };
        var leftBorder = new Border
        {
            Background = UiKit.SurfaceAlt, BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(0, 0, 1, 0),
            Child = new ScrollViewer { Content = leftPanel },
        };
        var right = new ScrollViewer { Content = rightPanel };
        Grid.SetColumn(right, 1);
        root.Children.Add(leftBorder);
        root.Children.Add(right);
        FillRecent();
        // Sonraki rakip, antrenman eklentisinin topladığı fikstürden kendiliğinden seçilir.
        if (MyClubAddress() is { } myAddress)
        {
            var nextSession = backend.Session;
            var nextPlayers = data.Players.ToArray();
            _ = Task.Run(() => NextOpponent(nextSession, nextSession.LoadClubs(nextPlayers), myAddress, nextPlayers)).ContinueWith(task => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (task.IsFaulted || task.Result is not { } next || opponent is not null) return;
                if (clubs.FirstOrDefault(c => c.Address == next.Club) is not { } choice) return;
                PickOpponent(choice);
                FocusSay($"Asistan: sonraki maç {DateSetting.Format(next.Date)}, {choice.Name} ({(next.Home ? "iç saha" : "deplasman")}) seçildi.");
            }));
        }
        window = new Window
        {
            Title = "Asistan", Width = 1360, Height = 900, MinWidth = 1000, MinHeight = 600,
            Background = UiKit.WindowBg, Content = root, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        window.Show(this);
    }

    /// <summary>Sets the team instructions in the game through the training plugin: every card is moved to its leftmost
    /// option and then stepped to the wanted one. The mentality is not a card and is left to the user.</summary>
    /// <summary>Whether two values of a card are the same option (the assistant and the game word some differently).</summary>
    static bool SameOption(string name, string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
        var x = Fm27Editor.Core.Training.TacticInstructions.Find(name, a);
        var y = Fm27Editor.Core.Training.TacticInstructions.Find(name, b);
        return x is { } p && y is { } q && p.Index == q.Index;
    }

    /// <summary>
    /// The match advice measured against the tactic the user has in the game (read by the plugin from the Team Instructions
    /// screen). The user's plan, line of engagement and build-up are the base and are never changed: advice against them is
    /// shown as a thought or a warning. Every other card is checked against the base and the opponent, the whole set is made
    /// consistent, and at most five changes are offered, because Sports Interactive says piling on instructions or switching
    /// abruptly lowers Tactical Understanding. The button changes only those cards.
    /// </summary>
    Control OwnTacticCard(Squad my, Squad their, Dictionary<int, PhaseRole> myRoles, Dictionary<int, PhaseRole> theirRoles,
        IReadOnlyDictionary<string, string> current, DateTime? readAt, Anchors chosen, TacticFigures figures, StringBuilder reportText)
    {
        var panel = new StackPanel { Spacing = 6 };
        void Say(string text, IBrush color, double size = 13, bool bold = false) { panel.Children.Add(DevText(text, size, color, bold)); reportText.AppendLine(text); }
        reportText.AppendLine().AppendLine("SENİN TAKTİĞİN (OYUNDAKİ)");
        if (current.Count == 0)
        {
            Say("Oyundaki taktiğin henüz okunmadı: oyunda Taktikler → Takım Talimatları ekranını bir kez aç (iki sekmeyi de), sonra tekrar Analiz et. "
                + "Okununca öneriler senin taktiğine göre fark olarak gelir ve uygulanabilir.", DevAmber);
            var advice = TeamInstructions(my, their, null, out var used);
            ApplyRoles(advice, my, myRoles, their, theirRoles);
            var adviceWarnings = new List<string>();
            HarmonizeList(advice, used, figures, adviceWarnings);
            var shown = advice.Where(v => v.Name != "Zihniyet" && v.Value != NeutralOf(v.Name)).ToList();
            Say($"Okunana kadar asistanın bu maç için görüşü (zihniyet: {advice[0].Value}):", DevPurple, 14, true);
            panel.Children.Add(InstructionTable(new[] { new[] { "Talimat", "Değer", "Sebep" } }.Concat(shown.Select(v => new[] { v.Name, v.Value, v.Reason })), "230,220,*"));
            foreach (var v in shown) reportText.AppendLine($"- {v.Name}: {v.Value} ({v.Reason})");
            foreach (var w in adviceWarnings) Say("Uyarı: " + w, DevAmber, 12.5);
            return panel;
        }
        var canon = current.ToDictionary(kv => kv.Key, kv => Canon(kv.Key, kv.Value));
        // A decision that could not be read is taken at the game's middle value, which ties no other card, rather than at
        // the assistant's own choice: the base must stay the user's tactic.
        bool planRead = canon.ContainsKey("Hücum Geçişi") || canon.ContainsKey("Pas Anlayışı");
        var anchors = new Anchors(
            planRead ? TacticPlanOf(canon) : Plan.Balanced,
            canon.TryGetValue("Baskı Hattı", out var loe) ? loe : NeutralOf("Baskı Hattı"),
            canon.TryGetValue("Oyun Kurulumu Stratejisi", out var build) ? build : NeutralOf("Oyun Kurulumu Stratejisi"));
        var matchValues = TeamInstructions(my, their, anchors, out _);
        ApplyRoles(matchValues, my, myRoles, their, theirRoles);
        var combined = new Dictionary<string, string>(canon);
        var proposals = new Dictionary<string, (string Value, string Reason, int Priority)>();
        var thoughts = new List<string>();
        var fits = new List<string>();
        foreach (var ins in matchValues)
        {
            if (ins.Name == "Zihniyet" || !canon.TryGetValue(ins.Name, out var mine)) continue;
            string value = Canon(ins.Name, ins.Value);
            bool neutralAdvice = value == NeutralOf(ins.Name);
            if (value == mine) { if (!neutralAdvice) fits.Add($"{ins.Name}: {mine}"); continue; }
            if (neutralAdvice) continue; // no reason against what the user chose
            if (AnchorCards.Contains(ins.Name)) { thoughts.Add($"{ins.Name}: senin seçimin {mine}; bu rakibe {value} de düşünülebilir ({ins.Reason})."); continue; }
            combined[ins.Name] = value;
            proposals[ins.Name] = (value, ins.Reason, ins.Section == "Top Rakipteyken" ? 1 : 2);
        }
        var warnings = new List<string>();
        // What the user's own tactic needs to agree with his three decisions. These are faults of his tactic itself, so they
        // keep their own priority (and reason) even when the match advice already proposes the same value.
        var ownFixes = Harmonize(new Dictionary<string, string>(canon), anchors, figures, warnings).ToDictionary(f => f.Name);
        foreach (var fix in Harmonize(combined, anchors, figures, []))
            proposals[fix.Name] = (fix.Value, fix.Reason, fix.Priority);
        foreach (var (name, fix) in ownFixes)
        {
            if (!combined.TryGetValue(name, out var final) || final == canon[name]) continue;
            var had = proposals.GetValueOrDefault(name, (final, fix.Reason, fix.Priority));
            proposals[name] = (final, final == fix.Value ? fix.Reason : had.Reason, Math.Min(had.Priority, fix.Priority));
        }
        var changes = proposals
            .Where(p => canon.TryGetValue(p.Key, out var mine) && combined.TryGetValue(p.Key, out var final) && final != mine)
            .Select(p => (Name: p.Key, Mine: canon[p.Key], Value: combined[p.Key], p.Value.Reason, p.Value.Priority))
            .OrderBy(c => c.Priority).ThenBy(c => AnchorRank(c.Name)).ThenBy(c => Array.FindIndex(InstructionKeys, k => k.Name == c.Name)).ToList();
        const int maxChanges = 5;
        var offered = changes.Take(maxChanges).ToList();
        var later = changes.Skip(maxChanges).ToList();

        string planText = anchors.Plan switch { Plan.Counter => "kontra (Kontratak)", Plan.Control => "topa sahip olma", _ => "dengeli" };
        var cards = Fm27Editor.Core.Training.TacticInstructions.All.Select(c => c.Name).ToList();
        var unread = cards.Where(c => !canon.ContainsKey(c)).ToList();
        Say($"Okundu: {cards.Count - unread.Count}/{cards.Count} talimat" + (readAt is { } t ? $" ({t:dd.MM HH:mm})" : "")
            + $". Temel senin taktiğin: plan {planText}, {anchors.Loe}, {anchors.BuildUp}. Bunlara dokunulmaz; öneriler onlara göre.", UiKit.TextMuted, 12.5);
        if (unread.Count > 0)
        {
            var guessed = AnchorCards.Where(c => unread.Contains(c) && (c != "Hücum Geçişi" || !planRead)).ToList();
            bool oopMissing = Fm27Editor.Core.Training.TacticInstructions.All.Any(c => c.Phase == "Top Rakipteyken" && unread.Contains(c.Name));
            Say("Okunamayanlar (bunlara öneri yok): " + string.Join(", ", unread)
                + (guessed.Count > 0 ? $". {string.Join(" ve ", guessed)} okunamadığı için temelde orta değer alındı." : ".")
                + (oopMissing ? " Oyunda Takım Talimatları → Top Rakipteyken sekmesini bir kez açıp tekrar Analiz et." : ""), DevAmber, 12.5);
        }
        if (fits.Count > 0) Say("Bu rakibe zaten uygun: " + string.Join(" · ", fits), DevGreen);
        // The mentality is not a card the plugin can set, so it is only a hint.
        double ca = my.Eleven.Count > 0 && their.Eleven.Count > 0
            ? my.Eleven.Average(x => (double)x.Player.CurrentAbility) - their.Eleven.Average(x => (double)x.Player.CurrentAbility) : 0;
        var mentality = new List<string>();
        if (ca >= 12) mentality.Add($"rakipten belirgin güçlüsün (CA +{ca:0}); bir kademe yükseltmeyi düşünebilirsin, Aşırı'ya çıkma");
        else if (ca <= -12) mentality.Add($"rakip belirgin güçlü (CA {ca:0}); bir kademe düşürmeyi düşünebilirsin, Aşırı'ya inme");
        if (combined.GetValueOrDefault("Baskı Hattı") == "Önde Pres" && combined.GetValueOrDefault("Tempo") is "Yüksek" or "Daha Yüksek"
            && combined.GetValueOrDefault("Savunma Hattı") is "Önde" or "Çok Önde")
            mentality.Add("önde pres, yüksek tempo ve önde hat bir arada; zihniyeti Pozitif'in üstüne çıkarma");
        if (mentality.Count > 0) Say("Zihniyet: " + string.Join("; ", mentality) + ".", UiKit.TextSecondary, 12.5);
        foreach (var w in warnings) Say("Uyarı: " + w, DevAmber, 12.5);
        foreach (var th in thoughts) Say("Düşün: " + th, UiKit.TextSecondary, 12.5);
        if (offered.Count == 0)
        {
            Say("Taktiğin bu maç için değiştirilmesi gereken bir talimat içermiyor.", DevGreen, 13.5, true);
            return panel;
        }
        Say($"Bu maç için değiştirmen önerilenler ({offered.Count}):", DevPurple, 14, true);
        panel.Children.Add(InstructionTable(new[] { new[] { "Talimat", "Senin taktiğin", "Bu maç", "Sebep" } }
            .Concat(offered.Select(c => new[] { c.Name, c.Mine, c.Value, c.Reason })), "230,190,220,*"));
        foreach (var c in offered) reportText.AppendLine($"- {c.Name}: {c.Mine} → {c.Value} ({c.Reason})");
        if (later.Count > 0)
            Say($"Maç başına en fazla {maxChanges} değişiklik önerilir; sıraya giremeyenler (sonraki maçlarda): " + string.Join(" · ", later.Select(c => $"{c.Name}: {c.Value}")), UiKit.TextMuted, 12);
        var changeValues = offered.Select(c => new Instruction(InstructionKeys.First(k => k.Name == c.Name).Section, c.Name, c.Value, c.Reason)).ToList();
        panel.Children.Add(FocusButton("Sadece bu farkları oyundaki taktiğime uygula", () => ApplyInstructions(changeValues, "Senin taktiğin")));
        return panel;
    }

    /// <summary>A table of instruction rows; the first row is the header and the value column is highlighted.</summary>
    Grid InstructionTable(IEnumerable<string[]> rows, string widths)
    {
        var table = new Grid { ColumnDefinitions = new ColumnDefinitions(widths) };
        int r = 0;
        foreach (var cells in rows)
        {
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (int c = 0; c < cells.Length; c++)
            {
                bool head = r == 0;
                bool value = c == cells.Length - 2 && cells.Length > 2;
                var t = DevText(cells[c], c == cells.Length - 1 ? 12 : 12.5,
                    head ? DevPurple : value ? DevGreen : c == 0 ? UiKit.TextMuted : UiKit.TextSecondary, head || value);
                t.Margin = new Thickness(0, 2, 8, 2);
                Grid.SetRow(t, r); Grid.SetColumn(t, c);
                table.Children.Add(t);
            }
            r++;
        }
        return table;
    }

    /// <summary>How many of the players in the game's eleven have a pressing role out of possession (Team Structure screen).</summary>
    int PressingRolesInGame()
    {
        try
        {
            if (Fm27Editor.Core.Training.TrainingBridge.For(backend.Session.Game) is not { HasPlugin: true } bridge) return 0;
            return bridge.ReadOwnEleven().Count(r => OutOfPossessionRoleBits.TryGetValue(r.OutOfPossessionRole, out var id) && id.StartsWith("Pressing", StringComparison.Ordinal));
        }
        catch { return 0; }
    }

    /// <summary>The plugin command for one opposition instruction tip ("Sıkı Markaj: Her Zaman · …"), or null for a note.
    /// The option numbers are the order of the game's drop-downs, read from the game.</summary>
    static string? OppositionCommand(long person, string tip)
    {
        var head = tip.Split('·')[0].Trim().TrimEnd('.');
        int colon = head.IndexOf(':');
        if (colon < 0) return null;
        string name = head[..colon].Trim(), value = head[(colon + 1)..].Trim();
        int paren = value.IndexOf('(');
        if (paren >= 0) value = value[..paren].Trim();
        var tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
        string v = value.ToLower(tr);
        (string Field, int Option)? pick = name switch
        {
            "Sıkı Markaj" => v.StartsWith("her") ? ("markaj", 2) : v.StartsWith("hiç") ? ("markaj", 1) : null,
            "Pres Şiddeti" => v.StartsWith("her") ? ("pres", 2) : v.StartsWith("hiç") ? ("pres", 1) : null,
            "Topa Hamle" => v.StartsWith("sert") ? ("hamle", 3) : v.StartsWith("hafif") ? ("hamle", 2) : v.StartsWith("normal") ? ("hamle", 1) : null,
            "Ayağı Kullanmaya Zorla" => v.StartsWith("zayıf") ? ("ayak", 3) : v.StartsWith("sol") ? ("ayak", 1) : v.StartsWith("sağ") ? ("ayak", 2) : null,
            _ => null,
        };
        return pick is { } x ? $"rakip {person} {x.Field} {x.Option}" : null;
    }

    /// <summary>Clears the opposition instructions in the game and writes the advised ones through the plugin. The game's
    /// Opposition screen must be open, because the plugin learns the players' rows from it.</summary>
    /// <summary>The editor IDs of the opponent's players on the game's Opposition screen (its predicted eleven), when the
    /// plugin has seen that screen for this squad; null otherwise.</summary>
    IReadOnlySet<int>? GameOppositionEleven(List<SquadPlayer> squad)
    {
        try
        {
            if (Fm27Editor.Core.Training.TrainingBridge.For(backend.Session.Game) is not { HasPlugin: true } bridge) return null;
            var seen = bridge.ReadOppositionPlayers();
            if (seen.Count == 0) return null;
            var ids = squad.Where(sp => sp.Player.Id is int && GamePersonId(sp.Player) is long g && seen.Contains(g)).Select(sp => sp.Player.Id!.Value).ToHashSet();
            return ids.Count >= 8 ? ids : null;
        }
        catch { return null; }
    }

    /// <summary>Our eleven as the game has it (Team Structure screen, read by the plugin): players found by the game's
    /// person number (loaned-in players too), the game's position, and the in-possession role when its bits are known.</summary>
    List<(SquadPlayer Player, PlayerPosition Position, string? Role)>? GameOwnEleven(List<SquadPlayer> squad)
    {
        try
        {
            if (Fm27Editor.Core.Training.TrainingBridge.For(backend.Session.Game) is not { HasPlugin: true } bridge) return null;
            var rows = bridge.ReadOwnEleven();
            if (rows.Count != 11) return null;
            var byPerson = new Dictionary<long, SquadPlayer>();
            foreach (var sp in squad) if (GamePersonId(sp.Player) is long g) byPerson[g] = sp;
            var missing = rows.Select(r => r.Person).Where(g => !byPerson.ContainsKey(g)).ToHashSet();
            if (missing.Count > 0)
            {
                if (!ReferenceEquals(personIndexSession, backend.Session)) { personIndexCache.Clear(); personIndexSession = backend.Session; }
                foreach (var record in backend.Data?.Players ?? [])
                {
                    if (missing.All(personIndexCache.ContainsKey)) break;
                    if (GamePersonId(record) is long g && missing.Contains(g)) personIndexCache[g] = record;
                }
                foreach (var g in missing)
                    if (personIndexCache.TryGetValue(g, out var p))
                    {
                        var sp = new SquadPlayer(backend.Session.Players.Reload(p.Address) ?? p, null);
                        squad.Add(sp); byPerson[g] = sp;
                    }
            }
            var result = new List<(SquadPlayer, PlayerPosition, string?)>();
            foreach (var r in rows)
            {
                if (!byPerson.TryGetValue(r.Person, out var sp) || GamePosition(r.Position) is not { } pos) return null;
                result.Add((sp, pos, RoleFromBits(bridge, r.InPossessionRole)));
            }
            return result;
        }
        catch { return null; }
    }

    static readonly Dictionary<long, PlayerRecord> personIndexCache = new();
    static object? personIndexSession;

    /// <summary>Adds to the squad the players of the game's predicted eleven who are not under contract with the club
    /// (loaned in): they are found by the game's person number among all players.</summary>
    void AddGameElevenPlayers(List<SquadPlayer> squad)
    {
        try
        {
            if (Fm27Editor.Core.Training.TrainingBridge.For(backend.Session.Game) is not { HasPlugin: true } bridge) return;
            var seen = bridge.ReadOppositionPlayers();
            if (seen.Count == 0) return;
            var have = squad.Select(sp => GamePersonId(sp.Player)).OfType<long>().ToHashSet();
            if (seen.Count(have.Contains) < 6) return; // not this club's screen
            var missing = seen.Where(g => !have.Contains(g)).ToHashSet();
            if (missing.Count == 0) return;
            if (!ReferenceEquals(personIndexSession, backend.Session)) { personIndexCache.Clear(); personIndexSession = backend.Session; }
            foreach (var record in backend.Data?.Players ?? [])
            {
                if (missing.All(personIndexCache.ContainsKey)) break;
                if (GamePersonId(record) is long g && missing.Contains(g)) personIndexCache[g] = record;
            }
            foreach (var g in missing)
                if (personIndexCache.TryGetValue(g, out var p) && squad.All(sp => sp.Player.Id != p.Id))
                    squad.Add(new SquadPlayer(backend.Session.Players.Reload(p.Address) ?? p, null));
        }
        catch { }
    }

    long? GamePersonId(PlayerRecord p)
    {
        try
        {
            var session = backend.Session;
            uint index = Fm27Editor.Core.Players.WorkPermitTable.PersonIndexOf(session.Memory, session.Profile, p);
            return index < 0x01000000 ? index | 0x01000000L : index;
        }
        catch { return null; }
    }

    void ApplyOpposition(List<(PlayerRecord Player, PlayerPosition Position, List<string> Tips)> tips, Squad their,
        Func<Squad, List<(PlayerRecord Player, PlayerPosition Position, List<string> Tips)>> tipsFor)
    {
        if (Fm27Editor.Core.Training.TrainingBridge.For(backend.Session.Game) is not { HasPlugin: true } bridge)
        {
            FocusSay("Antrenman eklentisi kurulu değil: Antrenman Merkezi → Eklentiyi kur.");
            return;
        }
        // The game's Opposition screen lists its own predicted eleven, which can differ from ours, so the advice is worked
        // out again for the players the plugin saw on that screen, each at the game's position for him (else his best one):
        // the advice is judged against our player who faces that position.
        var seen = bridge.ReadOppositionPlayers();
        var ids = new Dictionary<int, long>();
        foreach (var sp in their.All)
            if (sp.Player.Id is int pid && GamePersonId(sp.Player) is long gid) ids[pid] = gid;
        var onScreen = their.All.Where(sp => sp.Player.Id is int pid && ids.TryGetValue(pid, out var gid) && seen.Contains(gid)).ToList();
        bool gameEleven = onScreen.Count >= 8;
        if (gameEleven)
        {
            var gamePositions = GameElevenPositions(their.All);
            tips = tipsFor(new Squad(onScreen.Select(sp => (sp.Player, sp.Player.Id is int id && gamePositions.TryGetValue(id, out var gp) ? gp : BestPosition(sp.Player))).ToList(), their.All));
        }
        var lines = new List<string> { "rakiptemizle" };
        int players = 0;
        foreach (var (p, _, list) in tips)
        {
            if (p.Id is not int pid2 || !ids.TryGetValue(pid2, out long id)) continue;
            var cmds = list.Select(t => OppositionCommand(id, t)).OfType<string>().ToList();
            if (cmds.Count > 0) { lines.AddRange(cmds); players++; }
        }
        if (lines.Count == 1) { FocusSay("Uygulanacak rakip talimatı yok."); return; }
        bridge.Send([.. lines]);
        FocusSay($"Rakip talimatları: önce temizlendi, sonra {players} oyuncuya {lines.Count - 1} talimat gönderildi"
            + (gameEleven ? " (oyunun Rakip ekranındaki 11'e göre)." : ". Oyunun Rakip ekranı henüz görülmedi: önce oyunda Taktikler → Rakip'i açıp tekrar bas, yoksa oyunun tahmini 11'inde olmayanlar atlanır."));
    }

    /// <summary>The Tactics menu preset for the style and formation: the same style first, the same shape out of possession
    /// first. Null when the menu has no preset with that formation in possession.</summary>
    static (string Style, int StyleCode, string Name, string Key)? PickPreset(string style, string formation)
    {
        var shaped = Fm27Editor.Core.Training.TacticPresets.ForShape(formation).ToList();
        if (shaped.Count == 0) return null;
        return shaped.OrderBy(p => p.Style == style ? 0 : 1)
            .ThenBy(p => p.Name.Split(" / ") is [var ip, var oop] && ip.Trim() == oop.Trim() ? 0 : 1).First();
    }

    void ApplyInstructions(IEnumerable<Instruction> values, string what, (string Style, int StyleCode, string Name, string Key)? preset = null)
    {
        if (Fm27Editor.Core.Training.TrainingBridge.For(backend.Session.Game) is not { HasPlugin: true } bridge)
        {
            FocusSay("Antrenman eklentisi kurulu değil: Antrenman Merkezi → Eklentiyi kur.");
            return;
        }
        var lines = new List<string>();
        var skipped = new List<string>();
        foreach (var v in values)
        {
            // The preset already sets the style's own values; cards the assistant left at their middle value would undo them.
            if (v.Name == "Zihniyet" || preset is not null && v.Reason == "-") continue;
            if (Fm27Editor.Core.Training.TacticInstructions.Find(v.Name, v.Value) is { } card)
                lines.Add($"talimat {card.Id} {card.Index} {card.Count}");
            else skipped.Add($"{v.Name}: {v.Value}");
        }
        if (lines.Count == 0 && preset is null) { FocusSay("Uygulanacak talimat yok."); return; }
        // The preset sets its own mentality, roles and instructions, so it goes first and the instructions follow it.
        if (preset is { } p) lines.Insert(0, Fm27Editor.Core.Training.TacticPresets.Command(p));
        bridge.Send([.. lines]);
        string mentality = values.FirstOrDefault(v => v.Name == "Zihniyet")?.Value ?? "";
        FocusSay($"{what}: " + (preset is { } q ? $"diziliş {q.Name} ({q.Style}) ve " : "") + $"{lines.Count - (preset is null ? 0 : 1)} talimat oyuna gönderildi (Taktikler ekranı açık olmalı)."
            + (skipped.Count > 0 ? $" Uygulanamayan: {string.Join(", ", skipped)}." : "")
            + (preset is not null && mentality.Length > 0 ? $" Zihniyeti oyunda '{mentality}' yap; rolleri hazır ayar kurdu, kontrol et." : "")
            + " Continue in FM to see updates.");
    }
}
