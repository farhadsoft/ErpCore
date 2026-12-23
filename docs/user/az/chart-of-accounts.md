# Hesablar planı

## Məqsəd

Şirkətin hesablarını görmək, hesab əlavə etmək, adını dəyişmək və ya deaktiv etmək (GH #308).

## İlkin şərtlər

- Daxil olmuş sessiya ([getting-started](getting-started.md)).
- Siyahını görmək üçün `ledger.read`, dəyişmək üçün `ledger.manage` (ilkin rollardan Admin və Accountant hər ikisinə malikdir).

## Hesab əlavə etmək

**Şirkətin ilk postlamasından əvvəl hesab əlavə etməyin.** Şirkətdə hər hansı hesab varsa, standart plan yüklənmir və jurnal yazılışları yaranmır (GH #65). Bax: [ilk gün](first-day.md#hesabı-ilk-postlamadan-əvvəl-əlavə-etməyin).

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
- Serverin mesajları (məsələn, kodun artıq istifadə olunması) ingiliscə göstərilir.

## Tez-tez rast gəlinən xətalar

| Mesaj | Səbəb və həll |
|---|---|
| "Mühasibat jurnalına baxmaq icazəniz yoxdur." | Rolunuzda `ledger.read` yoxdur. |
| "Hesabları dəyişməyə icazəniz yoxdur." | Rolunuzda `ledger.manage` yoxdur. |
| "An account with the code '…' already exists." | Başqa kod yazın. |

## Əlaqəli səhifələr

- [reports.md](reports.md#dövriyyə-qalıq-cədvəli) — dövriyyə-qalıq cədvəli
- [api-appendix.md](api-appendix.md)
