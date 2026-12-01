# CLAUDE.md — working agreement for Claude Code

Transom is a native Windows client for Micro.blog. Read `SPEC.md` before any feature work
and `docs/milestones.md` to see what's in scope right now. Only build what the current
milestone asks for.

## Stack
- .NET 10, C#, WinUI 3 (Windows App SDK, packaged MSIX), MVVM with CommunityToolkit.Mvvm.
- DI via Microsoft.Extensions.Hosting; HTTP via `IHttpClientFactory`.
- `System.Text.Json` source generation (`TransomJsonContext`). No Newtonsoft.
- Tests: xUnit, fake `HttpMessageHandler`, JSON fixtures in `tests/Transom.Core.Tests/Fixtures/`.

## Layout
- `src/Transom.Core` — protocol, models, providers, drafts. **Must not reference WinUI or
  any `Windows.*` API.** It builds and tests on Linux.
- `src/Transom.App` — WinUI views, view models, platform services.
- `tests/Transom.Core.Tests`

## Commands
```powershell
dotnet restore Transom.sln -p:Platform=x64
dotnet build Transom.sln -c Debug -p:Platform=x64
dotnet test tests/Transom.Core.Tests
dotnet format --verify-no-changes
```
Restore and build must use the same `-p:Platform`. A restore without it produces assets that
the x64 WinUI build can't use (NETSDK1047).

Run the app from Visual Studio 2022+ (Transom.App (Package) profile) or
`dotnet run --project src/Transom.App -p:Platform=x64`.

Transom.App must have `Deploy.0` in every solution config, or F5 fails with "needs to be
deployed". Keep it when regenerating or editing the .sln.

Don't keep the working copy in a synced folder (Dropbox/OneDrive): sync locks `bin\…\AppX`
and deploy fails with DEP0500.

## Rules
1. **Never log, print, persist or commit tokens.** Tokens live in `PasswordVault` only.
   The logging handler redacts `Authorization`. Test tokens are obviously fake (`test-token`).
2. No real network calls in tests. Record fixtures by hand from API docs; strip personal data.
3. Provider-specific code stays in `Core/Providers/<Name>/`. UI talks to `IBlogProvider` /
   `ITimelineProvider` and checks `Capabilities`/`Limits` — never `if (provider is MicroBlog…)`.
4. Every async method takes a `CancellationToken`. No `.Result` / `.Wait()`.
5. View models have no WinUI types; they are unit-testable. Use `[ObservableProperty]` and
   `[RelayCommand]`.
6. The composer must never lose user text: autosave drafts before any network call.
7. Accessibility: every interactive control gets `AutomationProperties.Name`; keyboard works
   everywhere.
8. Nullable reference types on, warnings as errors in Core.
9. Keep PRs small — one milestone task per PR, with tests. Update `SPEC.md` if a decision
   changes, and tick the box in `docs/milestones.md`.
10. When an interface gains or changes a member, update every implementation — including test
    doubles — in the same commit. CI builds the whole solution, so a half-updated interface
    breaks the build for every task in between.
11. No silently swallowed failures on a user-triggered action. Any `catch` (or a defensive
    early-return that stands in for one) either shows the error InfoBar or logs loudly — never
    just `return`. A button that does nothing is worse than one that reports an error: it looks
    fixed, it isn't, and nothing points back to why.
12. **`App.OnUnhandledException` is a last-resort logger. It never sets `Handled = true`.**
    By the time an exception gets there, nothing knows what it interrupted, so "handling" it
    would keep running on half-updated state: a tile stuck Uploading, a dialog gate still held.
    It would also hide the bug, the same failure Rule 11 forbids at app scale. Catch at the
    entry point instead. Every `async void` handler and every `[RelayCommand]` async body wraps
    its whole body, from the first line, in a `try` that reports through an InfoBar and the
    logger. Handle *expected* cancellation (e.g. removing an image mid-upload) as a normal
    outcome where the code knows it's expected, not by exempting `OperationCanceledException`
    in the top-level catch. An exempted cancellation escapes `async void` and crashes the app.
    A test that `await`s through `Task.WhenAny` never observes the exception; await the task
    itself.

## Style
- File-scoped namespaces, `var` when the type is obvious, records for DTOs/models.
- XAML: use `x:Bind`, theme resources (no hard-coded colors), Fluent icons (`SymbolIcon`/`FontIcon`).
- Tab order is XAML declaration order. A control declared after the list (an overlay pill, say) is
  tabbed after the list, and an overlay covers post text. Give such controls a reserved slot in the
  layout, declared in reading order, instead of floating them over the list.
- A `ContentDialog` is capped at 548 px wide. Set `ContentDialogMaxWidth`/`ContentDialogMaxHeight` in
  the dialog's own `Resources` to size it to the window, and cap the image height so the text under it
  isn't clipped.
- Driving the app for a check: UI Automation `FindAll` by name "Close" also matches the window's
  title-bar button. Filter by position or control type, or the app closes under you.
- x:Bind never converts string→ImageSource/Uri. Use a converter that returns null for empty
  values. A bad binding shows up only at runtime, as ArgumentException "value".
- x:Bind never sets `DataContext` on the elements it binds (that's a `{Binding}`-only mechanism).
  A code-behind `Click` handler inside an `x:Bind`-only `DataTemplate` that reads
  `((FrameworkElement)sender).DataContext` gets `null`, not the item — it compiles, and the
  failure is a silent no-op, not an exception. Bind `Tag="{x:Bind}"` on the element and read
  `.Tag` instead.
- Public APIs in Core get XML doc comments.

## Commits
Conventional commits (`feat:`, `fix:`, `docs:`, `test:`, `chore:`), referencing the issue
(`feat: timeline paging (#12)`).
