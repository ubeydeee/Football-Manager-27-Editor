using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>Uyarılar, kadro gelişim panosu, sezon raporu ve gençlere otomatik plan.</summary>
public sealed partial class MainWindow
{
    /// <summary>A short warning for the player's plan, or null when there is nothing to look at.</summary>
    string? FocusWarning(PlayerRecord player, FocusPlan plan)
    {
        if (plan.Steps.Count == 0) return null;
        if (plan.Done >= plan.Steps.Count) return "Plan bitti";
        if (player.CurrentAbility >= player.PotentialAbility) return "PA dolu";
        if (plan.Note.StartsWith("Koruma", StringComparison.Ordinal)) return "Koruma";
        if (plan.Note.StartsWith("Koşul", StringComparison.Ordinal)) return "Koşul";
        double need = Math.Max(0, EstimateSteps(player, plan.Steps, plan.Done, []).Sum(e => e.Cost) - plan.Saved);
        if (need > player.PotentialAbility - player.CurrentAbility + 0.5) return "PA'yı aşıyor";
        return null;
    }

    /// <summary>The club of the player's manager in this save, or null when none is found.</summary>
    ulong? MyClubAddress()
    {
        try
        {
            if (backend.Data is null) return null;
            return ReadCurrentHumanManagers(backend.Session).Select(m => m.Club?.Address).FirstOrDefault(a => a is not null and not 0);
        }
        catch (Exception) { return null; }
    }

    static string Today(DateOnly? date) => (date ?? DateOnly.FromDateTime(DateTime.Today)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>After Load Game: a plan by the best in-possession role for every young player of the club without one.</summary>
    async Task FocusAutoYouthAsync(LoadedGameData data)
    {
        var settings = Store().Settings;
        if (!settings.AutoYouth || MyClubAddress() is not { } club) return;
        var session = backend.Session;
        var today = session.ReadGameDate();
        int done = 0;
        foreach (var record in data.Players.Where(p => p.Club?.Address == club && p.Id is not null).ToList())
        {
            if (!ReferenceEquals(backend.Data, data)) return;
            if (Store().Plans.TryGetValue(record.Id!.Value, out var existing) && existing.Steps.Count > 0) continue;
            var player = session.Players.Reload(record.Address);
            if (player is null || player.Id != record.Id) continue;
            int? age = today is { } t ? player.AgeOn(t) : player.Age;
            if (age is null || age > settings.AutoYouthMaxAge || player.PotentialAbility < settings.AutoYouthMinPa) continue;
            if (await FocusRolePlanAsync(player, settings.AutoYouthSpeed)) done++;
        }
        if (done > 0) FocusSay($"Otomatik genç planı: {done} oyuncuya rolüne göre plan kuruldu ve başlatıldı.");
    }

    /// <summary>Sets up a plan by the player's best in-possession role up to his PA and starts it; false when no plan fits.</summary>
    async Task<bool> FocusRolePlanAsync(PlayerRecord player, string speed)
    {
        int room = player.PotentialAbility - player.CurrentAbility;
        if (room <= 0 || player.Id is not { } id) return false;
        var role = RoleChoicesFor(player).FirstOrDefault(c => c.Role.Phase == PossessionPhase.InPossession);
        if (role is null) return false;
        var steps = BuildRolePlan(player, role, room, Project(player, [], 0));
        if (steps.Count == 0) return false;
        var plan = PlanOf(id, player.DisplayName);
        plan.Steps = steps;
        plan.Done = 0; plan.Saved = 0; plan.HighestCa = 0; plan.Note = ""; plan.LastGiven = "";
        plan.Speed = speed;
        await FocusStartAsync(player);
        return true;
    }

    sealed record BoardRow(PlayerRecord Player, int? Age, int StartCa, int StartPa, string StartDate, FocusPlan? Plan, string? Warning)
    {
        public int Gain => Player.CurrentAbility - StartCa;
    }

    List<BoardRow> BoardRows(ulong club, bool resetBaselines)
    {
        var session = backend.Session;
        var store = Store();
        var today = session.ReadGameDate();
        var rows = new List<BoardRow>();
        var seen = new HashSet<int>();
        foreach (var record in backend.Data?.Players ?? [])
        {
            if (record.Club?.Address != club || record.Id is not { } id || !seen.Add(id)) continue;
            var player = session.Players.Reload(record.Address);
            if (player is null || player.Id != id) continue;
            if (resetBaselines || !store.Baselines.ContainsKey(id))
                store.Baselines[id] = $"{Today(today)}|{player.CurrentAbility}|{player.PotentialAbility}";
            var parts = store.Baselines[id].Split('|');
            int startCa = parts.Length > 1 && int.TryParse(parts[1], out int c) ? c : player.CurrentAbility;
            int startPa = parts.Length > 2 && int.TryParse(parts[2], out int pa) ? pa : player.PotentialAbility;
            var plan = store.Plans.GetValueOrDefault(id);
            rows.Add(new BoardRow(player, today is { } t ? player.AgeOn(t) : player.Age, startCa, startPa, parts[0], plan,
                plan is null ? null : FocusWarning(player, plan)));
        }
        SaveFocus();
        return rows.OrderByDescending(r => r.Gain).ThenBy(r => r.Player.DisplayName, StringComparer.CurrentCulture).ToList();
    }

    void ShowSquadBoard()
    {
        if (backend.Data is null) { FocusSay("Önce Load Game ile kariyeri yükle."); return; }
        if (MyClubAddress() is not { } club) { FocusSay("Menajerinin kulübü bulunamadı."); return; }
        string clubName = backend.Data.Players.FirstOrDefault(p => p.Club?.Address == club)?.ClubName ?? "Kulüp";

        var list = new StackPanel { Spacing = 0 };
        var summary = DevText("", 12.5, UiKit.TextSecondary, true);
        List<BoardRow> rows = [];

        Control Cell(string text, int column, IBrush? color = null, bool bold = false, HorizontalAlignment align = HorizontalAlignment.Left)
        {
            var block = DevText(text, 12.5, color, bold);
            block.TextWrapping = TextWrapping.NoWrap;
            block.TextTrimming = TextTrimming.CharacterEllipsis;
            block.HorizontalAlignment = align;
            Grid.SetColumn(block, column);
            return block;
        }
        const string columns = "220,50,110,60,60,120,*";
        Grid Row(IEnumerable<Control> cells, IBrush? background = null)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(columns), Margin = new Thickness(0), MinHeight = 24 };
            foreach (var cell in cells) grid.Children.Add(cell);
            return grid;
        }

