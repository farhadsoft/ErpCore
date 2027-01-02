# Kimə borcluyuq və təchizatçıya ödəniş

Addımlar `main`-dəki ekran kodundan oxunub. Bu səhifə üçün brauzerdə sınanmayıb. Azərbaycanca mətni ana dilli oxumayıb.

## Nə üçündür

Mal mədaxili şirkəti təchizatçıya borclu edir. Bu hissə həmin borcu saxlayır, onu kassadan və ya bankdan ödəməyə imkan verir və başlanğıc tarixində təchizatçılara olan köhnə borcları yazmağa imkan verir.

## Kim istifadə edə bilər

- Kimə borclu olduğunuzu görmək, ödəmək və ilkin borc yazmaq üçün şirkət bu gün ƏDV ödəyicisi **olmamalıdır**. Ödənişin tarixində və ya başlanğıc tarixində də olmamalıdır. Əks halda server `payments.supplier_debts_vat_payer` ilə rədd edir ("ƏDV ödəyicisi üçün təchizatçılara borc hələ burada aparılmır"). Ödənişlərin siyahısı və ləğvi rədd edilmir.
- Kimə borclu olduğunuzu görmək, ödəmək və başlanğıc borclarının siyahısı üçün: pulu çıxarmaq hüququ (`payments.out`) **və** maya dəyərini görmək hüququ (`inventory.cost.read`), çünki borc malın maya dəyərindən yığılır. Administratorda bütün hüquqlar var. Mühasibdə bu hüquqlar pulu çıxarmaq hüququ gələndən sonra yaradılan şirkətdədir (`StarterRoles.cs`). Anbar rolunda maya dəyəri hüququ var, `payments.out` yoxdur, ona görə istifadə edə bilməz.
- Ödənişi geri götürmək üçün: `payments.out` və `payments.reverse`.
- Ödənişlərin siyahısı üçün: `payments.out`.
- Başlanğıc borcu yazmaq və ya geri götürmək üçün: `payments.opening` (Administrator).
- Bir neçə mağaza ilə məhdudlaşdırılmış üzv hər marşrutda rədd edilir (`403 access.out_of_scope`).

## Borc nədir

- Təchizatçı göstərilən hər **təsdiqlənmiş mal mədaxili**. Məbləği sətirlərin maya dəyəridir.
- Yazılıbsa, təchizatçının **başlanğıc borcu**.
- Borc sayılmır: qaytarılmış satış, açılış qalığı və inventarizasiya.
- Təchizatçısız bütün mədaxillər birlikdə təchizatçısız tək sətir edir. Burada ödənilə bilməz.
- Ləğv edilmiş mədaxil borc deyil.

Ödəniş mədaxili göstərmir. Ən köhnə borcları əvvəl bağlayır: əvvəl başlanğıc borcu, sonra mədaxillər təsdiqlənmə ardıcıllığı ilə.

## Kimə borcluyuq

**Alış > Hesabatlar > Kimə borcluyuq.** `payments.out` və `inventory.cost.read` lazımdır.

1. Yuxarı sətir **Borcumuz** yekununu və təchizatçıların sayını göstərir.
2. Siyahı hər təchizatçı üçün **Təchizatçı**, **Mədaxil sayı** (ödənilməmiş), **Ən köhnə borc** (tarixi) və **Borc** göstərir. Ən köhnə borcu olan təchizatçı birincidir. Təchizatçısız sətir həmişə sonuncudur. **Təchizatçı axtar** siyahını daraldır.
3. Təchizatçını açın (iki dəfə klikləyin və ya Enter). Ad, telefon (tərəfdaşları oxumaq hüququnuz varsa), **Borcumuz**, borcun başladığı tarix və cədvəl görünür: **Mədaxil**, **Tarix**, **Mağaza**, **Borc**. İlkin borc birincidir.
4. Təchizatçının pəncərəsini bağlamaq üçün **Bağla** basın.

**Təchizatçısı göstərilməyən mal** sətri açılmır və burada ödənilmir.

ƏDV ödəyicisi siyahı əvəzinə izah mətni görür: borcda ƏDV hələ nəzərə alınmır.

API: `GET /api/payments/payables`, `GET /api/payments/payables/{supplierId}`.

## Təchizatçıya ödəniş

Dörd yerdən başlamaq olar:

