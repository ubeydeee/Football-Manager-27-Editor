using Fm27Editor.Core.Players;
using W = Fm27Editor.App.MainWindow;

namespace Fm27Editor.App.Tests;

/// <summary>
/// The assistant's tactical rules. Expected values are the coaching rules the code cites, worked out by hand: FM Scout's FM26
/// team instructions guide (a line of engagement goes with a matching defensive line, pressing and defensive transition;
/// playing through the press starts with short goal kicks to the centre backs), FM Blog's and Passion4FM's opposition
/// instruction guides (do not tight mark or press a player much quicker than the man facing him; press keepers and centre
/// backs only in a high press), the owner's decisions recorded in the rule audit, and the card labels the game showed
/// (<see cref="Fm27Editor.Core.Training.TacticInstructions"/>).
/// </summary>
public sealed class AssistantRulesTests
{
    const int Gk = 0, Dl = 1, Dc1 = 2, Dc2 = 3, Dr = 4, Dm = 5, Mc1 = 6, Mc2 = 7, Aml = 8, St = 9, Amr = 10;

    static readonly PlayerPosition[] FourThreeThree =
    [
        PlayerPosition.Goalkeeper, PlayerPosition.DefenderLeft, PlayerPosition.DefenderCentral, PlayerPosition.DefenderCentral,
        PlayerPosition.DefenderRight, PlayerPosition.DefensiveMidfielder, PlayerPosition.MidfielderCentral, PlayerPosition.MidfielderCentral,
        PlayerPosition.AttackingMidLeft, PlayerPosition.Striker, PlayerPosition.AttackingMidRight,
    ];

    /// <summary>A player with every attribute at 13 apart from the given ones (shown values, 1-20).</summary>
    static PlayerRecord Player(int id, short ca = 120, params (PlayerAttribute Attribute, int Display)[] values)
    {
        var raw = new byte[Enum.GetValues<PlayerAttribute>().Length];
        Array.Fill(raw, (byte)(13 * 5));
        foreach (var (attribute, display) in values) raw[(int)attribute] = (byte)(display * 5);
        var personality = new byte[Enum.GetValues<PersonalityAttribute>().Length];
        Array.Fill(personality, (byte)10);
        return new PlayerRecord
        {
            Address = (ulong)id, VtableRva = 1, Id = id, FirstName = "Oyuncu", LastName = id.ToString(), CurrentAbility = ca, PotentialAbility = ca,
            HomeReputation = 0, CurrentReputation = 0, WorldReputation = 0, Height = 180, DateOfBirth = new DateOnly(2000, 1, 1),
            RawAttributes = raw, AttributeScale = 5, Positions = new byte[Enum.GetValues<PlayerPosition>().Length], Personality = personality,
        };
    }

    /// <summary>A 4-3-3 of plain players (ids <paramref name="firstId"/> + slot), with some slots replaced.</summary>
    static W.Squad Team(int firstId, params (int Slot, PlayerRecord Player)[] changes)
    {
        var eleven = FourThreeThree.Select((position, slot) =>
            (Player: changes.FirstOrDefault(c => c.Slot == slot).Player ?? Player(firstId + slot), Position: position)).ToList();
        return new W.Squad(eleven, eleven.Select(x => new W.SquadPlayer(x.Player, null)).ToList());
    }

    static W.TacticFigures Figures(double pressUnit = 14, double stamina = 14, double cbPace = 14, double forwardPace = 14,
        double forwardWork = 14, double cbAir = 14, double cbBuildMin = 13, double targetAir = 13, bool targetAerial = false,
        double targetPace = 13, double widePace = 13, bool holdingMidfielder = true, int pressingRoles = 0,
        double? paceGap = null, double? theirStrikerAir = null, double? theirCbAir = null) =>
        new(pressUnit, stamina, cbPace, forwardPace, forwardWork, cbAir, cbBuildMin, targetAir, targetAerial, targetPace, widePace,
            holdingMidfielder, pressingRoles, paceGap, theirStrikerAir, theirCbAir);

    static W.Anchors Base(string loe = "Orta Bölgede Pres", string buildUp = "Dengeli", W.Plan plan = W.Plan.Balanced) => new(plan, loe, buildUp);

