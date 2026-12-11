#include <windows.h>
#include <shlobj.h>
#include <propkey.h>
#include <notificationactivationcallback.h>
#include <wrl.h>
#include <winrt/Windows.Data.Xml.Dom.h>
#include <winrt/Windows.UI.Notifications.h>
#include <memory>
#include <string>

namespace
{
    using namespace Microsoft::WRL;
    using namespace winrt::Windows::UI::Notifications;
    constexpr wchar_t AppId[] = L"Clushio.MiniWallpaper";
    constexpr wchar_t Group[] = L"Todo";
    constexpr GUID ActivatorId{ 0xc0dbb415, 0x1eb3, 0x4a70, { 0xa5, 0x60, 0xb2, 0x1b, 0xb1, 0xe8, 0x87, 0x57 } };
    using Activation = void(__stdcall*)(const wchar_t*, const wchar_t*);
    Activation onActivation = nullptr;
    DWORD classCookie = 0;

    class Activator final : public RuntimeClass<RuntimeClassFlags<ClassicCom>, INotificationActivationCallback>
    {
    public:
        HRESULT STDMETHODCALLTYPE Activate(PCWSTR appId, PCWSTR arguments,
            const NOTIFICATION_USER_INPUT_DATA* input, ULONG count) noexcept override
        {
            if (!onActivation || !appId || wcscmp(appId, AppId) != 0 || !arguments)
                return E_INVALIDARG;
            PCWSTR delay = L"";
            for (ULONG index = 0; input && index < count; ++index)
                if (input[index].Key && wcscmp(input[index].Key, L"delay") == 0 && input[index].Value)
                    delay = input[index].Value;
            onActivation(arguments, delay);
            return S_OK;
        }
    };

    class Factory final : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IClassFactory>
    {
    public:
        HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID id, void** result) noexcept override
        {
            if (outer)
                return CLASS_E_NOAGGREGATION;
            auto activator = Make<Activator>();
            return activator ? activator.CopyTo(id, result) : E_OUTOFMEMORY;
        }
        HRESULT STDMETHODCALLTYPE LockServer(BOOL) noexcept override { return S_OK; }
    };

    void ConfigureShortcut(PCWSTR executable)
    {
        PWSTR programs = nullptr;
        winrt::check_hresult(SHGetKnownFolderPath(FOLDERID_Programs, KF_FLAG_CREATE, nullptr, &programs));
        const std::unique_ptr<wchar_t, decltype(&CoTaskMemFree)> ownedPrograms(programs, CoTaskMemFree);
        const std::wstring directory = std::wstring(ownedPrograms.get()) + L"\\MiniWallpaper Notifications";
        if (!CreateDirectoryW(directory.c_str(), nullptr) && GetLastError() != ERROR_ALREADY_EXISTS)
            winrt::throw_last_error();
        const auto path = directory + L"\\MiniWallpaper.lnk";
        ComPtr<IShellLinkW> link;
        winrt::check_hresult(CoCreateInstance(CLSID_ShellLink, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&link)));
        winrt::check_hresult(link->SetPath(executable));
        winrt::check_hresult(link->SetDescription(L"MiniWallpaper"));
        ComPtr<IPropertyStore> properties;
        winrt::check_hresult(link.As(&properties));
        PROPVARIANT name{};
        name.vt = VT_LPWSTR;
        name.pwszVal = const_cast<PWSTR>(AppId);
        winrt::check_hresult(properties->SetValue(PKEY_AppUserModel_ID, name));
        PROPVARIANT id{};
        id.vt = VT_CLSID;
        id.puuid = const_cast<CLSID*>(&ActivatorId);
        winrt::check_hresult(properties->SetValue(PKEY_AppUserModel_ToastActivatorCLSID, id));
        winrt::check_hresult(properties->Commit());
        ComPtr<IPersistFile> file;
        winrt::check_hresult(link.As(&file));
        winrt::check_hresult(file->Save(path.c_str(), TRUE));
    }
}

extern "C" __declspec(dllexport) HRESULT __stdcall MW_RegisterTodoToast(PCWSTR executable, Activation callback) noexcept
{
    try
    {
        if (classCookie)
            return S_OK;
        auto factory = Make<Factory>();
        if (!factory)
            return E_OUTOFMEMORY;
        winrt::check_hresult(CoRegisterClassObject(ActivatorId, factory.Get(), CLSCTX_LOCAL_SERVER,
            REGCLS_MULTIPLEUSE, &classCookie));
        onActivation = callback;

        ConfigureShortcut(executable);
        wchar_t id[39]{};
        StringFromGUID2(ActivatorId, id, ARRAYSIZE(id));
        const auto key = std::wstring(L"Software\\Classes\\CLSID\\") + id + L"\\LocalServer32";
        const auto command = std::wstring(L"\"") + executable + L"\" --toast-activated";
        winrt::check_hresult(HRESULT_FROM_WIN32(RegSetKeyValueW(HKEY_CURRENT_USER, key.c_str(), nullptr, REG_SZ,
            command.c_str(), static_cast<DWORD>((command.size() + 1) * sizeof(wchar_t)))));
        return S_OK;
    }
    catch (...)
    {
        onActivation = nullptr;
        if (classCookie)
        {
            CoRevokeClassObject(classCookie);
            classCookie = 0;
        }
        return winrt::to_hresult();
    }
}

extern "C" __declspec(dllexport) void __stdcall MW_UnregisterTodoToast() noexcept
{
    onActivation = nullptr;
    if (classCookie)
    {
        CoRevokeClassObject(classCookie);
        classCookie = 0;
    }
}

extern "C" __declspec(dllexport) HRESULT __stdcall MW_ShowTodoToast(PCWSTR xml, PCWSTR tag) noexcept
{
    try
    {
        const auto notifier = ToastNotificationManager::CreateToastNotifier(AppId);
        if (notifier.Setting() != NotificationSetting::Enabled)
            return S_FALSE;
        winrt::Windows::Data::Xml::Dom::XmlDocument document;
        document.LoadXml(xml);
        ToastNotification toast(document);
        toast.Tag(tag);
        toast.Group(Group);
        notifier.Show(toast);
        return S_OK;
    }
    catch (...) { return winrt::to_hresult(); }
}

extern "C" __declspec(dllexport) void __stdcall MW_RemoveTodoToast(PCWSTR tag) noexcept
{
    try
    {
        const auto history = ToastNotificationManager::History();
        if (tag && *tag)
            history.Remove(tag, Group, AppId);
        else
            history.RemoveGroup(Group, AppId);
    }
    catch (...) {}
}
