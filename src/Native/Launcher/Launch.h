#pragma once
#include <windows.h>
#include <string>

struct LaunchOptions {
    std::wstring executable;
    std::wstring workspace;
    std::wstring desktop;
    std::wstring home;
    std::wstring profileId;
    std::wstring profileName;
    std::wstring iconPath;
    std::wstring labels;
    std::wstring variable;
    std::wstring key;
};

DWORD LaunchClient(const LaunchOptions& options, DWORD& pid);
