using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace XamlHeadless.Wpf;

/// <summary>
/// Snapshot of live Win32 DWM/UxTheme/User32 attributes written by unmodified WPF libraries
/// (e.g. WPF-UI FluentWindow Mica/Acrylic, MahApps.Metro, ModernWpfUI, HandyControl)
/// via intercepted P/Invokes into libwin32headless.so.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct Win32HeadlessState
{
    public int Width;
    public int Height;
    public int PixelWidth;
    public int PixelHeight;
    public int Dpi;
    public int IsDarkTheme;
    public int DwmDarkMode;
    public int DwmCornerPreference;   // 0=Default, 1=DoNotRound, 2=Round, 3=RoundSmall
    public int DwmBackdropType;       // 0=Auto, 1=None, 2=Mica, 3=Acrylic, 4=MicaAlt
    public uint DwmCaptionColor;
    public uint DwmBorderColor;
    public uint DwmAccentColor;
    public int AccentState;
    public uint AccentGradientColor;
    public int FrameMarginLeft;
    public int FrameMarginRight;
    public int FrameMarginTop;
    public int FrameMarginBottom;
    public int PreferredAppMode;
    public int TotalCalls;
}

/// <summary>
/// Global .NET DllImportResolver + native bridge that intercepts Win32 P/Invokes from any loaded
/// WPF design-system assembly and routes them into libwin32headless.so on Linux.
/// </summary>
public static class Win32HeadlessShim
{
    private const string ShimLibName = "libwin32headless.so";
    private static readonly object InstallLock = new();
    private static bool _installed;
    private static nint _shimHandle;
    private static readonly ConcurrentDictionary<Assembly, byte> HookedAssemblies = new();

    private static readonly HashSet<string> InterceptedWin32Libraries = new(StringComparer.OrdinalIgnoreCase)
    {
        "user32", "user32.dll",
        "dwmapi", "dwmapi.dll",
        "uxtheme", "uxtheme.dll",
        "gdi32", "gdi32.dll",
        "shcore", "shcore.dll",
        "ntdll", "ntdll.dll",
        "kernel32", "kernel32.dll",
        "shell32", "shell32.dll",
        "comctl32", "comctl32.dll",
        "msimg32", "msimg32.dll",
        "oleaut32", "oleaut32.dll",
        "api-ms-win-core-winrt-l1-1-0", "api-ms-win-core-winrt-l1-1-0.dll",
        "api-ms-win-core-winrt-string-l1-1-0", "api-ms-win-core-winrt-string-l1-1-0.dll",
        "api-ms-win-core-com-l1-1-0", "api-ms-win-core-com-l1-1-0.dll",
        "api-ms-win-core-com-l1-1-1", "api-ms-win-core-com-l1-1-1.dll"
    };

    public static bool IsInstalled => _installed;

    public static void Install()
    {
        if (!OperatingSystem.IsLinux())
            return;

        lock (InstallLock)
        {
            if (_installed)
            {
                HookAllLoadedAssemblies();
                return;
            }

            string? libPath = FindShimLibrary();
            if (libPath is null)
                return;

            _shimHandle = NativeLibrary.Load(libPath);

            // Register resolver on our own assembly so our management P/Invokes below resolve directly
            NativeLibrary.SetDllImportResolver(typeof(Win32HeadlessShim).Assembly, (name, _, _) =>
                name == ShimLibName || InterceptedWin32Libraries.Contains(name) ? _shimHandle : nint.Zero);

            HookAllLoadedAssemblies();
            AppDomain.CurrentDomain.AssemblyLoad += (_, e) => TryHookAssembly(e.LoadedAssembly);
            _installed = true;
        }
    }

    public static void Configure(int width, int height, double dpiScale, bool isDark, uint accentArgb = 0xFF0078D4)
    {
        Install();
        if (!_installed) return;
        int dpi = Math.Max(72, (int)Math.Round(96.0 * dpiScale));
        win32_shim_configure(width, height, dpi, isDark ? 1 : 0, accentArgb);
    }

    public static Win32HeadlessState GetState()
    {
        if (!_installed) return default;
        win32_shim_get_state(out var state);
        return state;
    }

    public static void ResetTelemetry()
    {
        if (!_installed) return;
        win32_shim_reset_telemetry();
    }

    public static Dictionary<string, int> GetTelemetry()
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        if (!_installed) return map;
        int n = win32_shim_get_telemetry_count();
        var buf = new byte[128];
        for (int i = 0; i < n; i++)
        {
            int count = win32_shim_get_telemetry_entry(i, buf, buf.Length);
            int len = Array.IndexOf(buf, (byte)0);
            if (len < 0) len = buf.Length;
            string key = System.Text.Encoding.UTF8.GetString(buf, 0, len);
            if (!string.IsNullOrEmpty(key))
                map[key] = count;
        }
        return map;
    }

    private static void HookAllLoadedAssemblies()
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            TryHookAssembly(asm);
    }

    private static void TryHookAssembly(Assembly asm)
    {
        if (asm.IsDynamic || _shimHandle == nint.Zero)
            return;

        string? name = asm.GetName().Name;
        if (string.IsNullOrEmpty(name))
            return;

        // Skip BCL/core runtime and SkiaSharp assemblies so we never disturb their native resolvers
        if (name.StartsWith("System.", StringComparison.Ordinal) ||
            name.StartsWith("Microsoft.NETCore", StringComparison.Ordinal) ||
            name.StartsWith("SkiaSharp", StringComparison.Ordinal) ||
            name.StartsWith("Presentation", StringComparison.Ordinal) ||
            name == "WindowsBase" ||
            name == "WpfNt.Platform" ||
            name == "XamlHeadless.Wpf")
            return;

        if (!HookedAssemblies.TryAdd(asm, 0))
            return;

        try
        {
            NativeLibrary.SetDllImportResolver(asm, (libraryName, _, _) =>
            {
                string trimmed = Path.GetFileName(libraryName);
                if (InterceptedWin32Libraries.Contains(trimmed))
                    return _shimHandle;
                return nint.Zero;
            });
        }
        catch (InvalidOperationException)
        {
            // Assembly already registered its own DllImportResolver; leave it intact.
        }
    }

    private static string? FindShimLibrary()
    {
        string asmDir = Path.GetDirectoryName(typeof(Win32HeadlessShim).Assembly.Location) ?? string.Empty;
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, ShimLibName),
            Path.Combine(AppContext.BaseDirectory, "runtimes", "linux-x64", "native", ShimLibName),
            Path.Combine(asmDir, ShimLibName),
            Path.Combine(asmDir, "runtimes", "linux-x64", "native", ShimLibName),
            Path.Combine(AppContext.BaseDirectory, "Native", ShimLibName)
        ];
        foreach (var c in candidates)
        {
            if (File.Exists(c)) return c;
        }
        return null;
    }

    [DllImport(ShimLibName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void win32_shim_configure(int width, int height, int dpi, int is_dark, uint accent_argb);

    [DllImport(ShimLibName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void win32_shim_get_state(out Win32HeadlessState out_state);

    [DllImport(ShimLibName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void win32_shim_reset_telemetry();

    [DllImport(ShimLibName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int win32_shim_get_telemetry_count();

    [DllImport(ShimLibName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int win32_shim_get_telemetry_entry(int index, byte[] out_key, int key_cap);
}
