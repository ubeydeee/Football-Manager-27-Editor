namespace Fm27Editor.Core.Training;

/// <summary>
/// Team instruction numbers the game uses in its quick-change events (the ‹ › arrows on an instruction card). Recorded on Game
/// Pass 27.1.1, 30-11-2026, by stepping every card once in the order the Team Instructions screen shows them; the options are
/// the labels the game showed on each card while the plugin stepped it from its lowest to its highest value.
/// </summary>
public static class TacticInstructions
{
    public static readonly IReadOnlyList<(string Phase, string Name, int Id, string[] Options)> All =
    [
        ("Topa Sahipken", "Pas Anlayışı", 1, ["Aşırı Kısa Pas", "Kısa Pas", "Standart", "Dikine Uzun Paslı", "İleri Şişir"]),
        ("Topa Sahipken", "Tempo", 21, ["Çok Düşük", "Düşük", "Standart", "Yüksek", "Daha Yüksek"]),
        ("Topa Sahipken", "Hücum Genişliği", 4, ["Çok Dar Alan", "Dar Alan", "Standart", "Geniş Alan", "Çok Geniş Alan"]),
        ("Topa Sahipken", "Hücum Geçişi", 3, ["Dağılımı Koru", "Standart", "Kontratak"]),
        ("Topa Sahipken", "Maç İçindeki Serbestlik", 5, ["Daha Disiplinli", "Dengeli", "Daha Yaratıcı"]),
        ("Topa Sahipken", "Zaman Geçirme", 7, ["Daha Seyrek", "Standart", "Daha Sık"]),
        ("Topa Sahipken", "Duran Top Kazanmaya Çalış", 6, ["Top Oyun İçinde Kalsın", "Duran Top Kazanmaya Çalış"]),
        ("Topa Sahipken", "Sabır", 18, ["Fazla Bekletmeden Orta Aç", "Standart", "Rakip Ceza Alanına Paslaşarak Gir"]),
        ("Topa Sahipken", "Uzaktan Şutlar", 27, ["Vazgeçir", "Dengeli", "Cesaretlendir"]),
        ("Topa Sahipken", "Orta Açış Şekli", 26, ["Dengeli", "Havadan Orta Yap", "Sert Orta Yap", "Yerden Orta Yap"]),
        ("Topa Sahipken", "Dripling", 19, ["Vazgeçir", "Dengeli", "Teşvik et"]),
        ("Topa Sahipken", "Destek Koşuları", 28, ["Dengeli", "Sol", "Sağ", "Her İki Kanat"]),
        ("Topa Sahipken", "Oynanacak Bölge", 30, ["Dengeli", "Orta", "Sol", "Sağ", "Her İki Kanat"]),
        ("Topa Sahipken", "Pas Karşılama", 20, ["Ayağa Pas Ver", "Dengeli", "Koşu Yoluna Pas Yap"]),
        ("Topa Sahipken", "Oyun Kurulumu Stratejisi", 24, ["Presi Paslaşarak Kır", "Dengeli", "Presi Uzun Topla Kır"]),
        ("Topa Sahipken", "Aut Atışları", 29, ["Kısa", "Karışık", "Uzun"]),
        ("Topa Sahipken", "Kalecinin Topu Oyuna Sokması (Hız)", 17, ["Tempoyu Düşür", "Dengeli", "Topu Hızlıca Çıkar"]),
        ("Topa Sahipken", "Kalecinin Topu Oyuna Sokması", 16, ["Dengeli", "Stoperler", "Bekler", "Kanatlar", "Oyun Kurucu", "Pivot Santrafor", "Rakip Defansın Arkasına"]),
        ("Top Rakipteyken", "Baskı Hattı", 8, ["Derinde Pres", "Orta Bölgede Pres", "Önde Pres"]),
        ("Top Rakipteyken", "Savunma Hattı", 9, ["Çok Geride", "Geride", "Standart", "Önde", "Çok Önde"]),
        ("Top Rakipteyken", "Savunma Hattı Hareketliliği", 15, ["Daha Sık Önde Savun", "Dengeli", "Daha Sık Geriye Yaslan"]),
        // The game's own labels; the order is the arrows' order, not the wording's.
        ("Top Rakipteyken", "Pres Şiddeti", 10, ["Çok Daha Az Şiddetli", "Düşük Şiddetli", "Standart", "Çok Şiddetli", "Yüksek Şiddetli"]),
        ("Top Rakipteyken", "Savunma Geçişi", 11, ["Kademeye Dön", "Standart", "Karşı Pres"]),
        ("Top Rakipteyken", "Topa Müdahale Ederken", 12, ["Ayakta Savun", "Standart", "Topa Dal"]),
        ("Top Rakipteyken", "Kaleci Top Dağıtımı - Kısa", 23, ["Hayır", "Evet"]),
        ("Top Rakipteyken", "Pres Odağı", 25, ["Rakibi Merkezden Oynamaya Zorla", "Dengeli", "Rakibi Kanatlardan Oynamaya Zorla"]),
        ("Top Rakipteyken", "Rakibe Orta Fırsatı", 22, ["Ortaları Engelle", "Dengeli", "Rakibin Orta Yapmasına İzin Ver"]),
    ];

    public static int? IdOf(string name) => All.FirstOrDefault(i => i.Name == name) is { Id: > 0 } found ? found.Id : null;

