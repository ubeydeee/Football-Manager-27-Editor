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
/// Kariyer planı: bir oyuncunun CA'sı yükseldikçe sıradaki özelliğe +1 verir. Planlar
/// %LOCALAPPDATA%\Fm27Editor\career-plans-v2.json dosyasında oyuncu ID'sine göre saklanır.
/// </summary>
public sealed partial class MainWindow
{
    // Ca 0 = otomatik (özelliğin bu oyuncu için gerçek maliyeti). Target 0 = tek +1, aksi halde bu değere kadar.
    sealed class FocusStep
    {
        public string Key { get; set; } = "";
        public int Ca { get; set; }
        public int Target { get; set; }
    }

    sealed class FocusPlan
    {
        public string Name { get; set; } = "";
        public List<FocusStep> Steps { get; set; } = [];
        public int Done { get; set; }
        public double Saved { get; set; }
        public int HighestCa { get; set; }
        public string Speed { get; set; } = "";
        public bool Active { get; set; }
        public string LastDate { get; set; } = "";
        public string LastGiven { get; set; } = "";
        public string Note { get; set; } = "";
    }

    sealed class FocusSettings
    {
        public bool AutoResume { get; set; } = true;
        public int Guard { get; set; } = 5;
        public double MinAutoCa { get; set; } = 0.5;
        public double NoRcaCa { get; set; } = 2;
        public bool AgeRule { get; set; }
        public int AgeLimit { get; set; } = 30;
        public string OldSpeed { get; set; } = "1";
    }

    sealed class FocusStore
    {
        public Dictionary<int, FocusPlan> Plans { get; set; } = [];
        public FocusSettings Settings { get; set; } = new();
    }

    sealed class FocusShare
    {
        public List<FocusStep> Steps { get; set; } = [];
        public string Speed { get; set; } = "";
    }

    sealed record FocusStat(string Key, string Name)
    {
        public override string ToString() => Name;
    }

    sealed record FocusChoice(string Key, string Text)
    {
        public override string ToString() => Text;
    }

    // Keys are "A:<PlayerAttribute>" or "P:<PersonalityAttribute>".
    static readonly FocusStat[] FocusStats =
    [
        new("A:Corners", "Korner"), new("A:Crossing", "Orta Yapma"), new("A:Dribbling", "Dripling"),
        new("A:Finishing", "Bitiricilik"), new("A:FirstTouch", "İlk Kontrol"), new("A:FreeKicks", "Serbest Vuruş Kullanma"),
        new("A:Heading", "Kafa Vuruşu"), new("A:LongShots", "Uzaktan Şut"), new("A:LongThrows", "Uzun Taç"),
        new("A:Marking", "Markaj"), new("A:Passing", "Pas"), new("A:PenaltyTaking", "Penaltı Kullanma"),
        new("A:Tackling", "Top Kapma"), new("A:Technique", "Teknik"),
        new("A:Aggression", "Agresiflik"), new("A:Anticipation", "Önsezi"), new("A:Bravery", "Cesaret"),
        new("A:Composure", "Soğukkanlılık"), new("A:Concentration", "Konsantrasyon"), new("A:Decisions", "Karar Alma"),
        new("A:Determination", "Kararlılık"), new("A:Flair", "Özel Yetenek"), new("A:Leadership", "Liderlik"),
        new("A:OffTheBall", "Topsuz Alan"), new("A:Positioning", "Pozisyon Alma"), new("A:Teamwork", "Takım Oyunu"),
        new("A:Vision", "Vizyon"), new("A:WorkRate", "Çalışkanlık"),
        new("A:Acceleration", "Hızlanma"), new("A:Agility", "Çeviklik"), new("A:Balance", "Denge"),
        new("A:JumpingReach", "Hava Topu Erişimi"), new("A:NaturalFitness", "Vücut Zindeliği"), new("A:Pace", "Hız"),
        new("A:Stamina", "Dayanıklılık"), new("A:Strength", "Güç"), new("A:LeftFoot", "Sol Ayak"), new("A:RightFoot", "Sağ Ayak"),
        new("A:AerialReach", "Kaleci: Hava Hakimiyeti"), new("A:CommandOfArea", "Kaleci: Ceza Sahası Hakimiyeti"),
        new("A:Communication", "Kaleci: İletişim"), new("A:Eccentricity", "Kaleci: Sıra Dışılık"),
        new("A:Handling", "Kaleci: Elle Kontrol"), new("A:Kicking", "Kaleci: Ayakla Oyun"),
        new("A:OneOnOnes", "Kaleci: Bire Bir"), new("A:Reflexes", "Kaleci: Refleksler"),
        new("A:RushingOut", "Kaleci: Kalesini Terk Etme"), new("A:TendencyToPunch", "Kaleci: Yumruklama Eğilimi"),
        new("A:Throwing", "Kaleci: Elle Oyun Başlatma"),
        new("A:Consistency", "Gizli: İstikrar"), new("A:ImportantMatches", "Gizli: Önemli Maçlar"),
        new("A:Versatility", "Gizli: Çok Yönlülük"), new("A:Dirtiness", "Gizli: Kirli Oyun (artması kötü)"),
        new("A:InjuryProneness", "Gizli: Sakatlığa Yatkınlık (artması kötü)"),
        new("P:Professionalism", "Karakter: Profesyonellik"), new("P:Ambition", "Karakter: Hırs"),
        new("P:Pressure", "Karakter: Baskıyla Başa Çıkma"), new("P:Temperament", "Karakter: Mizaç"),
        new("P:Loyalty", "Karakter: Sadakat"), new("P:Adaptability", "Karakter: Uyum Sağlama"),
        new("P:Sportsmanship", "Karakter: Sportmenlik"), new("P:Controversy", "Karakter: Tartışma Yaratma (artması kötü)"),
    ];

