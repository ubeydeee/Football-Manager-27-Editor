using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    internal enum ScoutGoal { Ready, Balanced, Future }

    /// <summary>Contract end filter: any, free players only, free or ending within 6 months (pre-contract), or within a year.</summary>
    internal enum ScoutExpiry { Any, FreeOnly, SixMonths, OneYear }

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
        public ScoutExpiry Expiry { get; init; }
        public bool ReleaseClauseOnly { get; init; }
        public long MaxReleaseClause { get; init; }
        public bool BargainsOnly { get; init; }
        /// <summary>Hide players who agreed a move or a new contract that has not started yet.</summary>
        public bool HideAgreed { get; init; } = true;
        /// <summary>Hide players out on loan: their club cannot sell them now and an option to buy may belong to the borrower.</summary>
        public bool HideLoaned { get; init; } = true;
        public bool ExcludeClub { get; init; } = true;
        public string Nation { get; init; } = "";
        public string Division { get; init; } = "";
        public string Club { get; init; } = "";
        public IReadOnlyList<(string Key, int Value)> Minimums { get; init; } = [];
        public IReadOnlyList<(string Key, int Weight)> Weights { get; init; } = [];
        /// <summary>Literal attribute bounds (1-20, inclusive), as the Gözlem attribute picker sets them: no worse-is-higher flip.</summary>
        public IReadOnlyList<(string Key, int Min, int Max)> Ranges { get; init; } = [];
        /// <summary>Only players whose club has them on the transfer list (Listed or By request).</summary>
        public bool TransferListedOnly { get; init; }
        /// <summary>Only players whose club offers them on loan.</summary>
        public bool LoanListedOnly { get; init; }
        /// <summary>An extra test on top of the filters (the Gözlem page's minimum minutes); evaluated on one thread.</summary>
        public Func<PlayerRecord, bool>? Extra { get; init; }
        /// <summary>When set, rows are ranked by this value (null last) instead of the recommendation score; evaluated on one thread.</summary>
        public Func<ScoutRow, double?>? RankBy { get; init; }
        /// <summary>How many rows to return; the FM27 Scout window keeps <see cref="ScoutEngine.MaxRows"/>.</summary>
        public int Limit { get; init; } = ScoutEngine.MaxRows;
        public ScoutGoal Goal { get; init; } = ScoutGoal.Balanced;
        public IReadOnlySet<int>? OnlyIds { get; init; }
        /// <summary>When set, the search ranks by likeness to this player instead of role fit.</summary>
        public PlayerRecord? SimilarTo { get; init; }
    }

    /// <summary>What the scout remembers of a shortlisted player, to show what changed at the next connect.</summary>
    internal sealed class ScoutSnapshot
    {
        public DateOnly Seen { get; set; }
        public int Ca { get; set; }
        public int Pa { get; set; }
        public long? Value { get; set; }
        public string Club { get; set; } = "";
        public DateOnly? Expires { get; set; }
        public string? Transfer { get; set; }
        public long? ReleaseFee { get; set; }
    }

    /// <summary>The parts of a contract the scout uses: transfer and loan listing and the clauses.</summary>
    internal sealed record ScoutContract(TransferListing? Transfer, LoanListing? Loan, IReadOnlyList<ContractTerm> Terms)
    {
        /// <summary>For a player out on loan: the agreed fee of the option to buy; null when there is none or it cannot be read.</summary>
        public long? LoanOption { get; init; }
        /// <summary>The Minimum Fee Release Clause; null when the contract has none.</summary>
        public long? ReleaseFee => Terms.FirstOrDefault(t => t.Type == 0 && t.Value > 0)?.Value;
        public IEnumerable<ContractTerm> ReleaseClauses => Terms.Where(t => ScoutEngine.ReleaseClauseName(t.Type) is not null);
    }

    internal sealed class ScoutRow(PlayerRecord player)
    {
        public PlayerRecord Player { get; } = player;
        public int? Age { get; init; }
        public int? DaysLeft { get; init; }
        public double Fit { get; set; }
        public double Potential { get; set; }
        public double ValueScore { get; set; }
        public double Score { get; set; }
        /// <summary>The game's asking price, or the median of similar players when the game gives none.</summary>
        public long? Value { get; set; }
        public string ValueSource { get; set; } = "";
        /// <summary>What the club most likely pays: 0 for a free player, the release clause when it is below the value.</summary>
        public long? Price { get; set; }
        public ScoutContract? Contract { get; set; }
        public bool ContractRead { get; set; }
        public long? SimilarMedian { get; set; }
        public List<string> Bargains { get; } = [];
        public double? VsSquad { get; set; }
        public double? Similarity { get; set; }
        public bool OnLoan { get; init; }
        /// <summary>The move or new contract the player already agreed, in Turkish; empty when none.</summary>
        public string Agreed { get; init; } = "";
        public bool Shortlisted { get; set; }
        public string Changes { get; set; } = "";
        public string BargainText => string.Join(" · ", Bargains);
        /// <summary>The value of <see cref="ScoutCriteria.RankBy"/> for this row.</summary>
        public double? Rank { get; set; }
        /// <summary>The ordering key: <see cref="Rank"/> when ranking by it, else <see cref="Score"/>.</summary>
        public double Order(ScoutCriteria c) => c.RankBy is null ? Score : Rank ?? double.MinValue;
    }

    internal sealed record ScoutResult(IReadOnlyList<ScoutRow> Rows, int Matched, double? SquadBest);

    /// <summary>Filtering and the recommendation score, on a loaded snapshot of every player.</summary>
    internal static class ScoutEngine
    {
        public const int MaxRows = 300;
        public const int PreContractDays = 183;

        /// <summary>Hidden and personality values where a higher number is worse for the club.</summary>
        static readonly HashSet<string> LowerIsBetter = ["A:Dirtiness", "A:InjuryProneness", "P:Controversy"];

        public static bool IsLowerBetter(string key) => LowerIsBetter.Contains(key);

        /// <summary>Turkish names of the contract terms that let the player leave; null for other terms.</summary>
        public static string? ReleaseClauseName(short type) => type switch
        {
            0 => "Serbest kalma maddesi",
            1 => "Küme düşerse serbest kalma",
            2 => "Yükselemezse serbest kalma",
            6 => "Teknik görev teklifinde serbest kalma",
            7 => "İstediği zaman ayrılabilir",
            30 => "Sakatlıkta serbest kalma",
            _ => null,
        };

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
            c.SimilarTo is { } target ? Similarity(target, p) ?? 0
            : c.Weights.Count > 0 ? CustomFit(p, c.Weights) : DeskRoleScore(p, c.Position ?? BestPosition(p), c.Role);

        /// <summary>The attributes that describe how a player plays: technical (goalkeeping for a keeper), mental and physical, without the feet.</summary>
        public static PlayerAttribute[] ProfileAttributes(bool keeper) => Enum.GetValues<PlayerAttribute>().Where(a =>
            PlayerAttributeInfo.GroupOf(a) switch
            {
                AttributeGroup.Mental or AttributeGroup.Physical => a is not PlayerAttribute.LeftFoot and not PlayerAttribute.RightFoot,
                AttributeGroup.Technical => !keeper,
                AttributeGroup.Goalkeeping => keeper,
                _ => false,
            }).ToArray();

        /// <summary>
        /// Likeness of two players' attribute profiles on 0-100: 100 minus 10 for every point of mean difference of the shown
        /// 1-20 values (a mean gap of 1 is 90, of 3 is 70). Null when they share no readable attribute.
        /// </summary>
        public static double? Similarity(PlayerRecord a, PlayerRecord b)
        {
            bool keeper = BestPosition(a) == PlayerPosition.Goalkeeper;
            double sum = 0;
            int n = 0;
            foreach (var attribute in ProfileAttributes(keeper))
            {
                int i = (int)attribute;
                if (i >= a.RawAttributes.Length || i >= b.RawAttributes.Length || a.RawAttributes[i] == 0 || b.RawAttributes[i] == 0) continue;
                sum += Math.Abs(a.Attribute(attribute) - b.Attribute(attribute));
                n++;
            }
            return n == 0 ? null : Math.Clamp(100 - sum / n * 10, 0, 100);
        }

        public static string TransferText(TransferListing? t) => t switch
        {
            TransferListing.Listed => "satış listesinde", TransferListing.ByRequest => "kendi isteğiyle satış listesinde",
            TransferListing.NotForSale => "satılık değil", TransferListing.None => "listede değil", _ => "bilinmiyor",
        };

        public static ScoutSnapshot Snapshot(PlayerRecord p, long? value, ScoutContract? contract, DateOnly today) => new()
        {
            Seen = today, Ca = p.CurrentAbility, Pa = p.PotentialAbility, Value = value, Club = p.Club is null ? "" : p.ClubName,
            Expires = p.Club is null ? null : p.Contract?.Expires, Transfer = contract is null ? null : TransferText(contract.Transfer),
            ReleaseFee = contract?.ReleaseFee,
        };

        /// <summary>What changed between two snapshots, in Turkish; empty when nothing did. Contract parts are compared only when both were read.</summary>
        public static List<string> Changes(ScoutSnapshot before, ScoutSnapshot now, Func<long, string> money, Func<DateOnly?, string> date)
        {
            var list = new List<string>();
            static string Signed(int d) => d > 0 ? "+" + d : d.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (now.Ca != before.Ca) list.Add($"CA {Signed(now.Ca - before.Ca)} ({before.Ca}→{now.Ca})");
            if (now.Pa != before.Pa && now.Pa > 0 && before.Pa > 0) list.Add($"PA {Signed(now.Pa - before.Pa)} ({before.Pa}→{now.Pa})");
            if (now.Value != before.Value && now.Value is { } nv && before.Value is { } bv) list.Add($"değer {money(bv)}→{money(nv)}");
            if (now.Club != before.Club)
                list.Add(now.Club.Length == 0 ? $"serbest kaldı ({before.Club})" : before.Club.Length == 0 ? $"{now.Club} ile anlaştı" : $"transfer: {before.Club}→{now.Club}");
            else if (now.Expires != before.Expires && now.Club.Length > 0) list.Add($"sözleşme bitişi {date(before.Expires)}→{date(now.Expires)}");
            if (now.Transfer is { } nt && before.Transfer is { } bt && nt != bt) list.Add(nt);
            if (now.Club == before.Club && now.Transfer is not null && before.Transfer is not null && now.ReleaseFee != before.ReleaseFee)
                list.Add(now.ReleaseFee is { } f ? before.ReleaseFee is { } old ? $"madde {money(old)}→{money(f)}" : $"madde eklendi: {money(f)}" : "maddesi kalktı");
            return list;
        }

        /// <summary>PA on 0-100; an unresolved (negative) PA falls back to CA, the only ability the game has fixed.</summary>
        public static double PotentialScore(PlayerRecord p) =>
            Math.Clamp((p.PotentialAbility > 0 ? p.PotentialAbility : p.CurrentAbility) / 2.0, 0, 100);

        /// <summary>100 for a free player, otherwise how far under the limit the price is; 50 when either is unknown.</summary>
        public static double ValueScore(long? price, bool free, long limit) =>
            free ? 100 : price is { } v && limit > 0 ? Math.Clamp(100 * (1 - (double)v / limit), 0, 100) : 50;

        public static double Recommend(double fit, double potential, double value, ScoutGoal goal) => goal switch
        {
            ScoutGoal.Ready => fit * 0.75 + potential * 0.10 + value * 0.15,
            ScoutGoal.Future => fit * 0.30 + potential * 0.55 + value * 0.15,
            _ => fit * 0.55 + potential * 0.30 + value * 0.15,
        };

        public static string GoalWeights(ScoutGoal goal) => goal switch
        {
            ScoutGoal.Ready => "%75 rol uyumu, %10 potansiyel, %15 fiyat",
            ScoutGoal.Future => "%30 rol uyumu, %55 potansiyel, %15 fiyat",
            _ => "%55 rol uyumu, %30 potansiyel, %15 fiyat",
        };

        /// <summary>Free players cost nothing; a release clause below the value is the price; otherwise the value.</summary>
        public static long? Price(bool free, long? value, long? releaseFee) =>
            free ? 0 : releaseFee is { } fee && (value is not { } v || fee < v) ? fee : value;

        /// <summary>
        /// Why a player is a bargain, in Turkish: free, pre-contract, transfer listed, a release clause below his value,
        /// an asking price under 70% of similar players'. Loan listing is shown too but is not counted as a bargain.
        /// </summary>
        public static (List<string> Reasons, bool Bargain) BargainReasons(bool free, int? daysLeft, ScoutContract? contract, long? askingPrice, long? similarMedian, long? value,
            bool onLoan = false, string agreed = "")
        {
            var reasons = new List<string>();
            // Someone who already agreed a move or a new contract, or is out on loan, is not available: say why and count no bargain.
            if (agreed.Length > 0 || onLoan)
            {
                if (agreed.Length > 0) reasons.Add(agreed);
                if (onLoan) reasons.Add(contract?.LoanOption is { } option ? $"Kiralıkta, satın alma opsiyonu {SaleMoney(option)}" : "Kiralıkta oynuyor");
                return (reasons, false);
            }
            if (free) reasons.Add("Serbest oyuncu");
            else if (daysLeft is { } d && d >= 0 && d <= PreContractDays) reasons.Add($"Ön sözleşme: sözleşmesi {d} gün sonra bitiyor");
            if (contract?.Transfer is TransferListing.Listed) reasons.Add("Satış listesinde");
            else if (contract?.Transfer is TransferListing.ByRequest) reasons.Add("Kendi isteğiyle satış listesinde");
            if (!free && contract?.ReleaseFee is { } fee && value is { } v && v > 0 && fee < v)
                reasons.Add($"Maddesi değerinin %{Math.Round(100.0 * fee / v)}'i");
            if (!free && askingPrice is { } ask && ask > 0 && similarMedian is { } median && ask < median * 0.7)
                reasons.Add($"Benzerlerinden %{Math.Round(100 - 100.0 * ask / median)} ucuz");
            bool bargain = reasons.Count > 0;
            if (contract?.Loan is LoanListing.Listed) reasons.Add("Kiralık listesinde");
            return (reasons, bargain);
        }

        static bool Has(string haystack, string needle) =>
            needle.Length == 0 || haystack.Contains(needle, StringComparison.CurrentCultureIgnoreCase);

        public static bool Matches(PlayerRecord p, ScoutCriteria c, DateOnly today, ulong? myClub, Gender? gender)
        {
            if (p.Id is null) return false;
            if (c.OnlyIds is { } ids && !ids.Contains(p.Id.Value)) return false;
            if (gender is { } g && g != Gender.Unknown && p.Gender != g) return false;
            if (c.ExcludeClub && myClub is { } mine && p.Club?.Address == mine) return false;
            if (c.HideLoaned && OnLoan(p)) return false;
            if (c.SimilarTo is { } target)
            {
                if (p.Id == target.Id) return false;
                var refPosition = BestPosition(target);
                if ((refPosition == PlayerPosition.Goalkeeper) != (BestPosition(p) == PlayerPosition.Goalkeeper)) return false;
                if (c.Position is null && Familiarity(p, refPosition) < c.MinFamiliarity) return false;
            }
            if (p.AgeOn(today) is not { } age || age < c.MinAge || age > c.MaxAge) return false;
            if (p.CurrentAbility < c.MinCa) return false;
            if (c.MinPa > 0 && Math.Max(p.PotentialAbility, p.CurrentAbility) < c.MinPa) return false;
            if (c.Position is { } pos)
            {
                if ((pos == PlayerPosition.Goalkeeper) != (BestPosition(p) == PlayerPosition.Goalkeeper)) return false;
                if (Familiarity(p, pos) < c.MinFamiliarity) return false;
            }
            if (c.MaxWage > 0 && p.Contract?.Wage is { } wage && wage > c.MaxWage) return false;
            if (c.Expiry != ScoutExpiry.Any && p.Club is not null)
            {
                if (c.Expiry == ScoutExpiry.FreeOnly || p.Contract?.Expires is not { } end) return false;
                int days = end.DayNumber - today.DayNumber;
                if (days > (c.Expiry == ScoutExpiry.SixMonths ? PreContractDays : 365)) return false;
            }
            if (!Has(p.DisplayName, c.Name) || !Has(p.NationalityName, c.Nation) || !Has(p.DivisionName, c.Division) || !Has(p.ClubName, c.Club)) return false;
            foreach (var (key, min) in c.Minimums)
            {
                if (Stat(p, key) is not { } v) return false;
                if (IsLowerBetter(key) ? v > min : v < min) return false;
            }
            foreach (var (key, lo, hi) in c.Ranges)
            {
                if (Stat(p, key) is not { } v || v < lo || v > hi) return false;
            }
            if ((c.TransferListedOnly || c.LoanListedOnly) && (p.Club is null || p.Contract is null)) return false;
            return true;
        }

        /// <summary>Players with an asking price, by CA, so similar-player prices need not scan the whole database.</summary>
        sealed class PriceIndex(IReadOnlyList<PlayerRecord> all)
        {
            readonly ILookup<int, PlayerRecord> byCa = all.Where(x => x.DisplayAskingPrice is > 0).ToLookup(x => (int)x.CurrentAbility);
            public IEnumerable<PlayerRecord> Near(PlayerRecord p) => Enumerable.Range(p.CurrentAbility - 3, 7).SelectMany(ca => byCa[ca]);
        }

        static void ReadContract(ScoutRow row, Func<PlayerRecord, ScoutContract?>? contracts)
        {
            if (row.ContractRead) return;
            row.ContractRead = true;
            if (contracts is null || row.Player.Club is null || row.Player.Contract is null) return;
            try { row.Contract = contracts(row.Player); } catch (Exception) { row.Contract = null; }
        }

        /// <summary>Value, price, bargain reasons and score from what is known of the row now.</summary>
        static void Appraise(ScoutRow row, ScoutCriteria c, PriceIndex index)
        {
            var p = row.Player;
            bool free = p.Club is null;
            var (median, count) = SimilarPrice(p, index.Near(p));
            row.SimilarMedian = median;
            if (p.DisplayAskingPrice is { } own and > 0) { row.Value = own; row.ValueSource = "oyunun belirlediği değer"; }
            else if (median is not null) { row.Value = median; row.ValueSource = $"oyunda değer yok; benzer {count} oyuncunun oyundaki değerlerinin ortası"; }
            else { row.Value = null; row.ValueSource = "oyunda değer yok ve yeterince benzer oyuncu bulunamadı"; }
            if (free) row.ValueSource = "serbest oyuncu";
            if (row.OnLoan && row.Contract?.LoanOption is { } option && (row.Value is not { } v || v < option))
            {
                row.Value = option;
                row.ValueSource = "kiralık; değer yerine satın alma opsiyonu";
            }
            row.Price = Price(free, row.Value, row.OnLoan ? null : row.Contract?.ReleaseFee);
            var (reasons, _) = BargainReasons(free, row.DaysLeft, row.Contract, p.DisplayAskingPrice, median, row.Value, row.OnLoan, row.Agreed);
            row.Bargains.Clear();
            row.Bargains.AddRange(reasons);
            row.ValueScore = ValueScore(row.Price, free, c.MaxValue);
            row.Score = Recommend(row.Fit, row.Potential, row.ValueScore, c.Goal);
        }

        static bool IsBargain(ScoutRow row) =>
            BargainReasons(row.Player.Club is null, row.DaysLeft, row.Contract, row.Player.DisplayAskingPrice, row.SimilarMedian, row.Value, row.OnLoan, row.Agreed).Bargain;

        static bool PassesPriceFilters(ScoutRow row, ScoutCriteria c)
        {
            if (c.MaxValue > 0 && row.Price is { } price && price > c.MaxValue) return false;
            if (c.ReleaseClauseOnly && row.Contract?.ReleaseFee is null) return false;
            if (c.MaxReleaseClause > 0 && (row.Contract?.ReleaseFee is not { } fee || fee > c.MaxReleaseClause)) return false;
            if (c.BargainsOnly && !IsBargain(row)) return false;
            if (c.TransferListedOnly && row.Contract?.Transfer is not (TransferListing.Listed or TransferListing.ByRequest)) return false;
            if (c.LoanListedOnly && row.Contract?.Loan is not LoanListing.Listed) return false;
            return true;
        }

        /// <summary>
        /// Every player that passes the filter, scored and ranked. Contracts (clauses, listing) are read from the game through
        /// <paramref name="contracts"/>: for every match when a clause or bargain filter needs them, otherwise only for the best rows.
        /// </summary>
        public static ScoutResult Run(IReadOnlyList<PlayerRecord> all, ScoutCriteria c, DateOnly today, ulong? myClub, Gender? gender,
            IReadOnlySet<int> shortlist, Func<PlayerRecord, ScoutContract?>? contracts, IReadOnlyDictionary<int, string> agreed, CancellationToken ct)
        {
            string AgreedText(PlayerRecord p) =>
                agreed.TryGetValue(p.Id!.Value, out var move) ? move : p.PendingContractAddress != 0 ? "Yeni sözleşme üzerinde anlaşmış" : "";
            var matched = all.Where(p => Matches(p, c, today, myClub, gender)).GroupBy(p => p.Id).Select(g => g.First())
                .Where(p => !c.HideAgreed || AgreedText(p).Length == 0).Where(p => c.Extra is null || c.Extra(p)).ToList();
            ct.ThrowIfCancellationRequested();
            var index = new PriceIndex(all);
            var scored = matched.AsParallel().WithCancellation(ct).Select(p =>
            {
                var row = new ScoutRow(p)
                {
                    Age = p.AgeOn(today),
                    DaysLeft = p.Contract?.Expires is { } e ? e.DayNumber - today.DayNumber : null,
                    Shortlisted = shortlist.Contains(p.Id!.Value),
                    OnLoan = OnLoan(p),
                    Agreed = AgreedText(p),
                };
                row.Fit = Fit(p, c);
                if (c.SimilarTo is not null) row.Similarity = row.Fit;
                row.Potential = PotentialScore(p);
                return row;
            }).ToList();

            void RankAll(IEnumerable<ScoutRow> list)
            {
                if (c.RankBy is not { } rankBy) return;
                foreach (var row in list) { ct.ThrowIfCancellationRequested(); row.Rank = rankBy(row); }
            }

            bool needsContracts = c.ReleaseClauseOnly || c.MaxReleaseClause > 0 || c.BargainsOnly || c.TransferListedOnly || c.LoanListedOnly;
            List<ScoutRow> rows;
            if (needsContracts)
            {
                foreach (var row in scored) { ct.ThrowIfCancellationRequested(); ReadContract(row, contracts); }
                scored.AsParallel().WithCancellation(ct).ForAll(row => Appraise(row, c, index));
                RankAll(scored);
                rows = scored.Where(r => PassesPriceFilters(r, c)).OrderByDescending(r => r.Order(c)).Take(c.Limit).ToList();
            }
            else
            {
                // Rank on the game's own price first; only the best rows get their contract read and the similar-player estimate.
                foreach (var row in scored)
                {
                    row.Price = Price(row.Player.Club is null, row.Player.DisplayAskingPrice, null);
                    row.ValueScore = ValueScore(row.Price, row.Player.Club is null, c.MaxValue);
                    row.Score = Recommend(row.Fit, row.Potential, row.ValueScore, c.Goal);
                }
                RankAll(scored);
                // A known asking price over the limit rules the player out here; the clause filter finds those with a cheaper clause.
                rows = scored.Where(r => c.MaxValue <= 0 || r.Price is not { } known || known <= c.MaxValue)
                    .OrderByDescending(r => r.Order(c)).Take(c.Limit * 2).ToList();
                foreach (var row in rows) { ct.ThrowIfCancellationRequested(); ReadContract(row, contracts); }
                rows.AsParallel().WithCancellation(ct).ForAll(row => Appraise(row, c, index));
                RankAll(rows);
                rows = rows.Where(r => PassesPriceFilters(r, c)).OrderByDescending(r => r.Order(c)).Take(c.Limit).ToList();
            }

            double? squadBest = null;
            if (myClub is { } club && c.Position is { } position && c.SimilarTo is null)
            {
                var mine = all.Where(p => p.Club?.Address == club && p.Id is not null && Familiarity(p, position) >= 15)
                    .GroupBy(p => p.Id).Select(g => g.First()).ToList();
                if (mine.Count > 0)
                {
                    squadBest = mine.Max(p => Fit(p, c));
                    foreach (var row in rows) row.VsSquad = row.Fit - squadBest;
                }
            }
            return new ScoutResult(rows, matched.Count, squadBest);
        }
    }
}
