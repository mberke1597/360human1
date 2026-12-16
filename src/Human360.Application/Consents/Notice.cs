using System.Security.Cryptography;
using System.Text;

namespace Human360.Application.Consents;

public sealed record ConsentPurposeTextDto(string Key, string Text);

/// <summary>The consent statement and the text of each purpose, versioned like the notice (S2).</summary>
public sealed record ConsentTextDto(string Version, string Hash, string Statement, string RepresentativeStatement, IReadOnlyList<ConsentPurposeTextDto> Purposes);

public sealed record NoticeDto(string Version, string Hash, string Text, bool IsDraft, ConsentTextDto ConsentText);

/// <summary>
/// The versioned information notice (aydınlatma metni). Stored in code so its hash is stable: a consent records the
/// version and SHA-256 of the exact text the elder saw. Changing the text means a NEW version string.
/// DRAFT: not reviewed by a lawyer; the founder must have it reviewed before real users (Phase 2 KVKK exit check).
/// </summary>
public static class Notice
{
    public const string CurrentVersion = "2026-12-taslak-2";

    public const string Text =
        """
        TASLAK — hukuki inceleme bekliyor. Gerçek kullanıcılardan önce bir avukat tarafından gözden geçirilmelidir.

        AYDINLATMA METNİ (6698 sayılı KVKK madde 10)

        1. Veri sorumlusu. 360human uygulamasını geliştiren girişim (iletişim: [İLETİŞİM BİLGİSİ EKLENECEK]).

        2. İşlenen veriler. Adınız, doğum yılınız (isteğe bağlı), bakım veren kişinin telefon numarası; kaydedilen sağlık ölçümleri (nabız, tansiyon, kan şekeri, vücut ısısı), ölçüm zamanı ve ölçümlere eklenen notlar. Sağlık verileri özel nitelikli kişisel veridir.

        3. Amaç. Ölçümlerin bakım veren aile üyeleri tarafından kaydedilmesi, geçmişin görülmesi ve bakımın koordine edilmesi. Uygulama değerleri yalnızca kayıtlı aralıkla karşılaştırır; tıbbi yorum yapmaz, teşhis koymaz ve tıbbi tavsiye vermez.

        4. Saklama yeri ve yurt dışına aktarım. Veriler Amazon Web Services (AWS) Frankfurt (Almanya) bölgesindeki sunucularda saklanır. Bu, yurt dışına aktarım anlamına gelir; aktarım için açık rızanız istenir (KVKK madde 9).

        5. Saklama süresi. Rızanızı geri çekmek yeni ölçüm kaydedilmesini durdurur; daha önce kaydedilmiş veriler kendiliğinden silinmez, silme talebinde bulunulana kadar saklanır. Silme talebi için: [İLETİŞİM BİLGİSİ EKLENECEK]. [SAKLAMA SÜRESİ HUKUKİ İNCELEMEDE KESİNLEŞTİRİLECEK]

        6. Hukuki sebep. Sağlık verilerinin işlenmesi ve yurt dışına aktarılması için açık rızanız (KVKK madde 6 ve 9). Rızanızı istediğiniz zaman geri çekebilirsiniz; geri çekme sonrasında yeni ölçüm kaydedilmez (madde 5).

        7. Haklarınız (KVKK madde 11). Verilerinizin işlenip işlenmediğini öğrenme, bilgi talep etme, düzeltme, silme, işlemeye itiraz etme ve zarar halinde tazminat talep etme haklarına sahipsiniz. Başvuru için: [İLETİŞİM BİLGİSİ EKLENECEK].
        """;

    public static string Hash { get; } = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Text))).ToLowerInvariant();

    public static NoticeDto Current { get; } = new(CurrentVersion, Hash, Text, IsDraft: true, ConsentText.Current);
}

/// <summary>
/// The consent statement and purpose texts shown on the consent screen. Versioned and hashed like <see cref="Notice"/>:
/// a consent echoes the version and hash it was given on; any text change needs a NEW version string.
/// DRAFT: not reviewed by a lawyer.
/// </summary>
public static class ConsentText
{
    public const string CurrentVersion = "2026-12-taslak-rıza-1";

    /// <summary>"{ad}" is replaced by the elder's name on the device.</summary>
    public const string Statement = "Ben, {ad}, aşağıdaki işlemlere açık rızamı veriyorum:";

    public const string RepresentativeStatement = "Ben, {ad} adlı kişinin yasal temsilcisi olarak, aşağıdaki işlemlere kişi adına açık rızamı veriyorum:";

    public const string HealthDataText = "Nabız, tansiyon, kan şekeri ve ateş ölçümlerinin (sağlık verisi) bu uygulamada kaydedilmesi ve işlenmesi.";

    public const string TransferAbroadText = "Bu verilerin yurt dışındaki sunucularda saklanması (yurt dışına aktarım).";

    private static readonly string Canonical =
        $"{CurrentVersion}\n{Statement}\n{RepresentativeStatement}\nhealth-data-processing={HealthDataText}\ntransfer-abroad={TransferAbroadText}";

    public static string Hash { get; } = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical))).ToLowerInvariant();

    public static ConsentTextDto Current { get; } = new(CurrentVersion, Hash, Statement, RepresentativeStatement,
    [
        new ConsentPurposeTextDto("health-data-processing", HealthDataText),
        new ConsentPurposeTextDto("transfer-abroad", TransferAbroadText),
    ]);
}
