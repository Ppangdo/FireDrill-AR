#pragma once
#include "defaults_gen.h"
#include <stddef.h>
#include <vector>
#include <string>

namespace button {
using Time = uint64_t;
struct Press {
    Time seq, held, released;
    Time age(Time now) const { return now - released; }
};

struct Switch {
    bool raw = false, down = false, sent = false;
    Time changed = 0, start = 0, seq = 0;

    void wake(Time now) { raw = down = true; start = changed = now; }

    bool sample(bool low, Time now, const Defaults &d, Press &out) {
        if (raw != low) { raw = low; changed = now; }
        if (raw != down && now - changed >= d.switch_debounce_ms) {
            down = raw;
            if (down) { start = changed; sent = false; }
            else if (!sent) {
                Time held = changed - start;
                if (held > d.max_hold_ms) held = d.max_hold_ms;
                out = {++seq, held, start + held};
                sent = true;
                return true;
            }
        }
        if (down && raw && !sent && now - start >= d.max_hold_ms) {
            out = {++seq, d.max_hold_ms, start + d.max_hold_ms};
            sent = true;
            return true;
        }
        return false;
    }
};

// Callers serialize push/front/pop. The head stays reserved during HTTP.
class Queue {
    std::vector<Press> slots;
    size_t head = 0, count = 0;
public:
    explicit Queue(size_t capacity) : slots(capacity) {}
    bool push(Press p) {
        if (count == slots.size()) return false;
        slots[(head + count++) % slots.size()] = p;
        return true;
    }
    bool front(Press &p) const {
        if (!count) return false;
        p = slots[head];
        return true;
    }
    void pop() { head = (head + 1) % slots.size(); --count; }
};

inline std::string infoLine(const char *id, Time boot, const char *url,
                            const char *ssid, int pct, const std::string &token) {
    std::string suffix = token.size()>4 ? token.substr(token.size()-4) : "";
    return std::string("ok ") + id + " " + FW + " " + std::to_string(boot) +
           " " + url + " " + ssid + " " + std::to_string(pct) + " ****" + suffix;
}

enum class Result { Success, Retry, Reject };
inline Result classify(int status, bool readable) {
    if (status >= 200 && status < 300 && readable) return Result::Success;
    if (status >= 400 && status < 500 && status != 409 && status != 429)
        return Result::Reject;
    return Result::Retry;
}

struct Retry {
    size_t step = 0;
    Time due = 0;
    bool expired(const Press &p, Time now, const Defaults &d) const {
        return p.age(now) > d.max_press_age_ms;
    }
    void fail(Time now, const Defaults &d) {
        due = now + d.retry_backoff_ms[step];
        if (step + 1 < sizeof(d.retry_backoff_ms)/sizeof(*d.retry_backoff_ms)) ++step;
    }
};

// -1: no battery (USB only) or no divider. A cell this low cannot run the board anyway.
inline int percent(uint32_t mv, const Defaults &d) {
    if (mv < d.battery_absent_mv) return -1;
    auto &c = d.battery_curve_mv;
    if (mv <= c[0][0]) return c[0][1];
    for (size_t i = 1; i < sizeof(c)/sizeof(*c); ++i) {
        auto &a = c[i-1], &b = c[i];
        if (mv <= b[0]) return a[1] + (mv-a[0])*(b[1]-a[1])/(b[0]-a[0]);
    }
    return c[sizeof(c)/sizeof(*c)-1][1];
}

// One reading during a Wi-Fi burst can sag. Only several in a row count as critical.
struct Critical {
    uint32_t count = 0;
    bool sample(int pct, const Defaults &d) {
        count = pct >= 0 && unsigned(pct) <= d.battery_critical_pct ? count + 1 : 0;
        return count >= d.battery_critical_samples;
    }
};

inline bool sleepDue(const Defaults &d, bool critical, bool online, bool awake,
                     Time idle, Time offline) {
    if (critical) return true;
    return online ? !awake && idle >= d.idle_sleep_s * 1000ULL
                  : offline >= d.wifi_fail_sleep_s * 1000ULL;
}

enum class Pattern { Off, Held, Accepted, Lost, Error, Connecting, Connected, Low, Setup, Sleep, Awake, Idle };
inline Pattern choose(bool setup, bool held, Pattern event, bool online) {
    if (setup) return Pattern::Setup;
    if (held) return Pattern::Held;
    if (event != Pattern::Off) return event;
    return online ? Pattern::Off : Pattern::Connecting;
}
}
