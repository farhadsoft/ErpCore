# Funksiyaların vəziyyəti / Feature status

> **Sections 1–2, the issue states and the defect list were checked against the code on 2026-12-14.** The facts come from reading the code. No test was run for this refresh and **no screen was clicked in a browser**. "Ready" means: the screen is in the code and has tests. It does not mean somebody tried it by hand.
>
> Later changes are described in [CHANGELOG.md](../CHANGELOG.md); sections 1–2 below were not all rewritten for them. Some lines were updated again on 2026-12-15.
>
> **English summary.**
> - **Ready on screen:** accounts and company switch; users and roles (invite, resend, revoke, change roles, disable); customers, suppliers (with addresses, contact persons and adding the second role), products and their group trees; warehouses; customer orders, sales invoices, credit notes, payment receipts, document structure and movements; goods receipt, issue and transfer (each with a journal and a read-only view of a posted document) and stock counts; sales, stock (with Reserved and Free), receivables and trial balance reports with downloads where listed below; chart of accounts, account card and posting failures; audit log; company settings; Studio; search.
> - **API only:** emailing an invoice; deleting a sales order; barcodes; retrying a single posting failure (the screen retries all) and journal reversal; mapping ledger account roles; a list of all journal entries; loading products and customers from an XLSX or CSV file (no prices).
> - **Not started:** purchases, cash and bank documents, e-qaimə.
> - **Partial:** AI assistant (off until the operator configures a provider; never tried with a live model), MCP (one tool), Rules and Importing (skeletons).
> - **Formats:** company number and date formats are on screen. ADR-0010 was amended for them ([ADR-0012](adr/0012-presentation-is-configuration.md)).
>
>

Bu sənəd sahibkar üçün funksiya vəziyyətidir: nə ekranda var (**Hazır**), nə qismən işləyir və ya yalnız API ilədir (**Backend hazır, ekran yoxdur**), nə planlaşdırılır. Əsas dil Azərbaycan dilidir; ingilis dili xülasəsi yuxarıdadır. **Daimi layihə qaydası ([ADR-0007](adr/0007-no-riba.md), `NoInterestTests`):** ErpCore-da **riba (faiz / sələm) yoxdur** — gecikmə faizi, faizli hissəli ödəniş/kredit, faiz hesablanması və ya sistem tərəfindən yaradılan faiz gəlir/xərc müxabirləşmələri heç vaxt olmur.

Sübut bazası: 2026-12-14. Kod oxunub; testlər bu yeniləmə üçün işlədilməyib və **heç bir ekran brauzerdə kliklənməyib**. Aşağıdakı yoxlama siyahıları sahibkarın özünün keçməsi üçündür.
- Bələdçi: [docs/user/README.md](user/README.md) (az əsas, en güzgü) və modul səhifələri: [docs/user-guide/feature-status.md](user-guide/feature-status.md).

---

## 1. Hazır (Ready) — sahibkarın klikləyə bildiyi ekranlar

Hər bölmə sahibi özünün yoxlaya biləcəyi addım siyahısıdır: addımlar, gözlənilən nəticə, bələdçi linki və sübut (test adı və/yaxud şəkil).

### 1.1 Qeydiyyat, e-poçt təsdiqi, təsdiq linkinin yenidən göndərilməsi

Bələdçi: [az/getting-started](user/az/getting-started.md) · [en](user/en/getting-started.md)

- [ ] `/Account/SignUp` açılır, boş forma görünür.
- [ ] Şirkət (AZ, AZN, uydurma 10 rəqəmli VÖEN) və admin məlumatları doldurulur, göndərilir.
- [ ] "Email sent" səhifəsi görünür; Development-də təsdiq linki konteyner logundadır (`docker compose -f deploy/docker-compose.local.yml logs erpcore-app | grep -i -A 4 "email to"` — link mövzu sətrindən üç sətir aşağıdadır, ona görə `-A 4` lazımdır).
- [ ] Link açılır, e-poçt təsdiqlənir, login mümkün olur.

**Gözlənilən nəticə:** yeni şirkət + ilk admin yaranır; təsdiqsiz e-poçt ilə login `identity.email_not_confirmed` xətası verir; mövcud e-poçtla qeydiyyatda isə səhifə xəta göstərmir (`identity.email_taken` daxildə tutulur, `SignUp.cshtml.cs:61-68`), eyni `"Check your email…"` mesajını qaytarır və mövcud hesabın sahibinə məktub göndərir.
**Sübut:** `SignUpTests`, `AuthenticationTests` + `user/img/getting-started/01-signup-empty.png`, `02-signup-filled.png`, `03-signup-done.png`, `04-email-confirmed.png`.

### 1.2 Login, logout, şifrə bərpası

Bələdçi: [az/getting-started](user/az/getting-started.md), [az/account](user/az/account.md) · [en getting-started](user/en/getting-started.md), [en account](user/en/account.md)

