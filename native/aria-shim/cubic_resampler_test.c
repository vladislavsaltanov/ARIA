#include <wchar.h>

#include "aria_shim.h"

#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static const int kInRate = 44100;
static const int kOutRate = 48000;
static const int kChannels = 2;
static const int kSeconds = 2;
static const double kFreqHz = 15000.0;
static const double kAmplitude = 0.5;

static int write_wav(const char* path) {
    FILE* f = fopen(path, "wb");
    if (f == NULL) return -1;
    const int frames = kInRate * kSeconds;
    const uint32_t data_bytes = (uint32_t)(frames * kChannels * 2);
    fwrite("RIFF", 1, 4, f);
    uint32_t riff_size = 36 + data_bytes;
    fwrite(&riff_size, 4, 1, f);
    fwrite("WAVE", 1, 4, f);
    fwrite("fmt ", 1, 4, f);
    uint32_t fmt_size = 16;
    fwrite(&fmt_size, 4, 1, f);
    uint16_t format = 1;
    fwrite(&format, 2, 1, f);
    uint16_t channels = (uint16_t)kChannels;
    fwrite(&channels, 2, 1, f);
    uint32_t rate = (uint32_t)kInRate;
    fwrite(&rate, 4, 1, f);
    uint32_t byte_rate = (uint32_t)(kInRate * kChannels * 2);
    fwrite(&byte_rate, 4, 1, f);
    uint16_t block_align = (uint16_t)(kChannels * 2);
    fwrite(&block_align, 2, 1, f);
    uint16_t bits = 16;
    fwrite(&bits, 2, 1, f);
    fwrite("data", 1, 4, f);
    fwrite(&data_bytes, 4, 1, f);
    for (int i = 0; i < frames; ++i) {
        double phase = 2.0 * 3.141592653589793 * kFreqHz * (double)i / (double)kInRate;
        int16_t v = (int16_t)(sin(phase) * kAmplitude * 32767.0);
        fwrite(&v, 2, 1, f);
        fwrite(&v, 2, 1, f);
    }
    fclose(f);
    return 0;
}

static double goertzel_amplitude(const float* samples, int count, double freq_hz, int rate) {
    double re = 0.0;
    double im = 0.0;
    double wsum = 0.0;
    for (int i = 0; i < count; ++i) {
        double w = 0.5 - 0.5 * cos(2.0 * 3.141592653589793 * (double)i / (double)(count - 1));
        double angle = 2.0 * 3.141592653589793 * freq_hz * (double)i / (double)rate;
        re += (double)samples[i] * w * cos(angle);
        im -= (double)samples[i] * w * sin(angle);
        wsum += w;
    }
    double mag = sqrt(re * re + im * im);
    return 2.0 * mag / wsum;
}

int main(void) {
    const char* path = "/tmp/aria_cubic_test.wav";
    if (write_wav(path) != 0) {
        fprintf(stderr, "wav write failed\n");
        return 2;
    }
    aria_decoder* decoder = NULL;
    int rc = aria_decoder_open(path, kOutRate, kChannels, &decoder);
    if (rc != 0 || decoder == NULL) {
        fprintf(stderr, "decoder open failed rc=%d\n", rc);
        return 2;
    }
    const int capacity = kOutRate * kSeconds + kOutRate;
    float* out = (float*)malloc((size_t)capacity * (size_t)kChannels * sizeof(float));
    if (out == NULL) return 2;
    int total = 0;
    for (;;) {
        int read = aria_decoder_read(decoder, out + (size_t)total * (size_t)kChannels, 4096);
        if (read <= 0) break;
        total += read;
        if (total >= capacity - 4096) break;
    }
    aria_decoder_close(decoder);
    if (total < kOutRate) {
        fprintf(stderr, "too few frames: %d\n", total);
        return 2;
    }
    {
        int seg_from = total / 4;
        int seg_count = total / 2;
        float* seg_mono = (float*)malloc((size_t)seg_count * sizeof(float));
        for (int i = 0; i < seg_count; ++i) seg_mono[i] = out[((size_t)(seg_from + i)) * (size_t)kChannels];
        printf("middle amp15k=%.4f\n", goertzel_amplitude(seg_mono, seg_count, kFreqHz, kOutRate));
        free(seg_mono);
    }
    const int from = total / 4;
    const int count = total / 2;
    float* mono = (float*)malloc((size_t)count * sizeof(float));
    if (mono == NULL) return 2;
    for (int i = 0; i < count; ++i) mono[i] = out[((size_t)(from + i)) * (size_t)kChannels];
    double amp = goertzel_amplitude(mono, count, kFreqHz, kOutRate);
    double ratio = amp / kAmplitude;
    printf("frames=%d amplitude15k=%.4f ratio=%.4f\n", total, amp, ratio);
    free(mono);
    free(out);
    if (ratio < 0.85) {
        fprintf(stderr, "FAIL: 15kHz retention %.4f below 0.85 (linear droop)\n", ratio);
        return 1;
    }
    printf("PASS\n");
    return 0;
}
