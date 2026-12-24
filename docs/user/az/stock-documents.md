# Anbar sənədləri: mədaxil, məxaric, yerdəyişmə və inventarizasiya

## Məqsəd

Məhsulu anbara daxil etmək, çıxarmaq və anbarlar arasında yerdəyişmə etmək, inventarizasiyanı keçirmək və keçirmə alınmayanda və ya cavab gəlməyəndə nə etməli olduğunu bilmək.

## İlkin şərtlər

- **Mədaxil**, **Məxaric** və **Anbarlar arası yerdəyişmə** menyuda yalnız həm `inventory.write`, həm də `inventory.read` icazəsi olan üzvə görünür. İlkin rollardan bunlar Administrator və Anbardır.
- **İnventarizasiya** və **Anbar hərəkətləri** üçün `inventory.read` lazımdır (Administrator, Mühasib, Satış, Anbar). İnventarizasiyanı saxlamaq və keçirmək üçün `inventory.write` lazımdır: bu icazə olmadan **İnventarizasiya** siyahısında **Yarat** yoxdur; mövcud qaralamada düymələr görünür, amma server rədd edir.
- Aktiv anbar və ən azı bir mal növlü məhsul ([anbarlar və inventarizasiya](stocktaking.md), [məhsullar](products.md)).

## Jurnallar

**Anbar** menyusunda **Mədaxil**, **Məxaric** və **Anbarlar arası yerdəyişmə** bəndlərinin hər biri həmin növ sənədlərin jurnalını açır.

- Sütunlar: **Vəziyyət**, **Nömrə**, **Tarix**, **Anbar** (yerdəyişmədə **Haradan (anbar)** və **Haraya (anbar)**), **Sətir sayı** və **Şərh**. Ən yeni tarix yuxarıdadır. Jurnalın bir səhifəsində 50 sənəd görünür.
- Filtrlər: **Dövr** (sənəd tarixinə görə) və **Anbar**. Yerdəyişmədə anbar hər iki tərəfə uyğun gəlir.
- Keçirilmiş sənədi açmaq üçün nömrəsinə klikləyin, sətrə iki dəfə basın və ya sətri seçib Enter, yaxud **Aç** basın.
- **Yarat** (Ins) yeni sənəd açır.
- Bu jurnallarda **Kopyala**, **Keçir**, **Silinməyə işarələ** və **Çap** düymələri hələ yoxdur.
- Nömrələmədən əvvəl keçirilmiş sənədin nömrəsi yerində "—" yazılır. Hərəkətlərinin hamısı bir növdən olmayan köhnə sənəd üç jurnalın heç birində yoxdur. **Anbar hərəkətləri**-ndən istifadə edin.

## Mədaxil, məxaric və yerdəyişmə

1. **Anbar > Mədaxil**, **Məxaric** və ya **Anbarlar arası yerdəyişmə** bəndini açın və **Yarat** basın.
2. **Anbar** seçin. Yerdəyişmədə **Haradan (anbar)** və **Haraya (anbar)** seçilir; onlar fərqli olmalıdır. Yalnız aktiv anbarlar təklif olunur.
3. Hər sətirdə **Məhsul** seçin (yalnız mallar) və **Miqdar** daxil edin (sıfırdan böyük, ən çox 4 onluq rəqəm). **Sətir əlavə et** yeni sətir açır, ən çox 500 sətir. **Anbar** və ya **Məhsul** xanasına yazmaq da olar: adı və ya kodu tam yazıb Enter basanda və ya xanadan çıxanda o seçilir. Adın bir hissəsi qəbul olunmur: xana boş qalır və altında "Seçilməyib: “…”. Siyahıdan seçin." yazılır. Seçilən məhsulun altında kodu, miqdar xanasının yanında isə vahidi görünür.
4. Mədaxildə **Vahidin maya dəyəri (ƏDV-siz)** də şirkətin əsas valyutasında daxil edilir. Məxaric və yerdəyişmə mənbə anbarın orta maya dəyəri ilə gedir.

   ![](../img/stock-documents/01-receipt.png)