    static (Dictionary<string, string> Values, List<(string Name, string Value, string Reason, int Priority)> Changes, List<string> Warnings)
        Fix(W.Anchors anchors, W.TacticFigures figures, params (string Name, string Value)[] values)
    {
        var dict = values.ToDictionary(v => v.Name, v => v.Value);
        var warnings = new List<string>();
        var changes = W.Harmonize(dict, anchors, figures, warnings);
        return (dict, changes, warnings);
    }

    static List<(PlayerRecord Player, PlayerPosition Position, List<string> Tips)> Opposition(W.Squad theirs, W.Squad mine, string loe = "Orta Bölgede Pres") =>
        W.OppositionTips(theirs, mine, loe, null, (_, _) => false);

    /// <summary>The instructions (not the notes) given for one opponent player.</summary>
    static List<string> TipsOf(List<(PlayerRecord Player, PlayerPosition Position, List<string> Tips)> advice, int id) =>
        advice.Where(a => a.Player.Id == id).SelectMany(a => a.Tips).Where(t => !t.StartsWith("Not:", StringComparison.Ordinal)).ToList();

    // ---- Team instructions agree with each other ----

    [Fact]
    public void HighPressRaisesTheLineAndThePressing()
    {
        var (values, changes, warnings) = Fix(Base("Önde Pres"), Figures(),
            ("Baskı Hattı", "Önde Pres"), ("Savunma Hattı", "Geride"), ("Pres Şiddeti", "Düşük Şiddetli"));
        Assert.Equal("Önde", values["Savunma Hattı"]);
        Assert.Equal("Çok Şiddetli", values["Pres Şiddeti"]);
        Assert.Equal(2, changes.Count);
        Assert.All(changes, c => Assert.Equal(0, c.Priority));
        Assert.Empty(warnings);
    }

    [Fact]
    public void HighPressWithASlowDefenceAndATiredPressingUnitOnlyWarns()
    {
        // The line of engagement is the user's decision: a slow defence (pace under 12) and a pressing unit under 13.5 are
        // warnings, never changes.
        var (values, changes, warnings) = Fix(Base("Önde Pres"), Figures(pressUnit: 13, cbPace: 11),
            ("Baskı Hattı", "Önde Pres"), ("Savunma Hattı", "Önde"), ("Pres Şiddeti", "Çok Şiddetli"));
        Assert.Equal("Önde Pres", values["Baskı Hattı"]);
        Assert.Empty(changes);
        Assert.Equal(2, warnings.Count);
    }

    [Fact]
    public void LowBlockDropsTheLineEasesThePressingAndRegroups()
    {
        // A low block sits deeper, presses less, regroups when the ball is lost and does not press the keeper's short
        // distribution; players in pressing roles leave the block (FM Blog).
        var (values, changes, warnings) = Fix(Base("Derinde Pres"), Figures(pressingRoles: 2),
            ("Baskı Hattı", "Derinde Pres"), ("Savunma Hattı", "Standart"), ("Pres Şiddeti", "Yüksek Şiddetli"),
            ("Savunma Geçişi", "Karşı Pres"), ("Kaleci Top Dağıtımı - Kısa", "Evet"));
        Assert.Equal("Geride", values["Savunma Hattı"]);
        Assert.Equal("Düşük Şiddetli", values["Pres Şiddeti"]);
        Assert.Equal("Kademeye Dön", values["Savunma Geçişi"]);
        Assert.Equal("Hayır", values["Kaleci Top Dağıtımı - Kısa"]);
        Assert.Equal(4, changes.Count);
        Assert.All(changes, c => Assert.Equal(0, c.Priority));
        Assert.Single(warnings);
    }

    [Theory]
    [InlineData("Çok Önde", "Önde")]
    [InlineData("Çok Geride", "Geride")]
    [InlineData("Standart", "Standart")]
    public void MidBlockTrimsAnExtremeLine(string line, string expected)
    {
        var (values, _, _) = Fix(Base(), Figures(), ("Savunma Hattı", line));
        Assert.Equal(expected, values["Savunma Hattı"]);
    }

    [Theory]
    [InlineData("Geride", "Daha Sık Önde Savun")]
    [InlineData("Önde", "Daha Sık Geriye Yaslan")]
    public void LineMovementDoesNotPullAgainstTheLine(string line, string movement)
    {
        var (values, _, _) = Fix(Base(), Figures(), ("Savunma Hattı", line), ("Savunma Hattı Hareketliliği", movement));
        Assert.Equal("Dengeli", values["Savunma Hattı Hareketliliği"]);
    }

