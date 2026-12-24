# Satış sənədləri: jurnal və qaimə forması

## Məqsəd

Qaimələri ekranda tapmaq, yaratmaq, keçirmək və çap etmək, kredit qaimələrinə baxmaq. PR #230 və #231 ilə əlavə olunub (GH #213). Müştəri sifarişləri, ödəniş və hərəkətlər aşağıda izah olunur.

## İlkin şərtlər

- Daxil olunmuş sessiya ([getting-started](getting-started.md)).
- İcazələr: sənədlərə baxmaq üçün `sales.read`, yaratmaq və saxlamaq üçün `sales.write`, keçirmək üçün `sales.post`. Başlanğıc rollardan Administrator, Mühasib və Satış hər üçünə malikdir; Anbar rolunda heç biri yoxdur.
- Qaimə yaratmaq üçün: müştəri ([tərəfdaşlar](partners.md)), məhsul ([məhsullar](products.md)) və anbar ([anbarlar](stocktaking.md)).

## Jurnal

**Satış > Satış sənədləri** bəndini açın. Girişdən sonra ilk açılan ekran da budur.

- Sütunlar: **Vəziyyət** (ikona və **Qaralama**, **Keçirilib** və ya **Silinəcək**), **Tarix**, **Nömrə** (qaralamada `—`), **Müştəri**, **Anbar**, **Məbləğ**, **Valyuta**, **Sifariş**, **Şərh**, **Məsul** (sənədi yaradan istifadəçinin e-poçtu; məlum deyilsə və ya şirkətin üzvlərini görmək icazəniz yoxdursa `—`). **Sifariş** müştəri sifarişindən yaradılmış qaimədə keçiddir: həmin sifarişi açır, **Bağla** geri qaytarır.
- **Sütunlar** (alətlər paneli) **Nömrə** və **Tarix** istisna olmaqla istənilən sütunu gizlədir və ya göstərir; **Vəziyyət** gizlədiləndə ikonası qalır. Seçim bu brauzerdə hər istifadəçi üçün, satışlar və qaytarmalar üzrə ayrıca yadda qalır. Qaytarmalarda **Sifariş** və **Şərh** sütunları yoxdur. **Müştəri sifarişləri** siyahısının öz **Sütunlar** düyməsi var, orada da **Şərh** və **Məsul** sütunları olur.
- Ən yeni sənədlər yuxarıdadır, səhifədə 50 sətir; cədvəlin altındakı oxlar səhifəni dəyişir. Davamı olanda sətir sayında "+" görünür.
- **Cəmi, səhifə** ekrandakı sətirlərin məbləğlərini toplayır, hər valyuta üçün ayrıca. Bu, bütün siyahının cəmi deyil.
- Sətri seçmək üçün klikləyin (və ya ox düymələri ilə hərəkət edin). Açmaq üçün nömrəyə klikləyin, sətrə iki dəfə basın və ya Enter.

| Düymə | Klaviş | Nə edir |
|---|---|---|
| **Yarat** | Ins | Boş qaimə forması açır |
| **Kopyala** | F9 | Seçilmiş sənədin müştərisi, anbarı, sətirləri, ƏDV azadolma əsası və şərhi ilə yeni qaimə açır. Tarixlər bu gündür; ödəniş tarixi boşdur |
| **Keçir** | | Təsdiqdən sonra seçilmiş qaralamanı keçirir |
| **Silinməyə işarələ** | Del | Təsdiqdən sonra seçilmiş qaralamanı işarələyir. **İşarəni götür** işarəni ləğv edir. Heç nə silinmir. İşarəli qaralama keçirilmir |
| **Çap** | | Seçilmiş keçirilmiş sənədin PDF-ini yükləyir |

