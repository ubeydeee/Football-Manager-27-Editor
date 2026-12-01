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
    /// <summary>Jobs in hiring order (head roles first, so the best people go to them) with their Turkish names and default counts.</summary>
    static readonly (byte Job, string Name, int Default)[] StaffCenterJobs =
    [
        (20, "Yardımcı Antrenör", 1), (2, "Antrenör", 5), (34, "Kaleci Antrenörü", 1), (26, "Kondisyon Antrenörü", 1),
        (22, "Duran Top Antrenörü", 1), (60, "Performans Analisti", 1), (64, "Altyapı Sorumlusu", 1),
        (50, "Baş Fizyoterapist", 1), (12, "Fizyoterapist", 2), (40, "Spor Bilimleri Şefi", 1), (48, "Spor Bilimci", 1),
        (44, "Baş Gözlemci", 1), (14, "Gözlemci", 3), (58, "Transfer Analisti", 1),
    ];

    static string StaffCenterJobName(short? job) => StaffCenterJobs.FirstOrDefault(j => j.Job == job).Name ?? Loc.S(StaffLabels.Job(job));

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

        var status = DevText("Personel okunuyor…", 13, UiKit.TextMuted);
        status.TextWrapping = TextWrapping.Wrap;
        var current = new StackPanel { Spacing = 2 };
        var fire = FocusButton("Bütün teknik heyeti kov", () => { });
        fire.IsEnabled = false;
        bool armed = false;

        var counts = new Dictionary<byte, NumericUpDown>();
        var haveLabels = new Dictionary<byte, TextBlock>();
        var quota = new Grid { ColumnDefinitions = new ColumnDefinitions("200,90,*"), Margin = new Thickness(0, 4) };
        int row = 0;
        foreach (var (job, name, def) in StaffCenterJobs)
        {
            quota.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = DevText(name, 13, UiKit.TextPrimary);
            label.VerticalAlignment = VerticalAlignment.Center;
            var box = new NumericUpDown { Minimum = 0, Maximum = 30, Increment = 1, FormatString = "0", Width = 80, Margin = new Thickness(0, 2),
                Value = store.StaffQuota.TryGetValue(job, out var saved) ? saved : def };
            box.ValueChanged += (_, _) => { store.StaffQuota[job] = (int)(box.Value ?? 0); SaveFocus(); };
            var have = DevText("", 12, UiKit.TextMuted);
            have.VerticalAlignment = VerticalAlignment.Center;
            have.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetRow(label, row); Grid.SetRow(box, row); Grid.SetRow(have, row);
            Grid.SetColumn(box, 1); Grid.SetColumn(have, 2);
            quota.Children.Add(label); quota.Children.Add(box); quota.Children.Add(have);
            counts[job] = box; haveLabels[job] = have;
            row++;
        }
        var onlyMissing = new CheckBox { Content = "Kulüpteki personeli say, sadece eksik kadar al", IsChecked = true };
        var gameToday = session.ReadGameDate() ?? DateOnly.FromDateTime(DateTime.Today);
        var expiryBox = new DateBox { Text = DateSetting.Format(new DateOnly(gameToday.Year + 2, 6, 30)), Width = 140 };
        var hire = FocusButton("En iyi işsizleri al ve görevlendir", () => { });
        hire.IsEnabled = false;
        var result = new StackPanel { Spacing = 2 };

        DateOnly Today() => session.ReadGameDate() ?? throw new InvalidOperationException(Loc.S("The in-game date could not be read"));

        /// <summary>Our club's backroom staff whose contract still runs (the human manager left out).</summary>
        List<(StaffRecord Staff, Fm27Editor.Core.Players.OfferContract? Contract)> Ours(DateOnly today)
        {
            var list = new List<(StaffRecord, Fm27Editor.Core.Players.OfferContract?)>();
            foreach (var s in allStaff.Where(s => s.Club?.Address == myClub && !s.Kind.Manager && s.JobCode is not (4 or 6)))
            {
                Fm27Editor.Core.Players.OfferContract? c = null;
                try { c = session.StaffContracts.Read(s); } catch (Exception) { }
                if (c?.Expires is { } e && e < today) continue;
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
            if (ours.Count == 0) current.Children.Add(DevText("Kulüpte senden başka teknik personel yok.", 12.5, UiKit.TextMuted));
            foreach (var (job, _, _) in StaffCenterJobs)
                haveLabels[job].Text = $"kulüpte {ours.Count(x => x.Staff.JobCode == job)}";
            fire.IsEnabled = ours.Count > 0;
            hire.IsEnabled = club is not null;
        }

        async Task Reload()
        {
            status.Text = "Personel okunuyor…";
            try { allStaff = await Task.Run(() => session.Staff.LoadAll()); }
            catch (Exception ex) { status.Text = $"Personel okunamadı: {UserMessage.For(ex)}"; return; }
            status.Text = club is null ? "Kulüp okunuyor…" : "";
            Refresh();
        }

        fire.Click += (_, _) =>
        {
            if (!armed) { armed = true; fire.Content = "Emin misin? Tekrar bas: hepsi gider"; return; }
            armed = false; fire.Content = "Bütün teknik heyeti kov";
            DateOnly today;
            try { today = Today(); } catch (Exception ex) { status.Text = UserMessage.For(ex); return; }
            int done = 0;
            var failed = new List<string>();
            using (backend.Edits.Group("Staff", "Personel Merkezi", "Bütün teknik heyeti kov"))
                foreach (var (s, c) in Ours(today))
                {
                    if (c is null) { failed.Add($"{s.DisplayName}: sözleşme okunamadı"); continue; }
                    try { backend.Edits.Execute(() => session.StaffContracts.Expire(s, c, today)); done++; }
                    catch (Exception ex) { failed.Add($"{s.DisplayName}: {UserMessage.For(ex)}"); }
                }
            status.Text = $"{done} personelin sözleşmesi bitirildi, tazminat yok." + (failed.Count > 0 ? $" {failed.Count} kişi değişmedi ({string.Join("; ", failed.Take(3))})." : "") + " Continue in FM to see updates.";
            Refresh();
        };

        hire.Click += async (_, _) =>
        {
            if (club is null) return;
            if (!DateBox.TryParse(expiryBox.Text, out var expiry)) { status.Text = Loc.F("Enter the contract end as {0}", DateSetting.Hint); return; }
            DateOnly today;
            try { today = Today(); } catch (Exception ex) { status.Text = UserMessage.For(ex); return; }
            hire.IsEnabled = false;
            await Reload();
            var ours = Ours(today);
            var free = allStaff.Where(s => s.Club is null && s.JobCode is null && !s.Kind.Manager && s.Id > 0
                                           && (s.DateOfBirth is not { } b || today.Year - b.Year <= 72)).ToList();
            var used = new HashSet<ulong>();
            var service = new FreeStaffSigning(session.Memory, session.Profile, session.ModuleBase);
            result.Children.Clear();
            int signed = 0;
            var failed = new List<string>();
            using (backend.Edits.Group("Staff", "Personel Merkezi", "En iyi işsizleri al"))
                foreach (var (job, name, _) in StaffCenterJobs)
                {
                    int want = (int)(counts[job].Value ?? 0) - (onlyMissing.IsChecked == true ? ours.Count(x => x.Staff.JobCode == job) : 0);
                    if (want <= 0) continue;
                    var picks = new List<string>();
                    foreach (var s in free.Where(s => !used.Contains(s.Address)).OrderByDescending(s => StaffRoleScore.Score(job, s)).ThenByDescending(s => s.CurrentAbility))
                    {
                        if (picks.Count >= want) break;
                        used.Add(s.Address);
                        int wage = StaffCenterWage(s);
                        try
                        {
                            // Planned right before applying: each signing takes an offer slot, so the next plan must see it.
                            var plan = service.Plan(s, club, job, wage, today, expiry);
                            backend.Edits.Execute(() => service.Apply(plan, session.AllocateGameBlock));
                            picks.Add($"{s.DisplayName} ({StaffRoleScore.Score(job, s):0.#}, £{wage:N0}/hf)");
                            signed++;
                        }
                        catch (Exception ex) { failed.Add($"{s.DisplayName}: {UserMessage.For(ex)}"); }
                    }
                    var line = DevText($"{name}: " + (picks.Count > 0 ? string.Join(", ", picks) : "uygun işsiz bulunamadı") + (picks.Count < want ? $" ({want - picks.Count} eksik)" : ""), 12.5, UiKit.TextSecondary);
                    line.TextWrapping = TextWrapping.Wrap;
                    result.Children.Add(line);
                }
            status.Text = $"{signed} personel kulübe alındı ve görevine atandı." + (failed.Count > 0 ? $" {failed.Count} kişi alınamadı ({string.Join("; ", failed.Take(3))})." : "") + " Continue in FM to see updates.";
            await Reload();
        };

        var detail = new StackPanel { Spacing = 10, Margin = new Thickness(16, 12) };
        detail.Children.Add(DevText("PERSONEL MERKEZİ", 15, DevPurple, true));
        detail.Children.Add(status);
        var fireBody = new StackPanel { Spacing = 6 };
        fireBody.Children.Add(current);
        fireBody.Children.Add(DevText("Sözleşmeler dünkü tarihle biter; tazminat ödenmez, oyun Devam'da hepsini bırakır. Sen kalırsın.", 12, UiKit.TextMuted));
        fireBody.Children.Add(fire);
        detail.Children.Add(DevCard("Teknik heyet", fireBody));
        var hireBody = new StackPanel { Spacing = 6 };
        hireBody.Children.Add(quota);
        hireBody.Children.Add(onlyMissing);
        hireBody.Children.Add(FocusRow(FocusLabel("Sözleşme bitişi"), expiryBox));
        hireBody.Children.Add(DevText("Futbol Direktörü, Teknik Direktör, Kiralık Sorumlusu, doktorlar ve Baş Performans Analisti henüz atanamıyor.", 12, UiKit.TextMuted));
        hireBody.Children.Add(hire);
        hireBody.Children.Add(result);
        detail.Children.Add(DevCard("Görev başına kadro", hireBody));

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
            if (club is null) status.Text = "Kulübün bulunamadı.";
            else if (status.Text == "Kulüp okunuyor…") status.Text = "";
            Refresh();
        }));
        _ = Reload();
    }
}
