# Changelog

## v0.1.2-preview - 2027-01-02

- Fix classic Shell context menu remaining on screen after clicking outside. Native right-click hands foreground activation to the Lilt manager; the popup is shown only while its own window actually owns foreground, and cancels on app deactivation.

## v0.1.1-preview - 2027-01-02

- Native classic Windows Shell menu for app shortcuts, files and packaged apps, including Properties where Windows supports it.
- Persistent single-click selection with distinct double-click launch and right-click selection.
- Drag shortcuts to grid cells, with a moving icon and cancellation restoring its previous position. Order persists without restarting the native folder or moving its saved desktop anchor.

## v0.1.0-preview — 2027-01-01

- Native rounded desktop folders with local glass, actual shell icons, direct launch, smooth compact/expanded transition, hover feedback and calm scroll.
- Drag-and-save positioning, searchable settings, per-folder appearance and motion controls, reset and transactional editing.
- Pick installed apps or files/folders, reorder and remove references without altering their originals.
- Lower-memory native-mode manager, opaque launch tokens and verified owned cache cleanup.
- Windows x64 portable preview. See WINDOWS-ACCEPTANCE.md for verified behavior and remaining limitations.
