using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>
/// Satış Merkezi: oyuncunun oyundaki değerini gösterir, uygun alıcıları önerir ve editörün mevcut transfer koduyla satar.
/// Bedel varsayılan olarak oyunun değeridir; değiştirilebilir ama değerden sapma açıkça gösterilir.
/// </summary>
public sealed partial class MainWindow
{
    sealed record SaleBuyer(ClubEntry Club, double Need, int BestAtPosition, int SquadLevel, long? Budget, long? Balance, bool Room)
    {
        public override string ToString() => Club.DisplayName;
    }

    static string SaleMoney(long value) => value >= 1_000_000
        ? "£" + (value / 1_000_000d).ToString(value >= 10_000_000 ? "0.#" : "0.##", CultureInfo.GetCultureInfo("tr-TR")) + "M"
        : value >= 1_000 ? "£" + (value / 1_000d).ToString("0", CultureInfo.GetCultureInfo("tr-TR")) + "B" : "£" + value;

    /// <summary>
    /// The game's asking price for the player; when the game shows none, the median asking price of players of
    /// similar ability and age, both as the game values them.
    /// </summary>
    static (long? Value, string Source) SaleValue(PlayerRecord p, IReadOnlyList<PlayerRecord> all)
    {
        if (p.DisplayAskingPrice is { } own and > 0) return (own, "oyunun belirlediği değer");
        var (median, count) = SimilarPrice(p, all);
        if (median is null) return (null, "oyunda değer yok ve yeterince benzer oyuncu bulunamadı");
        return (median, $"oyunda değer yok; benzer {count} oyuncunun oyundaki değerlerinin ortası");
    }

    /// <summary>
    /// The median asking price the game gives players of similar ability (CA within 3, PA within 10) and age (within 2),
    /// the player himself left out; null when fewer than 5 such players have a price.
    /// </summary>
    static (long? Median, int Count) SimilarPrice(PlayerRecord p, IEnumerable<PlayerRecord> candidates)
    {
        int? age = p.Age;
        var similar = candidates.Where(x => !ReferenceEquals(x, p) && x.DisplayAskingPrice is > 0 && Math.Abs(x.CurrentAbility - p.CurrentAbility) <= 3
                                     && Math.Abs(x.PotentialAbility - p.PotentialAbility) <= 10
                                     && (age is null || x.Age is null || Math.Abs(x.Age.Value - age.Value) <= 2))
            .Select(x => x.DisplayAskingPrice!.Value).OrderBy(x => x).ToList();
        return similar.Count < 5 ? (null, similar.Count) : (similar[similar.Count / 2], similar.Count);
    }

