# Tərəfdaşlar: müştərilər və təchizatçılar

## Məqsəd

Müştəri və təchizatçı qeydlərini yaratmaq, redaktə etmək və siyahıya baxmaq. Şəkillər AZ demo şirkəti "Nümunə Ticarət MMC" (AZN, VÖEN 1234567891) üzərində, `admin@demo.example.com` (Administrator) sessiyası ilə çəkilib; bütün tərəfdaş məlumatları uydurmadır və demo məlumatlardan gəlir.

**Dil qeydi:** forma, sahə adları, siyahının üstündəki düymələr və saxlamadan imtina mesajlarının çoxu **EN / AZ** seçiminə uyğun dəyişir. Bu səhifə Azərbaycan dilindəki ekranı təsvir edir. Tərcüməsi olmayan server mesajları ingiliscədir.

## İlkin şərtlər

- İcazələr: oxumaq üçün `parties.read`, yaratmaq/redaktə üçün `parties.write`. Administrator, Mühasib, Satış və Satıcı-menecer rollarında hər ikisi var; Anbar rolunda yalnız oxumaq var.
- **Kassir** yalnız yeni müştəri yarada bilər (`parties.add_customer`). Yeni kartda **Kredit limiti** və **Qrup** yoxdur, saxlanılmış kartı isə Kassir dəyişə bilməz; ünvan, əlaqə şəxsi və təchizatçı da əlavə edə bilməz. VÖEN artıq başqa qeyddədirsə, mesaj həmin qeydin adını və nə etməli olduğunu yazır.
- Şirkət seçilmiş olmalıdır (yuxarı paneldəki şirkət menyusu).
- AZ tərəfdaşı üçün VÖEN **10 rəqəmdir**; PL üçün NIP (10 rəqəm, yoxlama rəqəmi ilə), UA üçün EDRPOU/РНОКПП, DE üçün USt-IdNr. yoxlanılır.

## Addımlar

1. **Satış > Müştərilər** bəndini açın. Müştəri kataloqu düymələr sırası və "n qeyd" sayı ilə açılır; boş şirkətdə "Hələ qeyd yoxdur." yazılır.

   ![](../img/partners/01-customer-list.png)

2. **"Yarat" düyməsini basın.** Forma açılır, başlıq "Yeni Müştəri"-dir. Sahələr: **Ad**, **Növ** (Fiziki şəxs / Hüquqi şəxs), **VÖEN**, **Ölkə** (Azərbaycan, Polşa, Ukrayna, Almaniya), **E-poçt**, **Telefon**, **Kredit limiti** (məbləğ + valyuta). Kartda sahələr sütunlarla göstərilir, şirkətinizin əlavə etdiyi sahələr isə "Əlavə sahələr" altındadır. Nümunə: `Nərgiz Bağ MMC`, Hüquqi şəxs, VÖEN `4567891234`, Azərbaycan (e-poçt, telefon və kredit limiti məcburi deyil):

   ![](../img/partners/02-customer-new.png)

3. **Səhv VÖEN yoxlaması.** VÖEN sahəsinə 11 rəqəm yazıb "Yadda saxla" bassanız, sahənin yanında xəta görünür: "VÖEN bu ölkə üçün yararsızdır.":

   ![](../img/partners/03-voen-error.png)

4. **VÖEN-i düzəldin (10 rəqəm) və "Yadda saxla və bağla"** (Ctrl+Enter) basın. Qeyd siyahıya düşür:

   ![](../img/partners/04-customer-saved.png)

5. **Redaktə.** Seçmək üçün sətrə klikləyin; açmaq üçün iki dəfə basın və ya Enter. Kart açılır: başlıqda tərəfdaşın adı, yanında rolu və kataloq. Məsələn telefonu dəyişib kartda qalmaq üçün **Yadda saxla** (Ctrl+S), siyahıya qayıtmaq üçün **Yadda saxla və bağla** (Ctrl+Enter) basın. **Bağla** (Esc) yadda saxlamadan qayıdır və nəsə dəyişmisinizsə, əvvəlcə soruşur:

   ![](../img/partners/05-customer-edit.png)

