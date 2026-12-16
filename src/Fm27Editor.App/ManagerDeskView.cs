using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>
/// Menajer Masası: günlük brifing, kadro derinlik haritası, transfer hedefi bulucu, kiralıktakilerin takibi ve altyapı radarı.
/// Hepsi editörün zaten okuduğu verilerden (oyuncu, sakatlık, kondisyon, sözleşme, kiralık, kariyer planı) hesaplanır.
/// </summary>
public sealed partial class MainWindow
{
    AppPage? managerDesk;
    TabControl? deskTabs;

    static readonly PlayerPosition[] DeskPositions = [GK, DL, DC, DR, WBL, WBR, DM, ML, MC, MR, AML, AMC, AMR, ST];

    /// <summary>Contracted to one team but playing for another.</summary>
    /// <summary>Set by the editor window: whether the game holds an active loan for the player. Without it the team check alone decides.</summary>
    static Func<PlayerRecord, bool>? loanCheck;

    /// <summary>Contracted to one team, playing for another, and the game holds a loan contract for it (a youth or reserve
    /// team of the same club is not a loan).</summary>
    static bool OnLoan(PlayerRecord p) =>
        p.PlayingTeamAddress is { } playing and not 0 && p.ContractTeamAddress is { } contract and not 0 && playing != contract
        && (loanCheck?.Invoke(p) ?? true);

    sealed record DepthSlot(PlayerPosition Slot, int Count, List<SquadPlayer> Options, List<string> Warnings);

    static Formation DeskFormation(string name) => Formations.FirstOrDefault(f => f.Name == name) ?? Formations[0];

    /// <summary>For each position of the formation: the best options in order and what is wrong with the cover.</summary>
    static List<DepthSlot> DepthChart(List<SquadPlayer> squad, Formation formation, DateOnly today)
    {
        var home = squad.Where(x => !OnLoan(x.Player)).ToList();
        var result = new List<DepthSlot>();
        foreach (var group in formation.Slots.GroupBy(s => s))
        {
            var slot = group.Key;
            int count = group.Count();
            bool keeper = slot == GK;
            var options = home.Where(x => (BestPosition(x.Player) == GK) == keeper && Familiarity(x.Player, slot) >= 10)
                .OrderByDescending(x => SlotScore(x.Player, slot)).Take(count + 2).ToList();
            var natural = home.Where(x => x.Injury is null && (BestPosition(x.Player) == GK) == keeper && Familiarity(x.Player, slot) >= 15)
                .OrderByDescending(x => SlotScore(x.Player, slot)).ToList();
            var warnings = new List<string>();
            if (natural.Count < count) warnings.Add($"Eksik: bu mevkide oynayabilen sağlam {natural.Count} oyuncu var, {count} gerekiyor.");
            else if (natural.Count == count) warnings.Add("Yedek yok: biri sakatlanırsa ya da cezalı olursa mevkisi dışında biri oynar.");
            else
            {
                int gap = natural[count - 1].Player.CurrentAbility - natural[count].Player.CurrentAbility;
                if (gap >= 25) warnings.Add($"Yedek zayıf: ilk tercihle yedeği arasında {gap} CA fark var.");
            }
            var starters = natural.Take(count).ToList();
            if (starters.Count > 0 && starters.All(x => x.Player.AgeOn(today) >= 31) && !natural.Skip(count).Any(x => x.Player.AgeOn(today) <= 24))
                warnings.Add("Yaşlanıyor: ilk tercih 31 yaş ve üstü, arkasından gelen genç yok.");
            result.Add(new DepthSlot(slot, count, options, warnings));
        }
        return result;
    }

    static double DeskRoleScore(PlayerRecord p, PlayerPosition position, PhaseRole? role)
    {
        if (role is not null) return RoleScoreOf(new RoleChoice(role, position, ""), p, null);
        return Catalog()?.At(position, PossessionPhase.InPossession).Select(r => RoleScoreOf(new RoleChoice(r, position, ""), p, null)).DefaultIfEmpty(0).Max() ?? 0;
    }

    /// <summary>After Load Game: the briefing, fresh for the new save, when the setting asks for it.</summary>
    void DeskAfterLoad()
    {
        if (!Store().Settings.BriefingOnLoad) return;
        Dispatcher.UIThread.Post(() =>
        {
            managerDesk?.Close();
            try { ShowManagerDesk(); }
            catch (Exception ex) { FocusSay($"Menajer Masası: {UserMessage.For(ex)}"); }
        }, DispatcherPriority.Background);
    }