    [Theory]
    // FM Blog: stopping short goal kicks pays only in a high press, with forwards quick and hard-working enough (13+) to
    // close the keeper, centre backs who win the long ball he kicks instead, and a holding midfielder for the second ball.
    [InlineData("Orta Bölgede Pres", 14.0, 14.0, null, true, "Hayır", 0)]
    [InlineData("Önde Pres", 12.0, 14.0, null, true, "Hayır", 1)]
    [InlineData("Önde Pres", 14.0, 12.0, null, true, "Hayır", 1)]
    [InlineData("Önde Pres", 14.0, 14.0, 16.0, true, "Hayır", 1)]
    [InlineData("Önde Pres", 14.0, 14.0, null, false, "Hayır", 1)]
    [InlineData("Önde Pres", 14.0, 14.0, 15.0, true, "Evet", -1)]
    public void PressingShortGoalKicksNeedsTheRightTeam(string loe, double forwardPace, double forwardWork, double? theirStrikerAir,
        bool holdingMidfielder, string expected, int priority)
    {
        var (values, changes, _) = Fix(Base(loe),
            Figures(forwardPace: forwardPace, forwardWork: forwardWork, theirStrikerAir: theirStrikerAir, holdingMidfielder: holdingMidfielder),
            ("Kaleci Top Dağıtımı - Kısa", "Evet"));
        Assert.Equal(expected, values["Kaleci Top Dağıtımı - Kısa"]);
        var change = changes.Where(c => c.Name == "Kaleci Top Dağıtımı - Kısa").Select(c => (int?)c.Priority).SingleOrDefault();
        Assert.Equal(priority < 0 ? (int?)null : priority, change);
    }

    [Theory]
    // The top pressing step is for an elite pressing unit (stamina and work rate 15+); stamina weighs more in FM27.
    [InlineData(14.9, "Çok Şiddetli")]
    [InlineData(15.0, "Yüksek Şiddetli")]
    public void TopPressingStepNeedsAnElitePressingUnit(double pressUnit, string expected)
    {
        var (values, _, _) = Fix(Base(), Figures(pressUnit: pressUnit), ("Pres Şiddeti", "Yüksek Şiddetli"));
        Assert.Equal(expected, values["Pres Şiddeti"]);
    }

    [Theory]
    // Counter-pressing needs stamina and work rate of 14, and 15 on top of a high press.
    [InlineData("Orta Bölgede Pres", 13.9, "Standart")]
    [InlineData("Orta Bölgede Pres", 14.0, "Karşı Pres")]
    [InlineData("Önde Pres", 14.5, "Standart")]
    [InlineData("Önde Pres", 15.0, "Karşı Pres")]
    public void CounterPressNeedsThePressingUnit(string loe, double pressUnit, string expected)
    {
        var (values, _, _) = Fix(Base(loe), Figures(pressUnit: pressUnit), ("Savunma Geçişi", "Karşı Pres"));
        Assert.Equal(expected, values["Savunma Geçişi"]);
    }

    [Fact]
    public void PlayingThroughThePressStartsWithShortGoalKicksToTheCentreBacks()
    {
        // "Aut Atışları" is the goal kick card. A centre back under 12 on the ball is a risk the guide names.
        var (values, changes, warnings) = Fix(Base(buildUp: "Presi Paslaşarak Kır"), Figures(cbBuildMin: 11),
            ("Aut Atışları", "Uzun"), ("Kalecinin Topu Oyuna Sokması", "Pivot Santrafor"));
        Assert.Equal("Kısa", values["Aut Atışları"]);
        Assert.Equal("Stoperler", values["Kalecinin Topu Oyuna Sokması"]);
        Assert.All(changes, c => Assert.Equal(0, c.Priority));
        Assert.Single(warnings);
    }

