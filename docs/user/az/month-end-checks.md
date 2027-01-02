# «Ay sonu»: yeddi yoxlama

## Məqsəd

Ayın sonunda yeddi rəqəm iki tərəfdən tutuşdurulur: **sənədlər üzrə** və **jurnal üzrə**. Bu səhifə hər rəqəmin haradan gəldiyini və fərq olanda nə etməli olduğunuzu yazır. Ayı bağlamağa qədər olan bütün addımlar [Ayın sonu: mühasib üçün](month-end.md) səhifəsindədir. Mühasibat və ya vergi məsləhəti deyil.

**Mühasib** və ya **Administrator** rolu lazımdır.

## «Ay sonu» ekranı

0.1.16-dan sonrakı versiyada proqram yeddi yoxlamanı bir səhifədə göstərir.

1. **Hesabatlar > Mühasibat > Ay sonu** açın. Menyuda onu jurnalı oxumaq hüququ (`ledger.read`) olan görür.
2. Ayı iki oxla seçin. Gələcək ay seçilmir.
3. Dövr barədə sətri oxuyun: açıq, qismən bağlı və ya bağlı, bağlanma tarixi varsa, o da. Dövrü administrator **Tənzimləmələr > Şirkət** bölməsində bağlayır.
4. Cədvəli oxuyun. Hər yoxlamada **Sənədlər üzrə**, **Jurnal üzrə** və **Nəticə** var: **✓ Uyğundur** və ya məbləği ilə **✕ Fərq**.
5. Rəqəmi araşdırmaq üçün **Sənədlər üzrə** altında yoxlamanın adına basın: onun hesabatı və ya siyahısı açılır. 5 və 6-cı yoxlamalarda adın altındakı siyahılardan birinə basın. Hesab kartı üçün **Jurnal üzrə** altında hesabın adına basın. Ad yalnız rolunuz həmin ekranı aça bilirsə keçid olur. **Köçürmələr və sahibkarın pulu** yalnız bu ay və keçən ay üçün sadalanır.
6. **Bağlamazdan əvvəl** bölməsini oxuyun: qaralama satış sənədləri, qaralama anbar sənədləri və jurnala yazılmayanlar. Qaralamaların keçidi var. Jurnal sətrində keçid yalnız çatışmayan əməliyyat olanda var.
7. **Yenidən yoxla** rəqəmləri bir də oxuyur. **Çap** səhifəni çap edir.

Tire o deməkdir ki, rəqəm oxunmayıb: rolunuzun onu oxumağa hüququ yoxdur və ya oxumaq alınmayıb. Oxumaq alınmayanda mesaj və yenidən cəhd düyməsi görünür. Tire olan sətir tutuşdurulmur. Bu, «düz gəlir» demək deyil. 5–7-ci yoxlamalara `payments.read` və `payments.out` lazımdır.

Rəqəmi əl ilə götürmək və ya onu başa düşmək üçün aşağıdakı cədvəldən istifadə edin.

Kod: `src/Web/erpcore-web/src/ledger/MonthEnd.tsx`; test: `src/Web/erpcore-web/src/App.monthEnd.test.tsx`.

## Hansı rəqəm haradan gəlir

Nümunədə ay dekabrdır, son gün 31 dekabr. Hesab nömrələri Azərbaycan hesablar planındandır.

