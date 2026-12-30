# Yolda olan mallar

## Məqsəd

Əvvəl göndərilən, sonra qəbul edilən yerdəyişmə üçün. Bu iki addım arasında mal **yoldadır**: heç bir anbarda deyil və satılmır.

Bu yalnız şirkətdə **Qəbulu təsdiqləmək tələb olunsun** seçimi yandırılı olanda baş verir. Seçim əvvəlcədən söndürülüdür. Söndürülü olanda anbarlar arası yerdəyişmə malı dərhal köçürür.

## Necə yandırmalı

Anbar tənzimləmələrini idarə etmək icazəsi lazımdır. Başlanğıc rollarda bunu Administrator edə bilər. Mühasib rolunun icazəsi var, amma ekranı açan menyu bəndi yoxdur. Anbarlarla məhdudlaşdırılmış üzv bu tabı görmür.

1. **Tənzimləmələr > Şirkət** açın, sonra **Anbar tənzimləmələri** tabını seçin.
2. **Yerdəyişmələr** başlığı altında **Qəbulu təsdiqləmək tələb olunsun** seçimini yandırın.
3. **Yadda saxla** basın.

Seçim bütün şirkətə aiddir. O, yandırılı olanda təsdiqlənən yerdəyişmələrə təsir edir. Söndürsəniz, artıq yolda olan yerdəyişmələr yolda qalır. Onları yenə qəbul edirsiniz və ya bağlayırsınız. Belə yerdəyişmələr olanda seçimin altında onların sayı yazılır.

Yolda yerdəyişməsi olan anbar deaktiv edilmir.

## Kim nə edə bilər

| Əməliyyat | Düymə | Başlanğıc rollar | Məhdudlaşdırılmış üzv üçün |
|---|---|---|---|
| Siyahıya baxmaq və yerdəyişməni açmaq | | Administrator, Mühasib, Kassir, Satış, Satıcı-menecer, Anbar | tərəflərdən biri |
| Qəbul etmək | **Qəbul et** | Administrator, Satış, Satıcı-menecer, Anbar | qəbul edən anbar |
| Geri qayıdan malı qəbul etmək | **Qayıdanı qəbul et** | Administrator, Satış, Satıcı-menecer, Anbar | göndərən anbar |
| Çatmayan malı geri götürmək | **Geri qaytar** | Administrator, Anbar | göndərən anbar |
| Zərər kimi yazmaq | **Zərər kimi yaz** | Administrator | göndərən anbar |

Bəzi anbarlarla məhdudlaşdırılmış üzv yalnız o anbarlardan və ya o anbarlara gedən yerdəyişmələri görür. Son sütun əməliyyat üçün iki anbardan hansının onun olmalı olduğunu göstərir. Məhdudiyyəti olmayan üzv rolunun icazə verdiyi hər əməliyyatı bütün anbarlarda edir.

## Siyahı

**Anbar > Yolda olan mallar** açın. Burada göndərilmiş və hələ bağlanmamış yerdəyişmələr görünür, ən yenisi yuxarıda. Menyu bəndinin yanındakı rəqəm onların sayını göstərir.

| Sütun | Mənası |
|---|---|
| Vəziyyət | **Yolda**, **Fərq var** (bir hissəsi qəbul edilib), **Geri qayıdır** |
| Tarix, Nömrə | Yerdəyişmə |
| Haradan (anbar), Haraya (anbar) | İki tərəf |
| Yolda | Hələ yolda olan miqdar, hər ölçü vahidi üzrə ayrı cəm |
| Müddət | **bu gün**, və ya yerdəyişmədən keçən günlərin sayı |

**Anbar** filtri anbarı hər iki tərəfdə axtarır. Yerdəyişməni açmaq üçün nömrəsinə klikləyin və ya sətri seçib **Aç** basın. Heç nə olmayanda ekranda **Yolda mal yoxdur.** yazılır.

## Yerdəyişməni qəbul etmək

1. Yerdəyişməni **Yolda olan mallar** siyahısından və ya **Anbarlar arası yerdəyişmə** jurnalından açın.
2. Yalnız qəbul edən tərəfin üzvü formanı dərhal görür. Göndərən tərəfdə də ola bilən üzv əvvəlcə **Qəbul et** basır.
3. **Gəldi** xanalarında hələ yolda olan miqdar yazılı olur. Hələ heç nə qəbul edilməyibsə, qaytarılmayıbsa və zərər kimi yazılmayıbsa, bu, göndərilən miqdardır. Hər şey yerindədirsə, heç nə dəyişməyin.
4. Sətirdə fərq varsa, **Gəldi** xanasını dəyişin və ya həmin sətirdə **Problem var** basın və **Səbəb** seçin.
5. **Qəbul et** basın. Əskik və ya zədəli mal varsa, düymədə **Fərqlə qəbul et** yazılır. Yalnız artıq mal olan sətir düyməni dəyişmir. İkinci dəfə soruşulmur.

