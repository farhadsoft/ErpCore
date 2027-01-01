# Kassirin bir günü

Yalnız öz mağazasında işləyən, **Kassir** (və ya **Satıcı-menecer**) rolu olan kassir üçün. Ətraflı: [piştaxta satışı](counter-sale.md), [xərclər](expenses.md).

Proqramın ünvanı: ....................................... Administratorun telefonu: .......................................

## 1. Proqramı açmaq

Ünvanı brauzerdə açın, **E-poçt və ya istifadəçi adı** və **Şifrə** yazıb **Daxil ol** basın. E-poçtunuz yoxdursa, administratorun verdiyi vərəqdəki istifadəçi adını və ilk şifrəni yazın, sonra öz şifrənizi seçin ([ətraflı](invitations.md#e-poçtu-olmayan-işçilər)). Şifrəni dalbadal səhv yazmayın: 5 səhvdən sonra giriş 15 dəqiqə bağlanır.

Daxil olandan sonra **Kassir** üçün **Əsas** ekranı açılır: **Sat**, **Ödəniş al** və **Günün yekunu** düymələri ([ətraflı](navigation.md#kassirin-əsas-ekranı)). **Satıcı-menecer** rolunda bu ekran yoxdur, **Satış sənədləri** açılır: satış üçün **Yarat** basın, axşam **Satış > Günün yekunu** açın.

## 2. Pulla satış

Sətrin altında dərhal görünən qalıq xəbərdarlığı, **Yeni satış** və telefonda bir toxunuş 0.1.16-dan sonrakı versiyadandır. 0.1.16-da çatmayan mal **Təsdiqlə** basandan sonra pəncərədə yazılır və **Yeni satış** yoxdur.

1. **Əsas** ekranında **Sat** basın (və ya **Satış > Satış sənədləri**, sonra **Yarat**).
2. **Anbar** xanasında öz mağazanızı seçin. **Müştəri** xanasına mağazanın **pərakəndə alıcısı** özü yazılır. Yazılmırsa, administratora deyin.
3. **Mallar** bölməsində malı və sayını yazın. Mal çatmırsa, bunu sətrin altında dərhal görürsünüz, məsələn: **Anbarda 8 Ədəd qalıb, tələb olunan: 20 Ədəd.** **Miqdarı … et** qalan sayı yazır, **Sətri sil** sətri çıxarır. Mal mağazadadırsa, amma qalıqda yoxdursa, anbardardan və ya administratordan onu mədaxil etməyi xahiş edin.
4. **Təsdiqlə** basın. **Ödəniş qəbzi** pəncərəsi açılır. Çatmayan sətir qalıbsa, pəncərə açılmır: kursor həmin sətrə keçir.
5. **Üsul** seçin: **Nağd**, **Kart** və ya **Bank**. **Məbləğ** hazır yazılıb, onu dəyişməyin.
6. **Nağd** alanda **Alınan pul** xanasına alıcının verdiyi pulu yaza bilərsiniz: altında **Qaytarılacaq** (pul azdırsa, **Çatışmır**) göstərilir. Bu xana boş qala bilər və ora yazılan saxlanılmır.
7. **Təsdiqlə və ödənişi qeyd et** basın. Xurdanı alıcıya özünüz qaytarın. ErpCore fiskal çek vermir.
8. **Ödəniş qeydə alındı.** sətri çıxır. Qəbz lazımdırsa, **Qəbzi çap et** basın. Növbəti alıcı üçün **Yeni satış** basın: boş yeni satış açılır.

**Telefonda:** seçim pəncərəsində sətrə bir toxunuş onu seçir.

## 3. Borcla satış

1. Yeni qaimədə **Müştəri** xanasında alıcının adını seçin. Pərakəndə alıcıya borc verilmir. Ad siyahıda yoxdursa, əvvəlcə **Satış > Müştərilər** bəndində yaradın ([ətraflı](partners.md)). **Kassir** kredit limiti və qrup yazmır və saxlanmış müştəri kartını dəyişə bilmir.
2. Malı yazın və **Təsdiqlə** basın. **Borca satış təsdiqlənsin?** soruşulur. Sualda alıcının cəmi nə qədər borclu olacağı və bunun nə qədərinin əvvəlki borc olduğu yazılır. **Borca təsdiqlə** basın: qaimə borcda qalır. Alıcı pulu elə indi verirsə, **Təsdiqlə və ödəniş qəbul et** basın.
3. Alıcı əvvəlki borcunu vermək istəyirsə, **Əsas** ekranında **Ödəniş al** basıb onu seçin (və ya onun kartında **Ödəniş al** basın) ([ətraflı](old-debts.md#müştərinin-bütün-borcunu-bir-məbləğlə-almaq)).
4. Alıcı pulu gətirəndə: həmin qaiməni açın, **Əsasında yarat > Ödəniş qəbzi** seçin, üsulu və məbləği yoxlayın, **Yadda saxla** basın. Nağd pul üçün bu pəncərədə də **Alınan pul** xanası var.

## 4. Malın qaytarılması

1. Alıcının qaiməsini siyahıdan tapıb açın.
2. **Əsasında yarat > Qaytarma (kredit qaiməsi)** seçin. **Qaytarılan miqdar** xanasına sayı yazın, **Yadda saxla**, sonra **Təsdiqlə** basın.
3. Qaiməyə qayıdın. **Alıcıya qaytarılmalı** yazılırsa: **Pulu qaytar** basın, **Üsul** seçin (alıcı necə ödəyibsə), **Məbləğ** xanasını yoxlayın (məbləğ artıq yazılıb), yenə **Pulu qaytar** basın.\
   **Bu yazı yoxdursa, pul verməyin:** qaytarma alıcının borcunu azaldır.

## 5. Kassadan xərc

Xərc yazmaq üçün **Kassir** rolunun yanında **Mağaza xərci** rolu da lazımdır (və ya **Satıcı-menecer**); 0.1.14 versiyasından əvvəl yaradılmış şirkətdə **Kassir** rolu kifayətdir. Bəndi görmürsünüzsə, administratora deyin. Kassada proqrama görə olandan artıq məbləğ yazmaq olmaz: xərcdə də, alıcıya pul qaytaranda da.

1. **Pul vəsaitləri > Xərclər** açın, **+ Xərc yaz** basın.
2. Pulun nəyə xərcləndiyini seçin, məbləği yazın, **Yadda saxla** basın.

Sahibkara, banka və ya təchizatçıya verilən pulu siz yazmırsınız: administratora deyin. Səhvi də ona deyin.

## 6. Axşam: kassanı yoxlamaq

1. Nağd pulu sayın.
2. **Əsas** ekranında **Günün yekunu** basın (və ya menyuda **Satış > Günün yekunu**). Bu gün göstərilir. Yuxarıda **Kassa:** və mağazanızın adı yazılır. Bir neçə mağazanız varsa, **Kassa** siyahısından seçin.
3. **Kassanı say** basın, saydığınız məbləği yazın və **Müqayisə et** basın: proqram fərqi göstərir və sayımı saxlayır ([kassanı saymaq](tills.md#kassanı-saymaq)). Fərq varsa, səbəbini yazın. **Kassada olmalıdır (nağd)** hissəsində **İndi** rəqəmi həmin kassada olmalı olan puldur. Orada **Günün əvvəli** və kassanın bugünkü hərəkətləri (satışdan və borcdan gələn, xərclər və s.) ayrıca yazılır. Ofisin bu kassadan yazdığı xərc (məsələn, əməkhaqqı) da daxildir. Kart və bank pulu daxil deyil.
4. **Bu gün satılıb, ödənilməyib** siyahısına baxın. Alıcı pulu indi verirsə, sətirdə **Ödəniş qəbul et** basın.
5. Düz gəlmirsə, heç nəyi ikinci dəfə yazmayın, administratora deyin. Kassadan başqa yerə verilən və ya kassaya əlavə qoyulan pul yazılmayıbsa, fərq onun qədər olur. Kassanın başlanğıc pulu yazılmayıbsa, yalnız qeydə alınmış pul sayılır.
6. Kassanı kağızla təhvil verirsinizsə, **Çap** basın. Vərəqdə **Sayıldı** yerinə saydığınız pulu, **Fərq** yerinə fərqi əl ilə yazın. Siz **Təhvil verdi**, pulu alan isə **Qəbul etdi** yerində imza atır ([vərəqdə nə var](sales-documents.md#günün-yekunu)).
7. Yuxarıda sağda öz adınızı basıb **Çıxış** seçin.

### Ekranda necə yoxlamalı

1. Bir mağaza ilə məhdudlaşdırılmış **Kassir** kimi daxil olun və **Günün yekunu** tabını açın. Yalnız öz mağazanız görünür.
2. O mağazada nağd satış edin. **İndi** rəqəmi satışın məbləği qədər artır.
3. Adlı müştəriyə yeni qaimə yazın, **Təsdiqlə**, sonra **Borca təsdiqlə** basın. O, **Bu gün satılıb, ödənilməyib** siyahısında görünür.
4. **Ödəniş qəbul et** basıb ödənişi qeyd edin. Sətir siyahıdan çıxır.
5. **Çap** basın. A4 vərəqdə mağazanız, **Kassada olmalıdır (nağd)**, **Sayıldı** və **Fərq** üçün boş yer və iki imza yeri olur.

## 7. İnternet və ya proqram yoxdursa

- **Satışı kağıza yazın:** saat, mal, say, qiymət, nağd yoxsa kart; borcdursa, alıcının adı.
- Açıq səhifəni yeniləməyin və bağlamayın: yadda saxlanmamış yazı itir.
- **Serverdən cavab gəlmədiyi yazılıbsa,** əvvəlcə siyahıya baxın: **Satış sənədləri**, **Qaytarmalar**, **Ödəniş qəbzləri** və ya **Xərclər**. Yazılış oradadırsa, təzədən yazmayın.
- Siyahıda **Qaralama** kimi qalıbsa, hələ qeydə alınmayıb: onu açıb **Təsdiqlə** basın, yenisini yaratmayın.
- Proqram işə düşən kimi kağızdakıları **elə həmin gün** yazın. Gün keçibsə, kağızı administratora verin: siz yalnız bu günün tarixi ilə yaza bilirsiniz.
