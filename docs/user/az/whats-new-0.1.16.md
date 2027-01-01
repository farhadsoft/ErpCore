# 0.1.16 versiyasında yeniliklər

**Avanslar: 543 hesabı hələ mühasibin cavabını gözləyir. Mühasib «düzdür» deməyincə real avans qəbul etməyin.**

**Köhnə borclar və ilkin qalıq 000 hesabı ilə yazılır, bu hesab da mühasibin cavabını gözləyir. Mühasib təsdiq etməyincə şirkətin real rəqəmlərini yükləməyin.**

0.1.16 versiyası 31 dekabr 2026-cı ildə buraxılıb. Tam siyahı [dəyişikliklər jurnalındadır](../../../CHANGELOG.md) (ingiliscə). 0.1.15-dən yeniləmə: aşağıda və [öz serverində quraşdırma](../../self-hosting.md#upgrading) səhifəsində (ingiliscə).

## Yeniləmədən əvvəl oxuyun

- **Əvvəlcə ehtiyat nüsxə çıxarın.** Yeni `.env` parametri yoxdur.
- **Verilənlər bazası dəyişir.** Yeniləmə bunu özü edir: kassa sayımları üçün cədvəllər əlavə olunur.
- **0.1.14 və ya daha köhnə versiyadan yeniləyirsinizsə,** [0.1.15 versiyasında yeniliklər](whats-new-0.1.15.md) səhifəsini də oxuyun, ən əvvəl **Qiymət redaktoru** rolu barədə.
- **Yeniləmə gedərkən** açıq qalmış səhifə qısa müddət "Server bunu tamamlaya bilmədi. Yenidən cəhd edin; təkrarlanarsa dəstək xidmətinə müraciət edin." yaza bilər. Yeniləmə bitəndən sonra yenidən yoxlayın.

## 0.1.15-dən yeniləmə

Addımları ErpCore qovluğunda yerinə yetirin.

1. Ehtiyat nüsxə çıxarın. Skriptin göstərdiyi qovluğun adını saxlayın.

   ```sh
   scripts/backup.sh
   ```

2. Yeni versiyanı götürün, köhnəsi işləyərkən qurun, sonra keçin. Əvvəllər köhnə versiyaya qayıtmısınızsa, əvvəlcə `git checkout main` yazın.

   ```sh
   git pull        # teqdən quraşdırmısınızsa: git fetch --tags && git checkout v0.1.16
   APP_BUILD_ID=$(git rev-parse --short HEAD) docker compose -f deploy/docker-compose.yml --env-file .env build --pull
   docker compose -f deploy/docker-compose.yml --env-file .env up -d
   ```

3. `curl http://localhost:8080/health` ilə yoxlayın və sistemə daxil olun.

## 0.1.15-ə qayıtmaq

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

**Əks proksi arxasındasınızsa, şəbəkə aralığını yenidən yazın.** `down -v` Docker şəbəkəsini də silir və Docker yenisinə başqa aralıq verə bilər. Onda `/health` yaşıl qalsa da, sistemə daxil olmaq rədd edilir. Aralığı oxuyun:

```sh
docker network inspect deploy_default -f '{{(index .IPAM.Config 0).Subnet}}'
```

Onu `.env` faylında (bərpanın qaytardığı faylda) `FORWARDED_KNOWN_NETWORK` dəyərinə yazın, `docker compose -f deploy/docker-compose.yml --env-file .env up -d` işlədin və daxil olun.

- Hamı yenidən daxil olur.
- `--set-aside` əvvəlcə `.env`, `certs`, `data/files` və `plugins`-i `.before-restore-<vaxt>` adlı nüsxələrə çevirir, heç nə silinmir. Bu nüsxələrdə sirlər və şirkət faylları var: onları commit etməyin, lazım olmayanda silin.
- Qovluq nüsxənin versiyasında deyilsə, bərpa skripti heç nəyi dəyişmədən dayanır. Proqramı həmin qovluqdan yığır.
- Ətraflı (ingiliscə): [Restore](../../self-hosting.md#restore).

## Yeni

- **Kassanı saymaq.** **Kassanı say** düyməsi ödəniş qəbul etmək hüququ (`payments.write`) olan hər kəs üçün **Günün yekunu**ndadır (**Satış > Günün yekunu**, mağazanı seçin, bu gün üçün). Ödənilən pulları da görə bilən (`payments.out`: hazır rollardan Admin və Mühasib) onu **Pul vəsaitləri > Kassa** ekranında da tapır. Saydığınız məbləği yazıb **Müqayisə et** basın: **Əskik**, **Artıq** və ya **Düz gəldi** görünür. Sayım pəncərəsi ondan əvvəl proqramın rəqəmini göstərmir. Pul yerindən tərpənmir və jurnala heç nə yazılmır. Fərqin səbəbini yalnız sayan adam, bir dəfə yazır. **Sayımlar** əvvəlki sayımları göstərir.
- **Köhnə borcları fayldan yükləmək.** **Pul vəsaitləri > Başlanğıc pul və borclar** müştərilərin sizə və sizin təchizatçılara olan köhnə borclarını ən çoxu 2 000 sətirlik Excel və ya CSV faylından yükləyir. Fayl dərhal yoxlanılır və hər səhv sətirdə nə etməli olduğunuz yazılır. **Yüklə** ya bütün borcları yazır, ya da heç birini, sonra sayını və cəmini göstərir: cəmi köhnə proqramdakı ilə tutuşdurun. Sənəd nömrəsi və tarixi olmayan müştəri sətri müştərinin bütün borcudur. Hər təchizatçıya bir borc yazılır: sətirləri toplanır, sənəd nömrələri və tarixləri saxlanmır.
- **İlkin qalıq üçün doldurulmuş şablon.** **Anbar > Sənədlər > İlkin qalıqlar > Fayldan yüklə** bölməsində **Doldurulmuş şablonu endir** növü Mal olan hər aktiv məhsul üçün bir sətri olan fayl verir (xidmətlər və silinməyə işarələnmiş məhsullar daxil deyil): anbar kodu, məhsul kodu, adı və vahidi yazılıb, maya dəyəri isə məlumdursa və onu görməyə icazəniz varsa. Siz miqdarı və boş qalan maya dəyərini yazırsınız. 2 000-dən çox məhsul bir neçə fayla bölünür. Aktiv anbar yoxdursa, səhifə bir basışla **Əsas anbar** (mağaza) yaradır.
- **Başqa proqramın faylı dəyişdirilmədən yüklənir.** Məhsullar, müştərilər, qiymətlər və ilkin qalıq üçün: sütun adı tanınmayanda cədvəl hər sütunun hansı sahə olduğunu soruşur, və ya **Yüklənmir** seçilir. Məhsul və müştəri faylında tanınmayan sözün (məsələn, vahidin) nə demək olduğunu da göstərə bilərsiniz. Anbar sütunu olmayan ilkin qalıq faylı ekranda seçilmiş bir anbara yazılır.
- **Alıcı pulun yalnız bir hissəsini ödəyir: müştərini ödəniş pəncərəsindən seçin.** İmtina mətninin altında **Müştərini seç** basın, müştərini seçin və ya **Yarat**, **Borc qalacaq** sətrini yoxlayın və **Təsdiqlə və ödənişi qeyd et** basın.

## Dəyişikliklər

- **Başqa proqramların sütun adları və qısa vahidlər oxunur** ("Malın kodu", "Adı", "Ölçü vahidi", "Alıcı", "Qalıq"; "əd", "kq", "lt", "m2"). Tanınmayan vahid rədd edilir, xanada nə yazıldığı və nə yazıla biləcəyi göstərilir. Qiymət, borc və ya barkod sütunu təxmin edilmir.
- **Excel faylındakı rəqəmlər kod və VÖEN kimi oxunur:** köhnə borc, qiymət və ilkin qalıq fayllarında. Əvvəlindəki sıfırları itirmiş VÖEN yenə tapılır. Sıfırlarını itirmiş məhsul kodu olan qiymət və ya ilkin qalıq sətri yüklənmir, səbəbdə hansı kod ola biləcəyi yazılır. Yeni məhsul və müştəri yükləyəndə belə kod və ya VÖEN yenə rədd edilir.
- **Telefonda borcu olan müştərinin kartı borcla açılır,** aşağıda **Ödəniş al** və **Bağla**, nömrə yazılıbsa adın yanında **Zəng et** durur.
- **Telefonda doldurulmuş satış sətri bir sıradır.** Toxunanda açılır, **✕** silir, **Geri qaytar** onu qaytarır, **+ Mal əlavə et** növbətisini əlavə edir.
- **Qalığı çatmayan satışda bu, hər belə sətrin altında yazılır,** **Miqdarı … et** və **Sətri sil** düymələri ilə.
- **Pul pəncərəsi yalnız çatmayanı deyir** və kursoru ora qoyur. Sifarişdən satış qaiməsi yaradanda yalnız çatmayan anbar və ya tarix soruşulur. Mədaxil, məxaric, yerdəyişmə və inventarizasiyada boş xanalı hər sətir məhsulu ilə sadalanır.
- **Dövriyyə-qalıq cədvəli, kassa siyahısı və hesabatlardakı jurnal rəqəmləri gündəlik yekunlardan oxunur,** ona görə illər keçdikcə də tez açılır. Son yoxlama yekunları jurnalla bərabər tapmayıbsa və proqram yeni işə düşübsə, əvvəlki kimi jurnal oxunur.
- **Təsdiq və şifrə bərpası məktubları səhifə cavab verdikdən sonra göndərilir.** Zəif poçt serveri artıq səhifəni ləngitmir və qeydiyyatı pozmur; məktub gəlməsə, yenidən istəyin. Hansı məktubun göndərilmədiyi tətbiqin jurnalında (log) yazılır.
- **Dəvətin rolları yadda saxlanan anda yoxlanılır,** şirkət adında sətir keçidi və ya başqa gizli simvol isə şirkət redaktə ediləndə rədd edilir.

## Düzəlişlər

- **Yeni şirkətdə ilk jurnal yazılışı gedərkən təchizatçıya borc artıq bir anlıq rədd edilmir.** Heç nə səhv yazılmırdı.

## Təhlükəsizlik

- **Ortaq kompüterdə yeni giriş əvvəlkini əvəz edir:** daxil olmaq və ya dəvəti qəbul etmək həmin brauzerdə başqa hesabı çıxarır.
- **Şifrə bərpası ilə eyni anda edilən şirkət dəyişmə rədd edilir.** Əvvəl 15 dəqiqəyə qədər yaşayan sessiya qala bilərdi. Ekran səhifəni yeniləməyi deyir.

## Bələdçilər

- [Kassanı saymaq](tills.md#kassanı-saymaq).
- [Borcları fayldan yükləmək](old-debts.md#borcları-fayldan-yükləmək) və [təchizatçılara ilkin borclar](supplier-payments.md#təchizatçılara-ilkin-borclar).
- [İlkin qalığı fayldan yükləmək](opening-stock.md#fayldan-yükləmək).
- [Hansı sütun nədir](products.md#hansı-sütun-nədir).
- [Piştaxta satışı](counter-sale.md).

## Hələ hazır olmayanlar

- Nadir halda çox böyük bir hesabat yenə tətbiqi dayandıra bilər. Onda Docker onu yenidən işə salır.
- ErpCore fiskal çek vermir.
- Sahibkarın pulu, mühasib düzgün hesabı deyənə qədər, Azərbaycan və Ukrayna hesablar planında 002 hesabına yazılır.
- Almaniya və Polşa hesablar planları qaralamadır.
- Təchizatçı borcu və təchizatçıya ödəniş ƏDV ödəyicisi üçün hələ yoxdur. Müştərilərin köhnə borclarını yalnız Azərbaycan və ya Ukraynada ƏDV ödəməyən şirkət yazır; ilkin qalıq da yalnız Azərbaycan və ya Ukraynada yazılır.
- Köhnə borc, təchizatçıya ödəniş, pul köçürmə və mədaxil ləğvi ekranlarını, eləcə də yeni fayl yükləmələrini əvvəlcə test şirkətində yoxlayın.
- Köhnə borc faylında mətn kimi yazılmış, bir nöqtə və ya vergüldən sonra üç rəqəmi olan məbləğ rədd edilir. İlkin qalıq faylında belə maya dəyəri hələ rədd edilmir: "1,250" 1,25 kimi oxunur, qiymət faylında "1.250" də belə. 1250 yazın və "Yüklə" basmazdan əvvəl yoxlamadakı maya dəyərlərini və qiymətləri tutuşdurun.
- Azərbaycanca, ukraynaca və polyakca mətnləri ana dili olan oxumayıb.
- ƏDV dərəcələri yalnız Azərbaycan, Polşa, Ukrayna və Almaniya üçün var.
- Pul hər valyutada iki onluq rəqəmlə saxlanılır.