Düymələrin altındakı sətir bəzilərinin niyə boz olduğunu yazır və onları adlandırır, məsələn "Əvvəlcə sətri seçin: Kopyala, Keçir, Silinməyə işarələ, Çap." Boz düyməni və ya onun klavişini basanda səbəb yanında görünür; "Əvvəlcə sənədi keçirin" və "Yalnız qaralama üçün" də belə səbəblərdir. Satış sənədinin formasında da belədir. Sahəyə yazarkən klavişlər işləmir. Klaviaturada Ins yoxdursa, düymədən istifadə edin.

Alətlər panelinin altındakı sətir siyahını süzür. **Dövr** sənədin tarixinə görə məhdudlaşdırır: Hamısı, Bu ay, Keçən ay, Bu rüb, Bu il və ya Başlanğıc / Son. **Müştəri** bir müştərini seçir. **Vəziyyət** Keçirilib, Qaralama və ya Silinməyə işarələnib, **Anbar** bir anbar götürür, **Axtarış** isə nömrədə və müştəri və ya alıcı adında axtarır. **Təmizlə** hamısını ləğv edir.

**Yükləmək.** Alətlər panelindəki **CSV** və **XLSX** siyahını seçdiyiniz dövr, müştəri, axtarış mətni, vəziyyət və anbarla yükləyir. **Müştəri sifarişləri** siyahısında (dövr, axtarış mətni, müştəri və vəziyyət) və **Ödəniş qəbzləri** siyahısında (dövr) da bu düymələr var. Sifariş və satış sənədi fayllarının sonunda iki sütun var: **Comment** (şərh) və **Responsible id** (sənədi yaradan istifadəçinin daxili identifikatoru; köhnə sənədlərdə boş qalır). Siyahının oxuma icazəsi və `reporting.export` lazımdır (ilkin rollardan Administrator və Mühasib).

Saxlama və ya keçirmə gedərkən qaimə və sifariş sahələri kilidlənir. Qaimənin vərəqlərini dəyişmək olur.

## Qaimə yaratmaq

1. **Yarat** düyməsinə basın. Formanın başlığı "Yeni qaimə"-dir.
2. **Müştəri**, **Anbar**, **Tarix** və **Satış tarixi** seçin (hər iki tarix susmaya görə bu gündür; bu gün cihazın yox, şirkətin [saat qurşağındakı](settings.md) tarixdir). Adın bir hissəsini yazın və ya seçim düyməsini (yaxud F4) basıb seçim pəncərəsini açın: axtarın, ox düymələri ilə hərəkət edin, Enter və ya iki klik ilə seçin, Esc ilə bağlayın. Pəncərədəki **Yarat** (Ins) yeni qeyd əlavə edir; o, yalnız əlavə etmək icazəsi olanda göstərilir (müştəri `parties.write`, məhsul `catalog.write`, anbar `inventory.write`). Sətirdəki **Məhsul** sahəsi də belə işləyir. Siyahıdan seçmədən yazıb xanadan çıxsanız (və ya Enter bassanız), mətn yalnız bir qeydin tam adı və ya kodu olduqda götürülür; əks halda xana boş göstərilir və **Seçilməyib: “…”. Siyahıdan seçin.** yazılır.
3. **Mallar** tabında hər sətir üçün **Məhsul** seçin, **Miqdar** (susmaya görə 1), **Qiymət** və lazım olsa **Endirim (%)** daxil edin. Onluq üçün vergül və ya nöqtə yazmaq olar. **Sətir əlavə et** (Ins) sətir əlavə edir, **Sətri sil** (Del) cari sətri silir. Sətirlər arasında ox düymələri ilə gəzin; F2 xananı redaktəyə açır, Esc sətrə qaytarır. Boş sətirlər nəzərə alınmır.
4. Lazım olsa: **Əlavə** tabı — **Ödəniş tarixi** və **ƏDV azadolma əsası**; cədvəlin altında **Şərh** (1000 simvoladək; PDF-də çap edilmir).
5. Məbləğ, ƏDV və yekun yazdıqca görünür; onları server hesablayır. Qaralamanı saxlamaq üçün **Yadda saxla** düyməsinə basın.
6. **Keçir** və ya **Keçir və bağla** basın və "Bəli" ilə təsdiqləyin (Enter təsdiqləmir, Esc ləğv edir). Yadda saxlanmamış dəyişikliklər əvvəlcə saxlanılır. Keçirilmiş sənəd nömrə alır və daha dəyişdirilmir; düzəliş kredit qaiməsi ilə edilir.
7. Keçirilmiş qaimədə **Çap: Faktura** PDF-i yükləyir.