6. **Təchizatçılar.** **Alış > Təchizatçılar** bəndini açın. Təchizatçıda kredit limiti sahəsi yoxdur. Müştəri kartındakı **Təchizatçı kimi əlavə et** düyməsi həmin tərəfdaşı təchizatçı da edir. Şəkildə demo təchizatçıları görünür:

   ![](../img/partners/06-supplier-list.png)

7. **Siyahının üstündəki düymələr.** **Yarat** (Ins) boş forma açır. **Kopyala** (F9) seçilmiş qeyddən doldurulmuş yeni forma açır (VÖEN-i ayrıca yazın). **Aç** (F2) seçilmiş qeydi açır. Tərəfdaşlarda başqa əməliyyat yoxdur. `parties.write` icazəsi olmadıqda siyahıda **Yarat** və **Kopyala**, kartda isə **Kopyala** yoxdur; Kassirdə müştərilər üçün onlar qalır.
8. **Tərəfdaşı arxivləmək.** Onu açın, **Aktiv** işarəsini götürün və "Yadda saxla" basın. Sətir siyahıda qalır və **Aktiv** sütunu boş olur; üstündən xətt çəkilmir və etiket almır. Bərpa etmək üçün **Aktiv**-i yenidən işarələyin. Yeni tərəfdaş həmişə aktiv yaranır. Həm müştəri, həm təchizatçı olan şirkətin bir ümumi işarəsi var.

Siyahıda hər səhifədə 25 qeyd göstərilir, səhifələmə "Əvvəlki" / "Növbəti" düymələri ilədir; başlıqlara klikləməklə sıralama dəyişir.

## Tərəfdaş kartı

Adın yanında rol (**Müştəri** və ya **Təchizatçı**) və kataloq ("Kataloq: Müştərilər" və ya "Kataloq: Təchizatçılar") yazılır. Yeni tərəfdaşda və nəsə yazdıqdan sonra **Dəyişikliklər yadda saxlanılmayıb** görünür. Kartın bir düymələr sırası var:

- **Yadda saxla və bağla** (Ctrl+Enter): saxlayır və siyahıya qayıdır.
- **Yadda saxla** (Ctrl+S): saxlayır və kartda qalır.
- **Təchizatçı kimi əlavə et** və ya **Müştəri kimi əlavə et**: iki roldan yalnız biri olan saxlanmış tərəfdaşda.
- **Kopyala** (F9, saxlanmış tərəfdaşda): bu qeyddən doldurulmuş yeni kart. VÖEN də köçürülür, saxlamazdan əvvəl onu dəyişin. Surət ayrı pəncərədə açılır və yadda saxlanmış qiymətləri götürür; köçürdüyünüz kart yazdıqlarınızla birlikdə açıq qalır.
- **Bağla** (Esc): siyahıya qayıdır; nəsə yazılıbsa, əvvəlcə soruşur.

## Ünvanlar və əlaqə şəxsləri

Yadda saxlanmış müştərini və ya təchizatçını açın: formanın altında **Ünvanlar** və **Əlaqə şəxsləri** cədvəlləri var. Yeni tərəfdaşda onlar qeyd yadda saxlanandan sonra görünür: kartda qalmaq üçün **Yadda saxla** basın və ya qeydi siyahıdan yenidən açın. O vaxta qədər kartda "Ünvan və əlaqə şəxsi əlavə etmək üçün əvvəlcə yadda saxlayın." yazılır. **Ünvanlar** cədvəlinin sütunları: **Növ**, **Ünvan**, **Şəhər** (poçt indeksi ilə), **Ölkə**, **Əsas**; **Əlaqə şəxsləri** cədvəlininki: **Ad**, **Vəzifə**, **E-poçt**, **Telefon**. Sətri seçmək üçün ona klikləyin və ya fokusu üzərinə gətirin. Hər sətir formanın **Yadda saxla** düyməsindən ayrı saxlanılır.

