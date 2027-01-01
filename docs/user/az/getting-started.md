# İlk dəfə: hesab yaratmaq və daxil olmaq

## Məqsəd

ErpCore-da şirkətinizi qeydiyyatdan keçirmək, e-poçtunuzu təsdiqləmək və sistemə ilk dəfə daxil olmaq. Bu səhifədəki bütün şəkillər uydurma AZ şirkəti **"Az Demo Trading MMC"** (AZN, VÖEN 1234567890, owner@az-demo.example.com) üzərində çəkilib.

**Dil qeydi:** hesab səhifələrinin hər birinin aşağısında öz **Azərbaycanca / English** seçimi var. Seçiminiz bu brauzerdə yadda qalır; seçim edənə qədər brauzer Azərbaycan dilini ingilis dilindən üstün tutursa səhifələr Azərbaycan dilində, əks halda ingilis dilində açılır. Tətbiqin **EN / AZ** [dil seçimi](navigation.md) bu səhifələri dəyişmir. Əksinə isə keçir (eyni brauzerdə). Tətbiqdə hələ dil seçməmisinizsə, o, bu səhifələrdə seçdiyiniz dildə açılır (0.1.16-dan sonrakı versiyada). Səhifədə dil düyməsini indicə basmısınızsa, tətbiq həmin dildə açılır, tətbiqdə əvvəl başqa dil seçmiş olsanız da. Aşağıda hər yazı ingiliscə verilib, yanında Azərbaycan dilində qarşılığı. Şəkillər Azərbaycan dilindəki ekranı göstərir.

## İlkin şərtlər

