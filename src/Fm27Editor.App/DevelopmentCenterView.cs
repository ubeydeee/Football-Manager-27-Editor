using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Presets;

namespace Fm27Editor.App;

/// <summary>
/// Gelişim Merkezi: oyuncu listesi solda, seçili oyuncunun gelişim kartı, kariyer planı ve özellik maliyetleri sağda.
/// </summary>
public sealed partial class MainWindow
{
    AppPage? devCenter;
    Action<int?>? devCenterSelect;
    bool devCenterOpenedForData;

    static readonly IBrush DevGreen = UiKit.Brush("#22C55E");
    static readonly IBrush DevAmber = UiKit.Brush("#F59E0B");
    static readonly IBrush DevGrey = UiKit.Brush("#64748B");
    static readonly IBrush DevPurple = UiKit.Brush("#A78BFA");

    static readonly string[] DevTechnical =
        ["Corners", "Crossing", "Dribbling", "Finishing", "FirstTouch", "FreeKicks", "Heading", "LongShots", "LongThrows", "Marking", "Passing", "PenaltyTaking", "Tackling", "Technique"];
    static readonly string[] DevMental =
        ["Aggression", "Anticipation", "Bravery", "Composure", "Concentration", "Decisions", "Determination", "Flair", "Leadership", "OffTheBall", "Positioning", "Teamwork", "Vision", "WorkRate"];
    static readonly string[] DevPhysical =
        ["Acceleration", "Agility", "Balance", "JumpingReach", "NaturalFitness", "Pace", "Stamina", "Strength", "LeftFoot", "RightFoot"];
    static readonly string[] DevGoalkeeping =
        ["AerialReach", "CommandOfArea", "Communication", "Eccentricity", "Handling", "Kicking", "OneOnOnes", "Reflexes", "RushingOut", "TendencyToPunch", "Throwing"];
    static readonly string[] DevHidden = ["A:Consistency", "A:ImportantMatches", "A:Versatility", "A:Dirtiness", "A:InjuryProneness",
        "P:Professionalism", "P:Ambition", "P:Pressure", "P:Temperament", "P:Loyalty", "P:Adaptability", "P:Sportsmanship", "P:Controversy"];

    static TextBlock DevText(string text, double size = 13, IBrush? color = null, bool bold = false) => new()
    {
        Text = text, FontSize = size, Foreground = color ?? UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center,
        FontWeight = bold ? FontWeight.Bold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap,
    };

