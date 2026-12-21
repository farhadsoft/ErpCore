# Anbarlar və inventarizasiya

## Məqsəd

Anbarların siyahısını aparmaq, malı mədaxil, məxaric və yerdəyişmə etmək və faktiki sayımı qeyd etmək ki, qalıq rəfdəki mala uyğun olsun.

## İlkin şərtlər

- Baxmaq üçün `inventory.read`; saxlamaq və keçirmək üçün `inventory.write` (Admin və Warehouse rolları).
- Ən azı bir mal növlü məhsul ([məhsullar](products.md)).

## Anbar əlavə etmək və ya dəyişmək

1. **Anbar > Anbarlar** bəndini açın.
2. **+ Yarat** basın və ya sətri açın.
3. **Kod** və **Ad** daxil edin. Anbarı istifadədən çıxarmaq üçün **Aktiv deyil** xanasını işarələyin.
4. **Yadda saxla** basın.

## Mədaxil, məxaric və yerdəyişmə

1. **Anbar > Mədaxil**, **Məxaric** və ya **Anbarlar arası yerdəyişmə** bəndini açın.
2. **Anbar** seçin. Yerdəyişmədə **Haradan (anbar)** və **Haraya (anbar)** seçilir; onlar fərqli olmalıdır. Yalnız aktiv anbarlar təklif olunur.
3. Hər sətirdə **Məhsul** seçin (yalnız mallar) və **Miqdar** daxil edin (sıfırdan böyük, ən çox 4 onluq rəqəm). **Sətir əlavə et** yeni sətir açır. Mədaxildə **Vahidin maya dəyəri (ƏDV-siz)** də şirkətin əsas valyutasında daxil edilir. Məxaric və yerdəyişmə mənbə anbarın orta maya dəyəri ilə gedir.
4. **Keçir** basın, sonra təsdiq pəncərəsində yenə **Keçir** basın. Qaralama yoxdur, keçirilmiş sənəd dəyişdirilmir və ləğv edilmir. Bu sənədlərin nömrəsi və ayrıca siyahısı yoxdur: **Anbar > Anbar hərəkətləri** bölməsinə baxın.
5. **+ Yarat** növbəti sənədi başlayır.

Mədaxil və məxaric mühasibata arxa planda yazılır. Yerdəyişmə yazılmır (GH #42). `inventory.write` olmadan forma açılır, amma keçirmə rədd edilir.

## Qalığı saymaq

1. **Anbar > İnventarizasiya** bəndini açın.
2. **+ Yarat** basıb anbarı seçin. Sonra dəyişdirilmir.
3. Hər məhsul üçün sətir əlavə edin və **Faktiki miqdar** daxil edin (sıfır və ya çox, ən çox 4 onluq rəqəm). Mənfi ədəd həm ekranda, həm API-də rədd edilir.
4. Qaralamanı saxlamaq üçün **Yadda saxla** basın. Əlaqə kəsildiyi üçün saxlama alınmasa, təkrar cəhddən əvvəl siyahıya baxın: qaralama artıq yarana bilər. Heç nə dəyişmədən **Yadda saxla** yenidən basılanda ikinci qaralama yaranmır.
5. **Keçir** və ya **Keçir və bağla** basıb "Bəli" ilə təsdiqləyin (Enter təsdiqləmir).

Xidmət məhsulunun anbar qalığı olmur, ona görə sayıla bilməz. İnventarizasiyanın məhsul siyahısı xidmətləri hələ də göstərir və **Yadda saxla** qaralamanı saxlayır, amma keçirmə rədd edilir: "Sənəd keçirilmədi: The product '{name}' is a service and has no stock. A service product has no stock." Heç nə keçirilmir və sayım qaralama qalır. Sətri silib yenidən keçirin. Serverin cümləsi bütün dillərdə ingiliscədir. PR #446-dan əvvəl keçirilmiş sayımları bu dəyişiklik düzəltmir.

Sayımın postlanması qalıq çatmadığı üçün rədd edilsə, mesaj məhsulu və hər iki miqdarı göstərir: "{code} {name}: anbarda kifayət qədər yoxdur. Mövcud: {available}, tələb olunan: {requested}."

## Siyahıları yükləmək

**Anbarlar**, **İnventarizasiya** və **Anbar hərəkətləri** siyahılarında **CSV** və **XLSX** düymələri var. İnventarizasiya seçilmiş dövr, status və anbarla, Anbar hərəkətləri dövr və anbarla, Anbarlar isə bütöv yüklənir. `inventory.read` və `reporting.export` lazımdır (ilkin rollardan Admin və Accountant).

## Gözlənilən nəticə

- Sayılmış hər məhsulun qalığı faktiki miqdara bərabər olur.
- Keçirilmiş sayım hər sətirdə **Uçot üzrə** miqdarı və **Fərq**-i göstərir və daha dəyişdirilmir.
- Sayım fərqləri hələ mühasibata yazılmır (GH #42).

## Əlaqəli səhifələr

- [navigation.md](navigation.md), [reports.md](reports.md), [not-yet-on-screen.md](not-yet-on-screen.md)
