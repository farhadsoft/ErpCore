# Piştaxta satışı: bir addımda satmaq və pulu almaq

## Məqsəd

Mağazada alıcı pulu dərhal ödəyir və adını demir. ErpCore belə satışlar üçün hər mağazaya bir müştəri saxlayır: mağazanın **pərakəndə alıcısı**. Pərakəndə alıcının qaiməsi təsdiqlənəndə ödəniş də qeyd olunur. Qaimə, anbar hərəkəti və ödəniş ya birlikdə saxlanılır, ya da heç biri.

Burada **mağaza** pərakəndə alıcısı olan anbardır. **Növ** xanasında **Mağaza** olan anbar alıcını özü alır. **Növ** xanasında **Anbar** olan anbara da alıcı vermək olar.

ErpCore fiskal çek vermir.

## Kim nə edə bilər

| Nə üçün | Nə lazımdır |
|---|---|
| mağazanın pərakəndə alıcısını yaratmaq, dayandırmaq, qaytarmaq | `identity.company.manage` (ilkin rol Administrator) |
| piştaxtadan satmaq | `sales.write`, `sales.post` və `payments.write` (Administrator, Mühasib, Kassir, Satış və Satıcı-menecer rolları) |
| malı geri qəbul etmək | `sales.credit` və `sales.post` (həmin beş rol) |
| pulu qaytarmaq | `payments.refund` (həmin beş rol) |

## Mağazanın pərakəndə alıcısını yaratmaq (hər mağaza üçün bir dəfə)

**Yeni mağaza üçün heç nə etmək lazım deyil.** Yeni anbarı **Növ**: **Mağaza** ilə yadda saxlayanda və ya anbarın növünü **Mağaza** edəndə, ErpCore yadda saxlandıqdan az sonra onun pərakəndə alıcısını yaradır (`WarehouseForm.tsx`, `WarehouseHandlers.cs`, `RetailBuyerTests.cs`). Bunun üçün anbarı yadda saxlamaq hüququ kifayətdir. Aktiv olmayan kimi saxlanmış mağaza alıcını aktiv ediləndə alır. Artıq olan alıcıya, söndürülmüş olsa da, toxunulmur.

Əvvəldən mağaza olan və alıcısı olmayan anbar yenidən yadda saxlamaqla alıcı almır. Onu üç yoldan biri ilə yaradın. Bunu yalnız mağazalar üçün edin.

**Anbarlar siyahısından**

1. **Anbar > Anbarlar** bəndini açın.
2. **Pərakəndə alıcı** sütununda mağazanın sətrindəki **Alıcı yarat** düyməsini basın. "Yaradıldı: Pərakəndə alıcı, <mağaza>" görünür. Aktiv olmayan anbarda düymə yoxdur.

**Anbarın formasından**

1. Anbarı açın.
2. **Mağazadır: pərakəndə alıcı olsun** xanasını işarələyin. Forma hansı adın yaradılacağını yazır. **Növ** xanasını **Mağaza** edərkən bu xana göstərilmir: alıcı növlə birlikdə yaranır.
3. **Yadda saxla** basın.

Forma anbarın saxlanıldığını, pərakəndə alıcısının isə saxlanılmadığını yazırsa, anbar artıq var. Səbəbi oxuyun, sonra siyahıda onun sətrindəki **Alıcı yarat** düyməsini basın.

**Yeni qaimədən**

1. Yeni qaimə açın və **Anbar** seçin. **Müştəri** xanasını boş saxlayın. Düymə yalnız **Növ** xanasında **Mağaza** olan anbarda görünür; başqa anbar üçün yuxarıdakı iki yoldan birini işlədin.
2. **+ “Pərakəndə alıcı, <mağaza>” yarat** basın. Alıcı yaradılır və qaiməyə yazılır.

Alıcının adı şirkətin ölkəsindən asılıdır: Azərbaycan üçün "Pərakəndə alıcı, <mağaza>", Ukrayna üçün ukraynaca, Polşa üçün polyakca, qalan bütün ölkələr (Almaniya da) üçün ingiliscə "Retail buyer, <mağaza>". Anbarın adını dəyişəndə o da dəyişir. Onun kartı dəyişdirilmir: ünvan, əlaqə şəxsi və VÖEN yazılmır.

