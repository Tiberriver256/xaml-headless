# Native Win32 P/Invoke shim (`libwin32headless.so`)

Unmodified WPF libraries call Windows DLLs (`user32`, `dwmapi`, `uxtheme`, `ntdll`, `gdi32`, `shcore`, `kernel32`, and WinRT activation DLLs). On Linux, the first unshimmed call throws `DllNotFoundException` or `EntryPointNotFoundException`.

`XamlHeadless.Wpf` intercepts those calls using a C shared library (`src/XamlHeadless.Wpf/Native/win32_headless_shim.c`, compiled to `libwin32headless.so`) and a global `NativeLibrary.SetDllImportResolver` hook (`Win32HeadlessShim`).

## How interception works

```mermaid
flowchart LR
    subgraph Assemblies["Loaded WPF Design System Assemblies"]
        A1["Wpf.Ui.dll"]
        A2["ControlzEx.dll / MahApps.Metro.dll"]
        A3["HandyControl.dll / ModernWpf.dll"]
        A4["Any Custom Design System .dll"]
    end

    HOOK["Win32HeadlessShim<br/>AppDomain.AssemblyLoad +<br/>NativeLibrary.SetDllImportResolver"]

    subgraph Native["libwin32headless.so (gcc -O2)"]
        STATE["Virtual Window State<br/>HWND, HMONITOR, HDC, DPI, Theme"]
        DWM["DWM and UxTheme State<br/>Mica, Acrylic, Dark Mode, #132/#135/#136"]
        VER["OS Version Emulation<br/>ntdll!RtlGetVersion -> Windows 11 10.0.22631"]
        TEL["Thread-Safe Call Telemetry<br/>dll!FunctionName Counters"]
    end

    COMP["HeadlessWpfEngine<br/>Reads Win32HeadlessState<br/>Composites Mica or Acrylic Backdrop"]

    A1 & A2 & A3 & A4 -->|"Win32 P/Invokes"| HOOK
    HOOK -->|"15 Win32 DLL names"| Native
    DWM -->|"win32_shim_get_state()"| COMP
```

`Win32HeadlessShim.Install()` registers a `DllImportResolver` on every loaded third-party assembly and subscribes to `AppDomain.CurrentDomain.AssemblyLoad` for assemblies loaded later. It skips `System.*`, `Microsoft.NETCore.*`, `SkiaSharp.*`, `Presentation*`, `WindowsBase`, `WpfNt.Platform`, and `XamlHeadless.Wpf` so core runtime and SkiaSharp resolvers stay untouched. Assemblies that already installed their own resolver are left alone.

## Intercepted DLL names

`Win32HeadlessShim` intercepts 15 library names (case-insensitive, with or without `.dll`):

| Group | DLL names |
| :--- | :--- |
| Windowing and chrome | `user32`, `dwmapi`, `uxtheme`, `comctl32` |
| Graphics and DPI | `gdi32`, `shcore`, `msimg32` |
| OS and shell | `ntdll`, `kernel32`, `shell32`, `oleaut32` |
| WinRT and COM | `api-ms-win-core-winrt-l1-1-0`, `api-ms-win-core-winrt-string-l1-1-0`, `api-ms-win-core-com-l1-1-0`, `api-ms-win-core-com-l1-1-1` |

## Exported C functions

An audit of the 5 tested WPF libraries found 264 P/Invoke declarations. `win32_headless_shim.c` exports 150+ C functions covering those call sites:

