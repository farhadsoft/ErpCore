# API əlavəsi: ekranı olmayan funksiyalar

## Məqsəd

Bu səhifə [not-yet-on-screen.md](not-yet-on-screen.md) siyahısındakı, **bu gün yalnız API ilə işləyən** funksiyaların endpoint təfərrüatıdır: qaimənin göndərilməsi, sifarişin silinməsi, jurnal yazılışı üzrə əks yazılış, jurnala yazılmayan bir əməliyyatın ayrıca təkrarı, yazılış rollarının hesablara bağlanması, üzvün sessiyalarının bitirilməsi, ştrixkodlar, məhsul və anbar kodlarının avtomatik verilmə qaydası və MCP. Bu funksiyaların SPA-da ekranı yoxdur; kliklənə bilən səhifələr deyil, HTTP sorğuları ilə işləyirlər. Aşağıdakı bəzi bölmələr artıq ekranı olan funksiyanın API-sini təsvir edir ([anbar](stocktaking.md), [tənzimləmələr](settings.md), [satış sənədləri](sales-documents.md), [hesabatlar](reports.md), [hesablar planı](chart-of-accounts.md), [audit jurnalı](audit-log.md), [axtarış](navigation.md), siyahıların yüklənməsi, fayldan yükləmə). Funksiyaların hazırkı vəziyyəti: [status.md](../../status.md).

Bütün endpoint-lər, icazələr, sorğu/cavab sahələri və xəta kodları **mənbə kodundan oxunub** (`src/Modules/*/Endpoints/*.cs`); heç nə uydurulmayıb. Nümunə payload-lardakı şirkət, şəxs, GUID və məbləğlər uydurmadır; heç bir token və ya sirr göstərilmir.

## Ümumi qaydalar

- **Autentifikasiya:** API ya BFF sessiya cookie-si (SPA-nın öz fetch sorğuları), ya da OpenIddict **bearer access token** ilə çağırılır. `/mcp` yalnız bearer token qəbul edir (sessiya cookie-si yox). Token yalnız `Authorization` başlığından oxunur, sorğu parametrindən və ya forma sahəsindən oxunmur. Hər endpoint `.RequireAuthorization()` və biznes əməliyyatı üçün `.RequirePermission(...)` tələb edir.
- **İcazə çatmırsa:** `403 Forbidden`. İcazə cari şirkətdə verilir (rol vasitəsilə); Administrator rolu bütün icazələri (`*`) daşıyır. Starter rollar: **Administrator** (hamısı), **Mühasib**, **Satış**, **Satıcı-menecer**, **Kassir**, **Mağaza xərci**, **Anbar**, **Qiymət redaktoru** — hər bölmədə hansı rolun hansı icazəni daşıdığı qeyd olunur. Satıcı-menecerdə Satış rolunun bütün icazələri və əlavə olaraq `payments.shop_expense` var; Satış yazılan yerdə o ayrıca təkrarlanmır. Kassir onların yalnız bir hissəsini daşıyır və daşıdığı yerdə adı yazılır. Mağaza xərci yalnız `payments.shop_expense`, Qiymət redaktoru isə yalnız `sales.price.edit` daşıyır.
- **Kirələrin izolyasiyası (RLS):** hər sorğu yalnız tokenin/cookie-nin şirkətinin sətirlərini görür. Başqa şirkətin ID-si `404` qaytarır (mövcudluğunu təsdiqləmir).
- **Məbləğ və miqdar:** bütün pul və miqdar sahələri JSON-da **onluq kəsr sətri**dir (`"100.00"`), JSON rəqəmi deyil. Rəqəm göndərilsə sorğu `400` ilə rədd edilir: satışda kod `sales.amount_format`-dır; ödənişlərdə və anbarda gövdə xəta kodu təyin edilməzdən əvvəl rədd edilir. Tarixlər `yyyy-MM-dd`.
- **Xəta formatı:** RFC 7807 Problem Details; maşınla oxunan kod `code` genişlənməsində, sahə xətaları `errors`-də.
- **Təkrarlanabilirlik:** `Idempotency-Key` header-i `main`-də dəqiq **56 `POST` marşrutunda** dəstəklənir (`IdempotencyFilter`): `POST /api/payments/payments`, `POST /api/payments/payments/{id}/reverse`, `POST /api/payments/refunds`, `POST /api/payments/refunds/{id}/reverse`, `POST /api/payments/expenses`, `POST /api/payments/expenses/{id}/reverse`, `POST /api/payments/till-counts`, `POST /api/payments/till-counts/{id}/reason`, `POST /api/payments/shop-expenses`, `POST /api/payments/orders/{orderId}/advances`, `POST /api/payments/orders/{orderId}/advances/refunds`, `POST /api/payments/advances/{id}/reverse`, `POST /api/payments/advance-applications/{id}/reverse`, `POST /api/payments/openings`, `POST /api/payments/openings/{id}/reverse`, `POST /api/payments/transfers`, `POST /api/payments/transfers/{id}/reverse`, `POST /api/payments/owner-money`, `POST /api/payments/owner-money/{id}/reverse`, `POST /api/payments/supplier-payments`, `POST /api/payments/supplier-payments/{id}/reverse`, `POST /api/payments/supplier-opening-debts`, `POST /api/payments/supplier-opening-debts/{id}/reverse`, `POST /api/payments/opening-debts`, `POST /api/payments/opening-debts/{id}/reverse`, `POST /api/payments/opening-advances`, `POST /api/payments/opening-advances/{id}/reverse`, `POST /api/payments/opening-advances/{id}/uses`, `POST /api/payments/opening-advances/{id}/refunds`, `POST /api/payments/opening-debts/import/apply`, `POST /api/payments/supplier-opening-debts/import/apply`, `POST /api/sales/orders`, `POST /api/sales/orders/{id}/invoice`, `POST /api/sales/orders/{id}/transfer` (açar məcburidir), `POST /api/sales/invoices`, `POST /api/sales/invoices/{id}/credit-notes`, `POST /api/sales/invoices/{id}/post`, `POST /api/sales/vat-statuses`, `POST /api/inventory/receipts`, `POST /api/inventory/documents/{id}/receipts`, `POST /api/inventory/documents/{id}/return-confirmations`, `POST /api/inventory/documents/{id}/returns`, `POST /api/inventory/documents/{id}/write-offs`, `POST /api/inventory/issues`, `POST /api/inventory/transfers`, `POST /api/inventory/counts`, `POST /api/inventory/opening-stock`, `POST /api/inventory/opening-stock/{id}/cancel`, `POST /api/inventory/receipts/{id}/cancel`, `POST /api/inventory/opening-stock/import/apply`, `POST /api/inventory/documents/drafts`, `POST /api/inventory/documents/drafts/{id}/post`, `POST /api/payments/customers/{id}/payment` (açar məcburidir). Eyni istifadəçinin eyni açarla təkrar sorğusu ilk cavabı `Idempotent-Replay: true` header-i ilə 24 saat ərzində qaytarır; başqa istifadəçi həmin açarla `409 idempotency.key_used` alır. Digər `POST` marşrutları (məsələn `warehouses`, `ledger/accounts`, `invitations`, `price-lists`, `parties` və yoxlama marşrutları `POST /api/inventory/opening-stock/import`, `POST /api/payments/opening-debts/import`, `POST /api/payments/supplier-opening-debts/import`) bu filtri qoşmur.
- **Nömrələmə:** sənəd nömrələri yalnız **Numbering** modulundan gəlir (boşluqsuz seriyalar); nömrə heç vaxt ID-dən törədilmir. Numbering-in ayrıca HTTP endpoint-i yoxdur — təsdiqləmə zamanı daxili çağırılır (`NumberSeriesServiceTests`).

---

## 1. Satış sifarişləri və qaimələr (`/api/sales`)

Mənbə: `src/Modules/Sales/ErpCore.Modules.Sales/Endpoints/SalesEndpoints.cs`, `SalesWire.cs`, `SalesProblems.cs`. Bütün məbləğ/miqdar sahələri onluq sətrdir.

### Endpoint-lər

| Metod + yol | İcazə | Sorğu gövdəsi | Uğurlu cavab | Nəticə |
|---|---|---|---|---|
| `GET /api/sales/orders` | `sales.read` | — (`from`, `to`, `q`, `customerId`, `status`, `limit`, `cursor` query) | `200` `OrderResponse[]` | Şirkətin sifarişlərini yenidən köhnəyə siyahılayır; `cursor` "bu ID-dən köhnə" deməkdir |
| `GET /api/sales/orders/{id}` | `sales.read` | — | `200` `OrderResponse` | Bir sifarişi oxuyur |
| `POST /api/sales/orders` | `sales.write` | `OrderBody` | `201` `OrderResponse` | Qaralama sifariş yaradır |
| `PUT /api/sales/orders/{id}` | `sales.write` | `OrderBody` | `200` `OrderResponse` | Qaralama sifarişi dəyişir |
| `DELETE /api/sales/orders/{id}` | `sales.write` | — | `204` | Qaralama sifarişi silir |
| `GET /api/sales/old-price-sales` | `sales.price.override` (Administrator) | — (`from`, `to`, `warehouseId`, `limit`, `cursor`) | `200` `[{id, date, orderId, orderNumber, invoiceId, invoiceNumber, lineNo, warehouseId, productId, productName, unitCode, quantity, unitPrice, discountPercent, lowestPrice, deposit, currency, createdBy, postedBy, recordedAt}]` | Əvvəlki günün sifarişinin qiyməti ilə, qaiməni yaradanın təsdiq günü verə biləcəyi ən aşağı qiymətdən (`lowestPrice`) ucuz satılmış, yaxud yalnız sifarişin pulu sayəsində qəbul edilmiş qaimə sətirlərini göstərir (ikinci halda `lowestPrice` təsdiq edənin ən aşağı qiymətidir, əgər yaradanınkı onsuz da satış qiymətindən yuxarı deyilsə); ən son təsdiqlənən birinci. Məhsul heç bir qiymət siyahısında yoxdursa, `lowestPrice` boşdur. `date` qaimənin tarixi, `recordedAt` təsdiq anıdır. `deposit` (sifariş üzrə alınmış bütün pul, qaytarılan çıxılmaqla; əvvəlki qaimələrdə istifadə olunan da daxildir) `payments.read` tələb edir, əks halda boşdur |
| `POST /api/sales/orders/{id}/invoice` | `sales.write` | `InvoiceOrderBody` | `201` `InvoiceResponse` | Sifarişin hamısından və ya bir hissəsindən qaralama qaimə yaradır |
| `GET /api/sales/orders/transferable` | `sales.order_transfer` | — (`limit`, `cursor`) | `200` `TransferableOrderResponse[]` | Göndəriləsi malı qalan bütün mağaza sifarişləri, yenilər əvvəldə, qiymətsiz və müştərisiz; `cursor` — "bu id-dən köhnələr" |
| `POST /api/sales/orders/{id}/transfer` | `sales.order_transfer` | `OrderTransferBody`, `Idempotency-Key` başlığı məcburidir | `201` `{documentId, number}` | Sifarişin mallarını bu gün tarixli yerdəyişmə ilə sifarişin anbarına göndərir |
| `GET /api/sales/invoices` | `sales.read` | — (`kind`, `status`, `customerId`, `from`, `to`, `q`, `warehouseId`, `correctsInvoiceId`, `limit`, `cursor`) | `200` `InvoiceResponse[]` | Qaimə və kredit-notları yenidən köhnəyə siyahılayır; `cursor` "bu ID-dən köhnə" deməkdir |
| `GET /api/sales/invoices/drafts/count` | `sales.read` | — (`to` query, `yyyy-MM-dd`) | `200` `{count}` | Tarixi `to` gününədək olan, saxlanmış, təsdiqlənməmiş qaimə və kredit-notların sayı; silinmək üçün işarələnənlər sayılmır |
| `GET /api/sales/invoices/{id}` | `sales.read` | — | `200` `InvoiceResponse` | Bir qaimə/kredit-not oxuyur |
| `GET /api/sales/invoices/{id}/pdf` | `sales.read` | — | `200` `application/pdf` (fayl) | Təsdiqlənmiş sənədin PDF-ini yükləyir. `?form=simple` satıcının və alıcının vergi nömrəsini göstərmir (qərar 101): yalnız Azərbaycan şirkətinin ƏDV ödəyicisi olmadığı vaxtda buraxdığı sənəd üçün (`409` `sales.print_form_not_allowed`), hər sorğuda yenidən hazırlanır, saxlanılmır, fayl adı `<nömrə>-simple.pdf`. Başqa dəyər: `400` `sales.print_form_unknown` |
| `GET /api/sales/invoices/{id}/pdf-preview` | `sales.read` | — | `200` `application/pdf` | Qaralamanı `QARALAMA` su nişanı ilə, nömrəsiz PDF kimi göstərir; təsdiqlənmiş sənəd `409` qaytarır, saxlanandan sonra ƏDV statusu dəyişmiş qaimə qaralaması da (`sales.vat_status_changed`: açıb yenidən saxlayın). `?form=simple` `/pdf`-də olduğu kimi |
| `POST /api/sales/invoices` | `sales.write` | `InvoiceBody` | `201` `InvoiceResponse` | Qaralama qaimə yaradır |
| `PUT /api/sales/invoices/{id}` | `sales.write` | `InvoiceBody` | `200` `InvoiceResponse` | Qaralama qaiməni dəyişir |
| `POST /api/sales/invoices/{id}/credit-notes` | `sales.credit` (+ `kind: "price"` üçün `sales.credit_price`) | `CreditNoteBody` | `201` `InvoiceResponse` | Təsdiqlənmiş qaimə üçün kredit-not yaradır (mal qaytarması və ya qiymət dəyişikliyi) |
| `POST /api/sales/invoices/{id}/send` | `sales.send` | boş və ya `{}` (`to` qadağandır) | `202 Accepted` | Təsdiqlənmiş sənədi alıcıya e-poçtla göndərir |
| `POST /api/sales/invoices/{id}/post` | `sales.post` (+ kredit-not üçün `sales.credit`, qiymət kredit-notu üçün həm də `sales.credit_price`, `payment` ilə həm də `payments.write`) | opsional `{employeeId?, version?, payment?}` | `200` `InvoiceResponse` | Sənədi nömrələyir, anbarı hərəkət etdirir, ledger hadisəsi yayınlayır. Sifarişin qaiməsi əvvəlcə sifariş üzrə saxlanılan puldan istifadə edir: satdığı sifariş malları üçün və sifarişdəki qiymətdən çox olmamaqla. Mağazanın pərakəndə alıcısının qaiməsi yalnız tam ödənişi ilə təsdiqlənir, aşağıda "Piştaxta satışı" bölməsinə baxın |
| `GET /api/sales/price-lists` | `sales.write` | — | `200` `[{id, name, isDefault, currency}]` | Satış sənədində istifadə oluna bilən qiymət siyahılarını göstərir, əvvəl əsas siyahı. Maya dəyəri siyahısı (Maya) heç vaxt bura düşmür |
| `GET /api/sales/price-lists/{id}/prices` | `sales.write` | — (`on` məcburi, `yyyy-MM-dd`; `productId` təkrarlanır, 1–100 dəfə) | `200` `{currency, prices: [{productId, unitPrice, validFrom}], limited, lowestPrices: [{productId, lowestPrice}]}` | Hər məhsulun həmin tarixdəki qiyməti: `on` tarixindən gec olmayan ən son `validFrom`. Qiyməti olmayan məhsul cavabda olmur |
| `GET /api/sales/price-rule` | `sales.write` | — | `200` `{"rule": "free" \| "limit" \| "list", "priceListId"}` | Çağıran hansı qiymətlə sata bilər: `free` (`sales.price.edit` və ya `sales.price.override`), `limit` (öz ən aşağı satış qiymətinə qədər istənilən qiymət), `list` (yalnız qiymət növünün qiyməti). `priceListId`: çağıranın yeni sənədinin başladığı qiymət növü və ya null |
| `GET /api/sales/vat-status` | şirkətin istənilən üzvü | — | `200` `{today, isVatPayer, since, nextChange}` | Şirkət bu gün ƏDV ödəyicisidirmi. `since` — qüvvədə olan qeydin tarixi (null: heç nə qeyd edilməyib və şirkət ödəyici sayılır); `nextChange` — statusun fərqli olduğu ilk sonrakı günün `{effectiveFrom, isVatPayer}` dəyəri, yoxdursa null |
| `GET /api/sales/vat-statuses` | `identity.company.manage` (Administrator) | — | `200` `[{id, effectiveFrom, isVatPayer, recordedAt, recordedBy, replaced}]` | ƏDV statusunun tarixçəsi, ən son tarix birinci. `replaced`: eyni tarixli daha yeni qeyd bunu əvəz edib |
| `POST /api/sales/vat-statuses` | `identity.company.manage` (Administrator) | `{"effectiveFrom": "yyyy-MM-dd", "isVatPayer": bool}`, hər ikisi məcburi | `201` qeyd | Statusu tarixdən etibarən qeyd edir (2000-01-01 və ya sonrakı, keçmiş və ya gələcək). Qeydlər dəyişdirilmir və silinmir, heç bir sənəd dəyişmir. Davam edən təsdiqləmələrin bitməsini gözləyir |

**Rollar:** `sales.read` — Administrator, Mühasib, Satış, Kassir. `sales.write`/`sales.post` — Administrator, Mühasib, Satış, Kassir. `sales.send` — Administrator, Mühasib, Satış. `sales.credit` — Administrator, Mühasib, Satış, Kassir. `sales.credit_price` (mal qaytarılmadan qiymətin azaldılması) — yalnız Administrator, Mühasib (Satış rolunda yoxdur). `sales.price.edit` (sifariş və qaimədə qiymət və endirim yazmaq) — yalnız Administrator və Qiymət redaktoru. `sales.order_transfer` — Administrator, Anbar (Satış heç vaxt); bu hüquqdan əvvəl yaradılmış şirkətdə yalnız Administrator.

### Sorğu gövdələri (sahələr)

- **`OrderBody`**: `customerId` (Guid, məcburi), `orderDate` (string `yyyy-MM-dd`, məcburi), `lines[]` (məcburi), `version` (int; `PUT` üçün oxuduğunuz dəyər məcburidir, yoxsa `409` `sales.stale_version`), `warehouseId` (Guid, opsional), `comment` (string, opsional), `priceListId` (Guid, opsional); `PUT`-də göndərilməyən `warehouseId`, `comment` və ya `priceListId` silinir.
  - **`OrderLineBody`**: `productId` (Guid), `quantity` (onluq sətr), `unitPrice` (onluq sətr), `discountPercent` (onluq sətr, opsional).
  - **Sətirlərin hədləri** (`POST` və `PUT /api/sales/orders`): `quantity` 0-dan böyük, `unitPrice` 0 və ya daha çox, `discountPercent` 0-dan 100-ə qədər olmalıdır. Əks halda sorğu `400` `sales.lines_invalid` cavabını alır və heç nə yadda saxlanmır. `lines[]` ən çoxu 500 sətirdir; artıq olsa `400` `sales.too_many_lines`: sifarişi iki sifarişə bölün. Daha çox sətri olan köhnə sifarişi yenə oxumaq, silmək, silinməyə işarələmək və ən çoxu 500 sətirlik hissələrlə qaiməyə çevirmək olar.
- **`OrderTransferBody`**: `fromWarehouseId` (Guid, istifadəçinin öz anbarlarından biri), `lines[]` (`productId`, sifarişdəki məhsul; `quantity`, 0-dan böyük; `characteristicId`, seriya, yalnız seriya ilə uçota alınan məhsul üçün). Təyinat sifarişin anbarıdır və gövdədə göstərilmir. Hər məhsuldan ən çox qalan miqdar göndərilə bilər: sifariş edilən, çıxılsın qəbul edilənlə təsdiqlənmiş qaimələrdə satılanın böyüyü, çıxılsın yolda olan; silinən mal yenidən göndərilə bilər. Qaralama qaimə göndərişə mane olmur. İki addımlı yerdəyişmə söndürülü olanda mal dərhal təyinat anbarında olur. Cavabda qiymət və müştəri yoxdur. Sonra sifariş yerdəyişməni göstərir və nə dəyişdirilə, nə də silinə bilər (`sales.order_has_documents`).
- **`InvoiceOrderBody`**: `issueDate` (string, məcburi), `saleDate` (string, opsional), `warehouseId` (Guid, opsional; göndərilməsə qaimə sifarişin anbarını götürür), `version` (int, opsional: sifarişin oxuduğunuz versiyası), `lines[]` (opsional; göndərilməsə sifarişdə açıq qalan hər şey qaiməyə yazılır).
  - **`SellLineBody`**: `orderLineId` (Guid, bu sifarişin sətri, bir dəfə göstərilir), `quantity` (onluq sətir, 0-dan böyük və sətrin `openQuantity` dəyərindən çox olmayan), `unitPrice` və `discountPercent` (onluq sətirlər, opsional; göndərilməsə sifariş sətrininki). Satış limiti olan istifadəçi üçün limit burada da yoxlanılır: burada göndərilən limitdən aşağı qiymət və ya endirim `409` `sales.price_below_minimum` ilə rədd edilir, sifarişin öz qiymətləri isə bu gün tarixli və əvvəlcədən yazılmamış sifarişdə, yaxud avansı tam qaytarılmamış istənilən sifarişdə yoxlanılmadan keçir. `useTodayPrice` (bool, opsional): sətir `todayPrice` qiyməti ilə, endirimsiz satılır; yanında `unitPrice` və ya `discountPercent` göndərilmir (`400` `sales.lines_invalid`), bu qiymət artıq təklif olunmursa, cavab `409` `sales.today_price_not_lower` olur.
- **`InvoiceBody`**: `customerId` (Guid), `issueDate` (string, məcburi), `saleDate` (string, opsional), `warehouseId` (Guid, məcburi), `lines[]` (ən çoxu 500; artıq olsa `400` `sales.too_many_lines`, ilkin hesablamada və qalıq yoxlamasında da), `exemptionBasis` (string, opsional — ƏDV azadolması), `dueDate` (string, opsional), `version` (int; `PUT` üçün oxuduğunuz dəyər məcburidir, yoxsa `409` `sales.stale_version`), `comment` (string, opsional), `priceListId` (Guid, opsional; `PUT`-də göndərilməsə silinir). Siyahı yalnız yadda saxlanılır: qiymətlər `lines[]`-dəkilərdir.
  - **`InvoiceLineBody`**: `productId`, `quantity`, `unitPrice`, `discountPercent` (onluq sətirlər).
- **Qaiməni təsdiqləyəndə və sifarişdən qaimə yaradanda `version`**: oxuduğunuz `version` dəyərini göndərin. Sənəd ondan sonra dəyişibsə, cavab `409` `sales.stale_version` olur, heç nə təsdiqlənmir və yaranmır: sənədi yenidən oxuyun. `version` göndərilməsə, heç nə yoxlanmır.
- **`CreditNoteBody`**: `issueDate` (string, opsional), `lines[]`.
  - **`CreditLineBody`**: `invoiceLineId` (Guid — hansı qaimə sətri), `quantity` (onluq sətr — yalnız qaytarma), `newUnitPrice` (onluq sətr — yalnız qiymət dəyişikliyi). Sətir seriya adlandırmır: seriya qaimə sətrinindir, burada göndərilən `characteristicId` rədd edilir.
- `CreditNoteBody`-də `kind` də var: `"return"` (susmaya görə) və ya `"price"`. Yalnız mal sətri qaytarıla bilər. Yeni qiymət cari qiymətdən aşağı olmalıdır. Kredit-not qaralaması dəyişdirilmir.
- Kredit-not xətaları: `400` `sales.credit_kind_invalid`, `sales.credit_not_goods`, `sales.credit_price_invalid`, `sales.lines_invalid`; `409` `sales.credit_stale`, `sales.credit_zero`, `sales.credit_note_fixed`.

### Cavab gövdələri

- **`OrderResponse`**: `id`, `customerId`, `orderDate`, `status`, `invoiceId` (Guid?, sifarişin silinməyə işarələnməmiş və sorğu edənin görə bildiyi ilk qaiməsi), `lines[]` (`id`, `lineNo`, `productId`, `quantity`, `unitPrice`, `discountPercent`, `openQuantity`: sifarişin heç bir qaiməsinə hələ düşməmiş miqdar, `todayPrice`: sifariş üzrə pul varsa və bu günün qiyməti sifarişinkindən aşağıdırsa, həmin qiymət, əks halda boş; yalnız bir sifariş oxunanda və ya saxlanılanda), `invoices[]` (`id`, `number`, `status`, `issueDate`, `warehouseId`, `markedForDeletion`; bəzi anbarlarla məhdudlaşdırılmış üzv həmin anbarların qaimələrini görür), `transfers[]` (`documentId`, `number`, `documentDate`: sifarişdən göndərilənlər, köhnədən yeniyə; bəzi anbarlarla məhdudlaşdırılmış istifadəçi öz anbarına olan sifarişinkiləri görür), `version`, `customerName`, `markedForDeletion`, `warehouseId`, `comment`, `createdBy`, `priceListId`, `priceListName`. Sifarişin iki oxunuşu (`GET /api/sales/orders` və `GET /api/sales/orders/{id}`), başqa heç bir cavab yox, hər oxunuşda sənədlərdən hesablanan vəziyyətləri də daşıyır: `sold` (`none`, `part`, `full`: təsdiqlənmiş qaimələrə düşən); `moved` (`none`, `part`, `full`: sifarişin anbarının yerdəyişmələrdən qəbul etdiyi; malı olmayan sifarişdə və tam satılmış, amma heç nə göndərilməmiş sifarişdə verilmir); yalnız `payments.read` hüququ ilə `paid` (`state`, `amount`, `total`). `total` sifarişin öz qiymətləri ilə və öz tarixinin ƏDV-si ilə məbləğidir. `amount` sifarişdə saxlanılan pul üstəgəl bütün anbarların hər təsdiqlənmiş qaiməsi üzrə ödənilən puldur, amma qaimənin sifarişə düşən hissəsindən kredit-notalar çıxılmaqla artıq deyil; əlavə mal və qaldırılmış qiymət sayılmır. `amount` `total`-a çatanda, yaxud hər şey satılıb heç bir borc qalmayanda `state` `full` olur. `GET /api/sales/orders/{id}` həmçinin `toSend[]` daşıyır; sahələri `TransferableOrderResponse` `lines[]` sahələri ilə eynidir.
- **`TransferableOrderResponse`**: `id`, `number`, `warehouseId` (mağaza), `orderDate`, `lines[]` (`productId`, `productName`, seriyalı malda `characteristicId` və `characteristic`, əks halda null; `quantity` sifariş edilən, `moved` mağazanın qəbul etdiyi, `inTransit` yolda olan, `leftToSend` göndəriləsi qalan). Yalnız mallar və yalnız silinməyə işarələnməmiş, anbarı göstərilmiş və nəsə qalmış sifarişlər. Bəzi anbarlarla məhdudlaşdırılmış üzv bütün mağazaların sifarişlərini alır.
- **`InvoiceResponse`**: `id`, `kind` (`invoice` / `credit_note`), `status`, `number` (string?, təsdiqlənəndən sonra), `correctsInvoiceId`, `orderId`, `customerId`, `issueDate`, `saleDate`, `dueDate`, `warehouseId`, `currency`, `net`, `vat`, `gross`, `cost`, `exemptAmount`, `exemptionBasis`, `retentionUntil`, `buyerName`/`buyerTaxId`/`buyerAddress`, `sellerName`/`sellerTaxId`/`sellerAddress`, `postedAt`, `lines[]`, `version`, `customerName`, `markedForDeletion`, `creditKind`, `comment`, `createdBy`, `priceListId`, `priceListName` (kredit-notda hər ikisi boşdur), `isVatPayer` (sənədin qiymətləndirildiyi ƏDV statusu; qaralamanın önbaxışında da var), `employeeId` və `employeeName` (təsdiqləməni edən işçi və o vaxtkı adı; qaralamada və bu sahədən əvvəl təsdiqlənmiş sənəddə boşdur). Sifarişdən yaradılmış qaimə qaralamasında `payments.read` icazəsi olanlar üçün `advanceToApply` (təsdiqləmənin sifarişdə saxlanılan puldan indi istifadə edəcəyi məbləğ; sifarişdə pul yoxdursa, `0.00`) və `toPay` (qalan məbləğ) də var; başqa hallarda, həmçinin təsdiqləmə bu puldan imtina edəcəksə, hər ikisi verilmir. Hər sətir: `id`, `lineNo`, `productId`, `productName`, `productKind`, `unitCode`, `quantity`, `unitPrice`, `discountPercent`, `vatRateCode`, `vatPercent`, `net`, `vat`, `gross`, `unitCost`, `newUnitPrice`. Təsdiqlənmiş qaimə üçün `GET /api/sales/invoices/{id}` hər sətirdə `creditableQuantity` və `currentUnitPrice` sahələrini də doldurur (yalnız təsdiqlənmiş kredit qaimələrinə görə). Qalan hallarda, o cümlədən `…/post` cavabında, qaralamada və kredit qaiməsində, hər ikisi `null`-dur. `cost` və sətirlərin `unitCost` sahəsi `inventory.cost.read` tələb edir: bu icazə olmadan `cost` verilmir, `unitCost` isə `null` olur.

