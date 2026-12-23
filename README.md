# MAL Client

An unofficial Windows desktop client for [MyAnimeList](https://myanimelist.net), inspired by
[Drutol's MALClient](https://github.com/Drutol/MALClient). Built with WinUI 3 on .NET 10 and the
official MyAnimeList API v2. Not affiliated with MyAnimeList.

## Features

- Your anime and manga lists as poster grids, with status tabs, sorting and search (Ctrl+F)
- Resizable details panel: synopsis, stats, related anime/manga and recommendations, plus editing your status,
  episodes or chapters/volumes, score and rewatching/rereading
- Quick actions on each card: +1 episode/chapter, change status
- Search, Seasonal Anime, Top Anime (General, Airing, Upcoming, TV, Movies, OVAs, Popular, Favourites), Recommendations
- Calendar of the shows you're watching, by the day they air in your time zone

## Setup

1. Register an API client at <https://myanimelist.net/apiconfig> (**Create ID**):
   - **App Type:** `other`. This makes it a public client with no client secret, which is what a desktop app needs.
   - **App Redirect URL:** `http://localhost:8765/callback` (must match exactly)
   - **Homepage URL:** this repository's URL
   - **Commercial / Non-Commercial:** Non-Commercial
2. Put the **Client ID** (not a secret) in `src/MalClient/ClientId.txt`. That file is git-ignored and copied next to
   the .exe at build time. Alternatively, set a `MAL_CLIENT_ID` environment variable.
3. Build and run (needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)):

   ```
   dotnet run --project src/MalClient
   ```

   To have the app rebuild and restart whenever you save a file, use:

   ```
   dotnet watch --no-hot-reload --project src/MalClient
   ```

   Or open `MalClient.sln` in Visual Studio 2026 with the "Windows application development" workload.

Sign-in happens in your browser on MyAnimeList's own page; the app never sees your password. Tokens are stored
encrypted for your Windows user in `%LOCALAPPDATA%\MalClient`. Copies of your lists and the pages you open are kept in
its `cache` folder, and posters in its `posters` folder, so they load faster and work offline. Posters that aren't on
your lists are deleted once you haven't seen them for 14 days. Clear it all in Settings, or by signing out. Unexpected
errors are logged to `%LOCALAPPDATA%\MalClient\crash.log`.

## Project layout

- `src/MalClient.Core`: MyAnimeList API client, OAuth sign-in (PKCE + localhost redirect), models
- `src/MalClient`: the WinUI 3 app (pages, controls, details panel)

## License

[GNU GPL v3](LICENSE)
