#define MINIAUDIO_IMPLEMENTATION
#include "miniaudio.h"
#define STB_VORBIS_HEADER_ONLY
#include "stb_vorbis.c"
#include "aria_shim.h"
#include <stdatomic.h>
#include <string.h>
#include <stdlib.h>
#include <time.h>
#if defined(__SSE2__)
#include <emmintrin.h>
#endif

struct aria_engine {
    ma_device device;
    ma_context context;
    int has_context;
    float* ring;
    int capacity_frames;
    int channels;
    _Atomic int64_t head;
    _Atomic int64_t tail;
    _Atomic float master_gain;
    _Atomic uint32_t stamp_seq;
    _Atomic int64_t stamp_frame;
    _Atomic int64_t stamp_ns;
    _Atomic int64_t stamp_generation;
    _Atomic int64_t flush_generation;
};

static int64_t aria_now_ns(void)
{
#if defined(_WIN32)
    LARGE_INTEGER counter;
    LARGE_INTEGER frequency;
    QueryPerformanceCounter(&counter);
    QueryPerformanceFrequency(&frequency);
    int64_t seconds = counter.QuadPart / frequency.QuadPart;
    int64_t remainder = counter.QuadPart % frequency.QuadPart;
    return seconds * 1000000000LL + remainder * 1000000000LL / frequency.QuadPart;
#elif defined(__APPLE__)
    return (int64_t)clock_gettime_nsec_np(CLOCK_UPTIME_RAW);
#else
    struct timespec now;
    clock_gettime(CLOCK_MONOTONIC, &now);
    return (int64_t)now.tv_sec * 1000000000LL + (int64_t)now.tv_nsec;
#endif
}

static void write_stamp(aria_engine* engine, int64_t frame, int64_t ns)
{
    uint32_t seq = atomic_load_explicit(&engine->stamp_seq, memory_order_relaxed);
    atomic_store_explicit(&engine->stamp_seq, seq + 1, memory_order_relaxed);
    atomic_thread_fence(memory_order_release);
    atomic_store_explicit(&engine->stamp_frame, frame, memory_order_relaxed);
    atomic_store_explicit(&engine->stamp_ns, ns, memory_order_relaxed);
    atomic_store_explicit(&engine->stamp_generation, atomic_load_explicit(&engine->flush_generation, memory_order_acquire), memory_order_relaxed);
    atomic_store_explicit(&engine->stamp_seq, seq + 2, memory_order_release);
}

static void data_callback(ma_device* device, void* output, const void* input, ma_uint32 frame_count)
{
    (void)input;
    aria_engine* engine = (aria_engine*)device->pUserData;
    if (engine == NULL || engine->ring == NULL)
    {
        memset(output, 0, (size_t)frame_count * (size_t)device->playback.channels * sizeof(float));
        return;
    }
    int64_t now = aria_now_ns();
    float* out = (float*)output;
    int64_t head = atomic_load_explicit(&engine->head, memory_order_acquire);
    int64_t tail = atomic_load_explicit(&engine->tail, memory_order_acquire);
    write_stamp(engine, tail, now);
    int64_t available = head - tail;
    if (available < 0)
    {
        available = 0;
    }
    int64_t total = (int64_t)frame_count;
    int64_t playable = available < total ? available : total;
    int64_t ring_index = tail & (engine->capacity_frames - 1);
    int64_t offset = ring_index * engine->channels;
    int64_t first = engine->capacity_frames - ring_index;
    if (first > playable)
    {
        first = playable;
    }
    if (first > 0)
    {
        memcpy(out, engine->ring + offset, (size_t)first * (size_t)engine->channels * sizeof(float));
    }
    int64_t second = playable - first;
    if (second > 0)
    {
        memcpy(out + first * engine->channels, engine->ring, (size_t)second * (size_t)engine->channels * sizeof(float));
    }
    int64_t written_samples = playable * engine->channels;
    int64_t full_samples = total * engine->channels;
    for (int64_t i = written_samples; i < full_samples; i++)
    {
        out[i] = 0.0f;
    }
    float gain = atomic_load_explicit(&engine->master_gain, memory_order_relaxed);
    for (int64_t i = 0; i < written_samples; i++)
    {
        out[i] *= gain;
    }
    atomic_fetch_add_explicit(&engine->tail, playable, memory_order_release);
}

