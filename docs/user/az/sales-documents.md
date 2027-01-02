# Satış sənədləri: jurnal və qaimə forması

## Məqsəd

Qaimələri ekranda tapmaq, yaratmaq, təsdiqləmək və çap etmək, kredit qaimələrinə baxmaq. PR #230 və #231 ilə əlavə olunub (GH #213). Müştəri sifarişləri, ödəniş və hərəkətlər aşağıda izah olunur.

## İlkin şərtlər

- Daxil olunmuş sessiya ([getting-started](getting-started.md)).
- İcazələr: sənədlərə baxmaq üçün `sales.read`, yaratmaq və saxlamaq üçün `sales.write`, təsdiqləmək üçün `sales.post`. Başlanğıc rollardan Administrator, Mühasib, Kassir, Satış və Satıcı-menecer hər üçünə malikdir; Anbar rolunda heç biri yoxdur.
- Qaimə yaratmaq üçün: müştəri ([tərəfdaşlar](partners.md)), məhsul ([məhsullar](products.md)) və anbar ([anbarlar](stocktaking.md)).

## Jurnal

**Satış > Satış sənədləri** bəndini açın. Girişdən sonra ilk açılan ekran da budur. Kassir isə **Əsas** ekranından başlayır.

- Sütunlar: **Vəziyyət** (ikona və **Qaralama**, **Təsdiqlənib** və ya **Silinəcək**), **Tarix**, **Nömrə** (qaralamada `—`), **Müştəri**, **Anbar**, **Məbləğ**, **Valyuta**, **Ödəniş**, **Sifariş**, **Şərh**, **İşçi** (sənəddə adı olan işçi), **Daxil edən** (sənədi yaradan istifadəçinin e-poçtu; məlum deyilsə və ya nə şirkətin üzvlərini, nə də audit jurnalını görmək icazəniz yoxdursa `—`). **Sifariş** müştəri sifarişindən yaradılmış qaimədə keçiddir: sifarişin nömrəsini göstərir, həmin sifarişi açır, **Bağla** geri qaytarır.
- **Ödəniş** sütunu yalnız satışlar siyahısındadır və `payments.read` icazəsi tələb edir. Təsdiqlənmiş qaimədə **Ödənilməyib**, **Qalıq {amount}** (qismən ödənilib; telefonda **Qismən ödənilib · qalıq {amount}**), **Tam ödənilib**, **Ödəniş tələb olunmur** və ya məbləğlə **Alıcıya qaytarılmalı:** yazılır. Qaralamada `—` durur.
- **Sütunlar** (alətlər paneli) **Nömrə** və **Tarix** istisna olmaqla istənilən sütunu gizlədir və ya göstərir; **Vəziyyət** gizlədiləndə ikonası qalır. Seçim bu brauzerdə hər istifadəçi üçün, satışlar və qaytarmalar üzrə ayrıca yadda qalır. Qaytarmalarda **Sifariş** və **Şərh** sütunları yoxdur. **Müştəri sifarişləri** siyahısının öz **Sütunlar** düyməsi var, orada da **Şərh** və **Daxil edən** sütunları olur; **Nömrə** və **Tarix** orada da gizlədilmir.
- Təsdiqləyə biləcəyiniz sənəddə **İşçi** xanası var (telefonda: təsdiqləmə düyməsinin yanında seçilmiş ad, basanda siyahı açılır): əvvəlcə bu cihazda sonuncu seçilmiş ad, yoxdursa sizin adınız durur, təsdiqləməzdən əvvəl dəyişmək olar. Təsdiqlənmiş sənəd həmin adı göstərir.
- Telefonda təsdiqlənə bilən satışın aşağısındakı paneldə **Yekun məbləğ** və sətirlərin sayı da yazılır; ona basanda yekunlara keçilir.
- Ən yeni sənədlər yuxarıdadır, səhifədə 50 sətir; cədvəlin altındakı oxlar səhifəni dəyişir. Davamı olanda sətir sayında "+" görünür.
- **Səhifə üzrə cəmi** ekrandakı təsdiqlənmiş sənədlərin məbləğlərini toplayır, hər valyuta üçün ayrıca. Bu, bütün siyahının cəmi deyil.
- Sətri seçmək üçün klikləyin (və ya ox düymələri ilə hərəkət edin). Açmaq üçün nömrəyə klikləyin, sətrə iki dəfə basın və ya Enter.

| Düymə | Klaviş | Nə edir |
|---|---|---|
| **Yarat** | Ins | Boş qaimə forması açır |
| **Kopyala** | F9 | Seçilmiş sənədin müştərisi, anbarı, sətirləri, ƏDV azadolma əsası və şərhi ilə yeni qaimə açır. Tarixlər bu gündür; ödəniş tarixi boşdur |
| **Təsdiqlə** | | Sualdan sonra seçilmiş qaralamanı təsdiqləyir |
| **Silinməyə işarələ** | Del | Sualdan sonra seçilmiş qaralamanı işarələyir. **İşarəni götür** işarəni ləğv edir. Heç nə silinmir. İşarəli qaralama təsdiqlənmir |
| **Çap** | | Seçilmiş təsdiqlənmiş sənədin PDF-ini yükləyir |

Düymələrin altındakı sətir bəzilərinin niyə boz olduğunu yazır və onları adlandırır, məsələn "Əvvəlcə sətri seçin: Kopyala, Təsdiqlə, Silinməyə işarələ, Çap." Boz düyməni və ya onun klavişini basanda səbəb yanında görünür; "Əvvəlcə sənədi təsdiqləyin" və "Yalnız qaralama üçün" də belə səbəblərdir. Satış sənədinin formasında da belədir. Sahəyə yazarkən klavişlər işləmir. Klaviaturada Ins yoxdursa, düymədən istifadə edin.

Alətlər panelinin altındakı sətir siyahını süzür. **Dövr** sənədin tarixinə görə məhdudlaşdırır: Hamısı, Bu ay, Keçən ay, Bu rüb, Bu il və ya Başlanğıc / Son. **Müştəri** bir müştərini seçir. **Vəziyyət** Təsdiqlənib, Qaralama və ya Silinməyə işarələnib, **Anbar** bir anbar götürür, **Axtarış** isə nömrədə, müştəri və ya alıcı adında, malların adında və yekun məbləğdə axtarır. Tək yazılan ədəd, məsələn `21` və ya `1 250,40`, yekunu tam bu qədər olan sənədləri və nömrəsində və ya adında bu ədəd olanları tapır. **Təmizlə** hamısını ləğv edir.

**Yükləmək.** Alətlər panelindəki **CSV** və **XLSX** siyahını seçdiyiniz dövr, müştəri, axtarış mətni, vəziyyət və anbarla yükləyir. **Müştəri sifarişləri** siyahısında (dövr, axtarış mətni, müştəri və vəziyyət) və **Ödəniş qəbzləri** siyahısında (dövr və ödəniş üsulu) da bu düymələr var. Sifariş və satış sənədi fayllarının sonunda iki sütun var: **Comment** (şərh) və **Responsible id** (sənədi yaradan istifadəçinin daxili identifikatoru; köhnə sənədlərdə boş qalır). Siyahının oxuma icazəsi və `reporting.export` lazımdır (ilkin rollardan Administrator və Mühasib).

Saxlama və ya təsdiqləmə gedərkən qaimə və sifariş sahələri kilidlənir. Qaimənin vərəqlərini dəyişmək olur.

## Qaimə yaratmaq

