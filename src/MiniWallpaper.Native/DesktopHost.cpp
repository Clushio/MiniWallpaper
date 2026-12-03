#include <Windows.h>

namespace
{
constexpr wchar_t hostClass[] = L"MiniWallpaper.DesktopHost";
constexpr wchar_t iconClass[] = L"SHELLDLL_DefView";
constexpr wchar_t workerClass[] = L"WorkerW";
constexpr UINT createWorkerMessage = 0x052C;
constexpr UINT hostDestroyedMessage = WM_APP + 0x51;

struct DesktopLayer
{
    HWND parent = nullptr;
    HWND iconsAbove = nullptr;
};

struct LegacySearch
{
    DWORD explorer = 0;
    HWND worker = nullptr;
};

DWORD WindowProcess(HWND window) noexcept
{
    DWORD process = 0;
    GetWindowThreadProcessId(window, &process);
    return process;
}

bool IsOurHost(HWND window) noexcept
{
    wchar_t name[64]{};
    return WindowProcess(window) == GetCurrentProcessId()
        && GetClassNameW(window, name, ARRAYSIZE(name)) > 0
        && lstrcmpW(name, hostClass) == 0;
}

BOOL CALLBACK FindLegacyWorker(HWND window, LPARAM context) noexcept
{
    auto& search = *reinterpret_cast<LegacySearch*>(context);
    if (WindowProcess(window) != search.explorer || !FindWindowExW(window, nullptr, iconClass, nullptr))
        return TRUE;

    HWND worker = FindWindowExW(nullptr, window, workerClass, nullptr);
    if (worker && WindowProcess(worker) == search.explorer && IsWindowVisible(worker)
        && !FindWindowExW(worker, nullptr, iconClass, nullptr))
    {
        search.worker = worker;
        return FALSE;
    }
    return TRUE;
}

DesktopLayer FindDesktopLayer(HWND progman) noexcept
{
    if ((GetWindowLongPtrW(progman, GWL_EXSTYLE) & WS_EX_NOREDIRECTIONBITMAP) != 0)
    {
        const HWND icons = FindWindowExW(progman, nullptr, iconClass, nullptr);
        if (!icons)
            return {};
        // The rendering surface belongs between the two shell layers.
        for (HWND sibling = GetWindow(icons, GW_HWNDNEXT); sibling; sibling = GetWindow(sibling, GW_HWNDNEXT))
        {
            wchar_t name[32]{};
            if (GetClassNameW(sibling, name, ARRAYSIZE(name)) > 0 && lstrcmpW(name, workerClass) == 0)
                return { progman, icons };
        }
        return {};
    }

    LegacySearch search{ WindowProcess(progman) };
    EnumWindows(FindLegacyWorker, reinterpret_cast<LPARAM>(&search));
    return { search.worker, nullptr };
}

LRESULT CALLBACK HostProcedure(HWND window, UINT message, WPARAM wParam, LPARAM lParam) noexcept
{
    if (message == WM_NCCREATE)
    {
        const auto* create = reinterpret_cast<const CREATESTRUCTW*>(lParam);
        SetWindowLongPtrW(window, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(create->lpCreateParams));
    }
    if (message == WM_NCDESTROY)
    {
        const auto listener = reinterpret_cast<HWND>(GetWindowLongPtrW(window, GWLP_USERDATA));
        if (listener)
            PostMessageW(listener, hostDestroyedMessage, reinterpret_cast<WPARAM>(window), 0);
    }
    if (message == WM_NCHITTEST)
        return HTTRANSPARENT;
    if (message == WM_MOUSEACTIVATE)
        return MA_NOACTIVATE;
    return DefWindowProcW(window, message, wParam, lParam);
}

HRESULT PositionHost(HWND window, HWND parent, HWND iconsAbove, UINT flags) noexcept
{
    MONITORINFO monitor{};
    monitor.cbSize = sizeof(monitor);
    if (!GetMonitorInfoW(MonitorFromPoint(POINT{}, MONITOR_DEFAULTTOPRIMARY), &monitor))
        return HRESULT_FROM_WIN32(ERROR_INVALID_MONITOR_HANDLE);

    RECT bounds = monitor.rcMonitor;
    SetLastError(ERROR_SUCCESS);
    if (!MapWindowPoints(nullptr, parent, reinterpret_cast<POINT*>(&bounds), 2) && GetLastError())
        return HRESULT_FROM_WIN32(GetLastError());

    if (!SetWindowPos(window, iconsAbove ? iconsAbove : HWND_TOP, bounds.left, bounds.top,
        bounds.right - bounds.left, bounds.bottom - bounds.top, SWP_NOACTIVATE | flags))
        return HRESULT_FROM_WIN32(GetLastError());

    return S_OK;
}
}

