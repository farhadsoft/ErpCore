# Hələ ekranda olmayanlar

## Məqsəd

Backend-də hazır olan, amma SPA-da **ekranı olmayan** funksiyaların qısi siyahısı. Bu funksiyalar bu gün yalnız API ilə işləyir; klikləmək üçün ekran hələ tikilməyib. Ətraflı vəziyyət: [status.md](../../status.md). API təfərrüatları (endpoint, icazə, sorğu/cavab, testlər): [api-appendix.md](api-appendix.md).

## Backend hazırdır, ekran yoxdur

- **Satış:** qaimənin alıcıya göndərilməsi, satış sifarişinin silinməsi. Sifarişlər, qaimələr, qaralamanın silinməyə işarələnməsi və kredit qaiməsinin yaradılması isə ekrandadır: [satış sənədləri](sales-documents.md).
- **Ödənişlər və debitor borclar:** borcların qaimə üzrə ödənişdən başqa yolla bağlanması. Ödəniş qeyd etməyin ekranı var: [satış sənədləri](sales-documents.md#ödəniş-qeyd-etmək).
- **Ledger (mühasibat):** bütün yazılışların vahid siyahısı, storno (reversal), jurnala yazılmayan əməliyyatın təkrar cəhdi və posting rolları. [Hesablar planının](chart-of-accounts.md), [dövriyyə-qalıq cədvəlinin](reports.md#dövriyyə-qalıq-cədvəli), [hesab kartının](reports.md#hesab-kartı) və [jurnala yazılmayan əməliyyatların](reports.md#jurnala-yazılmayan-əməliyyatlar) ekranı var.
- **Rol və icazələr:** rolların və onların icazələrinin idarəsi. Dəvət göndərməyin, yenidən göndərməyin, ləğv və qəbul etməyin, üzvün rollarını dəyişməyin və üzvü deaktiv etməyin ekranı var: [invitations](invitations.md).
- **Kataloq əlavələri:** qiymət siyahısının yaradılması, qiymətləri və ştrixkodlar. Qiymət siyahılarının özü (ad və valyuta) **Satış > Qiymət siyahıları** ekranında yalnız baxış üçündür. Təklif olunan ƏDV dərəcələri və susmaya görə dərəcə [Tənzimləmələr](settings.md) ekranında seçilir. Qanuni dərəcələr ölkəyə görə kodda sabit qalır. Dərəcəni bağlamaq heç vaxt "ƏDV ödəyicisi deyiləm" demək deyil (#83, #89). Əsaslandırma: [ADR-0009](../../adr/0009-company-configurable-vat-rates.md).
- **Audit:** şəxsi məlumatların silinməsi (GDPR). Jurnalı oxumaq və yükləmək üçün [ekran](audit-log.md) var.
- **MCP:** `/mcp` serveri — bearer token və icazə ilə, yalnız öz şirkətinizin məlumatları.

## Ekranı heç yoxdur (planlaşdırılır)

- **e-qaimə paneli:** mövcud deyil (A2 rollout addım 7; #102 bloklanıb).
- **Onboarding ekranı** yoxdur.
- **"Tezliklə" bəndləri:** alış sənədləri, təchizatçı sifarişləri, təchizatçıya qaytarmalar, kassa və bank və s.; siyahı [naviqasiya](navigation.md) səhifəsindədir.

## Qeyd

Bu siyahıdakı funksiyaların backend testləri mövcuddur və keçir; "hazır" burada **ekranı yox, API-ni** bildirir. Sahibkar üçün kliklənə bilən ekran olmadan funksiya "Ready" sayılmır — [status.md](../../status.md) bu fərqi açıq göstərir.

## Əlaqəli səhifələr

- [navigation.md](navigation.md) — "Tezliklə" bəndləri
- [invitations.md](invitations.md) — dəvət qəbulu (ekranı var)
- [reports.md](reports.md) — hesabatlar (ekranı var)
- [api-appendix.md](api-appendix.md) — API təfərrüatları
