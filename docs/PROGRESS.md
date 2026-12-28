# Progress

**Now:** phase 1 is done. **Wait for the owner** before starting phase 2.

| Phase | Content | State |
|---|---|---|
| 1 | The contract, `docs/API.md` | written, checked against Seerr's and Jellyfin's source; **never tried on a real server**, there is no code yet |
| 2 | The plugin for Jellyfin 12.x, tests, workflows, README for users | not started |

## Phase 1: the contract

- [x] Rules (`CLAUDE.md`), licence (GPL-3.0-only), `VERSION`
- [x] `docs/API.md`, version 1: capabilities, me, search, requests, arrivals, titles by season, discover
      rows, trends, images
- [ ] The owner passes it on to the Foyarr session and says when phase 2 starts

### Checked at the source

| What | Result |
|---|---|
| Seerr 3.0.0 to 3.5.2 (`seerr-team/seerr`, MIT; read, nothing copied) | Every field in `docs/API.md` can be delivered. What Seerr lacks is listed there under "Limits". |
| Jellyfin 12.4 (`jellyfin/jellyfin`, tag `v12.4`) | .NET 10 (`net10.0`, SDK 10.0). `Jellyfin.Controller`, `Jellyfin.Model` and `Jellyfin.Common` 12.4.0 are on NuGet, all GPL-3.0-only. |

### Decisions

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

## Phase 2: the plugin (plan)

1. [ ] Project, CI (build and tests on every push), `docs/LICENSING.md`
2. [ ] Seerr client: timeouts, limits, caches, older versions; tests against a fake Seerr
3. [ ] Endpoints of `docs/API.md`, with tests
4. [ ] Settings page, English and German: address, key (never shown again), "Test connection", cache times
5. [ ] Test in a real Jellyfin 12.4 in a container, in CI if feasible
6. [ ] Release workflow (button): zip, checksum, GitHub release, plugin manifest on GitHub Pages
7. [ ] README for users, `SECURITY.md`, bug form, notes for the first release

To settle on the way:

| Question | Why |
|---|---|
| How `0.1.0-alpha.1` becomes a number for Jellyfin | Jellyfin compares plugin versions as `a.b.c.d` and knows no "alpha"; updates must still arrive in the right order |
| Does Jellyfin 12.4 answer 404 for the path of a plugin that is not there | The app's detection relies on it; to be tested in the container |
| Which of Seerr's times is best for "arrived since" | Worked out from the source so far; to be tested with the fake Seerr |

Steps only the owner can do, later:

- Switch on GitHub Pages for this repository (needed for the plugin manifest), before the first release.
- Press the release button.
- Install the plugin on the real server and say what works.
