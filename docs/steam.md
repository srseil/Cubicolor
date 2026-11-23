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
  account that owns it): it is recognised, and reads the language and the three achievements. Setting an
  achievement hasn't been tried.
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
  flagged, for both. Tested on macOS: from the new version to this copy, Steam left both files alone. Windows and Linux
  still need theirs.
- **Without a ticked box for 64-bit macOS, Steam doesn't install the game on a current macOS.** The one for Intel is
  ticked since 2026-11-22, which holds for the old version too (it runs under Rosetta).
- **Steam starts the universal app as x86-64** on Apple silicon, under Rosetta, though Steam itself runs natively;
  presumably because only the Intel box is ticked. Rosetta isn't on every such Mac, so this must be right by the release.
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

Then, in `packaging/steam`, with the SDK's `steamcmd`, which needs `chmod +x` once for it and `steamcmd.sh` (it asks for
the password and the Steam Guard code):

```bash
sdk/tools/ContentBuilder/builder_osx/steamcmd.sh +login <account> +run_app_build "$PWD/app_454190.vdf" +quit
```

`Preview` is `1` until the manifests it writes have been read. The macOS one ran on 2026-11-22: the old save files are
in it, where they were, flagged `userconfig`, and unchanged from the live build.
Never commit the SDK or its libraries, and never ship `steam_appid.txt`.

**Before any build goes to `default`:** read in Steamworks which depots the build holds. Whether a build that leaves
a depot out keeps its last content is unverified, and Windows and Linux players must not lose theirs.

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
5. Done on macOS (2026-11-22), with the protected copy on the way back; the overlay works. On each other system: install the public build, solve some levels, switch to the branch, check the progress and settings,
   play, switch back. Start it from the library; look at the overlay and at an achievement being granted.
6. Steam Cloud, with "Enable cloud support for developers only" first: a quota and a number of files; `progress.txt`
   and `settings.txt` in `Cubicolor` under WinAppDataRoaming, cross-platform, with root overrides to MacAppSupport and
   LinuxXdgDataHome; the old `savestates` rule gone. `log.txt` is not synced.

### For the release

7. Base languages on the Manage Depots page: the ten, and Latin American Spanish, which reads the Spanish table.
   The store page's languages and texts are set apart from them, and the achievements' under Achievement Localization.
8. Launch options: the one on the branch `test` gone. With the Windows executable named `cubicolor.win64.exe` the others
   fit both the old and the new build.
9. The 32-bit depots (454191, 454194): not supported (decided 23 November 2026). They stay out of every new build, so
   Steam keeps the 2018 version in them, and a 32-bit system keeps the old game. Checked on 23 November 2026: both
   depots are limited to 32-bit systems and the 64-bit ones to 64-bit systems, and so are the two Windows launch
   options, so a 64-bit system never installs or offers the old version beside the new one. The one Linux launch
   option, `Cubicolor`, serves both architectures, so the new Linux executable keeps that name.
10. The store page (Edit Store Page). Saved changes stay a draft until Publish, which sends the whole draft at once,
    so while it holds the new page nothing else on the store page is published. As read on 23 November 2026:
    - **Description:** English only, from 2016, and it says 50 levels; the game has 48. The corrected text and its
      translations are in `docs/store-texts.md`, and saved in the store page draft on 23 November 2026 (Spanish in
      both Spanish fields), not published.
    - **Supported languages:** the ten ticked (interface only) in the draft on 23 November 2026. Latin American
      Spanish is not ticked: Steamworks asks for both Spanish variants only when each has its own translation, and
      ours is Spain's. Its description field still holds the Spanish text, and the depot's base languages still
      give Latin American players the Spanish table in the game (step 7).
    - **System requirements:** minimums in the draft since 23 November 2026, English only (Steam shows English
      where a language has none): Windows 10 (64-bit), x64, Direct3D 11; macOS 12, Apple Silicon or Intel; Ubuntu
      22.04 or similar (64-bit), x64, Vulkan. 512 MB memory and 100 MB disk on each, from the macOS build: 41 MB
      universal app, and a peak footprint of 158 MB over the whole playthrough at 1920×1080. Check the Linux
      distribution and Vulkan wording once that port runs.
    - **Features:** single-player and achievements are set. Steam Cloud only once it works (step 6).
    - **Controller support:** the questionnaire was never started. Answer it once the controller support is tested
      on each system.
    - **Accessibility:** the questionnaire, optional.
    - **Developer, publisher, website and support:** "Stefan Seil" as developer and publisher (was Moltenplay),
      `https://srseil.com` as the website and `support@srseil.com` as the support email, in the draft since
      23 November 2026. That address has to work before the release. A Steam developer page for the new name can
      be linked later.
    - **Graphical assets:** rendered by the game (`--art <dir>`). In the draft since 23 November 2026, as standard
      assets: header, small, main and vertical capsules, page background, and the library capsule, header, hero and
      logo, and the five new screenshots (marked suitable for all ages) in place of the six from 2016. Still to do:
      the library logo's position over the hero (Steamworks opens a pop-up for it).
    - **Trailer:** `tools/trailer/make.sh` (48 s, 1080p60; the same file on every run). Uploaded on 23 November
      2026 as "Cubicolor Trailer 2.0" and converted the same day. The live store page still shows only the 2016
      trailer and screenshots, so a new trailer, though marked visible, waits for Publish like the rest of the
      draft. It is in the category General/Film and shows before the screenshots; the 2016 trailer is deleted from
      the draft (still on the live page until Publish). Its music is Kevin MacLeod's, CC BY 3.0: the credit is in the
      store page's legal notes (English only, in the draft since 23 November 2026). Typographic quotes there, as
      that field stores straight ones as `&quot;`.
    - **Achievements:** names and descriptions in the ten languages (`docs/achievement-texts.md`), saved in
      Steamworks on 23 November 2026 through the localisation CSV of Stats & Achievements (Spanish in both Spanish
      columns). Live once the Steamworks settings are published.
    - **Steam Deck:** after the Linux port, a compatibility review can be requested.
11. Supported operating systems, in the application's general settings: the box for Apple silicon binaries on macOS, with
    the release and not before, since the old version has none. Then the log must say "running as Arm64", and the old
    version on its branch must still start.
12. Set the build live on `default`: only by hand, confirmed by the Steam app or a text message. Then the announcement
    and an Update Visibility Round. The account that sets it live has had both since 23 November 2026, so the wait
    after a change to its security is over.
