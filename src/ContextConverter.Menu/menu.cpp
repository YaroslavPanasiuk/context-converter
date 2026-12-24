// The Store version's "Convert" menu. Windows loads this in a process of its own, not in Explorer.
// It lists entries by file type and starts the app. It never opens files, settings or the network.
#include <windows.h>
#include <shobjidl_core.h>
#include <shlwapi.h>
#include <wrl/module.h>
#include <wrl/implements.h>
#include <string>
#include "MenuTable.h"

#pragma comment(lib, "shlwapi")
#pragma comment(lib, "runtimeobject")
#pragma comment(lib, "ole32")
#pragma comment(lib, "user32")

using namespace Microsoft::WRL;

static HMODULE g_module;

static std::wstring AppPath()
{
    std::wstring path(32768, L'\0');
    path.resize(GetModuleFileNameW(g_module, path.data(), static_cast<DWORD>(path.size())));
    return path.substr(0, path.find_last_of(L'\\') + 1) + L"ContextConverter.exe";
}

// Files on a phone, for example, have no normal path. Their name is sent instead, so the app can say so.
static std::wstring PathOf(IShellItem* item)
{
    PWSTR text = nullptr;
    if (FAILED(item->GetDisplayName(SIGDN_FILESYSPATH, &text)) &&
        FAILED(item->GetDisplayName(SIGDN_PARENTRELATIVEPARSING, &text))) return {};
    std::wstring path = text;
    CoTaskMemFree(text);
    return path;
}

// The first item is the file that was clicked.
static const FileType* TypeOf(IShellItemArray* items)
{
    ComPtr<IShellItem> item;
    if (!items || FAILED(items->GetItemAt(0, &item))) return nullptr;
    const std::wstring path = PathOf(item.Get());
    const wchar_t* extension = PathFindExtensionW(path.c_str());
    for (const auto& type : fileTypes)
        if (CompareStringOrdinal(extension, -1, type.extension, -1, TRUE) == CSTR_EQUAL) return &type;
    return nullptr;
}

// All paths in UTF-8, each ended by a zero byte.
static std::string PathsOf(IShellItemArray* items)
{
    std::string all;
    DWORD count = 0;
    if (!items || FAILED(items->GetCount(&count))) return all;
    for (DWORD i = 0; i < count; i++)
    {
        ComPtr<IShellItem> item;
        if (FAILED(items->GetItemAt(i, &item))) continue;
        const std::wstring path = PathOf(item.Get());
        const int size = WideCharToMultiByte(CP_UTF8, 0, path.data(), static_cast<int>(path.size()), nullptr, 0, nullptr, nullptr);
        if (size <= 0) continue;
        const size_t start = all.size();
        all.resize(start + size + 1);
        WideCharToMultiByte(CP_UTF8, 0, path.data(), static_cast<int>(path.size()), all.data() + start, size, nullptr, nullptr);
    }
    return all;
}

static HRESULT LastError() { return HRESULT_FROM_WIN32(GetLastError()); }

// The app gets the paths on its standard input, because a command line is too short for a large selection.
static HRESULT StartApp(const wchar_t* action, const std::string& paths)
{
    const DWORD size = static_cast<DWORD>(paths.size());
    SECURITY_ATTRIBUTES inherit{ sizeof inherit, nullptr, TRUE };
    HANDLE read = nullptr, write = nullptr;
    if (!CreatePipe(&read, &write, &inherit, size)) return LastError(); // room for everything, so writing doesn't wait
    SetHandleInformation(write, HANDLE_FLAG_INHERIT, 0);

    // Hands over this one handle and no others.
    SIZE_T listSize = 0;
    InitializeProcThreadAttributeList(nullptr, 1, 0, &listSize);
    std::string list(listSize, '\0');
    STARTUPINFOEXW start{};
    start.StartupInfo.cb = sizeof start;
    start.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
    start.StartupInfo.hStdInput = read;
    start.lpAttributeList = reinterpret_cast<LPPROC_THREAD_ATTRIBUTE_LIST>(list.data());

    HRESULT result = S_OK;
    PROCESS_INFORMATION process{};
    if (!InitializeProcThreadAttributeList(start.lpAttributeList, 1, 0, &listSize)) result = LastError();
    else
    {
        const std::wstring app = AppPath();
        std::wstring command = L"\"" + app + L"\" --action " + action + L" --files-from-input";
        if (!UpdateProcThreadAttribute(start.lpAttributeList, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST, &read, sizeof read, nullptr, nullptr) ||
            !CreateProcessW(app.c_str(), command.data(), nullptr, nullptr, TRUE, EXTENDED_STARTUPINFO_PRESENT, nullptr, nullptr,
                &start.StartupInfo, &process)) result = LastError();
        DeleteProcThreadAttributeList(start.lpAttributeList);
    }
    CloseHandle(read); // if the app stops early, writing now fails instead of waiting forever
    if (SUCCEEDED(result))
    {
        AllowSetForegroundWindow(process.dwProcessId);
        DWORD written = 0;
        if (!WriteFile(write, paths.data(), size, &written, nullptr)) result = LastError();
        CloseHandle(process.hThread);
        CloseHandle(process.hProcess);
    }
    CloseHandle(write);
    return result;
}

