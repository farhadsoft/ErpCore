# Mağaza sahibinin bir həftəsi

Proqrama **Administrator** rolu ilə daxil olan mağaza sahibi üçün. Ətraflı: [günün yekunu](sales-documents.md#günün-yekunu), [hesabatlar](reports.md), [təchizatçılara borc](supplier-payments.md), [inventarizasiya](stocktaking.md).

Proqramın ünvanı: ....................................... Serverə baxan adamın telefonu: .......................................

## Hər gün, axşam

### 1. Günün yekunu

**Satış > Günün yekunu** açın. Bu gün göstərilir. **Nəticə** sütunu: **Daxil olan** məbləğdən **Alıcıya qaytarılan** çıxılır, **Ləğv** isə öz işarəsi ilə hesablanır (alınmış pulun ləğvi azaldır, qaytarmanın ləğvi artırır). Nağd, kart, bank, işçi və kassa üzrə ayrıca görünür.\
**Bu, kassadakı pul deyil:** kassanı kassir sayır («[Kassirin bir günü](cashier-day.md)» vərəqi).\
Bir mağazanın kassasında nə qədər nağd pul olmalı olduğunu görmək üçün **Kassa** siyahısından o mağazanı seçin: **Kassada olmalıdır (nağd)** hissəsində **İndi** rəqəmi göstərilir (yalnız bu gün üçün). Şirkətdə bir anbar varsa, **Kassa** siyahısı yoxdur, günün yekunu həmin anbarındır ([kassa](tills.md)).

### 2. Ödənilməmiş satış

Həmin səhifədə **Ödənilməmiş pərakəndə satış** sətri varsa, pulu yazılmamış piştaxta satışı var. Hansı tarixi seçsəniz də görünür.

1. Kassirdən soruşun: pul alınıbmı?
2. Alınıbsa: sətirdə nömrəsi yazılan qaiməni açın, **Ödəniş qəbul et** basın. Yalnız qalan məbləğin hamısı qəbul edilir.
3. Alınmayıbsa və mal qayıdıbsa: qaimədən **Əsasında yarat > Qaytarma (kredit qaiməsi)** ilə qaytarma yazın. Mal alıcıdadırsa, pulu alıb 2-ci bəndi edin.

## Hər həftə

### 3. Kim bizə borcludur

**Hesabatlar > Debitor borcları** açın. **1-30**, **31-60**, **61-90** və **90+** sütunlarındakı pulun vaxtı keçib (gün sayı). Ən köhnəsindən başlayın.

### 4. Biz kimə borcluyuq

**Alış > Hesabatlar > Kimə borcluyuq** açın. Yuxarıda **Borcumuz** yekunudur, ən köhnə borc birinci durur. Təchizatçını açsanız, mədaxillər və **Ödəniş et** görünür.\
Şirkət ƏDV ödəyicisidirsə, bu siyahı yoxdur: proqram həmin borcu hələ hesablamır.

### 5. Hansı mal azalır

**Hesabatlar > Anbar qalıqları** açın, **Miqdar** və **Sərbəst** sütunlarına baxın.

- **Proqram "mal azalır" xəbərdarlığı vermir.**
- Tam qurtarmış mal bu siyahıda adətən **görünmür**. **Əsas göstəricilər** səhifəsindəki **Tükənmiş məhsullar** yalnız onların sayını yazır. Rəfə özünüz baxın.

### 6. Bir rəfi saymaq

Satış az olan vaxt sayın.

1. **Anbar > İnventarizasiya** açın, **Yarat** basıb anbarı seçin.
2. Yalnız saydığınız rəfin mallarını əlavə edin. Yazmadığınız mal dəyişmir.
3. **Faktiki miqdar**: həmin malın **bütün anbardakı** sayı (başqa rəfdə və arxa otaqda olanı da sayın). Heç yoxdursa, 0.
4. **Yadda saxla** basın. Təsdiqlənməmiş qaimə göstərilirsə və mal artıq verilib və ya qaytarılıbsa, əvvəlcə onu təsdiqləyin.
5. **Təsdiqlə** basın, **Bəli** seçin. Proqram qalığın dəyişdiyini yazırsa, işarələnən malı yenidən sayın və **Yenidən sayıldı** basın.

### 7. Ehtiyat nüsxəyə baxmaq

Proqramın içində bunun düyməsi yoxdur. Nüsxə serverdə götürülür və yalnız kimsə onu cədvələ qoyubsa, özü yaranır ([qaydası, ingiliscə](../../self-hosting.md#backup)). Serverə baxan adamla yoxlayın:

1. `erpcore-backup` qovluğunda ən yeni qovluğun adındakı tarix bu gün və ya dünəndir.
2. İçində `erpcore.dump`, `files.tar.gz` və `secrets.tar.gz` var.
3. Nüsxə başqa kompüterə də şifrələnmiş halda köçürülüb. İçində gizli açarlar var: kənar adama verməyin.

## Ayın sonu

Ay bitəndə mühasiblə birlikdə «[Ayın sonu: mühasib üçün](month-end.md)» təlimatını keçin.
