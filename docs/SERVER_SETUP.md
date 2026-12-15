# Apex Performance – setting up a new server

Everything Apex Performance needs on a Windows server with IIS, in the order to do it. Written
after the old server went down (1 December 2026); the same steps rebuild it on any new server.

The server may already host other sites (e.g. Rimap). **Never change, stop or remove anything that
is not Apex Performance**: other IIS sites and app pools, their bindings and certificates, other
databases and SQL logins, other GitHub runners. When unsure whether something belongs to Apex, ask.

Secrets (appsettings files, the rclone password, ChatEncryptionKey, the Firebase key, GitHub runner
tokens) come from the owner while you work. Never print them in full, never commit them, never put
them anywhere but the place they belong.

## What runs on the server

| Domain | IIS site | App pool | Folder | What |
|---|---|---|---|---|
| apex-performance.fit | apex-performance.fit | ApexPerformance | `C:\inetpub\wwwroot\apex-performance` | API (.NET 8), the web app in its `wwwroot` |
| test.apex-performance.fit | test.apex-performance.fit | ApexPerformanceTest | `C:\inetpub\wwwroot\apex-performance-test` | the same, test |
| shop.apex-performance.fit | shop.apex-performance.fit | ApexShop | `C:\inetpub\wwwroot\apex-performance-webshop\wwwroot` | webshop (static Angular), shows "uskoro" on production |
| test.shop.apex-performance.fit | test.shop.apex-performance.fit | ApexShopTest | `C:\inetpub\wwwroot\apex-performance-webshop-test\wwwroot` | webshop, test |

- The API serves the web app: `UseStaticFiles` + fallback to `index.html` from `wwwroot`, the API
  under `/api`, SignalR chat under `/api/hubs/chat` (WebSockets).
- One SQL Server database per environment (production, test); Hangfire uses the same database
  (schema `hangfire`). Production has READ_COMMITTED_SNAPSHOT on (a migration sets it).
- Not in git, kept only on the server (the deploys never overwrite them):
  `appsettings.json`, `appsettings.Test.json`, `*firebase-adminsdk*.json`, `web.config`,
  the folders `Logs`, `ApexPerformanceCollection`, `Uploads` (product pictures) of each API folder.
- Deploys: GitHub Actions on self-hosted runners on this server, label `apex-performance`
  (repos `riverDeer12/apex-performance` and `riverDeer12/apex-performance-web`) and label
  `apex-performance-webshop` (repo `riverDeer12/apex-performance-webshop`). Their workflows are in
  `.github/workflows/deploy-test.yml` and `deploy-production.yml` of each repo: read them, the paths
  and app pool names there are the source of truth.
- Nightly backup at 02:00 (Croatian time) to Google Drive, folder `ApexBackups`, encrypted with rclone
  crypt: one folder per night with the database backups.
- DNS at Namecheap (the owner changes it), TTL already 1 minute.

## Steps

Report to the owner after each step, briefly, what was done and what was checked.

### 1. Prerequisites

Check what is installed already (the server may have some of it) and install only what is missing:

- IIS with: Static Content, Default Document, HTTP Errors, Request Filtering, **WebSocket Protocol**,
  Windows Authentication not needed; IIS Management Console and PowerShell `WebAdministration`.
- **IIS URL Rewrite 2.1** (the web.config files of the web apps use it).
- **ASP.NET Core 8 Hosting Bundle** (latest 8.0.x); restart IIS after installing (`iisreset`).
- **SQL Server** (2022 Express is enough: the databases are under 1 GB) with SQL Server and Windows
  authentication, TCP enabled locally; SQL Server Management Studio or `sqlcmd`.
- .NET 8 SDK and Node.js 20 LTS (the runners build on this server), Git.
- rclone (for the backups).
- A certificate tool: Certify The Web is already installed on this server, use it (win-acme also works).

### 2. Databases from the latest backup

1. The owner gives the rclone configuration (or its crypt password and the Google Drive access);
   put it into rclone's config, not into any repo.
2. List `ApexBackups` and take the newest night's folder; download and decrypt it to a local folder
   such as `C:\apex\restore`. Look at what the files are (production and test databases, maybe more)
   and tell the owner.
3. Restore the production and test databases under the database names in the connection strings
   of the appsettings files the owner gives (`ConnectionStrings:DefaultConnection`).
4. Create the SQL logins from those connection strings (same user names and passwords) and map them
   to their database as `db_owner` (the deploys run EF Core migrations with them).
5. Check: row counts of a few tables (`Clients`, `Trainings`, `Appointments`), newest `CreatedAt`
   values, and `SELECT is_read_committed_snapshot_on FROM sys.databases`.

If the old server comes back before the switch, take fresh backups from it instead and restore those:
then nothing written after the last nightly backup is lost.

### 3. IIS sites

For each row of the table above:

1. Create the folder; for the API folders also `wwwroot`, `Logs`, `Uploads`, `ApexPerformanceCollection`.
2. App pool: .NET CLR version "No Managed Code", integrated pipeline, start mode AlwaysRunning,
   idle timeout 0 for the two API pools (Hangfire runs background jobs in them).
