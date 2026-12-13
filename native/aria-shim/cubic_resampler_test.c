#include <wchar.h>

#include "aria_shim.h"

#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static const double kAmp = 0.5;

static int write_wav(const char* path, int rate, int channels, double freq_l, double freq_r, int seconds) {
    FILE* f = fopen(path, "wb");
    if (f == NULL) return -1;
    const int frames = rate * seconds;
    const uint32_t data_bytes = (uint32_t)(frames * channels * 2);
    fwrite("RIFF", 1, 4, f);
    uint32_t riff_size = 36 + data_bytes;
    fwrite(&riff_size, 4, 1, f);
    fwrite("WAVE", 1, 4, f);
    fwrite("fmt ", 1, 4, f);
    uint32_t fmt_size = 16;
    fwrite(&fmt_size, 4, 1, f);
    uint16_t format = 1;
    fwrite(&format, 2, 1, f);
    uint16_t ch16 = (uint16_t)channels;
    fwrite(&ch16, 2, 1, f);
    uint32_t rate32 = (uint32_t)rate;
    fwrite(&rate32, 4, 1, f);
    uint32_t byte_rate = (uint32_t)(rate * channels * 2);
    fwrite(&byte_rate, 4, 1, f);
    uint16_t block_align = (uint16_t)(channels * 2);
    fwrite(&block_align, 2, 1, f);
    uint16_t bits = 16;
    fwrite(&bits, 2, 1, f);
    fwrite("data", 1, 4, f);
    fwrite(&data_bytes, 4, 1, f);
    for (int i = 0; i < frames; ++i) {
        double pl = 2.0 * 3.141592653589793 * freq_l * (double)i / (double)rate;
        int16_t vl = (int16_t)(sin(pl) * kAmp * 32767.0);
        fwrite(&vl, 2, 1, f);
        if (channels == 2) {
            double pr = 2.0 * 3.141592653589793 * freq_r * (double)i / (double)rate;
            int16_t vr = (int16_t)(sin(pr) * kAmp * 32767.0);
            fwrite(&vr, 2, 1, f);
        }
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
    return 2.0 * sqrt(re * re + im * im) / wsum;
}

typedef struct {
    float* data;
    int frames;
    int channels;
} Decoded;

static int decode_all(const char* path, int out_rate, int channels, Decoded* out) {
    aria_decoder* decoder = NULL;
    if (aria_decoder_open(path, out_rate, channels, &decoder) != 0 || decoder == NULL) return -1;
    const int capacity = out_rate * 4;
    float* buffer = (float*)malloc((size_t)capacity * (size_t)channels * sizeof(float));
    if (buffer == NULL) {
        aria_decoder_close(decoder);
        return -1;
    }
    int total = 0;
    for (;;) {
        int read = aria_decoder_read(decoder, buffer + (size_t)total * (size_t)channels, 4096);
        if (read <= 0) break;
        total += read;
        if (total >= capacity - 4096) break;
    }
    aria_decoder_close(decoder);
    out->data = buffer;
    out->frames = total;
    out->channels = channels;
    return 0;
}

static float* channel_slice(const Decoded* d, int channel, int from, int count) {
    float* mono = (float*)malloc((size_t)count * sizeof(float));
    for (int i = 0; i < count; ++i) mono[i] = d->data[((size_t)(from + i)) * (size_t)d->channels + (size_t)channel];
    return mono;
}

static int failures = 0;

static void check_retention(const char* name, double ratio, double min_ratio) {
    int ok = ratio >= min_ratio;
    printf("%s %s retention=%.4f min=%.2f\n", ok ? "PASS" : "FAIL", name, ratio, min_ratio);
    if (!ok) failures += 1;
}

static void check_quiet(const char* name, double ratio, double max_ratio) {
    int ok = ratio <= max_ratio;
    printf("%s %s ratio=%.4f max=%.2f\n", ok ? "PASS" : "FAIL", name, ratio, max_ratio);
    if (!ok) failures += 1;
}

static void check_frames(const char* name, int frames, int expected) {
    int delta = frames - expected;
    if (delta < 0) delta = -delta;
    int ok = delta <= 256;
    printf("%s %s frames=%d expected=%d\n", ok ? "PASS" : "FAIL", name, frames, expected);
    if (!ok) failures += 1;
}

static void retention_case(const char* name, int in_rate, int out_rate, int channels, double freq, double min_ratio) {
    char path[128];
    snprintf(path, sizeof(path), "/tmp/aria_rs_%s.wav", name);
    if (write_wav(path, in_rate, channels, freq, freq, 2) != 0) {
        printf("FAIL %s wav write\n", name);
        failures += 1;
        return;
    }
    Decoded d;
    if (decode_all(path, out_rate, channels, &d) != 0) {
        printf("FAIL %s decode\n", name);
        failures += 1;
        return;
    }
    char frames_name[160];
    snprintf(frames_name, sizeof(frames_name), "%s frames", name);
    check_frames(frames_name, d.frames, out_rate * 2);
    int from = d.frames / 4;
    int count = d.frames / 2;
    float* mono = channel_slice(&d, 0, from, count);
    double ratio = goertzel_amplitude(mono, count, freq, out_rate) / kAmp;
    check_retention(name, ratio, min_ratio);
    free(mono);
    free(d.data);
    remove(path);
}

int main(void) {
    retention_case("up44_48_15k", 44100, 48000, 2, 15000.0, 0.97);
    retention_case("up44_48_18k", 44100, 48000, 2, 18000.0, 0.95);
    retention_case("up44_48_20k", 44100, 48000, 2, 20000.0, 0.90);
    retention_case("down48_44_15k", 48000, 44100, 2, 15000.0, 0.97);
    retention_case("down48_44_20k", 48000, 44100, 2, 20000.0, 0.85);
    retention_case("down96_48_15k", 96000, 48000, 2, 15000.0, 0.98);
    retention_case("mono44_48_15k", 44100, 48000, 1, 15000.0, 0.97);

    {
        const char* path = "/tmp/aria_rs_alias.wav";
        if (write_wav(path, 96000, 2, 30000.0, 30000.0, 2) != 0) {
            printf("FAIL alias wav write\n");
            failures += 1;
        } else {
            Decoded d;
            if (decode_all(path, 48000, 2, &d) != 0) {
                printf("FAIL alias decode\n");
                failures += 1;
            } else {
                int from = d.frames / 4;
                int count = d.frames / 2;
                float* mono = channel_slice(&d, 0, from, count);
                double alias_ratio = goertzel_amplitude(mono, count, 18000.0, 48000) / kAmp;
                check_quiet("down96_48_alias18k", alias_ratio, 0.05);
                free(mono);
                free(d.data);
            }
            remove(path);
        }
    }

    {
        const char* path = "/tmp/aria_rs_lr.wav";
        if (write_wav(path, 44100, 2, 15000.0, 18000.0, 2) != 0) {
            printf("FAIL lr wav write\n");
            failures += 1;
        } else {
            Decoded d;
            if (decode_all(path, 48000, 2, &d) != 0) {
                printf("FAIL lr decode\n");
                failures += 1;
            } else {
                int from = d.frames / 4;
                int count = d.frames / 2;
                float* left = channel_slice(&d, 0, from, count);
                float* right = channel_slice(&d, 1, from, count);
                check_retention("lr left15k", goertzel_amplitude(left, count, 15000.0, 48000) / kAmp, 0.97);
                check_retention("lr right18k", goertzel_amplitude(right, count, 18000.0, 48000) / kAmp, 0.95);
                check_quiet("lr left crosstalk18k", goertzel_amplitude(left, count, 18000.0, 48000) / kAmp, 0.05);
                check_quiet("lr right crosstalk15k", goertzel_amplitude(right, count, 15000.0, 48000) / kAmp, 0.05);
                free(left);
                free(right);
                free(d.data);
            }
            remove(path);
        }
    }

    {
        const char* path = "/tmp/aria_rs_seek.wav";
        if (write_wav(path, 44100, 2, 15000.0, 15000.0, 2) != 0) {
            printf("FAIL seek wav write\n");
            failures += 1;
        } else {
            aria_decoder* decoder = NULL;
            if (aria_decoder_open(path, 48000, 2, &decoder) != 0 || decoder == NULL) {
                printf("FAIL seek open\n");
                failures += 1;
            } else {
                float* sink = (float*)malloc((size_t)4096 * 2 * sizeof(float));
                int pre = 0;
                while (pre < 24000) {
                    int read = aria_decoder_read(decoder, sink, 4096);
                    if (read <= 0) break;
                    pre += read;
                }
                int seek_rc = aria_decoder_seek(decoder, 48000);
                float* buffer = (float*)malloc((size_t)96000 * 2 * sizeof(float));
                int total = 0;
                for (;;) {
                    int read = aria_decoder_read(decoder, buffer + (size_t)total * 2, 4096);
                    if (read <= 0) break;
                    total += read;
                    if (total >= 96000 - 4096) break;
                }
                aria_decoder_close(decoder);
                printf("%s seek rc=%d pre=%d post=%d\n", seek_rc == 0 ? "PASS" : "FAIL", seek_rc, pre, total);
                if (seek_rc != 0) failures += 1;
                check_frames("seek post frames", total, 48000);
                if (total >= 4800) {
                    int count = 24000;
                    float* mono = (float*)malloc((size_t)count * sizeof(float));
                    for (int i = 0; i < count; ++i) mono[i] = buffer[((size_t)(12000 + i)) * 2];
                    check_retention("seek 15k", goertzel_amplitude(mono, count, 15000.0, 48000) / kAmp, 0.97);
                    free(mono);
                }
                free(buffer);
                free(sink);
            }
            remove(path);
        }
    }

    if (failures > 0) {
        printf("FAILURES=%d\n", failures);
        return 1;
    }
    printf("ALL PASS\n");
    return 0;
}
