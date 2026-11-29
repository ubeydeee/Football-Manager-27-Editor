namespace Fm27Editor.Core.Training;

/// <summary>
/// Team instruction numbers the game uses in its quick-change events (the ‹ › arrows on an instruction card). Recorded on Game
/// Pass 27.1.1, 30-11-2026, by stepping every card once in the order the Team Instructions screen shows them. The option order
/// on each card, needed to set a value, is not recorded yet.
/// </summary>
public static class TacticInstructions
{
    public static readonly IReadOnlyList<(string Phase, string Name, int Id)> All =
    [
        ("Topa Sahipken", "Pas Anlayışı", 1), ("Topa Sahipken", "Tempo", 21), ("Topa Sahipken", "Hücum Genişliği", 4),
        ("Topa Sahipken", "Hücum Geçişi", 3), ("Topa Sahipken", "Maç İçindeki Serbestlik", 5), ("Topa Sahipken", "Zaman Geçirme", 7),
        ("Topa Sahipken", "Duran Top Kazanmaya Çalış", 6), ("Topa Sahipken", "Sabır", 18), ("Topa Sahipken", "Uzaktan Şutlar", 27),
        ("Topa Sahipken", "Orta Açış Şekli", 26), ("Topa Sahipken", "Dripling", 19), ("Topa Sahipken", "Destek Koşuları", 28),
        ("Topa Sahipken", "Oynanacak Bölge", 30), ("Topa Sahipken", "Pas Karşılama", 20), ("Topa Sahipken", "Oyun Kurulumu Stratejisi", 24),
        ("Topa Sahipken", "Aut Atışları", 29), ("Topa Sahipken", "Kalecinin Topu Oyuna Sokması (Hız)", 17),
        ("Topa Sahipken", "Kalecinin Topu Oyuna Sokması", 16),
        ("Top Rakipteyken", "Baskı Hattı", 8), ("Top Rakipteyken", "Savunma Hattı", 9), ("Top Rakipteyken", "Savunma Hattı Hareketliliği", 15),
        ("Top Rakipteyken", "Pres Şiddeti", 10), ("Top Rakipteyken", "Savunma Geçişi", 11), ("Top Rakipteyken", "Topa Müdahale Ederken", 12),
        ("Top Rakipteyken", "Kaleci Top Dağıtımı - Kısa", 23), ("Top Rakipteyken", "Pres Odağı", 25), ("Top Rakipteyken", "Rakibe Orta Fırsatı", 22),
    ];

    public static int? IdOf(string name) => All.FirstOrDefault(i => i.Name == name) is { Id: > 0 } found ? found.Id : null;
}
