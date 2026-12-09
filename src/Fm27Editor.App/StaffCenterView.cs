using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.App;

/// <summary>
/// Personel Merkezi: kulübün teknik heyetini tek tuşla tazminatsız gönderir (sözleşmeler dünkü tarihle biter, oyun Devam'da
/// bırakır; insan menajer kalır) ve görev başına istenen sayıya kadar işsiz personelin o görevde en iyilerini kulübe alıp
/// görevlerine atar (FreeStaffSigning, oyunun kendi editörünün yaptığı yazımlar). Yalnızca ölçülmüş görevler listelenir.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>Jobs in hiring order (head roles first, so the best people go to them) with their Turkish names and default
    /// counts for the first team and for the U19 team.</summary>
    static readonly (byte Job, string Name, int Default, int YouthDefault)[] StaffCenterJobs =
    [
        (20, "Yardımcı Antrenör", 1, 1), (2, "Antrenör", 5, 2), (34, "Kaleci Antrenörü", 1, 1), (26, "Kondisyon Antrenörü", 1, 1),
        (22, "Duran Top Antrenörü", 1, 0), (60, "Performans Analisti", 1, 0), (64, "Altyapı Sorumlusu", 1, 0),
        (50, "Baş Fizyoterapist", 1, 0), (12, "Fizyoterapist", 2, 1), (40, "Spor Bilimleri Şefi", 1, 0), (48, "Spor Bilimci", 1, 0),
        (44, "Baş Gözlemci", 1, 0), (14, "Gözlemci", 3, 0), (58, "Transfer Analisti", 1, 0),
    ];

    /// <summary>The board's staff groups as the game's Teknik Ekip screen counts them (filled/allowed), the jobs counted in
    /// each, the job a gap is filled with, and the key its allowed number is saved under (+1000 for the U19 team).</summary>
    static readonly (string Name, byte[] Jobs, byte FillJob, int Key)[] StaffCenterSlots =
    [
        ("Antrenörler (asistan, genel, kaleci, kondisyon)", [20, 2, 34, 26], 2, 2002),
        ("Fizyoterapist", [12], 12, 2012),
        ("Spor Bilimcisi", [48], 48, 2048),
        ("Performans Analisti", [60], 60, 2060),
        ("Gözlemci", [14], 14, 2014),
        ("Transfer Analisti", [58], 58, 2058),
    ];

    /// <summary>Saved head counts: the job code for the first team, 1000 + job code for the U19 team.</summary>
    const int StaffCenterYouthKey = 1000;

    static string StaffCenterJobName(short? job) => job == 16 ? "Menajer"
        : StaffCenterJobs.FirstOrDefault(j => j.Job == job).Name ?? Loc.S(StaffLabels.Job(job));

    /// <summary>A weekly wage that grows with ability (CA 100 ≈ £7.5B, 150 ≈ £25B), at least £500, in hundreds.</summary>
    static int StaffCenterWage(StaffRecord s)
    {
        double ca = Math.Clamp((int)s.CurrentAbility, 1, 200) / 200.0;
        return (int)Math.Max(500, Math.Round(ca * ca * ca * 60_000 / 100) * 100);
    }

    void ShowStaffCenter()
    {
        if (backend.Data is not { } data) { FocusSay("Önce Load Game ile kariyeri yükle."); return; }
        if (MyClubAddress() is not { } myClub) { FocusSay("Menajerinin kulübü bulunamadı."); return; }
        var session = backend.Session;
        var store = Store();
        IReadOnlyList<StaffRecord> allStaff = [];
        ClubEntry? club = null;
        TeamEntry? youth = null;
        var teamBox = new ComboBox { ItemsSource = new[] { "A takım", "U19" }, SelectedIndex = 0, Width = 200 };
        bool Youth() => teamBox.SelectedIndex == 1;
        int Key(byte job) => (Youth() ? StaffCenterYouthKey : 0) + job;
        bool loadingCounts = false;

        var status = DevText("Personel okunuyor…", 13, UiKit.TextMuted);
        status.TextWrapping = TextWrapping.Wrap;
        var current = new StackPanel { Spacing = 2 };
        var fire = FocusButton("Bütün teknik heyeti kov", () => { });
        fire.IsEnabled = false;
        bool armed = false;

        var counts = new Dictionary<byte, NumericUpDown>();
        var haveLabels = new Dictionary<byte, TextBlock>();
        var quota = new Grid { ColumnDefinitions = new ColumnDefinitions("280,80,*"), Margin = new Thickness(0, 4) };
        int row = 0;
        foreach (var (job, name, _, _) in StaffCenterJobs)
        {
            quota.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = DevText(name, 13, UiKit.TextPrimary);
            label.VerticalAlignment = VerticalAlignment.Center;
            var box = new NumericUpDown { Minimum = 0, Maximum = 30, Increment = 1, FormatString = "0", ClipValueToMinMax = true, ShowButtonSpinner = false, AllowSpin = true, Width = 64, MinWidth = 64, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2) };
            box.ValueChanged += (_, _) => { if (loadingCounts) return; store.StaffQuota[Key(job)] = (int)(box.Value ?? 0); SaveFocus(); };
            var have = DevText("", 12, UiKit.TextMuted);
            have.VerticalAlignment = VerticalAlignment.Center;
            have.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetRow(label, row); Grid.SetRow(box, row); Grid.SetRow(have, row);
            Grid.SetColumn(box, 1); Grid.SetColumn(have, 2);
            quota.Children.Add(label); quota.Children.Add(box); quota.Children.Add(have);
            counts[job] = box; haveLabels[job] = have;
            row++;
        }
        void LoadCounts()
        {
            loadingCounts = true;
            foreach (var (job, _, def, youthDef) in StaffCenterJobs)
                counts[job].Value = store.StaffQuota.TryGetValue(Key(job), out var saved) ? saved : Youth() ? youthDef : def;
            loadingCounts = false;
        }
        LoadCounts();
        var onlyMissing = new CheckBox { Content = "Kulüpteki personeli say, sadece eksik kadar al", IsChecked = true };
        var gameToday = session.ReadGameDate() ?? DateOnly.FromDateTime(DateTime.Today);
        var expiryBox = new DateBox { Text = DateSetting.Format(new DateOnly(gameToday.Year + 2, 6, 30)), Width = 140 };
        var hire = FocusButton("En iyi işsizleri al ve görevlendir", () => { });
        hire.IsEnabled = false;
        var result = new StackPanel { Spacing = 2 };
        var fill = FocusButton("Boş kontenjanları en ucuzlarla doldur", () => { });
        fill.IsEnabled = false;
        var slotBoxes = new Dictionary<string, NumericUpDown>();
        var slotHave = new Dictionary<string, TextBlock>();
        var slots = new Grid { ColumnDefinitions = new ColumnDefinitions("280,80,*"), Margin = new Thickness(0, 4) };
        int slotRow = 0;
        foreach (var (slotName, _, _, key) in StaffCenterSlots)
        {
            slots.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = DevText(slotName, 13, UiKit.TextPrimary);
            label.VerticalAlignment = VerticalAlignment.Center;
            var box = new NumericUpDown { Minimum = 0, Maximum = 40, Increment = 1, FormatString = "0", ClipValueToMinMax = true, ShowButtonSpinner = false, AllowSpin = true, Width = 64, MinWidth = 64, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2) };
            box.ValueChanged += (_, _) => { if (loadingCounts) return; store.StaffQuota[(Youth() ? StaffCenterYouthKey : 0) + key] = (int)(box.Value ?? 0); SaveFocus(); };
            var have = DevText("", 12, UiKit.TextMuted);
            have.VerticalAlignment = VerticalAlignment.Center;
            have.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetRow(label, slotRow); Grid.SetRow(box, slotRow); Grid.SetRow(have, slotRow);
            Grid.SetColumn(box, 1); Grid.SetColumn(have, 2);
            slots.Children.Add(label); slots.Children.Add(box); slots.Children.Add(have);
            slotBoxes[slotName] = box; slotHave[slotName] = have;
            slotRow++;
        }
        void LoadSlots()
        {
            loadingCounts = true;
            foreach (var (slotName, _, _, key) in StaffCenterSlots)
                slotBoxes[slotName].Value = store.StaffQuota.TryGetValue((Youth() ? StaffCenterYouthKey : 0) + key, out var saved) ? saved : 0;
            loadingCounts = false;
        }
        LoadSlots();

        DateOnly Today() => session.ReadGameDate() ?? throw new InvalidOperationException(Loc.S("The in-game date could not be read"));

        /// <summary>The chosen team's backroom staff whose contract still runs (the human manager and the board left out):
        /// the U19 team's own staff, or for the first team everyone else at the club.</summary>
        List<(StaffRecord Staff, Fm27Editor.Core.Players.OfferContract? Contract)> Ours(DateOnly today, bool includeEnding = false)
        {
            var list = new List<(StaffRecord, Fm27Editor.Core.Players.OfferContract?)>();
            if (Youth() && youth is null) return list;
            bool InTeam(StaffRecord s) => Youth() ? s.TeamAddress == youth!.Address : youth is null || s.TeamAddress != youth.Address;
            foreach (var s in allStaff.Where(s => s.Club?.Address == myClub && !s.Kind.Manager && s.JobCode is not (4 or 6 or 8 or 66 or 70) && InTeam(s)))
            {
                Fm27Editor.Core.Players.OfferContract? c = null;
                try { c = session.StaffContracts.Read(s); } catch (Exception) { }
                if (!includeEnding && c?.Expires is { } e && e < today) continue;
                list.Add((s, c));
            }
            return list;
        }

        void Refresh()
        {
            current.Children.Clear();
            DateOnly today;
            try { today = Today(); } catch (Exception ex) { status.Text = UserMessage.For(ex); return; }
            var ours = Ours(today);
            foreach (var g in ours.GroupBy(x => x.Staff.JobCode).OrderBy(g => g.Key))
                current.Children.Add(DevText($"{StaffCenterJobName(g.Key)} ({g.Count()}): " + string.Join(", ", g.Select(x => x.Staff.DisplayName)), 12.5, UiKit.TextSecondary));
            if (Youth() && youth is null && club is not null) current.Children.Add(DevText("Kulübün U19 takımı bulunamadı.", 12.5, UiKit.TextMuted));
            else if (ours.Count == 0) current.Children.Add(DevText(Youth() ? "U19 takımında teknik personel yok." : "Kulüpte senden başka teknik personel yok.", 12.5, UiKit.TextMuted));
            foreach (var (job, _, _, _) in StaffCenterJobs)
                haveLabels[job].Text = $"takımda {ours.Count(x => x.Staff.JobCode == job)}";
            foreach (var (slotName, jobs, _, _) in StaffCenterSlots)
                slotHave[slotName].Text = $"takımda {ours.Count(x => x.Staff.JobCode is { } j && jobs.Contains((byte)j))}";
            armed = false;
            fire.Content = Youth() ? "Bütün U19 teknik heyetini kov" : "Bütün teknik heyeti kov";
            fire.IsEnabled = ours.Count > 0;
            hire.IsEnabled = club is not null && (!Youth() || youth is not null);
            fill.IsEnabled = hire.IsEnabled;
        }

        // keepStatus: a reload after an action leaves that action's result line in place.
        async Task Reload(bool keepStatus = false)
        {
            if (!keepStatus) status.Text = "Personel okunuyor…";
            try { allStaff = await Task.Run(() => session.Staff.LoadAll()); }
            catch (Exception ex) { status.Text = $"Personel okunamadı: {UserMessage.For(ex)}"; return; }
            if (!keepStatus) status.Text = club is null ? "Kulüp okunuyor…" : "";
            Refresh();
        }

        fire.Click += (_, _) =>
        {
            if (!armed) { armed = true; fire.Content = "Emin misin? Tekrar bas: hepsi gider"; return; }
            armed = false;
            DateOnly today;
            try { today = Today(); } catch (Exception ex) { status.Text = UserMessage.For(ex); return; }
            int done = 0;
            var failed = new List<string>();
            using (backend.Edits.Group("Staff", "Personel Merkezi", "Bütün teknik heyeti kov"))
                foreach (var (s, c) in Ours(today, includeEnding: true))
                {
                    if (c is null) { failed.Add($"{s.DisplayName}: sözleşme okunamadı"); continue; }
                    try { backend.Edits.Execute(() => session.StaffContracts.Expire(s, c, today)); done++; }
                    catch (Exception ex) { failed.Add($"{s.DisplayName}: {UserMessage.For(ex)}"); }
                }
            status.Text = (Youth() ? "U19: " : "") + $"{done} personelin sözleşmesi bitirildi, tazminat yok." + (failed.Count > 0 ? $" {failed.Count} kişi değişmedi ({string.Join("; ", failed.Take(3))})." : "") + " Continue in FM to see updates.";
            Refresh();
        };

        // One signing run: each request is (job, how many, label); cheapest picks the lowest-reputation, lowest-ability free
        // agents (to fill the board's slots for little), otherwise the best for the job.
        async Task SignRun(string title, Func<List<(StaffRecord Staff, Fm27Editor.Core.Players.OfferContract? Contract)>, IEnumerable<(byte Job, int Want, string Name)>> requests, bool cheapest)
        {
            if (club is null) return;
            if (!DateBox.TryParse(expiryBox.Text, out var expiry)) { status.Text = Loc.F("Enter the contract end as {0}", DateSetting.Hint); return; }
            DateOnly today;
            try { today = Today(); } catch (Exception ex) { status.Text = UserMessage.For(ex); return; }
            hire.IsEnabled = false; fill.IsEnabled = false;
            teamBox.IsEnabled = false;
            await Reload();
            var ours = Ours(today);
            // Anyone without a club; the signing itself refuses people it cannot take, and the reason is shown.
            var free = allStaff.Where(s => s.Club is null && !s.Kind.Manager && s.Id > 0
                                           && (s.DateOfBirth is not { } b || today.Year - b.Year <= 72)).ToList();
            var used = new HashSet<ulong>();
            var service = new FreeStaffSigning(session.Memory, session.Profile, session.ModuleBase);
            result.Children.Clear();
            int signed = 0;
            var failed = new List<string>();
            using (backend.Edits.Group("Staff", "Personel Merkezi", title))
                foreach (var (job, want, name) in requests(ours))
                {
                    if (want <= 0) continue;
                    var picks = new List<string>();
                    int tried = 0;
                    string? reason = null;
                    // Filling slots takes people whose strongest role is this job (a scout is not made a coach); the
                    // best-for-the-job run ranks by the job's attributes instead.
                    var pool = free.Where(s => !used.Contains(s.Address) && (!cheapest || StaffRoleScore.SuitsJob(job, s.Roles)));
                    var order = cheapest
                        ? pool.OrderBy(s => s.CurrentReputation).ThenBy(s => s.CurrentAbility)
                        : pool.OrderByDescending(s => StaffRoleScore.Score(job, s)).ThenByDescending(s => s.CurrentAbility);
                    foreach (var s in order)
                    {
                        // The best-for-the-job run stops after 25 refusals (the same reason will not change down the list);
                        // filling slots keeps going past refused people until every gap is filled (up to 1,000 tries).
                        if (picks.Count >= want || tried - picks.Count >= (cheapest ? 1000 : 25)) break;
                        tried++;
                        used.Add(s.Address);
                        int wage = StaffCenterWage(s);
                        try
                        {
                            // Planned right before applying: each signing takes an offer slot, so the next plan must see it.
                            var plan = service.Plan(s, club, job, wage, today, expiry, Youth() ? youth : null);
                            backend.Edits.Execute(() => service.Apply(plan, session.AllocateGameBlock));
                            picks.Add($"{s.DisplayName} ({StaffRoleScore.Score(job, s):0.#}, £{wage:N0}/hf)");
                            signed++;
                        }
                        catch (Exception ex) { reason ??= UserMessage.For(ex); failed.Add($"{s.DisplayName}: {UserMessage.For(ex)}"); }
                    }
                    var line = DevText($"{name}: " + (picks.Count > 0 ? string.Join(", ", picks) : tried == 0 ? "kulüpsüz personel bulunamadı" : "alınamadı")
                        + (reason is not null ? $" — {tried - picks.Count} kişi alınamadı: {reason}" : "") + (picks.Count < want ? $" ({want - picks.Count} eksik)" : cheapest ? $" ({picks.Count}/{want} boşluk doldu)" : ""), 12.5, UiKit.TextSecondary);
                    line.TextWrapping = TextWrapping.Wrap;
                    result.Children.Add(line);
                }
            status.Text = $"{signed} personel " + (Youth() ? "U19 takımına" : "kulübe") + $" alındı ve görevine atandı ({free.Count} kulüpsüz aday)." + (failed.Count > 0 ? $" {failed.Count} kişi alınamadı ({string.Join("; ", failed.Take(3))})." : "") + " Continue in FM to see updates.";
            await Reload(keepStatus: true);
            teamBox.IsEnabled = true;
        }

        hire.Click += async (_, _) => await SignRun("En iyi işsizleri al", ours => StaffCenterJobs.Select(j =>
            (j.Job, (int)(counts[j.Job].Value ?? 0) - (onlyMissing.IsChecked == true ? ours.Count(x => x.Staff.JobCode == j.Job) : 0), j.Name)), cheapest: false);

        // The board's slots: the game shows each group as filled/allowed; what is left is filled with the cheapest people.
        // Goalkeeping and fitness coaches count in the coaches' group but the gaps are filled with ordinary coaches.
        fill.Click += async (_, _) => await SignRun("Boş kontenjanları doldur", ours => StaffCenterSlots.Select(g =>
            (g.FillJob, (int)(slotBoxes[g.Name].Value ?? 0) - ours.Count(x => x.Staff.JobCode is { } j && g.Jobs.Contains((byte)j)), g.Name)), cheapest: true);

        var detail = new StackPanel { Spacing = 10, Margin = new Thickness(16, 12) };
        detail.Children.Add(DevText("PERSONEL MERKEZİ", 15, DevPurple, true));
        detail.Children.Add(FocusRow(FocusLabel("Takım"), teamBox));
        detail.Children.Add(status);
        var fireBody = new StackPanel { Spacing = 6 };
        fireBody.Children.Add(current);
        fireBody.Children.Add(DevText("Sözleşmeler dünkü tarihle biter; tazminat ödenmez, oyun Devam'da hepsini bırakır. Sen kalırsın. U19 seçiliyken sadece U19 heyeti gider.", 12, UiKit.TextMuted));
        fireBody.Children.Add(fire);
        detail.Children.Add(DevCard("Teknik heyet", fireBody));
        var hireBody = new StackPanel { Spacing = 6 };
        hireBody.Children.Add(quota);
        hireBody.Children.Add(onlyMissing);
        hireBody.Children.Add(FocusRow(FocusLabel("Sözleşme bitişi"), expiryBox));
        hireBody.Children.Add(DevText("Futbol Direktörü, Teknik Direktör, Kiralık Sorumlusu, doktorlar, Baş Performans Analisti ve U19 menajeri henüz atanamıyor.", 12, UiKit.TextMuted));
        hireBody.Children.Add(hire);
        detail.Children.Add(DevCard("Görev başına kadro", hireBody));
        var slotBody = new StackPanel { Spacing = 6 };
        slotBody.Children.Add(slots);
        slotBody.Children.Add(DevText("Oyunun Teknik Ekip ekranındaki izin verilen sayıyı yaz (8/10 ise 10). Kalan boşluk en düşük itibarlı, en ucuz işsizlerle dolar; antrenör boşlukları genel antrenörle dolar.", 12, UiKit.TextMuted));
        slotBody.Children.Add(fill);
        detail.Children.Add(DevCard("Boş kontenjan", slotBody));
        detail.Children.Add(result);

        new Window
        {
            Title = "Personel Merkezi", Width = 820, Height = 860, MinWidth = 700, MinHeight = 600,
            Background = UiKit.WindowBg, Content = new ScrollViewer { Content = detail }, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        }.Show(this);

        var players = data.Players.ToArray();
        _ = Task.Run(() => session.LoadClubs(players)).ContinueWith(task => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (task.IsFaulted) { status.Text = $"Kulüp okunamadı: {UserMessage.For(task.Exception!.InnerException!)}"; return; }
            club = task.Result.FirstOrDefault(c => c.Address == myClub);
            youth = club?.Teams.FirstOrDefault(t => !t.IsFirstTeam && ClubDirectory.AgeLimit(session.Memory, session.Profile, session.ModuleBase, t.Address) == 19);
            if (club is null) status.Text = "Kulübün bulunamadı.";
            else if (status.Text == "Kulüp okunuyor…") status.Text = "";
            Refresh();
        }));
        teamBox.SelectionChanged += (_, _) => { LoadCounts(); LoadSlots(); result.Children.Clear(); Refresh(); };
        _ = Reload();
    }
}
