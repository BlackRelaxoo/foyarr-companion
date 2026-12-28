# Security policy

## Reporting a vulnerability

**Please do not open a public issue.** Report it privately through GitHub:

1. Open the [Security tab](https://github.com/BlackRelaxoo/foyarr-companion/security) of this repository.
2. Choose **Report a vulnerability** (you need a GitHub account):
   <https://github.com/BlackRelaxoo/foyarr-companion/security/advisories/new>

Only the maintainer sees the report. Helpful are the versions of the plugin, Jellyfin and Seerr, the steps to
repeat it, and what someone could do with it. Please leave out real server addresses, email addresses,
passwords and keys; made-up ones such as `jellyfin.example.com` are enough.

Foyarr Companion is a hobby project of one person. You will get an answer as soon as possible, without a
promised time. Please wait with publishing details until a fixed version is out. There is no reward, but you
are named in the release notes if you like.

## Supported versions

Only the newest release on the [releases page](https://github.com/BlackRelaxoo/foyarr-companion/releases) gets
fixes.

## What the plugin does with the Seerr key

- It is sent to Seerr at the saved address and nowhere else. It never goes to an app, into a log or back to the
  settings page. With a new address the old key is dropped, so it cannot be sent somewhere else by accident.
- **It is stored as plain text** in Jellyfin's plugin configuration
  (`plugins/configurations/FoyarrCompanion.xml`), because the plugin has to use it. Whoever can read that folder
  or a backup of it can read the key. If it got into the wrong hands, make a new one in Seerr (Settings →
  General) and enter it in the plugin.
- With `http://` the key travels unencrypted between Jellyfin and Seerr. Inside one machine or your home network
  that is usual; anywhere else use `https://`.

## What belongs here

- The Seerr key or address, email addresses, or who asked for a title reaching somebody who should not see it
- Requests that count for another person than the one signed in to Jellyfin
- Use without signing in, or settings reachable for people who are not admins
- Seeing titles in Jellyfin's library that the person may not see there
- Making the plugin call something other than the saved Seerr
- Problems in the build and release workflows or the plugin manifest

Faults of Jellyfin, Seerr or Foyarr themselves belong to those projects.
