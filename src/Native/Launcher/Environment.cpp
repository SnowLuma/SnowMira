#include "Environment.h"
#include <fstream>
#include <tuple>
#include <objbase.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.Data.Json.h>
#include <winrt/Windows.Data.Xml.Dom.h>
#include <winrt/Windows.Management.Deployment.h>
#include <winrt/Windows.ApplicationModel.h>
#include <winrt/Windows.Storage.h>

namespace fs = std::filesystem;
using namespace winrt;

namespace {
std::wstring ReadText(const fs::path& path) {
    std::ifstream stream(path, std::ios::binary);
    if (!stream) throw hresult_error(HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND), L"无法读取环境配置文件。");
    std::string text((std::istreambuf_iterator<char>(stream)), {});
    if (text.starts_with("\xEF\xBB\xBF")) text.erase(0, 3);
    return std::wstring(to_hstring(text));
}

std::wstring FindExecutable() {
    using namespace Windows::Management::Deployment;
    Windows::ApplicationModel::Package selected{nullptr};
    auto version = [](const auto& package) {
        auto v = package.Id().Version();
        return std::tuple(v.Major, v.Minor, v.Build, v.Revision);
    };
    for (const auto& package : PackageManager().FindPackagesForUser(L"", L"OpenAI.Codex_2p2nqsd0c76g0")) {
        if (package.IsFramework() || package.IsResourcePackage()) continue;
        if (!selected || version(package) > version(selected)) selected = package;
    }
    if (!selected) throw hresult_error(HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND), L"未找到已安装的 Codex 桌面客户端。");
    fs::path folder(selected.InstalledLocation().Path().c_str());
    Windows::Data::Xml::Dom::XmlDocument manifest;
    manifest.LoadXml(ReadText(folder / L"AppxManifest.xml"));
    for (const auto& node : manifest.GetElementsByTagName(L"Application")) {
        auto app = node.as<Windows::Data::Xml::Dom::XmlElement>();
        if (app.GetAttribute(L"Id") == L"App") return (folder / app.GetAttribute(L"Executable").c_str()).wstring();
    }
    throw hresult_error(E_INVALIDARG, L"Codex 安装清单缺少启动程序。");
}

BOOL CALLBACK FocusWindow(HWND window, LPARAM value) {
    DWORD pid{};
    GetWindowThreadProcessId(window, &pid);
    if (pid != static_cast<DWORD>(value)) return TRUE;
    wchar_t name[64]{};
    GetClassNameW(window, name, ARRAYSIZE(name));
    if (wcscmp(name, L"Chrome_WidgetWin_1") || GetWindow(window, GW_OWNER) || !GetWindowTextLengthW(window)) return TRUE;
    if (IsIconic(window) || !IsWindowVisible(window)) ShowWindowAsync(window, SW_RESTORE);
    SetForegroundWindow(window);
    return FALSE;
}
LaunchOptions ReadEnvironment(const fs::path& root) {
    using namespace Windows::Data::Json;
    if (!root.is_absolute() || !fs::is_directory(root / L"codex-home"))
        throw hresult_error(E_INVALIDARG, L"请选择包含 codex-home 的环境根目录。");
    auto config = JsonObject::Parse(ReadText(root / L"snowmira.json"));
    LaunchOptions options;
    options.profileId = config.GetNamedString(L"id");
    GUID id{};
    auto guid = L"{" + options.profileId + L"}";
    if (options.profileId.size() != 36 || FAILED(CLSIDFromString(guid.c_str(), &id)) || id == GUID_NULL)
        throw hresult_error(E_INVALIDARG, L"snowmira.json 的环境标识无效。");
    options.profileName = config.GetNamedString(L"name");
    if (options.profileName.empty()) throw hresult_error(E_INVALIDARG, L"snowmira.json 缺少环境名称。");
    options.home = (root / L"codex-home").wstring();
    options.desktop = (root / L"desktop-data").wstring();
    options.workspace = (root / L"workspace").wstring();
    options.labels = config.GetNamedBoolean(L"windowLabelsEnabled", true) ? L"1" : L"0";
    auto optionalString = [&](const wchar_t* key) -> std::wstring {
        auto value = config.TryLookup(key);
        return !value || value.ValueType() == JsonValueType::Null ? L"" : std::wstring(value.GetString());
    };
    auto icon = optionalString(L"icon");
    options.iconPath = icon.empty() ? L"" : (root / icon).lexically_normal().wstring();
    options.executable = optionalString(L"codexExecutable");
    if (options.executable.empty()) options.executable = FindExecutable();
    fs::path executable(options.executable);
    if (!executable.is_absolute() || _wcsicmp(executable.filename().c_str(), L"ChatGPT.exe") || !fs::is_regular_file(executable))
        throw hresult_error(HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND), L"找不到指定的 ChatGPT.exe，请检查 snowmira.json 中的客户端路径。");
    return options;
}
}

DWORD LaunchEnvironment(const fs::path& root, DWORD& pid) {
    auto options = ReadEnvironment(root);
    auto lockName = L"Local\\SnowMira.Launch." + options.profileId;
    HANDLE mutex = CreateMutexW(nullptr, FALSE, lockName.c_str());
    if (!mutex) return GetLastError();
    DWORD wait = WaitForSingleObject(mutex, 15000);
    if (wait != WAIT_OBJECT_0 && wait != WAIT_ABANDONED) { CloseHandle(mutex); return ERROR_BUSY; }
    DWORD error{};
    try {
        auto sinkName = L"SnowMira.Shell." + options.profileId;
        if (auto sink = FindWindowW(L"SnowMira.Shell.Events", sinkName.c_str())) {
            GetWindowThreadProcessId(sink, &pid);
            AllowSetForegroundWindow(pid);
            EnumWindows(FocusWindow, pid);
        } else {
            fs::create_directories(options.desktop);
            fs::create_directories(options.workspace);
            auto readyName = L"Local\\SnowMira.Ready." + options.profileId;
            HANDLE ready = CreateEventW(nullptr, TRUE, FALSE, readyName.c_str());
            if (!ready) throw hresult_error(HRESULT_FROM_WIN32(GetLastError()));
            error = LaunchClient(options, pid);
            if (!error) {
                HANDLE child = OpenProcess(SYNCHRONIZE, FALSE, pid);
                if (child) {
                    HANDLE handles[]{ready, child};
                    DWORD completed = WaitForMultipleObjects(2, handles, FALSE, 15000);
                    error = completed == WAIT_OBJECT_0 ? ERROR_SUCCESS
                        : completed == WAIT_OBJECT_0 + 1 ? ERROR_PROCESS_ABORTED
                        : completed == WAIT_TIMEOUT ? ERROR_TIMEOUT : GetLastError();
                    CloseHandle(child);
                } else {
                    error = GetLastError();
                }
            }
            CloseHandle(ready);
        }
    } catch (...) { ReleaseMutex(mutex); CloseHandle(mutex); throw; }
    ReleaseMutex(mutex);
    CloseHandle(mutex);
    return error;
}
