# Larmcentralen

Alarm knowledge base for operators at a heat treatment plant: search an alarm, read what it
means and follow a step-by-step solution. It is a documentation platform, not an alarm logger.

## Solution layout (`Larmcentralen/`)

| Project | What it is |
| --- | --- |
| `Larmcentralen.Domain` | Entities and repository interfaces. No dependencies. |
| `Larmcentralen.Application` | DTOs and services (search, export, sync snapshot). |
| `Larmcentralen.Infrastructure` | EF Core on SQLite, repositories, migrations. |
| `Larmcentralen.Api` | ASP.NET Core Web API, SharePoint and SMS integrations. |
| `Larmcentralen.Client.Core` | Client logic with no UI: HTTP API client, local SQLite copy, sync, offline search. |
| `Larmcentralen.Client.UI` | Every screen as Razor components (Swedish UI), plus the bundled Milkdown (Markdown) editor. |
| `Larmcentralen.App` | .NET MAUI Blazor Hybrid desktop app (Windows) that hosts `Client.UI`. |
| `tests/Larmcentralen.Client.Core.Tests` | Tests for search ranking, sync and the offline store. |

Everything targets **.NET 11**. The target framework is set once in `Directory.Build.props`
(`LarmTargetFramework`) and package versions once in `Directory.Packages.props`.

## How the client works

- On start-up the app opens its local SQLite file (`%LOCALAPPDATA%\…\larmcentralen.db`) and loads
  it into memory, so search and reading work at once, with or without a network.
- It then pulls a full snapshot from `GET /api/sync` and repeats every five minutes and whenever
  the network comes back. The top bar shows online/offline and when it last synced.
- It also keeps a live SignalR connection to the API (`/hubs/larm`, same `X-Api-Key`). The hub only taps the
  app: "an alarm came in" refreshes Aviseringar at once, "the data changed" (after an admin write, or an SMS
  that added something) runs the normal sync. Every (re)connect syncs too, so missed taps are caught up.
  Built into ASP.NET Core (no Azure) and passes through Caddy's `reverse_proxy` with no extra config.
  Phones in the background still need FCM/APNs push.
- Search runs in memory against the local copy: every typed term must match the start of a word
  in the alarm code, title, equipment (technical or everyday name), area or description.
  Alarm codes also match without their letter prefix (`200.4` finds `M200.4`).
- Creating, editing and deleting need a connection in v1. After each write the app re-syncs.
- Solutions (åtgärder) are stored as Markdown, edited with Milkdown (MIT, bundled locally) and shown with Markdig with raw HTML switched off.
- The Fara, Varning and Info boxes are GitHub alerts in that Markdown (`> [!CAUTION]`, `> [!WARNING]` and `> [!NOTE]`), so the text stays plain Markdown. Fara is for risk of personal injury. A future Word export should map `[!CAUTION]` to the Word style "Fara", `[!WARNING]` to "Varning" and `[!NOTE]` to "Info" (`[!TIP]` and `[!IMPORTANT]` like Info).
- Pictures in an instruktion are `![Bildtext](bilder/<name>)` in the Markdown. The editor shrinks them in the WebView (longest side 1600 px,
  JPG or PNG, hidden data such as the position is left out) and the name is made from the content, so a name never gets another picture.
  On save the pictures are sent first (`POST /api/pictures`, admin key), then the text. After each sync the app fetches the ones it lacks
  in the background and keeps them in the folder `bilder` beside its local database; `App.OnWebResourceRequested` gives them to the
  WebView from there, also offline. An instruktion has at most 20. Pictures can't be added in a förslag yet.

## Server database

The API stores everything in one SQLite file, by default `Larmcentralen.Api/data/larmcentralen.db`
(set `ConnectionStrings:DefaultConnection`, for example `Data Source=D:\\Larmcentralen\\larmcentralen.db`).
On start-up the API creates the file if needed, applies migrations and turns on WAL mode.

- Keep the file on a local disk. Network shares (SMB, Azure Files, App Service `/home`) break
  SQLite's file locking.
- Back up with `sqlite3 larmcentralen.db ".backup backup.db"` or Litestream, not by copying the
  file while the API is running (the `-wal` file holds recent writes).
- The pictures are in the same file (table `Pictures`), so the backup has them too. One that no instruktion, waiting förslag or
  Papperskorg has used for 30 days is erased.
- Search is case-insensitive for å, ä and ö: the API replaces SQLite's ASCII-only `lower()` with
  .NET's on every connection (`Infrastructure/Data/SqliteSetup.cs`).