    void ShowSalesCenter()
    {
        if (backend.Data is not { } data) { FocusSay("Önce Load Game ile kariyeri yükle."); return; }
        if (MyClubAddress() is not { } myClub) { FocusSay("Menajerinin kulübü bulunamadı."); return; }
        var session = backend.Session;
        var allPlayers = data.Players;
        var today = session.ReadGameDate();

        var list = new ListBox { Background = Brushes.Transparent };
        var search = new TextBox { Watermark = "Oyuncu ara…" };
        var ids = new List<PlayerRecord>();
        var detail = new StackPanel { Spacing = 8, Margin = new Thickness(16, 12) };
        IReadOnlyList<ClubEntry>? clubs = null;
        PlayerRecord? selected = null;

        List<PlayerRecord> MyPlayers() => allPlayers.Where(p => p.Club?.Address == myClub && p.Id is not null)
            .GroupBy(p => p.Id).Select(g => session.Players.Reload(g.First().Address) is { } f && f.Id == g.Key ? f : g.First())
            .OrderByDescending(p => p.CurrentAbility).ToList();

        void FillList()
        {
            string q = (search.Text ?? "").Trim();
            ids = MyPlayers().Where(p => q.Length == 0 || p.DisplayName.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
            list.ItemsSource = ids.Select(p =>
            {
                var (value, _) = SaleValue(p, allPlayers);
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(2, 3, 12, 3) };
                var left = new StackPanel { Spacing = 1 };
                left.Children.Add(DevText(p.DisplayName, 13.5, UiKit.TextPrimary, true));
                int? age = today is { } t ? p.AgeOn(t) : p.Age;
                left.Children.Add(DevText($"{age?.ToString() ?? "?"} yaş · {p.PositionSummary} · CA {p.CurrentAbility}/{p.PotentialAbility}", 11.5, UiKit.TextMuted));
                var right = DevText(value is { } v ? SaleMoney(v) : "-", 12.5, DevPurple, true);
                Grid.SetColumn(right, 1);
                grid.Children.Add(left); grid.Children.Add(right);
                return (Control)grid;
            }).ToList();
        }

        List<SaleBuyer> Buyers(PlayerRecord p, long fee)
        {
            if (clubs is null) return [];
            var slot = BestPosition(p);
            var byClub = allPlayers.Where(x => x.Club is { Address: not 0 } && x.Club.Address != myClub).GroupBy(x => x.Club!.Address).ToDictionary(g => g.Key, g => g.ToList());
            var candidates = new List<(ClubEntry Club, double Need, int Best, int Level)>();
            foreach (var club in clubs)
            {
                if (club.Address == myClub || !byClub.TryGetValue(club.Address, out var squad) || squad.Count < 14) continue;
                int level = (int)squad.Select(x => (double)x.CurrentAbility).OrderByDescending(x => x).Take(11).Average();
                // A buyer roughly at the player's level or above: a much weaker club would not pay, a much stronger one would not need him.
                if (level < p.CurrentAbility - 12 || level > p.CurrentAbility + 25) continue;
                var atPosition = squad.Where(x => Familiarity(x, slot) >= 15).Select(x => (int)x.CurrentAbility).OrderByDescending(x => x).ToList();
                int best = atPosition.FirstOrDefault();
                int second = atPosition.Skip(1).FirstOrDefault();
                double need = p.CurrentAbility - (best + second) / 2.0;
                if (need < -8) continue;
                candidates.Add((club, need, best, level));
            }
            var result = new List<SaleBuyer>();
            foreach (var c in candidates.OrderByDescending(x => x.Need).Take(40))
            {
                long? budget = null, balance = null;
                try { budget = session.ClubFields.Read(c.Club.Address, ClubField.TransferBudgetRemaining); } catch (Exception) { }
                try { balance = session.ClubFields.Read(c.Club.Address, ClubField.Balance); } catch (Exception) { }
                bool room = c.Club.Teams.FirstOrDefault(t => t.IsFirstTeam)?.HasRoom ?? true;
                result.Add(new SaleBuyer(c.Club, c.Need, c.Best, c.Level, budget, balance, room));
            }
            return result.OrderByDescending(b => b.Budget is { } bud && bud >= fee).ThenByDescending(b => b.Need).Take(15).ToList();
        }

        void ShowPlayer(PlayerRecord p)
        {
            selected = p;
            detail.Children.Clear();
            int? age = today is { } t ? p.AgeOn(t) : p.Age;
            detail.Children.Add(DevText(p.DisplayName, 24, UiKit.TextPrimary, true));
            detail.Children.Add(DevText($"{age?.ToString() ?? "?"} yaş · {p.PositionSummary} · CA {p.CurrentAbility} / PA {p.PotentialAbility}", 13, UiKit.TextMuted));

            var (value, source) = SaleValue(p, allPlayers);
            var valueText = DevText(value is { } v ? $"Normal satış değeri: {SaleMoney(v)}" : "Normal satış değeri: bilinmiyor", 18, DevGreen, true);
            detail.Children.Add(valueText);
            detail.Children.Add(DevText(source, 12, UiKit.TextMuted));

            var fee = new NumericUpDown
            {
                Minimum = 0, Maximum = 2_000_000_000, Value = value ?? 0, Increment = 100_000, FormatString = "N0",
                ShowButtonSpinner = false, Width = 180, HorizontalContentAlignment = HorizontalAlignment.Right,
            };
            var deviation = DevText("", 12.5, UiKit.TextMuted);
            var strict = new CheckBox { Content = "Alıcının transfer bütçesi bedeli karşılamıyorsa satma", IsChecked = true };
            var buyerList = new ListBox { Height = 330, Background = UiKit.SurfaceAlt };
            var summary = DevText("", 13, UiKit.TextPrimary, true);
            List<SaleBuyer> buyers = [];

            void UpdateDeviation()
            {
                long f = (long)(fee.Value ?? 0);
                if (value is not { } v || v <= 0) { deviation.Text = "Oyunda değer olmadığı için bedeli sen belirliyorsun."; deviation.Foreground = DevAmber; return; }
                double pct = (f - v) * 100.0 / v;
                deviation.Text = Math.Abs(pct) < 0.5 ? "Bedel oyunun değeriyle aynı." : $"Bedel oyunun değerinin %{Math.Abs(pct):0} {(pct > 0 ? "üstünde" : "altında")}.";
                deviation.Foreground = pct > 10 ? DevAmber : UiKit.TextMuted;
            }

            void FillBuyers()
            {
                long f = (long)(fee.Value ?? 0);
                buyers = Buyers(p, f);
                buyerList.ItemsSource = buyers.Select(b =>
                {
                    bool afford = b.Budget is { } bud && bud >= f;
                    string budget = b.Budget is { } bb ? SaleMoney(bb) : "?";
                    string need = b.Need >= 3 ? "ihtiyacı var" : b.Need >= -2 ? "rotasyon" : "yedek olur";
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(2, 3, 12, 3) };
                    var left = new StackPanel { Spacing = 1 };
                    left.Children.Add(DevText(b.Club.DisplayName, 13.5, UiKit.TextPrimary, true));
                    left.Children.Add(DevText($"kadro seviyesi CA {b.SquadLevel} · bu mevkideki en iyisi CA {b.BestAtPosition} · {need}", 11.5, UiKit.TextMuted));
                    var right = DevText($"bütçe {budget}", 12.5, afford ? DevGreen : UiKit.Brush("#EF4444"), true);
                    Grid.SetColumn(right, 1);
                    row.Children.Add(left); row.Children.Add(right);
                    return (Control)row;
                }).ToList();
                if (clubs is null) summary.Text = "Kulüpler yükleniyor…";
                else if (buyers.Count == 0) summary.Text = "Bu seviyede ve bu mevkiye ihtiyacı olan alıcı bulunamadı.";
                else summary.Text = "Bir alıcı seç.";
            }

            fee.ValueChanged += (_, _) => { UpdateDeviation(); FillBuyers(); };
            var resetFee = FocusButton("Oyunun değerine dön", () => { if (value is { } v) fee.Value = v; });
            buyerList.SelectionChanged += (_, _) =>
            {
                if (buyerList.SelectedIndex < 0 || buyerList.SelectedIndex >= buyers.Count) return;
                var b = buyers[buyerList.SelectedIndex];
                summary.Text = $"{p.DisplayName} → {b.Club.DisplayName}, {SaleMoney((long)(fee.Value ?? 0))}";
            };

            var sell = FocusButton("Satışı onayla", () =>
            {
                if (buyerList.SelectedIndex < 0 || buyerList.SelectedIndex >= buyers.Count || clubs is null) { FocusSay("Önce bir alıcı seç."); return; }
                var b = buyers[buyerList.SelectedIndex];
                long f = (long)(fee.Value ?? 0);
                if (f > int.MaxValue) { FocusSay("Bedel çok yüksek."); return; }
                if (strict.IsChecked == true && !(b.Budget is { } bud && bud >= f)) { FocusSay($"{b.Club.DisplayName} bu bedeli transfer bütçesiyle karşılayamıyor."); return; }
                var fresh = session.Players.Reload(p.Address);
                if (fresh is null || fresh.Id != p.Id) { FocusSay("Oyuncu yeniden okunamadı, Load Game yap."); return; }
                try
                {
                    var plan = session.Transfers.Plan(fresh, clubs, b.Club, (int)f);
                    backend.Edits.Execute("Player", fresh.DisplayName, "Sale", () => session.ApplyTransfer(plan, 0));
                }
                catch (Exception ex) { FocusSay($"Satış yapılamadı: {UserMessage.For(ex)}"); return; }
                clubCache = null;
                FocusSay($"{p.DisplayName} {b.Club.DisplayName} kulübüne {SaleMoney(f)} karşılığında satıldı. Continue in FM to see updates.");
                detail.Children.Clear();
                detail.Children.Add(DevText($"{p.DisplayName} satıldı: {b.Club.DisplayName}, {SaleMoney(f)}.", 16, DevGreen, true));
                detail.Children.Add(DevText("Kasa ve kadrolar oyunda Devam'a basınca güncellenir. Oyuncunun sözleşmesini yeni kulübünde kontrol etmek istersen editördeki oyuncu sayfasına bak.", 12.5, UiKit.TextMuted));
                FillList();
            });
            sell.Classes.Add("accent");

            detail.Children.Add(FocusRow(FocusLabel("Bedel"), fee, resetFee));
            detail.Children.Add(deviation);
            detail.Children.Add(DevText("Uygun alıcılar (ihtiyaç ve bütçeye göre)", 14, DevPurple, true));
            detail.Children.Add(buyerList);
            detail.Children.Add(strict);
            detail.Children.Add(summary);
            detail.Children.Add(sell);
            detail.Children.Add(DevText("Satış anında yapılır: bonservis kasana ve sezonun transfer gelirine eklenir, alıcının kasasından düşer. Gelecek satıştan pay, bonus ve taksit yoktur.", 11.5, UiKit.TextMuted));
            UpdateDeviation();
            FillBuyers();
        }

        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < ids.Count) ShowPlayer(ids[list.SelectedIndex]);
        };
        search.TextChanged += (_, _) => FillList();

        var leftPanel = new DockPanel { Margin = new Thickness(12), LastChildFill = true };
        var top = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(DevText("SATIŞ MERKEZİ", 15, DevPurple, true));
        top.Children.Add(search);
        DockPanel.SetDock(top, Dock.Top);
        leftPanel.Children.Add(top);
        leftPanel.Children.Add(list);
        var leftBorder = new Border { Background = UiKit.SurfaceAlt, BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(0, 0, 1, 0), Child = leftPanel };
        detail.Children.Add(DevText("Soldan satmak istediğin oyuncuyu seç.", 14, UiKit.TextMuted));
        var right = new ScrollViewer { Content = detail };
        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("340,*") };
        Grid.SetColumn(right, 1);
        root.Children.Add(leftBorder);
        root.Children.Add(right);
        FillList();
        new Window
        {
            Title = "Satış Merkezi", Width = 1100, Height = 820, MinWidth = 900, MinHeight = 600,
            Background = UiKit.WindowBg, Content = root, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        }.Show(this);

        var players = allPlayers.ToArray();
        _ = Task.Run(() => session.LoadClubs(players)).ContinueWith(task => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (task.IsFaulted) { FocusSay($"Kulüpler yüklenemedi: {UserMessage.For(task.Exception!.InnerException!)}"); return; }
            clubs = task.Result;
            if (selected is not null) ShowPlayer(selected);
        }));
    }
}
