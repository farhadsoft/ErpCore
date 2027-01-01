# Hesab: şifrə bərpası və e-poçt təsdiqi

## Məqsəd

Şifrəni unutmusunuzsa bərpa etmək, təsdiq məktubu gəlməyibsə yenidən göndərmək. Şəkillər "Az Demo Trading MMC" şirkətinin sahibi `owner@az-demo.example.com` üzərində çəkilib.

**Dil qeydi:** hesab səhifələrinin hər birinin aşağısında öz **Azərbaycanca / English** seçimi var. Seçiminiz bu brauzerdə yadda qalır; seçim edənə qədər brauzer Azərbaycan dilini ingilis dilindən üstün tutursa səhifələr Azərbaycan dilində, əks halda ingilis dilində açılır. Tətbiqin **EN / AZ** [dil seçimi](navigation.md) bu səhifələri dəyişmir. Əksinə isə keçir (eyni brauzerdə). Tətbiqdə hələ dil seçməmisinizsə, o, bu səhifələrdə seçdiyiniz dildə açılır (0.1.16-dan sonrakı versiyada). Səhifədə dil düyməsini indicə basmısınızsa, tətbiq həmin dildə açılır, tətbiqdə əvvəl başqa dil seçmiş olsanız da. Qeydiyyatı təsdiqləmə, təsdiqin təkrar göndərilməsi, şifrənin sıfırlanması və "hesab artıq var" məktubları Azərbaycan səhifəsindən istifadə etmisinizsə Azərbaycan dilində, əks halda ingilis dilində gəlir; dəvətlər və qaimə PDF-ləri bundan dəyişmir. Azərbaycan məktub mətnini ana dilində oxuyan yoxlamayıb. Aşağıda hər yazı ingiliscə verilib, yanında Azərbaycan dilində qarşılığı. Şəkillər Azərbaycan dilindəki ekranı göstərir.

## İlkin şərtlər