5. **Keçir və bağla** (Ctrl+Enter) və ya **Keçir** basın. "Sənəd keçirilsin?" sualı açılır. Orada hər sətir (ad, kod, miqdar, vahid), sonra **Sətir sayı** və hər vahid üzrə **Cəmi miqdar** göstərilir. Mədaxildə hər sətrin vahid maya dəyəri, məbləği və **Cəmi maya dəyəri (ƏDV-siz)** də var. Aşağıdakı şəkil sətirlər suala əlavə edilməzdən əvvəl çəkilib. **Bəli** basın (Enter təsdiqləmir). **Keçir və bağla** keçirmədən sonra jurnala qaytarır; **Keçir** formanı açıq saxlayır.

   ![](../img/stock-documents/02-confirm.png)

Məxaric və yerdəyişmə formaları keçirmədən əvvəl:

![](../img/stock-documents/04-issue.png)

![](../img/stock-documents/05-transfer.png)

**Yadda saxla** düyməsi yoxdur: bu sənədlərin saxlanılan qaralaması yoxdur. **Qaralama** nişanı yalnız "hələ keçirilməyib" deməkdir: formanı bağlasanız (əvvəlcə soruşulur) və ya səhifəni yeniləsəniz, daxil etdikləriniz itir.

Yeni məxaric və yerdəyişmədə **Nömrə** və **Tarix** yerində **Keçiriləndə verilir** yazılır: hər ikisini sənəd keçiriləndə server verir. Yeni mədaxildə belə yazılan yalnız nömrədir; **Tarix** dəyişə biləcəyiniz xanadır (bax: [Mədaxilin tarixi](#mədaxilin-tarixi)).

## Mədaxilin tarixi

Yeni mədaxildə **Tarix** şirkətinizin saat qurşağı üzrə bu günlə başlayır. Əvvəlki gün seçə bilərsiniz. O, sənədin, anbar hərəkətlərinin və jurnal yazılışının tarixi olur, nömrənin ilini də o müəyyən edir. Tarix 31 gündən çox əvvələ aiddirsə, keçirməzdən əvvəlki sual ayı və ili yoxlamağı xahiş edir.

Tarix bu hallarda qəbul edilmir:

- bu gündən sonradırsa və ya 1 yanvar 2000-dən əvvəldirsə;
- mədaxildəki mallardan biri həmin anbarda o gün və ya daha sonra inventarizasiya edilib keçirilibsə: inventarizasiya o malı artıq nəzərə alıb. Bu gün həmişə qəbul edilir.

Orta maya dəyəri tarixə yox, keçirmə ardıcıllığına görə hesablanır: artıq keçirilmiş məxaric və satışların maya dəyəri dəyişmir.

## Keçirildikdən sonra

- Başlıqda, **Nömrə** və **Tarix** xanalarında yeni sənədin nömrəsi və tarixi görünür.
- Maya dəyəri 0 olan bir şey varsa, xəbərdarlıq hər belə sətri göstərir. [Maya dəyəri 0](#maya-dəyəri-0) bölməsinə baxın.
- Nişan **Keçirilib** olur və forma yazır: "Keçirildi. Sənədi artıq dəyişmək olmaz; «Mədaxil» jurnalında görünür." Məxaric və yerdəyişmədə həmin sənədin öz jurnalının adı yazılır.
- **Keçir və bağla** və **Keçir** düymələri yox olur.
- **Yarat** əsas düymə olur. O, boş sənəd açır.
- Keçirilmiş sənəd dəyişdirilmir və ləğv edilmir.
- Mədaxil və məxaric mühasibata arxa planda yazılır ([müxabirləşmələr arayışı](posting-reference.md)). Yerdəyişmə jurnala yazılış yaratmır.

![](../img/stock-documents/03-posted.png)

## Keçirmə zamanı və xəta olanda

Server işləyərkən düymələr sırasında "Keçirilir… Gözləyin." yazılır və forma kilidlənir.

**Sənəd rədd edildi.** Mesaj "Sənəd keçirilmədi:" ilə başlayır və səbəbi göstərir. Heç nə keçirilməyib. Formanı düzəldib yenidən **Keçir** basın. Qalıq çatmadıqda mesaj məhsulu göstərir: "{name} ({code}): anbarda kifayət qədər yoxdur. Mövcud: {available}, tələb olunan: {requested}." Kodu olmayan məhsulda mötərizə yazılmır. Şirkət mənfi qalığa icazə veribsə, bu rədd baş vermir ([tənzimləmələr](settings.md)).

**Aydın cavab yoxdur.** Bu, əlaqə kəsiləndə, server xəta verəndə və ya 30 saniyə ərzində cavab gəlməyəndə olur. Mesaj belədir: "Serverdən aydın cavab gəlmədi: sənəd keçirilmiş də ola bilər, keçirilməmiş də. «Keçir» düyməsini yenidən basın (bu forma onu iki dəfə keçirə bilməz) və ya «Mədaxil» jurnalını yoxlayın."

1. Formada qalın.
2. **Anbar** menyusunda sənədin jurnalını (**Mədaxil**, **Məxaric** və ya **Anbarlar arası yerdəyişmə**) yoxlayın və ya eyni formada yenidən **Keçir** basın. Həmin forma eyni sənədi iki dəfə keçirə bilməz.
3. Formanı artıq bağlamısınızsa və ya səhifəni yeniləmisinizsə, sənədi yenidən daxil etməzdən əvvəl həmin jurnalı yoxlayın. Yeni forma yeni sənəddir, ona görə eyni məhsul iki dəfə keçirilə bilər.

**Sənəd artıq keçirilib.** Forma yazır: "Bu sənəd artıq keçirilib. Yenidən daxil etməzdən əvvəl «Mədaxil» jurnalını yoxlayın." Keçirmə düymələri yox olur, **Yarat** yeni sənəd açır.

**İstinad nömrəsi.** Server nömrə göndərəndə xətanın altında "İstinad nömrəsi: …" görünür. Onu dəstək xidmətinə verin. Açıq yerdə paylaşmayın.

## İnventarizasiya

İnventarizasiyanın yaradılması, saxlanması və keçirilməsi [anbarlar və inventarizasiya](stocktaking.md#qalığı-saymaq) səhifəsində təsvir olunub. Yuxarıdakı üç sənəddən fərqləri:

- **Yadda saxla** qaralamanı saxlayır. **Keçir** və **Keçir və bağla** əvvəlcə ekrandakını saxlayır, sonra keçirir.
- Sual belədir: "İnventarizasiya keçirilsin?". Orada hər sətir **Faktiki miqdar** və vahidi ilə, həmçinin **Sətir sayı** göstərilir; miqdarlar cəmlənmir.
- **Keçir**-dən sonra nişan **Keçirilib** olur, forma "Keçirilmiş inventarizasiya dəyişdirilə bilməz." yazır və **Yadda saxla**, **Keçir** və **Keçir və bağla** düymələri yox olur. İnventarizasiya formasında **Yarat** düyməsi yoxdur: formanı bağlayıb siyahıda **Yarat** basın.
- Saxlama və keçirmə zamanı "Keçirilir… Gözləyin." yazılır.
- Keçirməyə aydın cavab gəlməyəndə ekran inventarizasiyanı yenidən oxuyur. Keçirilibsə, keçirilmiş kimi göstərilir. Yenə xəta görürsünüzsə, təkrar cəhddən əvvəl **Anbar > İnventarizasiya** siyahısında statusunu yoxlayın.
- İnventarizasiya fərqi olan hər sətir üçün jurnala yazılış yaradır ([müxabirləşmələr arayışı](posting-reference.md)).
- Yalnız aktiv anbarlar təklif olunur.

![](../img/stock-documents/06-count.png)

## Keçirilmiş sənəd

Keçirilmiş sənəd yalnız oxumaq üçün açılır və "Keçirilmiş anbar sənədi dəyişdirilə bilməz." yazılır.

- Nömrə, tarix, anbar (yerdəyişmədə iki anbar), sətirlər və varsa şərh görünür.
- Sətirlərin vahid maya dəyəri və **Ümumi maya dəyəri**, aşağıda isə yekun göstərilir. Mədaxildə vahid sütunu **Vahidin maya dəyəri (ƏDV-siz)**, məxaric və yerdəyişmədə isə **Vahidin maya dəyəri** adlanır.
- **Bağla** jurnala qaytarır. Keçirilmiş anbar sənədində **Çap**, **Əsasında yarat** və **Hərəkətlər** düymələri hələ yoxdur.

Maya dəyərlərini, "maya dəyəri 0" işarəsini və aşağıdakı xəbərdarlıqları yalnız `inventory.cost.read` icazəsi olan üzv görür (Administrator, Mühasib, Anbar). Başqalarında, məsələn Satış rolunda, maya sütunları göstərilmir.

Bu, maya dəyərini anbar sənədlərində, anbar hərəkətlərində və onların yükləmələrində gizlədir. Anbar hesabatındakı dəyərlər və əsas göstəricilərdəki anbar dəyəri də `inventory.cost.read` tələb edir. Jurnal ekranlarında və audit jurnalında maya dəyəri onları açmağa icazəsi olan hər kəsə yenə görünür.

## Maya dəyəri 0

Sıfır maya dəyəri keçirməyə mane olmur.

- Mədaxil: "Sətir {line} ({product}): vahidin maya dəyəri 0-dır. Sənəd keçirilib; bu miqdar anbarın orta maya dəyərinə 0 kimi daxil oldu."
- Məxaric və ya yerdəyişmə: "Sətir {line} ({product}): ümumi maya dəyəri 0-dır. Sənəd keçirilib; bu məhsulun mədaxilindəki maya dəyərini yoxlayın."

Xəbərdarlığı keçirmədən dərhal sonra formada və keçirilmiş sənəddə görürsünüz. Jurnal belə sənədi "maya dəyəri 0" ilə işarələyir.

## Sənəd nömrələri

Server keçirilən hər mədaxil, məxaric, yerdəyişmə və inventarizasiyaya nömrə verir.

| Sənəd | Nömrə |
|---|---|
| Mədaxil | `MD/2026/0001` |
| Məxaric | `MX/2026/0001` |
| Anbarlar arası yerdəyişmə | `YR/2026/0001` |
| İnventarizasiya | `IV/2026/0001` |

- Hər şirkətin öz nömrələri var. Dörd növün hər biri ayrıca sayılır və hər il yenidən 0001-dən başlayır.
- Nömrə keçirmə zamanı verilir. Qaralama inventarizasiyanın nömrəsi yoxdur.
- Rədd edilən və ya alınmayan keçirmə nömrə sərf etmir.
- İnventarizasiya uçotdakı qalıqdan heç nə fərqlənməsə də nömrə alır.
- Keçirilmiş sənədin nömrəsi və tarixi dəyişdirilmir.
- Məxaric və yerdəyişmədə sənəd tarixi şirkətinizin saat qurşağı üzrə keçirmə tarixidir; mədaxil formada seçilən tarixi alır. Nömrənin ili sənəd tarixinə uyğundur. Bu qaydadan əvvəl keçirilmiş sənədlərdə UTC tarixi qalır.
- Nömrələri gətirən yeniləmədən əvvəl keçirilmiş sənədlərin nömrəsi yoxdur və sonra da verilməyəcək.
- Satış fakturası anbar sənədi yaratmır. Onun öz faktura nömrəsi var.

İnventarizasiya siyahısında **Nömrə** və **Tarix** sütunları var, keçirilmiş inventarizasiyanın formasında da hər ikisi görünür. Tarixi olmayan inventarizasiya üçün siyahıda onun başlandığı vaxt göstərilir.

## Hələ ekranda yoxdur

- Mədaxil, məxaric və yerdəyişmədə saxlanılan qaralama.
- Yeni mədaxil, məxaric və yerdəyişmə formalarında şərh xanası.
- Anbar sənədləri üçün **Kopyala**, **Çap**, **Əsasında yarat** və **Silinməyə işarələ**.

## Məlum məhdudiyyətlər

- Sənədi və ya yeni formanı bağlayanda jurnal yenidən başlayır: filtrlər və səhifə itir (GH #863).

## Dil qeydi

Sitat gətirilən yazılar Azərbaycan dilindəki ekrandandır. Serverin bəzi mesajları bütün dillərdə ingiliscədir, məsələn inventarizasiyada xidmət məhsulunun rədd edilməsi.

## Əlaqəli səhifələr

- [stocktaking.md](stocktaking.md), [posting-reference.md](posting-reference.md), [not-yet-on-screen.md](not-yet-on-screen.md)
