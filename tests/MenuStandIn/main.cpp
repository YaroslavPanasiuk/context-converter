// Takes the app's place in the menu tests. It writes down how it was started and shows no window.
#include <windows.h>
#include <appmodel.h>
#include <string>

static void Save(const std::wstring& path, const void* data, size_t size)
{
    HANDLE file = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, 0, nullptr);
    DWORD written;
    WriteFile(file, data, static_cast<DWORD>(size), &written, nullptr);
    CloseHandle(file);
}

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR, int)
{
    wchar_t folder[1024]{}, family[256]{};
    UINT32 length = 256;
    const bool packaged = GetCurrentPackageFamilyName(&length, family) == ERROR_SUCCESS;
    if (!GetEnvironmentVariableW(L"CC_MENU_TEST_OUT", folder, 1024))
    {
        if (!packaged) return 1;
        const std::wstring place = L"%LOCALAPPDATA%\\Packages\\" + std::wstring(family) + L"\\LocalState";
        ExpandEnvironmentStringsW(place.c_str(), folder, 1024);
    }
    std::string input;
    char part[65536];
    for (DWORD read; ReadFile(GetStdHandle(STD_INPUT_HANDLE), part, sizeof part, &read, nullptr) && read;) input.append(part, read);

    const std::wstring out = std::wstring(folder) + L"\\", command = GetCommandLineW();
    Save(out + L"command.txt", command.data(), command.size() * sizeof(wchar_t));
    Save(out + L"family.txt", family, wcslen(family) * sizeof(wchar_t));
    Save(out + L"input.tmp", input.data(), input.size());
    MoveFileExW((out + L"input.tmp").c_str(), (out + L"input.bin").c_str(), MOVEFILE_REPLACE_EXISTING); // last: everything is there
    return 0;
}