    [Theory]
    // Going long: long goal kicks, aimed at a target man who beats their centre backs in the air (15+), else a quick
    // striker's runs (15+), else quick wingers (14+); with none of them the keeper's target is left to him.
    [InlineData(16.0, 15.0, 13.0, 13.0, "Pivot Santrafor")]
    [InlineData(16.0, 17.0, 16.0, 13.0, "Rakip Defansın Arkasına")]
    [InlineData(14.0, 13.0, 16.0, 13.0, "Rakip Defansın Arkasına")]
    [InlineData(14.0, 13.0, 13.0, 15.0, "Kanatlar")]
    [InlineData(14.0, 13.0, 13.0, 13.0, "Dengeli")]
    public void GoingLongAimsTheGoalKicksAtTheBestLongTarget(double targetAir, double theirCbAir, double targetPace, double widePace, string expected)
    {
        var (values, _, _) = Fix(Base(buildUp: "Presi Uzun Topla Kır"),
            Figures(targetAir: targetAir, theirCbAir: theirCbAir, targetPace: targetPace, widePace: widePace),
            ("Aut Atışları", "Kısa"), ("Kalecinin Topu Oyuna Sokması", "Stoperler"));
        Assert.Equal("Uzun", values["Aut Atışları"]);
        Assert.Equal(expected, values["Kalecinin Topu Oyuna Sokması"]);
    }

    [Theory]
    // A counter goes at a higher tempo with a keeper who releases the ball quickly (the guide; both FM27 counter-attacking
    // styles); a team under 13 stamina keeps a standard tempo. Forwards under 14 pace are a warning.
    [InlineData(14.0, "Yüksek")]
    [InlineData(12.0, "Standart")]
    public void CounterAttackingPlanPlaysQuickly(double stamina, string tempo)
    {
        var (values, _, warnings) = Fix(Base(plan: W.Plan.Counter), Figures(stamina: stamina, forwardPace: 13),
            ("Hücum Geçişi", "Kontratak"), ("Tempo", "Düşük"), ("Kalecinin Topu Oyuna Sokması (Hız)", "Tempoyu Düşür"));
        Assert.Equal(tempo, values["Tempo"]);
        Assert.Equal("Topu Hızlıca Çıkar", values["Kalecinin Topu Oyuna Sokması (Hız)"]);
        Assert.Equal("Kontratak", values["Hücum Geçişi"]);
        Assert.Single(warnings);
    }

    [Theory]
    [InlineData("Dikine Uzun Paslı")]
    [InlineData("İleri Şişir")]
    public void DirectPassingDoesNotWorkTheBallIntoTheBox(string passing)
    {
        var (values, _, _) = Fix(Base(), Figures(), ("Pas Anlayışı", passing), ("Sabır", "Rakip Ceza Alanına Paslaşarak Gir"));
        Assert.Equal("Standart", values["Sabır"]);
    }

    [Theory]
    // Early crosses need a box target two points better in the air than their centre backs.
    [InlineData(15.0, "Standart")]
    [InlineData(16.0, "Fazla Bekletmeden Orta Aç")]
    public void EarlyCrossesNeedATargetWhoBeatsTheirCentreBacks(double targetAir, string expected)
    {
        var (values, _, _) = Fix(Base(), Figures(targetAir: targetAir, theirCbAir: 14), ("Sabır", "Fazla Bekletmeden Orta Aç"));
        Assert.Equal(expected, values["Sabır"]);
    }

    [Theory]
    [InlineData(false, "Yerden Orta Yap")]
    [InlineData(true, "Havadan Orta Yap")]
    public void HighCrossesNeedAnAerialTarget(bool aerialTarget, string expected)
    {
        var (values, _, _) = Fix(Base(), Figures(targetAerial: aerialTarget), ("Orta Açış Şekli", "Havadan Orta Yap"));
        Assert.Equal(expected, values["Orta Açış Şekli"]);
    }

    [Theory]
    [InlineData("Sol", "Sağ", "Sol")]
    [InlineData("Sağ", "Sol", "Sağ")]
    [InlineData("Her İki Kanat", "Sağ", "Sağ")]
    public void RunsGoWherePlayIsSent(string focus, string runs, string expected)
    {
        var (values, _, _) = Fix(Base(), Figures(), ("Oynanacak Bölge", focus), ("Destek Koşuları", runs));
        Assert.Equal(expected, values["Destek Koşuları"]);
    }

