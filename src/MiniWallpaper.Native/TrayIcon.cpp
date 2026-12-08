#include <Windows.h>
#include <shellapi.h>

namespace
{
    constexpr UINT IconId = 1;
    constexpr UINT OpenCommand = 1;
    constexpr UINT StopCommand = 2;
    constexpr UINT ExitCommand = 3;

    NOTIFYICONDATAW IconData(HWND owner) noexcept
    {
        NOTIFYICONDATAW icon{};
        icon.cbSize = sizeof(icon);
        icon.hWnd = owner;
        icon.uID = IconId;
        return icon;
    }
}

extern "C" __declspec(dllexport) BOOL WINAPI MW_RegisterTrayIcon(HWND owner, UINT callback) noexcept
{
    auto icon = IconData(owner);
    icon.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP;
    icon.uCallbackMessage = callback;
    icon.hIcon = reinterpret_cast<HICON>(SendMessageW(owner, WM_GETICON, ICON_SMALL, 0));
    if (!icon.hIcon)
        icon.hIcon = reinterpret_cast<HICON>(SendMessageW(owner, WM_GETICON, ICON_BIG, 0));
    if (!icon.hIcon)
        icon.hIcon = LoadIconW(nullptr, IDI_APPLICATION);
    wcscpy_s(icon.szTip, L"MiniWallpaper");

    if (!Shell_NotifyIconW(NIM_MODIFY, &icon) && !Shell_NotifyIconW(NIM_ADD, &icon))
        return FALSE;

    icon.uVersion = NOTIFYICON_VERSION_4;
    if (Shell_NotifyIconW(NIM_SETVERSION, &icon))
        return TRUE;

    Shell_NotifyIconW(NIM_DELETE, &icon);
    return FALSE;
}

extern "C" __declspec(dllexport) void WINAPI MW_RemoveTrayIcon(HWND owner) noexcept
{
    auto icon = IconData(owner);
    Shell_NotifyIconW(NIM_DELETE, &icon);
}

extern "C" __declspec(dllexport) UINT WINAPI MW_ShowUsageTrayMenu(HWND owner, BOOL allowStop, int recording) noexcept
{
    const auto menu = CreatePopupMenu();
    if (!menu)
        return 0;

    AppendMenuW(menu, MF_STRING, OpenCommand, L"\u6253\u5f00 MiniWallpaper");
    const auto usageLabel = recording == 1 ? L"\u6682\u505c\u8bb0\u5f55"
        : recording == 2 ? L"\u7ee7\u7eed\u8bb0\u5f55" : L"\u5f00\u59cb\u8bb0\u5f55";
    AppendMenuW(menu, MF_STRING, 4, usageLabel);
    AppendMenuW(menu, MF_STRING | (allowStop ? MF_ENABLED : MF_GRAYED), StopCommand, L"\u505c\u6b62\u58c1\u7eb8");
    AppendMenuW(menu, MF_SEPARATOR, 0, nullptr);
    AppendMenuW(menu, MF_STRING, ExitCommand, L"\u9000\u51fa");

    NOTIFYICONIDENTIFIER identifier{};
    identifier.cbSize = sizeof(identifier);
    identifier.hWnd = owner;
    identifier.uID = IconId;
    RECT iconBounds{};
    POINT anchor{};
    if (SUCCEEDED(Shell_NotifyIconGetRect(&identifier, &iconBounds)))
    {
        anchor.x = iconBounds.right;
        anchor.y = iconBounds.top;
    }
    else
    {
        GetCursorPos(&anchor);
    }

    SetForegroundWindow(owner);
    const auto command = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_NONOTIFY | TPM_RIGHTBUTTON |
        TPM_RIGHTALIGN | TPM_BOTTOMALIGN, anchor.x, anchor.y, owner, nullptr);
    PostMessageW(owner, WM_NULL, 0, 0);
    DestroyMenu(menu);

    auto icon = IconData(owner);
    Shell_NotifyIconW(NIM_SETFOCUS, &icon);
    return static_cast<UINT>(command);
}