static int engine_create_impl(int sample_rate, int channels, int block_size_frames, int backend, const ma_device_id* device_id, aria_engine** out_engine)
{
    *out_engine = NULL;
    aria_engine* engine = (aria_engine*)calloc(1, sizeof(aria_engine));
    if (engine == NULL)
    {
        return MA_OUT_OF_MEMORY;
    }
    int64_t target = (int64_t)block_size_frames * 8;
    if (target < block_size_frames)
    {
        target = block_size_frames;
    }
    int capacity = 1;
    while (capacity < target)
    {
        capacity <<= 1;
    }
    engine->ring = (float*)malloc((size_t)capacity * (size_t)channels * sizeof(float));
    if (engine->ring == NULL)
    {
        free(engine);
        return MA_OUT_OF_MEMORY;
    }
    memset(engine->ring, 0, (size_t)capacity * (size_t)channels * sizeof(float));
    engine->capacity_frames = capacity;
    engine->channels = channels;
    atomic_init(&engine->head, 0);
    atomic_init(&engine->tail, 0);
    atomic_init(&engine->master_gain, 1.0f);
    atomic_init(&engine->stamp_seq, 0);
    atomic_init(&engine->stamp_frame, 0);
    atomic_init(&engine->stamp_ns, 0);
    atomic_init(&engine->stamp_generation, 0);
    atomic_init(&engine->flush_generation, 0);

    ma_device_config config = ma_device_config_init(ma_device_type_playback);
    config.playback.pDeviceID = device_id;
    config.playback.format = ma_format_f32;
    config.playback.channels = (ma_uint32)channels;
    config.sampleRate = (ma_uint32)sample_rate;
    config.periodSizeInFrames = (ma_uint32)block_size_frames;
    config.dataCallback = data_callback;
    config.pUserData = engine;

    ma_result result;
    if (backend == 1)
    {
        ma_backend backends[1];
        backends[0] = ma_backend_null;
        ma_context_config context_config = ma_context_config_init();
        result = ma_context_init(backends, 1, &context_config, &engine->context);
        if (result != MA_SUCCESS)
        {
            free(engine->ring);
            free(engine);
            return (int)result;
        }
        engine->has_context = 1;
        result = ma_device_init(&engine->context, &config, &engine->device);
    }
    else
    {
        result = ma_device_init(NULL, &config, &engine->device);
    }
    if (result != MA_SUCCESS)
    {
        if (engine->has_context)
        {
            ma_context_uninit(&engine->context);
        }
        free(engine->ring);
        free(engine);
        return (int)result;
    }
    *out_engine = engine;
    return 0;
}

ARIA_EXPORT int aria_engine_create(int sample_rate, int channels, int block_size_frames, int backend, aria_engine** out_engine)
{
    if (out_engine == NULL || sample_rate <= 0 || channels <= 0 || block_size_frames <= 0)
    {
        return -1;
    }
    return engine_create_impl(sample_rate, channels, block_size_frames, backend, NULL, out_engine);
}

ARIA_EXPORT int aria_engine_create_on_device(int sample_rate, int channels, int block_size_frames, int backend, const unsigned char* device_id, int device_id_len, aria_engine** out_engine)
{
    if (out_engine == NULL || sample_rate <= 0 || channels <= 0 || block_size_frames <= 0)
    {
        return -1;
    }
    if (device_id == NULL || device_id_len != (int)sizeof(ma_device_id))
    {
        return -1;
    }
    ma_device_id id;
    memcpy(&id, device_id, sizeof(id));
    return engine_create_impl(sample_rate, channels, block_size_frames, backend, &id, out_engine);
}

ARIA_EXPORT int aria_device_id_size(void)
{
    return (int)sizeof(ma_device_id);
}

ARIA_EXPORT int aria_output_count(void)
{
    ma_context context;
    if (ma_context_init(NULL, 0, NULL, &context) != MA_SUCCESS)
    {
        return -1;
    }
    ma_device_info* infos = NULL;
    ma_uint32 count = 0;
    int result = -1;
    if (ma_context_get_devices(&context, &infos, &count, NULL, NULL) == MA_SUCCESS)
    {
        result = (int)count;
    }
    ma_context_uninit(&context);
    return result;
}

ARIA_EXPORT int aria_output_info(int index, char* out_name, int name_capacity, unsigned char* out_id, int id_len, int* out_default)
{
    if (index < 0 || out_name == NULL || name_capacity <= 0 || out_id == NULL || out_default == NULL)
    {
        return -1;
    }
    if (id_len != (int)sizeof(ma_device_id))
    {
        return -1;
    }
    ma_context context;
    if (ma_context_init(NULL, 0, NULL, &context) != MA_SUCCESS)
    {
        return -1;
    }
    ma_device_info* infos = NULL;
    ma_uint32 count = 0;
    int result = -1;
    if (ma_context_get_devices(&context, &infos, &count, NULL, NULL) == MA_SUCCESS
        && infos != NULL
        && (ma_uint32)index < count)
    {
        size_t i = 0;
        while (i + 1 < (size_t)name_capacity && infos[index].name[i] != '\0')
        {
            out_name[i] = infos[index].name[i];
            i++;
        }
        out_name[i] = '\0';
        memcpy(out_id, &infos[index].id, sizeof(ma_device_id));
        *out_default = infos[index].isDefault ? 1 : 0;
        result = 0;
    }
    ma_context_uninit(&context);
    return result;
}

ARIA_EXPORT int aria_engine_start(aria_engine* engine)
{
    if (engine == NULL)
    {
        return -1;
    }
    return (int)ma_device_start(&engine->device);
}

ARIA_EXPORT int aria_engine_stop(aria_engine* engine)
{
    if (engine == NULL)
    {
        return -1;
    }
    return (int)ma_device_stop(&engine->device);
}

ARIA_EXPORT void aria_engine_destroy(aria_engine* engine)
{
    if (engine == NULL)
    {
        return;
    }
    ma_device_uninit(&engine->device);
    if (engine->has_context)
    {
        ma_context_uninit(&engine->context);
    }
    free(engine->ring);
    free(engine);
}

ARIA_EXPORT int aria_engine_write(aria_engine* engine, const float* data, int frame_count)
{
    if (engine == NULL || engine->ring == NULL || data == NULL || frame_count <= 0)
    {
        return 0;
    }
    int64_t head = atomic_load_explicit(&engine->head, memory_order_relaxed);
    int64_t tail = atomic_load_explicit(&engine->tail, memory_order_acquire);
    int64_t free_frames = engine->capacity_frames - (head - tail);
    int64_t frames = frame_count;
    if (frames > free_frames)
    {
        frames = free_frames;
    }
    if (frames <= 0)
    {
        return 0;
    }
    int64_t ring_index = head & (engine->capacity_frames - 1);
    int64_t offset = ring_index * engine->channels;
    int64_t first = engine->capacity_frames - ring_index;
    if (first > frames)
    {
        first = frames;
    }
    memcpy(engine->ring + offset, data, (size_t)first * (size_t)engine->channels * sizeof(float));
    int64_t second = frames - first;
    if (second > 0)
    {
        memcpy(engine->ring, data + first * engine->channels, (size_t)second * (size_t)engine->channels * sizeof(float));
    }
    atomic_fetch_add_explicit(&engine->head, frames, memory_order_release);
    return (int)frames;
}

