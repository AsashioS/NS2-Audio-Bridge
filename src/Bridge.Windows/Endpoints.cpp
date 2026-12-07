// The build imports WPods' GPL-3.0 Bluetooth KS helper. See DEVELOPMENT.md.
// This executable is separate from the desktop UI and uses stdin/stdout only.
#define WINRT_NO_SOURCE_LOCATION
#include <windows.h>
#include <cfgmgr32.h>
#include <mmdeviceapi.h>
#include <ks.h>
#include <ksmedia.h>
#include <devicetopology.h>
#include <initguid.h>
#include <devpkey.h>
#include <functiondiscoverykeys_devpkey.h>
#include <bluetoothapis.h>
#include <winrt/Windows.Foundation.h>
#include <algorithm>
#include <string>
#include <vector>
#include <iostream>
#include "wp-bt.inc"

static bool belongs(IMMDevice* endpoint, const GUID& id) {
    winrt::com_ptr<IPropertyStore> store;
    if (FAILED(endpoint->OpenPropertyStore(STGM_READ, store.put()))) return false;
    PROPVARIANT value{};
    bool same = SUCCEEDED(store->GetValue(PKEY_Device_ContainerId, &value)) &&
        value.vt == VT_CLSID && *value.puuid == id;
    PropVariantClear(&value);
    return same;
}

static int activeCount(IMMDeviceEnumerator* en, const GUID& id, EDataFlow flow) {
    winrt::com_ptr<IMMDeviceCollection> endpoints;
    winrt::check_hresult(en->EnumAudioEndpoints(flow, DEVICE_STATE_ACTIVE, endpoints.put()));
    UINT count = 0;
    winrt::check_hresult(endpoints->GetCount(&count));
    int found = 0;
    for (UINT i = 0; i < count; i++) {
        winrt::com_ptr<IMMDevice> dev;
        if (SUCCEEDED(endpoints->Item(i, dev.put())) && belongs(dev.get(), id)) ++found;
    }
    return found;
}

static int probe(IMMDeviceEnumerator* en) {
    BLUETOOTH_DEVICE_SEARCH_PARAMS search{};
    search.dwSize = sizeof search;
    search.fReturnAuthenticated = TRUE;
    BLUETOOTH_DEVICE_INFO device{};
    device.dwSize = sizeof device;
    auto it = BluetoothFindFirstDevice(&search, &device);
    if (!it) return 3;
    uint64_t console = 0;
    std::vector<uint64_t> outputs;
    do {
        if (!device.fAuthenticated || !device.fRemembered) continue;
        auto address = device.Address.ullLong;
        if (wcscmp(device.szName, L"Nintendo Switch 2") == 0) {
            if (console && console != address) { BluetoothFindDeviceClose(it); return 4; }
            console = address;
            continue;
        }
        GUID id{};
        if (device.fConnected && find_container_id(address, id) && activeCount(en, id, eRender)
            && !find_bt_audio_filters(en, address, false).empty()) outputs.push_back(address);
    } while (BluetoothFindNextDevice(it, &device));
    BluetoothFindDeviceClose(it);
    if (!console) return 3;
    // This private pipe is consumed by the parent only. No persistent device list.
    printf("%012llX\n", console);
    for (auto output : outputs) printf("%012llX\n", output);
    return 0;
}

// Read only the local classic device cache while the console tries to connect.
// The user explicitly requests pairing in a separate step.
static int findConsole() {
    for (int poll = 0; poll < 150; ++poll) {
        BLUETOOTH_DEVICE_SEARCH_PARAMS search{};
        search.dwSize = sizeof search;
        search.fReturnRemembered = search.fReturnUnknown = TRUE;
        search.fReturnConnected = search.fReturnAuthenticated = TRUE;
        BLUETOOTH_DEVICE_INFO device{};
        device.dwSize = sizeof device;
        uint64_t candidate = 0;
        auto it = BluetoothFindFirstDevice(&search, &device);
        if (it) {
            do {
                if (wcscmp(device.szName, L"Nintendo Switch 2") != 0) continue;
                if (candidate && candidate != device.Address.ullLong) {
                    BluetoothFindDeviceClose(it);
                    return 4;
                }
                candidate = device.Address.ullLong;
            } while (BluetoothFindNextDevice(it, &device));
            BluetoothFindDeviceClose(it);
        }
        if (candidate) { printf("%012llX\n", candidate); return 0; }
        Sleep(300);
    }
    return 3;
}

static int configure(uint64_t address, bool pair) {
    BLUETOOTH_DEVICE_INFO device{};
    device.dwSize = sizeof device;
    device.Address.ullLong = address;
    if (BluetoothGetDeviceInfo(nullptr, &device) != ERROR_SUCCESS ||
        wcscmp(device.szName, L"Nintendo Switch 2") != 0) return 5;
    if (pair) {
        if (device.fRemembered && device.fAuthenticated) return 0;
        // General Bonding. Windows owns the confirmation dialog.
        DWORD rc = BluetoothAuthenticateDeviceEx(nullptr, nullptr, &device, nullptr,
            static_cast<AUTHENTICATION_REQUIREMENTS>(0x04));
        if (rc != ERROR_SUCCESS && rc != ERROR_NO_MORE_ITEMS) return 8;
        return BluetoothGetDeviceInfo(nullptr, &device) == ERROR_SUCCESS &&
            device.fRemembered && device.fAuthenticated ? 0 : 8;
    }
    if (!device.fAuthenticated || !device.fRemembered || device.fConnected) return 5;
    const GUID audioSource = {0x110a, 0, 0x1000, {0x80,0,0,0x80,0x5f,0x9b,0x34,0xfb}};
    return BluetoothSetServiceState(nullptr, &device, &audioSource, BLUETOOTH_SERVICE_ENABLE)
        == ERROR_SUCCESS ? 0 : 9;
}

