#pragma once
#include <stdint.h>
#if defined(_WIN32)
  #define ARIA_EXPORT __declspec(dllexport)
#else
  #define ARIA_EXPORT __attribute__((visibility("default")))
#endif
typedef struct aria_engine aria_engine;
ARIA_EXPORT int aria_engine_create(int sample_rate, int channels, int block_size_frames, int backend, aria_engine** out_engine);
ARIA_EXPORT int aria_engine_create_on_device(int sample_rate, int channels, int block_size_frames, int backend, const unsigned char* device_id, int device_id_len, aria_engine** out_engine);
ARIA_EXPORT int aria_device_id_size(void);
ARIA_EXPORT int aria_output_count(void);
ARIA_EXPORT int aria_output_info(int index, char* out_name, int name_capacity, unsigned char* out_id, int id_len, int* out_default);
ARIA_EXPORT int aria_engine_start(aria_engine* engine);
ARIA_EXPORT int aria_engine_stop(aria_engine* engine);
ARIA_EXPORT void aria_engine_destroy(aria_engine* engine);
ARIA_EXPORT int aria_engine_write(aria_engine* engine, const float* data, int frame_count);
ARIA_EXPORT int aria_engine_space(aria_engine* engine);
ARIA_EXPORT void aria_engine_set_master_gain(aria_engine* engine, float gain);
ARIA_EXPORT void aria_engine_flush(aria_engine* engine);
ARIA_EXPORT int64_t aria_engine_played_frames(aria_engine* engine);
ARIA_EXPORT int aria_engine_clock(aria_engine* engine, int64_t* out_frame, int64_t* out_ns, int64_t* out_generation);
ARIA_EXPORT int64_t aria_clock_now_ns(void);
ARIA_EXPORT int aria_engine_device_buffer_frames(aria_engine* engine);
typedef struct aria_decoder aria_decoder;
ARIA_EXPORT int aria_decoder_open(const char* path, int sample_rate, int channels, aria_decoder** out_decoder);
ARIA_EXPORT int aria_decoder_open_w(const wchar_t* path, int sample_rate, int channels, aria_decoder** out_decoder);
ARIA_EXPORT int aria_decoder_read(aria_decoder* decoder, float* out, int frame_count);
ARIA_EXPORT int aria_decoder_seek(aria_decoder* decoder, int64_t frame_index);
ARIA_EXPORT void aria_decoder_close(aria_decoder* decoder);
typedef struct aria_capture aria_capture;
ARIA_EXPORT int aria_input_count(void);
ARIA_EXPORT int aria_input_info(int index, char* out_name, int name_capacity, unsigned char* out_id, int id_len, int* out_default);
ARIA_EXPORT int aria_capture_create(int sample_rate, int channels, int seconds_capacity, const unsigned char* device_id, int device_id_len, aria_capture** out_capture);
ARIA_EXPORT int aria_capture_start(aria_capture* capture);
ARIA_EXPORT int aria_capture_stop(aria_capture* capture);
ARIA_EXPORT void aria_capture_destroy(aria_capture* capture);
ARIA_EXPORT int aria_capture_read(aria_capture* capture, float* out, int frame_count);
