#define _GNU_SOURCE
#include <stdint.h>
#include <stddef.h>
#include <stdlib.h>
#include <string.h>
#include <stdio.h>
#include <pthread.h>
#include <dlfcn.h>

/* ============================================================================
 * XamlHeadless Native Win32 Shim (Linux x86_64)
 *
 * Stateful headless implementation of Win32 user32, dwmapi, gdi32, uxtheme,
 * shcore, ntdll, kernel32, shell32, comctl32, msimg32, and WinRT probe APIs.
 * Intercepted via .NET NativeLibrary.SetDllImportResolver + dynamic GetProcAddress.
 * ============================================================================ */

typedef int32_t  BOOL;
typedef int32_t  HRESULT;
typedef int32_t  NTSTATUS;
typedef uint32_t DWORD;
typedef uint32_t UINT;
typedef uint16_t WORD;
typedef uint16_t WCHAR;
typedef intptr_t LPARAM;
typedef uintptr_t WPARAM;
typedef intptr_t LRESULT;
typedef void*    HANDLE;
typedef void*    HWND;
typedef void*    HMONITOR;
typedef void*    HDC;
typedef void*    HMODULE;
typedef void*    HGDIOBJ;
typedef void*    HRGN;
typedef void*    HMENU;
typedef void*    HICON;

#define S_OK                   ((HRESULT)0x00000000)
#define E_NOTIMPL              ((HRESULT)0x80004001)
#define E_INVALIDARG           ((HRESULT)0x80070057)
#define REGDB_E_CLASSNOTREG    ((HRESULT)0x80040154)
#define APPMODEL_ERROR_NO_PKG  15700

typedef struct {
    int32_t left;
    int32_t top;
    int32_t right;
    int32_t bottom;
} RECT;

typedef struct {
    int32_t x;
    int32_t y;
} POINT;

typedef struct {
    DWORD cbSize;
    RECT  rcMonitor;
    RECT  rcWork;
    DWORD dwFlags;
} MONITORINFO;

typedef struct {
    DWORD cbSize;
    RECT  rcMonitor;
    RECT  rcWork;
    DWORD dwFlags;
    WCHAR szDevice[32];
} MONITORINFOEXW;

typedef struct {
    int32_t cxLeftWidth;
    int32_t cxRightWidth;
    int32_t cyTopHeight;
    int32_t cyBottomHeight;
} MARGINS;

typedef struct {
    DWORD dwOSVersionInfoSize;
    DWORD dwMajorVersion;
    DWORD dwMinorVersion;
    DWORD dwBuildNumber;
    DWORD dwPlatformId;
    WCHAR szCSDVersion[128];
} OSVERSIONINFOW;

typedef struct {
    int32_t  AccentState;
    uint32_t AccentFlags;
    uint32_t GradientColor;
    int32_t  AnimationId;
} ACCENT_POLICY;

typedef struct {
    int32_t Attribute;
    void*   Data;
    size_t  SizeOfData;
} WINDOWCOMPOSITIONATTRIBDATA;

typedef struct {
    UINT  length;
    UINT  flags;
    UINT  showCmd;
    POINT ptMinPosition;
    POINT ptMaxPosition;
    RECT  rcNormalPosition;
} WINDOWPLACEMENT;

/* Shared state exported to C# Win32HeadlessShim */
typedef struct {
    int32_t  width;
    int32_t  height;
    int32_t  pixel_width;
    int32_t  pixel_height;
    int32_t  dpi;
    int32_t  is_dark_theme;
    int32_t  dwm_dark_mode;
    int32_t  dwm_corner_preference;   /* 0=Default, 1=DoNotRound, 2=Round, 3=RoundSmall */
    int32_t  dwm_backdrop_type;       /* 0=Auto, 1=None, 2=Mica, 3=Acrylic, 4=MicaAlt */
    uint32_t dwm_caption_color;
    uint32_t dwm_border_color;
    uint32_t dwm_accent_color;        /* ARGB */
    int32_t  accent_state;            /* WCA_ACCENT_POLICY state */
    uint32_t accent_gradient_color;
    int32_t  frame_margin_left;
    int32_t  frame_margin_right;
    int32_t  frame_margin_top;
    int32_t  frame_margin_bottom;
    int32_t  preferred_app_mode;      /* uxtheme #135 */
    int32_t  total_calls;
} Win32HeadlessState;

static Win32HeadlessState g_state = {
    .width = 1040,
    .height = 620,
    .pixel_width = 1560,
    .pixel_height = 930,
    .dpi = 144,
    .is_dark_theme = 0,
    .dwm_dark_mode = 0,
    .dwm_corner_preference = 2,
    .dwm_backdrop_type = 0,
    .dwm_caption_color = 0xFFFFFFFFu,
    .dwm_border_color = 0xFFFFFFFFu,
    .dwm_accent_color = 0xFF0078D4u,
    .accent_state = 0,
    .accent_gradient_color = 0,
    .preferred_app_mode = 1,
    .total_calls = 0
};

/* Per-window-long stateful storage */
static intptr_t g_style_long = 0x14CF0000;     /* WS_OVERLAPPEDWINDOW | WS_VISIBLE | WS_CLIPSIBLINGS */
static intptr_t g_ex_style_long = 0x00040100;  /* WS_EX_WINDOWEDGE | WS_EX_APPWINDOW */
static intptr_t g_user_data_long = 0;

/* Call telemetry table */
#define MAX_TELEMETRY 256
typedef struct {
    char    key[96];
    int32_t count;
} TelemetryEntry;

static TelemetryEntry g_telemetry[MAX_TELEMETRY];
static int32_t g_telemetry_len = 0;
static pthread_mutex_t g_lock = PTHREAD_MUTEX_INITIALIZER;

static void record_call(const char* dll, const char* fn) {
    char key[96];
    snprintf(key, sizeof(key), "%s!%s", dll, fn);
    pthread_mutex_lock(&g_lock);
    g_state.total_calls++;
    for (int i = 0; i < g_telemetry_len; i++) {
        if (strcmp(g_telemetry[i].key, key) == 0) {
            g_telemetry[i].count++;
            pthread_mutex_unlock(&g_lock);
            return;
        }
    }
    if (g_telemetry_len < MAX_TELEMETRY) {
        snprintf(g_telemetry[g_telemetry_len].key, sizeof(g_telemetry[0].key), "%s", key);
        g_telemetry[g_telemetry_len].count = 1;
        g_telemetry_len++;
    }
    pthread_mutex_unlock(&g_lock);
}

