# Etervale 1.1 development — autonomous worlds and account portability

> **Development status:** experimental branch, based on the Android 1.0 Vulkan port. This document describes the current implementation, reproduction steps and remaining release gates. It does not announce a stable 1.1 release.

## Every new Android device needs the game assets

**Installing the APK alone is not enough.** The APK contains the managed client, native Vulkan runtime and compiled DesktopVK XNB content. It does not contain the original game asset collection. Transfer the authorized raw assets separately to **each** phone or tablet before starting the 3D game. Do not redistribute proprietary game assets without permission.

On a development machine, from the Etervale repository root, with exactly one authorized device connected:

```bash
adb devices
adb install --no-incremental -r /path/to/com.etervale.game-Signed.apk
# Launch the app once, then close it to create the app-specific directory.
PKG=com.etervale.game
REMOTE=/sdcard/Android/data/$PKG/files
adb shell am force-stop "$PKG"
adb shell mkdir -p "$REMOTE/assets"
for entry in assets/*; do
    [ "${entry##*/}" = GameServer ] && continue
    adb push "$entry" "$REMOTE/assets/"
done
adb shell du -sh "$REMOTE/assets"
adb shell df -h "$REMOTE"
```

The raw client asset collection used in the current tests occupies approximately 6 GiB. Allow additional space for the APK, generated caches, local database and Android itself. It includes `char`, `Field`, `Hud`, `Effect`, `cSelect`, `StartImage`, `image`, `sky`, `wav`, `weapons`, `summit` and other directories from the authorized asset tree. Preserve the directory hierarchy and case. Do not copy `assets/GameServer` into the client's raw asset directory: the embedded server reads its imported world catalog from SQLite and terrain from the existing client assets. Do not uninstall or clear application data to work around an APK signing mismatch; doing so may delete the local world and accounts. Always use a package signed with the installed application's signing key for updates.

When multiple devices are connected, select the intended serial explicitly for **every** ADB operation, for example:

```bash
adb devices -l
export ANDROID_SERIAL='<serial-from-adb-devices>'
adb get-state
adb shell getprop ro.product.model
```

With `ANDROID_SERIAL` set, the commands above target that device. Alternatively use `adb -s "$SERIAL"` on each command. Never accidentally install to or provision another connected device.

A client connecting to a PC or another phone needs the assets but not a copy of that server's database. Accounts and characters live in the server hosting the world. An offline host additionally needs a **schema-40 SQLite world database with the world catalog imported**, in its app-private `files/local-server/pristontale.db`. For this experimental Debug build, provision a clean, account-free catalog using `PristonTale.WorldImport` as described in the main README, then transfer it with `adb shell -T run-as`. Do not copy a production database, password hashes, or other players' accounts. Stop the application and verify no existing database is overwritten. `run-as` works for debuggable packages only; automatic provisioning and clean-install Release distribution are still pending.

### Provision a new offline world (Debug only)

From the repository root, use an unused database path and import the authorized authored server data. This is not the main PC world database:

```bash
DB="$PWD/data/android-seed/pristontale.db"
test ! -e "$DB" || { echo "Seed already exists; choose another path"; exit 1; }
mkdir -p "$(dirname "$DB")"
dotnet build tools/PristonTale.WorldImport -c Release -m:1 -warnaserror
dotnet run --project tools/PristonTale.WorldImport -c Release --no-build -- \
  import --sqlite "$DB" --source "$PWD/assets/GameServer" --assets "$PWD/assets"
sqlite3 "$DB" 'PRAGMA integrity_check; SELECT COUNT(*) FROM accounts;'
```

Verify integrity is `ok`, the account count is zero and the catalog import completed. Close the seed database, ensure there are no pending WAL writes, and select the target Debug APK device explicitly (`SERIAL` from `adb devices -l`). Launch and close the app once before provisioning. The following guards against replacing an existing local world:

```bash
(
  set -euo pipefail
  PKG=com.etervale.game
  adb -s "$SERIAL" shell am force-stop "$PKG"
  adb -s "$SERIAL" shell run-as "$PKG" mkdir -p files/local-server
  if adb -s "$SERIAL" shell run-as "$PKG" test -e files/local-server/pristontale.db; then
    echo "Existing world preserved; refusing replacement"
    exit 1
  fi
  test "$(sqlite3 "$DB" 'PRAGMA integrity_check;')" = ok
  test "$(sqlite3 "$DB" 'SELECT COUNT(*) FROM accounts;')" = 0
  adb -s "$SERIAL" shell -T "run-as $PKG sh -c 'umask 077; cat > files/local-server/pristontale.db.tmp'" < "$DB"
  LOCAL_SHA=$(sha256sum "$DB" | awk '{print $1}')
  REMOTE_SHA=$(adb -s "$SERIAL" shell run-as "$PKG" sha256sum files/local-server/pristontale.db.tmp | awk '{print $1}')
  test "$LOCAL_SHA" = "$REMOTE_SHA"
  adb -s "$SERIAL" shell run-as "$PKG" mv files/local-server/pristontale.db.tmp files/local-server/pristontale.db
)
```

