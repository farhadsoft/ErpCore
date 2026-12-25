# 0.1.8 versiyasında yeniliklər

0.1.8 versiyası 25 dekabr 2026-cı ildə buraxılır. Tam siyahı [dəyişikliklər jurnalındadır](../../../CHANGELOG.md) (ingiliscə). 0.1.7-dən yeniləmə: [self-hosting](../../self-hosting.md).

## Yeniləmədən əvvəl oxuyun

- **Verilənlər bazası dəyişir.** Yeniləmə dəyişiklikləri özü tətbiq edir. Əvvəlcə ehtiyat nüsxə çıxarın.
- **0.1.6 və ya daha köhnə versiyadan yeniləyirsinizsə,** əvvəlcə [0.1.7 versiyasında yeniliklər](whats-new-0.1.7.md) səhifəsini oxuyun və oradakı addımları ehtiyat nüsxədən əvvəl edin. Yeniləmədən sonra API ilə təkrar göndərmək əvəzinə hər şirkətdə **Hamısını təkrar et** düyməsini basın (aşağıda). Təkrar yazılış sənədin tarixini saxlayır, bağladığınız dövrdə də: sonra bağlanmış ayların yekunlarını yoxlayın.
- **Bəzi müştəri sifarişləri yenidən açılır.** 0.1.7-də **Qaimə yazılıb** olan, amma qaiməsində miqdarı azaldılmış və ya qaiməsi silinməyə işarələnmiş sifariş yeniləmədən sonra yenə açıqdır və satılmamış malları rezervə salır. **Müştəri sifarişləri siyahısına baxın.** Belə sifarişi bağlamaq üçün onu silinməyə işarələyin. Qaralama qaiməsi varsa, əvvəlcə həmin qaiməni təsdiqləyin və ya silinməyə işarələyin.
- **Bu versiyadan əvvəl sifarişdən yaradılmış, amma başqa müştəriyə yazılmış qaralama qaimə** yadda saxlanmır: onu silinməyə işarələyin və sifarişi yenidən satın. Dəyişdirmədən təsdiqləmək hələ mümkündür: onu təsdiqləməyin.
- **Satış limiti artıq yoxlanılır.** 0.1.7-də API ilə yazılmış limit indi həmin istifadəçinin satışlarına tətbiq olunur. İstifadəçi limiti ilk dəfə satış rədd ediləndə görür: *«Məhsul» üçün ən aşağı qiymətiniz: …*
- **Qiymət və endirim yekunlar hesablanmazdan əvvəl yuvarlaqlaşdırılır** (qiymət 4, endirim 2 onluq işarəyə qədər). Bu, hamıya aiddir.
- **İlkin qalıq faylı artıq seçilmiş tarixin əvvəlini göstərir.** Tarix sahəsi boş açılır: onu özünüz yazın.
- **Yeni rol: Satıcı-menecer** (`Shop manager`). Mövcud şirkətlərə boş halda əlavə olunur.
- **Xərc yazmaq və limitdən aşağı satmaq üçün yeni hüquqlar** mövcud şirkətlərdə **Administrator**da var. Satıcı-menecer rolunda yalnız öz mağazasının xərci var. Mövcud başqa rollar bu hüquqları almır.
- **Anbarların CSV və XLSX siyahısının** sonunda yeni sütun var: anbarın növü.

## Yeni