**Satışı dayandırmaq.** Anbarı açın, işarəni götürün və **Yadda saxla** basın. Müştəri kartı qalır. Mağazanı yenidən yadda saxlamaq alıcını qaytarmır; bunun üçün xananı yenidən işarələyin. **Növ** xanasını **Anbar** etmək alıcını dayandırmır: işarəni götürün.

## Piştaxtadan satmaq

Sətrin altında dərhal görünən qalıq xəbərdarlığı və **Yeni satış** 0.1.16-dan sonrakı versiyadandır. 0.1.16-da çatmayan mal **Təsdiqlə** basandan sonra pəncərədə yazılır və **Yeni satış** yoxdur.

1. **Satış > Satış sənədləri** bəndini açıb **Yarat** (Ins) basın.
2. **Anbar** seçin: öz mağazanız. Onun pərakəndə alıcısı **Müştəri** xanasına özü yazılır. Şirkətdə yalnız bir aktiv anbar varsa və ya siz bir anbarla məhdudlaşdırılmısınızsa, hər ikisi əvvəlcədən dolu ola bilər.
3. **Mallar** tabında malları əlavə edin. Məhsul seçilən yerdə siyahı qiyməti və mağazadakı qalığı göstərir (qalıq üçün `inventory.read` tələb olunur). Mal çatmırsa, sətrin altında dərhal yazılır, məsələn **Anbarda 8 Ədəd qalıb, tələb olunan: 20 Ədəd.** Orada **Miqdarı … et** və **Sətri sil** düymələri var (`useLiveShortage.ts`, `shortLines.test.tsx`).
4. **Təsdiqlə** və ya **Təsdiqlə və bağla** (Ctrl+Enter) basın. Adi sual əvəzinə **Ödəniş qəbzi** pəncərəsi açılır. Mal çatmırsa, pəncərə açılmır: kursor ilk çatmayan sətrə keçir.
5. Pəncərəni yoxlayın:
   - **Müştəri**, **Kassa** (mağaza; **Bank** üçün göstərilmir) və **Qaimə üzrə yekun məbləğ**;
   - **Tarix**: bu gün. Qaimənin tarixindən bu günədək gün seçmək olar. Yalnız bəzi anbarlarla məhdud üzv yalnız bu günü seçə bilər.
   - **Üsul**: **Nağd**, **Kart** və ya **Bank**. Əvvəlcə **Nağd** seçilidir;
   - **Məbləğ**: ödənilməli məbləğ artıq yazılıb;
   - **Alınan pul** (yalnız **Nağd**, istəyə görə): alıcının verdiyi pul. Altında **Qaytarılacaq**, pul azdırsa **Çatışmır** göstərilir. Bu rəqəm nə göndərilir, nə də saxlanılır (`CashChange.tsx`);
   - **Pulu götürən**: pulu alan işçi (seçiləsi işçi olanda göstərilir).
6. **Təsdiqlə və ödənişi qeyd et** düyməsini və ya Ctrl+Enter basın. Tək Enter heç nə etmir ki, satış təsadüfən təsdiqlənməsin.

Nəticə: qaimə təsdiqlənib və tam ödənilib, mal mağazanın qalığından çıxıb, pul isə mağazanın kassasında (nağd və kart) və ya bankdadır. **Ləğv et** (Esc) heç nə təsdiqləmir və pul qeyd etmir.