| Səbəb | Nə yazılır | Nə baş verir |
|---|---|---|
| **Əskik** | **Gəldi** xanasına az olan rəqəm | Qalanı yolda qalır |
| **Səhv mal** | Gözlənilən maldan nə gəlibsə; onun əvəzinə nə gəldiyini qeyddə yazın | Gözlənilən mal yolda qalır |
| **Zədəli** | **Zədəli miqdar** (gələndən çox olmur), sonra **Anbara götür** və ya **Geri göndər** | Anbara götürülür və zədə qeyddə qalır; və ya geri qayıdır və göndərəni gözləyir |
| **Artıq** | Gələn tam rəqəm | Anbara yalnız göndərilən miqdar daxil olur. Artığı qeyd edilir. Göndərən onun üçün ikinci yerdəyişmə yazır |

Əskik sətir üçün səbəb mütləqdir. Qeyd istəyə görədir (ən çox 500 simvol).

Qəbuldan sonra ekran malın harada olduğunu yazır: qəbul edən anbarın qalığında, hələ yolda, yoxsa geri qayıdır.

Serverdən dəqiq cavab gəlməsə, düyməni yenidən basın. Mal iki dəfə qəbul edilə bilməz.

## Göndərən tərəf

Bu əməliyyatlar göndərən anbarın adından aparılır. Mal göndərilən maya dəyəri ilə qayıdır və ya zərər kimi yazılır. Heç birini ləğv etmək olmur. **Qayıdanı qəbul et** formasında bütün sətirlər üçün bir qeyd yazıla bilər. **Geri qaytar** və **Zərər kimi yaz** pəncərələrində qeyd xanası yoxdur.

### Geri göndərilən malı qəbul etmək

Qəbul edən tərəf zədəli mal üçün **Geri göndər** seçəndə lazım olur.

1. Yerdəyişməni açın və **Qayıdanı qəbul et** basın. Formada geri qayıdan mal olan sətirlər görünür.
2. **Gəldi** xanasında geri qayıdan miqdar yazılı olur. Az gəlibsə, dəyişin. İstəsəniz, qeyd yazın.
3. **Qayıdanı qəbul et** basın. Mal göndərən anbarın qalığına daxil olur. Gəlməyən hissə hələ geri qayıdır.

### Çatmayan malı geri qaytarmaq

Hələ yolda olan mal üçündür, məsələn anbardan heç çıxmayan mal.

1. Yerdəyişməni açın və **Geri qaytar** basın.
2. **Qaytarılan** xanasında hələ gözlənilən miqdarın hamısı yazılı olur. Bir hissəsini geri götürürsünüzsə, dəyişin.
3. Pəncərədə **Geri qaytar** basın. Mal yenidən göndərən anbarın qalığındadır.

Geri qayıdan mal burada görünmür. Onu gələndə qəbul edin.

### Zərər kimi yazmaq

1. Yerdəyişməni açın və **Zərər kimi yaz** basın.
2. Hələ gözlənilən mal üçün **Yazılan** xanası doldurulmuş olur. Geri qayıdan mal üçün 0 yazılır. İtən miqdarı yazın.
3. Maya dəyərini görmək icazəniz varsa, **Zərər (maya dəyəri)** məbləğini yoxlayın.
4. Pəncərədə **Zərər kimi yaz** basın.

Zərər jurnala xərc kimi yazılır: Dt 701 / Kt 205.

## Çap

Bu cür yerdəyişmənin açılmış sənədində **Çap** düyməsi var.

- Hələ heç nə qeyd edilməyibsə, vərəqdə göndərilən miqdarlar, boş **Gələn** sütunu və iki imza yeri olur. Vərəqi malla birlikdə göndərin.
- Sonra vərəqdə hər miqdarın hara getdiyi, səbəblər və tarixçə göstərilir.
- Vərəqdə maya dəyəri yazılmır.

Qəbul forması açıq olanda **Çap** düyməsi yoxdur. Yalnız qəbul edən tərəflə məhdudlaşdırılmış üzvə forma dərhal açılır. Ona görə hələ onun qəbulunu gözləyən yerdəyişməni açanda o, bu düyməni görmür.

## Anbar hesabatları

- Yolda olan mal heç bir anbarın öz qalığına daxil deyil. Anbar hesabatı onu ayrıca qruplarda göstərir.
- Anbar filtri olmayanda onun dəyəri cəmə daxildir. Bir anbar seçiləndə cəmdən kənarda göstərilir.
- Ana səhifədəki **Anbarın dəyəri** kartı yoldakı hissəni ayrıca yazır.

## Tarixçə

Açılmış yerdəyişmədə **Göndərilib** sütunu görünür. **Qəbul edilib**, **Geri qayıtdı** və **Yazılan** sütunları onlarda göstəriləcək nəsə olanda görünür. **Yolda** sütunu ilk addımdan sonra, yerdəyişmə bağlanmayıbsa, görünür. Sətirlərin altında hər addımın **Tarixçə**si var. Bağlanmış yerdəyişmə dəyişdirilmir. Heç nə əskik və ya səhv olmayıbsa, geri göndərilməyibsə, geri götürülməyibsə və zərər kimi yazılmayıbsa, onun nişanı **Qəbul edilib** olur. Anbara götürülmüş zədəli mal və qeyd edilmiş artıq mal bunu dəyişmir. Bunlardan biri olubsa, nişan **Bağlanıb** olur. Əskik mal sonradan qəbul edilsə də, əskiklik nəzərə alınır.

