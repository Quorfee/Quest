# Releasing Quest

Every merge to `main` that passes its tests makes a [release](https://github.com/Quorfee/Quest/releases/latest)
with everything the shops need. Nothing goes to a shop by itself: you choose a release and send it.

| File | For |
| --- | --- |
| `Quest-win-x64.zip`, `Quest-linux-x64.zip` | itch.io, Steam |
| `Quest-web.zip` | itch.io, played in the browser |
| `Quest-android.apk` | itch.io, side-loading |
| `Quest-android.aab` | Google Play |

Builds are numbered `0.5.<run>` by `BUILD_VERSION` in `.github/workflows/ci.yml`. Change the `0.5` there to
`1.0` when it's time. Android's own version code is the run number, which only goes up, as Google Play needs.

The words for each shop page are in [`release/store/listing.md`](../release/store/listing.md) and the
privacy policy in [`release/store/privacy.md`](../release/store/privacy.md). Shops change their rules, so
check the linked pages. This was written in December 2026.

## itch.io

Free, with no review to wait for, so it's the place to start.

Once:

1. Make an account at [itch.io](https://itch.io/register) and [a new project](https://itch.io/game/new).
   Set *Kind of project* to **HTML** so that it plays on the page, and leave it as a draft.
2. Copy the key whose source is `wharf` from [API keys](https://itch.io/user/settings/api-keys). If there
   isn't one, install [butler](https://itch.io/docs/butler/installing.html) and run `butler login`.
3. In the GitHub repository's *Settings > Secrets and variables > Actions*, add the key as a **secret** named
   `BUTLER_API_KEY`, and a **variable** named `ITCH_GAME` holding `your-name/quest` in lower case, from the
   page's address.

Each time: *Actions > Send a release to itch.io > Run workflow*. After the first, edit the project and tick
*This file will be played in the browser* on the `web` upload, tick *Mobile friendly*, and choose
*Click to launch in fullscreen* or a size of at least 1100 x 700. Set the page to public when you're happy.

## Google Play

Once:

1. Open a [Play Console](https://play.google.com/console/signup) developer account (a one-off fee, and proof of
   who you are). A personal account made since November 2023 must run a
   [closed test](https://support.google.com/googleplay/android-developer/answer/14151465) with **12 testers
   opted in for 14 days in a row** before it can release to everyone. An organisation's account needn't.
2. Create the app with *Quest* as its name. The package name is `uk.quorfee.quest` and can never change.
3. Accept Play App Signing with a key Google makes. The bundle is signed with the beta key, which becomes
   your *upload key*. Keep it safe.
4. Fill in the listing, privacy policy address, content rating, target audience and data safety forms from
   `release/store/listing.md`.

Each time: download `Quest-android.aab`, make a release on the closed testing track and upload it.

Two things to know. The Play version has a different signature from the side-loaded one, so a phone with the
beta has to uninstall it first: use *Save this game to a file* before that. And Play needs new apps to
[target Android 16](https://support.google.com/googleplay/android-developer/answer/11926878), which this does.

## Steam

Once:

1. Join [Steamworks](https://partner.steamgames.com/steamdirect), sign the agreements, and give bank, tax and
   identity details. Pay the $100 app fee. Your legal name must match your bank account.
2. Two waits apply: [30 days after paying the fee](https://partner.steamgames.com/doc/gettingstarted/onboarding),
   and [two weeks with a public *Coming soon* page](https://partner.steamgames.com/doc/store/releasing). Valve
   reviews the page and the build, which takes a few days each.
3. In the app's *SteamPipe > Depots*, make one depot for Windows and one for Linux, each limited to its system.
4. In *Installation > General*, add launch options: `Quest.exe` for Windows and `Quest` for Linux.
5. To carry saves between computers, turn on *Auto-Cloud* with the root `WinAppDataLocal`, folder `Quest` and
   pattern `*`, and a root override to `LinuxXdgDataHome` for Linux.
6. In the content survey, answer the AI questions truthfully: see `release/store/listing.md`.

Each time, with [steamcmd](https://partner.steamgames.com/doc/sdk/uploading) installed on your own computer:

    release/steam/upload.sh <steam user> <app id> 0.5.150 Quest-win-x64.zip Quest-linux-x64.zip

Then set the build live on a branch from *SteamPipe > Builds*.

## Open source licences

`legal/licences.txt` lists the work Quest is built on. It ships beside the desktop and command-line programs,
and CREDITS shows it in every version. Add to it when a package or font is added.