    [Theory]
    // Passion4FM: keep the ball away from the flanks that feed a striker two points better in the air than our centre
    // backs, and stop the crosses.
    [InlineData(16.0, "Rakibi Merkezden Oynamaya Zorla", "Ortaları Engelle")]
    [InlineData(15.0, "Rakibi Kanatlardan Oynamaya Zorla", "Rakibin Orta Yapmasına İzin Ver")]
    public void AStrikerWhoBeatsOurCentreBacksInTheAirKeepsPlayCentral(double theirStrikerAir, string focus, string crosses)
    {
        var (values, _, _) = Fix(Base(), Figures(cbAir: 14, theirStrikerAir: theirStrikerAir),
            ("Pres Odağı", "Rakibi Kanatlardan Oynamaya Zorla"), ("Rakibe Orta Fırsatı", "Rakibin Orta Yapmasına İzin Ver"));
        Assert.Equal(focus, values["Pres Odağı"]);
        Assert.Equal(crosses, values["Rakibe Orta Fırsatı"]);
    }

    [Theory]
    [InlineData("Önde Pres", "Presi Paslaşarak Kır", 1, "Kontratak")]
    [InlineData("Derinde Pres", "Presi Uzun Topla Kır", 2, "Dağılımı Koru")]
    [InlineData("Orta Bölgede Pres", "Dengeli", 0, "Standart")]
    public void TheUsersPlanLineOfEngagementAndBuildUpAreNeverChanged(string loe, string buildUp, int plan, string transition)
    {
        // The owner's rule: everything follows his own tactic; problems with his three decisions are only warnings.
        var (values, changes, warnings) = Fix(Base(loe, buildUp, (W.Plan)plan),
            Figures(pressUnit: 12, stamina: 12, cbPace: 10, forwardPace: 12, cbAir: 12, cbBuildMin: 10, pressingRoles: 3,
                paceGap: 3, theirStrikerAir: 17, theirCbAir: 16),
            ("Baskı Hattı", loe), ("Oyun Kurulumu Stratejisi", buildUp), ("Hücum Geçişi", transition),
            ("Savunma Hattı", "Çok Önde"), ("Pres Şiddeti", "Yüksek Şiddetli"), ("Savunma Geçişi", "Karşı Pres"),
            ("Kaleci Top Dağıtımı - Kısa", "Evet"), ("Tempo", "Çok Düşük"), ("Aut Atışları", "Karışık"),
            ("Pas Anlayışı", "Dikine Uzun Paslı"), ("Sabır", "Rakip Ceza Alanına Paslaşarak Gir"));
        Assert.DoesNotContain(changes, c => W.AnchorCards.Contains(c.Name));
        Assert.Equal(loe, values["Baskı Hattı"]);
        Assert.Equal(buildUp, values["Oyun Kurulumu Stratejisi"]);
        Assert.Equal(transition, values["Hücum Geçişi"]);
        Assert.NotEmpty(changes);
        if (loe != "Orta Bölgede Pres" || buildUp != "Dengeli" || plan != 0) Assert.NotEmpty(warnings);
    }

    [Theory]
    // When five changes cannot hold every fix, the defensive shape (line of engagement) goes first, then the build-up,
    // then the attacking plan, then the rest.
    [InlineData("Pres Şiddeti", "Aut Atışları")]
    [InlineData("Aut Atışları", "Tempo")]
    [InlineData("Tempo", "Destek Koşuları")]
    public void FixesForTheLineOfEngagementComeBeforeTheBuildUpAndThePlan(string first, string later) =>
        Assert.True(W.AnchorRank(first) < W.AnchorRank(later));

    [Theory]
    // A counter-attacking transition makes a counter plan, keeping shape a possession plan; otherwise short passing does.
    [InlineData("Kontratak", null, 1)]
    [InlineData("Dağılımı Koru", null, 2)]
    [InlineData(null, "Kısa Pas", 2)]
    [InlineData("Standart", "Aşırı Kısa Pas", 2)]
    [InlineData("Kontratak", "Kısa Pas", 1)]
    [InlineData(null, "Dikine Uzun Paslı", 0)]
    [InlineData(null, null, 0)]
    public void PlanFollowsTheTransitionThenThePassing(string? transition, string? passing, int expected)
    {
        var values = new Dictionary<string, string>();
        if (transition is not null) values["Hücum Geçişi"] = transition;
        if (passing is not null) values["Pas Anlayışı"] = passing;
        Assert.Equal((W.Plan)expected, W.TacticPlanOf(values));
    }