ARIA_EXPORT int aria_engine_space(aria_engine* engine)
{
    if (engine == NULL)
    {
        return 0;
    }
    int64_t head = atomic_load_explicit(&engine->head, memory_order_relaxed);
    int64_t tail = atomic_load_explicit(&engine->tail, memory_order_acquire);
    int64_t free_frames = engine->capacity_frames - (head - tail);
    if (free_frames < 0)
    {
        free_frames = 0;
    }
    return (int)free_frames;
}

ARIA_EXPORT void aria_engine_set_master_gain(aria_engine* engine, float gain)
{
    if (engine == NULL)
    {
        return;
    }
    atomic_store_explicit(&engine->master_gain, gain, memory_order_relaxed);
}

ARIA_EXPORT void aria_engine_flush(aria_engine* engine)
{
    if (engine == NULL)
    {
        return;
    }
    atomic_fetch_add_explicit(&engine->flush_generation, 1, memory_order_acq_rel);
    atomic_store_explicit(&engine->tail, atomic_load_explicit(&engine->head, memory_order_acquire), memory_order_release);
}

ARIA_EXPORT int64_t aria_engine_played_frames(aria_engine* engine)
{
    if (engine == NULL)
    {
        return 0;
    }
    int64_t tail = atomic_load_explicit(&engine->tail, memory_order_acquire);
    int64_t head = atomic_load_explicit(&engine->head, memory_order_relaxed);
    if (tail > head)
    {
        return head;
    }
    return tail;
}

ARIA_EXPORT int aria_engine_clock(aria_engine* engine, int64_t* out_frame, int64_t* out_ns, int64_t* out_generation)
{
    if (engine == NULL || out_frame == NULL || out_ns == NULL || out_generation == NULL)
    {
        return -1;
    }
    for (int attempt = 0; attempt < 8; attempt++)
    {
        uint32_t before = atomic_load_explicit(&engine->stamp_seq, memory_order_acquire);
        if ((before & 1u) != 0)
        {
            continue;
        }
        int64_t frame = atomic_load_explicit(&engine->stamp_frame, memory_order_relaxed);
        int64_t ns = atomic_load_explicit(&engine->stamp_ns, memory_order_relaxed);
        int64_t generation = atomic_load_explicit(&engine->stamp_generation, memory_order_relaxed);
        atomic_thread_fence(memory_order_acquire);
        uint32_t after = atomic_load_explicit(&engine->stamp_seq, memory_order_relaxed);
        if (before != after)
        {
            continue;
        }
        if (before == 0)
        {
            return 1;
        }
        *out_frame = frame;
        *out_ns = ns;
        *out_generation = generation;
        return 0;
    }
    return -1;
}

ARIA_EXPORT int64_t aria_clock_now_ns(void)
{
    return aria_now_ns();
}

ARIA_EXPORT int aria_engine_device_buffer_frames(aria_engine* engine)
{
    if (engine == NULL)
    {
        return 0;
    }
    return (int)(engine->device.playback.internalPeriodSizeInFrames * engine->device.playback.internalPeriods);
}

#define ARIA_VORBIS_MAX_BLOCK_FRAMES 8192

typedef struct
{
    ma_data_source_base base;
    stb_vorbis* vorbis;
    ma_uint32 channels;
    ma_uint32 sample_rate;
    float* leftover;
    ma_uint32 leftover_frames;
    ma_uint32 leftover_cursor;
} aria_vorbis_source;

static ma_result aria_vorbis_read(ma_data_source* pDataSource, void* pFramesOut, ma_uint64 frameCount, ma_uint64* pFramesRead)
{
    aria_vorbis_source* source = (aria_vorbis_source*)pDataSource;
    float* out = (float*)pFramesOut;
    ma_uint64 total = 0;
    ma_uint32 channels = source->channels;
    if (pFramesOut == NULL)
    {
        if (source->leftover_cursor < source->leftover_frames)
        {
            ma_uint64 skip = source->leftover_frames - source->leftover_cursor;
            if (skip > frameCount)
            {
                skip = frameCount;
            }
            source->leftover_cursor += (ma_uint32)skip;
            *pFramesRead = skip;
            return MA_SUCCESS;
        }
        *pFramesRead = 0;
        return MA_SUCCESS;
    }
    while (total < frameCount)
    {
        if (source->leftover_cursor < source->leftover_frames)
        {
            ma_uint64 take = source->leftover_frames - source->leftover_cursor;
            if (take > frameCount - total)
            {
                take = frameCount - total;
            }
            memcpy(out + total * channels, source->leftover + (size_t)source->leftover_cursor * channels, (size_t)take * channels * sizeof(float));
            source->leftover_cursor += (ma_uint32)take;
            total += take;
            continue;
        }
        float** frames = NULL;
        int decoded_channels = 0;
        int decoded = stb_vorbis_get_frame_float(source->vorbis, &decoded_channels, &frames);
        if (decoded <= 0)
        {
            break;
        }
        ma_uint32 buffered = (ma_uint32)decoded;
        if (buffered > ARIA_VORBIS_MAX_BLOCK_FRAMES)
        {
            buffered = ARIA_VORBIS_MAX_BLOCK_FRAMES;
        }
        for (ma_uint32 i = 0; i < buffered; i++)
        {
            for (ma_uint32 c = 0; c < channels; c++)
            {
                source->leftover[(size_t)i * channels + c] = (c < (ma_uint32)decoded_channels) ? frames[c][i] : 0.0f;
            }
        }
        source->leftover_frames = buffered;
        source->leftover_cursor = 0;
    }
    *pFramesRead = total;
    return total > 0 ? MA_SUCCESS : MA_AT_END;
}