### Xəta kodları (SalesProblems)

- `404`: `sales.order_not_found`, `sales.invoice_not_found`, `sales.price_list_not_found`. Sifarişdən yerdəyişmədə həmçinin `inventory.warehouse_not_found` (qeyri-aktiv anbar da) və `inventory.product_not_found`.
- Sifarişdən yerdəyişmədə `400`: `sales.idempotency_key_required`, `sales.lines_invalid`, `inventory.posting_invalid` (mənbə sifarişin öz anbarıdır), `inventory.characteristic_required`, `identity.period_closed`.
- Sifarişdən yerdəyişmədə `409`: `sales.order_marked`, `sales.order_no_warehouse`, `sales.order_nothing_left`, `sales.order_quantity_exceeded`, `inventory.insufficient_stock`, `inventory.write_contended`, `numbering.series_busy`.
- `409`: `sales.invoice_posted`, `sales.order_invoiced`, `sales.order_already_invoiced`, `sales.order_has_documents` (sifarişin qaimələri və ya yerdəyişmələri var), `sales.order_marked`, `sales.order_quantity_exceeded`, `sales.today_price_not_lower`, `sales.order_invoice_customer_fixed`, `sales.order_money_recorded` (sifariş üzrə pul qeyd edilib: müştərisi və anbarı dəyişmir, sifariş silinmir), `sales.order_money_held` (sifariş üzrə saxlanılan pul var: sətirləri dəyişmir, silinmək üçün işarələnmir), `sales.order_advance_customer_mismatch` və `sales.order_advance_other_shop` (sifariş üzrə pul saxlanılır, təsdiqlənən qaimədə isə başqa müştəri və ya anbar var), `sales.stale_version`, `sales.write_contended`, `sales.vat_status_changed`, `sales.print_form_not_allowed`, `sales.invoice_not_posted`, `inventory.insufficient_stock`, `inventory.already_posted`, `sales.exemption_basis_missing`, `sales.issue_date_out_of_order`, `sales.issue_date_before_last`, `sales.credit_note_date_before_last`, `sales.sale_date_out_of_range`, `sales.seller_tax_id_missing`, `sales.base_currency_invalid`, `sales.document_marked`, `sales.price_list_currency`, `sales.price_below_minimum`, `sales.price_date_not_allowed`, `sales.price_not_in_list` (aşağıda). Piştaxta satışı üçün: `sales.retail_buyer_full_payment_required` (`customerName` ilə), `sales.retail_payment_must_equal_total` (`payments.read` hüququ olana `toPay` ilə), `sales.retail_nothing_to_pay`, `sales.retail_buyer_other_shop` və `sales.retail_buyer_not_offered` (hər ikisində `customerName` və qaimənin anbarı `warehouseName` var; ikincisində həm də `customerInUse` və `warehouseInUse`), `sales.payment_not_allowed_on_posted` (`number` ilə). Müştərisi sonradan söndürülmüş qaralama qaiməni təsdiqləyəndə: `sales.invoice_customer_off` (`customerName` və `fromOrder` ilə).
- Nə `sales.price.edit`, nə `sales.price.override`, nə də satış limiti olan istifadəçi yalnız qiymət növünün qiyməti ilə satır. Sifariş və ya qaimənin yeni və ya dəyişdirilmiş sətri `409` ilə rədd edilir: `sales.price_change_not_allowed` (`productCode`, `productName`, `listName`, `listPrice` ilə), `sales.discount_change_not_allowed` (`productCode`, `productName` ilə), `sales.price_not_in_list` (`productCode`, `productName`, `listName`, `on` ilə), `sales.price_list_missing` (şirkətdə əsas qiymət növü yoxdur) və ya `sales.price_date_not_allowed` (sənədin tarixi şirkətin bu günü deyil; `from`, `to`, `date` ilə). Rədd edilən bir neçə sətir birlikdə `priceLines` sahəsində gəlir. Yeni sətri olmayan sənəddə başqa qiymət növü `sales.price_list_change_not_allowed` ilə rədd edilir (`listName` — istifadə edilə bilən qiymət növü). Satış limiti olan, `sales.price.edit` hüququ olmayan istifadəçi öz qiymət növündən, əsas qiymət növündən və ya (müştəri dəyişməyibsə) sənəddə artıq olandan başqasını seçəndə eyni kod qayıdır. Olduğu kimi saxlanan və ya miqdarı azaldılan sətir müştəri, tarix və qiymət növü dəyişmədikcə yoxlanmır. Kredit qaimələri yoxlanmır.
- `sales.issue_date_out_of_order` bu gündən sonrakı tarixdir. İki `…_before_last` kodu isə həmin ilin son təsdiqlənmiş qaiməsindən (və ya kredit qaiməsindən) əvvəlki tarixdir; cavabda `lastDate` (`yyyy-MM-dd`) var və o, bu gündən sonra da ola bilər.
- `sales.seller_tax_id_missing`: şirkətin vergi nömrəsi (VÖEN) olmadan təsdiqləmə. Azərbaycan şirkətindən yalnız qaimə tarixində ƏDV ödəyicisidirsə tələb olunur (kredit-notda düzəldilən qaimənin statusu götürülür), Polşa və Almaniya şirkətindən isə həmişə.
- `403`: `sales.credit_required` (kredit-not təsdiqləmək üçün `sales.credit` lazımdır), `sales.credit_price_required` (qiymət kredit-notunu yaratmaq və ya təsdiqləmək üçün `sales.credit_price` lazımdır), `sales.payment_right_required` (`payment` ilə təsdiqləmək üçün `payments.write` lazımdır), `sales.sender_unconfirmed`, `sales.owner_unconfirmed` (göndərmə üçün hər iki e-poçt təsdiqlənməlidir).
- `429`: `sales.send_rate_limited` (qaimə başına gündə 3 göndərmə, şirkət üzrə saatlıq limit və instance üzrə günlük limit).
- `429`: `sales.print_rate_limited` (bir şirkətin bir dəqiqədə istəyə biləcəyi önizləmələr və `form=simple` nüsxələri, birlikdə) və `sales.print_busy` (onlar bir-bir hazırlanır və növbə vaxtında çatmayıb), hər ikisi `Retry-After` ilə. Təsdiqlənmiş sənədin PDF-inə bu limitlər aid deyil.
- `400`: `sales.line_unit_stale` (qaralama saxlanandan sonra məhsulun vahidi dəyişib; `unitLines` belə sətirlərin hamısını 0-dan sayaraq `productName`, `was` və `now` ilə göstərir), `sales.payment_not_allowed_for_customer` (`customerName` ilə), `sales.retail_payment_date_invalid` (cavabda `from` və `to` var; məbləğ də qalan borcdan fərqlidirsə, `payments.read` hüququ olana `errors` hər iki sahəni göstərir və `toPay` verilir), `sales.request_invalid`, `sales.print_form_unknown`, `sales.amount_format`, `payments.method_invalid` (piştaxta satışının ödənişi; məbləğdən əvvəl yoxlanır), `sales.price_list_unknown`, `sales.price_lookup_invalid`, `sales.credit_note_period_closed` və s. (giriş xətası).
- `500`: `sales.document_integrity`.
- Göndərmədə gövdədə `to` sahəsi olsa: `sales.recipient_override_forbidden` (400) — sənəd yalnız qaimədəki alıcı ünvanına gedir.

**Piştaxta satışı** (ekranı: [piştaxta satışı](counter-sale.md)): `POST /api/sales/invoices/{id}/post` marşrutunun `payment` sahəsi `{method, amount, date?}` formasındadır: `method` `cash`, `card` və ya `bank`, `amount` onluq sətr, `date` (`yyyy-MM-dd`) qaimənin tarixindən şirkətin bu gününədək, göstərilməsə bu gün. Yalnız mağazanın öz pərakəndə alıcısının qaiməsi üçündür və məbləğ dəqiq olaraq cəmdən bu qaimənin istifadə etdiyi sifariş pulunu çıxdıqdan sonra qalana bərabər olmalıdır; ödəniləcək heç nə qalmayıbsa, qaimə `payment` olmadan təsdiqlənir. Pul qaimənin anbarının kassasına düşür. Qaimə, anbar hərəkəti və ödəniş ya birlikdə saxlanılır, ya da heç biri.

### Üzvün ən aşağı satış qiyməti

