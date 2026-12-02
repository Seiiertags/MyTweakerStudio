// ==WindhawkMod==
// @id              notification-center-styler
// @name            Windows 11 Notification Center Styler
// @description     Автоматическая стилизация Центра уведомлений и Быстрых настроек Windows 11 (Liquid Glass, Translucent Shell, Frosty Glass, Matter, Midnight Rose)
// @version         1.3.2
// @author          Seiiertags
// @include         ShellHost.exe
// @include         ShellExperienceHost.exe
// ==/WindhawkMod==

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif

#include <windows.h>
#ifdef GetCurrentTime
#undef GetCurrentTime
#endif
#include <dwmapi.h>
#include <unknwn.h>
#include <objbase.h>
#include <xamlOM.h>
#include <winrt/base.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.UI.h>
#include <winrt/Windows.UI.Xaml.h>
#include <winrt/Windows.UI.Xaml.Controls.h>
#include <winrt/Windows.UI.Xaml.Media.h>
#include <winrt/Windows.UI.Xaml.Markup.h>

#include <atomic>
#include <mutex>
#include <string>
#include <thread>
#include <unordered_map>
#include <vector>

#pragma comment(lib, "dwmapi.lib")
#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "oleaut32.lib")
#pragma comment(lib, "user32.lib")
#pragma comment(lib, "advapi32.lib")
#pragma comment(lib, "windowsapp.lib")
#pragma comment(linker, "/EXPORT:DllGetClassObject")
#pragma comment(linker, "/EXPORT:DllCanUnloadNow")

#define WTS_MOD_DEFINE_ENGINE_EXPORTS
#include "wts_mod_sdk.h"

#ifndef DWMWA_WINDOW_CORNER_PREFERENCE
#define DWMWA_WINDOW_CORNER_PREFERENCE 33
#endif
#ifndef DWMWA_BORDER_COLOR
#define DWMWA_BORDER_COLOR 34
#endif
#ifndef DWMWA_SYSTEMBACKDROP_TYPE
#define DWMWA_SYSTEMBACKDROP_TYPE 38
#endif

namespace wux = winrt::Windows::UI::Xaml;
namespace wuxc = winrt::Windows::UI::Xaml::Controls;
namespace wuxm = winrt::Windows::UI::Xaml::Media;
namespace wu = winrt::Windows::UI;

