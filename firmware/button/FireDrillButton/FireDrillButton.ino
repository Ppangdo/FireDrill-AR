#include "src/config.h"
#include "src/input.h"
#include "src/net.h"
#include "src/power.h"

void setup() {
    using namespace button;
    pinMode(KEY, INPUT);
    for (int pin : {RED,GREEN,BLUE}) pinMode(pin,OUTPUT);
    bool wake = esp_sleep_get_wakeup_cause()==ESP_SLEEP_WAKEUP_GPIO;
    Time start = nowMs();
    bool held = pressed();
    if (wake) sensor.wake(start);
    bool ready = beginConfig();
    Serial.begin(d.serial_baud);
    Serial.setTxTimeoutMs(0); // no USB host: a log line must never hold up a press
    lights = xQueueCreate(Defaults{}.press_queue_max,sizeof(Pattern));
    guard = xSemaphoreCreateMutex();
    if (!lights || !guard) ESP.restart();
    if (!ready) setupMode();
    if (!wake && held) {
        while (pressed()) {
            if (nowMs()-start>=d.setup_hold_ms) setupMode();
            pausePoll();
        }
        if (nowMs()-start>=d.switch_debounce_ms) sensor.wake(start);
    }
    pending = new Queue(d.press_queue_max);
    if (xTaskCreate(inputTask,"input",d.input_stack,nullptr,2,nullptr)!=pdPASS ||
        xTaskCreate(netTask,"net",d.net_stack,nullptr,1,nullptr)!=pdPASS) ESP.restart();
}

void loop() { vTaskDelete(nullptr); }