        void Fill(bool reset)
        {
            rows = BoardRows(club, reset);
            list.Children.Clear();
            list.Children.Add(Row(
            [
                Cell("Oyuncu", 0, DevPurple, true), Cell("Yaş", 1, DevPurple, true), Cell("CA başlangıç → şimdi", 2, DevPurple, true),
                Cell("Fark", 3, DevPurple, true), Cell("PA", 4, DevPurple, true), Cell("Plan", 5, DevPurple, true), Cell("Durum", 6, DevPurple, true),
            ]));
            foreach (var row in rows)
            {
                var p = row.Player;
                string plan = row.Plan is { Steps.Count: > 0 } pl ? $"{pl.Done}/{pl.Steps.Count}" + (focusRunning.ContainsKey(p.Id!.Value) ? " ▶" : "") : "-";
                list.Children.Add(Row(
                [
                    Cell(p.DisplayName, 0, UiKit.TextPrimary), Cell(row.Age?.ToString() ?? "?", 1),
                    Cell($"{row.StartCa} → {p.CurrentAbility}", 2), Cell(row.Gain > 0 ? $"+{row.Gain}" : row.Gain.ToString(), 3,
                        row.Gain > 0 ? DevGreen : row.Gain < 0 ? UiKit.Brush("#EF4444") : UiKit.TextMuted, true),
                    Cell(p.PotentialAbility.ToString(), 4), Cell(plan, 5), Cell(row.Warning ?? "", 6, DevAmber),
                ]));
            }
            var since = rows.Select(r => r.StartDate).Where(d => d.Length > 0).DefaultIfEmpty("").Min();
            summary.Text = $"{clubName}: {rows.Count} oyuncu · başlangıç {since} · toplam +{rows.Sum(r => Math.Max(0, r.Gain))} CA · " +
                           $"planlı {rows.Count(r => r.Plan is { Steps.Count: > 0 })} · uyarı {rows.Count(r => r.Warning is not null)}";
        }

        var refresh = FocusButton("Yenile", () => Fill(false));
        var reset = FocusButton("Başlangıcı şimdi kaydet", () => { Fill(true); FocusSay("Kadronun başlangıç CA'ları bugünün değerleriyle kaydedildi."); });
        ToolTip.SetTip(reset, "Sezon başında bas: farklar bu günden itibaren hesaplanır.");
        var export = FocusButton("Sezon raporunu kaydet", () =>
        {
            var path = ExportSeasonReport(clubName, rows);
            FocusSay($"Rapor kaydedildi: {path}");
        });
        ToolTip.SetTip(export, "Masaüstüne Excel'de açılabilen bir CSV dosyası yazar.");

        var content = new StackPanel { Spacing = 8, Margin = new Thickness(14) };
        content.Children.Add(DevText("KADRO GELİŞİM PANOSU", 15, DevPurple, true));
        content.Children.Add(summary);
        content.Children.Add(FocusRow(refresh, reset, export));
        content.Children.Add(list);
        var window = new Window
        {
            Title = "Kadro gelişim panosu", Width = 900, Height = 760, Background = UiKit.WindowBg,
            Content = new ScrollViewer { Content = content }, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        Fill(false);
        window.Show(this);
    }

    string ExportSeasonReport(string clubName, IReadOnlyList<BoardRow> rows)
    {
        static string Csv(string value) => value.IndexOfAny([';', '"', '\r', '\n']) < 0 ? value : '"' + value.Replace("\"", "\"\"") + '"';
        var text = new StringBuilder();
        text.AppendLine(string.Join(';', "Oyuncu", "Yaş", "Başlangıç tarihi", "Başlangıç CA", "Şimdiki CA", "Fark", "Başlangıç PA", "PA",
            "Plan adımı", "Tamamlanan", "Son verilen", "Hız", "Uyarı"));
        foreach (var row in rows)
        {
            var p = row.Player;
            text.AppendLine(string.Join(';', Csv(p.DisplayName), row.Age?.ToString() ?? "", row.StartDate, row.StartCa, p.CurrentAbility, row.Gain,
                row.StartPa, p.PotentialAbility, row.Plan?.Steps.Count ?? 0, row.Plan?.Done ?? 0, Csv(row.Plan?.LastGiven ?? ""),
                Csv(row.Plan?.Speed ?? ""), Csv(row.Warning ?? "")));
        }
        var date = Today(backend.Session.ReadGameDate());
        var safeClub = string.Concat(clubName.Where(ch => !Path.GetInvalidFileNameChars().Contains(ch)));
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"FM27 gelisim raporu {safeClub} {date}.csv");
        File.WriteAllText(path, text.ToString(), new UTF8Encoding(true));
        return path;
    }
}
