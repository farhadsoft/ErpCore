# Hesablar planı

## Məqsəd

Şirkətin hesablarını görmək, hesab əlavə etmək, adını dəyişmək və ya deaktiv etmək (GH #308).

## İlkin şərtlər

- Daxil olmuş sessiya ([getting-started](getting-started.md)).
- Siyahını görmək üçün `ledger.read`, dəyişmək üçün `ledger.manage` (ilkin rollardan Administrator və Mühasib hər ikisinə malikdir).

## Hesab əlavə etmək

Şirkətinizin ölkəsinin standart planı ilk təsdiqləmə ilə gəlir. Ondan əvvəl öz hesablarınızı əlavə edə bilərsiniz: şirkətdə jurnal yazılışı olana qədər təsdiqləmə sizdə olmayan standart hesabları əlavə edir, sizinkilərə toxunmur. Sizin hesab yazılış rolu üçün yalnız standart kodu, standart növü və standart adı (ingiliscə və ya planın öz dilində) olduqda istifadə edilir. Əks halda sənəd təsdiqlənmiş qalır, amma jurnal yazılışı yaranmır. O, rolun adı ilə **Hesabatlar > Jurnala yazılmayan əməliyyatlar** siyahısında görünür. Rolu öz hesabınıza yönəldin (`PUT /api/ledger/roles/{role}`) və **Hamısını təkrar et** basın.

Azərbaycandakı şirkətdə standart hesabların adları azərbaycancadır, ekran ingiliscə olanda da. Hesabları ingiliscə yaradılmış şirkət növbəti təsdiqləmədə azərbaycanca adları alır, bir dəfə: yalnız hələ də standart ingiliscə adı daşıyan hesab. Özünüz seçdiyiniz ad saxlanılır, sonradan yazdığınız ingiliscə ad da.

1. **Tənzimləmələr > Hesablar planı** açın (**Mühasibat** qrupunda). Sütunlar: **Kod**, **Ad**, **Növ**, **Üst hesab**, **Vəziyyət**.
2. **Yarat** basın.
3. **Kod** (20 simvola qədər) və **Ad** (200-ə qədər) yazın, **Növ** (Aktiv, Öhdəlik, Kapital, Gəlir, Xərc) və lazımdırsa **Üst hesab** seçin.
4. **Yadda saxla** basın. Gözlənilən nəticə: hesab siyahıdadır. İstifadə olunan kod rədd edilir.

## Adını dəyişmək və ya deaktiv etmək

1. Hesabın **Kod**-una klikləyin.
2. **Ad**-ı dəyişin və ya **Aktivdir** işarəsini götürün. Kod, növ və üst hesab dəyişmir.
3. **Aktivdir** işarəsini götürəndə xəbərdarlıq görünür: "Avtomatik müxabirləşmələr bu hesabdan istifadə edirsə, hesab deaktiv olduqda onların yazılışları rədd ediləcək."
4. **Yadda saxla** basın. **Ləğv et** yadda saxlamadan bağlayır.

## Məhdudiyyətlər

- Hesab silinə bilmir.
- Posting rollarının hansı hesabdan istifadə etdiyi bu ekranda qurulmur (API: `PUT /api/ledger/roles/{role}`).
- Axtarış, filtr və yükləmə yoxdur.
- `ledger.manage` olmadan **Yarat** düyməsi göstərilmir və kodlar keçid deyil. Rolunuz dəyişdiriləndən sonra səhifəni yeniləyin.
- Rədd edilən yadda saxlama proqramın dilində izah olunur. Proqramda cümləsi olmayan imtina serverin ingiliscə mətnini və kodunu göstərir.

## Tez-tez rast gəlinən xətalar

| Mesaj | Səbəb və həll |
|---|---|
| "Mühasibat jurnalına baxmaq icazəniz yoxdur." | Rolunuzda `ledger.read` yoxdur. |
| "Hesabları dəyişməyə icazəniz yoxdur." | Rolunuzda `ledger.manage` yoxdur. |
| "… kodu artıq «…» hesabındadır. Başqa kod yazın." | Başqa kod yazın. Ekrandakı siyahı həmin hesabdan köhnədirsə, mesaj adını demir: "… kodlu hesab artıq var. Başqa kod yazın." |

## Əlaqəli səhifələr

- [reports.md](reports.md#dövriyyə-qalıq-cədvəli) — dövriyyə-qalıq cədvəli
- [api-appendix.md](api-appendix.md)
