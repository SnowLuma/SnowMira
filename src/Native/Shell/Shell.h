#pragma once
#include <windows.h>

// Message payload prefix sent via WM_COPYDATA from SnowMira.exe to update live shell state.
constexpr ULONG_PTR SnowMiraUpdateTag = 0x534D5550; // "SMUP"