    [Theory]
    [InlineData("Kalecinin Topu Oyuna Sokması (Hız)", "Topu Hızlıca Elden Çıkar", "Topu Hızlıca Çıkar")]
    [InlineData("Pas Anlayışı", "Dikine Uzun Pas", "Dikine Uzun Paslı")]
    [InlineData("Pres Şiddeti", "Çok Şiddetli", "Çok Şiddetli")]
    public void OlderWordingBecomesTheGamesLabel(string card, string value, string expected) =>
        Assert.Equal(expected, W.Canon(card, value));

    [Theory]
    [InlineData("Dengeli", 1, "Pozitif Futbol")]
    [InlineData("Temkinli", -1, "Savunma Ağırlıklı")]
    [InlineData("Hücum Ağırlıklı", 1, "Hücum Ağırlıklı")]
    [InlineData("Savunma Ağırlıklı", -1, "Savunma Ağırlıklı")]
    public void MentalityMovesOneStepAndStopsAtTheEnds(string from, int steps, string expected) =>
        Assert.Equal(expected, W.ShiftMentality(from, steps));

    // ---- Advice built on the user's tactic ----

    [Fact]
    public void WithTheUsersTacticTheOtherCardsFollowHisDecisions()
    {
        // His tactic: a counter-attacking low block that goes long. The dependent cards follow it and the cards his plan
        // decides (passing, tempo, the keeper's speed) stay at their middle value.
        var users = new W.Anchors(W.Plan.Counter, "Derinde Pres", "Presi Uzun Topla Kır");
        var list = W.TeamInstructions(Team(100), Team(200), users, out var used);
        string V(string name) => list.First(i => i.Name == name).Value;
        Assert.Equal(users, used);
        Assert.Contains(V("Savunma Hattı"), new[] { "Geride", "Çok Geride" });
        Assert.Equal("Düşük Şiddetli", V("Pres Şiddeti"));
        Assert.Equal("Kademeye Dön", V("Savunma Geçişi"));
        Assert.Equal("Hayır", V("Kaleci Top Dağıtımı - Kısa"));
        Assert.Equal("Uzun", V("Aut Atışları"));
        Assert.Equal("Standart", V("Pas Anlayışı"));
        Assert.Equal("Standart", V("Tempo"));
        Assert.Equal("Dengeli", V("Kalecinin Topu Oyuna Sokması (Hız)"));
    }

    [Fact]
    public void WithTheUsersHighPressAndShortBuildUpTheLineIsHighAndGoalKicksShort()
    {
        var users = new W.Anchors(W.Plan.Balanced, "Önde Pres", "Presi Paslaşarak Kır");
        var list = W.TeamInstructions(Team(100), Team(200), users, out _);
        string V(string name) => list.First(i => i.Name == name).Value;
        Assert.Contains(V("Savunma Hattı"), new[] { "Önde", "Çok Önde" });
        Assert.DoesNotContain(V("Pres Şiddeti"), new[] { "Çok Daha Az Şiddetli", "Düşük Şiddetli" });
        Assert.Equal("Kısa", V("Aut Atışları"));
        Assert.Equal("Stoperler", V("Kalecinin Topu Oyuna Sokması"));
    }

    [Fact]
    public void AssistantPressesHighOnlyWhenTheOpponentIsPoorOnTheBallAndWeHaveTheLegs()
    {
        // The guide: press high against defenders and midfielders poor on the ball (11 for Passing, Composure, First
        // Touch), with a pressing unit of 13.5+ stamina and work rate and centre backs with pace (12+).
        PlayerRecord Shaky(int id) => Player(id, 120, (PlayerAttribute.Passing, 11), (PlayerAttribute.Composure, 11), (PlayerAttribute.FirstTouch, 11));
        PlayerRecord Runner(int id) => Player(id, 120, (PlayerAttribute.Stamina, 14), (PlayerAttribute.WorkRate, 14));
        var mine = Team(100, (Dm, Runner(105)), (Mc1, Runner(106)), (Mc2, Runner(107)), (Aml, Runner(108)), (St, Runner(109)), (Amr, Runner(110)));
        var theirs = Team(200, (Dl, Shaky(201)), (Dc1, Shaky(202)), (Dc2, Shaky(203)), (Dr, Shaky(204)), (Dm, Shaky(205)), (Mc1, Shaky(206)), (Mc2, Shaky(207)));
        W.TeamInstructions(mine, theirs, null, out var used);
        Assert.Equal("Önde Pres", used.Loe);

        // The same opponent with a pressing unit at 13.
        W.TeamInstructions(Team(100), theirs, null, out var tired);
        Assert.NotEqual("Önde Pres", tired.Loe);
    }

