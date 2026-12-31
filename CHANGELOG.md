# Changelog

## Unreleased

Faster proxy. Setup and restore are unchanged.

- Moved all download traffic off the window's UI thread and stopped reading request headers one byte at a time.
- Kept plain HTTP connections open between requests, instead of a new lookup and connection for every file or piece.
- Sent new connections to the adapter with the fewest in progress, so a slow adapter no longer holds back a fast one.
- Tried another selected adapter after 1.5 seconds instead of waiting 6 seconds per server address, and skipped an adapter for up to 30 seconds after two failures in a row for the same server.
- Shared DNS lookups between parallel connections for 30 seconds.
- Raised the limit on simultaneous local connections from 128 to 512.
- Fixed error responses that never reached the download app, and a single aborted connection stopping the proxy.
- Added proxy checks to `Build.ps1 -Check`.

## 1.1.0

First public prototype release.

- Added **Setup now** to detect and configure installed IDM and Steam.
- Added **Restore settings** with backups kept on each receiving PC.
- Kept the first backup across repeated setup and protected later manual edits during restore.
- Added running-app checks and a separate administrator request for protected Steam settings.
- Included the existing Ethernet/Wi-Fi connection distribution, adapter selection, and live traffic display.
- Added portable Windows binaries, source, build instructions, and the isolated setup checks.

Steam support remains experimental. No controlled speed benchmark has been performed.
