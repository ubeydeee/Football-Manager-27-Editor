using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>
/// Ana Panel (design draft F): the season's development at a glance for the user's club. Every number is read from the game or
/// from the career plans: CA gained since the squad board's starting point, plans running, young players, loans, expiring
/// contracts, the four development facilities and the club's money.
/// </summary>
public sealed partial class MainWindow
{
    void ShowHomePanel()
    {
        Control content;
        try { content = BuildHomePanel(); }
        catch (Exception ex) { content = HomeMessage("Ana Panel açılamadı", UserMessage.For(ex)); }
        OpenPage(HomePage, content);
    }

    Control HomeMessage(string title, string text)
    {
        var load = new Button { Content = "Load Game", Classes = { "accent" }, Height = 44, Padding = new Thickness(22, 0), CornerRadius = new CornerRadius(14), HorizontalAlignment = HorizontalAlignment.Left };
        load.Click += async (_, _) => await ReloadGameAsync();
        var body = new StackPanel
        {
            Spacing = 12, Margin = new Thickness(36), VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = title, FontSize = 30, FontWeight = FontWeight.Bold },
                new TextBlock { Text = text, FontSize = 15, Foreground = Muted, TextWrapping = TextWrapping.Wrap, MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left },
                load,
            },
        };
        return GlassCard(body, 24);
    }

    static TextBlock HomeText(string text, double size = 13, IBrush? color = null, FontWeight weight = FontWeight.Normal) => new()
    {
        Text = text, FontSize = size, Foreground = color ?? UiKit.TextPrimary, FontWeight = weight, TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A circular gauge: a faint track and an arc for the share, with the label in the middle.</summary>
    static Control Ring(double share, string colorHex, string center, double size = 64)
    {
        share = Math.Clamp(share, 0, 1);
        var grid = new Grid { Width = size, Height = size };
        grid.Children.Add(new Arc { StartAngle = -90, SweepAngle = 360, Stroke = UiKit.Brush("#16FFFFFF"), StrokeThickness = 7, Width = size, Height = size });
        grid.Children.Add(new Arc { StartAngle = -90, SweepAngle = 360 * share, Stroke = UiKit.Brush(colorHex), StrokeThickness = 7, StrokeLineCap = PenLineCap.Round, Width = size, Height = size });
        grid.Children.Add(new TextBlock { Text = center, FontWeight = FontWeight.Bold, FontSize = size / 4.6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        return grid;
    }

    static string Initials(string name) => string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => w[0]));

    /// <summary>The picture from the graphics folder over the initials; the initials hide once a picture is shown.</summary>
    static Grid PictureOverInitials(Image picture, string name, double fontSize)
    {
        var text = new TextBlock { Text = Initials(name), FontWeight = FontWeight.Bold, FontSize = fontSize, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        text.IsVisible = !picture.IsVisible;
        picture.PropertyChanged += (_, e) => { if (e.Property == Visual.IsVisibleProperty) text.IsVisible = !picture.IsVisible; };
        var grid = new Grid();
        grid.Children.Add(text);
        grid.Children.Add(picture);
        return grid;
    }

    /// <summary>A club's logo from the graphics folder, or its initials on a tile.</summary>
    Control ClubLogo(int? id, string name, double size) => new Border
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size / 4), Background = UiKit.Brush("#1B1640"), VerticalAlignment = VerticalAlignment.Center,
        Child = PictureOverInitials(graphics.Image("club", id, size - 4), name, size / 3.2),
    };

    /// <summary>Puts a picture in a new first column of a list row.</summary>
    static Grid WithPicture(Grid row, Control picture)
    {
        row.ColumnDefinitions.Insert(0, new ColumnDefinition(GridLength.Auto));
        foreach (var child in row.Children) Grid.SetColumn(child, Grid.GetColumn(child) + 1);
        picture.Margin = new Thickness(0, 0, 10, 0);
        picture.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(picture);
        return row;
    }

    Control Face(PlayerRecord p, double size, string ringFrom = "#7C3AED", string ringTo = "#60A5FA")
    {
        var inner = PictureOverInitials(graphics.Image("person", p.Id, size - 6), p.DisplayName, size / 3.6);
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Padding = new Thickness(3), Background = GlassGradient(ringFrom, ringTo),
            Child = new Border { CornerRadius = new CornerRadius(size / 2), Background = UiKit.Brush("#1B1640"), ClipToBounds = true, Child = inner },
        };
    }

    /// <summary>A picture inside a ring whose coloured arc shows how far CA has come towards PA.</summary>
    Control RingFace(PlayerRecord p, double size, string colorHex, double thickness = 4)
    {
        double share = p.PotentialAbility > 0 ? Math.Clamp((double)p.CurrentAbility / p.PotentialAbility, 0, 1) : 0;
        var grid = new Grid { Width = size, Height = size };
        grid.Children.Add(new Arc { StartAngle = -90, SweepAngle = 360, Stroke = UiKit.Brush("#16FFFFFF"), StrokeThickness = thickness, Width = size, Height = size });
        grid.Children.Add(new Arc { StartAngle = -90, SweepAngle = 360 * share, Stroke = UiKit.Brush(colorHex), StrokeThickness = thickness, StrokeLineCap = PenLineCap.Round, Width = size, Height = size });
        double inner = size - thickness * 2 - 6;
        grid.Children.Add(new Border
        {
            Width = inner, Height = inner, CornerRadius = new CornerRadius(inner / 2), Background = UiKit.Brush("#1B1640"), ClipToBounds = true,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = PictureOverInitials(graphics.Image("person", p.Id, inner), p.DisplayName, inner / 3.4),
        });
        return grid;
    }

    /// <summary>A thin rounded progress bar that stretches to its parent.</summary>
    static Control HomeBar(double share, string colorHex, double height = 6, string? toHex = null)
    {
        share = double.IsFinite(share) ? Math.Clamp(share, 0, 1) : 0;
        var grid = new Grid { Height = height, ColumnDefinitions = new ColumnDefinitions($"{Math.Max(share, 0.0001).ToString(CultureInfo.InvariantCulture)}*,{Math.Max(1 - share, 0.0001).ToString(CultureInfo.InvariantCulture)}*") };
        var track = new Border { CornerRadius = new CornerRadius(height / 2), Background = UiKit.Brush("#12FFFFFF") };
        Grid.SetColumnSpan(track, 2);
        grid.Children.Add(track);
        if (share > 0)
            grid.Children.Add(new Border { CornerRadius = new CornerRadius(height / 2), Background = toHex is null ? UiKit.Brush(colorHex) : GlassGradient(colorHex, toHex) });
        return grid;
    }

    static Border HomeChip(string text, string colorHex, string? borderHex = null) => new()
    {
        CornerRadius = new CornerRadius(20), Padding = new Thickness(9, 2), VerticalAlignment = VerticalAlignment.Center,
        Background = borderHex is null ? UiKit.Brush("#22" + colorHex.TrimStart('#')) : Brushes.Transparent,
        BorderBrush = borderHex is null ? null : UiKit.Brush(borderHex), BorderThickness = new Thickness(borderHex is null ? 0 : 1),
        Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = UiKit.Brush(colorHex) },
    };

    static Border HomeCard(Control child, double padH = 18, double padV = 16, double radius = 22) => new()
    {
        CornerRadius = new CornerRadius(radius), Padding = new Thickness(padH, padV), Background = UiKit.Brush("#0BFFFFFF"),
        BorderBrush = UiKit.Brush("#14FFFFFF"), BorderThickness = new Thickness(1), Child = child,
    };

    static Button HomeClickable(Control content, Action click)
    {
        var b = new Button
        {
            Background = Brushes.Transparent, Padding = new Thickness(0), BorderThickness = new Thickness(0), Height = double.NaN,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, Content = content,
        };
        b.Click += (_, _) => click();
        return b;
    }

    Control BuildHomePanel()
    {
        if (backend.Data is not { } data) return HomeMessage("FM27 Gelişim Merkezi", "Oyunu aç, kariyerini yükle ve Load Game'e bas. Ana Panel kulübünün gelişimini burada gösterir.");
        if (MyClubAddress() is not { } club) return HomeMessage("Kulübün bulunamadı", "Bu kayıtta bir insan menajer ya da kulübü okunamadı. Load Game ile yeniden dene.");
        var session = backend.Session;
        var store = Store();
        var today = session.ReadGameDate() ?? DateOnly.FromDateTime(DateTime.Today);
        var squad = ReadClubPlayers(club);
        var home = squad.Where(x => !OnLoan(x.Player)).ToList();
        string clubName = data.Players.FirstOrDefault(p => p.Club?.Address == club)?.ClubName ?? "Kulüp";
        string manager = "";
        try { manager = ReadCurrentHumanManagers(session).FirstOrDefault(m => m.Club?.Address == club)?.FirstName ?? ""; } catch (Exception) { }
        int hour = DateTime.Now.Hour;
        string greeting = (hour < 12 ? "Günaydın" : hour < 18 ? "İyi günler" : "İyi akşamlar") + (manager.Length > 0 ? ", " + manager : "");
        string build = "";
        try { build = session.Profile.Build; } catch (Exception) { }

        // CA gained since each player's starting point on the squad board (set now for anyone without one).
        bool baselineAdded = false;
        int gain = 0, gainers = 0;
        foreach (var x in squad)
        {
            if (x.Player.Id is not { } id) continue;
            if (!store.Baselines.ContainsKey(id)) { store.Baselines[id] = $"{Today(today)}|{x.Player.CurrentAbility}|{x.Player.PotentialAbility}"; baselineAdded = true; }
            var parts = store.Baselines[id].Split('|');
            if (parts.Length > 1 && int.TryParse(parts[1], out int start) && x.Player.CurrentAbility > start) { gain += x.Player.CurrentAbility - start; gainers++; }
        }
        if (baselineAdded) SaveFocus();
        int paLeft = home.Sum(x => Math.Max(0, x.Player.PotentialAbility - x.Player.CurrentAbility));
        FocusPlan? PlanFor(PlayerRecord p) => p.Id is { } id && store.Plans.TryGetValue(id, out var plan) && plan.Steps.Count > 0 ? plan : null;
        bool Running(PlayerRecord p) => p.Id is { } id && focusRunning.ContainsKey(id);
        string PositionLine(PlayerRecord p) => $"{p.AgeOn(today)} yaş · {PositionTr(BestPosition(p))} · {p.NationalityName}";
        string StepLabel(string key) => FocusName(key).Replace("Mevki: ", "");

        var youth = squad.Where(x => x.Player.AgeOn(today) <= 21).ToList();
        var loaned = squad.Where(x => OnLoan(x.Player)).ToList();
        var expiring = home.Where(x => x.Player.Contract?.Expires is { } e && e.DayNumber - today.DayNumber is >= 0 and <= 183).ToList();
        var ranked = youth.Select(x => x.Player)
            .OrderByDescending(p => Running(p)).ThenByDescending(p => PlanFor(p) is not null).ThenByDescending(p => p.PotentialAbility).ThenByDescending(p => p.CurrentAbility).ToList();
        if (ranked.Count == 0) ranked = [.. home.Select(x => x.Player).OrderByDescending(p => p.PotentialAbility - p.CurrentAbility)];
        var featured = ranked.FirstOrDefault();
        var prospects = youth.Select(x => x.Player).Where(p => p != featured).OrderByDescending(p => p.PotentialAbility).ThenByDescending(p => p.CurrentAbility).Take(4).ToList();

        // ---- header ----
        var logoHost = new Border { Width = 52, Height = 52, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        void SetLogo(IReadOnlyList<ClubEntry> clubs) => logoHost.Child = ClubLogo(clubs.FirstOrDefault(c => c.Address == club)?.Id, clubName, 52);
        if (clubCache is { } cached) SetLogo(cached);
        else
        {
            var players = data.Players.ToArray();
            _ = Task.Run(() => session.LoadClubs(players)).ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully) Avalonia.Threading.Dispatcher.UIThread.Post(() => { clubCache ??= t.Result; SetLogo(t.Result); });
            });
        }
        var connected = new Border
        {
            CornerRadius = new CornerRadius(20), Padding = new Thickness(9, 2), Margin = new Thickness(10, 0, 0, 0), Background = UiKit.Brush("#1A4ADE80"), VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new Ellipse { Width = 6, Height = 6, Fill = UiKit.Brush("#4ADE80"), VerticalAlignment = VerticalAlignment.Center }, HomeText(build.Length > 0 ? $"{build} · bağlı" : "bağlı", 11, UiKit.Brush("#86EFAC")) } },
        };
        var subLine = new StackPanel { Orientation = Orientation.Horizontal, Children = { HomeText($"{clubName} · {DateSetting.Format(today)}", 12.5, Muted), connected } };
        var searchBox = HomeClickable(new Border
        {
            Width = 340, Height = 44, CornerRadius = new CornerRadius(14), Background = UiKit.Brush("#0DFFFFFF"), BorderBrush = UiKit.Brush("#17FFFFFF"), BorderThickness = new Thickness(1), Padding = new Thickness(14, 0),
            Child = new DockPanel { Children = { new Border { Child = IconPath(Icons.Search, Muted, 16), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }, HomeText("Oyuncu, kulüp ara", 13, Muted) } },
        }, OpenUnified);
        searchBox.HorizontalAlignment = HorizontalAlignment.Right;
        var refresh = new Button { Width = 44, Height = 44, CornerRadius = new CornerRadius(14), Background = UiKit.Brush("#10FFFFFF"), Margin = new Thickness(10, 0, 0, 0), Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Content = IconPath(Icons.Refresh, UiKit.TextPrimary, 18) };
        ToolTip.SetTip(refresh, "Yenile");
        refresh.Click += (_, _) => ShowHomePanel();
        var headRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { searchBox, refresh } };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        DockPanel.SetDock(headRight, Dock.Right);
        DockPanel.SetDock(logoHost, Dock.Left);
        header.Children.Add(headRight);
        header.Children.Add(logoHost);
        header.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { HomeText(greeting, 26, null, FontWeight.Bold), subLine } });

        // ---- featured player ----
        Control hero;
        if (featured is null) hero = HomeCard(HomeText("Kulübünde gösterilecek oyuncu yok.", 13, Muted));
        else
        {
            var p = featured;
            var plan = PlanFor(p);
            var role = BestRoleOf(p, null);
            double share = p.PotentialAbility > 0 ? (double)p.CurrentAbility / p.PotentialAbility : 0;
            var tags = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { HomeText("ÖNE ÇIKAN YETENEK", 11, UiKit.Brush("#C4B5FD"), FontWeight.Bold) } };
            tags.Children.Add(plan is null ? HomeChip("Plan yok", "#FBBF24") : Running(p) ? HomeChip("Plan çalışıyor", "#86EFAC") : HomeChip("Plan duruyor", "#C4B5FD"));
            var numbers = new TextBlock
            {
                Margin = new Thickness(0, 10, 0, 0),
                Inlines = new Avalonia.Controls.Documents.InlineCollection
                {
                    new Avalonia.Controls.Documents.Run(p.CurrentAbility.ToString(CultureInfo.InvariantCulture)) { FontSize = 38, FontWeight = FontWeight.ExtraBold },
                    new Avalonia.Controls.Documents.Run("  →  ") { FontSize = 18, Foreground = Muted },
                    new Avalonia.Controls.Documents.Run(p.PotentialAbility.ToString(CultureInfo.InvariantCulture)) { FontSize = 38, FontWeight = FontWeight.ExtraBold, Foreground = UiKit.Brush("#A5B4FC") },
                    new Avalonia.Controls.Documents.Run($"   CA / PA · %{share * 100:0} yolda") { FontSize = 13, Foreground = Muted },
                },
            };
            var info = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(22, 0, 0, 0),
                Children = { tags, HomeText(p.DisplayName, 28, null, FontWeight.Bold), HomeText($"{PositionLine(p)} · {role.Name.Split(" (")[0]} {role.Score:0}", 12.5, Muted), numbers },
            };
            var top = new DockPanel();
            var face = RingFace(p, 128, "#A78BFA", 5);
            DockPanel.SetDock(face, Dock.Left);
            top.Children.Add(face);
            top.Children.Add(info);

            // Plan steps around the current one, as a small timeline.
            var steps = new Grid { Margin = new Thickness(0, 20, 0, 0) };
            if (plan is not null)
            {
                int from = Math.Clamp(plan.Done - 1, 0, Math.Max(0, plan.Steps.Count - 4));
                var shown = plan.Steps.Skip(from).Take(4).ToList();
                steps.ColumnDefinitions = new ColumnDefinitions(string.Join(",", shown.Select(_ => "*")));
                for (int k = 0; k < shown.Count; k++)
                {
                    int index = from + k;
                    var st = shown[k];
                    bool done = index < plan.Done, current = index == plan.Done;
                    int now = 0;
                    try { now = FocusValue(p, st.Key); } catch (Exception) { }
                    string sub = st.Target > 0 ? $"{now} → {st.Target}" : $"{now} → {now + 1}";
                    var dot = new Ellipse { Width = 12, Height = 12, HorizontalAlignment = HorizontalAlignment.Left, Fill = UiKit.Brush(done ? "#4ADE80" : current ? "#A78BFA" : "#2A2452"), Stroke = UiKit.Brush(done ? "#334ADE80" : current ? "#44A78BFA" : "#00000000"), StrokeThickness = 4 };
                    var cell = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 8, 0), Children = { dot, HomeText(StepLabel(st.Key), 12, UiKit.Brush(done ? "#86EFAC" : current ? "#FFFFFF" : "#9B94C4"), FontWeight.SemiBold), HomeText(done ? "tamam" : sub, 11, Muted) } };
                    Grid.SetColumn(cell, k);
                    steps.Children.Add(cell);
                }
            }
            else steps.Children.Add(HomeText("Bu oyuncunun kariyer planı yok. Sağdaki Hızlı plan ile tek tıkla başlatabilirsin.", 12.5, UiKit.Brush("#FBBF24")));

            int? openId = p.Id;
            var openPlan = new Button { Content = plan is null ? "Gelişimde aç" : "Planı aç", Classes = { "accent" }, Height = 34, Padding = new Thickness(14, 0), CornerRadius = new CornerRadius(11), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            openPlan.Click += (_, _) => ShowDevelopmentCenter(openId);
            var progress = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
            var progressRight = new StackPanel { Orientation = Orientation.Horizontal, Children = { HomeText(plan is null ? "plan yok" : $"Plan {plan.Done} / {plan.Steps.Count}", 12, UiKit.Brush("#CFCAE6"), FontWeight.SemiBold), openPlan } };
            progressRight.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(progressRight, Dock.Right);
            progress.Children.Add(progressRight);
            progress.Children.Add(new Border { VerticalAlignment = VerticalAlignment.Center, Child = HomeBar(plan is null ? 0 : (double)plan.Done / plan.Steps.Count, "#7C3AED", 6, "#60A5FA") });

            var heroBody = new DockPanel();
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(steps, Dock.Top);
            DockPanel.SetDock(progress, Dock.Bottom);
            heroBody.Children.Add(top);
            heroBody.Children.Add(progress);
            heroBody.Children.Add(steps);
            hero = new Border
            {
                CornerRadius = new CornerRadius(26), Padding = new Thickness(24, 22), BorderBrush = UiKit.Brush("#47A78BFA"), BorderThickness = new Thickness(1),
                Background = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Color.Parse("#4D7C3AED"), 0), new GradientStop(Color.Parse("#1A2563EB"), 0.6), new GradientStop(Color.Parse("#08FFFFFF"), 1) },
                },
                Child = heroBody,
            };
        }

        // ---- KPIs 2x2 ----
        Control Kpi(string label, string value, string sub, string color, double share, bool warn = false) => HomeCard(new DockPanel
        {
            Children =
            {
                Docked(HomeText(label, 11, Muted, FontWeight.SemiBold), Dock.Top),
                Docked(new Border { Margin = new Thickness(0, 8, 0, 0), Child = HomeBar(share, color, 4) }, Dock.Bottom),
                new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { HomeText(value, 28, warn ? UiKit.Brush("#FDA4AF") : null, FontWeight.Bold), HomeText(sub, 11.5, UiKit.Brush(color)) } },
            },
        }, 18, 14);
        int planned = youth.Count(x => PlanFor(x.Player) is not null);
        int lowLoans = loaned.Count(x => x.Sharpness is < 60);
        var kpis = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("*,*") };
        void Cell(Grid g, Control c, int col, int row, double right, double bottom) { c.Margin = new Thickness(0, 0, right, bottom); Grid.SetColumn(c, col); Grid.SetRow(c, row); g.Children.Add(c); }
        Cell(kpis, Kpi("CA KAZANCI", $"+{gain}", gainers > 0 ? $"başlangıçtan beri · {gainers} oyuncu" : "başlangıç noktası kaydedildi", "#86EFAC", gain + paLeft > 0 ? (double)gain / (gain + paLeft) : 0), 0, 0, 14, 14);
        Cell(kpis, Kpi("GENÇ YETENEK", youth.Count.ToString(CultureInfo.InvariantCulture), $"21 yaş altı · {planned} planlı", "#C4B5FD", youth.Count > 0 ? (double)planned / youth.Count : 0), 1, 0, 0, 14);
        Cell(kpis, Kpi("KİRALIKTA", loaned.Count.ToString(CultureInfo.InvariantCulture), lowLoans > 0 ? $"{lowLoans} oyuncu az oynuyor" : "sorun görünmüyor", "#60A5FA", loaned.Count > 0 ? (double)(loaned.Count - lowLoans) / loaned.Count : 0), 0, 1, 14, 0);
        Cell(kpis, Kpi("SÖZLEŞME", expiring.Count.ToString(CultureInfo.InvariantCulture), expiring.Count > 0 ? "6 ay içinde bitiyor" : "6 ayda biten yok", expiring.Count > 0 ? "#FDA4AF" : "#86EFAC", home.Count > 0 ? (double)expiring.Count / home.Count : 0, expiring.Count > 0), 1, 1, 0, 0);

        var topRow = new Grid { ColumnDefinitions = new ColumnDefinitions("1.35*,*"), Height = 300, Margin = new Thickness(0, 0, 0, 18) };
        hero.Margin = new Thickness(0, 0, 18, 0);
        topRow.Children.Add(hero);
        Grid.SetColumn(kpis, 1);
        topRow.Children.Add(kpis);

        // ---- prospects ----
        string[] attributeNames = [.. DevTechnical, .. DevMental, .. DevPhysical];
        string[] ringColors = ["#A78BFA", "#60A5FA", "#4ADE80", "#FBBF24"];
        var prospectGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), Margin = new Thickness(0, 10, 0, 18) };
        for (int i = 0; i < prospects.Count; i++)
        {
            var p = prospects[i];
            var plan = PlanFor(p);
            string color = plan is null ? "#FBBF24" : ringColors[i % 3];
            var tops = attributeNames.Where(n => n is not ("LeftFoot" or "RightFoot"))
                .Select(n => (Name: FocusName("A:" + n), Value: p.Attribute(Enum.Parse<PlayerAttribute>(n))))
                .OrderByDescending(a => a.Value).Take(3).ToList();
            var chips = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
            for (int k = 0; k < tops.Count; k++)
            {
                var chip = new Border
                {
                    CornerRadius = new CornerRadius(10), Background = UiKit.Brush("#0DFFFFFF"), Padding = new Thickness(2, 5), Margin = new Thickness(k == 0 ? 0 : 3, 0, k == 2 ? 0 : 3, 0),
                    Child = new StackPanel { Children = { new TextBlock { Text = tops[k].Value.ToString(CultureInfo.InvariantCulture), FontWeight = FontWeight.Bold, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, Foreground = tops[k].Value >= 15 ? UiKit.Brush("#86EFAC") : UiKit.TextPrimary }, new TextBlock { Text = tops[k].Name, FontSize = 10, Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis } } },
                };
                Grid.SetColumn(chip, k);
                chips.Children.Add(chip);
            }
            var caLine = new TextBlock
            {
                Margin = new Thickness(0, 3, 0, 0),
                Inlines = new Avalonia.Controls.Documents.InlineCollection
                {
                    new Avalonia.Controls.Documents.Run(p.CurrentAbility.ToString(CultureInfo.InvariantCulture)) { FontWeight = FontWeight.Bold, FontSize = 14 },
                    new Avalonia.Controls.Documents.Run(" → ") { Foreground = Muted },
                    new Avalonia.Controls.Documents.Run(p.PotentialAbility.ToString(CultureInfo.InvariantCulture)) { FontWeight = FontWeight.Bold, FontSize = 14, Foreground = UiKit.Brush(color) },
                },
            };
            var headRow = new DockPanel();
            var ringFace = RingFace(p, 60, color, 4);
            DockPanel.SetDock(ringFace, Dock.Left);
            headRow.Children.Add(ringFace);
            headRow.Children.Add(new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { HomeText(p.DisplayName, 13.5, null, FontWeight.Bold), HomeText(PositionLine(p), 11, Muted), caLine } });
            var planRow = new DockPanel();
            var planText = HomeText(plan is null ? "Plan yok" : $"Plan {plan.Done}/{plan.Steps.Count}", 11, UiKit.Brush(plan is null ? "#FBBF24" : "#CFCAE6"), FontWeight.SemiBold);
            planText.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(planText, Dock.Right);
            planRow.Children.Add(planText);
            planRow.Children.Add(new Border { VerticalAlignment = VerticalAlignment.Center, Child = HomeBar(plan is null ? 0 : (double)plan.Done / plan.Steps.Count, color, 5) });
            int? openId = p.Id;
            var card = HomeCard(HomeClickable(new StackPanel { Spacing = 12, Children = { headRow, chips, planRow } }, () => ShowDevelopmentCenter(openId)), 16, 16);
            card.Margin = new Thickness(0, 0, i == 3 ? 0 : 14, 0);
            Grid.SetColumn(card, i);
            prospectGrid.Children.Add(card);
        }
        var toDev = new Button { Content = "Tümü →", Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = UiKit.Brush("#C4B5FD"), Padding = new Thickness(0) };
        toDev.Click += (_, _) => ShowDevelopmentCenter(null);
        var prospectHead = new DockPanel();
        DockPanel.SetDock(toDev, Dock.Right);
        prospectHead.Children.Add(toDev);
        prospectHead.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { HomeText("Yıldız adayları", 17, null, FontWeight.SemiBold), HomeText("yüzük, CA'nın PA'ya ne kadar yaklaştığını gösterir", 12, Muted) } });

        // ---- facilities strip ----
        int? Field(ClubField f) { try { return session.ClubFields.Read(club, f) is { } v ? (int)v : null; } catch (Exception) { return null; } }
        long? Money(ClubField f) { try { return session.ClubFields.Read(club, f); } catch (Exception) { return null; } }
        Control Facility(string label, ClubField field, string color)
        {
            var v = Field(field);
            return new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 28, 0),
                Children = { Ring(v is { } x ? x / 20.0 : 0, color, v is { } y ? $"{y}" : "?", 56), new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { HomeText(label, 12.5, null, FontWeight.SemiBold), HomeText(v is { } z ? $"{z} / 20" : "okunamadı", 11.5, Muted) } } },
            };
        }
        var facilities = HomeCard(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new Border { Margin = new Thickness(0, 0, 28, 0), VerticalAlignment = VerticalAlignment.Center, Child = HomeText("TESİSLER", 11, Muted, FontWeight.Bold) },
                Facility("Antrenman", ClubField.Training, "#60A5FA"),
                Facility("Altyapı Tesisi", ClubField.YouthFacilities, "#A78BFA"),
                Facility("Altyapı Antrenörlüğü", ClubField.YouthCoaching, "#C084FC"),
                Facility("Altyapı Alımı", ClubField.YouthRecruitment, "#FB923C"),
            },
        }, 20, 14);

        var left = new StackPanel { Children = { topRow, prospectHead, prospects.Count > 0 ? prospectGrid : new Border { Margin = new Thickness(0, 10, 0, 18), Child = HomeText("Kulübünde başka 21 yaş altı oyuncu yok.", 13, Muted) }, facilities } };

        // ---- today's queue ----
        var queue = new List<(string Title, string Sub, string Tag, string Color, Action? Open)>();
        foreach (var x in home)
        {
            var p = x.Player;
            if (PlanFor(p) is not { } plan || p.Id is not { } id) continue;
            if (FocusWarning(p, plan) is { } warning)
                queue.Add(($"{p.DisplayName} · {warning}", $"plan {plan.Done}/{plan.Steps.Count}", "Bekliyor", "#FBBF24", () => ShowDevelopmentCenter(id)));
            else if (Running(p) && plan.Done < plan.Steps.Count)
            {
                var step = plan.Steps[plan.Done];
                queue.Add(($"{p.DisplayName} · {StepLabel(step.Key)}{(step.Target > 0 ? $" → {step.Target}" : " +1")}", "sıradaki plan adımı", "Plan", "#A78BFA", () => ShowDevelopmentCenter(id)));
            }
            else if (plan.Done >= plan.Steps.Count && plan.TraitQueue.Any(t => !plan.TraitsGiven.Contains(t)))
                queue.Add(($"{p.DisplayName} · plan bitti", "sıradaki karakteristik: " + FocusName("T:" + plan.TraitQueue.First(t => !plan.TraitsGiven.Contains(t))), "Karakteristik", "#C4B5FD", () => ShowDevelopmentCenter(id)));
            else if (plan.Done >= plan.Steps.Count)
                queue.Add(($"{p.DisplayName} · plan tamamlandı", $"{plan.Steps.Count} adım bitti", "Tamam", "#4ADE80", () => ShowDevelopmentCenter(id)));
        }
        queue = [.. queue.OrderBy(q => q.Tag == "Plan" ? 1 : 0).Take(4)];
        foreach (var x in home.Where(x => x.Injury is not null).Take(2))
            queue.Add(($"{x.Player.DisplayName} sakat", x.Injury!, "Sakat", "#FB7185", null));
        foreach (var p in youth.Select(x => x.Player).Where(p => PlanFor(p) is null).OrderByDescending(p => p.PotentialAbility).Take(1))
        {
            int? pid = p.Id;
            queue.Add(($"{p.DisplayName} planı yok", $"PA {p.PotentialAbility} · Hızlı plan ile başlat", "Kur", "#FBBF24", () => ShowDevelopmentCenter(pid)));
        }
        if (expiring.Count > 0)
            queue.Add(($"{expiring.Count} sözleşme 6 ay içinde bitiyor", string.Join(", ", expiring.Take(3).Select(x => x.Player.DisplayName)), "Uyarı", "#FB7185", () => ShowManagerDesk()));
        foreach (var x in loaned.Where(x => x.Sharpness is < 60).Take(1))
            queue.Add(($"{x.Player.DisplayName} kiralıkta az oynuyor", $"maç formu %{x.Sharpness}", "Kiralık", "#FBBF24", () => ShowManagerDesk(3)));
        var queueList = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        if (queue.Count == 0) queueList.Children.Add(HomeText("Her şey yolunda: bekleyen iş yok.", 13, UiKit.Brush("#86EFAC")));
        int qi = 0;
        foreach (var q in queue.Take(6))
        {
            var dot = new Ellipse { Width = 10, Height = 10, Fill = UiKit.Brush(q.Color), Stroke = UiKit.Brush("#33" + q.Color.TrimStart('#')), StrokeThickness = 4, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 12, 0) };
            var tag = HomeChip(q.Tag, q.Color, "#55" + q.Color.TrimStart('#'));
            tag.Margin = new Thickness(8, 0, 0, 0);
            var row = new DockPanel();
            DockPanel.SetDock(dot, Dock.Left);
            DockPanel.SetDock(tag, Dock.Right);
            row.Children.Add(dot);
            row.Children.Add(tag);
            row.Children.Add(new StackPanel { Children = { HomeText(q.Title, 12.5, null, FontWeight.SemiBold), HomeText(q.Sub, 11.5, Muted) } });
            var action = q.Open;
            var item = HomeClickable(new Border { Padding = new Thickness(0, 9), BorderBrush = UiKit.Brush("#0FFFFFFF"), BorderThickness = new Thickness(0, qi++ == 0 ? 0 : 1, 0, 0), Background = Brushes.Transparent, Child = row }, () => action?.Invoke());
            queueList.Children.Add(item);
        }
        var queueHead = new DockPanel();
        var count = HomeChip(queue.Count.ToString(CultureInfo.InvariantCulture), "#D8CCFF");
        DockPanel.SetDock(count, Dock.Right);
        queueHead.Children.Add(count);
        queueHead.Children.Add(HomeText("Bugün sırada", 17, null, FontWeight.SemiBold));
        var queueCard = HomeCard(new StackPanel { Children = { queueHead, queueList } }, 20, 18);

        // ---- quick plan ----
        var templates = AllTemplates();
        var candidates = youth.Select(x => x.Player).OrderBy(p => PlanFor(p) is not null).ThenByDescending(p => p.PotentialAbility).ToList();
        if (candidates.Count == 0) candidates = [.. home.Select(x => x.Player).OrderByDescending(p => p.PotentialAbility)];
        int chosenTemplate = 0;
        var chipPanel = new WrapPanel();
        var chipButtons = new List<Button>();
        void PaintChips() { for (int k = 0; k < chipButtons.Count; k++) { chipButtons[k].Background = UiKit.Brush(k == chosenTemplate ? "#7C3AED" : "#10FFFFFF"); chipButtons[k].Foreground = k == chosenTemplate ? Brushes.White : UiKit.Brush("#CFCAE6"); } }
        for (int k = 0; k < Math.Min(6, templates.Count); k++)
        {
            int index = k;
            var chipButton = new Button { Content = templates[k].Name, FontSize = 11.5, Height = 28, Padding = new Thickness(11, 0), CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 6, 6), BorderThickness = new Thickness(0) };
            chipButton.Click += (_, _) => { chosenTemplate = index; PaintChips(); };
            chipButtons.Add(chipButton);
            chipPanel.Children.Add(chipButton);
        }
        PaintChips();
        var who = new ComboBox { ItemsSource = candidates.Select(p => $"{p.DisplayName} · {p.CurrentAbility}/{p.PotentialAbility}{(PlanFor(p) is null ? "" : " · planlı")}").ToList(), SelectedIndex = candidates.Count > 0 ? 0 : -1, HorizontalAlignment = HorizontalAlignment.Stretch, Height = 40 };
        var quickStatus = HomeText("", 11.5, Muted);
        quickStatus.TextWrapping = TextWrapping.Wrap;
        var startPlan = new Button { Content = "Planı başlat", Classes = { "accent" }, Height = 42, CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, IsEnabled = candidates.Count > 0 && templates.Count > 0 };
        startPlan.Click += async (_, _) =>
        {
            if (who.SelectedIndex < 0 || who.SelectedIndex >= candidates.Count || templates.Count == 0) return;
            var target = candidates[who.SelectedIndex];
            try
            {
                var player = backend.Session.Players.Reload(target.Address) is { } fresh && fresh.Id == target.Id ? fresh : target;
                if (player.Id is not { } id) { quickStatus.Text = "Oyuncunun ID'si okunamadı."; return; }
                var plan = PlanOf(id, player.DisplayName);
                plan.Steps.AddRange(ExpandTemplate(templates[chosenTemplate], 1, 0));
                await FocusStartAsync(player);
                SaveFocus();
                FocusSay($"{player.DisplayName}: {templates[chosenTemplate].Name} planı başladı.");
                ShowHomePanel();
            }
            catch (Exception ex) { quickStatus.Text = UserMessage.For(ex); }
        };
        var quickCard = HomeCard(new StackPanel { Spacing = 10, Children = { HomeText("Hızlı plan", 17, null, FontWeight.SemiBold), chipPanel, who, startPlan, quickStatus } }, 20, 18);

        // ---- money ----
        long? balance = Money(ClubField.Balance), transfer = Money(ClubField.TransferBudgetRemaining), transferSeason = Money(ClubField.TransferBudgetSeason), wageBudget = Money(ClubField.WageBudget), wageUsed = Money(ClubField.WageUsed);
        var moneyRows = new StackPanel { Spacing = 8, Children = { HomeText("KULÜP KASASI", 11, UiKit.Brush("#86EFAC"), FontWeight.Bold), HomeText(balance is { } b ? SaleMoney(b) : "okunamadı", 30, null, FontWeight.Bold) } };
        Control MoneyLine(string label, string value) { var d = new DockPanel(); var v = HomeText(value, 12, null, FontWeight.SemiBold); DockPanel.SetDock(v, Dock.Right); d.Children.Add(v); d.Children.Add(HomeText(label, 12, Muted)); return d; }
        if (transfer is { } t)
        {
            moneyRows.Children.Add(MoneyLine("Transfer bütçesi", SaleMoney(t)));
            moneyRows.Children.Add(HomeBar(transferSeason is { } ts and > 0 ? (double)t / ts : 1, "#4ADE80", 5));
        }
        if (wageBudget is { } wb && wb > 0)
        {
            moneyRows.Children.Add(MoneyLine("Maaş bütçesi · haftalık", wageUsed is { } wu ? $"{SaleMoney(wu)} / {SaleMoney(wb)}" : SaleMoney(wb)));
            if (wageUsed is { } used) moneyRows.Children.Add(HomeBar((double)used / wb, used > wb ? "#FB7185" : "#FBBF24", 5));
        }
        var moneyCard = new Border
        {
            CornerRadius = new CornerRadius(22), Padding = new Thickness(20, 18), BorderBrush = UiKit.Brush("#384ADE80"), BorderThickness = new Thickness(1),
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#1F4ADE80"), 0), new GradientStop(Color.Parse("#08FFFFFF"), 1) },
            },
            Child = moneyRows,
        };

        var right = new StackPanel { Spacing = 18, Children = { queueCard, quickCard, moneyCard } };
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,350") };
        left.Margin = new Thickness(0, 0, 18, 0);
        body.Children.Add(left);
        Grid.SetColumn(right, 1);
        body.Children.Add(right);

        var root = new DockPanel { Margin = new Thickness(8, 6, 8, 8) };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        return root;
    }

    static T Docked<T>(T control, Dock dock) where T : Control { DockPanel.SetDock(control, dock); return control; }
}
