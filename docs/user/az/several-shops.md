# Bir neçə mağaza və anbar

## Məqsəd

Bir şirkətdə mərkəzi anbar və bir neçə mağaza ilə işləmək: hər yerin qalığını ayrıca aparmaq, məhsulun yerini dəyişmək, hər mağazada satmaq və saymaq.

ErpCore-da mağaza **anbar** kimi açılır. Ayrıca "mağaza" qeydi yoxdur. Məhsullar, qiymət siyahıları, müştərilər və hesablar bütün şirkət üçün ortaqdır.

## İlkin şərtlər

- Yer yaratmaq, məhsul yerdəyişməsi etmək və saymaq üçün: **Administrator** və ya **Anbar** rolu.
- Satmaq üçün: **Administrator**, **Mühasib**, **Kassir**, **Satış** və ya **Satıcı-menecer** rolu.
- Ən azı bir mal növlü məhsul ([məhsullar](products.md)).

## 1. Yerləri yaradın

1. **Anbar > Anbarlar** bəndini açıb **Yarat** basın.
2. **Kod** və **Ad** daxil edin, məsələn `MERKEZ` "Mərkəzi anbar", `MAG1` "Nizami küçəsindəki mağaza".
3. **Növ** seçin: **Anbar** və ya **Mağaza**. O, siyahıda görünür. Qalıq və hüquqlar ondan asılı deyil. **Mağaza** yadda saxlananda pərakəndə alıcısını özü alır ([piştaxta satışı](counter-sale.md)).
4. **Yadda saxla** basın.
5. Hər mağaza üçün təkrarlayın.

Bağlanan yer silinmir: **Aktiv** xanasının işarəsini götürün.

Dərhal ödəyən və adını deməyən alıcılara satış mağazanın pərakəndə alıcısına yazılır. Yuxarıdakı qayda ilə saxlanan mağazada o artıq var. Alıcısı olmayan köhnə mağaza üçün [piştaxta satışı](counter-sale.md) səhifəsinə baxın.

## 2. Məhsulu mədaxil edin

Məhsulun gəldiyi anbara **Mədaxil** təsdiqləyin ([anbar sənədləri](stock-documents.md)).

## 3. Məhsulu mağazaya göndərin

1. **Anbar > Anbarlar arası yerdəyişmə** bəndini açıb **Yarat** basın.
2. **Haradan (anbar)** və **Haraya (anbar)** seçin.
3. Məhsulları və miqdarları əlavə edin.
4. **Təsdiqlə və bağla** basıb **Bəli** ilə cavab verin.

