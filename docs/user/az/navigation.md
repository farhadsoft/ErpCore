# Naviqasiya: bölmələr, dil, mövzu və şirkət dəyişmək

## Məqsəd

Tətbiqin əsas ekranını başa düşmək: yuxarı panel, bölmələr zolağı, bölmənin alt menyusu, şirkət dəyişmək və işıq/qaranlıq/avtomatik mövzu. Bu quruluş PR #229, #230 və #231 ilə gəlib (GH #213), PR #474 isə onu yeni dizayna keçirib. Aşağıdakı şəkillər şirkət seçimini, istifadəçi menyusunu və qaranlıq mövzunu göstərir.

## İlkin şərtlər

- Daxil olunmuş sessiya ([getting-started](getting-started.md)).
- Şirkət seçiminin görünməsi üçün **ən azı iki şirkətə** üzv olmaq lazımdır ([invitations](invitations.md)).
- Naviqasiya üçün xüsusi icazə tələb olunmur; hər ekranın öz icazəsi var (aşağıda).

## Ekran

| Hissə | Nə var |
|---|---|
| Yuxarı panel, sol | ErpCore loqosu (**Əsas**-ı açır), sonra bölmə menyusu |
| Yuxarı panel, sağ | **Hər yerdə axtar (Ctrl+F)** sahəsi, **AI köməkçi** (yalnız `metadata.definitions.manage` icazəsi olanlarda görünür; [Studio](studio.md)-nun **AI-dan soruş** panelini açır), şirkət seçimi, **EN / AZ** dil düyməsi və istifadəçi menyusu |
| Bölmələr zolağı | **Əsas** və altı bölmə: Satış, Alış, Anbar, Pul vəsaitləri, Hesabatlar, Tənzimləmələr |
| Sol sütun | Açıq bölmənin alt menyusu, qruplarla. **Əsas**-da alt menyu yoxdur |

## Addımlar

