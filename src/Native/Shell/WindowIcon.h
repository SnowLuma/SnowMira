#pragma once
#include <windows.h>
#include <shobjidl.h>
#include <shellapi.h>
#include <propkey.h>
#include <propvarutil.h>
#include <wrl/client.h>
#include <string>

// Save both the original HWND icons and taskbar grouping before decorating an external window.
class WindowIcon {
    HWND owner_{};
    DWORD pid_{};
    DWORD_PTR small_{}, large_{};
    PROPVARIANT resource_{}, appId_{};
    bool stored_{};
    static DWORD_PTR IconMessage(HWND hwnd, UINT msg, WPARAM size, LPARAM icon = 0) {
        DWORD_PTR result{};
        SendMessageTimeout(hwnd, msg, size, icon, SMTO_ABORTIFHUNG | SMTO_BLOCK, 100, &result);
        return result;
    }
    static void Write(IPropertyStore* store, REFPROPERTYKEY key, const std::wstring& value) {
        PROPVARIANT v{};
        if (SUCCEEDED(InitPropVariantFromString(value.c_str(), &v))) store->SetValue(key, v);
        PropVariantClear(&v);
    }
public:
    void Reset() {
        DWORD pid{};
        if (owner_ && GetWindowThreadProcessId(owner_, &pid) && pid == pid_) {
            Microsoft::WRL::ComPtr<IPropertyStore> store;
            if (stored_ && SUCCEEDED(SHGetPropertyStoreForWindow(owner_, IID_PPV_ARGS(&store)))) {
                store->SetValue(PKEY_AppUserModel_RelaunchIconResource, resource_);
                store->SetValue(PKEY_AppUserModel_ID, appId_);
                store->Commit();
            }
            IconMessage(owner_, WM_SETICON, ICON_SMALL, small_);
            IconMessage(owner_, WM_SETICON, ICON_BIG, large_);
        }
        PropVariantClear(&resource_); PropVariantClear(&appId_);
        owner_ = nullptr; stored_ = false;
    }
    void Apply(HWND hwnd, const std::wstring& id, const std::wstring& path, HICON smallIcon, HICON largeIcon) {
        if (!hwnd) return;
        if (hwnd != owner_) {
            Reset();
            owner_ = hwnd; GetWindowThreadProcessId(hwnd, &pid_);
            small_ = IconMessage(hwnd, WM_GETICON, ICON_SMALL);
            large_ = IconMessage(hwnd, WM_GETICON, ICON_BIG);
        }
        IconMessage(hwnd, WM_SETICON, ICON_SMALL, reinterpret_cast<LPARAM>(smallIcon));
        IconMessage(hwnd, WM_SETICON, ICON_BIG, reinterpret_cast<LPARAM>(largeIcon));
        Microsoft::WRL::ComPtr<IPropertyStore> store;
        if (FAILED(SHGetPropertyStoreForWindow(hwnd, IID_PPV_ARGS(&store)))) return;
        if (!stored_) {
            store->GetValue(PKEY_AppUserModel_RelaunchIconResource, &resource_);
            store->GetValue(PKEY_AppUserModel_ID, &appId_);
            stored_ = true;
        }
        if (!path.empty())
            Write(store.Get(), PKEY_AppUserModel_RelaunchIconResource, path + L",0");
        else if (stored_)
            store->SetValue(PKEY_AppUserModel_RelaunchIconResource, resource_);
        Write(store.Get(), PKEY_AppUserModel_ID, L"SnowMira.Environment." + id);
        store->Commit();
    }
    ~WindowIcon() { Reset(); }
};
