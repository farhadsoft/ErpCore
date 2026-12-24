# The program does not start: the database login is too powerful

This page is for the person who runs the server. The server and the data on it are your company's own responsibility.

## What happens

The program must sign in to the database with a login that has limited rights. If the login is too powerful, the program does not start: it prints one line and exits with code `1`. Such a login can get around the protection that keeps one company's data apart from another's, or switch off the protection of posted accounting entries.

A server set up with the shipped `deploy/docker-compose.yml` needs no change. The check concerns a server set up with your own compose file or service.

## Where the message is shown

Not in the browser. The program does not start, so no page comes at all. The message is in the log of the app container:

```sh
docker compose -f deploy/docker-compose.yml --env-file .env logs erpcore-app
```

With your own compose file, put its path and your app service's name in the command. With a service of your own, read its standard error. The shipped compose file restarts a stopped container, so the line can repeat.

## The messages

The message writes the setting as `ConnectionStrings:` with a colon. As an environment variable it is `ConnectionStrings__` (two underscores).

| Words in the message | Meaning | What to do |
|---|---|---|
| `erpcore_migrations is set on the running app` | The app was given the database owner's login | Remove `ConnectionStrings__erpcore_migrations` from the app; keep it for the `--migrate` step only |
| `signs in as a superuser or a BYPASSRLS role` | The app signs in as a superuser or as a role that skips row protection | Use `erpcore_app` in `ConnectionStrings__erpcore` |
| `owns ledger tables, or is a member of their owner` | The app's role owns the ledger tables, or is a member of the role that does | Use `erpcore_app`. If `erpcore_app` itself is the owner, the database administrator has to take that ownership or membership away |
| `The database role could not be checked:` | The role could not be looked at, for example a wrong password or a server that does not answer | Read the reason at the end of the line; check the password, the host name and that the database runs. The program waits up to a minute for a database that is still starting |
| `connection string is not valid` | A connection string cannot be read, for example a `;` in a password | Fix the string. The message shows no part of it, on purpose |

## What to do: run it with a normal login

1. Make a backup first: [Backup](../../self-hosting.md#backup).
2. If the role `erpcore_app` does not exist, the database administrator creates it. `deploy/postgres/init/01-roles.sql` does this, but only when the database folder is empty, at the first install. For an existing database, run the same commands by hand in `psql` (put your database's name in place of `erpcore`):

   ```sql
   CREATE ROLE erpcore_app WITH LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
   \password erpcore_app
   GRANT CONNECT ON DATABASE erpcore TO erpcore_app;
   CREATE SCHEMA wolverine AUTHORIZATION erpcore_app;
   ```

   `\password` asks for the password separately, so it stays out of your command history. If the schema already exists, the last command fails; then see "Not confirmed" below.
3. Run the migrations on their own first: the program image with `--migrate` and both connection strings. It updates the database and exits.
4. Then start the program with `ConnectionStrings__erpcore` only, as `erpcore_app`. The app must not have `ConnectionStrings__erpcore_migrations` or `Database__MigrateOnStartup`.
5. Check that `/health` answers and that you can sign in.
6. If the owner's password was in the app's settings before, treat it as exposed and change it: [Migrations in their own service](../../self-hosting.md#migrations-in-their-own-service).

With the shipped compose file, the services `erpcore-migrate` and `erpcore-app` already do steps 3 and 4. More: [Database roles and connection strings](../../self-hosting.md#database-roles-and-connection-strings).

## What not to do

- **Do not switch the check off.** Do not set `ASPNETCORE_ENVIRONMENT=Development`. That mode skips the check, but it is for testing: secure cookies and other protections are relaxed too, and errors are shown in detail.
- Do not make `erpcore_app` a superuser, give it `BYPASSRLS`, or make it the owner of the tables.
- Do not use `deploy/docker-compose.local.yml` for real data: it is for local testing only.
- Do not send a connection string with its password by email or chat.

## Not confirmed

- On a server that ran with a powerful login before, the `wolverine` schema and its tables may belong to another role. Moving such a server to `erpcore_app` has not been tried from end to end. Try it on a copy first.
- Managed (cloud) PostgreSQL is untested.
