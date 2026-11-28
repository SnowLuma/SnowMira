#include "Launch.h"
#include <vector>

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR, int) {
    HANDLE input = GetStdHandle(STD_INPUT_HANDLE);
    HANDLE output = GetStdHandle(STD_OUTPUT_HANDLE);

    std::vector<BYTE> raw;
    BYTE chunk[4096];
    DWORD read{};
    while (ReadFile(input, chunk, sizeof(chunk), &read, nullptr) && read > 0)
        raw.insert(raw.end(), chunk, chunk + read);

    std::vector<std::wstring> fields;
    if (raw.size() >= sizeof(wchar_t) && !(raw.size() % sizeof(wchar_t))) {
        std::wstring text(reinterpret_cast<const wchar_t*>(raw.data()), raw.size() / sizeof(wchar_t));
        for (size_t offset = 0; offset < text.size();) {
            auto end = text.find(L'\0', offset);
            if (end == std::wstring::npos) break;
            fields.emplace_back(text.substr(offset, end - offset));
            offset = end + 1;
        }
    }

    DWORD result[2]{ERROR_INVALID_PARAMETER, 0};
    if (fields.size() == 10) {
        result[0] = LaunchClient({
            fields[0], fields[1], fields[2], fields[3], fields[4],
            fields[5], fields[6], fields[7], fields[8], fields[9]
        }, result[1]);
    }

    DWORD written{};
    WriteFile(output, result, sizeof(result), &written, nullptr);
    return static_cast<int>(result[0]);
}
