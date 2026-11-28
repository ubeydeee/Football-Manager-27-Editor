using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>
/// Asistan: rakip kadroyu özelliklerine göre inceler; zaaflar, güçlü yanlar, oyuncu talimatları, karşılaştırma ve antrenman odağı önerir.
/// Fikstür, maç istatistikleri, rakibin taktiği ve antrenman takvimi editörden okunamadığı için diziliş elle seçilir ve öneriler oyunda elle uygulanır.
/// </summary>
public sealed partial class MainWindow
{
    enum Line { Goalkeeper, Defence, Midfield, Attack }

    sealed record ClubChoice(ulong Address, string Name, int Count)
    {
        public override string ToString() => $"{Name}  ({Count} oyuncu)";
    }

    sealed record Formation(string Name, int Defence, int Midfield, int Attack)
    {
        public override string ToString() => Name;
    }

    static readonly Formation[] Formations =
    [
        new("4-3-3", 4, 3, 3), new("4-2-3-1", 4, 5, 1), new("4-4-2", 4, 4, 2), new("4-1-4-1", 4, 5, 1),
        new("3-5-2", 3, 5, 2), new("3-4-3", 3, 4, 3), new("5-3-2", 5, 3, 2), new("5-4-1", 5, 4, 1), new("4-4-1-1", 4, 5, 1),
    ];

    static PlayerPosition BestPosition(PlayerRecord p) =>
        Enum.GetValues<PlayerPosition>().Where(x => (int)x < p.Positions.Length).MaxBy(x => p.Position(x));

    static Line LineOf(PlayerPosition position) => position switch
    {
        PlayerPosition.Goalkeeper => Line.Goalkeeper,
        PlayerPosition.DefenderLeft or PlayerPosition.DefenderCentral or PlayerPosition.DefenderRight
            or PlayerPosition.WingBackLeft or PlayerPosition.WingBackRight => Line.Defence,
        PlayerPosition.DefensiveMidfielder or PlayerPosition.MidfielderLeft or PlayerPosition.MidfielderCentral
            or PlayerPosition.MidfielderRight => Line.Midfield,
        _ => Line.Attack,
    };

    static string LineTr(Line line) => line switch
    {
        Line.Goalkeeper => "Kaleci", Line.Defence => "Savunma", Line.Midfield => "Orta saha", _ => "Hücum",
    };

    static bool IsFullBack(PlayerPosition p) => p is PlayerPosition.DefenderLeft or PlayerPosition.DefenderRight
        or PlayerPosition.WingBackLeft or PlayerPosition.WingBackRight;

    static bool IsWide(PlayerPosition p) => p is PlayerPosition.MidfielderLeft or PlayerPosition.MidfielderRight
        or PlayerPosition.AttackingMidLeft or PlayerPosition.AttackingMidRight;

    sealed record Squad(List<(PlayerRecord Player, PlayerPosition Position)> Eleven, List<PlayerRecord> All);

    /// <summary>The current players of a club, and an eleven by the formation: the highest CA per line.</summary>
    Squad ReadSquad(ulong club, Formation formation)
    {
        var session = backend.Session;
        var all = new List<PlayerRecord>();
        var seen = new HashSet<int>();
        foreach (var record in backend.Data?.Players ?? [])
        {
            if (record.Club?.Address != club || record.Id is not { } id || !seen.Add(id)) continue;
            var fresh = session.Players.Reload(record.Address);
            all.Add(fresh is not null && fresh.Id == id ? fresh : record);
        }
        var eleven = new List<(PlayerRecord, PlayerPosition)>();
        var used = new HashSet<int>();
        void Take(Line line, int count)
        {
            foreach (var p in all.Where(p => !used.Contains(p.Id!.Value) && LineOf(BestPosition(p)) == line)
                         .OrderByDescending(p => p.CurrentAbility).Take(count))
            {
                used.Add(p.Id!.Value);
                eleven.Add((p, BestPosition(p)));
            }
        }
        Take(Line.Goalkeeper, 1);
        Take(Line.Defence, formation.Defence);
        Take(Line.Midfield, formation.Midfield);
        Take(Line.Attack, formation.Attack);
        return new Squad(eleven, all);
    }

