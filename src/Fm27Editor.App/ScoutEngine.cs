using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    internal enum ScoutGoal { Ready, Balanced, Future }

    /// <summary>What the scout looks for. Zero or empty means no limit.</summary>
    internal sealed record ScoutCriteria
    {
        public string Name { get; init; } = "";
        public PlayerPosition? Position { get; init; }
        public int MinFamiliarity { get; init; } = 15;
        public PhaseRole? Role { get; init; }
        public int MinAge { get; init; } = 15;
        public int MaxAge { get; init; } = 45;
        public int MinCa { get; init; }
        public int MinPa { get; init; }
        public long MaxValue { get; init; }
        public long MaxWage { get; init; }
        public bool ExpiringOnly { get; init; }
        public bool ExcludeClub { get; init; } = true;
        public string Nation { get; init; } = "";
        public string Division { get; init; } = "";
        public string Club { get; init; } = "";
        public IReadOnlyList<(string Key, int Value)> Minimums { get; init; } = [];
        public IReadOnlyList<(string Key, int Weight)> Weights { get; init; } = [];
        public ScoutGoal Goal { get; init; } = ScoutGoal.Balanced;
        public IReadOnlySet<int>? OnlyIds { get; init; }
    }

    internal sealed class ScoutRow(PlayerRecord player)
    {
        public PlayerRecord Player { get; } = player;
        public int? Age { get; init; }
        public double Fit { get; set; }
        public double Potential { get; set; }
        public double ValueScore { get; set; }
        public double Score { get; set; }
        public long? Value { get; set; }
        public string ValueSource { get; set; } = "";
        public double? VsSquad { get; set; }
        public bool Shortlisted { get; set; }
    }

    internal sealed record ScoutResult(IReadOnlyList<ScoutRow> Rows, int Matched, double? SquadBest);

    /// <summary>Filtering and the recommendation score, on a loaded snapshot of every player.</summary>
    internal static class ScoutEngine
    {
        public const int MaxRows = 300;

        /// <summary>Hidden and personality values where a higher number is worse for the club.</summary>
        static readonly HashSet<string> LowerIsBetter = ["A:Dirtiness", "A:InjuryProneness", "P:Controversy"];

        public static bool IsLowerBetter(string key) => LowerIsBetter.Contains(key);

        /// <summary>A 1-20 attribute ("A:Pace") or personality value ("P:Ambition"); null when it cannot be read.</summary>
        public static int? Stat(PlayerRecord p, string key)
        {
            if (key.StartsWith("A:", StringComparison.Ordinal) && Enum.TryParse<PlayerAttribute>(key[2..], out var a) && (int)a < p.RawAttributes.Length)
                return p.RawAttributes[(int)a] == 0 ? null : p.Attribute(a);
            if (key.StartsWith("P:", StringComparison.Ordinal) && Enum.TryParse<PersonalityAttribute>(key[2..], out var q) && (int)q < p.Personality.Length)
                return p.Personality[(int)q] == 0 ? null : p.PersonalityValue(q);
            return null;
        }

        /// <summary>The user's own weights: weighted mean of the 1-20 values, on 0-100. A worse-when-higher value counts as 21 - value.</summary>
        public static double CustomFit(PlayerRecord p, IReadOnlyList<(string Key, int Weight)> weights)
        {
            double sum = 0, total = 0;
            foreach (var (key, weight) in weights)
            {
                if (weight <= 0 || Stat(p, key) is not { } v) continue;
                sum += (IsLowerBetter(key) ? 21 - v : v) * weight;
                total += weight;
            }
            return total == 0 ? 0 : sum / total * 5;
        }

        public static double Fit(PlayerRecord p, ScoutCriteria c) =>
            c.Weights.Count > 0 ? CustomFit(p, c.Weights) : DeskRoleScore(p, c.Position ?? BestPosition(p), c.Role);

        /// <summary>PA on 0-100; an unresolved (negative) PA falls back to CA, the only ability the game has fixed.</summary>
        public static double PotentialScore(PlayerRecord p) =>
            Math.Clamp((p.PotentialAbility > 0 ? p.PotentialAbility : p.CurrentAbility) / 2.0, 0, 100);

        /// <summary>100 for a free player, otherwise how far under the limit the value is; 50 when either is unknown.</summary>
        public static double ValueScore(long? value, bool free, long limit) =>
            free ? 100 : value is { } v && limit > 0 ? Math.Clamp(100 * (1 - (double)v / limit), 0, 100) : 50;

        public static double Recommend(double fit, double potential, double value, ScoutGoal goal) => goal switch
        {
            ScoutGoal.Ready => fit * 0.75 + potential * 0.10 + value * 0.15,
            ScoutGoal.Future => fit * 0.30 + potential * 0.55 + value * 0.15,
            _ => fit * 0.55 + potential * 0.30 + value * 0.15,
        };

        public static string GoalWeights(ScoutGoal goal) => goal switch
        {
            ScoutGoal.Ready => "%75 rol uyumu, %10 potansiyel, %15 değer",
            ScoutGoal.Future => "%30 rol uyumu, %55 potansiyel, %15 değer",
            _ => "%55 rol uyumu, %30 potansiyel, %15 değer",
        };

        static bool Has(string haystack, string needle) =>
            needle.Length == 0 || haystack.Contains(needle, StringComparison.CurrentCultureIgnoreCase);

        public static bool Matches(PlayerRecord p, ScoutCriteria c, DateOnly today, ulong? myClub, Gender? gender)
        {
            if (p.Id is null) return false;
            if (c.OnlyIds is { } ids && !ids.Contains(p.Id.Value)) return false;
            if (gender is { } g && g != Gender.Unknown && p.Gender != g) return false;
            if (c.ExcludeClub && myClub is { } mine && p.Club?.Address == mine) return false;
            if (p.AgeOn(today) is not { } age || age < c.MinAge || age > c.MaxAge) return false;
            if (p.CurrentAbility < c.MinCa) return false;
            if (c.MinPa > 0 && Math.Max(p.PotentialAbility, p.CurrentAbility) < c.MinPa) return false;
            if (c.Position is { } pos)
            {
                if ((pos == PlayerPosition.Goalkeeper) != (BestPosition(p) == PlayerPosition.Goalkeeper)) return false;
                if (Familiarity(p, pos) < c.MinFamiliarity) return false;
            }
            if (c.MaxValue > 0 && p.DisplayAskingPrice is { } price && price > c.MaxValue) return false;
            if (c.MaxWage > 0 && p.Contract?.Wage is { } wage && wage > c.MaxWage) return false;
            if (c.ExpiringOnly && p.Club is not null && (p.Contract?.Expires is not { } end || end.DayNumber - today.DayNumber > 365)) return false;
            if (!Has(p.DisplayName, c.Name) || !Has(p.NationalityName, c.Nation) || !Has(p.DivisionName, c.Division) || !Has(p.ClubName, c.Club)) return false;
            foreach (var (key, min) in c.Minimums)
            {
                if (Stat(p, key) is not { } v) return false;
                if (IsLowerBetter(key) ? v > min : v < min) return false;
            }
            return true;
        }

        /// <summary>
        /// Every player that passes the filter, scored and ranked. The value of a player without an asking price is estimated
        /// (median of similar players) only for the best candidates, because that estimate scans the whole database.
        /// </summary>
        public static ScoutResult Run(IReadOnlyList<PlayerRecord> all, ScoutCriteria c, DateOnly today, ulong? myClub, Gender? gender,
            IReadOnlySet<int> shortlist, CancellationToken ct)
        {
            var matched = all.Where(p => Matches(p, c, today, myClub, gender)).GroupBy(p => p.Id).Select(g => g.First()).ToList();
            ct.ThrowIfCancellationRequested();
            var rows = matched.AsParallel().WithCancellation(ct).Select(p =>
            {
                var row = new ScoutRow(p) { Age = p.AgeOn(today), Shortlisted = shortlist.Contains(p.Id!.Value) };
                row.Fit = Fit(p, c);
                row.Potential = PotentialScore(p);
                row.Value = p.DisplayAskingPrice;
                row.ValueScore = ValueScore(row.Value, p.Club is null, c.MaxValue);
                row.Score = Recommend(row.Fit, row.Potential, row.ValueScore, c.Goal);
                return row;
            }).OrderByDescending(r => r.Score).Take(MaxRows * 2).ToList();

            foreach (var row in rows)
            {
                ct.ThrowIfCancellationRequested();
                var (value, source) = SaleValue(row.Player, all);
                row.Value = value;
                row.ValueSource = row.Player.Club is null ? "serbest oyuncu" : source;
                row.ValueScore = ValueScore(value, row.Player.Club is null, c.MaxValue);
                row.Score = Recommend(row.Fit, row.Potential, row.ValueScore, c.Goal);
            }
            rows = rows.Where(r => c.MaxValue <= 0 || r.Player.Club is null || r.Value is not { } v || v <= c.MaxValue)
                .OrderByDescending(r => r.Score).Take(MaxRows).ToList();

            double? squadBest = null;
            if (myClub is { } club && c.Position is { } position)
            {
                var mine = all.Where(p => p.Club?.Address == club && p.Id is not null && Familiarity(p, position) >= 15)
                    .GroupBy(p => p.Id).Select(g => g.First()).ToList();
                if (mine.Count > 0) squadBest = mine.Max(p => Fit(p, c));
                foreach (var row in rows) row.VsSquad = row.Fit - (squadBest ?? 0);
                if (squadBest is null) foreach (var row in rows) row.VsSquad = null;
            }
            return new ScoutResult(rows, matched.Count, squadBest);
        }
    }
}