Use the launcher to create the first account. The local server generates its own TLS certificate; do not distribute another world's certificate private key or database. Automatic seed provisioning for non-debug packages remains pending.

## Architecture and development history

The desktop and Android client share the same game code, MonoGame Vulkan runtime, content pipeline and server implementation. The embedded Android host uses the same .NET server and SQLite persistence as the desktop world. There is no separate lightweight server, account backend or central discovery service. The launcher offers offline play, joining a LAN server, joining an online server and local account/character management. Offline play starts the full server bound to `127.0.0.1` by default; the optional LAN sharing checkbox binds to `0.0.0.0`. Friends use the supplied endpoint and certificate pin, with copy/paste and share controls. The online/LAN client continues to use the existing TLS transport and ordinary game authentication. The embedded host is currently a Debug-only experimental feature, not a fully validated Release distribution.

Development milestones:

- Android Vulkan client port 1.0: SDL2 activity/soft keyboard, FAudio, compiled DesktopVK XNB in the APK, external raw assets. The 1.1 branch retains this foundation.
- Full embedded server: converted the server from the Web SDK to the generic host SDK; reused existing services, migrations, SQLite and TLS certificate handling. The native SQLite package remains pinned to the patched version. Startup loads the real terrain and catalog, and the local host is stopped when the game exits normally. Abrupt process death is still a separate reliability concern.
- Native launcher and server selection: local and LAN hosting use the same database; remote endpoints are entered manually, with separate address and pin fields and connection sharing. No automatic server discovery.
- Mobile usability: social HUD touch routing, help/information dismissal, character-name keyboard focus and in-game modal keyboard handling. The character selection keyboard was tested on-device; full social/HUD and desktop regressions remain to be rerun.
- Low-memory experiments: detect physical RAM below 3.5 GiB, disable expensive sky/shadow/weather work, use a 30 FPS cap, lower 3D texture mip levels, collect managed garbage between screens, and use a 25% internal scene resolution including character selection. The native Vulkan runtime uses lazy descriptor pools in 256-set blocks on Android, instead of reserving 16,384 sets per shader at initialization. The pool growth/destruction mechanism also changed on desktop and needs regression testing.
- Account portability: local account creation, TLS-verified remote registration, native JSON import/export, desktop administrator tool, and compatibility by explicit catalog version. The existing legacy importer remains available through its staged workflow.

### Build and installation for contributors

Follow the Android prerequisites and DesktopVK content preparation in the main README. Use the same installed signing identity for an update. After changing `monogame/runtime/src/vulkan/MGG_Vulkan.cpp`, rebuild the native runtime before packaging; rebuilding only the C# APK will otherwise reuse the old `.so`. The existing Android CMake build can be reused:

```bash
export ANDROID_HOME="$HOME/Android/Sdk"
export JAVA_HOME=/usr/lib/jvm/java-21-openjdk
cmake --build Android/EtervaleNativeRuntime/build/mgruntime --parallel 2
cp Android/EtervaleNativeRuntime/build/mgruntime/libmgruntime.so \
   monogame/runtime/bin/android-arm64/libmgruntime.so

dotnet build PristonTale.sln -c Release -m:1 -warnaserror
dotnet build tools/PristonTale.DevAccounts -c Release -m:1 -warnaserror
dotnet build Android/EtervaleAndroidGame/EtervaleAndroidGame.csproj \
  -t:SignAndroidPackage -f net10.0-android -c Debug -m:1 \
  -p:RuntimeIdentifier=android-arm64 -p:EmbedAssembliesIntoApk=true \
  -p:AndroidPackageFormats=apk -p:AndroidStripNativeLibraries=false \
  -p:EtervaleValidationLayer= -p:AndroidKeyStore=false \
  -p:AndroidSdkDirectory="$ANDROID_HOME" -p:JavaSdkDirectory="$JAVA_HOME" -warnaserror

APK=Android/EtervaleAndroidGame/bin/Debug/net10.0-android/android-arm64/com.etervale.game-Signed.apk
# Confirm the selected device and install the matching signed package.
adb devices -l
adb -s "$SERIAL" install --no-incremental -r "$APK"
```

