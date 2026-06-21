# Fork Notes

- Identifies the fork as `0.6.1-JZL` in user-facing UI while keeping upstream `0.6.1` for internal metadata compatibility.
- Added hacked ROM compatibility profiles and map fixes for Radical Red, HeartnSoul, and similar expanded ROM hacks.
- Added left-side navigator support, dual-tab viewing, and UI polish for working across more than one editor view.
- Added configurable ROM folder support so the startup navigator can list all `.gba` files from a chosen folder, falling back to the portable `roms` folder beside the app.
- Keeps app settings, ROM metadata, crash logs, and debug logs inside the running HMA folder by default.
- Added internal metadata lookup by ROM hash/name so ROMs can be renamed or moved without needing loose `.toml` files next to them.
- Added whole-bank map viewing on the existing HMA map canvas for faster world/layout inspection.
- Added bulk ROM asset/data export support for graphics, maps, CSV data, TOML metadata, and toolchain companion files.
- Added map bundle import/clone helpers for blockmaps, map sizes, name indexes, and connections.
- Added map tileset bundle export/compare/exact-size import helpers for tilesets, palettes, blocks, and block attributes.
- Added safer Pokemon graphics import behavior, including palette-safe import and normal/shiny palette order sync.
- Polished map palette import/export summaries, palette tooltips, and 16-color `.pal` handling.
- Made Gaia, Inclement Emerald, and Shiny Gold Sigma map compatibility detect by ROM structure instead of depending on exact ROM filenames.
- Fixed a scroll animation crash when hidden or resizing tabs reported zero-sized render areas.
- Fixed Show Uses search-result hangs by skipping full ROM initialization for child preview viewports and batching result-tab refreshes.
- Made table Show Uses lookups lazy so stepping through Pokemon no longer scans dependent tables, scripts, trainer teams, and map events on every row change.
