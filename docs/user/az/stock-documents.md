# Anbar sənədləri: mədaxil, məxaric, yerdəyişmə və inventarizasiya

## Məqsəd

Məhsulu anbara daxil etmək, çıxarmaq və anbarlar arasında yerdəyişmə etmək, inventarizasiyanı təsdiqləmək və təsdiqləmə alınmayanda və ya cavab gəlməyəndə nə etməli olduğunu bilmək.

## İlkin şərtlər

- **Mədaxil**, **Məxaric** və **Anbarlar arası yerdəyişmə** menyuda yalnız həm `inventory.write`, həm də `inventory.read` icazəsi olan üzvə görünür. İlkin rollardan bunlar Administrator və Anbardır.
- **İnventarizasiya** və **Anbar hərəkətləri** üçün `inventory.read` lazımdır (Administrator, Mühasib, Kassir, Satış, Satıcı-menecer, Anbar). İnventarizasiyanı saxlamaq və təsdiqləmək üçün `inventory.write` lazımdır: bu icazə olmadan **İnventarizasiya** siyahısında **Yarat** yoxdur; qaralama isə **Yadda saxla**, **Təsdiqlə** və **Təsdiqlə və bağla** düymələri olmadan açılır.
- Aktiv anbar və ən azı bir mal növlü məhsul ([anbarlar və inventarizasiya](stocktaking.md), [məhsullar](products.md)).

## Jurnallar

**Anbar** menyusunda **Mədaxil**, **Məxaric** və **Anbarlar arası yerdəyişmə** bəndlərinin hər biri həmin növ sənədlərin jurnalını açır. **Mədaxil** **Alış** menyusunda da var; **Alış** bölməsinə klik yenə **Təchizatçılar**ı açır.

- Sütunlar: **Vəziyyət**, **Nömrə**, **Tarix**, **Anbar** (yerdəyişmədə **Haradan (anbar)** və **Haraya (anbar)**), **Sətir sayı**, **İşçi** və **Şərh**. Mədaxildə **Təchizatçı** və **Məbləğ (ƏDV-siz)** da var (ƏDV ödəməyən şirkətdə **Məbləğ**), altında səhifənin cəmi ilə; ləğv edilmiş mədaxil və qaralama cəmə daxil deyil. Telefonda mədaxilin kartında və cəmdə məbləğin yanında "ƏDV-siz" yazılır. Maya dəyərinə baxmaq icazəsi olmayan istifadəçi məbləği və cəmi görmür. Ən yeni tarix yuxarıdadır. Jurnalın bir səhifəsində 50 sənəd görünür.
- Filtrlər: **Dövr** (sənəd tarixinə görə) və **Anbar**. Yerdəyişmədə anbar hər iki tərəfə uyğun gəlir.
- Təsdiqlənmiş sənədi açmaq üçün nömrəsinə klikləyin, sətrə iki dəfə basın və ya sətri seçib Enter, yaxud **Aç** basın.
- **Yarat** (Ins) yeni sənəd açır.
- Mədaxil və yerdəyişmə qaralamaları birinci səhifədə, təsdiqlənmiş sənədlərdən yuxarıda durur, **Dövr** nə olursa olsun. Qaralamanın nişanı **Qaralama**, nömrəsi "—" (telefonda "Nömrəsiz"), tarixi isə mədaxildə saxlanıldığı tarix, yerdəyişmədə son dəfə saxlanıldığı gündür. Bir aydan çox saxlanılmayan qaralamada neçə gündür qaralama olduğu da yazılır. Heç bir qaralama öz-özünə silinmir.
- Mədaxil və yerdəyişmə jurnallarında **Vəziyyət** filtri var. **Qaralama** və **Silinməyə işarələnib** yalnız həmin qaralamaları göstərir və onda **Dövr** onlara da tətbiq olunur, həmin tarixə görə; **Təsdiqlənib** qaralamaları gizlədir. **Ay sonu** səhifəsində **Bağlamazdan əvvəl** bölməsindəki saylar bu siyahıları artıq süzülmüş açır.
- Bu jurnallarda **Kopyala**, **Təsdiqlə**, **Silinməyə işarələ** və **Çap** düymələri hələ yoxdur. Qaralamanın öz pəncərəsində **Təsdiqlə** və **Silinməyə işarələ**, təsdiqlənmiş mədaxil və yerdəyişmədə isə **Çap** düyməsi var.
- Nömrələmədən əvvəl təsdiqlənmiş sənədin nömrəsi yerində "—" yazılır. Hərəkətlərinin hamısı bir növdən olmayan köhnə sənəd üç jurnalın heç birində yoxdur. **Anbar hərəkətləri**-ndən istifadə edin.

**Anbar hərəkətləri**-ndə **Sənəd** sütunu malı hərəkət etdirənin nömrəsini göstərir: mədaxil, məxaric, yerdəyişmə, ilkin qalıq, inventarizasiya, satış sənədi və ya kredit qaiməsi. Açmaq üçün nömrəyə klikləyin. Ləğvetmə hərəkətində ləğv edilmiş sənədin nömrəsi yazılır. Satış sənədinin və kredit qaiməsinin nömrəsi yalnız satışlara baxmaq icazəsi olan üzvə görünür, ilkin qalıq nömrəsi isə yalnız `inventory.opening` ilə keçiddir. Yükləmələrdə (CSV, XLSX) bu sütun yoxdur.