- **Kimə borcluyuq:** təchizatçını seçin, sonra **Ödəniş et**.
- **Kimə borcluyuq** altında təchizatçının səhifəsi: **Ödəniş et**.
- Yenicə təsdiqlədiyiniz mal mədaxili: altında "<təchizatçı>: borcumuz", məbləğ və **Ödəniş et** dayanır. **Təsdiqlə** basın: **Təsdiqlə və bağla** mədaxili bağlayır. Bu yalnız `payments.out` və `inventory.cost.read` hüququ olana görünür, ƏDV ödəyicisində görünmür.
- **Pul vəsaitləri > Təchizatçılara ödənişlər:** **Ödəniş et** (Ins). Əvvəlcə kimə ödədiyiniz soruşulur: yalnız borclu olduğunuz təchizatçılar, hər birinin borcu ilə. Düymə maya dəyərini görmək hüququ olana görünür, ƏDV ödəyicisində görünmür.

**Təchizatçıya ödəniş** pəncərəsində:

1. Təchizatçını və borcu yoxlayın.
2. **Məbləğ** yazın və ya bütün borc üçün **Hamısı** basın.
3. **Haradan** xanasında **Kassa (nağd)** və ya **Bank** seçin. Nağd üçün pəncərə soruşanda **Mağaza** seçin.
4. **Tarix**i yoxlayın. Bu günlə başlayır.
5. Cədvələ baxın. Məbləğin hansı borcları bağladığını ən köhnədən göstərir: **Bağlanır** və ya **Qismən**, həmçinin **Qalan borc**. Nağd üçün kassada nə qədər var və nə qədər qalacağı da görünür.
6. **Yadda saxla** basın.

Nağd ödəniş proqrama görə kassada olandan çoxdursa, **Yadda saxla** əvvəlcə soruşur: **Kassada** olan pul, ödəniş və **Ödənişdən sonra** qalan məbləğ görünür. Hələ heç nə yazılmır. Sahibkar öz pulunu qoyubsa **Sahibkarın pulunu yaz** (ödəniş pəncərəsi dolu qalır, sonra yenidən **Yadda saxla** basın), ödənişi yazdığınız kimi saxlamaq üçün **Yenə də ödə**, məbləği və kassanı yoxlamaq üçün **Geri** seçin. Bank ödənişi soruşulmur; `payments.reverse` hüququ olmayan, mağazalarla məhdudlaşdırılmış istifadəçini isə server əvvəlki kimi rədd edir.

**Gözlənilən nəticə:** **Ödəniş qeydə alındı.** Pəncərə nömrəni (`TO` seriyası, məsələn TO/2026/0001), pulun getdiyi borcları, **Qalan borc**u və nağd üçün **Kassada qaldı** göstərir.

Pəncərədə işçi və qeyd xanası yoxdur. API hər ikisini qəbul edir: `POST /api/payments/supplier-payments`.

Serverin tətbiq etdiyi qaydalar:

- Tarix şirkətin bu günündən sonra ola bilməz. Kassanın (nağd) və ya şirkətin (bank) başlanğıc tarixindən əvvəl və bağlı dövrdə ola bilməz.
- Məbləğ sıfırdan böyükdür və indiki borcdan çox deyil. Ödənişin tarixindəki borcdan və hər sonrakı ödənişin günündəki borcdan da çox ola bilməz. Pəncərə nə qədər sığdığını deyir və həmin məbləğlə **… yaz** düyməsini göstərir.
- Pəncərə açıq ikən borc dəyişibsə, heç nə yazılmır. Pəncərə borcu yenidən oxuyur: yoxlayın və yenidən ödəyin.
- Serverdən cavab gəlməyibsə, təkrar cəhddən əvvəl siyahını yoxlayın. Açıq ekrandan eyni ödəniş yenidən göndərilsə, iki dəfə ödənilmir.
- Artıq mal alınmayan təchizatçıya da ödəmək olar.

## Ödənişin ləğvi

**Pul vəsaitləri > Təchizatçılara ödənişlər.** `payments.out` və `payments.reverse` lazımdır.

1. Ödənişi seçin.
2. **Ödənişi ləğv et** basın.
3. **Ləğvin tarixi** sahəsini yoxlayın (ödənişin tarixi ilə başlayır) və **Səbəb** yazın (1-dən 500-ə qədər simvol, bir sətir).
4. **Ödənişi ləğv et** basın.

**Gözlənilən nəticə:** eyni nömrəli və əks məbləğli ikinci sətir. Borc və pul geri qayıdır.

- Hələ jurnala yazılmamış ödəniş ləğv edilmir: gözləyin və ya **Hesabatlar > Jurnala yazılmayan əməliyyatlar** altında yenidən cəhd edin.
- Tarix ödənişin tarixindən əvvəl və bu gündən sonra ola bilməz.
- Jurnal bu yazılışın əksini yazmır: ödənişi burada ləğv edin.

