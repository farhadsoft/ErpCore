# Kassa: hər mağazada nə qədər nağd pul var

## Məqsəd

Hər kassada indi nə qədər nağd pul olduğunu və bu gün orada nə baş verdiyini görmək. Kassalar və bank arasında köçürülən pulu və sahibkarın öz pulunu yazmaq. Burada işə başladığınız gün kassalarda və bankda olan pulu bir dəfə yazmaq.

Təchizatçıya ödəniş [Kimə borcluyuq](supplier-payments.md) səhifəsindədir, kassalar onu hesaba alır.

## Kim nəyi görür

| Rol | Nə edə bilər |
|---|---|
| Administrator | Bu səhifədəki hər şeyi |
| Mühasib | Kassaları və başlanğıc pulu görür, pulu köçürür, sahibkarın pulunu yazır və bu yazılışları ləğv edir, əgər şirkət xərclər ekranından sonra yaradılıbsa. Köhnə şirkətdə bunu yalnız Administrator görür: yenilənmə rola yeni icazə vermir |
| Satıcı-menecer, Satış, Kassir, Anbar | Bu səhifəni görmür |

Bəzi mağazalarla məhdudlaşdırılmış istifadəçi yalnız həmin mağazaların kassalarını görür, şirkətin cəmini isə görmür. Belə istifadəçi öz kassasından istənilən kassaya pul köçürür və sahibkarın pulunu öz kassasında yazır: hər ikisi bu günün tarixi ilə olur, banka və ya bankdan isə olmur. Köçürmənin yanında **Ləğv et** yalnız onun hər iki tərəfi öz kassası olanda görünür.

## Başlanğıc pulu yazmaq

Bunu qalıqlara güvənməzdən əvvəl bir dəfə edin. Yalnız Administrator edə bilər.

