#include "Shell.h"
#include "TopBarTag.h"
#include "WindowIcon.h"
#include <objidl.h>
#include <gdiplus.h>
#include <shellapi.h>
#include <string>

namespace {
constexpr UINT TrayMessage = WM_APP + 40;
constexpr UINT ElectronTrayMessage = WM_APP + 1, FirstElectronTrayId = 3;
constexpr wchar_t SinkClass[] = L"SnowMira.Shell.Events";

HMODULE selfModule;
HANDLE workerThread;
HWND sink, mainWindow, trayHost;
UINT taskbarCreated;
ULONG_PTR graphicsToken;
HWINEVENTHOOK objectHook, minimizeHook;
HICON smallIcon, largeIcon;
bool trayAdded, labelsEnabled;
std::wstring profileId, profileName, iconPath;
TopBarTag topBarTag;
WindowIcon taskbar;

std::wstring ReadEnv(const wchar_t* name) {
    wchar_t buffer[32768];
    DWORD len = GetEnvironmentVariableW(name, buffer, ARRAYSIZE(buffer));
    return len > 0 && len < ARRAYSIZE(buffer) ? std::wstring(buffer, len) : L"";
}

bool OwnedBySelf(HWND hwnd) {
    DWORD owner{};
    return hwnd && GetWindowThreadProcessId(hwnd, &owner) && owner == GetCurrentProcessId();
}

struct Search { HWND main{}, tray{}; };
BOOL CALLBACK FindWindows(HWND hwnd, LPARAM param) {
    if (!OwnedBySelf(hwnd)) return TRUE;
    auto& result = *reinterpret_cast<Search*>(param);
    wchar_t cls[100]{};
    GetClassNameW(hwnd, cls, ARRAYSIZE(cls));
    if (!wcscmp(cls, L"OwlElectron_NotifyIconHostWindow") || !wcscmp(cls, L"Electron_NotifyIconHostWindow"))
        result.tray = hwnd;
    else if (!wcscmp(cls, L"Chrome_WidgetWin_1") && !GetWindow(hwnd, GW_OWNER) && GetWindowTextLengthW(hwnd) &&
             (!result.main || (!IsWindowVisible(result.main) && IsWindowVisible(hwnd))))
        result.main = hwnd;
    return TRUE;
}

NOTIFYICONDATAW TrayData() {
    NOTIFYICONDATAW data{sizeof(data)};
    data.hWnd = sink;
    data.uID = 1;
    return data;
}

void UpdateTray() {
    auto data = TrayData();
    data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP;
    data.uCallbackMessage = TrayMessage;
    data.hIcon = smallIcon ? smallIcon : LoadIconW(nullptr, IDI_APPLICATION);
    wcscpy_s(data.szTip, L"ChatGPT");
    if (trayAdded && Shell_NotifyIconW(NIM_MODIFY, &data)) return;
    trayAdded = Shell_NotifyIconW(NIM_ADD, &data) != FALSE;
}

void Discover(bool force = false) {
    Search found;
    EnumWindows(FindWindows, reinterpret_cast<LPARAM>(&found));
    trayHost = found.tray;
    if (mainWindow != found.main) {
        topBarTag.Reset();
        taskbar.Reset();
        mainWindow = found.main;
        force = true;
    }
    if (force && mainWindow) taskbar.Apply(mainWindow, profileId, iconPath, smallIcon, largeIcon);
    if (mainWindow) topBarTag.Apply(mainWindow, profileName, labelsEnabled);
}

void Configure(const std::wstring& title, const std::wstring& file, bool labels) {
    profileName = title;
    labelsEnabled = labels;
    if (iconPath != file || !smallIcon) {
        auto load = [&file](int cx, int cy) {
            return static_cast<HICON>(LoadImageW(nullptr, file.c_str(), IMAGE_ICON, GetSystemMetrics(cx), GetSystemMetrics(cy), LR_LOADFROMFILE));
        };
        HICON first = load(SM_CXSMICON, SM_CYSMICON), second = load(SM_CXICON, SM_CYICON);
        if (!first) first = CopyIcon(LoadIconW(nullptr, IDI_APPLICATION));
        if (!second) second = CopyIcon(first);
        HICON oldSmall = smallIcon, oldLarge = largeIcon;
        smallIcon = first;
        largeIcon = second;
        iconPath = file;
        UpdateTray();
        Discover(true);
        if (oldSmall) DestroyIcon(oldSmall);
        if (oldLarge) DestroyIcon(oldLarge);
    } else {
        Discover();
    }
}

void Click(UINT message) {
    if (!OwnedBySelf(trayHost)) Discover();
    if (trayHost) {
        if (message == NIN_KEYSELECT || message == NIN_SELECT) message = WM_LBUTTONDOWN;
        PostMessageW(trayHost, ElectronTrayMessage, FirstElectronTrayId, message);
        return;
    }
    if ((message == WM_LBUTTONDOWN || message == NIN_KEYSELECT) && mainWindow) {
        if (IsIconic(mainWindow) || !IsWindowVisible(mainWindow)) ShowWindowAsync(mainWindow, SW_RESTORE);
        SetForegroundWindow(mainWindow);
    } else if (message == WM_RBUTTONDOWN || message == WM_CONTEXTMENU) {
        auto data = TrayData();
        data.uFlags = NIF_INFO;
        wcscpy_s(data.szInfoTitle, L"Codex");
        wcscpy_s(data.szInfo, L"当前客户端尚未提供托盘菜单。请在 Codex 中开启系统托盘。");
        Shell_NotifyIconW(NIM_MODIFY, &data);
    }
}

void CALLBACK OnWindow(HWINEVENTHOOK, DWORD event, HWND hwnd, LONG object, LONG child, DWORD, DWORD) {
    if (!hwnd || object != OBJID_WINDOW || child != CHILDID_SELF) return;
    if (hwnd != mainWindow) {
        if (event == EVENT_OBJECT_SHOW && GetAncestor(hwnd, GA_ROOT) == hwnd &&
            (!mainWindow || !IsWindowVisible(mainWindow)))
            Discover();
        return;
    }
    switch (event) {
    case EVENT_OBJECT_DESTROY:
        mainWindow = nullptr;
        topBarTag.Reset();
        taskbar.Reset();
        break;
    case EVENT_OBJECT_SHOW:
        Discover(true);
        break;
    }
}

void HandleUpdate(const COPYDATASTRUCT* copy) {
    if (!copy || copy->dwData != SnowMiraUpdateTag || !copy->lpData || copy->cbData < 4 || (copy->cbData % 2)) return;
    std::wstring payload(static_cast<const wchar_t*>(copy->lpData), copy->cbData / sizeof(wchar_t));
    auto first = payload.find(L'\0');
    auto second = first == std::wstring::npos ? std::wstring::npos : payload.find(L'\0', first + 1);
    if (second == std::wstring::npos) return;
    bool nextLabels = payload.compare(0, first, L"1") == 0;
    std::wstring nextName = payload.substr(first + 1, second - first - 1);
    auto third = payload.find(L'\0', second + 1);
    std::wstring nextIcon = payload.substr(second + 1, (third == std::wstring::npos ? payload.size() : third) - second - 1);
    Configure(nextName, nextIcon, nextLabels);
}

LRESULT CALLBACK SinkProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp) {
    if (msg == TrayMessage) {
        Click(static_cast<UINT>(lp));
        return 0;
    }
    if (msg == WM_COPYDATA) {
        HandleUpdate(reinterpret_cast<const COPYDATASTRUCT*>(lp));
        return TRUE;
    }
    if (taskbarCreated && msg == taskbarCreated) {
        trayAdded = false;
        UpdateTray();
        return 0;
    }
    return DefWindowProcW(hwnd, msg, wp, lp);
}

