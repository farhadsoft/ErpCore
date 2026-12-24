# Qiymətlərin təyin edilməsi

## Məqsəd

Məhsulun qiyməti harada daxil edilir və satış hansı qiyməti götürür.

## Qısa cavab

- Qiymətlər **məhsul kartında**, **Qiymətlər** blokunda, hər qiymət siyahısı üçün ayrıca daxil edilir.
- Satış sifarişi və ya qaiməsi məhsul seçiləndə qiyməti seçilmiş siyahıdan götürür ([sifariş və qaimədə qiymət növü](sales-documents.md#sifariş-və-qaimədə-qiymət-növü)). Üstündən başqa qiymət yaza bilərsiniz.

## İlkin şərtlər

- Yadda saxlanılmış məhsul ([məhsullar](products.md)).
- Qiyməti saxlamaq üçün `catalog.prices.post` lazımdır (ilkin rollardan yalnız Administrator). Mühasib, Anbar və Satış rolları qiymətləri görür, amma server onların dəyişikliyini rədd edir. Qiymət bu gündən (UTC) əvvəl başlaya bilməz, şirkət keçmiş tarixlərə icazə verməyibsə.

## Qiymət siyahıları

1. **Satış > Qiymət siyahıları** bəndini açın.
2. Siyahıda hər qiymət siyahısının **Ad** və **Valyuta** sütunları görünür.

   ![](../img/set-prices/03-price-lists.png)

Qiymət siyahısı şirkətin əsas valyutasındadır, qiymətləri ƏDV-sizdir.

Hər şirkətin üç standart siyahısı var. Adlar ekranın dilindən asılı olaraq dəyişmir. Azərbaycandakı şirkət aşağıdakı adları alır. Başqa ölkədəki şirkət **Cost**, **Sales** və **Wholesale** adlarını alır; bu dəyişiklikdən əvvəl yaradılıbsa, mövcud adları qalır.

| Siyahı | Nə üçündür | Kim görür |
|---|---|---|
| **Maya** | Maya dəyəri | Yalnız `inventory.cost.read` icazəsi olanlar (ilkin rollardan Administrator, Mühasib, Anbar). Satış sifarişində və qaiməsində heç vaxt istifadə olunmur |
| **Satış** | Satış qiymətləri | Qiymətləri görən hər kəs |
| **Topdan** | Topdansatış qiymətləri | Qiymətləri görən hər kəs |

**Qiymət əlavə et** əvvəlcə əsas siyahını seçir. Bu, **Satış** siyahısıdır; şirkətin əvvəldən öz əsas siyahısı varsa, həmin siyahı əsas qalır.

Şirkətin bu versiyadan əvvəl **Maya** adlı əsas siyahısı varsa, o, hər kəsin gördüyü adi siyahı kimi qalır və maya dəyəri üçün ikinci **Maya** əlavə olunur. Administrator maya qiymətlərini yeni siyahıya keçirməlidir.

### Qiymət siyahısı yaratmaq

`catalog.prices.post` lazımdır (ilkin rollardan Administrator); bu icazə olmadan ekran siyahıları yalnız göstərir.

**Yarat** (Ins) basın, adı yazın (ən çox 100 simvol), **Qiymət əlavə et** əvvəlcə onu seçməlidirsə **Əsas siyahı** nişanını qoyun, sonra **Yadda saxla** basın.

Siyahının adını dəyişmək və onu silmək olmur.

## Qiymət əlavə etmək

1. **Satış > Məhsullar** bəndini açın (**Alış** və **Anbar** bölmələrində də var).
2. Məhsulu açın (iki dəfə klikləyin və ya seçib F2 basın). Yeni məhsul əvvəlcə yadda saxlanmalıdır: "Qiymət əlavə etmək üçün əvvəlcə məhsulu yadda saxlayın."
3. **Qiymətlər** blokunda **Qiymət əlavə et** (Ins) basın.

   ![](../img/set-prices/01-product-prices.png)
4. **Qiymət siyahısı** seçin.
5. **Qiymət** yazın, ƏDV-siz. Ən çox 4 onluq rəqəm ola bilər, mənfi ola bilməz.
6. **Qüvvədədir (tarixdən)** sahəsini təyin edin. Şirkətin saat qurşağı üzrə bu günün tarixi hazır yazılır.
7. **Yadda saxla** basın.

   ![](../img/set-prices/02-add-price.png)

## Kartda nə görünür

- Hər qiymət siyahısı üzrə **bu gün** qüvvədə olan bir qiymət: qiymət, valyuta və başlama tarixi.
- Gələcək tarixli qiymət saxlanılır, amma kartda yalnız həmin tarixdən görünür.
- Qiyməti dəyişmək üçün yeni tarixlə yeni qiymət əlavə edin. Bu gündən gec olmayan ən son başlama tarixli qiymət keçərlidir.
- Eyni siyahı və eyni tarix üçün yenidən saxlamaq həmin qiyməti əvəz edir.
- Qiyməti silmək düyməsi yoxdur.

## Satış hansı qiyməti götürür

| Sənəd | Qiymət haradan gəlir |
|---|---|
| Müştəri sifarişi | Məhsul seçiləndə seçilmiş qiymət siyahısından; üzərindən yazmaq olar |
| Əl ilə daxil edilən satış qaiməsi | Məhsul seçiləndə seçilmiş qiymət siyahısından; üzərindən yazmaq olar |
| Sifarişdən yaradılan qaimə | Sifarişin qiymətləri |
| Kredit qaiməsi | Qaimədəki qiymət, qiymət azaldılmasında isə yazdığınız yeni qiymət |

Sətirlərdəki qiymətlər ƏDV-sizdir. Endirim (%) sətirdə ayrıca daxil edilir.

## Tez-tez görünən mesajlar

| Mesaj | Nə etməli |
|---|---|
| "Qiymət siyahısı yoxdur. Əvvəlcə Qiymət siyahıları bölməsində yaradın." | Şirkət üçün standart siyahılar yaradıla bilməyib. Serverin növbəti işə salınması onları yaradır; ya da Admindən [siyahı yaratmağı](#qiymət-siyahısı-yaratmaq) xahiş edin. |
| "Bu gün qüvvədə olan qiymət yoxdur." | Bugünkü və ya əvvəlki tarixli qiymət əlavə edin. |

## Əlaqəli səhifələr

- [products.md](products.md), [sales-documents.md](sales-documents.md), [not-yet-on-screen.md](not-yet-on-screen.md)