3. Site with HTTP binding on port 80 for its host name (HTTPS comes after the DNS switch, step 7).
4. Give the app pool identity (`IIS AppPool\<pool>`) modify rights on its folder (logs, uploads).

API folders also need, from the owner, before the first start:

- `appsettings.json` (production) and `appsettings.Test.json` (test), and the Firebase Admin SDK key
  file (`*firebase-adminsdk*.json`, its path is `Firebase:CredentialsPath` in appsettings).
- Check that `WebAppUrl`, `ConnectionStrings:DefaultConnection` and the mail settings point to the
  right places on this server (the database server name may differ from the old server).
- `web.config`: take the one `dotnet publish` produces (ASP.NET Core Module, in-process,
  `.\ApexPerformance.API.exe` or `dotnet .\ApexPerformance.API.dll`) and set the environment variable
  `ASPNETCORE_ENVIRONMENT` to `Production` or `Test`. The deploys never overwrite it.

### 4. GitHub runners

1. The owner creates a runner registration token in each repo (Settings → Actions → Runners → New
   self-hosted runner → Windows): `apex-performance`, `apex-performance-web`, `apex-performance-webshop`.
2. Install each runner in its own folder (e.g. `C:\actions-runner`, `C:\actions-runner-web`,
   `C:\actions-runner-shop`), labels `apex-performance` for the first two and
   `apex-performance-webshop` for the shop, as a Windows service that starts automatically, running
   as an account that can stop and start IIS app pools and write to `C:\inetpub\wwwroot` (the old
   server ran them as Administrator).
3. In GitHub, the old runners (offline) can be removed once the new ones are online.
4. Update the GitHub Environment secret `DB_CONNECTION_STRING` of the `test` and `production`
   environments of `riverDeer12/apex-performance` to the new SQL server (the deploys use it to run
   migrations). The owner does it in GitHub, or you with `gh` if it is set up.

### 5. First deploys

- Queued test deploys of `apex-performance` and `apex-performance-web` start by themselves once a
  runner with their label is online. Watch them (`gh run list`, or the Actions tab).
- Production: re-run the newest successful "Deploy to Production" run of `apex-performance`, then of
  `apex-performance-web` (Actions → the run → Re-run jobs), so production gets the code it had.
- Webshop: re-run its newest "Deploy to Test" run; production of the shop is the "uskoro" page (its
  production workflow, or ask the owner).
- Until DNS points here, the health checks at the end of the workflows fail (they call the public
  domain). Check locally instead, e.g. `Invoke-WebRequest http://localhost/ -Headers @{Host="test.apex-performance.fit"}`
  and `.../swagger/v1/swagger.json`.

### 6. DNS switch (the owner, at Namecheap)

Tell the owner when steps 2–5 work locally. In Namecheap → Domain List → apex-performance.fit →
Advanced DNS they **replace** (not add) the IP of the A records `@`, `test`, `shop`, `test.shop`
with this server's public IP. Check with `Resolve-DnsName apex-performance.fit -Server 1.1.1.1`.
Open ports 80 and 443 in Windows Firewall (and at the hosting provider) if they are not open yet.

### 7. Certificates

With Certify The Web (or win-acme), one certificate per domain or one for all four, HTTP validation,
automatic renewal; bind it on port 443 with SNI to each Apex site. Do not touch other sites' bindings.

### 8. Checks

- `https://apex-performance.fit/` landing page, `/authentication/login`, login works (the owner tries).
- `https://apex-performance.fit/api/shop/products` answers 200; `https://test.apex-performance.fit/` too.
- Chat connects (WebSockets), push notifications arrive (Firebase key).
- Hangfire jobs run (dashboard or the `hangfire` tables), an email arrives (e.g. "Zaboravljena lozinka").
- Error alerts: the `Logs` folders fill, nothing unexpected at level Error.
- A green deploy of each repo, test and production, including the health check.

### 9. Nightly backup

Set up a scheduled task at 02:00 (Croatian time) that backs up the production and test databases
(`BACKUP DATABASE ... WITH COMPRESSION, CHECKSUM`), copies them with rclone (crypt) into a new folder
in `ApexBackups` on Google Drive, deletes local copies older than a few days, and logs the result.
Include the `Uploads` folders of the API (product pictures are files, not in the database). Run it
once by hand and check the new folder appears on Drive and can be decrypted.

Retention: only after a successful backup, the task runs `docs/scripts/Remove-OldBackups.ps1 -Remote <crypt remote> -Days 7`.
It deletes night folders in `ApexBackups` older than 7 days, judged by the folder's own time on Drive, never by
file times (the copied `Uploads` keep old file times), and always keeps the 7 newest folders even if backups
stop for a while. Deleted folders go to the Drive trash (gone for good after 30 days). Try it first with `-DryRun`.

### 10. Hand over

Tell the owner what is running, where the secrets were put, what still waits on them (e.g. DNS
propagation, removing old runners) and anything that did not work.
