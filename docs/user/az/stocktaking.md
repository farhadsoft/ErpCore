# Anbarlar və inventarizasiya

## Məqsəd

Anbarların siyahısını aparmaq, məhsulu mədaxil, məxaric və yerdəyişmə etmək və faktiki inventarizasiyanı qeyd etmək ki, qalıq rəfdəki məhsula uyğun olsun.

## İlkin şərtlər

- Baxmaq üçün `inventory.read`; saxlamaq və təsdiqləmək üçün `inventory.write` (Administrator və Anbar rolları).
- Ən azı bir mal növlü məhsul ([məhsullar](products.md)).

## Anbar əlavə etmək və ya dəyişmək

1. **Anbar > Anbarlar** bəndini açın.
2. **Yarat** basın və ya sətri açın. `inventory.write` icazəsi olmadıqda **Yarat** yoxdur.
3. **Kod** və **Ad** daxil edin. Anbarı istifadədən çıxarmaq üçün **Aktiv** xanasının işarəsini götürün. Başqa anbarın kodu qəbul edilmir: "{code} kodu artıq “{name}” anbarındadır. Başqa kod yazın." Həmin anbar istifadədən çıxarılıbsa, adından sonra "(aktiv deyil)" yazılır.
4. **Yadda saxla** basın.

## Mədaxil, məxaric və yerdəyişmə

[Anbar sənədləri](stock-documents.md) səhifəsinə baxın: üç forma, **Təsdiqlə**-dən sonra nə baş verir və təsdiqləmə alınmayanda nə etməli.

## Sayım vərəqini çap etmək

Sayım vərəqi rəfləri kağız üzərində saymaq üçün siyahıdır (`CountSheetDialog.tsx`, `CountPrint.tsx`, `useCountGoods.ts`, `countSheet.test.tsx`). Onu çap etmək heç nə yadda saxlamır və inventarizasiya başlatmır.

1. **Anbar > İnventarizasiya** açın və **Sayım vərəqi** basın. Düymə yalnız malları görə bilən üzvə görünür.
2. **Anbar** seçin. Siyahı bir anbara görə süzülübsə, o artıq seçilidir.
3. **Çap** basın. Siyahının hamısı oxunandan sonra çap başlayır.

**Vərəqdə nə var**

- **Sayım vərəqi**, anbar, bu günün tarixi və şirkət, həmçinin **Sayımın tarixi və saatı** üçün xətt.
- Həmin anbarda qalığı olan bütün mallar, söndürülmüş mal da, adlarına görə Azərbaycan əlifbası sırası ilə. Hər birinin kodu, vahidi və boş **Faktiki miqdar** xanası var.
- Seriya üzrə uçotda olan malın qalığı olan hər seriyası ayrıca sətirdir. Bir neçə anbarla məhdud üzvdə bu sətirlər yalnız öz anbarları üçün ayrılır.
- Sətirlərin sayı, imza üçün **Saydı** və **Yoxladı**, çap vaxtı.

Vərəqdə uçot üzrə miqdar və maya dəyəri yoxdur. Uçotda qalığı olmayan mal vərəqdə olmur: rəfdə belə mal tapsanız, qeyd edin və inventarizasiyaya onun sətrini əlavə edin.

Qalığı olmayan anbar üçün pəncərə "«…» anbarında qalığı olan mal yoxdur, ona görə çap ediləcək bir şey yoxdur. Başqa anbar seçin." yazır və **Çap** sönük olur.

**İnterfeysdə necə yoxlamalı**

1. **Anbar > İnventarizasiya** açın, **Sayım vərəqi** basın, qalığı olan anbar seçib **Çap** basın. Gözlənilən: boş xanaları olan, miqdarsız A4 siyahı.
2. Qalığı olmayan anbar seçin. Gözlənilən: yuxarıdakı mətn, **Çap** sönükdür.
3. Pəncərəni bağlayın. Gözlənilən: siyahıda yeni inventarizasiya yoxdur.

Saydıqdan sonra rəqəmləri aşağıdakı kimi daxil edin.

## Qalığı saymaq

**Hələ hazır deyil:** mağazanı bağlı olanda və ya içində heç bir mal hərəkət etməyəndə sayın. Satış gedərkən yazılan sayım əslində olmayan fərqləri uçota yaza bilər. Proqram hələlik bu barədə xəbərdarlıq etmir.

