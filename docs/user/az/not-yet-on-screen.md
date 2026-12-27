# Hələ ekranda olmayanlar

## Məqsəd

Backend-də hazır olan, amma SPA-da **ekranı olmayan** funksiyaların qısa siyahısı. Bu funksiyalar bu gün yalnız API ilə işləyir; klikləmək üçün ekran hələ tikilməyib. Ətraflı vəziyyət: [status.md](../../status.md). API təfərrüatları (endpoint, icazə, sorğu/cavab, testlər): [api-appendix.md](api-appendix.md).

## Menyuda hələ olmayanlar

Hələ hazır olmayan heç nə heç bir rola göstərilmir: onun menyu bəndi və ya düyməsi yoxdur. Menyuda olmayan bənd rolunuza görə gizlədilmiş də ola bilər ([naviqasiya](navigation.md)).

| Menyu və ya ekran | Hələ yoxdur | Səbəb |
|---|---|---|
| Alış | Alış sənədləri, Təchizatçı sifarişləri, Təchizatçıya qaytarmalar, Alış təhlili | Ekranlar hələ tikilməyib |
| Pul vəsaitləri | Kassa mədaxil orderi, Kassa məxaric orderi, Bank çıxarışları, Bank hesabları, Pul vəsaitlərinin hərəkəti | Ekranlar hələ tikilməyib |
| Mədaxil, Məxaric və Anbarlar arası yerdəyişmə jurnalları | **Kopyala**, **Təsdiqlə**, **Silinməyə işarələ**, **Çap** | Təsdiqlənmiş anbar sənədi dəyişdirilmir, saxlanılan qaralama isə hələ yoxdur |
| Təsdiqlənmiş anbar sənədi | **Çap**, **Əsasında yarat**, **Hərəkətlər** | Hələ hazır deyil |
| Yeni anbar sənədi | **Yadda saxla** | Bu sənədlərin saxlanılan qaralaması hələ yoxdur |

## Backend hazırdır, ekran yoxdur

- **Satış:** qaimənin alıcıya göndərilməsi, satış sifarişinin silinməsi. Sifarişlər, qaimələr, qaralamanın silinməyə işarələnməsi və kredit qaiməsinin yaradılması isə ekrandadır: [satış sənədləri](sales-documents.md).
- **Ödənişlər və debitor borclar:** borcların qaimə üzrə və ya köhnə borc üzrə ödənişdən ([köhnə borclar](old-debts.md)) başqa yolla bağlanması (müştəri sifarişi üzrə pulun qəbulu, qaytarılması, ləğvi və qaimədən geri götürülməsi isə ekrandadır: [müştəri sifarişi üzrə pul](sales-documents.md#müştəri-sifarişi-üzrə-pul)). Ödəniş qeyd etməyin ekranı var: [satış sənədləri](sales-documents.md#ödəniş-qeyd-etmək).
- **Pərakəndə alıcı:** anbarın kassada satış üçün «Pərakəndə alıcı» müştərisini yaratmaq, qaytarmaq və dayandırmaq (`PUT` və `GET /api/parties/retail-buyers`, [API əlavəsi](api-appendix.md)).
- **Ledger (mühasibat):** bütün yazılışların vahid siyahısı, əks yazılış (reversal), jurnala yazılmayan bir əməliyyatın ayrıca təkrar cəhdi (ekran hamısını təkrar edir) və posting rolları. [Hesablar planının](chart-of-accounts.md), [dövriyyə-qalıq cədvəlinin](reports.md#dövriyyə-qalıq-cədvəli), [hesab kartının](reports.md#hesab-kartı) və [jurnala yazılmayan əməliyyatların](reports.md#jurnala-yazılmayan-əməliyyatlar) ekranı var.
- **Rol və icazələr:** rolların və onların icazələrinin idarəsi. Dəvət göndərməyin, yenidən göndərməyin, ləğv və qəbul etməyin, üzvün rollarını dəyişməyin və üzvü deaktiv etməyin ekranı var: [invitations](invitations.md).
- **Üzvün satış limiti:** limit [Tənzimləmələr > İstifadəçilər və rollar](invitations.md#üzvün-satış-limiti) səhifəsində təyin edilir və götürülür. İstifadəçilər siyahısı hər üzvün limitini göstərir. Ən aşağı qiymətlərin siyahısını verən ekran yoxdur ([API əlavəsi](api-appendix.md#üzvün-ən-aşağı-satış-qiyməti)).
- **Kataloq əlavələri:** ştrixkodlar. Qiymət növləri **Satış > Qiymət növləri** ekranında yaradılır, ayrı məhsulun qiyməti isə onun kartında əlavə edilir ([qiymətlərin təyin edilməsi](set-prices.md)); qiymət növünün adını dəyişmək və onu silmək olmur. Təklif olunan ƏDV dərəcələri və susmaya görə dərəcə [Tənzimləmələr](settings.md) ekranında seçilir. Qanuni dərəcələr ölkəyə görə kodda sabit qalır. Dərəcəni bağlamaq heç vaxt "ƏDV ödəyicisi deyiləm" demək deyil (#83, #89). Əsaslandırma: [ADR-0009](../../adr/0009-company-configurable-vat-rates.md).
- **Məhsul və anbar kodları:** avtomatik kod qaydası (prefiks, rəqəm sayı, il, başlanğıc nömrə) və növbəti kodun önizləməsi. Saxlayanda kod hələ verilmir: onu yenə əl ilə yazırsınız ([API əlavəsi](api-appendix.md)).
- **Audit:** şəxsi məlumatların silinməsi (GDPR). Jurnalı oxumaq və yükləmək üçün [ekran](audit-log.md) var.
- **MCP:** `/mcp` serveri — bearer token və icazə ilə, yalnız öz şirkətinizin məlumatları.

## Ekranı heç yoxdur (planlaşdırılır)

- **Anbar sənədlərində:** hələ saxlanılan qaralama, kopyalama, çap və silinmə işarəsi yoxdur ([anbar sənədləri](stock-documents.md#hələ-ekranda-yoxdur)).
- **e-qaimə paneli:** mövcud deyil (A2 rollout addım 7; #102 bloklanıb).
- **Onboarding ekranı** yoxdur.

## Qeyd

Bu siyahıdakı funksiyaların backend testləri mövcuddur və keçir; "hazır" burada **ekranı yox, API-ni** bildirir. Sahibkar üçün kliklənə bilən ekran olmadan funksiya "Ready" sayılmır — [status.md](../../status.md) bu fərqi açıq göstərir.

## Əlaqəli səhifələr

- [navigation.md](navigation.md) — menyu
- [invitations.md](invitations.md) — dəvət qəbulu (ekranı var)
- [reports.md](reports.md) — hesabatlar (ekranı var)
- [api-appendix.md](api-appendix.md) — API təfərrüatları