/* ---------------- C# Bridge Management API ---------------- */

void win32_shim_configure(int32_t width, int32_t height, int32_t dpi, int32_t is_dark, uint32_t accent_argb) {
    pthread_mutex_lock(&g_lock);
    g_state.width = width;
    g_state.height = height;
    g_state.dpi = dpi > 0 ? dpi : 96;
    g_state.pixel_width = (int32_t)((int64_t)width * g_state.dpi / 96);
    g_state.pixel_height = (int32_t)((int64_t)height * g_state.dpi / 96);
    g_state.is_dark_theme = is_dark ? 1 : 0;
    g_state.dwm_dark_mode = g_state.is_dark_theme;
    g_state.dwm_backdrop_type = 0;
    g_state.dwm_corner_preference = 0;
    g_state.accent_state = 0;
    g_state.accent_gradient_color = 0;
    g_state.dwm_accent_color = accent_argb ? accent_argb : 0xFF0078D4u;
    g_state.frame_margin_left = g_state.frame_margin_right = g_state.frame_margin_top = g_state.frame_margin_bottom = 0;
    pthread_mutex_unlock(&g_lock);
}

void win32_shim_get_state(Win32HeadlessState* out_state) {
    if (!out_state) return;
    pthread_mutex_lock(&g_lock);
    *out_state = g_state;
    pthread_mutex_unlock(&g_lock);
}

void win32_shim_reset_telemetry(void) {
    pthread_mutex_lock(&g_lock);
    g_telemetry_len = 0;
    g_state.total_calls = 0;
    pthread_mutex_unlock(&g_lock);
}

int32_t win32_shim_get_telemetry_count(void) {
    pthread_mutex_lock(&g_lock);
    int32_t n = g_telemetry_len;
    pthread_mutex_unlock(&g_lock);
    return n;
}

int32_t win32_shim_get_telemetry_entry(int32_t index, char* out_key, int32_t key_cap) {
    pthread_mutex_lock(&g_lock);
    if (index < 0 || index >= g_telemetry_len) {
        pthread_mutex_unlock(&g_lock);
        return 0;
    }
    if (out_key && key_cap > 0) {
        strncpy(out_key, g_telemetry[index].key, (size_t)key_cap - 1);
        out_key[key_cap - 1] = '\0';
    }
    int32_t c = g_telemetry[index].count;
    pthread_mutex_unlock(&g_lock);
    return c;
}

/* ---------------- ntdll.dll (Windows 11 23H2 identity) ---------------- */

NTSTATUS RtlGetVersion(OSVERSIONINFOW* info) {
    record_call("ntdll", "RtlGetVersion");
    if (!info) return -1;
    info->dwMajorVersion = 10;
    info->dwMinorVersion = 0;
    info->dwBuildNumber = 22631; /* Windows 11 23H2 -> enables Fluent 2, Mica, rounded corners */
    info->dwPlatformId = 2;      /* VER_PLATFORM_WIN32_NT */
    info->szCSDVersion[0] = 0;
    return 0; /* STATUS_SUCCESS */
}

/* ---------------- dwmapi.dll (Backdrop, Dark Mode, Corners, Glass) ---------------- */

HRESULT DwmIsCompositionEnabled(BOOL* pfEnabled) {
    record_call("dwmapi", "DwmIsCompositionEnabled");
    if (pfEnabled) *pfEnabled = 1;
    return S_OK;
}

HRESULT DwmExtendFrameIntoClientArea(HWND hwnd, const MARGINS* pMarInset) {
    (void)hwnd;
    record_call("dwmapi", "DwmExtendFrameIntoClientArea");
    if (pMarInset) {
        pthread_mutex_lock(&g_lock);
        g_state.frame_margin_left = pMarInset->cxLeftWidth;
        g_state.frame_margin_right = pMarInset->cxRightWidth;
        g_state.frame_margin_top = pMarInset->cyTopHeight;
        g_state.frame_margin_bottom = pMarInset->cyBottomHeight;
        pthread_mutex_unlock(&g_lock);
    }
    return S_OK;
}

HRESULT DwmSetWindowAttribute(HWND hwnd, DWORD dwAttribute, const void* pvAttribute, DWORD cbAttribute) {
    (void)hwnd;
    record_call("dwmapi", "DwmSetWindowAttribute");
    if (!pvAttribute || cbAttribute < 4) return E_INVALIDARG;
    uint32_t val = *(const uint32_t*)pvAttribute;
    pthread_mutex_lock(&g_lock);
    switch (dwAttribute) {
        case 19: /* DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 */
        case 20: /* DWMWA_USE_IMMERSIVE_DARK_MODE */
            g_state.dwm_dark_mode = val ? 1 : 0;
            break;
        case 33: /* DWMWA_WINDOW_CORNER_PREFERENCE */
            g_state.dwm_corner_preference = (int32_t)val;
            break;
        case 34: /* DWMWA_BORDER_COLOR */
            g_state.dwm_border_color = val;
            break;
        case 35: /* DWMWA_CAPTION_COLOR */
            g_state.dwm_caption_color = val;
            break;
        case 38: /* DWMWA_SYSTEMBACKDROP_TYPE (1=None, 2=Mica, 3=Acrylic, 4=Tabbed/MicaAlt) */
            g_state.dwm_backdrop_type = (int32_t)val;
            break;
        case 1029: /* DWMWA_MICA_EFFECT (Windows 11 21H2) */
            g_state.dwm_backdrop_type = val ? 2 : 1;
            break;
        default:
            break;
    }
    pthread_mutex_unlock(&g_lock);
    return S_OK;
}

