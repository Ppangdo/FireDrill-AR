#include <Arduino.h>
#include <ArduinoJson.h>
#include <nvs.h>

template<typename T>
bool readValue(JsonVariantConst v, T &target) {
    if (v.isNull()) return true;
    if (!v.is<T>()) return false;
    target = v.as<T>();
    return true;
}
template<size_t N>
bool readTable(JsonVariantConst v, uint32_t (&a)[N]) {
    if (v.isNull()) return true;
    if (v.size()!=N) return false;
    for (size_t i=0;i<N;++i)
        if (!v[i].is<uint32_t>() || !readValue(v[i],a[i])) return false;
    return true;
}
template<size_t N>
bool readTable(JsonVariantConst v, uint32_t (&a)[N][2]) {
    if (v.isNull()) return true;
    if (v.size()!=N) return false;
    for (size_t i=0;i<N;++i)
        if (v[i].isNull() || !readTable(v[i],a[i]) || a[i][1]>100 ||
            (i && (a[i][0]<=a[i-1][0] || a[i][1]<a[i-1][1]))) return false;
    return true;
}
#define BUTTON_OVERRIDES
#include "config.h"
#include "led.h"
#include "battery.h"
#include "net.h"
#include <WiFi.h>

namespace button {
Preferences nvs;
JsonDocument cfg;
Defaults d;
uint64_t boot = 0;
static bool saved = false;
static Time lastCommand;
static String line;
static bool overflow = false;

static bool valid(Defaults &values) {
    String id = setting("button_id");
    if (!id.startsWith("btn_") || id.length()<=4) return false;
    for (size_t i=4;i<id.length();++i) {
        char c = id[i];
        if (!(c=='_' || (c>='a' && c<='z') || (c>='0' && c<='9'))) return false;
    }
    if (!*setting("token") || !*setting("wifi_ssid") ||
        !String(setting("server_url")).startsWith("http://")) return false;
    if (*setting("static_ip")) {
        IPAddress ip;
        for (auto k : {"static_ip","gateway","netmask"})
            if (!ip.fromString(setting(k))) return false;
    }
    return !cfg.overflowed() && overrides(cfg,values) &&
        values.press_queue_max && values.press_queue_max <= Defaults{}.press_queue_max &&
        values.input_stack >= Defaults{}.input_stack && values.net_stack >= Defaults{}.net_stack &&
        values.battery_critical_pct <= values.battery_low_pct && values.battery_low_pct<=100 &&
        values.fast_ms && values.slow_ms && values.heartbeat_s && values.max_hold_ms &&
        values.led_brightness_pct<=100 && values.http_timeout_ms<=UINT16_MAX &&
        values.http_timeout_ms && values.battery_divider>0 && values.battery_critical_samples;
}

bool beginConfig() {
    if (!nvs.begin("button",false)) return false;
    nvs_handle_t h;
    if (nvs_open("button",NVS_READWRITE,&h)!=ESP_OK) return false;
    uint64_t old = 0;
    esp_err_t rc = nvs_get_u64(h,"boot",&old);
    bool fresh = rc==ESP_ERR_NVS_NOT_FOUND && !nvs.isKey("settings");
    bool ok = (fresh || rc==ESP_OK) && old<INT64_MAX &&
        nvs_set_u64(h,"boot",old+1)==ESP_OK && nvs_commit(h)==ESP_OK;
    nvs_close(h);
    if (!ok || nvs.getULong64("boot",0)!=old+1) return false;
    boot = old+1;
    Defaults loaded;
    saved = !deserializeJson(cfg,nvs.getString("settings","{}")) && valid(loaded);
    if (saved) d = loaded;
    else cfg.clear();
    return saved;
}

static bool commandReady() {
    while (Serial.available()) {
        char c = Serial.read();
        if (c=='\r') continue;
        if (c=='\n') {
            if (overflow) line = "";
            overflow = false;
            return true;
        }
        if (line.length()>=d.serial_limit || !c) overflow = true;
        else line += c;
    }
    return false;
}

static void reboot() {
    Serial.println("ok");
    Serial.flush();
    ESP.restart();
}

void checkSerial() {
    if (!commandReady()) return;
    if (line=="setup") {
        line = "";
        xQueueReset(lights);
        signalLed(Pattern::Setup);
        // Not "until the queue is empty": a Wi-Fi event may add a message nobody reads any more.
        while (!inputStopped) pausePoll();
        WiFi.disconnect(true);
        setupMode();
    }
    line = "";
    Serial.println("err mode");
}

static bool setField(const String &key, const String &value) {
    for (auto k : {"button_id","token","server_url","wifi_ssid","wifi_pass",
                   "static_ip","gateway","netmask"}) {
        if (key==k) {
            cfg[key] = value;
            return !cfg.overflowed();
        }
    }
    if (!knownOverride(key.c_str())) return false;
    JsonDocument v;
    if (deserializeJson(v,value) || v.isNull()) return false;
    cfg[key] = v.as<JsonVariantConst>();
    return !cfg.overflowed();
}

void setupMode() {
    lastCommand = nowMs();
    Serial.setTxTimeoutMs(d.serial_reply_ms);
    Serial.println("ok");
    for (;;) {
        render(Pattern::Setup, nowMs());
        if (saved && nowMs()-lastCommand >= d.setup_timeout_s*1000ULL) reboot();
        if (!commandReady()) { pausePoll(); continue; }
        lastCommand = nowMs();
        String cmd = line;
        line = "";
        if (cmd=="reboot") reboot();
        if (cmd=="info") {
            Serial.println(infoLine(setting("button_id"),boot,setting("server_url"),
                                    setting("wifi_ssid"),battery(),setting("token")).c_str());
            continue;
        }
        bool ok = cmd=="setup";
        if (cmd.startsWith("set ")) {
            int split = cmd.indexOf(' ',4);
            ok = split>4 && setField(cmd.substring(4,split),cmd.substring(split+1));
        }
        Defaults values;
        if (cmd=="save" && boot && valid(values)) {
            String data;
            serializeJson(cfg,data);
            ok = data.length() && nvs.putString("settings",data)==data.length() &&
                 nvs.getString("settings","")==data;
            if (ok) saved = true;
        }
        if (cmd=="test" && boot && valid(values)) {
            testConnection();
            continue;
        }
        Serial.println(ok ? "ok" : "err config");
    }
}
}
