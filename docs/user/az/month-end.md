# Ayın sonu: mühasib üçün

## Məqsəd

Ayın rəqəmlərini kiməsə verməzdən əvvəl onların bir-biri ilə düz gəldiyini yoxlamaq. Bu səhifə proqramın bu gün nə etdiyini yazır. Mühasibat və ya vergi məsləhəti deyil.

**Mühasib** və ya **Administrator** rolu lazımdır.

**Dövrü bir tarixə qədər bağlamaq olur.** **Tənzimləmələr > Şirkət > Dövr bu tarixədək bağlıdır** (`identity.company.manage` lazımdır) sonuncu bağlı günü təyin edir; bundan sonra həmin günə və ondan əvvəlki günlərə mal mədaxili, anbar təsdiqləməsi, qaimə, kredit qaiməsi, ödəniş, pul qaytarılması, onların geri alınması və mühasibat storno yazılışı tarixləndirilə bilməz (bax: [Tənzimləmələr](settings.md#şirkət)). Tarix təyin edilməyənə qədər heç nə ayı kilidləmir və tarixi bu aya düşən sənəd sonradan da təsdiqlənə bilər. Rəqəmləri verməzdən və ayı bağlamazdan dərhal əvvəl yoxlamaları yenidən aparın.

Nümunələrdə ay dekabrdır: ilk gün 1 dekabr, son gün 31 dekabr.

## 1. Sənədləri bitirin

**Mühasib** rolu anbar sənədlərini və inventarizasiyanı təsdiqləyə bilmir. 1-ci və 2-ci addımları bunu edə bilən şəxsdən (məsələn, **Administrator**) xahiş edin.

1. Saymazdan əvvəl artıq hərəkət etmiş malların bütün mədaxil, məxaric və yerdəyişmə sənədlərini təsdiqləyin. Sayılmış malın mədaxilini sayımdan sonra təsdiqləsəniz, mal ikinci dəfə əlavə olunur. Sayım günü proqram bunu qəbul edir; ertəsi gündən sayım günü və ya ondan əvvəlki tarixi rədd edir, sonrakı tarixi isə yox. Məxaric və yerdəyişmə təsdiqləndiyi günün tarixini alır. Mədaxil üçün əvvəlki gün seçə bilərsiniz ki, gec yazılan sənəd də həmin aya düşsün ([məhdudiyyətlər](stock-documents.md#mədaxilin-tarixi)). Artıq verilmiş və ya qaytarılmış malların satış və qaytarma qaimələrini də təsdiqləyin: onlar təsdiqlənənə qədər anbar qalığı dəyişmir. İnventarizasiya forması təsdiqlənməmişləri göstərir ([inventarizasiya](stocktaking.md#hələ-təsdiqlənməmiş-satış-və-qaytarma-sənədləri)).
2. Sonra anbarı sayın və inventarizasiyaları ayın son günü təsdiqləyin: inventarizasiya təsdiqləndiyi günün tarixini alır, ona görə ertəsi gün səhər təsdiqlənən inventarizasiya həm anbarda, həm jurnalda yeni aya düşür. Sayımdan sonra hərəkət edən malların sənədlərini də elə həmin gün təsdiqləyin.
3. **Satış > Satış sənədləri** açın və **Qaralama** vəziyyəti üzrə süzün. Aya aid qaimələri və kredit-notaları təsdiqləyin. **Mümkünsə, hər birini üzərindəki tarix günü təsdiqləyin** ([səbəbi](#fərq-haradan-yaranır)).
4. Daxil olan ödənişləri yazın. Hər birinə əsl ödəniş tarixini qoyun.
5. **Hesabatlar > Jurnala yazılmayan əməliyyatlar** açın. Siyahı boş olmalıdır. Orada olan sənəd jurnalda yoxdur. Səbəbini aradan qaldırın və **Hamısını təkrar et** düyməsini basın; düyməni görmürsünüzsə, administratora deyin. İkinci siyahı, **Jurnal yazılışı olmayan sənədlər**, də boş olmalıdır; boş deyilsə, administratora xəbər verin. Siyahıların boş olması hər şeyin jurnalda olduğunu göstərmir: jurnala yazılma əlavə edilməzdən əvvəl təsdiqlənmiş inventarizasiyalar bu siyahıda görünmür.

## 2. Jurnal tarazdırmı?

1. **Hesabatlar > Dövriyyə-qalıq cədvəli** açın. Dövrün başlanğıcını boş saxlayın, sonunu ayın son günü edin.
2. **Cəmi** sətrində **Debet** ilə **Kredit** bərabər olmalıdır.

Bu nəticəni saxlayın. 205 və 211 hesablarının qalığını onunla tutuşduracaqsınız. Rəqəm **Son qalıq** sütunundadır.

## 3. Nə nə ilə düz gəlməlidir

Yoxlamaları bu ardıcıllıqla aparın. Hesab nömrələri Azərbaycan hesablar planındandır ([müxabirləşmələr arayışı](posting-reference.md)).

| № | Hesabat | Nəyə bərabər olmalıdır | Dövriyyə-qalıq cədvəlində |
|---|---|---|---|
| 1 | **Hesabatlar > Anbar qalıqları**, **Parametrlər…** > **Tarixə** = son gün, anbar və məhsul filtri yoxdur: **Cəmi**, dəyər | 205 hesabı | Başlanğıc boş, son = ayın son günü |
| 2 | **Hesabatlar > Debitor borcları**, **Tarixə** = son gün, müştəri seçilməyib: **Cəmi** sətri, **Cəmi** sütunu | 211 hesabı | Başlanğıc boş, son = ayın son günü |
| 3 | **Hesabatlar > Satış təhlili**, **Başlanğıc** və **Son** = ay, müştəri və məhsul seçilməyib: **Cəmi**, **Məbləğ** | 601 hesabı, kredit çıxılsın debet (ekranda mənfi işarə ilə görünür) | Yalnız ay |
| 4 | Həmin hesabat: **Cəmi**, **ƏDV** | 521 hesabı, kredit çıxılsın debet | Yalnız ay |
| 5 | **Satış > Ödəniş qəbzləri**, dövr = ay: bütün **Nağd** sətirlərinin öz işarəsi ilə cəmi, çıxılsın ayın nağd xərcləri, üstəgəl **Pul vəsaitləri > Başlanğıc pul və borclar** bəndində ayın içinə düşən tarixli hər kassanın nağd pulu, üstəgəl **Kassalarda dəyişiklik** (qeydlərə baxın) | 221 hesabı, debet çıxılsın kredit | Yalnız ay |
| 6 | Həmin siyahı: bütün **Bank** və **Kart** sətirlərinin öz işarəsi ilə cəmi, çıxılsın ayın bank xərcləri, üstəgəl **Pul vəsaitləri > Başlanğıc pul və borclar** bəndində **Bank** rəqəmi, əgər tarixi ayın içindədirsə, üstəgəl **Bankda dəyişiklik** (qeydlərə baxın) | 223 hesabı, debet çıxılsın kredit | Yalnız ay |
| 7 | **Satış > Ödəniş qəbzləri**, **Sifarişlərdəki pul** tabı, tarix = son gün: cəm (yalnız müştəri sifarişləri üzrə pul alırsınızsa) | 543 hesabı, kredit qalığı | Başlanğıc boş, son = ayın son günü |

Qeydlər:

- 1, 2 və 7-ci yoxlamalar **Son qalıq**, 3–6-cı yoxlamalar **Dövriyyə** sütununa baxır.
- **Pul vəsaitləri > Kassa** səhifəsində keçmiş gün üçün rəqəm yoxdur. **Bütün mağazalar** seçiləndə **Bütün kassalarda** bu günün rəqəmidir və hələ jurnalda olmayan pul istisna olmaqla, 221 hesabının bu günə son qalığına bərabərdir ([kassa](tills.md)).
- Ödəniş siyahısında üsullar üzrə cəm yoxdur. Siyahını yükləyin (**CSV** və ya **XLSX**) və cədvəl proqramında toplayın. Üsulun bütün sətirlərini fayldakı işarəsi ilə toplayın: `payment` və `refund`, `advance` və `advance_refund` (müştəri sifarişləri üzrə pul) və onların `_undo` ilə bitən geri alınması. Faylda üsul `cash`, `card` və ya `bank` yazılır.
- Əks yazılış əks işarəli ayrıca sətirdir və hesabın o biri tərəfinə düşür. Ona görə debet **çıxılsın** krediti tutuşdurun: əks yazılışdan sonra təkcə **Debet** düz gəlmir.
- Ayın xərcləri **Pul vəsaitləri > Xərclər** siyahısındakı cəmdir: dövr = ay, **Haradan** = 5-ci yoxlama üçün **Kassa (nağd)**, 6-cı üçün **Bank**. Hələ jurnalda olmayan və ya jurnala yazılmayan xərc bu cəmdə var, hesabda yoxdur: cəmlərin altındakı sətir nə qədər olduğunu deyir.
- **Kassalarda dəyişiklik** və **Bankda dəyişiklik** pul köçürmələrinin və sahibkarın pulunun ay ərzində etdiyidir. **Pul vəsaitləri > Kassa** açın, **Bütün mağazalar** seçin (bir kassası olan şirkətdə belə seçim yoxdur və lazım deyil) və **Köçürmələr və sahibkarın pulu** bölməsində **Ay** sahəsində bağladığınız ayı seçin. Rəqəmlər öz işarəsi ilə toplanır; siyahıda yazılış yoxdursa, sıfırdır. Bunun üçün pul ödəmək icazəsi lazımdır. Siyahı yalnız bu ayı və keçən ayı göstərir, ona görə bu iki yoxlamanı növbəti aydan sonrakı ay başlamazdan əvvəl edin. Banka və ya bankdan köçürmə, yaxud sahibkarın pulu hələ jurnalda deyilsə, rəqəmdə var, hesabda yoxdur.
- 531 hesabı hər mədaxillə artır. Təchizatçıya ödəyəndə azalır ([təchizatçıya ödəniş](supplier-payments.md), [yazılışlar](posting-reference.md#təchizatçıya-ödəniş-və-ilkin-borc)); ƏDV ödəyicisi bunu burada hələ edə bilmir.
- 701 hesabı satılanın və silinənin maya dəyəridir. Onu bütöv göstərən hesabat yoxdur. Yolda zərər yazılan mal **Anbar > Yerdəyişmə fərqləri və itkilər** hesabatında, **Zərər (maya)** sütunundadır. Hesabatın dövrü fərqin ilk qeyd olunduğu gündür, zərər yazılma günü deyil, ona görə əvvəlki ayda görülən itki bu ayın siyahısında olmur. **Başlanğıc** xanasını boşaldın (və ya ən köhnə fərqdən əvvəlki tarix qoyun), sonra **Zərər yazılma tarixi** həmin aya düşən sətirləri götürün. Ekran bir dəfəyə 100 sətir göstərir, ona görə ayı toplamazdan əvvəl bütün sətirlər görünənə qədər **Daha … sətir göstər** düyməsini basın və ya faylı yükləyin. Faylda sütunlar **Written off on** və **Written off cost** adlanır. **Zərər (maya)** altındakı cəm ayın deyil, filtrlərə uyğun bütün sətirlərin cəmidir, hələ ekranda görünməyənlər də daxil olmaqla. İki gündə zərər yazılan sətir sonuncu günü göstərir, mayası isə ikisinin birlikdədir.
- Qalığın nədən yarandığını görmək üçün **Hesabatlar > Hesab kartı** açın, hesabı seçin və sətrə klikləyin. Bir dəfəyə 100 sətir göstərir: qalanı üçün **Daha 100 sətir göstər** düyməsini basın.

## Hesabatın üstündəki yazını oxumaq

Satış, Anbar və Debitor borcları hesabatları bir rəqəmi jurnalla tutuşdurur: satışda **Məbləğ**, anbarda dəyər, debitorda cəmi borc. **Yazı yoxdursa, həmin rəqəm düz gəlir.** ƏDV, ödənişlər və dövriyyə-qalıq cədvəli tutuşdurulmur. Bütün yoxlamaları yenə də aparın. Eyni anda yalnız bir yazı çıxır, bu ardıcıllıqla:

| Yazı | Nə etməli |
|---|---|
| «N əməliyyat jurnala yazılmadı — jurnaldakı yazılış xətalarına baxın» | **Hesabatlar > Jurnala yazılmayan əməliyyatlar** açın. |
| «Jurnala yazılır (N sənəd)» | Bir az gözləyin və **Yarat** basın. |
| «Subuçot ilə jurnal arasında fərq: X» | Hesabat çıxılsın jurnal = X. Aşağıya baxın. |
| «İnventarizasiyadan yaranan X jurnalda yoxdur. Bu imkan əlavə edilməzdən əvvəl təsdiqlənmiş inventarizasiyalar jurnala heç vaxt yazılmır.» | Rəqəmlər düz gəlir, amma anbarda jurnala yazılmamış köhnə inventarizasiyalar var. |

İlk ikisindən biri görünəndə fərq göstərilmir. Müştəri, məhsul və ya anbar filtri yazını dəyişmir: o, həmişə bütün hesabata aiddir.

## Fərq haradan yaranır

| Səbəb | Nəyə toxunur | Bu gün nə etmək olar |
|---|---|---|
| **Jurnala yazılma əlavə edilməzdən əvvəl təsdiqlənmiş inventarizasiyalar.** | Anbar və 205 hesabı | İzah edin (aşağıda). Yazılışı əl ilə daxil etmək üçün ekran yoxdur. |
| **Təsdiqləndiyi gündən əvvəlki tarixli qaimə və ya kredit-nota**, ayın sərhədindən keçirsə. Jurnal sənədin tarixini götürür. Anbar isə təsdiqlənmə günü dəyişir. Nümunə: tarixi 31 dekabr, təsdiqlənib 2 yanvar. | Anbar və 205 hesabı, 31 dekabra | Sənədi və mallarının maya dəyərini qeyd edin (**Hesab kartı**, 205 hesabı). Təsdiqlənmə günü və ya sonrakı tarixə hesabatda bu fərq olmur. |
| **Qaimənin tarixindən əvvəlki tarixli ödəniş və ya kredit qaiməsi**, ayın sərhədindən keçirsə. Nümunə: qaimə 2 yanvar, ödəniş 31 dekabr. Kredit qaiməsini artıq qaimənin tarixindən əvvəlki tarixlə yazmaq olmur; əvvəl təsdiqlənmiş qalır. | Debitor borcları: 31 dekabra hesabatın cəmi 211 hesabından həmin məbləğ qədər çox olur. Hesabatda «Subuçot ilə jurnal arasında fərq: X» yazılır. | Ödənişi və ya kredit qaiməsini qeyd edin. |
| **Jurnala yazılmayan və ya hələ yazılan əməliyyat** | İstənilən yoxlama | Yuxarıdakı yazılar cədvəlinə baxın. |
| **Əl ilə əks etdirilmiş yazılış** (yalnız API). Yalnız jurnal dəyişir. | İstənilən yoxlama | Kimin etdiyini soruşun. **Hesab kartı** sətri göstərir. |

**Anbarlar arası yerdəyişmə** jurnala yazılmır, amma cəmdə fərq yaratmır: dəyər bir anbardan çıxır, o birinə daxil olur. Jurnalda anbar yoxdur, ona görə yalnız cəmi tutuşdurmaq olur. İki addımlı yerdəyişmədə yolda olan mal cəmdə var, amma heç bir anbarın öz cəmində yoxdur, ona görə 1-ci yoxlamanı anbar filtrisiz aparın. Yolda olan malın zərər kimi yazılması isə jurnala yazılır: Dt 701 / Kt 205.

### Köhnə inventarizasiyalardan yaranan anbar fərqini izah etmək

1. **Anbar > Anbar hərəkətləri** açın. Dövrün başlanğıcını boş saxlayın, sonunu ayın son günü edin, bütün anbarları seçin.
2. **XLSX** yükləyin.
3. Faylda **Kind** sütununda `count_adjustment` olan və tarixi inventarizasiyaları jurnala yazan versiyanın quraşdırıldığı gündən əvvəl və ya həmin gün olan sətirləri saxlayın. Həmin günün jurnal yazılışı olan inventarizasiyalarını çıxarın. **Total cost** sütununu işarələri ilə birlikdə toplayın. (Fayldakı sütun adları ingiliscədir.)
4. Cəm «X AZN fərq inventarizasiyadan yaranıb» yazısındakı X-ə bərabər olmalıdır. «Anbar ilə jurnal arasında fərq: …» yazısı çıxırsa, mətndə inventarizasiyaya aid göstərilən məbləğlə tutuşdurun. Bura yalnız bu ayın yox, **bütün köhnə** inventarizasiyalar daxildir. Əskik çıxan mal mənfi verir.
5. X-ə bərabər deyilsə, cədvəldəki digər səbəblərə baxın.

## Hələ olmayanlar

- Əl ilə jurnal yazılışı və başlanğıc nağd pul, bank pulu və mal qalığından başqa hesabların açılış qalıqları.
- ƏDV hesabatı və ya bəyannaməsi.
- Alışlar, kassa orderləri və bank çıxarışları. Xərclərin ekranı var: [xərclər](expenses.md).
- Yazılmış ödənişi dəyişmək. Səhv ödəniş **Əks yazılış et** ilə geri götürülür (Administrator və Mühasib): [Səhv daxil edilmiş yazılışın əks yazılışı](sales-documents.md#səhv-daxil-edilmiş-yazılışın-əks-yazılışı).
- Dövriyyə-qalıq cədvəlini və hesab kartını yükləmək. **Çap** düyməsindən istifadə edin.

## Əlaqəli səhifələr

- [Hesabatlar](reports.md)
- [Müxabirləşmələr arayışı](posting-reference.md)
- [Anbar sənədləri](stock-documents.md)
