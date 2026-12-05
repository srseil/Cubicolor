# Releasing on Steam

App 454190. What is known, how a build is uploaded, and what is left to do in Steamworks.

## What is known

Checked 2026-11-22 against Valve's public docs, SDK 1.65's headers, the app's public configuration
(api.steamcmd.net) and this Mac's Steam client.

- **Depots today** (public build 2752730, 2018): 454191 Windows 32-bit, 454192 Windows 64-bit, 454193 macOS,
  454194 Linux 32-bit, 454195 Linux 64-bit.
- **Launch options today:** macOS `Cubicolor.app/Contents/MacOS/Cubicolor`, Linux `Cubicolor`, Windows
  `cubicolor.win64.exe` and `cubicolor.win32.exe`, plus a leftover Linux one on the branch `test`. Launch options
  belong to the app, not to a build, so players on an old build on a beta branch start through the same ones. The
  new macOS and Linux builds fit them as they are.
- **Achievements** COMPLETE_NORMAL, COMPLETE_SMART and COMPLETE_GENIUS exist under exactly these names.
- **The packaged game talks to Steam** (2026-11-22, started with `SteamAppId=454190` in the environment, on an
  account that owns it): it is recognised, and reads the language and the three achievements. Granting one
  works (2026-11-30, Windows): `--achievement smart grant` went through the game's own unlock, the profile showed it,
  and `--achievement smart clear` took it away again; the same on Linux (2026-12-05), where Steam showed the unlock
  and the clearing run read it back as held. Snap Steam keeps its client under its own home, so from a terminal the
  game runs with `HOME=~/snap/steam/common` as well as `SteamAppId=454190`. Steam uploads stats as the game exits, and defers a store that
  comes within about a minute of the last (`stats_log.txt` in Steam's logs).
- **Steam reports `english`** there. English is the only language Steamworks lists for the game, and Steam's answer
  comes before the system's, so the ten languages must be listed by the time the update goes out.
- **Cloud:** quota 0, one rule (`savestates/*.xml`) with a macOS override.
- **The old versions shipped the files they save to**, without a flag to protect them: the macOS and Linux depots
  `savestates/savestate.xml` and `config/config.xml` beside the executable, the Windows ones `project.godot`.
  `packaging/steam/legacy` has the same three, byte for byte (a test compares the checksums). What Steam does on update with a file
  that leaves a depot is not in Valve's docs; the depots therefore keep them, marked `userconfig`, which the
  docs say an update can't override. Only a beta-branch update from the public build can prove it.
- **The update keeps the saves, on macOS** (2026-11-22): from the 2016 build with three levels solved and the music at
  40, switching to the beta branch left both files byte for byte as they were, and the new version started from Steam
  with the levels and the volumes, and left the files alone.
- **Going back to build 2752730 resets the old saves, on macOS** (same day): Steam put its own copies of both files over
  the player's, which the 2018 build doesn't flag. The new version's progress lies elsewhere and is safe, but whoever was
  updated and hasn't started the new version yet would lose everything. **So `default` is never rolled back to 2752730,
  and that build is never offered as a branch.** `packaging/steam/old_454190.vdf` is the same content with the files
  flagged, for both. Tested on macOS and Windows: from the new version to this copy, Steam left the files alone.
  Linux still needs its test.
- **The update keeps the saves, on Windows** (2026-11-30): from the 2018 build with six levels solved and music and
  sound at 60, switching to the beta left `progress.bin` and `project.godot` byte for byte as they were; the new version
  started from Steam with the six levels and both volumes, and only read the files. Back on `legacy`, Steam left them
  alone too, and the old version showed its six levels (it never read its settings back). The overlay needed a fix: it
  draws when a frame is presented, and an idle menu presented none. macOS needed the same fix (2026-12-05): Steam
  inserts `gameoverlayrenderer.dylib`, which hooks Metal's `presentDrawable:`.
- **The update keeps the saves, on Linux** (2026-12-05, Steam from Ubuntu's snap): from the 2016 build with three
  levels solved and music and sound at 60, the new version on the beta started from Steam with the three levels and the
  imported settings, and Steam's overlay opened over it. Going back to 2752730 reset both files, as on macOS; the
  protected copy of the Linux depots (`old_454190_linux.vdf`, downloaded with Steam's console on Linux, which keeps the
  executable flags) is for the way back: from the 2016 build with three levels and both volumes at 70, through the
  beta, to `legacy`, Steam left both files as they were, and the old version showed its levels and volumes. Snap Steam starts the game in Steam Runtime 2 (soldier), whose container
  takes the system's glibc when that is newer.
- **Without a ticked box for 64-bit macOS, Steam doesn't install the game on a current macOS.** The one for Intel is
  ticked since 2026-11-22, which holds for the old version too (it runs under Rosetta).
- **Steam starts the universal app as x86-64** on Apple silicon, under Rosetta, though Steam itself runs natively,
  and still with the Apple silicon box ticked and published (2026-12-05): the native client spawns it as Intel code
  itself, and uses the box only for the platforms the app is valid on. The depot (all CPUs) and the launch option
  (any architecture) don't change it. So the game, started under Rosetta, executes itself again in place as Apple
  silicon code before anything else (`Platform/Mac/Rosetta.cs`): same process, which Steam watches, and same
  environment, which carries the overlay. From Steam it then runs as Arm64, overlay included (build 27171146).
- **macOS signing.** Steam-installed files carry no quarantine attribute (checked on an unsigned game Steam
  installed on this Mac), so Gatekeeper doesn't look at them, and the ad hoc signature Apple silicon needs is
  enough to run. Valve's docs require notarizing for applications new since October 2019; Cubicolor is from 2016.
  Not notarized, the "App Bundles Are Notarized" box in Steamworks stays off. Distributing outside Steam would
  need a Developer ID and notarizing.
- **Old saves inside the bundle** break its seal, but not the game: started directly, as Steam's launch option
  does, and through macOS's launcher, it runs and imports them.
- **Ad hoc and hardened runtime don't mix:** macOS then refuses to load `libsteam_api.dylib`. `package.sh` uses the
  hardened runtime only with a real identity, with the two entitlements Valve names for the overlay.

## Building and uploading

The Steamworks SDK goes into `packaging/steam/sdk`, which git ignores: unpack Valve's zip there, so that
`redistributable_bin` is directly inside (1.65 now, from HoleInNone's `steamworks_sdk_165.zip`). Its macOS, Windows
and Linux libraries have every function the game calls; a test checks the one of the system it runs on.

```bash
packaging/macos/package.sh
packaging/steam/content.sh artifacts/macos/Cubicolor.app
```

Windows is packaged on the laptop, in Git Bash, with the same SDK in `packaging/steam/sdk`; its folder
(`artifacts/windows/Cubicolor`) is then copied beside the Mac's package and both are laid out together, since one app
build uploads every depot it lists. The Windows depot is in `app_454190.vdf` since 2026-11-30, once that port was
played and checked.

```bash
packaging/windows/package.sh
packaging/steam/content.sh artifacts/macos/Cubicolor.app artifacts/windows/Cubicolor
```

Linux is packaged on the laptop too (Ubuntu), with the SDK in `packaging/steam/sdk`, and its folder
(`artifacts/linux/Cubicolor`: `Cubicolor`, `libsteam_api.so`, `assets`) laid out with the others in the same way. The
Linux depot (`depot_454195_linux.vdf`) is in `app_454190.vdf` since 2026-12-05, once that port was played and checked.

```bash
packaging/linux/package.sh
packaging/steam/content.sh artifacts/macos/Cubicolor.app artifacts/windows/Cubicolor artifacts/linux/Cubicolor
```

For the beta test, the Linux depot alone (as Windows' went up from Windows), from `packaging/steam` with the SDK's Linux
`steamcmd` (`chmod +x` once for `sdk/tools/ContentBuilder/builder_linux/steamcmd.sh` and the `linux32/steamcmd` beside
it):

```bash
packaging/linux/package.sh
packaging/steam/content.sh artifacts/linux/Cubicolor
cd packaging/steam && sdk/tools/ContentBuilder/builder_linux/steamcmd.sh +login <account> +run_app_build "$PWD/app_454190_linux.vdf" +quit
```

Steam from Ubuntu's snap runs its games with `~/snap/steam/common` as their home, so their saves and log are in
`~/snap/steam/common/.local/share/Cubicolor` rather than `~/.local/share/Cubicolor`.

The Linux executable needs the glibc it was built against, or newer (`package.sh` prints which; 2.34 from Ubuntu
26.04, the floor decided on: a build that needs more isn't uploaded). Steam runs a native game on the system's own libraries unless Steamworks sets it to a Steam Linux Runtime
container, so the game's "Linux runtime" stays the default (`docs/port-plan.md` §9.17).

Then, in `packaging/steam`, with the SDK's `steamcmd`, which needs `chmod +x` once for it and `steamcmd.sh` (it asks for
the password and the Steam Guard code):

```bash
sdk/tools/ContentBuilder/builder_osx/steamcmd.sh +login <account> +run_app_build "$PWD/app_454190.vdf" +quit
```

`Preview` is `1` until the manifests it writes have been read. The macOS one ran on 2026-11-22: the old save files are
in it, where they were, flagged `userconfig`, and unchanged from the live build.
Never commit the SDK or its libraries, and never ship `steam_appid.txt`.

The protected copy of the 2018 build (`old_454190.vdf`) holds all five depots, each as Steam's console downloads it
(`download_depot 454190 <depot> <manifest>`, the manifests in the app's public configuration), in a folder of its own
in `artifacts/steam/old`: `macos` (with `Cubicolor.app` in it), `windows32`, `windows64`, `linux32` and `linux64`.
The Linux ones are downloaded on the Mac: Steam on Windows drops the executable flag of the launcher, Java and its
libraries. Their save files are byte for byte the ones in `packaging/steam/legacy` (checked 2026-11-30).

**A build that leaves depots out** is merged, when set live, into the build already on that branch: its depots replace
those, the others stay as they were (the preview Steamworks shows before "set live" lists each depot's manifest
before and after). So each platform can be uploaded from its own machine: `app_454190_windows.vdf` and
`old_454190_windows.vdf` carry only Windows, `app_454190_linux.vdf` only Linux (2026-12-05: on `beta` 27168621, the
new macOS, Windows and 64-bit Linux builds and the old 32-bit Windows and Linux; on `legacy` 27168865, the 2016 and
2018 builds with the saves protected on every system, the Linux depots from `old_454190_linux.vdf`).
**Before any build goes to `default`:** read in Steamworks which depots the merged build holds.

## Left to do in Steamworks

Menu names are from Valve's docs (2026-11-22). Settings go live for everyone, on the old build too, as soon as they are
published; builds are separate, and only go live where they are set live.

### Now

1. An account for uploads with "Edit App Metadata" and "Publish App Changes To Steam", and Steam Guard. Valve
   suggests one of its own with only these.
2. Log in with `steamcmd` once; then the preview build can be run and its manifest read.

### For the beta test

3. On the Builds page, "Create new app branch", twice: one for the new build, with a password, and one for the
   protected copy of the 2018 build.
4. Upload (`Preview` `0`), set the build live on the new branch, and check which depots it holds.
5. Done on macOS (2026-11-22), Windows (2026-11-30) and Linux (2026-12-05), with the protected copy on the way back;
   the overlay works on all three (on macOS since build 27170693, 2026-12-05: before it, the overlay opened unseen
   over an idle menu and held the controls until it closed), and an achievement is granted on all three.
6. Steam Cloud, for `progress.txt` only (decided 2026-12-05, Stefan): `settings.txt` stays on each machine, as it
   holds what belongs to one (fullscreen, VSync, volumes, keys), syncing it would bring Steam's conflict prompt with
   every change on two machines, and without it a new machine still imports the old version's settings once. The
   language follows Steam's anyway. `log.txt` is not synced. **With the release, not before** (decided 2026-11-30,
   Stefan): Cloud settings only take effect when published, even for developers only, and publishing takes everything
   pending with it, item 7's languages included. Test it on the beta just before `default` changes. Entered on
   2026-12-05, unpublished, with "developers only" still ticked: 10 MB and 10 files (Steamworks' minimums; the file is
   under 1 KB), the rule `progress.txt` in `Cubicolor` under WinAppDataRoaming, cross-platform, and the overrides
   WinAppDataRoaming to MacAppSupport on macOS and to LinuxXdgDataHome on Linux, with no path added. The 2016 rule and
   its macOS override were edited into these, so none is left. Published with the Steamworks settings on 2026-12-05,
   still for developers only. Tested the same day on macOS, from the beta started by Steam, on an account that owns
   the game (Steam's console: `testappcloudpaths 454190` and `set_spew_level 4 4`, again after each restart of
   Steam): on exit Steam found `~/Library/Application Support/Cubicolor/progress.txt` through the override and uploaded
   it, and nothing else; with that file and Steam's `remotecache.vdf` for the game moved away, as on a new machine,
   Steam downloaded it at the next start and the game showed the progress. Steam leaves a `steam_autocloud.vdf` of its
   own in the folder. A conflict prompt at start about the controller layout is Steam Input's own cloud (app 241100),
   not the game's. Windows and Linux are untested. With the release (2026-12-05): "developers only" unticked and
   published, and Steam Cloud ticked under the store page's supported features and published.

### For the release

7. Base languages on the Manage Depots page: the ten, and Latin American Spanish, which reads the Spanish table.
   The store page's languages and texts are set apart from them, and the achievements' under Achievement Localization.
   Both were entered on 2026-11-23 (the Publish tab's differences: "stats" and "common") and published with the
   Steamworks settings on 2026-12-05; they list the languages for the old version too, which is English only.
8. Launch options: the one on the branch `test` (`godot.x11.tools.64`) deleted and published on 2026-12-05. The
   Windows executable is named `cubicolor.win64.exe` (`packaging/windows/package.sh`), so the four left fit both the
   old and the new build.
9. The 32-bit depots (454191, 454194) keep the old version (decided 2026-11-30, Stefan): Godot on Windows, Java on
   Linux. No build uploads them, so merging keeps what they hold, launch options and saves included. Valve ended
   Steam on 32-bit Windows in 2026. Check before the release that the merged build on `default` still lists them with
   their 2018 manifests. Checked on 2026-11-23: both depots are limited to 32-bit systems and the 64-bit ones to
   64-bit systems, and so are the two Windows launch options, so a 64-bit system never installs or offers the old
   version beside the new one. The one Linux launch option, `Cubicolor`, serves both architectures, so the new Linux
   executable keeps that name.
10. The store page (Edit Store Page). Saved changes stay a draft until Publish, which sends the whole draft at once.
    **Published on 2026-12-05** and checked on the live page, while `default` still delivers the 2016 build. The
    Steamworks settings were published the same day: the achievements' translations, the base languages (item 7) and
    Cloud for developers only. As read on 2026-11-23:
    - **Description:** English only, from 2016, and it says 50 levels; the game has 48. The corrected text and its
      translations are in `docs/store-texts.md`, and saved in the store page draft on 2026-11-23 (Spanish in both
      Spanish fields), not published.
    - **Supported languages:** the ten ticked (interface only) in the draft on 2026-11-23. Latin American Spanish is
      not ticked: Steamworks asks for both Spanish variants only when each has its own translation, and ours is
      Spain's. Its description field still holds the Spanish text, and the depot's base languages still give Latin
      American players the Spanish table in the game (step 7).
    - **System requirements:** the live page reads Vista and OpenGL ES 3.0. The draft holds the minimums in this
      table since 2026-12-05 (first entered 2026-11-23 from the macOS build alone), English only (Steam shows English
      where a language has none). The memory is 512 MB: over the whole playthrough at 1920×1080 the game peaks at
      158 MB on macOS, about 140 MB on Windows and 218 MB on Linux.

      | | Windows | macOS | Linux |
      |---|---|---|---|
      | OS | Windows 10 version 1703 or later, 64-bit | macOS 12 Monterey or later | 64-bit, glibc 2.34 or later (Ubuntu 22.04, Debian 12, Fedora 35, SteamOS 3) |
      | Processor | 64-bit, with SSE4.2 (Intel since 2008, AMD since 2011) | Apple silicon or Intel | As Windows |
      | Memory | 512 MB RAM | 512 MB RAM | 512 MB RAM |
      | Graphics | Direct3D 10 class (feature level 10.0) | Any Mac that runs macOS 12 (Metal) | Vulkan 1.3 (Mesa 22 or NVIDIA 510 and later) |
      | DirectX | Version 11 | | |
      | Storage | 100 MB | 100 MB | 100 MB |

      Windows 10 1703 is the oldest with DirectWrite's font sets and per-monitor scaling as the game uses them; SSE4.2
      is NativeAOT's default for x64 (x86-64-v2), never tried on an older processor. The Windows folder is 34 MB, the
      universal app 41 MB; 100 MB leaves room for both. Linux (2026-12-05): the folder is 35 MB, the whole
      playthrough peaks at 218 MB; Vulkan 1.3 leaves out Intel GPUs older than Skylake (Mesa gives those 1.2).
    - **Features:** single-player and achievements are set. Steam Cloud only once it works (step 6).
    - **Controller support:** the questionnaire was never started. Xbox controllers are read natively on Windows
      (XInput); Xbox, PlayStation and Nintendo controllers natively on Linux (evdev); others through Steam Input, which
      presents them as one (step 12).
    - **Accessibility:** the questionnaire, optional.
    - **Developer, publisher, website and support:** "Stefan Seil" as developer and publisher (was Moltenplay),
      `https://srseil.com` as the website and `support@srseil.com` as the support email, in the draft since
      2026-11-23. That address has to work before the release. A Steam developer page for the new name can be linked
      later.
    - **Graphical assets:** rendered by the game (`--art <dir>`). In the draft since 2026-11-23, as standard assets:
      header, small, main and vertical capsules, page background, and the library capsule, header, hero and logo, and
      the five new screenshots (marked suitable for all ages) in place of the six from 2016. The library logo sits
      at the bottom left of the hero (set 2026-12-05 in the positioning tool, a pop-up that also opens as a tab at
      `admin/game/librarylogoeditorpopup/454190`). The library crops the hero's top and bottom to its window, so the
      hero keeps its board in the middle band; the one with the board there replaced the first the same day.
    - **Trailer:** `tools/trailer/make.sh` (48 s, 1080p60; the same file on every run). Uploaded on 2026-11-23 as
      "Cubicolor Trailer 2.0" and converted the same day. The live store page still shows only the 2016 trailer and
      screenshots, so a new trailer, though marked visible, waits for Publish like the rest of the draft. It is in
      the category General/Film and shows before the screenshots; the 2016 trailer is deleted from the draft (still on
      the live page until Publish). Its music is Kevin MacLeod's, CC BY 3.0: the credit is in the store page's legal
      notes (English only, in the draft since 2026-11-23). Typographic quotes there, as that field stores straight
      ones as `&quot;`.
    - **Achievements:** names and descriptions in the ten languages (`docs/achievement-texts.md`), saved in
      Steamworks on 2026-11-23 through the localisation CSV of Stats & Achievements (Spanish in both Spanish
      columns). Live once the Steamworks settings are published.
    - **Steam Deck:** now that Linux runs, a compatibility review can be requested.
11. Supported operating systems, in the application's general settings: the box for Apple silicon binaries on macOS, with
    the release and not before, since the old version has none. Ticked and published on 2026-12-05. Steam still
    starts the game under Rosetta (see "What is known"); the game leaves it itself since build 27171146. The old
    version on its branch must still start.
12. Steam Input (Application → Steam Input): the default configuration "Generic Gamepad" instead of "Keyboard and Mouse
    (WASD)", which turns a PlayStation pad into keys the game doesn't read; and Steam Input on for PlayStation, Nintendo
    Switch, Generic (DirectInput) and Future devices, not Xbox, which the game reads itself. Tested 2026-11-30 with a
    PlayStation pad on Windows through the local Gamepad template. It applies to every branch, so with the release:
    whether the Java version handles a gamepad is unknown. Entered and published on 2026-12-05 (Stefan, untested on
    macOS): there the game reads PlayStation and Nintendo pads itself through GameController, and whether Steam
    Input on macOS hands it a pad it can read is unknown. Check it with a PlayStation pad on the Mac once the build is
    on `default`; if it fails, untick PlayStation and Nintendo Switch, so that only Windows players need Steam
    Input for those pads in their own settings. Checked on 2026-12-05 with a DualSense over Bluetooth on the Mac:
    Steam Input had it on its PS5 template, and the game read it with its own symbols. The store page declares full
    controller support for Xbox controllers and the DualSense (Steam's controller questionnaire, published the
    same day): the library showed "no controller support" until then.
13. Set the build live on `default`: only by hand, confirmed by the Steam app or a text message. Then the announcement
    and an Update Visibility Round. Done on 2026-12-05: 27170693 merged into the 2018 build as 27170770, then the
    Rosetta fix, 27171146, merged as 27171193; the 32-bit depots keep their 2018 manifests. The announcement
    (`docs/announcement.md`, a Major Update event with the cover for English, which the other languages fall back
    to) was published the same day. Latin American Spanish carries the Spanish text: each supported language needs
    a description, not only a title. Update visibility round 2 of 5 started the same day (Marketing &
    Visibility), with the announcement's subtitles as its descriptions; round 1 was the 2018 controller update. The account that sets it live has had both since 2026-11-23, so the wait after a
    change to its security is over.
14. Discounts: 20% for the release week (a custom discount, 6 to 13 December 2026) and 20% in the Winter Sale 2026
    (17 December to 4 January), both scheduled on 2026-12-05. Seasonal sales are exempt from Steam's 30 days
    between discounts, so a custom discount just before one doesn't keep a product out of it.