Yerdəyişmə dərhal baş verir və mağazadan ayrıca cavab tələb olunmur. Şirkət **Qəbulu təsdiqləmək tələb olunsun** seçimini yandırıbsa, mal mağaza qəbul edənədək yolda olur ([iki addımlı yerdəyişmə](stock-documents.md#yerdəyişmə-iki-addımla-göndərmə-və-qəbul)). Təsdiqlənmiş yerdəyişmə dəyişdirilmir və ləğv edilmir. Hələ yolda olan mal **Geri qaytar** ilə qayıdır ([çatmayan malı geri qaytarmaq](goods-on-the-way.md#çatmayan-malı-geri-qaytarmaq)). Çatmış mal isə əks istiqamətdə yeni yerdəyişmə ilə qaytarılır. Yerdəyişmə mühasibat yazılışı yaratmır. Yeganə istisna yolda olan malın zərər kimi yazılmasıdır ([yolda olan mallar](goods-on-the-way.md#zərər-kimi-yazmaq)).

## 4. Hər yerin qalığına baxın

**Administrator və Mühasib:**

1. **Anbar > Anbar qalıqları** bəndini açın.
2. Hesabat hər anbarı onun məhsulları ilə göstərir: **Miqdar**, **Rezervdə**, **Sərbəst** və **Dəyər**.
3. Bir yerə baxmaq üçün **Parametrlər…** basın, **Anbar** seçin və **Yarat** basın ([hesabatlar](reports.md)).

**Satış**, **Satıcı-menecer**, **Kassir** və **Anbar** rolları bu hesabatı aça bilmir. Onlarda **Anbar > Anbar qalıqları** bəndi (**Satış** altında da var) mal axtarışını açır: tapılan hər malın hər anbardakı miqdarı görünür, maya dəyəri və qiymət göstərilmir.

## 5. Mağazadan satın

1. **Satış > Satış sənədləri** bəndini açıb **Yarat** basın.
2. **Müştəri** seçin, **Anbar** xanasında isə mağazanı seçin. Yeni qaimədə anbarı seçin. Cəmi bir anbarla məhdudlaşdırılmısınızsa və ya şirkətdə yalnız bir aktiv anbar varsa, həmin anbar özü dolur. Əl ilə yazmaq da olar: **Enter** xananın altındakı siyahıda seçilmiş sətri götürür. Xanadan çıxırsınızsa, adı və ya kodu tam yazın: bir hissəsi yazılanda xana "Seçilməyib" qalır.
3. Məhsulları əlavə edib **Təsdiqlə** basın ([satış sənədləri](sales-documents.md)). Mağazada adlı müştəri üçün **Borca satış təsdiqlənsin?** soruşulur ([mağazadan borcla satış](counter-sale.md#mağazadan-borcla-satış)).

Məhsul qaimədəki anbardan çıxır. Həmin anbarda məhsul çatmırsa, məhsul başqa mağazada olsa belə, təsdiqləmə rədd edilir. Mənfi qalığa icazə verən şirkət istisnadır ([tənzimləmələr](settings.md)).

Ödənişi **Administrator**, **Mühasib**, **Kassir**, **Satış** və ya **Satıcı-menecer** rolundakı istifadəçi qeyd edir. Nağd və kart üçün pulu qəbul edən mağazanın **Kassa**sını seçin ([ödəniş qeyd etmək](sales-documents.md#ödəniş-qeyd-etmək)).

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

Beşinci hazır rol, **Satıcı-menecer**, **Satış** rolunun hər işini görə bilər, üstəlik öz mağazasının bugünkü xərcini yaza bilər ([xərclər](expenses.md#mağazanın-xərcləri)). Altıncı rol, **Kassir**, yalnız piştaxta üçündür: satır, pul alır və qaytarır, yeni müştəri əlavə edir (mövcud müştərini dəyişmir), və qaytarma edir, amma xərc yazmır, satış və pul hesabatlarını görmür, sənəd göndərmir və yerdəyişmə qəbul etmir. Yeddinci rol, **Mağaza xərci**, yalnız bir icazə daşıyır: öz mağazasının kassasından ödənən xərci yazmaq. Kimə istəyirsinizsə, onu **Kassir** rolunun yanında işarələyin. Əvvəldən mövcud olan şirkətə bu rol əlavə edilmir və onun **Kassir** rolu əvvəlki kimi qalır. Səkkizinci rol, **Qiymət redaktoru**, sifariş və qaimədə qiymət və endirim yazmağa icazə verir: onu **Satış**, **Kassir**, **Satıcı-menecer** və ya **Mühasib** rolunun yanında işarələyin. Bu rol olmadan onlar [qiymət növünün](sales-documents.md#sifariş-və-qaimədə-qiymət-növü) qiyməti ilə, endirimsiz satır. Satış limiti olan istifadəçi fərqlidir: bu rol olsa da, olmasa da, ən aşağı qiymətinə qədər qiymət yaza bilər. Rol hər şirkətə əlavə olunur, amma siz işarələməyincə heç kimdə olmur.

## 8. İstifadəçini öz anbarları ilə məhdudlaşdırın

Məhdudiyyət qoyulmayıbsa, rol bütün şirkətə aiddir: satıcı bütün mağazaları görür. Bir istifadəçini məhdudlaşdırmaq üçün **Administrator** **Tənzimləmələr > İstifadəçilər və rollar** bəndini açır və

- istifadəçinin sətrində **Anbarlar** düyməsini basır, və ya
- dəvət formasında rolların altında seçim edir.

**Yalnız seçilmiş anbarlar** seçin, anbarları işarələyin və yadda saxlayın. **Bütün anbarlar** məhdudiyyəti götürür. Sonradan yaradılan anbar siyahıya özü əlavə olunmur. Dəvət olunan şəxsi dəvəti qəbul etməzdən əvvəl də məhdudlaşdırmaq olar. Administratora məhdudiyyət qoyulmur və heç kim öz anbarlarını dəyişə bilməz.

Server məhdudiyyəti istifadəçinin növbəti əməliyyatından tətbiq edir. Onun menyusu səhifəni yenilədikdən sonra dəyişir.

| Məhdudiyyətli istifadəçi | |
|---|---|
| Qaimələr, sifarişlər, qaytarmalar, ödənişlər, anbar sənədləri, hərəkətlər, inventarizasiyalar | yalnız öz anbarlarınınkı; yeni sənəddə öz anbarı göstərilməlidir |
| Cəmi bir anbarı varsa | yeni sənəddə həmin anbar özü dolur |
| Anbarlar arası yerdəyişmə | hər iki tərəfdən görünür; yalnız öz anbarından göndərilir, istənilən anbara |
| Nağd və kart | yalnız öz anbarının kassasına |
| Satış, qaytarma, ödəniş, pul qaytarılması, xərc və mal mədaxilinin tarixi | yalnız bu gün (şirkətin saat qurşağı); aşağıya baxın |
| Məhsullar, müştərilər, qiymətlər | hamısı, əvvəlki kimi |
| Məhsulun başqa anbarlardakı miqdarı (məhsul axtarışı) | görünür, maya dəyəri olmadan |
| Hesabatlar, əsas göstəricilər, mühasibat, audit jurnalı, istifadəçilər, AI köməkçi, ilkin qalıqlar | bağlıdır |
| Günün yekunu (**Satış > Ödəniş qəbzləri**) | eyni anda yalnız bir öz anbarı, hamısı birlikdə yox: onun pulu, bu gün kassasında olmalı olan məbləğ və həmin tarixdə satılıb ödənilməyənlər ([günün yekunu](sales-documents.md#günün-yekunu)) |
| Anbar və işçi əlavə etmək və dəyişmək | bağlıdır |

**Tarixlər.** Məhdudiyyətli istifadəçi yalnız bugünkü tarixlə yazır. Ekranlar başqa gün təklif etmir, server isə onu **Mağazanız yalnız bugünkü tarixlə yazır. Tarixi bu günə dəyişib yenidən cəhd edin; başqa tarix lazımdırsa, ofisə müraciət edin.** bildirişi ilə rədd edir. Bu, yeni və ya dəyişdirilən qaiməyə (tərtib və satış tarixi), kredit qaiməsinə, qaralamanın təsdiqlənməsinə, ödənişə, pulun qaytarılmasına, mağaza xərcinə, geri almaya və mal mədaxilinə aiddir. Ona görə əvvəlki günün qaralamasını ofis təsdiqləyir və ya o əvvəlcə bugünkü tarixə keçirilir (kredit qaiməsinin qaralaması dəyişdirilmir: yenisini yaradın). Müştəri sifarişləri belə məhdudlaşdırılmır. Məhdudiyyəti olmayan istifadəçilər tarixi əvvəlki kimi seçir.

**Kassadan pul.** Məhdudiyyətli istifadəçi proqrama görə kassada olandan artıq nağd pul verə bilməz: mağaza xərci, alıcıya qaytarılan pul və ya kassadan köçürülən pul. Bildiriş kassanı, orada olan pulu və yazılan məbləği göstərir. **Administrator** və **Mühasib** dayandırılmır.

**Heç bir** anbarı olmayan məhdudiyyətli istifadəçi satış, ödəniş və anbar sənədlərini görmür və yarada bilmir. Sənəd nömrələri şirkət üzrə bir seriyadır, ona görə məhdudiyyətli istifadəçi nömrələrdə boşluq görür.

## Əlaqəli səhifələr

- [stocktaking.md](stocktaking.md), [stock-documents.md](stock-documents.md), [sales-documents.md](sales-documents.md), [reports.md](reports.md)
