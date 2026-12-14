# Nekosia API App

Browse anime images from the [Nekosia API](https://nekosia.cat) on Windows, Linux, and macOS. Pick a category to discover new illustrations, then revisit them in your collection. The app also keeps a browsing history and can remind you to take a short break.

## Error reporting

Set `NEKOSIA_ANIME_IMAGES_BUGSNAG_API_KEY` to the Bugsnag project API key at launch or build time. The release workflow reads the GitHub Actions secret `BUGSNAG_API_KEY`. The build embeds this key in the app, so use only a project notification key. A runtime value takes precedence. Without a key, errors stay local. Smoke tests always skip reporting.

Reports include the operation, exception types and codes, stack frames, app version, operating system, architecture, .NET version, and local and UTC timestamps with the time zone. Raw exception messages and full source paths stay local.
