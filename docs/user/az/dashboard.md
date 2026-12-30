# Əsas göstəricilər

## Məqsəd

Şirkətin vəziyyətini bir ekranda görmək: seçilmiş ayın və ondan əvvəlki ayın satışları, açıq və gecikmiş debitor borcları, anbarın dəyəri, son 12 ayın satışları, diqqət tələb edən işlər, ən böyük müştərilər və hər mağazanın bu günkü satışı və pulu. Şəkillər **demo şirkəti "Nümunə Ticarət MMC"** üzərində çəkilib (valyuta **AZN**, ƏDV 18%): demo sənədləri bu şirkətdədir; sənədi olmayan yeni şirkətdə satış rəqəmləri sıfır olur.

**Dil qeydi:** naviqasiya və panel seçilmiş interfeys dilinə uyğun dəyişir.

## İlkin şərtlər

- İcazə: `reporting.dashboard`. Administrator, Mühasib, Satış və Satıcı-menecer rollarında var.
- Kartlar ayrıca icazələrə bağlıdır: satış kartları `reporting.sales`, debitor kartları `reporting.receivables`, anbar kartları `reporting.stock` (anbar dəyəri kartına həm də `inventory.cost.read` lazımdır). "Bu gün mağazalar üzrə" cədvəlində satış `reporting.sales`, pul `payments.read` icazəsi ilə görünür. İcazəsi olmayan kart **heç göstərilmir** — server qərar verir.
- Məlumatlar seçilmiş şirkətə aiddir (yuxarı paneldəki şirkət menyusu).

## Addımlar