**Satışdan sonra.** Nağd, kart və ya bankla ödənilən satışdan sonra **Ödəniş qeydə alındı.** zolağı qalır və **Qəbzi çap et** dərhal təklif olunur: **Təsdiqlə** və **Təsdiqlə və bağla** ilə. **Təsdiqlə və bağla** ilə qaimə **Bağla** basılana qədər açıq qalır. Mağazanın pul alınmamış satışında (borca, **Borca təsdiqlə**) zolaqda **Satış təsdiqləndi.** yazılır və qəbzin yerinə **Çap: Qaimə** (telefonda **Göstər: Qaimə**) durur. Qaimələr siyahısından təsdiqlədikdə qəbz yalnız nağd satışda təklif olunur; qalan halda onu **Satış > Ödəniş qəbzləri** bölməsindən çap edin ([ödəniş qəbzini çap etmək](sales-documents.md#ödəniş-qəbzini-çap-etmək)).

**Növbəti alıcı.** Qaimədəki həmin zolaqda **Yeni satış** basın: boş yeni satış açılır (`PaidNotice.tsx`).

**Qaimədə müştəri xanası anbarla necə dəyişir**

- Anbarı dəyişəndə pərakəndə alıcı və ya boş xana yeni mağazaya uyğunlaşır. Mağaza olmayan anbar seçiləndə pərakəndə alıcı olan xana boşalır. Bir mağazanın alıcısı başqasınınkı ilə əvəz olunanda ekran "Alıcı anbarla birlikdə dəyişdi." yazır.
- Özünüz seçdiyiniz adlı müştəri qalır.
- Müştəri siyahısında əvvəlcə bu mağazanın pərakəndə alıcısı durur. Başqa mağazaların alıcıları siyahıda yoxdur.
- Alıcı borc və ya öz adına qaimə istəyirsə, həmin müştərini seçin. Onda ödəniş pəncərəsi açılmır. Mağazada **Təsdiqlə** borc barədə soruşur ([mağazadan borcla satış](#mağazadan-borcla-satış)).

**Alıcı pulun yalnız bir hissəsini ödəyir.** Pərakəndə alıcı borclu qala bilmir, ona görə satışa adlı müştəri lazımdır. Onu ödəniş pəncərəsindən çıxmadan seçmək olar:

1. **Məbləğ** xanasına alıcının ödədiyi pulu yazın. İmtina mətninin altında **Müştərini seç** basın.
2. Siyahıdan müştərini seçin. Yeni müştəri üçün **Yarat** (Ins) basın: axtardığınız mətn artıq adda yazılmış olur. Yaratmaq üçün müştəri əlavə etmək hüququ lazımdır; o olmadan siyahıda yalnız axtarış var.
3. Yazdığınız məbləğ dəyişmir. Pəncərədə müştəri, adının yanında **Dəyiş** və **Borc qalacaq** göstərilir.
4. **Təsdiqlə və ödənişi qeyd et** basın.

Müştəri qaiməyə yazılır, qaimə təsdiqlənir, sonra ödəniş qeyd olunur. Ödəniş qeyd olunmasa, qaimə artıq təsdiqlənib: pəncərə səbəbini yazır və ödənişi yenidən təklif edir. `sales.write` hüququ olmayanda və müştəri sifarişindən yaradılan qaimədə **Müştərini seç** olmur.

**Qaimələr siyahısından.** Mağazanın pərakəndə alıcısına olan qaralamanı seçib **Təsdiqlə** basın. Eyni ödəniş pəncərəsi açılır.

**Müştəri sifarişindən.** Yeni sifarişdə pərakəndə alıcı özü yazılmır: onu müştəri siyahısından seçin. Sifarişdən yaradılan qaimə sifarişin müştərisini saxlayır. Sifarişdə pul saxlanılırsa, qaiməni təsdiqləyəndə pəncərədə **Sifarişdəki puldan** və **Ödənilməli** də göstərilir, siz yalnız qalanı alırsınız. Ödəniləcək heç nə qalmayıbsa, bunun əvəzinə adi sual çıxır.

## Mağazadan borcla satış

Adlı müştəri mağazadan malı borca (nisyə) götürə bilər: pulu ödəyənə qədər borclu qalır. ErpCore təsdiqləməzdən əvvəl bunu yazır (`PostConfirm.tsx`, `retailPost.ts`, `RetailSale.test.tsx`).

1. Yeni qaimədə mağazanı və müştərini seçin, malları əlavə edib **Təsdiqlə** basın. Qaimələr siyahısında qaralamanı seçib **Təsdiqlə** basmaq da olar.
2. **Borca satış təsdiqlənsin?** soruşulur və yazılır: "Ödəniş alınmayıb. <müştəri> <məbləğ> borclu qalacaq." Müştərinin əvvəlki borcu varsa (ödənişləri oxumaq hüququ olan üçün): "Ödəniş alınmayıb. <müştəri> <cəmi> borclu olacaq. Əvvəlki borc: <əvvəlki>." Əvvəlki borc oxunana qədər **Borca təsdiqlə** işləmir; oxunmasa, **Yenidən cəhd et** basın.
3. Cavablardan birini seçin:
   - **Təsdiqlə və ödəniş qəbul et**: qaimə təsdiqlənir və **Ödəniş qəbzi** pəncərəsi açılır. Pulu qeyd etmək üçün **Yadda saxla**, borcda saxlamaq üçün **Borc qalsın** basın. Pəncərə açılanda qaimə artıq təsdiqlənib.
   - **Borca təsdiqlə**: qaimə təsdiqlənir, müştəri məbləği borclu qalır.
   - **Xeyr**: heç nə təsdiqlənmir.

`payments.write` hüququ olmayanda **Təsdiqlə və ödəniş qəbul et** olmur və səbəbi yazılır. Müştəri sifarişində pul saxlanılırsa, sualda yalnız ödənilməli qalıq göstərilir. Ödəniləcək heç nə qalmırsa, adi sual çıxır. Pərakəndə alıcısı olmayan anbarda və kredit qaiməsində də adi sual çıxır.

## Nəyə imtina edilir və nə etməli

Satışa imtina ediləndə heç nə təsdiqlənmir və pul qeyd olunmur.

| Nə baş verib | Nə etməli |
|---|---|
| Məbləğ ödənilməli məbləğdən azdır | Tam məbləği alın. Pərakəndə alıcıya borcla satış olmur: borc üçün **Müştərini seç** basın ([necə](#piştaxtadan-satmaq)) |
| Məbləğ ödənilməli məbləğdən çoxdur | Düz ödənilməli məbləği yazın. Alıcının verdiyi pulu **Alınan pul** xanasına yazsanız (yalnız **Nağd**), qaytarılacaq pul görünür. Qalığı əldə qaytarın; o, qeyd edilmir |
| Pəncərə açıq ikən ödənilməli məbləğ dəyişib | Pəncərə yeni məbləği göstərir. Yoxlayın və yenidən təsdiqləyin |
| Ödəniş tarixi qaimənin tarixindən əvvəl və ya bu gündən sonradır | Bu aralıqdan gün seçin |
| Ödəniş tarixi bağlanmış dövrdədir | Açıq dövrdən tarix seçin |
| Qaiməni təsdiqləyə bilirsiniz, amma ödəniş qeyd etmək hüququnuz yoxdur | Hüququ olan işçiyə müraciət edin və ya adlı müştəri seçin |
| Pərakəndə alıcı başqa mağazanındır | **“…” seçin** düyməsi təklif olunursa, bu mağazanın alıcısını götürmək üçün onu basın. Əks halda alıcının anbarını seçin, sifarişdən yaradılmamış qaimədə isə başqa müştəri də seçə bilərsiniz |
| Pərakəndə alıcı və ya onun anbarı söndürülüb | Administrator onu yenidən açsın və ya başqa müştəri seçin |
| Anbarda kifayət qədər qalıq yoxdur | 0.1.16-dan sonrakı versiyada qaimədə pəncərə açılmır (0.1.16-da mesaj pəncərədə çıxır): nə qədər qaldığı hər çatmayan sətrin altında yazılır. **Miqdarı … et** və ya **Sətri sil** basın, sonra yenidən təsdiqləyin. Mal mağazadadırsa, amma qalıqda yoxdursa, anbardardan və ya administratordan onu mağazaya mədaxil etməyi xahiş edin: Kassir mal mədaxil edə bilmir |
| Serverdən cavab gəlmədi | Yenidən cəhd etməzdən əvvəl qaimələr siyahısını yoxlayın. Heç nəyi dəyişmədən düyməni yenidən bassanız, ikinci dəfə qeydə alınmır |

Proqramın başqa yerlərində:

- Bir mağazanın pərakəndə alıcısının sifarişi yalnız həmin mağazanın anbarı ilə saxlanılır və onun üzrə pul yalnız orada qəbul edilir.
- Pərakəndə alıcının heç vaxt borcu olmur, ona görə ona [köhnə borc](old-debts.md) yazılmır.
- Pərakəndə qaimənin ödənişinə [ləğv](sales-documents.md#səhv-daxil-edilmiş-yazılışın-ləğvi) edilibsə, qaimə üzrə yenidən borc yaranır. Yeni ödənişi **Əsasında yarat > Ödəniş qəbzi** ilə, borcun tam məbləği qədər qeyd edin; hissə-hissə ödənişə imtina edilir.
- Belə satış ödənilməmiş qaldıqca **Hesabatlar > Debitor borcları** hesabatında və **Ödəniş qəbzləri** səhifəsinin **Günün yekunu** tabında onların sayı, məbləği və nömrələri göstərilir, hansı tarix seçilsə də. Günün yekununda kassa seçiləndə o mağazanın satışları qalır. Bəzi mağazalarla məhdudlaşdırılmış istifadəçi bu sətri görmür.

## Qaytarma: malı geri qəbul etmək və pulu qaytarmaq

**1. Malı geri qəbul etmək**

1. **Satış > Satış sənədləri** bəndini açıb alıcının qaiməsini açın. Onu nömrəsinə, tarixinə və anbarına görə tapın.
2. **Əsasında yarat** basıb **Qaytarma (kredit qaiməsi)** seçin.
3. Hər sətirdə qaytarılan miqdarı yazın. **Növ** seçimi yalnız `sales.credit_price` icazəsi olanda (Administrator və Mühasib) görünür; görünürsə, **Malın qaytarılması** seçin.
4. **Təsdiqlə** basın və sualı təsdiqləyin. Qaytarma saxlanılır və təsdiqlənir. Alıcıya pul qaytarılmalıdırsa və ödənişlərə baxmaq və pul qaytarmaq icazəniz varsa, **Pulu qaytar** pəncərəsi özü açılır. `sales.post` icazəsi olmadan formada yalnız **Yadda saxla** var; qaralamanı bu icazəsi olan istifadəçi təsdiqləyir.

**2. Pulu qaytarmaq**

1. **Pulu qaytar** pəncərəsi artıq açıqdır: 3-cü addıma keçin.
2. Pəncərə bağlanıbsa, qaytarmada **Pulu qaytar** basın. Və ya qaiməni açın: orada **Alıcıya qaytarılmalı:** və məbləğ göstərilir, eyni düymə də var.
3. **Üsul** alıcının ödədiyi üsulla açılır; lazım olsa dəyişin. Qaimədə həm nağd, həm də kart və ya bank pulu varsa, nağd pul qaytarılan məbləğə çatanda **Nağd**, çatmayanda isə ən çox ödənilən üsul (**Kart** və ya **Bank**) seçilir (`refundMethod.ts`).
4. Ekran soruşursa, **Kassa** seçin və **Məbləğ** xanasını yoxlayın. Xanada qaytarıla bilən məbləğ artıq yazılıb.
5. **Pulu qaytar** basın (burada Enter də işləyir). "Pulun qaytarılması qeydə alındı." görünür.

Qaytarma formasındakı **Təsdiqlə** və özü açılan pəncərə 0.1.16-dan sonrakı versiyadandır. 0.1.16-da **Yadda saxla**, sonra **Təsdiqlə**, daha sonra qaytarmada və ya qaimədə **Pulu qaytar** basın. 0.1.16-da **Üsul** alıcı kartla ödəyibsə də **Nağd** ilə açılır: alıcının ödədiyi üsulu seçin.

Kartla və ya bankla ödənilmiş pul eyni üsulla qaytarılır. Nağd alınandan artıq nağd qaytarmaq üçün `payments.reverse` lazımdır (Administrator və Mühasib). Qalan qaydalar [Alıcıya pul qaytarmaq](sales-documents.md#alıcıya-pul-qaytarmaq) bölməsindədir.

## Əlaqəli səhifələr

- [sales-documents.md](sales-documents.md), [several-shops.md](several-shops.md), [tills.md](tills.md)