HRESULT DwmGetWindowAttribute(HWND hwnd, DWORD dwAttribute, void* pvAttribute, DWORD cbAttribute) {
    (void)hwnd;
    record_call("dwmapi", "DwmGetWindowAttribute");
    if (!pvAttribute) return E_INVALIDARG;
    pthread_mutex_lock(&g_lock);
    if (dwAttribute == 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */ && cbAttribute >= sizeof(RECT)) {
        RECT* r = (RECT*)pvAttribute;
        r->left = 0; r->top = 0;
        r->right = g_state.pixel_width; r->bottom = g_state.pixel_height;
    } else if (cbAttribute >= 4) {
        uint32_t* out = (uint32_t*)pvAttribute;
        switch (dwAttribute) {
            case 19: case 20: *out = (uint32_t)g_state.dwm_dark_mode; break;
            case 33: *out = (uint32_t)g_state.dwm_corner_preference; break;
            case 34: *out = g_state.dwm_border_color; break;
            case 35: *out = g_state.dwm_caption_color; break;
            case 38: *out = (uint32_t)g_state.dwm_backdrop_type; break;
            default: *out = 0; break;
        }
    }
    pthread_mutex_unlock(&g_lock);
    return S_OK;
}

HRESULT DwmGetColorizationColor(DWORD* pcrColorization, BOOL* pfOpaqueBlend) {
    record_call("dwmapi", "DwmGetColorizationColor");
    if (pcrColorization) *pcrColorization = g_state.dwm_accent_color;
    if (pfOpaqueBlend) *pfOpaqueBlend = 0;
    return S_OK;
}

BOOL DwmDefWindowProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam, LRESULT* plResult) {
    (void)hwnd; (void)msg; (void)wParam; (void)lParam;
    record_call("dwmapi", "DwmDefWindowProc");
    if (plResult) *plResult = 0;
    return 0;
}

/* ---------------- uxtheme.dll (including ordinals #132, #135, #136) ---------------- */

HRESULT SetWindowThemeAttribute(HWND hwnd, int32_t eAttribute, const void* pvAttribute, DWORD cbAttribute) {
    (void)hwnd; (void)eAttribute; (void)pvAttribute; (void)cbAttribute;
    record_call("uxtheme", "SetWindowThemeAttribute");
    return S_OK;
}

HRESULT SetWindowTheme(HWND hwnd, const WCHAR* pszSubAppName, const WCHAR* pszSubIdList) {
    (void)hwnd; (void)pszSubAppName; (void)pszSubIdList;
    record_call("uxtheme", "SetWindowTheme");
    return S_OK;
}

BOOL IsThemeActive(void) { record_call("uxtheme", "IsThemeActive"); return 1; }
BOOL IsAppThemed(void)   { record_call("uxtheme", "IsAppThemed");   return 1; }
HANDLE OpenThemeData(HWND hwnd, const WCHAR* cls) { (void)hwnd; (void)cls; record_call("uxtheme", "OpenThemeData"); return (HANDLE)0x20001; }
HRESULT CloseThemeData(HANDLE hTheme) { (void)hTheme; record_call("uxtheme", "CloseThemeData"); return S_OK; }

int32_t win32_uxtheme_132(void) {
    record_call("uxtheme", "#132_ShouldAppsUseDarkMode");
    return g_state.is_dark_theme;
}

int32_t win32_uxtheme_135(int32_t appMode) {
    record_call("uxtheme", "#135_SetPreferredAppMode");
    int32_t prev = g_state.preferred_app_mode;
    g_state.preferred_app_mode = appMode;
    return prev;
}

void win32_uxtheme_136(void) {
    record_call("uxtheme", "#136_FlushMenuThemes");
}

/* Export literal ELF symbol names "#132", "#135", "#136" for [DllImport("uxtheme.dll", EntryPoint = "#135")]! */
__asm__(
    ".globl \"#132\"\n.type \"#132\", @function\n\"#132\": jmp win32_uxtheme_132@PLT\n"
    ".globl \"#135\"\n.type \"#135\", @function\n\"#135\": jmp win32_uxtheme_135@PLT\n"
    ".globl \"#136\"\n.type \"#136\", @function\n\"#136\": jmp win32_uxtheme_136@PLT\n"
);

/* ---------------- shcore.dll ---------------- */

HRESULT GetDpiForMonitor(HMONITOR hmonitor, int32_t dpiType, UINT* dpiX, UINT* dpiY) {
    (void)hmonitor; (void)dpiType;
    record_call("shcore", "GetDpiForMonitor");
    if (dpiX) *dpiX = (UINT)g_state.dpi;
    if (dpiY) *dpiY = (UINT)g_state.dpi;
    return S_OK;
}

HRESULT GetProcessDpiAwareness(HANDLE hprocess, int32_t* value) {
    (void)hprocess;
    record_call("shcore", "GetProcessDpiAwareness");
    if (value) *value = 2; /* PROCESS_PER_MONITOR_DPI_AWARE */
    return S_OK;
}

HRESULT SetProcessDpiAwareness(int32_t value) {
    (void)value;
    record_call("shcore", "SetProcessDpiAwareness");
    return S_OK;
}

/* ---------------- user32.dll ---------------- */

UINT GetDpiForWindow(HWND hwnd) {
    (void)hwnd;
    record_call("user32", "GetDpiForWindow");
    return (UINT)g_state.dpi;
}

UINT GetDpiForSystem(void) {
    record_call("user32", "GetDpiForSystem");
    return (UINT)g_state.dpi;
}

BOOL GetWindowRect(HWND hwnd, RECT* lpRect) {
    (void)hwnd;
    record_call("user32", "GetWindowRect");
    if (!lpRect) return 0;
    lpRect->left = 0; lpRect->top = 0;
    lpRect->right = g_state.pixel_width;
    lpRect->bottom = g_state.pixel_height;
    return 1;
}

BOOL GetClientRect(HWND hwnd, RECT* lpRect) {
    (void)hwnd;
    record_call("user32", "GetClientRect");
    if (!lpRect) return 0;
    lpRect->left = 0; lpRect->top = 0;
    lpRect->right = g_state.pixel_width;
    lpRect->bottom = g_state.pixel_height;
    return 1;
}

HMONITOR MonitorFromWindow(HWND hwnd, DWORD dwFlags) {
    (void)hwnd; (void)dwFlags;
    record_call("user32", "MonitorFromWindow");
    return (HMONITOR)0x10001;
}

