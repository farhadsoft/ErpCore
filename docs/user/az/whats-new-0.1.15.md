# 0.1.15 versiyasında yeniliklər

**Mağazanız artıq işləyirsə, əvvəlcə bunu oxuyun: bu yeniləmədən sonra «Qiymət redaktoru» rolu və satış limiti olmayan satıcı qiymət və endirim yaza bilmir.** Bu, satıcılara, kassirlərə, mağaza menecerlərinə və mühasiblərə aiddir. Kimə yenə yazmağa icazə verirsinizsə, Administrator həmin üzvə **İstifadəçilər və rollar** ekranında **Qiymət redaktoru** rolunu verir.

**Əvvəlcə nə etməli (Administrator):** satdığınız malların qiymətlərini əsas qiymət növünə yazın və ya qiyməti yazan adama **Qiymət redaktoru** rolunu verin. Buna qədər satıcılar, kassirlər, mağaza menecerləri **və mühasiblər** yalnız qiymət növündəki qiymətlə sata bilər, sətri isə yalnız bugünkü tarixli sənəddə əlavə edir və ya dəyişir. Bax: [sifariş və qaimədə qiymət növü](sales-documents.md#sifariş-və-qaimədə-qiymət-növü).

**Avanslar: 543 hesabı hələ mühasibin cavabını gözləyir. Mühasib «düzdür» deməyincə real avans qəbul etməyin.**

0.1.15 versiyası 30 dekabr 2026-cı ildə buraxılıb. Tam siyahı [dəyişikliklər jurnalındadır](../../../CHANGELOG.md) (ingiliscə). 0.1.14-dən yeniləmə: aşağıda və [öz serverində quraşdırma](../../self-hosting.md#upgrading) səhifəsində (ingiliscə).

## Yeniləmədən əvvəl oxuyun

- **Əvvəlcə ehtiyat nüsxə çıxarın.** Yeni `.env` parametri yoxdur.
- **Verilənlər bazası dəyişir.** Yeniləmə bunu özü edir: hər şirkətə **Qiymət redaktoru** rolu əlavə olunur (rola heç kim yazılmır) və şirkətin ödəniş müddəti əlavə olunur (boş, yəni əvvəlki kimi 14 gün).
- **Yeniləmədən sonra hər brauzer bir dəfə parol istəyir,** növbəti girişdə.
- **0.1.13 və ya daha köhnə versiyadan yeniləyirsinizsə,** [0.1.14 versiyasında yeniliklər](whats-new-0.1.14.md) səhifəsini də oxuyun, ən əvvəl kassaların ilkin qalığı barədə.
- **API istifadə edirsinizsə:** qiymət dəyişmək hüququ və satış limiti olmayan istifadəçinin sifariş və ya qaimə sətri qiymət növündəki qiymətdən fərqlidirsə, endirimi varsa və ya sənəddə başqa qiymət növü seçilibsə, `409` gəlir (`sales.price_change_not_allowed`, `sales.discount_change_not_allowed`, `sales.price_list_change_not_allowed`, `sales.price_list_missing`, `sales.price_not_in_list`). Bugünkü tarixli olmayan sənəddə yeni və ya dəyişdirilmiş sətir də rədd edilir (`sales.price_date_not_allowed`). `GET /api/sales/price-rule` istifadəçinin hansı qiymətlə sata biləcəyini deyir. Qaralamaya baxış və «Sadə» nüsxə limiti aşanda `429` qaytarır (`sales.print_rate_limited`, `sales.print_busy`), `Retry-After` ilə.
- **Yeniləmə gedərkən** açıq qalmış səhifə qısa müddət "Server bunu tamamlaya bilmədi. Yenidən cəhd edin; təkrarlanarsa dəstək xidmətinə müraciət edin." yaza bilər. Yeniləmə bitəndən sonra yenidən yoxlayın.

## 0.1.14-dən yeniləmə

Addımları ErpCore qovluğunda yerinə yetirin.

1. Ehtiyat nüsxə çıxarın. Skriptin göstərdiyi qovluğun adını saxlayın.

   ```sh
   scripts/backup.sh
   ```

2. Yeni versiyanı götürün, köhnəsi işləyərkən qurun, sonra keçin. Əvvəllər köhnə versiyaya qayıtmısınızsa, əvvəlcə `git checkout main` yazın.

   ```sh
   git pull        # teqdən quraşdırmısınızsa: git fetch --tags && git checkout v0.1.15
   APP_BUILD_ID=$(git rev-parse --short HEAD) docker compose -f deploy/docker-compose.yml --env-file .env build --pull
   docker compose -f deploy/docker-compose.yml --env-file .env up -d
   ```

3. `curl http://localhost:8080/health` ilə yoxlayın və sistemə daxil olun.

## 0.1.14-ə qayıtmaq

Geri qayıtmaq yeniləmədən əvvəl çıxardığınız ehtiyat nüsxədən bərpa ilə olur. **Həmin nüsxədən sonra daxil edilənlər itir.** Yeniləmədən sonra verilmiş qaimə nömrələri yenidən veriləcək: həmin qaimələrin PDF-lərini saxlayın və alıcılara bildirin.

Geri qayıtmazdan əvvəl jurnala hələ çatmamış heç nə qalmadığını yoxlayın:

1. Sənəd və ödəniş daxil etməyi dayandırın. 20 dəqiqə gözləyin.
2. `curl http://localhost:8080/health` cavabı `Healthy` olmalıdır.
3. Hər şirkətdə **Hesabatlar > Jurnala yazılmayan əməliyyatlar** siyahısı, o cümlədən **Jurnal yazılışı olmayan sənədlər**, boş olmalıdır.

Sonra bu əmrləri yazın. `<backup folder>` yeniləmədən əvvəl `scripts/backup.sh` skriptinin göstərdiyi qovluqdur.

```sh
scripts/backup.sh &&                                                   # keeps what was entered after the upgrade
git checkout "$(cat <backup folder>/version.txt)" &&
docker compose -f deploy/docker-compose.yml --env-file .env down -v && # deletes the database
scripts/restore.sh <backup folder> --set-aside
```

- Hamı yenidən daxil olur.
- `--set-aside` əvvəlcə `.env`, `certs`, `data/files` və `plugins`-i `.before-restore-<vaxt>` adlı nüsxələrə çevirir, heç nə silinmir. Bu nüsxələrdə sirlər və şirkət faylları var: onları commit etməyin, lazım olmayanda silin.
- Qovluq nüsxənin versiyasında deyilsə, bərpa skripti heç nəyi dəyişmədən dayanır. Proqramı həmin qovluqdan yığır.
- Ətraflı (ingiliscə): [Restore](../../self-hosting.md#restore).

## Yeni

- **«Qiymət redaktoru» rolu:** satış sənədində qiyməti, endirimi və qiymət növünü dəyişmək hüququ. Başqa rolun yanında işarələnir: sənəd yazmaq üçün o rol da lazımdır.
- **Şirkətin ödəniş müddəti:** **Tənzimləmələr > Şirkət > Ödəniş müddəti, gün** ödəniş tarixi yazılmayan qaimənin ödəniş tarixini təyin edir: qaimənin tarixi üstəgəl 0-dan 365-ə qədər gün. Əvvəl həmişə 14 gün idi; heç nə yazmayan şirkətdə 14 gün qalır. Tarixi hər sənəddə dəyişmək olar. Saxlanmış qaralamaların və təsdiqlənmiş qaimələrin tarixi dəyişmir.
- **Yeni məhsul bir formadan satışa hazır olur.** Formanın **Satış üçün** hissəsinə satış qiyməti, anbarda neçə var və bir vahidin alış qiyməti yazılır. Bir **Yadda saxla** məhsulu, onun əsas qiymət növündəki qiymətini və ilkin qalığını yazır; qalıq uçota yazılmazdan əvvəl soruşulur. Arada nəsə alınmasa, nəyin yadda saxlandığı deyilir və **Yenidən yaz** yalnız çatışmayanı yazır. Yeni məhsul **Mal** və **Ədəd** seçilmiş açılır. Hər hissə üçün ayrıca icazə lazımdır (hazır rollardan yalnız Administratorda var), qalıq isə yalnız Azərbaycan və Ukrayna şirkətləri üçündür. Real şirkətdə ilkin qalıq yazmazdan əvvəl mühasib `000` hesabını təsdiq etməlidir.
- **Mədaxil orta maya dəyərindən çox fərqlənən qiymət barədə xəbərdarlıq edir.** Məhsul həmin anbarda varsa, maya dəyərini görmək icazəsi olan üzv sətrin qiymətinin altında onun oradakı orta maya dəyərini görür. Qiymət ondan iki dəfədən çox baha və ya iki dəfədən çox ucuzdursa, qırmızı olur, neçə dəfə fərqləndiyi yazılır və təsdiqdən əvvəlki sualda təkrarlanır. Heç nə bağlanmır və doldurulmur.
- **İnventarizasiya siyahısında axtarış xanası var.** Siyahıda iki və ya daha çox mal olanda adın və ya artikulun bir hissəsini yazın, Azərbaycan hərfləri ilə və ya onlarsız: yalnız uyğun sətirlər qalır və neçə malın göstərildiyi yazılır. Yazdığınız rəqəmlər qalır. Telefonda **+ Mal əlavə et** düyməsi siyahının altındadır.
- **Anbar sənədlərini anbar qalığına baxa bilən hər kəs oxuya bilir,** mühasib də daxil: **Anbar > Mədaxil**, **Məxaric** və **Anbarlar arası yerdəyişmə** indi onların menyusundadır. Bu sənədləri yaratmaq və təsdiqləmək üçün `inventory.write` lazımdır; yerdəyişməni və geri göndərilən malı qəbul etmək üçün isə `inventory.transfer.receive` lazımdır; maya dəyəri yenə `inventory.cost.read` tələb edir. **Anbar > Anbar hərəkətləri**-ndə yeni **Sənəd** sütunu var: malı hərəkət etdirən sənədin nömrəsi yazılır, açmağa icazəniz varsa, ona keçid olur; satış sənədinin və kredit-notanın nömrəsi yalnız `sales.read` ilə görünür. API: `GET /api/inventory/movements` cavabının hər sətrində `document` ola bilər.
- **Satışa hazırlıq siyahısında köhnə proqramdan və ya dəftərdən keçən şirkət üçün əlavə sətirlər var:** **Müştəriləri əlavə edin**, **Köhnə borcları yazın** və **Başlanğıc pulu yazın**. Onlar sayılmır və siyahını açıq saxlamır. Hansı sətirləri gördüyünüz hüquqlarınızdan, ölkədən və ƏDV statusundan asılıdır.

## Dəyişikliklər

- **Satışda qiymət və endirim yazmaq üçün icazə lazımdır** (yuxarıya baxın). İcazəsi olmayan istifadəçi üçün forma qiyməti, endirimi və qiymət növünü yalnız oxunan göstərir və səbəbini yazır; qiyməti olmayan malın sətrini və nə etməli olduğunuzu göstərir. Administrator, satış limiti olan üzv, sənəddə artıq saxlanmış qiymətlər, təsdiqləmə və kredit qaimələri üçün bu dəyişiklik heç nəyi dəyişmir.
- **Satış limiti olan üzv yalnız öz qiymət növünü, əsas qiymət növünü və ya müştəri dəyişməyibsə sənəddə artıq olanı seçir.** **Qiymət redaktoru** rolu da olan üzv istənilənini seçir.
- **Yeni şirkət satışa hazırlıq siyahısından başlayır.** Şirkətin hələ təsdiqlənmiş qaiməsi yoxdursa, şirkəti quran və satışa baxış icazəsi olan üzvə girişdən sonra **Əsas** açılır: **Satışa hazırlıq** siyahısı oradadır (addımlar bitməyibsə və siyahı bağlanmayıbsa). Siyahıdan açılan ekranın yuxarısında ora qaytaran sətir var; addımı bitirən yadda saxlamada bu deyilir.
- **Satışa hazırlığın mağaza addımı mağaza yaradır.** Şirkətdə aktiv mağaza olmayanda yeni anbarda **Növ** xanasında **Mağaza** artıq seçilmiş olur, menyudan açanda da; saxlama yeri üçün **Anbar** seçin. Heç bir anbar yoxdursa, addım birbaşa yeni formanı açır. Anbar yarada bilən üzvə boş anbar siyahısı satmaq üçün mağaza lazım olduğunu deyir.
- **Yeni hesab şifrəsi ilə təsdiqlənir.** Təsdiq məktubundakı keçid qeydiyyatda seçilmiş şifrəni istəyən səhifə açır, artıq göndərilmiş keçidlər də belədir; şifrəni bilməyən onu bərpa edə bilər, bununla ünvan da təsdiqlənir. Hesabları yalnız keçidi açmaqla təsdiqləyən proqram indi şifrəni də göndərməlidir (POST).
- **Məxaric və anbarlar arasında yerdəyişmə malın çıxdığı anbarın qalığını həmişə göstərir:** məhsul seçimində və hər sətrin miqdarının altında; qalıq yoxdursa və ya çatmırsa, xəbərdarlıq edir. **Qalığı göstər** xanası lazım deyil, heç nə bağlanmır. Bunun üçün qalığı görmək icazəsi lazımdır. Miqdarın altında bir məhsulun iki sətri birlikdə sayılır.
- **İstifadəçilər və rollar** ekranında "Qiymət həddi yoxdur: istənilən qiymətə sata bilər." işarəsi yalnız həqiqətən belə sata bilən üzvdə durur.
- **Pul, borc, hesabat və yükləmə ekranlarının Azərbaycanca sözləri:**
  - səhv yazılmış ödənişi geri götürən düymə **Ödənişi ləğv et**, qaytarılan pul, xərc, pul köçürmə və ilkin rəqəm üçün **Ləğv et** adlanır (əvvəl **Əks yazılış et**);
  - **Ödəniş qəbzləri**ndə tablar **Ödənişlər** və **Sifarişlər üzrə alınmış pul**;
  - **Kim daxil edib** (əvvəl "Kim yazıb"), **Tükənmiş məhsullar** (əvvəl "Bitmiş məhsullar"), **Artıq ödəniş** (əvvəl "Kredit qalığı");
  - cümlələrdə "ixrac" əvəzinə "fayla yükləmə";
  - müştəri sifarişi üçün mağazaya göndərilən mal **Göndəriş**, **Göndər**, **Göndərilib** (əvvəl "Köçürmə"); anbarlar arasında yerdəyişmənin adı dəyişmir.
- **Kataloq kartları, parametrlər və eyni yoxlamadan istifadə edən digər formalar yadda saxlanmayanda** yuxarıda bir qutu çıxır: neçə yer düzəldilməlidir və hər biri üçün bir sətir; sətrə klikləyəndə həmin xanaya keçir. Müştəri, təchizatçı və məhsul kimi kartlarda bütün səhvlər bir basışda gəlir. Pul pəncərələri (ödəniş, təchizatçıya ödəniş, pul köçürmə, sahibkarın pulu, borc ödənişi, xərc) bununla dəyişmir.
- **Satış qaiməsi və müştəri sifarişi də eyni qutunu göstərir,** yadda saxlanmayanda və ya təsdiqlənməyəndə: hər sətirdə sıra nömrəsi və məhsul yazılır. Qalıq çatışmazlığı, heç bir xanaya aid olmayan imtinalar və kredit qaimələri əvvəlki kimi göstərilir.
- **Çapda:** malın qaytarılması **Malın qaytarılması üzrə qaimə**, qiymət endirimi **Hesab-fakturaya düzəliş** adlanır; qaralamaya baxışda nömrənin yerinə "təsdiqləndikdən sonra" yazılır. Əvvəl hazırlanmış PDF-in saxlanmış nüsxəsi dəyişmir.
- **Telefonda sənəd siyahısı sətirlərlə başlayır.** **Süzgəc** düyməsi filtrləri, CSV və XLSX yükləməni və sütun seçimini tam ekranda açır. Aşağıda kartlardan birinə toxunana qədər yalnız **Yarat** durur; sonra **Təsdiqlə** və ya **Çap** və **Daha çox** görünür. Geniş ekranda dəyişiklik yoxdur.
- **Telefonda mədaxil, məxaric və anbarlar arası yerdəyişməyə mal bir düymə ilə əlavə olunur.** Yeni sənəddə boş sətir olmur: **+ Mal əlavə et** məhsulların siyahısını açır, seçəndən sonra kursor miqdarda olur; **✕** sətri silir. Yeni mədaxil və məxaric həmin telefonda sonuncu seçilmiş anbarla açılır.
- **Günün yekunu kassa üzrə açılır.** Bir anbar olanda həmin anbarın yekunu göstərilir. Bir neçə anbar olanda cihazda sonuncu seçilmiş kassa açılır, heç biri seçilməyibsə **Hamısı**; **Hamısı** seçiləndə `payments.out` icazəsi olan üzv bu gün hər kassada nə qədər pul olduğunu da görür. Telefonda kassada olmalı nağd pul bir böyük rəqəmlə yazılır. **Satışdan gələn** sətri indi ekranda və çap edilən gün vərəqində **Satışdan və borcdan gələn** adlanır: köhnə borc ödənişləri onsuz da ora daxil idi.

## Düzəlişlər

- **Satışı yadda saxlayanda bütün səhv sətirlər birlikdə göstərilir** (miqdar, qiymət, endirim), hər biri məhsulu və yazılanla. Əvvəl yalnız birincisi deyilirdi.
- **Çox böyük nağd qaytarma indi nağd ən çoxu nə qədər qaytarıla biləcəyini deyir,** qaimə və müştəri sifarişi üzrə. Məbləğ yalnız ödənişləri görmək icazəsi olan üzvə göstərilir.
- **Pərakəndə satışın ödəniş pəncərəsində** «1 000» kimi məbləğ ekranda, seçdiyiniz dildə rədd edilir, necə yazmalı olduğunuz deyilir.
- **«Yalnız bugünkü tarix» bildirişi** indi nə etməli olduğunuzu deyir: tarixi bu günə dəyişin. Əvvəlki günün kredit qaiməsi qaralamasının tarixi dəyişdirilmir: proqram yenisini yaratmağı deyir.
- **İnventarizasiya və pul köçürmə:** iki sətirdə yazılan məhsul (seriyasız) saxlamadan əvvəl hər iki sətir nömrəsi ilə göstərilir; məhsul seçimində yalnız mallar çıxır; rədd edilən mədaxil ləğvi malın kodunu və adını yazır; pul köçürəndə məbləğin, yoxsa tarixin çatmadığı deyilir.
- **Çap edilmiş dövriyyə-qalıq cədvəli və hesab kartı** dövr seçilməyəndə «Dövr: Hamısı» yazır.
- **Çap edilmiş qaimə və kredit qaiməsinin yekununda ƏDV dərəcəsi öz sütunundadır.** Əvvəl endirim sütununun altında dururdu və "18%" endirim kimi oxuna bilərdi. Artıq verilmiş qaimələrin saxlanmış PDF-i dəyişmir.
- **Hesablar planında olmayan və ya aktiv olmayan hesabın nömrəsi yazılır** və onu kimin düzəldə biləcəyi deyilir.
- **Ekran oxuyan proqram** Azərbaycanca, polyakca və ya ukraynaca ekranda ingiliscə "Dismiss" demir.
- **Standart qiymət növləri əlavə olunanda siyahı adı təkrarlanmır.** Şirkətdə standart adla artıq siyahı varsa, adətən elə o, standart siyahı olur. Ola bilmirsə (maya siyahısının adını daşıyan əsas siyahı və ya eyni adın başqa hərflərlə yazılışı), standart siyahı nömrə ilə yaranır, Azərbaycanda məsələn **Maya 2**. Mövcud siyahıların adı dəyişmir.
- **Başlıqlar və düymələr:** müştəri, təchizatçı və məhsul siyahılarının başlığı menyudakı kimidir; mədaxili ləğv etməzdən əvvəl soruşan pəncərədə ikinci düymə **Bağla**-dır (əvvəl iki düymənin hər ikisi "ləğv" deyirdi); mağazaların bu günündə **Daxil olan pul**, siyahının yekun sətrində **Səhifə üzrə cəmi**.
- **Ödəniş müddəti və bağlanma tarixi:** **Tənzimləmələr > Şirkət** bölməsində **Ödəniş müddəti, gün** və **Dövr bu tarixədək bağlıdır** xanaları artıq düymələrinə yapışmır, telefonda hər ikisi barmaqla basmaq üçün kifayət qədər hündürdür, hər hansı birini yadda saxlayandan sonra isə **Yadda saxlanıldı.** yazılır.
- **Qeydiyyat: yeni şirkət və ƏDV barədə cavabı birlikdə saxlanılır.**
- **Token serveri cavab verməyəndə də çıxış sessiyanı bitirir.** Əvvəl xəta görünürdü və siz daxil olmuş qalırdınız.

## Təhlükəsizlik

- **Giriş: sessiyanın müddəti parolun yazıldığı andan sayılır.**
- **Audit jurnalı maya dəyərini onu görməyə icazəsi olmayandan gizlədir.** Mədaxildə, anbar qalığında, yerdəyişmədə, satışda və təchizatçıya ilkin borclarda dəyər `***` kimi görünür, ekranda və yüklənən faylda. Jurnal yazılışlarının məbləğini yalnız jurnalı oxuya bilən görür.
- **Audit jurnalı ödənilən pulu onu görməyə icazəsi olmayandan gizlədir,** məsələn təchizatçıya nə qədər ödənildiyini və əmək haqqı kimi xərcləri. Hazır rollardan Administrator bunların hamısını görür. Mühasib də görür, amma 0.1.8-dən əvvəl yaradılmış şirkətdə Mühasib ödənilən pulun məbləğləri yerinə `***` görür.
- **Qaralamaya baxış və «Sadə» nüsxə limitlidir.** Hər ikisi hər dəfə yenidən hazırlanır, ona görə proqram onları bir-bir hazırlayır və bir şirkət dəqiqədə ən çoxu 60 dəfə istəyə bilər. Təsdiqlənmiş qaimənin PDF-inə limit yoxdur. Limitləri dəyişmək (ingiliscə): [self-hosting](../../self-hosting.md#invoice-previews-and-copies-without-tax-numbers).

## Bələdçilər

- [Sifariş və qaimədə qiymət növü](sales-documents.md#sifariş-və-qaimədə-qiymət-növü).
- [Tənzimləmələr: şirkətin ödəniş müddəti](settings.md#şirkət).
- [Yeni şirkət harada açılır](navigation.md#addımlar) və [ilk gün](first-day.md).
- [Anbar sənədləri](stock-documents.md#mədaxil-məxaric-və-yerdəyişmə).
- [Öz serverində quraşdırma: qaimə baxışı və nüsxələrin limiti](../../self-hosting.md#invoice-previews-and-copies-without-tax-numbers) (ingiliscə).

## Hələ hazır olmayanlar

- Nadir halda çox böyük bir hesabat yenə tətbiqi dayandıra bilər. Onda Docker onu yenidən işə salır.
- ErpCore fiskal çek vermir.
- Sahibkarın pulu, mühasib düzgün hesabı deyənə qədər, Azərbaycan və Ukrayna hesablar planında 002 hesabına yazılır.
- Almaniya və Polşa hesablar planları qaralamadır.
- Köhnə borcları fayldan yükləmək olmur.
- Təchizatçı borcu və təchizatçıya ödəniş ƏDV ödəyicisi üçün hələ yoxdur. Müştərilərin köhnə borclarını yalnız Azərbaycan və ya Ukraynada ƏDV ödəməyən şirkət yazır; ilkin qalıq da yalnız Azərbaycan və ya Ukraynada yazılır.
- Köhnə borc, təchizatçıya ödəniş, pul köçürmə və mədaxil ləğvi ekranları real serverdə əl ilə tam yoxlanılmayıb. Əvvəlcə test şirkətində yoxlayın.
- Azərbaycanca, ukraynaca və polyakca mətnləri ana dili olan oxumayıb.
- ƏDV dərəcələri yalnız Azərbaycan, Polşa, Ukrayna və Almaniya üçün var.
- Pul hər valyutada iki onluq rəqəmlə saxlanılır.
