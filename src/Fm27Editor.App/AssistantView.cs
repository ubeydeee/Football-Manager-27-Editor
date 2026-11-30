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
    enum Line { Goalkeeper, Defence, Midfield, Attack }

    sealed record ClubChoice(ulong Address, string Name, int Count)
    {
        public override string ToString() => $"{Name}  ({Count} oyuncu)";
    }

    sealed record Formation(string Name, PlayerPosition[] Slots)
    {
        public override string ToString() => Name;
    }

    // Condition and sharpness in percent, jadedness as the game stores it (-500…1000), morale 1-20; null when unreadable.
    sealed record SquadPlayer(PlayerRecord Player, string? Injury, int? Condition = null, int? Sharpness = null, int? Jaded = null, int? Morale = null)
    {
        public bool Tired => Condition is < TiredCondition || Jaded is >= JadedLimit;
        public override string ToString() =>
            $"{Player.DisplayName}  ·  CA {Player.CurrentAbility}  ·  {Player.PositionSummary}" +
            (Condition is { } c ? $"  ·  kond. %{c}" : "") + (Injury is null ? "" : $"  ·  SAKAT ({Injury})") + (Tired && Injury is null ? "  ·  YORGUN" : "");
    }

    const int TiredCondition = 85, JadedLimit = 500, LowSharpness = 70, LowMorale = 8;
    static bool skipTiredInAuto = true;

    sealed record Squad(List<(PlayerRecord Player, PlayerPosition Position)> Eleven, List<SquadPlayer> All);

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

    /// <summary>
    /// The four opposition instructions of FM27 (Sıkı Markaj, Pres Şiddeti, Topa Hamle, Ayağı Kullanmaya Zorla) for every
    /// opponent player, with the reason, then extra notes. Only settings that differ from the default are listed. Guides agree
    /// that showing onto a foot is a pressing aid against wide players, playmakers and strikers (sortitoutsi FM26 guide,
    /// passion4fm cheat sheet, SI forum), so centre backs never get it, and they are pressed only when they are poor on the ball.
    /// </summary>
    List<(PlayerRecord Player, PlayerPosition Position, List<string> Tips)> PlayerTips(Squad squad)
    {
        var result = new List<(PlayerRecord, PlayerPosition, List<string>)>();
        foreach (var (p, position) in squad.Eleven.OrderByDescending(x => x.Player.CurrentAbility))
        {
            var tips = new List<string>();
            int Val(PlayerAttribute a) => p.Attribute(a);
            var line = LineOf(position);
            bool keeper = position == GK;
            bool playmaker = Val(PlayerAttribute.Passing) >= 15 && Val(PlayerAttribute.Vision) >= 15;
            bool dribbler = Val(PlayerAttribute.Dribbling) >= 15 || HasMove(p, 46) || HasMove(p, 51);

            // A fast, mobile ball carrier beats a marker who stands tight or a presser who rushes him: he turns or knocks
            // the ball past and is gone (SI forum, footballmanagerblog, fm-base guides). Such players are neither tight
            // marked nor pressed; the defender holds his ground. A strong target man wins the duel against a tight marker,
            // so he is pressed as the ball arrives instead, and gets no hard tackles.
            int pace = Math.Max(Val(PlayerAttribute.Pace), Val(PlayerAttribute.Acceleration));
            bool slippery = !keeper && (pace >= 15 && (Val(PlayerAttribute.Dribbling) >= 14 || Val(PlayerAttribute.Agility) >= 14)
                || Val(PlayerAttribute.Dribbling) >= 16 && Val(PlayerAttribute.Agility) >= 15
                || Val(PlayerAttribute.Flair) >= 16 && Val(PlayerAttribute.Agility) >= 14);
            bool strong = !keeper && Val(PlayerAttribute.Strength) >= 15 && Val(PlayerAttribute.Balance) >= 13;
            string speedNote = $"Hız {Val(PlayerAttribute.Pace)}, Hızlanma {Val(PlayerAttribute.Acceleration)}, Dripling {Val(PlayerAttribute.Dribbling)}, Çeviklik {Val(PlayerAttribute.Agility)}";

            if (!keeper)
            {
                bool dangerous = (line == Line.Attack || position == AMC) &&
                    (Val(PlayerAttribute.Finishing) >= 15 || Val(PlayerAttribute.OffTheBall) >= 15 || Val(PlayerAttribute.Dribbling) >= 15);
                if (slippery && (dangerous || line == Line.Attack))
                    tips.Add($"Sıkı Markaj: Hiçbir Zaman · hızlı ve çalımcı ({speedNote}); yakından tutarsan döner ya da topu önüne atıp kaçar, arkasında alan kalır.");
                else if (dangerous && strong && line == Line.Attack)
                    tips.Add($"Sıkı Markaj: Hiçbir Zaman · güçlü hedef oyuncu (Güç {Val(PlayerAttribute.Strength)}, Denge {Val(PlayerAttribute.Balance)}); sırtına yapışan stoperi ikili mücadelede yener, top gelirken basmak daha iyi.");
                else if (dangerous)
                    tips.Add($"Sıkı Markaj: Her Zaman · tehlikeli hücumcu (Bitiricilik {Val(PlayerAttribute.Finishing)}, Topsuz Alan {Val(PlayerAttribute.OffTheBall)}, Dripling {Val(PlayerAttribute.Dribbling)}).");
                else if (playmaker && !slippery)
                    tips.Add($"Sıkı Markaj: Her Zaman · oyun kurucu (Pas {Val(PlayerAttribute.Passing)}, Vizyon {Val(PlayerAttribute.Vision)}), top almasına izin verme.");
            }

            if (keeper)
            {
                if (Val(PlayerAttribute.Kicking) <= 11 || Val(PlayerAttribute.Passing) <= 11)
                    tips.Add($"Pres Şiddeti: Her Zaman · ayakla zayıf (Ayakla Oyun {Val(PlayerAttribute.Kicking)}, Pas {Val(PlayerAttribute.Passing)}).");
            }
            else if (slippery)
                tips.Add($"Pres Şiddeti: Hiçbir Zaman · baskıyı çalımla ya da hızıyla geçer ({speedNote}); yerinde bekle, zayıf ayağına yönlendir.");
            else if (position == DC ? Val(PlayerAttribute.Composure) <= 9 && Val(PlayerAttribute.Passing) <= 11
                     : Val(PlayerAttribute.Composure) <= 11 || Val(PlayerAttribute.FirstTouch) <= 11)
                tips.Add($"Pres Şiddeti: Her Zaman · baskı altında top kaybeder (Soğukkanlılık {Val(PlayerAttribute.Composure)}, İlk Kontrol {Val(PlayerAttribute.FirstTouch)}).");
            else if (strong && line == Line.Attack && (Val(PlayerAttribute.Heading) >= 14 || Val(PlayerAttribute.JumpingReach) >= 14))
                tips.Add($"Pres Şiddeti: Her Zaman · top ona gelirken bas, döndürme (Güç {Val(PlayerAttribute.Strength)}, Kafa {Val(PlayerAttribute.Heading)}).");
            else if (playmaker && line != Line.Attack)
                tips.Add("Pres Şiddeti: Her Zaman · oyunu kurmasına fırsat verme.");

            if (!keeper)
            {
                if (slippery || dribbler || Val(PlayerAttribute.Agility) >= 16 || Val(PlayerAttribute.Flair) >= 16)
                    tips.Add($"Topa Hamle: Hafif · çalımcı ve çevik (Dripling {Val(PlayerAttribute.Dribbling)}, Çeviklik {Val(PlayerAttribute.Agility)}); sert girersen geçer ya da faul olur.");
                else if (!strong && (Val(PlayerAttribute.Bravery) <= 11 || Val(PlayerAttribute.Balance) <= 11 || Val(PlayerAttribute.Strength) <= 9))
                    tips.Add($"Topa Hamle: Sert · ikili mücadelede zayıf (Cesaret {Val(PlayerAttribute.Bravery)}, Denge {Val(PlayerAttribute.Balance)}, Güç {Val(PlayerAttribute.Strength)}).");

                // Showing onto a foot is a pressing instruction: it decides which side the presser closes from. It pays off
                // against players who carry the ball forward with a strong foot (wide players, playmakers, strikers); a centre
                // back or a holding player who only passes it short gains nothing from it, so they are left out.
                int left = Val(PlayerAttribute.LeftFoot), right = Val(PlayerAttribute.RightFoot);
                int weakFoot = Math.Min(left, right);
                bool leftSide = position is AML or ML or DL or WBL, rightSide = position is AMR or MR or DR or WBR;
                bool wide = leftSide || rightSide;
                bool carrier = wide || line == Line.Attack || position == AMC || playmaker || dribbler;
                if (carrier && position != DC && weakFoot <= (wide ? 12 : 10) && Math.Abs(left - right) >= 5)
                {
                    string weakSide = left < right ? "sol" : "sağ";
                    bool inverted = (leftSide && right > left) || (rightSide && left > right);
                    string why = !wide ? "güçlü ayağına alıp şut/pas açısı bulmasın"
                        : inverted ? "içe kat edip güçlü ayağıyla şut/pas atmasın, çizgiye it"
                        : "çizgiden güçlü ayağıyla orta açmasın, içeri zayıf ayağına it";
                    tips.Add($"Ayağı Kullanmaya Zorla: Zayıf Ayak ({weakSide} ayağı {weakFoot}) · {why}.");
                }
            }

            var extra = new List<string>();
            if (!keeper && (Val(PlayerAttribute.LongShots) >= 15 || HasMove(p, 8))) extra.Add($"uzaktan şut çeker (Uzaktan Şut {Val(PlayerAttribute.LongShots)}), ceza sahası dışında boş bırakma");
            if (!keeper && (Val(PlayerAttribute.Heading) >= 15 || Val(PlayerAttribute.JumpingReach) >= 16)) extra.Add("duran toplarda adam adama tut");
            if (!keeper && (Val(PlayerAttribute.Pace) >= 16 || Val(PlayerAttribute.Acceleration) >= 16)) extra.Add($"çok hızlı (Hız {Val(PlayerAttribute.Pace)}), arkasında alan bırakma");
            if (HasMove(p, 39) || HasMove(p, 57) || HasMove(p, 58)) extra.Add("içe kat eder, içeriyi kapat");
            if (HasMove(p, 13) || HasMove(p, 4)) extra.Add("ofsayt çizgisini zorlar");
            if (p.PersonalityValue(PersonalityAttribute.Temperament) <= 7 || Val(PlayerAttribute.Aggression) >= 17) extra.Add("mizacı düşük ya da çok agresif, kart görebilir");
            if (extra.Count > 0) tips.Add("Not: " + string.Join("; ", extra) + ".");

            if (tips.Count > 0) result.Add((p, position, tips));
        }
        return result;
    }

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

    /// <summary>Each of our players against the opponent who usually faces him.</summary>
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
                ? One(p, PlayerAttribute.Marking, PlayerAttribute.Tackling, PlayerAttribute.Positioning) - One(rival, PlayerAttribute.Dribbling, PlayerAttribute.OffTheBall, PlayerAttribute.Technique)
                : LineOf(slot) == Line.Attack
                    ? One(p, PlayerAttribute.Dribbling, PlayerAttribute.OffTheBall, PlayerAttribute.Technique) - One(rival, PlayerAttribute.Marking, PlayerAttribute.Tackling, PlayerAttribute.Positioning)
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

    sealed record Instruction(string Section, string Name, string Value, string Reason);

    /// <summary>
    /// FM27 team instructions (Takım Talimatları) with the values the game shows, chosen from the two elevens.
    /// Settings with no clear reason stay at the game's middle value.
    /// </summary>
    static List<Instruction> TeamInstructions(Squad mine, Squad theirs)
    {
        var list = new List<Instruction>();
        const string Mentality = "Zihniyet", InPos = "Topa Sahipken", OutPos = "Top Rakipteyken";
        List<(PlayerRecord Player, PlayerPosition Position)> Of(Squad s, Func<PlayerPosition, bool> f) => s.Eleven.Where(x => f(x.Position)).ToList();
        var myDef = Of(mine, p => LineOf(p) == Line.Defence); var myMid = Of(mine, p => LineOf(p) == Line.Midfield);
        var myAtt = Of(mine, p => LineOf(p) == Line.Attack); var myCb = Of(mine, p => p == DC);
        var myWide = Of(mine, p => p is AML or AMR or ML or MR or WBL or WBR or DL or DR);
        var myGk = Of(mine, p => p == GK);
        var thDef = Of(theirs, p => LineOf(p) == Line.Defence); var thMid = Of(theirs, p => LineOf(p) == Line.Midfield);
        var thAtt = Of(theirs, p => LineOf(p) == Line.Attack); var thCb = Of(theirs, p => p == DC);
        var thGk = Of(theirs, p => p == GK);
        var thLeft = Of(theirs, p => p is DL or WBL); var thRight = Of(theirs, p => p is DR or WBR);
        var thWide = Of(theirs, p => p is AML or AMR or ML or MR or WBL or WBR or DL or DR);
        double A(List<(PlayerRecord Player, PlayerPosition Position)> l, params PlayerAttribute[] a) => l.Count == 0 ? 10 : Avg(l, a);
        var P = PlayerAttribute.Pace; var Ac = PlayerAttribute.Acceleration;

        double ca = mine.Eleven.Count > 0 && theirs.Eleven.Count > 0
            ? mine.Eleven.Average(x => (double)x.Player.CurrentAbility) - theirs.Eleven.Average(x => (double)x.Player.CurrentAbility) : 0;
        double myAttSpeed = A(myAtt, P, Ac), thDefSpeed = A(thDef, P, Ac), thAttSpeed = A(thAtt, P, Ac), myDefSpeed = A(myDef, P, Ac);
        double myAttAir = A(myAtt, PlayerAttribute.Heading, PlayerAttribute.JumpingReach), thCbAir = A(thCb.Count > 0 ? thCb : thDef, PlayerAttribute.Heading, PlayerAttribute.JumpingReach);
        double thAttAir = A(thAtt, PlayerAttribute.Heading, PlayerAttribute.JumpingReach), myCbAir = A(myCb.Count > 0 ? myCb : myDef, PlayerAttribute.Heading, PlayerAttribute.JumpingReach);
        double myEngine = A(myMid.Concat(myAtt).ToList(), PlayerAttribute.Stamina, PlayerAttribute.WorkRate), thEngine = A(thMid, PlayerAttribute.Stamina, PlayerAttribute.WorkRate);
        double myMidPass = A(myMid, PlayerAttribute.Passing, PlayerAttribute.FirstTouch, PlayerAttribute.Composure);
        double thBuild = A(thDef.Concat(thMid).ToList(), PlayerAttribute.Passing, PlayerAttribute.Composure, PlayerAttribute.FirstTouch);
        double thMidPass = A(thMid, PlayerAttribute.Passing, PlayerAttribute.Vision);
        double thWidePass = A(thWide, PlayerAttribute.Passing, PlayerAttribute.Crossing);
        double myCreative = A(myMid.Concat(myAtt).ToList(), PlayerAttribute.Flair, PlayerAttribute.Vision);
        double myLong = A(myMid.Concat(myAtt).ToList(), PlayerAttribute.LongShots);
        double myCross = A(myWide, PlayerAttribute.Crossing);
        double myDribble = A(myAtt, PlayerAttribute.Dribbling), thDefTackle = A(thDef, PlayerAttribute.Tackling, PlayerAttribute.Marking);
        double thMark = A(thCb.Count > 0 ? thCb : thDef, PlayerAttribute.Marking, PlayerAttribute.Positioning, PlayerAttribute.Concentration);
        double myBuild = A(myCb.Concat(myGk).ToList(), PlayerAttribute.Passing, PlayerAttribute.Composure);
        double thPress = A(thAtt, PlayerAttribute.WorkRate, PlayerAttribute.Stamina);
        double thAttDribble = A(thAtt, PlayerAttribute.Dribbling, PlayerAttribute.Agility);
        double thLeftDef = A(thLeft, PlayerAttribute.Marking, PlayerAttribute.Positioning, PlayerAttribute.Tackling, Ac);
        double thRightDef = A(thRight, PlayerAttribute.Marking, PlayerAttribute.Positioning, PlayerAttribute.Tackling, Ac);
        double thCentreDef = A(thMid, PlayerAttribute.Tackling, PlayerAttribute.Anticipation, PlayerAttribute.Positioning);
        double thCross = A(thWide, PlayerAttribute.Crossing);
        double thGkHands = thGk.Count == 0 ? 12 : One(thGk[0].Player, PlayerAttribute.Handling, PlayerAttribute.Reflexes);
        double thGkAir = thGk.Count == 0 ? 12 : One(thGk[0].Player, PlayerAttribute.AerialReach, PlayerAttribute.CommandOfArea);
        double ourSetPiece = mine.Eleven.Where(x => x.Position != GK).Select(x => AerialThreat(x.Player)).OrderByDescending(x => x).Take(4).DefaultIfEmpty(0).Average();
        double theirSetPiece = theirs.Eleven.Where(x => x.Position != GK).Select(x => AerialThreat(x.Player)).OrderByDescending(x => x).Take(4).DefaultIfEmpty(0).Average();
        void Add(string section, string name, string value, string reason) => list.Add(new Instruction(section, name, value, reason));
        string F(double v) => v.ToString("0.0");

        // Zihniyet
        Add(Mentality, "Zihniyet", ca >= 15 ? "Aşırı Hücum Ağırlıklı" : ca >= 10 ? "Hücum Ağırlıklı" : ca >= 4 ? "Pozitif Futbol" : ca <= -15 ? "Aşırı Savunma Ağırlıklı" : ca <= -10 ? "Savunma Ağırlıklı" : ca <= -4 ? "Temkinli" : "Dengeli",
            $"ilk 11'lerin CA farkı {(ca >= 0 ? "+" : "")}{ca:0}");

        // Topa sahipken
        double runGap = myAttSpeed - thDefSpeed;
        Add(InPos, "Pas Anlayışı", runGap >= 2 ? "Dikine Uzun Pas" : myMidPass >= 14 && thEngine <= 12.5 ? "Kısa Pas" : ca <= -8 ? "Dikine Uzun Pas" : "Standart",
            runGap >= 2 ? $"forvetlerin rakip savunmadan {F(runGap)} hızlı" : myMidPass >= 14 && thEngine <= 12.5 ? $"orta sahan topu iyi kullanıyor ({F(myMidPass)}), rakip orta saha yorulur" : ca <= -8 ? "güçlü rakibe karşı hızlı ve direkt" : "belirgin bir üstünlük yok");
        Add(InPos, "Tempo", myEngine - thEngine >= 2 ? "Yüksek" : ca <= -8 ? "Düşük" : "Standart",
            myEngine - thEngine >= 2 ? $"takımın daha dayanıklı ({F(myEngine)} - {F(thEngine)})" : ca <= -8 ? "topu tutup ritmi düşür" : "dayanıklılık yakın");
        bool flankWeak = Math.Min(thLeftDef, thRightDef) <= 11.5 || (thCbAir <= 12 && myCross >= 13);
        Add(InPos, "Hücum Genişliği", flankWeak && myWide.Count >= 2 ? "Geniş Alan" : thCentreDef + 1 < Math.Min(thLeftDef, thRightDef) ? "Dar Alan" : "Standart",
            flankWeak ? "rakibin kanat savunması ya da hava topu zayıf" : thCentreDef + 1 < Math.Min(thLeftDef, thRightDef) ? $"rakibin merkezi daha zayıf ({F(thCentreDef)})" : "kanat ve merkez dengeli");
        Add(InPos, "Hücum Geçişi", ca <= -4 || (myAttSpeed >= 14 && thDefSpeed <= 12.5) ? "Kontratak" : ca >= 8 ? "Dağılımı Koru" : "Standart",
            ca <= -4 ? "rakip daha güçlü, top kazanınca hızla çık" : myAttSpeed >= 14 && thDefSpeed <= 12.5 ? "hızlı forvetler, yavaş savunma" : ca >= 8 ? "üstünsün, topu kaybetmeden yerleş" : "denk güçler");
        Add(InPos, "Maç İçindeki Serbestlik", myCreative >= 14 ? "Daha Yaratıcı" : myCreative <= 10.5 ? "Daha Disiplinli" : "Dengeli",
            $"hücum ve orta sahanın Özel Yetenek/Vizyon ort. {F(myCreative)}");
        Add(InPos, "Sabır", thCbAir <= 12 && myCross >= 12.5 ? "Fazla Bekletmeden Orta Aç" : thMark >= 15 ? "Rakip Ceza Alanına Paslaşarak Gir" : "Standart",
            thCbAir <= 12 && myCross >= 12.5 ? $"rakip stoperler havada zayıf ({F(thCbAir)})" : thMark >= 15 ? $"rakip savunma iyi organize ({F(thMark)}), sabırla aç" : "-");
        Add(InPos, "Uzaktan Şutlar", myLong >= 14 || thGkHands <= 11.5 ? "Cesaretlendir" : myLong <= 10 ? "Vazgeçir" : "Dengeli",
            myLong >= 14 ? $"uzaktan şut ort. {F(myLong)}" : thGkHands <= 11.5 ? $"rakip kaleci topu tutmakta zayıf ({F(thGkHands)})" : myLong <= 10 ? $"uzaktan şut ort. düşük ({F(myLong)})" : "-");
        Add(InPos, "Orta Açış Şekli", myAttAir - thCbAir >= 2 || thGkAir <= 11.5 ? "Havadan Orta Yap" : thCbAir >= 15 ? "Yerden Orta Yap" : "Dengeli",
            myAttAir - thCbAir >= 2 ? $"forvetlerin havada {F(myAttAir - thCbAir)} üstün" : thGkAir <= 11.5 ? "rakip kaleci havada zayıf" : thCbAir >= 15 ? $"rakip stoperler havada güçlü ({F(thCbAir)})" : "-");
        Add(InPos, "Dripling", myDribble >= 15 && thDefTackle <= 13 ? "Teşvik et" : myDribble <= 10.5 ? "Vazgeçir" : "Dengeli",
            $"hücumcuların Dripling ort. {F(myDribble)}, rakip savunmanın Top Kapma/Markaj ort. {F(thDefTackle)}");
        string side = thLeft.Count == 0 || thRight.Count == 0 ? "Dengeli"
            : Math.Abs(thLeftDef - thRightDef) < 1 ? (Math.Max(thLeftDef, thRightDef) <= 12 ? "Her İki Kanat" : "Dengeli")
            : thLeftDef < thRightDef ? "Sağ" : "Sol";
        string sideReason = side switch
        {
            "Sağ" => $"rakibin sol beki daha zayıf ({F(thLeftDef)} - {F(thRightDef)}); onun karşısı bizim sağımız",
            "Sol" => $"rakibin sağ beki daha zayıf ({F(thRightDef)} - {F(thLeftDef)}); onun karşısı bizim solumuz",
            "Her İki Kanat" => "rakibin iki beki de zayıf",
            _ => "bekler arasında belirgin fark yok",
        };
        Add(InPos, "Oynanacak Bölge", side == "Dengeli" && thCentreDef + 1 < Math.Min(thLeftDef, thRightDef) ? "Orta" : side,
            side == "Dengeli" && thCentreDef + 1 < Math.Min(thLeftDef, thRightDef) ? $"rakibin merkezi daha zayıf ({F(thCentreDef)})" : sideReason);
        Add(InPos, "Destek Koşuları", side, sideReason);
        Add(InPos, "Pas Karşılama", myAttSpeed >= 14 && thDefSpeed <= 12.5 ? "Koşu Yoluna Pas Yap" : thDefSpeed >= 15 ? "Ayağa Pas Ver" : "Dengeli",
            myAttSpeed >= 14 && thDefSpeed <= 12.5 ? "hızlı forvet, yavaş savunma" : thDefSpeed >= 15 ? "rakip savunma hızlı, boşluğa atılan toplar kesilir" : "-");
        Add(InPos, "Oyun Kurulumu Stratejisi", thPress >= 14 && myBuild >= 13 ? "Presi Paslaşarak Kır" : thPress >= 14 || myBuild <= 10.5 ? "Presi Uzun Topla Kır" : "Dengeli",
            thPress >= 14 ? $"rakip forvetler çok pres yapar ({F(thPress)}), stoper ve kalecinin pas ort. {F(myBuild)}" : myBuild <= 10.5 ? $"stoper ve kaleci topla zayıf ({F(myBuild)})" : "-");
        var myStriker = mine.Eleven.Where(x => x.Position == ST).Select(x => x.Player).OrderByDescending(Air).FirstOrDefault();
        Add(InPos, "Kalecinin Topu Oyuna Sokması", myStriker is not null && Air(myStriker) >= 15 && thCbAir <= 13 ? "Pivot Santrafor"
                : myBuild >= 13 && thPress < 14 ? "Stoperler" : A(myWide, P, Ac) >= 15 ? "Kanatlar" : "Dengeli",
            myStriker is not null && Air(myStriker) >= 15 && thCbAir <= 13 ? $"{myStriker.DisplayName} havada üstün" : myBuild >= 13 && thPress < 14 ? "stoperler topla iyi, rakip az pres yapar" : A(myWide, P, Ac) >= 15 ? "kanatların çok hızlı" : "-");
        bool counter = ca <= -4 || (myAttSpeed >= 14 && thDefSpeed <= 12.5);
        Add(InPos, "Kalecinin Topu Oyuna Sokması (Hız)", counter ? "Topu Hızlıca Elden Çıkar" : ca >= 8 ? "Tempoyu Düşür" : "Dengeli",
            counter ? "top kalecideyken hızlı kontra" : ca >= 8 ? "üstünsün, oyunu sakinleştir ve yerleş" : "-");
        Add(InPos, "Duran Top Kazanmaya Çalış", ourSetPiece - theirSetPiece >= 1 ? "Duran Top Kazan" : "Top Oyun İçinde Kalsın",
            $"hava topu gücü (en iyi 4): biz {F(ourSetPiece)} - rakip {F(theirSetPiece)}");
        var longThrow = mine.Eleven.Select(x => x.Player).Where(p => p.Attribute(PlayerAttribute.LongThrows) >= 15).OrderByDescending(p => p.Attribute(PlayerAttribute.LongThrows)).FirstOrDefault();
        Add(InPos, "Aut Atışları", longThrow is not null && ourSetPiece >= theirSetPiece ? "Uzun" : "Karışık",
            longThrow is not null ? $"{longThrow.DisplayName} uzun taç atar ({longThrow.Attribute(PlayerAttribute.LongThrows)})" : "uzun taç atan yok");
        Add(InPos, "Zaman Geçirme", "Standart", "öne geçince Daha Sık, geride kalınca Daha Seyrek yap");

        // Top rakipteyken
        double defGap = thAttSpeed - myDefSpeed;
        bool highPress = thBuild <= 11.5 && myEngine >= 12.5;
        string pressLine = highPress ? "Önde Pres" : ca <= -8 && defGap >= 1 ? "Derinde Pres" : "Orta Bölgede Pres";
        Add(OutPos, "Baskı Hattı", pressLine,
            highPress ? $"rakip geriden topla zayıf ({F(thBuild)}), takımın yeterince koşar" : pressLine == "Derinde Pres" ? "güçlü ve hızlı rakibe karşı alan verme" : $"rakibin oyun kurma ort. {F(thBuild)}");
        string line = defGap >= 4 ? "Çok Geride" : defGap >= 2.5 ? "Geride" : defGap <= -2 && pressLine != "Derinde Pres" ? "Önde" : "Standart";
        Add(OutPos, "Savunma Hattı", line, $"rakip forvetlerin hızı {F(thAttSpeed)}, savunmanınki {F(myDefSpeed)}");
        Add(OutPos, "Savunma Hattı Hareketliliği", line is "Önde" ? "Daha Sık Önde Savun" : line is "Geride" or "Çok Geride" ? "Daha Sık Geriye Yaslan" : "Dengeli",
            line is "Önde" ? "savunman hızlı, çizgiyi önde tut" : line is "Geride" or "Çok Geride" ? "arkada boşluk bırakma" : "-");
        Add(OutPos, "Pres Şiddeti", highPress ? "Yüksek Şiddetli" : myEngine <= 11 ? "Düşük Şiddetli" : thMidPass >= 15 && thAttDribble >= 15 ? "Standart" : "Standart",
            highPress ? "rakip baskıda top kaybeder" : myEngine <= 11 ? $"takımın dayanıklılığı düşük ({F(myEngine)})" : "-");
        Add(OutPos, "Savunma Geçişi", myEngine >= 13 && thBuild <= 12.5 ? "Karşı Pres" : defGap >= 2 || ca <= -6 ? "Kademeye Dön" : "Standart",
            myEngine >= 13 && thBuild <= 12.5 ? "top kaybında hemen bas, rakip baskıda zorlanır" : defGap >= 2 ? "rakibin hızlı kontrasına karşı hemen yerleş" : ca <= -6 ? "güçlü rakibe karşı önce yerleş" : "-");
        Add(OutPos, "Topa Müdahale Ederken", thAttDribble >= 15 ? "Ayakta Savun" : A(myDef, PlayerAttribute.Tackling) >= 15 && thAttDribble <= 12 ? "Topa Dal" : "Standart",
            thAttDribble >= 15 ? $"rakip hücumcular çalımcı ({F(thAttDribble)})" : A(myDef, PlayerAttribute.Tackling) >= 15 && thAttDribble <= 12 ? "savunman top kapmada iyi, rakip çalımda zayıf" : "-");
        double thBackPass = A(thCb.Concat(thGk).ToList(), PlayerAttribute.Passing, PlayerAttribute.Composure);
        Add(OutPos, "Kaleci Top Dağıtımı - Kısa", thBackPass <= 12 && myEngine >= 12 ? "Evet" : "Hayır",
            thBackPass <= 12 && myEngine >= 12 ? $"rakibin stoper ve kalecisi topla zayıf ({F(thBackPass)}); kaleci top tutarken bas, uzun topa ya da riskli pasa zorla"
                : $"rakibin stoper ve kalecisi topla iyi ({F(thBackPass)}); pres boşluk verir, yerleşip bekle");
        Add(OutPos, "Pres Odağı", thWidePass + 1 < thMidPass ? "Rakibi Kanatlardan Oynamaya Zorla" : thMidPass + 1 < thWidePass ? "Rakibi Merkezden Oynamaya Zorla" : "Dengeli",
            thWidePass + 1 < thMidPass ? $"rakibin merkezi topu daha iyi kullanıyor ({F(thMidPass)} - kanat {F(thWidePass)})" : thMidPass + 1 < thWidePass ? $"rakibin kanatları daha tehlikeli ({F(thWidePass)} - merkez {F(thMidPass)})" : "-");
        Add(OutPos, "Rakibe Orta Fırsatı", thAttAir >= 14 || thCross >= 14 ? "Ortaları Engelle" : thAttAir <= 11.5 && myCbAir >= 14 ? "Rakibin Orta Yapmasına İzin Ver" : "Dengeli",
            thAttAir >= 14 ? $"rakip forvetler havada güçlü ({F(thAttAir)})" : thCross >= 14 ? $"rakibin ortaları iyi ({F(thCross)})" : thAttAir <= 11.5 && myCbAir >= 14 ? "rakip havada zayıf, stoperlerin güçlü" : "-");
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

    // Starting values for FM27's ready-made systems as this assistant sets them; the game's own preset can differ in detail.
    static readonly Dictionary<string, Dictionary<string, string>> Systems = new()
    {
        ["Topa Sahip Ol"] = new() { ["Zihniyet"] = "Pozitif Futbol", ["Pas Anlayışı"] = "Kısa Pas", ["Tempo"] = "Düşük", ["Hücum Geçişi"] = "Dağılımı Koru",
            ["Sabır"] = "Rakip Ceza Alanına Paslaşarak Gir", ["Uzaktan Şutlar"] = "Vazgeçir", ["Pas Karşılama"] = "Ayağa Pas Ver",
            ["Oyun Kurulumu Stratejisi"] = "Presi Paslaşarak Kır", ["Aut Atışları"] = "Kısa", ["Kalecinin Topu Oyuna Sokması"] = "Stoperler",
            ["Kalecinin Topu Oyuna Sokması (Hız)"] = "Tempoyu Düşür", ["Savunma Hattı"] = "Önde", ["Savunma Geçişi"] = "Karşı Pres" },
        ["Gegenpress"] = new() { ["Zihniyet"] = "Hücum Ağırlıklı", ["Tempo"] = "Yüksek", ["Hücum Geçişi"] = "Kontratak", ["Pas Karşılama"] = "Koşu Yoluna Pas Yap",
            ["Baskı Hattı"] = "Önde Pres", ["Savunma Hattı"] = "Çok Önde", ["Savunma Hattı Hareketliliği"] = "Daha Sık Önde Savun",
            ["Pres Şiddeti"] = "Çok Şiddetli", ["Savunma Geçişi"] = "Karşı Pres", ["Topa Müdahale Ederken"] = "Topa Dal", ["Kaleci Top Dağıtımı - Kısa"] = "Evet" },
        ["Dikey Tiki-Taka"] = new() { ["Zihniyet"] = "Pozitif Futbol", ["Pas Anlayışı"] = "Kısa Pas", ["Tempo"] = "Yüksek", ["Hücum Genişliği"] = "Dar Alan",
            ["Hücum Geçişi"] = "Kontratak", ["Pas Karşılama"] = "Koşu Yoluna Pas Yap", ["Oyun Kurulumu Stratejisi"] = "Presi Paslaşarak Kır",
            ["Savunma Hattı"] = "Önde", ["Pres Şiddeti"] = "Yüksek Şiddetli", ["Savunma Geçişi"] = "Karşı Pres" },
        ["Kanat Oyunu"] = new() { ["Zihniyet"] = "Pozitif Futbol", ["Hücum Genişliği"] = "Çok Geniş Alan", ["Sabır"] = "Fazla Bekletmeden Orta Aç",
            ["Orta Açış Şekli"] = "Havadan Orta Yap", ["Dripling"] = "Teşvik et", ["Oynanacak Bölge"] = "Her İki Kanat", ["Destek Koşuları"] = "Her İki Kanat",
            ["Kalecinin Topu Oyuna Sokması"] = "Kanatlar" },
        ["Uzun Top"] = new() { ["Zihniyet"] = "Dengeli", ["Pas Anlayışı"] = "Dikine Uzun Pas", ["Tempo"] = "Yüksek", ["Hücum Genişliği"] = "Geniş Alan",
            ["Oyun Kurulumu Stratejisi"] = "Presi Uzun Topla Kır", ["Kalecinin Topu Oyuna Sokması"] = "Pivot Santrafor", ["Aut Atışları"] = "Uzun",
            ["Duran Top Kazanmaya Çalış"] = "Duran Top Kazan", ["Orta Açış Şekli"] = "Havadan Orta Yap", ["Savunma Hattı"] = "Geride", ["Savunma Geçişi"] = "Kademeye Dön" },
        ["Akıcı Kontra Atak"] = new() { ["Zihniyet"] = "Dengeli", ["Tempo"] = "Yüksek", ["Hücum Geçişi"] = "Kontratak", ["Pas Karşılama"] = "Koşu Yoluna Pas Yap",
            ["Maç İçindeki Serbestlik"] = "Daha Yaratıcı", ["Savunma Hattı"] = "Geride", ["Savunma Geçişi"] = "Kademeye Dön",
            ["Kalecinin Topu Oyuna Sokması (Hız)"] = "Topu Hızlıca Elden Çıkar" },
        ["Hızlı Kontra Atak"] = new() { ["Zihniyet"] = "Temkinli", ["Pas Anlayışı"] = "Dikine Uzun Pas", ["Tempo"] = "Daha Yüksek", ["Hücum Geçişi"] = "Kontratak",
            ["Pas Karşılama"] = "Koşu Yoluna Pas Yap", ["Oyun Kurulumu Stratejisi"] = "Presi Uzun Topla Kır", ["Baskı Hattı"] = "Derinde Pres",
            ["Savunma Hattı"] = "Geride", ["Savunma Hattı Hareketliliği"] = "Daha Sık Geriye Yaslan", ["Savunma Geçişi"] = "Kademeye Dön",
            ["Kalecinin Topu Oyuna Sokması (Hız)"] = "Topu Hızlıca Elden Çıkar" },
        ["Catenaccio"] = new() { ["Zihniyet"] = "Temkinli", ["Tempo"] = "Düşük", ["Hücum Genişliği"] = "Dar Alan", ["Hücum Geçişi"] = "Kontratak",
            ["Maç İçindeki Serbestlik"] = "Daha Disiplinli", ["Baskı Hattı"] = "Derinde Pres", ["Savunma Hattı"] = "Çok Geride",
            ["Savunma Hattı Hareketliliği"] = "Daha Sık Geriye Yaslan", ["Pres Şiddeti"] = "Düşük Şiddetli", ["Savunma Geçişi"] = "Kademeye Dön",
            ["Topa Müdahale Ederken"] = "Ayakta Savun", ["Rakibe Orta Fırsatı"] = "Ortaları Engelle", ["Pres Odağı"] = "Rakibi Kanatlardan Oynamaya Zorla" },
    };

    /// <summary>The ready-made system that suits our best eleven, with its instructions.</summary>
    static (string System, List<string> Reasons, List<Instruction> Values) MainTactic(Squad mine)
    {
        List<(PlayerRecord Player, PlayerPosition Position)> Of(Func<PlayerPosition, bool> f) => mine.Eleven.Where(x => f(x.Position)).ToList();
        double A(List<(PlayerRecord Player, PlayerPosition Position)> l, params PlayerAttribute[] a) => l.Count == 0 ? 10 : Avg(l, a);
        var def = Of(p => LineOf(p) == Line.Defence); var mid = Of(p => LineOf(p) == Line.Midfield || p == AMC);
        var att = Of(p => LineOf(p) == Line.Attack); var outfield = Of(p => p != GK);
        var wide = Of(p => p is AML or AMR or ML or MR or WBL or WBR); var strikers = Of(p => p == ST);
        double pass = A(mid.Concat(att).ToList(), PlayerAttribute.Passing, PlayerAttribute.FirstTouch, PlayerAttribute.Technique, PlayerAttribute.Composure, PlayerAttribute.Vision);
        double defPass = A(def, PlayerAttribute.Passing, PlayerAttribute.Composure);
        double engine = A(outfield, PlayerAttribute.Stamina, PlayerAttribute.WorkRate, PlayerAttribute.Teamwork);
        double press = A(mid.Concat(att).ToList(), PlayerAttribute.Aggression, PlayerAttribute.WorkRate, PlayerAttribute.Acceleration);
        double attSpeed = A(att, PlayerAttribute.Pace, PlayerAttribute.Acceleration);
        double defSpeed = A(def, PlayerAttribute.Pace, PlayerAttribute.Acceleration);
        double wideCross = A(wide.Count > 0 ? wide : att, PlayerAttribute.Crossing, PlayerAttribute.Dribbling);
        double stAir = A(strikers.Count > 0 ? strikers : att, PlayerAttribute.Heading, PlayerAttribute.JumpingReach, PlayerAttribute.Strength);
        double defOrg = A(def, PlayerAttribute.Marking, PlayerAttribute.Positioning, PlayerAttribute.Concentration);
        double ca = mine.Eleven.Count == 0 ? 130 : mine.Eleven.Average(x => (double)x.Player.CurrentAbility);
        double strong = ca >= 150 ? 0.6 : ca >= 140 ? 0.3 : 0, weak = ca <= 120 ? 0.6 : ca <= 130 ? 0.3 : 0;
        var scores = new Dictionary<string, (double Score, string Why)>
        {
            ["Topa Sahip Ol"] = ((pass + defPass) / 2 + strong, $"topla oynama ort. {pass:0.0}, defansın pası {defPass:0.0}"),
            ["Gegenpress"] = ((engine + press) / 2 + (defSpeed >= 13 ? 0.4 : -0.4) + strong / 2, $"koşu/çalışkanlık {engine:0.0}, pres gücü {press:0.0}, savunma hızı {defSpeed:0.0}"),
            ["Dikey Tiki-Taka"] = ((pass + attSpeed) / 2 - 0.3, $"topla oynama {pass:0.0}, hücum hızı {attSpeed:0.0}"),
            ["Kanat Oyunu"] = ((wideCross + stAir) / 2 - 0.3, $"kanatların orta/çalım {wideCross:0.0}, forvetin hava/güç {stAir:0.0}"),
            ["Uzun Top"] = (stAir - 1.2 + weak / 2, $"forvetin hava/güç {stAir:0.0}"),
            ["Akıcı Kontra Atak"] = ((attSpeed + pass) / 2 - 0.6 + weak / 2, $"hücum hızı {attSpeed:0.0}, topla oynama {pass:0.0}"),
            ["Hızlı Kontra Atak"] = ((attSpeed + engine) / 2 - 0.6 + weak, $"hücum hızı {attSpeed:0.0}, koşu {engine:0.0}"),
            ["Catenaccio"] = ((defOrg + engine) / 2 - 1.2 + weak, $"savunma organizasyonu {defOrg:0.0}"),
        };
        var ranked = scores.OrderByDescending(x => x.Value.Score).ToList();
        string system = ranked[0].Key;
        var reasons = new List<string> { $"neden {system}: {ranked[0].Value.Why}", $"ardından: {string.Join(", ", ranked.Skip(1).Take(2).Select(x => x.Key))}" };
        var preset = Systems[system];
        var values = new List<Instruction> { new("Zihniyet", "Zihniyet", preset.GetValueOrDefault("Zihniyet", "Dengeli"), system) };
        foreach (var (section, name, neutral) in InstructionKeys)
            values.Add(new Instruction(section, name, preset.GetValueOrDefault(name, neutral), preset.ContainsKey(name) ? system : "-"));
        return (system, reasons, values);
    }

    sealed record RoleItem(PhaseRole? Role, string Text)
    {
        public override string ToString() => Text;
    }

    static readonly HashSet<string> InsideWideRoles = ["InsideForward", "InsideWinger", "PlaymakingWinger"];
    static readonly HashSet<string> TrueWideRoles = ["Winger", "WideForward", "WideMidfielder"];

    static bool IsWideAttack(PlayerPosition p) => p is AML or AMR or ML or MR;

    /// <summary>Adjusts team instructions to the in-possession roles chosen in the line-ups.</summary>
    static void ApplyRoles(List<Instruction> list, Squad mine, Dictionary<int, PhaseRole> myRoles, Squad? theirs, Dictionary<int, PhaseRole>? theirRoles)
    {
        string? Get(string name) => list.FirstOrDefault(x => x.Name == name)?.Value;
        void Set(string name, string value, string reason)
        {
            int i = list.FindIndex(x => x.Name == name);
            if (i >= 0) list[i] = list[i] with { Value = value, Reason = reason };
        }
        string? RoleOf(PlayerRecord p, Dictionary<int, PhaseRole>? roles) => p.Id is { } id && roles is not null && roles.TryGetValue(id, out var r) ? r.Id : null;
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
        var strikers = mine.Eleven.Where(x => x.Position == ST).Select(x => (x.Player, Role: RoleOf(x.Player, myRoles))).ToList();
        if (strikers.FirstOrDefault(x => x.Role == "TargetForward") is { Player: not null } target)
        {
            if (Get("Kalecinin Topu Oyuna Sokması") is "Dengeli") Set("Kalecinin Topu Oyuna Sokması", "Pivot Santrafor", $"{target.Player.DisplayName} Pivot Santrafor rolünde");
            if (Get("Orta Açış Şekli") is "Dengeli" && inside < outside + 1) Set("Orta Açış Şekli", "Havadan Orta Yap", $"{target.Player.DisplayName} Pivot Santrafor rolünde");
        }
        if (strikers.Any(x => x.Role is "ChannelForward" or "Poacher") && Get("Pas Karşılama") is "Dengeli")
            Set("Pas Karşılama", "Koşu Yoluna Pas Yap", "forvetin derine koşan bir rolde");
        if (strikers.Any(x => x.Role is "FalseNine" or "DeepLyingForward") && Get("Pas Anlayışı") is "Dikine Uzun Pas" or "İleri Şişir")
            Set("Pas Anlayışı", "Standart", "forvetin geriye gelip oyuna katılan bir rolde, uzun top ona uymaz");
        // Bekler
        List<(PlayerRecord Player, PlayerPosition Position, string? Role)> At(Squad sq, Dictionary<int, PhaseRole>? roles, Func<PlayerPosition, bool> f) =>
            sq.Eleven.Where(x => f(x.Position)).Select(x => (x.Player, x.Position, RoleOf(x.Player, roles))).ToList();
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

        // Orta saha
        var mids = At(mine, myRoles, p => LineOf(p) == Line.Midfield || p == AMC);
        int playmakers = mids.Count(x => x.Role is "DeepLyingPlaymaker" or "MidfieldPlaymaker" or "AdvancedPlaymaker" or "BoxToBoxPlaymaker" or "HalfBack");
        int runners = mids.Count(x => x.Role is "BoxToBoxMidfielder" or "ChannelMidfielder" or "AttackingMidfielder" or "SecondStriker" or "FreeRole");
        if (playmakers > 0)
        {
            if (Get("Oyun Kurulumu Stratejisi") is "Dengeli") Set("Oyun Kurulumu Stratejisi", "Presi Paslaşarak Kır", "orta sahada oyun kurucu rol var");
            if (Get("Pas Anlayışı") is "İleri Şişir") Set("Pas Anlayışı", "Dikine Uzun Pas", "oyun kurucunu oyun dışı bırakma");
        }
        if (mids.Any(x => x.Role == "HalfBack") && Get("Kalecinin Topu Oyuna Sokması") is "Dengeli")
            Set("Kalecinin Topu Oyuna Sokması", "Stoperler", "Gizli Libero stoperlerin arasına düşüp üçlü kurar");
        if (runners >= 2 && Get("Sabır") is "Rakip Ceza Alanına Paslaşarak Gir")
            Set("Sabır", "Standart", "orta sahan ceza sahasına koşan rollerde; aşırı paslaşma koşuları boşa çıkarır");
        if (playmakers == 0 && runners >= 2 && Get("Hücum Geçişi") is "Standart")
            Set("Hücum Geçişi", "Kontratak", "oyun kurucu yok, koşan orta sahalar geçişte etkili");

        // Stoper ve kaleci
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

        if (theirs is null || theirRoles is null) return;
        var theirMids = At(theirs, theirRoles, p => LineOf(p) == Line.Midfield || p == AMC);
        var theirPlaymaker = theirMids.FirstOrDefault(x => x.Role is "DeepLyingPlaymaker" or "MidfieldPlaymaker" or "AdvancedPlaymaker" or "BoxToBoxPlaymaker" or "HalfBack");
        if (theirPlaymaker.Player is not null && Get("Pres Odağı") is "Dengeli")
            Set("Pres Odağı", "Rakibi Kanatlardan Oynamaya Zorla", $"rakibin oyun kurucusu {theirPlaymaker.Player.DisplayName} merkezde; oyunu kanada it");
        var theirBacks = At(theirs, theirRoles, p => IsFullBack(p));
        if (theirBacks.Count(x => x.Role is "WingBack" or "AdvancedWingBack" or "PlaymakingWingBack") >= 2 && Get("Hücum Geçişi") is "Standart" or "Dağılımı Koru")
            Set("Hücum Geçişi", "Kontratak", "rakip bekler hücuma çıkan rollerde, arkalarında boşluk kalır");
        // A counter-attacking transition and a keeper who slows the game down pull against each other.
        if (Get("Hücum Geçişi") is "Kontratak" && Get("Kalecinin Topu Oyuna Sokması (Hız)") is "Tempoyu Düşür")
            Set("Kalecinin Topu Oyuna Sokması (Hız)", "Topu Hızlıca Elden Çıkar", "kontratak seçildi; kaleci topu hızlı oyuna soksun");
        var theirWide = theirs.Eleven.Where(x => IsWideAttack(x.Position)).Select(x => RoleOf(x.Player, theirRoles)).Where(x => x is not null).ToList();
        int thInside = theirWide.Count(x => InsideWideRoles.Contains(x!)), thOutside = theirWide.Count(x => TrueWideRoles.Contains(x!));
        if (thInside > thOutside && Get("Pres Odağı") is "Dengeli")
            Set("Pres Odağı", "Rakibi Kanatlardan Oynamaya Zorla", "rakip kanatları içe kat eden rollerde, onları çizgiye it");
        if (thOutside > thInside && Get("Rakibe Orta Fırsatı") is "Dengeli")
            Set("Rakibe Orta Fırsatı", "Ortaları Engelle", "rakip kanatlar çizgide oynayıp orta yapan rollerde");
    }

    static List<string> TacticAdvice(Squad mine, Squad theirs)
    {
        var advice = new List<string>();
        var myDef = mine.Eleven.Where(x => LineOf(x.Position) == Line.Defence).ToList();
        var theirAtt = theirs.Eleven.Where(x => LineOf(x.Position) == Line.Attack).ToList();
        var theirDef = theirs.Eleven.Where(x => LineOf(x.Position) == Line.Defence).ToList();
        var myAtt = mine.Eleven.Where(x => LineOf(x.Position) == Line.Attack).ToList();
        var theirMid = theirs.Eleven.Where(x => LineOf(x.Position) == Line.Midfield).ToList();
        var myMid = mine.Eleven.Where(x => LineOf(x.Position) == Line.Midfield).ToList();
        var theirFull = theirDef.Where(x => IsFullBack(x.Position)).ToList();

        double ca = mine.Eleven.Count > 0 && theirs.Eleven.Count > 0
            ? mine.Eleven.Average(x => (double)x.Player.CurrentAbility) - theirs.Eleven.Average(x => (double)x.Player.CurrentAbility) : 0;
        advice.Add(ca >= 8 ? $"Zihniyet: hücumcu/pozitif. Takımın ortalamada {ca:0} CA güçlü, oyunu sen yönet."
            : ca <= -8 ? $"Zihniyet: dengeli-temkinli ve kontra. Rakip ortalamada {-ca:0} CA güçlü; derin blok, hızlı geçiş."
            : "Zihniyet: dengeli. Güçler yakın; maçı küçük farklar belirler.");

        if (myDef.Count > 0 && theirAtt.Count > 0)
        {
            double gap = Avg(theirAtt, PlayerAttribute.Pace, PlayerAttribute.Acceleration) - Avg(myDef, PlayerAttribute.Pace, PlayerAttribute.Acceleration);
            advice.Add(gap >= 2 ? $"Savunma çizgisi: daha derin. Rakip forvetler {gap:0.0} puan hızlı, arkada boşluk bırakma."
                : gap <= -2 ? "Savunma çizgisi: daha yüksek. Savunman rakip forvetlerden hızlı, alanı daralt."
                : "Savunma çizgisi: standart.");
        }
        if (theirDef.Count > 0)
        {
            double calm = Avg(theirDef.Concat(theirMid), PlayerAttribute.Composure, PlayerAttribute.Decisions, PlayerAttribute.Passing);
            advice.Add(calm <= 11 ? $"Pres: yüksek ve yoğun. Rakibin savunma ve orta sahası topla zayıf (ort. {calm:0.0})."
                : calm >= 14.5 ? $"Pres: orta blok. Rakip topu iyi kullanıyor (ort. {calm:0.0}); önde pres boşluk verir, pas yollarını kapat."
                : "Pres: standart, fırsat oldukça önde bas.");
        }
        if (theirFull.Count > 0 && theirMid.Count > 0)
        {
            double flank = Avg(theirFull, PlayerAttribute.Marking, PlayerAttribute.Positioning, PlayerAttribute.Tackling);
            double centre = Avg(theirMid, PlayerAttribute.Tackling, PlayerAttribute.Anticipation, PlayerAttribute.Positioning);
            advice.Add(flank + 1 < centre ? $"Hücum yönü: kanatlar. Rakip bekler savunmada daha zayıf ({flank:0.0}), kanatlardan yüklen."
                : centre + 1 < flank ? $"Hücum yönü: merkez. Rakip orta saha savunmada zayıf ({centre:0.0}), aradan ve merkezden oyna."
                : "Hücum yönü: dengeli.");
        }
        if (myAtt.Count > 0 && theirDef.Count > 0)
        {
            double speed = Avg(myAtt, PlayerAttribute.Pace, PlayerAttribute.Acceleration) - Avg(theirDef, PlayerAttribute.Pace, PlayerAttribute.Acceleration);
            double air = Avg(myAtt, PlayerAttribute.Heading, PlayerAttribute.JumpingReach) - Avg(theirDef, PlayerAttribute.Heading, PlayerAttribute.JumpingReach);
            if (speed >= 2) advice.Add($"Pas stili: daha direkt, savunma arkasına top. Forvetlerin {speed:0.0} puan hızlı.");
            if (air >= 2) advice.Add($"Orta: bol ve erken orta. Forvetlerin havada {air:0.0} puan üstün.");
            if (speed < 2 && air < 2) advice.Add("Pas stili: kısa ve sabırlı; bireysel üstünlük az, kombinasyonla aç.");
        }
        if (theirMid.Count > 0 && myMid.Count > 0)
        {
            double engine = Avg(myMid, PlayerAttribute.Stamina, PlayerAttribute.WorkRate) - Avg(theirMid, PlayerAttribute.Stamina, PlayerAttribute.WorkRate);
            advice.Add(engine >= 2 ? "Tempo: yüksek. Orta sahan rakipten daha dayanıklı, onları yor."
                : engine <= -2 ? "Tempo: kontrollü. Rakip orta saha daha dayanıklı; topu tut, ikinci yarı oyuncu değiştir."
                : "Tempo: standart.");
        }
        return advice;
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
                b.Click += (_, _) => { search.Text = name; found.SelectedIndex = foundClubs.FindIndex(c => c.Address == club.Address); };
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
                        var t = DevText(cells[c], c == cells.Length - 1 ? 12 : 12.5,
                            head ? DevPurple : c == cells.Length - 2 && cells.Length > 2 ? DevGreen : c == 0 ? UiKit.TextMuted : UiKit.TextSecondary, head || (c == cells.Length - 2 && cells.Length > 2));
                        t.Margin = new Thickness(0, 2, 8, 2);
                        Grid.SetRow(t, r); Grid.SetColumn(t, c);
                        table.Children.Add(t);
                    }
                    r++;
                }
                return table;
            }

            var main = new StackPanel { Spacing = 6 };
            reportText.AppendLine().AppendLine("ANA TAKTİK (SEZON BOYU)");
            string mentality = mainValues[0].Value;
            main.Children.Add(DevText($"Oyun sistemi: {system}  ·  Zihniyet: {mentality}  ·  Diziliş: {mainPlan.Formation.Name} (uyum {mainPlan.Fit:0.0}/100)", 15, DevGreen, true));
            reportText.AppendLine($"Oyun sistemi: {system} · Zihniyet: {mentality} · Diziliş: {mainPlan.Formation.Name}");
            foreach (var r in systemReasons) { main.Children.Add(DevText(r, 12.5, UiKit.TextMuted)); reportText.AppendLine(r); }
            main.Children.Add(DevText("Senin seçtiğin 11, diziliş ve rollerle hesaplandı.", 12.5, UiKit.TextMuted));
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
                main.Children.Add(InstructionTable(new[] { new[] { "Talimat", "Değer" } }.Concat(changed.Select(v => new[] { v.Name, v.Value })), "260,*"));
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
            if (bestPlan.Formation == mainPlan.Formation || bestPlan.Score < mainForMatch.Score + 1.5)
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
            var matchValues = TeamInstructions(my, their);
            ApplyRoles(matchValues, my, myRoles, their, theirRoles);
            var deltas = new List<string[]>();
            var deltaValues = new Dictionary<string, Instruction>();
            foreach (var ins in matchValues)
            {
                string baseValue = mainValues.FirstOrDefault(v => v.Name == ins.Name)?.Value ?? NeutralOf(ins.Name);
                bool neutralAdvice = ins.Value == NeutralOf(ins.Name) && ins.Name != "Zihniyet";
                if (ins.Value == baseValue || neutralAdvice) continue;
                deltas.Add([ins.Name, baseValue, ins.Value, ins.Reason]);
                deltaValues[ins.Name] = ins;
                reportText.AppendLine($"- {ins.Name}: {baseValue} → {ins.Value} ({ins.Reason})");
            }
            if (deltas.Count == 0)
                matchCard.Children.Add(DevText("Talimatlar: ana taktik bu rakibe uygun, değişiklik gerekmiyor.", 13, UiKit.TextSecondary));
            else
            {
                matchCard.Children.Add(DevText($"Ana taktikten değiştirmen gerekenler ({deltas.Count}):", 14, DevPurple, true));
                matchCard.Children.Add(InstructionTable(new[] { new[] { "Talimat", "Ana taktik", "Bu maç", "Sebep" } }.Concat(deltas), "230,190,220,*"));
            }
            if (deltas.Count > 0)
                matchCard.Children.Add(FocusButton("Bu maçın talimatlarını oyuna uygula", () => ApplyInstructions(
                    mainValues.Select(v => deltaValues.GetValueOrDefault(v.Name, v))
                        .Concat(deltaValues.Values.Where(d => mainValues.All(v => v.Name != d.Name))).ToList(),
                    $"{opponent.Name} maçı")));
            report.Children.Add(DevCard($"Bu maça özel ({opponent.Name})", matchCard));

            // ---------- Senin taktiğin (oyundaki) ----------
            report.Children.Add(DevCard($"Senin taktiğin (oyundaki) · {opponent.Name} maçına göre", OwnTacticCard(matchValues, reportText)));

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

            var tips = PlayerTips(their);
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
                tipPanel.Children.Add(FocusButton("Rakip talimatlarını oyuna uygula", () => ApplyOpposition(tips, their)));
            report.Children.Add(DevCard("Rakip oyuncu talimatları (Taktikler → Rakip ekranında uygula; yazılmayanlar varsayılan kalsın)", tips.Count == 0 ? DevText("Özel talimat gerektiren oyuncu yok.", 13) : tipPanel));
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

        search.TextChanged += (_, _) =>
        {
            var text = (search.Text ?? "").Trim();
            foundClubs = text.Length < 2 ? new List<ClubChoice>() : clubs.Where(c => c.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)).Take(40).ToList();
            found.ItemsSource = foundClubs;
        };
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
            _ = Task.Run(() => NextOpponent(nextSession, nextSession.LoadClubs(nextPlayers), myAddress)).ContinueWith(task => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (task.IsFaulted || task.Result is not { } next || opponent is not null) return;
                if (clubs.FirstOrDefault(c => c.Address == next.Club) is not { } choice) return;
                search.Text = choice.Name;
                int at = foundClubs.FindIndex(c => c.Address == choice.Address);
                if (at >= 0) found.SelectedIndex = at;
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

    /// <summary>The match advice measured against the tactic the user has in the game (read by the plugin from the Team
    /// Instructions screen): what already fits, what to change and why, and a button that changes only those cards.</summary>
    Control OwnTacticCard(List<Instruction> matchValues, StringBuilder reportText)
    {
        var panel = new StackPanel { Spacing = 6 };
        var bridge = Fm27Editor.Core.Training.TrainingBridge.For(backend.Session.Game);
        var (readAt, current) = bridge is { HasPlugin: true } ? bridge.ReadTactic() : (null, new Dictionary<string, string>());
        reportText.AppendLine().AppendLine("SENİN TAKTİĞİN (OYUNDAKİ)");
        if (current.Count == 0)
        {
            const string none = "Oyundaki taktiğin henüz okunmadı: oyunda Taktikler → Takım Talimatları ekranını bir kez aç (iki sekmeyi de), sonra tekrar Analiz et.";
            panel.Children.Add(DevText(none, 13, DevAmber));
            reportText.AppendLine(none);
            return panel;
        }
        var fits = new List<string>();
        var changes = new List<string[]>();
        var changeValues = new List<Instruction>();
        foreach (var ins in matchValues)
        {
            if (ins.Name == "Zihniyet" || !current.TryGetValue(ins.Name, out var mine)) continue;
            bool neutralAdvice = ins.Value == NeutralOf(ins.Name);
            if (SameOption(ins.Name, mine, ins.Value)) { if (!neutralAdvice) fits.Add($"{ins.Name}: {mine}"); continue; }
            if (neutralAdvice) continue; // no reason against what the user chose
            changes.Add([ins.Name, mine, ins.Value, ins.Reason]);
            changeValues.Add(ins);
        }
        string head = $"Okundu: {current.Count} talimat" + (readAt is { } t ? $" ({t:dd.MM HH:mm})" : "") + ". Senin seçtiğin değerler korunur; aşağıda sadece bu rakibe göre gerekçesi olan farklar var.";
        panel.Children.Add(DevText(head, 12.5, UiKit.TextMuted));
        reportText.AppendLine(head);
        if (fits.Count > 0)
        {
            string ok = "Bu rakibe zaten uygun: " + string.Join(" · ", fits);
            panel.Children.Add(DevText(ok, 13, DevGreen));
            reportText.AppendLine(ok);
        }
        if (changes.Count == 0)
        {
            panel.Children.Add(DevText("Taktiğin bu maç için değiştirilmesi gereken bir talimat içermiyor.", 13.5, DevGreen, true));
            reportText.AppendLine("Değişiklik gerekmiyor.");
            return panel;
        }
        panel.Children.Add(DevText($"Bu maç için değiştirmen önerilenler ({changes.Count}):", 14, DevPurple, true));
        var table = new Grid { ColumnDefinitions = new ColumnDefinitions("230,190,220,*") };
        int r = 0;
        foreach (var cells in new[] { new[] { "Talimat", "Senin taktiğin", "Bu maç", "Sebep" } }.Concat(changes))
        {
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (int c = 0; c < cells.Length; c++)
            {
                var tb = DevText(cells[c], c == 3 ? 12 : 12.5, r == 0 ? DevPurple : c == 2 ? DevGreen : c == 0 ? UiKit.TextMuted : UiKit.TextSecondary, r == 0 || c == 2);
                tb.Margin = new Thickness(0, 2, 8, 2);
                Grid.SetRow(tb, r); Grid.SetColumn(tb, c);
                table.Children.Add(tb);
            }
            r++;
        }
        panel.Children.Add(table);
        foreach (var cRow in changes) reportText.AppendLine($"- {cRow[0]}: {cRow[1]} → {cRow[2]} ({cRow[3]})");
        panel.Children.Add(FocusButton("Sadece bu farkları oyundaki taktiğime uygula", () => ApplyInstructions(changeValues, "Senin taktiğin")));
        return panel;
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

    void ApplyOpposition(List<(PlayerRecord Player, PlayerPosition Position, List<string> Tips)> tips, Squad their)
    {
        if (Fm27Editor.Core.Training.TrainingBridge.For(backend.Session.Game) is not { HasPlugin: true } bridge)
        {
            FocusSay("Antrenman eklentisi kurulu değil: Antrenman Merkezi → Eklentiyi kur.");
            return;
        }
        // The game's Opposition screen lists its own predicted eleven, which can differ from ours, so the advice is worked
        // out again for the players the plugin saw on that screen (each at his best position).
        var seen = bridge.ReadOppositionPlayers();
        var ids = new Dictionary<int, long>();
        foreach (var sp in their.All)
            if (sp.Player.Id is int pid && GamePersonId(sp.Player) is long gid) ids[pid] = gid;
        var onScreen = their.All.Where(sp => sp.Player.Id is int pid && ids.TryGetValue(pid, out var gid) && seen.Contains(gid)).ToList();
        bool gameEleven = onScreen.Count >= 8;
        if (gameEleven)
            tips = PlayerTips(new Squad(onScreen.Select(sp => (sp.Player, BestPosition(sp.Player))).ToList(), their.All));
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
            if (v.Name == "Zihniyet") continue;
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