    static double Avg(IEnumerable<(PlayerRecord Player, PlayerPosition Position)> players, params PlayerAttribute[] attributes)
    {
        var list = players.ToList();
        return list.Count == 0 ? 0 : list.Average(x => attributes.Average(a => (double)x.Player.Attribute(a)));
    }

    bool HasMove(PlayerRecord p, int bit) => focusMovesReader?.Invoke(p) is { } bits && ((bits >> bit) & 1) == 1;

    static string Short(PlayerRecord p) => p.DisplayName;

    /// <summary>Weaknesses and strengths of an eleven, each with what to do about it.</summary>
    (List<string> Weak, List<string> Strong) TeamReport(Squad squad)
    {
        var weak = new List<string>();
        var strong = new List<string>();
        var xi = squad.Eleven;
        var gk = xi.Where(x => x.Position == PlayerPosition.Goalkeeper).ToList();
        var def = xi.Where(x => LineOf(x.Position) == Line.Defence).ToList();
        var centre = def.Where(x => x.Position == PlayerPosition.DefenderCentral).ToList();
        var full = def.Where(x => IsFullBack(x.Position)).ToList();
        var mid = xi.Where(x => LineOf(x.Position) == Line.Midfield).ToList();
        var att = xi.Where(x => LineOf(x.Position) == Line.Attack).ToList();
        string Names(IEnumerable<(PlayerRecord Player, PlayerPosition Position)> l) => string.Join(", ", l.Select(x => Short(x.Player)));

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
            else if (mark >= 15) strong.Add($"Savunma organizasyonu iyi (Markaj/Pozisyon/Konsantrasyon ort. {mark:0.0}): sabırlı top dolaştır, uzaktan şut fırsatlarını kollamak işe yarar.");
            if (full.Count > 0)
            {
                double fb = Avg(full, PlayerAttribute.Marking, PlayerAttribute.Positioning, PlayerAttribute.Tackling);
                if (fb <= 11) weak.Add($"Bekler savunmada zayıf ({Names(full)}, ort. {fb:0.0}): kanat oyuncularını bire bire sok, bindiren bek kullan.");
                double fbRun = Avg(full, PlayerAttribute.Stamina, PlayerAttribute.WorkRate);
                if (fbRun >= 15) strong.Add($"Bekler çok koşar ({Names(full)}): hücuma çıktıklarında arkalarında boşluk kalır; kontra atakta kanatları kullan.");
            }
        }
        if (mid.Count > 0)
        {
            double engine = Avg(mid, PlayerAttribute.Stamina, PlayerAttribute.WorkRate);
            if (engine <= 11.5) weak.Add($"Orta saha çabuk yorulur (Dayanıklılık/Çalışkanlık ort. {engine:0.0}): tempolu oyna, ikinci yarı yeni ve dinç orta saha sok.");
            double pass = Avg(mid, PlayerAttribute.Passing, PlayerAttribute.Composure, PlayerAttribute.FirstTouch);
            if (pass <= 11) weak.Add($"Orta saha topla zayıf (Pas/Soğukkanlılık/İlk Kontrol ort. {pass:0.0}): orta sahada pres, top kazanınca hızlı geçiş.");
            else if (pass >= 15) strong.Add($"Orta saha topu iyi kullanır (ort. {pass:0.0}): oyun kurucularına yakın markaj, pas yollarını kapat.");
            double win = Avg(mid, PlayerAttribute.Tackling, PlayerAttribute.Anticipation, PlayerAttribute.Positioning);
            if (win <= 10.5) weak.Add($"Orta saha savunmada zayıf (Top Kapma/Önsezi/Pozisyon ort. {win:0.0}): savunma ile orta saha arasındaki boşluğa 10 numara ve içe kat eden kanat.");
            double strength = Avg(mid, PlayerAttribute.Strength, PlayerAttribute.Balance);
            if (strength <= 10) weak.Add($"Orta saha fiziksel olarak zayıf (Güç/Denge ort. {strength:0.0}): güçlü orta saha oyuncularıyla ikili mücadeleye gir.");
        }
        if (att.Count > 0)
        {
            double speed = Avg(att, PlayerAttribute.Pace, PlayerAttribute.Acceleration);
            if (speed >= 15) strong.Add($"Hücum hattı hızlı (ort. {speed:0.0}): savunma çizgisini biraz geri çek, arkada boşluk bırakma.");
            double finish = Avg(att, PlayerAttribute.Finishing, PlayerAttribute.Composure);
            if (finish >= 15) strong.Add($"Bitiriciler etkili (Bitiricilik/Soğukkanlılık ort. {finish:0.0}): ceza sahası içinde boş adam bırakma.");
            else if (finish <= 10.5) weak.Add($"Hücumda bitiricilik zayıf (ort. {finish:0.0}): savunmayı derin kurup pozisyon vermeyi göze alabilirsin.");
            double aerial = Avg(att, PlayerAttribute.Heading, PlayerAttribute.JumpingReach);
            if (aerial >= 15) strong.Add($"Forvetleri havada güçlü (ort. {aerial:0.0}): orta açılmasını engelle, kanat oyuncularına yakın baskı.");
            double press = Avg(att, PlayerAttribute.WorkRate, PlayerAttribute.Stamina);
            if (press <= 10) weak.Add($"Forvetler pres yapmaz (Çalışkanlık/Dayanıklılık ort. {press:0.0}): stoperlerin rahatça topla çıkabilir, geriden oyun kur.");
        }
        foreach (var (p, _) in gk)
        {
            if (p.Attribute(PlayerAttribute.AerialReach) <= 11 || p.Attribute(PlayerAttribute.CommandOfArea) <= 11)
                weak.Add($"Kaleci {Short(p)} hava toplarında zayıf: köşe vuruşlarında kaleciyi perdele, ceza sahasına yüksek orta.");
            if (p.Attribute(PlayerAttribute.OneOnOnes) <= 11) weak.Add($"Kaleci {Short(p)} bire birde zayıf: ara paslarla bire bir pozisyon ara.");
            if (p.Attribute(PlayerAttribute.Handling) <= 11) weak.Add($"Kaleci {Short(p)} topu tutamayabilir: uzaktan şut çek, dönen toplara koşu yap.");
            if (p.Attribute(PlayerAttribute.Reflexes) >= 16) strong.Add($"Kaleci {Short(p)} refleksleri çok iyi: yakın mesafeden şut yerine plase ya da kaleciyi çalımlama.");
            if (p.Attribute(PlayerAttribute.Kicking) <= 10 && p.Attribute(PlayerAttribute.Passing) <= 10)
                weak.Add($"Kaleci {Short(p)} ayakla zayıf: kale vuruşlarında ve geri paslarda kaleciye baskı.");
        }
        double temper = xi.Count == 0 ? 10 : xi.Average(x => (double)x.Player.PersonalityValue(PersonalityAttribute.Temperament));
        if (temper <= 9) weak.Add($"Takımın mizacı düşük (ort. {temper:0.0}): sert ve agresif oyna, kart görme ihtimalleri yüksek.");
        double important = xi.Count == 0 ? 10 : xi.Average(x => (double)x.Player.Attribute(PlayerAttribute.ImportantMatches));
        if (important <= 9) weak.Add($"Büyük maçlarda düşüş yaşayabilirler (Önemli Maçlar ort. {important:0.0}).");
        return (weak, strong);
    }

    /// <summary>Opposition instructions for the opponent's most dangerous players.</summary>
    List<(PlayerRecord Player, PlayerPosition Position, List<string> Tips)> PlayerTips(Squad squad)
    {
        var result = new List<(PlayerRecord, PlayerPosition, List<string>)>();
        foreach (var (p, position) in squad.Eleven.OrderByDescending(x => x.Player.CurrentAbility))
        {
            if (position == PlayerPosition.Goalkeeper) continue;
            var tips = new List<string>();
            int left = p.Attribute(PlayerAttribute.LeftFoot), right = p.Attribute(PlayerAttribute.RightFoot);
            if (Math.Min(left, right) <= 8 && Math.Abs(left - right) >= 5)
                tips.Add($"Zayıf ayağına yönlendir: {(left < right ? "sol" : "sağ")} ayağı zayıf ({Math.Min(left, right)}).");
            if (p.Attribute(PlayerAttribute.Dribbling) >= 15 || HasMove(p, 46) || HasMove(p, 51))
                tips.Add($"Yakın markaj, kayarak müdahaleye girme: çalımı güçlü (Dripling {p.Attribute(PlayerAttribute.Dribbling)}).");
            if (p.Attribute(PlayerAttribute.Passing) >= 15 && p.Attribute(PlayerAttribute.Vision) >= 15)
                tips.Add($"Sıkı baskı: oyun kurucu (Pas {p.Attribute(PlayerAttribute.Passing)}, Vizyon {p.Attribute(PlayerAttribute.Vision)}); top almasına izin verme.");
            if (p.Attribute(PlayerAttribute.LongShots) >= 15 || HasMove(p, 8))
                tips.Add($"Ceza sahası dışında boş bırakma: uzaktan şut çeker (Uzaktan Şut {p.Attribute(PlayerAttribute.LongShots)}).");
            if (LineOf(position) == Line.Attack && p.Attribute(PlayerAttribute.Finishing) >= 15)
                tips.Add($"Ceza sahasında yakın markaj: bitiriciliği yüksek (Bitiricilik {p.Attribute(PlayerAttribute.Finishing)}).");
            if (p.Attribute(PlayerAttribute.Heading) >= 15 || p.Attribute(PlayerAttribute.JumpingReach) >= 16)
                tips.Add($"Duran toplarda en iyi hava topu oyuncunla adam adama markaj (Kafa {p.Attribute(PlayerAttribute.Heading)}, Erişim {p.Attribute(PlayerAttribute.JumpingReach)}).");
            if (p.Attribute(PlayerAttribute.Pace) >= 16 || p.Attribute(PlayerAttribute.Acceleration) >= 16)
                tips.Add($"Arkasında alan bırakma: çok hızlı (Hız {p.Attribute(PlayerAttribute.Pace)}, Hızlanma {p.Attribute(PlayerAttribute.Acceleration)}).");
            if (HasMove(p, 39) || HasMove(p, 57) || HasMove(p, 58))
                tips.Add("İçe kat eder: içeriyi kapat, dışarı (çizgiye) yönlendir.");
            if (HasMove(p, 13) || HasMove(p, 4))
                tips.Add("Ofsayt çizgisini zorlar / kanallara koşar: savunma çizgisini iyi koru, derin oyna.");
            if (p.Attribute(PlayerAttribute.Composure) <= 9 && LineOf(position) != Line.Attack)
                tips.Add($"Baskı yap: topla soğukkanlı değil (Soğukkanlılık {p.Attribute(PlayerAttribute.Composure)}).");
            if (p.PersonalityValue(PersonalityAttribute.Temperament) <= 7 || p.Attribute(PlayerAttribute.Aggression) >= 17)
                tips.Add("Kışkırt: mizacı düşük ya da çok agresif, kart görebilir.");
            if (tips.Count > 0) result.Add((p, position, tips));
            if (result.Count >= 7) break;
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
            double speedA = Avg(a, PlayerAttribute.Pace, PlayerAttribute.Acceleration), speedB = Avg(b, PlayerAttribute.Pace, PlayerAttribute.Acceleration);
            double airA = Avg(a, PlayerAttribute.Heading, PlayerAttribute.JumpingReach), airB = Avg(b, PlayerAttribute.Heading, PlayerAttribute.JumpingReach);
            string verdict = caA - caB >= 5 ? "üstünüz" : caB - caA >= 5 ? "rakip üstün" : "denk";
            lines.Add($"{LineTr(line)}: CA {caA:0} - {caB:0} ({verdict}) · hız {speedA:0.0} - {speedB:0.0} · hava {airA:0.0} - {airB:0.0}");
        }
        var myAtt = mine.Eleven.Where(x => LineOf(x.Position) == Line.Attack).ToList();
        var theirDef = theirs.Eleven.Where(x => LineOf(x.Position) == Line.Defence).ToList();
        if (myAtt.Count > 0 && theirDef.Count > 0)
        {
            double gap = Avg(myAtt, PlayerAttribute.Pace, PlayerAttribute.Acceleration) - Avg(theirDef, PlayerAttribute.Pace, PlayerAttribute.Acceleration);
            if (gap >= 2) lines.Add($"Forvetlerin rakip savunmadan {gap:0.0} puan daha hızlı: derin koşu ve savunma arkasına top en büyük silahın.");
            double air = Avg(myAtt, PlayerAttribute.Heading, PlayerAttribute.JumpingReach) - Avg(theirDef, PlayerAttribute.Heading, PlayerAttribute.JumpingReach);
            if (air >= 2) lines.Add($"Forvetlerin havada rakip savunmadan {air:0.0} puan iyi: kanatlardan orta ve duran toplar.");
        }
        var myDef = mine.Eleven.Where(x => LineOf(x.Position) == Line.Defence).ToList();
        var theirAtt = theirs.Eleven.Where(x => LineOf(x.Position) == Line.Attack).ToList();
        if (myDef.Count > 0 && theirAtt.Count > 0)
        {
            double gap = Avg(theirAtt, PlayerAttribute.Pace, PlayerAttribute.Acceleration) - Avg(myDef, PlayerAttribute.Pace, PlayerAttribute.Acceleration);
            if (gap >= 2) lines.Add($"Dikkat: rakip forvetler savunmandan {gap:0.0} puan hızlı. Savunma çizgini geri çek, ofsayt tuzağına güvenme.");
        }
        return lines;
    }

    static List<string> TrainingFocus(List<string> weak, List<string> strong, List<string> comparison)
    {
        var focus = new List<string>();
        string all = string.Join(" ", weak.Concat(comparison));
        string danger = string.Join(" ", strong.Concat(comparison));
        if (all.Contains("orta") || all.Contains("duran top") || all.Contains("havada")) focus.Add("Duran toplar (hücum) ve orta çalışması");
        if (all.Contains("derin koşu") || all.Contains("arkasına")) focus.Add("Hücum: savunma arkasına koşu ve ara pas");
        if (all.Contains("pres") || all.Contains("baskı")) focus.Add("Önde pres ve top kazanma (taktik antrenmanı)");
        if (all.Contains("yorulur") || all.Contains("tempolu")) focus.Add("Kondisyon / dayanıklılık, maç günü dinlenmesini dengele");
        if (all.Contains("bire bir")) focus.Add("Bitiricilik ve bire bir");
        if (danger.Contains("hızlı") || danger.Contains("çizgi")) focus.Add("Savunma organizasyonu ve savunma çizgisi");
        if (danger.Contains("havada güçlü") || danger.Contains("Duran top")) focus.Add("Duran toplar (savunma)");
        if (danger.Contains("oyun kurucu") || danger.Contains("topu iyi")) focus.Add("Pas yollarını kapatma / alan savunması");
        if (focus.Count == 0) focus.Add("Belirgin bir zaaf yok: genel taktik antrenmanı ve maç hazırlığı");
        return focus.Distinct().ToList();
    }

    void ShowAssistant()
    {
        if (backend.Data is not { } data) { FocusSay("Önce Load Game ile kariyeri yükle."); return; }
        EnsureMovesReader();
        var clubs = data.Players.Where(p => p.Club is { Address: not 0 }).GroupBy(p => p.Club!.Address)
            .Select(g => new ClubChoice(g.Key, g.First().ClubName, g.Count())).OrderBy(c => c.Name, StringComparer.CurrentCulture).ToList();
        ulong? myClub = MyClubAddress();

        var mine = new ComboBox { ItemsSource = clubs, HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 420 };
        mine.SelectedIndex = myClub is { } m ? clubs.FindIndex(c => c.Address == m) : -1;
        var search = new TextBox { Watermark = "Rakip kulübü ara (en az 2 harf)" };
        var found = new ListBox { Height = 260, Background = Brushes.Transparent };
        var foundClubs = new List<ClubChoice>();
        var myFormation = new ComboBox { ItemsSource = Formations, SelectedIndex = 0, Width = 110 };
        var theirFormation = new ComboBox { ItemsSource = Formations, SelectedIndex = 0, Width = 110 };
        var note = new TextBox { Watermark = "Notların (rakip raporundan: dizilişi, oyun tarzı…)", AcceptsReturn = true, Height = 80, TextWrapping = TextWrapping.Wrap };

        search.TextChanged += (_, _) =>
        {
            var text = (search.Text ?? "").Trim();
            foundClubs = text.Length < 2 ? new List<ClubChoice>() : clubs.Where(c => c.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)).Take(40).ToList();
            found.ItemsSource = foundClubs;
        };

        var report = new StackPanel { Spacing = 0, Margin = new Thickness(16, 12) };
        report.Children.Add(DevText("Rakip seç ve 'Analiz et'e bas.", 14, UiKit.TextMuted));

        Control Bullets(IEnumerable<string> items, IBrush color)
        {
            var panel = new StackPanel { Spacing = 4 };
            foreach (var item in items) panel.Children.Add(DevText("• " + item, 13, color));
            return panel;
        }

        Control ElevenView(Squad squad)
        {
            var panel = new StackPanel { Spacing = 2 };
            foreach (var (p, position) in squad.Eleven)
                panel.Children.Add(DevText($"{PositionTr(position)}: {p.DisplayName}  ·  CA {p.CurrentAbility}", 12.5, UiKit.TextSecondary));
            return panel;
        }

        void Analyze()
        {
            if (mine.SelectedItem is not ClubChoice myChoice) { FocusSay("Kendi kulübünü seç."); return; }
            if (found.SelectedIndex < 0 || found.SelectedIndex >= foundClubs.Count) { FocusSay("Rakip kulübü listeden seç."); return; }
            var theirChoice = foundClubs[found.SelectedIndex];
            var my = ReadSquad(myChoice.Address, (Formation)myFormation.SelectedItem!);
            var their = ReadSquad(theirChoice.Address, (Formation)theirFormation.SelectedItem!);
            var (weak, strong) = TeamReport(their);
            var (myWeak, _) = TeamReport(my);
            var tips = PlayerTips(their);
            var compare = CompareSquads(my, their);
            var training = TrainingFocus(weak, strong, compare);

            report.Children.Clear();
            report.Children.Add(DevText($"{myChoice.Name}  –  {theirChoice.Name}", 22, UiKit.TextPrimary, true));
            report.Children.Add(DevText($"Rakibin olası ilk 11'i ({theirFormation.SelectedItem}, en yüksek CA'lılar). Gerçek kadroyu oyundaki rakip raporundan kontrol et.", 12, UiKit.TextMuted));
            var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,10,*"), Margin = new Thickness(0, 8, 0, 0) };
            var left = DevCard($"{theirChoice.Name} ilk 11", ElevenView(their));
            var right = DevCard($"{myChoice.Name} ilk 11", ElevenView(my));
            Grid.SetColumn(right, 2);
            columns.Children.Add(left); columns.Children.Add(right);
            report.Children.Add(columns);
            report.Children.Add(DevCard("Rakibin zaafları ve nasıl kullanılır", weak.Count == 0 ? DevText("Belirgin bir zaaf bulunamadı.", 13) : Bullets(weak, DevGreen)));
            report.Children.Add(DevCard("Rakibin güçlü yanları ve önlemler", strong.Count == 0 ? DevText("Öne çıkan bir güçlü yan yok.", 13) : Bullets(strong, DevAmber)));
            var tipPanel = new StackPanel { Spacing = 8 };
            foreach (var (p, position, list) in tips)
            {
                tipPanel.Children.Add(DevText($"{p.DisplayName}  ·  {PositionTr(position)}  ·  CA {p.CurrentAbility}", 13.5, UiKit.TextPrimary, true));
                tipPanel.Children.Add(Bullets(list, UiKit.TextSecondary));
            }
            report.Children.Add(DevCard("Rakip oyunculara talimatlar (Rakip Talimatları ekranında uygula)",
                tips.Count == 0 ? DevText("Özel talimat gerektiren oyuncu yok.", 13) : tipPanel));
            report.Children.Add(DevCard("Karşılaştırma (biz – rakip)", compare.Count == 0 ? DevText("Karşılaştırılacak veri yok.", 13) : Bullets(compare, UiKit.TextSecondary)));
            report.Children.Add(DevCard("Bu maça hazırlık: antrenman odağı", Bullets(training, UiKit.TextSecondary)));
            if (myWeak.Count > 0) report.Children.Add(DevCard("Kendi takımının zaafları (rakip bunları kullanabilir)", Bullets(myWeak, UiKit.TextMuted)));
            if (!string.IsNullOrWhiteSpace(note.Text)) report.Children.Add(DevCard("Notların", DevText(note.Text!, 13)));
            FocusSay($"Asistan: {theirChoice.Name} analizi hazır.");
        }

        var analyze = FocusButton("Analiz et", Analyze);
        analyze.Classes.Add("accent");
        analyze.HorizontalAlignment = HorizontalAlignment.Stretch;
        analyze.HorizontalContentAlignment = HorizontalAlignment.Center;
        found.DoubleTapped += (_, _) => Analyze();

        var leftPanel = new StackPanel { Spacing = 8, Margin = new Thickness(12) };
        leftPanel.Children.Add(DevText("ASİSTAN", 15, DevPurple, true));
        leftPanel.Children.Add(DevText("Kulübüm", 11.5, UiKit.TextMuted));
        leftPanel.Children.Add(mine);
        leftPanel.Children.Add(FocusRow(FocusLabel("Dizilişim"), myFormation));
        leftPanel.Children.Add(DevText("Rakip", 11.5, UiKit.TextMuted));
        leftPanel.Children.Add(search);
        leftPanel.Children.Add(found);
        leftPanel.Children.Add(FocusRow(FocusLabel("Rakip dizilişi"), theirFormation));
        leftPanel.Children.Add(note);
        leftPanel.Children.Add(analyze);
        leftPanel.Children.Add(DevText("Fikstür, maç istatistikleri ve antrenman takvimi editörden okunamaz; öneriler oyunda elle uygulanır.", 11.5, UiKit.TextMuted));

        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("320,*") };
        var leftBorder = new Border
        {
            Background = UiKit.SurfaceAlt, BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(0, 0, 1, 0),
            Child = new ScrollViewer { Content = leftPanel },
        };
        var right = new ScrollViewer { Content = report };
        Grid.SetColumn(right, 1);
        root.Children.Add(leftBorder);
        root.Children.Add(right);
        new Window
        {
            Title = "Asistan", Width = 1240, Height = 860, MinWidth = 900, MinHeight = 600,
            Background = UiKit.WindowBg, Content = root, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        }.Show(this);
    }
}
