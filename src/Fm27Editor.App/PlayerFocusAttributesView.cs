using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Presets;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    sealed class FocusStep
    {
        public string Key { get; set; } = "";
        public int Ca { get; set; } = 3;
    }

    sealed class FocusPlan
    {
        public List<FocusStep> Steps { get; set; } = [];
        public int Done { get; set; }
        public int Saved { get; set; }
        public int HighestCa { get; set; }
        public string Speed { get; set; } = "";
    }

    sealed record FocusStat(string Key, string Name)
    {
        public override string ToString() => Name;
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

    static string FocusName(string key) => FocusStats.FirstOrDefault(s => s.Key == key)?.Name ?? key;

    static string FocusFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fm27Editor", "career-plans.json");

    Dictionary<int, FocusPlan>? focusPlanMap;
    // Player ID to address, only for plans that are running now.
    readonly Dictionary<int, ulong> focusRunning = [];
    DispatcherTimer? focusTimer;
    object? focusSession;
    Action<string>? focusStatus;
    Action? focusRefresh;

    Dictionary<int, FocusPlan> FocusPlanMap()
    {
        if (focusPlanMap is not null) return focusPlanMap;
        // A damaged file must not be silently replaced by an empty one, so a read error is thrown.
        focusPlanMap = File.Exists(FocusFile)
            ? JsonSerializer.Deserialize<Dictionary<int, FocusPlan>>(File.ReadAllText(FocusFile)) ?? []
            : [];
        return focusPlanMap;
    }

    void SaveFocusPlans()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FocusFile)!);
        File.WriteAllText(FocusFile, JsonSerializer.Serialize(FocusPlanMap()));
    }

    void AddFocusAttributes(StackPanel panel, PlayerRecord? player, Action<string>? onStatus)
    {
        var session = backend.Session;
        if (player?.Id is not { } id || session is null || !session.CanWrite) return;
        var open = new Button { Content = "Kariyer planı", HorizontalAlignment = HorizontalAlignment.Stretch };
        open.Click += (_, _) =>
        {
            try { ShowFocusPlan(player, id, onStatus); }
            catch (Exception ex) { onStatus?.Invoke($"Kariyer planı: {UserMessage.For(ex)}"); }
        };
        panel.Children.Add(open);
    }

    void ShowFocusPlan(PlayerRecord player, int id, Action<string>? onStatus)
    {
        focusStatus = onStatus;
        var plans = FocusPlanMap();
        if (!plans.TryGetValue(id, out var plan)) plans[id] = plan = new FocusPlan();

        var stat = new ComboBox { ItemsSource = FocusStats, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var ca = new TextBox { Text = "3", Width = 60 };
        var count = new TextBox { Text = "1", Width = 60 };
        var speed = new TextBox { Text = plan.Speed, Watermark = "boş = değiştirme", Width = 140 };
        var list = new ListBox { Height = 280 };
        var state = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };

        void Refresh()
        {
            int selected = list.SelectedIndex;
            list.ItemsSource = plan.Steps.Select((s, i) =>
                $"{(i < plan.Done ? "✓" : i == plan.Done ? "►" : " ")} {i + 1}. {FocusName(s.Key)}  ({s.Ca} CA)").ToList();
            if (selected < plan.Steps.Count) list.SelectedIndex = selected;
            state.Text = $"{(focusRunning.ContainsKey(id) ? "ÇALIŞIYOR" : "DURUYOR")}: {plan.Done}/{plan.Steps.Count} adım tamam, " +
                         $"biriken CA: {plan.Saved}, planın toplam kalan CA ihtiyacı: {Math.Max(0, plan.Steps.Skip(plan.Done).Sum(s => s.Ca) - plan.Saved)}";
        }

        void Changed()
        {
            try { SaveFocusPlans(); }
            catch (Exception ex) { onStatus?.Invoke($"Plan kaydedilemedi: {UserMessage.For(ex)}"); }
            Refresh();
        }

        Button Make(string text, Action click)
        {
            var button = new Button { Content = text };
            button.Click += (_, _) =>
            {
                try { click(); }
                catch (Exception ex) { onStatus?.Invoke($"Kariyer planı: {UserMessage.For(ex)}"); }
            };
            return button;
        }

        var add = Make("Ekle", () =>
        {
            if (stat.SelectedItem is not FocusStat chosen) return;
            if (!int.TryParse(ca.Text, out int cost) || cost < 1 || !int.TryParse(count.Text, out int times) || times < 1 || times > 20)
            { onStatus?.Invoke("CA en az 1, adet 1 ile 20 arasında olmalı."); return; }
            for (int i = 0; i < times; i++) plan.Steps.Add(new FocusStep { Key = chosen.Key, Ca = cost });
            Changed();
        });
        var remove = Make("Seçileni sil", () =>
        {
            int i = list.SelectedIndex;
            if (i < 0 || i >= plan.Steps.Count) return;
            plan.Steps.RemoveAt(i);
            if (i < plan.Done) plan.Done--;
            Changed();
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

        var start = Make("Başlat / Devam et", () => _ = StartFocusAsync());
        var stop = Make("Durdur", () => { focusRunning.Remove(id); Changed(); });
        var reset = Make("Baştan başlat", () =>
        {
            focusRunning.Remove(id);
            plan.Done = 0; plan.Saved = 0; plan.HighestCa = 0;
            Changed();
        });

        async Task StartFocusAsync()
        {
            try
            {
                var session = backend.Session;
                if (session is null || !session.CanWrite) return;
                var now = session.Players.Reload(player.Address);
                if (now is null || now.Id != id) { onStatus?.Invoke("Oyuncu okunamadı. Oyuncuyu yeniden aç."); return; }
                if (plan.Steps.Count == 0) { onStatus?.Invoke("Önce plana adım ekle."); return; }

                var text = speed.Text?.Trim() ?? "";
                if (text.Length > 0)
                {
                    if (ParseSpeed(text) is not { } multiplier || multiplier != 0 && !AcceleratedDevelopment.IsAllowedMultiplier(multiplier))
                    { onStatus?.Invoke("Hız 1.1 ile 20 arasında olmalı (1 = normal)."); return; }
                    var accel = session.AcceleratedDevelopment;
                    if (multiplier > 0) await Task.Run(() => accel.Install());
                    backend.Edits.Execute("Player", now.DisplayName, "Development speed", () => accel.Set(now, multiplier));
                }
                plan.Speed = text;

                if (!ReferenceEquals(focusSession, session)) { focusRunning.Clear(); focusSession = session; }
                // 0 means a new plan; otherwise CA gained while the editor was closed still counts.
                if (plan.HighestCa == 0) plan.HighestCa = now.CurrentAbility;
                focusRunning[id] = player.Address;
                if (focusTimer is null)
                {
                    focusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                    focusTimer.Tick += (_, _) => FocusTick();
                }
                focusTimer.Start();
                Changed();
                onStatus?.Invoke($"Kariyer planı çalışıyor: {now.DisplayName}.");
            }
            catch (Exception ex) { onStatus?.Invoke($"Kariyer planı: {UserMessage.For(ex)}"); }
        }

        StackPanel Row(params Control[] controls)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (var control in controls) row.Children.Add(control);
            return row;
        }
        TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };

        var content = new StackPanel { Spacing = 8, Margin = new Thickness(12) };
        content.Children.Add(stat);
        content.Children.Add(Row(Label("Kaç CA'da"), ca, Label("Adet"), count, add));
        content.Children.Add(list);
        content.Children.Add(Row(Make("Yukarı", () => Move(-1)), Make("Aşağı", () => Move(1)), remove));
        content.Children.Add(Row(Label("Hız"), speed));
        content.Children.Add(Row(start, stop, reset));
        content.Children.Add(state);

        var window = new Window
        {
            Title = $"Kariyer planı: {player.DisplayName}",
            Width = 520,
            Height = 600,
            Content = new ScrollViewer { Content = content },
        };
        focusRefresh = Refresh;
        Refresh();
        window.Show(this);
    }

    void FocusTick()
    {
        var session = backend.Session;
        if (session is null || !session.CanWrite || !ReferenceEquals(session, focusSession))
        {
            focusRunning.Clear();
            focusTimer?.Stop();
            focusRefresh?.Invoke();
            return;
        }
        foreach (var (id, address) in focusRunning.ToList())
        {
            try
            {
                var now = session.Players.Reload(address);
                // Another player at this address means a different save was loaded.
                if (now is null || now.Id != id) { focusRunning.Remove(id); focusRefresh?.Invoke(); continue; }
                var plan = FocusPlanMap()[id];
                if (now.CurrentAbility <= plan.HighestCa) continue;
                plan.Saved += now.CurrentAbility - plan.HighestCa;
                plan.HighestCa = now.CurrentAbility;

                while (plan.Done < plan.Steps.Count)
                {
                    var step = plan.Steps[plan.Done];
                    var fresh = session.Players.Reload(address);
                    if (fresh is null) break;
                    var parts = step.Key.Split(':');
                    bool personality = parts[0] == "P";
                    int value = personality
                        ? fresh.PersonalityValue(Enum.Parse<PersonalityAttribute>(parts[1]))
                        : fresh.Attribute(Enum.Parse<PlayerAttribute>(parts[1]));
                    // A value that is already 20 costs nothing; go on to the next step.
                    if (value >= 20) { plan.Done++; continue; }
                    if (plan.Saved < step.Ca) break;

                    backend.Edits.Execute("Player", fresh.DisplayName, "Focus attribute", () =>
                    {
                        if (personality) session.Writer.SetPersonality(fresh, Enum.Parse<PersonalityAttribute>(parts[1]), value + 1);
                        else session.Writer.SetAttribute(fresh, Enum.Parse<PlayerAttribute>(parts[1]), value + 1);
                    });
                    plan.Saved -= step.Ca;
                    plan.Done++;
                    focusStatus?.Invoke($"Kariyer planı: {fresh.DisplayName} {FocusName(step.Key)} -> {value + 1}");
                    SaveFocusPlans();
                }
                SaveFocusPlans();
                focusRefresh?.Invoke();
            }
            catch (Exception ex) { focusStatus?.Invoke($"Kariyer planı: {UserMessage.For(ex)}"); }
        }
    }
}