namespace {

// {9B43E6A1-4D2B-4E91-9A74-132000110001}
constexpr CLSID CLSID_MyTweakerNotifTap = {
    0x9B43E6A1, 0x4D2B, 0x4E91, {0x9A, 0x74, 0x13, 0x20, 0x00, 0x11, 0x00, 0x01}
};

struct StylerConfig {
    std::wstring presetId = L"liquid-glass";
    bool enabled = true;
    int backdropType = 3; // 3 = Acrylic, 2 = Mica, 4 = Tabbed
    int cornerRadius = 16;
    double tintOpacity = 0.48;
    double fallbackOpacity = 0.88;
    BYTE tintA = 140, tintR = 16, tintG = 22, tintB = 38;
    BYTE accentA = 255, accentR = 110, accentG = 190, accentB = 255;
    BYTE borderA = 110, borderR = 255, borderG = 255, borderB = 255;
};

struct WindowSubclassCtx {
    DWORD threadId = 0;
};

struct ACCENT_POLICY {
    int AccentState;
    int AccentFlags;
    DWORD GradientColor;
    int AnimationId;
};

struct WINDOWCOMPOSITIONATTRIBDATA {
    int Attrib;
    PVOID pvData;
    SIZE_T cbData;
};

typedef BOOL(WINAPI* SetWindowCompositionAttribute_t)(HWND, WINDOWCOMPOSITIONATTRIBDATA*);
typedef HRESULT(WINAPI* InitializeXamlDiagnosticsEx_t)(
    LPCWSTR endPointName,
    DWORD pid,
    LPCWSTR wszDllXamlDiagnostics,
    LPCWSTR wszTAPDllName,
    CLSID tapClsid,
    LPCWSTR wszInitializationData);

typedef HWND(WINAPI* CreateWindowInBand_t)(
    DWORD dwExStyle, ATOM lpClassName, LPCWSTR lpWindowName, DWORD dwStyle,
    int X, int Y, int nWidth, int nHeight, HWND hWndParent, HMENU hMenu,
    HINSTANCE hInstance, LPVOID lpParam, DWORD dwBand);
typedef HWND(WINAPI* CreateWindowInBandEx_t)(
    DWORD dwExStyle, ATOM lpClassName, LPCWSTR lpWindowName, DWORD dwStyle,
    int X, int Y, int nWidth, int nHeight, HWND hWndParent, HMENU hMenu,
    HINSTANCE hInstance, LPVOID lpParam, DWORD dwBand, DWORD dwTypeFlags);

static CreateWindowInBand_t g_origCreateWindowInBand = nullptr;
static CreateWindowInBandEx_t g_origCreateWindowInBandEx = nullptr;
static SetWindowCompositionAttribute_t g_setWinComp = nullptr;

static std::mutex g_cfgMutex;
static StylerConfig g_cfg;
static std::atomic<bool> g_unloading{false};
static std::atomic<bool> g_tapHooked{false};
static std::atomic<DWORD> g_lastAppliedTick{0};
static bool g_isShellHost = false;
static bool g_isShellExperience = false;
static HMODULE g_wuxDll = nullptr;
static UINT g_restyleMsg = 0;

static void ParseHexArgb(const std::wstring& hex, BYTE defA, BYTE defR, BYTE defG, BYTE defB,
                         BYTE& a, BYTE& r, BYTE& g, BYTE& b) {
    a = defA; r = defR; g = defG; b = defB;
    std::wstring s = hex;
    if (!s.empty() && s[0] == L'#') s = s.substr(1);
    if (s.size() == 6) {
        DWORD v = wcstoul(s.c_str(), nullptr, 16);
        a = 255;
        r = (BYTE)((v >> 16) & 0xFF);
        g = (BYTE)((v >> 8) & 0xFF);
        b = (BYTE)(v & 0xFF);
    } else if (s.size() == 8) {
        DWORD v = wcstoul(s.c_str(), nullptr, 16);
        a = (BYTE)((v >> 24) & 0xFF);
        r = (BYTE)((v >> 16) & 0xFF);
        g = (BYTE)((v >> 8) & 0xFF);
        b = (BYTE)(v & 0xFF);
    }
}

static DWORD ReadRegDword(HKEY root, const wchar_t* subkey, const wchar_t* name, DWORD defVal) {
    DWORD val = defVal;
    DWORD sz = sizeof(val);
    if (RegGetValueW(root, subkey, name, RRF_RT_REG_DWORD, nullptr, &val, &sz) == ERROR_SUCCESS) {
        return val;
    }
    return defVal;
}

static std::wstring ReadRegStr(HKEY root, const wchar_t* subkey, const wchar_t* name, const wchar_t* defVal) {
    wchar_t buf[256] = {0};
    DWORD sz = sizeof(buf);
    if (RegGetValueW(root, subkey, name, RRF_RT_REG_SZ, nullptr, buf, &sz) == ERROR_SUCCESS && buf[0] != 0) {
        return buf;
    }
    return defVal;
}

static void LoadConfigFromRegistry() {
    StylerConfig c;
    const wchar_t* kSub = L"Software\\MyTweakerStudio\\NotificationStyler";
    c.enabled = ReadRegDword(HKEY_CURRENT_USER, kSub, L"Enabled", 1) != 0;
    c.presetId = ReadRegStr(HKEY_CURRENT_USER, kSub, L"PresetId", L"liquid-glass");
    DWORD opacityPct = ReadRegDword(HKEY_CURRENT_USER, kSub, L"OpacityPercent", 52);
    if (opacityPct > 100) opacityPct = 100;
    c.tintOpacity = opacityPct / 100.0;
    c.cornerRadius = (int)ReadRegDword(HKEY_CURRENT_USER, kSub, L"CornerRadius", 16);
    if (c.cornerRadius < 0 || c.cornerRadius > 32) c.cornerRadius = 16;
    c.backdropType = (int)ReadRegDword(HKEY_CURRENT_USER, kSub, L"BackdropType", 3);

    // Preset defaults
    std::wstring tintHex = L"#8C101626";
    std::wstring accentHex = L"#FF70BFFF";
    std::wstring borderHex = L"#68FFFFFF";

    if (c.presetId == L"translucent-shell") {
        tintHex = L"#7A0D111A";
        accentHex = L"#FFA58BFF";
        borderHex = L"#42FFFFFF";
        c.backdropType = 3;
    } else if (c.presetId == L"frosty-glass") {
        tintHex = L"#70162234";
        accentHex = L"#FF7CE8FF";
        borderHex = L"#80D8F3FF";
        c.backdropType = 3;
    } else if (c.presetId == L"matter-dark") {
        tintHex = L"#C8141417";
        accentHex = L"#FFE2E4EC";
        borderHex = L"#35FFFFFF";
        c.backdropType = 2;
    } else if (c.presetId == L"midnight-rose") {
        tintHex = L"#9A180D20";
        accentHex = L"#FFFF4FA3";
        borderHex = L"#72FF7BBF";
        c.backdropType = 3;
    } else if (c.presetId == L"amber-acrylic") {
        tintHex = L"#961B150B";
        accentHex = L"#FFFBBF24";
        borderHex = L"#64FBBF24";
        c.backdropType = 3;
    }

    tintHex = ReadRegStr(HKEY_CURRENT_USER, kSub, L"TintHex", tintHex.c_str());
    accentHex = ReadRegStr(HKEY_CURRENT_USER, kSub, L"AccentHex", accentHex.c_str());
    borderHex = ReadRegStr(HKEY_CURRENT_USER, kSub, L"BorderHex", borderHex.c_str());

    ParseHexArgb(tintHex, 140, 16, 22, 38, c.tintA, c.tintR, c.tintG, c.tintB);
    c.tintA = (BYTE)((opacityPct * 255) / 100);
    ParseHexArgb(accentHex, 255, 112, 191, 255, c.accentA, c.accentR, c.accentG, c.accentB);
    ParseHexArgb(borderHex, 100, 255, 255, 255, c.borderA, c.borderR, c.borderG, c.borderB);

    std::lock_guard<std::mutex> lk(g_cfgMutex);
    g_cfg = c;
}

static StylerConfig SnapshotCfg() {
    std::lock_guard<std::mutex> lk(g_cfgMutex);
    return g_cfg;
}

static bool IsTargetWindowClass(HWND hwnd) {
    wchar_t cls[128] = {0};
    if (!GetClassNameW(hwnd, cls, 128)) return false;
    if (g_isShellHost && wcscmp(cls, L"ControlCenterWindow") == 0) return true;
    if (g_isShellExperience && wcscmp(cls, L"Windows.UI.Core.CoreWindow") == 0) return true;
    return false;
}

static void StyleHostWindow(HWND hwnd) {
    if (!hwnd || !IsWindow(hwnd)) return;
    StylerConfig cfg = SnapshotCfg();
    if (!cfg.enabled) return;

    DWORD backdrop = (DWORD)cfg.backdropType; // 3=Acrylic
    DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, &backdrop, sizeof(backdrop));

