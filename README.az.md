# ErpCore

[English](README.md) · **Azərbaycan** · [Українська](README.uk.md) · [Polski](README.pl.md)

[![CI](https://github.com/farhadsoft/ErpCore/actions/workflows/ci.yml/badge.svg)](https://github.com/farhadsoft/ErpCore/actions/workflows/ci.yml) [![Release](https://img.shields.io/github/v/release/farhadsoft/ErpCore)](https://github.com/farhadsoft/ErpCore/releases) [![License: AGPL-3.0 with plugin exception](https://img.shields.io/badge/license-AGPL--3.0%20%2B%20plugin%20exception-blue)](LICENSE)

**ErpCore kiçik və orta bizneslər üçün açıq mənbəli, metadata ilə idarə olunan ERP-dir: .NET 10, PostgreSQL 17 və React üzərində qurulub, lisenziyası AGPL-3.0 və plagin istisnasıdır.**

<p align="center"><img src="docs/assets/hero.gif" alt="ErpCore veb tətbiqinin ekran yazısı: qaimədən mühasibat kitabına qədər" width="800"></p>

## Öz kompüterinizdə işə salın

Git, Compose v2 olan Docker və bash lazımdır. Sertifikat və poçt serveri lazım deyil.

```sh
git clone https://github.com/farhadsoft/ErpCore.git
cd ErpCore
scripts/local-up.sh --seed
```

8080 portu boş olmalıdır. Sonra <http://localhost:8080> ünvanını Chrome, Edge və ya Firefox-da açın. Skript imici mənbədən qurur, PostgreSQL ilə işə salır və uydurma verilənlərlə nümayiş şirkəti yaradır. `admin@demo.example.com` ilə `Demo!Passw0rd#1` şifrəsi ilə daxil olun. Yavaş hissə ilk quraşdırmadır: bir sınağın vaxtı və digər hesablar [Sürətli başlanğıc](#sürətli-başlanğıc) bölməsindədir.

[Niyə ErpCore: 1C və Odoo ilə müqayisə](docs/why-erpcore.md)

ErpCore kiçik və orta bizneslər üçün metadata ilə idarə olunan ERP-dir. Sistem .NET 10 modul monolitidir: PostgreSQL 17, React veb tətbiqi. Şirkətlər PostgreSQL-in sətir səviyyəli təhlükəsizliyi (row-level security) ilə bir-birindən ayrılır, sənədlər fasiləsiz nömrələnir, mühasibat kitabı isə yalnız əlavə edilən ikiqat yazılışlı jurnaldır.

**Vəziyyət: 1.0-dan əvvəl, fəal inkişafda.** Bəzi biznes funksiyaları yalnız API ilə işləyir, hələ ekranı yoxdur. Plagin müqavilələri 1.0-a qədər xəbərdarlıqsız dəyişə bilər.

## Bu gün nə işləyir

**Veb tətbiqdə** (dillər: ingilis və azərbaycan; hesab səhifələri brauzerin dilinə uyğun gəlir). Tam siyahı [dəyişikliklər jurnalındadır](CHANGELOG.md).

- **Hesablar və şirkətlər:** qeydiyyat, e-poçtun təsdiqi, giriş, parolun sıfırlanması, dəvətin qəbulu, şirkət dəyişdirmə. İstifadəçilər və rollar ekranında insanlar dəvət olunur, dəvətlər təkrar göndərilir və ya ləğv edilir, üzvün rolları dəyişdirilir və üzv söndürülür. E-poçtu olmayan işçi istifadəçi adı və ilk parolla əlavə edilir.
- **Kataloqlar:** müştərilər, təchizatçılar (ünvanlar, əlaqə şəxsləri), qruplarla məhsullar, ölçü vahidləri və anbarlar. Siyahılarda axtarış və CSV/XLSX yükləmə var. Məhsullar və müştərilər fayldan yüklənə bilər.
- **Satışlar:** sifarişlər, qaimələr (sifarişdən və ya sıfırdan), təsdiqləmə, PDF, qiymət növləri və qiymətlərin təyin edilməsi (fayldan da), pulun geri verilməsi ilə qaytarmalar (kredit qaimələri) və qaralamanın silinmək üçün işarələnməsi.
- **Pul:** ödəniş qəbulu (müştərinin bütün borcu da), ödəniş qəbzləri və günün yekunu, kassa və pul köçürmələri, xərclər, təchizatçılara ödənişlər və onlara olan borclar, başlanğıc pul və köhnə borclar. Təchizatçılara ödənişlər, onlara olan borclar və köhnə borclar yalnız ƏDV ödəməyən şirkət üçündür; müştərilərin köhnə borcları yalnız Azərbaycan və Ukraynada.
- **Anbar:** mal qəbulu, mal buraxılışı, anbarlar arasında köçürmə, inventarizasiya və ilkin qalıqlar (fayldan da; yalnız Azərbaycan və Ukraynada).
- **Mühasibat kitabı:** təsdiqlənmiş sənədlərin yazdığı jurnal yazıları, sınaq balansı, hesablar planı, hesab kartı və jurnala yazılmayan əməliyyatların siyahısı.
- **Hesabatlar:** idarə paneli, satışlar, anbar qalıqları və debitor borcları; CSV/XLSX ixracı ilə. Həmçinin məhsul üzrə satış və gəlir, anbar hərəkətləri və yerdəyişmə fərqləri.
- **Parametrlər:** şirkət məlumatları və loqo, nömrə və tarix formatları, ƏDV dərəcələri, mənfi qalıq, audit jurnalı və ixracı.
- **Studio:** müştərilər, təchizatçılar və məhsullar üçün fərdi sahələr; baxış, tətbiq və geri qaytarma ilə.
- **Rola görə menyu:** üzv yalnız icazələrinin verdiyi bölmələri görür. Menyu nə göstərirsə göstərsin, server hər sorğunu yoxlayır.
- **Axtarış:** müştərilər, təchizatçılar, məhsullar və təsdiqlənmiş satış sənədləri üzrə.

Hələ hazır olmayan ekranlar menyuda göstərilmir.

**Yalnız API ilə:**

- Satış sifarişinin silinməsi.
- Təsdiqlənmiş qaimənin e-poçtla göndərilməsi.
- Məhsullara ştrix kod əlavə edilməsi.
- Jurnalın ləğvi və mühasibat hesab rollarının təyini.
- Jurnala yazılmayan bir əməliyyatın ayrıca təkrar edilməsi (ekran hamısını birlikdə təkrar edir).
- Üzvün açıq sessiyalarının bitirilməsi.
- Məhsul və anbar kodlarının avtomatik verilmə qaydası.

**Hələ istifadəyə yararlı deyil:**

- Süni intellektlə konfiqurasiya köməkçisi. Operator model provayderini qurana qədər söndürülüb; bax: [bələdçi](docs/ai-configurator.md).
- MCP son nöqtəsi (`/mcp`): yalnız bir alət var, şirkətin rollarını siyahılayır.
- Rules və Importing modulları: hələ yalnız skeletdir.
- Satınalma sənədləri, təchizatçı sifarişləri və təchizatçıya qaytarmalar; kassa orderləri, bank hesabları və bank çıxarışları.

Azərbaycan, Almaniya (SKR03), Polşa və Ukrayna üçün hesablar planları, həmçinin pərakəndə və xidmət sahələri üçün şablonlar daxildir. Bunlar məlumat fayllarıdır. Heç bir ölkənin hüquqi və ya vergi tələblərinə uyğunluq iddiası deyil.

ErpCore ribasız qurulub: heç bir növ borc artımı hesablamır, hesaba yazmır və çap etmir ([ADR-0007](docs/adr/0007-no-riba.md)).

## Ekran şəkilləri

Şəkillərdəki müştərilər, məhsullar və sənədlər uydurmadır. Hər şəkil işıqlı və ya tünd mövzunuza uyğun gəlir; 2x fayl üçün şəkli seçin.

<a href="docs/assets/screenshots/ui-v1-sales-journal-az-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-sales-journal-az-dark.png 1x, docs/assets/screenshots/ui-v1-sales-journal-az-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-sales-journal-az-light.png 1x, docs/assets/screenshots/ui-v1-sales-journal-az-light@2x.png 2x">
    <img alt="Satış jurnalı: təsdiqlənmiş və qaralama qaimələrinin siyahısı, məbləğlərlə" src="docs/assets/screenshots/ui-v1-sales-journal-az-light.png">
  </picture>
</a>

<a href="docs/assets/screenshots/ui-v1-invoice-form-az-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-invoice-form-az-dark.png 1x, docs/assets/screenshots/ui-v1-invoice-form-az-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-invoice-form-az-light.png 1x, docs/assets/screenshots/ui-v1-invoice-form-az-light@2x.png 2x">
    <img alt="İki məhsul sətri, ƏDV və yekunla qaimə layihəsi" src="docs/assets/screenshots/ui-v1-invoice-form-az-light.png">
  </picture>
</a>

<a href="docs/assets/screenshots/ui-v1-home-az-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-home-az-dark.png 1x, docs/assets/screenshots/ui-v1-home-az-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-home-az-light.png 1x, docs/assets/screenshots/ui-v1-home-az-light@2x.png 2x">
    <img alt="Ana səhifə: bütün bölmələr, funksiyalar və ən çox işlədilənlər" src="docs/assets/screenshots/ui-v1-home-az-light.png">
  </picture>
</a>

<a href="docs/assets/screenshots/ui-v1-stock-az-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-stock-az-dark.png 1x, docs/assets/screenshots/ui-v1-stock-az-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-stock-az-light.png 1x, docs/assets/screenshots/ui-v1-stock-az-light@2x.png 2x">
    <img alt="Anbar qalıqları hesabatı: anbar və məhsul üzrə say, dəyər, CSV və XLSX yükləmə" src="docs/assets/screenshots/ui-v1-stock-az-light.png">
  </picture>
</a>

<a href="docs/assets/screenshots/ui-v1-product-card-az-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-product-card-az-dark.png 1x, docs/assets/screenshots/ui-v1-product-card-az-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-product-card-az-light.png 1x, docs/assets/screenshots/ui-v1-product-card-az-light@2x.png 2x">
    <img alt="Məhsul kartı: sahələr və hər qiymət siyahısında qüvvədə olan qiymət" src="docs/assets/screenshots/ui-v1-product-card-az-light.png">
  </picture>
</a>

### Digər ekranlar

Hər birinin yanında işıqlı və tünd fayl var (`-light`, `-dark` və `@2x`); Studio-nun hələlik yalnız işıqlı faylı var. Giriş, qeydiyyat və sıfırlama səhifələri azərbaycan və ingilis dillərindədir (`ui-v1-account-*`).

- [Şirkətin üzvləri və rolları, gözləyən dəvətlərlə](docs/assets/screenshots/ui-v1-members-az-light@2x.png)
- [Qeyd növünə görə süzülmüş audit jurnalı, bir yazının dəyişən sahələri ilə](docs/assets/screenshots/ui-v1-audit-log-az-light@2x.png)
- [Şirkət parametrləri: ad, vergi nömrəsi və əlaqə məlumatları](docs/assets/screenshots/ui-v1-settings-az-light@2x.png)
- [Əsas göstəricilər: satış, debitor borcları və anbar bir baxışda](docs/assets/screenshots/ui-v1-key-figures-az-light@2x.png)
- [Qruplar və qeydlər siyahısı ilə müştəri kataloqu](docs/assets/screenshots/ui-v1-catalog-list-az-light@2x.png)
- [Kredit limiti, ünvanlar və əlaqə şəxsləri ilə müştəri kartı](docs/assets/screenshots/ui-v1-partner-card-az-light@2x.png)
- [Hələ sənədi olmayan jurnal və təklif olunan ilk əməliyyat](docs/assets/screenshots/ui-v1-empty-state-az-light@2x.png)
- [Studio: müştəri obyektinin tənzimləndiyi yer](docs/assets/screenshots/ui-v1-studio-az-light@2x.png)

### Loqo

<img alt="İşıqlı fonda ErpCore loqosu" src="docs/assets/screenshots/ui-v1-logo-light.png" width="360"> <img alt="Tünd fonda ErpCore loqosu" src="docs/assets/screenshots/ui-v1-logo-dark.png" width="360">

## Sürətli başlanğıc

Git, Compose v2 olan Docker və bash lazımdır; serverdə quraşdırma üçün sertifikatları yaratmaq məqsədilə OpenSSL da lazımdır. Bu, sizin öz işinizin təxminən beş dəqiqəsidir. İlk quraşdırma (build) daha uzun çəkir: bir sınaqda quraşdırma keşi olmadan 13 dəqiqə (Docker Desktop, 8 prosessor nüvəsi, 8 GB yaddaş, baza imicləri əvvəlcədən endirilib).

### Öz kompüterinizdə nümayiş verilənləri ilə sınayın

Sertifikat və poçt serveri lazım deyil. Klonun qovluğunda bunu işə salın:

```sh
scripts/local-up.sh --seed
```

Skript imici qurur, PostgreSQL ilə işə salır və nümayiş şirkəti yaradır (Almaniya, EUR). 8080 portu boş olmalıdır. <http://localhost:8080> ünvanını Chrome, Edge və ya Firefox-da açın. Safari bu lokal quraşdırmada işləmir.

Azərbaycan, Ukrayna və ya Polşa üzrə nümayiş şirkəti üçün ilk işə salmada `--locale az`, `uk` və ya `pl` əlavə edin:

```sh
scripts/local-up.sh --seed --locale az
```

Nümayiş şirkəti artıq yaradılıbsa, `--reset` də əlavə edin. O, lokal verilənlər bazasını silir.

| Hesab | Rol |
|---|---|
| `admin@demo.example.com` | şirkət administratoru |
| `sales@demo.example.com` | Satış |

Hər ikisinin şifrəsi: `Demo!Passw0rd#1`.

Nümayiş qaimələrinin tarixi 75 günə qədər geridir. Ayın əvvəlində onları görmək üçün satış hesabatında "Başlanğıc" tarixini daha əvvələ çəkin.

```sh
scripts/local-down.sh        # stop
scripts/local-down.sh -v     # stop and delete the database and the files
```

#### Yeni versiyaya keçmək

Klonun qovluğunda işə salın:

```sh
git pull
scripts/local-up.sh
```

Bazadakı məlumat qalır: proqram bazanı özü yeniləyir. 0.1.13-dən əvvəl yaranan fayllar (faktura PDF-ləri, loqo) bu yeniləmədə itir. Yeniləmədən sonrakı ilk işəsalma bir neçə dəqiqə çəkir, çünki proqram yenidən yığılır. Serverdəki quraşdırma üçün [Serverdə yeniləmə](docs/self-hosting.md#upgrading) bölməsinə baxın (ingiliscə): əvvəlcə ehtiyat nüsxə çıxarın.

`git pull` `Your local changes to the following files would be overwritten by merge` yazıb dayanırsa, ErpCore-un bir faylını əl ilə dəyişmisiniz. `git stash`, sonra yenə `git pull` işlədin. Dəyişikliyiniz kənara qoyulur, silinmir: `git stash list` onu göstərir.

Bu quraşdırma yalnız lokal sınaq üçündür. O, Development rejimində, məlum şifrələrlə işləyir və məktubları konteyner jurnalına yazır.

### Windows-da

**Nə sınaqdan keçib:** ilk istifadəçi bu təlimatları Windows-da bu hissə olmadan izlədi. Başlanğıc `failed to connect to the docker API at npipe:////./pipe/dockerDesktopLinuxEngine` xətası ilə dayandı, çünki Docker Desktop işləmirdi. İkinci cəhddə (sahibin məlumatı) 2-ci addımdakı WSL halı ilə qarşılaşdılar, sonra işlədi. 16 GB yaddaş və başqa ağır proqramlar açıq olanda ilk build üçün darısqal ola bilər: əvvəl onları bağlayın. 26 dekabr 2026-da sahib Windows-da bütün yolu əvvəldən axıra qədər keçdi və işlədi.

1. Docker Desktop-u quraşdırın və işə salın. "Engine running" yazısını gözləyin. O yazılmayana qədər `scripts/local-up.sh` dayanır və `local-up: Docker is not running` yazır.
2. Git for Windows quraşdırın və Başlat menyusundan **Git Bash** açın. Növbəti əmrləri orada işlədin. `scripts/local-up.sh` bash skriptidir. PowerShell-də `bash` sözü Git Bash əvəzinə WSL-i (ayrıca Linux) işə sala bilər. Orada Docker cavab vermirsə, skript dayanır və `local-up: this is the Linux bash of WSL and Docker does not answer in it` yazır. PowerShell-də qalırsınızsa, Git Bash-ı tam yolla çağırın: `& "C:\Program Files\Git\bin\bash.exe" scripts/local-up.sh --seed --locale az`.
3. Kodu endirin və işə salın:

   ```sh
   git clone https://github.com/farhadsoft/ErpCore.git
   cd ErpCore
   scripts/local-up.sh --seed --locale az
   ```

4. <http://localhost:8080> ünvanını Chrome, Edge və ya Firefox-da açın. Lokal nüsxə e-poçt göndərmir: qeydiyyat, «Yenidən göndər» və «Şifrəni unutmusunuz?» keçidi jurnaldadır. Bu əmr ən yenisini çıxarır:

   ```sh
   docker compose -f deploy/docker-compose.local.yml logs erpcore-app | awk '/: http.*\/Account\//{link=$NF} END{print link}'
   ```
5. Sonra yeni versiyaya keçmək üçün Git Bash-da, ErpCore qovluğunda işlədin:

   ```sh
   git pull
   scripts/local-up.sh
   ```

   `git pull` əl ilə dəyişdiyiniz fayllara görə dayanırsa, `git stash`, sonra yenə `git pull` işlədin. 0.1.13-dən əvvəl yaranan fayllar (faktura PDF-ləri, loqo) bu yeniləmədə itir.

### Serverdə işə salın

Bundan əlavə, təxminən 2 GB RAM, SMTP server və tətbiqin qarşısında HTTPS (əks proksi) lazımdır.

1. Parametrlər faylını yaradın:

   ```sh
   cp .env.example .env
   ```

2. `.env` faylını redaktə edin. Şifrələrdə və gizli açarlarda hərf və rəqəm işlədin (`openssl rand -hex 32` yaxşı nəticə verir).
   - Şifrələr: `POSTGRES_PASSWORD`, `ERPCORE_APP_PASSWORD`, `OPENIDDICT_SIGNING_CERT_PASSWORD`, `OPENIDDICT_ENCRYPTION_CERT_PASSWORD`, `DATA_PROTECTION_CERT_PASSWORD`.
   - `BFF_CLIENT_SECRET`: ən azı 32 təsadüfi simvol.
   - Poçt: `EMAIL_FROM`, `SMTP_HOST`, `SMTP_PORT`, `SMTP_USERNAME`, `SMTP_PASSWORD`.
   - `ERPCORE_PUBLIC_URL`: insanların açacağı `https://` ünvanı.
   - Əks proksi: `FORWARDED_KNOWN_PROXY` və ya `FORWARDED_KNOWN_NETWORK`. Bax: [İctimai ünvan və əks proksi](docs/self-hosting.md#public-url-and-the-reverse-proxy).

3. Token serverinin iki sertifikatını və sessiya açarlarını şifrələyən sertifikatı yaradın:

   ```sh
   set -a; . ./.env; set +a
   mkdir -p certs

   openssl req -x509 -newkey rsa:2048 -sha256 -days 730 -nodes -subj "/CN=ErpCore signing" \
     -addext "keyUsage=critical,digitalSignature" -keyout signing.key -out signing.crt
   openssl pkcs12 -export -inkey signing.key -in signing.crt -out certs/signing.pfx \
     -passout pass:"$OPENIDDICT_SIGNING_CERT_PASSWORD"

   openssl req -x509 -newkey rsa:2048 -sha256 -days 730 -nodes -subj "/CN=ErpCore encryption" \
     -addext "keyUsage=critical,keyEncipherment" -keyout encryption.key -out encryption.crt
   openssl pkcs12 -export -inkey encryption.key -in encryption.crt -out certs/encryption.pfx \
     -passout pass:"$OPENIDDICT_ENCRYPTION_CERT_PASSWORD"

   openssl req -x509 -newkey rsa:2048 -sha256 -days 730 -nodes -subj "/CN=ErpCore data protection" \
     -addext "keyUsage=critical,keyEncipherment" -keyout dataprotection.key -out dataprotection.crt
   openssl pkcs12 -export -inkey dataprotection.key -in dataprotection.crt -out certs/dataprotection.pfx \
     -passout pass:"$DATA_PROTECTION_CERT_PASSWORD"

   chmod 600 certs/*.pfx
   rm signing.key signing.crt encryption.key encryption.crt dataprotection.key dataprotection.crt
   ```

4. Linux hostunda sertifikat fayllarını və yüklənmiş fayllar qovluğunu tətbiqin istifadəçisinə (uid 1654) verin:

   ```sh
   sudo chown 1654:1654 certs/*.pfx
   sudo chown -R 1654:1654 data/files
   ```

   Bu əmrlərdən sonra sertifikat fayllarını yalnız root və tətbiqin işlədiyi uid 1654 oxuya bilər. Hər PFX öz parolunu `.env` faylından götürür: öz parolunuzu faylı yaratmazdan əvvəl təyin edin, çünki `.env` faylını sonradan dəyişmək faylın parolunu dəyişmir. `.env` faylını və `certs/` qovluğunu paylaşdığınız ehtiyat nüsxələrdən kənarda saxlayın.

5. Qurun və işə salın:

   ```sh
   docker compose -f deploy/docker-compose.yml --env-file .env up -d --build
   ```

6. Sağlam işlədiyini yoxlayın: `curl http://localhost:8080/health` (portu dəyişmisinizsə, öz `ERPCORE_PORT` dəyərinizi işlədin).
7. Əks proksinizi həmin porta yönəldin. `https://` ünvanınızı `/Account/SignUp` yolunda açın, şirkətinizi yaradın və ünvanı e-poçtla gələn keçidlə təsdiqləyin.

Ehtiyat nüsxələr, yenilənmələr və bütün parametrlər: [docs/self-hosting.md](docs/self-hosting.md).

## İnkişaf

.NET SDK 10.0.400 (bax: `global.json`), Node 22 və Docker və ya lokal PostgreSQL 17 lazımdır. Bax: [CONTRIBUTING.md](CONTRIBUTING.md).

## Layihənin quruluşu

```
src/Host/      API host, plugin loader, Aspire host
src/Kernel/    shared kernel, public plugin contracts, infrastructure
src/Modules/   one folder per module, each with its own database schema
src/Web/       React + TypeScript web app
tests/         architecture, integration and module tests
schemas/       JSON Schemas for metadata, rules and templates
templates/     charts of accounts and industry templates
deploy/        Dockerfile, Compose files, PostgreSQL init scripts
plugins/       plugin folders, one per plugin
```

## Əsas və plaginlər

Bu repozitoriya Core-dur. Kommersiya modulları (məsələn ölkə uyğunluq paketləri, idarə olunan süni intellekt və 1C miqratoru) ona daxil deyil. Onlar ayrıca özəl repozitoriyada saxlanılır və `ErpCore.Contracts`-dakı açıq müqavilələr vasitəsilə plagin kimi yüklənir. Core heç bir plagin olmadan işləyir. Plagini hər kəs yaza bilər: bax: [plagin bələdçisi](docs/plugin-guide.md).

**Müqavilələr 1.0-a qədər sabit deyil** ([ADR-0006](docs/adr/0006-contracts-unstable-until-1-0.md)). Plagininizi 1.0-dan əvvəlki hər buraxılış üçün yenidən yığın. Yükləyici bu cür pozulmanı aşkar edə bilmir.

## Bu repozitoriya yalnız oxunan güzgüdür

Kod buraya özəl repozitoriyadan, hər buraxılış üçün bir görüntü ilə dərc olunur. Pull request-lər birbaşa burada birləşdirilmir. Bax: [CONTRIBUTING.md](CONTRIBUTING.md).

## Sənədlər

- [Memarlıq](docs/architecture.md)
- [Özünüzdə quraşdırma](docs/self-hosting.md)
- [Plagin bələdçisi](docs/plugin-guide.md)
- [İstifadəçi bələdçisi](docs/user/README.md) (azərbaycan və ingilis dilində)
- [Funksiyaların vəziyyəti](docs/status.md)
- [Yol xəritəsi](ROADMAP.md)
- [Dəyişikliklər jurnalı](CHANGELOG.md)
- [Qərar qeydləri](docs/adr)

## Təhlükəsizlik

Zəiflikləri açıq issue-larda bildirməyin. Bax: [SECURITY.md](SECURITY.md).

## Davranış qaydaları

Bax: [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md).

## Lisenziya

[GNU AGPLv3](LICENSE) və yalnız açıq müqavilələrdən istifadə edən plaginlər üçün əlavə icazə ([LICENSE-EXCEPTION.md](LICENSE-EXCEPTION.md)). Bax: [ADR-0004](docs/adr/0004-open-core-boundary.md).

---

Bu səhifə [README.md](README.md)-nin tərcüməsidir; fərq olarsa ingiliscə versiya əsasdır.
