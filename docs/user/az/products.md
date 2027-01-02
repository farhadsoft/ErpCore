# Məhsullar: mal və xidmətlər

## Məqsəd

Məhsul və xidmət qeydlərini yaratmaq və redaktə etmək: kod, artikul, qrup, ad, növ, ölçü vahidi və ƏDV dərəcəsi. Şəkillər demo şirkəti "Nümunə Ticarət MMC" (AZN) üzərində, `admin@demo.example.com` (Administrator) sessiyası ilə çəkilib; məlumatlar uydurmadır.

**Dil qeydi:** forma, sahə adları və saxlamadan imtina mesajlarının çoxu **EN / AZ** seçiminə uyğun dəyişir. Bu səhifə Azərbaycan dilindəki ekranı təsvir edir. Tərcüməsi olmayan serverin mesajları ingiliscədir.

## İlkin şərtlər

- İcazələr: oxumaq üçün `catalog.read`, yaratmaq/redaktə üçün `catalog.write` (qiymət təyin etmək üçün `catalog.prices.post`, yalnız Administrator). Administrator, Mühasib və Anbar rollarında `catalog.read` və `catalog.write` var (`StarterRoles.cs:28-81`); **Satış rolunda yalnız `catalog.read` var** — yazmaq rədd edilir (aşağıdakı şəkil).
- ƏDV dərəcəsi şirkətin ölkəsinin qanuni dərəcələrindən biri olmalı və şirkət tərəfindən bağlanmamış olmalıdır (Administrator bunu **Tənzimləmələr > Şirkət** ekranının **Vergi** tabında edə bilər, [settings.md](settings.md); bağlanmış dərəcəli məhsul `catalog.vat_rate_disabled` ilə rədd edilir). AZ üçün: `18`, `0`, `zw` (ƏDV-dən azad), `np` (ƏDV-yə cəlb olunmayan). PL üçün: `23`, `8`, `5`, `0`, `zw`, `np`. Dərəcələr kodda sabit cədvəldir — şirkət özü dərəcə əlavə edə bilmir.

## Addımlar

1. **Satış > Məhsullar** bəndini açın (Alış və Anbar bölmələrində də var). Məhsul kataloqu düymələr sırası ilə açılır.

   ![](../img/products/01-list.png)

