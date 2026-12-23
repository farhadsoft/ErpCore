# Anbarlar və inventarizasiya

## Məqsəd

Anbarların siyahısını aparmaq, malı mədaxil, məxaric və yerdəyişmə etmək və faktiki sayımı qeyd etmək ki, qalıq rəfdəki mala uyğun olsun.

## İlkin şərtlər

- Baxmaq üçün `inventory.read`; saxlamaq və keçirmək üçün `inventory.write` (Admin və Warehouse rolları).
- Ən azı bir mal növlü məhsul ([məhsullar](products.md)).

## Anbar əlavə etmək və ya dəyişmək

1. **Anbar > Anbarlar** bəndini açın.
2. **Yarat** basın və ya sətri açın. `inventory.write` icazəsi olmadıqda **Yarat** yoxdur.
3. **Kod** və **Ad** daxil edin. Anbarı istifadədən çıxarmaq üçün **Aktiv deyil** xanasını işarələyin.
4. **Yadda saxla** basın.

## Mədaxil, məxaric və yerdəyişmə

[Anbar sənədləri](stock-documents.md) səhifəsinə baxın: üç forma, **Keçir**-dən sonra nə baş verir və keçirmə alınmayanda nə etməli.

## Qalığı saymaq

1. **Anbar > İnventarizasiya** bəndini açın.
2. **Yarat** basıb anbarı seçin. Sonra dəyişdirilmir.
3. Hər məhsul üçün sətir əlavə edin (altında kodu, xananın yanında vahidi görünür) və **Faktiki miqdar** daxil edin (sıfır və ya çox, ən çox 4 onluq rəqəm). Mənfi ədəd həm ekranda, həm API-də rədd edilir. Əl ilə yazılan məhsul və ya anbar yalnız adı və ya kodu tam yazılanda seçilir ([anbar sənədləri](stock-documents.md)).
4. Qaralamanı saxlamaq üçün **Yadda saxla** basın. Əlaqə kəsildiyi üçün saxlama alınmasa, təkrar cəhddən əvvəl siyahıya baxın: qaralama artıq yarana bilər. Heç nə dəyişmədən **Yadda saxla** yenidən basılanda ikinci qaralama yaranmır.
5. **Keçir** və ya **Keçir və bağla** basıb "Bəli" ilə təsdiqləyin (Enter təsdiqləmir). Sualda sətirlər və onların sayı göstərilir.

Xidmət məhsulunun anbar qalığı olmur, ona görə sayıla bilməz. İnventarizasiyanın məhsul siyahısı xidmətləri hələ də göstərir və **Yadda saxla** qaralamanı saxlayır, amma keçirmə rədd edilir: "Sənəd keçirilmədi: The product '{name}' is a service and has no stock. A service product has no stock. (inventory.product_not_stocked)" Heç nə keçirilmir və sayım qaralama qalır. Sətri silib yenidən keçirin. Serverin cümləsi bütün dillərdə ingiliscədir. PR #446-dan əvvəl keçirilmiş sayımları bu dəyişiklik düzəltmir.

## Siyahıları yükləmək

**Anbarlar**, **İnventarizasiya** və **Anbar hərəkətləri** siyahılarında **CSV** və **XLSX** düymələri var. İnventarizasiya seçilmiş dövr, status və anbarla (keçirilmiş sayım sənədin tarixinə, qaralama isə başlandığı günə görə seçilir), Anbar hərəkətləri dövr və anbarla, Anbarlar isə bütöv yüklənir. `inventory.read` və `reporting.export` lazımdır (ilkin rollardan Admin və Accountant).

## Gözlənilən nəticə

- Sayılmış hər məhsulun qalığı faktiki miqdara bərabər olur.
- Keçirilmiş sayım hər sətirdə **Uçot üzrə** miqdarı və **Fərq**-i göstərir və daha dəyişdirilmir.
- Sayım fərqləri hələ mühasibata yazılmır (GH #42).

## Əlaqəli səhifələr

- [stock-documents.md](stock-documents.md), [navigation.md](navigation.md), [reports.md](reports.md), [not-yet-on-screen.md](not-yet-on-screen.md)