1. **Yarat** düyməsinə basın. Formanın başlığı "Yeni qaimə"-dir.
2. **Müştəri**, **Anbar**, **Tarix** və **Satış tarixi** seçin (hər iki tarix susmaya görə bu gündür; bu gün cihazın yox, şirkətin [saat qurşağındakı](settings.md) tarixdir). Adın bir hissəsini yazıb xananın altındakı siyahıdan seçin, ya da seçim düyməsini (yaxud F4) basıb seçim pəncərəsini açın: axtarın, ox düymələri ilə hərəkət edin, Enter və ya iki klik ilə seçin (telefonda sətrə bir toxunuş bəs edir), Esc ilə bağlayın. Pəncərədəki **Yarat** (Ins) yeni qeyd əlavə edir; o, yalnız əlavə etmək icazəsi olanda göstərilir (müştəri `parties.write`, məhsul `catalog.write`, anbar `inventory.write`). Sətirdəki **Məhsul** sahəsi də belə işləyir. Siz yazarkən **Enter** həmin siyahıda seçilmiş sətri götürür: tam adını və ya kodunu yazdığınız qeyd (iki belə qeyd varsa, yuxarıdakı), yoxdursa birinci sətir. Tam yazdığınız qeyd 10 sətrə düşməyibsə, siyahının başına qoyulur. Seçmədən xanadan çıxsanız, mətn yalnız bir qeydin tam adı və ya kodu olduqda götürülür; əks halda xana boş göstərilir və **Seçilməyib: “…”. Siyahıdan seçin.** yazılır. **Müştəri** sahəsinin siyahısında adın yanında telefon nömrəsi yazılır (kartda varsa), beləliklə eyni adlı iki nəfər seçilir.
3. **Mallar** tabında hər sətir üçün **Məhsul** seçin, **Miqdar** (susmaya görə 1), **Qiymət** və lazım olsa **Endirim (%)** daxil edin. Onluq üçün vergül və ya nöqtə yazmaq olar. Rəqəmin ortasında başqa pəncərəyə keçsəniz, qayıdanda yazı davam edir. Boş **Qiymət** xanasında olarkən qiymət gəlsə, o seçilmiş olur və yazdığınız onu əvəz edir. Qiymət ƏDV-siz yazılır; ƏDV ödəyicisi olan şirkətdə xananın altında bir vahidin ƏDV ilə, endirimdən əvvəlki qiyməti göstərilir (**ƏDV ilə**, `DocumentLines.tsx`, `LinePriceWithVat.test.tsx`). **Sətir əlavə et** (Ins) sətir əlavə edir, **Sətri sil** (Del) cari sətri silir. Sətirlər arasında ox düymələri ilə gəzin; F2 xananı redaktəyə açır, Esc sətrə qaytarır. Boş sətirlər nəzərə alınmır.
4. Lazım olsa: **Əlavə** tabı — **Ödəniş tarixi** (boş qalsa, qaimənin tarixi üstəgəl şirkətin ödəniş müddətidir, bax [Tənzimləmələr](settings.md#şirkət)) və **ƏDV azadolma əsası**; cədvəlin altında **Şərh** (1000 simvoladək; PDF-də çap edilmir).
5. Məbləğ, ƏDV və yekun yazdıqca görünür; onları server hesablayır. Qaralamanı saxlamaq üçün **Yadda saxla** düyməsinə basın.
6. **Təsdiqlə** və ya **Təsdiqlə və bağla** basın və sualda **Bəli** seçin (Enter **Bəli** demir, Esc ləğv edir). Yadda saxlanmamış dəyişikliklər əvvəlcə saxlanılır. Təsdiqlənmiş sənəd nömrə alır və daha dəyişdirilmir; düzəliş kredit qaiməsi ilə edilir.
7. Təsdiqlənmiş qaimədə **Çap: Qaimə** PDF-i yükləyir.

### Yarımçıq satış

Yeni və ya dəyişdirilən qaimədə yazdıqlarınız təsdiqlənənədək bu cihazda saxlanılır: səhifə yenilənsə, vərəq bağlansa və ya sessiya bitsə də. Başlığın altında "Bu cihazda saxlanılır, hələ qeydə alınmayıb." yazılır. Başlanğıc ekranı və yeni boş qaimə **Yarımçıq satış** zolağını **Davam et** və **Sil** düymələri ilə göstərir; yeni qaimə heç vaxt özü doldurulmur. O, digər cihazlarınızda yoxdur və başqa adam onu görmür. **Bağla** (əvvəlcə soruşulur) və sistemdən çıxış onu silir; 30 gün dəyişiklik olmasa, atılır.

### Tarix və anbar qalığı

Mal anbardan qaimənin **Tarix**ində çıxır, kredit qaiməsi ilə qaytarılan mal isə kredit qaiməsinin tarixində qayıdır. Keçmiş günün anbar hesabatı onları həmin gündə sayır. Əvvəl təsdiqlənmiş sənədlər dəyişmir.

Bu gündən əvvəlki tarix hər hansı sətir üçün bu hallarda rədd edilir:

- mal həmin tarixdə və ya ondan sonra sayılıb (`inventory.sold_before_count`);
- malın həmin anbardakı ilkin qalığı daha sonrakı tarixdəndir (`inventory.sold_before_opening`);
- həmin tarixdən bu günə qədər hansısa gündə qalıq sıfırdan az olardı (`inventory.short_on_date`). Mesaj günü, çatışmayan miqdarı və hansı tarixdən mümkün olduğunu göstərir. Mənfi qalığa icazə verən şirkətdə bu səbəblə rədd edilmir.

Mesaj belə sətirlərin hamısını və nə etmək lazım olduğunu yazır; üstünə basanda həmin sətrə keçir. Bu qaydalar bu günün tarixini həmişə qəbul edir. Bu gün mədaxil etdiyiniz malı daha əvvəlki tarixlə satmaq olmur: mədaxilə malın gəldiyi günü yazın.

**Piştaxtadan satış.** Mağazanın pərakəndə alıcısı üçün təsdiqləmə pulu da alır: 6-cı addımdakı sual əvəzinə ödəniş pəncərəsi açılır ([piştaxta satışı](counter-sale.md)).

**Mağazadan borcla satış.** Mağazada adlı müştəri üçün 6-cı addımdakı sual **Borca satış təsdiqlənsin?** olur: [mağazadan borcla satış](counter-sale.md#mağazadan-borcla-satış).

Telefonda **Təsdiqlə və bağla** və **Yadda saxla** (təsdiqlənmiş qaimədə **Göstər: Qaimə** və ondan nəsə yaratmaq mümkündürsə, **Əsasında yarat**) ekranın aşağısında sabit durur. **Daha çox** və **Bağla** yuxarıya yaxın bir sıradadır. Bu səhifədə adı çəkilən qalan qaimə düymələri **Daha çox** menyusundadır; işləməyən düymənin altında səbəbi yazılır.

Telefonda dəyişə biləcəyiniz satışın hazır sətri bir sırada yığılır: məhsul, miqdar × ƏDV ilə qiymət və sətrin məbləği. Sətrə toxunanda o açılır, başqasına toxunanda yenə yığılır. Xəbərdarlığın göstərdiyi sətir açıq qalır. Sətirlərin altındakı **+ Mal əlavə et** məhsul siyahısını açır və kursoru yeni sətrin miqdarına qoyur. **✕** sətri çıxarır, sətirlərin altındakı zolaqda **Geri qaytar** onu növbəti dəyişikliyə qədər geri qoyur.

Telefonda açıq satışın **Tarix**, **Anbar**, **Satış tarixi** və **Qiymət növü** sahələri bir sırada yığılır; ona toxunanda açılır. Anbar seçilməyibsə, bu sahələrdən birində xəta və ya qiymət barədə xəbərdarlıq varsa, sahələr açıq qalır. Bu sıra 0.1.16-dan sonrakı versiyadandır.

Telefonda qiymət sizin üçün kilidlidirsə, açıq sətirdə bir vahidin **ƏDV ilə** qiyməti iri yazılır və miqdardan sonra klaviaturanın hazır düyməsi klaviaturanı bağlayır. Bu da 0.1.16-dan sonrakı versiyadandır.

**Bağla** (Esc) siyahıya qaytarır. **Yadda saxla** Ctrl+S, **Təsdiqlə və bağla** isə Ctrl+Enter ilə də işləyir; təsdiqləmə həmişə sual verir. Yadda saxlanmamış dəyişiklik varsa, "Dəyişikliklər yadda saxlanılmayıb. Çıxmaq istəyirsiniz?" soruşulur. Menyudan başqa bölmə və ya bənd açanda, yaxud **ErpCore** adına basanda heç nə soruşulmur: sənəd öz pəncərəsində qoyduğunuz kimi qalır. Həmin pəncərəni açıq pəncərələr zolağından bağlayanda eyni sual verilir.

**Məhsul seçəndə qiymət və qalıq.** Qaimədə və müştəri sifarişində məhsul xanasının altındakı siyahı və seçim pəncərəsi hər məhsulun qiymətini və qalığını göstərir, heç nə işarələmək lazım deyil (`documents/priceColumn.tsx`, `documents/stockColumn.tsx`, `priceStock.test.tsx`).
- **Qiymət, ƏDV ilə** alıcının bir vahid üçün ödədiyi qiymətdir: sənədin qiymət növündən, sənədin tarixinə. Həmin tarixdə ƏDV ödəyicisi olmayan şirkət **Qiymət** görür. Qiymət növündə qiyməti olmayan məhsulda "qiymət yoxdur" yazılır. Sütun üçün `sales.write` lazımdır. Sənəd sətrinin özündə qiymət əvvəlki kimi ƏDV-sizdir.
- Qalıq sütunu sənədin anbarındakı miqdarı və ya "yoxdur" göstərir. Xidmət üçün "Xidmət" yazılır. Sətirdə anbardakından çox varsa, "<miqdar> · çatmır" deyir. `inventory.read` lazımdır. Əvvəlcə **Anbar**ı seçin: anbar yoxdursa göstəriləcək qalıq yoxdur.

**Anbar sənədində qalığı göstər.** Mədaxil, açılış qalığı və inventarlaşdırmada məhsul seçilən yerdə **Qalığı göstər** xanasını işarələmək olar (`showStock.test.tsx`). Məxaricdə və yerdəyişmədə qalıq xanasız, hər sətrin miqdarının altında da görünür ([anbar sənədləri](stock-documents.md)).
1. Əvvəlcə **Anbar**ı seçin: anbar yoxdursa siyahı "Qalığı görmək üçün anbar seçin." deyir.
2. **Qalığı göstər** xanasını işarələyin. Əlavə bir sütun sənədin anbarındakı qalığı və ya "yoxdur" göstərir. Xidmət üçün "Xidmət" yazılır. Məxaricdə və yerdəyişmədə (sütun orada həmişə var) sətirdə anbardakından çox varsa, sütun "<miqdar> · çatmır" deyir.
3. Sətirdəki düyməni basın (və ya seçilmiş sətirdə →): məhsulu seçmədən digər anbarlar görünür. Qaimə və sifarişdə də belədir.
4. Yalnız miqdar: maya dəyəri yoxdur. Qiymət sənədi bütün anbarların cəmini göstərir; bəzi anbarlarla məhdud üzv yalnız öz anbarlarının cəmini görür.
5. Xana əvvəlcə söndürülüb. Hər istifadəçi üçün həmin brauzerdə yadda qalır. `inventory.read` lazımdır: o olmadan xana yoxdur. Qalıq oxuna bilməsə, sütun tire göstərir, məhsulu yenə də seçmək olar.
6. Telefonda sənəd sətrinin məhsul xanasına toxunmaq tam ekranlı seçim pəncərəsini açır. Orada qiymət hər məhsulun yuxarı sağında, qalıq isə onun altındadır, qalıq sütununda "yoxdur" əvəzinə "Anbarda yoxdur" yazılır.

Təsdiqlənmiş qaimədə **Hərəkətlər** onun mühasibat yazılışlarını və anbar hərəkətlərini göstərir. **Əsasında yarat** ilə ödəniş qeyd edilir (aşağıda; `payments.write` lazımdır). Orada həmçinin [kredit qaiməsi](#qaytarmalar-kredit-qaimələri) yaradılır (`sales.credit` lazımdır). Yalnız icazənizin yol verdiyi seçimlər təklif olunur; hər iki icazə yoxdursa, **Əsasında yarat** düyməsi olmur.

Təsdiqlənmiş qaimədə yekun məbləğlərin altında (telefonda statusun altında) ödəniş vəziyyəti yazılır: **Ödənilməyib**, **Qismən ödənilib** və ya **Tam ödənilib**, ödənilməli qalıq və kredit qaimələri ilə. Artıq ödənilibsə, **Alıcıya qaytarılmalı:** göstərilir; kredit qaimələri bütün məbləği örtürsə, **Ödəniş tələb olunmur**. Bu sətri görmək üçün ödənişləri oxumaq icazəsi lazımdır. Satışlar siyahısı bunu **Ödəniş** sütununda göstərir.

### ƏDV ödəyicisi olmayan şirkət

Sənədin tarixində şirkət ƏDV ödəyicisi deyilsə, qaralama qaimədə ƏDV sütunu olmur, bir **Cəmi** sütunu qalır və forma bunun səbəbini sətirlərin üstündə (telefonda sətrin altında) yazır. Sifarişdə, təsdiqdən əvvəlki sualda və təsdiqlənmiş sənəddə də ƏDV göstərilmir, qiymət isə alıcının ödədiyi qiymətdir. Təsdiqlənmiş sənəd, şirkətin bu günkü vəziyyətindən asılı olmayaraq, təsdiq zamanı necə idisə elə qalır.

### VÖEN-li və ya sadə çap

ƏDV ödəyicisi olmadığı vaxtda buraxdığı qaimə və kredit qaiməsi üçün Azərbaycan şirkətinin iki çap forması var. **Çap**, **Göstər: Qaimə** (kredit qaiməsində **Göstər: Qaytarma** və ya **Göstər: Kredit qaiməsi**) və **Önizləmə (PDF)** basılanda **Çap forması** sualı hansını istədiyinizi soruşur: **VÖEN-li** və ya **Sadə** (satıcının və alıcının vergi nömrəsi göstərilmir). Seçim yadda saxlanmır: sual hər dəfə çıxır. ƏDV-li sənəddə, başqa ölkənin şirkətində və nə şirkətin, nə də müştərinin vergi nömrəsi olanda (təsdiqlənmiş sənəddə: sənədin üzərində yazılmış nömrələr) sual verilmir, tam forma çap edilir. Telefonda əvvəlcə seçirsiniz; **Paylaş**, **Çap** və **Yüklə** həmin faylla işləyir.

## Sifariş və qaimədə qiymət növü

Şirkətdə ən azı bir [qiymət növü](set-prices.md#qiymət-növləri) varsa, yeni sifarişin və yeni qaimənin başlığında **Qiymət növü** sahəsi görünür və əsas növ artıq seçilmiş olur. **Seçilməyib** olduqda hər qiyməti özünüz yazırsınız. Kredit qaiməsində bu sahə yoxdur.

- Məhsul seçəndə onun qiyməti sənədin tarixinə görə siyahıdan dolur. Sətrin ilk məhsulunu seçməzdən əvvəl yazdığınız qiymət qalır. Başqa məhsul seçsəniz, qiymət dəyişir; eyni məhsulu yenidən seçmək heç nəyi dəyişmir.
- Siyahıda qiyməti olmayan məhsulda **Qiymət** boş qalır və altında **«…» üzrə qiymət yoxdur** yazılır. Qiyməti özünüz yazın.
- Qiymət növünü və ya tarixi dəyişəndə sətirlərdəki qiymətlər qalır. **Qiymətləri yenilə** düyməsi siyahıda qiyməti olan hər sətrin qiymətini dəyişir; qalan sətirlər əvvəlki qiymətini saxlayır və ekran onların sayını yazır.
- **Qiymət yazmaq üçün icazə lazımdır.** Administrator, **Qiymət redaktoru** rolu olan və [satış limiti](api-appendix.md) olan istifadəçi qiymət və endirim yazır. Qalan hər kəs, o cümlədən Mühasib üçün **Qiymət**, **Endirim (%)** və **Qiymət növü** yalnız oxunur və malların üstündəki sətir bunu yazır:
  - hər sətir əsas qiymət növünün bugünkü qiymətini endirimsiz alır; məhsul, müştəri və ya tarix dəyişəndə qiymətlər yenidən oxunur;
  - qiyməti olmayan məhsul satılmır: forma sətri göstərir. Administratordan qiyməti əlavə etməsini istəyin və ya sətri silin;
  - sətir yalnız bugünkü tarixli sənəddə əlavə edilir və ya dəyişdirilir: **Tarixi bu günə qoy** sənədi bugünkü tarixə və qiymətlərə keçirir;
  - qaralamanın saxlanmış qiyməti sətir dəyişməyincə qalır. Bugünkü qiymətdən fərqlidirsə, bugünkü qiymət sahənin altında yazılır və **Qiymətləri yenilə** onu yazır;
  - surət əsas qiymət növünün bugünkü qiymətlərini endirimsiz alır.
- Siyahı dəyişəndə saxlanmış qiymət özü dəyişmir. Qiymət yazan istifadəçi üçün sənədin surəti siyahısını və qiymətlərini saxlayır. Satış limiti olan və **Qiymət redaktoru** rolu olmayan istifadəçidə siyahı onun öz siyahısı və ya əsas qiymət növü deyilsə, surətə onun öz siyahısı (yoxdursa əsas qiymət növü) yazılır; qiymətlər qalır.
- Siyahını seçmək üçün `sales.write` lazımdır; başqaları yalnız adını görür. Satış limiti olan və **Qiymət redaktoru** rolu olmayan istifadəçi yalnız öz siyahısını, əsas qiymət növünü və ya (müştəri dəyişməyibsə) sənəddə artıq olanı seçə bilər.

## Sifariş və qaimələrdə şərh

Sifariş və ya qaimədə 1000 simvoladək şərh ola bilər. Onu sifariş və ya qaimə formasında sətirlərin altındakı **Şərh** sahəsinə yazın. Kredit qaiməsində şərh yoxdur. Jurnallar onu **Şərh** sütununda göstərir.

**Şərhə şəxsi məlumat yazmayın.** Qaimə təsdiqləndikdən sonra onun şərhini nə dəyişmək, nə də silmək olur: sənədi saxlamaq öhdəliyi silinmə tələbindən üstündür. Sifarişin silinməyə işarələnməmiş qaiməsi varkən onun şərhi dəyişdirilmir, qaimə hələ qaralama olsa belə.

## Müştəri sifarişləri

**Satış > Müştəri sifarişləri** bəndini açın.

**Sifarişin nömrəsi.** Sifariş ilk dəfə yadda saxlananda nömrə alır, məsələn `SF/2026/0007`, və bu nömrə sonra dəyişmir. Onu siyahının **Nömrə** sütununda, sifarişin başlığında, **Sənəd strukturu** pəncərəsində və sifarişdən yaradılmış qaimədə görürsünüz: satış sənədlərinin **Sifariş** sütununda və qaimənin **Sifariş** sahəsində. Sifarişi açmaq üçün nömrəsinə basın, tapmaq üçün nömrəni **Axtarış** xanasına yazın. Başqa mağazanın sifarişinin nömrəsi sizə göstərilmirsə, qaimədə nömrə əvəzinə yalnız **Sifariş** yazılır.

1. **Yarat** basın. Müştəri və tarix seçin, sətirləri əlavə edin və **Yadda saxla** basın. **Anbar** məcburi deyil: məhsullar həmin anbarda rezerv edilir (aşağıda). **Şərh** də məcburi deyil; sifarişdən yaradılan qaimə onu götürür.
2. **Əsasında yarat** basıb **Satış qaiməsi** seçin. Pəncərədə sətirlər **Qiymət**, **Sifarişdə**, **Satılıb**, **Qalıb** və **İndi satılır** sütunları ilə göstərilir. Qalığı olan hər sətir işarəlidir və qalığın hamısı yazılmış olur; tam satılmış sətir solğun göstərilir. Sifarişin anbarı artıq seçilmiş olur; sifarişdə anbar yoxdursa, seçin. Tarixi seçin.
3. Qalanın hamısını satmaq üçün **Yarat** basın. Bir hissəsini satmaq üçün daha kiçik miqdar yazın və ya sətri qaiməyə salmamaq üçün işarəsini götürün (**Bütün sətirlər** hamısını işarələyir və ya işarəni götürür). İşarəli sətirdə miqdar 0-dan böyük və qalıqdan çox olmamalıdır. Seçilmiş sətirlərlə, sifarişin qiymət və endirimləri ilə qaralama qaimə açılır. Sifariş daha dəyişdirilmir. Qaiməni təsdiqlədikdən sonra başlığın altındakı sətir sifarişin qismən və ya tam satıldığını deyir (aşağıya baxın). Qaimələri onun hamısını əhatə etdikdə statusu **Qaimə yazılıb** olur; o vaxta qədər **Əsasında yarat** növbəti qaiməni yaradır.

**Pul qəbul edilmiş sifarişdə** sifarişin qiymətləri qalır. Qiymət sonradan düşübsə, sətirdə iki qiymət təklif olunur: **sifarişdəki** (seçilmiş) və **bugünkü**; bugünkü qiymətdə endirim yoxdur. Ödənişləri oxumaq hüququnuz varsa, pəncərədə **Bu qaimənin məbləği**, **Sifarişdəki puldan**, **Sifarişdə qalacaq** və **Ödənilməli** də göstərilir. Onlar seçilmiş sətirlərdən hesablanır; əsas rəqəmlər qaimənin özündəkilərdir. **Yarat** basmazdan əvvəl bugünkü qiymət artıq aşağı deyilsə, heç nə yaradılmır: sətirdə bu yazılır və sifarişdəki qiymət seçilir.

**Köhnə qiymətlə satışlar.** **Satış > Köhnə qiymətlə satışlar** (qiyməti aşmaq hüququ) sifarişin köhnə qiyməti ilə, ən aşağı qiymətdən aşağı təsdiqlənmiş satışları göstərir: tarix, qaimə, sifariş, anbar, məhsul, miqdar, qiymət, endirim, ən aşağı qiymət, həmin an avans (ödənişləri oxumaq hüququ ilə), yazan və təsdiqləyən. Dövrə və anbara görə süzülür.

**Sifariş nə deyir: Ödəniş, Göndəriş, Satış.** **Müştəri sifarişləri** siyahısında üç sütun var, açıq sifarişin başlığının altındakı sətir də eyni şeyi deyir. Hər vəziyyət siyahıda **Yox**, **Qismən** və ya **Tam** yazılır (sifarişin özündə: **Satılmayıb**, **Qismən satılıb**, **Tam satılıb**; göndəriş və ödəniş üçün də eyni).
- **Satış:** sifariş sətirlərinin nə qədəri təsdiqlənmiş qaimələrdədir. Qaralama qaimə sayılmır.
- **Göndəriş:** sifarişin anbarı bu sifariş üçün göndərilmiş yerdəyişmələrdən malın nə qədərini qəbul edib. **Tam** — mal qəbul edilib, göndəriləsi və ya yolda olan heç nə qalmayıb; anbarın öz qalığından artıq satılmış mala yerdəyişmə lazım deyil. Xətt (—) sualın yaranmadığını bildirir: sifarişdə mal yoxdur, ya da tam satılıb və onun üçün heç nə göndərilməyib.
- **Ödəniş** (yalnız ödənişləri oxumaq hüququ olanda): **Ödənilməyib**, **Qismən ödənilib** və ya **Tam ödənilib**. Siyahıda ödənilən məbləğ, başlığın altındakı sətirdə isə ödənilən məbləğ və sifarişin dəyəri göstərilir (məsələn `180,00 / 405,00`). Sifariş **Ödənilməyib** olanda heç birində rəqəm yoxdur. Sifarişdə saxlanan pul və təsdiqlənmiş qaimələrdə ödənilən məbləğ sayılır, kredit-notlar çıxılır; qaimədəki əlavə mal sayılmır. Tam satılmış və borcu qalmayan sifariş, məbləğ sifarişin dəyərindən az olsa da, **Tam ödənilib** göstərilir (məsələn, bugünkü aşağı qiymətlə satılanda).
- Vəziyyətlər serverdən oxunur. Sifarişi yadda saxlayandan və ya üzərində pul hərəkəti edəndən sonra başlığın altındakı sətir onları yenidən oxuyur. Sifarişin status nişanı dəyişmir: qaimələri hamısını əhatə edənə qədər **Qaralama** qalır.
- Sütunları siyahının sütun seçimində gizlətmək olar. Ödənişləri oxumaq hüququ olmayanda **Ödəniş** sütunu yoxdur.

**Pul haqqında açıq söz.** Avanslar yalnız ƏDV ödəyicisi olmayan şirkət üçündür. Pulu saxlayan 543 hesabı [mühasibat cədvəlində](posting-reference.md) "mühasib təsdiqləməlidir" kimi qeyd olunub: mühasib sözünü deyənə qədər real avans qəbul etməyin. **Pul sifarişdən qaimədə istifadə olunubsa**, **Sifariş üzrə pul** bölməsində sətir "*qaimə* qaiməsində istifadə olunub", geri götürülübsə "*qaimə* qaiməsindən geri götürülüb" yazır; **Geri götür** düyməsi yalnız ödənişi ləğv etmək (`payments.reverse`) hüququ olan üzvə görünür.

**Sətirlərin hədləri.** Hər sətirdə miqdar 0-dan böyük, qiymət 0 və ya daha çox, endirim isə 0-dan 100-ə qədər olmalıdır. Əks halda sifariş yadda saxlanmır (yeni sifariş də, saxlanmış sifarişdəki dəyişiklik də); yazdıqlarınız ekranda qalır.

Yadda saxlanmamış və ya silinməyə işarəli sifarişdən qaimə yaradılmır.

**Sifarişin hissə-hissə satılması.** Qismən satılmış sifarişin sətirlərində **Satılıb** və **Qalıb** göstərilir; qaralama qaimələrdəki miqdar da satılmış sayılır. Sətirlərin altında **Sifarişin qaimələri** siyahısında hər qaimə tarixi, anbarı və vəziyyəti ilə göstərilir; açmaq üçün onun üzərinə basın. Yalnız öz mağazalarınızın qaimələrini görürsünüz. Qaralama qaimədə miqdarı azaldıb yadda saxlayın və ya həmin qaiməni silinməyə işarələyin: çıxarılan hissəni **Əsasında yarat** ilə yenidən satmaq olar. Pəncərə açıq ikən sifariş dəyişibsə, heç nə yaradılmır: pəncərə indiki miqdarları göstərir, qalıqdan çox olan miqdarı azaldır, nə yazdığınızı bildirir və **Yarat** düyməsini yenidən basmağınızı gözləyir. Əlavə edilmiş, yaxud məhsulu, qiyməti və ya endirimi dəyişdirilmiş sətir qalan bütün miqdarla işarələnir və pəncərə sətirlərin dəyişdirildiyini bildirir. Ən aşağı qiymətinizdən aşağı qiymət rədd edilir və sətirdə ən aşağı qiymət göstərilir.

- Sifarişin silinməyə işarələnməmiş qaiməsi varkən sifariş dəyişdirilmir: yadda saxlama rədd edilir. Belə qaimədə sifarişin müştərisi qalır.
- Qaiməsi olan sifariş (qaimə işarəli olsa da) silinmir.
- Qaralama qaiməsi olan sifariş silinməyə işarələnmir. Qaimələri təsdiqləndikdən sonra sifarişin işarələnməsi satılmamış hissəni bağlayır; təsdiq sualı bunu əvvəlcədən bildirir. Qalanını yenidən satmaq üçün işarəni götürün.
- İşarəli qaimənin işarəsi bu hallarda götürülmür: sifariş işarəlidir, sifarişin müştərisi dəyişdirilib və ya məhsullar artıq yenidən qaiməyə yazılıb. [Satış limitiniz](api-appendix.md#üzvün-ən-aşağı-satış-qiyməti) varsa, qaimədəki qiymət bu günkü ən aşağı qiymətinizdən aşağı olduqda və sifarişdə eyni qiymət və endirimlə həmin miqdar artıq qalmadıqda da işarə götürülmür.

**Rezerv edilən məhsullar.** Açıq sifariş ondan yaradılmış qaimələrə hələ düşməmiş hissəni öz anbarında rezerv edir. Sifarişdən yaradılmış qaralama qaimə öz məhsullarını öz anbarında rezerv edir. Qaimə təsdiqlənəndə və ya sənəd silinməyə işarələnəndə rezerv bitir; yalnız qaimə işarələnəndə məhsullar sifarişə qayıdır. Xidmətlər rezerv edilmir. [Anbar hesabatı](reports.md) nəyin rezervdə, nəyin sərbəst olduğunu göstərir. Anbarı olmayan sifariş hesabatın **Anbarsız** sətrində sayılır. Rezerv başqa sənədin təsdiqlənməsinə mane olmur: təsdiqlənmə yalnız anbardakı qalığı yoxlayır.

**Qalıq xəbərdarlığı.** Yadda saxlanmış qaralama qaimədə anbardakı sərbəst qalıqdan (qalıq minus başqa sənədlərin rezervi) çox məhsul tələb olunursa, həmin məhsullar başlığın üstündə sadalanır. Bu yalnız xəbərdarlıqdır, sənədi yadda saxlaya bilərsiniz. Anbardakı qalıq çatmırsa və şirkət mənfi qalığa icazə vermirsə, təsdiqləmə rədd edilir. Sətrin altında artıq çatmadığı yazılan mallar yuxarıda təkrar sadalanmır; orada yalnız başqa sənədlərin rezervi qalır (0.1.16-dan sonrakı versiyada). Yadda saxlanmamış dəyişiklik olduqda xəbərdarlıq gizlədilir; onu görmək üçün anbar qalıqlarına baxış icazəsi lazımdır.

## Sifarişin mallarını mağazasına göndərmək

Anbar müştəri sifarişinin mallarını sifarişin **Anbar** sahəsindəki mağazaya anbarlar arası yerdəyişmə ilə göndərir. Bunun üçün sifariş üzrə göndərmək icazəsi lazımdır (`sales.order_transfer`; Administrator və Anbar rolları; bu icazədən əvvəl yaradılmış şirkətdə onu rola əlavə edənədək yalnız Administrator rolunda olur).

1. **Anbar > Sifarişlər üzrə göndəriş** bəndini açın. Orada göndəriləcək malı olan sifarişlər mağazası, malları, **Göndəriş** vəziyyəti və **Yolda** olan malı ilə göstərilir. **Mağaza** və ya **Axtarış** (sifarişin nömrəsi və ya məhsul) ilə daraldın. Qiymət, müştəri və pul göstərilmir. Sifarişin özündən də eyni pəncərə **Əsasında yarat > Anbarlar arası yerdəyişmə** ilə açılır.
2. Sifarişi açıb **Göndər** basın. **Haradan (anbar)** seçin. **Haraya (anbar)** sifarişin mağazasıdır, tarix bu gündür. Qalığı olan hər sətir bütün **Göndəriləcək** miqdarı ilə işarəlidir; miqdarı azaldın və ya işarəni götürün. Seriya ilə uçotu aparılan məhsul üçün seriya seçilməlidir. Anbar qalığını görmək icazəniz varsa, **Anbarda** sütunu seçilmiş anbardakı miqdarı göstərir.
3. **Göndər** basın.

Bundan sonra:

- Sifariş daha dəyişdirilmir. Sətirlərində **Göndərilib** və **Yolda** göstərilir, **Sifarişin yerdəyişmələri** cədvəlində hər yerdəyişmə var. Yolda malı olan sifarişi silinməyə işarələmək olmur.
- **Qəbulu təsdiqləmək tələb olunsun** açıqdırsa, mağaza malı [yolda olan mal](goods-on-the-way.md) kimi qəbul edir.
- Mağazanın öz ehtiyatından artıq satdığı mal **Göndəriləcək** sayına daxil deyil.
- Təsdiqlənmiş yerdəyişməni dəyişmək və ya ləğv etmək olmur.

## Müştəri sifarişi üzrə pul

Mal qaiməyə yazılmazdan əvvəl sifariş üzrə pul qəbul etmək, onu geri qaytarmaq və səhv daxil edilmiş yazılışı ləğv etmək olar. Bunun üçün şirkət ƏDV ödəyicisi olmamalı, sifariş yadda saxlanılmış və **Anbar** seçilmiş olmalıdır. Pulu saxlayan 543 hesabı [mühasibat cədvəlində](posting-reference.md) "mühasib təsdiqləməlidir" kimi qeyd olunub: mühasib sözünü deyənə qədər real avans qəbul etməyin. Sifarişin qaiməsini təsdiqlədikdə saxlanılan pul qaimədə özü istifadə olunur: qaimənin satdığı sifariş edilmiş mal üçün və sifarişin qiymətlərindən çox olmayaraq; məbləği heç kim seçmir. Sifarişin qaralama qaiməsində yekunların altında **Sifarişdəki puldan** və **Ödənilməli** göstərilir (`payments.read` ilə; yadda saxlanmamış dəyişiklik olduqda bu iki sətir gizlədilir), təsdiqlənmiş qaimədə isə **Sifarişdəki puldan**. Qaimənin qalan hissəsi adi qaydada ödənilir. Pul saxlanılarkən sifarişin başqa müştəri üçün və ya başqa anbardan olan qaiməsi təsdiqlənəndə imtina edilir (`sales.order_advance_customer_mismatch`, `sales.order_advance_other_shop`, 409). **Sifariş üzrə pul** bölməsi hər istifadəni ayrıca sətirdə göstərir: qaimənin nömrəsi, **qaiməsində istifadə olunub** sözləri və saxlanılan puldan çıxılan məbləğ.

| Nə üçün | Nə lazımdır |
|---|---|
| sifariş üzrə pulu görmək | `payments.read` (onsuz sifarişdə pul barədə heç nə görünmür) |
| pul qəbul etmək | `payments.write` |
| pulu qaytarmaq | `payments.refund` |
| yazılışı ləğv etmək, pulu qaimədən geri götürmək | `payments.reverse` |

1. **Pul qəbul etmək.** **Satış > Müştəri sifarişləri** bəndində sifarişi açın, **Əsasında yarat** düyməsini basıb **Ödəniş qəbzi** seçin (sifarişdə pul yazılışı olandan sonra **Ödəniş qəbzi** düyməsi **Sifariş üzrə pul** bölməsində də olur). **Üsul** və kassanı seçin, **Məbləğ** yazın və **Yadda saxla** düyməsini basın. **Ən çoxu qəbul edilə bilər**: hələ təsdiqlənmiş qaiməyə düşməmiş malın dəyəri, saxlanılan pul çıxılmaqla. Qaralama qaimə buna mane olmur, bütün sifarişi əhatə etsə də.
2. **Pulu qaytarmaq.** **Sifariş üzrə pul** bölməsində **Pulu qaytar** düyməsini basın, üsulu və kassanı seçin, məbləği və səbəbi yazın. Saxlanılandan artıq qaytarmaq olmur. Nağd pul müştərinin bu sifariş üzrə nağd ödədiyi qədər qaytarılır, sifariş və onun qaimələri üzrə artıq qaytarılmış nağd pul çıxılmaqla; qalanı ödənildiyi üsulla qaytarılır. Daha çox nağd pulu yalnız yazılışları ləğv edə bilən (`payments.reverse`) istifadəçi qaytara bilər.
3. **Səhv yazılışın ləğvi.** Sətrindəki **Ödənişi ləğv et** düyməsini (pul qaytarılmasının sətrində **Ləğv et**) basın və səbəbi yazın. Bu, yalnız səhv daxil edilmiş yazılış üçündür; alıcıya həqiqətən qaytarılan pul **Pulu qaytar** ilə yazılır.
4. **Pulu qaimədən geri götürmək.** Pul qaimədə səhvən istifadə olunubsa, həmin sətirdə **Geri götür** düyməsini basın və səbəbi yazın. Pul bu günün tarixi ilə yenidən sifarişdə saxlanılır və qaimə üzrə borc yaranır. Onu bu qaimədə ikinci dəfə istifadə etmək olmur: qaimə adi qaydada ödənilir. Qaimə üzrə qaytarılmış pul bu məbləğə əsaslandıqda (əvvəlcə həmin qaytarmanı ləğv edin) və sifariş silinməyə işarələnəndə imtina edilir.

Hər yazılış bu günün tarixi ilə yazılır: əvvəlki tarixi, o cümlədən bank çıxarışının tarixini seçmək olmur.

Sifarişdə pul olduqda:

- Pulun bir hissəsi saxlanıldıqca sətirləri dəyişmək və sifarişi silinməyə işarələmək olmur. Tarixi və şərhi dəyişmək olar.
- İlk yazılışdan sonra müştərini və anbarı dəyişmək, sifarişi silmək olmur, pulun hamısı qaytarılsa da.
- İlk pul qəbul ediləndə sifarişin qiymətləri sizin [ən aşağı satış qiymətinizlə](api-appendix.md#üzvün-ən-aşağı-satış-qiyməti) yoxlanılır. Ondan aşağı qiymətli sifarişdə ilk pulu belə məhdudiyyəti olmayan istifadəçi qəbul etməlidir.

## Ödəniş qeyd etmək

`payments.write` icazəsi lazımdır (Administrator, Mühasib, Kassir, Satış və Satıcı-menecer rolları).

1. Təsdiqlənmiş qaiməni açın.
2. Qaimədə borc qaldıqca görünən sarı **Ödəniş al** düyməsini basın və ya **Əsasında yarat** basıb **Ödəniş qəbzi** seçin. Ödənişi geri götürülmüş pərakəndə satışda düymə sənədin üstündəki bildirişdədir: **Ödəniş qəbul et**.
3. Pəncərədə qaimə üzrə yekun məbləğ, kredit qaimələri (yalnız varsa), ödənilən məbləğ və **Ödənilməli qalıq** göstərilir. Tarixi, üsulu (**Nağd**, **Kart** və ya **Bank**; əvvəlcə **Nağd** seçilidir) və məbləği yoxlayın. Məbləğdə vergüldən sonra ən çoxu iki rəqəm ola bilər; çox olsa, pəncərə "Məbləği rəqəmlə, vergüldən sonra ən çoxu iki rəqəmlə yazın, məsələn 10,50." yazır. Birdən çox aktiv anbar varsa, nağd və kart üçün **Kassa** da göstərilir: əvvəlcə qaimənin anbarı seçilidir. **Nağd** üçün istəyə görə doldurulan **Alınan pul** xanası da var: altında **Qaytarılacaq** və ya **Çatışmır** göstərilir, rəqəm saxlanılmır. Sonra **Yadda saxla** (Enter) basın. "Ödəniş qeydə alındı." görünür. Bu gündən (şirkətin saat qurşağı ilə) sonrakı tarix "Tarix bu gündən sonra ola bilməz." ilə rədd edilir (`payments.date_future`, 400); heç nə qeydə alınmır. Ödəniş göndərilərkən ikinci Enter heç nə göndərmir.

**Satış > Ödəniş qəbzləri** ödənişlərin, alıcılara qaytarılan pulun, həmçinin müştəri sifarişləri üzrə alınmış və qaytarılmış pulun siyahısıdır; sonuncularda sifarişin nömrəsi göstərilir. Müştərinin adını müştəriləri görə bilən istifadəçi görür, digərləri xətt görür.

Müştərinin köhnə proqramdan avansı varsa, qaiməni [ondan ödəmək](old-debts.md#qaiməni-avansdan-ödəmək) olar.

## Ödəniş qəbzini çap etmək

Qəbz alıcının ödədiyi pulun kağızıdır. Bir A4 vərəqində iki eyni nüsxə çap olunur, **Alıcı üçün** və **Mağaza üçün**, hər birində imza yerləri var. Mal və ya sənəd siyahısı uzundursa, iki səhifə olur. Bu sənəd kassa çeki deyil (`PaymentReceipt.tsx`, `PaymentReceipt.test.tsx`).

**Pulu alan kimi.** Ekranda "Ödəniş qeydə alındı." sətri **Qəbzi çap et** və **Bağla** düymələri ilə qalır; qaimədə, satış yaza bilirsinizsə, **Yeni satış** da var: o, həmin pəncərədə boş yeni satış açır. **Qəbzi çap et** basın. Daha bir nüsxə lazımdırsa, yenidən basmaq olar. Bu sətir bu hallarda çıxır:

- qaimədə **Əsasında yarat > Ödəniş qəbzi** ilə ödəniş yazdıqdan sonra;
- qaimədə **Təsdiqlə** ilə təsdiqlədiyiniz [piştaxta satışından](counter-sale.md) sonra;
- [mağazadan borcla satışda](counter-sale.md#mağazadan-borcla-satış) qaimədə **Təsdiqlə**, sonra **Təsdiqlə və ödəniş qəbul et** seçdikdən sonra;
- [köhnə borc](old-debts.md) üzrə **Ödəniş al** ilə;
- [müştərinin bütün borcunu bir məbləğlə](old-debts.md) aldıqdan sonra.

Nağd ödənilən piştaxta satışında bu sətir **Təsdiqlə və bağla** ilə və qaimələr siyahısından təsdiqləyəndə də çıxır. Kartla və ya bankla ödənilən satışı belə təsdiqləyəndə, həmçinin müştəri sifarişi üzrə pul alanda bu sətir çıxmır. Onda qəbzi siyahıdan çap edin.

**Sonradan, siyahıdan** (`payments.read`).

1. **Satış > Ödəniş qəbzləri** bəndini açın. **Ödənişlər** vərəqəsi açılır.
2. Aldığınız pulun sətrini seçin.
3. **Qəbzi çap et** basın.

Qaytarılan pulun, ləğv edilmiş ödənişin və ləğv sətrinin özünün qəbzi yoxdur: **Qəbzi çap et** sönük olur və səbəbi yazılır.

**Vərəqdə nə var**

- Şirkət, **Ödəniş qəbzi** başlığı, qaimənin, sifarişin və ya köhnə sənədin nömrəsi və ödənişin tarixi. Ödəniş elə həmin gün yazılıbsa, saatı da göstərilir. Qəbzin öz nömrəsi yoxdur.
- **Alıcı**, **Ödənilən məbləğ**, **Üsul**, **Hesab-faktura üzrə** (və ya **Köhnə sənəd**, ya da **Sifariş**), **Qalıq borc** və **Qəbul edən**. Məlumatı olmayan sətir çap olunmur. Sifariş üzrə pulda **Qalıq borc** yoxdur.
- Bir qaimənin qəbzində bu sətirlərin altında onun malları yazılır: **Məhsul**, **Miqdar** və **Məbləğ**. Təxminən səkkiz mal sətrinə qədər (adlar uzundursa, daha az) hər iki nüsxə bir səhifəyə sığır; çox olduqda mağaza nüsxəsi ikinci səhifəyə keçir. Köhnə sənədin, sifarişin və ya bir neçə sənədin qəbzində mal siyahısı yoxdur.
- Pul bir dəfəyə bir neçə sənədi ödəyibsə, vərəqdə bir qəbz olur: **Ödənilən məbləğ** hamısıdır, **Ödənilən sənədlər** altında hər sənədin nömrəsi və məbləği, sonra **Müştərinin ümumi qalıq borcu**. Başlıqda sənəd nömrəsi olmur. Siyahı uzundursa, mağaza nüsxəsi ikinci səhifəyə keçir.
- Bir sənəd üzrə qəbzdə **Müştərinin ümumi qalıq borcu** yalnız müştəri həmin sənəddəki qalıqdan çox borcludursa yazılır.
- Bəzi mağazalarla məhdud üzv həmin ödənişin bütün sənədlərini görə bilmirsə, hər sənəd üçün ayrıca qəbz alır.
- **Qalıq borc** çap anındakı borcdur, pul alınan andakı deyil. Yanında hansı tarixə və saata olduğu yazılır, ödənişdən dərhal sonra çap ediləndə də.
- Bir neçə anbarla məhdud üzvün köhnə borc üzrə qəbzində **Qalıq borc** olmur.
- **Pulu verdi** və **Pulu aldı** imza yerləri.

Qəbzin məlumatlarını yükləmək mümkün olmasa, ekran bunu yazır. Ödəniş qeydə alınıb: onu təkrar daxil etməyin. **Qəbzi çap et** yenidən basın.

**İnterfeysdə necə yoxlamalı**

1. Satış rollu üzv kimi tam ödənilməmiş, təsdiqlənmiş qaiməni açın. **Əsasında yarat > Ödəniş qəbzi** basın, məbləğin bir hissəsini yazıb **Yadda saxla** basın. Gözlənilən: "Ödəniş qeydə alındı." və **Qəbzi çap et**.
2. **Qəbzi çap et** basın. Gözlənilən: iki nüsxəli bir vərəq, yazdığınız məbləğ və qalan hissə **Qalıq borc** kimi.
3. **Satış > Ödəniş qəbzləri** açın, həmin sətri seçib **Qəbzi çap et** basın. Gözlənilən: eyni qəbz, **Qalıq borc** yanında indiki tarix və saat.

## Alıcıya pul qaytarmaq

`payments.refund` icazəsi lazımdır (Administrator, Mühasib, Kassir, Satış və Satıcı-menecer rolları). Ödənilmiş qaiməyə kredit qaiməsi təsdiqləndikdə alıcıya pul çatır.

1. Təsdiqlənmiş qaiməni açın. Başlığın üstündə "Alıcıya qaytarılmalı:" və məbləğ göstərilir.
2. **Pulu qaytar** basın.
3. **Üsul** satışın ödənildiyi üsulla açılır (qaimədə həm nağd, həm də kart və ya bank pulu varsa: nağd pul qaytarılan məbləğə çatanda **Nağd**, əks halda ən çox ödənilən üsul). Lazım olsa dəyişin və **Məbləğ** xanasını yoxlayın: orada qaytarıla bilən məbləğ yazılmış olur. Nağd pul yalnız bu günün tarixi ilə qaytarılır. **Kart** və **Bank** üçün **Tarix** dəyişdirilə bilər: qaimənin son ödənişindən, kredit qaiməsindən və ya pul qaytarılmasının ləğvindən bu günədək. Birdən çox aktiv anbar varsa, nağd və kart üçün **Kassa** da göstərilir.
4. **Pulu qaytar** (Enter) basın. "Pulun qaytarılması qeydə alındı." görünür.

Alıcıya çatandan artıq məbləğ rədd edilir və ən çoxu nə qədər olduğu xananın altında yazılır. Qaimədə bu gündən sonrakı tarixli ödəniş və ya kredit qaiməsi varsa, pul həmin tarixədək qaytarılmır. ErpCore fiskal çek vermir.

**Nağd pul qaimə üzrə alınmış nağd pul həddində qaytarılır.** Kartla və ya bankla ödənilmiş pulu eyni üsulla qaytarın. Qaimənin nağd pulu onun nağd ödənişləri və sifarişinin pulundan istifadə etdiyi nağd puldur, qaimə üzrə artıq qaytarılmış nağd pul çıxılmaqla. Sifarişdə hələ pul saxlanılırsa, nağd pul əvvəlcə sifarişdə sayılır. Sifariş və ya onun digər qaimələri üzrə artıq qaytarılmış nağd pul da nəzərə alınır. Bundan artıq nağd pul qaytarmaq üçün ləğv etmək icazəsi də lazımdır (`payments.reverse`, Administrator və Mühasib); bu icazə olmadan heç nə qeydə alınmır və nağd alınandan çox nağd qaytarmağın olmadığı bildirilir (`payments.cash_above_taken`).

## Günün yekunu

`payments.read` icazəsi lazımdır (Administrator, Mühasib, Kassir, Satış və Satıcı-menecer rolları).

1. **Satış > Günün yekunu** bəndini açın (bu, **Ödəniş qəbzləri** səhifəsindəki **Günün yekunu** tabıdır). Əvvəlcə bu gün göstərilir; tarixi oxlarla, tarix xanası ilə və ya **Bu gün** düyməsi ilə dəyişin.
2. Bir anbar varsa, günün yekunu həmin anbarındır. Birdən çoxdursa, ekran bu brauzerdə sonuncu seçilən kassada açılır; heç seçilməyibsə, **Hamısı** göstərilir. **Kassa** siyahısından başqasını seçə bilərsiniz. **Hamısı** seçiləndə, bu gün üçün və `payments.out` icazəsi olanlara **Kassalarda olmalıdır (nağd)** hissəsi hər kassadakı pulu göstərir; kassaya basanda o seçilir. Bəzi anbarlarla məhdudlaşdırılmış istifadəçidə həmişə öz kassalarından biri seçilmiş olur və bütün kassaları birlikdə seçə bilmir; bir anbarı olanda ekranda **Kassa:** və onun adı yazılır.
3. Telefonda, ekranın yuxarısında kassada olmalı pul görünürsə, pulun hesabatı bağlı olur; başlığa basıb açın. **Bu gün yazılmış pul** (başqa tarixdə **{date} tarixinə yazılmış pul**) başlığı altında nağd, kart və bank üzrə **Daxil olan**, **Alıcıya qaytarılan**, **Ləğv** və **Nəticə**, eyni rəqəmlər işçi və kassa üzrə, sonra seçilmiş tarixin yazılışları göstərilir. Həmin gün qeydə alınıb başqa tarix üçün olan yazılışlar ayrıca göstərilir və yekuna daxil deyil. Müştəri sifarişi üzrə alınan pul alındığı gün sayılır.
4. **Avans hesabına ödənilib** bölməsi həmin tarixdə pulu qaimədə istifadə olunan sifarişləri göstərir. Bu pul alındığı gün sayıldığı üçün yekuna əlavə edilmir. **Hamısı** seçiləndə həmin gün qaimə ödənilmiş [köhnə proqramdakı avanslar](old-debts.md#qaiməni-avansdan-ödəmək) da göstərilir.

**Bir mağazanın gününün sonu.** Bir kassa seçiləndə pulun yuxarısında daha iki hissə görünür:

- **Kassada olmalıdır (nağd)**, yalnız bu gün üçün (telefonda məbləğ yuxarıda iri yazılır): **Günün əvvəli**, pulu dəyişən hərəkətlər və **İndi**. Sıfır olan sətirlər göstərilmir. Bunu həmin mağaza ilə məhdudlaşdırılmış istifadəçi və `payments.out` icazəsi olanlar görür ([kassa](tills.md)). Başqa tarixdə ekranda "Kassada olmalı olan yalnız bu gün üçün göstərilir." yazılır.
- **Bu gün satılıb, ödənilməyib** (başqa tarixdə **{date} tarixində satılıb, hələ ödənilməyib**): qaimələrin sayı və qalıq məbləği, sonra hər qaimə müştərisi, **Məbləğ** və **Qalıq** ilə. **Ödəniş qəbul et** (`payments.write` lazımdır) pulu elə buradan qəbul edir; nömrə qaiməni açır (`sales.read` lazımdır). Borc yoxdursa, "Bu gün satılanların hamısı ödənilib." yazılır.

**Kağızda.** **Çap** düyməsi bir kassanın gününü A4 vərəqdə verir; rəqəmlər düyməni basanda yenidən oxunur. Bütün kassalar birlikdə göstərilirsə, əvvəlcə birini seçin. Vərəqdə bunlar olur:

- mağaza və kassir: bu cihazda axırıncı seçilmiş işçi və ya sizin öz adınız;
- bu gün üçün və yalnız **Kassada olmalıdır (nağd)** hissəsini görənlərə: onun bütün sətirləri, sıfırlar da daxil olmaqla, və **Sayıldı** ilə **Fərq** əl ilə yazılması üçün yer;
- üsul üzrə pul;
- həmin tarixin ödənilməmiş hər qaiməsi: məbləği, ödənilən və qalıq. Geri qaytarılan mal müştərinin adının altında **Kredit qaimələri** kimi yazılır;
- kassanı təhvil verənin və qəbul edənin imza yerləri.

Hansısa hissə oxuna bilmirsə, heç nə çap olunmur və ekranda bu yazılır. **Çap** düyməsini yenidən basın.

Bir anbarı olan şirkətdə məhdudiyyəti olmayan istifadəçinin seçəcəyi **Kassa** yoxdur, ona görə bu iki hissə göstərilmir.

Üsul üzrə göstərilən pul kassadakı nağd pul deyil: ilkin qalıq və xərclər daxil deyil, kart və bank ödənişi də kassadakı nağda daxil deyil. Başqa işçilərin adlarını Administrator və Mühasib görür; digərləri öz sətirlərində **Siz**, qalanlarında xətt görür.

## Sifarişlər üzrə alınmış pul

`payments.read` icazəsi lazımdır. **Satış > Ödəniş qəbzləri** səhifəsində **Sifarişlər üzrə alınmış pul** tabını seçin: seçilmiş günün sonunda pul saxlanılan müştəri sifarişləri və onların cəmi göstərilir. Sifarişi açmaq üçün üzərinə klikləyin. Yalnız bəzi anbarlarda işləyirsinizsə, həmin anbarların sifarişlərini görürsünüz. Sifarişlərdən sonra [köhnə proqramdakı avanslar](old-debts.md#müştərilərin-başlamazdan-əvvəl-ödədiyi-avanslar) gəlir; yalnız bəzi anbarlarda işləyən istifadəçi onları görmür.

## Səhv daxil edilmiş yazılışın ləğvi

Bunu yalnız səhv daxil edilmiş yazılış üçün edin, məsələn, məbləğ səhv yazılıb və ya ödəniş iki dəfə daxil edilib. Pulun alıcıya həqiqətən qaytarılması ləğv deyil. Ləğvi Administrator və Mühasib edə bilər.

1. **Satış > Ödəniş qəbzləri** siyahısını açıb sətri seçin.
2. **Ödənişi ləğv et** basın (pul qaytarılmasının sətri seçiləndə düymə **Ləğv et** adlanır).
3. **Ləğvin tarixi** xanasını yoxlayın və **Səbəb** xanasında bir sətirlik səbəb yazın. Səbəbdə şəxsi məlumat yazmayın: o, siyahılarda və yüklənən fayllarda görünür.
4. Pəncərədə eyni adlı düyməni basın.

Ləğv edilmiş sətir siyahıda qalır və **Ləğv edilib** işarəsi alır. Əks məbləğ və səbəblə yeni **Ləğv** sətri yaranır, jurnalda isə ləğvin tarixi ilə əks yazılış aparılır. Bir yazılış bir dəfə ləğv edilir, ləğvin özü ləğv edilmir. Pulu artıq alıcıya qaytarılmış ödəniş ləğv edilmir: əvvəlcə pul qaytarılmasını ləğv edin.

## Anbarda kifayət qədər qalıq yoxdur

Anbardakından çox məhsul tələb edən təsdiqləmə rədd edilir. Mesaj məhsulu adlandırır. Anbar sənədində: "{name} ({code}): anbarda kifayət qədər yoxdur. Mövcud: {available}, tələb olunan: {requested}." Satış qaiməsini siyahıdan təsdiqləyəndə mesajda qaimə və anbar da yazılır: "Qaralama qaimə ({date}), {customer}: «{warehouse}» anbarında {name} ({code}) {available} var, {requested} tələb olunur." Bir neçə mal çatmırsa, hamısı siyahı ilə göstərilir. Kodu olmayan məhsulda mötərizə yazılmır. Miqdarlar şirkətin ədəd formatı ilə göstərilir.

Miqdarı azaldın və ya, anbar səhv seçilibsə, düzgününü seçin, sonra yenidən təsdiqləyin. Mal anbardadırsa, amma qalıqda yoxdursa, onu mədaxil etmək lazımdır (`inventory.write`). Bu icazəsi olmayan istifadəçiyə (məsələn, Kassirə) satış ekranı bunu anbardardan və ya administratordan xahiş etməyi yazır.

0.1.16-dan sonrakı versiyada, satışı təsdiqləyə bilirsinizsə, mal əlavə edilən və ya miqdar yazılan kimi çatmayan sətir bunu məhsulun altında yazır; qalıq təsdiqləmədə yenə yoxlanılır. Qaimədə təsdiqləmə qalığa görə rədd edilsə, pəncərə açılmır: kursor ilk çatmayan sətrə keçir. Sözlər belədir: **Anbarda {available} qalıb, tələb olunan: {requested}.** və ya **Anbarda qalmayıb. Mövcud: {available}.** **Miqdarı {available} et** qalan miqdarı sətrə yazır, **Sətri sil** isə sətri çıxarır (telefonda növbəti dəyişikliyə qədər **Geri qaytar** onu qaytarır). Eyni məhsulun yuxarıdakı və aşağıdakı başqa sətirlərinin götürdüyü miqdar çatmayan sətrə təklif olunmur; həmin sətirləri dəyişəndə və ya siləndə bu, dərhal nəzərə alınır. Çatmayan məhsulların heç birindən qalmayıbsa, mesaj miqdarı azaltmağı təklif etmir. Sətrin miqdarı, məhsulu və ya anbar dəyişdiriləndə altındakı sözlər silinir və yenidən yoxlanılır. Mal başqa vəziyyətdə anbarda varsa, sözlərin davamında o da yazılır; seriyalı malda isə qalanını başqa seriyadan ayrı sətirlə yazmaq təklif olunur. İlk çatmayan sətrin altında daha nə etmək olar, o da yazılır: başqa anbar seçmək və ya malı mədaxil etmək, mədaxil hüququ yoxdursa, bunu kimdən xahiş etmək.

Satış qaiməsində mal **Təsdiqlə** basılan kimi yoxlanılır: çatmayan varsa, pul alınan pəncərə açılmır və ayrıca mesaj çıxmır: yuxarıdakı kimi sətrin altında yazılır. 0.1.16-da isə mesaj pəncərədə çıxır. Bu erkən yoxlamada dayandırılan satışı yoxlama yadda saxlamır: yeni satış yadda saxlanılmamış qalır. Sonra, təsdiqləmə zamanı rədd edilən satış qaralama kimi saxlanılır və ekran bunu yazır: qalığa görə rədd edilibsə, ilk çatmayan sətrin altında, başqa halda mesajda. Satış və qaytarma siyahılarının altındakı cəmlər yalnız təsdiqlənmiş sənədləri sayır.

## Qaytarmalar (kredit qaimələri)

**Satış > Qaytarmalar** kredit qaimələrinin siyahısıdır; birini açıb baxmaq və çap etmək olar. Ekranda yaratmaq PR #289 ilə əlavə olunub. `sales.credit` lazımdır; təsdiqləmək üçün `sales.post` və `sales.credit` (Administrator, Mühasib, Kassir, Satış və Satıcı-menecer rolları). Mal qaytarılmadan qiyməti azaltmaq üçün əlavə olaraq `sales.credit_price` lazımdır (Administrator və Mühasib). Bu icazə olmadan yalnız qaytarılan mala kredit qaiməsi yazılır, yalnız xidmətlərdən ibarət qaimədə isə kredit qaiməsi təklif olunmur.

Telefonda qaytarmanı açmaq üçün onun sətrinə toxunun: qaralamanın hələ nömrəsi yoxdur.

`sales.credit` icazəsi ilə **Qaytarmalar** siyahısındakı **Yarat** (Ins) **Qaytarma üçün qaiməni seçin** pəncərəsini açır: təsdiqlənmiş qaiməni seçin, 1-ci addımdakı kredit qaiməsi forması açılır. Bu icazə olmadıqda siyahıda **Yarat** yoxdur.

1. Təsdiqlənmiş qaiməni açın. **Əsasında yarat** basıb **Qaytarma (kredit qaiməsi)** seçin. Forma "{nömrə} üzrə yeni kredit qaiməsi" adlanır.
2. `sales.credit_price` icazəniz varsa, **Növ** seçin: **Malın qaytarılması** və ya **Qiymətin azaldılması**. Bu icazə olmadan seçim yoxdur, forma qaytarmadır. Tarixi yoxlayın (susmaya görə bu gün). Tarix qaimənin tarixindən əvvəl ola bilməz: yadda saxlama da, təsdiqləmə də rədd edilir. Qaimədən əvvəlki tarixli qaralama silinmək üçün işarələnir və yenidən yaradılır. Bəzi anbarlarla məhdudlaşdırılmış istifadəçi yalnız bugünkü tarixlə yazır ([bir neçə mağaza](several-shops.md)).
3. Qaytarmada uyğun sətirlərə qaytarılan miqdarı yazın; xidmətlər siyahıda yoxdur, çünki xidmət qaytarılmır. Qiymət azalmasında yeni qiyməti yazın.
   Hər sətirdə **Qalan miqdar** (qaimədəki miqdardan təsdiqlənmiş qaytarmalar çıxılmaqla) və **Cari qiymət** (son təsdiqlənmiş qiymət azalmasının qiyməti, yoxdursa qaimədəki qiymət) də göstərilir. Kredit qaiməsi qaralamaları sayılmır. Qaytarılan miqdar **Qalan miqdar**-dan çox ola bilməz, yeni qiymət isə **Cari qiymət**-dən aşağı olmalıdır (PR #450).
4. Yekun məbləğlər yazdıqca sətirlərin altında göstərilir. **Yadda saxla** basın. Saxlanmış qaralama açılır.
5. **Təsdiqlə** və ya **Təsdiqlə və bağla** basın. 0.1.16-dan sonrakı versiyada `sales.post` icazəniz varsa, qaytarma formasının özündə **Təsdiqlə** (Ctrl+Enter) düyməsi var: qaralamanı saxlayır və sualı bir dəfə verir. Qaytarmadan sonra alıcıya pul qaytarılmalıdırsa, pulu qaytarma pəncərəsi özü açılır. Həmin versiyada telefonda qaytarma sətrində satılan miqdar, endirimdən əvvəlki qiymət (ƏDV ödəyicisində ƏDV ilə; endirim varsa, o da yazılır) və qaytarılan miqdarın xanası göstərilir.

Kredit qaiməsinin qaralaması dəyişdirilmir; lazım olsa, yenisini yaradın. Qiymət artımı üçün debet qaiməsi lazım olardı; belə sənəd yoxdur.

## Sənəd strukturu

Saxlanmış sifarişdə, qaimədə və ya kredit qaiməsində **Sənəd strukturu** düyməsini basın. Pəncərədə zəncir görünür: sifariş, ondan yaradılmış qaimələr, onların kredit qaimələri və ödənişləri, məbləğləri ilə. Sifarişin birdən çox qaiməsi təsdiqlənibsə və pəncərəni sifarişdən açırsınızsa, yekun məbləğlər hər qaimə üçün ayrıca göstərilir, ödənişlər isə ən köhnəsindən başlayaraq qaiməsinin nömrəsi ilə sadalanır. Açdığınız sənəd "(bu sənəd)" ilə işarələnir. Təsdiqlənmiş qaimə üçün **Qaimə üzrə yekun məbləğ**, **Kredit qaimələri**, **Ödənilib** və **Ödənilməli qalıq** da göstərilir. Qaralama kredit qaiməsi "hesablanmır" kimi qeyd olunur. Ödənişlərə girişiniz yoxdursa, sənədlər yenə görünür, amma ödənişlər və dörd yekun məbləğ gizlədilir və səbəbi yazılır. Bu funksiyadan əvvəl sifarişdən yaradılmış qaimədə sifariş yadda saxlanmayıb: pəncərə həmin qaimədən və ya onun kredit qaiməsindən açılanda sifariş görünmür. Sifarişdən açılanda isə həmin qaimə görünür.

## Çap edilmiş sənəddə nə var

- **Hər mal üçün bir sətir**: qiymət, endirim və məbləğlər yanında yazılır. Sətirlərin altında sətirlərin sayı və hər ölçü vahidi üçün ayrıca miqdar göstərilir (ədəd kiloqramla toplanmır).
- **Yekun və iki imza sətri**, "Təhvil verdi" və "Təhvil aldı", hər sənəddə olur. Son iki sətir həmişə yekun və imzalarla eyni səhifədə qalır.
- **Rəqəmlər və tarixlər ekrandakı kimi**: kağız şirkətin rəqəm və tarix formatı ilə yazılır ([ayarlar](settings.md)). Format saxlanmayıbsa, sənədin dilinə uyğun yazılır. Kağızda həmişə valyutanın kodu (məsələn, AZN) yazılır; məbləğlər iki onluq rəqəmlə, qiymət isə dördə qədər onluq rəqəmlə göstərilir.
- **Şirkətin telefonu**, şirkətin məlumatlarında yazılıbsa, satıcının hissəsində çap olunur. Sənəd təsdiqlənəndə yazılmış telefonu saxlayır; telefon yazılmamışdan əvvəl və ya bu versiyadan əvvəl təsdiqlənmiş sənəddə telefon olmur.

PDF-i artıq hazırlanmış sənəd həmin PDF-i saxlayır: o, yenidən çəkilmir. [**Sadə** nüsxə](#vöen-li-və-ya-sadə-çap) saxlanmır: hər dəfə yenidən çəkilir, ona görə köhnə sənəd üçün də bu görünüşdə olur.

## Qaralamaya PDF kimi baxış

Təsdiqlənməmiş qaimə və ya kredit qaiməsində **Önizləmə (PDF)** basın (PR #289). Düymə yalnız sənəd saxlanıb və dəyişdirilməyibsə işləyir; əks halda "Əvvəlcə sənədi yadda saxlayın." yazılır. PDF-də qaralama su nişanı var və o, heç yerdə saxlanmır.

## Telefonda PDF

Telefonda **Çap** faylı dərhal yükləmir: PDF ayrıca ekranda açılır, təsdiqlənmiş qaimədə isə düymənin adı **Göstər: Qaimə** olur (təsdiqlənmiş kredit qaiməsində **Göstər: Qaytarma**, qiymətin azaldılmasında isə **Göstər: Kredit qaiməsi**). **Paylaş** faylı telefondakı proqramlara ötürür (brauzer fayl paylaşa bilmirsə, bu düymə göstərilmir), **Çap** çap edir, **Yüklə** faylı saxlayır. Böyütmək üçün iki dəfə toxunun və ya iki barmaqla açın; **Bağla** və ya telefonun geri düyməsi sənədə qaytarır. Qaralamanın **Önizləmə (PDF)** düyməsi eyni ekranı yalnız **Yüklə** ilə açır.

## Tez-tez rast gəlinən xətalar

| Mesaj | Məna | Həll |
|---|---|---|
| "Doldurun: …" | Tələb olunan dəyər yoxdur; mesaj onu (sətir nömrəsi ilə) adlandırır | Doldurun |
| "Sənəd saxlanmadı: …" | Server saxlamadan imtina etdi, məsələn qaralamanı başqası dəyişib (`sales.stale_version`) | Səbəbi oxuyun; dəyişibsə, qaralamanı yenidən açın |
| "Sənəd təsdiqlənmədi: …" | Məsələn, anbarda kifayət qədər qalıq yoxdur və ya ƏDV azadolma əsası çatışmır | Səbəbdə adı çəkilən dəyəri düzəldin |
| "Sənəd təsdiqlənmədi: Sənəd siz açandan sonra dəyişib; səhifəni yeniləyib yenidən cəhd edin." (`sales.stale_version`). Sifarişdən: "Qaimə yaradılmadı: …" | Sənəd başqa pəncərədə və ya başqa adam tərəfindən dəyişdirilib, ona görə heç nə təsdiqlənməyib və yaradılmayıb | Səhifəni yeniləyin, sənədi yoxlayın, sonra yenidən cəhd edin |
| "Sənəd təsdiqlənmədi: Verilmə tarixi bugünkü tarixdən sonradır." | Tarix şirkətin saat qurşağındakı bu gündən sonradır | Bu günü və ya daha əvvəlki tarixi yazın |
| "Sənəd təsdiqlənmədi: … (tarix) tarixində sayılıb…" (`inventory.sold_before_count`) | Mal sənədin tarixində və ya ondan sonra sayılıb | Qaimənin tarixini saymadan sonraya qoyun, sayım bu gün olubsa, bu günə; kredit qaiməsi üçün eyni qayda ilə yenisini yaradın, bunu isə silinməyə işarələyin |
| "Sənəd təsdiqlənmədi: … üzrə ilkin qalıq (tarix) tarixindəndir…" (`inventory.sold_before_opening`) | Sənədin tarixi malın ilkin qalığından əvvəldir | Həmin və ya daha sonrakı tarixi yazın; kredit qaiməsi üçün yenisini yaradın, bunu isə silinməyə işarələyin |
| "Sənəd təsdiqlənmədi: … (tarix) tarixində qalıq …" (`inventory.short_on_date`) | Sənədin tarixindən bu günə qədər hansısa gündə anbarda kifayət qədər mal olmayıb | Mesajdakı tarixi və ya miqdarı yazın, yaxud əvvəlcə çatışmayan malı sənəddən gec olmayan tarixli mədaxillə daxil edin |
| "Sənəd təsdiqlənmədi: Verilmə tarixi son təsdiqlənmiş qaimənin tarixindən (tarix) əvvəldir…" (`sales.issue_date_before_last`) | Həmin ildə, istənilən anbar üzrə, daha sonrakı tarixli qaimə artıq təsdiqlənib | Həmin tarixi və ya daha sonrakını yazın. O gün hələ gəlməyibsə (yeniləmədən və ya saat qurşağı dəyişəndən sonra mümkündür), həmin gün təsdiqləyin |
| "Sənəd təsdiqlənmədi: Bu kredit qaiməsinin tarixi son təsdiqlənmiş kredit qaiməsinin tarixindən (tarix) əvvəldir…" (`sales.credit_note_date_before_last`) | Daha sonrakı tarixli kredit qaiməsi artıq təsdiqlənib, yadda saxlanmış kredit qaiməsi isə dəyişdirilmir | Həmin və ya daha sonrakı tarixlə yeni kredit qaiməsi yaradın, bunu isə silinməyə işarələyin |
| "Sənəd təsdiqlənmədi (sətir {line}): {product}: bu qaralama saxlanandan sonra ölçü vahidi dəyişib: əvvəl “{was}”, indi “{now}”. Miqdarı yoxlayın və qaralamanı yenidən saxlayın." Belə sətir bir neçədirsə, hamısı ayrı-ayrı göstərilir (`sales.line_unit_stale`, 400) | Sətirdəki məhsulun vahidi qaralama saxlanandan sonra dəyişib | Qaralamanı açın, miqdarı yoxlayın və yenidən saxlayın. |
| "Sənəd saxlanmadı: Aşağıdakı sətirləri düzəldin. …", hər sətirdə "Bu məhsul aktiv deyil və ya silinməyə işarəlidir. Başqa məhsul seçin və ya sətri silin." (`sales.product_invalid`, 400). Belə sətir birdirsə, səbəb və sətrin nömrəsi cümlənin özündə yazılır | Sətirlərdəki məhsullar artıq aktiv deyil və ya silinməyə işarələnib | İşarələnmiş hər sətri dəyişin və ya silin, sonra yenidən saxlayın |
| "Satış sənədlərinə girişiniz yoxdur." | Rolunuzda icazə yoxdur | Administratora müraciət edin |

## Əlaqəli səhifələr

- [navigation.md](navigation.md), [partners.md](partners.md), [products.md](products.md), [reports.md](reports.md)