- [ ] `/bff/login` → `/Account/Login`; demo şifrə ilə daxil olunur, SPA açılır.
- [ ] Logout (`/bff/logout`) sessiyanı bağlayır, login səhifəsinə qayıdır.
- [ ] ForgotPassword → logdakı reset linki → ResetPassword: yeni şifrə işləyir, köhnəsi `identity.invalid_credentials` verir (`AccountService.cs:141-142`; `identity.invalid_password` yalnız şifrə uzunluğu/qaydası xətasıdır).
- [ ] ResendConfirmation təsdiq linkini yenidən loglayır.

**Gözlənilən nəticə:** sessiya cookie ilə işləyir; səhv şifrə və kilidlənmə (lockout) düzgün xəta verir; auth səhifələri rate-limitlidir (`auth-strict`: 10/60 s ünvan, 5/300 s e-poçt; `/Account/ConfirmEmail` isə ayrıca `auth-confirm` 10/60 s bucket-indədir və giriş limitini xərcləmir).
**Sübut:** `AuthenticationTests`, `RefreshAndLockoutTests`, `AuthRateLimitTests` + `user/img/getting-started/05-login.png`, `07-logged-out.png`, `user/img/account/01-forgot-password.png`, `02-reset-password.png`, `03-resend-confirmation.png`.

### 1.3 Dəvəti qəbul etmək

Bələdçi: [az/invitations](user/az/invitations.md) · [en](user/en/invitations.md)

- [ ] Şifrəsiz istifadəçi üçün link `/Account/AcceptInvitation` açır: şifrə təyin edilir və dəvət bir addımda qəbul olunur.
- [ ] Mövcud hesablı istifadəçi `/Account/Invitations` siyahısında dəvəti görür və login-dən sonra qəbul edir.
- [ ] Qəbuldan sonra üzv yeni şirkətin məlumatlarını görür (şirkət dəyişdirici).

**Gözlənilən nəticə:** üzvlük yaranır, dəvət birdəfəlikdir. Dəvət göndərmək artıq ekrandadır (§1.15).
**Sübut:** `InvitationAcceptTests`, `InvitationLifecycleTests` + `user/img/invitations/01-accept-form.png`, `02-accepted.png`, `03-invitations-list.png`.

### 1.4 Shell, naviqasiya, mövzu, şirkət dəyişmək

Bələdçi: [az/navigation](user/az/navigation.md) · [en](user/en/navigation.md) · modul detalları: [user-guide/web-shell.md](user-guide/web-shell.md)

- [ ] SPA açılır: yuxarıda beş bölmə — **Satış**, **Alış**, **Anbar**, **Hesabatlar**, **Tənzimləmələr** — solda seçilmiş bölmənin alt menyusu. Girişdən sonra **Satış > Satış sənədləri** açılır (`navigation.ts`).
- [ ] Ekranı olmayan bəndlər menyuda göstərilmir. **AI köməkçi** düyməsi yalnız `metadata.definitions.manage` icazəsi olanlarda görünür; provayder qurulmayıbsa, panel bunu yazır.
- [ ] Mövzu seçimi üç variant verir: **İşıq** (☀), **Qaranlıq** (☾) və **Avtomatik** (◐); o, yuxarı panelin sonundakı **istifadəçi menyusundadır**. İşıq/Qaranlıq brauzerdə (`erpcore.theme`) saxlanılır; Avtomatik açarı silir və əməliyyat sistemini **canlı** izləyir — sistem görünüşü dəyişəndə səhifə yenidən yüklənmədən palitra dəyişir. Heç bir açar yoxdursa (ilk giriş) Avtomatik sayılır.
- [ ] Dil düyməsi yuxarı panelin sağında **EN** və **AZ** seçimlərini verir və dili **səhifəni yenidən yükləmədən** dəyişir (`LocaleProvider`, `erpcore.locale`); rəqəmlər, pul və tarixlər də dilin preset-ini izləyir (`i18n/presets.ts`); şirkətin saxladığı format varsa, veb onu yükləyib tətbiq edir (§1.13). Ukrayna kataloqu mövcuddur, amma `OFFERED_LOCALES` `['en','az']` olduğu üçün təklif edilmir (D5).
- [ ] Bütün ekranlar Calm Ledger palitrası və repozitoridə saxlanılan şriftlərlə çəkilir: mətn Source Sans 3, rəqəmlər IBM Plex Mono, ₼ ayrıca 1,148 B-lıq üzdən; heç nə xarici saytdan yüklənmir.
- [ ] İstifadəçi menyusu (`SessionBar.tsx`) e-poçtu və onun ilk hərfi olan avatarı göstərir, menyuda mövzu bölməsi və **Çıxış** var (çıxış antiforgery tokenli gizli formanı göndərir); şirkət seçimi isə yuxarı panelə, **ErpCore** adının yanına köçürülüb (`TenantSwitcher.tsx`, react-aria `MenuTrigger`) və ikinci şirkətə keçir (`POST /bff/tenant`, yalnız `204`-də reload) — məlumatlar yeni şirkətə görə dəyişir. Cari şirkəti yenidən seçmək heç nə göndərmir.

