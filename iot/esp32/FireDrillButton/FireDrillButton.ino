#include <WiFi.h>
#include <HTTPClient.h>
#include <ArduinoJson.h>
#include "secrets.h"

// L3 IoT button firmware for ESP32-C3.
// Wire a normally-open momentary push button between BUTTON_PIN and GND.
#ifndef BUTTON_PIN
#define BUTTON_PIN 4
#endif

static const unsigned long DEBOUNCE_MS = 45;
static const unsigned long HEARTBEAT_MS = 30000;
static const unsigned long WIFI_RETRY_MS = 5000;

String bootId;
unsigned long seqNo = 0;
unsigned long lastHeartbeat = 0;
unsigned long lastWifiAttempt = 0;
unsigned long lastEdge = 0;
bool previousButton = HIGH;

String endpoint(const String &path) {
  return String(SERVER_URL) + path;
}

bool postJson(const String &path, JsonDocument &doc) {
  if (WiFi.status() != WL_CONNECTED) return false;
  HTTPClient http;
  http.begin(endpoint(path));
  http.addHeader("Content-Type", "application/json");
  http.addHeader("X-Button-Token", BUTTON_TOKEN);
  String payload;
  serializeJson(doc, payload);
  int code = http.POST(payload);
  http.end();
  return code >= 200 && code < 300;
}

void connectWifi() {
  if (WiFi.status() == WL_CONNECTED || millis() - lastWifiAttempt < WIFI_RETRY_MS) return;
  lastWifiAttempt = millis();
  WiFi.mode(WIFI_STA);
  WiFi.begin(WIFI_SSID, WIFI_PASSWORD);
}

void sendHeartbeat() {
  JsonDocument doc;
  doc["boot_id"] = bootId;
  doc["seq"] = seqNo;
  doc["battery_mv"] = nullptr;
  doc["rssi"] = WiFi.RSSI();
  postJson("/iot/buttons/" + String(BUTTON_ID) + "/heartbeat", doc);
}

void sendPress() {
  JsonDocument doc;
  doc["boot_id"] = bootId;
  doc["seq"] = ++seqNo;
  doc["age_ms"] = 0;
  doc["prev_rtt_ms"] = nullptr;
  doc["press_id"] = bootId + "-" + String(seqNo);
  postJson("/iot/buttons/" + String(BUTTON_ID) + "/press", doc);
}

void setup() {
  pinMode(BUTTON_PIN, INPUT_PULLUP);
  bootId = WiFi.macAddress() + "-" + String(millis(), HEX);
  connectWifi();
}

void loop() {
  connectWifi();
  if (WiFi.status() == WL_CONNECTED && millis() - lastHeartbeat >= HEARTBEAT_MS) {
    lastHeartbeat = millis();
    sendHeartbeat();
  }

  bool currentButton = digitalRead(BUTTON_PIN);
  if (currentButton != previousButton && millis() - lastEdge >= DEBOUNCE_MS) {
    lastEdge = millis();
    previousButton = currentButton;
    if (currentButton == LOW) sendPress();
  }
  delay(5);
}
