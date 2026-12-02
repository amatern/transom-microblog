# Milestones

Each milestone is shippable and sized for a few focused Claude Code sessions. Each checkbox
should become one GitHub issue and one PR. Story IDs (U#) refer to `SPEC.md` §3.

## M0 — Scaffold and CI
- [x] Solution with `Transom.Core`, `Transom.App` (WinUI 3 packaged), `Transom.Core.Tests`
- [x] DI host, logging with Authorization redaction
- [x] `.editorconfig`, nullable on, warnings-as-errors in Core
- [x] GitHub Actions: build + test on `windows-latest`, Core tests on `ubuntu-latest`
- [x] Empty `NavigationView` shell with Mica, light/dark
**Done when:** CI is green and the app opens to an empty shell.

## M1 — Sign in and text post (U1, U2)
- [x] `TransomJsonContext` (source-generated) with the first real DTOs
- [x] `ICredentialStore` + `PasswordVault` implementation
- [x] Settings → paste app token → verify (`/account/verify` or `q=config`) → show avatar/name
- [x] `MicropubClient.GetConfigAsync`, `PublishAsync` (text + optional title)
- [x] Composer: text, character count, auto Title field over 300 chars, Ctrl+Enter publishes
- [x] Success InfoBar with link to the post; failure keeps text and offers Retry
**Done when:** I can publish a text post from the app and see it on my blog.

**Verified manually** (2026-09-24, real account, PR #3): Ctrl+Enter publishes and plain Enter still
inserts a newline; the signed-in indicator shows avatar + name and clears on sign out; publishing
offline shows "You appear to be offline…" with a working Retry and keeps the composed text; drafts
save with a working preview link; the 300-character Title boundary works both appearing and
disappearing; sign-in survives an app restart. Test drafts created during verification were
deleted from the account afterward.

## M2 — Images (U3)
- [x] Media endpoint upload with progress (`multipart/form-data`, part `file`)
- [x] App `IImageProcessor`: resize to 2048 px, JPEG q85, strip metadata; GIF passthrough
- [x] Composer image tray: picker, drag-drop, clipboard paste, reorder, remove
- [x] Alt text per image; `photo[]` + `mp-photo-alt[]` in publish
**Done when:** a post with 3 images and alt text appears correctly on the blog.

**Verified manually** (2026-09-25, real account, PR #5): images added via picker, drag-drop, and
clipboard paste; alt text kept; EXIF/GPS stripped from an uploaded JPEG; an animated GIF still
animates after publish; a mid-upload network failure shows a per-image error and Retry re-uploads
only that image, leaving other images and composed text intact; a corrupt file shows an error
InfoBar instead of crashing the app; the 10-image cap holds and an 11th is refused; a two-image
draft published with both photos in the correct order and alt text intact. Test drafts created
during verification were deleted from the account afterward.

**Re-verified** (2026-09-27, after the post-review fixes on PR #5): removing an image mid-upload
leaves the app running and the composed text intact (a debugger break on `TaskCanceledException`
under F5 is expected; the exception is handled); a second alt-text prompt waits for the first to
close instead of crashing; a failed upload shows its reason under the tile; clipboard paste still
adds images; alt text is editable after add via the tile's Alt button and the warning badge; the
tray holds up at 10 images and in a narrow window.

## M3 — Timeline (U4)
- [x] JSON Feed + `_microblog` models and `TimelineClient` (timeline, paging with `before_id`/`since_id`)
- [x] Spike: `HtmlToXamlConverter` vs WebView2 — record decision in SPEC §12
- [x] Virtualized timeline list, avatars cached, relative times, image thumbnails + viewer
- [x] Refresh + 2-minute poll with "N new posts" pill; keep scroll position
- [x] Open in browser / copy link
**Done when:** I can read my timeline smoothly and scroll back a few hundred posts.

**Verified manually** (2026-12-01, real account, PR #7): first load with absolute-time tooltips and
relative times that keep updating; paging back about 300 posts (to Nov 19–21) with no duplicates and
loading ahead of the bottom; links, text selection and copy; the "N new posts" pill at the top and
scrolled 5 hours and 6 days back, where the reading position never moved; offline warning bar, footer
Retry and self-recovery of the poll; fast scroll with no wrong avatars; keyboard navigation; Narrator
on posts, buttons and the pill; navigation to New post and back; a light/dark switch while running.
Not seen on screen, covered by tests only: the unsupported-content notice (post 101569762 was not in
the timeline) and the no-avatar initials (no such post in the timeline).

Fixed after that pass, **not yet re-checked by hand**: the pill moved into the header row so it can't
cover text (it covered post text in the first version); Tab order is now Refresh, pill, list; the image
viewer (opened and closed on a real photo post; Previous/Next not seen on screen, since no multi-photo
post was in view). The reported missing space after italic text is not a parser bug (tests added).

## M4 — Conversations, replies, mentions, bookmarks (U5, U6)
- [ ] Conversation view (`/posts/conversation`)
- [ ] Reply (`/posts/reply`) from timeline and conversation, pre-filled `@username`
- [ ] Mentions, Discover, Bookmarks feeds; bookmark toggle
- [ ] User profile view (`/posts/<username>`), follow/unfollow
**Done when:** I can hold a conversation entirely inside the app.

## M5 — Drafts, categories, multiple blogs (U7, U8)
- [ ] Local draft store with 3-second autosave, Drafts page, resume/delete
- [ ] Server drafts: publish with `post-status=draft`, list via `q=source`
- [ ] Categories picker (`q=category`)
- [ ] Blog picker from `destination[]`; `mp-destination` on posts and uploads
**Done when:** a half-written post survives closing the app, and I can post to my second blog.

## M6 — Tray, hotkey, quick post (U9)
- [ ] Tray icon (open, quick post, quit), minimize to tray, start with Windows
- [ ] Global hotkey (default Ctrl+Alt+M, configurable)
- [ ] Quick-post window (always on top, Esc hides and keeps the draft)
**Done when:** I can post from anywhere in Windows without opening the main window.

## M7 — v1.0 release
- [ ] IndieAuth sign-in (PKCE, loopback redirect, system browser) (U10)
- [ ] Accessibility pass (Accessibility Insights), keyboard shortcut sheet (F1)
- [ ] Release workflow: signed MSIX + `.appinstaller` on tag `v*`
- [ ] README screenshots, install guide, CHANGELOG
**Done when:** v1.0.0 is on GitHub Releases and installs cleanly on a fresh PC.

## Later
- Edit/delete posts (Micropub update/delete)
- Toast notifications for mentions
- Providers: generic Micropub, Mastodon, Bluesky (see SPEC §9)
- Syndication targets from q=config (mp-syndicate-to) (see SPEC §9)
- winget / Microsoft Store listing
