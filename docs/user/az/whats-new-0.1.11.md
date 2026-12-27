# 0.1.11 versiyasında yeniliklər

**Avanslar: indi ƏDV ödəyicisi olmayan hər şirkət müştəri sifarişi üzrə əvvəlcədən pul qəbul edə bilər. Bunun üçün hesablar planında müştəri avansları hesabı lazımdır; bu gün belə hesab yalnız Azərbaycan planında var. Bu pulun yazıldığı 543 hesabı hələ mühasibin cavabını gözləyir. Mühasib «düzdür» deməyincə real avans qəbul etməyin.**

0.1.11 versiyası 27 dekabr 2026-cı ildə buraxılıb. Tam siyahı [dəyişikliklər jurnalındadır](../../../CHANGELOG.md) (ingiliscə). 0.1.10-dan yeniləmə: aşağıda və [öz serverində quraşdırma](../../self-hosting.md#upgrading) səhifəsində (ingiliscə).

## Yeniləmədən əvvəl oxuyun

- **Verilənlər bazası dəyişir.** Yeniləmə dəyişikliyi özü tətbiq edir. Əvvəlcə ehtiyat nüsxə çıxarın.
- **0.1.9 və ya daha köhnə versiyadan yeniləyirsinizsə,** əvvəlcə [0.1.10 versiyasında yeniliklər](whats-new-0.1.10.md) səhifəsini oxuyun və oradakı addımları ehtiyat nüsxədən əvvəl edin.
- **Server parametri `Payments:Advances:Enabled` silinib** və heç nə etmir. Əvvəl yazmısınızsa, silin.
- **Avanslar açıqdır.** ƏDV ödəyicisi olmayan və hesablar planında `customer_advances` hesabı olan hər şirkət avans qəbul edir. ƏDV ödəyicisinə avans təklif olunmur.
- **Ödənişləri sizin proqramınız oxuyursa** (API və ya CSV və XLSX faylları): faylın sonuna beş yeni sütun əlavə olunub: `Order id`, `Order number`, `Opening debt id`, `Old document number`, `Customer`. Köhnə borc üzrə ödənişdə qaimə yoxdur (`invoiceId` `null`, `openingDebtId` dolu). Sifariş üzrə pul sətirlərində də `invoiceId` `null` olur və `kind` dəyəri `advance`, `advance_refund`, `advance_undo` və ya `advance_refund_undo` olur. Xalis pul üçün bunları da toplayın.
- **Sifariş üzrə nağd qaytarmaya hədd var:** sifarişə qəbul edilmiş nağd puldan qalan qədər. Daha çox qaytarmaq üçün ödənişi ləğv etmək hüququ lazımdır.
- **Jurnal artıq anbar sənədinin yazılışını əks yazılışla ləğv etmir.** Əvvəl bu, mühasibat kitabını dəyişirdi, anbarı və təchizatçıya borcu isə olduğu kimi saxlayırdı.

## 0.1.10-dan yeniləmə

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

## 0.1.10-a qayıtmaq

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

0.1.11 üçün sınaqdan keçirilib: 0.1.10-dan 0.1.11-ə yeniləmə və 0.1.10-a qayıtma.

## Yeni

- **Səhv mal mədaxilinin ləğvi.** Təsdiqlənmiş mal mədaxilində Administrator **Sənədi ləğv et** basır və **Səbəb** yazır. Mallar anbardan çıxır və təchizatçıya borc azalır. Mədaxil siyahıda **Ləğv edilib** işarəsi ilə qalır; kim, nə vaxt və niyə yazılır. Mühasibat kitabı və ya anbar buna artıq imkan vermirsə (məsələn, sonradan inventarizasiya olub və ya borc artıq ödənilib), mədaxil dəyişmir və səbəb ekranda yazılır. Ləğvi geri qaytarmaq olmur. Bax [mədaxili ləğv etmək](cancel-goods-receipt.md).
- **Köhnə borclar.** **Pul vəsaitləri > Başlanğıc pul və borclar** ekranında (əvvəl **Başlanğıc pul**) müştərilərin şirkətin başlanğıc tarixində artıq nə qədər borclu olduğunu yazın. Hər ödənilməmiş borcun yanında, müştəri kartında da **Ödəniş al** var. Azərbaycan və ya Ukraynada ƏDV ödəyicisi olmayan şirkət üçündür. Bax [köhnə borclar](old-debts.md).
- **Kimə borcluyuq və təchizatçıya ödəniş.** **Alış > Hesabatlar > Kimə borcluyuq** borclu olduğunuz hər təchizatçını göstərir. **Ödəniş et** həmin ekranda və mal mədaxilini təsdiqlədikdən sonra çıxır; pəncərə məbləğin hansı borcları bağladığını (ən köhnədən) göstərir. **Pul vəsaitləri > Təchizatçılara ödənişlər** ödənişləri siyahılayır. ƏDV ödəyicisi olmayan şirkət üçündür. Bax [kimə borcluyuq](supplier-payments.md).
- **Pul köçürmək.** **Pul vəsaitləri > Kassa > Pulu köçür** pulu iki kassa arasında və ya kassa ilə bank arasında köçürür. Bax [kassa](tills.md).
- **Sahibkarın pulu.** Həmin səhifədəki **Sahibkarın pulu** sahibkarın qoyduğu və ya götürdüyü pulu yazır.
- **Sifarişlər üzrə pul siyahılarda.** **Ödəniş qəbzləri** və günün yekunu sifarişlər üzrə qəbul edilmiş və qaytarılmış pulu göstərir. Yeni **Sifarişlərdəki pul** vərəqi günün sonunda pul saxlayan sifarişləri göstərir.
- **Sifarişin pulu qaimədə.** **Sifariş üzrə pul** hər istifadəni göstərir. **Geri götür** pulu yenidən sifarişdə saxlayır. Sifarişdən yaradılan qaralama qaimədə **Sifarişdəki puldan** və **Ödənilməli** sətirləri çıxır.
- **Ödəniş, Köçürmə, Satış.** **Müştəri sifarişləri** siyahısı və açıq sifariş sifarişin nə qədərinin ödənildiyini, köçürüldüyünü və satıldığını göstərir.
- **Bugünkü aşağı qiymətlə satış.** Pul qəbul edilmiş sifarişdə qiyməti düşmüş sətir üçün sifarişin qiyməti və ya bugünkü qiymət təklif olunur. **Satış > Köhnə qiymətlə satışlar** köhnə qiymətlə ən aşağı qiymətdən aşağı satılmış sətirləri göstərir.
- **Sifarişin malını mağazaya göndərmək.** **Anbar > Sifarişlər üzrə göndəriş** mal gözləyən sifarişləri göstərir; **Göndər** anbarlar arası yerdəyişməni yaradır. Bax [bir neçə mağaza](several-shops.md).
- **Seriya üzrə qalıqlar ekranda.** **Hesabatlar > Anbar qalıqları** və məhsul axtarışı hər seriyanı göstərir. Satıla bilən qalığı olmayan məhsul **Satmağa yoxdur** işarəsi alır. Bax [seriya üzrə uçot](series.md).
- **Başlanğıc qalıq faylında yeni seriyalar yükləmədən əvvəl göstərilir,** beləcə səhv yazılmış seriya vaxtında görünür.

## Yeni (yalnız API, ekranı yoxdur)

- **Hər mağazanın pərakəndə alıcısı.** Hər anbar üçün kassada satış üçün bir «Pərakəndə alıcı» müştərisi yaratmaq olar: `PUT /api/parties/retail-buyers/{warehouseId}`. Onun sifarişləri yalnız öz mağazası üçün qəbul olunur. Bax [API əlavəsi](api-appendix.md).

## Dəyişikliklər

- **Nümayiş şirkəti Almaniya şirkətidir və uçotu avro ilə aparır.** `scripts/local-up.sh --seed --locale az` yenə Azərbaycan şirkətini yaradır. Artıq nümayiş şirkəti olan baza onu saxlayır.

## Düzəlişlər

- **`scripts/local-up.sh` niyə başlaya bilmədiyini bir cümlə ilə deyir:** Docker yoxdur və ya işləmir, yaxud 8080 portu tutulub.
- **Sifariş üzrə pul:** qiyməti ən aşağı qiymətdən aşağı olan sifarişə ilk pul qəbul ediləndə audit yazısı qalır; sifariş başqa mağazaya keçəndə pul yeni mağazanın kassasından keçir.
- **Geri götür**dən sonrakı mesaj indi pulun qaimədən geri götürüldüyünü deyir.
- **Əks yazılışa serverdən cavab gəlməyəndə** pəncərə yazılıb-yazılmadığının bəlli olmadığını deyir.
- **Telefonda** təchizatçıya ödəniş, köhnə borc, xərc və sahibkarın pulu pəncərələrinin düymələri yaxşılaşdırılıb.
- **Sifariş pəncərələri və siyahıları** daha oxunaqlıdır, sifariş siyahısı bütün səhifəni yana sürüşdürmür.
- **Seriya:** uzun adlar telefonda düymələri ekrandan çıxarmır.
- **Almaniya və Polşa şirkətləri:** başlanğıc pul, sahibkarın pulu və xərclər indi jurnala yazılır. **Hesabatlar > Jurnala yazılmayan əməliyyatlar** siyahısında artıq belə qeyd varsa, təkrar cəhd edin. Şirkətinizdə yeni kodlu öz hesabınız varsa, rolu yalnız API ilə təyin edin (`PUT /api/ledger/roles/{role}`). Bax [müxabirləşmələr](posting-reference.md).

## Bələdçilər

- Yeni səhifələr: [köhnə borclar](old-debts.md), [kimə borcluyuq](supplier-payments.md), [mədaxili ləğv etmək](cancel-goods-receipt.md).
- İlk gün səhifələrində və [öz serverində quraşdırma](../../self-hosting.md) səhifəsində qısa **Windows** hissəsi var. Addımlar təmiz Windows kompüterdə yoxlanmayıb.
- [İlk həftə](first-week.md) səhifəsi çap edib işarələnən siyahı ilə bitir.

## Hələ hazır olmayanlar

- 543 hesabı mühasibi gözləyir. Sahibkarın pulu, mühasib düzgün hesabı deyənə qədər, Azərbaycan və Ukrayna hesablar planında 002 hesabına yazılır.
- Almaniya və Polşa hesablar planları qaralamadır: hesabları həmin ölkənin mühasibi hələ təsdiqləməlidir.
- Köhnə borcları fayldan yükləmək olmur.
- Təchizatçı borcu və təchizatçıya ödəniş ƏDV ödəyicisi üçün hələ yoxdur.
- Kassada bir addımda satış sonrakı buraxılışda gələcək.
- Köhnə borc, təchizatçıya ödəniş, pul köçürmə və mədaxil ləğvi ekranları brauzerdə əl ilə yoxlanılmayıb. Əvvəlcə test şirkətində yoxlayın.
- Azərbaycanca, ukraynaca və polyakca mətnləri ana dili olan oxumayıb.