static ma_result aria_vorbis_seek(ma_data_source* pDataSource, ma_uint64 frameIndex)
{
    aria_vorbis_source* source = (aria_vorbis_source*)pDataSource;
    source->leftover_frames = 0;
    source->leftover_cursor = 0;
    if (frameIndex > 0xFFFFFFFFull)
    {
        frameIndex = 0xFFFFFFFFull;
    }
    if (stb_vorbis_seek(source->vorbis, (unsigned int)frameIndex) == 0)
    {
        return MA_INVALID_ARGS;
    }
    return MA_SUCCESS;
}

static ma_result aria_vorbis_get_data_format(ma_data_source* pDataSource, ma_format* pFormat, ma_uint32* pChannels, ma_uint32* pSampleRate, ma_channel* pChannelMap, size_t channelMapCap)
{
    aria_vorbis_source* source = (aria_vorbis_source*)pDataSource;
    if (pFormat != NULL)
    {
        *pFormat = ma_format_f32;
    }
    if (pChannels != NULL)
    {
        *pChannels = source->channels;
    }
    if (pSampleRate != NULL)
    {
        *pSampleRate = source->sample_rate;
    }
    if (pChannelMap != NULL)
    {
        ma_channel_map_init_standard(ma_standard_channel_map_default, pChannelMap, channelMapCap, source->channels);
    }
    return MA_SUCCESS;
}

static ma_result aria_vorbis_get_cursor(ma_data_source* pDataSource, ma_uint64* pCursor)
{
    aria_vorbis_source* source = (aria_vorbis_source*)pDataSource;
    ma_int64 cursor = (ma_int64)stb_vorbis_get_sample_offset(source->vorbis) - (ma_int64)(source->leftover_frames - source->leftover_cursor);
    if (cursor < 0)
    {
        cursor = 0;
    }
    *pCursor = (ma_uint64)cursor;
    return MA_SUCCESS;
}

static ma_result aria_vorbis_get_length(ma_data_source* pDataSource, ma_uint64* pLength)
{
    aria_vorbis_source* source = (aria_vorbis_source*)pDataSource;
    unsigned int length = stb_vorbis_stream_length_in_samples(source->vorbis);
    if (length == 0)
    {
        return MA_NOT_IMPLEMENTED;
    }
    *pLength = (ma_uint64)length;
    return MA_SUCCESS;
}

static ma_result aria_vorbis_set_looping(ma_data_source* pDataSource, ma_bool32 isLooping)
{
    (void)pDataSource;
    (void)isLooping;
    return MA_NOT_IMPLEMENTED;
}

static ma_data_source_vtable g_aria_vorbis_ds_vtable =
{
    aria_vorbis_read,
    aria_vorbis_seek,
    aria_vorbis_get_data_format,
    aria_vorbis_get_cursor,
    aria_vorbis_get_length,
    aria_vorbis_set_looping,
    0
};

static ma_result aria_vorbis_source_create(stb_vorbis* vorbis, aria_vorbis_source** ppSource)
{
    stb_vorbis_info info = stb_vorbis_get_info(vorbis);
    if (info.channels <= 0 || info.channels > 254)
    {
        stb_vorbis_close(vorbis);
        return MA_INVALID_FILE;
    }
    aria_vorbis_source* source = (aria_vorbis_source*)calloc(1, sizeof(aria_vorbis_source));
    if (source == NULL)
    {
        stb_vorbis_close(vorbis);
        return MA_OUT_OF_MEMORY;
    }
    source->leftover = (float*)malloc((size_t)ARIA_VORBIS_MAX_BLOCK_FRAMES * (size_t)info.channels * sizeof(float));
    if (source->leftover == NULL)
    {
        free(source);
        stb_vorbis_close(vorbis);
        return MA_OUT_OF_MEMORY;
    }
    ma_data_source_config ds_config = ma_data_source_config_init();
    ds_config.vtable = &g_aria_vorbis_ds_vtable;
    ma_result result = ma_data_source_init(&ds_config, &source->base);
    if (result != MA_SUCCESS)
    {
        free(source->leftover);
        free(source);
        stb_vorbis_close(vorbis);
        return result;
    }
    source->vorbis = vorbis;
    source->channels = (ma_uint32)info.channels;
    source->sample_rate = info.sample_rate;
    *ppSource = source;
    return MA_SUCCESS;
}

