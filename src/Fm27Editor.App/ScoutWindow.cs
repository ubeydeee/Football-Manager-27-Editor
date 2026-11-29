using System.Globalization;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    /// <summary>
    /// FM27 Scout: a separate, read-only window (started as Fm27Scout.exe or with --scout) that reads every player of the
    /// loaded save and ranks them by role fit, potential and value against the user's filters. It never writes the game.
    /// </summary>
    internal sealed class ScoutWindow : Window
    {
        sealed class ScoutStore
        {
            public List<int> Shortlist { get; set; } = [];
            /// <summary>Shortlisted player ID to what was seen of him at the last connect.</summary>
            public Dictionary<int, ScoutSnapshot> Watch { get; set; } = [];
            public List<SavedSearch> Searches { get; set; } = [];
        }

        sealed record KeyValue(string Key, int Value);

        /// <summary>A named set of filter values, as the controls hold them.</summary>
        sealed class SavedSearch
        {
            public string Name { get; set; } = "";
            public string PlayerName { get; set; } = "";
            public int Position { get; set; }
            public int Familiarity { get; set; } = 1;
            public string? Role { get; set; }
            public int Goal { get; set; } = 1;
            public int MinAge { get; set; } = 15;
            public int MaxAge { get; set; } = 45;
            public int MinCa { get; set; }
            public int MinPa { get; set; }
            public long MaxValue { get; set; }
            public long MaxWage { get; set; }
            public string Nation { get; set; } = "";
            public string Division { get; set; } = "";
            public string Club { get; set; } = "";
            public int Expiry { get; set; }
            public bool ReleaseOnly { get; set; }
            public long MaxRelease { get; set; }
            public bool Bargains { get; set; }
            public bool HideAgreed { get; set; } = true;
            public bool HideLoaned { get; set; } = true;
            public bool ExcludeMine { get; set; } = true;
            public bool OnlyShortlist { get; set; }
            public List<KeyValue> Minimums { get; set; } = [];
            public List<KeyValue> Weights { get; set; } = [];
        }

        static string StoreFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fm27Editor", "scout.json");

        static readonly FocusStat[] Stats = FocusStats.Where(s => s.Key.StartsWith("A:") || s.Key.StartsWith("P:")).ToArray();
        static readonly IBrush Good = UiKit.Brush("#22C55E"), Fine = UiKit.Brush("#F8FAFC"), Weak = UiKit.Brush("#94A3B8"), Bad = UiKit.Brush("#F87171");

        GameSession? session;
        IReadOnlyList<PlayerRecord> players = [];
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        ulong? myClub;
        Gender? myGender;
        readonly HashSet<int> shortlist;
        readonly ScoutStore store;
        /// <summary>Set when scout.json could not be read: it is then never overwritten.</summary>
        string? storeError;
        readonly Dictionary<int, string> changes = [];
        PlayerRecord? similarTarget;
        readonly Control filterPanel;
        Window? filterDialog;
        readonly TextBlock filterSummary = new() { Foreground = UiKit.TextMuted, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        readonly ComboBox savedBox = new() { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Kayıtlı arama seç" };
        readonly TextBox saveName = Input("Arama adı");
        CancellationTokenSource? searchCts;
        ScoutCriteria lastCriteria = new();
        List<ScoutRow> rows = [];

        readonly TextBlock status = new() { Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly DataGrid grid = ToolGrid.Create();
        DataGridColumn? similarityColumn, squadColumn, changesColumn;
        readonly StackPanel detail = new() { Spacing = 6, Margin = new Thickness(12) };

        readonly TextBox nameBox = Input("İsim");
        readonly ComboBox posBox = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        readonly ComboBox famBox = new() { HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { "Doğal (18+)", "Yetkin (15+)", "Oynayabilir (10+)" }, SelectedIndex = 1 };
        readonly ComboBox roleBox = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        readonly ComboBox goalBox = new() { HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { "Hazır oyuncu", "Dengeli", "Gelecek yıldızı" }, SelectedIndex = 1 };
        readonly NumericUpDown minAge = Number(15, 45, 15), maxAge = Number(15, 45, 45), minCa = Number(0, 200, 0), minPa = Number(0, 200, 0);
        readonly NumericUpDown maxValue = Money(), maxWage = Money();
        readonly TextBox nationBox = Input("Uyruk"), divisionBox = Input("Lig"), clubBox = Input("Kulüp");
        readonly ComboBox expiryBox = new()
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, SelectedIndex = 0,
            ItemsSource = new[] { "Hepsi", "Sadece serbest oyuncular", "Serbest ya da 6 ay içinde bitenler (ön sözleşme)", "Serbest ya da 1 yıl içinde bitenler" },
        };
        readonly CheckBox releaseOnly = new() { Content = "Serbest kalma maddesi olanlar" };
        readonly NumericUpDown maxRelease = Money();
        readonly CheckBox bargainsOnly = new() { Content = "Sadece fırsat transferleri" };
        readonly CheckBox hideAgreed = new() { Content = "Başka kulüple ya da yeni sözleşmede anlaşmışları gizle", IsChecked = true };
        readonly CheckBox hideLoaned = new() { Content = "Kiralıkta oynayanları gizle", IsChecked = true };
        /// <summary>Player ID to the future transfer he agreed (club and date), read at connect.</summary>
        Dictionary<int, string> agreed = [];
        readonly CheckBox excludeMine = new() { Content = "Kendi kulübümü hariç tut", IsChecked = true };
        readonly CheckBox onlyShortlist = new() { Content = "Sadece kısa listem" };
        readonly List<(string Key, int Value)> minimums = [];
        readonly List<(string Key, int Weight)> weights = [];
        readonly StackPanel minimumList = new() { Spacing = 2 }, weightList = new() { Spacing = 2 };
        List<PhaseRole?> roles = [];

        public ScoutWindow()
        {
            Title = "FM27 Scout";
            Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://Fm27Editor/Assets/icon.png")));
            Width = 1500;
            Height = 880;
            MinWidth = 1100;
            MinHeight = 600;
            Background = UiKit.WindowBg;
            Foreground = UiKit.TextPrimary;
            FontSize = 13;
            store = LoadStore(out storeError);
            shortlist = store.Shortlist.ToHashSet();
            FillSaved();
            _ = Catalog();

            posBox.ItemsSource = new[] { "Hepsi" }.Concat(DeskPositions.Select(PositionTr)).ToList();
            posBox.SelectedIndex = 0;
            posBox.SelectionChanged += (_, _) => FillRoles();
            FillRoles();

            BuildGrid();
            grid.SelectionChanged += (_, _) => ShowDetail(grid.SelectedItem as ScoutRow);
            // Copy names to paste into FM's search: Ctrl+C, double-click or the right-click menu.
            grid.KeyDown += async (_, e) =>
            {
                if (e.Key != Key.C || !Shortcuts.Only(e.KeyModifiers)) return;
                e.Handled = true;
                await CopyNamesAsync(SelectedRows());
            };
            grid.DoubleTapped += async (_, _) => { if (grid.SelectedItem is ScoutRow row) await CopyNamesAsync([row]); };
            var copyName = new MenuItem { Header = Shortcuts.Label("İsmi kopyala (Ctrl+C)") };
            copyName.Click += async (_, _) => await CopyNamesAsync(SelectedRows());
            var copyAll = new MenuItem { Header = "Listedeki tüm isimleri kopyala" };
            copyAll.Click += async (_, _) => await CopyNamesAsync(rows);
            grid.ContextMenu = new ContextMenu { Items = { copyName, copyAll } };

            filterPanel = BuildFilters();
            var openFilters = ActionButton(Shortcuts.Label("Filtreler (Ctrl+F)"), OpenFiltersAsync);
            openFilters.Classes.Add("accent");
            var connect = ActionButton("Oyuna bağlan / Yenile", ConnectAsync);
            var export = ActionButton("CSV'ye aktar", ExportAsync);
            var top = new DockPanel { Margin = new Thickness(12, 10, 12, 6), LastChildFill = true };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            buttons.Children.Add(openFilters);
            buttons.Children.Add(connect);
            buttons.Children.Add(export);
            DockPanel.SetDock(buttons, Dock.Right);
            top.Children.Add(buttons);
            var title = new TextBlock { Text = "FM27 SCOUT", FontSize = 17, FontWeight = FontWeight.Bold, Foreground = DevPurple, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            DockPanel.SetDock(title, Dock.Left);
            top.Children.Add(title);
            top.Children.Add(status);

            var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,330"), Margin = new Thickness(12, 0, 12, 12) };
            Grid.SetColumn(grid, 0);
            body.Children.Add(grid);
            var detailView = new ScrollViewer { Content = UiKit.Card("Oyuncu", detail), Margin = new Thickness(8, 0, 0, 0) };
            Grid.SetColumn(detailView, 1);
            body.Children.Add(detailView);

            filterSummary.Margin = new Thickness(12, 0, 12, 6);
            var root = new DockPanel();
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);
            DockPanel.SetDock(filterSummary, Dock.Top);
            root.Children.Add(filterSummary);
            root.Children.Add(body);
            Content = root;
            UpdateFilterSummary();
            KeyDown += async (_, e) =>
            {
                if (e.Key != Key.F || !Shortcuts.Only(e.KeyModifiers)) return;
                e.Handled = true;
                await OpenFiltersAsync();
            };

            status.Text = "Oyunda kariyerin açıkken \"Oyuna bağlan\" düğmesine bas.";
            Opened += async (_, _) =>
            {
                try { await ConnectAsync(); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { status.Text = UserMessage.For(ex); }
            };
        }

        static TextBox Input(string watermark) => new() { Watermark = watermark, HorizontalAlignment = HorizontalAlignment.Stretch };

        static NumericUpDown Number(int min, int max, int value) => new()
        {
            Minimum = min, Maximum = max, Value = value, Increment = 1, FormatString = "0", Width = 70, ShowButtonSpinner = false,
        };

        static NumericUpDown Money() => new()
        {
            Minimum = 0, Maximum = 2_000_000_000, Value = 0, Increment = 100_000, FormatString = "N0", HorizontalAlignment = HorizontalAlignment.Stretch, ShowButtonSpinner = false,
        };

        static TextBlock Caption(string text) => new() { Text = text, Foreground = UiKit.TextMuted, Margin = new Thickness(0, 6, 0, 1) };

        static StackPanel Pair(Control a, Control b)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            row.Children.Add(a);
            row.Children.Add(new TextBlock { Text = "–", VerticalAlignment = VerticalAlignment.Center, Foreground = UiKit.TextMuted });
            row.Children.Add(b);
            return row;
        }

        Button ActionButton(string text, Func<Task> click)
        {
            var button = new Button { Content = text };
            button.Click += async (_, _) =>
            {
                button.IsEnabled = false;
                try { await click(); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { status.Text = UserMessage.For(ex); }
                finally { button.IsEnabled = true; }
            };
            return button;
        }

        List<ScoutRow> SelectedRows() => grid.SelectedItems.OfType<ScoutRow>().ToList();

        /// <summary>Puts the players' names on the clipboard, one per line, to paste into the game's search box.</summary>
        async Task CopyNamesAsync(IReadOnlyList<ScoutRow> picked)
        {
            if (picked.Count == 0) { status.Text = "Önce listeden oyuncu seç."; return; }
            if (Clipboard is not { } clipboard) { status.Text = "Pano kullanılamıyor."; return; }
            try
            {
                await clipboard.SetTextAsync(string.Join(Environment.NewLine, picked.Select(r => r.Player.DisplayName)));
                status.Text = picked.Count == 1
                    ? $"\"{picked[0].Player.DisplayName}\" kopyalandı; oyunda arama kutusuna Ctrl+V ile yapıştır."
                    : $"{picked.Count} oyuncunun adı alt alta kopyalandı.";
            }
            catch (Exception ex) { status.Text = "Kopyalanamadı: " + UserMessage.For(ex); }
        }

        void FillRoles()
        {
            var position = SelectedPosition();
            roles = [null];
            if (position is { } p) roles.AddRange(Catalog()?.At(p, PossessionPhase.InPossession) ?? Array.Empty<PhaseRole>());
            roleBox.ItemsSource = roles.Select(r => r is null ? "En uygun rolü" : RoleNameTr(r.Id)).ToList();
            roleBox.SelectedIndex = 0;
            roleBox.IsEnabled = position is not null;
        }

        PlayerPosition? SelectedPosition() => posBox.SelectedIndex > 0 ? DeskPositions[posBox.SelectedIndex - 1] : null;

        Control BuildFilters()
        {
            var panel = new StackPanel { Spacing = 2 };
            panel.Children.Add(ToolGrid.ToolSectionHeader("KAYITLI ARAMALAR", true));
            panel.Children.Add(savedBox);
            var load = ActionButton("Yükle ve ara", async () =>
            {
                if (savedBox.SelectedIndex < 0 || savedBox.SelectedIndex >= store.Searches.Count) { status.Text = "Önce kayıtlı bir arama seç."; return; }
                var saved = store.Searches[savedBox.SelectedIndex];
                Apply(saved);
                saveName.Text = saved.Name;
                if (filterDialog is { } dialog) { dialog.Close(true); return; }
                similarTarget = null;
                await SearchAsync();
            });
            var delete = new Button { Content = "Sil" };
            delete.Click += (_, _) =>
            {
                if (savedBox.SelectedIndex < 0 || savedBox.SelectedIndex >= store.Searches.Count) return;
                string name = store.Searches[savedBox.SelectedIndex].Name;
                store.Searches.RemoveAt(savedBox.SelectedIndex);
                TrySave("Kayıtlı aramalar");
                FillSaved();
                status.Text = $"\"{name}\" araması silindi.";
            };
            var savedActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            savedActions.Children.Add(load);
            savedActions.Children.Add(delete);
            panel.Children.Add(savedActions);
            var save = new Button { Content = "Kaydet" };
            save.Click += (_, _) =>
            {
                string name = saveName.Text?.Trim() ?? "";
                if (name.Length == 0) { status.Text = "Aramaya bir ad ver."; return; }
                var current = Capture(name);
                int existing = store.Searches.FindIndex(x => string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase));
                if (existing >= 0) store.Searches[existing] = current; else store.Searches.Add(current);
                TrySave("Kayıtlı aramalar");
                FillSaved();
                savedBox.SelectedIndex = store.Searches.FindIndex(x => x.Name == name);
                status.Text = existing >= 0 ? $"\"{name}\" araması güncellendi." : $"\"{name}\" araması kaydedildi.";
            };
            var saveRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 4, 0, 0) };
            DockPanel.SetDock(save, Dock.Right);
            save.Margin = new Thickness(6, 0, 0, 0);
            saveRow.Children.Add(save);
            saveRow.Children.Add(saveName);
            panel.Children.Add(saveRow);
            panel.Children.Add(ToolGrid.ToolSectionHeader("ARAMA"));
            panel.Children.Add(Caption("Oyuncu adı"));
            panel.Children.Add(nameBox);
            panel.Children.Add(Caption("Mevki"));
            panel.Children.Add(posBox);
            panel.Children.Add(Caption("Mevkide oynama seviyesi"));
            panel.Children.Add(famBox);
            panel.Children.Add(Caption("Rol"));
            panel.Children.Add(roleBox);
            panel.Children.Add(Caption("Hedef"));
            panel.Children.Add(goalBox);
            panel.Children.Add(Caption("Yaş"));
            panel.Children.Add(Pair(minAge, maxAge));
            panel.Children.Add(Caption("En az CA · en az PA"));
            panel.Children.Add(Pair(minCa, minPa));
            panel.Children.Add(Caption("En fazla değer (0 = sınırsız)"));
            panel.Children.Add(maxValue);
            panel.Children.Add(Caption("En fazla haftalık maaş (0 = sınırsız)"));
            panel.Children.Add(maxWage);
            panel.Children.Add(Caption("Uyruk · lig · kulüp (adında geçen)"));
            panel.Children.Add(nationBox);
            panel.Children.Add(divisionBox);
            panel.Children.Add(clubBox);
            var left = panel;
            panel = new StackPanel { Spacing = 2 };
            var right = panel;
            panel.Children.Add(ToolGrid.ToolSectionHeader("SÖZLEŞME VE DURUM", true));
            panel.Children.Add(Caption("Sözleşme bitişi"));
            panel.Children.Add(expiryBox);
            panel.Children.Add(releaseOnly);
            panel.Children.Add(Caption("Serbest kalma maddesi en fazla (0 = sınırsız)"));
            panel.Children.Add(maxRelease);
            panel.Children.Add(bargainsOnly);
            panel.Children.Add(hideAgreed);
            panel.Children.Add(hideLoaned);
            panel.Children.Add(excludeMine);
            panel.Children.Add(onlyShortlist);

            panel.Children.Add(ToolGrid.ToolSectionHeader("ÖZELLİK ALT SINIRLARI"));
            panel.Children.Add(StatPicker(1, 20, 12, "Ekle", (key, value) => { minimums.RemoveAll(m => m.Key == key); minimums.Add((key, value)); RefreshLists(); }));
            panel.Children.Add(minimumList);
            panel.Children.Add(ToolGrid.ToolSectionHeader("ÖZEL AĞIRLIKLAR (ROLÜN YERİNE)"));
            panel.Children.Add(StatPicker(1, 5, 3, "Ekle", (key, value) => { weights.RemoveAll(m => m.Key == key); weights.Add((key, value)); RefreshLists(); }));
            panel.Children.Add(weightList);

            var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,24,*") };
            Grid.SetColumn(left, 0);
            Grid.SetColumn(right, 2);
            columns.Children.Add(left);
            columns.Children.Add(right);
            return columns;
        }

        /// <summary>
        /// Opens the filters in a dialog. OK (or Enter outside a text box) runs the search; Cancel or closing puts the filters back as
        /// they were. A saved search loaded inside the dialog counts as OK.
        /// </summary>
        async Task OpenFiltersAsync()
        {
            if (filterDialog is { } open) { open.Activate(); return; }
            var before = Capture("");
            var ok = new Button { Content = "Tamam", Classes = { "accent" }, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
            var cancel = new Button { Content = "İptal", MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
            var clear = new Button { Content = "Temizle" };
            clear.Click += (_, _) => ClearFilters();
            var footer = new DockPanel { Margin = new Thickness(16, 10), LastChildFill = false };
            var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            right.Children.Add(cancel);
            right.Children.Add(ok);
            DockPanel.SetDock(right, Dock.Right);
            DockPanel.SetDock(clear, Dock.Left);
            footer.Children.Add(right);
            footer.Children.Add(clear);
            var host = new ScrollViewer { Content = filterPanel, Padding = new Thickness(16, 12, 16, 4) };
            var layout = new DockPanel();
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);
            layout.Children.Add(host);
            var dialog = filterDialog = new Window
            {
                Title = "Filtreler", Width = 760, Height = 780, MinWidth = 640, MinHeight = 420, Content = layout,
                Background = UiKit.WindowBg, Foreground = UiKit.TextPrimary, FontSize = 13, Icon = Icon,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            };
            ok.Click += (_, _) => dialog.Close(true);
            cancel.Click += (_, _) => dialog.Close(false);
            dialog.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { e.Handled = true; dialog.Close(false); }
                else if (e.Key == Key.Enter && e.Source is not TextBox) { e.Handled = true; dialog.Close(true); }
            };
            bool accepted;
            try { accepted = await dialog.ShowDialog<bool>(this); }
            finally
            {
                host.Content = null;
                filterDialog = null;
            }
            if (!accepted)
            {
                Apply(before);
                return;
            }
            similarTarget = null;
            UpdateFilterSummary();
            await SearchAsync();
        }

        /// <summary>One line of the filters in use, shown above the table while the filters are closed.</summary>
        void UpdateFilterSummary()
        {
            var c = ReadCriteria();
            var parts = new List<string>();
            if (c.Name.Length > 0) parts.Add($"\"{c.Name}\"");
            if (c.Position is { } pos) parts.Add(PositionTr(pos) + (c.Role is { } role ? $" · {RoleNameTr(role.Id)}" : ""));
            parts.Add(goalBox.SelectedItem as string ?? "");
            if (c.MinAge > 15 || c.MaxAge < 45) parts.Add($"{c.MinAge}-{c.MaxAge} yaş");
            if (c.MinCa > 0) parts.Add($"CA ≥ {c.MinCa}");
            if (c.MinPa > 0) parts.Add($"PA ≥ {c.MinPa}");
            if (c.MaxValue > 0) parts.Add($"değer ≤ {SaleMoney(c.MaxValue)}");
            if (c.MaxWage > 0) parts.Add($"maaş ≤ {SaleMoney(c.MaxWage)}");
            if (c.Nation.Length > 0) parts.Add(c.Nation);
            if (c.Division.Length > 0) parts.Add(c.Division);
            if (c.Club.Length > 0) parts.Add(c.Club);
            if (c.Expiry != ScoutExpiry.Any) parts.Add(expiryBox.SelectedItem as string ?? "");
            if (c.ReleaseClauseOnly) parts.Add("maddesi olanlar");
            if (c.MaxReleaseClause > 0) parts.Add($"madde ≤ {SaleMoney(c.MaxReleaseClause)}");
            if (c.BargainsOnly) parts.Add("sadece fırsatlar");
            if (c.Minimums.Count > 0) parts.Add($"{c.Minimums.Count} özellik sınırı");
            if (c.Weights.Count > 0) parts.Add($"{c.Weights.Count} özel ağırlık");
            if (c.OnlyIds is not null) parts.Add("sadece kısa liste");
            if (!c.HideAgreed) parts.Add("anlaşmışlar dahil");
            if (!c.HideLoaned) parts.Add("kiralıktakiler dahil");
            filterSummary.Text = "Filtre: " + string.Join(" · ", parts.Where(x => x.Length > 0));
        }

        Control StatPicker(int min, int max, int value, string add, Action<string, int> onAdd)
        {
            var stat = new ComboBox { ItemsSource = Stats.Select(s => s.Name).ToList(), Width = 196, PlaceholderText = "Özellik seç" };
            var number = Number(min, max, value);
            number.Width = 44;
            var button = new Button { Content = add };
            button.Click += (_, _) =>
            {
                if (stat.SelectedIndex < 0) return;
                onAdd(Stats[stat.SelectedIndex].Key, (int)(number.Value ?? value));
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            row.Children.Add(stat);
            row.Children.Add(number);
            row.Children.Add(button);
            return row;
        }

        void RefreshLists()
        {
            void Fill<T>(StackPanel list, List<(string Key, T Value)> items, Func<string, T, string> text)
            {
                list.Children.Clear();
                foreach (var (key, val) in items.ToList())
                {
                    var remove = new Button { Content = "Sil", Padding = new Thickness(6, 1) };
                    remove.Click += (_, _) => { items.RemoveAll(i => i.Key == key); RefreshLists(); };
                    var row = new DockPanel { LastChildFill = true };
                    DockPanel.SetDock(remove, Dock.Right);
                    row.Children.Add(remove);
                    row.Children.Add(new TextBlock { Text = text(key, val), VerticalAlignment = VerticalAlignment.Center, Foreground = UiKit.TextSecondary });
                    list.Children.Add(row);
                }
            }
            Fill(minimumList, minimums, (k, v) => $"{FocusName(k)} {(ScoutEngine.IsLowerBetter(k) ? "≤" : "≥")} {v}");
            Fill(weightList, weights, (k, v) => $"{FocusName(k)} × {v}");
        }

        void FillSaved()
        {
            savedBox.ItemsSource = store.Searches.Select(x => x.Name).ToList();
            savedBox.SelectedIndex = -1;
        }

        SavedSearch Capture(string name) => new()
        {
            Name = name,
            PlayerName = nameBox.Text?.Trim() ?? "",
            Position = Math.Max(0, posBox.SelectedIndex),
            Familiarity = Math.Max(0, famBox.SelectedIndex),
            Role = roleBox.SelectedIndex > 0 && roleBox.SelectedIndex < roles.Count ? roles[roleBox.SelectedIndex]?.Id : null,
            Goal = Math.Max(0, goalBox.SelectedIndex),
            MinAge = (int)(minAge.Value ?? 15), MaxAge = (int)(maxAge.Value ?? 45),
            MinCa = (int)(minCa.Value ?? 0), MinPa = (int)(minPa.Value ?? 0),
            MaxValue = (long)(maxValue.Value ?? 0), MaxWage = (long)(maxWage.Value ?? 0),
            Nation = nationBox.Text?.Trim() ?? "", Division = divisionBox.Text?.Trim() ?? "", Club = clubBox.Text?.Trim() ?? "",
            Expiry = Math.Max(0, expiryBox.SelectedIndex),
            ReleaseOnly = releaseOnly.IsChecked == true, MaxRelease = (long)(maxRelease.Value ?? 0),
            Bargains = bargainsOnly.IsChecked == true, HideAgreed = hideAgreed.IsChecked == true, HideLoaned = hideLoaned.IsChecked == true, ExcludeMine = excludeMine.IsChecked == true, OnlyShortlist = onlyShortlist.IsChecked == true,
            Minimums = minimums.Select(m => new KeyValue(m.Key, m.Value)).ToList(),
            Weights = weights.Select(w => new KeyValue(w.Key, w.Weight)).ToList(),
        };

        void Apply(SavedSearch s)
        {
            static int Index(int value, int count) => value >= 0 && value < count ? value : 0;
            nameBox.Text = s.PlayerName;
            posBox.SelectedIndex = Index(s.Position, DeskPositions.Length + 1);
            FillRoles();
            int role = roles.FindIndex(r => r is not null && r.Id == s.Role);
            roleBox.SelectedIndex = role > 0 ? role : 0;
            famBox.SelectedIndex = Index(s.Familiarity, 3);
            goalBox.SelectedIndex = Index(s.Goal, 3);
            minAge.Value = Math.Clamp(s.MinAge, 15, 45); maxAge.Value = Math.Clamp(s.MaxAge, 15, 45);
            minCa.Value = Math.Clamp(s.MinCa, 0, 200); minPa.Value = Math.Clamp(s.MinPa, 0, 200);
            maxValue.Value = Math.Max(0, s.MaxValue); maxWage.Value = Math.Max(0, s.MaxWage);
            nationBox.Text = s.Nation; divisionBox.Text = s.Division; clubBox.Text = s.Club;
            expiryBox.SelectedIndex = Index(s.Expiry, 4);
            releaseOnly.IsChecked = s.ReleaseOnly; maxRelease.Value = Math.Max(0, s.MaxRelease);
            bargainsOnly.IsChecked = s.Bargains; hideAgreed.IsChecked = s.HideAgreed; hideLoaned.IsChecked = s.HideLoaned; excludeMine.IsChecked = s.ExcludeMine; onlyShortlist.IsChecked = s.OnlyShortlist;
            var known = Stats.Select(x => x.Key).ToHashSet();
            minimums.Clear();
            minimums.AddRange(s.Minimums.Where(m => known.Contains(m.Key)).Select(m => (m.Key, Math.Clamp(m.Value, 1, 20))));
            weights.Clear();
            weights.AddRange(s.Weights.Where(w => known.Contains(w.Key)).Select(w => (w.Key, Math.Clamp(w.Value, 1, 5))));
            RefreshLists();
        }

        void ClearFilters()
        {
            nameBox.Text = nationBox.Text = divisionBox.Text = clubBox.Text = "";
            posBox.SelectedIndex = 0;
            famBox.SelectedIndex = 1;
            goalBox.SelectedIndex = 1;
            minAge.Value = 15; maxAge.Value = 45; minCa.Value = 0; minPa.Value = 0; maxValue.Value = 0; maxWage.Value = 0;
            expiryBox.SelectedIndex = 0; releaseOnly.IsChecked = false; maxRelease.Value = 0; bargainsOnly.IsChecked = false; hideAgreed.IsChecked = true; hideLoaned.IsChecked = true; excludeMine.IsChecked = true; onlyShortlist.IsChecked = false;
            minimums.Clear(); weights.Clear();
            similarTarget = null;
            RefreshLists();
        }

        ScoutCriteria ReadCriteria()
        {
            int lo = (int)(minAge.Value ?? 15), hi = (int)(maxAge.Value ?? 45);
            if (lo > hi) (lo, hi) = (hi, lo);
            return new ScoutCriteria
            {
                Name = nameBox.Text?.Trim() ?? "",
                Position = SelectedPosition(),
                MinFamiliarity = famBox.SelectedIndex switch { 0 => 18, 2 => 10, _ => 15 },
                Role = roleBox.SelectedIndex > 0 && roleBox.SelectedIndex < roles.Count ? roles[roleBox.SelectedIndex] : null,
                Goal = goalBox.SelectedIndex switch { 0 => ScoutGoal.Ready, 2 => ScoutGoal.Future, _ => ScoutGoal.Balanced },
                MinAge = lo, MaxAge = hi,
                MinCa = (int)(minCa.Value ?? 0), MinPa = (int)(minPa.Value ?? 0),
                MaxValue = (long)(maxValue.Value ?? 0), MaxWage = (long)(maxWage.Value ?? 0),
                Nation = nationBox.Text?.Trim() ?? "", Division = divisionBox.Text?.Trim() ?? "", Club = clubBox.Text?.Trim() ?? "",
                Expiry = (ScoutExpiry)Math.Clamp(expiryBox.SelectedIndex, 0, 3),
                ReleaseClauseOnly = releaseOnly.IsChecked == true,
                MaxReleaseClause = (long)(maxRelease.Value ?? 0),
                BargainsOnly = bargainsOnly.IsChecked == true,
                HideAgreed = hideAgreed.IsChecked == true,
                HideLoaned = hideLoaned.IsChecked == true,
                ExcludeClub = excludeMine.IsChecked == true,
                OnlyIds = onlyShortlist.IsChecked == true ? shortlist.ToHashSet() : null,
                SimilarTo = similarTarget,
                Minimums = minimums.ToList(),
                Weights = weights.ToList(),
            };
        }

        async Task ConnectAsync()
        {
            status.Text = "Oyuna bağlanılıyor, oyuncular okunuyor…";
            session?.Dispose();
            session = null;
            players = [];
            ToolGrid.SetItems(grid, Array.Empty<ScoutRow>());
            ShowDetail(null);
            var loaded = await Task.Run(() =>
            {
                if (OperatingSystem.IsMacOS()) MacElevation.EnsureHelperInstalled();
                var attached = GameSession.Attach(GameSession.LoadProfiles(Path.Combine(AppContext.BaseDirectory, "offsets")), false);
                try
                {
                    var date = attached.ReadGameDate() ?? DateOnly.FromDateTime(DateTime.Today);
                    var all = attached.Players.LoadAll();
                    foreach (var p in all) p.GameDate = date;
                    ulong? club = null;
                    try
                    {
                        if (attached.Profile.Staff is not null)
                            club = attached.Staff.LoadAll().Where(s => s is { Kind.Manager: true, JobCode: 16, TeamAddress: not 0 })
                                .Select(s => s.Club?.Address).FirstOrDefault(a => a is not null and not 0);
                    }
                    catch (Exception) { club = null; }
                    long? budget = null;
                    if (club is { } c)
                        try { budget = attached.ClubFields.Read(c, ClubField.TransferBudgetRemaining); } catch (Exception) { budget = null; }
                    return (Session: attached, Players: all, Date: date, Club: club, Budget: budget);
                }
                catch { attached.Dispose(); throw; }
            });
            session = loaded.Session;
            players = loaded.Players;
            today = loaded.Date;
            myClub = loaded.Club;
            myGender = myClub is { } mine ? players.FirstOrDefault(p => p.Club?.Address == mine)?.Gender : null;
            if (loaded.Budget is > 0 && (maxValue.Value ?? 0) == 0) maxValue.Value = loaded.Budget.Value;
            string clubName = myClub is { } m ? players.FirstOrDefault(p => p.Club?.Address == m)?.ClubName ?? "" : "";
            status.Text = $"{players.Count:N0} oyuncu okundu · oyun tarihi {DateSetting.Format(today)}" +
                (clubName.Length > 0 ? $" · kulübün {clubName}" : " · menajerin kulübü bulunamadı") +
                (loaded.Budget is { } b ? $" · kalan transfer bütçen {SaleMoney(b)}" : "");
            UpdateFilterSummary();
            agreed = ReadAgreedMoves();
            int changed = TrackShortlist();
            string loadedText = status.Text;
            await SearchAsync();
            status.Text = loadedText + (changed > 0 ? $" · kısa listende {changed} oyuncuda değişiklik var (Değişim sütunu)" : "") +
                (storeError is not null ? " · " + storeError : "");
        }

        async Task SearchAsync()
        {
            if (players.Count == 0) { status.Text = "Önce oyuna bağlan."; return; }
            searchCts?.Cancel();
            var cts = searchCts = new CancellationTokenSource();
            var criteria = lastCriteria = ReadCriteria();
            var all = players;
            var mineAddress = myClub;
            var gender = myGender;
            var list = shortlist.ToHashSet();
            var date = today;
            var reader = session?.Contracts;
            Func<PlayerRecord, ScoutContract?>? contracts = reader is null ? null : (Func<PlayerRecord, ScoutContract?>)ReadContract;
            var moves = agreed;
            bool slow = criteria.ReleaseClauseOnly || criteria.MaxReleaseClause > 0 || criteria.BargainsOnly;
            status.Text = slow ? "Aranıyor; sözleşmeler oyundan okunuyor, biraz sürebilir…" : "Aranıyor…";
            var result = await Task.Run(() => ScoutEngine.Run(all, criteria, date, mineAddress, gender, list, contracts, moves, cts.Token), cts.Token);
            if (cts.IsCancellationRequested) return;
            rows = result.Rows.ToList();
            foreach (var row in rows) row.Changes = row.Player.Id is { } rid && changes.TryGetValue(rid, out var text) ? text : "";
            ShowOptionalColumns(criteria, rows);
            ToolGrid.SetItems(grid, rows);
            string fit = criteria.SimilarTo is { } like ? $"{like.DisplayName} oyuncusuna benzerlik" : criteria.Weights.Count > 0 ? "özel ağırlıkların" : criteria.Role is { } r ? RoleNameTr(r.Id) : criteria.Position is { } p ? $"{PositionTr(p)} için en uygun rolü" : "her oyuncunun en iyi mevkisindeki en uygun rolü";
            status.Text = result.Matched == 0
                ? "Bu şartlara uyan oyuncu yok; yaş, değer ya da özellik sınırlarını genişlet."
                : $"{result.Matched:N0} oyuncu uydu, en iyi {rows.Count} gösteriliyor · rol puanı: {fit} · öneri: {ScoutEngine.GoalWeights(criteria.Goal)}" +
                  (result.SquadBest is { } best ? $" · kadrondaki en iyi {best:0.0}" : "");
            if (rows.Count > 0) grid.SelectedIndex = 0;
        }

        void BuildGrid()
        {
            static string Num(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);
            grid.Columns.Add(ToolGrid.Text<ScoutRow>("★", r => r.Shortlisted ? "★" : "", 30, "Kısa listede", "#FACC15"));
            grid.Columns.Add(ToolGrid.StarText<ScoutRow>("Oyuncu", r => r.Player.DisplayName, 2, 150, "Oyuncu", "#F8FAFC", true));
            grid.Columns.Add(ToolGrid.Number<ScoutRow>("Yaş", r => r.Age?.ToString(CultureInfo.InvariantCulture) ?? "?", 44, "Yaş"));
            grid.Columns.Add(ToolGrid.Text<ScoutRow>("Mevki", r => r.Player.PositionSummary, 110, "Oynayabildiği mevkiler"));
            grid.Columns.Add(ToolGrid.StarText<ScoutRow>("Kulüp", r => r.Player.Club is null ? "Serbest" : r.Player.ClubName, 1.4, 100, "Kulüp"));
            grid.Columns.Add(ToolGrid.Text<ScoutRow>("Uyruk", r => r.Player.NationalityName, 90, "Uyruk"));
            grid.Columns.Add(ToolGrid.Number<ScoutRow>("CA", r => r.Player.CurrentAbility.ToString(CultureInfo.InvariantCulture), 44, "Mevcut yetenek"));
            grid.Columns.Add(ToolGrid.Number<ScoutRow>("PA", r => r.Player.PotentialAbility > 0 ? r.Player.PotentialAbility.ToString(CultureInfo.InvariantCulture) : "?", 44, "Potansiyel yetenek; ? = oyun henüz belirlemedi"));
            grid.Columns.Add(ToolGrid.Number<ScoutRow>("Rol", r => Num(r.Fit), 52, "Rol uyumu (0-100)"));
            grid.Columns.Add(similarityColumn = ToolGrid.Number<ScoutRow>("Benzerlik", r => r.Similarity is { } v ? "%" + v.ToString("0", CultureInfo.InvariantCulture) : "", 70, "Seçtiğin oyuncunun özellik profiline benzerlik"));
            grid.Columns.Add(ToolGrid.Number<ScoutRow>("Öneri", r => Num(r.Score), 56, "Öneri puanı: rol uyumu, potansiyel ve değerin hedefe göre ağırlıklı ortalaması"));
            grid.Columns.Add(squadColumn = ToolGrid.Number<ScoutRow>("Kadroya göre", r => r.VsSquad is { } d ? (d >= 0 ? "+" : "") + Num(d) : "", 84, "Rol puanının kadrondaki bu mevkinin en iyisine farkı"));
            grid.Columns.Add(ToolGrid.Number<ScoutRow>("Değer", r => r.Value is { } v ? SaleMoney(v) : "?", 74, "Oyunun değeri; yoksa benzer oyuncuların ortası", r => r.ValueSource));
            grid.Columns.Add(ToolGrid.Number<ScoutRow>("Maaş", r => r.Player.Contract is { } c ? SaleMoney(c.Wage) : "", 66, "Haftalık maaş"));
            grid.Columns.Add(ToolGrid.Text<ScoutRow>("Sözleşme", r => r.Player.Contract?.Expires is { } e ? DateSetting.Format(e) : "", 86, "Sözleşme bitişi"));
            grid.Columns.Add(ToolGrid.Number<ScoutRow>("Madde", r => r.Contract?.ReleaseFee is { } f ? SaleMoney(f) : "", 70, "Serbest kalma maddesi (asgari bonservis)"));
            grid.Columns.Add(changesColumn = ToolGrid.StarText<ScoutRow>("Değişim", r => r.Changes, 1.6, 90, "Kısa listedeki oyuncunun son bağlanıştan beri değişenleri", "#FACC15"));
            grid.Columns.Add(ToolGrid.StarText<ScoutRow>("Fırsat", r => r.BargainText, 2, 120, "Neden fırsat: serbest, ön sözleşme, satış listesi, ucuz madde, benzerlerinden ucuz", "#22C55E"));
            // Fixed-width columns keep their width: when the window is too narrow the table scrolls sideways instead of
            // squeezing values such as "£34,7M" down to "£3".
            foreach (var column in grid.Columns)
                if (column.Width.UnitType == DataGridLengthUnitType.Pixel) column.MinWidth = column.Width.Value;
            ShowOptionalColumns(null, null);
            ToolGrid.EnableSort<ScoutRow>(grid, new Dictionary<string, Func<ScoutRow, IComparable?>>
            {
                ["★"] = r => r.Shortlisted, ["Oyuncu"] = r => r.Player.DisplayName, ["Yaş"] = r => r.Age, ["Mevki"] = r => r.Player.PositionSummary,
                ["Kulüp"] = r => r.Player.ClubName, ["Uyruk"] = r => r.Player.NationalityName,
                ["CA"] = r => (int)r.Player.CurrentAbility, ["PA"] = r => (int)r.Player.PotentialAbility,
                ["Rol"] = r => r.Fit, ["Öneri"] = r => r.Score, ["Kadroya göre"] = r => r.VsSquad, ["Değer"] = r => r.Value,
                ["Maaş"] = r => r.Player.Contract?.Wage, ["Sözleşme"] = r => r.Player.Contract?.Expires,
                ["Madde"] = r => r.Contract?.ReleaseFee, ["Fırsat"] = r => r.Bargains.Count,
                ["Benzerlik"] = r => r.Similarity, ["Değişim"] = r => r.Changes.Length > 0,
            });
        }

        /// <summary>Likeness, squad comparison and changes appear only when the search fills them, to leave room for the rest.</summary>
        void ShowOptionalColumns(ScoutCriteria? criteria, IReadOnlyList<ScoutRow>? shown)
        {
            if (similarityColumn is not null) similarityColumn.IsVisible = criteria?.SimilarTo is not null;
            if (squadColumn is not null) squadColumn.IsVisible = shown?.Any(r => r.VsSquad is not null) == true;
            if (changesColumn is not null) changesColumn.IsVisible = shown?.Any(r => r.Changes.Length > 0) == true;
        }

        void ShowDetail(ScoutRow? row)
        {
            detail.Children.Clear();
            if (row is null) { detail.Children.Add(new TextBlock { Text = "Listeden bir oyuncu seç.", Foreground = UiKit.TextMuted }); return; }
            var p = row.Player;
            detail.Children.Add(new TextBlock { Text = p.DisplayName, FontSize = 17, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap });
            detail.Children.Add(Line($"{row.Age?.ToString(CultureInfo.InvariantCulture) ?? "?"} yaş · {p.PositionSummary} · {p.NationalityName}"));
            detail.Children.Add(Line($"{(p.Club is null ? "Serbest" : p.ClubName)}{(p.DivisionName.Length > 0 ? " · " + p.DivisionName : "")}"));
            detail.Children.Add(Line($"CA {p.CurrentAbility} · PA {(p.PotentialAbility > 0 ? p.PotentialAbility.ToString(CultureInfo.InvariantCulture) : "?")} · boy {p.Height} cm"));
            string contract = p.Contract is { } c ? $"maaş {SaleMoney(c.Wage)}/hafta · bitiş {DateSetting.Format(c.Expires)}" : "sözleşme yok";
            detail.Children.Add(Line($"Değer {(row.Value is { } v ? SaleMoney(v) : "?")} · {contract}"));
            if (row.ValueSource.Length > 0) detail.Children.Add(Line("Değer: " + row.ValueSource, UiKit.TextMuted));
            if (row.Price is { } price && price != row.Value) detail.Children.Add(Line($"Ödenecek tahmini bedel: {SaleMoney(price)}", Good));
            if (row.Contract is { } terms)
            {
                string transfer = terms.Transfer switch
                {
                    TransferListing.Listed => "satış listesinde", TransferListing.ByRequest => "kendi isteğiyle satış listesinde",
                    TransferListing.NotForSale => "satılık değil", TransferListing.None => "listede değil", _ => "bilinmiyor",
                };
                string loan = terms.Loan switch
                {
                    LoanListing.Listed => "kiralık listesinde", LoanListing.NotForLoan => "kiralık verilmez", LoanListing.None => "listede değil", _ => "bilinmiyor",
                };
                detail.Children.Add(Line($"Transfer: {transfer} · Kiralık: {loan}"));
                var clauses = terms.ReleaseClauses.ToList();
                if (clauses.Count == 0) detail.Children.Add(Line("Sözleşmesinde serbest kalma maddesi yok.", UiKit.TextMuted));
                foreach (var term in clauses)
                    detail.Children.Add(Line($"{ScoutEngine.ReleaseClauseName(term.Type)}{(term.Value > 0 ? ": " + SaleMoney(term.Value) : "")}", DevPurple));
            }
            else if (p.Club is not null) detail.Children.Add(Line("Sözleşme maddeleri okunamadı.", UiKit.TextMuted));
            if (row.Agreed.Length > 0) detail.Children.Add(Line(row.Agreed, Bad));
            if (row.OnLoan) detail.Children.Add(Line(row.Contract?.LoanOption is { } option ? $"Kiralıkta oynuyor; satın alma opsiyonu {SaleMoney(option)}" : "Kiralıkta oynuyor", Bad));
            if (row.Agreed.Length == 0 && !row.OnLoan) foreach (var reason in row.Bargains) detail.Children.Add(Line("Fırsat: " + reason, Good));
            try { detail.Children.Add(Line("Kişilik: " + ScoutingMetrics.Personality(p).Name)); } catch (Exception) { }
            detail.Children.Add(new TextBlock
            {
                Text = $"Öneri {row.Score:0.0} = rol {row.Fit:0.0} · potansiyel {row.Potential:0.0} · değer {row.ValueScore:0.0} ({ScoutEngine.GoalWeights(lastCriteria.Goal)})",
                Foreground = DevPurple, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
            });

            var toggle = new Button { Content = row.Shortlisted ? "Kısa listeden çıkar" : "Kısa listeye ekle", Margin = new Thickness(0, 4, 0, 4) };
            toggle.Click += (_, _) =>
            {
                if (p.Id is not { } id) return;
                row.Shortlisted = !row.Shortlisted;
                if (row.Shortlisted)
                {
                    shortlist.Add(id);
                    store.Watch[id] = ScoutEngine.Snapshot(p, row.Value, row.Contract ?? ReadContract(p), today);
                }
                else shortlist.Remove(id);
                TrySave("Kısa liste");
                ToolGrid.SetItems(grid, rows);
                grid.SelectedItem = row;
            };
            var similar = ActionButton("Benzerlerini bul", async () =>
            {
                similarTarget = p;
                await SearchAsync();
            });
            ToolTip.SetTip(similar, "Bu oyuncunun özellik profiline en çok benzeyenleri, soldaki filtrelerle (yaş, değer, sözleşme…) arar. Ara düğmesi normal aramaya döner.");
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 4, 0, 4) };
            toggle.Margin = new Thickness(0);
            var copy = ActionButton("İsmi kopyala", () => CopyNamesAsync([row]));
            actions.Children.Add(copy);
            actions.Children.Add(toggle);
            actions.Children.Add(similar);
            detail.Children.Add(actions);
            if (row.Changes.Length > 0) detail.Children.Add(Line("Değişim: " + row.Changes, UiKit.Brush("#FACC15")));
            if (row.Similarity is { } likeness && similarTarget is { } target)
                detail.Children.Add(Line($"{target.DisplayName} oyuncusuna benzerlik %{likeness:0}", DevPurple));

            detail.Children.Add(ToolGrid.ToolSectionHeader("EN UYGUN ROLLERİ"));
            if (Catalog() is { } catalog)
            {
                var best = PositionsFor(p).SelectMany(pos => catalog.At(pos, PossessionPhase.InPossession)
                        .Select(r => (Role: r, Position: pos, Score: RoleScoreOf(new RoleChoice(r, pos, ""), p, null))))
                    .OrderByDescending(x => x.Score).Take(5);
                foreach (var (role, pos, score) in best)
                    detail.Children.Add(Line($"{score:0.0}  {RoleNameTr(role.Id)} · {PositionTr(pos)}"));
            }
            else detail.Children.Add(Line("Rol kataloğu bulunamadı.", UiKit.TextMuted));

            bool keeper = BestPosition(p) == PlayerPosition.Goalkeeper;
            var groups = keeper
                ? new[] { ("KALECİLİK", AttributeGroup.Goalkeeping), ("ZİHİNSEL", AttributeGroup.Mental), ("FİZİKSEL", AttributeGroup.Physical) }
                : new[] { ("TEKNİK", AttributeGroup.Technical), ("ZİHİNSEL", AttributeGroup.Mental), ("FİZİKSEL", AttributeGroup.Physical) };
            foreach (var (title, group) in groups)
            {
                detail.Children.Add(ToolGrid.ToolSectionHeader(title));
                var keys = Enum.GetValues<PlayerAttribute>().Where(a => PlayerAttributeInfo.GroupOf(a) == group).Select(a => "A:" + a);
                detail.Children.Add(StatTable(p, keys));
            }
            detail.Children.Add(ToolGrid.ToolSectionHeader("GİZLİ VE KARAKTER"));
            string[] hidden = ["A:Consistency", "A:ImportantMatches", "A:Versatility", "A:InjuryProneness", "A:Dirtiness"];
            detail.Children.Add(StatTable(p, hidden.Concat(Enum.GetValues<PersonalityAttribute>().Select(q => "P:" + q))));
        }

        static TextBlock Line(string text, IBrush? color = null) => new() { Text = text, Foreground = color ?? UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap };

        static Control StatTable(PlayerRecord p, IEnumerable<string> keys)
        {
            var table = new Grid { ColumnDefinitions = new ColumnDefinitions("*,34") };
            int row = 0;
            foreach (var key in keys)
            {
                if (key is "A:LeftFoot" or "A:RightFoot") continue;
                table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                string name = FocusName(key).Replace("Kaleci: ", "").Replace("Gizli: ", "").Replace("Karakter: ", "");
                var label = new TextBlock { Text = name, Foreground = UiKit.TextSecondary, TextTrimming = TextTrimming.CharacterEllipsis };
                int? value = ScoutEngine.Stat(p, key);
                bool lower = ScoutEngine.IsLowerBetter(key);
                IBrush color = value is not { } v ? UiKit.TextMuted : (lower ? 21 - v : v) switch { >= 16 => Good, >= 11 => Fine, >= 6 => Weak, _ => Bad };
                var number = new TextBlock { Text = value?.ToString(CultureInfo.InvariantCulture) ?? "?", Foreground = color, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Right };
                Grid.SetRow(label, row); Grid.SetRow(number, row); Grid.SetColumn(number, 1);
                table.Children.Add(label);
                table.Children.Add(number);
                row++;
            }
            return table;
        }

        async Task ExportAsync()
        {
            if (rows.Count == 0) { status.Text = "Aktarılacak sonuç yok."; return; }
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "CSV'ye aktar", SuggestedFileName = $"fm27-scout-{today:yyyy-MM-dd}.csv", DefaultExtension = "csv",
                FileTypeChoices = [new FilePickerFileType("CSV") { Patterns = ["*.csv"] }],
            });
            if (file is null) return;
            var inv = CultureInfo.InvariantCulture;
            static string Cell(string s) => s.Contains(';') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
            var csv = new StringBuilder();
            csv.AppendLine("Oyuncu;Yaş;Mevki;Kulüp;Lig;Uyruk;CA;PA;Rol puanı;Öneri;Kadroya göre;Değer;Maaş;Sözleşme bitişi;Serbest kalma maddesi;Fırsat;Kısa liste");
            foreach (var r in rows)
            {
                var p = r.Player;
                csv.AppendLine(string.Join(';', new[]
                {
                    Cell(p.DisplayName), r.Age?.ToString(inv) ?? "", Cell(p.PositionSummary), Cell(p.Club is null ? "Serbest" : p.ClubName), Cell(p.DivisionName),
                    Cell(p.NationalityName), p.CurrentAbility.ToString(inv), p.PotentialAbility > 0 ? p.PotentialAbility.ToString(inv) : "",
                    r.Fit.ToString("0.0", inv), r.Score.ToString("0.0", inv), r.VsSquad?.ToString("0.0", inv) ?? "", r.Value?.ToString(inv) ?? "",
                    p.Contract?.Wage.ToString(inv) ?? "", p.Contract?.Expires?.ToString("yyyy-MM-dd", inv) ?? "",
                    r.Contract?.ReleaseFee?.ToString(inv) ?? "", Cell(r.BargainText), r.Shortlisted ? "evet" : "",
                }));
            }
            await using var stream = await file.OpenWriteAsync();
            stream.SetLength(0);
            await using var writer = new StreamWriter(stream, new UTF8Encoding(true));
            await writer.WriteAsync(csv.ToString());
            status.Text = $"{rows.Count} oyuncu {file.Name} dosyasına aktarıldı.";
        }

        static ScoutStore LoadStore(out string? error)
        {
            error = null;
            try { return File.Exists(StoreFile) ? JsonSerializer.Deserialize<ScoutStore>(File.ReadAllText(StoreFile)) ?? new ScoutStore() : new ScoutStore(); }
            catch (Exception ex) { error = $"{StoreFile} okunamadı ({ex.Message}); kısa liste ve kayıtlı aramalar bu açılışta kaydedilmeyecek."; return new ScoutStore(); }
        }

        void SaveStore()
        {
            if (storeError is not null) throw new InvalidOperationException(storeError);
            store.Shortlist = shortlist.OrderBy(x => x).ToList();
            foreach (int id in store.Watch.Keys.Where(id => !shortlist.Contains(id)).ToList()) store.Watch.Remove(id);
            Directory.CreateDirectory(Path.GetDirectoryName(StoreFile)!);
            string temp = StoreFile + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(store, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, StoreFile, true);
        }

        void TrySave(string what)
        {
            try { SaveStore(); }
            catch (Exception ex) { status.Text = $"{what} kaydedilemedi: {UserMessage.For(ex)}"; }
        }

        ScoutContract? ReadContract(PlayerRecord p)
        {
            if (session is not { } s || p.Club is null || p.Contract is null) return null;
            ScoutContract? contract;
            try { contract = s.Contracts.Read(p) is { } d ? new ScoutContract(d.Transfer, d.Loan, d.Terms) : null; }
            catch (Exception) { return null; }
            if (contract is null || !OnLoan(p)) return contract;
            try
            {
                // The game stores -1 for "no option to buy".
                var loan = s.ReadCurrentLoan(p);
                return loan is { Status: CurrentLoanStatus.Present, Amounts.AgreedPrice: > 0 } ? contract with { LoanOption = loan.Amounts!.AgreedPrice } : contract;
            }
            catch (Exception) { return contract; }
        }

        /// <summary>Every pending future transfer of the save, as "club ile anlaştı, date tarihinde gidecek"; empty when the game build cannot read them.</summary>
        Dictionary<int, string> ReadAgreedMoves()
        {
            var result = new Dictionary<int, string>();
            if (session is not { } s) return result;
            try
            {
                foreach (var (p, transfer) in s.FutureTransfers.ReadAll(players))
                    if (p.Id is { } id)
                        result[id] = $"{(string.IsNullOrWhiteSpace(transfer.Offer.To) ? "Başka kulüple" : transfer.Offer.To + " ile")} anlaştı, {DateSetting.Format(transfer.Date)} tarihinde gidecek";
            }
            catch (Exception) { }
            return result;
        }

        long? ValueOf(PlayerRecord p) => SaleValue(p, players).Value;

        /// <summary>
        /// Compares every shortlisted player with what was seen at the last connect, keeps the differences for this session and
        /// stores the new state. A snapshot from a later game date than now (an older save) is replaced without comparing.
        /// </summary>
        int TrackShortlist()
        {
            changes.Clear();
            var byId = players.Where(p => p.Id is not null).GroupBy(p => p.Id!.Value).ToDictionary(g => g.Key, g => g.First());
            foreach (int id in shortlist)
            {
                if (!byId.TryGetValue(id, out var p)) continue;
                var now = ScoutEngine.Snapshot(p, ValueOf(p), ReadContract(p), today);
                if (store.Watch.TryGetValue(id, out var before) && before.Seen <= today)
                {
                    var list = ScoutEngine.Changes(before, now, SaleMoney, DateSetting.Format);
                    if (list.Count > 0) changes[id] = $"{string.Join(" · ", list)} (son bakış {DateSetting.Format(before.Seen)})";
                }
                store.Watch[id] = now;
            }
            if (shortlist.Count > 0) TrySave("Kısa liste");
            return changes.Count;
        }

        protected override void OnClosed(EventArgs e)
        {
            searchCts?.Cancel();
            session?.Dispose();
            session = null;
            base.OnClosed(e);
        }
    }
}
