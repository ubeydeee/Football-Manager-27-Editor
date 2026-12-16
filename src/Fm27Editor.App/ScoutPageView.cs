using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>
/// Gözlem (design draft G): every player of the save in one list, like Genie Scout. Tabs for bargains, the transfer and
/// loan lists, ending contracts, free players and the shortlist; filters for age, position, CA/PA and price; an attribute
/// picker with at-least / at-most / between bounds; and a profile panel with the transfer facts. Read-only: it never writes.
/// The search itself is <see cref="ScoutEngine"/>, shared with the separate FM27 Scout window and its shortlist file.
/// </summary>
public sealed partial class MainWindow
{
    enum ScoutTab { All, Bargains, TransferList, LoanList, Expiring, Free, Shortlist }

    /// <summary>One attribute bound from the picker: the value must lie between Min and Max (both 1-20, inclusive).</summary>
    sealed record ScoutRule(string Key, int Min, int Max)
    {
        public string Text => Min <= 1 ? $"≤ {Max}" : Max >= 20 ? $"≥ {Min}" : $"{Min} – {Max}";
    }

    /// <summary>The page's filters; kept while the editor runs so a rebuilt page opens where the user left it.</summary>
    sealed class ScoutPageState
    {
        public ScoutTab Tab = ScoutTab.Bargains;
        public string Name = "";
        public int MinAge = 15, MaxAge = 45, MinCa, MinPa;
        public int Position;
        public double MaxPriceMillions;
        public bool HideMine = true, HideLoaned = true, HideAgreed = true;
        public List<ScoutRule> Rules = [];
        public int Sort, MinMinutes;
        /// <summary>Column the user clicked to sort by (-1: none) and its direction.</summary>
        public int Column = -1;
        public bool Ascending = true;
        public int? SelectedId;
    }

    readonly ScoutPageState scoutState = new();
    Dictionary<int, string>? scoutAgreed;
    CancellationTokenSource? scoutCts;

    static string ScoutFile => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fm27Editor", "scout.json");

    /// <summary>The FM27 Scout shortlist (scout.json), shared with the Scout window; other keys of the file are kept as they are.</summary>
    static HashSet<int> ReadScoutShortlist()
    {
        try
        {
            if (!File.Exists(ScoutFile)) return [];
            if (JsonNode.Parse(File.ReadAllText(ScoutFile)) is JsonObject o && o["Shortlist"] is JsonArray a)
                return a.Select(x => x?.GetValue<int>() ?? 0).Where(x => x != 0).ToHashSet();
        }
        catch (Exception) { }
        return [];
    }

