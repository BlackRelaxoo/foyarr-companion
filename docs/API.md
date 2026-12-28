# The API between Foyarr and Foyarr Companion

**Contract version 1.** The plugin answers as described here. It was tried with Jellyfin 12.4 and with Seerr
3.0.0 and 3.5.2 in a test network. On a real server it is installed and connected, but no app has used these
endpoints there yet. What Seerr cannot deliver is listed under [Limits](#limits-the-app-should-know).

| Foyarr function | Endpoint |
|---|---|
| Is the plugin there, what can it do | [`GET /FoyarrCompanion/capabilities`](#capabilities) |
| Is this person known to Seerr, may they request, what is left of their quota | [`GET /v1/me`](#me) |
| C5: search | [`GET /v1/search`](#search) |
| C5: request a film, a series or some seasons | [`POST /v1/requests`](#request-a-title) |
| S1, S2: "Your requests" with progress and release date | [`GET /v1/requests`](#your-requests) |
| S3: "… is here now" | [`GET /v1/arrivals`](#arrivals) |
| S4: series by season; details of one title | [`GET /v1/titles/{type}/{tmdbId}`](#one-title-in-detail) |
| S5: "Coming soon" | [`GET /v1/discover/coming-soon`](#discover-rows) |
| S5: "Trending but not here yet" | [`GET /v1/discover/trending`](#discover-rows) |
| S5: "Popular on …" | [`GET /v1/discover/services`](#streaming-services), [`GET /v1/discover/service/{id}`](#discover-rows) |
| S6: Top 10 from real trends | [`GET /v1/trends`](#trends) |
| Posters, backdrops, logos | [`GET /v1/images/{size}/{file}`](#images) |

## Basics

**Address.** Everything is below the Jellyfin address the app already uses, including a base path if there
is one: `https://jellyfin.example.com/FoyarrCompanion/…`. `/v1/…` in this document is short for
`/FoyarrCompanion/v1/…`. The app never learns where Seerr is.

**Sign-in.** Every endpoint needs Jellyfin's normal `Authorization: MediaBrowser …, Token="…"` header,
images and capabilities too. The person is always the one the token belongs to. No parameter chooses
another one.

**Format.** JSON in UTF-8, field names in `camelCase` (Jellyfin's own answers use `PascalCase`). Rules
that let the plugin grow without breaking the app:

- Every field described here is always present; what is unknown is `null`.
- Ignore fields you do not know.
- Every value list may get new values. Each list says how to treat an unknown one.

| Kind of value | Form |
|---|---|
| Type of a title | `movie` or `series` |
| `tmdbId` | number; unique only together with the type |
| Jellyfin id | 32 hex digits without dashes, as in Jellyfin's API |
| Point in time | UTC, `2026-12-28T11:26:00Z` |
| Day | `2027-03-12` |
| Image | path to append to the Jellyfin address, such as `/FoyarrCompanion/v1/images/poster/abc.jpg`, or `null` |

**Common parameters.** Both are optional. A wrong form is answered with `400`.

| Parameter | Form | Without it |
|---|---|---|
| `language` | `de` or `de-DE`, for titles and descriptions | Jellyfin's preferred metadata language |
| `region` | `DE`, for release dates and streaming services | the region set in Seerr, else Jellyfin's metadata country |

**Lists** look like this. To go on, send `nextPage` as `page`; `null` means that was all. The plugin may
read several of Seerr's pages for one answer, so page numbers can jump, and an answer can hold more or
fewer than 20 titles. The same title can turn up again on a later page: drop it by type and `tmdbId`.

```json
{ "items": [], "nextPage": 2 }
```

**Time.** The plugin answers within 15 seconds, with an error if Seerr is too slow. Let the app wait 20.

### Versions

- `/v1` only ever gains fields, values, parameters and endpoints. Anything that would break the app
  becomes `/v2`, and `/v1` stays for a while next to it.
- `capabilities` has no version in its path and never changes its existing fields.

## Errors

An error of the plugin always has this body. `code` is for the app, `message` is English and for logs
only. `details` is `null` unless the table says otherwise.

```json
{ "error": { "code": "user_unknown", "message": "This Jellyfin user is not known to Seerr.", "details": null } }
```

| Status | `code` | Meaning | What the app can do |
|---|---|---|---|
| 400 | `invalid_request` | A parameter or the body is wrong; `details.field` names it | A bug in the app |
| 401 | no body of ours | Jellyfin does not accept the token | As with every Jellyfin call |
| 403 | no body of ours | Jellyfin itself refuses, for example outside the person's allowed hours | As with every Jellyfin call |
| 403 | `no_user` | The token is a Jellyfin API key, not a person | — |
| 403 | `user_unknown` | Seerr does not know this Jellyfin user | "Seerr does not know you yet. Ask the admin to import your user there." |
| 403 | `not_allowed` | This person may not request films, or series, in Seerr | Say so |
| 403 | `quota_exceeded` | Their quota is used up, or does not cover all chosen seasons; `details` is the [quota](#me) of that type | "3 of 3 films in 7 days" |
| 403 | `blocked` | The title is on Seerr's blocklist | Say so |
| 404 | `image_not_found` | No such image, or images are off in Seerr | Write the title on the tile |
| 404 | no body of ours | The plugin is not installed or switched off | Hide everything from Seerr |
| 409 | `already_available` | The film, or every chosen season, is on the server already | Offer "Play" if [the title](#one-title-in-detail) has a `jellyfinItemId` |
| 409 | `already_requested` | Somebody asked for it already, or nothing of the chosen seasons is left to ask for | Show it as requested |
| 424 | `seerr_not_configured` | No Seerr address or key saved in the plugin yet | Hide everything from Seerr |
| 424 | `seerr_unreachable` | No connection to Seerr, or no answer in time | "Seerr is not answering", "Try again" |
| 424 | `seerr_key_rejected` | Seerr does not accept the saved key | Tell admins to check the plugin's settings |
| 424 | `seerr_error` | Seerr answered with an error, for example because TMDB is down or does not know the number | "Seerr is not answering", "Try again" |
| 429 | `too_many_requests` | Too many calls; the header `Retry-After` says for how many seconds to wait | Wait, then try again |
| 500 | `internal_error` | A bug in the plugin | As `seerr_error` |

- An unknown `code` is treated by its status.
- **Why 424 and not 502 or 504:** Foyarr takes 502 to 504 for "Jellyfin is down", and some proxies replace
  the body of such answers with a page of their own. 424 ("a service this depends on failed") says:
  Jellyfin and the plugin are fine, Seerr is not.
- **Who needs a Seerr user:** everything except `capabilities`, `me`, `trends` and `images`. For all others
  a person unknown to Seerr gets `user_unknown`.

## Capabilities

`GET /FoyarrCompanion/capabilities`

Ask it when a profile opens, and again after a `424`. It never waits for Seerr: `seerr.status` is what the
plugin knew last, at most about five minutes old while people use it.

```json
{
  "name": "Foyarr Companion",
  "version": "0.1.0-alpha.1",
  "apiVersions": [1],
  "features": ["search", "titles", "requests", "arrivals", "discover", "trends", "images"],
  "seerr": { "status": "ok" }
}
```

| Field | Meaning |
|---|---|
| `name` | Always `Foyarr Companion`. The plugin is there only if the answer is `200` and has this name. |
| `version` | Of the plugin, SemVer. Only for display and bug reports; decide by `apiVersions` and `features`. |
| `apiVersions` | The app needs `1` in it. |
| `features` | What can be used on this server. Show nothing whose feature is missing. Empty while Seerr is not set up; without `images` when Seerr's image cache is off. A short failure of Seerr changes nothing here. |
| `seerr.status` | `ok`, `not_configured`, `unreachable`, `key_rejected`, or `unknown` (not asked yet since Jellyfin started). Treat an unknown value like `unknown`. |

| Feature | Endpoints |
|---|---|
| `search` | `/v1/search` |
| `titles` | `/v1/titles/…` |
| `requests` | `/v1/requests`, `/v1/me` |
| `arrivals` | `/v1/arrivals` |
| `discover` | `/v1/discover/…` |
| `trends` | `/v1/trends` |
| `images` | `/v1/images/…` |

## Me

`GET /v1/me`: how Seerr sees the person. For someone unknown to Seerr this is **not** an error.

```json
{
  "known": true,
  "canRequest": { "movie": true, "series": true },
  "autoApproved": { "movie": false, "series": false },
  "wholeSeriesOnly": false,
  "quota": {
    "movie": { "limit": 5, "days": 7, "used": 2, "remaining": 3 },
    "series": null
  }
}
```

| Field | Meaning |
|---|---|
| `known` | `false`: Seerr has no user for this Jellyfin user. All other fields are `null` then. |
| `canRequest` | Whether this person may request films and series at all |
| `autoApproved` | Whether their requests go through without waiting for an admin |
| `wholeSeriesOnly` | The admin switched off requests for single seasons: offer only the whole series |
| `quota` | Per type; `null` is no limit. For series it counts **seasons**. `days` is `null` when the limit never resets. |

The plugin finds the person by their Jellyfin user id, which Seerr stores when a user is imported from
Jellyfin or signs in with Jellyfin. It never guesses by name, and it never creates users in Seerr.

## Titles in lists

Search and discover rows answer with a [list](#basics) of these:

```json
{
  "type": "movie",
  "tmdbId": 603,
  "title": "The Matrix",
  "year": 1999,
  "releaseDate": "1999-03-31",
  "overview": "Set in the 22nd century …",
  "poster": "/FoyarrCompanion/v1/images/poster/abc.jpg",
  "backdrop": "/FoyarrCompanion/v1/images/backdrop/def.jpg",
  "availability": "requested",
  "requestedByMe": true,
  "jellyfinItemId": null
}
```

| `availability` | Meaning |
|---|---|
| `none` | Nobody asked for it and it is not here: offer "Request" |
| `requested` | Asked for: waiting for approval, searching or downloading |
| `partly_available` | Series: part of it is here |
| `available` | Here |
| `blocked` | On Seerr's blocklist: cannot be requested |

- Treat an unknown value like `requested`: show the title, offer no request.
- `releaseDate` is TMDB's main date: the cinema for films, the first episode for series. It may be `null`,
  and so may `year` and `overview`.
- `jellyfinItemId` is the film or series in Jellyfin, **if this person can see it there**. With `available`
  and `null`, it is on the server but not in their libraries, or Jellyfin has not scanned it in yet.
- A film in Jellyfin's library counts as `available` even when Seerr has not noticed it yet; a series
  then counts as `partly_available`.
- `requestedByMe` says whether this person is one of those who asked; a declined request does not count. Who
  else did is never told.

## Search

`GET /v1/search?query=matrix&page=1&language=de-DE`

`query`: 1 to 200 characters. Films and series only; people and collections are left out. Answer: a
[list](#basics) of [titles](#titles-in-lists), best match first. Blocked titles are included, marked
`blocked`.

## Progress

Requests, seasons and single titles share these fields.

### `state`

| `state` | Meaning | Text in the app (S1, S2, S4) |
|---|---|---|
| `none` | Not here, nobody asked for it | "Missing" |
| `waiting` | Waits for approval | "Waiting for approval" |
| `not_released` | Approved, but nothing can be downloaded yet; see [`release`](#release) | "Out digitally on 12 March" |
| `searching` | Approved and out, no download yet | "Searching" |
| `downloading` | In the download queue; see [`download`](#download) | "Downloading · 64 % · about 12 min left" |
| `preparing` | Downloaded, being put into the library | "Preparing" |
| `partly_available` | Series and seasons: part is here, nothing is being downloaded right now | "5 of 10 episodes" |
| `available` | Here | "Ready" |
| `declined` | An admin declined the request | "Declined" |
| `failed` | Seerr could not hand the request on | "Did not work" |
| `removed` | Was here and has been deleted | "Deleted" |
| `blocked` | On Seerr's blocklist | "Blocked" |

Treat an unknown value like `searching`. When several could apply, the first of these wins: `blocked`,
`available`, `downloading`, `preparing`, `waiting`, `partly_available`, `not_released`, `searching`,
`failed`, `declined`, `removed`, `none`.

For a whole series it is worked out from its seasons (for a request: the requested ones). It is `available`
only if all of them are. Otherwise a season that is here counts as `partly_available`, and the same order
decides: season 1 here and season 2 downloading is `downloading`; season 1 here and season 2 searching is
`partly_available`. The `seasons` tell the rest.

### `download`

`null` when nothing is in the queue.

```json
{ "status": "downloading", "percent": 64, "secondsLeft": 720, "count": 2 }
```

| Field | Meaning |
|---|---|
| `status` | `queued`, `downloading`, `paused`, `finished` (waits to be put into the library) or `problem` (the download client reports a warning or an error). Treat an unknown value like `downloading`. |
| `percent` | 0 to 100 over all its downloads by size, rounded down |
| `secondsLeft` | Until the last one is done; `null` when Seerr does not know |
| `count` | How many downloads it is; a season pack counts once |

### `release`

The date that matters for a title that is not out yet; `null` when it is out or no date is known.

```json
{ "date": "2027-03-12", "kind": "digital", "region": "DE" }
```

| `kind` | Text in the app |
|---|---|
| `digital` | "Out digitally on 12 March" |
| `physical` | "Out on disc on 12 March" |
| `cinema` | "In cinemas on 12 March" (no digital date known yet) |
| `tv` | "Starts on 12 March" (first episode of the series or season; `region` is `null`) |

- `digital` wins over `physical`, and both win over `cinema`. An unknown kind: "Out on …". A film's first
  showing on TV counts as `digital`.
- The date is the one for `region`, else the earliest of any country; `release.region` says which country
  it belongs to. It is `null` for a film of which TMDB only has one date without a country.
- A film counts as out as soon as there is a digital or disc release in **any** country, because from then
  on it can be found. Then `state` is `searching`, even if it comes later in the person's own country.
- If only a cinema date is known and it has passed, nobody can say when the film will be out: `searching`.
- `not_released` with `release: null` means that there is no date at all yet.

### `seasons`

`null` for films.

```json
{
  "number": 3,
  "name": "Season 3",
  "airDate": "2026-11-02",
  "state": "downloading",
  "episodes": { "total": 10, "aired": 8, "here": 5, "downloading": 2 },
  "download": { "status": "downloading", "percent": 40, "secondsLeft": 1500, "count": 2 },
  "release": null,
  "requestedByMe": true,
  "requestable": false
}
```

| Field | Meaning |
|---|---|
| `episodes.total` | Episodes of the season, from TMDB through Seerr |
| `episodes.aired` | How many have been broadcast; `null` if unknown |
| `episodes.here` | How many are in Jellyfin's library, counted by the plugin; `null` if Jellyfin does not know the series. Never more than `total`. |
| `episodes.downloading` | How many are in the download queue |
| `requestable` | Whether Seerr would accept a request for this season. It does not once it has found some of its episodes: the rest is up to Sonarr. |

So S4 reads: "Seasons 1 and 2 here, season 3 downloading (5 of 10 episodes)" from `state` `available` for 1
and 2, and `downloading` with `here` 5 of `total` 10 for 3. For a season with the state `available`, show no
numbers: Jellyfin and TMDB sometimes count episodes differently. Season 0 (specials) is in the list only if
Seerr allows requests for specials.

## One title in detail

`GET /v1/titles/movie/603?language=de-DE&region=DE`<br>
`GET /v1/titles/series/1399?language=de-DE`

Answer: all fields of a [title in lists](#titles-in-lists), and these:

```json
{
  "genres": ["Action", "Science Fiction"],
  "runtimeMinutes": 136,
  "rating": 8.2,
  "state": "searching",
  "requestable": false,
  "download": null,
  "release": null,
  "seasons": null
}
```

| Field | Meaning |
|---|---|
| `genres` | May be empty |
| `runtimeMinutes` | Films; for series the usual length of an episode. May be `null`. |
| `rating` | TMDB's average, 0 to 10 with one decimal; `null` without votes |
| `state`, `download`, `release`, `seasons` | See [Progress](#progress) |
| `requestable` | Whether Seerr would accept a request: for series, for at least one season. The person's own permission and quota are in [`me`](#me). |

`state` is `declined` only if the newest request of the calling person was declined and nothing happened
since; it can be requested again then. The `tmdbId` for a title in the library is in Jellyfin's
`ProviderIds.Tmdb`.

## Your requests

`GET /v1/requests?filter=open&page=1&limit=20&language=de-DE&region=DE`

| Parameter | Values |
|---|---|
| `filter` | `all` (default), or `open`: everything except `available`, `declined` and `removed` |
| `limit` | 1 to 50, default 20 |

Answer: a [list](#basics) with the calling person's requests, newest first.

```json
{
  "items": [
    {
      "id": 42,
      "type": "movie",
      "tmdbId": 603,
      "title": "The Matrix",
      "year": 1999,
      "poster": "/FoyarrCompanion/v1/images/poster/abc.jpg",
      "backdrop": "/FoyarrCompanion/v1/images/backdrop/def.jpg",
      "jellyfinItemId": null,
      "is4k": false,
      "requestedAt": "2026-12-27T19:02:11Z",
      "availableAt": null,
      "state": "downloading",
      "requestStatus": "approved",
      "mediaStatus": "processing",
      "download": { "status": "downloading", "percent": 64, "secondsLeft": 720, "count": 1 },
      "release": null,
      "seasons": null
    }
  ],
  "nextPage": null
}
```

| Field | Meaning |
|---|---|
| `id` | Seerr's number of the request |
| `title` | `null` if Seerr could not load the title just now |
| `state`, `download`, `release`, `seasons` | See [Progress](#progress). `seasons` holds only the requested ones. |
| `availableAt` | When it arrived, for `available` and `partly_available`; `null` if Seerr does not know. Lets the row keep "Ready" for a few days. |
| `is4k` | A 4K request made in Seerr itself. All states then mean the 4K version. |
| `requestStatus` | As Seerr reports it: `pending`, `approved`, `declined`, `failed`, `completed` |
| `mediaStatus` | As Seerr reports it: `unknown`, `pending`, `processing`, `partly_available`, `available`, `blocked`, `deleted` |

Show `state`. The two raw values are for diagnostics; an unknown one is passed on as `unknown`.

**How often to ask:** Seerr reads the download queues once a minute and the plugin keeps answers for up to
30 seconds. While something is `downloading` or `preparing` and the row is on screen: every 60 seconds.
Otherwise when the page opens.

## Request a title

`POST /v1/requests` with `Content-Type: application/json`

```json
{ "type": "movie", "tmdbId": 603 }
```

```json
{ "type": "series", "tmdbId": 1399, "seasons": "all" }
```

```json
{ "type": "series", "tmdbId": 1399, "seasons": [2, 3] }
```

`seasons` is required for series (`"all"` or 1 to 100 season numbers) and must be missing for films. `"all"`
leaves out specials.

Answer `201`: the request, exactly as in [Your requests](#your-requests). `state` is `waiting` if an admin
has to approve it, otherwise mostly `searching` or `not_released`.

- The request belongs to the calling person: Seerr applies their permissions, approval rules and quota.
- Seasons that are here or requested already are skipped without an error; `seasons` in the answer says what
  was really requested. If none is left: `409`, `already_available` if all of them are here, otherwise
  `already_requested`.
- Always the normal version, never 4K.
- With `wholeSeriesOnly`, a list of seasons is answered with `400 invalid_request`.
- Errors to expect: `user_unknown`, `not_allowed`, `quota_exceeded`, `blocked`, `already_available`,
  `already_requested`, and the 424s.
- After a timeout the request may have gone through. Trying again is safe: it then says
  `already_requested`.

## Arrivals

`GET /v1/arrivals?since=2026-12-28T09:00:00Z&language=de-DE`

What became available since then, of the titles this person requested, oldest first.

```json
{
  "asOf": "2026-12-28T11:26:00Z",
  "items": [
    {
      "key": "42",
      "requestId": 42,
      "type": "movie",
      "tmdbId": 603,
      "title": "The Matrix",
      "year": 1999,
      "poster": "/FoyarrCompanion/v1/images/poster/abc.jpg",
      "backdrop": "/FoyarrCompanion/v1/images/backdrop/def.jpg",
      "jellyfinItemId": "0123456789abcdef0123456789abcdef",
      "seasons": null,
      "complete": true,
      "availableAt": "2026-12-28T10:41:07Z"
    }
  ]
}
```

| Field | Meaning |
|---|---|
| `asOf` | Send it unchanged as `since` next time. It is the server's clock, so a TV with a wrong time does no harm. |
| `key` | The same arrival has the same key. |
| `seasons` | The numbers of the requested seasons that arrived; `null` for films |
| `complete` | `false`: only the first episodes are there. The rest comes as a new arrival when the season is complete. |
| `jellyfinItemId` | `null` for a few minutes if Seerr was faster than Jellyfin's scan, or if this person cannot see the title |

What the app has to do:

1. **First time for a profile:** call it without `since`. The answer has no items, only `asOf`, so nobody
   gets a flood of old notices.
2. Store `asOf` per profile, and only after the items were stored too.
3. Remember the keys shown lately and skip them: neighbouring time spans overlap a little so that nothing
   gets lost.
4. With `jellyfinItemId: null`, keep the notice and ask for [the title](#one-title-in-detail) later before
   showing "Play".

`since` may be up to 90 days back; an older one counts as 90 days. Every few minutes is often enough.

## Discover rows

| Endpoint | Row | Left out |
|---|---|---|
| `GET /v1/discover/coming-soon?type=movie` | "Coming soon": not released yet, most popular first | What is here |
| `GET /v1/discover/trending?type=all` | "Trending but not here yet": this week's trends in their order | What is here, even in part |
| `GET /v1/discover/service/8?type=movie&region=DE` | "Popular on Netflix" | Nothing; what is here is marked |

- `type`: `movie` or `series`; for `trending` also `all`. Defaults: `movie`, and `all` for `trending`.
- Also `page` and `language`. Answer: a [list](#basics) of [titles](#titles-in-lists). Blocked titles are
  never in a row.
- "What is here" is what is on the server, even if this person cannot see it in Jellyfin.
- "Coming soon" for series means new series, not new seasons of known ones.
- The rows are kept for an hour. What the person requests in the app shows in them at once.

### Streaming services

`GET /v1/discover/services?type=movie&region=DE`

The services TMDB knows for the region, the most important first. The ids stay the same, so the app can
remember which ones a person chose.

```json
{ "region": "DE", "items": [ { "id": 8, "name": "Netflix", "logo": "/FoyarrCompanion/v1/images/logo/ghi.jpg" } ] }
```

## Trends

`GET /v1/trends?type=all&limit=10`

This week's trends, films, series or both, but only titles this person can see in Jellyfin, in the order of
the trends. It works for people unknown to Seerr too.

```json
{
  "window": "week",
  "asOf": "2026-12-28T04:10:00Z",
  "items": [ { "rank": 3, "type": "movie", "tmdbId": 603, "jellyfinItemId": "0123456789abcdef0123456789abcdef" } ]
}
```

| Field | Meaning |
|---|---|
| `type` (parameter) | `all` (default), `movie`, `series` |
| `limit` (parameter) | 1 to 50, default 10 |
| `window` | `week`, or `day` with a Seerr older than 3.2, which has only the day's trends |
| `asOf` | When Seerr was asked. The plugin asks once a day for all people together. If Seerr is down it keeps answering with the last list for up to seven days. |
| `items` | About the first hundred trends are looked at. Fewer matches than `limit`: as many as there are. The rule "fewer than 5, then the server's own Top 10" stays in the app. |
| `rank` | The place in the trends, counted without people |

## Images

`GET /v1/images/{size}/{file}`

The app does not build these paths; it takes them from `poster`, `backdrop` and `logo`. To get another size,
it may replace the size in the path:

| `size` | Pixels |
|---|---|
| `poster` | 300 × 450 |
| `poster-large` | 600 × 900 |
| `backdrop` | 1280 wide |
| `backdrop-large` | 1920 × 800 |
| `logo` | 92 wide |

The answer is a JPEG, PNG or WebP with `Cache-Control: private` and a lifetime of at least a day. The image
comes from Seerr's own image cache. If that is off in Seerr, `features` has no `images`, and `poster`,
`backdrop` and `logo` are `null`: write the title on the tile. Neither the app nor the plugin ever asks TMDB.

## Limits the app should know

| What | Why, and what follows |
|---|---|
| Seerr has no number of episodes that are here, only a state per season | The plugin counts them in Jellyfin's library |
| Download progress needs "Enable Scan" for Radarr and Sonarr in Seerr | Without it there is never a `download`, and titles go from `searching` straight to `available`. The README will say so. |
| Images need "Enable Image Caching" in Seerr, which is off by default | The plugin's settings page will point it out |
| "Preparing" is worked out: the download is finished, the title is not in the library yet | After the import and before the next scan it can say `searching` for a few minutes |
| Seerr answers "unknown title" and "TMDB is down" alike | Both are `seerr_error` |
| Arrivals come from Seerr's own look at the library, every five minutes by default | A title can be `available` a few minutes before its arrival is told |
| Titles of "Popular on …" come in the language set in Seerr, not in `language` | Seerr's parameter of that name filters by original language instead |
| Digital release dates come from TMDB | Often missing for films that have only just been announced |
| The app decides about kids' profiles | Seerr knows no age limits. Foyarr does not ask the plugin in a kids' profile; `trends` only names titles the Jellyfin user may see. |
| Seerr before 3.2 knows only the day's mixed trends, before 3.3 no direct look-up of a Jellyfin user | The plugin gets along without both. Jellyseerr before 3.0 was not looked at. |
| Seerr before 3.2 does not write down when a request was finished | The plugin takes the date of the film's file and the last change of the seasons instead. An arrival can be missed if the file is older than `since`. |

## Changes

| Date | Change |
|---|---|
| 2026-12-28 | First version of `v1` |
| 2026-12-28 | Made clearer while building the plugin; no field, value or code changed: declined requests do not count for `requestedByMe`; TV showings of films count as `digital`; `release.region` can be `null` for films; when a season is not `requestable`; two more limits about arrivals |