**Gözlənilən nəticə:** naviqasiya biznes dilindədir və seçilmiş dilə uyğundur; ekranı olmayan bəndlər menyuda yoxdur; şirkət dəyişəndə yalnız o şirkətin məlumatları görünür (RLS); dil dəyişəndə səhifə yenidən yüklənmir və yarımçıq forma itmir; hər iki mövzuda tətbiqin çəkdiyi 27 mətn və 5 UI cütü WCAG AA-ya uyğundur (tokenlərin özündən hesablanır; bütün mümkün kombinasiyalar yoxlanmır); bölmə paneli, alt menyu, yuxarı panel və açıq menyular üzərində axe pozuntusu yoxdur.
**Sübut:** `App.test.tsx` (9), `components/SectionBar.test.tsx` (5), `components/SideNav.test.tsx` (7), `components/TopBar.test.tsx` (14), `auth/TenantSwitcher.test.tsx`, `i18n/i18n.test.ts`, `theme.test.ts`, `styles/fonts.test.ts`, `styles/external.test.ts`, `TenancyTests` (say: test fayllarındakı `it` bəndləri; 12 Dec yeniləməsi üçün işlədilməyib) + `user/img/navigation/01-sidenav.png` … `04-dark-theme.png` (şəkillər əvvəlki sol panelli görünüşdür).

### 1.5 Müştərilər və təchizatçılar

Bələdçi: [az/partners](user/az/partners.md) · [en](user/en/partners.md)

- [ ] Partnyorlar → Entity picker-də customer/supplier seçilir.
- [ ] Yeni müştəri (`customer.json`): ad, növ, VÖEN (10 rəqəm), ölkə, e-poçt, telefon, kredit limiti; səhv VÖEN dəqiq xəta verir.
- [ ] Saxlanılır, siyahıda görünür, redaktə olunur.
- [ ] Təchizatçı siyahısı (`supplier.json`: kredit limiti olmadan eyni sahələr) eyni qaydada işləyir.

**Gözlənilən nəticə:** metadata API (`/api/metadata/records/{customer,supplier}`) ilə əsas kart üçün CRUD; VÖEN/NIP/EDRPOU ölkə formatına görə yoxlanılır; səhv saxlama `metadata.record_invalid` verir. Siyahıda axtarış və qrup ağacı da var (§1.16). Mövcud partnyora ikinci rolun (`customer`/`supplier`) verilməsi, ünvan kitabçası və əlaqə şəxsləri yadda saxlanmış kartın altında ekrandadır (`parties/PartyDetails.tsx`).
**Sübut:** `RecordQueryTests`, `TaxIdsTests`, `PartyQueryTests`, `PartyRolesTests`, `MetadataForm.test.tsx` + `user/img/partners/01-customer-list.png` … `06-supplier-list.png` (6 şəkil).

### 1.6 Məhsullar

Bələdçi: [az/products](user/az/products.md) · [en](user/en/products.md)

- [ ] Məhsullar siyahısı açılır.
- [ ] Yeni məhsul: vahid, ƏDV dərəcəsi, növ (mal/xidmət); səhv doldurma validation xətası verir.
- [ ] Saxlanılır və siyahıda görünür.

**Gözlənilən nəticə:** `/api/metadata/records/product` ilə CRUD; Sales rolunun yazmağa icazəsi yoxdur (403 `metadata.forbidden` — `user/img/permissions/02-sales-records.png`).
**Sübut:** `CatalogProductTests`, `ProductQueryTests` + `user/img/products/01-list.png`, `02-form.png`, `04-saved.png`.

### 1.7 Studio: xüsusi sahələr, versiyalar, rollback

Bələdçi: [az/studio](user/az/studio.md) · [en](user/en/studio.md)

- [ ] Studio açılır, mövcud sahələr görünür.
- [ ] "Endirim %" sahəsi əlavə olunur, overlay preview göstərilir.
- [ ] Tətbiq edilir: sahə müştəri formasında görünür.
- [ ] Versiyalar siyahısı görünür; əvvəlki versiyaya rollback işləyir.
- [ ] Xüsusi seçim (`enum`) sahəsində **Edit options**: adı dəyişmək, seçim əlavə etmək və istifadə olunmayan seçimi silmək; qeyddə saxlanan seçimin silinməsi rədd edilir (`metadata.option_in_use`).

**Gözlənilən nəticə:** dəyişiklik JSON Patch kimi JSON Schema ilə yoxlanılır, versiyalanır və geri qaytarıla bilir; Sales rolunun menyusunda Studio bəndi yoxdur (`user/img/permissions/01-sales-studio.png`).
**Sübut:** `StudioPage.test.tsx`, `DiscountFieldE2ETests`, `OverlayVersioningTests` + `user/img/studio/01-fields.png` … `06-rolled-back.png` (6 şəkil).

