# Seriya üzrə uçot

## Məqsəd

Bir məhsulun qalığını hər seriya (partiya, çalar) üzrə ayrıca saxlamaq: sənəddə seriyanı seçmək və ya yazmaq və hər seriyada nə qədər mal olduğunu görmək. Qiymət məhsul üzrə bir olaraq qalır.

## İlkin şərtlər

- Şirkət üzrə seçim yandırılıb (aşağıda). Onu dəyişmək üçün `inventory.settings.manage` lazımdır (Administrator).
- Məhsul mal növlüdür və **Seriya üzrə uçot** qeydi var. Qeydi qoymaq, seriya əlavə etmək və dəyişmək üçün `catalog.write` lazımdır.
- Seriyalar üzrə miqdarlar `inventory.read` icazəsi olan üzvə görünür.

## Şirkət üzrə yandırmaq

1. **Tənzimləmələr**-i açın, **Anbar tənzimləmələri** tabına keçin.
2. **Seriyalar** altında **Məhsullarda seriya uçotu** seçimini işarələyin və **Yadda saxla** basın.

Hər hansı seriya anbarda və ya yoldadırsa, yaxud tamamlanmamış sifarişdə seriyalı mal hələ satılmayıbsa, seçim söndürülmür. Mesajda neçə məhsulun və ya hansı sifarişlərin mane olduğu yazılır.

## Məhsulu işarələmək

1. Məhsulun kartını açın və **Seriya üzrə uçot** qeydini işarələyin. Qeyd dərhal, ayrıca yadda saxlanılır. Kartdakı başqa dəyişiklikləri əvvəlcə yadda saxlayın.
2. Əvvəldən olan qalığın seriyası yoxdur. Kartda "Seriyasız qalıq" və miqdarı yazılır: onu [inventarizasiyada](#seriyalar-üzrə-sayım) seriyalar üzrə sayın. Şirkətdə «Yeni»-dən başqa mal vəziyyətləri işlədildiyi müddətdə bu miqdara yalnız «Yeni» vəziyyətindəki mal daxildir.
3. Çoxlu yeni məhsul üçün [məhsul faylında](products.md#məhsulları-fayldan-yükləmək) **Seriya üzrə uçot** sütununu doldurun. Artıq mövcud olan məhsullar öz kartlarında işarələnir.

Məhsulun seriyaları anbarda və ya tamamlanmamış sifarişlərdə olduqca qeyd götürülmür. Mesajda onlar göstərilir. `sales.read` icazəsi olmayan üzv yalnız sifarişlərin sayını görür.

## Kartdakı seriya siyahısı

Kartın sahələrinin altında **Seriyalar** bölməsi məhsulun bütün seriyalarını qalığı və vəziyyəti ilə göstərir.

- **Seriya əlavə et** yeni ad əlavə edir (1-100 simvol). Böyük və kiçik hərf eyni ad sayılır.
- **Adını dəyiş** adı dəyişir. Silmək yoxdur.
- **Söndür** seriyaya mal qəbulunu dayandırır. Seriyada qalıq varsa, rədd edilir. **Aktiv et** onu geri qaytarır.
- Bəzi anbarlarla məhdudlaşdırılmış üzv yalnız həmin anbarların miqdarını görür.
- Şirkət malı həm də vəziyyətlər üzrə ayırırsa, burada yalnız «Yeni» vəziyyətindəki mal sayılır.

## Sənədlərdə

Seriya üzrə uçotda olan məhsulun sətrində məhsulun altında **Seriya** xanası var. Seriyasız sətir təsdiqlənmir.

| Sənəd | Xana nə qəbul edir |
|---|---|
| Mədaxil, ilkin qalıq | Siyahıdan seriya və ya xanaya yazılan yeni ad |
| Məxaric, anbarlar arası yerdəyişmə | Mənbə anbarda qalığı olan seriya |
| Sifariş, satış qaiməsi | Sənədin anbarında qalığı olan seriya |
| İnventarizasiya | Seriya, yeni ad və ya **Seriyasız** |
| Kredit qaiməsi (qaytarma) | Heç nə: seriya qaimə sətrindəki seriyadır |

Bir seriya bir sətirdə yazılır. Bir məhsulun iki seriyası üçün iki sətir əlavə edin. Söndürülmüş, amma qalığı olan seriyanı yenə satmaq və çıxarmaq olar.

Siyahıda xanaya yazılan hərflər axtarılır; boşluq və tire nəzərə alınmır. Yazdıqdan sonra siyahıda bir seriya qalırsa, Enter və ya Tab onu seçir. Başqa sətirdə seçilmiş seriyanın altında həmin sətrin nömrəsi yazılır. Sətrin miqdarından az qalığı olan seriya solğun görünür, amma onu da seçmək olar. Seçilmiş seriyanın qalığı xananın altında qalır.

Təsdiqlənmiş sənədlərdə seriyanın adı görünür. Jurnal yazılışının sətirlərində seriya yazılmır. İki addımla göndərilən yerdəyişmədə seriya qəbul, qaytarma və silinmə zamanı, həmçinin çap vərəqində göstərilir. Qaimənin PDF-ində seriya məhsulun adının altında çap olunur.

## Seriyalar üzrə anbar hesabatı

**Hesabatlar > Anbar qalıqları** hər anbarda məhsulun hər seriyasını göstərə bilir: [hesabatlar](reports.md), **Seriya və vəziyyətlər**.

## Seriyalar üzrə sayım

Seriya üzrə uçotda olan məhsulun inventarizasiya sətrində seriya və onun sayılan miqdarı yazılır. Məhsulun seriyasız qalığı olduqca xana **Seriyasız** seçimini də təklif edir. Bu qalıq yalnız azaldıla bilər: onu seriyalara keçirmək üçün **Seriyasız** sətrində az miqdar yazın və hər seriya üçün miqdarı ilə ayrıca sətir əlavə edin.

## Fayldan ilkin qalıq

Seçim yandırılıbsa, şablonda seriya üçün bir sütun da var (**Seriya**). Seriya üzrə uçotda olan məhsullar üçün onu doldurun, başqaları üçün boş saxlayın. Hər məhsul hər anbar və hər seriya üçün bir dəfə yazılır.

## Tez-tez rast gəlinən səhvlər

| Mesaj | Nə etməli |
|---|---|
| "Seriya seçin" | Sətirdəki məhsul seriya üzrə uçotdadır. Seriyanı seçin və ya yazın. |
| "«…» seriyası söndürülüb, ona mal qəbul edilmir. Məhsulun kartında aktiv edin." | Seriyanı aktiv edin və ya başqasını seçin. |
| "Seriyasız qalıq yalnız azaldıla bilər. Artıq mal üçün seriya seçin." | Artıq malı seriyalı sətirdə yazın. |
| "Bu seriya artıq …-ci sətirdə var." | Bütün miqdarı həmin sətrə yazın. |

## Dil qeydi

Sitat gətirilən yazılar Azərbaycan dilindəki ekrandandır.

## Əlaqəli səhifələr

- [products.md](products.md), [stock-documents.md](stock-documents.md), [sales-documents.md](sales-documents.md), [opening-stock.md](opening-stock.md), [settings.md](settings.md), [goods-on-the-way.md](goods-on-the-way.md)
