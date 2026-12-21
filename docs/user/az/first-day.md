# İlk gün: şirkət ayarlarından dövriyyə-qalıq cədvəlinə qədər

Əsas iş axını, ardıcıllıqla, hamısı ekranda. Ekran adları azərbaycanca interfeysdəki kimidir ([dil seçimi](navigation.md)). Səhifə koddan yazılıb; hələ heç kim brauzerdə addım-addım yoxlamayıb. Bu addımların şəkli hələ yoxdur.

**Kim edə bilər:** şirkəti yaradan şəxs (**Admin** rolu) bütün addımları edə bilər. Əvvəlcə [qeydiyyat və giriş](getting-started.md).

## 1. Şirkət məlumatları və ƏDV

1. **Tənzimləmələr > Şirkət** açın. **Ad**, **VÖEN**, **Ünvan** və **Şəhər** sahələrini doldurub **Yadda saxla** basın. Bunlar sənədlərdə çap olunan satıcı məlumatlarıdır. Loqo məcburi deyil.
2. Həmin səhifədə **Vergi** tabını açın. Şirkətin təklif etdiyi ƏDV dərəcələrini işarələyin, susmaya görə dərəcəni seçin və **Yadda saxla** basın.

Ətraflı: [settings](settings.md).

## 2. Hesablar planı

1. **Tənzimləmələr > Hesablar planı** açın.
2. Yeni şirkətdə siyahı **boşdur**. Şirkətin ölkəsinə uyğun standart plan ilk postlama ilə yüklənir (bu səhifədə ilk postlama 4-cü bölmədəki mədaxildir).

**İlk postlamadan əvvəl hesab əlavə etməyin.** Şirkətdə hər hansı hesab varsa, standart plan yüklənmir. Bu halda postlamaların istifadə etdiyi hesablar təyin olunmamış qalır və jurnal yazılışları yaranmır. Onları təyin etmək **yalnız API ilədir** (`PUT /api/ledger/roles/{role}`), çatışmayan hesabları isə əvvəlcə əllə əlavə etmək lazımdır. Bu, məlum xətadır: GH #65.

Ətraflı: [chart-of-accounts](chart-of-accounts.md).

## 3. Məhsullar və partnyorlar

1. **Satış > Məhsullar** açın, **Yarat** basın, **Kod**, **Ad**, **Növ** (Mal), **Vahid** və **ƏDV dərəcəsi** sahələrini doldurub **Yadda saxla** basın.
2. **Satış > Müştərilər** açın, **Yarat** basın, **Ad**, **Növ**, **VÖEN** (10 rəqəm) və **Ölkə** sahələrini doldurub **Yadda saxla** basın.
3. Təchizatçıdan alırsınızsa, onu **Alış > Təchizatçılar** altında əlavə edin. 4-cü addımdakı mədaxil təchizatçı soruşmur.

Ətraflı: [products](products.md), [partners](partners.md).

## 4. Anbar və mədaxil

1. **Anbar > Anbarlar** açın, **Yarat** basın, **Kod** və **Ad** daxil edib yadda saxlayın.
2. **Anbar > Mədaxil** açın. **Anbar** seçin.
3. Sətirdə **Məhsul** seçin, **Miqdar** və **Vahidin maya dəyəri (ƏDV-siz)** daxil edin.
4. **Keçir** basın və təsdiq edin. Qaralama yoxdur; keçirilmiş mədaxili dəyişmək və ya ləğv etmək olmur.
5. **Anbar > Anbar hərəkətləri** və ya **Hesabatlar > Anbar qalıqları** (**Yarat** basın) ilə yoxlayın.

Ətraflı: [stocktaking](stocktaking.md).

## 5. Satış qaiməsi

1. **Satış > Satış sənədləri** açın və **Yarat** basın.
2. **Müştəri** və **Anbar** seçin.
3. **Mallar** tabında **Məhsul** seçin, **Miqdar** və **Qiymət** daxil edin (ƏDV-siz: ƏDV üstünə əlavə olunur).
4. **Yadda saxla** basın. Qaimə qaralamadır.

Ətraflı: [sales-documents](sales-documents.md).

## 6. Qaiməni keçirmək

1. **Keçir** basın. "Sənəd keçirilsin?" sualı çıxır; **Bəli** basın. Qaimə nömrə alır və artıq dəyişdirilmir. Səhv kredit qaiməsi ilə düzəldilir.
2. **Çap: Faktura** PDF-i yükləyir.
3. **Hesabatlar > Jurnala yazılmayan əməliyyatlar** açın. Siyahı boş olmalıdır. Burada qeyd varsa, sənəd keçirilib, amma jurnal yazılışı yaranmayıb. Təkrar cəhd **yalnız API ilədir**.

## 7. Ödəniş

1. Keçirilmiş qaiməni açın.
2. **Əsasında yarat** basıb **Ödəniş qəbzi** seçin.
3. Tarixi, üsulu (**Bank** və ya **Nağd**) və məbləği yoxlayıb **Yadda saxla** basın. "Ödəniş qeydə alındı." görünür.
4. Ödəniş **Satış > Ödəniş qəbzləri** siyahısında görünür. **Hesabatlar > Debitor borcları** müştərilərin qalıq borcunu göstərir.

## 8. Dövriyyə-qalıq cədvəli

1. **Hesabatlar > Dövriyyə-qalıq cədvəli** açın.
2. Gözlənilən nəticə: mədaxil, qaimə və ödənişin istifadə etdiyi hesablar və bərabər debet və kredit cəmləri. Yazılışlar postlamadan qısa müddət sonra yaranır; görünmürsə, **Yarat** basın.

Ətraflı: [reports](reports.md#dövriyyə-qalıq-cədvəli).

## Əlaqəli səhifələr

- [not-yet-on-screen.md](not-yet-on-screen.md): hələ ekranı olmayanlar
