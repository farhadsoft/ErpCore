# Tənzimləmələr: şirkət, hüquqi rekvizitlər, formatlar, vergi, anbar, məhsullar və sessiyalar

## Təyinatı

Şirkət məlumatlarını və loqonu dəyişmək, rəqəm və tarixlərin görünüşünü seçmək, təklif olunan ƏDV dərəcələrini seçmək və mənfi qalığa icazə vermək və ya qadağan etmək (PR #285).

## Tələblər

| Tab | Baxmaq üçün | Yadda saxlamaq üçün | Saxlaya bilən başlanğıc rollar |
|---|---|---|---|
| **Şirkət** | `identity.company.manage` və ya `identity.formats.manage` (Tənzimləmələri açmaq üçün) | `identity.company.manage` | Administrator |
| **Hüquqi rekvizitlər** | `identity.company.manage` və ya `identity.formats.manage` (Tənzimləmələri açmaq üçün) | `identity.company.manage` | Administrator |
| **Formatlar** | `identity.company.manage` və ya `identity.formats.manage` (Tənzimləmələri açmaq üçün) | `identity.formats.manage` | Administrator |
| **Vergi** | `catalog.read`; Tənzimləmələri açmaq üçün əlavə olaraq `identity.company.manage` və ya `identity.formats.manage` | `catalog.vat.manage` | Administrator |
| **Vergi**, ƏDV qeydiyyatı | Tənzimləmələri aça bilən hər üzv statusu görür | `identity.company.manage` | Administrator |
| **Anbar tənzimləmələri** | `inventory.settings.manage` | `inventory.settings.manage` | Administrator (Mühasib rolunda icazə var, amma bu səhifəni açan menyu bəndi yoxdur) |
| **Məhsullar** | `catalog.read`; Tənzimləmələri açmaq üçün əlavə olaraq `identity.company.manage` və ya `identity.formats.manage` | `catalog.settings.manage` | Administrator |
| **Sessiyalar** | `identity.company.manage` | `identity.company.manage` | Administrator |

## Addımlar

1. Bölmələr zolağında **Tənzimləmələr**-i açın. Alt menyuda **Şirkət** və ya **Formatlar** seçin (hər bənd yalnız müvafiq idarəetmə icazəsi olanda görünür). Səhifədə səkkizə qədər tab var: **Şirkət**, **Hüquqi rekvizitlər**, **Formatlar**, **Vergi**, **Anbar tənzimləmələri**, **Qiymətlər** (bax [set-prices.md](set-prices.md)), **Məhsullar** və **Sessiyalar**. Hüquqi rekvizitlər, Vergi, Anbar tənzimləmələri, Qiymətlər, Məhsullar və Sessiyaların ayrıca menyu bəndi yoxdur; Sessiyalar tabı yalnız `identity.company.manage` icazəsi olan üzvə görünür.
2. Bir tabın sahələrini dəyişin. "Yadda saxlanmamış dəyişikliklər var." görünür.
3. Tabın yuxarısında **Yadda saxla** (və ya Ctrl+S) basın. **Dəyişiklikləri ləğv et** saxlanmış dəyərləri qaytarır. Hər tab ayrıca yadda saxlanır. Yadda saxlanmamış dəyişikliklə parametrlər tabını dəyişsəniz və ya pəncərəni bağlasanız, əvvəlcə soruşulur; başqa ekrana keçəndə pəncərə qoyduğunuz kimi qalır.

### Şirkət

Sahələr iki qrupdadır: **Şirkət** (**Ad**, məcburidir, **VÖEN** və **Əsas valyuta**) və **Əlaqə və ünvan** (**Telefon**, **E-poçt**, **Ünvan**, **Ünvan, ikinci sətir**, **Şəhər**, **Poçt indeksi**). Bunlar sənədlərdə çap olunan satıcı məlumatlarıdır. Ünvan sahələrindən biri doldurulubsa, ünvan və şəhər məcburidir. Loqo (PNG və ya JPEG, ən çox 512 KB) fayl seçilən kimi saxlanır, **Yadda saxla** lazım deyil. **Saat qurşağı** da seçilən kimi saxlanır; yeni sənədlər, nömrələr və hesabatlar üçün bugünkü tarixi o təyin edir və ekranlar vaxtı göstərilən tarixləri (anbar hərəkətləri, audit jurnalı) həmin qurşaqla yazır. Siyahıda Asia/Baku, Europe/Kyiv, Europe/Warsaw, Europe/Berlin və UTC var. **Əsas valyuta** yalnız oxunur: şirkət yaradılanda təyin edilir, hesabatlar və mühasibat uçotu bu valyutada aparılır. Ölkə sahəsi yoxdur.

**Ödəniş müddəti, gün** (dəyişmək üçün `identity.company.manage` lazımdır) **Ödəniş tarixi** boş qalan yeni qaimənin ödəniş tarixini təyin edir: qaimənin tarixi üstəgəl bu qədər gün, 0-dan (qaimənin öz günü) 365-ə qədər. Boş xana 14 gün deməkdir. Onun ayrıca **Ödəniş müddətini yadda saxla** düyməsi var; yadda saxlanandan sonra yanında **Yadda saxlanıldı.** yazılır. Ödəniş tarixi qaimədə çap olunur və onu hər sənəddə dəyişmək olar (**Əlavə** tabı). Yadda saxlanmış qaralamaların və təsdiqlənmiş qaimələrin tarixi dəyişmir, kredit qaiməsinə təsir etmir.

**Dövr bu tarixədək bağlıdır** (dəyişmək üçün `identity.company.manage` lazımdır) sonuncu bağlı gündür. Onun ayrıca **Bağlanma tarixini yadda saxla** düyməsi var (yadda saxlanandan sonra **Yadda saxlanıldı.** yazılır) və yalnız bu gündən əvvəlki gün qəbul olunur; **Bütün günləri yenidən aç** bağlanma tarixini silir, boş tarix xanası isə heç vaxt yadda saxlanmır. Yadda saxlanmış tarixdən əvvəlki tarix günləri yenidən açır, ona görə ekran əvvəlcə soruşur. Nəsə açıq qalıbsa, daha sonrakı tarixi yadda saxlayanda da əvvəlcə soruşur: sualda sayları və linkləri ilə həmin ayın fərqli yoxlamaları, qaralama satış və anbar sənədləri, başa çatmamış inventarizasiyalar və jurnala yazılmayan əməliyyatlar sadalanır, nəyisə yoxlamaq alınmayanda isə bu da yazılır. Fokus **Xeyr** düyməsindədir; **Bəli** yenə də bağlayır. Bundan sonra o günə və ondan əvvəlki günlərə sənəd tarixi qoymaq olmur: malların mədaxili, anbar sənədlərinin və inventarizasiyanın təsdiqlənməsi, malların ilkin qalığı, qaimə və kredit qaiməsi (qaralamanın təsdiqlənməsi də), ödəniş, pul qaytarılması, müştəri sifarişi üzrə pul, xərc, pul köçürməsi, sahibkarın pulu, təchizatçıya ödəniş, başlanğıc pul və borclar, bunların geri alınması və mühasibat storno yazılışı rədd edilir. Tarixsiz kredit qaiməsi qaimənin tarixini götürür, ona görə o tarix bağlıdırsa, daha sonrakı tarix verin; kredit qaiməsinin qaralaması dəyişdirilmir, yenisini yaradıb köhnəsini silinməyə işarələyin. Buraxılış tarixi sonradırsa, bağlı dövrə düşən satış tarixi qəbul olunur. Mühasibat yazılışı uğursuz olub və həll edilməyibsə, ekran xəbərdarlıq edir (`ledger.read` icazəsi olanlara): təkrar cəhd köhnə tarixi saxlayır.

### Hüquqi rekvizitlər

**Hüquqi şəxs** qrupunda **Hüquqi forma** (ən çox 50 simvol) və **İkinci vergi nömrəsi** (ən çox 20), **Bank** qrupunda **IBAN** və **Şirkət e-qaimə tərtib edir** seçimi (yeni şirkətdə işarəlidir) var. IBAN saxlanarkən yoxlanılır; boşluqlar silinir, hərflər böyük olur. IBAN rədd edildikdə mesaj yazdığınızı göstərir: "Yadda saxlanmadı: IBAN düzgün deyil: … Onu bankın sənədi ilə hərf-hərf tutuşdurun." Bu dəyərlər hələ heç bir sənəddə çap olunmur.

### Formatlar

Hər istifadəçinin dilinə uyğun formatı və ya şirkət üçün vahid formatı seçin. Vahid formatda hazır nümunədən başlayıb ayırıcıları, pulun onluq rəqəmlərini, valyuta işarəsini və yerini, mənfi ədədləri, tarix sırasını və saatı təyin etmək olar. Canlı **Nümunə** nəticəni göstərir: "Seçim dəyişən kimi yenilənir; yadda saxlanandan sonra tətbiq olunur." Onluq rəqəmlər sabitdirsə, ekran yuvarlaqlaşdırma barədə xəbərdarlıq edir. Saxladıqdan sonra ekranlar formatı səhifəni yeniləmədən istifadə edir.

### Vergi

#### ƏDV qeydiyyatı

Yuxarıdakı kart şirkətin bu gün **ƏDV ödəyicisi** olub-olmadığını, hansı tarixdən olduğunu və bunun **Sənədlərdə** nə demək olduğunu göstərir. Heç nə qeyd edilməyibsə, şirkət ƏDV ödəyicisi sayılır. **Statusu dəyiş** yeni qeyd yazır: **ƏDV ödəyicisidir** və ya **ƏDV ödəyicisi deyil**, bir də **Hansı tarixdən**, yaxud **Əvvəldən (şirkətin ilk günündən)**. Yadda saxlamazdan əvvəl dialoq dəyişikliyin nə demək olduğunu deyir. Təsdiqlənmiş sənədlər dəyişmir; həmin gün və sonrakı tarixli qaralama qaimə təsdiqdən əvvəl yenidən yadda saxlanmalıdır.

Qeydlər dəyişdirilmir və silinmir. Onları şirkəti idarə edən **Tarixçə** bölməsində görür. Səhv qeydi düzəltmək üçün eyni tarixlə yeni qeyd yazın: sonuncu qüvvədə olur, əvvəlkində **Əvəz edilib** görünür. Səhv *tarix* üçün iki qeyd lazımdır: əvvəlcə səhv tarixə köhnə status, sonra düzgün tarixə düzgün qeyd.

Status dəyişəndə məhsulun ƏDV dərəcəsi dəyişmir. Qeyd edilmiş statusa görə şirkət bu gün ƏDV ödəyicisidirsə və ya gələcək tarixdən olacaqsa, kart **«ƏDV-yə cəlb olunmur» dərəcəsində qalan məhsulları** göstərir: işarələyin, **Yeni dərəcə** seçin və **Seçilənləri dəyiş** basın. Bunun üçün `catalog.write` və `catalog.vat.manage` lazımdır. Bu arada başqa istifadəçinin dəyişdiyi məhsul olduğu kimi qalır və ekran bunu deyir. Şirkət ƏDV ödəyicisi olmadıqda, «ƏDV-yə cəlb olunmur» dərəcəsi olan ölkədə (Azərbaycan, Polşa) əsas dərəcə odur və dəyişdirilmir; ödəyici olduqdan sonra əsas dərəcəni yenidən seçin.

#### ƏDV dərəcələri

Qanuni ƏDV dərəcələrinin cədvəli (**Təklif olunur**, **Dərəcə**, **Ad**, **Kateqoriya**, **Əsas**). Şirkətin təklif etdiyi dərəcələri işarələyin və birini **Əsas** seçin. Əsas dərəcə həmişə təklif olunur. Dəyişən hər dərəcə ayrıca sorğu ilə saxlanır.

### Anbar tənzimləmələri

**Qalıqlara nəzarət** başlığı altında bir seçim var: **Anbar qalığının mənfiyə düşməsinə icazə ver**. Altındakı izah: "Söndürülübsə, qalığı sıfırdan aşağı salacaq sənəd təsdiqlənmir."

**Seriyalar** altında **Məhsullarda seriya uçotu** seçimi var: bax [seriya üzrə uçot](series.md).

**Yerdəyişmələr** başlığı altında **Qəbulu təsdiqləmək tələb olunsun** seçimi var. Yandırılıbsa, göndərilən mal qarşı anbar qəbul edənədək yolda olur və satılmır ([iki addımlı yerdəyişmə](stock-documents.md#yerdəyişmə-iki-addımla-göndərmə-və-qəbul)). Yolda yerdəyişmə varsa, seçimin altında onların sayı yazılır.

### Məhsullar

**Artikul** başlığı altında bir seçim var: **Artikul təkrarlanmasın**. İlkin olaraq söndürülüdür. Söndürülü olanda təkrar artikul haqqında yalnız xəbərdarlıq edilir. Yandırılanda eyni artikul ikinci məhsula yazılmır: nə kartda, nə fayldan, nə də API ilə. Böyük-kiçik hərf, kənardakı boşluqlar və Azərbaycan hərflərinin fərqi (ə və e, ş və s) nəzərə alınmır; silinməyə işarələnmiş məhsullar da sayılır.

Hər hansı artikul birdən çox məhsulda olarkən ayar yandırılmır. Ekran belə artikulların sayını yazır, onları məhsullara keçidlərlə göstərir və ayar söndürülü qalır. Ən çox 100 artikul və hər birinin 10 məhsulu göstərilir, sonra göstərilməyənlərin sayı yazılır. Ətraflı: [products.md](products.md#təkrarlanan-artikul).

### Sessiyalar

Bir sahə var: **Sessiyanın müddəti (saat)**. Daxil olma, istifadəçi nə qədər aktiv olsa da, bu qədər saatdan sonra başa çatır və istifadəçi yenidən daxil olur. Altındakı izah serverin qəbul etdiyi ən kiçik və ən böyük ədədi göstərir (hazırda 1 – 720). Bu hüdudlardan kənar ədəd və ya tam ədəd olmayan mətn rədd edilir, yazdığınız qalır: "Yadda saxlanmadı: «…» qəbul olunmur. 1 ilə 720 arasında tam saat yazın." Dəyişiklik bu şirkətə daxil olmuş hər kəsə dərhal tətbiq olunur.

### İşçilər

**Tənzimləmələr > İşçilər** ayrıca ekrandır: şirkətdə işləyən şəxslər. **+ İşçi əlavə et** (Ins) **Ad**, **Mağaza və ya anbar** (və ya bütün mağazalar), **Proqrama girişi (istəyə görə)** (şəxsin öz hesabı; ortaq telefonun hesabı deyil) və **Aktiv** soruşur. Şəxs haqqında yalnız ad saxlanılır. İşçi silinmir: əvəzinə **Aktiv** işarəsini götürün. Təsdiqlənmiş satış qaiməsi, kredit qaiməsi və anbar sənədi onu edən işçini saxlayır. Bu sənədlərin təsdiqləndiyi ekranlarda `identity.employees.read` icazəsi olan istifadəçiyə **İşçi** xanası göstərilir: əvvəlcə bu cihazda sonuncu seçilmiş ad, yoxdursa onun öz adı durur, təsdiqləməzdən əvvəl dəyişmək olar. Saxlanmış mədaxil və ya yerdəyişmə qaralaması isə öz adı ilə açılır ([anbar sənədləri](stock-documents.md#mədaxili-və-ya-yerdəyişməni-saxlayıb-sonra-təsdiqləmək)). Telefonda ad təsdiqləmə düyməsinin yanından seçilir. İstifadəçinin hələ işçi qeydi yoxdursa, ekran adını bir dəfə soruşur (**Sonra** da seçmək olar). Ad göndərilməyəndə server daxil olmuş şəxsin öz işçi qeydini yazır (ilk istifadədə yaradılır). API-də işçi `employeeId` ilə göstərilir (bax: [API əlavəsi](api-appendix.md)).

## Gözlənilən nəticə

Sahə dəyişməyincə **Yadda saxla** və **Dəyişiklikləri ləğv et** aktiv olmur. Dəyərlər səhifə yeniləndikdən sonra da qalır. Yeni format məbləğ və tarixlərin görünüşünü dəyişir.

## Xətalar

| Mesaj | Səbəb və həll |
|---|---|
| "Bu tənzimləmələri dəyişməyə icazəniz yoxdur. Administratora müraciət edin." | Rolunuz bu tabı saxlaya bilmir. Forma bağlanır və saxlanmış dəyərlər yenidən göstərilir. |
| "Bu tənzimləmələrə baxmağa icazəniz yoxdur. Administratora müraciət edin." | Rolunuz bu tabı aça bilmir. |

## Əlaqəli səhifələr

- [navigation.md](navigation.md)
- [not-yet-on-screen.md](not-yet-on-screen.md): üzvlər və rollar