- **Ünvanlar** üzərində **Əlavə et** (Ins): **Növ** seçin (Hüquqi, Çatdırılma və ya Hesab-faktura), **Küçə və bina**, **Şəhər**, **Poçt indeksi** və **Ölkə kodu** (2 hərf, tərəfdaşın ölkəsindən doldurulur) yazın və yadda saxlayın. **Ünvanın ikinci sətri** məcburi deyil. **Bu növün əsas ünvanı** eyni növün əvvəlki əsas ünvanını əvəz edir.
- **Əlaqə şəxsləri** üzərində **Əlavə et** (Ins): **Ad** məcburidir; **Vəzifə**, **E-poçt** və **Telefon** məcburi deyil.
- Hər cədvəlin üzərindəki **Dəyiş** (F2 və ya Enter) və **Sil** (Del) seçdiyiniz sətrə aiddir. **Sil** əvvəlcə soruşur. Yazılmış dəyərləri olan pəncərə bağlananda da soruşulur. Onlar boz olanda cədvəlin altındakı sətir səbəbi yazır: "Əvvəlcə sətri seçin", boş cədvəldə isə "Əvvəlcə ünvan əlavə edin" / "Əvvəlcə əlaqə şəxsi əlavə edin".

Dəyişiklik üçün `parties.write` icazəsi lazımdır. İcazə olmadıqda (məsələn, Anbar rolu) kart və hər iki cədvəl yalnız oxunur: **Yadda saxla**, **Əlavə et**, **Dəyiş** və **Sil** yoxdur.

## Həm müştəri, həm təchizatçı

Bir şirkət bir tərəfdaş olaraq qalır. Yadda saxlanmış müştəridə kartın düymələr sırasındakı **Təchizatçı kimi əlavə et**, təchizatçıda isə **Müştəri kimi əlavə et** düyməsini basın. Rolu ekrandan silmək mümkün olmadığı üçün əvvəlcə təsdiq soruşulur. Bundan sonra tərəfdaş hər iki siyahıda eyni ünvanlar, əlaqə şəxsləri və qrupla görünür. Formada yadda saxlamadığınız dəyişikliklər itir, ona görə əvvəlcə yadda saxlayın. Tərəfdaşın hər iki rolu olanda düymə göstərilmir; düymə `parties.write` icazəsi tələb edir.

## Tərəfdaş qrupları

Siyahının yanındakı **Qruplar** panelində müştəri və təchizatçılar üçün bir ümumi qrup ağacı görünür (ən çox 5 səviyyə). Qrup yaratmaq və dəyişmək üçün `parties.write` icazəsi lazımdır; icazə olmasa, qrup düymələri göstərilmir. **Hamısı** bütün siyahını, qrupsuzları da göstərir; qrupu basanda onun və alt qruplarının tərəfdaşları görünür. Axtarış seçilmiş qrupun daxilində işləyir, **CSV** və **XLSX** də süzülmüş siyahını yükləyir. Bu fayllarda **Qrup** sütununda qrupun adı yazılır; qrupsuz tərəfdaşda bu xana boş qalır. Ağacda yuxarı və aşağı ox düymələri ilə hərəkət etmək olar.

Panelin yuxarısındakı düymələr işarə şəklindədir; adını görmək üçün üzərinə gətirin. **Hamısı** seçiləndə **Adını dəyiş**, **Köçür** və **Sil** boz olur: "Əvvəlcə qrup seçin".

- **+ Qrup** seçilmiş qrupun altında, **Hamısı** seçilibsə ən yuxarı səviyyədə qrup yaradır. Adı yazıb **Yadda saxla** basın.
- **Adını dəyiş** seçilmiş qrupun adını dəyişir.
- **Köçür** seçilmiş qrupu başqa qrupun altına və ya **Ən yuxarı səviyyə**-yə köçürür. Alt qrupları, müştəri və təchizatçıları da onunla birlikdə köçür.
- **Sil** boş qrupu silir. İçində alt qrup, müştəri və ya təchizatçı (aktiv olmayanlar da) olan qrup silinmir.

Tərəfdaşı qrupa daxil etmək üçün onu açın, **Qrup** seçin və **Yadda saxla** basın; **Qrupsuz** seçimi onu qrupdan çıxarır. Yeni tərəfdaş baxdığınız qrupda yaradılır. Həm müştəri, həm təchizatçı olan şirkətin bir qrupu var.

Satış sifarişində və ya qaimədə müştəri seçiləndə sahənin yanındakı düymə ilə açılan seçim pəncərəsində də eyni ağac görünür: qrupu basın, sonra onun daxilində axtarın.

## Siyahıda axtarış