// One entry, or a separator.
class EntryCommand : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IExplorerCommand>
{
    const Row& _row;

public:
    explicit EntryCommand(const Row& row) : _row(row) {}
    IFACEMETHODIMP GetTitle(IShellItemArray*, PWSTR* title) override { return SHStrDupW(_row.title ? _row.title : L"", title); }
    IFACEMETHODIMP GetIcon(IShellItemArray*, PWSTR* icon) override { *icon = nullptr; return E_NOTIMPL; }
    IFACEMETHODIMP GetToolTip(IShellItemArray*, PWSTR* tip) override { *tip = nullptr; return E_NOTIMPL; }
    IFACEMETHODIMP GetCanonicalName(GUID* name) override { *name = GUID_NULL; return S_OK; }
    IFACEMETHODIMP GetState(IShellItemArray*, BOOL, EXPCMDSTATE* state) override { *state = ECS_ENABLED; return S_OK; }
    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) override { *flags = _row.action ? ECF_DEFAULT : ECF_ISSEPARATOR; return S_OK; }
    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** commands) override { *commands = nullptr; return E_NOTIMPL; }
    IFACEMETHODIMP Invoke(IShellItemArray* items, IBindCtx*) override
    {
        const std::string paths = _row.action ? PathsOf(items) : std::string();
        return paths.empty() ? S_OK : StartApp(_row.action, paths);
    }
};

class Entries : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IEnumExplorerCommand>
{
    const FileType* _type;
    size_t _next;

public:
    explicit Entries(const FileType* type, size_t next = 0) : _type(type), _next(next) {}
    IFACEMETHODIMP Next(ULONG wanted, IExplorerCommand** commands, ULONG* fetched) override
    {
        ULONG count = 0;
        for (; count < wanted && _type && _next < _type->count; count++, _next++)
            Make<EntryCommand>(_type->rows[_next]).CopyTo(&commands[count]);
        if (fetched) *fetched = count;
        return count == wanted ? S_OK : S_FALSE;
    }
    IFACEMETHODIMP Skip(ULONG count) override { _next += count; return S_OK; }
    IFACEMETHODIMP Reset() override { _next = 0; return S_OK; }
    IFACEMETHODIMP Clone(IEnumExplorerCommand** copy) override { return Make<Entries>(_type, _next).CopyTo(copy); }
};

// "Convert" itself. Explorer asks for its state with the selected files, and later for its entries without them.
class __declspec(uuid(MENU_CLASS_ID)) ConvertCommand : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IExplorerCommand>
{
    const FileType* _type = nullptr;

public:
    IFACEMETHODIMP GetTitle(IShellItemArray*, PWSTR* title) override { return SHStrDupW(MENU_TITLE, title); }
    IFACEMETHODIMP GetIcon(IShellItemArray*, PWSTR* icon) override { return SHStrDupW((AppPath() + L",0").c_str(), icon); }
    IFACEMETHODIMP GetToolTip(IShellItemArray*, PWSTR* tip) override { *tip = nullptr; return E_NOTIMPL; }
    IFACEMETHODIMP GetCanonicalName(GUID* name) override { *name = __uuidof(ConvertCommand); return S_OK; }
    IFACEMETHODIMP GetState(IShellItemArray* items, BOOL, EXPCMDSTATE* state) override
    {
        _type = TypeOf(items);
        *state = _type ? ECS_ENABLED : ECS_HIDDEN;
        return S_OK;
    }
    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) override { *flags = ECF_HASSUBCOMMANDS; return S_OK; }
    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** commands) override { return Make<Entries>(_type).CopyTo(commands); }
    IFACEMETHODIMP Invoke(IShellItemArray*, IBindCtx*) override { return S_OK; }
};
CoCreatableClass(ConvertCommand);

STDAPI DllGetClassObject(REFCLSID classId, REFIID interfaceId, void** object)
{
    return Module<InProc>::GetModule().GetClassObject(classId, interfaceId, object);
}

STDAPI DllCanUnloadNow() { return Module<InProc>::GetModule().GetObjectCount() == 0 ? S_OK : S_FALSE; }

BOOL WINAPI DllMain(HMODULE module, DWORD reason, void*)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_module = module;
        DisableThreadLibraryCalls(module);
    }
    return TRUE;
}