static ma_result aria_vorbis_on_init(void* pUserData, ma_read_proc onRead, ma_seek_proc onSeek, ma_tell_proc onTell, void* pReadSeekTellUserData, const ma_decoding_backend_config* pConfig, const ma_allocation_callbacks* pAllocationCallbacks, ma_data_source** ppBackend)
{
    (void)pUserData;
    (void)pConfig;
    (void)pAllocationCallbacks;
    *ppBackend = NULL;
    if (onRead == NULL || onSeek == NULL || onTell == NULL)
    {
        return MA_INVALID_ARGS;
    }
    if (onSeek(pReadSeekTellUserData, 0, ma_seek_origin_end) != MA_SUCCESS)
    {
        return MA_INVALID_FILE;
    }
    ma_int64 size = 0;
    if (onTell(pReadSeekTellUserData, &size) != MA_SUCCESS || size <= 0)
    {
        return MA_INVALID_FILE;
    }
    if (onSeek(pReadSeekTellUserData, 0, ma_seek_origin_start) != MA_SUCCESS)
    {
        return MA_INVALID_FILE;
    }
    if (size > 1024 * 1024 * 1024)
    {
        return MA_INVALID_FILE;
    }
    unsigned char* data = (unsigned char*)malloc((size_t)size);
    if (data == NULL)
    {
        return MA_OUT_OF_MEMORY;
    }
    size_t total = 0;
    while (total < (size_t)size)
    {
        size_t got = 0;
        if (onRead(pReadSeekTellUserData, data + total, (size_t)size - total, &got) != MA_SUCCESS || got == 0)
        {
            free(data);
            return MA_INVALID_FILE;
        }
        total += got;
    }
    int error = 0;
    stb_vorbis* vorbis = stb_vorbis_open_memory(data, (int)size, &error, NULL);
    free(data);
    if (vorbis == NULL)
    {
        return MA_INVALID_FILE;
    }
    aria_vorbis_source* source = NULL;
    ma_result result = aria_vorbis_source_create(vorbis, &source);
    if (result != MA_SUCCESS)
    {
        return result;
    }
    *ppBackend = &source->base;
    return MA_SUCCESS;
}

static ma_result aria_vorbis_on_init_file(void* pUserData, const char* pFilePath, const ma_decoding_backend_config* pConfig, const ma_allocation_callbacks* pAllocationCallbacks, ma_data_source** ppBackend)
{
    (void)pUserData;
    (void)pConfig;
    (void)pAllocationCallbacks;
    *ppBackend = NULL;
    if (pFilePath == NULL)
    {
        return MA_INVALID_ARGS;
    }
    int error = 0;
    stb_vorbis* vorbis = stb_vorbis_open_filename(pFilePath, &error, NULL);
    if (vorbis == NULL)
    {
        return MA_INVALID_FILE;
    }
    aria_vorbis_source* source = NULL;
    ma_result result = aria_vorbis_source_create(vorbis, &source);
    if (result != MA_SUCCESS)
    {
        return result;
    }
    *ppBackend = &source->base;
    return MA_SUCCESS;
}

static ma_result aria_vorbis_on_init_memory(void* pUserData, const void* pData, size_t dataSize, const ma_decoding_backend_config* pConfig, const ma_allocation_callbacks* pAllocationCallbacks, ma_data_source** ppBackend)
{
    (void)pUserData;
    (void)pConfig;
    (void)pAllocationCallbacks;
    *ppBackend = NULL;
    if (pData == NULL || dataSize == 0 || dataSize > 1024 * 1024 * 1024)
    {
        return MA_INVALID_ARGS;
    }
    int error = 0;
    stb_vorbis* vorbis = stb_vorbis_open_memory((const unsigned char*)pData, (int)dataSize, &error, NULL);
    if (vorbis == NULL)
    {
        return MA_INVALID_FILE;
    }
    aria_vorbis_source* source = NULL;
    ma_result result = aria_vorbis_source_create(vorbis, &source);
    if (result != MA_SUCCESS)
    {
        return result;
    }
    *ppBackend = &source->base;
    return MA_SUCCESS;
}

static void aria_vorbis_on_uninit(void* pUserData, ma_data_source* pBackend, const ma_allocation_callbacks* pAllocationCallbacks)
{
    (void)pUserData;
    (void)pAllocationCallbacks;
    if (pBackend == NULL)
    {
        return;
    }
    aria_vorbis_source* source = (aria_vorbis_source*)pBackend;
    if (source->vorbis != NULL)
    {
        stb_vorbis_close(source->vorbis);
    }
    ma_data_source_uninit(&source->base);
    free(source->leftover);
    free(source);
}

static ma_decoding_backend_vtable g_aria_vorbis_backend_vtable =
{
    aria_vorbis_on_init,
    aria_vorbis_on_init_file,
    NULL,
    aria_vorbis_on_init_memory,
    aria_vorbis_on_uninit
};

static const ma_decoding_backend_vtable* g_aria_vorbis_backends[] = { &g_aria_vorbis_backend_vtable };

#define ARIA_CUBIC_PENDING_CAP 4096
#define ARIA_CUBIC_TAPS_BEFORE 32
#define ARIA_CUBIC_TAPS_AFTER 32
#define ARIA_CUBIC_HIST_FRAMES 32
#define ARIA_CUBIC_TAP_COUNT (ARIA_CUBIC_TAPS_BEFORE + 1 + ARIA_CUBIC_TAPS_AFTER)
#define ARIA_CUBIC_PHASES 256
#define ARIA_CUBIC_PHASE_ROWS (ARIA_CUBIC_PHASES + 1)

typedef struct
{
    ma_uint32 channels;
    double ratio;
    double outPos;
    ma_int64 base;
    ma_uint32 pendingCount;
    float* hist;
    float* pending;
    float phases[ARIA_CUBIC_PHASE_ROWS * ARIA_CUBIC_TAP_COUNT];
} aria_cubic_resampler;

