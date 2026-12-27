# 0.1.12 versiyasında yeniliklər

**Avanslar: əvvəlcədən qəbul edilən pulun yazıldığı 543 hesabı hələ mühasibin cavabını gözləyir. Mühasib «düzdür» deməyincə real avans qəbul etməyin.**

0.1.12 versiyası 27 dekabr 2026-cı ildə buraxılıb. Tam siyahı [dəyişikliklər jurnalındadır](../../../CHANGELOG.md) (ingiliscə). 0.1.11-dən yeniləmə: aşağıda və [öz serverində quraşdırma](../../self-hosting.md#upgrading) səhifəsində (ingiliscə).

## Yeniləmədən əvvəl oxuyun

- **Verilənlər bazası dəyişir.** Yeniləmə qiymət tarixçəsi üçün bir cədvəl əlavə edir, onu məhsul kartlarındakı qiymətlərlə doldurur. Dəyişikliyi özü tətbiq edir. Əvvəlcə ehtiyat nüsxə çıxarın.
- **Yeniləmə ödənişlər cədvəlinə bir indeks də əlavə edir** (`ix_payments_tenant_date`) ki, ödəniş qəbzləri səhifə-səhifə oxunsun. Bunu özü edir, sizdən heç nə tələb olunmur.
- **0.1.10 və ya daha köhnə versiyadan yeniləyirsinizsə,** əvvəlcə [0.1.11 versiyasında yeniliklər](whats-new-0.1.11.md) səhifəsini və onun göndərdiyi səhifələri oxuyun.
- **PostgreSQL daha çox paylaşılan yaddaş alır:** 64 MB əvəzinə 256 MB. Bunu yeni `deploy/docker-compose.yml` təyin edir və verilənlər bazası konteyneri yenidən yaradılır. Məlumatınız qalır. Öz compose faylınız varsa, onun `postgres` xidmətinə `shm_size: 256mb` əlavə edin.
- **Təsdiqlənmiş qiymət artıq əvəz olunmur.** Təsdiqlənmiş qiymət sənədi eyni məhsul, qiymət növü və tarix üçün qiymət yazıbsa, başqa sənəd və ya məhsul kartı onu yenidən yaza bilməz. Dəyişmək üçün əvvəlcə həmin sənədin təsdiqini ləğv edin.
- **Axtarış API-sindən sizin proqramınız istifadə edirsə** (`GET /api/search`): sənəd nəticəsi indi `kind`, `id`, `number`, `date`, `name`, `reference` sahələrindən ibarətdir. Əvvəl `issueDate`, `customerId`, `buyerName` idi. `documents` daha çox sənəd növü saxlayır, `more` isə beşdən çox nəticəsi olan növləri göstərir.
- **Qaimələri sizin proqramınız təsdiqləyirsə:** mağazanın pərakəndə alıcısına yazılmış qaimə üçün eyni sorğuda tam ödəniş (`payment`: `method`, `amount` və istəsəniz `date`) və `payments.write` hüququ lazımdır. Məbləğ sifarişdə artıq saxlanan puldan sonra qalandır; heç nə qalmayıbsa, ödəniş göndərməyin. Qaimə alıcının öz mağazasından olmalıdır. Ödənişsiz sorğu rədd edilir. Belə qaiməyə sonradan yazılan ödəniş qalan borcun hamısı olmalıdır. Pərakəndə alıcıya köhnə borc yazmaq olmur. Başqa müştərilərin qaimələri əvvəlki kimi işləyir.
- **Hesabatları və ya yükləmələri sizin proqramınız oxuyursa:** böyük olanlar indi bir-bir hazırlanır. Proqram `Retry-After` ilə `503` `app.report_busy` (sonra yenidən cəhd edin) və ya `503` `app.report_too_large` (daha qısa dövr istəyin və ya filtr əlavə edin) ala bilər. 20 000-dən çox sənədi olan qaimə siyahısı yükləməsi `413` `sales.invoice_export_too_large` alır.

## 0.1.11-dən yeniləmə

Addımları ErpCore qovluğunda yerinə yetirin. Yeni `.env` parametri yoxdur.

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

## 0.1.11-ə qayıtmaq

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

- **Piştaxta satışı.** Mağaza öz «pərakəndə alıcı»sına satır və pulu bir addımda qəbul edir. Yeni qaimədə mağazanın anbarını seçəndə pərakəndə alıcı özü yazılır. Qaimədə və ya siyahıda **Təsdiqlə** ödəniş pəncərəsini açır. Qaimə, anbar hərəkəti və ödəniş birlikdə saxlanır, ya da heç biri saxlanmır. Administrator pərakəndə alıcını **Anbar > Anbarlar** ekranında **Yarat** ilə, anbar formasında və ya yeni qaimədə yaradır. ErpCore fiskal çek vermir. Bax [piştaxta satışı](counter-sale.md).
- **Ödənilməmiş pərakəndə satış işarələnir.** Pərakəndə satışın ödənişi əks yazılışla ləğv edilsə, qaimə ödənilmədiyini göstərir və **Ödəniş qəbul et** düyməsi olur. **Debitor borcları** hesabatında alıcının sətri **Ödənilməmiş pərakəndə satış** kimi işarələnir. Ləğv pəncərəsi əvvəlcədən xəbərdarlıq edir.
- **Ödənilməmiş pərakəndə satışlar sayılır.** **Debitor borcları** hesabatı və **Günün yekunu** neçə pərakəndə satışın ödənilmədiyini, ümumi məbləği və hər qaimənin nömrəsini göstərir, hansı tarix seçilsə də. **Günün yekunu**nda kassa seçiləndə onun mağazasının satışları qalır. Sətir ödənişləri oxuya bilən və bəzi mağazalarla məhdudlaşdırılmamış üzvlərə görünür. API-də `GET /api/payments/unpaid-retail` eyni məlumatı verir.
- **Qalığı göstər.** Sənəddə məhsul seçdiyiniz yerdə **Qalığı göstər** işarəsini qoyun: sənədin anbarındakı qalıq görünür. Sətirdəki düymə başqa anbarları göstərir. Yalnız miqdar. `inventory.read` lazımdır. Bax [satış sənədləri](sales-documents.md).
- **Məhsul kartında qiymət tarixçəsi:** məhsula verilmiş hər qiymət, vaxtı, şəxs və bu gün qüvvədə olan qiymət. Yeniləmədən əvvəl kartda yazılmış qiymətlərdə vaxt və şəxs yoxdur və hər başlama tarixi üzrə yalnız sonuncusu bilinir. Bax [qiymət tarixçəsi](set-prices.md#qiymət-tarixçəsi).
- **Qiymət xəbərdarlıqları.** Qiymət sənədini təsdiqləməzdən əvvəl ErpCore maya dəyərindən aşağı qiymət (yalnız maya dəyərini görə bilənlərə) və satış qiymətindən baha topdan qiymət barədə xəbərdar edir. Xəbərdarlıq heç nəyi dayandırmır.

## Dəyişikliklər

- **Qalıq çatmadığına görə rədd edilmiş satış hansı satış olduğunu deyir:** qaralamanın tarixi, müştərisi və anbarı, qaimədə və siyahıda.
- **Enter işarələnmiş sətri seçir** (məhsul, müştəri, anbar və ya hesab xanasında). Adını və ya kodunu tam yazdığınız sətir işarələnir, yoxdursa birinci sətir. Tab əvvəlki kimi işləyir.
- **Sənədlər və kartlar öz pəncərəsində açılır.** Qaimələr, qaytarma sənədləri, müştəri sifarişləri, anbar sənədləri, qiymət sənədləri, təchizatçıya borc (**Kimə borcluyuq**-dan) və müştəri, təchizatçı və məhsul kartları ayrıca vərəqdə açılır. Siyahı qoyduğunuz kimi qalır. Eyni anda bir neçə yeni sənəd və kart açıq ola bilər. Pəncərəsində yadda saxlanmamış dəyişiklik olan sənədi siyahı təsdiqləmir və silinməyə işarələmir. Bax [naviqasiya](navigation.md).
- **Axtarış daha çox şey tapır.** Menyu bəndlərini adına görə təklif edir. Müştəri sifarişlərini, qaimələri və qaytarma sənədlərini nömrəyə və ya müştəri adına görə, digər sənədləri nömrəyə görə tapır (mədaxili təchizatçı adına və təchizatçının sənəd nömrəsinə görə də). Menyu adlarında Azərbaycan hərfləri işarəsiz yazıla bilər. Hər növ sizin hüquqlarınıza uyğundur və məbləğ göstərmir.
- **Telefonda** sənəd sətrindəki məhsul xanasına toxunmaq tam ekran siyahı açır.
- **Rədd edilmiş qiymət sənədi bütün səhvləri birdən göstərir:** sətir, məhsul, qiymət növü və nə etmək lazım olduğu. Sətrə basanda onun xanasına keçilir. **Təsdiqlə** əvvəlcə qaralamanı yadda saxlayır. **% ilə dəyiş** hesablaya bilmədiyi bütün qiymətləri sadalayır. Təsdiqi ləğv etmək mümkün olmadıqda mesaj sətri və ya qaiməni və nə etmək lazım olduğunu deyir.
- **Təsdiqlənmiş qiymət sənədindən** eyni məhsula qiymət verən növbəti sənədə keçmək olur.
- **Bir aktiv anbarı olan şirkətdə** yeni qaimədə anbar özü yazılır.
- **Rədd edilmiş piştaxta satışı** hansı qaimə, müştəri və ya anbardan söhbət getdiyini deyir.
- **Ana səhifə, satış hesabatları, Məhsul üzrə satış və kassaların siyahısı daha tez açılır.** Rəqəmlər eynidir.
- **Böyük kataloqda məhsulu seçmək və axtarmaq daha tezdir.** Eyni məhsullar tapılır.
- **Satış > Ödəniş qəbzləri** və **Pul vəsaitləri > Təchizatçılara ödənişlər** hər dəfə 50 sətir göstərir, ən yenisi əvvəldə; növbəti səhifəyə oxlarla keçilir. **Ödəniş qəbzləri**ndə sətri ləğv etdikdən sonra siyahı yenidən ən yeni sətirlərdən başlayır. API-də `GET /api/payments/payments` və `GET /api/payments/supplier-payments` `limit` (1-500) və `cursor` qəbul edir və `Next-Cursor` başlığı ilə cavab verir. `limit` olmadan əvvəlki kimi bütün sətirləri qaytarır.
- **İmtina mesajları nəyin səhv olduğunu və nəyə icazə verildiyini deyir:**
  - Müştəri sifarişi bütün səhv miqdarları, qiymətləri, endirimləri və istifadədən çıxarılmış məhsulları birdən sadalayır. Birinə basanda onun xanasına keçilir.
  - Mədaxil, məxaric, yerdəyişmə və inventarizasiya bütün səhv sətirləri məhsulu və yazdığınız dəyərlə birlikdə sadalayır. Birinə basanda onun xanasına keçilir. Qalıq çatışmadıqda çatışmayan məhsulun sətirləri işarələnir.
  - Qaimə və sifarişlərdə qiymət tapılmadıqda qiymət növü, məhsul kodu və tarix göstərilir. Səhv miqdar, qiymət və ya endirimdə yazdığınız və icazə verilən göstərilir. Qalıq çatmadıqda mesaj malın başqa vəziyyətlərdə nə qədər olduğunu da deyir.
  - Həddən böyük ödəniş və ya geri qaytarma qaiməni və ya sifarişi, hələ nə qədər qəbul edilə və ya qaytarıla biləcəyini və yazdığınız məbləği göstərir. Təchizatçıya ödəniş təchizatçının adını deyir. İstifadə edilə bilməyən kassa və ya xərc maddəsinin adı göstərilir.
  - Kredit qaiməsi bütün səhv sətirləri birdən sadalayır: sətrin nömrəsi, məhsul, yazdığınız və nəyə icazə verildiyi. Sətrə basanda ora keçilir. Dəyərlər düzəldilməyincə heç nə göndərilmir.
  - Müştəri sifarişi üzrə satış və ya göndərmə rədd edildikdə sətrin məhsulu göstərilir. Dəyişdirmək və ya silinməyə işarələmək mümkün olmayan sifarişdə mesaj sifarişi və onu saxlayan qaimə və yerdəyişmələri adlandırır.
  - Müştərilərin və təchizatçıların **köhnə borcları**: boş və ya səhv dəyəri olan bütün sətirlər birdən sadalanır, hər birində müştəri və ya təchizatçı, yazdığınız və nə etmək lazım olduğu. Sətrə basanda onun xanasına keçilir. İki sətirdə yazılmış eyni təchizatçı **Yadda saxla** basanda işarələnir və heç nə yazılmır. Serverin rədd etdiyi hallar, məsələn artıq yazılmış nömrə, bir-bir göstərilir.
- **Hesabatlar > Anbar qalıqları əvvəlcə sətirləri göstərir.** Jurnalla müqayisə ardınca gəlir, rəqəmlər eynidir. Müqayisə alınmasa, sətirlər qalır və təkrar cəhd etmək olur. API-də `GET /api/reporting/stock/reconciliation` müqayisəni ayrıca verir, `reconciliation=false` isə onu `GET /api/reporting/stock` cavabından çıxarır.

## Düzəlişlər

- **Rəqəm xanası yeni rəqəmi artıq köhnəsinə əlavə etmir.** 0.1.11-də və ondan əvvəl qiymət, miqdar və ya məbləğ xanasına Tab ilə keçəndə yazdığınız köhnə dəyərə əlavə oluna bilirdi: 10 qiymətinin üstünə yazılan 25 dönüb 1025 olurdu. **0.1.11-də və ya daha əvvəlki versiyada qiymət, miqdar və ya məbləği Tab ilə yazmısınızsa, onları bir dəfə nəzərdən keçirin.** İndi xanaya gələndə köhnə dəyər seçilir. İkinci klik və ya toxunuş kursoru onun içinə qoyur.
- **Bir neçə böyük hesabat eyni anda tətbiqi artıq dayandırmır.** Tətbiq bir vaxtda bir böyük hesabat və ya yükləmə hazırlayır, qalanları növbə gözləyir. Gözləyərkən hesabatda **Göstəricilər hesablanır…** yazılır. Növbəniz çatmasa, sarı sətirdə **Başqa böyük hesabat hazırlanır. Bir az sonra yenidən cəhd edin.** yazılır. Bir hesabatın məlumatı çox böyükdürsə, qırmızı mesaj daha qısa dövr və ya filtr istəyir. Satış gözləmir. Bax [böyük hesabatlar](reports.md#böyük-hesabatlar-növbə-ilə-hazırlanır).
- **Qaimə siyahısının bir yükləməsinə** ən çoxu 20 000 sənəd sığır. Daha çox olanda pəncərə neçəsinin tapıldığını yazır. Daha qısa dövr seçin.
- **Qiymət ekranında** rədd edilmiş təsdiqin səbəbləri dəyişiklik edən, yadda saxlayan və ya yenidən təsdiqləyən kimi silinir.
- **Pərakəndə qaimədə hissə-hissə ödənişin imtinası** valyutanı göstərir.
- **Böyük hesabatlar,** məsələn dövriyyə-qalıq cədvəli, artıq bazanın paylaşılan yaddaşı çatmadığı üçün xəta vermir.
- **Rədd edilmiş mədaxil ləğvi** bir neçə məhsul adını nöqtəli vergüllə ayırır.
- **Sənəd sətrinin altındakı məhsul siyahısı** ekranda qalır. Aşağıda yer olmadıqda yuxarı açılır.
- **Qiymət sənədində səhvə basmaq** onun sətrini görünən yerə gətirir.
- **Açıq pəncərələrin siyahısı** genişdir, ikinci sətir kəsilmir.
- **Təsdiqlənmiş qaimə** miqdar və qiyməti artıq sıfırlarsız göstərir ("1,0000" yox, "1").
- **Satış sənədlərində bəzi imtinalar artıq ingiliscə göstərilmir:** sənədin tarixindən 60 gündən çox sonrakı satış tarixi (Polşa şirkətləri), səhv ƏDV azadolma əsası, başqa valyutada olan və ya tapılmayan qiymət növü, 2000–9999 arasında olmayan il, həmçinin daxili nömrə göstərən iki kredit qaiməsi imtinası.

## Bələdçilər

- Yeni səhifə: [kassirin bir günü](cashier-day.md), çap üçün bir səhifə.
- [Hesabatlar](reports.md#böyük-hesabatlar-növbə-ilə-hazırlanır) böyük hesabatın növbə gözləməsini və məlumat çox olanda nə etməli olduğunuzu izah edir.
- Yeni səhifə: [piştaxta satışı](counter-sale.md).
- [Naviqasiya](navigation.md) bütün menyu bəndlərini sadalayır, sənəd və kart pəncərələrini və axtarışı izah edir.
- [Qiymətlərin təyin edilməsi](set-prices.md#qiymət-təyini-sənədi) qiymət sənədinin pəncərəsini, qiymət tarixçəsini, rədd edilmiş sənədi və xəbərdarlıqları izah edir.
- Bələdçi **Qalığı göstər** işarəsini izah edir.
- [İlkin qalıqlar](opening-stock.md) indi yazır ki, ləğv edilmiş mədaxil və ya ləğv edilmiş ilkin qalıq sənədi əl ilə daxil edilən ilkin qalığa və ləğvə mane olmur.
- [Ayın sonu](month-end.md) kassa və bank yoxlamalarında artıq təchizatçılara ödənişləri də sayır, səhv mədaxil və ödənilməmiş pərakəndə satışlar haqqında da yazır.
- [Öz serverində quraşdırma](../../self-hosting.md#upgrading) səhifəsi artıq işləyən quraşdırmada yeni yaddaş parametri üçün necə yeniləməyi deyir.
- [Öz serverində quraşdırma](../../self-hosting.md) səhifəsinin Windows bölməsi (ingiliscə) start skriptinin yazdığı iki mesajı adları ilə göstərir.

## Hələ hazır olmayanlar

- Nadir halda çox böyük bir hesabat yenə tətbiqi dayandıra bilər. Onda Docker onu yenidən işə salır.
- ErpCore fiskal çek vermir.
- 543 hesabı mühasibi gözləyir. Sahibkarın pulu, mühasib düzgün hesabı deyənə qədər, Azərbaycan və Ukrayna hesablar planında 002 hesabına yazılır.
- Almaniya və Polşa hesablar planları qaralamadır: hesabları həmin ölkənin mühasibi hələ təsdiqləməlidir.
- Köhnə borcları fayldan yükləmək olmur.
- Təchizatçı borcu və təchizatçıya ödəniş ƏDV ödəyicisi üçün hələ yoxdur.
- Köhnə borc, təchizatçıya ödəniş, pul köçürmə və mədaxil ləğvi ekranları brauzerdə əl ilə yoxlanılmayıb. Əvvəlcə test şirkətində yoxlayın.
- Azərbaycanca, ukraynaca və polyakca mətnləri ana dili olan oxumayıb.