    static string Norm(string s) => s.Trim().ToLower(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"));

    /// <summary>The card and the option's place on it (0 = leftmost) for an instruction name and value as the editor writes them;
    /// null when either is not known. Close spellings ("Dikine Uzun Pas" / "Dikine Uzun Paslı") are accepted.</summary>
    public static (int Id, int Index, int Count)? Find(string name, string value)
    {
        var card = All.FirstOrDefault(i => Norm(i.Name) == Norm(name));
        if (card.Options is null)
            card = All.FirstOrDefault(i => Norm(i.Name).StartsWith(Norm(name), StringComparison.Ordinal) || Norm(name).StartsWith(Norm(i.Name), StringComparison.Ordinal));
        if (card.Options is null) return null;
        string v = Norm(value);
        int at = Array.FindIndex(card.Options, o => Norm(o) == v);
        if (at < 0) at = Array.FindIndex(card.Options, o => Norm(o).StartsWith(v, StringComparison.Ordinal) || v.StartsWith(Norm(o), StringComparison.Ordinal));
        // Wording differs between the assistant and the game ("Topu Hızlıca Elden Çıkar" / "Topu Hızlıca Çıkar"):
        // accept the option whose words all appear in the value, or the other way round.
        if (at < 0)
        {
            var vw = v.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            at = Array.FindIndex(card.Options, o =>
            {
                var ow = Norm(o).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                return ow.All(vw.Contains) || vw.All(ow.Contains);
            });
        }
        return at < 0 ? null : (card.Id, at, card.Options.Length);
    }

    /// <summary>The out-of-possession cards in the order of the game's overview list.</summary>
    static readonly string[] OopOverview =
        ["Rakibe Orta Fırsatı", "Pres Odağı", "Kaleci Top Dağıtımı - Kısa", "Baskı Hattı", "Savunma Hattı", "Savunma Hattı Hareketliliği",
         "Pres Şiddeti", "Savunma Geçişi", "Topa Müdahale Ederken"];

    /// <summary>Lines up the out-of-possession labels the game sent as one block (their order shifts between screens) with
    /// the cards: the run of cards, in overview order, where most labels are options of their card wins, and only labels
    /// that are options of their card are kept.</summary>
    public static Dictionary<string, string> AlignOutOfPossession(IReadOnlyList<string> labels)
    {
        var best = new Dictionary<string, string>();
        for (int start = -labels.Count + 1; start < OopOverview.Length; start++)
        {
            var got = new Dictionary<string, string>();
            for (int k = 0; k < labels.Count; k++)
            {
                int c = start + k;
                if (c < 0 || c >= OopOverview.Length) continue;
                var card = All.FirstOrDefault(x => x.Name == OopOverview[c]);
                if (card.Options is not null && card.Options.Any(o => Norm(o) == Norm(labels[k]))) got[card.Name] = labels[k];
            }
            if (got.Count > best.Count) best = got;
        }
        return best;
    }

    /// <summary>Lines up the in-possession labels and card icons (marked with '@' and the card name) in the order the game
    /// sent them. Each run of icons takes, from the labels before it, the run of labels where most are options of their
    /// card (the latest such run on a tie). The game sometimes sends some labels out of card order; a label left over that
    /// is an option of exactly one card still without a value can only be that card's, so it is given to it (unless that
    /// card would get two different labels this way). Other cards stay unknown.</summary>
    public static Dictionary<string, string> AlignInPossession(IReadOnlyList<string> tokens)
    {
        var result = new Dictionary<string, string>();
        var labels = new List<string>();
        var leftover = new List<string>();
        var seen = new List<string>();
        for (int i = 0; i < tokens.Count;)
        {
            if (!tokens[i].StartsWith('@')) { labels.Add(tokens[i]); i++; continue; }
            var run = new List<string>();
            while (i < tokens.Count && tokens[i].StartsWith('@')) { run.Add(tokens[i][1..]); i++; }
            seen.AddRange(run);
            int skip = Math.Max(0, labels.Count - 30);
            leftover.AddRange(labels.Take(skip));
            var window = labels.Skip(skip).ToList();
            Dictionary<string, string> best = new();
            int bestStart = -1;
            for (int start = 0; start + 1 <= window.Count; start++)
            {
                var got = new Dictionary<string, string>();
                for (int k = 0; k < run.Count && start + k < window.Count; k++)
                    if (Find(run[k], window[start + k]) is not null) got[run[k]] = window[start + k];
                if (got.Count >= best.Count && got.Count > 0) { best = got; bestStart = start; }
            }
            foreach (var kv in best) result[kv.Key] = kv.Value;
            for (int k = 0; k < window.Count; k++)
            {
                int r = k - bestStart;
                bool taken = bestStart >= 0 && r >= 0 && r < run.Count && best.TryGetValue(run[r], out var v) && v == window[k];
                if (!taken) leftover.Add(window[k]);
            }
            labels.Clear();
        }
        leftover.AddRange(labels);
        var open = seen.Where(c => !result.ContainsKey(c)).Distinct().ToList();
        var candidates = new Dictionary<string, HashSet<string>>();
        foreach (var label in leftover)
        {
            var owners = open.Where(c => IsOption(c, label)).ToList();
            if (owners.Count != 1) continue;
            var option = OptionOf(owners[0], label)!;
            if (!candidates.TryGetValue(owners[0], out var set)) candidates[owners[0]] = set = [];
            set.Add(option);
        }
        foreach (var (card, set) in candidates)
            if (set.Count == 1) result[card] = set.First();
        return result;
    }

    /// <summary>The card's option spelled as the game shows it, for a value equal to it after case folding; null otherwise.</summary>
    public static string? OptionOf(string name, string value)
    {
        var card = All.FirstOrDefault(x => x.Name == name);
        return card.Options?.FirstOrDefault(o => Norm(o) == Norm(value));
    }

    /// <summary>Whether the value is one of the card's options (exactly, after case folding).</summary>
    public static bool IsOption(string name, string value)
    {
        var card = All.FirstOrDefault(x => x.Name == name);
        return card.Options is not null && card.Options.Any(o => Norm(o) == Norm(value));
    }
}
