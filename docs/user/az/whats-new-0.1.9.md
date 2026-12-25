# 0.1.9 versiyasında yeniliklər

0.1.9 versiyası 25 dekabr 2026-cı ildə buraxılıb. Tam siyahı [dəyişikliklər jurnalındadır](../../../CHANGELOG.md) (ingiliscə). 0.1.8-dən yeniləmə: [öz serverində quraşdırma](../../self-hosting.md) (ingiliscə).

## Yeniləmədən əvvəl oxuyun

- **Verilənlər bazası dəyişir.** Yeniləmə dəyişikliyi özü tətbiq edir. Əvvəlcə ehtiyat nüsxə çıxarın.
- **0.1.7 və ya daha köhnə versiyadan yeniləyirsinizsə,** əvvəlcə [0.1.8 versiyasında yeniliklər](whats-new-0.1.8.md) səhifəsini oxuyun və oradakı addımları ehtiyat nüsxədən əvvəl edin.
- **Bəzi anbarlarla məhdudlaşdırılmış istifadəçi yalnız bugünkü tarixlə yazır:** satış, qaytarma, təsdiqləmə, ödəniş, pulun qaytarılması, mağaza xərci, geri alma və mal mədaxili. Əvvəlki günün qaralamasını ofis təsdiqləyir və ya o əvvəlcə bugünkü tarixə keçirilir. Müştəri sifarişləri və məhdudiyyəti olmayan istifadəçilər əvvəlki kimidir. Bax [bir neçə mağaza](several-shops.md#8-i̇stifadəçini-öz-anbarları-ilə-məhdudlaşdırın).
- **Kredit qaiməsi öz qaiməsindən əvvəlki tarixlə yazıla bilməz.**
- **Debitor borcları hesabatında üzləşdirmə indi hesabatın öz cəmini 211 hesabı ilə tutuşdurur.** Ona görə qaimədən əvvəlki tarixli ödəniş və ya kredit qaiməsi fərq kimi görünə bilər.
- **`/health` cavabı `Degraded` ola bilər:** təsdiqlənmiş sənədin jurnal yazılışı yoxdursa.
- **Klaviatura düymələri dəyişir.** Bütün bölmələri görən istifadəçidə indi altı bölmə var: **Alt+5** Hesabatlar, **Alt+6** Tənzimləmələr açır.
- **Xərc hüquqları dəyişmir.** Əvvəldən mövcud olan şirkətdə xərci yalnız **Administrator** yazır və əks yazılış edir; Satıcı-menecer öz mağazasının xərcini yazır.

## Yeni

- **Xərclər ekranda:** **Pul vəsaitləri > Xərclər**, administrator üçün xərc maddələri ilə. Bax [xərclər](expenses.md).
- **Fayldan yüklə** məhsul və müştəri siyahısının üstündədir. Bir səhv sətir bütün yükləməni dayandırır; mövcud qeydlər dəyişdirilmir. Bax [məhsullar](products.md#məhsulları-fayldan-yükləmək) və [müştərilər](partners.md#müştəriləri-fayldan-yükləmək).
- **İstifadəçinin satış limiti** **Tənzimləmələr > İstifadəçilər və rollar** səhifəsində təyin edilir. Bax [satış limiti](invitations.md#üzvün-satış-limiti).
- **Jurnal yazılışı olmayan sənədlər** **Hesabatlar > Jurnala yazılmayan əməliyyatlar** səhifəsində göstərilir. Bax [jurnal yazılışı olmayan sənədlər](reports.md#jurnal-yazılışı-olmayan-sənədlər).
- **İnventarizasiya sayılan məhsul olan təsdiqlənməmiş satış və qaytarma sənədləri barədə xəbərdarlıq edir.** Bax [inventarizasiya](stocktaking.md#hələ-təsdiqlənməmiş-satış-və-qaytarma-sənədləri).
- **Anbarın növü** (anbar və ya mağaza) və **müştəri sifarişinin nömrəsi** ekranda görünür.
- **Dövrün bağlanma tarixini geriyə çəkmək** indi əvvəlcə soruşulur.

## Yeni (yalnız API, ekranı yoxdur)

- **ƏDV ödəyicisi olmayan şirkət** statusunu seçilmiş tarixdən qeyd edir. Qaimənin tarixində ƏDV ödəyicisi olmayan Azərbaycan şirkəti VÖEN olmadan təsdiqləyir.
- **VÖEN-siz çap forması** yalnız Azərbaycan şirkətləri üçündür: şirkətin ƏDV ödəyicisi olmadığı vaxtın sənədi üçün. Saxlanılan və e-poçtla göndərilən PDF tam formadır.
- **İstifadəçilər siyahısı** hər istifadəçinin satış limitini qaytarır.

Marşrutlar: [API əlavəsi](api-appendix.md).

## Düzəlişlər

- **Daxil olmuş istifadəçi artıq giriş səhifəsinə düşmür,** giriş yenilənən anda ikinci sorğu gəldikdə.
- **Cavab itəndə** xərc, ödəniş və pulun qaytarılması pəncərələri yazılıb-yazılmadığının məlum olmadığını deyir. İkinci dəfə daxil etməzdən əvvəl yoxlayın.
- **Mədaxil, məxaric və yerdəyişmə** dörd onluq işarədən artıq miqdarı və ya maya dəyərini rədd edir.
- **Verilənlər bazası yenidən başladıqdan sonra** `/health` artıq bir dəfə `503` qaytarmır.
- **Polyak dilində** jurnala yazılmayan açıq əməliyyat «Otwarty» göstərilir.

## Hələ hazır olmayanlar

- ƏDV statusunun və VÖEN-siz çap formasının ekranı yoxdur.
- Server başqa ölkənin şirkəti üçün VÖEN-siz çap formasını hələ rədd etmir.
- Məhsulun seriyaları, müştəri avanslarının və köhnə borcların jurnala yazılması və iki addımlı yerdəyişmə hazırlanır. Heç bir tənzimləmə onları işə salmır.
- Kağızda sayılıb satışdan sonra daxil edilən mallar inventarizasiya yoxlamasında tutulmur. Saydıqdan dərhal sonra yadda saxlayın.
- Məxaric və yerdəyişmə yenə bugünkü tarixlə yazılır.
- Bu buraxılışın azərbaycanca, ukraynaca və polyakca mətnlərini ana dili olan oxumayıb.