## Running locally

Requirements: .NET 11 SDK, and on Windows the MAUI workload
(`dotnet workload install maui-windows`).

```bash
cd Larmcentralen
# API (creates and migrates data/larmcentralen.db next to the API on start-up)
dotnet run --project Larmcentralen.Api --launch-profile https

# Desktop app (Windows): builds, then starts it. Close the running app first, or the build can't
# replace its files. (`dotnet build -t:Run` only starts the last build without rebuilding.)
dotnet run --project Larmcentralen.App -f net11.0-windows10.0.19041.0

# Tests
dotnet test --project tests/Larmcentralen.Client.Core.Tests
```

The app calls `https://localhost:7094/` by default. Point it elsewhere (for example the pilot
API on Azure) with the `LARMCENTRALEN_API_URL` environment variable, or by editing
`Larmcentralen.App/Resources/Raw/appsettings.json`.

### Demo med påhittad data

To try the app (or take screenshots) without the real database, close the app and run from the repository root
(PowerShell 7):

```powershell
.\scripts\demo.ps1
```

It builds into `%TEMP%\larm-demo` and starts a test API on `http://localhost:5299` with throwaway keys (no 46elks, no
SharePoint), then the app against it. When the app closes, the test API stops and the real app's local copy is put back.

- **Default: the real alarms.** The real server database is copied (read only) into `%TEMP%\larm-demo\db-real`, and
  `Larmcentralen.Api --seed-demo-overlay` adds mock data on top of the copy: about a year of alarm events, some
  kvitteringslarm, invented contacts (070-174 06 xx) with a Kontaktordning per avdelning when there are none, and empty
  SMS settings. Real alarms and åtgärder stay as they are; nothing real is written anywhere else.
- **`-Fake`:** a fully invented plant instead (`--seed-demo`: three avdelningar, about 80 alarms, åtgärder,
  kvitteringslarm, contacts and a year of events), in `%TEMP%\larm-demo\db-fake`.
- **`-Reset`** makes the demo database again; **`-Operator`** starts the app with the read key.

Both modes run only with `ASPNETCORE_ENVIRONMENT=Development`; the overlay only writes to a database under the temp
folder and never to the real one, and `--seed-demo` only fills an empty database.

### JavaScript is written in TypeScript

The app's JavaScript is built from TypeScript in `Larmcentralen.Client.UI/scripts/src/` with esbuild
(bundled, minified, every dependency included, no CDN). The built files are committed
(`Larmcentralen.Client.UI/wwwroot/js/*.js` and `Larmcentralen.App/wwwroot/theme-init.js`), so
`dotnet build` needs no Node. Only after changing a `.ts` file, rebuild them (Node 22 or newer):

```bash
cd Larmcentralen/Larmcentralen.Client.UI/scripts
npm ci          # first time: installs the exact versions in package-lock.json
npm run build   # type-checks (tsc, strict) and writes the .js files; commit them with the .ts change
npm run check   # type-check only
npm test        # editor tests: Markdown round trips and table editing (node:test + jsdom, no browser)
```

Do not edit the built `.js` files by hand. `theme-init.js` is a classic script (it runs before the
first paint from `index.html`); the others are ES modules the Razor components `import()`.
Vendored libraries in `wwwroot/lib/` are not built from here.

## API keys and secrets

This repository is public. Real keys, passwords and phone numbers never go in a tracked file:
`appsettings.json` only holds placeholders, and `Larmcentralen.App/Resources/Raw/appsettings.json`
ships inside the app. Locally they live in user-secrets (stored outside the repo); on Azure in the
App Service's environment variables.

Everything under `/api` requires a key:

- The app sends a key in the `X-Api-Key` header on every call. There are two keys, and they must differ:
  - `Security:ApiKey` is the read key for operators (role User): search and read only.
  - `Security:AdminApiKey` is the admin key (role Admin): can also create, edit and delete.
    Every endpoint that changes data requires it.
- The 46elks SMS webhook can't send headers, so it uses its own secret in the URL:
  `https://<api-host>/api/webhooks/sms?secret=<Security:SmsWebhookSecret>`.

### Alarm SMS (46elks)