    static readonly (string Name, string[] Keys)[] FocusTemplates =
    [
        ("Kanat forvet", ["A:Acceleration", "A:Pace", "A:Dribbling", "A:Finishing", "A:OffTheBall", "A:Composure"]),
        ("Bitirici santrfor", ["A:Finishing", "A:Composure", "A:OffTheBall", "A:FirstTouch", "A:Acceleration", "A:Anticipation"]),
        ("Hedef santrfor", ["A:Heading", "A:JumpingReach", "A:Strength", "A:Finishing", "A:Bravery", "A:Balance"]),
        ("Ofansif orta saha (10 numara)", ["A:Passing", "A:Vision", "A:Technique", "A:FirstTouch", "A:Flair", "A:Decisions"]),
        ("Oyun kurucu", ["A:Passing", "A:Vision", "A:Technique", "A:FirstTouch", "A:Decisions", "A:Composure"]),
        ("Box-to-box orta saha", ["A:Stamina", "A:WorkRate", "A:Passing", "A:Tackling", "A:OffTheBall", "A:NaturalFitness"]),
        ("Ön libero / top kapan", ["A:Tackling", "A:Anticipation", "A:Positioning", "A:Concentration", "A:Teamwork", "A:Strength"]),
        ("Stoper", ["A:Marking", "A:Tackling", "A:Positioning", "A:Heading", "A:JumpingReach", "A:Strength"]),
        ("Modern bek / kanat bek", ["A:Acceleration", "A:Stamina", "A:Crossing", "A:WorkRate", "A:Tackling", "A:Teamwork"]),
        ("Kaleci", ["A:Reflexes", "A:OneOnOnes", "A:Handling", "A:AerialReach", "A:Concentration", "A:Positioning"]),
        ("Profesyonel karakter", ["P:Professionalism", "A:Determination", "P:Ambition", "P:Pressure"]),
        ("Fizik paketi", ["A:Acceleration", "A:Pace", "A:Stamina", "A:Strength", "A:Agility", "A:NaturalFitness"]),
    ];

    static string FocusName(string key) => FocusStats.FirstOrDefault(s => s.Key == key)?.Name ?? key;

    static string FocusFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fm27Editor", "career-plans-v2.json");

    FocusStore? focusStore;
    // Player ID to address, only for plans that run in the save that is loaded now.
    readonly Dictionary<int, ulong> focusRunning = [];
    readonly List<Action> focusRefreshers = [];
    object? focusData;
    int focusTicks;
    string? focusLastError;

    FocusStore Store()
    {
        // A damaged file must not be silently replaced by an empty one, so a read error is thrown.
        focusStore ??= File.Exists(FocusFile)
            ? JsonSerializer.Deserialize<FocusStore>(File.ReadAllText(FocusFile)) ?? new FocusStore()
            : new FocusStore();
        return focusStore;
    }