    // ---- Opposition instructions ----

    [Fact]
    public void AWingerMuchQuickerThanHisMarkerIsNeitherTightMarkedNorPressed()
    {
        // A quick dribbler turns a tight marker and knocks the ball past a presser: stand off him (FM Blog, Passion4FM).
        var winger = Player(208, 120, (PlayerAttribute.Pace, 17), (PlayerAttribute.Acceleration, 17), (PlayerAttribute.Dribbling, 15));
        var tips = TipsOf(Opposition(Team(200, (Aml, winger)), Team(100)), 208);
        Assert.Equal(2, tips.Count);
        Assert.StartsWith("Sıkı Markaj: Hiçbir Zaman", tips[0]);
        Assert.StartsWith("Pres Şiddeti: Hiçbir Zaman", tips[1]);

        // Against a right back just as quick he is no reason to stand off.
        var quickBack = Player(104, 120, (PlayerAttribute.Pace, 17), (PlayerAttribute.Acceleration, 17));
        var againstQuick = TipsOf(Opposition(Team(200, (Aml, winger)), Team(100, (Dr, quickBack))), 208);
        Assert.DoesNotContain(againstQuick, t => t.Contains("Hiçbir Zaman", StringComparison.Ordinal));
    }

    [Theory]
    // Tight mark a target man only with a centre back who matches him on Strength, Heading and Jumping Reach (within a
    // point); one three points weaker should keep off him and the service should be cut instead (Passion4FM).
    [InlineData(16, "Sıkı Markaj: Her Zaman")]
    [InlineData(13, "Sıkı Markaj: Hiçbir Zaman")]
    [InlineData(15, null)]
    public void ATargetManIsTightMarkedOnlyByACentreBackWhoMatchesHim(int ourCentreBack, string? expected)
    {
        var striker = Player(209, 120, (PlayerAttribute.Strength, 17), (PlayerAttribute.Heading, 17), (PlayerAttribute.JumpingReach, 16));
        var centreBack = Player(102, 120, (PlayerAttribute.Strength, ourCentreBack), (PlayerAttribute.Heading, ourCentreBack), (PlayerAttribute.JumpingReach, ourCentreBack));
        var marking = TipsOf(Opposition(Team(200, (St, striker)), Team(100, (Dc1, centreBack))), 209)
            .FirstOrDefault(t => t.StartsWith("Sıkı Markaj", StringComparison.Ordinal));
        if (expected is null) Assert.Null(marking);
        else Assert.StartsWith(expected, marking);
    }

    [Theory]
    [InlineData("Önde Pres", true)]
    [InlineData("Orta Bölgede Pres", false)]
    [InlineData("Derinde Pres", false)]
    public void AKeeperPoorWithHisFeetIsPressedOnlyInAHighPress(string loe, bool pressed)
    {
        var keeper = Player(200, 120, (PlayerAttribute.Kicking, 9), (PlayerAttribute.Passing, 10));
        var tips = TipsOf(Opposition(Team(200, (Gk, keeper)), Team(100), loe), 200);
        Assert.Equal(pressed, tips.Any(t => t.StartsWith("Pres Şiddeti: Her Zaman", StringComparison.Ordinal)));
    }

    [Theory]
    // The owner's decision (audit item 17): showing a one-footed centre back onto his weak foot is a pressing trap, so it
    // is advised only in a high press.
    [InlineData("Önde Pres", true)]
    [InlineData("Orta Bölgede Pres", false)]
    public void ACentreBackIsShownOntoHisWeakFootOnlyInAHighPress(string loe, bool shown)
    {
        var centreBack = Player(202, 120, (PlayerAttribute.LeftFoot, 5), (PlayerAttribute.RightFoot, 18));
        var tips = TipsOf(Opposition(Team(200, (Dc1, centreBack)), Team(100), loe), 202);
        Assert.Equal(shown, tips.Any(t => t.StartsWith("Ayağı Kullanmaya Zorla: Zayıf Ayak", StringComparison.Ordinal)));
    }

