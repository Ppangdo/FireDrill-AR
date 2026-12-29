#include "net.h"
#include "config.h"
#include "battery.h"
#include <HTTPClient.h>
#include <WiFi.h>
#include <esp_system.h>

namespace button {
static Time nextBeat, interval, lastRtt;
static bool haveRtt = false, firstBeat = true;

static void connectWifi(bool cached) {
    WiFi.mode(WIFI_STA);
    WiFi.setAutoReconnect(false);
    WiFi.setSleep(true);
    if (*setting("static_ip")) {
        IPAddress ip, gateway, mask;
        ip.fromString(setting("static_ip"));
        gateway.fromString(setting("gateway"));
        mask.fromString(setting("netmask"));
        WiFi.config(ip,gateway,mask);
    }
    uint8_t mac[6];
    if (cached && nvs.getBytesLength("bssid")==sizeof(mac) &&
        nvs.getBytes("bssid",mac,sizeof(mac))==sizeof(mac)) {
        WiFi.begin(setting("wifi_ssid"),setting("wifi_pass"),nvs.getInt("channel"),mac);
    } else WiFi.begin(setting("wifi_ssid"),setting("wifi_pass"));
}

static Result sendRequest(const Press *p, int &status) {
    JsonDocument doc;
    doc["schema_version"] = 1;
    doc["fw"] = FW;
    doc["boot"] = boot;
    int pct = battery();
    if (pct<0) doc["battery_pct"] = nullptr;
    else doc["battery_pct"] = pct;
    String url = String(setting("server_url"))+"/buttons/"+setting("button_id")+
                 (p ? "/press" : "/heartbeat");
    WiFiClient client;
    HTTPClient http;
    http.setConnectTimeout(d.http_timeout_ms);
    http.setTimeout(d.http_timeout_ms);
    status = -1;
    if (!http.begin(client,url)) return Result::Retry;
    http.addHeader("Content-Type","application/json");
    http.addHeader("X-Button-Token",setting("token"));
    Time before = nowMs();
    if (p) {
        doc["seq"] = p->seq;
        doc["held_ms"] = p->held;
        if (p->age(before)>d.max_press_age_ms) { http.end(); return Result::Retry; }
        doc["age_ms"] = p->age(before);
        if (haveRtt) doc["prev_rtt_ms"] = lastRtt;
    } else {
        doc["uptime_s"] = before/1000;
        doc["rssi"] = WiFi.RSSI();
        if (firstBeat) {
            Serial.printf("%llu heartbeat reset %d\n", (unsigned long long)before, int(esp_reset_reason()));
            firstBeat = false;
        }
    }
    String body;
    serializeJson(doc,body);
    status = http.POST(body);
    String reply;
    if (status>0) {
        reply = http.getString();
        lastRtt = nowMs()-before;
        haveRtt = true;
    }
    http.end();
    Time end = nowMs();
    bool decoded = status>0 && !deserializeJson(doc,reply);
    bool readable = decoded && (p ? doc["accepted"].is<bool>() : doc["ok"].is<bool>());
    Result result = classify(status,readable);
    if (result==Result::Reject) {
        signalLed(Pattern::Error);
        Serial.printf("%llu config error %s\n",(unsigned long long)end,
                      decoded ? (doc["error"]["code"] | "invalid") : "invalid");
    } else if (result==Result::Success && p) {
        signalLed(Pattern::Accepted);
        Serial.printf("%llu press response id=%s accepted=%d routed=%d reason=%s elapsed_ms=%llu\n",
            (unsigned long long)end,doc["press_id"] | "-",doc["accepted"].as<bool>(),
            doc["routed"].as<bool>(),doc["reason"] | "-", (unsigned long long)p->age(end));
    } else if (result==Result::Success && doc["ok"].as<bool>()) {
        double seconds = doc["heartbeat_s"] | 0.0;
        if (seconds>0) interval = uint64_t(seconds*1000+0.5);
        if (doc["stay_awake"].is<bool>())
            signalLed(doc["stay_awake"].as<bool>() ? Pattern::Awake : Pattern::Idle);
    }
    return result;
}

void testConnection() {
    connectWifi(false);
    Time start = nowMs();
    while (!WiFi.isConnected() && nowMs()-start < d.wifi_connect_timeout_s*1000ULL) pausePoll();
    if (WiFi.isConnected()) {
        int status;
        start = nowMs();
        auto result = sendRequest(nullptr,status);
        if (result==Result::Success || status>=400)
            Serial.printf("ok %d %d %llu\n",status,int(WiFi.RSSI()),(unsigned long long)(nowMs()-start));
        else Serial.println("err heartbeat");
    } else Serial.println("err wifi");
    WiFi.disconnect(true);
}

void netTask(void *) {
    WiFi.onEvent([](WiFiEvent_t, WiFiEventInfo_t info) {
        auto reason = info.wifi_sta_disconnected.reason;
        if (reason==WIFI_REASON_AUTH_FAIL || reason==WIFI_REASON_4WAY_HANDSHAKE_TIMEOUT ||
            reason==WIFI_REASON_HANDSHAKE_TIMEOUT) signalLed(Pattern::Error);
    },ARDUINO_EVENT_WIFI_STA_DISCONNECTED);
    interval = d.heartbeat_s*1000ULL;
    Retry retry;
    bool online = false;
    Time attempt = nowMs();
    connectWifi(true);
    for (;;) {
        checkSerial();
        bool connected = WiFi.isConnected();
        if (connected!=online) {
            online = connected;
            if (online) {
                signalLed(Pattern::Connected);
                nvs.putBytes("bssid",WiFi.BSSID(),6);
                nvs.putInt("channel",WiFi.channel());
                nextBeat = 0;
            } else {
                signalLed(Pattern::Connecting);
                attempt = nowMs();
                connectWifi(true);
            }
        }
        if (!online && nowMs()-attempt >= d.wifi_connect_timeout_s*1000ULL) {
            WiFi.disconnect();
            connectWifi(false);
            attempt = nowMs();
        }
        Press p;
        xSemaphoreTake(guard,portMAX_DELAY);
        bool queued = pending->front(p);
        xSemaphoreGive(guard);
        Time now = nowMs();
        int status;
        if (queued) {
            bool remove = retry.expired(p,now,d);
            if (remove) {
                signalLed(Pattern::Lost);
                Serial.printf("%llu press expired %llu\n",(unsigned long long)now,
                              (unsigned long long)p.seq);
            }
            else if (online && now>=retry.due) {
                remove = sendRequest(&p,status)!=Result::Retry;
                if (!remove) retry.fail(nowMs(),d);
            }
            if (remove) {
                xSemaphoreTake(guard,portMAX_DELAY);
                pending->pop();
                xSemaphoreGive(guard);
                retry = {};
            }
        } else if (online && now>=nextBeat) {
            sendRequest(nullptr,status);
            nextBeat = nowMs()+interval;
        }
        pausePoll();
    }
}
}