    void ShowManagerDesk(int tab = 0)
    {
        if (backend.Data is not { } data) { FocusSay("Önce Load Game ile kariyeri yükle."); return; }
        if (MyClubAddress() is not { } myClub) { FocusSay("Menajerinin kulübü bulunamadı."); return; }
        if (managerDesk is not null && deskTabs is not null) { deskTabs.SelectedIndex = tab; managerDesk.Activate(); return; }

        var session = backend.Session;
        var store = Store();
        var settings = store.Settings;
        var today = session.ReadGameDate() ?? DateOnly.FromDateTime(DateTime.Today);
        string clubName = data.Players.FirstOrDefault(p => p.Club?.Address == myClub)?.ClubName ?? "Kulüp";
        _ = Catalog();

        List<SquadPlayer> squad = [];
        List<DepthSlot> chart = [];
        var briefing = new StackPanel { Spacing = 10, Margin = new Thickness(14) };
        var depth = new StackPanel { Spacing = 10, Margin = new Thickness(14) };
        var loans = new StackPanel { Spacing = 10, Margin = new Thickness(14) };
        var radar = new StackPanel { Spacing = 10, Margin = new Thickness(14) };
        var finder = new StackPanel { Spacing = 10, Margin = new Thickness(14) };
        var tabs = new TabControl { Margin = new Thickness(8, 4) };
        Action<PlayerPosition> searchFor = _ => { };

        string Age(PlayerRecord p) => p.AgeOn(today)?.ToString(CultureInfo.InvariantCulture) ?? "?";
        string Fmt(DateOnly d) => DateSetting.Format(d);

        // A table row: fixed columns, text cells and optional controls.
        static Grid Row(string columns, params Control[] cells)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(columns), MinHeight = 26, Margin = new Thickness(0, 1) };
            for (int i = 0; i < cells.Length; i++) { Grid.SetColumn(cells[i], i); grid.Children.Add(cells[i]); }
            return grid;
        }
        static TextBlock Cell(string text, IBrush? color = null, bool bold = false)
        {
            var block = DevText(text, 12.5, color, bold);
            block.TextWrapping = TextWrapping.NoWrap;
            block.TextTrimming = TextTrimming.CharacterEllipsis;
            block.Margin = new Thickness(0, 0, 8, 0);
            return block;
        }
        static Control Head(string columns, params string[] titles) => Row(columns, titles.Select(t => (Control)Cell(t, DevPurple, true)).ToArray());

        Control Lines(IReadOnlyList<(string Text, IBrush? Color)> lines, string empty)
        {
            var body = new StackPanel { Spacing = 4 };
            if (lines.Count == 0) body.Children.Add(DevText(empty, 12.5, DevGreen));
            foreach (var (text, color) in lines) body.Children.Add(DevText("• " + text, 12.5, color ?? UiKit.TextPrimary));
            return body;
        }

        // ---------- Brifing ----------
        void FillBriefing()
        {
            briefing.Children.Clear();
            var home = squad.Where(x => !OnLoan(x.Player)).ToList();
            var loaned = squad.Where(x => OnLoan(x.Player)).ToList();
            var core = home.OrderByDescending(x => x.Player.CurrentAbility).Take(22).ToList();

            var injured = home.Where(x => x.Injury is not null).Select(x => ($"{x.Player.DisplayName} ({PositionTr(BestPosition(x.Player))}): {x.Injury}", (IBrush?)UiKit.Brush("#EF4444"))).ToList();

            var fitness = new List<(string, IBrush?)>();
            foreach (var x in core.Where(x => x.Injury is null))
            {
                var notes = new List<string>();
                if (x.Condition is < TiredCondition) notes.Add($"kondisyon %{x.Condition}");
                if (x.Jaded is >= JadedLimit) notes.Add("yıpranmış, dinlenmeli");
                if (x.Sharpness is < LowSharpness) notes.Add($"maç formu %{x.Sharpness}");
                if (x.Morale is < LowMorale) notes.Add($"moral düşük ({x.Morale}/20)");
                if (notes.Count > 0) fitness.Add(($"{x.Player.DisplayName}: {string.Join(", ", notes)}", DevAmber));
            }

            var cover = chart.SelectMany(c => c.Warnings.Select(w => ($"{PositionTr(c.Slot)}: {w}", (IBrush?)DevAmber))).ToList();

            var plans = new List<(string, IBrush?)>();
            int running = 0;
            foreach (var x in squad)
            {
                if (x.Player.Id is not { } id || !store.Plans.TryGetValue(id, out var plan) || plan.Steps.Count == 0) continue;
                if (focusRunning.ContainsKey(id)) running++;
                if (FocusWarning(x.Player, plan) is { } warning) plans.Add(($"{x.Player.DisplayName}: {warning} ({plan.Done}/{plan.Steps.Count})", DevAmber));
            }

            var contracts = home.Where(x => x.Player.Contract?.Expires is { } e && e.DayNumber - today.DayNumber <= 365)
                .OrderBy(x => x.Player.Contract!.Expires)
                .Select(x =>
                {
                    var e = x.Player.Contract!.Expires!.Value;
                    int months = Math.Max(0, (e.DayNumber - today.DayNumber) / 30);
                    return ($"{x.Player.DisplayName} ({Age(x.Player)} yaş, CA {x.Player.CurrentAbility}): {Fmt(e)} bitiyor, ~{months} ay",
                        (IBrush?)(months <= 6 ? UiKit.Brush("#EF4444") : DevAmber));
                }).ToList();

            var loanLines = new List<(string, IBrush?)>();
            foreach (var x in loaned)
            {
                if (x.Sharpness is < 60) loanLines.Add(($"{x.Player.DisplayName}: maç formu %{x.Sharpness}, az oynuyor olabilir", DevAmber));
                try
                {
                    if (session.ReadLoan(x.Player)?.Terms.Expires is { } end && end.DayNumber - today.DayNumber is >= 0 and <= 30)
                        loanLines.Add(($"{x.Player.DisplayName}: kiralık {Fmt(end)} tarihinde bitiyor", UiKit.TextPrimary));
                }
                catch (Exception) { }
            }

            var keep = chart.SelectMany(c => c.Options.Take(c.Count + 1)).Select(x => x.Player.Id).ToHashSet();
            var sell = home.Where(x => x.Injury is null && !keep.Contains(x.Player.Id) && x.Player.AgeOn(today) >= 24
                                       && x.Player.CurrentAbility >= x.Player.PotentialAbility - 5)
                .OrderByDescending(x => x.Player.AgeOn(today)).Take(8)
                .Select(x => ($"{x.Player.DisplayName} ({Age(x.Player)} yaş, CA {x.Player.CurrentAbility}/{x.Player.PotentialAbility}, {PositionTr(BestPosition(x.Player))})", (IBrush?)null)).ToList();

            var gems = squad.Where(x => x.Player.AgeOn(today) <= settings.RadarMaxAge && x.Player.PotentialAbility >= settings.RadarMinPa
                                        && !(x.Player.Id is { } id && store.Plans.TryGetValue(id, out var pl) && pl.Steps.Count > 0))
                .OrderByDescending(x => x.Player.PotentialAbility)
                .Select(x => ($"{x.Player.DisplayName} ({Age(x.Player)} yaş, PA {x.Player.PotentialAbility}): kariyer planı yok", (IBrush?)DevAmber)).ToList();

            briefing.Children.Add(DevText($"{clubName} · {Fmt(today)}", 20, UiKit.TextPrimary, true));
            briefing.Children.Add(DevText($"{home.Count} oyuncu kadroda, {loaned.Count} kiralıkta · {injured.Count} sakat · {running} oyuncunun planı çalışıyor · diziliş {DeskFormation(settings.DeskFormation).Name}", 12.5, UiKit.TextMuted));
            var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*") };
            var left = new StackPanel { Spacing = 10 };
            var right = new StackPanel { Spacing = 10 };
            Grid.SetColumn(right, 2);
            columns.Children.Add(left); columns.Children.Add(right);
            left.Children.Add(DevCard("SAKATLAR", Lines(injured, "Sakat oyuncu yok.")));
            left.Children.Add(DevCard("KONDİSYON, FORM VE MORAL", Lines(fitness, "İlk 22'de yorgun ya da morali düşük oyuncu yok.")));
            left.Children.Add(DevCard("KADRO DERİNLİĞİ", Lines(cover, "Her mevkide yedek var.")));
            left.Children.Add(DevCard("KARİYER PLANLARI", Lines(plans, "Planlarda takılan oyuncu yok.")));
            right.Children.Add(DevCard("SÖZLEŞMESİ BİTENLER (1 YIL İÇİNDE)", Lines(contracts, "1 yıl içinde sözleşmesi biten yok.")));
            right.Children.Add(DevCard("KİRALIKTAKİLER", Lines(loanLines, loaned.Count == 0 ? "Kiralıkta oyuncu yok." : "Kiralıktakilerde sorun görünmüyor.")));
            right.Children.Add(DevCard("SATIŞ ADAYLARI", Lines(sell, "Kadroda fazla oyuncu görünmüyor.")));
            right.Children.Add(DevCard("ALTYAPI", Lines(gems, "Planı olmayan yetenekli genç yok.")));
            briefing.Children.Add(columns);
            briefing.Children.Add(DevText("Satış adayı: dizilişinde ilk iki tercihe giremeyen, 24 yaş ve üstü, gelişimini büyük ölçüde tamamlamış (CA, PA'ya 5 puandan yakın) oyuncu. Maç formu düşüklüğü az oynadığını gösterebilir; oyunun kendi kararını garanti etmez.", 11.5, UiKit.TextMuted));
        }

        // ---------- Kadro derinliği ----------
        var formationBox = new ComboBox { ItemsSource = Formations, SelectedItem = DeskFormation(settings.DeskFormation), Width = 120 };
        void FillDepth()
        {
            depth.Children.Clear();
            depth.Children.Add(FocusRow(FocusLabel("Diziliş"), formationBox,
                DevText("Senin dizilişindeki her mevki için en uygun oyuncular sırasıyla. CA ve mevki yatkınlığına göre sıralanır.", 12, UiKit.TextMuted)));
            const string cols = "150,*,*,*,*,Auto";
            depth.Children.Add(Head(cols, "Mevki", "1. tercih", "2. tercih", "3. tercih", "4. tercih", ""));
            foreach (var slot in chart)
            {
                var cells = new List<Control> { Cell(PositionTr(slot.Slot) + (slot.Count > 1 ? $" ×{slot.Count}" : ""), UiKit.TextPrimary, true) };
                for (int i = 0; i < 4; i++)
                {
                    if (i >= slot.Options.Count) { cells.Add(Cell("-", UiKit.TextMuted)); continue; }
                    var x = slot.Options[i];
                    var p = x.Player;
                    var box = new StackPanel { Spacing = 0, Margin = new Thickness(0, 0, 8, 0) };
                    var name = Cell(p.DisplayName, x.Injury is not null ? UiKit.Brush("#EF4444") : i < slot.Count ? UiKit.TextPrimary : UiKit.TextSecondary, i < slot.Count);
                    box.Children.Add(name);
                    box.Children.Add(Cell($"{Age(p)} yaş · CA {p.CurrentAbility} · {BestRoleName(p, slot.Slot)}" + (x.Injury is not null ? " · sakat" : x.Tired ? " · yorgun" : ""), UiKit.TextMuted));
                    ToolTip.SetTip(box, $"{p.DisplayName}: {PositionTr(slot.Slot)} yatkınlığı {Familiarity(p, slot.Slot)}/20");
                    cells.Add(box);
                }
                var find = FocusButton("Transfer ara", () => searchFor(slot.Slot));
                cells.Add(find);
                var row = Row(cols, cells.ToArray());
                var holder = new StackPanel { Spacing = 2 };
                holder.Children.Add(row);
                foreach (var w in slot.Warnings) holder.Children.Add(DevText("   " + w, 12, DevAmber));
                depth.Children.Add(new Border { BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 4), Child = holder });
            }
        }

        // ---------- Transfer hedefi ----------
        var posBox = new ComboBox { ItemsSource = DeskPositions.Select(PositionTr).ToList(), SelectedIndex = 2, Width = 170 };
        var roleBox = new ComboBox { Width = 230 };
        List<PhaseRole?> roles = [];
        var minAge = new NumericUpDown { Minimum = 15, Maximum = 45, Value = 17, Increment = 1, FormatString = "0", Width = 70, ShowButtonSpinner = false };
        var maxAge = new NumericUpDown { Minimum = 15, Maximum = 45, Value = 27, Increment = 1, FormatString = "0", Width = 70, ShowButtonSpinner = false };
        long? budget = null;
        try { budget = session.ClubFields.Read(myClub, ClubField.TransferBudgetRemaining); } catch (Exception) { }
        var maxValue = new NumericUpDown
        {
            Minimum = 0, Maximum = 2_000_000_000, Value = budget is > 0 ? budget : 20_000_000, Increment = 1_000_000, FormatString = "N0", Width = 150, ShowButtonSpinner = false,
        };
        ToolTip.SetTip(maxValue, budget is { } bud ? $"Kalan transfer bütçen: {SaleMoney(bud)}" : "Transfer bütçesi okunamadı");
        var freeOnly = new CheckBox { Content = "Sadece serbest ve sözleşmesi 1 yıldan az kalanlar", IsChecked = false };
        var results = new StackPanel { Spacing = 0 };
        var finderStatus = DevText("", 12.5, UiKit.TextSecondary, true);

        void FillRoles()
        {
            var position = DeskPositions[Math.Max(0, posBox.SelectedIndex)];
            roles = [null, .. (Catalog()?.At(position, PossessionPhase.InPossession) ?? Array.Empty<PhaseRole>())];
            roleBox.ItemsSource = roles.Select(r => r is null ? "En uygun rolü" : RoleNameTr(r.Id)).ToList();
            roleBox.SelectedIndex = 0;
        }
        posBox.SelectionChanged += (_, _) => FillRoles();
        FillRoles();

        async Task Search()
        {
            var position = DeskPositions[Math.Max(0, posBox.SelectedIndex)];
            var role = roleBox.SelectedIndex > 0 && roleBox.SelectedIndex < roles.Count ? roles[roleBox.SelectedIndex] : null;
            int lo = (int)(minAge.Value ?? 15), hi = (int)(maxAge.Value ?? 45);
            long limit = (long)(maxValue.Value ?? 0);
            bool cheap = freeOnly.IsChecked == true;
            bool keeper = position == GK;
            var gender = squad.FirstOrDefault()?.Player.Gender;
            var all = data.Players;
            var mine = squad.Where(x => !OnLoan(x.Player) && Familiarity(x.Player, position) >= 15).ToList();
            finderStatus.Text = "Aranıyor…";
            results.Children.Clear();
            var found = await Task.Run(() =>
            {
                double myBest = mine.Select(x => DeskRoleScore(x.Player, position, role)).DefaultIfEmpty(0).Max();
                var pool = all.Where(x => x.Id is not null && x.Club?.Address != myClub && (BestPosition(x) == GK) == keeper && Familiarity(x, position) >= 15)
                    .GroupBy(x => x.Id).Select(g => g.First())
                    .Where(x => x.AgeOn(today) is { } a && a >= lo && a <= hi)
                    .Where(x => gender is null || x.Gender == gender)
                    .Where(x => x.DisplayAskingPrice is not { } v || v <= limit)
                    .Where(x => !cheap || x.Club is null || x.Contract?.Expires is { } e && e.DayNumber - today.DayNumber <= 365)
                    .Select(x => (Player: x, Score: DeskRoleScore(x, position, role)))
                    .OrderByDescending(x => x.Score).Take(150).ToList();
                var rows = new List<(PlayerRecord Player, double Score, long? Value)>();
                foreach (var (player, score) in pool)
                {
                    var (value, _) = SaleValue(player, all);
                    if (value is { } known && known > limit) continue;
                    rows.Add((player, score, value));
                    if (rows.Count >= 40) break;
                }
                return (Rows: rows, MyBest: myBest);
            });
            const string cols = "210,45,190,85,95,95,*";
            results.Children.Add(Head(cols, "Oyuncu", "Yaş", "Kulüp", "CA / PA", "Rol puanı", "Senden", "Değer · sözleşme"));
            foreach (var (p, score, value) in found.Rows)
            {
                double diff = score - found.MyBest;
                string contract = p.Club is null ? "serbest" : p.Contract?.Expires is { } e ? $"bitiş {Fmt(e)}" : "";
                results.Children.Add(Row(cols,
                    Cell(p.DisplayName, UiKit.TextPrimary, true), Cell(Age(p)), Cell(p.Club is null ? "Serbest" : p.ClubName),
                    Cell($"{p.CurrentAbility} / {p.PotentialAbility}"), Cell($"{score:0.0}", DevPurple, true),
                    Cell(diff >= 0 ? $"+{diff:0.0}" : $"{diff:0.0}", diff > 0 ? DevGreen : UiKit.TextMuted, true),
                    Cell($"{(value is { } v ? SaleMoney(v) : "?")} · {contract}")));
            }
            string roleName = role is null ? "en uygun rolü" : RoleNameTr(role.Id);
            finderStatus.Text = found.Rows.Count == 0
                ? "Bu şartlara uyan oyuncu yok; yaş ya da değer sınırını genişlet."
                : $"{PositionTr(position)} · {roleName}: {found.Rows.Count} oyuncu. Senin en iyin bu rolde {found.MyBest:0.0}. Değer oyunun kendi değeri (yoksa benzer oyuncuların ortası).";
        }

        var searchButton = FocusButtonAsync("Ara", Search);
        searchButton.Classes.Add("accent");
        finder.Children.Add(DevText("TRANSFER HEDEFİ", 15, DevPurple, true));
        finder.Children.Add(FocusRow(FocusLabel("Mevki"), posBox, FocusLabel("Rol"), roleBox));
        finder.Children.Add(FocusRow(FocusLabel("Yaş"), minAge, FocusLabel("-"), maxAge, FocusLabel("En fazla değer"), maxValue, searchButton));
        finder.Children.Add(freeOnly);
        finder.Children.Add(finderStatus);
        finder.Children.Add(results);
        searchFor = position =>
        {
            posBox.SelectedIndex = Array.IndexOf(DeskPositions, position);
            tabs.SelectedIndex = 2;
            _ = Search();
        };

        // ---------- Kiralıktakiler ----------
        void FillLoans()
        {
            loans.Children.Clear();
            var loaned = squad.Where(x => OnLoan(x.Player)).ToList();
            loans.Children.Add(DevText("KİRALIKTAKİLER", 15, DevPurple, true));
            if (loaned.Count == 0) { loans.Children.Add(DevText("Kiralıkta oyuncun yok.", 13, UiKit.TextMuted)); return; }
            const string cols = "200,45,190,130,90,110,*,Auto";
            loans.Children.Add(Head(cols, "Oyuncu", "Yaş", "Kulüp", "CA (başlangıç → şimdi)", "Maç formu", "Kiralık bitişi", "Durum", ""));
            bool savedBaseline = false;
            foreach (var x in loaned)
            {
                var p = x.Player;
                if (p.Id is not { } id) continue;
                if (!store.Baselines.ContainsKey(id)) { store.Baselines[id] = $"{Today(today)}|{p.CurrentAbility}|{p.PotentialAbility}"; savedBaseline = true; }
                var parts = store.Baselines[id].Split('|');
                int startCa = parts.Length > 1 && int.TryParse(parts[1], out int c) ? c : p.CurrentAbility;
                int gain = p.CurrentAbility - startCa;
                string club = data.Players.FirstOrDefault(y => y.PlayingTeamAddress == p.PlayingTeamAddress && !OnLoan(y) && y.Club is not null)?.ClubName ?? "?";
                DateOnly? end = null;
                try { end = session.ReadLoan(p)?.Terms.Expires; } catch (Exception) { }
                var notes = new List<string>();
                if (x.Injury is not null) notes.Add("sakat");
                if (x.Sharpness is < 60) notes.Add("az oynuyor olabilir");
                if (gain <= 0 && DateOnly.TryParseExact(parts[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var since) && today.DayNumber - since.DayNumber >= 90)
                    notes.Add("3 aydır gelişmiyor");
                if (p.CurrentAbility >= p.PotentialAbility) notes.Add("PA dolu");
                if (store.Plans.TryGetValue(id, out var plan) && plan.Steps.Count > 0) notes.Add($"plan {plan.Done}/{plan.Steps.Count}");
                var recall = FocusButton("Geri çağır", () =>
                {
                    var fresh = session.Players.Reload(p.Address);
                    if (fresh is null || fresh.Id != id) { FocusSay("Oyuncu yeniden okunamadı, Load Game yap."); return; }
                    try { backend.Edits.Execute("Player", fresh.DisplayName, "Loan recall", () => session.ApplyLoanRecall(session.PlanLoanRecall(fresh))); }
                    catch (Exception ex) { FocusSay($"Geri çağırılamadı: {UserMessage.For(ex)}"); return; }
                    FocusSay($"{fresh.DisplayName} kiralıktan geri çağırıldı. Continue in FM to see updates.");
                    Refresh();
                });
                ToolTip.SetTip(recall, "Oyuncuyu kulübüne geri getirir. Önce kaydını yedekle.");
                bool bad = x.Sharpness is < 60 || notes.Contains("3 aydır gelişmiyor");
                loans.Children.Add(Row(cols,
                    Cell(p.DisplayName, UiKit.TextPrimary, true), Cell(Age(p)), Cell(club),
                    Cell($"{startCa} → {p.CurrentAbility} ({(gain > 0 ? "+" : "")}{gain})", gain > 0 ? DevGreen : UiKit.TextSecondary, true),
                    Cell(x.Sharpness is { } s ? $"%{s}" : "?", x.Sharpness is < 60 ? DevAmber : UiKit.TextSecondary),
                    Cell(end is { } d ? Fmt(d) : "?"), Cell(string.Join(", ", notes), bad ? DevAmber : UiKit.TextMuted), recall));
            }
            if (savedBaseline) SaveFocus();
            loans.Children.Add(DevText("CA başlangıcı: Kadro gelişim panosundaki başlangıç kaydı (yoksa bugün). Maç formu düşükse oyuncu kiralık kulübünde az oynuyor olabilir.", 11.5, UiKit.TextMuted));
        }

        // ---------- Altyapı radarı ----------
        var radarAge = new NumericUpDown { Minimum = 14, Maximum = 25, Value = settings.RadarMaxAge, Increment = 1, FormatString = "0", Width = 70, ShowButtonSpinner = false };
        var radarPa = new NumericUpDown { Minimum = 1, Maximum = 200, Value = settings.RadarMinPa, Increment = 5, FormatString = "0", Width = 70, ShowButtonSpinner = false };
        var seen = store.SeenYouth.ToHashSet();
        void FillRadar()
        {
            radar.Children.Clear();
            radar.Children.Add(DevText("ALTYAPI RADARI", 15, DevPurple, true));
            radar.Children.Add(FocusRow(FocusLabel("Yaş en fazla"), radarAge, FocusLabel("Yetenek: PA en az"), radarPa));
            var youth = squad.Where(x => x.Player.AgeOn(today) <= settings.RadarMaxAge).OrderByDescending(x => x.Player.PotentialAbility).ThenByDescending(x => x.Player.CurrentAbility).ToList();
            if (youth.Count == 0) { radar.Children.Add(DevText("Bu yaşta oyuncun yok.", 13, UiKit.TextMuted)); return; }
            const string cols = "60,200,45,90,240,90,*,Auto,Auto";
            radar.Children.Add(Head(cols, "", "Oyuncu", "Yaş", "CA / PA", "En iyi rolü", "Plan", "Durum", "", ""));
            foreach (var x in youth)
            {
                var p = x.Player;
                if (p.Id is not { } id) continue;
                bool talent = p.PotentialAbility >= settings.RadarMinPa;
                bool isNew = !seen.Contains(id);
                var plan = store.Plans.GetValueOrDefault(id);
                bool hasPlan = plan is { Steps.Count: > 0 };
                var (roleName, roleScore) = BestRoleOf(p, null);
                string state = OnLoan(p) ? "kiralıkta" : x.Injury is not null ? "sakat" : "";
                if (talent && !hasPlan) state = state.Length == 0 ? "plan kurulmalı" : state + ", plan kurulmalı";
                var tag = isNew ? DevPill("YENİ", UiKit.Brush("#2563EB")) : talent ? DevPill("YETENEK", UiKit.Brush("#16A34A")) : (Control)Cell("");
                if (isNew && talent) ToolTip.SetTip(tag, "Yeni gelen yetenekli genç");
                var setup = FocusButtonAsync("Plan kur", async () =>
                {
                    var fresh = session.Players.Reload(p.Address);
                    if (fresh is null || fresh.Id != id) { FocusSay("Oyuncu yeniden okunamadı, Load Game yap."); return; }
                    if (await FocusRolePlanAsync(fresh, settings.AutoYouthSpeed)) FocusSay($"{fresh.DisplayName}: en iyi rolüne göre PA'ya kadar plan kuruldu ve başlatıldı.");
                    else FocusSay($"{fresh.DisplayName}: plan kurulamadı (PA dolu ya da uygun rol yok).");
                    Refresh();
                });
                setup.IsVisible = !hasPlan && p.PotentialAbility > p.CurrentAbility;
                ToolTip.SetTip(setup, "Gelişim Merkezi'ndeki rol hedefiyle aynı: en iyi 'topa sahipken' rolüne göre plan, genç hızıyla başlar.");
                var open = FocusButton("Gelişim Merkezi", () => ShowDevelopmentCenter(id));
                radar.Children.Add(Row(cols,
                    tag, Cell(p.DisplayName, UiKit.TextPrimary, true), Cell(Age(p)),
                    Cell($"{p.CurrentAbility} / {p.PotentialAbility}", talent ? DevGreen : UiKit.TextSecondary, talent),
                    Cell($"{roleName} {roleScore:0.0}"), Cell(hasPlan ? $"{plan!.Done}/{plan.Steps.Count}" + (focusRunning.ContainsKey(id) ? " ▶" : "") : "-"),
                    Cell(state, state.Contains("plan") ? DevAmber : UiKit.TextMuted), setup, open));
            }
            radar.Children.Add(DevText("YENİ: radarda ilk kez görünen genç (pencere kapanınca görüldü sayılır). Genç hızı Kariyer planı ayarlarındaki 'Kulübümdeki gençlere otomatik plan' satırından gelir.", 11.5, UiKit.TextMuted));
        }
        radarAge.ValueChanged += (_, _) => { settings.RadarMaxAge = (int)(radarAge.Value ?? 19); SaveFocus(); FillRadar(); };
        radarPa.ValueChanged += (_, _) => { settings.RadarMinPa = (int)(radarPa.Value ?? 130); SaveFocus(); FillRadar(); FillBriefing(); };

        void Refresh()
        {
            squad = ReadClubPlayers(myClub);
            chart = DepthChart(squad, DeskFormation(settings.DeskFormation), today);
            FillBriefing();
            FillDepth();
            FillLoans();
            FillRadar();
        }
        formationBox.SelectionChanged += (_, _) =>
        {
            if (formationBox.SelectedItem is not Formation f || f.Name == settings.DeskFormation) return;
            settings.DeskFormation = f.Name;
            SaveFocus();
            chart = DepthChart(squad, f, today);
            FillDepth();
            FillBriefing();
        };

        ScrollViewer Scroll(Control c) => new() { Content = c };
        tabs.Items.Add(new TabItem { Header = "Brifing", Content = Scroll(briefing) });
        tabs.Items.Add(new TabItem { Header = "Kadro derinliği", Content = Scroll(depth) });
        tabs.Items.Add(new TabItem { Header = "Transfer hedefi", Content = Scroll(finder) });
        tabs.Items.Add(new TabItem { Header = "Kiralıktakiler", Content = Scroll(loans) });
        tabs.Items.Add(new TabItem { Header = "Altyapı radarı", Content = Scroll(radar) });

        var onLoad = new CheckBox { Content = "Load Game sonrası brifingi aç", IsChecked = settings.BriefingOnLoad };
        onLoad.IsCheckedChanged += (_, _) => { settings.BriefingOnLoad = onLoad.IsChecked == true; SaveFocus(); };
        var refresh = FocusButton("Yenile", Refresh);
        var header = new DockPanel { Margin = new Thickness(14, 10, 14, 0), LastChildFill = false };
        header.Children.Add(DevText("MENAJER MASASI", 16, DevPurple, true));
        var headerRight = FocusRow(onLoad, refresh);
        DockPanel.SetDock(headerRight, Dock.Right);
        header.Children.Add(headerRight);
        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(tabs);

        Refresh();
        tabs.SelectedIndex = tab;
        var window = OpenPage(DeskPage, GlassCard(root, 6));
        managerDesk = window;
        deskTabs = tabs;
        window.Closed += (_, _) =>
        {
            managerDesk = null;
            deskTabs = null;
            foreach (var x in squad.Where(x => x.Player.AgeOn(today) <= settings.RadarMaxAge && x.Player.Id is not null))
                if (!store.SeenYouth.Contains(x.Player.Id!.Value)) store.SeenYouth.Add(x.Player.Id!.Value);
            SaveFocus();
        };
    }
}