HMONITOR MonitorFromPoint(POINT pt, DWORD dwFlags) {
    (void)pt; (void)dwFlags;
    record_call("user32", "MonitorFromPoint");
    return (HMONITOR)0x10001;
}

HMONITOR MonitorFromRect(const RECT* lprc, DWORD dwFlags) {
    (void)lprc; (void)dwFlags;
    record_call("user32", "MonitorFromRect");
    return (HMONITOR)0x10001;
}

static BOOL fill_monitor_info(MONITORINFO* lpmi) {
    if (!lpmi) return 0;
    lpmi->rcMonitor.left = 0; lpmi->rcMonitor.top = 0;
    lpmi->rcMonitor.right = g_state.pixel_width;
    lpmi->rcMonitor.bottom = g_state.pixel_height;
    lpmi->rcWork = lpmi->rcMonitor;
    lpmi->dwFlags = 1; /* MONITORINFOF_PRIMARY */
    if (lpmi->cbSize >= sizeof(MONITORINFOEXW)) {
        MONITORINFOEXW* ex = (MONITORINFOEXW*)lpmi;
        const char* name = "\\\\.\\DISPLAY1";
        for (int i = 0; name[i] && i < 31; i++) ex->szDevice[i] = (WCHAR)name[i];
        ex->szDevice[12] = 0;
    }
    return 1;
}

BOOL GetMonitorInfoW(HMONITOR hMonitor, MONITORINFO* lpmi) { (void)hMonitor; record_call("user32", "GetMonitorInfoW"); return fill_monitor_info(lpmi); }
BOOL GetMonitorInfoA(HMONITOR hMonitor, MONITORINFO* lpmi) { (void)hMonitor; record_call("user32", "GetMonitorInfoA"); return fill_monitor_info(lpmi); }
BOOL GetMonitorInfo(HMONITOR hMonitor, MONITORINFO* lpmi)  { (void)hMonitor; record_call("user32", "GetMonitorInfo");  return fill_monitor_info(lpmi); }

typedef BOOL (*MONITORENUMPROC)(HMONITOR, HDC, RECT*, LPARAM);
BOOL EnumDisplayMonitors(HDC hdc, const RECT* lprcClip, MONITORENUMPROC lpfnEnum, LPARAM dwData) {
    (void)hdc; (void)lprcClip;
    record_call("user32", "EnumDisplayMonitors");
    if (lpfnEnum) {
        RECT r = { 0, 0, g_state.pixel_width, g_state.pixel_height };
        lpfnEnum((HMONITOR)0x10001, NULL, &r, dwData);
    }
    return 1;
}

int32_t GetSystemMetrics(int32_t nIndex) {
    record_call("user32", "GetSystemMetrics");
    switch (nIndex) {
        case 0:  return g_state.pixel_width;   /* SM_CXSCREEN */
        case 1:  return g_state.pixel_height;  /* SM_CYSCREEN */
        case 2:  return 17;                    /* SM_CXVSCROLL */
        case 3:  return 17;                    /* SM_CYHSCROLL */
        case 4:  return 32;                    /* SM_CYCAPTION */
        case 5:  return 1;                     /* SM_CXBORDER */
        case 6:  return 1;                     /* SM_CYBORDER */
        case 7:  return 3;                     /* SM_CXFIXEDFRAME */
        case 8:  return 3;                     /* SM_CYFIXEDFRAME */
        case 15: return 20;                    /* SM_CYMENU */
        case 32: return 8;                     /* SM_CXSIZEFRAME */
        case 33: return 8;                     /* SM_CYSIZEFRAME */
        case 76: return 0;                     /* SM_XVIRTUALSCREEN */
        case 77: return 0;                     /* SM_YVIRTUALSCREEN */
        case 78: return g_state.pixel_width;   /* SM_CXVIRTUALSCREEN */
        case 79: return g_state.pixel_height;  /* SM_CYVIRTUALSCREEN */
        case 80: return 1;                     /* SM_CMONITORS */
        case 92: return 4;                     /* SM_CXPADDEDBORDER */
        default: return 0;
    }
}

BOOL SystemParametersInfoW(UINT uiAction, UINT uiParam, void* pvParam, UINT fWinIni) {
    (void)uiParam; (void)fWinIni;
    record_call("user32", "SystemParametersInfoW");
    if (uiAction == 0x0030 /* SPI_GETWORKAREA */ && pvParam) {
        RECT* r = (RECT*)pvParam;
        r->left = 0; r->top = 0; r->right = g_state.pixel_width; r->bottom = g_state.pixel_height;
        return 1;
    }
    if (uiAction == 0x1024 /* SPI_GETDROPSHADOW */ && pvParam) {
        *(BOOL*)pvParam = 1;
        return 1;
    }
    return 1;
}

BOOL SetWindowCompositionAttribute(HWND hwnd, WINDOWCOMPOSITIONATTRIBDATA* data) {
    (void)hwnd;
    record_call("user32", "SetWindowCompositionAttribute");
    if (!data || !data->Data) return 0;
    pthread_mutex_lock(&g_lock);
    if (data->Attribute == 19 /* WCA_ACCENT_POLICY */ && data->SizeOfData >= sizeof(ACCENT_POLICY)) {
        const ACCENT_POLICY* pol = (const ACCENT_POLICY*)data->Data;
        g_state.accent_state = pol->AccentState;
        g_state.accent_gradient_color = pol->GradientColor;
        if (pol->AccentState == 4 /* ACCENT_ENABLE_ACRYLICBLURBEHIND */ || pol->AccentState == 3)
            g_state.dwm_backdrop_type = 3;
        else if (pol->AccentState == 5 /* ACCENT_ENABLE_HOSTBACKDROP */)
            g_state.dwm_backdrop_type = 2;
    } else if (data->Attribute == 26 /* WCA_USEDARKMODECOLORS */ && data->SizeOfData >= 4) {
        g_state.dwm_dark_mode = (*(const int32_t*)data->Data) ? 1 : 0;
    }
    pthread_mutex_unlock(&g_lock);
    return 1;
}

static intptr_t get_wlong(int32_t nIndex) {
    switch (nIndex) {
        case -16: return g_style_long;
        case -20: return g_ex_style_long;
        case -21: return g_user_data_long;
        default:  return 0;
    }
}