[Satış limiti](#6-üzvlər-dəvətlər-və-rollar-apiidentity) olan üzv öz qiymət siyahısındakı qiymətdən öz endirimini çıxmaqla alınan qiymətdən ucuz sata bilməz. Onun siyahısında qiyməti olmayan məhsul üçün əsas siyahı götürülür.

- Yoxlanır: sifariş və qaimə qaralamasının yaradılması və dəyişdirilməsi, sifarişdən qaimə yaradılması və qiymət kredit-notları. Qaytarma kredit-notları və ilkin hesablama (preview) yoxlanmır.
- Limitli üzv sətir əlavə edəndə və ya dəyişəndə, sənəd yaradanda və sifarişdən qaimə yazanda sənədi bu günün tarixi ilə yazır. Qaiməni yalnız onun öz tarixində təsdiqləyir.
- `sales.price.edit` hüququ (**Qiymət redaktoru** rolu) olmayan limitli üzv yalnız öz qiymət növünü, əsas qiymət növünü və ya müştəri dəyişməyibsə sənəddə artıq olanı seçə bilər. Başqası `409` `sales.price_list_change_not_allowed` ilə rədd edilir.
- Dəyişməyən sətir yenidən yoxlanmır: məhsul, qiymət və endirim eynidir, miqdar artmayıb, müştəri, tarix və qiymət siyahısı da eynidir. Əvvəlki gün saxlanmış və bu günün tarixini daşıyan qaralama yenidən yoxlanır, təsdiqləyəndə də.
- Sifarişdən yaradılmış işarəli qaimənin işarəsi götürüləndə sətir yalnız sifarişdə eyni məhsul, qiymət və endirimlə həmin miqdar hələ qalıbsa yoxlanılmadan keçir. Qalan sətirlər bu günün qiymətləri ilə yoxlanır, tarix qaydası tətbiq edilmir.
- Qiymət kredit-notu qaimənin tarixindəki qiymətlə müqayisə olunur.
- `409` `sales.price_below_minimum` cavabında `productCode`, `productName`, `lowestPrice` var. `sales.price_not_in_list` cavabında `productCode`, `productName` var. Belə sətir bir neçə olanda `priceLines` hamısını sadalayır: `line` (0-dan), `code` və eyni sahələr.
- `sales.price.override` (yalnız Administrator) limitdən aşağı sata bilir və belə saxlama məbləğsiz audit olunur.
- `limited` və `lowestPrices` sorğunu göndərən üzvə aiddir, bu günün qiymətləri ilə.

### PDF — Satış sənədləri ekranında Çap

`GET /api/sales/invoices/{id}/pdf` təsdiqlənmiş qaimə/kredit-notun PDF-ini qaytarır (ilk yükləmə sənədi və SHA-256 hash-ını saxlayır, sonrakılar həmin baytları hash yoxlanışı ilə verir). Ekranda bu, [Satış sənədləri](sales-documents.md)ndəki **Çap** düyməsidir. Ünvanı daxil olmuş tabda birbaşa açmaq da olar. Bearer tokenli API sorğusu (`curl`) və ya sessiya cookie-li `fetch` GET də işləyir.

### Testlər

`OrderInvoiceTests`, `InvoicePostingTests`, `CreditNoteTests`, `FirstBusinessFlowE2ETests`, `NumberSeriesServiceTests`, `SalesPermissionTests`, `PostingRulesTests`, `ExemptInvoiceTests`, `InvoiceSaleDateTests`, `InvoiceImmutabilityTests`, `PostedDocumentGuardsTests`, `InvoiceSendTests`, `InvoicePdfTests`, `SalesWireTests`, `VersionTokenTests`, `SalesPriceListTests`.

---

## 2. Ödənişlər və debitor borclar (`/api/payments`)

Mənbə: `src/Modules/Payments/ErpCore.Modules.Payments/Endpoints/PaymentsEndpoints.cs`. Qeyd: qrup prefiksi `/api/payments`-dir, ona görə ödəniş yolu `/api/payments/payments`-dir.

### Endpoint-lər

| Metod + yol | İcazə | Sorğu gövdəsi | Uğurlu cavab | Nəticə |
|---|---|---|---|---|
| `POST /api/payments/payments` | `payments.write` | `PaymentBody` | `201` ödəniş obyekti | Təsdiqlənmiş qaiməyə və ya köhnə borca ödəniş qeyd edir. Mağazanın pərakəndə alıcısının qaiməsi üzrə yalnız qalan borcun hamısı: `409` `payments.retail_buyer_full_amount_required` (`number` və `owed` ilə) |
| `POST /api/payments/refunds` | `payments.refund` | `RefundBody`, `Idempotency-Key` başlığı məcburidir | `201` qaytarma obyekti | Kredit qaiməsindən sonra alıcıya çatası pulu qaytarır, ondan çoxunu yox. Nağd pul qaimə üzrə alınmış nağd pul həddində qaytarılır; artığı üçün `payments.reverse` də lazımdır, əks halda `409` `payments.cash_above_taken` |
| `POST /api/payments/payments/{id}/reverse` | `payments.reverse` | `PaymentReversalBody` | `201` ödəniş obyekti | Səhvən qeyd edilmiş ödənişi geri alır: əks məbləğli ikinci sətir yaranır, ödənişin özü qalır |
| `POST /api/payments/refunds/{id}/reverse` | `payments.reverse` | `PaymentReversalBody`, `Idempotency-Key` başlığı məcburidir | `201` qaytarma obyekti | Səhvən qeyd edilmiş qaytarmanı geri alır: əks məbləğli ikinci sətir yaranır, qaytarmanın özü qalır |
| `POST /api/payments/expenses` | `payments.out` | `ExpenseBody`, `Idempotency-Key` başlığı məcburidir | `201` xərc obyekti | Şirkətin kassadan və ya bankdan xərclədiyi pulu qeyd edir |
| `POST /api/payments/expenses/{id}/reverse` | `payments.out`, `payments.reverse` | `PaymentReversalBody`, `Idempotency-Key` başlığı məcburidir | `201` xərc obyekti | Səhvən qeyd edilmiş xərci geri alır: eyni nömrəli, əks məbləğli ikinci sətir yaranır |
| `GET /api/payments/expenses` | `payments.out` | — (`from`, `to`, `warehouseId`, `category`, `method` query, hamısı opsional) | `200` xərc siyahısı obyekti | Şirkətin xərcləri, yenidən köhnəyə, hər kateqoriyanın yekunu ilə |
| `GET /api/payments/expense-articles` | `payments.out` və ya `payments.articles` | — | `200` `{rows: [{id, code, name, builtIn, active, forShops}]}` | Xərcin nəyə çəkildiyini göstərən maddələr: hər şirkətdə olan beşi, sonra şirkətin öz maddələri ad üzrə, istifadədən çıxarılanlar da daxil |
| `POST /api/payments/expense-articles` | `payments.articles` | `{name, forShops}` (`forShops` opsional) | `201` maddə obyekti | Şirkətin öz maddəsini əlavə edir |
| `PUT /api/payments/expense-articles/{id}` | `payments.articles` | `{name, active, forShops}` | `200` maddə obyekti | Maddənin adını dəyişir, onu istifadədən çıxarır və ya geri qaytarır |
| `POST /api/payments/shop-expenses` | `payments.shop_expense` | `ShopExpenseBody`, `Idempotency-Key` başlığı məcburidir | `201` xərc obyekti | İstifadəçinin öz mağazasının bu gün kassadan ödədiyi pulu qeyd edir |
| `GET /api/payments/shop-expenses` | `payments.shop_expense` | — | `200` xərc siyahısı obyekti | Öz mağazasının bugünkü nağd xərcləri: mağazalar üçün açılmış maddələr üzrə olanlar və maddə sonradan bağlansa da, istifadəçinin özünün yazdıqları |
| `GET /api/payments/shop-expenses/articles` | `payments.shop_expense` | — | `200` `{rows: [{code, name, builtIn}]}` | Mağazalar üçün açılmış aktiv maddələr |
| `POST /api/payments/orders/{orderId}/advances` | `payments.write` | `AdvanceBody`, `Idempotency-Key` başlığı məcburidir | `201` avans obyekti | Müştəri sifarişi üzrə qaimədən əvvəl avans qəbul edir |
| `POST /api/payments/orders/{orderId}/advances/refunds` | `payments.refund` | `AdvanceRefundBody`, `Idempotency-Key` başlığı məcburidir | `201` avans obyekti | Sifariş üzrə saxlanılan pulu qaytarır, ondan çoxunu yox |
| `POST /api/payments/advances/{id}/reverse` | `payments.reverse` | `{reason}`, `Idempotency-Key` başlığı məcburidir | `201` avans obyekti | Səhvən qəbul edilmiş və ya qaytarılmış avansı geri alır: əks məbləğli ikinci sətir yaranır, birincisi qalır. `id` köhnə avansın `giveBacks` sətirlərindən biri də ola bilər |
| `POST /api/payments/advance-applications/{id}/reverse` | `payments.reverse` | `{reason}`, `Idempotency-Key` başlığı məcburidir | `201` `applications` obyektlərindən biri | Qaimənin istifadə etdiyi pulu sifarişə geri alır: qaimə üzrə borc yenidən yaranır, pul yenidən sifarişdə saxlanılır. Qaimə onu ikinci dəfə istifadə etmir. Köhnə avansın istifadəsini də (`uses[].id`) geri alır, onu sonra yenidən istifadə etmək olar; bəzi anbarlarla məhdudlaşan istifadəçi üçün bu, `404 payments.advance_not_found` qaytarır |
| `GET /api/payments/orders/{orderId}/advances` | `payments.read` | — | `200` sifarişin pulu obyekti | Sifariş üzrə nə qədər pul saxlanılır, daha nə qədər qəbul etmək olar və bütün sətirlər |
| `GET /api/payments/advances/held` | `payments.read` | — (`date` query, opsional) | `200` saxlanılan pul obyekti | Tarixin sonunda pul saxlanılan sifarişlər, köhnə proqramdan gətirilmiş avanslar və hər ikisinin cəmi |
| `GET /api/payments/tills` | `payments.out` | — | `200` kassa siyahısı obyekti | Hər kassadakı nağd pul, cəm və baş kitabın kassa hesabı |
| `GET /api/payments/month-end` | `payments.read`, `payments.out` və `ledger.read` | — (`month` = `yyyy-MM` query; verilməsə cari ay) | `200` `{month, from, to, currency, checks}` | [Ayın bağlanması](month-end.md) üzrə 5–7-ci yoxlamalar: nağd, kartla birlikdə bank, sifarişlər üzrə pul. Hər birində `number`, `key`, `documents`, `journal`, `difference` (`documents` - `journal`) və `matches` var. Həmçinin `tillsBelowZero` (`warehouseId`, `warehouseName`, `balance`: ayın son günündə sıfırdan aşağı olan kassalar) və `counts` (ayın `total` sayı və `differing`: `id`, `warehouseId`, `warehouseName`, `date`, `counted`, `expected`, `difference`, `reason`, ən yenisi birinci) |
| `GET /api/payments/tills/today` | `payments.out` | — (`warehouseId` və ya `noShop=true`; heç biri olmasa, bütün kassalar) | `200` kassa günü obyekti | Bu gün kassada nə baş verib |
| `POST /api/payments/till-counts` | `payments.write` | `warehouseId` (Guid; yalnız bir kassa mümkündürsə, yazılmaya bilər), `counted` (onluq mətn, sıfır və ya çox, ən çoxu iki onluq rəqəm), `Idempotency-Key` başlığı məcburidir | `201` kassa sayımı obyekti | Kassada sayılmış pul və yanında proqramın dediyi məbləğ. Pul hərəkət etmir |
| `POST /api/payments/till-counts/{id}/reason` | `payments.write`; yalnız sayan adam | `reason` (bir sətir, məcburi), `Idempotency-Key` başlığı məcburidir | `201` kassa sayımı obyekti | Sayım ilə proqram niyə fərqlənir; bir dəfə yazılır və dəyişdirilmir |
| `GET /api/payments/till-counts` | `payments.read` | — (`warehouseId`, `limit` 1–500, susmaya görə 50, `cursor`) | `200` `rows` olan obyekt; davamı varsa, `Next-Cursor` başlığı | Sayımlar, ən yenisi əvvəldə |
| `GET /api/payments/openings` | `payments.out` | — | `200` `{startDate, currency, rows}` | Şirkətin başlanğıc tarixi və başlanğıc rəqəmləri, geri alınanlar da daxil |
| `PUT /api/payments/openings/start-date` | `payments.opening` | `{date}` | `200` `{startDate}` | Şirkətin pulunu hansı günün əvvəlindən burada yazdığını təyin edir |
| `POST /api/payments/openings` | `payments.opening` | `OpeningBody`, `Idempotency-Key` başlığı məcburidir | `201` başlanğıc rəqəm obyekti | Kassanın və ya bankın başlanğıc pulunu bir dəfə qeyd edir |
| `POST /api/payments/openings/{id}/reverse` | `payments.opening` | `{reason}`, `Idempotency-Key` başlığı məcburidir | `201` başlanğıc rəqəm obyekti | Səhv rəqəmi öz tarixi ilə geri alır; sonra onu yenidən yazmaq olar |
| `POST /api/payments/transfers` | `payments.out` | `TransferBody`, `Idempotency-Key` başlığı məcburidir | `201` köçürmə obyekti | Şirkətin öz pulunu köçürür: kassadan kassaya, kassadan banka və ya bankdan kassaya |
| `GET /api/payments/transfers` | `payments.out` | — (`from`, `to`, `warehouseId` query, hamısı opsional) | `200` `{rows}` | Köçürmələr, yenidən köhnəyə; `warehouseId` hər iki tərəfi axtarır |
| `POST /api/payments/transfers/{id}/reverse` | `payments.out` və `payments.reverse` | `PaymentReversalBody`, `Idempotency-Key` başlığı məcburidir | `201` köçürmə obyekti | Səhvən yazılmış köçürməni geri alır: eyni nömrəli, əks məbləğli ikinci sətir yaranır |
| `POST /api/payments/owner-money` | `payments.out` | `OwnerMoneyBody`, `Idempotency-Key` başlığı məcburidir | `201` sahibkarın pulu obyekti | Sahibkarın kassaya və ya banka qoyduğu, yaxud götürdüyü pulu yazır |
| `GET /api/payments/owner-money` | `payments.out` | — (`from`, `to`, `warehouseId` query, hamısı opsional) | `200` `{rows}` | Sahibkarın pulu, yenidən köhnəyə |
| `POST /api/payments/owner-money/{id}/reverse` | `payments.out` və `payments.reverse` | `PaymentReversalBody`, `Idempotency-Key` başlığı məcburidir | `201` sahibkarın pulu obyekti | Belə yazılışı eyni qayda ilə geri alır |
| `GET /api/payments/payables` | `payments.out` və `inventory.cost.read` | — | `200` borclar obyekti | Şirkətin mala görə kimə borclu olduğu, ən köhnə borc birinci. |
| `GET /api/payments/payables/{supplierId}` | `payments.out` və `inventory.cost.read` | — | `200` bir təchizatçının borcları | Bir təchizatçıya tam ödənilməmiş borclar. |
| `POST /api/payments/supplier-payments` | `payments.out` və `inventory.cost.read` | `SupplierPaymentBody`, `Idempotency-Key` başlığı məcburidir | `201` təchizatçıya ödəniş obyekti | Təchizatçıya kassadan və ya bankdan ödəyir. |
| `GET /api/payments/supplier-payments` | `payments.out` | — (`from`, `to`, `supplierId`, `method`, `limit`, `cursor` query, hamısı opsional) | `200` `{rows}`, `limit` ilə həm də `Next-Cursor` başlığı | Təchizatçılara ödənişlər, yenidən köhnəyə; `limit` (1-500) ilə səhifə-səhifə. |
| `GET /api/payments/supplier-payments/totals` | `payments.out` | — (`from`, `to`, `supplierId`, `method` query, hamısı opsional) | `200` `{currency, count, total, methods: [{method, count, amount}]}` | Təchizatçılara ödənişlərin üsullar üzrə yekunu, bir səhifə yox, bütün dövr üçün; ləğv öz ödənişini çıxır |
| `POST /api/payments/supplier-payments/{id}/reverse` | `payments.out` və `payments.reverse` | `PaymentReversalBody`, `Idempotency-Key` başlığı məcburidir | `201` təchizatçıya ödəniş obyekti | Belə ödənişi geri alır: eyni nömrəli, əks məbləğli ikinci sətir yaranır |
| `GET /api/payments/supplier-opening-debts` | `payments.out` və `inventory.cost.read` | — | `200` `{rows}` | Başlanğıc tarixində təchizatçılara olan borclar: `amount` yazıldığı kimi, `paid` və `remaining`; geri alınanlar göstərilmir |
| `POST /api/payments/supplier-opening-debts` | `payments.opening` | `SupplierOpeningDebtsBody`, `Idempotency-Key` başlığı məcburidir | `201` `{rows}` | Həmin borcları yazır: ya bütün sətirlər, ya heç biri |
| `POST /api/payments/supplier-opening-debts/{id}/reverse` | `payments.opening` | `{reason}`, `Idempotency-Key` başlığı məcburidir | `201` ilkin borc obyekti | Səhv borcu öz tarixi ilə geri alır |
| `GET /api/payments/supplier-opening-debts/import/template` | `payments.opening` | — (`language` query: `en`, `az`, `uk` və ya `pl`; başqa dəyər üçün `en`) | `200` XLSX | Təchizatçılara ilkin borcları yazmaq üçün doldurulacaq fayl; ayrıca vərəq sütunları izah edir |
| `POST /api/payments/supplier-opening-debts/import/columns` | `payments.opening` | faylın özü; `columns`, `headerRow`, `keepTotals` və `language` query (opsional) | `200` baxış | Faylın sütunlarının nə olacağını göstərir, heç nə saxlamır |
| `POST /api/payments/supplier-opening-debts/import` | `payments.opening` | faylın özü (`text/csv` və ya XLSX content type) | `200` yoxlama nəticəsi | Faylı yoxlayır, heç nə saxlamır: hər sətir `new`, `empty` və ya `invalid` olur |
| `POST /api/payments/supplier-opening-debts/import/apply` | `payments.opening` | eyni; `Idempotency-Key` başlığı məcburidir | `200` yükləmə nəticəsi | Faylı yükləyir: ya hamısını, ya heç nəyi |
| `GET /api/payments/opening-debts` | `payments.read` | — (`customerId` query, opsional) | `200` `{rows}`, köhnə borc obyektləri | Alıcıların geri alınmamış köhnə borcları, ən köhnə sənəddən başlayaraq |
| `POST /api/payments/opening-debts` | `payments.opening` | `{lines}`, `Idempotency-Key` başlığı məcburidir | `201` `{rows}` | Şirkətin başlanğıc tarixində alıcıların artıq olan borclarını yazır: 1–100 borc, ya hamısı, ya heç biri |
| `POST /api/payments/opening-debts/{id}/reverse` | `payments.opening` | `{reason}`, `Idempotency-Key` başlığı məcburidir | `201` köhnə borc obyekti | Səhv yazılmış borcu öz tarixi ilə geri alır; sonra onu yenidən yazmaq olar |
| `GET /api/payments/opening-debts/import/template` | `payments.opening` | — (`language` query: `en`, `az`, `uk` və ya `pl`; başqa dəyər üçün `en`) | `200` XLSX | Alıcıların köhnə borclarını yazmaq üçün doldurulacaq fayl; ayrıca vərəq sütunları izah edir |
| `POST /api/payments/opening-debts/import/columns` | `payments.opening` | faylın özü; `columns`, `headerRow`, `keepTotals` və `language` query (opsional) | `200` baxış | Faylın sütunlarının nə olacağını göstərir, heç nə saxlamır |
| `POST /api/payments/opening-debts/import` | `payments.opening` | faylın özü (`text/csv` və ya XLSX content type) | `200` yoxlama nəticəsi | Faylı yoxlayır, heç nə saxlamır: hər sətir `new`, `empty` və ya `invalid` olur |
| `POST /api/payments/opening-debts/import/apply` | `payments.opening` | eyni; `Idempotency-Key` başlığı məcburidir | `200` yükləmə nəticəsi | Faylı yükləyir: ya hamısını, ya heç nəyi |
| `GET /api/payments/opening-advances` | `payments.read` | — (`customerId` query, opsional) | `200` `{rows}`, köhnə avans obyektləri | Alıcıların başlanğıc tarixinə qədər əvvəlcədən ödədiyi, geri alınmamış məbləğlər, ən köhnə sənəddən başlayaraq |
| `POST /api/payments/opening-advances` | `payments.opening` | `{lines}`, `Idempotency-Key` başlığı məcburidir | `201` `{rows}` | Həmin avansları yazır: 1–100 avans, ya hamısı, ya heç biri |
| `POST /api/payments/opening-advances/{id}/reverse` | `payments.opening` | `{reason}`, `Idempotency-Key` başlığı məcburidir | `201` köhnə avans obyekti | Səhv yazılmış avansı öz tarixi ilə geri alır; sonra onu yenidən yazmaq olar. Qaimə onu istifadə edirsə və ya ondan pul qaytarılıbsa, `409 payments.opening_advance_in_use` (`invoices` qaimələri, `givenBackOn` günləri göstərir) |
| `POST /api/payments/opening-advances/{id}/uses` | `payments.reverse` | `{invoiceId, amount}`, `Idempotency-Key` başlığı məcburidir | `201` `applications` obyektlərindən biri | Həmin müştərinin təsdiqlənmiş qaiməsini köhnə avansdan ödəyir. Pul hərəkət etmir. Bəzi anbarlarla məhdudlaşan istifadəçi `403 access.out_of_scope` alır |
| `POST /api/payments/opening-advances/{id}/refunds` | `payments.refund` | `{method, amount, reason, warehouseId, employeeId}`, `Idempotency-Key` başlığı məcburidir | `201` avans obyekti, `kind` `refund`, `openingAdvanceId` ilə, `orderId` olmadan | Köhnə avansın pulunu müştəriyə qaytarır. Nağd üçün `payments.reverse` də lazımdır. `/api/payments/advances/{id}/reverse` ilə ləğv olunur. Bəzi anbarlarla məhdudlaşan istifadəçi `403 access.out_of_scope` alır |
| `GET /api/payments/payments` | `payments.read` | — (`invoiceId`, `openingDebtId`, `from`, `to`, `method`, `limit`, `cursor` query, hamısı opsional) | `200` ödəniş massivi | Şirkətin ödənişləri və müştəri sifarişləri üzrə alınmış və qaytarılmış pul, yenidən köhnəyə; `invoiceId` və ya `openingDebtId` ilə yalnız həmin qaimənin və ya borcun ödənişləri. `limit` (1-500) ilə səhifələnir: `Next-Cursor` cavab header-ini `cursor` kimi geri göndərin; `limit` olmadan bütün sətirlər |
| `GET /api/payments/payments/totals` | `payments.read` | — (`invoiceId`, `openingDebtId`, `from`, `to`, `method` query, hamısı opsional) | `200` `{currency, count, total, methods: [{method, count, amount}]}` | Ödəniş siyahısının üsullar üzrə yekunu, bir səhifə yox, bütün dövr üçün: qaytarılmış və ləğv edilmiş pul çıxılır. Filtrlər siyahının filtrləridir; bəzi anbarlarla məhdudlaşdırılmış üzv gördüyü sətirlərin cəmini alır |
| `GET /api/payments/day-totals` | `payments.read` | — (`date`, `warehouseId` query, hər ikisi opsional) | `200` günün yekunu obyekti | Bir tarix üçün qeyd edilmiş pul: üsul üzrə, şəxs və kassa üzrə, sətir-sətir. Bəzi anbarlarla məhdudlaşdırılmış üzv öz anbarının `warehouseId` dəyərini göstərməlidir, əks halda `403 access.out_of_scope` |
| `GET /api/payments/day-totals/till` | `payments.read`; anbar məhdudiyyəti olmayan üzvə `payments.out` da lazımdır | — (`warehouseId` query, məcburi) | `200` kassa günü obyekti | Bu gün bir mağazanın kassasında olmalı olan pul. Məhdudlaşdırılmış üzv öz anbarını göstərir |
| `GET /api/payments/day-totals/unpaid` | `payments.read` | — (`warehouseId` query, məcburi; `date` query, opsional) | `200` `{ date, totals: [{ amount, currency }], invoices: [{ invoiceId, number, customerId, customerName, amount, outstanding, currency }] }` | Bir mağazanın həmin tarixli (`date` olmadan, bu günkü) təsdiqlənmiş və hələ borclu qalan qaimələri. Məhdudlaşdırılmış üzv öz anbarını göstərir |
| `GET /api/payments/unpaid-retail` | `payments.read` | — (`warehouseId` query, opsional) | `200` `{ currency, total, invoices: [{ invoiceId, number, outstanding }] }` | Mağazaların pərakəndə alıcılarına yenidən borclu qalan satışlar, tarixindən asılı olmayaraq; bəzi mağazalarla məhdudlaşdırılmış üzvə verilmir |
| `GET /api/payments/receivables/{invoiceId}` | `payments.read` | — | `200` debitor obyekti | Bir qaimənin ödənilməli qalığını oxuyur |
| `GET /api/payments/receivables` | `payments.read` | — (`invoiceId` query, təkrarlanır, ən çoxu 100) | `200` `{ invoiceId, gross, credited, paid, outstanding, currency }` massivi | Bir neçə qaimənin ödənilməli qalığı. Qaralamalar, kredit qaimələri, naməlum id-lər və üzvün anbarlarından kənar qaimələr cavaba daxil edilmir; 100-dən çox olsa, `400 payments.too_many_invoices` |
| `GET /api/payments/customers/{id}/debt` | `payments.read` | — | `200` müştəri borcu obyekti | Bir müştərinin ümumi borcu: bütün mağazaların təsdiqlənmiş qaimələri və köhnə borclar |
| `POST /api/payments/customers/{id}/payment` | `payments.write` | `CustomerPaymentBody`, `Idempotency-Key` başlığı məcburidir | `201` müştəri ödənişi obyekti | Həmin borca bu gün pul alır: ən köhnə sənəddən, hər sənədə bir ödəniş, ya hamısı, ya heç biri |

**Rollar:** `payments.read` — Administrator, Mühasib, Satış, Kassir. `payments.write` və `payments.refund` — Administrator, Mühasib, Satış, Kassir. `payments.reverse` — Administrator, Mühasib. `payments.opening` — Administrator. `payments.out` — Administrator; bu icazə yaranandan sonra açılan şirkətlərdə Mühasib də. `payments.articles` — Administrator. `payments.shop_expense` — Administrator, Satıcı-menecer, Mağaza xərci. Bəzi anbarlarla məhdudlaşdırılmış və `payments.reverse` icazəsi olmayan istifadəçi kassada olandan artıq nağd pul çıxarmaq istəsə, `409 payments.till_not_enough` alır (mağaza xərci, xərc, pulun qaytarılması, sifariş avansının qaytarılması, köçürmə, sahibkara verilən pul).

### Sorğu / cavab

- **`PaymentBody`**: `invoiceId` (Guid) və `openingDebtId` (Guid: alıcının köhnə borcu) sahələrindən dəqiq biri (bəzi anbarlarla məhdudlaşdırılmış üzv köhnə borc üçün `404 payments.opening_debt_not_found` alır), `paymentDate` (string `yyyy-MM-dd`, məcburi; bəzi anbarlarla məhdudlaşdırılmış üzv onu göndərməyə bilər və şirkətin bu günü yazılır), `method` (string, məcburi), `amount` (onluq sətr, məcburi), `warehouseId` (Guid, opsional: kassa, yalnız `cash` və `card` üçün), `employeeId` (Guid, opsional: aktiv işçi; göstərilməsə, sizin özünüz). `method`: `cash`, `card` və ya `bank`.
- **`RefundBody`**: `invoiceId`, `method`, `amount` yuxarıdakı kimi, `refundDate` (`card` və `bank` üçün məcburi, `cash` üçün olmaz; bəzi anbarlarla məhdudlaşdırılmış üzv onu göndərməyə bilər), `warehouseId` (opsional), `employeeId` (opsional).
- **`ExpenseBody`**: `date` (`yyyy-MM-dd`, məcburi, şirkətin bu günündən sonra olmaz; bəzi anbarlarla məhdudlaşdırılmış üzv onu göndərməyə bilər və bu gün yazılır), `category` (məcburi: aktiv maddənin `code` dəyəri: `rent`, `salary`, `transport`, `utilities`, `other` və ya şirkətin əlavə etdiyi maddə), `method` (məcburi: `cash` və ya `bank`), `amount` (onluq sətr, məcburi), `warehouseId` (Guid: pulu ödəyən kassanın mağazası; şirkətin bir neçə aktiv anbarı varsa, `cash` üçün məcburidir, `bank` üçün olmaz), `employeeId` (opsional), `comment` (opsional, bir sətirdə 500 simvola qədər).
- **`ShopExpenseBody`**: `category` (məcburi: mağazalar üçün açılmış maddə), `amount` (onluq sətr, məcburi), `warehouseId` (yalnız istifadəçi bir neçə mağaza ilə məhdudlaşdırılıbsa), `employeeId` (opsional), `comment` (opsional). Tarix şirkətin bu günüdür, üsul `cash`-dır. Öz mağazası istifadəçinin məhdudlaşdırıldığı mağazadır, yaxud şirkətin yeganə aktiv mağazası.
- **`AdvanceBody`**: `method` (`cash`, `card` və ya `bank`, məcburi), `amount` (onluq sətr, məcburi), `date` (opsional: yalnız şirkətin bu günü qəbul olunur, əks halda `400` `payments.advance_date_today`, bəzi anbarlarla məhdudlaşan istifadəçi üçün isə `409` `payments.date_not_today`), `warehouseId` (opsional: kassa, yalnız `cash` və `card` üçün; göstərilməsə, sifarişin anbarı), `employeeId` (opsional). Saxlanılan pul sifarişin hələ təsdiqlənmiş qaiməyə düşməmiş mallarının dəyərindən çox ola bilməz. Avansı yalnız ƏDV ödəyicisi olmayan şirkət qəbul edir. Alınmış puldan qaytarılmış pul çıxılanda sıfır qalırsa, satış limiti olan istifadəçi bugünkü qiymət siyahısı ilə yoxlanılır; bundan sonra sifariş öz qiymətlərini saxlayır.
- **`AdvanceRefundBody`**: `method`, `amount`, `warehouseId`, `employeeId` yuxarıdakı kimi, `reason` (məcburi, bir sətirdə 1–500 simvol). Tarix şirkətin bu günüdür. Nağd pul sifariş üzrə alınmış nağd pul qədər qaytarılır; bundan sifariş üzrə artıq qaytarılmış nağd pul və sifarişin qaimələri üzrə onların öz nağd ödənişlərindən artıq qaytarılmış nağd pul çıxılır. Daha çoxu üçün `payments.reverse` də lazımdır, əks halda `409` `payments.cash_above_taken`.
- **`PaymentReversalBody`**: `date` (`yyyy-MM-dd`, məcburi; geri alınan ödənişin və ya qaytarmanın tarixindən əvvəl olmaz, şirkətin bu günündən, həmin sətrin öz tarixi daha gecdirsə, o tarixdən sonra olmaz), `reason` (məcburi, bir sətirdə 1–500 simvol, kənar boşluqlar silinir).
- **Ödəniş cavabı**: `id`, `invoiceId` (sifarişin pulunda və köhnə borca ödənişdə `null`), `paymentDate`, `method`, `amount`, `currency`, `createdAt`, `createdBy`, `kind` (`payment` və ya `refund`, geri alma sətrində `payment_undo` və ya `refund_undo`; müştəri sifarişi üzrə `advance` və ya `advance_refund`, geri alma sətrində `advance_undo` və ya `advance_refund_undo`; qaytarılan pulun `amount` dəyəri hər ikisində mənfidir), `warehouseId`, `reversesId` (geri alma sətrində: hansı ödənişi və ya qaytarmanı geri aldığı; `amount` əks işarəlidir), `reversedById` (ödənişdə və ya qaytarmada: onu geri alan sətir), `reason` (geri almanın səbəbi), `employeeId` və `employeeName` (həmin gündəki ad; işçilər siyahısından əvvəl qeyd edilmiş sətirlərdə boşdur), `orderId` və `orderNumber` (sifarişin pulunda; qalanlarında `null`), `customerId` (sifarişin pulunda, köhnə borca ödənişdə və köhnə avansın pulunda; qalanlarında `null`), `openingDebtId` (köhnə borca ödənişdə; qalanlarında `null`), `openingAdvanceId` (köhnə avansdan qaytarılan pulda, `kind` `advance_refund`, və onun ləğvində; qalanlarında `null`), `oldNumber` və `customerName` (bu ikisinin sətirlərində; qalanlarında `null`).
- **Xərc cavabı**: `id`, `number` (`XR/2026/0001`; geri alma onu təkrarlayır), `date`, `category`, `categoryName` (həmin gündəki ad; beş hazır maddədə `null`, onların adını proqram özü yazır), `method`, `amount`, `currency`, `warehouseId`, `warehouseName`, `employeeId`, `employeeName`, `comment`, `reversesId`, `reversedById`, `reason`, `books` (`posted`, `pending`, jurnal rədd edibsə `failed`), `createdAt`, `createdBy`. Siyahı `{rows, totals: [{category, categoryName, amount}], total, currency}` formasındadır, `totals` içində `categoryName` indiki addır; geri alma yekunları azaldır.
- **Avans cavabı**: `id`, `orderId`, `kind` (`received` və ya `refund`; `refund` üçün `amount` mənfidir), `date`, `method`, `amount`, `currency`, `warehouseId`, `reversesId`, `reversedById`, `reason`, `employeeId`, `employeeName`, `createdAt`, `createdBy`.
- **Sifarişin pulu cavabı**: `orderId`, `currency`, `held` (qəbul edilən, çıxılsın qaytarılan və qaimələrdə istifadə olunan), `canTake` (açıq malların dəyərindən saxlanılan pul çıxılır, nəticə 0-dan aşağı düşmür; şirkət ƏDV ödəyicisidirsə, sifariş silinmək üçün işarələnibsə və ya anbarı yoxdursa, `0.00`. Hesablar planında `customer_advances` üçün hesabın olub-olmadığını yoxlamır: hesab yoxdursa, pul qəbulu `ledger.role_unmapped` ilə rədd edilir), `rows` (avans obyektləri, yenidən köhnəyə), `applications` (`{id, orderId, openingAdvanceId, invoiceId, date, amount, reversesId, reversedById, reason, createdAt, createdBy}`, təsdiqlənmiş qaimələrin istifadə etdiyi məbləğlər; geri alan sətir mənfidir; köhnə avansın istifadəsində `orderId`, sifariş pulunun istifadəsində `openingAdvanceId` null olur).
- **`OpeningBody`**: `method` (`cash` və ya `bank`, məcburi), `amount` (onluq sətr, məcburi, sıfır və ya daha çox), `warehouseId` (kassa, yalnız `cash` üçün; şirkətin bir aktiv anbarı varsa və ya heç biri yoxdursa, buraxıla bilər), `date` (`yyyy-MM-dd`, mağaza kassası üçün məcburi: şirkətin başlanğıc tarixindən əvvəl və bu günündən sonra olmaz; bank başlanğıc tarixini götürür).
- **`TransferBody`**: `date` (`ExpenseBody`-dəki kimi), `fromMethod` və `toMethod` (`cash` və ya `bank`, məcburi), `amount` (onluq sətr, məcburi), `fromWarehouseId` və `toWarehouseId` (Guid: kassanın mağazası; `bank` üçün olmaz; şirkətin bir aktiv anbarı varsa və ya heç biri yoxdursa, buraxıla bilər), `fromNoShop` (`true` mağazasız yazılmış nağd puldan götürür), `employeeId` (opsional), `comment` (opsional, bir sətirdə 500 simvola qədər). Bəzi anbarlarla məhdudlaşan istifadəçi pulu öz kassasından istənilən kassaya köçürür, bankdan və ya banka isə köçürə bilməz.
- **`OwnerMoneyBody`**: `date` (yuxarıdakı kimi), `direction` (`in`: sahibkar pul qoyur; `out`: götürür), `method` (`cash` və ya `bank`), `amount`, `warehouseId` (yalnız `cash` üçün), `employeeId`, `comment`.
- **`SupplierPaymentBody`**: `supplierId`, `date` (yuxarıdakı kimi), `method` (`cash` və ya `bank`), `amount`, `owed` (sizə göstərilən borc), `warehouseId` (yalnız `cash` üçün), `employeeId`, `comment`.
- **`SupplierOpeningDebtsBody`**: `lines`, 1–100 sətir `{supplierId, amount}`; bir sətir rədd ediləndə cavabda `line` olur (1-dən).
- **Köçürmə cavabı**: `id`, `number` (`PK/2026/0001`; geri alma onu təkrarlayır), `date`, `fromMethod`, `fromWarehouseId`, `fromWarehouseName`, `toMethod`, `toWarehouseId`, `toWarehouseName`, `amount` (geri almada mənfi), `currency`, `employeeId`, `employeeName`, `comment`, `reversesId`, `reversedById`, `reason`, `books` (iki kassa arasında `none`: baş kitabda bir kassa hesabı var, yazılası heç nə yoxdur), `createdAt`, `createdBy`.
- **Sahibkarın pulu cavabı**: `id`, `number` (`SP/2026/0001`), `date`, `direction`, `method`, `warehouseId`, `warehouseName`, `amount` (geri almada mənfi), qalanları köçürmədəki kimi.
- **Borclar cavabı** (`payables`): `total`, `suppliers`, `rows` (`{supplierId, supplierName, receipts, since, owed}`; `supplierId` olmayan sətir təchizatçısı göstərilməyən mallardır, onlar burada ödənilmir), `currency`. `owed` ilkin borc və təsdiqlənmiş mədaxillərdir, çıxılsın ödənişlər. Bir təchizatçı (`payables/{supplierId}`): `supplierId`, `supplierName`, `owed`, `since`, ödənişlərin bağladığı ardıcıllıqla `debts` (`{kind, id, number, date, warehouseId, warehouseName, amount, paid, owed}`, `kind` `opening` və ya `receipt`-dir), `currency`.
- **Təchizatçıya ödəniş cavabı**: `id`, `number` (`TO/2026/0001`), `date`, `supplierId`, `supplierName`, `method`, `warehouseId`, `warehouseName`, `amount` (geri almada mənfi), qalanları köçürmədəki kimi.
- **İlkin borc cavabı**: `id`, `supplierId`, `supplierName`, `entryDate`, `amount`, `currency`, `reversesId`, `books`.
- **Kassa siyahısı cavabı** (`tills`): `rows` (`{warehouseId, name, active, startDate, balance, hasMoney}`; mağazasız yazılmış nağd pulda `warehouseId` `null`-dur), `total`, `bookBalance`, `currency`. Məkanla məhdudlaşdırılmış istifadəçi öz kassalarını, `total` və `bookBalance` üçün isə `null` alır.
- **Kassa günü cavabı** (`tills/today`, `day-totals/till`): `date`, `start`, `sales`, `returned`, `advancesIn`, `advancesBack`, `expenses`, `supplierPayments`, `transfers` (kassaya köçürülən, çıxılsın kassadan köçürülən), `ownerMoney` (qoyulan, çıxılsın götürülən), `now`, `waiting` (`{count, amount}`: hələ jurnalda olmayan), `currency`. `now` = `start` + `sales` − `returned` + `advancesIn` − `advancesBack` − `expenses` − `supplierPayments` + `transfers` + `ownerMoney`.
- **Kassa sayımı cavabı** (`till-counts`): `id`, `warehouseId` və `warehouseName` (mağazası olmayan şirkətdə `null`), `date` (şirkətin günü), `counted`, `expected` (həmin anda kassada olmalı pul), `difference` (`counted` − `expected`; pul çatışmırsa, mənfidir), `currency`, `reason` (yazılana qədər `null`), `canGiveReason` (fərq var, səbəb yoxdur və sayan adam baxırsa, `true`), `createdAt`, `createdBy`. Məkanla məhdudlaşdırılmış istifadəçi öz kassalarının bütün sayımlarını, `payments.out` hüququ olan hamısını, qalanlar isə yalnız özlərinin saydığını alır.
- **Başlanğıc rəqəm cavabı**: `id`, `method`, `warehouseId`, `warehouseName`, `date`, `amount` (geri almada mənfi), `currency`, `reversesId`, `reversedById`, `reason`, `books`, `createdAt`, `createdBy`.
- **Debitor cavabı** (`receivables`): `invoiceId`, `gross`, `credited`, `paid`, `outstanding`, `currency`, `refundable`, `latestDocumentDate` — məbləğlər onluq sətrdir.
- **Müştəri borcu** (`customers/{id}/debt`): `customerId`, `customerName`, `currency`, `total` (ödənilməli olan hər şey), `here` (çağıranın ala biləcəyi), `retailBuyer`, `rows` (`{kind, id, number, date, remaining}`, ən köhnədən, `here` bunlardan ibarətdir; `kind` `invoice` və ya `opening_debt`), `oldAdvance` (müştərinin köhnə avanslarından qalan, `total`-dan çıxılmır; bəzi anbarlarla məhdudlaşan üzv və pərakəndə alıcı üçün null). Bəzi anbarlarla məhdudlaşan üzv öz qaimələrini və köhnə borcları alır. Mağazanın pərakəndə alıcısı üçün `total` və `here` `0.00`-dır, `rows` boşdur.
- **`CustomerPaymentBody`**: `method` (`cash`, `card` və ya `bank`), `amount` (onluq sətir), `warehouseId` (istəyə bağlı, kassa), `employeeId` (istəyə bağlı). Tarix göndərilmir: server şirkətin bugünkü tarixini yazır. **Cavab:** `customerId`, `paymentDate`, `method`, `amount`, `currency`, `warehouseId`, `rows` (`{id, kind, documentId, number, amount}`, hər ödəniş üçün bir sətir). Hər ödəniş adi ödəniş kimi geri alınır.
- **İki borc marşrutunun imtinaları:** `404` `payments.customer_not_found`; `409` `payments.exceeds_customer_debt` (burada alına biləndən çox), `payments.retail_buyer_by_invoice` (mağazanın pərakəndə alıcısı hər qaiməni qaimənin özündən ödəyir), `payments.customer_bank_not_here` (bəzi anbarlarla məhdudlaşan üzv `bank` istəyir). Mənbə: `CustomerDebtEndpoints.cs`, `CustomerDebtService.cs`.
- **Günün yekunu cavabı** (`day-totals`): `date`, `currency`; `cash`, `card` və `bank`, hər biri `{in, back, undone: {count, amount}, result}`, burada `result` = `in` − `back` + `undone.amount`; `people` (hər `createdBy` və `warehouseId` üçün bir qeyd, eyni üç üsulla); həmin tarixin sətirləri `rows` və `otherDate` (həmin gün daxil edilib, tarixi başqadır; heç bir yekuna düşmür), hər sətir `{kind, id, invoiceId, warehouseId, date, method, amount, createdAt, createdBy, reversesId, orderId, orderNumber, customerId, openingDebtId, openingAdvanceId, oldNumber, customerName}`; `paidFromAdvances` `{total, orders: [{orderId, number, customerId, amount}], openingAdvances: [{id, number, customerId, amount}]}`: həmin tarixdə qaimələrin istifadə etdiyi sifariş pulu və köhnə avanslar, onlardan geri götürülən çıxılmaqla; alınan gün sayıldığı üçün heç bir yekuna düşmür. Sifariş üzrə alınan pul `in`, sifariş üzrə və ya köhnə avansdan qaytarılan pul `back` sırasındadır. Geri alma öz tarixində `undone`-dadır, heç vaxt `in` və ya `back`-də deyil. `date` olmadan şirkətin bu günü götürülür; oxunmayan və ya 2000–2100 aralığından kənar tarix `400 payments.date_invalid` qaytarır. `warehouseId` yalnız həmin kassanın sətirlərini saxlayır; kassası olmayan sətirlər yalnız onsuz görünür, `paidFromAdvances` isə həmin anbarın sifarişlərini saxlayır, köhnə avansları yox.
- **Saxlanılan pul cavabı** (`advances/held`): `date`, `currency`, `total`, `orders` (`{orderId, number, customerId, amount}`), `openingAdvances` (`{id, number, customerId, amount}`, [köhnə proqramdakı avanslar](old-debts.md#müştərilərin-başlamazdan-əvvəl-ödədiyi-avanslar)), hər birinin qalığı `date` gününün sonuna hesablanır (göstərilməsə, şirkətin bu günü). Bəzi anbarlarla məhdudlaşan istifadəçi yalnız həmin anbarların sifarişlərini alır, köhnə proqramdakı avansları almır; `total` onun aldığı sətirlərin cəmidir.
- **Köhnə borclar** (`opening-debts`): Azərbaycanda və ya Ukraynada olan, həm başlanğıc tarixində, həm də bu gün ƏDV ödəyicisi olmayan şirkət üçün. `lines`: `customerId`, `number` (köhnə sənədin nömrəsi, 64 simvoladək), `documentDate` (başlanğıc tarixindən əvvəl), `dueDate` (opsional, `documentDate`-dən əvvəl olmur), `amount` (sıfırdan böyük onluq sətir). Bir sətrin rəddində `line` (1-dən) və `/lines/{index}/{field}` sahəsi olur. **Köhnə borc obyekti**: `id`, `customerId`, `customerName`, `number`, `documentDate`, `dueDate`, `entryDate` (başlanğıc tarixi), `amount` (geri almada mənfi), `paid`, `remaining`, `currency`, `reversesId`, `books` (`posted`, `pending`, `failed`).
- **Köhnə avanslar** (`opening-advances`): köhnə borcları yaza bilən, hesablar planında `customer_advances` rolunun hesabı da olan şirkət üçün (`409 payments.opening_advance_no_account`). `lines`: `customerId`, `amount` (sıfırdan böyük onluq sətir), `number` (opsional, 64 simvoladək; yazılmasa, "Köhnə avans" və ya "Старий аванс"), `documentDate` (opsional, başlanğıc tarixindən əvvəl; yazılmasa, ondan bir gün əvvəl). Rədd cavabı bütün səhv sətirləri `lineFaults`-da göstərir (`line` 1-dən, `field`, `code`). **Köhnə avans obyekti**: `id`, `customerId`, `customerName`, `number`, `documentDate`, `entryDate` (başlanğıc tarixi), `amount` (geri almada mənfi), `currency`, `reversesId`, `books` (`posted`, `pending`, `failed`), `left` (nə istifadə olunmuş, nə də qaytarılmış qalıq), `uses` (`{id, invoiceId, invoiceNumber, date, amount}`, geri alınmamış istifadələr, ən köhnədən), `giveBacks` (`{id, date, method, amount, warehouseId}`, ləğv olunmamış qaytarmalar, ən köhnədən; `amount` müsbətdir). **İstifadənin** tarixi şirkətin bu günüdür; qaimənin, başlanğıc tarixinin və ya avansın son istifadəsinin tarixi daha sonradırsa, həmin tarixdir. `409` ilə rədd edilir: `payments.opening_advance_other_customer`, `payments.opening_advance_exceeds_left` (məbləğ qaimənin borcundan da çoxdursa, `aboveInvoice` true olur), `payments.opening_advance_exceeds_invoice`, `payments.original_not_booked`; avansı geri alan sətir üçün `422 payments.opening_advance_is_undo`. **Qaytarılan pulun** tarixi şirkətin bu günüdür; avansın son tarixi daha sonradırsa, həmin tarixdir. `409` ilə rədd edilir: `payments.opening_advance_exceeds_left` (pul nağd da verilə bilmirsə, `cashRefused` true olur), `payments.opening_advance_cash_right` (`payments.reverse` olmadan nağd), `payments.original_not_booked`. Bəzi anbarlarla məhdudlaşan istifadəçi `403 access.out_of_scope` alır.
- **Borc faylları** (dörd `opening-debts/import` və dörd `supplier-opening-debts/import` marşrutu; `OpeningDebtImportEndpoints.cs`, `DebtFileWire.cs`): gövdə faylın özüdür, XLSX və ya CSV (UTF-8), ən çox 2 MB və 2000 sətir. Borcları əl ilə yaza bilən şirkətlər faylı da yükləyə bilər. Sütunlar: `customer` və ya `supplier`, `taxId`, `amount`, `number`, `documentDate`, `dueDate`; şablonun dörd dildəki adları və başqa proqramların adları da qəbul olunur. Alıcı və ya təchizatçı VÖEN-ə görə, VÖEN yoxdursa, tam ada görə tapılır (böyük-kiçik hərf fərqi nəzərə alınmır); heç kim yaradılmır və təxmin edilmir. VÖEN və sənədin nömrəsi rəqəm xanası ola bilər: ən çox 15 rəqəmli tam ədədin rəqəmləri götürülür, heç kimdə olmayan VÖEN isə ölkənin tələb etdiyi uzunluğa qədər əvvəlinə sıfırlar əlavə edilərək bir də axtarılır (`AZ`, `PL` 10, `UA` 8 və 10, `DE` 9). Başqa ədəd `metadata.import_cell_not_text` ilə rədd edilir. Tapılmayan sətirdə `nearest` yeganə yaxın addır, yalnız ipucudur. Sətirdəki VÖEN heç kimdə yoxdursa, amma ad kimdəsə varsa, `sameName[]` onları göstərir (`name`, `parties.read` icazəsi olana həm də `taxId`; ən çox 3) və `nearest` verilmir. Ad və ya nömrə çatmayanda `notLoaded[]` onu saxlaya bilən, amma yüklənməyən sütunların başlıqlarıdır. Mətn xanasındakı məbləğdə hər iki işarə ola bilər, əgər sonuncudan sonra düz iki rəqəm varsa (`1.250,00`). Yoxlama, yükləmə və `/columns` opsional `columns=1:customer,2:amount,5:-` (`-` yüklənmir), `headerRow` (1–10) və `keepTotals=true` qəbul edir; səhv yazılmış seçim `400` `metadata.import_choice_invalid` olur. Tanınmayan sütun və ya çatmayan ad və məbləğ `400` `metadata.import_header_invalid` olur; `Saldo` kimi qalıq sütunu da (`balance`), `columns` onun `amount` olduğunu deməyənə qədər. `/columns` cavabında təchizatçı faylının sənəd sütunları `not_kept` ilə göstərilir. Cavablarda `headerRow`, buraxılan yekun sətirləri `totals` və `remembered` var. Seçimlər şirkət üzrə, müştəri və təchizatçı faylları üçün ayrıca saxlanır. Yükləməni başqa sütunlarla təkrar edəndə yeni `Idempotency-Key` götürün.
  - **Alıcılar**: nömrəsi və tarixi olmayan sətir alıcının ümumi borcudur. Ona `totalNumber` nömrəsi (Azərbaycanda `Köhnə borc`) və `totalDate` tarixi, yəni başlanğıc tarixindən əvvəlki gün verilir. Fayl alıcının başqa köhnə borclarının yanına ümumi borc, ümumi borcun yanına isə ayrı sənəd əlavə etmir. Yoxlama `entryDate`, `currency`, `totalNumber`, `totalDate`, `counts` və `rows[]` (`row`, `outcome`, `name`, `customerId`, `customerName`, `number`, `documentDate`, `dueDate`, `amount`, `filled`, `errors[]`) qaytarır.
  - **Təchizatçılar**: hər birinin bir ilkin borcu olur, ona görə təchizatçının sətirləri toplanır; `documentsNotKept` fayldakı nömrə və tarixlərin saxlanmadığını bildirir. Yoxlama `entryDate`, `currency`, `counts`, `documentsNotKept`, `suppliers[]` (`supplierId`, `supplierName`, `rows`, `amount`) və `rows[]` qaytarır.
  - `counts`: `rows`, `toSave`, `empty`, `invalid`, `filled`, `parties`, `amount`. Sətrin xətası: `field`, `column`, `code`, `message` və lazım olanda `rows` (faylın digər sətirləri), `typed`, `nearest`, `standing` (artıq yazılmış məbləğ; yalnız onu görmək hüququ olana: alıcılarda `payments.read`, təchizatçılarda `payments.out` və `inventory.cost.read`), `meant` (rəqəmin sıfırları ilə ola biləcəyi VÖEN-lər, yaxud `1.250` kimi məbləğin yerinə yazılmalı məbləğlər). Yükləmə `entryDate`, `currency`, `counts` qaytarır. Sətir kodları: `payments.opening_row_party_missing`, `payments.customer_not_found` / `payments.supplier_not_found`, `payments.opening_row_party_ambiguous`, `payments.opening_row_tax_id_two_ways` (xanada rəqəm var və əvvəlinə sıfırlar qoyulanda birdən çox VÖEN ola bilər), `payments.customer_not_allowed` / `payments.supplier_not_allowed`, `payments.retail_buyer_no_debt`, `payments.opening_row_number_missing`, `payments.opening_row_date_missing`, `payments.opening_row_date`, `payments.opening_row_amount`, `payments.opening_row_amount_mark` (mətn xanasında tək nöqtə və ya vergül, ondan əvvəl 0 ilə başlamayan birdən üçə qədər rəqəm, sonra düz üç rəqəm, məsələn `1.250` və ya `1,250`: minlik, yoxsa onluq olduğu təxmin edilmir), `payments.opening_row_negative`, `payments.amount_invalid`, `payments.opening_debt_number_invalid`, `payments.opening_debt_date_invalid`, `payments.opening_debt_due_date_invalid`, `payments.opening_debt_duplicate`, `payments.opening_debt_total_refused`, `payments.opening_debt_total_exists`, `payments.opening_debt_total_mixed`, `payments.supplier_debt_exists`.
  - İmtinalar: `400` `payments.opening_file_empty`, `payments.key_required`, `metadata.limit_exceeded`, `metadata.import_limit_exceeded`, `metadata.import_header_invalid`; `409` `metadata.import_running`, `metadata.import_busy`; `415` `metadata.import_type_unsupported`; `422` `metadata.import_rows_invalid` (yükləmədə yanlış sətir var: `counts` və ilk 100 yanlış sətir qaytarılır, heç nə saxlanmır); `500` `metadata.import_stopped`.

### Xəta kodları (PaymentsProblems)

- `404`: `payments.invoice_not_found`, `payments.payment_not_found`, `payments.refund_not_found`, `payments.expense_not_found`, `payments.article_not_found`, `payments.order_not_found`, `payments.advance_not_found`, `payments.opening_not_found`, `payments.till_not_found`, `payments.move_not_found`, `payments.supplier_not_found`, `payments.supplier_payment_not_found`, `payments.supplier_debt_not_found`, `payments.opening_debt_not_found`.
- `409`: `payments.opening_exists` (kassanın və ya bankın rəqəmi var; əvvəlcə onu geri alın), `payments.start_date_missing` (şirkətin başlanğıc tarixi hələ yoxdur), `payments.start_date_in_use` (başlanğıc rəqəm, təchizatçıya ilkin borc və ya alıcının köhnə borcu bu tarixə bağlıdır), `payments.old_debts_country_unsupported` (köhnə borclar yalnız Azərbaycanda və Ukraynada olan şirkətlər üçündür), `payments.old_debts_vat_payer` (hələlik yalnız ƏDV ödəyicisi olmayan şirkətlər üçün), `payments.opening_debt_duplicate` (alıcının bu köhnə nömrəli borcu var), `payments.retail_buyer_no_debt` (köhnə borc mağazanın pərakəndə alıcısına yazıla bilməz; cavabda `customerName` var), `payments.opening_debt_reversed` (köhnə borc yalnız bir dəfə geri alınır), `payments.opening_debt_has_payments` (əvvəlcə ödənişlərini geri alın; geri alınmış borca ödəniş yazılmır), `payments.opening_debt_not_booked` (borc hələ jurnala yazılmayıb), `payments.start_has_earlier_rows` (bu tarixdən əvvəl yazılış var; cavabda `earliest` var), `payments.till_earlier_than_company` (kassanın nağd pulu şirkətin başlanğıc tarixindən əvvəl yazılıb; əvvəlcə o pulu kassanın başladığı gündən əvvəlki tarixlə geri alın; cavabda `earliest` var), `payments.reverse_date_early` (geri alma öz qeydindən, ödənişin geri alınması isə həm də qaimənin son geri alınmış qaytarmasının geri alma tarixindən əvvələ yazıla bilməz), `payments.exceeds_outstanding` (ödəniş ödənilməli qalıqdan çoxdur; təchizatçı üçün cavabda `most`, səbəb tarixdirsə, `date` də var: ödənişin öz günü və ya sonrakı bir ödənişin günü), `payments.already_reversed` (ödəniş, qaytarma, xərc, köçürmə, sahibkarın pulu, təchizatçıya ödəniş və ya ilkin borc, başlanğıc rəqəm yalnız bir dəfə geri alınır), `payments.original_not_booked` (xərc, köçürmə, sahibkarın pulu, təchizatçıya ödəniş və ya ilkin borc, başlanğıc rəqəm hələ jurnala yazılmayıb), `payments.own_shop_unknown` (şirkətin bir neçə mağazası var, istifadəçi isə heç birinə məhdudlaşdırılmayıb), `payments.article_retired` (istifadədən çıxarılmış maddəyə yeni xərc yazılmır), `payments.article_exists` (şirkətdə bu ad var, böyük-kiçik hərf fərqi nəzərə alınmır, istifadədən çıxarılmış maddə də sayılır), `identity.employee_inactive`, `payments.undo_refund_first` (bu ödəniş olmasa, alıcıya ödədiyindən çox pul qaytarılmış olar), `payments.cash_above_taken` (`cash` qaytarma qaimə üzrə alınmış nağd puldan çoxdur və istifadəçinin `payments.reverse` icazəsi yoxdur; bu nağd pul qaimənin öz `cash` ödənişləri və sifarişinin `cash` pulundan qaimənin istifadə etdiyi hissədir, qaimə üzrə artıq qaytarılmış `cash` çıxılmaqla; sifarişdə hələ pul saxlanılırsa, nağd pul əvvəlcə sifarişdə sayılır). Təchizatçılarda: `payments.supplier_debts_vat_payer` (ƏDV ödəyicisi üçün deyil), `payments.debt_changed` (borc artıq başqadır; cavabda `owed` var), `payments.supplier_not_allowed` (aktiv təchizatçı deyil), `payments.supplier_debt_exists` (hər təchizatçıya bir ilkin borc), `payments.supplier_debt_paid` (ödəniş ilkin borca gedib; əvvəlcə ödənişi geri alın). Sifariş üzrə pulda: `payments.advance_above_open` (açıq malların dəyərindən çoxdur), `payments.exceeds_held` (saxlanılandan çoxdur), `payments.cash_above_taken` (alınmış nağd puldan qalandan çoxdur; `payments.reverse` icazəsi olan edə bilər), `payments.advance_in_use` (pul sonradan qaytarılıb və ya istifadə olunub), `payments.advance_vat_not_supported` (şirkət ƏDV ödəyicisidir), `payments.order_warehouse_required` (sifarişdə anbar göstərilməyib), `payments.undo_refund_first` (qaimə üzrə qaytarılmış pul onun istifadə etdiyi məbləğə əsaslanır), `sales.order_marked`, `sales.price_below_minimum`, `sales.price_not_in_list`, `ledger.role_unmapped` (hesablar planında `customer_advances` rolunun hesabı yoxdur), `ledger.account_unknown` (rolun hesabı aktiv deyil; cavabda `account` var).
- `422`: `payments.not_reversible` (geri alma özü geri alınmır).
- `400`: `payments.before_start_date` (kassanın və ya şirkətin başlanğıc tarixindən əvvəl; cavabda `startDate` var; mal mədaxilinə də aiddir), `payments.opening_date_invalid` (rəqəmin tarixi şirkətin başlanğıc tarixinə uyğun deyil), `payments.date_future` (şirkətin bu gündən sonrakı tarix), `payments.month_invalid` (ay `yyyy-MM` kimi yazılmayıb), `payments.amount_format` (məbləğ ən çoxu iki onluq rəqəmi olan ədəd mətni deyil), `payments.amount_mark` (sifariş üzrə alınan və ya qaytarılan pul, yaxud ilkin qalıq `1.250` və ya `1,250` kimi yazılıb, iki cür oxuna bilər; cavabda `typed`, `whole` və məbləğdirsə `fraction` olur), `payments.amount_invalid` (sıfır, mənfi və ya `9999999999999999.99`-dan böyük məbləğ), `payments.category_invalid` (şirkətdə bu kodlu maddə yoxdur), `payments.article_name_invalid` (bir sətirdə 1–100 simvol), `payments.article_incomplete` (`active` və ya `forShops` yoxdur), `payments.article_builtin` (beş hazır maddənin adı dəyişmir; `name` üçün `null` göndərin), `payments.article_not_for_shops` (`salary` mağazalar üçün açılmır), `payments.method_invalid`, `payments.target_invalid` (ödəniş dəqiq bir qaiməni və ya köhnə borcu göstərir), `payments.comment_invalid`, `payments.till_required`, `payments.till_invalid`, `identity.employee_unknown`, `payments.key_required`, `payments.date_invalid`, `payments.advance_date_today` (sifariş üzrə pul bu günün tarixi ilə qeyd edilir), `payments.reverse_date_future`, `payments.reason_invalid`, `payments.supplier_debt_lines_invalid` (sətir sayı 1–100 deyil), `payments.opening_debt_lines_invalid` (bir dəfəyə 1–100 borc), `payments.opening_debt_number_invalid`, `payments.opening_debt_date_invalid` (sənədin tarixi başlanğıc tarixindən əvvəl olmalıdır), `payments.opening_debt_due_date_invalid`, `payments.customer_not_found`, `payments.customer_not_allowed` (alıcı deyil və ya deaktivdir), `identity.period_closed` (ödənişin, qaytarmanın, xərcin, sifariş üzrə pulun və ya onların geri alınmasının tarixi şirkətin dövrü bağladığı günə qədərdir və ya həmin gündür; cavabda `closedUntil` var) və s.
- `POST /api/payments/refunds` üçün əlavə kodlar: `409` `payments.exceeds_overpaid` (`refundable` məbləğindən, yəni alıcıya çatası puldan çoxdur; ödənilmiş puldan çox olmur), `409` `payments.refund_later_document` (qaimədə bu gündən sonrakı tarixli ödəniş, istifadə olunmuş avans, kredit qaiməsi və ya geri alınmış qaytarma var), `409` `payments.refund_date_early` (`refundDate` bunların ən sonuncusundan əvvəldir), `400` `payments.refund_cash_date` (`cash` qaytarmada `refundDate` göndərilmir) və `400` `payments.refund_date_future` (`refundDate` şirkətin bugünkü tarixindən sonradır).

### Testlər

`PaymentsFlowTests`, `IdempotencyTests`, `ReceivableLockTests`, `PaymentAppendOnlyTests`, `RefundTests`, `PaymentUndoTests`, `PaymentUndoDatabaseTests`, `RefundUndoTests`, `RefundUndoDatabaseTests`, `DayTotalsTests`, `OrderAdvanceTests`, `OrderAdvanceListTests`, `OrderAdvanceDatabaseTests`, `SupplierPaymentTests`, `SupplierPaymentLedgerTests`.

---

## 3. Anbar (`/api/inventory`)

Mənbə: `src/Modules/Inventory/ErpCore.Modules.Inventory/Endpoints/InventoryEndpoints.cs`, `InventoryWire.cs`, `InventoryProblems.cs`.

### Endpoint-lər

| Metod + yol | İcazə | Sorğu gövdəsi | Uğurlu cavab | Nəticə |
|---|---|---|---|---|
| `GET /api/inventory/warehouses` | `inventory.read` | — | `200` `WarehouseDto[]` | Anbarları siyahılayır |
| `POST /api/inventory/warehouses` | `inventory.write` | `WarehouseInput` | `201` `WarehouseDto` | Anbar yaradır |
| `PUT /api/inventory/warehouses/{id}` | `inventory.write` | `WarehouseInput` | `200` `WarehouseDto` | Anbarı dəyişir (`isActive:false` — deaktiv, silinmir) |
| `POST /api/inventory/receipts` | `inventory.write` | `StockPostingBody` | `201` `PostingResponse` | Vahid maya dəyəri ilə mədaxil |
| `POST /api/inventory/issues` | `inventory.write` | `StockPostingBody` | `201` `PostingResponse` | Orta maya dəyəri ilə məxaric |
| `POST /api/inventory/transfers` | `inventory.write` | `StockPostingBody` | `201` `PostingResponse` | İki anbar arasında yerdəyişmə |
| `POST /api/inventory/opening-stock` | `inventory.opening` | `OpeningStockBody` | `201` sənəd | Şirkətin əvvəldən malik olduğu malları tarixə görə daxil edir (yalnız AZ və UA şirkətləri) |
| `POST /api/inventory/opening-stock/{id}/cancel` | `inventory.opening` | opsional `{employeeId?}` | `200` sənəd, `reversalLines` ilə | İlkin qalıq sənədini əks hərəkətlərlə ləğv edir |
| `POST /api/inventory/receipts/{id}/cancel` | `inventory.receipt.cancel` | `{reason}` (1–500 simvol); `Idempotency-Key` header-i (opsional) | `200` sənəd, `cancelledAt`, `cancelledBy`, `cancelReason`, `reversalDocumentId` və `reversalLines` ilə | Təsdiqlənmiş mədaxili ləğv edir: mal anbardan geri çıxır, borc və mühasibat düzəlir |
| `GET /api/inventory/opening-stock/import/template` | `inventory.opening` | — (`language` query: `en`, `az`, `uk` və ya `pl`; başqa dəyər üçün `en`; opsional `warehouseId` və `part`) | `200` XLSX | İlkin qalıqla doldurulacaq fayl: ilkin qalıq faylının sütunları və onları izah edən vərəq. `warehouseId` ilə hər aktiv mal üçün bir sətir də olur |
| `GET /api/inventory/opening-stock/import/goods` | `inventory.opening` | — | `200` `{goods, rowsPerFile, files}` | Aktiv malları və onların neçə doldurulmuş şablon tutduğunu sayır |
| `POST /api/inventory/opening-stock/import` | `inventory.opening` | faylın özü (`text/csv` və ya XLSX content type); `asOf` query | `200` yoxlama nəticəsi | Faylı yoxlayır, heç nə saxlamır: hər sətr `new`, `existing`, `empty`, `invalid` olur və ya yazılmayan sətir kimi göstərilir: `not_received`, `more`, `below_zero`, `counted`, `later_opening`, `no_cost` və ya `no_value` |
| `POST /api/inventory/opening-stock/import/apply` | `inventory.opening` | eyni; `asOf` və `employeeId` query (`employeeId` opsional); `Idempotency-Key` başlığı (opsional) | `200` yükləmə nəticəsi | Faylı yükləyir, ya hamısını, ya heç nəyi: hər anbar üçün bir ilkin qalıq sənədi |
| `POST /api/inventory/opening-stock/import/columns` | `inventory.opening` | faylın özü; `columns`, `headerRow`, `keepTotals` və `language` query (opsional) | `200` baxış | Faylın sütunlarının nə olacağını göstərir, heç nə saxlamır |
| `GET /api/inventory/balances` | `inventory.read` | — (`warehouseId`, `productId` query) | `200` `BalanceResponse` | Bir məhsulun bir anbardakı qalığı |
| `GET /api/inventory/stock` | `inventory.read` | — (`productId` təkrarlanır, 1–100 fərqli id; `warehouseId` istəyə bağlı) | `200` `{productId, warehouseId, quantity}[]` | Hər anbardakı qalıq, rezerv edilmiş mal daxil; sıfır qalıq və tanınmayan məhsul üçün sətir yoxdur; maya dəyəri heç kimə göstərilmir. Id yoxdursa: `400` `inventory.stock_products_required`; 100-dən çoxdursa: `400` `inventory.stock_too_many_products`. Seriyaya aid və ya `New` olmayan vəziyyətdə mal olan sətirdə `parts[]` (`characteristicId`, `characteristic`, `stateId`, `state`, `canBeSold`, `quantity`; cəmi sətrin miqdarına bərabərdir) və `sellableQuantity` (rezervlər çıxılmır) də olur. `split` parametri lazım deyil. Anbarlarla məhdudlaşdırılmış üzv bu iki sahəni yalnız öz anbarları üçün alır |
| `GET /api/inventory/stock/goods` | `inventory.read`, `catalog.read` | — (`warehouseId`) | `200` `{productId, code, name, unit, quantity}[]` | Bir anbarda olan bütün mallar, bir cavabda: sayım bundan doldurulur və bununla yoxlanılır. Sıfır qalıq üçün sətir yoxdur; söndürülmüş, amma qalığı olan məhsul göstərilir; `parts[]` və `sellableQuantity` `/stock`-dakı kimidir; maya dəyəri yoxdur. Anbarlarla məhdudlaşdırılmış üzv yalnız öz anbarını göstərə bilər: başqası `403` `access.out_of_scope` |
| `GET /api/inventory/stock/characteristics` | `inventory.read` | — (`productId` təkrarlanır, 1–100 fərqli id; `warehouseId` istəyə görə) | `200` `{productId, warehouseId, characteristicId, characteristic, isActive, quantity}[]` | Hər seriyanın hər anbardakı qalığı, yalnız Yeni vəziyyətində olan; sıfır miqdarlar göstərilmir; anbarlarla məhdudlaşdırılmış üzv öz anbarlarını görür |
| `GET /api/inventory/movements` | `inventory.read` | — (`productId`, `warehouseId`, `from`, `to`, `limit`, `cursor`, `sourceType`, `sourceId`) | `200` `{items, nextCursor}` | Hərəkətlər yenidən köhnəyə, keyset səhifələmə (limit 1–200, default 50); hər sətirdə `warehouseName` var; `sourceType` (`sales.invoice`/`sales.credit_note`) və `sourceId` yalnız bir sənədin hərəkətlərini göstərir |
| `GET /api/inventory/settings` | `inventory.settings.manage` | — | `200` `{allowNegativeStock, requireTransferReceipt, useCharacteristics}` | Anbar tənzimləmələri |
| `PUT /api/inventory/settings` | `inventory.settings.manage` | `InventorySettingsInput` | `200` `{allowNegativeStock, requireTransferReceipt, useCharacteristics}` | Mənfi qalığa icazəni, yerdəyişmənin ikinci addımını və şirkətin seriya uçotu aparıb-aparmadığını dəyişir; `requireTransferReceipt` və `useCharacteristics` göndərilməyibsə, olduğu kimi qalır |
| `GET /api/inventory/settings/warehouse-code` | `inventory.read` | — | `200` `SeriesFormat` | Yeni anbarların kodu necə görünür; şirkət öz qaydasını yazana qədər `A-001`-dən başlayır |
| `PUT /api/inventory/settings/warehouse-code` | `inventory.settings.manage` | `SeriesFormatInput` | `200` `SeriesFormat` | Bu qaydanı dəyişir; mövcud kodlar olduğu kimi qalır |
| `GET /api/inventory/settings/warehouse-code/preview` | `inventory.read` | — | `200` `{next}` | Qayda üzrə növbəti kod; heç nəyi rezerv etmir |
| `GET /api/inventory/documents` | `inventory.read` | — (`kind`, `warehouseId`, `from`, `to`, `limit`, `cursor` query) | `200` `{items, nextCursor}` | Təsdiqlənmiş mədaxil, məxaric, yerdəyişmə və ilkin qalıq sənədləri (`kind=opening`): ən yeni sənəd tarixi əvvəldə; `limit` 1-200, susmaya görə 50 |
| `GET /api/inventory/transfer-differences` | `inventory.read` | — (`from`, `to`, `fromWarehouseId`, `toWarehouseId`, `productId`, `reason` = `short`, `damaged`, `wrong_goods` və ya `extra`, `limit`, `cursor`) | `200` `{items, nextCursor, count, currency, writtenOffCost, stillOpenCost}` | Fərqli çatan göndərilmiş sətirlər və onların sonrakı taleyi; dövr fərqin ilk qeyd olunduğu gündür; `limit` 1-200, susmaya görə 50; maya dəyəri və valyuta yalnız `inventory.cost.read` ilə |
| `GET /api/inventory/documents/{id}` | `inventory.read` | — | `200` document with `lines` | Bir mədaxil, məxaric, yerdəyişmə və ya ilkin qalıq sənədi: sətirləri, miqdarları və maya dəyəri ilə; müştəri sifarişindən göndərilən yerdəyişmədə `salesOrder` (`id`, `number`) də olur |
| `GET /api/inventory/documents/drafts` | `inventory.read` | — (`kind` = `receipt` və ya `transfer`, `warehouseId`, `limit`, `cursor` query) | `200` `{items, nextCursor}` | Saxlanmış, təsdiqlənməmiş mədaxil və yerdəyişmələr, yenidən köhnəyə; `limit` 1-200, standart 50 |
| `GET /api/inventory/documents/drafts/count` | `inventory.read` | — | `200` `{count}` | Saxlanmış, təsdiqlənməmiş mədaxil və yerdəyişmələrin sayı; silinmək üçün işarələnənlər sayılmır |
| `POST /api/inventory/documents/drafts` | `inventory.write` | `StockDraftBody`, `Idempotency-Key` başlığı (opsional) | `201` qaralama | Mal mədaxilini və ya anbarlararası yerdəyişməni sonra tamamlamaq üçün saxlayır |
| `GET /api/inventory/documents/drafts/{id}` | `inventory.read` | — | `200` `lines` ilə qaralama | Bir qaralama, sətirləri ilə |
| `PUT /api/inventory/documents/drafts/{id}` | `inventory.write` | `StockDraftBody` və `version` | `200` qaralama | Qaralamanı bütöv əvəz edir |
| `POST /api/inventory/documents/drafts/{id}/post` | `inventory.write` | `{version, employeeId?, documentDate?}`, `Idempotency-Key` başlığı (opsional) | `201` `PostingResponse` | Qaralamanı mədaxil və ya yerdəyişmə kimi təsdiqləyir |
| `POST /api/inventory/documents/drafts/{id}/mark-for-deletion` | `inventory.write` | — | `200` qaralama | Qaralamanı silinməyə işarələyir; təsdiqlənə bilməz |
| `POST /api/inventory/documents/drafts/{id}/unmark-for-deletion` | `inventory.write` | — | `200` qaralama | İşarəni götürür |
| `POST /api/inventory/documents/{id}/receipts` | `inventory.transfer.receive` | `TransferReceiptBody`, `Idempotency-Key` header required | `200` document | Yolda olan yerdəyişmədən nə qədərinin çatdığını qeyd edir |
| `POST /api/inventory/documents/{id}/return-confirmations` | `inventory.transfer.receive` | `TransferReturnBody`, `Idempotency-Key` başlığı mütləqdir | `200` sənəd | Göndərən anbar geri qayıdan malın çatdığını təsdiq edir |
| `POST /api/inventory/documents/{id}/returns` | `inventory.write` | `TransferReturnBody`, `Idempotency-Key` başlığı mütləqdir | `200` sənəd | Göndərən anbar çatmayan (və ya heç çıxmayan) malı geri götürür |
| `POST /api/inventory/documents/{id}/write-offs` | `inventory.transfer.writeoff` | `TransferWriteOffBody`, `Idempotency-Key` başlığı mütləqdir | `200` sənəd | Yoldakı malı itki kimi silir |
| `GET /api/inventory/warehouses/{id}/open-transfers` | `inventory.read` | — (`productId` təkrarlanır, istəyə bağlı, ən çox 100) | `200` `OpenTransferResponse[]` | Bir anbara gələn və ondan göndərilib hələ yolda olan mallar, yerdəyişmə və məhsul üzrə; maya dəyəri yoxdur |
| `GET /api/inventory/counts` | `inventory.read` | — (`status`, `warehouseId`, `from`, `to`, `limit`, `cursor` query) | `200` `CountSummaryResponse[]` | Saymaların siyahısı, ən yenisi əvvəldə (`limit` olmadan ən çox 500). `limit` (1-500) verildikdə səhifələnir: cavabın `Next-Cursor` başlığı. |
| `GET /api/inventory/counts/{id}` | `inventory.read` | — | `200` `CountResponse` | Bir sayma, sətirləri və fərqləri ilə |
| `POST /api/inventory/counts` | `inventory.write` | `CountBody` | `201` `CountResponse` | Sayma başlayır |
| `PUT /api/inventory/counts/{id}/lines` | `inventory.write` | `CountLineBody[]` (opsional `version` query) | `200` `CountResponse` | Qaralama saymanın sətirlərini əvəz edir |
| `POST /api/inventory/counts/{id}/post` | `inventory.write` | opsional `{employeeId?, version?}` | `200` `CountResponse` | İnventarizasiyanı təsdiqləyir (hər sıfırdan fərqli fərq üçün bir `count_adjustment`); xidmət məhsulu olan sətir `400 inventory.product_not_stocked` qaytarır və heç nə təsdiqlənmir |
| `POST /api/inventory/counts/unposted-documents` | `inventory.write` | `{warehouseId, productIds}` | `200` `UnpostedSalesResponse` | Anbarın bu məhsullardan birini saxlayan təsdiqlənməmiş satış və qaytarma sənədləri: `total` və ən yeni 20-si `documents[]` kimi (`id`, `kind` `invoice` və ya `credit_note`, `issueDate`, `customerId`, `goods[]`: `productId`, `quantity`), qiymətsiz. Heç nə yazmır; `POST` yalnız siyahının uzunluğuna görədir. Ən çox 500 məhsul |

**Rollar:** `inventory.opening` — yalnız Administrator. `inventory.read` — Administrator, Mühasib, Satış, Satıcı-menecer, Kassir, Anbar. `inventory.write` — Administrator, Anbar (Mühasib/Satışda yoxdur). `inventory.transfer.receive` — Administrator, Satış, Satıcı-menecer, Anbar. `inventory.transfer.writeoff` — yalnız Administrator. `inventory.settings.manage` — Administrator, Mühasib. `inventory.cost.read` — Administrator, Mühasib, Anbar (maya dəyərini görmək). Bu icazə olmadan aşağıdakı anbar cavablarında `unitCost`, `totalCost`, `averageCost` və `hasZeroCost` sahələri verilmir, `warnings` boş olur və hərəkətlərin yüklənən faylında `Unit cost`, `Total cost`, `Currency` sütunları olmur.

### Sorğu / cavab

- **`WarehouseInput`**: `code` (string), `name` (string), `isActive` (bool), `kind` (string, opsional: `warehouse` və ya `shop`; onsuz yaradılan anbar `warehouse` olur, onsuz göndərilən `PUT` növü saxlayır; `shop` həm də anbarın pərakəndə alıcısını yaradır ([piştaxta satışı](counter-sale.md)); başqa dəyər `400` `inventory.warehouse_invalid`). **`WarehouseDto`**: `id`, `code`, `name`, `isActive`, `version`, `kind`.
- **Yerləri məhdudlaşdırılmış üzv** (məhdudiyyəti Administrator ekranda qoyur: [bir neçə mağaza](several-shops.md#8-i̇stifadəçini-öz-anbarları-ilə-məhdudlaşdırın)): anbar sənədləri, hərəkətlər və sayımlar, onların yüklənən faylları, mədaxil, məxaric, yerdəyişmə və sayımın daxil edilməsi yalnız üzvün öz anbarları daxilində cavab verir. Başqa yerin qeydi `404`, onu göstərən yazı sorğusu `403` `access.out_of_scope` qaytarır. Yerdəyişmə istənilən anbara göndərilə bilər; gələni yalnız qəbul edən anbar qeyd edir. İlkin qalıq, anbar parametrləri, anbar kodları, anbarın və mal vəziyyətinin yaradılması və dəyişdirilməsi rədd edilir. Balanslar, qalıqlar və anbar siyahısı açıq qalır.
- **Göndərilib sonra qəbul edilən yerdəyişmə** (`POST /api/inventory/documents/{id}/receipts`): `requireTransferReceipt` tənzimləməsi yandırılanda yerdəyişmə malı yola salır; söndürüləndə dərhal köçürür. `TransferReceiptBody`: `lines[]` (`lineNo`, `good`, `damagedIn`, `damagedBack`, `extra`, `reason`, `note`; sənədin hər sətri bir dəfə, `good` 0 olanda da yazılır), `wrongItems[]` (`productId`, `quantity`, `note`), `note`, `employeeId`; miqdarlar onluq sətirlərdir. Sətir seriya adlandırmır: seriya göndərilən sətrindir, burada göndərilən `characteristicId` rədd edilir. `good` və `damagedIn` hədəf anbara daxil olur, `damagedBack` geri qayıdan mal kimi yolda qalır, çatmayan isə əskik sayılır (səbəb `short` və ya `wrong_goods`). `extra` və `wrongItems` yalnız qeyd edilir və heç vaxt qalığa düşmür. Sətirdə `extra` yalnız sətir tam qəbul ediləndə yazılır (`good` + `damagedIn` + `damagedBack` yolda qalan miqdara bərabərdir), əks halda `400 inventory.request_invalid`. Qəbulun tarixi şirkətin saat qurşağı üzrə bu gündür; bağlı dövrdə rədd edilir. İmtinalar: `400` `inventory.idempotency_key_required`, `403` `access.out_of_scope` (başqa hədəf anbarda məhdudlaşdırılmış üzv), `409` `inventory.transfer_not_on_the_way`, `inventory.transfer_closed`, `inventory.transfer_more_than_open`. Mənbə: `InventoryEndpoints.cs`; testlər: `TransferReceiptTests`, `TransferReceivingTests`.
- **Çatmayan və ya geri qayıdan mal** (yalnız yolda olan yerdəyişmədə). `TransferReturnBody`: `lines[]` (`lineNo`, `quantity`; yalnız əməliyyat aparılan sətirlər), `note`, `employeeId`. `TransferWriteOffBody`: `lines[]` (`lineNo`, `neverArrived`, `goingBack`), `note`, `employeeId`. Təsdiq sətirdə ən çox geri qayıdan miqdarı götürür; çatmayan malın geri götürülməsi və ya silinməsi isə ən çox yolda olub geri qayıtmayan miqdarı. Geri götürülən mal mənbə anbara göndərildiyi maya dəyəri ilə daxil olur. Silinmə heç bir qalığı dəyişmir: hərəkətlərdə malın daxil olub dərhal itki kimi çıxması göndərildiyi maya dəyəri ilə görünür və mühasibatda adi məxaric kimi yazılır (debet satılmış malların maya dəyəri, kredit ehtiyatlar). Əməliyyatın tarixi şirkətin saat qurşağı üzrə bu gündür; bağlı dövrdə rədd edilir. Təsdiqi, geri götürməni və silinməni mənbə anbar edir (başqa anbarda məhdudlaşdırılmış üzv `403` `access.out_of_scope` alır). İmtinalar: `400` `inventory.idempotency_key_required`, `inventory.request_invalid`, `409` `inventory.transfer_not_on_the_way`, `inventory.transfer_closed`, `inventory.transfer_more_than_open`. Testlər: `TransferReceiptTests`, `TransferClosingTests`.
- **Mal yolda ikən sayım.** `OpenTransferResponse`: `documentId`, `number`, `direction` (`to_warehouse` və ya `from_warehouse`), `otherWarehouseId`, `productId`, `quantity` (hələ yolda olan), `goingBack` (qəbul edən tərəfin geri göndərdiyi hissə). `POST /api/inventory/counts/{id}/post` sayılan məhsullar üçün eyni sətirləri `openTransfers` sahəsində qaytarır. Bu yalnız xəbərdarlıqdır; sayım yenə təsdiqlənir.
- **`StockPostingBody`**: `warehouseId` (Guid), `targetWarehouseId` (Guid?, yalnız transfer), `lines[]`, `documentDate` (`yyyy-MM-dd`, opsional, yalnız receipt üçün: verilməsə, bu gün), `sourceKey` (string, opsional — təkrar təsdiqləmənin qarşısını alır), `employeeId` (Guid?, opsional — işi görən işçi; verilməsə daxil olmuş istifadəçinin öz işçi qeydi götürülür), `supplierId` (Guid?, opsional, yalnız receipt), `supplierDocumentNumber` (string, opsional, yalnız receipt, ən çox 64 simvol), `comment` (string, opsional, yalnız receipt və issue, ən çox 500 simvol). Hər iki mətndə idarəetmə və görünməyən format simvolları olmaz (`400` `inventory.posting_invalid`).
  - **`PostingLineBody`**: `productId` (Guid), `quantity` (onluq sətr), `unitCost` (onluq sətr, opsional — receipt üçün lazımdır).
- **Mədaxil və yerdəyişmə qaralamaları** (`documents/drafts`). `StockDraftBody`: `kind` (`receipt` və ya `transfer`), `warehouseId`, `targetWarehouseId` (yalnız yerdəyişmə), `supplierId`, `supplierDocumentNumber`, `comment` (yalnız mədaxil), `employeeId`, `documentDate` (yalnız mədaxil: qaralamanın saxladığı tarix; verilməyibsə, saxlanma günü; bu gündən sonra və 2000-01-01-dən əvvəl ola bilməz, bəzi anbarlarla məhdudlaşdırılmış üzv üçün isə yalnız bu gün), `lines[]` (ən çox 500; `id`, `productId`, `quantity`, `unitCost`, `stateId`, `characteristicId`, `characteristic`), `version` (`PUT` zamanı). Miqdar və maya dəyəri onluq sətirdir və boş qala bilər; yerdəyişmə sətri maya dəyəri qəbul etmir. Saxlayarkən bütün səhv dəyərlər birdən rədd edilir (`errors` sahələr üzrə, `faults[]` `line`, `product`, `rule` ilə): sıfırdan kiçik, 99 999 999-dan böyük və ya dörddən çox onluq rəqəmli ədəd, bütün sətirlərin miqdarı birlikdə 99 999 999-dan çox olduqda, xidmət, tapılmayan və ya söndürülmüş anbar.
  - **Qaralama nədir:** nömrəsi yoxdur və qalığı dəyişmir, ona görə heç bir qalıqda, hesabatda və borcda görünmür. Özü-özünə silinmir. Siyahı sətrində `savedOn` (qaralamanın tarixi: mədaxilin `documentDate` dəyəri, yoxdursa son saxlanma günü), `ageDays` (ilk saxlanmadan keçən gün), `old` (30 gündən çox), `deletionMarked`, `version`, `lineCount` və mədaxildə `totalCost` var. Bəzi anbarlarla məhdudlaşdırılmış üzv yalnız həmin anbarların qaralamalarını görür; yerdəyişməni qəbul edən tərəf onu görmür.
  - **`inventory.cost.read` olmadan:** `totalCost` və `unitCost` göndərilmir, sətirdə `costTyped` olur. Sətri öz `id`-si, eyni məhsulla və `unitCost`-suz geri göndərin, yazılmış maya dəyəri qalır.
  - **Təsdiqləmə:** nömrə və tarix o zaman verilir, sənəd qaralamanın `id`-sini saxlayır. `documentDate` yalnız mədaxil üçündür (verilməzsə bu gün). `POST /receipts` və ya `/transfers` qaydalarının hamısı tətbiq olunur. Çatışmayan miqdar, mədaxildə maya dəyəri, qəbul edən anbar və ya sətir birlikdə rədd edilir (`faults[]`).
  - **Mənbə:** `InventoryEndpoints.cs` (`MapDrafts`), `StockDocumentService.Drafts.cs`; testlər: `StockDraftTests`.
- **`OpeningStockBody`**: `warehouseId` (Guid), `asOf` (`yyyy-MM-dd`, məcburi, 2000-01-01-dən şirkətin bugünkü tarixinə qədər), `lines[]` (`unitCost` məcburi, hər ikisi sıfırdan böyük, 4 onluqdan çox olmaz, məhsul (seriya ilə uçotda onun hər seriyası) bir dəfə, ən çox 500 sətr), `sourceKey` (opsional), `employeeId` (Guid?, opsional). Ləğv edilmiş sənəddə `cancelledAt`, `cancelledBy`, `cancelledEmployeeId`, `cancelledEmployeeName`, `reversalDocumentId` və `reversalLines` də olur.
- **İlkin qalıq faylı** (beş `opening-stock/import` marşrutu; `OpeningStockImportEndpoints.cs`, `OpeningStockImportWire.cs`): gövdə faylın özüdür, XLSX və ya CSV (UTF-8), ən çox 2 MB və 2000 sətr, hər sətr bir anbar və bir məhsul (seriya ilə uçotu aparılan məhsulda — bir seriya). Rəqəm xanasındakı kod ən çox 15 rəqəmli tam ədəddirsə, rəqəmləri götürülür; seriya mətn olmalıdır. `asOf` (`yyyy-MM-dd`) hamısının tarixini verir, 2000-01-01-dən şirkətin bugünkü tarixinə qədər. Miqdar və vahid maya dəyəri dörd onluğa yuvarlaqlaşdırılır. Yoxlama `asOf`, `currency`, `counts` (`total`, `new`, `existing`, `empty`, `invalid`, `rounded`, `notBooked`), `warehouses[]` (hər anbar üçün əlavə olunacaq sətrlər və ümumi maya, həmçinin artıq yüklənmişlər) və `rows[]` (`row`, `outcome`, `warehouseCode`, `productCode`, `productName`, `quantity`, `unitCost`, `totalCost`, `rounded`, artıq yüklənmiş sətrin `documentId` və `documentNumber`, `errors[]`; tapılmayan məhsul və ya anbar kodunda `meant[]` — əvvəlindəki sıfırlar itibsə, nəzərdə tutula bilən ən çox üç kod) qaytarır. Yükləmə `asOf`, `currency`, `counts`, `documents[]` (`id`, `number`, `warehouseId`, `warehouseCode`, `lineCount`, `totalCost`) və `totalCost` qaytarır. Yeni sətri olmayan fayl sənəd yaratmadan `200` verir. `inventory.cost.read` olmadan bütün maya sahələri buraxılır. Yükləmənin öz marşrutu var: `Idempotency-Key` fayla yox, marşruta aiddir; başqa fayl, başqa tarix, başqa sütunlar, başqa anbar və ya imtinadan sonra yeni açar işlədin. `columns` faylın sütunlarının nə olduğunu bildirir, [məhsul və müştərilərdə](#məhsulları-müştəriləri-və-təchizatçıları-fayldan-yükləmək-apimetadatarecordsentityimport) olduğu kimi, amma `word` olmadan. Yoxlama və yükləmədə `warehouseId` anbar sütunu olmayan faylın aid olduğu aktiv anbardır; həmin sütun varsa, anbar hər sətirdən oxunur. `warehouseId` ilə istənən şablonda həmin anbarın kodu, hər aktiv malın kodu, adı və vahidi (xidmətlər və silinməyə işarələnmişlər yoxdur), boş miqdar və maya qiyməti siyahısının bugünkü qiyməti olur; qiymət yalnız siyahı şirkətin valyutasındadırsa və çağıranın `inventory.cost.read` icazəsi varsa yazılır. Bir faylda kod sırası ilə ən çox 2000 mal olur; `part` 1-dən başlayır və növbəti malları istəyir. Naməlum və ya aktiv olmayan anbar üçün `404 inventory.warehouse_not_found`, mövcud olmayan hissə üçün `files` ilə `400 inventory.opening_template_part` qaytarılır. Mətn xanasındakı `1.250` kimi maya dəyəri iki cür oxuna bilər: sətrin xətası `inventory.opening_row_amount_mark` olur, `meant[]` isə əvəzinə nə yazmalı olduğunu göstərir.
- **Sənəd sətirlərində seriya:** şirkət açarı açıq olanda işarələnmiş məhsulun sətri seriyanı `characteristicId` ilə göstərir (anbar sənədləri, ilkin qalıq, inventarizasiya, satış sifarişi və qaimə). Mədaxil, ilkin qalıq və ya inventarizasiya sətri onun əvəzinə `characteristic`, yəni mətn, göndərə bilər; yeni mətn seriyanı əlavə edir. İnventarizasiya sətri seriyanı yalnız seriyasız saxlanan qalıq üçün göstərməyə bilər və təsdiqləmə onu yalnız azalda bilər.
- **`InventorySettingsInput`**: `allowNegativeStock` (bool), `requireTransferReceipt` (bool, opsional — yerdəyişmə qəbul edilməlidir; göndərilməsə, olduğu kimi qalır), `useCharacteristics` (bool, opsional — seriyalar üçün şirkət açarı; göndərilməsə, olduğu kimi qalır). Hər hansı seriya anbarda və ya yoldadırsa (`409 inventory.characteristics_in_stock`, `products`: neçə məhsul) və ya tamamlanmamış sifarişin həmin seriyanı göstərən sətrində hələ satılmamış miqdar varsa (`409 inventory.characteristics_on_orders`, `orders[]`: ən çox 10 nömrə), açarı söndürmək rədd edilir; bu halda sorğudan heç nə saxlanılmır.
- **`CountBody`**: `warehouseId` (Guid), `lines[]`. **`CountLineBody`**: `productId` (Guid), `countedQuantity` (onluq sətr), `recounted` (bool, opsional, yalnız `PUT` istifadə edir).
- **Sayımın uçot qalığı və versiyası**: server hər sətrin uçot qalığını məhsul qaralamada ilk dəfə görünəndə saxlayır və təsdiqləməyə qədər göstərmir. `PUT …/lines` göndərilən rəqəmdən asılı olmayaraq onu saxlayır; yalnız qaralamaya yeni əlavə olunan məhsul və ya `recounted: true` ilə göndərilən sətir üçün yenidən oxunur. Hər hansı sətrin qalığı o vaxtdan dəyişibsə və ya saxlanmayıbsa (əvvəlki versiyada yazılmış qaralamalar), təsdiqləmə `409 inventory.count_moved` qaytarır: heç nə təsdiqlənmir, cavab belə məhsulların hamısını göstərir (`products[]`: `productId`, `productCode`, `productName`). `recounted: true` yalnız həqiqətən yenidən sayılan sətir üçün göndərilməlidir: onu həmişə göndərən müştəri bu yoxlamanı özü üçün söndürür. `version` sətirlərin hər əvəzlənməsi və təsdiqləmə ilə artır; oxuduğunuz versiyanı `PUT`-da `?version=`, təsdiqləmədə gövdədəki `version` kimi göndərin, bu arada dəyişmiş sayım `409 inventory.count_stale` qaytarır. Versiya göndərilməsə, bu yoxlama aparılmır.
- **`PostingResponse`**: `documentId`, `movements[]`, `number`, `documentDate`, `status`, `warnings[]` (`unit_cost_zero`, `issue_cost_zero`), `employeeId`, `employeeName`. Jurnaldakı və öz səhifəsindəki anbar sənədində də `employeeId` və `employeeName` var. **`MovementResponse`**: `id`, `documentId`, `lineNo`, `kind`, `warehouseId`, `productId`, `quantity`, `unitCost`, `totalCost` (`{amount, currency}`), `occurredAt`, `documentDate`.
- **`BalanceResponse`**: `quantity`, `totalCost`, `averageCost`, `currency`.
- **`CountResponse`**: `id`, `warehouseId`, `status`, `documentId`, `number`, `documentDate`, `employeeId`, `employeeName` (sayma təsdiqlənəndə yazılır), `lines[]` (`id`, `productId`, `countedQuantity`, `expectedQuantity`, `difference`), `version`.
- **Təsdiqləmədə işçi** (qaimə, kredit-not, mədaxil, məxaric, transfer, ilkin qalıq və onun ləğvi, inventarizasiya): opsional `employeeId` heç nə yazılmamışdan əvvəl yoxlanılır. `400` `identity.employee_unknown` (şirkətdə belə işçi yoxdur), `409` `identity.employee_inactive` (işçi deaktiv edilib). Hər iki halda heç nə təsdiqlənmir və nömrə götürülmür.
- **Mədaxildə təchizatçı**: `400` `inventory.supplier_unknown` (şirkətdə belə tərəfdaş yoxdur), `400` `inventory.not_a_supplier` (tərəfdaş təchizatçı kimi qeyd olunmayıb), `409` `inventory.supplier_inactive` (təchizatçı aktiv deyil). Heç nə təsdiqlənmir və nömrə götürülmür. `GET /api/inventory/documents/{id}` cavabında `supplierName` (təchizatçının təsdiqləmə anındakı adı) və `supplierDocumentNumber` var, təchizatçının id-si yoxdur.

### Xəta kodları (InventoryProblems)

- `404`: `inventory.not_found`, `inventory.warehouse_not_found`, `inventory.product_not_found`.
- `409`: `inventory.sold_before_count`, `inventory.sold_before_opening`, `inventory.short_on_date` (bu gündən əvvəlki tarixli satış qaiməsi və ya kredit qaiməsi: mal sonradan sayılıb, ilkin qalığı daha sonrakı tarixdəndir və ya həmin tarixdən bu günə qədər hansısa gündə qalıq sıfırdan az qalardı; `dateFaults` belə sətirlərin hamısını göstərir), `inventory.already_posted` (eyni `sourceKey`), `inventory.count_posted`, `inventory.count_moved`, `inventory.count_stale`, `inventory.warehouse_code_taken` (`holder` kimdə olduğunu göstərir), `inventory.characteristics_in_stock`, `inventory.characteristics_on_orders`, `inventory.insufficient_stock`, `inventory.counted_since` (tarixi mallardan birinin təsdiqlənmiş inventarizasiya günü və ya ondan əvvəl olan mədaxil), `inventory.warehouse_stale`, `inventory.write_contended`, `inventory.opening_stock_moved`, `inventory.opening_stock_not_received`, `inventory.opening_chart_unready`, `inventory.opening_cancel_moved`, `inventory.cancel_already_cancelled`, `inventory.cancel_not_opening`, `inventory.cancel_not_receipt`, `inventory.cancel_not_enough_stock`, `inventory.cancel_counted_after`, `inventory.cancel_entry_reversed`, `inventory.cancel_paid`, `inventory.cancel_no_value`, `inventory.cancel_debt_unknown`, `inventory.cancel_period_closed`, `numbering.series_busy`, `numbering.format_stale`, `catalog.code_series_exhausted`. Kodun, VÖEN-in və ya artikulun kimdə olduğunu deyən imtina adı yalnız `inventory.read` hüququ olana göstərir; hüquq yoxdursa, ad sahələri göndərilmir.
- Qaralamalar: `409` `inventory.draft_stale` (göndərilən `version` qaralamanınkından köhnədir), `inventory.draft_posted` (`number` və `documentId` ilə), `inventory.draft_marked` (işarələnmiş qaralamanı təsdiqləmək). `404` `inventory.not_found` başqa obyektin qaralaması üçün də qaytarılır. `400` `inventory.request_invalid` (`version` yoxdur, `kind` və ya `limit` səhvdir).
- `422`: `inventory.source_key_reserved` (`sales:` və ya `inventory:` ilə başlayan `sourceKey`; onlardan yalnız satış sənədləri və inventarizasiya istifadə edir); `numbering.prefix_invalid`, `numbering.digits_invalid`, `numbering.start_invalid`, `numbering.code_series_disabled` (anbar kodları).
- `400`: `inventory.request_invalid` (`lines` massivində `null` element), `inventory.date_in_future` (mədaxilin tarixi bu gündən sonradır), `inventory.date_before_floor` (2000-01-01-dən əvvəldir), `inventory.opening_country_unsupported` (Azərbaycan və Ukrayna xaricindəki şirkət), çatışmayan və ya diapazondan kənar `asOf`, `inventory.posting_invalid` (miqdar/maya sətr formatı), `numbering.format_incomplete` (anbar kodu qaydasında çatışmayan sahə) və s. `countedQuantity` sıfırdan kiçik olan inventarizasiya həm yaradılanda, həm sətirlər əvəz ediləndə rədd edilir; `errors` `/lines/{i}/countedQuantity` sahəsini göstərir. Sıfıra icazə var (PR #314).
- İlkin qalıq faylı: `404` `inventory.warehouse_not_found` (`warehouseId` aktiv anbar deyil); `400` `metadata.import_choice_invalid` (`columns`, `headerRow` və ya `keepTotals`), `metadata.limit_exceeded` (2 MB-dan böyük), `metadata.import_limit_exceeded` (2000 sətrdən çox; `limit` və `max` ilə), `metadata.import_header_invalid`, `metadata.import_file_empty`, `metadata.import_file_unreadable`, `metadata.import_not_utf8`, `metadata.import_active_content`, `identity.period_closed` (`asOf` şirkətin bağlı dövrünə düşür); `415` `metadata.import_type_unsupported` (XLSX və ya CSV content type deyil); `422` `metadata.import_rows_invalid` (yükləmədə yanlış sətr var: ilk 100 sətr göstərilir, heç nə yüklənmir); `409` `metadata.import_running` (şirkətdə bir yükləmə gedərkən ikincisi), `metadata.import_busy` (server başqa faylı oxuyur; bir az sonra yenidən cəhd edin); `500` `metadata.import_stopped`. Sətr xətalarının kodları `inventory.opening_row_required`, `inventory.opening_row_moved` kimidir.
- `413`: 4096 baytdan böyük kod qaydası (`PUT /settings/warehouse-code`).

### Testlər

`OpeningStockTests`, `OpeningCancelPostingTests`, `StockPostingTests`, `CountPostingTests`, `StockConcurrencyTests`, `StockMovedOutboxTests`, `StockMovementAppendOnlyTests`, `InventoryModuleTests`; ilkin qalıq faylı: `OpeningStockTests.File.cs`, `OpeningStockTests.FilledTemplate.cs`, `OpeningStockFileLogTests`, `IdempotentRoutes.cs`-də `opening-stock-file` halı və `PermissionMatrixTests.cs`-də dörd marşrut.

---

## 4. Ledger — mühasibat (`/api/ledger`)

Mənbə: `src/Modules/Ledger/ErpCore.Modules.Ledger/Endpoints/LedgerEndpoints.cs`. Jurnal **append-only**-dir: yeniləmə/silmə yoxdur; düzəliş yalnız əks yazılış (reversal) ilə.

### Endpoint-lər

| Metod + yol | İcazə | Sorğu gövdəsi | Uğurlu cavab | Nəticə |
|---|---|---|---|---|
| `GET /api/ledger/accounts` | `ledger.read` | — | `200` `AccountView[]` | Hesablar planı |
| `POST /api/ledger/accounts` | `ledger.manage` | `AccountBody` | `201` `AccountView` | Plana hesab əlavə edir |
| `PUT /api/ledger/accounts/{code}` | `ledger.manage` | `AccountUpdateBody` | `200` `AccountView` | Hesabı adlandırır/deaktiv edir (kod dəyişmir) |
| `GET /api/ledger/roles` | `ledger.read` | — | `200` `RoleView[]` | Yazılış rollarının hesab uyğunluğu |
| `PUT /api/ledger/roles/{role}` | `ledger.manage` | `RoleBody` | `200` `RoleView` | Rolu şirkətin aktiv hesabına bağlayır |
| `GET /api/ledger/trial-balance` | `ledger.read` | — (`from`, `to` query) | `200` trial balance obyekti | Jurnalı hesab üzrə cəmləyir |
| `GET /api/ledger/accounts/{code}/entries` | `ledger.read` | — (`from`, `to`, `offset`, `limit` query) | `200` hesab kartı | Bir hesabın sətirlərinin bir səhifəsi, cari qalıqla, və bütün dövrün yekunları (`limit` 1-500, susmaya görə 100) |
| `GET /api/ledger/entries` | `ledger.read` | — (`sourceType`, `sourceId` query) | `200` `{items}` | Bir satış sənədinin yazılışı və onun əks yazılışları, köhnədən yeniyə; `sourceType` `sales.invoice` və ya `sales.credit_note` olmalıdır, əks halda `400` |
| `GET /api/ledger/entries/{id}` | `ledger.read` | — | `200` entry obyekti | Bir jurnal yazılışını oxuyur |
| `POST /api/ledger/entries/{id}/reverse` | `ledger.manage` | `ReverseBody` | `200` entry obyekti | Əks yazılış yaradır. İlkin qalıq yazılışı rədd edilir (`ledger.opening_not_reversible`): əvəzinə sənədi ləğv edin. Ödənişin, qaytarmanın, digər pul qeydlərinin, təchizatçıya borcun və ya onların geri alınmasının yazılışı da (`ledger.reverse_payment_instead`), anbar sənədinin yazılışı da (`ledger.stock_entry_not_reversible`) rədd edilir. Tarix yazılışın tarixindən əvvəl ola bilməz (`409 ledger.reverse_date_early`) və yazılışın tarixi ilə şirkətin bu gününün sonuncusundan sonra ola bilməz (`400 ledger.reverse_date_future`); `yyyy-MM-dd` olmayan tarix `400 ledger.request_invalid` qaytarır |
| `GET /api/ledger/posting-failures` | `ledger.read` | — (`unresolved` query, default true) | `200` `PostingFailureView[]` | Rədd edilmiş postinglər |
| `POST /api/ledger/posting-failures/{id}/retry` | `ledger.manage` | — | `200` `PostingFailureView` | Plan düzəldiləndən sonra yenidən jurnala yazır |
| `POST /api/ledger/posting-failures/retry` | `ledger.manage` | — | `200` `{ total, posted, failed }` | Bütün açıq yazılışları təkrar edir, ən köhnədən başlayaraq. Yenə alınmayan açıq qalır və o birilərini dayandırmır; yarımçıq qalan çağırışı təkrar edin |
| `GET /api/ledger/unposted` | `ledger.read` | — | `200` `{ total, documents[] }` | Qeydə alınandan 15 dəqiqə sonra jurnal yazılışı olmayan sənədlər, rədd edilmiş yazılışlar istisna olmaqla: `sourceType`, `sourceEventId`, `number`, `recordedAt` ilə ən köhnə 200 sənəd və ümumi say |

**Rollar:** `ledger.read`/`ledger.manage` — Administrator, Mühasib (Satış/Anbarda yoxdur).

### Sorğu / cavab

- **`AccountBody`**: `code` (string), `name` (string), `type` (string), `parentCode` (string, opsional). **`AccountView`**: `id`, `code`, `name`, `type`, `parentCode`, `isActive`.
- **`AccountUpdateBody`**: `name` (string), `isActive` (bool).
- **`RoleBody`**: `accountCode` (string). **`RoleView`**: `role`, `accountCode`.
- **`ReverseBody`**: `date` (string `yyyy-MM-dd`, məcburi — null olsa `ledger.request_invalid`).
- **Dövriyyə-qalıq cavabı**: `rows[]` (`code`, `name`, `debit`, `credit`, `balance`, `openingBalance`, `closingBalance`; qalıqlar debet müsbət), `totalDebit`, `totalCredit`, `totalOpeningDebit`, `totalOpeningCredit`, `totalClosingDebit`, `totalClosingCredit`, `unresolvedPostingFailures` (int), `currency`.
- **Hesab kartı**: `code`, `name`, `currency`, `openingBalance`, `totalDebit`, `totalCredit`, `balance` (son qalıq), `lineCount`, `offset`, `unresolvedPostingFailures`, `rows[]` (`entryId`, `date`, `description`, `debit`, `credit`, `balance`). `rows[]` və `offset`-dən başqa hamısı bütün dövrə aiddir.
- **Entry cavabı**: `id`, `date`, `description`, `sourceType`, `sourceEventId`, `reversesEntryId`, `currency`, `totalDebit`, `totalCredit`, `lines[]` (`lineNo`, `accountCode`, `accountName`, `debit`, `credit`).
- **`PostingFailureView`**: `id`, `sourceType`, `sourceEventId`, `errorCode`, `errorMessage`, `occurredAt`, `resolvedAt`.

### Xəta kodları (LedgerProblems)

- `404`: `ledger.account_unknown` (hesab hesablar planında yoxdur və ya aktiv deyil; cavabda `account`, yəni onun kodu var), `ledger.entry_not_found`, `ledger.posting_failure_not_found`.
- `409`: `ledger.already_reversed` (bir yazı yalnız bir dəfə düzəldilir), `ledger.opening_not_reversible` (ilkin qalıq yazısı; əvəzinə sənədi ləğv edin), `ledger.code_taken`, `ledger.write_contended` (başqa sorğu eyni anda eyni hesab rolunu bağladı; yenidən cəhd edin), `ledger.reverse_payment_instead` (yazılış ödənişə və ya qaytarmaya aiddir; onlar `POST /api/payments/payments/{id}/reverse` və `POST /api/payments/refunds/{id}/reverse` ilə, digər pul qeydləri və təchizatçıya borclar öz `reverse` marşrutu ilə geri alınır), `ledger.stock_entry_not_reversible` (yazılış anbar sənədinə aiddir: anbar və təchizatçıya borc olduğu kimi qalardı).
- `400`: `ledger.request_invalid` və s.

### Testlər

`LedgerPostingTests`, `JournalAppendOnlyTests`, `LedgerTenantTests`, `JournalEntryTests`, `LedgerModuleTests`.

---

## 5. Şirkət profili və loqo (`/api/identity`)

Mənbə: `src/Modules/Identity/ErpCore.Modules.Identity/Endpoints/CompanyEndpoints.cs`.

### Endpoint-lər

| Metod + yol | İcazə | Sorğu gövdəsi | Uğurlu cavab | Nəticə |
|---|---|---|---|---|
| `GET /api/identity/company` | `.RequireAuthorization()` (hər üzv) | — | `200` profil obyekti | Cari şirkətin profilini oxuyur, `countryCode` (iki hərf) və `baseCurrency` ilə; hər ikisi şirkət yaradılanda təyin olunur və heç bir sorğu onları dəyişmir. `paymentTermDays` şirkətin ödəniş müddətidir, təyin olunmayıbsa `null` (14 gün) |
| `PUT /api/identity/company` | `identity.company.manage` | `CompanyBody` | `204` | Profili yeniləyir |
| `PUT /api/identity/company/logo` | `identity.company.manage` | multipart, tək fayl sahəsi | `204` | Loqonu yükləyir |
| `GET /api/identity/company/session-lifetime` | `identity.company.manage` | — | `200` `{hours, minHours, maxHours}` | Şirkətin sessiya müddəti, saatla (standart 24) |
| `PUT /api/identity/company/session-lifetime` | `identity.company.manage` | `{"hours": 1..720}` | `204` | Müddəti təyin edir; bu şirkətin sessiyaları dərhal ona uyğunlaşır (GH #6) |
| `GET /api/identity/company/calendar` | `.RequireAuthorization()` (hər üzv) | — | `200` `{timeZone, today, closedUntil}` | Şirkətin saat qurşağı və həmin qurşaqda bu günün tarixi; formalar və hesabatlar bu tarixdən başlayır. `closedUntil` sonuncu bağlı gündür, yoxdursa `null` |
| `PUT /api/identity/company/time-zone` | `identity.company.manage` | `{"timeZone": …}` | `204` | Şirkətin saat qurşağını qapalı siyahıdan təyin edir; boş və ya naməlum dəyər `400` `identity.time_zone_invalid` qaytarır |
| `PUT /api/identity/company/closed-until` | `identity.company.manage` | `{"closedUntil": "yyyy-MM-dd" \| null}` | `204` | Sonuncu bağlı günü təyin edir, `null` isə dövrü açır; bu gündən əvvəl olmayan gün və ya göndərilməyən dəyər `400` `identity.closed_until_invalid` qaytarır. Bağlı dövrə tarixlənən sənəd `400` `identity.period_closed` alır, cavabda `closedUntil` var (kredit-nota qaralamasının təsdiqlənməsi: `400` `sales.credit_note_period_closed`) |
| `PUT /api/identity/company/payment-term` | `identity.company.manage` | `{"days": 0..365 \| null}` | `204` | Ödəniş tarixi göstərilməyən qaimədə qaimə tarixindən ödəniş tarixinədək olan günləri təyin edir; `null` 14 günü qaytarır. Başqa və ya göndərilməyən dəyər `400` `identity.payment_term_invalid` qaytarır. Yadda saxlanmış sənədlərin tarixi dəyişmir; kredit-nota həmişə 14 gün alır |
| `GET /api/identity/company/display-format` | `.RequireAuthorization()` (hər üzv) | — | `200` `{"format": …}` (yadda saxlanmayıbsa `null`) | Şirkətin rəqəm, pul, `%` və tarix formatı |
| `PUT /api/identity/company/display-format` | `identity.formats.manage` | `{"format": {…}}` və ya `{"format": null}` | `204` | Saxlayır və ya silir |
| `PUT /api/identity/company/legal` | `identity.company.manage` | `{iban, secondTaxId, legalForm, issueEQaime}` (`issueEQaime` məcburi) | `204` | Hüquqi rekvizitləri saxlayır |

**Rollar:** profili, təqvimi və göstərmə formatını oxumaq — istənilən üzv; sessiya müddətini oxumaq və buradakı hər şeyi dəyişmək — yalnız `identity.company.manage` (Administrator), göstərmə formatı istisna olmaqla: onun üçün `identity.formats.manage` (Administrator) lazımdır.

### İşçilər

| Endpoint | İcazə | Sorğu gövdəsi | Uğurlu cavab | Nə edir |
|---|---|---|---|---|
| `GET /api/identity/employees` | `identity.employees.read` | — | `200`, `{id, name, warehouseId, userId, isActive}` siyahısı | Şirkətin işçiləri |
| `POST /api/identity/employees` | `identity.employees.manage` | `{name, warehouseId?, userId?, isActive?}` | `201` | İşçi əlavə edir |
| `PUT /api/identity/employees/{employeeId}` | `identity.employees.manage` | `{name, warehouseId?, userId?, isActive}` | `200` | Qeydi əvəz edir (göndərilməyən sahə boşaldılır; `isActive` mütləqdir); dəyişir və ya deaktiv edir, silmə yoxdur |
| `POST /api/identity/employees/own` | `identity.employees.read` | `{name}` | `201` | Çağıranın öz qeydi, bir dəfə |

Oxuma icazəsi Administrator, Mühasib, Satış, Kassir və Anbar rollarındadır; idarəetmə Administratorda. Kodlar: `identity.employee_name_invalid` (boş, 100 simvoldan uzun və ya gizli, yaxud idarəetmə simvolu olan ad), `identity.employee_active_required`, `identity.employee_user_not_member`, `identity.employee_warehouse_unknown` (`400`), `identity.employee_not_found` (`404`), `identity.employee_exists`, `identity.employee_user_taken` (`409`), `identity.employee_no_user` (`403`).

### Sorğu / cavab

- **`CompanyBody`**: `name`, `taxId`, `addressLine1`, `addressLine2`, `city`, `postalCode`, `email`, `phone` (hamısı string, opsional).
- **Profil cavabı**: `name`, `taxId`, `addressLine1`, `addressLine2`, `city`, `postalCode`, `email`, `phone`, `hasLogo` (bool), `iban`, `secondTaxId`, `legalForm`, `issueEQaime`. Dörd ünvan sahəsi natamam olsa belə saxlandığı kimi qaytarılır; sənədlərdə ünvan yalnız `addressLine1` və `city` birlikdə doldurulduqda çap olunur.
- **Loqo:** `multipart/form-data`, dəqiq **bir** fayl sahəsi; əks halda `identity.company_invalid` (400).
- **Görünüş formatı** (PR #217 və #228): ən çox 1024 baytlıq JSON. `format` dəqiq bu xassələri tələb edir: `version` (1); `number` — `decimal` ("," və ya ".") və `group` ("", ",", ".", "'" və ya qırılmaz boşluq, `decimal`-dan fərqli); `money` — `decimals` ("auto" və ya 0–4), `currency` ("symbol" və ya "code"), `position` ("before" və ya "after"), `gap` ("none" və ya "space"), `negative` ("minus", "hyphen" və ya "parentheses"); `percent` — `gap`; `date` — `pattern` (gün, ay və il hərəsi bir dəfə, `.` `/` `-` və ya boşluqla) və `hours` (12 və ya 24). Ekranlar saxlanmış dəyərdən istifadə edir ([Tənzimləmələr > Formatlar](settings.md), PR #285). Başlanğıc rollardan `identity.formats.manage` yalnız Administratordadir.

### Xəta kodları

- `404`: `identity.company_not_found`.
- `400`: `identity.company_invalid`, `identity.display_format_invalid` və s.

### Testlər

`CompanyProfileTests`, `LogoSanitizerTests`.

---

## 6. Üzvlər, dəvətlər və rollar (`/api/identity`)

Mənbə: `src/Modules/Identity/ErpCore.Modules.Identity/Endpoints/MemberEndpoints.cs`, `IMemberAdmin.cs`. Dəvət göndərməyin, rolları dəyişməyin, deaktiv etməyin və qəbul etməyin ekranı var ([invitations.md](invitations.md)).

### Endpoint-lər

| Metod + yol | İcazə | Sorğu gövdəsi | Uğurlu cavab | Nəticə |
|---|---|---|---|---|
| `GET /api/identity/members` | `identity.members.read` | — | `200` `MemberSummary[]` | Üzvləri və gözləyən dəvətləri siyahılayır. `sellingLimit` `{priceListId, priceListName, maxDiscountPercent}` və ya `null` olur: qüvvədə olan limit (bütün icazələri olan üzv üçün də `null`). `priceListName` siyahının adıdır, `priceListId` `null` olanda isə şirkətin əsas qiymət növünün adı; siyahı artıq yoxdursa `null` olur |
| `GET /api/identity/members/names` | `audit.entries.read` | — | `200` `[{"userId", "email"}]` | Audit jurnalının istifadəçi filtri üçün aktiv və deaktiv üzvlərin ID və e-poçtu. Ona görə `audit.entries.read` icazəsi olan hər rol bu ünvanları görür |
| `POST /api/identity/members/invitations` | `identity.members.manage` | `InviteBody` | `201` `{membershipId}` | Ünvanı rollarla dəvət edir |
| `PUT /api/identity/members/{membershipId}/roles` | `identity.members.manage` | `RolesBody` | `204` | Üzvün rollarını əvəz edir |
| `GET /api/identity/members/{membershipId}/selling-limit` | `identity.members.read` | — | `200` `SellingLimit` | Üzvün satış limitini oxuyur. [Satış sənədləri bu limitlə yoxlanır](#üzvün-ən-aşağı-satış-qiyməti) |
| `PUT /api/identity/members/{membershipId}/selling-limit` | `identity.members.manage` | `SellingLimitBody` | `204` | Limiti yazır və ya dəyişir: qiymət siyahısı və ən böyük endirim |
| `DELETE /api/identity/members/{membershipId}/selling-limit` | `identity.members.manage` | — | `204` | Limiti götürür; limit olmayanda da `204` |
| `POST /api/identity/members/{membershipId}/disable` | `identity.members.manage` | — | `204` | Üzvü deaktiv edir. Gözləyən dəvət rədd edilir (`409` `identity.invitation_pending`); onun əvəzinə dəvəti geri götürün |
| `POST /api/identity/members/{membershipId}/invitation/resend` | `identity.members.manage` | — | `204` | Gözləyən dəvəti yenidən göndərir (yeni link) |
| `POST /api/identity/members/{membershipId}/invitation/revoke` | `identity.members.manage` | — | `204` | Gözləyən dəvəti geri çəkir |
| `POST /api/identity/members/{membershipId}/sessions/revoke` | `identity.members.manage` | — | `204` | Üzvün yalnız bu şirkətdəki aktiv sessiyalarını bitirir (GH #6) |
| `GET /api/identity/roles` | `identity.roles.read` | — | `200` `RoleSummary[]` | Rolları icazələri ilə siyahılayır |

**Rollar:** `identity.members.read`/`identity.roles.read`/`identity.members.manage` — Administrator (üzvləri yalnız Administrator idarə edir).

### Sorğu / cavab

- **`InviteBody`**: `email` (string), `roles[]` (string massivi).
- **`RolesBody`**: `roles[]` (string massivi).
- **`SellingLimitBody`**: `priceListId` (GUID; göndərilmirsə və ya `null`-dursa, şirkətin əsas qiymət siyahısı), `maxDiscountPercent` (onluq ədəd mətn kimi, 0-dan 100-ə qədər, ən çox 2 onluq rəqəm; göndərilmirsə və ya `null`-dursa, 0). Boş mətn `400` cavabı ilə rədd edilir.
- **`SellingLimit`**: `limited` (true və ya false), `priceListId`, `maxDiscountPercent` (mətn; limit yoxdursa `null`).
- **`MemberSummary`**: `membershipId`, `userId`, `email`, `status`, `roles[]`, `expiresAt` (yalnız gözləyən dəvət üçün).
- **`RoleSummary`**: `id`, `name`, `permissions[]`.

### Xəta kodları

- `404`: `identity.member_not_found`, `identity.invitation_not_found` (başqa şirkətin ID-si də 404).
- `409`: `identity.member_exists`, `identity.invitation_pending`, `identity.invitation_not_pending`, `identity.invitation_revoked`.
- `429`: `identity.invitation_rate_limited` (dəvət və yenidən göndərmə: şirkət üzrə günlük və ünvan üzrə limit).
- Satış limiti: `403` `identity.cannot_change_own_selling_limit` və ya `identity.cannot_manage_higher_member`; `409` `identity.member_has_full_access` və ya `identity.invitation_revoked`; `400` `identity.price_list_not_found` (maya dəyəri siyahısı üçün də) və ya `identity.max_discount_invalid`.
- `403`: `identity.cannot_grant_unheld_permission` (özündə olmayan icazəni verə bilməz), `identity.cannot_change_own_roles`, `identity.cannot_disable_self`, `identity.last_admin` (sonuncu Administratoru silmək olmaz), `identity.cannot_revoke_own_sessions`, `identity.cannot_manage_higher_member`. Token istifadəçi bildirmirsə də 403.
- `400`: `identity.role_not_found` və s.

### Testlər

`MemberAdminTests`, `InvitationLifecycleTests`, `InvitationAcceptTests`, `TenantMembershipTests`, `SellingLimitTests`.

---

## 7. Kataloq əlavələri: qiymət siyahıları, ştrixkodlar, ƏDV (`/api/catalog`)

Mənbə: `src/Modules/Catalog/ErpCore.Modules.Catalog/Endpoints/CatalogEndpoints.cs`, `ICatalogService.cs`, `CatalogProblems.cs`. Məhsulun özünü yaratmaq/redaktə `/api/metadata/records/product` ilə gedir (ekranı var: [products.md](products.md)); bura generic formun ifadə edə bilmədiyi əlavələrdir.

### Endpoint-lər

| Metod + yol | İcazə | Sorğu gövdəsi | Uğurlu cavab | Nəticə |
|---|---|---|---|---|
| `GET /api/catalog/vat-rates` | `catalog.read` | — | `200` dərəcə massivi | Cari ölkənin bu gün qüvvədə olan ƏDV dərəcələri; hər biri `isEnabled` və `isDefault` ilə — şirkətin öz seçimi. Bağlanmış dərəcə siyahıda qalır, ona görə onu daşıyan sənədlər köhnə qaydada qiymətləndirilir. İstisna: ölkədə "ƏDV-yə cəlb olunmayan" dərəcəsi varsa (AZ, PL) və şirkətin ƏDV ödəyicisi olmadığı qeyd edilibsə, şirkət nə seçmiş olsa da, həmin dərəcə açıq və susmaya görə olur. Onda başqa dərəcəni susmaya görə etmək `409 catalog.vat_not_payer`, "ƏDV-yə cəlb olunmayan" dərəcəsini bağlamaq isə `409 catalog.vat_default_in_use` qaytarır. Şirkət yenidən ƏDV ödəyicisi olanda, yenisini seçənədək susmaya görə dərəcəsi olmur. ƏDV statusu `POST /api/sales/vat-statuses` ilə qeyd edilir; bunun üçün ekran hələ yoxdur (PR #1191) |
| `PUT /api/catalog/vat-rates/{code}` | `catalog.vat.manage` (Administrator) | `{"isEnabled": bool, "isDefault": bool}`, hər ikisi məcburi | `200` dərəcə | Dərəcəni açır, bağlayır və ya susmaya görə edir (PR #237) |
| `GET /api/catalog/products/not-subject` | `catalog.read` | — (`search`, `after`, `limit` 50, ən çox 200) | `200` `{total, items: [{id, code, name, version}], next}` | Dərəcəsi "ƏDV-yə cəlb olunmayan" olan məhsullar, koda görə sıralanmış, silinməyə işarələnənlər istisna. `next` — növbəti səhifənin `after` dəyəri |
| `POST /api/catalog/products/vat-rate` | `catalog.write` və `catalog.vat.manage` | `{vatRate, products: [{id, version}]}` (ən çox 500) və ya `{vatRate, all: true, search?, except?}` | `200` `{changed, notChanged: [{id, code, name, reason}]}` | Məhsulları "ƏDV-yə cəlb olunmayan"dan şirkətin təklif etdiyi dərəcəyə keçirir. Oxunandan sonra dəyişdirilmiş məhsul olduğu kimi qalır və siyahıda göstərilir (`catalog.product_changed`, `catalog.not_found`); təsdiqlənmiş sənədlər və qaralamalar dəyişmir. Xətalar: `400` `catalog.vat_rate_invalid`, `catalog.vat_rate_disabled`, `catalog.request_invalid`; `409` `catalog.write_contended` |
| `GET /api/catalog/settings/article` | `catalog.read` | — | `200` `{uniqueArticle}` | İki məhsulda eyni artikula qadağa olub-olmaması; şirkət yandırana qədər `false` |
| `PUT /api/catalog/settings/article` | `catalog.settings.manage` (Administrator) | `{uniqueArticle}` | `200` `{uniqueArticle}` | Təkrar artikulu qadağan edir və ya icazə verir. Artikullar təkrarlanırsa `409` `catalog.article_doubles`, `doubles` (`{article, total, products}`, ən çox 100 artikul, hər birinin 10 məhsulu) və `total` ilə; ayar söndürülü qalır |
| `GET /api/catalog/products/same-article` | `catalog.read` | — (`article`, `except` məhsul id-si) | `200` `{uniqueArticle, total, products}` | Artikulu daşıyan ən çox 3 məhsul, koda görə, silinməyə işarələnənlər də daxil. Böyük-kiçik hərf, kənar boşluqlar və Azərbaycan hərfləri nəzərə alınmır |
| `GET /api/catalog/settings/product-code` | `catalog.read` | — | `200` `SeriesFormat` | Yeni məhsulların kodu necə görünür; şirkət öz qaydasını yazana qədər `P-00001`-dən başlayır |
| `PUT /api/catalog/settings/product-code` | `catalog.settings.manage` (Administrator) | `SeriesFormatInput` | `200` `SeriesFormat` | Bu qaydanı dəyişir; mövcud kodlar olduğu kimi qalır |
| `GET /api/catalog/settings/product-code/preview` | `catalog.read` | — | `200` `{next}` | Qayda üzrə növbəti kod; heç nəyi rezerv etmir |
| `GET /api/catalog/units` | `catalog.read` | — | `200` `{code}[]` | Ölçü vahidləri |
| `POST /api/catalog/products/{id}/barcodes` | `catalog.write` | `BarcodeInput` | `201` `BarcodeView` | Məhsula ştrixkod əlavə edir |
| `GET /api/catalog/barcodes` | `catalog.read` | — (`code` query) | `200` `BarcodeView[]` | Kodu tam eyni olan ştrixkod (böyük və kiçik hərf fərqlənir, kənardakı boşluqlar nəzərə alınmır): bir və ya heç bir nəticə, `404` olmur. Deaktiv və silinməyə işarələnmiş məhsul da tapılır. Kod yoxdursa: `400` `catalog.barcode_required` |
| `POST /api/catalog/products/{id}/mark-for-deletion`, `/unmark-for-deletion` | `catalog.write` | — | `204` | Silinmə işarəsini qoyur və ya götürür; `isActive` dəyişmir |
| `DELETE /api/catalog/products/{id}/barcodes/{barcodeId}` | `catalog.write` | — | `204` | Ştrixkodu silir |
| `GET /api/catalog/price-lists` | `catalog.read` | — | `200` `PriceListView[]` | Qiymət siyahıları. `inventory.cost.read` olmadan maya dəyəri siyahısı (Maya) göstərilmir və aşağıdakı iki yol onun üçün `404` qaytarır |
| `POST /api/catalog/price-lists` | `catalog.prices.post` (Administrator) | `PriceListInput` | `201` `PriceListView` | Şirkətin baza valyutasında siyahı yaradır. Başqa siyahının adı (yalnız böyük-kiçik hərf fərqi sayılmır) `409` `catalog.price_list_name_taken`; `Kod` və `Ad` `400` `catalog.price_list_name_reserved` qaytarır |
| `PUT /api/catalog/price-lists/{id}/items` | `catalog.prices.post` | `PriceItemInput` | `200` `PriceItemView` | Məhsulun net qiymətini tarixdən etibarən təyin edir. Həmin tarixin qiymətini təsdiqlənmiş qiymət sənədi qoyubsa, `409` `catalog.price_setting.already_set`; `faults` onu göstərir |
| `GET /api/catalog/products/{id}/price-history` | `catalog.read` | — (`offset`, `limit` query, susmaya görə 50, ən çox 200) | `200` `{total, rows}` | Məhsulun sənədlərlə və kartda qoyulmuş bütün qiymətləri, ən yenisi əvvəldə; `inForce` bu gün keçərli olan qiyməti göstərir. Maya dəyəri siyahısı üçün `inventory.cost.read` lazımdır |
| `GET /api/catalog/price-setting/documents/{id}/check` | `catalog.read` | — | `200` `{faults, belowCost, wholesaleAboveSale}` | Qaralamanın təsdiqi nəyə görə rədd ediləcək və iki xəbərdarlıq. Heç nə yazmır. `inventory.cost.read` olmadan `belowCost` göndərilmir. `409` `catalog.price_setting.not_draft` |
| `POST /api/catalog/price-setting/documents/{id}/post` | `catalog.prices.post` | `{version}` (göndərilməyə bilər) | `200` sənəd | Qaralamanı təsdiqləyir. Rədd cavabında bütün səhvlər `faults` içindədir: `kind`, `row`, məhsul, qiymət növü, digər sənədin `documentId` və `documentNumber` dəyərləri və `fix`. `422` `catalog.price_setting.invalid`, `catalog.price_date_past`; `409` `catalog.price_setting.already_set`, `catalog.price_setting.not_draft`, `catalog.write_contended` |
| `GET /api/catalog/price-lists/{id}/price` | `catalog.read` | — (`productId`, `on` query) | `200` `PriceItemView` | Verilmiş tarixdə qüvvədə olan qiymət |
| `GET /api/catalog/price-setting/file` | `catalog.read` və `reporting.export` | — (`format` = `csv` (susmaya görə) və ya `xlsx`, `csv=excel-eu`) | `200` fayl | Hər məhsulun bugünkü qiymətləri, [qiymət faylı](#qiymət-faylı) |
| `GET /api/catalog/price-setting/file/parts` | `catalog.read` və `reporting.export` | — | `200` `{products, rowsPerFile, files}` | [Qiymət faylı](#qiymət-faylı) hər biri bir sənəd kimi yüklənən neçə hissədən ibarətdir; `/price-setting/file` yolunda `part` (1-dən) bir hissəni verir (olmayan hissə üçün `400` `catalog.price_file.part`) |
| `POST /api/catalog/price-setting/import` | `catalog.read` və `catalog.write` | faylın özü (`text/csv` və ya XLSX content type) | `201` `{id, products, prices}` | [Qiymət faylı](#qiymət-faylı) bir yeni qaralama qiymət sənədi kimi |
| `POST /api/catalog/price-setting/import/columns` | `catalog.read` və `catalog.write` | faylın özü; `columns`, `headerRow`, `keepTotals` və `language` query (opsional) | `200` baxış | Qiymət faylının sütunlarının nə olacağını göstərir, heç nə saxlamır |
| `GET /api/catalog/products/{id}/characteristics` | `catalog.read` | — | `200` `CharacteristicView[]` | Məhsulun dəyərləri (seriya, çalar, ölçü), deaktiv olanlar da daxil. Ekranı: [seriya üzrə uçot](series.md) |
| `POST /api/catalog/products/{id}/characteristics` | `catalog.write` | `{"value": string}` | `201` `CharacteristicView` | Dəyər əlavə edir. Məhsul işarələnməyibsə (aşağıda `characteristic-tracking`), `422` `catalog.characteristics_not_tracked` |
| `PUT /api/catalog/products/{id}/characteristics/{valueId}` | `catalog.write` | `{"value", "isActive", "version"}` | `200` `CharacteristicView` | Dəyərin adını dəyişir və ya onu deaktiv edir. Silmək yoxdur |
| `GET /api/catalog/products/{id}/characteristic-tracking` | `catalog.read` | — | `200` `{isTracked, isSwitchedOn}` | Məhsulun seriya üzrə uçotda olub-olmaması və şirkət açarının açıq olub-olmaması |
| `PUT /api/catalog/products/{id}/characteristic-tracking` | `catalog.write` | `{"isTracked": bool}` | `200` `{isTracked, isSwitchedOn}` | Məhsulu işarələyir və ya işarəni götürür. Ekranı: [seriya üzrə uçot](series.md) |

**Rollar:** `catalog.read` — Administrator, Mühasib, Satış, Kassir, Anbar. `catalog.write` — Administrator, Mühasib, Anbar (Satışda yoxdur).

### Sorğu / cavab

- **ƏDV dərəcəsi**: `code`, `percent`, `category`, `label`, `validFrom`, `validTo`, `isEnabled`, `isDefault`. Dərəcələr ölkəyə görə kodda sabitdir. Bağlanmış dərəcəni məhsula vermək olmur (`catalog.vat_rate_disabled`); dərəcəni artıq daşıyan sənədlər dəyişmir.
- **`BarcodeInput`**: `code` (string), `kind` (string — `ean13`, `ean8`, `code128`). **`BarcodeView`**: `id`, `productId`, `code`, `kind`.
- **`PriceListInput`**: `name` (string), `isDefault` (bool — default edilən siyahı əvvəlki defaultu təmizləyir; şirkət başına ən çox bir default). **`PriceListView`**: `id`, `name`, `isDefault`, `currency`, `standardKind` (`cost`, `sale` və ya `wholesale`; şirkətin özü əlavə etdiyi siyahıda null).
- **`PriceItemInput`**: `productId` (Guid), `unitPrice` (onluq sətr), `validFrom` (string tarix, opsional). **`PriceItemView`**: `id`, `priceListId`, `productId`, `unitPrice`, `validFrom`.
- **`CharacteristicView`**: `id`, `value` (1-100 simvol, böyük-kiçik hərfdən asılı olmayaraq məhsulda bir dəfə), `isActive`, `version`. `PUT` gövdəsinin hər üç sahəsi məcburidir; köhnə `version` rədd edilir. 4096 baytdan böyük gövdə `413` qaytarır.
- **`SeriesFormatInput`** və **`SeriesFormat`** (məhsul və anbar kodları): `prefix` (0-16 hərf, rəqəm və `- _ . /`, hərf və ya rəqəmlə başlayır), `digits` (1-9), `yearPart` (bool — prefiksdən sonra şirkətin ili, hər il ayrıca say), `startValue` (1-999999999), `enabled` (bool), `version` (oxunmuş versiya; hazır qayda üçün 0). Hamısı məcburidir. Hələlik qayda yalnız növbəti kodu göstərir: məhsul və anbar yenə də əl ilə yazılmış kodla saxlanılır.

### Qiymət faylı

`Kod`, oxunmayan opsional `Ad` və hər qiymət növü üçün növün adı ilə bir sütun (`PriceFileEndpoints.cs`, `PriceFileReader.cs`; istifadəçi üçün qaydalar [qiymətlərin təyin edilməsi](set-prices.md#qiymət-faylı) səhifəsindədir). Hər ikisini qiymət təyini sənədlərinin siyahısı ekranı çağırır.

- **Yükləmə (server → fayl):** silinməyə işarələnmiş məhsullar, `inventory.cost.read` olmadıqda isə maya sütunu fayla düşmür. Audit sətri yazır (entity type `catalog.prices`, action `export`).
- **Fayldan yükləmə:** XLSX və ya CSV (UTF-8), ən çox 2 MB və 5000 sətir. Qiymət ekranının işlətdiyi xidmətlə bu günün tarixli qaralama yaradır; qaralama təsdiqlənənə qədər heç bir qiymət dəyişmir. Hər uğurlu çağırış yeni qaralama yaradır.
- **Başqa adlı sütunlar:** `headerRow` və `keepTotals` məhsul faylında olduğu kimi işləyir, yükləmənin cavabında da eyni `headerRow`, `totals[]` və `remembered` var. Yükləmə `columns` seçimlərini növbəti qiymət faylı üçün yadda saxlayır; `inventory.cost.read` olmayanın dediyi "yüklənmir" yadda saxlanmır. Yükləmədə `columns` hər sütunun nə olduğunu bildirir: `Kod`, `Ad`, qiymət növünün id-si və ya oxunmayan sütun üçün `-`. `POST …/import/columns` sütunların nə olacağını göstərir və heç nə saxlamır; `inventory.cost.read` olmadan maya siyahısının adını çəkmir və heç bir sahəyə uyğun gəlməyən sütunun `samples` siyahısı boş olur.
- **Xətalar:** `400` `metadata.import_choice_invalid` (`columns`, `headerRow` və ya `keepTotals`), `metadata.limit_exceeded` (2 MB-dan böyük), `metadata.import_limit_exceeded`, `metadata.import_header_invalid` (`columns` ilə), `metadata.import_file_empty`, `metadata.import_file_unreadable`, `metadata.import_not_utf8`, `metadata.import_active_content`; `409` `metadata.import_running` (şirkətin qiymət faylı artıq yüklənir), `metadata.import_busy` (server başqa faylı oxuyur); `415` `metadata.import_type_unsupported`; `422` `catalog.price_file.no_prices`, `catalog.price_file.too_large` (20 000-dən çox qiymət və ya 20-dən çox qiymət sütunu; `size`: `rows`, `lists`, `prices`, `maxPrices`, `maxLists`, `rowsPerFile` (sətirləri azaltmaq kömək etməyəndə göndərilmir) və `listsPerFile`), `metadata.import_rows_invalid` (`counts` və ilk 100 `rows`, fayl həm də çox böyükdürsə `size` də; heç nə saxlanılmır). Bu sətirlərin hər birində `row`, `productCode` (faylda yazılan), `productName` (məhsulun adı; naməlum kod üçün faylın ad xanası) və `errors` var; sütuna aid xətada `column` (nömrəsi) və `header` (faylda adlandığı kimi; başlığı olmayan sütunda göndərilmir) olur.
- **Sətir xətaları:** `catalog.price_file.code_required`, `catalog.price_file.price_invalid`, `catalog.price_file.price_ambiguous` (`meant` əvəzinə nə yazmalı olduğunu göstərir), `catalog.price_file.product_unknown`, `catalog.price_file.product_marked`, `metadata.import_code_two_ways` (xanada rəqəm var: o, olduğu kimi şirkətin bir kodudur, əvvəlinə sıfırlar qoyulanda isə başqa kodudur; `meant` həmin başqa kodları verir), `metadata.import_duplicate_row`, `metadata.import_cell_not_text`, `metadata.import_cell_formula`, `metadata.import_cell_error`, `metadata.import_cell_characters`, `metadata.import_cell_without_header`. `product_unknown` sətrində `meant[]` ola bilər: əvvəlindəki sıfırlar itibsə, nəzərdə tutula bilən ən çox üç məhsul kodu. Rəqəm xanasındakı kod ən çox 15 rəqəmli tam ədəddirsə, rəqəmləri götürülür.

### Xəta kodları (CatalogProblems)

- `404`: `catalog.not_found`, `catalog.price_not_found`, `catalog.vat_rate_unknown`.
- `409`: `catalog.barcode_taken` (başqa məhsulun kodu), `catalog.code_taken` (`holder` kimdə olduğunu göstərir), `catalog.vat_default_in_use`, `catalog.vat_last_rate`, `catalog.vat_not_payer`, `catalog.vat_rate_conflict`, `catalog.write_contended`, `numbering.series_busy` (başqa saxlama kod götürür; yenidən saxlayın), `numbering.format_stale`, `catalog.code_series_exhausted`. Kodun, VÖEN-in və ya artikulun kimdə olduğunu deyən imtina adı yalnız `catalog.read` hüququ olana göstərir; hüquq yoxdursa, ad sahələri göndərilmir.
- `409`: `catalog.article_taken` (şirkət artikulun təkrarlanmasına icazə vermir; `products` və `total` kimdə olduğunu göstərir; məhsul yaratma və dəyişmə), `catalog.article_doubles` (ayar yandırılmır). `400`: `catalog.article_setting_invalid`. Fayl sətrində `catalog.article_taken` və ya `catalog.article_in_file` xəbərdarlıq, ayar yandırılıbsa xəta kimi gəlir.
- `400`: `catalog.unit_in_use` (sahə `/unit`: məhsul işlənib, vahid dəyişmir), `catalog.barcode_invalid` (EAN-13/EAN-8 yoxlama rəqəmi səhvdir), `catalog.vat_setting_invalid`, `catalog.vat_rate_disabled`, `numbering.format_incomplete` (kod qaydasında çatışmayan sahə) və s.
- `422`: `catalog.vat_default_must_be_enabled`, `numbering.prefix_invalid`, `numbering.digits_invalid`, `numbering.start_invalid`, `numbering.code_series_disabled`.
- `413`: 4096 baytdan böyük kod qaydası (`PUT /settings/product-code`).
- Seriya dəyərləri: `404` `catalog.not_found`, `catalog.characteristic_not_found`; `409` `catalog.characteristic_value_taken`, `catalog.characteristic_stale`; `422` `catalog.characteristics_not_tracked`; `400` `catalog.characteristic_invalid`.
- Seriya işarəsi: `404` `catalog.not_found`; `409` `inventory.characteristics_off` (şirkət açarı sönülü ikən işarələmə), `catalog.tracking_in_stock` (seriya anbarda və ya yolda ikən işarəni götürmə; `values[]`), `catalog.tracking_on_orders` (tamamlanmamış sifarişin seriyanı göstərən sətrində hələ satılmamış miqdar olarkən işarəni götürmə; `orderCount`, `orders[]` isə yalnız `sales.read` hüququ olana), `catalog.write_contended`; `422` `catalog.kind_tracks_characteristic` (xidmət); `400` `catalog.characteristic_invalid` (`/isTracked` yoxdur). `values` və `orders` ən çox 10 ad göstərir.

### Testlər

`VatRatesTests`, `BarcodesTests`, `CatalogProductTests`, `PermissionMatrixTests`, `BoundPermissionTests`.

---

## 8. Tərəfdaş əlavələri: ünvanlar, əlaqə şəxsləri və rollar (`/api/parties`)

Mənbə: `src/Modules/Parties/ErpCore.Modules.Parties/Endpoints/PartyEndpoints.cs`, `Application/IPartyService.cs`, `Endpoints/PartiesProblems.cs`, `Infrastructure/PartyService.cs`. Tərəfdaşın əsas kartını yaratmaq və redaktə etmək `/api/metadata/records/{customer,supplier}` ilə gedir (ekranı var: [partners.md](partners.md)), ünvan kitabçası və əlaqə şəxsləri kartın altında aşağıdakı marşrutlarla göstərilir, ikinci rol da oradan verilir.

**Əsas kartı axtarmaq və arxivləmək** (PR #236): `GET /api/metadata/records/{customer,supplier}?q=<mətn>` süzülə bilən mətn sahələrində registrə baxmadan axtarır (ən çox 200 simvol, əks halda `metadata.query_invalid`). Hər tərəfdaşda `isActive` boolean sahəsi var: yenisi həmişə aktivdir; arxivləmək üçün qeydi `isActive: false` ilə `PUT` edin (ekranda formada **Aktiv**-i söndürün).

### Endpoint-lər

| Metod + yol | İcazə | Sorğu gövdəsi | Uğurlu cavab | Nəticə |
|---|---|---|---|---|
| `GET /api/parties/{id}` | `parties.read` | — | `200` `PartyView` | Bir tərəfdaşı bütün ünvanları və əlaqə şəxsləri ilə qaytarır |
| `POST /api/parties/{id}/addresses` | `parties.write` | `AddressInput` | `201` `PartyView` | Tərəfdaşa ünvan əlavə edir |
| `PUT /api/parties/{id}/addresses/{addressId}` | `parties.write` | `AddressInput` | `200` `PartyView` | Mövcud ünvanı dəyişir |
| `DELETE /api/parties/{id}/addresses/{addressId}` | `parties.write` | — | `200` `PartyView` | Ünvanı silir |
| `POST /api/parties/{id}/contacts` | `parties.write` | `ContactInput` | `201` `PartyView` | Tərəfdaşa əlaqə şəxsi əlavə edir |
| `PUT /api/parties/{id}/contacts/{contactId}` | `parties.write` | `ContactInput` | `200` `PartyView` | Əlaqə şəxsini dəyişir |
| `DELETE /api/parties/{id}/contacts/{contactId}` | `parties.write` | — | `200` `PartyView` | Əlaqə şəxsini silir |
| `POST /api/parties/{id}/roles` | `parties.write` | `RoleRequest` | `200` `PartyView` | Tərəfdaşa `customer` və ya `supplier` rolunu verir (artıq varsa no-op) |
| `GET /api/parties/retail-buyers` | `parties.read` | — | `200` `RetailBuyerView[]` | Hər mağazanın pərakəndə alıcısını sadalayır (yoxdursa boş) |
| `PUT /api/parties/retail-buyers/{warehouseId}` | `identity.company.manage` | `{"offered": bool}` | `200` `RetailBuyerView` və ya `204` | Anbarın pərakəndə alıcısını yaradır, qaytarır və ya təklifdən çıxarır; `offered` `false` olanda və alıcı yoxdursa `204` |

**Mağazanın pərakəndə alıcısı** (ekranı: [piştaxta satışı](counter-sale.md)): hər şirkət və anbar üçün bir müştəri. Adı şirkətin ölkəsinin dilində olur (`AZ`, `UA`, `PL`; qalan ölkələr üçün ingiliscə), `AZ` üçün "Pərakəndə alıcı, <anbar>", və anbarın adı dəyişəndə o da dəyişir. `shop` növlü anbar yaratmaq və ya anbarın növünü `shop` etmək alıcını özü yaradır (`WarehouseHandlers.cs`). `RetailBuyerView`: `id`, `name`, `warehouseId`, `offered`. Kartı dəyişdirilə bilməz: qeydin yenilənməsi və ya idxalı, rol, ünvan, əlaqə şəxsi və qrupa təyin `parties.retail_buyer_protected` ilə rədd edilir. Onun sifarişləri həmin mağazaya aiddir: onun üçün başqa anbarla və ya anbarsız sifariş yaratmaq və ya dəyişmək, habelə ikisi fərqli olduqda belə sifariş üzrə avans qəbul etmək `409` `sales.order_advance_other_shop` ilə rədd edilir.

**Rollar:** `parties.read` — Administrator, Mühasib, Satış, Kassir, Anbar. `parties.write` — Administrator, Mühasib, Satış (Anbar rolunda yoxdur). `parties.add_customer` — Kassir.

**Yalnız müştəri əlavə etmək** (`parties.add_customer`): `parties.read` ilə birlikdə yalnız `POST /api/metadata/records/customer` marşrutunu açır. `creditLimit` və `group` doldurulubsa, cavab `400 parties.add_only_field` olur. VÖEN artıq başqa qeyddədirsə, cavab `409` `parties.tax_id_taken_customer`, `parties.tax_id_taken_inactive_customer`, `parties.tax_id_taken_supplier` və ya `parties.tax_id_taken_inactive_supplier` olur (`existingPartyId` və `party` uzantıları ilə).

### Sorğu / cavab

- **`AddressInput`**: `kind` (string: `registered`, `delivery`, `billing`), `line1` (string, məcburi), `line2` (string?, opsional), `city` (string, məcburi), `postalCode` (string, məcburi), `country` (2 hərfli ölkə kodu, məcburi), `isPrimary` (bool — `true` göndərildikdə eyni `kind` üzrə əvvəlki əsas ünvan sıfırlanır).
- **`ContactInput`**: `name` (string, məcburi), `role` (string?, opsional), `email` (string?, opsional, format yoxlanılır), `phone` (string?, opsional).
- **`RoleRequest`**: `role` (`"customer"` və ya `"supplier"` — məsələn eyni VÖEN-li müştərini ikinci qeyd yaratmadan həm də təchizatçı edir).
- **`PartyView`**: `id`, `version`, `kind` (`individual` / `legal`), `isCustomer`, `isSupplier`, `name`, `taxId`, `country`, `email`, `phone`, `creditLimit` (`{amount, currency}`?), `addresses[]` (`id`, `kind`, `line1`, `line2`, `city`, `postalCode`, `country`, `isPrimary`), `contacts[]` (`id`, `name`, `role`, `email`, `phone`).

### Xəta kodları (PartiesProblems)

- `404`: `parties.not_found` (tərəfdaş və ya alt ünvan/əlaqə tapılmadı).
- `409`: `parties.tax_id_taken` (`existingPartyId`, `party`, `partyActive` və `taxId` uzantıları ilə), `parties.stale`. Kodun, VÖEN-in və ya artikulun kimdə olduğunu deyən imtina adı yalnız `parties.read` hüququ olana göstərir; hüquq yoxdursa, ad sahələri və `existingPartyId` göndərilmir.
- `400`: `parties.address_invalid`, `parties.contact_invalid`, `parties.role_invalid` (`role` yalnız `customer` və ya `supplier` ola bilər).
- `400`: `parties.retail_buyer_protected`, `parties.retail_buyer_warehouse_invalid` (naməlum və ya qeyri-aktiv anbar).

### Testlər

`PartyRolesTests`, `PartyQueryTests`, `TaxIdsTests`, `PartiesModuleTests`.

---

## Anbar qalığı hesabatı (`/api/reporting/stock`)

**Hesabatlar > Anbar qalıqları**nın [ekranı](reports.md) var; bu, onun arxasındakı API-dir. **Seriya və vəziyyətlər** seçimi açıq olanda ekran seriya və vəziyyət üzrə bölgünü (`split=true`) istəyir. Mənbə: `ReportingEndpoints.cs`, `ReportingWire.cs`, `ReportService.cs` (Reporting modulu); `IStockQuery.cs`-dəki `StockSplit` (Inventory modulu).

### Endpoint-lər

| Metod + yol | İcazə | Sorğu parametrləri | Uğurlu cavab |
|---|---|---|---|
| `GET /api/reporting/stock` | `reporting.stock` | `asOf`, `groupBy`, `warehouseId`, `product`, `split`, `reconciliation`, `limit`, `cursor`, `all` | `200` JSON |
| `GET /api/reporting/stock/reconciliation` | `reporting.stock` | `asOf` | `200` JSON |
| `GET /api/reporting/month-end` | `ledger.read` | `month` | `200` JSON |
| `GET /api/reporting/stock/export` | `reporting.stock` və `reporting.export` | `asOf`, `groupBy`, `warehouseId`, `product`, `split`, `format`, `csv` | `200` fayl |

**Başlanğıc rollar:** Administrator və Mühasib. Anbarlarla məhdudlaşdırılmış istifadəçiyə bu ünvanların hamısı `403 access.out_of_scope` cavabı verir. `month-end` cavabında istifadəçinin hesabatına hüququ olmayan yoxlamanın rəqəmləri `null` olur.

### Sorğu

- `asOf` (`yyyy-MM-dd`): verilməyəndə şirkətin saat qurşağı ilə bugündür. Keçmiş tarixdə ehtiyat və sərbəst rəqəmlər yoxdur.
- `groupBy`: `warehouse` və ya `product`. Verilməyəndə hər məhsul üçün bütün anbarlar üzrə bir sətir olur.
- `warehouseId`: bir anbar. `product`: məhsulun adının bir hissəsi.
- `limit`: bir səhifədəki sətirlərin sayı, 1-dən 500-ə qədər; standart 500. `cursor`: əvvəlki səhifənin `nextCursor` dəyəri.
- `all=true`: bir cavabda bütün sətirlər gəlir (yükləmənin sətir həddinə qədər), `limit` nəzərə alınmır. `GET /api/reporting/sales` də onu qəbul edir.
- `split=true`: sətirləri seriya və vəziyyət üzrə bölür. Bunun üçün `inventory.read` də lazımdır. O hüquq yoxdursa, bölgü xəta verilmədən buraxılır.
- `reconciliation=false`: jurnalla müqayisəni buraxır (`reconciliation` onda `null` olur), buna görə sətirlər daha tez gəlir. Verilməyəndə cavabda müqayisə əvvəlki kimi var.

### Cavab

- `asOf`, `currency`, `rows[]`, `totalQuantity`, `totalUnit`, `totalValue`, `totalReserved`, `totalFree`, `nextCursor`, `reconciliation`.
- `groupBy` verildikdə əlavə olaraq `groupBy`, `groups[]`, `onTheWayGroups[]`, `onTheWayTotal`, `onTheWayInTotal`.
- `rows[]`: `warehouseId`, `warehouseName`, `productId`, `productName`, `quantity`, `unit`, `value`, `reserved`, `free`, `onTheWay`.
- `inventory.cost.read` olmadan dəyərlər `null`-dur, `reconciliation` da həmçinin.
- `/stock/reconciliation` cavabında `asOf` və `reconciliation` var: həmin müqayisə ayrıca. O, həmişə bütün şirkət üzrədir. Ekran onu sətirlərdən sonra istəyir.

### Bölgü

Sətirdəki malın bir hissəsi seriyaya aiddirsə və ya **Yeni** vəziyyətdə deyilsə, sətirdə iki əlavə sahə olur: `parts[]` və `sellableQuantity`. Başqa sətirlərdə bu iki sahə yoxdur.

- `parts[]`: `characteristicId`, `characteristic`, `stateId`, `state`, `canBeSold`, `quantity`.
- Hissələrin cəmi sətrin `quantity` dəyərinə bərabərdir. Seriyasız **Yeni** mal ayrıca bir hissədir, siyahıda birincidir, `state` dəyəri `New`, `characteristicId` və `stateId` dəyərləri isə `null`-dur.
- `sellableQuantity` satıla bilən vəziyyətlərdəki miqdardır. Ehtiyat bundan çıxılmır.
- Yekunlar və qrup rəqəmləri dəyişmir.

`split=true` ilə yükləmədə bölgüsü olan hər sətirdən sonra hər hissə üçün bir sətir gəlir; onun miqdarı **Of which** sütunundadır.

### Xəta kodları

- `400`: `reporting.request_invalid` (səhv tarix və ya qruplaşdırma), `reporting.format_invalid`.
- `403`: icazə çatışmır; anbarlarla məhdudlaşdırılmış istifadəçi üçün `access.out_of_scope`.
- `409`: `reporting.mixed_currency`.
- `413`: `reporting.export_too_large`.

### Testlər

`Reporting/ReportingReportTests.cs`, `Reporting/ReportingStockDateTests.cs`, `Inventory/StockSplitReadTests.cs`, `Auth/PermissionMatrixTests.cs`.

---

## Məhsul üzrə hesabatlar (`/api/reporting`)

**Məhsul üzrə satış** və **Məhsul üzrə gəlir** hesabatlarının [ekranı var](reports.md#məhsul-üzrə-satış-və-məhsul-üzrə-gəlir); aşağıdakı onların API-sidir. Bunlar **Satış hesabatı**nın məhsul üzrə qruplaşdırılması deyil. Mənbə: `ProductReportEndpoints.cs`, `ProductReports.cs`, `ReportingWire.cs` (Reporting modulu).

### Endpoint-lər

| Metod + yol | İcazə | Sorğu parametrləri | Uğurlu cavab |
|---|---|---|---|
| `GET /api/reporting/sales-by-product` | `reporting.sales` | `from`, `to`, `warehouseId`, `search`, `limit`, `cursor` | `200` JSON |
| `GET /api/reporting/sales-by-product/export` | `reporting.sales` və `reporting.export` | `from`, `to`, `warehouseId`, `search`, `format`, `csv` | `200` fayl |
| `GET /api/reporting/income-by-product` | `reporting.sales` və `inventory.cost.read` | `from`, `to`, `warehouseId`, `search`, `priceListId`, `limit`, `cursor` | `200` JSON |
| `GET /api/reporting/income-by-product/export` | `reporting.sales`, `inventory.cost.read` və `reporting.export` | `from`, `to`, `warehouseId`, `search`, `priceListId`, `format`, `csv` | `200` fayl |

**İlkin rollar:** Məhsul üzrə satış Administrator, Mühasib və Satış rollarına açıqdır. Məhsul üzrə gəlir və hər iki yükləmə Administrator və Mühasib üçündür. Məkanlarla məhdudlaşdırılmış üzvə dörd marşrutun hamısı `403 access.out_of_scope` ilə rədd edilir.

### Sorğu parametrləri

- `from`, `to` (`yyyy-MM-dd`): verilməsə, dövr şirkətin saat qurşağı ilə bu ayın ilk günündən bu günə qədərdir.
- `warehouseId`: bir anbar (mağaza). Anbarsız qaimə yalnız bu filtr işlədilməyəndə hesaba düşür.
- `search`: məhsulun adının və ya kodunun bir hissəsi, yaxud bütöv ştrixkod.
- `limit`: bir səhifədəki sətir sayı, susmaya görə 100, 1-dən 500-ə qədər. `cursor`: əvvəlki səhifənin `nextCursor` dəyəri.
- `format`: `csv` (susmaya görə) və ya `xlsx`. `csv=excel-eu` nöqtəli vergül ayırıcısı və onluq vergül verir.

### Nə hesablanır

1. **Verilmə tarixi** dövrə düşən təsdiqlənmiş qaimələr və kredit qaimələri. Kredit qaiməsi öz dövründə çıxılır.
2. Hər məhsula bir sətir; sətirlər ada görə Azərbaycan əlifbası sırasındadır.
3. Müxtəlif ölçü vahidlərini toplamaq lazım gələndə `unit` və `quantity` `null` olur.
4. `rowCount` və `totals` yalnız səhifəni deyil, filtrdən keçən bütün nəticəni əhatə edir.

### Cavab: Məhsul üzrə satış

- `from`, `to`, `currency`, `showVat`, `rowCount`, `nextCursor`.
- `rows[]`: `productId`, `name`, `code`, `unit`, `quantity`, `net`, `vat`, `gross`.
- `totals`: `unit`, `quantity`, `net`, `vat`, `gross`.
- `reconciliation`: mühasibat jurnalı ilə müqayisə, satış hesabatındakı kimi. Yalnız ilk səhifədə, `warehouseId` və `search` olmadan gəlir; əks halda `null` olur.
- Dövrdə ƏDV varsa və ya şirkət `to` tarixində ƏDV ödəyicisidirsə, `showVat` `true` olur. `false` olanda `net` və `vat` `null`-dur.

### Cavab: Məhsul üzrə gəlir

- `from`, `to`, `currency`, `showVat`, `priceListId`, `priceListName`, `rowCount`, `nextCursor`, `reconciliation`.
- Məhsul üzrə satışda olduğu kimi, `reconciliation` yalnız ilk səhifədə, `warehouseId` və `search` olmadan gəlir.
- `rows[]`: `productId`, `name`, `code`, `unit`, `quantity`, `sales`, `cost`, `income`, `noPrice`.
- `totals`: `unit`, `quantity`, `sales`, `cost`, `income`, `noPriceProducts`, `leftOutSales`.
- `sales` ƏDV-siz məbləğdir. `income` = `sales` − `cost`.
- **`priceListId` olmadan:** `cost` həmin sənədlərin anbar hərəkətlərinə yazılmış maya dəyəridir. Qaytarmalar çıxılır.
- **`priceListId` ilə:** `cost` = miqdar × siyahının satış günündəki qiyməti. Qaytarma öz satışının qiyməti ilə hesablanır.
- **Xidmətin** maya dəyəri yoxdur: `cost` `null`-dur, `income` isə `sales`-ə bərabərdir.
- **Qiymət yoxdursa:** məhsulun satış və ya qaytarmalarından biri üçün siyahıda qiymət yoxdursa, sətirdə `noPrice: true` olur, `cost` və `income` verilmir. Maya dəyəri və gəlir cəmləri belə məhsulları saymır. `noPriceProducts` onların sayı, `leftOutSales` isə onların satışıdır. Beləliklə `sales` = `cost` + `income` + `leftOutSales`.

### Yükləmələr

Faylda filtrdən keçən bütün sətirlər və cəm sətri olur. Jurnalla müqayisə olmur. ƏDV yoxdursa, Məhsul üzrə satış faylında Net, VAT və Gross əvəzinə bir **Amount** sütunu olur. Siyahı qiymətləri ilə hesablananda maya dəyəri sütununda siyahının adı yazılır. Məhsul üzrə gəlir faylında qiyməti olmayan məhsulun maya dəyəri və gəlir xanalarında **No price** yazılır, **Total** sətrindən sonra isə belə məhsulların satışını göstərən **Of it without a price** sətri gəlir. Hər yükləmə bir audit qeydi yazır: əməliyyat `export`, obyekt tipi `reporting.export`. Axtarış mətni saxlanmır.

### Xəta kodları

- `400`: `reporting.request_invalid` (səhv tarix, `from` `to`-dan sonradır və ya korlanmış cursor), `reporting.format_invalid`.
- `403`: icazə çatmırsa (`inventory.cost.read` daxil olmaqla), adi `403` qaytarılır.
- `404`: `reporting.price_list_not_found`.
- `409`: `reporting.mixed_currency` (sənəd və ya qiymət siyahısı başqa valyutadadır).
- `413`: `reporting.export_too_large` (100 000 və daha çox sətir).

### Testlər

`Reporting/ProductReportTests.cs`, `Auth/ProductReportVisibilityTests.cs`, `Auth/PermissionMatrixTests.cs`, `ProductReportsTests.cs`.

---

## Axtarış (`/api/search`)

`GET /api/search?q=` — daxil olmuş istənilən üzv. `customers` və `suppliers` (ad və ya VÖEN mətni ehtiva edir), `products` (kod və ya ad; `markedForDeletion` məhsulun silinməyə işarəli olub-olmadığını bildirir) və `documents` qaytarır, hər növdən ən çox 5. Müştəri, təchizatçı və məhsul bir simvoldan axtarılır; `documents` iki simvoldan (daha qısa olanda boş siyahı). Sənəd nəticəsi `{kind, id, number, date, name, reference}`-dir: `kind` bunlardan biridir: `order`, `invoice`, `credit_note`, `receipt`, `issue`, `transfer`, `opening`, `count`, `price_document`, `supplier_payment`, `expense`, `money_transfer`, `owner_money`; qaralamada `number` null-dur; `name` müştəri və ya təchizatçıdır; `reference` mədaxildə təchizatçının öz nömrəsidir. Nəticədə məbləğ olmur. `more` 5-dən çox nəticəsi olan növləri bildirir. `parties.read`, `catalog.read` (məhsullar və qiymət sənədləri), `sales.read`, `inventory.read`, `payments.out` və ya `payments.shop_expense` (öz mağazanın xərcləri) yoxdursa, həmin növ cavabda olmur və hər növ öz siyahısının yer məhdudiyyətini saxlayır. Xətalar: `400` `search.query_required`, `search.query_too_long` (100 simvoldan çox), `search.query_invalid` (idarəedici simvollar). Mənbə: `SearchEndpoints.cs`, `GlobalSearch.cs`; testlər `SearchTests.cs`, `SearchDocumentsTests.cs`.

- **Uyğunluq:** registr nəzərə alınmır, `ə ş ç ö ü ğ ı` hərfləri `e s c o u g i` ilə də tapılır, mətnin kənar boşluqları atılır, `%`, `_` və `\` adi simvol kimi axtarılır. Boş mətn `search.query_required` qaytarır.
- **Sıralama:** müştərilər və təchizatçılar ada görə, məhsullar koda görə, sənədlər isə növdən asılıdır. Müştəri sifarişləri, qaimələr, kredit-notalar və inventarizasiyalar ən son yaradılandan başlayaraq gəlir (sənəd tarixinə görə yox). Mədaxil, məxaric, yerdəyişmə, ilkin qalıq, qiymət sənədləri və pul qeydləri sənəd tarixinə görə, ən yenidən başlayaraq gəlir.
- **Nə tapılır:** deaktiv edilmiş müştəri, təchizatçı və məhsullar da `isActive: false` ilə qaytarılır. Nömrəsi olmayan qaralama yalnız uyğun gələn adı olanda tapılır: qaimə və kredit-nota müştərinin adı ilə, mədaxil təchizatçının adı və ya təchizatçının öz sənəd nömrəsi ilə. Nömrəsi olmayan digər qaralamalar tapılmır.
- **Sahələr:** müştəri və təchizatçı `id`, `name`, `taxId`, `isActive`; məhsul `id`, `code`, `name`, `isActive`; sənəd `kind`, `id`, `number`, `date`, `name`, `reference` (növlər yuxarıda sadalanıb). Cavabda kənar boşluqları atılmış `query` də olur.

**Ekranda:** yuxarı paneldəki **Hər yerdə axtar (Ctrl+F)** sahəsi ([naviqasiya](navigation.md)).

---

## Siyahıları yükləmək (CSV / XLSX)

Aşağıdakı hər marşrut bir siyahını fayl kimi yükləyir (PR #287). Siyahılardakı **CSV** və **XLSX** düymələri bu marşrutları çağırır. Cədvəldəki icazə **və** `reporting.export` tələb olunur (ilkin rollar: Administrator və Mühasib; Satış və Anbar rollarında yoxdur).

| Marşrut | Oxuma icazəsi | Filtrlər |
|---|---|---|
| `GET /api/sales/orders/export` | `sales.read` | `from`, `to`, `q`, `customerId`, `status` |
| `GET /api/sales/invoices/export` | `sales.read` | `kind`, `status`, `customerId`, `from`, `to`, `q`, `warehouseId` |
| `GET /api/payments/payments/export` (son sütunlar: `Order id`, `Order number`, `Opening debt id`, `Old document number`, `Customer`, `Opening advance id`) | `payments.read` | `invoiceId`, `openingDebtId`, `from`, `to`, `method` |
| `GET /api/inventory/warehouses/export` | `inventory.read` | — |
| `GET /api/inventory/movements/export` | `inventory.read` | `productId`, `warehouseId`, `from`, `to`, `sourceType` + `sourceId` |
| `GET /api/inventory/transfer-differences/export` | `inventory.read` + `reporting.export` | `from`, `to`, `fromWarehouseId`, `toWarehouseId`, `productId`, `reason` |
| `GET /api/inventory/counts/export` | `inventory.read` | `status`, `warehouseId`, `from`, `to` |
| `GET /api/catalog/price-lists/export` | `catalog.read` | — |
| `GET /api/catalog/vat-rates/export` | `catalog.read` | — |
| `GET /api/metadata/records/{entity}/export` | obyektin oxuma icazəsi (siyahıdakı kimi) | `where`, `sort`, `q`, `hideMarked` |

- `format` — `csv` (susmaya görə) və ya `xlsx`; başqa dəyər `400 reporting.format_invalid` verir.
- `csv=excel-eu` — nöqtəli vergül ayırıcısı və onluq vergül.
- 100 000 və daha çox sətir `413 reporting.export_too_large` verir; filtrləri daraldın.
- Satış sifarişləri və qaimələrdə hər sənəd bir sətirdir (sənəd sətirləri yoxdur). Son iki sütun `Comment` və `Responsible id`-dir (sənədi yaradanın istifadəçi identifikatoru; köhnə sənədlərdə boşdur).
- Qeyd (record) faylında `Id`, hər sahə üçün bir sütun (ingiliscə ad; pul sahəsi məbləğ və valyuta sütunudur), `Created at`, `Updated at` var. Müştəri, təchizatçı və məhsulların `group` sütununda qrupun adı yazılır.
- `hideMarked=true` silinməyə işarəli qeydləri fayla salmır. Bu parametr olmadıqda hamısı fayla düşür.
- ƏDV dərəcələri bu gün (şirkətin saat qurşağı üzrə) qüvvədə olan dərəcələrdir.
- Hər yükləmə bir audit qeydi yazır: əməliyyat `export`, obyekt tipi məsələn `inventory.movements` və ya `metadata.records.customer`, format, sətir sayı və filtrlər. Axtarış və `where` mətni saxlanmır, yalnız istifadə olunduğu qeyd edilir. Rədd edilən sorğu qeyd yazmır.
- Anbar qalıqları (anbar hesabatının exportundan istifadə edin), ledger, üzvlər və rollar üçün siyahı exportu yoxdur. Audit qeydlərinin öz exportu var (Audit bölməsinə baxın).

Kod: `ListExport.cs`, `ExportWriter.cs`, `*ExportEndpoints.cs`. Testlər: `Reporting/ListExportTests.cs`.

---

## Məhsulları, müştəriləri və təchizatçıları fayldan yükləmək (`/api/metadata/records/{entity}/import`)

Məhsullar, müştərilər və təchizatçılar XLSX və ya CSV faylından yaradıla bilər. Ekranda bu, onların siyahılarının üstündəki **Fayldan yüklə** düyməsidir ([məhsullar](products.md#məhsulları-fayldan-yükləmək), [müştərilər](partners.md#müştəriləri-fayldan-yükləmək), [təchizatçılar](partners.md#təchizatçıları-fayldan-yükləmək)). `{entity}` — `product`, `customer` və ya `supplier`; başqa obyekt `404` verir. Qiymətlər yüklənmir.

| Metod + yol | İcazə | Sorğu gövdəsi | Uğurlu cavab | Nəticə |
|---|---|---|---|---|
| `GET /api/metadata/records/{entity}/import/template?language=az` | obyektin oxuma **və** yazma icazəsi | — | `200` XLSX | Doldurulacaq fayl: hər sahə üçün bir sütun (şirkətin öz sahələri də daxil) və onları izah edən ikinci vərəq. `language` — `az`, `en`, `uk` və ya `pl`; başqa dəyər ingiliscə verir |
| `POST /api/metadata/records/{entity}/import` | eyni | faylın özü, məzmun tipi `text/csv` və ya `application/vnd.openxmlformats-officedocument.spreadsheetml.sheet` | `200` hesabat | Hər sətri yoxlayır, heç nə saxlamır |
| `POST /api/metadata/records/{entity}/import?apply=true` | eyni | eyni | `200` hesabat | Faylı yenidən yoxlayır və yeni qeydləri yaradır |
| `POST /api/metadata/records/{entity}/import/columns` | eyni | faylın özü; `columns`, `word`, `headerRow`, `keepTotals` və `language` query (opsional) | `200` baxış | Faylın sütunlarının və sözlərinin nə olacağını göstərir, heç nə saxlamır |

**Rollar:** məhsullar üçün `catalog.read` və `catalog.write` (Administrator, Mühasib, Anbar), müştərilər və təchizatçılar üçün `parties.read` və `parties.write` (Administrator, Mühasib, Satış) lazımdır.

- **Fayl:** ilk on sətirdən birində sütun adları yazılır: sahənin adı, istənilən dildə etiketi və ya başqa proqramların işlətdiyi ad (`ImportProfile.cs`-də `ColumnWords`; şirkətin öz etiketi üstündür). Vahid qısa da yazıla bilər (`ChoiceWords`: `əd`, `kq`, `lt`). CSV UTF-8 olmalıdır, xanalar `,` və ya `;` ilə ayrılır. Ən çox 2 MB, 2 000 sətir, 30 sütun və bir xanada 1 000 simvol. Düstur, tanınmayan sütun adı, rəqəm kimi yazılmış kod və ya VÖEN qəbul edilmir.
- **Fayl haqqında deyilənlər** (yoxlamanın, yükləmənin və baxışın query-si; fayl heç vaxt dəyişdirilmir): `columns=1:code,2:name,5:-` sütuna 1-dən başlayan nömrəsi ilə sahə verir, yüklənməyən sütuna isə `-`. Siyahıda olmayan sütun başlığına görə oxunur. `headerRow=3` sütun adlarının hansı sətirdə olduğunu bildirir (1-dən 10-a qədər); o yoxdursa, tanınan adı ən çox olan sətir götürülür və ondan yuxarıdakı sətirlər yüklənmir. `keepTotals=true` yekuna oxşayan sətirləri də yükləyir, əks halda onlar buraxılır. `word=unit:C62:pcs` (50-yə qədər söz üçün təkrarlanır) seçim sözünün hansı dəyər olduğunu bildirir. Sütunları oxuya bilən yoxlama və yükləmə `columns` və `word` ilə deyilənləri başlığın və ya sözün mətninə görə, şirkət və fayl növü üçün yadda saxlayır; baxış saxlamır. İlkin qalıq faylında `inventory.cost.read` olmayanın dediyi "yüklənmir" və maya sütunu üçün etdiyi başqa seçim yadda saxlanmır. Yadda qalan yalnız növbəti sorğuda deyilməyəni tamamlayır: sorğuda deyilən və sahənin adını daşıyan başlıq ondan üstündür. `headerRow` və `keepTotals` yadda saxlanmır.
- **Baxış** (`/import/columns`): `rows` (sətirlərin sayı), `columns[]` (`column`, `header`, ən çox üç `samples`, `field`, `problem`: `unknown`, `ambiguous`, `unsupported`, `repeated`, `unnamed` və ya `suggested` (`field` yalnız təklifdir, yoxlama onu `columns`-da gözləyir), həmçinin `elsewhere[]`: belə sütunu götürən başqa yükləmələr, `prices`, `openingStock` və ya `debts`), `fields[]` (`name`, `language` dilində `label`, `needed` və seçimin `options[]` siyahısı), `words[]` (`field`, `word`, dəyəri `value` və ya null, `rows`; ən çox 50, izah olunmayanlar əvvəldə), `wordCount`, `headerRow`, `firstRows[]` (ən çox on: `row` və `cells[]`, boş xana null olur) və `totals[]` (`row`, `word`: yekuna oxşayan sətirlər) və `remembered` (sütun və ya sözün əvvəlki faylda seçildiyi kimi oxunduğu). Qiymət və ilkin qalıq faylına baxış da eyni cavabı verir, amma sözlər və `elsewhere` olmadan.
- **Hesabat:** `applied`, `remembered`, `counts`, `headerRow`, `totals[]` (buraxılan yekun sətirləri: `row`, `word`) və `rows[]` (fayldakı `number`, `outcome`, `name`, `key`, `existing`, `errors[]`: `field`, `column`, `code`, `message`, `rules`, `rows`; xanadakı dəyər sahənin seçimlərindən deyilsə, `typed` və icazə verilən `allowed[]`; `metadata.import_amount_mark` üçün, yəni mətn xanasında tək nöqtə və ya vergül olan, ondan əvvəl 0 ilə başlamayan bir-üç rəqəm, sonra isə düz üç rəqəm gələn pul məbləği (`1.250` və ya `1,250` kimi) üçün, `typed` və onun əvəzinə yazılacaqlar `meant[]`: belə məbləğ həm minlik, həm də onluq hissə ola bilər, ona görə təxmin edilmir; iş kitabının ədəd xanası olduğu kimi oxunur). Yoxlamadan sonra nəticə `new`, `role`, `existing` və ya `invalid`, yükləmədən sonra `created`, `roleAdded`, `skipped` və ya `failed` olur.
- **Hər sənədin ayrıca sətri olan fayl** (yoxlamada və yükləmədə `repeats=true`; yalnız müştəri və təchizatçılar üçün, məhsul faylında nəzərə alınmır): VÖEN-i eyni olan, VÖEN yoxdursa, adı və telefonu eyni olan sətirlər bir tərəfdir. Onlardan birincisi `rows[]`-da `repeats` ilə (həmin tərəfin daha neçə sətrinin siyahıda olmadığı) göstərilir; səhv sətir həmişə ayrıca göstərilir və bu saya daxil olmur. Bir VÖEN üçün fərqli adlar həmin sətirlərin hər birində `metadata.import_two_names` olur (`typed` VÖEN, `meant[]` adlar, `rows` digər sətirlərdir). VÖEN-i olmayan sətirlə eyni adlı, VÖEN-i olan sətirlərin bir tərəf olduğu aydın deyilsə (iki VÖEN var və ya yalnız birinin kartı var), sətir `metadata.import_tax_id_needed` olur (`rows` VÖEN-i olan sətirlərdir).
- **Bir səhv sətir yükləməni dayandırır:** cavab eyni `rows` ilə `422 metadata.import_rows_invalid` olur və heç nə saxlanılmır.
- **Eyni faylı təkrar yükləmək** yalnız çatışmayanları əlavə edir. Məhsul koduna görə, müştəri və təchizatçı VÖEN-ə görə, VÖEN yoxdursa ad və telefona görə tanınır. Mövcud qeyd heç vaxt dəyişdirilmir, yalnız çatışmayan rol əlavə olunur (aşağıda).
- **Boş xanalar:** məhsul "ədəd" vahidini, "mal" növünü və şirkətin susmaya görə ƏDV dərəcəsini alır. ƏDV ödəyicisi olmayan şirkətdə susmaya görə dərəcə "ƏDV-yə cəlb olunmayan"dır. Qeydiyyatda ƏDV ödəyicisi olduğunu bildirən Azərbaycan şirkətində bu dərəcə 18 %-dir. **Digər yeni şirkətdə susmaya görə ƏDV dərəcəsi yoxdur**: əvvəlcə onu **Tənzimləmələr > Şirkət** bölməsinin **Vergi** tabında seçin və ya sütunu doldurun; əks halda sətir `catalog.vat_rate_no_default` ilə rədd edilir. Müştəri və təchizatçı şirkətin ölkəsini alır; VÖEN varsa hüquqi şəxs, yoxdursa fiziki şəxs olur.
- **Məhsul qrupları:** `group` sütunu (etiketi də olar, məsələn "Qrup") qrupun adını və ya adlarının arasında `" / "` yazılmaqla yuxarıdan bütün yolunu saxlayır; boşluqsuz `1/2` bir ad kimi qalır. Adlar böyük-kiçik hərfə baxılmadan tutuşdurulur. `newGroups` şirkətdə olmayan qrupların yollarını sadalayır: yoxlama onları yalnız göstərir, yükləmə yaradır və hər yeni məhsulu öz qrupuna qoyur. Şirkətdə artıq olan məhsul yerində qalır və onun yolu heç nə yaratmır. Sətir bu hallarda rədd edilir: eyni yerdə iki qrup onun adlarından birini daşıyır (`catalog.group_ambiguous`), yolda 5-dən çox ad var (`catalog.group_too_deep`), ad boşdur və ya 200 simvoldan uzundur (`catalog.group_name_invalid`). Yoxlama ilə saxlama arasında ağac elə dəyişibsə ki, yol artıq bir qrupu göstərmir, həmin sətir `failed` olur, qalanları saxlanılır. Yarımçıq dayanan yükləmə yeni qrupları boş saxlaya bilər; faylı təkrar yükləyəndə onlardan istifadə olunur.
- **Seriya üzrə uçot:** məhsul faylının `kept_by_series` sütunu (etiketi də işləyir) bəli və ya xeyr qəbul edir (`bəli`/`xeyr`, `yes`/`no`, `так`/`ні`, `tak`/`nie`, `ja`/`nein`, `да`/`нет`, `true`/`false`, `1`/`0`) və yeni məhsulu işarələyir. Bu sahə yalnız faylda var; qeyd API-si onu qəbul etmir, kart isə `PUT /api/catalog/products/{id}/characteristic-tracking` ilə işarələnir. Xidmət olan sətir (`catalog.kind_tracks_characteristic`) və şirkət açarı söndürülü olanda sətir (`inventory.characteristics_off`) rədd edilir. Şirkətdə olan məhsulun qeydi dəyişmir; başqa cavab yazılan sətir `warnings[]` içində `catalog.series_mark_unchanged` xəbərdarlığını alır və adi qaydada yüklənir.
- **Hər iki rolda bir tərəf:** müştəri faylındakı VÖEN təchizatçıya məxsusdursa (və ya əksinə), nəticə `role` olur: `existing` həmin kartdır, `existingName` onun adıdır. Yükləmə ona çatışmayan rolu verir və başqa heç nəyi dəyişmir (`roleAdded`). Kart bu VÖEN-i yalnız yoxlamadan sonra alıbsa, sətir `parties.exists_as_supplier` və ya `parties.exists_as_customer` ilə `failed` olur; faylı yenidən yükləyin. Mağazanın pərakəndə alıcısı `parties.retail_buyer_protected` ilə rədd edilir.

**Xəta kodları:** `400` `metadata.import_choice_invalid` (`columns`, `word`, `headerRow` və ya `keepTotals`), `metadata.limit_exceeded` (2 MB-dan böyük), `metadata.import_limit_exceeded` (`limit` və `max` ilə), `metadata.import_header_invalid` (`columns` ilə), `metadata.import_file_empty`, `metadata.import_file_unreadable`, `metadata.import_not_utf8`, `metadata.import_active_content` (makros və ya başqa fayllara keçid); `409` `metadata.import_running` (bu siyahı hazırda yüklənir), `metadata.import_busy` (server başqa fayl oxuyur); `415` `metadata.import_type_unsupported`; `422` `metadata.import_rows_invalid`; `500` `metadata.import_stopped` (çatdığı `row` ilə; eyni faylı yenidən yükləyin).

Kod: `RecordImportEndpoints.cs`, `RecordImportService.cs`, `ImportFileReader.cs`. Testlər: `Metadata/RecordImportTests.cs`, `Import/ImportFileReaderTests.cs`, `Import/ImportFieldsTests.cs`.

---

## AI konfiqurasiya təklifləri (`/api/ai`)

**Operator provayder konfiqurasiya edənə qədər funksiya söndürülüdür** ([AI konfiqurasiya köməkçisi](../../ai-configurator.md), ingiliscə); o vaxta qədər təklif sorğusu `409 ai.not_configured` qaytarır. Ekranı: **Tənzimləmələr > Studio** bölməsində **AI-dan soruş**. Kod: `AiEndpoints.cs` (PR #317, PR #326, PR #328).

| Endpoint | İcazə | Nəticə |
|---|---|---|
| `GET /api/ai/status` | `metadata.definitions.manage` | `200` `{configured, provider, model, limits}`. Açar heç vaxt qaytarılmır. Provayder qurulana qədər `configured` `false`-dur |
| `POST /api/ai/configuration/proposals` | `metadata.definitions.manage` | Provayder qurulubsa `200` `{baseVersion, patch, rationale, warnings}`. Heç nə tətbiq edilmir |

İlkin rollardan bu icazə yalnız Administratordadır.

- **Gövdə** (ən çox 16 kB): `entity`, `instruction` (1–2000 simvol), `baseVersion` (oxuduğunuz overlay versiyası), `language` (opsional; dil teqi olmayan dəyər `en` sayılır).
- **Limitlər:** istifadəçi üzrə eyni anda bir sorğu, saatda 10; şirkət üzrə sutkada 60, bütün şirkətlər üçün birlikdə sutkada 500 (susmaya görə; sürüşən pəncərə). Qəbul edilmiş sorğu sonra uğursuz olsa da sayılır, `ai.not_configured` daxil olmaqla. Limit aşılanda `429 ai.rate_limited` və saniyə ilə `Retry-After`. Operatorlar üçün: [self-hosting](../../self-hosting.md#ai-assistant-limits).
- **Xətalar:** `400 ai.request_invalid`; `413 ai.request_too_large`; `422` təlimat və ya təklif rədd edildi; `404 metadata.entity_not_found`; `409 metadata.overlay_stale` (entity oxuduqdan sonra dəyişib) və ya `ai.not_configured`; `429 ai.rate_limited`; `502` provayder cavab vermədi.

**Necə yoxlamalı:** Administrator kimi daxil olun, veb tətbiqdə brauzerin konsolunu açın və `await (await fetch('/api/ai/status')).json()` işlədin. Provayder olmadan gözlənilən: `configured: false` və limitlər.

---

## 9. Audit (`/api/audit`)

Mənbə: `src/Modules/Audit/ErpCore.Modules.Audit/Endpoints/AuditEndpoints.cs`, `scripts/audit-maintenance.sh`.

### Endpoint-lər

| Metod + yol | İcazə | Sorğu gövdəsi | Uğurlu cavab | Nəticə |
|---|---|---|---|---|
| `GET /api/audit/entries` | `audit.entries.read` | — (`entityType`, `entityId`, `userId`, `action`, `from`, `to`, `cursor`, `take` query) | `200` `{ items, nextCursor }` | Dəyişiklik jurnalı, ən yeni əvvəl (`occurredAt`, sonra `id`), səhifə-səhifə (take 1–100, default 50) |
| `GET /api/audit/entries/export` | `audit.entries.read` | — (eyni filtrlər, `format` = `csv` (default) və ya `xlsx`, `csv=excel-eu`) | `200` fayl | Filtrlənmiş bütün aralıq fayl kimi, ən yeni əvvəl; öz audit sətrini yazır (varlıq tipi `audit.entries`, əməliyyat `export`) |

**Rollar:** `audit.entries.read` — Administrator, Mühasib.

### Cavab

Hər sətir: `id`, `entityType`, `entityId`, `action`, `changes`, `userId`, `occurredAt`, `correlationId`. Audit trail varlıq sahələrindəki şəxsi məlumatları boşaldır (`[personal]`) və sirləri ulduzlayır; qiymət siyahısındakı qiymət `inventory.cost.read` olmadan `***` kimi görünür; **təhlükəsizlik hadisələri** isə (sessiya, dəvət və şirkət dəyişiklikləri — GH #115) müştəri ünvanını (`ip`) və brauzer sətrini (`userAgent`, 256 simvolla məhdudlaşdırılır) `changes` daxilində silinənə qədər xam şəkildə saxlayır.

**Filtrlər:** `entityType`, `entityId` və `action` (`Created`, `Updated`, `Deleted` və ya `export` kimi başqa saxlanmış əməliyyat) dəqiq uyğunluqla müqayisə olunur; `userId` GUID-dir; `from` (daxil) və `to` (daxil deyil) ISO 8601 tarix və ya vaxtdır, ofset olmadıqda UTC kimi oxunur, `from` `to`-dan əvvəl olmalıdır. Yanlış filtr `400` və `audit.filter_invalid` kodu qaytarır.

**Səhifələmə:** növbəti, daha köhnə səhifə üçün əvvəlki səhifənin `nextCursor` dəyərini `cursor` kimi göndərin; son səhifədə `nextCursor` `null` olur. Kursor qeyri-şəffafdır; korlanmış kursor `400` və `audit.cursor_invalid` kodu qaytarır. Sıralama bərabər `occurredAt` hallarında `id` ilə ayırdığı üçün heç bir sətir buraxılmır və təkrarlanmır.

**`changes`:** həmişə `{ "field": string, "old": string | null, "new": string | null }` massividir. `Created` sətrində `old` null olur, `Deleted` sətri son dəyərləri `old`-da saxlayır, `new` isə null olur. Başqa formada saxlanmış köhnə sətirlər belə oxunur: obyekt hər xassə üçün bir dəyişikliyə çevrilir (dəyər `new`-da), digər dəyərlər isə `details` sahəli bir dəyişikliyə çevrilir.

**`correlationId`:** sətri yazan sorğunun trace id-si (W3C `traceparent`); sətri sorğunun loqları ilə uyğunlaşdırmaq olar.

**Fayla yükləmə:** sütunlar Occurred at, Entity type, Entity id, Action, User id, Changes, Correlation id, Id. Changes sütunu `changes` massivinin JSON-udur, Azərbaycan hərfləri olduğu kimi saxlanılır. Excel xanası ən çox 32 767 simvol tutur, ona görə XLSX daha uzun Changes dəyərini kəsir və sonuna `… [cut: N characters; the CSV export has them all]` əlavə edir; CSV bütün dəyəri saxlayır. 100 000 və daha çox sətir `413` və `reporting.export_too_large` kodu qaytarır (filtrləri daraldın); naməlum format `400` və `reporting.format_invalid` kodu qaytarır.

### Şəxsi məlumatların silinməsi və şəbəkə məlumatlarının saxlanması (GDPR) — HTTP endpoint deyil

Audit-də silmə/purge üçün HTTP endpoint **yoxdur**. Silmə yalnız `scripts/audit-maintenance.sh` vasitəsilə (`erase`, `erase-user`, `purge`, `erase-network`, `hold`, `release`), migrasiya rolu ilə, NOLOGIN `erpcore_audit_maintainer` rolunun dörd `SECURITY DEFINER` funksiyası (`audit.erase_subject`, `audit.erase_global_subject`, `audit.purge_before`, `audit.erase_network_before`) ilə aparılır. `erase-network` təhlükəsizlik hadisələrindəki köhnə `ip`/`userAgent` dəyərlərini `[erased]` edir (`AUDIT_NETWORK_RETENTION_DAYS`, standart 90 gün — `Audit:NetworkDataRetentionDays`). `erpcore_app` bu funksiyaları çağıra bilməz.

### Testlər

`AuditTests`, `AuditListTests`, `AuditCaptureTests`, `AuditAtomicityTests`, `AuditMaintenanceTests`, `AuditNetworkRetentionTests`, `AuditNetworkTests`.

---

## 10. MCP (`/mcp`)

Mənbə: `src/Modules/Integration/ErpCore.Modules.Integration/IntegrationModule.cs`, `Mcp/TenantTools.cs`, `Mcp/McpToolPermissions.cs`.

### Endpoint

| Metod + yol | Autentifikasiya | Nəticə |
|---|---|---|
| `POST /mcp` | **Bearer access token** (OpenIddict validation scheme; sessiya cookie-si deyil) | MCP serveri; alətlər yalnız tokenin şirkətinin məlumatlarını görür |

MCP endpoint-i bearer tokenlə autentifikasiya edir, icazəni yox — hər alət əlavə olaraq öz icazəsini tələb edir (endpoint policy-nin istifadə etdiyi resolverlə yoxlanılır). Alətin tenant parametri yoxdur; RLS və tenant middleware izolyasiyanı təmin edir.

### Alətlər

| Alət | Tələb olunan icazə | Nəticə |
|---|---|---|
| `list_roles` | `identity.roles.read` | Cari şirkətin rolları, hər birinin verdiyi icazələrlə |

Yeni alət `McpToolPermissions` xəritəsində qeydiyyatsız ship oluna bilməz (`McpGate` qeydiyyatsız aləti rədd edir).

### Testlər

`McpToolPermissionTests`, `McpToolRegistryTests`.

---

## Əlaqəli səhifələr

- [not-yet-on-screen.md](not-yet-on-screen.md) — ekranı olmayan funksiyaların siyahısı
- [status.md](../../status.md) — funksiyaların hazırkı vəziyyəti
- [reports.md](reports.md) — hesabatlar ekranı (cədvəllər və CSV/XLSX yükləmə; qaimə PDF-i Satış ekranındadır)
- [invitations.md](invitations.md) — dəvət qəbulu (ekranı var)
- [products.md](products.md), [partners.md](partners.md) — metadata record ekranları
