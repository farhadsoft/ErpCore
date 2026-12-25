# Anbarlar və inventarizasiya

## Məqsəd

Anbarların siyahısını aparmaq, məhsulu mədaxil, məxaric və yerdəyişmə etmək və faktiki inventarizasiyanı qeyd etmək ki, qalıq rəfdəki məhsula uyğun olsun.

## İlkin şərtlər

- Baxmaq üçün `inventory.read`; saxlamaq və təsdiqləmək üçün `inventory.write` (Administrator və Anbar rolları).
- Ən azı bir mal növlü məhsul ([məhsullar](products.md)).

## Anbar əlavə etmək və ya dəyişmək

1. **Anbar > Anbarlar** bəndini açın.
2. **Yarat** basın və ya sətri açın. `inventory.write` icazəsi olmadıqda **Yarat** yoxdur.
3. **Kod** və **Ad** daxil edin. Anbarı istifadədən çıxarmaq üçün **Aktiv deyil** xanasını işarələyin.
4. **Yadda saxla** basın.

## Mədaxil, məxaric və yerdəyişmə

[Anbar sənədləri](stock-documents.md) səhifəsinə baxın: üç forma, **Təsdiqlə**-dən sonra nə baş verir və təsdiqləmə alınmayanda nə etməli.

## Qalığı saymaq

1. **Anbar > İnventarizasiya** bəndini açın.
2. **Yarat** basıb anbarı seçin. Sonra dəyişdirilmir.
3. Hər məhsul üçün sətir əlavə edin (altında kodu, xananın yanında vahidi görünür) və **Faktiki miqdar** daxil edin (sıfır və ya çox, ən çox 4 onluq rəqəm). Mənfi ədəd həm ekranda, həm API-də rədd edilir. Əl ilə yazılan məhsul və ya anbar yalnız adı və ya kodu tam yazılanda seçilir ([anbar sənədləri](stock-documents.md)).
4. Qaralamanı saxlamaq üçün **Yadda saxla** basın. Əlaqə kəsildiyi üçün saxlama alınmasa, təkrar cəhddən əvvəl siyahıya baxın: qaralama artıq yarana bilər. Heç nə dəyişmədən **Yadda saxla** yenidən basılanda ikinci qaralama yaranmır.
5. **Təsdiqlə** və ya **Təsdiqlə və bağla** basın və sualda **Bəli** seçin (Enter **Bəli** demir). Sualda sətirlər və onların sayı göstərilir.

### Saydıqdan sonra qalıq dəyişibsə

Proqram hər məhsulun uçot üzrə qalığını məhsul qaralamada ilk dəfə saxlananda yadda saxlayır. Sətrin miqdarını sonradan düzəltmək bunu dəyişmir. Sayımdan sonra qalıq dəyişibsə (satış, mədaxil, yerdəyişmə), təsdiqləmə rədd edilir, heç nə yazılmır və sətirlər işarələnir. Məhsulu yenidən sayın, miqdarı yazın və həmin sətirdə **Yenidən sayıldı** basın. Bu yeniləmədən əvvəl saxlanmış qaralamalarda qalıq yoxdur, ona görə onlar da yenidən sayılmalıdır.

- Saydıqdan dərhal sonra saxlayın. Kağızda sayılıb satışdan sonra daxil edilən miqdarı proqram tuta bilməz.
- Sayım gedərkən satış davam edirsə, rəf-rəf sayın və hər sənədi dərhal təsdiqləyin.
- İnventarizasiya başqa pəncərədə dəyişdirilibsə, saxlama rədd edilir: pəncərəni bağlayıb sənədi yenidən açın.

Xidmət məhsulunun anbar qalığı olmur, ona görə sayıla bilməz. İnventarizasiyanın məhsul siyahısı xidmətləri hələ də göstərir və **Yadda saxla** qaralamanı saxlayır, amma təsdiqləmə rədd edilir: "Sənəd təsdiqlənmədi: The product '{name}' is a service and has no stock. A service product has no stock. (inventory.product_not_stocked)" Heç nə təsdiqlənmir və inventarizasiya qaralama qalır. Sətri silib yenidən təsdiqləyin. Serverin cümləsi bütün dillərdə ingiliscədir. PR #446-dan əvvəl təsdiqlənmiş inventarizasiyaları bu dəyişiklik düzəltmir.

## Siyahıları yükləmək

**Anbarlar**, **İnventarizasiya** və **Anbar hərəkətləri** siyahılarında **CSV** və **XLSX** düymələri var. İnventarizasiya seçilmiş dövr, status və anbarla (təsdiqlənmiş inventarizasiya sənədin tarixinə, qaralama isə başlandığı günə görə seçilir), Anbar hərəkətləri dövr və anbarla, Anbarlar isə bütöv yüklənir. `inventory.read` və `reporting.export` lazımdır (ilkin rollardan Administrator və Mühasib).

## Gözlənilən nəticə

- Sayılmış hər məhsulun qalığı faktiki miqdara bərabər olur.
- Təsdiqlənmiş inventarizasiya hər sətirdə **Uçot üzrə** miqdarı və **Fərq**-i göstərir və daha dəyişdirilmir.
- Fərqi olan hər məhsul bir az sonra jurnala yazılır: artıq gəlir kimi, əskik xərc kimi ([müxabirləşmələr arayışı](posting-reference.md)). İlkin qalığı daxil etmək üçün inventarizasiyadan istifadə etməyin: o, gəlirə yazılar.

## Əlaqəli səhifələr

- [stock-documents.md](stock-documents.md), [navigation.md](navigation.md), [reports.md](reports.md), [not-yet-on-screen.md](not-yet-on-screen.md)