    DWORD corner = (cfg.cornerRadius == 0) ? 1 : 2; // DWMWCP_DONOTROUND or DWMWCP_ROUND
    DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, &corner, sizeof(corner));

    COLORREF borderCol = RGB(cfg.accentR, cfg.accentG, cfg.accentB);
    DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, &borderCol, sizeof(borderCol));

    if (g_setWinComp) {
        // SetWindowCompositionAttribute expects ABGR
        DWORD abgr = ((DWORD)cfg.tintA << 24) | ((DWORD)cfg.tintB << 16) | ((DWORD)cfg.tintG << 8) | (DWORD)cfg.tintR;
        ACCENT_POLICY pol{};
        pol.AccentState = 4; // ACCENT_ENABLE_ACRYLICBLURBEHIND
        pol.AccentFlags = 2;
        pol.GradientColor = abgr;
        WINDOWCOMPOSITIONATTRIBDATA data{19 /* WCA_ACCENT_POLICY */, &pol, sizeof(pol)};
        g_setWinComp(hwnd, &data);
    }
}

static std::vector<HWND> FindTargetWindows() {
    struct EnumCtx {
        DWORD pid;
        std::vector<HWND> out;
    } ctx{GetCurrentProcessId(), {}};

    EnumWindows([](HWND hwnd, LPARAM lp) -> BOOL {
        auto* c = reinterpret_cast<EnumCtx*>(lp);
        DWORD pid = 0;
        GetWindowThreadProcessId(hwnd, &pid);
        if (pid == c->pid && IsTargetWindowClass(hwnd)) {
            c->out.push_back(hwnd);
        }
        return TRUE;
    }, reinterpret_cast<LPARAM>(&ctx));
    return ctx.out;
}

