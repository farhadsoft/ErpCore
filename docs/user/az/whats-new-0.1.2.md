# 0.1.2 versiyasında yeniliklər

0.1.2 versiyasının tarixi 24 dekabr 2026-dır. Tam siyahı [dəyişikliklər jurnalındadır](../../../CHANGELOG.md) (ingiliscə).

## Yeni

- **Qaimə telefonda.** PDF ayrıca ekranda açılır; orada **Paylaş**, **Çap** və **Yüklə** düymələri var. Bu, telefon ölçülü brauzerdə yoxlanılıb, real telefonda yox. Qaimə və qaytarma formaları da telefona sığır.
- **Anbar sənədlərinin nömrələri və jurnalları.** Keçirilən hər mədaxil, məxaric, anbarlar arası yerdəyişmə və inventarizasiya şirkət və il üzrə nömrə alır. Yeniləmədən əvvəl keçirilmiş sənədlər nömrəsiz qalır. Mədaxil, məxaric və yerdəyişmə filtrli siyahı kimi açılır.
- **Şirkətin saat qurşağı** (**Tənzimləmələr > Şirkət**). Anbar sənədləri, jurnal yazılışları, tarixə anbar qalığı və hesabatların ilkin tarixləri UTC-yə görə yox, şirkətin tarixinə görə götürülür. Tarixi şirkətin bu günündən sonra olan satış sənədi rədd edilir.
- **Qiymət siyahıları ekranda.** İki standart siyahını bir düymə ilə yaradın və ya özünüzünkünü əlavə edin.
- **Qaimə və kredit qaiməsi PDF-ləri** yeni görünüşdədir. Şirkətin ölkəsinə görə Azərbaycan, Ukrayna, Polşa və ya alman dilində, qalan hallarda ingilis dilində çap olunur.
- **Keçirmədən sonra xəbərdarlıq.** Maya dəyəri 0 ilə daxil olan və ya çıxan hər anbar sətri göstərilir.
- **Açıq pəncərələr.** Hamısını bir siyahıda görün, yadda saxlanmamış dəyişikliyi olanları tapın, hamısını birdən bağlayın.
- **Hesabatlarda vahidlər.** Anbar hesabatının və satış təhlilinin hər sətrində vahid göstərilir. CSV və XLSX fayllarında **Unit** sütunu var. Müxtəlif vahidləri toplamalı olan yekun boş qalır.
- **Ödənilib, yoxsa borc qalır.** Keçirilmiş qaimədə **Tam ödənilib**, **Qismən ödənilib** və ya **Ödənilməyib** göstərilir. Bunun üçün `payments.read` icazəsi lazımdır.
- **Məhsul və müştəriləri XLSX və ya CSV faylından yükləmək.** Yalnız API istifadəçiləri üçündür; ekranı yoxdur, qiymətlər yüklənmir. Əvvəlcə yoxlayır və yalnız `apply=true` ilə yadda saxlayır. Müvafiq qeydin oxuma və yazma icazəsi lazımdır.
- **Anbar sənədini keçirməzdən əvvəlki sual nəyin keçirildiyini göstərir.** Mədaxil, məxaric, yerdəyişmə və inventarizasiyada sual sətirləri, onların sayını və hər vahid üzrə ümumi miqdarı göstərir. Mədaxildə hər sətrin məbləği və ƏDV-siz ümumi maya dəyəri də görünür. Yenidən açılmış inventarizasiyada sual məhsulların oxunmasını gözləyir. Qısa ekranda yalnız sətirlər siyahısı sürüşür, yekunlar görünür qalır.
- **Qaiməni və ya kredit qaiməsini keçirməzdən əvvəlki sual da belədir.** Anbarın adını deyir, sətirləri vahid və məbləğlə, sətirlərin sayını, hər vahid üzrə ümumi miqdarı və məbləği göstərir. **Qiymətin azaldılması** üzrə kredit qaiməsində hər sətrin yeni qiyməti göstərilir; anbar və ümumi miqdar olmur. Məbləğlərə ƏDV daxildir və sənəddəki kimi **Yekun məbləğ** adlanır.
- **Düymənin niyə sönük olduğu yazılır.** Jurnal, sənəd, ünvan, əlaqə şəxsi və qrup düymələrinin altındakı sətir əvvəlcə nə etmək lazım olduğunu deyir. Sönük düyməni basanda səbəb onun yanında görünür.

