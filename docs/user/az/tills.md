# Kassa: hər mağazada nə qədər nağd pul var

## Məqsəd

Hər kassada indi nə qədər nağd pul olduğunu və bu gün orada nə baş verdiyini görmək. Burada işə başladığınız gün kassalarda və bankda olan pulu bir dəfə yazmaq.

Kassalar arasında pul köçürmək, sahibkarın öz pulu və təchizatçıya ödəniş hələ burada yoxdur.

## Kim nəyi görür

| Rol | Nə edə bilər |
|---|---|
| Administrator | Bu səhifədəki hər şeyi |
| Mühasib | Kassaları və başlanğıc pulu görür, əgər şirkət xərclər ekranından sonra yaradılıbsa. Köhnə şirkətdə bunu yalnız Administrator görür: yenilənmə rola yeni icazə vermir |
| Satıcı-menecer, Satış, Anbar | Bu səhifəni görmür |

Bəzi mağazalarla məhdudlaşdırılmış istifadəçi yalnız həmin mağazaların kassalarını görür, şirkətin cəmini isə görmür.

## Başlanğıc pulu yazmaq

Bunu qalıqlara güvənməzdən əvvəl bir dəfə edin. Yalnız Administrator edə bilər.

1. **Pul vəsaitləri > Başlanğıc pul** açın.
2. **Başlanğıc tarixi** seçin və **Yadda saxla** basın. Şirkət pulunu burada həmin günün əvvəlindən yazır. Gələcək tarix olmaz.
3. Hər kassa üçün orada olan nağd pulu, **Hansı gündən** sahəsində isə kassanın başladığı günü yazın: başlanğıc tarixi və ya ondan sonrakı gün. Rəqəm həmin günün **əvvəlində**, ilk satışdan qabaq olan nağd puldur. Sıfır yazmaq olar.
4. **Bank** üçün başlanğıc tarixinin əvvəlinə olan rəqəmi bank çıxarışından yazın.
5. Hər rəqəmin yanında **Yadda saxla** basın.

Bundan sonra:

- Başlanğıc tarixindən əvvəlki tarixlə mal mədaxili, bank və kart pulu, kassanın başladığı gündən əvvəlki tarixlə isə həmin kassanın nağd pulu qəbul edilmir.
- Daha əvvəlki tarixlə artıq yazılış varsa, başlanğıc tarixi qəbul edilmir və mesaj həmin günü göstərir. O günü və ya daha əvvəlki günü seçin.
- Kassada şirkətin başlanğıc tarixindən əvvəl nağd pul yazılıbsa, kassanın başlanğıc pulu qəbul edilmir və mesaj həmin günü göstərir. Əvvəlcə o nağd pulun əks yazılışını kassanın başladığı gündən əvvəlki tarixlə edin: daha sonrakı tarix kömək etmir.
- Başlanğıc tarixini yalnız ona bağlı rəqəm yazılmayanda dəyişmək olar.

### Səhv rəqəmi düzəltmək

1. Rəqəmin yanında **Əks yazılış et** basın və səbəbi yazın.
2. Əks yazılış rəqəmin öz tarixi ilə yazılır. Düzgün rəqəmi yenidən yazın.

**Əks yazılış et** rəqəm jurnala yazılandan sonra görünür. Rəqəmin tarixi bağlı aya düşürsə, əvvəlcə dövrün bağlanma tarixini geri çəkin ([ayın sonu](month-end.md)).

## Kassaya baxmaq

1. **Pul vəsaitləri > Kassa** açın.
2. **Mağaza** seçin. **Bütün mağazalar** cəmi və hər kassanı göstərir. Seçim yalnız bir neçə kassa olanda görünür.

**Kassada** başlanğıc pul, üstəgəl daxil olan nağd pul, çıxılsın çıxan nağd puldur, tarixi nə olursa olsun. Kart və bank pulu kassada sayılmır. Müştərinin nağd verdiyi avans sayılır.

**Bu gün kassada** günü sətir-sətir göstərir: günün əvvəli, satışdan gələn, müştərilərdən alınan avans, müştərilərə qaytarılan, qaytarılan avans, xərclər və indi olan pul. Geri alınmış qeyd öz sətrini geri alındığı gün azaldır.

Aşağıda bu ay həmin kassadan ödənilmiş nağd xərclər durur. **Xərc yaz** və **Əks yazılış et** [xərclər](expenses.md) səhifəsindəki kimi işləyir.

## Mesajlar

| Mesaj | Nə etməli |
|---|---|
| **Kassa sıfırdan aşağıdır** | Daxil olan nağd pulun bir hissəsi yazılmayıb, ya da xərc və ya başlanğıc pul səhvdir. Heç nə bloklanmır |
| **Bu kassanın başlanğıc pulu yazılmayıb** | Yalnız qeydə alınmış pul sayılır. Başlanğıc pulu yazın |
| **Hələ jurnalda olmayan** | Bir az gözləyin və səhifəni yeniləyin. Qalırsa, [jurnala yazılmayan əməliyyatlara](reports.md) baxın |
| **Mühasibatda nağd pul: …** | Jurnal ilə kassalar hələ jurnala yazılmamış pul qədər fərqlənir |

Söndürülmüş anbar nağd yazılışları olduqca siyahıda «bağlıdır» qeydi ilə qalır. Onun kassasına yeni heç nə yazılmır.

## Əlaqəli səhifələr

- [expenses.md](expenses.md): şirkət pulu nəyə xərcləyir
- [opening-stock.md](opening-stock.md): malların başlanğıc qalığı
- [posting-reference.md](posting-reference.md#başlanğıc-pul): hesablar, mühasib üçün
- [several-shops.md](several-shops.md): mağazalar, kassalar və rollar
