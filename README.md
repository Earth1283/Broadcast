# Campus Classroom Broadcast System

Campus Relay is a replacement Windows classroom client for Broadcast, a school announcement system. It works with the existing teacher web app and school server.

## Why we forked Broadcast

Upstream Broadcast treats the classroom PC as something the sender gets to commandeer. It can cover the screen, blare announcements, report what happened, and quietly ship screenshots of whatever people are doing between lessons. That is obnoxious, intrusive, and a flat-out invasion of privacy. [Upstream revision reviewed (`2f34cb8`)](https://github.com/atherauran/Broadcast/tree/2f34cb8bc4f623bcfde3920dc82727f0395c4064)

- **It screenshots other apps behind your back.** Screen previews start off disabled, but a homeroom teacher, grade director, or maintainer can enable them remotely for a bound classroom. During scheduled breaks, including lunch, the Windows client captures the entire primary display about every 30 seconds and uploads changed screenshots to Supabase. Nobody at the PC gets asked or warned. A private message, a grade sheet, or anything else visible can end up in that JPEG. Any signed-in teacher can view the latest eligible image, including teachers outside that classroom. Hiding the timetable or desktop items does nothing to stop capture. [Upstream screen preview contract](https://github.com/atherauran/Broadcast/blob/2f34cb8bc4f623bcfde3920dc82727f0395c4064/docs/CONTRACT.md#screen-previews)
- **It grabs the screen and speakers on the sender’s say-so.** Fullscreen alerts sit on top of whatever’s open, and the teacher app lets the sender tell the PC to read them aloud up to three times. A teacher sending a fullscreen alert during a lesson gets the confirmation dialog. The people whose lesson is being interrupted get no say before it appears. The teacher site can see device presence and when the PC received, displayed, and played a message. It can also send files that land on the Windows desktop automatically. [Upstream Windows guide](https://github.com/atherauran/Broadcast/blob/2f34cb8bc4f623bcfde3920dc82727f0395c4064/docs/WINDOWS-GUIDE.md) · [Sender confirmation](https://github.com/atherauran/Broadcast/blob/2f34cb8bc4f623bcfde3920dc82727f0395c4064/apps/teacher/app/page.tsx#L433-L440)
- **It makes getting rid of the interruption needlessly hostile.** The bound client starts at Windows sign-in. A watchdog restarts the worker after a crash or forced stop, and quitting from the tray requires the Broadcast administrator password. The old quit dialog even tells you that if you end the process without permission, it might restart and someone will probably notice. [Upstream quit dialog](https://github.com/atherauran/Broadcast/blob/2f34cb8bc4f623bcfde3920dc82727f0395c4064/apps/classroom/Broadcast.Classroom/SetupWindow.cs#L47-L70)

## What Campus Relay gives back to the classroom

- **Screen sharing is a local choice.** When the server requests a preview and there’s no saved choice, Relay asks at the classroom PC and captures nothing while it waits. From **Screen previews and privacy** in the tray, you can decline, ignore, stop a current share, or explicitly allow the primary display for that break. You can also share a chosen image, video, or folder. Relay sends still frames labeled **MEDIA PREVIEW**. If you want the same choice for future breaks, you can save a default, including **Automatically decline**. The tray and **Status** show the sharing state, and **Status** shows the source and last successful upload for the current choice. [Screen preview controls](docs/SCHEDULE.md#screen-preview-and-privacy)
- **You get a chance to stop the damn announcement.** Relay gives fullscreen alerts and banners a 15-second local review by default, within the delivery’s expiry. You can cancel, show the original early, or edit the text for local display. Editing leaves the server’s message alone, and delivery receipts omit the edited text. A still-valid original appears when the review timer runs out. The review delays, speech volume, repeat limit, and temporary mute are local settings. You can also move widgets or hide individual desktop items on this PC. [Local controls](docs/SCHEDULE.md#personalize-your-desktop)

Relay shares the existing school backend. Stopping a share cuts off new uploads from Relay. The last uploaded image stays in Supabase, and teacher accounts can still read it while school-side previews remain enabled. Turning previews off in Device Management revokes that access. The backend still records device presence and delivery activity, accepts desktop file transfers, and makes student names and birthdays (month and day) available to teacher accounts. When speech is enabled, the client sends the text it will read to Tencent Cloud. Windows sign-in startup, the watchdog, and the password to quit are still in place. [Backend data flow](docs/BACKEND.md) · [API contract](docs/CONTRACT.md)

## Components

| Directory | Purpose |
| --- | --- |
| `apps/teacher` | Teacher app: Vite + React + TypeScript PWA |
| `apps/classroom/Broadcast.Classroom` | Windows classroom app (Avalonia): tray, fullscreen windows, audio |
| `apps/classroom/Broadcast.Core` | Classroom logic: login, Realtime, delivery queue, receipt outbox |
| `apps/classroom/Broadcast.Core.Tests`, `Broadcast.Visual.Tests` | Logic tests and headless layout tests |
| `supabase` | Migrations, the `broadcast-api` Edge Function and database tests |
| `scripts` | Verification, Windows packaging, icon and asset generation |
| `docs` | [Setup](docs/SETUP.md), [Backend map and Send window](docs/BACKEND.md), [API contract](docs/CONTRACT.md), [Windows guide](docs/WINDOWS-GUIDE.md) (Chinese) |

Supabase provides auth, Postgres, Realtime and storage. The classroom PC requests speech audio from Tencent Cloud TTS and plays it locally.

## Features

- **Broadcasts**: up to 200 characters, valid for 30 seconds, played in order with five voices, 0–3 repeats in the teacher app and five emotions. Each class reports delivery events, including after an offline period. Sending a fullscreen broadcast during a lesson asks for confirmation in the teacher app. Relay also offers local review before display.
- **Banners**: a text strip of up to 80 characters at the top or bottom of the screen.
- **Screen items**: boards (themes, flag-raising button, scheduled publishing), notes, countdowns and day counts. They are server state, kept in memory on the PC, and can be listed, copied, edited and removed together.
- **Class affairs**: a weekly timetable, duty roster and student birthdays per class. Teachers can add their own subjects, which every teacher can then pick, and edit the grade-wide lesson times. Photos of a printed timetable or birthday list are read in the browser with PaddleOCR.
- **Devices**: teachers can bind PCs. Homeroom teachers can unbind their own PC and pause broadcasts to their class. Grade directors and the maintainer can do both across their grades.
- **File transfers**: one file of up to 10 MiB to selected classes, saved to each PC's desktop.
- **Teacher feedback**: teachers submit requests and bugs in the app, and the maintainer replies there.

## Development

Requires Node.js 24, .NET SDK 10 and Deno 2.

```bash
cd apps/teacher
npm ci
cp .env.example .env.local   # fill in the values below
npm run dev                  # http://127.0.0.1:5173
```

Without a Supabase configuration the teacher app runs but cannot send anything.

Run all checks, or package the Windows app:

```bash
bash scripts/verify.sh            # teacher tests, build and lint; Deno and .NET tests; Windows build
bash scripts/publish-windows.sh  # artifacts/Broadcast.Classroom-win-x64.zip
```

Set `DOTNET_BIN` if `dotnet` is not on `PATH`. The Postgres rules are tested in PGlite, so no cloud account is needed.

### Local configuration

Two gitignored files are needed after cloning:

- `apps/teacher/.env.local`: copy `.env.example` and set `VITE_SUPABASE_URL` and `VITE_SUPABASE_ANON_KEY`, which match `supabase_url` and `supabase_anon_key` in `apps/classroom/Broadcast.Classroom/appsettings.json`.
- `apps/classroom/Broadcast.Classroom/appsettings.local.json`: a copy of `appsettings.json` with `tencent_tts.secret_id` and `secret_key` filled in. Without them the classroom app cannot synthesize speech. Never commit it.

Signing in requires the shared admin password. For a separate backend, follow the [setup guide](docs/SETUP.md).

## Deployment

- **Teacher app**: `.github/workflows/pages.yml` tests, builds and publishes it to GitHub Pages on every push to `main`.
- **Backend**: `supabase db push` and `supabase functions deploy broadcast-api`; see the [setup guide](docs/SETUP.md).
- **Classroom app**: `scripts/publish-windows.sh` builds a self-contained Windows x64 package. It uses `appsettings.local.json` as the package's `appsettings.json` if present, so the package contains the Tencent Cloud keys.

## License

[MIT](LICENSE). The bundled national anthem recording (from gov.cn) and the PaddleOCR models and runtime in `apps/teacher/public/ocr` keep their own terms and are not covered by it.