## Dəyişikliklər

- Hələ ekranı olmayan menyu bəndləri və düymələr gizlədilib. **Pul vəsaitləri** bölməsi ekranı olana qədər menyudan çıxarılıb.
- PDF-lərdə kodların əvəzinə vahid adları və sözlər çap olunur. Formalarda sahə adları sahələrin yanındadır.
- Yazılmış, amma seçilməmiş ad seçilməmiş kimi göstərilir. Rədd edilən satış sətrinin adı deyilir.
- Sənəd formasında imtina sadə cümlə ilə yazılır. Kod və nömrə ayrıca kiçik **Dəstək üçün:** sətrindədir, onu kopyalaya bilərsiniz. Qalıq çatmayanda nə etmək lazım olduğu deyilir. Keçirmədən əvvəlki xəbərdarlıq anbarda malın çatmamasını başqa sənədlər üçün rezervdən ayırır. **Satış sənədləri** siyahısından keçirmək rədd ediləndə də səbəb eyni cür yazılır.
- **Tənzimləmələr > Şirkət** əsas valyutanı göstərir. Anbar hesabatı fərqin nə demək olduğunu izah edir.
- Rolunuzun icazə vermədiyi **Yarat** düymələri artıq göstərilmir, məsələn, Satış rolu üçün ödəniş qəbzi və ya qaytarma. Dəyişmək hüququnuz yoxdursa, məhsul, müştəri və təchizatçı siyahılarında **Yarat**, **Kopyala** və silinmə işarəsi yoxdur, məhsul kartı bağlıdır, müştəri və təchizatçı kartlarında **Kopyala** yoxdur. `inventory.write` icazəsi olmadan **Anbarlar** və **İnventarizasiya** bölmələrində **Yarat** yoxdur.
- Girişdən sonra Anbar rolu **Müştərilər** bölməsinə yox, **Mədaxil** bölməsinə düşür.
- **Ölçü vahidləri** siyahısı vahidləri BMT kodu olmadan, adı ilə göstərir.
- Kredit qaiməsi yarada bilməyən üzvə keçirilmiş qaimədə bunu kimin edə biləcəyi yazılır: mühasib və ya administrator. Keçirilmiş kredit qaiməsində kredit qaiməsi ilə düzəliş barədə qeyd artıq yoxdur.
- Anbar ekranlarında tək kod əvəzinə məhsulun adı, yanında boz rəngdə kodu göstərilir: anbar hərəkətləri, keçirilmiş anbar sənədləri, inventarizasiya və **Hərəkətlər** pəncərəsi. Saxlanılmış satış sifarişləri və siyahılardakı məhsul xanaları da adı göstərir.
- Anbar ekranlarında miqdarın yanında vahid göstərilir. Bu miqdarlarda və hesabatlardakı miqdarlarda artıq sıfırlar yoxdur.
- Anbar sənədini doldurarkən hər sətirdə məhsulun kodu və vahidi görünür. Qalıq çatmadığı üçün gələn imtina əvvəlcə məhsulun adını deyir.
- İnventarizasiya siyahısındakı dövr və onun CSV və XLSX faylları keçirilmiş inventarizasiyanı siyahıda göstərilən sənəd tarixinə görə seçir. Qaralama və yeniləmədən əvvəl keçirilmiş inventarizasiya şirkətin saat qurşağı ilə başlandığı günə görə seçilir. 0.1.1 başlanma gününü UTC ilə götürürdü.

## Maya dəyərini kim görür

- Anbar maya dəyərləri üçün yeni "maya dəyərini görmək" icazəsi (`inventory.cost.read`) lazımdır. Administrator, Mühasib və Anbar rollarında bu icazə var. Satış rolunda yoxdur. Xüsusi rola yalnız siz əlavə edəndən sonra verilir.
- İcazə olmadan anbar qalıqları, hərəkətlər, sənədlər və yükləmələr miqdarı göstərir, maya dəyərini yox. API qaimə və kredit qaiməsi cavablarında da məhsulların maya dəyərini vermir.
- Üzvləri idarə edən, amma bu icazəsi olmayan üzv artıq Mühasib və ya Anbar rolu təyin edə bilməz. Bu rollardan biri olan üzvü dəyişə və ya onunla bağlı əməliyyat apara da bilməz.

