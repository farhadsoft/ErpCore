# Səhv mədaxilin ləğvi

> **0.1.11 versiyasından.** Ekranda mədaxildəki **Sənədi ləğv et** düyməsidir, server marşrutu `POST /api/inventory/receipts/{id}/cancel`. Brauzerdə yoxlanmayıb: bu səhifə koddan və testlərdən oxunub. Azərbaycan mətni ana dilində oxunmayıb.

## Məqsəd

Səhv keçirilmiş mədaxili ləğv etmək: yanlış təchizatçı, yanlış qiymət və ya iki dəfə daxil edilmiş sənəd. Sonra düzgün sənədi daxil etmək.

Heç nə silinmir və dəyişdirilmir. Mədaxil siyahıda qalır; kimin, nə vaxt və niyə ləğv etdiyi saxlanılır. Server əks anbar hərəkətləri və əks jurnal yazılışları yaradır. Hamısının tarixi bu gündür. Mədaxilin öz yazılışları dəyişmir və işarələnmir.

## Vəziyyət

| Hissə | Vəziyyət |
|---|---|
| Serverdə ləğv (`POST /api/inventory/receipts/{id}/cancel`) | HAZIRDIR (`StockDocumentService.cs`, testlər `ReceiptCancelTests.cs`, `CancelReceiptCostingTests.cs`) |
| Keçirilmiş mədaxildə **Sənədi ləğv et** düyməsi və pəncərə (`inventory/CancelReceipt.tsx`, test `cancelReceipt.test.tsx`) | Kodda və testlərdə HAZIRDIR; brauzerdə yoxlanmayıb |
| Əvvəlcə təchizatçı ödənişinin ləğvi | HAZIRDIR: **Pul vəsaitləri > Təchizatçılara ödənişlər**, bax [supplier-payments.md](supplier-payments.md) |

## Kim edə bilər

- `inventory.receipt.cancel` icazəsi yalnız Administratorda var (`InventoryPermissions.cs`). Bir neçə mağaza ilə məhdudlaşdırılmış üzv 403 `access.out_of_scope` alır.
- Sənəd **keçirilmiş mədaxil** olmalıdır. Məxaric, yerdəyişmə və ilkin qalıq sənədi `inventory.cancel_not_receipt` ilə rədd edilir. İnventarizasiya və satışdan qaytarmanın anbar sənədi başlığı yoxdur, ona görə marşrut 404 `inventory.not_found` cavabı verir.

## Mədaxili ekranda ləğv etmək

`inventory.receipt.cancel` icazəsi lazımdır. İcazə yoxdursa, düymə göstərilmir (`CancelReceipt.tsx`).

1. **Anbar > Mədaxil** açın və keçirilmiş mədaxili açın.
2. **Sənədi ləğv et** basın. Düymə yalnız keçirilmiş və hələ ləğv edilməmiş mədaxildə görünür.
3. **Sənəd ləğv edilsin?** pəncərəsi mədaxilin nömrəsini, təchizatçını və tarixi göstərir; maya dəyərini görə bilirsinizsə, yekunu da. Siyahıda bunlar var:
   - hər məhsul və onun nə qədərinin **anbardan çıxacağı**;
   - təchizatçıya **borcumuz** yekun qədər **azalacaq** (yalnız mədaxilin təchizatçısı varsa və maya dəyərini görürsünüzsə);
   - "Sənəd silinmir, «Ləğv edilib» işarəsi ilə qalır."
4. **Səbəb** yazın (1-dən 500 simvola qədər). Səbəb boşdursa, "Səbəbi yazın (1-500 simvol)." çıxır və heç nə göndərilmir. Bir neçə sətirdə yazılmış səbəbi ekran bir sətir kimi göndərir.
5. Pəncərədə **Sənədi ləğv et** basın. İki dəfə basmaq da bir sorğu göndərir.
6. Mədaxildə bildiriş görünür: nə vaxt, kim (e-poçt) və səbəb. Jurnalda statusu **Ləğv edilib** olur.
7. Server rədd edərsə, pəncərə səbəbi sadə sözlərlə yazır və yalnız **Bağla** qalır. Heç nə dəyişməyib. Doqquz səbəb aşağıdakı cədvəllərdədir.
8. Aydın cavab gəlməsə (əlaqə kəsilib), pəncərə mədaxilin ləğv edilmiş də, edilməmiş də ola biləcəyini yazır. **Sənədi ləğv et** düyməsini yenidən basın: mədaxil iki dəfə ləğv edilmir. **Bağla** (Esc) pəncərəni bağlayır və mədaxili yenidən oxuyur.

