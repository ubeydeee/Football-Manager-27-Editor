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

        // CA gained since each player's starting point on the squad board (set now for anyone without one).
        bool baselineAdded = false;
        int gain = 0;
        DateOnly? since = null;
        foreach (var x in squad)
        {
            if (x.Player.Id is not { } id) continue;
            if (!store.Baselines.ContainsKey(id)) { store.Baselines[id] = $"{Today(today)}|{x.Player.CurrentAbility}|{x.Player.PotentialAbility}"; baselineAdded = true; }
            var parts = store.Baselines[id].Split('|');
            if (parts.Length > 1 && int.TryParse(parts[1], out int start)) gain += Math.Max(0, x.Player.CurrentAbility - start);
            if (DateOnly.TryParseExact(parts[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && (since is null || d < since)) since = d;
        }
        if (baselineAdded) SaveFocus();
        double months = since is { } s0 ? Math.Max(1, (today.DayNumber - s0.DayNumber) / 30.4) : 1;
        int paLeft = home.Sum(x => Math.Max(0, x.Player.PotentialAbility - x.Player.CurrentAbility));
        int running = squad.Count(x => x.Player.Id is { } id && focusRunning.ContainsKey(id));
        FocusPlan? PlanFor(PlayerRecord p) => p.Id is { } id && store.Plans.TryGetValue(id, out var plan) && plan.Steps.Count > 0 ? plan : null;

        // ---- header ----
        var refresh = new Button { Content = "Yenile", Height = 44, Padding = new Thickness(18, 0), CornerRadius = new CornerRadius(14), Background = GlassStrong };
        refresh.Click += (_, _) => ShowHomePanel();
        var openDev = new Button { Content = "Gelişim Merkezi", Classes = { "accent" }, Height = 44, Padding = new Thickness(20, 0), CornerRadius = new CornerRadius(14), Margin = new Thickness(10, 0, 0, 0) };
        openDev.Click += (_, _) => ShowDevelopmentCenter(null);
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        var headRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { refresh, openDev } };
        DockPanel.SetDock(headRight, Dock.Right);
        header.Children.Add(headRight);
        var logoHost = new Border { Width = 58, Height = 58, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        void SetLogo(IReadOnlyList<ClubEntry> clubs) => logoHost.Child = ClubLogo(clubs.FirstOrDefault(c => c.Address == club)?.Id, clubName, 58);
        if (clubCache is { } cached) SetLogo(cached);
        else
        {
            var players = data.Players.ToArray();
            _ = Task.Run(() => session.LoadClubs(players)).ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully) Avalonia.Threading.Dispatcher.UIThread.Post(() => { clubCache ??= t.Result; SetLogo(t.Result); });
            });
        }
        DockPanel.SetDock(logoHost, Dock.Left);
        header.Children.Add(logoHost);
        header.Children.Add(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                HomeText($"{DateSetting.Format(today)} · {clubName}", 13, Muted),
                HomeText(greeting, 30, null, FontWeight.Bold),
            },
        });

        // ---- hero + KPIs ----
        var spark = new Polyline { Stroke = Brushes.White, StrokeThickness = 3, StrokeLineCap = PenLineCap.Round, Points = new Points { new Point(0, 56), new Point(30, 50), new Point(60, 44), new Point(90, 34), new Point(120, 30), new Point(150, 16), new Point(180, 8) }, Width = 180, Height = 64 };
        var heroBottom = new DockPanel();
        DockPanel.SetDock(spark, Dock.Right);
        spark.IsVisible = gain > 0;
        heroBottom.Children.Add(spark);
        heroBottom.Children.Add(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            Children =
            {
                new TextBlock { Inlines = new Avalonia.Controls.Documents.InlineCollection { new Avalonia.Controls.Documents.Run($"+{gain}") { FontSize = 54, FontWeight = FontWeight.ExtraBold }, new Avalonia.Controls.Documents.Run(" CA") { FontSize = 22, FontWeight = FontWeight.SemiBold } } },
                HomeText($"ayda ortalama +{gain / months:0.0} CA · PA'ya {paLeft} CA kaldı", 13, UiKit.Brush("#E4DCFF")),
            },
        });
        var heroTop = new DockPanel();
        var pill = new Border { Background = UiKit.Brush("#2EFFFFFF"), CornerRadius = new CornerRadius(20), Padding = new Thickness(10, 4), Child = HomeText($"{running} plan çalışıyor", 11.5, Brushes.White, FontWeight.SemiBold) };
        DockPanel.SetDock(pill, Dock.Right);
        heroTop.Children.Add(pill);
        heroTop.Children.Add(HomeText(since is { } s ? $"Kadronun kazancı · {DateSetting.Format(s)}'den beri" : "Kadronun kazancı", 13, UiKit.Brush("#E4DCFF")));
        var hero = new Border
        {
            CornerRadius = new CornerRadius(22), Padding = new Thickness(22, 20), Background = GlassGradient("#6D28D9", "#4338CA"), MinHeight = 150,
            Child = new DockPanel { Children = { heroTop, heroBottom } },
        };
        DockPanel.SetDock(heroTop, Dock.Top);

        var youth = squad.Where(x => x.Player.AgeOn(today) <= 21).ToList();
        var loaned = squad.Where(x => OnLoan(x.Player)).ToList();
        var expiring = home.Where(x => x.Player.Contract?.Expires is { } e && e.DayNumber - today.DayNumber is >= 0 and <= 183).ToList();
        Control Kpi(string label, string value, string sub, string icon, string color)
        {
            var iconBox = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(11), Background = UiKit.Brush("#14FFFFFF"), Child = IconPath(icon, UiKit.Brush(color), 18) };
            var top = new DockPanel();
            DockPanel.SetDock(iconBox, Dock.Right);
            top.Children.Add(iconBox);
            top.Children.Add(HomeText(label, 12.5, Muted));
            return GlassCard(new StackPanel { Spacing = 6, Children = { top, HomeText(value, 32, null, FontWeight.Bold), HomeText(sub, 12, UiKit.Brush(color)) } }, 18);
        }
        var kpis = new Grid { ColumnDefinitions = new ColumnDefinitions("1.55*,*,*,*"), Margin = new Thickness(0, 0, 0, 16) };
        void AddCol(Grid g, Control c, int col, bool last = false) { c.Margin = new Thickness(0, 0, last ? 0 : 16, 0); Grid.SetColumn(c, col); g.Children.Add(c); }
        AddCol(kpis, hero, 0);
        AddCol(kpis, Kpi("Genç yetenek (21 yaş altı)", youth.Count.ToString(CultureInfo.InvariantCulture), $"{youth.Count(x => PlanFor(x.Player) is not null)}'inin planı var", Icons.Star, "#C4B5FD"), 1);
        AddCol(kpis, Kpi("Kiralıkta", loaned.Count.ToString(CultureInfo.InvariantCulture), loaned.Count(x => x.Sharpness is < 60) is var low and > 0 ? $"{low} oyuncu az oynuyor olabilir" : "sorun görünmüyor", Icons.Swap, "#FBBF24"), 2);
        AddCol(kpis, Kpi("Sözleşmesi 6 ayda biten", expiring.Count.ToString(CultureInfo.InvariantCulture), expiring.Count > 0 ? string.Join(", ", expiring.Take(2).Select(x => x.Player.DisplayName)) : "yok", Icons.Doc, "#FB7185"), 3, true);

        // ---- star candidates ----
        var starsGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), Margin = new Thickness(0, 14, 0, 0) };
        var stars = youth.OrderByDescending(x => x.Player.PotentialAbility).ThenByDescending(x => x.Player.CurrentAbility).Take(4).ToList();
        string[] attributeNames = [.. DevTechnical, .. DevMental, .. DevPhysical];
        for (int i = 0; i < stars.Count; i++)
        {
            var p = stars[i].Player;
            var plan = PlanFor(p);
            var role = BestRoleOf(p, null);
            var tops = attributeNames.Where(n => n is not ("LeftFoot" or "RightFoot"))
                .Select(n => (Name: FocusName("A:" + n), Value: p.Attribute(Enum.Parse<PlayerAttribute>(n))))
                .OrderByDescending(a => a.Value).Take(3).ToList();
            var attrRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
            for (int k = 0; k < tops.Count; k++)
            {
                var cell = new Border
                {
                    CornerRadius = new CornerRadius(10), Background = UiKit.Brush("#0DFFFFFF"), Padding = new Thickness(2, 6), Margin = new Thickness(k == 0 ? 0 : 3, 0, k == 2 ? 0 : 3, 0),
                    Child = new StackPanel { Children = { new TextBlock { Text = tops[k].Value.ToString(CultureInfo.InvariantCulture), FontWeight = FontWeight.Bold, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center }, new TextBlock { Text = tops[k].Name, FontSize = 10.5, Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis } } },
                };
                Grid.SetColumn(cell, k);
                attrRow.Children.Add(cell);
            }
            double share = p.PotentialAbility > 0 ? (double)p.CurrentAbility / p.PotentialAbility : 0;
            var bar = new Grid { Height = 6 };
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = UiKit.Brush("#16FFFFFF") });
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = GlassGradient("#7C3AED", "#60A5FA"), HorizontalAlignment = HorizontalAlignment.Left, Width = 150 * share });
            string state = plan is null ? "Plan yok · kur" : $"Plan {plan.Done}/{plan.Steps.Count}" + (p.Id is { } pid && focusRunning.ContainsKey(pid) ? " · çalışıyor" : "");
            var open = new Button
            {
                Background = Brushes.Transparent, Padding = new Thickness(0), BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Height = double.NaN, VerticalAlignment = VerticalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
                Content = new StackPanel
                {
                    Spacing = 7,
                    Children =
                    {
                        new Border { HorizontalAlignment = HorizontalAlignment.Center, Child = Face(p, 76, plan is null ? "#FBBF24" : "#7C3AED", plan is null ? "#FB923C" : "#60A5FA") },
                        new TextBlock { Text = p.DisplayName, FontWeight = FontWeight.Bold, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = $"{p.AgeOn(today)} · {PositionTr(BestPosition(p))} · {p.NationalityName}", FontSize = 11.5, Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
                        new Border { HorizontalAlignment = HorizontalAlignment.Center, CornerRadius = new CornerRadius(20), Background = UiKit.Brush("#2E7C3AED"), Padding = new Thickness(10, 4), Child = new TextBlock { Text = $"{role.Name.Split(" (")[0]} · {role.Score:0}", FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = UiKit.Brush("#D8CCFF"), TextTrimming = TextTrimming.CharacterEllipsis } },
                        attrRow,
                        new TextBlock { Inlines = new Avalonia.Controls.Documents.InlineCollection { new Avalonia.Controls.Documents.Run(p.CurrentAbility.ToString(CultureInfo.InvariantCulture)) { FontSize = 22, FontWeight = FontWeight.Bold }, new Avalonia.Controls.Documents.Run($"  → {p.PotentialAbility}") { Foreground = Muted } }, HorizontalAlignment = HorizontalAlignment.Center },
                        new Border { Width = 150, Child = bar, HorizontalAlignment = HorizontalAlignment.Center },
                        new TextBlock { Text = state, FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = UiKit.Brush(plan is null ? "#FBBF24" : "#86EFAC"), HorizontalAlignment = HorizontalAlignment.Center },
                    },
                },
            };
            int? openId = p.Id;
            open.Click += (_, _) => ShowDevelopmentCenter(openId);
            var card = new Border { CornerRadius = new CornerRadius(18), Background = UiKit.Brush("#0AFFFFFF"), BorderBrush = UiKit.Brush("#12FFFFFF"), BorderThickness = new Thickness(1), Padding = new Thickness(12, 16), Child = open };
            AddCol(starsGrid, card, i, i == 3);
        }
        var starsHead = new DockPanel();
        starsHead.Children.Add(HomeText("Yıldız adayları", 17, null, FontWeight.SemiBold));
        var starsBody = new DockPanel();
        DockPanel.SetDock(starsHead, Dock.Top);
        starsBody.Children.Add(starsHead);
        starsBody.Children.Add(stars.Count > 0 ? starsGrid : HomeText("Kulübünde 21 yaş altı oyuncu yok.", 13, Muted));
        var starsCard = GlassCard(starsBody, 20);

        // ---- today's queue ----
        var queue = new List<(string Title, string Sub, string Tag, string Icon, string Color, Action? Open)>();
        foreach (var x in home)
        {
            var p = x.Player;
            if (PlanFor(p) is not { } plan || p.Id is not { } id) continue;
            if (FocusWarning(p, plan) is { } warning)
                queue.Add(($"{p.DisplayName} · {warning}", $"plan {plan.Done}/{plan.Steps.Count}", "Bekliyor", Icons.Shield, "#FBBF24", () => ShowDevelopmentCenter(id)));
            else if (focusRunning.ContainsKey(id) && plan.Done < plan.Steps.Count)
            {
                var step = plan.Steps[plan.Done];
                queue.Add(($"{p.DisplayName} · {FocusName(step.Key).Replace("Mevki: ", "")}{(step.Target > 0 ? $" → {step.Target}" : " +1")}", "sıradaki plan adımı", "Çalışıyor", Icons.Up, "#86EFAC", () => ShowDevelopmentCenter(id)));
            }
            else if (plan.Done >= plan.Steps.Count && plan.TraitQueue.Any(t => !plan.TraitsGiven.Contains(t)))
                queue.Add(($"{p.DisplayName} · plan bitti", "sıradaki karakteristik: " + FocusName("T:" + plan.TraitQueue.First(t => !plan.TraitsGiven.Contains(t))), "Karakteristik", Icons.Star, "#C4B5FD", () => ShowDevelopmentCenter(id)));
        }
        queue = [.. queue.OrderBy(q => q.Tag == "Çalışıyor" ? 1 : 0).Take(4)];
        foreach (var x in home.Where(x => x.Injury is not null).Take(1))
            queue.Add(($"{x.Player.DisplayName} sakat", x.Injury!, "Sakat", Icons.Heart, "#FB7185", null));
        if (expiring.Count > 0)
            queue.Add(($"{expiring.Count} sözleşme 6 ay içinde bitiyor", string.Join(", ", expiring.Take(3).Select(x => x.Player.DisplayName)), "Uyarı", Icons.Doc, "#FB7185", () => ShowManagerDesk()));
        foreach (var x in loaned.Where(x => x.Sharpness is < 60).Take(1))
            queue.Add(($"{x.Player.DisplayName} kiralıkta az oynuyor", $"maç formu %{x.Sharpness}", "Kiralık", Icons.Bell, "#FBBF24", () => ShowManagerDesk(3)));
        var queueList = new StackPanel { Spacing = 8, Margin = new Thickness(0, 14, 0, 0) };
        if (queue.Count == 0) queueList.Children.Add(HomeText("Her şey yolunda: bekleyen iş yok.", 13, UiKit.Brush("#86EFAC")));
        foreach (var q in queue.Take(6))
        {
            var iconBox = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(11), Background = UiKit.Brush("#14FFFFFF"), Child = IconPath(q.Icon, UiKit.Brush(q.Color), 18) };
            var tag = HomeText(q.Tag, 12, UiKit.Brush(q.Color), FontWeight.SemiBold);
            var row = new DockPanel();
            DockPanel.SetDock(iconBox, Dock.Left);
            DockPanel.SetDock(tag, Dock.Right);
            row.Children.Add(iconBox);
            row.Children.Add(tag);
            row.Children.Add(new StackPanel { Margin = new Thickness(12, 0), VerticalAlignment = VerticalAlignment.Center, Children = { HomeText(q.Title, 13, null, FontWeight.SemiBold), HomeText(q.Sub, 11.5, Muted) } });
            var item = new Button { Background = UiKit.Brush("#09FFFFFF"), CornerRadius = new CornerRadius(14), Padding = new Thickness(10, 8), Height = double.NaN, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, BorderThickness = new Thickness(0), Content = row };
            var action = q.Open;
            item.Click += (_, _) => action?.Invoke();
            queueList.Children.Add(item);
        }
        var toDev = new Button { Content = "Gelişim Merkezi →", Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = UiKit.Brush("#C4B5FD"), Padding = new Thickness(0) };
        toDev.Click += (_, _) => ShowDevelopmentCenter(null);
        var queueHead = new DockPanel();
        DockPanel.SetDock(toDev, Dock.Right);
        queueHead.Children.Add(toDev);
        queueHead.Children.Add(HomeText("Bugün sırada", 17, null, FontWeight.SemiBold));
        var queueBody = new DockPanel();
        DockPanel.SetDock(queueHead, Dock.Top);
        queueBody.Children.Add(queueHead);
        queueBody.Children.Add(new ScrollViewer { Content = queueList });
        var queueCard = GlassCard(queueBody, 20);

        var middle = new Grid { ColumnDefinitions = new ColumnDefinitions("1.35*,*"), Margin = new Thickness(0, 0, 0, 16) };
        AddCol(middle, starsCard, 0);
        AddCol(middle, queueCard, 1, true);

        // ---- facilities and money ----
        int? Field(ClubField f) { try { return session.ClubFields.Read(club, f) is { } v ? (int)v : null; } catch (Exception) { return null; } }
        long? Money(ClubField f) { try { return session.ClubFields.Read(club, f); } catch (Exception) { return null; } }
        Control Facility(string label, ClubField field, string color)
        {
            var v = Field(field);
            var ring = Ring(v is { } x ? x / 20.0 : 0, color, v is { } y ? $"{y}" : "?", 62);
            var text = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { HomeText(label, 13, null, FontWeight.SemiBold), HomeText(v is { } z ? $"{z} / 20" : "okunamadı", 11.5, Muted) } };
            return GlassCard(new StackPanel { Orientation = Orientation.Horizontal, Children = { ring, text } }, 16, 20);
        }
        long? balance = Money(ClubField.Balance), budget = Money(ClubField.TransferBudgetRemaining);
        var moneyCard = GlassCard(new StackPanel
        {
            Spacing = 4, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                HomeText("Kulüp kasası", 12.5, Muted),
                HomeText(balance is { } b ? SaleMoney(b) : "?", 24, null, FontWeight.Bold),
                HomeText(budget is { } t ? $"Transfer bütçesi {SaleMoney(t)}" : "Transfer bütçesi okunamadı", 12, UiKit.Brush("#86EFAC")),
            },
        }, 16, 20);
        var bottom = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,1.2*") };
        AddCol(bottom, Facility("Antrenman tesisi", ClubField.Training, "#A78BFA"), 0);
        AddCol(bottom, Facility("Altyapı tesisi", ClubField.YouthFacilities, "#60A5FA"), 1);
        AddCol(bottom, Facility("Altyapı antrenörlüğü", ClubField.YouthCoaching, "#4ADE80"), 2);
        AddCol(bottom, Facility("Altyapı oyuncu alımı", ClubField.YouthRecruitment, "#FBBF24"), 3);
        AddCol(bottom, moneyCard, 4, true);

        var root = new DockPanel { Margin = new Thickness(8, 6, 8, 0) };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(kpis, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(kpis);
        root.Children.Add(bottom);
        root.Children.Add(middle);
        return root;
    }
}