// Query present PnP nodes directly. The private pipe replaces repeated WMI
// round trips and is consumed only by the local PowerShell supervisor.
static std::wstring property(DEVINST node, const DEVPROPKEY& key) {
    wchar_t buffer[1024]{};
    DEVPROPTYPE type{};
    ULONG size = sizeof buffer;
    if (CM_Get_DevNode_PropertyW(node, &key, &type, reinterpret_cast<BYTE*>(buffer), &size, 0)
        != CR_SUCCESS || type != DEVPROP_TYPE_STRING) return {};
    return buffer;
}

static int inventory() {
    for (auto enumerator : { L"USB", L"BTHENUM" }) {
        constexpr ULONG flags = CM_GETIDLIST_FILTER_ENUMERATOR | CM_GETIDLIST_FILTER_PRESENT;
        std::vector<wchar_t> devices;
        CONFIGRET result;
        do {
            ULONG count = 0;
            if (CM_Get_Device_ID_List_SizeW(&count, enumerator, flags) != CR_SUCCESS) return 10;
            devices.resize(count);
            result = CM_Get_Device_ID_ListW(enumerator, devices.data(), count, flags);
        } while (result == CR_BUFFER_SMALL);
        if (result != CR_SUCCESS) return 10;
        for (wchar_t* id = devices.data(); *id; id += wcslen(id) + 1) {
            DEVINST node{}, parent{};
            ULONG status = 0, problem = 0;
            if (CM_Locate_DevNodeW(&node, id, CM_LOCATE_DEVNODE_NORMAL) != CR_SUCCESS ||
                CM_Get_DevNode_Status(&status, &problem, node, 0) != CR_SUCCESS) continue;
            const auto service = property(node, DEVPKEY_Device_Service);
            bool usb = _wcsicmp(enumerator, L"USB") == 0;
            if (!usb && _wcsnicmp(id,L"BTHENUM\\DEV_",12) != 0 &&
                _wcsicmp(service.c_str(),L"BthA2dp") && _wcsicmp(service.c_str(),L"HidBth")) continue;
            wchar_t owner[MAX_DEVICE_ID_LEN]{};
            if (usb && CM_Get_Parent(&parent, node, 0) == CR_SUCCESS)
                CM_Get_Device_IDW(parent, owner, MAX_DEVICE_ID_LEN, 0);
            const auto location = usb ? property(node, DEVPKEY_Device_LocationInfo) : L"";
            const auto provider = usb ? property(node, DEVPKEY_Device_DriverProvider) : L"";
            const bool vendor = _wcsnicmp(provider.c_str(), L"MediaTek", 8) == 0;
            const bool healthy = !(status & DN_HAS_PROBLEM) && problem == 0;
            wprintf(L"%ls|%ls|%lu|%ls|%ls|%d|%d\n", id, service.c_str(), problem, owner,
                location.c_str(), vendor, healthy);
        }
    }
    return 0;
}

int wmain(int argc, wchar_t** argv) try {
    if (argc != 2) return 2;
    winrt::check_hresult(ensure_mta());
    auto en = winrt::create_instance<IMMDeviceEnumerator>(__uuidof(MMDeviceEnumerator));
    std::wstring action = argv[1];
    if ((action == L"inventory" || action == L"find" || action == L"probe") &&
        GetFileType(GetStdHandle(STD_OUTPUT_HANDLE)) != FILE_TYPE_PIPE) return 2;
    if (action == L"inventory") return inventory();
    if (action == L"probe") return probe(en.get());
    if (action == L"find") return findConsole();
    if (action == L"output") {
        winrt::com_ptr<IMMDevice> output;
        winrt::check_hresult(en->GetDefaultAudioEndpoint(eRender, eMultimedia, output.put()));
        winrt::com_ptr<IPropertyStore> store;
        winrt::check_hresult(output->OpenPropertyStore(STGM_READ, store.put()));
        PROPVARIANT value{};
        winrt::check_hresult(store->GetValue(PKEY_Device_FriendlyName, &value));
        if (value.vt == VT_LPWSTR) {
            char title[2048]{};
            WideCharToMultiByte(CP_UTF8, 0, value.pwszVal, -1, title, sizeof title, nullptr, nullptr);
            puts(title);
        }
        PropVariantClear(&value);
        return 0;
    }
    bool connect = action == L"connect";
    if (!connect && action != L"disconnect" && action != L"pair" && action != L"source") return 2;
    std::string input;
    if (!std::getline(std::cin, input) || input.size() != 12 ||
        input.find_first_not_of("0123456789abcdefABCDEF") != std::string::npos) return 2;
    auto address = std::stoull(input, nullptr, 16);
    if (action == L"pair" || action == L"source") return configure(address, action == L"pair");
    GUID id{};
    if (!find_container_id(address, id)) return 5;
    for (int i = 0; i < 60; ++i) {
        BLUETOOTH_DEVICE_INFO info{};
        info.dwSize = sizeof info;
        info.Address.ullLong = address;
        if (BluetoothGetDeviceInfo(nullptr, &info) || !info.fRemembered || !info.fAuthenticated) return 5;
        int active = activeCount(en.get(), id, connect ? eRender : eAll);
        if (connect ? (info.fConnected && active) : (!info.fConnected && !active)) return 0;
        if (i == 0 || i == 32)
            send_oneshot(address, connect ? KSPROPERTY_ONESHOT_RECONNECT : KSPROPERTY_ONESHOT_DISCONNECT, false);
        Sleep(250);
    }
    return 6;
} catch (...) { return 7; }