    void SaveFocus()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FocusFile)!);
            File.WriteAllText(FocusFile, JsonSerializer.Serialize(Store()));
        }
        catch (Exception ex) { FocusSay($"Kariyer planı kaydedilemedi: {UserMessage.For(ex)}"); }
    }

    void FocusSay(string text) => status.Text = text;

    FocusPlan PlanOf(int id, string name)
    {
        var plans = Store().Plans;
        if (!plans.TryGetValue(id, out var plan)) plans[id] = plan = new FocusPlan();
        if (name.Length > 0) plan.Name = name;
        return plan;
    }

    void RefreshFocusWindows()
    {
        foreach (var refresh in focusRefreshers.ToList())
        {
            try { refresh(); } catch (Exception) { }
        }
    }

    void RegisterFocusRefresh(Window window, Action refresh)
    {
        focusRefreshers.Add(refresh);
        window.Closed += (_, _) => focusRefreshers.Remove(refresh);
    }

    // ---------- Maliyet ----------

    /// <summary>Index in the raw attribute array, or -1 when the attribute does not count towards recommended CA.</summary>
    static int FocusRcaIndex(string key)
    {
        if (!key.StartsWith("A:", StringComparison.Ordinal)) return -1;
        var attribute = Enum.Parse<PlayerAttribute>(key[2..]);
        return Array.IndexOf(RcaCalculator.AttributeOrder, attribute) < 0 ? -1 : (int)attribute;
    }

    /// <summary>
    /// How much recommended CA one more point of the attribute costs for this player (his best position), averaged over
    /// four points so the answer has decimals. -1 when the attribute does not count.
    /// </summary>
    static double FocusCost(PlayerRecord player, string key)
    {
        int index = FocusRcaIndex(key);
        if (index < 0) return -1;
        int scale = Math.Max(1, player.AttributeScale);
        int now = RcaCalculator.Calculate(player.RawAttributes, player.Positions);
        var raw = (byte[])player.RawAttributes.Clone();
        raw[index] = (byte)Math.Min(100, raw[index] + 4 * scale);
        int points = (raw[index] - player.RawAttributes[index] + scale - 1) / scale;
        if (points <= 0) return 0;
        int up = RcaCalculator.Calculate(raw, player.Positions);
        return Math.Max(0, (up - now) / (double)points);
    }

    double StepCost(PlayerRecord player, FocusStep step)
    {
        if (step.Ca > 0) return step.Ca;
        var settings = Store().Settings;
        double cost = FocusCost(player, step.Key);
        return cost < 0 ? Math.Max(0.1, settings.NoRcaCa) : Math.Max(Math.Max(0.1, settings.MinAutoCa), cost);
    }

    static string CostText(double cost) => cost < 0 ? "CA'ya etkisi yok" : $"+1 ≈ {cost:0.0} CA";

    static int FocusValue(PlayerRecord player, string key) => key[0] == 'P'
        ? player.PersonalityValue(Enum.Parse<PersonalityAttribute>(key[2..]))
        : player.Attribute(Enum.Parse<PlayerAttribute>(key[2..]));

    void FocusWrite(PlayerRecord player, string key, int value)
    {
        var session = backend.Session;
        string name = key[2..];
        backend.Edits.Execute("Player", player.DisplayName, "Focus attribute", () =>
        {
            if (key[0] == 'P') session.Writer.SetPersonality(player, Enum.Parse<PersonalityAttribute>(name), value);
            else session.Writer.SetAttribute(player, Enum.Parse<PlayerAttribute>(name), value);
        });
    }

    static string StepText(FocusStep step) =>
        $"{FocusName(step.Key)} {(step.Target > 0 ? $"→ {step.Target}" : "+1")}  ({(step.Ca > 0 ? $"{step.Ca} CA" : "oto")})";

    // ---------- Çalıştırma ----------

    /// <summary>Called every 3 seconds by the main timer while a game is connected.</summary>
    void FocusAutoTick()
    {
        try
        {
            if (backend.SaveChanged || backend.Data is not { } data || !backend.Session.CanWrite) return;
            if (!ReferenceEquals(data, focusData))
            {
                // Load Game: every address changed, so the running list starts again.
                focusData = data;
                focusRunning.Clear();
                _ = FocusResumeAsync(data);
                return;
            }
            bool changed = false;
            foreach (var (id, address) in focusRunning.ToList())
            {
                try { changed |= FocusProcess(id, address); }
                catch (Exception ex) { FocusSay($"Kariyer planı: {UserMessage.For(ex)}"); }
            }
            if (++focusTicks % 20 == 0) FocusAgeRule();
            if (changed) { SaveFocus(); RefreshFocusWindows(); }
            focusLastError = null;
        }
        catch (Exception ex)
        {
            string message = $"Kariyer planı: {UserMessage.For(ex)}";
            if (message != focusLastError) FocusSay(message);
            focusLastError = message;
        }
    }

    async Task FocusResumeAsync(LoadedGameData data)
    {
        var store = Store();
        if (!store.Settings.AutoResume) { RefreshFocusWindows(); return; }
        var today = backend.Session.ReadGameDate();
        var wanted = store.Plans.Where(p => p.Value.Active).Select(p => p.Key).ToHashSet();
        var records = new Dictionary<int, PlayerRecord>();
        foreach (var player in data.Players)
            if (player.Id is { } id && wanted.Contains(id)) records.TryAdd(id, player);

        int resumed = 0;
        var skipped = new List<string>();
        foreach (var (id, plan) in store.Plans.ToList())
        {
            if (!plan.Active || !records.TryGetValue(id, out var player)) continue;
            // A save whose date is well before the plan's last date is most likely another career with the same player.
            if (today is { } t && DateOnly.TryParseExact(plan.LastDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var last) && t < last.AddDays(-7))
            {
                skipped.Add(plan.Name);
                continue;
            }
            try
            {
                await FocusApplySpeedAsync(player, plan);
                if (!ReferenceEquals(backend.Data, data)) return;
                focusRunning[id] = player.Address;
                resumed++;
            }
            catch (Exception ex) { FocusSay($"Kariyer planı ({plan.Name}): {UserMessage.For(ex)}"); }
        }
        if (resumed > 0 || skipped.Count > 0)
            FocusSay($"Kariyer planı: {resumed} oyuncu otomatik devam ediyor." +
                (skipped.Count > 0 ? $" Farklı kariyer olabileceği için başlatılmadı: {string.Join(", ", skipped.Take(3))}. Doğruysa Başlat'a bas." : ""));
        RefreshFocusWindows();
    }

    /// <summary>Gives the points the saved CA pays for. Returns true when the plan changed.</summary>
    bool FocusProcess(int id, ulong address)
    {
        var session = backend.Session;
        if (!Store().Plans.TryGetValue(id, out var plan)) { focusRunning.Remove(id); return false; }
        var now = session.Players.Reload(address);
        // Another player at this address means a different save was loaded.
        if (now is null || now.Id != id) { focusRunning.Remove(id); return true; }

        bool changed = false;
        if (session.ReadGameDate() is { } date)
        {
            string text = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (text != plan.LastDate) { plan.LastDate = text; changed = true; }
        }
        if (now.CurrentAbility > plan.HighestCa)
        {
            plan.Saved += now.CurrentAbility - plan.HighestCa;
            plan.HighestCa = now.CurrentAbility;
            changed = true;
        }

        var settings = Store().Settings;
        string note = "";
        for (int guard = 0; guard < 60 && plan.Done < plan.Steps.Count; guard++)
        {
            var fresh = session.Players.Reload(address);
            if (fresh is null) break;
            var step = plan.Steps[plan.Done];
            int value = FocusValue(fresh, step.Key);
            int goal = step.Target > 0 ? Math.Clamp(step.Target, 1, 20) : 20;
            // A value already at its goal costs nothing; go on to the next step.
            if (value >= goal) { plan.Done++; changed = true; continue; }
            double cost = StepCost(fresh, step);
            if (plan.Saved + 1e-9 < cost) { note = $"Sıradaki adım için {cost:0.0} CA gerekiyor"; break; }
            int recommended = RcaCalculator.Calculate(fresh);
            if (settings.Guard > 0 && recommended - fresh.CurrentAbility >= settings.Guard)
            {
                note = $"Koruma: önerilen CA {recommended}, CA {fresh.CurrentAbility}. Oyun dengeleyene kadar bekliyor.";
                break;
            }
            FocusWrite(fresh, step.Key, value + 1);
            plan.Saved -= cost;
            plan.LastGiven = $"{FocusName(step.Key)} → {value + 1}";
            if (step.Target == 0) plan.Done++;
            FocusSay($"Kariyer planı: {fresh.DisplayName} {plan.LastGiven}");
            changed = true;
        }
        if (plan.Done >= plan.Steps.Count && plan.Steps.Count > 0) note = "Plan tamamlandı";
        if (note != plan.Note) { plan.Note = note; changed = true; }
        return changed;
    }

    /// <summary>Speed for a plan player: the plan's own speed, or the age rule's speed once he is old enough.</summary>
    async Task FocusApplySpeedAsync(PlayerRecord player, FocusPlan plan)
    {
        var session = backend.Session;
        var settings = Store().Settings;
        string text = plan.Speed.Trim();
        if (text.Length == 0) return;
        if (settings.AgeRule && session.ReadGameDate() is { } today && player.AgeOn(today) is { } age && age >= settings.AgeLimit)
            text = settings.OldSpeed;
        if (ParseSpeed(text) is not { } multiplier || multiplier != 0 && !AcceleratedDevelopment.IsAllowedMultiplier(multiplier))
            throw new InvalidOperationException("Hız 1.1 ile 20 arasında olmalı (1 = normal).");
        var accel = session.AcceleratedDevelopment;
        if (multiplier > 0) await Task.Run(() => accel.Install());
        backend.Edits.Execute("Player", player.DisplayName, "Development speed", () => accel.Set(player, multiplier));
    }

    /// <summary>Every sped-up player at or over the age limit gets the age rule's speed.</summary>
    void FocusAgeRule()
    {
        var settings = Store().Settings;
        if (!settings.AgeRule) return;
        var session = backend.Session;
        if (session.ReadGameDate() is not { } today) return;
        if (ParseSpeed(settings.OldSpeed) is not { } speed || speed != 0 && !AcceleratedDevelopment.IsAllowedMultiplier(speed)) return;
        var accel = session.AcceleratedDevelopment;
        var rows = accel.Read()?.Players ?? [];
        foreach (var row in rows)
        {
            if (Math.Abs(row.Multiplier - speed) < 1e-9) continue;
            var player = session.Players.Reload(row.Address);
            if (player is null || player.Id != row.PlayerId) continue;
            if (player.AgeOn(today) is not { } age || age < settings.AgeLimit) continue;
            backend.Edits.Execute("Player", player.DisplayName, "Development speed", () => accel.Set(player, speed));
            FocusSay($"Yaş kuralı: {player.DisplayName} ({age}) hızı {SpeedText(speed)}");
        }
    }

    async Task FocusStartAsync(PlayerRecord player)
    {
        var session = backend.Session;
        if (!session.CanWrite || player.Id is not { } id) return;
        var now = session.Players.Reload(player.Address);
        if (now is null || now.Id != id) throw new InvalidOperationException("Oyuncu okunamadı. Oyuncuyu yeniden aç.");
        var plan = PlanOf(id, now.DisplayName);
        if (plan.Steps.Count == 0) throw new InvalidOperationException($"{now.DisplayName}: önce plana adım ekle.");
        await FocusApplySpeedAsync(now, plan);
        // 0 means a new plan; otherwise CA gained while the editor was closed still counts.
        if (plan.HighestCa == 0) plan.HighestCa = now.CurrentAbility;
        if (session.ReadGameDate() is { } date) plan.LastDate = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        plan.Active = true;
        focusRunning[id] = now.Address;
        focusData ??= backend.Data;
        SaveFocus();
        RefreshFocusWindows();
    }

    void FocusStop(int id)
    {
        if (Store().Plans.TryGetValue(id, out var plan)) plan.Active = false;
        focusRunning.Remove(id);
        SaveFocus();
        RefreshFocusWindows();
    }

    PlayerRecord? FocusRecordById(int id) => backend.Data?.Players.FirstOrDefault(p => p.Id == id);

    // ---------- Arayüz ----------

    Button FocusButton(string text, Action click)
    {
        var button = new Button { Content = text };
        button.Click += (_, _) =>
        {
            try { click(); }
            catch (Exception ex) { FocusSay($"Kariyer planı: {UserMessage.For(ex)}"); }
        };
        return button;
    }

    Button FocusButtonAsync(string text, Func<Task> click)
    {
        var button = new Button { Content = text };
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await click(); }
            catch (Exception ex) { FocusSay($"Kariyer planı: {UserMessage.For(ex)}"); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    static StackPanel FocusRow(params Control[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var control in controls) row.Children.Add(control);
        return row;
    }

    static TextBlock FocusLabel(string text, bool bold = false) => new()
    {
        Text = text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
    };

    Window FocusWindow(string title, Control content, double width, double height)
    {
        var window = new Window
        {
            Title = title, Width = width, Height = height,
            Content = new ScrollViewer { Content = content },
        };
        window.Show(this);
        return window;
    }

    /// <summary>"oto" or empty = 0 (automatic); otherwise a whole number of CA. Null when invalid.</summary>
    static int? ParseStepCa(string? text)
    {
        var t = (text ?? "").Trim().ToLowerInvariant();
        if (t.Length == 0 || t == "oto" || t == "0") return 0;
        return int.TryParse(t, out int value) && value >= 1 && value <= 50 ? value : null;
    }

    void AddFocusAttributes(StackPanel panel, PlayerRecord? player, bool isSquadMode,
        Func<IReadOnlyList<PlayerRecord>>? getSelectedPlayers, Action<string>? onStatus)
    {
        var session = backend.Session;
        if (session is null || !session.CanWrite) return;
        Button Wide(Button b) { b.HorizontalAlignment = HorizontalAlignment.Stretch; b.HorizontalContentAlignment = HorizontalAlignment.Center; return b; }
        if (isSquadMode)
        {
            panel.Children.Add(Wide(FocusButton("Toplu kariyer planı", () => ShowBulkFocusPlan(getSelectedPlayers?.Invoke() ?? []))));
        }
        else if (player?.Id is not null)
        {
            panel.Children.Add(Wide(FocusButton("Kariyer planı", () => ShowFocusPlan(player))));
        }
        panel.Children.Add(Wide(FocusButton("Kariyer planları: genel bakış", ShowFocusOverview)));
    }

    void ShowFocusPlan(PlayerRecord player)
    {
        if (player.Id is not { } id) return;
        var session = backend.Session;
        var current = session.Players.Reload(player.Address) ?? player;
        var plan = PlanOf(id, current.DisplayName);

        var stat = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 420 };
        void FillChoices(PlayerRecord p)
        {
            int selected = Math.Max(0, stat.SelectedIndex);
            stat.ItemsSource = FocusStats.Select(s =>
                new FocusChoice(s.Key, $"{s.Name}   [{FocusValue(p, s.Key)}]   {CostText(FocusCost(p, s.Key))}")).ToList();
            stat.SelectedIndex = selected;
        }
        FillChoices(current);

        var ca = new TextBox { Watermark = "oto", Width = 70 };
        ToolTip.SetTip(ca, "Boş veya 'oto': özelliğin bu oyuncu için gerçek maliyeti kadar CA. Sayı: sabit CA.");
        var target = new TextBox { Watermark = "+1", Width = 70 };
        ToolTip.SetTip(target, "Boş: tek +1. Sayı: özellik bu değere ulaşana kadar her seferinde +1 (ör. 15).");
        var count = new TextBox { Text = "1", Width = 60 };
        var template = new ComboBox { ItemsSource = FocusTemplates.Select(t => t.Name).ToList(), SelectedIndex = 0, Width = 240 };
        var rounds = new TextBox { Text = "2", Width = 60 };
        ToolTip.SetTip(rounds, "Şablondaki özellikler sırayla kaç tur eklensin (her tur her özelliğe +1).");
        var list = new ListBox { Height = 260 };
        var speed = new TextBox { Text = plan.Speed, Watermark = "boş = değiştirme", Width = 140 };
        var state = new TextBlock { TextWrapping = TextWrapping.Wrap };

        void Refresh()
        {
            var fresh = session.Players.Reload(player.Address);
            if (fresh is not null && fresh.Id == id) { current = fresh; }
            int selected = list.SelectedIndex;
            list.ItemsSource = plan.Steps.Select((s, i) =>
                $"{(i < plan.Done ? "✓" : i == plan.Done ? "►" : "  ")} {i + 1}. {StepText(s)}").ToList();
            if (selected < plan.Steps.Count) list.SelectedIndex = selected;
            string run = focusRunning.ContainsKey(id) ? "ÇALIŞIYOR" : plan.Active ? "OTOMATİK (kariyer yüklenince başlar)" : "DURUYOR";
            int recommended = RcaCalculator.Calculate(current);
            state.Text = $"{run}: {plan.Done}/{plan.Steps.Count} adım tamam, biriken CA: {plan.Saved:0.0}\n" +
                         $"CA {current.CurrentAbility} / PA {current.PotentialAbility}, önerilen CA {recommended}" +
                         (plan.LastGiven.Length > 0 ? $"\nSon verilen: {plan.LastGiven}" : "") +
                         (plan.Note.Length > 0 ? $"\n{plan.Note}" : "");
        }

        void Changed() { SaveFocus(); Refresh(); }

        void AddSteps(IEnumerable<FocusStep> steps) { plan.Steps.AddRange(steps); Changed(); }

        var add = FocusButton("Ekle", () =>
        {
            if (stat.SelectedItem is not FocusChoice chosen) return;
            if (ParseStepCa(ca.Text) is not { } cost) { FocusSay("CA boş/oto ya da 1-50 arası bir sayı olmalı."); return; }
            int goal = 0;
            if (!string.IsNullOrWhiteSpace(target.Text) && (!int.TryParse(target.Text.Trim(), out goal) || goal < 1 || goal > 20))
            { FocusSay("Hedef 1 ile 20 arasında olmalı."); return; }
            if (!int.TryParse(count.Text, out int times) || times < 1 || times > 20) { FocusSay("Adet 1 ile 20 arasında olmalı."); return; }
            if (goal > 0) times = 1;
            AddSteps(Enumerable.Range(0, times).Select(_ => new FocusStep { Key = chosen.Key, Ca = cost, Target = goal }));
        });

        var addTemplate = FocusButton("Şablonu ekle", () =>
        {
            if (template.SelectedIndex < 0) return;
            if (ParseStepCa(ca.Text) is not { } cost) { FocusSay("CA boş/oto ya da 1-50 arası bir sayı olmalı."); return; }
            if (!int.TryParse(rounds.Text, out int times) || times < 1 || times > 10) { FocusSay("Tur 1 ile 10 arasında olmalı."); return; }
            var keys = FocusTemplates[template.SelectedIndex].Keys;
            AddSteps(Enumerable.Range(0, times).SelectMany(_ => keys).Select(k => new FocusStep { Key = k, Ca = cost }));
        });

        void Move(int by)
        {
            int i = list.SelectedIndex, j = i + by;
            // Finished steps stay where they are.
            if (i < plan.Done || j < plan.Done || j >= plan.Steps.Count) return;
            (plan.Steps[i], plan.Steps[j]) = (plan.Steps[j], plan.Steps[i]);
            Changed();
            list.SelectedIndex = j;
        }

        var remove = FocusButton("Seçileni sil", () =>
        {
            int i = list.SelectedIndex;
            if (i < 0 || i >= plan.Steps.Count) return;
            plan.Steps.RemoveAt(i);
            if (i < plan.Done) plan.Done--;
            Changed();
        });
        var clear = FocusButton("Hepsini sil", () =>
        {
            plan.Steps.Clear(); plan.Done = 0; plan.Saved = 0; plan.HighestCa = 0; plan.Note = ""; plan.LastGiven = "";
            Changed();
        });

        var start = FocusButtonAsync("Başlat / Devam et", async () =>
        {
            var text = speed.Text?.Trim() ?? "";
            if (text.Length > 0 && (ParseSpeed(text) is not { } m || m != 0 && !AcceleratedDevelopment.IsAllowedMultiplier(m)))
            { FocusSay("Hız 1.1 ile 20 arasında olmalı (1 = normal)."); return; }
            plan.Speed = text;
            await FocusStartAsync(player);
            FocusSay($"Kariyer planı çalışıyor: {plan.Name}.");
            Refresh();
        });
        var stop = FocusButton("Durdur", () => FocusStop(id));
        var reset = FocusButton("Baştan başlat", () =>
        {
            focusRunning.Remove(id);
            plan.Active = false; plan.Done = 0; plan.Saved = 0; plan.HighestCa = 0; plan.Note = ""; plan.LastGiven = "";
            Changed();
        });

        Window? window = null;
        var copy = FocusButtonAsync("Kopyala (paylaş)", async () =>
        {
            if (window is null || TopLevel.GetTopLevel(window)?.Clipboard is not { } clipboard) return;
            var share = new FocusShare { Steps = plan.Steps.Select(s => new FocusStep { Key = s.Key, Ca = s.Ca, Target = s.Target }).ToList(), Speed = plan.Speed };
            await clipboard.SetTextAsync(JsonSerializer.Serialize(share));
            FocusSay("Plan panoya kopyalandı. Başka oyuncunun planında 'Yapıştır'a bas ya da metni arkadaşına gönder.");
        });
        var paste = FocusButtonAsync("Yapıştır", async () =>
        {
            if (window is null || TopLevel.GetTopLevel(window)?.Clipboard is not { } clipboard) return;
            var text = await clipboard.GetTextAsync();
            FocusShare? share = null;
            try { share = string.IsNullOrWhiteSpace(text) ? null : JsonSerializer.Deserialize<FocusShare>(text); } catch (JsonException) { }
            var steps = share?.Steps.Where(s => FocusStats.Any(f => f.Key == s.Key)).ToList() ?? [];
            if (steps.Count == 0) { FocusSay("Panoda geçerli bir kariyer planı yok."); return; }
            focusRunning.Remove(id);
            plan.Active = false;
            plan.Steps = steps; plan.Done = 0; plan.Saved = 0; plan.HighestCa = 0; plan.Note = ""; plan.LastGiven = "";
            if (share!.Speed.Length > 0) { plan.Speed = share.Speed; speed.Text = share.Speed; }
            Changed();
            FocusSay($"{steps.Count} adımlık plan yapıştırıldı. Başlatmak için 'Başlat / Devam et'e bas.");
        });

        var content = new StackPanel { Spacing = 8, Margin = new Thickness(12) };
        content.Children.Add(FocusLabel("Özellik  [şu anki değer]  +1 puanın bu oyuncuya maliyeti", true));
        content.Children.Add(stat);
        content.Children.Add(FocusRow(FocusLabel("CA"), ca, FocusLabel("Hedef"), target, FocusLabel("Adet"), count, add));
        content.Children.Add(FocusRow(FocusLabel("Şablon"), template, FocusLabel("Tur"), rounds, addTemplate));
        content.Children.Add(list);
        content.Children.Add(FocusRow(FocusButton("Yukarı", () => Move(-1)), FocusButton("Aşağı", () => Move(1)), remove, clear));
        content.Children.Add(FocusRow(FocusLabel("Hız"), speed));
        content.Children.Add(FocusRow(start, stop, reset));
        content.Children.Add(FocusRow(copy, paste, FocusButton("Ayarlar", ShowFocusSettings)));
        content.Children.Add(state);

        window = FocusWindow($"Kariyer planı: {current.DisplayName}", content, 640, 760);
        RegisterFocusRefresh(window, () => { Refresh(); FillChoices(current); });
        Refresh();
    }

    void ShowBulkFocusPlan(IReadOnlyList<PlayerRecord> players)
    {
        var targets = players.Where(p => p.Id is not null).ToList();
        if (targets.Count == 0) { FocusSay("Önce kadroda oyuncuları işaretle."); return; }

        var template = new ComboBox { ItemsSource = FocusTemplates.Select(t => t.Name).ToList(), SelectedIndex = 0, Width = 260 };
        var rounds = new TextBox { Text = "2", Width = 60 };
        var ca = new TextBox { Watermark = "oto", Width = 70 };
        var speed = new TextBox { Watermark = "boş = değiştirme", Width = 140 };
        var replace = new CheckBox { Content = "Mevcut planların yerine yaz (işaretsizse sona ekler)", IsChecked = true };
        var result = new TextBlock { TextWrapping = TextWrapping.Wrap };

        var apply = FocusButtonAsync("Uygula ve başlat", async () =>
        {
            if (ParseStepCa(ca.Text) is not { } cost) { FocusSay("CA boş/oto ya da 1-50 arası bir sayı olmalı."); return; }
            if (!int.TryParse(rounds.Text, out int times) || times < 1 || times > 10) { FocusSay("Tur 1 ile 10 arasında olmalı."); return; }
            var text = speed.Text?.Trim() ?? "";
            if (text.Length > 0 && (ParseSpeed(text) is not { } m || m != 0 && !AcceleratedDevelopment.IsAllowedMultiplier(m)))
            { FocusSay("Hız 1.1 ile 20 arasında olmalı (1 = normal)."); return; }
            var keys = FocusTemplates[Math.Max(0, template.SelectedIndex)].Keys;
            int done = 0;
            var failed = new List<string>();
            foreach (var player in targets)
            {
                try
                {
                    var plan = PlanOf(player.Id!.Value, player.DisplayName);
                    if (replace.IsChecked == true)
                    {
                        focusRunning.Remove(player.Id.Value);
                        plan.Steps.Clear(); plan.Done = 0; plan.Saved = 0; plan.HighestCa = 0; plan.Note = ""; plan.LastGiven = "";
                    }
                    plan.Steps.AddRange(Enumerable.Range(0, times).SelectMany(_ => keys).Select(k => new FocusStep { Key = k, Ca = cost }));
                    if (text.Length > 0) plan.Speed = text;
                    await FocusStartAsync(player);
                    done++;
                }
                catch (Exception ex) { failed.Add($"{player.DisplayName}: {UserMessage.For(ex)}"); }
            }
            SaveFocus();
            result.Text = $"{done} oyuncuya plan uygulandı." + (failed.Count > 0 ? $"\nOlmayanlar: {string.Join("; ", failed.Take(3))}" : "");
            FocusSay($"Toplu kariyer planı: {done} oyuncu.");
        });

        var content = new StackPanel { Spacing = 8, Margin = new Thickness(12) };
        content.Children.Add(FocusLabel($"Seçili {targets.Count} oyuncu: {string.Join(", ", targets.Take(8).Select(p => p.DisplayName))}{(targets.Count > 8 ? "…" : "")}", true));
        content.Children.Add(FocusRow(FocusLabel("Şablon"), template, FocusLabel("Tur"), rounds));
        content.Children.Add(FocusRow(FocusLabel("CA"), ca, FocusLabel("Hız"), speed));
        content.Children.Add(replace);
        content.Children.Add(apply);
        content.Children.Add(result);
        FocusWindow("Toplu kariyer planı", content, 600, 360);
    }

    void ShowFocusOverview()
    {
        var list = new ListBox { Height = 420 };
        var ids = new List<int>();

        void Refresh()
        {
            int selected = list.SelectedIndex;
            ids.Clear();
            var rows = new List<string>();
            foreach (var (id, plan) in Store().Plans.OrderBy(p => p.Value.Name, StringComparer.CurrentCulture))
            {
                ids.Add(id);
                string run = focusRunning.ContainsKey(id) ? "ÇALIŞIYOR" : plan.Active ? "otomatik" : "duruyor";
                rows.Add($"{plan.Name} — {run} — {plan.Done}/{plan.Steps.Count} adım — biriken {plan.Saved:0.0} CA — " +
                         $"en yüksek CA {plan.HighestCa}{(plan.Speed.Length > 0 ? $" — hız {plan.Speed}" : "")}" +
                         (plan.LastGiven.Length > 0 ? $" — son: {plan.LastGiven}" : "") +
                         (plan.Note.Length > 0 ? $" — {plan.Note}" : ""));
            }
            list.ItemsSource = rows;
            if (selected < rows.Count) list.SelectedIndex = selected;
        }

        int? Selected() => list.SelectedIndex >= 0 && list.SelectedIndex < ids.Count ? ids[list.SelectedIndex] : null;

        var open = FocusButton("Planı aç", () =>
        {
            if (Selected() is not { } id) return;
            if (FocusRecordById(id) is { } record) ShowFocusPlan(record);
            else FocusSay("Bu oyuncu yüklü kariyerde bulunamadı (Load Game yapılmış olmalı).");
        });
        var start = FocusButtonAsync("Başlat", async () =>
        {
            if (Selected() is not { } id) return;
            if (FocusRecordById(id) is not { } record) { FocusSay("Bu oyuncu yüklü kariyerde bulunamadı."); return; }
            await FocusStartAsync(record);
            Refresh();
        });
        var stop = FocusButton("Durdur", () => { if (Selected() is { } id) FocusStop(id); });
        var delete = FocusButton("Planı sil", () =>
        {
            if (Selected() is not { } id) return;
            focusRunning.Remove(id);
            Store().Plans.Remove(id);
            SaveFocus();
            RefreshFocusWindows();
        });

        var content = new StackPanel { Spacing = 8, Margin = new Thickness(12) };
        content.Children.Add(FocusLabel("Planı olan tüm oyuncular", true));
        content.Children.Add(list);
        content.Children.Add(FocusRow(open, start, stop, delete, FocusButton("Ayarlar", ShowFocusSettings)));
        var window = FocusWindow("Kariyer planları", content, 900, 560);
        RegisterFocusRefresh(window, Refresh);
        Refresh();
    }

    void ShowFocusSettings()
    {
        var s = Store().Settings;
        var autoResume = new CheckBox { Content = "Kariyer yüklenince planlar otomatik devam etsin", IsChecked = s.AutoResume };
        var guard = new TextBox { Text = s.Guard.ToString(CultureInfo.InvariantCulture), Width = 70 };
        var minAuto = new TextBox { Text = s.MinAutoCa.ToString(CultureInfo.InvariantCulture), Width = 70 };
        var noRca = new TextBox { Text = s.NoRcaCa.ToString(CultureInfo.InvariantCulture), Width = 70 };
        var ageRule = new CheckBox { Content = "Yaş kuralı açık", IsChecked = s.AgeRule };
        var ageLimit = new TextBox { Text = s.AgeLimit.ToString(CultureInfo.InvariantCulture), Width = 70 };
        var oldSpeed = new TextBox { Text = s.OldSpeed, Width = 70 };

        static double? Number(string? text) =>
            double.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;

        Window? window = null;
        var save = FocusButton("Kaydet", () =>
        {
            if (!int.TryParse(guard.Text, out int g) || g < 0 || g > 50) { FocusSay("Koruma 0 ile 50 arasında olmalı (0 = kapalı)."); return; }
            if (Number(minAuto.Text) is not { } min || min < 0.1 || min > 20) { FocusSay("En düşük otomatik maliyet 0.1 ile 20 arasında olmalı."); return; }
            if (Number(noRca.Text) is not { } nr || nr < 0.1 || nr > 50) { FocusSay("CA'ya etkisi olmayan özellik maliyeti 0.1 ile 50 arasında olmalı."); return; }
            if (!int.TryParse(ageLimit.Text, out int age) || age < 15 || age > 45) { FocusSay("Yaş sınırı 15 ile 45 arasında olmalı."); return; }
            var speedText = oldSpeed.Text?.Trim() ?? "1";
            if (ParseSpeed(speedText) is not { } sp || sp != 0 && !AcceleratedDevelopment.IsAllowedMultiplier(sp)) { FocusSay("Yaş sınırından sonraki hız 1 ile 20 arasında olmalı."); return; }
            s.AutoResume = autoResume.IsChecked == true;
            s.Guard = g; s.MinAutoCa = min; s.NoRcaCa = nr;
            s.AgeRule = ageRule.IsChecked == true; s.AgeLimit = age; s.OldSpeed = speedText;
            SaveFocus();
            if (s.AgeRule) FocusAgeRule();
            FocusSay("Kariyer planı ayarları kaydedildi.");
            window?.Close();
        });

        var content = new StackPanel { Spacing = 10, Margin = new Thickness(12) };
        content.Children.Add(autoResume);
        content.Children.Add(FocusRow(FocusLabel("Geri çekme koruması: önerilen CA, CA'yı bu kadar geçerse bekle (0 = kapalı)"), guard));
        content.Children.Add(FocusRow(FocusLabel("Otomatik maliyette en düşük CA"), minAuto));
        content.Children.Add(FocusRow(FocusLabel("CA'ya etkisi olmayan özellikler (gizli, karakter) için CA"), noRca));
        content.Children.Add(ageRule);
        content.Children.Add(FocusRow(FocusLabel("Bu yaş ve üstü"), ageLimit, FocusLabel("hız"), oldSpeed, FocusLabel("olsun (1 = normal)")));
        content.Children.Add(FocusLabel("Yaş kuralı hız verilmiş bütün oyunculara uygulanır, kariyer planı olmayanlara da."));
        content.Children.Add(save);
        window = FocusWindow("Kariyer planı ayarları", content, 640, 420);
    }
}
