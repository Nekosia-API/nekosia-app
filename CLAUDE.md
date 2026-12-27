# Development notes

**Nekosia API App** (internally "Anime Images") is a .NET 11 Avalonia desktop application for Windows, macOS and Linux that browses anime images from the Nekosia API (api.nekosia.cat). It includes browsing history with favicon caching, session management, an embedded native browser and relaxation toast notifications.

**Key technologies:**
- .NET 11 (`net11.0-windows10.0.26100.0` for Windows targets, minimum Windows 10 1903; `net11.0` otherwise), nullable and implicit usings enabled
- Avalonia 12 with the Fluent 2 theme (`Avalonia.Themes.Fluent2`), compiled bindings by default
- `Avalonia.Controls.WebView` (`NativeWebView`: WebView2, WKWebView, WPE/WebKitGTK). WebView2 Core adds Windows-only features (the WPF and WinForms adapters are removed from references)
- Microsoft.Data.Sqlite, NLog, System.Text.Json
- WinRT toasts on Windows; `osascript`/`notify-send` elsewhere (no click activation)

**Platforms:** x64, x86 (Windows only), ARM64. The target OS comes from `-r` or the build host; `Platform` selects the `RuntimeIdentifier`; Release uses embedded symbols and ReadyToRun on publish. Dependency PDB files are removed from build and publish output.

## Building and Checks

```bash
dotnet build "NekosApp/Anime Images.csproj" -p:Platform=x64
dotnet run --project Tests/MigrationChecks -p:Platform=x64
dotnet build "NekosApp/Anime Images.csproj" -r linux-x64 -p:Platform=x64
```

`Tests/MigrationChecks` is a console regression suite that tests the app assembly through `InternalsVisibleTo`. It must call `Program.UseEnvironment` with a temporary directory and the fake handler before anything else, so it never touches user data or the network.

The app builds with `AnalysisLevel=latest-recommended` and must stay free of warnings on Windows, Linux and macOS targets. Guard Windows APIs with `OperatingSystem.IsWindows()`, `BrowserHost.HasWebView2` or `#if WINDOWS` (WinRT).

Non-Windows output goes to `bin/<Platform>/<Config>/net11.0/<rid>/`.

`Packaging/` (`dotnet run --project Packaging`) builds the release archives, Inno Setup installers and the Microsoft Store upload (`Packaging/Store/AppxManifest.xml`, package identity `21936Sefinek.AnimeNekoImages`, application ID `App`; both must stay unchanged).

The version lives in `Directory.Build.props` and needs a matching section in `CHANGELOG.md`. `.github/workflows` has the build, release (draft, verified with `--smoke-test`), winget (`Nekosia.AnimeImages`, templates in `Packaging/Winget`) and CodeQL workflows. The installer relies on the `NekosiaApiApp.Installer` mutex from `Desktop.cs`.

## Layout

```
NekosApp/
├── Desktop.cs               # Entry point
├── App.axaml(.cs)           # Startup sequence, global exception handlers, shutdown cleanup
├── Core/Program.cs          # App metadata, paths, shared HttpClient, logger
├── Data/Repositories/       # BrowserHistoryRepository, ImageIdsRepository
├── Helpers/                 # Config, logging, session, images, notification timer, single instance, autostart, environment info
├── Models/                  # API models, ImageCategory (category groups and rows), EnvironmentDetail
├── Services/                # NekosiaService, FaviconService, ToastBuilder
├── ViewModels/              # Main, history and settings view models, AsyncCommand
├── Views/                   # Windows and dialogs
│   └── Controls/            # BrowserHost, FullScreenBrowser, CertificateInspector
└── Resources/               # Colors, Icons, Styles, ControlStyles, Images, Web
```

`Colors.axaml` must be merged first in `App.axaml`.

## Styling

Controls use their native Fluent 2 templates; do not replace them without a reason. `Styles.axaml` adds button transitions and the `accent`, `danger`, `compact` and `navigation` classes. Button state colors must target `/template/ ContentPresenter#PART_ContentPresenter`. Never animate from `Transparent` (it is transparent white and flashes); use a zero-alpha version of the target color such as `HoverClear`. `MainWindow.ApplyAccent` overrides `AccentPrimary`, `AccentHover`, `AccentPressed` and `AccentForeground` in window resources with the current image color.

Text inputs that sit inside their own bar (address bar, history search) use `Border.field` around a `TextBox.bare`; add the `search` class to highlight the border on focus.

Define colors in `Colors.axaml`, not in views. Anything clickable is a `Button` or `HyperlinkButton` (never pointer events on a `Border` or `TextBlock`), and icon-only buttons set `AutomationProperties.Name`. A clickable `ListBox` row is a `Button` with `Focusable="False"`, so the list keeps keyboard navigation and opens the selection on Enter.

Fluent 2 scrollbars overlay the content. Give a content `ScrollViewer` the `page` class (16 px right gutter) and shrink the surrounding right padding to match, or use `gutter` to place the scrollbar in an outer 12 px margin.