static void aria_cubic_build_phase_table(aria_cubic_resampler* r)
{
    const double pi = 3.141592653589793;
    double stepScale = (r->ratio > 1.0) ? r->ratio : 1.0;
    for (int phase = 0; phase < ARIA_CUBIC_PHASE_ROWS; ++phase)
    {
        double frac = (double)phase / (double)ARIA_CUBIC_PHASES;
        float* row = r->phases + (size_t)phase * ARIA_CUBIC_TAP_COUNT;
        double sum = 0.0;
        for (int tap = -ARIA_CUBIC_TAPS_BEFORE; tap <= ARIA_CUBIC_TAPS_AFTER; ++tap)
        {
            double y = ((double)tap - frac) / stepScale;
            double wgt = 0.0;
            if (y > -32.0 && y < 32.0)
            {
                double sinc = (y < 1e-9 && y > -1e-9) ? 1.0 : sin(pi * y) / (pi * y);
                double window = 0.42 + 0.5 * cos(pi * y / 32.0) + 0.08 * cos(2.0 * pi * y / 32.0);
                wgt = sinc * window;
            }
            row[tap + ARIA_CUBIC_TAPS_BEFORE] = (float)wgt;
            sum += wgt;
        }
        if (sum != 0.0)
        {
            float inv = (float)(1.0 / sum);
            for (int t = 0; t < ARIA_CUBIC_TAP_COUNT; ++t)
            {
                row[t] *= inv;
            }
        }
    }
}

static float aria_cubic_frame_at(const aria_cubic_resampler* r, ma_int64 index, ma_uint32 channel)
{
    ma_int64 histBase = r->base - ARIA_CUBIC_HIST_FRAMES;
    if (index < r->base)
    {
        ma_int64 slot = index - histBase;
        if (slot < 0) slot = 0;
        if (slot > ARIA_CUBIC_HIST_FRAMES - 1) slot = ARIA_CUBIC_HIST_FRAMES - 1;
        return r->hist[slot * r->channels + channel];
    }
    return r->pending[(index - r->base) * (ma_int64)r->channels + channel];
}

static ma_result aria_cubic_resampler_get_heap_size(void* pUserData, const ma_resampler_config* pConfig, size_t* pHeapSizeInBytes)
{
    (void)pUserData;
    if (pConfig == NULL || pHeapSizeInBytes == NULL) return MA_INVALID_ARGS;
    *pHeapSizeInBytes = sizeof(aria_cubic_resampler) + (size_t)pConfig->channels * (ARIA_CUBIC_HIST_FRAMES + ARIA_CUBIC_PENDING_CAP) * sizeof(float);
    return MA_SUCCESS;
}

static ma_result aria_cubic_resampler_init(void* pUserData, const ma_resampler_config* pConfig, void* pHeap, ma_resampling_backend** ppBackend)
{
    (void)pUserData;
    if (pConfig == NULL || pHeap == NULL || ppBackend == NULL) return MA_INVALID_ARGS;
    if (pConfig->format != ma_format_f32 || pConfig->channels == 0 || pConfig->sampleRateIn == 0 || pConfig->sampleRateOut == 0) return MA_INVALID_ARGS;
    aria_cubic_resampler* r = (aria_cubic_resampler*)pHeap;
    memset(r, 0, sizeof(*r));
    r->channels = pConfig->channels;
    r->ratio = (double)pConfig->sampleRateIn / (double)pConfig->sampleRateOut;
    r->outPos = 0.0;
    r->base = 0;
    r->hist = (float*)((char*)pHeap + sizeof(aria_cubic_resampler));
    r->pending = r->hist + (size_t)pConfig->channels * ARIA_CUBIC_HIST_FRAMES;
    memset(r->hist, 0, (size_t)pConfig->channels * ARIA_CUBIC_HIST_FRAMES * sizeof(float));
    aria_cubic_build_phase_table(r);
    *ppBackend = (ma_resampling_backend*)r;
    return MA_SUCCESS;
}

static void aria_cubic_resampler_uninit(void* pUserData, ma_resampling_backend* pBackend, const ma_allocation_callbacks* pAllocationCallbacks)
{
    (void)pUserData;
    (void)pBackend;
    (void)pAllocationCallbacks;
}

