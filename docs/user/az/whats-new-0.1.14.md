# 0.1.14 versiyasında yeniliklər

**Yeniləməzdən əvvəl hər kassanın ilkin qalığını yazın.** 0.1.14-dən mağazalarla məhdudlaşdırılmış istifadəçi kassadan proqrama görə orada olandan çox nağd pul verə bilmir: xərc, alıcıya qaytarılan pul, sifariş avansının qaytarılması, köçürmə, təchizatçıya ödəniş, sahibkarın pulu. İlkin qalıq yazılmayıbsa, kassada pul olsa da, proqram imtina edə bilər. Bu, mövcud şirkətlərə də aiddir. Administrator: **Pul vəsaitləri > Başlanğıc pul və borclar**, **Başlanğıc tarixi** seçib **Yadda saxla**; sonra hər kassa üçün nağd pulu və **Hansı gündən** yazıb yanındakı **Yadda saxla** basın. Şirkətdə artıq yazılışlar varsa, **Başlanğıc tarixi** ilk yazılışdan, hər kassanın **Hansı gündən** tarixi isə həmin kassanın ilk nağd yazılışından gec olmamalıdır. Rəqəm bu gün kassada olan pul deyil, həmin günün əvvəlində olan puldur. Administrator, mühasib və mağaza ilə məhdudlaşdırılmamış istifadəçi dayandırılmır; kart və bank ödənişinə limit yoxdur. Həqiqi şirkətdə ilkin pul yazmazdan əvvəl `000` hesabına mühasibin təsdiqi lazımdır ([Kassa](tills.md#başlanğıc-pulu-yazmaq)).

**Avanslar: 543 hesabı hələ mühasibin cavabını gözləyir. Mühasib «düzdür» deməyincə real avans qəbul etməyin.**

0.1.14 versiyası 30 dekabr 2026-cı ildə buraxılıb. Tam siyahı [dəyişikliklər jurnalındadır](../../../CHANGELOG.md) (ingiliscə). 0.1.13-dən yeniləmə: aşağıda və [öz serverində quraşdırma](../../self-hosting.md#upgrading) səhifəsində (ingiliscə).

## Yeniləmədən əvvəl oxuyun

- **Əvvəlcə ehtiyat nüsxə çıxarın.** Yeni `.env` parametri yoxdur.
- **Verilənlər bazası dəyişir.** Yeniləmə bunu özü edir. Böyük bazada ilk işə salınma daha uzun çəkir: qaimələr cədvəli bir dəfə yenidən yazılır, məhsullar cədvəlinə sütunlar əlavə olunur (hər 50 000 məhsula təxminən 1 saniyə).
- **İki istifadəçinin e-poçtu eynidirsə,** yeniləmə dayanır; səbəbi `docker compose -f deploy/docker-compose.yml --env-file .env logs erpcore-migrate` göstərir.
- **Kassir rolu dəyişir, mövcud şirkətlərdə də.** Kassir müştəri əlavə edir (kredit limiti və qrupsuz), amma müştəri və təchizatçını dəyişə bilmir. Kimə lazımdırsa, **Satış**, **Satıcı-menecer**, **Mühasib** və ya **Administrator** rolunu verin.
- **Qaimənin malı anbardan qaimənin tarixi ilə çıxır.** Keçmiş tarix rədd edilə bilər. Bu gün gələn malı keçmiş tarixlə satmaq olmur: mədaxili malın gəldiyi günlə yazın.
- **`scripts/backup.sh` indi köhnə nüsxələri silir.** Nüsxəsi olan son 7 günün hamısı, sonra 4 həftənin və 12 ayın ən yenisi qalır. Əvvəlki versiyaların nüsxələri silinmir.
- **nginx işlədirsinizsə,** axtarışa yazılan adlar jurnala düşməsin deyə nümunədəki `log_format` və `access_log` sətirlərini özünüz köçürün ([nümunə](../../self-hosting.md#example-nginx-on-the-same-server), ingiliscə).
- **0.1.12 və ya daha köhnə versiyadan yeniləyirsinizsə,** əvvəlcə [0.1.13 versiyasında yeniliklər](whats-new-0.1.13.md) səhifəsini və onun göndərdiyi səhifələri oxuyun.
- **API istifadə edirsinizsə:** `payments.amount_format` indi `payments.date_invalid` adlanır (tarix səhv olanda). Kassada pul çatmayanda `409` `payments.till_not_enough` gəlir. Bir şirkətdə eyni vaxtda 8-dən çox fərqli tarix üçün **Əsas göstəricilər** hesablananda `503` `app.report_busy` gəlir. 500-dən çox sətri olan müştəri sifarişi `400` `sales.too_many_lines` alır.
- **0.1.14 üçün sınaqdan keçirilib:** beş illik məlumatı olan nüsxədə (255 000 qaimə, 50 000 məhsul) yeniləmə ErpCore-u təxminən 20 saniyə dayandırır; ondan əvvəl ehtiyat nüsxə onu təxminən 1,5 dəqiqə dayandırır. Köhnə məlumat dəyişməz qalır.
- **Yeniləmə gedərkən** açıq qalmış səhifə qısa müddət "Server bunu tamamlaya bilmədi. Yenidən cəhd edin; təkrarlanarsa dəstək xidmətinə müraciət edin." yaza bilər. Yeniləmə bitəndən sonra yenidən yoxlayın.

## 0.1.13-dən yeniləmə

Addımları ErpCore qovluğunda yerinə yetirin.

1. Ehtiyat nüsxə çıxarın. Skriptin göstərdiyi qovluğun adını saxlayın.

   ```sh
   scripts/backup.sh
   ```

2. Yeni versiyanı götürün, köhnəsi işləyərkən qurun, sonra keçin. Əvvəllər köhnə versiyaya qayıtmısınızsa, əvvəlcə `git checkout main` yazın.

   ```sh
   git pull        # teqdən quraşdırmısınızsa: git fetch --tags && git checkout v0.1.14
   APP_BUILD_ID=$(git rev-parse --short HEAD) docker compose -f deploy/docker-compose.yml --env-file .env build --pull
   docker compose -f deploy/docker-compose.yml --env-file .env up -d
   ```

3. `curl http://localhost:8080/health` ilə yoxlayın və sistemə daxil olun.

## 0.1.13-ə qayıtmaq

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

- **Mədaxili və yerdəyişməni yadda saxlayıb sonra təsdiqləmək olar:** **Yadda saxla** (Ctrl+S). Qaralama anbara yazılmır, jurnalın yuxarısında nömrəsiz durur, başqa cihazdan açmaq və silinməyə işarələmək olur. Mədaxilin tarixi saxlanmır: təsdiqləyəndə yenidən seçin. Qaralama saxlanıldığı **İşçi** ilə qalır, onu həmkarınız açanda da. Yeni mədaxildə cəmi yazdıqca görünür. Məxaricdə qaralama hələ yoxdur.
- **Müştərinin borcu bir məbləğlə.** Müştəri kartı bütün mağazalar və köhnə borclar üzrə nə qədər borclu olduğunu yazır. **Ödəniş al** ən köhnə sənəddən başlayaraq ödəyir. Borca satış təsdiqlənəndə müştərinin cəmi nə qədər borclu qalacağı yazılır. Pul bir neçə sənədi ödəyibsə, bir qəbz çıxır: bütün məbləğ, ödənilən sənədlər və qalan borc. Bax: [bütün borcu bir məbləğlə almaq](old-debts.md#müştərinin-bütün-borcunu-bir-məbləğlə-almaq).
- **E-poçtu olmayan işçi.** **İstifadəçilər və rollar** ekranında **Yeni işçi**: proqram istifadəçi adı və ilk şifrə verir. Şifrə bir dəfə göstərilir, 7 gün keçərlidir, çap etmək olur. İşçi girişdə öz şifrəsini qoyur. Bax: [işçilər](invitations.md#e-poçtu-olmayan-işçilər).
- **Təkrar artikul barədə xəbərdarlıq.** Proqram eyni artikullu məhsulu göstərir və yadda saxlamazdan əvvəl soruşur. **Artikul təkrarlanmasın** ayarı təkrarı tamam qadağan edir; əvvəlcə söndürülüdür.
- **Mağazaların bu günü:** hər mağazanın bu günkü satışı və aldığı pul, **Əsas** ekranının yuxarısında **Bu gün** başlığı ilə və **Əsas göstəricilər**-də **Bu gün mağazalar üzrə** başlığı ilə (satış hesabatı və ödənişlərə baxmaq hüququ olanlara; **Əsas** ekranında yalnız mağaza ilə məhdudlaşmayanlara).
- **Kassirin öz ilk ekranı:** daxil olanda **Əsas** açılır, üç böyük düymə ilə: **Sat**, **Ödəniş al**, **Günün yekunu** (satış yaza bilən və satış hesabatı olmayan istifadəçiyə). Bax: [kassirin ekranı](navigation.md#kassirin-əsas-ekranı).
- **Günün yekununu çap etmək olar:** **Çap** düyməsi, hər kassa üçün bir A4.
- **Müştəri silinməsini istəyəndə nə etməli:** [addımlar](partners.md#müştəri-məlumatlarının-silinməsini-istəyəndə).

## Dəyişikliklər

- **Satış menyusunda ayrıca "Günün yekunu" sətri var,** "Ödəniş qəbzləri"ndən sonra (ödənişlərə baxa bilənlər üçün).
- **Malı seçəndə qiymət və qalıq görünür:** qaimə və müştəri sifarişində alıcının ödədiyi qiymət (ƏDV ödəyicisində ƏDV ilə) və sənədin anbarındakı qalıq; məhsul siyahısında qiymət və öz mağazanızın qalığı. ƏDV ödəyicisində sətirdəki qiymət əvvəlki kimi ƏDV-sizdir, altında ƏDV ilə qiymət yazılır.
- **Telefonda sənədin aşağı zolağı alçaqdır:** iki sətir (yekun və sətir sayı; işçi və düymələr). Yazdığınız xana zolağın üstünə qalxır. Anbar sənədinin izahları **Doldurma qaydaları** altında yığılıb.
- **Mağaza ilə məhdudlaşan istifadəçi öz mağazasının günün yekununu görür:** kassada nə olmalıdır və nə satılıb, ödənilməyib. Satış siyahısında **Ödəniş** sütunu var.
- **Yeni şirkətdə Kassir xərc yazmır.** Kimə icazə verirsinizsə, **Mağaza xərci** rolunu da işarələyin. Mövcud şirkətlərdə xərc hüququ dəyişmir.
- **Yeni şirkətdə** nəqliyyat, kommunal və digər xərc maddələri mağazalar üçün açıqdır; icarə və əmək haqqı bağlıdır.
- **ƏDV ödəməyən şirkətdə** qiymət sütunu **Vahidin qiyməti (ödədiyiniz)** adlanır.
- **İnventarizasiya:** **Anbardakı bütün malları əlavə et** düyməsi var. Boş sətir sayılmır, `0` "rəfdə yoxdur" deməkdir. Təsdiqləməzdən əvvəl fərqlər göstərilir. Bir sayımda ən çox 500 sətir.
- **Qaytarma:** kredit qaiməsi yadda saxlanmazdan əvvəl məbləği göstərir, təsdiqləndikdən sonra **Pulu qaytar** təklif edir və ya borcun azaldığını yazır.
- **Axtarış** adı Azərbaycan hərfləri olmadan yazanda da tapır: "sefeq" yazın, "Şəfəq" çıxır.
- **Mədaxil jurnalında** təchizatçı və ƏDV-siz məbləğ görünür (maya dəyərini görən istifadəçiyə).
- **Anbar kartı** başqa kartlar kimi işləyir: **Yadda saxla və bağla**, **Yadda saxla**, **Bağla**.
- **Müştəri sifarişində ən çox 500 sətir,** qaimədəki kimi. Əvvəl saxlanmış daha uzun sifarişi oxumaq, silmək və hissə-hissə qaiməyə çevirmək olur.
- **Daha sürətli:** Əsas göstəricilər, anbar qalığı hesabatı, debitor borcları hesabatı, pul siyahıları və məhsul axtarışı.

## Düzəlişlər

- **Həddən artıq daxil olma cəhdindən sonra brauzer xam ingiliscə məlumat əvəzinə sonra yenidən yoxlamağı deyən səhifə göstərir;** səhifədə **Daxil olma səhifəsinə qayıt** keçidi var.
- **Qaytarma və qiymət endirimi qaimələrinin çapında son ödəniş tarixi göstərilmir.** Əvvəl çap olunmuş sənədin saxlanmış nüsxəsi dəyişmir.
- **Satışda kiçik maneələr aradan qaldırılıb:** yeni açılan ödəniş pəncərəsində **Enter** yadda saxlayır; pərakəndə alıcılı yeni satışda (geniş ekranda) kursor mal xanasındadır; nağd satışdan sonra qaytarılacaq pul və qəbz düyməsi siz bağlayana qədər qalır; debitor borcları hesabatında müştərinin adı kartını açır. **İstifadəçilər və rollar** ekranında ən aşağı qiyməti olmayan və ya bütün anbarlarda işləyən (köhnə tarixlə sənəd yaza bilən) satıcı işarələnir.
- **Yeni satışda mal sətri sürüşdürmədən görünür:** 1280×720 kompüter ekranında və telefonda.
- **Mal çatmayanda bunu pul pəncərəsindən əvvəl deyir,** məhsul-məhsul. Mal çatmayanda tarix də təsdiqləməyə imkan vermirsə (bağlı dövr, bu gündən sonrakı gün, mağaza və ya qiymət limiti olan istifadəçi üçün əvvəlki gün), birinci tarix deyilir. Satış və kredit qaiməsi siyahılarının yekunu yalnız təsdiqlənmiş sənədləri sayır.
- **Təhlükəsizlik:** mağaza ilə məhdudlaşan istifadəçi günün yekununda başqa mağazanın sifariş nömrəsini və müştərisini artıq görmür.
- **Söndürülmüş müştəriyə** qaralama satış təsdiqlənmir.
- **Rədd cavabları aydındır:** səhv köhnə borc sətirləri, qiymət limiti olan sətirlər və aktiv olmayan məhsullu sətirlər birdən göstərilir; istifadə olunan kodun və ya VÖEN-in kimdə olduğu yazılır (yalnız həmin yazıları görməyə icazəsi olana); qiymət və ilkin qalıq faylında rədd edilmiş xananın mətni yazılır; ilkin qalıqda malı tərpətmiş sənədlər adlanır.
- **Mesajlar proqramın dilində:** kəsilən əlaqə, çatışmayan icazə, ayarlarda, hesablar planında və Studio-da rədd edilən yadda saxlama artıq serverin və ya brauzerin ingiliscə mətni ilə göstərilmir. Daha on dörd imtina proqramın dilində yazılır və nə etməli olduğunuzu deyir: məsələn, yazı tapılmayanda, eyni vaxtda başqası dəyişiklik edəndə, şərh çox uzun olanda və ya ödəniş tarixi sənədin tarixindən əvvəl olanda. Proqramda hələ cümləsi olmayan bəzi mesajlar kodu ilə birlikdə ingiliscə qalır.
- **Ödəniş məbləği** ikidən çox onluq rəqəmlə yazılanda mesaj yalnız məbləğdən danışır; tapılmayan qiymət növü barədə imtina proqramın dilindədir; **Məhsul üzrə satış** və **Məhsul üzrə gəlir** hesabatları "HTTP 500" əvəzinə serverin cavab vermədiyini yazır.
- **Rəqəm və seçim xanaları:** yarımçıq yazılan rəqəm qalır, **Enter** seçilmiş sətri götürür, pəncərə içindəki siyahılar düzgün açılır.
- **Çap:** yeni mədaxil və yerdəyişmədə **Təsdiqlə** basan kimi **Çap** (və Ctrl+P) işləyir.
- **Kassirin kiçik maneələri:** ƏDV ödəməyən şirkətdə məhsul siyahısında ƏDV dərəcəsi göstərilmir (məhsul kartında və ixracda qalır). Kompüterdə kursor növbəti yazılacaq yerdə gözləyir: məhsul siyahısı açılanda axtarışda, xərc pəncərəsində birinci maddədə, pərakəndə alıcıya nağd satışın pul pəncərəsində isə **Alınan pul** xanasında. Kassirin ekranından borc ödənişi aldıqdan sonra bildirişi **Enter** bağlayır. Qaytarma **Çap: Qaytarma** ilə, qiymət endirimi **Çap: Kredit qaiməsi** ilə çap olunur.
- **Telefonda məhsul seçimi:** məhsul xanasının altındakı siyahıda ad ayrıca sətirdə bütöv yazılır, sonra kod, vahid və qiymət, sonra qalıq. Əvvəl ad hər sətirdə bir hərf dura bilirdi, qalıq isə ekrandan kənarda qalırdı. Seçim pəncərəsində qiymət və qalıq adın altındadır.

## Bələdçilər

- [Müştərinin bütün borcunu bir məbləğlə almaq](old-debts.md#müştərinin-bütün-borcunu-bir-məbləğlə-almaq).
- [E-poçtu olmayan işçilər](invitations.md#e-poçtu-olmayan-işçilər).
- [Kassirin Əsas ekranı](navigation.md#kassirin-əsas-ekranı).
- [Müştəri məlumatlarının silinməsini istəyəndə](partners.md#müştəri-məlumatlarının-silinməsini-istəyəndə).
- [Kassa: başlanğıc pulu yazmaq](tills.md#başlanğıc-pulu-yazmaq).
- [Öz serverində quraşdırma](../../self-hosting.md) (ingiliscə): e-poçtu olmayan işçilər, köhnə nüsxələrin silinməsi, yeniləmə alınmayanda nə etməli, nginx jurnalı.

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
