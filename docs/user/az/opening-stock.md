# İlkin qalıqlar

> Bu səhifədəki ekran mətnləri işləyən ekrandan yox, koddan və onun testlərindən oxunub.

## Məqsəd

Şirkət ErpCore-dan istifadəyə başlamazdan əvvəl anbarda olan malları daxil etmək: hər mağaza və ya anbar üzrə miqdar və vahidin maya dəyəri, onun ErpCore-da ilk gününün əvvəlinə.

Belə mallar üçün mədaxil yox, bu sənəd istifadə olunur. Mədaxil onların dəyərini təchizatçıya borc kimi yazır. İlkin qalıq sənədi borc yaratmır.

## Mağazanın ilk günü

Hər mağaza və anbar öz günündə başlayır: bu, onun ErpCore-da **ilk günüdür**. Bir gün əvvəl axşam sayın. Sonra ilk gün, satışdan əvvəl, həmin günün tarixi ilə [faylı](#fayldan-yükləmək) yükləyin (və ya [sənədi ekranda daxil edin](#ilkin-qalığı-ekranda-daxil-etmək)). Tarix günün **əvvəlini** bildirir. Bu gündən sonra ola bilməz.

- **Fayl** istənilən gün, mal hərəkət etdikdən sonra da yüklənir. O, yalnız faylda olub uçotda olmayanı yazır.
- **Ekranda yazılan** sənəd məhsulun həmin anbarda hər hansı anbar hərəkəti varsa (ləğv edilmiş mədaxil və ləğv edilmiş ilkin qalıq sənədi sayılmır) rədd edilir və belə məhsulların hamısının adı göstərilir (`inventory.opening_stock_moved`, `StockPostingService`, `OpeningStockTests` testləri). Belə məhsul üçün fayldan istifadə edin. Tarixdən əvvəl mağazaya göndərilib həmin tarixədək qəbul edilməyən mal olan məhsul da rədd edilir (`inventory.opening_stock_not_received`).
- **Qəbulu təsdiqləmək tələb olunsun** seçimi yandırılmayıbsa, yerdəyişmə bir addımda təsdiqlənir: mal göndərildiyi gündən mağazanın uçotundadır. Hələ yolda olan mal uçotda olar, faylda olmaz və yükləmə mağazaya az yazar. Saymazdan əvvəl malın çatmasını gözləyin.
- Yerdəyişmələri baş verdiyi gün daxil edin. Əslində köçürülüb, amma daxil edilməyən mal iki dəfə sayılır.
- Yerdəyişmə iki addımda (göndərilmə və qəbul, bax [yolda olan mallar](goods-on-the-way.md)) aparılanda, mal çatan gün, mağazanın öz sayımından əvvəl də, qəbulu təsdiq edin. İlk gündən əvvəl mağazaya göndərilib həmin tarixədək qəbul edilməyən mal olan məhsul fayldan yazılmır, ekranda yazılan sənəd də onu rədd edir.
- Bütün mağazalar başlayana qədər **Anbar qalığının mənfiyə düşməsinə icazə ver** söndürülü qalsın.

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
3. **Tarix** yazın: mağazanın ilk günü. Sahə boş açılır və tarix yazılmadan heç nə təsdiqlənmir. Bu gündən sonra və 2000-ci ildən əvvəl ola bilməz. Nömrə təsdiqləmə zamanı verilir.
4. **Anbar** seçin. Hər sənəd bir anbar üçündür.
5. Hər sətirdə **Məhsul** seçin, **Miqdar** və **Vahidin maya dəyəri (ƏDV-siz)** daxil edin (şirkətin əsas valyutasında). Hər ikisi sıfırdan böyük olmalı, ən çox 4 onluq rəqəm ola bilər. Hər məhsul bir dəfə yazılır; seriya üzrə uçota alınan məhsul isə hər seriyası üçün bir dəfə. Sənəddə ən çox 500 sətir olur. Forma hər sətrin **Ümumi maya dəyərini** və aşağıda sənədin **Ümumi maya dəyərini** göstərir; onu köhnə uçotunuzla tutuşdurun. ƏDV ödəyicisi olmayan şirkətdə bu xana **Vahidin qiyməti (ödədiyiniz)** adlanır: ödədiyiniz qiyməti olduğu kimi yazın.
6. **Təsdiqlə və bağla** (əsas düymə) və ya **Təsdiqlə** basın. Pəncərə sual verir: "Sənəd anbar və mühasibat uçotunda dərhal əks etdiriləcək. Onu dəyişmək olmur. Səhv olarsa, məhsullar sonradan hərəkət etməyibsə və inventarizasiya edilməyibsə, sənədi ləğv edib yenidən daxil etmək olar." **Bəli** seçin. **Təsdiqlə və bağla** sonra siyahıya qayıdır.
7. Təsdiqlənmiş sənəd dəyişdirilmir ("Təsdiqlənmiş sənəd dəyişdirilə bilməz. Səhv varsa, məhsullar sonradan hərəkət etməyibsə və inventarizasiya edilməyibsə, sənədi ləğv edib yenidən daxil edin."). **Hərəkətlər** onun anbar hərəkətlərini açır.

Saxlanılan qaralama yoxdur: server saxlamır (`StockPostingForm.tsx` kod şərhi). Sətir yanlışdırsa, forma onu sadalayır; məhsulun həmin anbarda artıq hərəkəti varsa, ekran "Sənəd təsdiqlənmədi, heç nə yazılmadı. Bu məhsulların bu anbarda artıq hərəkəti var:" yazır, hər sətri göstərir və "İlkin qalıq yalnız hərəkəti olmayan məhsula daxil edilir. Bu sətirləri silin." deyir, **Anbar hərəkətlərinə baxın** keçidi ilə.

Yazdıqlarınız təsdiqlənənədək bu cihazda saxlanılır. Səhifə yenilənsə, vərəq bağlansa və ya sessiya bitsə, başlanğıc ekranı və yeni boş ilkin qalıq forması **Yarımçıq ilkin qalıqlar** zolağını **Davam et** və **Sil** düymələri ilə göstərir. O, digər cihazlarınızda yoxdur və başqa adam onu görmür. **Bağla** (əvvəlcə soruşulur) və sistemdən çıxış onu silir; 30 gün dəyişiklik olmasa, atılır.

Yeni **Mədaxil** formasında əvvəldən anbarda olan mallar üçün bura işarə edən göstəriş var: "Əvvəldən anbarda olan mallar üçün İlkin qalıqlar sənədindən istifadə edin. Mədaxil həmin mallara görə təchizatçıya borc yazır." `inventory.opening` icazəsi olmayanlar eyni göstərişi keçidsiz görür.

Mənbə: `navigation.ts`, `StockPostingForm.tsx`, `OpeningDocument.tsx`, `StockDocuments.tsx`, `locales/az.json` (`openingStock.*`); testlər `openingStock.test.tsx`. Azərbaycan mətnini ana dilində oxuyan yoxlamayıb.

## Fayldan yükləmək

Məhsul çoxdursa, sənədləri əl ilə yazmaq əvəzinə faylı yükləyin. `inventory.opening` icazəsi lazımdır. Məhsullar əvvəlcədən yaradılmış olmalıdır. Anbar da lazımdır; ilk anbarı elə bu səhifədə yaratmaq olar.

1. **Anbar > Sənədlər > İlkin qalıqlar** açın və **Fayldan yüklə** basın.
   - Şirkətin aktiv anbarı yoxdursa, səhifə bunu yazır. **“Əsas anbar” yarat (kod A-001)** bir basışla anbar yaradır: o, mağazadır, kodu şirkətin kod qaydası ilə verilir (qayda söndürülübsə, **ANB-1** və ya növbəti boş ANB nömrəsi). Bunun üçün anbar yaratmaq icazəsi lazımdır; yoxdursa, səhifə kimdən xahiş etməli olduğunuzu yazır.
2. Şablonu götürün. Məhsul və anbar varsa, **Doldurulmuş şablonu endir** hər aktiv məhsul üçün sətri olan fayl verir: anbar kodu, məhsul kodu, ad və vahid yazılıb; maya qiymət siyahısında dəyəri varsa və maya dəyərini görmək icazəniz varsa, o da. Miqdarı və boş qalan maya dəyərini yazın. Anbar bir neçədirsə, əvvəlcə anbarı seçin. Bir faylda 2000 məhsul olur; daha çoxdursa, hər fayl üçün ayrıca düymə çıxır və hər fayl ayrıca yüklənir. **Boş şablonu endir** (dolduracaq bir şey yoxdursa, **Şablonu endir**) isə **Anbar**, **Kod**, **Miqdar**, **Maya dəyəri (ƏDV-siz)** və **Ad** sütunları olan Excel faylıdır; ayrıca vərəq onları izah edir. Bir sətir bir anbardakı bir məhsuldur. **Anbar** artıq olan anbarın kodu və ya adıdır, **Kod** isə artıq olan məhsulun kodudur. **Ad** yalnız sizin oxumağınız üçündür. Başqa proqramın faylında "Malın kodu", "Qalıq", "Say" kimi işlək adlar da oxunur. "Alış qiyməti" sütunu maya dəyəri sayılmır, çünki içində ƏDV ola bilər. Şirkətdə [seriya uçotu](series.md) yandırılıbsa, şablonda **Seriya** sütunu da olur: seriya üzrə uçota alınan məhsulda bir sətir onun bir seriyasıdır, başqa məhsullarda sütun boş qalır. ƏDV ödəyicisi olmayan şirkətin şablonunda qiymət sütunu **Vahidin qiyməti (ödədiyiniz)** adlanır.
3. Doldurun. `.xlsx` və ya UTF-8 `.csv` faylı qəbul edilir. Bir faylda ən çox 2000 sətir və 2 MB ola bilər. Daha çoxdursa, ondan sonra növbəti faylı yükləyin. `1.250` və ya `1,250` kimi maya dəyəri rədd edilir, çünki həm 1250, həm də 1.25 demək ola bilər: `1250` və ya `1,25` yazın. Miqdar belə yazıla bilər, XLSX-də rəqəm xanası isə saxladığı rəqəm kimi oxunur.
4. **Tarix** yazın: mağazanın ilk günü, bütün fayl üçün eynidir. Sahə boş açılır və tarix yazılmadan fayl yoxlanılmır və yüklənmir. Bu gündən sonrakı tarix rədd edilir: "Bu, mağazanın ilk günüdür: faylı həmin gün yükləyin."
5. **Fayl seç** basın. Fayl dərhal yoxlanılır və **heç nə yazılmır**.
   - Proqram sütun adını tanımasa, [hansı sütun nədir](products.md#hansı-sütun-nədir) deyə soruşur; yoxlamanın üstündəki **Sütunları dəyiş** eyni cədvəli açır. Orada seçdikləriniz növbəti ilkin qalıq faylı üçün yadda qalır. Yalnız bir istisna var: şirkət seriya uçotu aparmayanda proqramın tanımadığı və yükləmədiyiniz sütun yadda saxlanmır, yenidən soruşulur ki, seriyalar açılandan sonra partiya sütunu itməsin. Sütun adlarından yuxarıdakı başlıq və yekun sətri yüklənmir, yoxlama onları göstərir. Anbar sütunu olmayan fayl bir anbara aiddir: onu cədvəlin altında seçin. Sonra **Yoxla (sətir sayı: n)** basın.
6. Yoxlamanın nəticəsini oxuyun:
   - **Anbar** sütununa anbarın kodu və ya adı yazılır; kod addan üstün tutulur. Başqa söz yazılıbsa, sətir səhv sayılır və səhvdə olan kodlar göstərilir. İki anbarın eyni adı olarsa, bu da səhvdir: kodu yazın. Faylın anbar sütununda proqramın tanımadığı bir söz yazılıbsa və şirkətdə bir anbar varsa, cəmlərdən yuxarıdakı **Bütün sətirlər üçün … anbarını götür** bütün faylı faylın anbar sütunu olmadan həmin anbar üçün yenidən yoxlayır.
   - Cədvəl proqramı kodun əvvəlindəki sıfırları silibsə, sətir səhv sayılır və səbəbdə hansı kod ola biləcəyi yazılır: "Bəlkə bu koddur: 00001." Kodu faylda sıfırları ilə yazın.
   - Xülasə sətirləri sayır: yüklənəcək, artıq uçotda olan, qalıq olmayan, yazılmayacaq və səhvi olan. 4-dən çox onluq rəqəmi olan ədədlər yuvarlaqlaşdırılır, belə sətirlər də sayılır.
   - Yükləmənin yaradacağı seriya öz sətrində **yeni seriya** nişanı ilə göstərilir. Sətirlərdən yuxarıdakı qeyd yeni seriyaları məhsul kodları ilə sadalayır, yükləmədən əvvəlki sual isə onların sayını göstərir. Yazılışını yoxlayın: səhv yazılan seriya ayrıca seriya olacaq.
   - Nə hərfi, nə də rəqəmi olan seriya, məsələn “?”, rədd edilmir. Qeyd belə sətirlərin sayını və hansı sətirlər olduğunu göstərir. Belə yüklənsə, müxtəlif partiyalar bir seriya sayılacaq: seriyanı bilirsinizsə, onu fayla yazın və faylı yenidən seçin.
   - **Anbarlar üzrə: köhnə uçotunuzla tutuşdurun** hər anbar üçün **Faylda**, **Uçotda**, **Əlavə olunacaq** və **Sonrakı hərəkət** miqdarlarını, yüklənəcək sətirləri, əlavə olunacaq maya dəyərini və artıq uçotda olan sətirləri göstərir. Səhv heç nə yoxdursa, sətirlər **Faylın sətirlərini göstər** düyməsinin altında yığılır. Fayl seçiləndən sonra izahat və şablon **Faylı necə doldurmalı, şablon** sətrinə yığılır.
   - **Faylın sətirləri** hər sətirlə nə olacağını göstərir: nəticə, dörd miqdar, vahidin maya dəyəri və fayldakı maya dəyəri. **Yalnız səhvi olan sətirləri göstər** və **Yalnız baxılmalı sətirləri göstər** qalanlarını gizlədir.
   - **Uçotda var, faylda yoxdur: sayın** uçotda olub faylda adı çəkilməyən məhsulları sadalayır. Yalnız eyni tarixli ilkin qalıqdan gələn mallar burada göstərilmir, ona görə bir anbarı bir neçə faylla yükləmək olar.
7. Sətir həmin anbarda artıq ilkin qalığı olan məhsula əlavə edə bilər; seriya ilə uçota alınan məhsulda bu, həmin seriyaya və ya seriyasız daxil edilmiş qalığa aiddir. Belə sətirdə həmin sənəd və onun tarixi göstərilir və **Yüklə** işləməzdən əvvəl **Yenidən saydım** qutusunu işarələməlisiniz. Bu, daha sonrakı tarixlə həmin siyahıdırsa, artıq satılmış mal yenidən uçota alınacaq. Tarix və ya fayl dəyişəndə işarə silinir. Sonrakı fayl yalnız əlavə edir. Eyni tarixli əvvəlki faylda məhsul və ya seriya səhv yazılıbsa, proqram bunu göstərmir və soruşmur: həmin sənəddəki mallar satılmadan və sayılmadan sənədi ləğv edin, sonra düzəldilmiş faylı yükləyin. Düzəldilmiş fayl artıq yüklənibsə və onda həmin sənəddəki məhsullardan biri varsa, səhv sənəd yalnız yeni sənəddən sonra ləğv edilir: əvvəlcə yeni sənədi, sonra səhv sənədi ləğv edin və düzəldilmiş faylı yenidən yükləyin.
8. **Yüklə** basın və təsdiq edin. Tarix bir aydan çox əvvələ düşürsə, pəncərə bunu yazır, amma tarixi rədd etmir: bunun mağazanın ilk günü olduğunu yoxlayın. Tarixdə və ya ondan sonra mal hərəkət edibsə, pəncərə neçə sətirdə olduğunu yazır: bu ədədlər faylın üstündə qalır. Onları qalanları ilə birlikdə saymısınızsa, tarix çox erkəndir. Nəsə əlavə olunan hər anbar üçün bir sənəd yaradılır: ya hamısı, ya heç biri. Fayldan yaradılan sənəddə 2000-ə qədər sətir ola bilər.
9. Ekran yaradılan sənədləri nömrələri ilə göstərir. **Növbəti faylı yüklə** yenidən başlayır. Ekranı açandan yüklənən fayllar tarixi, anbarları, sənədləri və ümumi maya dəyəri ilə sadalanır. Tarix boşdur: həmin faylın tarixini yazın və ya **Əvvəlki faylın tarixini yaz** düyməsini basın. Hələ sayılmalı olanları görmək üçün həmin faylı yenidən seçin.

Dörd miqdarın mənası:

| Sütun | Mənası |
|---|---|
| Faylda | Fayla görə tarixin əvvəlində anbarda olan |
| Uçotda | ErpCore-da həmin ana olan: tarixdən əvvəlki hərəkətlər və məhsul üçün artıq yüklənmiş bütün ilkin qalıqlar |
| Əlavə olunacaq | Fayldakından uçotdakı çıxılır, faylın maya dəyəri ilə |
| Sonrakı hərəkət | Tarixdə və ya ondan sonrakı hərəkətlər. Onlar faylın üstündə qalır |

Hər sətirlə nə olur:

| Nəticə | Mənası və nə etməli |
|---|---|
| **Əlavə olunacaq** | Fərq uçota yazılır. |
| **Artıq uçotdadır** | Uçotda eyni miqdar var, ona görə heç nə əlavə olunmur və eyni faylı yenidən yükləmək olar. Faylın maya dəyəri fərqlidirsə, uçotdakı qalır. |
| **Qalıq yoxdur, ötürülür** | Boş və ya 0 miqdar, uçotda da heç nə yoxdur. |
| Yazılmayacaq: tarixdən əvvəl bura göndərilən mal tarixədək qəbul edilməyib | Qəbul edin, sonra sayın. |
| Yazılmayacaq: uçotda fayldakından çoxdur | Sayın. Uçotda mal olduğu halda faylda 0 da bura aiddir. |
| Yazılmayacaq: həmin tarixə və ya bu günə qalıq sıfırdan aşağıdır | Sayın. |
| Yazılmayacaq: həmin tarixdə və ya ondan sonra inventarizasiya edilib | Sayın. |
| Yazılmayacaq: daha sonrakı tarixli ilkin qalığı var | Sayın. |
| Yazılmayacaq: uçotda maya dəyəri olmayan mal var | Mühasibə müraciət edin. |
| **Səhv var** | Məsələn, naməlum kod və ya əlavə olunacaq sətirdə maya dəyərinin olmaması. Bir sətirdə səhv olduqca heç nə yüklənmir: faylı düzəldin və yenidən seçin. Bir sətirdə bir neçə səhv varsa, hamısı birdən göstərilir. |

Seriya uçotunda sətir bu hallarda da səhv sayılır: seriya üzrə uçota alınan məhsulda seriya yazılmayıb; seriya üzrə uçota alınmayan məhsulda seriya yazılıb; seriya söndürülüb; adı 100 simvoldan uzundur və ya sətir keçidi, görünməyən simvol var; məhsulun eyni seriyası bir anbar üçün iki dəfə yazılıb. Seriya uçotu söndürülübsə, seriya xanalarını boş saxlayın və ya **Sütunları dəyiş** düyməsi ilə həmin sütun üçün **Yüklənmir** seçin və **Yoxla (sətir sayı: n)** basın.

Yazılmayan sətir başqalarını dayandırmır. `inventory.cost.read` icazəsi olmadan maya dəyəri göstərilmir.

Uçotdakı miqdarı fayldakına bərabər olan sətir üçün ilkin qalıq sətri yaranmır. Ona görə faylın tarixindən əvvəlki tarixli mədaxil həmin məhsul üçün yenə də qəbul edilir və mal iki dəfə sayıla bilər. Artıq sayılmış mala belə mədaxil daxil etməyin.

İlk satışdan əvvəl yekunları yoxlayın. Bir səhv sətir bütün sənədi ləğv etmək deməkdir, məhsullarından biri hərəkət edəndən və ya inventarizasiya ediləndən sonra isə sənədi ləğv etmək olmur ([Səhv sənədi ləğv etmək](#səhv-sənədi-ləğv-etmək)).

Böyük faylın yüklənməsi bir qədər çəkə bilər; ekran beş dəqiqəyədək gözləyir. Server aydın cavab verməzsə, ekran faylın yüklənib-yüklənmədiyini bilmədiyini yazır. Faylı və tarixi dəyişmədən **Yüklə** düyməsini yenidən basın: yazılanlar ikinci dəfə əlavə edilmir.

Nəticənin köhnə proqramınızdan fərqlənə biləcəyi hallar:

- Mağazaya köçürülən mal göndərən anbarın maya dəyərini saxlayır. 8-lik 4 ədəd göndərilib, fayldan 10-luq 6 ədəd əlavə edilsə, mağazada 100 yox, 92 olur.
- Mağaza başlamazdan əvvəl bir məhsuldan öz köhnə qalığından çox sata bilər. Onda köçürülən mal sayımla itki kimi çıxır, pulu isə ilkin kassa qalığı kimi daxil olur. Əslində heç bir mal çatışmır, 000 hesabı isə həmin məbləğ qədər artıq olur. ErpCore-da bunun üçün yazılış yoxdur: mühasibə bildirin.

Mənbə: `OpeningFile.tsx`, `OpeningFileTables.tsx`, `locales/az.json` (`openingFile.*`), `OpeningFileCheck.cs`, `OpeningFileReader.cs`, `OpeningStockTemplate.cs`, `StockPostingService.OpeningFile.cs`; testlər `openingFile.test.tsx`, `OpeningStockTests`. Azərbaycan mətnini ana dilində oxuyan yoxlamayıb.

## API ilə

`inventory.opening` icazəsi lazımdır.

1. `POST /api/inventory/opening-stock` çağırın, gövdə belədir:

   ```json
   { "warehouseId": "<id>", "asOf": "2026-01-01",
     "lines": [ { "productId": "<id>", "quantity": "100", "unitCost": "3.5" } ],
     "sourceKey": "istəyə bağlı mətn" }
   ```

   `asOf` məcburidir. Miqdar və vahidin maya dəyəri rəqəm yox, onluq sətirdir.
2. Cavab təsdiqlənmiş sənəddir (`201`).
3. `Idempotency-Key` başlığını göndərə bilərsiniz: eyni istifadəçinin eyni açarla təkrar sorğusu ilk cavabı qaytarır. Başqa istifadəçi həmin açarla `409 idempotency.key_used` alır.
4. Sənədi oxumaq üçün: `GET /api/inventory/documents/{id}`. `GET /api/inventory/documents?kind=opening` onların siyahısını verir.

Mənbə: `InventoryEndpoints.cs` (`/opening-stock`), `InventoryWire.cs` (`OpeningStockBody`). Ətraflı və xəta kodları: [api-appendix.md](api-appendix.md).

## Təsdiqləmə nə edir

- Sənədə `IQ/2026/0001` kimi nömrə verilir.
- Sənəd və anbar hərəkətləri sizin yazdığınız tarixi daşıyır. Fayldan yükləmədə həmin tarixdən sonra hərəkət etmiş məhsulun hərəkəti onun son hərəkətinin tarixi ilə yazılır.
- Nömrədəki il təsdiqləmə ilidir. Nümunə: 31 dekabr 2026 tarixinə olan qalıq 5 yanvar 2027-də təsdiqlənsə, nömrə `IQ/2027/0001`, tarix 31 dekabr 2026 olur.
- Həmin anbarda məhsulun qalığı və orta maya dəyəri mədaxildə olduğu kimi dəyişir.
- Sənədi dəyişmək və silmək olmur.

## Mühasibat uçotunda

Hər sətir üçün arxa planda onun anbar hərəkətinin tarixi ilə bir yazılış yaranır (seçdiyiniz tarix; fayldan yükləmədə həmin tarixdən sonra hərəkət etmiş məhsul üçün daha sonrakı tarix):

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
| Yalnız ekranda yazılan sənəd: məhsulun bu anbarda artıq hərəkəti var (ləğv edilmiş mədaxil və ilkin qalıq sənədləri sayılmır). Belə məhsulların hamısının adı göstərilir (`409 inventory.opening_stock_moved`). | Həmin sətirləri silin və onları [fayldan](#fayldan-yükləmək) yükləyin. |
| Yalnız ekranda yazılan sənəd: məhsulun malı tarixdən əvvəl bu anbara göndərilib, tarixədək qəbul edilməyib. Belə məhsulların hamısının adı göstərilir (`409 inventory.opening_stock_not_received`). | Qəbul edin, sayın, sonra bu malları qəbul edildiyi gündən sonrakı tarixli [fayldan](#fayldan-yükləmək) yükləyin. |
| Tarix bu gündən sonradır (`400 inventory.opening_date_future`) | Bu, mağazanın ilk günüdür: həmin gün daxil edin və ya yükləyin. |
| Tarix yoxdur və ya 1 yanvar 2000-dən əvvəldir (`400`, `asOf` sahəsi) | Tarixi düzəldin. |
| Tarix şirkətin dövrü bağladığı günə qədərdir və ya həmin gündür (`400 identity.period_closed`, bax: [Tənzimləmələr](settings.md#şirkət)) | Daha sonrakı tarix verin və ya dövrü bağlayan administratora müraciət edin. |
| Miqdar və ya vahidin maya dəyəri sıfır və ya mənfidir, yaxud 4-dən çox onluq rəqəmi var | Sətri düzəldin. |
| Eyni məhsul iki sətirdədir | Bir sətir saxlayın. |
| Şirkət Azərbaycanda və ya Ukraynada deyil (`400 inventory.opening_country_unsupported`) | İlkin qalıq sənədi əlçatan deyil. |
| Hesablar planı yazılışı qəbul edə bilmir: 000 kodu başqa hesab üçün işlənib, yazılış üçün lazım olan hesab aktiv deyil və ya mallar üçün hesab təyin edilməyib (`409 inventory.opening_chart_unready`) | Mühasibə müraciət edin. Ekranda: "Bu şirkətdə ilkin qalıq daxil etmək hələ mümkün deyil." |

Həmin anbarda hələ hərəkəti olmayan (ləğv edilmiş mədaxil və ilkin qalıq sənədləri sayılmır) məhsullar üçün sonradan ekranda ikinci sənəd daxil edə bilərsiniz. İkinci fayl da birinci ilə eyni qaydalarla işləyir.

İlkin qalıqdan sonra, məhsulun həmin anbardakı ən son ilkin qalığından əvvəlki tarixə (bu günə yox, özünüzün yazdığı tarixə) mədaxil rədd edilir (`409 inventory.opened_since`): o vaxta qədər gələn mal ilkin qalıqda artıq var. Ekran məhsulu və tarixi göstərir. Həmin tarixdə və ya sonra gələn mal üçün o tarixi və ya daha sonrakını seçin.

## Səhv sənədi ləğv etmək

Düymə təsdiqlənmiş sənəddədir (ekranda). O, API ilə də işləyir. `inventory.opening` icazəsi lazımdır.

1. Ekranda: **Anbar > Sənədlər > İlkin qalıqlar**, təsdiqlənmiş sənədi açın və **Sənədi ləğv et** basın.
2. Pəncərə **Sənəd ləğv edilsin?** soruşur və sənədi, tarixi, anbarı, sətirlərin sayını və məbləği göstərir. Mətn: "Anbar qalıqları və mühasibat uçotu sənədin təsdiqlənməsindən əvvəlki vəziyyətə qaytarılacaq: əks hərəkətlər yazılır, sənəd və nömrəsi silinmir. Sənədin məhsullarından biri sonradan bu anbarda hərəkət edibsə və ya inventarizasiya edilibsə, ləğv mümkün olmur." Sonra **Sənədi ləğv et** basın.
3. Əvəzinə API ilə: gövdəsiz `POST /api/inventory/opening-stock/{id}/cancel`.

Ləğv edilmiş sənəddə ekran qeyd göstərir: "Sənəd … tarixində ləğv edilib. Anbar qalıqları və mühasibat uçotu əks hərəkətlərlə qaytarılıb, sənəd və nömrəsi qalır. Səhvi düzəltmək üçün yeni İlkin qalıqlar sənədi daxil edin." Düymə "Sənəd artıq ləğv edilib." səbəbi ilə söndürülür. Məhsul sonradan hərəkət edibsə və ya inventarizasiya edilibsə, heç nə yazılmır və ekran hər belə məhsul sətrini göstərir. Server aydın cavab verməzsə, ekran sənədin ləğv edilib-edilmədiyini bilmədiyini yazır; **Sənədi ləğv et** düyməsini yenidən basın (sənəd iki dəfə ləğv olunmur).

- Anbar qalıqları eyni miqdar və maya dəyəri ilə əks hərəkətlərlə qaytarılır; hər biri geri götürdüyü hərəkətin tarixini daşıyır. Jurnal yazılışı ilkin qalığın yazdığı yazılışın güzgüsüdür, hesablar sonradan dəyişsə belə eynidir. Sənəd və nömrəsi qalır, kimin və nə vaxt ləğv etdiyi göstərilir.
- İlkin qalıq hələ jurnala yazılmayıbsa, ləğv jurnala yazılmayan əməliyyatlar siyahısında gözləyir (`ledger.original_entry_missing`) və yenidən cəhd edilə bilər.
- Sənəd artıq ləğv edilibsə (`inventory.cancel_already_cancelled`), ilkin qalıq sənədi deyilsə (`inventory.cancel_not_opening`), bağlı dövrə tarixlənibsə (`400 identity.period_closed`) və ya sənəddəki **hər hansı** məhsul sənəd təsdiqləndikdən sonra həmin anbarda hərəkət edibsə və ya inventarizasiya edilibsə (`inventory.opening_cancel_moved`, belə məhsulların hamısı göstərilir), ləğv rədd edilir (`409`). Fərq tapmayan inventarizasiya da sayılır. Sənəddən əvvəl yazılmış hərəkətlər, ləğv edilmiş ilkin qalıq sənədlərinin və ləğv edilmiş mədaxillərin hərəkətləri mane olmur. Ləğv düz sənədin miqdarını və maya dəyərini geri götürür, ondan əvvəl ödənilmiş son maya dəyəri qalır. Ona görə ilk satışdan əvvəl məbləğləri yoxlayın.
- Ləğvdən sonra eyni məhsulları yenidən daxil etmək olar.
- Bu məhsullardan biri hərəkət etdikdən və ya inventarizasiya edildikdən sonra sənədi geri qaytarmaq olmur.

## Məlum məhdudiyyətlər

- Bir sənəd bir anbar üçündür. Ekranda yazılan sənəddə ən çox 500, fayldan yaradılan sənəddə ən çox 2000 sətir olur.
- Bir faylda ən çox 2000 sətir və 2 MB ola bilər.
- Köhnə qalığı artıq mədaxil kimi daxil etmisinizsə, bu sənəd təchizatçıya borcu silmir. Ekranda yazılan sənəd həmin məhsul üçün rədd ediləcək, çünki məhsulun hərəkəti var; fayl isə mədaxil edilmiş malı artıq uçotda sayır və yalnız qalanını əlavə edir. Proqram icazə verirsə, **Administrator** əvvəlcə həmin mədaxili ləğv edə bilər; sonra məhsulu ilkin qalıq kimi daxil edin. Arada satış olubsa, sənəd yenə rədd edilir. Bax: [Səhv mədaxilin ləğvi](cancel-goods-receipt.md).
- Müştəri borcları, təchizatçılara borclar, kassa və bank qalıqları burada daxil edilmir.

## Əlaqəli səhifələr

- [stock-documents.md](stock-documents.md), [first-day.md](first-day.md), [posting-reference.md](posting-reference.md), [api-appendix.md](api-appendix.md)
