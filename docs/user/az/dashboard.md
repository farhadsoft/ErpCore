# Əsas göstəricilər

## Məqsəd

Şirkətin vəziyyətini bir ekranda görmək: seçilmiş ayın və ondan əvvəlki ayın satışları, açıq və gecikmiş debitor borcları, anbarın dəyəri, son 12 ayın satışları, diqqət tələb edən işlər və ən böyük müştərilər. Şəkillər **demo şirkəti "Nümunə Ticarət MMC"** üzərində çəkilib (valyuta **AZN**, ƏDV 18%): demo sənədləri bu şirkətdədir; sənədi olmayan yeni şirkətdə satış rəqəmləri sıfır olur.

**Dil qeydi:** naviqasiya və panel seçilmiş interfeys dilinə uyğun dəyişir.

## İlkin şərtlər

- İcazə: `reporting.dashboard`. Administrator, Mühasib, Satış və Satıcı-menecer rollarında var.
- Kartlar ayrıca icazələrə bağlıdır: satış kartları `reporting.sales`, debitor kartları `reporting.receivables`, anbar kartları `reporting.stock` (anbar dəyəri kartına həm də `inventory.cost.read` lazımdır). İcazəsi olmayan kart **heç göstərilmir** — server qərar verir.
- Məlumatlar seçilmiş şirkətə aiddir (yuxarı paneldəki şirkət menyusu).

## Addımlar

1. **Hesabatlar > Əsas göstəricilər** açın (**Ümumi baxış** qrupu). **Əsas** bölmə və funksiyaların siyahısıdır, rəqəm göstərmir ([naviqasiya](navigation.md)). Başlıq "Əsas göstəricilər"-dir. Yanında **Dövr** (bu ay və ondan əvvəlki 11 ay; keçmiş ay onun son gününə görə göstərilir), **Yenilə** və "<tarix> tarixinə · AZN" sətri ilə son yenilənmə vaxtı var. Administrator sessiyasında bütün hissələr görünür:
   - dörd kart: seçilmiş ayın və ondan əvvəlki ayın satışları (ƏDV-siz), gecikmiş hissəsi ilə "Açıq debitor borcları" və bitmiş məhsulların sayı ilə "Anbarın dəyəri" (hərəkət görmüş, indi qalığı olmayan məhsullar; şirkətdə mal vəziyyətləri işlədilirsə, satıla bilən qalığı olmayan məhsullar);
   - "Satış, son 12 ay": təsdiqlənmiş sənədlərin ƏDV-siz sütunlu qrafiki, mənfi aylar fərqli rəngdə. "Cədvəl kimi göstər" eyni rəqəmləri cədvəldə verir. Telefonda qrafikin əvəzinə on iki sətir göstərilir: hər ay üçün zolaq və rəqəm;
   - "Diqqət tələb edir": təsdiqlənməmiş qaralama qaimələr və jurnala yazılmamış əməliyyatlar, hər biri öz ekranına aparır;
   - "Ən böyük müştərilər": seçilmiş ayda satışı ən çox olan beş müştəri, payı ilə, və qalanları üçün bir sətir.

   ![](../img/dashboard/01-admin.png)

2. **Məhdud rol ilə müqayisə.** Demo şirkətinin `sales@demo.example.com` istifadəçisi (Satış rolu, ictimai demo şifrəsi `Demo!Passw0rd#1`) eyni paneli açır: `reporting.sales` və `reporting.dashboard` var, `reporting.receivables` və `reporting.stock` yoxdur — ona görə debitor və anbar kartları görünmür. Rolun oxuya bilmədiyi başqa hissələr də göstərilmir:

   ![](../img/dashboard/02-sales-role.png)

## Gözlənilən nəticə

- Administrator hər şeyi görür; Satış debitor və anbar kartlarını görmür.
- **Açıq debitor borcları** yalnız hələ borcu qalan qaimələri toplayır, [Debitor borcları hesabatının](reports.md) **Cəmi** isə artıq ödənilmiş qaimələri də çıxır, ona görə artıq ödənilmiş qaimə olanda kart hesabatdan çox göstərir.
- Anbarın dəyəri kartı maya dəyəridir. Ona `reporting.stock` ilə yanaşı `inventory.cost.read` da lazımdır. Maya hüququ olmasa server anbar dəyərini göndərmir (`GET /api/reporting/dashboard`-da `stock.value` null olur), sorğu uğurla bitir və ana səhifədə **Anbarın dəyəri** kartı və həmin kartdakı "Bitmiş məhsullar" sayı görünmür (`DashboardPage.tsx`, `DashboardPage.test.tsx`, `StockValueVisibilityTests.cs`, PR #1042). Azərbaycan mətnini ana dilində oxuyan yoxlamayıb.
- Məbləğlər şirkətin valyutasında (demo: AZN) və iki ondalıqla göstərilir.
- Kartlar və qrafik `/api/reporting/dashboard` sorğusundan gəlir; məlumat real vaxtda hesablanır.

## Tez-tez rast gəlinən xətalar

| Kod / mesaj | Məna | Həll |
|---|---|---|
| Menyuda "Əsas göstəricilər" bəndi yoxdur | `reporting.dashboard` icazəsi yoxdur. | Administratordan icazə istəyin. |
| "Əsas göstəricilər yüklənir…" | Məlumat hələ yüklənir. | Gözləyin; davam edərsə, səhifəni yeniləyin. |
| Kartların bir qismi yoxdur | Bu, xəta deyil: rolun həmin kartın icazəsi yoxdur. | Rolun icazələrini yoxlayın. |

Qeyd: panel rəqəmləri hesabatlarla eyni mənbədən gəlir; uyğunlaşma (reconciliation) bannerləri [reports](reports.md) səhifəsində izah olunur.

## Əlaqəli səhifələr

- [reports.md](reports.md) — satış, anbar və debitor hesabatları
- [navigation.md](navigation.md) — şirkət dəyişmək
- [not-yet-on-screen.md](not-yet-on-screen.md) — rolların idarəsi (API)
