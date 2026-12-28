# Licences

The plugin is GPL-3.0-only (`LICENSE`), because it links Jellyfin's libraries, which are. It was written from
scratch; no code comes from other plugins, from Jellyfin's clients or from Seerr.

The release holds only `FoyarrCompanion.dll` and `LICENSE`. It ships no library: everything the plugin uses is
already part of Jellyfin.

## What the plugin is built with

Read from each package's own licence entry on NuGet.

| Package | Version | Licence | Used for |
|---|---|---|---|
| `Jellyfin.Controller`, `Jellyfin.Model`, and what they bring (`Jellyfin.Common`, `Jellyfin.Data` and others) | 12.4.0 | GPL-3.0-only | Jellyfin's plugin interface; not in the release |
| ASP.NET Core and .NET 10 | from Jellyfin | MIT | Endpoints, HTTP, JSON, limits; not in the release |

## Only for the tests, never in a release

| Package | Version | Licence |
|---|---|---|
| `xunit.v3` and its parts | 4.0.4 | Apache-2.0 |
| `Microsoft.Testing.Platform` (comes with it) | 2.5.3 | MIT |
| `Microsoft.Extensions.TimeProvider.Testing` | 10.11.1 | MIT |
| Image `jellyfin/jellyfin:12.4` | 12.4 | GPL-2.0 (server), started as a program of its own |

## Others

| What | How it is used |
|---|---|
| Seerr (MIT) | Its source was read to learn how its API behaves. Nothing was copied; the fake Seerr of the tests was written from scratch. The plugin talks to it over HTTP. |
| Foyarr (Apache-2.0) | A separate program. The two only talk over HTTP. |
| TMDB | The plugin never contacts it. Titles, dates and pictures come from Seerr. |

Before adding a package: check its licence at the source, make sure that it is compatible with GPL-3.0-only,
and add it here.
