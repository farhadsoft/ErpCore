# 0.1.13 versiyasında yeniliklər

**Avanslar: əvvəlcədən qəbul edilən pulun yazıldığı 543 hesabı hələ mühasibin cavabını gözləyir. Mühasib «düzdür» deməyincə real avans qəbul etməyin.**

0.1.13 versiyası 28 dekabr 2026-cı ildə buraxılıb. Tam siyahı [dəyişikliklər jurnalındadır](../../../CHANGELOG.md) (ingiliscə). 0.1.12-dən yeniləmə: aşağıda və [öz serverində quraşdırma](../../self-hosting.md#upgrading) səhifəsində (ingiliscə).

## Yeniləmədən əvvəl oxuyun

- **Verilənlər bazası dəyişir.** Yeniləmə jurnalın gündəlik yekunlarını və bir indeks əlavə edir, dəyişikliyi özü tətbiq edir. Əvvəlcə ehtiyat nüsxə çıxarın. Yeni `.env` parametri yoxdur.
- **Yeniləmə jurnalın gündəlik yekunlarını doldurur;** 5 illik məlumat üçün bu, təxminən 10 saniyə çəkir. Bu bitənə qədər təsdiqləmə gözləyir.
- **ErpCore-u öz kompüterinizdə `scripts/local-up.sh` ilə işlədirsinizsə:** 0.1.13-dən əvvəl yaradılmış qaimə PDF-ləri və şirkət loqosu bu yeniləmədə itir. Belə qaiməni yükləyəndə xəta çıxır: PDF yenidən hazırlanmır. Serverdəki quraşdırmaya bu aid deyil. Bax: [On Windows](../../self-hosting.md#on-windows) (ingiliscə).
- **0.1.11 və ya daha köhnə versiyadan yeniləyirsinizsə,** əvvəlcə [0.1.12 versiyasında yeniliklər](whats-new-0.1.12.md) səhifəsini və onun göndərdiyi səhifələri oxuyun.
- **İmtina cavablarını sizin proqramınız oxuyursa:**
  - Qiymət sənədinin rədd edilmiş təsdiq ləğvi (`catalog.price_setting.in_use`) 200-ə qədər sənəd göstərir, əvvəl 10 idi. Cavabda `total`, `rows` və `blockers` də var.
  - Bir neçə məhsulun qalığı çatmayanda imtinada `shortages` olur. Bir neçə sətri artıq nəzərə alınmış mədaxil imtinasında `covered` olur.
  - `inventory.product_not_found` və `inventory.warehouse_not_found` mesajlarında daxili nömrə artıq yoxdur. Yeni inventarizasiya tapılmayan və ya söndürülmüş anbarla yadda saxlananda imtina indi, təsdiqləmədə olduğu kimi, `/warehouseId` göstərir.
  - Rədd edilmiş kredit-notada və ya sifarişdən rədd edilmiş satışda `faults` var: hər səhv sətrin kodu, sətir nömrəsi və faktları.
  - Qaimə yüklənməsi artıq `sales.invoice_export_too_large` qaytarmır. 100 000 və daha çox sənəddə, başqa yükləmələr kimi, `413` `reporting.export_too_large` qaytarır.

## 0.1.12-dən yeniləmə

Addımları ErpCore qovluğunda yerinə yetirin.

1. Ehtiyat nüsxə çıxarın. Skriptin göstərdiyi qovluğun adını saxlayın.

   ```sh
   scripts/backup.sh
   ```

2. Yeni versiyanı götürün, köhnəsi işləyərkən qurun, sonra keçin. Əvvəllər köhnə versiyaya qayıtmısınızsa, əvvəlcə `git checkout main` yazın.

   ```sh
   git pull
   APP_BUILD_ID=$(git rev-parse --short HEAD) docker compose -f deploy/docker-compose.yml --env-file .env build --pull
   docker compose -f deploy/docker-compose.yml --env-file .env up -d
   ```

3. `curl http://localhost:8080/health` ilə yoxlayın və sistemə daxil olun.

## 0.1.12-yə qayıtmaq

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

Hamı yenidən daxil olur. Ətraflı: [öz serverində quraşdırma](../../self-hosting.md#upgrading) (ingiliscə).

## Yeni

- **Qiymət yükləməsi üçün nümunə.** **Qiymətləri fayldan yükləmək** pəncərəsində **Nümunə (XLSX)** var. Nümunədə bugünkü qiymətlər var: yenilərini onların yerinə yazın. Server nümunəni hazırda verə bilməyəndə pəncərə səbəbini tətbiqin dilində yazır. Düymə üçün `catalog.read` və `reporting.export` lazımdır.
- **Ana səhifədə ilk günün siyahısı.** **Satışa hazırlıq** yeni şirkətin satışdan əvvəl nə etməli olduğunu göstərir: yeddi sətir, hər biri keçiddir. Sətir şirkətin məlumatına görə işarələnir. Bütün sətirlər hazır olanda və ya siyahını bağlayanda o itir. Üzv yalnız icazəsi olan işlərin sətirlərini görür. Kassir və yalnız bəzi mağazalarla məhdudlaşan üzv siyahını görmür.
- **Qaytarılacaq pul.** Ödəniş nağd qəbul ediləndə pəncərədə **Alınan pul** xanası var; altında qaytarılacaq məbləğ və ya nə qədər çatmadığı yazılır. Xana boş qala bilər. Ora yazılan nə saxlanılır, nə də göndərilir.
- **Lokal sınaq nüsxəsi e-poçt keçidinin harada olduğunu deyir.** `scripts/local-up.sh` ilə işə salınan və poçt serveri olmayan nüsxə indi qeydiyyatdan sonra, təsdiq məktubunu yenidən istəyəndən və “parolu unutdum” dedikdən sonra e-poçt göndərmədiyini yazır və keçidi jurnaldan çıxaran əmri göstərir. Poçt serveri olan quraşdırmada yeni heç nə görünmür.
- **Kassir üçün hazır rol.** Bundan sonra yaradılan şirkətdə altıncı rol var: **Kassir**. O satır, pul qəbul edir və qaytarır, müştəri əlavə edir, malı geri qəbul edir və mağaza kassasından ödənilən xərci yazır. Satış və pul hesabatlarını, maya dəyərini görmür, sənəd göndərmir, yerdəyişmə qəbul etmir və ödənişi ləğv edə bilmir. Anbar hesabatları menyuda qalır: **Anbar > Hesabatlar**. Mövcud şirkətlər dəyişmir. Hər hazır rolda indi nəyə icazə verdiyini deyən bir sətir var.
- **Adınız qeydiyyatda və dəvəti qəbul edərkən soruşulur.** “Adınız və soyadınız” xanası qeydiyyat səhifəsində və dəvətin qəbul edildiyi hər iki yerdə var. Bu ad sənədlərinizə yazılır, ona görə tətbiq ilk yükləməni və ya satışı dayandırıb onu soruşmur. Şirkətin sizə artıq verdiyi ad qalır. Dəvət səhifəsi şirkəti, e-poçt ünvanınızı və rolları göstərir.
- **Mal mədaxilini çap etmək olar.** Təsdiqlənmiş mədaxildə **Çap** düyməsi var: təchizatçı, anbar, sətirlər, təchizatçı və anbar üçün imza sətirləri (“Təhvil verdi (təchizatçı)”, “Qəbul etdi (anbar)”) olan A4 vərəqi. Qiymət, məbləğ və yekun yalnız maya dəyərini görə bilən üzv üçün çap olunur. Ləğv edilmiş mədaxildə **Ləğv edilib** yazılır və imza sətri olmur. Şərh çap olunmur.
- **Ödəniş üçün qəbz.** Qaimə üzrə, mağaza satışında və ya köhnə borc üçün pul qəbul etdikdən sonra **Ödəniş qeydə alındı.** sətri qalır, yanında **Qəbzi çap et** düyməsi var. **Ödəniş qəbzləri** ekranında ödənişi seçib yenidən çap etmək olar. Bir A4 vərəqində kəsilən iki nüsxə olur, biri alıcı, biri mağaza üçün: kim ödəyib, nə qədər, necə, hansı sənəd üzrə, qalıq borc və pulu kim qəbul edib, iki imza sətri ilə. Qəbzdə onun kassa çeki olmadığı yazılır. Bəzi anbarlarla məhdudlaşan üzvdə köhnə borcun qəbzində borcun tarixi və qalıq borc olmur. Qaytarılan pulun, ləğv əməliyyatının və ləğv edilmiş ödənişin qəbzi yoxdur.
- **İnventarizasiyada sayım vərəqi.** **Sayım vərəqi** anbarı soruşur və orada qalığı olan bütün malları adlarına görə A4 vərəqində çap edir: faktiki miqdar üçün boş xana, sayımın tarixi və saatı üçün sətir, sayan və yoxlayan üçün imza sətirləri. Sayım kordur: vərəqdə nə uçot üzrə miqdar, nə də maya dəyəri var. Heç nə yadda saxlanmır. Seriya ilə uçotu aparılan malın qalığı olan hər seriyası ayrıca sətirdir. Düymə üçün `catalog.read` lazımdır.

## Dəyişikliklər

- **Çap edilən qaimə və kredit qaiməsi yeni formadadır.** Hər mal bir sətirdir, hərflər 9 pt: vahid qiyməti, endirim və məbləğlər adın yanındadır; sətirlərin altında sətirlərin sayı və hər ölçü vahidi üzrə miqdar yazılır. Hər sənəddə, ƏDV ödəyicisininkində də, iki imza sətri var: “Təhvil verdi” və “Təhvil aldı”; son iki sətir yekun və imzalarla bir səhifədə qalır. Rəqəmlər və tarixlər şirkətin formatı ilə yazılır. Format yadda saxlanana qədər sənədin dilinə görə yazılır: alman sənədində 1.234,56 EUR və 27.12.2026. Şirkətin telefonu yazılıbsa, çap olunur; sənəd təsdiqlənəndəki telefonu saxlayır, ona görə bu versiyadan əvvəl təsdiqlənmiş sənəddə telefon olmur. PDF-i artıq hazırlanmış sənəd həmin PDF ilə qalır. Bax: [çap edilən sənəddə nə var](sales-documents.md#çap-edilmiş-sənəddə-nə-var).
- **Rədd edilmiş anbar sənədi qalığı çatmayan bütün məhsulları birdən göstərir:** məxaric, yerdəyişmə, inventarizasiya, təsdiqlənən qaimə və ilkin qalıq sənədinin ləğvi. Hər birində nə qədər olduğu və nə qədər istənildiyi yazılır. İnventarizasiya və ilkin qalıq sənədinin ləğvi yalnız məhsulları göstərir; qalanları hər məhsulun sətrini də göstərir. Qaimədə və sifarişdən qaimə yaradanda çatışmayan bütün sətirlər işarələnir. Siyahıdakı məhsula basanda onun miqdarına keçilir.
- **Rədd edilmiş mədaxil** daha sonrakı inventarizasiya və ya ilkin qalıqla artıq nəzərə alınmış **bütün sətirləri** göstərir, yalnız birincisini yox.
- **Tapılmayan məhsul onun sətrini, tapılmayan anbar onun xanasını göstərir.** Səhv anbar kodu və ya adı öz xanasının altında yazılır.
- **Qiymət sənədinin rədd edilmiş təsdiq ləğvi bu qiymətlərlə satılmış sətirləri göstərir,** sonra oxuya bildiyiniz təsdiqlənmiş qaimələri sətirləri ilə, və daha neçə sənəd olduğunu. Sətrə basanda ora keçilir.
- **İki yükləmə nə lazım olduğunu fayl seçməzdən əvvəl deyir.** İlkin qalıqlar: miqdarı olan hər sətirdə sıfırdan böyük maya dəyəri olmalıdır; bilmirsinizsə, mühasiblə razılaşın. Qiymətlər, ƏDV ödəyən şirkətdə: fayldakı qiymətlər ƏDV-sizdir, şirkətin standart dərəcəsi ilə nümunə göstərilir.
- **Yeni müştəri və ya təchizatçıda şirkətin ölkəsi yazılmış olur.** Onu dəyişmək olar. Şirkətin ölkəsi siyahıda yoxdursa, xana boş qalır.
- **Mədaxili təsdiqləməzdən əvvəlki sual,** mədaxili ləğv edə bilən üzv üçün indi deyir: sənədi dəyişmək olmayacaq; səhv olarsa, ləğv edib yenisini yazın.
- **Mal anbardan çıxdığı üçün ləğv edilə bilməyən mədaxil** anbarın adını deyir və malı əvvəlcə ora qaytarmağı yazır.
- **Təsdiqlənmiş qiymət sənədi** növbəti qiymət sənədinin yenidən qiymət verdiyi **məhsulun adını** göstərir.
- **Mağazanın pərakəndə alıcısını yaradan düymənin** adı **Alıcı yarat**-dır.
- **Qeydiyyat şirkətin ƏDV ödəyicisi olub-olmadığını soruşur,** əvvəlcədən heç nə seçilməyib. Ödəyici VÖEN yazmalıdır, Azərbaycan şirkəti isə 18 % əsas ƏDV dərəcəsi ilə başlayır. Ödəyici olmayan şirkətdə heç bir sənədə ƏDV əlavə olunmur. Ölkə və valyuta siyahılarında bütün ölkələr və valyutalar var; Azərbaycanca səhifədə adlar, serverdə olduqda, latın qrafikalı Azərbaycan dilindədir. Məhsul yalnız Azərbaycan, Polşa, Ukrayna və ya Almaniya şirkətində əlavə etmək olur. Mövcud şirkətlər dəyişmir.
- **Rədd edilmiş kredit-nota və ya sifarişdən rədd edilmiş satış bütün səhv sətirləri birdən göstərir:** mal, yazılmış və icazə verilən rəqəmlərlə. Başqa kredit-notanın qabaqladığı qaralama hansı notanın hansı sətri dəyişdiyini yazır. Tarixi çox erkən olan kredit-nota sonuncu təsdiqlənmiş notanı göstərir. Sifarişi silinməyə işarələməkdən imtina yalnız hələ yolda olan yerdəyişmələri göstərir.
- **Jurnal gündəlik yekunlar saxlayır.** Ekranda heç nə dəyişmir və hələ heç bir hesabat onları oxumur. Tətbiq onları işə düşəndən iki dəqiqə sonra və hər gecə jurnalla tutuşdurur; fərq `/health` cavabında `ledger_totals` adı ilə görünür. Bax: [journal day totals](../../self-hosting.md#journal-day-totals) (ingiliscə).
- **`scripts/local-up.sh` `--seed`, `--locale` və `--reset` üçün `-s`, `-l` və `-r` qəbul edir.** Terminalda lokal baza varsa, `--reset` əvvəlcə soruşur; `--yes` ilə soruşmur.
- **Telefonda yeni satışda işçi seçimi bir sətir tutur:** seçilmiş ad təsdiq düyməsinin yanındadır və tam siyahını açır.
- **Müştəri ödənişlərinin yüklənməsi daha az yaddaş istəyir.** Sətirlər və sütunlar dəyişməyib.
- **Mağaza ilk gündən satır.** Anbar üçün **Mağaza** növünü seçib yadda saxlayın: pərakəndə alıcısı işarəsiz yaradılır. Söndürülmüş alıcı söndürülü qalır. Artıq mağaza olan və alıcısı olmayan anbarda o özü yaranmır: onda işarəni qoyun və ya **Alıcı yarat** basın.
- **Mağazada borca satış borc kimi soruşulur.** Mağazanın adlı müştəriyə (pərakəndə alıcıya yox) yazılmış qaiməsini təsdiqləyəndə ödəniləsi məbləğ qalırsa, sual **Borca satış təsdiqlənsin?** olur və kimin nə qədər borclu qalacağını yazır. **Təsdiqlə və ödəniş qəbul et** qaiməni təsdiqləyir və ödəniş pəncərəsini açır; **Borc qalsın** həmin pəncərəni pul yazmadan bağlayır. Ödəniş qeyd etmək hüququ olmayan üzvə yalnız **Borca təsdiqlə** təklif olunur.

## Düzəlişlər

- **Çap edilən yerdəyişmədə maya dəyəri artıq görünmür.** Hər təsdiqlənmiş yerdəyişmədə **Çap** düyməsi var: göndərilən miqdarlar və iki imza sətri olan A4 vərəqi. Əvvəl açıq yerdəyişmədə Ctrl+P ekranın şəklini, maya dəyəri ilə birlikdə, çap edirdi.
- **Qaimə yüklənməsində yenə bütün qaimələr olur,** 99 999 sənədə qədər. 20 000 həddi götürülüb.
- **Yeni anbarda kod boş qala bilər:** nömrəni proqram verir. Şirkətdə anbar kodu qaydası söndürülübsə, kod tələb olunur və ekran bunu yazır.
- **Yeni qaimə pərakəndə alıcı yaratmağı yalnız mağazalar üçün təklif edir.** Əvvəl bir basış istənilən anbarı, əsas anbarı da, mağaza edirdi. Başqa anbardan piştaxtada satmaq üçün onun növünü **Mağaza** edin və ya alıcını **Anbar > Anbarlar** ekranında yaradın.
- **İlk girişdə** menyuya ilk basış səhifəni açır. Əvvəl proqramı yalnız yenidən yükləyib ana səhifəyə qaytara bilirdi.
- **Telefonda:** yeni qaimədə **Anbar** ayrıca sətirdədir; başqa anbarlardakı miqdarların vahidi yazılır; qiymət tarixçəsi kartında **Qüvvədədir** yazılır; sənəd siyahısı nömrəyə toxunmağı deyir; ödəniş pəncərəsinin iki düyməsi yan-yana qalır.
- **Yüklənməyən və ya müqayisə edilə bilməyən anbar qalıqları hesabatı,** server heç nə deməyəndə, "HTTP 500" əvəzinə serverin cavab vermədiyini yazır. Kod **Texniki təfərrüat** altında qalır.
- **Lokal quraşdırma sonrakı yeniləmələrdə qaimə PDF-lərini və loqonu saxlayır.** `scripts/local-down.sh -v` və `scripts/local-up.sh --reset` onları baza ilə birlikdə yenə silir.
- **Mədaxilin ləğvi jurnal böyüdükcə artıq yavaşlamır.**
- **Çap edilən hesabatda ümumi yekun bir dəfə, sonda yazılır.** Əvvəl hər səhifənin aşağısında dururdu və həmin səhifənin yekunu kimi oxunurdu. Kağızda yekunların qara zolağı yoxdur.
- **Mağaza xərci pəncərəsi niyə heç nə seçilmədiyini yazır.** Mağazalar üçün açıq xərc maddəsi yoxdursa, administratorun birini açmalı olduğunu deyir və **Yadda saxla** düyməsi söndürülür.
- **Seçilmiş anbarlarla məhdudlaşdırılan, lakin heç bir anbarı işarələnməyən dəvət ekrandan göndərilmir.** Əvvəl belə üzv bütün anbar siyahılarını boş görürdü.
- **Tapılmayan və ya söndürülmüş anbarla yeni inventarizasiya** anbar göstərilməklə, daxili nömrəsiz rədd edilir. Ekrandakı mətn dəyişməyib.

## Bələdçilər

- Yeni səhifə: [mağaza sahibinin bir həftəsi](owner-week.md), çap üçün bir səhifə.
- [ErpCore ilə ilk gün](first-day.md) yeni mağaza sahibini dayandıran dörd şey barədə əvvəlcədən xəbərdar edir: şirkətin ƏDV ödəyib-ödəmədiyi, mağazanın pərakəndə alıcısı, ƏDV-siz qiymətlər və ilkin qalıq üçün lazım olan maya dəyəri.
- [Ayın sonu](month-end.md#4-ayı-bağlayın) ayın necə bağlandığını və bağlanma tarixinin nələri dayandırdığını yazır.
- [On Windows](../../self-hosting.md#on-windows) (ingiliscə) yeni versiyanın necə götürüldüyünü və lokal nüsxənin e-poçt göndərmədiyini (keçid jurnalda olur) yazır.
- [Anbar sənədləri](stock-documents.md) və [satış sənədləri](sales-documents.md) çap edilən yerdəyişməni və qaiməni təsvir edir.

## Hələ hazır olmayanlar

- Nadir halda çox böyük bir hesabat yenə tətbiqi dayandıra bilər. Onda Docker onu yenidən işə salır.
- ErpCore fiskal çek vermir.
- 543 hesabı mühasibi gözləyir. Sahibkarın pulu, mühasib düzgün hesabı deyənə qədər, Azərbaycan və Ukrayna hesablar planında 002 hesabına yazılır.
- Almaniya və Polşa hesablar planları qaralamadır: hesabları həmin ölkənin mühasibi hələ təsdiqləməlidir.
- Köhnə borcları fayldan yükləmək olmur.
- Təchizatçı borcu və təchizatçıya ödəniş ƏDV ödəyicisi üçün hələ yoxdur.
- Köhnə borc, təchizatçıya ödəniş, pul köçürmə və mədaxil ləğvi ekranları real serverdə əl ilə tam yoxlanılmayıb. Əvvəlcə test şirkətində yoxlayın.
- Azərbaycanca, ukraynaca və polyakca mətnləri ana dili olan oxumayıb.
- ƏDV dərəcələri yalnız Azərbaycan, Polşa, Ukrayna və Almaniya üçün var. Başqa ölkənin şirkəti qeydiyyatdan keçə bilər, amma hələ məhsul əlavə edə bilməz.
- Hər valyutada pul iki onluq rəqəmlə saxlanılır.
