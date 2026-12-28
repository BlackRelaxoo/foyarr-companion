# Foyarr Companion

A plugin for the [Jellyfin](https://jellyfin.org) server. It connects
[Foyarr](https://github.com/BlackRelaxoo/foyarr), the Jellyfin app for Android TV and Fire TV, with
[Seerr](https://github.com/seerr-team/seerr): search and request films and series on the TV, see how far a
request is, be told when it is here, and rows such as "Coming soon".

- **Seerr only has to be reachable from the Jellyfin server.** Not from outside, and not from the TV. The app
  only talks to Jellyfin, as before.
- **Address and API key stay on the server.** No app ever gets them.
- **Requests count for the person who makes them,** with their permissions, approval rules and quota in Seerr.
- Radarr and Sonarr are never contacted; progress comes from Seerr.

> **An early version.** It is installed and connected on a real server. Searching and requesting were only tried in
> a test network so far, because no released version of Foyarr can do it yet.

## What you need

| | |
|---|---|
| Jellyfin | 12.4 or newer |
| Seerr | 3.0 or newer; 3.2 or newer is better, because older ones do not note when a request was finished |
| Foyarr | **No released version can use the plugin yet.** 0.4.0-alpha.8 cannot; it is planned for a later one, and its release notes will say so. |

## Install

1. In Jellyfin open **Dashboard → Plugins → Manage Repositories → New Repository**.
2. Name: `Foyarr`, URL:

   ```
   https://blackrelaxoo.github.io/foyarr-companion/manifest.json
   ```

3. Go back to **Plugins**, open **Foyarr Companion** (under "Available") and install it.
4. Restart Jellyfin.

Jellyfin finds new versions by itself; they start to work after a restart, and the settings stay. It shows versions
as four numbers: `0.1.0.1000` is `0.1.0`, and `0.1.0.1` was `0.1.0-alpha.1`.

## Set up

**In Jellyfin:** Dashboard → Plugins → Foyarr Companion → Settings.

1. Enter the address of Seerr as the Jellyfin server reaches it, for example `http://seerr.example.com:5055`. If
   both run in Docker, that is usually the name of the container, not `localhost`.
2. Enter the API key. It is in Seerr under Settings → General. After saving, it is never shown again.
3. Press **Test connection**, then **Save**.

**In Seerr:**

| What | Where | Without it |
|---|---|---|
| Import your Jellyfin users | Users → Import Jellyfin Users | Whoever is missing cannot request anything |
| "Enable Image Caching" | Settings → General | No posters |
| "Enable Scan" for each Radarr and Sonarr server | Settings → Services | No download progress |

## If something does not work

| What you see | What helps |
|---|---|
| "Jellyfin cannot reach Seerr" | The address has to work from the Jellyfin server or its container, not from your computer. |
| "Something answers, but it is not Seerr" | A sign-in page such as Cloudflare Access or Authelia is in front of it. Use the address inside your home network. |
| "Seerr does not know you yet" in the app | Import this Jellyfin user in Seerr. |
| Something else | [Report a bug](https://github.com/BlackRelaxoo/foyarr-companion/issues/new/choose), please without addresses and keys. |

How the key is kept, and how to report a security hole: [SECURITY.md](SECURITY.md).

## For developers

- [docs/API.md](docs/API.md): the API between the app and the plugin
- [docs/PROGRESS.md](docs/PROGRESS.md): where things stand, and why things are as they are
- [docs/LICENSING.md](docs/LICENSING.md): dependencies and their licences

With the .NET 10 SDK:

```bash
dotnet build -c Release && dotnet test -c Release
```

## Licence

[GPL-3.0-only](LICENSE), because Jellyfin's plugin libraries are. Foyarr itself is a separate program under
the Apache License 2.0; the two only talk over HTTP.

This project belongs neither to Jellyfin nor to Seerr.
