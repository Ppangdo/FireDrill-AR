#include "input.h"
#include "battery.h"
#include "led.h"
#include "power.h"

namespace button {
Switch sensor;
Queue *pending;
SemaphoreHandle_t guard;
QueueHandle_t lights;
volatile bool inputStopped = false;

void inputTask(void *) {
    bool online = false, awake = false, authError = false, connectedOnce = false;
    Time idle = nowMs(), offline = idle, sample = 0, blink = idle;
    Pattern event = Pattern::Off;
    Time since = 0, duration = 0;
    int pct = -1;
    Critical battLow;
    bool critical = false;
    bool follow = false;
    for (;;) {
        Time now = nowMs();
        auto show = [&](Pattern p, Time ms) {
            event = p;
            since = now;
            duration = ms;
            follow = p == Pattern::Accepted || p == Pattern::Lost || p == Pattern::Error;
        };
        if (now >= sample) {
            pct = battery();
            critical = battLow.sample(pct,d);
            sample = now + d.sample_ms;
        }
        bool low = pct >= 0 && unsigned(pct) <= d.battery_low_pct;
        Pattern msg;
        while (xQueueReceive(lights, &msg, 0)) {
            switch (msg) {
                case Pattern::Setup: inputStopped = true; vTaskDelete(nullptr); return;
                case Pattern::Connecting: online = false; offline = now; break;
                case Pattern::Connected:
                    online = true; authError = false;
                    if (!connectedOnce) show(msg,d.connected_ms);
                    connectedOnce = true;
                    break;
                case Pattern::Error: authError = !online; show(msg,d.error_ms); break;
                case Pattern::Accepted: show(msg,d.accept_ms); break;
                case Pattern::Lost: show(msg,2*d.fast_ms*d.drop_blinks); break;
                case Pattern::Awake: awake = true; break;
                case Pattern::Idle: awake = false; break;
                default: break;
            }
        }
        Press p;
        if (sensor.sample(pressed(),now,d,p)) {
            idle = now;
            xSemaphoreTake(guard,portMAX_DELAY);
            bool ok = pending->push(p);
            xSemaphoreGive(guard);
            if (!ok) show(Pattern::Lost,2*d.fast_ms*d.drop_blinks);
            else if (authError) show(Pattern::Error,d.error_ms);
        }
        if (now-since >= duration) {
            if (low && follow) show(Pattern::Low,2*d.fast_ms*d.low_blinks);
            else if (low && now-blink >= d.lowbatt_blink_s*1000ULL) {
                show(Pattern::Low,d.fast_ms);
                blink = now;
            } else event = Pattern::Off;
        }
        render(choose(false,sensor.down,event,online),now-since);
        if (sleepDue(d,critical,online,awake,now-idle,now-offline)) {
            xSemaphoreTake(guard,portMAX_DELAY);
            bool empty = !pending->front(p);
            xSemaphoreGive(guard);
            if (critical || (empty && !sensor.raw && !sensor.down)) sleepBoard();
        }
        pausePoll();
    }
}
}
