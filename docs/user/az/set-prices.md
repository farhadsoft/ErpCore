# Qiymətlərin təyin edilməsi

## Məqsəd

Məhsulun qiyməti harada daxil edilir və satış hansı qiyməti götürür.

## Qısa cavab

- Qiymətlər **məhsul kartında**, **Qiymətlər** blokunda, hər qiymət siyahısı üçün ayrıca daxil edilir.
- Satış qiyməti qiymət siyahısından **götürmür**. Qiyməti sifarişin və ya qaimənin hər sətrində özünüz yazırsınız.

## İlkin şərtlər

- Yadda saxlanılmış məhsul ([məhsullar](products.md)).
- Ən azı bir qiymət siyahısı (aşağıda [Qiymət siyahıları](#qiymət-siyahıları)).
- Qiyməti saxlamaq üçün `catalog.write` lazımdır (ilkin rollardan Admin, Accountant, Warehouse). Sales rolu qiymətləri görür, amma server onun dəyişikliyini rədd edir.

## Qiymət siyahıları

1. **Satış > Qiymət siyahıları** bəndini açın.
2. Siyahıda hər qiymət siyahısının **Ad** və **Valyuta** sütunları görünür. Birinin yanında **Əsas** nişanı ola bilər: **Qiymət əlavə et** əvvəlcə onu seçir.

   ![](../img/set-prices/03-price-lists.png)

Qiymət siyahısı şirkətin əsas valyutasındadır, qiymətləri ƏDV-sizdir.

### Qiymət siyahısı yaratmaq

`catalog.write` lazımdır; bu icazə olmadan ekran siyahıları yalnız göstərir.

- **Hələ siyahı yoxdursa:** **Standart qiymət siyahılarını yarat** düyməsini basın. **Satış** (əsas) və **Topdan** yaradılır. Adlar bütün dillərdə eynidir. Yalnız birincisi yaranarsa, düymə qalır və çatışmayanı yaradır.
- **Başqa siyahı:** **Yarat** (Ins) basın, adı yazın (ən çox 100 simvol), **Qiymət əlavə et** əvvəlcə onu seçməlidirsə **Əsas siyahı** nişanını qoyun, sonra **Yadda saxla** basın. Şirkətin ilk siyahısı həmişə əsas olur.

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
| Müştəri sifarişi | Sətirdə yazdığınız qiymət |
| Əl ilə daxil edilən satış qaiməsi | Sətirdə yazdığınız qiymət |
| Sifarişdən yaradılan qaimə | Sifarişin qiymətləri |
| Kredit qaiməsi | Qaimədəki qiymət, qiymət azaldılmasında isə yazdığınız yeni qiymət |

Sətirlərdəki qiymətlər ƏDV-sizdir. Endirim (%) sətirdə ayrıca daxil edilir.

## Tez-tez görünən mesajlar

| Mesaj | Nə etməli |
|---|---|
| "Qiymət siyahısı yoxdur. Əvvəlcə Qiymət siyahıları bölməsində yaradın." | [Qiymət siyahısı yaradın](#qiymət-siyahısı-yaratmaq) və ya `catalog.write` icazəsi olan şəxsə müraciət edin. |
| "Bu gün qüvvədə olan qiymət yoxdur." | Bugünkü və ya əvvəlki tarixli qiymət əlavə edin. |

## Əlaqəli səhifələr

- [products.md](products.md), [sales-documents.md](sales-documents.md), [not-yet-on-screen.md](not-yet-on-screen.md)