## Mədaxil, məxaric və yerdəyişmə

Telefonda formanın aşağısındakı panel sətirlərin sayını, mədaxildə isə **Məbləğ**i də həmişə göstərir (maya dəyərini görmək icazəsi olana; basanda son sətrə keçilir). Xanaların üstündəki izahlar bir sətrə yığılır: **Doldurma qaydaları**. Seçilmiş işçi də həmin paneldə bir düymədir.

Telefonda yeni mədaxil, məxaric və ya yerdəyişmədə boş sətir olmur. Sətirlərin altındakı **+ Mal əlavə et** basın: məhsulların siyahısı açılır, seçəndən sonra kursor miqdarda olur. Sətrin yuxarısındakı **✕** onu silir. Yeni mədaxil və məxaric bu telefonda sonuncu seçilmiş anbarla açılır; istənilən vaxt başqasını seçə bilərsiniz. Hesabdan çıxanda və ya şirkəti dəyişəndə telefon onu unudur. Bir anbarla məhdudlaşdırılmış işçidə əvvəlki kimi həmin anbar gəlir. Yerdəyişmə və geniş ekran əvvəlki kimidir.

1. **Anbar > Mədaxil**, **Məxaric** və ya **Anbarlar arası yerdəyişmə** bəndini açın və **Yarat** basın.
2. **Anbar** seçin. Yerdəyişmədə **Haradan (anbar)** və **Haraya (anbar)** seçilir; onlar fərqli olmalıdır. Yalnız aktiv anbarlar təklif olunur.
3. Hər sətirdə **Məhsul** seçin (yalnız mallar) və **Miqdar** daxil edin (sıfırdan böyük, ən çox 4 onluq rəqəm). **Sətir əlavə et** yeni sətir açır, ən çox 500 sətir. **Anbar** və ya **Məhsul** xanasına yazmaq da olar. Siz yazarkən **Enter** altındakı siyahıda seçilmiş sətri götürür: tam adını və ya kodunu yazdığınız qeyd, yoxdursa birinci sətir. Xanadan çıxsanız, yalnız tam ad və ya kod götürülür. Onda adın bir hissəsi qəbul olunmur: xana boş qalır və altında "Seçilməyib: “…”. Siyahıdan seçin." yazılır. Seçilən məhsulun altında kodu, miqdar xanasının yanında isə vahidi görünür.
4. Mədaxildə **Vahidin maya dəyəri (ƏDV-siz)** də şirkətin əsas valyutasında daxil edilir. Məxaric və yerdəyişmə mənbə anbarın orta maya dəyəri ilə gedir. ƏDV ödəyicisi olmayan şirkətdə bu xana **Vahidin qiyməti (ödədiyiniz)** adlanır: ödədiyiniz qiyməti olduğu kimi yazın. Maya dəyərini görməyə icazəsi olan üzv xananın altında malın seçilmiş anbardakı **Orta maya dəyəri**ni görür. Yazılan qiymət ondan iki dəfədən çox baha və ya iki dəfədən çox ucuzdursa, xana və yazı qırmızı olur, neçə dəfə fərqləndiyi deyilir və həmin cümlə təsdiq sualında da sətrin altında durur. Bu yalnız xəbərdarlıqdır: heç nə özü yazılmır və təsdiqləmə bağlanmır. Anbarda bu maldan yoxdursa, heç nə yazılmır. Yazılan qiymət malın əsas qiymət siyahısındakı bu günkü satış qiymətindən baha olarsa, sətrin altında **Satış qiymətindən baha** yazısı və satış qiyməti görünür; bu yazı təsdiq sualında və təsdiqlənmiş mədaxildə də durur. Qiymət təyin etməyə icazəsi olan üzv oradaca **Yeni satış qiyməti təyin et** düyməsi ilə malın kartını açır. ƏDV ödəyicisi olan şirkətdə həmin satış qiymətinin ƏDV-siz olduğu yazılır.
5. Mədaxildə **Təchizatçı** da seçilir: onsuz forma təsdiqləmir. Tərəfdaşlara baxmaq icazəsi olmayan istifadəçidə bu xana yoxdur və mədaxil təchizatçısız təsdiqlənir. **Təchizatçının sənəd nömrəsi** (ən çox 64 simvol) məcburi deyil. Bazardan alınan mallar üçün Administrator və ya Mühasib **Alış > Təchizatçılar** bölməsində bir dəfə "Bazar" adlı təchizatçı yaradır; belə mədaxildə onu seçin. Siyahıda olmayan adı yazanda "«ad» tapılmadı" və **+ «ad» yarat** görünür (tərəfdaş əlavə etmək hüququ olana): klik və ya Enter yeni təchizatçı formasını açır, **Ad** yazılmış olur.
6. Mədaxil və məxaricdə **Şərh** var (ən çox 500 simvol). Şəxsi məlumat yazmayın: təsdiqləndikdən sonra təchizatçı, onun sənəd nömrəsi və şərh dəyişdirilmir.

   ![](../img/stock-documents/01-receipt.png)