Set `SERIAL` to the selected device identifier first. This incremental native build assumes dependencies and CMake configuration have already been prepared; use `Android/tools/fetch-externals.sh` and `Android/tools/build-android.sh` for the documented initial build. Keep the generated APK, `.so`, native dependencies, signing keys, game assets, account JSON, and SQLite databases out of Git.

## Account creation

### Local Android world

Select **Play offline** and choose **Create local account** or **Sign in**. The account is created in the existing local SQLite world using the game's `PasswordHasher` and normal player permissions. The normal in-game login and character creation screens remain authoritative. Alternatively, open **Manage characters** to create an account without starting the Vulkan client. A provisioned world database is required; this feature does not create the catalog or distribute assets.

### Remote server

Enter the address and the TLS SHA-256 certificate pin if the server uses a pinned self-signed certificate. The launcher performs an actual TLS handshake and checks the server hello before offering **Sign in** or **Create remote account**. Registration uses the same game TCP/TLS listener, not a new HTTP service. No credentials are sent before the certificate is verified. The normal game login is still required after registration.

Remote registration is **disabled by default**. An administrator may explicitly enable it on a PC server through its existing configuration:

```json
{"Accounts": {"AllowRemoteRegistration": true}}
```

Or set `Accounts__AllowRemoteRegistration=true` in the environment before starting the PC server. Restart the server to apply the setting. The native launcher can still sign in to older servers; the new registration opcode requires an updated server. Registration is limited to one attempt per connection, three attempts per account and five per IP per minute (including successful attempts), with a single concurrent registration operation. Existing login throttling stays separate. An Android LAN host does not enable remote registration automatically; create its accounts locally before hosting, unless its administrator explicitly configures registration in a subsequent build.

New usernames are 3–32 ASCII letters, digits, underscores or hyphens. Passwords need at least eight characters, at most 128 UTF-8 bytes and no control characters. Existing account login rules are unchanged. Account creation does not grant GM, tester or administrative privileges. Passwords are hashed using the existing PBKDF2 implementation.

## Account export and import

The native transport is a versioned JSON envelope, `priston.universal/2` with `kind: etervale-native-sqlite`. This is a proposed **new native extension**, not a claim that the existing upstream reader already supports version 2. It preserves the exact native SQLite state rather than reconstructing items from level, display name or legacy item codes. It is intended only for trusted, stopped, compatible SQLite worlds. The old `priston.universal/1` format remains supported separately by the existing staged legacy adapter.

The native envelope includes the stored character attributes, XP (the native signed 64-bit representation), level, tier, position, appearance, life/mana/stamina, inventory, equipment, skills, quests, premium state, starter gifts, help-pet state, timestamps, plus the account warehouse. The JSON state columns are preserved as strings exactly as stored in the database, including native item instance IDs, rolls, aging, specialization, revisions and serialized histories. No password, password hash, source account ID, GM flag or tester flag is exported. Character/account IDs and save sequences are assigned anew in the destination. World-specific clans, castle/Bellatra state, contacts, server logs, audit records and other players are not transferred. This is not a full-world backup or a move operation: the source account is left intact.

Import creates a new normal account with a new password. The compatibility contract is `databaseVersion: 40` and `catalogVersion: 1`, rather than a database-wide fingerprint. The native `catalogVersion` is a manually maintained compatibility declaration, independent of the APK and migration versions. Rebuilding identical item definitions with different auto-increment IDs, or having unrelated additional map entries, must not alone prevent transfer. Increment the catalog version when incompatible item codes, variants, definitions, or world-data semantics change. Matching versions do not prove that two custom catalogs actually match; the world administrator remains responsible for compatibility and provenance. A previous Android-to-PC export was refused by the old hash check even though all 1,631 item codes and all 1,679 definitions matched after excluding internal IDs. The catalogs also differed in some stage names. The catalog-version change has been prepared but its post-change integration and real-account roundtrip must still be confirmed.

Current native JSON envelope (illustrative structure, not an importable populated backup):

```json
{
  "schema": "priston.universal/2",
  "kind": "etervale-native-sqlite",
  "databaseVersion": 40,
  "catalogVersion": 1,
  "characters": [],
  "warehouses": []
}
```

