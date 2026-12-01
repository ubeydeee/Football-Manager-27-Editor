using Fm27Editor.Core.Game;
using Fm27Editor.Core.Training;

namespace Fm27Editor.Core.Tests;

public class TrainingBridgeTests
{
    static TrainingBridge NewBridge(out string dir)
    {
        dir = Path.Combine(Path.GetTempPath(), "fm27-training-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "BepInEx"));
        return TrainingBridge.For(new GameProcess(0, 0, 0, null), dir) ?? throw new InvalidOperationException("bridge");
    }

    [Fact]
    public void Reads_the_fixtures_the_plugin_wrote()
    {
        var bridge = NewBridge(out string dir);
        try
        {
            Directory.CreateDirectory(bridge.DataDirectory);
            // Lines as the plugin wrote them on Game Pass 27.1.x, 29-11-2026. The game's training calendar showed a home match
            // against Samsunspor on 21-11-2026 and an away match at Trabzonspor on 28-11-2026.
            File.WriteAllLines(Path.Combine(bridge.DataDirectory, "fikstur.txt"),
            [
                "takim\t402654705",
                "1037644\t402654713\t402654705\t2026-11-28",
                "1037637\t402654705\t402654712\t2026-11-21",
            ]);
            var (team, fixtures) = bridge.ReadFixtures();
            Assert.Equal(402654705, team);
            Assert.Equal(2, fixtures.Count);
            Assert.Equal(new TrainingFixture(new DateOnly(2026, 11, 21), 402654705, 402654712), fixtures[0]);
            Assert.Equal(new DateOnly(2026, 11, 28), fixtures[1].Date);
            Assert.Equal(402654705, fixtures[1].AwayTeamId);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Plan_request_is_one_command_line()
    {
        var bridge = NewBridge(out string dir);
        try
        {
            bridge.RequestPlan(new DateOnly(2026, 11, 9), 7, apply: true);
            Assert.True(bridge.CommandPending);
            Assert.Equal(["otoplan 2026-11-09 7"], File.ReadAllLines(Path.Combine(bridge.DataDirectory, "komut.txt")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Instruction_value_matches_game_wording()
    {
        Assert.Equal((17, 2, 3), TacticInstructions.Find("Kalecinin Topu Oyuna Sokması (Hız)", "Topu Hızlıca Elden Çıkar"));
        Assert.Equal((19, 2, 3), TacticInstructions.Find("Dripling", "Teşvik et"));
    }

    [Fact]
    public void Presets_cover_the_menu_and_build_a_command()
    {
        Assert.Equal(90, TacticPresets.All.Count);
        Assert.Equal(10, TacticPresets.All.Select(p => p.Style).Distinct().Count());
        var p = TacticPresets.ForShape("4-3-3").First(x => x.Style == "Gegenpress");
        Assert.Equal("1--4-3-3 DM Wide _ 4-3-3 DM Wide - gegenpress", p.Key);
        Assert.StartsWith("sablon 1195722565 ", TacticPresets.Command(p));
        Assert.DoesNotContain(TacticPresets.ForShape("4-2-4"), x => x.Name.StartsWith("4-2-4") == false);
    }

    [Fact]
    public void Out_of_possession_labels_line_up_with_their_cards()
    {
        // As the game sent them on 30-11-2026 (Team Instructions screen, Game Pass 27.1.1), with one label of an earlier card.
        var got = TacticInstructions.AlignOutOfPossession(["Ortaları Engelle", "Dengeli", "Evet", "Orta Bölgede Pres", "Geride", "Dengeli", "Çok Şiddetli", "Standart"]);
        Assert.Equal("Evet", got["Kaleci Top Dağıtımı - Kısa"]);
        Assert.Equal("Orta Bölgede Pres", got["Baskı Hattı"]);
        Assert.Equal("Çok Şiddetli", got["Pres Şiddeti"]);
        Assert.Equal("Dengeli", got["Pres Odağı"]);
        Assert.Equal("Ortaları Engelle", got["Rakibe Orta Fırsatı"]);
    }

    [Fact]
    public void In_possession_labels_line_up_alternating_or_as_a_block()
    {
        var alternating = TacticInstructions.AlignInPossession(["Dikine Uzun Paslı", "@Pas Anlayışı", "Yüksek", "@Tempo"]);
        Assert.Equal("Dikine Uzun Paslı", alternating["Pas Anlayışı"]);
        Assert.Equal("Yüksek", alternating["Tempo"]);
        var block = TacticInstructions.AlignInPossession(["Takım Oyunu", "Dikine Uzun Paslı", "Yüksek", "Geniş Alan", "Top Oyun İçinde Kalsın",
            "@Pas Anlayışı", "@Tempo", "@Hücum Genişliği", "@Duran Top Kazanmaya Çalış"]);
        Assert.Equal("Dikine Uzun Paslı", block["Pas Anlayışı"]);
        Assert.Equal("Geniş Alan", block["Hücum Genişliği"]);
        Assert.Equal("Top Oyun İçinde Kalsın", block["Duran Top Kazanmaya Çalış"]);
    }

    [Fact]
    public void Reads_the_tactic_the_plugin_wrote_with_both_blocks()
    {
        var bridge = NewBridge(out string dir);
        try
        {
            Directory.CreateDirectory(bridge.DataDirectory);
            // taktik.txt as the plugin wrote it on Game Pass 27.1.1, 30-11-2026 22:55, after the assistant had set three cards.
            // Its per-card lines are the plugin's wrong line-up ("Top Oyun İçinde Kalsın" for twelve cards).
            File.WriteAllLines(Path.Combine(bridge.DataDirectory, "taktik.txt"),
            [
                "# 2026-11-30 22:55:34",
                "Pas Anlayışı\tTop Oyun İçinde Kalsın",
                "Tempo\tTop Oyun İçinde Kalsın",
                "Hücum Genişliği\tTop Oyun İçinde Kalsın",
                "Hücum Geçişi\tTop Oyun İçinde Kalsın",
                "Maç İçindeki Serbestlik\tTop Oyun İçinde Kalsın",
                "Zaman Geçirme\tTop Oyun İçinde Kalsın",
                "Duran Top Kazanmaya Çalış\tTop Oyun İçinde Kalsın",
                "Sabır\tTop Oyun İçinde Kalsın",
                "Uzaktan Şutlar\tTop Oyun İçinde Kalsın",
                "Orta Açış Şekli\tTop Oyun İçinde Kalsın",
                "Dripling\tTop Oyun İçinde Kalsın",
                "Destek Koşuları\tTop Oyun İçinde Kalsın",
                "Oynanacak Bölge\tSağ",
                "Pas Karşılama\tKoşu Yoluna Pas Yap",
                "Oyun Kurulumu Stratejisi\tKoşu Yoluna Pas Yap",
                "Aut Atışları\tKoşu Yoluna Pas Yap",
                "Kalecinin Topu Oyuna Sokması (Hız)\tTopu Hızlıca Çıkar",
                "Kalecinin Topu Oyuna Sokması\tStoperler",
                "#IPSEQ\tDengeli|Kısa|Her İki Kanat|Teşvik et|Standart|Cesaretlendir|Dengeli|Dikine Uzun Paslı|Yüksek|Geniş Alan|Kontratak|Daha Yaratıcı|Daha Seyrek|Top Oyun İçinde Kalsın|@Pas Anlayışı|@Tempo|@Hücum Genişliği|@Hücum Geçişi|@Maç İçindeki Serbestlik|@Zaman Geçirme|@Duran Top Kazanmaya Çalış|@Sabır|@Uzaktan Şutlar|@Orta Açış Şekli|@Dripling|@Destek Koşuları|Sağ|@Oynanacak Bölge|Koşu Yoluna Pas Yap|@Pas Karşılama|@Oyun Kurulumu Stratejisi|@Aut Atışları|Topu Hızlıca Çıkar|@Kalecinin Topu Oyuna Sokması (Hız)|Stoperler|@Kalecinin Topu Oyuna Sokması",
                "#OOP\tDengeli|Dengeli|Evet|Orta Bölgede Pres|Geride|Dengeli|Çok Şiddetli|Standart|Standart",
            ]);
            var (at, v) = bridge.ReadTactic();
            Assert.Equal(new DateTime(2026, 11, 30, 22, 55, 34), at);
            // The game's Team Instructions overview at that moment (owner's screenshots, both tabs).
            var game = new Dictionary<string, string>
            {
                ["Pas Anlayışı"] = "Dikine Uzun Paslı", ["Tempo"] = "Yüksek", ["Hücum Genişliği"] = "Geniş Alan", ["Hücum Geçişi"] = "Kontratak",
                ["Maç İçindeki Serbestlik"] = "Daha Yaratıcı", ["Zaman Geçirme"] = "Daha Seyrek", ["Duran Top Kazanmaya Çalış"] = "Top Oyun İçinde Kalsın",
                ["Sabır"] = "Standart", ["Uzaktan Şutlar"] = "Cesaretlendir", ["Dripling"] = "Teşvik et", ["Destek Koşuları"] = "Her İki Kanat",
                ["Oynanacak Bölge"] = "Sağ", ["Pas Karşılama"] = "Koşu Yoluna Pas Yap", ["Aut Atışları"] = "Kısa",
                ["Kalecinin Topu Oyuna Sokması (Hız)"] = "Topu Hızlıca Çıkar", ["Kalecinin Topu Oyuna Sokması"] = "Stoperler",
                ["Baskı Hattı"] = "Orta Bölgede Pres", ["Savunma Hattı"] = "Geride", ["Savunma Hattı Hareketliliği"] = "Dengeli",
                ["Pres Şiddeti"] = "Çok Şiddetli", ["Savunma Geçişi"] = "Standart", ["Topa Müdahale Ederken"] = "Standart",
                ["Kaleci Top Dağıtımı - Kısa"] = "Evet", ["Pres Odağı"] = "Dengeli", ["Rakibe Orta Fırsatı"] = "Dengeli",
            };
            foreach (var (card, value) in game) Assert.True(v.TryGetValue(card, out var got) && got == value, $"{card}: game {value}, read {v.GetValueOrDefault(card)}");
            // Orta Açış Şekli and Oyun Kurulumu Stratejisi were both "Dengeli" in the game; the two "Dengeli" labels could be
            // several cards', so they stay unknown instead of guessed.
            Assert.False(v.ContainsKey("Orta Açış Şekli"));
            Assert.False(v.ContainsKey("Oyun Kurulumu Stratejisi"));
            Assert.Equal(game.Count, v.Count);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_partial_out_of_possession_refresh_changes_only_cards_it_names_unambiguously()
    {
        var bridge = NewBridge(out string dir);
        try
        {
            Directory.CreateDirectory(bridge.DataDirectory);
            // The full overview as the game sent it on 30-11-2026 22:55, then a refresh of one row. On 23:34 the game sent such
            // a one-label block ("Orta Bölgede Pres") and the plugin let it replace the full one, so eight cards went unread.
            File.WriteAllLines(Path.Combine(bridge.DataDirectory, "taktik.txt"),
            [
                "# 2026-11-30 23:40:00",
                "#OOP\tDengeli|Dengeli|Evet|Orta Bölgede Pres|Geride|Dengeli|Çok Şiddetli|Standart|Standart",
                "#OOPPART\tÖnde Pres|Standart",
            ]);
            var (_, v) = bridge.ReadTactic();
            Assert.Equal("Önde Pres", v["Baskı Hattı"]);          // only Baskı Hattı has that option
            Assert.Equal("Geride", v["Savunma Hattı"]);           // from the full overview
            Assert.Equal("Evet", v["Kaleci Top Dağıtımı - Kısa"]);
            Assert.Equal("Standart", v["Savunma Geçişi"]);        // "Standart" fits several cards, so the refresh does not move it
            Assert.Equal(9, v.Count);
        }
        finally { Directory.Delete(dir, true); }
    }
}
