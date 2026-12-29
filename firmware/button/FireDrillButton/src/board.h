#pragma once
#include <Arduino.h>
#include <esp_timer.h>
#include "press_queue.h"

namespace button {
constexpr int KEY = 4, ADC_PIN = 3, RED = 5, GREEN = 6, BLUE = 7;
inline Time nowMs() { return esp_timer_get_time()/1000; }
inline bool pressed() { return digitalRead(KEY) == LOW; }
extern Defaults d;
extern Queue *pending;
extern SemaphoreHandle_t guard;
extern QueueHandle_t lights;
extern volatile bool inputStopped;
inline void signalLed(Pattern p) { xQueueSend(lights, &p, 0); }
inline void pausePoll() { vTaskDelay(pdMS_TO_TICKS(d.poll_ms) + 1); }
}
