using Fm27Editor.App;
using Fm27Editor.Core.Players;
using Engine = Fm27Editor.App.MainWindow.ScoutEngine;

namespace Fm27Editor.App.Tests;

public sealed class ScoutEngineTests
{
    static readonly DateOnly Today = new(2027, 7, 1);

    static PlayerRecord Player(int id, DateOnly born, short ca, short pa, params (PlayerAttribute Attribute, int Display)[] values)
    {
        var raw = new byte[Enum.GetValues<PlayerAttribute>().Length];
        Array.Fill(raw, (byte)50);
        foreach (var (attribute, display) in values) raw[(int)attribute] = (byte)(display * 5);
        var positions = new byte[Enum.GetValues<PlayerPosition>().Length];
        Array.Fill(positions, (byte)1);
        positions[(int)PlayerPosition.Striker] = 20;
        var personality = new byte[Enum.GetValues<PersonalityAttribute>().Length];
        Array.Fill(personality, (byte)10);
        return new PlayerRecord
        {
            Address = (ulong)id, VtableRva = 1, Id = id, FirstName = "Test", LastName = id.ToString(), CurrentAbility = ca, PotentialAbility = pa,
            HomeReputation = 0, CurrentReputation = 0, WorldReputation = 0, Height = 180, DateOfBirth = born,
            RawAttributes = raw, AttributeScale = 5, Positions = positions, Personality = personality,
        };
    }

    [Theory]
    // Hand calculation with fit 80, potential 60, value 50.
    [InlineData(0, 73.5)]     // 80*0.75 + 60*0.10 + 50*0.15
    [InlineData(1, 69.5)]  // 80*0.55 + 60*0.30 + 50*0.15
    [InlineData(2, 64.5)]    // 80*0.30 + 60*0.55 + 50*0.15
    public void RecommendationWeighsFitPotentialAndValueByGoal(int goal, double expected) =>
        Assert.Equal(expected, Engine.Recommend(80, 60, 50, (MainWindow.ScoutGoal)goal), 6);

    [Fact]
    public void ValueScoreRewardsCheapAndFreePlayers()
    {
        Assert.Equal(75, Engine.ValueScore(5_000_000, false, 20_000_000), 6);
        Assert.Equal(0, Engine.ValueScore(30_000_000, false, 20_000_000), 6);
        Assert.Equal(100, Engine.ValueScore(null, true, 20_000_000), 6);
        Assert.Equal(50, Engine.ValueScore(null, false, 20_000_000), 6);
        Assert.Equal(50, Engine.ValueScore(5_000_000, false, 0), 6);
    }

    [Fact]
    public void CustomWeightsAverageTheShownValuesAndInvertWorseWhenHigher()
    {
        var p = Player(1, new DateOnly(2005, 1, 1), 120, 150,
            (PlayerAttribute.Pace, 15), (PlayerAttribute.Finishing, 10), (PlayerAttribute.InjuryProneness, 20));
        // (15*3 + 10*1) / 4 * 5 = 68.75
        Assert.Equal(68.75, Engine.CustomFit(p, [("A:Pace", 3), ("A:Finishing", 1)]), 6);
        // Injury proneness 20 counts as 21 - 20 = 1, so 1 * 5 = 5.
        Assert.Equal(5, Engine.CustomFit(p, [("A:InjuryProneness", 1)]), 6);
    }

    [Fact]
    public void PotentialFallsBackToAbilityWhenTheGameHasNotFixedIt()
    {
        Assert.Equal(80, Engine.PotentialScore(Player(1, new DateOnly(2005, 1, 1), 120, 160)), 6);
        Assert.Equal(60, Engine.PotentialScore(Player(2, new DateOnly(2005, 1, 1), 120, -9)), 6);
    }

