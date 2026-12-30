# Studio: xüsusi sahələr və versiyalar

## Məqsəd

Metadata təriflərini dəyişmək: sahəni yenidən adlandırmaq və ya gizlətmək, yeni xüsusi sahə əlavə etmək və xüsusi sahəni arxivləşdirmək — hər dəyişiklik əvvəlcə **preview** olunur, sonra tətbiq edilir və versiya tarixçəsindən geri qaytarıla bilir. Şəkillər demo şirkəti "Nümunə Ticarət MMC" üzərində, Administrator sessiyası ilə çəkilib; nümunə sahə **"Endirim %"** (`x_endirim`).

**Dil qeydi:** Studio seçilmiş interfeys dilinə uyğun dəyişir; bu səhifə Azərbaycan dilindəki yazıları verir.

## İlkin şərtlər

- İcazə: Studio-nu açmaq və işlətmək (o cümlədən overlay və versiya tarixçəsini oxumaq) `metadata.definitions.manage` tələb edir (`StudioPage.tsx:167-186` `/overlay` və `/versions` endpoint-lərini çağırır, hər ikisi `EntityDefinitionEndpoints.cs:52-74`-də bu icazə ilə qorunur; yalnız Administratorda var, Mühasib, Satış, Anbar rollarında yoxdur). `metadata.definitions.read` yalnız qeyd ekranlarının (Tərəfdaşlar, Məhsullar) effektiv varlıq tərifini və JSON sxemini oxuması üçündür, Studio-nu açmağa kifayət etmir.
- Studio səhifəsinin yuxarısındakı **Obyekt** siyahısı ilə hansı varlıq üzərində işlədiyinizi seçin: Müştəri, Təchizatçı, Məhsul.
- AI modulunun metadata dəyişiklikləri də eyni qaydadan keçir: sxemaya uyğun olmayan patch tətbiq edilmir. PR #214-dən bəri assistent yalnız patch **təklif edir** — heç nə yazmır; tətbiq etmək sizin əməliyyatınızdır və Studio-da oxuduğunuz versiya ilə aparılır. Sahələr cədvəlinin yanındakı **AI-dan soruş** panelində dəyişikliyi öz sözlərinizlə istəyirsiniz (PR #326). Yuxarı paneldəki **AI köməkçi** düyməsi Studio-nu bu paneldə açır. Operator model provayderini konfiqurasiya edənə qədər panel söndürülüdür və bunu yazır ([bələdçi](../../ai-configurator.md)); əl ilə redaktəyə təsir etmir. Panel işlək olanda: cavab yalnız önbaxışda göstərilir (izah, xəbərdarlıqlar və tətbiq edilmədiyi barədə qeydlə), **Dəyişikliyi tətbiq et** basmayınca heç nə dəyişmir. Mətn qutusuna müştəri məlumatı yapışdırmayın: mətniniz AI provayderinə göndərilir.

## Addımlar

1. **Tənzimləmələr > Studio** bəndini açın. Başlıq "Studio — Müştəri" və versiya göstəricisi "versiya 0" (baza tərifi, hələ dəyişiklik yoxdur). Cədvəl sütunları: **Sıra**, **Etiket** (ekrandakı ad, sətrin özündə dəyişdirilir: önbaxış üçün Enter basın), **Kod** (sahənin kod adı), **Tip**, **Məcburi**, **Gizlət**, **Arxiv**, **Şəxsi** (şəxsi məlumat), **Qeyd** ("Sistem" və ya "Dəyişib"):

   ![](../img/studio/01-fields.png)

