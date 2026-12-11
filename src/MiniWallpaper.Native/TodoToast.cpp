#include <windows.h>
#include <shlobj.h>
#include <propkey.h>
#include <notificationactivationcallback.h>
#include <roapi.h>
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
    bool runtimeInitialized = false;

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

    bool IsInstalledShortcut(PCWSTR path, PCWSTR executable)
    {
        ComPtr<IShellLinkW> link;
        ComPtr<IPersistFile> file;
        ComPtr<IPropertyStore> properties;
        wchar_t target[MAX_PATH]{};
        if (FAILED(CoCreateInstance(CLSID_ShellLink, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&link))) ||
            FAILED(link.As(&file)) || FAILED(file->Load(path, STGM_READ)) ||
            FAILED(link->GetPath(target, ARRAYSIZE(target), nullptr, SLGP_RAWPATH)) ||
            _wcsicmp(target, executable) != 0 || FAILED(link.As(&properties)))
            return false;
        PROPVARIANT name{};
        const auto result = properties->GetValue(PKEY_AppUserModel_ID, &name);
        const bool match = SUCCEEDED(result) && name.vt == VT_LPWSTR && name.pwszVal && wcscmp(name.pwszVal, AppId) == 0;
        PropVariantClear(&name);
        return match;
    }

    void ConfigureShortcut(PCWSTR executable)
    {
        PWSTR programs = nullptr;
        winrt::check_hresult(SHGetKnownFolderPath(FOLDERID_Programs, KF_FLAG_DEFAULT, nullptr, &programs));
        const std::unique_ptr<wchar_t, decltype(&CoTaskMemFree)> ownedPrograms(programs, CoTaskMemFree);
        const auto installedPath = std::wstring(ownedPrograms.get()) + L"\\MiniWallpaper\\MiniWallpaper.lnk";
        if (IsInstalledShortcut(installedPath.c_str(), executable))
            return;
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
        SHChangeNotify(SHCNE_UPDATEITEM, SHCNF_PATHW | SHCNF_FLUSHNOWAIT, path.c_str(), nullptr);
    }

}

extern "C" __declspec(dllexport) HRESULT __stdcall MW_RegisterTodoToast(PCWSTR executable, Activation callback, int* failedStep) noexcept
{
    int step = 1;
    if (failedStep)
        *failedStep = 0;
    try
    {
        if (classCookie)
            return S_OK;
        auto factory = Make<Factory>();
        if (!factory)
            return E_OUTOFMEMORY;
        winrt::check_hresult(RoInitialize(RO_INIT_SINGLETHREADED));
        runtimeInitialized = true;
        step = 2;
        winrt::check_hresult(CoRegisterClassObject(ActivatorId, factory.Get(), CLSCTX_LOCAL_SERVER,
            REGCLS_MULTIPLEUSE, &classCookie));
        onActivation = callback;

        step = 3;
        winrt::check_hresult(SetCurrentProcessExplicitAppUserModelID(AppId));
        try { ConfigureShortcut(executable); }
        catch (...) { /* Per-user registry registration also supports unpackaged apps. */ }
        return S_OK;
    }
    catch (...)
    {
        const auto result = winrt::to_hresult();
        if (failedStep)
            *failedStep = step;
        onActivation = nullptr;
        if (classCookie)
        {
            CoRevokeClassObject(classCookie);
            classCookie = 0;
        }
        if (runtimeInitialized)
        {
            RoUninitialize();
            runtimeInitialized = false;
        }
        return result;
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
    if (runtimeInitialized)
    {
        RoUninitialize();
        runtimeInitialized = false;
    }
}

extern "C" __declspec(dllexport) HRESULT __stdcall MW_ShowTodoToast(PCWSTR xml, PCWSTR tag, int* failedStep) noexcept
{
    int step = 1;
    if (failedStep)
        *failedStep = 0;
    try
    {
        const auto notifier = ToastNotificationManager::CreateToastNotifier(AppId);
        step = 2;
        if (notifier.Setting() != NotificationSetting::Enabled)
            return S_FALSE;
        step = 3;
        winrt::Windows::Data::Xml::Dom::XmlDocument document;
        document.LoadXml(xml);
        ToastNotification toast(document);
        step = 4;
        toast.Tag(tag);
        toast.Group(Group);
        step = 5;
        notifier.Show(toast);
        return S_OK;
    }
    catch (...)
    {
        if (failedStep)
            *failedStep = step;
        return winrt::to_hresult();
    }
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
