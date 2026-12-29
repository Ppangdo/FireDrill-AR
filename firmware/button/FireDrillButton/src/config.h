#pragma once
#include "board.h"
#include <ArduinoJson.h>
#include <Preferences.h>

namespace button {
extern Preferences nvs;
extern JsonDocument cfg;
extern uint64_t boot;
inline const char *setting(const char *key) { return cfg[key] | ""; }
bool beginConfig();
void setupMode();
void checkSerial();
}
