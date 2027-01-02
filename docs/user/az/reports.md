# Hesabatlar: satış, anbar, debitor (CSV/XLSX yükləmə; qaimə PDF-i Satış sənədlərində)

## Məqsəd

Üç hesabatı (satış, anbar, debitor) oxumaq, filtrləmək və qruplaşdırmaq; həmçinin onları CSV və ya XLSX kimi yükləmək. Qaimə PDF-ləri bu ekranda deyil: onları [Satış sənədləri](sales-documents.md) ekranından çap edin. Şəkillər **AZ demo şirkəti "Nümunə Ticarət MMC"** üzərində çəkilib (AZN, ƏDV 18%): demo sənədləri bu şirkətdədir.

**Dil qeydi:** hesabat ekranı **EN / AZ** seçiminə uyğun dəyişir. Bu səhifə Azərbaycan dilindəki ekranı təsvir edir. Hesabat rədd edildikdə səbəb ekranın dilində yazılır; proqramda cümləsi olmayan imtina serverin ingiliscə mətnini və kodunu göstərir. Əlaqə itəndə "Server cavab vermədi." yazılır. Şəkillər Azərbaycan dilindəki ekranı göstərir.

## İlkin şərtlər

- İcazələr: Satış tabı `reporting.sales`, Anbar tabı `reporting.stock`, Debitor borcları tabı `reporting.receivables`, yükləmə düymələri əlavə olaraq `reporting.export` tələb edir. Administrator və Mühasibdə hamısı var; Satış rolunda yalnız `reporting.sales` var (fayla yükləmə yoxdur).
- Qaimə PDF endpoint-i (`GET /api/sales/invoices/{id}/pdf`) üçün `sales.read` icazəsi lazımdır. Onun düyməsi bu ekranda deyil, **Satış sənədləri**ndədir (aşağıda addım 6); `sales.read` həm Administratorda, həm Satış rolunda var.
- Demo qaimələrin tarixi demo məlumatların yaradıldığı gündən 2–75 gün əvvələ düşür: satış hesabatında "Başlanğıc" tarixini genişləndirmək lazım gələ bilər (şəkil 1-dəki kimi).

## Bütün hesabatlar

Üç hesabat, **Dövriyyə-qalıq cədvəli** və **Hesab kartı** eyni quruluşdadır: parametrlər, sonra **Yarat** (Ctrl+Enter), **Çap** (brauzerin çap pəncərəsi) və hesabatda varsa **CSV** və **XLSX**. Cədvəlin üstündəki sətir rəqəmlərin nə vaxt yaradıldığını və neçə sətir olduğunu göstərir. Üç hesabatda rəqəmlərin nəyə aid olduğu da yazılır; Hesab kartında dövr və hesab, Dövriyyə-qalıq cədvəlində dövr göstərilir.

Kağızda bu hesabatların hər biri və **Ay sonu** şirkətin adı, VÖEN-i və çap vaxtı ilə başlayır; **Ay sonu** ayı da yazır.

Çap olunan səhifədə başlıq, həmin sətir və cədvəl olur. Yuxarı panel, pəncərələr zolağı, yan menyu, hesabat tabları, parametrlər və düymələri, aşağıdakı sətir və yeniləmə bildirişi çap olunmur. Ekran tünd mövzuda olsa da, çap açıq mövzuda çıxır. Yekun cəm hər səhifənin ayağında deyil, bir dəfə, axırıncı sətirdən sonra çap olunur (`components.css`, `screenFixes.test.ts`).

## Böyük hesabatlar növbə ilə hazırlanır

Hesabat serverin yaddaşında qurulur. Ona görə tətbiq **bir vaxtda bir böyük hesabat** hazırlayır, serverdəki bütün şirkətlər üçün. Qalanları gəldikləri sıra ilə gözləyir.

**Nə gözləyir:** üç hesabat və anbarın jurnalla müqayisəsi, **Məhsul üzrə satış**, **Məhsul üzrə gəlir**, **Dövriyyə-qalıq cədvəli**, bütöv oxunan pul siyahıları (bir aydan uzun müddətin xərcləri, köçürmələri və sahibkarın pulu, təchizatçılara borcunuz, saxlanılan avanslar, köhnə borclar) və siyahıların bütün **CSV** və **XLSX** yükləmələri. **Hesab kartı**, **Jurnala yazılmayan əməliyyatlar** və səhifə-səhifə gələn müştəri və təchizatçı ödənişləri siyahıları gözləmir.

**Satış gözləmir.** O, bu növbəyə heç vaxt düşmür. Kassirin satış zamanı oxuduqları da: bir günün ödənişləri, bir qaimənin ödənişləri, bir müştərinin köhnə borcları və mağazanın öz xərcləri. Xərclərin siyahısı və **Köçürmələr və sahibkarın pulu** siyahısı (**Pul vəsaitləri**) da bir aya qədər olan dövr üçün gözləmir; daha uzun dövr növbə gözləyir.

### Gözləyərkən