- Rol və ya icazə tələb olunmur.
- Şifrə bərpası şifrəsi olan hesab üçün işləyir (təsdiqlənmiş və ya təsdiqlənməmiş); bərpa keçidindən istifadə ünvanı da **təsdiqləyir**. Yalnız dəvət olunmuş şəxs ilk şifrəni dəvət keçidi ilə qurur.
- Hesab səhifələrində sürət limiti var: bir ünvan üçün 60 saniyədə 10 sorğu (giriş səhifəsində 30), bir e-poçt üçün 300 saniyədə 5 sorğu (aşağıya baxın). Təsdiq linki `/Account/ConfirmEmail` üçün ayrıca bucket var — 60 saniyədə 10 sorğu (`auth-confirm`, PR #172) — ona görə e-poçt təsdiqi giriş limitini xərcləmir, əksinə də eyni qayda işləyir.

**İstifadəçi adı ilə daxil olan işçilərin** e-poçtu yoxdur, ona görə bu addımlar onlar üçün deyil. Şifrəni unudan işçi administratordan **Yeni ilk şifrə** basmasını istəyir (bax [invitations.md](invitations.md#e-poçtu-olmayan-işçilər)). "Şifrəni bərpa et" səhifəsi də bunu yazır.

## Addımlar

### Şifrəni bərpa etmək

1. **`/Account/ForgotPassword` səhifəsini açın** (başlıq "Reset your password" — "Şifrəni bərpa et"). "Email" sahəsinə ünvanınızı yazın:

   ![](../img/account/01-forgot-password.png)

2. **"Send a reset link" ("Bərpa keçidi göndər") düyməsini basın.** Başlıq "Link sent" ("Keçid göndərildi") olur, mesajın altında "The link is valid for 24 hours." ("Keçid 24 saat qüvvədədir.") yazılır. Cavab həmişə eynidir: "If that address belongs to an account, a reset link is on its way." — "Bu ünvana aid hesab varsa, bərpa keçidi göndərilir." Bu qəsdən belədir: səhifə hansı ünvanların mövcud olduğunu açıqlamır.

3. **Məktubdakı linki açın** — `/Account/ResetPassword` səhifəsi (başlıq "New password" — "Yeni şifrə"). "New password (at least 12 characters)" sahəsinə yeni şifrəni yazın (demo: `Demo!Passw0rd#1`):

   ![](../img/account/02-reset-password.png)

4. **"Save the password" ("Şifrəni yadda saxla") düyməsini basın.** Uğur: "Password changed" ("Şifrə dəyişdirildi") başlığı və "The password is saved. You can sign in now." — "Şifrə saxlanıldı. İndi daxil ola bilərsiniz." **Go to sign in** ("Daxil olma səhifəsinə keç") düyməsi ilə giriş səhifəsinə keçin.

### Təsdiq məktubunu təkrar göndərmək

5. **`/Account/ResendConfirmation` səhifəsini açın** (başlıq "Resend the confirmation email" — "Təsdiq məktubunu yenidən göndər"). "Email" sahəsini doldurun:

   ![](../img/account/03-resend-confirmation.png)

6. **"Send the link again" ("Keçidi yenidən göndər") düyməsini basın.** Başlıq "Message sent" ("Məktub göndərildi") olur. Cavab: "If that address belongs to an account that still needs confirming, a new link is on its way." — "Bu ünvan hələ təsdiqlənməmiş hesaba aiddirsə, yeni keçid göndərilir." Əvvəlki link də müddəti bitənədək (24 saat) işləyir.

## Gözlənilən nəticə

- Yeni şifrə ilə giriş işləyir; köhnə şifrə artıq qəbul olunmur.
- Təsdiq linki yenilənib; [getting-started](getting-started.md) addım 4-dəki kimi (qeydiyyatda seçilmiş şifrə ilə) təsdiqləyə bilərsiniz.
- Demo quraşdırmada məktublar tətbiqin jurnalına yazılır (real SMTP yoxdur); linklər heç vaxt çap olunmur və ya şəkildə görünmür.

## Tez-tez rast gəlinən xətalar

| Kod | Ekrandakı mesaj | Səbəb və həll |
|---|---|---|
| `identity.invalid_password` | "The password must have at most 128 characters." və ya Identity-nin mesajı (məsələn "Passwords must be at least 12 characters.") | Şifrə 12 simvoldan qısa və ya 128-dən uzundur, yaxud onda böyük hərf, kiçik hərf, rəqəm və ya xüsusi simvol çatışmır. |
| `identity.invalid_token` | "The link is not valid any more. Ask for a new one." | Linkin müddəti bitib və ya link səhvdir. Artıq istifadə olunmuş bərpa linki də bu mesajı verir. Yeni link istəyin. |
| `identity.not_the_sign_up_password` | "That is not the password chosen at sign-up. If you do not know it, reset the password." | Təsdiq səhifəsi qeydiyyatda yazılmış şifrəni istəyir. Onu yazın və ya şifrəni bərpa edin. |
| (formsız) | "The link is incomplete." | Linkin bir hissəsi yoxdur (`userId`, təsdiq səhifəsində isə `code` da) — link tam köçürülməyib. |
| (formsız) | "Enter your email address." | E-poçt sahəsi boş göndərilib. |
| (sürət limiti, 429) | "Too many attempts. Try again later." | Bir ünvan üçün 60 saniyədə 10 sorğu, bir e-poçt üçün 300 saniyədə 5 sorğu limiti dolub. Ünvan limiti üçün bir dəqiqə, e-poçt limiti üçün beş dəqiqəyədək gözləyin. |

Qeyd: `identity.email_taken` kodu daxili koddur — mövcud ünvanla qeydiyyatda səhifə xəta göstərmir, standart "Check your email…" cavabını verir və hesabın sahibinə məktub gedir.

## Əlaqəli səhifələr

- [getting-started.md](getting-started.md) — qeydiyyat, təsdiq və giriş
- [invitations.md](invitations.md) — dəvət linki ilə ilk şifrəni qurmaq
- [navigation.md](navigation.md) — istifadəçi menyusu ilə çıxış, dil seçimi və mövzu
