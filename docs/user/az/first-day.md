# ErpCore ilə ilk gün

Yeni mağaza sahibi üçün bir səhifə: qeydiyyatdan ilk təsdiqlənmiş qaiməyə, ödənişə və borca qədər. Hər addım 22 dekabr 2026-da cari koddan qurulmuş demo quraşdırmada brauzerdə yoxlanılıb. Şəkillər azərbaycanca interfeysdəndir. Mağaza və adlar uydurmadır. **Burada dayanırlar** qeydləri 27 dekabrda koda əsasən əlavə olunub.

**Yeni mağaza ən çox dörd yerdə ilişir.** Başlamazdan əvvəl qərar verin və hazırlayın:

1. ƏDV ödəyicisisinizmi? (3-cü addım)
2. Birinci anbar **Mağaza** kimi təklif olunur. Saxlama yeri yaradırsınızsa, **Növ** xanasında **Anbar** seçin. (4-cü addım)
3. ƏDV ödəyicisinin qiymətləri ƏDV-siz yazılır. (5-ci addım)
4. İlkin qalıq maya dəyəri olmadan yazılmır. (6-cı addım)

**Başlamazdan əvvəl:** ErpCore kompüterinizdə işləməlidir. Windows-da əvvəlcə Docker Desktop-u işə salın və [On Windows](../../self-hosting.md#on-windows) bölməsini izləyin (səhifə ingiliscədir).

**Kim edə bilər:** şirkəti yaradan şəxs. O, **Administrator** rolunu alır.

**Sonda nə olacaq:** anbarda 100 qutu çay, 29,50 AZN-lik bir qaimə, 20,00 AZN nağd ödəniş, 9,50 AZN borc.

## 1. Qeydiyyat və giriş

1. `/Account/SignUp` səhifəsini açın.
2. **Şirkətin adı**nı yazın, **Ölkə** (Azərbaycan) və **Əsas valyuta**nı (`AZN`) siyahıdan seçin, **Şirkət ƏDV ödəyicisidir?** sualına cavab verin, sonra **VÖEN** (ödəyicidirsə məcburidir), adınızı və soyadınızı, e-poçt ünvanınızı və 12–128 simvolluq şifrəni daxil edin; şifrədə latın əlifbasının böyük və kiçik hərfi, rəqəm və xüsusi simvol olmalıdır.

3. **Hesab yarat** basın.

   ![Qeydiyyat forması](../img/first-day/01-signup.png)

4. "E-poçtunuzu yoxlayın" səhifəsi açılır. Məktubdakı keçid 24 saat qüvvədədir.

   ![E-poçtunuzu yoxlayın](../img/first-day/02-check-email.png)

5. Keçidi açın, sonra **Daxil ol** basın.

> **Proqram hələ burada kömək etmir:** ilk girişdən sonra interfeys hesab səhifələrinin aşağısında indicə seçdiyiniz dildə açılır (eyni brauzerdə, bir gün ərzində); seçim etməmisinizsə, brauzerin dilində (azərbaycan və ya ingilis; başqa dildə ingiliscə). Azərbaycanca üçün yuxarıda sağda **AZ** basın.

ErpCore-u özünüz quraşdırmısınızsa və məktub gəlmirsə, [self-hosting](../../self-hosting.md) səhifəsinə baxın: serverə poçt serveri lazımdır. Real məlumat daxil etməzdən əvvəl [bu səhifəni](before-real-data.md) oxuyun.

## 2. Şirkət məlumatları

1. **Tənzimləmələr** basın, sonra sol menyuda **Şirkət** seçin. Tənzimləmələr əvvəlcə Studio ilə açılır.
2. **Ad**, **VÖEN**, **Telefon**, **Ünvan** və **Şəhər** sahələrini doldurun. **Ünvan** və **Şəhər** ikisi də doldurulmalıdır.
3. **Yadda saxla** basın. Bunlar sənədlərdə çap olunan satıcı məlumatlarıdır.

   ![Şirkət məlumatları](../img/first-day/03-company.png)

## 3. ƏDV ödəyicisisinizmi və dərəcə

**Şirkət ƏDV ödəyicisidir?** sualına qeydiyyatda cavab vermisiniz. Bunu məhsul faylından və ilk satışdan **əvvəl** yoxlayın: sonradan məhsulların dərəcəsi özü dəyişmir.

1. Həmin səhifədə **Vergi** tabını açın.
2. **Xeyr cavabı vermisinizsə:** şirkət əvvəldən ƏDV ödəyicisi deyil kimi yazılıb. Əsas dərəcə «ƏDV-yə cəlb olunmur»dur, qiymət alıcının ödədiyi qiymətdir, satış VÖEN-siz də təsdiqlənir. 4-cü addıma (Anbar) keçin.
3. **Bəli cavabı vermisinizsə:** **VÖEN** boş qalmamalıdır (qeydiyyatda soruşulur). Onsuz qaimə təsdiqlənmir, kassir isə bunu özü düzəldə bilmir.
4. Bütün dərəcələr **Təklif olunur** kimi işarələnib. Azərbaycan şirkətində **ƏDV 18%** artıq **Əsas** seçilib: onu saxlayın və ya işlətdiyiniz dərəcəni seçin. Polşa, Ukrayna və Almaniya şirkətlərində əsas dərəcə hələ seçilməyib: birini seçin. Əsas dərəcə seçilməyibsə, məhsul faylında dərəcəsi yazılmayan sətirlər rədd edilir. Başqa ölkələr üçün hələ ƏDV dərəcəsi yoxdur, ona görə belə şirkətlər məhsul əlavə edə bilmir.
5. **Yadda saxla** basın.

   ![ƏDV dərəcələri](../img/first-day/04-vat.png)

## 4. Anbar

1. **Anbar > Anbarlar** açın və **Insert** düyməsi ilə yenisini yaradın.
2. **Kod** (`MAG`) və **Ad** daxil edin.
3. Şirkətdə mağaza olmayanda **Növ** xanasında **Mağaza** artıq seçilmiş olur. Saxlama yeri üçün **Anbar** seçin.
4. **Yadda saxla** basın.

> Mağazanın **pərakəndə alıcısı** mağazanı yadda saxlayanda özü yaranır. Həmin alıcıya yazılan qaimədə **Təsdiqlə** ödəniş pəncərəsini açır. Həmin mağazada əl ilə yaradılmış müştəriyə yazılan qaimədə isə **Borca satış təsdiqlənsin?** soruşulur ([piştaxta satışı](counter-sale.md)).

   ![Anbar](../img/first-day/05-warehouse.png)

## 5. İlk məhsul və qiyməti

1. **Anbar > Məhsullar** açın və **Yarat** basın (**Insert** düyməsi).
2. **Ad** və **Kod** daxil edin. **Növ** (Mal), **Vahid** və **ƏDV dərəcəsi** seçin.
3. **Yadda saxla** basın.

   ![Məhsul](../img/first-day/06-product.png)

4. Satış qiymətini saxlamaq üçün yadda saxlanılmış məhsulu açın və **Qiymətlər** blokunda **Qiymət əlavə et** basın.
5. **Satış** siyahısını seçin, qiymət kimi **5** yazın (ƏDV-siz) və **Yadda saxla** basın. **Maya** (maya dəyəri), **Satış** və **Topdan** siyahıları əvvəldən var. Ətraflı: [qiymətlərin təyin edilməsi](set-prices.md).

> **Burada dayanırlar:** ƏDV ödəyicisinin qiyməti **ƏDV-siz** saxlanılır, qiyməti fayldan yükləyəndə də. Rəfdəki 1,40 yazılsa, alıcı 1,65 ödəyir. Rəf qiymətini 1,18-ə bölüb yazın (18% üçün, 4 onluq rəqəmədək): 1,40 → 1,1864. Yuvarlaqlaşdırmaya görə qaimənin yekunu qəpiklə fərqlənə bilər. ƏDV ödəyicisi deyilsinizsə, rəf qiymətini olduğu kimi yazın.

8-ci addımdakı qaimə məhsulu seçəndə bu qiyməti **Satış** siyahısından götürür.

## 6. İlkin qalıq: mədaxil

> **Burada dayanırlar:** ilkin qalıq (ekranda və ya fayldan) hər mal üçün sıfırdan böyük **vahidin maya dəyəri** (ƏDV-siz) istəyir. Dəyərsiz sətirlər rədd edilir. Yükləməzdən əvvəl alış qiymətlərini toplayın; bilmirsinizsə, mühasiblə razılaşın. ƏDV ödəmirsinizsə, ekran və şablon **Vahidin qiyməti (ödədiyiniz)** soruşur: ödədiyiniz qiyməti yazın.

> **ErpCore-dan əvvəl olan mallar:** onları anbarın ilk günü, satışdan əvvəl **ilkin qalıq** sənədi ilə daxil edin və ya fayldan yükləyin. Ekranda yazılan sənəd məhsullarının orada ilk mədaxilindən, məxaricindən və ya inventarizasiyasından **əvvəl** olmalıdır. [İlkin qalıqlar](opening-stock.md) səhifəsinə baxın. Bu addım mədaxili yalnız ekranları göstərmək üçün işlədir.

1. Mədaxil malın kimdən gəldiyini soruşur, ona görə əvvəlcə təchizatçı yaradın. **Alış > Təchizatçılar** açın, **Yarat** basın, **Ad** (`Çay Ticarət MMC`) daxil edin, **Ölkə** seçin və **Yadda saxla** basın.
2. **Anbar > Mədaxil** açın və **Yarat** basın. Boş mədaxil açılır.
3. **Anbar** seçin: adının bir hissəsini yazın və siyahıda üstünə klikləyin. **Təchizatçı** da eyni qayda ilə seçilir.
4. Sətirdə **Məhsul** seçin. **Miqdar** (100) və **Vahidin maya dəyəri (ƏDV-siz)** (3) daxil edin.

5. **Təsdiqlə** basın. "Sənəd təsdiqlənsin?" sualına **Bəli** deyin.

   ![Təsdiq](../img/first-day/09-post-confirm.png)

   Təsdiqləndikdən sonra forma belə görünür (şəkil **Təchizatçı** xanası əlavə olunmazdan əvvəl çəkilib):

   ![Mədaxil](../img/first-day/08-receipt.png)

**Yadda saxla** basıb mədaxili sonra da təsdiqləyə bilərsiniz. Təsdiqləndikdən sonra dəyişdirmək olmur.

> **Mədaxil əvəzinə ilkin qalıq sənədindən istifadə edin:** mədaxil bu dəyəri təchizatçıya borc kimi yazır: burada 531 hesabında 300,00 AZN. Şirkət ƏDV ödəyicisi deyilsə, bu borc ödənilənə qədər **Kimə borcluyuq** siyahısında görünür ([təchizatçıya ödəniş](supplier-payments.md)); ƏDV ödəyicisi bu siyahıdan hələ istifadə edə bilmir. İlkin qalıq sənədi ([İlkin qalıqlar](opening-stock.md)) dəyəri əvəzində 000 hesabına yazır. İnventarizasiya da yol deyil: artıq qalan hissəni gəlirə yazır. Real ilkin qalığı daxil etməzdən əvvəl mühasibə deyin.

## 7. Müştəri

1. **Satış > Müştərilər** açın və **Yarat** basın.
2. **Ad** daxil edin. **Növ** (Fiziki şəxs) və **Ölkə** seçin.
3. **Yadda saxla** basın.

   ![Müştəri](../img/first-day/10-customer.png)

## 8. Qaimə

1. **Satış > Satış sənədləri** açın və **Yarat** basın.
2. **Müştəri** və **Anbar** seçin. **Növ** xanasında **Mağaza** seçmisinizsə, **Müştəri** xanasına pərakəndə alıcı özü yazıla bilər; bu nümunə borcla satışdır, ona görə 7-ci addımdakı müştərini seçin.
3. Sətirdə **Məhsul** seçin. **Miqdar** (5) daxil edin. **Qiymət** **Satış** siyahısından dolur (5, ƏDV-siz).
4. Yekunu yoxlayın: 25,00 + ƏDV 4,50 = 29,50.

   ![Qaralama qaimə](../img/first-day/11-invoice.png)

5. **Təsdiqlə** basın. Mağazada **Borca satış təsdiqlənsin?** soruşulur: **Borca təsdiqlə** basın, çünki ödəniş 9-cu addımda qeyd olunur. Başqa anbarda **Bəli** deyin. Qaimə nömrə alır. Səhv kredit qaiməsi ilə düzəldilir.

   ![Təsdiqlənmiş qaimə](../img/first-day/12-posted.png)

## 9. Ödəniş

1. Təsdiqlənmiş qaimədə **Əsasında yarat**, sonra **Ödəniş qəbzi** seçin.
2. **Üsul** (**Nağd**, **Kart** və ya **Bank**) seçin və məbləği (20) daxil edin.
3. **Yadda saxla** basın.

   ![Ödəniş](../img/first-day/13-payment.png)

> **Məbləği əvvəlcə yoxlayın:** yadda saxlanmış ödənişi dəyişmək olmur. Səhv ödənişi Administrator və Mühasib **Ödənişi ləğv et** ilə geri götürə bilər ([Səhv daxil edilmiş yazılışın ləğvi](sales-documents.md#səhv-daxil-edilmiş-yazılışın-ləğvi)). Onu **Pulu qaytar** ilə düzəltməyin: bu, alıcıya həqiqətən verilmiş pulu yazır.

## 10. Borcu harada görmək olar

1. **Hesabatlar > Debitor borcları** açın.
2. Müştərinin borcu 9,50 AZN-dir.

   ![Debitor borcları](../img/first-day/14-debt.png)

> Müştəri kartında da borc görünür: ödənişlərə baxmaq icazəsi olanlar **Müştərinin borcu** məbləğini görür.

## 11. Hesabları yoxlamaq

1. **Hesabatlar > Jurnala yazılmayan əməliyyatlar** açın. Siyahı boş olmalıdır. Orada yazı varsa, səbəbini aradan qaldırın və **Hamısını təkrar et** düyməsini basın.
2. **Hesabatlar > Dövriyyə-qalıq cədvəli** açın və **Yarat** basın. **Debet** və **Kredit** cəmləri bərabər olmalıdır. Bu nümunədə hər ikisi 364,50-dir.

Hesab adları [hesablar planı](chart-of-accounts.md)ndakı adlardır: Azərbaycandakı şirkətdə azərbaycancadır, ingilis interfeysində də.

## Əlavə

- [Tənzimləmələr](settings.md), [məhsullar](products.md), [tərəfdaşlar](partners.md), [anbarlar](stocktaking.md), [satış sənədləri](sales-documents.md), [hesabatlar](reports.md)
- [Hələ ekranda olmayanlar](not-yet-on-screen.md)