The plant's alarm system (OCSS) sends alarms by SMS to a 46elks number. The API fetches new SMS from
46elks' SMS history (`GET https://api.46elks.com/a1/sms`) every `Elks:FetchIntervalSeconds` seconds
(default 15), with the 46elks account below. It only calls out, so it needs **no public address**, and
the number needs no `sms_url`. The first fetch only marks where the history ends, so older SMS are never
acted on. If the API does get a public address, 46elks can post to the webhook above instead (set it as
the number's `sms_url`, and `Elks:FetchIntervalSeconds` to 0 if you like). An SMS that arrives both ways is
handled once. The API acts only on SMS **from** one of the
alarm system's numbers **to** the 46elks number. Admins set both in the app under
Inställningar → SMS-larm (`GET/PUT /api/settings/sms`, admin key). Until both are set every SMS is turned
away. Numbers can be typed any Swedish way (`070-123 45 67`, `+46 70 123 45 67`) and are stored as `+4670…`.

**The 46elks login.** 46elks only has HTTP Basic auth (API username and API password); there is no
OAuth or "log in with 46elks". The company enters its own login on the same page (the API only reads
SMS, it never sends any). The password is write-only: the API encrypts it with
ASP.NET Data Protection and never returns it, and it is not part of the sync. The Data Protection keys
live in `data/keys/` next to the database (DPAPI-protected on Windows, git-ignored); back them up with
the database, or the saved password has to be typed in again. This is the only place for the login:
nothing about 46elks goes in appsettings or user-secrets. Without it nothing is fetched.
**Testa anslutningen** logs in (`GET /a1/numbers`) and checks that the 46elks number is on the account,
active and able to take SMS. It sends nothing.

An accepted SMS is matched to an alarm by unit and code (`06:56 / T10-T7 Line : T102 : M206.6 <text>`).
An alarm that isn't documented yet is added like the import adds alarms: the shared code, the SMS text as the
unit's own text, priority Låg, and a note that it has no åtgärder yet. A missing unit is added too, in the
avdelning the alarm system's other units (category OCSS) are in, today SQ-linan. Everything on the number comes
from that line now; if another line ever shares it, the "T10-T7 Line" in the SMS is how to tell them apart.
An SMS that doesn't match the format is kept word for word (the latest 200) and listed under "Inkomna SMS" (Okänt format) on
the SMS-larm page, so a new format can be added later. Every incoming SMS (alarm, unknown format or turned away) is
logged there for a year (`GET api/settings/sms/incoming?latest=100&result=…`, admin only). The API sends no SMS
of its own: every alarm that comes in is kept as an alarm event and shows under Aviseringar in the apps.
After a failed fetch the API waits longer each time (up to 5 minutes). The page shows the last SMS,
what happened to it and the last fetch (or why it failed); nothing else is logged. The webhook always
answers an empty 200, because 46elks sends any text in the response back to the sender as a reply.
46elks recommends also limiting the webhook to its IP addresses (see 46elks' docs, "IP addresses")
in the firewall if the webhook is used.

In Development the API runs without keys if none are set (it logs a warning). In any other
environment it refuses to start until all three (`Security:ApiKey`, `Security:AdminApiKey`,
`Security:SmsWebhookSecret`) are set. It also refuses to start if the two API keys are the same.

```bash
# Generate three keys (PowerShell: [Convert]::ToBase64String((1..32 | % { Get-Random -Max 256 })))
openssl rand -base64 32

# Local API: store them in user-secrets
cd Larmcentralen/Larmcentralen.Api
dotnet user-secrets set "Security:ApiKey" "<read key>"
dotnet user-secrets set "Security:AdminApiKey" "<admin key>"
dotnet user-secrets set "Security:SmsWebhookSecret" "<webhook secret>"
```

On Azure App Service, add the same settings as environment variables with `__` for `:`
(`Security__ApiKey`, `Security__AdminApiKey`, `Security__SmsWebhookSecret`, `SharePoint__TenantId`, ...).

Each PC running the app needs a key as a user environment variable, then a restart of the app:
the read key (`Security:ApiKey`) on operator PCs, the admin key (`Security:AdminApiKey`) on admin PCs.
The app asks the API for its role (`GET /api/me`), remembers it offline and hides edit features for users.

```powershell
setx LARMCENTRALEN_API_KEY "<read key or admin key>"
```

If a key leaks, generate a new one, update the API setting and `LARMCENTRALEN_API_KEY` on every PC
that uses that key.

A GitHub Actions check (`.github/workflows/secret-scan.yml`, gitleaks) fails any push or pull
request that adds something that looks like a secret. To catch it before committing, install
gitleaks (`winget install gitleaks`) and add `.git/hooks/pre-commit` containing
`gitleaks git --pre-commit --staged --redact -v`.

## Claude Code agents

`.claude/agents/` holds subagents for Claude Code, each on the cheapest model that does its job
well, so simple work does not run on the most expensive model.

| Agent | Model | Use it for |
| --- | --- | --- |
| `codebase-scout` | Haiku | Read-only lookups: where something lives, what touches it |
| `build-test-runner` | Haiku | Build and test, report only the failures |
| `swedish-ui-copy` | Haiku | Swedish text operators see in the app |
| `feature-developer` | Sonnet | Backend and client-logic features across the layers, migrations |
| `blazor-ui-developer` | Sonnet | Razor screens, components, Milkdown editor interop, MAUI host |
| `test-writer` | Sonnet | New and extended tests |
| `code-reviewer` | Sonnet | Read-only review of a diff before a PR |
| `architect` | Opus | Sync/offline design, data model, hosting, big refactors (plans, no code) |
| `debugger` | Opus | Hard bugs: sync, SQLite, EF Core, WebView/interop, CI-only failures |
| `principal-architect` | Fable | Expensive escalation only: hard-to-undo calls such as sync/conflict handling or data model changes (plans, no code) |

Claude picks one from its description, or ask for it by name ("use the architect agent to …").
To change an agent's model, edit the `model:` line in its file (`haiku`, `sonnet`, `opus` or
`fable`). Use `architect` for normal design work and escalate to `principal-architect` only
for decisions that are expensive to get wrong.

## SharePoint (optional)

The API can keep a copy of every instruktion in one SharePoint library, arranged so it can be used without the app. It
goes one way. The database is the original, nothing is read back, and the app works the same with
SharePoint off or unreachable.

- **One Word file per larm, in its unit's folder:** `SQ-linan/T101/T101 M200.1 Temperatur elskåp.docx`. A shared
  instruktion lies in every unit's folder and says which the others are. The instruktion's title is added to the name
  when the larm has several. Renamed units and larm keep their folders, files and version history.
- **The Markdown original** is kept once per instruktion, in `_Arkiv/_md`.
- **Pictures** are in the Word files with their Bildtext, and once each in `_Arkiv/_md/bilder` for the Markdown.
- **Any site, any library name.** The API only knows the library's id. Point it at another library and everything is
  uploaded there.
- **Nothing is ever deleted.** What is removed in the app is moved to `_Arkiv` with Status Arkiverad, and back when it is
  restored from the Papperskorg. So is the folder of a unit without instruktioner. `NeverDeleteHandler` stops a delete from leaving the computer.
- **How it runs.** `SharePointSyncWorker` compares the database with what it last sent (`SharePointFiles`) at
  start-up, a few seconds after a change in the app and every 15 minutes. `GET /api/sharepoint` shows how it is going,
  `POST /api/sharepoint/sync?everything=true` uploads everything again (admin key).
- **Demo databases never sync:** the sync is off for a database under the temp folder.

**Set it up in the app** under Inställningar → SharePoint (admin key):

1. **Skapa certifikat.** The API makes it in its own account's certificate store on Windows. The private key can't be
   exported and never leaves the server.
2. **Ladda ner paket till IT.** A zip with the script, the certificate's public half and a ready request. A Microsoft 365
   administrator runs the script once (PowerShell 7, module `Microsoft.Graph.Authentication`). It creates the library if
   needed and lets the app write to that library only. `-RemoveAccess` takes it away again.
3. **Testa och slå på** with the file IT sends back, `larmcentralen-sharepoint.json`. It holds ids, no secrets. Nothing is
   saved unless the access works, and an app that can open more than its library is refused.

The same page shows how the sync is going and turns it off, renews the certificate (12 months) and changes library.
The API must keep running as the same Windows account, since the certificate belongs to it.

**Once, by hand in SharePoint** (the app can only reach files and columns, not views or menus):

1. The view "Alla dokument": show Namn, Larmkod, Instruktion, Gäller även and Uppdaterad, sorted by Namn.
2. A new view "Per larmkod": no folders, only Status = Aktiv, grouped by Larmkod, sorted by Enhet.
3. Put the library first in the site's menu.

A library from before the folders needs the script run once more, for the columns Instruktion and Gäller även: Byt
bibliotek → Ladda ner paket till IT. Until then the files are in place, but the page says the columns could not be filled.

**Without the app:** `scripts/sharepoint` has the same steps as three scripts, `1-New-Certificate.ps1` and
`3-Connect-Larmcentralen.ps1` on the server and `2-Setup-SharePoint.ps1` for the administrator (the one in the zip). They
save the connection as user-secrets. A connection made in the app wins over those. `SharePoint:Enabled` set to `false`
in the configuration switches the sync off and locks the page.
