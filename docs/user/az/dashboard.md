# Əsas göstəricilər

## Məqsəd

Şirkətin vəziyyətini bir ekranda görmək: seçilmiş ayın və ondan əvvəlki ayın satışları, açıq və gecikmiş debitor borcları, anbarın dəyəri, son 12 ayın satışları, diqqət tələb edən işlər və ən böyük müştərilər. Şəkillər **PL demo şirkəti "Demo Sp. z o.o."** üzərində çəkilib (valyuta **PLN**, ƏDV 23%) — demo sənədləri bu şirkətdədir; yeni AZ şirkətində sənəd olmadığı üçün satış rəqəmləri sıfır olur.

**Dil qeydi:** naviqasiya və panel seçilmiş interfeys dilinə uyğun dəyişir. Şəkillər köhnədir və əvvəlki quruluşu göstərir.

## İlkin şərtlər

- İcazə: `reporting.dashboard`. Admin, Accountant və Sales rollarında var.
- Kartlar ayrıca icazələrə bağlıdır: satış kartları `reporting.sales`, debitor kartları `reporting.receivables`, anbar kartları `reporting.stock`. İcazəsi olmayan kart **heç göstərilmir** — server qərar verir.
- Məlumatlar seçilmiş şirkətə aiddir (yuxarı paneldəki şirkət menyusu).

## Addımlar

1. **Hesabatlar > Göstəricilər** açın (**Ümumi baxış** qrupu). **Əsas** bölmə və funksiyaların siyahısıdır, rəqəm göstərmir ([naviqasiya](navigation.md)). Başlıq "Əsas göstəricilər"-dir. Yanında **Dövr** (bu ay və ondan əvvəlki 11 ay; keçmiş ay onun son gününə görə göstərilir), **Yenilə** və "<tarix> tarixinə · PLN" sətri ilə son yenilənmə vaxtı var. Admin sessiyasında bütün hissələr görünür:
   - dörd kart: seçilmiş ayın və ondan əvvəlki ayın satışları (ƏDV-siz), gecikmiş hissəsi ilə "Açıq debitor borcları" və bitmiş məhsulların sayı ilə "Anbarın dəyəri" (hərəkət görmüş, indi qalığı olmayan məhsullar);
   - "Satış, son 12 ay": keçirilmiş sənədlərin ƏDV-siz sütunlu qrafiki, mənfi aylar fərqli rəngdə. "Cədvəl kimi göstər" eyni rəqəmləri cədvəldə verir. Telefonda qrafik yana sürüşür və ən yeni aylardan açılır;
   - "Diqqət tələb edir": keçirilməmiş qaralama fakturalar və jurnala yazılmamış əməliyyatlar, hər biri öz ekranına aparır;
   - "Ən böyük müştərilər": seçilmiş ayda satışı ən çox olan beş müştəri, payı ilə, və qalanları üçün bir sətir.

   ![](../img/dashboard/01-admin.png)

2. **Məhdud rol ilə müqayisə.** Demo şirkətinin `sales@demo.example.com` istifadəçisi (Sales rolu, ictimai demo şifrəsi `Demo!Passw0rd#1`) eyni paneli açır: `reporting.sales` və `reporting.dashboard` var, `reporting.receivables` və `reporting.stock` yoxdur — ona görə debitor və anbar kartları görünmür. Rolun oxuya bilmədiyi başqa hissələr də göstərilmir:

   ![](../img/dashboard/02-sales-role.png)

## Gözlənilən nəticə

- Admin hər şeyi görür; Sales debitor və anbar kartlarını görmür.
- Məbləğlər şirkətin valyutasında (demo: PLN) və iki ondalıqla göstərilir.
- Kartlar və qrafik `/api/reporting/dashboard` sorğusundan gəlir; məlumat real vaxtda hesablanır.

## Tez-tez rast gəlinən xətalar

| Kod / mesaj | Məna | Həll |
|---|---|---|
| 403, "Forbidden" | `reporting.dashboard` icazəsi yoxdur; panel səhifəsi xəta mesajı kimi "Forbidden" göstərir. | Admin-dən icazə istəyin. |
| "Göstəricilər yüklənir…" | Məlumat hələ yüklənir. | Gözləyin; davam edərsə, səhifəni yeniləyin. |
| Kartların bir qismi yoxdur | Bu, xəta deyil: rolun həmin kartın icazəsi yoxdur. | Rolun icazələrini yoxlayın. |

Qeyd: panel rəqəmləri hesabatlarla eyni mənbədən gəlir; uyğunlaşma (reconciliation) bannerləri [reports](reports.md) səhifəsində izah olunur.

## Əlaqəli səhifələr

- [reports.md](reports.md) — satış, anbar və debitor hesabatları
- [navigation.md](navigation.md) — şirkət dəyişmək
- [not-yet-on-screen.md](not-yet-on-screen.md) — rolların idarəsi (API)