// Track customized XAML elements minimally & safely
static wuxm::Brush MakeConfiguredBrush(const StylerConfig& cfg) {
    wu::Color tint{cfg.tintA, cfg.tintR, cfg.tintG, cfg.tintB};
    if (cfg.backdropType == 3) {
        try {
            wuxm::AcrylicBrush acrylic;
            acrylic.BackgroundSource(wuxm::AcrylicBackgroundSource::Backdrop);
            acrylic.TintColor(wu::Color{255, cfg.tintR, cfg.tintG, cfg.tintB});
            acrylic.TintOpacity(cfg.tintOpacity);
            acrylic.TintLuminosityOpacity(std::min(0.85, cfg.tintOpacity + 0.15));
            acrylic.FallbackColor(wu::Color{225, cfg.tintR, cfg.tintG, cfg.tintB});
            return acrylic;
        } catch (...) {
        }
    }
    return wuxm::SolidColorBrush{tint};
}

static void StyleXamlElement(wux::FrameworkElement const& fe, const StylerConfig& cfg) {
    if (!fe || !cfg.enabled) return;
    try {
        std::wstring typeName = winrt::get_class_name(fe).c_str();
        std::wstring elemName = fe.Name().c_str();

        bool isRootPanel =
            elemName == L"RootGrid" ||
            elemName == L"ControlCenterRoot" ||
            elemName == L"ToastCenterRoot" ||
            elemName == L"NotificationsRoot" ||
            elemName == L"QuickActionsRoot" ||
            typeName.find(L"ControlCenter") != std::wstring::npos ||
            typeName.find(L"NotificationCenter") != std::wstring::npos ||
            typeName.find(L"QuickSettings") != std::wstring::npos ||
            typeName.find(L"ToastView") != std::wstring::npos;

        bool isContainerBorder =
            typeName == L"Windows.UI.Xaml.Controls.Border" ||
            typeName == L"Windows.UI.Xaml.Controls.Grid";

        if (!isRootPanel && !isContainerBorder) return;

        if (auto border = fe.try_as<wuxc::Border>()) {
            if (isRootPanel || border.CornerRadius().TopLeft >= 4.0) {
                border.CornerRadius(wux::CornerRadiusHelper::FromUniformRadius(cfg.cornerRadius));
            }
            if (isRootPanel || border.Background()) {
                border.Background(MakeConfiguredBrush(cfg));
                border.BorderBrush(wuxm::SolidColorBrush{wu::Color{cfg.borderA, cfg.borderR, cfg.borderG, cfg.borderB}});
                border.BorderThickness(wux::ThicknessHelper::FromUniformLength(1.0));
            }
        } else if (auto panel = fe.try_as<wuxc::Panel>()) {
            if (isRootPanel || panel.Background()) {
                panel.Background(MakeConfiguredBrush(cfg));
            }
            if (auto grid = fe.try_as<wuxc::Grid>()) {
                if (isRootPanel) {
                    grid.CornerRadius(wux::CornerRadiusHelper::FromUniformRadius(cfg.cornerRadius));
                    grid.BorderBrush(wuxm::SolidColorBrush{wu::Color{cfg.borderA, cfg.borderR, cfg.borderG, cfg.borderB}});
                    grid.BorderThickness(wux::ThicknessHelper::FromUniformLength(1.0));
                }
            }
        }
    } catch (...) {
    }
}

