# Müxabirləşmələr arayışı (mühasib üçün)

## Məqsəd

Azərbaycandakı şirkətdə hər sənədin hansı jurnal yazılışını yaratdığı: hesablar, məbləğlər, tarix və storno. Səhifə kodun bu gün nə etdiyini təsvir edir. Bu, mühasibat məsləhəti deyil.

Azərbaycan hesablar planı sadələşdirilmiş müvəqqəti variantdır və "draft – needs accountant review" (mühasib yoxlamalıdır) kimi qeyd olunub (`templates/charts-of-accounts/az.json`). Hesablara güvənməzdən əvvəl onları yoxlayın.

## İlk sənəddən əvvəl

- Plan şirkətin ilk yazılışında, şirkətin ölkəsinə görə yüklənir. **Bundan əvvəl hesab əlavə etməyin** ([hesablar planı](chart-of-accounts.md), GH #65).
- Hesab adları ingiliscə saxlanılır, ona görə ekranlarda aşağıdakı ingiliscə adlar görünür.
- Yazılış şirkətin əsas valyutasında aparılır. Başqa valyutadakı sənəd rədd edilir.
- Yazılış sənədlə eyni anda deyil, bir az sonra yaranır. Rədd edilən yazılış **Hesabatlar > Jurnala yazılmayan əməliyyatlar** siyahısında görünür. Sənəd keçirilmiş qalır. Səbəb aradan qaldırıldıqdan sonra təkrar cəhd yalnız API ilədir: `POST /api/ledger/posting-failures/{id}/retry`.

## Hesablar

| Yazılış rolu | Hesab | Ekrandakı ad | Azərbaycan planındakı ad |
|---|---|---|---|
| `receivables` | 211 | Settlements with customers | Alıcılar və sifarişçilərin qısamüddətli debitor borcları |
| `revenue_goods`, `revenue_services` | 601 | Sales revenue | Satış |
| `vat_output` | 521 | Tax liabilities | Vergi öhdəlikləri |
| `cogs` | 701 | Cost of sales | Satışın maya dəyəri |
| `inventory` | 205 | Goods | Mallar |
| `grni` (qəbul edilmiş, qaiməsi olmayan mal) | 531 | Short-term payables to suppliers and contractors | Malsatan və podratçılara qısamüddətli kreditor borcları |
| `cash` | 221 | Cash | Kassa |
| `bank` | 223 | Bank settlement accounts | Bank hesablaşma hesabları |

Şirkət rolu başqa hesaba yönəldə bilər (`PUT /api/ledger/roles/{role}`, `ledger.manage` icazəsi). Artıq yaranmış yazılışlar dəyişmir.

## Satış qaiməsi

Tarix: qaimənin **verilmə tarixi**. Təsvir: `Sales invoice {nömrə}`.

| Debet | Kredit | Məbləğ |
|---|---|---|
| 211 | | ƏDV daxil cəmi |
| | 601 | Endirimdən sonra ƏDV-siz cəmi (mal və xidmət) |
| | 521 | ƏDV. ƏDV sıfırdırsa sətir olmur |
| 701 | | Buraxılan malın maya dəyəri (keçirilmə anındakı orta maya) |
| | 205 | Eyni maya dəyəri |

Maya sətirləri yalnız maya dəyəri sıfırdan böyük olan mallar üçün yaranır. Xidmətlərdə yoxdur. Eyni hesab və tərəf üzrə sətirlər toplanır.

Nümunə (uydurma rəqəmlər): 100 AZN qiymətlə 10 vahid, üstəgəl 18% ƏDV, orta maya vahidə 60 AZN. Dt 211 1 180; Kt 601 1 000; Kt 521 180; Dt 701 600; Kt 205 600.

## Kredit qaiməsi

Tarix: kredit qaiməsinin **verilmə tarixi**. Təsvir: `Sales credit note {nömrə}`. Qaimə yazılışının tərəfləri dəyişdirilmiş formasıdır, yalnız qaytarılan (azaldılan) məbləğlər üçün.

| Debet | Kredit | Məbləğ |
|---|---|---|
| | 211 | ƏDV daxil azaldılan cəmi |
| 601 | | ƏDV-siz azaldılan cəmi |
| 521 | | Azaldılan ƏDV. Sıfırdırsa sətir olmur |
| 205 | | Qaytarılan mal, qaimədə buraxıldığı maya dəyəri ilə |
| | 701 | Eyni maya dəyəri |

Qiymət dəyişikliyi üzrə kredit qaiməsi anbarı hərəkət etdirmir, ona görə 205 və 701 sətirləri olmur.

## Ödəniş

Tarix: **ödəniş tarixi**. Təsvir: `Payment {ödənişin daxili identifikatoru}`.

| Üsul | Debet | Kredit | Məbləğ |
|---|---|---|---|
| **Nağd** | 221 | 211 | Ödənilən məbləğ |
| **Bank** | 223 | 211 | Ödənilən məbləğ |

Ödəniş bir keçirilmiş satış qaiməsinə yazılır və qalıq borcdan çox ola bilməz. Ödənişi dəyişmək və ya ləğv etmək üçün ekran və ya API yoxdur.

## Əl ilə anbar mədaxili və məxarici

Bunlar **Anbar > Mədaxil** və **Anbar > Məxaric** sənədləridir. Tarix: **keçirdiyiniz** gün, UTC tarixi ilə. Bakı vaxtı ilə 00:00–04:00 arasında bu, əvvəlki gündür. Tarixi seçmək olmur. Təsvir: `Stock receipt` və ya `Stock issue`, hər sətir üçün ayrıca yazılış.

| Sənəd | Debet | Kredit | Məbləğ |
|---|---|---|---|
| Mədaxil | 205 | 531 | Miqdar × daxil edilən ƏDV-siz vahid maya |
| Məxaric | 701 | 205 | Miqdar × orta maya |

Maya dəyəri sıfır olan hərəkət yazılış yaratmır. Mədaxildə alış ƏDV-si uçota alınmır və təchizatçı göstərilmir. Proqramda heç nə 531 hesabını sonradan bağlamır: alış qaimələri və təchizatçıya ödəniş yoxdur.

Satış qaiməsi və kredit qaiməsinin yaratdığı anbar hərəkətləri ayrıca yazılış yaratmır: onların mayası həmin sənədin yazılışındadır.

## Storno

- Yalnız API ilə: `POST /api/ledger/entries/{id}/reverse`, gövdə `{ "date": "yyyy-MM-dd" }`, `ledger.manage` icazəsi.
- **Verdiyiniz tarixlə** yeni yazılış yaranır: eyni hesablar və məbləğlər, debet və kredit yerləri dəyişmiş. Təsvir: `Reversal of entry {id}`. İlkin yazılış qalır.
- Bir yazılış bir dəfə storno edilir. İkinci cəhd rədd edilir. Storno özü ayrıca yazılışdır və onu da storno etmək olar.
- Server tarixi ilkin yazılışın tarixi ilə tutuşdurmur.
- **Yalnız jurnal dəyişir.** Qaimə və ya kredit qaiməsi keçirilmiş, ödəniş qeydə alınmış qalır, anbar hərəkət etmir, qaimə üzrə borc dəyişmir.
- Əl ilə anbar sənədinin hər sətri ayrıca yazılışdır, ona görə hər biri ayrıca storno edilir.

## Yazılış yaratmayanlar

- **İnventarizasiya.** Keçirilməsi anbar qalığını dəyişir, **yazılış yaratmır**. Bundan sonra 205 hesabı anbarın dəyərindən fərqlənir.
- **Anbarlar arası yerdəyişmə.** Yazılış yoxdur.
- **Müştəri sifarişləri** və keçirilməmiş qaralamalar.
- **Alış:** alış sənədləri, təchizatçı sifarişləri, qaytarmaları, təchizatçıya ödənişlər və alış ƏDV-si hələ hazırlanmayıb.
- **Pul vəsaitləri** menyusundakı kassa və bank sənədləri hazırlanmayıb. Müştəri ödənişi qaimədən qeyd edilir.
- **Əl ilə jurnal yazılışı** və **ilkin qalıqlar:** daxil etmək üçün ekran və ya API yoxdur.
- **Dövrün bağlanması:** hazırlanmayıb.

## Harada yoxlamaq olar

- Keçirilmiş qaimə və ya kredit qaiməsi: **Hərəkətlər** basın və **Mühasibat yazılışları** bölməsinə baxın. Ödənişlər orada göstərilmir.
- **Hesabatlar > Hesab kartı** və **Hesabatlar > Dövriyyə-qalıq cədvəli** (`ledger.read`).

## Tərtibatçılar üçün

Qaydalar: `src/Modules/Ledger/ErpCore.Modules.Ledger/Application/PostingRules.cs`. Storno: `Domain/JournalEntry.cs`, `Endpoints/LedgerEndpoints.cs`. Anbar hərəkəti növləri: `src/Modules/Inventory/ErpCore.Modules.Inventory/Infrastructure/StockPostingService.cs`.
