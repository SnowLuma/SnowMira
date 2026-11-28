#pragma once
#include "Launch.h"
#include <filesystem>

DWORD LaunchEnvironment(const std::filesystem::path& root, DWORD& pid);