### 1.8 İdarə paneli (Dashboard)

Bələdçi: [az/dashboard](user/az/dashboard.md) · [en](user/en/dashboard.md)

- [ ] Admin ilə daxil olunur: bu ayın satışı, ödənilməmiş qaimələr, anbar dəyəri görünür (demo seed: EUR, 19%).
- [ ] Sales rolunda panel azaldılmış görünür (icazəyə görə).

**Gözlənilən nəticə:** `/api/reporting/dashboard` məlumatları ledger ilə uzlaşır; rol məhdudiyyəti tətbiq olunur.
**Sübut:** `ReportingReportTests` + `user/img/dashboard/01-admin.png`, `02-sales-role.png`.

### 1.9 Hesabatlar (cədvəllər və CSV/XLSX yükləmə hazır; qaimə PDF-i Satış sənədləri ekranındadır)

Bələdçi: [az/reports](user/az/reports.md) · [en](user/en/reports.md)

- [ ] Hesabatlar → Sales: From tarixi genişləndirilir (seed qaimələri 75 günə qədər geriyə tarixlidir), cədvəl görünür; məhsula görə qruplaşdırma işləyir.
- [ ] Stock və Receivables (ageing) hesabatları açılır.

**Gözlənilən nəticə:** üç hesabat cədvəli və uyğunlaşma bannerləri ledger ilə uzlaşır; səhv sorğu `reporting.request_invalid` verir.
- **CSV/XLSX yükləmə — HAZIR (DONE):** export endpoint-ləri (`GET /api/reporting/{sales,stock,receivables}/export`, `ExportWriterTests`) `ReportsPage.tsx`-dəki adi `<a href="/api/reporting/{tab}/export?...">` linkləri ilə brauzerdə yüklənir, çünki service worker-in `navigateFallbackDenylist` siyahısı `/api` də daxil olmaqla bütün host yollarını şəbəkəyə buraxır (`src/Web/erpcore-web/src/hostPaths.ts`, `vite.config.ts` onu import edir). `hostPaths.test.ts` hər yolu pin edir, `scripts/smoke-image.sh` isə siyahını yığılmış `/sw.js`-dən oxuyub yoxlayır.
- **Qaimə PDF — EKRANDADIR (DONE; yeni ekranda):** **Satış > Satış sənədləri** jurnalında təsdiqlənmiş sənədi seçib **Çap**, qaimə formasında isə **Çap: Qaimə** basılır. Baytlar `apiFetch` ilə alınıb blob-dan saxlanılır, serverin `Content-Disposition` adı istifadə olunur (`sales/api.ts`, `download.ts`). `GET /api/sales/invoices/{id}/pdf` SHA-256 ilə təsdiqlənir (`InvoicePdfTests`). Qaralama çap edilmir. `user/img/reports/06-invoice-pdf.png` şəkli Playwright skriptinin birbaşa `fetch()` çağırışı ilə çəkilib; yeni ekranın şəkli yoxdur.
**Sübut:** `ReportingReportTests`, `ExportWriterTests`, `banner.test.ts`, `hostPaths.test.ts`, `sales/api.test.ts`, `journal/DocumentJournal.test.tsx` + `user/img/reports/01-sales.png` … `05-export-buttons.png` (5 hesabat şəkli; `06-invoice-pdf.png` API çıxışı nümunəsidir).

### 1.10 Satış sənədləri: jurnal və qaimə forması

Bələdçi: [az/sales-documents](user/az/sales-documents.md) · [en](user/en/sales-documents.md) · [user-guide/sales](user-guide/sales.md)

- [ ] **Satış > Satış sənədləri** açılır: qaimələr ən yenidən köhnəyə, hər dəfə 50 sətir; **Daha çox göstər** davamını əlavə edir. **Dövr** və **Filtr** nömrə, müştəri, anbar, məbləğ və statusa görə daraldır.
- [ ] **Yarat**: müştəri, anbar, tarix və məhsul sətirləri doldurulur, **Yadda saxla** — məbləğləri server hesablayır; **Təsdiqlə** (sualda **Bəli**) nömrə verir.
- [ ] Təsdiqlənmiş sənəddə **Çap** PDF-i yükləyir; qaralama çap edilmir.
- [ ] **Satış > Qaytarmalar** kredit qaimələrini göstərir və çap edir; yeni kredit qaiməsi təsdiqlənmiş qaimədən yaradılır (§1.11).

**Gözlənilən nəticə:** xəta səhifədə mətnlə göstərilir; təsdiqlənmiş sənəd dəyişdirilmir. **Qismən:** qaiməni e-poçtla göndərmək yalnız API ilədir. Açıq pəncərələr yazdığınızı saxlayır: başqa bölməyə keçəndə heç nə soruşulmur; yadda saxlanmamış dəyişikliyi olan pəncərəni bağlayanda və şirkət dəyişəndə əvvəlcə soruşulur.
**Sübut:** `journal/DocumentJournal.test.tsx` (23), `documents/InvoiceForm.test.tsx` (18), `sales/api.test.ts`, `InvoicePdfTests` (say: `it` bəndləri; bu yeniləmə üçün işlədilməyib; ekran şəkli yoxdur).