2. **Yarat** (Ins) düyməsini basın. Kartın başlığı "Yeni Məhsul"-dur. **Mal** və **Ədəd** artıq seçilib, qiyməti və qalığı da burada yazmaq olar (bax [Yeni məhsulun qiyməti və qalığı](#yeni-məhsulun-qiyməti-və-qalığı)). Sahələr: **Kod**, **Artikul** (məcburi deyil: təchizatçının nömrəsi, ən çox 64 simvol, siyahıda axtarışla tapılır; bax [Təkrarlanan artikul](#təkrarlanan-artikul)), **Ad**, **Qrup** (şirkətdə qrup yaradıldıqdan sonra), **Növ** (Mal / Xidmət), **Vahid** (Ədəd, Kiloqram, Qram, Litr, Metr, Kvadrat metr, Saat, Gün, Dəst, Kilometr, Qutu, Paket, Rulon), **ƏDV dərəcəsi**, **Aktiv**. Kart onları bölmə başlığı olmadan, sütunlarla göstərir. Nümunə: kod `MHS-001`, ad `Çay dəsti`, növ Mal, vahid Ədəd, ƏDV dərəcəsi "ƏDV 18%", Aktiv işarələnmiş:

   ![](../img/products/02-form.png)

3. **ƏDV dərəcəsi siyahıdır:** şirkətinizin tətbiq etdiyi dərəcələr. Əl ilə yazmaq olmur. Yeni məhsulda şirkətin **Əsas** dərəcəsi seçilmiş olur. Qeydiyyatda ƏDV ödədiyini bildirən yeni Azərbaycan şirkətində dərəcə 18 % olur. ƏDV ödəmədiyini bildirən Azərbaycan və ya Polşa şirkətində “ƏDV-yə cəlb olunmayan” seçilir. Qalan halda xana boş açılır: dərəcəni **Tənzimləmələr > Şirkət** ekranının **Vergi** tabında seçin.

4. **Dərəcəni yoxlayıb "Yadda saxla və bağla" basın.** Məhsul siyahıya düşür (təkcə **Yadda saxla** saxlayır və kartda qalır):

   ![](../img/products/04-saved.png)

5. **Redaktə.** Seçmək üçün sətrə klikləyin; məhsul kartını açmaq üçün iki dəfə basın və ya Enter; dəyişib yadda saxlayın.
6. **Kopyala və Silinməyə işarələ.** **Kopyala** seçilmiş məhsuldan doldurulmuş, kodu və artikulu boş yeni forma açır. **Silinməyə işarələ** seçilmiş məhsula "Silinməyə işarəli" etiketi qoyur və üstündən xətt çəkir. **Silinmə işarəsini götür** işarəni ləğv edir. Heç nə silinmir və işarə **Aktiv** xanasını dəyişmir. **Silinməyə işarəli qeydləri göstər** xanası belə məhsulları gizlədir və ya göstərir. Məhsulu işarəsiz istifadədən çıxarmaq üçün formada **Aktiv**-i söndürün.

## Məhsul kartı

Kartda əvvəlcə ad və kodlar, sonra növ, vahid, ƏDV dərəcəsi və **Aktiv**, sonra qrup və şirkətin öz sahələri görünür. Adın yanındakı **Dəyişikliklər yadda saxlanılmayıb** yeni və ya dəyişdirilmiş qeydi bildirir. Düymələr:

- **Yadda saxla və bağla** (Ctrl+Enter): saxlayır və siyahıya qayıdır.
- **Yadda saxla** (Ctrl+S): saxlayır və kartda qalır.
- **Kopyala** (F9, saxlanmış məhsulda): bu məhsuldan doldurulmuş, kodu və artikulu boş yeni kart.
- **Bağla** (Esc): siyahıya qayıdır; nəsə yazılıbsa, əvvəlcə soruşur.

**Qiymətlər** hər qiymət siyahısı üzrə bu gün qüvvədə olan qiyməti (ƏDV-siz), valyutasını və başlanma tarixini göstərir. Şirkət bu gün ƏDV ödəyicisi deyilsə, ekran bunun əvəzinə qiymətin alıcının ödədiyi qiymət olduğunu yazır. **Qiymət əlavə et** (Ins) qiymət siyahısını, qiyməti (ən çox 4 onluq rəqəm) və qüvvəyə minmə tarixini soruşur. Bunun üçün `catalog.prices.post`, saxlanmış məhsul və ən azı bir qiymət siyahısı lazımdır.

## Yeni məhsulun qiyməti və qalığı

Yeni məhsul **Mal** və **Ədəd** seçilmiş açılır; belə deyilsə, dəyişin. **Satış üçün** hissəsində məhsulu dərhal satmaq üçün lazım olanlar yazılır. Hamısını boş saxlamaq olar.

- **Satış qiyməti** əsas qiymət siyahısına yazılır və bu gündən qüvvədədir. ƏDV ödəyicisi qiymətləri ƏDV-siz yazır.
- **Anbarda neçə var** və **Alış qiyməti** (bir vahid üçün) birlikdə yazılır. Qalıq anbarınıza yazılır; anbar bir neçədirsə, **Anbar** seçin.

Miqdar yazılıbsa, **Yadda saxla** əvvəlcə məhsulu, qalığı və maya dəyərini göstərib "Qalıq uçota yazılsın?" soruşur. **Xeyr** heç nə saxlamır. **Bəli** əvvəl məhsulu, sonra qiyməti, sonra qalığı yazır; qalıq bu məhsul üçün ayrıca ilkin qalıq sənədi olur. Qalıq anbar və mühasibat uçotunda dərhal əks olunur və dəyişdirilmir. Məhsul hələ satılmayıbsa, sənədi **Anbar > İlkin qalıqlar** bölməsində ləğv edib yenidən yazmaq olar.

Arada nəsə alınmasa, kart açıq qalır və nəyin saxlandığını, nəyin niyə saxlanmadığını yazır. **Yenidən yaz** yalnız çatışmayanı yazır, ona görə qalıq iki dəfə yazılmır.

Qiymət üçün `catalog.prices.post` lazımdır. Qalıq üçün `inventory.opening` və `inventory.read` lazımdır və şirkət Azərbaycanda və ya Ukraynada olmalıdır. İcazə yoxdursa, həmin hissə görünmür. Xidmətdə qalıq xanaları olmur, kopyada isə növ və vahid əvvəlki məhsuldakı kimi qalır.

### Ekranda necə yoxlamalı

1. **Satış > Məhsullar** açıb **Yarat** basın. Gözlənilən: **Mal** və **Ədəd** seçilib.
2. Ad yazın, ƏDV dərəcəsini seçin, **Satış qiyməti** xanasına 2,50, **Anbarda neçə var** xanasına 20, **Alış qiyməti** xanasına 1,60 yazın. **Yadda saxla** basın. Gözlənilən: sualda maya dəyəri 32,00 göstərilir.
3. **Xeyr** basın. Gözlənilən: heç nə saxlanmır. Yenidən **Yadda saxla**, sonra **Bəli** basın. Gözlənilən: "Yadda saxlandı." yazılır, **Qiymətlər**də bu gündən 2,50 görünür.
4. **Anbar > İlkin qalıqlar** açın. Gözlənilən: bu məhsuldan 20 olan bir sənəd var.

## Təkrarlanan artikul

Yazdığınız artikul başqa məhsulda varsa, ErpCore bunu deyir. Artikullar müqayisə edilərkən böyük-kiçik hərf, kənardakı boşluqlar və Azərbaycan hərflərinin fərqi (ə və e, ş və s) nəzərə alınmır. Silinməyə işarələnmiş məhsullar da sayılır və "(silinməyə işarələnib)" yazılır.

Şirkətin **Artikul təkrarlanmasın** ayarı söndürülü olanda (ilkin vəziyyət) xəbərdarlıq edilir, amma yadda saxlamaq olar:

1. Məhsul kartında artikulu yazıb xanadan çıxın. Altında "Bu artikul artıq var:" və ən çox üç məhsulun kodu və adı, sonra "və daha {n}" görünür. Kartda hər ad həmin məhsulu açan keçiddir.
2. **Yadda saxla** basın. Artikul yeni yazılıb və ya dəyişdirilibsə, "Bu artikul artıq var" pəncərəsi əvvəlcə soruşur.
3. Saxlamaq üçün **Yenə də yadda saxla**, artikulu dəyişmək üçün **Geri qayıt** basın. Artikulu dəyişmədən saxlayanda soruşulmur.

Ayar yandırılıbsa, yadda saxlama rədd edilir: ""{article}" artikulu artıq var: {products}. Başqa artikul yazın və ya bu sahəni boş saxlayın." Artikulu əvvəlcədən təkrar olan məhsul artikul dəyişmədikcə yenə saxlanılır.

Sənədin içindən məhsul yaradanda da eyni xəbərdarlıq görünür.

Ayarı yandırmaq (Administrator): **Tənzimləmələr** açın, **Məhsullar** tabında **Artikul təkrarlanmasın** xanasını işarələyib **Yadda saxla** basın. Hər hansı artikul birdən çox məhsuldadırsa, ayar söndürülü qalır və ekran həmin artikulları məhsulları ilə göstərir. Məhsullara fərqli artikul yazıb yenidən cəhd edin. Bax [settings.md](settings.md#məhsullar).

### Ekranda necə yoxlamalı

1. Bir məhsulu açın, **Artikul** xanasına `ab-1` yazıb saxlayın.
2. **Yarat** basın, ad yazın, **Artikul** xanasına `AB-1` yazıb başqa xanaya keçin. Gözlənilən: xəbərdarlıq birinci məhsulu adı ilə göstərir.
3. **Yadda saxla** basın. Gözlənilən: "Bu artikul artıq var" pəncərəsi. **Geri qayıt** basın: heç nə saxlanmır.
4. **Tənzimləmələr**, **Məhsullar** tabında **Artikul təkrarlanmasın** işarələyib **Yadda saxla** basın. Gözlənilən: ayar saxlanır (hələ təkrar artikul yoxdur).
5. Yeni məhsula qayıdıb **Yadda saxla** basın. Gözlənilən: **Artikul** altında imtina, yeni məhsul yaranmır.

## Məhsul qrupları

Siyahının yanındakı **Qruplar** panelində şirkətin qrup ağacı görünür (ən çox 5 səviyyə). **Hamısı** bütün məhsulları, qrupsuzları da göstərir; qrupu basanda onun və alt qruplarının məhsulları görünür. Axtarış seçilmiş qrupun daxilində işləyir, **CSV** və **XLSX** də süzülmüş siyahını yükləyir. Bu fayllarda **Qrup** sütununda qrupun adı yazılır; qrupsuz məhsulda bu xana boş qalır. Ağacda yuxarı və aşağı ox düymələri ilə hərəkət etmək olar.

Panelin yuxarısındakı düymələr işarə şəklindədir; adını görmək üçün üzərinə gətirin.

- **+ Qrup** seçilmiş qrupun altında, **Hamısı** seçilibsə ən yuxarı səviyyədə qrup yaradır. Adı yazıb **Yadda saxla** basın.
- **Adını dəyiş** seçilmiş qrupun adını dəyişir.
- **Köçür** seçilmiş qrupu başqa qrupun altına və ya **Ən yuxarı səviyyə**-yə köçürür. Alt qrupları və məhsulları da onunla birlikdə köçür.
- **Sil** boş qrupu silir. İçində alt qrup və ya məhsul olan qrup silinmir.

Bu düymələr üçün `catalog.write` icazəsi lazımdır.

Məhsulu qrupa daxil etmək üçün onu açın, **Qrup** seçin və **Yadda saxla** basın; **Qrupsuz** seçimi onu qrupdan çıxarır. Yeni məhsul baxdığınız qrupda yaradılır.

Məhsullar fayldan yüklənəndə **Qrup** sütunu hər yeni məhsulun qrupunu göstərir: ad və ya adların arasında ` / ` yazılmaqla bütün yol (`Kabellər / Mis`). Olmayan qrup yaradılır; şirkətdə artıq olan məhsul yerində qalır. Siyahıdan yüklənən faylda yalnız qrupun öz adı yazılır, ona görə belə faylı başqa şirkətə yükləməzdən əvvəl yolu bərpa edin.

Sənəddə məhsul seçiləndə sahənin yanındakı düymə ilə açılan seçim pəncərəsində də eyni ağac görünür: qrupu basın, sonra onun daxilində axtarın. Qaimə və ya sifariş sətrində yazarkən xananın altındakı qısa siyahıda kod, ad və vahid görünür. **Enter** həmin siyahıda seçilmiş sətri götürür. Xanadan çıxsanız, yazdığınız yalnız bir məhsulun tam adı və ya kodu olduqda götürülür.

## Siyahının düymələri

Siyahının üstündə **Yarat** (Ins), **Kopyala** (F9), **Aç** (F2) və **Silinməyə işarələ** (Del) var. Son üçü üçün sətir seçilməlidir; seçilmiş sətrin adı yanında yazılır ("Seçilib: …"). İşarələməzdən əvvəl təsdiq soruşulur, işarəni götürəndə soruşulmur. `catalog.write` icazəsi olmadıqda siyahıda **Yarat**, **Kopyala** və **Silinməyə işarələ** yoxdur, kart isə yalnız oxumaq üçün açılır: **Yadda saxla**, **Kopyala** və **Qiymət əlavə et** yoxdur.

## Siyahıda qiymət və qalıq

Məhsul siyahısı ekrandakı səhifə üçün **Aktiv**-dən əvvəl daha iki sütun göstərir:

- **Qiymət, ƏDV ilə** (ƏDV ödəyicisi olmayan şirkətdə **Qiymət**): şirkətin əsas qiymət növü ilə alıcının bu gün ödədiyi qiymət. Siyahının üstündəki sətir həmin qiymət növünü adlandırır. Qiyməti olmayan məhsulda "qiymət yoxdur" yazılır. `sales.write` lazımdır.
- **Anbarda · …**: bir anbarla məhdudlaşdırılmısınızsa mağazanızdakı miqdar, əks halda anbarlarınızın cəmi. Xidmət üçün "Xidmət" yazılır. `inventory.read` lazımdır.

Maya dəyəri göstərilmir. Bu iki sütun **CSV** və **XLSX** fayllarına düşmür.

## Siyahıda axtarış

Siyahının üstündəki **Axtarış** qutusuna yazın. Siyahı yazdıqca serverdə süzülür, ona görə bütün səhifələrdə axtarılır. **Axtarış sahəsi**-ndə **Bütün sahələr** və ya bir mətn sahəsi seçilir. `i`, `ı`, `I` və `İ` eyni hərf sayılır; `e` və `ə`, `s` və `ş`, `c` və `ç`, `o` və `ö`, `u` və `ü`, `g` və `ğ` də eyni sayılır: "sefeq" yazanda "Şəfəq" tapılır. Bir neçə söz istənilən sıra ilə yazıla bilər: hər biri eyni sahənin istənilən yerində tapılır, məsələn, "boya 10" yazanda "Boya ağ 10 l" tapılır. **CSV** və **XLSX** süzülmüş siyahını yükləyir. Uyğun qeyd yoxdursa, "Heç nə tapılmadı." yazılır.

## Siyahını yükləmək

Filtrin yanındakı **CSV** və **XLSX** siyahını cari sıralama ilə yükləyir. Silinməyə işarəli qeydlər fayla yalnız **Silinməyə işarəli qeydləri göstər** xanası seçiləndə düşür. Siyahının oxuma icazəsi və `reporting.export` lazımdır (ilkin rollardan Administrator və Mühasib).

## Məhsulları fayldan yükləmək

Siyahının üstündəki **Fayldan yüklə** bir fayldan çoxlu məhsul yaradır. `catalog.write` icazəsi lazımdır; o yoxdursa düymə görünmür. Qiymətlər yüklənmir.

1. **Satış > Məhsullar** açın və **Fayldan yüklə** basın.
2. **Nümunə (XLSX)** basın. Sütun adları və icazə verilən dəyərlər nümunənin içindədir; şirkətinizin əlavə etdiyi hər sahə üçün də sütun var.
3. Doldurun: hər sətirdə bir məhsul, hər sətirdə **Kod**. `.xlsx` (birinci vərəq) və ya UTF-8 `.csv` faylı qəbul olunur, ən çox 2 MB və 2 000 sətir.
4. **Fayl seç** basın. Fayl dərhal yoxlanılır və **heç nə yazılmır**.
5. Nəticəni oxuyun. Saylar və cədvəl hər sətri **Səhv**, **Yeni** və ya **Artıq var** kimi göstərir; səhv sətirlər səbəbi ilə birlikdə əvvəldə durur. Faylda şirkətdə olmayan qrup varsa, onlar **Yaradılacaq qruplar** (yükləmədən sonra **Yaradılan qruplar**) siyahısında göstərilir; qaydası **Qruplar** bölməsindədir.
6. Bir sətir belə **Səhv** olduqda heç nə yüklənmir: faylı düzəldin və **Başqa fayl seç** basın. Faylda yeni sətir yoxdursa da **Yüklə** sönük olur. Səbəb düymənin yanında yazılır.
7. **Yüklə (n)** basın və **Bəli** cavabı verin. Yüklənərkən pəncərəni bağlamayın. Nəticədə hər sətir **Yaradıldı**, **Keçildi** və ya **Alınmadı** kimi göstərilir.

- **Başqa proqramın faylı.** Sütunların adını dəyişmək lazım deyil: "Malın kodu", "Adı", "Nomenklatura", "Qrup adı", "Ölçü vahidi", "Kateqoriya" kimi işlək adlar da oxunur, vahid isə qısa yazıla bilər: "əd", "kq", "qr", "lt", "m", "m2", "qutu", "paket". Sütun adlarından yuxarıdakı başlıq və yekun sətri faylda qala bilər. Mənası dəqiq olmayan sütun (qiymət, qalıq, barkod) təxmin edilmir: pəncərə onu soruşur, bax [Hansı sütun nədir](#hansı-sütun-nədir).
- Siyahıda olmayan vahid və ya başqa seçim olan sətir **Səhv** sayılır. Səbəbdə xanada nə yazıldığı və nə yazıla biləcəyi göstərilir: "Faylda yazılıb: … Yazıla bilər: Ədəd, …".
- Artikulu başqa məhsulda olan sətirdə "Bu artikul artıq var: {products}." xəbərdarlığı, faylın iki sətrində olan artikulda isə "Bu artikul faylda başqa sətirdə də var (sətir {rows})." xəbərdarlığı görünür. **Artikul təkrarlanmasın** söndürülü olanda bu sətirlər yüklənir. Yandırılıbsa, onlar **Səhv** sayılır: hər sətrə ayrı artikul yazmayınca və ya xananı boşaltmayınca heç nə yüklənmir.
- Mövcud məhsul dəyişmir. O, **Kod** üzrə tanınır, ona görə eyni faylı təkrar yükləmək ikinci dəfə yaratmır. Sətirdə həmin məhsulun aktiv olmadığı və ya silinməyə işarəli olduğu yazıla bilər.
- Boş vahid "Ədəd", boş növ "Mal", boş ƏDV dərəcəsi isə şirkətin standart dərəcəsi olur. Standart dərəcəsi olmayan şirkət onu **Tənzimləmələr > Şirkət** ekranının **Vergi** vərəqində seçməli və ya sütunu doldurmalıdır.
- **Seriya üzrə uçot.** **Seriya üzrə uçot** sütunu yeni məhsulu kartındakı qeyd kimi işarələyir (bax [Seriya üzrə uçot](series.md#məhsulu-işarələmək)): `bəli` və ya `xeyr` yazın; boş xana "xeyr" deməkdir. `bəli` yalnız mal üçündür və yalnız **Tənzimləmələr > Anbar tənzimləmələri** bölməsində **Məhsullarda seriya uçotu** yandırılıbsa yazılır; əks halda sətir **Səhv** olur və nə etmək lazım olduğu yazılır. Mövcud məhsulun qeydi dəyişmir: faylda başqa cavab varsa, sətirdə "Dəyişmədi: fayl artıq mövcud olan məhsulu dəyişmir. Bunu məhsulun kartında dəyişin." yazılır.
- Ekran yükləmənin yarıda kəsildiyini yazırsa və ya aydın cavab almırsa, **Faylı yenidən yoxla** basıb eyni faylı yükləyin: yazılan sətirlər keçiləcək, qalanları əlavə olunacaq.

### Hansı sütun nədir

Məhsul, müştəri, qiymət, ilkin qalıq və köhnə borc fayllarında eyni cədvəl işləyir. Faylın özü dəyişdirilmir.

- Proqram sütun adını tanımayanda açılır. Məhsul, müştəri və təchizatçı fayllarında, seçim dəyərlərindən heç birinə uymayan söz (məsələn, tanınmayan vahid) olanda da açılır. Bu üç faylın, ilkin qalığın və ya köhnə borcların yoxlanmasından sonra onu **Sütunları dəyiş** açır.
- Hər sətirdə **Faylınızda** yazılan ad, ilk dəyərlər və **ErpCore-da** görünür: sahəni və ya **Yüklənmir** seçin. İki sahə və ya iki sütun uyğun gələndə sizin yerinizə heç nə seçilmir.
- **Fayldakı sözlər** bölməsində sözün mənasını deyin, məsələn "dənə" hansı vahiddir.
- Hələ həll olunmalı hər şey cədvəlin altında sadalanır. Siyahı boşalanda **Yoxla (sətir sayı: n)** işləyir. Qiymət faylında düymə **Yüklə** düyməsidir.
- **Növbəti fayl üçün yadda qalır.** Sütun və ya söz üçün seçdiyiniz, **Yüklənmir** də daxil olmaqla, faylı yoxlayanda (qiymət faylında yükləyəndə) şirkət üçün yadda saxlanır. Eyni növ növbəti faylda həmin adlı sütun, faylı kim yükləsə də, eyni cür oxunur və pəncərə bunu yazır: "Sütunlar və sözlər əvvəlki fayl üçün seçildiyi kimi oxunur." Seçimi dəyişmək üçün **Sütunları dəyiş** basıb yenidən seçin: sonuncu seçim keçərlidir. Məhsul, müştəri, təchizatçı, qiymət, ilkin qalıq, müştəri borcları və təchizatçı borcları fayllarının hər biri öz seçimlərini saxlayır. Sütun adlarının hansı sətirdə olduğu yadda saxlanmır.
- **Təklif olunan sahə.** Proqram sütunun nə olduğunu yalnız ehtimal edəndə (məsələn, faylda kod sütunu yoxdursa, "Artikul" koddur) sahəni seçir və yazır: "Sütunun adına görə təklif olunub. Davam etməzdən əvvəl yoxlayın."
- **Sütun adlarından yuxarıdakı başlıq.** Proqram sütun adlarını faylın ilk 10 sətrində axtarır və hansı sətri götürdüyünü yazır: "Sütun adları olan sətir: 3. Ondan yuxarıdakı 2 sətir yüklənmir." Sətir səhvdirsə, **Başqa sətri seç** basın və düzgün sətri seçin. O biri sətrin sütunları üçün etdiyiniz seçimlər silinir.
- **Yekun sətirləri.** İçində yalnız "Cəmi", "Yekun", "Total" kimi söz və rəqəmlər olan sətir yüklənmir və pəncərə onu göstərir. O, əsl sətirdirsə, işarəni götürün, onda yüklənir. Müştəri və ya təchizatçı faylında yalnız sonuncu sətir yekun sayıla bilər. Qrupun adı ilə yazılmış aralıq cəm tanınmır: həmin sətri fayldan silin.
- Yoxlamada və nəticədə oxunmayan sətirlər **Buraxılan sətir** və ya **Yüklənmir** yazısı ilə göstərilir. Sətir nömrələri fayldakı nömrələrdir.

## Gözlənilən nəticə

- Məhsul siyahıda görünür; kodu unikal olmalıdır.
- **Kodu boş buraxmaq olar.** Saxlayanda şirkətin kod qaydasının (standart olaraq açıqdır) növbəti kodu verilir, sizin yazdığınız kod isə qalır. Qayda API ilə söndürülübsə (bax [API əlavəsi](api-appendix.md)), kod məcburidir. Saxlanmış məhsulun kodunu silmək olmaz. Yeni anbarda da kodu boş buraxmaq olar. Fayldan yükləmədə hər sətrdə kod lazımdır.
- **İşlənmiş məhsulun ölçü vahidi dəyişmir.** Məhsulda anbar hərəkəti, inventarizasiya sətri (qaralama da), qaralama mədaxil və ya yerdəyişmə sətri, açıq satış sifarişi sətri və ya təsdiqlənmiş qaimə sətri olduqda o, işlənmiş sayılır. Eyni vahidlə saxlamaq olar. Vahidi azad etmək üçün məhsulu onu saxlayan qaralamadan və ya açıq sifarişdən çıxarın. Əks halda yeni məhsul yaradın.
- ƏDV dərəcəsi və ölçü vahidi yoxlanılır: səhv dəyər saxlanılmır, xəta sahənin yanında göstərilir.
- Aktiv olmayan və ya silinməyə işarəli məhsul yeni satış sifarişinə və qaiməyə əlavə edilə bilməz. Yeni məhsul həmişə aktiv yaradılır.

## Tez-tez rast gəlinən xətalar

| Kod | Ekrandakı mesaj | Səbəb və həll |
|---|---|---|
| `catalog.vat_rate_invalid` (400) | "ƏDV dərəcəsi yararsızdır." | Dərəcə ölkənin cədvəlində yoxdur. AZ: 18, 0, zw, np. |
| `catalog.vat_rate_disabled` | "Şirkət bu ƏDV dərəcəsini tətbiq etmir; başqasını seçin və ya onu aktivləşdirin." | Dərəcə **Tənzimləmələr > Şirkət**, **Vergi** tabında bağlanıb. |
| `catalog.unit_invalid` (400) | "Ölçü vahidi yararsızdır." | Vahid siyahıdan seçilməyib. Fayldan yükləyəndə səbəbin yanında yazıla bilən vahidlər sadalanır. |
| `catalog.unit_in_use` (400) | "Bu məhsul anbar hərəkətlərində, inventarizasiyalarda, sifarişlərdə və ya təsdiqlənmiş sənədlərdə var, ona görə ölçü vahidi dəyişdirilə bilməz. Yalnız qaralamada (inventarizasiya, mədaxil və ya yerdəyişmə) və ya açıq sifarişdədirsə, onu oradan silin; əks halda yeni vahid üçün yeni məhsul yaradın." | İşlənmiş məhsulun vahidi dəyişmir. Məhsulu onu saxlayan qaralamadan və ya açıq sifarişdən çıxarın, ya da yeni məhsul yaradın. |
| `numbering.code_series_disabled` (422) | "Burada kod avtomatik verilmir; kodu özünüz yazın." | Kod boş buraxılıb, amma şirkətin kod qaydası söndürülüb. Kodu yazın. |
| `numbering.series_busy` (409) | "Bu kataloqdan indi başqa bir yadda saxlama kod götürür; yenidən cəhd edin." | Başqa saxlama eyni anda kod götürürdü. Yenidən saxlayın. |
| `catalog.code_series_exhausted` (409) | "Növbəti kodların hamısı tutulub; kodu özünüz yazın və ya başlanğıc nömrənin, yaxud rəqəmlərin sayının artırılmasını xahiş edin." | Qaydada boş kod qalmayıb. Qaydanı dəyişin və ya kodu yazın. |
| `catalog.code_taken` (409) | "{code} kodu artıq “{name}” məhsulundadır. Başqa kod yazın." | Başqa kod seçin. Silinməyə işarələnmiş məhsul da kodunu saxlayır; onda mesajda adından sonra "(silinməyə işarələnib)" yazılır. |
| `catalog.group_not_empty` (409) | "Qrup boş deyil: əvvəlcə alt qruplarını və mallarını köçürün." | Məhsulları və alt qrupları başqa yerə köçürün, sonra silin. |
| `catalog.group_cycle` (422) | "Qrupu özünün və ya alt qrupunun içinə köçürmək olmaz." | Başqa yer seçin. |
| `catalog.group_too_deep` (422) | "Qruplar ən çox 5 səviyyə ola bilər." | Qrupu daha yuxarı səviyyəyə qoyun. |
| `catalog.group_stale` (409) | "Qrup yükləndikdən sonra dəyişib; yenidən cəhd edin." | Qrupu başqası dəyişib; əməliyyatı təkrarlayın. |
| `catalog.article_taken` (409) | ""{article}" artikulu artıq var: {products}. Başqa artikul yazın və ya bu sahəni boş saxlayın." | **Artikul təkrarlanmasın** yandırılıb. Başqa artikul yazın və ya xananı boşaldın. |
| (forma) | sahələrin üstündə "Ad: doldurulmalıdır" (sahənin adı və "doldurulmalıdır") | Məcburi sahə boşdur. |
| (forma) | "Növ: Mal və ya Xidmət seçin" | **Mal** və **Xidmət** düymələrindən heç biri seçilməyib. |
| `metadata.record_stale` (409) | "Dəyişiklikləriniz saxlanılmadı.", altında "Qeyd yükləndikdən sonra dəyişib; yenidən yükləyib yenə saxlayın." | Qeydi başqası dəyişib; "Yenidən yüklə" ilə təzələyin. Nəsə yazmısınızsa, "Yenidən yüklə" əvvəlcə soruşur. |
| 403 `metadata.forbidden` | "Bunun üçün icazəniz yoxdur; administratora müraciət edin." | `catalog.write` icazəsi yoxdur. |

**İmtinalar seçdiyiniz dildə (PR #436):** icazə olmayanda "Bunun üçün icazəniz yoxdur; administratora müraciət edin." yazılır. Səhv sahənin yanındakı mesaj da tərcümə olunur, məsələn "Ən çox 64 simvol."

**İcazə nümunəsi — Satış rolu.** Demo şirkətinin `sales@demo.example.com` istifadəçisi (Satış rolu) məhsul siyahısını oxuya bilir, amma dəyişə bilmir: `catalog.write` icazəsi yoxdur. Siyahıda **Yarat**, **Kopyala** və **Silinməyə işarələ** yoxdur, kart yalnız oxumaq üçün açılır, server isə yazma sorğusunu 403 ilə rədd edir. Aşağıdakı şəkil bu düymələr götürülməzdən əvvəl çəkilib:

![](../img/permissions/02-sales-records.png)

## Əlaqəli səhifələr

- [partners.md](partners.md) — müştəri və təchizatçılar
- [studio.md](studio.md) — məhsul formasına xüsusi sahələr
- [reports.md](reports.md) — satış və anbar hesabatları
- [not-yet-on-screen.md](not-yet-on-screen.md) — ştrixkodlar (API)
