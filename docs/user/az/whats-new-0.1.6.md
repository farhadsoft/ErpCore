# 0.1.6 versiyasında yeniliklər

0.1.6 versiyası 24 dekabr 2026-da buraxıldı. Tam siyahı [dəyişikliklər jurnalındadır](../../../CHANGELOG.md) (ingiliscə). 0.1.5-dən yeniləmə: [self-hosting](../../self-hosting.md).

## Yeniləmədən əvvəl oxuyun

- **Yeni miqrasiyalar, yeniləmə onları özü tətbiq edir:** malın vəziyyətləri və mal mədaxilində təchizatçı üçün cədvəl və sütunlar (Anbar), qaimə sətrinin qiymət aldığı qiymət sənədi üçün sütunlar (Satış). Onlar yalnız əlavə edir; heç bir məlumat köçürülmür. Əvvəlcə ehtiyat nüsxə çıxarın.
- **Rolların və hüquqların dəyişikliyi yoxdur.**
- **Yeni şirkətin qiymət növləri ölkəsinə görə adlanır.** Azərbaycandakı yeni şirkət **Maya**, **Satış** və **Topdan** alır, başqa ölkədə **Cost**, **Sales** və **Wholesale**. Mövcud şirkətlər öz adlarını saxlayır.

## Yeni

- **Qiymət təyini ekranda.** **Satış > Qiymətlərin təyin edilməsi** (**Kataloqlar** altında; `catalog.write` hüququ ilə görünür) qiymət təyini sənədlərini göstərir və birini məhsullar üzrə qiymət növləri cədvəli kimi açır: cari və yeni qiymət. Onu məhsul qrupundan, bütün məhsullardan, qiyməti olmayan məhsullardan və ya başqa qiymət növündən doldurun; qiymətləri % ilə dəyişin; yadda saxlayın, təsdiqləyin, təsdiqi geri qaytarın, yeni qaralamaya köçürün və ya qaralamanı silin. Təsdiq və geri qaytarma `catalog.prices.post` tələb edir (susmaya görə yalnız Administrator). **Tənzimləmələr > Qiymətlər** sənədin keçmiş tarix daşımasına icazə verən açardır. Azərbaycan dilində qiymət siyahısı indi **Qiymət növü** adlanır.
- **Təsdiqlənmiş qaimə qiyməti aldığı sənədi saxlayır.** Təsdiqlənmiş qaimə qiymətini qiymət təyini sənədindən almışsa, həmin sənədin təsdiqi geri qaytarıla bilməz. Rədd edilmə mesajı bu qaimələrdən 10-nu satışı oxuya bilən üzvə göstərir (mağaza məhdudiyyəti altında yalnız üzvün mağazalarınınkını). Qaralamalar, sifarişlər və kredit qaimələri heç vaxt mane olmur; kredit qaiməsi sənədi azad etmir, ona görə yeni qiyməti yeni qiymət sənədi ilə təyin edin. Yeniləmədən əvvəl təsdiqlənmiş qaimələr təsdiqin geri qaytarılmasına mane olmur.
- **Mal mədaxili təchizatçını göstərir.** Yeni mədaxil **Təchizatçı**, **Təchizatçının sənəd nömrəsi** (64 simvola qədər) və **Şərh** (500 simvola qədər) alır; mal məxarici **Şərh** alır. Forma təchizatçını soruşur; tərəfdaşları oxuya bilməyən üzvdə belə xana yoxdur. Təchizatçının adı mədaxil təsdiqlənəndə ona köçürülür. Bazar alışları üçün bir dəfə "Bazar" adlı təchizatçı yaradın. Təsdiqlənmiş anbar sənədinin şərhi dəyişdirilə bilməz. Bax [Anbar sənədləri](stock-documents.md).
- **Fayldan ilkin qalıq, ekranda.** **Anbar > Sənədlər > İlkin qalıqlar > Fayldan yüklə** (`inventory.opening` hüququ). Şablonu endirin, `.xlsx` və ya `.csv` faylı (ən çox 2000 sətir və 2 MB) və tarix seçin. Fayl dərhal yoxlanır, heç nə yazılmır. **Yüklə** əvvəlcə soruşur, sonra ya hamısını, ya heç nəyi təsdiqləyir: hər anbar üçün bir sənəd. Bax [İlkin qalıqlar](opening-stock.md).

## Daha yaxşı

- **Bağlı dövr tarixin altında deyilir:** **Pulu qaytar** və ya **Əks yazılış et** bağlı dövrə görə rədd ediləndə mesaj, dövrün bağlandığı gün ilə birlikdə, tarix sahəsinin altında görünür.
- **Bəzi mağazalarla məhdudlaşdırılmış üzv başqa mağazanın kassasından keçən pulu geri qaytara bilməz.** Məhdudiyyəti hələ saxlamaq mümkün deyil, ona görə bunu hələ heç kim görmür.

## Hələ hazır deyil

- Qiymət təyini: rədd mesajı qaimələrə keçid vermir; "Mal mədaxilindən" doldurma yoxdur; maya hüququ olmayan üzv sənədi köçürəndə gizli maya sütunu itir.
- Pul çıxışı yalnız mal mədaxilindəki təchizatçıdır: təchizatçı borcu və təchizatçıya ödəniş hələ yoxdur.
- Kassa ekranı hələ yoxdur. Günün yekunu kassadakı pul deyil.
- Üzvü bəzi mağazalarla məhdudlaşdırmaq hələ mümkün deyil.
- Məxaric və ya yerdəyişmə hələ də bu günün tarixini alır.
- Şirkət hələ ƏDV ödəyicisi olmadığını qeyd edə bilməz.
- Azərbaycanca bələdçi hələ **qiymət siyahısı** deyir, menyu yollarında da; ekran isə indi **qiymət növü** deyir.
- `000` hesabını mühasib hələ təsdiqləməyib: ondan əvvəl ilkin qalıqla şirkətin real məlumatını daxil etməyin.
- Bu versiyanın Azərbaycan, ukrayna və polyak mətnləri doğma danışan tərəfindən oxunmayıb.
