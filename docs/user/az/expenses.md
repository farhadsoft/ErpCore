# Xərclər: şirkət pulu nəyə xərcləyir

## Məqsəd

Kassadan və ya bankdan xərclənən pulu qeyd etmək: icarə, nəqliyyat, kommunal xərclər və s. Hər kateqoriyanın cəmini görmək və səhv yazılmış xərcin əks yazılışını etmək.

Kassanı saymaq hələ burada yoxdur. Təchizatçıya ödəniş [Kimə borcluyuq](supplier-payments.md) səhifəsindədir. Kassalar və bank arasında pul köçürmək [Kassa](tills.md#pulu-köçürmək) səhifəsindədir. Hər kassada nə qədər pul olduğu [Kassa](tills.md) səhifəsindədir.

## Kim nəyi görür

| Rol | Nə edə bilər |
|---|---|
| Administrator | Bu səhifədəki hər şeyi |
| Mühasib | bu ekrandan sonra yaradılmış şirkətdə xərc yazır və əks yazılış edir. Köhnə şirkətdə bunu yalnız Administrator edir: yenilənmə rola yeni icazə vermir |
| Satıcı-menecer, Mağaza xərci (0.1.14 versiyasından əvvəl yaradılmış şirkətdə Kassir də) | Öz mağazasının bu gün nağd xərclədiyini yazır. Həmin mağazanın bugünkü nağd xərclərini görür, [amma hamısını yox](#mağazanın-xərcləri) |
| Satış, Anbar | Xərcləri görmür |

## Xərc yazmaq

1. **Pul vəsaitləri > Xərclər** açın. Siyahı bu ayı göstərir.
2. **+ Xərc yaz** düyməsini və ya **Ins** basın.
3. **Nəyə xərcləndi?** altında birini seçin. Əvvəlcədən heç nə seçilmir.
4. Kassasından pul çıxan **Mağaza**nı seçin. Bu sahə yalnız bir neçə mağaza olanda görünür, bank üçün isə görünmür.
5. **Məbləğ** yazın.
6. **Haradan** sahəsində **Kassa (nağd)** və ya **Bank** seçin. **Tarix** bu gündür; əvvəlki tarixi də yaza bilərsiniz, amma bağlı ayda yox.
7. İstəsəniz, **Şərh** yazın. Orada şəxsi məlumat yazmayın.
8. **Yadda saxla** basın. Pəncərə nəyin qeydə alındığını göstərir. **Daha bir xərc yaz** mağazanı və tarixi saxlayır.

Pəncərə **Qeydə alınıb-alınmadığı məlum deyil** deyirsə, cavab gəlməmiş əlaqə kəsilib. Pəncərə həmin tarixin son xərclərini göstərir. Sizinki oradadırsa, pəncərəni bağlayın. Yoxdursa, heç nəyi dəyişmədən yenidən **Yadda saxla** basın: ikinci dəfə qeydə alınmır.

Jurnal yazılışı bir az sonra yaranır. O vaxta qədər sətirdə **Hələ jurnalda deyil** yazılır. **Jurnala yazılmayıb** görünürsə, Administrator və ya Mühasib səbəbini [Jurnala yazılmayan əməliyyatlar](reports.md) siyahısında tapır.

## Siyahını oxumaq

Dövrü, mağazanı, kateqoriyanı, kassanı və ya bankı seçin. Cədvəlin üstündə hər kateqoriyanın və seçdiyiniz bütün sətirlərin cəmi var, yalnız səhifənin yox. Bu xərclərdən jurnalda olmayanı varsa, cəmlərin altındakı sətir neçə olduğunu və məbləğini deyir. Əks yazılışı edilmiş xərc siyahıda qalır, əks məbləğli sətir cəmi düzəldir.

## Səhv xərcin əks yazılışı

Xərc dəyişdirilmir və silinmir.

1. Sətri klikləyin və **Əks yazılış et** basın.
2. Tarixi yoxlayın və səbəbi yazın.
3. **Əks yazılış et** basın. Əks məbləğli ikinci sətir əlavə olunur.

Əks yazılışı artıq edilmiş sətirdə, əks yazılışın özündə və hələ jurnalda olmayan xərcdə düymə işləmir və səbəbini deyir. Mağazada səhv olsa, Administratora və ya Mühasibə deyin: bunu onlar edir.

## Mağazanın xərcləri

**Satıcı-menecer** və ya **Mağaza xərci** rolu olan istifadəçi eyni **Pul vəsaitləri > Xərclər** bəndini açır və yalnız öz mağazasının bugünkü nağd xərclərini görür. Siyahıda mağazalara açıq maddələr və istifadəçinin özünün yazdığı xərclər olur. Ofisin başqa maddə ilə yazdığı xərc, məsələn əməkhaqqı, həmin kassadan ödənsə də, siyahıda görünmür. Pəncərə pulun nəyə xərcləndiyini, məbləği və şərhi soruşur. Pul həmişə öz mağazasının kassasından nağd çıxır və bu günün tarixi ilə yazılır. Əməkhaqqı heç vaxt təklif edilmir. Bəzi anbarlarla məhdudlaşdırılmış istifadəçi proqrama görə kassada olandan artıq xərc yaza bilməz (bildiriş kassanı və orada olan pulu yazır): daha kiçik məbləğ yazın, ya da mühasibə müraciət edin.

Bunun üçün Administrator iki iş görür:

1. **Tənzimləmələr > İstifadəçilər və rollar** bölməsində istifadəçiyə **Satıcı-menecer** rolunu verir (və ya **Kassir** rolunun yanında **Mağaza xərci** işarələyir) və onu öz mağazası ilə məhdudlaşdırır ([bir neçə mağaza](several-shops.md)). 0.1.14 versiyasından əvvəl yaradılmış şirkətdə **Kassir** rolu mağaza xərcini əvvəlki kimi özü yazır.
2. Aşağıdakı kimi, mağazaların hansı maddələrdən istifadə edə biləcəyini yoxlayır. Yeni şirkətdə üç maddə artıq açıq olur.

Mağazalara açıq maddə yoxdursa, pəncərə bunu yazır və **Yadda saxla** düyməsi işləmir.

## Xərc maddələri

Administrator **Pul vəsaitləri > Xərc maddələri** açır. Hər şirkətdə beş maddə var: İcarə, Əməkhaqqı, Nəqliyyat, Kommunal xərclər və Digər.

- **Yeni xərc maddəsi** öz maddənizi əlavə edir, məsələn «Reklam». Mühasibatda o, Digər ilə eyni hesaba yazılır.
- Dəyişmək üçün ada klikləyin. **Mağazalar istifadə edə bilər** maddəni satıcı-menecerlərə açır.
- Daha lazım olmayan maddədə **İstifadədədir** işarəsini götürün. O, yeni xərclərdə təklif edilmir və sonra yenidən açıla bilər. Heç nə silinmir.
- Hazır beş maddənin adı dəyişdirilmir.

Yeni şirkətdə **Nəqliyyat**, **Kommunal xərclər** və **Digər** ilk gündən mağazalara açıqdır: mağaza kassasından ödədiyini dərhal yaza bilir. **İcarə** və **Əməkhaqqı** açıq deyil: onları ofis ödəyir, mağaza isə yalnız açıq maddələri görür. **İcarə**ni aça bilərsiniz; **Əməkhaqqı** heç vaxt açılmır. Əvvəl qeydiyyatdan keçmiş şirkətin tənzimləmələri dəyişmir.

## Əlaqəli səhifələr

- [posting-reference.md](posting-reference.md): hesablar, mühasib üçün
- [several-shops.md](several-shops.md): mağazalar, kassalar və rollar