Older native v2 files that contain `catalogSha256` instead of `catalogVersion` should be re-exported with the updated build. Only a trusted administrator who has independently established source compatibility should convert the metadata of an older backup. Never relabel an unknown catalog to bypass validation. The old `priston.universal/1` adapter remains separate. Existing accounts and character names are never overwritten. Duplicate native item GUIDs in owned inventory/equipment/warehouse state are refused, including collisions with the destination world. The importer checks the envelope, row shape, JSON types, basic character values and SQL constraints, but does **not** yet run every live simulation codec or validate all gameplay rules. A malicious JSON file can contain invented gold/items/stats. **Never automatically import a file from an untrusted player into an authoritative online world.** An administrator must establish provenance and approve the import, ideally first on a disposable staging copy. The password is requested out-of-band; it is not embedded in the file. The JSON contains private game data and should be stored securely.

### Android user interface

Close the game. Open **Manage characters** and select **Create local account**, **Import account and characters**, or **Export account and characters**. Android's document picker opens/saves the selected JSON without broad storage permissions. Export requires the account's current password; import requests a new account and password. If the local save journal is not empty, start and gracefully stop the world before exporting/importing. The launcher prevents starting a game while the account dialog/transfer is active. If Android destroys the launcher during the document picker, retry the operation; the pending selection is not persisted. Remote export over the game socket is not implemented in this patch; ask the remote world administrator to export the account using the following tool while the world is stopped.

### PC administrator

Stop the server cleanly first, and ensure the actual save journal is empty. Always specify the real database and save journal paths. Back up the destination SQLite database using SQLite's backup API before an import. Do not copy an active WAL database by copying just the main file.

```bash
dotnet build tools/PristonTale.DevAccounts -c Release -m:1 -warnaserror
umask 077
DB="$PWD/data/pristontale.db"
# Replace with the actual configured Database:SaveJournalPath.
JOURNAL="$PWD/Server/PristonTale.Server/bin/Release/net10.0/save-journal"
read -rsp 'Source account password: ' PASSWORD; echo
printf '%s\n' "$PASSWORD" | dotnet run --project tools/PristonTale.DevAccounts -c Release --no-build -- \
    transfer-export source_user account.json "$JOURNAL" --sqlite "$DB"
unset PASSWORD
read -rsp 'New destination password: ' PASSWORD; echo
printf '%s\n' "$PASSWORD" | dotnet run --project tools/PristonTale.DevAccounts -c Release --no-build -- \
    transfer-import new_user account.json "$JOURNAL" --sqlite "$DB"
unset PASSWORD
```

The destination account and names must be new to that world. For a desktop file-picker interface, run `python3 tools/PristonTale.DevAccounts/account-transfer-gui.py` after compiling DevAccounts; Python's Tkinter package must be installed (e.g. `python3-tkinter` on Fedora). Select the stopped world database and the correct journal, then choose **Export account** or **Import account**. The GUI calls the same CLI, rather than executing SQL supplied by the file. The import uses a single SQLite transaction with bound values and rolls back on failure. PostgreSQL account transfers, merge/rename, remote self-service export and legacy import directly in the Android picker are not yet implemented.

### Existing legacy importer (version 1)

