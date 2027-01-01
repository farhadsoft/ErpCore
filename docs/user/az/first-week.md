# Mağazanın ilk həftəsi: 8–14 fevral

Kiçik mağaza sahibi üçün bir həftəlik sınaq ssenarisi: mədaxil, satış, ödəniş, qaytarma, say. Hər addım 23 dekabr 2026-da `main` (71eedd15f) üzərində sınaq stendində yoxlanıb. Şəkillər Azərbaycan dilindədir, Administrator kimi çəkilib. Bütün adlar və rəqəmlər uydurulub.

> **Qaralama.** Azərbaycanca mətni ana dili daşıyıcısı yoxlamayıb. Şəkillərdəki 23.12.2026 və 24.12.2026 tarixləri sınaq məlumatıdır.

**Sınaq şirkətində işləyin, həqiqi şirkətdə yox.** Bu səhifə heç nəyin qanuna uyğunluğunu vəd etmir: vergi və uçot qaydalarına görə məsuliyyət şirkətin özündədir, sualınız varsa mühasibinizdən soruşun.

**0.1.14-ə yeniləməzdən əvvəl hər kassanın ilkin qalığını yazın** (Administrator): **Pul vəsaitləri > Başlanğıc pul və borclar** ([necə yazmalı](tills.md#başlanğıc-pulu-yazmaq)). 0.1.14-dən mağazalarla məhdudlaşdırılmış satıcı kassadan proqrama görə orada olandan çox nağd pul verə bilmir. Həqiqi şirkətdə ilkin pul yazmazdan əvvəl `000` hesabına mühasibin təsdiqi lazımdır.

**Bu səhifənin sonunda:** hələ ekranı olmayan günlər.

## 8 fevral, bazar ertəsi: hazırlıq və mədaxil

### Bazar ertəsindən əvvəl (bir dəfə)

1. **Tənzimləmələr > Şirkət**, **Vergi**: bu həftə ƏDV ödəyicisi olmayan şirkət üçündür. **ƏDV qeydiyyatı** bölməsində **ƏDV ödəyicisidir: Xeyr** olmalıdır (qeydiyyatda soruşulur). Onda əsas dərəcə **ƏDV-yə cəlb olunmayan** olur. **Şirkət** bölməsində **VÖEN**-i yazın və yadda saxlayın. ƏDV ödəyicisi olmayan şirkət satışı VÖEN-siz də təsdiqləyir.

   ![1-ci addım](../img/first-week/0208-01-vergi.png)

   ![1-ci addım](../img/first-week/0208-02-sirket-voen.png)

2. **Anbar > Anbarlar**: **Mağaza 1** və **Mağaza 2** yaradın. **Kod** boş qala bilər: nömrəni proqram verir. Özünüz yazdığınız kod (məsələn, M1, M2) saxlanılır.

   ![2-ci addım](../img/first-week/0208-03-anbar.png)

   ![2-ci addım](../img/first-week/0208-04-anbarlar.png)

3. **Satış > Qiymət növləri**: yaratmaq lazım deyil. **Maya** (maya dəyəri), **Satış** (əsas) və **Topdan** qiymət növləri əvvəldən var. Onları gördüyünüzü yoxlayın. **Maya**-nı yalnız `inventory.cost.read` icazəsi olan üzv (ilkin rollardan Administrator, Mühasib, Anbar) görür. Şəkildəki məlumatlar nümunədir. Azərbaycan mətnini ana dilində oxuyan yoxlamayıb.

   ![3-ci addım](../img/first-week/0208-05-qiymet-siyahilari.png)

4. **Anbar > Məhsullar**: məhsulu yaradın, **Satış qiyməti** yazıb yadda saxlayın. Qiyməti sonra **Qiymət əlavə et** ilə də yazmaq olar. Çay 250 q = 10, Qəhvə 200 q = 15, Şəkər 1 kq = 8.

   ![4-ci addım](../img/first-week/0208-06-mehsul.png)

   ![4-ci addım](../img/first-week/0208-07-qiymet.png)

5. **Alış > Təchizatçılar**: Nümunə Təchizatçı MMC. **Ölkə** mütləqdir. Bazardan da mal alırsınızsa, "Bazar" adlı daha bir təchizatçı yaradın və belə mədaxillərdə onu seçin.

   ![5-ci addım](../img/first-week/0208-08-techizatci.png)

6. **Satış > Müştərilər**: Pərakəndə alıcı. **Ölkə** mütləqdir. Bu plan əl ilə yaradılmış müştəri ilə gedir. Təsdiqləyərkən pulu da almaq üçün mağazanın öz pərakəndə alıcısından istifadə edin ([piştaxta satışı](counter-sale.md)).

   ![6-ci addım](../img/first-week/0208-09-alici.png)

7. **Tənzimləmələr > İstifadəçilər və rollar**: satıcını **Satış** rolu ilə dəvət edin. Satıcı dəvəti qəbul etməlidir. Satıcının **Satış** rolu ödəniş qəbzi və qaytarma yarada bilir. Mal qaytarılmadan qiymətin endirilməsi və ödənişin ləğvi Administrator və ya Mühasib üçündür.

   ![7-ci addım](../img/first-week/0208-10-devet.png)

### 8 fevral: mədaxil

1. **Anbar > Mədaxil > Yarat**. **Anbar**: Mağaza 1. **Təchizatçı**: Nümunə Təchizatçı MMC. Sətirlər (miqdar × maya dəyəri): Çay 20 × 6, Qəhvə 10 × 9, Şəkər 20 × 5. Məhsulu siyahıdan seçin.

   ![1-ci addım](../img/first-week/0208-11-medaxil.png)

2. **Qəsdən səhv:** Çayın miqdarını 0 edin, **Təsdiqlə və bağla**. Sənəd təsdiqlənmir.

   ![2-ci addım](../img/first-week/0208-12-medaxil-sehv.png)

3. Miqdarı 20 edin, **Təsdiqlə və bağla**. Pəncərədə **Cəmi maya dəyəri** 310,00 ₼ olmalıdır. **Bəli**. Sənəd MD nömrəsi alır.

   ![3-ci addım](../img/first-week/0208-13-medaxil-tesdiq.png)

   ![3-ci addım](../img/first-week/0208-14-medaxil-kecirildi.png)

4. **Anbar > Anbar qalıqları**, **Yarat**. Mağaza 1: Çay 20, Qəhvə 10, Şəkər 20.

   ![4-ci addım](../img/first-week/0208-15-qaliqlar.png)

## 9 fevral, çərşənbə axşamı: satış

> Mağaza 1-i **Növ**: **Mağaza** ilə yaratmısınızsa, bu müştəriyə satışda **Təsdiqlə** **Bəli** əvəzinə **Borca satış təsdiqlənsin?** soruşur. **Borca təsdiqlə** basın və yazıldığı kimi davam edin. Bu, aşağıdakı hər satışa aiddir. Qeyd koddan götürülüb; həftə yenidən sınaqdan keçirilməyib.

1. **Satış > Satış sənədləri > Yarat**. Pərakəndə alıcı, Mağaza 1. Çay 4 × 10, Qəhvə 2 × 15. **Qiymət** sütunu **Satış** qiymət növündən dolur (başlıqdakı **Qiymət növü** sahəsi). Cəmi 70.

   ![1-ci addım](../img/first-week/0209-01-satis.png)

2. **Təsdiqlə**, **Bəli**. Sonra **Əsasında yarat > Ödəniş qəbzi**. **Üsul**: **Nağd** əvvəlcədən durur. Birdən çox aktiv anbar olanda pəncərə **Kassa**-nı da soruşur: mağazanın öz kassasını saxlayın. **Məbləğ** 70. **Yadda saxla**.

   ![2-ci addım](../img/first-week/0209-02-odenis.png)

   ![2-ci addım](../img/first-week/0209-03-odenis-alindi.png)

Qalıqlar düz gəlsin deyə ikinci satışı da təsdiqləyin: Şəkər 5 × 8 (şəkli yoxdur). Onu ödənişsiz qoyun. (Kartla ödənişi necə qeyd etmək: [Ödəniş qeyd etmək](sales-documents.md#ödəniş-qeyd-etmək).)

3. **Qəsdən səhv:** yeni satış, Qəhvə 20 ədəd, qiymət 15. Anbarda 8 ədəd var. Miqdarı yazan kimi sətrin altında **Anbarda 8 Ədəd qalıb, tələb olunan: 20 Ədəd.** yazılır. **Təsdiqlə** basın: pəncərə açılmır və satış təsdiqlənmir. Bu, 0.1.16-dan sonrakı versiyadır. Aşağıdakı şəkil əvvəlki ekranı göstərir: orada rədd mesajı pəncərədə çıxır.

   ![3-ci addım](../img/first-week/0209-04-anbarda-catmir.png)

4. Sənədi yadda saxlamadan bağlayın. **Anbar qalıqları**: Çay 16, Qəhvə 8, Şəkər 15.

   ![4-ci addım](../img/first-week/0209-05-qaliqlar.png)

## 10 fevral, çərşənbə: satış və qaytarma

1. Satış: Çay 2 × 10, təsdiqləyin, ödəniş **Nağd** 20. Sənədin altında **Tam ödənilib** yazılır.

   ![1-ci addım](../img/first-week/0210-01-tam-odenilib.png)

2. 9 fevralın 70 manatlıq qaiməsini açın: **Əsasında yarat > Qaytarma (kredit qaiməsi)**. Çay, **Qaytarılan miqdar** 1. **Yadda saxla**, **Təsdiqlə**, **Bəli**. Qaytarma KOR nömrəsi alır.

   ![2-ci addım](../img/first-week/0210-02-qaytarma.png)

   ![2-ci addım](../img/first-week/0210-03-kredit-qaimesi.png)

3. 70 manatlıq qaimədə **Alıcıya qaytarılmalı: 10,00 ₼** görünür.

   ![3-ci addım](../img/first-week/0210-04-qaytarilmali.png)

4. **Anbar qalıqları**: Çay 15.

   ![4-ci addım](../img/first-week/0210-05-qaliqlar.png)

Bu addımlarda 10 manat geri qaytarılmır. Necə qaytarılır: [Alıcıya pul qaytarmaq](sales-documents.md#alıcıya-pul-qaytarmaq). Bir günün pulu: [Günün yekunu](sales-documents.md#günün-yekunu).

## 13 fevral, şənbə: son satış və say

1. Satış: Qəhvə 1 × 15, təsdiqləyin, ödəniş **Nağd** 15. **Tam ödənilib**.

   ![1-ci addım](../img/first-week/0213-01-satis.png)

2. **Anbar > İnventarizasiya > Yarat**, Mağaza 1. **Faktiki miqdar**: Çay 15, Qəhvə 7, Şəkər 14. **Qəsdən səhv:** Şəkərə -1 yazın, **Təsdiqlə**. Sənəd təsdiqlənmir.

   ![2-ci addım](../img/first-week/0213-02-say-sehv.png)

3. 14 yazın, **Təsdiqlə**, **Bəli**. Şəkər: **Uçot üzrə** 15, **Fərq** −1. Çay və Qəhvə: **Fərq** 0.

   ![3-ci addım](../img/first-week/0213-03-say.png)

4. **Anbar qalıqları**: Şəkər 14. Jurnal bu əskiyi də yazır: Dt 731, Kt 205.

   ![4-ci addım](../img/first-week/0213-04-qaliqlar.png)

Bir günün pulu [Günün yekunu](sales-documents.md#günün-yekunu) tabındadır. Hər kassada nə qədər pul var: [kassa](tills.md).

## Çap üçün siyahı

Hər sətri kağızda işarələyin. "Ekran" addımın klikləməklə edilib-edilmədiyini göstərir. `main` (585ce17ba) menyusundan oxunub; brauzerdə yoxlanmayıb. 11 fevral sətri PR #1354-dən sonrakı `main`-dən (b9638c76) oxunub. Seçilmiş qiymətlə qalıq (14 fevral) üçün ekran yoxdur: həmin sətri keçin. Azərbaycanca mətni ana dilində oxuyan yoxlamayıb.

| Edildi | Gün | Addım | Ekran | Harada |
|---|---|---|---|---|
| ☐ | 8 fev | ƏDV statusu, şirkət və VÖEN | Var | Tənzimləmələr > Şirkət, Vergi |
| ☐ | 8 fev | İki anbar | Var | Anbar > Anbarlar |
| ☐ | 8 fev | Hər kassanın ilkin qalığı (0.1.14-ə yeniləməzdən əvvəl) | Var | Pul vəsaitləri > Başlanğıc pul və borclar |
| ☐ | 8 fev | Qiymət növlərini yoxlayın | Var | Satış > Qiymət növləri |
| ☐ | 8 fev | Məhsul və qiyməti | Var | Anbar > Məhsullar |
| ☐ | 8 fev | Təchizatçı, müştəri | Var | Alış > Təchizatçılar, Satış > Müştərilər |
| ☐ | 8 fev | Satıcını dəvət edin | Var | Tənzimləmələr > İstifadəçilər və rollar |
| ☐ | 8 fev | Mədaxil, anbar qalıqları | Var | Anbar > Mədaxil, Anbar qalıqları |
| ☐ | 9 fev | Satış, təsdiq, ödəniş qəbzi | Var | Satış > Satış sənədləri, Əsasında yarat |
| ☐ | 9 fev | Rədd edilən satış (anbarda çatmır) | Var | Satış > Satış sənədləri |
| ☐ | 10 fev | Satış və qaytarma (kredit qaiməsi) | Var | Satış > Satış sənədləri, Əsasında yarat |
| ☐ | 10 fev | Əlavə, ssenarinin addımı deyil: 10,00 ₼-ı alıcıya qaytarın | Var | Satış > Satış sənədləri ([Alıcıya pul qaytarmaq](sales-documents.md#alıcıya-pul-qaytarmaq)) |
| ☐ | 11 fev | Kimə borcluyuq, təchizatçıya ödəniş | Var | Alış > Hesabatlar > Kimə borcluyuq ([təchizatçıya ödəniş](supplier-payments.md)); ƏDV ödəyicisi üçün deyil |
| ☐ | 12 fev | Xərc | Var | Pul vəsaitləri > Xərclər |
| ☐ | 12 fev | Hər kassada nə qədər pul var | Var | Pul vəsaitləri > Kassa |
| ☐ | 13 fev | Son satış | Var | Satış > Satış sənədləri |
| ☐ | 13 fev | Say | Var | Anbar > İnventarizasiya |
| ☐ | 14 fev | Seçilmiş qiymətlə qalıq | **Yoxdur** | qalıq hesabatı yalnız maya göstərir |
| ☐ | 14 fev | Digər hesabatlar (məhsul üzrə satış, dövriyyə-qalıq cədvəli, günün yekunu) | Var | Hesabatlar; Satış > Ödəniş qəbzləri, Günün yekunu |

Ssenaridə yoxdur, amma indi ekranı var: müştəri sifarişi üzrə pul, sifarişin siyahısında Ödəniş / Göndəriş / Satış ([satış sənədləri](sales-documents.md)); köhnə qiymətlə satışlar; başlanğıc pul; sifariş malının mağazaya göndərilməsi. Kassalar və bank arasında pul köçürməsi və **Sahibkarın pulu** **Pul vəsaitləri > Kassa** ekranındadır ([kassa](tills.md#pulu-köçürmək)).

## Hələ ekranı olmayan addımlar

Bu addımın hələ ekranı yoxdur, ona görə sınaqda onu keçin:

- **14 fevral, hesabatlar:** **Seçilmiş qiymətlə qalıq**.

Ekranı olmayan funksiyaların siyahısı: [Hələ ekranda olmayanlar](not-yet-on-screen.md).

## Bilmək vacibdir

- Şəkillər Administrator ekranlarıdır.
