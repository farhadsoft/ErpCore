# Hesabatlar: satış, anbar, debitor (CSV/XLSX yükləmə; faktura PDF-i Satış sənədlərində)

## Məqsəd

Üç hesabatı (satış, anbar, debitor) oxumaq, filtrləmək və qruplaşdırmaq; həmçinin onları CSV və ya XLSX kimi yükləmək. Faktura PDF-ləri bu ekranda deyil: onları [Satış sənədləri](sales-documents.md) ekranından çap edin. Şəkil 1 və 4 **AZ demo şirkəti "Nümunə Ticarət MMC"** üzərində çəkilib (AZN, ƏDV 18%): demo sənədləri bu şirkətdədir. Digər şəkillər PL demo şirkəti "Demo Sp. z o.o." (PLN, ƏDV 23%) üzərində çəkilib və əvvəlki sol paneli göstərir.

**Dil qeydi:** hesabat ekranı **EN / AZ** seçiminə uyğun dəyişir. Bu səhifə Azərbaycan dilindəki ekranı təsvir edir. Server xətasının səbəbi ingiliscə qalır. Şəkil 1 və 4 ingilis dilindəki ekranı göstərir; digər şəkillər köhnədir: onlarda başlıq, tab, filtr və sütun adları ingiliscədir.

## İlkin şərtlər

- İcazələr: Satış tabı `reporting.sales`, Anbar tabı `reporting.stock`, Debitor borcları tabı `reporting.receivables`, yükləmə düymələri əlavə olaraq `reporting.export` tələb edir. Admin və Accountant-da hamısı var; Sales rolunda yalnız `reporting.sales` var (export yoxdur).
- Faktura PDF endpoint-i (`GET /api/sales/invoices/{id}/pdf`) üçün `sales.read` icazəsi lazımdır. Onun düyməsi bu ekranda deyil, **Satış sənədləri**ndədir (aşağıda addım 6); `sales.read` həm Admin-də, həm Sales rolunda var.
- Demo sənədləri təxminən 20 gün əvvələ aiddir: satış hesabatında "Başlanğıc" tarixini genişləndirmək lazım gələ bilər (şəkil 1-dəki kimi).

## Bütün hesabatlar

Üç hesabat, **Dövriyyə-qalıq cədvəli** və **Hesab kartı** eyni quruluşdadır: parametrlər, sonra **Yarat** (Ctrl+Enter), **Çap** (brauzerin çap pəncərəsi) və hesabatda varsa **CSV** və **XLSX**. Cədvəlin üstündəki sətir rəqəmlərin nəyə aid olduğunu, nə vaxt yaradıldığını və neçə sətir olduğunu göstərir.

Çap olunan səhifədə başlıq, həmin sətir və cədvəl olur. Yuxarı panel, pəncərələr zolağı, yan menyu, hesabat tabları, parametrlər və düymələri, aşağıdakı sətir və yeniləmə bildirişi çap olunmur. Ekran tünd mövzuda olsa da, çap açıq mövzuda çıxır.

## Yükləmələrdə düstura oxşayan mətn

Bu, yalnız hesabatlara deyil, tətbiqdəki bütün **CSV** və **XLSX** yükləmələrinə aiddir. `=`, `+`, `-` və ya `@` ilə (boşluqlardan sonra və ya tam enli formada da), yaxud tabulyasiya və ya sətir keçidi ilə başlayan mətn xanasının əvvəlinə apostrof `'` əlavə olunur ki, cədvəl proqramı onu icra etməsin, mətn kimi göstərsin. Mətnin içində vergül, nöqtəli vergül, tabulyasiya və ya sətir keçidindən sonra bu simvollardan biri gələndə də belə olur. Məsələn, `-Nümunə` adı faylda `'-Nümunə` kimi yazılır. Rəqəm xanaları mətn deyil və bu qayda ilə dəyişdirilmir. Faylı başqa sistemə yükləyirsinizsə, apostrofu silin.

## Addımlar

1. **Hesabatlar bölməsini açın** və alt menyuda **Satış təhlili**, **Anbar qalıqları** və ya **Debitor borcları** seçin; hər biri öz tabını açır. "Hesabatlar" ekranında üç tab var: **Satış**, **Anbar**, **Debitor borcları**. Satış tabında filtrlər: **Başlanğıc** (tarix), **Son** (tarix), **Qruplaşdırma** (Müştəri, Məhsul, Ay). "Başlanğıc" tarixini geriyə çəkin ki, köhnə demo sənədləri də düşsün:

   ![](../img/reports/01-sales.png)

2. **Məhsula görə qruplaşdırma.** "Qruplaşdırma" seçimində **Məhsul** seçin — sütunlar: Məhsul, **Məbləğ** (ƏDV-siz), **ƏDV**, **ƏDV daxil məbləğ**, **Miqdar**; sonunda "Cəmi" sətri:

   ![](../img/reports/02-sales-by-product.png)