static ma_result aria_cubic_resampler_process(void* pUserData, ma_resampling_backend* pBackend, const void* pFramesIn, ma_uint64* pFrameCountIn, void* pFramesOut, ma_uint64* pFrameCountOut)
{
    (void)pUserData;
    aria_cubic_resampler* r = (aria_cubic_resampler*)pBackend;
    const float* in = (const float*)pFramesIn;
    float* out = (float*)pFramesOut;
    ma_uint64 inCount = (pFrameCountIn != NULL) ? *pFrameCountIn : 0;
    ma_uint64 outCap = (pFrameCountOut != NULL) ? *pFrameCountOut : 0;
    if (r == NULL) return MA_INVALID_ARGS;
    ma_uint64 consumed = 0;
    if (in != NULL && inCount > 0)
    {
        ma_uint64 space = (ma_uint64)ARIA_CUBIC_PENDING_CAP - r->pendingCount;
        consumed = (inCount < space) ? inCount : space;
        memcpy(r->pending + (size_t)r->pendingCount * r->channels, in, (size_t)consumed * r->channels * sizeof(float));
        r->pendingCount += (ma_uint32)consumed;
    }
    ma_uint64 produced = 0;
    ma_int64 lastAvailable = r->base + (ma_int64)r->pendingCount - 1;
    ma_uint32 channels = r->channels;
    while (produced < outCap)
    {
        ma_int64 i = (ma_int64)r->outPos;
        if (i + ARIA_CUBIC_TAPS_AFTER > lastAvailable) break;
        double frac = r->outPos - (double)i;
        double phasePos = frac * (double)ARIA_CUBIC_PHASES;
        int p0 = (int)phasePos;
        float alpha = (float)(phasePos - (double)p0);
        const float* rowA = r->phases + (size_t)p0 * ARIA_CUBIC_TAP_COUNT;
        const float* rowB = r->phases + (size_t)(p0 + 1) * ARIA_CUBIC_TAP_COUNT;
        int histTaps = (int)(r->base - i + ARIA_CUBIC_TAPS_BEFORE);
        if (histTaps < 0) histTaps = 0;
        if (histTaps > ARIA_CUBIC_TAP_COUNT) histTaps = ARIA_CUBIC_TAP_COUNT;
#if defined(__SSE2__)
        if (channels == 2 && histTaps == 0)
        {
            const float* pf = r->pending + (size_t)(i - ARIA_CUBIC_TAPS_BEFORE - r->base) * 2;
            __m128 alpha4 = _mm_set1_ps(alpha);
            __m128 acc = _mm_setzero_ps();
            int t = 0;
            for (; t + 4 <= ARIA_CUBIC_TAP_COUNT; t += 4)
            {
                __m128 wa = _mm_loadu_ps(rowA + t);
                __m128 wb = _mm_loadu_ps(rowB + t);
                __m128 w4 = _mm_add_ps(wa, _mm_mul_ps(alpha4, _mm_sub_ps(wb, wa)));
                __m128 lo = _mm_unpacklo_ps(w4, w4);
                __m128 hi = _mm_unpackhi_ps(w4, w4);
                __m128 s0 = _mm_loadu_ps(pf + t * 2);
                __m128 s1 = _mm_loadu_ps(pf + (t + 2) * 2);
                acc = _mm_add_ps(acc, _mm_mul_ps(lo, s0));
                acc = _mm_add_ps(acc, _mm_mul_ps(hi, s1));
            }
            __m128 halves = _mm_shuffle_ps(acc, acc, _MM_SHUFFLE(1, 0, 3, 2));
            __m128 total = _mm_add_ps(acc, halves);
            float left = _mm_cvtss_f32(total);
            float right = _mm_cvtss_f32(_mm_shuffle_ps(total, total, _MM_SHUFFLE(1, 1, 1, 1)));
            for (; t < ARIA_CUBIC_TAP_COUNT; ++t)
            {
                float w = rowA[t] + alpha * (rowB[t] - rowA[t]);
                left += w * pf[t * 2];
                right += w * pf[t * 2 + 1];
            }
            out[produced * 2] = left;
            out[produced * 2 + 1] = right;
        }
        else
#endif
        {
            float weights[ARIA_CUBIC_TAP_COUNT];
            for (int t = 0; t < ARIA_CUBIC_TAP_COUNT; ++t)
            {
                weights[t] = rowA[t] + alpha * (rowB[t] - rowA[t]);
            }
            ma_int64 histBase = r->base - ARIA_CUBIC_HIST_FRAMES;
            for (ma_uint32 ch = 0; ch < channels; ++ch)
            {
                float acc = 0.0f;
                for (int t = 0; t < histTaps; ++t)
                {
                    ma_int64 slot = i - ARIA_CUBIC_TAPS_BEFORE + t - histBase;
                    if (slot < 0) slot = 0;
                    if (slot > ARIA_CUBIC_HIST_FRAMES - 1) slot = ARIA_CUBIC_HIST_FRAMES - 1;
                    acc += weights[t] * r->hist[slot * channels + ch];
                }
                const float* pf = r->pending + ((i - ARIA_CUBIC_TAPS_BEFORE - r->base) + histTaps) * (ma_int64)channels + ch;
                for (int t = histTaps; t < ARIA_CUBIC_TAP_COUNT; ++t)
                {
                    acc += weights[t] * (*pf);
                    pf += channels;
                }
                out[produced * channels + ch] = acc;
            }
        }
        produced += 1;
        r->outPos += r->ratio;
    }
    ma_int64 dropTo = (ma_int64)r->outPos - ARIA_CUBIC_TAPS_BEFORE;
    if (dropTo > r->base)
    {
        ma_int64 drop = dropTo - r->base;
        if (drop > (ma_int64)r->pendingCount) drop = (ma_int64)r->pendingCount;
        if (drop > 0)
        {
            for (ma_uint32 ch = 0; ch < r->channels; ++ch)
            {
                for (int slot = 0; slot < ARIA_CUBIC_HIST_FRAMES; ++slot)
                {
                    r->hist[slot * r->channels + ch] = aria_cubic_frame_at(r, r->base + drop - ARIA_CUBIC_HIST_FRAMES + slot, ch);
                }
            }
            ma_uint32 remaining = r->pendingCount - (ma_uint32)drop;
            memmove(r->pending, r->pending + (size_t)drop * r->channels, (size_t)remaining * r->channels * sizeof(float));
            r->pendingCount = remaining;
            r->base += drop;
        }
    }
    if (pFrameCountIn != NULL) *pFrameCountIn = consumed;
    if (pFrameCountOut != NULL) *pFrameCountOut = produced;
    return MA_SUCCESS;
}

static ma_result aria_cubic_resampler_set_rate(void* pUserData, ma_resampling_backend* pBackend, ma_uint32 sampleRateIn, ma_uint32 sampleRateOut)
{
    (void)pUserData;
    aria_cubic_resampler* r = (aria_cubic_resampler*)pBackend;
    if (r == NULL || sampleRateOut == 0) return MA_INVALID_ARGS;
    r->ratio = (double)sampleRateIn / (double)sampleRateOut;
    aria_cubic_build_phase_table(r);
    return MA_SUCCESS;
}

