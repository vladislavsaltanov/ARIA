#pragma once

#include <cstdint>

namespace aria {

inline double outputLatencyMs(int64_t writtenFrame, int64_t presentedFrame, int32_t sampleRate) {
    if (sampleRate <= 0) return 0.0;
    const int64_t frames = writtenFrame - presentedFrame;
    if (frames < 0) return 0.0;
    return static_cast<double>(frames) * 1000.0 / static_cast<double>(sampleRate);
}

}