API: `POST /api/payments/supplier-payments/{id}/reverse`.

## Ödənişlərin siyahısı

**Pul vəsaitləri > Təchizatçılara ödənişlər.** `payments.out` lazımdır.

Siyahı **Bu ay** ilə açılır; dövrü yuxarıda dəyişin. Sütunlar: **Nömrə**, **Tarix**, **Təchizatçı**, **Haradan** (nağd üçün mağaza ilə), **Məbləğ**, **Vəziyyət**. Vəziyyət yazılışın jurnalda olub-olmadığını deyir: **Təsdiqlənib**, **Hələ jurnalda deyil** və ya **Jurnala yazılmayıb**, həm də ləğvləri göstərir. Bir dəfəyə 50 sətir göstərilir, ən yenisi birinci; qalanlarını siyahının altındakı oxlar gətirir.

Siyahının üstündəki **Ödəniş üsulu** yalnız nağd və ya yalnız bank ödənişlərini göstərir. Sətirlərin altında **Nağd, bütün dövr**, **Bank, bütün dövr** və **Cəmi, bütün dövr** durur: ekrandakıların yox, dövrün bütün ödənişləri, ləğvlər çıxılmaqla. Jurnalı oxumaq icazəsi olanda cəmin yanındakı **hesab kartı** hesabı həmin dövr üçün açır.

Bu günün nağd ödənişləri **Pul vəsaitləri > Kassa** altında həmin kassanın günündə **Təchizatçılara ödənilən** kimi də görünür.

API: `GET /api/payments/supplier-payments` (`from`, `to`, `supplierId`, `method`; səhifələr üçün `limit` 1-500 və `cursor`, növbəti səhifə `Next-Cursor` başlığındadır). `GET /api/payments/supplier-payments/totals` eyni filtrlərlə bütün dövrü üsullar üzrə cəmləyir.

## Təchizatçılara ilkin borclar

Şirkətin başlanğıc tarixində artıq olan borcu.

**Pul vəsaitləri > Başlanğıc pul və borclar**, **Təchizatçılara borcumuz** hissəsi. Başlanğıc tarixi qoyulubsa və `payments.out` ilə `inventory.cost.read` hüququnuz varsa görünür. Yazmaq və ya ləğv üçün `payments.opening`, təchizatçı seçmək üçün `parties.read` də lazımdır.

1. **Təchizatçı** seçin və **Məbləğ** yazın.
2. Başqa təchizatçılar üçün **+ Təchizatçı əlavə et** basın (100-ə qədər).
3. **Yadda saxla** basın. Ya bütün sətirlər yazılır, ya heç biri.

**Gözlənilən nəticə:** hər təchizatçı **Borc**, **Ödənilib** və **Qalıq** ilə siyahıda görünür, qalığın cəmi yuxarıdadır. Tam ödənilmiş borc sonda durur və **Tam ödənilib** yazılır. Rədd edilən sətir göstərilir: "Sətir 2: …".

Geri götürmək üçün yanındakı **Ləğv et** basın, səbəbi yazın və **Ləğv et** basın. Düymə borc jurnala yazılandan sonra görünür, ödənişi olan borcda isə sönülüdür.

- Təchizatçının bir ilkin borcu olur.
- Yalnız aktiv təchizatçı üçün.
- Başlanğıc tarixi bağlı dövrdədirsə, yazmaq və ləğv rədd edilir.
- İlkin borca ödəniş gedibsə, başqa borclar onu örtsə belə, borc ləğv edilmir: əvvəl ödənişi ləğv edin.
- **Borc** yazıldığı kimi qalır. **Ödənilib** təchizatçıya ödənişlərin ondan bağladığı məbləğdir: ilkin borc mədaxillərdən əvvəl ödənilir. **Qalıq** yerdə qalandır.
- İlkin borc durarkən başlanğıc tarixi dəyişdirilə bilməz.
- ƏDV ödəyicisi hələ ilkin borc yaza bilmir.

