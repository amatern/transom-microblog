# Transom — Specification

> A native Windows client for [Micro.blog](https://micro.blog), built with WinUI 3.
> Repository: `transom-microblog` on GitHub. Co-written with Claude. Status: **draft v0.1** (2026-09-21).

## 1. Why

Micro.blog has good clients on iOS, Android and macOS, but no dedicated Windows client
([third-party apps list](https://help.micro.blog/t/third-party-apps/46)). Windows users post
through the web UI. Transom is a fast, keyboard-friendly, native-feeling app for **reading the
timeline and publishing short posts with images**, designed so other blogging platforms can be
added later.

## 2. Goals and non-goals

### Goals (v1.0)
- Read the Micro.blog timeline, mentions, discover and bookmarks; open conversations; reply.
- Compose and publish posts (short and long/titled), with Markdown.
- Upload images (drag-drop, paste, file picker) with alt text.
- Drafts: local autosave and Micro.blog server-side drafts.
- Multiple Micro.blog blogs per account (`mp-destination`).
- Quick-post window from tray icon and a global hotkey.
- Feels native: Fluent design, Mica, light/dark, keyboard shortcuts, accessible.
- A provider abstraction so other platforms can be added without rewriting the UI.

### Non-goals (v1.0)
- Editing blog themes, pages, or Micro.blog account settings.
- Podcasts, video upload, newsletters, book shelves.
- Direct cross-posting to Mastodon/Bluesky (Micro.blog already cross-posts; see §9).
- macOS/Linux builds.

## 3. Users and core stories

Primary user: someone with a Micro.blog account who writes short posts and reads the timeline
on a Windows PC.

| # | Story | Milestone |
|---|---|---|
| U1 | I paste an app token once and stay signed in securely. | M1 |
| U2 | I write a short post and publish it in under 5 seconds. | M1 |
| U3 | I drag or paste an image in, add alt text, and publish. | M2 |
| U4 | I scroll my timeline, newest first, and new posts appear without losing my place. | M3 |
| U5 | I open a conversation, read the thread, and reply. | M4 |
| U6 | I see my mentions and bookmark posts to read later. | M4 |
| U7 | I start a long post, close the app, and find my draft when I return. | M5 |
| U8 | I choose which of my blogs to post to. | M5 |
| U9 | I press a hotkey anywhere in Windows, type a thought, hit Ctrl+Enter, done. | M6 |
| U10 | I sign in through my browser instead of pasting a token. | M7 |

## 4. UX

### 4.1 Main window
`NavigationView` (left rail) with sections:
- **Timeline** (default), **Mentions**, **Discover**, **Bookmarks**, **My posts**, **Drafts**
- Footer: account/blog switcher, **Settings**
- A persistent **New post** button (Ctrl+N) opens the composer.

Timeline item layout: avatar, display name, @username, relative time (tooltip = absolute), post
body, image thumbnails (click → full-size viewer), actions: **Reply**, **Conversation**,
**Bookmark**, **Open in browser**, **Copy link**.

Behaviours:
- Infinite scroll downward (`before_id`); pull/refresh button and auto-poll every 2 min
  (`since_id`). New items appear behind a "N new posts" pill; scroll position is preserved.
  Decided in M3 (2026-12-01, after trying it): **new posts wait behind the pill even when the list
  is scrolled to the top**; nothing is revealed automatically, so the post under your eyes never
  moves. The pill sits in the Timeline header row (never over post text); Refresh, F5 or Ctrl+R
  reveals pending posts. If a poll returns a full page of new posts there may be a gap before
  them: the pill then says "N+ new posts" and revealing replaces the list with the newest page
  instead of splicing it in.
- Clicking @mentions opens that user's posts in-app; links open in the default browser.
- Unread position remembered per feed across restarts. **Later (not built in M3).**

Timeline items deferred from M3, to pick up later:
- Remember the unread position per feed across restarts.
- Cold start from a cached first page, so the list shows instantly while the network call runs.
  (Cold start currently waits for the first network page; see §10.)
- Mastodon custom-emoji shortcodes in display names show as plain text, e.g. `cygnoir :prami_pride:`.
  Micro.blog's feed gives no emoji images for them; render or strip them when Mastodon support lands.

### 4.2 Composer
- Multi-line text box, Markdown supported. Live character count; **Title** field appears
  automatically when the text exceeds 300 characters (Micro.blog's short/long post threshold)
  and can be shown manually.
- Optional Markdown **Preview** toggle (Markdig → rendered).
- Image tray under the text: thumbnails, per-image **alt text** (prompted on add and editable
  afterward via a button on the tile and the missing-alt-text warning badge itself; warning if
  empty, never blocking), remove, reorder.
- Category picker (loaded from the blog), blog picker (if >1), **Save draft**,
  **Publish** (Ctrl+Enter).
- Upload progress per image; posting is blocked until uploads complete.
- On failure: text is never lost; show error InfoBar with **Retry**.

### 4.3 Quick-post window
Small, always-on-top window (text + image + Publish). Opened from tray icon or global hotkey
(default Ctrl+Alt+M, configurable). Esc hides it, keeping contents as a local draft.

### 4.4 Settings
Account(s) and sign-out, default blog, hotkey, image settings (max dimension, JPEG quality,
strip metadata — on by default), poll interval, theme, start with Windows, minimize to tray.

- **Post as draft (safe testing)** — sends `post-status=draft` instead of publishing live;
  Debug builds default this on so manual smoke testing never creates public posts. Toggle it
  off to test a real publish.

### 4.5 Accessibility and polish
All actions keyboard-reachable; `AutomationProperties.Name` on every control; high-contrast
works; respects system text scaling; Mica backdrop; light/dark follows system.

## 5. Architecture

```
Transom.sln
├─ src/Transom.Core        net10.0 class library — NO WinUI references
│   ├─ Providers/           IBlogProvider, ITimelineProvider, capabilities
│   ├─ MicroBlog/           Micropub + JSON API clients, DTOs
│   ├─ Media/               IImageProcessor abstraction
│   ├─ Rendering/           HTML → RichContent parser (HtmlAgilityPack)
│   ├─ Drafts/              local draft store (JSON files)
│   └─ Models/              Post, TimelineItem, Author, MediaItem, Draft, BlogInfo
├─ src/Transom.App         WinUI 3 app (Windows App SDK, packaged MSIX)
│   ├─ Views/ ViewModels/   MVVM (CommunityToolkit.Mvvm)
│   ├─ Services/            credentials, image processing, tray, hotkey, notifications
│   └─ Rendering/           RichContent → RichTextBlock renderer
└─ tests/Transom.Core.Tests  xUnit; HTTP mocked
```

Key choice: all network/protocol logic lives in `Transom.Core` so it is testable on any OS
(including Linux CI) and reusable if a CLI or other front-end is ever added.

### 5.1 Stack
- .NET 10 (LTS), C#, Windows App SDK (latest stable), WinUI 3, packaged (MSIX).
- CommunityToolkit.Mvvm; Microsoft.Extensions.DependencyInjection/Hosting/Http/Logging.
- `System.Text.Json` with source generation.
- Markdig (Markdown preview), HtmlAgilityPack (HTML → XAML rendering).
- Images: `Windows.Graphics.Imaging` (resize/re-encode, which drops EXIF) in the App layer.
- Credentials: `Windows.Security.Credentials.PasswordVault`.
- Tests: xUnit + a fake `HttpMessageHandler`.

### 5.2 Provider abstraction

```csharp
public interface IBlogProvider
{
    string Id { get; }                     // "microblog", later "mastodon", "bluesky"
    ProviderCapabilities Capabilities { get; }
    Task<AccountInfo> VerifyAsync(CancellationToken ct);
    Task<IReadOnlyList<BlogInfo>> GetBlogsAsync(CancellationToken ct);
    Task<IReadOnlyList<string>> GetCategoriesAsync(BlogInfo blog, CancellationToken ct);
    Task<MediaItem> UploadMediaAsync(Stream data, string fileName, string contentType,
                                     IProgress<double>? progress, CancellationToken ct);
    Task<PublishResult> PublishAsync(PostDraft draft, CancellationToken ct);
    Task<IReadOnlyList<RemoteDraft>> GetRemoteDraftsAsync(BlogInfo blog, CancellationToken ct);
}

public interface ITimelineProvider
{
    Task<TimelinePage> GetFeedAsync(FeedKind kind, PageRequest page, CancellationToken ct);
    Task<IReadOnlyList<TimelineItem>> GetConversationAsync(string postId, CancellationToken ct);
    Task ReplyAsync(string postId, string content, CancellationToken ct);
    Task SetBookmarkAsync(string postId, bool bookmarked, CancellationToken ct);
}

[Flags] public enum ProviderCapabilities
{ None = 0, Titles = 1, Categories = 2, RemoteDrafts = 4, MultipleBlogs = 8,
  AltText = 16, Markdown = 32, Timeline = 64 }

public record ProviderLimits(int? MaxChars, int? MaxImages, long? MaxImageBytes);
```

The UI reads `Capabilities`/`Limits` to show or hide features (e.g. no Title field for
Bluesky, character counter turns red at 300 for Bluesky, 500 for Mastodon).

## 6. Micro.blog API reference (what v1 uses)

Base URL `https://micro.blog`. All requests: `Authorization: Bearer <token>`.

### 6.1 Auth
- **v1:** user creates an app token at micro.blog → Account → **App tokens** and pastes it.
  - Scope required: **Read and write** (not "Read only" or "Create content"), since M3+ reads the timeline.
- Verify token and fetch profile — confirmed 2026-09-21 against
  [help.micro.blog/t/verifying-tokens/102](https://help.micro.blog/t/verifying-tokens/102):
  `POST /account/verify`, form-encoded body `token=<token>` (no `Authorization` header needed;
  the token being checked *is* the body param). Also used to exchange a temporary email
  sign-in token for a permanent one, and apps should call it "on app launch or once every few
  days" to catch revocation.
  - Success (`200`):
    ```json
    {
      "token": "HIJKLMNOP",
      "name": "Manton Reece",
      "username": "manton",
      "avatar": "https://micro.blog/manton/avatar.jpg",
      "default_site": "manton.micro.blog",
      "expires_at": "..."
    }
    ```
    The returned `token` can differ from the one sent (e.g. a non-expiring token may come back
    with an expiry once verified) — Transom must store the returned `token`, not just keep the
    pasted one, and treat `expires_at` as optional/nullable (format unconfirmed).
  - Error: `{"error": "App token was not valid."}` (status code unconfirmed by docs; M1 treats
    any non-2xx or an `error` field as invalid and falls back to `GET /micropub?q=config` if
    `/account/verify` itself is unreachable — that fallback's response shape is confirmed in §6.2).
- **M7:** IndieAuth sign-in with PKCE and a loopback redirect (`http://127.0.0.1:<port>/`),
  system browser, no embedded web view.

### 6.2 Posting (Micropub) — [docs](https://help.micro.blog/t/posting-api/96)
| Purpose | Request |
|---|---|
| Config, blogs, media endpoint | `GET /micropub?q=config` → `media-endpoint`, `destination[]` |
| Categories | `GET /micropub?q=category` *(standard Micropub; confirm in M5)* |
| Create post | `POST /micropub` form-encoded: `h=entry&content=...` |
| Title | `name=...` |
| Category | `category[]=...` (repeatable) |
| Image | `photo[]=<url>` + `mp-photo-alt[]=<alt>` (same order) |
| Draft | `post-status=draft` → response includes `preview` URL |
| Target blog | `mp-destination=<blog uid>` |
| List posts/drafts | `GET /micropub?q=source` (+ `mp-destination`, filter `post-status`) |
| Update / delete | JSON `{"action":"update"|"delete","url":...}` (W3C Micropub) — v1.1 |

Success: `201 Created` / `202 Accepted` with `Location` header = post URL.

**`q=config` shape confirmed** (2026-09-24, against a real account — resolving the M1 discovery
note that flagged this as unverified): `destination[]` **is present even for a single-blog
account** (the public docs' minimal example just omits `destination` entirely, which is what made
this unconfirmed — a real single-blog response still returns a one-entry array, matching the
multi-blog shape). Each destination carries:
```json
{"uid": "https://example.micro.blog/", "name": "example.micro.blog",
 "microblog-audio": true, "microblog-default": true, "microblog-title": "Example Blog"}
```
`name` is the domain; `microblog-title` is the human-chosen blog title — prefer it when showing a
blog to the user (`BlogInfo.DisplayName`), falling back to `name`. `microblog-default` flags the
blog to publish to when the user hasn't chosen one; when no destination is flagged (not guaranteed
present), Transom treats the first one as the default. `microblog-audio` is unused by v1.

The response also includes fields not modelled yet, kept here for the milestones that need them:
- `post-types[]` — each post type's allowed `properties`. Confirms `photo`/`mp-photo-alt` for photo
  posts (M2), and `category`/`post-status`/`mp-destination` for notes (M5). Also `mp-channel`
  (`channels[]`, e.g. `default`/Posts, `pages`/Pages) for M5+.
- `syndicate-to[]` — the account's cross-posting targets (Medium, Mastodon, Flickr, Bluesky, Nostr
  in the confirmed response). See §9: for Micro.blog users this is the preferred route to those
  platforms over separate providers.

**Media upload:** `POST <media-endpoint>` (`https://micro.blog/micropub/media`),
`multipart/form-data`, part name `file` → `202 Accepted`, `Location: https://…/uploads/…jpg`.
Pass `mp-destination` when the user has multiple blogs.

### 6.3 Reading (JSON API) — [docs](https://help.micro.blog/t/json-api/97)
Responses are [JSON Feed](https://jsonfeed.org) with `_microblog` extension fields.

| Feed | Request |
|---|---|
| Timeline | `GET /posts/timeline` |
| Mentions | `GET /posts/mentions` |
| Discover | `GET /posts/discover` (and `/posts/discover/<collection>`) |
| Photos | `GET /posts/photos` |
| Bookmarks | `GET /posts/bookmarks`; add `POST /posts/bookmarks` (`id`); remove `DELETE /posts/bookmarks/<id>` |
| User's posts | `GET /posts/<username>` |
| Conversation | `GET /posts/conversation?id=<id>` |
| Reply | `POST /posts/reply` (`id`, `content`) |
| Follow | `POST /users/follow` / `POST /users/unfollow` (`username`), `GET /users/is_following?username=` |

Pagination: `count`, `before_id` (older), `since_id` (newer).

**Timeline shape confirmed (2026-12-01, real account, 5 pages / 199 posts, structure only):**
1. **Item:** keys `id`, `url`, `content_html`, `summary`, `date_published`, `author`, `_microblog`.
   `id` is always a JSON **string** (tolerate numbers anyway). `date_published` is ISO 8601 with a
   numeric offset (`2026-09-27T14:05:00+00:00`). `_microblog` item keys seen: `date_relative`,
   `date_timestamp`, `is_favorite`, `is_bookmark`, `is_conversation`, `is_deletable`, `is_linkpost`,
   `is_mention`, `is_podcast`, `edit_url`, `note`, `syndication`, `audio`. `author` keys: `name`,
   `url`, `avatar`, `_microblog.username`. `avatar` was present on all 199 sampled authors, so empty
   or missing avatars are not observed in this sample but remain possible (M1 crashed on one).
2. **Photos:** a bare `<img>` with `src alt width height class loading`, usually a top-level
   sibling of `<p>`, occasionally inside a `<div>` or `<p>`. No `<figure>`, and no wrapping `<a>`.
3. **`since_id`:** returns the **newest** posts newer than the id, not the ones right after it.
   `since_id=<10th newest>&count=3` returned the 3 newest; `since_id=<newest>` returns an empty
   `items`. So a full page from a poll may skip posts between it and what is shown (the plan's gap
   model holds).
4. **End of feed:** `GET /posts/timeline?before_id=1` returns an empty `items`. The end of the
   timeline itself wasn't walked (it is thousands of posts); `before_id` pages never overlapped
   across 5 pages. **`GET /posts/<username>` ignores `before_id`**: it returns the same newest
   posts every time, so it cannot be paged that way (M4 needs another approach for profiles).
   `count` there behaves oddly (default 50; `count=5` gave 10; `count=40` gave 80). Treat that
   endpoint as unpaged and de-duplicate by id.
5. **Maximum `count`:** 40. `count=100` and `count=200` both returned 40.
6. **Headers:** `Server, Date, Access-Control-*, Connection, Content-Type, Content-Length`. No
   rate-limit headers and no `Retry-After` on normal calls (none seen on 429 either: never
   triggered).

Tags in the 199 sampled posts: `p` 227, `a` 180, `img` 30, `blockquote` 11, `span` 17, `br` 9,
`em` 6, `code` 2, `audio` 2, `strong` 1, `div` 1. No `iframe`, `video`, `table`, `ul`/`ol`, `pre`
or `figure` appeared, so those are covered by hand-written samples only.

Rendering: `content_html` is parsed by `Core/Rendering/HtmlContentParser` into `RichContent`, which
`App/Rendering` renders into a `RichTextBlock`, supporting `p, br, a, strong/b, em/i, blockquote, ul/ol/li, code, pre, img`, h1–h6 (bold)
(images become thumbnails below the text). Unknown tags degrade to their text. No scripts,
no iframes. Only absolute http(s) links and images survive (relative ones resolve against the post URL). Tables and embedded media set the **Open in browser** fallback, as do items too complex to render.

### 6.4 Rate limits and etiquette
Poll no more often than every 60 s; back off exponentially on 429/5xx; send a
`User-Agent: Transom/<version> (+https://github.com/amatern/transom-microblog)`.

## 7. Images
- Sources: file picker (multi-select), drag-drop, clipboard paste (bitmap or file).
- Types: JPEG, PNG, GIF (animated GIF uploaded untouched), WebP, HEIC (if codec present).
- Processing (on by default, configurable): resize so the long edge ≤ 2048 px, re-encode JPEG
  q=85, which strips EXIF/GPS. PNG stays PNG unless > 5 MB.
- Up to 10 images per post (Micro.blog shows multiple photos as a gallery).
- Alt text stored with the draft; empty alt text shows a gentle warning, never blocks.

## 8. Storage, security and privacy
- Tokens: `PasswordVault` only (resource `Transom`, user = account id). Never in settings
  files, logs, crash reports or exceptions.
- Settings: `ApplicationData.Current.LocalSettings`.
- Drafts: JSON in `LocalFolder/drafts/`, autosaved every 3 s while typing; images copied into
  the draft folder until published.
- Cache: avatars and thumbnails in `LocalCacheFolder`, capped at 200 MB (LRU).
- Logging: `Microsoft.Extensions.Logging` to a rolling file in `LocalFolder/logs`, with the
  `Authorization` header redacted. No telemetry.

## 9. Other platforms (post-v1)
Micro.blog already cross-posts to Mastodon, Bluesky, Threads, LinkedIn, Tumblr and others, so
direct posting is only worth it for people who don't route everything through Micro.blog.

**For Micro.blog users specifically, this is now the preferred route, not separate providers:**
`q=config`'s `syndicate-to[]` (§6.2, confirmed 2026-09-24) lists the account's own configured
cross-posting targets. A per-post syndication checkbox list sending `mp-syndicate-to=<uid>` and
letting Micro.blog do the cross-posting is less work than a Mastodon/Bluesky `IBlogProvider` and
doesn't need separate credentials. The table below is still relevant for non-Micro.blog accounts
(generic Micropub, or platforms Micro.blog itself doesn't syndicate to).

| Provider | Effort | Notes |
|---|---|---|
| Generic Micropub (WordPress + IndieWeb plugin, others) | Low | Reuse Micropub client; IndieAuth discovery needed |
| Mastodon | Low–Med | OAuth app registration per instance; `/api/v2/media`; 500 chars |
| Bluesky | Medium | AT Protocol; 300 graphemes; link/mention facets; ~1 MB image blobs; app password or OAuth |
| WordPress.com / Ghost | Medium | Different auth; posts are HTML/Lexical |

Rule for the codebase: **nothing outside `Providers/<name>/` may know which provider is active**,
other than through `Capabilities` and `Limits`.

## 10. Quality bar
- Cold start to usable timeline < 2 s on a typical machine. (M3 waits for the first network page;
  showing a cached first page instantly is deferred, see §4.1. Measured in the M3 spike: 0.7–2.7 s.)
- Timeline scrolling stays smooth with 1,000 items (virtualized `ItemsRepeater`/`ListView`).
- No data loss: composer text survives crashes, network failures and app closes.
- Core library ≥ 80% line coverage; every API call has a test using recorded JSON fixtures.
- Accessibility Insights FastPass passes on main window and composer.

## 11. Distribution
- GitHub Releases: MSIX + `.appinstaller`, self-signed at first (install instructions in README),
  later a trusted cert (e.g. Azure Trusted Signing) and **winget**; Microsoft Store is optional.
- GitHub Actions: build + test on every PR (`windows-latest`); Core tests also on
  `ubuntu-latest`; release workflow on tags `v*`.

## 12. Open questions
1. ~~Final app name~~ — decided 2026-09-21: **Transom**, repo `transom-microblog`. Store listing: "Transom – a Micro.blog client".
2. HTML rendering (spike 2026-12-01; **decided at Checkpoint 1, confirmed on screen at Checkpoint 2**: Narrator,
   runtime light/dark switching and rendering of real posts all passed): a custom
   HTML → `RichTextBlock` converter, not WebView2. Spike code is on the unmerged `m3-spike` branch.
   Decision rule (fixed before measuring): converter wins if it (a) renders ≥ 95% of captured posts
   with no visible content loss, (b) reaches first item ≤ 2 s cold, (c) holds median ≥ 55 fps on the
   scripted scroll, (d) exposes text and links to a screen reader, (e) follows a runtime light/dark
   switch. Measured on 213 items (13 hand-written constructs + 200 real posts), 1536×960 display,
   real images over the network:

   | | Converter | WebView2 (one document) |
   |---|---|---|
   | First item, cold, 5 launches (ms) | 2681, 1018, 660, 1564, 1487 (median 1487) | 2448, 1320, 1252, 2226, 1977 (median 1977) |
   | Scroll fps per second, 12 s at 2,000 px/s | 60 59 59 58 59 49 55 58 60 60 58 60 (median 59, worst 49) | 60 throughout (median 60) |
   | Private memory after load / bottom / back at top (MB) | 237 / 203 / 138 (1 process) | 315 / 498 / 521 (8 processes) |
   | Working set at the same points (MB) | 323 / 295 / 231 | 616 / 826 / 850 |
   | Screen reader tree (UI Automation, not Narrator) | text, links (focusable), images with names | not exposed to a generic UIA client; unverified |
   | Document size | n/a | 116 KB for 213 items |

   Not measured: Narrator itself, text selection feel, fidelity against micro.blog's own pages,
   runtime light/dark switching (all manual, listed for the human at Checkpoint 1); more than ~213
   items; scroll at 1,000 items. The converter's first launch was 2.7 s, the one run over the 2 s
   bar; the other four were 0.66–1.56 s. Launch time includes the process start, not warm-up of
   later runs. With the 4,000 px/s first attempt the converter dropped to 2–20 fps while realizing
   items; at a realistic 2,000 px/s it didn't.

   Why the converter: it meets (b)–(d) with room, uses roughly 40% of WebView2's memory at this size
   and the gap widens with every item (the WebView document keeps all posts), and it's the only one
   whose accessibility I could verify. WebView2 is better at fidelity and cross-post text selection
   and would be the answer if real timelines held embeds the converter can't show; the 200 sampled
   posts had two `<audio>` and nothing else unsupported, and unsupported posts fall back to Open in
   browser. **Close call on (a) and (e)**: I verified them by tag coverage and design, not by eye.
   **What would change my mind:** the human finds visible loss in more than ~5% of posts, Narrator
   handles the converter badly, or runtime theme switching doesn't re-colour it.
3. Should replies support images? (JSON API reply is text-only; could post via Micropub
   `in-reply-to` instead.)
4. Toast notifications for new mentions — v1 or later?
5. Edit/delete existing posts — v1.1?
