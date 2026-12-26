# Qiymətlərin təyin edilməsi

## Məqsəd

Məhsulun qiyməti harada daxil edilir və satış hansı qiyməti götürür.

## Qısa cavab

- Bir məhsulun bir qiyməti: **məhsul kartında**, **Qiymətlər** blokunda daxil edilir.
- Çoxlu məhsul və ya qiymət növü birdən: [qiymət təyini sənədi](#qiymət-təyini-sənədi).
- Satış sifarişi və ya qaiməsi məhsul seçiləndə qiyməti seçilmiş qiymət növündən götürür ([sifariş və qaimədə qiymət növü](sales-documents.md#sifariş-və-qaimədə-qiymət-növü)). Üstündən başqa qiymət yaza bilərsiniz.

## İlkin şərtlər

- Yadda saxlanılmış məhsul ([məhsullar](products.md)).
- Kartda qiyməti saxlamaq və ya qiymət sənədini təsdiqləmək üçün `catalog.prices.post` lazımdır (ilkin rollardan yalnız Administrator). Mühasib, Anbar və Satış rolları qiymətləri görür, amma server onların dəyişikliyini rədd edir. Qiymət bu gündən (UTC) əvvəl başlaya bilməz, şirkət keçmiş tarixlərə icazə verməyibsə.

## Qiymət növləri

1. **Satış > Qiymət növləri** bəndini açın.
2. Siyahıda hər qiymət növünün **Ad** və **Valyuta** sütunları görünür.

   ![](../img/set-prices/03-price-lists.png)

Qiymət növü şirkətin əsas valyutasındadır, qiymətləri ƏDV-sizdir. ƏDV ödəyicisi olmayan şirkətdə üstünə ƏDV gəlmir: qiymət alıcının ödədiyi qiymətdir.

Hər şirkətin üç standart qiymət növü var. Adlar ekranın dilindən asılı olaraq dəyişmir. Azərbaycandakı şirkət aşağıdakı adları alır. Başqa ölkədəki şirkət **Cost**, **Sales** və **Wholesale** adlarını alır; bu dəyişiklikdən əvvəl yaradılıbsa, mövcud adları qalır.

| Siyahı | Nə üçündür | Kim görür |
|---|---|---|
| **Maya** | Maya dəyəri | Yalnız `inventory.cost.read` icazəsi olanlar (ilkin rollardan Administrator, Mühasib, Anbar). Satış sifarişində və qaiməsində heç vaxt istifadə olunmur |
| **Satış** | Satış qiymətləri | Qiymətləri görən hər kəs |
| **Topdan** | Topdansatış qiymətləri | Qiymətləri görən hər kəs |

**Qiymət əlavə et** əvvəlcə əsas siyahını seçir. Bu, **Satış** siyahısıdır; şirkətin əvvəldən öz əsas siyahısı varsa, həmin siyahı əsas qalır.

Şirkətin bu versiyadan əvvəl **Maya** adlı əsas siyahısı varsa, o, hər kəsin gördüyü adi siyahı kimi qalır və maya dəyəri üçün ikinci **Maya** əlavə olunur. Administrator maya qiymətlərini yeni siyahıya keçirməlidir.

### Qiymət növü yaratmaq

`catalog.prices.post` lazımdır (ilkin rollardan Administrator); bu icazə olmadan ekran siyahıları yalnız göstərir.

**Yarat** (Ins) basın, adı yazın (ən çox 100 simvol), **Qiymət əlavə et** əvvəlcə onu seçməlidirsə **Əsas növ** nişanını qoyun, sonra **Yadda saxla** basın.

Hər növün öz adı olmalıdır; yalnız böyük-kiçik hərf fərqi kifayət etmir. **Kod** və **Ad** adlarına icazə verilmir, çünki qiymət faylında bu adda sütunlar var.

Qiymət növünün adını dəyişmək və onu silmək olmur.

## Qiymət əlavə etmək

1. **Satış > Məhsullar** bəndini açın (**Alış** və **Anbar** bölmələrində də var).
2. Məhsulu açın (iki dəfə klikləyin və ya seçib F2 basın). Yeni məhsul əvvəlcə yadda saxlanmalıdır: "Qiymət əlavə etmək üçün əvvəlcə məhsulu yadda saxlayın."
3. **Qiymətlər** blokunda **Qiymət əlavə et** (Ins) basın.

   ![](../img/set-prices/01-product-prices.png)
4. **Qiymət növü** seçin.
5. **Qiymət** yazın, ƏDV-siz. Ən çox 4 onluq rəqəm ola bilər, mənfi ola bilməz.
6. **Qüvvədədir (tarixdən)** sahəsini təyin edin. Şirkətin saat qurşağı üzrə bu günün tarixi hazır yazılır.
7. **Yadda saxla** basın.

   ![](../img/set-prices/02-add-price.png)

## Kartda nə görünür

- Hər qiymət növü üzrə **bu gün** qüvvədə olan bir qiymət: qiymət, valyuta və başlama tarixi.
- Gələcək tarixli qiymət saxlanılır, amma kartda yalnız həmin tarixdən görünür.
- Qiyməti dəyişmək üçün yeni tarixlə yeni qiymət əlavə edin. Bu gündən gec olmayan ən son başlama tarixli qiymət keçərlidir.
- Eyni qiymət növü və eyni tarix üçün yenidən saxlamaq həmin qiyməti əvəz edir.
- Qiyməti silmək düyməsi yoxdur. [Qiymət təyini sənədinin](#qiymət-təyini-sənədi) təsdiqini ləğv edəndə onun yazdığı qiymətlər götürülür.

## Qiymət təyini sənədi

Bu sənəd bir dəfəyə çoxlu məhsul və qiymət növü üçün yeni qiymət təyin edir. Təsdiqlənənə qədər heç nə dəyişmir. Menyu bəndi `catalog.write` tələb edir (ilkin rollardan Administrator, Mühasib, Anbar). Təsdiqləmək və təsdiqi ləğv etmək üçün `catalog.prices.post` lazımdır (ilkin rollardan Administrator).

### Sənədlərin siyahısı

**Satış > Qiymətlərin təyin edilməsi** bəndini açın. Siyahıda **Nömrə**, **Tarix**, **Qiymət növləri** (sayı), **Məhsul sayı**, **Daxil edən** və **Şərh** görünür. Siyahı **Bu rüb** üçün açılır; başqa sənədləri görmək üçün dövrü və ya **Vəziyyət** seçimini dəyişin. Qaralamanın hələ nömrəsi yoxdur.

### Sənəd yaratmaq

1. **Yarat** basın. Tarix bu gündür. Qiymət növləriniz artıq sütun kimi gəlir (ən çox 20). Bir boş sətir var.
2. **Tarix** təyin edin. Yeni qiymətlər bu gündən hesablanır.
3. Sütunları seçin. Qiymət növünün üstündəki **×** onun sütununu və orada yazılmış qiymətləri çıxarır. **Qiymət növü əlavə et** onu geri qoyur; `catalog.prices.post` varsa, **Yeni növ…** da yaratmaq olur.
4. Hər sətirdə məhsul seçin. Hər qiymət növü üzrə **Cari** (sənədin tarixinə qüvvədə olan qiymət) və **Yeni** görünür.
5. Yeni qiymətləri ƏDV-siz yazın, ən çox 4 onluq rəqəm. Boş xana heç nəyi dəyişmir. Məhsul yalnız bir sətirdə ola bilər.
6. **Sıfır qiymətləri yazma** əvvəldən işarəlidir: yazılan 0 onda yazılmır. 0 qiymət təyin etmək üçün işarəni götürün.
7. Qaralama saxlamaq üçün **Yadda saxla**, ya da **Təsdiqlə** / **Təsdiqlə və bağla** basın. Təsdiq sizdən razılıq istəyir. O, əvvəlcə yazdıqlarınızı saxlayır, sonra qiymətləri yazır və sənədə nömrə verir.

### Sətirləri doldurmaq

**Doldur** məhsulları sizin yerinizə əlavə edir. Artıq sətirdə olan məhsulu təkrar əlavə etmir.

| Seçim | Nə edir |
|---|---|
| **Məhsul qrupu üzrə** | Qrupun və alt qruplarının məhsullarını əlavə edir |
| **Bütün məhsullar** | Bütün məhsulları əlavə edir |
| **Qiyməti olmayan məhsullar** | Seçdiyiniz qiymət növündə sənədin tarixinə qiyməti olmayan məhsulları əlavə edir |
| **Başqa qiymət növündən köçür** | Başqa qiymət növünün seçdiyiniz tarixə olan qiymətlərini bir sütuna yazır. **Yazılmış qiymətləri saxla** əvvəldən işarəlidir |

Silinməyə işarələnmiş məhsullar əlavə olunmur.

### Qiymətləri % ilə dəyişmək

1. **% ilə dəyiş…** basın.
2. Qiymət növlərini işarələyin.
3. **Dəyişiklik, %** yazın (mənfi işarə qiyməti azaldır).
4. **Yuvarlaqlaşdırma addımı** (0,01, 0,05, 0,10 və ya 1) və **Üsul** (**Adi (hesab)**, **Yuxarı** və ya **Aşağı**) seçin.
5. Nümunəni yoxlayıb **Tətbiq et** basın.

O, yazılmış qiymətə, xana boşdursa cari qiymətə tətbiq olunur. Nəticələrdən biri sıfırdan aşağı və ya həddən böyük olarsa, heç nə dəyişmir.

### Sənədi dəyişmək, silmək və ya köçürmək

- Qaralamanı dəyişib yenidən saxlamaq və ya **Qaralamanı sil** ilə silmək olar. Silməni geri qaytarmaq olmur.
- Təsdiqlənmiş və ya təsdiqi ləğv edilmiş sənəd dəyişdirilmir. **Yeni qaralamaya köçür** eyni sətirlərlə, bu günün tarixi ilə yeni qaralama yaradır.

### Təsdiqi ləğv etmək

1. Təsdiqlənmiş sənədi açın.
2. **Təsdiqi ləğv et** basıb razılaşın.

Sənədin yazdığı qiymətlər götürülür və əvvəlki qiymətlər qayıdır. Təsdiqlənmiş satış sənədlərindəki qiymətlər dəyişmir. Sənədi yenidən təsdiqləmək olmur. Siyahıda o, **Ləğv edilib** kimi görünür.

Aşağıdakı hallarda ləğv rədd edilir və heç nə dəyişmir:

- sənədin qiymətlərindən biri sonradan eyni məhsul, qiymət növü və tarix üçün başqa sənədlə və ya məhsul kartında dəyişdirilib. Ekran həmin qiymətləri göstərir;
- təsdiqlənmiş satış qaiməsi bu sənəddən qiymət götürüb. Ekran görməyə icazəniz olan qaimələrdən ən çox onunu göstərir.

### Keçmiş tarixlər

Susmaya görə qiymət bu gündən əvvəl başlaya bilməz (gün UTC ilə hesablanır). Keçmiş tarixli qaralamanı saxlamaq olar, amma təsdiqləmək olmur. **Bu günə dəyiş** bu günün tarixini qoyur. Administrator **Tənzimləmələr > Şirkət** bölməsinin **Qiymətlər** tabında **Keçmiş tarixlə qiymət təyininə icazə ver** seçimini yandıra bilər.

### Bilmək yaxşıdır

- Qiymət sənədi jurnala heç nə yazmır, ona görə **Dövr bu tarixədək bağlıdır** onu dayandırmır: keçmiş tarixlərə icazə verilibsə, sənəd bağlı ayın tarixi ilə ola bilər və həmin qiymət növü ilə müqayisədə **Məhsul üzrə gəlir** həmin tarixdən növbəti qiymətə qədərki satışlar üzrə dəyişir.
- Maya dəyərini görmək icazəsi olmayan üzv **Maya** sütununu görmür. Saxlayanda oradakı qiymətlər qalır. Belə üzv həmin sütunu olan sənədi təsdiqləyə və ya təsdiqini ləğv edə bilməz. Belə üzvün köçürdüyü qaralamada **Maya** sütunu olmur.
- Qaralama sizdə açıq olarkən başqası onu dəyişibsə, təsdiqlənmir. Son halını yoxlayıb yenidən təsdiqləyin.

## Qiymət faylı

Bugünkü qiymətləri fayl kimi çıxarmaq, yeni qiymətləri doldurmaq və faylı bir qaralama [Qiymət təyini](#qiymət-təyini-sənədi) sənədi kimi geri yükləmək olar. Hər ikisi qiymət təyini sənədlərinin siyahısı ekranındadır:

1. **Bugünkü qiymətlər** yazısının yanında **XLSX** və ya **CSV** düyməsini basıb faylı yükləyib götürün.
2. Faylda yeni qiymətləri doldurun.
3. **Fayldan yüklə** düyməsini basın, faylı seçin və **Yüklə** düyməsini basın.
4. Qaralama açılır. Onu yoxlayın, sonra təsdiqləyin.

Eyni işi API ilə də görmək olar ([API əlavəsi](api-appendix.md#qiymət-faylı)).

- **Kim:** faylı serverdən götürmək üçün `catalog.read` və `reporting.export` lazımdır (başlanğıc rollar: Admin və Accountant). Faylı yükləmək üçün `catalog.write` lazımdır (Admin, Accountant, Warehouse).
- **Sütunlar:** `Kod` (məhsulun kodu), oxunmayan opsional `Ad` və hər qiymət növü üçün bir sütun, sütunun adı qiymət növünün adıdır. Başqa hər hansı sütun bütün faylı rədd edir.
- **Yüklənən faylda** silinməyə işarələnməmiş bütün məhsullar bu gün qüvvədə olan qiyməti ilə olur. Boş xana o deməkdir ki, məhsulun həmin növ üzrə qiyməti yoxdur. **Maya** sütunu yalnız `inventory.cost.read` icazəsi olan üzvlər üçün olur.
- **Yeni qiymətlər** ƏDV-sizdir, 4-ə qədər onluq işarə ilə, nöqtə və ya vergüllə yazılır. Daha çox onluq işarə yuvarlaqlaşdırılmır, rədd edilir. `1,200` kimi dəyər də rədd edilir, çünki həm 1200, həm də 1.2 demək ola bilər: `1200` və ya `1,20` yazın. XLSX-də rəqəm xanası saxladığı rəqəm kimi oxunur. Boş xana heç nəyi dəyişmir, qiyməti olmayan sətir nəzərə alınmır.
- **Ya hamısı, ya heç nə:** naməlum kod, silinməyə işarələnmiş məhsul, iki sətirdə eyni məhsul və ya səhv qiymət olduqda heç nə saxlanılmır. Ekranda səhv sətirlər hər birinin səbəbi ilə göstərilir (ilk 100-ü).
- **Qaralamanın** tarixi bu gündür. `catalog.prices.post` icazəsi olan üzv onu təsdiqləyənə qədər heç bir qiymət dəyişmir. **Sıfır qiymətləri yazma** seçimi işarəli olduqda (əvvəldən işarəlidir) fayldakı 0 yazılmır.
- **Eyni faylı iki dəfə yükləmək iki qaralama yaradır.** Artıq olanı silin. Yükləməyə serverdən cavab gəlməsə, yenidən yükləməzdən əvvəl siyahıya baxın: qaralama artıq orada ola bilər.
- **Elektron cədvəldə XLSX faylı ilə işləyin.** Orada açılıb saxlanan CSV faylında kodun əvvəlindəki sıfırlar itə bilər.
- **Limitlər:** bir faylda 2 MB, 5 000 məhsul, 20 000 qiymət və qiyməti olan 20 qiymət növü.
- Başqa şirkət də faylı yükləyə bilər, əgər onda eyni məhsul kodları və eyni adlı qiymət növləri varsa.
- **Qiymət növlərinin adları:** eyni adlı iki qiymət növü fayldan yüklənə bilməz. Onların sütunlarını yüklədiyiniz fayldan silin və həmin qiymətləri ekranda təyin edin. Adı məhz `Kod` olan qiymət növü hər faylın rədd edilməsinə səbəb olur, adı məhz `Ad` olan isə faylda `Ad` sütunu olduqda.

## Satış hansı qiyməti götürür

| Sənəd | Qiymət haradan gəlir |
|---|---|
| Müştəri sifarişi | Məhsul seçiləndə seçilmiş qiymət növündən; üzərindən yazmaq olar |
| Əl ilə daxil edilən satış qaiməsi | Məhsul seçiləndə seçilmiş qiymət növündən; üzərindən yazmaq olar |
| Sifarişdən yaradılan qaimə | Sifarişin qiymətləri |
| Kredit qaiməsi | Qaimədəki qiymət, qiymət azaldılmasında isə yazdığınız yeni qiymət |

Sətirlərdəki qiymətlər ƏDV-sizdir. Endirim (%) sətirdə ayrıca daxil edilir.

## Tez-tez görünən mesajlar

| Mesaj | Nə etməli |
|---|---|
| "Qiymət növü yoxdur. Əvvəlcə Qiymət növləri bölməsində yaradın." | Şirkət üçün standart qiymət növləri yaradıla bilməyib. Serverin növbəti işə salınması onları yaradır; ya da Admindən [qiymət növü yaratmağı](#qiymət-növü-yaratmaq) xahiş edin. |
| "Bu gün qüvvədə olan qiymət yoxdur." | Bugünkü və ya əvvəlki tarixli qiymət əlavə edin. |

## Əlaqəli səhifələr

- [products.md](products.md), [sales-documents.md](sales-documents.md), [not-yet-on-screen.md](not-yet-on-screen.md)
