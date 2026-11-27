using Avalonia.Controls;
using Avalonia.Threading;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    sealed class FocusPlan
    {
        public required PlayerRecord Player;
        public required PlayerAttribute[] Attributes;
        public int HighestCa, PerPoint, Saved, Next;
    }

    // Keyed by player address; lives until the editor closes or another session is connected.
    readonly Dictionary<ulong, FocusPlan> focusPlans = [];
    DispatcherTimer? focusTimer;
    object? focusSession;

    /// <summary>Five attributes that get +1 in turn whenever the player's CA goes up.</summary>
    void AddFocusAttributes(StackPanel panel, PlayerRecord? player, Action<string>? onStatus)
    {
        var session = backend.Session;
        if (player is null || session is null || !session.CanWrite) return;
        focusPlans.TryGetValue(player.Address, out var active);

        panel.Children.Add(new TextBlock { Text = "5 FOCUS ATTRIBUTES", FontSize = 11 });
        var boxes = new ComboBox[5];
        for (int i = 0; i < boxes.Length; i++)
        {
            boxes[i] = new ComboBox
            {
                ItemsSource = Enum.GetValues<PlayerAttribute>(),
                SelectedItem = active?.Attributes[i],
                PlaceholderText = $"Attribute {i + 1}",
                FontSize = 12,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            };
            panel.Children.Add(boxes[i]);
        }
        var perPoint = new TextBox { Text = (active?.PerPoint ?? 1).ToString(), FontSize = 12 };
        ToolTip.SetTip(perPoint, "How many CA points give 1 attribute point");
        panel.Children.Add(new TextBlock { Text = "CA per attribute point", FontSize = 11 });
        panel.Children.Add(perPoint);

        var start = new Button { Content = "Start focus", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        var stop = new Button { Content = "Stop focus", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        panel.Children.Add(start);
        panel.Children.Add(stop);

        start.Click += (_, _) =>
        {
            var chosen = boxes.Select(b => b.SelectedItem).OfType<PlayerAttribute>().Distinct().ToArray();
            if (chosen.Length != 5) { onStatus?.Invoke("Focus: choose 5 different attributes."); return; }
            if (!int.TryParse(perPoint.Text, out int per) || per < 1) { onStatus?.Invoke("Focus: CA per point must be 1 or more."); return; }
            var now = session.Players.Reload(player.Address);
            if (now is null || now.Id != player.Id) { onStatus?.Invoke("Focus: could not read the player."); return; }
            if (!ReferenceEquals(focusSession, session)) { focusPlans.Clear(); focusSession = session; }
            focusPlans[player.Address] = new FocusPlan
            {
                Player = player, Attributes = chosen, PerPoint = per, HighestCa = now.CurrentAbility,
            };
            if (focusTimer is null)
            {
                focusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                focusTimer.Tick += (_, _) => FocusTick(onStatus);
            }
            focusTimer.Start();
            onStatus?.Invoke($"Focus started for {player.DisplayName}.");
        };
        stop.Click += (_, _) =>
        {
            focusPlans.Remove(player.Address);
            onStatus?.Invoke($"Focus stopped for {player.DisplayName}.");
        };
    }

    void FocusTick(Action<string>? onStatus)
    {
        var session = backend.Session;
        if (session is null || !session.CanWrite || !ReferenceEquals(session, focusSession))
        {
            focusPlans.Clear();
            focusTimer?.Stop();
            return;
        }
        foreach (var (address, plan) in focusPlans.ToList())
        {
            try
            {
                var now = session.Players.Reload(address);
                // Another player at this address means a different save was loaded.
                if (now is null || now.Id != plan.Player.Id) { focusPlans.Remove(address); continue; }
                if (now.CurrentAbility <= plan.HighestCa) continue;
                plan.Saved += now.CurrentAbility - plan.HighestCa;
                plan.HighestCa = now.CurrentAbility;

                while (plan.Saved >= plan.PerPoint)
                {
                    var fresh = session.Players.Reload(address);
                    if (fresh is null) break;
                    int index = -1;
                    for (int i = 0; i < 5 && index < 0; i++)
                    {
                        int candidate = (plan.Next + i) % 5;
                        if (fresh.Attribute(plan.Attributes[candidate]) < 20) index = candidate;
                    }
                    if (index < 0) { plan.Saved = 0; break; }
                    var attribute = plan.Attributes[index];
                    int value = fresh.Attribute(attribute) + 1;
                    backend.Edits.Execute("Player", fresh.DisplayName, "Focus attribute",
                        () => session.Writer.SetAttribute(fresh, attribute, value));
                    plan.Next = (index + 1) % 5;
                    plan.Saved -= plan.PerPoint;
                    onStatus?.Invoke($"Focus: {fresh.DisplayName} {attribute} -> {value}");
                }
            }
            catch (Exception ex) { onStatus?.Invoke($"Focus: {UserMessage.For(ex)}"); }
        }
    }
}
