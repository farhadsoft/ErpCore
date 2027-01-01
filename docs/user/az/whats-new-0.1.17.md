# 0.1.17 versiyasında yeniliklər

**Müştəridən real avans (qabaqcadan pul) hələlik qəbul etməyin.** Avansın hansı hesaba düşəcəyini (indi 543) ErpCore-un sual verdiyi mühasib hələ təsdiqləməyib. Bu, sizin mühasibiniz deyil.

**Köhnə borcları, ilkin qalığı və kassanın, bankın başlanğıc pulunu hələlik real rəqəmlərlə yazmayın.** Onların yazıldığı 000 hesabını ErpCore-un sual verdiyi mühasib hələ təsdiqləməyib.

0.1.17 versiyası 1 yanvar 2027-ci ildə buraxılıb. Tam siyahı [dəyişikliklər jurnalındadır](../../../CHANGELOG.md) (ingiliscə). 0.1.16-dan yeniləmə: aşağıda və [öz serverində quraşdırma](../../self-hosting.md#upgrading) səhifəsində (ingiliscə).

## Yeniləmədən əvvəl oxuyun

**Bu hissə, «0.1.16-dan yeniləmə» və «0.1.16-ya qayıtmaq» proqramı quraşdıran adam üçündür. Ona göndərin.**

- **Əvvəlcə ehtiyat nüsxə çıxarın.** Yeni `.env` parametri yoxdur.
- **Verilənlər bazası dəyişir.** Yeniləmə bunu özü edir. O, anbar hərəkətləri üzrə bir indeks qurur, verilənlər bazasının bir funksiyasını sərtləşdirir və şirkətin fayl seçimləri üçün bir cədvəl əlavə edir. Mövcud məlumatlar dəyişmir. İndeks qurulana qədər anbar sənədlərinin təsdiqi gözləyir: test serverimizdə 2 milyon hərəkət üçün 2–3 saniyə.
- **Bəzi öz quraşdırmaları artıq işə düşmür.** Verilənlər bazasına giriş rolunun işə düşmə yoxlaması sərtləşib. Öz quraşdırmanızda tətbiq verilənlər bazasına şirkət və ya jurnal cədvəllərinin sahibi olan, superuser və ya `BYPASSRLS` olan, yaxud belə rollardan birinin üzvü olan rolla qoşulursa, bu sizə aiddir: `ConnectionStrings__erpcore` sətrini `erpcore_app` roluna yönəldin. Hazır quraşdırmaya bunun təsiri yoxdur. Ətraflı (ingiliscə): [tətbiq nəyi yoxlayır](../../self-hosting.md#database-roles-and-connection-strings).
- **8080-dən başqa portda işləyən konteyner** işləyərkən artıq `unhealthy` görünmür. Standart parametrlərdə heç nə dəyişmir.
- `/health` ünvanında `stock_books` sətri anbar hərəkətlərinin gecə mühasibatla yoxlanmasının nəticəsini göstərir.
- **0.1.15 və ya daha köhnə versiyadan yeniləyirsinizsə,** [0.1.16 versiyasında yeniliklər](whats-new-0.1.16.md) səhifəsini də oxuyun.
- **Yeniləmə gedərkən** açıq qalmış səhifə qısa müddət "Server bunu tamamlaya bilmədi. Yenidən cəhd edin; təkrarlanarsa dəstək xidmətinə müraciət edin." yaza bilər. Yeniləmə bitəndən sonra yenidən yoxlayın.

## 0.1.16-dan yeniləmə

Addımları ErpCore qovluğunda yerinə yetirin.

1. Ehtiyat nüsxə çıxarın. Skriptin göstərdiyi qovluğun adını saxlayın.

   ```sh
   scripts/backup.sh
   ```

2. Yeni versiyanı götürün, köhnəsi işləyərkən qurun, sonra keçin. Əvvəllər köhnə versiyaya qayıtmısınızsa, əvvəlcə `git checkout main` yazın.

   ```sh
   git pull        # teqdən quraşdırmısınızsa: git fetch --tags && git checkout v0.1.17
   APP_BUILD_ID=$(git rev-parse --short HEAD) docker compose -f deploy/docker-compose.yml --env-file .env build --pull
   docker compose -f deploy/docker-compose.yml --env-file .env up -d
   ```

3. `curl http://localhost:8080/health` ilə yoxlayın və sistemə daxil olun.

## 0.1.16-ya qayıtmaq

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

Onu `.env` faylında (bərpanın qaytardığı faylda) `FORWARDED_KNOWN_NETWORK` dəyərinə yazın, `docker compose -f deploy/docker-compose.yml --env-file .env up -d` işlədin və daxil olun. 0.1.16 səhifəsindəki əmrlərlə 0.1.16-dan 0.1.15-ə qayıdanda da belədir.

- Hamı yenidən daxil olur.
- `--set-aside` əvvəlcə `.env`, `certs`, `data/files` və `plugins`-i `.before-restore-<vaxt>` adlı nüsxələrə çevirir, heç nə silinmir. Bu nüsxələrdə sirlər və şirkət faylları var: onları commit etməyin, lazım olmayanda silin.
- Qovluq nüsxənin versiyasında deyilsə, bərpa skripti heç nəyi dəyişmədən dayanır. Proqramı həmin qovluqdan yığır.
- Ətraflı (ingiliscə): [Restore](../../self-hosting.md#restore).

## Yeni

- **«Ay sonu» səhifəsi.** **Hesabatlar > Mühasibat > Ay sonu** (jurnalı oxumaq hüququ olana görünür; 5–7-ci yoxlamalar üçün ödənişlərə baxmaq və pul ödəmək hüququ da lazımdır, yoxsa tire görünür) ayın yeddi yoxlamasını yan-yana göstərir: sənədlər üzrə və jurnal üzrə. Hər yoxlama **Uyğundur** yazır və ya fərqi göstərir. Yoxlamanın adından onun hesabatı və ya siyahısı (nağd və bank üçün adın altındakı siyahılar), hesabın adından isə hesab kartı açılır (bir neçə hesabı toplayan ƏDV yoxlamasında hər hesabın öz linki var). Ayın bağlı olub-olmadığı cədvəlin üstündə yazılır. **Bağlamazdan əvvəl** bölməsi qaralama sənədləri, başa çatmamış inventarizasiyaları və jurnala yazılmayanları göstərir. Qaralama satış və anbar sənədlərinin linklərində hər siyahıda neçə sənəd olduğu yazılır və link yalnız həmin qaralamaları açır. Rolunuzun oxuya bilmədiyi rəqəm tire ilə göstərilir, heç vaxt «uyğundur» sayılmır. Ayın ilk 15 günündə səhifə keçən ay bağlanana qədər keçən ayda açılır. Bax: [«Ay sonu»: yeddi yoxlama](month-end-checks.md).
- **Ödəniş üsulu üzrə cəmlər.** **Ödəniş qəbzləri** və **Təchizatçılara ödənişlər** siyahılarının altında göstərilən səhifənin deyil, seçilmiş bütün dövrün üsul üzrə cəmləri durur (nağd, kart, bank; təchizatçılarda nağd və bank). Qaytarılan və ləğv edilən pul çıxılır. Hər iki siyahıda **Ödəniş üsulu** filtri var; ödəniş qəbzlərində o, endirilən faylı da daraldır. Jurnalı oxumaq hüququ olanda hər üsul həmin dövr üçün öz hesab kartını açır.
- **Təchizatçılar fayldan yüklənir.** **Alış > Təchizatçılar** siyahısının üstündəki **Fayldan yüklə** bir Excel və ya CSV faylından çoxlu təchizatçı yaradır, addımlar müştərilərdəki kimidir (müştəri və təchizatçıları dəyişmək hüququ olana). Fayldakı VÖEN müştəriyə aiddirsə, həmin müştəri həm də təchizatçı olur və əksinə: yalnız rol əlavə olunur, kartda başqa heç nə dəyişmir, yoxlama bunu əvvəlcədən göstərir. 0.1.16-da müştəri faylı belə sətri rədd edirdi. Sizin borcunuz bu fayldan yüklənmir. Köhnə borclar faylında proqramda olmayan müştəri və ya təchizatçılar varsa, səhifə neçə olduğunu deyir, onları yükləməyi təklif edir və sonra borc faylını yenidən yoxlayır. Bax: [Təchizatçıları fayldan yükləmək](partners.md#təchizatçıları-fayldan-yükləmək).
- **Başlığı və yekun sətri olan fayl olduğu kimi yüklənir** (məhsul, müştəri, təchizatçı, qiymət, ilkin qalıq, köhnə borc). Proqram sütun adlarını ilk on sətirdə axtarır; onlardan yuxarıdakı sətirləri və yalnız başqalarını toplayan sətri ("Cəmi", "Yekun", "Total") yükləmir. O, yükləmədiyi sətirləri göstərir. Pəncərə sütunları soruşanda başqa sətri seçmək və ya yekun sətrini yükləmək olar. Qrupun adı ilə yazılmış aralıq cəm tanınmır: həmin sətri silin. Bax: [Hansı sütun nədir](products.md#hansı-sütun-nədir).
- **Köhnə borclar köhnə proqramın öz siyahısından yüklənir.** Müştəri borcları və ya təchizatçılara borclar faylında proqramın tanımadığı sütun olanda o, faylı rədd etmək əvəzinə hansı sütunun nə olduğunu soruşur; yoxlamadan sonra eyni cədvəli **Sütunları dəyiş** açır. Məbləğ və ad və ya VÖEN lazımdır. Qalıq sütunu (**Saldo**) öz-özünə borc sayılmır: onu siz seçirsiniz. Debet və kredit bir-birindən çıxılmır. Təchizatçılara borclar faylında sənəd nömrələri və tarixləri saxlanmır. Bax: [Borcları fayldan yükləmək](old-debts.md#borcları-fayldan-yükləmək).
- **Köhnə proqramdan keçid bələdçisi:** ilk fayldan ilk satışa qədər bir yol. Bax: [Köhnə proqramdan keçid](moving-from-old-program.md).
- **Eyni sütunlu fayl ikinci dəfə soruşulmur.** Faylın sütunları və sözləri üçün seçdikləriniz şirkət üçün yadda saxlanır: məhsul, müştəri, təchizatçı, qiymət, ilkin qalıq, müştəri borcları və təchizatçılara borclar üçün ayrıca. Pəncərə əvvəlki seçimlərin işləndiyini yazır, **Sütunları dəyiş** onları dəyişir. Maya dəyərini görməyən işçi alış qiyməti sütununun yadda saxlanmış seçimini dəyişə bilməz. Köhnə proqramların daha çox adı tanınır ("Nomenklatura", "Qrup adı"). Proqram əmin olmayanda "Artikul", "Alış qiyməti" və "Satış qiyməti" sütunlarını yalnız təklif edir, siz təsdiqləyirsiniz. Bax: [Hansı sütun nədir](products.md#hansı-sütun-nədir). Şirkətin yaddaşında sütun adının və ya sözün mətni yox, yalnız rəqəmsal izi saxlanır.
- **Yarımçıq satış və yazılmış ilkin qalıq cihazda saxlanılır.** Səhifə yenilənsə, brauzer tabı bağlansa və ya sessiya bitsə, başlanğıc ekranı **Yarımçıq satış** və ya **Yarımçıq ilkin qalıqlar** zolağını **Davam et** və **Sil** düymələri ilə göstərir. Satış və ya qalıq təsdiqlənəndə, **Bağla** və ya **Sil** basılanda, sistemdən çıxanda və ya 30 gün dəyişiklik olmayanda silinir. Başqa adamlar və digər cihazlarınız onları görmür. Bax: [Yarımçıq satış](sales-documents.md#yarımçıq-satış). Köhnəlmiş yazı, kimin olmasından asılı olmayaraq, proqram həmin cihazda növbəti dəfə açılanda silinir.

## Dəyişikliklər

- **Pul məbləğini min ayırıcısı qoymadan yazın: `1250`.** Pul xanasında `1.250` və ya `1,250` yazsanız, proqram qəbul etmir və necə yazmalı olduğunuzu deyir, çünki bu, min iki yüz əlli də, bir tam dörddə bir də ola bilər. İlkin qalıq və qiymət fayllarında, həmçinin məhsul, müştəri və təchizatçı fayllarında şirkətinizin əlavə etdiyi pul sahəsində də belədir. Qiymət faylında `1,125` əvəzinə `1,1250` yazın. **Diqqət:** miqdar, % xanaları və sənəddə yazılan vahid qiyməti əvvəlki kimi oxunur (orada `1.250` bir tam dörddə birdir), XLSX-dəki rəqəm xanası da.
- **Dövrü bağlayanda açıq qalanlar göstərilir.** **Tənzimləmələr > Şirkət** bölməsində daha sonrakı bağlanma tarixini yadda saxlayanda nəsə açıq qalıbsa (həmin ayın fərqli yoxlaması, qaralama satış və ya anbar sənədi, başa çatmamış inventarizasiya, jurnala yazılmayan əməliyyat), proqram onları sayları və linkləri ilə sadalayıb soruşur. Nəyisə yoxlamaq alınmayanda da soruşur. Fokus **Xeyr** düyməsindədir; **Bəli** yenə də bağlayır. Bax: [Ayın sonu: mühasib üçün](month-end.md).
- **Mədaxil** və **Anbarlar arası yerdəyişmə** siyahılarında **Vəziyyət** filtri var. Bax: [Anbar sənədləri](stock-documents.md).
- **Çap olunan hesabatda şirkət yazılır.** Kağızda hesabatlar və **Ay sonu** şirkətin adı, VÖEN-i və çap vaxtı ilə başlayır; **Ay sonu** ayı da yazır.
- **Sahibkarın gündəlik işləri qısalıb.** **Mədaxil** **Alış** menyusunda da var. **Pul vəsaitləri > Təchizatçılara ödənişlər** siyahısında **Ödəniş et** (Ins) düyməsi var: əvvəlcə borclu olduğunuz təchizatçılardan birini seçirsiniz (pul çıxara və maya dəyərini görə bilən istifadəçiyə; ƏDV ödəyicisi olan şirkətdə yoxdur). Siyahıda olmayan təchizatçını xananın özündən yaratmaq olur, adı artıq yazılmış olur (tərəfdaş əlavə etmək hüququ olana). **Əsas** səhifədə **Bu gün** hər kassada indi nə qədər pul olmalı olduğunu da göstərir (**Bu gün** hissəsini görən və pul çıxara bilən istifadəçiyə). Bax: [Kimə borcluyuq və təchizatçıya ödəniş](supplier-payments.md).
- **Satış tezləşib.** Malın qalığı çatmırsa, sətir bunu mal əlavə olunan və ya miqdar yazılan kimi deyir (satışı təsdiqləyə bilən istifadəçiyə). Qalığa görə rədd edilən satış pəncərə açmır və ilk çatmayan sətrə keçir. Telefonda mal bir toxunuşla seçilir, kilidli qiymət ƏDV ilə böyük rəqəmlərlə göstərilir.
- **Axtarış sözləri istənilən sıra ilə tapır.** Satışda məhsul seçimində, axtarış qutusunda və siyahılarda yazdığınız hər söz ayrıca axtarılır və hamısı eyni sahədə olmalıdır: "sement 50" yazanda "Sement M400 50 kq", "boya 10" yazanda "Boya ağ 10 l" tapılır. Azərbaycan hərfləri əvvəlki kimi uyğunlaşdırılır. Sahənin altındakı siyahıda sözlər yazdığınız kimi olan sətir varsa, **Enter** yenə onu götürür. Bax: [Məhsullar](products.md#siyahıda-axtarış).
- **Qaimə malların adına və yekun məbləğə görə tapılır.** **Satış > Satış sənədləri** siyahısında və qaytarılacaq qaiməni seçdiyiniz pəncərədə **Axtarış** indi qaiməni içindəki malın adı və ya dəqiq yekun məbləği ilə də tapır, məsələn `21` və ya `1 250,40`. Tək yazılan ədəd məbləğ, yaxud nömrənin və ya alıcı adının bir hissəsi sayılır, heç vaxt mal adı sayılmır. Mal indiki adı ilə tapılır, kodu ilə yox. Bax: [Satış sənədləri](sales-documents.md).
- **Qiymətlər və sayılan miqdarlar sütun üzrə yazılır.** Qiymət sənədində və inventarizasiyada **Enter** və ya **↓** növbəti sətrin eyni sütununa, **↑** isə əvvəlki sətrə keçir. Telefonda qiymət sənədi hər qiymət növünü ayrıca sətirdə göstərir: solda cari qiymət, sağda yeni qiymət. Qiymət sənədinin başlığı qısalıb, ona görə daha çox sətir görünür. Bax: [Qiymətlərin təyin edilməsi](set-prices.md).
- **Yeni qiymət sənədi maya siyahısı (Maya) sütunu olmadan açılır.** Maya qiyməti yazmaq istəyəndə onu **Qiymət növü əlavə et** ilə əlavə edin. Surəti çıxarılan və ya yadda saxlanmış sənəd öz sütunlarını saxlayır; mayadan aşağı qiymət barədə xəbərdarlıq əvvəlki kimi işləyir.
- Pul alınandan sonra **Yeni satış** düyməsi **Qəbzi çap et** düyməsinin yanında durur.
- **Qaytarma formasında Təsdiqlə düyməsi var** (satışı təsdiqləyə bilən istifadəçiyə): bir təsdiq həm saxlayır, həm təsdiqləyir. Sonra alıcıya pul qaytarılmalıdırsa və ödənişlərə baxmaq və pul qaytarmaq icazəniz varsa, onu qaytaran pəncərə özü açılır.
- **Telefonda** qaytarma sətri satılan miqdarı, endirimdən əvvəlki qiyməti və qaytarılan miqdarı göstərir. Açıq satışın tarixi, anbarı, satış tarixi və qiymət siyahısı bir sıraya yığılır. Sətirlərin üstündəki kilidli qiymət cümləsi artıq göstərilmir; qiymətin yanındakı kilid qalır.
- **İlkin qalıq faylında anbar** kodu və ya adı ilə yazıla bilər. Tanınmayan anbar mövcud kodlar göstərilərək rədd edilir. Faylda bir tanınmayan ad yazılıbsa və şirkətdə bir anbar varsa, bir düymə həmin anbarı bütün sətirlər üçün götürür.
- **Köhnə proqramdan götürülən təchizatçı faylı nə etməli olduğunuzu daha aydın deyir.** «Malsatanın adı» sütunu təchizatçının adı kimi oxunur: təchizatçı faylında və təchizatçılara borclar faylında. Müştəri və təchizatçı faylları sütunlar ekranında və yükləmədən sonra borcların bu fayldan yüklənmədiyini deyir və **Pul vəsaitləri > Başlanğıc pul və borclar** səhifəsini göstərir (bu səhifəsi olana keçid kimi). İki dəfə yazılmış sətir barədə proqram sətirlərdən birini saxlayıb qalanlarını silməyi deyir. Başlanğıc ekranında köhnə borclar sətri əvvəlcə müştəri və təchizatçıları əlavə etməyi deyir.
- **Müştəri və təchizatçı faylının yoxlaması daha çox məlumat verir.** VÖEN-siz sətrin adı və telefonu o biri roldakı kartınkı ilə eynidirsə (müştəri yükləyəndə təchizatçınınkı, təchizatçı yükləyəndə müştərininki), yoxlama həmin kartı göstərir, ayrıca kart yaradılacağını və bir kart qalsın deyə nə etməli olduğunuzu deyir. Heç nə öz-özünə birləşdirilmir. Ədəd xanasındakı VÖEN ölkənin bütün rəqəmləri yerində olanda oxunur. Qısa VÖEN rədd edilir və sətir neçə rəqəm olduğunu, neçə rəqəm lazım olduğunu yazır. **Növ** sütunu hər yeni kartın fiziki, yoxsa hüquqi şəxs olacağını göstərir. Bax: [Tərəfdaşlar](partners.md#müştəriləri-fayldan-yükləmək).
- **Satış, mədaxil və yerdəyişmədə səhv barədə mesaj indi sətri, malı və sənədi göstərir.** Yerdəyişməni qəbul edəndə, qaytaranda və ya silinməyə yazanda ekrandakı mesaj hələ ümumidir.
- **Anbar hesabatının altındakı mühasibatla tutuşdurma tez açılır:** böyük şirkətdə təxminən bir saniyə. Keçmiş tarix və proqram işə düşəndən sonrakı ilk dəqiqələr hələ daha uzun çəkir. Proqram hər gecə anbar hərəkətlərini (inventarizasiyalardan başqa) mühasibatla yoxlayır.
- **Təchizatçıya kassadakı puldan çox nağd ödəmək istəsəniz, proqram əvvəlcə soruşur.** Kassada olan pul, ödəniş və qalacaq məbləğ göstərilir, sahibkarın pulunu yazmaq təklif olunur. **Yenə də ödə** qalır. Bax: [Təchizatçılara ödənişlər](supplier-payments.md).
- **Kassada pul mənfiyə düşübsə, proqram bunu kassanın adı ilə deyir.** Belə kassanı sayanda fərq **Artıq** yox, **Yazılmamış pul** adlanır. **Ay sonu** səhifəsi **Bağlamazdan əvvəl** bölməsində ayın son günündə sıfırdan aşağı olan kassaları və fərqli kassa sayımlarını göstərir. Bax: [Kassalar](tills.md).
- **Mədaxildə satış qiymətindən baha alış qiyməti qeyd olunur:** sətirdə, təsdiq sualında və təsdiqlənmiş mədaxildə. Heç nə bağlanmır. Bax: [Anbar sənədləri](stock-documents.md).
- **Borcu qalan təsdiqlənmiş satışda Ödəniş al düyməsi var** (ödəniş yaza bilən istifadəçiyə).
- **Kassir üçün:** müştəri xanasının altındakı siyahıda adın yanında telefon nömrəsi yazılır, bir qaimənin ödəniş qəbzində onun malları göstərilir, menyuda isə dəyişmək icazəsi olmayana **Təchizatçılar**, **Mədaxil**, **Məxaric** və **İnventarizasiya** yazılmır. Telefonda axtarış sahəsində artıq "(Ctrl+F)" yazılmır, ƏDV hesablamayan şirkətin satışında sətirlərin üstündə ƏDV qeydi yoxdur.
- **Borc faylları və başlanğıc tarixi nə etməli olduğunuzu deyir.** Hələ gəlməmiş başlanğıc tarixi yazılanda proqram dəstək kodu göstərmədən nə etməli olduğunuzu deyir. Borc faylında sıfırdan az məbləğ üçün sətri çıxarmağı, həmin pulun harada əl ilə daxil edildiyini və ya bu ekranda daxil edilmədiyini yazır. 0 olan sətir artıq boş adlanmır və yükləmədən əvvəlki sual onu buraxılan sətirlər arasında sayır. İlk ekran köhnə proqramdan çıxardığınız öz faylınızın da olduğunu deyir, təchizatçı faylının düyməsi isə onların siyahısının üstündədir. Bütün fayl yükləmələrində sütunların uyğunluq cədvəli artıq öz içində sürüşmür. Bax: [Köhnə borclar](old-debts.md).

## Düzəlişlər

- **Satış istənilən ödəniş üsulundan sonra ekranda qalır,** təkcə nağddan sonra yox. Kartla və ya bankla satışdan, yaxud mağazada borca qalan satışdan sonra ekran satışın hazır olduğunu deyir və qəbzi (pul alınmayıbsa, qaiməni), **Yeni satış** və **Bağla** düymələrini təklif edir ki, satış iki dəfə vurulmasın.
- **Pulu qaytaranda proqram satışın ödəndiyi üsulu seçir** (sifarişin avansı da daxil), həmişə **Nağd** deyil. Alıcı həm nağd, həm də kart və ya bankla ödəyibsə, nağd hissə qaytarılan məbləğə çatanda **Nağd**, çatmayanda isə kart və bankdan hansı ilə çox ödənilibsə, o seçilir.
- **Telefonda «Qaytarmalar» siyahısında sətrə toxunmaq onu açır.** Əvvəl qaralama qaytarma yalnız «—» üzərinə toxunanda açılırdı.
- **Proqram qeydiyyatdan keçdiyiniz dildə açılır** (həmin brauzerdə). Proqramda seçilmiş dil yenə üstündür.
- **Ayı bağlayarkən axtarış azdır.** Dövr bağlı olduğu üçün rədd edilən təsdiq qaiməni (tarix və müştəri) və ya mal mədaxilini göstərir və nə etməli olduğunuzu deyir: əməliyyat həmin gün olubsa, administratordan bağlanma tarixini geri çəkməyi xahiş edin; əks halda tarixi dəyişin. Anbar hesabatının üstündəki xəbərdarlıqda jurnalı oxumaq hüququ olana **Ay sonu** linki var. Sənədlərdə **Daxil edən** adı təkcə Admin-ə yox, mühasibə də göstərir.
- **Mədaxilin ləğvi tezləşib,** bir neçə adam bunu eyni vaxtda edəndə.
- **Eyni mal satışda iki sətirdədirsə və qalıq çatmırsa,** proqram eyni qalığı hər iki sətrə təklif etmir.
- **Vergüldən sonra 4-dən çox rəqəmi olan miqdar rədd edilir:** sifarişdə, qaimədə, sifarişdən satışda və qaytarmada. Əvvəl qiymət yazılan miqdara görə hesablanırdı, miqdar isə yuvarlaqlaşdırılıb saxlanılırdı və təsdiqlənmiş qaimə başqa məbləğ göstərirdi.
- **Həddindən böyük miqdar, qiymət və ya məbləğ yazılsa,** proqram onu qəbul etmir və həmin sətri göstərir. Belə məbləğlərlə əvvəl saxlanmış sifariş artıq sifariş siyahısını pozmur: həmin sifarişdə cəm göstərilmir və onun üzrə daha avans götürmək olmur.
- **31 dekabr 2100-dən sonrakı tarixli satış sənədi rədd edilir,** belə hər tarix göstərilir.
- **Anbar sənədində sıfır maya dəyəri xəbərdarlığı** düzgün sətri və məhsulu göstərir.
- **İnventarizasiyanın təsdiqi bütün səhv sətirləri bir dəfəyə göstərir:** hər birində sətir, məhsul, seriya, nəyin səhv olduğu və nə etməli. Kliklədikdə həmin xanaya keçirsiniz. Əvvəllər proqram birinci səhvdə dayanırdı. İnventarizasiyanı yadda saxlayanda isə hələ də birinci səhvdə dayanır.
- **E-poçtu təsdiqləmə səhifəsi hansı ünvanın təsdiqləndiyini göstərir.** **Həmin şifrəni bilmirəm** keçidi şifrə bərpasını ünvan yazılmış halda açır.
- **Audit jurnalı şirkət tənzimləmələrinin dəyişikliklərini** öz dilinizdə adlandırır.
- **Gecə yarısından dərhal sonra təsdiqlənən qiymət sənədi yeni günə aiddir.** Nömrəsindəki il və qiymətin keçmiş tarixdən başlamaması yoxlaması UTC ilə yox, şirkətin saat qurşağı ilə hesablanır.
- **Satışda bir sətrin qalığı çatmır və bir xana boşdursa,** proqram indi hər ikisini göstərir.
- **Fayl yüklənəndə rədd edilən ƏDV dərəcəsi üçün faylda nə yazıldığı və şirkətin hansı dərəcələri təklif etdiyi göstərilir,** məsələn, "18%" və 18, 0, zw, np.
- **Öz köhnə borc faylınızı yükləyəndə proqram artıq başqa fayl oxuduğunu demir.** Yükləmə zamanı uçotdakı məlumatlar dəyişibsə və heç bir sətirdə səhv yoxdursa, ekran heç bir borcun yazılmadığını deyir: eyni faylı saxlayıb **Yüklə** düyməsini yenidən basın.
- **Kassanın və ya bankın başlanğıc rəqəmi yadda saxlanmazdan əvvəl sizə göstərilir.** Rəqəm jurnala yazılandan sonra onun **Ləğv et** düyməsi özü görünür.
- **Məhsulun ölçü vahidinin dəyişdirilməsi rədd ediləndə proqram məhsulun olduğu sənədləri göstərir** (hər növdən 5-ə qədər) və nə etməli olduğunuzu deyir: məhsulun sətrini qaralamadan və ya açıq sifarişdən silin, təsdiqlənmiş sənədlərdə varsa, yeni məhsul yaradın. Sənədləri yalnız onları oxumaq hüququ olan, öz anbarları üzrə görür; başqaları yalnız sənədin növünü görür.
- **Ekranın üstündəki yoxlama siyahısı zolağında "Hazır: 2 / 7" bir sətirdə qalır,** yeni anbar forması isə ad xanasından başlayır.

## Təhlükəsizlik

- **Şirkət adındakı veb-ünvan dəvət məktubunda artıq keçid deyil.** Saxlanılan ad dəyişmir.
- **Satıcı və ya müştəri adındakı veb-ünvan qaimə göndərilən məktubda artıq keçid deyil.** Saxlanılan adlar və əlavə edilən qaimə dəyişmir.

## Bələdçilər

- [«Ay sonu»: yeddi yoxlama](month-end-checks.md).
- [Köhnə proqramdan keçid](moving-from-old-program.md).
- [Piştaxta satışı](counter-sale.md).

## Hələ hazır olmayanlar

- Nadir halda çox böyük bir hesabat yenə tətbiqi dayandıra bilər. Onda Docker onu yenidən işə salır.
- ErpCore fiskal çek vermir.
- Sahibkarın pulu, ErpCore-un sual verdiyi mühasib düzgün hesabı deyənə qədər, Azərbaycan və Ukrayna hesablar planında 002 hesabına yazılır.
- Almaniya və Polşa hesablar planları qaralamadır.
- Təchizatçı borcu və təchizatçıya ödəniş ƏDV ödəyicisi üçün hələ yoxdur. Müştərilərin köhnə borclarını yalnız Azərbaycan və ya Ukraynada ƏDV ödəməyən şirkət yazır; ilkin qalıq da yalnız Azərbaycan və ya Ukraynada yazılır.
- Köhnə borc, təchizatçıya ödəniş, pul köçürmə və mədaxil ləğvi ekranlarını, fayl yükləmələrini və yeni «Ay sonu» səhifəsini əvvəlcə test şirkətində yoxlayın.
- Başqa valyutada sənəd olanda ay sonunun 1–4-cü yoxlamaları rəqəm əvəzinə xəta qaytara bilər.
- Azərbaycanca, ukraynaca və polyakca mətnləri hələ ana dili həmin dil olan adam yoxlamayıb.
- ƏDV dərəcələri yalnız Azərbaycan, Polşa, Ukrayna və Almaniya üçün var.
- Pul hər valyutada iki onluq rəqəmlə saxlanılır.