    [Fact]
    public void FilterAppliesAgeAbilityAndAttributeLimits()
    {
        var young = Player(1, new DateOnly(2008, 3, 1), 110, 170, (PlayerAttribute.Pace, 16));   // 19 on 1 July 2027
        var old = Player(2, new DateOnly(1995, 3, 1), 150, 155, (PlayerAttribute.Pace, 16));     // 32
        var slow = Player(3, new DateOnly(2008, 3, 1), 110, 170, (PlayerAttribute.Pace, 9));
        var criteria = new MainWindow.ScoutCriteria { MinAge = 16, MaxAge = 23, MinPa = 160, Minimums = [("A:Pace", 14)] };
        Assert.True(Engine.Matches(young, criteria, Today, null, null));
        Assert.False(Engine.Matches(old, criteria, Today, null, null));
        Assert.False(Engine.Matches(slow, criteria, Today, null, null));
        Assert.False(Engine.Matches(young, criteria with { Name = "Yamal" }, Today, null, null));
        Assert.False(Engine.Matches(young, criteria with { OnlyIds = new HashSet<int> { 2 } }, Today, null, null));
    }

    [Fact]
    public void PriceIsZeroForFreePlayersAndTheClauseWhenItIsCheaper()
    {
        Assert.Equal(0, Engine.Price(true, 5_000_000, null));
        Assert.Equal(4_000_000, Engine.Price(false, 10_000_000, 4_000_000));
        Assert.Equal(3_000_000, Engine.Price(false, 3_000_000, 4_000_000));
        Assert.Equal(4_000_000, Engine.Price(false, null, 4_000_000));
        Assert.Null(Engine.Price(false, null, null));
    }

    [Fact]
    public void BargainReasonsNameEverySignal()
    {
        var contract = new MainWindow.ScoutContract(TransferListing.Listed, LoanListing.None, [new ContractTerm(0, 4_000_000, -1, 0)]);
        // Clause 4M of value 10M = 40%; asking 10M against similar players' 20M = 50% cheaper.
        var (reasons, bargain) = Engine.BargainReasons(false, 100, contract, 10_000_000, 20_000_000, 10_000_000);
        Assert.True(bargain);
        Assert.Equal(new[] { "Ön sözleşme: sözleşmesi 100 gün sonra bitiyor", "Satış listesinde", "Maddesi değerinin %40'i", "Benzerlerinden %50 ucuz" }, reasons);
    }

    [Fact]
    public void LoanListingAloneIsShownButIsNotABargain()
    {
        var contract = new MainWindow.ScoutContract(TransferListing.None, LoanListing.Listed, []);
        var (reasons, bargain) = Engine.BargainReasons(false, 400, contract, 10_000_000, 11_000_000, 10_000_000);
        Assert.False(bargain);
        Assert.Equal(new[] { "Kiralık listesinde" }, reasons);
        Assert.Null(contract.ReleaseFee);
    }

    [Fact]
    public void ExpiryFilterKeepsContractsEndingInTheWindow()
    {
        var ending = Player(1, new DateOnly(2000, 1, 1), 120, 130);
        var withContract = new PlayerRecord
        {
            Address = 9, VtableRva = 1, Id = 9, FirstName = "Test", LastName = "9", CurrentAbility = 120, PotentialAbility = 130,
            HomeReputation = 0, CurrentReputation = 0, WorldReputation = 0, Height = 180, DateOfBirth = new DateOnly(2000, 1, 1),
            RawAttributes = ending.RawAttributes, AttributeScale = 5, Positions = ending.Positions, Personality = ending.Personality,
            Contract = new ContractInfo(1, 1000, Today.AddDays(150), null, new ClubInfo(5, "Club", "Club")),
        };
        var six = new MainWindow.ScoutCriteria { Expiry = MainWindow.ScoutExpiry.SixMonths };
        Assert.True(Engine.Matches(withContract, six, Today, null, null));
        Assert.True(Engine.Matches(ending, six, Today, null, null));   // no club: a free player
        Assert.False(Engine.Matches(withContract, six with { Expiry = MainWindow.ScoutExpiry.FreeOnly }, Today, null, null));
        Assert.False(Engine.Matches(withContract, six, Today.AddDays(-100), null, null));
    }

