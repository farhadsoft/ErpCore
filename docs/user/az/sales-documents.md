# Satış sənədləri: jurnal və qaimə forması

## Məqsəd

Qaimələri ekranda tapmaq, yaratmaq, keçirmək və çap etmək, kredit qaimələrinə baxmaq. PR #230 və #231 ilə əlavə olunub (GH #213). Müştəri sifarişləri, ödəniş və hərəkətlər aşağıda izah olunur.

## İlkin şərtlər

- Daxil olunmuş sessiya ([getting-started](getting-started.md)).
- İcazələr: sənədlərə baxmaq üçün `sales.read`, yaratmaq və saxlamaq üçün `sales.write`, keçirmək üçün `sales.post`. Başlanğıc rollardan Admin, Accountant və Sales hər üçünə malikdir; Warehouse rolunda heç biri yoxdur.
- Qaimə yaratmaq üçün: müştəri ([partnyorlar](partners.md)), məhsul ([məhsullar](products.md)) və anbar ([anbarlar](stocktaking.md)).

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

Deaktiv düymənin üzərinə gələndə səbəbi görünür, məsələn "Əvvəlcə sətri seçin." və ya "Yalnız keçirilmiş sənəd çap edilə bilər." Sahəyə yazarkən klavişlər işləmir. Klaviaturada Ins yoxdursa, düymədən istifadə edin.

Alətlər panelinin altındakı sətir siyahını süzür. **Dövr** sənədin tarixinə görə məhdudlaşdırır: Hamısı, Bu ay, Keçən ay, Bu rüb, Bu il və ya Başlanğıc / Son. **Kontragent** bir müştərini seçir. **Vəziyyət** Keçirilib, Qaralama və ya Silinməyə işarələnib, **Anbar** bir anbar götürür, **Axtarış** isə nömrədə və müştəri və ya alıcı adında axtarır. **Təmizlə** hamısını ləğv edir.

**Yükləmək.** Alətlər panelindəki **CSV** və **XLSX** siyahını seçdiyiniz dövr, kontragent, axtarış mətni, vəziyyət və anbarla yükləyir. **Müştəri sifarişləri** siyahısında (dövr, axtarış mətni, kontragent və vəziyyət) və **Ödəniş qəbzləri** siyahısında (dövr) da bu düymələr var. Sifariş və satış sənədi fayllarının sonunda iki sütun var: **Comment** (şərh) və **Responsible id** (sənədi yaradan istifadəçinin daxili identifikatoru; köhnə sənədlərdə boş qalır). Siyahının oxuma icazəsi və `reporting.export` lazımdır (ilkin rollardan Admin və Accountant).

Saxlama və ya postlama gedərkən qaimə və sifariş sahələri kilidlənir. Qaimənin vərəqlərini dəyişmək olur.

## Qaimə yaratmaq

1. **+ Yarat** düyməsinə basın. Formanın başlığı "Yeni qaimə"-dir.
2. **Müştəri**, **Anbar**, **Tarix** və **Satış tarixi** seçin (hər iki tarix susmaya görə bu gündür). Adın bir hissəsini yazın və ya seçim düyməsini (yaxud F4) basıb seçim pəncərəsini açın: axtarın, ox düymələri ilə hərəkət edin, Enter və ya iki klik ilə seçin, Esc ilə bağlayın. Pəncərədəki **Yarat** (Ins) yeni qeyd əlavə edir. Sətirdəki **Məhsul** sahəsi də belə işləyir.
3. **Mallar** tabında hər sətir üçün **Məhsul** seçin, **Miqdar** (susmaya görə 1), **Qiymət** və lazım olsa **Endirim (%)** daxil edin. Onluq üçün vergül və ya nöqtə yazmaq olar. **Sətir əlavə et** (Ins) sətir əlavə edir, **Sətri sil** (Del) cari sətri silir. Sətirlər arasında ox düymələri ilə gəzin; F2 xananı redaktəyə açır, Esc sətrə qaytarır. Boş sətirlər nəzərə alınmır.
4. Lazım olsa: **Əlavə** tabı — **Ödəniş tarixi** və **ƏDV azadolma əsası**; cədvəlin altında **Şərh** (1000 simvoladək; PDF-də çap edilmir).
5. Məbləğ, ƏDV və yekun yazdıqca görünür; onları server hesablayır. Qaralamanı saxlamaq üçün **Yadda saxla** düyməsinə basın.
6. **Keçir** və ya **Keçir və bağla** basın və "Bəli" ilə təsdiqləyin (Enter təsdiqləmir, Esc ləğv edir). Saxlanmamış dəyişikliklər əvvəlcə saxlanılır. Keçirilmiş sənəd nömrə alır və daha dəyişdirilmir; düzəliş kredit qaiməsi ilə edilir.
7. Keçirilmiş qaimədə **Çap: Faktura** PDF-i yükləyir.