**Əsas göstəricilər**də və hesabatlarda ekranda **Göstəricilər hesablanır…** yazılır. **Əsas göstəricilər**də bu, rəqəmlərin çıxacağı yerdədir, menyu işləyir. Hesabatda rəqəmlərin üstündə dayanır. Üç hesabatda **Yarat**, **Əsas göstəricilər**də isə **Yenilə** düyməsini heç nəyi dəyişmədən yenidən basanda köhnə rəqəmlər onun altında qalır. **Məhsul üzrə satış**, **Məhsul üzrə gəlir** və **Dövriyyə-qalıq cədvəli**ndə isə yeniləri gələnə qədər gizlənir. Pul siyahısında bu yazılmır (boz yüklənmə zolaqları görünür), yükləmədə isə fayl və ya bildiriş gələnə qədər heç nə görünmür. Geri sayım və növbə nömrəsi yoxdur.

### Məşğuldur

Sorğu ən çoxu 30 saniyə gözləyir. Ən çoxu 8 sorğu gözləyir, onların da ən çoxu 3-ü bir şirkətdən olur. Yer tapmayan və ya növbəsi çatmayan sorğuda sarı rəngdə yazılır:

> **Başqa böyük hesabat hazırlanır. Bir az sonra yenidən cəhd edin.**

Bu, xəta deyil və heç nə itmir. Bir azdan **Yenidən cəhd et** basın.

- **Əsas göstəricilər**də bunu yalnız rəqəmlərin yeri yazır. Menyu və **Diqqət tələb edir** işləyir. Rəqəmlər artıq var idisə, **Dövr** və **Yenilə** qalır.
- **Anbar** tabında sətirlər gələ, jurnalla müqayisə isə rədd edilə bilər. Onda **Anbarın dəyərini jurnalla müqayisə etmək alınmadı:** və səbəb yazılır. Sətirlər yerində qalır.
- Yükləmədə bu cümlə **Bir az gözləyin** başlıqlı pəncərədə çıxır. **Tamam** basın, sonra **CSV** və ya **XLSX** düyməsini yenidən basın.

