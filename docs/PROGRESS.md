# Progress

**Now:** the owner confirmed `0.1.0-alpha.1` on the real server (2026-12-28), and `0.1.0` is prepared. **Wait for the
owner:** press the release button for `0.1.0`, let Jellyfin update, and go through "Please test" in the
[release notes](releases/v0.1.0.md).

| Phase | Content | State |
|---|---|---|
| 1 | The contract, `docs/API.md` | done |
| 2 | The plugin for Jellyfin 12.x, tests, workflows, README for users | done; installed and confirmed on the owner's server |
| 3 | Together with Foyarr: the app uses the plugin on a real server | not started; needs a Foyarr version that can |

## What was tested, and what was not

| | Tried with | Not tried |
|---|---|---|
| Endpoints, errors, caches, limits | Unit and endpoint tests against a fake Seerr, on every push | |
| Plugin in Jellyfin | Real Jellyfin 12.4 in a container, on every push: installed from the manifest, settings, sign-in, library, restart, switched off | Large libraries; versions after 12.4; Windows |
| Seerr | Real Seerr 3.5.2 and 3.0.0 by hand (2026-12-28): a request from asking to arriving, declining, quota, rights, blocklist, seasons, rows, pictures. TMDB, Radarr and Sonarr were stand-ins. | Real TMDB data, real downloads, 4K, a Seerr with many users, versions in between |
| Settings page | Chromium, English and German, in Jellyfin 12.4 | Other browsers, phones |
| Release workflow | Ran for `0.1.0-alpha.1`. The published files were downloaded again: checksums right, and that zip works in a real Jellyfin 12.4 in a container. | |
| Update | From the published `0.1.0-alpha.1` to `0.1.0` in Jellyfin 12.4 in a container, with Jellyfin's own update task: settings and key stay | On the owner's server |
| The owner's server | `0.1.0-alpha.1` installed; the owner says it works | Search, requests, progress, arrivals and rows: only an app uses them |
| Foyarr | — | There is no version of the app that uses the plugin |

## Phase 2: the plugin

1. [x] Project, CI (build and tests on every push), `docs/LICENSING.md`
2. [x] Seerr client: timeouts, limits, caches, older versions; tests against a fake Seerr
3. [x] Endpoints of `docs/API.md`, with tests
4. [x] Settings page, English and German: address, key (never shown again), "Test connection", cache times
5. [x] Test in a real Jellyfin 12.4 in a container, in CI
6. [x] Release workflow (button): zip, checksum, GitHub release, plugin manifest on GitHub Pages
7. [x] README for users, `SECURITY.md`, bug form, notes for the first release
8. [x] The owner: GitHub Pages and the release button for `0.1.0-alpha.1`
9. [x] The owner: test on the real server
10. [x] `0.1.0` prepared: version, changelog, notes, update from the alpha tried
11. [ ] The owner: release button for `0.1.0`

## Phase 3: together with the app

- [ ] Foyarr is built against `docs/API.md` (in its own repository)
- [ ] The owner tries search, a request until it arrives, and the rows on the TV; what is found is fixed here

Steps only the owner can do:

1. For every release: Actions → Release → **Run workflow**, on `main`.
2. Update the plugin in Jellyfin and go through "Please test" in the release notes.

## Decisions

| Decision | Why |
|---|---|
| Failures of Seerr are answered with 424, never 502 to 504 | Foyarr takes 502 to 504 for "Jellyfin is down", and some proxies replace the body of such answers |
| `capabilities` has no version in its path | The app must be able to ask an older or newer plugin what it speaks |
| `camelCase`, although Jellyfin uses `PascalCase` | Independent of Jellyfin's own settings for its answers |
| Episodes that are here are counted in Jellyfin's library | Seerr only has a state per season; Radarr and Sonarr are off limits |
| The plugin itself checks whether a film is here before it requests it | Seerr accepts a request for a film that is on the server but was never requested |
| A person unknown to Seerr is never matched by name and never created there | Requests must not count for the wrong person; who may use Seerr is the admin's decision |
| Seerr's display name of a person is not sent to the app | Seerr falls back to the email address when there is no name |
| Trends work without a Seerr user | They only show titles the person sees in Jellyfin anyway |
| Requests are always the normal version, not 4K | The app has no choice for it (Foyarr's `docs/IDEAS.md`) |
| `0.1.0-alpha.1` is `0.1.0.1` for Jellyfin, `-beta.1` `0.1.0.101`, `-rc.1` `0.1.0.201`, the final `0.1.0` `0.1.0.1000` | Jellyfin compares four numbers and knows no "alpha"; this way updates arrive in the right order. The build refuses any other form. |
| A new Seerr address drops the saved key | Otherwise whoever can change the address could have the key sent to a server of their own |
| Cache times have upper limits (progress 30 seconds, rows an hour, trends a day) | The contract promises them to the app |
| An arrival has the time Seerr closed the request; before Seerr 3.2 the film's file date or the last change of the seasons | Older versions never update the time of a request (seen with a real 3.0.0) |
| At most 6 calls to Seerr at once and 15 per second; a pause of 10 seconds after 3 failures | Seerr and TMDB stay usable for everybody, and a missing Seerr costs nobody time |
| The manifest is made from the `manifest-entry.json` of all releases, nothing is committed for it | One source, no bot commits on `main`; deleting a release takes its version out |
| MD5 in the manifest | Jellyfin knows nothing else there. The SHA-256 is next to the zip in the release. |

## Checked at the source

| What | Result |
|---|---|
| Seerr 3.0.0 to 3.5.2 (`seerr-team/seerr`, MIT; read, nothing copied) | Every field in `docs/API.md` can be delivered. What Seerr lacks is listed there under "Limits". |
| Jellyfin 12.4 (`jellyfin/jellyfin`, tag `v12.4`) | .NET 10 (`net10.0`, SDK 10.0). `Jellyfin.Controller`, `Jellyfin.Model` and `Jellyfin.Common` 12.4.0 are on NuGet, all GPL-3.0-only. |
| A plugin that is missing or switched off, in Jellyfin 12.4 | Its paths answer 404 without a body of ours, as the contract says |