1. **Hesabatlar > Əsas göstəricilər** açın (**Ümumi baxış** qrupu). **Əsas** bölmə və funksiyaların siyahısıdır, rəqəmlərdən yalnız bu günü mağazalar üzrə göstərir ([naviqasiya](navigation.md)). Başlıq "Əsas göstəricilər"-dir. Yanında **Dövr** (bu ay və ondan əvvəlki 11 ay; keçmiş ay onun son gününə görə göstərilir), **Yenilə** və "<tarix> tarixinə · AZN" sətri ilə son yenilənmə vaxtı var. Administrator sessiyasında bütün hissələr görünür:
   - dörd kart: seçilmiş ayın və ondan əvvəlki ayın satışları (ƏDV-siz), gecikmiş hissəsi ilə "Açıq debitor borcları" və tükənmiş məhsulların sayı ilə "Anbarın dəyəri" (hərəkət görmüş, indi qalığı olmayan məhsullar; şirkətdə mal vəziyyətləri işlədilirsə, satıla bilən qalığı olmayan məhsullar);
   - "Satış, son 12 ay": təsdiqlənmiş sənədlərin ƏDV-siz sütunlu qrafiki, mənfi aylar fərqli rəngdə. "Cədvəl kimi göstər" eyni rəqəmləri cədvəldə verir. Telefonda qrafikin əvəzinə on iki sətir göstərilir: hər ay üçün zolaq və rəqəm;
   - "Diqqət tələb edir": təsdiqlənməmiş qaralama qaimələr və jurnala yazılmamış əməliyyatlar, hər biri öz ekranına aparır;
   - "Ən böyük müştərilər": seçilmiş ayda satışı ən çox olan beş müştəri, payı ilə, və qalanları üçün bir sətir;
   - "Bu gün mağazalar üzrə": bu gün satışı və ya pulu olan hər mağaza üçün "ƏDV ilə satış" (bu günün tarixi ilə təsdiqlənmiş qaimələr, kredit qaimələri çıxılmaqla) və "Daxil olan pul" (bu gün alınan ödənişlər və sifariş pulları, qaytarılan və ləğv edilən çıxılmaqla). Pul həmin mağazanın kassasının [gün yekunu](sales-documents.md#günün-yekunu) ilə eynidir: pul alındığı mağazaya, satış satan mağazaya aiddir. "Mağazasız" mağaza göstərilmədən yazılandır. ƏDV ödəməyən şirkət "ƏDV ilə satış" əvəzinə "Satış" görür. Cədvəlin altında bir sətir nəyin sayıldığını deyir. Mağazanın adı onun gün yekununu açır (`payments.read` icazəsi ilə). Hələ nə satış, nə də pul varsa, kartda "Bu gün hələ satış yoxdur." yazılır. Cədvəl yalnız cari ay seçiləndə görünür.

   ![](../img/dashboard/01-admin.png)

2. **Məhdud rol ilə müqayisə.** Demo şirkətinin `sales@demo.example.com` istifadəçisi (Satış rolu, ictimai demo şifrəsi `Demo!Passw0rd#1`) eyni paneli açır: `reporting.sales` və `reporting.dashboard` var, `reporting.receivables` və `reporting.stock` yoxdur — ona görə debitor və anbar kartları görünmür. Rolun oxuya bilmədiyi başqa hissələr də göstərilmir:

   ![](../img/dashboard/02-sales-role.png)

## Gözlənilən nəticə

- Administrator hər şeyi görür; Satış debitor və anbar kartlarını görmür.
- **Açıq debitor borcları** yalnız hələ borcu qalan qaimələri toplayır, [Debitor borcları hesabatının](reports.md) **Cəmi** isə artıq ödənilmiş qaimələri də çıxır, ona görə artıq ödənilmiş qaimə olanda kart hesabatdan çox göstərir.
- Anbarın dəyəri kartı maya dəyəridir. Ona `reporting.stock` ilə yanaşı `inventory.cost.read` da lazımdır. Maya hüququ olmasa server anbar dəyərini göndərmir (`GET /api/reporting/dashboard`-da `stock.value` null olur), sorğu uğurla bitir və **Əsas göstəricilər** səhifəsində **Anbarın dəyəri** kartı və həmin kartdakı "Tükənmiş məhsullar" sayı görünmür (`DashboardPage.tsx`, `DashboardPage.test.tsx`, `StockValueVisibilityTests.cs`, PR #1042). Azərbaycan mətnini ana dilində oxuyan yoxlamayıb.
- Məbləğlər şirkətin valyutasında (demo: AZN) və iki ondalıqla göstərilir.
- Kartlar və qrafik `/api/reporting/dashboard` sorğusundan gəlir; məlumat real vaxtda hesablanır. Eyni şirkətdə eyni hüquqları olan əməkdaşlar səhifəni eyni anda açanda bir hesablamanın cavabını alırlar.

## Tez-tez rast gəlinən xətalar

| Kod / mesaj | Məna | Həll |
|---|---|---|
| Menyuda "Əsas göstəricilər" bəndi yoxdur | `reporting.dashboard` icazəsi yoxdur. | Administratordan icazə istəyin. |
| "Göstəricilər hesablanır…" | Məlumat hələ yüklənir. | Gözləyin; davam edərsə, səhifəni yeniləyin. |
| `app.report_busy` (503): "Başqa böyük hesabat hazırlanır. Bir az sonra yenidən cəhd edin." | Şirkətin bu səhifə üçün 8 fərqli hesablaması (başqa tarix və ya hüquqlarla) artıq gedir və ya növbədədir. | Bir az gözləyib **Yenidən cəhd et** basın. |
| Kartların bir qismi yoxdur | Bu, xəta deyil: rolun həmin kartın icazəsi yoxdur. | Rolun icazələrini yoxlayın. |

Qeyd: panel rəqəmləri hesabatlarla eyni mənbədən gəlir; uyğunlaşma (reconciliation) bannerləri [reports](reports.md) səhifəsində izah olunur.

## Əlaqəli səhifələr

- [reports.md](reports.md) — satış, anbar və debitor hesabatları
- [navigation.md](navigation.md) — şirkət dəyişmək
- [not-yet-on-screen.md](not-yet-on-screen.md) — rolların idarəsi (API)
