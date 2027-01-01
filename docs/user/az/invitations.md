# Dəvətlər: şirkətə qoşulmaq

## Məqsəd

Başqa bir şirkətdən gələn dəvəti qəbul etmək: ya ilk şifrənizi quraraq (yeni istifadəçi), ya da mövcud hesabınızla daxil olub qəbul edərək. Şəkillərdə "Az Demo Trading MMC" şirkətinə dəvət olunan uydurma `colleague@az-demo.example.com` (Satış rolu) və həmin şirkətə dəvət olunan `admin@demo.example.com` görünür.

**Dil qeydi:** hesab səhifələrinin hər birinin aşağısında öz **Azərbaycanca / English** seçimi var. Seçiminiz bu brauzerdə yadda qalır; seçim edənə qədər brauzer Azərbaycan dilini ingilis dilindən üstün tutursa səhifələr Azərbaycan dilində, əks halda ingilis dilində açılır. Tətbiqin **EN / AZ** [dil seçimi](navigation.md) bu səhifələri dəyişmir. Əksinə isə keçir (eyni brauzerdə). Tətbiqdə hələ dil seçməmisinizsə, o, bu səhifələrdə seçdiyiniz dildə açılır (0.1.16-dan sonrakı versiyada). Səhifədə dil düyməsini indicə basmısınızsa, tətbiq həmin dildə açılır, tətbiqdə əvvəl başqa dil seçmiş olsanız da. Aşağıda hər yazı ingiliscə verilib, yanında Azərbaycan dilində qarşılığı. Şəkillər Azərbaycan dilindəki ekranı göstərir.