static intptr_t set_wlong(int32_t nIndex, intptr_t val) {
    intptr_t prev = get_wlong(nIndex);
    switch (nIndex) {
        case -16: g_style_long = val; break;
        case -20: g_ex_style_long = val; break;
        case -21: g_user_data_long = val; break;
        default:  break;
    }
    return prev;
}

int32_t  GetWindowLongW(HWND h, int32_t idx) { (void)h; record_call("user32", "GetWindowLongW"); return (int32_t)get_wlong(idx); }
int32_t  GetWindowLong(HWND h, int32_t idx)  { (void)h; record_call("user32", "GetWindowLong");  return (int32_t)get_wlong(idx); }
intptr_t GetWindowLongPtrW(HWND h, int32_t idx) { (void)h; record_call("user32", "GetWindowLongPtrW"); return get_wlong(idx); }
intptr_t GetWindowLongPtr(HWND h, int32_t idx)  { (void)h; record_call("user32", "GetWindowLongPtr");  return get_wlong(idx); }

int32_t  SetWindowLongW(HWND h, int32_t idx, int32_t v) { (void)h; record_call("user32", "SetWindowLongW"); return (int32_t)set_wlong(idx, v); }
int32_t  SetWindowLong(HWND h, int32_t idx, int32_t v)  { (void)h; record_call("user32", "SetWindowLong");  return (int32_t)set_wlong(idx, v); }
intptr_t SetWindowLongPtrW(HWND h, int32_t idx, intptr_t v) { (void)h; record_call("user32", "SetWindowLongPtrW"); return set_wlong(idx, v); }
intptr_t SetWindowLongPtr(HWND h, int32_t idx, intptr_t v)  { (void)h; record_call("user32", "SetWindowLongPtr");  return set_wlong(idx, v); }