class NotifVisualTreeWatcher : public winrt::implements<NotifVisualTreeWatcher, IVisualTreeServiceCallback2, winrt::non_agile> {
public:
    explicit NotifVisualTreeWatcher(winrt::com_ptr<IUnknown> site) {
        m_xamlDiag = site.as<IXamlDiagnostics>();
        auto treeSvc = site.as<IVisualTreeService3>();
        if (treeSvc) {
            // Advise on worker thread to avoid deadlocking UI startup
            std::thread([self = get_strong(), treeSvc]() {
                Sleep(40);
                if (!g_unloading.load()) {
                    HRESULT hr = treeSvc->AdviseVisualTreeChange(self.get());
                    Wh_Log(L"NotificationStyler: AdviseVisualTreeChange hr=0x%08X", hr);
                }
            }).detach();
        }
    }

    ~NotifVisualTreeWatcher() override {
        g_tapHooked.store(false);
    }

    HRESULT STDMETHODCALLTYPE OnVisualTreeChange(ParentChildRelation, VisualElement element, VisualMutationType mutationType) noexcept override {
        if (g_unloading.load()) return S_OK;
        if (mutationType != Add || !m_xamlDiag) return S_OK;
        try {
            winrt::com_ptr<::IInspectable> insp;
            if (SUCCEEDED(m_xamlDiag->GetIInspectableFromHandle(element.Handle, insp.put())) && insp) {
                if (auto fe = insp.try_as<wux::FrameworkElement>()) {
                    StyleXamlElement(fe, SnapshotCfg());
                }
            }
        } catch (...) {
        }
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE OnElementStateChanged(InstanceHandle, VisualElementState, LPCWSTR) noexcept override {
        return S_OK;
    }

private:
    winrt::com_ptr<IXamlDiagnostics> m_xamlDiag;
};

class NotifTap : public winrt::implements<NotifTap, IObjectWithSite, winrt::non_agile> {
public:
    HRESULT STDMETHODCALLTYPE SetSite(IUnknown* pUnkSite) noexcept override {
        m_site.copy_from(pUnkSite);
        if (m_site && !g_unloading.load()) {
            try {
                m_watcher = winrt::make_self<NotifVisualTreeWatcher>(m_site);
                g_tapHooked.store(true);
            } catch (...) {
                Wh_Log(L"NotificationStyler: NotifVisualTreeWatcher creation failed");
            }
        } else {
            m_watcher = nullptr;
        }
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetSite(REFIID riid, void** ppvSite) noexcept override {
        if (!ppvSite) return E_POINTER;
        *ppvSite = nullptr;
        return m_site ? m_site->QueryInterface(riid, ppvSite) : E_FAIL;
    }

private:
    winrt::com_ptr<IUnknown> m_site;
    winrt::com_ptr<NotifVisualTreeWatcher> m_watcher;
};

class NotifTapFactory : public winrt::implements<NotifTapFactory, IClassFactory> {
public:
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* pUnkOuter, REFIID riid, void** ppvObject) noexcept override {
        if (!ppvObject) return E_POINTER;
        *ppvObject = nullptr;
        if (pUnkOuter) return CLASS_E_NOAGGREGATION;
        try {
            auto tap = winrt::make_self<NotifTap>();
            return tap->QueryInterface(riid, ppvObject);
        } catch (...) {
            return E_OUTOFMEMORY;
        }
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL) noexcept override { return S_OK; }
};

static void TryInitXamlTapOnCurrentThread() {
    if (g_tapHooked.load() || g_unloading.load()) return;
    if (!g_wuxDll) {
        g_wuxDll = GetModuleHandleW(L"Windows.UI.Xaml.dll");
        if (!g_wuxDll) return;
    }
    auto initDiag = reinterpret_cast<InitializeXamlDiagnosticsEx_t>(
        GetProcAddress(g_wuxDll, "InitializeXamlDiagnosticsEx"));
    if (!initDiag) return;

    wchar_t modPath[MAX_PATH] = {0};
    GetModuleFileNameW(g_wtsModModule, modPath, MAX_PATH);

    for (int i = 1; i <= 32; i++) {
        wchar_t conn[64] = {0};
        _snwprintf_s(conn, 64, _TRUNCATE, L"VisualDiagConnection%d", i);
        HRESULT hr = initDiag(conn, GetCurrentProcessId(), L"", modPath, CLSID_MyTweakerNotifTap, L"");
        if (SUCCEEDED(hr)) {
            Wh_Log(L"NotificationStyler: InitializeXamlDiagnosticsEx connected on %s", conn);
            break;
        }
        if (hr != E_INVALIDARG) break;
    }
}

static LRESULT CALLBACK CallWndHookProc(int code, WPARAM wp, LPARAM lp) {
    if (code >= 0) {
        auto* cw = reinterpret_cast<CWPSTRUCT*>(lp);
        if (cw && cw->message == g_restyleMsg && IsTargetWindowClass(cw->hwnd)) {
            StyleHostWindow(cw->hwnd);
            TryInitXamlTapOnCurrentThread();
        }
    }
    return CallNextHookEx(nullptr, code, wp, lp);
}

static void StyleAllExistingWindows() {
    auto hwnds = FindTargetWindows();
    for (HWND hwnd : hwnds) {
        StyleHostWindow(hwnd);
        DWORD tid = GetWindowThreadProcessId(hwnd, nullptr);
        if (tid != 0) {
            HHOOK hh = SetWindowsHookExW(WH_CALLWNDPROC, CallWndHookProc, nullptr, tid);
            if (hh) {
                SendMessageW(hwnd, g_restyleMsg, 0, 0);
                UnhookWindowsHookEx(hh);
            }
        }
    }
}

static HWND WINAPI HookedCreateWindowInBand(
    DWORD dwExStyle, ATOM lpClassName, LPCWSTR lpWindowName, DWORD dwStyle,
    int X, int Y, int nWidth, int nHeight, HWND hWndParent, HMENU hMenu,
    HINSTANCE hInstance, LPVOID lpParam, DWORD dwBand) {
    HWND hwnd = g_origCreateWindowInBand
        ? g_origCreateWindowInBand(dwExStyle, lpClassName, lpWindowName, dwStyle, X, Y, nWidth, nHeight, hWndParent, hMenu, hInstance, lpParam, dwBand)
        : nullptr;
    if (hwnd && IsTargetWindowClass(hwnd)) {
        StyleHostWindow(hwnd);
        TryInitXamlTapOnCurrentThread();
        std::thread([hwnd]() {
            Sleep(120);
            if (!g_unloading.load() && IsWindow(hwnd)) {
                DWORD tid = GetWindowThreadProcessId(hwnd, nullptr);
                if (tid) {
                    HHOOK hh = SetWindowsHookExW(WH_CALLWNDPROC, CallWndHookProc, nullptr, tid);
                    if (hh) { SendMessageW(hwnd, g_restyleMsg, 0, 0); UnhookWindowsHookEx(hh); }
                }
            }
        }).detach();
    }
    return hwnd;
}

static HWND WINAPI HookedCreateWindowInBandEx(
    DWORD dwExStyle, ATOM lpClassName, LPCWSTR lpWindowName, DWORD dwStyle,
    int X, int Y, int nWidth, int nHeight, HWND hWndParent, HMENU hMenu,
    HINSTANCE hInstance, LPVOID lpParam, DWORD dwBand, DWORD dwTypeFlags) {
    HWND hwnd = g_origCreateWindowInBandEx
        ? g_origCreateWindowInBandEx(dwExStyle, lpClassName, lpWindowName, dwStyle, X, Y, nWidth, nHeight, hWndParent, hMenu, hInstance, lpParam, dwBand, dwTypeFlags)
        : nullptr;
    if (hwnd && IsTargetWindowClass(hwnd)) {
        StyleHostWindow(hwnd);
        TryInitXamlTapOnCurrentThread();
        std::thread([hwnd]() {
            Sleep(120);
            if (!g_unloading.load() && IsWindow(hwnd)) {
                DWORD tid = GetWindowThreadProcessId(hwnd, nullptr);
                if (tid) {
                    HHOOK hh = SetWindowsHookExW(WH_CALLWNDPROC, CallWndHookProc, nullptr, tid);
                    if (hh) { SendMessageW(hwnd, g_restyleMsg, 0, 0); UnhookWindowsHookEx(hh); }
                }
            }
        }).detach();
    }
    return hwnd;
}

} // namespace