Çoxlu təchizatçı üçün borcları fayldan yükləyin: həmin hissədə **Təchizatçılara borcları fayldan yüklə** basın (bəzi mağazalarla məhdud üzv görmür). Addımlar [müştəri borclarında](old-debts.md#borcları-fayldan-yükləmək) olduğu kimidir. Sətirdə **Təchizatçı** və ya **VÖEN** və **Məbləğ** olur. Təchizatçının sətirləri toplanır və hər təchizatçıya bir borc yazılır; sənəd nömrələri və tarixləri saxlanmır, sütunlar cədvəlində də bu yazılır. Sütunlar üçün seçdikləriniz müştəri borcları faylından ayrıca yadda qalır. Borcları bir neçə fayla bölsəniz, bir təchizatçının bütün sətirləri eyni faylda olmalıdır: borcu artıq yazılmış təchizatçı qəbul edilmir. Proqramda olmayan təchizatçıların sayı bir sətirdə yazılır; yanındakı **Təchizatçıları fayldan yüklə** (`parties.write` icazəsi) onları həmin fayldan əlavə edir (bir təchizatçının bütün sətirləri üçün bir kart) və borc faylı yenidən yoxlanır.

API: `POST` və `GET /api/payments/supplier-opening-debts`, `POST …/{id}/reverse`.

## Mühasibatda nə baş verir

- Ödəniş: təchizatçı borcları hesabı debet, kassa (nağd) və ya bank kredit.
- İlkin borc: açılış qalıqları (`000`; Alman planında `9000`) debet, təchizatçı borcları hesabı kredit. `000` hesabı mühasibin təsdiqini gözləyir: ondan əvvəl həqiqi şirkət məlumatı yazmayın. Bax: [Hesablarda başlanğıc pul](posting-reference.md#başlanğıc-pul).
- Təchizatçı borcları hesabı hər mal mədaxilinin yazdığı hesabdır (rol `grni`): Azərbaycan planında **531**, Polşa planında **300**, Ukrayna planında **631**, Alman planında **1610** (`templates/charts-of-accounts/`).

## Ekranda necə yoxlamalı

ƏDV ödəyicisi olmayan və başlanğıc tarixi qoyulmuş sınaq şirkəti götürün və Administrator kimi daxil olun. Məbləğlər nümunədir.

1. **Anbar > Sənədlər > Mədaxil:** borcu olmayan təchizatçı, bir mal, miqdar 10, maya dəyəri 10,00 seçin. **Təsdiqlə** basın. Gözlənilən: mədaxilin altında təchizatçının adı, "borcumuz" 100,00 və **Ödəniş et**.
2. **Ödəniş et** basın, 40 yazın, **Bank** seçin, **Yadda saxla** basın. Gözlənilən: **Ödəniş qeydə alındı.**, `TO` nömrəsi, **Qalan borc** 60,00.
3. **Alış > Hesabatlar > Kimə borcluyuq:** gözlənilən: təchizatçı, **Borc** 60,00.
4. **Pul vəsaitləri > Təchizatçılara ödənişlər:** ödənişi seçin, **Ödənişi ləğv et**, səbəb yazın, **Ödənişi ləğv et**. Gözlənilən: -40,00 olan ikinci sətir, **Kimə borcluyuq** ekranında yenidən 100,00.
5. **Pul vəsaitləri > Başlanğıc pul və borclar:** **Təchizatçılara borcumuz** hissəsində başqa təchizatçıya 50,00 yazıb **Yadda saxla** basın. Gözlənilən: sətir görünür və **Kimə borcluyuq** həmin təchizatçını 50,00 ilə göstərir. Bu addım üçün `payments.opening` və `parties.read` lazımdır.

## Hələ hazır deyil

- Bir mədaxili göstərən ödəniş. Çap olunan qəbz.
- ƏDV ödəyicisi: daxil olan ƏDV üçün hələ yer yoxdur.
- Borcu ödənilmiş mədaxilin ləğvi: əvvəlcə ödənişi geri götürün ([səhv mədaxilin ləğvi](cancel-goods-receipt.md)).

## Mənbələr

PR #1354-dən sonrakı `main` (`b9638c76`). Ekranlar: `payables/Payables.tsx`, `payables/PaySupplierDialog.tsx`, `payables/PayAfterReceipt.tsx`, `payables/SupplierPayments.tsx`, `payables/OpeningSupplierDebts.tsx`, `tills/OpeningMoney.tsx`, `navigation.ts`, `locales/az.json`. Server: `SupplierPaymentEndpoints.cs`, `SupplierPaymentService.cs`, `SupplierOpeningDebtService.cs`, `SupplierDebts.cs`, `PostingRules.cs`, `SupplierReceiptQuery.cs`. Testlər: `Payables.test.tsx`, `PaySupplierDialog.test.tsx`, `PayAfterReceipt.test.tsx`, `SupplierPayments.test.tsx`, `OpeningSupplierDebts.test.tsx`, `SupplierPaymentTests.cs`, `SupplierPaymentLedgerTests.cs`, `SupplierPaymentMigrationTests.cs`.
