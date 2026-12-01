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
/// Bedel varsayılan olarak oyunun değeridir; değiştirilebilir ama değerden sapma açıkça gösterilir. Takas modu bizim bir
/// oyuncumuzu başka kulübün bir oyuncusuyla güncel değerleri üzerinden değiştirir (iki transfer, aradaki fark kasaya); genç
/// transferi modu 18 yaş altı oyuncuları da (oyunun yurt dışı transfer engeline takılmadan) bizim kulübe alır.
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

    /// <summary>The player's attributes, hidden attributes and personality as the editor reads them, in the
    /// Development Center's columns, read-only; CA and PA on top.</summary>
    static Control SaleAttributes(PlayerRecord p)
    {
        Control Column(string title, IEnumerable<string> keys)
        {
            var column = new StackPanel { Spacing = 1, Margin = new Thickness(0, 0, 14, 0) };
            column.Children.Add(DevText(title, 12, DevPurple, true));
            foreach (var key in keys)
            {
                int value = FocusValue(p, key);
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 19 };
                var label = DevText(FocusName(key).Replace("Gizli: ", "").Replace("Karakter: ", "").Replace("Kaleci: ", ""), 12.5, UiKit.TextSecondary);
                label.TextWrapping = TextWrapping.NoWrap;
                label.TextTrimming = TextTrimming.CharacterEllipsis;
                var number = DevText(value.ToString(), 13, DevValueColor(value), true);
                number.Margin = new Thickness(6, 0, 0, 0);
                Grid.SetColumn(number, 1);
                row.Children.Add(label);
                row.Children.Add(number);
                column.Children.Add(row);
            }
            return column;
        }
        bool keeper = p.Position(PlayerPosition.Goalkeeper) >= 15;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), Margin = new Thickness(0, 4, 0, 4) };
        var columns = new[]
        {
            Column(keeper ? "Kalecilik" : "Teknik", (keeper ? DevGoalkeeping : DevTechnical).Select(k => "A:" + k)),
            Column("Zihinsel", DevMental.Select(k => "A:" + k)),
            Column("Fiziksel", DevPhysical.Select(k => "A:" + k)),
            Column("Gizli ve karakter", DevHidden),
        };
        for (int i = 0; i < columns.Length; i++) { Grid.SetColumn(columns[i], i); grid.Children.Add(columns[i]); }
        var box = new StackPanel { Spacing = 4 };
        box.Children.Add(DevText($"CA {p.CurrentAbility}  ·  PA {p.PotentialAbility}", 16, UiKit.TextPrimary, true));
        box.Children.Add(grid);
        return box;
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
        string[] modes = ["Sat", "Takas", "Genç / regen transferi"];
        var modeBox = new ComboBox { ItemsSource = modes, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        int[] ageLimits = [16, 17, 18, 21];
        var ageBox = new ComboBox { ItemsSource = ageLimits.Select(a => $"{a} yaş ve altı").ToArray(), SelectedIndex = 2, HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = false };
        int Mode() => Math.Max(0, modeBox.SelectedIndex);
        // Regens are the players the game created: their ids form one block above a gap of about a million (RegenIds).
        int? firstRegenId = RegenIds.FirstCreatedId(allPlayers.Where(p => p.Id is not null).Select(p => p.Id!.Value));
        bool IsRegen(PlayerRecord p) => firstRegenId is { } first && p.Id is { } id && id >= first;
        var originBox = new ComboBox { ItemsSource = new[] { "Hepsi", "Sadece regen (oyunun ürettikleri)", "Sadece gerçek oyuncular" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = false };
        var ids = new List<PlayerRecord>();
        var detail = new StackPanel { Spacing = 8, Margin = new Thickness(16, 12) };
        IReadOnlyList<ClubEntry>? clubs = null;
        PlayerRecord? selected = null;

        List<PlayerRecord> MyPlayers() => allPlayers.Where(p => p.Club?.Address == myClub && p.Id is not null)
            .GroupBy(p => p.Id).Select(g => session.Players.Reload(g.First().Address) is { } f && f.Id == g.Key ? f : g.First())
            .OrderByDescending(p => p.CurrentAbility).ToList();

        int? AgeOf(PlayerRecord p) => today is { } t ? p.AgeOn(t) : p.Age;
        bool Men(PlayerRecord p) => p.Gender != Fm27Editor.Core.Offsets.Gender.Women && p.Club?.Gender != Fm27Editor.Core.Offsets.Gender.Women;

        /// <summary>Other clubs' players at or under the chosen age, best potential first.</summary>
        List<PlayerRecord> YoungPlayers(string q)
        {
            int limit = ageLimits[Math.Max(0, ageBox.SelectedIndex)];
            return allPlayers.Where(p => p.Id is not null && p.Club is { Address: not 0 } c && c.Address != myClub && Men(p)
                                         && AgeOf(p) is int a && a <= limit
                                         && (originBox.SelectedIndex switch { 1 => IsRegen(p), 2 => !IsRegen(p), _ => true })
                                         && (q.Length == 0 || p.DisplayName.Contains(q, StringComparison.CurrentCultureIgnoreCase)))
                .GroupBy(p => p.Id).Select(g => g.First())
                .OrderByDescending(p => p.PotentialAbility).ThenByDescending(p => p.CurrentAbility).Take(300).ToList();
        }

        Grid PlayerRow(PlayerRecord p, bool withClub)
        {
            var (value, _) = SaleValue(p, allPlayers);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(2, 3, 12, 3) };
            var left = new StackPanel { Spacing = 1 };
            left.Children.Add(DevText(p.DisplayName + (IsRegen(p) ? "  · regen" : ""), 13.5, UiKit.TextPrimary, true));
            left.Children.Add(DevText((withClub ? (p.Club?.Name ?? "?") + " · " : "") + $"{AgeOf(p)?.ToString() ?? "?"} yaş · {p.PositionSummary} · CA {p.CurrentAbility}/{p.PotentialAbility}", 11.5, UiKit.TextMuted));
            var right = DevText(value is { } v ? SaleMoney(v) : "-", 12.5, DevPurple, true);
            Grid.SetColumn(right, 1);
            grid.Children.Add(left); grid.Children.Add(right);
            return grid;
        }

        void FillList()
        {
            string q = (search.Text ?? "").Trim();
            if (Mode() == 2)
            {
                ids = YoungPlayers(q);
                list.ItemsSource = ids.Select(p => (Control)PlayerRow(p, true)).ToList();
                return;
            }
            ids = MyPlayers().Where(p => q.Length == 0 || p.DisplayName.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
            list.ItemsSource = ids.Select(p =>
            {
                var (value, _) = SaleValue(p, allPlayers);
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(2, 3, 12, 3) };
                var left = new StackPanel { Spacing = 1 };
                left.Children.Add(DevText(p.DisplayName, 13.5, UiKit.TextPrimary, true));
                int? age = AgeOf(p);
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

        long? OurBudget() { try { return session.ClubFields.Read(myClub, ClubField.TransferBudgetRemaining); } catch (Exception) { return null; } }

        /// <summary>Takas: bizim oyuncumuz karşı kulübe kendi güncel değerine, karşı oyuncu bize kendi güncel değerine geçer;
        /// iki ayrı transfer olarak yazılır, kasaya giren ve çıkan aradaki farkı bırakır. İkinci transfer olmazsa ilki geri alınır.</summary>
        void ShowSwap(PlayerRecord p)
        {
            selected = p;
            detail.Children.Clear();
            var (ourValue, ourSource) = SaleValue(p, allPlayers);
            detail.Children.Add(DevText(p.DisplayName, 24, UiKit.TextPrimary, true));
            detail.Children.Add(DevText($"{AgeOf(p)?.ToString() ?? "?"} yaş · {p.PositionSummary} · CA {p.CurrentAbility} / PA {p.PotentialAbility}", 13, UiKit.TextMuted));
            detail.Children.Add(DevText(ourValue is { } ov ? $"Güncel değeri: {SaleMoney(ov)}" : "Güncel değeri: bilinmiyor", 18, DevGreen, true));
            detail.Children.Add(DevText(ourSource, 12, UiKit.TextMuted));
            var otherSearch = new TextBox { Watermark = "Takas edilecek oyuncuyu ara (başka kulüpten)…" };
            var otherList = new ListBox { Height = 300, Background = UiKit.SurfaceAlt };
            var summary = DevText("Takas edeceğin oyuncuyu ara ve seç.", 13, UiKit.TextPrimary, true);
            var otherAttributes = new ContentControl();
            summary.TextWrapping = TextWrapping.Wrap;
            List<PlayerRecord> others = [];

            void FillOthers()
            {
                string q = (otherSearch.Text ?? "").Trim();
                others = q.Length < 2 ? [] : allPlayers.Where(x => x.Id is not null && x.Club is { Address: not 0 } c && c.Address != myClub && Men(x)
                                                               && x.DisplayName.Contains(q, StringComparison.CurrentCultureIgnoreCase))
                    .GroupBy(x => x.Id).Select(g => g.First()).OrderByDescending(x => x.CurrentAbility).Take(40).ToList();
                otherList.ItemsSource = others.Select(x => (Control)PlayerRow(x, true)).ToList();
            }
            PlayerRecord? Other() => otherList.SelectedIndex >= 0 && otherList.SelectedIndex < others.Count ? others[otherList.SelectedIndex] : null;

            otherSearch.TextChanged += (_, _) => FillOthers();
            otherList.SelectionChanged += (_, _) =>
            {
                if (Other() is not { } o) return;
                otherAttributes.Content = SaleAttributes(session.Players.Reload(o.Address) is { } now && now.Id == o.Id ? now : o);
                var (theirValue, theirSource) = SaleValue(o, allPlayers);
                if (ourValue is not { } a || theirValue is not { } b) { summary.Text = "İki oyuncudan birinin değeri bilinmiyor; bu takas yapılamaz."; summary.Foreground = DevAmber; return; }
                long diff = a - b;
                string money = diff == 0 ? "Değerler eşit, para el değiştirmez."
                    : diff > 0 ? $"Fark {SaleMoney(diff)} kasana girer." : $"Fark {SaleMoney(-diff)} kasandan çıkar.";
                string budget = diff < 0 && OurBudget() is { } bud && bud < -diff ? $" Transfer bütçen ({SaleMoney(bud)}) farkı karşılamıyor." : "";
                summary.Text = $"{p.DisplayName} → {o.Club?.Name} ({SaleMoney(a)}), {o.DisplayName} → senin kulübün ({SaleMoney(b)}; {theirSource}). {money}{budget}";
                summary.Foreground = budget.Length > 0 ? DevAmber : UiKit.TextPrimary;
            };

            var confirm = FocusButton("Takası onayla", () =>
            {
                if (clubs is null) { FocusSay("Kulüpler yükleniyor, biraz bekle."); return; }
                if (Other() is not { } o) { FocusSay("Önce takas edeceğin oyuncuyu seç."); return; }
                var (a, _) = SaleValue(p, allPlayers);
                var (b, _) = SaleValue(o, allPlayers);
                if (a is not { } ourFee || b is not { } theirFee) { FocusSay("İki oyuncudan birinin değeri bilinmiyor."); return; }
                if (ourFee > int.MaxValue || theirFee > int.MaxValue) { FocusSay("Değer çok yüksek."); return; }
                var mine = clubs.FirstOrDefault(c => c.Address == myClub);
                ulong theirClub = o.Club?.Address ?? 0;
                var theirs = clubs.FirstOrDefault(c => c.Address == theirClub);
                if (mine is null || theirs is null) { FocusSay("Kulüplerden biri listede yok, Load Game yap."); return; }
                var freshOurs = session.Players.Reload(p.Address);
                var freshTheirs = session.Players.Reload(o.Address);
                if (freshOurs is null || freshOurs.Id != p.Id || freshTheirs is null || freshTheirs.Id != o.Id) { FocusSay("Oyuncular yeniden okunamadı, Load Game yap."); return; }
                try
                {
                    backend.Edits.Execute("Player", $"{p.DisplayName} ↔ {o.DisplayName}", "Swap", () =>
                    {
                        session.ApplyTransfer(session.Transfers.Plan(freshTheirs, clubs, mine, (int)theirFee), 0);
                        try
                        {
                            var players = session.Players.LoadAll();
                            var clubsNow = session.LoadClubs(players).ToList();
                            if (clubsNow.All(c => c.Address != theirs.Address)) clubsNow.Add(theirs);
                            var oursNow = session.Players.Reload(p.Address) ?? throw new InvalidOperationException($"{p.DisplayName} yeniden okunamadı");
                            session.ApplyTransfer(session.Transfers.Plan(oursNow, clubsNow, clubsNow.First(c => c.Address == theirs.Address), (int)ourFee), 0);
                        }
                        catch (Exception failure)
                        {
                            // The other player has already joined us: send him back for the same fee, so a failed swap is never half done.
                            try
                            {
                                var clubsBack = session.LoadClubs(session.Players.LoadAll()).ToList();
                                if (clubsBack.All(c => c.Address != theirs.Address)) clubsBack.Add(theirs);
                                var theirsNow = session.Players.Reload(o.Address) ?? throw new InvalidOperationException($"{o.DisplayName} yeniden okunamadı");
                                session.ApplyTransfer(session.Transfers.Plan(theirsNow, clubsBack, clubsBack.First(c => c.Address == theirs.Address), (int)theirFee), 0);
                            }
                            catch (Exception undo)
                            {
                                throw new InvalidOperationException($"takasın ikinci yarısı olmadı ({UserMessage.For(failure)}) ve {o.DisplayName} geri gönderilemedi ({UserMessage.For(undo)}); şu an senin kulübünde, Geri Al ile geri alabilirsin", failure);
                            }
                            throw new InvalidOperationException($"takasın ikinci yarısı olmadı ({UserMessage.For(failure)}); {o.DisplayName} geri gönderildi", failure);
                        }
                    });
                }
                catch (Exception ex) { FocusSay($"Takas yapılamadı: {UserMessage.For(ex)}"); return; }
                clubCache = null;
                FocusSay($"{p.DisplayName} ↔ {o.DisplayName} takası yapıldı. Continue in FM to see updates.");
                detail.Children.Clear();
                detail.Children.Add(DevText($"Takas yapıldı: {p.DisplayName} → {theirs.DisplayName} ({SaleMoney(ourFee)}), {o.DisplayName} → senin kulübün ({SaleMoney(theirFee)}).", 16, DevGreen, true));
                detail.Children.Add(DevText("Kasa ve kadrolar oyunda Devam'a basınca güncellenir.", 12.5, UiKit.TextMuted));
                FillList();
            });
            confirm.Classes.Add("accent");

            detail.Children.Add(DevText("Kiminle takas?", 14, DevPurple, true));
            detail.Children.Add(otherSearch);
            detail.Children.Add(otherList);
            detail.Children.Add(summary);
            detail.Children.Add(otherAttributes);
            detail.Children.Add(confirm);
            detail.Children.Add(DevText("Takas iki transfer olarak yazılır: senin oyuncun güncel değerine satılır, karşı oyuncu güncel değerine alınır; aradaki fark kasana girer ya da çıkar. Kiralıktaki oyuncular takas edilemez.", 11.5, UiKit.TextMuted));
        }

        /// <summary>Genç / regen transferi: başka kulübün oyuncusu güncel değerine bizim kulübe geçer. Oyunun 18 yaş altı yurt dışı
        /// transfer engeli editörün doğrudan transferinde yoktur.</summary>
        void ShowYoung(PlayerRecord p)
        {
            selected = p;
            detail.Children.Clear();
            detail.Children.Add(DevText(p.DisplayName, 24, UiKit.TextPrimary, true));
            detail.Children.Add(DevText($"{p.Club?.Name ?? "?"} · {AgeOf(p)?.ToString() ?? "?"} yaş · {p.PositionSummary} · CA {p.CurrentAbility} / PA {p.PotentialAbility}", 13, UiKit.TextMuted));
            var (value, source) = SaleValue(p, allPlayers);
            detail.Children.Add(DevText(value is { } v ? $"Güncel değeri: {SaleMoney(v)}" : "Güncel değeri: bilinmiyor", 18, DevGreen, true));
            detail.Children.Add(DevText(source, 12, UiKit.TextMuted));
            detail.Children.Add(SaleAttributes(session.Players.Reload(p.Address) is { } now && now.Id == p.Id ? now : p));
            var fee = new NumericUpDown
            {
                Minimum = 0, Maximum = 2_000_000_000, Value = value ?? 0, Increment = 100_000, FormatString = "N0",
                ShowButtonSpinner = false, Width = 180, HorizontalContentAlignment = HorizontalAlignment.Right,
            };
            var note = DevText("", 12.5, UiKit.TextMuted);
            note.TextWrapping = TextWrapping.Wrap;
            void UpdateNote()
            {
                long f = (long)(fee.Value ?? 0);
                string dev = value is { } v2 && v2 > 0 && Math.Abs(f - v2) * 200 >= v2 ? $"Bedel güncel değerin %{Math.Abs((f - v2) * 100.0 / v2):0} {(f > v2 ? "üstünde" : "altında")}. " : "";
                string budget = OurBudget() is { } bud ? (bud >= f ? $"Transfer bütçen {SaleMoney(bud)}." : $"Transfer bütçen ({SaleMoney(bud)}) bedeli karşılamıyor.") : "";
                note.Text = dev + budget;
                note.Foreground = OurBudget() is { } b2 && b2 < f ? DevAmber : UiKit.TextMuted;
            }
            fee.ValueChanged += (_, _) => UpdateNote();
            var resetFee = FocusButton("Güncel değere dön", () => { if (value is { } v3) fee.Value = v3; });
            var buy = FocusButton("Kulübüme transfer et", () =>
            {
                if (clubs is null) { FocusSay("Kulüpler yükleniyor, biraz bekle."); return; }
                long f = (long)(fee.Value ?? 0);
                if (f > int.MaxValue) { FocusSay("Bedel çok yüksek."); return; }
                var mine = clubs.FirstOrDefault(c => c.Address == myClub);
                if (mine is null) { FocusSay("Kulübün listede yok, Load Game yap."); return; }
                var fresh = session.Players.Reload(p.Address);
                if (fresh is null || fresh.Id != p.Id) { FocusSay("Oyuncu yeniden okunamadı, Load Game yap."); return; }
                string from = p.Club?.Name ?? "?";
                try
                {
                    var plan = session.Transfers.Plan(fresh, clubs, mine, (int)f);
                    backend.Edits.Execute("Player", fresh.DisplayName, "Young transfer", () => session.ApplyTransfer(plan, 0));
                }
                catch (Exception ex) { FocusSay($"Transfer yapılamadı: {UserMessage.For(ex)}"); return; }
                clubCache = null;
                FocusSay($"{p.DisplayName} {from} kulübünden {SaleMoney(f)} karşılığında alındı. Continue in FM to see updates.");
                detail.Children.Clear();
                detail.Children.Add(DevText($"{p.DisplayName} alındı: {from} → senin kulübün, {SaleMoney(f)}.", 16, DevGreen, true));
                detail.Children.Add(DevText("Kasa ve kadrolar oyunda Devam'a basınca güncellenir. Sözleşmesi eski kulübündeki haliyle gelir; editördeki oyuncu sayfasından bakabilirsin.", 12.5, UiKit.TextMuted));
                FillList();
            });
            buy.Classes.Add("accent");
            detail.Children.Add(FocusRow(FocusLabel("Bedel"), fee, resetFee));
            detail.Children.Add(note);
            detail.Children.Add(buy);
            detail.Children.Add(DevText("Oyun 18 yaşından küçük oyuncuların yurt dışına transferine normalde izin vermez; editör oyuncuyu doğrudan kulübüne geçirir. Bedel kasandan düşer, satan kulübe eklenir. Kadro kaydı ve çalışma izni kuralları oyunda yine işleyebilir; önce yedek save'de dene.", 11.5, UiKit.TextMuted));
            UpdateNote();
        }

        void ShowPlayer(PlayerRecord p)
        {
            if (Mode() == 1) { ShowSwap(p); return; }
            if (Mode() == 2) { ShowYoung(p); return; }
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
        modeBox.SelectionChanged += (_, _) =>
        {
            ageBox.IsVisible = Mode() == 2;
            originBox.IsVisible = Mode() == 2;
            selected = null;
            detail.Children.Clear();
            detail.Children.Add(DevText(Mode() switch { 1 => "Soldan takas etmek istediğin oyuncunu seç.", 2 => "Soldan almak istediğin genç oyuncuyu seç.", _ => "Soldan satmak istediğin oyuncuyu seç." }, 14, UiKit.TextMuted));
            FillList();
        };
        ageBox.SelectionChanged += (_, _) => { if (Mode() == 2) FillList(); };
        originBox.SelectionChanged += (_, _) =>
        {
            if (Mode() != 2) return;
            FillList();
            if (originBox.SelectedIndex == 1 && firstRegenId is null) FocusSay("Bu kariyerde oyunun ürettiği oyuncu bulunamadı.");
        };

        var leftPanel = new DockPanel { Margin = new Thickness(12), LastChildFill = true };
        var top = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(DevText("SATIŞ MERKEZİ", 15, DevPurple, true));
        top.Children.Add(modeBox);
        top.Children.Add(ageBox);
        top.Children.Add(originBox);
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