BOOL IsWindow(HWND h)        { record_call("user32", "IsWindow"); return h != NULL ? 1 : 0; }
BOOL IsWindowVisible(HWND h) { record_call("user32", "IsWindowVisible"); return h != NULL ? 1 : 0; }
BOOL IsIconic(HWND h)        { (void)h; record_call("user32", "IsIconic"); return 0; }
BOOL IsZoomed(HWND h)        { (void)h; record_call("user32", "IsZoomed"); return 0; }
HWND GetForegroundWindow(void) { record_call("user32", "GetForegroundWindow"); return (HWND)0x30001; }
HWND GetActiveWindow(void)     { record_call("user32", "GetActiveWindow");     return (HWND)0x30001; }
HWND GetDesktopWindow(void)    { record_call("user32", "GetDesktopWindow");    return (HWND)0x30000; }
HWND GetCapture(void)          { record_call("user32", "GetCapture");          return NULL; }
BOOL ReleaseCapture(void)      { record_call("user32", "ReleaseCapture");      return 1; }
HWND SetFocus(HWND h)          { record_call("user32", "SetFocus");            return h; }
BOOL SetForegroundWindow(HWND h) { (void)h; record_call("user32", "SetForegroundWindow"); return 1; }
BOOL SetWindowPos(HWND h, HWND ins, int x, int y, int cx, int cy, UINT f) { (void)h;(void)ins;(void)x;(void)y;(void)cx;(void)cy;(void)f; record_call("user32", "SetWindowPos"); return 1; }
BOOL MoveWindow(HWND h, int x, int y, int w, int ht, BOOL rep) { (void)h;(void)x;(void)y;(void)w;(void)ht;(void)rep; record_call("user32", "MoveWindow"); return 1; }
BOOL ShowWindow(HWND h, int cmd) { (void)h;(void)cmd; record_call("user32", "ShowWindow"); return 1; }
BOOL EnableWindow(HWND h, BOOL en) { (void)h;(void)en; record_call("user32", "EnableWindow"); return 1; }
BOOL RedrawWindow(HWND h, const RECT* r, HRGN rgn, UINT f) { (void)h;(void)r;(void)rgn;(void)f; record_call("user32", "RedrawWindow"); return 1; }
int32_t SetWindowRgn(HWND h, HRGN rgn, BOOL rep) { (void)h;(void)rgn;(void)rep; record_call("user32", "SetWindowRgn"); return 1; }
BOOL GetCursorPos(POINT* pt) { record_call("user32", "GetCursorPos"); if (pt) { pt->x = 0; pt->y = 0; } return 1; }
int16_t GetKeyState(int32_t vk) { (void)vk; record_call("user32", "GetKeyState"); return 0; }
int16_t GetAsyncKeyState(int32_t vk) { (void)vk; record_call("user32", "GetAsyncKeyState"); return 0; }
UINT MapVirtualKeyW(UINT code, UINT mapType) { (void)mapType; record_call("user32", "MapVirtualKeyW"); return code; }
int32_t GetKeyNameTextW(int32_t lParam, WCHAR* buf, int32_t cch) { (void)lParam; record_call("user32", "GetKeyNameTextW"); if (buf && cch > 0) buf[0] = 0; return 0; }
BOOL ClientToScreen(HWND h, POINT* pt) { (void)h; (void)pt; record_call("user32", "ClientToScreen"); return 1; }
BOOL ScreenToClient(HWND h, POINT* pt) { (void)h; (void)pt; record_call("user32", "ScreenToClient"); return 1; }
int32_t MapWindowPoints(HWND hFrom, HWND hTo, POINT* pts, UINT cPts) { (void)hFrom;(void)hTo;(void)pts;(void)cPts; record_call("user32", "MapWindowPoints"); return 0; }
BOOL AdjustWindowRect(RECT* r, DWORD style, BOOL menu) { (void)r;(void)style;(void)menu; record_call("user32", "AdjustWindowRect"); return 1; }
BOOL IntersectRect(RECT* dst, const RECT* a, const RECT* b) {
    record_call("user32", "IntersectRect");
    if (!dst || !a || !b) return 0;
    dst->left = a->left > b->left ? a->left : b->left;
    dst->top = a->top > b->top ? a->top : b->top;
    dst->right = a->right < b->right ? a->right : b->right;
    dst->bottom = a->bottom < b->bottom ? a->bottom : b->bottom;
    return (dst->right > dst->left && dst->bottom > dst->top) ? 1 : 0;
}
BOOL GetWindowPlacement(HWND h, WINDOWPLACEMENT* p) {
    (void)h;
    record_call("user32", "GetWindowPlacement");
    if (!p) return 0;
    p->showCmd = 1; /* SW_SHOWNORMAL */
    p->rcNormalPosition.left = 0; p->rcNormalPosition.top = 0;
    p->rcNormalPosition.right = g_state.pixel_width; p->rcNormalPosition.bottom = g_state.pixel_height;
    return 1;
}
BOOL SetWindowPlacement(HWND h, const WINDOWPLACEMENT* p) { (void)h;(void)p; record_call("user32", "SetWindowPlacement"); return 1; }
LRESULT SendMessageW(HWND h, UINT m, WPARAM w, LPARAM l) { (void)h;(void)m;(void)w;(void)l; record_call("user32", "SendMessageW"); return 0; }
LRESULT SendMessage(HWND h, UINT m, WPARAM w, LPARAM l)  { (void)h;(void)m;(void)w;(void)l; record_call("user32", "SendMessage"); return 0; }
BOOL PostMessageW(HWND h, UINT m, WPARAM w, LPARAM l)    { (void)h;(void)m;(void)w;(void)l; record_call("user32", "PostMessageW"); return 1; }
LRESULT DefWindowProcW(HWND h, UINT m, WPARAM w, LPARAM l) { (void)h;(void)m;(void)w;(void)l; record_call("user32", "DefWindowProcW"); return 0; }
LRESULT DefWindowProc(HWND h, UINT m, WPARAM w, LPARAM l)  { (void)h;(void)m;(void)w;(void)l; record_call("user32", "DefWindowProc"); return 0; }
UINT RegisterWindowMessageW(const WCHAR* s) { (void)s; record_call("user32", "RegisterWindowMessageW"); return 0xC001; }
UINT RegisterWindowMessage(const void* s)   { (void)s; record_call("user32", "RegisterWindowMessage"); return 0xC001; }
HDC GetDC(HWND h) { (void)h; record_call("user32", "GetDC"); return (HDC)0x40001; }
HDC GetWindowDC(HWND h) { (void)h; record_call("user32", "GetWindowDC"); return (HDC)0x40001; }
int32_t ReleaseDC(HWND h, HDC dc) { (void)h;(void)dc; record_call("user32", "ReleaseDC"); return 1; }
BOOL DestroyIcon(HICON h) { (void)h; record_call("user32", "DestroyIcon"); return 1; }
BOOL DestroyCursor(HICON h) { (void)h; record_call("user32", "DestroyCursor"); return 1; }
BOOL DestroyMenu(HMENU h) { (void)h; record_call("user32", "DestroyMenu"); return 1; }
BOOL DestroyWindow(HWND h) { (void)h; record_call("user32", "DestroyWindow"); return 1; }
HWND FindWindowW(const WCHAR* cls, const WCHAR* wnd) { (void)cls;(void)wnd; record_call("user32", "FindWindowW"); return NULL; }
HWND FindWindow(const void* cls, const void* wnd)    { (void)cls;(void)wnd; record_call("user32", "FindWindow"); return NULL; }
HWND FindWindowEx(HWND p, HWND after, const void* cls, const void* wnd) { (void)p;(void)after;(void)cls;(void)wnd; record_call("user32", "FindWindowEx"); return NULL; }
HWND GetWindow(HWND h, UINT cmd) { (void)h;(void)cmd; record_call("user32", "GetWindow"); return NULL; }
DWORD GetWindowThreadProcessId(HWND h, DWORD* pid) { (void)h; record_call("user32", "GetWindowThreadProcessId"); if (pid) *pid = 1000; return 1000; }
HANDLE BeginDeferWindowPos(int n) { (void)n; record_call("user32", "BeginDeferWindowPos"); return (HANDLE)0x50001; }
HANDLE DeferWindowPos(HANDLE hdwp, HWND h, HWND ins, int x, int y, int cx, int cy, UINT f) { (void)h;(void)ins;(void)x;(void)y;(void)cx;(void)cy;(void)f; record_call("user32", "DeferWindowPos"); return hdwp; }
BOOL EndDeferWindowPos(HANDLE hdwp) { (void)hdwp; record_call("user32", "EndDeferWindowPos"); return 1; }
HMENU GetSystemMenu(HWND h, BOOL revert) { (void)h;(void)revert; record_call("user32", "GetSystemMenu"); return (HMENU)0x60001; }
BOOL EnableMenuItem(HMENU m, UINT id, UINT en) { (void)m;(void)id;(void)en; record_call("user32", "EnableMenuItem"); return 0; }
BOOL InsertMenu(HMENU m, UINT pos, UINT flags, uintptr_t id, const void* item) { (void)m;(void)pos;(void)flags;(void)id;(void)item; record_call("user32", "InsertMenu"); return 1; }
BOOL TrackPopupMenuEx(HMENU m, UINT f, int x, int y, HWND h, void* tpm) { (void)m;(void)f;(void)x;(void)y;(void)h;(void)tpm; record_call("user32", "TrackPopupMenuEx"); return 0; }
BOOL TrackMouseEvent(void* lp) { (void)lp; record_call("user32", "TrackMouseEvent"); return 1; }
HANDLE SetWindowsHookEx(int id, void* fn, HMODULE mod, DWORD tid) { (void)id;(void)fn;(void)mod;(void)tid; record_call("user32", "SetWindowsHookEx"); return (HANDLE)0x70001; }
BOOL UnhookWindowsHookEx(HANDLE hhk) { (void)hhk; record_call("user32", "UnhookWindowsHookEx"); return 1; }
LRESULT CallNextHookEx(HANDLE hhk, int code, WPARAM w, LPARAM l) { (void)hhk;(void)code;(void)w;(void)l; record_call("user32", "CallNextHookEx"); return 0; }
BOOL AddClipboardFormatListener(HWND h) { (void)h; record_call("user32", "AddClipboardFormatListener"); return 1; }
BOOL RemoveClipboardFormatListener(HWND h) { (void)h; record_call("user32", "RemoveClipboardFormatListener"); return 1; }
BOOL EnumThreadWindows(DWORD tid, void* fn, LPARAM l) { (void)tid;(void)fn;(void)l; record_call("user32", "EnumThreadWindows"); return 1; }
BOOL AttachThreadInput(DWORD a, DWORD b, BOOL f) { (void)a;(void)b;(void)f; record_call("user32", "AttachThreadInput"); return 1; }
HWND ChildWindowFromPointEx(HWND p, POINT pt, UINT f) { (void)p;(void)pt;(void)f; record_call("user32", "ChildWindowFromPointEx"); return NULL; }
HICON CreateIconIndirect(void* ii) { (void)ii; record_call("user32", "CreateIconIndirect"); return (HICON)0x80001; }
int32_t FillRect(HDC dc, const RECT* r, HGDIOBJ br) { (void)dc;(void)r;(void)br; record_call("user32", "FillRect"); return 1; }
int32_t LoadStringW(HMODULE inst, UINT id, WCHAR* buf, int cap) { (void)inst;(void)id; record_call("user32", "LoadStringW"); if (buf && cap > 0) buf[0] = 0; return 0; }
BOOL UpdateLayeredWindow(HWND h, HDC dst, POINT* ptDst, void* sz, HDC src, POINT* ptSrc, DWORD cr, void* bf, DWORD fl) { (void)h;(void)dst;(void)ptDst;(void)sz;(void)src;(void)ptSrc;(void)cr;(void)bf;(void)fl; record_call("user32", "UpdateLayeredWindow"); return 1; }
HWND CreateWindowExW(DWORD ex, const void* cls, const void* wnd, DWORD st, int x, int y, int w, int h, HWND p, HMENU m, HMODULE inst, void* lp) { (void)ex;(void)cls;(void)wnd;(void)st;(void)x;(void)y;(void)w;(void)h;(void)p;(void)m;(void)inst;(void)lp; record_call("user32", "CreateWindowExW"); return (HWND)0x30002; }
HWND CreateWindowEx(DWORD ex, const void* cls, const void* wnd, DWORD st, int x, int y, int w, int h, HWND p, HMENU m, HMODULE inst, void* lp) { (void)ex;(void)cls;(void)wnd;(void)st;(void)x;(void)y;(void)w;(void)h;(void)p;(void)m;(void)inst;(void)lp; record_call("user32", "CreateWindowEx"); return (HWND)0x30002; }
WORD RegisterClassExW(const void* wc) { (void)wc; record_call("user32", "RegisterClassExW"); return 0xC010; }
WORD RegisterClass(const void* wc)    { (void)wc; record_call("user32", "RegisterClass");    return 0xC010; }
BOOL UnregisterClassW(const void* cls, HMODULE inst) { (void)cls;(void)inst; record_call("user32", "UnregisterClassW"); return 1; }
BOOL UnregisterClass(const void* cls, HMODULE inst)  { (void)cls;(void)inst; record_call("user32", "UnregisterClass");  return 1; }

