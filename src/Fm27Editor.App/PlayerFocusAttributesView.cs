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
        // The step waits until the player's CA reaches this value (0 = no condition).
        public int MinCa { get; set; }
    }

    /// <summary>A value raised or lowered one point every <see cref="Days"/> game days until <see cref="Target"/>, paying no CA:
    /// hidden attributes, personality and position familiarity.</summary>
    sealed class FocusTarget
    {
        public string Key { get; set; } = "";
        public int Target { get; set; }
        public int Days { get; set; } = 30;
        public string LastDate { get; set; } = "";
        // Set by the attribute/position lowering card: the value only goes down and CA drops by what each point was worth.
        public bool Drop { get; set; }
        // Lowering targets only run while the owner has them started (they start stopped).
        public bool Running { get; set; }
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
        // Attribute values (A: keys) after the plan's own last change; the game's own rises above them are taken back.
        public Dictionary<string, int> Locked { get; set; } = [];
        // The same, as stored values (1-100): the game also grows attributes within a displayed point, and that spends CA too.
        // Replaces Locked, which held displayed values and missed those part-point rises.
        public Dictionary<string, int> LockedRaw { get; set; } = [];
        // "yyyy-MM-dd|CA" once per game day while the plan runs; used for the finish estimate and the chart.
        public List<string> History { get; set; } = [];
        public List<int> TraitsGiven { get; set; } = [];
        // Traits the user picked, given in this order once development is finished.
        public List<int> TraitQueue { get; set; } = [];
        public string LastTraitDate { get; set; } = "";
        // Injury proneness is lowered one point every InjuryDays game days down to InjuryTarget (0 = off); no CA is spent.
        public int InjuryTarget { get; set; }
        public int InjuryDays { get; set; } = 30;
        public string LastInjuryDate { get; set; } = "";
        // Free targets (hidden, personality, positions); the injury fields above are moved here on first use.
        public List<FocusTarget> Targets { get; set; } = [];
        // "yyyy-MM-dd|key=value;..." about once a game week, for the development report.
        public List<string> Snapshots { get; set; } = [];
    }

    sealed class FocusCustomTemplate
    {
        public string Name { get; set; } = "";
        public List<FocusStep> Steps { get; set; } = [];
    }

    sealed record FocusTemplateItem(string Name, IReadOnlyList<FocusStep> Steps, bool Custom)
    {
        public override string ToString() => Custom ? $"★ {Name}" : Name;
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
        public bool OpenCenterOnLoad { get; set; } = true;
        public int RoleMaxPerAttribute { get; set; } = 4;
        public bool AutoYouth { get; set; }
        public int AutoYouthMaxAge { get; set; } = 21;
        public int AutoYouthMinPa { get; set; } = 140;
        public string AutoYouthSpeed { get; set; } = "2";
        public bool Traits { get; set; } = true;
        public int TraitDays { get; set; } = 45;
        // When the next step would put the recommended CA above PA, raise PA (to at most AutoPaMax) so the game can keep
        // raising CA and the plan does not stall short of its end.
        public bool AutoPa { get; set; }
        // While a plan has steps left, attributes the game raises by itself go back and the CA it grew is spent by the
        // plan instead, so only the plan decides where development goes.
        public bool PlanOnly { get; set; } = true;
        // Our first team's Tactical Understanding rises are multiplied by this each game day (1 = off).
        public double TacticSpeed { get; set; } = 1;
        // Step of the PA - / PA + buttons.
        public int PaStep { get; set; } = 1;
        public int AutoPaMax { get; set; } = 200;
        public int TraitMax { get; set; } = 4;
        public string DeskFormation { get; set; } = "4-3-3";
        public bool BriefingOnLoad { get; set; } = true;
        public bool TurkishDefaultApplied { get; set; }
        public int RadarMaxAge { get; set; } = 19;
        public int RadarMinPa { get; set; } = 130;
    }

    sealed class FocusStore
    {
        public Dictionary<int, FocusPlan> Plans { get; set; } = [];
        public FocusSettings Settings { get; set; } = new();
        public List<FocusCustomTemplate> Templates { get; set; } = [];
        // Squad board starting point per player: "yyyy-MM-dd|CA|PA".
        public Dictionary<int, string> Baselines { get; set; } = [];
        public List<string> RecentOpponents { get; set; } = [];
        // Young players already shown on the youth radar, so new arrivals stand out.
        public List<int> SeenYouth { get; set; } = [];
        // Assistant: my eleven per formation, one "playerId|position|roleId" per slot (empty parts = automatic).
        public Dictionary<string, List<string>> MyLineups { get; set; } = [];
        // Personel Merkezi: wanted head count per staff job code.
        public Dictionary<int, int> StaffQuota { get; set; } = [];
        // Development speeds set by hand (bulk menu, speed screen, speed groups): player ID → "multiplier|yyyy-MM-dd"
        // (game date when set). The game forgets them when a save is loaded; they are set again on the next load.
        public Dictionary<int, string> Speeds { get; set; } = [];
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
        new("M:Goalkeeper", "Mevki: Kaleci"), new("M:DefenderLeft", "Mevki: Sol Bek"), new("M:DefenderCentral", "Mevki: Stoper"),
        new("M:DefenderRight", "Mevki: Sağ Bek"), new("M:WingBackLeft", "Mevki: Sol Kanat Bek"), new("M:WingBackRight", "Mevki: Sağ Kanat Bek"),
        new("M:DefensiveMidfielder", "Mevki: Defansif Orta Saha"), new("M:MidfielderLeft", "Mevki: Sol Orta Saha"),
        new("M:MidfielderCentral", "Mevki: Merkez Orta Saha"), new("M:MidfielderRight", "Mevki: Sağ Orta Saha"),
        new("M:AttackingMidLeft", "Mevki: Sol Kanat (OOS)"), new("M:AttackingMidCentral", "Mevki: Ofansif Orta Saha"),
        new("M:AttackingMidRight", "Mevki: Sağ Kanat (OOS)"), new("M:Striker", "Mevki: Forvet"),
        new("T:0", "Karakteristik: Sol kanattan topla koşar"),
        new("T:1", "Karakteristik: Sağ kanattan topla koşar"),
        new("T:2", "Karakteristik: Merkezden topla koşar"),
        new("T:3", "Karakteristik: Rakip ceza sahasına girer"),
        new("T:4", "Karakteristik: Kanallara koşar"),
        new("T:5", "Karakteristik: Her fırsatta ileri çıkar"),
        new("T:6", "Karakteristik: Kısa ve basit pas yapar"),
        new("T:7", "Karakteristik: Sık sık öldürücü pas dener"),
        new("T:8", "Karakteristik: Kaleyi Uzaktan Yoklar"),
        new("T:9", "Karakteristik: Sert şut çeker"),
        new("T:10", "Karakteristik: Plase vurur"),
        new("T:11", "Karakteristik: Falso verir"),
        new("T:12", "Karakteristik: Kaleciyi çalımlamayı sever"),
        new("T:13", "Karakteristik: Ofsayt taktiğini bozmaya çalışır"),
        new("T:14", "Karakteristik: Dış ayağını kullanır"),
        new("T:15", "Karakteristik: Rakibini yakın markaja alır"),
        new("T:16", "Karakteristik: Rakibini kışkırtır (olumsuz)"),
        new("T:17", "Karakteristik: Hakemlere itiraz eder (olumsuz)"),
        new("T:18", "Karakteristik: Sırtı dönük oynar"),
        new("T:19", "Karakteristik: Topu almak için geriye gelir"),
        new("T:20", "Karakteristik: Verkaç Yapar"),
        new("T:21", "Karakteristik: Kaleciyi aşırtmayı sever"),
        new("T:22", "Karakteristik: Maçın Temposuna Yön Verir"),
        new("T:23", "Karakteristik: Rövaşata dener"),
        new("T:24", "Karakteristik: Gol atmak yerine pas arar"),
        new("T:25", "Karakteristik: Ara pas vermez"),
        new("T:26", "Karakteristik: Oyunu durdurur"),
        new("T:27", "Karakteristik: Topu rakibin yanından geçirip koşar"),
        new("T:28", "Karakteristik: Çalımdan önce topu sağ ayağına alır"),
        new("T:29", "Karakteristik: Çalımdan önce topu sol ayağına alır"),
        new("T:30", "Karakteristik: Topla fazla oyalanır (olumsuz)"),
        new("T:31", "Karakteristik: Ceza sahasına geç girer"),
        new("T:32", "Karakteristik: Zor durumdan oyunla çıkmaya çalışır"),
        new("T:33", "Karakteristik: Her zaman geride kalır"),
        new("T:34", "Karakteristik: Zayıf Ayağını Kullanmaktan Kaçınır (olumsuz)"),
        new("T:35", "Karakteristik: Hareket dener"),
        new("T:36", "Karakteristik: Kaleye Uzak Frikiklerde Kaleyi Yoklar"),
        new("T:37", "Karakteristik: Kayarak müdahaleye girer"),
        new("T:38", "Karakteristik: Kayarak müdahaleye girmez"),
        new("T:39", "Karakteristik: İçe kat eder"),
        new("T:40", "Karakteristik: Çizgiye yakın oynar"),
        new("T:41", "Karakteristik: Seyirciyi coşturur"),
        new("T:42", "Karakteristik: İlk vuruşta şut dener"),
        new("T:43", "Karakteristik: Uzun pas dener"),
        new("T:44", "Karakteristik: Topun ayağına gelmesini sever"),
        new("T:45", "Karakteristik: Serbest vuruşları sert kullanır"),
        new("T:46", "Karakteristik: Sürekli Çalım Atmayı Dener"),
        new("T:47", "Karakteristik: Topu diğer kanada aktarmayı sever"),
        new("T:50", "Karakteristik: Uzun ve düz taç atar"),
        new("T:51", "Karakteristik: Sık Sık Topla Beraber Koşar"),
        new("T:52", "Karakteristik: Nadiren topla koşar"),
        new("T:53", "Karakteristik: Zayıf ayağını geliştirmeye çalışır"),
        new("T:54", "Karakteristik: Sabit hedef santrfor"),
        new("T:55", "Karakteristik: Kontra atak için uzun taç kullanır"),
        new("T:56", "Karakteristik: Uzaktan şut çekmekten kaçınır"),
        new("T:57", "Karakteristik: Sol kanattan içe kat eder"),
        new("T:58", "Karakteristik: Sağ kanattan içe kat eder"),
        new("T:59", "Karakteristik: Erken orta yapar"),
        new("T:60", "Karakteristik: Topu savunmadan çıkarır"),
    ];

    // Set while a game is connected; reads a player's preferred-move bits for "T:" steps.
    static Func<PlayerRecord, ulong?>? focusMovesReader;

    void EnsureMovesReader()
    {
        var session = backend.Session;
        focusMovesReader = player => new PreferredMovesAccess(session.Memory, session.Profile, session.ModuleBase).Read(player);
    }

    List<FocusTemplateItem> AllTemplates() =>
        FocusTemplates.Select(t => new FocusTemplateItem(t.Name, t.Keys.Select(k => new FocusStep { Key = k }).ToList(), false))
            .Concat(Store().Templates.Select(t => new FocusTemplateItem(t.Name, t.Steps, true))).ToList();

    /// <summary>Built-in templates take the CA box; saved templates keep the CA and target of their own steps.</summary>
    static IEnumerable<FocusStep> ExpandTemplate(FocusTemplateItem template, int rounds, int ca) =>
        Enumerable.Range(0, rounds).SelectMany(_ => template.Steps).Where(s => !DevHidden.Contains(s.Key)).Select(s =>
            new FocusStep { Key = s.Key, Target = s.Target, Ca = template.Custom ? s.Ca : ca });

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

    void RegisterFocusRefresh(AppPage page, Action refresh)
    {
        focusRefreshers.Add(refresh);
        page.Closed += (_, _) => focusRefreshers.Remove(refresh);
    }

    // ---------- Maliyet ----------

    /// <summary>Index in the raw attribute array, or -1 when the attribute does not count towards recommended CA.</summary>
    static int FocusRcaIndex(string key)
    {
        if (!key.StartsWith("A:", StringComparison.Ordinal)) return -1;
        var attribute = Enum.Parse<PlayerAttribute>(key[2..]);
        // The feet count too: the game charges CA for each foot below its best (a weaker weak foot is cheaper).
        return Array.IndexOf(RcaCalculator.AttributeOrder, attribute) < 0 && attribute is not (PlayerAttribute.LeftFoot or PlayerAttribute.RightFoot)
            ? -1 : (int)attribute;
    }

    /// <summary>
    /// How much recommended CA one more point of the attribute costs for this player (his best position), averaged over
    /// four points so the answer has decimals. -1 when the attribute does not count.
    /// </summary>
    /// <summary>The recommended CA with one attribute (A:) or position (M:) set to <paramref name="value"/>, or null for
    /// other keys.</summary>
    static int? RcaWith(PlayerRecord player, string key, int value)
    {
        int scale = Math.Max(1, player.AttributeScale);
        if (key.StartsWith("M:", StringComparison.Ordinal))
        {
            var positions = (byte[])player.Positions.Clone();
            positions[(int)Enum.Parse<PlayerPosition>(key[2..])] = (byte)Math.Clamp(value, 1, 20);
            return RcaCalculator.Calculate(player.RawAttributes, positions);
        }
        int index = FocusRcaIndex(key);
        if (index < 0) return null;
        var raw = (byte[])player.RawAttributes.Clone();
        raw[index] = (byte)Math.Clamp(value * scale, 1, 100);
        return RcaCalculator.Calculate(raw, player.Positions);
    }

    /// <summary>"≈ X CA" text for how much the recommended CA moves when the key goes to <paramref name="value"/>.</summary>
    static string RcaChangeText(PlayerRecord player, string key, int value) =>
        RcaWith(player, key, value) is { } with ? $"{(with - RcaCalculator.Calculate(player) is var d && d > 0 ? "+" : "")}{with - RcaCalculator.Calculate(player)} CA" : "CA'ya etkisi yok";

    static double FocusCost(PlayerRecord player, string key) =>
        FocusCostRaw(player.RawAttributes, player.Positions, player.AttributeScale, key);

    /// <summary>The same cost on attribute and position arrays, so a projected player can be priced too.</summary>
    static double FocusCostRaw(byte[] rawAttributes, byte[] positions, int attributeScale, string key)
    {
        int now = RcaCalculator.Calculate(rawAttributes, positions);
        if (key.StartsWith("M:", StringComparison.Ordinal))
        {
            int slot = (int)Enum.Parse<PlayerPosition>(key[2..]);
            var moved = (byte[])positions.Clone();
            moved[slot] = (byte)Math.Min(20, moved[slot] + 4);
            int gained = moved[slot] - positions[slot];
            return gained <= 0 ? 0 : Math.Max(0, (RcaCalculator.Calculate(rawAttributes, moved) - now) / (double)gained);
        }
        int index = FocusRcaIndex(key);
        if (index < 0) return -1;
        int scale = Math.Max(1, attributeScale);
        var raw = (byte[])rawAttributes.Clone();
        raw[index] = (byte)Math.Min(100, raw[index] + 4 * scale);
        int points = (raw[index] - rawAttributes[index] + scale - 1) / scale;
        if (points <= 0) return 0;
        int up = RcaCalculator.Calculate(raw, positions);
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

    static int FocusValue(PlayerRecord player, string key) => key[0] switch
    {
        'T' => focusMovesReader?.Invoke(player) is { } bits && ((bits >> int.Parse(key[2..])) & 1) == 1 ? 20 : 0,
        'P' => player.PersonalityValue(Enum.Parse<PersonalityAttribute>(key[2..])),
        'M' => player.Position(Enum.Parse<PlayerPosition>(key[2..])),
        _ => player.Attribute(Enum.Parse<PlayerAttribute>(key[2..])),
    };

    void FocusWrite(PlayerRecord player, string key, int value)
    {
        var session = backend.Session;
        string name = key[2..];
        backend.Edits.Execute("Player", player.DisplayName, "Focus attribute", () =>
        {
            if (key[0] == 'P') session.Writer.SetPersonality(player, Enum.Parse<PersonalityAttribute>(name), value);
            else if (key[0] == 'M') session.Writer.SetPosition(player, Enum.Parse<PlayerPosition>(name), value);
            else if (key[0] == 'T')
            {
                var access = new PreferredMovesAccess(session.Memory, session.Profile, session.ModuleBase);
                ulong current = access.Read(player) ?? throw new InvalidOperationException("Karakteristikler okunamadı");
                access.Set(player, current, (current & PreferredMovesAccess.Editable) | (1UL << int.Parse(name)));
            }
            else session.Writer.SetAttribute(player, Enum.Parse<PlayerAttribute>(name), value);
        });
    }

    static string StepText(FocusStep step) =>
        $"{FocusName(step.Key)} {(step.Target > 0 ? $"→ {step.Target}" : "+1")}  ({(step.Ca > 0 ? $"{step.Ca} CA" : "oto")})" +
        (step.MinCa > 0 ? $"  [CA ≥ {step.MinCa}]" : "");

    // ---------- Çalıştırma ----------

    /// <summary>Called every 3 seconds by the main timer while a game is connected.</summary>
    void FocusAutoTick()
    {
        try
        {
            if (backend.SaveChanged || backend.Data is not { } data || !backend.Session.CanWrite) return;
            EnsureMovesReader();
            if (!ReferenceEquals(data, focusData))
            {
                // Load Game: every address changed, so the running list starts again.
                focusData = data;
                focusRunning.Clear();
                _ = FocusResumeAsync(data);
                ClosePagesForNewData();
                ShowHomePanel();
                return;
            }
            bool changed = false;
            foreach (var (id, address) in focusRunning.ToList())
            {
                try { changed |= FocusProcess(id, address); }
                catch (Exception ex) { FocusSay($"Kariyer planı: {UserMessage.For(ex)}"); }
            }
            if (++focusTicks % 20 == 0) FocusAgeRule();
            if (focusTicks % 5 == 0)
                try { TacticSpeedTick(); }
                catch (Exception ex) { FocusSay($"Taktiksel anlayış: {UserMessage.For(ex)}"); }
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

    /// <summary>Records a development speed set by hand so the next load sets it again (0 or less forgets it).</summary>
    void RememberSpeed(PlayerRecord player, double multiplier)
    {
        if (player.Id is not { } id) return;
        var store = Store();
        if (multiplier <= 0) store.Speeds.Remove(id);
        else
        {
            string date = backend.Session.ReadGameDate() is { } d ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
            store.Speeds[id] = multiplier.ToString("0.##", CultureInfo.InvariantCulture) + "|" + date;
        }
        SaveFocus();
    }

    /// <summary>Sets the remembered hand-set speeds again after a load. A save dated well before the speed was set is
    /// most likely another career with the same player, so it is left alone.</summary>
    async Task FocusRestoreSpeedsAsync(LoadedGameData data)
    {
        var store = Store();
        if (store.Speeds.Count == 0 || !backend.Session.CanWrite) return;
        var today = backend.Session.ReadGameDate();
        var byId = new Dictionary<int, PlayerRecord>();
        foreach (var player in data.Players)
            if (player.Id is { } id && store.Speeds.ContainsKey(id)) byId.TryAdd(id, player);
        var accel = backend.Session.AcceleratedDevelopment;
        int restored = 0;
        foreach (var (id, text) in store.Speeds.ToList())
        {
            if (!byId.TryGetValue(id, out var player)) continue;
            var parts = text.Split('|');
            if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double multiplier)
                || !AcceleratedDevelopment.IsAllowedMultiplier(multiplier)) continue;
            if (today is { } t && parts.Length > 1 && DateOnly.TryParseExact(parts[1], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var set) && t < set.AddDays(-7)) continue;
            if (Math.Abs(accel.MultiplierOf(player) - multiplier) < 1e-9) continue;
            try
            {
                await Task.Run(() => accel.Install());
                if (!ReferenceEquals(backend.Data, data)) return;
                backend.Edits.Execute("Player", player.DisplayName, "Development speed", () => accel.Set(player, multiplier));
                restored++;
            }
            catch (Exception ex) { FocusSay($"Gelişim hızı ({player.DisplayName}): {UserMessage.For(ex)}"); }
        }
        if (restored > 0) FocusSay($"Gelişim hızı: {restored} oyuncunun hızı yeniden ayarlandı.");
    }

    async Task FocusResumeAsync(LoadedGameData data)
    {
        var store = Store();
        try { await FocusRestoreSpeedsAsync(data); }
        catch (Exception ex) { FocusSay($"Gelişim hızı: {UserMessage.For(ex)}"); }
        if (!ReferenceEquals(backend.Data, data)) return;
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
        try { await FocusAutoYouthAsync(data); }
        catch (Exception ex) { FocusSay($"Otomatik genç planı: {UserMessage.For(ex)}"); }
        if (resumed > 0 || skipped.Count > 0)
            FocusSay($"Kariyer planı: {resumed} oyuncu otomatik devam ediyor." +
                (skipped.Count > 0 ? $" Farklı kariyer olabileceği için başlatılmadı: {string.Join(", ", skipped.Take(3))}. Doğruysa Başlat'a bas." : ""));
        RefreshFocusWindows();
    }

    /// <summary>Gives the points the saved CA pays for. Returns true when the plan changed.</summary>
    // Preferred-move bits (see the "T:" keys): pairs that contradict each other.
    static readonly (int A, int B)[] TraitConflicts =
        [(37, 38), (51, 52), (8, 56), (5, 33), (6, 43), (28, 29), (57, 58), (0, 1), (39, 40), (57, 40), (58, 40), (24, 42), (3, 31)];

    /// <summary>Traits that suit the position, best first. Wide players cut inside when their strong foot is the other side's.</summary>
    static int[] TraitsFor(PlayerRecord p)
    {
        var slot = Enum.GetValues<PlayerPosition>().Where(x => (int)x < p.Positions.Length).MaxBy(x => p.Position(x));
        bool rightFooted = p.Attribute(PlayerAttribute.RightFoot) >= p.Attribute(PlayerAttribute.LeftFoot);
        bool left = slot is PlayerPosition.AttackingMidLeft or PlayerPosition.MidfielderLeft or PlayerPosition.DefenderLeft or PlayerPosition.WingBackLeft;
        bool inverted = left ? rightFooted : !rightFooted;
        return slot switch
        {
            PlayerPosition.DefenderCentral => [60, 15, 38, 33],
            PlayerPosition.DefenderLeft or PlayerPosition.DefenderRight or PlayerPosition.WingBackLeft or PlayerPosition.WingBackRight
                => [5, left ? 0 : 1, 59, 15],
            PlayerPosition.DefensiveMidfielder => [22, 47, 15, 38],
            PlayerPosition.MidfielderCentral => [22, 7, 47, 20],
            PlayerPosition.AttackingMidCentral => [7, 3, 20, 10, 8],
            PlayerPosition.AttackingMidLeft or PlayerPosition.AttackingMidRight or PlayerPosition.MidfielderLeft or PlayerPosition.MidfielderRight
                => inverted ? [left ? 57 : 58, 46, 10, 3, 8] : [left ? 0 : 1, 40, 59, 46, 35],
            PlayerPosition.Striker => p.Attribute(PlayerAttribute.Heading) >= 15 && p.Attribute(PlayerAttribute.Strength) >= 15
                ? [3, 18, 10, 13, 42] : [3, 13, 10, 4, 42],
            _ => [],
        };
    }

    /// <summary>
    /// After the plan is finished (or the player is at his PA) a trait that suits his position, one at a time with a gap of
    /// some game days. Traits cost no CA. Returns true when the plan changed.
    /// </summary>
    bool FocusTrait(PlayerRecord player, FocusPlan plan)
    {
        var settings = Store().Settings;
        var pending = plan.TraitQueue.Where(b => !plan.TraitsGiven.Contains(b)).ToList();
        if (!settings.Traits || pending.Count == 0) return false;
        bool finished = plan.Steps.Count > 0 && plan.Done >= plan.Steps.Count || player.CurrentAbility >= player.PotentialAbility;
        if (!finished || backend.Session.ReadGameDate() is not { } today) return false;
        if (DateOnly.TryParseExact(plan.LastTraitDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var last)
            && today.DayNumber - last.DayNumber < settings.TraitDays) return false;
        if (focusMovesReader?.Invoke(player) is not { } bits) return false;
        bool Has(int bit) => ((bits >> bit) & 1) == 1;
        bool changed = false;
        foreach (int bit in pending)
        {
            string name = FocusName("T:" + bit).Replace("Karakteristik: ", "");
            if (Has(bit)) { plan.TraitsGiven.Add(bit); changed = true; continue; }
            int other = TraitConflicts.Where(c => c.A == bit || c.B == bit).Select(c => c.A == bit ? c.B : c.A).Where(Has).DefaultIfEmpty(-1).First();
            if (other >= 0)
            {
                plan.TraitsGiven.Add(bit);
                FocusSay($"Kariyer planı: {player.DisplayName} için '{name}' atlandı, '{FocusName("T:" + other).Replace("Karakteristik: ", "")}' ile çelişiyor.");
                changed = true;
                continue;
            }
            FocusWrite(player, "T:" + bit, 20);
            plan.TraitsGiven.Add(bit);
            plan.LastTraitDate = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            plan.LastGiven = FocusName("T:" + bit);
            FocusSay($"Kariyer planı: {player.DisplayName} yeni karakteristik kazandı: {name}");
            return true;
        }
        return changed;
    }

    /// <summary>Keys given only through free targets: hidden attributes, personality and position familiarity.</summary>
    static bool IsFreeKey(string key) => DevHidden.Contains(key) || key.StartsWith("M:", StringComparison.Ordinal);

    /// <summary>Moves the old injury-proneness fields into the free targets.</summary>
    static bool MigrateTargets(FocusPlan plan)
    {
        if (plan.InjuryTarget <= 0) return false;
        if (plan.Targets.All(t => t.Key != "A:InjuryProneness"))
            plan.Targets.Add(new FocusTarget { Key = "A:InjuryProneness", Target = plan.InjuryTarget, Days = Math.Max(1, plan.InjuryDays), LastDate = plan.LastInjuryDate });
        plan.InjuryTarget = 0;
        return true;
    }

    /// <summary>
    /// Moves each free target one point towards its value when its spacing in game days has passed. Hidden attributes,
    /// personality and position familiarity are given without paying from the saved CA. Returns true when the plan changed.
    /// </summary>
    /// <param name="note">This round's plan note (under the guard a lowering step leaves CA as it is).</param>
    bool FocusTargets(PlayerRecord player, FocusPlan plan, string note = "")
    {
        // Held by the guard, the attributes are already worth more than CA: lowering one closes that gap, so CA stays.
        bool guardHeld = note.StartsWith("Koruma", StringComparison.Ordinal);
        bool changed = MigrateTargets(plan);
        if (plan.Targets.Count == 0 || backend.Session.ReadGameDate() is not { } today) return changed;
        foreach (var target in plan.Targets)
        {
            int value = FocusValue(player, target.Key);
            int goal = Math.Clamp(target.Target, 1, 20);
            if (value == goal) continue;
            if (DateOnly.TryParseExact(target.LastDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var last)
                && today.DayNumber - last.DayNumber < Math.Max(1, target.Days)) continue;
            int next = value < goal ? value + 1 : value - 1;
            // Ordinary attributes are only ever lowered here, and CA drops by what the point was worth (the fall in
            // recommended CA), so PA has that much more room; the game grows CA back and the plan banks it as usual.
            bool frees = target.Drop || !IsFreeKey(target.Key);
            if (frees && (next > value || !target.Running)) continue;
            int before = frees ? RcaCalculator.Calculate(player) : 0;
            string given = $"{FocusName(target.Key)} → {next}";
            FocusWrite(player, target.Key, next);
            target.LastDate = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (frees && backend.Session.Players.Reload(player.Address) is { } lowered && lowered.Id == player.Id)
            {
                int freed = Math.Max(0, before - RcaCalculator.Calculate(lowered));
                int ca = guardHeld ? lowered.CurrentAbility : Math.Max(1, lowered.CurrentAbility - freed);
                if (ca < lowered.CurrentAbility)
                {
                    int oldCa = lowered.CurrentAbility;
                    backend.Edits.Execute("Player", lowered.DisplayName, "Current ability", () => backend.Session.Writer.SetCurrentAbility(lowered, ca));
                    // CA regrown up to the old level is new room, so the plan must bank it again.
                    plan.HighestCa = Math.Max(0, plan.HighestCa - (oldCa - ca));
                    given += $" (CA {oldCa} → {ca})";
                }
                player = backend.Session.Players.Reload(player.Address) is { } after && after.Id == player.Id ? after : lowered;
            }
            plan.LastGiven = given;
            FocusSay($"Kariyer planı: {player.DisplayName} {given}" + (next == goal ? " (hedefe ulaştı)" : ""));
            changed = true;
        }
        return changed;
    }

    /// <summary>Keeps about one snapshot of the player's values per game week (the last 20) for the development report.</summary>
    static bool FocusSnapshot(PlayerRecord player, FocusPlan plan, DateOnly today)
    {
        if (plan.Snapshots.Count > 0 && plan.Snapshots[^1].Split('|')[0] is var lastText
            && DateOnly.TryParseExact(lastText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var last)
            && today.DayNumber - last.DayNumber < 7) return false;
        var values = FocusStats.Where(x => !x.Key.StartsWith("T:", StringComparison.Ordinal))
            .Select(x => $"{x.Key}={FocusValue(player, x.Key)}");
        plan.Snapshots.Add(today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "|" + string.Join(";", values));
        if (plan.Snapshots.Count > 20) plan.Snapshots.RemoveRange(0, plan.Snapshots.Count - 20);
        return true;
    }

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
            if (text != plan.LastDate)
            {
                plan.LastDate = text;
                plan.History.Add($"{text}|{now.CurrentAbility}");
                if (plan.History.Count > 800) plan.History.RemoveRange(0, plan.History.Count - 800);
                changed = true;
            }
        }
        if (now.CurrentAbility > plan.HighestCa)
        {
            plan.Saved += now.CurrentAbility - plan.HighestCa;
            plan.HighestCa = now.CurrentAbility;
            changed = true;
        }

        var settings = Store().Settings;
        bool planOnly = settings.PlanOnly && plan.Done < plan.Steps.Count;
        if (plan.Locked.Count > 0) { plan.Locked.Clear(); changed = true; }
        if (planOnly && plan.LockedRaw.Count > 0)
        {
            // Take back what the game raised by itself since the plan's last change, part points included; CA stays, so
            // the plan spends it.
            int taken = 0;
            foreach (var (key, locked) in plan.LockedRaw.ToList())
            {
                if (session.Players.Reload(address) is not { } cur || cur.Id != id) break;
                var attribute = Enum.Parse<PlayerAttribute>(key[2..]);
                if (cur.Raw(attribute) <= locked) continue;
                backend.Edits.Execute("Player", cur.DisplayName, "Focus attribute", () => session.Writer.SetAttributeRaw(cur, attribute, (byte)locked));
                taken++;
            }
            if (taken > 0) changed = true;
        }
        if (planOnly && session.Players.Reload(address) is { } held && held.Id == id)
        {
            // While the plan holds development, whatever CA the attributes do not use is the plan's to spend: the CA the
            // game grew, the attributes it was about to fill in (taken back above), and gains the speed-up added without
            // attributes. Counting the gap, not the rises, means nothing is counted twice and nothing is left idle.
            double gap = Math.Max(0, held.CurrentAbility - RcaCalculator.Calculate(held));
            if (Math.Abs(gap - plan.Saved) > 0.01) { plan.Saved = gap; changed = true; }
        }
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
            if (step.MinCa > 0 && fresh.CurrentAbility < step.MinCa) { note = $"Koşul: sıradaki adım CA {step.MinCa} olunca başlar"; break; }
            double cost = StepCost(fresh, step);
            if (plan.Saved + 1e-9 < cost) { note = $"Sıradaki adım için {cost:0.0} CA gerekiyor"; break; }
            int recommended = RcaCalculator.Calculate(fresh);
            // The game never lifts CA above PA. A step that would put the recommended CA above PA can never be paid back,
            // so the plan stalls; raise PA first when allowed, else stop with the reason.
            double after = recommended + (FocusCost(fresh, step.Key) is var c && c > 0 ? c : 0);
            if (after > fresh.PotentialAbility)
            {
                int wanted = Math.Min(Math.Clamp(settings.AutoPaMax, 1, PlayerWriter.MaxAbility), (int)Math.Ceiling(after) + 5);
                if (!settings.AutoPa || wanted <= fresh.PotentialAbility)
                {
                    note = $"PA sınırı: bu adımla önerilen CA {after:0} olur, PA {fresh.PotentialAbility}. PA'yı artırınca devam eder.";
                    break;
                }
                int oldPa = fresh.PotentialAbility;
                backend.Edits.Execute("Player", fresh.DisplayName, "Potential ability", () => session.Writer.SetPotentialAbility(fresh, wanted));
                FocusSay($"Kariyer planı: {fresh.DisplayName} PA {oldPa} → {wanted} (plan devam etsin diye)");
                changed = true;
                continue;
            }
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
        changed |= FocusTrait(now, plan);
        if (session.Players.Reload(address) is { } latest && latest.Id == id)
        {
            changed |= FocusTargets(latest, plan, note);
            // The plan's own writes and drops are the new baseline.
            if (planOnly && session.Players.Reload(address) is { } locking && locking.Id == id)
                plan.LockedRaw = FocusStats.Where(x => x.Key.StartsWith("A:", StringComparison.Ordinal) && !DevHidden.Contains(x.Key))
                    .ToDictionary(x => x.Key, x => (int)locking.Raw(Enum.Parse<PlayerAttribute>(x.Key[2..])));
            else if (!planOnly && plan.LockedRaw.Count > 0) plan.LockedRaw.Clear();
            if (session.ReadGameDate() is { } snapDay) changed |= FocusSnapshot(latest, plan, snapDay);
        }
        if (note != plan.Note)
        {
            if (note == "Plan tamamlandı" || note.StartsWith("Koruma", StringComparison.Ordinal))
                FocusSay($"Kariyer planı uyarısı: {now.DisplayName}: {note}");
            plan.Note = note;
            changed = true;
        }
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
        MigrateTargets(plan);
        if (plan.Steps.Count == 0 && plan.Targets.Count == 0) throw new InvalidOperationException($"{now.DisplayName}: önce plana adım ya da hedef ekle.");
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
        panel.Children.Add(Wide(FocusButton("Gelişim Merkezi", ShowFocusOverview)));
    }

    void ShowFocusPlan(PlayerRecord player) => ShowDevelopmentCenter(player.Id);

    void ShowBulkFocusPlan(IReadOnlyList<PlayerRecord> players)
    {
        var targets = players.Where(p => p.Id is not null).ToList();
        if (targets.Count == 0) { FocusSay("Önce kadroda oyuncuları işaretle."); return; }

        var templates = AllTemplates();
        var mode = new ComboBox
        {
            ItemsSource = new[] { "Şablon", "Hedefli adımlar (özellik → hedef)", "Her oyuncunun en iyi rolüne göre", "Meta planı (her oyuncunun mevkisine göre)" },
            SelectedIndex = 1, Width = 300,
        };
        var template = new ComboBox { ItemsSource = templates, SelectedIndex = 0, Width = 260 };
        var rounds = new TextBox { Text = "2", Width = 60 };
        var ca = new TextBox { Watermark = "oto", Width = 70 };
        var speed = new TextBox { Watermark = "boş = değiştirme", Width = 140 };
        var replace = new CheckBox { Content = "Mevcut planların yerine yaz (işaretsizse sona ekler)", IsChecked = true };
        var result = new TextBlock { TextWrapping = TextWrapping.Wrap };

        // Targeted steps: the same as "Plana adım ekle" in the Development Center, queued once and given to every selected player.
        var stat = new ComboBox
        {
            ItemsSource = FocusStats.Where(x => !x.Key.StartsWith("T:", StringComparison.Ordinal) && !DevHidden.Contains(x.Key)).Select(x => new FocusChoice(x.Key, x.Name)).ToList(),
            SelectedIndex = 0, Width = 220, MaxDropDownHeight = 420,
        };
        var target = new TextBox { Watermark = "+1", Width = 60 };
        var count = new TextBox { Text = "1", Width = 50 };
        var queued = new List<FocusStep>();
        var queue = new ListBox { Height = 170, Background = UiKit.SurfaceAlt };
        void FillQueue()
        {
            queue.ItemsSource = queued.Select((st, i) => $"{i + 1}. {FocusName(st.Key)}" + (st.Target > 0 ? $" → {st.Target}" : " +1")).ToList();
        }
        var addStep = FocusButton("Listeye ekle", () =>
        {
            if (stat.SelectedItem is not FocusChoice chosen) return;
            int goal = 0;
            if (!string.IsNullOrWhiteSpace(target.Text) && (!int.TryParse(target.Text.Trim(), out goal) || goal < 1 || goal > 20))
            { FocusSay("Hedef 1 ile 20 arasında olmalı."); return; }
            if (!int.TryParse(count.Text, out int times) || times < 1 || times > 20) { FocusSay("Adet 1 ile 20 arasında olmalı."); return; }
            if (goal > 0) times = 1;
            for (int i = 0; i < times; i++) queued.Add(new FocusStep { Key = chosen.Key, Target = goal });
            FillQueue();
        });
        addStep.Classes.Add("accent");
        var up = FocusButton("Yukarı", () =>
        {
            int i = queue.SelectedIndex;
            if (i <= 0) return;
            (queued[i - 1], queued[i]) = (queued[i], queued[i - 1]);
            FillQueue(); queue.SelectedIndex = i - 1;
        });
        var down = FocusButton("Aşağı", () =>
        {
            int i = queue.SelectedIndex;
            if (i < 0 || i >= queued.Count - 1) return;
            (queued[i + 1], queued[i]) = (queued[i], queued[i + 1]);
            FillQueue(); queue.SelectedIndex = i + 1;
        });
        var remove = FocusButton("Seçileni sil", () =>
        {
            if (queue.SelectedIndex < 0) return;
            queued.RemoveAt(queue.SelectedIndex);
            FillQueue();
        });
        var clear = FocusButton("Listeyi temizle", () => { queued.Clear(); FillQueue(); });

        var budget = new TextBox { Watermark = "boş = PA'ya kadar", Width = 140 };
        var metaTarget = new TextBox { Text = "20", Width = 60 };

        var templatePanel = new StackPanel { Spacing = 8 };
        templatePanel.Children.Add(FocusRow(FocusLabel("Şablon"), template, FocusLabel("Tur"), rounds));
        var targetPanel = new StackPanel { Spacing = 8 };
        targetPanel.Children.Add(FocusRow(stat, FocusLabel("Hedef"), target, FocusLabel("Adet"), count, addStep));
        targetPanel.Children.Add(queue);
        targetPanel.Children.Add(FocusRow(up, down, remove, clear));
        targetPanel.Children.Add(FocusLabel("Hedef boşsa +1 puan. Hedefe zaten ulaşmış oyuncuda o adım atlanır."));
        var rolePanel = new StackPanel { Spacing = 8 };
        rolePanel.Children.Add(FocusRow(FocusLabel("CA bütçesi"), budget));
        rolePanel.Children.Add(FocusLabel("Her oyuncu için en iyi 'topa sahipken' rolü bulunur ve Gelişim Merkezi'ndeki 'Bu role göre plan oluştur' ile aynı plan kurulur."));
        var metaPanel = new StackPanel { Spacing = 8 };
        metaPanel.Children.Add(FocusRow(FocusLabel("Meta özellik hedefi"), metaTarget));
        metaPanel.Children.Add(FocusLabel("Her oyuncunun en iyi mevkisinin meta özellikleri hedefe kadar birer adım olarak eklenir (Gelişim Merkezi'ndeki 'Meta planı ekle' ile aynı)."));
        void ShowMode()
        {
            metaPanel.IsVisible = mode.SelectedIndex == 3;
            templatePanel.IsVisible = mode.SelectedIndex == 0;
            targetPanel.IsVisible = mode.SelectedIndex == 1;
            rolePanel.IsVisible = mode.SelectedIndex == 2;
        }
        mode.SelectionChanged += (_, _) => ShowMode();
        ShowMode();

        var apply = FocusButtonAsync("Uygula ve başlat", async () =>
        {
            if (ParseStepCa(ca.Text) is not { } cost) { FocusSay("CA boş/oto ya da 1-50 arası bir sayı olmalı."); return; }
            int times = 1;
            if (mode.SelectedIndex == 0 && (!int.TryParse(rounds.Text, out times) || times < 1 || times > 10)) { FocusSay("Tur 1 ile 10 arasında olmalı."); return; }
            if (mode.SelectedIndex == 1 && queued.Count == 0) { FocusSay("Önce listeye en az bir adım ekle."); return; }
            int metaGoal = 20;
            if (mode.SelectedIndex == 3 && (!int.TryParse((metaTarget.Text ?? "").Trim(), out metaGoal) || metaGoal < 1 || metaGoal > 20)) { FocusSay("Meta hedefi 1 ile 20 arasında olmalı."); return; }
            double? roleBudget = null;
            if (mode.SelectedIndex == 2 && !string.IsNullOrWhiteSpace(budget.Text))
            {
                if (!double.TryParse(budget.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var b) || b <= 0)
                { FocusSay("CA bütçesi boş ya da pozitif bir sayı olmalı."); return; }
                roleBudget = b;
            }
            var text = speed.Text?.Trim() ?? "";
            if (text.Length > 0 && (ParseSpeed(text) is not { } m || m != 0 && !AcceleratedDevelopment.IsAllowedMultiplier(m)))
            { FocusSay("Hız 1.1 ile 20 arasında olmalı (1 = normal)."); return; }
            var chosenTemplate = templates[Math.Max(0, template.SelectedIndex)];
            int done = 0;
            var failed = new List<string>();
            foreach (var record in targets)
            {
                try
                {
                    var player = backend.Session.Players.Reload(record.Address) is { } fresh && fresh.Id == record.Id ? fresh : record;
                    var plan = PlanOf(player.Id!.Value, player.DisplayName);
                    if (replace.IsChecked == true)
                    {
                        focusRunning.Remove(player.Id.Value);
                        plan.Steps.Clear(); plan.Done = 0; plan.Saved = 0; plan.HighestCa = 0; plan.Note = ""; plan.LastGiven = "";
                    }
                    List<FocusStep> steps;
                    if (mode.SelectedIndex == 0) steps = ExpandTemplate(chosenTemplate, times, cost).ToList();
                    else if (mode.SelectedIndex == 1)
                        steps = queued.Where(st => st.Target == 0 || FocusValue(player, st.Key) < st.Target)
                            .Select(st => new FocusStep { Key = st.Key, Ca = cost, Target = st.Target }).ToList();
                    else if (mode.SelectedIndex == 3)
                    {
                        var projected = Project(player, plan.Steps, plan.Done).Values;
                        steps = MetaAttributes(player).Select(a => "A:" + a)
                            .Where(k => (projected.TryGetValue(k, out int pv) ? pv : FocusValue(player, k)) < metaGoal)
                            .Select(k => new FocusStep { Key = k, Target = metaGoal }).ToList();
                    }
                    else
                    {
                        var role = RoleChoicesFor(player).FirstOrDefault(c => c.Role.Phase == PossessionPhase.InPossession);
                        double room = player.PotentialAbility - player.CurrentAbility;
                        steps = role is null || room <= 0 ? [] : BuildRolePlan(player, role, Math.Min(roleBudget ?? room, room), Project(player, plan.Steps, plan.Done));
                    }
                    if (steps.Count == 0) { failed.Add($"{player.DisplayName}: eklenecek adım yok (hedefte ya da PA dolu)"); continue; }
                    plan.Steps.AddRange(steps);
                    if (text.Length > 0) plan.Speed = text;
                    await FocusStartAsync(player);
                    done++;
                }
                catch (Exception ex) { failed.Add($"{record.DisplayName}: {UserMessage.For(ex)}"); }
            }
            SaveFocus();
            result.Text = $"{done} oyuncuya plan uygulandı." + (failed.Count > 0 ? $"\nAtlananlar ({failed.Count}): {string.Join("; ", failed.Take(5))}{(failed.Count > 5 ? "…" : "")}" : "");
            FocusSay($"Toplu kariyer planı: {done} oyuncu.");
        });
        apply.Classes.Add("accent");

        var content = new StackPanel { Spacing = 8, Margin = new Thickness(12) };
        content.Children.Add(FocusLabel($"Seçili {targets.Count} oyuncu: {string.Join(", ", targets.Take(8).Select(p => p.DisplayName))}{(targets.Count > 8 ? "…" : "")}", true));
        content.Children.Add(FocusRow(FocusLabel("Ne eklensin"), mode));
        content.Children.Add(templatePanel);
        content.Children.Add(targetPanel);
        content.Children.Add(rolePanel);
        content.Children.Add(metaPanel);
        content.Children.Add(FocusRow(FocusLabel("CA"), ca, FocusLabel("Hız"), speed));
        content.Children.Add(replace);
        content.Children.Add(apply);
        content.Children.Add(result);
        FocusWindow("Toplu kariyer planı", new ScrollViewer { Content = content }, 680, 620);
    }

    void ShowFocusOverview() => ShowDevelopmentCenter(null);

    void ShowFocusSettings()
    {
        var s = Store().Settings;
        var autoResume = new CheckBox { Content = "Kariyer yüklenince planlar otomatik devam etsin", IsChecked = s.AutoResume };
        var tacticSpeed = new TextBox { Width = 60, Text = s.TacticSpeed.ToString("0.#", CultureInfo.InvariantCulture) };
        var planOnlyBox = new CheckBox { Content = "Plan sürerken gelişimi sadece plan yönetsin (oyunun kendi artırdığı özellikler geri alınır, CA plana harcanır)", IsChecked = s.PlanOnly };
        var openCenter = new CheckBox { Content = "Load Game sonrası Gelişim Merkezi'ni aç", IsChecked = s.OpenCenterOnLoad };
        var guard = new TextBox { Text = s.Guard.ToString(CultureInfo.InvariantCulture), Width = 70 };
        var minAuto = new TextBox { Text = s.MinAutoCa.ToString(CultureInfo.InvariantCulture), Width = 70 };
        var noRca = new TextBox { Text = s.NoRcaCa.ToString(CultureInfo.InvariantCulture), Width = 70 };
        var ageRule = new CheckBox { Content = "Yaş kuralı açık", IsChecked = s.AgeRule };
        var ageLimit = new TextBox { Text = s.AgeLimit.ToString(CultureInfo.InvariantCulture), Width = 70 };
        var oldSpeed = new TextBox { Text = s.OldSpeed, Width = 70 };
        var rolePer = new TextBox { Text = s.RoleMaxPerAttribute.ToString(CultureInfo.InvariantCulture), Width = 70 };
        var autoYouth = new CheckBox { Content = "Kulübümdeki gençlere otomatik plan (Load Game sonrası, planı olmayanlara)", IsChecked = s.AutoYouth };
        var youthAge = new TextBox { Text = s.AutoYouthMaxAge.ToString(CultureInfo.InvariantCulture), Width = 60 };
        var youthPa = new TextBox { Text = s.AutoYouthMinPa.ToString(CultureInfo.InvariantCulture), Width = 60 };
        var youthSpeed = new TextBox { Text = s.AutoYouthSpeed, Width = 60 };
        var traits = new CheckBox { Content = "Gelişimi tamamlanan oyuncular Gelişim Merkezi'nde seçtiğin karakteristikleri kazansın (CA harcamaz)", IsChecked = s.Traits };
        var traitDays = new TextBox { Text = s.TraitDays.ToString(CultureInfo.InvariantCulture), Width = 60 };


        static double? Number(string? text) =>
            double.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;

        Window? window = null;
        var save = FocusButton("Kaydet", () =>
        {
            if (!int.TryParse(guard.Text, out int g) || g < 0 || g > 50) { FocusSay("Koruma 0 ile 50 arasında olmalı (0 = kapalı)."); return; }
            if (Number(minAuto.Text) is not { } min || min < 0.1 || min > 20) { FocusSay("En düşük otomatik maliyet 0.1 ile 20 arasında olmalı."); return; }
            if (Number(noRca.Text) is not { } nr || nr < 0.1 || nr > 50) { FocusSay("CA'ya etkisi olmayan özellik maliyeti 0.1 ile 50 arasında olmalı."); return; }
            if (!int.TryParse(ageLimit.Text, out int age) || age < 15 || age > 45) { FocusSay("Yaş sınırı 15 ile 45 arasında olmalı."); return; }
            if (!int.TryParse(rolePer.Text, out int per) || per < 1 || per > 19) { FocusSay("Rol planında özellik başına puan 1 ile 19 arasında olmalı."); return; }
            if (!int.TryParse(youthAge.Text, out int yAge) || yAge < 15 || yAge > 30) { FocusSay("Genç yaş sınırı 15 ile 30 arasında olmalı."); return; }
            if (!int.TryParse(youthPa.Text, out int yPa) || yPa < 1 || yPa > 200) { FocusSay("Genç PA sınırı 1 ile 200 arasında olmalı."); return; }
            var ySpeed = youthSpeed.Text?.Trim() ?? "";
            if (ySpeed.Length > 0 && (ParseSpeed(ySpeed) is not { } ys || ys != 0 && !AcceleratedDevelopment.IsAllowedMultiplier(ys))) { FocusSay("Genç hızı 1 ile 20 arasında olmalı (boş = değiştirme)."); return; }
            var speedText = oldSpeed.Text?.Trim() ?? "1";
            if (ParseSpeed(speedText) is not { } sp || sp != 0 && !AcceleratedDevelopment.IsAllowedMultiplier(sp)) { FocusSay("Yaş sınırından sonraki hız 1 ile 20 arasında olmalı."); return; }
            s.AutoResume = autoResume.IsChecked == true;
            s.PlanOnly = planOnlyBox.IsChecked == true;
            if (!double.TryParse((tacticSpeed.Text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double ts) || ts < 1 || ts > 20)
            { FocusSay("Taktiksel anlayış hızı 1 ile 20 arasında olmalı."); return; }
            s.TacticSpeed = ts;
            s.OpenCenterOnLoad = openCenter.IsChecked == true;
            s.Guard = g; s.MinAutoCa = min; s.NoRcaCa = nr;
            s.AgeRule = ageRule.IsChecked == true; s.AgeLimit = age; s.OldSpeed = speedText;
            s.RoleMaxPerAttribute = per;
            if (!int.TryParse(traitDays.Text, out int tDays) || tDays < 1 || tDays > 365) { FocusSay("Karakteristik aralığı 1 ile 365 gün arasında olmalı."); return; }

            s.AutoYouth = autoYouth.IsChecked == true; s.AutoYouthMaxAge = yAge; s.AutoYouthMinPa = yPa; s.AutoYouthSpeed = ySpeed;
            s.Traits = traits.IsChecked == true; s.TraitDays = tDays;
            SaveFocus();
            if (s.AgeRule) FocusAgeRule();
            FocusSay("Kariyer planı ayarları kaydedildi.");
            window?.Close();
        });

        var content = new StackPanel { Spacing = 10, Margin = new Thickness(12) };
        content.Children.Add(autoResume);
        content.Children.Add(openCenter);
        content.Children.Add(planOnlyBox);
        content.Children.Add(FocusRow(FocusLabel("Takımın taktiksel anlayış artış hızı (1 = normal, en fazla 20)"), tacticSpeed));
        content.Children.Add(FocusRow(FocusLabel("Geri çekme koruması: önerilen CA, CA'yı bu kadar geçerse bekle (0 = kapalı)"), guard));
        content.Children.Add(FocusRow(FocusLabel("Otomatik maliyette en düşük CA"), minAuto));
        content.Children.Add(FocusRow(FocusLabel("CA'ya etkisi olmayan özellikler (gizli, karakter) için CA"), noRca));
        content.Children.Add(FocusRow(FocusLabel("Rol planında bir özelliğe en fazla kaç puan"), rolePer));
        content.Children.Add(ageRule);
        content.Children.Add(FocusRow(FocusLabel("Bu yaş ve üstü"), ageLimit, FocusLabel("hız"), oldSpeed, FocusLabel("olsun (1 = normal)")));
        content.Children.Add(FocusLabel("Yaş kuralı hız verilmiş bütün oyunculara uygulanır, kariyer planı olmayanlara da."));
        content.Children.Add(traits);
        content.Children.Add(FocusRow(FocusLabel("Seçtiğin karakteristiklerden her"), traitDays, FocusLabel("günde bir tane")));
        content.Children.Add(autoYouth);
        content.Children.Add(FocusRow(FocusLabel("Yaş en fazla"), youthAge, FocusLabel("PA en az"), youthPa, FocusLabel("hız"), youthSpeed));
        content.Children.Add(FocusLabel("Gence, mevkisindeki en uygun 'topa sahipken' rolüne göre PA'ya kadar plan kurulur ve başlatılır."));
        content.Children.Add(save);
        window = FocusWindow("Kariyer planı ayarları", content, 760, 640);
    }
}