**Dəvət göndərmək:** bunu Administrator **Tənzimləmələr > İstifadəçilər və rollar** ekranında edir: e-poçt ünvanını yazın, rolları işarələyin və **Dəvət et** düyməsini (və ya Ctrl+Enter) sıxın. Siyahını yuxarıda statusa görə süzmək və ya e-poçt, ad üzrə axtarmaq olar. E-poçtu olmayan işçi dəvət edilmir: [onu özünüz yaradırsınız](#e-poçtu-olmayan-işçilər). Siyahıda gözləyən hər dəvətin bitmə vaxtı (şirkətin saat qurşağında) və vaxtının bitib-bitmədiyi görünür. **Yenidən göndər** yeni bitmə vaxtı olan yeni keçid göndərir, əvvəlki keçid işləməz olur; **Ləğv et** təsdiqdən sonra dəvəti geri götürür. Gözləyən dəvəti olan ünvana təkrar dəvət rədd edilir və onun üçün **Yenidən göndər** düyməsi göstərilir. Göndərmə məhduddur: susmaya görə bir şirkət 24 saatda 50 ünvana məktub göndərə bilər, eyni ünvana isə 60 dəqiqədə bir dəfə (**Yenidən göndər** də daxil). Limit aşıldıqda sorğu rədd edilir (`429`, `identity.invitation_rate_limited`) və heç nə göndərilmir. Hər iki rəqəmi serverin operatoru dəyişə bilər. Dəvət məktubunun özü Azərbaycan dilindədir, bitmə vaxtı Bakı vaxtı ilə yazılır.

**Üzvün rolları və girişi:** Administrator həmin ekranda aktiv üzvün sətrində **Rolları dəyiş** düyməsini (və ya F2) sıxır, rolları işarələyir və **Yadda saxla** düyməsini sıxır; yeni siyahı köhnəni əvəz edir. Administrator yalnız icazələri özündə də olan rolları verə bilər. **Rolları dəyiş** pəncərəsində qalan rollar söndürülmüş görünür, səbəbi ilə: "Bu rolu vermək üçün sizin icazəniz çatmır."; üzvdə belə rol artıq varsa, onun işarəsini götürmək olar. **Deaktiv et** təsdiqdən sonra üzvün şirkətə girişini bağlayır; deaktiv edilmiş üzvü yenidən aktiv etmək hələ mümkün deyil. Öz sətrinizdə bu düymələr görünmür və şirkətdə həmişə ən azı bir aktiv administrator qalır.

Səhifənin qalanı dəvəti **qəbul etməkdən** bəhs edir.

## İlkin şərtlər

- Şirkətin Administratoru sizi e-poçt ünvanınızla dəvət etməlidir.
- Dəvət standart olaraq **14 gün** etibarlıdır (1–30 gün arası qurula bilər).
- Yeni istifadəçisinizsə: dəvət linki özü şifrə qurmağa və e-poçtu təsdiqləməyə imkan verir — ayrıca qeydiyyat lazım deyil.
- Mövcud hesabınız varsa: daxil olun və `/Account/Invitations` səhifəsindən qəbul edin.

## Addımlar

### A. Yeni istifadəçi: dəvət linki ilə

1. **Məktubdakı linki açın** — `/Account/AcceptInvitation` səhifəsi (başlıq "Accept the invitation" — "Dəvəti qəbul et"). Səhifədə şirkətin adı, sizin e-poçtunuz və dəvət olunduğunuz rollar yazılır, altında iki sahə olur: "Your first and last name" ("Adınız və soyadınız") və "Choose a password (at least 12 characters)" — "Şifrə seçin (ən azı 12 simvol)". Sənədlərinizə bu ad yazılır; şirkət sizə artıq ad veribsə, o qalır. Administrator dəvəti bəzi anbarlarla məhdudlaşdırırsa, ən azı birini işarələməlidir, yoxsa dəvət göndərilmir.

   ![](../img/invitations/01-accept-form.png)

2. **Adınızı və şifrəni yazın** (demo: `Demo!Passw0rd#1`) və **"Save the password and accept" ("Şifrəni yadda saxla və qəbul et")** düyməsini basın. Başlıq "You have joined the company" ("Şirkətə qoşuldunuz") olur, uğur mesajı: "Your password is saved and you have joined the company." — "Şifrəniz saxlanıldı və şirkətə qoşuldunuz." Bu bir addımda üç iş görür: şifrə qurulur, e-poçt təsdiqlənir, üzvlük aktivləşir.

   ![](../img/invitations/02-accepted.png)

3. **"Open ErpCore" ("ErpCore-u aç") düyməsi ilə tətbiqə keçin.** Artıq daxil olmuş sessiya ilə şirkəti görürsünüz. Dəvət qəbul oluna bilməsə, başlıq "Invitation not accepted" ("Dəvət qəbul olunmadı") olur və səhifədə **My invitations** ("Dəvətlərim") ilə **Go to sign in** ("Daxil olma səhifəsinə keç") keçidləri görünür.

### B. Mövcud istifadəçi: dəvətlər səhifəsi

4. **Daxil olun və `/Account/Invitations` səhifəsini açın** (başlıq "Invitations" — "Dəvətlər"). "Invitations sent to …" ("… ünvanına gələn dəvətlər") sətri daxil olduğunuz ünvanı göstərir. Hər dəvət üçün şirkətin adı, "invited by …" ("… tərəfindən dəvət olunub") və "valid until …" ("… tarixinə qədər etibarlıdır") göstərilir. Gözləyən dəvət yoxdursa, səhifədə "No invitation is waiting for you." ("Sizi gözləyən dəvət yoxdur.") və "You will get an email when a new invitation arrives." ("Yeni dəvət gələndə e-poçtla xəbər veriləcək.") yazılır. **Back to ErpCore** ("ErpCore-a qayıt") tətbiqə qaytarır.

   ![](../img/invitations/03-invitations-list.png)

5. **"Your first and last name" ("Adınız və soyadınız") sahəsini doldurub "Accept" ("Qəbul et") düyməsini basın.** Uğur mesajı: "The invitation is accepted. The company is available at your next sign-in." — "Dəvət qəbul edildi. Şirkət növbəti girişinizdə əlçatan olacaq."

6. **Çıxıb yenidən daxil olun** — şirkət sessiyaya düşür və [şirkət seçimi](navigation.md) panelində görünür.

## Gözlənilən nəticə

- Yeni istifadəçi: şifrə + təsdiq + üzvlük bir addımda hazırdır, şirkətə daxil ola bilir.
- Mövcud istifadəçi: qəbuldan və yenidən girişdən sonra şirkətlər arasında keçid edə bilir.
- Dəvət göndərən şəxsin seçdiyi rol (məsələn Satış) qəbul edənə verilir; icazələr həmin rolun icazələridir.

## Tez-tez rast gəlinən xətalar

| Kod | Ekrandakı mesaj | Səbəb və həll |
|---|---|---|
| `identity.invitation_link_invalid` | "This link is no longer valid. Ask for a new invitation." | Link köhnəlib, dəvət geri alınıb və ya artıq istifadə olunub. Səhifə qəsdən heç bir detal vermir — şirkətdən yeni dəvət istəyin. |
| `identity.invitation_expired` | "This invitation has expired. Ask the company to send it again." | Dəvətin müddəti bitib (standart 14 gün). Dəvətlər səhifəsində belə dəvət "Accept" düyməsi olmadan görünür. |
| `identity.invitation_not_found` | "This invitation is not valid any more." | Dəvət sizin hesabınıza aid deyil və ya silinib. |
| `identity.invalid_password` | "The password must have at most 128 characters." və ya Identity-nin mesajı (məsələn "Passwords must be at least 12 characters.") | Şifrə 12 simvoldan qısa və ya 128-dən uzundur, yaxud onda böyük hərf, kiçik hərf, rəqəm və ya xüsusi simvol çatışmır. |
| (sürət limiti, 429) | "Too many attempts. Try again later." | Hesab səhifələrinin limiti: bir ünvan üçün 60 saniyədə 10 sorğu, bir e-poçt üçün 300 saniyədə 5 sorğu. |

Qeyd: şifrəsi olan istifadəçi dəvət linkindən istifadə edə bilməz — link yalnız şifrəsiz (yeni) istifadəçilər üçündür; mövcud istifadəçi B yolunu izləyir.

## İstifadəçilər və rollar ekranı

**Tənzimləmələr > İstifadəçilər və rollar** açın. Siyahını `identity.members.read` icazəsi ilə görürsünüz; dəvət etmək və üzvləri dəyişmək üçün `identity.members.manage` lazımdır (`IdentityPermissions.cs`). Birincisi yoxdursa, ekranda "Bu şirkətin üzvlərini görmək üçün icazəniz yoxdur." yazılır.

1. Yuxarıdakı **İstifadəçi dəvət et** qutusunda e-poçt ünvanı, rollar və **Dəvət et** (Ctrl+Enter) var. Qutu yalnız üzvləri idarə edə və rolları oxuya bilən istifadəçiyə göstərilir.
2. Siyahının sütunları: **İstifadəçi**, **Rollar**, **Anbarlar** ([üzvü anbarlarla məhdudlaşdırmaq](several-shops.md)), **Satış limiti** ([aşağıda](#üzvün-satış-limiti)), **Vəziyyət**, **Dəvətin bitmə vaxtı** və **Əməliyyatlar**. Üzvləri idarə edə bilmirsinizsə, **Əməliyyatlar** sütunu yoxdur. Siyahıda son giriş vaxtı yoxdur. E-poçtla daxil olanın ünvanı, işçinin isə istifadəçi adı və adı göstərilir.
3. Status **Aktiv**, **Dəvət gözləyir**, **Dəvətin vaxtı bitib**, **Deaktiv edilib** və ya **Dəvət ləğv edilib** olur, hərəsinin öz işarəsi var. Siyahının altındakı izah gözləyən və deaktiv statusların mənasını verir.
4. **Vəziyyət** və **E-poçt və ya ad üzrə axtar** yüklənmiş siyahını seçdikcə və ya yazdıqca süzür. Yanındakı say göstərilən sətirlərin və bütün aktiv üzvlərin sayıdır ("5 qeyd · 3 aktiv"). Uyğun sətir yoxdursa, "Bu filtrlərə uyğun istifadəçi yoxdur." yazılır.
5. Yuxarı və aşağı ox düymələri sətirlər arasında keçir. **F2** seçilmiş sətirdə **Rolları dəyiş** pəncərəsini açır (başqa aktiv üzv üçün).
6. Öz aktiv sətrinizdə "Öz girişiniz burada dəyişdirilmir" yazılır.

Deaktiv edilmiş üzvü yenidən aktiv etmək üçün düymə yoxdur.

### E-poçtu olmayan işçilər

E-poçtu olmayan satıcı və ya anbardar istifadəçi adı ilə daxil olur. Ad `kassir1@482915` kimidir: `@`-dan sonrakı 6 rəqəm şirkətinizin daxil olma kodudur və başlığın altında yazılır (ilk işçi yaradılandan sonra).

1. **Yeni işçi** düyməsini sıxın. Düymə üzvləri idarə edə və rolları oxuya bilən istifadəçiyə göstərilir.
2. **Ad və soyad**, **İstifadəçi adı** (3–32 simvol: a–z, rəqəm, nöqtə, alt xətt, tire), rollar və anbarları yazın. Əvvəlcədən **Kassir** işarələnir. İşarələnən rol kassada pul alırsa və ya mağaza xərci yazırsa və heç bir rol şirkətin pulunu ödəmirsə, **Yalnız seçilmiş anbarlar** seçilmiş olur; bu halda şirkətin yeganə aktiv anbarı da işarələnmiş olur. İstifadəçiləri və ya şirkəti idarə edən rollar e-poçtsuz işçiyə verilmir. İşarələnən rol sata bilirsə, ən aşağı qiyməti seçin: qiymət növü və ən böyük endirimlə **Qiymət həddi**, ya da **Həddi yoxdur**. Heç biri əvvəlcədən seçilmir.
3. **İşçini yarat** sıxın. İlk şifrə **yalnız bu pəncərədə** göstərilir. **Vərəqi çap et** sıxın və vərəqi işçiyə verin. Pəncərəni **Bağla** ilə bağlayandan sonra şifrəni bir daha görmək olmur.
4. İşçi vərəqdəki ünvanı açır, istifadəçi adı ilə ilk şifrəni yazır və dərhal öz şifrəsini seçir (ən azı 10 simvol; içində istifadəçi adı olmasın, hamının bildiyi sadə şifrə olmasın). İlk şifrə bir dəfə işləyir və verildiyi gündən sonra 7 gün etibarlıdır.

Daxil olma səhifəsi kompüterdə şirkət kodunu xatırlayır, ona görə növbəti dəfə `kassir1` yazmaq kifayətdir. Səhifədəki **Kodu unut** bunu ləğv edir.

İşçi şifrəsini unudubsa və ya vaxtı bitibsə, sətrində **Yeni ilk şifrə** sıxın. Köhnə şifrə dərhal işləmir və açıq girişlər bağlanır. Düymə yalnız bunu etməyə icazəniz olan sətirdə görünür. Deaktiv edilmiş işçi geri qaytarılmır: yenidən işləyirsə, başqa istifadəçi adı ilə yeni işçi yaradın.

Bir şirkətdə ən çox 200 aktiv işçi ola bilər və bir gündə ən çox 30 işçi yaradılır.

### Üzvün satış limiti

Satış limiti üzvün sata biləcəyi ən aşağı qiymətdir: qiymət növündəki qiymətdən ən böyük endirim çıxılır. **Satış limiti** dəvət edilmiş və ya aktiv üzv üçün göstərilir, özünüz və administrator üçün yox.

1. Üzvün sətrində **Satış limiti** düyməsini basın.
2. **Qiymətə limit qoy** seçin.
3. **Qiymət növü** seçin. Birinci bənd şirkətin əsas qiymət növüdür (satış vaxtı hansı əsasdırsa, o). Maya dəyəri qiymət növü təklif edilmir.
4. **Ən böyük endirim, %** yazın: 0-dan 100-ə qədər, ən çox iki onluq rəqəm. Boş saxlasanız, 0 sayılır. Xanaların altındakı nümunə qiyməti 100 olan malın ən aşağı qiymətini göstərir.
5. **Yadda saxla** (Ctrl+S) basın. Limit üzvün növbəti əməliyyatından qüvvədədir.

Limiti götürmək üçün onu açın, **Limit yoxdur** seçin və **Yadda saxla** basın.

Siyahıdakı **Satış limiti** sütunu hər üzvün limitini göstərir: qiymət növü və ən böyük endirim, **Limit yoxdur**, ya da bütün icazələri olan üzv (məsələn, administrator) üçün **Limit qoyulmur**. Deaktiv edilmiş üzvdə yadda saxlanılmış limit yenə görünür. İstifadəçilərə yalnız baxa bilən şəxs sütunu görür, düymələri yoxdur.

Rolu limitdən aşağı satmağa icazə verən üzvdə yadda saxlanılan limit tətbiq edilmir və pəncərə bunu yazır. Limitli üzvün sifariş və qaimədə nə edə bildiyi: [üzvün ən aşağı satış qiyməti](api-appendix.md#üzvün-ən-aşağı-satış-qiyməti).

## Əlaqəli səhifələr

- [getting-started.md](getting-started.md) — öz hesabını yaratmaq
- [account.md](account.md) — şifrə bərpası
- [navigation.md](navigation.md) — şirkət dəyişmək
- [not-yet-on-screen.md](not-yet-on-screen.md) — rol və icazələrin idarəsi