**Bağla** (Esc) siyahıya qaytarır. **Yadda saxla** Ctrl+S, **Keçir və bağla** isə Ctrl+Enter ilə də işləyir; keçirmə həmişə təsdiq soruşur. Saxlanmamış dəyişiklik varsa, "Dəyişikliklər saxlanmayıb. Çıxmaq istəyirsiniz?" soruşulur. Menyudan başqa bölmə və ya bənd açanda, yaxud **ErpCore** adına basanda heç nə soruşulmur: sənəd öz pəncərəsində qoyduğunuz kimi qalır. Həmin pəncərəni tabından bağlayanda eyni sual verilir.

Keçirilmiş qaimədə **Hərəkətlər** onun mühasibat yazılışlarını və anbar hərəkətlərini göstərir. **Əsasında yarat** ilə ödəniş qeyd edilir (aşağıda). Orada həmçinin [kredit qaiməsi](#qaytarmalar-kredit-qaimələri) yaradılır.

## Sifariş və qaimələrdə şərh

Sifariş və ya qaimədə 1000 simvoladək şərh ola bilər. Onu sifariş və ya qaimə formasında sətirlərin altındakı **Şərh** sahəsinə yazın. Kredit qaiməsində şərh yoxdur. Jurnallar onu **Şərh** sütununda göstərir.

**Şərhə şəxsi məlumat yazmayın.** Qaimə keçirildikdən sonra onun şərhini nə dəyişmək, nə də silmək olur: sənədi saxlamaq öhdəliyi silinmə tələbindən üstündür. Sifarişin şərhi isə ondan qaimə yaradılan kimi kilidlənir, qaimə hələ qaralama olsa belə.

## Müştəri sifarişləri

**Satış > Müştəri sifarişləri** bəndini açın.

1. **+ Yarat** basın. Müştəri və tarix seçin, sətirləri əlavə edin və **Yadda saxla** basın. **Anbar** məcburi deyil: mallar həmin anbarda rezerv edilir (aşağıda). **Şərh** də məcburi deyil; sifarişdən yaradılan qaimə onu götürür.
2. **Əsasında yarat** basıb **Satış qaiməsi** seçin. Sifarişin anbarı artıq seçilmiş olur; sifarişdə anbar yoxdursa, seçin. Tarixi seçin, sonra **Yarat** basın.
3. Qaralama qaimə açılır. Sifariş **Qaimə yazılıb** statusu alır və daha dəyişdirilmir.

Yadda saxlanmamış və ya silinməyə işarəli sifarişdən qaimə yaradılmır.

**Rezerv edilən mallar.** Açıq sifariş, həmçinin ondan yaradılmış qaralama qaimə, qaimə keçirilənə və ya sənəd silinməyə işarələnənə qədər mallarını rezerv edir. Xidmətlər rezerv edilmir. [Anbar hesabatı](reports.md) nəyin rezervdə, nəyin sərbəst olduğunu göstərir. Anbarı olmayan sifariş hesabatın **Anbarsız** sətrində sayılır. Rezerv başqa sənədin keçirilməsinə mane olmur: keçirilmə yalnız anbardakı qalığı yoxlayır.

**Qalıq xəbərdarlığı.** Yadda saxlanmış qaralama qaimədə anbardakı sərbəst qalıqdan (qalıq minus başqa sənədlərin rezervi) çox mal tələb olunursa, həmin mallar başlığın üstündə sadalanır. Bu yalnız xəbərdarlıqdır: sənədi yenə də yadda saxlaya və keçirə bilərsiniz. Yadda saxlanmamış dəyişiklik olduqda xəbərdarlıq gizlədilir; onu görmək üçün anbar qalıqlarına baxış icazəsi lazımdır.

## Ödəniş qeyd etmək

`payments.write` icazəsi lazımdır (Admin və Accountant rolları).

1. Keçirilmiş qaiməni açın.
2. **Əsasında yarat** basıb **Ödəniş qəbzi** seçin.
3. Pəncərədə qaimə üzrə yekun məbləğ, kredit qaimələri (yalnız varsa), ödənilən məbləğ və **Ödənilməli qalıq** göstərilir. Tarixi, üsulu (**Bank** və ya **Nağd**) və məbləği yoxlayın, sonra **Yadda saxla** (Enter) basın. "Ödəniş qeydə alındı." görünür. Ödəniş göndərilərkən ikinci Enter heç nə göndərmir.

**Satış > Ödəniş qəbzləri** ödənişlərin siyahısıdır.

## Anbarda kifayət qədər qalıq yoxdur

Anbardakından çox mal tələb edən postlama rədd edilir. Mesaj məhsulu adlandırır: "{code} {name}: anbarda kifayət qədər yoxdur. Mövcud: {available}, tələb olunan: {requested}." Miqdarlar şirkətin ədəd formatı ilə göstərilir. Miqdarı azaldın və ya malı anbara mədaxil edin, sonra yenidən keçirin.

## Qaytarmalar (kredit qaimələri)

**Satış > Qaytarmalar** kredit qaimələrinin siyahısıdır; birini açıb baxmaq və çap etmək olar. Ekranda yaratmaq PR #289 ilə əlavə olunub. `sales.credit` lazımdır; keçirmək üçün `sales.post` və `sales.credit` (Admin və Accountant rolları).

1. Keçirilmiş qaiməni açın. **Əsasında yarat** basıb **Kredit qaiməsi** seçin. Forma "{nömrə} üzrə yeni kredit qaiməsi" adlanır.
2. Növü seçin: **Malın qaytarılması** və ya **Qiymətin azaldılması**. Tarixi yoxlayın (susmaya görə bu gün).
3. Qaytarmada uyğun sətirlərə qaytarılan miqdarı yazın; xidmətlər siyahıda yoxdur, çünki xidmət qaytarılmır. Qiymət azalmasında yeni qiyməti yazın.
   Hər sətirdə **Qalan miqdar** (qaimədəki miqdardan keçirilmiş qaytarmalar çıxılmaqla) və **Cari qiymət** (son keçirilmiş qiymət azalmasının qiyməti, yoxdursa qaimədəki qiymət) də göstərilir. Kredit qaiməsi qaralamaları sayılmır. Qaytarılan miqdar **Qalan miqdar**-dan çox ola bilməz, yeni qiymət isə **Cari qiymət**-dən aşağı olmalıdır (PR #450).
4. **Yadda saxla** basın. Məbləğlər qaralama saxlananda hesablanır. Saxlanmış qaralama açılır.
5. **Keçir** və ya **Keçir və bağla** basın.

Kredit qaiməsinin qaralaması dəyişdirilmir; lazım olsa, yenisini yaradın. Qiymət artımı üçün debet qaiməsi lazım olardı; belə sənəd yoxdur.

## Sənəd strukturu

Saxlanmış sifarişdə, qaimədə və ya kredit qaiməsində **Sənəd strukturu** düyməsini basın. Pəncərədə zəncir görünür: sifariş, ondan yaradılmış qaimə, onun kredit qaimələri və ödənişləri, məbləğləri ilə. Açdığınız sənəd "(bu sənəd)" ilə işarələnir. Keçirilmiş qaimə üçün **Qaimə üzrə cəmi**, **Kredit qaimələri**, **Ödənilib** və **Ödənilməli qalıq** da göstərilir. Qaralama kredit qaiməsi "hesablanmır" kimi qeyd olunur. Ödənişlərə girişiniz yoxdursa, sənədlər yenə görünür, amma ödənişlər və dörd yekun məbləğ gizlədilir və səbəbi yazılır. Bu funksiyadan əvvəl sifarişdən yaradılmış qaimədə sifariş saxlanmayıb: pəncərə həmin qaimədən və ya onun kredit qaiməsindən açılanda sifariş görünmür. Sifarişdən açılanda isə qaimə görünür.

## Qaralamaya PDF kimi baxış

Keçirilməmiş qaimə və ya kredit qaiməsində **Önizləmə (PDF)** basın (PR #289). Düymə yalnız sənəd saxlanıb və dəyişdirilməyibsə işləyir; əks halda "Əvvəlcə yadda saxlayın." yazılır. PDF-də qaralama su nişanı var və o, heç yerdə saxlanmır.

## Tez-tez rast gəlinən xətalar

| Mesaj | Məna | Həll |
|---|---|---|
| "Doldurun: …" | Tələb olunan dəyər yoxdur; mesaj onu (sətir nömrəsi ilə) adlandırır | Doldurun |
| "Sənəd saxlanmadı: …" | Server saxlamadan imtina etdi, məsələn qaralamanı başqası dəyişib (`sales.stale_version`) | Səbəbi oxuyun; dəyişibsə, qaralamanı yenidən açın |
| "Sənəd keçirilmədi: …" | Məsələn, anbarda kifayət qədər qalıq yoxdur, ƏDV azadolma əsası çatışmır və ya tarix son keçirilmiş sənədinkindən əvvəldir | Səbəbdə adı çəkilən dəyəri düzəldin |
| "Satış sənədlərinə girişiniz yoxdur." | Rolunuzda icazə yoxdur | Admin-ə müraciət edin |

## Əlaqəli səhifələr

- [navigation.md](navigation.md), [partners.md](partners.md), [products.md](products.md), [reports.md](reports.md)