    [Fact]
    public void SimilarityIsHundredMinusTenPerPointOfMeanGap()
    {
        var a = Player(1, new DateOnly(2000, 1, 1), 120, 130);
        var b = Player(2, new DateOnly(2000, 1, 1), 120, 130, (PlayerAttribute.Pace, 16), (PlayerAttribute.Finishing, 13));
        // Outfield profile: 14 technical + 14 mental + 8 physical (feet left out) = 36 attributes, all 10 by default.
        Assert.Equal(36, Engine.ProfileAttributes(false).Length);
        // Gaps 6 + 3 = 9 over 36 = 0.25, so 100 - 2.5.
        Assert.Equal(97.5, Engine.Similarity(a, b)!.Value, 6);
        Assert.Equal(100, Engine.Similarity(a, a)!.Value, 6);
    }

    [Fact]
    public void ChangesListWhatMovedSinceTheLastLook()
    {
        static string Money(long v) => (v / 1_000_000) + "M";
        static string Date(DateOnly? d) => d?.ToString("yyyy-MM-dd") ?? "";
        var before = new MainWindow.ScoutSnapshot { Ca = 120, Pa = 150, Value = 5_000_000, Club = "A", Expires = new DateOnly(2028, 6, 30), Transfer = "listede değil" };
        var now = new MainWindow.ScoutSnapshot { Ca = 126, Pa = 150, Value = 8_000_000, Club = "A", Expires = new DateOnly(2028, 6, 30), Transfer = "satış listesinde", ReleaseFee = 10_000_000 };
        Assert.Equal(new[] { "CA +6 (120→126)", "değer 5M→8M", "satış listesinde", "madde eklendi: 10M" }, Engine.Changes(before, now, Money, Date));
        var moved = new MainWindow.ScoutSnapshot { Ca = 120, Pa = 150, Value = 5_000_000, Club = "B" };
        Assert.Equal(new[] { "transfer: A→B" }, Engine.Changes(before, moved, Money, Date));
        var released = new MainWindow.ScoutSnapshot { Ca = 120, Pa = 150, Value = 5_000_000, Club = "" };
        Assert.Equal(new[] { "serbest kaldı (A)" }, Engine.Changes(before, released, Money, Date));
        Assert.Empty(Engine.Changes(before, before, Money, Date));
    }

    [Fact]
    public void AgreedOrLoanedPlayersAreNeverBargains()
    {
        var listed = new MainWindow.ScoutContract(TransferListing.Listed, LoanListing.None, [new ContractTerm(0, 1_000_000, -1, 0)]);
        var (agreedReasons, agreedBargain) = Engine.BargainReasons(false, 100, listed, 1_000_000, 20_000_000, 10_000_000, agreed: "Yeni sözleşme üzerinde anlaşmış");
        Assert.False(agreedBargain);
        Assert.Equal(new[] { "Yeni sözleşme üzerinde anlaşmış" }, agreedReasons);
        var loaned = listed with { LoanOption = 12_000_000 };
        var (loanReasons, loanBargain) = Engine.BargainReasons(false, 100, loaned, 1_000_000, 20_000_000, 10_000_000, onLoan: true);
        Assert.False(loanBargain);
        Assert.Single(loanReasons);
        Assert.StartsWith("Kiralıkta, satın alma opsiyonu", loanReasons[0]);
    }

    [Fact]
    public void LoanedPlayersAreHiddenByDefault()
    {
        var p = Player(1, new DateOnly(2000, 1, 1), 120, 130);
        var loaned = new PlayerRecord
        {
            Address = 7, VtableRva = 1, Id = 7, FirstName = "Test", LastName = "7", CurrentAbility = 120, PotentialAbility = 130,
            HomeReputation = 0, CurrentReputation = 0, WorldReputation = 0, Height = 180, DateOfBirth = new DateOnly(2000, 1, 1),
            RawAttributes = p.RawAttributes, AttributeScale = 5, Positions = p.Positions, Personality = p.Personality,
            PlayingTeamAddress = 0x100, ContractTeamAddress = 0x200,
        };
        var criteria = new MainWindow.ScoutCriteria();
        Assert.False(Engine.Matches(loaned, criteria, Today, null, null));
        Assert.True(Engine.Matches(loaned, criteria with { HideLoaned = false }, Today, null, null));
        Assert.True(Engine.Matches(p, criteria, Today, null, null));
    }
}