### 1.11 Sifariş, ödəniş, kredit qaiməsi, sənədin strukturu

- [ ] **Satış > Müştəri sifarişləri** > **Yarat**: sifariş qaralaması (anbar və şərh istəyə bağlıdır), sonra **Əsasında yarat** ilə qaimə.
- [ ] Təsdiqlənmiş qaimədən ödəniş qəbulu və kredit qaiməsi (mal qaytarılması və ya qiymət azalması) yaradılır. **Satış > Ödəniş qəbzləri** siyahısı görünür.
- [ ] Sənəd formasında strukturu (sifariş → qaimə → kredit qaimələri və ödənişlər, qalan məbləğ) və hərəkətləri açmaq olur.

**Gözlənilən nəticə:** xidmət sətri qaytarıla bilmir (`sales.credit_not_goods`); kredit qaiməsi qaralaması dəyişdirilmir. Təsdiqlənmiş qaimənin şərhi dəyişdirilmir və silinmir, ora şəxsi məlumat yazmayın.
**Sübut:** `SalesOrders.test.tsx`, `DocumentActions.test.tsx`, `CreditNoteForm.test.tsx`, `DocumentStructure.test.tsx`, `OrderInvoiceTests`, `CreditNoteTests`, `PriceCreditNoteTests`, `PaymentsFlowTests`, `DocumentStructureTests`.

### 1.12 Anbar

- [ ] **Anbar** bölməsi: anbar yaratmaq/redaktə, mal qəbulu, mal çıxışı, anbarlararası köçürmə, inventarizasiya, mal hərəkətləri.
- [ ] **Qalıqlar** hesabatı anbar və ya məhsul üzrə, bu gün üçün **Rezerv** və **Sərbəst** sütunları ilə.

**Gözlənilən nəticə:** sərbəst qalıqdan çox istənəndə qaimə qaralaması xəbərdarlıq edir, heç nə bloklanmır. Qəbul, çıxış və köçürmənin hər biri jurnalla açılır; təsdiqləmədən sonra nömrə və tarix görünür, maya dəyəri 0 olan sətir üçün xəbərdarlıq çıxır. **Qismən:** qəbul, çıxış və köçürmənin qaralaması yoxdur. İnventarizasiyada xidmət məhsulu seçilə bilir, amma təsdiqləmə rədd edilir (`inventory.product_not_stocked`). İnventarizasiya fərqi mühasibat jurnalına yazılır (artıq gəlirə, əskik xərcə); köçürmə yazılmır, bu imkandan əvvəlki sayımlar da yazılmır.
**Sübut:** `inventory/inventory.test.tsx`, `inventory/posting.test.tsx`, `inventory/StockDocuments.test.tsx`, `pages/StockReport.test.tsx`, `StockPostingTests`, `CountPostingTests`, `ReservationTests`.

### 1.13 Şirkət ayarları

- [ ] **Ayarlar**: şirkət rekvizitləri və loqo, hüquqi rekvizitlər, ədəd və tarix formatı, ƏDV dərəcələri, mənfi qalıq ayarı.

**Gözlənilən nəticə:** saxlanılan format ekranlara tətbiq olunur. Dəyişmək üçün uyğun icazə lazımdır.
**Sübut:** `settings/settings.test.tsx`, `CompanyProfileTests`, `CompanyLegalDetailsTests`, `DisplayFormatTests`, `VatRateSettingsWriteTests`.

### 1.14 Mühasibat ekranları və audit jurnalı

- [ ] **Hesabatlar > Dövriyyə balansı** açılır.
- [ ] **Ayarlar > Hesablar planı**: hesab siyahısı, əlavə etmək, adını dəyişmək, deaktiv etmək.
- [ ] **Ayarlar > Audit jurnalı**: filtr, səhifələmə, CSV/XLSX.
- [ ] **Hesabatlar > Hesab kartı** və **Jurnala yazılmayan əməliyyatlar** (yalnız oxumaq, `ledger.read`).
- [ ] Yadda saxlanmış müştəri və ya təchizatçının kartı altında **Ünvanlar** və **Əlaqə şəxsləri** (yazmaq üçün `parties.write`).

**Qismən:** jurnala yazılmayan əməliyyatın təkrar cəhdi, storno və bütün yazılışların vahid siyahısı üçün ekran yoxdur. Hesablar planı şablonları mühasib tərəfindən təsdiqlənməyib.
**Sübut:** `trialBalance.test.tsx`, `chartOfAccounts.test.tsx`, `accountCard.test.tsx`, `postingFailures.test.tsx`, `PartyDetails.test.tsx`, `AuditLog.test.tsx`, `LedgerPostingTests`, `AuditListTests`.

