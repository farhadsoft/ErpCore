# Köhnə borclar: müştərilərin başlamazdan əvvəl nə borcu var idi

> Brauzerdə yoxlanmayıb. Azərbaycanca mətni ana dilli oxucu oxumayıb.

## Məqsəd

Şirkətiniz pulunu ErpCore-da saxlamağa başladığı gün müştərilərin nə qədər borcu olduğunu bir dəfə yazın. Hər borc başlanğıc tarixi ilə yazılır. Satış rəqəmləri dəyişmir.

Yalnız ErpCore-dan əvvəlki sənədlər üzrə borcları yazın. ErpCore-da qaimə kimi yazılmış borcu təkrar yazmayın. Ekran da eyni sözü deyir.

## Kim istifadə edə bilər

- Şirkət Azərbaycanda və ya Ukraynada olmalıdır. Başqa ölkədə bölmə göstərilmir.
- Şirkət ƏDV ödəyicisi olmamalıdır. ƏDV ödəyicisi sətirlər əvəzinə bir cümlə oxuyur: "Köhnə borclar hələlik yalnız ƏDV ödəyicisi olmayan şirkətlər üçün daxil edilir." Server həm başlanğıc tarixini, həm də bu günü yoxlayır.
- Şirkətin başlanğıc tarixi olmalıdır ([Kassa](tills.md#başlanğıc-pulu-yazmaq)).
- Borcu Administrator yazır və ləğv edir (`payments.opening` icazəsi). Ekran pulu ödəmək icazəsini, siyahı isə ödənişləri oxumaq icazəsini tələb edir: Administrator və pulu ödəmək icazəsindən sonra yaradılmış şirkətdə Mühasib. Satış və Satıcı-menecer ekranı aça bilmir.
- Bəzi mağazalarla məhdudlaşdırılmış istifadəçi bölməni görmür.

## Köhnə borcları yazmaq

1. **Pul vəsaitləri > Başlanğıc pul və borclar** açın. Bu, əvvəllər **Başlanğıc pul** adlanan ekrandır.
2. Pul rəqəmlərinin altında **Müştərilərin bizə borcu** bölməsini tapın. Hələ heç nə yazılmayıbsa, bir boş sətir açıqdır. Yazılıbsa, **+ Borc əlavə et** basın.
3. Sətri doldurun:
   - **Müştəri**: aktiv müştərini seçin.
   - **Köhnə sənədin nömrəsi**: ən çoxu 64 işarə. Eyni müştəri üçün eyni nömrə iki dəfə yazılmır.
   - **Sənədin tarixi**: başlanğıc tarixindən əvvəl, 2000-01-01-dən gec.
   - **Ödəniş müddəti**: məcburi deyil, sənədin tarixindən əvvəl ola bilməz.
   - **Ödənilməyən məbləğ**: sıfırdan çox, ən çoxu iki onluq.
4. Sətir əlavə etmək üçün **+ Borc əlavə et** basın və ya son məbləğdə Enter basın. **×** sətri silir. Bir dəfəyə ən çoxu 100 sətir yazmaq olar.
5. **Yadda saxla** basın. Düymədə cəm görünür, məsələn **Yadda saxla: 1 250,00**. Ctrl+Enter eyni işi görür.

**Gözlənilən nəticə:** ya bütün sətirlər yazılır, ya heç biri. "Heç nə yazılmadı. Aşağıdakı sətirləri düzəldin." yazılan qutuda hər səhv sahə sətri, müştərisi və köhnə nömrəsi ilə göstərilir. Sahəyə keçmək üçün həmin yazını basın. Düzəldin və yenidən **Yadda saxla** basın. Yazıldıqdan sonra siyahı borcları göstərir, sətirlər yenə boşdur.

Cavab itərsə, təkrar eyni açarla gedir və borclar iki dəfə yazılmır; siyahı yenidən oxunur.

## Borcları fayldan yükləmək

Borc çox olanda onları Excel (xlsx) və ya CSV faylından yükləyin: ən çoxu 2 000 sətir, 2 MB. `payments.opening` icazəsi lazımdır; bəzi mağazalarla məhdud üzv yükləyə bilmir.

1. **Pul vəsaitləri > Başlanğıc pul və borclar** açın. **Müştərilərin bizə borcu** bölməsində **Müştəri borclarını fayldan yüklə** basın.
2. **Şablonu endir** basın və doldurun, ya da köhnə proqramdan çıxardığınız öz faylınızı götürün (proqram sütun adını tanımasa, hansının nə olduğunu soruşur, 3-cü addıma baxın). Bir sətir bir borcdur: **Müştəri** və ya **VÖEN**, **Məbləğ**. Köhnə sənədin **Nömrə** və **Tarix** xanaları yazılıbsa, hər sənəd ayrıca yazılır; **Ödəniş müddəti** məcburi deyil. Məbləği 1250 və ya 1250,40 kimi yazın. Hər iki işarə olanda, sonuncudan sonra düz iki rəqəm varsa, məbləğ də oxunur: 1.250,00. 1.250 kimi tək nöqtə və ya vergüldən sonra üç rəqəm qəbul edilmir. Nömrə və tarix ikisi də boşdursa, sətir müştərinin bütün borcudur: "Köhnə borc" nömrəsi və başlanğıc tarixindən bir gün əvvəlki tarix alır. Ekran bunu yazmazdan əvvəl deyir.
3. **Fayl seç** basın. Fayl dərhal yoxlanır, heç nə yazılmır. Cədvəldə hər sətir və onun bütün səhvləri görünür. Məbləği boş və ya 0 olan sətir ötürülür, yükləmədən əvvəlki sual onu buraxılan sətirlər arasında sayır. Sıfırdan az məbləğ müştərinin borcu deyil: sətri çıxarın. Bu pulu ona qaytaracaqsınızsa, eyni səhifənin **Təchizatçılara borcumuz** bölməsində əl ilə daxil edin (tərəfin kartında təchizatçı rolu olmalıdır). Müştəri hələ göndərilməmiş mal üçün qabaqcadan ödəyibsə, ora yox, **Müştərilərin avansları** bölməsinə yazın ([necə](#müştərilərin-başlamazdan-əvvəl-ödədiyi-avanslar)).
   - Proqram sütun adını tanımasa, [hansı sütun nədir](products.md#hansı-sütun-nədir) deyə soruşur; fayl adının yanındakı **Sütunları dəyiş** eyni cədvəli açır. Ad və ya VÖEN sütunu və məbləğ sütunu lazımdır, qalanları **Yüklənmir** edilə bilər. Yalnız VÖEN sütunu seçilibsə, ekran ad üçün sütun seçilmədiyini yazır; belə halda VÖEN-i olmayan sətir yüklənməyən sütunların adını göstərir. Tarixi olub nömrəsi olmayan sətir də belə edir. Sonra **Yoxla (sətir sayı: n)** basın. Seçdikləriniz növbəti müştəri borcları faylı üçün yadda qalır.
   - "Saldo" sütununda həm müştərinin sizə borcu, həm də sizin ona borcunuz ola bilər, ona görə proqram onu özü məbləğ saymır: məbləğdirsə, **Məbləğ** seçin. Debet və kredit sütunları bir-birindən çıxılmır.
   - Sütun adlarından yuxarıdakı başlıq və yekun sətri yüklənmir. Yoxlama hansı sətirlərin buraxıldığını yazır, yükləmədən əvvəlki sual da onu təkrar edir.
4. Səhv varsa, faylı düzəldin və yenidən seçin. **Yüklə** yalnız səhvsiz fayl üçün işləyir. Fayldakı müştərilər proqramda yoxdursa, bir sətir onların sayını yazır; yanındakı **Müştəriləri fayldan yüklə** (`parties.write` icazəsi) onları əlavə edir və borc faylı yenidən yoxlanır. Həmin fayl özü oxunur, onu yenidən seçmək lazım deyil. VÖEN-i eyni olan, VÖEN yoxdursa, adı və telefonu eyni olan sətirlərdən bir kart yaradılır və yalnız çatışmayan müştərilər əlavə olunur. Bir VÖEN üçün iki fərqli ad səhv sayılır.
   - Sətirdəki VÖEN heç kimdə yoxdursa, amma ad kimdəsə varsa, sətir bu adın kimə aid olduğunu və müştəriləri görmək icazəniz (`parties.read`) varsa, kartdakı VÖEN-i yazır. Faylda VÖEN-i düzəldin.
5. **Yüklə** basın və təsdiqləyin.

**Gözlənilən nəticə:** ya bütün borclar yazılır, ya heç biri. Ekran yazılan borcların sayını və cəmini göstərir: cəmi köhnə proqramdakı cəmlə tutuşdurun. Böyük faylın yüklənməsi bir qədər çəkə bilər; ekran beş dəqiqəyədək gözləyir. Cavab itərsə, faylı dəyişmədən **Yüklə** basın: borclar iki dəfə yazılmır.

Təchizatçılara borc da eyni qayda ilə yüklənir: [Təchizatçılara ilkin borclar](supplier-payments.md#təchizatçılara-ilkin-borclar).

## Siyahı

Hər yazılmış borcda müştəri, köhnə sənədin nömrəsi, sənədin tarixi, ödəniş müddəti, **Borc**, **Ödənilib** və **Qalıq** görünür. Qalığın cəmi yuxarıdadır.

- Ödəniş müddətinin yanında **Gecikmiş** yazılır: müddət şirkətin bu günündən əvvəldirsə və qalıq varsa. Ödəniş müddəti olmayan borc paneldə və debitor borcları hesabatında olduğu kimi sənədin tarixindən sayılır. Bu yalnız işarədir: borca heç nə əlavə olunmur.
- Hələ jurnalda olmayan borcda "Hələ jurnalda deyil" və ya "Jurnala yazılmayıb" yazılır və düymə yoxdur. Gözləyin və ya mühasibdən hesabı düzəltməyi və **Hesabatlar > Jurnala yazılmayan əməliyyatlar** bölməsində yenidən göndərməyi xahiş edin.
- Ən köhnə sənəd birincidir. Tam ödənilmiş borc sonuncudur.

## Müştərinin bütün borcunu bir məbləğlə almaq

Kassir üçün: müştərinin kartında bir rəqəm və bir düymə.

1. **Satış > Müştərilər** açın və müştərini seçin. **Müştərinin borcu** yanında qalan borcun hamısı yazılır: bütün mağazaların qaimələri və ErpCore-dan əvvəlki köhnə borc. Borc yoxdursa "Borcu yoxdur." yazılır. Ödənişləri oxumaq hüququ (`payments.read`) lazımdır.
   Telefonda borcu olan müştərinin kartı borcdan başlayır: məbləğin altında burada alınan sənədlər (nömrə, tarix, qalıq), ekranın aşağısında **Ödəniş al** və **Bağla**. Kartın sahələri **Müştəri məlumatı**, ünvanlar və digər siyahılar isə **Ünvanlar və digər siyahılar** altında açılır. Nömrə yazılıbsa, adın yanında **Zəng et** var. Telefon bu cihazda sonuncu seçilən kassanı **Kassa** xanasına özü yazır və bunu altında bildirir.
2. **Ödəniş al** basın (`payments.write` hüququ lazımdır). Pəncərədə **Tarix** bu gündür və dəyişmir, **Məbləğ** burada alına bilən hər şeylə doldurulub. **Üsul** seçin; bir neçə kassanız varsa, **Kassa** da seçin. Nağd puldur, müştərinin verdiyi pulu **Alınan pul** xanasına yazın: qaytarılacaq pul görünür.
3. Cədvəl pulun hansı sənədlərə gedəcəyini göstərir: ən köhnə sənəd əvvəl ödənilir. Altda ödənişdən sonra qalacaq borc yazılır.
4. **Ödəniş al** basın.

**Gözlənilən nəticə:** "Ödəniş qeydə alındı." və kartdakı məbləğ azalır. **Qəbzi çap et** var: neçə sənəd ödənilsə də, bir qəbz çıxır. Onda bütün məbləğ, altında ödənilən sənədlər (nömrə və məbləğ) və müştərinin qalan borcu yazılır. Sonradan eyni qəbzi **Satış > Ödəniş qəbzləri** siyahısında həmin ödənişin istənilən sətrindən çap etmək olar. Mühasibatda hər sənəd üzrə ayrıca ödəniş yazılır və ayrıca geri götürülür; geri götürülən ödəniş sonrakı çapda qəbzdə olmur.

Məhdudiyyətlər:

- Borcun bir hissəsi burada alınmırsa (başqa mağazanın qaiməsi və ya heç bir mağazaya aid olmayan qaimə), bəzi mağazalarla məhdud üzv o hissənin yalnız cəmini görür (**Burada alınmır (öz mağazasında və ya ofisdə)**) və onu ala bilmir. Sənəd nömrəsi və mağaza adı göstərilmir.
- Burada alına biləndən çox məbləğ qəbul edilmir: pəncərə ən çoxu nə qədər yazmaq olduğunu deyir.
- Bəzi mağazalarla məhdud üzv yalnız nağd və kartla alır. Bank köçürməsini ofis yazır.
- Artıq ödənilmiş qaimə cəmdən çıxılmır, qaimədə istifadə olunmamış sifariş pulu da sayılmır.
- Mağazanın pərakəndə alıcısı üçün bu düymə yoxdur: onun qaimələri bir-bir tam ödənilir.

## Borc üzrə ödəniş al

Ödənişi iki yerdə almaq olar. Pəncərə eynidir.

1. Ya **Pul vəsaitləri > Başlanğıc pul və borclar** açın, ya da müştərinin kartını açın (**Satış > Müştərilər**, müştərini seçin) və **Köhnə borclar** blokuna baxın.
2. Borcun yanında **Ödəniş al** basın. Düymə yalnız kitablara düşmüş və qalığı olan borc üçün görünür. Ödəniş yazmaq hüququ (`payments.write`) lazımdır. Müştəri kartında ödənişləri oxumaq hüququ da lazımdır, bir neçə mağaza ilə məhdud üzv bloku görmür.
3. **Ödəniş qəbzi** pəncərəsində müştərini, köhnə sənədi, **Borc**, **Ödənilib** və qalığı yoxlayın. **Tarix** (başlanğıc tarixindən əvvəl olmaz), **Üsul** (**Nağd**, **Kart** və ya **Bank**) və **Məbləğ** seçin. Məbləğ qalıqla doldurulur. **Nağd** və ya **Kart** üçün, şirkətin bir neçə kassası varsa, **Kassa** da seçin; onsuz ödəniş qəbul edilmir.
4. **Yadda saxla** basın.

**Gözlənilən nəticə:** "Ödəniş qeydə alındı." Borc yeni **Ödənilib** və **Qalıq** göstərir. Tam ödənmiş borc üçün "Tam ödənilib" yazılır. Ödəniş qəbzləri siyahısında köhnə sənəd nömrəsi və müştəri ilə görünür, nağd ödəniş kassanı artırır.

"Ödəniş qeydə alındı." yanında **Qəbzi çap et** var ([ödəniş qəbzini çap etmək](sales-documents.md#ödəniş-qəbzini-çap-etmək)).

Məhdudiyyətlər:

- Qalıqdan çox məbləğ qəbul edilmir. Pəncərə ödənilməli qalığı və ən çoxu nə qədər qəbul etmək olduğunu yazır.
- Başlanğıc tarixindən əvvəlki tarix qəbul edilmir.
- Ödənişi geri götürmək üçün **Satış > Ödəniş qəbzləri** açın, ödənişi seçin və alətlər panelində **Ödənişi ləğv et** basın (`payments.reverse` hüququ: Administrator və Mühasib; Satış ödəniş ala bilir, geri götürə bilmir). Sonra borcun özünü də ləğv etmək olar.

## Səhv yazılmış borcun ləğvi

1. Borcun yanında **Ləğv et** basın.
2. Səbəbi yazın. O həmişəlik qalır: heç kimin adını yazmayın.
3. Təsdiqləyin.

**Gözlənilən nəticə:** "Ləğv edildi. Borcu yenidən yaza bilərsiniz.". Yazılış silinmir: əks məbləğli ikinci yazılış əlavə olunur.

Məhdudiyyətlər:

- Ödənişi olan borcu ləğv etmək olmur: əvvəlcə ödənişləri ləğv edin (yuxarıya baxın).
- Başlanğıc tarixi bağlı dövrdədirsə, heç nə yazılmır və ləğv olmur. Mesaj əvvəlcə bağlanma tarixini geri çəkməyi deyir.
- Köhnə borc durarkən başlanğıc tarixi dəyişmir.

## Müştərilərin başlamazdan əvvəl ödədiyi avanslar

Avans müştərinin köhnə proqramda ödədiyi, malını isə hələ almadığı puldur. **Mühasib hesabları təsdiqləyənə qədər həqiqi avansları daxil etməyin.**

Onları yuxarıdakı şirkətlər və şəxslər yaza bilər. Hesablar planında müştərilərin avansları üçün hesab da olmalıdır: Ukrayna şirkəti onu əvvəlcə mühasiblə birlikdə təyin edir.

1. **Pul vəsaitləri > Başlanğıc pul və borclar** açın və **Müştərilərin avansları** bölməsini tapın.
2. **+ Avans əlavə et** basın. Müştərini seçin və məbləği yazın. **Köhnə sənədin nömrəsi** və **Sənədin tarixi** boş qala bilər. Bir müştərinin nömrəsiz bir avansı ola bilər.
3. **Yadda saxla** basın: ya bütün sətirlər yazılır, ya heç biri; səhv sətirlərin hamısı göstərilir.

**Gözlənilən nəticə:** avans siyahıdadır. Kassa və bank dəyişmir: bu pul artıq başlanğıc pulun içindədir. **Satış > Ödəniş qəbzləri** səhifəsində **Sifarişlər üzrə alınmış pul** tabı onu sifarişlərdən sonra göstərir.

Düzəltmək üçün avansın yanında **Ləğv et** basın, səbəbi yazın və təsdiqləyin. Sonra onu yenidən yazın. Başlanğıc tarixi bağlı dövrdədirsə, ləğv olmur; avans durarkən başlanğıc tarixi dəyişmir. Qaimə ödənilmiş və ya bir hissəsi qaytarılmış avans da ləğv olunmur: əvvəlcə onu ləğv edin. Mesaj həmin qaimələri və günləri göstərir.

### Qaiməni avansdan ödəmək

Ödənişi ləğv etmək hüququ lazımdır (`payments.reverse`: Administrator və Mühasib). Yalnız bəzi anbarlarda işləyən istifadəçi bunu edə bilmir.

1. Həmin müştərinin təsdiqlənmiş qaiməsini açın. Qaimə üzrə borc varsa və avansdan pul qalıbsa, qaimədə **Bu müştərinin köhnə proqramdan avansı var. Qalıb:** və məbləğ yazılır.
2. **Köhnə avansdan ödə** basın. Avans birdən çoxdursa, birini seçin. Məbləğ özü yazılır: avansın qalığı, qaimənin borcu ondan azdırsa, həmin borc. Daha az məbləğ yaza bilərsiniz.
3. Yadda saxlayın.

**Gözlənilən nəticə:** qaimənin borcu həmin məbləğ qədər azalır, qaimədə **köhnə avansdan ödənilib** sətri nömrə, məbləğ və tarixlə görünür. Kassa, bank və günün yekunu dəyişmir. Tarix bu gündür; qaimənin və ya avansın son istifadəsinin tarixi daha sonradırsa, həmin tarixdir.

Bunu geri almaq üçün həmin sətrin yanında **Geri götür** basın və səbəbi yazın. Qaimə üzrə borc yenidən yaranır, pul avansa qayıdır; onu yenidən, həmin qaimədə də istifadə etmək olar. Bu qaimə üzrə müştəriyə pul qaytarılıbsa, əvvəlcə onu ləğv edin.

**Qalıq harada görünür:** **Müştərilərin avansları** bölməsində **Qalıb** və **İstifadə olunub** sütunlarında; müştərinin borcunda **Köhnə proqramdakı avansdan qalıb** sətrində; **Sifarişlər üzrə alınmış pul** tabında; [debitor borcları hesabatında](reports.md) cədvəlin altında. Bu pul borcdan özü çıxılmır. Yalnız bəzi anbarlarda işləyən istifadəçi onu görmür.

### Avansın pulunu qaytarmaq

Müştəri mal yox, pulunu istəyəndə. Pul qaytarmaq hüququ (`payments.refund`) və bu səhifəyə giriş lazımdır. Yalnız bəzi anbarlarda işləyən istifadəçi bunu edə bilmir.

1. **Pul vəsaitləri > Başlanğıc pul və borclar** səhifəsində **Müştərilərin avansları** bölməsini açın. Avansın yanında **Pulu qaytar** basın. Düymə avansda pul qaldıqca görünür.
2. Üsulu, kassa birdən çoxdursa, kassanı da seçin. Köhnə proqramda pulun necə ödənildiyi bilinmir, ona görə nağd qaytarmaq üçün ödənişi ləğv etmək hüququ da lazımdır (`payments.reverse`: Administrator və Mühasib). Bu hüquq yoxdursa, pulu kart və ya bank ilə qaytarın.
3. Məbləği (ən çoxu qalıq qədər) və səbəbi yazın. Səbəbdə şəxsi məlumat yazmayın.
4. **Pulu qaytar** basın.

**Gözlənilən nəticə:** **Qalıb** həmin məbləğ qədər azalır, avansda **Qaytarılıb** sətri tarix, üsul və məbləğlə görünür. Pul kassadan və ya bankdan çıxır və günün yekununa düşür. **Satış > Ödəniş qəbzləri** onu **Köhnə avans** və nömrəsi ilə göstərir. Tarix bu gündür; avansın son istifadəsi və ya qaytarılması daha sonrakı gündədirsə, həmin gündür.

Səhvən yazılıbsa, həmin sətrin yanında **Ləğv et** basın və səbəbi yazın (`payments.reverse`). Pul yenidən avansda olur. Pul həqiqətən müştəriyə verilibsə, onu ləğv etməyin.

## Kitablarda nə olur

Hər borc başlanğıc tarixi ilə yazılır: debitor borcları açılış qalıqlarına qarşı, `000` hesabı. Bu hesab mühasibin təsdiqini gözləyir: təsdiqdən əvvəl həqiqi şirkət məlumatı daxil etməyin ([Başlanğıc pulun mühasibat uçotu](posting-reference.md#başlanğıc-pul)). Debitor borcları hesabatı, panel və ay sonu yoxlaması bunu sayır. Hesabat müştəriləri göstərir, ayrı-ayrı borcları yox.

## Mənbələr

`src/Web/erpcore-web/src/tills/OpeningDebts.tsx` və `OpeningMoney.tsx`; `CustomerDebts.tsx`; `PaymentDialog.tsx`; `OpeningDebtEndpoints.cs`; `OpeningDebtService.cs`; `OpeningAdvances.tsx`; `OpeningAdvanceEndpoints.cs`; `OpeningAdvanceService.cs`; `OldAdvanceMoney.tsx`; `OldAdvanceDialog.tsx`; `OpeningAdvanceUses.cs`; `AdvanceGiveBack.tsx`; `OpeningAdvanceGiveBacks.cs`.