    [Theory]
    // An inverted winger is always shown onto his weak foot, to the line; a natural winger is pushed inside onto his weak
    // foot only when their striker is strong in the air (14+), because then his crosses are the danger (Passion4FM).
    [InlineData(8, 18, 13, false)]
    [InlineData(8, 18, 16, true)]
    [InlineData(18, 8, 13, true)]
    public void WhichWingersAreShownOntoTheirWeakFoot(int leftFoot, int rightFoot, int theirStrikerAir, bool shown)
    {
        var winger = Player(210, 120, (PlayerAttribute.LeftFoot, leftFoot), (PlayerAttribute.RightFoot, rightFoot));
        var striker = Player(209, 120, (PlayerAttribute.Heading, theirStrikerAir), (PlayerAttribute.JumpingReach, theirStrikerAir));
        var tips = TipsOf(Opposition(Team(200, (Amr, winger), (St, striker)), Team(100)), 210);
        Assert.Equal(shown, tips.Any(t => t.StartsWith("Ayağı Kullanmaya Zorla: Zayıf Ayak", StringComparison.Ordinal)));
    }

    [Fact]
    public void ALowBlockPressesNoOne()
    {
        var shaky = Player(206, 120, (PlayerAttribute.Composure, 9));
        Assert.Contains(TipsOf(Opposition(Team(200, (Mc1, shaky)), Team(100)), 206), t => t.StartsWith("Pres Şiddeti", StringComparison.Ordinal));
        Assert.DoesNotContain(TipsOf(Opposition(Team(200, (Mc1, shaky)), Team(100), "Derinde Pres"), 206), t => t.StartsWith("Pres Şiddeti", StringComparison.Ordinal));
    }

    [Fact]
    public void AtMostFivePlayersGetInstructionsAndAtMostTwoEach()
    {
        // FM27 counts opposition instructions in a tactic's complexity and too many lower Tactical Understanding (Sports
        // Interactive): the five most dangerous players get at most two instructions each, the rest keep their notes.
        // Here ten players qualify (Composure and Bravery 9); the three finishers and the two best midfielders are the five.
        PlayerRecord Shaky(int id, short ca, int finishing) => Player(id, ca,
            (PlayerAttribute.Composure, 9), (PlayerAttribute.Bravery, 9), (PlayerAttribute.LongShots, 16), (PlayerAttribute.Finishing, finishing));
        var theirs = Team(200,
            (Dl, Shaky(201, 100, 13)), (Dc1, Shaky(202, 100, 13)), (Dc2, Shaky(203, 100, 13)), (Dr, Shaky(204, 100, 13)), (Dm, Shaky(205, 100, 13)),
            (Mc1, Shaky(206, 150, 13)), (Mc2, Shaky(207, 150, 13)), (Aml, Shaky(208, 150, 16)), (St, Shaky(209, 150, 16)), (Amr, Shaky(210, 150, 16)));
        var advice = Opposition(theirs, Team(100));
        bool IsInstruction(string t) => !t.StartsWith("Not:", StringComparison.Ordinal);
        var instructed = advice.Where(a => a.Tips.Any(IsInstruction)).ToList();
        Assert.Equal(new[] { 206, 207, 208, 209, 210 }, instructed.Select(a => a.Player.Id!.Value).Order());
        Assert.All(instructed, a => Assert.InRange(a.Tips.Count(IsInstruction), 1, 2));
        var others = advice.Except(instructed).ToList();
        Assert.Equal(new[] { 201, 202, 203, 204, 205 }, others.Select(a => a.Player.Id!.Value).Order());
        Assert.All(others, a => Assert.All(a.Tips, t => Assert.StartsWith("Not:", t)));
    }

    [Fact]
    public void TheMarkerIsOurPlayerWhoUsuallyFacesThatSlot()
    {
        // Their left winger is faced first by our right back, before our right midfielder; no one faces their keeper.
        var rightMid = Player(1);
        var rightBack = Player(2);
        var mine = new W.Squad([(rightMid, PlayerPosition.MidfielderRight), (rightBack, PlayerPosition.DefenderRight)], []);
        Assert.Same(rightBack, W.MarkerOf(PlayerPosition.AttackingMidLeft, mine));
        Assert.Null(W.MarkerOf(PlayerPosition.Goalkeeper, mine));
    }
}
