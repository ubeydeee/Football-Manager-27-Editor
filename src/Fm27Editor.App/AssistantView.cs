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

    sealed record SquadPlayer(PlayerRecord Player, string? Injury)
    {
        public override string ToString() =>
            $"{Player.DisplayName}  ·  CA {Player.CurrentAbility}  ·  {Player.PositionSummary}{(Injury is null ? "" : $"  ·  SAKAT ({Injury})")}";
    }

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
            result.Add(new SquadPlayer(p, injury));
        }
        return result.OrderByDescending(x => x.Player.CurrentAbility).ToList();
    }

    /// <summary>An eleven for the formation: slot by slot, the fittest player who is not injured.</summary>
    static List<SquadPlayer?> AutoEleven(List<SquadPlayer> squad, Formation formation)
    {
        var used = new HashSet<int>();
        var eleven = new List<SquadPlayer?>();
        foreach (var slot in formation.Slots)
        {
            var pick = squad.Where(x => x.Injury is null && !used.Contains(x.Player.Id!.Value) && (slot == GK) == (BestPosition(x.Player) == GK))
                .OrderByDescending(x => SlotScore(x.Player, slot)).FirstOrDefault();
            if (pick is not null) used.Add(pick.Player.Id!.Value);
            eleven.Add(pick);
        }
        return eleven;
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
    /// opponent player, with the reason, then extra notes. Only settings that differ from the default are listed.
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

            if (!keeper)
            {
                if ((line == Line.Attack || position == AMC) &&
                    (Val(PlayerAttribute.Finishing) >= 15 || Val(PlayerAttribute.OffTheBall) >= 15 || Val(PlayerAttribute.Dribbling) >= 15))
                    tips.Add($"Sıkı Markaj: Her Zaman · tehlikeli hücumcu (Bitiricilik {Val(PlayerAttribute.Finishing)}, Topsuz Alan {Val(PlayerAttribute.OffTheBall)}, Dripling {Val(PlayerAttribute.Dribbling)}).");
                else if (playmaker)
                    tips.Add($"Sıkı Markaj: Her Zaman · oyun kurucu (Pas {Val(PlayerAttribute.Passing)}, Vizyon {Val(PlayerAttribute.Vision)}), top almasına izin verme.");
            }

            if (keeper)
            {
                if (Val(PlayerAttribute.Kicking) <= 11 || Val(PlayerAttribute.Passing) <= 11)
                    tips.Add($"Pres Şiddeti: Her Zaman · ayakla zayıf (Ayakla Oyun {Val(PlayerAttribute.Kicking)}, Pas {Val(PlayerAttribute.Passing)}).");
            }
            else if (Val(PlayerAttribute.Composure) <= 11 || Val(PlayerAttribute.FirstTouch) <= 11)
                tips.Add($"Pres Şiddeti: Her Zaman · baskı altında top kaybeder (Soğukkanlılık {Val(PlayerAttribute.Composure)}, İlk Kontrol {Val(PlayerAttribute.FirstTouch)}).");
            else if (playmaker && line != Line.Attack)
                tips.Add("Pres Şiddeti: Her Zaman · oyunu kurmasına fırsat verme.");
            else if (Val(PlayerAttribute.Dribbling) >= 16 && Val(PlayerAttribute.Agility) >= 15)
                tips.Add($"Pres Şiddeti: Hiçbir Zaman · baskıyı çalımla geçer (Dripling {Val(PlayerAttribute.Dribbling)}, Çeviklik {Val(PlayerAttribute.Agility)}); yerinde bekle.");

            if (!keeper)
            {
                if (dribbler || Val(PlayerAttribute.Agility) >= 16 || Val(PlayerAttribute.Flair) >= 16)
                    tips.Add($"Topa Hamle: Hafif · çalımcı ve çevik (Dripling {Val(PlayerAttribute.Dribbling)}, Çeviklik {Val(PlayerAttribute.Agility)}); sert girersen geçer ya da faul olur.");
                else if (Val(PlayerAttribute.Bravery) <= 11 || Val(PlayerAttribute.Balance) <= 11 || Val(PlayerAttribute.Strength) <= 9)
                    tips.Add($"Topa Hamle: Sert · ikili mücadelede zayıf (Cesaret {Val(PlayerAttribute.Bravery)}, Denge {Val(PlayerAttribute.Balance)}, Güç {Val(PlayerAttribute.Strength)}).");

                int left = Val(PlayerAttribute.LeftFoot), right = Val(PlayerAttribute.RightFoot);
                if (Math.Min(left, right) <= 10 && Math.Abs(left - right) >= 4)
                    tips.Add($"Ayağı Kullanmaya Zorla: Zayıf Ayak ({(left < right ? "sol" : "sağ")} ayağı {Math.Min(left, right)}).");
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
        var note = new TextBox { Watermark = "Notların (rakip raporundan…)", AcceptsReturn = true, Height = 70, TextWrapping = TextWrapping.Wrap };

        var lineups = new Grid { ColumnDefinitions = new ColumnDefinitions("*,16,*") };
        var myBoxes = new List<ComboBox>();
        var theirBoxes = new List<ComboBox>();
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

        StackPanel Lineup(string title, ClubChoice club, Formation formation, List<ComboBox> boxes, List<PlayerPosition> slots)
        {
            var squad = ReadClubPlayers(club.Address);
            var auto = AutoEleven(squad, formation);
            boxes.Clear(); slots.Clear();
            var panel = new StackPanel { Spacing = 4 };
            panel.Children.Add(DevText(title, 14, UiKit.TextPrimary, true));
            for (int i = 0; i < formation.Slots.Length; i++)
            {
                var slot = formation.Slots[i];
                var box = new ComboBox { ItemsSource = squad, SelectedItem = auto[i], Width = 360, MaxDropDownHeight = 420, FontSize = 12 };
                boxes.Add(box); slots.Add(slot);
                var positionBox = new ComboBox
                {
                    ItemsSource = Enum.GetValues<PlayerPosition>().Select(PositionTr).ToList(),
                    SelectedIndex = (int)slot, Width = 150, FontSize = 12, MaxDropDownHeight = 420,
                };
                ToolTip.SetTip(positionBox, "Bu oyuncunun oynadığı mevki; dizilişi elle düzeltmek için değiştir.");
                int index = i;
                positionBox.SelectionChanged += (_, _) =>
                {
                    if (positionBox.SelectedIndex >= 0) slots[index] = (PlayerPosition)positionBox.SelectedIndex;
                };
                panel.Children.Add(FocusRow(positionBox, box));
            }
            return panel;
        }

        void LoadLineups()
        {
            lineups.Children.Clear();
            if (mine.SelectedItem is not ClubChoice myClub || opponent is null) return;
            var left = Lineup($"{myClub.Name} ({myFormation.SelectedItem})", myClub, (Formation)myFormation.SelectedItem!, myBoxes, mySlots);
            var right = Lineup($"{opponent.Name} ({theirFormation.SelectedItem})", opponent, (Formation)theirFormation.SelectedItem!, theirBoxes, theirSlots);
            Grid.SetColumn(right, 2);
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
            // ---------- Önerilen taktik ----------
            var squadMine = ReadClubPlayers(myClub.Address);
            var plans = Formations.Select(f => ScoreFormation(squadMine, f, their)).OrderByDescending(x => x.Score).ToList();
            var bestPlan = plans[0];
            var tactic = new StackPanel { Spacing = 6 };
            reportText.AppendLine().AppendLine("ÖNERİLEN TAKTİK");
            tactic.Children.Add(DevText($"Diziliş: {bestPlan.Formation.Name}  ·  uyum {bestPlan.Fit:0.0}/100{(bestPlan.Reasons.Count > 0 ? "  ·  " + string.Join(", ", bestPlan.Reasons) : "")}", 15, DevGreen, true));
            reportText.AppendLine($"Diziliş: {bestPlan.Formation.Name} (uyum {bestPlan.Fit:0.0}) {string.Join(", ", bestPlan.Reasons)}");
            tactic.Children.Add(DevText("Alternatifler: " + string.Join("  ·  ", plans.Skip(1).Take(3).Select(x => $"{x.Formation.Name} ({x.Score:0.0})")), 12.5, UiKit.TextMuted));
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
            foreach (var (sp, slot) in bestPlan.Eleven)
            {
                row++;
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                if (sp is null) { Cell(PositionTr(slot), 0, UiKit.TextMuted); Cell("uygun oyuncu yok", 1, UiKit.TextMuted); continue; }
                var (inRole, inScore) = BestRoleAt(sp.Player, slot, PossessionPhase.InPossession);
                var (outRole, outScore) = BestRoleAt(sp.Player, slot, PossessionPhase.OutOfPossession);
                string inText = inRole is null ? "-" : $"{RoleNameTr(inRole.Id)} ({inScore:0})";
                string outText = outRole is null ? "-" : $"{RoleNameTr(outRole.Id)} ({outScore:0})";
                Cell(PositionTr(slot), 0, UiKit.TextMuted);
                Cell($"{sp.Player.DisplayName} · {sp.Player.CurrentAbility}", 1, UiKit.TextPrimary);
                Cell(inText, 2, UiKit.TextSecondary);
                Cell(outText, 3, UiKit.TextSecondary);
                reportText.AppendLine($"- {PositionTr(slot)}: {sp.Player.DisplayName} | topa sahipken {inText} | top rakipteyken {outText}");
            }
            tactic.Children.Add(grid);
            var applyFormation = FocusButton($"{bestPlan.Formation.Name} dizilişini ilk 11'e uygula", () =>
            {
                myFormation.SelectedItem = bestPlan.Formation;
                LoadLineups();
                FocusSay($"İlk 11 {bestPlan.Formation.Name} dizilişine göre yeniden kuruldu. Değiştirdiysen tekrar Analiz et.");
            });
            tactic.Children.Add(applyFormation);
            tactic.Children.Add(DevText("Takım talimatları (zihniyet, savunma çizgisi, pres, pas stili, tempo):", 13, UiKit.TextPrimary, true));
            var general = TacticAdvice(my, their);
            foreach (var g in general) tactic.Children.Add(DevText("• " + g, 13, UiKit.TextSecondary));
            reportText.AppendLine("Takım talimatları:");
            foreach (var g in general) reportText.AppendLine("- " + g);
            report.Children.Add(DevCard("Önerilen taktik", tactic));

            // ---------- Kadro derinliği ----------
            var depth = new List<string>();
            double BenchCa(Squad sq) => sq.All.Where(x => x.Injury is null && sq.Eleven.All(e => e.Player.Id != x.Player.Id))
                .Select(x => (double)x.Player.CurrentAbility).OrderByDescending(x => x).Take(7).DefaultIfEmpty(0).Average();
            double benchMine = BenchCa(my), benchTheirs = BenchCa(their);
            depth.Add($"Yedeklerin ortalama CA'sı (en iyi 7): biz {benchMine:0} - rakip {benchTheirs:0}.");
            depth.Add(benchMine >= benchTheirs + 5 ? "Yedeklerin daha güçlü: tempolu oyna, 60. dakikadan sonra değişikliklerle farkı aç."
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
        myFormation.SelectionChanged += (_, _) => LoadLineups();
        theirFormation.SelectionChanged += (_, _) => LoadLineups();
        mine.SelectionChanged += (_, _) => LoadLineups();

        Button Wide(Button b) { b.HorizontalAlignment = HorizontalAlignment.Stretch; b.HorizontalContentAlignment = HorizontalAlignment.Center; return b; }
        var analyze = Wide(FocusButton("Analiz et", Analyze));
        analyze.Classes.Add("accent");
        var analyzeTop = FocusButton("Analiz et", Analyze);
        analyzeTop.Classes.Add("accent");
        var resetXi = FocusButton("İlk 11'leri yeniden öner", LoadLineups);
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
        window = new Window
        {
            Title = "Asistan", Width = 1360, Height = 900, MinWidth = 1000, MinHeight = 600,
            Background = UiKit.WindowBg, Content = root, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        window.Show(this);
    }
}
