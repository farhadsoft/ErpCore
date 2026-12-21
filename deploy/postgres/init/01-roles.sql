-- Runs once, by the postgres image entrypoint, only when the data volume is EMPTY.
-- Creates the restricted runtime role (no superuser, no BYPASSRLS, not a table owner)
-- so that row-level security applies to the application. Needs psql 15+ for \getenv.
\getenv app_password ERPCORE_APP_PASSWORD
\getenv DBNAME POSTGRES_DB
CREATE ROLE erpcore_app WITH LOGIN PASSWORD :'app_password' NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
GRANT CONNECT ON DATABASE :"DBNAME" TO erpcore_app;
CREATE SCHEMA wolverine AUTHORIZATION erpcore_app;