2. **"Yeni sahə" blokunu doldurun.** "Sahənin adı" sahəsinə `endirim` yazın — ad avtomatik `x_` prefiksi ilə `x_endirim` olur ("Kodu: x_endirim"). "Etiket" sahəsinə `Endirim %` yazın; "Tip" seçimində "Rəqəm" seçin (ondalıq üçün "Onluq rəqəmlərin sayı" sahəsi görünür, standart 2). "Məcburi" və "Şəxsi məlumat (GDPR)" seçimləri istəyə bağlıdır:

   ![](../img/studio/02-add-field.png)

   **Seçim sahələri.** "Tip" seçimində "Sadə seçim" seçin. "Seçimlər" bölməsində hər seçimə dəyər (qeyddə saxlanan) və ad (ekranda görünən; boş qalsa, dəyər göstərilir) yazın. Ən azı bir seçim olmalıdır və hər dəyər yalnız bir dəfə yazılır. Yeni sətir üçün "Seçim əlavə et" basın. Sahə əlavə edildikdən sonra dəyər dəyişmir.

   **Seçimləri sonradan dəyişmək.** Sahələr cədvəlində sahənin yanındakı "Seçimləri dəyiş" düyməsini basın. Adları dəyişə, yeni seçim əlavə edə və heç bir qeyddə saxlanmayan seçimi silə bilərsiniz. Saxlanmış dəyərlər yalnız oxunur. Seçimlərə önbaxış edin, sonra "Dəyişikliyi tətbiq et" basın. Qeyddə istifadə olunan seçimi silmək, habelə həmin seçimin olmadığı versiyaya geri qayıtmaq rədd edilir.

   **Keçid sahələri.** Başqa qeydə işarə edən sahə üçün "Tip" seçimində "İstinad" seçin və "İstinad etdiyi obyekt" siyahısından obyekti göstərin. Altdakı sətir həmin obyektin qeydlərinin hansı sahə ilə göstəriləcəyini yazır.

3. **"Dəyişikliyə önbaxış" düyməsini basın.** Server patch-i yoxlayır və nəticəni göstərir: "Dəyişikliklərin önbaxışı (1)" kartında nəyin dəyişdiyi, əvvəl və sonra, göstərilir. Bir dəfəyə bir dəyişikliyə baxılır. Bu addım hələ heç nəyi dəyişmir:

   ![](../img/studio/03-preview.png)

4. **Cədvəlin üstündəki zolaqda "Dəyişikliyi tətbiq et" düyməsini** (və ya Ctrl+S) basın. Versiya "versiya 1" olur. İndi **Satış > Müştərilər**də yeni müştəri formasında `Endirim %` sahəsi "Əlavə sahələr" altında görünür. Tətbiq artıq açıqdırsa, sahəni görmək üçün səhifəni yeniləyin:

   ![](../img/studio/04-applied-in-form.png)

   "Ləğv et" düyməsi önbaxışı tətbiq etmədən ləğv edir.

5. **Versiya tarixçəsi.** Studio-ya qayıdın: "Tarixçə" cədvəlində hər versiyanın nömrəsi, nəyə əsaslandığı ("Əsas versiya"), yaradılma vaxtı və aktiv olub-olmadığı ("Aktiv") görünür:

   ![](../img/studio/05-versions.png)

6. **Geri qaytarmaq.** Tarixçədə baza tərifi sətrində ("əsas tərif", versiya 0) **"Bu versiyaya qayıt"** düyməsini basın — aktiv versiya yenidən 0 olur, xüsusi sahə formadan çıxır:

   ![](../img/studio/06-rolled-back.png)

   Geri qaytarmaq məlumatı silmir: arxivlənmiş/geri qaytarılmış sahələrin saxlanmış dəyərləri qeyddə qalır.

