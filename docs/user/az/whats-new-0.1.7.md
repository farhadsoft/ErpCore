# 0.1.7 versiyasında yeniliklər

0.1.7 versiyası 25 dekabr 2026-cı ildə buraxılır. Tam siyahı [dəyişikliklər jurnalındadır](../../../CHANGELOG.md) (ingiliscə). 0.1.6-dan yeniləmə: [self-hosting](../../self-hosting.md).

## Əvvəlcə: yeniləmədən qabaq

0.1.0-dan 0.1.6-ya qədər bütün versiyalarda proqram dayandırıldıqdan sonra bəzi yazılışlar jurnala düşməyə bilər. Ehtiyat nüsxə, yeniləmə və yenidən başlatma proqramı dayandırır. Çox böyük yükləmədə bu, proqram dayandırılmadan da baş verə bilər. Sənədin özü düzgün qalır.

Proqram sənəd təsdiqlənəndən bir az sonra jurnala yazır. Proqram həmin anda dayandırılsa, yazılış jurnala düşmür.

Yeniləmədən əvvəl administratora deyin:

1. Sənəd təsdiqləməyi və ödəniş yazmağı dayandırın.
2. **Ehtiyat nüsxədən əvvəl** heç bir hesabatda **Jurnala yazılır** yazısı qalmayana qədər gözləyin. Ehtiyat nüsxə köhnə versiyanı dayandırıb yenidən başladır və gözləyən yazılışlar itir.
3. Yalnız bundan sonra ehtiyat nüsxə çıxarın və yeniləyin.
4. Yeniləmədən sonra rədd edilmiş yazılışları təkrar göndərin (yalnız API ilə): əvvəlcə əsas əməliyyatı, sonra onun ləğvini. Onlar **Hesabatlar > Jurnala yazılmayan əməliyyatlar** səhifəsindədir, çoxu `ledger.currency_mismatch` kodu ilə.

Administrator üçün tam addımlar buraxılış qeydlərindədir.

## Yeniləmədən əvvəl oxuyun

- **Yeni miqrasiyalar var, yeniləmə onları özü tətbiq edir.** Əvvəlcə ehtiyat nüsxə çıxarın.
- **Yeniləmə mövcud müştəri sifarişlərinə nömrə verir.** Sizdən heç nə tələb olunmur.
- **Yeniləmədən əvvəl saxlanmış inventarizasiya yenidən sayılmalıdır.** Hər sətirdə **Yenidən sayıldı** basın, sonra yadda saxlayıb təsdiqləyin.
- **Müştəri sifarişlərinin və qaimələrin CSV və XLSX siyahılarında** sifariş nömrəsi üçün yeni sütun var.
- **Yeni hüquq `inventory.transfer.receive`.** Yeniləmə onu **Sales** və **Warehouse** adlı rollara verir. Hələlik ekranda heç nə dəyişmir.
- **Proqrama dayanmaq üçün 45 saniyə verilir** (bu versiyanın compose faylı ilə).

## Düzəlişlər

- **Qaiməni təsdiqləmək və ilkin qalığı ləğv etmək** artıq əməkdaş seçilmədikdə də alınır.
- **Jurnal:** proqram dayandırıldıqdan sonra yazılışlar artıq rədd edilmir. Birinci bölməyə baxın.
- **Verilənlər bazasının qısa müddətə kəsilməsi artıq sənədi jurnaldan kənarda qoymur.** Yazılış özü təkrar olunur.
- **İnventarizasiya:** sayılan məhsulun qalığı onu sənəddə yadda saxlayandan sonra dəyişibsə, təsdiq rədd edilir və sətirlər işarələnir. Həmin məhsulları yenidən sayın, miqdarı yazın, **Yenidən sayıldı** basın, sonra təsdiqləyin. Saydıqdan dərhal sonra yadda saxlayın: yadda saxlamazdan əvvəl edilmiş satışı proqram görmür. Bax: [inventarizasiya](stocktaking.md).
- **Dəyişdirilən müştəri sifarişi** yeni sifariş kimi yoxlanılır: miqdar 0-dan böyük, qiymət 0-dan az olmamaqla, endirim 0-dan 100-ə qədər.
- **Qaimədə və ya kredit qaiməsində son təsdiqlənmiş sənəddən əvvəlki tarix** yazılıbsa, proqram artıq “bu gündən sonradır” demir: əsl səbəbi və həmin sənədin tarixini göstərir. Yadda saxlanmış kredit qaiməsi dəyişdirilmir: yenisini yaradın.
- **Satıcıya kimin kömək edə biləcəyi deyilir:** çatmayan malı anbara kim mədaxil edə bilər və səhv ödənişin əks yazılışını kim edir.

## Yeni

- **Məhsul üzrə gəlir** yeni hesabatdır: **Satış > Hesabatlar** və **Hesabatlar > Satış** bölmələrindədir. Hər məhsul üzrə satış məbləğindən maya dəyəri və ya seçilmiş qiymət növünün qiymətləri çıxılır. Dövrü və anbarı seçin, məhsul axtarın, CSV və ya XLSX yükləyin. Satış hesabatı hüququ və maya dəyərini görmək hüququ lazımdır (ilkin rollardan **Admin** və **Accountant**).
- **Məhsul üzrə satış** yeni hesabatdır: **Satış > Hesabatlar** və **Hesabatlar > Satış** bölmələrindədir. Hər məhsulun dövr ərzində satışını göstərir, qaytarmalar və kredit qaimələri çıxılmaqla. Anbarı seçin, məhsul axtarın, CSV və ya XLSX yükləyin. Satış hesabatı hüququ lazımdır (ilkin rollardan **Admin**, **Accountant** və **Sales**). Yükləmək üçün hesabatları ixrac etmək hüququ lazımdır.
- **Müştəri sifarişlərinin nömrəsi var**, məsələn `SF/2026/0007`. Müştəri sifarişləri siyahısındakı axtarış sifarişi nömrəsi ilə tapır. Ekranlar nömrəni hələ göstərmir, yüklənən fayllarda isə var.

## Yeni (yalnız API)

- **İstifadəçi üçün ən aşağı satış qiyməti** yadda saxlanıla bilər. Hələ heç bir satış onunla yoxlanılmır.
- **Qaimə və ya qiymət sənədini təsdiqləyən, yaxud sifarişdən qaimə yaradan proqram** gördüyü versiyanı göstərə bilər. Sənəd o vaxtdan dəyişibsə, sorğu rədd edilir. Ünvanlar: [API əlavəsi](api-appendix.md).

## Hələ hazır olmayanlar

- Jurnala yazılmayan əməliyyatı təkrar göndərməyin ekranı yoxdur.
- Ekranda təsdiq hələ sənədin başqa pəncərədə dəyişdirilib-dəyişdirilmədiyini yoxlamır. Qaimə, sifariş və ya qiymət sənədi başqa yerdə dəyişdirilmiş ola bilərsə, təsdiqləməzdən və ya qaimə yaratmazdan əvvəl səhifəni yeniləyib sənədi yoxlayın.
- Yerdəyişmə hələ iki addımda (göndərmə və qəbul) aparılmır: bunu yandıran ayar yoxdur.
- Bu buraxılışın azərbaycanca, ukraynaca və polyakca mətnlərini ana dili olan oxumayıb.
