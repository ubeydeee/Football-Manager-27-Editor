namespace Fm27Editor.Core.Training;

/// <summary>
/// The tactic presets of the Tactics menu (Tercihler): ten styles, nine formation pairs each (in possession / out of possession).
/// Recorded on Game Pass 27.1.1, 30-11-2026, from the menu items the game sent while the user hovered every style; the key is
/// the game's own preset key, sent back unchanged (some keys carry stray spaces, and they are kept). Choosing a preset also sets
/// the mentality, the roles and the team instructions of the preset.
/// </summary>
public static class TacticPresets
{
    public static readonly IReadOnlyList<(string Style, int StyleCode, string Name, string Key)> All =
    [
        ("Topa Sahip Ol", 1129270868, "4-3-3 DOS Geniş / 4-3-3 DOS Geniş", "1--4-3-3 DM Wide _ 4-3-3 DM Wide - control_possession"),
        ("Topa Sahip Ol", 1129270868, "4-3-3 DOS Geniş / 4-4-2 2DOS", "2--4-3-3 DM Wide _ 4-4-2 2DM - control_possession"),
        ("Topa Sahip Ol", 1129270868, "4-3-3 DOS Geniş / 4-1-4-1 DOS", "3--4-3-3 DM Wide _ 4-1-4-1 DM - control_possession"),
        ("Topa Sahip Ol", 1129270868, "4-2-3-1 DOS OOS Geniş / 4-4-2 2DOS", "4--4-2-3-1 DM AM Wide _ 4-4-2 2DM - control_possession"),
        ("Topa Sahip Ol", 1129270868, "4-2-3-1 DOS OOS Geniş / 4-4-1-1 2DOS", "5--4-2-3-1 DM AM Wide _ 4-4-1-1 2DM - control_possession"),
        ("Topa Sahip Ol", 1129270868, "4-2-3-1 DOS OOS Geniş / 4-3-3 DOS Geniş", "6--4-2-3-1 DM AM Wide _ 4-3-3 DM Wide - control_possession"),
        ("Topa Sahip Ol", 1129270868, "5-2-3 DOS Geniş / 5-2-3 DOS Geniş", "7--5-2-3 DM Wide _ 5-2-3 DM Wide - control_possession"),
        ("Topa Sahip Ol", 1129270868, "5-2-3 DOS Geniş / 5-2-2-1 DOS OOS", "8--5-2-3 DM Wide _ 5-2-2-1 DM AM - control_possession"),
        ("Topa Sahip Ol", 1129270868, "5-2-3 DOS Geniş / 4-3-3 DOS Geniş", "9-- 5-2-3 DM Wide _ 4-3-3 DM Wide - control_possession"),
        ("Gegenpress", 1195722565, "4-3-3 DOS Geniş / 4-3-3 DOS Geniş", "1--4-3-3 DM Wide _ 4-3-3 DM Wide - gegenpress"),
        ("Gegenpress", 1195722565, "4-3-3 DOS Geniş / 4-4-2 2DOS", "2--4-3-3 DM Wide _ 4-4-2 2DM - gegenpress"),
        ("Gegenpress", 1195722565, "4-3-3 DOS Geniş / 4-1-4-1 DOS", "3--4-3-3 DM Wide _ 4-1-4-1 DM - gegenpress"),
        ("Gegenpress", 1195722565, "4-2-3-1 DOS OOS Geniş / 4-4-2 2DOS", "4--4-2-3-1 DM AM Wide _ 4-4-2 2DM - gegenpress"),
        ("Gegenpress", 1195722565, "4-2-3-1 DOS OOS Geniş / 4-4-1-1 2DOS", "5--4-2-3-1 DM AM Wide _ 4-4-1-1 2DM - gegenpress"),
        ("Gegenpress", 1195722565, "4-2-3-1 DOS OOS Geniş / 4-3-3 DOS Geniş", "6--4-2-3-1 DM AM Wide _ 4-3-3 DM Wide - gegenpress"),
        ("Gegenpress", 1195722565, "4-2-4 DOS Geniş / 4-4-2 2DOS", "7--4-2-4 DM Wide _ 4-4-2 2DM - gegenpress"),
        ("Gegenpress", 1195722565, "4-2-4 DOS Geniş / 4-4-1-1 2DOS", "8--4-2-4 DM Wide _ 4-4-1-1 2DM - gegenpress"),
        ("Gegenpress", 1195722565, "4-2-4 DOS Geniş / 5-3-2 DOS KB", "9--4-2-4 DM Wide _ 5-3-2 DM WB - gegenpress"),
        ("Tiki-Taka", 1414089545, "4-3-3 DOS Geniş / 4-3-3 DOS Geniş", "1--4-3-3 DM Wide _ 4-3-3 DM Wide - tiki-taka"),
        ("Tiki-Taka", 1414089545, "4-3-3 DOS Geniş / 4-4-2 2DOS", "2--4-3-3 DM Wide _ 4-4-2 2DM - tiki-taka"),
        ("Tiki-Taka", 1414089545, "4-3-3 DOS Geniş / 4-1-4-1 DOS", "3--4-3-3 DM Wide _ 4-1-4-1 DM - tiki-taka"),
        ("Tiki-Taka", 1414089545, "4-2-3-1 DOS OOS Geniş / 4-4-2 2DOS", "4--4-2-3-1 DM AM Wide _ 4-4-2 2DM - tiki-taka"),
        ("Tiki-Taka", 1414089545, "4-2-3-1 DOS OOS Geniş / 4-4-1-1 2DOS", "5--4-2-3-1 DM AM Wide _ 4-4-1-1 2DM - tiki-taka"),
        ("Tiki-Taka", 1414089545, "4-2-3-1 DOS OOS Geniş / 4-3-3 DOS Geniş", "6--4-2-3-1 DM AM Wide _ 4-3-3 DM Wide - tiki-taka"),
        ("Tiki-Taka", 1414089545, "5-2-3 DOS Geniş / 5-2-3 DOS Geniş", "7--5-2-3 DM Wide _ 5-2-3 DM Wide - tiki-taka"),
        ("Tiki-Taka", 1414089545, "5-2-3 DOS Geniş / 5-2-2-1 DOS OOS", "8--5-2-3 DM Wide _ 5-2-2-1 DM AM - tiki-taka"),
        ("Tiki-Taka", 1414089545, "5-2-3 DOS Geniş / 4-3-3 DOS Geniş", "9-- 5-2-3 DM Wide _ 4-3-3 DM Wide - tiki-taka"),
        ("Dikey Tiki-Taka", 1447383636, "4-3-3 DOS Geniş / 4-3-3 DOS Geniş", "1--4-3-3 DM Wide _ 4-3-3 DM Wide - vertical_tiki-taka"),
        ("Dikey Tiki-Taka", 1447383636, "4-3-3 DOS Geniş / 4-4-2 2DOS", "2--4-3-3 DM Wide _ 4-4-2 2DM - vertical_tiki-taka"),
        ("Dikey Tiki-Taka", 1447383636, "4-3-3 DOS Geniş / 4-1-4-1 DOS", "3--4-3-3 DM Wide _ 4-1-4-1 DM - vertical_tiki-taka"),
        ("Dikey Tiki-Taka", 1447383636, "4-4-2 Baklava Dar / 4-4-2 Baklava Dar", "4--4-4-2 Diamond Narrow _ 4-4-2 Diamond Narrow - vertical_tiki-taka"),
        ("Dikey Tiki-Taka", 1447383636, "4-4-2 Baklava Dar / 4-3-3 DOS Geniş", "5--4-4-2 Diamond Narrow _ 4-3-3 DM Wide - vertical_tiki-taka"),
        ("Dikey Tiki-Taka", 1447383636, "4-4-2 Baklava Dar / 4-4-2 2DOS", "6--4-4-2 Diamond Narrow _ 4-4-2 2DM - vertical_tiki-taka"),
        ("Dikey Tiki-Taka", 1447383636, "4-2-3-1 DOS OOS Geniş / 4-4-2 2DOS", "7--4-2-3-1 DM AM Wide _ 4-4-2 2DM - vertical_tiki-taka"),
        ("Dikey Tiki-Taka", 1447383636, "4-2-3-1 DOS OOS Geniş / 4-4-1-1 2DOS", "8--4-2-3-1 DM AM Wide _ 4-4-1-1 2DM - vertical_tiki-taka"),
        ("Dikey Tiki-Taka", 1447383636, "4-2-3-1 DOS OOS Geniş / 4-3-3 DOS Geniş", "9--4-2-3-1 DM AM Wide _ 4-3-3 DM Wide - vertical_tiki-taka"),
        ("Kanat Oyunu", 1464421959, "4-2-4 DOS Geniş / 4-4-2 2DOS", "1--4-2-4 DM Wide _ 4-4-2 2DM - wing_play"),
        ("Kanat Oyunu", 1464421959, "4-2-4 DOS Geniş / 4-4-1-1 2DOS", "2--4-2-4 DM Wide _ 4-4-1-1 2DM - wing_play"),
        ("Kanat Oyunu", 1464421959, "4-2-4 DOS Geniş / 5-3-2 DOS KB", "3--4-2-4 DM Wide _ 5-3-2 DM WB - wing_play"),
        ("Kanat Oyunu", 1464421959, "4-3-3 DOS Geniş / 4-3-3 DOS Geniş", "4--4-3-3 DM Wide _ 4-3-3 DM Wide - wing_play"),
        ("Kanat Oyunu", 1464421959, "4-3-3 DOS Geniş / 4-4-2 2DOS", "5--4-3-3 DM Wide _ 4-4-2 2DM - wing_play"),
        ("Kanat Oyunu", 1464421959, "4-3-3 DOS Geniş / 4-1-4-1 DOS", "6--4-3-3 DM Wide _ 4-1-4-1 DM - wing_play"),
        ("Kanat Oyunu", 1464421959, "4-2-3-1 DOS OOS Geniş / 4-4-2 2DOS", "7--4-2-3-1 DM AM Wide _ 4-4-2 2DM - wing_play"),
        ("Kanat Oyunu", 1464421959, "4-2-3-1 DOS OOS Geniş / 4-4-1-1 2DOS", "8--4-2-3-1 DM AM Wide _ 4-4-1-1 2DM - wing_play"),
        ("Kanat Oyunu", 1464421959, "4-2-3-1 DOS OOS Geniş / 4-3-3 DOS Geniş", "9--4-2-3-1 DM AM Wide _ 4-3-3 DM Wide - wing_play"),
        ("Uzun Top", 1380930900, "4-2-4 DOS Geniş / 4-4-2 2DOS", "1--4-2-4 DM Wide _ 4-4-2 2DM - route_one"),
        ("Uzun Top", 1380930900, "4-2-4 DOS Geniş / 4-4-1-1 2DOS", "2--4-2-4 DM Wide _ 4-4-1-1 2DM - route_one"),
        ("Uzun Top", 1380930900, "4-2-4 DOS Geniş / 5-3-2 DOS KB", "3--4-2-4 DM Wide _ 5-3-2 DM WB - route_one "),
        ("Uzun Top", 1380930900, "4-3-3 DOS Geniş / 4-3-3 DOS Geniş", "4--4-3-3 DM Wide _ 4-3-3 DM Wide - route_one"),
        ("Uzun Top", 1380930900, "4-3-3 DOS Geniş / 4-4-2 2DOS", "5--4-3-3 DM Wide _ 4-4-2 2DM - route_one"),
        ("Uzun Top", 1380930900, "4-3-3 DOS Geniş / 4-1-4-1 DOS", "6--4-3-3 DM Wide _ 4-1-4-1 DM - route_one"),
        ("Uzun Top", 1380930900, "5-3-2 DOS KB / 5-3-2 DOS KB", "7--5-3-2 DM WB _ 5-3-2 DM WB - route_one"),
        ("Uzun Top", 1380930900, "5-3-2 DOS KB / 5-2-1-2 DOS OOS", "8--5-3-2 DM WB _ 5-2-1-2 DM AM - route_one"),
        ("Uzun Top", 1380930900, "5-3-2 DOS KB / 4-4-2 2DOS", "9--5-3-2 DM WB _ 4-4-2 2DM - route_one"),
        ("Akıcı Kontra Atak", 1179407689, "4-3-3 DOS Geniş / 4-3-3 DOS Geniş", "1--4-3-3 DM Wide _ 4-3-3 DM Wide - fluid_counter-attack"),
        ("Akıcı Kontra Atak", 1179407689, "4-3-3 DOS Geniş / 4-4-2 2DOS", "2--4-3-3 DM Wide _ 4-4-2 2DM - fluid_counter-attack"),
        ("Akıcı Kontra Atak", 1179407689, "4-3-3 DOS Geniş / 4-1-4-1 DOS", "3--4-3-3 DM Wide _ 4-1-4-1 DM - fluid_counter-attack"),
        ("Akıcı Kontra Atak", 1179407689, "4-2-3-1 DOS OOS Geniş / 4-4-2 2DOS", "4--4-2-3-1 DM AM Wide _ 4-4-2 2DM - fluid_counter-attack"),
        ("Akıcı Kontra Atak", 1179407689, "4-2-3-1 DOS OOS Geniş / 4-4-1-1 2DOS", "5--4-2-3-1 DM AM Wide _ 4-4-1-1 2DM - fluid_counter-attack"),
        ("Akıcı Kontra Atak", 1179407689, "4-2-3-1 DOS OOS Geniş / 4-3-3 DOS Geniş", "6--4-2-3-1 DM AM Wide _ 4-3-3 DM Wide - fluid_counter-attack"),
        ("Akıcı Kontra Atak", 1179407689, "5-2-2-1 DOS OOS / 5-2-2-1 DOS OOS", "7--5-2-2-1 DM AM _ 5-2-2-1 DM AM - fluid_counter-attack"),
        ("Akıcı Kontra Atak", 1179407689, "5-2-2-1 DOS OOS / 5-2-3 DOS Geniş", "8--5-2-2-1 DM AM _ 5-2-3 DM Wide - fluid_counter-attack"),
        ("Akıcı Kontra Atak", 1179407689, "5-2-2-1 DOS OOS / 4-3-2-1 DOS OOS Dar", "9--5-2-2-1 DM AM _ 4-3-2-1 DM AM Narrow - fluid_counter-attack"),
        ("Hızlı Kontra Atak", 1145655877, "4-4-2 2DOS / 4-4-2 2DOS", "1--4-4-2 2DM _ 4-4-2 2DM - direct_counter-attack"),
        ("Hızlı Kontra Atak", 1145655877, "4-4-2 2DOS / 4-4-1-1 2DOS", "2--4-4-2 2DM _ 4-4-1-1 2DM - direct_counter-attack"),
        ("Hızlı Kontra Atak", 1145655877, "4-4-2 2DOS / 5-3-2 DOS KB", "3--4-4-2 2DM _ 5-3-2 DM WB - direct_counter-attack"),
        ("Hızlı Kontra Atak", 1145655877, "4-3-3 DOS Geniş / 4-3-3 DOS Geniş", "4--4-3-3 DM Wide _ 4-3-3 DM Wide - direct_counter-attack"),
        ("Hızlı Kontra Atak", 1145655877, "4-3-3 DOS Geniş / 4-4-2 2DOS", "5--4-3-3 DM Wide _ 4-4-2 2DM - direct_counter-attack"),
        ("Hızlı Kontra Atak", 1145655877, "4-3-3 DOS Geniş / 4-1-4-1 DOS", "6--4-3-3 DM Wide _ 4-1-4-1 DM - direct_counter-attack"),
        ("Hızlı Kontra Atak", 1145655877, "5-2-3 DOS Geniş / 5-2-3 DOS Geniş", "7--5-2-3 DM Wide _ 5-2-3 DM Wide - direct_counter-attack"),
        ("Hızlı Kontra Atak", 1145655877, "5-2-3 DOS Geniş / 5-2-2-1 DOS OOS", "8--5-2-3 DM Wide _ 5-2-2-1 DM AM - direct_counter-attack"),
        ("Hızlı Kontra Atak", 1145655877, "5-2-3 DOS Geniş / 4-3-3 DOS Geniş", "9--5-2-3 DM Wide _ 4-3-3 DM Wide - direct_counter-attack"),
        ("Catenaccio", 1128354885, "5-2-3 DOS Geniş / 5-2-3 DOS Geniş", "1--5-2-3 DM Wide _ 5-2-3 DM Wide - catenaccio"),
        ("Catenaccio", 1128354885, "5-2-3 DOS Geniş / 5-2-2-1 DOS OOS", "2--5-2-3 DM Wide _ 5-2-2-1 DM AM - catenaccio"),
        ("Catenaccio", 1128354885, "5-2-3 DOS Geniş / 4-3-3 DOS Geniş", "3--5-2-3 DM Wide _ 4-3-3 DM Wide - catenaccio"),
        ("Catenaccio", 1128354885, "5-2-1-2 DOS OOS / 5-2-1-2 DOS OOS", "4--5-2-1-2 DM AM _ 5-2-1-2 DM AM - catenaccio"),
        ("Catenaccio", 1128354885, "5-2-1-2 DOS OOS / 5-3-2 DOS KB", "5--5-2-1-2 DM AM _ 5-3-2 DM WB - catenaccio"),
        ("Catenaccio", 1128354885, "5-2-1-2 DOS OOS / 4-4-2 Baklava Dar", "6--5-2-1-2 DM AM _ 4-4-2 Diamond Narrow - catenaccio"),
        ("Catenaccio", 1128354885, "5-2-2-1 DOS OOS / 5-2-2-1 DOS OOS", "7--5-2-2-1 DM AM _ 5-2-2-1 DM AM - catenaccio"),
        ("Catenaccio", 1128354885, "5-2-2-1 DOS OOS / 5-2-3 DOS Geniş", "8--5-2-2-1 DM AM _ 5-2-3 DM Wide - catenaccio"),
        ("Catenaccio", 1128354885, "5-2-2-1 DOS OOS / 4-3-2-1 DOS OOS Dar", "9--5-2-2-1 DM AM _ 4-3-2-1 DM AM Narrow - catenaccio"),
        ("Kaleye Otobüs Çek", 1346458187, "4-4-2 2DOS / 4-4-2 2DOS", "1--4-4-2 2DM _ 4-4-2 2DM - park_the_bus"),
        ("Kaleye Otobüs Çek", 1346458187, "4-4-2 2DOS / 4-4-1-1 2DOS", "2--4-4-2 2DM _ 4-4-1-1 2DM - park_the_bus"),
        ("Kaleye Otobüs Çek", 1346458187, "4-4-2 2DOS / 5-3-2 DOS KB", "3--4-4-2 2DM _ 5-3-2 DM WB - park_the_bus"),
        ("Kaleye Otobüs Çek", 1346458187, "5-2-3 DOS Geniş / 5-2-3 DOS Geniş", "4--5-2-3 DM Wide _ 5-2-3 DM Wide - park_the_bus"),
        ("Kaleye Otobüs Çek", 1346458187, "5-2-3 DOS Geniş / 5-2-2-1 DOS OOS", "5--5-2-3 DM Wide _ 5-2-2-1 DM AM - park_the_bus"),
        ("Kaleye Otobüs Çek", 1346458187, "5-2-3 DOS Geniş / 4-3-3 DOS Geniş", "6--5-2-3 DM Wide _ 4-3-3 DM Wide - park_the_bus"),
        ("Kaleye Otobüs Çek", 1346458187, "4-3-3 DOS Geniş / 4-3-3 DOS Geniş", "7--4-3-3 DM Wide _ 4-3-3 DM Wide - park_the_bus"),
        ("Kaleye Otobüs Çek", 1346458187, "4-3-3 DOS Geniş / 4-4-2 2DOS", "8--4-3-3 DM Wide _ 4-4-2 2DM - park_the_bus"),
        ("Kaleye Otobüs Çek", 1346458187, "4-3-3 DOS Geniş / 4-1-4-1 DOS", "9--4-3-3 DM Wide _ 4-1-4-1 DM - park_the_bus"),
    ];

    /// <summary>The formation in possession, as the menu writes it ("4-2-3-1 DOS OOS Geniş").</summary>
    public static string InPossession(string name) => name.Split(" / ")[0].Trim();

    /// <summary>The presets whose in-possession formation starts with the given shape ("4-3-3", "4-2-3-1").</summary>
    public static IEnumerable<(string Style, int StyleCode, string Name, string Key)> ForShape(string shape) =>
        All.Where(p => InPossession(p.Name) == shape || InPossession(p.Name).StartsWith(shape + " ", StringComparison.Ordinal));

    /// <summary>The command line for the training plugin.</summary>
    public static string Command((string Style, int StyleCode, string Name, string Key) p) =>
        $"sablon {p.StyleCode} {Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(p.Name))} {Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(p.Key))}";
}
