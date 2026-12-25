# Bir neçə mağaza və anbar

## Məqsəd

Bir şirkətdə mərkəzi anbar və bir neçə mağaza ilə işləmək: hər yerin qalığını ayrıca aparmaq, məhsulun yerini dəyişmək, hər mağazada satmaq və saymaq.

ErpCore-da mağaza **anbar** kimi açılır. Ayrıca "mağaza" qeydi yoxdur. Məhsullar, qiymət siyahıları, müştərilər və hesablar bütün şirkət üçün ortaqdır.

## İlkin şərtlər

- Yer yaratmaq, məhsul yerdəyişməsi etmək və saymaq üçün: **Administrator** və ya **Anbar** rolu.
- Satmaq üçün: **Administrator**, **Mühasib** və ya **Satış** rolu.
- Ən azı bir mal növlü məhsul ([məhsullar](products.md)).

## 1. Yerləri yaradın

1. **Anbar > Anbarlar** bəndini açıb **Yarat** basın.
2. **Kod** və **Ad** daxil edin, məsələn `MERKEZ` "Mərkəzi anbar", `MAG1` "Nizami küçəsindəki mağaza".
3. **Yadda saxla** basın.
4. Hər mağaza üçün təkrarlayın.

Bağlanan yer silinmir: **Aktiv deyil** xanasını işarələyin.

## 2. Məhsulu mədaxil edin

Məhsulun gəldiyi anbara **Mədaxil** təsdiqləyin ([anbar sənədləri](stock-documents.md)).

## 3. Məhsulu mağazaya göndərin

1. **Anbar > Anbarlar arası yerdəyişmə** bəndini açıb **Yarat** basın.
2. **Haradan (anbar)** və **Haraya (anbar)** seçin.
3. Məhsulları və miqdarları əlavə edin.
4. **Təsdiqlə və bağla** basıb **Bəli** ilə cavab verin.

Yerdəyişmə dərhal baş verir. Mağazadan məhsulu qəbul etməsi barədə ayrıca cavab tələb olunmur. Təsdiqlənmiş yerdəyişmə dəyişdirilmir və ləğv edilmir: məhsulu geri göndərmək üçün əks istiqamətdə yeni yerdəyişmə təsdiqləyin. Yerdəyişmə mühasibat yazılışı yaratmır.

## 4. Hər yerin qalığına baxın

**Administrator və Mühasib:**

1. **Anbar > Anbar qalıqları** bəndini açın.
2. Hesabat hər anbarı onun məhsulları ilə göstərir: **Miqdar**, **Rezervdə**, **Sərbəst** və **Dəyər**.
3. Bir yerə baxmaq üçün **Parametrlər…** basın, **Anbar** seçin və **Yarat** basın ([hesabatlar](reports.md)).

**Satış** və **Anbar** rolları bu hesabatı aça bilmir. Onlarda **Anbar > Anbar qalıqları** bəndi (**Satış** altında da var) mal axtarışını açır: tapılan hər malın hər anbardakı miqdarı görünür, maya dəyəri və qiymət göstərilmir.

## 5. Mağazadan satın

1. **Satış > Satış sənədləri** bəndini açıb **Yarat** basın.
2. **Müştəri** seçin, **Anbar** xanasında isə mağazanı seçin. Yeni qaimədə anbar özü dolmur: onu hər dəfə seçin. Əl ilə yazırsınızsa, adı və ya kodu tam yazın: bir hissəsi yazılanda xana "Seçilməyib" qalır.
3. Məhsulları əlavə edib **Təsdiqlə** basın ([satış sənədləri](sales-documents.md)).

Məhsul qaimədəki anbardan çıxır. Həmin anbarda məhsul çatmırsa, məhsul başqa mağazada olsa belə, təsdiqləmə rədd edilir. Mənfi qalığa icazə verən şirkət istisnadır ([tənzimləmələr](settings.md)).

Ödənişi **Administrator**, **Mühasib** və ya **Satış** rolundakı istifadəçi qeyd edir. Nağd və kart üçün pulu qəbul edən mağazanın **Kassa**sını seçin ([ödəniş qeyd etmək](sales-documents.md#ödəniş-qeyd-etmək)).

Bir mağazanın qaimələrini görmək üçün **Satış sənədləri**ndə **Anbar** filtrindən istifadə edin.

## 6. Hər mağazanı ayrıca sayın

1. **Anbar > İnventarizasiya** bəndini açıb **Yarat** basın.
2. Mağazanı seçin. Sonra dəyişdirilmir.
3. Hər məhsul üçün sətir əlavə edib **Faktiki miqdar** daxil edin.
4. **Təsdiqlə** basın və sualda **Bəli** seçin.

Bir sənəddə bir anbar sayılır. Yalnız sətirlərdəki məhsulların qalığı düzəldilir; qalanları olduğu kimi qalır. Təsdiqlədikdən sonra **Uçot üzrə** miqdar və **Fərq** görünür ([inventarizasiya](stocktaking.md)). Hər fərq jurnala yazılır ([müxabirləşmələr arayışı](posting-reference.md)).

## 7. İşçilərə giriş verin

**Administrator** **Tənzimləmələr > İstifadəçilər və rollar** bəndini açır, e-poçtu yazır, rolu işarələyir və **Dəvət et** basır ([dəvətlər](invitations.md)).

| Nə | Administrator | Mühasib | Satış | Anbar |
|---|---|---|---|---|
| Anbar əlavə etmək və dəyişmək | bəli | xeyr | xeyr | bəli |
| Mədaxil, məxaric, yerdəyişmə | bəli | xeyr | xeyr | bəli |
| İnventarizasiyanı saxlamaq və təsdiqləmək | bəli | xeyr | xeyr | bəli |
| Anbar hərəkətləri, inventarizasiyaların və anbarların siyahısı | bəli | bəli | bəli | bəli |
| Anbar qalıqları hesabatı | bəli | bəli | xeyr | xeyr |
| Anbar ekranlarında məhsulun maya dəyərini görmək | bəli | bəli | xeyr | bəli |
| Satış qaiməsi yaratmaq və təsdiqləmək | bəli | bəli | bəli | xeyr |
| Ödəniş qeyd etmək | bəli | bəli | bəli | xeyr |
| Kredit qaiməsi (qaytarma) | bəli | bəli | bəli | xeyr |

Cədvəl dörd hazır rolu göstərir.

## Hələ nə məhdudlaşdırılmır

Rol bir mağazaya yox, bütün şirkətə aiddir. **Hər satıcı bütün mağazaları görür** və qaimədə istənilən anbarı seçə bilər. **Anbar** rolundakı istifadəçi istənilən yerdə məhsul yerdəyişməsi edə və saya bilər.

Sonraya planlaşdırılıb, tətbiqdə hələ yoxdur: istifadəçini öz mağazası ilə məhdudlaşdırmaq və mağazalar üzrə satış hesabatı.

## Əlaqəli səhifələr

- [stocktaking.md](stocktaking.md), [stock-documents.md](stock-documents.md), [sales-documents.md](sales-documents.md), [reports.md](reports.md)
