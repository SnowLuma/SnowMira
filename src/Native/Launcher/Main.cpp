#include "Environment.h"
#include <shellapi.h>
#include <winrt/base.h>

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR, int) {
    winrt::init_apartment(winrt::apartment_type::multi_threaded);
    int count{};
    auto args = CommandLineToArgvW(GetCommandLineW(), &count);
    bool report = count == 4 && !wcscmp(args[3], L"--report");
    DWORD result[2]{ERROR_INVALID_PARAMETER, 0};
    std::wstring message;
    try {
        if ((count != 3 && !report) || wcscmp(args[1], L"--environment"))
            throw winrt::hresult_error(E_INVALIDARG, L"用法：SnowMiraLauncher.exe --environment 环境目录");
        result[0] = LaunchEnvironment(std::filesystem::path(args[2]).lexically_normal(), result[1]);
    } catch (const winrt::hresult_error& error) {
        result[0] = static_cast<DWORD>(error.code().value);
        message = error.message();
    } catch (const std::exception&) {
        result[0] = ERROR_INVALID_DATA;
        message = L"无法读取或启动环境，请检查环境目录、snowmira.json 和文件权限。";
    }
    LocalFree(args);
    if (report) {
        DWORD written{};
        WriteFile(GetStdHandle(STD_OUTPUT_HANDLE), result, sizeof(result), &written, nullptr);
        auto text = winrt::to_string(message);
        WriteFile(GetStdHandle(STD_ERROR_HANDLE), text.data(), static_cast<DWORD>(text.size()), &written, nullptr);
    } else if (result[0]) {
        if (message.empty()) message = L"无法启动 Codex，Windows 错误码：" + std::to_wstring(result[0]);
        MessageBoxW(nullptr, message.c_str(), L"SnowMira", MB_OK | MB_ICONERROR);
    }
    return static_cast<int>(result[0]);
}
