# Simple MALClient

An unofficial Windows desktop client for [MyAnimeList](https://myanimelist.net), inspired by
[Drutol's MALClient](https://github.com/Drutol/MALClient). Built with WinUI 3 on .NET 10 and the
official MyAnimeList API v2. Not affiliated with MyAnimeList.

![Your anime list as a grid of posters](docs/screenshots/list.jpg)

## Download

Get one of these from the [latest release](https://github.com/kli885/Simple-MALClient/releases/latest). Both need 64-bit
Windows 10 (version 1809 or later) or Windows 11, and nothing else installed.

- **Installer** (`SimpleMALClient-Setup.exe`): asks where to install and adds the app to the Start menu, just for you, so
  it doesn't need an administrator. Your sign-in and settings are kept in `%LOCALAPPDATA%\SimpleMALClient`. Uninstalling
  leaves that folder; delete it too if you want everything gone.
- **Portable** (`SimpleMALClient-Portable.zip`): unzip it anywhere, and run `Simple MALClient.exe`.
  Keep the files together. Your sign-in and settings are kept in its `data` folder. On another PC, you sign in once
  there too, because a sign-in only works on the PC it was made on.

Windows may say it "protected your PC", because the app isn't signed with a paid certificate. Choose **More info**, then
**Run anyway**.

## Features

- Your anime and manga lists as poster grids, with status tabs, sorting and search (Ctrl+F)
- Resizable details panel: synopsis, stats, related anime/manga and recommendations, plus editing your status,
  episodes or chapters/volumes, score and rewatching/rereading
- Quick actions on each card: +1 episode/chapter, change status
- Search, Seasonal Anime, Top Anime (General, Airing, Upcoming, TV, Movies, OVAs, Popular, Favourites), Recommendations
- Listen to or watch an anime's openings and endings in the details panel, with media from
  [AnimeThemes](https://animethemes.moe). Nothing is downloaded until you press play.
- Characters and voice actors (from [Tenrai](https://api.tenrai.org/documentation)), and links to where you can watch an
  anime (from AniList).
- Calendar of everything airing each week, in your time zone, with episode numbers. Filter it by your list, media type
  or streaming service, or show only what you're watching. The schedule comes from [AniList](https://anilist.co).
- Works offline: your lists, their posters and the pages you've opened are saved on your PC. Changes to your list need
  a connection.

| Details panel | Calendar |
| --- | --- |
| ![Details of an anime, with your status, episodes and score](docs/screenshots/details.jpg) | ![A week of airing anime, one column per day](docs/screenshots/calendar.jpg) |

## Support

Simple MALClient is free. If you enjoy using it, you can leave a tip on [Ko-fi](https://ko-fi.com/plutomonkey).

## Build it yourself

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):

```
dotnet run --project src/SimpleMALClient
```

To have the app rebuild and restart whenever you save a file, use:

```
dotnet watch --no-hot-reload --project src/SimpleMALClient
```

Or open `SimpleMALClient.sln` in Visual Studio 2026 with the "Windows application development" workload.

Sign-in happens in your browser on MyAnimeList's own page; the app never sees your password. Tokens are stored encrypted
for your Windows user in `%LOCALAPPDATA%\SimpleMALClient` (`data` in the portable version). Copies of your lists and the
pages you open are kept in its `cache` folder, and posters in its `posters` folder, so they load faster and work
offline. Posters that aren't on your lists are deleted once you haven't seen them for 14 days. Clear it all in Settings,
or by signing out. Unexpected errors are logged to `crash.log` in the same place.

### Making a release

1. Raise `<Version>` in `src/SimpleMALClient/SimpleMALClient.csproj`, then commit and push.
2. Run `pwsh publish.ps1`.
3. Install the result and look at every page. Unused code is left out of it, so it can break where `dotnet run` doesn't.
4. On GitHub, make a release with the tag `v` + that version (like `v0.2.0`) and upload everything in
   `artifacts/v<version>`, without renaming anything. The app updates itself through these files.

### Using your own Client ID

The app comes with a MyAnimeList API Client ID, so you don't need one. If you're making your own version of the app,
please register your own:

1. Go to <https://myanimelist.net/apiconfig> and choose **Create ID**:
   - **App Type:** `other`. This makes it a public client with no client secret, which is what a desktop app needs.
   - **App Redirect URL:** `http://localhost:8765/callback` (must match exactly)
   - **Homepage URL:** your repository's URL
   - **Commercial / Non-Commercial:** Non-Commercial
2. Put the **Client ID** in `src/SimpleMALClient/ClientId.txt` (git-ignored, and copied next to the .exe at build time), or
   in a `MAL_CLIENT_ID` environment variable. Either one replaces the built-in ID.

## Project layout

- `src/SimpleMALClient.Core`: MyAnimeList API client, OAuth sign-in (PKCE + localhost redirect), models
- `src/SimpleMALClient`: the WinUI 3 app (pages, controls, details panel)

## License

[GNU GPL v3](LICENSE)