Siyahının üstündəki **Axtarış** qutusuna yazın. Siyahı yazdıqca serverdə süzülür, ona görə bütün səhifələrdə axtarılır. **Axtarış sahəsi**-ndə **Bütün sahələr** və ya bir mətn sahəsi seçilir. `i`, `ı`, `I` və `İ` eyni hərf sayılır; `e` və `ə`, `s` və `ş`, `c` və `ç`, `o` və `ö`, `u` və `ü`, `g` və `ğ` də eyni sayılır: "sefeq" yazanda "Şəfəq" tapılır. Bir neçə söz istənilən sıra ilə yazıla bilər: hər biri eyni sahənin istənilən yerində tapılır, məsələn, "boya 10" yazanda "Boya ağ 10 l" tapılır. **CSV** və **XLSX** süzülmüş siyahını yükləyir. Uyğun qeyd yoxdursa, "Heç nə tapılmadı." yazılır.

## Siyahını yükləmək

Filtrin yanındakı **CSV** və **XLSX** müştəri və ya təchizatçı siyahısını cari sıralama ilə yükləyir. Siyahının oxuma icazəsi və `reporting.export` lazımdır (ilkin rollardan Administrator və Mühasib).

## Müştəriləri fayldan yükləmək

**Müştəri** siyahısının üstündəki **Fayldan yüklə** bir fayldan çoxlu müştəri yaradır. `parties.write` icazəsi lazımdır; o yoxdursa düymə görünmür. Təchizatçılar da eyni yolla yüklənir: [Təchizatçıları fayldan yükləmək](#təchizatçıları-fayldan-yükləmək).

1. **Satış > Müştərilər** açın və **Fayldan yüklə** basın.
2. **Nümunə (XLSX)** basın. Sütun adları və icazə verilən dəyərlər nümunənin içindədir; şirkətinizin əlavə etdiyi hər sahə üçün də sütun var.
3. Doldurun: hər sətirdə bir müştəri. Əvvəldəki sıfırlar itməsin deyə **VÖEN** sütununu mətn kimi formatlayın; ədəd xanası yalnız ölkənin bütün rəqəmləri yerində olanda oxunur (Azərbaycanda 10). VÖEN qısadırsa, sətir **Səhv** olur və neçə rəqəm olduğunu, neçə rəqəm lazım olduğunu yazır. `.xlsx` (birinci vərəq) və ya UTF-8 `.csv` faylı qəbul olunur, ən çox 2 MB və 2 000 sətir.
4. **Fayl seç** basın. Fayl dərhal yoxlanılır və **heç nə yazılmır**.
5. Nəticəni oxuyun. Saylar və cədvəl hər sətri **Səhv**, **Yeni** və ya **Artıq var** kimi göstərir; səhv sətirlər səbəbi ilə birlikdə əvvəldə durur.
6. Bir sətir belə **Səhv** olduqda heç nə yüklənmir: faylı düzəldin və **Başqa fayl seç** basın. Faylda yeni sətir yoxdursa da **Yüklə** sönük olur.
7. **Yüklə (n)** basın və **Bəli** cavabı verin. Yüklənərkən pəncərəni bağlamayın. Nəticədə hər sətir **Yaradıldı**, **Keçildi** və ya **Alınmadı** kimi göstərilir.

- Başqa proqramın faylında "Alıcı", "Müştərinin adı", "VOEN", "Tel.", "E-mail" kimi işlək sütun adları da oxunur. Ünvan və borc bu fayldan yüklənmir: belə sütun üçün [Hansı sütun nədir](products.md#hansı-sütun-nədir) cədvəlində **Yüklənmir** seçin. Borclar [başlanğıc pul və borclar](old-debts.md) səhifəsində yüklənir.
- Mövcud müştəri dəyişmir. O, ölkə və VÖEN üzrə, VÖEN yoxdursa ad və telefon üzrə tanınır.
- Boş ölkə şirkətin ölkəsi olur. Faylda başqası yazılmayıbsa, VÖEN-i olan sətir hüquqi şəxs, olmayan isə fiziki şəxs sayılır. Yoxlama hər yeni kartın növünü **Növ** sütununda göstərir.
- VÖEN-siz sətrin adı və telefonu bir təchizatçınınkı ilə eynidirsə, ona ayrıca müştəri kartı yaradılır; heç nə birləşdirilmir. Yoxlama həmin təchizatçının kartını göstərir. Bu, eyni tərəfdaşdırsa, həmin kartda müştəri rolunu əlavə edin və faylı yenidən yoxlayın. Telefon faylda `+994 50 ...`, kartda isə `050 ...` kimi yazılıbsa (və ya əksinə), yoxlama bunu da eyni telefon sayır; bir kart qalsın deyə faylda telefonu da kartdakı kimi yazın. Bu rolda olan kartın telefonu yalnız belə fərqlənirsə, yoxlama həmin kartı göstərir: faylda telefonu kartdakı kimi yazmaq kifayətdir.
- Şirkətinizin əlavə etdiyi pul sahəsində məbləği minlik ayırıcısı olmadan yazın: `1250` və ya `1250,40`. `1.250` və ya `1,250` kimi yazı həm minlik, həm də onluq hissə ola bilər, ona görə təxmin edilmir: sətir **Səhv** olur və nə yazmaq lazım olduğunu deyir. Eyni qayda məhsul faylında da keçərlidir. Kredit limiti fayldan yüklənmir.
- Təchizatçıya aid VÖEN həmin təchizatçını həm də müştəri edir. Yoxlama sətri **Rol əlavə olunacaq** kimi göstərir və kartın adını yazır; yalnız rol əlavə olunur, kartda başqa heç nə dəyişmir. Mağazanın pərakəndə alıcısı qəbul olunmur.
- Ekran yükləmənin yarıda kəsildiyini yazırsa və ya aydın cavab almırsa, **Faylı yenidən yoxla** basıb eyni faylı yükləyin: yazılan sətirlər keçiləcək, qalanları əlavə olunacaq.

## Təchizatçıları fayldan yükləmək

**Təchizatçı** siyahısının üstündəki **Fayldan yüklə** (**Alış > Təchizatçılar**) müştərilərdə olduğu kimi işləyir: eyni `parties.write` icazəsi, eyni addımlar və eyni hədlər.

- Sütunlar: **Ad**, **Növ**, **VÖEN**, **Ölkə**, **E-poçt**, **Telefon** və şirkətinizin əlavə etdiyi sahələr. Başqa proqramların "Təchizatçı", "Malsatan", "Malsatanın adı", "Təchizatçının adı", "Kontragent" kimi sütun adları da oxunur.
- Sizin borcunuz bu fayldan yüklənmir: həmin sütun üçün **Yüklənmir** seçin. Onu [təchizatçılara ilkin borclar](supplier-payments.md#təchizatçılara-ilkin-borclar) səhifəsində yükləyin. Sütunlar ekranı və yükləmədən sonrakı ekran da bunu **Pul vəsaitləri > Başlanğıc pul və borclar** keçidi ilə yazır, müştəri faylında da.
- Müştəriyə aid VÖEN həmin müştərini həm də təchizatçı edir: sətirdə **Rol əlavə olunacaq** yazılır. VÖEN yoxdursa, eyni ad və telefonla müştəri olsa da, sətir yeni təchizatçıdır. Yoxlama həmin müştərinin kartını göstərir; bir kart qalsın deyə onda təchizatçı rolunu əlavə edin və faylı yenidən yoxlayın. Telefon faylda `+994 50 ...`, kartda isə `050 ...` kimi yazılıbsa (və ya əksinə), yoxlama bunu da eyni telefon sayır; bir kart qalsın deyə faylda telefonu da kartdakı kimi yazın. Bu rolda olan kartın telefonu yalnız belə fərqlənirsə, yoxlama həmin kartı göstərir: faylda telefonu kartdakı kimi yazmaq kifayətdir.

## Müştəri məlumatlarının silinməsini istəyəndə

ErpCore-da "bu müştərini sil" əməliyyatı yoxdur. Müştəri heç vaxt silinmir, yalnız söndürülür. Kartın üstündən əllə başqa məlumat yazmaq olar. Təsdiqlənmiş qaimələr və ehtiyat nüsxələr köhnə məlumatı saxlayır. Bu, hüquqi məsləhət deyil: nəyin saxlanmalı olduğunu mühasibinizdən soruşun.

Başlamazdan əvvəl müştərinin və əlaqə şəxslərinin adını, VÖEN-ini, e-poçtunu və telefonunu qeyd edin. Onlar 4-cü addımda lazımdır.

1. **Açıq sənədləri bağlayın, sonra pulu yoxlayın.** Bu ardıcıllığı saxlayın:
   - Müştərinin qaralama qaimələrini təsdiqləyin və ya silinməyə işarələyin. 3-cü addımdan sonra saxlanmış qaralama qaiməni yalnız kart yenidən aktiv edildikdə və ya qaralamada başqa müştəri seçildikdə təsdiqləmək olar.
   - **Satış > Müştəri sifarişləri** səhifəsini açın və müştərini seçin. Hər açıq sifarişdə qalan miqdara qaimə yazıb onu təsdiqləyin, ya da sifarişi silinməyə işarələyin. İşarələməzdən əvvəl sifarişdəki pulu qaytarın və yolda olan malı qəbul edin. 3-cü addımdan sonra açıq sifarişi redaktə etmək və ondan qaimə yazmaq olmur, malı isə rezervdə qalır.
   - **Hesabatlar > Debitor borcları** açın (administrator və ya mühasib) və müştərini seçin. Müştərinin borcu və **Artıq ödəniş** olmamalıdır.
   - **Satış > Ödəniş qəbzləri** səhifəsində **Sifarişlər üzrə alınmış pul** tabını açın: bu müştərinin heç bir sifarişində pul qalmamalıdır.
   - Tərəfdaş həm də təchizatçıdırsa, **Alış > Kimə borcluyuq** bölməsini yoxlayın.

   Bunların hamısını 2-ci addımdan əvvəl edin: ondan sonra bu ekranlar yeni adı göstərir.
2. **Kartın üstündən yazın** (`parties.write` lazımdır; kassir bunu edə bilməz). **Satış > Müştərilər** səhifəsində müştərini açın. **Ad**-ı neytral mətnlə əvəz edin, məsələn "Silinmiş müştəri 1". **VÖEN**, **E-poçt**, **Telefon** və şirkətinizin şəxsi məlumat saxlayan əlavə sahələrini boşaldın. **Yadda saxla** basın. **Əlaqə şəxsləri** və **Ünvanlar** cədvəllərində hər sətri seçib **Sil** basın.
3. **Kartı söndürün.** **Aktiv** işarəsini götürün və **Yadda saxla** basın. Bu müştəriyə yeni sifariş və ya qaimə yadda saxlamaq olmur. Kart siyahıda qalır, **Aktiv** sütunu boş olur. Həm də təchizatçı olan tərəfdaşın bir ümumi işarəsi var, ona görə təchizatçı da söndürülür.
4. **Server operatorundan dəyişiklik tarixçəsini təmizləməyi xahiş edin.** Tarixçə adları, e-poçtları, telefonları, VÖEN-ləri, ünvanları və sənəd şərhlərini `[personal]` kimi saxlayır. Başqa mətn yazıldığı kimi saxlanır, məsələn səbəb və ya şəxsi kimi işarələnməmiş əlavə sahə. Operator onu köhnə dəyərlərlə silir: [Erasing a data subject](../../self-hosting.md#erasing-a-data-subject-gdpr-art-17) (ingilis dilində). Hər dəyərdə ən azı 5 simvol olmalıdır, ona görə dörd hərfli və ya daha qısa adı silmək olmur. Telefon nömrəsini yazıldığı şəkildə verin.
5. **Müştəriyə nəyin qaldığını deyin və müraciəti qeyd edin.**
   - Təsdiqlənmiş qaimələr və kredit qaimələri adı, VÖEN-i, e-poçtu və ünvanı təsdiq anındakı kimi saxlayır. Onların PDF faylları da.
   - Tərəfdaş həm də təchizatçıdırsa, təsdiqlənmiş mal mədaxili və təchizatçı ödənişləri də adı saxlayır.
   - Göndərilmiş qaimələrin siyahısı alanın e-poçtunu saxlayır.
   - Təsdiqlənmiş sənədlərdəki şərh və səbəblər qalır.
   - Ehtiyat nüsxələr məlumatı götürüldüyü andakı kimi saxlayır. Nüsxədən bərpa müştərini geri gətirir: bərpadan sonra 2–4-cü addımları təkrarlayın. Bax: [Backup](../../self-hosting.md#backup) (ingilis dilində).
   - Endirilmiş CSV və XLSX faylları və göndərilmiş e-məktublar proqramdan kənardadır. Onları əllə silin.

## Gözlənilən nəticə

- Müştəri və təchizatçı qeydləri siyahıda görünür, redaktə olunur.
- VÖEN/NIP kimi vergi nömrələri ölkə qaydasına görə yoxlanılır; səhv nömrə saxlanılmır.
- Eyni ölkədə eyni VÖEN ikinci dəfə yazıla bilməz (aşağıdakı xəta).
- Qeydlər silinmir — tərəfdaşlar deaktiv edilir ki, sənədlərdəki adlar qalsın.

## Tez-tez rast gəlinən xətalar

| Kod | Ekrandakı mesaj | Səbəb və həll |
|---|---|---|
| `parties.tax_id_invalid` | "VÖEN bu ölkə üçün yararsızdır." | Vergi nömrəsi ölkə formatına uyğun deyil. AZ: 10 rəqəm. |
| `parties.tax_id_taken` (409) | "{code} VÖEN-i artıq “{name}” tərəfdaşındadır. Nömrəni yoxlayın; eyni şirkətdirsə, onun kartını açın və çatışmayan rolu orada əlavə edin." | Mövcud tərəfdaşı açıb çatışmayan rolu əlavə edin: [Həm müştəri, həm təchizatçı](#həm-müştəri-həm-təchizatçı). Həmin tərəfdaş aktiv deyilsə, mesajda adından sonra "(aktiv deyil)" yazılır. |
| `parties.group_not_empty` (409) | "Qrup boş deyil: əvvəlcə alt qruplarını, müştəri və təchizatçılarını köçürün." | Onları başqa yerə köçürün, sonra silin. |
| `parties.group_cycle` (422) | "Qrupu özünün və ya alt qrupunun içinə köçürmək olmaz." | Başqa yer seçin. |
| `parties.group_too_deep` (422) | "Qruplar ən çox 5 səviyyə ola bilər." | Qrupu daha yuxarı səviyyəyə qoyun. |
| `parties.group_stale` (409) | "Qrup yükləndikdən sonra dəyişib; yenidən cəhd edin." | Qrupu başqası dəyişib; əməliyyatı təkrarlayın. |
| (forma) | sahələrin üstündə "Ad: doldurulmalıdır" (sahənin adı və "doldurulmalıdır") | Məcburi sahə boşdur. |
| `metadata.record_invalid` (400) | "Bəzi dəyərlər yararsızdır; sahələri yoxlayıb yenidən saxlayın."; sahənin yanındakı mətn hansı qaydanın pozulduğunu seçdiyiniz dildə yazır | Dəyər sxemaya uyğun deyil. |
| `metadata.record_stale` (409) | "Dəyişiklikləriniz saxlanılmadı.", altında "Qeyd yükləndikdən sonra dəyişib; yenidən yükləyib yenə saxlayın." | Qeydi başqası dəyişib: "Yenidən yüklə" düyməsi ilə təzələyib yenidən saxlayın. Nəsə yazmısınızsa, "Yenidən yüklə" əvvəlcə soruşur. |
| 403 `metadata.forbidden` | "Bunun üçün icazəniz yoxdur; administratora müraciət edin." | `parties.write` icazəsi yoxdur (məsələn Anbar rolu). |
| (forma, onluq) | "Rəqəmləri bir onluq ayırıcı ilə yazın (\".\" və ya \",\"); minlik ayırıcıları dəstəklənmir." | Kredit limiti məbləğində minlik ayırıcı işlətməyin. |

**İmtinalar seçdiyiniz dildə (PR #436):** icazə olmayanda "Bunun üçün icazəniz yoxdur; administratora müraciət edin." yazılır. Səhv sahənin yanındakı mesaj da tərcümə olunur, məsələn "Ən çox 64 simvol."

## Əlaqəli səhifələr

- [products.md](products.md) — məhsullar
- [studio.md](studio.md) — bu formalara xüsusi sahələr əlavə etmək
- [navigation.md](navigation.md) — bölmələr və icazələr
- [sales-documents.md](sales-documents.md) — bu müştərilər üçün qaimələr
- [not-yet-on-screen.md](not-yet-on-screen.md), [api-appendix.md](api-appendix.md) — ştrixkodlar (`/api/catalog/*`, yalnız API)
