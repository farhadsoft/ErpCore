# 0.1.4 versiyasında yeniliklər

0.1.4 versiyası 24 dekabr 2026-da buraxıldı. Tam siyahı [dəyişikliklər jurnalındadır](../../../CHANGELOG.md) (ingiliscə). 0.1.3-dən yeniləmə: [self-hosting](../../self-hosting.md).

## Yeniləmədən əvvəl oxuyun

- **Qiymət təyin etmək `catalog.prices.post` tələb edir.** `PUT /api/catalog/price-lists/{id}/items` ilə bir qiymət təyin etmək üçün indi bu icazə lazımdır; onu yalnız Administrator rolu daşıyır. Mühasib və Anbar ilkin rolları əvvəl qiymət təyin edə bilirdi, yeniləmədən sonra edə bilmir. Rolun icazələrini dəyişən ekran və ya API yoxdur, ona görə qiymətləri Administrator təyin etməlidir. Məhsul kartında **Qiymət əlavə et** düyməsi yalnız bu icazə ilə görünür. Qiymət ən çoxu 99999999999999.9999 ola bilər, dörd onluq rəqəmlə. Bu gündən (UTC) əvvəlki `validFrom` `422 catalog.price_date_past` ilə rədd edilir; yalnız `catalog.settings.manage` icazəsi olan şəxs `allowPastDates` açarını açarsa qəbul olunur (susmaya görə söndürülüb). Tarix yazılmayıbsa, bu gün götürülür. Bax [Qiymətlərin təyin edilməsi](set-prices.md).
- **Dövrü bir tarixə qədər bağlamaq olur.** **Tənzimləmələr > Şirkət > Dövr bu tarixədək bağlıdır** (dəyişmək üçün `identity.company.manage` lazımdır) sonuncu bağlı günü təyin edir. Bundan sonra həmin günə və ondan əvvəlki günlərə tarixlənmiş mal mədaxili, anbar keçirməsi, hesab-faktura, kredit qaiməsi (qaralamanın keçirilməsi də), ödəniş və mühasibat storno yazılışı rədd edilir (`400 identity.period_closed`; kredit-nota qaralamasının keçirilməsi `400 sales.credit_note_period_closed` qaytarır). Kimsə tarix təyin etməyənə qədər heç nə dəyişmir. Köhnə tarixlə keçirən inteqrasiya bu cavaba hazır olmalıdır. Bax [Tənzimləmələr](settings.md) və [API əlavəsi](api-appendix.md).
- **Yeni miqrasiyalar, yeniləmə onları özü tətbiq edir:** `AddPriceSetting` (qiymət təyini qaralamaları üçün beş cədvəl; sıra nömrəsi almış sənəd yarandıqdan sonra geri qaytarma rədd edilir), `AddTenantClosedUntil` (bir boş ola bilən sütun), `AddEmployeeToInvoice` və `AddEmployeeToStockDocument` (sənəddə işçi; keçirilmədən sonra dəyişikliyi rədd edən verilənlər bazası qoruyucuları ilə) və `AddOpeningStock` (anbar sənədlərində ləğv sütunları və onların qoruyucusu). Əvvəlcə ehtiyat nüsxə çıxarın.
- **İlkin qalığın öz icazəsi var: `inventory.opening`** (yalnız Administrator) və yeni kapital hesabı `000` istifadə olunur; mövcud hesablar planına o, ilk ilkin qalıq sənədində bir dəfə əlavə olunur. Mühasibiniz `000` hesabını təsdiq etməyənə qədər onunla real şirkət məlumatı daxil etməyin. Bax [İlkin qalıqlar](opening-stock.md).

## Yeni

