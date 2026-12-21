# Məhsullar: mal və xidmətlər

## Məqsəd

Məhsul və xidmət qeydlərini yaratmaq və redaktə etmək: kod, artikul, qrup, ad, növ, ölçü vahidi və ƏDV dərəcəsi. Şəkillər "Az Demo Trading MMC" (AZN) şirkətində, `owner@az-demo.example.com` (Admin) sessiyası ilə çəkilib; məlumatlar uydurmadır.

**Dil qeydi:** forma, sahə adları və saxlamadan imtina mesajlarının çoxu **EN / AZ** seçiminə uyğun dəyişir. Bu səhifə Azərbaycan dilindəki ekranı təsvir edir. Tərcüməsi olmayan serverin mesajları ingiliscədir. Şəkillər köhnədir.

## İlkin şərtlər

- İcazələr: oxumaq üçün `catalog.read`, yaratmaq/redaktə üçün `catalog.write`. Admin, Accountant və Warehouse rollarında hər ikisi var (`StarterRoles.cs:28-81`); **Sales rolunda yalnız `catalog.read` var** — yazmaq rədd edilir (aşağıdakı şəkil).
- ƏDV dərəcəsi şirkətin ölkəsinin qanuni dərəcələrindən biri olmalı və şirkət tərəfindən bağlanmamış olmalıdır (Admin bunu **Tənzimləmələr > Şirkət** ekranının **Vergi** tabında edə bilər, [settings.md](settings.md); bağlanmış dərəcəli məhsul `catalog.vat_rate_disabled` ilə rədd edilir). AZ üçün: `18`, `0`, `zw` (ƏDV-dən azad), `np` (ƏDV-yə cəlb olunmayan). PL üçün: `23`, `8`, `5`, `0`, `zw`, `np`. Dərəcələr kodda sabit cədvəldir — şirkət özü dərəcə əlavə edə bilmir.

## Addımlar

1. **Satış > Məhsullar** bəndini açın (Alış və Anbar bölmələrində də var). Məhsul kataloqu düymələr sırası ilə açılır. Bu səhifədəki şəkillər əvvəlki quruluşu göstərir (köhnə sol panel və "New" düyməsi):

   ![](../img/products/01-list.png)

2. **Yarat** (Ins) düyməsini basın. Kartın başlığı "Yeni Məhsul"-dur. Sahələr: **Kod**, **Artikul** (məcburi deyil: təchizatçının nömrəsi, ən çox 64 simvol, təkrarlana bilər; siyahıda axtarışla tapılır; aşağıdakı şəkil bu sahədən əvvəlkidir), **Ad**, **Qrup** (şirkətdə qrup yaradıldıqdan sonra), **Növ** (Mal / Xidmət), **Vahid** (Ədəd, Kiloqram, Qram, Litr, Metr, Kvadrat metr, Saat, Gün, Dəst, Kilometr), **ƏDV dərəcəsi**, **Aktiv**. Kart onları bölmə başlığı olmadan, sütunlarla göstərir. Nümunə: kod `MHS-001`, ad `Çay dəsti`, növ Mal, vahid Ədəd, ƏDV dərəcəsi `18`, Aktiv işarələnmiş:

   ![](../img/products/02-form.png)

3. **Səhv ƏDV yoxlaması.** AZ şirkətində `19` yazıb "Yadda saxla" bassanız, sahənin yanında xəta görünür: "ƏDV dərəcəsi yararsızdır." (19% Almaniyanın dərəcəsidir; şəkil köhnədir və serverin ingiliscə mesajını göstərir):

   ![](../img/products/03-validation-error.png)

4. **Dərəcəni `18` edib "Yadda saxla və bağla" basın.** Məhsul siyahıya düşür (təkcə **Yadda saxla** saxlayır və kartda qalır):

   ![](../img/products/04-saved.png)

5. **Redaktə.** Seçmək üçün sətrə klikləyin; məhsul kartını açmaq üçün iki dəfə basın və ya Enter; dəyişib yadda saxlayın.
6. **Kopyala və Silinməyə işarələ.** **Kopyala** seçilmiş məhsuldan doldurulmuş, kodu boş yeni forma açır. **Silinməyə işarələ** seçilmiş məhsula "Silinməyə işarəli" etiketi qoyur və üstündən xətt çəkir. **Silinmə işarəsini götür** işarəni ləğv edir. Heç nə silinmir və işarə **Aktiv** xanasını dəyişmir. **Silinməyə işarəli qeydləri göstər** xanası belə məhsulları gizlədir və ya göstərir. Məhsulu işarəsiz istifadədən çıxarmaq üçün formada **Aktiv**-i söndürün.

