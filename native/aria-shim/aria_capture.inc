
struct aria_capture {
    ma_device device;
    float* ring;
    int capacity_frames;
    int channels;
    _Atomic int64_t write_index;
    _Atomic int64_t read_index;
};

static void capture_data_callback(ma_device* device, void* output, const void* input, ma_uint32 frame_count)
{
    (void)output;
    aria_capture* capture = (aria_capture*)device->pUserData;
    if (capture == NULL || input == NULL || frame_count == 0)
    {
        return;
    }
    const float* source = (const float*)input;
    int64_t write = atomic_load_explicit(&capture->write_index, memory_order_relaxed);
    int channels = capture->channels;
    int capacity = capture->capacity_frames;
    for (ma_uint32 frame = 0; frame < frame_count; frame++)
    {
        int64_t slot = (write + (int64_t)frame) % capacity;
        memcpy(capture->ring + slot * channels, source + (size_t)frame * channels, (size_t)channels * sizeof(float));
    }
    atomic_store_explicit(&capture->write_index, write + (int64_t)frame_count, memory_order_release);
}

ARIA_EXPORT int aria_input_count(void)
{
    ma_context context;
    if (ma_context_init(NULL, 0, NULL, &context) != MA_SUCCESS)
    {
        return -1;
    }
    ma_device_info* infos = NULL;
    ma_uint32 count = 0;
    int result = -1;
    if (ma_context_get_devices(&context, NULL, NULL, &infos, &count) == MA_SUCCESS)
    {
        result = (int)count;
    }
    ma_context_uninit(&context);
    return result;
}

ARIA_EXPORT int aria_input_info(int index, char* out_name, int name_capacity, unsigned char* out_id, int id_len, int* out_default)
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
    if (ma_context_get_devices(&context, NULL, NULL, &infos, &count) == MA_SUCCESS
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

ARIA_EXPORT int aria_capture_create(int sample_rate, int channels, int seconds_capacity, const unsigned char* device_id, int device_id_len, aria_capture** out_capture)
{
    if (out_capture == NULL)
    {
        return -1;
    }
    *out_capture = NULL;
    if (sample_rate <= 0 || channels <= 0 || channels > 8 || seconds_capacity <= 0)
    {
        return -1;
    }
    if (device_id != NULL && device_id_len != (int)sizeof(ma_device_id))
    {
        return -1;
    }
    aria_capture* capture = (aria_capture*)calloc(1, sizeof(aria_capture));
    if (capture == NULL)
    {
        return -2;
    }
    int capacity = sample_rate * seconds_capacity;
    while (capacity < sample_rate)
    {
        capacity *= 2;
    }
    capture->ring = (float*)calloc((size_t)capacity * (size_t)channels, sizeof(float));
    if (capture->ring == NULL)
    {
        free(capture);
        return -2;
    }
    capture->capacity_frames = capacity;
    capture->channels = channels;
    atomic_init(&capture->write_index, 0);
    atomic_init(&capture->read_index, 0);

    ma_device_config config = ma_device_config_init(ma_device_type_capture);
    ma_device_id id;
    if (device_id != NULL)
    {
        memcpy(&id, device_id, sizeof(ma_device_id));
        config.capture.pDeviceID = &id;
    }
    config.capture.format = ma_format_f32;
    config.capture.channels = (ma_uint32)channels;
    config.sampleRate = (ma_uint32)sample_rate;
    config.periodSizeInFrames = 1024;
    config.dataCallback = capture_data_callback;
    config.pUserData = capture;

    ma_result init_result = ma_device_init(NULL, &config, &capture->device);
    if (init_result != MA_SUCCESS)
    {
        free(capture->ring);
        free(capture);
        return (int)init_result;
    }
    *out_capture = capture;
    return 0;
}

ARIA_EXPORT int aria_capture_start(aria_capture* capture)
{
    if (capture == NULL)
    {
        return -1;
    }
    return (int)ma_device_start(&capture->device);
}

ARIA_EXPORT int aria_capture_stop(aria_capture* capture)
{
    if (capture == NULL)
    {
        return -1;
    }
    return (int)ma_device_stop(&capture->device);
}

ARIA_EXPORT void aria_capture_destroy(aria_capture* capture)
{
    if (capture == NULL)
    {
        return;
    }
    ma_device_uninit(&capture->device);
    free(capture->ring);
    free(capture);
}

ARIA_EXPORT int aria_capture_read(aria_capture* capture, float* out, int frame_count)
{
    if (capture == NULL || out == NULL || frame_count <= 0)
    {
        return 0;
    }
    int64_t write = atomic_load_explicit(&capture->write_index, memory_order_acquire);
    int64_t read = atomic_load_explicit(&capture->read_index, memory_order_relaxed);
    int64_t available = write - read;
    if (available <= 0)
    {
        return 0;
    }
    if (available > (int64_t)capture->capacity_frames)
    {
        read = write - capture->capacity_frames;
        available = capture->capacity_frames;
    }
    int to_read = available < frame_count ? (int)available : frame_count;
    int channels = capture->channels;
    int capacity = capture->capacity_frames;
    for (int frame = 0; frame < to_read; frame++)
    {
        int64_t slot = (read + frame) % capacity;
        memcpy(out + (size_t)frame * channels, capture->ring + slot * channels, (size_t)channels * sizeof(float));
    }
    atomic_store_explicit(&capture->read_index, read + to_read, memory_order_release);
    return to_read;
}
