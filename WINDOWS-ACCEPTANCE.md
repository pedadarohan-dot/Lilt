# Windows v0.1 preview acceptance

Tests ran on one actual Windows laptop and isolated app-owned fixtures, never against the user's real files. Native source and client binaries are pinned by SHA-256.

## Verified
- 43 core checks: folder/model validation, duplicate prevention, spring motion, click geometry, persistence, privacy cache, new motion preferences and defaults.
- Native compositor self-tests: actual Direct2D render setup, rounded bounds, spring retargeting, 100/125/150/200% geometry, compact/expanded and 20-item scroll; preferences including motion style/speed/off, hover and scroll.
- Interactive native fixtures: Calculator launch, compact/expanded/collapse, icon hover, large-folder scroll, drag by title and persisted position after reopening.
- Interactive settings: navigation, settings search, actual installed-app search/add, real Windows file/folder dialogs with synthetic file/folder, save and native reload of grid/size/theme/shape/opacity and five motion preferences; hide and exit. No real shortcut moved/deleted.
- App-owned settings diagnostic: all four manager and four editor sections, search, add/reorder, all appearance/motion controls, reset, draft isolation and model round-trip.
- App-owned memory diagnostic: show folders closes manager without restarting ready panels; hide/show recreates them, both generations of owned temporary cache cleanup. WPF offscreen rounded background checks at 100%/125%.
- Real installation: existing two user groups kept their layout, native renderer and renamed Downloads launcher. Private allocated memory around 170 MB for the three-process setup, manager graphics allocation around 2.3 MB on test laptop. Varies by system and use; do not promise a universal memory number.

- Lilt update: exact installed executable and helper hashes verified; both existing real groups retained identical saved-layout bytes, two native helpers placed immediately above the Explorer desktop host, below ordinary windows. DWM accepted transient Acrylic and rounded corner attributes for manager and editor. Isolated native tests verified no activation, same coordinates on recreation and width changes, desktop-band recovery after synthetic interruption, and expansion/collapse anchor with scroll. WPF fallback offscreen 100/125% anchor checks passed. No physical second monitor or Win+D test.
- Lilt is unsigned. SmartScreen may warn and Smart App Control or managed policy may block it. Do not turn off security protections. No build provenance attestation is claimed for this laptop-tested ZIP.

## Preview limitations and release follow-up
- Native cross-folder drag/drop and full keyboard/UIA screen reader support are incomplete; fallback is distinct. Actual Win+D behavior, multiple physical displays and per-monitor DPI changes need additional test hosts.
- Cached wallpaper is primary-monitor Fill style; other wallpaper modes/change handling and live backdrop parity are not yet validated.
- Frame pacing, contrast themes, long-running stress, fresh installs on different hardware and unsigned-download experience require broader validation.
- Source and binary package contain the third-party notices and no personal layout, icon cache or user file paths. Preview is not production certification.

## Jan 2 v0.1.1-preview interaction validation
- Core 43 checks passed. Native compositor self-tests passed, including persistent selection, whole-cell reorder, preserved folder bounds, scroll, DPI hit geometry and animation continuity. Reorder is saved using the existing opaque item identity and preserves the native panel instance.
- On the test laptop, actual Windows Shell menu inspection returned Open, Open file location, Run as administrator, Copy and Properties for a disposable .lnk. A disposable text file and Calculator AppsFolder also supplied native menu commands. Packaged apps expose only their Windows-provided verbs (Calculator did not offer Properties). Classic Shell menu, not the Windows 11 Explorer-only compact menu.
- Published candidate's settings and memory diagnostics passed. Interactive click/drag/menu invocation could not be independently observed because the desktop-control connection timed out; this remains a preview, not verified click-level parity. No original file or app was changed by the tests.

## Jan 2 v0.1.2-preview context-menu fix
- A real desktop right-click in v0.1.1 opened the classic Shell context menu but clicking away did not dismiss it. Root cause: the temporary menu owner was shown without activation, then TrackPopupMenuEx ran even if foreground activation failed. Microsoft documents that non-foreground popup owners do not dismiss correctly on outside click.
- Native right-click grants foreground permission only to its own manager process. The menu owner is shown/activated before binding Shell extensions; verify foreground again immediately before tracking, cancel on deactivation and post WM_NULL on return. If foreground cannot be acquired or the user moves focus, do not show a hanging popup. No global input hook or broad foreground access.
- Built both binaries, 43 core and native compositor tests passed. In an actual disposable native fixture, opened a real file context menu and clicked outside twice (folder background and a different icon); both menus dismissed and re-opened correctly. Dragged Sample 1 to Sample 2's cell and verified persisted reordered entries with unchanged anchor (120, 40). Installed exact candidate; both real groups report Native compositor and saved layout bytes unchanged, Downloads shortcut updated. Live gesture verification on the no-activation desktop band remains distinct from the regular-window fixture.