Bu üç rəqəmi administratorunuz dəyişə bilər: [Large reports](../../self-hosting.md#large-reports) (ingiliscə).

### Məlumat çox böyükdür

Bir hesabata serverdə olandan çox yaddaş lazım ola bilər. Mesaj qırmızı rəngdə çıxır:

> **Bir hesabat üçün məlumat çox böyükdür. Daha qısa dövr seçin və ya filtr əlavə edin.**

**Yenidən cəhd et** düyməsi yoxdur, çünki eyni sorğu eyni cavabı verir. Daha az məlumat istəyin:

| Ekran | Nəyi daraltmaq olar |
|---|---|
| **Satış** | **Başlanğıc** və **Son** (daha qısa dövr); **Müştəri**; **Məhsul** |
| **Anbar** | **Parametrlər…**: **Anbar**, **Məhsul adının hissəsi** |
| **Debitor borcları** | **Müştəri** |
| **Məhsul üzrə satış**, **Məhsul üzrə gəlir** | **Başlanğıc** və **Son**; **Anbar**; **Məhsul axtar** |
| **Dövriyyə-qalıq cədvəli** | dövr |

Buradakı filtrlərin hamısı eyni dərəcədə kömək etmir. **Anbar** hesabatında **Anbar** və **Məhsul adının hissəsi**, **Debitor borcları**nda **Müştəri**, **Məhsul üzrə satış** və **Məhsul üzrə gəlir**də isə **Məhsul axtar** yalnız cavabı kiçildir: proqram yenə əvvəlcə hər şeyi oxuyur. Ona görə mesaj qala bilər. Onda administratora deyin.

Filtrlərin çoxu dəyişən kimi hesabatı yeniləyir. **Anbar**da **Parametrlər…** pəncərədəki **Yarat** basılanda tətbiq olunur. Yükləmə ekrandakı filtrləri işlədir.

**Əsas göstəricilər**də filtr yoxdur. Onun mesajı belədir: **Göstəriciləri burada hesablamaq üçün məlumat çox böyükdür. Hesabatlar bölməsindən lazım olan hesabatı açın və dövr və ya filtrlə daraldın.**

**Qaimə siyahısının yükləməsi** (**Satış sənədləri** və **Qaytarmalar**) siyahının bütün sənədlərini verir, ən çoxu 99 999 sənəd, digər yükləmələrdə olduğu kimi. Daha çox olanda pəncərə yazır: **Fayla 100 000 və ya daha çox sətir düşür. Filtri daraldıb yenidən cəhd edin.**

Nadir halda çox böyük bir hesabat yenə tətbiqi dayandıra bilər. Onda Docker onu yenidən işə salır. Hesabatı yenidən istəməzdən əvvəl daraldın.

Mənbə: `HeavyReadGate.cs`, `HeavyReadMiddleware.cs`, `HeavyRead()` ilə işarələnmiş marşrutlar, `SalesExportEndpoints.cs`, `ReportService.cs`, `ProductReports.cs`, `DashboardPage.tsx`, `ReportsPage.tsx`, `ExportLinks.tsx`; [self-hosting: Large reports](../../self-hosting.md#large-reports).

## Müştəri və ya məhsul seçimi

**Satış** tabında iki məcburi olmayan xana var: **Müştəri** və **Məhsul**. **Debitor borcları** tabında **Müştəri** xanası var. Boş xanada **Hamısı** yazılır: bu, filtr olmadığını bildirir (bütün müştərilər və ya bütün məhsullar). Satış tabındakı müştəri ilə Debitor borcları tabındakı müştəri ayrıca seçilir.

1. Xanaya yazın. Yazmağı dayandırdıqdan az sonra altında ən çoxu 10 uyğun qeyd çıxır. Minimum simvol sayı yoxdur: boş xanada aşağı ox düyməsini bassanız, 10 qeyd göstərilir.
2. Qeydə klikləyin, ya da ox düymələri ilə üzərinə gəlib **Enter** basın. Yazandan sonra bir sətir seçilmiş olur və **Enter** onu götürür (boş xanada aşağı ox düyməsini bir də basmayınca heç bir sətir seçilmir): tam adını və ya kodunu yazdığınız qeyd (iki belə qeyd varsa, yuxarıdakı), yoxdursa birinci sətir. Tam yazdığınız qeyd 10 sətrə düşməyibsə, siyahının başına qoyulur. Hesabat bu filtrlə yenidən yüklənir və cədvəlin üstündəki sətirdə **Müştəri: …** və ya **Məhsul: …** görünür.
3. Daha uzun siyahı üçün **…** düyməsini və ya **F4** basın. **Axtar** xanası olan seçim pəncərəsi açılır və ən çoxu 50 qeyd göstərir. Pəncərədə **{count} tapıldı**, səhifə dolu olanda isə **İlk 50 nəticə** yazılır: onda siyahını daraltmaq üçün daha çox yazın. Şirkətinizdə qruplar varsa, qruplar üzrə də baxa bilərsiniz. Sətri seçib **Enter** basın, iki dəfə klikləyin, ya da **Seç** basın. Bu pəncərədən yeni qeyd yaratmaq olmur.
4. Filtri götürmək üçün xanadakı mətni silin.

**Axtarış nəyə baxır.** Məhsullarda: kod, artikul və ad. Müştərilərdə: ad və VÖEN. Şirkətinizin öz mətn sahələri filtrlənən kimi işarələnibsə, onlarda da axtarılır. Bir neçə söz istənilən sıra ilə yazıla bilər: hər biri eyni sahənin istənilən yerində tapılır, məsələn, "boya 10" yazanda "Boya ağ 10 l" tapılır. Böyük və kiçik hərf fərqlənmir; `i`, `ı`, `I` və `İ` eyni hərf sayılır; `e` və `ə`, `s` və `ş`, `c` və `ç`, `o` və `ö`, `u` və `ü`, `g` və `ğ` də eyni sayılır: "sefeq" yazanda "Şəfəq" tapılır. Siyahı əlifba sırası ilə deyil. Aktiv olmayan qeydlər və silinmək üçün işarələnmiş məhsullar da siyahıda olur.

**Yazılmış mətn.** Siyahı açıq olanda **Enter** seçilmiş sətri götürür (2-ci addım). Xanadan çıxsanız və ya siyahı olmayanda **Enter** bassanız, mətn yalnız bir qeydin tam adı və ya tam kodu olduqda götürülür (VÖEN kifayət deyil). Əks halda xana boş göstərilir, altında **Seçilməyib: “…”. Siyahıdan seçin.** yazılır və hesabat süzülmür. Cədvəlin üstündəki sətrə baxın: filtr yalnız orada müştərinin və ya məhsulun adı yazılanda tətbiq olunub. Seçimdən sonra yenidən yazsanız, seçim götürülür və hesabat onsuz yüklənir.

**Uyğun qeyd yoxdursa və ya axtarış alınmırsa.** Hər iki halda xananın altında siyahı çıxmır; yuxarıdakı **Seçilməyib** qeydi yalnız Enter basanda və ya xanadan çıxanda görünür. Seçim pəncərəsi uyğun qeyd olmayanda **Heç nə tapılmadı.** yazır, axtarış alınmayanda isə xəta mətnini göstərir. Axtarış üçün məhsullarda `catalog.read`, müştərilərdə `parties.read` icazəsi lazımdır; bu iki tabı aça bilən bütün başlanğıc rollarda hər iki icazə var.

**Yükləmələr.** **CSV** və **XLSX** faylında ekrandakı süzülmüş rəqəmlər olur. Faylın adında və sütunlarında seçilmiş müştəri və ya məhsul göstərilmir; faylı başqasına verirsinizsə, bunu ayrıca qeyd edin.

**Üzləşdirmə.** O, seçilmiş müştəri və ya məhsula yox, həmişə bütün hesabata aiddir. Satış tabı bunu qeyddə yazır; Debitor borcları tabında belə qeyd yoxdur.

### Anbar hesabatının məhsul xanası

**Anbar** tabında xana fərqlidir: **Parametrlər…** pəncərəsindəki **Məhsul adının hissəsi**. Xanaya sərbəst yaza bilərsiniz; filtr məhsulun **adının** hissəsinə baxır. Siyahıdan məhsul seçsəniz, onun adı xanaya yazılır, ona görə adında bu mətn olan başqa məhsullar da daxil olur. Seçmədən yazdığınız kod və ya artikul yalnız adlarla müqayisə edilir. Filtr **Yarat** basılanda tətbiq olunur və bu brauzerdə yadda saxlanılır.

## Yükləmələrdə düstura oxşayan mətn

Bu, yalnız hesabatlara deyil, tətbiqdəki bütün **CSV** və **XLSX** yükləmələrinə aiddir. `=`, `+`, `-` və ya `@` ilə (boşluqlardan sonra və ya tam enli formada da), yaxud tabulyasiya və ya sətir keçidi ilə başlayan mətn xanasının əvvəlinə apostrof `'` əlavə olunur ki, cədvəl proqramı onu icra etməsin, mətn kimi göstərsin. Mətnin içində vergül, nöqtəli vergül, tabulyasiya və ya sətir keçidindən sonra bu simvollardan biri gələndə də belə olur. Məsələn, `-Nümunə` adı faylda `'-Nümunə` kimi yazılır. Rəqəm xanaları mətn deyil və bu qayda ilə dəyişdirilmir. Faylı başqa sistemə yükləyirsinizsə, apostrofu silin.

## Addımlar

1. **Hesabatlar bölməsini açın** və alt menyuda **Satış təhlili**, **Anbar qalıqları** və ya **Debitor borcları** seçin; hər biri öz tabını açır. Ekranın başlığı hesabatın adıdır, məsələn, **Satış təhlili**. Yalnız baxa bildiyiniz tablar görünür: **Satış**, **Anbar**, **Debitor borcları**. Satış tabında filtrlər: **Başlanğıc** (tarix), **Son** (tarix), **Qruplaşdırma** (Müştəri, Məhsul, Ay), habelə məcburi olmayan **Müştəri** və **Məhsul** ([yuxarıya baxın](#müştəri-və-ya-məhsul-seçimi)). "Başlanğıc" tarixini geriyə çəkin ki, köhnə demo sənədləri də düşsün:

   ![](../img/reports/01-sales.png)

2. **Məhsula görə qruplaşdırma.** "Qruplaşdırma" seçimində **Məhsul** seçin — sütunlar: Məhsul, **ƏDV-siz məbləğ**, **ƏDV**, **ƏDV daxil məbləğ**, **Miqdar**; sonunda "Cəmi" sətri:

   **Vahidlər.** **Satış** və **Anbar** tablarında miqdar vahidi ilə birlikdə göstərilir. Müxtəlif vahidləri toplamalı olan cəmi, ara cəmi və ya satış sətrində miqdarın yerinə "—" yazılır. **CSV** və **XLSX** fayllarında vahid ayrıca **Unit** sütunundadır və ingiliscə yazılır (Piece, Kilogram). Orada qarışıq sətrin miqdar xanası boşdur. API-də belə miqdar `null` olur (`quantityText.ts`, `ReportTables.cs`, `ReportingWire.cs`).

   ![](../img/reports/02-sales-by-product.png)

3. **Anbar hesabatı.** **Anbar** tabına keçin. Qalıqlar anbarlar üzrə göstərilir, hər anbarın altında onun məhsulları olur: hər sətirdə **Miqdar** və **Dəyər**, anbar sətrində anbarın ara cəmi, sonda **Cəmi** sətri. Məhsulları gizlətmək və ya açmaq üçün anbarın adına klikləyin. Mənfi rəqəm qırmızı rəngdədir. Bu günün hesabatında **Miqdar**dan sonra daha iki sütun var: **Rezervdə** (açıq sifarişlərin və onlardan yaradılmış qaralama qaimələrin tutduğu miqdar) və **Sərbəst** (miqdardan rezerv çıxılır; rezerv qalıqdan çoxdursa, mənfi olur). Anbarı olmayan sifarişlərin məhsulları **Anbarsız** sətrindədir. Qalığı olmayan, amma rezerv edilmiş məhsul 0 miqdarla göstərilir. Keçmiş tarixdə bu sütunlar olmur, **Miqdar** göstəricisi söndürüləndə də gizlənir. **Yarat** hesabatı yenidən oxuyur.

   ![](../img/reports/03-stock.png)

   **Parametrlər…** hesabatın nə göstərdiyini saxlayır; pəncərədəki **Yarat** düyməsi basılana qədər heç nə dəyişmir:
   - **Tarixə** (qalıqların tarixi; yadda saxlanılmır: yeni açılan hesabat bu gündən başlayır);
   - **Qruplaşdırma**: **Anbar, sonra məhsul** və ya **Məhsul, sonra anbar**;
   - **Anbar** (biri və ya hamısı) və **Məhsul adının hissəsi**;
   - **Göstəricilər**: Miqdar, Dəyər (ən azı biri açıq qalır);
   - **Göstərilsin**: **Detal sətirləri** (söndürülübsə yalnız qrup sətirləri), **Yekun cəm**, **Mənfi rəqəmlər qırmızı rəngdə**;
   - **Seriya və vəziyyətlər** (qalığın bir hissəsi [seriya](series.md) üzrədirsə və ya «Yeni»-dən başqa vəziyyətdədirsə, təklif olunur).

   **Seriya və vəziyyətlər** seçiləndə seriya üzrə uçotda olan məhsulun altında hər seriya üçün ayrıca sətir olur: əvvəl **Seriyasız**, sonra ada görə. Seriya sətrində yalnız miqdar göstərilir: rezerv, sərbəst miqdar və dəyər seriyalar üzrə aparılmır. Sətirləri yığmaq üçün məhsulun yanındakı oxa klikləyin. Şirkətdə mal vəziyyətləri işlədilirsə, vəziyyətlər miqdarın altında yazılır. **Satmağa yoxdur** bütün qalığı satıla bilməyən vəziyyətlərdə olan məhsulu göstərir. **Sərbəst** yenə miqdardan rezerv çıxılmaqla hesablanır, ona görə satıla bilməyən mal da ora daxildir. Anbar və **Cəmi** sətirlərində seriya və vəziyyət rəqəmləri yoxdur. Bölgü üçün `inventory.read` lazımdır.

   Düymələrin altındakı sətir hansı parametrlərin tətbiq olunduğunu göstərir. Tarixdən başqa hər şey bu brauzerdə, hər istifadəçi üçün ayrıca yadda saxlanılır. Anbar və ya məhsul filtri qoyulubsa, cəmlər süzülmüş sətirlərin cəmidir, jurnalla müqayisə isə göstərilmir. Yüklənən fayllar tarixə, qruplaşdırmaya və filtrlərə uyğundur; onlarda həmişə anbar, məhsul, miqdar, vahid və dəyər sütunları (dəyər: aşağıya bax), bu gün üçün isə rezervdə və sərbəst sütunları da olur. **Seriya və vəziyyətlər** seçiləndə bölünən sətirdən sonra hər seriya və vəziyyət üçün bir sətir gəlir. Ekranda onun miqdarı **Miqdar** sütunundadır, fayllarda isə **Of which** sütunundadır.

   **Dəyər** anbarın maya dəyəridir. Server onu yalnız `inventory.cost.read` ilə (və `reporting.stock` ilə) göstərir. Bu hüquq olmasa hər pul məbləği hesabatdan və onun CSV və XLSX fayllarından buraxılır: **Dəyər** sütunu, dəyər üzrə aralıq yekunlar və yekun, jurnalla müqayisə. Miqdarlar qalır, anbar sətirlərində və **Cəmi** sətrində də, sorğu uğurla bitir. Veb boş və ya sıfır dəyər sütunu göstərmir, hesabatın parametrləri pəncərəsi isə **Miqdar** və **Dəyər** açarlarını təklif etmir (`StockReportTable.tsx`, `StockSettingsDialog.tsx`, `StockReport.test.tsx`, `StockValueVisibilityTests.cs`, PR #1042). Azərbaycan mətnini ana dilində oxuyan yoxlamayıb. Keçmiş günün dəyəri satışın yazıldığı vaxt məlum olan maya dəyəri ilə hesablanır.

4. **Debitor borclar və yaşlanma.** **Debitor borcları** tabında filtrlər: **Tarixə** və məcburi olmayan **Müştəri**. Sütunlar: Müştəri, **Vaxtı çatmayıb**, **1-30**, **31-60**, **61-90**, **90+** (gecikmə günləri), **Artıq ödəniş**, Cəmi:

   ![](../img/reports/04-receivables-ageing.png)

   Həmin tarixdə müştərilərin [köhnə proqramdakı avanslarından](old-debts.md#qaiməni-avansdan-ödəmək) pul qalıbsa, hesabatın altında **Köhnə proqramdakı avanslar** cədvəli bu qalığı göstərir. O, yuxarıdakı borclardan çıxılmayıb. Fayllarda bu məbləğ sonuncu **Old advance** sütunundadır; avansı olan, borcu olmayan müştəri ayrıca sətirdə yazılır.

5. **CSV/XLSX yükləmə (işləyir).** Hər tabda **Yarat** və **Çap** düymələrinin yanında **CSV** və **XLSX** linkləri görünür (`src/Web/erpcore-web/src/pages/ReportsPage.tsx`, `reporting.export` icazəsi tələb edir):

   ![](../img/reports/05-export-buttons.png)

   Klikləmək faylı yükləyir — məsələn `sales-2026-12-01-2026-12-09-customer.csv` — və tab hesabatda qalır. Klik linkin ünvanına keçmir: tətbiq faylı əvvəlcə özü alır, sonra serverin verdiyi adla yükləmələr qovluğuna saxlayır (`src/Web/erpcore-web/src/components/ExportLinks.tsx`). Yükləmə rədd edilsə və ya alınmasa, hesabatda qalırsınız və mesaj çıxır: **Fayla 100 000 və ya daha çox sətir düşür. Filtri daraldıb yenidən cəhd edin.**, **Bunu fayla yükləmək üçün icazəniz yoxdur.**, **Faylı yükləmək mümkün olmadı.** və ya [böyük hesabatlar](#böyük-hesabatlar-növbə-ilə-hazırlanır) barədə iki cümlədən biri. Eyni fayl hələ alınarkən ikinci klik heç nə etmir. Ctrl, Cmd, Shift və ya Alt ilə klik brauzerin öhdəsinə qalır: o, linki özü açır, məsələn yeni tabda; service worker `/api`-ni şəbəkəyə buraxır (PR #169), ona görə həmin sorğu serverə çatır.

6. **Qaimə PDF-i.** **Satış > Satış sənədləri**ni açın, **təsdiqlənmiş** sətri seçib **Çap** basın, ya da qaiməni açıb **Çap: Qaimə** basın ([satış sənədləri](sales-documents.md)). Fayl `GET /api/sales/invoices/{id}/pdf` ünvanından gəlir (`sales.read` icazəsi). Aşağıdakı şəkildə AZ demo şirkətinin **FV/2026/0014** demo qaiməsinin yuxarı hissəsi görünür. Çap olunan sözlər interfeys dilindən yox, şirkətin ölkəsindən asılıdır: Azərbaycandakı şirkət üçün Azərbaycan dilində, Ukrayna, Polşa və Almaniya üçün həmin ölkənin dilində, qalan ölkələr üçün ingiliscə. Şəkil bu dəyişiklikdən əvvəl çəkilib və köhnə mətni göstərir:

   ![](../img/reports/06-invoice-pdf.png)

   **Qeyd:** `/api/sales/invoices/{id}/pdf` ünvanını daxil olmuş tabın ünvan sətrində açmaq da indi işləyir, çünki service worker `/api`-ni şəbəkəyə buraxır (PR #169). Ekran düyməsi bundan asılı deyil: o, baytları `fetch` ilə alıb blob-dan saxlayır.

## Gözlənilən nəticə

- Hər tab öz cədvəlini və cəmi sətrini göstərir; cəmilər bütün dövrü əhatə edir, bir səhifəni yox.
- **CSV/XLSX:** yükləmə endpoint-ləri (`GET /api/reporting/{tab}/export`) məbləğləri fayla onluq dəqiqliklə yazır və ekrandakı linklər faylı yükləyir: tətbiq onu alıb saxlayır (addım 5).
- **Qaimə PDF:** **Satış sənədləri**ndə **Çap** ilə, ya da `GET /api/sales/invoices/{id}/pdf` ilə — daxil olmuş sessiya və ya bearer token ilə.

### Uyğunlaşma (reconciliation) bannerləri

Serverin göndərdiyi vəziyyətə görə cədvəlin üstündə banner çıxa bilər:
- "Jurnala yazılır (N sənəd)" — N sənədin mühasibatlaşdırması hələ gedir; rəqəmlər jurnala çatanda fərq yox olur.
- "N əməliyyat jurnala yazılmadı — jurnaldakı yazılış xətalarına baxın" — **Hesabatlar > Jurnala yazılmayan əməliyyatlar** səhifəsinə baxın ([aşağıda](#jurnala-yazılmayan-əməliyyatlar)).
- "Subuçot ilə jurnal arasında fərq: X AZN" — **Satış** və **Debitor borcları** tablarında subuçot ilə jurnal arasında X fərq var. Məbləğlər şirkətin valyutasında göstərilir; AZN nümunədir.

**Anbar** tabında əvvəlcə sətirlər görünür, jurnalla müqayisə onlardan sonra gəlir. O gələnə qədər sətirdə "Anbarın dəyəri jurnalla müqayisə edilir…" yazılır. Müqayisə alınmasa, bunu bildirən mesaj və **Yenidən cəhd et** düyməsi çıxır; sətirlər yerində qalır.

Filtrsiz hesabat anbarın dəyərini jurnalla belə müqayisə edir:
- "Anbarın dəyəri jurnalla üst-üstə düşür: X AZN" — fərq yoxdur.
- "X AZN fərq inventarizasiyadan yaranıb" — fərqin hamısı inventarizasiyadandır. İnventarizasiyanın nəticəsi artıq anbar qalığında var; bu fərq jurnalda yoxdur, bu imkan əlavə edilməzdən əvvəl təsdiqlənmiş inventarizasiyalar isə jurnala heç vaxt yazılmır: mühasibinizə bildirin.
- "Anbar ilə jurnal arasında fərq: X AZN" — fərqin hamısının və ya bir hissəsinin səbəbi burada görünmür. Hesabatı bir neçə dəqiqədən sonra yenidən açın; fərq qalarsa, mühasibinizə bildirin. Jurnalı oxumaq icazəsi olana bu mesajda və yuxarıdakında «yenidən açın» və «mühasibinizə bildirin» əvəzinə **Ay sonu** keçidi göstərilir.

Anbar və ya məhsul filtri tətbiq olunubsa, bu müqayisə göstərilmir.
- Qeyd: "Üzləşdirmə yalnız filtrsiz hesabat üçün göstərilir."

## Məhsul üzrə satış və Məhsul üzrə gəlir

Bunlar ayrıca iki ekrandır. **Satış** tabının məhsul üzrə qruplaşdırılması deyil.

- **Məhsul üzrə satış** üçün `reporting.sales` lazımdır (Administrator, Mühasib, Satış, Satıcı-menecer).
- **Məhsul üzrə gəlir** üçün `reporting.sales` və `inventory.cost.read` lazımdır (Administrator, Mühasib).
- **CSV** və **XLSX** üçün əlavə olaraq `reporting.export` lazımdır (Administrator, Mühasib).
- Yerlərlə məhdudlaşdırılmış üzv hesabatı aça bilmir: **Bu hesabata baxmaq icazəniz yoxdur.**

1. **Satış > Məhsul üzrə satış** və ya **Satış > Məhsul üzrə gəlir** açın (**Hesabatlar** qrupunda). **Hesabatlar** bölməsində də hər ikisi var. Dövr bu ayın əvvəlindən bu günə qədərdir.
2. **Anbar** (və ya **Bütün anbarlar**), **Başlanğıc** və **Son** seçin. Hesabat dərhal yenilənir. Anbarsız qaimə yalnız **Bütün anbarlar** seçiləndə sayılır.
3. **Məhsul axtar** xanasına adın və ya kodun bir hissəsini, yaxud barkodu tam yazın. **Axtarışı təmizlə** axtarışı silir.
4. **Məhsul üzrə satış**: **Məhsul**, **Kod**, **Vahid**, **Miqdar**, **Məbləğ**. ƏDV olduqda sütunlar **Məbləğ, ƏDV-siz**, **ƏDV** və **ƏDV daxil məbləğ** olur.
5. **Məhsul üzrə gəlir**: **Satış məbləği** (ƏDV-siz), **Maya məbləği** və **Gəlir**. **Gəlir** satışdan mayanı çıxandan qalandır.
6. **Müqayisə qiyməti** xanasında **Maya dəyəri** qalsa, maya mal anbardan çıxanda yazılan dəyərdir. Qiymət siyahısı seçsəniz, maya = siyahı qiyməti × miqdar; hər satış üçün həmin günün qiyməti götürülür. Yalnız şirkətin valyutasında olan siyahılar təklif edilir, o da `catalog.read` olanda.
7. Satış gününə siyahıda qiyməti olmayan məhsulda **qiymət yoxdur** yazılır. O, maya və gəlir cəminə daxil olmur; **Cəmi** altındakı sətir belə məhsulların sayını və satış məbləğini göstərir. Xidmətin mayası yoxdur.
8. Hesabat 100 sətir göstərir. **Daha … sətir göstər** növbətiləri əlavə edir. Cəmlər yalnız ekrandakı sətirlərə deyil, bütün hesabata aiddir. Axtarışdan sonra isə yalnız tapılan məhsullara aid olur (**Cəmi: tapılanlar**). **Çap** yalnız ekrandakı sətirləri çap edir.
9. **CSV** və ya **XLSX** basın: filtrdən keçən bütün sətirlər yüklənir.

**Nə sayılır:** **verilmə tarixi** dövrə düşən təsdiqlənmiş qaimələr və kredit qaimələri. Qaytarmalar və kredit qaimələri öz dövründə çıxılır. Müxtəlif vahidləri toplayan miqdar "—" kimi göstərilir.

Mənbə: `SalesByProductPage.tsx`, `IncomeByProductPage.tsx`, `ProductReportFrame.tsx`, `useProductReport.ts`, `navigation.ts`, `ProductReportEndpoints.cs`, `ProductReports.cs`.

## Dövriyyə-qalıq cədvəli

PR #276 ilə əlavə olunub. `ledger.read` icazəsi lazımdır (Administrator və Mühasib rolları).

1. **Hesabatlar > Dövriyyə-qalıq cədvəli** açın. Cari ay açılır. Hər hesab üçün **İlkin qalıq**, **Dövriyyə** və **Son qalıq** göstərilir, hər biri **Debet** və **Kredit** ilə; **Cəmi** sətri onları toplayır, tire boş deməkdir. Dövrdə yazılışı olmayan, amma qalığı olan hesab da göstərilir. Telefonda hər hesab ayrıca kartdır, yekunlar ekranın aşağısında qalır.
2. Lazımdırsa başqa dövr seçin. İlkin qalıq başlanğıc tarixindən əvvəlki yazılışlardır; başlanğıc tarixi yoxdursa, ilkin qalıq yoxdur. Debet krediti, son qalıq isə ilkin qalıq + dövriyyəni tutanda cədvəlin üstündə **Cəmlər uyğundur** yazılır. **Cəmlər uyğun gəlmir** yazılırsa, bu rəqəmləri istifadə etməyin: dəstək xidmətinə bildirin. Hesabın koduna klikləsəniz, həmin dövr üçün hesab kartı açılır.
3. Jurnala yazılmamış əməliyyatlar varsa, onların sayı xəbərdarlıq kimi göstərilir; rəqəmlər natamam ola bilər.

Bu ekranda yükləmə düyməsi yoxdur.

## Hesab kartı

`ledger.read` icazəsi lazımdır. Jurnal hər dəfə bir hesab üzrə oxunur.

1. **Hesabatlar > Hesab kartı** açın və **Hesab** seçin. Cari ay açılır: **İlkin qalıq**, ən köhnədən başlayaraq sətirlər (**Tarix**, **Təsvir**, **Debet**, **Kredit**, **Qalıq debet**, **Qalıq kredit**), sonra **Dövriyyə** və **Son qalıq**.
2. Lazımdırsa başqa dövr seçin. Başlanğıc tarixi yoxdursa, ilkin qalıq sətri olmur. Jurnala düşməyən yazılışlar varsa, xəbərdarlıq onların sayını göstərir.
3. Bütün yazılışı hesabları ilə görmək üçün təsvirə klikləyin.

Ekran bir dəfəyə 100 sətir göstərir; **Daha 100 sətir göstər** növbətiləri əlavə edir. **Dövriyyə** və **Son qalıq** həmişə bütün dövrə aiddir. **Çap** yalnız ekranda açılmış sətirləri çap edir və bunu yazır. Ləğv düyməsi və fayla yükləmə yoxdur.

## Jurnala yazılmayan əməliyyatlar

`ledger.read` icazəsi lazımdır.

1. **Hesabatlar > Jurnala yazılmayan əməliyyatlar** açın. Hər sətir jurnala yazılmamış bir sənəddir, səbəbi ilə birlikdə.
2. Həll olunanları da görmək üçün **Həll olunanları da göstər** seçin.
3. Səbəb aradan qaldırılandan sonra **Hamısını təkrar et** düyməsini basın (`ledger.manage` icazəsi lazımdır). Şirkətin bütün açıq yazılışları ən köhnədən başlayaraq yenidən jurnala yazılır. Sonra ekran neçəsinin yazıldığını, neçəsinin açıq qaldığını göstərir; açıq qalanların səbəbi siyahıdadır.

Minlərlə sətir olanda bu bir qədər çəkir. Yarımçıq qalsa, yazılanlar yazılmış qalır: qalanı üçün düyməni yenidən basın. Siyahıda sənədin nömrəsi yox, mənbənin daxili ID-si göstərilir.

### Jurnal yazılışı olmayan sənədlər

Eyni səhifədəki ikinci siyahıdır. Həmişə boş olmalıdır. Orada 15 dəqiqədən çox əvvəl qeydə alınmış, amma nə jurnalda, nə də yuxarıdakı siyahıda olan sənədlər göstərilir: onları heç nə rədd etməyib, yazılışı sadəcə gəlib çatmayıb. Administratora xəbər verin. **Hamısını təkrar et** düyməsi onlara təsir etmir.

Ən çoxu 200 ən köhnə sənəd göstərilir, ümumi say cədvəlin üstündədir. Yazılışı olmamalı olan sənədlər siyahıya düşmür: anbarlararası köçürmə, maya dəyəri sıfır olan mal, sıfır məbləğli faktura.

İnventarizasiyalar üçün məhdudiyyət var:

- Jurnaldakı ən köhnə inventarizasiyadan əvvəlki inventarizasiya göstərilmir. İnventarizasiyalar əvvəllər jurnala yazılmırdı, ona görə köhnələri xəta deyil.
- Jurnalında heç bir inventarizasiya olmayan şirkətə inventarizasiya barədə xəbərdarlıq edilmir. İlk inventarizasiyanın yazılışı çatmasa, bu siyahı onu göstərmir. İlk inventarizasiyadan sonra yazılışı **Hesab kartı** səhifəsində özünüz yoxlayın.

## Tez-tez rast gəlinən xətalar

| Kod | Ekrandakı mesaj | Səbəb və həll |
|---|---|---|
| `reporting.request_invalid` (400) | "Hesabat yüklənmədi: The period starts after it ends." | Başlanğıc tarixi Son tarixindən sonradır. |
| `reporting.request_invalid` (400) | "Hesabat yüklənmədi: A date is yyyy-MM-dd." | Tarix formatı səhvdir (məsələn 2026-12-08). |
| `reporting.request_invalid` (400) | "Hesabat yüklənmədi: A grouping is period, customer or product." | Qruplaşdırma dəyəri yanlışdır (API-də). |
| 403 | "Bu hesabata baxmaq icazəniz yoxdur." | Tabın icazəsi yoxdur (Satış rolunda Anbar və Debitor borcları yoxdur). |
| 403 (yükləmə) | "Bunu fayla yükləmək üçün icazəniz yoxdur." | `reporting.export` icazəsi yoxdur. |
| `app.report_busy` (503) | "Başqa böyük hesabat hazırlanır. Bir az sonra yenidən cəhd edin." | [Bir az gözləyib yenidən cəhd edin](#məşğuldur). |
| `app.report_too_large` (503) | "Bir hesabat üçün məlumat çox böyükdür. Daha qısa dövr seçin və ya filtr əlavə edin." | [Daha az məlumat istəyin](#məlumat-çox-böyükdür). |

## Əlaqəli səhifələr

- [dashboard.md](dashboard.md) — yekun kartlar
- [products.md](products.md), [partners.md](partners.md) — hesabatların mənbəyi olan qeydlər
- [sales-documents.md](sales-documents.md) — qaimələr və onların PDF-ləri
- [not-yet-on-screen.md](not-yet-on-screen.md) — ledger və postinglər (API)
