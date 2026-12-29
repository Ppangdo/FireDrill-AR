#pragma once
#include "board.h"

namespace button {
inline void rgb(int r, int g, int b) {
    analogWrite(RED, r*d.led_brightness_pct/100);
    analogWrite(GREEN, g*d.led_brightness_pct/100);
    analogWrite(BLUE, b*d.led_brightness_pct/100);
}

inline void render(Pattern p, Time elapsed) {
    bool fast = (elapsed/d.fast_ms)%2 == 0;
    bool slow = (elapsed/d.slow_ms)%2 == 0;
    switch (p) {
        case Pattern::Held: return rgb(255,255,255);
        case Pattern::Accepted:
        case Pattern::Connected: return rgb(0,255,0);
        case Pattern::Error: return rgb(fast?255:0,0,fast?0:255);
        case Pattern::Low: if (fast) return rgb(255,128,0); break;
        case Pattern::Lost: if (fast) return rgb(255,0,0); break;
        case Pattern::Setup: if (fast) return rgb(0,0,255); break;
        case Pattern::Connecting: if (slow) return rgb(0,0,255); break;
        case Pattern::Sleep: return rgb(255,0,255);
        default: break;
    }
    rgb(0,0,0);
}
}
