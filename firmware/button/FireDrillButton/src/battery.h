#pragma once
#include "board.h"

namespace button {
inline int battery() {
    return percent(analogReadMilliVolts(ADC_PIN) * d.battery_divider, d);
}
}
