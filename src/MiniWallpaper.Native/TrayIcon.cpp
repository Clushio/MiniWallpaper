#include <Windows.h>
#include <shellapi.h>
#include <cstddef>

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

    HICON GrayscaleIcon(HICON source) noexcept
    {
        ICONINFO info{};
        if (!GetIconInfo(source, &info))
            return nullptr;

        HICON result{};
        BITMAP dimensions{};
        if (info.hbmColor && GetObjectW(info.hbmColor, sizeof(dimensions), &dimensions))
        {
            BITMAPINFO format{};
            format.bmiHeader.biSize = sizeof(format.bmiHeader);
            format.bmiHeader.biWidth = dimensions.bmWidth;
            format.bmiHeader.biHeight = -dimensions.bmHeight;
            format.bmiHeader.biPlanes = 1;
            format.bmiHeader.biBitCount = 32;
            format.bmiHeader.biCompression = BI_RGB;

            void* buffer{};
            const auto gray = CreateDIBSection(nullptr, &format, DIB_RGB_COLORS, &buffer, nullptr, 0);
            const auto dc = gray ? GetDC(nullptr) : nullptr;
            if (dc && GetDIBits(dc, info.hbmColor, 0, dimensions.bmHeight, buffer, &format, DIB_RGB_COLORS) == dimensions.bmHeight)
            {
                auto pixel = static_cast<BYTE*>(buffer);
                const auto count = static_cast<std::size_t>(dimensions.bmWidth) * dimensions.bmHeight;
                for (std::size_t i = 0; i < count; ++i, pixel += 4)
                {
                    const auto luma = static_cast<BYTE>((29 * pixel[0] + 150 * pixel[1] + 77 * pixel[2] + 128) >> 8);
                    pixel[0] = pixel[1] = pixel[2] = luma;
                }
                auto grayscaleInfo = info;
                grayscaleInfo.hbmColor = gray;
                result = CreateIconIndirect(&grayscaleInfo);
            }
            if (dc)
                ReleaseDC(nullptr, dc);
            if (gray)
                DeleteObject(gray);
        }
        if (info.hbmColor)
            DeleteObject(info.hbmColor);
        if (info.hbmMask)
            DeleteObject(info.hbmMask);
        return result;
    }
}

extern "C" __declspec(dllexport) BOOL WINAPI MW_RegisterUsageTrayIcon(HWND owner, UINT callback, BOOL recording) noexcept
{
    auto icon = IconData(owner);
    icon.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP;
    icon.uCallbackMessage = callback;
    icon.hIcon = reinterpret_cast<HICON>(SendMessageW(owner, WM_GETICON, ICON_SMALL, 0));
    if (!icon.hIcon)
        icon.hIcon = reinterpret_cast<HICON>(SendMessageW(owner, WM_GETICON, ICON_BIG, 0));
    if (!icon.hIcon)
        icon.hIcon = LoadIconW(nullptr, IDI_APPLICATION);
    const auto grayscale = recording ? nullptr : GrayscaleIcon(icon.hIcon);
    if (grayscale)
        icon.hIcon = grayscale;
    wcscpy_s(icon.szTip, recording ? L"MiniWallpaper - \u8bb0\u5f55\u4e2d" : L"MiniWallpaper - \u672a\u8bb0\u5f55");

    const auto registered = Shell_NotifyIconW(NIM_MODIFY, &icon) || Shell_NotifyIconW(NIM_ADD, &icon);
    if (grayscale)
        DestroyIcon(grayscale);
    if (!registered)
        return FALSE;

    icon.uVersion = NOTIFYICON_VERSION_4;
    if (Shell_NotifyIconW(NIM_SETVERSION, &icon))
        return TRUE;

    Shell_NotifyIconW(NIM_DELETE, &icon);
    return FALSE;
}

extern "C" __declspec(dllexport) BOOL WINAPI MW_RegisterTrayIcon(HWND owner, UINT callback) noexcept
{
    return MW_RegisterUsageTrayIcon(owner, callback, TRUE);
}

extern "C" __declspec(dllexport) void WINAPI MW_RemoveTrayIcon(HWND owner) noexcept
{
    auto icon = IconData(owner);
    Shell_NotifyIconW(NIM_DELETE, &icon);
}

extern "C" __declspec(dllexport) BOOL WINAPI MW_SetTodoTrayNotice(HWND owner, PCWSTR title, PCWSTR text) noexcept
{
    auto icon = IconData(owner);
    icon.uFlags = NIF_INFO;
    icon.dwInfoFlags = NIIF_INFO | NIIF_RESPECT_QUIET_TIME;
    wcsncpy_s(icon.szInfoTitle, title, _TRUNCATE);
    wcsncpy_s(icon.szInfo, text, _TRUNCATE);
    return Shell_NotifyIconW(NIM_MODIFY, &icon);
}

extern "C" __declspec(dllexport) UINT WINAPI MW_ShowUsageTrayMenu(HWND owner, BOOL allowStop, int recording) noexcept
{
    const auto menu = CreatePopupMenu();
    if (!menu)
        return 0;

    AppendMenuW(menu, MF_STRING, OpenCommand, L"\u6253\u5f00 MiniWallpaper");
    AppendMenuW(menu, MF_STRING, 5, L"\u5feb\u901f\u6dfb\u52a0\u5f85\u529e");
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