3. **Anbar hesabatı.** **Anbar** tabına keçin. Qalıqlar anbarlar üzrə göstərilir, hər anbarın altında onun məhsulları olur: hər sətirdə **Miqdar** və **Dəyər**, anbar sətrində anbarın ara cəmi, sonda **Cəmi** sətri. Məhsulları gizlətmək və ya açmaq üçün anbarın adına klikləyin. Mənfi rəqəm qırmızı rəngdədir. Bu günün hesabatında **Miqdar**dan sonra daha iki sütun var: **Rezervdə** (açıq sifarişlərin və onlardan yaradılmış qaralama qaimələrin tutduğu miqdar) və **Sərbəst** (miqdardan rezerv çıxılır; rezerv qalıqdan çoxdursa, mənfi olur). Anbarı olmayan sifarişlərin malları **Anbarsız** sətrindədir. Qalığı olmayan, amma rezerv edilmiş məhsul 0 miqdarla göstərilir. Keçmiş tarixdə bu sütunlar olmur, **Miqdar** göstəricisi söndürüləndə də gizlənir. **Yarat** hesabatı yenidən oxuyur. Ekran şəkli köhnədir və əvvəlki sadə məhsul siyahısını göstərir:

   ![](../img/reports/03-stock.png)

   **Parametrlər…** hesabatın nə göstərdiyini saxlayır; pəncərədəki **Yarat** düyməsi basılana qədər heç nə dəyişmir:
   - **Tarixə** (qalıqların tarixi; hər dəfə bu gündən başlayır);
   - **Qruplaşdırma**: **Anbar, sonra məhsul** və ya **Məhsul, sonra anbar**;
   - **Anbar** (biri və ya hamısı) və **Məhsul adının hissəsi**;
   - **Göstəricilər**: Miqdar, Dəyər (ən azı biri açıq qalır);
   - **Göstərilsin**: **Detal sətirləri** (söndürülübsə yalnız qrup sətirləri), **Yekun cəm**, **Mənfi rəqəmlər qırmızı rəngdə**.

   Düymələrin altındakı sətir hansı parametrlərin tətbiq olunduğunu göstərir. Tarixdən başqa hər şey bu brauzerdə, hər istifadəçi üçün ayrıca yadda saxlanılır. Anbar və ya məhsul filtri qoyulubsa, cəmlər süzülmüş sətirlərin cəmidir, üzləşdirmə isə bütün hesabata aiddir. Yüklənən fayllar tarixə, qruplaşdırmaya və filtrlərə uyğundur; onlarda həmişə anbar, məhsul, miqdar və dəyər sütunları, bu gün üçün isə rezervdə və sərbəst sütunları da olur.

4. **Debitor borclar və yaşlanma.** **Debitor borcları** tabında sütunlar: Müştəri, **Vaxtı çatmayıb**, **1-30**, **31-60**, **61-90**, **90+** (gecikmə günləri), **Kredit qalığı**, Cəmi:

   ![](../img/reports/04-receivables-ageing.png)

5. **CSV/XLSX yükləmə (işləyir).** Hər tabda **Yarat** və **Çap** düymələrinin yanında **CSV** və **XLSX** linkləri görünür (`src/Web/erpcore-web/src/pages/ReportsPage.tsx`, `reporting.export` icazəsi tələb edir):

   ![](../img/reports/05-export-buttons.png)

   Klikləmək faylı yükləyir — məsələn `sales-2026-12-01-2026-12-09-customer.csv` — və tab hesabatda qalır. Linklər adi `<a href="/api/reporting/...">` naviqasiyasıdır və PR #169-dan bəri service worker-in `navigateFallbackDenylist` siyahısı (`src/Web/erpcore-web/src/hostPaths.ts`; `vite.config.ts` onu import edir) bütün host yollarını — `/api`, `/bff`, `/connect`, `/Account`, OpenID Connect callback-ləri, `/.well-known`, `/health`, `/alive`, `/mcp`, `/openapi` — keşlənmiş qabıq (`index.html`) əvəzinə şəbəkəyə buraxır. Əvvəl klik `index.html` qaytarırdı; indi `scripts/smoke-image.sh` yığılmış `/sw.js`-dən denylist-i oxuyur və bir host yolu əskikdirsə image-i uğursuz sayır.