static HRESULT CreateDesktopHost(HWND listener, HWND* target) noexcept
{
    if (!target)
        return E_POINTER;
    *target = nullptr;
    const HWND progman = FindWindowW(L"Progman", nullptr);
    const HWND shell = GetShellWindow();
    if (!progman || !shell || WindowProcess(progman) != WindowProcess(shell))
        return HRESULT_FROM_WIN32(ERROR_NOT_FOUND);

    auto layer = FindDesktopLayer(progman);
    if (!layer.parent)
    {
        // Ask Explorer for the wallpaper layer only when it is absent.
        SendMessageTimeoutW(progman, createWorkerMessage, 0xD, 1, SMTO_ABORTIFHUNG, 500, nullptr);
        for (int attempt = 0; attempt < 6 && !layer.parent; ++attempt)
        {
            layer = FindDesktopLayer(progman);
            if (!layer.parent && attempt < 5)
                Sleep(35);
        }
    }
    if (!layer.parent)
        return HRESULT_FROM_WIN32(ERROR_NOT_FOUND);

    WNDCLASSW windowClass{};
    windowClass.lpfnWndProc = HostProcedure;
    windowClass.hInstance = GetModuleHandleW(nullptr);
    windowClass.hbrBackground = static_cast<HBRUSH>(GetStockObject(BLACK_BRUSH));
    windowClass.lpszClassName = hostClass;
    if (!RegisterClassW(&windowClass) && GetLastError() != ERROR_CLASS_ALREADY_EXISTS)
        return HRESULT_FROM_WIN32(GetLastError());

    // Match the shell parent's coordinate space while creating and positioning the child.
    const auto previousDpi = SetThreadDpiAwarenessContext(GetWindowDpiAwarenessContext(layer.parent));
    const HWND window = CreateWindowExW(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW,
        hostClass, L"", WS_CHILD | WS_CLIPSIBLINGS, 0, 0, 1, 1, layer.parent, nullptr, windowClass.hInstance, listener);
    HRESULT result = window ? S_OK : HRESULT_FROM_WIN32(GetLastError());
    if (window && !SetLayeredWindowAttributes(window, 0, 255, LWA_ALPHA))
        result = HRESULT_FROM_WIN32(GetLastError());
    if (SUCCEEDED(result))
        result = PositionHost(window, layer.parent, layer.iconsAbove, 0);
    if (previousDpi)
        SetThreadDpiAwarenessContext(previousDpi);
    if (FAILED(result))
    {
        if (window)
            DestroyWindow(window);
        return result;
    }

    *target = window;
    return S_OK;
}

extern "C" __declspec(dllexport) HRESULT WINAPI MW_CreateDesktopHost(HWND* target) noexcept
{
    return CreateDesktopHost(nullptr, target);
}

extern "C" __declspec(dllexport) HRESULT WINAPI MW_CreateObservedDesktopHost(HWND listener, HWND* target) noexcept
{
    return CreateDesktopHost(listener, target);
}

extern "C" __declspec(dllexport) HRESULT WINAPI MW_PositionDesktopHost(HWND window, BOOL show) noexcept
{
    if (!IsOurHost(window))
        return HRESULT_FROM_WIN32(ERROR_INVALID_WINDOW_HANDLE);
    const HWND parent = GetParent(window);
    const HWND progman = FindWindowW(L"Progman", nullptr);
    const HWND shell = GetShellWindow();
    if (!parent || !progman || !shell || WindowProcess(progman) != WindowProcess(shell))
        return HRESULT_FROM_WIN32(ERROR_INVALID_WINDOW_HANDLE);

    const auto layer = FindDesktopLayer(progman);
    if (layer.parent != parent)
        return HRESULT_FROM_WIN32(ERROR_INVALID_WINDOW_HANDLE);

    const auto previousDpi = SetThreadDpiAwarenessContext(GetWindowDpiAwarenessContext(parent));
    const auto result = PositionHost(window, parent, layer.iconsAbove, show ? SWP_SHOWWINDOW : 0);
    if (previousDpi)
        SetThreadDpiAwarenessContext(previousDpi);
    return result;
}

extern "C" __declspec(dllexport) void WINAPI MW_DestroyDesktopHost(HWND window) noexcept
{
    if (IsOurHost(window))
        DestroyWindow(window);
}