- Heç bir rol və ya icazə tələb olunmur — qeydiyyat açıqdır.
- ErpCore işləməlidir. Windows kompüterində əvvəlcə Docker Desktop-u işə salın və [On Windows](../../self-hosting.md#on-windows) bölməsini izləyin (səhifə ingiliscədir).
- Bir şirkət adı, ölkə, əsas valyuta, "Şirkət ƏDV ödəyicisidir?" sualının cavabı (ödəyicidirsə, VÖEN), adınız və soyadınız, e-poçt ünvanı və 12–128 simvolluq şifrə lazımdır; şifrədə latın əlifbasının böyük və kiçik hərfi, rəqəm və xüsusi simvol olmalıdır.
- VÖEN (AZ üçün 10 rəqəmli) şirkət ƏDV ödəyicisidirsə məcburidir, ən çox 20 simvoldur; əks halda boş saxlaya bilərsiniz.
- Demo quraşdırmada yeganə şifrə README-dəki ictimai demo şifrəsidir: `Demo!Passw0rd#1`.

## Addımlar

Serverin operatoru qeydiyyatı bağlaya bilər (`Identity:SignUp:Enabled=false`). Onda giriş səhifəsində **Create an account** ("Hesab yaradın") keçidi olmur, qeydiyyat səhifəsinin başlığı isə "Sign-up is closed" ("Qeydiyyat bağlıdır") olur: səhifə serverdə yeni şirkət yaradılmadığını yazır və **I already have an account** ("Artıq hesabım var") ilə **My invitations** ("Dəvətlərim") keçidlərini göstərir. Şirkətinizin administratorundan dəvət istəyin.

1. **Qeydiyyat səhifəsini açın:** `/Account/SignUp` (başlıq: "Create company and account" — "Şirkət və hesab yarat"). Boş forma belə görünür:

   ![](../img/getting-started/01-signup-empty.png)

2. **Formanı doldurun.** Sahələrin ingiliscə adları və mənası:
   - "Company name" ("Şirkətin adı") — şirkətin adı: `Az Demo Trading MMC`
   - "Country" ("Ölkə") — siyahıdan ölkə: **Azərbaycan** (əvvəlcədən seçilib). Siyahıda bütün ölkələr var: əvvəlcə Azərbaycan, Polşa, Ukrayna və Almaniya, sonra qalanları əlifba sırası ilə. ƏDV dərəcələri yalnız bu ilk dörd ölkə üçün hazırdır. Başqa ölkənin şirkətini yaratmaq olur, amma ora hələ məhsul əlavə etmək olmur. Səhifə bunu siyahının altında yazır: "ƏDV dərəcələri Azərbaycan, Polşa, Ukrayna və Almaniya üçün hazırdır. Başqa ölkələrdə hələ məhsul əlavə etmək olmur."
   - "Base currency" ("Əsas valyuta") — siyahıdan əsas valyuta: `AZN` (əvvəlcədən seçilib). Siyahıda bütün valyutalar var: əvvəlcə AZN, PLN, UAH, EUR və USD, sonra qalanları koduna görə. Sonradan dəyişmək olmur. Pul (yekunlar, ödənişlər, qalıqlar) bütün valyutalarda iki onluq rəqəmlə saxlanılır. Üç onluq rəqəmi olan valyutada (məsələn, KWD, BHD, JOD) məbləğlərdə üçüncü rəqəmdən istifadə etmək olmur: ikidən artıq onluq rəqəmi olan ödəniş qəbul edilmir. Qiymətlərdə dörd onluq rəqəmə qədər ola bilər.
   - "Does the company pay VAT?" ("Şirkət ƏDV ödəyicisidir?") — **Bəli** və ya **Xeyr**; əvvəlcədən heç biri seçilməyib. **Bəli** olduqda Azərbaycan şirkəti 18 % əsas ƏDV dərəcəsi ilə başlayır. **Xeyr** olduqda heç bir sənədə ƏDV əlavə olunmur.
   - "Tax ID" ("VÖEN") — vergi nömrəsi; şirkət ƏDV ödəyicisidirsə məcburidir, ən çox 20 simvol: `1234567890`
   - "Your first and last name" ("Adınız və soyadınız") — adınız: `Leyla Aliyeva`. Sənədlərinizə bu ad yazılır. Ondan işçi kartınız yaranır, ona görə proqram ilk sənəddə adı soruşmur.
   - "Your email" ("E-poçt ünvanınız") — sizin e-poçtunuz: `owner@az-demo.example.com`
   - "Password" ("Şifrə") — şifrə: `Demo!Passw0rd#1` (qayda sahənin altında yazılıb)

   ![](../img/getting-started/02-signup-filled.png)

3. **"Create account" ("Hesab yarat") düyməsini basın.** Formanın yerində "Check your email" ("E-poçtunuzu yoxlayın") başlığı, "Check your email: the message holds the link that activates the account." — "E-poçtunuzu yoxlayın: məktubda hesabı aktivləşdirən keçid var." mesajı və "The link is valid for 24 hours." ("Keçid 24 saat qüvvədədir.") yazısı görünür; altında **No email? Send it again** ("Məktub gəlmədi? Yenidən göndər") və **Back to sign in** ("Daxil olma səhifəsinə qayıt") keçidləri var.

   ![](../img/getting-started/03-signup-done.png)

4. **E-poçtdakı təsdiq linkini açın.** Link `/Account/ConfirmEmail` səhifəsinə aparır (başlıq "Confirm your email address" — "E-poçt ünvanınızı təsdiqləyin"). Linki açmaq hələ heç nəyi təsdiqləmir: "The password you chose at sign-up" ("Qeydiyyat zamanı seçdiyiniz şifrə") sahəsinə şifrənizi yazın və **Confirm the address** ("Ünvanı təsdiqlə") düyməsini basın. "Email confirmed" ("E-poçt təsdiqləndi") başlığı, "Your email address is confirmed. You can sign in now." — "E-poçt ünvanınız təsdiqləndi. İndi daxil ola bilərsiniz." mesajı və **Sign in** ("Daxil ol") düyməsi görünür. Şifrəni bilmirsinizsə (məsələn, ünvanınızla başqası qeydiyyatdan keçib), **I do not know that password** ("Həmin şifrəni bilmirəm") keçidi ilə şifrəni bərpa edin: bərpa ünvanı da təsdiqləyir. Qeydiyyatdan siz keçməmisinizsə, heç nə etməyin. Link artıq işləmirsə, başlıq "Confirmation failed" ("Təsdiq alınmadı") olur və **Send a new link** ("Yeni keçid göndər") təkrar göndərmə səhifəsini açır. Təsdiq olmadan giriş mümkün deyil.

   ![](../img/getting-started/04-email-confirmed.png)

   Demo quraşdırmada real SMTP yoxdur: məktublar tətbiqin jurnalına (log) yazılır, link oradan götürülür. Production-da məktub həqiqətən göndərilir. Linki heç vaxt başqası ilə paylaşmayın. Təsdiqdən sonra onu yenidən açsanız, yalnız ünvanın təsdiqləndiyi göstərilir.

5. **Giriş səhifəsində daxil olun:** `/Account/Login` (başlıq "Sign in" — "Daxil ol"). "Email or user name" ("E-poçt və ya istifadəçi adı") və "Password" ("Şifrə") sahələrini doldurub "Sign in" ("Daxil ol") düyməsini basın. E-poçtu olmayan işçi istifadəçi adını yazır (bax [invitations.md](invitations.md#e-poçtu-olmayan-işçilər)). Şəkil köhnədir: orada sahə "E-poçt" adlanır. SPA-ya daxil olmamışdan əvvəl sizi `/bff/login` yönləndirməsi qarşılayır.

   ![](../img/getting-started/05-login.png)

6. **İlk ekran.** Girişdən sonra **Satış > Satış sənədləri**, yəni [sənəd jurnalı](sales-documents.md) açılır; yuxarıda panel və bölmələr zolağı var ([naviqasiya](navigation.md)).

   ![](../img/getting-started/06-first-screen.png)

7. **Çıxış.** Yuxarı sağdakı istifadəçi düyməsini (dairədə e-poçtunuzun ilk hərfi) basın və açılan menyuda **"Çıxış"** (ingiliscə "Log out") bəndini seçin — giriş səhifəsinə qayıdırsınız. PR #201-ə qədər "Log out" sessiya panelində ayrı düymə idi.

   ![](../img/getting-started/07-logged-out.png)

## Gözlənilən nəticə

- Şirkət yaradıldı, siz onun ilk **Administrator** istifadəçisisiniz (bütün icazələr).
- E-poçt təsdiqləndi, giriş işləyir, çıxışdan sonra yenidən daxil ola bilərsiniz.
- Şirkətdə səkkiz hazır rol var: Administrator, Mühasib, Kassir, Satış, Satıcı-menecer, Mağaza xərci, Anbar, Qiymət redaktoru — rollar haqqında ətraflı [navigation](navigation.md) və [not-yet-on-screen](not-yet-on-screen.md) səhifələrində.

## Tez-tez rast gəlinən xətalar

Mesajlar cədvəldə ingiliscə verilib (Azərbaycan dilli brauzerdə tərcüməsi görünür); kodlar serverin dəqiq xəta kodlarıdır.

| Kod | Ekrandakı mesaj | Səbəb və həll |
|---|---|---|
| `identity.invalid_company_name` | "The company name must have 1 to 200 characters and no control characters." | Şirkət adı 200 simvoldan uzundur. Boş sahədə "Şirkət və hesab məlumatlarını doldurun." yazılır. |
| `identity.invalid_country` | "The country must be a two-letter ISO 3166 code such as PL." | Ölkə kodu iki hərfli deyil (məsələn `AZ`). |
| `identity.invalid_currency` | "The currency must be a three-letter ISO 4217 code such as PLN." | Valyuta kodu üç hərfli deyil (məsələn `AZN`). |
| `identity.invalid_tax_id` | "The tax ID must have at most 20 characters." | VÖEN sahəsi 20 simvoldan uzundur. |
| `identity.tax_id_required` | "A company that pays VAT needs its tax ID: write it, or answer that the company does not pay VAT." | "Bəli" seçilib, VÖEN isə boşdur. |
| `identity.invalid_email` | "The email address must have 1 to 254 characters." | E-poçt çox uzundur. Boş sahədə "Şirkət və hesab məlumatlarını doldurun." yazılır. |
| `identity.invalid_password` | "The password must have at most 128 characters." və ya Identity-nin öz mesajı (məsələn "Passwords must be at least 12 characters.") | Şifrə 12 simvoldan qısa və ya 128-dən uzundur, yaxud onda böyük hərf, kiçik hərf, rəqəm və ya xüsusi simvol çatışmır. |
| `identity.email_taken` | (səhifədə görünmür) | Ünvan artıq mövcuddur: səhifə yeni hesabla eyni "Check your email…" cavabını verir, mövcud hesabın sahibinə isə ayrıca məktub gedir. |
| `identity.email_not_confirmed` | "Confirm your email address first: the link is in the message you received." (giriş səhifəsində əlavə: "You can ask for a new link below.") | E-poçt təsdiqlənməyib; [account](account.md) səhifəsindən yeni link istəyin. |
| `identity.invalid_credentials` | "The email, user name or password is not correct, or there were too many attempts. Try again in a while. A worker asks the administrator for a new first password; with an email you can reset your password." | E-poçt, istifadəçi adı və ya şifrə səhvdir, ya da çox uğursuz cəhd olub. Səhifə hər halda eyni cavabı verir. Bir şəbəkə ünvanından 5 uğursuz cəhddən sonra hesaba həmin ünvandan 15 dəqiqə girmək olmur; istənilən ünvanlardan cəmi 20 uğursuz cəhddən sonra hesab 15 dəqiqə kilidlənir. Bir internet bağlantısından istifadə edən kompüterlərin ünvanı birdir. Gözləyin və ya şifrəni sıfırlayın; istifadəçi adı ilə daxil olan işçi administratordan yeni ilk şifrə istəyir. |
| `identity.invalid_token` | "The link is not valid any more. Ask for a new one." | Təsdiq linki köhnəlib və ya səhvdir; yeni link istəyin. |

**Sürət limiti (429):** giriş səhifəsi və işçinin şifrə seçdiyi səhifə bir ünvan üçün **60 saniyədə 30 sorğu**, qalan hesab səhifələri **10 sorğu** buraxır. Bir e-poçt üçün də **300 saniyədə 5 sorğu** limiti var (giriş səhifəsində: bir ünvandan bir e-poçt və ya istifadəçi adı üçün). Limit dolanda səhifə "Too many attempts. Try again later." ("Həddən artıq cəhd edildi. Sonra yenidən yoxlayın.") mesajını və 429 statusunu qaytarır. Ünvan limiti üçün bir dəqiqə, e-poçt limiti üçün beş dəqiqəyədək gözləyin.

## Əlaqəli səhifələr

- [first-day.md](first-day.md) — ilk gün, addım-addım
- [account.md](account.md) — şifrə bərpası və təsdiq linkinin təkrar göndərilməsi
- [invitations.md](invitations.md) — dəvətlə qoşulmaq
- [navigation.md](navigation.md) — ekranlar, naviqasiya və şirkət dəyişmək