## Typography and Icons

Do not set `FontSize` in views. Body text and controls inherit 14 px from the window; text blocks use the `caption` (13), `section` (16), `title` (22) or `display` (32) class from `Styles.axaml`. Do not use emoji in the app UI; the link cards in `home.html` are the exception and use system emoji. Icons are hand-written 24x24 line geometries in `Icons.axaml`, shown with `<PathIcon Classes="icon" />` (`small`, `large`, `avatar`, `hero` change the size, `filled` fills the shape).

## Startup and Shutdown

`Desktop.Main` allows a single instance (`SingleInstance`); a second launch activates the running window and exits. Exceptions in unobserved tasks are only logged.

`App.StartAsync` shows the splash screen, initializes the session ID, both databases and the configuration, creates `MainWindow` with zero opacity, waits for the browser, then loads the first image (`AutoLoadImage`), shows the welcome or update dialogs and starts the notification timer. With `--smoke-test` it only loads a local page and exits.

`MainWindow.OnClosing` cancels pending requests and clears browser data according to `ClearDataOnExit`/`ClearCacheOnExit`. On OS shutdown it does not cancel closing; it sets `PendingBrowserDataClear` and cleans up on the next start. `App.Shutdown` clears local history and caches according to the same settings and closes the repositories.

## Browsers

- `ImageBrowser` shows images and generated previews. `ExternalBrowser` (`FullScreenBrowser`) overlays it for websites and local pages.
- `NekosiaService.OpensInImageBrowser` decides the routing: gradient previews, image URLs, `api.nekosia.cat` and `127.0.0.1` stay in the image browser.
- `BrowserHost` wraps `NativeWebView`; views use only its members and events. It recovers from process failures by recreating the control, after which `BrowserReady` fires again.
- `BrowserHost.WebView2` (from `CreateFromComICoreWebView2`) is for Windows-only features: settings, load progress, certificates, cache and history clearing, muting. Elsewhere hidden pages are paused, and cleanup on exit uses a non-persistent data store.
- Key presses inside a page reach the app through an injected script and `invokeCSharpAction`; any page can send these messages, so they must stay harmless.
- Escape closes the overlay browser, except that the collection page first closes its own preview (`window.dismissPreview`).
- User agent suffixes: `NekosiaBrowserMain/{version}` and `NekosiaBrowserFull/{version}`.
- On WebView2, DevTools shortcuts, host objects, password autosave, autofill and the status bar are disabled.

## Data

- All data lives in `%APPDATA%/Nekosia API` (`SpecialFolder.ApplicationData` on other systems); the session ID is in `HKCU\SOFTWARE\NekosiaAPI` on Windows and in the `session-id` file elsewhere.
- Repositories use one persistent connection each, guarded by a static `Lock`. Call them off the UI thread when practical. Keep the existing schema compatible.
- `browser_history.db`: `urls`, `visits`, `favicons`, `icon_mapping`, with foreign keys enabled. Favicons are keyed by `{scheme}://{authority}/favicon.ico`.
- `ids.db`: `ImageIds`, the image collection (also resolves history entries whose preview file is gone).
- `config.ini` is `key=value`, written atomically, cached with a 5-second filesystem re-check.
- Keys: `SessionType` (0 none, 1 ID, 2 IP), `CompressedImages`, `GradientBackground`, `AutoLoadImage`, `StartWithWindows`, `DefaultCategory`, `ClearDataOnExit`, `ClearCacheOnExit`, `EnableDevTools`, `RelaxNotifications`, `NotificationMinMinutes`, `NotificationMaxMinutes`, `NotificationCategory` (`_startup` follows `DefaultCategory`), `FirstRunCompleted`, `LastVersion`, `PendingBrowserDataClear`.

## Local Web Pages

Image previews (`gradients/`, newest 200 kept) and the collection page are generated by `NekosiaService`. Both have a CSP with the SHA-256 hash of their inline script, computed over LF line endings. Escape all API data and do not add remote scripts or fonts.

The collection page receives its images as JSON in a non-executed `<script id="data">` element and builds the DOM itself. Keep requests bounded: 36 cards per page, at most 4 parallel downloads, started only after scrolling stops. Thumbnails use the CDN `{name}-compressed.jpg` file (JPEG whatever the original format). A missing file returns a 404 with an image body, so `img.onerror` does not fire for it.

## Conventions

- Root namespace is `AnimeImages`; assembly name is `Nekosia API` (used in `avares://` URIs).
- `DevToolsWindow` and the `DEVNEKOSIA` key sequence exist only in Debug builds.
- WebView2 objects belong to the UI thread; pass plain values to background work.
- Logs: `%APPDATA%/Nekosia API/logs/{version}.log`, archived above 5 MB (3 archives kept). Release logs `Info` and above.
- Only startup and fatal errors close the app; UI thread exceptions show a recoverable error dialog.