// COM TAP exports required by Windows.UI.Xaml.dll InitializeXamlDiagnosticsEx
STDAPI DllGetClassObject(REFCLSID rclsid, REFIID riid, LPVOID* ppv) {
    if (!ppv) return E_POINTER;
    *ppv = nullptr;
    if (rclsid == CLSID_MyTweakerNotifTap) {
        try {
            auto factory = winrt::make_self<NotifTapFactory>();
            return factory->QueryInterface(riid, ppv);
        } catch (...) {
            return E_OUTOFMEMORY;
        }
    }
    return CLASS_E_CLASSNOTAVAILABLE;
}

STDAPI DllCanUnloadNow(void) {
    return S_OK;
}

extern "C" __declspec(dllexport) DWORD WINAPI Wts_EngineSettingsChanged(LPVOID) {
    Wh_ModSettingsChanged();
    return 1;
}

BOOL Wh_ModInit(void) {
    g_unloading.store(false);
    g_restyleMsg = RegisterWindowMessageW(L"MyTweakerStudio_NotifRestyle");

    wchar_t exePath[MAX_PATH] = {0};
    GetModuleFileNameW(nullptr, exePath, MAX_PATH);
    _wcslwr_s(exePath, MAX_PATH);
    g_isShellHost = wcsstr(exePath, L"shellhost.exe") != nullptr;
    g_isShellExperience = wcsstr(exePath, L"shellexperiencehost.exe") != nullptr;

    LoadConfigFromRegistry();

    HMODULE u32 = GetModuleHandleW(L"user32.dll");
    if (u32) {
        g_setWinComp = reinterpret_cast<SetWindowCompositionAttribute_t>(
            GetProcAddress(u32, "SetWindowCompositionAttribute"));
        void* f1 = reinterpret_cast<void*>(GetProcAddress(u32, "CreateWindowInBand"));
        void* f2 = reinterpret_cast<void*>(GetProcAddress(u32, "CreateWindowInBandEx"));
        if (f1) Wh_SetFunctionHook(f1, reinterpret_cast<void*>(HookedCreateWindowInBand), reinterpret_cast<void**>(&g_origCreateWindowInBand));
        if (f2) Wh_SetFunctionHook(f2, reinterpret_cast<void*>(HookedCreateWindowInBandEx), reinterpret_cast<void**>(&g_origCreateWindowInBandEx));
    }

    Wh_Log(L"NotificationStyler Wh_ModInit OK (ShellHost=%d, ShellExperience=%d, Preset=%s)",
        g_isShellHost ? 1 : 0, g_isShellExperience ? 1 : 0, SnapshotCfg().presetId.c_str());
    return TRUE;
}

void Wh_ModAfterInit(void) {
    StyleAllExistingWindows();
}

void Wh_ModSettingsChanged(void) {
    LoadConfigFromRegistry();
    StyleAllExistingWindows();
}

void Wh_ModBeforeUninit(void) {
    g_unloading.store(true);
}

void Wh_ModUninit(void) {
    g_unloading.store(true);
    Wh_Log(L"NotificationStyler Wh_ModUninit OK");
}
