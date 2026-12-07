// The build imports WPods' GPL-3.0 Bluetooth KS helper. See DEVELOPMENT.md.
// This executable is separate from the desktop UI and uses stdin/stdout only.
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

int wmain(int argc, wchar_t** argv) try {
    if (argc != 2) return 2;
    winrt::check_hresult(ensure_mta());
    auto en = winrt::create_instance<IMMDeviceEnumerator>(__uuidof(MMDeviceEnumerator));
    std::wstring action = argv[1];
    if (action == L"probe") return probe(en.get());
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
    if (!connect && action != L"disconnect") return 2;
    std::string input;
    if (!std::getline(std::cin, input) || input.size() != 12 ||
        input.find_first_not_of("0123456789abcdefABCDEF") != std::string::npos) return 2;
    auto address = std::stoull(input, nullptr, 16);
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
