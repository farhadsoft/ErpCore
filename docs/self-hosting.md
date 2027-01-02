# Self-hosting ErpCore

Before you enter real data, read [Before you enter real data](user/en/before-real-data.md) ([Azərbaycanca](user/az/before-real-data.md)).

## Requirements

- A Linux host with about 2 GB RAM (the compose file caps the app at 768 MB and PostgreSQL at 512 MB).
- Git, bash, OpenSSL, Docker and Docker Compose v2.
- An SMTP server (see [Email](#email)).
- HTTPS in front of the app, through a reverse proxy (see [Public URL and the reverse proxy](#public-url-and-the-reverse-proxy)).

To try ErpCore on your own computer with demo data first, run `scripts/local-up.sh --seed`. It needs no certificates and no mail server. It is for local testing only. Port 8080 must be free.

## On Windows

This is for trying ErpCore on a Windows PC with demo data. A server install needs a Linux host (see Requirements).

**What was tried:** a first user followed these instructions on Windows without this part. The start failed with `failed to connect to the docker API at npipe:////./pipe/dockerDesktopLinuxEngine`, because Docker Desktop was not running. A second try (the owner's report) hit the WSL case in step 2, then it ran. 16 GB of memory with other heavy programs open is tight for the first build: close them first. On 26 December 2026 the owner ran the whole path on Windows and it worked.

1. Install Docker Desktop and start it. Wait until it says "Engine running". While it does not, `scripts/local-up.sh` stops and says `local-up: Docker is not running`.
2. Install Git for Windows and open **Git Bash** from the Start menu. Run the next commands there. `scripts/local-up.sh` is a bash script. In PowerShell the word `bash` may start WSL (a separate Linux) instead of Git Bash. If Docker does not answer there, the script stops and says `local-up: this is the Linux bash of WSL and Docker does not answer in it`. If you stay in PowerShell, call Git Bash by its full path: `& "C:\Program Files\Git\bin\bash.exe" scripts/local-up.sh --seed --locale az`.
3. Clone the code and start it:

   ```sh
   git clone https://github.com/farhadsoft/ErpCore.git
   cd ErpCore
   scripts/local-up.sh --seed --locale az
   ```

4. Open <http://localhost:8080> in Chrome, Edge or Firefox. A local copy sends no email: the link from sign-up, "resend" and "forgot password" is in the log. This command prints the newest one:

   ```sh
   docker compose -f deploy/docker-compose.local.yml logs erpcore-app | awk '/: http.*\/Account\//{link=$NF} END{print link}'
   ```
5. To get a new version later, run in Git Bash, in the ErpCore folder:

   ```sh
   git pull
   scripts/local-up.sh
   ```

   If `git pull` refuses because you changed files by hand, run `git stash`, then `git pull` again. The data in the database stays. Files made before 0.1.13 (invoice PDFs, logo) are lost at this update. This is for the local trial only: a server installation has [its own steps](#upgrading).

## Quick start

Before you start, check that the tools are there and that Docker starts when the server reboots (the containers use `restart: unless-stopped`):

```sh
git --version; openssl version; docker compose version
sudo systemctl enable --now docker     # on a systemd host
```

Get the code with `git clone https://github.com/farhadsoft/ErpCore.git erpcore && cd erpcore`. Keep this folder: it holds your settings (`.env`), certificates (`certs/`) and uploaded files (`data/files/`). Run every command from its root.

1. Create the settings file:

   ```sh
   cp .env.example .env
   ```

2. Edit `.env`. Use letters and digits in passwords and secrets (`openssl rand -hex 32` gives a good one). Set every value in the [preflight table](#preflight-before-docker-compose-up).
3. Create the three certificates in `certs/`. See [OpenIddict certificates](#openiddict-certificates) and [Data Protection keys](#data-protection-keys). Load `.env` first, so the commands get the passwords:

   ```sh
   set -a; . ./.env; set +a
   ```

   These values stay in the shell and override `.env` in later `docker compose` commands. If you edit `.env` afterwards, open a new shell.

4. Let the app's user write to `data/files/`:

   ```sh
   sudo chown -R 1654:1654 data/files
   ```

   The container runs as the non-root user `app` (`deploy/docker/Dockerfile`), which has user id 1654 in Microsoft's .NET images. The compose file mounts `./data/files` from the host, and the app stores uploaded files and issued documents there.

5. Build and start:

   ```sh
   APP_BUILD_ID=$(git rev-parse --short HEAD) docker compose -f deploy/docker-compose.yml --env-file .env up -d --build
   ```

6. Check that it is healthy: `curl http://localhost:8080/health` (use your `ERPCORE_PORT` if you changed it). The app needs a few seconds to start. If the connection is reset, try again.
   If it does not answer, look at the containers and the app's log:

   ```sh
   docker compose -f deploy/docker-compose.yml --env-file .env ps
   docker compose -f deploy/docker-compose.yml --env-file .env logs --tail=100 erpcore-app
   ```

7. Point your reverse proxy at that port. Open your `https://` address at `/Account/SignUp`, create your company, and confirm the address with the link sent by email.

The app listens on `http://localhost:${ERPCORE_PORT:-8080}`. Health endpoints: `/health`, `/alive`. OpenAPI: `/openapi/v1.json`.

> **`/mcp` requires a bearer token.** MCP clients authenticate through the device/authorization-code flow of the token server; the browser session is not accepted. `/openapi/v1.json` is open in Development and needs a token in production.

### Where you need sudo

The app runs as user id 1654, not as you. It writes to `data/files/`, and it reads the certificate files in `certs/`, which only that user and root can read. So these steps need `sudo`:

| Step | Command |
|---|---|
| [Quick start](#quick-start), step 3 ([OpenIddict certificates](#openiddict-certificates) and [Data Protection keys](#data-protection-keys)) | `sudo chown 1654:1654` on each PFX file |
| [Quick start](#quick-start), step 4 | `sudo chown -R 1654:1654 data/files` |
| [Backup](#backup) and [Restore](#restore) | none: `scripts/backup.sh` and `scripts/restore.sh` pack and unpack through a helper container. Only the by-hand steps need `sudo tar ...` and `sudo chown` |

Outside file ownership, `sudo` is also used once for `systemctl enable --now docker`, and to edit `/etc/docker/daemon.json` if you set up log rotation. The `docker compose` commands on this page are written without `sudo`: run them as a user who may use Docker, or add `sudo` yourself. If a command starts with `APP_BUILD_ID=...`, put `sudo` in front of it (`sudo APP_BUILD_ID=... docker compose ...`): between the variable and `docker`, `sudo` drops the variable. Do not run `git` with `sudo`.

### An error in the logs of a first install

A first install writes these errors to the log. They are harmless and do not stop ErpCore.

- **`relation "public.__ef_history_identity" does not exist`**, and the same for every other module. Each module keeps its own list of applied migrations in `public.__ef_history_<module>`. On an empty database the table is not there yet when it is first read.

Check the result, not these lines: `erpcore-migrate` must exit with code 0 and `/health` must answer. Any other error is worth reading.

The shipped connection strings end with `GSS Encryption Mode=Disable`, because ErpCore signs in to PostgreSQL with a password. A connection string of your own without it prints two harmless `libgssapi_krb5.so.2` lines at start; add the keyword to remove them.

## Preflight: before docker compose up

Every row is checked at startup. A missing certificate prints one line to stderr and exits with code 1; fix the setting and start again.

| In `.env` | Configuration key | What fails without it |
|---|---|---|
| `POSTGRES_PASSWORD` | `ConnectionStrings__erpcore_migrations` (compose, `erpcore-migrate` only) | migrations cannot connect as the owner; `erpcore-migrate` exits 1 and the app is not started |
| `ERPCORE_APP_PASSWORD` | `ConnectionStrings__erpcore` (compose) | the app cannot connect as `erpcore_app`; the init script sets this password only on an empty data volume |
| `certs/signing.pfx` and `OPENIDDICT_SIGNING_CERT_PASSWORD` | `Identity:SigningCertificate:Path` and `:Password` (compose) | `OpenIddict signing certificate not found at /certs/signing.pfx — see docs/self-hosting.md#openiddict-certificates`, exit 1 |
| `certs/encryption.pfx` and `OPENIDDICT_ENCRYPTION_CERT_PASSWORD` | `Identity:EncryptionCertificate:Path` and `:Password` (compose) | the same error for the encryption certificate, exit 1 |
| `certs/dataprotection.pfx` and `DATA_PROTECTION_CERT_PASSWORD` | `DataProtection:Certificate:Path` and `:Password` (compose) | `Data Protection certificate (DataProtection:Certificate:Path) not found at /certs/dataprotection.pfx — see docs/self-hosting.md#data-protection-keys`, exit 1; with the setting unset, `DataProtection:Certificate:Path is required outside Development — see docs/self-hosting.md#data-protection-keys` |
| `ERPCORE_PUBLIC_URL` | `Identity:PublicOrigin` (compose) | startup exits 1 unless it is an origin: scheme, host and optional port, no path |
| `BFF_CLIENT_SECRET` | `Identity:Bff:ClientSecret` (compose) | the host refuses to start outside Development (`BffAuthentication.cs` checks it at startup, `OpenIddictClientSeeder.cs` seeds the client); the code checks only that it is not empty or blank, so use 32 or more random characters yourself |
| `SMTP_HOST` | `Email:Smtp:Host` (compose) | the host refuses to start outside Development |
| `EMAIL_FROM` | `Email:From` (compose) | required whenever `Email:Smtp:Host` is set |

The certificate *paths* are fixed in `deploy/docker-compose.yml` (`/certs/signing.pfx`, `/certs/encryption.pfx`, `/certs/dataprotection.pfx`); the files themselves live in `./certs` on the host. Generate them as described under [OpenIddict certificates](#openiddict-certificates) and [Data Protection keys](#data-protection-keys).

**Check the server's clock; the app does not.** ErpCore takes every "today" from it. Run `date -u` on the server and compare the answer with a second source, such as a phone (the answer is in UTC). A clock that is a day ahead dates documents a day ahead, and after it is put right a new invoice or credit note dated before the last posted one of its series is refused (`sales.issue_date_out_of_order`).

## Database roles and connection strings

ErpCore uses PostgreSQL row-level security (RLS) for tenant isolation. Superusers and table owners bypass RLS, so the running application never connects as one. Two roles, two connection strings:

| Role | Setting | Used for |
|---|---|---|
| `erpcore_app` (LOGIN, NOSUPERUSER, NOBYPASSRLS, not a table owner) | `ConnectionStrings__erpcore` | runtime queries; RLS applies |
| `POSTGRES_USER` (owner/superuser) | `ConnectionStrings__erpcore_migrations` | schema migrations only; the running app does not get it |

What each container of `deploy/docker-compose.yml` holds:

| Container | Database passwords it receives | Connects as |
|---|---|---|
| `postgres` | `POSTGRES_PASSWORD` (creates the owner) and `ERPCORE_APP_PASSWORD` (read once by the init script) | it is the server |
| `erpcore-migrate` (one-shot, `--migrate`, then exits) | both: `ConnectionStrings__erpcore_migrations` (owner) and `ConnectionStrings__erpcore` (`erpcore_app`) | the owner, for migrations |
| `erpcore-app` (long-running) | `ConnectionStrings__erpcore` only, as `erpcore_app` | `erpcore_app` (`NOSUPERUSER`, `NOBYPASSRLS`, not a table owner) |

So no role that bypasses row-level security is in the app container's settings, and `POSTGRES_PASSWORD` is not either. The same rule holds for the files: `x-erpcore-environment` is shared by both services and leaves the owner's string out; only `erpcore-migrate` adds it. This is the compose file's own shape (`deploy/docker-compose.yml`, comments at the top and at `erpcore-migrate`). `deploy/docker-compose.local.yml` is for local testing only: it runs as Development and gives the app the owner's string with `Database__MigrateOnStartup: "true"`.

**The app checks this when it starts.** Outside Development, whatever compose file or service you run it with, it prints one line and exits with code 1 when:

- `ConnectionStrings__erpcore_migrations` is set on the app;
- the role in `ConnectionStrings__erpcore` is a superuser or has `BYPASSRLS`, or is a member of a role that does;
- that role owns a table under row-level security or a table in the `ledger` schema, or is a member of the role that does;
- the role cannot be looked at, for example because the password is wrong. A database that is not up yet is waited for, up to a minute.

A setup that runs one container with `Database__MigrateOnStartup: "true"` therefore no longer starts. Run it in two steps: first the image with `--migrate` and both connection strings, which applies the migrations and exits, then the app with `ConnectionStrings__erpcore` alone, signed in as `erpcore_app`.

`deploy/postgres/init/01-roles.sql` creates `erpcore_app` (password from `ERPCORE_APP_PASSWORD`) and the `wolverine` schema (messaging outbox) owned by it. Migrations grant the role access to each table; they never create the role.

> **Warning: the init script runs only when the PostgreSQL data volume is empty.** Changing `ERPCORE_APP_PASSWORD` in `.env` later does not change the role's password. Change it in the database (psql asks for the new password, so it stays out of your shell history) and then in `.env`:
>
> ```sh
> docker compose -f deploy/docker-compose.yml --env-file .env exec postgres \
>   sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -c "\password erpcore_app"'
> ```

## Connection pool

Both connection strings are capped per process by `Database:MaximumPoolSize` (the Npgsql `Maximum Pool Size`): **25** by default, set in `appsettings.json` and `docker-compose.yml` (`Database__MaximumPoolSize`). The app process opens two bounded pools, and the migration step one while it runs:

| Pool | Role | Maximum connections |
|---|---|---|
| EF Core: every module `DbContext` shares one pool, because they all use the same runtime string | `erpcore_app` | 25 |
| Wolverine outbox (its own `NpgsqlDataSource` on the same runtime string) | `erpcore_app` | 25 |
| Migrations (`ConnectionStrings:erpcore_migrations`, the `erpcore-migrate` step only) | owner/superuser | 25 |
| **Total per app process** | | **50** |

PostgreSQL's default `max_connections` is 100, three of them reserved for superusers. 50 for the app, plus up to 25 while migrations run, leaves room for `psql` and the healthcheck; callers queue for a connection instead of taking the server's last slots.

If you raise `max_connections`, raise this with it. With more than one app instance, divide the budget between them: each app process can open 50 connections.

Connect the app straight to PostgreSQL or through a session-mode pooler only. A transaction-mode pooler (PgBouncer `pool_mode = transaction`) and Npgsql `Multiplexing` are unsupported: the company setting and the lock that holds an `Idempotency-Key` live on the server session, so each request needs one session from start to end. The app refuses to start with `Multiplexing=true`.

## OpenIddict certificates

The token server signs and encrypts tokens with two certificates. **Outside `Development` the host refuses to start without them**; the error names the missing setting. Development uses in-memory keys, so tokens there do not survive a restart.

| Setting | Compose value |
|---|---|
| `Identity:SigningCertificate:Path` | `/certs/signing.pfx` |
| `Identity:SigningCertificate:Password` | `${OPENIDDICT_SIGNING_CERT_PASSWORD}` |
| `Identity:EncryptionCertificate:Path` | `/certs/encryption.pfx` |
| `Identity:EncryptionCertificate:Password` | `${OPENIDDICT_ENCRYPTION_CERT_PASSWORD}` |

Generate the PFX files from the repository root, with both passwords exported (`export OPENIDDICT_SIGNING_CERT_PASSWORD=...`):

```sh
mkdir -p certs

openssl req -x509 -newkey rsa:2048 -sha256 -days 730 -nodes -subj "/CN=ErpCore signing" \
  -addext "keyUsage=critical,digitalSignature" -keyout signing.key -out signing.crt
openssl pkcs12 -export -inkey signing.key -in signing.crt -out certs/signing.pfx \
  -passout pass:"$OPENIDDICT_SIGNING_CERT_PASSWORD"

openssl req -x509 -newkey rsa:2048 -sha256 -days 730 -nodes -subj "/CN=ErpCore encryption" \
  -addext "keyUsage=critical,keyEncipherment" -keyout encryption.key -out encryption.crt
openssl pkcs12 -export -inkey encryption.key -in encryption.crt -out certs/encryption.pfx \
  -passout pass:"$OPENIDDICT_ENCRYPTION_CERT_PASSWORD"

chmod 600 certs/signing.pfx certs/encryption.pfx && sudo chown 1654:1654 certs/signing.pfx certs/encryption.pfx     # on a Linux host: the container runs as the non-root user `app`, user id 1654
rm signing.key signing.crt encryption.key encryption.crt
```

Run `chmod` before `chown`: once the files belong to user id 1654, you can no longer change their mode without `sudo`. After these commands only root and user id 1654 can read the files. Each PFX takes its password from `.env`: set your own before you create the file, because changing `.env` later does not change the file's password. Keep `.env` and `certs/` out of backups you share. `sudo chown` is for a Linux host only: on Docker Desktop (macOS), run only the `chmod 600` part.

On Linux, check the result. Each file should show `600 1654:1654`:

```sh
stat -c '%a %u:%g %n' certs/*.pfx
```

- To replace a PFX file later, remove it first (you cannot overwrite it, but `certs/` is yours), then write the new one and set its mode and owner again.
- On an existing install whose files are still readable by everyone, run `chmod 600 certs/*.pfx`, then `sudo chown 1654:1654 certs/*.pfx`, restart the app and check `/health`.
- Keep `certs/*.pfx` across upgrades. Replacing them invalidates every issued token, so clients must sign in again.
- Back the PFX files up together with the database: restoring one without the other invalidates the tokens stored in it.
- `certs/` is ignored by git and excluded from the Docker build context; it is mounted read-only at `/certs`.

## Email

ErpCore emails account messages: the sign-up confirmation link, password reset and company invitations. **Outside `Development` the host refuses to start without an SMTP server**; the error names the missing setting.

| Setting | Compose variable | Meaning |
|---|---|---|
| `Email:From` | `EMAIL_FROM` | sender address; required whenever a host is set |
| `Email:Smtp:Host` | `SMTP_HOST` | SMTP server; required outside Development |
| `Email:Smtp:Port` | `SMTP_PORT` (default `587`) | submission port |
| `Email:Smtp:Username`, `Email:Smtp:Password` | `SMTP_USERNAME`, `SMTP_PASSWORD` | login; leave empty for an unauthenticated relay |
| `Email:Smtp:EnableSsl` | `SMTP_ENABLE_SSL` (default `true`) | STARTTLS on the connection; `false` only for a trusted local relay |

The confirmation link, the password reset and the "you already have an account" message are sent after the page has answered. If the mail server refuses one or does not answer within a minute, the page does not show it: the application log does (`was not sent`), and the person asks for the link again. An invitation is sent while the administrator waits, and a failure shows on their page.

The transport is `System.Net.Mail.SmtpClient`: STARTTLS on port 587, not implicit TLS on 465. In `Development` without a host, the messages (and the confirmation links in them) are written to the log instead of being sent.

## Invitations

| Setting | Default | Meaning |
|---|---|---|
| `Identity:Invitations:ExpiryDays` | `14` | days an invitation stays acceptable, 1 to 30; sending it again starts the count anew |
| `Identity:Invitations:DefaultTimeZone` | `Asia/Baku` | the IANA time zone the invitation email and the invitations page state the expiry in |
| `Identity:Invitations:PerCompanyPerDay` | `50` | different addresses one company may send invitations to in a rolling 24 hours, 1 to 10000; it counts addresses, not emails |
| `Identity:Invitations:RecipientCooldownMinutes` | `60` | minutes before one company may email the same address again, 1 to 10080 |

All are checked at startup: a value out of range, an unknown zone or a Windows zone id (`Azerbaijan Standard Time`) stops the host.
A send over either limit is refused with `429` and the code `identity.invitation_rate_limited`; nothing is emailed or changed.
The two limits work together: `PerCompanyPerDay` caps how many different addresses a company invites in a day, and
`RecipientCooldownMinutes` caps how often each of them is emailed. Both are measured from the expiry, so after lowering
`ExpiryDays` invitations sent earlier can count for up to the difference in days longer; after raising it they count for less.
As environment variables they are `Identity__Invitations__ExpiryDays`, `Identity__Invitations__DefaultTimeZone`,
`Identity__Invitations__PerCompanyPerDay` and `Identity__Invitations__RecipientCooldownMinutes`, added to the app's `environment` in
the compose file.

## Workers without an email address

An administrator with the member permission creates a worker under Members: a name, a user name and roles. The worker signs in as
`name@123456`, where the digits are the company's sign-in code, made with the first worker. The name alone is enough on an
installation with one company, or in a browser where that worker or a colleague has signed in before (a cookie holds the code, nothing
secret; the sign-in page has a link to forget it).

The first password is shown once, works for seven days and gives no session: the worker sets their own at once. A forgotten password
is replaced by an administrator, which ends that worker's sessions. Such an account holds no role that manages the company or its
members.

The sign-in page allows `RateLimiting:SignIn:PermitLimit` requests (default 30) a minute from one address. Five wrong passwords for
one name from one address, or twenty for one name, lock it for fifteen minutes.

## Closing public sign-up

`Identity:SignUp:Enabled` (default `true`) decides whether anyone may create a company at `/Account/SignUp`. Set it to `false`
once your companies exist: with the shipped compose file, `SIGNUP_ENABLED=false` in `.env` (`Identity__SignUp__Enabled=false` there
works too); elsewhere, the environment variable `Identity__SignUp__Enabled=false`. Write `true` or `false` only, under either name; with the compose file an empty value (`SIGNUP_ENABLED=`) counts as not set and leaves sign-up open, so write `false` to close it. The page then says the server takes no new company accounts, a posted
form is refused with `403` without creating or emailing anything, and the sign-in page no longer links to it. Existing companies,
invitations and the demo seeder are unaffected. Create your first company before closing it.

## Public URL and the reverse proxy

`Identity:PublicOrigin` (`ERPCORE_PUBLIC_URL`) is the origin browsers use, **including the scheme**: it is the token issuer, the base of every redirect and of the links in emails. A wrong value shows up as a login that bounces back to the sign-in page, or as links pointing at `localhost`.

Behind a reverse proxy, name the proxy so the app can trust what it says:

| Setting | Compose variable | Meaning |
|---|---|---|
| `ForwardedHeaders:KnownProxies` | `FORWARDED_KNOWN_PROXY` | the proxy's IP address |
| `ForwardedHeaders:KnownNetworks` | `FORWARDED_KNOWN_NETWORK` | a CIDR network, e.g. `172.16.0.0/12` for a Docker bridge |
| `Identity:Bff:BackchannelBaseUrl` | set in the compose file | where the host calls the token server itself (`http://localhost:8080` inside the container) |

An unlisted proxy means `X-Forwarded-For` is ignored: every client then looks like the proxy, the per-address rate limits share one bucket, and the app sees `http` where the browser used `https`. The proxy must send `X-Forwarded-For` and `X-Forwarded-Proto`, and terminate TLS itself.

> **Plain http returns an error on the sign-in page.** `GET /Account/Login` answers `500` when the app sees `http`: you opened it without HTTPS, or the proxy is not listed in `FORWARDED_KNOWN_PROXY` or `FORWARDED_KNOWN_NETWORK`, so its `X-Forwarded-Proto: https` is ignored. `/health` stays green, so the check does not show it. Serve the app over HTTPS through the proxy and list the proxy as above.

### Example: nginx on the same server

This is a starting point for the site's `server` block. Use your own host name and certificate files.

```nginx
# The access log keeps the path only (see below). log_format belongs in the http block, which this file is when nginx
# includes it from conf.d or sites-enabled; define it once, also for several sites.
log_format erpcore_path '$remote_addr - $remote_user [$time_local] "$request_method $uri $server_protocol" '
                        '$status $body_bytes_sent "$http_user_agent"';

server {
    listen 443 ssl;
    server_name erp.example.com;
    ssl_certificate     /etc/ssl/erp/fullchain.pem;
    ssl_certificate_key /etc/ssl/erp/privkey.pem;
    client_max_body_size 30m;          # nginx refuses request bodies over 1 MB by default
    proxy_read_timeout 300s;           # nginx stops waiting for an answer after 60 s by default (see below)
    proxy_buffer_size 16k;             # headroom for long sign-in response headers; kept from when the session cookie was large
    proxy_buffers 4 16k;
    access_log /var/log/nginx/erpcore.access.log erpcore_path;   # replaces the default log for this site

    location / {
        proxy_pass http://127.0.0.1:8080;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
    }
}
```

**Long loads.** The screen waits up to five minutes for the load of an opening stock file or of a debt file (customers' or suppliers'). nginx waits 60 seconds for an answer unless told otherwise, then answers `504`, so a longer load ends in an error. The example sets `proxy_read_timeout 300s` for this. If your nginx was set up without that line, add it to the site's `server` block and reload nginx. With another proxy, give it the same wait.

**Keep the query out of the proxy's log.** What people type into search (names, phone numbers, tax ids) and the one-time tokens of e-mail links travel in the query, the part of an address after `?`. nginx's default `combined` format writes it to the access log, and in the `Referer` of the next request. The format above writes `$uri`, the path alone, and no `Referer`. nginx's **error log** has no such setting: a request that fails (the app is down, a timeout) is written there with its whole address, so keep that log as private as your backups and let it rotate out. With another proxy, set the same in its log format.

If the proxy listens on a port other than 443, use `proxy_set_header Host $http_host;`. `$host` leaves the port out, and sign-in then redirects to an address that does not answer.

The app runs in a container, so it sees the proxy as the Docker network's gateway, not as `127.0.0.1`. After the first start, read the network's range and put it in `FORWARDED_KNOWN_NETWORK`, then run `up -d` again:

```sh
docker network inspect deploy_default -f '{{(index .IPAM.Config 0).Subnet}}'
```

The network is called `deploy_default` unless you set your own Compose project name. A second install on the same server needs its own project name (`COMPOSE_PROJECT_NAME`) and its own `GHCR_OWNER`, or it shares the first one's containers, volumes and image tag.

The compose file publishes the port on every network interface, so other machines can reach the app without the proxy. With the proxy on the same server, set `ERPCORE_PORT=127.0.0.1:8080` in `.env` to publish it on the server only; the health check is then `curl http://127.0.0.1:8080/health`.

### Browser security headers

Every response carries `X-Content-Type-Options: nosniff` and `Content-Security-Policy: frame-ancestors 'none'` (no other site can show ErpCore in a frame). Neither needs configuring.

`Strict-Transport-Security` (HSTS) tells a browser to use only HTTPS for this host name for a while. The app sends `Strict-Transport-Security: max-age=31536000` (one year) only when all of these hold:

- the app runs as `Production`: the compose file does not set `ASPNETCORE_ENVIRONMENT`, so the .NET default applies;
- the request reached it over HTTPS: either TLS straight to the app, or a proxy listed in `FORWARDED_KNOWN_PROXY`/`FORWARDED_KNOWN_NETWORK` that sent `X-Forwarded-Proto: https`;
- the host name is not `localhost`, `127.0.0.1` or `[::1]`.

Once a browser has seen it, that browser refuses plain `http://` for the host name until the time runs out, even if you later turn HTTPS off. So:

- get HTTPS working and stable first; if you are not sure, start with `HSTS_MAX_AGE_SECONDS=300` (five minutes) and raise it to `31536000` once all is well;
- list the proxy in `FORWARDED_KNOWN_PROXY`, or the app sees `http` and sends no HSTS;
- have the proxy pass the browser's original host name (nginx: `proxy_set_header Host $host;`), so the loopback rule does not hide it;
- HSTS applies to the host name, every port included, not only the port ErpCore is on;
- send it from one place only: if your proxy already adds `Strict-Transport-Security`, set `HSTS_ENABLED=false` here (or remove it there), so browsers never get two different values.

| Setting | Compose variable | Default | Meaning |
|---|---|---|---|
| `SecurityHeaders:Hsts:Enabled` | `HSTS_ENABLED` | `true` | `false` stops sending HSTS; browsers keep what they already remember |
| `SecurityHeaders:Hsts:MaxAgeSeconds` | `HSTS_MAX_AGE_SECONDS` | `31536000` | seconds a browser remembers the rule; `0` sends `max-age=0`, which makes browsers forget it; a negative value stops the host at startup |

To undo HSTS, keep it enabled with `HSTS_MAX_AGE_SECONDS=0` for a while, so each browser forgets the rule on its next HTTPS visit, and only then set `HSTS_ENABLED=false`.

## Data Protection keys

The keys that protect the session cookie and the email-confirmation, password-reset and invitation links are encrypted with a certificate of their own before they are stored, so a copy of the database (or of the key folder) does not hand them over. **Outside `Development` the host refuses to start without it.** A missing file, a wrong password or a certificate without its private key stops the start with one line that names `DataProtection:Certificate:Path`. Development without the setting keeps the keys unencrypted.

| Setting | Compose value |
|---|---|
| `DataProtection:Certificate:Path` | `/certs/dataprotection.pfx` |
| `DataProtection:Certificate:Password` | `${DATA_PROTECTION_CERT_PASSWORD}` |

It is a separate certificate from the two OpenIddict ones, so replacing one never touches the other. Generate it from the repository root, with the password exported (`export DATA_PROTECTION_CERT_PASSWORD=...`):

```sh
mkdir -p certs

openssl req -x509 -newkey rsa:2048 -sha256 -days 730 -nodes -subj "/CN=ErpCore data protection" \
  -addext "keyUsage=critical,keyEncipherment" -keyout dataprotection.key -out dataprotection.crt
openssl pkcs12 -export -inkey dataprotection.key -in dataprotection.crt -out certs/dataprotection.pfx \
  -passout pass:"$DATA_PROTECTION_CERT_PASSWORD"

chmod 600 certs/dataprotection.pfx && sudo chown 1654:1654 certs/dataprotection.pfx     # on a Linux host: the container runs as the non-root user `app`, user id 1654
rm dataprotection.key dataprotection.crt
```

As with the [OpenIddict certificates](#openiddict-certificates), only root and user id 1654 can read this file afterwards. The file takes its password from `DATA_PROTECTION_CERT_PASSWORD` in `.env`: set your own before you create it, because changing `.env` later does not change the file's password. Keep `.env` and `certs/` out of backups you share. `sudo chown` is for a Linux host only: on Docker Desktop (macOS), run only the `chmod 600` part.

- The PFX must contain the private key: without it, keys written today could not be read after a restart, so the host refuses such a file.
- The certificate's end date does not stop anything: keys encrypted with it are still read after that date. Keep the same file.
- **Losing or replacing the PFX ends every session and makes every link not yet used unreadable**: everyone signs in again and the links are sent again. No business data is lost. This release does not support replacing it with a second certificate side by side.
- Every instance on the same database needs the same PFX.
- At every start outside Development the host counts keys stored **unencrypted** in its ring (an old instance that ran during the upgrade, an old `key-*.xml`, a restored dump the migrator never saw) and, if it finds any, logs one Error: `<n> Data Protection key(s) in identity.data_protection_keys are stored unencrypted and are still accepted; delete them`. The host keeps running and still accepts them. To remove them, run as the migration role `DELETE FROM identity.data_protection_keys WHERE strpos(xml, '<masterKey') > 0 AND strpos(xml, '<encryptedSecret') = 0;` (with `DataProtection:KeysPath`: delete the `key-*.xml` files that contain `<masterKey`), then restart ALL instances that use this database, not only one: each instance keeps the key ring in memory, so one that was not restarted keeps accepting the deleted key, and may keep issuing cookies the others cannot read. Sessions and links protected by those keys end.

## The host's OpenID Connect client

The host is a backend-for-frontend: it signs in against the token server and keeps the tokens in an HttpOnly cookie, so the browser never holds one. Its client is seeded at every start from `Identity:Bff:ClientSecret` (`BFF_CLIENT_SECRET`; the code only refuses an empty or blank value and does not check its length, so use 32 or more random characters). The token server stores only the hash of the secret; changing it and restarting is enough, and every existing session ends.

## Session keys

The keys that protect the session cookie and the one-time email tokens live in `identity.data_protection_keys`, in the same database, under the application name `ErpCore`, each one encrypted with the [Data Protection certificate](#data-protection-keys). A restart keeps every session, a second instance with the same PFX accepts a cookie the first one issued, and the links already sent keep working. The database alone no longer restores them: a restored database needs the same `certs/dataprotection.pfx` and its password, or everyone signs in again.

If you prefer files, set `DataProtection:KeysPath` (for example `/data/keys` with `../data/keys` mounted there) and the key ring is written to that folder instead, encrypted with the same certificate; it must then be writable by the container user and backed up together with the database.

### Signed-in sessions

The browser's session cookie is small: it names a random session id and holds no token. The session itself, with the refresh token, is a row in `identity.bff_sessions`, encrypted with the key ring above under a key that also needs the session id, which only the browser has. The row is keyed by the SHA-256 of the id, never the id. Signing out deletes the row, so a copied cookie stops working on its next request; a session is refused 8 hours after its last renewal, or once its company's session lifetime from the password has passed (24 hours by default, 1 to 720 set by a company administrator; activity does not extend it), and its row deleted, and an hourly sweep removes the rest. After the lifetime the host session ends and the sign-in page asks for the password again: the lifetime counts from the moment the password was typed, and neither a visit to an account page nor a sign-in that needed no password moves it (GH #727). Signing in and switching company each start a new session id, and a user keeps at most 20 sessions: a new one ends the oldest. A row that cannot be decrypted (for example after the key ring was replaced by mistake) signs nobody in but is kept until it expires, so restoring the right key ring brings the sessions back; the log then says so at most once a minute. The same holds for a row whose `user_id` or `tenant_id` no longer matches its ticket (edited in the database): no session, row kept, one warning a minute. A session's user and company are written once, when it starts; a renewal never changes them. Disabling a member, or ending their sessions from the member API, deletes their rows in that company at once; a password reset deletes all of the user's rows and revokes their tokens.

Every request that carries the cookie reads one row, static files included; with the database down, signed-in browsers get 500 (a generic problem, no detail) and signed-out ones are not affected. The log categories `OpenIddict.Server` and `Microsoft.AspNetCore.DataProtection` stay at `Information` or above whatever `Logging` says, because below it they write tokens, email addresses and the raw session id; a stricter level (`Warning`, `Error`) still applies.

The key ring is encrypted with the Data Protection certificate (see [Data Protection keys](#data-protection-keys)), so a database backup alone opens no session. A backup together with `certs/` and `.env` does: keep them apart and as safe as each other. The sessions table is part of every backup.

## Migrations

In `docker-compose.yml` the one-shot service `erpcore-migrate` applies migrations and exits (exit code 0 on success, 1 on failure). `erpcore-app` starts only after it succeeded. Only `erpcore-migrate` gets `ConnectionStrings__erpcore_migrations`. To run the migrations by hand:

```sh
docker compose -f deploy/docker-compose.yml --env-file .env run --rm erpcore-migrate
```

`Database:MigrateOnStartup` is `false` by default and works only in Development: it needs the owner's connection string in the app process, and outside Development the app refuses to start with that string. Use the `--migrate` step.

The role in `ConnectionStrings__erpcore_migrations` must be a superuser or hold `BYPASSRLS`, and the migrator checks it before applying anything: a role that row-level security filters is refused with `migrations require a role that bypasses row-level security`. The permission grants (`INSERT … SELECT … FROM identity.tenant_roles`, which is `FORCE RLS`) would otherwise read no company, insert nothing, and report success, leaving existing companies without the new module's permissions. The compose file's `${POSTGRES_USER}` is the image's bootstrap superuser, so it passes; a least-privilege role needs `BYPASSRLS` explicitly. It also needs a superuser or `CREATEROLE`: the migrations create the cluster roles `erpcore_audit_maintainer` and `erpcore_idempotency_sweeper`. Both are `NOLOGIN` and `NOBYPASSRLS`; the second one owns the functions that delete expired idempotency keys, which the app calls every hour.

### Journal day totals

The upgrade that adds the day totals of the journal fills them from the entries that are there; posting waits until it is done. Going
back to an older version without restoring a backup is not supported. If it happened and somebody posted with the older version, those
entries are missing from the totals and `/health` says so after you upgrade again (`ledger_totals`). Make the totals again from the
journal, with the app stopped:

```sh
docker compose -f deploy/docker-compose.yml --env-file .env stop erpcore-app
docker compose -f deploy/docker-compose.yml --env-file .env run --rm erpcore-migrate --rebuild-ledger-totals
docker compose -f deploy/docker-compose.yml --env-file .env start erpcore-app
```

The command changes only the totals, never the journal, and exits with 0 on success and 1 on failure. The app is stopped
because a posting that waits more than about two minutes for the command is parked with the failed messages. The start has the
comparison made again after two minutes instead of the next night. If the difference comes back
without an older version having run, report it as a bug.

### A database owner that is not a superuser

The compose file runs migrations as `${POSTGRES_USER}`, the image's superuser, and needs nothing from this section. The audit and
idempotency-sweep migrations hand database functions to the NOLOGIN roles `erpcore_audit_maintainer` and `erpcore_idempotency_sweeper` (cluster-wide, created
once). On PostgreSQL 16 and later, a migration role that is not a superuser needs:

- `LOGIN`, `BYPASSRLS` (above) and ownership of the database;
- `erpcore_app` created beforehand, as `deploy/postgres/init/01-roles.sql` does;
- for each of the two roles, one of:
  - `CREATEROLE`, with the role not yet in the cluster: the migration creates it and so holds `ADMIN` on it; it takes `SET` on the
    role only inside its own transaction and drops it before commit;
  - `SET` on a role a superuser created, granted once:
    `GRANT erpcore_audit_maintainer, erpcore_idempotency_sweeper TO <owner> WITH SET TRUE, INHERIT FALSE;` (`INHERIT` is not needed).

The migration checks the result itself: it fails, and nothing of it stays, unless the role owns its functions, `PUBLIC` cannot
execute them, `erpcore_app` can execute only the key sweeps, and the migration role holds its own `EXECUTE` grant on the four
audit entry points (`erase_subject`, `erase_global_subject`, `purge_before`, `erase_network_before`). A role
that can neither `SET` nor grant a custodian role stops with `the migration role … can neither SET ROLE … nor grant it` and a
hint with the `GRANT` above. Each migration runs in its own transaction, so the modules before it stay migrated and the failed one
leaves nothing behind: grant as the hint says and migrate again; the run continues from the failed migration. The app does not
start while a migration fails.

## Money in advance on customer orders

Up to version 0.1.10 this was off unless `Payments:Advances:Enabled` was on. After 0.1.10 the setting is gone and does nothing:
every company that is not a VAT payer, and whose chart has an account for `customer_advances`, can take money on a customer order
before its invoice. Remove the setting if you had set it. There is still no printed receipt for this money.

## Sending documents and managed PostgreSQL

`Sales:Send:PerTenantPerHour` (default 20) and `Sales:Send:GlobalDailyCap` (default 500) cap invoice email. The per-tenant cap is
counted through row-level security; the instance-wide daily cap reads `sales.instance_sends_since(timestamptz)`, a `SECURITY DEFINER`
function owned by the migration role, because the app role sees only its own company's rows. `EXECUTE` is revoked from
`PUBLIC` and granted to `erpcore_app` alone.

The function sees every company only because its owner bypasses row-level security. The migration role must therefore be a superuser
or hold `BYPASSRLS`; RDS, Cloud SQL, Azure Database and Supabase do that for the user that runs migrations. A provider that runs
migrations as an ordinary table owner makes the call succeed while it returns only the current company's rows: the global cap then
silently degrades to a per-company cap, with no error, and the test suite cannot catch it because the test database migrates as a
superuser. After `--migrate`, verify it once two companies have sent that day:

```sql
SELECT sales.instance_sends_since(now() - interval '1 day');
```

The result must exceed either company's own count. If it does not, the owner lacks `BYPASSRLS`: grant it. The other way is to count per
tenant through the RLS-scoped table, which needs a code change and makes the instance cap a per-company cap.

Managed services run migrations as a user that is not a superuser. Besides `BYPASSRLS`, that user needs, for
`erpcore_audit_maintainer` and `erpcore_idempotency_sweeper`, `CREATEROLE` (when the roles do not exist yet) or `SET` on them:
see [A database owner that is not a superuser](#a-database-owner-that-is-not-a-superuser). Whether `INHERIT` is granted does not
matter; the migration fails with the `GRANT` to run if neither is there.

## Failed background messages

Documents post to the ledger through the message outbox, not inside the request that posted them: the invoice is saved, its outbox
row commits with it, and a background listener writes the journal entry. A message that cannot be delivered is retried briefly and
then parked in `wolverine.wolverine_dead_letters`, a table with no company of its own, so draining it is the instance operator's job.

- `GET /health` degrades (`Degraded`, still HTTP 200) while that table holds a row, or while a posted document has no journal entry.
  The body is JSON, and both checks carry their count in `checks[].data.count`:

  ```bash
  curl -fsS http://localhost:8080/health
  ```

  ```json
  {
    "status": "Degraded",
    "checks": [
      { "name": "self", "status": "Healthy" },
      { "name": "postgres", "status": "Healthy" },
      { "name": "dead_letters", "status": "Degraded",
        "description": "1 message(s) are parked in wolverine.wolverine_dead_letters",
        "data": { "count": 1 } },
      { "name": "unposted_documents", "status": "Healthy",
        "data": { "count": 0 } },
      { "name": "ledger_totals", "status": "Healthy",
        "data": { "count": 0 } },
      { "name": "stock_balances", "status": "Healthy",
        "data": { "count": 0 } },
      { "name": "stock_books", "status": "Healthy",
        "data": { "count": 0 } }
    ]
  }
  ```

  Alert on **`erpcore_dead_letters > 0`**. The gauge reaches a collector only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set (the same
  endpoint that receives traces); without it the metric stays in-process and `/health` is the only place the count appears.
- `unposted_documents` finds what the first count cannot: a document whose message was lost, not parked. Once a minute the app compares
  what each company recorded with its journal. It counts every document that has no entry 15 minutes after it was recorded, refused
  postings included, over all companies together and without naming one. Alert on **`erpcore_unposted_documents > 0`**; the gauge is
  `-1` until the first run after a start is done. The check is also `Degraded` when a run failed or none finished for 5 minutes.
  - Which documents they are: the company's accountant sees them on **Reports > Posting failures**, the refused ones in the first list
    and the others under **Documents without a journal entry** ([reports](user/en/reports.md#documents-without-a-journal-entry)).
  - Stock counts posted before counts were written to the journal are left out. So a company with no count in its journal yet is not
    warned about a missing count.
- `ledger_totals` compares the day totals of each company's journal with the journal itself, two minutes after a start and every night at
  01:00 UTC. The count is the number of companies whose totals differ. It is also `Degraded` when the comparison itself failed;
  the log says why. The journal is always right. The trial balance and the comparison
  with the books in the till list and in the reports read the totals only while the company's last comparison found no difference;
  after a difference, a failure or a start they read the journal, which takes longer. A fault that arises during the day can show
  until the next comparison. The log names the company, and one line per run says how many companies were read and how long it took. The usual cause is an older version that ran for a while on the upgraded
  database: [make the totals again](#journal-day-totals).
- `stock_balances` compares the kept stock balances of each company with its stock movements, quantity and value, two minutes after a
  start and every night at 01:00 UTC. The count is the number of companies whose balances differ. It is also `Degraded` when the
  comparison itself failed; the log says why, and a failed comparison runs again an hour later. The stock report reads the balances only for a company whose last comparison was clean, and
  adds up the movements for any other, so its figures stay right and it only takes longer. The log names the company: tell the developers.
- `stock_books` looks for the journal entry of every stock movement each company ever had, three minutes after a start and every night at
  01:00 UTC. The count is the number of companies with a movement that has no entry; what is less than a quarter of an hour old, refused
  postings and stock counts are left out (`unposted_documents` watches the counts). It is also `Degraded` when a company could not be checked. In both cases it runs again an hour
  later. The comparison with the books under the stock report asks only about what is new, and only for a company whose last full check
  found nothing missing; for any other, and in the first minutes after a start, it asks about everything, which takes longer. The log
  names the company and one line per run says how long it took. Look at `unposted_documents` and at **Reports > Posting failures** first.
- Each parked message logs an `Error` with its message id and the exception's type and stack frames. A business refusal is not parked: it lands in
  `ledger.posting_failures`, the accountant sees it on **Reports > Posting failures**, fixes the chart and chooses **Retry all** there.
  It is one request for all rows, the oldest first. nginx cuts a request off after 60 seconds by default: with thousands of open rows,
  raise `proxy_read_timeout`, because every call begins again with the oldest rows still open.
- To drain the queue, replay with the `wolverine` CLI against the runtime connection string (see the Wolverine "dead letter queue"
  guide); every handler is idempotent per `(source_type, source_event_id)`, so a replay cannot post twice.

## Volumes and limits

| Path | Purpose |
|---|---|
| volume `pgdata` | PostgreSQL data |
| `./plugins` (mounted read-only at `/plugins`) | plugins, one subfolder per plugin: `plugins/<name>/<name>.dll`. An empty folder is fine. |
| `./data/files` (mounted at `/data/files`) | uploaded files and issued documents (`Storage__Path`). On Linux it must be writable by user id 1654, see [Quick start](#quick-start) |
| `./certs` (mounted read-only at `/certs`) | the three PFX files: OpenIddict signing and encryption, and Data Protection |

Data Protection keys are rows in `identity.data_protection_keys`, not files, unless `DataProtection:KeysPath` is set.

Other settings in `.env` (`.env.example`, `deploy/docker-compose.yml`):

| Variable | Default | Meaning |
|---|---|---|
| `GHCR_OWNER` | empty (`farhadsoft`) | owner in the image name `ghcr.io/<owner>/erpcore:latest`; `up -d --build` builds the image locally under that name |
| `APP_BUILD_ID` | `local` | build id shown by `/api/build`; pass `APP_BUILD_ID=$(git rev-parse --short HEAD)` when building so an open browser tab notices a new version |
| `METADATA_MAX_CUSTOM_FIELDS` | `200` | custom fields on one entity, per company |
| `METADATA_MAX_CUSTOM_ENTITIES` | `50` | a company's own entities |
| `METADATA_MAX_OVERLAY_BYTES` | `262144` | size of one overlay in bytes |

Paths in the compose file are relative to `deploy/`, so they point to the repo-root `plugins/` and `data/files/`. `mem_limit`: app 768m, PostgreSQL 512m (`shared_buffers=128MB`).

`random_page_cost=1.1` tells PostgreSQL that the database lies on a solid-state disk; with its own default of 4 the search is slower in a company with much data. If your disk turns, take the setting out. If you keep your own compose file, add `-c random_page_cost=1.1` to the `command` of its `postgres` service.

PostgreSQL gets 256 MB of shared memory (`shm_size`) in place of Docker's 64 MB, which is too little for the large reports of a company with much data: they answered an error, and the database log said `could not resize shared memory segment`. **If your installation already runs,** [back up](#backup), follow [Upgrading](#upgrading): it takes the new `deploy/docker-compose.yml` (`git pull`), builds the new version, starts it and checks its health. The database container is created anew; its data stays in the `pgdata` volume. If you keep your own compose file, add `shm_size: 256mb` to its `postgres` service.

The development compose file (`deploy/docker-compose.dev.yml`) starts PostgreSQL only and publishes it on `127.0.0.1:5432`, so other machines cannot reach it.

## Large reports

A report or a download builds its rows in memory (the downloads of the invoice list and of the customer payments are the exception: they are written row by row, through a temporary file), and several at once could use up the app's memory and stop the app for everybody. So the app makes **one of them at a time for the whole installation**: the reports, the trial balance while it cannot use the [day totals](#journal-day-totals), what the company owes its suppliers, the lists of money that are read whole (expenses, transfers and the owner's money for more than a month, advances still held, old debts, and customer or supplier payments asked for without pages) and every CSV or XLSX download of a list. What a cashier reads during a sale does not wait: the payments of one day, one invoice's payments, one customer's old debts and the shop's own expenses. Expenses, transfers and the owner's money do not wait when `from` and `to` are at most 31 days apart. A page of customer or supplier payments does not wait either; the journal screens ask for them in pages. The others wait for their turn in the order they came: at most 8 wait, at most 3 of them from one company, and no longer than 30 seconds. A request that finds no place, or whose turn does not come, is answered `503` `app.report_busy` with `Retry-After`; the page says that another large report is running and offers to try again. A report that needs more memory than the app has is answered `503` `app.report_too_large`: choose a shorter period or add a filter. The limit on waiting does not protect from one single report of that size: the app usually refuses it as said, but the .NET runtime can still end the process while its memory is full, and Docker then starts the app again. A large answer is kept in a temporary file inside the app container while it is sent. The home page figures do not wait for any of these. They have a line of their own: one calculation at a time, and people of one company with the same rights who open the page at the same moment share one. A company can have 8 different ones (other dates or rights) running or waiting; one more is answered `503` `app.report_busy` with `Retry-After`. Three comparisons take the same one turn, company by company and at most 5 minutes for each: the [day totals](#journal-day-totals) with the journal (`ledger_totals` in `/health`), the stock balances with the stock movements (`stock_balances`) and the stock movements with the journal (`stock_books`). They run two minutes after the app starts (the last one three minutes), at 01:00 UTC and, while a company could not be compared, every hour; the last one every hour also while something is missing. A report asked for at that moment waits for the company being compared, and is answered `app.report_busy` when that takes longer than the wait.

To change the limits, add to the `erpcore-app` service's `environment` in `deploy/docker-compose.yml`:

| Variable | Default | Meaning |
|---|---|---|
| `HeavyReads__Waiting` | `8` | requests that may wait for their turn |
| `HeavyReads__WaitingPerCompany` | `3` | how many of those one company may hold |
| `HeavyReads__WaitSeconds` | `30` | how long a request waits before it is refused |

## Invoice previews and copies without tax numbers

The issued PDF of an invoice is drawn once and stored. The preview of a draft and the copy without tax numbers are drawn on every request, so the app draws **one of them at a time for the whole installation** and limits how many a company may ask for. An issued invoice does not wait in this line: at most one of these papers is drawn in front of it. A request over a limit is answered `429` with `Retry-After`: `sales.print_rate_limited` (the company's minute is used up) or `sales.print_busy` (no place to wait, or no turn in time). The counters live in the memory of each app instance.

To change the limits, add to the `erpcore-app` service's `environment` in `deploy/docker-compose.yml`:

| Variable | Default | Meaning |
|---|---|---|
| `Sales__Print__PerCompanyPerMinute` | `60` | previews and copies without tax numbers one company may ask for in a minute |
| `Sales__Print__Waiting` | `16` | requests that may wait for their turn |
| `Sales__Print__WaitingPerCompany` | `6` | how many of those one company may hold |
| `Sales__Print__WaitSeconds` | `10` | how long a request waits before it is refused |

## AI assistant

The assistant is off until you configure a model provider. Settings, a local Ollama example and what leaves the server: [AI configuration assistant](ai-configurator.md).

## AI assistant limits

`POST /api/ai/configuration/proposals` is limited per signed-in user (one proposal in flight, `Ai__Limits__ProposalsPerUserPerHour`, default 10 per rolling hour), per company (`Ai__Limits__ProposalsPerCompanyPerDay`, default 60 per rolling day) and for all companies of the instance together (`Ai__Limits__ProposalsPerInstancePerDay`, default 500 per rolling day). A slot counts whatever the outcome, a refused proposal or a failed provider call included.

**Known limit:** these counters live in the memory of each app instance (`ProposalLimiter`). They reset when the app restarts, and they are not shared between replicas: with two instances behind a load balancer a user, a company or the whole installation gets up to twice the allowance. Run one app instance, or lower the limits by the number of instances, if the provider bill must stay within the configured numbers. Without a configured provider the answer is `ai.not_configured`. Those requests use up the allowance too: the eleventh in an hour from one user answers `429 ai.rate_limited`.

## Licence files in the image

The application image carries `LICENSE`, `LICENSE-EXCEPTION.md` and `THIRD-PARTY-NOTICES.md` in `/app` (`deploy/docker/Dockerfile`). The notices file lists the third-party fonts and packages that ship. It has not been reviewed by a lawyer.

## Optional Redis

HybridCache uses a distributed cache only when a Redis connection string is set, e.g. `ConnectionStrings__redis=redis:6379` in the app's environment. Redis is not part of the compose file.

## What leaves the installation

ErpCore has no telemetry, error reporting, update or licence check, analytics, external fonts or scripts; the installation never contacts us or any ErpCore-run server on its own. It sends data to a third party only where your administrator has set one up: a mail server (`SMTP_HOST`, required), and optionally a log collector (`OTEL_EXPORTER_OTLP_ENDPOINT`) or an AI model provider (`Ai:Provider`), both off until set.

What an installation sends to a third party, and who chooses the destination:

| What | Setting | Default | What is sent |
|---|---|---|---|
| Mail server | `SMTP_HOST` (`Email:Smtp:Host`) | Required outside Development | Account mails: the recipient and the one-time link. Details in [Email](#email). Code: `src/Kernel/ErpCore.Infrastructure/Email/SmtpEmailTransport.cs`. |
| Log collector | `OTEL_EXPORTER_OTLP_ENDPOINT` | Off until set | Filtered traces, redacted log records and metrics. They carry route templates, message types and ids, so they identify the installation. The metrics name the hosts the app calls. Details in [What erasure and retention do not reach](#what-erasure-and-retention-do-not-reach), item "Application logs". Code: `src/Host/ErpCore.ServiceDefaults/Extensions.cs`. |
| AI model provider | `Ai:Provider` | Off until set | The system prompt, entity definitions, labels and the masked instruction. Records are not sent. Details in [AI configuration assistant](ai-configurator.md#what-leaves-the-server). Code: `src/Modules/Ai/ErpCore.Modules.Ai/Infrastructure/InstanceChatClientSource.cs`. |
| Redis | `ConnectionStrings:redis` | Off until set | Cache entries go to your own Redis server. See [Optional Redis](#optional-redis). Code: `src/Kernel/ErpCore.Infrastructure/Caching/CachingExtensions.cs`. |

In every row the destination is the server your administrator names. It is never ours.

**Operator actions that contact a registry.** `docker compose pull`, and `docker compose up` when an image is missing, fetch `ghcr.io/.../erpcore:latest` from GitHub's container registry and `postgres:17` from Docker Hub (`deploy/docker-compose.yml`). Those registries see the IP address of the machine that runs the command. This is something the operator does, not the running app. Nothing pulls images by itself: the compose file has no auto-update service.

**How this was checked.** This was checked by reading the code and the configuration, not by a network capture. Nothing was run with egress blocked.

## Backup

A full backup is more than the database. Keep these together, from the same moment:

| What | Where |
|---|---|
| Database (also holds the session keys, encrypted, and the signed-in sessions, see [Session keys](#session-keys); treat it as a credential) | volume `pgdata`, saved with `pg_dump` |
| Uploaded files and issued documents | `data/files/` |
| Certificates | `certs/` |
| Settings and passwords | `.env` |
| Plugins, if you installed any | `plugins/` |
| Version of ErpCore | `git rev-parse HEAD` |

One command takes all of it, from the clone that holds `.env`, as a user who may use `docker` (no `sudo`):

```sh
scripts/backup.sh                 # writes ~/erpcore-backup/<date and time>/
scripts/backup.sh --out <folder>  # a folder of your choice; it must not exist yet
```

It stops `erpcore-app` for the dump, so the database and the files match (PostgreSQL stays up), and starts it again however the script ends, also when the dump fails. A failed backup leaves no folder behind. The folder (mode `700`, every file `600`) holds `erpcore.dump` (`pg_dump -Fc`), `files.tar.gz` (`data/files` and `plugins`), `secrets.tar.gz` (`certs` and `.env`), `counts.txt` (row counts of five tables), `version.txt` and `install.txt` (the host name and folder it was taken from). The script prints sizes and seconds, never a secret value, and exits non-zero on any failure.

Measured once, on a test server with a small demo company (2 companies, 3 invoices): 3 seconds in all, with a dump of 299 KB, files of 35 KB and secrets of 8 KB. A real database takes longer: time yours before you rely on a number.

**A database backup is a credential.** It holds every user's password hash, every company's data and the encrypted session keys; `secrets.tar.gz` holds the certificates that decrypt those keys and sign tokens, and the database passwords. Whoever has both can read sessions and forge links. Keep `secrets.tar.gz` where a reader of the dump cannot reach it: in a separate store (a password manager or vault, another machine), or encrypted before it leaves the server (for example `gpg --symmetric "$B/secrets.tar.gz"`, then delete the unencrypted file).

**Old backups are removed.** After a good backup the script cleans `~/erpcore-backup` and prints each folder it removes. It keeps every backup of the last 7 days that have one, then the newest of each of 4 weeks and of 12 months. A day, week or month without a backup does not count, so a server that stopped backing up keeps what it had. Nothing is removed when the backup failed, or with `--out`. Only complete backups that the script made for this installation (`install.txt`) are ever removed: folders from an earlier version of ErpCore, made by hand, copied from a server with another host name or made by a second installation stay until you delete them. After a change of host name, the backups made before it stay too. To keep one for longer, for example the one from before an update, move it out of `~/erpcore-backup`. Copies on other machines are yours to clean.

Back up every day, and before every update. A daily `cron` entry such as `15 2 * * * cd /srv/erpcore && scripts/backup.sh` is an example only: not run. Copy each folder to another machine, encrypted: a backup on the same disk is lost with the disk.

<details>
<summary>By hand, with <code>sudo</code> and <code>tar</code> (not run: the script above is the tested path)</summary>

Stop the app while you copy, so the database and the files match. PostgreSQL stays up. Run as a user who may use `sudo` and `docker`:

```sh
B=$HOME/erpcore-backup/$(date +%Y-%m-%d-%H%M)
dc() { docker compose -f deploy/docker-compose.yml --env-file .env "$@"; }

(
  umask 077          # new files are readable by you only; applies only inside ( )
  mkdir -p "$B"
  dc stop erpcore-app
  dc exec -T postgres sh -c 'pg_dump -U "$POSTGRES_USER" -Fc "$POSTGRES_DB"' > "$B/erpcore.dump"
  sudo tar -czf "$B/files.tar.gz" data/files plugins
  sudo tar -czf "$B/secrets.tar.gz" certs .env
  sudo chown "$(id -u):$(id -g)" "$B/files.tar.gz" "$B/secrets.tar.gz"
  chmod 600 "$B/files.tar.gz" "$B/secrets.tar.gz"   # in case sudo ignored the umask
  git rev-parse HEAD > "$B/version.txt"
  dc start erpcore-app
)

dc exec -T postgres pg_restore --list < "$B/erpcore.dump" > /dev/null &&
  tar -tzf "$B/files.tar.gz" > /dev/null && tar -tzf "$B/secrets.tar.gz" > /dev/null && ls -lh "$B"
```

The last command must end without an error, list a dump that is not empty, and show every file as `-rw-------` (yours only): on a shared server a world-readable `secrets.tar.gz` or dump gives the credential to every local user.

</details>

## Restore

Restore onto a new server or an empty database volume, from a clone at the version in the backup's `version.txt` (`git checkout <that commit>`). The script stops, before it changes anything, if the clone is at another version, and it always builds the app from the clone, so a newer image left on the server cannot start on the restored data:

```sh
scripts/restore.sh <backup folder>
```

A restore loses the work entered after the backup, and the numbers come back: invoice numbers issued since the backup are handed out again. Keep the PDFs of those invoices and tell the buyers.

If your clone has no `.env` yet, the script takes it from the backup, as it does `certs/`, `data/files/` and `plugins/`. In order it: unpacks the files and gives `data/files` to the app's user; builds the app from this clone (before the database is touched); starts PostgreSQL; creates the roles `erpcore_audit_maintainer` and `erpcore_idempotency_sweeper` (they belong to the whole server, so the dump does not carry them); runs `pg_restore --clean --if-exists --exit-on-error`; empties `identity.bff_sessions`, so a session signed out after the backup cannot come back; starts the app; waits for `/health`; and compares the five row counts with `counts.txt`. It prints the seconds of every step and exits non-zero on any failure or difference. The build takes a few minutes on a small server.

It refuses a folder that already holds `.env`, `certs`, `data/files` or `plugins`, and a database that already holds tables. To restore into your own folder, stop the app and empty the database (`docker compose -f deploy/docker-compose.yml --env-file .env down -v`, which **deletes the database**, so copy a fresh backup somewhere safe first), then run:

```sh
scripts/restore.sh <backup folder> --set-aside
```

`--set-aside` renames what is there to `.env.before-restore-<time>`, `certs.before-restore-<time>` and so on; nothing is overwritten or deleted. These copies hold secrets: delete them when you no longer need them. `--force` does the same with the files and also replaces the database: use it only on a throwaway project, never on a real installation.

**Behind a reverse proxy, check the network range after a restore.** `down -v` also removes the Docker network, and Docker can give the new one another range. A new server has its own range too. `FORWARDED_KNOWN_NETWORK` in the restored `.env` then still names the old one: the app ignores the proxy's `X-Forwarded-Proto`, **sign-in is refused, and `/health` stays green**. Before anyone works, read the range:

```sh
docker network inspect deploy_default -f '{{(index .IPAM.Config 0).Subnet}}'
```

Put it in `FORWARDED_KNOWN_NETWORK` in `.env`. Then run `up -d` again and sign in:

```sh
docker compose -f deploy/docker-compose.yml --env-file .env up -d
```

If you named the network's gateway in `FORWARDED_KNOWN_PROXY` instead, set that again too. How the range is used: [the nginx example](#example-nginx-on-the-same-server).

Measured once, on a test server, after the volumes, `data/files`, `certs` and `.env` were deleted: 13 seconds for the demo company above (PostgreSQL 3 s, app start 6 s, `/health` 4 s). After the restore the five counts matched, `/health` was green, a sign-in worked (so the certificates came back), an issued invoice opened as a PDF, and `erpcore_app` saw each company's rows only (no company set: no rows). Everyone signs in again, because the sessions are emptied. Skipping the roles step made `pg_restore` stop at the first `OWNER TO erpcore_audit_maintainer`.

`certs/` must stay readable for the app's user (directory mode `755`; each PFX mode `600`, owned by `1654:1654`, see [OpenIddict certificates](#openiddict-certificates)): a `certs/` created with `umask 077` made the migration step stop with `Data Protection certificate ... not found`. The backup keeps the modes and owners it found.

Not run: a restore from a backup made before the Data Protection certificate release (it has no `secrets.tar.gz`, so the script stops at once: use the by-hand steps), a restore onto a different version than the one in `version.txt`, a restore with `--force` onto a real database, and `--set-aside` and the build step on a real server (tested with a stand-in for Docker only).

<details>
<summary>By hand (not run: the script above is the tested path)</summary>

TODO(verify): these steps were written from the compose file, `deploy/postgres/init/01-roles.sql` and the migrations, and have not been run end to end.

1. Get the code and switch to the version of the backup: `git checkout <commit in version.txt>`.
2. Unpack the files, the certificates and `.env` into the clone, then give `data/files/` back to the app's user:

   ```sh
   sudo tar -xzf <backup folder>/files.tar.gz
   sudo tar -xzf <backup folder>/secrets.tar.gz     # decrypt it first if you encrypted it
   sudo chown -R 1654:1654 data/files
   ```

   A backup made before the Data Protection certificate release (GH #7) has no `secrets.tar.gz`, so the second `tar` fails: `certs/` and `.env` are inside `files.tar.gz`, which the first `tar` already unpacked. That backup has no `certs/dataprotection.pfx` either; the version in its `version.txt` does not need one, but from this release on (restored with a newer version, or upgraded later) the host refuses to start without it: add `DATA_PROTECTION_CERT_PASSWORD` to `.env`, create the file as described under [Data Protection keys](#data-protection-keys), and expect everyone to sign in again, because the migration deletes the backup's unencrypted keys.

3. Start PostgreSQL only. On an empty volume it creates the `erpcore_app` role with the password from `.env`:

   ```sh
   dc() { docker compose -f deploy/docker-compose.yml --env-file .env "$@"; }
   dc up -d postgres
   dc logs -f postgres      # wait for "PostgreSQL init process complete", then Ctrl+C
   ```

4. Create the audit role and the idempotency sweep role. They belong to the whole PostgreSQL server, so the dump does not contain them, and the restore needs them:

   ```sh
   dc exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -c "CREATE ROLE erpcore_audit_maintainer NOLOGIN NOSUPERUSER NOBYPASSRLS NOINHERIT NOCREATEDB NOCREATEROLE"'
   dc exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -c "CREATE ROLE erpcore_idempotency_sweeper NOLOGIN NOSUPERUSER NOBYPASSRLS NOINHERIT NOCREATEDB NOCREATEROLE"'
   ```

5. Load the dump:

   ```sh
   dc exec -T postgres sh -c 'pg_restore -U "$POSTGRES_USER" -d "$POSTGRES_DB" --clean --if-exists --exit-on-error' < <backup folder>/erpcore.dump
   ```

6. Empty the restored sessions, so a session that was signed out after the backup cannot come back, then start the app with `APP_BUILD_ID=$(git rev-parse --short HEAD) dc up -d --build`, check `/health`, sign in, and open a recent document and its PDF. Everyone signs in again.

   ```sh
   dc exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -c "DELETE FROM identity.bff_sessions"'
   ```

</details>

## Audit retention and erasure

The audit trail (`audit.entries` per company, `audit.global_entries` for users and companies themselves) is append-only. The one
exception is a set of functions that migrations `AddAuditMaintenance` and `AddAuditNetworkRetention` create, owned by
the role `erpcore_audit_maintainer` (the script calls four of them: `erase_subject`, `erase_global_subject`, `purge_before` and `erase_network_before`): it cannot log in, no role is a member of it, and only the migration role may execute the
functions; `erpcore_app` never can. Run them
through `scripts/audit-maintenance.sh` from the repository root; it calls `psql` in the `postgres` container as `POSTGRES_USER`
(`--compose-file` and `--env-file` reach `docker compose`).

### Erasing a data subject (GDPR art. 17)

The trail already stores personal fields as `[personal]`; erasure removes what other values carry (a name in a note, an email in a
record's custom field, an upper-cased copy). The operator names the identifiers (email, phone, name, tax id: one per line, at least five
characters) in a file readable by its owner only, or on stdin; the script never takes them as arguments.

```sh
printf '%s\n' 'jan.kowalski@example.com' '+48 600 100 200' > subject.txt && chmod 600 subject.txt
scripts/audit-maintenance.sh erase --tenant <company id> --identifiers-file subject.txt          # dry run: counts per entity type
scripts/audit-maintenance.sh erase --tenant <company id> --identifiers-file subject.txt --apply --reason "GDPR request 2026-031"
# every company of the user, then the rows of no company:
scripts/audit-maintenance.sh erase-user --user <user id> --all-companies --identifiers-file subject.txt
```

- A value matches when it contains an identifier as a whole token, ignoring case: `anna@x.pl` does not touch `joanna@x.pl`, but dots,
  underscores, `+` and `-` are boundaries, so it does touch `j.anna@x.pl`. The dry run's counts show this before anything changes.
- A matching value becomes `[erased]`. The row, its company, actor, time, entity, action and field names stay: the maintainer may change
  the `changes` column only, and an erasure stays inside the company it names (row-level security binds it).
- Each applied erasure writes one `AuditErasure` row with the counts, the reason and the database role that ran it, never an identifier;
  a reason that contains one is refused. These rows, and the `AuditRetention` rows of purges and network erasure, can be neither erased nor purged.
- The script hands the identifiers to PostgreSQL as bind parameters, so a failed or cancelled erasure logs a placeholder (`$2`) in its
  `STATEMENT:` line, never a value. Statement logging that records bind values still would: keep `log_statement` at `none` or `ddl`,
  `log_min_duration_statement` and `auto_explain` off, and `log_parameter_max_length_on_error` at 0 while you erase.
- Who may ask for an erasure across every company of a user (`erase-user --all-companies`) is the owner's decision; the script only
  insists the flag is explicit.

### Retention

There is no default period and no default mode; both are a legal decision (they differ between Poland, Germany, Ukraine and
Azerbaijan). `purge` refuses while any of these is unset:

| Variable | Meaning |
|---|---|
| `AUDIT_RETENTION_DAYS` | rows of `audit.entries` older than this many days are due |
| `AUDIT_GLOBAL_RETENTION_DAYS` | rows of `audit.global_entries` older than this many days are due |
| `AUDIT_RETENTION_MODE` | `delete` removes a due row; `blank` keeps it and empties its values |

```sh
AUDIT_RETENTION_DAYS=... AUDIT_GLOBAL_RETENTION_DAYS=... AUDIT_RETENTION_MODE=delete scripts/audit-maintenance.sh purge   # dry run
AUDIT_RETENTION_DAYS=... AUDIT_GLOBAL_RETENTION_DAYS=... AUDIT_RETENTION_MODE=delete \
  scripts/audit-maintenance.sh purge --apply --reason "yearly retention"
```

`--tenant <company id>` narrows a run to one company, for a period per company or per country. A purge works in batches
(`--batch`, default 10 000 rows per table per call) and loops until nothing is due, so it never locks the table; each call writes one
`AuditRetention` row whose correlation id is the run id.

A company under a legal hold is skipped by every purge until it is released:

```sh
scripts/audit-maintenance.sh hold --tenant <company id> --reason "litigation 2026/14"
scripts/audit-maintenance.sh release --tenant <company id>
```

### Network data retention

Security events (session, invitation and company changes) store the client address and the user agent **raw** under the fixed fields
`ip` and `userAgent` in their changes: personal data, not the `[personal]` placeholder of entity properties. `erase-network` blanks
exactly those values to `[erased]` once they are older than the cutoff; the row, its company, actor, time and every other field stay.
The user agent is cut to 256 characters before it is stored. A sign-in refused by the rate limit writes no row, and failed sign-ins for
addresses that have no account write at most one row per client address every `Audit:UnknownLoginDedupeSeconds` (default 300).
The period defaults to 90 days (`AUDIT_NETWORK_RETENTION_DAYS`); `Audit:NetworkDataRetentionDays` in `appsettings.json` documents the
same policy and the two must agree. The application never erases anything itself: the owner runs the script, by hand or on a daily
schedule (see [Scheduling the erasure](#scheduling-the-erasure)).

```sh
scripts/audit-maintenance.sh erase-network                          # dry run: counts per table
scripts/audit-maintenance.sh erase-network --apply --reason "network retention 2026-12"
AUDIT_NETWORK_RETENTION_DAYS=30 scripts/audit-maintenance.sh erase-network --apply --reason "shorter policy"
```

Like a purge, it works in batches (`--batch`, default 10 000 rows per table per call), skips companies on legal hold, and each applied
call writes one `AuditRetention` row (action `NetworkErased`) whose correlation id is the run id. `--tenant <company id>` narrows a run
to one company. A subject erasure (`erase`) also blanks an address or agent when it matches an identifier.

#### Scheduling the erasure

The period only holds if the script runs every day. Schedule it with one cron line; nothing inside the application runs it.

1. **First run by hand.** Run the dry run above, then one `--apply` run, off-peak. A long backlog is erased in batches of 10 000 rows
   per table per call and the script loops until nothing is due, so the first run can take a while; later runs only find one day.
2. **Install the line.** Open `crontab -e` as the account that already runs `docker compose` for this install. That account is in the
   `docker` group, which is root-equivalent on the host: use it and create no new account or secret. The line carries no password;
   compose reads the secrets from `--env-file`. Cron's environment is minimal, so the paths are absolute and `PATH` is set (the paths
   below are examples):

   ```cron
   PATH=/usr/local/bin:/usr/bin:/bin
   30 3 * * * /opt/erpcore/scripts/audit-maintenance.sh erase-network --apply --reason "scheduled network retention" --env-file /opt/erpcore/.env >> "$HOME/erpcore-network-retention.log" 2>&1
   ```

   It runs daily at 03:30 host time for every company; companies on legal hold are skipped as in a manual run.
3. **Changing the period.** The line sets no period, so the script's default (90 days) is the policy. To change it, put
   `AUDIT_NETWORK_RETENTION_DAYS=<days>` in front of the script path in the line, and set `Audit:NetworkDataRetentionDays` in
   `appsettings.json` to the same number so the documented policy stays true.
4. **Seeing that it ran.** Each run appends two lines to the log file:

   ```text
   audit.entries: N row(s) erased before <cutoff> (ip, userAgent), H company(ies) on legal hold skipped
   audit.global_entries: N row(s) erased before <cutoff> (ip, userAgent), H company(ies) on legal hold skipped
   ```

   Every applied call also writes an `AuditRetention` row with action `NetworkErased`, even when nothing was due, so a healthy install
   always has one from the last day. From the repository root:

   ```sh
   docker compose -f deploy/docker-compose.yml --env-file .env exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB"' <<'SQL'
   SELECT occurred_at, correlation_id FROM audit.global_entries
   WHERE entity_type = 'AuditRetention' AND action = 'NetworkErased' ORDER BY occurred_at DESC LIMIT 3;
   SQL
   ```

   The correlation id is the run id, `erase-network-<UTC timestamp>-<pid>`.
5. **Failure and silence.** The redirect keeps no exit code and no cron mail is used, so the query above is the alarm: if the newest
   `NetworkErased` row is older than a day, the schedule did not run or failed; read the log. Cron uses the host's local time, so a
   daylight-saving change can skip or repeat one run a year, which is harmless because a run only erases what is due. Autovacuum
   cleans up the old row versions afterwards.

### What erasure and retention do not reach

- **Dead tuples.** PostgreSQL keeps the old row versions until vacuum. Run `VACUUM audit.entries; VACUUM audit.global_entries;` after an
  erasure (`docker compose -f deploy/docker-compose.yml --env-file .env exec postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -c "VACUUM audit.entries"'`, then the same with `audit.global_entries`).
- **Backups.** A dump taken before the erasure still holds the values until it rotates out (about 12 months in the default folder of
  [`scripts/backup.sh`](#backup); copies kept elsewhere are yours to delete). Folders the script does not clean, such as every backup made before this version, never
  rotate out: delete them by hand. Record the erasure and repeat it after a restore.
- **Idempotency answers.** A remembered response body (`payments`, `sales`, `inventory` `idempotency_keys`) can hold a buyer's data for
  up to 25 hours (24 hours plus the hourly sweep), and no audit row copies it. The sweep runs on the app's own
  `ConnectionStrings__erpcore` connection. Deleting a body earlier would let a retried payment run twice.
- **Business tables.** Accounting records are never deleted or anonymised by these functions: they change `audit.entries` and
  `audit.global_entries` only. A posted invoice or credit note (`sales.invoices`, `sales.invoice_lines`, the buyer snapshot included),
  a payment (`payments.payments`), the journal (`ledger.journal_entries`, `ledger.journal_lines`) and the number series
  (`numbering.number_series`) keep their rows, amounts and numbers byte for byte (test `Erasure_and_purge_never_touch_accounting_records`).
  Anonymising them once their statutory retention period has passed is not built yet. Stored PDFs and `sales.invoice_deliveries` are not
  part of the audit trail either.
- **Application logs.** ErpCore writes its log to the container's stdout (the .NET console logger, no log file), one JSON object per
  line (`Logging:Console:FormatterName` is `erpcore`; `Development` keeps the plain text format). Every request outside `/health` and
  `/alive` writes one line with `time`, `level`, `category` (`ErpCore.Requests`), `eventId`, `message`, `traceId`, `companyId` and
  `userId` (when signed in), `route`, `method`, `status` and `ms`. `route` is the endpoint's template, such as
  `/api/sales/invoices/{id:guid}/post`, or `unmatched`: the path, the query and the ids in them are not logged. Logger scopes are not
  printed. With the shipped levels (`appsettings.json`: `Information`, but `Warning` for `Microsoft.AspNetCore`, `OpenIddict`,
  `System.Net.Http`, EF Core commands and Wolverine) ErpCore's own messages name documents and companies by number and id, never by
  buyer: an invoice sent to its buyer logs its number and id, not the address; a ledger refusal logs the source, event id and company
  id. A message handler's lines carry the trace id of the request that sent the message, and its company and user.
  - **Exceptions** are logged as their type and stack frames (`exceptionType`, `stack`, `inner`), not their message, which can quote
    the value that was refused. For a debugging session set `ERPCORE_LOG_EXCEPTION_MESSAGES=true` in `.env`: messages are then written
    too (`exceptionMessage`), the app logs a `Warning` at start, and `/health` shows `"exceptionMessagesLogged": true` until it is off
    again. A failure at start and a failed `--migrate` keep their message, since nothing else says what went wrong.
  - **Settings that put request or row data back into the log** each log a `Warning` at start (category `ErpCore.Logging`):
    `Microsoft.AspNetCore.Hosting.Diagnostics` (or `Microsoft.AspNetCore`) lowered to `Information`, which writes the whole URL with
    its query, and a connection string that sets `Include Error Detail`, which carries a constraint violation's row values. Do not lower
    `Microsoft.AspNetCore` outside a debugging session.
  - **The trace id** links a request's line, its handlers' lines and the audit rows it wrote (`audit.entries.correlation_id`). It helps
    diagnosis; it is not audit evidence, since a client chooses it with its `traceparent` header. Only that header's trace id is used:
    `tracestate` and `baggage` are never logged.
  - in `Development` only: every email (recipient, subject and body, so the address and the one-time link of a sign-up confirmation,
    a password reset or an invitation) when no SMTP host is set, the request line of every call (`Microsoft.AspNetCore` at
    `Information`: the path and query, with document ids), and the demo seed's two logins.
  - **Traces and log records**, when `OTEL_EXPORTER_OTLP_ENDPOINT` is set (`OTEL_EXPORTER_OTLP_PROTOCOL` is `grpc` by default): the
    request, message and ErpCore spans keep a fixed list of tags (method, route template, status, message type and id); the path, the
    query, the user agent and `tracestate` are removed, and a span that recorded an exception is not sent. The database driver's and the
    HTTP client's spans are not exported. Log records go with the same fields as the console line and without the exception's message.
    The collector keeps them under its own retention.
  - metrics, when `OTEL_EXPORTER_OTLP_ENDPOINT` is set: the `erpcore_dead_letters` and `erpcore_unposted_documents` gauges and the ASP.NET Core, HTTP client and
    runtime meters go to the same collector; they carry counts and durations, not buyer data. The HTTP client meter names the host it
    called.
  - **The database's own log** (the `postgres` container) is server-side only. The compose file starts PostgreSQL with
    `log_error_verbosity=terse` and `log_min_error_statement=panic`, so an error line names the error, not the statement or its values.
  - **The dead-letter table** (`wolverine.wolverine_dead_letters`) holds each parked message's body and its exception text. It stays in
    the database: never paste it into mail, a digest or a support bundle.

  Erasure does not reach any of it; rotation is the only retention. The compose file rotates every service's log (`json-file`,
  `max-size: 10m`, `max-file: 5`, the `x-logging` block); a service you add in an override file needs the same `logging:` block, or
  set `"log-opts": {"max-size": "10m", "max-file": "5"}` in `/etc/docker/daemon.json` (it applies to containers created afterwards:
  `docker compose up -d --force-recreate`). A removed container takes its log with it.

### Who can still bypass it

The design adds no new bypass, and removes none: a superuser or the table owner can `SET ROLE erpcore_audit_maintainer`, run
`ALTER TABLE … DISABLE TRIGGER`, or drop the table, exactly as before. The trail is protected against the application and against
mistakes, not against the database owner; tamper evidence (a hash chain or a write-once sink) is not built yet.

Creating the role needs a superuser or `CREATEROLE` (see [A database owner that is not a superuser](#a-database-owner-that-is-not-a-superuser)).
A non-superuser with `CREATEROLE` receives `ADMIN` on the role it creates and could grant itself membership; check after the
migration that no role can become the maintainer:

```sql
SELECT r.rolname FROM pg_auth_members m JOIN pg_roles r ON r.oid = m.member
WHERE m.roleid = 'erpcore_audit_maintainer'::regrole AND (m.set_option OR m.inherit_option);
-- expect no rows, or only the database owner if you granted it SET as described above
```

Memberships do not show who may run the functions; check that too:

```sql
SELECT p.oid::regprocedure FROM pg_proc p
WHERE p.proowner = 'erpcore_audit_maintainer'::regrole
  AND (has_function_privilege('erpcore_app', p.oid, 'EXECUTE')
       OR p.proacl IS NULL OR EXISTS (SELECT FROM aclexplode(p.proacl) a WHERE a.grantee = 0));   -- expect no rows
```

## Upgrading

1. Read the new entries in `CHANGELOG.md` on GitHub (or after `git pull`, before `build`) and the notes below.
2. Make a [backup](#backup). It records the version you run now.
3. Get the new version, build it while the old one still runs, then switch. If you went back to an older version earlier, run `git checkout main` first.

   ```sh
   git pull
   APP_BUILD_ID=$(git rev-parse --short HEAD) docker compose -f deploy/docker-compose.yml --env-file .env build --pull
   docker compose -f deploy/docker-compose.yml --env-file .env up -d
   ```

4. Compare `.env.example` with your `.env` for new settings.
5. Check `curl http://localhost:8080/health`, the app's log and a sign-in. The app needs a few seconds to start. If the connection is reset, try again.

**If the upgrade fails.** When `erpcore-migrate` fails, `up -d` ends with `service "erpcore-migrate" didn't complete successfully` and **ErpCore is down**: Compose has already removed the old app container and does not start the new one. (Until that command the old version keeps serving, also while the new one is built.) `docker compose -f deploy/docker-compose.yml --env-file .env logs erpcore-migrate` shows the database's error code, not the name of the migration. When ErpCore itself refuses the data (code `P0001`), it also shows the reason in words and what to change. Migrations that ran before the failing one stay applied, so do not start the older version on this database. There are two ways out:

- Forward: fix the cause, or get a release that fixes it, and run the commands of step 3 again. The migrations continue where they stopped.
- Back: see **Going back** below. What people entered after your backup, also while the new version was building, is not in it.

`erpcore-migrate` applies the new version's migrations before the new app container starts. If you run your own compose file, give the owner's `ConnectionStrings__erpcore_migrations` to a one-shot `--migrate` service only, and keep it out of the app service: [the app refuses to start](#database-roles-and-connection-strings) with it. Leave `Database__MigrateOnStartup` unset (`false`) on the app: the shipped compose file never sets it.

**Going back.** The migrations change the database, so do not start an older version on the upgraded database. Restore the backup you made before the upgrade. Work entered after that backup is lost. Invoice numbers issued after the upgrade are handed out again: keep the PDFs of those invoices and tell the buyers.

Run the steps in your ErpCore folder. `<backup folder>` is the folder that `scripts/backup.sh` printed before the upgrade. The restore runs the script of the version you go back to, so first see which one that is. This prints `0` for v0.1.1 and earlier:

```sh
git show "$(cat <backup folder>/version.txt):scripts/restore.sh" | grep -c set-aside
```

**It does not print `0`.** The script stops on a wrong version, builds that version itself and moves your `.env`, `certs/` and `data/files/` aside (see [Restore](#restore)):

```sh
scripts/backup.sh &&                                                   # keeps what was entered after the upgrade
git checkout "$(cat <backup folder>/version.txt)" &&
docker compose -f deploy/docker-compose.yml --env-file .env down -v && # deletes the database
scripts/restore.sh <backup folder> --set-aside
```

**It prints `0` (v0.1.1 and earlier).** That script has no such check and no `--set-aside`, so move the three items aside by hand:

```sh
scripts/backup.sh &&                                                   # keeps what was entered after the upgrade
git checkout "$(cat <backup folder>/version.txt)" &&
test ! -e ../erpcore-after-upgrade && test ! -e data/files.after-upgrade &&
docker compose -f deploy/docker-compose.yml --env-file .env down -v && # deletes the database
mkdir ../erpcore-after-upgrade && mv .env certs ../erpcore-after-upgrade/ &&
echo 'data/files.after-upgrade/' >> .git/info/exclude &&            # keeps git from listing it after the checkout
mv data/files data/files.after-upgrade &&
ERPCORE_UP_ARGS=--build scripts/restore.sh <backup folder>
```

If it stops before the database is deleted, fix that first. Do not go on by hand. If `../erpcore-after-upgrade` or `data/files.after-upgrade` is left from an earlier go-back, the block stops before the database is deleted, without a message: move it away first.

- Do not leave out `ERPCORE_UP_ARGS=--build`. The steps run the restore script of the older version. Without the setting, that script reports success but starts the newer version again on your old data.
- Do not use `--force`. The three items moved aside are what the restore would otherwise refuse to overwrite.
- `../erpcore-after-upgrade` and `data/files.after-upgrade` hold secrets and company files. Do not commit them. Delete them when you no longer need them.

**If your `ERPCORE_PORT` has an address** (for example `127.0.0.1:8080`): the script of v0.1.1 and earlier asks a wrong URL for the health check. After three minutes it stops with `restore: /health on port 127.0.0.1:8080 was not green after 180s`, followed by the application's log lines, even when the application is healthy, and it has not compared the row counts. The data is already restored at that point, so do not run the script again. Check by hand, before anyone starts working. `curl -fsS http://127.0.0.1:8080/health` must succeed (use the address and port from your `ERPCORE_PORT`; `localhost` for `0.0.0.0` or `[::]`). Then compare the row counts; this prints `row counts match`, or the lines that differ:

```sh
docker compose -f deploy/docker-compose.yml --env-file .env exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -At' <<'SQL' | diff <backup folder>/counts.txt - && echo "row counts match"
select 'identity.tenants=' || count(*) from identity.tenants union all
select 'parties.parties=' || count(*) from parties.parties union all
select 'catalog.products=' || count(*) from catalog.products union all
select 'sales.invoices=' || count(*) from sales.invoices union all
select 'ledger.journal_entries=' || count(*) from ledger.journal_entries
SQL
```

Either way, everyone signs in again. Behind a reverse proxy, set the network range again first, or sign-in can be refused: see [Restore](#restore).

### Server-side sessions (GH #6)

The update moves the signed-in session from the cookie to the database (migration `AddHostSessions`, table `identity.bff_sessions`; see [Signed-in sessions](#signed-in-sessions)). Old cookies are not read, so **everyone signs in once after the update**; their old refresh tokens expire on their own. Nothing to configure.

### Session lifetime and ending sessions (GH #6, part 2)

Migration `AddSessionLifetime` adds `identity.tenants.session_lifetime_hours` (default 24, held between 1 and 720 by a check) and, on `identity.bff_sessions`, the sign-in time and the absolute end. Existing sessions count from when they were stored, so one already older than a day ends at its next request. Nothing to configure.

### Sign-in: the session limit counts from the password (GH #727)

After the update a browser types the password once at its next sign-in at the sign-in page. Sessions already signed in end when they would have. Nothing to configure.

### Data Protection certificate (GH #7)

From this release the host encrypts its session and email-link keys with `certs/dataprotection.pfx` and does not start without it.

1. Before the upgrade, add `DATA_PROTECTION_CERT_PASSWORD` to `.env` and create the file as described under [Data Protection keys](#data-protection-keys).
2. Stop the app first (`docker compose -f deploy/docker-compose.yml --env-file .env stop erpcore-app`), then upgrade as above. An old instance that keeps running, with its key ring emptied by the migration, writes a new unencrypted key, and the migration does not run again to delete it.
3. The migration `RetireUnencryptedDataProtectionKeys` deletes the old unencrypted keys from the database. **Everyone signs in once more**, and email-confirmation, password-reset and invitation links that were not used yet must be sent again.
4. With `DataProtection:KeysPath`, the migration does not touch the folder: stop the app, delete the old `key-*.xml` files in it, then start with the certificate.

Older backups still contain the old unencrypted keys; after the upgrade the server accepts nothing protected with them. Treat those backups as credentials and keep them as described under [Backup](#backup).

### Migrations in their own service

From this release only `erpcore-migrate` holds the database owner's connection string; the app runs on `erpcore_app` alone. Earlier
versions gave the owner's password to the app container, so treat it as exposed and change it once the upgrade has finished:

```sh
docker compose -f deploy/docker-compose.yml --env-file .env exec postgres \
  sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -c "\password $POSTGRES_USER"'
```

Then put the new password in `POSTGRES_PASSWORD` in `.env` (the image reads it only when the volume is first created, so `.env` alone
does not change it) and run `docker compose -f deploy/docker-compose.yml --env-file .env up -d`. A managed database: change the
owner's password with the provider and update `ConnectionStrings__erpcore_migrations`.

**Expect a few seconds of errors.** The new value in `.env` changes the settings of the `postgres` container, so `up -d` restarts
PostgreSQL but not the app. While the database is away, `/health` answers `503` and a sign-in answers `500` (seen in an upgrade test).
Do this at a quiet time, then check `/health` and sign in again.

### Key maintenance role

This release adds a second cluster role, `erpcore_idempotency_sweeper` (NOLOGIN), next to `erpcore_audit_maintainer`. The migrations
create it. The compose setup needs nothing. A migration role that is not a superuser needs `CREATEROLE`, or a role that a superuser
created beforehand and granted to it `WITH SET TRUE`, for **both** roles: see
[A database owner that is not a superuser](#a-database-owner-that-is-not-a-superuser).

### Invitations

Invitation links sent before this release no longer work; resend them from the members API
(`POST /api/identity/members/{membershipId}/invitation/resend`). Pending invitations get an expiry of 14 days from the upgrade.

### Audit maintenance

The migration creates the cluster role `erpcore_audit_maintainer` (NOLOGIN), so `ConnectionStrings__erpcore_migrations` needs a
superuser or what [A database owner that is not a superuser](#a-database-owner-that-is-not-a-superuser) lists; the compose
file's `POSTGRES_USER` is a superuser. It also builds two indexes on the audit tables' `occurred_at`,
which takes a moment on a large trail. Nothing is purged or erased until you run `scripts/audit-maintenance.sh` (see
[Audit retention and erasure](#audit-retention-and-erasure)).

### Network data retention: upgrade note

The migration `AddAuditNetworkRetention` adds one more function of the same role (`audit.erase_network_before`); the application role
gets no new privilege. Nothing is erased until you run or schedule `scripts/audit-maintenance.sh erase-network` (see
[Scheduling the erasure](#scheduling-the-erasure)). `Audit:NetworkDataRetentionDays` in `appsettings.json` (90) documents the
policy; keep `AUDIT_NETWORK_RETENTION_DAYS` in agreement when you run the script.

### Audit function grants

The migration `EnforceAuditFunctionCustody` sets the grants of the functions `erpcore_audit_maintainer` owns to what a new install
gets, and checks them; it changes no data. A superuser migration role needs nothing. A migration role that is not a superuser
needs `SET` on `erpcore_audit_maintainer` (or `ADMIN`, if it created the role): see
[A database owner that is not a superuser](#a-database-owner-that-is-not-a-superuser). Without it the migration stops before it
changes anything, and the app does not start until it is granted.

### Identity packages and .NET 10.0.16 runtime

The dependency update (`Directory.Packages.props`, `src/Modules/Identity/ErpCore.Modules.Identity/ErpCore.Modules.Identity.csproj`) moves
`Microsoft.AspNetCore.Identity.EntityFrameworkCore` and `Microsoft.Extensions.Identity.Core` from `10.0.15` to `10.0.16`
(`GHSA-47j5-f64q-w7xc`) and pins `Microsoft.Bcl.Cryptography` at `10.0.16` (`GHSA-jhxf-6qff-p2jg`, overriding `10.0.2` reached
through `OpenIddict` → `Microsoft.IdentityModel.Tokens`). There is no migration, no `.env` change, and no behaviour change.

**Deployments built before 2026-12-10 must be rebuilt.** Pass `--pull` when rebuilding so Docker also refreshes the floating
`mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra` runtime image (`deploy/docker/Dockerfile`), not only the restored NuGet
packages:

```sh
git pull
APP_BUILD_ID=$(git rev-parse --short HEAD) docker compose -f deploy/docker-compose.yml --env-file .env build --pull
docker compose -f deploy/docker-compose.yml --env-file .env up -d
```