Mənbə: `inventory/CancelReceipt.tsx`, `locales/en.json`, `locales/az.json`.

## Mədaxili API ilə ləğv etmək

Ekranın arxasındakı çağırış belədir:

1. Administrator kimi `POST /api/inventory/receipts/{id}/cancel` göndərin, gövdə `{ "reason": "..." }`.
2. **Səbəb** mütləqdir, 1-dən 500 simvola qədər, sətir keçidi və digər idarəedici və ya görünməz simvollar olmadan. Əks halda server `inventory.request_invalid` cavabı verir. Səbəb şəxsi məlumat kimi saxlanılır. Zərurət olmasa, adam adı yazmayın.
3. `Idempotency-Key` başlığı məcburi deyil. Eyni açarla təkrar çağırış saxlanmış cavabı alır.
4. Cavab mədaxildir: `cancelledAt`, `cancelledBy`, `cancelReason`, `reversalDocumentId` və əks sətirlər (`reversalLines`) ilə.
5. Naməlum id 404 `inventory.not_found` verir.

Mənbə: `InventoryEndpoints.cs` (marşrut və təsvir), `StockDocumentService.cs`.

Server bunları edir (1-dən 5-ə qədər addımlar bir əməliyyatdadır, 3-cü addımdakı jurnal yazılışları istisna):

1. Aşağıdakı qaydaları yoxlayır. Biri pozulsa, **heç nə yazılmır**.
2. Mədaxilin hər məhsulu və xüsusiyyəti üçün bir `receipt_cancel` anbar hərəkəti yazır (eyni məhsulun iki sətri bir hərəkət verir); tarixi şirkətin saat qurşağında **bu gündür**. Ləğv heç vaxt keçmiş tarixlə yazılmır.
3. Hər hərəkət üçün bir jurnal yazılışı yazır, tarixi bu gündür. Mühasibat kitabı onları ləğvdən az sonra outbox-dan yazır, ləğvin əməliyyatında yox.
4. Mədaxili ləğv edilmiş kimi işarələyir.
5. Hər məhsulun son vahid maya dəyərini ləğv edilməmiş sənədin son daxil olan hərəkətindən (mədaxil, yerdəyişmə ilə daxil olma, inventarizasiya artığı, ilkin qalıq, satışdan qaytarma) yenidən hesablayır.

Ləğvi geri qaytarmaq olmur.

## Malı yenidən daxil etmək

1. Yeni mədaxil yaradın və keçirin ([stock-documents.md](stock-documents.md) səhifəsindəki kimi).
2. Bu yolla ləğv edilmiş məhsulu ilkin qalıq kimi də daxil etmək olar. Mədaxil, ləğv, sonra ilkin qalıq işləyir. Arada satış varsa, yenə rədd edilir.

## Ləğv rədd ediləndə

Hər rədd HTTP 409-dur. Heç nə dəyişmir. Mesaj sütunu serverin ingilis mətnidir. `inventory.cancel_not_enough_stock`, `inventory.cancel_counted_after` və `inventory.cancel_no_value` nöqsanlı məhsulları `products` sahəsində də verir.