- **Müştəri sifarişinin bir hissəsini satmaq olar.** **Satış > Müştəri sifarişləri** bölməsində sifarişi açın, sonra **Əsasında yarat > Satış qaiməsi**. Qalan hər şey işarələnmiş və doldurulmuş gəlir: miqdarı dəyişin və ya sətrin işarəsini götürün. Sifarişdə nə qədər satıldığı və nə qədər qaldığı görünür, bütün qaimələri siyahıda göstərilir və hamısı satılana qədər vəziyyət **Qismən satılıb** olur. Silinməyə işarələnməmiş qaiməsi olan sifariş dəyişdirilmir. Bax: [müştəri sifarişləri](sales-documents.md#müştəri-sifarişləri).
- **Hamısını təkrar et:** **Hesabatlar > Jurnala yazılmayan əməliyyatlar** səhifəsində bu düymə bütün açıq əməliyyatları jurnala yenidən yazır (`ledger.manage` hüququ). Əvvəlcə səbəbi aradan qaldırın. Bax: [jurnala yazılmayan əməliyyatlar](reports.md#jurnala-yazılmayan-əməliyyatlar).
- **İstifadəçini bəzi anbarlarla məhdudlaşdırmaq olar.** **Tənzimləmələr > İstifadəçilər və rollar** bölməsində istifadəçinin sətrində **Anbarlar** basın, sonra **Yalnız seçilmiş anbarlar** seçin. Bax: [bir neçə mağaza](several-shops.md#8-istifadəçini-öz-anbarları-ilə-məhdudlaşdırın).
- **Hər mağaza və anbar qalıqlarını öz ilk günündən başlaya bilər.** Fayl istənilən gün yüklənir və yalnız faylda olub uçotda olmayan miqdar əlavə olunur. Artıq daxil edilmiş ilkin qalığa əlavə etmək üçün **Yenidən saydım** işarələyin. Bax: [ilkin qalıqlar](opening-stock.md#mağazanın-ilk-günü).

## Yeni (yalnız API, ekranı yoxdur)

- **Xərclər:** yazmaq, ləğv etmək və siyahı. Administrator şirkətin öz xərc maddələrini əlavə edir. Satıcı-menecer öz mağazasının bu günkü nağd xərcini administratorun mağazalar üçün açdığı maddələrə yazır.
- **Satış limiti:** limiti olan istifadəçi öz qiymət növü minus öz endirimindən aşağı sata bilmir və yalnız bu günün tarixi ilə satır. **Administrator** limitdən aşağı sata bilər və bu, audit jurnalına yazılır.
- **Anbarın növü:** anbar və ya mağaza. Bu, yalnız işarədir.

Ünvanlar: [API əlavəsi](api-appendix.md).

## Düzəlişlər

- **Hüququ olmayan istifadəçiyə** server tərəfindən rədd ediləcək yaratmaq, dəyişmək və **Təsdiqlə** düymələri artıq təklif olunmur. Formalar yalnız oxumaq üçün açılır.
- **Başqa pəncərədə dəyişdirilmiş** sənəd (qaimə, qiymət sənədi, sifarişdən yaradılan qaimə) artıq görmədən təsdiqlənmir. Proqram bunu deyir.
- **Məhsul üzrə gəlir** hesabatında müqayisə üçün yalnız şirkətin valyutasındakı qiymət növləri təklif olunur.
- **Məhsul üzrə hesabatlarda** mənfi miqdar indi yekun sətirlərində də qırmızı göstərilir.

## Təhlükəsizlik

- **Yadda saxlanmış `Idempotency-Key` onu ilk göndərən istifadəçiyə məxsusdur.** Başqa istifadəçinin təkrarı `409` `idempotency.key_used` cavabını alır və heç nə icra olunmur.

## Hələ hazır olmayanlar

- Xərclərin, satış limitinin və anbarın növünün ekranı yoxdur.
- Məhsulun seriyaları, müştəri avanslarının jurnala yazılması və iki addımlı yerdəyişmə hazırlanır. Onları yandıran ayar yoxdur.
- Kağızda sayılıb satışdan sonra daxil edilən malları inventarizasiya yoxlaması görmür. Saydıqdan dərhal sonra yadda saxlayın.
- Məxaric və yerdəyişmə hələ də bugünkü tarixlə yazılır.
- ƏDV ödəyicisi olmayan şirkət bunu hələ qeyd edə bilmir.
- Müştəri sifarişlərinin nömrəsi hələ ekranda görünmür.
- Bu buraxılışın azərbaycanca, ukraynaca və polyakca mətnlərini ana dili olan oxumayıb.
