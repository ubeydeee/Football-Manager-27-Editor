using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>Gelişim Merkezi: players for a bulk plan, and the development report of the planned players.</summary>
public sealed partial class MainWindow
{
    /// <summary>Our club's players with tick boxes; the ticked ones go to the bulk plan (template, targets, role or meta).</summary>
    /// <param name="bulkPa">Pick players and give them all one PA (1-200) instead of opening the bulk plan.</param>
    void ShowBulkPicker(bool bulkPa = false)
    {
        if (backend.Data is not { } data) { FocusSay("Önce Load Game ile kariyeri yükle."); return; }
        if (MyClubAddress() is not { } club) { FocusSay("Menajerinin kulübü bulunamadı."); return; }
        var today = backend.Session.ReadGameDate();
        var players = data.Players.Where(p => p.Club?.Address == club && p.Id is not null).GroupBy(p => p.Id).Select(g => g.First())
            .OrderByDescending(p => p.PotentialAbility).ToList();
        int? AgeOf(PlayerRecord p) => today is { } t ? p.AgeOn(t) : p.Age;
        var boxes = players.Select(p => new CheckBox { Content = $"{p.DisplayName}  ·  {AgeOf(p)?.ToString() ?? "?"} yaş  ·  {p.PositionSummary}  ·  CA {p.CurrentAbility}/{p.PotentialAbility}" }).ToList();
        var list = new StackPanel { Spacing = 2 };
        foreach (var b in boxes) list.Children.Add(b);
        Window? window = null;
        var all = FocusButton("Hepsini seç", () => boxes.ForEach(b => b.IsChecked = true));
        var young = FocusButton("21 yaş ve altını seç", () => { for (int i = 0; i < boxes.Count; i++) boxes[i].IsChecked = AgeOf(players[i]) is <= 21; });
        var none = FocusButton("Temizle", () => boxes.ForEach(b => b.IsChecked = false));
        var paValue = new TextBox { Width = 64, Watermark = "1-200" };
        var paResult = DevText("", 12.5, UiKit.TextSecondary);
        paResult.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        // Gives every ticked player a PA worked out from his current one (a typed value or a step), clamped to 1-200.
        void ApplyPa(string title, Func<int, int> target, string done1)
        {
            var chosen = players.Where((_, i) => boxes[i].IsChecked == true).ToList();
            if (chosen.Count == 0) { paResult.Text = "Önce en az bir oyuncu işaretle."; return; }
            int done = 0;
            var failed = new List<string>();
            using (backend.Edits.Group("Player", "Gelişim Merkezi", title))
                foreach (var p in chosen)
                {
                    var fresh = backend.Session.Players.Reload(p.Address) is { } r && r.Id == p.Id ? r : p;
                    int pa = Math.Clamp(target(fresh.PotentialAbility), 1, PlayerWriter.MaxAbility);
                    if (pa == fresh.PotentialAbility) continue;
                    try { backend.Edits.Execute("Player", fresh.DisplayName, "Potential ability", () => backend.Session.Writer.SetPotentialAbility(fresh, pa)); done++; }
                    catch (Exception ex) { failed.Add($"{fresh.DisplayName}: {UserMessage.For(ex)}"); }
                }
            paResult.Text = $"{done} oyuncu: {done1}." + (failed.Count > 0 ? $" {failed.Count} oyuncu değişmedi ({string.Join("; ", failed.Take(3))})." : "") + " Continue in FM to see updates.";
        }
        var paStep = new TextBox { Width = 48, Text = Math.Clamp(Store().Settings.PaStep, 1, 50).ToString(CultureInfo.InvariantCulture) };
        int Step()
        {
            int step = int.TryParse(paStep.Text, out int v) ? Math.Clamp(v, 1, 50) : 1;
            if (Store().Settings.PaStep != step) { Store().Settings.PaStep = step; SaveFocus(); }
            return step;
        }
        var paDown = FocusButton("PA -", () => { int st = Step(); ApplyPa($"Toplu PA -{st}", pa => pa - st, $"PA {st} azaldı"); });
        var paUp = FocusButton("PA +", () => { int st = Step(); ApplyPa($"Toplu PA +{st}", pa => pa + st, $"PA {st} arttı"); });
        var next = FocusButton(bulkPa ? "PA'yı uygula" : "Devam", () =>
        {
            if (!bulkPa)
            {
                var chosen = players.Where((_, i) => boxes[i].IsChecked == true).ToList();
                if (chosen.Count == 0) { FocusSay("Önce en az bir oyuncu işaretle."); return; }
                window?.Close(); ShowBulkFocusPlan(chosen); return;
            }
            if (!int.TryParse(paValue.Text, out int pa) || pa is < 1 or > PlayerWriter.MaxAbility) { paResult.Text = $"PA 1 ile {PlayerWriter.MaxAbility} arasında olmalı."; return; }
            ApplyPa($"Toplu PA {pa}", _ => pa, $"PA {pa} oldu");
        });
        next.Classes.Add("accent");
        var content = new DockPanel { Margin = new Thickness(14), LastChildFill = true };
        var top = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(DevText(bulkPa ? "TOPLU PA: OYUNCULARI SEÇ" : "TOPLU PLAN: OYUNCULARI SEÇ", 15, DevPurple, true));
        if (bulkPa) top.Children.Add(FocusRow(FocusLabel("Yeni PA"), paValue, FocusLabel("Adım"), paStep, paDown, paUp));
        top.Children.Add(FocusRow(all, young, none, next));
        if (bulkPa) top.Children.Add(paResult);
        DockPanel.SetDock(top, Dock.Top);
        content.Children.Add(top);
        content.Children.Add(new ScrollViewer { Content = list });
        window = new Window
        {
            Title = bulkPa ? "Toplu PA" : "Toplu plan", Width = 640, Height = 700, Background = UiKit.WindowBg, Content = content,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        window.Show(this);
    }

    /// <summary>The snapshot (date, values) closest to <paramref name="days"/> game days before <paramref name="today"/>, at least that old;
    /// the oldest one when none is that old.</summary>
    static (DateOnly Date, Dictionary<string, int> Values)? SnapshotBefore(FocusPlan plan, DateOnly today, int days)
    {
        (DateOnly Date, Dictionary<string, int> Values)? best = null, oldest = null;
        foreach (var entry in plan.Snapshots)
        {
            var parts = entry.Split('|');
            if (parts.Length != 2 || !DateOnly.TryParseExact(parts[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
            var values = new Dictionary<string, int>();
            foreach (var pair in parts[1].Split(';'))
            {
                int eq = pair.LastIndexOf('=');
                if (eq > 0 && int.TryParse(pair[(eq + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) values[pair[..eq]] = v;
            }
            oldest ??= (date, values);
            if (today.DayNumber - date.DayNumber >= days) best = (date, values);
        }
        return best ?? oldest;
    }

    /// <summary>CA of the history entry closest to <paramref name="days"/> game days ago (at least that old); null when there is none.</summary>
    static int? CaBefore(FocusPlan plan, DateOnly today, int days)
    {
        int? ca = null;
        foreach (var (date, value) in ParseHistory(plan))
            if (today.DayNumber - date.DayNumber >= days) ca = value;
        return ca;
    }

    /// <summary>
    /// Every planned player: CA gained in the last 7 and 30 game days, the values that changed since about a week and a month ago,
    /// the free targets and the finish estimate. Values are recorded about once a game week while the plan runs.
    /// </summary>
    void ShowDevelopmentReport()
    {
        if (backend.Data is not { } data) { FocusSay("Önce Load Game ile kariyeri yükle."); return; }
        var session = backend.Session;
        if (session.ReadGameDate() is not { } today) { FocusSay("Oyun tarihi okunamadı."); return; }
        var store = Store();
        var byId = new Dictionary<int, PlayerRecord>();
        foreach (var p in data.Players) if (p.Id is { } id && store.Plans.ContainsKey(id)) byId.TryAdd(id, p);
        var list = new StackPanel { Spacing = 10 };
        int shown = 0;
        foreach (var (id, plan) in store.Plans.OrderByDescending(kv => kv.Value.Active))
        {
            if (!byId.TryGetValue(id, out var record) || plan.Steps.Count == 0 && plan.Targets.Count == 0 && plan.History.Count == 0) continue;
            var p = session.Players.Reload(record.Address) is { } fresh && fresh.Id == id ? fresh : record;
            shown++;
            var box = new StackPanel { Spacing = 3 };
            string running = focusRunning.ContainsKey(id) ? "çalışıyor" : plan.Active ? "otomatik" : "duruyor";
            box.Children.Add(DevText($"{p.DisplayName}  ·  CA {p.CurrentAbility} / PA {p.PotentialAbility}  ·  plan {plan.Done}/{plan.Steps.Count} ({running})", 14, UiKit.TextPrimary, true));
            string Gain(int days) => CaBefore(plan, today, days) is { } before ? $"{(p.CurrentAbility - before >= 0 ? "+" : "")}{p.CurrentAbility - before}" : "veri yok";
            box.Children.Add(DevText($"CA son 7 gün: {Gain(7)}  ·  son 30 gün: {Gain(30)}", 12.5, UiKit.TextSecondary));
            foreach (var (days, label) in new[] { (7, "Son hafta"), (30, "Son ay") })
            {
                if (SnapshotBefore(plan, today, days) is not { } snap) { box.Children.Add(DevText($"{label}: değer kaydı yok (plan çalıştıkça haftada bir kaydedilir).", 12, UiKit.TextMuted)); break; }
                var changes = snap.Values.Select(kv => (kv.Key, Old: kv.Value, Now: FocusValue(p, kv.Key))).Where(x => x.Now != x.Old)
                    .Select(x => $"{FocusName(x.Key).Replace("Gizli: ", "").Replace("Karakter: ", "").Replace("Mevki: ", "")} {x.Old}→{x.Now}").ToList();
                var line = DevText($"{label} ({snap.Date:dd.MM.yyyy}'den beri): " + (changes.Count == 0 ? "değişen yok" : string.Join(", ", changes)), 12, changes.Count == 0 ? UiKit.TextMuted : UiKit.TextSecondary);
                line.TextWrapping = TextWrapping.Wrap;
                box.Children.Add(line);
            }
            if (plan.Targets.Count > 0)
            {
                var targets = DevText("Hedefler: " + string.Join(", ", plan.Targets.Select(t =>
                    $"{FocusName(t.Key).Replace("Gizli: ", "").Replace("Karakter: ", "").Replace("Mevki: ", "")} {FocusValue(p, t.Key)}→{t.Target}")), 12, UiKit.TextSecondary);
                targets.TextWrapping = TextWrapping.Wrap;
                box.Children.Add(targets);
            }
            if (plan.Steps.Count > 0)
            {
                var estimate = EstimateSteps(p, plan.Steps, plan.Done, new Dictionary<string, int>());
                double need = Math.Max(0, estimate.Sum(e => e.Cost) - plan.Saved);
                box.Children.Add(DevText(FinishEstimate(plan, need, Math.Max(0, p.PotentialAbility - p.CurrentAbility)), 12, DevGreen));
            }
            if (plan.Note.Length > 0) box.Children.Add(DevText(plan.Note, 12, DevAmber));
            list.Children.Add(new Border { Background = UiKit.SurfaceAlt, Padding = new Thickness(10, 8), Child = box });
        }
        if (shown == 0) list.Children.Add(DevText("Planı olan oyuncu yok.", 13, UiKit.TextMuted));
        var content = new StackPanel { Spacing = 8, Margin = new Thickness(14) };
        content.Children.Add(DevText($"GELİŞİM RAPORU · {today:dd.MM.yyyy}", 15, DevPurple, true));
        content.Children.Add(list);
        new Window
        {
            Title = "Gelişim raporu", Width = 900, Height = 760, Background = UiKit.WindowBg,
            Content = new ScrollViewer { Content = content }, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        }.Show(this);
    }
}