### 1.15 İstifadəçilər və rollar

- [ ] **Ayarlar > İstifadəçilər və rollar**: e-poçt və rol seçib dəvət göndərmək; gözləyən dəvəti yenidən göndərmək və ya ləğv etmək; aktiv üzvün rollarını dəyişmək və üzvü deaktiv etmək (öz sətrinizdə deyil).

**Qismən:** deaktiv edilmiş üzvü yenidən aktiv etmək mümkün deyil (belə endpoint yoxdur); rol və icazələrin ekranı yoxdur. Təkrarlanan sorğu ikinci məktub göndərə bilər.
**Sübut:** `members/Members.test.tsx`, `App.members.test.tsx`, `MemberAdminTests`, `InvitationLifecycleTests`.

### 1.16 Axtarış, siyahılar və qruplar

- [ ] Yuxarı paneldəki axtarış müştəri, təchizatçı, məhsul və nömrəsi olan satış sənədlərini tapır; `i`, `ı`, `I`, `İ` eyni hərf sayılır.
- [ ] Məhsul, müştəri və təchizatçı siyahılarında axtarış, CSV/XLSX və qrup ağacı var. Müştəri və təchizatçının qrup ağacı ortaqdır. Məhsulun **Artikul** sahəsi var.

**Sübut:** `App.search.test.tsx`, `components/SearchBox.test.tsx`, `groups/groups.test.tsx`, `SearchTests`, `ProductGroupTests`, `PartyGroupTests`.

---

## 2. Backend hazır, ekran yoxdur (API-only)

Bu funksiyalar backend-də hazırdır və testləri keçir, amma SPA-da kliklənə bilən ekranı yoxdur — sahibkar üçün **Ready deyil**. Endpoint təfərrüatı (method, yol, icazə, sorğu/cavab, xəta kodları): [az/api-appendix](user/az/api-appendix.md) · [en/api-appendix](user/en/api-appendix.md). Qısa siyahı: [az/not-yet-on-screen](user/az/not-yet-on-screen.md) · [en](user/en/not-yet-on-screen.md).

| # | Sahə | Əsas endpoint-lər | Sübut (test adları) |
|---|---|---|---|
| 1 | Qaiməni e-poçtla göndərmək | `POST /api/sales/invoices/{id}/send` | `InvoiceSendTests` |
| 2 | Satış sifarişini silmək (yaratmaq və redaktə ekrandadır) | `/api/sales/orders` | `OrderInvoiceTests` |
| 3 | Ştrixkodlar | `/api/catalog/*` | `BarcodesTests` |
| 4 | Jurnala yazılmayan əməliyyatın təkrar cəhdi, storno | `/api/ledger/*` | `LedgerPostingTests`, `JournalAppendOnlyTests` |
| 5 | Mühasibat hesab rollarının təyini | `GET /api/ledger/roles`, `PUT /api/ledger/roles/{role}` | `LedgerPostingTests` |
| 6 | Audit silmə/purge/şəbəkə məlumatı müddəti (yalnız skript) | `scripts/audit-maintenance.sh` | `AuditMaintenanceTests`, `AuditNetworkRetentionTests` |
| 7 | MCP (bir alət: şirkətin rolları) | `/mcp` (bearer token + icazə) | `McpToolPermissionTests`, `McpToolRegistryTests` |
| 8 | Məhsul və anbar kodu qaydası və növbəti kodun önizləməsi (saxlayanda kod hələ verilmir, əl ilə yazılır) | `GET`/`PUT /api/catalog/settings/product-code`, `/api/inventory/settings/warehouse-code`, hər birinin altında `/preview` | `CodeRuleEndpointsTests`, `CodeSeriesServiceTests` |

Nömrələmə (`Numbering`) ayrıca ekran və ya HTTP endpoint istəmir: sənəd nömrələri təsdiqləmə tranzaksiyasında daxili çağırılır (`NumberSeriesServiceTests`).

---

## 3. Planlaşdırılır / qismən (Planned / partial)

### 3.1 ROADMAP-in işarələnməmiş maddələri

[ROADMAP.md](../ROADMAP.md) mənbədir; Bu dəyişiklik ROADMAP maddəsi deyil, ona görə heç bir checkbox dəyişmir. Faza nömrələri layihənin ətraflı daxili planına aiddir; açıq [ROADMAP.md](../ROADMAP.md) qısa siyahıdır.

