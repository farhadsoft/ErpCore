# Müxabirləşmələr arayışı (mühasib üçün)

## Məqsəd

Azərbaycandakı şirkətdə hər sənədin hansı jurnal yazılışını yaratdığı: hesablar, məbləğlər, tarix və əks yazılış. Səhifə kodun bu gün nə etdiyini təsvir edir. Bu, mühasibat məsləhəti deyil.

Azərbaycan hesablar planı sadələşdirilmiş müvəqqəti variantdır və "draft – needs accountant review" (mühasib yoxlamalıdır) kimi qeyd olunub (`templates/charts-of-accounts/az.json`). Hesablara güvənməzdən əvvəl onları yoxlayın.

## İlk sənəddən əvvəl

- Plan şirkətin ilk yazılışında, şirkətin ölkəsinə görə yüklənir. Əvvəl əlavə etdiyiniz hesablar saxlanılır ([hesablar planı](chart-of-accounts.md#hesab-əlavə-etmək)).
- Hesab adları Maliyyə Nazirliyinin 09.12.2019 tarixli Q-15 qaydalarında olduğu kimi azərbaycanca saxlanılır, ona görə bütün ekranlarda azərbaycanca görünür. İngiliscə ad almış şirkətdə adlar növbəti jurnala yazılışda bir dəfə dəyişdirilir; yeni yazılış olana qədər ingiliscə qalır.
- Yazılış şirkətin əsas valyutasında aparılır. Başqa valyutadakı sənəd rədd edilir.
- Yazılış sənədlə eyni anda deyil, bir az sonra yaranır. Rədd edilən yazılış **Hesabatlar > Jurnala yazılmayan əməliyyatlar** siyahısında görünür. Sənəd təsdiqlənmiş qalır. Səbəb aradan qaldırıldıqdan sonra orada **Hamısını təkrar et** düyməsini basın; yalnız birini təkrar etmək API ilədir: `POST /api/ledger/posting-failures/{id}/retry`.

## Hesablar

| Yazılış rolu | Hesab | Ekrandakı ad | İngiliscə adı |
|---|---|---|---|
| `receivables` | 211 | Alıcılar və sifarişçilərin qısamüddətli debitor borcları | Settlements with customers |
| `revenue_goods`, `revenue_services` | 601 | Satış | Sales revenue |
| `vat_output` | 521 | Vergi öhdəlikləri | Tax liabilities |
| `cogs` | 701 | Satışın maya dəyəri üzrə xərclər | Cost of sales |
| `inventory` | 205 | Mallar | Goods |
| `stock_count_gain` | 611 | Sair əməliyyat gəlirləri | Other operating income |
| `stock_count_loss` | 731 | Sair əməliyyat xərcləri | Other operating expenses |
| `expense_transport` | 711 | Kommersiya xərcləri | Commercial expenses |
| `expense_other` | 721 | İnzibati xərclər | Administrative expenses |
| `grni` (qəbul edilmiş, qaiməsi olmayan mal) | 531 | Malsatan və podratçılara qısamüddətli kreditor borcları | Short-term payables to suppliers and contractors |
| `cash` | 221 | Kassa | Cash |
| `bank` | 223 | Bank hesablaşma hesabları | Bank settlement accounts |
| `opening_balance` | 000 | İlkin qalıqlar (köməkçi) | Opening balances (auxiliary) (`templates/charts-of-accounts/az.json`) |
| `customer_advances` | 543 | Alınmış qısamüddətli avanslar | Short-term advances received (mühasib təsdiqləməlidir) |

Şirkət rolu başqa hesaba yönəldə bilər (`PUT /api/ledger/roles/{role}`, `ledger.manage` icazəsi). Artıq yaranmış yazılışlar dəyişmir.

## Satış qaiməsi

Tarix: qaimənin **verilmə tarixi**. Təsvir (yeni yazılışlar): Azərbaycan şirkəti üçün `Satış qaiməsi {nömrə}`, digər ölkələrdə `Sales invoice {nömrə}`. Artıq jurnalda olan yazılışlar öz mətnini saxlayır.

| Debet | Kredit | Məbləğ |
|---|---|---|
| 211 | | Yekun məbləğ |
| | 601 | Endirimdən sonra ƏDV-siz cəmi (mal və xidmət) |
| | 521 | ƏDV. ƏDV sıfırdırsa sətir olmur |
| 701 | | Buraxılan malın maya dəyəri (təsdiqlənmə anındakı orta maya) |
| | 205 | Eyni maya dəyəri |

Maya sətirləri yalnız maya dəyəri sıfır olmayan mallar üçün yaranır. Maya dəyəri sıfırdan kiçik olduqda (buna mənfi qalıq və ya yuvarlaqlaşdırma səbəb ola bilər) iki maya sətri əks tərəflərə yazılır; mədaxil və məxaric üçün də belədir. Xidmətlərdə yoxdur. Eyni hesab və tərəf üzrə sətirlər toplanır.

Nümunə (uydurma rəqəmlər): 100 AZN qiymətlə 10 vahid, üstəgəl 18% ƏDV, orta maya vahidə 60 AZN. Dt 211 1 180; Kt 601 1 000; Kt 521 180; Dt 701 600; Kt 205 600.

## Kredit qaiməsi

Tarix: kredit qaiməsinin **verilmə tarixi**. Təsvir: `Kredit qaiməsi {nömrə}` (Azərbaycan), `Sales credit note {nömrə}` (digər ölkələr). Qaimə yazılışının tərəfləri dəyişdirilmiş formasıdır, yalnız qaytarılan (azaldılan) məbləğlər üçün.

| Debet | Kredit | Məbləğ |
|---|---|---|
| | 211 | Azaldılan yekun məbləğ |
| 601 | | ƏDV-siz azaldılan cəmi |
| 521 | | Azaldılan ƏDV. Sıfırdırsa sətir olmur |
| 205 | | Qaytarılan mal, qaimədə buraxıldığı maya dəyəri ilə |
| | 701 | Eyni maya dəyəri |

Qiymət dəyişikliyi üzrə kredit qaiməsi anbarı hərəkət etdirmir, ona görə 205 və 701 sətirləri olmur.

## Ödəniş

Tarix: **ödəniş tarixi**. Təsvir: Azərbaycanda `Ödəniş, qaimə {qaimə nömrəsi} (nağd)`, `(kart)` və ya `(bank)`, digər ölkələrdə `Payment, invoice {qaimə nömrəsi} (cash)`, `(card)` və ya `(bank)`. Alıcıya qaytarılmış pul eyni qayda ilə yazılır: `Pul qaytarılması, qaimə {qaimə nömrəsi} (nağd)` / `Money returned, invoice {qaimə nömrəsi} (cash)`. Geri alınmış ödənişin və ya qaytarmanın yazılışı `Storno: {köhnə mətn}` / `Reversal: {köhnə mətn}` olur (köhnə mətn daxili identifikator idisə, yalnız `Storno` / `Reversal`). Qaimə nömrəsi oxuna bilmirsə, mətn onsuz yazılır: `Ödəniş (nağd)` / `Payment (cash)`. Ödənişin daxili identifikatoru artıq yazılmır.

| Üsul | Debet | Kredit | Məbləğ |
|---|---|---|---|
| **Nağd** | 221 | 211 | Ödənilən məbləğ |
| **Bank** | 223 | 211 | Ödənilən məbləğ |
| **Kart** | 223 | 211 | Ödənilən məbləğ (kart bank hesabına gedir) |
| **Qaytarılan pul, nağd** | 211 | 221 | Qaytarılan məbləğ |
| **Qaytarılan pul, kart və ya bank** | 211 | 223 | Qaytarılan məbləğ |
| **Ödənişin və ya qaytarmanın əks yazılışı** | İlkin yazılışın kredit hesabı | İlkin yazılışın debet hesabı | İlkin məbləğ |

Ödəniş bir təsdiqlənmiş satış qaiməsinə yazılır və ödənilməli qalıqdan çox ola bilməz. Ödəniş dəyişdirilmir. Səhvən qeyd edilmiş ödənişin əks yazılışı **Satış > Ödəniş qəbzləri** siyahısında **Əks yazılış et** düyməsi ilə edilir (`payments.reverse` icazəsi; API: `POST /api/payments/payments/{id}/reverse`), verdiyiniz tarixlə: eyni hesablar və məbləğ, debet və kredit yerləri dəyişmiş. Alıcıya qaytarılmış pulun da əks yazılışı eyni qayda ilə edilir (`POST /api/payments/refunds/{id}/reverse`).

## Müştəri sifarişi üzrə avans

[Müştəri sifarişində](sales-documents.md#müştəri-sifarişi-üzrə-pul) və ya API ilə (`POST /api/payments/orders/{orderId}/advances`) qeyd edilir, yalnız ƏDV ödəyicisi olmayan şirkət üçün. Tarix: pulun qeyd edildiyi gün, şirkətinizin saat qurşağı üzrə. Təsvir: Azərbaycanda `Alınmış avans (nağd)`, `(kart)` və ya `(bank)`, digər ölkələrdə `Advance received (cash)`, `(card)` və ya `(bank)`; qaytarılan pul eyni qayda ilə `Avansın qaytarılması` / `Advance given back` yazılır.

| Əməliyyat | Debet | Kredit | Məbləğ |
|---|---|---|---|
| **Qəbul, nağd** | 221 | 543 | Qəbul edilən məbləğ |
| **Qəbul, kart və ya bank** | 223 | 543 | Qəbul edilən məbləğ |
| **Qaytarma, nağd** | 543 | 221 | Qaytarılan məbləğ |
| **Qaytarma, kart və ya bank** | 543 | 223 | Qaytarılan məbləğ |
| **Hər ikisinin geri alınması** | İlkin yazılışın kredit hesabı | İlkin yazılışın debet hesabı | İlkin məbləğ |
| **Sifarişin qaiməsində istifadə** | 543 | 211 | Qaimənin istifadə etdiyi məbləğ |
| **Qaimədən geri alınma** | 211 | 543 | İstifadə olunmuş məbləğ |

- Sifariş üzrə pul gəlir deyil: sifarişin qaiməsi onu istifadə edənədək 543 hesabında qalır.
- Sifarişin qaiməsi təsdiqlənəndə pul özü istifadə olunur: qaimənin satdığı sifariş malları üçün, sifarişdəki qiymətdən və saxlanılan məbləğdən çox olmamaqla. Qaimənin qalanı 211 hesabında borc qalır. Yazılışın tarixi qaimənin tarixidir; sifarişin pulu daha gec qeyd edilibsə, həmin son tarixdir.
- Səhvən istifadə olunmuş məbləğ sifarişə geri alınır (`POST /api/payments/advance-applications/{id}/reverse`), geri alındığı günün tarixi ilə, istifadə olunduğu gün daha sonradırsa, o günün tarixi ilə. Bundan sonra qaimə üzrə borc yaranır və adi qayda ilə ödənilir.
- Hesablar planında `customer_advances` rolunun hesabı yoxdursa, pul qəbul edilmir (`409 ledger.role_unmapped`): əvvəlcə rolu təyin edin. Artıq saxlanılan pulu qaytarmaq olur.

## Alıcının əvvəlki borcu

Şirkət ErpCore-da pulu uçota almağa başladığı gün alıcının artıq olan borcu. **Onu hələ daxil etmək olmur:** mühasibat hissəsi hazırdır, ekran və API sonra gələcək. Yazılışın tarixi: **pul uçotunun başlanğıc tarixi**. Təsvir: Azərbaycanda `İlkin borc {köhnə sənədin nömrəsi}`, digər ölkələrdə `Opening debt {köhnə sənədin nömrəsi}`.

| Debet | Kredit | Məbləğ |
|---|---|---|
| 211 | | Ödənilməmiş məbləğ |
| | 000 | Eyni məbləğ |

Gəlir hesabına yox, ilkin qalıqlar hesabına qarşı yazılır. Səhvən daxil edilmiş borc eyni hesablar və məbləğlə, debet və kredit yerləri dəyişdirilməklə, ilkin yazılışın tarixi ilə geri alınır. Jurnal hər iki yazılışın əllə storno edilməsinə icazə vermir.

## Xərc

**Pul vəsaitləri > Xərclər** bəndində yazılır ([xərclər](expenses.md)). Tarix: **xərcin tarixi**. Təsvir: Azərbaycanda `Xərc {nömrə} (icarə)`, digər ölkələrdə `Expense {nömrə} (rent)`, mötərizədə kateqoriyanın adı; şirkətin əlavə etdiyi maddə `expense_other` roluna yazılır və `other` sözü ilə göstərilir; şərh jurnala yazılmır.

| Kateqoriya | Debet | Kredit | Məbləğ |
|---|---|---|---|
| **Nəqliyyat** | 711 | 221 (nağd) və ya 223 (bank) | Xərclənən məbləğ, ƏDV daxil |
| **İcarə, əməkhaqqı, kommunal, digər** | 721 | 221 (nağd) və ya 223 (bank) | Xərclənən məbləğ, ƏDV daxil |
| **Xərcin əks yazılışı** | İlkin yazılışın kredit hesabı | İlkin yazılışın debet hesabı | İlkin məbləğ |

- Ukraynada hesablar 93 (nəqliyyat) və 92-dir (qalanları). Polşa və Almaniya planlarında bu iki rolun hesabı yoxdur: administrator `expense_transport` və `expense_other` rollarını təyin edənə qədər hər xərc **Hesabatlar > Jurnala yazılmayan əməliyyatlar** siyahısında görünür, sonra təkrar cəhd onu jurnala yazır.
- Jurnalında yazılış olan şirkət hesabı və onun rolunu ilk xərclə alır. Həmin kodlu hesab artıq varsa, heç nə əlavə olunmur: rolu özünüz təyin edin.
- Jurnala yazılmış xərcin əks yazılışı xərclər siyahısında **Əks yazılış et** ilə edilir, həmin yazılışın öz hesabları ilə.

## Başlanğıc pul

**Pul vəsaitləri > Başlanğıc pul** bəndində bir dəfə yazılır ([kassa](tills.md)). Tarix: **kassanın başladığı gün**, bank üçün şirkətin başlanğıc tarixi. Təsvir: Azərbaycanda `Kassanın ilkin qalığı` və ya `Bankın ilkin qalığı`, digər ölkələrdə `Opening cash` və ya `Opening bank balance`.

| Rəqəm | Debet | Kredit | Məbləğ |
|---|---|---|---|
| **Kassanın nağd pulu** | 221 | 000 | Həmin günün əvvəlində olan nağd pul |
| **Bank** | 223 | 000 | Bank çıxarışındakı rəqəm |
| **Əks yazılış** | İlkin yazılışın kredit hesabı | İlkin yazılışın debet hesabı | İlkin məbləğ, ilkin yazılışın tarixi ilə |

- Sıfır rəqəmi yazılış yaratmır.
- Qarşı tərəf `opening_balance` roludur. Planda onun hesabı yoxdursa (Polşa planı), administrator rolu təyin edənə qədər rəqəm **Hesabatlar > Jurnala yazılmayan əməliyyatlar** siyahısında görünür, sonra təkrar cəhd onu jurnala yazır.
- Bütün kassaların nağd pulu 221 hesabının qalığına bərabərdir; fərq yalnız hələ jurnala yazılmamış puldan yarana bilər.

## Əl ilə anbar mədaxili və məxarici

Bunlar **Anbar > Mədaxil** və **Anbar > Məxaric** sənədləridir. Tarix: məxaric **təsdiqlədiyiniz** günü alır (şirkətinizin saat qurşağı üzrə), onu seçmək olmur. Mədaxil formadakı **Tarix**i alır: əvvəlki gün seçməsəniz, bu gün ([məhdudiyyətlər](stock-documents.md#mədaxilin-tarixi)). Təsvir: Azərbaycanda `Mal mədaxili` və ya `Mal məxarici`, digər ölkələrdə `Stock receipt` və ya `Stock issue`; hər sətir üçün ayrıca yazılış.

| Sənəd | Debet | Kredit | Məbləğ |
|---|---|---|---|
| Mədaxil | 205 | 531 | Miqdar × daxil edilən ƏDV-siz vahid maya |
| Məxaric | 701 | 205 | Miqdar × orta maya |

Maya dəyəri sıfır olan hərəkət yazılış yaratmır. Mədaxildə alış ƏDV-si uçota alınmır və təchizatçı göstərilmir. Proqramda heç nə 531 hesabını sonradan bağlamır: alış qaimələri və təchizatçıya ödəniş yoxdur.

Satış qaiməsi və kredit qaiməsinin yaratdığı anbar hərəkətləri ayrıca yazılış yaratmır: onların mayası həmin sənədin yazılışındadır.

## İnventarizasiya

**Anbar > İnventarizasiya**, inventarizasiya təsdiqlənəndə. Fərqi olan hər məhsul üçün bir yazılış. Tarix: inventarizasiyanın təsdiqləndiyi gün, şirkətinizin saat qurşağı üzrə. Təsvir: Azərbaycanda `İnventarizasiya: artıq` və ya `İnventarizasiya: əskik`, digər ölkələrdə `Stock count surplus` və ya `Stock count shortage`.

| Fərq | Debet | Kredit | Məbləğ |
|---|---|---|---|
| Artıq (anbarın dəyəri artır) | 205 | 611 | Fərqin dəyəri |
| Əskik (anbarın dəyəri azalır) | 731 | 205 | Fərqin dəyəri |

- Tərəf anbar **dəyərinin** dəyişməsinə görə seçilir. Mənfi qalığa icazə veriləndə inventarizasiya miqdarı azalda, dəyəri isə artıra bilər.
- Maya dəyəri 0 olan sətir yazılış yaratmır.
- İlkin qalığı daxil etmək üçün inventarizasiyadan istifadə etməyin: artıq qalan hissə gəlirə yazılır.
- Bu imkan əlavə edilməzdən əvvəl təsdiqlənmiş inventarizasiyalar jurnala heç vaxt yazılmır.
- Hesablar planı artıq olan şirkətə iki yeni hesab əlavə olunmur. Administrator onları yaradıb iki rolu təyin edənə qədər hər inventarizasiya sətri **Hesabatlar > Jurnala yazılmayan əməliyyatlar** siyahısında görünür ([addımlar, ingiliscə](../../user-guide/ledger.md#count-differences-for-a-company-that-already-has-a-chart)). Başqa səbəbdən rədd edilən inventarizasiya da həmin siyahıda görünür.
- Yeniləmədən sonra təsdiqlənmiş inventarizasiya «jurnalda yoxdur» rəqəmində qalırsa və siyahıda heç nə yoxdursa, administratora deyin: səbəb server jurnalındadır (log).

## İlkin qalıq

İlkin qalıq (`opening-stock.md`) hər sətir üçün bir yazılış yaradır, tarixi `asOf` tarixidir: debet 205 (Ukrayna: 281), kredit 000. Sətrin məbləği miqdar × vahid maya. 000 hesabı mövcud hesablar planına ilk ilkin qalıqda əlavə olunur. Yalnız AZ və UA şirkətləri təsdiqləyə bilər. Mənbə: `PostingRules.cs`, `ledger.opening_not_reversible`.

## Əks yazılış

- Yalnız API ilə: `POST /api/ledger/entries/{id}/reverse`, gövdə `{ "date": "yyyy-MM-dd" }`, `ledger.manage` icazəsi.
- **Verdiyiniz tarixlə** yeni yazılış yaranır: eyni hesablar və məbləğlər, debet və kredit yerləri dəyişmiş. Təsvir: Azərbaycanda `Storno: {köhnə mətn}`, digər ölkələrdə `Reversal: {köhnə mətn}` (ən çoxu 200 simvol). Köhnə mətn yalnız daxili identifikator idisə (köhnə əks yazılış), mətn sadəcə `Storno` / `Reversal` olur. İlkin yazılış qalır.
- İlkin qalıq yazılışı əl ilə əks yazılışla geri qaytarılmır (`409 ledger.opening_not_reversible`). Əvəzinə ilkin qalıq sənədini ləğv edin.
- Bir yazılışa bir dəfə əks yazılış edilir. İkinci cəhd rədd edilir. Əks yazılış özü ayrıca yazılışdır və ona da əks yazılış etmək olar.
- Tarix ilkin yazılışın tarixindən əvvəl ola bilməz (`409 ledger.reverse_date_early`), həmin tarixlə şirkətin vaxt qurşağında bu gündən hansı gecdirsə, ondan sonra da ola bilməz (`400 ledger.reverse_date_future`).
- Ödənişin, pul qaytarmanın, xərcin, avansın, başlanğıc pulun və onların geri alınmasının yazılışına burada əks yazılış edilmir (`409`): ödənişin, qaytarmanın, xərcin, avansın və ya başlanğıc rəqəmin özünü geri alın.
- **Yalnız jurnal dəyişir.** Qaimə və ya kredit qaiməsi təsdiqlənmiş qalır, anbar hərəkət etmir, qaimə üzrə borc dəyişmir.
- Əl ilə anbar sənədinin hər sətri ayrıca yazılışdır, ona görə hər birinə ayrıca əks yazılış edilir.

## Yazılış yaratmayanlar

- **Anbarlar arası yerdəyişmə.** Yazılış yoxdur, mal əvvəl göndərilib sonra qəbul ediləndə də. Yeganə istisna yolda olan malın zərər kimi yazılmasıdır: Dt 701, Kt 205, malın göndərildiyi maya dəyəri ilə.
- **Müştəri sifarişləri** və təsdiqlənməmiş qaralamalar.
- **Alış:** alış sənədləri, təchizatçı sifarişləri, qaytarmaları, təchizatçıya ödənişlər və alış ƏDV-si hələ hazırlanmayıb.
- Kassa orderləri və bank çıxarışları hazırlanmayıb. Müştəri ödənişi qaimədən, xərc isə **Pul vəsaitləri > Xərclər** bəndindən qeyd edilir.
- **Əl ilə jurnal yazılışı** və **hesabların ilkin qalıqları:** daxil etmək üçün ekran və ya API yoxdur. Başlanğıc nağd pulun və bank pulunun ([kassa](tills.md)), malların ilkin qalığının isə ([İlkin qalıqlar](opening-stock.md)) öz ekranı var.

## Harada yoxlamaq olar

- Təsdiqlənmiş qaimə və ya kredit qaiməsi: **Hərəkətlər** basın və **Mühasibat yazılışları** bölməsinə baxın. Ödənişlər orada göstərilmir.
- **Hesabatlar > Hesab kartı** və **Hesabatlar > Dövriyyə-qalıq cədvəli** (`ledger.read`).

## Tərtibatçılar üçün

Qaydalar: `src/Modules/Ledger/ErpCore.Modules.Ledger/Application/PostingRules.cs`. Əks yazılış: `Domain/JournalEntry.cs`, `Endpoints/LedgerEndpoints.cs`. Anbar hərəkəti növləri: `src/Modules/Inventory/ErpCore.Modules.Inventory/Infrastructure/StockPostingService.cs`.