static ma_uint64 aria_cubic_resampler_get_input_latency(void* pUserData, const ma_resampling_backend* pBackend)
{
    (void)pUserData;
    (void)pBackend;
    return ARIA_CUBIC_TAPS_AFTER;
}

static ma_result aria_cubic_resampler_get_required_input_frame_count(void* pUserData, const ma_resampling_backend* pBackend, ma_uint64 outputFrameCount, ma_uint64* pInputFrameCount)
{
    (void)pUserData;
    const aria_cubic_resampler* r = (const aria_cubic_resampler*)pBackend;
    if (r == NULL || pInputFrameCount == NULL) return MA_INVALID_ARGS;
    *pInputFrameCount = (ma_uint64)((double)outputFrameCount * r->ratio) + 4;
    return MA_SUCCESS;
}

static ma_result aria_cubic_resampler_get_expected_output_frame_count(void* pUserData, const ma_resampling_backend* pBackend, ma_uint64 inputFrameCount, ma_uint64* pOutputFrameCount)
{
    (void)pUserData;
    const aria_cubic_resampler* r = (const aria_cubic_resampler*)pBackend;
    if (r == NULL || pOutputFrameCount == NULL) return MA_INVALID_ARGS;
    *pOutputFrameCount = (r->ratio > 0.0) ? (ma_uint64)((double)inputFrameCount / r->ratio) : 0;
    return MA_SUCCESS;
}

static ma_result aria_cubic_resampler_reset(void* pUserData, ma_resampling_backend* pBackend)
{
    (void)pUserData;
    aria_cubic_resampler* r = (aria_cubic_resampler*)pBackend;
    if (r == NULL) return MA_INVALID_ARGS;
    r->outPos = 0.0;
    r->base = 0;
    r->pendingCount = 0;
    memset(r->hist, 0, (size_t)r->channels * ARIA_CUBIC_HIST_FRAMES * sizeof(float));
    return MA_SUCCESS;
}

static ma_resampling_backend_vtable g_aria_cubic_resampler_vtable =
{
    aria_cubic_resampler_get_heap_size,
    aria_cubic_resampler_init,
    aria_cubic_resampler_uninit,
    aria_cubic_resampler_process,
    aria_cubic_resampler_set_rate,
    aria_cubic_resampler_get_input_latency,
    NULL,
    aria_cubic_resampler_get_required_input_frame_count,
    aria_cubic_resampler_get_expected_output_frame_count,
    aria_cubic_resampler_reset
};

struct aria_decoder
{
    ma_decoder decoder;
};

static int aria_decoder_open_impl(const void* path, int wide, int sample_rate, int channels, aria_decoder** out_decoder)
{
    if (out_decoder == NULL || path == NULL)
    {
        return -1;
    }
    *out_decoder = NULL;
    aria_decoder* decoder = (aria_decoder*)calloc(1, sizeof(aria_decoder));
    if (decoder == NULL)
    {
        return MA_OUT_OF_MEMORY;
    }
    ma_decoder_config config = ma_decoder_config_init(ma_format_f32, (ma_uint32)channels, (ma_uint32)sample_rate);
    config.resampling.algorithm = ma_resample_algorithm_custom;
    config.resampling.pBackendVTable = &g_aria_cubic_resampler_vtable;
    config.resampling.pBackendUserData = NULL;
    config.ppCustomBackendVTables = (ma_decoding_backend_vtable**)g_aria_vorbis_backends;
    config.customBackendCount = 1;
    config.pCustomBackendUserData = NULL;
    ma_result result = wide
        ? ma_decoder_init_file_w((const wchar_t*)path, &config, &decoder->decoder)
        : ma_decoder_init_file((const char*)path, &config, &decoder->decoder);
    if (result != MA_SUCCESS)
    {
        free(decoder);
        return (int)result;
    }
    *out_decoder = decoder;
    return 0;
}

ARIA_EXPORT int aria_decoder_open(const char* path, int sample_rate, int channels, aria_decoder** out_decoder)
{
    return aria_decoder_open_impl(path, 0, sample_rate, channels, out_decoder);
}

ARIA_EXPORT int aria_decoder_open_w(const wchar_t* path, int sample_rate, int channels, aria_decoder** out_decoder)
{
    return aria_decoder_open_impl(path, 1, sample_rate, channels, out_decoder);
}

ARIA_EXPORT int aria_decoder_read(aria_decoder* decoder, float* out, int frame_count)
{
    if (decoder == NULL || out == NULL || frame_count <= 0)
    {
        return 0;
    }
    ma_uint64 frames_read = 0;
    ma_result result = ma_decoder_read_pcm_frames(&decoder->decoder, out, (ma_uint64)frame_count, &frames_read);
    if (result != MA_SUCCESS && result != MA_AT_END)
    {
        return 0;
    }
    if (frames_read > (ma_uint64)frame_count)
    {
        frames_read = (ma_uint64)frame_count;
    }
    return (int)frames_read;
}

ARIA_EXPORT int aria_decoder_seek(aria_decoder* decoder, int64_t frame_index)
{
    if (decoder == NULL || frame_index < 0)
    {
        return -1;
    }
    return (int)ma_decoder_seek_to_pcm_frame(&decoder->decoder, (ma_uint64)frame_index);
}

ARIA_EXPORT void aria_decoder_close(aria_decoder* decoder)
{
    if (decoder == NULL)
    {
        return;
    }
    ma_decoder_uninit(&decoder->decoder);
    free(decoder);
}

#include "aria_capture.inc"
