#include "latency.h"

#include <gtest/gtest.h>

TEST(Latency, DifferenceConvertsToMs) {
    EXPECT_DOUBLE_EQ(aria::outputLatencyMs(4800, 0, 48000), 100.0);
    EXPECT_DOUBLE_EQ(aria::outputLatencyMs(4800, 4800, 48000), 0.0);
}

TEST(Latency, NegativeDifferenceClampsToZero) {
    EXPECT_DOUBLE_EQ(aria::outputLatencyMs(100, 4800, 48000), 0.0);
}

TEST(Latency, ZeroRateIsZero) {
    EXPECT_DOUBLE_EQ(aria::outputLatencyMs(4800, 0, 0), 0.0);
}
