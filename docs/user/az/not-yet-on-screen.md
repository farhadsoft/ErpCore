# Hələ ekranda olmayanlar

## Məqsəd

Backend-də hazır olan, amma SPA-da **ekranı olmayan** funksiyaların qısa siyahısı. Yalnız **Backend hazırdır, ekran yoxdur** bölməsindəkilər API ilə işləyir. Ətraflı vəziyyət: [status.md](../../status.md). API təfərrüatları (endpoint, icazə, sorğu/cavab, testlər): [api-appendix.md](api-appendix.md).

## Menyuda hələ olmayanlar

Hələ hazır olmayan heç nə heç bir rola göstərilmir: onun menyu bəndi və ya düyməsi yoxdur. Menyuda olmayan bənd rolunuza görə gizlədilmiş də ola bilər ([naviqasiya](navigation.md)).

| Menyu və ya ekran | Hələ yoxdur | Səbəb |
|---|---|---|
| Alış | Alış sənədləri, Təchizatçı sifarişləri, Təchizatçıya qaytarmalar, Alış təhlili | Ekranlar hələ tikilməyib |
| Pul vəsaitləri | Kassa mədaxil orderi, Kassa məxaric orderi, Bank çıxarışları, Bank hesabları, Pul vəsaitlərinin hərəkəti | Ekranlar hələ tikilməyib |
| Mədaxil, Məxaric və Anbarlar arası yerdəyişmə jurnalları | **Kopyala**, **Təsdiqlə**, **Silinməyə işarələ**, **Çap** | Hələ hazır deyil. Mədaxilin və yerdəyişmənin qaralaması öz pəncərəsində təsdiqlənir və işarələnir ([anbar sənədləri](stock-documents.md#mədaxili-və-ya-yerdəyişməni-saxlayıb-sonra-təsdiqləmək)) |
| Təsdiqlənmiş mədaxil, məxaric və ya yerdəyişmə | **Əsasında yarat**, **Hərəkətlər**; məxaricdə **Çap** | Hələ hazır deyil. Mədaxil və yerdəyişmədə **Çap** var ([anbar sənədləri](stock-documents.md#təsdiqlənmiş-mədaxilin-çapı)) |
| Yeni məxaric | **Yadda saxla** | Onun saxlanılan qaralaması hələ yoxdur |

## Backend hazırdır, ekran yoxdur

- **Satış:** qaimənin alıcıya göndərilməsi, satış sifarişinin silinməsi. Sifarişlər, qaimələr, qaralamanın silinməyə işarələnməsi və kredit qaiməsinin yaradılması isə ekrandadır: [satış sənədləri](sales-documents.md).
- **Ödənişlər və debitor borclar:** borcu silmək və ya başqa borcla əvəzləşdirmək nə ekranda, nə də API ilə mümkün deyil. [Köhnə borcun](old-debts.md) ödənişinin ekranı var (müştəri sifarişi üzrə pulun qəbulu, qaytarılması, ləğvi və qaimədən geri götürülməsi isə ekrandadır: [müştəri sifarişi üzrə pul](sales-documents.md#müştəri-sifarişi-üzrə-pul)). Ödəniş qeyd etməyin ekranı var: [satış sənədləri](sales-documents.md#ödəniş-qeyd-etmək).
- **Ledger (mühasibat):** əks yazılış (reversal), jurnala yazılmayan bir əməliyyatın ayrıca təkrar cəhdi (ekran hamısını təkrar edir) və posting rolları. Bütün jurnal yazılışlarının vahid siyahısı nə ekranda, nə də API-də yoxdur. [Hesablar planının](chart-of-accounts.md), [dövriyyə-qalıq cədvəlinin](reports.md#dövriyyə-qalıq-cədvəli), [hesab kartının](reports.md#hesab-kartı) və [jurnala yazılmayan əməliyyatların](reports.md#jurnala-yazılmayan-əməliyyatlar) ekranı var.
- **Rol və icazələr:** rol yaratmaq, rolu və ya onun icazələrini dəyişmək nə ekranda, nə də API ilə mümkün deyil. Dəvət göndərməyin, yenidən göndərməyin, ləğv və qəbul etməyin, üzvün rollarını dəyişməyin və üzvü deaktiv etməyin ekranı var: [invitations](invitations.md). Üzvün açıq sessiyalarını bitirmək üçün ekran yoxdur ([API əlavəsi](api-appendix.md)).
- **Üzvün satış limiti:** limit [Tənzimləmələr > İstifadəçilər və rollar](invitations.md#üzvün-satış-limiti) səhifəsində təyin edilir və götürülür. İstifadəçilər siyahısı hər üzvün limitini göstərir. Ən aşağı qiymətlərin siyahısını verən ekran yoxdur ([API əlavəsi](api-appendix.md#üzvün-ən-aşağı-satış-qiyməti)).
- **Kataloq əlavələri:** ştrixkodlar. Qiymət növləri **Satış > Qiymət növləri** ekranında yaradılır, ayrı məhsulun qiyməti isə onun kartında əlavə edilir ([qiymətlərin təyin edilməsi](set-prices.md)); qiymət növünün adını dəyişmək və onu silmək olmur. Təklif olunan ƏDV dərəcələri və susmaya görə dərəcə [Tənzimləmələr](settings.md) ekranında seçilir. Qanuni dərəcələr ölkəyə görə kodda sabit qalır. Dərəcəni bağlamaq heç vaxt "ƏDV ödəyicisi deyiləm" demək deyil (#83, #89). Əsaslandırma: [ADR-0009](../../adr/0009-company-configurable-vat-rates.md).
- **Məhsul və anbar kodları:** avtomatik kod qaydası (prefiks, rəqəm sayı, il, başlanğıc nömrə) və növbəti kodun önizləməsi. Bu qaydanın ekranı yoxdur ([API əlavəsi](api-appendix.md)).
- **Audit:** şəxsi məlumatların silinməsi (GDPR) üçün nə ekran, nə də API var. Bunu server administratoru `scripts/audit-maintenance.sh` ilə edir. Jurnalı oxumaq və yükləmək üçün [ekran](audit-log.md) var.
- **MCP:** `/mcp` serveri — bearer token və icazə ilə, yalnız öz şirkətinizin məlumatları.

## Ekranı heç yoxdur (planlaşdırılır)

- **Anbar sənədlərində:** hələ kopyalama yoxdur, məxaricin saxlanılan qaralaması və çapı da yoxdur ([anbar sənədləri](stock-documents.md#hələ-ekranda-yoxdur)).
- **e-qaimə paneli:** mövcud deyil (A2 rollout addım 7; #102 bloklanıb).
- **Onboarding ekranı** yoxdur.

## Qeyd

**Backend hazırdır, ekran yoxdur** bölməsindəkilərin API-si var; "hazır" orada **ekranı yox, API-ni** bildirir. Sahibkar üçün kliklənə bilən ekran olmadan funksiya "Ready" sayılmır — [status.md](../../status.md) bu fərqi açıq göstərir.

## Əlaqəli səhifələr

- [navigation.md](navigation.md) — menyu
- [invitations.md](invitations.md) — dəvət qəbulu (ekranı var)
- [reports.md](reports.md) — hesabatlar (ekranı var)
- [api-appendix.md](api-appendix.md) — API təfərrüatları