## Məhsul kartı

Kartda əvvəlcə ad və kodlar, sonra növ, vahid, ƏDV dərəcəsi və **Aktiv**, sonra qrup və şirkətin öz sahələri görünür. Adın yanındakı **Dəyişikliklər yadda saxlanılmayıb** yeni və ya dəyişdirilmiş qeydi bildirir. Düymələr:

- **Yadda saxla və bağla** (Ctrl+Enter): saxlayır və siyahıya qayıdır.
- **Yadda saxla** (Ctrl+S): saxlayır və kartda qalır.
- **Kopyala** (F9, saxlanmış məhsulda): bu məhsuldan doldurulmuş, kodu boş yeni kart.
- **Bağla** (Esc): siyahıya qayıdır; nəsə yazılıbsa, əvvəlcə soruşur.

**Qiymətlər** hər qiymət siyahısı üzrə bu gün qüvvədə olan qiyməti (ƏDV-siz), valyutasını və başlanma tarixini göstərir. **Qiymət əlavə et** (Ins) qiymət siyahısını, qiyməti (ən çox 4 onluq rəqəm) və qüvvəyə minmə tarixini soruşur. Bunun üçün məhsul saxlanmış olmalı və ən azı bir qiymət siyahısı olmalıdır.

## Məhsul qrupları

Siyahının yanındakı **Qruplar** panelində şirkətin qrup ağacı görünür (ən çox 5 səviyyə). **Hamısı** bütün məhsulları, qrupsuzları da göstərir; qrupu basanda onun və alt qruplarının məhsulları görünür. Axtarış seçilmiş qrupun daxilində işləyir, **CSV** və **XLSX** də süzülmüş siyahını yükləyir. Bu fayllarda **Qrup** sütununda qrupun adı yazılır; qrupsuz məhsulda bu xana boş qalır. Ağacda yuxarı və aşağı ox düymələri ilə hərəkət etmək olar.

Panelin yuxarısındakı düymələr işarə şəklindədir; adını görmək üçün üzərinə gətirin.

- **+ Qrup** seçilmiş qrupun altında, **Hamısı** seçilibsə ən yuxarı səviyyədə qrup yaradır. Adı yazıb **Yadda saxla** basın.
- **Adını dəyiş** seçilmiş qrupun adını dəyişir.
- **Köçür** seçilmiş qrupu başqa qrupun altına və ya **Ən yuxarı səviyyə**-yə köçürür. Alt qrupları və məhsulları da onunla birlikdə köçür.
- **Sil** boş qrupu silir. İçində alt qrup və ya məhsul olan qrup silinmir.

Bu düymələr üçün `catalog.write` icazəsi lazımdır.

Məhsulu qrupa daxil etmək üçün onu açın, **Qrup** seçin və **Yadda saxla** basın; **Qrupsuz** seçimi onu qrupdan çıxarır. Yeni məhsul baxdığınız qrupda yaradılır.

Sənəddə məhsul seçiləndə sahənin yanındakı düymə ilə açılan seçim pəncərəsində də eyni ağac görünür: qrupu basın, sonra onun daxilində axtarın.

## Siyahının düymələri

Siyahının üstündə **Yarat** (Ins), **Kopyala** (F9), **Aç** (F2) və **Silinməyə işarələ** (Del) var. Son üçü üçün sətir seçilməlidir; seçilmiş sətrin adı yanında yazılır ("Seçilib: …"). İşarələməzdən əvvəl təsdiq soruşulur, işarəni götürəndə soruşulmur.

## Siyahıda axtarış

Siyahının üstündəki **Axtarış** qutusuna yazın. Siyahı yazdıqca serverdə süzülür, ona görə bütün səhifələrdə axtarılır. **Axtarış sahəsi**-ndə **Bütün sahələr** və ya bir mətn sahəsi seçilir. `i`, `ı`, `I` və `İ` eyni hərf sayılır. **CSV** və **XLSX** süzülmüş siyahını yükləyir. Uyğun qeyd yoxdursa, "Heç nə tapılmadı." yazılır.