| Kod | Serverin mesajı | Nə deməkdir | Nə etməli |
|---|---|---|---|
| `inventory.cancel_not_receipt` | "Only a posted goods receipt is cancelled here." | Sənəd keçirilmiş mədaxil deyil. | Həmin növ sənədin öz ləğvi varsa, ondan istifadə edin (ilkin qalıq sənədlərinin öz ləğvi var). |
| `inventory.cancel_already_cancelled` | "The document is already cancelled." | Sənədi artıq ləğv ediblər. | Mədaxili yenidən oxuyun. Kimin ləğv etdiyi görünür. |
| `inventory.cancel_not_enough_stock` | "Not cancelled: there is not enough of these products in stock: {products}." Cavabda hər məhsul üçün `received` və `available` də var. | Malın bir hissəsi satılıb, məxaric edilib və ya köçürülüb. Mənfi qalığa icazə verilsə də belədir. | Malı bu anbara qaytarın (yerdəyişmə və ya satışın geri qaytarılması), sonra yenidən ləğv edin. |
| `inventory.cancel_counted_after` | "Not cancelled: stock was counted after this receipt: {products}." | Bu anbarda mədaxilin məhsullarından biri ilə inventarizasiya mədaxildən sonra və ya həmin anda keçirilib. Fərqsiz inventarizasiya da sayılır. | Yalnız miqdar səhvdirsə, yeni inventarizasiya keçirin. Əks halda mühasibə müraciət edin. |
| `inventory.cancel_entry_reversed` | "Not cancelled: the journal entry of this receipt is already reversed. Ask your accountant." | Mühasibatda artıq əl ilə düzəliş edilib. | Mühasibə müraciət edin. |
| `inventory.cancel_debt_unknown` | "Not cancelled: the supplier's debt for this receipt could not be found." | Mədaxildə təchizatçı var, amma mədaxil həmin təchizatçının borc siyahısında yoxdur. Server təxmin etmir. | Mühasibə müraciət edin. API ilə: təchizatçının borclarına baxın (`GET /api/payments/payables/{supplierId}`); mədaxil yoxdursa, dəstəyə bildirin. |
| `inventory.cancel_paid` | "Not cancelled: this debt is paid, at least in part. Reverse the payment first." `payments.out` hüququ olana ödənişlərin adı çəkilir: "Reverse first: {number} of {date}."; cavabda `payments` (`id`, `number`, `date`; məbləğsiz, ən yenisi birinci, ən çoxu 20) və `paymentCount` (cəmi neçədir) var. | Ödənişin bir hissəsi bu mədaxilə düşür. Ödənişlər mədaxil göstərmir, borclar aşağıdakı ardıcıllıqla bağlanır. | Adı çəkilən ödənişləri ləğv edin (`POST /api/payments/supplier-payments/{id}/reverse`): onda ödənilmiş cəm bu mədaxilə çatmır. Sonra mədaxili ləğv edin. Ödənişi ləğv etmək üçün `payments.out` ilə yanaşı `payments.reverse` hüququ da lazımdır; yoxdursa, hər iki hüququ olan əməkdaşa müraciət edin. `payments.out` hüququ olmayana ödənişlərin adı çəkilmir. |
| `inventory.cancel_no_value` | "Not cancelled: the stock on hand has no value, so the receipt's cost cannot be taken out: {products}." | Anbardakı qalığın dəyəri yoxdur, maya dəyərini ondan çıxmaq olmur. | Mühasibə müraciət edin. |
| `inventory.cancel_period_closed` | "Not cancelled: the books are closed up to {date}." Cavabda `closedUntil` də var. | Bu gün "bağlıdır" tarixinə və ya ondan əvvələ düşür. | Mühasibə müraciət edin. |

**Ekranda nə görünür.** Ekran serverin ingilis mətnini göstərmir. İstifadəçinin dilində öz cümləsini göstərir (`locales/az.json`, `refusal.inventory.cancel_*` və `refusalFacts.inventory.cancel_*` açarları). Qalıq çatmırsa məhsulun adını, neçə ədədin alındığını və neçəsinin qaldığını yazır. Sonrakı inventarizasiya və dəyərsizlik hallarında məhsulların adını çəkir. Bağlı dövrdə tarixi verir. Bir neçə məhsul çatmırsa, ekran "Sənəd ləğv edilmədi." cümləsini bir dəfə yazır, sonra hər məhsulu ayrıca sətirdə göstərir. Cümlələr:

| Kod | Ekranda |
|---|---|
| `inventory.cancel_not_receipt` | "Sənəd ləğv edilmədi: bu, mal mədaxili deyil." |
| `inventory.cancel_already_cancelled` | "Bu sənəd artıq ləğv edilib." |
| `inventory.cancel_not_enough_stock` | "Sənəd ləğv edilmədi. {product}: {received} alınıb, anbarda {available} qalıb." |
| `inventory.cancel_counted_after` | "Sənəd ləğv edilmədi: bu mədaxildən sonra inventarizasiya keçirilib ({products}). Yalnız miqdar səhvdirsə, yeni inventarizasiya ilə düzəldin, əks halda mühasibə müraciət edin." |
| `inventory.cancel_entry_reversed` | "Sənəd ləğv edilmədi: bu mədaxilin mühasibat yazılışı artıq əks yazılışla ləğv edilib. Mühasibə müraciət edin." |
| `inventory.cancel_paid` | `payments.out` hüququ olana: "Sənəd ləğv edilmədi: bu mədaxilin borcu artıq ödənilib (ən azı qismən). Əvvəlcə təchizatçıya bu ödənişi ləğv edin: {number}, {date}". Hər ödəniş ayrıca sətirdədir; üzərinə basanda sual bağlanır və **Təchizatçılara ödənişlər** həmin günə açılır. Hüquq yoxdursa: "Sənəd ləğv edilmədi: bu mədaxilin borcu artıq ödənilib (ən azı qismən). Təchizatçılara ödənişlərlə məşğul olan əməkdaşdan əvvəlcə ödənişi ləğv etməsini xahiş edin." |
| `inventory.cancel_no_value` | "Sənəd ləğv edilmədi: anbardakı qalığın dəyəri yoxdur ({products}), ona görə mədaxilin dəyərini çıxmaq olmur. Mühasibə müraciət edin." |
| `inventory.cancel_debt_unknown` | "Sənəd ləğv edilmədi: bu mədaxil üzrə təchizatçıya borc tapılmadı. Mühasibə müraciət edin." |
| `inventory.cancel_period_closed` | "Sənəd ləğv edilmədi: kitablar {date} tarixinədək bağlıdır." |

Mənbə: `StockPostingService.ReceiptCancel.cs`, `StockDocumentService.cs`, `InventoryProblems.cs`. `InventoryEndpoints.cs`-dəki marşrut təsviri eyni kodları sadalayır. Yoxlama ardıcıllığı: mədaxil deyil, artıq ləğv edilib, bağlı dövr, inventarizasiya, çatışmayan qalıq, əks yazılış, borc (naməlum, sonra ödənilmiş), dəyər yoxdur. Qalıq yoxlaması hər seriya və ya xüsusiyyət üzrə də aparılır: bir seriya çatmırsa, məhsulun cəmi kifayət olsa da ləğv rədd edilir.

### Hansı mədaxil "ödənilib" sayılır

Ödənişin hansı borcu bağlayacağını siz seçmirsiniz. Təchizatçıya ödəniş borcları bu ardıcıllıqla bağlayır:

1. ilkin borc, varsa;
2. sonra ləğv edilməmiş mədaxillər, **keçirildikləri** ardıcıllıqla (sənəd tarixinə görə yox).

Nümunə: ilkin borc 500, A mədaxili 100, B mədaxili 200.

- 450 ödənilib: nə A, nə B ödənilib. Hər ikisini ləğv etmək olar.
- 550 ödənilib: A-nın 50-si ödənilib. A rədd edilir. B-ni ləğv etmək olar.

Təchizatçısız mədaxil bu yoxlamanı keçir (`StockPostingService.ReceiptCancel.cs`: yoxlama yalnız `if (document.SupplierId is { })` olanda işləyir).

## Borc və mühasibat necə dəyişir

Mədaxilin bütün dəyəri təchizatçıya borcdan (531 hesabı) çıxılır. Mallar (205 hesabı) yalnız anbardakı qalığın verə biləcəyi qədər azalır. Fərq satılmış malın maya dəyərinə (701 hesabı) yazılır.

