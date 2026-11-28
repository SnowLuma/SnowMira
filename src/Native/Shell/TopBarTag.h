#pragma once
#include <string>
#include <windows.h>

class TopBarTag {
public:
    void Apply(HWND mainWindow, const std::wstring& profileName, bool enabled);
    void Reset();
};