5. **Təsdiqlə və bağla** (Ctrl+Enter) və ya **Təsdiqlə** basın. "Sənəd təsdiqlənsin?" sualı açılır. Orada hər sətir (ad, kod, miqdar, vahid), sonra **Sətir sayı** və hər vahid üzrə **Cəmi miqdar** göstərilir. Mədaxildə hər sətrin vahid maya dəyəri, məbləği və **Cəmi maya dəyəri (ƏDV-siz)** də var. **Bəli** basın (Enter **Bəli** demir). **Təsdiqlə və bağla** təsdiqləmədən sonra jurnala qaytarır; **Təsdiqlə** formanı açıq saxlayır.

   ![](../img/stock-documents/02-confirm.png)

Məxaric və yerdəyişmə formaları təsdiqləmədən əvvəl:

![](../img/stock-documents/04-issue.png)

![](../img/stock-documents/05-transfer.png)

Məxaricdə **Yadda saxla** düyməsi yoxdur: onun saxlanılan qaralaması yoxdur. Formanı bağlasanız (əvvəlcə soruşulur) və ya səhifəni yeniləsəniz, daxil etdikləriniz itir. Mədaxil və yerdəyişməni saxlamaq olar: bax [Mədaxili və ya yerdəyişməni saxlayıb sonra təsdiqləmək](#mədaxili-və-ya-yerdəyişməni-saxlayıb-sonra-təsdiqləmək).

Yeni məxaric və yerdəyişmədə **Nömrə** və **Tarix** yerində **Təsdiqlənəndə verilir** yazılır: hər ikisini sənəd təsdiqlənəndə server verir. Yeni mədaxildə belə yazılan yalnız nömrədir; **Tarix** dəyişə biləcəyiniz xanadır (bax: [Mədaxilin tarixi](#mədaxilin-tarixi)).

**Pəncərələr və qalıq.** Bu sənədlərin hər biri jurnalın yanında öz pəncərəsində açılır ([naviqasiya](navigation.md)). Mədaxildə məhsul seçəndə **Qalığı göstər** xanasını işarələsəniz, sənədin anbarındakı miqdar görünür ([satış sənədləri](sales-documents.md), `documents/stockColumn.tsx`). Məxaricdə və yerdəyişmədə xana lazım deyil: seçimdə məxaric edən və ya göndərən anbarın qalığı dərhal görünür, formada isə hər sətrin miqdarının altında yazılır, məsələn "Mərkəzi anbar: 24 Ədəd". Sətirdəki miqdar qalıqdan çoxdursa, yazı "çatmır" ilə bitir; qalıq yoxdursa, "yoxdur" yazılır. Bu yalnız xəbərdarlıqdır: forma heç nəyi bağlamır. Bunun üçün qalığı görmək icazəsi (`inventory.read`) lazımdır (`inventory/lineStock.tsx`).

## Mədaxili və ya yerdəyişməni saxlayıb sonra təsdiqləmək

**Yadda saxla** (Ctrl+S) basın. Sənəd açıq qalır və "Yadda saxlanılıb. Anbara hələ yazılmayıb." yazılır. Təsdiqləyənədək anbara və mühasibata heç nə yazılmır.

- Saxlamaq üçün yalnız anbar lazımdır (yerdəyişmədə **Haradan (anbar)**). Qalanı sonra yazıla bilər: təchizatçı, miqdar, maya dəyəri. Boş sətir saxlanmır. Miqdarı və ya maya dəyəri olan sətirdə məhsul seçilməlidir.
- Davam etmək üçün qaralamanı jurnaldan açın. Anbara yazmaq icazəsi olan hər üzv onu istənilən cihazda dəyişə bilər. Qaralama saxlanıldığı **İşçi** ilə qalır, onu həmkarınız açanda da; siz başqasını seçsəniz və ya həmin ad söndürülübsə, dəyişir.
- **Təsdiqlə** və **Təsdiqlə və bağla** əvvəlcə ekrandakını saxlayır, sonra təsdiqləyir. Təsdiqləmədən əvvəlki sual eynidir. Təsdiqləmə rədd edilsə, qaralama saxlanıldığı kimi qalır.
- Mədaxil tarixini saxlayır. Saxlanmış mədaxil bu günün yox, saxlanıldığı tarixlə açılır və başqasını seçməsəniz, həmin tarixlə təsdiqlənir. Bu tarix bugünkü deyilsə, forma "Qaralama … tarixi ilə saxlanıb" yazır; **Bu günün tarixini qoy** onu bu günə dəyişir. Mağazalarla məhdudlaşdırılmış üzv mədaxili yalnız bu günün tarixi ilə yazır, ona görə onda qaralama bu günlə açılır.
- Lazım olmayan qaralama üçün **Silinməyə işarələ** basın. O, jurnalda qalır və təsdiqlənmir. **İşarəni götür** onu yenidən adi qaralama edir.
- Siz açandan sonra qaralamanı başqası saxlayıbsa, sizin saxlamağınız rədd edilir: "Qaralama bu arada dəyişdirilib." Yazdıqlarınız ekranda qalır; onun yazdığını görmək üçün pəncərəni bağlayıb qaralamanı yenidən açın. Başqası onu təsdiqləyibsə, təsdiqləndiyi yazılır.
- Maya dəyərinə baxmaq icazəsi olmayan üzv qaralamadakı maya dəyərinin yerində "Maya dəyəri yazılıb" görür. Başqasını yazmasa, o olduğu kimi qalır. Belə üzv məbləği görmür.

### UI-də necə yoxlamalı

1. **Mədaxil** > **Yarat**: yalnız anbarı və bir məhsulu seçin, **Yadda saxla** basın. **Gözlənilən:** "Yadda saxlanılıb. Anbara hələ yazılmayıb."; **Anbar hərəkətləri**-ndə yeni heç nə yoxdur.
2. Pəncərəni bağlayın. **Gözlənilən:** qaralama jurnalda birincidir, nişanı **Qaralama**-dır və səhifənin cəminə daxil deyil.
3. Onu açın, təchizatçını, miqdarı və maya dəyərini yazın, **Təsdiqlə və bağla** və **Bəli** basın. **Gözlənilən:** qaralama yoxdur, mədaxil jurnalda öz nömrəsi ilə görünür.
4. Başqa bir qaralama saxlayın, **Silinməyə işarələ** və **Bəli** basın. **Gözlənilən:** **Təsdiqlə** söndürülüb və səbəbi yazılır.

## Mədaxilin tarixi

Yeni mədaxildə **Tarix** şirkətinizin saat qurşağı üzrə bu günlə başlayır. Əvvəlki gün seçə bilərsiniz. O, sənədin, anbar hərəkətlərinin və jurnal yazılışının tarixi olur, nömrənin ilini də o müəyyən edir. Tarix 31 gündən çox əvvələ aiddirsə, təsdiqləməzdən əvvəlki sual ayı və ili yoxlamağı xahiş edir.

Tarix bu hallarda qəbul edilmir:

- bu gündən sonradırsa və ya 1 yanvar 2000-dən əvvəldirsə;
- mədaxildəki mallardan biri həmin anbarda o gün və ya daha sonra inventarizasiya edilib təsdiqlənibsə: inventarizasiya o malı artıq nəzərə alıb;
- mədaxildəki mallardan birinin həmin anbardakı ilkin qalığının tarixindən əvvəldirsə: ilkin qalıq o malı artıq nəzərə alıb. Bu gün həmişə qəbul edilir.

Orta maya dəyəri tarixə yox, təsdiqləmə ardıcıllığına görə hesablanır: artıq təsdiqlənmiş məxaric və satışların maya dəyəri dəyişmir.

## Təsdiqləndikdən sonra

- Başlıqda, **Nömrə** və **Tarix** xanalarında yeni sənədin nömrəsi və tarixi görünür.
- Maya dəyəri 0 olan bir şey varsa, xəbərdarlıq hər belə sətri göstərir. [Maya dəyəri 0](#maya-dəyəri-0) bölməsinə baxın.
- Nişan **Təsdiqlənib** olur və forma yazır: "Təsdiqləndi. Sənədi artıq dəyişmək olmaz; «Mədaxil» jurnalında görünür." Məxaric və yerdəyişmədə həmin sənədin öz jurnalının adı yazılır.
- **Təsdiqlə və bağla** və **Təsdiqlə** düymələri yox olur.
- **Yarat** əsas düymə olur. O, boş sənəd açır.
- Təsdiqlənmiş sənəd dəyişdirilmir. Məxaric və yerdəyişmə ləğv də edilmir.
- Təsdiqlənmiş mədaxili Administrator ləğv edə bilər (`inventory.receipt.cancel` icazəsi): sənədi açın, **Sənədi ləğv et** basın, **Səbəb** yazın və **Sənədi ləğv et** basın. Mədaxil jurnalda **Ləğv edilib** işarəsi ilə qalır: kim, nə vaxt və nə səbəbə. Mallar artıq həmin anbarda tam deyilsə, sonradan inventarizasiya edilibsə və ya borc qismən, yaxud tam ödənilibsə, ləğv rədd edilir və səbəbi ekranda yazılır. Bax: [Səhv mədaxilin ləğvi](cancel-goods-receipt.md).
- Mədaxil və məxaric mühasibata arxa planda yazılır ([müxabirləşmələr arayışı](posting-reference.md)). Yerdəyişmənin təsdiqi jurnala yazılış yaratmır.

![](../img/stock-documents/03-posted.png)

## Təsdiqləmə zamanı və xəta olanda

Server işləyərkən düymələr sırasında "Təsdiqlənir… Gözləyin." yazılır və forma kilidlənir.

**Sənəd rədd edildi.** Mesaj "Sənəd təsdiqlənmədi:" ilə başlayır və səbəbi göstərir. Heç nə təsdiqlənməyib. Formanı düzəldib yenidən **Təsdiqlə** basın. Qalıq çatmadıqda mesaj məhsulu göstərir: "{name} ({code}): anbarda kifayət qədər yoxdur. Mövcud: {available}, tələb olunan: {requested}." Kodu olmayan məhsulda mötərizə yazılmır. Şirkət mənfi qalığa icazə veribsə, bu rədd baş vermir ([tənzimləmələr](settings.md)).

**Aydın cavab yoxdur.** Bu, əlaqə kəsiləndə, server xəta verəndə və ya 30 saniyə ərzində cavab gəlməyəndə olur. Mesaj belədir: "Serverdən aydın cavab gəlmədi: sənəd təsdiqlənmiş də ola bilər, təsdiqlənməmiş də. «Təsdiqlə» düyməsini yenidən basın (bu forma onu iki dəfə təsdiqləyə bilməz) və ya «Mədaxil» jurnalını yoxlayın." Hələ qaralama kimi saxlanılmamış mədaxil və yerdəyişmədə bundan sonra forma bağlanana qədər **Yadda saxla** söndürülür: indi saxlanılan qaralama eyni malı iki dəfə yaza bilər.

1. Formada qalın.
2. **Anbar** menyusunda sənədin jurnalını (**Mədaxil**, **Məxaric** və ya **Anbarlar arası yerdəyişmə**) yoxlayın və ya eyni formada yenidən **Təsdiqlə** basın. Həmin forma eyni sənədi iki dəfə təsdiqləyə bilməz.
3. Formanı artıq bağlamısınızsa və ya səhifəni yeniləmisinizsə, sənədi yenidən daxil etməzdən əvvəl həmin jurnalı yoxlayın. Yeni forma yeni sənəddir, ona görə eyni məhsul iki dəfə təsdiqlənə bilər.

**Sənəd artıq təsdiqlənib.** Forma yazır: "Bu sənəd artıq təsdiqlənib. Yenidən daxil etməzdən əvvəl «Mədaxil» jurnalını yoxlayın." Təsdiqləmə düymələri yox olur, **Yarat** yeni sənəd açır.

**İstinad nömrəsi.** Server nömrə göndərəndə xətanın altında "İstinad nömrəsi: …" görünür. Onu dəstək xidmətinə verin. Açıq yerdə paylaşmayın.

## Yerdəyişmə iki addımla: göndərmə və qəbul

Adətən yerdəyişmə təsdiqlənən kimi mal o biri anbara daxil olur. Şirkət qəbulu ayrıca təsdiqləməyi tələb edə bilər: **Anbar tənzimləmələri** tabında, **Yerdəyişmələr** başlığı altında **Qəbulu təsdiqləmək tələb olunsun** seçimi (`inventory.settings.manage`; bax: [settings.md](settings.md)). Seçim əvvəlcədən söndürülüdür. Yandırılandan sonra təsdiqlənən yerdəyişmədə mal **yoldadır**: heç bir anbarda deyil və satılmır. Seçimi söndürsəniz, artıq yolda olan yerdəyişmələr yolda qalır və eyni qaydada bağlanır. Yolda yerdəyişməsi olan anbar deaktiv edilmir.

Kim nə edə bilir:

| Əməliyyat | Düymə | Rollar | Hansı anbarın işçisi |
|---|---|---|---|
| Qəbul etmək | **Qəbul et** | Administrator, Anbar, Satış, Satıcı-menecer | qəbul edən |
| Geri qayıdan malı qəbul etmək | **Qayıdanı qəbul et** | Administrator, Anbar, Satış, Satıcı-menecer | göndərən |
| Çatmayan malı geri götürmək | **Geri qaytar** | Administrator, Anbar | göndərən |
| Zərər kimi yazmaq | **Zərər kimi yaz** | yalnız Administrator | göndərən |

"Hansı anbarın işçisi" şərti yalnız anbar məhdudiyyəti qoyulmuş üzvlərə aiddir. Məhdudiyyət əvvəlcədən qoyulmur: məhdudiyyəti olmayan üzv rolunun icazə verdiyi hər əməliyyatı bütün anbarlarda edir. Satıcının yalnız öz mağazasının malını qəbul etməsini istəyirsinizsə, ona anbar məhdudiyyəti qoyun ([several-shops.md](several-shops.md)).

Yoldakı mallar **Anbar > Yolda olan mallar** siyahısında görünür.

**Qəbul.** Sənədi açın (lazımdırsa **Qəbul et** basın) və hər sətirdə gələn miqdarı yazın. Fərq varsa, səbəbini seçin:

- **Əskik** — gəlməyən miqdar yolda qalır.
- **Səhv mal** — gözlənilən mal yolda qalır; gələn başqa malı qeyddə yazın.
- **Zədəli** — zədəli miqdarı yazın və seçin: anbara götürülsün, yoxsa geri göndərilsin. Geri göndərilən mal göndərən anbar təsdiqləyənədək yoldadır.
- **Artıq** — göndəriləndən artıq mal qəbul edilmir. Qeyddə yazın, göndərən ikinci yerdəyişmə yazsın.

**Göndərən tərəf.** **Qayıdanı qəbul et** geri göndərilən malı göndərən anbara qaytarır. **Geri qaytar** hələ çatmayan malı geri götürür. **Zərər kimi yaz** itən malı göndərən anbarın xərcinə yazır (Dt 701 / Kt 205). Mal göndərilən maya dəyəri ilə qayıdır və ya yazılır. Bu əməliyyatlar ləğv edilmir. **Qayıdanı qəbul et** formasında bütün sətirlər üçün bir qeyd yazıla bilər. **Geri qaytar** və **Zərər kimi yaz** pəncərələrində qeyd xanası yoxdur.

**Hesabatlar.** Yoldakı mal anbar hesabatında anbarların öz qalığına qatılmır, ayrıca qrupda göstərilir. Anbar süzgəci olmayanda cəmin dəyərinə daxildir; bir anbar seçiləndə cəmdən kənarda göstərilir. Ana səhifədəki **Anbarın dəyəri** kartı yoldakı hissəni ayrıca yazır.

**Çap.** Qəbulun təsdiqi tələb olunsa da, olunmasa da, təsdiqlənmiş yerdəyişməni jurnaldan açın və **Çap** basın. Həmin sənəd ekranda olanda **Ctrl+P** (Mac-da Cmd+P) eyni A4 vərəqi çap edir. Vərəqdə maya dəyəri yazılmır. Hər səhifədə sənədin nömrəsi və səhifə yazılır.

- Hələ heç nə qeyd edilməyibsə (qəbul, geri qaytarma, zərər), vərəqdə göndərilən miqdarlar, hər vahid üzrə cəm və iki imza yeri olur: onu malla birlikdə göndərin. Qəbulun təsdiqi tələb olunanda boş **Gələn** sütunu da olur.
- İki addımlı yerdəyişmədə nəsə qeyd edildikdən sonra vərəqdə hər miqdarın hara getdiyi, səbəblər və tarixçə göstərilir. İmza yerləri və **Gələn** sütunu olmur.

- **Təsdiqlə** basandan sonra forma açıq qalır və orada da **Çap** var: düymə və Ctrl+P jurnaldan açılan yerdəyişmə ilə eyni vərəqi çap edir.
- Qəbul formasında və qayıdan malın qəbulu formasında **Çap** düyməsi yoxdur. Yalnız qəbul edən anbarla məhdudlaşan üzv birbaşa qəbul formasını görür. Orada Ctrl+P basın, yaxud brauzerin çap menyusundan istifadə edin.

**Vərəq adları gözləyir.** Məhsulların və anbarların adları hələ yüklənərkən çap istəsəniz, ekranda "Məhsulların və anbarların adları hələ yüklənir. Adlar gələn kimi çap başlayacaq." yazılır və sonra çap başlayır. Adları yükləmək mümkün olmasa, heç nə çap edilmir və ekranda "Çap edilmədi: məhsulların və anbarların adlarını yükləmək mümkün olmadı. Bağlantını yoxlayın və yenidən çap edin. Təkrarlansa, administratora bildirin." yazılır. Yenidən cəhd üçün **Çap** basın. Brauzerin öz menyusundan çap gözləmir: adlar gəlməmişdən əvvəl vərəq əvəzinə bir cümləlik səhifə çıxır. Yalnız şirkətin adı, ünvanı və telefonu oxunmasa, vərəq onlarsız çap olunur.

### UI-də necə yoxlamalı

1. Administrator kimi daxil olun, **Anbar tənzimləmələri** tabında **Qəbulu təsdiqləmək tələb olunsun** seçimini yandırıb saxlayın.
2. **Anbarlar arası yerdəyişmə** > **Yarat**: iki sətir yazın, **Təsdiqlə və bağla** basın, sonra sənədi jurnaldan açın. **Gözlənilən:** sənəddə **Yolda** nişanı var, mal **Yolda olan mallar** siyahısında görünür.
3. Sənəddə **Çap** basın. **Gözlənilən:** boş **Gələn** sütunu və imza yerləri, maya dəyəri yoxdur.
4. **Qəbul et**: bir sətirdə az miqdar yazın, səbəb kimi **Əskik** seçin. **Gözlənilən:** **Fərq var** nişanı.
5. **Geri qaytar** və ya **Zərər kimi yaz** ilə qalanı bağlayın. **Gözlənilən:** **Bağlanıb** nişanı, tarixçədə hər iki addım.
6. Bağlanmış sənəddə **Ctrl+P** basın. **Gözlənilən:** tarixçəli vərəq, imza yerləri və **Gələn** sütunu yoxdur.
7. **Qəbulu təsdiqləmək tələb olunsun** seçimini söndürüb saxlayın. Yeni yerdəyişməni **Təsdiqlə və bağla** ilə təsdiqləyin, jurnaldan açın və **Çap** basın. **Gözlənilən:** iki imza yeri, **Gələn** sütunu və maya dəyəri yoxdur.

## İnventarizasiya

İnventarizasiyanın yaradılması, saxlanması və təsdiqlənməsi [anbarlar və inventarizasiya](stocktaking.md#qalığı-saymaq) səhifəsində təsvir olunub. Yuxarıdakı üç sənəddən fərqləri:

- **Yadda saxla** qaralamanı saxlayır. **Təsdiqlə** və **Təsdiqlə və bağla** əvvəlcə ekrandakını saxlayır, sonra təsdiqləyir.
- Sual belədir: "İnventarizasiya təsdiqlənsin?". Orada sayılan, uyğun gələn və fərqli sətirlərin sayı yazılır. Yalnız fərqli sətirlər **Uçot üzrə**, **Faktiki miqdar** və **Fərq** ilə göstərilir. Sayılmayan sətirlərin sayı da yazılır.
- **Təsdiqlə**-dən sonra nişan **Təsdiqlənib** olur, forma "Təsdiqlənmiş inventarizasiya dəyişdirilə bilməz." yazır və **Yadda saxla**, **Təsdiqlə** və **Təsdiqlə və bağla** düymələri yox olur. İnventarizasiya formasında **Yarat** düyməsi yoxdur: formanı bağlayıb siyahıda **Yarat** basın.
- Saxlama və təsdiqləmə zamanı "Təsdiqlənir… Gözləyin." yazılır.
- Təsdiqləməyə aydın cavab gəlməyəndə ekran inventarizasiyanı yenidən oxuyur. Təsdiqlənibsə, təsdiqlənmiş kimi göstərilir. Yenə xəta görürsünüzsə, təkrar cəhddən əvvəl **Anbar > İnventarizasiya** siyahısında statusunu yoxlayın.
- İnventarizasiya fərqi olan hər sətir üçün jurnala yazılış yaradır ([müxabirləşmələr arayışı](posting-reference.md)).
- Yalnız aktiv anbarlar təklif olunur.

![](../img/stock-documents/06-count.png)

## Təsdiqlənmiş sənəd

Təsdiqlənmiş sənəd yalnız oxumaq üçün açılır və "Təsdiqlənmiş anbar sənədi dəyişdirilə bilməz." yazılır.

- Nömrə, tarix, anbar (yerdəyişmədə iki anbar), sətirlər və varsa şərh görünür.
- Mədaxildə göstərilibsə, təchizatçı (təsdiqləmə anındakı adı ilə) və onun sənəd nömrəsi də görünür. Təchizatçının adını mədaxili aça bilən hər kəs görür; maya dəyəri üçün ayrıca icazə qalır.
- Sətirlərin vahid maya dəyəri və **Ümumi maya dəyəri**, aşağıda isə yekun göstərilir. Mədaxildə vahid sütunu **Vahidin maya dəyəri (ƏDV-siz)**, məxaric və yerdəyişmədə isə **Vahidin maya dəyəri** adlanır.
- **Bağla** jurnala qaytarır. Təsdiqlənmiş anbar sənədində **Əsasında yarat** və **Hərəkətlər** düymələri hələ yoxdur. Mədaxil və yerdəyişmədə **Çap** var; məxaricdə yoxdur.

Maya dəyərlərini, "maya dəyəri 0" işarəsini və aşağıdakı xəbərdarlıqları yalnız `inventory.cost.read` icazəsi olan üzv görür (Administrator, Mühasib, Anbar). Başqalarında, məsələn Satış rolunda, maya sütunları göstərilmir.

Bu, maya dəyərini anbar sənədlərində, anbar hərəkətlərində və onların yükləmələrində gizlədir. Anbar hesabatındakı dəyərlər və əsas göstəricilərdəki anbar dəyəri də `inventory.cost.read` tələb edir. Jurnal ekranlarında və audit jurnalında maya dəyəri onları açmağa icazəsi olan hər kəsə yenə görünür.

## Təsdiqlənmiş mədaxilin çapı

Təsdiqlənmiş mədaxili **Mədaxil** jurnalından açın və **Çap** basın. Mədaxil ekranda olanda **Ctrl+P** (Mac-da Cmd+P) eyni A4 vərəqi çap edir. Mədaxili aça bilən hər kəs onu çap edə bilər (`inventory/ReceiptPrint.tsx`, `inventory/StockDocumentView.tsx`).

Vərəqdə bunlar var:

- şirkətinizin adı, ünvanı və telefonu, mədaxilin nömrəsi və tarixi;
- təchizatçı (yazılıbsa) və anbar;
- sətirlər: nömrə, məhsul (seriyası ilə), miqdar və vahid;
- sətirlərin sayı və hər vahid üzrə ayrıca cəmi miqdar;
- iki imza yeri, **Təhvil verdi (təchizatçı)** və **Qəbul etdi (anbar)**, və çap vaxtı.

`inventory.cost.read` hüququ olan üzvün vərəqində **Qiymət** (ƏDV-siz vahid maya dəyəri), **Məbləğ** və **Cəmi** də olur. Qalanların vərəqində yalnız miqdarlar olur.

Şərh və təchizatçının sənəd nömrəsi çap edilmir. Ləğv edilmiş mədaxilin vərəqində **Ləğv edilib** yazılır və imza yeri olmur.

**Təsdiqlə** basandan sonra forma açıq qalır və orada da **Çap** var: düymə və Ctrl+P jurnaldan açılan mədaxil ilə eyni vərəqi çap edir. Vərəq məhsulların və anbarların adlarını gözləyir; mesajlar [yerdəyişmə vərəqindəki](#yerdəyişmə-iki-addımla-göndərmə-və-qəbul) kimidir.

### UI-də necə yoxlamalı

1. Administrator kimi təchizatçısı və vahidləri fərqli iki məhsulu olan **Mədaxil** təsdiqləyin. Bağlayın, jurnaldan açın və **Çap** basın. **Gözlənilən:** **Qiymət**, **Məbləğ**, **Cəmi**, hər vahid üzrə cəmi miqdar və iki imza yeri olan A4 vərəq.
2. Çap pəncərəsini bağlayın və **Ctrl+P** basın. **Gözlənilən:** eyni vərəq.
3. **Satış** rolu olan üzv kimi daxil olun. **Gözlənilən:** **Anbar** menyusunda **Mədaxil** yoxdur, ona görə mədaxili açmaq və çap etmək olmur.
4. Administrator kimi [mədaxili ləğv edin](cancel-goods-receipt.md) və çap edin. **Gözlənilən:** vərəqdə **Ləğv edilib** yazılıb, imza yeri yoxdur.

## Maya dəyəri 0

Sıfır maya dəyəri təsdiqləməyə mane olmur.

- Mədaxil: "Sətir {line} ({product}): vahidin maya dəyəri 0-dır. Sənəd təsdiqlənib; bu miqdar anbarın orta maya dəyərinə 0 kimi daxil oldu."
- Məxaric və ya yerdəyişmə: "Sətir {line} ({product}): ümumi maya dəyəri 0-dır. Sənəd təsdiqlənib; bu məhsulun mədaxilindəki maya dəyərini yoxlayın."

Xəbərdarlığı təsdiqləmədən dərhal sonra formada və təsdiqlənmiş sənəddə görürsünüz. Jurnal belə sənədi "maya dəyəri 0" ilə işarələyir.

## Sənəd nömrələri

Server təsdiqlənən hər mədaxil, məxaric, yerdəyişmə və inventarizasiyaya nömrə verir.

| Sənəd | Nömrə |
|---|---|
| Mədaxil | `MD/2026/0001` |
| Məxaric | `MX/2026/0001` |
| Anbarlar arası yerdəyişmə | `YR/2026/0001` |
| İnventarizasiya | `IV/2026/0001` |

- Hər şirkətin öz nömrələri var. Dörd növün hər biri ayrıca sayılır və hər il yenidən 0001-dən başlayır.
- Nömrə təsdiqləmə zamanı verilir. Qaralama inventarizasiyanın nömrəsi yoxdur.
- Rədd edilən və ya alınmayan təsdiqləmə nömrə sərf etmir.
- İnventarizasiya uçotdakı qalıqdan heç nə fərqlənməsə də nömrə alır.
- Təsdiqlənmiş sənədin nömrəsi və tarixi dəyişdirilmir.
- Məxaric və yerdəyişmədə sənəd tarixi şirkətinizin saat qurşağı üzrə təsdiqləmə tarixidir; mədaxil formada seçilən tarixi alır. Nömrənin ili sənəd tarixinə uyğundur. Bu qaydadan əvvəl təsdiqlənmiş sənədlərdə UTC tarixi qalır.
- Nömrələri gətirən yeniləmədən əvvəl təsdiqlənmiş sənədlərin nömrəsi yoxdur və sonra da verilməyəcək.
- Satış qaiməsi anbar sənədi yaratmır. Onun öz qaimə nömrəsi var.

İnventarizasiya siyahısında **Nömrə** və **Tarix** sütunları var, təsdiqlənmiş inventarizasiyanın formasında da hər ikisi görünür. Tarixi olmayan inventarizasiya üçün siyahıda onun başlandığı vaxt göstərilir.

## Hələ ekranda yoxdur

- Məxaricdə saxlanılan qaralama.
- Yeni yerdəyişmə formasında şərh xanası.
- Anbar sənədləri üçün **Kopyala** və **Əsasında yarat**, təsdiqlənmiş sənəd üçün **Silinməyə işarələ**; **Çap** yalnız mədaxildə və yerdəyişmədə var.

## Məlum məhdudiyyətlər

- Sənədi və ya yeni formanı bağlayanda jurnal olduğu kimi qalır: filtrlər və səhifə itmir.

## Dil qeydi

Sitat gətirilən yazılar Azərbaycan dilindəki ekrandandır. Hələ tərcüməsi olmayan server mesajı ingiliscə, kodu ilə birlikdə göstərilir.

## Əlaqəli səhifələr

- [stocktaking.md](stocktaking.md), [posting-reference.md](posting-reference.md), [not-yet-on-screen.md](not-yet-on-screen.md), [series.md](series.md)