Telefonda **Keçir və bağla** və **Yadda saxla** (keçirilmiş qaimədə **Çap: Faktura** və ondan nəsə yaratmaq mümkündürsə, **Əsasında yarat**) ekranın aşağısında sabit durur. **Daha çox** və **Bağla** yuxarıya yaxın bir sıradadır. Bu səhifədə adı çəkilən qalan qaimə düymələri **Daha çox** menyusundadır; işləməyən düymənin altında səbəbi yazılır.

**Bağla** (Esc) siyahıya qaytarır. **Yadda saxla** Ctrl+S, **Keçir və bağla** isə Ctrl+Enter ilə də işləyir; keçirmə həmişə təsdiq soruşur. Yadda saxlanmamış dəyişiklik varsa, "Dəyişikliklər yadda saxlanılmayıb. Çıxmaq istəyirsiniz?" soruşulur. Menyudan başqa bölmə və ya bənd açanda, yaxud **ErpCore** adına basanda heç nə soruşulmur: sənəd öz pəncərəsində qoyduğunuz kimi qalır. Həmin pəncərəni açıq pəncərələr zolağından bağlayanda eyni sual verilir.

Keçirilmiş qaimədə **Hərəkətlər** onun mühasibat yazılışlarını və anbar hərəkətlərini göstərir. **Əsasında yarat** ilə ödəniş qeyd edilir (aşağıda; `payments.write` lazımdır). Orada həmçinin [kredit qaiməsi](#qaytarmalar-kredit-qaimələri) yaradılır (`sales.credit` lazımdır). Yalnız icazənizin yol verdiyi seçimlər təklif olunur; hər iki icazə yoxdursa, **Əsasında yarat** düyməsi olmur.

Keçirilmiş qaimədə yekun məbləğlərin altında (telefonda statusun altında) ödəniş vəziyyəti yazılır: **Ödənilməyib**, **Qismən ödənilib** və ya **Tam ödənilib**, ödənilməli qalıq və kredit qaimələri ilə. Artıq ödənilibsə, **Alıcıya qaytarılmalı:** göstərilir; kredit qaimələri bütün məbləği örtürsə, **Ödəniş tələb olunmur**. Bu sətri görmək üçün ödənişləri oxumaq icazəsi lazımdır. Jurnal bunu hələ göstərmir.

## Sifariş və qaimədə qiymət növü

Şirkətdə ən azı bir [qiymət siyahısı](set-prices.md#qiymət-siyahıları) varsa, yeni sifarişin və yeni qaimənin başlığında **Qiymət növü** sahəsi görünür və əsas siyahı artıq seçilmiş olur. **Seçilməyib** olduqda hər qiyməti özünüz yazırsınız. Kredit qaiməsində bu sahə yoxdur.

- Məhsul seçəndə onun qiyməti sənədin tarixinə görə siyahıdan dolur. Sətrin ilk məhsulunu seçməzdən əvvəl yazdığınız qiymət qalır. Başqa məhsul seçsəniz, qiymət dəyişir; eyni məhsulu yenidən seçmək heç nəyi dəyişmir.
- Siyahıda qiyməti olmayan məhsulda **Qiymət** boş qalır və altında **«…» üzrə qiymət yoxdur** yazılır. Qiyməti özünüz yazın.
- Qiymət növünü və ya tarixi dəyişəndə sətirlərdəki qiymətlər qalır. **Qiymətləri yenilə** düyməsi siyahıda qiyməti olan hər sətrin qiymətini dəyişir; qalan sətirlər əvvəlki qiymətini saxlayır və ekran onların sayını yazır.
- Siyahı dəyişəndə saxlanmış qiymət özü dəyişmir. Sənədin surəti siyahısını və qiymətlərini saxlayır.
- Siyahını seçmək üçün `sales.write` lazımdır; başqaları yalnız adını görür.

## Sifariş və qaimələrdə şərh

Sifariş və ya qaimədə 1000 simvoladək şərh ola bilər. Onu sifariş və ya qaimə formasında sətirlərin altındakı **Şərh** sahəsinə yazın. Kredit qaiməsində şərh yoxdur. Jurnallar onu **Şərh** sütununda göstərir.

**Şərhə şəxsi məlumat yazmayın.** Qaimə keçirildikdən sonra onun şərhini nə dəyişmək, nə də silmək olur: sənədi saxlamaq öhdəliyi silinmə tələbindən üstündür. Sifarişin şərhi isə ondan qaimə yaradılan kimi kilidlənir, qaimə hələ qaralama olsa belə.

## Müştəri sifarişləri

**Satış > Müştəri sifarişləri** bəndini açın.

1. **Yarat** basın. Müştəri və tarix seçin, sətirləri əlavə edin və **Yadda saxla** basın. **Anbar** məcburi deyil: məhsullar həmin anbarda rezerv edilir (aşağıda). **Şərh** də məcburi deyil; sifarişdən yaradılan qaimə onu götürür.
2. **Əsasında yarat** basıb **Satış qaiməsi** seçin. Sifarişin anbarı artıq seçilmiş olur; sifarişdə anbar yoxdursa, seçin. Tarixi seçin, sonra **Yarat** basın.
3. Qaralama qaimə açılır. Sifariş **Qaimə yazılıb** statusu alır və daha dəyişdirilmir.

Yadda saxlanmamış və ya silinməyə işarəli sifarişdən qaimə yaradılmır.

**Rezerv edilən məhsullar.** Açıq sifariş, həmçinin ondan yaradılmış qaralama qaimə, qaimə keçirilənə və ya sənəd silinməyə işarələnənə qədər məhsullarını rezerv edir. Xidmətlər rezerv edilmir. [Anbar hesabatı](reports.md) nəyin rezervdə, nəyin sərbəst olduğunu göstərir. Anbarı olmayan sifariş hesabatın **Anbarsız** sətrində sayılır. Rezerv başqa sənədin keçirilməsinə mane olmur: keçirilmə yalnız anbardakı qalığı yoxlayır.

**Qalıq xəbərdarlığı.** Yadda saxlanmış qaralama qaimədə anbardakı sərbəst qalıqdan (qalıq minus başqa sənədlərin rezervi) çox məhsul tələb olunursa, həmin məhsullar başlığın üstündə sadalanır. Bu yalnız xəbərdarlıqdır, sənədi yadda saxlaya bilərsiniz. Anbardakı qalıq çatmırsa və şirkət mənfi qalığa icazə vermirsə, keçirmə rədd edilir. Yadda saxlanmamış dəyişiklik olduqda xəbərdarlıq gizlədilir; onu görmək üçün anbar qalıqlarına baxış icazəsi lazımdır.

## Ödəniş qeyd etmək

`payments.write` icazəsi lazımdır (Administrator və Mühasib rolları).

1. Keçirilmiş qaiməni açın.
2. **Əsasında yarat** basıb **Ödəniş qəbzi** seçin.
3. Pəncərədə qaimə üzrə yekun məbləğ, kredit qaimələri (yalnız varsa), ödənilən məbləğ və **Ödənilməli qalıq** göstərilir. Tarixi, üsulu (**Bank** və ya **Nağd**) və məbləği yoxlayın, sonra **Yadda saxla** (Enter) basın. "Ödəniş qeydə alındı." görünür. Bu gündən (şirkətin saat qurşağı ilə) sonrakı tarix "Tarix bu gündən sonra ola bilməz." ilə rədd edilir (`payments.date_future`, 400); heç nə qeydə alınmır.  Ödəniş göndərilərkən ikinci Enter heç nə göndərmir.

**Satış > Ödəniş qəbzləri** ödənişlərin siyahısıdır.

## Anbarda kifayət qədər qalıq yoxdur

Anbardakından çox məhsul tələb edən keçirmə rədd edilir. Mesaj məhsulu adlandırır: "{name} ({code}): anbarda kifayət qədər yoxdur. Mövcud: {available}, tələb olunan: {requested}." Kodu olmayan məhsulda mötərizə yazılmır. Miqdarlar şirkətin ədəd formatı ilə göstərilir. Miqdarı azaldın və ya məhsulu anbara mədaxil edin, sonra yenidən keçirin.

## Qaytarmalar (kredit qaimələri)

**Satış > Qaytarmalar** kredit qaimələrinin siyahısıdır; birini açıb baxmaq və çap etmək olar. Ekranda yaratmaq PR #289 ilə əlavə olunub. `sales.credit` lazımdır; keçirmək üçün `sales.post` və `sales.credit` (Administrator və Mühasib rolları). Mal qaytarılmadan qiyməti azaltmaq üçün əlavə olaraq `sales.credit_price` lazımdır (Administrator və Mühasib). Bu icazə olmadan yalnız qaytarılan mala kredit qaiməsi yazılır, yalnız xidmətlərdən ibarət qaimədə isə kredit qaiməsi təklif olunmur.

`sales.credit` icazəsi ilə **Qaytarmalar** siyahısındakı **Yarat** (Ins) **Qaytarma üçün qaiməni seçin** pəncərəsini açır: keçirilmiş qaiməni seçin, 1-ci addımdakı kredit qaiməsi forması açılır. Bu icazə olmadıqda siyahıda **Yarat** yoxdur.

1. Keçirilmiş qaiməni açın. **Əsasında yarat** basıb **Qaytarma (kredit qaiməsi)** seçin. Forma "{nömrə} üzrə yeni kredit qaiməsi" adlanır.
2. Növü seçin: **Malın qaytarılması** və ya **Qiymətin azaldılması**. Tarixi yoxlayın (susmaya görə bu gün).
3. Qaytarmada uyğun sətirlərə qaytarılan miqdarı yazın; xidmətlər siyahıda yoxdur, çünki xidmət qaytarılmır. Qiymət azalmasında yeni qiyməti yazın.
   Hər sətirdə **Qalan miqdar** (qaimədəki miqdardan keçirilmiş qaytarmalar çıxılmaqla) və **Cari qiymət** (son keçirilmiş qiymət azalmasının qiyməti, yoxdursa qaimədəki qiymət) də göstərilir. Kredit qaiməsi qaralamaları sayılmır. Qaytarılan miqdar **Qalan miqdar**-dan çox ola bilməz, yeni qiymət isə **Cari qiymət**-dən aşağı olmalıdır (PR #450).
4. **Yadda saxla** basın. Məbləğlər qaralama saxlananda hesablanır. Saxlanmış qaralama açılır.
5. **Keçir** və ya **Keçir və bağla** basın.

Kredit qaiməsinin qaralaması dəyişdirilmir; lazım olsa, yenisini yaradın. Qiymət artımı üçün debet qaiməsi lazım olardı; belə sənəd yoxdur.

## Sənəd strukturu

Saxlanmış sifarişdə, qaimədə və ya kredit qaiməsində **Sənəd strukturu** düyməsini basın. Pəncərədə zəncir görünür: sifariş, ondan yaradılmış qaimə, onun kredit qaimələri və ödənişləri, məbləğləri ilə. Açdığınız sənəd "(bu sənəd)" ilə işarələnir. Keçirilmiş qaimə üçün **Qaimə üzrə yekun məbləğ**, **Kredit qaimələri**, **Ödənilib** və **Ödənilməli qalıq** da göstərilir. Qaralama kredit qaiməsi "hesablanmır" kimi qeyd olunur. Ödənişlərə girişiniz yoxdursa, sənədlər yenə görünür, amma ödənişlər və dörd yekun məbləğ gizlədilir və səbəbi yazılır. Bu funksiyadan əvvəl sifarişdən yaradılmış qaimədə sifariş yadda saxlanmayıb: pəncərə həmin qaimədən və ya onun kredit qaiməsindən açılanda sifariş görünmür. Sifarişdən açılanda isə qaimə görünür.

## Qaralamaya PDF kimi baxış

Keçirilməmiş qaimə və ya kredit qaiməsində **Önizləmə (PDF)** basın (PR #289). Düymə yalnız sənəd saxlanıb və dəyişdirilməyibsə işləyir; əks halda "Əvvəlcə sənədi yadda saxlayın." yazılır. PDF-də qaralama su nişanı var və o, heç yerdə saxlanmır.

## Telefonda PDF

Telefonda **Çap** faylı dərhal yükləmir: PDF ayrıca ekranda açılır, keçirilmiş qaimədə və ya kredit qaiməsində isə düymənin adı **Göstər: Faktura** olur. **Paylaş** faylı telefondakı proqramlara ötürür (brauzer fayl paylaşa bilmirsə, bu düymə göstərilmir), **Çap** çap edir, **Yüklə** faylı saxlayır. Böyütmək üçün iki dəfə toxunun və ya iki barmaqla açın; **Bağla** və ya telefonun geri düyməsi sənədə qaytarır. Qaralamanın **Önizləmə (PDF)** düyməsi eyni ekranı yalnız **Yüklə** ilə açır.

## Tez-tez rast gəlinən xətalar

| Mesaj | Məna | Həll |
|---|---|---|
| "Doldurun: …" | Tələb olunan dəyər yoxdur; mesaj onu (sətir nömrəsi ilə) adlandırır | Doldurun |
| "Sənəd saxlanmadı: …" | Server saxlamadan imtina etdi, məsələn qaralamanı başqası dəyişib (`sales.stale_version`) | Səbəbi oxuyun; dəyişibsə, qaralamanı yenidən açın |
| "Sənəd keçirilmədi: …" | Məsələn, anbarda kifayət qədər qalıq yoxdur və ya ƏDV azadolma əsası çatışmır | Səbəbdə adı çəkilən dəyəri düzəldin |
| "Sənəd keçirilmədi: Verilmə tarixi bugünkü tarixdən sonradır." | Proqram bu cümləni iki halda göstərir: tarix şirkətin saat qurşağındakı bu gündən sonradır **və ya** həmin ilin son keçirilmiş qaiməsinin (kredit qaiməsi üçün: kredit qaiməsinin) tarixindən əvvəldir | Bu gün və ya daha əvvəlki, amma həmin son tarixdən əvvəl olmayan tarix yazın. O son tarix bu gündən sonradırsa (yeniləmədən əvvəl keçirilmiş qaimədə mümkündür), həmin günü gözləyin |
| "Sənəd keçirilmədi: Bu qaralama saxlanandan sonra məhsulun ölçü vahidi dəyişib; qaralamanı açın, miqdarı yoxlayın və yenidən saxlayın." (`sales.line_unit_stale`, 400) | Sətirdəki məhsulun vahidi qaralama saxlanandan sonra dəyişib | Qaralamanı açın, miqdarı yoxlayın və yenidən saxlayın. |
| "Satış sənədlərinə girişiniz yoxdur." | Rolunuzda icazə yoxdur | Administratora müraciət edin |

## Əlaqəli səhifələr

- [navigation.md](navigation.md), [partners.md](partners.md), [products.md](products.md), [reports.md](reports.md)
