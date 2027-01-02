# Köhnə proqramdan keçid

Artıq işləyən və uçotunu başqa proqramda və ya cədvəldə aparan mağaza üçün. İlk fayldan piştaxtadakı ilk satışa qədər bir ardıcıllıq. 0.1.17 və daha yeni versiya üçün.

> Bütün yol işləyən ekranda bir dəfə, qeydiyyatdan ilk satışa qədər keçilib: Azərbaycan dilində, kompüterdə, ƏDV ödəməyən və bir mağazası olan Azərbaycan şirkəti üçün, uydurma fayllarla. Keçilməyib: telefon, ƏDV ödəyicisi, başqa ölkə, bir neçə mağaza, CSV faylları, böyük fayl, təchizatçı faylı, çap, doldurulmuş qalıq şablonu və köhnə proqramdan çıxarılmış real fayl.

## Nə köçür

| Nə | ErpCore-a necə daxil olur | Addım |
|---|---|---|
| Məhsullar | fayl ilə | 3 |
| Satış və maya qiymətləri | fayl ilə | 4 |
| Müştərilər | fayl ilə | 5 |
| Təchizatçılar | fayl ilə | 6 |
| Qalıq və maya dəyəri | fayl ilə | 9 |
| Müştərilərin borcu və təchizatçılara borc | fayl ilə | 10 |
| Kassalardakı nağd pul və bankdakı pul | əl ilə | 11 |

Keçmiş qaimələr, mədaxillər və ödənişlər köçmür. Onlara baxmaq üçün köhnə proqramı və ya onun məlumatlarının surətini saxlayın. Barkodların hələ ekranı yoxdur ([hələ ekranda olmayanlar](not-yet-on-screen.md)).

## Başlamazdan əvvəl oxuyun