- **Faza 6 — AI konfiqurator:** endpoint-lər, `openai-compatible` provayder və Studio-da **AI-dan soruş** paneli `main`-dədir. Provayder qurulmayıbsa, funksiya sönülüdür; canlı modellə sınanmayıb. Limitlər yaddaşdadır (self-hosting.md). Bələdçi: [ai-configurator.md](ai-configurator.md).
- **Faza 7 — Import/miqrasiya (7.1–7.2):** Excel/CSV import (AI sütun xəritələmə, dry run); tam tenant export/import. Qismən: məhsul və müştərilərin XLSX/CSV faylından yüklənməsi var (əvvəlcə heç nə saxlamayan yoxlama ilə): “Məhsullar” və “Müştərilər” siyahılarında “Fayldan yüklə” ekranı; qiymətlər yüklənmir, AI sütun xəritələməsi yoxdur (GH #875, [API əlavəsi](user/az/api-appendix.md)).
- **Faza 8 — Self-host və əməliyyat hazırlığı (8.1–8.6):** backup/restore, upgrade proseduru, first-run wizard, təhlükəsizlik keçidi, lokalizasiya (en/pl/uk/ru/az), performans baseline.
- **Faza 9 — erpcore.cloud (9.1–9.5):** hosting, avtomatik provisioning, planlar/billing, hüquqi sənədlər, status page.
- **Faza 10 — açıq mənbə buraxılışı (10.1–10.5):** hüquqi baxış/CLA, erpcore.dev, README screenshot/demo video, v0.1.0 tag.

### 3.2 Açıq backlog issue-ləri (istifadəçi yönümlü, qruplaşdırılmış)

Siyahı 2026-12-09 tarixində açıq tapşırıqlardan seçilib; vəziyyətlər 2026-12-14-də yoxlanılıb.

**Ekranlar və a2 rollout (yeni UI):**
- Onboarding wizard (biznes növünə görə defaultlar)
- Kredit notlarının iki növü (qiymət dəyişikliyi vs mal qaytarılması)
- Şirkət bank hesabları/kassa → ledger hesabları; ödəniş birini seçir
- ƏDV ödəyicisi bayrağı üçün effective-from tarixi
- Hüquqi qaimə sahələri və xarici sənəd nömrəsi (Contracts, 🔒)
- Studio form layout redaktoru
- Məhsulda reorder level (low-stock tile)

**Maliyyə və sənəd düzgünlüyü:**
- Ödəniş müddəti: şirkət/müştəri default-u (PDF-də çap olunur)
- Bölüşdürülməmiş ödənişlər/avanslar (+ PL advance invoice)
- ƏDV reyestri export-u (dərəcəyə görə cəmlər, alıcının VÖEN-i)
- Şirkətin ƏDV dərəcəsi seçimi: [ADR-0009](adr/0009-company-configurable-vat-rates.md) — əsas hissə `main`-dədir: `catalog.vat_rate_settings` cədvəli, `VatRateSettings.Merge` oxu yolu və `GET /api/catalog/vat-rates`-də `isEnabled`/`isDefault`. Dəyişdirmə də `main`-dədir: `PUT /api/catalog/vat-rates/{code}`, `catalog.vat.manage` (yalnız Admin), son açıq dərəcə qaydası üçün `catalog.vat:` prefiksli şirkət kilidi (`pg_advisory_xact_lock`) və bağlı dərəcənin məhsulda rədd edilməsi. Ekranı da `main`-dədir (**Ayarlar**-da ƏDV tabı, `settings/VatTab.tsx`). ƏDV ödəyicisi bayrağı ayrı qərardır — dərəcəni bağlamaq "ödəyici deyiləm" demək deyil
- Alış: kreditor borclar, təchizatçı qaiməsi, GR/IR
- Xarici valyutalı sənədlər; FIFO maya dəyəri
- Qaimə sətri mal/xidmət kodunu və GTIN-i snapshot etmir (posted sənədlər sürüşür)
- İlk təsdiqləmədən əvvəl yaradılmış bir hesab chart importunu boğur
- Ledger refusal sətri itə bilər (`RefuseAsync` hər `DbUpdateException`-u udur)
- Anbar transferləri jurnala yazılmır (bilərəkdən)

**Web shell və UX:**
- Format konfiqurasiyası açıqdır: P0 ([ADR-0012](adr/0012-presentation-is-configuration.md)), P1 (veb formatter və az/en/uk preset-ləri) və P2 (`identity.tenants.display_format`, `identity.formats.manage`, API) `main`-dədir; veb saxlanılan formatı yükləyir və Ayarlar ekranı var (§1.13); PDF və e-poçt (P4) qalır və ayrıca təsdiq tələb edir.
- Calm Ledger: PR0a (ADR-0010 + dizayn qeydləri), PR1 (tokenlər/şriftlər/mövzu), sonra (no-external-host skanı `ts`/`tsx`-ə və `vite.config.ts`-ə genişləndi: 6 fayldan 67-yə, protocol-relative URL-lər də tutulur), **PR2a (dizayn olunmuş sol panel, 20 px xətt ikonları, şirkət menyu düyməsi, nav yazıları kataloqda, `styles/components.css`)** və **PR2b (yuxarı panel, yenidən yüklənməyən dil seçimi, mövzunu və çıxışı özündə saxlayan istifadəçi menyusu, gizli `uk` karkası, `formatLocaleOf`)** `main`-dədir. Qalır — PR0b (Playwright), PR2c–PR7b (ekranların özləri, `uk`-ın təklif edilməsi, alias qatının silinməsi; pul formatı üçün PR2c-nin yerinə format konfiqurasiyası durur). Sonrakı yenidənqurma PR2a-nın sol panelini yeddi bölməli yuxarı panel və alt menyu ilə əvəz etdi. Şrift işi bağlanıb, amma yalnız Inter hissəsində: `InterVariable.woff2` silinib, üç Source Sans 3 üzü isə hələ köhnə `format('woff2-variations')` hint-i ilə bəyan olunur (`fonts.css:20`, `:29`, `:38`) — MDN/caniuse Safari-nin bu formatı qəbul etmədiyini yazır, brauzerdə yoxlanılmayıb. İkinci qalıq: `scripts/docs-screenshots.sh` yeni yuxarı panelin sildiyi həm `.session`, həm də `.theme-toggle` siniflərindən hələ istifadə edir (`:136`, `:141`, `:298`, `:300`, `:302`, `:304`), ona görə `set -euo pipefail` (`:17`) altında icra `capture_getting_started`-dəki `logout` çağırışında (`:234` → `:141`) dayanır, `capture_navigation` (`:267`) heç işə düşmür və `06-first-screen`-dən sonra heç bir şəkil çəkilmir. Yalnız mövzu addımını istifadəçi menyusuna yönəltmək kifayət etmir: giriş, çıxış, şirkət dəyişmə və mövzu addımları birlikdə yenidən yazılmalıdır (çıxış üçün artıq düymə yoxdur — forma `hidden`-dir və `requestSubmit()` ilə göndərilir).

**Üzvlər və dəvətlər:**
- Dəvət e-poçtu tam az dilində; Şirkətə görə dəvət ömrü; Dəvət: refused-save sonrası state, tenant filter, ikinci şirkət link mesajı

**Anbar bug-ları:**
- Təsdiqləmə/sayım inputları sərhədsizdir

**Hesabatlar:**
- `unresolvedFailures` şirkət səviyyəsindədir, hesabatın özünə görə deyil; Statement timeout yoxdur; Həcm benchmark ölçülməyib

### 3.3 Ekranı olmayan bəndlər → a2 rollout addımları

Menyuda göstərilməyən bəndlər (`navigation.ts`): **Alış** — alış sənədləri, təchizatçı sifarişləri, qaytarmalar, alış təhlili; **Pul vəsaitləri** — mədaxil, məxaric, bank çıxarışı, kassalar, bank hesabları, pul axını. Qalan bəndlərin ekranı var.

### 3.4 e-qaimə paneli (blocked)

`src/`-də `qaim` ilə heç nə yoxdur: e-qaimə data paneli hələ mövcud deyil (a2 addım 7). XML package export (`blocked`): rəsmi format linki (`e-QM_fayllarin_formati.rar`) bu şəbəkədən HTTP 403 qaytarır, XSD yoxlanışı olmadan serializer tikilə bilmir.

### 3.5 Yoxlama zamanı tapılan məhsul bug-ları (hər ikisi issue oldu və düzəldildi)

1. **DÜZƏLDİLDİ (bağlı):** PWA service worker-in `navigateFallback`-i `/api` marşrutlarını SPA shell (`index.html`) ilə əvəz edirdi və CSV/XLSX export linklərini, eləcə də birbaşa `/api` PDF keçidlərini sındırırdı. İndi `src/Web/erpcore-web/src/hostPaths.ts` bütün host yollarını — `api`, `bff`, `connect`, `Account`, `signin-oidc`, `signout-callback-oidc`, `.well-known`, `health`, `alive`, `mcp`, `openapi` — tam seqment üzrə, böyük-kiçik hərf fərqinə baxmadan və `?` sərhədini nəzərə alaraq istisna edir; `vite.config.ts` həmin faylı import edir, `hostPaths.test.ts` onu pin edir, `scripts/smoke-image.sh` isə siyahını yığılmış `/sw.js`-dən oxuyub yoxlayır.
2. **DÜZƏLDİLDİ:** `src/Web`-də qaimə PDF düyməsi və ekranı yox idi. İndi **Satış** → **Qaimələr** siyahısı (`pages/InvoicesPage.tsx`, `sales/api.ts`) hər təsdiqlənmiş sənədə **PDF** düyməsi qoyur və faylı blob-dan saxlayır (`download.ts`). Sonradan bu səhifəni sənəd jurnalı əvəz etdi, ən yenidən köhnəyə sıralama, yaratma və təsdiqləmə əlavə olunub; göndərmə ekranı hələ yoxdur (§2, item 1).

---

## Əlaqəli sənədlər

- [İstifadəçi bələdçisi / User guide](user/README.md)
- [API əlavəsi (az)](user/az/api-appendix.md) · [API appendix (en)](user/en/api-appendix.md)
- [ROADMAP.md](../ROADMAP.md)