## Yerdəyişmə fərqləri və itkilər

**Anbar > Yerdəyişmə fərqləri və itkilər** səhifəsini açın. Əskik və ya zədəli çatan, geri qayıdan və ya zərər yazılan hər göndərilmiş sətir üçün bir sətir var, artıq gələn kimi qeyd olunan mal üçün isə ayrıca sətir. Hesabat heç nə dəyişmir.

| Sütun | Mənası |
|---|---|
| Sənəd | Yerdəyişmə, göndərildiyi gün, hansı anbardan hansı anbara |
| Səbəb və qeyd | **Əskik**, **Zədəli**, **Səhv mal** və ya **Artıq**, və qeyd |
| Əskik, Zədəli | İlk qəbulun aşkar etdiyi |
| Anbara götürülüb, Geri qayıdıb, Zərər yazılıb, Açıqdır | Sonra nə olduğu. Əskik və zədəli birlikdə həmişə bu dördünə bərabərdir |
| ondan çatmayıb | **Geri qayıdıb** miqdarının heç kim göndərmədiyi halda göndərənin özünə qaytardığı hissəsi |
| Zərər yazılma tarixi | Zərər yazılan gün |
| Zərər (maya), Açıq (maya) | Zərər yazılanın və hələ açıq qalanın maya dəyəri, cəmləri ilə. Yalnız maya dəyərini görə bilən üzvə göstərilir |
| Kim və nə vaxt | Fərqi ilk kim qeyd edib və son addımı kim atıb |

Dövrü, anbarları, məhsulu və ya səbəbi seçin. Dövr fərqin ilk qeyd olunduğu gündür. **CSV** və **XLSX** üçün hesabatın fayla yüklənməsi hüququ lazımdır. Bəzi anbarlarla məhdudlaşdırılmış üzv yalnız o anbarlardan və ya o anbarlara olan yerdəyişmələri görür.

Dövrdə fərqli yerdəyişmə yoxdursa (məsələn, iki addımlı yerdəyişmə heç qoşulmayıbsa), hesabat **Bu dövrdə yerdəyişmə fərqi yoxdur** yazır.

## Açıq yerdəyişməsi olan anbarı saymaq

İnventarizasiya forması **Bu anbarda açıq yerdəyişmə var** xəbərdarlığını göstərir. Sizi dayandırmır.

1. Əvvəlcə gəlmiş malı qəbul edin, sonra sayın. Əks halda eyni mal iki dəfə yazıla bilər.
2. Geri qayıdan malı saymayın.
3. Göndərdiyiniz malı, rəfdə hələ dursa belə, saymayın.

## Ekranda necə yoxlamalı

Sınaq şirkətində yoxlayın. Bu əməliyyatları ləğv etmək olmur. İki anbar və birincisində bir məhsulun iki vahidi lazımdır.

1. Administrator kimi daxil olun. **Tənzimləmələr > Şirkət** açın, sonra **Anbar tənzimləmələri** tabını seçin. **Qəbulu təsdiqləmək tələb olunsun** seçimini yandırıb **Yadda saxla** basın.
2. **Anbar > Anbarlar arası yerdəyişmə** açın, **Yarat** basın və iki vahidlik yerdəyişmə təsdiqləyin. **Anbar > Yolda olan mallar** açın. Gözlənilən nəticə: yerdəyişmə siyahıda **Yolda** nişanı ilə görünür, menyu bəndinin yanında rəqəm var.
3. Sənədi açıb **Çap** basın. Gözlənilən nəticə: boş **Gələn** sütunu, iki imza yeri, maya dəyəri yoxdur.
4. **Qəbul et** basın. **Gəldi** xanasını 1 edin, **Əskik** səbəbini seçin və **Fərqlə qəbul et** basın. Gözlənilən nəticə: **Fərq var** nişanı.
5. **Geri qaytar**, sonra pəncərədə **Geri qaytar** basın. Gözlənilən nəticə: **Geri qaytarıldı: ... Mal** göndərən anbarın **qalığındadır** və **Bağlanıb** nişanı.
6. Bir vahidlik ikinci yerdəyişmə təsdiqləyin. Onu açın, **Zərər kimi yaz**, sonra pəncərədə **Zərər kimi yaz** basın. Gözlənilən nəticə: **Zərər kimi yazıldı.** və **Bağlanıb** nişanı.
7. Şirkət bu qaydadan istifadə etmirsə, **Qəbulu təsdiqləmək tələb olunsun** seçimini söndürüb saxlayın.

Bu addımlar koddan yazılıb, ekranda klikləyib yoxlanmayıb.

## Əlaqəli səhifələr

- [Anbar sənədləri](stock-documents.md#yerdəyişmə-iki-addımla-göndərmə-və-qəbul)
- [Tənzimləmələr](settings.md)
- [Anbarlar və inventarizasiya](stocktaking.md)
- [Seriyalar](series.md)
