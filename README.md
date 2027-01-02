# Lilt

*Your desktop, loosely organized and beautifully still.*

[Download the Windows preview](https://github.com/pedadarohan-dot/Lilt/releases/tag/v0.1.1-preview) · [MIT license](LICENSE)

Lilt turns the apps, shortcuts and files you already have into compact, draggable desktop folders. Click the folder's glass to expand. Single-click an icon to select it, double-click to open, and right-click to show the actual classic Windows Shell context menu for that item. Drag icons to reorder them inside the folder. Your originals stay where they are unless you explicitly invoke a Windows Shell command that changes them.

**Release status:** v0.1 preview candidate for Windows 11 x64. Tested on one actual Windows laptop plus disposable fixtures; not a guarantee for every Windows configuration. No account, administrator privileges, telemetry, Explorer injection or taskbar replacement is required.

![Lilt settings using a synthetic example folder](docs/images/manager-folders.png)

*Settings preview using a synthetic example; desktop acrylic depends on Windows transparency settings.*

## Get started

1. Download the Windows x64 ZIP from the [v0.1.1-preview release](https://github.com/pedadarohan-dot/Lilt/releases/tag/v0.1.1-preview). Verify its SHA-256 against the published checksum if desired.
2. Extract the entire ZIP to a folder. Keep the executable, native helper and DLLs together.
3. Open Lilt.exe. Create a folder, choose installed apps, browse files/folders and save.
4. Drag the folder name to place it; opening, editing or collapsing keeps that anchor. Click its empty glass to expand, double-click icons to launch. Drag an icon onto another grid cell to reorder without shifting the folder. Right-click an icon for its Windows Shell menu (including Properties when provided by Windows); Remove from Lilt folder removes only the reference. Right-click the glass to edit the folder. Reopen settings from the notification area. Show desktop folders closes settings to save memory.

This preview is unsigned. SmartScreen may warn; Smart App Control or organization policy may prevent launch. Do not disable Windows security to run it. No automatic startup is enabled. To completely exit, use General > Exit Lilt or its tray menu.

## Make each folder yours

- Customize the compact rows and columns, icon size, circle/original icon artwork, Graphite/Pearl/Ocean glass and tint strength.
- Tune springy or calm motion, relaxed/normal/snappy/off speed, hover magnification, gentle/normal/fast scroll and outside-click collapse.
- Find settings with the sidebar search. Settings are a draft until saved; Cancel leaves the old folder untouched. Appearance and motion can be reset independently.
- Windows reduced-motion settings take priority. The native helper animates using the original Smooth compositor motion crates; management controls are software-rendered with Windows 11 acrylic window material and a rounded glass rim to avoid a duplicate GPU device. Earlier installations retain their original GlassNest layout storage.

## Under the hood

The .NET 10 WPF manager owns the local layout and launcher; a Rust native compositor renders glass and artwork and sends opaque launch keys. The glass samples a cached, locally blurred primary wallpaper rather than capturing windows. This is not Apple's proprietary renderer. No private wallpaper, app icons, layout or cache is in the release.

The native renderer is the default. Unsupported geometry, folders above 256 items or native failures fall back to a WPF panel; its appearance differs. Native dragging between different Lilt folders or from Explorer, full native keyboard accessibility, Win+D and virtual desktop behavior, multi-monitor/HiDPI work, and non-Fill wallpaper behavior are not fully supported or verified yet. See WINDOWS-ACCEPTANCE.md.

## Build on Windows

Install .NET 10 SDK and Rust 1.90+ with the MSVC Windows C++ build tools. Then, from the source root:

    dotnet run --project tests/GlassNest.Tests -c Release
    cargo build --manifest-path native-compositor/Cargo.toml --release --locked
    native-compositor/target/release/glassnest-compositor.exe --self-test
    native-compositor/target/release/glassnest-compositor.exe --panel-self-test
    dotnet publish src/GlassNest -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o out
    Copy-Item native-compositor/target/release/glassnest-compositor.exe out/

The app-owned --settings-self-test, --memory-self-test, and --render-self-test modes each take a fresh directory and exercise only synthetic data. For interactive Windows testing use --native-test or --native-test-large with a fresh directory. None loads the actual user layout.

See THIRD-PARTY-NOTICES.md for the original Smooth crates and redistributable licenses. Lilt-specific code is MIT licensed. See [LICENSE](LICENSE).

## Contributing

Issues and pull requests are welcome. Please include Windows version, DPI/display arrangement and a reproducible procedure for issues. Do not attach your private layout, application icons or personal file paths. Run the core, native and settings checks before submitting a change.

The Windows CI build recipe is included as [an example](docs/windows-preview-ci.example.yml). Automated GitHub Actions validation is not enabled in this initial preview; the downloadable binaries were built and tested on Windows.
