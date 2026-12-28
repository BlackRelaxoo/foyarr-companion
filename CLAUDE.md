# Foyarr Companion: rules for working in this repository

Foyarr Companion is a Jellyfin server plugin for the Foyarr TV app
(<https://github.com/BlackRelaxoo/foyarr>). Foyarr reaches Seerr only through it: the plugin holds the
Seerr address and API key on the server, talks to Seerr inside the home network, and offers Foyarr the
endpoints of `docs/API.md` under Jellyfin's own authentication.

`docs/API.md` is the binding contract with the app. What the app needs and why is in Foyarr's
`docs/IDEAS.md`, sections C5 and S1 to S6. Phases, status and decisions live in `docs/PROGRESS.md`.

## Owner's priorities

1. The contract holds. Foyarr is built against `docs/API.md`: a change to it is written there first,
   and the owner is told, so that the Foyarr session knows. Within `v1` only additions; anything else
   is a `v2`.
2. The Seerr key never leaves the server: not to a client, not into a log, not back to the settings
   page after it was saved.
3. Requests count for the person who asks: always as that person's Seerr user, never as the admin.
4. Radarr and Sonarr are never contacted. Progress and time left come only from Seerr.
5. A slow or missing Seerr never slows down or breaks Jellyfin.

## Start of every session, and after every interruption

1. Read this file, `docs/API.md` and `docs/PROGRESS.md`.
2. Check `git status` and the latest CI run for `main`.
3. Continue with the next step in `docs/PROGRESS.md` without asking. Stop where `docs/PROGRESS.md`
   says to wait for the owner.

## Git

- Commit directly to `main` and push. No feature branches, no pull requests. If the environment
  forces another branch, tell the owner at once.
- Small commits, one topic each, Conventional Commits: `feat:`, `fix:`, `refactor:`, `test:`,
  `docs:`, `ci:`, `chore:`, `build:`.
- `main` must always build, and its tests must be green, before every push. From phase 2 on, run:

```bash
dotnet build -c Release && dotnet test -c Release
```

- After changes to the plugin, its packaging or the tests in `tests/FoyarrCompanion.ServerTests`, also try the
  package in a real Jellyfin (needs Docker; without the variable that test is skipped):

```bash
python3 tools/release.py package --out dist && python3 tools/release.py manifest --entries dist --out dist/manifest.json && COMPANION_TEST_JELLYFIN=jellyfin/jellyfin:12.4 dotnet test --project tests/FoyarrCompanion.ServerTests -c Release
```

- If CI is red, fixing it comes first. Never skip or weaken a test to get it green.
- Keep pushes and GitHub Actions runs few: check locally first, collect small commits and push them
  together.
- Never force-push, never rewrite history, never move or reuse a published tag.
- Keep `docs/PROGRESS.md` current and push it with the work it describes, after every finished step.

## Versions and releases

- Semantic Versioning. The version lives only in the file `VERSION`; the build, the workflows and the
  plugin read it from there.
- Every release: `CHANGELOG.md` entry (Keep a Changelog) and `docs/releases/v<version>.md` with what is
  new, what to test and what is known to be broken.
- Releases are started only by the owner, with the release workflow's button (`workflow_dispatch`).
  Prepare version, changelog and notes, push them, and tell the owner when to press the button. Never
  start the workflow yourself, and never create a `v*` tag by hand.
- `0.1.0` only after the owner confirms the plugin on a real server. `1.0.0` only when the owner decides.

## Safety and privacy

- The repository is public from its first commit on. Never commit server addresses, email addresses,
  tokens, API keys, cookies or passwords. Use `example.com` in tests and docs.
- Never ask the owner for passwords, API keys, cookies or tokens. Tests run against a fake Seerr and a
  throwaway Jellyfin in a container.
- Logs never contain the Seerr key, cookies, tokens, email addresses or what somebody searched for.
- Answers to the app never contain the Seerr key or address, email addresses, or who else asked for a
  title.
- The owner's real name never appears anywhere in the repository: code, tests, fake data, docs,
  commit messages. Use neutral names such as Sam, Alex or Demo, and do not write the name here either.
- Say plainly what was not tested on a real server. Something that only ran against the fake Seerr is
  not "working with Seerr".
- If a decision turns out wrong or impossible, say so before building around it.
- Never touch the Foyarr repository. It is read for context only.

## Licence

- GPL-3.0-only (`LICENSE`), because Jellyfin's plugin libraries (`Jellyfin.Controller`,
  `Jellyfin.Model`, `Jellyfin.Common`) are GPL-3.0-only.
- Written from scratch: no code from other plugins (Jellyfin Enhanced, Jellyseerr plugins) or from
  Jellyfin clients. Reading Seerr's source (MIT) to learn how its API behaves is fine; copying it is not.
- Check the licence of every dependency before adding it: it has to be compatible with GPL-3.0-only, and
  it is listed in `docs/LICENSING.md`. Fewer dependencies are better; a plugin shares its process with
  Jellyfin.
- Foyarr is Apache-2.0 and contains no code of this plugin. The two only talk over HTTP.

## Architecture

- C# for the .NET and Jellyfin versions in `docs/PROGRESS.md`. Check package versions at the source
  (NuGet, Jellyfin's tags) before changing them.
- Controllers stay thin: they read the caller, check the input and hand over to services. Only one class
  talks to Seerr; everything Seerr-specific (its field names, numbers and quirks) stays behind it.
- Every call to Seerr has a timeout, goes through the shared limit, and may fail without an exception
  reaching Jellyfin.
- Repository language is English. The settings page is in English and German (informal "du").