/* ---------------- gdi32.dll & msimg32.dll ---------------- */

int32_t GetDeviceCaps(HDC hdc, int32_t index) {
    (void)hdc;
    record_call("gdi32", "GetDeviceCaps");
    switch (index) {
        case 8:  return g_state.pixel_width;  /* HORZRES */
        case 10: return g_state.pixel_height; /* VERTRES */
        case 12: return 32;                   /* BITSPIXEL */
        case 88: return g_state.dpi;          /* LOGPIXELSX */
        case 90: return g_state.dpi;          /* LOGPIXELSY */
        default: return 0;
    }
}

BOOL DeleteObject(HGDIOBJ ho) { (void)ho; record_call("gdi32", "DeleteObject"); return 1; }
BOOL DeleteDC(HDC hdc) { (void)hdc; record_call("gdi32", "DeleteDC"); return 1; }
HDC CreateCompatibleDC(HDC hdc) { (void)hdc; record_call("gdi32", "CreateCompatibleDC"); return (HDC)0x40002; }
HGDIOBJ CreateCompatibleBitmap(HDC hdc, int cx, int cy) { (void)hdc;(void)cx;(void)cy; record_call("gdi32", "CreateCompatibleBitmap"); return (HGDIOBJ)0x41001; }
HGDIOBJ CreateBitmap(int w, int h, UINT planes, UINT bpp, const void* bits) { (void)w;(void)h;(void)planes;(void)bpp;(void)bits; record_call("gdi32", "CreateBitmap"); return (HGDIOBJ)0x41002; }
HGDIOBJ CreateDIBSection(HDC hdc, const void* bmi, UINT usage, void** ppvBits, HANDLE hSec, DWORD off) { (void)hdc;(void)bmi;(void)usage;(void)hSec;(void)off; record_call("gdi32", "CreateDIBSection"); if (ppvBits) *ppvBits = NULL; return (HGDIOBJ)0x41003; }
HGDIOBJ SelectObject(HDC hdc, HGDIOBJ h) { (void)hdc; record_call("gdi32", "SelectObject"); return h; }
HGDIOBJ GetStockObject(int i) { (void)i; record_call("gdi32", "GetStockObject"); return (HGDIOBJ)0x41004; }
BOOL BitBlt(HDC dst, int x, int y, int cx, int cy, HDC src, int x1, int y1, DWORD rop) { (void)dst;(void)x;(void)y;(void)cx;(void)cy;(void)src;(void)x1;(void)y1;(void)rop; record_call("gdi32", "BitBlt"); return 1; }
DWORD GetPixel(HDC hdc, int x, int y) { (void)hdc;(void)x;(void)y; record_call("gdi32", "GetPixel"); return 0x00FFFFFFu; }
BOOL AlphaBlend(HDC dst, int x, int y, int w, int h, HDC src, int sx, int sy, int sw, int sh, uint32_t bf) { (void)dst;(void)x;(void)y;(void)w;(void)h;(void)src;(void)sx;(void)sy;(void)sw;(void)sh;(void)bf; record_call("msimg32", "AlphaBlend"); return 1; }

/* ---------------- kernel32.dll (incl. dynamic GetProcAddress routing!) ---------------- */

