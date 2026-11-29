# Etervale

Etervale is a C# and MonoGame reimplementation of Priston Tale. Gameplay authority runs on the game server.
The server uses SQLite by default; PostgreSQL remains an option.

The game is online only. The client and server speak Etervale's own protocol over TLS on port 10009, and the server
is authoritative.

This README covers setup, build and run. Commands run from the repository root and use the Release configuration.
How the code works is documented in [docs/](docs/README.md).

## Requirements

- .NET 10 SDK.
- [Game data archive](https://drive.google.com/file/d/1b9z7PrSsWzTBY_O-uoIOw4bK-vwKq4p1/view?usp=sharing),
  **published 2026-11-07 at 02:45 (UTC-03:00)**.
- For the client: a GPU and driver with Vulkan 1.1 or later. The client uses MonoGame's Native platform on Vulkan
  through the fork in [monogame/](monogame/README.md); shaders compile with DXC on every platform (no Wine).
- The client's native runtime, built once per machine (see Build): on Windows, Visual Studio 2022 or 2026 with the
  "Desktop development with C++" workload, and Git; on Linux, cmake, make, a C++17 compiler, premake5, pkg-config, Git
  and the ALSA, PulseAudio and PipeWire development headers. The Vulkan SDK is not needed.
- Docker with Compose only if you choose PostgreSQL for the online server.

The game assets and authored world data are excluded from Git. `assets/` contains models, textures, audio, HUD
resources and INX animation data; `assets/GameServer/` contains the authored item, monster, NPC and field configuration
read by the importer. The MonoGame content build needs `assets/Hud/Fonts/DejaVuSans.ttf` (`tools/ui/build_font.py`, see docs/tools.md).

Expected layout:

```text
Etervale/
├── assets/
│   ├── char/
│   ├── Field/
│   ├── Effect/
│   │   └── Vfx/          (written by ptvfx import)
│   ├── image/
│   ├── sky/
│   ├── wav/
│   ├── Hud/
│   └── GameServer/
│       ├── OpenItem/
│       ├── Monster/
│       ├── NPC/
│       └── Field/
└── data/
```

The importer looks for `assets/GameServer/` or `GameServer/` in the working directory or an ancestor of its executable
and also accepts explicit `--source` and `--assets` paths. The client finds `assets/` by walking upward from its
executable; the server searches the working directory, then the executable directory, and their ancestors, unless
`Assets:Root` is set.

## Build

Build the MonoGame native runtime (`mgruntime`: Vulkan, SDL2, FAudio) once per machine, and again after any change
under `monogame/runtime/src`. It is written to `monogame/runtime/bin/<rid>/`, which is git-ignored; the client and the
regression runner copy it next to their executables, and their builds stop with these instructions when it is missing.

```powershell
# Windows (PowerShell): SDL2 and FAudio at the pinned commits, premake, MSBuild; about 5 minutes the first time.
powershell -ExecutionPolicy Bypass -File monogame/runtime/build-windows.ps1
```

```bash
# Linux and macOS.
monogame/runtime/build.sh
```

The Linux script is the fork's own and is used unchanged; see [monogame/runtime/README.md](monogame/runtime/README.md)
for its packages. Then build the solution and the importer:

```bash
dotnet tool restore
dotnet restore PristonTale.sln -warnaserror
dotnet build PristonTale.sln -c Release -m:1 -warnaserror
dotnet build tools/PristonTale.WorldImport/PristonTale.WorldImport.csproj -c Release -m:1 -warnaserror
```

`dotnet tool restore` installs the MonoGame content builder (`dotnet-mgcb`) of `.config/dotnet-tools.json`; the client
build compiles its shaders with the fork's effect processor (`monogame/pipeline`), which the solution builds first. The
standalone importer build is explicit because its Release output must be available for the `--no-build` commands below.

## Screenshots

<img width="1920" height="1033" alt="image" src="https://github.com/user-attachments/assets/d5978f70-be44-4e95-92c7-7af454e220f0" />
--
<img width="1920" height="1034" alt="image" src="https://github.com/user-attachments/assets/4f1d1923-ed92-4709-aa3a-d2fd44ff6d3c" />
--
<img width="1920" height="1034" alt="image" src="https://github.com/user-attachments/assets/5b0d2e28-a940-42ac-bfb2-8c0d67910756" />
--
<img width="1920" height="1036" alt="image" src="https://github.com/user-attachments/assets/edc99191-0b33-4653-9553-69b82c8600de" />

## Run: migrate, import, and connect

The server, importer and account tool share the SQLite file `data/pristontale.db`. The importer applies pending
migrations before importing and keeps accounts and characters on repeat runs; run `import` again after pulling new
migrations or data. SQLite runs in WAL mode, so `-wal` and `-shm` files appear next to the database while it is in use.

```bash
dotnet build tools/PristonTale.DevAccounts/PristonTale.DevAccounts.csproj -c Release -m:1 -warnaserror

dotnet run --project tools/PristonTale.WorldImport -c Release --no-build -- import \
  --sqlite data/pristontale.db \
  --source assets/GameServer \
  --assets assets

dotnet run --project tools/PristonTale.WorldImport -c Release --no-build -- verify \
  --sqlite data/pristontale.db

dotnet run --project tools/PristonTale.DevAccounts -c Release --no-build -- create-account demo change-me
dotnet run --project Server/PristonTale.Server -c Release --no-build
```

Write the client's effect data into `assets/Effect/Vfx/` (again after updating the game data or an authored effect):

```bash
dotnet run --project tools/PristonTale.VfxImport -c Release --no-build -- import assets
```

Run the client in another terminal and log in with the account you created:

```bash
dotnet run --project Client/PristonTale -c Release --no-build
```

The client connects over TLS to `serverAddress` in `client-settings.json` beside its executable (`localhost` by
default; `host`, `host:port` or `tcp://host:port`, port 10009 when left out). On its first start the server creates a
self-signed certificate at `data/server-certificate.pfx` and logs its SHA-256; a client on the same machine accepts it,
and a remote client (the game, `SmokeClient`, `LoadTest`) pins it with `host:10009?cert=<sha-256>`. Set `Network:Certificate:Path` (and
`Network:Certificate:Password`) to use a certificate of your own. The server applies pending migrations at startup but does not run the
importer, so import first. A migration, catalog or stage-collision load failure stops server startup; without assets,
pass `--Assets:AllowMissingTerrain=true` to run fields without terrain checks.

Configuration:

- Server host settings (`Server/PristonTale.Server/appsettings.json`, environment variables such as `Network__Port`,
  or command-line `--Network:Port=10010`) and the game settings in the `server_settings` table, read again every few
  minutes: [docs/server.md](docs/server.md).
- Client settings (`client-settings.json` beside the client executable, created with every key on the first start):
  [docs/client-settings.md](docs/client-settings.md).

### PostgreSQL

Start `docker compose up -d --wait`, then use `--postgres "<connection string>"` with the importer,
`--conn "<connection string>"` with `PristonTale.DevAccounts`, and set `Database__Provider=Postgres` plus
`ConnectionStrings__Postgres` for the server. `docker compose down` keeps the named volume; `docker compose down -v`
deletes that volume and its data.

## Validate

```bash
dotnet build tests/PristonTale.Tests -c Release -m:1 -warnaserror
dotnet run --project tests/PristonTale.Tests -c Release --no-build
git diff --check
```

The regression runner is a console program; `dotnet test` does not discover it. Benchmarks, asset probes, the smoke
client and the load test are described in [docs/testing.md](docs/testing.md) and [docs/tools.md](docs/tools.md).

## Android port

The Android client runs the same game code and MonoGame Native Vulkan renderer as the desktop client. It uses the
`arm64-v8a` ABI, SDL2 for the Android window and input, and FAudio for audio. It connects to the same authoritative
Etervale server over TLS; there is no offline mode or separate Android server. The actual client project is
[`Android/EtervaleAndroidGame`](Android/EtervaleAndroidGame/EtervaleAndroidGame.csproj), not the older bootstrap project.
The application ID is `com.etervale.game`.

### Android assets and account portability (experimental)

**The APK is not self-contained.** Authorized raw game assets must be transferred separately to the app-specific `files/assets/` directory on **every** new device. A local host also needs an initialized world database. See [Android installation and account portability](docs/android-account-portability.md) for the procedure, account operations, server registration configuration and low-memory limitations.

The port is under development. Debug builds have been tested on a physical ARM64 Android 12 device with a Mali-G57
GPU (OPPO CPH2065). Full-trim Release packages build successfully, and their native libraries and APK entries pass 16 KiB alignment
checks. On-device Release validation, runtime testing on a 16 KiB-page device and distribution signing are still
required. Other devices and GPUs have not been certified.

### Requirements (Android)

- An ARM64 Android device with Vulkan 1.1 or later, working Vulkan drivers and sufficient memory and storage for
  the extracted game data. The managed manifest declares API 24 as its minimum; the native build defaults to API 26,
  so use Android 8 (API 26) or newer for testing. The current managed target is Android API 36.
- A Linux build host (the commands below use Bash), with the desktop build requirements above, .NET 10 SDK and
  the Android workload, JDK 21, Android SDK platform 36, recent build-tools and platform-tools (`adb`), NDK
  `27.2.12479018`, CMake, Git, unzip and Python 3. The host also needs DXC through the repository's content pipeline.
- The game data archive linked in [Requirements](#requirements), extracted as `assets/` at the repository root.
  The assets are separate from the APK and are not included in Git. Import the server data and generate the VFX
  definitions as described in [Run](#run-migrate-import-and-connect) before testing.
- For ADB installation, enable Developer options and USB debugging on the device, connect it to the host and
  approve the device authorization prompt. Use `adb -s SERIAL` or set `ANDROID_SERIAL` if multiple devices are attached.

### Build from source

Use a checkout containing the Android integration. Run these commands from its root. Install the Android SDK
command-line tools first, and adjust the SDK and JDK paths to match your host:

```bash
export ANDROID_HOME="$HOME/Android/Sdk"
export JAVA_HOME=/usr/lib/jvm/java-21-openjdk
export PATH="$ANDROID_HOME/platform-tools:$ANDROID_HOME/cmdline-tools/latest/bin:$JAVA_HOME/bin:$PATH"
export ANDROID_NDK_HOME="$ANDROID_HOME/ndk/27.2.12479018"

dotnet workload install android
sdkmanager --licenses
sdkmanager 'platform-tools' 'platforms;android-36' 'build-tools;36.0.0' 'ndk;27.2.12479018'
```

Build the desktop native runtime and solution as described in [Build](#build), so the host content pipeline and
regression runner are available. The Android renderer uses the **DesktopVK** XNB files; do not use DesktopGL or
WindowsDX content. Build the same revision's content and regenerate VFX data after relevant changes:

```bash
dotnet tool restore
bash monogame/runtime/build.sh
dotnet build PristonTale.sln -c Release -m:1 -warnaserror
dotnet run --project tools/PristonTale.VfxImport -c Release --no-build -- import assets

export ETERVALE_CONTENT_ROOT="$PWD/Client/PristonTale/bin/Release/net10.0/Content"
test -f "$ETERVALE_CONTENT_ROOT/Fonts/UI.xnb"
find "$ETERVALE_CONTENT_ROOT" -name '*.xnb' -type f
bash Android/tools/fetch-externals.sh
JOBS=2 bash Android/tools/build-android.sh
```

The desktop runtime build fetches and patches its pinned SDL2 and FAudio sources. The Android fetch script checks
those revisions; it refuses to overwrite a different checkout. See [runtime build notes](monogame/runtime/README.md)
for the dependency pins and patches. The Android build script cross-compiles the static dependencies and runtime,
compiles the SDL Java bridge, copies content into staging and builds Debug. These generated artifacts are ignored:

| Path | Purpose |
| --- | --- |
| `monogame/runtime/bin/android-arm64/libmgruntime.so` | ARM64 Vulkan/SDL2/FAudio runtime |
| `Android/EtervaleSDL2Java/sdl2-android.jar` | SDL Java activity and JNI bridge |
| `Android/EtervaleAndroidGame/ContentStaging/` | DesktopVK compiled XNB assets |
| `Android/EtervaleAndroidGame/bin/` | Managed build outputs and APKs |

The staging script copies into the existing directory; use a fresh staging directory or move the old one aside
before replacing a content set, to avoid packaging obsolete XNB files. Rebuild after changing the native sources,
Java bridge, managed client or content as appropriate. Never substitute a desktop `.so` for the Android runtime.

To produce a self-contained, locally signed Debug APK for device tests, with the optional Vulkan validation layer
omitted:

```bash
dotnet build Android/EtervaleAndroidGame/EtervaleAndroidGame.csproj \
  -t:SignAndroidPackage -f net10.0-android -c Debug \
  -p:RuntimeIdentifier=android-arm64 -p:EmbedAssembliesIntoApk=true \
  -p:AndroidPackageFormats=apk -p:AndroidStripNativeLibraries=false \
  -p:EtervaleValidationLayer= -p:AndroidKeyStore=false \
  -p:AndroidSdkDirectory="$ANDROID_HOME" -p:JavaSdkDirectory="$JAVA_HOME" -warnaserror
find Android/EtervaleAndroidGame/bin/Debug -name '*-Signed.apk' -type f
```

Use the same command with `-c Release` for a locally signed Release diagnostic package. Release uses full trimming
and does not contain the Debug automatic-login test request handler. The locally signed package is not a distribution
release. For updates, set an appropriate increasing `versionCode` and `versionName` in the Android manifest and
matching `ApplicationVersion`/`ApplicationDisplayVersion` build properties; inspect the resulting package before
installation. Do not downgrade an existing installation or change its signing key to force an update.

### Install and provision the game files

Select the signed APK produced by the build (or a trusted prebuilt APK from the project maintainer). Check its package,
ABI, version and signature before installing it. The following examples use a single connected device:

```bash
adb devices
adb shell getprop ro.product.cpu.abilist
adb shell getconf PAGE_SIZE
TOOLS="$ANDROID_HOME/build-tools/36.0.0"
APK=/absolute/path/to/com.etervale.game-Signed.apk
"$TOOLS/aapt2" dump badging "$APK"
"$TOOLS/apksigner" verify --print-certs "$APK"
adb install -r "$APK"
```

Open the app once to create its app-specific storage and initial settings. If the game reports missing assets on this
first launch, provision them before starting again. Close the app before copying files or editing settings. The
normal storage location on the primary Android user is `/sdcard/Android/data/com.etervale.game/files/` (also exposed
as `/storage/emulated/0/Android/data/com.etervale.game/files/`). The launcher uses `GetExternalFilesDir(null)`, falling
back to internal app storage if external storage is unavailable; the actual root is logged under `ETERVALE_3D`.
On Android versions restricting file-manager access to `Android/data`, use authorized ADB rather than rooting the device.

From the repository root, copy the **contents** of the extracted `assets/` directory into the app's `assets/` directory:

```bash
REMOTE=/sdcard/Android/data/com.etervale.game/files
adb shell am force-stop com.etervale.game
adb shell mkdir -p "$REMOTE/assets"
(
  set -e
  for entry in assets/*; do
    [ "${entry##*/}" = GameServer ] && continue
    adb push "$entry" "$REMOTE/assets/"
  done
)
adb shell ls "$REMOTE/assets"
adb shell ls "$REMOTE/assets/Hud/Manifests/atlas.json"
adb shell ls "$REMOTE/assets/cSelect/Login.smd"
```

The expected layout is:

```text
Android/data/com.etervale.game/files/
├── assets/
│   ├── char/
│   ├── Field/
│   ├── Effect/          (including generated Vfx/ and original sky resources)
│   ├── image/
│   ├── cSelect/
│   ├── sky/
│   ├── wav/
│   └── Hud/
│       ├── Manifests/atlas.json
│       └── Textures/
├── client-settings.json
├── mobile-controls.json          (created when controls are saved)
└── mobile-skill-shortcuts.json   (created when shortcuts are saved)
```

Preserve all other directories required by the supplied game data. Do not create `assets/assets/`, rename the
original directories or copy only a subset of the game data. `GameServer/` and the server database are for the host,
not required by the Android client; if included in the source archive, they need not be transferred to the phone.
The command above skips the top-level `GameServer/` directory. Transfer only authorized client assets. Keep proprietary game data and credentials out of Git and APKs. Distribution of
separate game data is subject to its own licensing terms.

Compiled XNB files are packaged under `assets/Content/` inside the APK. The content provider also accepts optional
external overrides under `files/Content/` (capital C), with external files taking precedence. For normal testing use
only the packaged XNB files; stale external overrides can hide content changes. Do not copy compiled XNBs into the
raw `files/assets/` tree or copy native libraries into it.

An update with `adb install -r` normally preserves app files if the signing identity matches and the version is
accepted. Uninstalling or clearing app data may delete both the game files and local preferences. Back them up first;
never clear data or uninstall to work around a signature conflict without the owner's approval.

### Connect to a server

Start a reachable Etervale server with imported game data and a valid test account using the server setup above.
The phone must be able to reach the server over TCP port 10009 (or its configured port). `localhost` on the phone
refers to the phone, not your computer. Use the server's LAN address or DNS name and the SHA-256 pin of its TLS
certificate, obtained from a trusted source such as the server's startup log. Do not disable certificate validation.

The first launch seeds `client-settings.json` if absent; subsequent launches preserve it. With the game closed,
edit only the `serverAddress` field of the generated file, retaining all other settings. For example:

```bash
adb pull "$REMOTE/client-settings.json" ./android-client-settings.json
# Edit serverAddress to tcp://YOUR_SERVER:10009?cert=YOUR_TRUSTED_SHA256_PIN
adb push ./android-client-settings.json "$REMOTE/client-settings.json"
```

Keep a separate backup of the original file and do not commit the edited configuration. The repository also provides
`Android/tools/configure-oppo.py --host YOUR_SERVER --port 10009 --pin YOUR_TRUSTED_SHA256_PIN`, which backs up the
current JSON and asks for confirmation before writing it; it expects the standard external path above. Then open the
app and log in normally. See [client settings](docs/client-settings.md) and [server settings](docs/server.md).

### Controls and graphics

The left circular stick moves the character; the right stick (GIRO) rotates the camera. Dragging on the world also
rotates the camera, and a two-finger pinch zooms. Tap an enemy to select it without attacking, or use ALVO to cycle
nearby enemies. Tap a ground item or use ITENS to cycle nearby drops; the selected item's name is highlighted.
LOOT picks the selected item (if none is selected, the first press selects the nearest item). Existing range,
reachability and server-side pickup rules still apply. ATACAR and SKILL use the selected combat target and the
assigned left/right skills. F1–F8 select assigned skills; the skill window provides shortcut assignment.

Use MENU → EDITAR HUD to move controls, GUARDAR to save, and REPOR to restore defaults. MENU → PAD adjusts size,
opacity and handedness. MENU → CONFIG opens graphics and preferences; MENU → METRICAS toggles performance metrics.
The three scene resolutions are High (100%), Medium (75%) and Low (50%); the HUD is rendered at display resolution.
Realistic sky and shadows are optional and can be toggled independently of the resolution preset. The phone's
orientation controls landscape and portrait; touch coordinates follow the actual viewport.

### Test and diagnose

Run the host regressions and GPU shader verification with the desktop native runtime and matching content:

```bash
dotnet build PristonTale.sln -c Release -m:1 -warnaserror
dotnet run --project tests/PristonTale.Tests -c Release --no-build
dotnet run --project tests/PristonTale.Tests -c Release --no-build -- --verify-shaders \
  "$PWD/Client/PristonTale/bin/Release/net10.0/Content"
git diff --check
```

On the phone, test a cold launch, TLS login, roster selection, entering the first map, simultaneous sticks and
camera gestures, enemy and item targeting, pickup, inventory, skill shortcuts, chat/keyboard and HUD persistence.
Rotate landscape → portrait → landscape, test all three scene resolutions with classic and realistic sky/shadows,
then test field transitions, combat, background/resume and a clean logout. Repeat with the actual Release package
on an authorized compatible installation; Debug results do not prove Release behavior.

For the rotation regression with no stored login credentials, enter gameplay manually, enable METRICAS, select AA
Off, unlimited FPS, VSync off and shadows off, and remain at the same location. The host runner prompts for readiness:

```bash
python3 scripts/android/regression.py --manual-rotation --settle 60 --seconds 45 \
  --out ./artifacts/android-regression
```

It saves `summary.txt`, `report.json` and local logcat output. Use the same scene, orientation, graphics settings and
settling time for before/after comparisons. `scripts/android/regression_e2e.py` supports Debug-only automatic login,
rotation and graphics scenarios with an explicit `--expected-version` matching the installed APK's version code.
It rejects non-debuggable packages or packages without working `run-as` before sending a request. Set the test
account through the private environment variables `ETERVALE_TEST_USER`, `ETERVALE_TEST_PASS` and
`ETERVALE_TEST_CHARACTER`; never put them in command lines, committed files or published reports.
For example, with version 73 installed and the test environment already set:

```bash
python3 scripts/android/regression_e2e.py --expected-version 73 --scenario rotation \
  --scale 100 --sky off --aa Off --settle 60 --seconds 45 --out ./artifacts/android-regression
python3 scripts/android/regression_e2e.py --expected-version 73 --scenario mobile_graphics \
  --graphics-orientation any --aa Off --out ./artifacts/android-regression
```

Do not enable automatic login in Release. Install the locally signed Release package over a compatible Debug
installation only when the signing certificates match; log in manually, verify the HUD, rotation, graphics settings,
background/resume, screen lock/unlock, logout and reconnect. Run the same smoke test on a real 16 KiB-page device
or compatible Vulkan emulator. An ELF/ZIP audit alone is not a runtime test. Distribution signing must use a
maintainer-controlled keystore and a separate clean installation when the existing signing identity differs.

Startup and performance logs:

```bash
adb logcat -v threadtime -s ETERVALE_BOOT:I ETERVALE_PERF:I ETERVALE_3D:I
# For a crash, collect diagnostics without clearing the device logs or changing the game:
bash Android/tools/collect-crash.sh ./artifacts/android-crash
```

The startup markers report elapsed time from managed Activity entry through HUD preparation, sky bootstrap,
login, character-select scene/roster preparation and the first field/frame. Overlapping intervals are not additive.
The observed roster response includes time spent before polling; it is not pure network latency. Review logs for
private data before sharing; publish only small summaries, package/device details and relevant error excerpts.
A zero validation-error count without the Vulkan validation layer is not proof of Vulkan correctness.

### Release checks and distribution

Check every packaged native library, not just `libmgruntime.so`, for ARM64 and 16 KiB-compatible ELF load segments.
Check the APK signature and ZIP alignment as well. For example, with `APK` and `TOOLS` set as above:

```bash
"$TOOLS/apksigner" verify --print-certs "$APK"
"$TOOLS/zipalign" -c -P 16 -v 4 "$APK"
READELF="$ANDROID_NDK_HOME/toolchains/llvm/prebuilt/linux-x86_64/bin/llvm-readelf"
AUDIT=$(mktemp -d)
unzip -q "$APK" 'lib/*/*.so' -d "$AUDIT"
find "$AUDIT/lib" -type f -name '*.so' -print -exec "$READELF" -h -lW {} \;
adb shell getconf PAGE_SIZE
```

Inspect each ELF's `Machine` (AArch64), `PT_LOAD` alignment (at least `0x4000`) and segment offsets/addresses for
16 KiB congruence. A successful ZIP alignment check alone is insufficient. Remove the temporary audit directory
when finished. Repeat actual startup and gameplay on a device with 16 KiB pages; a 4096-byte device cannot validate
that runtime path. Release builds must be non-debuggable, free of the optional validation layer, and tested without
automatic login. A locally debug-signed Release diagnostic build is not a substitute for distribution signing. Use a maintainer-controlled distribution keystore and increasing version code for the final signed
package, keep key material and passwords private, and verify the finished APK before distribution. The current
native build may still emit upstream C++ warnings; the managed Release build has passed with warnings as errors.
See the project [license](#license) for source distribution and separate asset licensing requirements.

## Documentation

- [docs/README.md](docs/README.md): index of the code documentation and which doc to read for each task.
- [AGENTS.md](AGENTS.md): repository working rules for contributors and coding agents.

## AI-assisted development

From commit
[4ec9359](https://github.com/bencz-games/Etervale/commit/4ec935952be896286425ba3de01ff9b454a20472) onward (every class
skill for tiers 1-4, NPC services and the night lighting, dusk haze and HUD fixes), Etervale is developed with the help
of AI tools. The earlier commits were written without them. This note describes how Etervale is developed only, not
MonoGame or the other projects it builds on.

Opinions on AI-assisted development differ, and every one of them is respected.

## License

The project's original source code is licensed under the GNU General Public License, version 3 only
(`GPL-3.0-only`). See [LICENSE](LICENSE).

Public forks and other distributed modified versions must keep the GPLv3 license and make the corresponding source
code available to their recipients. Distributing binaries also requires providing the corresponding source as
specified by GPLv3. Private forks and modifications used only internally do not have to be published. Running a
modified server for remote players, without distributing the server program, does not by itself trigger GPLv3's
source-sharing requirement.

This license does not grant rights to separately supplied game assets, original reference source, or third-party
dependencies. Those remain subject to their own terms.

### Third-party models

Models in the separately supplied assets that require attribution:

- Mythcreature NPC (`char/npc/Mythcreature/Mythcreature.glb`): "Mythcreature round 4 - 3D Editor (with Sound)" by
  Carl Damy (https://sketchfab.com/Escou), from
  https://sketchfab.com/3d-models/mythcreature-round-4-3d-editor-with-sound-571ef25a0bcd4972bcb941098edc85b4, licensed
  under CC BY 4.0 (https://creativecommons.org/licenses/by/4.0/); used unmodified.


### Etervale 1.1 — Autonomous Worlds (experimental)

The Android port now includes an embedded game server,
offline and LAN worlds, TLS-verified remote connections,
account registration, and native character import/export.

**The APK is not self-contained.** Authorized raw game assets
must be transferred separately to every new device.

**Low-memory device support remains incomplete.**
Contributions to memory management, mobile asset optimization
and rendering performance are welcome.

See [Android installation and account portability](docs/android-account-portability.md)
for setup, development history, features, validation results
and remaining limitations.
