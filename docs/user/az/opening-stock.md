# İlkin qalıqlar

> Bu səhifədəki ekran mətnləri işləyən ekrandan yox, koddan və onun testlərindən oxunub.

## Məqsəd

Şirkət ErpCore-dan istifadəyə başlamazdan əvvəl anbarda olan malları daxil etmək: hər anbar üzrə miqdar və vahidin maya dəyəri, seçdiyiniz tarixə.

Belə mallar üçün mədaxil yox, bu sənəd istifadə olunur. Mədaxil onların dəyərini təchizatçıya borc kimi yazır. İlkin qalıq sənədi borc yaratmır.

## Əvvəlcə bunu edin: mədaxildən və inventarizasiyadan əvvəl

İlkin qalığı anbarın ilk mədaxilindən, məxaricindən, yerdəyişməsindən və ya inventarizasiyasından **əvvəl** daxil edin. Məhsulun həmin anbarda hər hansı anbar hərəkəti varsa, server ilkin qalığı rədd edir və belə məhsulların hamısının adını göstərir (`inventory.opening_stock_moved`, `StockPostingService`, `OpeningStockTests` testləri). Orada hələ hərəkəti olmayan məhsulu sonra da daxil etmək olar.

## İlkin şərtlər

- `inventory.opening` icazəsi. İlkin rollardan yalnız Administratorda var. Sənədləri oxumaq üçün `inventory.read` lazımdır.
- Azərbaycanda və ya Ukraynada olan şirkət.
- Aktiv anbar və mal növlü məhsullar. Xidmətin qalığı olmur.
- Hesablar planı yazılışı qəbul edə bilməlidir ([Sənəd rədd ediləndə](#sənəd-rədd-ediləndə) bölməsinə baxın).

> Mühasib müxabir hesabı təsdiqləməyənə qədər şirkətin real məlumatını daxil etməyin. [Mühasibat uçotunda](#mühasibat-uçotunda) bölməsinə baxın.

## İlkin qalığı ekranda daxil etmək

Aşağıdakı adlar və mətnlər ekranın kodundan və Azərbaycan mətnlərindən oxunub.

1. **Anbar > Sənədlər > İlkin qalıqlar** açın. Bənd yalnız `inventory.opening` və `inventory.read` icazəsi olan üzvə görünür; olmasa səhifə "İlkin qalıqları yalnız administrator daxil edə bilər." yazır. Siyahı boşdursa: "Hələ ilkin qalıq daxil edilməyib."
2. **+ Yarat** basın.
3. **Tarix** seçin: miqdarların aid olduğu gün. Ekran ayın 1-ni təklif edir. Tarix bu gündən sonra və 2000-ci ildən əvvəl ola bilməz. Nömrə təsdiqləmə zamanı verilir.
4. **Anbar** seçin. Hər sənəd bir anbar üçündür.
5. Hər sətirdə **Məhsul** seçin, **Miqdar** və **Vahidin maya dəyəri (ƏDV-siz)** daxil edin (şirkətin əsas valyutasında). Hər ikisi sıfırdan böyük olmalı, ən çox 4 onluq rəqəm ola bilər. Hər məhsul bir dəfə yazılır. Sənəddə ən çox 500 sətir olur. Forma hər sətrin **Ümumi maya dəyərini** və aşağıda sənədin **Ümumi maya dəyərini** göstərir; onu köhnə uçotunuzla tutuşdurun.
6. **Təsdiqlə və bağla** (əsas düymə) və ya **Təsdiqlə** basın. Pəncərə sual verir: "Sənəd anbar və mühasibat uçotunda dərhal əks etdiriləcək. Onu dəyişmək olmur. Səhv olarsa, məhsullar sonradan hərəkət etməyibsə, sənədi ləğv edib yenidən daxil etmək olar." **Bəli** seçin. **Təsdiqlə və bağla** sonra siyahıya qayıdır.
7. Təsdiqlənmiş sənəd dəyişdirilmir ("Təsdiqlənmiş sənəd dəyişdirilə bilməz. Səhv varsa, məhsullar sonradan hərəkət etməyibsə, sənədi ləğv edib yenidən daxil edin."). **Hərəkətlər** onun anbar hərəkətlərini açır.

Saxlanılan qaralama yoxdur: server saxlamır (`StockPostingForm.tsx` kod şərhi). Sətir yanlışdırsa, forma onu sadalayır; məhsulun həmin anbarda artıq hərəkəti varsa, ekran "Sənəd təsdiqlənmədi, heç nə yazılmadı. Bu məhsulların bu anbarda artıq hərəkəti var:" yazır, hər sətri göstərir və "İlkin qalıq yalnız hərəkəti olmayan məhsula daxil edilir. Bu sətirləri silin." deyir, **Anbar hərəkətlərinə baxın** keçidi ilə.

Yeni **Mədaxil** formasında əvvəldən anbarda olan mallar üçün bura işarə edən göstəriş var: "Əvvəldən anbarda olan mallar üçün İlkin qalıqlar sənədindən istifadə edin. Mədaxil həmin mallara görə təchizatçıya borc yazır." `inventory.opening` icazəsi olmayanlar eyni göstərişi keçidsiz görür.

Mənbə: `navigation.ts`, `StockPostingForm.tsx`, `OpeningDocument.tsx`, `StockDocuments.tsx`, `locales/az.json` (`openingStock.*`); testlər `openingStock.test.tsx`. Azərbaycan mətnini ana dilində oxuyan yoxlamayıb.

## Fayldan yükləmək

Məhsul çoxdursa, sənədləri əl ilə yazmaq əvəzinə faylı yükləyin. `inventory.opening` icazəsi lazımdır. Anbarlar və məhsullar əvvəlcədən yaradılmış olmalıdır.

1. **Anbar > Sənədlər > İlkin qalıqlar** açın və **Fayldan yüklə** basın.
2. **Şablonu endir** basın. Bu, **Anbar**, **Kod**, **Miqdar**, **Maya dəyəri (ƏDV-siz)** və **Ad** sütunları olan Excel faylıdır; ayrıca vərəq onları izah edir. Bir sətir bir anbardakı bir məhsuldur. **Anbar** və **Kod** artıq olan anbarın və məhsulun kodudur. **Ad** yalnız sizin oxumağınız üçündür.
3. Doldurun. `.xlsx` və ya UTF-8 `.csv` faylı qəbul edilir. Bir faylda ən çox 2000 sətir və 2 MB ola bilər. Daha çoxdursa, ondan sonra növbəti faylı yükləyin.
4. **Tarix** seçin: qalıqların aid olduğu gün, bütün fayl üçün eynidir. Ekran ayın 1-ni təklif edir.
5. **Fayl seç** basın. Fayl dərhal yoxlanılır və **heç nə yazılmır**.
6. Yoxlamanın nəticəsini oxuyun:
   - Xülasə sətirləri sayır: yüklənəcək, artıq yüklənib, qalıq yoxdur və səhvi olan. 4-dən çox onluq rəqəmi olan ədədlər yuvarlaqlaşdırılır, belə sətirlər də sayılır.
   - **Anbarlar üzrə: köhnə uçotunuzla tutuşdurun** hər anbar üçün sətirlərin sayını və ümumi maya dəyərini göstərir. Onları köhnə uçotunuzla tutuşdurun.
   - **Faylın sətirləri** hər sətirlə nə olacağını, səhv varsa səbəbini göstərir. **Yalnız səhvi olan sətirləri göstər** qalanlarını gizlədir.
7. **Yüklə** basın və təsdiq edin. Hər anbar üçün bir sənəd yaradılır: ya hamısı, ya heç biri. Fayldan yaradılan sənəddə 2000-ə qədər sətir ola bilər.
8. Ekran yaradılan sənədləri nömrələri ilə göstərir. **Növbəti faylı yüklə** yenidən başlayır.

Sətirlərlə necə davranılır:

- Miqdarı boş və ya 0 olan sətir ötürülür. Lakin həmin anbarda həmin məhsul artıq ilkin qalıq sənədində yazılıbsa, sətir fərqli sətir kimi rədd edilir (aşağıda).
- Eyni miqdar və maya dəyəri ilə artıq yüklənmiş sətir ötürülür, ona görə eyni faylı yenidən yükləmək olar.
- İlkin qalıq sənədindəkindən fərqli olan sətir rədd edilir və sənədin nömrəsi göstərilir. Həmin sənədi ləğv edib faylı yenidən yükləyin. Sənədin bir məhsulu artıq hərəkət etdiyi üçün onu ləğv etmək olmursa, miqdarı sayım ilə düzəldin; maya dəyəri səhvdirsə, mühasibə müraciət edin.
- Bir sətirdə səhv olduqca heç nə yüklənmir. Faylı düzəldin və yenidən seçin.
- `inventory.cost.read` icazəsi olmadan maya dəyəri göstərilmir.

İlk satışdan əvvəl yekunları yoxlayın. Bir səhv sətir bütün sənədi ləğv etmək deməkdir, məhsullarından biri hərəkət edəndən sonra isə sənədi ləğv etmək olmur ([Səhv sənədi ləğv etmək](#səhv-sənədi-ləğv-etmək)).

Server aydın cavab verməzsə, ekran faylın yüklənib-yüklənmədiyini bilmədiyini yazır. Faylı və tarixi dəyişmədən **Yüklə** düyməsini yenidən basın: yazılanlar ikinci dəfə əlavə edilmir.

Mənbə: `OpeningFile.tsx`, `OpeningFileTables.tsx`, `locales/az.json` (`openingFile.*`), `OpeningFileCheck.cs`, `OpeningFileReader.cs`, `OpeningStockTemplate.cs`; testlər `openingFile.test.tsx`. Azərbaycan mətnini ana dilində oxuyan yoxlamayıb.

## API ilə

Bu bugün işləyir (1-ci və 2-ci hissə birləşdirildikdən sonra). `inventory.opening` icazəsi lazımdır.

1. `POST /api/inventory/opening-stock` çağırın, gövdə belədir:

   ```json
   { "warehouseId": "<id>", "asOf": "2026-01-01",
     "lines": [ { "productId": "<id>", "quantity": "100", "unitCost": "3.5" } ],
     "sourceKey": "istəyə bağlı mətn" }
   ```

   `asOf` məcburidir. Miqdar və vahidin maya dəyəri rəqəm yox, onluq sətirdir.
2. Cavab təsdiqlənmiş sənəddir (`201`).
3. `Idempotency-Key` başlığını göndərə bilərsiniz: eyni açarla təkrar sorğu ilk cavabı qaytarır.
4. Sənədi oxumaq üçün: `GET /api/inventory/documents/{id}`. `GET /api/inventory/documents?kind=opening` onların siyahısını verir.

Mənbə: `InventoryEndpoints.cs` (`/opening-stock`), `InventoryWire.cs` (`OpeningStockBody`). Ətraflı və xəta kodları: [api-appendix.md](api-appendix.md).

## Təsdiqləmə nə edir

- Sənədə `IQ/2026/0001` kimi nömrə verilir.
- Sənəd və anbar hərəkətləri sizin seçdiyiniz tarixi daşıyır.
- Nömrədəki il təsdiqləmə ilidir. Nümunə: 31 dekabr 2026 tarixinə olan qalıq 5 yanvar 2027-də təsdiqlənsə, nömrə `IQ/2027/0001`, tarix 31 dekabr 2026 olur.
- Həmin anbarda məhsulun qalığı və orta maya dəyəri mədaxildə olduğu kimi dəyişir.
- Sənədi dəyişmək və silmək olmur.

## Mühasibat uçotunda

Hər sətir üçün arxa planda seçdiyiniz tarixlə bir yazılış yaranır:

| Ölkə | Debet | Kredit |
|---|---|---|
| Azərbaycan | 205 Mallar | 000 İlkin qalıqlar (köməkçi) |
| Ukrayna | 281 | 000 İlkin qalıqlar (köməkçi) |

- Cədvəl standart hesablar planını göstərir. Şirkətiniz mallar və ya ilkin qalıqlar üçün başqa hesab seçibsə, həmin hesab işlənir.
- Şirkətdə artıq hesablar planı varsa, 000 hesabı ilk ilkin qalıq sənədi ilə əlavə olunur.
- Təchizatçıya borc və ƏDV yazılmır.
- Bu yazılışı jurnalda əl ilə ləğv etmək olmur: dəyər silinər, miqdar isə qalar. Əvəzinə [Səhv sənədi ləğv etmək](#səhv-sənədi-ləğv-etmək) bölməsindən istifadə edin. Yazılışın jurnaldakı mətni «Malların ilkin qalığı»dır; ləğv yazılışında «Malların ilkin qalığının ləğvi» yazılır (`PostingTexts.cs`).
- 000 hesabı rəsmi hesablar planında yoxdur. Mühasibin cavabı gözlənilir.

## Sənəd rədd ediləndə

Heç nə yazılmır və nömrə sərf olunmur. API göstərilən kodlarla cavab verir. Ekranda forma əvvəlcə düzəldiləcəkləri sətir-sətir sadalayır ("Sənədi təsdiqləmək üçün düzəldin:") və sahəni qeyd edir. Aşağıdakı mətnlər ekranın Azərbaycan dil faylındandır.

| Səbəb | Nə etməli |
|---|---|
| Məhsulun bu anbarda artıq hərəkəti var. Belə məhsulların hamısının adı göstərilir (`409 inventory.opening_stock_moved`). | Həmin sətirləri silin. Hərəkəti olan malın qalığını bu sənədlə daxil etmək olmur. |
| Tarix yoxdur, bu gündən sonradır və ya 1 yanvar 2000-dən əvvəldir (`400`, `asOf` sahəsi) | Tarixi düzəldin. |
| Tarix şirkətin dövrü bağladığı günə qədərdir və ya həmin gündür (`400 identity.period_closed`, bax: [Tənzimləmələr](settings.md#şirkət)) | Daha sonrakı tarix verin və ya dövrü bağlayan administratora müraciət edin. |
| Miqdar və ya vahidin maya dəyəri sıfır və ya mənfidir, yaxud 4-dən çox onluq rəqəmi var | Sətri düzəldin. |
| Eyni məhsul iki sətirdədir | Bir sətir saxlayın. |
| Şirkət Azərbaycanda və ya Ukraynada deyil (`400 inventory.opening_country_unsupported`) | İlkin qalıq sənədi əlçatan deyil. |
| Hesablar planı yazılışı qəbul edə bilmir: 000 kodu başqa hesab üçün işlənib, yazılış üçün lazım olan hesab aktiv deyil və ya mallar üçün hesab təyin edilməyib (`409 inventory.opening_chart_unready`) | Mühasibə müraciət edin. Ekranda: "Bu şirkətdə ilkin qalıq daxil etmək hələ mümkün deyil." |

Həmin anbarda hələ hərəkəti olmayan məhsullar üçün sonradan ikinci sənəd daxil edə bilərsiniz.

## Səhv sənədi ləğv etmək

Düymə təsdiqlənmiş sənəddədir (ekranda). O, API ilə də işləyir. `inventory.opening` icazəsi lazımdır.

1. Ekranda: **Anbar > Sənədlər > İlkin qalıqlar**, təsdiqlənmiş sənədi açın və **Sənədi ləğv et** basın.
2. Pəncərə **Sənəd ləğv edilsin?** soruşur və sənədi, tarixi, anbarı, sətirlərin sayını və məbləği göstərir. Mətn: "Anbar qalıqları və mühasibat uçotu sənədin təsdiqlənməsindən əvvəlki vəziyyətə qaytarılacaq: əks hərəkətlər yazılır, sənəd və nömrəsi silinmir. Sənədin məhsullarından biri sonradan hərəkət edibsə, ləğv mümkün olmur." Sonra **Sənədi ləğv et** basın.
3. Əvəzinə API ilə: gövdəsiz `POST /api/inventory/opening-stock/{id}/cancel`.

Ləğv edilmiş sənəddə ekran qeyd göstərir: "Sənəd … tarixində ləğv edilib. Anbar qalıqları və mühasibat uçotu əks hərəkətlərlə qaytarılıb, sənəd və nömrəsi qalır. Səhvi düzəltmək üçün yeni İlkin qalıqlar sənədi daxil edin." Düymə "Sənəd artıq ləğv edilib." səbəbi ilə söndürülür. Məhsul sonradan hərəkət edibsə, heç nə yazılmır və ekran hər belə məhsul sətrini göstərir. Server aydın cavab verməzsə, ekran sənədin ləğv edilib-edilmədiyini bilmədiyini yazır; **Sənədi ləğv et** düyməsini yenidən basın (sənəd iki dəfə ləğv olunmur).

- Anbar qalıqları eyni miqdar və maya dəyəri ilə əks hərəkətlərlə, sənədin tarixi ilə qaytarılır. Jurnal yazılışı ilkin qalığın yazdığı yazılışın güzgüsüdür, hesablar sonradan dəyişsə belə eynidir. Sənəd və nömrəsi qalır, kimin və nə vaxt ləğv etdiyi göstərilir.
- İlkin qalıq hələ jurnala yazılmayıbsa, ləğv jurnala yazılmayan əməliyyatlar siyahısında gözləyir (`ledger.original_entry_missing`) və yenidən cəhd edilə bilər.
- Sənəd artıq ləğv edilibsə (`inventory.cancel_already_cancelled`), ilkin qalıq sənədi deyilsə (`inventory.cancel_not_opening`), bağlı dövrə tarixlənibsə (`400 identity.period_closed`) və ya sənəddəki **hər hansı** məhsulun həmin anbarda başqa hərəkəti varsa (`inventory.opening_cancel_moved`, belə məhsulların hamısı göstərilir), ləğv rədd edilir (`409`). Ləğv edilmiş ilkin qalıq sənədlərinin hərəkətləri sayılmır. Ona görə ilk satışdan əvvəl məbləğləri yoxlayın.
- Ləğvdən sonra eyni məhsulları yenidən daxil etmək olar.
- Bu məhsullardan biri hərəkət etdikdən sonra bu sənədlə düzəliş etmək olmur.

## Məlum məhdudiyyətlər

- Bir sənəd bir anbar üçündür. Ekranda yazılan sənəddə ən çox 500, fayldan yaradılan sənəddə ən çox 2000 sətir olur.
- Bir faylda ən çox 2000 sətir və 2 MB ola bilər.
- Köhnə qalığı artıq mədaxil kimi daxil etmisinizsə, bu sənəd təchizatçıya borcu silmir. Həmin məhsul üçün sənəd rədd ediləcək, çünki məhsulun hərəkəti var. Mədaxili hələlik ləğv etmək olmur.
- Müştəri borcları, təchizatçılara borclar, kassa və bank qalıqları burada daxil edilmir.

## Əlaqəli səhifələr

- [stock-documents.md](stock-documents.md), [first-day.md](first-day.md), [posting-reference.md](posting-reference.md), [api-appendix.md](api-appendix.md)