| Subsystem | Key exports | Headless behavior |
| :--- | :--- | :--- |
| `ntdll` | `RtlGetVersion` | Reports Windows 11 23H2 (`10.0.22631`) so libraries enable Mica, rounded corners, and WinUI styling paths. |
| `dwmapi` | `DwmIsCompositionEnabled`, `DwmExtendFrameIntoClientArea`, `DwmSetWindowAttribute`, `DwmGetWindowAttribute`, `DwmGetColorizationColor`, `DwmDefWindowProc` | Records dark mode, corner preference, backdrop type (`Mica`, `Acrylic`, `MicaAlt`), caption/border colors, and frame margins in `Win32HeadlessState`. |
| `uxtheme` | `SetWindowTheme`, `SetWindowThemeAttribute`, `IsThemeActive`, `IsAppThemed`, `OpenThemeData`, `CloseThemeData`, ordinals `#132`, `#135`, `#136` | Matches configured `TargetTheme.Light` or `TargetTheme.Dark` and records preferred app mode. |
| `shcore`, `gdi32`, `user32` | `GetDpiForMonitor`, `GetDpiForWindow`, `GetDpiForSystem`, `GetDeviceCaps`, `GetMonitorInfo[A/W]`, `MonitorFrom*`, `EnumDisplayMonitors`, `GetSystemMetrics`, `SystemParametersInfoW` | Reports a virtual monitor matching `HeadlessRenderOptions` dimensions and `96 * DpiScale` DPI. |
| `user32` windowing | `GetWindowRect`, `GetClientRect`, `Get/SetWindowLong[Ptr][W]`, `SetWindowPos`, `SetWindowCompositionAttribute`, `Get/SetWindowPlacement`, `ClientToScreen`, `ScreenToClient`, `CreateWindowExW`, `SendMessageW`, `PostMessageW`, `DefWindowProcW`, hooks and menus | Maintains virtual window bounds and style flags, records accent blur state, and returns valid handles. |
| `gdi32`, `msimg32`, `shell32`, `kernel32` | `CreateCompatibleDC`, `CreateDIBSection`, `BitBlt`, `AlphaBlend`, `GetModuleHandleW`, `LoadLibraryW`, `GetProcAddress`, `GetCurrentPackageFullName`, `SHAppBarMessage`, `Shell_NotifyIcon`, `ExtractIconEx[A/W]` | Returns `APPMODEL_ERROR_NO_PACKAGE` for package probes and safe handles for icon and GDI calls. |
| WinRT and COM | `RoGetActivationFactory`, `RoActivateInstance`, `WindowsCreateString*`, `WindowsDeleteString`, `WindowsDuplicateString`, `WindowsGetStringRawBuffer`, `CoCreateInstance` | Returns `REGDB_E_CLASSNOTREG` and valid HSTRING helpers so optional WinRT probes fall back to standard WPF brushes. |

## DWM backdrop feedback loop

`libwin32headless.so` stores window chrome writes in a mutex-protected `Win32HeadlessState` struct:

```csharp
var state = Win32HeadlessShim.GetState();
// DwmBackdropType: 0=Auto, 1=None, 2=Mica, 3=Acrylic, 4=MicaAlt
// DwmDarkMode: 0=Light, 1=Dark
// DwmCornerPreference: 0=Default, 1=DoNotRound, 2=Round, 3=RoundSmall
// TotalCalls: total intercepted Win32 P/Invokes
```

When `WPF-UI`'s `FluentWindow` requests `WindowBackdropType="Mica"`:

1. `WPF-UI` calls `ntdll!RtlGetVersion` and receives Windows 11 (`10.0.22631`).
2. `WPF-UI` calls `uxtheme!#135` and `dwmapi!DwmExtendFrameIntoClientArea`.
3. `WPF-UI` calls `dwmapi!DwmSetWindowAttribute(DWMWA_SYSTEMBACKDROP_TYPE, 2)`.
4. `HeadlessWpfEngine.RenderWindowWithTree` reads `Win32HeadlessShim.GetState()`, sees `DwmBackdropType == 2` on a transparent window background, and composites a Mica backdrop brush behind the controls.

## Live call telemetry

During verification across the 5 WPF libraries, the shim intercepts 25 live calls across 15 unique Win32 APIs with zero crashes. Inspect what your own library calls at runtime:

```csharp
Win32HeadlessShim.ResetTelemetry();

var (artifact, tree) = engine.RenderWindowWithTree(
    "MyDesignSystem", "MainWindow", myWindow, options, outputDir);

foreach (var (api, count) in Win32HeadlessShim.GetTelemetry().OrderByDescending(kv => kv.Value))
{
    Console.WriteLine($"{api,-42} x {count}");
}
```

## Build integration and adding new exports

`src/XamlHeadless.Wpf/XamlHeadless.Wpf.csproj` compiles the shim automatically during `dotnet build` on Linux:

```bash
gcc -shared -fPIC -O2 -Wall -Wextra -o <OutputPath>/libwin32headless.so Native/win32_headless_shim.c -lpthread
```

To add a missing Win32 export:

1. Add the C function in `src/XamlHeadless.Wpf/Native/win32_headless_shim.c` and call `record_call("<dll>", "<FuncName>")`.
2. Add the DLL name to `Win32HeadlessShim.InterceptedWin32Libraries` in `src/XamlHeadless.Wpf/Win32HeadlessShim.cs` if it is not already listed.
3. Run `dotnet build XamlHeadless.slnx -c Release` and verify 0 C warnings.