| № | Nə yoxlanır | Sənədlər üzrə | Jurnal üzrə |
|---|---|---|---|
| 1 | Anbarın dəyəri, 31 dekabra | **Hesabatlar > Anbar qalıqları**, **Parametrlər…** > **Tarixə** = 31 dekabr, anbar və məhsul filtri yoxdur: **Cəmi**, dəyər | 205, son qalıq |
| 2 | Müştərilərin borcu, 31 dekabra | **Hesabatlar > Debitor borcları**, **Tarixə** = 31 dekabr, müştəri seçilməyib: **Cəmi** | 211, son qalıq |
| 3 | Ayın satışı, ƏDV-siz | **Hesabatlar > Satış təhlili**, dekabr, müştəri və məhsul seçilməyib: **Cəmi**, **ƏDV-siz məbləğ** (ƏDV ödəyicisi olmayanda **Məbləğ**) | 601, ayın krediti çıxılsın debeti |
| 4 | Ayın satışının ƏDV-si | Həmin hesabat: **Cəmi**, **ƏDV** | 521, ayın krediti çıxılsın debeti |
| 5 | Ayın nağd pulu | [Aşağıdakı hissələr](#5-və-6-pulun-hissələri) | 221, ayın debeti çıxılsın krediti |
| 6 | Ayın bank və kart pulu | [Aşağıdakı hissələr](#5-və-6-pulun-hissələri) | 223, ayın debeti çıxılsın krediti |
| 7 | Müştərilərdən əvvəlcədən alınmış pul, 31 dekabra (sifarişlər və köhnə proqram) | **Satış > Ödəniş qəbzləri**, **Sifarişlər üzrə alınmış pul** tabı, tarix = 31 dekabr: cəm | 543, kredit qalığı |

Jurnal rəqəmini **Hesabatlar > Dövriyyə-qalıq cədvəli** açıb götürün:

- 1, 2 və 7: dövrün başlanğıcı boş, sonu 31 dekabr. **Son qalıq** sütunu.
- 3–6: yalnız dekabr. **Dövriyyə** sütunu.

### 5 və 6: pulun hissələri

| Hissə | Harada | 5: nağd | 6: bank və kart |
|---|---|---|---|
| Müştəri pulu | **Satış > Ödəniş qəbzləri**, dövr = ay, siyahının altında | üstəgəl **Nağd, bütün dövr** | üstəgəl **Bank, bütün dövr** və **Kart, bütün dövr** |
| Xərclər | **Pul vəsaitləri > Xərclər**, dövr = ay, **Haradan** üzrə | çıxılsın **Kassa (nağd)** | çıxılsın **Bank** |
| Təchizatçılara ödənişlər | **Pul vəsaitləri > Təchizatçılara ödənişlər**, dövr = ay, siyahının altında | çıxılsın **Nağd, bütün dövr** | çıxılsın **Bank, bütün dövr** |
| Başlanğıc pul, tarixi ayın içindədirsə | **Pul vəsaitləri > Başlanğıc pul və borclar** | üstəgəl hər kassanın nağd pulu | üstəgəl **Bank** rəqəmi |
| Pul köçürmələri və sahibkarın pulu | **Pul vəsaitləri > Kassa**, **Bütün mağazalar** (bir kassa varsa, seçim yoxdur), **Köçürmələr və sahibkarın pulu**, **Ay** | **Kassalarda dəyişiklik**, öz işarəsi ilə | **Bankda dəyişiklik**, öz işarəsi ilə |

- Qaytarılan pul, müştəri sifarişi üzrə pul və ləğvlər siyahıların cəmlərində öz işarəsi ilə sayılıb.
- **Kart, bütün dövr** sətri yalnız kartla pul olanda və ya **Kart** seçiləndə görünür.
- **Köçürmələr və sahibkarın pulu** yalnız bu ayı və keçən ayı göstərir. 5 və 6-nı vaxtında yoxlayın.

## Fərq olanda

**Fərq = sənədlər üzrə çıxılsın jurnal üzrə.** Müsbət fərq: sənədlərdə daha çoxdur. Mənfi fərq: jurnalda daha çoxdur. Yoxlama yalnız fərq sıfır olanda düz gəlir.

Hər yoxlama üçün bu ardıcıllıqla gedin:

1. 5 və 6-da bütün beş hissəni götürdüyünüzü yoxlayın. Qalan yoxlamalarda filtrləri götürün və tarixləri yoxlayın.
2. **Hesabatlar > Jurnala yazılmayan əməliyyatlar** açın. Hər iki siyahı boş olmalıdır. Sənəd varsa, səbəbini aradan qaldırın və **Hamısını təkrar et** basın; düyməni görmürsünüzsə, administratora deyin.
3. Bir az gözləyin və rəqəmləri yenidən oxuyun: yeni sənəd hələ jurnala yazılır ola bilər.
4. **Hesabatlar > Hesab kartı** açın, hesabı və ayı seçin. Onu sənəd siyahısı ilə tarix və məbləğ üzrə tutuşdurun. Qarşılığı olmayan sətri tapın.
5. Aşağıdakı cədvəldə səbəbi axtarın.
6. Fərqi izah edə bilmirsinizsə, ayı bağlamayın. Ayı, yoxlamanın nömrəsini, iki rəqəmi və fərqi administratora yazın. Jurnala əl ilə yazılış daxil etmək üçün ekran yoxdur.

| № | Əvvəlcə nəyə baxmalı |
|---|---|
| 1 | Jurnala yazılma əlavə edilməzdən əvvəl təsdiqlənmiş inventarizasiyalar ([necə izah etməli](month-end.md#köhnə-inventarizasiyalardan-yaranan-anbar-fərqini-izah-etmək)). 0.1.14-dən əvvəl keçmiş tarixlə təsdiqlənmiş və ayın sərhədindən keçən qaimə və ya kredit qaiməsi. |
| 2 | Tarixi qaimənin tarixindən əvvəl olan və ayın sərhədindən keçən ödəniş və ya kredit qaiməsi. |
| 3, 4 | Jurnala yazılmamış qaimə və ya kredit qaiməsi. API ilə əks etdirilmiş yazılış: hesab kartı onu göstərir. |
| 5, 6 | **Hələ jurnalda deyil** və ya **Jurnala yazılmayıb** vəziyyətli xərc, təchizatçıya ödəniş, köçürmə, sahibkarın pulu, başlanğıc pul. **Xərclər**də cəmlərin altındakı sətir belə xərclərin məbləğini yazır. Müştəri ödənişləri və qaytarılan pulda belə işarə yoxdur: **Jurnala yazılmayan əməliyyatlar** açın və siyahını hesab kartı ilə tutuşdurun. |
| 7 | Sifariş üzrə alınmış və ya qaytarılmış, yaxud köhnə proqramdan gətirilmiş, jurnala yazılmamış pul. |

Səbəblərin tam cədvəli: [Fərq haradan yaranır](month-end.md#fərq-haradan-yaranır).

## Ayı bağlamazdan əvvəl

1. **Satış > Satış sənədləri**, **Qaralama**: aya aid qaimələri və kredit qaimələrini təsdiqləyin.
2. **Anbar** menyusunda qaralama mədaxil və yerdəyişmələri yoxlayın. Mədaxil qaralamasının tarixi saxlanıldığı tarix, yerdəyişmənin tarixi son saxlanma günüdür və hər ikisi hələ dəyişə bilər, ona görə hamısına baxın. **Ay sonu** ekranı yalnız tarixi seçilmiş ayın sonunadək olanları sayır.
3. **Jurnala yazılmayan əməliyyatlar** boş olmalıdır.
4. Yeddi yoxlamanı bir də aparın, sonra [ayı bağlayın](month-end.md#4-ayı-bağlayın) (**Administrator**).

## Server oxumaları (administrator və inteqrator üçün)

| Sorğu | Nə verir | İcazə |
|---|---|---|
| `GET /api/reporting/month-end?month=2026-12` | 1–4-cü yoxlamalar | `ledger.read` |
| `GET /api/payments/month-end?month=2026-12` | 5–7-ci yoxlamalar | `payments.read`, `payments.out` və `ledger.read` |
| `GET /api/sales/invoices/drafts/count?to=2026-12-31` | Tarixi həmin günədək olan qaralama qaimə və kredit qaimələrinin sayı | `sales.read` |
| `GET /api/inventory/documents/drafts/count` | Qaralama mədaxil və yerdəyişmələrin sayı, tarixsiz | `inventory.read` |

- Hər yoxlamada `documents` (sənədlər üzrə), `journal` (jurnal üzrə), `difference` və `matches` gəlir.
- `month` yazılmasa, şirkətin cari ayı götürülür.
- Server pulu özü toplayır: ayın tarixli bütün pul sətirləri, o cümlədən köçürmələr, sahibkarın pulu və başlanğıc pul. Kart bank sayılır.
- 1-ci yoxlamaya `reporting.stock` və `inventory.cost.read`, 2-yə `reporting.receivables`, 3 və 4-ə `reporting.sales` də lazımdır. İcazə yoxdursa, həmin yoxlamanın rəqəmləri boşdur. Boş rəqəm «düz gəlir» demək deyil.
- Standart **Mühasib** və **Administrator** rollarında bu icazələrin hamısı var.
- Yalnız bəzi mağazalarla məhdudlaşdırılmış istifadəçiyə iki `month-end` oxuması bağlıdır. Qaralama sayları ona öz payını verir.
- Başqa valyutada sənəd olanda 1–4 oxuması rəqəm əvəzinə xəta qaytara bilər.

Ətraflı: [API əlavəsi](api-appendix.md).

## Əlaqəli səhifələr

- [Ayın sonu: mühasib üçün](month-end.md)
- [Hesabatlar](reports.md)
- [Müxabirləşmələr arayışı](posting-reference.md)
- [Təchizatçıya ödəniş](supplier-payments.md)