    static void WriteScoutShortlist(HashSet<int> ids)
    {
        JsonObject root;
        if (File.Exists(ScoutFile))
            root = JsonNode.Parse(File.ReadAllText(ScoutFile)) as JsonObject ?? throw new InvalidDataException($"{ScoutFile} okunamadı");
        else root = new JsonObject();
        root["Shortlist"] = new JsonArray(ids.OrderBy(x => x).Select(x => (JsonNode)JsonValue.Create(x)).ToArray());
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ScoutFile)!);
        string temp = ScoutFile + ".tmp";
        File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, ScoutFile, true);
    }

    ScoutContract? ReadScoutContract(PlayerRecord p)
    {
        if (backend.Data is null || p.Club is null || p.Contract is null) return null;
        var s = backend.Session;
        ScoutContract? contract;
        try { contract = s.Contracts.Read(p) is { } d ? new ScoutContract(d.Transfer, d.Loan, d.Terms) : null; }
        catch (Exception) { return null; }
        if (contract is null || !OnLoan(p)) return contract;
        try
        {
            var loan = s.ReadCurrentLoan(p);
            return loan is { Status: CurrentLoanStatus.Present, Amounts.AgreedPrice: > 0 } ? contract with { LoanOption = loan.Amounts!.AgreedPrice } : contract;
        }
        catch (Exception) { return contract; }
    }

    Dictionary<int, string> ReadScoutAgreed(IReadOnlyList<PlayerRecord> players)
    {
        var result = new Dictionary<int, string>();
        try
        {
            foreach (var (p, transfer) in backend.Session.FutureTransfers.ReadAll(players))
                if (p.Id is { } id)
                    result[id] = $"{(string.IsNullOrWhiteSpace(transfer.Offer.To) ? "Başka kulüple" : transfer.Offer.To + " ile")} anlaştı, {DateSetting.Format(transfer.Date)} tarihinde gidecek";
        }
        catch (Exception) { }
        return result;
    }

    static readonly (string Group, string[] Keys)[] ScoutAttributeGroups =
    [
        ("Teknik", ["A:Corners", "A:Crossing", "A:Dribbling", "A:Finishing", "A:FirstTouch", "A:FreeKicks", "A:Heading", "A:LongShots", "A:LongThrows", "A:Marking", "A:Passing", "A:PenaltyTaking", "A:Tackling", "A:Technique"]),
        ("Zihinsel", ["A:Aggression", "A:Anticipation", "A:Bravery", "A:Composure", "A:Concentration", "A:Decisions", "A:Determination", "A:Flair", "A:Leadership", "A:OffTheBall", "A:Positioning", "A:Teamwork", "A:Vision", "A:WorkRate"]),
        ("Fiziksel", ["A:Acceleration", "A:Agility", "A:Balance", "A:JumpingReach", "A:NaturalFitness", "A:Pace", "A:Stamina", "A:Strength", "A:LeftFoot", "A:RightFoot"]),
        ("Gizli ve kişilik", ["A:Consistency", "A:Dirtiness", "A:ImportantMatches", "A:InjuryProneness", "A:Versatility", "P:Adaptability", "P:Ambition", "P:Controversy", "P:Loyalty", "P:Pressure", "P:Professionalism", "P:Sportsmanship", "P:Temperament"]),
        ("Kaleci", ["A:AerialReach", "A:CommandOfArea", "A:Communication", "A:Eccentricity", "A:Handling", "A:Kicking", "A:OneOnOnes", "A:Reflexes", "A:RushingOut", "A:TendencyToPunch", "A:Throwing"]),
    ];

    static readonly (string Name, ScoutRule[] Rules)[] ScoutPresets =
    [
        ("Hızlı forvet", [new("A:Acceleration", 15, 20), new("A:Pace", 15, 20), new("A:Finishing", 13, 20)]),
        ("Hava hakimi stoper", [new("A:Heading", 15, 20), new("A:JumpingReach", 15, 20), new("A:Strength", 14, 20), new("A:Marking", 13, 20)]),
        ("Oyun kurucu", [new("A:Passing", 15, 20), new("A:Vision", 15, 20), new("A:Technique", 14, 20), new("A:Decisions", 13, 20)]),
        ("Sağlam karakter", [new("P:Professionalism", 15, 20), new("A:Determination", 15, 20), new("A:InjuryProneness", 1, 8)]),
    ];

    /// <summary>Short Turkish name of a stat key, without the "Kaleci: " / "Gizli: " group prefix and the worse-when-higher note.</summary>
    static string ScoutStatName(string key)
    {
        string name = FocusName(key);
        int colon = name.IndexOf(": ", StringComparison.Ordinal);
        if (colon > 0) name = name[(colon + 2)..];
        int paren = name.IndexOf(" (", StringComparison.Ordinal);
        return paren > 0 ? name[..paren] : name;
    }

    void ShowScoutPage()
    {
        Control content;
        try { content = BuildScoutPage(); }
        catch (Exception ex) { content = HomeMessage("Gözlem açılamadı", UserMessage.For(ex)); }
        OpenPage(ScoutPage, content);
    }

    Control BuildScoutPage()
    {
        if (backend.Data is not { } data) return HomeMessage("Gözlem", "Oyunu aç, kariyerini yükle ve Load Game'e bas. Gözlem kayıttaki bütün oyuncuları burada listeler.");
        var session = backend.Session;
        var st = scoutState;
        var today = session.ReadGameDate() ?? DateOnly.FromDateTime(DateTime.Today);
        var all = data.Players.ToArray();
        ulong? myClub = MyClubAddress();
        Gender? myGender = myClub is { } mc ? all.FirstOrDefault(p => p.Club?.Address == mc)?.Gender : null;
        var shortlist = ReadScoutShortlist();
        // Season statistics (all competitive games), read once per player while the page is open; null = no games this season.
        var statsReader = session.PlayerStats;
        var statsCache = new Dictionary<ulong, PlayerSeasonStats?>();
        bool fillingList = false;
        var nameOrder = new Dictionary<ulong, int>();
        {
            int n = 0;
            foreach (var p in all.OrderBy(p => p.DisplayName, StringComparer.Create(Loc.FormatCulture, true))) nameOrder.TryAdd(p.Address, n++);
        }
        PlayerSeasonStats? StatsOf(PlayerRecord p)
        {
            if (!statsReader.Available) return null;
            lock (statsCache)
            {
                if (statsCache.TryGetValue(p.Address, out var known)) return known;
                PlayerSeasonStats? read = null;
                try { read = statsReader.Read(p, StatsScope.Competitive); } catch (Exception) { }
                statsCache[p.Address] = read;
                return read;
            }
        }
        long? budget = null;
        if (myClub is { } club) try { budget = session.ClubFields.Read(club, ClubField.TransferBudgetRemaining); } catch (Exception) { }

        // Club logos need the clubs' IDs; the club list is read once in the background.
        Dictionary<ulong, int> clubIds = clubCache is { } cached ? cached.Where(c => c.Id is not null).GroupBy(c => c.Address).ToDictionary(g => g.Key, g => g.First().Id!.Value) : [];
        Control Crest(PlayerRecord p, double size)
        {
            if (p.Club is null) return new Border { Width = size, Height = size };
            return ClubLogo(clubIds.TryGetValue(p.Club.Address, out int id) ? id : null, p.ClubName, size);
        }

        // ---- header ----
        var status = HomeText("", 12.5, Muted);
        var nameBox = new TextBox { Text = st.Name, Watermark = "Ad, kulüp ya da uyruk", Width = 320, Height = 44, CornerRadius = new CornerRadius(14), VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(14, 0) };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(nameBox, Dock.Right);
        header.Children.Add(nameBox);
        header.Children.Add(new StackPanel
        {
            Children =
            {
                HomeText("Gözlem", 26, null, FontWeight.Bold),
                HomeText($"Kayıttaki {all.Length:N0} oyuncu" + (budget is { } b ? $" · kalan transfer bütçen {SaleMoney(b)}" : "") + " · sadece okur, oyuna yazmaz", 12.5, Muted),
            },
        });

        // ---- tabs ----
        var tabDefs = new (ScoutTab Tab, string Text)[]
        {
            (ScoutTab.All, "Tümü"), (ScoutTab.Bargains, "Fırsatlar"), (ScoutTab.TransferList, "Transfer listesi"), (ScoutTab.LoanList, "Kiralık listesi"),
            (ScoutTab.Expiring, "Sözleşmesi bitenler"), (ScoutTab.Free, "Serbest"), (ScoutTab.Shortlist, $"Kısa listem · {shortlist.Count}"),
        };
        var tabButtons = new List<(ScoutTab Tab, Button Button)>();
        var tabBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var tabFrame = new Border { CornerRadius = new CornerRadius(14), Background = UiKit.Brush("#0DFFFFFF"), Padding = new Thickness(4), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 14), Child = tabBar };
        void PaintTabs()
        {
            foreach (var (tab, button) in tabButtons)
            {
                bool on = tab == st.Tab;
                button.Background = on ? UiKit.Accent : Brushes.Transparent;
                button.Foreground = on ? Brushes.White : Muted;
                button.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
            }
        }

        // ---- filters ----
        NumericUpDown Num(int min, int max, int value) => new() { Minimum = min, Maximum = max, Value = value, Increment = 1, FormatString = "0", Height = 34, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var minAge = Num(14, 45, st.MinAge);
        var maxAge = Num(14, 45, st.MaxAge);
        var minCa = Num(0, 200, st.MinCa);
        var minPa = Num(0, 200, st.MinPa);
        var maxPrice = new NumericUpDown { Minimum = 0, Maximum = 1000, Value = (decimal)st.MaxPriceMillions, Increment = 1, FormatString = "0.#", Height = 34, HorizontalAlignment = HorizontalAlignment.Stretch };
        var position = new ComboBox { ItemsSource = new[] { "Hepsi" }.Concat(DeskPositions.Select(PositionTr)).ToList(), SelectedIndex = st.Position, HorizontalAlignment = HorizontalAlignment.Stretch, Height = 34 };
        var minMinutes = new NumericUpDown { Minimum = 0, Maximum = 6000, Value = st.MinMinutes, Increment = 90, FormatString = "0", Height = 34, HorizontalAlignment = HorizontalAlignment.Stretch };
        var hideMine = new CheckBox { Content = "Kulübümü gizle", IsChecked = st.HideMine };
        var hideLoaned = new CheckBox { Content = "Kiralıkta oynayanları gizle", IsChecked = st.HideLoaned };
        var hideAgreed = new CheckBox { Content = "Başka yerle anlaşmışları gizle", IsChecked = st.HideAgreed };
        Control Label(string text) => HomeText(text, 10.5, Muted, FontWeight.Bold);
        Control Pair(Control a, Control b)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*") };
            g.Children.Add(a);
            var dash = HomeText("–", 13, Muted);
            dash.Margin = new Thickness(6, 0);
            Grid.SetColumn(dash, 1);
            g.Children.Add(dash);
            Grid.SetColumn(b, 2);
            g.Children.Add(b);
            return g;
        }
        Control Section(string label, params Control[] body)
        {
            var sp = new StackPanel { Spacing = 7 };
            sp.Children.Add(Label(label));
            foreach (var c in body) sp.Children.Add(c);
            return sp;
        }

        var rulesPanel = new StackPanel { Spacing = 5 };
        Action search = () => { };
        void PaintRules()
        {
            rulesPanel.Children.Clear();
            foreach (var rule in st.Rules.ToList())
            {
                var remove = new Button { Content = "✕", Width = 24, Height = 22, Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Muted, HorizontalContentAlignment = HorizontalAlignment.Center };
                remove.Click += (_, _) => { st.Rules.Remove(rule); PaintRules(); search(); };
                var value = HomeText(rule.Text, 12, UiKit.Brush("#C4B5FD"), FontWeight.Bold);
                value.Margin = new Thickness(6, 0, 2, 0);
                var row = new DockPanel();
                DockPanel.SetDock(remove, Dock.Right);
                DockPanel.SetDock(value, Dock.Right);
                row.Children.Add(remove);
                row.Children.Add(value);
                row.Children.Add(HomeText(ScoutStatName(rule.Key), 12));
                rulesPanel.Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = UiKit.Brush("#297C3AED"), Padding = new Thickness(9, 3, 3, 3), Child = row });
            }
        }
        PaintRules();
        var pickAttrs = new Button
        {
            Content = "+ Özellik seç", Height = 34, CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
            Background = Brushes.Transparent, BorderBrush = UiKit.Brush("#99A78BFA"), BorderThickness = new Thickness(1), Foreground = UiKit.Brush("#C4B5FD"), FontWeight = FontWeight.SemiBold,
        };
        pickAttrs.Click += async (_, _) =>
        {
            var chosen = await ShowScoutAttributePickerAsync(st.Rules, all);
            if (chosen is null) return;
            st.Rules = chosen;
            PaintRules();
            search();
        };
        var reset = new Button { Content = "Sıfırla", Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = UiKit.Brush("#C4B5FD"), Padding = new Thickness(0) };
        var apply = new Button { Content = "Ara", Classes = { "accent" }, Height = 40, CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        var filterHead = new DockPanel();
        DockPanel.SetDock(reset, Dock.Right);
        filterHead.Children.Add(reset);
        filterHead.Children.Add(HomeText("Filtreler", 17, null, FontWeight.SemiBold));
        var filterStack = new StackPanel
        {
            Spacing = 16,
            Children =
            {
                filterHead,
                Section("YAŞ", Pair(minAge, maxAge)),
                Section("MEVKİ", position),
                Section("EN AZ CA · EN AZ PA", Pair(minCa, minPa)),
                Section("EN FAZLA FİYAT (MİLYON £, 0 = SINIR YOK)", maxPrice),
                Section("ÖZELLİKLER", rulesPanel, pickAttrs),
                Section("BU SEZON EN AZ DAKİKA (RESMİ MAÇLAR)", minMinutes),
                Section("DURUM", hideMine, hideLoaned, hideAgreed),
            },
        };
        var filterDock = new DockPanel();
        DockPanel.SetDock(apply, Dock.Bottom);
        apply.Margin = new Thickness(0, 12, 0, 0);
        filterDock.Children.Add(apply);
        filterDock.Children.Add(new ScrollViewer { Content = filterStack, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        var filterCard = HomeCard(filterDock, 18, 18);
        filterCard.Width = 270;
        filterCard.Margin = new Thickness(0, 0, 16, 0);

        // ---- results ----
        const string Cols = "44,2*,40,58,42,42,1.2*,72,72,48,86,44,1.3*,46";
        TextBlock? scoreHeader = null;
        string[] titles = ["", "Oyuncu", "Yaş", "Mevki", "CA", "PA", "En iyi rol", "Değer", "İstenen", "Biter", "Maç·Gol·Ast", "Ort.", "Durum", "Puan"];
        var headerTexts = new TextBlock[titles.Length];
        void PaintHeader()
        {
            for (int i = 0; i < titles.Length; i++)
            {
                if (headerTexts[i] is not { } t) continue;
                string title = i == 13 && st.Column != 13 ? st.Sort switch { 1 => "Ort.", 2 => "Gol", 3 => "Asist", 4 => "G+A/90", 5 => "Dakika", 6 => "xG", _ => "Puan" } : titles[i];
                t.Text = st.Column == i ? title + (st.Ascending ? " ▲" : " ▼") : title;
                t.Foreground = st.Column == i ? UiKit.Brush("#C4B5FD") : Muted;
            }
        }
        Grid HeaderRow()
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions(Cols), Margin = new Thickness(12, 0, 12, 6) };
            for (int i = 0; i < titles.Length; i++)
            {
                var t = HomeText(titles[i], 11, Muted, FontWeight.SemiBold);
                headerTexts[i] = t;
                if (i == 13) scoreHeader = t;
                bool right = i is 7 or 8 or 11 or 13;
                Control cell = t;
                if (i is not (0 or 12))
                {
                    int column = i;
                    var b = new Button
                    {
                        Content = t, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), Height = 22,
                        HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                    };
                    ToolTip.SetTip(b, "Sıralamak için tıkla; ikinci tıklama yönü çevirir");
                    b.Click += (_, _) =>
                    {
                        if (st.Column == column) st.Ascending = !st.Ascending;
                        else { st.Column = column; st.Ascending = true; }
                        PaintHeader();
                        search();
                    };
                    cell = b;
                }
                else if (right) t.HorizontalAlignment = HorizontalAlignment.Right;
                cell.Margin = new Thickness(0, 0, 8, 0);
                Grid.SetColumn(cell, i);
                g.Children.Add(cell);
            }
            return g;
        }
        var list = new ListBox { Background = Brushes.Transparent, SelectionMode = SelectionMode.Single };
        var rowIndex = new Dictionary<ScoutRow, int>();
        var resultTitle = HomeText("", 13.5, null, FontWeight.SemiBold);
        var sortBox = new ComboBox
        {
            ItemsSource = new[] { "Sırala: öneri puanı", "Sırala: ortalama puan", "Sırala: gol", "Sırala: asist", "Sırala: gol + asist / 90 dk", "Sırala: dakika", "Sırala: xG" },
            SelectedIndex = st.Sort, Height = 32, MinWidth = 200, FontSize = 12.5, IsEnabled = statsReader.Available,
        };
        var resultTitleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Children = { resultTitle, status } };
        var resultHead = new DockPanel { Margin = new Thickness(12, 0, 12, 10) };
        DockPanel.SetDock(sortBox, Dock.Right);
        resultHead.Children.Add(sortBox);
        resultHead.Children.Add(resultTitleRow);
        var resultBody = new DockPanel();
        var headerRow = HeaderRow();
        DockPanel.SetDock(resultHead, Dock.Top);
        DockPanel.SetDock(headerRow, Dock.Top);
        resultBody.Children.Add(resultHead);
        resultBody.Children.Add(headerRow);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        resultBody.Children.Add(list);
        var resultCard = HomeCard(resultBody, 6, 14);

        // ---- profile ----
        var profileHost = new Border
        {
            Width = 360, Margin = new Thickness(16, 0, 0, 0), CornerRadius = new CornerRadius(24), Padding = new Thickness(20), BorderBrush = UiKit.Brush("#4DA78BFA"), BorderThickness = new Thickness(1),
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#427C3AED"), 0), new GradientStop(Color.Parse("#08FFFFFF"), 0.55) },
            },
        };

        Border ScoutTag(string text, string color) => HomeChip(text, color);
        List<Border> TagsOf(ScoutRow r)
        {
            var tags = new List<Border>();
            var p = r.Player;
            if (r.Agreed.Length > 0) tags.Add(ScoutTag("Anlaşmış", "#94A3B8"));
            if (r.OnLoan) tags.Add(ScoutTag("Kiralıkta", "#93C5FD"));
            if (p.Club is null) tags.Add(ScoutTag("Serbest", "#86EFAC"));
            if (r.Contract?.Transfer is TransferListing.Listed or TransferListing.ByRequest) tags.Add(ScoutTag("Transfer listesinde", "#FBBF24"));
            if (r.Contract?.Loan is LoanListing.Listed) tags.Add(ScoutTag("Kiralık listesinde", "#93C5FD"));
            if (p.Club is not null && r.DaysLeft is >= 0 and <= ScoutEngine.PreContractDays) tags.Add(ScoutTag("6 ayda bitiyor", "#FDA4AF"));
            if (r.Contract?.ReleaseFee is { } fee && r.Value is { } v && fee < v) tags.Add(ScoutTag("Ucuz madde", "#86EFAC"));
            if (r.Contract?.Transfer is TransferListing.NotForSale) tags.Add(ScoutTag("Satılık değil", "#94A3B8"));
            return tags;
        }

        void ShowProfile(ScoutRow r)
        {
            var p = r.Player;
            st.SelectedId = p.Id;
            var role = BestRoleOf(p, null);
            bool keeper = BestPosition(p) == PlayerPosition.Goalkeeper;
            var tops = ScoutEngine.ProfileAttributes(keeper).Select(a => (Key: "A:" + a, Value: ScoutEngine.Stat(p, "A:" + a)))
                .Where(x => x.Value is not null).OrderByDescending(x => x.Value).Take(6).ToList();
            var head = new DockPanel();
            var face = RingFace(p, 88, p.PotentialAbility >= 160 ? "#A78BFA" : "#60A5FA", 4);
            DockPanel.SetDock(face, Dock.Left);
            head.Children.Add(face);
            var clubLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Crest(p, 18), HomeText((p.Club is null ? "Serbest" : p.ClubName) + " · " + p.NationalityName, 12, Muted) } };
            head.Children.Add(new StackPanel
            {
                Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Children = { clubLine, HomeText(p.DisplayName, 21, null, FontWeight.Bold), HomeText($"{r.Age} yaş · {p.PositionSummary}", 12, Muted) },
            });
            var tagWrap = new WrapPanel();
            foreach (var t in TagsOf(r)) { t.Margin = new Thickness(0, 0, 6, 6); tagWrap.Children.Add(t); }
            var tiles = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
            (string K, string V, string C)[] tileData = [("CA", p.CurrentAbility.ToString(CultureInfo.InvariantCulture), "#FFFFFF"), ("PA", p.PotentialAbility > 0 ? p.PotentialAbility.ToString(CultureInfo.InvariantCulture) : "?", "#C4B5FD"), ("Rol", $"{role.Score:0}", "#86EFAC")];
            for (int i = 0; i < 3; i++)
            {
                var tile = new Border
                {
                    CornerRadius = new CornerRadius(14), Background = UiKit.Brush("#10FFFFFF"), Padding = new Thickness(6, 8), Margin = new Thickness(i == 0 ? 0 : 4, 0, i == 2 ? 0 : 4, 0),
                    Child = new StackPanel { Children = { new TextBlock { Text = tileData[i].K, FontSize = 10.5, Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Center }, new TextBlock { Text = tileData[i].V, FontSize = 20, FontWeight = FontWeight.Bold, Foreground = UiKit.Brush(tileData[i].C), HorizontalAlignment = HorizontalAlignment.Center } } },
                };
                Grid.SetColumn(tile, i);
                tiles.Children.Add(tile);
            }
            var attrs = new StackPanel { Spacing = 7 };
            attrs.Children.Add(HomeText($"{role.Name.Split(" (")[0].ToUpper(Loc.FormatCulture)} · EN İYİ ÖZELLİKLER", 10.5, Muted, FontWeight.Bold));
            foreach (var (key, value) in tops)
            {
                int v = value!.Value;
                var name = HomeText(ScoutStatName(key), 12, UiKit.Brush("#CFCAE6"));
                name.Width = 132;
                var num = HomeText(v.ToString(CultureInfo.InvariantCulture), 13, v >= 15 ? UiKit.Brush("#86EFAC") : null, FontWeight.Bold);
                num.Width = 24;
                num.TextAlignment = TextAlignment.Right;
                var line = new DockPanel();
                DockPanel.SetDock(name, Dock.Left);
                DockPanel.SetDock(num, Dock.Right);
                line.Children.Add(name);
                line.Children.Add(num);
                line.Children.Add(new Border { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Child = HomeBar(v / 20.0, v >= 15 ? "#4ADE80" : "#A78BFA", 5) });
                attrs.Children.Add(line);
            }
            Control Kv(string k, string v, string? color = null)
            {
                var d = new DockPanel { Margin = new Thickness(0, 3) };
                var val = HomeText(v, 12.5, color is null ? null : UiKit.Brush(color), FontWeight.SemiBold);
                DockPanel.SetDock(val, Dock.Right);
                d.Children.Add(val);
                d.Children.Add(HomeText(k, 12.5, Muted));
                return d;
            }
            var money = new StackPanel { Children = { HomeText("TRANSFER", 10.5, Muted, FontWeight.Bold) } };
            money.Children.Add(Kv("Değer", r.Value is { } val ? SaleMoney(val) : "?"));
            money.Children.Add(Kv("Ödenecek tahmini bedel", r.Price is { } price ? price == 0 ? "bedelsiz" : SaleMoney(price) : "?", "#86EFAC"));
            if (p.Contract is { } c) money.Children.Add(Kv("Maaş", $"{SaleMoney(c.Wage)} / hafta"));
            money.Children.Add(Kv("Sözleşme", p.Club is null ? "yok" : p.Contract?.Expires is { } e ? DateSetting.Format(e) : "?"));
            if (r.Contract?.ReleaseFee is { } rf) money.Children.Add(Kv("Serbest kalma maddesi", SaleMoney(rf)));
            if (r.Contract?.LoanOption is { } lo) money.Children.Add(Kv("Kiralık satın alma opsiyonu", SaleMoney(lo)));
            var statsBlock = new StackPanel { Spacing = 8, Children = { HomeText("BU SEZON · RESMİ MAÇLAR", 10.5, Muted, FontWeight.Bold) } };
            var seasonStats = StatsOf(p);
            if (!statsReader.Available) statsBlock.Children.Add(HomeText("Bu oyun sürümünde istatistikler okunamıyor.", 12, Muted));
            else if (seasonStats is not { Appearances: > 0 } ss) statsBlock.Children.Add(HomeText("Bu sezon henüz resmi maçı yok.", 12, Muted));
            else
            {
                bool gk = BestPosition(p) == PlayerPosition.Goalkeeper;
                var statTiles = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*") };
                (string K, string V)[] cells =
                [
                    ("Maç", ss.Substitute > 0 ? $"{ss.Starts} ({ss.Substitute})" : $"{ss.Starts}"),
                    gk ? ("Gol yemedi", $"{ss.CleanSheets}") : ("Gol", $"{ss.Goals}"),
                    gk ? ("Yenilen", $"{ss.Conceded}") : ("Asist", $"{ss.Assists}"),
                    ("Ort. puan", ss.AverageRating is { } ar ? ar.ToString("0.00", CultureInfo.InvariantCulture) : "—"),
                ];
                for (int i = 0; i < cells.Length; i++)
                {
                    var tile = new Border
                    {
                        CornerRadius = new CornerRadius(12), Background = UiKit.Brush("#10FFFFFF"), Padding = new Thickness(4, 7), Margin = new Thickness(i == 0 ? 0 : 3, 0, i == 3 ? 0 : 3, 0),
                        Child = new StackPanel { Children = { new TextBlock { Text = cells[i].K, FontSize = 10, Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Center }, new TextBlock { Text = cells[i].V, FontSize = 16, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center } } },
                    };
                    Grid.SetColumn(tile, i);
                    statTiles.Children.Add(tile);
                }
                statsBlock.Children.Add(statTiles);
                var lines = new List<string> { $"{ss.Minutes} dk" };
                if (!gk && ss.Minutes >= 90) lines.Add($"90 dk'da {ss.Per90(ss.Goals + ss.Assists).ToString("0.00", CultureInfo.InvariantCulture)} gol+asist");
                if (ss.ExpectedGoals is > 0 || ss.ExpectedAssists is > 0) lines.Add($"xG {ss.ExpectedGoals?.ToString("0.00", CultureInfo.InvariantCulture)} · xA {ss.ExpectedAssists?.ToString("0.00", CultureInfo.InvariantCulture)}");
                if (ss.Detail("shots") is > 0 and var shots) lines.Add($"şut {shots} ({ss.Detail("shotsOnTarget")} isabet)");
                if (ss.Detail("passesAttempted") is > 0 and var att && ss.Detail("passesCompleted") is { } cmp) lines.Add($"pas isabeti %{100.0 * cmp / att:0}");
                if (ss.PlayerOfTheMatch > 0) lines.Add($"maçın oyuncusu {ss.PlayerOfTheMatch}");
                if (ss.Yellow + ss.Red > 0) lines.Add($"kart {ss.Yellow} sarı" + (ss.Red > 0 ? $", {ss.Red} kırmızı" : ""));
                var more = HomeText(string.Join(" · ", lines), 11.5, UiKit.Brush("#CFCAE6"));
                more.TextWrapping = TextWrapping.Wrap;
                more.TextTrimming = TextTrimming.None;
                statsBlock.Children.Add(more);
                PlayerSeasonStats? league = null;
                try { league = statsReader.Read(p, StatsScope.League); } catch (Exception) { }
                if (league is { Appearances: > 0 } lg && lg.Appearances != ss.Appearances)
                    statsBlock.Children.Add(HomeText($"Ligde: {lg.Appearances} maç, {lg.Goals} gol, {lg.Assists} asist" + (lg.AverageRating is { } la ? $", ort. {la.ToString("0.00", CultureInfo.InvariantCulture)}" : ""), 11.5, Muted));
            }
            var reasons = HomeText(r.Bargains.Count > 0 ? string.Join(" · ", r.Bargains) : r.ValueSource, 11.5, UiKit.Brush(r.Bargains.Count > 0 ? "#86EFAC" : "#94A3B8"));
            reasons.TextWrapping = TextWrapping.Wrap;
            reasons.TextTrimming = TextTrimming.None;

            int? id = p.Id;
            bool listed = id is { } sid && shortlist.Contains(sid);
            var star = new Button { Content = listed ? "★ Kısa listede" : "☆ Kısa listeye", Classes = { "accent" }, Height = 40, CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
            star.Click += (_, _) =>
            {
                if (id is not { } pid) return;
                if (!shortlist.Remove(pid)) shortlist.Add(pid);
                try { WriteScoutShortlist(shortlist); }
                catch (Exception ex) { status.Text = "Kısa liste kaydedilemedi: " + UserMessage.For(ex); return; }
                r.Shortlisted = shortlist.Contains(pid);
                star.Content = r.Shortlisted ? "★ Kısa listede" : "☆ Kısa listeye";
                foreach (var (tab, button) in tabButtons) if (tab == ScoutTab.Shortlist) button.Content = $"Kısa listem · {shortlist.Count}";
            };
            var open = new Button { Content = "Profilde aç", Height = 40, CornerRadius = new CornerRadius(12), Background = UiKit.Brush("#14FFFFFF"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
            open.Click += (_, _) =>
            {
                if (editorModuleRow is not null) editorModuleRow.IsVisible = true;
                if (editorEntityRow is not null) editorEntityRow.IsVisible = true;
                NavigateTo(EditorPage);
                PickPlayer(p);
            };
            var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
            star.Margin = new Thickness(0, 0, 4, 0);
            open.Margin = new Thickness(4, 0, 0, 0);
            Grid.SetColumn(open, 1);
            buttons.Children.Add(star);
            buttons.Children.Add(open);

            var profileBody = new StackPanel { Spacing = 14, Children = { head, tagWrap, tiles, statsBlock, attrs, money, reasons } };
            var dock = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Bottom);
            buttons.Margin = new Thickness(0, 12, 0, 0);
            dock.Children.Add(buttons);
            dock.Children.Add(new ScrollViewer { Content = profileBody, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
            profileHost.Child = dock;
        }

        Control Row(ScoutRow r, int index)
        {
            var p = r.Player;
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions(Cols) };
            void Put(Control c, int col, bool right = false)
            {
                c.Margin = new Thickness(0, 0, 8, 0);
                if (right) c.HorizontalAlignment = HorizontalAlignment.Right;
                c.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(c, col);
                g.Children.Add(c);
            }
            Put(RingFace(p, 38, p.PotentialAbility >= 160 ? "#A78BFA" : "#60A5FA", 3), 0);
            var clubLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { Crest(p, 14), HomeText(p.Club is null ? "Serbest" : p.ClubName, 11, Muted) } };
            Put(new StackPanel { Children = { HomeText((r.Shortlisted ? "★ " : "") + p.DisplayName, 13, null, FontWeight.SemiBold), clubLine } }, 1);
            Put(HomeText(r.Age?.ToString(CultureInfo.InvariantCulture) ?? "?", 12.5), 2);
            Put(HomeText(PositionTr(BestPosition(p)), 12, UiKit.Brush("#CFCAE6")), 3);
            Put(HomeText(p.CurrentAbility.ToString(CultureInfo.InvariantCulture), 13, null, FontWeight.Bold), 4);
            Put(HomeText(p.PotentialAbility > 0 ? p.PotentialAbility.ToString(CultureInfo.InvariantCulture) : "?", 13, p.PotentialAbility >= 160 ? UiKit.Brush("#C4B5FD") : null, FontWeight.Bold), 5);
            Put(HomeText($"{BestRoleOf(p, null).Name.Split(" (")[0]} {r.Fit:0}", 12, UiKit.Brush("#CFCAE6")), 6);
            Put(HomeText(r.Value is { } v ? SaleMoney(v) : "?", 12, UiKit.Brush("#CFCAE6")), 7, true);
            Put(HomeText(r.Price is { } pr ? pr == 0 ? "bedelsiz" : SaleMoney(pr) : "?", 12, r.Price == 0 ? UiKit.Brush("#86EFAC") : null, FontWeight.SemiBold), 8, true);
            Put(HomeText(p.Club is null ? "—" : p.Contract?.Expires is { } e ? e.Year.ToString(CultureInfo.InvariantCulture) : "?", 12, r.DaysLeft is >= 0 and <= ScoutEngine.PreContractDays ? UiKit.Brush("#FDA4AF") : Muted), 9);
            var tagPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, ClipToBounds = true };
            foreach (var t in TagsOf(r).Take(2)) tagPanel.Children.Add(t);
            if (tagPanel.Children.Count == 0) tagPanel.Children.Add(HomeText("—", 11, Muted));
            var season = StatsOf(p);
            Put(HomeText(season is { Appearances: > 0 } ? $"{season.Appearances} · {season.Goals} · {season.Assists}" : "—", 12, season is { Appearances: > 0 } ? null : Muted), 10);
            Put(HomeText(season?.AverageRating is { } avg ? avg.ToString("0.00", CultureInfo.InvariantCulture) : "—", 12.5, season?.AverageRating is >= 7.2 ? UiKit.Brush("#86EFAC") : season?.AverageRating is null ? Muted : null, FontWeight.SemiBold), 11, true);
            Put(tagPanel, 12);
            Put(HomeText(r.Rank is { } rank && sortBox.SelectedIndex > 0 && st.Column < 0 ? (Math.Abs(rank - Math.Round(rank)) < 0.001 ? $"{rank:0}" : rank.ToString("0.00", CultureInfo.InvariantCulture)) : $"{r.Score:0}", 13, r.Bargains.Count > 0 && r.Agreed.Length == 0 && !r.OnLoan ? UiKit.Brush("#86EFAC") : null, FontWeight.Bold), 13, true);
            var frame = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 6), Background = index % 2 == 1 ? UiKit.Brush("#05FFFFFF") : Brushes.Transparent, BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Child = g };
            ToolTip.SetTip(frame, r.Bargains.Count > 0 ? string.Join("\n", r.Bargains) : null);
            return frame;
        }

        ScoutCriteria Criteria()
        {
            st.Name = nameBox.Text?.Trim() ?? "";
            st.MinAge = (int)(minAge.Value ?? 15);
            st.MaxAge = (int)(maxAge.Value ?? 45);
            st.MinCa = (int)(minCa.Value ?? 0);
            st.MinPa = (int)(minPa.Value ?? 0);
            st.MaxPriceMillions = (double)(maxPrice.Value ?? 0);
            st.Position = Math.Max(0, position.SelectedIndex);
            st.HideMine = hideMine.IsChecked == true;
            st.HideLoaned = hideLoaned.IsChecked == true;
            st.HideAgreed = hideAgreed.IsChecked == true;
            st.MinMinutes = (int)(minMinutes.Value ?? 0);
            st.Sort = Math.Max(0, sortBox.SelectedIndex);
            int minimumMinutes = st.MinMinutes;
            int sort = st.Sort;
            Func<ScoutRow, double?>? rankBy = sort switch
            {
                1 => r => StatsOf(r.Player) is { AverageRating: { } a } s1 && s1.Minutes >= Math.Max(minimumMinutes, 270) ? a : null,
                2 => r => StatsOf(r.Player)?.Goals,
                3 => r => StatsOf(r.Player)?.Assists,
                4 => r => StatsOf(r.Player) is { } s4 && s4.Minutes >= Math.Max(minimumMinutes, 450) ? s4.Per90(s4.Goals + s4.Assists) : null,
                5 => r => StatsOf(r.Player)?.Minutes,
                6 => r => StatsOf(r.Player)?.ExpectedGoals,
                _ => null,
            };
            // A clicked column wins over the drop-down; ascending is done by ranking the negative value (unknown values stay last).
            if (st.Column >= 0)
            {
                Func<ScoutRow, double?> key = st.Column switch
                {
                    1 => r => nameOrder.TryGetValue(r.Player.Address, out int n) ? n : null,
                    2 => r => r.Age,
                    3 => r => (int)BestPosition(r.Player),
                    4 => r => r.Player.CurrentAbility,
                    5 => r => r.Player.PotentialAbility > 0 ? r.Player.PotentialAbility : null,
                    6 => r => r.Fit,
                    7 => r => r.Value,
                    8 => r => r.Price,
                    9 => r => r.Player.Club is null ? null : r.Player.Contract?.Expires?.DayNumber,
                    10 => r => StatsOf(r.Player) is { Appearances: > 0 } sg ? sg.Goals * 1000 + sg.Assists : null,
                    11 => r => StatsOf(r.Player)?.AverageRating,
                    _ => r => r.Score,
                };
                bool up = st.Ascending;
                rankBy = r => key(r) is { } v ? (up ? -v : v) : null;
            }
            bool loose = st.Tab == ScoutTab.Shortlist || st.Name.Length > 0;
            if (loose)
                return new ScoutCriteria
                {
                    RankBy = rankBy, Limit = 600, Name = st.Name, MinAge = 0, MaxAge = 99, ExcludeClub = false, HideLoaned = false, HideAgreed = false,
                    BargainsOnly = st.Tab == ScoutTab.Bargains && st.Name.Length == 0,
                    TransferListedOnly = st.Tab == ScoutTab.TransferList, LoanListedOnly = st.Tab == ScoutTab.LoanList,
                    Expiry = st.Tab == ScoutTab.Expiring ? ScoutExpiry.SixMonths : st.Tab == ScoutTab.Free ? ScoutExpiry.FreeOnly : ScoutExpiry.Any,
                    OnlyIds = st.Tab == ScoutTab.Shortlist ? shortlist.ToHashSet() : null, MinFamiliarity = 0, Goal = ScoutGoal.Balanced,
                };
            return new ScoutCriteria
            {
                Limit = 600,
                Extra = minimumMinutes > 0 ? p => StatsOf(p) is { } sm && sm.Minutes >= minimumMinutes : null,
                RankBy = rankBy,
                Name = st.Name,
                MinAge = Math.Min(st.MinAge, st.MaxAge), MaxAge = Math.Max(st.MinAge, st.MaxAge), MinCa = st.MinCa, MinPa = st.MinPa,
                Position = st.Position > 0 ? DeskPositions[st.Position - 1] : null,
                MaxValue = (long)(st.MaxPriceMillions * 1_000_000),
                ExcludeClub = st.HideMine, HideLoaned = st.HideLoaned && st.Tab != ScoutTab.Shortlist, HideAgreed = st.HideAgreed && st.Tab != ScoutTab.Shortlist,
                Ranges = st.Rules.Select(x => (x.Key, x.Min, x.Max)).ToList(),
                BargainsOnly = st.Tab == ScoutTab.Bargains,
                TransferListedOnly = st.Tab == ScoutTab.TransferList,
                LoanListedOnly = st.Tab == ScoutTab.LoanList,
                Expiry = st.Tab == ScoutTab.Expiring ? ScoutExpiry.SixMonths : st.Tab == ScoutTab.Free ? ScoutExpiry.FreeOnly : ScoutExpiry.Any,
                OnlyIds = st.Tab == ScoutTab.Shortlist ? shortlist.ToHashSet() : null,
                Goal = ScoutGoal.Balanced,
            };
        }

        async Task SearchAsync()
        {
            scoutCts?.Cancel();
            var cts = scoutCts = new CancellationTokenSource();
            var criteria = Criteria();
            bool slow = criteria.BargainsOnly || criteria.TransferListedOnly || criteria.LoanListedOnly;
            status.Text = slow ? "Aranıyor; sözleşmeler oyundan okunuyor, biraz sürebilir…" : "Aranıyor…";
            apply.IsEnabled = false;
            try
            {
                scoutAgreed ??= await Task.Run(() => ReadScoutAgreed(all), cts.Token);
                var agreed = scoutAgreed;
                var ids = shortlist.ToHashSet();
                var result = await Task.Run(() => ScoutEngine.Run(all, criteria, today, criteria.ExcludeClub ? myClub : null, myGender, ids, ReadScoutContract, agreed, cts.Token), cts.Token);
                if (cts.IsCancellationRequested) return;
                PaintHeader();
                var rows = result.Rows.ToList();
                rowIndex.Clear();
                for (int i = 0; i < rows.Count; i++) rowIndex[rows[i]] = i;
                fillingList = true;
                list.ItemsSource = rows;
                var pickRow = rows.FirstOrDefault(r => r.Player.Id == st.SelectedId) ?? rows.FirstOrDefault();
                list.SelectedItem = pickRow;
                fillingList = false;
                string tabName = tabDefs.First(t => t.Tab == st.Tab).Text.Split(" · ")[0];
                resultTitle.Text = $"{tabName}: {result.Matched:N0} oyuncu";
                status.Text = rows.Count == 0
                    ? "Bu şartlara uyan oyuncu yok; yaş, fiyat ya da özellik sınırlarını genişlet."
                    : (rows.Count < result.Matched ? $"ilk {rows.Count} gösteriliyor · " : "") + (st.Column >= 0 ? $"{titles[st.Column]} sütununa göre sıralı" : criteria.RankBy is null ? "puan: %55 rol uyumu, %30 potansiyel, %15 fiyat" : "istatistiğe göre sıralı (bu sezon, resmi maçlar)")
                      + (st.Name.Length > 0 ? " · ad aramasında diğer filtreler uygulanmaz" : st.Tab == ScoutTab.Shortlist ? " · kısa listede filtreler uygulanmaz" : "");
                if (pickRow is not null) ShowProfile(pickRow);
                else profileHost.Child = HomeText("Listeden bir oyuncu seç.", 13, Muted);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { status.Text = UserMessage.For(ex); }
            finally { apply.IsEnabled = true; }
        }
        search = () => _ = SearchAsync();

        foreach (var (tab, text) in tabDefs)
        {
            var button = new Button { Content = text, Height = 34, Padding = new Thickness(14, 0), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(0), FontSize = 12.5 };
            var t = tab;
            button.Click += (_, _) => { st.Tab = t; PaintTabs(); search(); };
            tabButtons.Add((tab, button));
            tabBar.Children.Add(button);
        }
        PaintTabs();
        apply.Click += (_, _) => search();
        sortBox.SelectionChanged += (_, _) => { st.Column = -1; search(); };
        list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<ScoutRow>((r, _) => r is null ? new Border() : Row(r, rowIndex.TryGetValue(r, out int i) ? i : 0));
        list.SelectionChanged += (_, _) => { if (!fillingList && list.SelectedItem is ScoutRow r) ShowProfile(r); };
        nameBox.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) search(); };
        reset.Click += (_, _) =>
        {
            minMinutes.Value = 0;
            minAge.Value = 15; maxAge.Value = 45; minCa.Value = 0; minPa.Value = 0; maxPrice.Value = 0; position.SelectedIndex = 0;
            hideMine.IsChecked = true; hideLoaned.IsChecked = true; hideAgreed.IsChecked = true; nameBox.Text = "";
            st.Rules.Clear();
            PaintRules();
            search();
        };

        if (clubCache is null)
        {
            _ = Task.Run(() => session.LoadClubs(all)).ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully) Avalonia.Threading.Dispatcher.UIThread.Post(() => clubCache ??= t.Result);
            });
        }

        var pageBody = new DockPanel();
        DockPanel.SetDock(filterCard, Dock.Left);
        DockPanel.SetDock(profileHost, Dock.Right);
        pageBody.Children.Add(filterCard);
        pageBody.Children.Add(profileHost);
        pageBody.Children.Add(resultCard);
        var root = new DockPanel { Margin = new Thickness(8, 6, 8, 8) };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(tabFrame, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(tabFrame);
        root.Children.Add(pageBody);
        profileHost.Child = HomeText("Aranıyor…", 13, Muted);
        search();
        return root;
    }

    /// <summary>
    /// The attribute picker: every attribute in five columns as in the game; tick one, choose at least / at most / between and
    /// type the value(s). Returns the new rules, or null when cancelled.
    /// </summary>
    async Task<List<ScoutRule>?> ShowScoutAttributePickerAsync(IReadOnlyList<ScoutRule> current, IReadOnlyList<PlayerRecord> all)
    {
        var rows = new Dictionary<string, (CheckBox Tick, ComboBox Op, NumericUpDown A, NumericUpDown B)>();
        var countText = HomeText("", 12.5, UiKit.Brush("#86EFAC"), FontWeight.SemiBold);
        List<ScoutRule> Collect()
        {
            var result = new List<ScoutRule>();
            foreach (var (key, (tick, op, a, b)) in rows)
            {
                if (tick.IsChecked != true) continue;
                int x = (int)(a.Value ?? 1), y = (int)(b.Value ?? 20);
                result.Add(op.SelectedIndex switch
                {
                    1 => new ScoutRule(key, 1, x),
                    2 => new ScoutRule(key, Math.Min(x, y), Math.Max(x, y)),
                    _ => new ScoutRule(key, x, 20),
                });
            }
            return result;
        }
        CancellationTokenSource? countCts = null;
        void Recount()
        {
            countCts?.Cancel();
            var cts = countCts = new CancellationTokenSource();
            var rules = Collect();
            if (rules.Count == 0) { countText.Text = "koşul yok"; return; }
            countText.Text = "sayılıyor…";
            _ = Task.Run(() => all.Where(p => p.Id is not null).GroupBy(p => p.Id).Count(g => rules.All(r => ScoutEngine.Stat(g.First(), r.Key) is { } v && v >= r.Min && v <= r.Max)), cts.Token)
                .ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully && !cts.IsCancellationRequested)
                        Avalonia.Threading.Dispatcher.UIThread.Post(() => countText.Text = $"{rules.Count} koşul · {t.Result:N0} oyuncu uyuyor");
                });
        }

        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",", ScoutAttributeGroups.Select(_ => "*"))) };
        for (int gi = 0; gi < ScoutAttributeGroups.Length; gi++)
        {
            var (group, keys) = ScoutAttributeGroups[gi];
            var col = new StackPanel { Spacing = 3, Margin = new Thickness(gi == 0 ? 0 : 8, 0, 0, 0) };
            col.Children.Add(new Border { Margin = new Thickness(0, 0, 0, 6), Child = HomeText(group, 13.5, UiKit.Brush("#C4B5FD"), FontWeight.Bold) });
            foreach (var key in keys)
            {
                var existing = current.FirstOrDefault(r => r.Key == key);
                int opIndex = existing is null ? (ScoutEngine.IsLowerBetter(key) ? 1 : 0) : existing.Min <= 1 && existing.Max < 20 ? 1 : existing.Max >= 20 ? 0 : 2;
                var tick = new CheckBox { IsChecked = existing is not null, Content = new TextBlock { Text = ScoutStatName(key), FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis }, MinWidth = 0 };
                var op = new ComboBox { ItemsSource = new[] { "En az", "En fazla", "Arası" }, SelectedIndex = opIndex, Height = 28, MinHeight = 28, FontSize = 11.5, Width = 82, Padding = new Thickness(6, 0) };
                NumericUpDown Box(int v) => new() { Minimum = 1, Maximum = 20, Value = v, Increment = 1, FormatString = "0", Height = 28, MinHeight = 28, Width = 62, FontSize = 12, ShowButtonSpinner = false, HorizontalContentAlignment = HorizontalAlignment.Center };
                var a = Box(existing is null ? (opIndex == 1 ? 8 : 15) : opIndex == 1 ? existing.Max : existing.Min);
                var b = Box(existing?.Max ?? 20);
                var editor = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(26, 2, 0, 4), Children = { op, a, b } };
                void Sync() { editor.IsVisible = tick.IsChecked == true; b.IsVisible = op.SelectedIndex == 2; }
                tick.IsCheckedChanged += (_, _) => { Sync(); Recount(); };
                op.SelectionChanged += (_, _) => { Sync(); Recount(); };
                a.ValueChanged += (_, _) => Recount();
                b.ValueChanged += (_, _) => Recount();
                Sync();
                rows[key] = (tick, op, a, b);
                col.Children.Add(new StackPanel { Children = { tick, editor } });
            }
            Grid.SetColumn(col, gi);
            columns.Children.Add(col);
        }

        var window = new Window
        {
            Title = "Özellik seç", Width = 1240, Height = 760, MinWidth = 900, MinHeight = 500, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = UiKit.Brush("#120F2E"), Foreground = UiKit.TextPrimary,
        };
        List<ScoutRule>? chosen = null;
        var presets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Children = { HomeText("Hazır:", 12.5, Muted) } };
        foreach (var (name, rules) in ScoutPresets)
        {
            var b = new Button { Content = name, Height = 30, Padding = new Thickness(12, 0), CornerRadius = new CornerRadius(15), Background = UiKit.Brush("#14FFFFFF"), BorderThickness = new Thickness(0), FontSize = 12 };
            b.Click += (_, _) =>
            {
                foreach (var rule in rules)
                    if (rows.TryGetValue(rule.Key, out var r))
                    {
                        r.Tick.IsChecked = true;
                        r.Op.SelectedIndex = rule.Min <= 1 ? 1 : rule.Max >= 20 ? 0 : 2;
                        r.A.Value = rule.Min <= 1 ? rule.Max : rule.Min;
                        r.B.Value = rule.Max;
                    }
                Recount();
            };
            presets.Children.Add(b);
        }
        var clear = new Button { Content = "Temizle", Height = 38, Padding = new Thickness(16, 0), CornerRadius = new CornerRadius(12), Background = UiKit.Brush("#14FFFFFF") };
        clear.Click += (_, _) => { foreach (var r in rows.Values) r.Tick.IsChecked = false; Recount(); };
        var ok = new Button { Content = "Uygula", Classes = { "accent" }, Height = 38, Padding = new Thickness(22, 0), CornerRadius = new CornerRadius(12), Margin = new Thickness(8, 0, 0, 0) };
        ok.Click += (_, _) => { chosen = Collect(); window.Close(); };
        var footerRight = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { countText, clear, ok } };
        var footer = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        DockPanel.SetDock(footerRight, Dock.Right);
        footer.Children.Add(footerRight);
        footer.Children.Add(presets);
        var search = new TextBox { Watermark = "Özellik ara", Width = 260, Height = 36, VerticalContentAlignment = VerticalAlignment.Center };
        search.TextChanged += (_, _) =>
        {
            string q = search.Text?.Trim() ?? "";
            foreach (var (key, r) in rows)
                if (r.Tick.Parent is StackPanel holder)
                    holder.IsVisible = q.Length == 0 || ScoutStatName(key).Contains(q, StringComparison.CurrentCultureIgnoreCase) || r.Tick.IsChecked == true;
        };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(search, Dock.Right);
        top.Children.Add(search);
        top.Children.Add(new StackPanel
        {
            Children =
            {
                HomeText("Özellik seç", 22, null, FontWeight.Bold),
                HomeText("Özelliği işaretle, koşulu seç (En az · En fazla · Arası) ve değeri yaz. Değerler oyundaki gibi 1–20.", 12.5, Muted),
            },
        });
        var dock = new DockPanel { Margin = new Thickness(24, 20) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        dock.Children.Add(top);
        dock.Children.Add(footer);
        dock.Children.Add(new ScrollViewer { Content = columns, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        window.Content = dock;
        Recount();
        await window.ShowDialog(this);
        return chosen;
    }
}