void Cleanup() {
    if (objectHook) UnhookWinEvent(objectHook);
    if (minimizeHook) UnhookWinEvent(minimizeHook);
    if (trayAdded) { auto data = TrayData(); Shell_NotifyIconW(NIM_DELETE, &data); }
    topBarTag.Reset();
    taskbar.Reset();
    if (smallIcon) DestroyIcon(smallIcon);
    if (largeIcon) DestroyIcon(largeIcon);
    if (sink) DestroyWindow(sink);
    UnregisterClassW(SinkClass, selfModule);
    if (graphicsToken) Gdiplus::GdiplusShutdown(graphicsToken);
}

DWORD WINAPI ShellThread(LPVOID) {
    if (FAILED(CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED))) return 0;
    Gdiplus::GdiplusStartupInput input;
    if (Gdiplus::GdiplusStartup(&graphicsToken, &input, nullptr) == Gdiplus::Ok) {
        WNDCLASSW cls{};
        cls.lpfnWndProc = SinkProc;
        cls.hInstance = selfModule;
        cls.lpszClassName = SinkClass;
        if (RegisterClassW(&cls)) {
            taskbarCreated = RegisterWindowMessageW(L"TaskbarCreated");
            std::wstring title = L"SnowMira.Shell." + profileId;
            sink = CreateWindowExW(WS_EX_TOOLWINDOW, SinkClass, title.c_str(), WS_POPUP, 0, 0, 0, 0, nullptr, nullptr, selfModule, nullptr);
            if (sink) {
                DWORD pid = GetCurrentProcessId();
                objectHook = SetWinEventHook(EVENT_OBJECT_DESTROY, EVENT_OBJECT_LOCATIONCHANGE, nullptr, OnWindow, pid, 0, WINEVENT_OUTOFCONTEXT);
                minimizeHook = SetWinEventHook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND, nullptr, OnWindow, pid, 0, WINEVENT_OUTOFCONTEXT);
                Configure(profileName, iconPath, labelsEnabled);
                MSG msg;
                while (GetMessageW(&msg, nullptr, 0, 0) > 0) {
                    TranslateMessage(&msg);
                    DispatchMessageW(&msg);
                }
            }
        }
    }
    Cleanup();
    CoUninitialize();
    return 0;
}
}

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID reserved) {
    if (reason == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(module);
        if (wcsstr(GetCommandLineW(), L"--type=")) return TRUE;
        profileId = ReadEnv(L"SNOWMIRA_PROFILE_ID");
        if (profileId.empty()) return TRUE;
        profileName = ReadEnv(L"SNOWMIRA_PROFILE_NAME");
        iconPath = ReadEnv(L"SNOWMIRA_PROFILE_ICON");
        labelsEnabled = ReadEnv(L"SNOWMIRA_LABELS") != L"0";
        selfModule = module;
        workerThread = CreateThread(nullptr, 0, ShellThread, nullptr, 0, nullptr);
    } else if (reason == DLL_PROCESS_DETACH) {
        if (!reserved && sink) {
            PostMessageW(sink, WM_QUIT, 0, 0);
            if (workerThread) WaitForSingleObject(workerThread, 1000);
        } else if (trayAdded) {
            auto data = TrayData();
            Shell_NotifyIconW(NIM_DELETE, &data);
        }
        if (workerThread) CloseHandle(workerThread);
    }
    return TRUE;
}