## Düzəldilənlər

- Az sətirli yeni mədaxil, məxaric və ya inventarizasiyada məhsul siyahısı tam açılır.
- Hesabatlarda yalnız hüququnuz çatan tablar, **Çap** və yükləmələr göstərilir.
- **Qaytarmalar** siyahısından başlanan qaytarmada **Bağla** siyahıya qaytarır.
- **Əsas** iki saydan yalnız birini görə bilən üzvə də diqqət tələb edən bir şey olmadığını yazır.
- Telefonda **Yadda saxlandı.** mesajı Saxla zolağının üstündə durur. Anbar sənədi və inventarizasiya kartlarında tək sətir sayı və boş şərh göstərilmir. Məhsul kartındakı qiymət cədvəli ekrana sığır. Siyahıda qruplar paneli bükülü açılır.
- Açıq pəncərələr zolağında demək olar görünməz olan tabdan tək bağlama düyməsi qalmır.
- Eyni anda hazırlanan qaimə PDF-lərində mətn haşiyədən kənara çıxa bilərdi. Saxlanılmış PDF olduğu kimi verilir: yeniləmədən sonra vacib olanları açıb görünüşünü yoxlayın.
- Giriş səhifəsində seçilən dil girişdən sonra qalır.
- Telefonda satış hesabatı, debitor borcları, anbar hesabatı və hesab kartındakı hesab xanası ekrana sığır.
- Telefonda sənədin uzun başlığı tarixi öz yanında saxlayır.
- Növü seçilməmiş yeni məhsulu saxlayanda "Goods: is required" əvəzinə **Növ: Mal və ya Xidmət seçin** yazılır.
- `ERPCORE_PORT`-da ünvan olanda (məsələn, `127.0.0.1:8080`) bərpa artıq uğursuzluq bildirmir.
- Uğursuz yeniləmədən sonra ehtiyat nüsxə çıxarmaq olur.

## Məlum məhdudiyyətlər

- Maya dəyəri jurnal ekranlarında, anbar hesabatında, əsas göstəricilərdəki anbar dəyərində və audit jurnalında onları açmağa icazəsi olan hər kəsə yenə görünür.
- 0.1.1-ə qayıtsanız: `ERPCORE_PORT`-da ünvan olanda onun bərpa skripti uğursuzluq bildirir. Tətbiq sağlam olsa da, `/health ... was not green after 180s` mesajı ilə dayanır və sətir saylarını tutuşdurmur. Məlumat artıq bərpa olunub: skripti yenidən işə salmayın. Həmin ünvanda `/health`-i yoxlayın və `counts.txt`-ni əl ilə tutuşdurun.
- Tarixi şirkətin bu günündən sonra olan qaimə (yeniləmədən əvvəl mümkün idi) həmin seriyada yeni qaimələrin keçirilməsini o günə qədər dayandırır.
- 0.1.1-ə qayıtdıqdan sonra yeniləmədən sonra verilmiş qaimə nömrələri yenidən verilir.
- Məhsul və anbarlar üçün kod qaydasını API ilə saxlamaq olur, amma hələ ondan kod verilmir.

## Administrator üçün

- Yeniləmə verilənlər bazasını özü dəyişir. Yeni tənzimləmə lazım deyil. Əvvəlcə ehtiyat nüsxə çıxarın ([Upgrading](../../self-hosting.md#upgrading), ingiliscə).
- Bərpa skripti daha sərtdir. Klon ehtiyat nüsxənin versiyasında deyilsə, dayanır, tətbiqi həmişə klondan yığır və `.env`, `certs`, `data/files`, `plugins` üzərinə heç vaxt yazmır. Yeni `--set-aside` açarı əvvəlcə onların adını dəyişir.

## API istifadəçiləri üçün

- Yeni: `GET /api/inventory/documents` və `/documents/{id}`.
- Anbar mədaxili, məxarici və yerdəyişməsində `inventory:` mənbə açarı rezerv edilib. Başqa çağıranlar `422 inventory.source_key_reserved` alır.
- Giriş tokenləri yalnız `Authorization` başlığından oxunur. Tokeni `access_token` sorğu parametri və ya forma sahəsi ilə göndərən klient onu başlıqda göndərməlidir.
- Hesabatlarda müxtəlif vahidləri toplamalı olan yekun `null` olur.
