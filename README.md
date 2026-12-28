# Foyarr Companion

A Jellyfin server plugin for [Foyarr](https://github.com/BlackRelaxoo/foyarr), the Jellyfin app for
Android TV and Fire TV. With it, people can search and request films and series through
[Seerr](https://github.com/seerr-team/seerr) on the TV, see how far their requests are, and are told when
something arrives.

The plugin holds the Seerr address and API key on the server. The TV only talks to Jellyfin, as before, so
Seerr has to be reachable from the Jellyfin server only, not from outside and not from the TV.

**There is nothing to install yet.** The API between the app and the plugin is written down in
[docs/API.md](docs/API.md); the plugin itself comes next. Where things stand:
[docs/PROGRESS.md](docs/PROGRESS.md).

## Licence

[GPL-3.0-only](LICENSE), because Jellyfin's plugin libraries are. Foyarr itself is a separate program under
the Apache License 2.0; the two only talk over HTTP.

This project belongs neither to Jellyfin nor to Seerr.
