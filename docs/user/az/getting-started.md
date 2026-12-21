# İlk dəfə: hesab yaratmaq və daxil olmaq

## Məqsəd

ErpCore-da şirkətinizi qeydiyyatdan keçirmək, e-poçtunuzu təsdiqləmək və sistemə ilk dəfə daxil olmaq. Bu səhifədəki bütün şəkillər uydurma AZ şirkəti **"Az Demo Trading MMC"** (AZN, VÖEN 1234567890, owner@az-demo.example.com) üzərində çəkilib.

**Dil qeydi:** hesab səhifələrinin hər birinin aşağısında öz **Azərbaycanca / English** seçimi var. Seçiminiz bu brauzerdə yadda qalır; seçim edənə qədər brauzer Azərbaycan dilini ingilis dilindən üstün tutursa səhifələr Azərbaycan dilində, əks halda ingilis dilində açılır. Tətbiqin **EN / AZ** [dil seçimi](navigation.md) bu səhifələri dəyişmir. Aşağıda hər yazı ingiliscə verilib, yanında Azərbaycan dilində qarşılığı. Hesab səhifələrinin şəkilləri əvvəlki quruluşu göstərir.

## İlkin şərtlər

- Heç bir rol və ya icazə tələb olunmur — qeydiyyat açıqdır.
- Bir şirkət adı, ölkə kodu (ISO 3166, məsələn `AZ`), əsas valyuta (ISO 4217, məsələn `AZN`), e-poçt ünvanı və ən azı **12 simvolluq** şifrə lazımdır.
- VÖEN isteğe bağlıdır; AZ üçün 10 rəqəmli VÖEN yazıla bilər.
- Demo quraşdırmada yeganə şifrə README-dəki ictimai demo şifrəsidir: `Demo!Passw0rd#1`.

## Addımlar

Serverin operatoru qeydiyyatı bağlaya bilər (`Identity:SignUp:Enabled=false`). Onda giriş səhifəsində **Create an account** ("Hesab yaradın") keçidi olmur, qeydiyyat səhifəsinin başlığı isə "Sign-up is closed" ("Qeydiyyat bağlıdır") olur: səhifə serverdə yeni şirkət yaradılmadığını yazır və **I already have an account** ("Artıq hesabım var") ilə **My invitations** ("Dəvətlərim") keçidlərini göstərir. Şirkətinizin administratorundan dəvət istəyin.

1. **Qeydiyyat səhifəsini açın:** `/Account/SignUp` (başlıq: "Create company and account" — "Şirkət və hesab yarat"). Boş forma belə görünür:

   ![](../img/getting-started/01-signup-empty.png)

2. **Formanı doldurun.** Sahələrin ingiliscə adları və mənası:
   - "Company name" — şirkətin adı: `Az Demo Trading MMC`
   - "Country (ISO 3166, e.g. PL)" — ölkə kodu: `AZ`
   - "Base currency (ISO 4217, e.g. PLN)" — əsas valyuta: `AZN`
   - "Tax ID (optional)" — vergi nömrəsi (VÖEN, isteğe bağlı): `1234567890`
   - "Your email" — sizin e-poçtunuz: `owner@az-demo.example.com`
   - "Password (at least 12 characters)" — şifrə (ən azı 12 simvol): `Demo!Passw0rd#1`

   ![](../img/getting-started/02-signup-filled.png)

3. **"Create account" ("Hesab yarat") düyməsini basın.** Formanın yerində "Check your email" ("E-poçtunuzu yoxlayın") başlığı, "Check your email: the message holds the link that activates the account." — "E-poçtunuzu yoxlayın: məktubda hesabı aktivləşdirən keçid var." mesajı və "The link is valid for 24 hours." ("Keçid 24 saat qüvvədədir.") yazısı görünür; altında **No email? Send it again** ("Məktub gəlmədi? Yenidən göndər") və **Back to sign in** ("Daxil olma səhifəsinə qayıt") keçidləri var.

   ![](../img/getting-started/03-signup-done.png)

4. **E-poçtdakı təsdiq linkini açın.** Link `/Account/ConfirmEmail` səhifəsinə aparır: "Email confirmed" ("E-poçt təsdiqləndi") başlığı, "Your email address is confirmed. You can sign in now." — "E-poçt ünvanınız təsdiqləndi. İndi daxil ola bilərsiniz." mesajı və **Sign in** ("Daxil ol") düyməsi görünür. Link işləməsə, başlıq "Confirmation failed" ("Təsdiq alınmadı") olur və **Send a new link** ("Yeni keçid göndər") təkrar göndərmə səhifəsini açır. Təsdiq olmadan giriş mümkün deyil.

   ![](../img/getting-started/04-email-confirmed.png)

   Demo quraşdırmada real SMTP yoxdur: məktublar tətbiqin jurnalına (log) yazılır, link oradan götürülür. Production-da məktub həqiqətən göndərilir. Linkdəki token birdəfəlikdir və heç vaxt başqası ilə paylaşılmamalıdır.

