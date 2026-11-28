using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>
/// Kiralama Merkezi: oyuncunun ilk 11'de oynayacağı, antrenman tesisi iyi kulüpleri bulur ve editörün kiralık koduyla kiralar.
/// </summary>
public sealed partial class MainWindow
{
    sealed record LoanClub(ClubEntry Club, TeamEntry Team, int Training, int SquadLevel, int Rivals, int BestRival, string League, bool Starter, double Score, long? Reputation);

    // How many players a usual formation fields in each position: a player starts when fewer than this are better than him.
    static int StartingSlots(PlayerPosition p) => p switch { PlayerPosition.DefenderCentral or PlayerPosition.MidfielderCentral => 2, _ => 1 };

    void ShowLoanCenter()
    {
        if (backend.Data is not { } data) { FocusSay("Önce Load Game ile kariyeri yükle."); return; }
        if (MyClubAddress() is not { } myClub) { FocusSay("Menajerinin kulübü bulunamadı."); return; }
        var session = backend.Session;
        var allPlayers = data.Players;
        var today = session.ReadGameDate() ?? DateOnly.FromDateTime(DateTime.Today);
        var seasonEnd = new DateOnly(today.Month >= 7 ? today.Year + 1 : today.Year, 6, 30);

        var list = new ListBox { Background = Brushes.Transparent };
        var search = new TextBox { Watermark = "Oyuncu ara…" };
        var people = new List<PlayerRecord>();
        var detail = new StackPanel { Spacing = 8, Margin = new Thickness(16, 12) };
        IReadOnlyList<ClubEntry>? clubs = null;
        PlayerRecord? selected = null;

        List<PlayerRecord> MyPlayers() => allPlayers.Where(p => p.Club?.Address == myClub && p.Id is not null)
            .GroupBy(p => p.Id).Select(g => session.Players.Reload(g.First().Address) is { } f && f.Id == g.Key ? f : g.First())
            .OrderBy(p => p.AgeOn(today) ?? 99).ThenByDescending(p => p.PotentialAbility).ToList();

        void FillList()
        {
            string q = (search.Text ?? "").Trim();
            people = MyPlayers().Where(p => q.Length == 0 || p.DisplayName.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
            list.ItemsSource = people.Select(p =>
            {
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(2, 3, 12, 3) };
                var left = new StackPanel { Spacing = 1 };
                left.Children.Add(DevText(p.DisplayName, 13.5, UiKit.TextPrimary, true));
                left.Children.Add(DevText($"{p.AgeOn(today)?.ToString() ?? "?"} yaş · {p.PositionSummary}", 11.5, UiKit.TextMuted));
                var right = DevText($"{p.CurrentAbility} / {p.PotentialAbility}", 12.5, DevPurple, true);
                Grid.SetColumn(right, 1);
                grid.Children.Add(left); grid.Children.Add(right);
                return (Control)grid;
            }).ToList();
        }

        List<LoanClub> Candidates(PlayerRecord p, bool onlyStarter, int minTraining)
        {
            if (clubs is null) return [];
            var slot = BestPosition(p);
            int slots = StartingSlots(slot);
            var byClub = allPlayers.Where(x => x.Club is { Address: not 0 } && x.Club.Address != myClub).GroupBy(x => x.Club!.Address)
                .ToDictionary(g => g.Key, g => g.GroupBy(x => x.Id).Select(y => y.First()).ToList());
            var result = new List<LoanClub>();
            foreach (var club in clubs)
            {
                if (club.Address == myClub || club.Gender != p.Gender && club.Gender != Core.Offsets.Gender.Unknown && p.Gender != Core.Offsets.Gender.Unknown) continue;
                if (!byClub.TryGetValue(club.Address, out var squad) || squad.Count < 16) continue;
                var team = club.Teams.FirstOrDefault(t => t.IsFirstTeam);
                if (team is null) continue;
                int level = (int)squad.Select(x => (double)x.CurrentAbility).OrderByDescending(x => x).Take(11).Average();
                // He should start, but the club should not be so weak that the football stops helping him.
                if (level < p.CurrentAbility - 30) continue;
                var rivals = squad.Where(x => Familiarity(x, slot) >= 15 && x.CurrentAbility >= p.CurrentAbility - 2).Select(x => (int)x.CurrentAbility).OrderByDescending(x => x).ToList();
                bool starter = rivals.Count < slots;
                if (onlyStarter && !starter) continue;
                int training = 0;
                try { training = (int)(session.ClubFields.Read(club.Address, ClubField.Training) ?? 0); } catch (Exception) { }
                if (training < minTraining) continue;
                string league = squad.GroupBy(x => x.DivisionName).OrderByDescending(g => g.Count()).First().Key;
                long? reputation = null;
                try { reputation = session.ClubFields.Read(club.Address, ClubField.TeamReputation); } catch (Exception) { }
                // Facilities first (checked against the game: Burton trains at St George's Park, 20/20); reputation only breaks ties.
                double score = training * 3 + (reputation ?? 0) / 1000.0 + (level - p.CurrentAbility) * 0.6 + (starter ? 10 : -10 * (rivals.Count - slots + 1));
                result.Add(new LoanClub(club, team, training, level, rivals.Count, rivals.FirstOrDefault(), league, starter, score, reputation));
            }
            return result.OrderByDescending(x => x.Score).Take(20).ToList();
        }

        static string TrainingText(int t) => t switch
        {
            >= 19 => "son teknoloji", >= 17 => "mükemmel", >= 15 => "çok iyi", >= 13 => "iyi", >= 10 => "ortalama", >= 7 => "yeterli", _ => "zayıf",
        };

        void ShowPlayer(PlayerRecord p)
        {
            selected = p;
            detail.Children.Clear();
            detail.Children.Add(DevText(p.DisplayName, 24, UiKit.TextPrimary, true));
            detail.Children.Add(DevText($"{p.AgeOn(today)?.ToString() ?? "?"} yaş · {p.PositionSummary} · CA {p.CurrentAbility} / PA {p.PotentialAbility} · mevki: {PositionTr(BestPosition(p))}", 13, UiKit.TextMuted));

            var onlyStarter = new CheckBox { Content = "Sadece ilk 11 oynayacağı kulüpler", IsChecked = true };
            var minTraining = new NumericUpDown { Minimum = 0, Maximum = 20, Value = 13, Increment = 1, FormatString = "0", Width = 70, ShowButtonSpinner = false };
            ToolTip.SetTip(minTraining, "Antrenman tesisi en az (0-20). 13 = iyi, 15 = çok iyi, 17 = mükemmel.");
            var wagePercent = new NumericUpDown { Minimum = 0, Maximum = 100, Value = 100, Increment = 10, FormatString = "0'%'", Width = 80, ShowButtonSpinner = false };
            ToolTip.SetTip(wagePercent, "Maaşın yüzde kaçını kiralayan kulüp ödesin.");
            var endBox = new DateBox { Text = DateSetting.Format(seasonEnd), Width = 130 };
            var recall = new CheckBox { Content = "Geri çağırılabilir", IsChecked = true };
            var clubList = new ListBox { Height = 360, Background = UiKit.SurfaceAlt };
            var summary = DevText("", 13, UiKit.TextPrimary, true);
            List<LoanClub> found = [];

            void Fill()
            {
                found = Candidates(p, onlyStarter.IsChecked == true, (int)(minTraining.Value ?? 0));
                clubList.ItemsSource = found.Select(c =>
                {
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(2, 3, 12, 3) };
                    var left = new StackPanel { Spacing = 1 };
                    left.Children.Add(DevText(c.Club.DisplayName, 13.5, UiKit.TextPrimary, true));
                    string rival = c.Rivals == 0 ? "mevkisinde ondan iyisi yok" : $"mevkisinde {c.Rivals} rakip (en iyisi CA {c.BestRival})";
                    left.Children.Add(DevText($"{c.League} · kadro seviyesi CA {c.SquadLevel} · {rival}{(c.Reputation is { } rep ? $" · itibar {rep:N0}" : "")}", 11.5, UiKit.TextMuted));
                    var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Spacing = 2 };
                    right.Children.Add(DevText($"tesis {c.Training}/20 · {TrainingText(c.Training)}", 12.5, c.Training >= 15 ? DevGreen : UiKit.TextSecondary, true));
                    right.Children.Add(DevText(c.Starter ? "İLK 11" : "rotasyon", 11.5, c.Starter ? DevGreen : DevAmber, true));
                    Grid.SetColumn(right, 1);
                    row.Children.Add(left); row.Children.Add(right);
                    return (Control)row;
                }).ToList();
                summary.Text = clubs is null ? "Kulüpler yükleniyor…" : found.Count == 0 ? "Bu şartlara uyan kulüp yok; tesis sınırını düşür ya da ilk 11 şartını kaldır." : "Bir kulüp seç.";
            }

