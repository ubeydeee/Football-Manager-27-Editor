using System.Globalization;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>
/// Taktiksel anlayış artış hızı: each new game day, whatever the game added to our first team's Tactical Understanding bars
/// (and the position/role bar) since the day before is multiplied by the chosen speed. Only rises are multiplied; drops are
/// left alone, so the speed works through the game's own training and matches.
/// </summary>
public sealed partial class MainWindow
{
    ulong tacticTeam;
    object? tacticData;
    bool tacticLoading;
    int[]? tacticLast;
    int? tacticLastRoles;
    DateOnly? tacticDay;

    /// <summary>Called from the main timer; does nothing unless a speed above 1 is set.</summary>
    void TacticSpeedTick()
    {
        var settings = Store().Settings;
        if (settings.TacticSpeed <= 1 || backend.Data is not { } data || !backend.Session.CanWrite) return;
        var session = backend.Session;
        if (!ReferenceEquals(data, tacticData))
        {
            if (tacticLoading) return;
            tacticLoading = true;
            tacticLast = null; tacticDay = null; tacticTeam = 0;
            var players = data.Players.ToArray();
            var myClub = MyClubAddress();
            _ = Task.Run(() => session.LoadClubs(players)).ContinueWith(t => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                tacticLoading = false;
                tacticData = data;
                if (t.IsFaulted || myClub is null) return;
                var club = t.Result.FirstOrDefault(c => c.Address == myClub);
                tacticTeam = (club?.FirstTeam ?? club?.Teams.FirstOrDefault())?.Address ?? 0;
            }));
            return;
        }
        if (tacticTeam == 0 || session.ReadGameDate() is not { } today || tacticDay == today) return;
        var tactics = new TeamTacticalUnderstanding(session.Memory, session.Profile, session.ModuleBase);
        if (!tactics.IsSupported) return;
        var squad = session.ReadSquad(tacticTeam).Where(p => p.PlayingTeamAddress == 0 || p.PlayingTeamAddress == tacticTeam).ToList();
        if (tactics.Read(tacticTeam, squad) is not { } now) return;
        int? roles = tactics.ReadRoles(squad, tacticTeam);
        double speed = Math.Min(settings.TacticSpeed, 20);
        if (tacticLast is { } last && last.Length == now.Length)
        {
            var raised = new List<string>();
            foreach (var (_, name, list) in TeamTacticalUnderstanding.Bars)
            {
                int gain = now[list] - last[list];
                if (gain <= 0 || now[list] >= 100) continue;
                int target = Math.Min(100, last[list] + (int)Math.Round(gain * speed));
                if (target <= now[list]) continue;
                backend.Edits.Execute("Club", "Tactical Understanding", name, () => tactics.Set(tacticTeam, squad, list, target, session.AllocateGameBlock));
                raised.Add($"{Loc.S(name)} {now[list]} → {target}");
            }
            if (roles is { } r && tacticLastRoles is { } lr && r > lr && r < 100)
            {
                int target = Math.Min(100, lr + (int)Math.Round((r - lr) * speed));
                if (target > r)
                {
                    backend.Edits.Execute("Club", "Tactical Understanding", "Position/Role", () => tactics.SetRoles(squad, target));
                    raised.Add($"Mevki/Rol {r} → {target}");
                }
            }
            if (raised.Count > 0)
            {
                FocusSay($"Taktiksel anlayış ({speed.ToString("0.#", CultureInfo.InvariantCulture)}x): " + string.Join(", ", raised));
                now = tactics.Read(tacticTeam, squad) ?? now;
                roles = tactics.ReadRoles(squad, tacticTeam);
            }
        }
        tacticLast = now;
        tacticLastRoles = roles;
        tacticDay = today;
    }
}