Keep using the original adapter from [priston-account-reader](https://github.com/GabrielAsafe/priston-account-reader/tree/HEAD/integrations/etervale). It already has the `install.py` adapter installer and `stage.py` plan/apply workflow, including explicit item mappings and acceptance of recreated stats. Do not route a version-1 file through the native version-2 importer: the older backup lacks exact native state. Install the adapter into the local Etervale checkout, then run its `stage.py plan --help` and `stage.py apply --help` for the required `--repo`, `--db`, `--stage`, `--backup`, `--account` and `--mapping` paths. Use a stopped source database and a separate staging database; review unresolved items and recreated values before any promotion. The two import paths deliberately reject each other's schema. No raw SQL from a portable file is executed.

## Low-memory Android status and next optimization work

The Samsung SM-T505 test with 2679 MiB of system-visible RAM established that Vulkan works, but memory pressure remains severe. A temporary 25% internal resolution (500 × 300 on a 2000 × 1200 output), a 256-pixel 3D texture cap, no sky-library bootstrap, and lazy 256-set Vulkan descriptor pools allowed entry into the remote world. The tablet reached about 20 FPS temporarily, but a later process exit was reported; long-session stability is **not** established. This profile is not a final quality target. Do not advertise 3 GB support as certified. **Support for devices with limited memory remains open work for contributors.** The normal client worked in initial tests on the original Android test device, but the low-memory tablet only demonstrated initial world entry, not sustained play. Running the embedded server and client together uses additional memory and has not been validated on the tablet. A remote client is the appropriate first low-memory target. Devices below this memory class remain untested. No minimum RAM requirement or FPS guarantee has been established. The 25% internal resolution makes the world visibly blurry; the native window and HUD remain full-size. The game still reads the original asset files, and the current texture cap discards large mip levels **after** decoding and generating the original chain. This reduces retained textures but not the worst temporary decode allocation. Do not overwrite the original assets.

Next optimization order (after account validation):

1. Measure PSS, swap PSS, native Vulkan allocations and the per-step update allocation during field loading and movement. Distinguish item/terrain loading from skill effects; the existing `skills` timing category includes terrain, wings and held-item work.
2. Produce a separate optional mobile asset cache or downsample decoded textures before building the full mip chain. Preserve alpha masks, cutout coverage, sRGB/data formats, texture coordinates and HUD quality; do not mutate desktop assets. A cache built offline can avoid decoding original high-resolution images on-device. Verify visual correctness and item/field coverage.
3. Bound concurrent decoding and prepared texture/model queues, defer optional effects and preload only visible actors. Add explicit residency budgets and safe eviction across field transitions; never dispose an in-use GPU resource. Review native uniform buffers, VMA allocations and deferred destruction without weakening Vulkan synchronization.
4. Once memory headroom and long-session stability are verified, restore the internal scene resolution gradually (e.g. 50%, then 75%), compare image quality/FPS and repeat on the original phone and desktop. Do not blindly lower resolution further or change the original assets.

## Validation record and remaining release gates

Observed development results (November 2026; not a certification of every device):

| Area | Result |
| --- | --- |
| Desktop Release solution and DevAccounts build | Passed before catalog-version change |
| Android Debug ARM64 APK build | Passed before catalog-version change |
| Full embedded server, local login and PC/Android network connection | Passed initial on-device tests |
| SQLite synthetic native roundtrip, exact saved state, password refusal, fresh normal permissions, forced transactional rollback, duplicate/invalid character refusal and SQLite integrity | Passed after correcting schema-40 SQL; rerun on final revision |
| Real Android export and PC import | Export succeeded; old fingerprint rejected the destination. The catalog-version fix needs a repeat import and destination gameplay validation |
| Low-memory SM-T505 remote client | Reached the world after descriptor-pool change and temporarily about 20 FPS; later exited. Sustained play failed |
| Remote account registration | Implementation compiled; end-to-end TLS registration/refusal cases need confirmation |
| Android document picker import, Release trimming and clean install | Not fully validated |
| Desktop Vulkan regressions and other devices | Pending after runtime changes |

Reproduce the SQLite checks on a disposable test world from the repository root:

```bash
bash tools/PristonTale.DevAccounts/test-account-transfer.sh "$PWD/data/android-test/pristontale.db"
```

The branch remains experimental. A final .NET/Android build, a live remote registration test and a real populated account roundtrip remain mandatory. Run the supplied `test-account-transfer.sh` on a stopped test world; it makes disposable database copies and tests exact persisted JSON, fresh passwords/privileges, collisions, and rollback. Its synthetic item fixture is a serialization test, not a playable character or full simulation-codec test. Then perform a roundtrip with a real account that owns equipment, aged items, gold, skills and a warehouse, and verify login/world entry on the destination. Confirm wrong TLS pins reject registration, default-disabled registration refuses, existing login still works, and duplicate account names refuse. Never test import against a production world first. Release trimming, PostgreSQL transfer, remote export, clean installation, and prolonged low-memory play are separate pending gates.

### Low-memory reproduction and contributor acceptance criteria

Select the target device (set `SERIAL` from `adb devices -l`). Start with a remote PC server, not the embedded host. Record startup, login, character selection, first field, combat and field transitions.

```bash
adb -s "$SERIAL" shell cat /proc/meminfo
adb -s "$SERIAL" shell dumpsys meminfo com.etervale.game
adb -s "$SERIAL" shell dumpsys activity exit-info com.etervale.game
adb -s "$SERIAL" logcat -v time ETERVALE_BOOT:V ETERVALE_VK_MEMORY:I ETERVALE_PERF:V ETERVALE_3D:V AndroidRuntime:E lowmemorykiller:I '*:S'
```

The observed allocation category labelled `skills` reached roughly 123 MiB in one update; that category also covers equipment, wings and terrain, so it is not proof that a skill effect alone caused the problem. The first successful tablet world-entry session showed PSS near 757 MiB and swap PSS near 293 MiB at the end of the recorded sample. A subsequent longer session still ended. Use repeatable long-session tests and compare memory trends rather than declaring success at world entry. Target sustained play without Android low-memory kills, bound memory growth when changing fields, recover acceptable scene resolution and preserve desktop visuals and Vulkan correctness. Any proposed mobile cache must be generated from authorized user-supplied assets; it must not bundle proprietary assets in the public repository or APK.
