# Before you enter real data

This page is for a company that **runs ErpCore itself, on its own server**. Settle the points below before you enter real data (staff, customers, documents).

These are your company's own duties. This page is not legal advice and does not promise that anything is legal.

## 1. Your own server

1. Run ErpCore on your own server in Azerbaijan, with your own people. We do not see or hold your real data.
2. Installation: [self-hosting](../../self-hosting.md). Put HTTPS in front of the app.
3. Do not keep real data in a test installation (`scripts/local-up.sh`).
4. Check what the program sends to third parties: [What leaves the installation](../../self-hosting.md#what-leaves-the-installation). For example, the mail server receives the recipient's address and the one-time link. You choose where that server is.

## 2. Who has access

1. **People with access to the server.** Whoever administers the server can read the database, the files and the passwords kept in its settings. Give this access only to the people who need it.
2. **In the app.** An Admin invites people, gives roles and removes access on **Settings > Users and roles**. Give each person only the role their work needs. See [Invitations](invitations.md).
3. **Sign-up.** By default anyone who can reach the server can register a new company. Close this once your companies exist: [Closing public sign-up](../../self-hosting.md#closing-public-sign-up).

## 3. Backups and where they are kept

1. Run `scripts/backup.sh` every day and before every update. It stops the app while it runs, so schedule it outside working hours. By default it writes to the same server: [Backup](../../self-hosting.md#backup).
2. Encrypt each backup and copy it to another machine. A backup on the same disk is lost with the disk.
3. Keep the backups in Azerbaijan.
4. Keep `secrets.tar.gz` apart from the database dump. The dump alone shows all your data. With the secrets it also opens the sign-ins.
5. Write down who can reach the backups.
6. Before real data, try a restore once on an empty server: [Restore](../../self-hosting.md#restore).

## 4. Registering your information system

Registering your information system is **your company's own step**, and it comes **before** you enter real data. Ask the competent state authority what must be registered and where.
