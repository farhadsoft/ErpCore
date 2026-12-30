# ErpCore

[English](README.md) · [Azərbaycan](README.az.md) · [Українська](README.uk.md) · **Polski**

[![CI](https://github.com/farhadsoft/ErpCore/actions/workflows/ci.yml/badge.svg)](https://github.com/farhadsoft/ErpCore/actions/workflows/ci.yml) [![Release](https://img.shields.io/github/v/release/farhadsoft/ErpCore)](https://github.com/farhadsoft/ErpCore/releases) [![License: AGPL-3.0 with plugin exception](https://img.shields.io/badge/license-AGPL--3.0%20%2B%20plugin%20exception-blue)](LICENSE)

**ErpCore to otwartoźródłowy, sterowany metadanymi system ERP dla małych i średnich firm, zbudowany na .NET 10, PostgreSQL 17 i React, na licencji AGPL-3.0 z wyjątkiem dla wtyczek.**

<p align="center"><img src="docs/assets/hero.gif" alt="Nagranie ekranu aplikacji webowej ErpCore: od faktury do księgi" width="800"></p>

## Uruchom na swoim komputerze

Potrzebujesz Gita, Dockera z Compose v2 i basha. Certyfikaty ani serwer pocztowy nie są potrzebne.

```sh
git clone https://github.com/farhadsoft/ErpCore.git
cd ErpCore
scripts/local-up.sh --seed
```

Port 8080 musi być wolny. Potem otwórz <http://localhost:8080> w Chrome, Edge lub Firefox. Skrypt buduje obraz ze źródeł, uruchamia go z PostgreSQL i tworzy firmę demo z zmyślonymi danymi. Zaloguj się jako `admin@demo.example.com` z hasłem `Demo!Passw0rd#1`. Wolna jest pierwsza budowa: czas jednego testu i pozostałe konta są w sekcji [Szybki start](#szybki-start).

[Dlaczego ErpCore, w porównaniu z 1C i Odoo](docs/why-erpcore.md)

ErpCore to sterowany metadanymi system ERP dla małych i średnich firm. To modularny monolit w .NET 10 na PostgreSQL 17, z aplikacją webową w React. Najemcy są izolowani zabezpieczeniami wierszowymi PostgreSQL (row-level security), dokumenty mają numerację bez luk, a księga to dziennik podwójnego zapisu, do którego można tylko dopisywać.

**Stan: przed wersją 1.0, w aktywnym rozwoju.** Niektóre funkcje biznesowe działają tylko przez API i nie mają jeszcze ekranu. Kontrakty wtyczek mogą się zmieniać bez ostrzeżenia do wersji 1.0.

## Co działa dziś

**W aplikacji webowej** (języki: angielski i azerski; strony konta idą za językiem przeglądarki). Pełna lista jest w [dzienniku zmian](CHANGELOG.md).

- **Konta i firmy:** rejestracja, potwierdzenie e-maila, logowanie, reset hasła, przyjęcie zaproszenia, przełączanie firm. Ekran użytkowników i ról pozwala zapraszać osoby, ponownie wysyłać lub cofać zaproszenia, zmieniać role członka i go wyłączać. Pracownika bez e-maila można dodać z nazwą użytkownika i pierwszym hasłem.
- **Katalogi:** klienci, dostawcy (adresy, kontakty), towary z grupami, jednostki miary i magazyny. Listy mają wyszukiwanie i pobieranie w CSV/XLSX. Towary i klientów można wczytać z pliku.
- **Sprzedaż:** zamówienia, faktury (z zamówienia lub od zera), księgowanie, PDF, cenniki i ustalanie cen (także z pliku), zwroty (noty kredytowe) ze zwrotem pieniędzy oraz oznaczanie wersji roboczej do usunięcia.
- **Pieniądze:** przyjmowanie wpłat (także całego długu klienta), potwierdzenia płatności i suma dnia, kasa i przesunięcia pieniędzy, wydatki, płatności dla dostawców i to, co jesteśmy im winni, pieniądze i należności na start. Płatności dla dostawców, zobowiązania wobec nich i stare długi są tylko dla firmy, która nie płaci VAT; stare długi klientów tylko w Azerbejdżanie i na Ukrainie.
- **Magazyn:** przyjęcie towaru, wydanie towaru, przesunięcie między magazynami, inwentaryzacja i stany początkowe (także z pliku; tylko w Azerbejdżanie i na Ukrainie).
- **Księga:** zapisy dziennika z zaksięgowanych dokumentów, zestawienie obrotów i sald, plan kont, karta konta i lista błędów księgowania.
- **Raporty:** pulpit, sprzedaż, stany magazynowe i należności, z eksportem do CSV/XLSX. Także sprzedaż i dochód według towarów, ruchy magazynowe i różnice w przesunięciach.
- **Ustawienia:** dane firmy i logo, formaty numerów i dat, stawki VAT, ujemne stany, dziennik audytu z eksportem.
- **Studio:** własne pola dla klientów, dostawców i towarów, z podglądem, zastosowaniem i wycofaniem.
- **Menu według roli:** członek widzi tylko to, na co pozwalają jego uprawnienia. Serwer sprawdza każde wywołanie niezależnie od menu.
- **Wyszukiwanie** wśród klientów, dostawców, towarów i zaksięgowanych dokumentów sprzedaży.

Ekrany, których jeszcze nie ma, nie są pokazywane w menu.

**Tylko przez API:**

- Usuwanie zamówienia sprzedaży.
- Wysyłanie zaksięgowanej faktury e-mailem.
- Dodawanie kodów kreskowych do towarów.
- Storno dziennika i przypisanie ról kont księgi.
- Ponowienie jednego nieudanego księgowania (ekran ponawia wszystkie naraz).
- Kończenie otwartych sesji członka firmy.
- Reguła automatycznych kodów towarów i magazynów.

**Jeszcze nie do użycia:**

- Asystent konfiguracji z AI. Jest wyłączony, dopóki operator nie skonfiguruje dostawcy modelu; zob. [przewodnik](docs/ai-configurator.md).
- Punkt końcowy MCP (`/mcp`): ma jedno narzędzie, które wymienia role firmy.
- Moduły Rules i Importing: na razie tylko szkielet.
- Dokumenty zakupu, zamówienia u dostawców i zwroty do dostawców; dowody kasowe, rachunki bankowe i wyciągi bankowe.

Plany kont są dołączone dla Azerbejdżanu, Niemiec (SKR03), Polski i Ukrainy, a także szablony branżowe dla handlu detalicznego i usług. To pliki danych. Nie są deklaracją zgodności z prawem ani przepisami podatkowymi żadnego kraju.

ErpCore nie nalicza, nie księguje ani nie drukuje odsetek żadnego rodzaju ([ADR-0007](docs/adr/0007-no-riba.md)).

## Zrzuty ekranu

Klienci, produkty i dokumenty na zrzutach są zmyślone. Każdy zrzut dopasowuje się do jasnego lub ciemnego motywu; wybierz go, by zobaczyć plik 2x.

<a href="docs/assets/screenshots/ui-v1-sales-journal-pl-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-sales-journal-pl-dark.png 1x, docs/assets/screenshots/ui-v1-sales-journal-pl-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-sales-journal-pl-light.png 1x, docs/assets/screenshots/ui-v1-sales-journal-pl-light@2x.png 2x">
    <img alt="Dziennik sprzedaży z listą zaksięgowanych faktur i wersji roboczych oraz ich sumami" src="docs/assets/screenshots/ui-v1-sales-journal-pl-light.png">
  </picture>
</a>

<a href="docs/assets/screenshots/ui-v1-invoice-form-pl-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-invoice-form-pl-dark.png 1x, docs/assets/screenshots/ui-v1-invoice-form-pl-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-invoice-form-pl-light.png 1x, docs/assets/screenshots/ui-v1-invoice-form-pl-light@2x.png 2x">
    <img alt="Robocza faktura sprzedaży z dwiema pozycjami produktów, VAT i sumami" src="docs/assets/screenshots/ui-v1-invoice-form-pl-light.png">
  </picture>
</a>

<a href="docs/assets/screenshots/ui-v1-home-pl-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-home-pl-dark.png 1x, docs/assets/screenshots/ui-v1-home-pl-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-home-pl-light.png 1x, docs/assets/screenshots/ui-v1-home-pl-light@2x.png 2x">
    <img alt="Strona główna ze wszystkimi sekcjami, ich funkcjami i najczęściej używanymi" src="docs/assets/screenshots/ui-v1-home-pl-light.png">
  </picture>
</a>

<a href="docs/assets/screenshots/ui-v1-stock-pl-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-stock-pl-dark.png 1x, docs/assets/screenshots/ui-v1-stock-pl-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-stock-pl-light.png 1x, docs/assets/screenshots/ui-v1-stock-pl-light@2x.png 2x">
    <img alt="Raport stanów magazynowych według magazynu i produktu, z ilościami, wartościami oraz eksportem do CSV i XLSX" src="docs/assets/screenshots/ui-v1-stock-pl-light.png">
  </picture>
</a>

<a href="docs/assets/screenshots/ui-v1-product-card-pl-light@2x.png">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/ui-v1-product-card-pl-dark.png 1x, docs/assets/screenshots/ui-v1-product-card-pl-dark@2x.png 2x">
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/screenshots/ui-v1-product-card-pl-light.png 1x, docs/assets/screenshots/ui-v1-product-card-pl-light@2x.png 2x">
    <img alt="Karta produktu z polami i ceną obowiązującą w każdym cenniku" src="docs/assets/screenshots/ui-v1-product-card-pl-light.png">
  </picture>
</a>

### Więcej ekranów

Obok każdego leżą plik jasny i ciemny (`-light`, `-dark` oraz `@2x`); Studio ma na razie tylko jasny. Strony logowania, rejestracji i resetu hasła są po azerbejdżańsku i angielsku (`ui-v1-account-*`).

- [Członkowie firmy i ich role, z oczekującymi zaproszeniami](docs/assets/screenshots/ui-v1-members-pl-light@2x.png)
- [Dziennik audytu przefiltrowany po typie rekordu, ze zmienionymi polami jednego wpisu](docs/assets/screenshots/ui-v1-audit-log-pl-light@2x.png)
- [Ustawienia firmy: nazwa, numer podatkowy i dane kontaktowe](docs/assets/screenshots/ui-v1-settings-pl-light@2x.png)
- [Kluczowe wskaźniki: sprzedaż, należności i magazyn w jednym rzucie oka](docs/assets/screenshots/ui-v1-key-figures-pl-light@2x.png)
- [Katalog klientów z grupami i listą rekordów](docs/assets/screenshots/ui-v1-catalog-list-pl-light@2x.png)
- [Karta klienta z limitem kredytowym, adresami i osobami kontaktowymi](docs/assets/screenshots/ui-v1-partner-card-pl-light@2x.png)
- [Dziennik, w którym nie ma jeszcze dokumentów, z podpowiedzią pierwszej akcji](docs/assets/screenshots/ui-v1-empty-state-pl-light@2x.png)
- [Studio, czyli miejsce, w którym konfiguruje się encję klienta](docs/assets/screenshots/ui-v1-studio-pl-light@2x.png)

### Logo

<img alt="Logo ErpCore na jasnym tle" src="docs/assets/screenshots/ui-v1-logo-light.png" width="360"> <img alt="Logo ErpCore na ciemnym tle" src="docs/assets/screenshots/ui-v1-logo-dark.png" width="360">

## Szybki start

Potrzebujesz Gita, Dockera z Compose v2 i basha; instalacja na serwerze wymaga też OpenSSL do utworzenia certyfikatów. To około pięciu minut Twojej własnej pracy. Pierwsza budowa trwa dłużej: 13 minut w jednym teście bez pamięci podręcznej budowania (Docker Desktop, 8 procesorów, 8 GB pamięci, obrazy bazowe już pobrane).

### Wypróbuj na swoim komputerze, z danymi demo

Certyfikaty ani serwer pocztowy nie są potrzebne. Uruchom to w folderze swojego klona:

```sh
scripts/local-up.sh --seed
```

Skrypt buduje obraz, uruchamia go z PostgreSQL i tworzy firmę demo (Niemcy, EUR). Port 8080 musi być wolny. Otwórz <http://localhost:8080> w Chrome, Edge lub Firefox. Safari nie działa z tą lokalną konfiguracją.

Aby utworzyć firmę demo z Azerbejdżanu, Ukrainy lub Polski, dodaj przy pierwszym uruchomieniu `--locale az`, `uk` lub `pl`:

```sh
scripts/local-up.sh --seed --locale az
```

Jeśli firma demo już istnieje, dodaj też `--reset`. Usuwa on lokalną bazę danych.

| Konto | Rola |
|---|---|
| `admin@demo.example.com` | administrator firmy |
| `sales@demo.example.com` | Sprzedaż |

Hasło do obu: `Demo!Passw0rd#1`.

Faktury demo są datowane do 75 dni wstecz. Na początku miesiąca przesuń wcześniej datę „Od” w raporcie sprzedaży, aby je zobaczyć.

```sh
scripts/local-down.sh        # stop
scripts/local-down.sh -v     # stop and delete the database and the files
```

#### Nowa wersja

Uruchom w folderze swojego klona:

```sh
git pull
scripts/local-up.sh
```

Dane w bazie zostają: program sam aktualizuje bazę. Pliki utworzone przed 0.1.13 (faktury PDF, logo) przepadają przy tej aktualizacji. Pierwszy start po aktualizacji trwa kilka minut, bo program jest budowany od nowa. Instalacja na serwerze: zob. [Aktualizacja na serwerze](docs/self-hosting.md#upgrading) (po angielsku), najpierw zrób kopię zapasową.

Jeśli `git pull` przerywa komunikatem `Your local changes to the following files would be overwritten by merge`, zmieniono ręcznie plik ErpCore. Uruchom `git stash`, a potem ponownie `git pull`. Zmiana zostaje odłożona, nie usunięta: pokazuje ją `git stash list`.

Lokalna kopia nie wysyła e-maili: link z rejestracji, ponownej wysyłki i z odzyskiwania hasła jest w logu. To polecenie wypisuje najnowszy:

```sh
docker compose -f deploy/docker-compose.local.yml logs erpcore-app | awk '/: http.*\/Account\//{link=$NF} END{print link}'
```

Ta konfiguracja służy tylko do lokalnych prób. Działa w trybie Development ze znanymi hasłami i zapisuje e-maile w logu kontenera.

### Uruchom na serwerze

Potrzebujesz też około 2 GB pamięci RAM, serwera SMTP i HTTPS przed aplikacją (reverse proxy).

1. Utwórz plik ustawień:

   ```sh
   cp .env.example .env
   ```

2. Zmień `.env`. W hasłach i sekretach używaj liter i cyfr (`openssl rand -hex 32` daje dobry ciąg).
   - Hasła: `POSTGRES_PASSWORD`, `ERPCORE_APP_PASSWORD`, `OPENIDDICT_SIGNING_CERT_PASSWORD`, `OPENIDDICT_ENCRYPTION_CERT_PASSWORD`, `DATA_PROTECTION_CERT_PASSWORD`.
   - `BFF_CLIENT_SECRET`: co najmniej 32 losowe znaki.
   - Poczta: `EMAIL_FROM`, `SMTP_HOST`, `SMTP_PORT`, `SMTP_USERNAME`, `SMTP_PASSWORD`.
   - `ERPCORE_PUBLIC_URL`: adres `https://`, który będą otwierać ludzie.
   - Reverse proxy: `FORWARDED_KNOWN_PROXY` lub `FORWARDED_KNOWN_NETWORK`. Zob. [Publiczny adres i reverse proxy](docs/self-hosting.md#public-url-and-the-reverse-proxy).

3. Utwórz dwa certyfikaty serwera tokenów i certyfikat szyfrujący klucze sesji:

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

4. Na hoście z Linuksem przekaż użytkownikowi aplikacji (uid 1654) pliki certyfikatów i folder na przesłane pliki:

   ```sh
   sudo chown 1654:1654 certs/*.pfx
   sudo chown -R 1654:1654 data/files
   ```

   Po tych poleceniach pliki certyfikatów mogą odczytać tylko root i użytkownik o uid 1654, z którego uprawnieniami działa aplikacja. Każdy plik PFX bierze hasło z `.env`: ustaw własne, zanim utworzysz plik, bo późniejsza zmiana `.env` nie zmienia hasła pliku. Trzymaj `.env` oraz `certs/` poza kopiami zapasowymi, które współdzielisz.

5. Zbuduj i uruchom:

   ```sh
   docker compose -f deploy/docker-compose.yml --env-file .env up -d --build
   ```

6. Sprawdź, czy działa poprawnie: `curl http://localhost:8080/health` (użyj swojego `ERPCORE_PORT`, jeśli go zmieniono).
7. Skieruj reverse proxy na ten port. Otwórz swój adres `https://` pod ścieżką `/Account/SignUp`, utwórz firmę i potwierdź adres linkiem z e-maila.

Kopie zapasowe, aktualizacje i wszystkie ustawienia: [docs/self-hosting.md](docs/self-hosting.md).

## Praca nad kodem

Potrzebujesz .NET SDK 10.0.400 (zob. `global.json`), Node 22 oraz Dockera lub lokalnego PostgreSQL 17. Zob. [CONTRIBUTING.md](CONTRIBUTING.md).

## Układ projektu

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

## Core i wtyczki

To repozytorium to Core. Moduły komercyjne, na przykład pakiety zgodności dla krajów, zarządzane AI i migrator z 1C, nie wchodzą w jego skład. Leżą w osobnym, prywatnym repozytorium i ładują się jako wtyczki przez publiczne kontrakty w `ErpCore.Contracts`. Core działa bez żadnej wtyczki. Wtyczkę może napisać każdy: zob. [przewodnik po wtyczkach](docs/plugin-guide.md).

**Kontrakty są niestabilne do wersji 1.0** ([ADR-0006](docs/adr/0006-contracts-unstable-until-1-0.md)). Przebuduj wtyczkę przy każdym wydaniu przed 1.0. Loader nie potrafi wykryć takiego błędu.

## To repozytorium jest lustrem tylko do odczytu

Kod jest tu publikowany z prywatnego repozytorium, jedna migawka na wydanie. Pull requesty nie są tu scalane bezpośrednio. Zob. [CONTRIBUTING.md](CONTRIBUTING.md).

## Dokumentacja

- [Architektura](docs/architecture.md)
- [Samodzielny hosting](docs/self-hosting.md)
- [Przewodnik po wtyczkach](docs/plugin-guide.md)
- [Przewodnik użytkownika](docs/user/README.md) (po azersku i angielsku)
- [Stan funkcji](docs/status.md) (po azersku, z podsumowaniem po angielsku)
- [Plan rozwoju](ROADMAP.md)
- [Dziennik zmian](CHANGELOG.md)
- [Zapisy decyzji](docs/adr)

## Bezpieczeństwo

Nie zgłaszaj luk w publicznych issue. Zob. [SECURITY.md](SECURITY.md).

## Kodeks postępowania

Zob. [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md).

## Licencja

[GNU AGPLv3](LICENSE) z dodatkowym zezwoleniem dla wtyczek, które używają tylko publicznych kontraktów ([LICENSE-EXCEPTION.md](LICENSE-EXCEPTION.md)). Zob. [ADR-0004](docs/adr/0004-open-core-boundary.md).

---

Ta strona jest tłumaczeniem [README.md](README.md); w razie różnic obowiązuje wersja angielska.
