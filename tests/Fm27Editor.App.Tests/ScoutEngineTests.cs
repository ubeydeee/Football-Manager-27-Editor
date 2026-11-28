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
}