1. **Girişdən sonra** **Satış > Satış sənədləri**, yəni [sənəd jurnalı](sales-documents.md) açılır (satışa baxış icazəniz varsa). Kassirə (satış yaza bilən və satış hesabatları olmayan rol) isə **Əsas** açılır: [günün üç düyməsi](#kassirin-əsas-ekranı) ilə. Heç bir ekran aça bilmirsinizsə, **Əsas** açılır. Şirkətin hələ təsdiqlənmiş qaiməsi yoxdursa, [hazırlıq siyahısı](first-day.md) olan üzvə də **Əsas** açılır (siyahı bağlanmayıbsa və tam hazır deyilsə). Siyahının sətrindən açılan ekranın yuxarısında **‹ Satışa hazırlıq** sətri və say görünür; o, siyahıya qaytarır. Yeddi sətrin altında köhnə proqramdan və ya dəftərdən keçənlər üçün istəyə görə üç sətir var: **Müştəriləri əlavə edin**, **Köhnə borcları yazın** və **Başlanğıc pulu yazın**. Onlar sayğaca daxil deyil və siyahını açıq saxlamır. Üzv yalnız icazəsi olan işlərin sətirlərini görür. **Köhnə borcları yazın** ƏDV ödəyicisində yalnız borc artıq yazılıbsa görünür. Müştərilərin köhnə borcları yalnız Azərbaycan və Ukrayna şirkətlərində yazılır: başqa ölkədə sətir yalnız təchizatçılar barədədir və maya dəyərini görən, pul ödəyə bilən üzvə göstərilir.

   **Menyuda yalnız rolunuzun istifadə edə bildiyi bəndlər görünür.** İcazəniz olmayan bənd, qrup və bölmə göstərilmir. Tam icazəli (`*`, Administrator) üzv mövcud olan bütün ekranları görür. Hələ hazır olmayan ekran və ya düymə heç kimə, Administratora də göstərilmir (GH #883).

2. **Bölmə açın.** Bölmələr zolağında klikləyin; onun ilk bəndi açılır. Alt menyuda istənilən bəndi klikləyin.

   | Bölmə | Bəndlər |
   |---|---|
   | Satış | Satış sənədləri, Müştəri sifarişləri, Ödəniş qəbzləri, Günün yekunu (ödənişlərə baxmaq icazəsi olanlara), Qaytarmalar, Köhnə qiymətlə satışlar (qiyməti aşmaq hüququ ilə görünür) ([satış sənədləri](sales-documents.md)); Müştərilər ([tərəfdaşlar](partners.md)); Məhsullar ([məhsullar](products.md)); Qiymət növləri, [Qiymətlərin təyin edilməsi](set-prices.md#qiymət-təyini-sənədi) (`catalog.write` ilə görünür); Satış təhlili, Debitor borcları, Anbar qalıqları, Məhsul üzrə satış (satış hesabatlarını görmək hüququ ilə görünür), Məhsul üzrə gəlir (satışları və maya dəyərini görmək hüquqları ilə görünür) ([hesabatlar](reports.md#məhsul-üzrə-satış-və-məhsul-üzrə-gəlir)) |
   | Alış | Mədaxil (**Anbar**dakı ilə eyni jurnal); Təchizatçılar; Məhsullar; Kimə borcluyuq (pul çıxarmaq və maya dəyərini görmək hüquqları ilə görünür) ([təchizatçıya ödəniş](supplier-payments.md)) |
   | Anbar | Mədaxil, Məxaric, Anbarlar arası yerdəyişmə, Sifarişlər üzrə göndəriş, Yolda olan mallar ([yolda olan mallar](goods-on-the-way.md)), İnventarizasiya, İlkin qalıqlar (`inventory.opening` və `inventory.read` ilə görünür; [ilkin qalıqlar](opening-stock.md)), Anbarlar ([anbarlar və inventarizasiya](stocktaking.md)); Məhsullar; Ölçü vahidləri (yalnız baxış); Anbar qalıqları; Anbar hərəkətləri; Yerdəyişmə fərqləri və itkilər ([yerdəyişmə fərqləri](goods-on-the-way.md#yerdəyişmə-fərqləri-və-itkilər)) |
   | Pul vəsaitləri | Kassa, Xərclər, Təchizatçılara ödənişlər, Başlanğıc pul və borclar, Xərc maddələri ([kassa](tills.md), [xərclər](expenses.md), [təchizatçıya ödəniş](supplier-payments.md)) |
   | Hesabatlar | Əsas göstəricilər ([idarə paneli](dashboard.md)), Satış təhlili, Debitor borcları, Anbar qalıqları, Məhsul üzrə satış (satış hesabatlarını görmək hüququ ilə görünür), Məhsul üzrə gəlir (satışları və maya dəyərini görmək hüquqları ilə görünür), Dövriyyə-qalıq cədvəli, Hesab kartı, Jurnala yazılmayan əməliyyatlar ([hesabatlar](reports.md)) |
   | Tənzimləmələr | **Sistem:** Studio ([studio](studio.md)); Şirkət, Formatlar ([tənzimləmələr](settings.md)); [Audit jurnalı](audit-log.md); İstifadəçilər və rollar ([dəvətlər](invitations.md)). [İşçilər](settings.md) (`identity.employees.manage` ilə görünür). **Mühasibat:** [Hesablar planı](chart-of-accounts.md); ƏDV dərəcələri (yalnız baxış) |

   **Əsas** bölmə deyil: bölmələr zolağında onu və ya ErpCore loqosunu klikləyin. Burada rolunuzun istifadə edə bildiyi bölmələr və funksiyalar, yanında isə **Tez-tez istifadə olunan** siyahısı görünür: ən çox açdığınız səkkizə qədər ekran, hər istifadəçi üçün bu brauzerdə saxlanılır. Siyahı hər istifadəçi və şirkət üçün ayrıca saxlanılır; heç nə açılmayıbsa, "Hələ açılmış funksiya yoxdur." yazılır. **Düzəliş et** hər sətrə yuxarı, aşağı və siyahıdan çıxarma düymələri, siyahıda səkkizdən az ekran olanda isə **Funksiya əlavə et** seçimini əlavə edir. **Hazırdır** düzəlişi bitirir. Dəyişiklikdən sonra siyahı sizin qurduğunuz kimi qalır və açdıqlarınıza görə dəyişmir; **Avtomatik sıraya qayıt** bunu ləğv edir. Bölmələrin üstündəki **Bu gün** hər mağazanın bu gün nə qədər satdığını və nə qədər pul aldığını, cəmi ilə birlikdə göstərir; onu `reporting.sales` və `payments.read` hüququ olan və mağaza ilə məhdudlaşdırılmayan istifadəçi görür. Mağazanın adı onun [gün yekununu](sales-documents.md#günün-yekunu), **Günün yekunu** isə bütün mağazaların yekununu açır. Hələ satış və pul yoxdursa, "Bu gün hələ satış yoxdur." yazılır. Qalan rəqəmlər **Hesabatlar > Əsas göstəricilər**-dədir. Pul çıxarmaq hüququ (`payments.out`) olan üzv **Bu gün** kartında həm də hər kassada **olmalı olan nağd pulu** və cəmini görür (bütün ekran enlərində, telefonda da); mağazanın adı **Pul vəsaitləri > Kassa** ekranını açır.

   <a id="kassirin-əsas-ekranı"></a>**Kassirin Əsas ekranı.** Satış yaza bilən (`sales.write`) və satış hesabatları olmayan (`reporting.sales`) üzvün, məsələn **Kassir** rolunun, **Əsas** ekranı başqadır: mağazanın adı və bugünkü tarix, sonra üç böyük düymə. **Sat** yeni satış qaiməsi açır (kursor **Sat** üstündədir, **Enter** kifayətdir). **Ödəniş al** müştərini soruşur və onun bütün borcunun ödənişini açır ([ətraflı](old-debts.md)); mağazanın pərakəndə alıcısı orada təklif olunmur. **Günün yekunu** kassanın bugünkü pulunu göstərir. İcazəniz olmayan düymə görünmür. Xəttin altında menyunuzun qalanı keçidlər kimi durur. Bir neçə anbarda işləyirsinizsə, mağazanın adı yazılmır. Kassirin menyusunda tərəfdaşları dəyişmək icazəsi (`parties.write`) yoxdursa **Təchizatçılar**, anbarı dəyişmək icazəsi (`inventory.write`) yoxdursa **Mədaxil**, **Məxaric** və **İnventarizasiya** yazılmır.

   **Açıq pəncərələr.** Yuxarı panelin altındakı zolaqda **Əsas** və açdığınız hər ekran üçün bir pəncərə var; hər pəncərənin bağlama düyməsi var. Pəncərələr arasında keçəndə hər pəncərə qoyduğunuz kimi qalır: yazdıqlarınız, açıq qeyd və onun tabı saxlanılır, heç nə soruşulmur. Siyahı və ya hesabat ona qayıdanda sətirlərini yenidən oxuyur. Yadda saxlanmamış dəyişikliyi olan pəncərəni bağlayanda tətbiq əvvəlcə soruşur. **Əsas** zolağın əvvəlində qalır; pəncərələr sığmayanda zolaq sürüşür, ekrandakı pəncərə görünən yerdə qalır və siçan üçün oxlar çıxır. Adın qarşısındakı qələm yadda saxlanmamış dəyişikliyi bildirir. Zolağın sonundakı **Pəncərələr (N)** bütün açıq pəncərələri (hər birinin öz bağlama düyməsi ilə), sonra **Digərlərini bağla** (Əsas ekranında yoxdur) və **Hamısını bağla** (Əsas ekranına qayıdır) düymələrini göstərir. Bağlanacaq pəncərələrdən hər hansı birində yadda saxlanmamış dəyişiklik varsa, onları adbaad göstərən bir sual verilir: **Qalanlarını bağla**, **Hamısını bağla, dəyişikliklər itsin** və ya **Ləğv et**. Pəncərənin aşağısındakı sətir həmin ekranda işləyən klavişləri göstərir.

   **Öz pəncərəsində sənəd.** Satış qaiməsi, kredit qaiməsi, müştəri sifarişi və anbar sənədi (mədaxil, məxaric, yerdəyişmə, ilkin qalıqlar, inventarizasiya və ilkin qalıqlar faylı ekranı) siyahının yerinə deyil, öz pəncərəsində açılır (`App.documentWindows.test.tsx`).
   1. Sənədi siyahıdan, "Köhnə qiymətlə satışlar"dan, ödənişlərdəki sifariş nömrəsindən, "Yolda olan mallar"dan və ya "Yerdəyişmə fərqləri və itkilər"dən açın. Pəncərənin adı sənədin nömrəsidir. Hələ nömrəsi olmayan saxlanmış qaralama müştərisinin adı ilə göstərilir, məsələn "Qaimə: Demo Müştəri".
   2. Siyahı olduğu kimi qalır: süzgəclər, səhifə, seçilmiş sətir və yüklənmiş sətirlər. Sənədi bağlayanda (**Bağla**, Esc və ya pəncərənin düyməsi) onun açıldığı pəncərəyə qayıdırsınız.
   3. Eyni sənədi yenidən açsanız, öz pəncərəsi yazdıqlarınızla birlikdə göstərilir.
   4. **Yarat** hər dəfə yeni pəncərə açır: "Yeni qaimə", "Yeni qaimə 2". Eyni müştəri üçün iki qaralama 2, 3 ilə ayrılır. Təsdiqlənmiş sənəddə **+ Yarat** başqa pəncərə açır, təsdiqlənmiş sənəd açıq qalır.
   5. Sənədin pəncərəsində yadda saxlanmamış dəyişiklik olanda (pəncərənin üstündə qələm) siyahı onu təsdiqləmir, silinmək üçün işarələmir və pərakəndə satış ödənişi qəbul etmir. Həmin pəncərəni göstərir və deyir: "bu sənədin pəncərəsində yadda saxlanılmamış dəyişiklik var, ona görə siyahıdan heç nə edilmədi. Əvvəlcə onu yadda saxlayın və ya pəncərəni bağlayın, sonra təkrar edin." Sifarişdən qaimə və ya yerdəyişmə açmaq heç nə soruşmur: dəyişikliklər sifarişin pəncərəsində qalır.
   Qiymət sənədi (Satış > Qiymətlərin təyin edilməsi) də öz pəncərəsində açılır: siyahıdan, yeni, kopyalanmış və ya fayldan yüklənmiş olanda, başqa sənəddəki və ya məhsul kartındakı keçiddən. Pəncərənin adı sənədin nömrəsidir, yeni sənəd üçün "Yeni qiymət sənədi". Nömrəsi olmayan saxlanmış qaralamanın pəncərəsi "Qiymətlər: {tarix}" adlanır (`PriceSettingForm.tsx`, `windowNames.ts`). Siyahıdan silinən qaralamanın pəncərəsi bağlanır; pəncərəsində yadda saxlanmamış dəyişiklik olan qaralama siz onu yadda saxlayana və ya bağlayana qədər silinmir. Təchizatçıya borc **Kimə borcluyuq**-dan öz pəncərəsində açılır, geri keçid əvəzinə **Bağla** düyməsi ilə (`App.documentWindows.test.tsx`, `PriceSetting.test.tsx`).
   Müştəri, təchizatçı və məhsul kartı da öz pəncərəsində açılır (`pages/RecordCard.tsx`, `App.tsx`). Pəncərənin adı qeydin adıdır. Yeni və ya kopyalanmış kartın öz pəncərəsi olur və eyni anda bir neçəsi açıq ola bilər. Siyahının süzgəcləri, sıralaması və seçilmiş sətri qalır, kartı bağlayanda onun açıldığı pəncərəyə qayıdırsınız. Hər kart yazdıqlarınızı öz pəncərəsində saxlayır, ona görə başqa qeydi açmaq heç nə soruşmur. TODO(verify): pul siyahıları sonra öz pəncərəsini alacaq.

   **Ekranda olmayan pəncərə.** Onun klaviatura qısayolları işləmir, ona görə görmədiyiniz formanı heç bir klaviş yadda saxlamır və təsdiqləmir. Ona aid sual və ya seçim pəncərəsi siz qayıdana qədər gözləyir. Aşağıdakı sətir yalnız ekrandakı pəncərəyə aiddir. Qayıdanda siyahılar və hesabatlar yenidən oxunur, amma açıq formanın içindəki hər seçim yox: açıq satış qaiməsindəki anbar siyahısı forma açılanda oxunan siyahıdır. Yeniləmək üçün pəncərəni bağlayıb yenidən açın. **Çıxış** və şirkət dəyişmə bütün pəncərələrə baxır, ona görə yadda saxlanmamış dəyişiklik gizli pəncərədə olsa da, soruşulur. Səhifəni yeniləyəndə pəncərələr saxlanılmır.

   Menyuda hələ nələr yoxdur: [not-yet-on-screen.md](not-yet-on-screen.md).

**Axtarış.** **Hər yerdə axtar (Ctrl+F)** sahəsinə yazın (100 simvola qədər; `components/SearchBox.tsx`, `searchPlaces.ts`, `GlobalSearch.cs`). Qısa fasilədən sonra nəticələr qruplarla görünür. Hər qrupda ən çox beş nəticə olur. Telefonda sahədə **Hər yerdə axtar** yazılır.
   1. **Menyu.** İki simvoldan başlayaraq sahə, "bölmə > bənd" mətnində yazdığınız bütün sözlər olan menyu bəndlərini təklif edir, məsələn "sifariş" **Satış > Müştəri sifarişləri**-ni təklif edir. Yalnız açmağa icazəniz olan bəndlər təklif olunur. Azərbaycan hərflərini işarəsiz yaza bilərsiniz: "sifaris" "sifariş"i tapır. Birinə basın, o ekran açılır.
   2. **Müştərilər, Təchizatçılar və Məhsullar.** Bunlar bir hərfdən axtarılır. Müştəri və təchizatçı ad və ya VÖEN, məhsul kod və ya ad ilə tapılır. Silinməyə işarəli məhsul da siyahıda qalır, **Silinməyə işarəli** etiketi ilə.
   3. **Sənədlər**, iki simvoldan. Hər növ ayrıca qrupdur və məbləğ göstərilmir:

   | Qrup (açdığı menyu bəndi) | Nə ilə tapılır |
   |---|---|
   | Müştəri sifarişləri, Satış sənədləri (qaimələr), Qaytarmalar (kredit qaimələri) | nömrə və ya müştərinin adı; satış qaiməsinin və kredit qaiməsinin qaralaması da (**Qaralama** yazılır); təsdiqlənmiş sənəd üzərində çap olunan adla da |
   | Mədaxil | nömrə, təchizatçının adı və ya təchizatçının öz sənəd nömrəsi |
   | Məxaric, Anbarlar arası yerdəyişmə, İlkin qalıqlar, İnventarizasiya | nömrə (inventarizasiya yalnız nömrəsi və tarixi olduqdan sonra) |
   | Qiymətlərin təyin edilməsi | nömrə |
   | Təchizatçılara ödənişlər, Xərclər, Pul köçürmələri, Sahibkarın pulu | yalnız nömrə; təchizatçıya ödənişin nəticəsində təchizatçının adı da göstərilir. Bəzi anbarlarla məhdudlaşdırılmış üzv təchizatçıya ödənişləri tapmır, xərclərdən isə yalnız həmin anbarlarınkını tapır. `payments.shop_expense` icazəsi olan, amma `payments.out` icazəsi olmayan üzv yalnız öz mağazalarının bu günkü nağd xərclərini tapır |

   4. Qrup yalnız onun ekranı menyunuzda olanda görünür (`searchPlaces.ts`, `navigation.ts`). Bəzi ekranlar üçün oxumaq icazəsi kifayət etmir. **Mədaxil**, **Məxaric** və **Anbarlar arası yerdəyişmə** üçün `inventory.read` lazımdır. **Qiymətlərin təyin edilməsi** üçün `catalog.write` lazımdır. **İlkin qalıqlar** üçün `inventory.opening` və `inventory.read` lazımdır və bəzi anbarlarla məhdudlaşdırılmış üzv bu ekranı görmür. Hər növ həm də öz siyahısının qaydasına tabedir: bəzi anbarlarla məhdudlaşdırılmış üzv yalnız həmin anbarların sənədlərini tapır (`SalesSearchQuery.cs`, `MoneySearchQuery.cs`).
   5. Növdə beşdən çox nəticə varsa, qrupun son sətri **Hamısı siyahıda** olur. O, qeydi yox, siyahını açır.
   6. Ox düymələri ilə seçib Enter basın və ya klikləyin. Sənəd öz pəncərəsində açılır (yuxarıdakı "Öz pəncərəsində sənəd" bölməsinə baxın); müştəri, təchizatçı və ya məhsul kartı da öz pəncərəsində açılır. Təchizatçıya ödənişin, xərcin, pul köçürməsinin və sahibkarın pulunun öz səhifəsi yoxdur: nəticə siyahını həmin qeydin günü üçün açır.
   7. Escape siyahını bağlayır, sonra mətni silir. Bir hərf yazılıb heç nə tapılmayıbsa, "Menyu bəndlərini və sənədləri axtarmaq üçün ən azı iki simvol yazın." çıxır. Göstəriləcək heç nə yoxdursa "Heç nə tapılmadı. Menyu bəndlərini və bunları axtarmaq olar: …" çıxır və axtara biləcəyiniz növləri sadalayır. Axtarış alınmasa "Axtarış alınmadı: …" və **Yenidən cəhd et** çıxır.
   8. **200-dən çox müştəri və ya təchizatçıya uyğun gələn mətn** həmin 200-ün sənədlərini tapır, mətnlə başlayan adlar əvvəldə. Digərlərinə çatmaq üçün adı daha uzun yazın (sənədi nömrə yenə də tapır).
   9. Nəticə artıq açıq olan pəncərədəki yadda saxlanmamış qeydi əvəz edəcəksə, tətbiq həmin pəncərəni göstərir və əvvəlcə soruşur.

3. **Klaviatura.** Bölmələr zolağında sol və sağ ox bölmələr arasında, alt menyuda yuxarı və aşağı ox bəndlər arasında hərəkət edir; Home və End birinciyə və sonuncuya keçir. Enter və ya Space açır. **Alt+1** … **Alt+6** bölməni açır, **Ctrl+F** axtarış sahəsinə keçir.

4. **Şirkət dəyişin.** Şirkət seçimi **yuxarı paneldə, dil düyməsinin yanındakı menyu düyməsidir**. Cari şirkətin adını göstərir; ekran oxuyucusu üçün adı "Şirkət: <ad>"-dır. Düymə şirkətlərinizin menyusunu açır, cari şirkət işarələnir; ox düymələri hərəkət etdirir, Esc bağlayır. Başqa şirkət seçəndə tətbiq yenidən yüklənir və bütün məlumatlar yeni şirkətdən gəlir; cari şirkəti seçmək heç nə göndərmir. Yalnız bir şirkətə üzvsünüzsə, düymə göstərilmir.

   ![](../img/navigation/02-company-switcher.png)

   Şirkət dəyişəndə səhifə yenidən yüklənir; yadda saxlanmamış dəyişiklik varsa, tətbiq əvvəlcə soruşur (#90).

5. **İstifadəçi menyusu.** Yuxarı sağdakı düymə e-poçtunuzun ilk hərfini göstərir; ünvanın tam yazılışı pəncərənin aşağısındakı sətirdədir (telefonda **Menyu** panelində). Düymənin menyusu mövzu ilə başlayır (addım 6) və **"Çıxış"** ilə bitir; çıxış sizi `/Account/Login` səhifəsinə qaytarır.

   ![](../img/navigation/03-session-bar.png)

6. **Mövzu.** Menyunun "Tema" bölməsi ☀ **İşıq**, ☾ **Qaranlıq** və ◐ **Avtomatik** seçimlərini verir. İşıq və Qaranlıq brauzerdə yadda saxlanılır; **Avtomatik** yadda saxlanılmış seçimi silir və səhifəni yenidən yükləmədən əməliyyat sistemini izləyir. İlk girişdə Avtomatik sayılır.

   ![](../img/navigation/04-dark-theme.png)

7. **Dil seçimi.** İstifadəçi düyməsinin yanındakı "Dil" qrupunda **EN** və **AZ** var. İnterfeys **səhifə yenidən yüklənmədən** dəyişir, yazdığınız mətn itmir, seçim bu brauzerdə yadda saxlanılır. Tətbiqdə hələ dil seçməmisinizsə, o, hesab səhifələrində seçdiyiniz dildə (0.1.16-dan sonrakı versiyada), onu da seçməmisinizsə, brauzerin dilində açılır. Hesab səhifəsində dil düyməsini indicə basmısınızsa, tətbiq həmin dildə açılır, tətbiqdə əvvəlki seçiminiz başqa olsa da (`i18n/locale.ts` `startLocale`). Rəqəmlər, pul və tarixlər dili izləyir: ingiliscə `AZN 12,480.00` və `2026-12-12`; Azərbaycan dilində `12 480,00 ₼` və `12.12.2026`. Administrator **Tənzimləmələr > Formatlar** bölməsində bütün şirkət üçün vahid format təyin edə bilər ([tənzimləmələr](settings.md)); təyin edilməyibsə, format dilə görədir. Ukrayna dili, hesabat terminlərini ana dili bilən şəxs yoxlayana qədər, təklif edilmir.

8. **Yeniləmə banneri.** Server yenilənibsə, banner görünür: "Yeni versiya mövcuddur — yeniləyin" və ya "Server yeniləndi və bu səhifə köhnədir. İşinizi yadda saxlayın, sonra yeniləyin." **Yenilə** düyməsi səhifəni yeniləyir. Banner işinizi bloklamır.

## Telefonda

Eni 600 pikseli keçməyən ekranda quruluş dəyişir; daha geniş ekrana toxunulmur (`styles/phone.css`, `components/PhoneMenu.tsx`).

1. Yuxarı paneldə **Menyu** düyməsi, loqo və axtarış sahəsi qalır. Bölmələr zolağı, pəncərə zolağı, sol menyu və alt sətir gizlədilir.
2. **Menyu** düyməsini basın. Ekranın üstündə panel açılır: şirkət seçimi (birdən çox şirkətiniz varsa), **Açıq pəncərələr (N)** (basanda eyni siyahı və iki bağlama düyməsi açılır), **Əsas**, bölmələr (birini basın, maddələri açılır), aşağıda isə dil seçimi və istifadəçi menyusu. Maddə və ya pəncərə seçəndə panel bağlanır; yadda saxlanmamış dəyişikliyi olmayan pəncərəni bağlayanda açıq qalır.
3. Jurnalda hər sətir kart kimi göstərilir: birinci sütun başlıq olur, məbləğlər ayrı durur, qalan dəyərlərin yanında sütunun adı yazılır. Siyahının üstündə axtarış və **Süzgəc** düyməsi bir sıradadır. **Süzgəc** bütün ekranı tutur: siyahının süzgəcləri, aşağıda **Fayla yükləmə** (CSV, XLSX, **Sütunlar**); seçim dərhal işləyir. Seçilmiş dəyərlər siyahının üstündə yazılır, yanında **Təmizlə**. İlkin qalıqlarda **Fayldan yüklə** **Süzgəc** düyməsinin yanındadır. Ekranın altında yalnız **Yarat** sabit durur. Karta toxunanda yanına həmin sənədə uyğun düymə (qaralamada **Təsdiqlə**, təsdiqlənmiş sənəddə **Çap**) və **Daha çox** əlavə olunur; işləməyən əməliyyatın səbəbi **Daha çox** menyusunda yazılır. Karta ikinci dəfə toxunmaq seçimi ləğv edir, nömrəyə toxunmaq isə əvvəlki kimi sənədi açır.
4. Sənəd formasında hər sahə öz adının altındadır, hər sətir kartdır. **Təsdiqlə və bağla** və **Yadda saxla** mümkün olduqca ekranın altındakı sabit zolaqda durur. Satış qaiməsində **Daha çox** və **Bağla** bir sırada durur, qalan düymələr **Daha çox** menyusundadır; işləməyən düymənin adının altında səbəbi yazılır. Təsdiqlənmiş qaimədə alt zolaqda **Çap: Qaimə** və ondan sənəd yaratmaq mümkün olduqda **Əsasında yarat** durur (`documents/InvoiceToolbar.tsx`).
5. Seçim pəncərəsi bütün ekranı tutur.

## Boş, yüklənən və xətalı ekranlar

Bütün siyahı, hesabat və formalar eyni bir neçə vəziyyətdən istifadə edir (`components/states/index.tsx`):

- **Yüklənir:** sətirlərin olacağı yerdə boz zolaqlar. Üstündəki alətlər paneli qalır.
- **Boş siyahı:** qısa cümlə, məsələn "Hələ sənəd yoxdur." və **İlkini yarat**; filtr hər şeyi gizlədəndə "Seçilmiş dövr və filtrə uyğun sənəd yoxdur." və **Filtri təmizlə**. Müştəri, təchizatçı və məhsul siyahıları hələ də "Hələ qeyd yoxdur." yazır.
- **Oxuma xətası:** səbəb, **Yenidən cəhd et** və altında **Texniki təfərrüat**: xəta kodu (cavab gəlmədikdə `NETWORK`) və vaxt. İkisini dəstəyə göndərin.
- **İcazə yoxdur:** "Bu bölməyə icazəniz yoxdur", səbəb və "Rolları şirkət administratoru dəyişir." Siyahılarda və gün yekununda bu ekranda **Yenidən cəhd et** düyməsi də var; hesabatlarda yoxdur.
- **Saxlama xətası:** səbəb, sonra "Daxil etdikləriniz itməyib, forma açıq qalır."

## Kiçik dialoq pəncərələri

Bütün kiçik pəncərələr (ödəniş, qiymət, rollar, əlaqə və ünvan, sənəd strukturu, hərəkətlər, hesab kartı, anbar hesabatı tənzimləmələri) eyni çərçivədədir: başlıq və bağlama düyməsi ("Bağla (Esc)"), aşağıda **Enter** işarəli əsas düymə və **Esc** işarəli **Ləğv et**, "Tab növbəti sahə" göstərişi ilə. Siyahıda və ya qeyd xanasında Enter əsas düyməni basır. Basılı saxlanmış Enter yalnız bir dəfə göndərir.

## Gözlənilən nəticə

- Hər işlək bənd öz ekranını açır. Ekranların ayrıca ünvanı yoxdur: brauzeri yeniləyəndə girişdən sonra gördüyünüz ekran açılır: satışa baxış icazəniz varsa, **Satış > Satış sənədləri**; kassirə və heç bir ekran aça bilməyən rola isə **Əsas**.
- Başqa bölməyə və ya bəndə keçəndə yadda saxlanmamış dəyişikliyi olan pəncərə açıq qalır və heç nə soruşulmur. Həmin pəncərəni bağlayanda və ya orada başqa qeyd açanda "Dəyişikliklər yadda saxlanılmayıb. Çıxmaq istəyirsiniz?" soruşulur (müştəri, təchizatçı və ya məhsul öz kart pəncərəsində açılır, ona görə heç nəyi əvəz etmir). Şirkət dəyişəndə də eyni sual verilir; **Qal** seçsəniz, cari şirkətdə qalırsınız.
- Dəyişiklik etdiyiniz müştəri və ya təchizatçıda **Geri**, məhsulda isə **Bağla** eyni sualı verir. **Yenidən yüklə** "Yenidən yükləmə yazdıqlarınızı saxlanmış qeydlə əvəz edəcək. Yenidən yüklənsin?" soruşur.
- **Çıxış** da soruşur: **Qal** formanı saxlayır, **Çıx** sistemdən çıxarır.
- Şirkət dəyişəndə məlumatlar yeni şirkətə aid olur.
- Mövzu və dil seçimi brauzerdə saxlanılır.

## Yazarkən sessiya bitərsə

Yadda saxlanmamış məlumat varsa, səhifə girişə keçmir. Mesaj göstərilir:

1. **"Sessiyanız başa çatıb".** **Yeni vərəqdə daxil ol** basın, daxil olun, bu vərəqə qayıdıb **Qal**, sonra **Yadda saxla** basın.
2. **"Şirkət başqa vərəqdə dəyişdirilib".** **Əvvəlki şirkətə qayıt**, sonra **Yadda saxla** basın. **Yenidən yüklə** o biri şirkəti göstərir və yazdığınızı silir.
3. **"Başqa istifadəçi daxil olub".** Digər vərəqdə hesabdan çıxın və formanı açan istifadəçi kimi həmin şirkətə daxil olun. Qayıdıb **Yadda saxla** basın. **Yenidən yüklə** yazdığınızı silir.
4. **"Bu şirkətə artıq girişiniz yoxdur".** Forma saxlanıla bilməz. Lazım olanı köçürün.

**Qal** mesajı bağlayır və mətni saxlayır. **Dəyişiklikləri at və daxil ol** mətni silir. Yeni giriş ən köhnə şirkətinizi açır, lazım olsa yeni vərəqdə şirkəti dəyişin.

**İki vərəq.** Bütün vərəqlər bir girişi paylaşır. Bir vərəqdə şirkəti dəyişsəniz və ya başqa istifadəçi kimi daxil olsanız, digər vərəqlər onlara qayıdanda və ya yadda saxlamağa çalışanda bunu bildirir və formanın şirkəti və istifadəçisi bərpa olunanadək heç nə göndərmir. Heç nə yazmadığınız halda da belədir.

## Tez-tez rast gəlinən xətalar

| Kod / mesaj | Məna | Həll |
|---|---|---|
| 403, başlıq "Forbidden" | Rolunuzda bu əməliyyatın icazəsi yoxdur (məsələn Satış rolunda `metadata.definitions.manage` yoxdur). Ekran bunu proqramın dilində deyir, məsələn "Bu əməliyyat üçün icazəniz yoxdur." | Administratordan rolun icazələrini genişləndirməsini istəyin. |
| `tenancy.membership_inactive` — "Company access denied" | Sessiyanın şirkətinə üzvlüyünüz aktiv deyil. Tətbiq sizi girişə yönləndirir. Yadda saxlanmamış məlumat varsa, səhifəni saxlayır və əvvəlcə xəbər verir. | Yenidən daxil olun; başqa şirkət seçin. |
| "Bu şirkətə daha girişiniz yoxdur. Onun administratoruna müraciət edin və ya davam etmək üçün səhifəni yeniləyin." | Artıq girişiniz olmayan şirkəti seçmisiniz. | Səhifəni yeniləyin və ya həmin şirkətin administratoruna müraciət edin. |
| "Şirkəti dəyişmək alınmadı." | Şirkət dəyişmə sorğusu uğursuz oldu. | Yenidən cəhd edin; davam edərsə, yenidən daxil olun. |

## Əlaqəli səhifələr

- [getting-started.md](getting-started.md) — giriş və çıxış
- [invitations.md](invitations.md) — ikinci şirkətə qoşulmaq
- [sales-documents.md](sales-documents.md), [dashboard.md](dashboard.md), [partners.md](partners.md), [products.md](products.md), [reports.md](reports.md), [studio.md](studio.md) — ekranlar
- [not-yet-on-screen.md](not-yet-on-screen.md) — ekranı olmayan funksiyalar
