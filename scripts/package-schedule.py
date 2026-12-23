"""Stage only distributable files, with a blank configuration for public downloads."""
import hashlib
import json
from pathlib import Path
import sys
from zipfile import ZipFile, ZIP_DEFLATED

build = Path(sys.argv[1])
site = Path("artifacts/stage-download")
site.mkdir(parents=True, exist_ok=True)
sched = Path("../sched")
client = Path("apps/classroom")
font_license = client / "Broadcast.Classroom/Assets/Fonts/NotoSansSC-OFL.txt"
config = dict(supabase_url="", supabase_anon_key="", admin_email="",
              tencent_tts=dict(secret_id="", secret_key="", region="ap-guangzhou",
                               model_type=1, sample_rate=16000, speed=0, volume=0))
template = json.dumps(config, indent=2)
package = site / "Campus-Relay-win-x64.zip"
for exe in ["CampusRelay.exe", "Schedule/ClassSchedule.exe"]:
    if not (build / exe).is_file():
        raise SystemExit(f"Missing {exe}")
with ZipFile(package, "w", ZIP_DEFLATED, compresslevel=3) as archive:
    for path in sorted(build.rglob("*")):
        if path.suffix in {".exe", ".dll"}:
            archive.write(path, path.relative_to(build))
    archive.writestr("appsettings.example.json", template)
    archive.write("LICENSE")
    archive.write(font_license, font_license.name)
    archive.write(sched / "LICENSE", "Schedule/LICENSE")
    archive.write("docs/WINDOWS-GUIDE.md", "Windows.md")
    archive.write("docs/SCHEDULE.md", "README.md")

with ZipFile(site / "Source.zip", "w", ZIP_DEFLATED) as archive:
    for path in [Path("LICENSE"), Path("global.json"), Path("docs/WINDOWS-GUIDE.md"),
                 Path("docs/SCHEDULE.md"), Path("scripts/publish-schedule.sh"),
                 Path("scripts/package-schedule.py"), Path("apps/download/index.html"),
                 client / "Directory.Build.props", font_license]:
        archive.write(path, Path("broadcast") / path)
    for project in ["Broadcast.Core", "Broadcast.Classroom", "Broadcast.Schedule",
                    "Broadcast.Core.Tests", "Broadcast.Visual.Tests"]:
        for path in (client / project).rglob("*"):
            if path.is_file() and not {"bin", "obj"}.intersection(path.parts) and (
                path.suffix in {".cs", ".csproj", ".xaml", ".manifest", ".wav", ".ico", ".png", ".otf"}
                or path.name == "packages.lock.json"
                or (project == "Broadcast.Core" and path.parent.name == "Locales" and path.suffix == ".json")):
                archive.write(path, Path("broadcast") / path)
    archive.writestr("broadcast/apps/classroom/Broadcast.Classroom/appsettings.json", template)
    archive.write(sched / "LICENSE", "sched/LICENSE")
    for path in (sched / "src").rglob("*"):
        if path.suffix in {".cs", ".xaml", ".csproj", ".manifest"} and not {"bin", "obj"}.intersection(path.parts):
            archive.write(path, Path("sched") / path.relative_to(sched))
digest = hashlib.sha256(package.read_bytes()).hexdigest()
(site / "SHA256SUMS.txt").write_text(f"{digest}  {package.name}\n")
html = Path("apps/download/index.html").read_text()
(site / "index.html").write_text(html.replace("{{size}}", f"{package.stat().st_size/1048576:.1f} MB"))

public = Path("artifacts/download")
public.mkdir(parents=True, exist_ok=True)
for name in (package.name, "Source.zip", "SHA256SUMS.txt", "index.html"):
    (site / name).replace(public / name)
