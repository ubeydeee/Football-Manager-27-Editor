using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Training;

namespace Fm27Editor.App;

/// <summary>Antrenman Merkezi: plans the team training from the fixtures, Tactical Understanding, morale and opponents,
/// and has the in-game plugin apply it to the training calendar.</summary>
public sealed partial class MainWindow
{
    Window? trainingCenter;

    /// <summary>Training session areas as the plugin numbers them, with the team Tactical Understanding list behind each.</summary>
    static readonly (int Area, string Name, int List)[] TrainingAreas =
    [
        (0, "Pas Stili", 3), (1, "Oyun Kurma", 4), (2, "Fırsat Yaratma", 5),
        (4, "Baskı Hattı", 0), (5, "Pres Yoğunluğu", 1), (6, "Pres Tuzağı", 2),
    ];

    /// <summary>Morale (0-20) below which the day after a match starts with Team Bonding or Community Outreach.</summary>
    const double TrainingLowMorale = 11;

    void ShowTrainingCenter()
    {
        if (trainingCenter is not null) { trainingCenter.Activate(); return; }
        if (backend.Data is not { } data) { FocusSay("Önce Load Game ile kariyeri yükle."); return; }
        if (MyClubAddress() is not { } myClub) { FocusSay("Menajerinin kulübü bulunamadı."); return; }
        var session = backend.Session;
        var bridge = TrainingBridge.For(session.Game);

        var info = new StackPanel { Spacing = 4 };
        var dataPanel = new StackPanel { Spacing = 4 };
        var fixturesPanel = new StackPanel { Spacing = 2 };
        var planPanel = new StackPanel { Spacing = 2 };
        var say = DevText("", 12.5, UiKit.TextSecondary);
        var days = new ComboBox { ItemsSource = new[] { "1 hafta", "2 hafta", "3 hafta", "4 hafta" }, SelectedIndex = 0, Width = 120 };
        IReadOnlyList<ClubEntry>? clubs = null;
        DateTime? waitingSince = null;

        void Say(string text) => say.Text = text;

        void FillInfo()
        {
            info.Children.Clear();
            if (bridge is null)
            {
                info.Children.Add(DevText("Oyun klasörü bulunamadı.", 13, DevAmber, true));
                return;
            }
            info.Children.Add(DevText($"Oyun klasörü: {bridge.ContentDirectory}", 12, UiKit.TextMuted));
            info.Children.Add(DevText(bridge.HasBepInEx ? "BepInEx: kurulu" : "BepInEx: kurulu değil (BepInEx 6 IL2CPP win-x64 gerekli)", 12.5, bridge.HasBepInEx ? DevGreen : DevAmber));
            info.Children.Add(DevText(bridge.HasPlugin ? "Antrenman eklentisi: kurulu" : "Antrenman eklentisi: kurulu değil", 12.5, bridge.HasPlugin ? DevGreen : DevAmber));
        }

        // ---------- Veriler ----------
        int? TeamId(ulong team)
        {
            Span<byte> b = stackalloc byte[4];
            return team != 0 && session.Memory.TryRead(team + 8, b) ? BitConverter.ToInt32(b) : null;
        }

        int Level(ulong club) => (int)Math.Round(data.Players.Where(p => p.Club?.Address == club).GroupBy(p => p.Id).Select(g => (double)g.First().CurrentAbility)
            .OrderByDescending(x => x).Take(11).DefaultIfEmpty(0).Average());

        static string Difficulty(int mine, int theirs) => theirs >= mine - 3 ? "zor" : theirs <= mine - 15 ? "kolay" : "normal";

        string ClubNameOf(ulong club) => clubs?.FirstOrDefault(c => c.Address == club)?.DisplayName
            ?? data.Players.FirstOrDefault(p => p.Club?.Address == club)?.ClubName ?? "?";

        /// <summary>Reads the team's state from the game and writes it for the plugin; false when something essential is missing.</summary>
        bool SendData()
        {
            if (bridge is null || clubs is null) { Say("Kulüpler henüz yükleniyor, birazdan tekrar dene."); return false; }
            dataPanel.Children.Clear();
            var club = clubs.FirstOrDefault(c => c.Address == myClub);
            var team = club?.Teams.FirstOrDefault(t => t.IsFirstTeam) ?? club?.Teams.FirstOrDefault();
            if (team is null) { Say("Takımın bulunamadı."); return false; }
            var squad = session.ReadSquad(team.Address).Where(p => p.PlayingTeamAddress == 0 || p.PlayingTeamAddress == team.Address).ToList();

            // Taktiksel anlayış
            var tactics = new TeamTacticalUnderstanding(session.Memory, session.Profile, session.ModuleBase);
            var tu = new Dictionary<int, int>();
            if (tactics.IsSupported && tactics.Read(team.Address, squad) is { } values)
            {
                foreach (var (area, _, list) in TrainingAreas) tu[area] = values[list];
                if (tactics.ReadRoles(squad, team.Address) is { } shape) { tu[3] = shape; tu[7] = shape; }
                bridge.WriteTacticalUnderstanding(tu);
                var line = string.Join(" · ", TrainingAreas.Select(a => $"{a.Name} {tu[a.Area]}")) + (tu.ContainsKey(3) ? $" · Diziliş {tu[3]}" : "");
                dataPanel.Children.Add(DevText("Taktiksel anlayış: " + line, 12.5, UiKit.TextPrimary));
            }
            else dataPanel.Children.Add(DevText("Taktiksel anlayış okunamadı: planlayıcı önem sırasıyla dönüşümlü çalışacak.", 12.5, DevAmber));

            // Moral
            var fields = session.PlayerFields;
            var morale = squad.Select(p => fields.Read(p, PlayerField.Morale)).Where(v => v is not null).Select(v => (double)v!.Value).ToList();
            if (morale.Count > 0)
            {
                double average = morale.Average();
                bridge.WriteMood(average < TrainingLowMorale);
                dataPanel.Children.Add(DevText($"Takım morali: {average.ToString("0.0", CultureInfo.CurrentCulture)} / 20 ({(average < TrainingLowMorale ? "düşük: maç sonrası kaynaşma" : "iyi")})", 12.5, UiKit.TextPrimary));
            }
            else dataPanel.Children.Add(DevText("Moral okunamadı: iyi sayılıyor.", 12.5, DevAmber));

            // Rakipler
            var (myTeamId, fixtures) = bridge.ReadFixtures();
            myTeamId ??= TeamId(team.Address);
            var byTeamId = myTeamId is { } ownId ? FixtureTeamMap(session, clubs, myClub, team.Address, ownId, fixtures) : new Dictionary<int, ulong>();
            int mine = Level(myClub);
            if (session.ReadGameDate() is not { } today) { Say("Oyun tarihi okunamadı: önce Load Game ile kariyeri yeniden oku."); return false; }
            var levels = new List<(DateOnly, string)>();
            fixturesPanel.Children.Clear();
            foreach (var f in fixtures.Where(f => f.Date >= today).Take(12))
            {
                int opponent = f.HomeTeamId == myTeamId ? f.AwayTeamId : f.HomeTeamId;
                string level = "normal", name = "?";
                if (byTeamId.TryGetValue(opponent, out var oppClub))
                {
                    name = ClubNameOf(oppClub);
                    level = Difficulty(mine, Level(oppClub));
                }
                levels.Add((f.Date, level));
                string where = f.HomeTeamId == myTeamId ? "İç saha" : "Deplasman";
                fixturesPanel.Children.Add(DevText($"{DateSetting.Format(f.Date)}  {name}  ({where}, {level})", 12.5,
                    level == "zor" ? DevAmber : level == "kolay" ? DevGreen : UiKit.TextPrimary));
            }
            if (fixtures.Count == 0)
                fixturesPanel.Children.Add(DevText("Fikstür henüz toplanmadı: oyunda Fikstür ekranını bir kez aç.", 12.5, DevAmber));
            bridge.WriteDifficulty(levels);
            return true;
        }

        // ---------- Plan ----------
        void ShowPlan()
        {
            planPanel.Children.Clear();
            if (bridge is null) return;
            foreach (var line in bridge.ReadPlan())
            {
                bool match = line.Contains("mac gunu", StringComparison.Ordinal);
                planPanel.Children.Add(DevText(line, 12.5, match ? DevPurple : UiKit.TextPrimary, match));
            }
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        DateTime? planBefore = null;
        timer.Tick += (_, _) =>
        {
            if (bridge is null || waitingSince is null) return;
            if (bridge.PlanTime != planBefore) { ShowPlan(); FillInfo(); }
            if (!bridge.CommandPending && DateTime.UtcNow - waitingSince > TimeSpan.FromSeconds(2))
            {
                if (bridge.ReadLog(30).FirstOrDefault(l => l.Contains("HATA", StringComparison.Ordinal)) is { } error && bridge.PlanTime == planBefore)
                    Say("Eklenti: " + error);
                waitingSince = null;
            }
            else if (bridge.CommandPending && DateTime.UtcNow - waitingSince > TimeSpan.FromSeconds(10))
            {
                Say("Eklenti komutu almadı: oyun açık ve kariyer yüklü mü, eklenti kurulu mu?");
                waitingSince = null;
            }
        };
        timer.Start();

        void Request(bool apply)
        {
            if (bridge is null) { Say("Oyun klasörü bulunamadı."); return; }
            if (!bridge.HasPlugin) { Say("Önce eklentiyi kur."); return; }
            if (session.ReadGameDate() is not { } gameDate) { Say("Oyun tarihi okunamadı: önce Load Game ile kariyeri yeniden oku."); return; }
            if (!SendData()) return;
            var start = gameDate.AddDays(1);
            planBefore = bridge.PlanTime;
            bridge.RequestPlan(start, (days.SelectedIndex + 1) * 7, apply);
            waitingSince = DateTime.UtcNow;
            Say(apply
                ? "Plan oyuna uygulanıyor. Oyunda bu oturumda bir seansa bir kez tıklayıp İptal'e basmış olman gerekir. Continue in FM to see updates."
                : "Plan hazırlanıyor…");
        }

        var install = FocusButton("Eklentiyi kur", () =>
        {
            if (bridge is null) { Say("Oyun klasörü bulunamadı."); return; }
            try { Say(TrainingPluginBuilder.Install(bridge) + ". Oyunu yeniden başlatınca çalışır."); }
            catch (Exception ex) { Say(ex.Message); }
            FillInfo();
        });
        var plan = FocusButton("Planla", () => Request(false));
        var apply = FocusButton("Oyuna uygula", () => Request(true));
        apply.Classes.Add("accent");

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(days);
        actions.Children.Add(plan);
        actions.Children.Add(apply);
        actions.Children.Add(install);

        var body = new StackPanel { Spacing = 0, Margin = new Thickness(16, 12) };
        body.Children.Add(DevText("ANTRENMAN MERKEZİ", 15, DevPurple, true));
        body.Children.Add(new Border { Height = 8 });
        body.Children.Add(DevCard("Kurulum", info));
        body.Children.Add(DevCard("Takımın durumu", dataPanel));
        body.Children.Add(DevCard("Fikstür", fixturesPanel));
        body.Children.Add(DevCard("Plan", new StackPanel { Spacing = 8, Children = { actions, say, planPanel } }));

        FillInfo();
        ShowPlan();
        dataPanel.Children.Add(DevText("Kulüpler yükleniyor…", 12.5, UiKit.TextMuted));
        trainingCenter = new Window
        {
            Title = "Antrenman Merkezi", Width = 1000, Height = 860, MinWidth = 800, MinHeight = 600,
            Background = UiKit.WindowBg, Content = new ScrollViewer { Content = body }, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        trainingCenter.Closed += (_, _) => { timer.Stop(); trainingCenter = null; };
        trainingCenter.Show(this);

        var players = data.Players.ToArray();
        _ = Task.Run(() => session.LoadClubs(players)).ContinueWith(task => Dispatcher.UIThread.Post(() =>
        {
            if (task.IsFaulted) { Say($"Kulüpler yüklenemedi: {UserMessage.For(task.Exception!.InnerException!)}"); return; }
            clubs = task.Result;
            try { SendData(); }
            catch (Exception ex) { Say(UserMessage.For(ex)); }
        }));
    }

    /// <summary>The game's team id (as the plugin reports it in fixtures) of every club. Finds where our own team object (or club
    /// object) holds the id reported for us, then reads the same place on every club; the place naming the most opponents wins.
    /// Empty when no place names at least half of them, so a wrong name is never shown.</summary>
    static Dictionary<int, ulong> FixtureTeamMap(GameSession session, IReadOnlyList<ClubEntry> clubs, ulong myClub, ulong myTeam, int ownId,
        IReadOnlyList<TrainingFixture> fixtures)
    {
        var opponentsSeen = fixtures.Select(f => f.HomeTeamId == ownId ? f.AwayTeamId : f.HomeTeamId).Distinct().ToList();
        var best = (Hits: 0, Map: new Dictionary<int, ulong>());
        var b = new byte[4];
        // The game's ids carry a type tag in the top byte (0x18 for teams); objects may hold the bare index.
        int tag = ownId & ~0xFFFFFF, index = ownId & 0xFFFFFF;
        foreach (bool onTeam in new[] { true, false })
        {
            ulong own = onTeam ? myTeam : myClub;
            var block = new byte[0x400];
            if (own == 0 || !session.Memory.TryRead(own, block)) continue;
            for (int off = 0; off + 4 <= block.Length; off += 4)
            {
                int v = BitConverter.ToInt32(block, off);
                if (v != ownId && v != index) continue;
                bool bare = v == index && v != ownId;
                var map = new Dictionary<int, ulong>();
                foreach (var c in clubs)
                    foreach (ulong at in onTeam ? c.Teams.Select(t => t.Address) : new[] { c.Address })
                        if (at != 0 && session.Memory.TryRead(at + (ulong)off, b))
                            map.TryAdd(bare ? BitConverter.ToInt32(b) & 0xFFFFFF | tag : BitConverter.ToInt32(b), c.Address);
                int hits = opponentsSeen.Count(map.ContainsKey);
                if (hits > best.Hits) best = (hits, map);
            }
        }
        return best.Hits * 2 >= opponentsSeen.Count && best.Hits > 0 ? best.Map : new Dictionary<int, ulong>();
    }

    /// <summary>The next match of our first team from the fixtures the plugin collected; null when unknown. On a match day the
    /// fixtures cannot tell whether that match has been played yet, so the players the plugin last saw on the game's
    /// Opposition screen decide: that screen always shows the coming opponent, so if they are the following opponent's
    /// players, today's match is over.</summary>
    static (DateOnly Date, ulong Club, bool Home)? NextOpponent(GameSession session, IReadOnlyList<ClubEntry> clubs, ulong myClub, IReadOnlyList<PlayerRecord> players)
    {
        if (TrainingBridge.For(session.Game) is not { } bridge || session.ReadGameDate() is not { } today) return null;
        var club = clubs.FirstOrDefault(c => c.Address == myClub);
        var team = club?.Teams.FirstOrDefault(t => t.IsFirstTeam) ?? club?.Teams.FirstOrDefault();
        var (ownId, fixtures) = bridge.ReadFixtures();
        if (team is null || ownId is not { } id) return null;
        var upcoming = fixtures.Where(f => f.Date >= today).Take(2).ToList();
        if (upcoming.Count == 0) return null;
        var map = FixtureTeamMap(session, clubs, myClub, team.Address, id, fixtures);
        (DateOnly Date, ulong Club, bool Home)? Of(TrainingFixture f)
        {
            int opponent = f.HomeTeamId == id ? f.AwayTeamId : f.HomeTeamId;
            return map.TryGetValue(opponent, out var opp) ? (f.Date, opp, f.HomeTeamId == id) : null;
        }
        var next = Of(upcoming[0]);
        if (upcoming[0].Date == today && upcoming.Count > 1 && next is { } now && Of(upcoming[1]) is { } after)
        {
            var seen = bridge.ReadOppositionPlayers();
            int OnScreen(ulong clubAddress) => players.Count(p =>
            {
                if (p.Club?.Address != clubAddress) return false;
                try
                {
                    uint index = WorkPermitTable.PersonIndexOf(session.Memory, session.Profile, p);
                    return seen.Contains(index < 0x01000000 ? index | 0x01000000L : index);
                }
                catch (Exception) { return false; }
            });
            if (seen.Count > 0 && OnScreen(after.Club) > OnScreen(now.Club)) return after;
        }
        return next;
    }
}
