using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace Fm27Editor.App;

/// <summary>
/// The modern shell (owner's design draft F, 15-12-2026): a floating icon menu on the left and one page at a time on the right.
/// The editor itself is one page; Ana Panel and the centers (Gelişim, Personel, Satış, Kiralama, Menajer Masası) are pages
/// instead of separate windows. A page is built when first opened and kept until a new save is loaded.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>One page in the shell. It offers the little a center needs from its old window: Activate, Close and Closed.</summary>
    sealed class AppPage(MainWindow owner, string key, Control view)
    {
        public string Key { get; } = key;
        public Control View { get; } = view;
        public event EventHandler? Closed;
        public void Activate() => owner.NavigateTo(Key);

        public void Close()
        {
            if (owner.pages.TryGetValue(Key, out var current) && ReferenceEquals(current, this))
            {
                owner.pages.Remove(Key);
                owner.pageHost?.Children.Remove(View);
                if (owner.currentPage == Key) owner.NavigateTo(EditorPage);
            }
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }

    const string EditorPage = "editor", HomePage = "home", DevPage = "dev", StaffPage = "staff", SalesPage = "sales",
        LoansPage = "loans", DeskPage = "desk", ScoutPage = "scout";

    readonly Dictionary<string, AppPage> pages = [];
    Grid? pageHost;
    string currentPage = EditorPage;
    readonly Dictionary<string, (Button Button, Path Icon, TextBlock Label)> navButtons = [];

    // The modern look's glass: a faint white over the violet page, and a slightly stronger line around it.
    static readonly IBrush Glass = UiKit.Brush("#0BFFFFFF");
    static readonly IBrush GlassStrong = UiKit.Brush("#12FFFFFF");
    static readonly IBrush GlassBorder = UiKit.Brush("#16FFFFFF");
    static readonly IBrush Muted = UiKit.Brush("#94A3B8");

    static class Icons
    {
        public const string Home = "M3,11 L12,3 L21,11 L21,21 L15,21 L15,15 L9,15 L9,21 L3,21 Z";
        public const string Up = "M4,18 L10,12 L14,16 L20,8 M14,8 L20,8 L20,14";
        public const string Team = "M9,5 A3,3 0 1 1 9,11 A3,3 0 1 1 9,5 M3,20 C3,17 6,15 9,15 C12,15 15,17 15,20 M17,5 A3,3 0 0 1 17,11 M16,15 C19,15 21,17 21,20";
        public const string Tag = "M3,12 L3,3 L12,3 L21,12 L12,21 Z M7,7 L8,7";
        public const string Swap = "M7,7 L20,7 M16,3 L20,7 L16,11 M17,17 L4,17 M8,13 L4,17 L8,21";
        public const string Desk = "M4,5 L20,5 L20,16 L4,16 Z M8,20 L16,20 M12,16 L12,20";
        public const string User = "M12,4 A4,4 0 1 1 12,12 A4,4 0 1 1 12,4 M4,21 C4,17 8,15 12,15 C16,15 20,17 20,21";
        public const string Gear = "M12,9 A3,3 0 1 1 12,15 A3,3 0 1 1 12,9 M12,2 L12,5 M12,19 L12,22 M2,12 L5,12 M19,12 L22,12 M5,5 L7,7 M17,17 L19,19 M5,19 L7,17 M17,7 L19,5";
        public const string Star = "M12,3 L14.7,8.6 L20.8,9.5 L16.4,13.8 L17.4,19.9 L12,17 L6.6,19.9 L7.6,13.8 L3.2,9.5 L9.3,8.6 Z";
        public const string Shield = "M12,3 L20,6 L20,12 C20,17 16.5,20 12,21 C7.5,20 4,17 4,12 L4,6 Z";
        public const string Doc = "M6,3 L15,3 L19,7 L19,21 L6,21 Z M9,12 L15,12 M9,16 L15,16";
        public const string Bell = "M6,16 L6,11 C6,7.7 8.7,5 12,5 C15.3,5 18,7.7 18,11 L18,16 L20,18 L4,18 Z M10,21 L14,21";
        public const string Plus = "M12,5 L12,19 M5,12 L19,12";
        public const string Heart = "M12,20 C5,15 3,12 3,8.5 C3,6 5,4 7.5,4 C9.5,4 11,5.5 12,7 C13,5.5 14.5,4 16.5,4 C19,4 21,6 21,8.5 C21,12 19,15 12,20 Z";
        public const string Search = "M11,4 A7,7 0 1 1 11,18 A7,7 0 1 1 11,4 M21,21 L16,16";
        public const string Scope = "M11,4 A7,7 0 1 1 11,18 A7,7 0 1 1 11,4 M21,21 L16,16 M11,8 L11,14 M8,11 L14,11";
        public const string Refresh = "M20,11 A8,8 0 1 0 17.7,16.7 M20,4 L20,11 L13,11";
    }

    /// <summary>A line icon drawn in a 24×24 box, as in the design.</summary>
    static Path IconPath(string data, IBrush stroke, double size = 22) => new()
    {
        Data = Geometry.Parse(data), Stroke = stroke, StrokeThickness = 1.8, StrokeLineCap = PenLineCap.Round,
        StrokeJoin = PenLineJoin.Round, Width = size, Height = size, Stretch = Stretch.Uniform,
    };

    static Border GlassCard(Control child, double padding = 18, double radius = 22) => new()
    {
        Background = Glass, BorderBrush = GlassBorder, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(radius),
        Padding = new Thickness(padding), Child = child,
    };

    static IBrush GlassGradient(string from, string to)
    {
        Color C(string hex) => AppTheme.Resolve(Color.Parse(hex), AppTheme.Mode);
        return new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(C(from), 0), new GradientStop(C(to), 1) },
        };
    }

    static Border Glow(string hex, double alpha, double size, HorizontalAlignment h, VerticalAlignment v, Thickness margin)
    {
        var c = Color.Parse(hex);
        return new Border
        {
            Width = size, Height = size, HorizontalAlignment = h, VerticalAlignment = v, Margin = margin, IsHitTestVisible = false,
            Background = new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop(Color.FromArgb((byte)(alpha * 255), c.R, c.G, c.B), 0),
                    new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1),
                },
            },
        };
    }

    /// <summary>Wraps the editor's own screens and puts the menu and the page host around them.</summary>
    Control BuildModernShell(Control editor)
    {
        loanCheck = p =>
        {
            // No save loaded, or the loan cannot be read: the team check alone decides, as before.
            if (backend.Data is null) return true;
            try { return backend.Session.ReadLoan(p) is not null; }
            catch (Exception) { return true; }
        };
        pageHost = new Grid();
        var editorFrame = new Border
        {
            Margin = new Thickness(0, 14, 14, 14), CornerRadius = new CornerRadius(18), ClipToBounds = true,
            BorderBrush = GlassBorder, BorderThickness = new Thickness(1), Child = editor,
        };
        pages[EditorPage] = new AppPage(this, EditorPage, editorFrame);

        pageHost.Children.Add(editorFrame);

        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Background = UiKit.WindowBg, ClipToBounds = true };
        var glowTop = Glow("#7C3AED", AppTheme.Mode == ThemeMode.Dark ? .38 : 0, 900, HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, -450, -260, 0));
        var glowBottom = Glow("#2563EB", AppTheme.Mode == ThemeMode.Dark ? .24 : 0, 760, HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(260, 0, 0, -480));
        Grid.SetColumnSpan(glowTop, 2); Grid.SetColumnSpan(glowBottom, 2);
        root.Children.Add(glowTop);
        root.Children.Add(glowBottom);
        var sidebar = BuildSidebar();
        root.Children.Add(sidebar);
        Grid.SetColumn(pageHost, 1);
        root.Children.Add(pageHost);
        NavigateTo(EditorPage);
        return root;
    }

    Control BuildSidebar()
    {
        var nav = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        void Item(string key, string label, string icon, Action open)
        {
            var path = IconPath(icon, Muted);
            var text = new TextBlock { Text = label, FontSize = 10.5, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Muted };
            var button = new Button
            {
                Width = 62, Height = 60, Padding = new Thickness(0), CornerRadius = new CornerRadius(16), Background = Brushes.Transparent,
                BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Content = new StackPanel { Spacing = 4, Children = { path, text } },
            };
            ToolTip.SetTip(button, label);
            button.Click += (_, _) =>
            {
                try
                {
                    if (key == EditorPage) open();
                    else if (pages.ContainsKey(key)) NavigateTo(key);
                    else open();
                }
                catch (Exception ex) { FocusSay($"{label}: {UserMessage.For(ex)}"); }
            };
            navButtons[key] = (button, path, text);
            nav.Children.Add(button);
        }
        Item(HomePage, "Panel", Icons.Home, ShowHomePanel);
        Item(DevPage, "Gelişim", Icons.Up, () => ShowDevelopmentCenter(null));
        Item(StaffPage, "Personel", Icons.Team, ShowStaffCenter);
        Item(SalesPage, "Satış", Icons.Tag, ShowSalesCenter);
        Item(LoansPage, "Kiralık", Icons.Swap, ShowLoanCenter);
        Item(DeskPage, "Masa", Icons.Desk, () => ShowManagerDesk());
        Item(ScoutPage, "Gözlem", Icons.Scope, ShowScoutPage);
        Item(EditorPage, "Kulübüm", Icons.Shield, OpenMyClubPage);

        var settings = new Button
        {
            Width = 62, Height = 56, Padding = new Thickness(0), CornerRadius = new CornerRadius(16), Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center,
            Content = new StackPanel { Spacing = 4, Children = { IconPath(Icons.Gear, Muted), new TextBlock { Text = "Ayarlar", FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Center } } },
        };
        ToolTip.SetTip(settings, "Kariyer planı ayarları");
        settings.Click += (_, _) => ShowFocusSettings();

        var logo = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 22),
            Children =
            {
                new TextBlock { Text = "FM", FontSize = 21, FontWeight = FontWeight.ExtraBold, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = "27", FontSize = 21, FontWeight = FontWeight.ExtraBold, Foreground = UiKit.Brush("#A78BFA"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -6, 0, 0) },
            },
        };
        var dock = new DockPanel();
        DockPanel.SetDock(logo, Dock.Top);
        DockPanel.SetDock(settings, Dock.Bottom);
        dock.Children.Add(logo);
        dock.Children.Add(settings);
        dock.Children.Add(nav);
        return new Border
        {
            Width = 88, Margin = new Thickness(14), Padding = new Thickness(0, 18), CornerRadius = new CornerRadius(24),
            Background = Glass, BorderBrush = GlassBorder, BorderThickness = new Thickness(1), Child = dock,
        };
    }

    Control? editorModuleRow, editorEntityRow;

    /// <summary>Kulübüm: the editor page showing only the user's club; the other editor screens are hidden.</summary>
    async void OpenMyClubPage()
    {
        // The club screen alone: the module row (Players, Clubs, Staff…) and the open tabs are hidden.
        if (editorModuleRow is not null) editorModuleRow.IsVisible = false;
        if (editorEntityRow is not null) editorEntityRow.IsVisible = false;
        NavigateTo(EditorPage);
        if (backend.Data is null) { status.Text = Loc.S("Load game first"); return; }
        if (MyClubAddress() is not { } club) { status.Text = "Menajerinin kulübü bulunamadı."; return; }
        if (selectedClub?.Address == club && clubsActive) return;
        try { await OpenPlayerClubAsync(club); }
        catch (Exception ex) { status.Text = UserMessage.For(ex); }
    }

    void NavigateTo(string key)
    {
        if (!pages.ContainsKey(key)) key = EditorPage;
        currentPage = key;
        foreach (var page in pages.Values) page.View.IsVisible = page.Key == key;
        foreach (var (navKey, (button, icon, label)) in navButtons)
        {
            bool on = navKey == key;
            button.Background = on ? UiKit.Accent : Brushes.Transparent;
            icon.Stroke = on ? Brushes.White : Muted;
            label.Foreground = on ? Brushes.White : Muted;
        }
    }

    /// <summary>Shows a center as a page; a page already open under the same key is closed first.</summary>
    AppPage OpenPage(string key, Control content)
    {
        if (pages.TryGetValue(key, out var old)) old.Close();
        var frame = new Border { Margin = new Thickness(0, 14, 14, 14), Child = content };
        var page = new AppPage(this, key, frame);
        pages[key] = page;
        pageHost?.Children.Add(frame);
        NavigateTo(key);
        return page;
    }

    /// <summary>After Load Game every page holds the old save's data: close them so they are built again when opened.</summary>
    void ClosePagesForNewData()
    {
        foreach (var key in pages.Keys.Where(k => k != EditorPage).ToList())
            pages[key].Close();
    }
}
