# Yalnız qiyməti düzəldən kredit qaiməsi: kim yaza bilər

<!-- AZ: native reader check needed -->

Bu səhifə kassada və ofisdə işləyənlər və Administrator üçündür.

Təsdiqlənmiş qaimədə mal geri qayıtmadan qiyməti azaltmaq üçün ayrıca icazə lazımdır. Bu, kredit qaiməsinin **Qiymətin azaldılması** növüdür. Malın qaytarılması üçün bu yeni icazə lazım deyil. Kredit qaiməsinin necə yazıldığı: [Qaytarmalar](sales-documents.md#qaytarmalar-kredit-qaimələri).

## Kim yaza bilər

| Rol | Malın qaytarılması | Qiymətin azaldılması |
|---|---|---|
| Administrator | bəli | bəli |
| Mühasib | bəli | bəli |
| Satış | bəli | yox |
| Satıcı-menecer | bəli | yox |
| Kassir | bəli | yox |
| Anbar | yox | yox |

Yaratmaq və təsdiqləmək üçün eyni icazə lazımdır. Təsdiqləmək üçün bundan əlavə adi təsdiqləmə icazəsi də lazımdır.

**Yeniləmədən sonra:** yeniləmə adı «Accountant» (ekranda **Mühasib**) olan rola bu icazəni özü əlavə edir. Administratorda onsuz da bütün icazələr var. Yəni hazır rollarla heç kimin işi dəyişmir.

## İcazəni kim verir

Bu icazəni ayrıca vermək olmur: proqramda rolların icazələrini dəyişən ekran yoxdur. İcazə rolla birlikdə gəlir.

1. Administrator **Tənzimləmələr > İstifadəçilər və rollar** səhifəsini açır.
2. Üzvün sətrində **Rolları dəyiş** basır.
3. **Mühasib** rolunu işarələyir və **Yadda saxla** basır.
4. Üzv təxminən bir dəqiqə gözləyib səhifəni yeniləyir.

**Diqqət:** **Mühasib** rolu yalnız bu icazəni yox, mühasibin bütün icazələrini verir. Öz rolunuzu özünüz dəyişə bilməzsiniz.

## İcazəsi olmayan nə görür

**Anbar** rolu satış sənədlərini ümumiyyətlə görmür, ona görə ona kredit qaiməsi təklif olunmur.

Satış sənədlərini görə bilən, amma kredit qaiməsi icazəsi olmayan öz rolunuz:

1. Təsdiqlənmiş qaimədə **Əsasında yarat** menyusunda kredit qaiməsi bəndi yoxdur: nə mal, nə də xidmət üçün. Forma açılmır, ona görə yadda saxlayanda heç nə rədd edilmir.
2. Təsdiqlənmiş qaimədə bu bildiriş görünür: «Təsdiqlənmiş sənəd dəyişdirilə bilməz; düzəliş kredit qaiməsi ilə edilir. Onu mühasib və ya administrator yarada bilər.»

**Satış**, **Satıcı-menecer** və **Kassir** rolları, eləcə də kredit qaiməsi icazəsi olan, amma qiymət icazəsi olmayan hər kəs:

- yalnız **Malın qaytarılması** yazır;
- yalnız xidmətlərdən ibarət qaimədə kredit qaiməsi təklif olunmur;
- başqasının saxladığı qiymət azaldılması qaralamasında **Təsdiqlə** və **Təsdiqlə və bağla** düymələri göstərilmir.

API ilə belə cəhd `403` və `sales.credit_price_required` kodu ilə rədd edilir. Mətni: «Təsdiqlənmiş qaimədə qiyməti azaltmaq üçün ayrıca icazə lazımdır. Malın qaytarılması üçün lazım deyil.»

**Nə etməli:** qiyməti azaltmaq lazımdırsa, mühasibə və ya administratora müraciət edin. Qiyməti azaltmaq əvəzinə saxta mal qaytarılması yazmayın: qaytarma anbar qalığını dəyişir.
