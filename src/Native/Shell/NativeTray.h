#pragma once
#include <windows.h>
#include <shellapi.h>
#include <delayimp.h>
#include <atomic>

// Patch the client's imports, leaving this DLL's Shell API calls untouched.
namespace NativeTray {
inline constexpr UINT ReadyMessage = WM_APP + 41;
inline std::atomic<HWND> replacement{};
inline std::atomic_bool ready{};
inline SRWLOCK lock = SRWLOCK_INIT;
inline SRWLOCK importsLock = SRWLOCK_INIT;
inline struct Callback { HWND window{}; UINT id{}, message{}, version{}; } callback;

inline bool IsHost(HWND window) {
    DWORD pid{};
    if (!window || !GetWindowThreadProcessId(window, &pid) || pid != GetCurrentProcessId()) return false;
    wchar_t name[64]{};
    GetClassNameW(window, name, ARRAYSIZE(name));
    return !wcscmp(name, L"OwlElectron_NotifyIconHostWindow") || !wcscmp(name, L"Electron_NotifyIconHostWindow");
}

inline BOOL WINAPI Notify(DWORD operation, NOTIFYICONDATAW* data) {
    if (!data || !IsHost(data->hWnd)) return Shell_NotifyIconW(operation, data);
    AcquireSRWLockExclusive(&lock);
    if (operation == NIM_ADD) callback = {data->hWnd, data->uID, data->uCallbackMessage, 0};
    if (callback.window == data->hWnd && callback.id == data->uID) {
        if (operation == NIM_MODIFY && (data->uFlags & NIF_MESSAGE)) callback.message = data->uCallbackMessage;
        if (operation == NIM_SETVERSION) callback.version = data->uVersion;
        if (operation == NIM_DELETE) callback = {};
    }
    ReleaseSRWLockExclusive(&lock);

    // Also remove a pre-existing registration if interception began after its ADD.
    if (operation == NIM_ADD || operation == NIM_MODIFY || operation == NIM_DELETE)
        Shell_NotifyIconW(NIM_DELETE, data);
    auto owner = replacement.load();
    if (owner && ((operation == NIM_MODIFY && (data->uFlags & NIF_INFO)) || operation == NIM_SETFOCUS)) {
        auto forwarded = *data;
        forwarded.hWnd = owner;
        forwarded.uID = 1;
        forwarded.uFlags &= NIF_INFO | NIF_REALTIME;
        forwarded.guidItem = {};
        Shell_NotifyIconW(operation, &forwarded);
    }
    return TRUE;
}

inline HRESULT WINAPI GetRect(const NOTIFYICONIDENTIFIER* identity, RECT* rect) {
    auto owner = replacement.load();
    if (!identity || !owner || !IsHost(identity->hWnd)) return Shell_NotifyIconGetRect(identity, rect);
    NOTIFYICONIDENTIFIER redirected{sizeof(redirected)};
    redirected.hWnd = owner;
    redirected.uID = 1;
    return Shell_NotifyIconGetRect(&redirected, rect);
}

inline bool Forward(UINT event) {
    AcquireSRWLockShared(&lock);
    auto target = callback;
    ReleaseSRWLockShared(&lock);
    if (!target.message || !IsHost(target.window)) return false;
    WPARAM wp = target.id;
    LPARAM lp = event;
    if (target.version == NOTIFYICON_VERSION_4) {
        if (event == WM_LBUTTONDOWN || event == WM_RBUTTONDOWN) return true;
        if (event == WM_LBUTTONUP) event = NIN_SELECT;
        if (event == WM_RBUTTONUP) event = WM_CONTEXTMENU;
        POINT point{};
        GetCursorPos(&point);
        wp = MAKELPARAM(point.x, point.y);
        lp = MAKELPARAM(event, target.id);
    } else if (event == NIN_KEYSELECT || event == NIN_SELECT) {
        lp = WM_LBUTTONDOWN;
    }
    return PostMessageW(target.window, target.message, wp, lp) != FALSE;
}

inline void HookModule(HMODULE module, bool loader = false);

inline HMODULE WINAPI LoadExW(LPCWSTR path, HANDLE file, DWORD flags) {
    auto module = LoadLibraryExW(path, file, flags);
    if (!(flags & DONT_RESOLVE_DLL_REFERENCES)) HookModule(module);
    return module;
}
inline HMODULE WINAPI LoadExA(LPCSTR path, HANDLE file, DWORD flags) {
    auto module = LoadLibraryExA(path, file, flags);
    if (!(flags & DONT_RESOLVE_DLL_REFERENCES)) HookModule(module);
    return module;
}
inline HMODULE WINAPI LoadW(LPCWSTR path) {
    auto module = LoadLibraryW(path);
    HookModule(module);
    return module;
}

inline void PatchThunks(BYTE* base, DWORD names, DWORD addresses, bool loader) {
    if (!names || !addresses) return;
    auto name = reinterpret_cast<IMAGE_THUNK_DATA*>(base + names);
    auto slot = reinterpret_cast<IMAGE_THUNK_DATA*>(base + addresses);
    for (; name->u1.AddressOfData; ++name, ++slot) {
        if (IMAGE_SNAP_BY_ORDINAL(name->u1.Ordinal)) continue;
        auto symbol = reinterpret_cast<IMAGE_IMPORT_BY_NAME*>(base + name->u1.AddressOfData)->Name;
        void* hook = nullptr;
        if (!strcmp(symbol, "Shell_NotifyIconW")) hook = reinterpret_cast<void*>(Notify);
        else if (!strcmp(symbol, "Shell_NotifyIconGetRect")) hook = reinterpret_cast<void*>(GetRect);
        else if (loader && !strcmp(symbol, "LoadLibraryExW")) hook = reinterpret_cast<void*>(LoadExW);
        else if (loader && !strcmp(symbol, "LoadLibraryExA")) hook = reinterpret_cast<void*>(LoadExA);
        else if (loader && !strcmp(symbol, "LoadLibraryW")) hook = reinterpret_cast<void*>(LoadW);
        if (!hook || slot->u1.Function == reinterpret_cast<ULONG_PTR>(hook)) continue;
        DWORD protection{};
        if (!VirtualProtect(&slot->u1.Function, sizeof(void*), PAGE_READWRITE, &protection)) continue;
        InterlockedExchangePointer(reinterpret_cast<void* volatile*>(&slot->u1.Function), hook);
        VirtualProtect(&slot->u1.Function, sizeof(void*), protection, &protection);
        if (hook == reinterpret_cast<void*>(Notify) && !ready.exchange(true))
            if (auto owner = replacement.load()) PostMessageW(owner, ReadyMessage, 0, 0);
    }
}

inline void HookModule(HMODULE module, bool loader) {
    // LoadLibrary can also return tagged handles for resource/data-only images.
    if (!module || (reinterpret_cast<ULONG_PTR>(module) & 3)) return;
    auto base = reinterpret_cast<BYTE*>(module);
    auto dos = reinterpret_cast<IMAGE_DOS_HEADER*>(base);
    if (dos->e_magic != IMAGE_DOS_SIGNATURE) return;
    auto nt = reinterpret_cast<IMAGE_NT_HEADERS*>(base + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE) return;
    AcquireSRWLockExclusive(&importsLock);
    auto imports = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT].VirtualAddress;
    if (imports) {
        auto entry = reinterpret_cast<IMAGE_IMPORT_DESCRIPTOR*>(base + imports);
        for (; entry->Name; ++entry) PatchThunks(base, entry->OriginalFirstThunk, entry->FirstThunk, loader);
    }
    auto delayed = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_DELAY_IMPORT].VirtualAddress;
    if (delayed) {
        auto entry = reinterpret_cast<ImgDelayDescr*>(base + delayed);
        for (; entry->rvaDLLName; ++entry)
            if (entry->grAttrs & dlattrRva) PatchThunks(base, entry->rvaINT, entry->rvaIAT, loader);
    }
    ReleaseSRWLockExclusive(&importsLock);
}

inline void Install() {
    HookModule(GetModuleHandleW(nullptr), true);
    HookModule(GetModuleHandleW(L"chrome.dll"));
}
}
