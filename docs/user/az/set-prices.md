# Qiymətlərin təyin edilməsi

## Məqsəd

Məhsulun qiyməti harada daxil edilir və satış hansı qiyməti götürür.

## Qısa cavab

- Bir məhsulun bir qiyməti: **məhsul kartında**, **Qiymətlər** blokunda daxil edilir.
- Çoxlu məhsul və ya qiymət növü birdən: [qiymət təyini sənədi](#qiymət-təyini-sənədi).
- Satış sifarişi və ya qaiməsi məhsul seçiləndə qiyməti seçilmiş qiymət növündən götürür ([sifariş və qaimədə qiymət növü](sales-documents.md#sifariş-və-qaimədə-qiymət-növü)). Üstündən yalnız Administrator, **Qiymət redaktoru** rolu olan və ya satış limiti olan istifadəçi başqa qiymət yaza bilər.

## İlkin şərtlər

- Yadda saxlanılmış məhsul ([məhsullar](products.md)).
- Kartda qiyməti saxlamaq və ya qiymət sənədini təsdiqləmək üçün `catalog.prices.post` lazımdır (ilkin rollardan yalnız Administrator). Mühasib, Anbar və Satış rolları qiymətləri görür, amma server onların dəyişikliyini rədd edir. Qiymət bu gündən (şirkətin tarixi ilə) əvvəl başlaya bilməz, şirkət keçmiş tarixlərə icazə verməyibsə.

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

Azərbaycandakı şirkətin bu versiyadan əvvəl **Maya** adlı əsas siyahısı varsa, o, hər kəsin gördüyü adi siyahı kimi qalır və maya dəyəri üçün **Maya 2** adlı ayrı siyahı əlavə olunur (əvvəlki versiyada əlavə olunubsa, onun adı da **Maya** ola bilər). Administrator maya qiymətlərini yeni siyahıya keçirməlidir.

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
- Eyni qiymət növü və eyni tarix üçün yenidən saxlamaq kartda qoyulmuş qiyməti əvəz edir. Təsdiqlənmiş [qiymət təyini sənədinin](#qiymət-təyini-sənədi) qoyduğu qiymət əvəz olunmur: mesaj sənədi göstərir, əvvəlcə onun təsdiqini ləğv edin.
- Qiyməti silmək düyməsi yoxdur. [Qiymət təyini sənədinin](#qiymət-təyini-sənədi) təsdiqini ləğv edəndə onun yazdığı qiymətlər götürülür.

### Qiymət tarixçəsi

Qiymətlərin altında **Qiymət tarixçəsi** məhsula qoyulmuş bütün qiymətləri göstərir, ən yeni başlama tarixi əvvəldə: başlama tarixi, **Təsdiq vaxtı**, sənəd (açmaq üçün nömrəsinə basın) və ya **Məhsul kartı**, hər qiymət növü üzrə qiymət və **Təsdiqlədi**.

- **qüvvədə olan** yazısı bu gün keçərli olan qiymətin altındadır.
- Təsdiqi ləğv edilmiş sənəd siyahıda solğun və **Ləğv edilib** işarəsi ilə qalır.
- Bu versiyadan əvvəl kartda qoyulmuş qiymətin vaxtı və müəllifi yoxdur və hər başlama tarixi üzrə yalnız son qiymət məlumdur. Maya qiymətlərinin tarixçəsi üçün `inventory.cost.read` lazımdır.

## Qiymət təyini sənədi

Bu sənəd bir dəfəyə çoxlu məhsul və qiymət növü üçün yeni qiymət təyin edir. Təsdiqlənənə qədər heç nə dəyişmir. Menyu bəndi `catalog.write` tələb edir (ilkin rollardan Administrator, Mühasib, Anbar). Təsdiqləmək və təsdiqi ləğv etmək üçün `catalog.prices.post` lazımdır (ilkin rollardan Administrator).

### Sənədlərin siyahısı

**Satış > Qiymətlərin təyin edilməsi** bəndini açın. Siyahıda **Nömrə**, **Tarix**, **Qiymət növləri** (sayı), **Məhsul sayı**, **Daxil edən** və **Şərh** görünür. Siyahı keçən rübün ilk günündən, son tarix olmadan açılır, ona görə qabaqcadan tarix qoyulmuş sənəd də görünür; başqa sənədləri görmək üçün dövrü və ya **Vəziyyət** seçimini dəyişin. Qaralamanın hələ nömrəsi yoxdur. Sənəd öz pəncərəsində açılır: siyahıdan, yeni, kopyalanmış və ya fayldan yüklənmiş olanda, başqa sənəddəki və ya məhsul kartındakı keçiddən (bax [naviqasiya](navigation.md); `PriceSetting.tsx`, `PriceSetting.test.tsx`).

### Sənəd yaratmaq

1. **Yarat** basın. Tarix bu gündür. Qiymət növləriniz artıq sütun kimi gəlir (ən çox 20), maya siyahısından (**Maya**) başqa. Bir boş sətir var.
2. **Tarix** təyin edin. Yeni qiymətlər bu gündən hesablanır.
3. Sütunları seçin. Qiymət növünün üstündəki **×** onun sütununu və orada yazılmış qiymətləri çıxarır. **Qiymət növü əlavə et** onu geri qoyur (burada maya qiyməti yazmaq istəyəndə maya siyahısını da); `catalog.prices.post` varsa, **Yeni növ…** da yaratmaq olur.
4. Hər sətirdə məhsul seçin. Hər qiymət növü üzrə **Cari** (sənədin tarixinə qüvvədə olan qiymət) və **Yeni** görünür.
5. Yeni qiymətləri ƏDV-siz yazın, ən çox 4 onluq rəqəm. Boş xana heç nəyi dəyişmir. **Enter** və ya **↓** növbəti sətirdə həmin qiymət növünün xanasına, **↑** isə əvvəlki sətrə keçir. Məhsul yalnız bir sətirdə ola bilər.
6. **Sıfır qiymətləri yazma** əvvəldən işarəlidir: yazılan 0 onda yazılmır. 0 qiymət təyin etmək üçün işarəni götürün.
7. Qaralama saxlamaq üçün **Yadda saxla**, ya da **Təsdiqlə** / **Təsdiqlə və bağla** basın. Yazdıqlarınız saxlanılır, qiymətlər yoxlanılır, sonra sizdən razılıq istənilir. **Bəli** basandan sonra qiymətlər yazılır və sənədə nömrə verilir. **Xeyr** bassanız, saxlanmış qaralama qalır.

#### Sənəd təsdiqlənməyəndə

Səhv varsa, heç nə yazılmır və sənədin üstündəki siyahı bütün səhvləri birdən göstərir: sətir, məhsul, qiymət növü və nə etməli. Xanasına keçmək üçün sətrə basın. Düzəldilən səhv siyahıdan çıxır; sonra yenidən təsdiqləyin.

| Səhv | Nə etməli |
|---|---|
| Başqa təsdiqlənmiş sənəd eyni məhsul, qiymət növü və tarix üçün qiyməti artıq qoyub | Xananı boşaldın və ya sətri çıxarın, ya da göstərilən sənədi açıb təsdiqini ləğv edin |
| Məhsul silinməyə işarələnib | Sətri çıxarın və ya məhsuldan işarəni götürün |
| Qiymət düzgün deyil | 0-dan başlayaraq, ən çox 4 onluq rəqəmlə qiymət yazın |
| Qiymət növü şirkətin valyutasında deyil | Qiymət növünü sənəddən çıxarın |
| Tarix bu gündən əvvəldir | Bu günü və ya sonrakı tarixi seçin ([keçmiş tarixlər](#keçmiş-tarixlər)) |

#### Təsdiqdən əvvəl xəbərdarlıqlar

Sual iki xəbərdarlıq göstərə bilər. Onlar sizi dayandırmır: düzəltmək üçün sətrə basın, belə saxlamaq üçün **Bəli** basın.

- **Maya dəyərindən aşağı qiymət**: **Satış** və ya **Topdan** qiyməti **Maya** qiymətindən aşağıdır. Bunu yalnız `inventory.cost.read` icazəsi olanlar görür.
- **Topdan qiymət satış qiymətindən bahadır**: **Topdan** qiyməti **Satış** qiymətindən yuxarıdır.

Sənədin təyin etmədiyi qiymət sənədin tarixinə qiymət növlərindən götürülür və **qüvvədə olan** kimi işarələnir. Qiymətləri yoxlamaq alınmayıbsa, sual bunu deyir; **Yenidən yoxla** basın və ya xəbərdarlıqsız təsdiqləyin.

### Sətirləri doldurmaq

**Doldur** məhsulları sizin yerinizə əlavə edir. Artıq sətirdə olan məhsulu təkrar əlavə etmir.

| Seçim | Nə edir |
|---|---|
| **Məhsul qrupu üzrə** | Qrupun və alt qruplarının məhsullarını əlavə edir |
| **Bütün məhsullar** | Bütün məhsulları əlavə edir |
| **Qiyməti olmayan məhsullar** | Seçdiyiniz qiymət növündə sənədin tarixinə qiyməti olmayan məhsulları əlavə edir |
| **Başqa qiymət növündən köçür** | Başqa qiymət növünün seçdiyiniz tarixə olan qiymətlərini bir sütuna yazır. **Yazılmış qiymətləri saxla** əvvəldən işarəlidir |

Silinməyə işarələnmiş məhsullar əlavə olunmur.

### Uzun sənəd

- Sətirlər 100-100 göstərilir, telefonda 50-50. "1–100 / 5 000" yanındakı **‹** və **›** səhifəni dəyişir: cədvəlin altında, kompüterdə üstündə də. Enter və ox düymələri növbəti və ya əvvəlki səhifəyə keçir; **Ins** sətir əlavə edib sonuncu səhifəni açır.
- **Sənəddə axtar: ad və ya kod** uyğun gələn sətirləri saxlayır, Azərbaycan hərfləri olmadan yazılanda da. Məhsulu seçilməmiş sətir qalır. Escape qutunu boşaldır.
- Sətrin sənəddəki nömrəsi hər səhifədə və axtarışda eyni qalır. **Yadda saxla**, təsdiq, **Doldur** və **% ilə dəyiş** həmişə bütün sənədi götürür, yalnız ekranda olanı yox. Brauzerin öz axtarışı yalnız göstərilən səhifəni görür.
- Səhvə və ya xəbərdarlığa basanda axtarış boşalır, həmin sətrin səhifəsi açılır və kursor xanaya qoyulur.
- Telefonda sətirlərin sayı, **Təsdiqlə və bağla** və **Yadda saxla** ekranın altında qalır.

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

Təsdiqlənmiş sənəddə məhsulun adı ilə **üçün növbəti qiymət** sətri və bir nömrə görünür: bu, ondan sonra təsdiqlənmiş və eyni məhsullardan birinə eyni qiymət növündə qiymət qoymuş ilk sənəddir. Açmaq üçün nömrəyə basın.

Aşağıdakı hallarda ləğv rədd edilir və heç nə dəyişmir:

- sənədin qiymətlərindən biri sonradan eyni məhsul, qiymət növü və tarix üçün başqa sənədlə və ya məhsul kartında dəyişdirilib. Ekran həmin qiymətləri göstərir;
- təsdiqlənmiş satış qaiməsi bu sənəddən qiymət götürüb. Ekran görməyə icazəniz olan qaimələri (ən çox 200) göstərir və qalanların sayını yazır.

### Keçmiş tarixlər

Susmaya görə qiymət bu gündən əvvəl başlaya bilməz (gün şirkətin saat qurşağı ilə hesablanır). Keçmiş tarixli qaralamanı saxlamaq olar, amma təsdiqləmək olmur. **Bu günə dəyiş** bu günün tarixini qoyur. Administrator **Tənzimləmələr > Şirkət** bölməsinin **Qiymətlər** tabında **Keçmiş tarixlə qiymət təyininə icazə ver** seçimini yandıra bilər.

### Bilmək yaxşıdır

- Qiymət sənədi jurnala heç nə yazmır, ona görə **Dövr bu tarixədək bağlıdır** onu dayandırmır: keçmiş tarixlərə icazə verilibsə, sənəd bağlı ayın tarixi ilə ola bilər və həmin qiymət növü ilə müqayisədə **Məhsul üzrə gəlir** həmin tarixdən növbəti qiymətə qədərki satışlar üzrə dəyişir.
- Maya dəyərini görmək icazəsi olmayan üzv **Maya** sütununu görmür. Saxlayanda oradakı qiymətlər qalır. Belə üzv həmin sütunu olan sənədi təsdiqləyə və ya təsdiqini ləğv edə bilməz. Belə üzvün köçürdüyü qaralamada **Maya** sütunu olmur.
- Qaralama sizdə açıq olarkən başqası onu dəyişibsə, təsdiqlənmir. Son halını yoxlayıb yenidən təsdiqləyin.

## İnterfeysdə necə yoxlamaq olar

Bu addımlar koda və testlərə (`ProductPrices.test.tsx`, `PriceSetting.test.tsx`) əsaslanır. Brauzerdə icra edilməyib. `catalog.prices.post` və `inventory.cost.read` olan Administrator ilə işləyin.

**Qiymət tarixçəsi**

1. **Satış > Məhsullar** bəndini və qiyməti olan məhsulu açın. **Qiymətlər** blokunun altında **Qiymət tarixçəsi (n)** məhsulun qiymətlərini göstərir. Qiyməti olmayan məhsulda tarixçə görünmür.
2. **Satış > Qiymətlərin təyin edilməsi** bəndini açın, **Yarat** basın, bu günün tarixini saxlayın, həmin məhsulu seçin və yeni **Satış** qiyməti yazın. **Təsdiqlə**, sonra **Bəli** basın.
3. Məhsulu yenidən açın. **Gözlənilən nəticə:** birinci sətir yeni sənədin sətridir: başlama tarixi, **Təsdiq vaxtı**, sənədin nömrəsi düymə kimi, hər qiymət növü üzrə qiymət və **Təsdiqlədi** altında sizin adınız. **qüvvədə olan** yazısı bu gün keçərli olan qiymətin altındadır.
4. Nömrəyə basın. **Gözlənilən nəticə:** sənəd öz pəncərəsində açılır.
5. Sənədin təsdiqini ləğv edin. **Gözlənilən nəticə:** onun sətri solğun və **Ləğv edilib** işarəsi ilə qalır; əvvəlki qiymət yenidən **qüvvədə olan** olur.

**Təsdiqlənməyən qiymət sənədi**

1. Artıq təsdiqlənmiş sənəddəki ilə eyni məhsul, eyni qiymət növü və eyni tarix üçün qaralama düzəldin və həmin xanaya qiymət yazın. Həmin tarixə qiyməti olmayan ikinci bir məhsul da əlavə edib onun qiymətini yazın. **Təsdiqlə** basın.
2. **Gözlənilən nəticə:** sual verilmir. Sənədin üstündə "Sənəd təsdiqlənmədi. Heç nə yazılmadı. Səhvlər: 1", sonra sətir, məhsul, qiymət növü və "Satış qiyməti … tarixinə artıq qoyulub, … (nömrə)" və nə etməli yazılır.
3. Səhvə basın. **Gözlənilən nəticə:** kursor həmin xanaya keçir. Xananı təmizləyib yenidən **Təsdiqlə** basın: sual gəlir.

**Xəbərdarlıq**

1. Qaralamada **Satış** qiymətini **Maya** qiymətindən aşağı yazın və **Təsdiqlə** basın.
2. **Gözlənilən nəticə:** sual sətirlə birlikdə **Maya dəyərindən aşağı qiymət** göstərir. Düzəltmək üçün sətrə basın, ya da belə saxlamaq üçün **Bəli**. `inventory.cost.read` olmayan üzv belə xəbərdarlıq görmür.

## Qiymət faylı

Bugünkü qiymətləri fayl kimi çıxarmaq, yeni qiymətləri doldurmaq və faylı bir qaralama [Qiymət təyini](#qiymət-təyini-sənədi) sənədi kimi geri yükləmək olar. Hər ikisi qiymət təyini sənədlərinin siyahısı ekranındadır:

1. **Bugünkü qiymətlər** yazısının yanında **XLSX** və ya **CSV** düyməsini basıb faylı yükləyib götürün.
2. Faylda yeni qiymətləri doldurun.
3. **Fayldan yüklə** düyməsini basın, faylı seçin və **Yüklə** düyməsini basın.
4. Qaralama açılır. Onu yoxlayın, sonra təsdiqləyin.

Eyni işi API ilə də görmək olar ([API əlavəsi](api-appendix.md#qiymət-faylı)).

- **Kim:** faylı serverdən götürmək üçün `catalog.read` və `reporting.export` lazımdır (başlanğıc rollar: Administrator və Mühasib). Faylı yükləmək üçün `catalog.read` və `catalog.write` lazımdır (Administrator, Mühasib, Anbar).
- **Sütunlar:** `Kod` (məhsulun kodu), oxunmayan opsional `Ad` və hər qiymət növü üçün bir sütun, sütunun adı qiymət növünün adıdır. İlk ikisi "Malın kodu" və "Adı" kimi işlək adlarla da oxunur, əgər heç bir qiymət növü belə adlanmırsa. Faylda başqa sütun adı varsa, pəncərə [hansı sütun nədir](products.md#hansı-sütun-nədir) deyə soruşur: hər sütun üçün kodu, qiymət növünü və ya **Yüklənmir** seçin (ən azı bir qiymət növü olmalıdır) və yenə **Yüklə** basın. Sütun adlarından yuxarıdakı başlıq və yekun sətri yüklənmir; bunu necə dəyişməyi həmin bölmə izah edir. Seçdikləriniz fayl yüklənəndə yadda saxlanır. Qiymət faylı yoxlanmadan yüklənir, ona görə yadda qalan seçim səhvdirsə, **Yüklə** düyməsindən əvvəl **Sütunları dəyiş** basın.
- **Yüklənən faylda** silinməyə işarələnməmiş bütün məhsullar bu gün qüvvədə olan qiyməti ilə olur. Boş xana o deməkdir ki, məhsulun həmin növ üzrə qiyməti yoxdur. **Maya** sütunu yalnız `inventory.cost.read` icazəsi olan üzvlər üçün olur.
- **Yeni qiymətlər** ƏDV-sizdir, 4-ə qədər onluq işarə ilə, nöqtə və ya vergüllə yazılır. Daha çox onluq işarə yuvarlaqlaşdırılmır, rədd edilir. `1,200` və ya `1.200` kimi dəyər də rədd edilir, çünki həm 1200, həm də 1.2 demək ola bilər: `1200` və ya `1,20` yazın. XLSX-də rəqəm xanası saxladığı rəqəm kimi oxunur. Boş xana heç nəyi dəyişmir, qiyməti olmayan sətir nəzərə alınmır.
- **Ya hamısı, ya heç nə:** naməlum kod, silinməyə işarələnmiş məhsul, iki sətirdə eyni məhsul və ya səhv qiymət olduqda heç nə saxlanılmır. Ekranda səhv sətirlər göstərilir (ilk 100-ü): sətrin nömrəsi, məhsulun kodu və adı, hər səhv üçün isə sütun (faylınızdakı başlığı ilə) və səbəb.
- **Qaralamanın** tarixi bu gündür. `catalog.prices.post` icazəsi olan üzv onu təsdiqləyənə qədər heç bir qiymət dəyişmir. **Sıfır qiymətləri yazma** seçimi işarəli olduqda (əvvəldən işarəlidir) fayldakı 0 yazılmır.
- **Böyük kataloqun nümunəsi hissələrlə verilir.** Məhsul bütün qiymətləri dolu bir sənədə sığmayacaq qədər çoxdursa (5 000 məhsul; qiymət növü 4-dən çox olanda daha az), **Fayldan yüklə** pəncərəsi bir nümunə əvəzinə **Nümunə, fayl 1/2** və sonrakıları göstərir. Hər hissə olduğu kimi geri yüklənir və ayrıca qaralama yaradır. **Bugünkü qiymətlər** yenə bütün məhsulları bir faylda verir.
- **Eyni faylı iki dəfə yükləmək iki qaralama yaradır.** Artıq olanı silin. Yükləməyə serverdən cavab gəlməsə, yenidən yükləməzdən əvvəl siyahıya baxın: qaralama artıq orada ola bilər.
- **Elektron cədvəldə XLSX faylı ilə işləyin.** Orada açılıb saxlanan CSV faylında kodun əvvəlindəki sıfırlar itə bilər. Belə sətir rədd edilir və səbəbdə hansı kod ola biləcəyi yazılır: "Bəlkə bu koddur: 00001."
- **Limitlər:** bir faylda 2 MB, 5 000 məhsul, 20 000 qiymət və qiyməti olan 20 qiymət növü.
- **Daha böyük fayl:** heç nə yüklənmir; mesaj faylda neçə qiymət, sətir və qiymət sütunu olduğunu və bir faylın nə qədər götürdüyünü yazır. Məsələn, 5 000 məhsul və 10 qiymət növü 50 000 qiymət edir: onu hər birində ən çox 2 000 sətir, yaxud `Kod` sütunundan əlavə ən çox 4 qiymət sütunu olan fayllara bölün. Onları bir-bir yükləyin; hər fayldan ayrıca qaralama yaranır.
- Başqa şirkət də faylı yükləyə bilər, əgər onda eyni məhsul kodları və eyni adlı qiymət növləri varsa.
- **Qiymət növlərinin adları:** eyni adlı iki qiymət növü fayldan yüklənə bilməz. Onların sütunlarını yüklədiyiniz fayldan silin və həmin qiymətləri ekranda təyin edin. Adı məhz `Kod` olan qiymət növü hər faylın rədd edilməsinə səbəb olur, adı məhz `Ad` olan isə faylda `Ad` sütunu olduqda.

## Satış hansı qiyməti götürür

| Sənəd | Qiymət haradan gəlir |
|---|---|
| Müştəri sifarişi | Məhsul seçiləndə seçilmiş qiymət növündən; üzərindən Administrator, **Qiymət redaktoru** və ya satış limiti olan istifadəçi yaza bilər |
| Əl ilə daxil edilən satış qaiməsi | Məhsul seçiləndə seçilmiş qiymət növündən; üzərindən Administrator, **Qiymət redaktoru** və ya satış limiti olan istifadəçi yaza bilər |
| Sifarişdən yaradılan qaimə | Sifarişin qiymətləri |
| Kredit qaiməsi | Qaimədəki qiymət, qiymət azaldılmasında isə yazdığınız yeni qiymət |

Sətirlərdəki qiymətlər ƏDV-sizdir. Endirim (%) sətirdə ayrıca daxil edilir.

## Tez-tez görünən mesajlar

| Mesaj | Nə etməli |
|---|---|
| "Qiymət növü yoxdur. Əvvəlcə Qiymət növləri bölməsində yaradın." | Şirkət üçün standart qiymət növləri yaradıla bilməyib. Serverin növbəti işə salınması onları yaradır; ya da Admindən [qiymət növü yaratmağı](#qiymət-növü-yaratmaq) xahiş edin. |
| "Bu gün qüvvədə olan qiymət yoxdur." | Bugünkü və ya əvvəlki tarixli qiymət əlavə edin. |
| "… Satış qiyməti … tarixinə artıq qoyulub, …" | Təsdiqlənmiş sənəd eyni məhsul, qiymət növü və tarix üçün qiymət qoyub. Sənədi nömrəsi ilə açıb [təsdiqini ləğv edin](#təsdiqi-ləğv-etmək) və ya başqa tarix seçin. |

## Əlaqəli səhifələr

- [products.md](products.md), [sales-documents.md](sales-documents.md), [not-yet-on-screen.md](not-yet-on-screen.md)
