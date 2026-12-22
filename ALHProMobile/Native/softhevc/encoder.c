// Low-delay, one input / one output. The calling muxer owns audio, rotation and PTS.
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include "kvazaar.h"
#define API __attribute__((visibility("default")))

typedef struct {
    const kvz_api *api;
    kvz_encoder *encoder;
    int width, height;
    int64_t next;
    uint8_t *data;
    uint32_t capacity;
} writer;

API void alh_hevc_close(writer *w) {
    if (!w) return;
    if (w->encoder) w->api->encoder_close(w->encoder);
    free(w->data);
    free(w);
}

// Annex B, owned by writer until the next call or close.
static int collect(writer *w, kvz_data_chunk *head, uint32_t count, const uint8_t **out) {
    int result = -1;
    if (!head || !count || count > INT32_MAX) goto done;
    if (count > w->capacity) {
        uint8_t *buf = realloc(w->data, count);
        if (!buf) goto done;
        w->data = buf;
        w->capacity = count;
    }
    uint32_t offset = 0;
    for (kvz_data_chunk *p = head; p; p = p->next) {
        if (p->len > count - offset || p->len > sizeof(p->data)) goto done;
        memcpy(w->data + offset, p->data, p->len);
        offset += p->len;
    }
    if (offset != count) goto done;
    *out = w->data;
    result = (int)count;
done:
    if (head) w->api->chunk_free(head);
    return result;
}

API int alh_hevc_api(void) { return kvz_api_get(8) ? 1 : 0; }

API writer *alh_hevc_open(int width, int height, int fps, int qp, int threads,
                          int hd, int full, const uint8_t **headers, int *length) {
    if (width < 2 || height < 2 || (width | height) & 1 ||
        width > 16888 || height > 16888 || fps < 1 || fps > 240 ||
        qp < 0 || qp > 51 || threads < 1 || threads > 4 || !headers || !length)
        return NULL;
    int64_t pixels = (int64_t)width * height;
    if (pixels > 35651584 || pixels * fps > 4278190080LL) return NULL;
    const kvz_api *api = kvz_api_get(8);
    if (!api) return NULL;
    writer *w = calloc(1, sizeof(*w));
    if (!w) return NULL;
    w->api = api;
    w->width = width;
    w->height = height;
    kvz_config *cfg = api->config_alloc();
    if (!cfg || !api->config_init(cfg)) goto fail;
    cfg->enable_logging_output = 0;
    if (!api->config_parse(cfg, "preset", "ultrafast") ||
        !api->config_parse(cfg, "gop", "0")) goto fail;
    cfg->width = width;
    cfg->height = height;
    cfg->framerate_num = fps;
    cfg->framerate_denom = 1;
    cfg->framerate = fps;
    cfg->threads = threads;
    cfg->wpp = 1;
    cfg->owf = 0;
    cfg->ref_frames = 1;
    cfg->open_gop = 0;
    cfg->bipred = 0;
    cfg->intra_period = fps * 2;
    cfg->vps_period = -1;
    cfg->aud_enable = 0;
    cfg->add_encoder_info = 0;
    cfg->hash = KVZ_HASH_NONE;
    cfg->qp = qp;
    cfg->vui.fullrange = full != 0;
    cfg->vui.colorprim = cfg->vui.colormatrix = hd ? 1 : 6;
    cfg->vui.transfer = 1;
    int64_t samples = pixels * fps;
    int side = width > height ? width : height;
    if (pixels <= 2228224 && side <= 4222 && samples <= 133693440) cfg->level = 41;
    else if (pixels <= 8912896 && side <= 8444 && samples <= 1069547520)
        cfg->level = samples <= 267386880 ? 50 : samples <= 534773760 ? 51 : 52;
    else cfg->level = samples <= 1069547520 ? 60 : samples <= 2139095040 ? 61 : 62;
    cfg->high_tier = 1;
    cfg->force_level = 0;
    w->encoder = api->encoder_open(cfg);
    if (!w->encoder) goto fail;
    kvz_data_chunk *head = NULL;
    uint32_t count = 0;
    if (!api->encoder_headers(w->encoder, &head, &count)) {
        if (head) api->chunk_free(head);
        goto fail;
    }
    *length = collect(w, head, count, headers);
    if (*length <= 0) goto fail;
    api->config_destroy(cfg);
    return w;
fail:
    if (cfg) api->config_destroy(cfg);
    alh_hevc_close(w);
    return NULL;
}

static void copy_plane(uint8_t *dst, int stride, int rows, const uint8_t *src, int width, int height) {
    for (int y = 0; y < rows; y++) {
        const uint8_t *line = src + (y < height ? y : height - 1) * width;
        memcpy(dst, line, width);
        if (stride > width) memset(dst + width, line[width - 1], stride - width);
        dst += stride;
    }
}

API int alh_hevc_encode(writer *w, const uint8_t *input, int length, const uint8_t **out, int *key) {
    if (!w || !input || !out || !key) return -1;
    int width = w->width, height = w->height, pixels = width * height;
    if (length < pixels * 3 / 2) return -1;
    // Kvazaar expects the storage to be padded to a multiple of the minimum CU.
    // Real (even) dimensions are signalled via the SPS conformance window.
    kvz_picture *pic = w->api->picture_alloc((width+7)&~7, (height+7)&~7);
    if (!pic) return -1;
    pic->pts = w->next++;
    copy_plane(pic->y, pic->stride, pic->height, input, width, height);
    copy_plane(pic->u, pic->stride/2, pic->height/2, input + pixels, width/2, height/2);
    copy_plane(pic->v, pic->stride/2, pic->height/2, input + pixels + pixels/4, width/2, height/2);
    kvz_frame_info info = {0};
    kvz_data_chunk *head = NULL;
    uint32_t count = 0;
    int ok = w->api->encoder_encode(w->encoder, pic, &head, &count, NULL, NULL, &info);
    w->api->picture_free(pic);
    if (!ok || !head) {
        if (head) w->api->chunk_free(head);
        return -1;
    }
    *key = info.nal_unit_type >= 16 && info.nal_unit_type <= 21;
    return collect(w, head, count, out);
}
