# Real məlumatı daxil etməzdən əvvəl

Bu səhifə ErpCore-u **öz serverində özü işlədən** şirkət üçündür. Real məlumat (əməkdaşlar, müştərilər, sənədlər) daxil etməzdən əvvəl aşağıdakıları həll edin.

Bunlar sizin şirkətin öz vəzifəsidir. Bu səhifə hüquqi rəy deyil və qanuna uyğunluğu vəd etmir.

## 1. Öz serveriniz

1. ErpCore-u Azərbaycanda yerləşən öz serverinizdə, öz adamlarınızla işlədin. Biz sizin real məlumatınızı görmürük və saxlamırıq.
2. Quraşdırma: [self-hosting](../../self-hosting.md) (ingiliscə). Proqramın qarşısında HTTPS olmalıdır.
3. Sınaq qurğusunda (`scripts/local-up.sh`) real məlumat saxlamayın.
4. Proqramın üçüncü tərəfə nə göndərdiyini yoxlayın: [What leaves the installation](../../self-hosting.md#what-leaves-the-installation). Məsələn, poçt serveri alıcının ünvanını və birdəfəlik keçidi alır. Onu haraya yerləşdirəcəyinizi siz seçirsiniz.

## 2. Kimin girişi var

1. **Serverə girişi olanlar.** Serveri idarə edən şəxs verilənlər bazasını, faylları və serverin sazlamalarında saxlanılan şifrələri oxuya bilər. Bu girişi yalnız lazım olan adamlara verin.
2. **Proqramda.** Administrator **Tənzimləmələr > İstifadəçilər və rollar** səhifəsində dəvət göndərir, rol verir və girişi bağlayır. Hər kəsə yalnız işi üçün lazım olan rolu verin. Bax: [Dəvətlər](invitations.md).
3. **Qeydiyyat.** Susmaya görə serverdə hər kəs yeni şirkət qeydiyyatdan keçirə bilər. Şirkətlərinizi yaratdıqdan sonra bağlayın: [Closing public sign-up](../../self-hosting.md#closing-public-sign-up).

## 3. Ehtiyat nüsxələr və onların yeri

1. Hər gün və hər yeniləmədən əvvəl `scripts/backup.sh` işlədin. İşləyərkən proqramı dayandırır, ona görə onu iş saatlarından kənara qoyun. O, nüsxəni susmaya görə eyni serverdə saxlayır: [Backup](../../self-hosting.md#backup).
2. Nüsxəni şifrələyib başqa kompüterə köçürün. Eyni diskdəki nüsxə disklə birlikdə itir.
3. Nüsxələri Azərbaycanda saxlayın.
4. `secrets.tar.gz` faylını verilənlər bazasının nüsxəsindən ayrı saxlayın. Nüsxə təkbaşına bütün məlumatınızı açır. Sirlərlə birlikdə girişi də açır.
5. Kimin nüsxələrə çıxışı olduğunu yazın.
6. Real məlumatdan əvvəl bir dəfə boş serverdə bərpanı yoxlayın: [Restore](../../self-hosting.md#restore).

## 4. İnformasiya sisteminin qeydiyyatı

Öz informasiya sisteminizin qeydiyyatı **sizin şirkətin öz addımıdır** və real məlumat daxil etməzdən **əvvəl** edilməlidir. Nəyin və harada qeydiyyata alınmalı olduğunu səlahiyyətli dövlət orqanından soruşun.
