#pragma once
#include "board.h"
#include "esp_sleep.h"
#include "led.h"

namespace button {
inline void sleepBoard() {
    render(Pattern::Sleep, 0);
    delay(d.slow_ms);
    rgb(0,0,0);
    if (esp_deep_sleep_enable_gpio_wakeup(1ULL << KEY, ESP_GPIO_WAKEUP_GPIO_LOW) == ESP_OK)
        esp_deep_sleep_start();
    ESP.restart();
}
}