    static Border DevPill(string text, IBrush color) => new()
    {
        Background = color, CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 2),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 11.5, FontWeight = FontWeight.Bold, Foreground = Brushes.White },
    };

    static Border DevCard(string title, Control body) => new()
    {
        Background = UiKit.Brush("#0BFFFFFF"), BorderBrush = UiKit.Brush("#14FFFFFF"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(18), Padding = new Thickness(18, 14), Margin = new Thickness(0, 0, 0, 14),
        Child = new StackPanel
        {
            Spacing = 10,
            Children = { new TextBlock { Text = title.ToUpper(Loc.FormatCulture), FontSize = 11.5, FontWeight = FontWeight.Bold, Foreground = UiKit.Brush("#C4B5FD"), LetterSpacing = 0.6 }, body },
        },
    };

    /// <summary>
    /// The attributes the match engine leans on most for the player's best position. Community testing up to FM24 (FM-Arena,
    /// the Reddit match-engine test) found Pace and Acceleration far ahead, then Jumping Reach, Strength, Balance, Agility,
    /// Anticipation, Concentration and Dribbling; each position keeps those that matter for it, plus its own (keepers: their
    /// shot-stopping set). Not measured on FM27 yet.
    /// </summary>
    static PlayerAttribute[] MetaAttributes(PlayerRecord p)
    {
        var slot = Enum.GetValues<PlayerPosition>().Where(x => (int)x < p.Positions.Length).MaxBy(x => p.Position(x));
        return slot switch
        {
            PlayerPosition.Goalkeeper => [PlayerAttribute.Reflexes, PlayerAttribute.OneOnOnes, PlayerAttribute.Agility, PlayerAttribute.AerialReach,
                PlayerAttribute.Handling, PlayerAttribute.Concentration, PlayerAttribute.Anticipation, PlayerAttribute.Acceleration],
            PlayerPosition.DefenderCentral => [PlayerAttribute.Pace, PlayerAttribute.Acceleration, PlayerAttribute.JumpingReach, PlayerAttribute.Strength,
                PlayerAttribute.Anticipation, PlayerAttribute.Concentration, PlayerAttribute.Positioning, PlayerAttribute.Balance, PlayerAttribute.Agility],
            PlayerPosition.DefenderLeft or PlayerPosition.DefenderRight or PlayerPosition.WingBackLeft or PlayerPosition.WingBackRight =>
                [PlayerAttribute.Pace, PlayerAttribute.Acceleration, PlayerAttribute.Agility, PlayerAttribute.Balance, PlayerAttribute.Stamina,
                 PlayerAttribute.Anticipation, PlayerAttribute.Concentration, PlayerAttribute.Dribbling, PlayerAttribute.Strength],
            PlayerPosition.DefensiveMidfielder => [PlayerAttribute.Anticipation, PlayerAttribute.Concentration, PlayerAttribute.Pace, PlayerAttribute.Acceleration,
                PlayerAttribute.Strength, PlayerAttribute.Positioning, PlayerAttribute.Balance, PlayerAttribute.Agility, PlayerAttribute.JumpingReach],
            PlayerPosition.MidfielderCentral => [PlayerAttribute.Pace, PlayerAttribute.Acceleration, PlayerAttribute.Anticipation, PlayerAttribute.Concentration,
                PlayerAttribute.Agility, PlayerAttribute.Balance, PlayerAttribute.Dribbling, PlayerAttribute.Stamina, PlayerAttribute.Strength],
            PlayerPosition.Striker => [PlayerAttribute.Pace, PlayerAttribute.Acceleration, PlayerAttribute.JumpingReach, PlayerAttribute.Strength,
                PlayerAttribute.Dribbling, PlayerAttribute.Balance, PlayerAttribute.Agility, PlayerAttribute.Anticipation, PlayerAttribute.Concentration],
            _ => [PlayerAttribute.Pace, PlayerAttribute.Acceleration, PlayerAttribute.Dribbling, PlayerAttribute.Agility, PlayerAttribute.Balance,
                  PlayerAttribute.Anticipation, PlayerAttribute.Concentration, PlayerAttribute.Strength],
        };
    }

    /// <summary>Plan step choices: everything but hidden attributes and personality, which only free targets give.</summary>
    static List<FocusStat> PlanStats() => FocusStats.Where(x => !DevHidden.Contains(x.Key)).ToList();

    static IBrush DevValueColor(int value) => value >= 16 ? DevGreen : value >= 11 ? UiKit.TextPrimary : value >= 6 ? DevAmber : UiKit.Brush("#EF4444");

    static string DevStatus(int id, FocusPlan? plan, bool running) =>
        plan is null || plan.Steps.Count == 0 && plan.InjuryTarget <= 0 && plan.Targets.Count == 0 ? "" : running ? "ÇALIŞIYOR" : plan.Active ? "OTOMATİK" : "DURUYOR";

    static IBrush DevStatusColor(string status) => status switch { "ÇALIŞIYOR" => DevGreen, "OTOMATİK" => DevAmber, _ => DevGrey };

    /// <summary>
    /// What each step still costs in CA, following the values as earlier steps raise them. The automatic cost uses the
    /// player's current attributes, so it is an estimate.
    /// </summary>
    List<(int Points, double Cost)> EstimateSteps(PlayerRecord player, IReadOnlyList<FocusStep> steps, int from, Dictionary<string, int> values)
    {
        var result = new List<(int Points, double Cost)>();
        for (int i = from; i < steps.Count; i++)
        {
            var step = steps[i];
            if (!values.TryGetValue(step.Key, out int value)) value = FocusValue(player, step.Key);
            int goal = step.Target > 0 ? Math.Clamp(step.Target, 1, 20) : 20;
            int points = step.Target > 0 ? Math.Max(0, goal - value) : value < 20 ? 1 : 0;
            values[step.Key] = value + points;
            result.Add((points, points * StepCost(player, step)));
        }
        return result;
    }

    sealed class FocusProjection
    {
        public required byte[] Raw;
        public required byte[] Positions;
        public Dictionary<string, int> Values = [];
    }

    sealed record RoleChoice(PhaseRole Role, PlayerPosition Position, string Text)
    {
        public override string ToString() => Text;
    }

    static void SetProjected(FocusProjection projection, string key, int value, int scale)
    {
        projection.Values[key] = value;
        if (key.StartsWith("A:", StringComparison.Ordinal))
            projection.Raw[(int)Enum.Parse<PlayerAttribute>(key[2..])] = (byte)Math.Clamp(value * scale, 1, 100);
        else if (key.StartsWith("M:", StringComparison.Ordinal))
            projection.Positions[(int)Enum.Parse<PlayerPosition>(key[2..])] = (byte)Math.Clamp(value, 1, 20);
    }

    /// <summary>The player as he would be once the steps from <paramref name="from"/> on are given.</summary>
    static FocusProjection Project(PlayerRecord player, IReadOnlyList<FocusStep> steps, int from)
    {
        var projection = new FocusProjection { Raw = (byte[])player.RawAttributes.Clone(), Positions = (byte[])player.Positions.Clone() };
        int scale = Math.Max(1, player.AttributeScale);
        for (int i = from; i < steps.Count; i++)
        {
            var step = steps[i];
            int value = projection.Values.TryGetValue(step.Key, out int known) ? known : FocusValue(player, step.Key);
            int goal = step.Target > 0 ? Math.Clamp(step.Target, 1, 20) : 20;
            int points = step.Target > 0 ? Math.Max(0, goal - value) : value < 20 ? 1 : 0;
            if (points > 0) SetProjected(projection, step.Key, value + points, scale);
        }
        return projection;
    }

    static PhaseRoleRatings? focusCatalog;
    static bool focusCatalogTried;

    /// <summary>The FM27 role catalog bundled with the editor (roles per position, in and out of possession).</summary>
    static PhaseRoleRatings? Catalog()
    {
        if (focusCatalogTried) return focusCatalog;
        focusCatalogTried = true;
        try { focusCatalog = LoadBundledRoleCatalog(); } catch (Exception) { focusCatalog = null; }
        return focusCatalog;
    }

    static readonly Dictionary<string, string> RoleNamesTr = new()
    {
        ["Goalkeeper"] = "Kaleci", ["BallPlayingGoalkeeper"] = "Ayağı İyi Kaleci", ["NoNonsenseGoalkeeper"] = "Risksiz Oynayan Kaleci",
        ["LineHoldingKeeper"] = "Çizgide Kalan Kaleci", ["SweeperKeeper"] = "Libero Kaleci",
        ["CentreBack"] = "Stoper", ["BallPlayingCentreBack"] = "Ayağı İyi Stoper", ["NoNonsenseCentreBack"] = "Çakılı Stoper",
        ["WideCentreBack"] = "Kenar Stoper", ["AdvancedCentreBack"] = "Topla Çıkan Stoper", ["OverlappingCentreBack"] = "Çizgiden Bindiren Stoper",
        ["CoveringCentreBack"] = "Alan Savunan Stoper", ["StoppingCentreBack"] = "Kesici Stoper",
        ["CoveringWideCentreBack"] = "Alan Savunan Kenar Stoper", ["StoppingWideCentreBack"] = "Kesici Kenar Stoper",
        ["FullBack"] = "Standart Bek", ["InsideFullBack"] = "Stoperleşen Bek", ["HoldingFullBack"] = "Alan Savunan Bek", ["PressingFullBack"] = "Presçi Bek",
        ["WingBack"] = "Kanat Bek", ["InsideWingBack"] = "İç Koridorda Oynayan Kanat Bek", ["PlaymakingWingBack"] = "Oyun Kurucu Kanat Bek",
        ["AdvancedWingBack"] = "Ofansif Bek", ["HoldingWingBack"] = "Alan Savunan Kanat Bek", ["PressingWingBack"] = "Presçi Kanat Bek",
        ["DefensiveMidfielder"] = "Defansif Orta Saha", ["BoxToBoxMidfielder"] = "Box-to-Box Orta Saha", ["BoxToBoxPlaymaker"] = "Box-to-Box Oyun Kurucu",
        ["DeepLyingPlaymaker"] = "Derin Oyun Kurucu", ["HalfBack"] = "Gizli Libero",
        ["DroppingDefensiveMidfielder"] = "İçeri Sarkan Defansif Orta Saha", ["PressingDefensiveMidfielder"] = "Presçi Defansif Orta Saha",
        ["ScreeningDefensiveMidfielder"] = "Karşılayıcı Defansif Orta Saha", ["WideCoveringDefensiveMidfielder"] = "Geniş Alanda Oynayan Defansif Orta Saha",
        ["CentralMidfielder"] = "Merkez Orta Saha", ["MidfieldPlaymaker"] = "Oyun Kurucu Orta Saha",
        ["WideCentralMidfielder"] = "Geniş Alanda Oynayan Merkez Orta Saha", ["PressingCentralMidfielder"] = "Presçi Merkez Orta Saha",
        ["ScreeningCentralMidfielder"] = "Markajcı Merkez Orta Saha", ["WideCoveringCentralMidfielder"] = "Kanadı Kapatan Merkez Orta Saha",
        ["ChannelMidfielder"] = "İç Merkez Orta Saha", ["AdvancedPlaymaker"] = "Ofansif Oyun Kurucu", ["AttackingMidfielder"] = "Ofansif Orta Saha",
        ["WideMidfielder"] = "Çalışkan Kanat Oyuncusu", ["TrackingWideMidfielder"] = "Çalışkan Dış Orta Saha",
        ["WideOutletWideMidfielder"] = "Pres Kırıcı Dış Orta Saha",
        ["Winger"] = "Kanat Oyuncusu", ["InsideWinger"] = "İç Kanat Oyuncusu", ["PlaymakingWinger"] = "Oyun Kurucu Kanat",
        ["InsideForward"] = "Kanat Forvet", ["WideForward"] = "Dış Kanat Forvet", ["InsideOutletWinger"] = "İç Koridorda Bekleyen Kanat",
        ["WideOutletWinger"] = "Hareketli Kanat Oyuncusu", ["TrackingWinger"] = "Takipçi Kanat",
        ["FreeRole"] = "Serbest Oyuncu", ["SecondStriker"] = "İkinci Forvet",
        ["CentralOutletAttackingMidfielder"] = "Pres Kırıcı Merkez Ofansif Orta Saha",
        ["SplittingOutletAttackingMidfielder"] = "Pres Kırıcı Ofansif Orta Saha (Arayı Açan)", ["TrackingAttackingMidfielder"] = "Takipçi Ofansif Orta Saha",
        ["CentreForward"] = "Merkez Forvet", ["ChannelForward"] = "İç Forvet", ["DeepLyingForward"] = "Yardımcı Forvet",
        ["FalseNine"] = "Sahte 9", ["Poacher"] = "Fırsatçı Golcü", ["TargetForward"] = "Pivot Santrafor",
        ["CentralOutletCentreForward"] = "Bağlantı Oyuncusu", ["SplittingOutletCentreForward"] = "Bağlantı Oyuncusu (Arayı Açan)",
        ["TrackingCentreForward"] = "Takipçi Forvet",
    };

    static string RoleNameTr(string id) => RoleNamesTr.TryGetValue(id, out var name) ? name : id;
    static string PhaseTr(PossessionPhase phase) => phase == PossessionPhase.InPossession ? "Topa sahipken" : "Top rakipteyken";
    static string PositionTr(PlayerPosition position) => FocusName("M:" + position).Replace("Mevki: ", "");

    /// <summary>
    /// The positions the player plays (familiarity 15 or more, or his best one), one per role group of the catalog so the
    /// same role is not listed twice for left and right.
    /// </summary>
    static List<PlayerPosition> PositionsFor(PlayerRecord player)
    {
        var all = Enum.GetValues<PlayerPosition>().Where(p => (int)p < player.Positions.Length).ToList();
        var played = all.Where(p => player.Position(p) >= 15).ToList();
        if (played.Count == 0) played = [all.MaxBy(p => player.Position(p))];
        return played.GroupBy(PhaseRoleRatings.Group).Select(g => g.MaxBy(p => player.Position(p))).ToList();
    }

    static double PhaseScore(PhaseRole role, PlayerPosition position, PlayerRecord player, byte[] raw, byte[] positions)
    {
        if (Catalog() is not { } catalog) return 0;
        int familiarity = Math.Clamp((int)positions[(int)position], 1, 20);
        return catalog.Score(raw, player.AttributeScale, position, familiarity, role) ?? 0;
    }

    static double RoleScoreOf(RoleChoice choice, PlayerRecord player, FocusProjection? projection) =>
        PhaseScore(choice.Role, choice.Position, player, projection?.Raw ?? player.RawAttributes, projection?.Positions ?? player.Positions);

    static List<RoleChoice> RoleChoicesFor(PlayerRecord player)
    {
        if (Catalog() is not { } catalog) return [];
        var choices = new List<(RoleChoice Choice, double Score)>();
        foreach (var position in PositionsFor(player))
            foreach (var phase in new[] { PossessionPhase.InPossession, PossessionPhase.OutOfPossession })
                foreach (var role in catalog.At(position, phase))
                {
                    var choice = new RoleChoice(role, position, "");
                    double score = RoleScoreOf(choice, player, null);
                    choices.Add((choice with { Text = $"{RoleNameTr(role.Id)}  ·  {PhaseTr(phase)}  ·  {PositionTr(position)}  ·  {score:0.0}" }, score));
                }
        return choices.OrderBy(x => x.Choice.Role.Phase).ThenByDescending(x => x.Score).Select(x => x.Choice).ToList();
    }

    /// <summary>The best in-possession role of the player, now or projected.</summary>
    static (string Name, double Score) BestRoleOf(PlayerRecord player, FocusProjection? projection)
    {
        var best = RoleChoicesFor(player).Where(c => c.Role.Phase == PossessionPhase.InPossession)
            .Select(c => (c, Score: RoleScoreOf(c, player, projection))).OrderByDescending(x => x.Score).FirstOrDefault();
        return best.c is null ? ("-", 0) : ($"{RoleNameTr(best.c.Role.Id)} ({PositionTr(best.c.Position)})", best.Score);
    }

    /// <summary>
    /// Spends <paramref name="budget"/> CA on the role's attributes, each time on the point that raises the role score the most
    /// per CA it costs this player. Attributes the role wants low are never raised.
    /// </summary>
    List<FocusStep> BuildRolePlan(PlayerRecord player, RoleChoice choice, double budget, FocusProjection projection)
    {
        var settings = Store().Settings;
        int scale = Math.Max(1, player.AttributeScale);
        var candidates = choice.Role.Attributes.Where(a => !a.LowerIsBetter).Select(a => a.Attribute).Distinct().ToList();
        var result = new List<FocusStep>();
        var added = new Dictionary<string, int>();
        int perAttribute = Math.Clamp(settings.RoleMaxPerAttribute, 1, 19);
        double spent = 0;
        for (int guard = 0; guard < 300; guard++)
        {
            double current = PhaseScore(choice.Role, choice.Position, player, projection.Raw, projection.Positions);
            string? bestKey = null;
            double bestRatio = 0, bestCost = 0;
            int bestValue = 0;
            foreach (var attribute in candidates)
            {
                string key = "A:" + attribute;
                int value = projection.Values.TryGetValue(key, out int known) ? known : player.Attribute(attribute);
                if (value >= 20 || added.GetValueOrDefault(key) >= perAttribute) continue;
                var raised = (byte[])projection.Raw.Clone();
                raised[(int)attribute] = (byte)Math.Clamp((value + 1) * scale, 1, 100);
                double gain = PhaseScore(choice.Role, choice.Position, player, raised, projection.Positions) - current;
                if (gain <= 0) continue;
                double raw = FocusCostRaw(projection.Raw, projection.Positions, scale, key);
                double cost = raw < 0 ? Math.Max(0.1, settings.NoRcaCa) : Math.Max(Math.Max(0.1, settings.MinAutoCa), raw);
                if (gain / cost > bestRatio) { bestRatio = gain / cost; bestKey = key; bestCost = cost; bestValue = value; }
            }
            if (bestKey is null || spent + bestCost > budget + 1e-9) break;
            result.Add(new FocusStep { Key = bestKey });
            added[bestKey] = added.GetValueOrDefault(bestKey) + 1;
            spent += bestCost;
            SetProjected(projection, bestKey, bestValue + 1, scale);
        }
        return result;
    }

    static List<(DateOnly Date, int Ca)> ParseHistory(FocusPlan plan)
    {
        var points = new List<(DateOnly Date, int Ca)>();
        foreach (var entry in plan.History)
        {
            var parts = entry.Split('|');
            if (parts.Length == 2 && DateOnly.TryParseExact(parts[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int ca))
                points.Add((date, ca));
        }
        return points;
    }

    static string FinishEstimate(FocusPlan plan, double need, int left)
    {
        if (plan.Steps.Count == 0) return "";
        if (plan.Done >= plan.Steps.Count) return "Plan tamamlandı.";
        var points = ParseHistory(plan);
        if (points.Count < 2) return "Bitiş tahmini: plan çalıştıkça birkaç haftalık veri toplanınca hesaplanır.";
        var last = points[^1];
        var window = points.Where(x => x.Date >= last.Date.AddDays(-120)).ToList();
        int days = last.Date.DayNumber - window[0].Date.DayNumber;
        int gained = last.Ca - window[0].Ca;
        if (days < 14) return "Bitiş tahmini: en az 2 haftalık veri gerekiyor.";
        if (gained <= 0) return $"Son {days} günde CA artmadı; bu hızla plan ilerlemez.";
        double perDay = gained / (double)days;
        var finish = last.Date.AddDays((int)Math.Ceiling(Math.Min(need, left) / perDay));
        return $"Tahmini bitiş: {finish.ToString("MMMM yyyy", CultureInfo.GetCultureInfo("tr-TR"))} (son {days} günde +{gained} CA)." +
               (need > left ? " PA'ya daha önce ulaşacağı için son adımlar kalabilir." : "");
    }

    static Control HistoryChart(FocusPlan plan)
    {
        const double width = 560, height = 72;
        var canvas = new Canvas { Width = width, Height = height, Background = UiKit.SurfaceInput, HorizontalAlignment = HorizontalAlignment.Left };
        var points = ParseHistory(plan);
        if (points.Count < 2)
        {
            canvas.Children.Add(new TextBlock { Text = "CA grafiği plan çalıştıkça oluşur.", Foreground = UiKit.TextMuted, FontSize = 12, Margin = new Thickness(8) });
            return canvas;
        }
        int min = points.Min(x => x.Ca), max = Math.Max(points.Max(x => x.Ca), min + 1);
        int first = points[0].Date.DayNumber, last = Math.Max(points[^1].Date.DayNumber, first + 1);
        canvas.Children.Add(new Avalonia.Controls.Shapes.Polyline
        {
            Stroke = DevPurple, StrokeThickness = 2,
            Points = points.Select(x => new Point(6 + (x.Date.DayNumber - first) * (width - 12) / (last - first),
                height - 8 - (x.Ca - min) * (height - 22) / (max - min))).ToList(),
        });
        canvas.Children.Add(new TextBlock { Text = $"CA {min} → {points[^1].Ca}", Foreground = UiKit.TextMuted, FontSize = 11.5, Margin = new Thickness(6, 2) });
        return canvas;
    }

    void ShowDevelopmentCenter(int? selectId)
    {
        if (devCenter is not null)
        {
            devCenter.Activate();
            devCenterSelect?.Invoke(selectId);
            return;
        }
        if (backend.Data is null) { FocusSay("Önce Load Game ile kariyeri yükle."); return; }
        var session = backend.Session;
        EnsureMovesReader();

        // ---------- Sol: oyuncu listesi ----------
        var filter = new ComboBox
        {
            ItemsSource = new[] { "Planı olanlar", "Arama: tüm oyuncular", "Genç yetenekler (21 yaş ve altı)", "Uyarısı olanlar", "Kulübüm" },
            SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var search = new TextBox { Watermark = "Oyuncu veya kulüp ara…" };
        // Narrowing the list: position, age, plan state and order. They apply to every list above.
        var positionFilter = new ComboBox { ItemsSource = new[] { "Tüm mevkiler" }.Concat(DeskPositions.Select(PositionTr)).ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 420 };
        NumericUpDown AgeBox(int v) => new() { Minimum = 14, Maximum = 45, Value = v, Increment = 1, FormatString = "0", Width = 74, ShowButtonSpinner = false, HorizontalContentAlignment = HorizontalAlignment.Center };
        var minAgeFilter = AgeBox(14);
        var maxAgeFilter = AgeBox(45);
        var planFilter = new ComboBox { ItemsSource = new[] { "Planlı / plansız", "Sadece planı olanlar", "Sadece planı olmayanlar" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var sortFilter = new ComboBox { ItemsSource = new[] { "Sırala: ad", "Sırala: PA", "Sırala: CA", "Sırala: gelişim payı (PA − CA)", "Sırala: yaş (genç önce)" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var people = new ListBox { Background = Brushes.Transparent };
        var peopleIds = new List<int>();
        var peopleCount = DevText("", 11.5, UiKit.TextMuted);

        DateOnly? listDate = null;
        int? selectedId = null;
        PlayerRecord? selected = null;

        Control PersonRow(PlayerRecord p, FocusPlan? plan)
        {
            string status = p.Id is { } id ? DevStatus(id, plan, focusRunning.ContainsKey(id)) : "";
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(2, 3, 16, 3) };
            var left = new StackPanel { Spacing = 1 };
            left.Children.Add(DevText(p.DisplayName, 13.5, UiKit.TextPrimary, true));
            int? age = listDate is { } d ? p.AgeOn(d) : p.Age;
            bool mine = MyClubAddress() is { } myClub && p.Club?.Address == myClub;
            left.Children.Add(DevText($"{age?.ToString() ?? "?"} yaş · {p.PositionSummary}" + (mine ? "" : $" · {p.ClubName}"), 11.5, UiKit.TextMuted));
            var right = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Right };
            right.Children.Add(DevText($"{p.CurrentAbility} / {p.PotentialAbility}", 12.5, DevPurple, true));
            if (status.Length > 0) right.Children.Add(DevPill(plan is null ? status : $"{plan.Done}/{plan.Steps.Count}", DevStatusColor(status)));
            if (plan is not null && FocusWarning(p, plan) is { } warning) right.Children.Add(DevPill(warning, DevAmber));
            Grid.SetColumn(right, 1);
            grid.Children.Add(left);
            grid.Children.Add(right);
            string ring = plan is null ? "#5A5480" : status switch { "ÇALIŞIYOR" => "#4ADE80", "OTOMATİK" => "#FBBF24", _ => "#A78BFA" };
            return WithPicture(grid, RingFace(p, 42, ring, 3));
        }

        bool fillingPeople = false;
        void FillPeople()
        {
            fillingPeople = true;
            try
            {
                try { listDate = session.ReadGameDate(); } catch (Exception) { listDate = null; }
                var data = backend.Data;
                var plans = Store().Plans;
                var all = data?.Players ?? [];
                string text = (search.Text ?? "").Trim();
                IEnumerable<PlayerRecord> found;
                if (filter.SelectedIndex is 3 or 4)
                {
                    ulong? club = filter.SelectedIndex == 4 ? MyClubAddress() : null;
                    var byId = new Dictionary<int, PlayerRecord>();
                    foreach (var p in all)
                    {
                        if (p.Id is not { } i) continue;
                        if (filter.SelectedIndex == 4 ? p.Club?.Address == club && club is not null
                                                      : plans.TryGetValue(i, out var pl) && (pl.Steps.Count > 0 || pl.Targets.Count > 0))
                            byId.TryAdd(i, p);
                    }
                    found = byId.Values.Select(p => session.Players.Reload(p.Address) is { } fresh && fresh.Id == p.Id ? fresh : p);
                    if (filter.SelectedIndex == 3)
                        found = found.Where(p => plans.TryGetValue(p.Id!.Value, out var pl) && FocusWarning(p, pl) is not null).ToList();
                }
                else if (filter.SelectedIndex == 0)
                {
                    var byId = new Dictionary<int, PlayerRecord>();
                    foreach (var p in all) if (p.Id is { } i && plans.TryGetValue(i, out var pl) && (pl.Steps.Count > 0 || pl.Targets.Count > 0 || pl.Active)) byId.TryAdd(i, p);
                    // Current CA for planned players; the list read at Load Game is older.
                    found = byId.Values.Select(p => session.Players.Reload(p.Address) is { } fresh && fresh.Id == p.Id ? fresh : p);
                }
                else if (filter.SelectedIndex == 1)
                {
                    found = text.Length < 2 ? Enumerable.Empty<PlayerRecord>() : all.Where(p =>
                        p.DisplayName.Contains(text, StringComparison.CurrentCultureIgnoreCase) ||
                        p.ClubName.Contains(text, StringComparison.CurrentCultureIgnoreCase)).Take(80);
                }
                else
                {
                    found = all.Where(p => p.Age is <= 21 && p.PotentialAbility - p.CurrentAbility >= 25)
                        .Where(p => text.Length < 2 || p.DisplayName.Contains(text, StringComparison.CurrentCultureIgnoreCase) ||
                                    p.ClubName.Contains(text, StringComparison.CurrentCultureIgnoreCase))
                        .OrderByDescending(p => p.PotentialAbility).Take(80);
                }
                if (filter.SelectedIndex == 0 && text.Length > 0)
                    found = found.Where(p => p.DisplayName.Contains(text, StringComparison.CurrentCultureIgnoreCase) ||
                                             p.ClubName.Contains(text, StringComparison.CurrentCultureIgnoreCase));
                // The list read at Load Game is older; show the current CA of the players on screen.
                var listed = found.Where(p => p.Id is not null)
                    .Select(p => filter.SelectedIndex is 1 or 2 && session.Players.Reload(p.Address) is { } fresh && fresh.Id == p.Id ? fresh : p)
                    .OrderBy(p => p.DisplayName, StringComparer.CurrentCulture).ToList();
                if (filter.SelectedIndex == 2) listed = listed.OrderByDescending(p => p.PotentialAbility).ToList();
                int ageLow = (int)(minAgeFilter.Value ?? 14), ageHigh = (int)(maxAgeFilter.Value ?? 45);
                if (ageLow > ageHigh) (ageLow, ageHigh) = (ageHigh, ageLow);
                int? AgeOf(PlayerRecord p) => listDate is { } d ? p.AgeOn(d) : p.Age;
                if (ageLow > 14 || ageHigh < 45) listed = listed.Where(p => AgeOf(p) is { } a && a >= ageLow && a <= ageHigh).ToList();
                if (positionFilter.SelectedIndex > 0)
                {
                    var wanted = DeskPositions[positionFilter.SelectedIndex - 1];
                    listed = listed.Where(p => Familiarity(p, wanted) >= 15).ToList();
                }
                bool HasPlan(PlayerRecord p) => plans.TryGetValue(p.Id!.Value, out var pl) && (pl.Steps.Count > 0 || pl.Targets.Count > 0);
                if (planFilter.SelectedIndex == 1) listed = listed.Where(HasPlan).ToList();
                else if (planFilter.SelectedIndex == 2) listed = listed.Where(p => !HasPlan(p)).ToList();
                listed = sortFilter.SelectedIndex switch
                {
                    1 => listed.OrderByDescending(p => p.PotentialAbility).ThenByDescending(p => p.CurrentAbility).ToList(),
                    2 => listed.OrderByDescending(p => p.CurrentAbility).ToList(),
                    3 => listed.OrderByDescending(p => p.PotentialAbility - p.CurrentAbility).ToList(),
                    4 => listed.OrderBy(p => AgeOf(p) ?? 99).ThenByDescending(p => p.PotentialAbility).ToList(),
                    _ => listed,
                };
                peopleIds.Clear();
                peopleIds.AddRange(listed.Select(p => p.Id!.Value));
                people.ItemsSource = listed.Select(p => PersonRow(p, plans.GetValueOrDefault(p.Id!.Value))).ToList();
                people.SelectedIndex = selectedId is { } sid ? peopleIds.IndexOf(sid) : -1;
                peopleCount.Text = filter.SelectedIndex == 1 && text.Length < 2 ? "Aramak için en az 2 harf yaz." : $"{listed.Count} oyuncu";
            }
            finally { fillingPeople = false; }
        }

        // ---------- Sağ: oyuncu kartı ----------
        var name = DevText("Soldan bir oyuncu seç", 28, UiKit.TextPrimary, true);
        var meta = DevText("", 13, UiKit.TextMuted);
        var caValue = DevText("-", 22, UiKit.TextPrimary, true);
        var paValue = DevText("-", 22, UiKit.Brush("#A5B4FC"), true);
        var rcaValue = DevText("-", 22, UiKit.TextPrimary, true);
        var speedValue = DevText("-", 22, UiKit.TextPrimary, true);
        var caBar = new ProgressBar { Minimum = 0, Maximum = 200, Height = 6, MinHeight = 6, CornerRadius = new CornerRadius(3), Foreground = GlassGradient("#7C3AED", "#60A5FA"), Background = UiKit.Brush("#14FFFFFF") };
        var caBarText = DevText("", 12, UiKit.TextMuted);
        Border Stat(string label, TextBlock value) => new()
        {
            Background = UiKit.Brush("#14FFFFFF"), CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 8), MinWidth = 118,
            Child = new StackPanel { Children = { DevText(label, 10.5, UiKit.Brush("#B8B0E0")), value } },
        };
        var stats = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        stats.Children.Add(Stat("MEVCUT CA", caValue));
        stats.Children.Add(Stat("POTANSİYEL", paValue));
        stats.Children.Add(Stat("ÖNERİLEN CA", rcaValue));
        stats.Children.Add(Stat("GELİŞİM HIZI", speedValue));
        var headerText = new StackPanel { Spacing = 8, Children = { name, meta, stats, caBar, caBarText } };
        var photoHost = new Border { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(photoHost, 1);
        header.Children.Add(headerText);
        header.Children.Add(photoHost);

        // Plan
        var statusPill = new ContentControl();
        var planBar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 8, Foreground = DevGreen };
        var planText = DevText("", 12.5, UiKit.TextSecondary);
        var steps = new ListBox { Height = 240, Background = UiKit.SurfaceAlt };
        var speed = new TextBox { Watermark = "boş = değiştirme", Width = 140 };
        var budget = DevText("", 12.5, UiKit.TextSecondary, true);
        var preview = DevText("", 12.5, UiKit.TextSecondary);
        var templatePreview = DevText("", 12.5, UiKit.TextSecondary);
        var planValues = new Dictionary<string, int>();
        double planNeed = 0;
        int planLeft = 0;
        ToolTip.SetTip(speed, "Bu oyuncunun gelişim hızı. 2 = iki kat, 1 = normal.");

        // Adım ekleme
        var stat = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 420 };
        var ca = new TextBox { Watermark = "oto", Width = 64 };
        ToolTip.SetTip(ca, "Boş veya 'oto': özelliğin bu oyuncu için gerçek maliyeti kadar CA. Sayı: sabit CA.");
        var target = new TextBox { Watermark = "+1", Width = 64 };
        ToolTip.SetTip(target, "Boş: tek +1. Sayı: özellik bu değere ulaşana kadar +1 (ör. 15).");
        var count = new TextBox { Text = "1", Width = 56 };
        var minCa = new TextBox { Watermark = "yok", Width = 64 };
        ToolTip.SetTip(minCa, "Koşul: eklenen adımlar oyuncunun CA'sı bu değere ulaşınca başlar. Boş: hemen.");
        var template = new ComboBox { ItemsSource = AllTemplates(), SelectedIndex = 0, Width = 250 };
        var templateName = new TextBox { Watermark = "Şablon adı", Width = 170 };
        var roleBox = new ComboBox { Width = 560, MaxDropDownHeight = 420 };
        var roleBudget = new TextBox { Watermark = "boşta kalan", Width = 100 };
        ToolTip.SetTip(roleBudget, "Bu role kaç CA harcansın. Boş: planda boşta kalan CA'nın hepsi.");
        var projection = DevText("", 12.5, UiKit.TextSecondary);
        var finishText = DevText("", 12.5, UiKit.TextSecondary, true);
        var chartHost = new ContentControl();
        int? roleFilledFor = null;
        var rounds = new TextBox { Text = "2", Width = 56 };
        ToolTip.SetTip(rounds, "Şablondaki özellikler sırayla kaç tur eklensin.");
        // Free targets: hidden/personality card and new-position card.
        var hiddenPick = new ComboBox { Width = 260, MaxDropDownHeight = 420 };
        var hiddenTarget = new TextBox { Watermark = "1-20", Width = 60 };
        var hiddenDays = new TextBox { Text = "30", Width = 56 };
        var hiddenList = new ListBox { Height = 130, Background = UiKit.SurfaceAlt };
        var positionPick = new ComboBox { Width = 260, MaxDropDownHeight = 420 };
        var positionTarget = new TextBox { Text = "20", Width = 60 };
        var positionDays = new TextBox { Text = "15", Width = 56 };
        var positionList = new ListBox { Height = 110, Background = UiKit.SurfaceAlt };
        var dropPick = new ComboBox { Width = 260, MaxDropDownHeight = 420 };
        var dropTarget = new TextBox { Text = "1", Width = 60 };
        var dropDays = new TextBox { Text = "7", Width = 56 };
        var dropList = new ListBox { Height = 110, Background = UiKit.SurfaceAlt };
        var mdropPick = new ComboBox { Width = 260, MaxDropDownHeight = 420 };
        var mdropTarget = new TextBox { Text = "1", Width = 60 };
        var mdropDays = new TextBox { Text = "7", Width = 56 };
        var mdropList = new ListBox { Height = 110, Background = UiKit.SurfaceAlt };
        ToolTip.SetTip(hiddenTarget, "Değer bu sayıya kadar yükselir ya da düşer.");
        ToolTip.SetTip(hiddenDays, "Kaç oyun gününde bir 1 puan.");
        ToolTip.SetTip(positionTarget, "20 = Usta (Natural).");
        ToolTip.SetTip(positionDays, "Kaç oyun gününde bir 1 puan.");
        var metaGoal = new TextBox { Text = "20", Width = 56 };
        ToolTip.SetTip(metaGoal, "Meta özellikler bu değere kadar yükseltilir (1-20). Rol planındaki özellik başına sınır burada yok.");
        var metaFirst = new CheckBox { Content = "Planın sırasında öne al", IsChecked = true };
        var metaText = DevText("", 12.5, UiKit.TextSecondary);
        metaText.TextWrapping = TextWrapping.Wrap;

        // Özellik tablosu
        var attributeGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), Margin = new Thickness(0, 2) };
        var efficient = DevText("", 12.5, UiKit.TextSecondary);
        var traitPick = new ComboBox { Width = 380, MaxDropDownHeight = 420 };
        var traitList = new ListBox { Height = 170, Background = UiKit.SurfaceAlt };
        var traitState = DevText("", 12.5, UiKit.TextMuted);
        Action? refreshTraits = null;

        var detail = new StackPanel { Spacing = 0, Margin = new Thickness(16, 12), IsVisible = false };
        var empty = new StackPanel
        {
            Margin = new Thickness(40), Spacing = 10, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                DevText("Gelişim Merkezi", 26, UiKit.TextPrimary, true),
                DevText("Soldan bir oyuncu seç. Planı olan oyuncular üstte listelenir; yeni oyuncu için filtreyi 'Arama' ya da 'Genç yetenekler' yap.", 14, UiKit.TextMuted),
                DevText("Her özelliğin yanında, o oyuncunun mevkisine göre +1 puanın kaç CA tuttuğu yazar. Tablodaki bir özelliğe tıklayınca plana eklenmek üzere seçilir.", 14, UiKit.TextMuted),
            },
        };

        FocusPlan? Plan() => selectedId is { } id ? PlanOf(id, selected?.DisplayName ?? "") : null;

        void FillChoices(PlayerRecord p)
        {
            int index = Math.Max(0, stat.SelectedIndex);
            stat.ItemsSource = PlanStats().Select(s => new FocusChoice(s.Key, $"{s.Name}   [{FocusValue(p, s.Key)}]   {CostText(FocusCost(p, s.Key))}")).ToList();
            stat.SelectedIndex = index;
        }

        void Choose(string key)
        {
            if (DevHidden.Contains(key))
            {
                hiddenPick.SelectedIndex = Array.IndexOf(DevHidden, key);
                FocusSay($"Seçildi: {FocusName(key)}. Gizli ve karakter hedefleri kartından hedef ver.");
                return;
            }
            int index = PlanStats().FindIndex(s => s.Key == key);
            if (index >= 0) stat.SelectedIndex = index;
            FocusSay($"Seçildi: {FocusName(key)}. Plana eklemek için 'Ekle'ye bas.");
        }

        Control AttributeColumn(string title, IEnumerable<string> keys, PlayerRecord p)
        {
            var column = new StackPanel { Spacing = 1, Margin = new Thickness(0, 0, 10, 0) };
            column.Children.Add(DevText(title, 12, DevPurple, true));
            foreach (var key in keys)
            {
                int value = FocusValue(p, key);
                double cost = FocusCost(p, key);
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,46") };
                var label = DevText(FocusName(key).Replace("Gizli: ", "").Replace("Karakter: ", "").Replace("Kaleci: ", ""), 12.5, UiKit.TextSecondary);
                label.TextWrapping = TextWrapping.NoWrap;
                label.TextTrimming = TextTrimming.CharacterEllipsis;
                var number = DevText(value.ToString(), 13, DevValueColor(value), true);
                number.Margin = new Thickness(6, 0);
                var costText = DevText(cost < 0 ? "–" : $"{cost:0.0}", 11.5, cost >= 1.2 ? DevAmber : UiKit.TextMuted);
                costText.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(number, 1);
                Grid.SetColumn(costText, 2);
                row.Children.Add(label);
                row.Children.Add(number);
                row.Children.Add(costText);
                var button = new Button
                {
                    Content = row, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                    Padding = new Thickness(4, 2), HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, MinHeight = 22,
                };
                ToolTip.SetTip(button, $"{FocusName(key)}: {value}. {CostText(cost)}. Tıkla: plana eklemek için seç.");
                string chosen = key;
                button.Click += (_, _) => Choose(chosen);
                column.Children.Add(button);
            }
            return column;
        }

        void FillAttributes(PlayerRecord p)
        {
            attributeGrid.Children.Clear();
            bool keeper = p.Position(PlayerPosition.Goalkeeper) >= 15;
            var columns = new List<Control>
            {
                AttributeColumn(keeper ? "Kalecilik" : "Teknik", (keeper ? DevGoalkeeping : DevTechnical).Select(k => "A:" + k), p),
                AttributeColumn("Zihinsel", DevMental.Select(k => "A:" + k), p),
                AttributeColumn("Fiziksel", DevPhysical.Select(k => "A:" + k), p),
                AttributeColumn("Gizli ve karakter", DevHidden, p),
            };
            for (int i = 0; i < columns.Count; i++)
            {
                Grid.SetColumn(columns[i], i);
                attributeGrid.Children.Add(columns[i]);
            }
            var ranked = FocusStats.Where(s => s.Key.StartsWith("A:", StringComparison.Ordinal))
                .Select(s => (s, Cost: FocusCost(p, s.Key), Value: FocusValue(p, s.Key)))
                .Where(x => x.Cost > 0 && x.Value < 20).OrderByDescending(x => x.Cost).Take(6).ToList();
            efficient.Text = ranked.Count == 0 ? "" :
                "Bu mevkide en çok işe yarayanlar (CA'yı en çok etkileyenler): " + string.Join(", ", ranked.Select(x => $"{x.s.Name} {x.Cost:0.0}"));
        }

        void RefreshSelected()
        {
            if (selectedId is not { } id || selected is null)
            {
                detail.IsVisible = false; empty.IsVisible = true;
                return;
            }
            detail.IsVisible = true; empty.IsVisible = false;
            if (session.Players.Reload(selected.Address) is { } fresh && fresh.Id == id) selected = fresh;
            var p = selected;
            var plan = Plan()!;
            int recommended = RcaCalculator.Calculate(p);
            double multiplier = 0;
            try { multiplier = session.AcceleratedDevelopment.MultiplierOf(p); } catch (Exception) { }
            name.Text = p.DisplayName;
            photoHost.Child = RingFace(p, 132, "#A78BFA", 5);
            int? age = session.ReadGameDate() is { } today ? p.AgeOn(today) : p.Age;
            meta.Text = $"{age?.ToString() ?? "?"} yaş · {p.ClubName} · {p.PositionSummary}";
            caValue.Text = p.CurrentAbility.ToString();
            paValue.Text = p.PotentialAbility.ToString();
            rcaValue.Text = recommended.ToString();
            rcaValue.Foreground = recommended - p.CurrentAbility >= Math.Max(1, Store().Settings.Guard) ? DevAmber : UiKit.TextPrimary;
            speedValue.Text = SpeedText(multiplier);
            caBar.Maximum = Math.Max(1, (int)p.PotentialAbility);
            caBar.Value = Math.Min(p.CurrentAbility, p.PotentialAbility);
            // Same room as the plan line: PA minus the higher of CA and the recommended CA.
            int left = p.PotentialAbility - Math.Max(p.CurrentAbility, recommended);
            caBarText.Text = left > 0 ? $"PA'ya {left} CA kaldı" : "Potansiyelinin tavanında";

            string status = DevStatus(id, plan, focusRunning.ContainsKey(id));
            statusPill.Content = status.Length > 0 ? DevPill(status, DevStatusColor(status)) : DevPill("PLAN YOK", DevGrey);
            planBar.Maximum = Math.Max(1, plan.Steps.Count);
            planBar.Value = Math.Min(plan.Done, plan.Steps.Count);
            planText.Text = $"{plan.Done}/{plan.Steps.Count} adım tamam · biriken {plan.Saved:0.0} CA" +
                            (plan.LastGiven.Length > 0 ? $" · son: {plan.LastGiven}" : "") +
                            (plan.Note.Length > 0 ? $"\n{plan.Note}" : "");
            if (!speed.IsFocused) speed.Text = plan.Speed;

            planValues = new Dictionary<string, int>();
            var estimate = EstimateSteps(p, plan.Steps, plan.Done, planValues);
            planNeed = Math.Max(0, estimate.Sum(e => e.Cost) - plan.Saved);
            // Room for the plan is PA minus the higher of CA and the recommended CA: once the attributes are worth more
            // than PA, the game cannot raise CA to match and the plan stalls.
            int rcaNow = RcaCalculator.Calculate(p);
            planLeft = Math.Max(0, p.PotentialAbility - Math.Max(p.CurrentAbility, rcaNow));
            double free = planLeft - planNeed;
            budget.Text = plan.Steps.Count == 0 ? $"PA'ya kalan {planLeft} CA. Plan boş." :
                $"Planın kalan ihtiyacı ≈ {planNeed:0.0} CA  ·  PA'ya kalan {planLeft} CA  ·  " +
                (free >= 0 ? $"boşta ≈ {free:0.0} CA" : $"{-free:0.0} CA fazla: sondaki adımlar tamamlanmayabilir");
            budget.Foreground = free >= 0 ? DevGreen : UiKit.Brush("#EF4444");

            int index = steps.SelectedIndex;
            steps.ItemsSource = plan.Steps.Select((s, i) =>
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*,Auto") };
                var icon = DevText(i < plan.Done ? "✓" : i == plan.Done ? "►" : "•", 13, i < plan.Done ? DevGreen : i == plan.Done ? DevAmber : UiKit.TextMuted, true);
                var text = DevText($"{i + 1}. {FocusName(s.Key)} {(s.Target > 0 ? $"→ {s.Target}" : "+1")}{(s.MinCa > 0 ? $"  [CA ≥ {s.MinCa}]" : "")}", 13,
                    i < plan.Done ? UiKit.TextMuted : UiKit.TextPrimary);
                string costText;
                if (i < plan.Done) costText = "tamam";
                else
                {
                    var (points, cost) = estimate[i - plan.Done];
                    costText = points == 0 ? "zaten hedefte" :
                        $"{(points > 1 ? $"{points} puan · " : "")}{(s.Ca > 0 ? "" : "oto ")}≈ {cost:0.0} CA";
                }
                var pill = DevText(costText, 11.5, UiKit.TextMuted);
                Grid.SetColumn(text, 1);
                Grid.SetColumn(pill, 2);
                row.Children.Add(icon); row.Children.Add(text); row.Children.Add(pill);
                return (Control)row;
            }).ToList();
            if (index < plan.Steps.Count) steps.SelectedIndex = index;

            FillChoices(p);
            FillAttributes(p);
            refreshTraits?.Invoke();
            UpdatePreview();
            if (roleFilledFor != id)
            {
                roleFilledFor = id;
                var roleChoices = RoleChoicesFor(p);
                roleBox.ItemsSource = roleChoices;
                roleBox.SelectedIndex = roleChoices.Count > 0 ? 0 : -1;
                if (roleChoices.Count == 0) FocusSay("FM27 rol kataloğu bulunamadı; rol hedefi kullanılamıyor.");
            }
            finishText.Text = FinishEstimate(plan, planNeed, planLeft);
            UpdateMeta();
            FillTargets(p, plan);
            chartHost.Content = HistoryChart(plan);
            UpdateProjection();
        }

        void UpdateProjection()
        {
            if (selected is null || Plan() is not { } plan) { projection.Text = ""; return; }
            var p = selected;
            var after = Project(p, plan.Steps, plan.Done);
            int rcaNow = RcaCalculator.Calculate(p), rcaAfter = RcaCalculator.Calculate(after.Raw, after.Positions);
            var bestNow = BestRoleOf(p, null);
            var bestAfter = BestRoleOf(p, after);
            var changes = after.Values.Where(kv => kv.Value != FocusValue(p, kv.Key))
                .Select(kv => $"{FocusName(kv.Key)} {FocusValue(p, kv.Key)}→{kv.Value}").ToList();
            string roleLine = roleBox.SelectedItem is RoleChoice rc
                ? $"\nSeçili rol {RoleNameTr(rc.Role.Id)} ({PhaseTr(rc.Role.Phase).ToLowerInvariant()}): {RoleScoreOf(rc, p, null):0.0} → {RoleScoreOf(rc, p, after):0.0}" : "";
            projection.Text = changes.Count == 0
                ? $"Kalan adım yok. En iyi rol şimdi: {bestNow.Name} {bestNow.Score:0.0}{roleLine}"
                : $"Plan bitince önerilen CA: {rcaNow} → {rcaAfter}\n" +
                  $"En iyi rol (topa sahipken): {bestNow.Name} {bestNow.Score:0.0} → {bestAfter.Name} {bestAfter.Score:0.0}{roleLine}\n" +
                  $"Değişenler: {string.Join(", ", changes)}";
        }

        void UpdatePreview()
        {
            preview.Text = ""; templatePreview.Text = "";
            if (selected is null) return;
            if (ParseStepCa(ca.Text) is not { } cost) { preview.Text = "CA boş, oto ya da 1-50 arası bir sayı olmalı."; return; }
            string Summary(List<(int Points, double Cost)> est, string what)
            {
                double added = est.Sum(e => e.Cost);
                double total = planNeed + added, free = planLeft - total;
                return $"{what}: {est.Sum(e => e.Points)} puan ≈ {added:0.0} CA  →  plan ≈ {total:0.0} / {planLeft} CA" +
                       (free >= 0 ? $"  (boşta ≈ {free:0.0})" : $"  ({-free:0.0} CA fazla)");
            }
            if (stat.SelectedItem is FocusChoice chosen)
            {
                int goal = 0;
                if (!string.IsNullOrWhiteSpace(target.Text) && (!int.TryParse(target.Text.Trim(), out goal) || goal < 1 || goal > 20))
                    preview.Text = "Hedef 1 ile 20 arasında olmalı.";
                else
                {
                    int times = int.TryParse(count.Text, out int t) && t >= 1 && t <= 20 ? t : 1;
                    if (goal > 0) times = 1;
                    var candidate = Enumerable.Range(0, times).Select(_ => new FocusStep { Key = chosen.Key, Ca = cost, Target = goal }).ToList();
                    var est = EstimateSteps(selected, candidate, 0, new Dictionary<string, int>(planValues));
                    preview.Text = Summary(est, "Bu ekleme");
                    preview.Foreground = planLeft - planNeed - est.Sum(e => e.Cost) >= 0 ? UiKit.TextSecondary : UiKit.Brush("#EF4444");
                }
            }
            if (template.SelectedIndex >= 0 && int.TryParse(rounds.Text, out int r) && r >= 1 && r <= 10)
            {
                if (template.SelectedItem is not FocusTemplateItem chosenTemplate) return;
                var candidate = ExpandTemplate(chosenTemplate, r, cost).ToList();
                var est = EstimateSteps(selected, candidate, 0, new Dictionary<string, int>(planValues));
                templatePreview.Text = Summary(est, "Bu şablon");
                templatePreview.Foreground = planLeft - planNeed - est.Sum(e => e.Cost) >= 0 ? UiKit.TextSecondary : UiKit.Brush("#EF4444");
            }
        }

        void Select(int? id)
        {
            if (id is not { } value) return;
            var record = FocusRecordById(value);
            if (record is null) { FocusSay("Bu oyuncu yüklü kariyerde bulunamadı."); return; }
            selectedId = value;
            selected = record;
            RefreshSelected();
            if (!peopleIds.Contains(value))
            {
                filter.SelectedIndex = Store().Plans.TryGetValue(value, out var existing) && existing.Steps.Count > 0 ? 0 : 1;
                if (filter.SelectedIndex == 1) search.Text = record.DisplayName;
            }
            FillPeople();
        }

        people.SelectionChanged += (_, _) =>
        {
            if (fillingPeople || people.SelectedIndex < 0 || people.SelectedIndex >= peopleIds.Count) return;
            int id = peopleIds[people.SelectedIndex];
            if (id == selectedId) return;
            selectedId = id;
            selected = FocusRecordById(id);
            RefreshSelected();
        };
        filter.SelectionChanged += (_, _) => FillPeople();
        stat.SelectionChanged += (_, _) => UpdatePreview();
        template.SelectionChanged += (_, _) => UpdatePreview();
        ca.TextChanged += (_, _) => UpdatePreview();
        target.TextChanged += (_, _) => UpdatePreview();
        count.TextChanged += (_, _) => UpdatePreview();
        rounds.TextChanged += (_, _) => UpdatePreview();
        roleBox.SelectionChanged += (_, _) => UpdateProjection();
        search.TextChanged += (_, _) => FillPeople();

        void Changed() { SaveFocus(); RefreshSelected(); FillPeople(); }
        void ResetProgress(FocusPlan plan) { plan.Done = 0; plan.Saved = 0; plan.HighestCa = 0; plan.Note = ""; plan.LastGiven = ""; }

        var add = FocusButton("Ekle", () =>
        {
            if (Plan() is not { } plan || stat.SelectedItem is not FocusChoice chosen) return;
            if (ParseStepCa(ca.Text) is not { } cost) { FocusSay("CA boş/oto ya da 1-50 arası bir sayı olmalı."); return; }
            int goal = 0;
            if (!string.IsNullOrWhiteSpace(target.Text) && (!int.TryParse(target.Text.Trim(), out goal) || goal < 1 || goal > 20))
            { FocusSay("Hedef 1 ile 20 arasında olmalı."); return; }
            if (!int.TryParse(count.Text, out int times) || times < 1 || times > 20) { FocusSay("Adet 1 ile 20 arasında olmalı."); return; }
            if (goal > 0) times = 1;
            if (ParseCondition() is not { } condition) return;
            plan.Steps.AddRange(Enumerable.Range(0, times).Select(_ => new FocusStep { Key = chosen.Key, Ca = cost, Target = goal, MinCa = condition }));
            Changed();
        });
        add.Classes.Add("accent");
        var addTemplate = FocusButton("Şablonu ekle", () =>
        {
            if (Plan() is not { } plan || template.SelectedIndex < 0) return;
            if (ParseStepCa(ca.Text) is not { } cost) { FocusSay("CA boş/oto ya da 1-50 arası bir sayı olmalı."); return; }
            if (!int.TryParse(rounds.Text, out int times) || times < 1 || times > 10) { FocusSay("Tur 1 ile 10 arasında olmalı."); return; }
            if (template.SelectedItem is not FocusTemplateItem chosenTemplate) return;
            if (ParseCondition() is not { } condition) return;
            var expanded = ExpandTemplate(chosenTemplate, times, cost).ToList();
            if (condition > 0) foreach (var st in expanded) st.MinCa = condition;
            plan.Steps.AddRange(expanded);
            Changed();
        });

        void ReloadTemplates(string? select)
        {
            var all = AllTemplates();
            template.ItemsSource = all;
            template.SelectedIndex = select is null ? 0 : Math.Max(0, all.FindIndex(x => x.Custom && x.Name == select));
        }
        var saveTemplate = FocusButton("Planı şablon kaydet", () =>
        {
            if (Plan() is not { } plan || plan.Steps.Count == 0) { FocusSay("Kaydedilecek adım yok."); return; }
            var templateTitle = templateName.Text?.Trim() ?? "";
            if (templateTitle.Length == 0) { FocusSay("Şablona bir ad ver."); return; }
            Store().Templates.RemoveAll(t => t.Name == templateTitle);
            Store().Templates.Add(new FocusCustomTemplate
            {
                Name = templateTitle,
                Steps = plan.Steps.Select(st => new FocusStep { Key = st.Key, Ca = st.Ca, Target = st.Target }).ToList(),
            });
            SaveFocus();
            ReloadTemplates(templateTitle);
            FocusSay($"Şablon kaydedildi: {templateTitle}. Listede ★ ile görünür.");
        });
        var deleteTemplate = FocusButton("Şablonu sil", () =>
        {
            if (template.SelectedItem is not FocusTemplateItem { Custom: true } chosenTemplate)
            { FocusSay("Yalnızca kendi kaydettiğin şablonlar (★) silinebilir."); return; }
            Store().Templates.RemoveAll(t => t.Name == chosenTemplate.Name);
            SaveFocus();
            ReloadTemplates(null);
        });
        // ---------- Meta gelişim ----------
        List<FocusStep> MetaSteps(PlayerRecord p, int goal) =>
            MetaAttributes(p).Select(a => "A:" + a)
                .Where(k => (planValues.TryGetValue(k, out int planned) ? planned : FocusValue(p, k)) < goal)
                .Select(k => new FocusStep { Key = k, Target = goal }).ToList();
        int MetaGoal() => int.TryParse((metaGoal.Text ?? "").Trim(), out int g) && g >= 1 && g <= 20 ? g : 20;
        void UpdateMeta()
        {
            if (selected is not { } p) { metaText.Text = ""; return; }
            int goal = MetaGoal();
            var keys = MetaAttributes(p).Select(a => "A:" + a).ToList();
            var steps = MetaSteps(p, goal);
            var est = EstimateSteps(p, steps, 0, new Dictionary<string, int>(planValues));
            double cost = est.Sum(e => e.Cost);
            double free = planLeft - planNeed - cost;
            metaText.Text = "Bu mevkinin meta özellikleri: " + string.Join(" · ", keys.Select(k => $"{FocusName(k)} {FocusValue(p, k)}")) + "\n" +
                (steps.Count == 0 ? $"Hepsi zaten {goal} (ya da planda {goal}'ye çıkıyor)."
                    : $"{goal}'ye çıkarmak: {est.Sum(e => e.Points)} puan ≈ {cost:0.0} CA. " +
                      (free >= 0 ? $"PA'ya kalan CA'ya sığıyor (boşta ≈ {free:0.0})." : $"PA'ya kalan CA'yı {-free:0.0} aşıyor: PA'ya ulaşınca kalan puanlar verilmez."));
        }
        metaGoal.TextChanged += (_, _) => UpdateMeta();
        var makeMetaPlan = FocusButton("Meta planı ekle", () =>
        {
            if (Plan() is not { } plan || selected is null) return;
            if (!int.TryParse((metaGoal.Text ?? "").Trim(), out int goal) || goal < 1 || goal > 20) { FocusSay("Hedef 1 ile 20 arasında olmalı."); return; }
            var added = MetaSteps(selected, goal);
            if (added.Count == 0) { FocusSay($"Meta özelliklerin hepsi zaten {goal}."); return; }
            if (metaFirst.IsChecked == true) plan.Steps.InsertRange(Math.Min(plan.Done, plan.Steps.Count), added);
            else plan.Steps.AddRange(added);
            Changed();
            FocusSay($"Meta planı: {added.Count} özellik {goal}'ye kadar plana eklendi.");
        });
        makeMetaPlan.Classes.Add("accent");

        // ---------- Gizli, karakter ve mevki hedefleri (CA harcamaz) ----------
        string TargetLine(PlayerRecord p, FocusTarget t)
        {
            int value = FocusValue(p, t.Key);
            int goal = Math.Clamp(t.Target, 1, 20);
            string state = value == goal ? "hedefte" : $"{t.Days} günde bir 1 puan, yaklaşık {Math.Abs(goal - value) * Math.Max(1, t.Days)} gün";
            return $"{FocusName(t.Key).Replace("Gizli: ", "").Replace("Karakter: ", "").Replace("Mevki: ", "")}: {value} → {goal}  ({state})";
        }
        void FillTargets(PlayerRecord p, FocusPlan plan)
        {
            if (MigrateTargets(plan)) SaveFocus();
            int h = hiddenPick.SelectedIndex, m = positionPick.SelectedIndex, d = dropPick.SelectedIndex, md = mdropPick.SelectedIndex;
            // What can go down, with what dropping to 1 would free (most first).
            List<FocusChoice> DropChoices(IEnumerable<FocusStat> stats) => stats
                .Where(x => FocusValue(p, x.Key) > 1)
                .Select(x => (x, Free: RcaWith(p, x.Key, 1) is { } low ? RcaCalculator.Calculate(p) - low : 0))
                .OrderByDescending(t => t.Free)
                .Select(t => new FocusChoice(t.x.Key, $"{t.x.Name.Replace("Mevki: ", "")}   [{FocusValue(p, t.x.Key)}]   1'e inerse ≈ {t.Free} CA açılır")).ToList();
            dropPick.ItemsSource = DropChoices(PlanStats().Where(x => x.Key.StartsWith("A:", StringComparison.Ordinal)));
            dropPick.SelectedIndex = d;
            mdropPick.ItemsSource = DropChoices(FocusStats.Where(x => x.Key.StartsWith("M:", StringComparison.Ordinal)));
            mdropPick.SelectedIndex = md;
            hiddenPick.ItemsSource = DevHidden.Select(k => new FocusChoice(k, $"{FocusName(k)}   [{FocusValue(p, k)}]")).ToList();
            hiddenPick.SelectedIndex = h;
            var positionKeys = FocusStats.Where(x => x.Key.StartsWith("M:", StringComparison.Ordinal)).ToList();
            positionPick.ItemsSource = positionKeys.Select(x => new FocusChoice(x.Key, $"{x.Name.Replace("Mevki: ", "")}   [{FocusValue(p, x.Key)}]   usta olursa {RcaChangeText(p, x.Key, 20)}")).ToList();
            positionPick.SelectedIndex = m;
            hiddenList.ItemsSource = plan.Targets.Where(t => TargetGroup(t) == 0).Select(t => TargetLine(p, t)).ToList();
            dropList.ItemsSource = plan.Targets.Where(t => TargetGroup(t) == 2).Select(t => TargetLine(p, t) + (t.Running ? "  · çalışıyor" : "  · durdu")).ToList();
            mdropList.ItemsSource = plan.Targets.Where(t => TargetGroup(t) == 3).Select(t => TargetLine(p, t) + (t.Running ? "  · çalışıyor" : "  · durdu")).ToList();
            positionList.ItemsSource = plan.Targets.Where(t => TargetGroup(t) == 1).Select(t => TargetLine(p, t)).ToList();
        }
        // 0 hidden/personality, 1 learning a position, 2 lowering an attribute, 3 lowering a position (2 and 3 free CA).
        static int TargetGroup(FocusTarget t)
        {
            bool position = t.Key.StartsWith("M:", StringComparison.Ordinal);
            if (t.Drop || !IsFreeKey(t.Key)) return position ? 3 : 2;
            return position ? 1 : 0;
        }
        void AddTarget(ComboBox pick, TextBox targetBox, TextBox daysBox, bool drop = false)
        {
            if (Plan() is not { } plan || selected is null || pick.SelectedItem is not FocusChoice c) { FocusSay("Önce listeden seç."); return; }
            if (!int.TryParse((targetBox.Text ?? "").Trim(), out int goal) || goal < 1 || goal > 20) { FocusSay("Hedef 1 ile 20 arasında olmalı."); return; }
            if (drop && goal >= FocusValue(selected, c.Key)) { FocusSay("Düşürme hedefi şu anki değerden küçük olmalı."); return; }
            if (!int.TryParse((daysBox.Text ?? "").Trim(), out int days) || days < 1 || days > 365) { FocusSay("Gün aralığı 1 ile 365 arasında olmalı."); return; }
            var existing = plan.Targets.FirstOrDefault(t => t.Key == c.Key);
            if (existing is null) plan.Targets.Add(new FocusTarget { Key = c.Key, Target = goal, Days = days, Drop = drop });
            else { existing.Target = goal; existing.Days = days; existing.Drop = drop; }
            Changed();
            FocusSay($"{FocusName(c.Key)}: {days} günde bir 1 puan, {goal}'e kadar." + (plan.Active ? "" : " Plan çalışmıyor: Başlat'a bas."));
        }
        void RemoveTarget(ListBox list, int group)
        {
            if (Plan() is not { } plan) return;
            var own = plan.Targets.Where(t => TargetGroup(t) == group).ToList();
            if (list.SelectedIndex < 0 || list.SelectedIndex >= own.Count) { FocusSay("Önce listeden bir hedef seç."); return; }
            plan.Targets.Remove(own[list.SelectedIndex]);
            Changed();
        }
        var addHidden = FocusButton("Ekle / güncelle", () => AddTarget(hiddenPick, hiddenTarget, hiddenDays));
        var removeHidden = FocusButton("Seçileni sil", () => RemoveTarget(hiddenList, 0));
        var addDrop = FocusButton("Ekle / güncelle", () => AddTarget(dropPick, dropTarget, dropDays, drop: true));
        var removeDrop = FocusButton("Seçileni sil", () => RemoveTarget(dropList, 2));
        var addMdrop = FocusButton("Ekle / güncelle", () => AddTarget(mdropPick, mdropTarget, mdropDays, drop: true));
        var removeMdrop = FocusButton("Seçileni sil", () => RemoveTarget(mdropList, 3));
        void RunDrop(ListBox list, int group, bool run)
        {
            if (Plan() is not { } plan) return;
            var own = plan.Targets.Where(t => TargetGroup(t) == group).ToList();
            if (list.SelectedIndex < 0 || list.SelectedIndex >= own.Count) { FocusSay("Önce listeden bir hedef seç."); return; }
            var chosen = own[list.SelectedIndex];
            chosen.Running = run;
            Changed();
            FocusSay($"{FocusName(chosen.Key)}: " + (run ? "düşürme başladı." + (plan.Active ? "" : " Plan çalışmıyor: Başlat'a bas.") : "düşürme durdu."));
        }
        void RunAllDrops(int group, bool run)
        {
            if (Plan() is not { } plan) return;
            var own = plan.Targets.Where(t => TargetGroup(t) == group).ToList();
            if (own.Count == 0) { FocusSay("Listede hedef yok."); return; }
            foreach (var t in own) t.Running = run;
            Changed();
            FocusSay($"{own.Count} hedef " + (run ? "başladı." + (plan.Active ? "" : " Plan çalışmıyor: Başlat'a bas.") : "durdu."));
        }
        var startAllDrop = FocusButton("Tümünü başlat", () => RunAllDrops(2, true));
        var stopAllDrop = FocusButton("Tümünü durdur", () => RunAllDrops(2, false));
        var startAllMdrop = FocusButton("Tümünü başlat", () => RunAllDrops(3, true));
        var stopAllMdrop = FocusButton("Tümünü durdur", () => RunAllDrops(3, false));
        var startDrop = FocusButton("Seçileni başlat", () => RunDrop(dropList, 2, true));
        var stopDrop = FocusButton("Seçileni durdur", () => RunDrop(dropList, 2, false));
        var startMdrop = FocusButton("Seçileni başlat", () => RunDrop(mdropList, 3, true));
        var stopMdrop = FocusButton("Seçileni durdur", () => RunDrop(mdropList, 3, false));
        var addPosition = FocusButton("Ekle / güncelle", () => AddTarget(positionPick, positionTarget, positionDays));
        var removePosition = FocusButton("Seçileni sil", () => RemoveTarget(positionList, 1));

        var makeRolePlan = FocusButton("Bu role göre plan oluştur", () =>
        {
            if (Plan() is not { } plan || selected is null || roleBox.SelectedItem is not RoleChoice rc) { FocusSay("Önce bir rol seç."); return; }
            var budgetText = (roleBudget.Text ?? "").Trim().Replace(',', '.');
            double budget;
            if (budgetText.Length == 0) budget = Math.Max(0, planLeft - planNeed);
            else if (!double.TryParse(budgetText, NumberStyles.Float, CultureInfo.InvariantCulture, out budget) || budget <= 0)
            { FocusSay("CA bütçesi pozitif bir sayı olmalı."); return; }
            var added = BuildRolePlan(selected, rc, budget, Project(selected, plan.Steps, plan.Done));
            if (added.Count == 0) { FocusSay("Bu bütçeyle eklenecek adım yok (bütçe yetersiz ya da rol özellikleri 20)."); return; }
            plan.Steps.AddRange(added);
            Changed();
            FocusSay($"{RoleNameTr(rc.Role.Id)} için {added.Count} adım eklendi (en fazla {budget:0.0} CA).");
        });
        makeRolePlan.Classes.Add("accent");

        int? ParseCondition()
        {
            var text = (minCa.Text ?? "").Trim();
            if (text.Length == 0) return 0;
            if (int.TryParse(text, out int value) && value >= 1 && value <= 200) return value;
            FocusSay("Koşul (CA ≥) 1 ile 200 arasında olmalı ya da boş kalmalı.");
            return null;
        }

        void Move(int by)
        {
            if (Plan() is not { } plan) return;
            int i = steps.SelectedIndex, j = i + by;
            if (i < plan.Done || j < plan.Done || j >= plan.Steps.Count) return;
            (plan.Steps[i], plan.Steps[j]) = (plan.Steps[j], plan.Steps[i]);
            Changed();
            steps.SelectedIndex = j;
        }

        var remove = FocusButton("Seçileni sil", () =>
        {
            if (Plan() is not { } plan) return;
            int i = steps.SelectedIndex;
            if (i < 0 || i >= plan.Steps.Count) return;
            plan.Steps.RemoveAt(i);
            if (i < plan.Done) plan.Done--;
            Changed();
        });
        var clear = FocusButton("Planı temizle", () =>
        {
            if (Plan() is not { } plan || selectedId is not { } id) return;
            focusRunning.Remove(id);
            plan.Active = false;
            plan.Steps.Clear();
            ResetProgress(plan);
            Changed();
        });

        var start = FocusButtonAsync("▶  Başlat / Devam et", async () =>
        {
            if (Plan() is not { } plan || selected is null) return;
            var text = speed.Text?.Trim() ?? "";
            if (text.Length > 0 && (ParseSpeed(text) is not { } m || m != 0 && !AcceleratedDevelopment.IsAllowedMultiplier(m)))
            { FocusSay("Hız 1.1 ile 20 arasında olmalı (1 = normal)."); return; }
            plan.Speed = text;
            await FocusStartAsync(selected);
            FocusSay($"Kariyer planı çalışıyor: {plan.Name}.");
            RefreshSelected(); FillPeople();
        });
        start.Classes.Add("accent");
        var stop = FocusButton("■  Durdur", () => { if (selectedId is { } id) { FocusStop(id); RefreshSelected(); FillPeople(); } });
        var reset = FocusButton("↺  Baştan başlat", () =>
        {
            if (Plan() is not { } plan || selectedId is not { } id) return;
            focusRunning.Remove(id);
            plan.Active = false;
            ResetProgress(plan);
            Changed();
        });
        ToolTip.SetTip(reset, "Adımlar kalır, ilerleme sıfırlanır. Aynı oyuncuyu yeni kariyerde kullanırken bas.");

        var copy = FocusButtonAsync("Kopyala", async () =>
        {
            if (Plan() is not { } plan || devCenter is null || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
            var share = new FocusShare { Steps = plan.Steps.Select(s => new FocusStep { Key = s.Key, Ca = s.Ca, Target = s.Target }).ToList(), Speed = plan.Speed };
            await clipboard.SetTextAsync(JsonSerializer.Serialize(share));
            FocusSay("Plan panoya kopyalandı. Başka oyuncuda 'Yapıştır'a bas ya da metni arkadaşına gönder.");
        });
        ToolTip.SetTip(copy, "Planı panoya kopyalar. Başka oyuncuya yapıştırabilir ya da arkadaşına gönderebilirsin.");
        var paste = FocusButtonAsync("Yapıştır", async () =>
        {
            if (Plan() is not { } plan || selectedId is not { } id || devCenter is null || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
            var text = await clipboard.GetTextAsync();
            FocusShare? share = null;
            try { share = string.IsNullOrWhiteSpace(text) ? null : JsonSerializer.Deserialize<FocusShare>(text); } catch (JsonException) { }
            var pasted = share?.Steps.Where(s => FocusStats.Any(f => f.Key == s.Key)).ToList() ?? [];
            if (pasted.Count == 0) { FocusSay("Panoda geçerli bir kariyer planı yok."); return; }
            focusRunning.Remove(id);
            plan.Active = false;
            plan.Steps = pasted;
            ResetProgress(plan);
            if (share!.Speed.Length > 0) plan.Speed = share.Speed;
            Changed();
            FocusSay($"{pasted.Count} adımlık plan yapıştırıldı. Başlatmak için 'Başlat'a bas.");
        });

        // ---------- Yerleşim ----------
        var planHead = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var bar = new StackPanel { Spacing = 4, Margin = new Thickness(12, 0, 0, 0), Children = { planBar, planText } };
        Grid.SetColumn(bar, 1);
        planHead.Children.Add(statusPill);
        planHead.Children.Add(bar);

        var planBody = new StackPanel { Spacing = 8 };
        planBody.Children.Add(planHead);
        planBody.Children.Add(budget);
        planBody.Children.Add(FocusRow(start, stop, reset));
        planBody.Children.Add(FocusRow(FocusLabel("Hız"), speed));
        planBody.Children.Add(steps);
        planBody.Children.Add(FocusRow(FocusButton("Yukarı", () => Move(-1)), FocusButton("Aşağı", () => Move(1)), remove, clear));
        planBody.Children.Add(FocusRow(copy, paste));

        var addBody = new StackPanel { Spacing = 8 };
        addBody.Children.Add(stat);
        addBody.Children.Add(FocusRow(FocusLabel("CA"), ca, FocusLabel("Hedef"), target, FocusLabel("Adet"), count, add));
        addBody.Children.Add(FocusRow(FocusLabel("Koşul: CA ≥"), minCa));
        addBody.Children.Add(preview);
        addBody.Children.Add(FocusRow(FocusLabel("Şablon"), template));
        addBody.Children.Add(FocusRow(FocusLabel("Tur"), rounds, addTemplate));
        addBody.Children.Add(templatePreview);
        addBody.Children.Add(FocusRow(templateName, saveTemplate, deleteTemplate));

        var roleBody = new StackPanel { Spacing = 8 };
        roleBody.Children.Add(FocusRow(FocusLabel("Rol"), roleBox));
        roleBody.Children.Add(FocusRow(FocusLabel("CA bütçesi"), roleBudget, makeRolePlan));
        roleBody.Children.Add(projection);
        roleBody.Children.Add(finishText);
        roleBody.Children.Add(chartHost);

        var attributesBody = new StackPanel { Spacing = 6 };
        attributesBody.Children.Add(DevText("Sayı: şu anki değer. Sağdaki küçük rakam: +1 puanın bu oyuncuya maliyeti (CA). Turuncu olanlar mevkisi için en önemliler.", 12, UiKit.TextMuted));
        attributesBody.Children.Add(attributeGrid);
        attributesBody.Children.Add(efficient);

        detail.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(24), Padding = new Thickness(24, 20), Margin = new Thickness(0, 0, 0, 14), BorderBrush = UiKit.Brush("#47A78BFA"), BorderThickness = new Thickness(1),
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#4D7C3AED"), 0), new GradientStop(Color.Parse("#1A2563EB"), 0.6), new GradientStop(Color.Parse("#08FFFFFF"), 1) },
            },
            Child = header,
        });
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,10,*") };
        var planCard = DevCard("Kariyer planı", planBody);
        var addCard = DevCard("Plana adım ekle", addBody);
        Grid.SetColumn(addCard, 2);
        columns.Children.Add(planCard);
        columns.Children.Add(addCard);
        detail.Children.Add(columns);
        // ---------- Karakteristikler ----------
        refreshTraits = () =>
        {
            if (selected is null || Plan() is not { } plan) return;
            var p = selected;
            ulong bits = focusMovesReader?.Invoke(p) ?? 0;
            bool Has(int bit) => ((bits >> bit) & 1) == 1;
            int keep = traitPick.SelectedIndex;
            traitPick.ItemsSource = FocusStats.Where(x => x.Key.StartsWith("T:", StringComparison.Ordinal))
                .Select(x => new FocusChoice(x.Key, x.Name.Replace("Karakteristik: ", "") + (Has(int.Parse(x.Key[2..])) ? "  (zaten var)" : ""))).ToList();
            traitPick.SelectedIndex = keep;
            int sel = traitList.SelectedIndex;
            traitList.ItemsSource = plan.TraitQueue.Select((b, i) =>
            {
                bool given = plan.TraitsGiven.Contains(b);
                string mark = given ? (Has(b) ? "✓" : "–") : i == plan.TraitQueue.FindIndex(x => !plan.TraitsGiven.Contains(x)) ? "►" : "•";
                return $"{mark} {i + 1}. {FocusName("T:" + b).Replace("Karakteristik: ", "")}{(given && !Has(b) ? " (atlandı)" : "")}";
            }).ToList();
            if (sel < plan.TraitQueue.Count) traitList.SelectedIndex = sel;
            bool finished = plan.Steps.Count > 0 && plan.Done >= plan.Steps.Count || p.CurrentAbility >= p.PotentialAbility;
            int left = plan.TraitQueue.Count(b => !plan.TraitsGiven.Contains(b));
            var st = Store().Settings;
            traitState.Text = !st.Traits ? "Karakteristik verme Ayarlar'dan kapalı."
                : plan.TraitQueue.Count == 0 ? "Liste boş: bu oyuncuya karakteristik verilmez."
                : left == 0 ? "Listedeki karakteristiklerin hepsi verildi."
                : finished ? $"Gelişim tamamlandı: {left} karakteristik kaldı, {st.TraitDays} günde bir verilir."
                : $"Gelişim bitince (plan tamamlanınca ya da PA'ya ulaşınca) {st.TraitDays} günde bir verilir. {left} karakteristik bekliyor.";
        };
        var addTrait = FocusButton("Ekle", () =>
        {
            if (Plan() is not { } plan || traitPick.SelectedItem is not FocusChoice c) return;
            int bit = int.Parse(c.Key[2..]);
            if (plan.TraitQueue.Contains(bit)) { FocusSay("Bu karakteristik listede zaten var."); return; }
            var clash = TraitConflicts.Where(x => x.A == bit || x.B == bit).Select(x => x.A == bit ? x.B : x.A).FirstOrDefault(o => plan.TraitQueue.Contains(o));
            if (plan.TraitQueue.Contains(clash) && TraitConflicts.Any(x => (x.A == bit && x.B == clash) || (x.B == bit && x.A == clash)))
            { FocusSay($"Listedeki '{FocusName("T:" + clash).Replace("Karakteristik: ", "")}' ile çelişiyor."); return; }
            plan.TraitQueue.Add(bit);
            Changed();
        });
        void MoveTrait(int by)
        {
            if (Plan() is not { } plan) return;
            int i = traitList.SelectedIndex, j = i + by;
            if (i < 0 || j < 0 || j >= plan.TraitQueue.Count) return;
            (plan.TraitQueue[i], plan.TraitQueue[j]) = (plan.TraitQueue[j], plan.TraitQueue[i]);
            Changed();
            traitList.SelectedIndex = j;
        }
        var removeTrait = FocusButton("Seçileni sil", () =>
        {
            if (Plan() is not { } plan) return;
            int i = traitList.SelectedIndex;
            if (i < 0 || i >= plan.TraitQueue.Count) return;
            plan.TraitsGiven.Remove(plan.TraitQueue[i]);
            plan.TraitQueue.RemoveAt(i);
            Changed();
        });
        var traitBody = new StackPanel { Spacing = 8 };
        traitBody.Children.Add(FocusRow(traitPick, addTrait));
        traitBody.Children.Add(traitList);
        traitBody.Children.Add(FocusRow(FocusButton("Yukarı", () => MoveTrait(-1)), FocusButton("Aşağı", () => MoveTrait(1)), removeTrait));
        traitBody.Children.Add(traitState);
        var metaBody = new StackPanel { Spacing = 8 };
        metaBody.Children.Add(metaText);
        metaBody.Children.Add(FocusRow(FocusLabel("Hedef"), metaGoal, metaFirst, makeMetaPlan));
        metaBody.Children.Add(DevText("Her meta özellik hedefe kadar tek adım olarak eklenir; özellik başına +4 gibi bir sınır yoktur, Güç de 20'ye kadar gider. Puanlar diğer adımlar gibi oyuncunun kazandığı CA'yla verilir; PA'ya ulaşınca durur. Liste FM24'e kadarki topluluk testlerine dayanır, FM27'de henüz ölçülmedi.", 11.5, UiKit.TextMuted));
        detail.Children.Add(DevCard("Meta gelişim", metaBody));
        var paNewBox = new TextBox { Width = 64, Watermark = "1-200" };
        // Writes the selected player's PA from its current value (a typed value or a step), clamped to 1-200.
        void SetSelectedPa(Func<int, int> next)
        {
            if (selected is null) { FocusSay("Önce bir oyuncu seç."); return; }
            if (session.Players.Reload(selected.Address) is { } fresh && fresh.Id == selected.Id) selected = fresh;
            var player = selected;
            int pa = Math.Clamp(next(player.PotentialAbility), 1, PlayerWriter.MaxAbility);
            if (pa == player.PotentialAbility) { FocusSay($"{player.DisplayName}: PA zaten {pa}."); return; }
            try
            {
                backend.Edits.Execute("Player", player.DisplayName, "Potential ability", () => session.Writer.SetPotentialAbility(player, pa));
                FocusSay($"{player.DisplayName}: PA {player.PotentialAbility} → {pa}. Continue in FM to see updates.");
                RefreshSelected();
            }
            catch (Exception ex) { FocusSay($"{player.DisplayName}: PA yazılamadı: {UserMessage.For(ex)}"); }
        }
        var applyPa = FocusButton("Bu oyuncuya uygula", () =>
        {
            if (!int.TryParse(paNewBox.Text, out int pa) || pa is < 1 or > PlayerWriter.MaxAbility) { FocusSay($"PA 1 ile {PlayerWriter.MaxAbility} arasında olmalı."); return; }
            SetSelectedPa(_ => pa);
        });
        var paStep = new TextBox { Width = 48, Text = Math.Clamp(Store().Settings.PaStep, 1, 50).ToString(CultureInfo.InvariantCulture) };
        int Step()
        {
            int step = int.TryParse(paStep.Text, out int v) ? Math.Clamp(v, 1, 50) : 1;
            if (Store().Settings.PaStep != step) { Store().Settings.PaStep = step; SaveFocus(); }
            return step;
        }
        var paDown = FocusButton("PA -", () => { int st = Step(); SetSelectedPa(pa => pa - st); });
        var paUp = FocusButton("PA +", () => { int st = Step(); SetSelectedPa(pa => pa + st); });
        // Just enough PA for the plan's remaining steps: CA, or the recommended CA when higher, plus what the steps still
        // need beyond the banked CA, rounded up.
        var paFit = FocusButton("Planı bitirecek kadar", () =>
        {
            if (selected is null) { FocusSay("Önce bir oyuncu seç."); return; }
            int need = (int)Math.Ceiling(Math.Max(selected.CurrentAbility, RcaCalculator.Calculate(selected)) + planNeed);
            if (need <= selected.PotentialAbility) { FocusSay($"{selected.DisplayName}: PA plana zaten yetiyor."); return; }
            SetSelectedPa(_ => need);
        });
        var settingsNow = Store().Settings;
        var autoPa = new CheckBox { Content = "Plan PA'yı aşacaksa PA'yı kendiliğinden artır, en fazla", IsChecked = settingsNow.AutoPa };
        var autoPaMax = new TextBox { Width = 64, Text = settingsNow.AutoPaMax.ToString(CultureInfo.InvariantCulture) };
        void SaveAutoPa()
        {
            settingsNow.AutoPa = autoPa.IsChecked == true;
            if (int.TryParse(autoPaMax.Text, out int max) && max is >= 1 and <= PlayerWriter.MaxAbility) settingsNow.AutoPaMax = max;
            SaveFocus();
        }
        autoPa.IsCheckedChanged += (_, _) => SaveAutoPa();
        autoPaMax.LostFocus += (_, _) => SaveAutoPa();
        var paBody = new StackPanel { Spacing = 8 };
        paBody.Children.Add(FocusRow(FocusLabel("Yeni PA"), paNewBox, applyPa));
        paBody.Children.Add(FocusRow(FocusLabel("Adım"), paStep, paDown, paUp, paFit));
        paBody.Children.Add(FocusRow(autoPa, autoPaMax));
        detail.Children.Add(DevCard("PA ayarla", paBody));
        var hiddenBody = new StackPanel { Spacing = 8 };
        hiddenBody.Children.Add(FocusRow(hiddenPick, FocusLabel("Hedef"), hiddenTarget, FocusLabel("kaç günde bir"), hiddenDays, addHidden));
        hiddenBody.Children.Add(hiddenList);
        hiddenBody.Children.Add(FocusRow(removeHidden));
        hiddenBody.Children.Add(DevText("Tutarlılık, Önemli Maçlar, Çok Yönlülük, Sertlik, Sakatlık Eğilimi ve karakter özellikleri CA'nın içinde değil: burada CA harcamadan, kendi takviminde birer puan yükselir ya da düşer (hedef şu anki değerden düşükse düşer). Plan çalışırken (Başlat) uygulanır; bu özellikler artık plan adımı olarak eklenmez.", 11.5, UiKit.TextMuted));
        detail.Children.Add(DevCard("Gizli ve karakter hedefleri (CA harcamaz)", hiddenBody));
        var positionBody = new StackPanel { Spacing = 8 };
        positionBody.Children.Add(FocusRow(positionPick, FocusLabel("Hedef"), positionTarget, FocusLabel("kaç günde bir"), positionDays, addPosition));
        positionBody.Children.Add(positionList);
        positionBody.Children.Add(FocusRow(removePosition));
        positionBody.Children.Add(DevText("Oyuncu seçtiğin mevkide yavaş yavaş ustalaşır (20 = Usta). Plandan CA harcamaz ama oyun çok yönlülüğü ücretlendirir: hak edilen CA listede yazan kadar artar, PA'ya yakın oyuncuda planı durdurabilir.", 11.5, UiKit.TextMuted));
        detail.Children.Add(DevCard("Yeni mevki öğrenme", positionBody));
        var dropBody = new StackPanel { Spacing = 8 };
        dropBody.Children.Add(FocusRow(dropPick, FocusLabel("Hedef"), dropTarget, FocusLabel("kaç günde bir"), dropDays, addDrop));
        dropBody.Children.Add(dropList);
        dropBody.Children.Add(FocusRow(startDrop, stopDrop, removeDrop, startAllDrop, stopAllDrop));
        dropBody.Children.Add(DevText("Hedef eklenince durur; sen Seçileni başlat deyince takviminde birer puan düşer ve CA o puanın değeri kadar düşer (koruma beklerken CA aynı kalır, aradaki fark kapanır). Liste en çok yer açandan başlar. PA değişmez.", 11.5, UiKit.TextMuted));
        detail.Children.Add(DevCard("Özellik düşürme (CA düşer, yer açılır)", dropBody));
        var mdropBody = new StackPanel { Spacing = 8 };
        mdropBody.Children.Add(FocusRow(mdropPick, FocusLabel("Hedef"), mdropTarget, FocusLabel("kaç günde bir"), mdropDays, addMdrop));
        mdropBody.Children.Add(mdropList);
        mdropBody.Children.Add(FocusRow(startMdrop, stopMdrop, removeMdrop, startAllMdrop, stopAllMdrop));
        mdropBody.Children.Add(DevText("Gereksiz bir mevki aynı şekilde düşer. Oyun çok yönlülüğü ücretlendirdiği için uzak hattaki mevkiler (stoperde forvet gibi) en çok yeri açar.", 11.5, UiKit.TextMuted));
        detail.Children.Add(DevCard("Mevki düşürme (CA düşer, yer açılır)", mdropBody));
        detail.Children.Add(DevCard("Rol hedefi, plan önizlemesi ve bitiş tahmini", roleBody));
        detail.Children.Add(DevCard("Karakteristikler (gelişim bitince sırayla, CA harcamaz)", traitBody));
        detail.Children.Add(DevCard("Özellikler ve maliyetleri", attributesBody));

        var leftPanel = new DockPanel { Margin = new Thickness(12), LastChildFill = true };
        var leftTop = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        leftTop.Children.Add(DevText("GELİŞİM MERKEZİ", 15, DevPurple, true));
        leftTop.Children.Add(filter);
        leftTop.Children.Add(search);
        var ageRow = new DockPanel();
        var ageBoxes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { minAgeFilter, DevText("–", 12, UiKit.TextMuted), maxAgeFilter } };
        DockPanel.SetDock(ageBoxes, Dock.Right);
        ageRow.Children.Add(ageBoxes);
        ageRow.Children.Add(new Border { VerticalAlignment = VerticalAlignment.Center, Child = DevText("Yaş", 12, UiKit.TextMuted) });
        leftTop.Children.Add(positionFilter);
        leftTop.Children.Add(ageRow);
        leftTop.Children.Add(planFilter);
        leftTop.Children.Add(sortFilter);
        leftTop.Children.Add(peopleCount);
        void Refill() { if (!fillingPeople) FillPeople(); }
        positionFilter.SelectionChanged += (_, _) => Refill();
        planFilter.SelectionChanged += (_, _) => Refill();
        sortFilter.SelectionChanged += (_, _) => Refill();
        minAgeFilter.ValueChanged += (_, _) => Refill();
        maxAgeFilter.ValueChanged += (_, _) => Refill();
        var leftBottom = new StackPanel { Spacing = 6, Margin = new Thickness(0, 8, 0, 0) };
        Button WideButton(Button b) { b.HorizontalAlignment = HorizontalAlignment.Stretch; b.HorizontalContentAlignment = HorizontalAlignment.Center; return b; }
        leftBottom.Children.Add(WideButton(FocusButton("Toplu plan (meta dahil)", () => ShowBulkPicker())));
        leftBottom.Children.Add(WideButton(FocusButton("Toplu PA ayarla", () => ShowBulkPicker(bulkPa: true))));
        leftBottom.Children.Add(WideButton(FocusButton("Gelişim raporu", ShowDevelopmentReport)));
        leftBottom.Children.Add(WideButton(FocusButton("Kadro gelişim panosu", ShowSquadBoard)));
        leftBottom.Children.Add(WideButton(FocusButton("Ayarlar", ShowFocusSettings)));
        DockPanel.SetDock(leftTop, Dock.Top);
        DockPanel.SetDock(leftBottom, Dock.Bottom);
        leftPanel.Children.Add(leftTop);
        leftPanel.Children.Add(leftBottom);
        leftPanel.Children.Add(people);

        var leftBorder = new Border
        {
            Background = UiKit.Brush("#08FFFFFF"), BorderBrush = UiKit.Brush("#14FFFFFF"), BorderThickness = new Thickness(0, 0, 1, 0), Child = leftPanel,
        };
        var rightHost = new Panel();
        rightHost.Children.Add(empty);
        rightHost.Children.Add(new ScrollViewer { Content = detail });

        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("350,*") };
        Grid.SetColumn(rightHost, 1);
        root.Children.Add(leftBorder);
        root.Children.Add(rightHost);

        var window = OpenPage(DevPage, new Border
        {
            CornerRadius = new CornerRadius(22), ClipToBounds = true, Background = Glass, BorderBrush = GlassBorder,
            BorderThickness = new Thickness(1), Child = root,
        });
        devCenter = window;
        devCenterSelect = id => Select(id);
        window.Closed += (_, _) => { devCenter = null; devCenterSelect = null; };
        RegisterFocusRefresh(window, () => { RefreshSelected(); FillPeople(); });
        FillPeople();
        if (selectId is not null) Select(selectId);
        else if (peopleIds.Count > 0) Select(peopleIds[0]);
    }

    /// <summary>Opens the center once after the first Load Game of the run, when the setting asks for it.</summary>
    void DevCenterAfterLoad()
    {
        if (devCenterOpenedForData || !Store().Settings.OpenCenterOnLoad) return;
        devCenterOpenedForData = true;
        ShowDevelopmentCenter(null);
    }
}
