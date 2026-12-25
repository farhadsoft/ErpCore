# Ayın sonu: mühasib üçün

## Məqsəd

Ayın rəqəmlərini kiməsə verməzdən əvvəl onların bir-biri ilə düz gəldiyini yoxlamaq. Bu səhifə proqramın bu gün nə etdiyini yazır. Mühasibat və ya vergi məsləhəti deyil.

**Mühasib** və ya **Administrator** rolu lazımdır.

**Dövrü bir tarixə qədər bağlamaq olur.** **Tənzimləmələr > Şirkət > Dövr bu tarixədək bağlıdır** (`identity.company.manage` lazımdır) sonuncu bağlı günü təyin edir; bundan sonra həmin günə və ondan əvvəlki günlərə mal mədaxili, anbar təsdiqləməsi, qaimə, kredit qaiməsi, ödəniş, pul qaytarılması, onların geri alınması və mühasibat storno yazılışı tarixləndirilə bilməz (bax: [Tənzimləmələr](settings.md#şirkət)). Tarix təyin edilməyənə qədər heç nə ayı kilidləmir və tarixi bu aya düşən sənəd sonradan da təsdiqlənə bilər. Rəqəmləri verməzdən və ayı bağlamazdan dərhal əvvəl yoxlamaları yenidən aparın.

Nümunələrdə ay dekabrdır: ilk gün 1 dekabr, son gün 31 dekabr.

## 1. Sənədləri bitirin

**Mühasib** rolu anbar sənədlərini və inventarizasiyanı təsdiqləyə bilmir. 1-ci və 2-ci addımları bunu edə bilən şəxsdən (məsələn, **Administrator**) xahiş edin.

1. Anbarı sayın və inventarizasiyaları təsdiqləyin.
2. Ayın bütün mədaxil, məxaric və yerdəyişmə sənədlərini təsdiqləyin. Məxaric və yerdəyişmə təsdiqləndiyi günün tarixini alır. Mədaxil üçün əvvəlki gün seçə bilərsiniz ki, gec yazılan sənəd də həmin aya düşsün ([məhdudiyyətlər](stock-documents.md#mədaxilin-tarixi)).
3. **Satış > Satış sənədləri** açın və **Qaralama** vəziyyəti üzrə süzün. Aya aid qaimələri və kredit-notaları təsdiqləyin. **Mümkünsə, hər birini üzərindəki tarix günü təsdiqləyin** ([səbəbi](#fərq-haradan-yaranır)).
4. Daxil olan ödənişləri yazın. Hər birinə əsl ödəniş tarixini qoyun.
5. **Hesabatlar > Jurnala yazılmayan əməliyyatlar** açın. Siyahı boş olmalıdır. Orada olan sənəd jurnalda yoxdur. Səbəbini aradan qaldırın və **Hamısını təkrar et** düyməsini basın; düyməni görmürsünüzsə, administratora deyin. Siyahının boş olması hər şeyin jurnalda olduğunu göstərmir: jurnala yazılma əlavə edilməzdən əvvəl təsdiqlənmiş inventarizasiyalar bu siyahıda görünmür.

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
| 5 | **Satış > Ödəniş qəbzləri**, dövr = ay: **Nağd** ödənişlərin cəmi, **Pul qaytarılması** sətirləri olmadan | 221 hesabı, **Debet** | Yalnız ay |
| 6 | Həmin siyahı: **Bank** və **Kart** ödənişlərinin cəmi, **Pul qaytarılması** sətirləri olmadan | 223 hesabı, **Debet** | Yalnız ay |

Qeydlər:

- 1 və 2-ci yoxlamalar **Son qalıq**, 3–6-cı yoxlamalar **Dövriyyə** sütununa baxır.
- Ödəniş siyahısında üsullar üzrə cəm yoxdur. Siyahını yükləyin (**CSV** və ya **XLSX**) və cədvəl proqramında toplayın. Yalnız **Kind** sütununda `payment` yazılan sətirləri toplayın: `refund` sətri qaytarılan puldur, məbləği mənfidir və **Debet** yox, **Kredit** sütununa düşür. Faylda üsul `cash`, `card` və ya `bank` yazılır.
- 531 hesabı hər mədaxillə artır. Onu heç nə bağlamır, çünki alış qaimələri və təchizatçıya ödəniş hələ yoxdur. Eyni rəqəmi göstərən hesabat yoxdur.
- 701 hesabı satılanın və silinənin maya dəyəridir. Eyni rəqəmi göstərən hesabat yoxdur.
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
| **Qaimənin tarixindən əvvəlki tarixli ödəniş**, ayın sərhədindən keçirsə. Nümunə: qaimə 2 yanvar, ödəniş 31 dekabr. | Debitor borcları: 31 dekabra hesabatın cəmi 211 hesabından həmin ödəniş qədər çox olur. **Heç bir yazı çıxmır.** | Ödənişi qeyd edin. |
| **Jurnala yazılmayan və ya hələ yazılan əməliyyat** | İstənilən yoxlama | Yuxarıdakı yazılar cədvəlinə baxın. |
| **Əl ilə əks etdirilmiş yazılış** (yalnız API). Yalnız jurnal dəyişir. | İstənilən yoxlama | Kimin etdiyini soruşun. **Hesab kartı** sətri göstərir. |

**Anbarlar arası yerdəyişmə** jurnala yazılmır, amma cəmdə fərq yaratmır: dəyər bir anbardan çıxır, o birinə daxil olur. Jurnalda anbar yoxdur, ona görə yalnız cəmi tutuşdurmaq olur.

### Köhnə inventarizasiyalardan yaranan anbar fərqini izah etmək

1. **Anbar > Anbar hərəkətləri** açın. Dövrün başlanğıcını boş saxlayın, sonunu ayın son günü edin, bütün anbarları seçin.
2. **XLSX** yükləyin.
3. Faylda **Kind** sütununda `count_adjustment` olan və tarixi inventarizasiyaları jurnala yazan versiyanın quraşdırıldığı gündən əvvəl və ya həmin gün olan sətirləri saxlayın. Həmin günün jurnal yazılışı olan inventarizasiyalarını çıxarın. **Total cost** sütununu işarələri ilə birlikdə toplayın. (Fayldakı sütun adları ingiliscədir.)
4. Cəm «X AZN fərq inventarizasiyadan yaranıb» yazısındakı X-ə bərabər olmalıdır. «Anbar ilə jurnal arasında fərq: …» yazısı çıxırsa, mətndə inventarizasiyaya aid göstərilən məbləğlə tutuşdurun. Bura yalnız bu ayın yox, **bütün köhnə** inventarizasiyalar daxildir. Əskik çıxan mal mənfi verir.
5. X-ə bərabər deyilsə, cədvəldəki digər səbəblərə baxın.

## Hələ olmayanlar

- Hesabların açılış qalıqları və əl ilə jurnal yazılışı.
- ƏDV hesabatı və ya bəyannaməsi.
- Alışlar, təchizatçıya ödənişlər, kassa və bank sənədləri.
- Yazılmış ödənişi dəyişmək. Səhv ödəniş **Əks yazılış et** ilə geri götürülür (Administrator və Mühasib): [Səhv daxil edilmiş yazılışın əks yazılışı](sales-documents.md#səhv-daxil-edilmiş-yazılışın-əks-yazılışı).
- Dövriyyə-qalıq cədvəlini və hesab kartını yükləmək. **Çap** düyməsindən istifadə edin.

## Əlaqəli səhifələr

- [Hesabatlar](reports.md)
- [Müxabirləşmələr arayışı](posting-reference.md)
- [Anbar sənədləri](stock-documents.md)