6. **Faktura PDF-i.** **Satış > Satış sənədləri**ni açın, **keçirilmiş** sətri seçib **Çap** basın, ya da qaiməni açıb **Çap: Faktura** basın ([satış sənədləri](sales-documents.md)). Fayl `GET /api/sales/invoices/{id}/pdf` ünvanından gəlir (`sales.read` icazəsi). Aşağıdakı şəkildə AZ demo şirkətinin **FV/2026/0001** demo fakturası görünür:

   ![](../img/reports/06-invoice-pdf.png)

   **Qeyd:** `/api/sales/invoices/{id}/pdf` ünvanını daxil olmuş tabın ünvan sətrində açmaq da indi işləyir, çünki service worker `/api`-ni şəbəkəyə buraxır (PR #169). Ekran düyməsi bundan asılı deyil: o, baytları `fetch` ilə alıb blob-dan saxlayır.

## Gözlənilən nəticə

- Hər tab öz cədvəlini və cəmi sətrini göstərir; cəmilər bütün dövrü əhatə edir, bir səhifəni yox.
- **CSV/XLSX:** export endpoint-ləri (`GET /api/reporting/{tab}/export`) məbləğləri onluq dəqiqliklə ixrac edir və ekrandakı linklər faylı yükləyir: service worker `/api`-ni şəbəkəyə buraxır (PR #169).
- **Faktura PDF:** **Satış sənədləri**ndə **Çap** ilə, ya da `GET /api/sales/invoices/{id}/pdf` ilə — daxil olmuş sessiya və ya bearer token ilə.

### Uyğunlaşma (reconciliation) bannerləri

Serverin göndərdiyi vəziyyətə görə cədvəlin üstündə banner çıxa bilər:
- "Jurnala yazılır (N sənəd)" — N sənədin mühasibatlaşdırması hələ gedir; rəqəmlər jurnala çatanda fərq yox olur.
- "N əməliyyat jurnala yazılmadı — jurnaldakı yazılış xətalarına baxın" — **Hesabatlar > Jurnala yazılmayan əməliyyatlar** səhifəsinə baxın ([aşağıda](#jurnala-yazılmayan-əməliyyatlar)).
- "Subuçot ilə jurnal arasında fərq: X PLN" — subuçot ilə jurnal arasında X fərq var.
- "X PLN jurnalın özünün yazmadığı anbar hərəkətlərindədir (yerdəyişmələr, inventarizasiya düzəlişləri)" — jurnal bu hərəkətləri özü yazmır.
- Qeyd: "Üzləşdirmə yalnız filtrsiz hesabat üçün göstərilir."

## Dövriyyə-qalıq cədvəli

PR #276 ilə əlavə olunub. `ledger.read` icazəsi lazımdır (Admin və Accountant rolları).

1. **Hesabatlar > Dövriyyə-qalıq cədvəli** açın. Valyuta və sütunlar görünür: **Hesab**, **Debet**, **Kredit**, **Fərq (debet − kredit)**; **Cəmi** sətri debet və krediti toplayır.
2. Lazımdırsa dövr seçin; susmaya görə bütün vaxtdır. Başlanğıc tarixi seçəndə ekran yazır: "Açılış qalığı daxil deyil: rəqəmlər yalnız seçilmiş dövrün yazılışlarıdır."
3. Jurnala yazılmamış əməliyyatlar varsa, onların sayı xəbərdarlıq kimi göstərilir; rəqəmlər natamam ola bilər.

Bu ekranda yükləmə düyməsi yoxdur.

## Hesab kartı

`ledger.read` icazəsi lazımdır. Jurnal hər dəfə bir hesab üzrə oxunur.

1. **Hesabatlar > Hesab kartı** açın və **Hesab** seçin. Sətirlər ən köhnədən başlayaraq göstərilir: **Tarix**, **Təsvir**, **Debet**, **Kredit**, **Qalıq (debet − kredit)**.
2. Lazımdırsa dövr seçin. Açılış qalığı daxil deyil.
3. Bütün yazılışı hesabları ilə görmək üçün təsvirə klikləyin.

Ekran ən çoxu 500 sətir göstərir və bu saya çatanda bunu bildirir. Qalanını görmək üçün daha qısa dövr seçin. Storno düyməsi və yükləmə yoxdur.

## Jurnala yazılmayan əməliyyatlar

`ledger.read` icazəsi lazımdır.

1. **Hesabatlar > Jurnala yazılmayan əməliyyatlar** açın. Hər sətir jurnala yazılmamış bir sənəddir, səbəbi ilə birlikdə.
2. Həll olunanları da görmək üçün **Həll olunanları da göstər** seçin.

Təkrar cəhd üçün hələ ekran yoxdur. Siyahıda sənədin nömrəsi yox, mənbənin daxili ID-si göstərilir.

## Tez-tez rast gəlinən xətalar

| Kod | Ekrandakı mesaj | Səbəb və həll |
|---|---|---|
| `reporting.request_invalid` (400) | "Hesabat yüklənmədi: The period starts after it ends." | Başlanğıc tarixi Son tarixindən sonradır. |
| `reporting.request_invalid` (400) | "Hesabat yüklənmədi: A date is yyyy-MM-dd." | Tarix formatı səhvdir (məsələn 2026-12-08). |
| `reporting.request_invalid` (400) | "Hesabat yüklənmədi: A grouping is period, customer or product." | Qruplaşdırma dəyəri yanlışdır (API-də). |
| 403 | "Bu hesabata baxmaq icazəniz yoxdur." | Tabın icazəsi yoxdur (Sales rolunda Anbar və Debitor borcları yoxdur). |
| 403 (yükləmə) | "Bunu ixrac etmək üçün icazəniz yoxdur." | `reporting.export` icazəsi yoxdur. |

## Əlaqəli səhifələr

- [dashboard.md](dashboard.md) — yekun kartlar
- [products.md](products.md), [partners.md](partners.md) — hesabatların mənbəyi olan qeydlər
- [sales-documents.md](sales-documents.md) — qaimələr və onların PDF-ləri
- [not-yet-on-screen.md](not-yet-on-screen.md) — ledger və postinglər (API)
