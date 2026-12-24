# Proqram açılmır: verilənlər bazası girişi həddən artıq güclüdür

<!-- AZ: native reader check needed -->

Bu səhifə serveri idarə edən şəxs üçündür. Server və oradakı məlumat sizin şirkətin öz məsuliyyətidir.

## Nə baş verir

Proqram verilənlər bazasına məhdud hüquqlu giriş ilə qoşulmalıdır. Giriş həddən artıq güclüdürsə, proqram işə düşmür: bir sətir xəta yazır və `1` kodu ilə dayanır. Belə girişlə bir şirkətin məlumatını başqasından ayıran qoruma və ya jurnala yazılmış mühasibat yazılışlarının qoruması söndürülə bilər.

Layihənin hazır `deploy/docker-compose.yml` faylı ilə qurulmuş serverdə dəyişiklik lazım deyil. Yoxlama öz compose faylınızla və ya öz xidmətinizlə qurulmuş serverə aiddir.

## Mesaj harada görünür

Brauzerdə yox. Proqram açılmadığı üçün səhifə ümumiyyətlə gəlmir. Mesaj proqram konteynerinin jurnalındadır:

```sh
docker compose -f deploy/docker-compose.yml --env-file .env logs erpcore-app
```

Öz compose faylınız varsa, əmrdə onun yolunu və öz proqram xidmətinizin adını yazın. Öz xidmətinizdirsə, o xidmətin standart xəta çıxışına (stderr) baxın. Hazır compose faylında konteyner dayandıqdan sonra yenidən işə salınır, ona görə sətir təkrarlana bilər.

## Mesajlar (ingiliscə çıxır)

Hər mesajda `ConnectionStrings:` adı iki nöqtə ilə yazılır. Sazlamada həmin ad `ConnectionStrings__` (iki alt xətt) şəklindədir.

| Mesajın içindəki sözlər | Mənası | Nə etməli |
|---|---|---|
| `erpcore_migrations is set on the running app` | Proqrama verilənlər bazası sahibinin girişi verilib | `ConnectionStrings__erpcore_migrations` sətrini proqramdan silin; yalnız `--migrate` addımında saxlayın |
| `signs in as a superuser or a BYPASSRLS role` | Proqram superistifadəçi və ya sətir qorumasını keçən rolla qoşulur | `ConnectionStrings__erpcore` sətrində `erpcore_app` istifadə edin |
| `owns ledger tables, or is a member of their owner` | Proqramın rolu mühasibat cədvəllərinin sahibidir və ya sahibin üzvüdür | `erpcore_app` istifadə edin. `erpcore_app` özü sahib olubsa, bazanı idarə edən şəxs sahibliyi və ya üzvlüyü götürməlidir |
| `The database role could not be checked:` | Rolu yoxlamaq olmadı, məsələn şifrə səhvdir və ya server cavab vermir | Sətrin sonundakı səbəbə baxın; şifrəni, host adını və bazanın işlədiyini yoxlayın. Hələ açılmamış bazanı proqram bir dəqiqəyə qədər gözləyir |
| `connection string is not valid` | Qoşulma sətri oxunmur, məsələn şifrədə `;` var | Sətri düzəldin. Mesaj qəsdən sətrin heç bir hissəsini göstərmir |

## Nə etməli: adi giriş ilə işlədin

1. Proqramdan əvvəl ehtiyat nüsxə çıxarın: [Backup](../../self-hosting.md#backup).
2. `erpcore_app` rolu yoxdursa, bazanı idarə edən şəxs onu yaratsın. `deploy/postgres/init/01-roles.sql` faylı bunu edir, amma yalnız baza qovluğu boş olanda, yəni ilk qurulumda. Mövcud baza üçün eyni əmrləri `psql`-də əl ilə verin (`erpcore` yerinə öz bazanızın adını yazın):

   ```sql
   CREATE ROLE erpcore_app WITH LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
   \password erpcore_app
   GRANT CONNECT ON DATABASE erpcore TO erpcore_app;
   CREATE SCHEMA wolverine AUTHORIZATION erpcore_app;
   ```

   `\password` şifrəni ayrıca soruşur, ona görə o, əmr tarixçəsinə düşmür. Sxem artıq varsa, sonuncu əmr xəta verəcək; bu halda aşağıdakı «Təsdiq olunmayıb» bölməsinə baxın.
3. Əvvəlcə miqrasiyanı ayrıca işə salın: proqram obrazı `--migrate` ilə, hər iki qoşulma sətri ilə. O, bazanı yeniləyib dayanır.
4. Sonra proqramı yalnız `ConnectionStrings__erpcore` ilə, `erpcore_app` rolu ilə işə salın. `ConnectionStrings__erpcore_migrations` və `Database__MigrateOnStartup` proqramda olmamalıdır.
5. `/health` cavab verdiyini və daxil ola bildiyinizi yoxlayın.
6. Sahibin şifrəsi əvvəllər proqramın sazlamalarında olubsa, onu açılmış sayın və dəyişin: [Migrations in their own service](../../self-hosting.md#migrations-in-their-own-service).

Hazır compose faylından istifadə edirsinizsə, 3 və 4-cü addımları `erpcore-migrate` və `erpcore-app` xidmətləri özü edir. Ətraflı (ingiliscə): [Database roles and connection strings](../../self-hosting.md#database-roles-and-connection-strings).

## Nə etməməli

- **Yoxlamanı söndürməyin.** `ASPNETCORE_ENVIRONMENT=Development` yazmayın. Bu rejim yoxlamanı keçir, amma sınaq üçündür: təhlükəsiz kuki tələbi və digər qorumalar da zəifləyir, xətalar təfərrüatı ilə göstərilir.
- `erpcore_app` roluna superistifadəçi və ya `BYPASSRLS` verməyin, onu cədvəllərin sahibi etməyin.
- `deploy/docker-compose.local.yml` faylını real məlumat üçün işlətməyin: o, yalnız yerli sınaq üçündür.
- Şifrəli qoşulma sətrini e-poçtla və ya söhbətdə göndərməyin.

## Təsdiq olunmayıb

- Əvvəllər güclü girişlə işləmiş serverdə `wolverine` sxemi və onun cədvəlləri başqa rola məxsus ola bilər. Belə serveri `erpcore_app`-a keçirməyin bütün addımları sınaqdan keçirilməyib. Əvvəlcə nüsxə üzərində yoxlayın.
- İdarə olunan (bulud) PostgreSQL ilə sınaq aparılmayıb.