> Hər başlanğıc rəqəminin müxabir hesabı olan `000` hesabı mühasibin təsdiqini gözləyir. Təsdiqdən əvvəl başlanğıc pulla həqiqi şirkət məlumatı daxil etməyin. [Başlanğıc pulun mühasibat uçotu](posting-reference.md#başlanğıc-pul) bölməsinə baxın.

1. **Pul vəsaitləri > Başlanğıc pul və borclar** açın. (Müştərilərin başlamazdan əvvəlki borcları eyni ekrandadır: [köhnə borclar](old-debts.md).)
2. **Başlanğıc tarixi** seçin və **Yadda saxla** basın. Şirkət pulunu burada həmin günün əvvəlindən yazır. Gələcək tarix olmaz.
3. Hər kassa üçün orada olan nağd pulu, **Hansı gündən** sahəsində isə kassanın başladığı günü yazın: başlanğıc tarixi və ya ondan sonrakı gün. Rəqəm həmin günün **əvvəlində**, ilk satışdan qabaq olan nağd puldur. Sıfır yazmaq olar.
4. **Bank** üçün başlanğıc tarixinin əvvəlinə olan rəqəmi bank çıxarışından yazın.
5. Hər rəqəmin yanında **Yadda saxla** basın. Proqram kassanı, günü və məbləği sizə göstərir: yoxlayın və yenə **Yadda saxla** basın.

Bundan sonra:

- Başlanğıc tarixindən əvvəlki tarixlə mal mədaxili, bank və kart pulu, kassanın başladığı gündən əvvəlki tarixlə isə həmin kassanın nağd pulu qəbul edilmir.
- Daha əvvəlki tarixlə artıq yazılış varsa, başlanğıc tarixi qəbul edilmir və mesaj həmin günü göstərir. O günü və ya daha əvvəlki günü seçin.
- Kassada şirkətin başlanğıc tarixindən əvvəl nağd pul yazılıbsa, kassanın başlanğıc pulu qəbul edilmir və mesaj həmin günü göstərir. Əvvəlcə o nağd pul yazılışını kassanın başladığı gündən əvvəlki tarixlə ləğv edin: daha sonrakı tarix kömək etmir.
- Başlanğıc tarixini yalnız ona bağlı rəqəm yazılmayanda dəyişmək olar.

### Səhv rəqəmi düzəltmək

1. Rəqəmin yanında **Ləğv et** basın və səbəbi yazın.
2. Ləğv rəqəmin öz tarixi ilə yazılır. Düzgün rəqəmi yenidən yazın.

**Ləğv et** rəqəm jurnala yazılandan sonra görünür. Rəqəmin tarixi bağlı aya düşürsə, əvvəlcə dövrün bağlanma tarixini geri çəkin ([ayın sonu](month-end.md)).

## Kassaya baxmaq

1. **Pul vəsaitləri > Kassa** açın.
2. **Mağaza** seçin. **Bütün mağazalar** cəmi və hər kassanı göstərir. Seçim yalnız bir neçə kassa olanda görünür.

**Kassada** başlanğıc pul, üstəgəl daxil olan nağd pul, çıxılsın çıxan nağd puldur, tarixi nə olursa olsun. Kart və bank pulu kassada sayılmır. Müştərinin nağd verdiyi avans sayılır.

**Bu gün kassada** günü sətir-sətir göstərir: günün əvvəli, satışdan gələn, müştərilərdən alınan avans, müştərilərə qaytarılan, qaytarılan avans, xərclər, təchizatçılara ödənilən, köçürmələr, sahibkarın pulu və indi olan pul. Kassaya köçürülən və sahibkarın qoyduğu pul artırır, kassadan köçürülən və sahibkarın götürdüyü pul azaldır. **Bütün mağazalar** seçiləndə iki kassa arasındakı köçürmə sıfır göstərilir. Geri alınmış qeyd öz sətrini geri alındığı gün azaldır.

Aşağıda bu ay həmin kassadan ödənilmiş nağd xərclər durur. **Xərc yaz** və **Ləğv et** [xərclər](expenses.md) səhifəsindəki kimi işləyir.

## Kassanı saymaq

Ödəniş qəbul edən hər kəs bir kassanın nağd pulunu sayıb nəticəni saxlaya bilər. Pul yerindən tərpənmir və jurnala heç nə yazılmır.

1. **Kassanı say** basın: burada, mağazanı seçdikdən sonra, və ya **Günün yekunu** ekranında, bu gün üçün (birdən çox kassa varsa, əvvəlcə **Kassa** siyahısında seçin). **Günün yekunu** ekranında düymə **Kassada olmalıdır (nağd)** hissəsini görməyəndə də görünür: o hissəni yalnız mağazalarla məhdudlaşdırılmış istifadəçi və ya `payments.out` hüququ olan görür.
2. Pulu sayın, məbləği yazın və **Müqayisə et** basın. Ondan əvvəl proqramın rəqəmi göstərilmir. Yazdığınız məbləğ saxlanır və dəyişmir.
3. Saydığınız pulu, proqrama görə olmalı olanı və **Əskik**, **Artıq** və ya **Düz gəldi** yazısını görürsünüz.
4. Fərq varsa, səbəbi yazın və **Səbəbi yadda saxla** basın. Səbəb bir dəfə yazılır.

Proqrama görə kassa **sıfırdan aşağıdırsa**, ondan artıq saydığınız pul artıq sayılmır: **Yazılmamış pul** yazılır. Kassaya gələn pulun bir hissəsi yazılmayıb, ya da xərc, ödəniş və ya başlanğıc pul səhvdir. Pul ödəmək hüququ olana **Sahibkarın pulunu yaz** düyməsi sahibkarın pulu pəncərəsini buradan açır; sayımın özü dəyişmir, ona görə səbəbi yazın, sonra yenidən sayın.

**Sayımlar** kassanın sayımlarını göstərir, ən yenisi yuxarıda: məbləğ, fərq və səbəbi, kim sayıb və nə vaxt. Səhv etmisinizsə, **Yenidən say** basın: yeni sətir əlavə olunur. Mağazalarla məhdudlaşdırılmış istifadəçi öz kassalarının bütün sayımlarını, çıxan pulu görmək hüququ olan hamısını, qalanları isə yalnız özünkünü görür.

Bağlı mağazanın kassası sayılmır; mağazaları olan şirkətdə mağazasız yazılmış nağd pul da sayılmır.

## Pulu köçürmək

Pul həqiqətən köçürüləndə istifadə edin: bir kassadan o birinə, kassadan banka və ya bankdan kassaya.

1. **Pul vəsaitləri > Kassa** açın və pulun çıxdığı mağazanı seçin.
2. **Pulu köçür** basın.
3. **Haradan** sahəsini yoxlayın və **Hara** seçin.
4. Məbləği yazın və tarixi yoxlayın. Şərh əlavə edə bilərsiniz.
5. **Köçür** basın.

Pəncərə hər kassada indi nə qədər pul olduğunu və sonra nə qədər olacağını göstərir. Kassa sıfırdan aşağı düşəcəksə, xəbərdarlıq edir, köçürməni isə yenə də yaza bilərsiniz.

İki kassa arasındakı köçürmə hesablarda heç nəyi dəyişmir, çünki onlar bir nağd pul hesabıdır. Banka və ya bankdan köçürmə jurnala yazılır. Bankınıza heç nə göndərilmir: köçürməni pulu banka verdikdən və ya bankdan götürdükdən sonra yazın.

## Sahibkarın pulu

Sahibkar biznesə öz pulunu qoyanda və ya pul götürəndə istifadə edin. Bu, satış və ya xərc sayılmır.

1. **Sahibkarın pulu** basın.
2. **Pul qoydu** və ya **Pul götürdü** seçin.
3. Kassanı və ya bankı seçin, məbləği yazın və tarixi yoxlayın.
4. **Yadda saxla** basın.

## Köçürmələrin siyahısı

Kassanın altındakı **Köçürmələr və sahibkarın pulu** siyahısı **Bu ay** və ya **Keçən ay** yazılışlarını göstərir. Bir mağaza seçiləndə həmin kassaya daxil olanı və ya ondan çıxanı göstərir. **Bütün mağazalar** seçiləndə **Kassalarda dəyişiklik** və **Bankda dəyişiklik** bu yazılışların ay ərzində etdiyini toplayır. Daha köhnə yazılışlar bu ekranda yoxdur.

Səhv yazılışı düzəltmək üçün yanında **Ləğv et** basın, tarixi seçin və səbəbi yazın. Yeni **Ləğv** sətri eyni nömrəni alır. Pul həqiqətən geri qayıdıbsa, yeni köçürmə yazın. Banka və ya bankdan köçürmənin və sahibkarın pulu yazılışı jurnala düşəndən sonra ləğv edilə bilər.

## Mesajlar

| Mesaj | Nə etməli |
|---|---|
| **Kassa sıfırdan aşağıdır** | Daxil olan nağd pulun bir hissəsi yazılmayıb, ya da xərc, köçürmə və ya başlanğıc pul səhvdir. Administrator və Mühasib üçün heç nə bloklanmır. Bəzi mağazalarla məhdudlaşdırılmış istifadəçi kassadan proqrama görə orada olandan artıq nağd pul çıxara bilmir |
| **…: kassa sıfırdan aşağı düşəcək. Yenə də qeydə ala bilərsiniz.** | Məbləği və pulun çıxdığı kassanı yoxlayın |
| **İki fərqli yer seçin: pul elə yerində qalardı.** | **Haradan** və ya **Hara** sahəsini dəyişin |
| **Bu kassanın başlanğıc pulu yazılmayıb** | Yalnız qeydə alınmış pul sayılır. Başlanğıc pulu yazın |
| **Hələ jurnalda olmayan** | Bir az gözləyin və səhifəni yeniləyin. Qalırsa, [jurnala yazılmayan əməliyyatlara](reports.md) baxın |
| **Mühasibatda nağd pul: …** | Jurnal ilə kassalar hələ jurnala yazılmamış pul qədər fərqlənir |

Söndürülmüş anbar nağd yazılışları olduqca siyahıda «bağlıdır» qeydi ilə qalır. Onun kassasına yeni heç nə yazılmır: orada **Xərc yaz** və **Sahibkarın pulu** düymələri yoxdur, oradan pul yalnız köçürülə bilər. Mağazaları olan şirkətdə mağazasız yazılmış nağd pul üçün də belədir.

## Əlaqəli səhifələr

- [expenses.md](expenses.md): şirkət pulu nəyə xərcləyir
- [opening-stock.md](opening-stock.md): malların başlanğıc qalığı
- [posting-reference.md](posting-reference.md#başlanğıc-pul): hesablar, mühasib üçün
- [several-shops.md](several-shops.md): mağazalar, kassalar və rollar