            onlyStarter.IsCheckedChanged += (_, _) => Fill();
            minTraining.ValueChanged += (_, _) => Fill();
            clubList.SelectionChanged += (_, _) =>
            {
                if (clubList.SelectedIndex >= 0 && clubList.SelectedIndex < found.Count)
                    summary.Text = $"{p.DisplayName} → {found[clubList.SelectedIndex].Club.DisplayName}, {endBox.Text} tarihine kadar kiralık";
            };

            var loan = FocusButton("Kiralamayı onayla", () =>
            {
                if (clubList.SelectedIndex < 0 || clubList.SelectedIndex >= found.Count) { FocusSay("Önce bir kulüp seç."); return; }
                var c = found[clubList.SelectedIndex];
                if (!DateBox.TryParse(endBox.Text, out var end) || end <= today) { FocusSay($"Bitiş tarihini {DateSetting.Hint} biçiminde, bugünden sonra gir."); return; }
                var fresh = session.Players.Reload(p.Address);
                if (fresh is null || fresh.Id != p.Id) { FocusSay("Oyuncu yeniden okunamadı, Load Game yap."); return; }
                try
                {
                    int contractWage = session.Contracts.Read(fresh)?.Wage ?? throw new InvalidOperationException("Oyuncunun sözleşmesi okunamadı");
                    int wage = LoanCreator.WageFromPercent(contractWage, (int)(wagePercent.Value ?? 100));
                    var offer = new LoanOffer(wage, today, end, CanBeRecalled: recall.IsChecked == true);
                    var plan = session.PlanLoanCreate(fresh, c.Team.Address, offer, allPlayers);
                    backend.Edits.Execute("Player", fresh.DisplayName, "Loan", () => session.ApplyLoanCreate(plan));
                }
                catch (Exception ex) { FocusSay($"Kiralama yapılamadı: {UserMessage.For(ex)}"); return; }
                clubCache = null;
                FocusSay($"{p.DisplayName} {c.Club.DisplayName} kulübüne kiralandı. Continue in FM to see updates.");
                detail.Children.Clear();
                detail.Children.Add(DevText($"{p.DisplayName} kiralandı: {c.Club.DisplayName}, {DateSetting.Format(end)} tarihine kadar.", 16, DevGreen, true));
                detail.Children.Add(DevText("Oyunda Devam'a basınca görünür. Kariyer planı ve gelişim hızı kiralıkta da devam eder.", 12.5, UiKit.TextMuted));
            });
            loan.Classes.Add("accent");

