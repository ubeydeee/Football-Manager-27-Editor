namespace Fm27Editor.App;

/// <summary>
/// Turkish texts for the club screen ("Kulübüm") and the shared controls around it. Anything not listed stays English.
/// </summary>
public static partial class Loc
{
    static readonly Dictionary<string, string> TurkishTable = new(StringComparer.Ordinal)
    {
        // Sections and cards
        ["Information"] = "Bilgiler", ["Squads"] = "Kadrolar", ["Youth Intake"] = "Altyapı Alımı", ["Finances"] = "Finans",
        ["Supporters"] = "Taraftarlar", ["Tactical Understanding"] = "Taktiksel Anlayış", ["Club Vision"] = "Kulüp Vizyonu",
        ["Affiliations"] = "Bağlı Kulüpler", ["Regional Divisions"] = "Bölgesel Ligler", ["Sponsors and Other"] = "Sponsorlar ve Diğer",
        ["Debt and Loans"] = "Borçlar ve Krediler", ["Kits and Colours"] = "Formalar ve Renkler", ["Transfer Center"] = "Transfer Merkezi",
        ["Relationships"] = "İlişkiler", ["Staff"] = "Personel", ["Overview"] = "Genel Bakış", ["Facilities"] = "Tesisler",
        ["Profile"] = "Profil", ["Distribution"] = "Dağılım", ["Board"] = "Yönetim", ["Total"] = "Toplam",
        ["Additional Staff (Experimental)"] = "Ek Personel Kontenjanı (Deneysel)", ["Force Board Request"] = "Yönetime Talebi Kabul Ettir",
        ["Swap Clubs"] = "Kulüp Takası", ["Main Team"] = "A Takım", ["Coaches"] = "Antrenörler", ["Physios"] = "Fizyoterapistler",
        ["Sports Scientists"] = "Spor Bilimciler", ["Performance Analysts"] = "Performans Analistleri", ["Scouts"] = "Gözlemciler",
        ["Recruitment Analysts"] = "Transfer Analistleri", ["First team"] = "A Takım", ["Reserves"] = "Rezervler",
        ["U18"] = "U18", ["U21"] = "U21",

        // Overview, facilities, finances
        ["Year Founded"] = "Kuruluş Yılı", ["Status"] = "Statü", ["Reputation"] = "İtibar", ["Chairman Status"] = "Başkanın Konumu",
        ["Morale"] = "Moral", ["Average Attendance"] = "Ortalama Seyirci", ["Minimum Attendance"] = "En Az Seyirci",
        ["Maximum Attendance"] = "En Çok Seyirci", ["Season Ticket Holders"] = "Kombine Sahibi", ["Social Media Followers"] = "Sosyal Medya Takipçisi",
        ["Background Colour"] = "Arka Plan Rengi", ["Foreground Colour"] = "Ön Plan Rengi", ["Ownership Type"] = "Sahiplik Türü",
        ["Chairperson Title"] = "Başkan Unvanı", ["Training"] = "Antrenman Tesisi", ["Youth Coaching"] = "Altyapı Antrenörlüğü",
        ["Youth Facilities"] = "Altyapı Tesisi", ["Youth Recruitment"] = "Altyapı Oyuncu Alımı", ["Youth Importance"] = "Altyapının Önemi",
        ["Corporate Facilities"] = "Kurumsal Tesisler", ["Balance"] = "Bakiye", ["Transfer Budget (Season)"] = "Transfer Bütçesi (Sezon)",
        ["Transfer Budget Remaining"] = "Kalan Transfer Bütçesi", ["% of Transfer Revenue Made Available"] = "Transfer Gelirinden Kullandırılan %",
        ["Wage Budget"] = "Maaş Bütçesi", ["Wage Used"] = "Kullanılan Maaş", ["Max Wage"] = "En Yüksek Maaş",
        ["Rich Benefactor"] = "Zengin Hami", ["Transfer Embargo"] = "Transfer Yasağı", ["Stadium Rental Per Year"] = "Yıllık Stadyum Kirası",
        ["Average Match Ticket Price"] = "Ortalama Bilet Fiyatı", ["Clear all debts"] = "Bütün borçları sil",
        ["All debts cleared. Continue in FM to see updates."] = "Bütün borçlar silindi. Görmek için oyunda Devam'a bas.",
        ["Original Debt"] = "İlk Borç", ["Monthly Repayment"] = "Aylık Ödeme", ["Monthly Interest Repayment"] = "Aylık Faiz Ödemesi",
        ["Interest-only payment"] = "Sadece faiz ödemesi", ["Income Type"] = "Gelir Türü", ["Renew Income"] = "Geliri Yenile",
        ["Annual Fee"] = "Yıllık Ücret", ["Fixed Value"] = "Sabit Değer", ["Total Value"] = "Toplam Değer", ["Add sponsor"] = "Sponsor ekle",
        ["Sponsor added. Continue in FM to see updates."] = "Sponsor eklendi. Görmek için oyunda Devam'a bas.",
        ["Sponsor removed. Continue in FM to see updates."] = "Sponsor silindi. Görmek için oyunda Devam'a bas.",

        // Supporters
        ["Loyalty"] = "Bağlılık", ["Passion"] = "Tutku", ["Patience"] = "Sabır", ["Affluence"] = "Varlık", ["Temperament"] = "Mizaç",
        ["Expectations"] = "Beklentiler", ["Core"] = "Çekirdek", ["Family"] = "Aile", ["Casual"] = "Ara sıra", ["Corporate"] = "Kurumsal",
        ["Fair Weather"] = "İyi gün dostu", ["Hardcore"] = "Fanatik",
        ["Supporter groups must add up to 100% (currently {0}%)."] = "Taraftar grupları toplamı %100 olmalı (şu an %{0}).",

        // Tactical understanding and vision
        ["Passing Style"] = "Pas Stili", ["Build Up"] = "Oyun Kurma", ["Chance Creation"] = "Pozisyon Üretme",
        ["Line of Engagement"] = "Baskı Hattı", ["Pressing Intensity"] = "Pres Şiddeti", ["Pressing Trap"] = "Pres Tuzağı",
        ["This team's tactics are not available"] = "Bu takımın taktikleri okunamıyor",
        ["Tactical familiarity must be a whole number from 0 to 100"] = "Taktik alışkanlığı 0 ile 100 arasında tam sayı olmalı",
        ["Tactical understanding: {0} value(s) changed. Continue in FM to see updates."] = "Taktiksel anlayış: {0} değer değişti. Görmek için oyunda Devam'a bas.",
        ["Team cohesion maxed for {0} player(s). Continue in FM to see updates."] = "{0} oyuncunun takım uyumu en üste çıkarıldı. Görmek için oyunda Devam'a bas.",
        ["Team cohesion maxed for {0} player(s); {1} could not be changed."] = "{0} oyuncunun takım uyumu en üste çıkarıldı; {1} değiştirilemedi.",
        ["Add Club Vision Objective"] = "Kulüp Vizyonu Hedefi Ekle", ["Add objective"] = "Hedef ekle", ["Create objective"] = "Hedef oluştur",
        ["Objective"] = "Hedef", ["Importance"] = "Önem", ["Objective added. Continue in FM to see updates."] = "Hedef eklendi. Görmek için oyunda Devam'a bas.",
        ["Saved club vision. Continue in FM to see updates."] = "Kulüp vizyonu kaydedildi. Görmek için oyunda Devam'a bas.",
        ["Importance must be 0-10"] = "Önem 0-10 arasında olmalı", ["Importance must be a whole number."] = "Önem tam sayı olmalı.",
        ["Target must be a whole number."] = "Hedef tam sayı olmalı.",

        // Affiliations, relationships, transfer center
        ["% Chance Of Friendly"] = "Hazırlık Maçı Olasılığı %", ["% Loan Wage Paid By Parent"] = "Ana Kulübün Ödediği Kiralık Maaşı %",
        ["Play Friendlies"] = "Hazırlık Maçı Oynar", ["Players Go On Loan"] = "Oyuncular Kiralık Gider", ["First Option To Buy"] = "Öncelikli Satın Alma Hakkı",
        ["Scouting Knowledge Shared"] = "Gözlem Bilgisi Paylaşılır", ["Start Date"] = "Başlangıç", ["End Date"] = "Bitiş", ["Start"] = "Başlangıç", ["End"] = "Bitiş",
        ["Saved affiliation changes. Continue in FM to see updates."] = "Bağlı kulüp değişiklikleri kaydedildi. Görmek için oyunda Devam'a bas.",
        ["Rival"] = "Rakip", ["Likes Person"] = "Sevdiği Kişi", ["Dislikes Person"] = "Sevmediği Kişi", ["Reason"] = "Neden",
        ["Relationships: enter a value 1–100"] = "İlişkiler: 1–100 arası bir değer gir",
        ["Saved relationships. Continue in FM to see updates."] = "İlişkiler kaydedildi. Görmek için oyunda Devam'a bas.",
        ["Choose rival club"] = "Rakip kulüp seç", ["Choose club"] = "Kulüp seç", ["Choose club…"] = "Kulüp seç…", ["Pick another club"] = "Başka kulüp seç",
        ["Enter a transfer fee between 0 and 1,000,000,000"] = "0 ile 1.000.000.000 arasında bir bonservis gir",

        // Youth intake and projects
        ["No youth candidates.{0}"] = "Altyapı adayı yok.{0}", ["Youth intake is not available for this game build."] = "Bu oyun sürümünde altyapı alımı okunamıyor.",
        ["Fix invalid youth intake values before saving"] = "Kaydetmeden önce hatalı altyapı değerlerini düzelt",
        ["Loading club projects…"] = "Kulüp projeleri okunuyor…", ["No club projects"] = "Kulüp projesi yok",
        ["Project completion dates moved to today. Continue in FM to see updates."] = "Proje bitiş tarihleri bugüne çekildi. Görmek için oyunda Devam'a bas.",
        ["Due today"] = "Bugün bitiyor", ["Due {0}"] = "Bitiş {0}", ["Announced · Due {0}"] = "Duyuruldu · Bitiş {0}",
        ["Planning · Expires {0}"] = "Planlama · Bitiş {0}", ["Planning · Expiry date unknown"] = "Planlama · Bitiş tarihi bilinmiyor",
        ["Planning · Review by {0}"] = "Planlama · {0} tarihine kadar değerlendirme",

        // Kits
        ["Item Style"] = "Parça Stili", ["Item Style must be 1 to {0}"] = "Parça stili 1 ile {0} arasında olmalı",
        ["Allow Custom Logo"] = "Özel Logoya İzin Ver", ["Allow Licensed Kits"] = "Lisanslı Formalara İzin Ver",
        ["Colour must be #AARRGGBB"] = "Renk #AARRGGBB biçiminde olmalı", ["Kit item changed since editing began"] = "Forma parçası düzenleme sırasında oyunda değişti",

        // Squads
        ["Player"] = "Oyuncu", ["Fitness"] = "Kondisyon", ["Injured"] = "Sakat", ["Inj"] = "Sak", ["Ban"] = "Ceza", ["Frz"] = "Dnd", ["Unh"] = "Mutsuz",
        ["Frozen"] = "Dondurulmuş", ["Heal all"] = "Hepsini iyileştir", ["Lift bans"] = "Cezaları kaldır", ["Remove unhappiness"] = "Mutsuzluğu kaldır",
        ["Max attributes"] = "Özellikleri en üste çıkar", ["Freeze squad"] = "Kadroyu dondur", ["Unfreeze squad"] = "Kadroyu çöz",
        ["Frozen {0} player(s) in squad"] = "Kadroda {0} oyuncu donduruldu", ["Unfrozen {0} player(s) in squad"] = "Kadroda {0} oyuncu çözüldü",
        ["Prevent retirement"] = "Emekliliği engelle", ["Nothing to change: already set to keep playing"] = "Değişecek bir şey yok: zaten oynamaya devam edecek",
        ["{0} match ban"] = "{0} maç ceza", ["No teams available for this club."] = "Bu kulübün takımı okunamadı.", ["Team {0}"] = "Takım {0}",
        ["Squad average"] = "Kadro ortalaması", ["Current Ability"] = "Mevcut Yetenek", ["Potential Ability"] = "Potansiyel Yetenek",
        ["Position / Role"] = "Mevki / Rol", ["Age"] = "Yaş", ["Height"] = "Boy", ["Nation"] = "Ülke", ["Value"] = "Değer", ["Job"] = "Görev",
        ["Preset: {0}"] = "Hazır ayar: {0}", ["Undo preset"] = "Hazır ayarı geri al", ["{0} players"] = "{0} oyuncu",
        ["Players must have unique positive IDs"] = "Oyuncuların ID'leri benzersiz ve pozitif olmalı",

        // Board request and swap
        ["The board accepts every board request and Club Vision change you submit while this is turned on."] = "Bu açıkken yönetim, gönderdiğin her talebi ve kulüp vizyonu değişikliğini kabul eder.",
        ["Turn on"] = "Aç", ["Off"] = "Kapalı", ["On"] = "Açık", ["Swap {0} and {1}?"] = "{0} ile {1} takas edilsin mi?",
        ["Swapped {0} and {1}. Continue in FM to see updates."] = "{0} ile {1} takas edildi. Görmek için oyunda Devam'a bas.",
        ["Cannot swap clubs"] = "Kulüpler takas edilemiyor",

        // Extra staff
        ["Extra staff allowances are available only for human-managed clubs."] = "Ek personel kontenjanı sadece insan menajerli kulüplerde var.",
        ["Extra staff slots added on top of the club's base allowance. Values outside the allowed range are clamped."] = "Kulübün temel kontenjanına eklenen ek yerler. İzin verilen aralık dışındaki değerler sınıra çekilir.",
        ["Enter valid extra staff allowance numbers within their range."] = "Ek personel kontenjanına aralığında geçerli sayılar gir.",

        // Shared controls and messages
        ["Save changes"] = "Değişiklikleri kaydet", ["Saved. Continue in FM to see updates."] = "Kaydedildi. Görmek için oyunda Devam'a bas.",
        ["Undo"] = "Geri al", ["Refresh"] = "Yenile", ["Remove"] = "Sil", ["Remove selected"] = "Seçileni sil", ["Apply"] = "Uygula",
        ["Cancel"] = "Vazgeç", ["Close"] = "Kapat", ["Continue"] = "Devam", ["Restore"] = "Geri yükle", ["Search"] = "Ara", ["Name"] = "Ad",
        ["NAME"] = "AD", ["Type"] = "Tür", ["Field"] = "Alan", ["Period"] = "Dönem", ["Source"] = "Kaynak", ["Team"] = "Takım", ["None"] = "Yok",
        ["Unknown"] = "Bilinmiyor", ["Unknown ({0})"] = "Bilinmiyor ({0})", ["All"] = "Tümü", ["Men"] = "Erkek", ["Women"] = "Kadın", ["Min"] = "En az", ["Max"] = "En çok",
        ["Before"] = "Önce", ["After"] = "Sonra", ["Current"] = "Şimdiki", ["Checking…"] = "Kontrol ediliyor…",
        ["Removed. Continue in FM to see updates."] = "Silindi. Görmek için oyunda Devam'a bas.",
        ["Row added. Continue in FM to see updates."] = "Satır eklendi. Görmek için oyunda Devam'a bas.",
        ["Fix invalid values before saving"] = "Kaydetmeden önce hatalı değerleri düzelt", ["Value is outside the allowed range"] = "Değer izin verilen aralığın dışında",
        ["Enter a whole number."] = "Tam sayı gir.", ["Invalid calendar date"] = "Geçersiz tarih", ["Dates must be in {0} format."] = "Tarihler {0} biçiminde olmalı.",
        ["Enter dates as {0}."] = "Tarihleri {0} biçiminde gir.", ["Expected {0}..{1}"] = "{0}..{1} arası olmalı",
        ["Some changes may have been saved. {0}"] = "Bazı değişiklikler kaydedilmiş olabilir. {0}", ["{0} saved. {1}"] = "{0} kaydedildi. {1}",
        ["{0} unsaved change(s)"] = "{0} kaydedilmemiş değişiklik", ["{0} invalid value(s)"] = "{0} hatalı değer",
        ["{0:N0} changes"] = "{0:N0} değişiklik", ["{0:N0} changes applied"] = "{0:N0} değişiklik uygulandı",
        ["Club data changed in game; reloaded"] = "Kulüp verisi oyunda değişti; yeniden okundu", ["Club no longer available; reloading"] = "Kulüp artık yok; yeniden okunuyor",
        ["Club unavailable"] = "Kulüp okunamadı", ["Load game first"] = "Önce Load Game yap", ["Game date is unavailable"] = "Oyun tarihi okunamadı",
        ["Settings"] = "Ayarlar", ["Load Game"] = "Load Game",
    };

    static readonly Dictionary<string, string> TurkishTableCi = BuildTurkishCi();

    static Dictionary<string, string> BuildTurkishCi()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in TurkishTable) map.TryAdd(k, v);
        return map;
    }
}