**Yadda saxlanmamış dəyişiklik.** Baxılmış, amma tətbiq edilməmiş dəyişiklik və ya yarımçıq giriş varsa, başqa ekrana keçəndə o, öz pəncərəsində qalır. Başqa obyekt seçsəniz və ya pəncərəni bağlasanız, "Dəyişikliklər yadda saxlanılmayıb. Çıxmaq istəyirsiniz?" soruşulur (obyekt siyahısında PR #298-dən bəri).

Yoxlamaq üçün: **Tənzimləmələr > Studio** açın, yeni sahə əlavə etmə blokunda sahə adı yazın, sonra **Obyekt** siyahısında başqa bəndi seçin. **Qal** yazdığınızı saxlayır; **Çıx** onu atır.

## Gözlənilən nəticə

- Xüsusi sahə `x_endirim` müştəri formasında və siyahısında görünür, dəyərlər saxlanılır.
- Hər tətbiq yeni versiya yaradır. Əvvəlki versiyaya qayıtmaq olar. Qeydlərdə həmin versiyada olmayan seçim varsa, proqram rədd edir.
- Tərifi əvvəlcə başqası dəyişibsə, sizin dəyişikliyiniz tətbiq olunmur və önbaxış silinir. Xəta göstərilir: **Yenidən yüklə** basın, sonra dəyişikliyi yenidən edin.

## Tez-tez rast gəlinən xətalar

| Kod | Ekrandakı mesaj | Səbəb və həll |
|---|---|---|
| `metadata.duplicate_field` (400) | "x_endirim sahə adı artıq “Endirim %” sahəsinindir. Yeni sahəyə başqa ad verin." | Eyni adlı xüsusi sahə artıq var. Sahə arxivdədirsə, mesaj bunu deyir: yenidən istifadə etmək üçün onun "Arxiv" işarəsini götürün. |
| `metadata.field_name_reused` (400) | "x_endirim adı əvvəllər “Rəqəm” növlü sahənin olub və qeydlərdə onun dəyərləri qala bilər, ona görə indi “Mətn” növlü sahə ola bilməz. …" | Əvvəlki versiyada bu ad başqa növlə olub. Başqa ad və ya əvvəlki növü seçin. |
| `metadata.personal_downgrade_refused` (400) | "x_endirim sahəsində əvvəllər şəxsi məlumat olub, ona görə o, şəxsi qalmalıdır. …" | "Şəxsi məlumat (GDPR)" işarəsini qoyun və ya başqa ad seçin. Mesajda cədvəldə artıq olan sahənin adı varsa, əvvəlcə onun "Şəxsi" işarəsini qoyun, sonra dəyişikliyi yenidən edin. Versiyaya qayıdanda iki sahə bu işarəni itiribsə, birini işarələmək o birinə görə rədd edilir: tarixçədə hər ikisinin işarəli olduğu versiyada "Bu versiyaya qayıt" düyməsini basın. |
| `metadata.remove_refused` (400) | "A custom field cannot be removed; archive it instead: '<path>'." | Xüsusi sahə silinə bilməz — "Arxiv" seçimini işarələyin. |
| `metadata.option_in_use` (400) | "Qeydlərdə x_colour sahəsinin “red” seçimi istifadə olunur, ona görə silinə bilməz. Əvvəlcə həmin qeydləri dəyişin və ya seçimi saxlayın: seçimlərin altında “Ləğv et” düyməsini basıb onları yenidən açın." | Qeydlərdən biri hələ bu dəyəri saxlayır. Qeydi dəyişin və ya seçimi saxlayın. Bu mesaj həmin seçimin olmadığı versiyaya qayıdanda və ya köhnə seçim sahəsini onsuz yenidən əlavə edəndə də çıxır. |
| `metadata.overlay_stale` (409) | Səhifədə: "Bu obyekti başqası dəyişib; yenidən yükləyin" + "Yenidən yüklə" düyməsi (server mesajı: "The definition changed since it was loaded; reload and apply the change again.") | Tərifi başqası dəyişib; "Yenidən yüklə" ilə təzələyib dəyişikliyi yenidən edin. |
| — | Menyuda Studio bəndi yoxdur | `metadata.definitions.manage` icazəsi yoxdur. |
| (forma) | "Sahəyə ad verin: latın hərfləri və rəqəmlər, məsələn \"discount\"." | Sahə adı boşdur. |
| (forma) | "Sahənin adı çox uzundur: “x_” ilə birlikdə 51 simvol, ən çoxu 50 ola bilər. Adı qısaldın." | Ad `x_` ilə birlikdə 50 simvoldan uzundur. |
| (forma) | "Dəqiqlik onluq rəqəmlərin sayıdır: 0-dan 18-ə qədər." | Ondalıq yer sayı 0–18 arası tam ədəd deyil. |

**Şəxsi məlumat qaydası:** "Şəxsi" işarələnmiş sahə geri alına bilməz — üzərindəki izah deyir: "Şəxsi məlumat işarəsi geri götürülmür: sahədə belə məlumat olubsa, audit jurnalı onu gizlətməyə davam edir (GDPR)."

**İcazə nümunəsi: Satış rolu.** `sales@demo.example.com` (Satış rolu, demo şirkəti) üçün menyuda Studio bəndi yoxdur, ona görə ekranı açmaq olmur.

![](../img/permissions/01-sales-studio.png)

## Əlaqəli səhifələr

- [partners.md](partners.md), [products.md](products.md) — dəyişdirilən formalar
- [navigation.md](navigation.md) — bölmələr və alt menyular
- [not-yet-on-screen.md](not-yet-on-screen.md) — hələ ekranda olmayanlar
