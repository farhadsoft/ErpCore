# 0.1.10 versiyasında yeniliklər

0.1.10 versiyası 26 dekabr 2026-cı ildə buraxılıb. Tam siyahı [dəyişikliklər jurnalındadır](../../../CHANGELOG.md) (ingiliscə). 0.1.9-dan yeniləmə: [öz serverində quraşdırma](../../self-hosting.md) (ingiliscə).

## Yeniləmədən əvvəl oxuyun

- **Verilənlər bazası dəyişir.** Yeniləmə dəyişikliyi özü tətbiq edir. Əvvəlcə ehtiyat nüsxə çıxarın.
- **0.1.8 və ya daha köhnə versiyadan yeniləyirsinizsə,** əvvəlcə [0.1.9 versiyasında yeniliklər](whats-new-0.1.9.md) səhifəsini oxuyun və oradakı addımları ehtiyat nüsxədən əvvəl edin.
- **Ödənişləri sizin proqramınız oxuyursa** (API və ya CSV və XLSX faylları): əks yazılışın növü indi `payment_undo` və ya `refund_undo` olur. Xalis pul üçün dörd növün hamısını toplayın. Məbləğlər və işarələr əvvəlki kimidir.
- **Nağd pulun qaytarılmasına hədd var.** Qaimə üzrə nağd pul həmin qaimə üzrə alınmış nağd pul həddində qaytarılır. Daha çox nağd qaytarmaq üçün ödənişi ləğv etmək hüququ da lazımdır (Administrator, Mühasib). Kartla və ya bankla ödənilmiş pul eyni üsulla qaytarılır. Qaytarmanı API ilə yazan proqram indi `409` `payments.cash_above_taken` cavabı ala bilər. Bax [alıcıya pul qaytarmaq](sales-documents.md#alıcıya-pul-qaytarmaq).
- **İki addımlı yerdəyişmə söndürülüb.** Kimsə **Qəbulu təsdiqləmək tələb olunsun** seçimini yandırmayınca anbar yerdəyişməsi əvvəlki kimi işləyir.
- **Avanslar hələ açıq deyil.** Müştəri sifarişi üzrə əvvəlcədən pul qəbulu serverdə söndürülüb. Hələlik yandırmayın: bax [öz serverində quraşdırma](../../self-hosting.md#money-in-advance-on-customer-orders) (ingiliscə).

## Yeni

- **Kassa və başlanğıc pul.** **Pul vəsaitləri > Kassa** hər mağazanın kassasında və cəmi nə qədər nağd pul olduğunu və bu gün nə baş verdiyini göstərir. **Pul vəsaitləri > Başlanğıc pul** səhifəsində Administrator şirkətin başlanğıc tarixini təyin edir və kassalarda, bankda olan pulu bir dəfə yazır. Tarix təyin ediləndən sonra daha əvvəlki bank və kart pulu və mal mədaxili qəbul edilmir. Kassanın öz başlanğıc günündən əvvəlki tarixli nağd pul da qəbul edilmir. Bax [kassa](tills.md).
- **Seriya üzrə uçot.** Şirkət bir məhsulun qalığını seriyalar (partiya, çalar) üzrə ayrıca saxlaya bilər. **Tənzimləmələr > Şirkət > Anbar tənzimləmələri** səhifəsində **Məhsullarda seriya uçotu** seçimini, sonra məhsulun kartında **Seriya üzrə uçot** qeydini işarələyin. Bundan sonra həmin məhsulun sənəd sətirlərində seriya göstərilir. Siz işarələməyənə qədər söndürülüdür. Bax [seriya üzrə uçot](series.md).
- **Yolda olan mallar.** Şirkət yerdəyişmənin digər anbar tərəfindən qəbul edilməsini tələb edə bilər. **Tənzimləmələr > Şirkət > Anbar tənzimləmələri** səhifəsində **Qəbulu təsdiqləmək tələb olunsun** seçimini yandırın. Mal qəbul edilənə qədər heç bir anbarda deyil. Digər addımlar (qəbul, geri qaytarma, zərər kimi yazma, çap) [yolda olan mallar](goods-on-the-way.md) səhifəsindədir.
- **ƏDV statusu ekranda.** **Tənzimləmələr > Şirkət > Vergi** səhifəsi şirkətin ƏDV ödəyicisi olub-olmadığını göstərir; şirkəti idarə edən üzv statusu dəyişə bilər. Bax [ƏDV qeydiyyatı](settings.md#ədv-qeydiyyatı).
- **Yerdəyişmə fərqləri və itkilər.** **Anbar > Yerdəyişmə fərqləri və itkilər** səhifəsi əskik və ya zədəli çatan, geri qayıdan və ya zərər yazılan malı, həmçinin artıq gələn kimi qeyd olunan malı göstərir. İki addımlı yerdəyişmə qoşulmayana qədər boşdur. Bax [yerdəyişmə fərqləri və itkilər](goods-on-the-way.md#yerdəyişmə-fərqləri-və-itkilər).
- **VÖEN-li və ya sadə çap.** ƏDV ödəyicisi olmadığı vaxtda buraxdığı qaiməni və ya kredit qaiməsini çap edəndə, yaxud önizləyəndə Azərbaycan şirkətindən hansı forma lazım olduğu soruşulur. Bax [VÖEN-li və ya sadə çap](sales-documents.md#vöen-li-və-ya-sadə-çap).
- **ƏDV ödəyicisi olmayan şirkət** qaralama qaimədə və sifarişdə ƏDV görmür. Bax [satış sənədləri](sales-documents.md#ədv-ödəyicisi-olmayan-şirkət).
- **Qiymətlər fayldan.** Bugünkü qiymətləri XLSX və ya CSV kimi yükləyib götürün, yeni qiymətləri yazın və faylı qaralama qiymət sənədi kimi geri yükləyin. Bax [qiymət faylı](set-prices.md#qiymət-faylı).
- **Fayldan yükləmədə məhsul qrupları** (`Qrup` sütunu). Bax [məhsullar](products.md#məhsulları-fayldan-yükləmək).
- **Tənzimləmələr > İstifadəçilər və rollar** səhifəsində **Satış limiti** sütunu. Bax [satış limiti](invitations.md#üzvün-satış-limiti).

## Avanslar (ekranda var, hələ açıq deyil)

- **Müştəri sifarişi üzrə pul:** qəbul etmək, geri qaytarmaq və səhv yazılışı ləğv etmək. Sifarişin qaiməsi təsdiqlənəndə pul istifadə olunur. Bunun üçün şirkət ƏDV ödəyicisi olmamalı və əvvəldən söndürülü olan server parametri yandırılmalıdır. Bax [müştəri sifarişi üzrə pul](sales-documents.md#müştəri-sifarişi-üzrə-pul).

## Yeni (yalnız API, ekranı yoxdur)

- **Müştəri sifarişinin malı** anbardan sifarişin anbarına göndərilə bilər və mal gözləyən sifarişlərin siyahısı var. Əvvəldən mövcud olan şirkətdə yeni `sales.order_transfer` icazəsi yalnız **Administrator**-dadır.
- **Pul qəbul edilmiş sifarişin qaiməsi** tarixi dəyişəndə sifarişin qiymətlərini saxlayır. Bugünkü qiymət aşağıdırsa, müştəri onu seçə bilər. Köhnə qiymətlə satılan sətirlərin siyahısı alına bilər.
- **Sifariş nəyin ödənildiyini, köçürüldüyünü və satıldığını bildirir:** heç nə, bir hissəsi və ya hamısı. Tək sifariş nəyin göndərilməli qaldığını da bildirir. Ödəniş vəziyyəti üçün ödənişləri oxumaq hüququ lazımdır. Qaldırılmış qiymətlə satılıb qaytarılan mal ödənilmiş sayılan məbləğdən yalnız sifarişin qiyməti qədər çıxılır.
- **Seriya üzrə bölgü:** `GET /api/reporting/stock` və onun ixracı sətri `split=true` ilə seriyalara bölür, `GET /api/inventory/stock` də sətri bölür.
- **VÖEN-siz çap forması yalnız Azərbaycan şirkətindədir.** Başqa ölkənin şirkətinə indi rədd cavabı verilir.

Marşrutlar: [API əlavəsi](api-appendix.md).

## Düzəlişlər

- **Vaxtlar kompüterin yox, şirkətin saatı ilə göstərilir.** Saat qurşağı **Tənzimləmələr > Şirkət** səhifəsində seçilir.
- **Qiymət növünün adı** artıq `Kod`, `Ad` və ya başqa qiymət növünün adı ola bilməz.
- **Anbar hesabatı** satış və ya qaytarma hələ jurnala yazılarkən «Jurnala yazılır» göstərir.
- **Fayl göndərilməzdən əvvəl bağlantı kəsiləndə** ekran artıq sətirlərin yazıla biləcəyini demir.
- **Telefonda** hər ƏDV dərəcəsi ayrıca kart kimi göstərilir və əsas dərəcə seçimi ekranda qalır.
- **Telefonda** «Fayl seç» düyməsi digər düymələrin hündürlüyündədir, «Başqa fayl seç» isə yükləmə gedərkən sönük olur.

## Bələdçilər

- [Ayın bağlanması](month-end.md) səhifəsində nağd pul və bank yoxlamaları indi başlanğıc pulu da sayır.
- [Funksiyaların vəziyyəti səhifələri](../../user-guide/feature-status.md) (ingiliscə) kassanı, başlanğıc pulu və xərcləri əhatə edir.

## Hələ hazır olmayanlar

- Avanslar hələ açıq deyil.
- Qalığı seriyalar üzrə ekranda göstərən hesabat yoxdur. Məhsulun kartı hər seriyanı anbarlar üzrə cəmləyir, sənəd sətri isə öz anbarındakı qalığı göstərir.
- Sifariş üçün mal göndərmənin, sifarişin ödənilib, köçürülüb və satılıb vəziyyətinin və köhnə qiymətlə satışlar siyahısının ekranı yoxdur.
- Sifariş üzrə pulun çap qəbzi yoxdur, onu qaimədən geri almağın ekranı yoxdur. O, heç bir ödəniş siyahısında və günün yekununda görünmür. Sifariş pəncərəsi pulu hansı qaimənin işlətdiyini hələ göstərmir.
- Müştərinin ErpCore-dan əvvəlki köhnə borcunu hələ daxil etmək olmur.
- Kassalar arasında pul köçürmək, sahibkarın öz pulu və təchizatçıya ödəniş hələ yoxdur.
- Kağızda sayılıb satışdan sonra daxil edilən mallar inventarizasiya yoxlamasında tutulmur. Saydıqdan dərhal sonra yadda saxlayın.
- Məxaric və yerdəyişmə yenə bugünkü tarixlə yazılır.
- Bu buraxılışın azərbaycanca, ukraynaca və polyakca mətnlərini ana dili olan oxumayıb.