| Ləğvdən əvvəl anbarda | Mədaxil | Yazılış |
|---|---|---|
| 20 ədəd, dəyəri 1 100 | 10 ədəd, 1 000 | Dt 531 1 000; Kt 205 1 000 |
| 10 ədəd, dəyəri 150 | 10 ədəd, 200 | Dt 531 200; Kt 205 150; Kt 701 50 |
| 10 ədəd, dəyəri 150 | 10 ədəd, 100 | Dt 531 100; Dt 701 50; Kt 205 150 |

Rəqəmlər uydurmadır. Anbardan çıxan dəyər mədaxilin öz maya dəyəridir, lakin anbarın hələ saxladığından çox olmaz. Məhsulun hamısı çıxarılırsa, qalan bütün dəyər çıxır (`StockCosting.CancelReceipt`).

## Başqa harada görünür

- Jurnalda yeni "Mal mədaxilinin ləğvi" yazılışları görünür. Mədaxilin öz yazılışları işarələnmir.
- Anbar hərəkətlərində əks hərəkət **Mədaxilin ləğvi** adlanır (`locales/az.json`, `journal.movement.receiptCancel` açarı).
- Mədaxil jurnalında ləğv edilmiş mədaxilin statusu **Ləğv edilib** olur (`StockDocumentsJournal.tsx`).

## Ekranda necə yoxlamaq

Real məlumatla yox, sınaq şirkətində yoxlayın. Brauzerdə hələ işlədilməyib.

1. Administrator kimi **Anbar > Mədaxil** bölməsində təchizatçısı olan, bir məhsuldan 10 ədədlik mədaxil keçirin.
2. Onu açın. Gözlənilən: **Sənədi ləğv et** düyməsi.
3. Basın. Gözlənilən: pəncərə anbardan çıxan məhsulu və azalan borcu göstərir. Boş səbəblə **Sənədi ləğv et** basın. Gözlənilən: səbəbi tələb edən qırmızı sətir.
4. Səbəb yazın və **Sənədi ləğv et** basın. Gözlənilən: səbəbi ilə "Sənəd ... tarixində ləğv edilib" bildirişi. **Anbar > Anbar hərəkətləri** siyahısında **Mədaxilin ləğvi** hərəkəti görünür.
5. 10 ədədlik başqa mədaxil keçirin. Sonra 10-dan az qalana qədər satın (həmin anbarda eyni məhsulun başqa qalığı olsa, ləğv keçər). Mədaxili açıb ləğv edin. Gözlənilən: "Sənəd ləğv edilmədi. ...: 10 alınıb, anbarda ... qalıb." cümləsi və **Bağla**, dəyişiklik yoxdur.
6. **Anbar** rolu ilə daxil olun. O, mədaxili aça bilir, amma `inventory.receipt.cancel` icazəsi yoxdur. Gözlənilən: **Sənədi ləğv et** düyməsi yoxdur.

## Məlum məhdudiyyətlər

- Ləğvdən əvvəlki satışların maya dəyəri dəyişmir. Mədaxilin qiyməti səhv idisə, həmin satışlarda maya dəyəri bir qədər səhv qalır.
- Başqa anbara artıq köçürülmüş mal izlənmir. Həmin anbarın orta maya dəyəri olduğu kimi qalır.
- Nadir halda anbarda qalan mal növbəti mədaxilə qədər 0 dəyərlə qalır.
- Təchizatçının vergi qaimə-fakturası sistemdən kənardadır. Burada ləğv etmək onu ləğv etmir.
- Ləğvi geri qaytarmaq olmur.

## Əlaqəli səhifələr

- [stock-documents.md](stock-documents.md), [stocktaking.md](stocktaking.md), [opening-stock.md](opening-stock.md), [posting-reference.md](posting-reference.md)

## Mənbələr

- Ekran: `inventory/CancelReceipt.tsx`, `inventory/StockDocumentView.tsx`, `inventory/api.ts`, `inventory/cancelReceipt.test.tsx`.
- Server: `InventoryEndpoints.cs`, `InventoryProblems.cs`, `StockDocumentService.cs`, `StockPostingService.ReceiptCancel.cs`, `StockCosting.cs`, testlər `ReceiptCancelTests.cs` və `CancelReceiptCostingTests.cs`.
- Təchizatçı borcları: Payments modulunda `SupplierDebts.cs`.