- **İlkin qalıq.** **Anbar > Sənədlər > İlkin qalıqlar** şirkətin əvvəlcədən sahib olduğu malları seçdiyiniz tarixə anbar üzrə miqdar və vahidin maya dəyəri ilə qəbul edir. Hərəkəti olan məhsul üçün rədd edilir, ona görə onu anbarın ilk mədaxilindən, məxaricindən və ya inventarizasiyasından əvvəl daxil edin. Təchizatçıya borc yaratmır və sonradan heç bir məhsul hərəkət etməyibsə ləğv oluna bilər. API: `POST /api/inventory/opening-stock` və `POST /api/inventory/opening-stock/{id}/cancel`. Yalnız Azərbaycan və Ukrayna. Bax [İlkin qalıqlar](opening-stock.md).
- **Sənəddə işçi.** Keçirilmiş satış qaiməsi, kredit qaiməsi, mal mədaxili, məxaric, yerdəyişmə, inventarizasiya və ilkin qalıq (və onun ləğvi) onu edən işçini id və adla saxlayır. Ekranlar işçi soruşmur: server daxil olmuş şəxsin öz işçisini və ya API-də `employeeId` ilə göstərilən işçini yazır. Tanınmayan işçi rədd edilir (`400 identity.employee_unknown`), deaktiv edilmiş işçi də (`409 identity.employee_inactive`). Sonradan adın dəyişməsi keçirilmiş sənədi dəyişmir. Bax [Tənzimləmələr](settings.md#i̇şçilər).
- **Satış sifarişində və qaimədə qiymət siyahısı, ekranda.** Yeni sifariş və ya qaimə şirkətin əsas qiymət siyahısı ilə başlayır. Məhsul seçəndə onun qiyməti sənədin tarixinə doldurulur; üzərindən yazmaq olar. Siyahıda qiyməti olmayan məhsul sahəni boş qoyur və qeyd göstərir. Siyahını və ya tarixi dəyişəndən sonra qiymətlər **Qiymətləri yenilə** basılana qədər qalır. Kredit qaiməsində qiymət siyahısı yoxdur. Bax [Satış sənədləri](sales-documents.md).
- **Mədaxilin tarixi var.** Forma bu gündən başlayır və əvvəlki günü qəbul edir; o, sənədin, hərəkətlərin və jurnal yazılışının tarixi olur, nömrənin ilini də müəyyən edir. Rədd edilir: bu gündən sonra, 1 yanvar 2000-dən əvvəl və ya mədaxildəki malın həmin anbarda keçirilmiş inventarizasiyasının günü və ya ondan əvvəl. Bax [Anbar sənədləri](stock-documents.md).
- **Qiymət təyini qaralamaları, yalnız API.** `GET`, `POST`, `PUT` və `DELETE /api/catalog/price-setting/documents` ən çox 20 qiymət siyahısı, 5000 məhsul və 20000 qiymət üçün yeni qiymətlərin qaralamasını saxlayır (oxumaq: `catalog.read`; yazmaq: `catalog.write`). Maya siyahısı `inventory.cost.read` olmayan istifadəçiyə göstərilmir və ona toxunulmur. `GET` və `PUT /api/catalog/price-settings` bir açarı, `allowPastDates`-i saxlayır. Qaralama hələ keçirilə bilmir və heç bir ekran ondan istifadə etmir.

## Dəyişdi

- **ƏDV ödəyicisi olmayan şirkətin qaiməsi hər sətir üçün bir məbləğ və bir yekun çap edir:** qaimənin, qaytarma kredit qaiməsinin, qiymət üzrə kredit qaiməsinin PDF-ində və qaralamanın önizləməsində xalis məbləğ, ƏDV dərəcəsi, ƏDV sütunu və ƏDV sözləri yoxdur. Status sənəddə saxlanılan statusdur. ƏDV ödəyicisinin sənədləri əvvəlki kimi çap olunur. Buraxılış tarixindəki statusdan fərqli statusla saxlanmış qaimə qaralamasının önizləməsi keçirmədə olduğu kimi `409 sales.vat_status_changed` cavabı verir; kredit qaiməsi qaralaması heç vaxt rədd edilmir. Hələ heç bir şirkət status qeyd edə bilmir, ona görə bu gün heç kim üçün heç nə dəyişmir.
- **Hərəkətlər siyahısında və ixracında Tarix sütunu var** (mədaxilin tarixi).

## Hələ hazır deyil

- Qiymət təyini sənədləri hələ keçirilə bilmir; yalnız qaralamalar var.
- İşçi ekranda seçilmir.
- Məxaric və yerdəyişmə hələ də bu günün tarixini alır.
- Şirkət ƏDV ödəyicisi olmadığını hələ qeyd edə bilmir.
- Bu versiyanın Azərbaycan, Ukrayna və Polşa mətnlərini ana dilində oxuyan yoxlamayıb.
