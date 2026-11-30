using Fm27Editor.Core.Players;
using Fm27Editor.Core.Training;

namespace Fm27Editor.App;

/// <summary>
/// The assistant's tactical rules that need no window: the plan a tactic follows, the links between team instructions,
/// and the opposition instructions. Sources, by short name in the comments: FM Scout's FM26 team instructions guide
/// ("the guide"), FM Blog's opposition instructions guide and its "4 team instructions you use wrong", Passion4FM's two
/// opposition instruction articles, All Things How's FM27 tactics guide, and Sports Interactive's FM27 articles.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>The attacking plan a tactic follows: a counter-attacking transition, keeping the ball, or neither.</summary>
    internal enum Plan { Balanced, Counter, Control }

    /// <summary>The three decisions the other team instructions follow: the plan, the line of engagement and the build-up.
    /// When the user's own tactic is the base these are his, and the assistant never changes them; it only warns.</summary>
    internal sealed record Anchors(Plan Plan, string Loe, string BuildUp);

    /// <summary>Team figures (attribute averages, 1-20) the links between instructions depend on. Opponent figures are
    /// null when there is no opponent.</summary>
    internal sealed record TacticFigures(
        double PressUnitEngine, double TeamStamina, double CentreBackPace, double ForwardPace, double ForwardWorkRate,
        double CentreBackAir, double CentreBackBuildMin, double TargetAir, bool TargetIsAerial, double TargetPace,
        double WidePace, bool HasHoldingMidfielder, int PressingRoles,
        double? PaceGap, double? TheirStrikerAir, double? TheirCentreBackAir);

    /// <summary>The cards that carry the user's decisions; advice on them is shown as a thought, never applied.</summary>
    internal static readonly string[] AnchorCards = ["Hücum Geçişi", "Baskı Hattı", "Oyun Kurulumu Stratejisi"];

    /// <summary>The value as the game words it on its card (the assistant's older wording is accepted).</summary>
    internal static string Canon(string name, string value)
    {
        var card = TacticInstructions.All.FirstOrDefault(c => c.Name == name);
        return card.Options is { } options && TacticInstructions.Find(name, value) is { } found && found.Index < options.Length ? options[found.Index] : value;
    }

    /// <summary>The plan of a set of team instructions: a counter-attacking transition makes it a counter plan; keeping
    /// shape in transition, or shorter passing with a standard transition, makes it a possession plan.</summary>
    internal static Plan TacticPlanOf(IReadOnlyDictionary<string, string> values)
    {
        string Get(string name) => values.TryGetValue(name, out var v) ? Canon(name, v) : NeutralOf(name);
        var transition = Get("Hücum Geçişi");
        if (transition == "Kontratak") return Plan.Counter;
        if (transition == "Dağılımı Koru") return Plan.Control;
        return Get("Pas Anlayışı") is "Kısa Pas" or "Aşırı Kısa Pas" ? Plan.Control : Plan.Balanced;
    }

    internal static TacticFigures Figures(Squad mine, Squad? theirs, int pressingRoles = 0)
    {
        List<(PlayerRecord Player, PlayerPosition Position)> Of(Squad s, Func<PlayerPosition, bool> f) => s.Eleven.Where(x => f(x.Position)).ToList();
        double A(List<(PlayerRecord Player, PlayerPosition Position)> l, params PlayerAttribute[] a) => l.Count == 0 ? 10 : Avg(l, a);
        var outfield = Of(mine, p => p != GK);
        var mid = Of(mine, p => LineOf(p) == Line.Midfield);
        var att = Of(mine, p => LineOf(p) == Line.Attack);
        var def = Of(mine, p => LineOf(p) == Line.Defence);
        var cb = Of(mine, p => p == DC);
        var centre = cb.Count > 0 ? cb : def;
        var strikers = Of(mine, p => p == ST);
        var box = (strikers.Count > 0 ? strikers : att).Select(x => x.Player).ToList();
        var target = box.OrderByDescending(Air).FirstOrDefault();
        bool aerial = target is not null && target.Attribute(PlayerAttribute.Heading) >= 16
            && target.Attribute(PlayerAttribute.JumpingReach) >= 14 && target.Attribute(PlayerAttribute.Strength) >= 13;
        double? gap = null, theirStrikerAir = null, theirCentreAir = null;
        if (theirs is { Eleven.Count: > 0 })
        {
            var thAtt = Of(theirs, p => LineOf(p) == Line.Attack);
            var thSt = Of(theirs, p => p == ST);
            var thCb = Of(theirs, p => p == DC);
            if (def.Count > 0 && thAtt.Count > 0) gap = Avg(thAtt, PlayerAttribute.Pace, PlayerAttribute.Acceleration) - Avg(def, PlayerAttribute.Pace, PlayerAttribute.Acceleration);
            var stList = thSt.Count > 0 ? thSt : thAtt;
            if (stList.Count > 0) theirStrikerAir = stList.Max(x => Air(x.Player));
            var cbList = thCb.Count > 0 ? thCb : Of(theirs, p => LineOf(p) == Line.Defence);
            if (cbList.Count > 0) theirCentreAir = Avg(cbList, PlayerAttribute.Heading, PlayerAttribute.JumpingReach);
        }
        return new TacticFigures(
            PressUnitEngine: A(mid.Concat(att).ToList(), PlayerAttribute.Stamina, PlayerAttribute.WorkRate),
            TeamStamina: A(outfield, PlayerAttribute.Stamina),
            CentreBackPace: A(centre, PlayerAttribute.Pace, PlayerAttribute.Acceleration),
            ForwardPace: A(att, PlayerAttribute.Pace, PlayerAttribute.Acceleration),
            ForwardWorkRate: A(att, PlayerAttribute.WorkRate),
            CentreBackAir: A(centre, PlayerAttribute.Heading, PlayerAttribute.JumpingReach),
            CentreBackBuildMin: cb.Count == 0 ? 10 : cb.Min(x => One(x.Player, PlayerAttribute.Passing, PlayerAttribute.Composure, PlayerAttribute.FirstTouch)),
            TargetAir: target is null ? 10 : Air(target),
            TargetIsAerial: aerial,
            TargetPace: box.Count == 0 ? 10 : box.Max(Speed),
            WidePace: A(Of(mine, p => p is AML or AMR or ML or MR or WBL or WBR), PlayerAttribute.Pace, PlayerAttribute.Acceleration),
            HasHoldingMidfielder: mine.Eleven.Any(x => x.Position == DM),
            PressingRoles: pressingRoles,
            PaceGap: gap, TheirStrikerAir: theirStrikerAir, TheirCentreBackAir: theirCentreAir);
    }

    /// <summary>
    /// Makes a whole set of team instructions agree with itself, the way the guide pairs them: the line of engagement sets
    /// the defensive line, the pressing, the defensive transition and the short goal-kick press; the build-up sets the goal
    /// kicks and the keeper's target; a counter-attacking transition wants a quicker tempo and keeper. The anchors are never
    /// changed: a problem with one of them becomes a warning. Values are rewritten in the game's wording. Returns the cards
    /// it changed, each with the reason and a priority (0 = the set contradicts itself, 1 = it answers a threat or a limit,
    /// 2 = a finer point).
    /// </summary>
    internal static List<(string Name, string Value, string Reason, int Priority)> Harmonize(Dictionary<string, string> values, Anchors anchors, TacticFigures f, List<string> warnings)
    {
        foreach (var key in values.Keys.ToList()) values[key] = Canon(key, values[key]);
        var changes = new List<(string Name, string Value, string Reason, int Priority)>();
        string Get(string name) => values.TryGetValue(name, out var v) ? v : NeutralOf(name);
        void Set(string name, string value, string reason, int priority)
        {
            value = Canon(name, value);
            if (Get(name) == value) return;
            values[name] = value;
            changes.RemoveAll(c => c.Name == name);
            changes.Add((name, value, reason, priority));
        }
        string F(double v) => v.ToString("0.0");

        // Line of engagement: High Press goes with a higher line, a low block with a deeper one (the guide).
        string line = Get("Savunma Hattı");
        if (anchors.Loe == "Önde Pres")
        {
            if (line is not ("Önde" or "Çok Önde")) Set("Savunma Hattı", "Önde", "Önde Pres önde bir savunma hattı ister; yoksa hatlar arasında boşluk açılır", 0);
            if (Get("Pres Şiddeti") is "Çok Daha Az Şiddetli" or "Düşük Şiddetli") Set("Pres Şiddeti", "Çok Şiddetli", "Önde Pres düşük pres şiddetiyle çalışmaz", 0);
            if (f.CentreBackPace < 12 || f.PaceGap >= 2.5)
                warnings.Add($"Önde Pres oynuyorsun ama savunman yavaş (stoper hızı {F(f.CentreBackPace)}" + (f.PaceGap is { } g && g > 0 ? $", rakip forvetler {F(g)} puan hızlı" : "") + "); önde hat arkada boşluk bırakır. Orta Bölgede Pres'i düşün.");
            if (f.PressUnitEngine < 13.5)
                warnings.Add($"Önde Pres için orta saha ve hücumun Dayanıklılık/Çalışkanlık ortalaması {F(f.PressUnitEngine)}; rehber 13-14 istiyor, maçın sonunda pres düşer.");
        }
        else if (anchors.Loe == "Derinde Pres")
        {
            if (line is not ("Geride" or "Çok Geride")) Set("Savunma Hattı", "Geride", "Derinde Pres geride bir savunma hattı ister", 0);
            if (Get("Pres Şiddeti") is "Çok Şiddetli" or "Yüksek Şiddetli") Set("Pres Şiddeti", "Düşük Şiddetli", "derin blokta yoğun pres oyuncuları yerinden çeker, arkalarında boşluk kalır (FM Blog)", 0);
            if (Get("Savunma Geçişi") == "Karşı Pres") Set("Savunma Geçişi", "Kademeye Dön", "karşı pres derin blokla çelişir; top kaybında yerine dön", 0);
            if (f.PressingRoles >= 2)
                warnings.Add($"Derinde Pres oynuyorsun ama rakipteyken {f.PressingRoles} oyuncun pres yapan rolde; bloktan çıkıp boşluk bırakırlar.");
        }
        else
        {
            if (line == "Çok Önde") Set("Savunma Hattı", "Önde", "Orta Bölgede Pres'te çok önde hat arkada boşluk bırakır", 0);
            if (line == "Çok Geride") Set("Savunma Hattı", "Geride", "Orta Bölgede Pres'te çok geride hat orta sahayı yalnız bırakır", 0);
        }
        line = Get("Savunma Hattı");
        var move = Get("Savunma Hattı Hareketliliği");
        if (line is "Geride" or "Çok Geride" && move == "Daha Sık Önde Savun") Set("Savunma Hattı Hareketliliği", "Dengeli", "geride hatla sık sık önde savunmak çelişir", 0);
        if (line is "Önde" or "Çok Önde" && move == "Daha Sık Geriye Yaslan") Set("Savunma Hattı Hareketliliği", "Dengeli", "önde hatla sık sık geriye yaslanmak çelişir", 0);

        if (Get("Kaleci Top Dağıtımı - Kısa") == "Evet")
        {
            if (anchors.Loe != "Önde Pres")
                Set("Kaleci Top Dağıtımı - Kısa", "Hayır", "kısa dağıtımı engellemek yalnızca Önde Pres'le işe yarar", 0);
            else if (f.ForwardPace < 13 || f.ForwardWorkRate < 13)
                Set("Kaleci Top Dağıtımı - Kısa", "Hayır", $"kaleciye basacak forvetler yeterince hızlı ve çalışkan değil (hız {F(f.ForwardPace)}, çalışkanlık {F(f.ForwardWorkRate)}; 13+ gerekir)", 1);
            else if (f.TheirStrikerAir is { } air && f.CentreBackAir < air - 1)
                Set("Kaleci Top Dağıtımı - Kısa", "Hayır", $"kaleci uzun vurursa top havada güçlü forvetlerine gider (stoperlerin {F(f.CentreBackAir)}, forvet {F(air)}); pres atlanır (FM Blog)", 1);
            else if (!f.HasHoldingMidfielder)
                Set("Kaleci Top Dağıtımı - Kısa", "Hayır", "uzun topta ikinci topu toplayacak ön libero yok; pres atlanır (FM Blog)", 1);
        }
        if (Get("Pres Şiddeti") == "Yüksek Şiddetli" && f.PressUnitEngine < 15)
            Set("Pres Şiddeti", "Çok Şiddetli", $"en üst pres kademesi elit dayanıklılık ister (pres birimi {F(f.PressUnitEngine)}, 15+ gerekir); FM27'de Dayanıklılık daha belirleyici", 1);
        if (Get("Savunma Geçişi") == "Karşı Pres")
        {
            double need = anchors.Loe == "Önde Pres" ? 15 : 14;
            if (f.PressUnitEngine < need)
                Set("Savunma Geçişi", "Standart", $"karşı pres Dayanıklılık ve Çalışkanlık {need:0}+ ister" + (need == 15 ? " (Önde Pres'le birlikte)" : "") + $"; pres birimi {F(f.PressUnitEngine)}", 1);
        }

        // Build-up: playing through the press starts with short goal kicks to the centre backs; going long, with long ones.
        string goalKicks = Get("Aut Atışları"), target = Get("Kalecinin Topu Oyuna Sokması");
        if (anchors.BuildUp == "Presi Paslaşarak Kır")
        {
            if (goalKicks != "Kısa") Set("Aut Atışları", "Kısa", "presi pasla kırmak kısa kale vuruşuyla başlar; uzun vuruş onunla çelişir", 0);
            if (target is "Pivot Santrafor" or "Rakip Defansın Arkasına" or "Kanatlar") Set("Kalecinin Topu Oyuna Sokması", "Stoperler", "presi pasla kırmak için kaleci stoperlere dağıtsın", 0);
            if (f.CentreBackBuildMin < 12)
                warnings.Add($"Presi Paslaşarak Kır oynuyorsun ama stoperlerinden biri topla zayıf (Pas/Soğukkanlılık/İlk Kontrol {F(f.CentreBackBuildMin)}; rehber 12 altını riskli sayıyor).");
        }
        else if (anchors.BuildUp == "Presi Uzun Topla Kır")
        {
            if (goalKicks != "Uzun") Set("Aut Atışları", "Uzun", "presi uzun topla geçmek uzun kale vuruşu ister", 0);
            if (target is "Stoperler" or "Bekler" or "Oyun Kurucu" or "Dengeli")
            {
                string? longTarget = f.TargetAir >= 15 && (f.TheirCentreBackAir is not { } cb || f.TargetAir >= cb) ? "Pivot Santrafor"
                    : f.TargetPace >= 15 ? "Rakip Defansın Arkasına" : f.WidePace >= 14 ? "Kanatlar" : null;
                bool shortTarget = target != "Dengeli";
                if (longTarget is not null)
                    Set("Kalecinin Topu Oyuna Sokması", longTarget, longTarget switch
                    {
                        "Pivot Santrafor" => $"uzun oyunda hedef havada üstün forvetin (hava {F(f.TargetAir)})",
                        "Rakip Defansın Arkasına" => $"uzun oyunda hedef hızlı forvetin koşusu (hız {F(f.TargetPace)})",
                        _ => $"uzun oyunda hedef hızlı kanatların (hız {F(f.WidePace)})",
                    }, shortTarget ? 0 : 2);
                else if (shortTarget)
                    Set("Kalecinin Topu Oyuna Sokması", "Dengeli", "uzun oyunla kısa dağıtım çelişir", 0);
            }
        }

        // Attacking plan: a counter-attacking transition is played at a high tempo with a quick keeper (the guide; FM27's
        // two counter-attacking styles both use a higher tempo and quick distribution).
        if (anchors.Plan == Plan.Counter)
        {
            if (Get("Tempo") is "Çok Düşük" or "Düşük")
                Set("Tempo", f.TeamStamina >= 13 ? "Yüksek" : "Standart", "kontratak yüksek tempoyla gider; düşük tempo kontrayı yavaşlatır", 0);
            if (Get("Kalecinin Topu Oyuna Sokması (Hız)") == "Tempoyu Düşür")
                Set("Kalecinin Topu Oyuna Sokması (Hız)", "Topu Hızlıca Çıkar", "kontratakta kaleci topu hızlı oyuna soksun", 0);
            if (f.ForwardPace < 14)
                warnings.Add($"Kontratak oynuyorsun ama forvet ve kanatların hızı {F(f.ForwardPace)}; rehber kontra için 14+ istiyor.");
        }
        if (Get("Pas Anlayışı") is "Dikine Uzun Paslı" or "İleri Şişir" && Get("Sabır") == "Rakip Ceza Alanına Paslaşarak Gir")
            Set("Sabır", "Standart", "direkt pasla ceza sahasına paslaşarak girmek çelişir", 0);
        if (Get("Sabır") == "Fazla Bekletmeden Orta Aç" && f.TheirCentreBackAir is { } cbAir && f.TargetAir < cbAir + 2)
            Set("Sabır", "Standart", $"erken orta için ceza sahasında havada üstün forvet yok (hedef {F(f.TargetAir)}, rakip stoperler {F(cbAir)})", 1);
        if (Get("Orta Açış Şekli") == "Havadan Orta Yap" && !f.TargetIsAerial)
            Set("Orta Açış Şekli", "Yerden Orta Yap", "havadan orta için forvette Kafa 16+, Zıplama 14+, Güç 13+ gerekir", 2);

        // A run down one flank goes where play is sent (the guide).
        if (Get("Oynanacak Bölge") is "Sol" or "Sağ" && Get("Destek Koşuları") is "Sol" or "Sağ" && Get("Oynanacak Bölge") != Get("Destek Koşuları"))
            Set("Destek Koşuları", Get("Oynanacak Bölge"), "destek koşuları oyunun yönlendirildiği kanatta olsun", 0);

        // A striker who beats our centre backs in the air: keep the ball out of the wide areas he feeds on (Passion4FM).
        if (f.TheirStrikerAir is { } ta && ta - f.CentreBackAir >= 2)
        {
            if (Get("Pres Odağı") != "Rakibi Merkezden Oynamaya Zorla")
                Set("Pres Odağı", "Rakibi Merkezden Oynamaya Zorla", $"rakip forvet havada stoperlerinden {F(ta - f.CentreBackAir)} güçlü; oyunu kanada itmek ona orta taşır", 1);
            if (Get("Rakibe Orta Fırsatı") == "Rakibin Orta Yapmasına İzin Ver")
                Set("Rakibe Orta Fırsatı", "Ortaları Engelle", "rakip forvet havada üstün; ortaya izin verme", 1);
        }
        return changes;
    }

    /// <summary>Runs <see cref="Harmonize"/> over an instruction list and writes the changes back with their reasons.</summary>
    internal static void HarmonizeList(List<Instruction> list, Anchors anchors, TacticFigures f, List<string> warnings)
    {
        var values = list.Where(x => x.Name != "Zihniyet").ToDictionary(x => x.Name, x => x.Value);
        var changes = Harmonize(values, anchors, f, warnings);
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Name == "Zihniyet" || !values.TryGetValue(list[i].Name, out var v)) continue;
            var change = changes.FirstOrDefault(c => c.Name == list[i].Name);
            list[i] = change.Name is null ? list[i] with { Value = v } : list[i] with { Value = change.Value, Reason = change.Reason };
        }
    }

    /// <summary>Which of the user's three decisions a card follows, the line of engagement first. When the changes allowed
    /// for one match cannot hold every fix of the same priority, the defensive shape goes before the build-up and the
    /// build-up before the attacking plan; cards that follow none of them come last.</summary>
    internal static int AnchorRank(string name) => name switch
    {
        "Savunma Hattı" or "Pres Şiddeti" or "Savunma Geçişi" or "Savunma Hattı Hareketliliği" or "Kaleci Top Dağıtımı - Kısa" => 0,
        "Aut Atışları" or "Kalecinin Topu Oyuna Sokması" => 1,
        "Tempo" or "Kalecinin Topu Oyuna Sokması (Hız)" or "Pas Anlayışı" => 2,
        _ => 3,
    };

    /// <summary>The anchors of a full instruction list.</summary>
    internal static Anchors AnchorsOf(IEnumerable<Instruction> list)
    {
        var values = list.Where(x => x.Name != "Zihniyet").ToDictionary(x => x.Name, x => x.Value);
        return new Anchors(TacticPlanOf(values), Canon("Baskı Hattı", values.GetValueOrDefault("Baskı Hattı") ?? "Orta Bölgede Pres"),
            Canon("Oyun Kurulumu Stratejisi", values.GetValueOrDefault("Oyun Kurulumu Stratejisi") ?? "Dengeli"));
    }

    /// <summary>The mentalities offered before a match, most defensive first. The two extreme ones are left for game states.</summary>
    internal static readonly string[] MatchMentalities = ["Savunma Ağırlıklı", "Temkinli", "Dengeli", "Pozitif Futbol", "Hücum Ağırlıklı"];

    internal static string ShiftMentality(string mentality, int steps)
    {
        int at = Array.IndexOf(MatchMentalities, mentality);
        if (at < 0) at = 2;
        return MatchMentalities[Math.Clamp(at + steps, 0, MatchMentalities.Length - 1)];
    }

    /// <summary>Our player who usually faces an opponent in that slot, best match first; null when no one does.</summary>
    internal static PlayerRecord? MarkerOf(PlayerPosition theirSlot, Squad mine) =>
        mine.Eleven.Where(x => Opposite.TryGetValue(x.Position, out var faced) && Array.IndexOf(faced, theirSlot) >= 0)
            .OrderBy(x => Array.IndexOf(Opposite[x.Position], theirSlot)).Select(x => x.Player).FirstOrDefault();

    const int MaxOppositionPlayers = 5, MaxTipsPerPlayer = 2;

    /// <summary>
    /// The four opposition instructions of FM27 (Sıkı Markaj, Pres Şiddeti, Topa Hamle, Ayağı Kullanmaya Zorla) for the
    /// opponent's most dangerous players, judged against our player who faces each one. At most five players and two
    /// instructions each are given, because FM27 counts opposition instructions in a tactic's complexity and Sports
    /// Interactive says too many instructions lower Tactical Understanding. Players beyond that keep only their notes.
    /// </summary>
    internal static List<(PlayerRecord Player, PlayerPosition Position, List<string> Tips)> OppositionTips(
        Squad theirs, Squad mine, string ourLoe, IReadOnlyDictionary<int, string>? theirRoles, Func<PlayerRecord, int, bool> hasMove)
    {
        bool highPress = ourLoe == "Önde Pres", deepBlock = ourLoe == "Derinde Pres";
        int strikers = theirs.Eleven.Count(x => x.Position == ST);
        bool hasTen = theirs.Eleven.Any(x => x.Position == AMC)
            || theirs.Eleven.Any(x => x.Player.Id is int id && theirRoles?.GetValueOrDefault(id) is "SecondStriker" or "AttackingMidfielder" or "AdvancedPlaymaker");
        var stList = theirs.Eleven.Where(x => x.Position == ST).ToList();
        double theirStrikerAir = stList.Count == 0 ? 0 : stList.Max(x => Air(x.Player));
        var candidates = new List<(PlayerRecord Player, PlayerPosition Position, double Threat, List<string> Tips, string? Note)>();
        foreach (var (p, position) in theirs.Eleven)
        {
            int Val(PlayerAttribute a) => p.Attribute(a);
            var line = LineOf(position);
            bool keeper = position == GK, centreBack = position == DC;
            bool leftSide = position is AML or ML or DL or WBL, rightSide = position is AMR or MR or DR or WBR, wide = leftSide || rightSide;
            string? role = p.Id is int pid ? theirRoles?.GetValueOrDefault(pid) : null;
            bool playmaker = Val(PlayerAttribute.Passing) >= 15 && Val(PlayerAttribute.Vision) >= 15
                || role is "DeepLyingPlaymaker" or "MidfieldPlaymaker" or "AdvancedPlaymaker" or "BoxToBoxPlaymaker" or "HalfBack";
            bool dangerous = (line == Line.Attack || position == AMC) && (Val(PlayerAttribute.Finishing) >= 15 || Val(PlayerAttribute.OffTheBall) >= 15);
            bool strong = !keeper && Val(PlayerAttribute.Strength) >= 15 && Val(PlayerAttribute.Balance) >= 13;
            var marker = keeper ? null : MarkerOf(position, mine);
            string markerName = marker?.DisplayName ?? "";
            double speedGap = marker is null ? 0 : Speed(p) - Speed(marker);
            int pace = Math.Max(Val(PlayerAttribute.Pace), Val(PlayerAttribute.Acceleration));
            bool mobile = Val(PlayerAttribute.Dribbling) >= 14 || Val(PlayerAttribute.Agility) >= 14 || Val(PlayerAttribute.Flair) >= 15;
            // A ball carrier much faster than the man facing him beats a tight marker or a rushing presser: he turns or knocks
            // the ball past and is gone (FM Blog, Passion4FM). Without a known marker the old absolute test stands.
            bool quick = !keeper && !centreBack && (marker is not null ? speedGap >= 2 && mobile
                : pace >= 15 && (Val(PlayerAttribute.Dribbling) >= 14 || Val(PlayerAttribute.Agility) >= 14)
                  || Val(PlayerAttribute.Dribbling) >= 16 && Val(PlayerAttribute.Agility) >= 15
                  || Val(PlayerAttribute.Flair) >= 16 && Val(PlayerAttribute.Agility) >= 14);
            string speedNote = marker is null
                ? $"Hız {Val(PlayerAttribute.Pace)}, Hızlanma {Val(PlayerAttribute.Acceleration)}, Dripling {Val(PlayerAttribute.Dribbling)}"
                : $"karşısındaki {markerName} ile hız farkı +{speedGap:0.0}, Dripling {Val(PlayerAttribute.Dribbling)}";
            bool aerialTarget = position == ST && (Air(p) >= 14 || Val(PlayerAttribute.Strength) >= 15);
            bool droppingForward = position == ST && role is "DeepLyingForward" or "TargetForward" or "FalseNine";

            string? mark = null;
            if (!keeper && !centreBack)
            {
                if (quick && (line == Line.Attack || wide))
                    mark = $"Sıkı Markaj: Hiçbir Zaman · {speedNote}; yakından tutarsan döner ya da topu önüne atıp kaçar.";
                else if (droppingForward && strikers == 1 && hasTen)
                    mark = null; // tight-marking him drags our centre back out and opens a hole for the man behind (Passion4FM)
                else if (aerialTarget && marker is not null)
                {
                    double his = One(p, PlayerAttribute.Strength, PlayerAttribute.Heading, PlayerAttribute.JumpingReach);
                    double ours = One(marker, PlayerAttribute.Strength, PlayerAttribute.Heading, PlayerAttribute.JumpingReach);
                    double duel = his - ours;
                    if (duel <= 1)
                        mark = $"Sıkı Markaj: Her Zaman · hava ve güçte {markerName} ona yetişir (Güç/Kafa/Zıplama: o {his:0.0}, {markerName} {ours:0.0}); yapış, topu indirmesine izin verme.";
                    else if (duel >= 3)
                        mark = $"Sıkı Markaj: Hiçbir Zaman · hava ve güçte {markerName} geride (o {his:0.0}, {markerName} {ours:0.0}); yapışırsa ikili mücadeleyi kaybeder. Servisi kes: oyunu merkeze zorla, ortaları engelle.";
                }
                else if (dangerous || playmaker)
                {
                    bool markerCovers = marker is null || marker.Attribute(PlayerAttribute.Marking) >= 12;
                    bool markerDominates = marker is not null && speedGap <= -1
                        && One(marker, PlayerAttribute.Marking, PlayerAttribute.Anticipation, PlayerAttribute.Positioning)
                           - One(p, PlayerAttribute.OffTheBall, PlayerAttribute.Dribbling, PlayerAttribute.Technique) >= 3;
                    if (markerCovers && !markerDominates)
                        mark = dangerous
                            ? $"Sıkı Markaj: Her Zaman · tehlikeli hücumcu (Bitiricilik {Val(PlayerAttribute.Finishing)}, Topsuz Alan {Val(PlayerAttribute.OffTheBall)})" + (marker is null ? "." : $"; {markerName} tutsun.")
                            : $"Sıkı Markaj: Her Zaman · oyun kurucu (Pas {Val(PlayerAttribute.Passing)}, Vizyon {Val(PlayerAttribute.Vision)}); top almasına izin verme.";
                }
            }

            // Pressing a keeper or centre backs makes sense only when the team presses high; a low block presses no one
            // (Passion4FM, FM Blog).
            string? press = null;
            int? sharpness = theirs.All.FirstOrDefault(x => x.Player.Id == p.Id)?.Sharpness;
            if (!deepBlock)
            {
                if (keeper)
                {
                    if (highPress && (Val(PlayerAttribute.Kicking) <= 11 || Val(PlayerAttribute.Passing) <= 11))
                        press = $"Pres Şiddeti: Her Zaman · ayakla zayıf (Ayakla Oyun {Val(PlayerAttribute.Kicking)}, Pas {Val(PlayerAttribute.Passing)}); önde basıyorsun.";
                }
                else if (quick)
                    press = $"Pres Şiddeti: Hiçbir Zaman · baskıyı çalımla ya da hızıyla geçer ({speedNote}); yerinde bekle.";
                else if (centreBack)
                {
                    if (highPress && (Val(PlayerAttribute.Composure) <= 10 || Val(PlayerAttribute.FirstTouch) <= 10 || Val(PlayerAttribute.Decisions) <= 10))
                        press = $"Pres Şiddeti: Her Zaman · baskıda top kaybeder (Soğukkanlılık {Val(PlayerAttribute.Composure)}, İlk Kontrol {Val(PlayerAttribute.FirstTouch)}, Karar {Val(PlayerAttribute.Decisions)}); önde basıyorsun.";
                }
                else if (playmaker && line != Line.Attack)
                {
                    // A creative player escapes a press with one pass; press him only when he is shaky on the ball (Passion4FM).
                    if (Val(PlayerAttribute.Composure) <= 12 || Val(PlayerAttribute.FirstTouch) <= 12)
                        press = $"Pres Şiddeti: Her Zaman · oyun kurucu ama baskıda zorlanır (Soğukkanlılık {Val(PlayerAttribute.Composure)}, İlk Kontrol {Val(PlayerAttribute.FirstTouch)}).";
                }
                else if (Val(PlayerAttribute.Composure) <= 11 || Val(PlayerAttribute.FirstTouch) <= 11 || Val(PlayerAttribute.Decisions) <= 10 || sharpness is < LowSharpness)
                    press = $"Pres Şiddeti: Her Zaman · baskı altında top kaybeder (Soğukkanlılık {Val(PlayerAttribute.Composure)}, İlk Kontrol {Val(PlayerAttribute.FirstTouch)}, Karar {Val(PlayerAttribute.Decisions)}"
                        + (sharpness is < LowSharpness ? $", maç formu %{sharpness}" : "") + ").";
                else if (wide && Val(PlayerAttribute.Pace) >= 15 && Val(PlayerAttribute.Crossing) >= 14 && Val(PlayerAttribute.Dribbling) <= 12)
                    press = $"Pres Şiddeti: Her Zaman · hızlı ortacı ama çalımcı değil (Hız {Val(PlayerAttribute.Pace)}, Orta {Val(PlayerAttribute.Crossing)}, Dripling {Val(PlayerAttribute.Dribbling)}); ceza sahasına yaklaşmadan bas.";
            }

            // Ease off players more mobile than the defender covering them; go in hard on the timid (FM Blog).
            string? tackle = null;
            if (!keeper)
            {
                bool beatsMarker = marker is not null
                    && One(p, PlayerAttribute.Dribbling, PlayerAttribute.Agility) - One(marker, PlayerAttribute.Tackling, PlayerAttribute.Agility) >= 2;
                bool dribbler = hasMove(p, 46) || hasMove(p, 51) || marker is null && (Val(PlayerAttribute.Dribbling) >= 15 || Val(PlayerAttribute.Agility) >= 16 || Val(PlayerAttribute.Flair) >= 16);
                if (quick || beatsMarker || dribbler)
                    tackle = $"Topa Hamle: Hafif · çalımcı ve çevik (Dripling {Val(PlayerAttribute.Dribbling)}, Çeviklik {Val(PlayerAttribute.Agility)}); sert girersen geçer ya da faul olur.";
                else if (!strong && (Val(PlayerAttribute.Bravery) <= 11 || Val(PlayerAttribute.Aggression) <= 9 && Val(PlayerAttribute.Anticipation) <= 10
                         || Val(PlayerAttribute.Balance) <= 11 || Val(PlayerAttribute.Strength) <= 9)
                         && (marker is null || marker.Attribute(PlayerAttribute.Aggression) < 16))
                    tackle = $"Topa Hamle: Sert · ikili mücadelede çekingen (Cesaret {Val(PlayerAttribute.Bravery)}, Agresiflik {Val(PlayerAttribute.Aggression)}, Denge {Val(PlayerAttribute.Balance)}, Güç {Val(PlayerAttribute.Strength)}).";
            }

            // Showing onto a foot decides which side the presser closes from (Passion4FM, FM Blog).
            string? foot = null;
            int left = Val(PlayerAttribute.LeftFoot), right = Val(PlayerAttribute.RightFoot), weakFoot = Math.Min(left, right);
            string weakSide = left < right ? "sol" : "sağ", strongFoot = left < right ? "Sağ Ayak" : "Sol Ayak";
            if (!keeper && Math.Abs(left - right) >= 5)
            {
                if (centreBack)
                {
                    // Only as part of a high press: pushing a one-footed centre back onto his weak side makes the pressing trap.
                    if (highPress && weakFoot <= 12)
                        foot = $"Ayağı Kullanmaya Zorla: Zayıf Ayak ({weakSide} ayağı {weakFoot}) · önde baskıda pres tuzağı; zayıf ayağına zorla, uzun ya da riskli pasa it.";
                }
                else if (wide && weakFoot <= 12)
                {
                    bool inverted = (leftSide && right > left) || (rightSide && left > right);
                    if (inverted)
                        foot = $"Ayağı Kullanmaya Zorla: Zayıf Ayak ({weakSide} ayağı {weakFoot}) · içe kat edip güçlü ayağıyla şut/pas atmasın, çizgiye it.";
                    else if (theirStrikerAir >= 14)
                        foot = $"Ayağı Kullanmaya Zorla: Zayıf Ayak ({weakSide} ayağı {weakFoot}) · forvetleri havada güçlü, güçlü ayağıyla orta açmasın; içeri zayıf ayağına it.";
                    else if (quick)
                        foot = $"Ayağı Kullanmaya Zorla: {strongFoot} · hızlı ve çalımcı; içeri değil çizgiye, dışarı yönlendir.";
                }
                else if (weakFoot <= 10 && (line == Line.Attack || position == AMC || playmaker))
                    foot = $"Ayağı Kullanmaya Zorla: Zayıf Ayak ({weakSide} ayağı {weakFoot}) · güçlü ayağına alıp şut/pas açısı bulmasın.";
            }

            var tips = new[] { mark, press, foot, tackle }.OfType<string>().Take(MaxTipsPerPlayer).ToList();
            var extra = new List<string>();
            if (!keeper && (Val(PlayerAttribute.LongShots) >= 15 || hasMove(p, 8))) extra.Add($"uzaktan şut çeker (Uzaktan Şut {Val(PlayerAttribute.LongShots)}), ceza sahası dışında boş bırakma");
            if (!keeper && (Val(PlayerAttribute.Heading) >= 15 || Val(PlayerAttribute.JumpingReach) >= 16)) extra.Add("duran toplarda adam adama tut");
            if (!keeper && (Val(PlayerAttribute.Pace) >= 16 || Val(PlayerAttribute.Acceleration) >= 16)) extra.Add($"çok hızlı (Hız {Val(PlayerAttribute.Pace)}), arkasında alan bırakma");
            if (hasMove(p, 39) || hasMove(p, 57) || hasMove(p, 58)) extra.Add("içe kat eder, içeriyi kapat");
            if (hasMove(p, 13) || hasMove(p, 4)) extra.Add("ofsayt çizgisini zorlar");
            if (p.PersonalityValue(PersonalityAttribute.Temperament) <= 7 || Val(PlayerAttribute.Aggression) >= 17) extra.Add("mizacı düşük ya da çok agresif, kart görebilir");
            if (droppingForward && strikers == 1 && hasTen) extra.Add("geriye gelen tek forvet, arkasında 10 numara var: sıkı markaj stoperi çekip arkaya delik açar");
            string? note = extra.Count > 0 ? "Not: " + string.Join("; ", extra) + "." : null;
            double threat = p.CurrentAbility + (dangerous ? 8 : 0) + (playmaker ? 6 : 0) + (quick ? 5 : 0) + (aerialTarget ? 4 : 0)
                + (keeper || centreBack ? (press is not null || foot is not null ? 0 : -15) : 0);
            candidates.Add((p, position, threat, tips, note));
        }
        var chosen = candidates.Where(c => c.Tips.Count > 0).OrderByDescending(c => c.Threat).Take(MaxOppositionPlayers).ToList();
        var result = chosen.Select(c => (c.Player, c.Position, c.Note is null ? c.Tips : [.. c.Tips, c.Note])).ToList();
        foreach (var c in candidates.Where(c => c.Note is not null && !chosen.Contains(c)).OrderByDescending(c => c.Player.CurrentAbility))
            result.Add((c.Player, c.Position, [c.Note!]));
        return result;
    }
}
