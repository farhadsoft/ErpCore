# ErpCore

[English](README.md) · [Azərbaycan](README.az.md) · **Українська** · [Polski](README.pl.md)

[![CI](https://github.com/farhadsoft/ErpCore/actions/workflows/ci.yml/badge.svg)](https://github.com/farhadsoft/ErpCore/actions/workflows/ci.yml) [![Release](https://img.shields.io/github/v/release/farhadsoft/ErpCore)](https://github.com/farhadsoft/ErpCore/releases) [![License: AGPL-3.0 with plugin exception](https://img.shields.io/badge/license-AGPL--3.0%20%2B%20plugin%20exception-blue)](LICENSE)

**ErpCore — це відкритий ERP для малого й середнього бізнесу, кероване метаданими, на .NET 10, PostgreSQL 17 і React, під ліцензією AGPL-3.0 з винятком для плагінів.**

<p align="center"><img src="docs/assets/hero.gif" alt="Запис екрана вебзастосунку ErpCore: від рахунку до бухгалтерської книги" width="800"></p>

## Запустіть на своєму комп'ютері

Потрібні Git, Docker із Compose v2 і bash. Сертифікати й поштовий сервер не потрібні.

```sh
git clone https://github.com/farhadsoft/ErpCore.git
cd ErpCore
scripts/local-up.sh --seed
```

Порт 8080 має бути вільним. Потім відкрийте <http://localhost:8080> у Chrome, Edge або Firefox. Скрипт збирає образ із вихідного коду, запускає його з PostgreSQL і створює демонстраційну компанію з вигаданими даними. Увійдіть як `admin@demo.example.com` з паролем `Demo!Passw0rd#1`. Повільна частина — перша збірка: час одного тесту та інші облікові записи див. у розділі [Швидкий старт](#швидкий-старт).

[Чому ErpCore: порівняння з 1C і Odoo](docs/why-erpcore.md)

ErpCore — це ERP для малого й середнього бізнесу, кероване метаданими. Це модульний моноліт на .NET 10 з PostgreSQL 17 і веб-застосунком на React. Компанії ізольовані рівневим захистом рядків PostgreSQL (row-level security), документи мають нумерацію без пропусків, а бухгалтерська книга — це журнал подвійного запису, до якого можна лише дописувати.

**Стан: до версії 1.0, активна розробка.** Деякі бізнес-функції працюють лише через API і ще не мають екрана. Контракти плагінів можуть змінюватися без попередження до версії 1.0.

## Що працює сьогодні

**У веб-застосунку** (мови: англійська й азербайджанська; сторінки облікового запису йдуть за мовою браузера). Повний перелік — у [журналі змін](CHANGELOG.md).

- **Облікові записи й компанії:** реєстрація, підтвердження e-mail, вхід, скидання пароля, прийняття запрошення, перемикання компаній. На екрані користувачів і ролей можна запрошувати людей, повторно надсилати чи скасовувати запрошення, змінювати ролі учасника й вимикати учасника. Працівника без e-mail можна додати з іменем користувача та першим паролем.
- **Довідники:** клієнти, постачальники (адреси, контакти), товари з групами, одиниці виміру та склади. У списках є пошук і завантаження в CSV/XLSX. Товари та клієнтів можна завантажити з файлу.
- **Продажі:** замовлення, рахунки (із замовлення або з нуля), проведення, PDF, прайс-листи та встановлення цін (також із файлу), повернення (кредит-ноти) з поверненням грошей і позначення чернетки на видалення.
- **Гроші:** прийняття оплати (також усього боргу клієнта), платіжні квитанції та підсумок дня, каса й переміщення грошей, витрати, платежі постачальникам і борги перед ними, початкові гроші та старі борги. Платежі постачальникам, борги перед ними та старі борги — лише для компанії, яка не платить ПДВ; старі борги клієнтів — лише в Азербайджані та Україні.
- **Склад:** надходження товару, видача товару, переміщення між складами, інвентаризація та початкові залишки (також із файлу; лише в Азербайджані та Україні).
- **Бухгалтерська книга:** проводки проведених документів, оборотно-сальдова відомість, план рахунків, картка рахунку та список збоїв проведення.
- **Звіти:** панель показників, продажі, залишки на складах і дебіторська заборгованість, з експортом у CSV/XLSX. Також продажі та прибуток за товарами, рух товарів і різниці переміщень.
- **Налаштування:** дані компанії та логотип, формати номерів і дат, ставки ПДВ, від'ємні залишки, журнал аудиту з експортом.
- **Studio:** власні поля для клієнтів, постачальників і товарів, з попереднім переглядом, застосуванням і відкотом.
- **Меню за роллю:** учасник бачить лише те, що дозволяють його права. Сервер перевіряє кожен виклик незалежно від меню.
- **Пошук** по клієнтах, постачальниках, товарах і проведених документах продажу.

Екрани, яких ще немає, у меню не показуються.

**Лише через API:**

- Видалення замовлення на продаж.
- Надсилання проведеного рахунку e-mail-ом.
- Додавання штрихкодів до товарів.
- Сторнування журналу й призначення ролей рахунків книги.
- Повторення однієї невдалої проводки (екран повторює всі разом).
- Завершення відкритих сесій учасника.
- Правило автоматичних кодів товарів і складів.

**Ще не придатне до використання:**

- Асистент налаштування зі штучним інтелектом. Вимкнений, доки оператор не налаштує постачальника моделі; див. [посібник](docs/ai-configurator.md).
- Кінцева точка MCP (`/mcp`): має один інструмент, що перелічує ролі компанії.
- Модулі Rules і Importing: поки що лише каркас.
- Документи закупівель, замовлення постачальникам і повернення постачальникам; касові ордери, банківські рахунки та банківські виписки.

Плани рахунків є для Азербайджану, Німеччини (SKR03), Польщі та України, а також шаблони для роздрібної торгівлі й послуг. Це файли даних. Вони не є твердженням про відповідність правовим чи податковим вимогам жодної країни.

ErpCore не нараховує, не проводить і не друкує відсотків жодного виду ([ADR-0007](docs/adr/0007-no-riba.md)).

## Знімки екрана

Клієнти, товари й документи на знімках вигадані. Кожен знімок підлаштовується під вашу світлу чи темну тему; відкрийте знімок, щоб побачити файл 2x.

<a href="docs/assets/screenshots/ui-v1-sales-journal-uk-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-sales-journal-uk-dark.png 1x, docs/assets/screenshots/ui-v1-sales-journal-uk-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-sales-journal-uk-light.png 1x, docs/assets/screenshots/ui-v1-sales-journal-uk-light@2x.png 2x">
    <img alt="Журнал продажів зі списком проведених рахунків і чернеток та їхніми сумами" src="docs/assets/screenshots/ui-v1-sales-journal-uk-light.png">
  </picture>
</a>

<a href="docs/assets/screenshots/ui-v1-invoice-form-uk-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-invoice-form-uk-dark.png 1x, docs/assets/screenshots/ui-v1-invoice-form-uk-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-invoice-form-uk-light.png 1x, docs/assets/screenshots/ui-v1-invoice-form-uk-light@2x.png 2x">
    <img alt="Чернетка рахунка з двома рядками товарів, ПДВ і підсумками" src="docs/assets/screenshots/ui-v1-invoice-form-uk-light.png">
  </picture>
</a>

<a href="docs/assets/screenshots/ui-v1-home-uk-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-home-uk-dark.png 1x, docs/assets/screenshots/ui-v1-home-uk-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-home-uk-light.png 1x, docs/assets/screenshots/ui-v1-home-uk-light@2x.png 2x">
    <img alt="Головна сторінка з усіма розділами, їхніми функціями та найуживанішими з них" src="docs/assets/screenshots/ui-v1-home-uk-light.png">
  </picture>
</a>

<a href="docs/assets/screenshots/ui-v1-stock-uk-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-stock-uk-dark.png 1x, docs/assets/screenshots/ui-v1-stock-uk-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-stock-uk-light.png 1x, docs/assets/screenshots/ui-v1-stock-uk-light@2x.png 2x">
    <img alt="Звіт про залишки на складі за складами й товарами, з кількостями, вартістю та експортом у CSV і XLSX" src="docs/assets/screenshots/ui-v1-stock-uk-light.png">
  </picture>
</a>

<a href="docs/assets/screenshots/ui-v1-product-card-uk-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-product-card-uk-dark.png 1x, docs/assets/screenshots/ui-v1-product-card-uk-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-product-card-uk-light.png 1x, docs/assets/screenshots/ui-v1-product-card-uk-light@2x.png 2x">
    <img alt="Картка товару з полями та ціною, чинною в кожному прайс-листі" src="docs/assets/screenshots/ui-v1-product-card-uk-light.png">
  </picture>
</a>

### Інші екрани

Поруч із кожним лежать світлий і темний файли (`-light`, `-dark` та `@2x`); у Studio поки що є лише світлий. Сторінки входу, реєстрації та скидання пароля є азербайджанською й англійською (`ui-v1-account-*`).

- [Учасники компанії та їхні ролі, із запрошеннями, що очікують](docs/assets/screenshots/ui-v1-members-uk-light@2x.png)
- [Журнал аудиту, відфільтрований за типом запису, зі зміненими полями одного запису](docs/assets/screenshots/ui-v1-audit-log-uk-light@2x.png)
- [Налаштування компанії: назва, податковий номер і контактні дані](docs/assets/screenshots/ui-v1-settings-uk-light@2x.png)
- [Ключові показники: продажі, дебіторська заборгованість і склад одним поглядом](docs/assets/screenshots/ui-v1-key-figures-uk-light@2x.png)
- [Каталог клієнтів із групами та списком записів](docs/assets/screenshots/ui-v1-catalog-list-uk-light@2x.png)
- [Картка клієнта з кредитним лімітом, адресами та контактними особами](docs/assets/screenshots/ui-v1-partner-card-uk-light@2x.png)
- [Журнал, у якому ще немає документів, і запропонована перша дія](docs/assets/screenshots/ui-v1-empty-state-uk-light@2x.png)
- [Studio — місце, де налаштовують сутність «клієнт»](docs/assets/screenshots/ui-v1-studio-uk-light@2x.png)

### Логотип

<img alt="Логотип ErpCore на світлому тлі" src="docs/assets/screenshots/ui-v1-logo-light.png" width="360"> <img alt="Логотип ErpCore на темному тлі" src="docs/assets/screenshots/ui-v1-logo-dark.png" width="360">

## Швидкий старт

Потрібні Git, Docker із Compose v2 і bash; для встановлення на сервері потрібен ще OpenSSL, щоб створити сертифікати. Це приблизно п'ять хвилин вашої власної роботи. Перша збірка триває довше: 13 хвилин в одному тесті без кешу збірки (Docker Desktop, 8 процесорів, 8 ГБ пам'яті, базові образи вже завантажені).

### Спробуйте на своєму комп'ютері з демоданими

Сертифікати й поштовий сервер не потрібні. Виконайте це в теці вашого клону:

```sh
scripts/local-up.sh --seed
```

Скрипт збирає образ, запускає його з PostgreSQL і створює демокомпанію (Німеччина, EUR). Порт 8080 має бути вільним. Відкрийте <http://localhost:8080> у Chrome, Edge або Firefox. Safari із цим локальним налаштуванням не працює.

Щоб створити демокомпанію з України, Азербайджану чи Польщі, додайте під час першого запуску `--locale uk`, `az` або `pl`:

```sh
scripts/local-up.sh --seed --locale uk
```

Якщо демокомпанія вже є, додайте також `--reset`. Він видаляє локальну базу даних.

| Обліковий запис | Роль |
|---|---|
| `admin@demo.example.com` | адміністратор компанії |
| `sales@demo.example.com` | Продажі |

Пароль для обох: `Demo!Passw0rd#1`.

Деморахунки датовано до 75 днів тому. На початку місяця, щоб їх побачити, посуньте дату «З» у звіті про продажі раніше.

```sh
scripts/local-down.sh        # stop
scripts/local-down.sh -v     # stop and delete the database and the files
```

#### Нова версія

Виконайте в теці вашого клону:

```sh
git pull
scripts/local-up.sh
```

Дані в базі залишаються: програма сама оновлює базу. Файли, створені до 0.1.13 (PDF-рахунки, логотип), втрачаються під час цього оновлення. Перший запуск після оновлення триває кілька хвилин, бо програма збирається заново. Встановлення на сервері: див. [Оновлення на сервері](docs/self-hosting.md#upgrading) (англійською), спершу зробіть резервну копію.

Якщо `git pull` зупиняється з повідомленням `Your local changes to the following files would be overwritten by merge`, ви вручну змінили файл ErpCore. Виконайте `git stash`, потім знову `git pull`. Вашу зміну відкладено, а не видалено: її показує `git stash list`.

Локальна копія не надсилає листів: посилання з реєстрації, повторного надсилання та відновлення пароля є в журналі. Ця команда виводить найновіше:

```sh
docker compose -f deploy/docker-compose.local.yml logs erpcore-app | awk '/: http.*\/Account\//{link=$NF} END{print link}'
```

Це налаштування лише для локальної перевірки. Воно працює в режимі Development із відомими паролями й пише листи в журнал контейнера.

### Запуск на сервері

Вам також потрібні приблизно 2 ГБ оперативної пам'яті, SMTP-сервер і HTTPS перед застосунком (зворотний проксі).

1. Створіть файл налаштувань:

   ```sh
   cp .env.example .env
   ```

2. Відредагуйте `.env`. Використовуйте в паролях і секретах літери та цифри (`openssl rand -hex 32` дає хороший варіант).
   - Паролі: `POSTGRES_PASSWORD`, `ERPCORE_APP_PASSWORD`, `OPENIDDICT_SIGNING_CERT_PASSWORD`, `OPENIDDICT_ENCRYPTION_CERT_PASSWORD`, `DATA_PROTECTION_CERT_PASSWORD`.
   - `BFF_CLIENT_SECRET`: щонайменше 32 випадкові символи.
   - Пошта: `EMAIL_FROM`, `SMTP_HOST`, `SMTP_PORT`, `SMTP_USERNAME`, `SMTP_PASSWORD`.
   - `ERPCORE_PUBLIC_URL`: адреса `https://`, яку відкриватимуть люди.
   - Зворотний проксі: `FORWARDED_KNOWN_PROXY` або `FORWARDED_KNOWN_NETWORK`. Див. [Публічна адреса та зворотний проксі](docs/self-hosting.md#public-url-and-the-reverse-proxy).

3. Створіть два сертифікати сервера токенів і сертифікат, що шифрує ключі сесій:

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

4. На хості Linux передайте користувачеві застосунку (uid 1654) файли сертифікатів і теку для завантажених файлів:

   ```sh
   sudo chown 1654:1654 certs/*.pfx
   sudo chown -R 1654:1654 data/files
   ```

   Після цих команд файли сертифікатів можуть читати лише root і користувач з uid 1654, від імені якого працює застосунок. Кожен файл PFX бере пароль із `.env`: задайте власний пароль до створення файлу, бо пізніша зміна `.env` не змінює пароль файлу. Тримайте `.env` та `certs/` поза резервними копіями, якими ви ділитеся.

5. Зберіть і запустіть:

   ```sh
   docker compose -f deploy/docker-compose.yml --env-file .env up -d --build
   ```

6. Перевірте, що все працює: `curl http://localhost:8080/health` (використайте свій `ERPCORE_PORT`, якщо ви його змінили).
7. Спрямуйте зворотний проксі на цей порт. Відкрийте свою адресу `https://` за шляхом `/Account/SignUp`, створіть компанію й підтвердьте адресу за посиланням, надісланим електронною поштою.

Резервні копії, оновлення й усі налаштування: [docs/self-hosting.md](docs/self-hosting.md).

## Розробка

Потрібні .NET SDK 10.0.400 (див. `global.json`), Node 22 і Docker або локальний PostgreSQL 17. Див. [CONTRIBUTING.md](CONTRIBUTING.md).

## Структура проєкту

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

## Core і плагіни

Цей репозиторій — Core. Комерційні модулі, наприклад пакети відповідності для країн, кероване ШІ та мігратор з 1C, до нього не входять. Вони лежать в окремому приватному репозиторії й завантажуються як плагіни через відкриті контракти в `ErpCore.Contracts`. Core працює без жодного плагіна. Плагін може написати будь-хто: див. [посібник із плагінів](docs/plugin-guide.md).

**Контракти нестабільні до версії 1.0** ([ADR-0006](docs/adr/0006-contracts-unstable-until-1-0.md)). Перебудовуйте плагін для кожного випуску до 1.0. Завантажувач не здатен виявити такий збій.

## Цей репозиторій — дзеркало лише для читання

Код публікується тут із приватного репозиторію, по одному знімку на випуск. Pull request-и тут напряму не зливаються. Див. [CONTRIBUTING.md](CONTRIBUTING.md).

## Документація

- [Архітектура](docs/architecture.md)
- [Самостійне розгортання](docs/self-hosting.md)
- [Посібник із плагінів](docs/plugin-guide.md)
- [Посібник користувача](docs/user/README.md) (азербайджанською й англійською)
- [Стан функцій](docs/status.md) (азербайджанською, з підсумком англійською)
- [Дорожня карта](ROADMAP.md)
- [Журнал змін](CHANGELOG.md)
- [Записи про рішення](docs/adr)

## Безпека

Не повідомляйте про вразливості у відкритих issue. Див. [SECURITY.md](SECURITY.md).

## Кодекс поведінки

Див. [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md).

## Ліцензія

[GNU AGPLv3](LICENSE) з додатковим дозволом для плагінів, що користуються лише відкритими контрактами ([LICENSE-EXCEPTION.md](LICENSE-EXCEPTION.md)). Див. [ADR-0004](docs/adr/0004-open-core-boundary.md).

---

Ця сторінка — переклад [README.md](README.md); у разі розбіжностей чинною є англійська версія.