1. **Anbar > İnventarizasiya** bəndini açın.
2. **Yarat** basıb anbarı seçin. Sonra dəyişdirilmir.
3. Hər məhsul üçün sətir əlavə edin (altında kodu, xananın yanında vahidi görünür) və **Faktiki miqdar** daxil edin (sıfır və ya çox, ən çox 4 onluq rəqəm). Mənfi ədəd həm ekranda, həm API-də rədd edilir. Miqdar xanasında **Enter** və ya **↓** növbəti sətrin miqdarına, **↑** isə əvvəlkinə keçir. Məhsul və ya anbarı yazmaq da olar: siz yazarkən **Enter** siyahıda seçilmiş sətri götürür, xanadan çıxsanız isə yalnız tam ad və ya kod götürülür ([anbar sənədləri](stock-documents.md)).

   **Uzun siyahıda məhsulu tapmaq.** Siyahıda iki və ya daha çox mal olanda üstündə axtarış xanası görünür. Adın və ya kodun bir hissəsini yazın, Azərbaycan hərfləri ilə və ya onlarsız: yalnız uyğun sətirlər qalır və neçə maldan neçəsinin göstərildiyi yazılır. Qalan sətirlər yalnız gizlənir: yazdığınız rəqəmlər qalır və saxlanılır. Malı seçilməmiş sətir həmişə görünür. **Escape** xananı təmizləyir, sətirdəki səhvə görə **Yadda saxla** alınmadıqda da xana təmizlənir. Siyahıda olmayan mal üçün **+ Sətir əlavə et** basın; telefonda bu, siyahının altındakı **+ Mal əlavə et** düyməsidir.

4. Qaralamanı saxlamaq üçün **Yadda saxla** basın. Əlaqə kəsildiyi üçün saxlama alınmasa, təkrar cəhddən əvvəl siyahıya baxın: qaralama artıq yarana bilər. Heç nə dəyişmədən **Yadda saxla** yenidən basılanda ikinci qaralama yaranmır.
5. **Təsdiqlə** və ya **Təsdiqlə və bağla** basın və sualda **Bəli** seçin (Enter **Bəli** demir). Sualda sayılan, uyğun gələn və fərqli sətirlərin sayı yazılır, siyahıda isə yalnız fərqli sətirlər göstərilir.

### Hələ təsdiqlənməmiş satış və qaytarma sənədləri

Sayımda anbar və məhsul olan kimi proqram həmin anbarın sayılan məhsulu saxlayan təsdiqlənməmiş satış və qaytarma qaimələrini axtarır və sətirlərin yuxarısında göstərir: növ, tarix, müştəri və hər sayılan məhsulun miqdarı. Məhsullar dəyişəndə, sayıma qayıdanda və təsdiqləmə sualından əvvəl yenidən yoxlayır. Qiymət və məbləğ göstərilmir.

Uzun siyahı yığılır (5 qaimə, telefonda 3); **Daha … qaimə göstər** qalanını açır. Ən yeni 20 qaimə sadalanır, daha köhnələrin yalnız sayı yazılır. **Aç** sənədi ayrıca pəncərədə açır, sayım olduğu kimi qalır. Satışları görmək hüququ olmayan üzvdə (məsələn, Anbar rolu) **Aç** yoxdur: satıcıya və ya administratora müraciət edin.

Təsdiqləmə sualı yalnız qaimələrin sayını yazır. Bu xəbərdarlıqdır: inventarizasiyanı yenə təsdiqləmək olar. Amma sənədi təsdiqlənməmiş, malı isə artıq verilmiş və ya qaytarılmış olanda mal əskik və ya artıq sayılır, sənəd sonradan təsdiqlənəndə isə ikinci dəfə hesaba alınır. Ona görə:

- belə sənədi inventarizasiyanı təsdiqləməzdən əvvəl təsdiqlətdirin. Sayım bundan əvvəl saxlanmışdısa, inventarizasiya rədd edilir: işarələnmiş sətirlərdə **Yenidən sayıldı** basın ([aşağıda](#saydıqdan-sonra-qalıq-dəyişibsə));
- baş tutmayacaq sənəd silinməyə işarələnir və bundan sonra göstərilmir;
- mal hələ verilməyibsə və ya gətirilməyibsə, sayımı təsdiqləyə bilərsiniz;
- yalnız qiyməti düzəldən kredit qaiməsi mal hərəkəti deyil və göstərilmir.

Proqram yoxlayana qədər **Bəli** gözləyir. Yoxlaya bilməsə, bunu yazır, sətirlərin yuxarısındakı **Yenidən yoxla** bir də cəhd edir. Yoxlamadan da təsdiqləmək olar.

### Saydıqdan sonra qalıq dəyişibsə

Proqram hər məhsulun uçot üzrə qalığını məhsul qaralamada ilk dəfə saxlananda yadda saxlayır. Sətrin miqdarını sonradan düzəltmək bunu dəyişmir. Sayımdan sonra qalıq dəyişibsə (satış, mədaxil, yerdəyişmə), təsdiqləmə rədd edilir, heç nə yazılmır və sətirlər işarələnir. Məhsulu yenidən sayın, miqdarı yazın və həmin sətirdə **Yenidən sayıldı** basın. Bu yeniləmədən əvvəl saxlanmış qaralamalarda qalıq yoxdur, ona görə onlar da yenidən sayılmalıdır.

- Saydıqdan dərhal sonra saxlayın. Kağızda sayılıb satışdan sonra daxil edilən miqdarı proqram tuta bilməz.
- Sayım gedərkən bu inventarizasiyadakı malları satmayın, mədaxil və yerdəyişmə etməyin, hər inventarizasiyanı dərhal təsdiqləyin.
- İnventarizasiya başqa pəncərədə dəyişdirilibsə, saxlama rədd edilir: pəncərəni bağlayıb sənədi yenidən açın.

Xidmət məhsulunun anbar qalığı olmur, ona görə sayıla bilməz. İnventarizasiyanın məhsul siyahısında yalnız mallar təklif olunur. Qaralamada artıq xidmət varsa, təsdiqləmə rədd edilir: "Sənəd təsdiqlənmədi: Xidmətin anbar qalığı olmur. Həmin sətri silin və ya xidmət olmayan məhsul seçin." Heç nə təsdiqlənmir və inventarizasiya qaralama qalır. Sətri silib yenidən təsdiqləyin. Cümlədən sonra mötərizədə dəstək üçün istinad kodu ola bilər. PR #446-dan əvvəl təsdiqlənmiş inventarizasiyaları bu dəyişiklik düzəltmir.

### Anbar aktiv deyilsə

Bu arada istifadədən çıxarılmış (**Aktiv** işarəsi götürülmüş) anbar üçün inventarizasiya təsdiqlənmir. Anbar xanası qırmızı haşiyə alır (`CountForm.tsx`, `postedPrint.test.tsx`).

- Hələ saxlanmamış inventarizasiyada başqa anbar seçin.
- Saxlanmış inventarizasiyanın anbarı dəyişmir. Mesajda anbarın adı yazılır. **Anbar > Anbarlar** bölməsində **Aktiv** xanasını işarələyib **Yadda saxla** basın (və ya bunu administratordan xahiş edin) və yenidən təsdiqləyin.

## Siyahıları yükləmək

**Anbarlar**, **İnventarizasiya** və **Anbar hərəkətləri** siyahılarında **CSV** və **XLSX** düymələri var. İnventarizasiya seçilmiş dövr, status və anbarla (təsdiqlənmiş inventarizasiya sənədin tarixinə, qaralama isə başlandığı günə görə seçilir), Anbar hərəkətləri dövr və anbarla, Anbarlar isə bütöv yüklənir. `inventory.read` və `reporting.export` lazımdır (ilkin rollardan Administrator və Mühasib).

## Gözlənilən nəticə

- Sayılmış hər məhsulun qalığı faktiki miqdara bərabər olur.
- Təsdiqlənmiş inventarizasiya hər sətirdə **Uçot üzrə** miqdarı və **Fərq**-i göstərir və daha dəyişdirilmir.
- Fərqi olan hər məhsul bir az sonra jurnala yazılır: artıq gəlir kimi, əskik xərc kimi ([müxabirləşmələr arayışı](posting-reference.md)). İlkin qalığı daxil etmək üçün inventarizasiyadan istifadə etməyin: o, gəlirə yazılar.

## Əlaqəli səhifələr

- [stock-documents.md](stock-documents.md), [navigation.md](navigation.md), [reports.md](reports.md), [not-yet-on-screen.md](not-yet-on-screen.md)