- **Kim edir:** şirkəti yaradan şəxs. O, **Administrator**dur və buradakı bütün addımları edə bilər.
- **Ölkələr:** ilkin qalıq yalnız Azərbaycan və Ukrayna şirkətlərində işləyir. Polşa və ya Almaniyadakı şirkət məhsul əlavə edə bilir, amma qalığını hələ yükləyə bilmir, ona görə bu yol onun üçün tam deyil. Başqa ölkədəki şirkət hələ məhsul əlavə edə bilmir, ona görə bu yol onun üçün deyil.
- **Borclar:** müştərilərin köhnə borcları yalnız Azərbaycan və ya Ukraynada olan və ƏDV ödəməyən şirkətdə işləyir. ƏDV ödəyicisi təchizatçılara borcu da daxil edə bilmir. [10-cu addıma](#10-köhnə-borclar) baxın.
- **Müştəri avansları:** müştəri köhnə proqramda qabaqcadan pul verib, malı isə hələ almayıbsa, onu **Müştərilərin avansları** bölməsinə yazın ([necə](old-debts.md#müştərilərin-başlamazdan-əvvəl-ödədiyi-avanslar)). Hesabları əvvəlcə mühasib təsdiqləməlidir, ona görə belə avanslarınız varsa, o vaxta qədər real rəqəmlərlə işə başlamayın.
- **Mühasib:** ilkin qalıq, köhnə borclar və başlanğıc pul `000` hesabı ilə yazılır, bu hesab hələ mühasibin təsdiqini gözləyir. Təsdiqdən əvvəl onlarla real şirkət məlumatı daxil etməyin.
- **Real məlumat:** əvvəlcə [real məlumatı daxil etməzdən əvvəl](before-real-data.md) səhifəsini oxuyun: öz serveriniz, kimin girişi var, ehtiyat nüsxələr və qeydiyyat.
- **Fayllar:** `.xlsx` (birinci vərəq) və ya UTF-8 `.csv`, ən çox 2 MB. Məhsul, müştəri, təchizatçı, qalıq və borc faylları hərəsi 2 000 sətirədək olur. Qiymət faylında 5 000 məhsuladək və 20 000 qiymətədək olur. Cədvəl proqramında kodları və VÖEN-ləri mətn kimi formatlayın ki, əvvəldəki sıfırlar itməsin. Məbləğləri minlik ayırıcısı olmadan yazın: `1250` və ya `1250,40`.
- **İxrac faylına yoxlamada baxın:** sütun adları ilk 10 sətirdə axtarılır, onlardan yuxarıdakı başlıq və yekun sətri yüklənmir, yoxlama isə buraxılan sətirləri göstərir. Qrupun adı ilə yazılmış aralıq cəm tanınmır: onu fayldan silin.
- **Köhnə proqramın sütunları:** çox vaxt adlarını dəyişmək lazım deyil. ErpCore sütunu tanımayanda [hansı sütun nədir](products.md#hansı-sütun-nədir) soruşur. Lazım olmayan sütun üçün **Yüklənmir** seçin. Ona görə köhnə proqramdan bir ixrac faylı 3-cü və 4-cü addımlara yaraya bilər. Seçdikləriniz [şirkət üçün yadda qalır](products.md#hansı-sütun-nədir): eyni sütun adları olan növbəti eyni növ fayl eyni cür oxunur.
- **Borc fayllarında** da eyni sual verilir. Məbləğ və ad və ya VÖEN lazımdır. Qalıq sütunu (**Saldo**) yalnız siz seçəndə borc kimi oxunur.
- Hər fayl əvvəlcə yoxlanılır. **Yüklə** basmayınca heç nə yazılmır.

**İlk gündən əvvəl ErpCore-da mədaxil, satış və ödəniş yazmayın.** Daha əvvəlki tarixli yazı başlanğıc tarixinə mane ola bilər (8-ci addım).

## A. Bir neçə gün əvvəl: siyahılar

### 1. Qeydiyyatdan keçin və ƏDV-ni təyin edin

1. Qeydiyyatdan keçin və daxil olun: [ilk dəfə](getting-started.md). **Ölkə** və **Əsas valyuta** seçin, **Şirkət ƏDV ödəyicisidir?** sualına cavab verin.
2. **Tənzimləmələr > Şirkət**, **Vergi** tabını açın. Şirkət ƏDV ödəyirsə, əsas ƏDV dərəcəsini yoxlayın və **Yadda saxla** basın. Azərbaycan şirkətində 18% artıq əsas dərəcədir. Ukrayna, Polşa və Almaniyada əsas dərəcə hələ yoxdur: birini seçin, yoxsa dərəcəsi yazılmayan məhsul sətirləri rədd edilir.

Bunu məhsul faylından əvvəl edin. Sonradan məhsulların dərəcəsi özü dəyişmir.

### 2. Mağazanızı yaradın

1. **Anbar > Anbarlar** açın və **Növ**: **Mağaza** olan anbar yaradın.
2. **Yadda saxla** basın.

**Gözlənilən nəticə:** mağazanın **pərakəndə alıcısı** özü yaranır. Piştaxta satışı onu işlədir.

Bir neçə mağaza varsa, hər birinin öz ilk günü və öz ilkin qalığı olur. [Bir neçə mağaza və anbar](several-shops.md) səhifəsinə baxın.

### 3. Məhsulları yükləyin

1. **Satış > Məhsullar** açın və **Fayldan yüklə** basın.
2. İxrac faylınızdan istifadə edin və ya **Nümunə (XLSX)** basıb doldurun. Hər sətirdə **Kod** olmalıdır. Seriya üzrə saxlanan mallar varsa, əvvəlcə **Məhsullarda seriya uçotu** seçimini yandırın (bax [Seriya üzrə uçot](series.md#şirkət-üzrə-yandırmaq)) və **Seriya üzrə uçot** sütununu indi doldurun: sonrakı fayl mövcud məhsulu dəyişmir.
3. **Fayl seç** basın. Sütun sualları açılsa, cavab verin.
4. Səhv sətirləri faylda düzəldin və faylı yenidən seçin.
5. **Yüklə** basın və təsdiq edin.

**Gözlənilən nəticə:** hər sətrin nəticəsi göstərilir. Faylda adı çəkilən qruplar yaradılır. Mövcud məhsul heç vaxt dəyişdirilmir. Qiymətlər burada yüklənmir. Ətraflı: [məhsulları fayldan yükləmək](products.md#məhsulları-fayldan-yükləmək).

### 4. Qiymətləri yükləyin

1. **Satış > Qiymətlərin təyin edilməsi** açın və **Fayldan yüklə** basın.
2. Faylda `Kod` (məhsulun kodu) və hər qiymət növü üçün bir sütun lazımdır. Azərbaycanda növlər **Maya** (maya dəyəri), **Satış** və **Topdan**dır. Başqa ölkələrdə **Cost**, **Sales** və **Wholesale**. Sütunların adı başqa olsa da olar: pəncərə hansının nə olduğunu soruşur.
3. **Yüklə** basın. Qaralama sənəd açılır.
4. Qaralamanı yoxlayın, sonra **təsdiqləyin**.

**Gözlənilən nəticə:** qiymətlər bu gündən qüvvədədir. **Təsdiqləməyincə heç bir qiymət dəyişmir.** Həm satış, həm maya qiymətini yükləyin: maya qiyməti 9-cu addımdakı qalıq faylını doldurur.

- **ƏDV ödəyirsinizsə,** qiymətlər ƏDV-siz yazılır. 18% ƏDV daxil olan rəf qiymətini 1,18-ə bölün (4 onluq rəqəmədək): 1,40 → 1,1864. Qiyməti düz 3 onluq rəqəmlə yazmayın, rədd edilə bilər: 1,186 yox, 1,1860 yazın. ƏDV ödəmirsinizsə, rəf qiymətini olduğu kimi yükləyin.
- `1200` və ya `1,20` yazın, `1,200` və ya `1.200` yox.
- Eyni faylı iki dəfə yükləsəniz, iki qaralama yaranır. Birini silin.

Ətraflı: [qiymət faylı](set-prices.md#qiymət-faylı).

### 5. Müştəriləri yükləyin

1. **Satış > Müştərilər** açın və **Fayldan yüklə** basın.
2. İxrac faylınızdan və ya **Nümunə (XLSX)** faylından istifadə edin.
3. **Fayl seç** basın. Ünvan və ya borc sütununda artıq **Yüklənmir** seçilib: bu fayl onları yükləmir.
4. **Yüklə** basın və təsdiq edin.

**Gözlənilən nəticə:** hər sətrin nəticəsi göstərilir. Sizə borcu olan hər müştərini yükləyin: 10-cu addım onları tələb edir. Ətraflı: [müştəriləri fayldan yükləmək](partners.md#müştəriləri-fayldan-yükləmək).

### 6. Təchizatçıları yükləyin

1. **Alış > Təchizatçılar** açın və **Fayldan yüklə** basın.
2. İxrac faylınızdan və ya **Nümunə (XLSX)** faylından istifadə edin.
3. **Fayl seç** basın. Onlara borcunuz burada yüklənmir (10-cu addım): borc sütunu üçün **Yüklənmir** seçin.
4. **Yüklə** basın və təsdiq edin.

**Gözlənilən nəticə:** hər sətrin nəticəsi göstərilir. Borclu olduğunuz hər təchizatçını yükləyin: 10-cu addım onları tələb edir. İki təchizatçının adı eynidirsə, borc faylı onların VÖEN-ini tələb edir. Az sayda təchizatçını **Yarat** ilə əl ilə də yazmaq olar. Ətraflı: [təchizatçıları fayldan yükləmək](partners.md#təchizatçıları-fayldan-yükləmək).

## B. İlk gün: pul və qalıq

ErpCore-da ilk gününüzü seçin. **Bir gün əvvəl axşam** köhnə proqramı bağlayın və:

### 7. Sayın və toplayın

1. Mağazadakı malları sayın.
2. Hər kassadakı nağd pulu sayın.
3. İlk günün əvvəlinə bank qalığını bank çıxarışından götürün.
4. Sizə kimin borclu olduğunu və sizin kimə borclu olduğunuzu məbləğləri ilə yazın.

Növbəti addımları ilk gün, **ilk satışdan əvvəl** edin.

### 8. Başlanğıc tarixini qoyun

1. **Pul vəsaitləri > Başlanğıc pul və borclar** açın.
2. **Başlanğıc tarixi** kimi ilk gününüzü seçin və **Yadda saxla** basın.

**Gözlənilən nəticə:** tarix yadda saxlanılır. Gələcək tarix ola bilməz: sonrakı günü həmin gün daxil edin və ya bu gündən gec olmayan bir gün seçin. Köhnə borc blokları bundan sonra görünür.

### 9. İlkin qalığı yükləyin

Polşa və ya Almaniyadakı şirkət bu addımı hələ edə bilmir.

1. **Anbar > Sənədlər > İlkin qalıqlar** açın və **Fayldan yüklə** basın.
2. Birdən çox anbar varsa, əvvəlcə anbarı seçin. **Doldurulmuş şablonu endir (n məhsul)** basın. Onda növü Mal olan hər aktiv məhsul üçün (xidmətlərsiz) bir sətir və maya qiymətlərinizdən götürülən dəyər var. 2 000-dən çox məhsul varsa, hər fayl üçün ayrı düymə olur və hər fayl ayrıca yüklənir.
3. Sayılan miqdarları və boş qalan dəyəri yazın. Yüklənən hər sətirdə sıfırdan böyük, ƏDV-siz dəyər olmalıdır. ƏDV ödəmirsinizsə, ödədiyiniz qiyməti yazın.
4. **Tarix** yazın: ilk gününüz.
5. **Fayl seç** basın və yoxlamanı oxuyun. Miqdarları və ümumi dəyəri köhnə uçotunuzla müqayisə edin.
6. **Yüklə** basın və təsdiq edin.

**Gözlənilən nəticə:** yaradılan sənədlər nömrələri ilə göstərilir. Ətraflı: [fayldan yükləmək](opening-stock.md#fayldan-yükləmək).

**Şablon əvəzinə köhnə qalıq hesabatınız.** Onu da yükləmək olar, əgər orada məhsulun kodu, miqdar və bir vahidin dəyəri varsa: ƏDV-siz, ƏDV ödəmirsinizsə, ödədiyiniz qiymət.

1. **Tarix** yazın, **Fayl seç** basın və sütun sualında hansı sütunun nə olduğunu göstərin.
2. Anbar sütununda ErpCore-dakı anbarın **kodu** və ya **adı** yazılmalıdır (kod addan üstün tutulur). Hesabat mağazanı başqa cür adlandırırsa, həmin sütunda **Yüklənmir** seçin və cədvəlin altında anbarı seçin. Bu, bir anbara aid hesabat üçün yarayır.
3. **Yoxla (sətir sayı: n)** basın.

Sətirlərdə “Bu kod və ya adla aktiv anbar yoxdur.” yazılıbsa:

- Mesajda sadalanan kodlardan birini faylda yazın və faylı yenidən seçin.
- Və ya **Sütunları dəyiş** basıb 2-ci bənddəki kimi **Yüklənmir** seçin.
- Faylda bir tanınmayan anbar sözü varsa və şirkətdə bir aktiv anbar varsa, ekranda **Bütün sətirlər üçün … anbarını götür** düyməsi çıxır. Onu basın.

İki anbarın adı eynidirsə, ad əvəzinə kodu yazın.

### 10. Köhnə borclar

Kim yaza bilər:

- **Müştərilərin borcu:** Azərbaycan və ya Ukraynada olan və ƏDV ödəməyən şirkət.
- **Təchizatçılara borc:** ƏDV ödəməyən şirkət, Polşa və ya Almaniyada olsa belə.

Şirkətiniz yaza bilmirsə, həmin hissəni keçin. O borcları ErpCore-dan kənarda izləyin və mühasibinizdən soruşun. Ödənilməmiş köhnə qaiməni yeni qaimə kimi yazmayın: bu, yeni satış kimi yazılar.

**Müştərilərin sizə borcu**

1. **Pul vəsaitləri > Başlanğıc pul və borclar**, **Müştərilərin bizə borcu** blokunu açın.
2. **Müştəri borclarını fayldan yüklə**, sonra **Şablonu endir** basın.
3. Hər borc üçün bir sətir doldurun: müştərinin adı və ya VÖEN-i və məbləğ. Köhnə sənədin nömrəsini və tarixini birlikdə yazın, ya da ikisini də boş qoyun. Tarix ilk gününüzdən əvvəl olmalı, 2000-ci ildən əvvəl olmamalıdır. İkisi də olmayan sətir müştərinin bütün borcudur. Öz siyahınız da yüklənir: proqram tanımadığı sütunu soruşur, yekun sətrini isə buraxır və bunu yazır.
4. **Fayl seç** basın, səhvləri düzəldin, sonra **Yüklə** basın və təsdiq edin.
5. Cəmi köhnə proqramla müqayisə edin.

Ətraflı: [borcları fayldan yükləmək](old-debts.md#borcları-fayldan-yükləmək).

**Təchizatçılara borcunuz**

1. **Təchizatçılara borcumuz** blokunda **Təchizatçılara borcları fayldan yüklə** basın.
2. Təchizatçının adını və ya VÖEN-ini və məbləği yazın. Öz siyahınız da yüklənir: proqram tanımadığı sütunu soruşur, yekun sətrini isə buraxır və bunu yazır. Bir təchizatçının bütün sətirlərini bir faylda saxlayın: onlar bir borca toplanır.
3. Faylı seçin və yükləyin.

Ətraflı: [təchizatçılara ilkin borclar](supplier-payments.md#təchizatçılara-ilkin-borclar).

### 11. Pulu daxil edin

1. **Pul vəsaitləri > Başlanğıc pul və borclar** səhifəsində hər kassanın nağd pulunu yazın. **Hansı gündən** altında ilk gününüzü seçin. Rəqəm ilk satışdan əvvəlki nağd puldur.
2. **Bank** üçün bank qalığını yazın.
3. Hər rəqəmin yanında **Yadda saxla** basın, proqramın göstərdiyini yoxlayın və yenə **Yadda saxla** basın.

Ətraflı: [başlanğıc pulu yazmaq](tills.md#başlanğıc-pulu-yazmaq).

### 12. Satışdan əvvəl yoxlayın

1. **Hesabatlar > Jurnala yazılmayan əməliyyatlar** açın. Siyahı boş olmalıdır.
2. **Hesabatlar > Dövriyyə-qalıq cədvəli** açın və **Yarat** basın. **Debet** və **Kredit** cəmləri bərabər olmalıdır.
3. Qalıq və borc cəmlərini bir daha köhnə proqramla müqayisə edin.

### 13. İlk satışı edin

1. **Satış > Satış sənədləri** açın və **Yarat** basın.
2. **Anbar** kimi mağazanızı seçin. **Müştəri** xanasına pərakəndə alıcı özü yazılır.
3. Malları əlavə edin. Hər birinin qiyməti və mağazadakı qalığı görünür.
4. **Təsdiqlə** basın. **Ödəniş qəbzi** pəncərəsi açılır.
5. **Üsul** (**Nağd**, **Kart** və ya **Bank**) seçin və **Təsdiqlə və ödənişi qeyd et** basın.

**Gözlənilən nəticə:** qaimə təsdiqlənib və ödənilib, mal mağazanın qalığından çıxıb, pul kassada və ya bankdadır. Ətraflı: [piştaxtadan satmaq](counter-sale.md#piştaxtadan-satmaq).

Bundan sonra hər şeyi yalnız ErpCore-da yazın.

## Mənbələr

- Fayldan yükləmə: `src/Modules/Metadata/ErpCore.Modules.Metadata/Application/Import/ImportProfile.cs` (məhsul, müştəri və təchizatçı), `.../Endpoints/RecordImportEndpoints.cs`, `src/Modules/Catalog/ErpCore.Modules.Catalog/Endpoints/PriceFileEndpoints.cs`, `.../Application/PriceFileReader.cs`, `src/Modules/Inventory/ErpCore.Modules.Inventory/Endpoints/OpeningStockImportEndpoints.cs`, `.../Infrastructure/OpeningStockRules.cs`, `src/Modules/Payments/ErpCore.Modules.Payments/Application/DebtFile/`
- Başlanğıc tarixi, borclar və pul: `src/Web/erpcore-web/src/tills/OpeningMoney.tsx`; `src/Modules/Inventory/ErpCore.Modules.Inventory/Infrastructure/StockPostingService.cs` (başlanğıc tarixindən əvvəl mədaxil yoxdur)
- Başlıq və yekun sətirləri: `src/Kernel/ErpCore.Infrastructure/Import/ImportTable.cs`, `ImportTotals.cs`. Yüklənmir seçilən sütunlar və seçimlərin yenidən soruşulması: `src/Web/erpcore-web/src/import/match.ts`. Bütün sətirlər üçün anbar: `src/Web/erpcore-web/src/inventory/OpeningFile.tsx`. Borc faylının sütun adları: `src/Modules/Payments/ErpCore.Modules.Payments/Application/DebtFile/DebtFileReader.cs`
- Fayldakı anbarın kodu və ya adı: `src/Modules/Inventory/ErpCore.Modules.Inventory/Application/OpeningFile/OpeningFileReader.cs` (`ResolveWarehouse`), `src/Web/erpcore-web/src/inventory/OpeningFile.tsx`. Bu hissə koddan yazılıb, ekranda yoxlanılmayıb.
- Ekran yoxlaması: `main` 27be7922f
- Ekran adları: `src/Web/erpcore-web/src/locales/az.json`