5. **Giriş səhifəsində daxil olun:** `/Account/Login` (başlıq "Sign in" — "Daxil ol"). "Email" və "Password" sahələrini doldurub "Sign in" düyməsini basın. SPA-ya daxil olmamışdan əvvəl sizi `/bff/login` yönləndirməsi qarşılayır.

   ![](../img/getting-started/05-login.png)

6. **İlk ekran.** Girişdən sonra **Satış > Satış sənədləri**, yəni [sənəd jurnalı](sales-documents.md) açılır; yuxarıda panel və bölmələr zolağı var ([naviqasiya](navigation.md)). Aşağıdakı şəkil müştəri siyahısını açan əvvəlki quruluşu göstərir.

   ![](../img/getting-started/06-first-screen.png)

7. **Çıxış.** Yuxarı sağdakı istifadəçi düyməsini (e-poçtunuz və onun ilk hərfi dairədə) basın və açılan menyuda **"Çıxış"** (ingiliscə "Log out") bəndini seçin — giriş səhifəsinə qayıdırsınız. PR #201-ə qədər "Log out" sessiya panelində ayrı düymə idi.

   ![](../img/getting-started/07-logged-out.png)

## Gözlənilən nəticə

- Şirkət yaradıldı, siz onun ilk **Admin** istifadəçisisiniz (bütün icazələr).
- E-poçt təsdiqləndi, giriş işləyir, çıxışdan sonra yenidən daxil ola bilərsiniz.
- Şirkətdə dörd hazır rol var: Admin, Accountant, Sales, Warehouse — rollar haqqında ətraflı [navigation](navigation.md) və [not-yet-on-screen](not-yet-on-screen.md) səhifələrində.

## Tez-tez rast gəlinən xətalar

Mesajlar cədvəldə ingiliscə verilib (Azərbaycan dilli brauzerdə tərcüməsi görünür); kodlar serverin dəqiq xəta kodlarıdır.

| Kod | Ekrandakı mesaj | Səbəb və həll |
|---|---|---|
| `identity.invalid_company_name` | "The company name must have 1 to 200 characters and no control characters." | Şirkət adı boşdur və ya 200 simvoldan uzundur. |
| `identity.invalid_country` | "The country must be a two-letter ISO 3166 code such as PL." | Ölkə kodu iki hərfli deyil (məsələn `AZ`). |
| `identity.invalid_currency` | "The currency must be a three-letter ISO 4217 code such as PLN." | Valyuta kodu üç hərfli deyil (məsələn `AZN`). |
| `identity.invalid_tax_id` | "The tax ID must have at most 50 characters." | VÖEN sahəsi 50 simvoldan uzundur. |
| `identity.invalid_email` | "The email address must have 1 to 254 characters." | E-poçt boşdur və ya çox uzundur. |
| `identity.invalid_password` | "The password must have at most 128 characters." və ya Identity-nin öz mesajı (məsələn "Passwords must be at least 12 characters.") | Şifrə 12 simvoldan qısadır və ya 128-dən uzundur. |
| `identity.email_taken` | (səhifədə görünmür) | Ünvan artıq mövcuddur: səhifə yeni hesabla eyni "Check your email…" cavabını verir, mövcud hesabın sahibinə isə ayrıca məktub gedir. |
| `identity.email_not_confirmed` | "Confirm your email address first: the link is in the message you received." (giriş səhifəsində əlavə: "You can ask for a new link below.") | E-poçt təsdiqlənməyib; [account](account.md) səhifəsindən yeni link istəyin. |
| `identity.invalid_credentials` | "The email address or the password is not correct, or there were too many attempts. Try again later or reset your password." | E-poçt və ya şifrə səhvdir, ya da çox uğursuz cəhd olub. Səhifə hər halda eyni cavabı verir. Bir cihazdan 5 uğursuz cəhddən sonra hesaba həmin cihazdan 15 dəqiqə girmək olmur; istənilən cihazlardan cəmi 20 uğursuz cəhddən sonra hesab 15 dəqiqə kilidlənir. Gözləyin və ya şifrəni sıfırlayın. |
| `identity.invalid_token` | "The link is not valid any more. Ask for a new one." | Təsdiq linki köhnəlib və ya səhvdir; yeni link istəyin. |

**Sürət limiti (429):** hesab səhifələri bir ünvan üçün **60 saniyədə 10 sorğu**, bir e-poçt üçün **300 saniyədə 5 sorğu** buraxır. Limit dolanda səhifə "Too many attempts. Try again later." ("Həddən artıq cəhd edildi. Sonra yenidən yoxlayın.") mesajını və 429 statusunu qaytarır. Bir dəqiqə gözləyin.

## Əlaqəli səhifələr

- [first-day.md](first-day.md) — ilk gün, addım-addım
- [account.md](account.md) — şifrə bərpası və təsdiq linkinin təkrar göndərilməsi
- [invitations.md](invitations.md) — dəvətlə qoşulmaq
- [navigation.md](navigation.md) — ekranlar, naviqasiya və şirkət dəyişmək