            detail.Children.Add(FocusRow(onlyStarter, FocusLabel("Tesis en az"), minTraining));
            detail.Children.Add(DevText("Önerilen kulüpler (tesis, ilk 11 şansı ve seviyeye göre)", 14, DevPurple, true));
            detail.Children.Add(clubList);
            detail.Children.Add(FocusRow(FocusLabel("Bitiş"), endBox, FocusLabel("Maaşın"), wagePercent, FocusLabel("kiralayan öder"), recall));
            detail.Children.Add(summary);
            detail.Children.Add(loan);
            detail.Children.Add(DevText("İlk 11 tahmini: kulübün o mevkideki oyuncuları arasında ondan iyisi yoksa (stoper ve merkez orta sahada en fazla bir) ilk 11 sayılır. Oyunun kendi kararını garanti etmez.", 11.5, UiKit.TextMuted));
            Fill();
        }

        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < people.Count) ShowPlayer(people[list.SelectedIndex]);
        };
        search.TextChanged += (_, _) => FillList();

        var leftPanel = new DockPanel { Margin = new Thickness(12), LastChildFill = true };
        var top = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(DevText("KİRALAMA MERKEZİ", 15, DevPurple, true));
        top.Children.Add(search);
        DockPanel.SetDock(top, Dock.Top);
        leftPanel.Children.Add(top);
        leftPanel.Children.Add(list);
        var leftBorder = new Border { Background = UiKit.SurfaceAlt, BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(0, 0, 1, 0), Child = leftPanel };
        detail.Children.Add(DevText("Soldan kiralamak istediğin oyuncuyu seç.", 14, UiKit.TextMuted));
        var right = new ScrollViewer { Content = detail };
        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("340,*") };
        Grid.SetColumn(right, 1);
        root.Children.Add(leftBorder);
        root.Children.Add(right);
        FillList();
        new Window
        {
            Title = "Kiralama Merkezi", Width = 1100, Height = 840, MinWidth = 900, MinHeight = 600,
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
