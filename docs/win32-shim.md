# Native Win32 P/Invoke Shim (`libwin32headless.so`)

Unmodified WPF design systems assume they are running on Windows. Even simple controls and window chrome routinely P/Invoke directly into `user32.dll`, `dwmapi.dll`, `uxtheme.dll`, `ntdll.dll`, `gdi32.dll`, `shcore.dll`, `kernel32.dll`, and WinRT activation DLLs. On vanilla Linux, the very first call throws `DllNotFoundException` or `EntryPointNotFoundException` and crashes the render.

`XamlHeadless.Wpf` solves this cleanly by pairing a **native C shared library** (`src/XamlHeadless.Wpf/Native/win32_headless_shim.c` → `libwin32headless.so`) with a **global `.NET NativeLibrary.SetDllImportResolver` hook** (`Win32HeadlessShim`).

---

## How Interception Works

```mermaid
flowchart LR
    subgraph Assemblies["Loaded WPF Design System Assemblies"]
        A1["Wpf.Ui.dll"]
        A2["ControlzEx.dll / MahApps.Metro.dll"]
        A3["HandyControl.dll / ModernWpf.dll"]
        A4["Any Custom Design System .dll"]
    end

    HOOK["Win32HeadlessShim<br/>AppDomain.AssemblyLoad +<br/>NativeLibrary.SetDllImportResolver"]

    subgraph Native["libwin32headless.so (Compiled via gcc -O2)"]
        STATE["Virtual Headless Window State<br/>HWND · HMONITOR · HDC · DPI · Theme"]
        DWM["DWM & UxTheme Emulation<br/>Mica · Acrylic · Dark Mode · #132/#135/#136"]
        VER["OS Identity Emulation<br/>ntdll!RtlGetVersion → Windows 11 10.0.22631"]
        TEL["Thread-Safe Call Telemetry<br/>dll!FunctionName Counters"]
    end

    COMP["HeadlessWpfEngine<br/>Reads Win32HeadlessState<br/>Composites Mica / Acrylic Backdrop"]

    A1 & A2 & A3 & A4 -->|"P/Invoke user32 / dwmapi / uxtheme / ntdll ..."| HOOK
    HOOK -->|"Routes 15 Win32 DLL names"| Native
    DWM -->|"win32_shim_get_state()"| COMP
```

### Resolver Safety Rules

`Win32HeadlessShim.Install()` hooks every currently loaded assembly and subscribes to `AppDomain.CurrentDomain.AssemblyLoad` so transitively loaded libraries are intercepted automatically before their first P/Invoke fires.

To guarantee zero interference with the .NET runtime or SkiaSharp, the resolver explicitly skips:
- `System.*` and `Microsoft.NETCore.*`
- `SkiaSharp.*`
- `Presentation*`, `WindowsBase`, and `WpfNt.Platform`
- `XamlHeadless.Wpf` itself (which binds directly to `libwin32headless.so` for management calls)

And if an assembly already registered its own `DllImportResolver`, `TryHookAssembly` catches `InvalidOperationException` and leaves it intact.

---

## Intercepted Win32 Libraries

`Win32HeadlessShim` intercepts **15 Win32 / WinRT library names** (case-insensitive, with or without `.dll`):

| Category | Intercepted DLL Names |
| :--- | :--- |
| **Windowing & Chrome** | `user32`, `dwmapi`, `uxtheme`, `comctl32` |
| **Graphics & DPI** | `gdi32`, `shcore`, `msimg32` |
| **OS & Process** | `ntdll`, `kernel32`, `shell32`, `oleaut32` |
| **WinRT / COM** | `api-ms-win-core-winrt-l1-1-0`, `api-ms-win-core-winrt-string-l1-1-0`, `api-ms-win-core-com-l1-1-0`, `api-ms-win-core-com-l1-1-1` |

---

## Exported Surface (150+ Shimmed Win32 APIs)

An audit across the 5 tested WPF libraries (`WPF-UI`, `MaterialDesignInXAML`, `MahApps.Metro` + `ControlzEx`, `HandyControl`, `ModernWpfUI`) cataloged **264 P/Invoke declarations**. `win32_headless_shim.c` implements **150+ exported C functions** covering the entire practical surface:

| Subsystem | Key Implemented APIs | Headless Behavior |
| :--- | :--- | :--- |
| **OS Identity (`ntdll`)** | `RtlGetVersion` | Reports **Windows 11 23H2 (`10.0.22631`)** so libraries unlock modern Mica, rounded corners, and WinUI 3 styling paths. |
| **Desktop Window Manager (`dwmapi`)** | `DwmIsCompositionEnabled`, `DwmExtendFrameIntoClientArea`, `DwmSetWindowAttribute`, `DwmGetWindowAttribute`, `DwmGetColorizationColor`, `DwmDefWindowProc` | Tracks `DWMWA_USE_IMMERSIVE_DARK_MODE`, `DWMWA_WINDOW_CORNER_PREFERENCE`, `DWMWA_SYSTEMBACKDROP_TYPE` (`Mica`, `Acrylic`, `MicaAlt`), caption/border colors, and frame margins inside `Win32HeadlessState`. |
| **Theme Engine (`uxtheme`)** | `SetWindowTheme`, `SetWindowThemeAttribute`, `IsThemeActive`, `IsAppThemed`, `OpenThemeData`, `CloseThemeData`, plus undocumented dark-mode ordinals **`#132` (`ShouldAppsUseDarkMode`)**, **`#135` (`SetPreferredAppMode`)**, **`#136` (`FlushMenuThemes`)** | Returns active theme state consistent with `TargetTheme.Light` / `TargetTheme.Dark` and records preferred app mode transitions. |
| **Display & DPI (`shcore`, `gdi32`, `user32`)** | `GetDpiForMonitor`, `GetDpiForWindow`, `GetDpiForSystem`, `GetDeviceCaps`, `GetMonitorInfo[A/W]`, `MonitorFromWindow/Point/Rect`, `EnumDisplayMonitors`, `GetSystemMetrics`, `SystemParametersInfoW` | Synthesizes a virtual primary monitor matching the configured `HeadlessRenderOptions` width, height, and DPI (`96 * DpiScale`). |
| **Window Management (`user32`)** | `GetWindowRect`, `GetClientRect`, `GetWindowLong[Ptr][W]`, `SetWindowLong[Ptr][W]`, `SetWindowPos`, `SetWindowCompositionAttribute`, `GetWindowPlacement`, `SetWindowPlacement`, `ClientToScreen`, `ScreenToClient`, `AdjustWindowRect`, `CreateWindowExW`, `SendMessageW`, `PostMessageW`, `DefWindowProcW`, `GetSystemMenu`, `EnableMenuItem`, `TrackPopupMenuEx`, hooks & clipboard listeners | Maintains virtual window bounds and style flags, records `SetWindowCompositionAttribute` accent/acrylic blur states, and returns deterministic non-crashing handles. |
| **GDI & Shell (`gdi32`, `msimg32`, `shell32`, `kernel32`)** | `CreateCompatibleDC`, `CreateDIBSection`, `BitBlt`, `AlphaBlend`, `GetStockObject`, `GetModuleHandleW`, `LoadLibraryW`, `GetProcAddress`, `GetCurrentPackageFullName`, `SHAppBarMessage`, `Shell_NotifyIcon`, `ExtractIconEx[A/W]` | Returns `APPMODEL_ERROR_NO_PACKAGE` for packaged-app checks (preventing MSIX-only codepaths from crashing) and cleanly handles GDI/icon/taskbar probes. |
| **WinRT / COM** | `RoGetActivationFactory`, `RoActivateInstance`, `WindowsCreateString`, `WindowsCreateStringReference`, `WindowsDeleteString`, `WindowsDuplicateString`, `WindowsGetStringRawBuffer`, `CoCreateInstance` | Returns clean COM `REGDB_E_CLASSNOTREG` / HSTRING lifecycle handling so libraries that probe optional WinRT APIs (like `UISettings`) gracefully fall back to standard WPF brushes. |

---

## Live Feedback Loop: DWM Backdrop → Headless Compositor

Rather than merely stubbing out calls to return `S_OK`, `libwin32headless.so` captures live window chrome state in a thread-safe `Win32HeadlessState` struct:

```csharp
var state = Win32HeadlessShim.GetState();
// state.DwmBackdropType: 0=Auto, 1=None, 2=Mica, 3=Acrylic, 4=MicaAlt
// state.DwmDarkMode:     0=Light, 1=Dark
// state.DwmCornerPreference: 0=Default, 1=DoNotRound, 2=Round, 3=RoundSmall
// state.FrameMarginLeft/Right/Top/Bottom
// state.TotalCalls: total intercepted Win32 P/Invokes
```

When rendering a `WPF-UI` `FluentWindow` with `WindowBackdropType="Mica"`:
1. `WPF-UI` calls `ntdll!RtlGetVersion` → receives Windows 11 (`10.0.22631`).
2. `WPF-UI` calls `uxtheme!#135` (`SetPreferredAppMode`) and `dwmapi!DwmExtendFrameIntoClientArea`.
3. `WPF-UI` calls `dwmapi!DwmSetWindowAttribute(DWMWA_SYSTEMBACKDROP_TYPE, 2 /* Mica */)`.
4. `HeadlessWpfEngine.RenderWindowWithTree` reads `Win32HeadlessShim.GetState()`, detects `DwmBackdropType == 2` on a transparent window background, and composites a realistic Mica backdrop behind the window's controls before encoding the PNG.

---

## Live Call Telemetry & Debugging

During showcase and verification runs across the 5 WPF libraries, the shim intercepts **25 live P/Invoke calls across 15 unique Win32 APIs** with zero crashes.

You can inspect exactly which Win32 APIs your own design system invokes at runtime:

```csharp
Win32HeadlessShim.ResetTelemetry();

var (artifact, tree) = engine.RenderWindowWithTree(
    "MyDesignSystem", "MainWindow", myWindow, options, outputDir);

foreach (var (api, count) in Win32HeadlessShim.GetTelemetry().OrderByDescending(kv => kv.Value))
{
    Console.WriteLine($"{api,-42} × {count}");
}
```

---

## Automatic Build Integration

You never need to compile `libwin32headless.so` manually. `src/XamlHeadless.Wpf/XamlHeadless.Wpf.csproj` automatically invokes:

```bash
gcc -shared -fPIC -O2 -Wall -Wextra -o <OutputPath>/libwin32headless.so Native/win32_headless_shim.c -lpthread
```

during `dotnet build` on Linux (compiling with **0 warnings** under `-Wall -Wextra`).

### Adding a New Win32 API

If your design system throws `EntryPointNotFoundException` for a specialized Win32 function:
1. Add the C signature in `src/XamlHeadless.Wpf/Native/win32_headless_shim.c` and call `record_call("<dll>", "<FuncName>")`.
2. If it belongs to a DLL not yet listed in `Win32HeadlessShim.InterceptedWin32Libraries`, add the DLL name to `src/XamlHeadless.Wpf/Win32HeadlessShim.cs`.
3. Run `dotnet build XamlHeadless.slnx -c Release` — MSBuild recompiles `libwin32headless.so` automatically.