int32_t GetCurrentPackageFullName(UINT* packageFullNameLength, WCHAR* packageFullName) {
    (void)packageFullNameLength; (void)packageFullName;
    record_call("kernel32", "GetCurrentPackageFullName");
    return APPMODEL_ERROR_NO_PKG;
}

DWORD GetCurrentThreadId(void) { record_call("kernel32", "GetCurrentThreadId"); return (DWORD)(uintptr_t)pthread_self(); }
BOOL CloseHandle(HANDLE h) { (void)h; record_call("kernel32", "CloseHandle"); return 1; }
HMODULE GetModuleHandleW(const WCHAR* name) { (void)name; record_call("kernel32", "GetModuleHandleW"); return (HMODULE)0x90001; }
HMODULE GetModuleHandle(const void* name)   { (void)name; record_call("kernel32", "GetModuleHandle");  return (HMODULE)0x90001; }
HMODULE LoadLibraryW(const WCHAR* name)     { (void)name; record_call("kernel32", "LoadLibraryW");     return (HMODULE)0x90001; }
HMODULE LoadLibraryExW(const WCHAR* name, HANDLE h, DWORD f) { (void)name;(void)h;(void)f; record_call("kernel32", "LoadLibraryExW"); return (HMODULE)0x90001; }
BOOL FreeLibrary(HMODULE h) { (void)h; record_call("kernel32", "FreeLibrary"); return 1; }

DWORD GetModuleFileNameW(HMODULE hMod, WCHAR* buf, DWORD nSize) {
    (void)hMod;
    record_call("kernel32", "GetModuleFileNameW");
    const char* path = "C:\\Headless\\XamlHeadless.exe";
    DWORD len = (DWORD)strlen(path);
    if (!buf || nSize == 0) return 0;
    DWORD copy = len < nSize - 1 ? len : nSize - 1;
    for (DWORD i = 0; i < copy; i++) buf[i] = (WCHAR)path[i];
    buf[copy] = 0;
    return copy;
}
DWORD GetModuleFileNameA(HMODULE hMod, char* buf, DWORD nSize) {
    (void)hMod;
    record_call("kernel32", "GetModuleFileNameA");
    const char* path = "C:\\Headless\\XamlHeadless.exe";
    if (!buf || nSize == 0) return 0;
    snprintf(buf, nSize, "%s", path);
    return (DWORD)strlen(buf);
}
DWORD GetModuleFileName(HMODULE hMod, WCHAR* buf, DWORD nSize) {
    record_call("kernel32", "GetModuleFileName");
    return GetModuleFileNameW(hMod, buf, nSize);
}

void* GetProcAddress(HMODULE hMod, const char* lpProcName) {
    (void)hMod;
    record_call("kernel32", "GetProcAddress");
    if (!lpProcName) return NULL;
    uintptr_t ord = (uintptr_t)lpProcName;
    if (ord < 0x10000) {
        if (ord == 132) return (void*)&win32_uxtheme_132;
        if (ord == 135) return (void*)&win32_uxtheme_135;
        if (ord == 136) return (void*)&win32_uxtheme_136;
        return NULL;
    }
    return dlsym(RTLD_DEFAULT, lpProcName);
}

/* ---------------- shell32.dll, comctl32.dll, WinRT probes ---------------- */

uintptr_t SHAppBarMessage(DWORD msg, void* pData) { (void)msg;(void)pData; record_call("shell32", "SHAppBarMessage"); return 0; }
BOOL Shell_NotifyIcon(DWORD msg, void* pData) { (void)msg;(void)pData; record_call("shell32", "Shell_NotifyIcon"); return 1; }
UINT ExtractIconEx(const void* file, int idx, HICON* lg, HICON* sm, UINT n)  { (void)file;(void)idx;(void)lg;(void)sm;(void)n; record_call("shell32", "ExtractIconEx");  return 0; }
UINT ExtractIconExW(const void* file, int idx, HICON* lg, HICON* sm, UINT n) { (void)file;(void)idx;(void)lg;(void)sm;(void)n; record_call("shell32", "ExtractIconExW"); return 0; }
UINT ExtractIconExA(const void* file, int idx, HICON* lg, HICON* sm, UINT n) { (void)file;(void)idx;(void)lg;(void)sm;(void)n; record_call("shell32", "ExtractIconExA"); return 0; }
BOOL ImageList_Destroy(HANDLE himl) { (void)himl; record_call("comctl32", "ImageList_Destroy"); return 1; }

HRESULT WindowsCreateString(const WCHAR* src, UINT len, void** outStr) {
    (void)src; (void)len;
    record_call("winrt", "WindowsCreateString");
    if (outStr) *outStr = (void*)0xA0001;
    return S_OK;
}
HRESULT WindowsCreateStringReference(const WCHAR* src, UINT len, void* hdr, void** outStr) {
    (void)src; (void)len; (void)hdr;
    record_call("winrt", "WindowsCreateStringReference");
    if (outStr) *outStr = (void*)0xA0001;
    return S_OK;
}
HRESULT WindowsDeleteString(void* s) { (void)s; record_call("winrt", "WindowsDeleteString"); return S_OK; }
HRESULT WindowsDuplicateString(void* s, void** outStr) { record_call("winrt", "WindowsDuplicateString"); if (outStr) *outStr = s; return S_OK; }
const WCHAR* WindowsGetStringRawBuffer(void* s, UINT* len) { (void)s; record_call("winrt", "WindowsGetStringRawBuffer"); if (len) *len = 0; static const WCHAR empty = 0; return &empty; }
HRESULT RoActivateInstance(void* acid, void** inst) { (void)acid; record_call("winrt", "RoActivateInstance"); if (inst) *inst = NULL; return REGDB_E_CLASSNOTREG; }
HRESULT RoGetActivationFactory(void* acid, const void* iid, void** fac) { (void)acid;(void)iid; record_call("winrt", "RoGetActivationFactory"); if (fac) *fac = NULL; return REGDB_E_CLASSNOTREG; }
HRESULT CoCreateInstance(const void* clsid, void* outer, DWORD ctx, const void* iid, void** ppv) { (void)clsid;(void)outer;(void)ctx;(void)iid; record_call("com", "CoCreateInstance"); if (ppv) *ppv = NULL; return REGDB_E_CLASSNOTREG; }