## Siyahını yükləmək

Filtrin yanındakı **CSV** və **XLSX** siyahını cari sıralama ilə yükləyir. Silinməyə işarəli qeydlər fayla yalnız **Silinməyə işarəli qeydləri göstər** xanası seçiləndə düşür. Siyahının oxuma icazəsi və `reporting.export` lazımdır (ilkin rollardan Admin və Accountant).

## Gözlənilən nəticə

- Məhsul siyahıda görünür; kodu unikal olmalıdır.
- ƏDV dərəcəsi və ölçü vahidi yoxlanılır: səhv dəyər saxlanılmır, xəta sahənin yanında göstərilir.
- Aktiv olmayan və ya silinməyə işarəli məhsul yeni satış sifarişinə və qaiməyə əlavə edilə bilməz. Yeni məhsul həmişə aktiv yaradılır.

## Tez-tez rast gəlinən xətalar

| Kod | Ekrandakı mesaj | Səbəb və həll |
|---|---|---|
| `catalog.vat_rate_invalid` (400) | "ƏDV dərəcəsi yararsızdır." | Dərəcə ölkənin cədvəlində yoxdur. AZ: 18, 0, zw, np. |
| `catalog.vat_rate_disabled` | "Şirkət bu ƏDV dərəcəsini tətbiq etmir; başqasını seçin və ya onu aktivləşdirin." | Dərəcə **Tənzimləmələr > Şirkət**, **Vergi** tabında bağlanıb. |
| `catalog.unit_invalid` (400) | "Ölçü vahidi yararsızdır." | Vahid siyahıdan seçilməyib. |
| `catalog.code_taken` (409) | "Bu kod artıq başqa məhsulda var." | Başqa kod seçin. |
| `catalog.group_not_empty` (409) | "Qrup boş deyil: əvvəlcə alt qruplarını və mallarını köçürün." | Məhsulları və alt qrupları başqa yerə köçürün, sonra silin. |
| `catalog.group_cycle` (422) | "Qrupu özünün və ya alt qrupunun içinə köçürmək olmaz." | Başqa yer seçin. |
| `catalog.group_too_deep` (422) | "Qruplar ən çox 5 səviyyə ola bilər." | Qrupu daha yuxarı səviyyəyə qoyun. |
| `catalog.group_stale` (409) | "Qrup yükləndikdən sonra dəyişib; yenidən cəhd edin." | Qrupu başqası dəyişib; əməliyyatı təkrarlayın. |
| (forma) | sahənin yanında "Bu sahə mütləqdir" | Məcburi sahə boşdur. |
| `metadata.record_stale` (409) | "Dəyişiklikləriniz saxlanılmadı.", altında "Qeyd yükləndikdən sonra dəyişib; yenidən yükləyib yenə saxlayın." | Qeydi başqası dəyişib; "Yenidən yüklə" ilə təzələyin. Nəsə yazmısınızsa, "Yenidən yüklə" əvvəlcə soruşur. |
| 403 `metadata.forbidden` | "Bunun üçün icazəniz yoxdur; administratora müraciət edin." | `catalog.write` icazəsi yoxdur. |

**İmtinalar seçdiyiniz dildə (PR #436):** icazə olmayanda "Bunun üçün icazəniz yoxdur; administratora müraciət edin." yazılır. Səhv sahənin yanındakı mesaj da tərcümə olunur, məsələn "Ən çox 64 simvol."

**İcazə nümunəsi — Sales rolu.** Demo şirkətinin `sales@demo.example.com` istifadəçisi (Sales rolu) məhsul siyahısını oxuya bilir, amma saxlaya bilmir: `catalog.write` icazəsi yoxdur, save sorğusu 403 qaytarır və ekranda "Bunun üçün icazəniz yoxdur; administratora müraciət edin." görünür (şəkil köhnədir və "Forbidden" göstərir):

![](../img/permissions/02-sales-records.png)

## Əlaqəli səhifələr

- [partners.md](partners.md) — müştəri və təchizatçılar
- [studio.md](studio.md) — məhsul formasına xüsusi sahələr
- [reports.md](reports.md) — satış və anbar hesabatları
- [not-yet-on-screen.md](not-yet-on-screen.md) — qiymət siyahıları, ştrixkodlar (API)
