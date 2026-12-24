// alh_ncnn.cpp — ncnn core for ALH iOS: photo/video upscale + RIFE interp.
//
// Semantics ported from upstream ALH-Pro-Mobile (GPL-3.0):
//   Services/UpscaleService.cs  (ModelList, tiling margins, CUGAN residual)
//   Services/RifeService.cs     (padding, timestep plane, edge replicate)
//   Services/RifePolicy.cs      (quality plan / half-res-flow plan)
//   Services/RifeModelSpec.cs   (model files, half-res-flow param variant)
//   Services/NcnnNet.cs         (option setup, rife.Warp registration)
//   Native/rife_warp/*          (warp sampling semantics; shader MIT,
//                                nihui/rife-ncnn-vulkan, see warp.comp note)
// Portable C++17, no Apple headers; also built by native_tests/ on Linux.
#include "alh_engine.h"

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <memory>
#include <mutex>
#include <string>
#include <thread>
#include <unordered_map>
#include <unordered_set>
#include <utility>
#include <vector>

#include <ncnn/cpu.h>
#include <ncnn/gpu.h>
#include <ncnn/layer.h>
#include <ncnn/net.h>
#include <ncnn/pipeline.h>

namespace {

// ---------------------------------------------------------------- models

struct ModelSpec {
    const char* param;
    const char* bin;
    const char* x2_param; // nullptr if none
    const char* x2_bin;
    bool residual;        // Real-CUGAN: output is delta over nearest 4x
    int prepad;           // reflect101 pre-pad per side (CUGAN: 19)
    int tile_cap;         // model tile input cap, 0 = none
    int margin;           // tile overlap context per side
};

// UpscaleService.ModelList (photo 0..4). Video kind uses index 0/1 of the
// same list (general / anime), matching VideoModelIndex upstream.
const ModelSpec kPhotoModels[6] = {
    {"upx/realesr_general_x4v3.ncnn.param", "upx/realesr_general_x4v3.ncnn.bin",
     nullptr, nullptr, false, 0, 0, 32},
    {"upx/realesr_animevideov3_x4.ncnn.param", "upx/realesr_animevideov3_x4.ncnn.bin",
     "upx/realesr_animevideov3_x2.ncnn.param", "upx/realesr_animevideov3_x4.ncnn.bin",
     false, 0, 0, 24},
    {"upx/lsdir_compact_r3_x4.ncnn.param", "upx/lsdir_compact_r3_x4.ncnn.bin",
     nullptr, nullptr, false, 0, 0, 32},
    {"upx/realesr_cugan_up4x_denoise3x.ncnn.param",
     "upx/realesr_cugan_up4x_denoise3x.ncnn.bin",
     nullptr, nullptr, true, 19, 384, 32},
    {"upx/realesrgan-x4plus.param", "upx/realesrgan-x4plus.bin",
     nullptr, nullptr, false, 0, 192, 32},
    // 1.1.1 动漫轻量 ArtCNN C4F32_DS: native x4 + x2 graphs.
    {"upx/artcnn_c4f32_ds_x4.ncnn.param", "upx/artcnn_c4f32_ds_x4.ncnn.bin",
     "upx/artcnn_c4f32_ds_x2.ncnn.param", "upx/artcnn_c4f32_ds_x2.ncnn.bin",
     false, 0, 0, 16},
};
// Video-only general 2x graph (4x trunk + in-graph bicubic halving).
const char* kGeneralVideoX2Param = "upx/realesr_general_x4v3_video_x2.ncnn.param";

struct RifeSpec {
    const char* param;
    const char* half_param;
    const char* bin;
};
const RifeSpec kRifeModels[2] = {
    {"video/rife413_flownet.param", "video/rife413_halfresflow.param",
     "video/rife413_flownet.bin"},
    {"video/rife46.param", "video/rife46_halfresflow.param", "video/rife46.bin"},
};

constexpr int kDefaultTileCap = 512; // upstream: device-tier TileInput

// ------------------------------------------------------------------ state

struct NetEntry {
    std::unique_ptr<ncnn::Net> net;
    bool gpu = false;
    std::string in_name;
    std::string out_name;
    std::mutex run_mu; // upstream serializes runs per net
};

std::mutex g_mu;
std::string g_model_dir;
int g_backend_mode = 0; // 0 auto, 1 gpu, 2 cpu
int g_threads = 0;      // 0 auto
std::atomic<int> g_backend_active{0};
std::unordered_map<std::string, std::shared_ptr<NetEntry>> g_nets;
std::unordered_set<std::string> g_gpu_dead; // param paths whose GPU path failed
bool g_gpu_instance_tried = false;
int g_gpu_count = 0;

int resolve_threads() {
    if (g_threads > 0) return g_threads;
    int big = ncnn::get_big_cpu_count();
    int n = big > 0 ? big : ncnn::get_cpu_count();
    return std::max(1, std::min(n, 8));
}

bool file_exists(const std::string& p) {
    FILE* f = std::fopen(p.c_str(), "rb");
    if (!f) return false;
    std::fclose(f);
    return true;
}

// model_dir may point at the bundle dir (containing models/upx|video) or
// directly at the models/ dir (containing upx|video); accept both.
std::string resolve_model_file(const char* rel) {
    std::string dir;
    {
        std::lock_guard<std::mutex> lk(g_mu);
        dir = g_model_dir;
    }
    if (dir.empty()) return "";
    if (dir.back() == '/') dir.pop_back();
    std::string a = dir + "/" + rel;
    if (file_exists(a)) return a;
    std::string b = dir + "/models/" + rel;
    if (file_exists(b)) return b;
    return a; // report the primary candidate on failure
}

// ------------------------------------------------------------- rife.Warp
// CPU sampling follows upstream rife_warp_core.c exactly, including the
// alpha/beta computed against the *clamped* x0/y0 (nihui warp semantics).

void warp_rows(const float* image, size_t image_cstep, const float* flow,
               size_t flow_cstep, float* out, size_t out_cstep, int w, int h,
               int channels, int row_begin, int row_end) {
    for (int row = row_begin; row < row_end; row++) {
        const int q = row / h;
        const int y = row - q * h;
        const float* img = image + (size_t)q * image_cstep;
        float* outrow = out + (size_t)q * out_cstep + (size_t)y * w;
        const float* fx = flow + (size_t)y * w;
        const float* fy = flow + flow_cstep + (size_t)y * w;
        for (int x = 0; x < w; x++) {
            const float sx = (float)x + fx[x];
            const float sy = (float)y + fy[x];
            int x0 = (int)std::floor(sx), y0 = (int)std::floor(sy);
            int x1 = x0 + 1, y1 = y0 + 1;
            x0 = std::max(0, std::min(x0, w - 1));
            y0 = std::max(0, std::min(y0, h - 1));
            x1 = std::max(0, std::min(x1, w - 1));
            y1 = std::max(0, std::min(y1, h - 1));
            const float alpha = sx - (float)x0;
            const float beta = sy - (float)y0;
            const float* r0 = img + (size_t)y0 * w;
            const float* r1 = img + (size_t)y1 * w;
            const float v4 = r0[x0] * (1.f - alpha) + r0[x1] * alpha;
            const float v5 = r1[x0] * (1.f - alpha) + r1[x1] * alpha;
            outrow[x] = v4 * (1.f - beta) + v5 * beta;
        }
    }
}

#if NCNN_VULKAN
// MIT-licensed shader from nihui/rife-ncnn-vulkan (warp.comp), same text as
// upstream Native/rife_warp/warp.comp; sfp/afp macros adapt to fp16/fp32.
const char* kWarpShader = R"GLSL(
#version 450
#if NCNN_fp16_storage
#extension GL_EXT_shader_16bit_storage: require
#endif
#if NCNN_fp16_arithmetic
#extension GL_EXT_shader_explicit_arithmetic_types_float16: require
#endif
layout (binding = 0) readonly buffer image_blob { sfp image_blob_data[]; };
layout (binding = 1) readonly buffer flow_blob { sfp flow_blob_data[]; };
layout (binding = 2) writeonly buffer top_blob { sfp top_blob_data[]; };
layout (push_constant) uniform parameter { int w; int h; int c; int cstep; } p;
void main()
{
    int gx = int(gl_GlobalInvocationID.x);
    int gy = int(gl_GlobalInvocationID.y);
    int gz = int(gl_GlobalInvocationID.z);
    if (gx >= p.w || gy >= p.h || gz >= p.c) return;
    afp flow_x = buffer_ld1(flow_blob_data, gy * p.w + gx);
    afp flow_y = buffer_ld1(flow_blob_data, p.cstep + gy * p.w + gx);
    afp sample_x = afp(gx) + flow_x;
    afp sample_y = afp(gy) + flow_y;
    afp v;
    {
        int x0 = int(floor(sample_x));
        int y0 = int(floor(sample_y));
        int x1 = x0 + 1;
        int y1 = y0 + 1;
        x0 = clamp(x0, 0, p.w - 1);
        y0 = clamp(y0, 0, p.h - 1);
        x1 = clamp(x1, 0, p.w - 1);
        y1 = clamp(y1, 0, p.h - 1);
        afp alpha = sample_x - afp(x0);
        afp beta = sample_y - afp(y0);
        afp v0 = buffer_ld1(image_blob_data, gz * p.cstep + y0 * p.w + x0);
        afp v1 = buffer_ld1(image_blob_data, gz * p.cstep + y0 * p.w + x1);
        afp v2 = buffer_ld1(image_blob_data, gz * p.cstep + y1 * p.w + x0);
        afp v3 = buffer_ld1(image_blob_data, gz * p.cstep + y1 * p.w + x1);
        afp v4 = v0 * (afp(1.f) - alpha) + v1 * alpha;
        afp v5 = v2 * (afp(1.f) - alpha) + v3 * alpha;
        v = v4 * (afp(1.f) - beta) + v5 * beta;
    }
    buffer_st1(top_blob_data, gz * p.cstep + gy * p.w + gx, v);
}
)GLSL";
#endif

class RifeWarp : public ncnn::Layer {
public:
    RifeWarp() {
#if NCNN_VULKAN
        support_vulkan = true;
#endif
        support_packing = false;
        support_vulkan_packing = false;
        support_inplace = false;
        one_blob_only = false;
    }
    ~RifeWarp() override {
#if NCNN_VULKAN
        delete pipeline_warp_;
#endif
    }
    int load_param(const ncnn::ParamDict& pd) override {
        bilinear_ = pd.get(0, 2);
        return 0;
    }
    int create_pipeline(const ncnn::Option& opt) override {
#if NCNN_VULKAN
        if (!vkdev) return 0;
        std::vector<uint32_t> spirv;
        if (ncnn::compile_spirv_module(kWarpShader, opt, spirv) != 0)
            return -1;
        pipeline_warp_ = new ncnn::Pipeline(vkdev);
        pipeline_warp_->set_optimal_local_size_xyz();
        std::vector<ncnn::vk_specialization_type> spec;
        int ret = pipeline_warp_->create(spirv.data(), spirv.size() * 4, spec);
        if (ret != 0) {
            delete pipeline_warp_;
            pipeline_warp_ = nullptr;
            return ret;
        }
#endif
        (void)opt;
        return 0;
    }
    int destroy_pipeline(const ncnn::Option& opt) override {
#if NCNN_VULKAN
        delete pipeline_warp_;
        pipeline_warp_ = nullptr;
#endif
        (void)opt;
        return 0;
    }
    int forward(const std::vector<ncnn::Mat>& bottom,
                std::vector<ncnn::Mat>& top,
                const ncnn::Option& opt) const override {
        if (bottom.size() < 2 || top.empty()) return -1;
        const ncnn::Mat& image = bottom[0];
        const ncnn::Mat& flow = bottom[1];
        if (image.dims != 3 || flow.dims != 3) return -1;
        const int w = image.w, h = image.h, c = image.c;
        if (w <= 0 || h <= 0 || c <= 0) return -1;
        if (flow.w != w || flow.h != h || flow.c < 2) return -1;
        if (image.elempack != 1 || flow.elempack != 1) return -1;
        if (image.elemsize != 4u || flow.elemsize != 4u) return -1;
        ncnn::Mat& out = top[0];
        out.create(w, h, c, (size_t)4u, opt.blob_allocator);
        if (out.empty()) return -100;
        const float* img = (const float*)image.data;
        const float* fl = (const float*)flow.data;
        float* dst = (float*)out.data;
        const int rows = c * h;
        int workers = std::max(1, opt.num_threads);
        if (workers > 1 && (long long)w * rows >= 262144) {
            workers = std::min(workers, rows);
            std::vector<std::thread> pool;
            pool.reserve(workers - 1);
            for (int i = 1; i < workers; i++) {
                int b = (int)((long long)rows * i / workers);
                int e = (int)((long long)rows * (i + 1) / workers);
                pool.emplace_back([=]() {
                    warp_rows(img, image.cstep, fl, flow.cstep, dst,
                              out.cstep, w, h, c, b, e);
                });
            }
            warp_rows(img, image.cstep, fl, flow.cstep, dst, out.cstep, w, h,
                      c, 0, (int)((long long)rows / workers));
            for (auto& t : pool) t.join();
        } else {
            warp_rows(img, image.cstep, fl, flow.cstep, dst, out.cstep, w, h,
                      c, 0, rows);
        }
        return 0;
    }
#if NCNN_VULKAN
    int forward(const std::vector<ncnn::VkMat>& bottom,
                std::vector<ncnn::VkMat>& top, ncnn::VkCompute& cmd,
                const ncnn::Option& opt) const override {
        if (!pipeline_warp_) return -1;
        if (bottom.size() < 2 || top.empty()) return -1;
        const ncnn::VkMat& image = bottom[0];
        const ncnn::VkMat& flow = bottom[1];
        if (image.dims != 3 || flow.dims != 3) return -1;
        const int w = image.w, h = image.h, c = image.c;
        if (w <= 0 || h <= 0 || c <= 0) return -1;
        if (image.elempack != 1) return -1;
        if (flow.w != w || flow.h != h || flow.c < 2 ||
            flow.elempack != 1 || flow.elemsize != image.elemsize)
            return -1;
        ncnn::VkMat& out = top[0];
        out.create(w, h, c, image.elemsize, image.elempack,
                   opt.blob_vkallocator);
        if (out.empty()) return -100;
        std::vector<ncnn::VkMat> bindings(3);
        bindings[0] = image;
        bindings[1] = flow;
        bindings[2] = out;
        std::vector<ncnn::vk_constant_type> constants(4);
        constants[0].i = out.w;
        constants[1].i = out.h;
        constants[2].i = out.c;
        constants[3].i = (int)out.cstep;
        cmd.record_pipeline(pipeline_warp_, bindings, constants, out);
        return 0;
    }
#endif

private:
    int bilinear_ = 2;
#if NCNN_VULKAN
    ncnn::Pipeline* pipeline_warp_ = nullptr;
#endif
};

ncnn::Layer* warp_creator(void*) { return new RifeWarp(); }
void warp_destroyer(ncnn::Layer* l, void*) { delete l; }

// ------------------------------------------------------------ net cache

bool gpu_available() {
#if NCNN_VULKAN
    std::lock_guard<std::mutex> lk(g_mu);
    if (!g_gpu_instance_tried) {
        g_gpu_instance_tried = true;
        if (ncnn::create_gpu_instance() == 0)
            g_gpu_count = ncnn::get_gpu_count();
        else
            g_gpu_count = 0;
    }
    return g_gpu_count > 0;
#else
    return false;
#endif
}

// Build one net; returns nullptr on failure. want_gpu false => CPU net.
std::shared_ptr<NetEntry> build_net(const std::string& param,
                                    const std::string& bin, bool want_gpu,
                                    bool warp, bool disable_local_pool) {
    auto entry = std::make_shared<NetEntry>();
    entry->net.reset(new ncnn::Net());
    ncnn::Net& net = *entry->net;
    if (warp)
        net.register_custom_layer("rife.Warp", warp_creator, warp_destroyer);
    net.opt.num_threads = resolve_threads();
    // Upstream NcnnNet.CreateCore: defaults kept (fp16 packed/storage/
    // arithmetic on, packing layout on); only vulkan + threads + the
    // CUGAN local-pool guard are touched.
    net.opt.use_vulkan_compute = want_gpu;
    if (disable_local_pool && !want_gpu)
        net.opt.use_local_pool_allocator = false;
    if (net.load_param(param.c_str()) != 0) return nullptr;
    if (net.load_model(bin.c_str()) != 0) return nullptr;
    if (net.input_names().empty() || net.output_names().empty())
        return nullptr;
    entry->in_name = net.input_names()[0];
    entry->out_name = net.output_names()[0];
    entry->gpu = want_gpu;
    return entry;
}

// Get (cached) net for param/bin. GPU attempted when backend allows and
// this param's GPU path has not failed before; any GPU build failure
// falls back to CPU and is remembered (upstream _gateDead equivalent).
// Returns nullptr + err=ALHIOS_ERR_MODEL when files are missing/unloadable.
std::shared_ptr<NetEntry> get_net(const char* param_rel, const char* bin_rel,
                                  bool warp, bool disable_local_pool,
                                  int* err) {
    std::string param = resolve_model_file(param_rel);
    std::string bin = resolve_model_file(bin_rel);
    if (param.empty() || !file_exists(param) || !file_exists(bin)) {
        *err = ALHIOS_ERR_MODEL;
        return nullptr;
    }
    int mode;
    bool gpu_dead;
    {
        std::lock_guard<std::mutex> lk(g_mu);
        mode = g_backend_mode;
        gpu_dead = g_gpu_dead.count(param) > 0;
        auto it = g_nets.find(param);
        if (it != g_nets.end()) {
            g_backend_active = it->second->gpu ? 1 : 2;
            return it->second;
        }
    }
    std::shared_ptr<NetEntry> entry;
    if (mode != 2 && !gpu_dead && gpu_available()) {
        entry = build_net(param, bin, true, warp, disable_local_pool);
        if (!entry) {
            std::lock_guard<std::mutex> lk(g_mu);
            g_gpu_dead.insert(param);
        }
    }
    if (!entry) entry = build_net(param, bin, false, warp, disable_local_pool);
    if (!entry) {
        *err = ALHIOS_ERR_MODEL;
        return nullptr;
    }
    {
        std::lock_guard<std::mutex> lk(g_mu);
        auto it = g_nets.find(param);
        if (it != g_nets.end()) entry = it->second;
        else g_nets[param] = entry;
    }
    g_backend_active = entry->gpu ? 1 : 2;
    return entry;
}

void mark_gpu_dead_and_evict(const char* param_rel) {
    std::string param = resolve_model_file(param_rel);
    std::lock_guard<std::mutex> lk(g_mu);
    g_gpu_dead.insert(param);
    g_nets.erase(param);
}

// Run extractor; inputs are (name, Mat). Output converted to packed-1
// fp32 planar Mat. Returns false on any ncnn error / bad shape.
bool run_net(NetEntry& entry,
             const std::vector<std::pair<const char*, ncnn::Mat>>& inputs,
             ncnn::Mat& out) {
    std::lock_guard<std::mutex> lk(entry.run_mu);
    ncnn::Extractor ex = entry.net->create_extractor();
    for (auto& in : inputs) {
        if (ex.input(in.first, in.second) != 0) return false;
    }
    ncnn::Mat raw;
    if (ex.extract(entry.out_name.c_str(), raw) != 0 || raw.empty())
        return false;
    if (raw.elempack != 1) {
        ncnn::Mat unpacked;
        ncnn::convert_packing(raw, unpacked, 1, entry.net->opt);
        if (unpacked.empty()) return false;
        raw = unpacked;
    }
    if (raw.elemsize == 2) { // fp16 storage output: widen manually
        ncnn::Mat widened;
        ncnn::cast_float16_to_float32(raw, widened, entry.net->opt);
        if (widened.empty()) return false;
        raw = widened;
    }
    if (raw.elemsize != 4 || raw.dims != 3) return false;
    out = raw;
    return true;
}

bool mat_finite(const ncnn::Mat& m) {
    for (int q = 0; q < m.c; q++) {
        const float* p = m.channel(q);
        size_t n = (size_t)m.w * m.h;
        for (size_t i = 0; i < n; i++)
            if (!std::isfinite(p[i])) return false;
    }
    return true;
}

// ------------------------------------------------------------ image utils

inline uint8_t clamp_byte(float v) { // round half away, like upstream Round
    int i = (int)std::lround(v);
    return (uint8_t)std::max(0, std::min(255, i));
}

int reflect101(int i, int n) {
    if (n <= 1) return 0;
    int period = 2 * (n - 1);
    int m = i % period;
    if (m < 0) m += period;
    if (m >= n) m = period - m;
    return m;
}

// Catmull-Rom bicubic, separable, edge clamp, half-pixel centers.
float cubic_weight(float t) {
    t = std::fabs(t);
    if (t < 1.f) return 1.5f * t * t * t - 2.5f * t * t + 1.f;
    if (t < 2.f) return -0.5f * t * t * t + 2.5f * t * t - 4.f * t + 2.f;
    return 0.f;
}

void bicubic_rgba(const uint8_t* in, int w, int h, uint8_t* out, int ow,
                  int oh) {
    if (w == ow && h == oh) {
        std::memcpy(out, in, (size_t)w * h * 4);
        return;
    }
    std::vector<float> tmp((size_t)ow * h * 4);
    const float sx = (float)w / ow, sy = (float)h / oh;
    for (int y = 0; y < h; y++) {
        for (int x = 0; x < ow; x++) {
            float cx = (x + 0.5f) * sx - 0.5f;
            int x0 = (int)std::floor(cx);
            float acc[4] = {0, 0, 0, 0};
            for (int k = -1; k <= 2; k++) {
                int xx = std::max(0, std::min(w - 1, x0 + k));
                float wt = cubic_weight(cx - (x0 + k));
                const uint8_t* p = in + ((size_t)y * w + xx) * 4;
                for (int c = 0; c < 4; c++) acc[c] += wt * p[c];
            }
            float* d = &tmp[((size_t)y * ow + x) * 4];
            for (int c = 0; c < 4; c++) d[c] = acc[c];
        }
    }
    for (int y = 0; y < oh; y++) {
        float cy = (y + 0.5f) * sy - 0.5f;
        int y0 = (int)std::floor(cy);
        for (int x = 0; x < ow; x++) {
            float acc[4] = {0, 0, 0, 0};
            for (int k = -1; k <= 2; k++) {
                int yy = std::max(0, std::min(h - 1, y0 + k));
                float wt = cubic_weight(cy - (y0 + k));
                const float* p = &tmp[((size_t)yy * ow + x) * 4];
                for (int c = 0; c < 4; c++) acc[c] += wt * p[c];
            }
            uint8_t* d = out + ((size_t)y * ow + x) * 4;
            for (int c = 0; c < 4; c++) d[c] = clamp_byte(acc[c]);
        }
    }
}

// RGBA8 region -> planar RGB float Mat in [0,1] (upstream FillPixelArray).
ncnn::Mat rgba_region_to_mat(const uint8_t* rgba, int stride_px, int x0,
                             int y0, int w, int h) {
    ncnn::Mat m(w, h, 3);
    for (int c = 0; c < 3; c++) {
        float* plane = m.channel(c);
        for (int y = 0; y < h; y++) {
            const uint8_t* row =
                rgba + ((size_t)(y0 + y) * stride_px + x0) * 4;
            float* dst = plane + (size_t)y * w;
            for (int x = 0; x < w; x++) dst[x] = row[x * 4 + c] / 255.f;
        }
    }
    return m;
}

// --------------------------------------------------------------- upscale

struct UpscaleJob {
    const ModelSpec* spec;
    const char* param_rel;
    const char* bin_rel;
    int native; // graph output factor (2 for x2 graphs, else 4)
    int scale;  // target factor
    int tile_cap;
    const uint8_t* in;
    int w, h;
    uint8_t* out;
    const volatile int* cancel;
    volatile float* progress;
};

// One full pass with a given net. Writes into job.out only on success
// paths that reach the final resize; canvas is local so a GPU-failure
// retry on CPU starts clean.
int upscale_with_net(NetEntry& entry, const UpscaleJob& job) {
    const int native = job.native;
    const int cw = job.w * native, ch = job.h * native;
    std::vector<uint8_t> canvas;
    try {
        canvas.assign((size_t)cw * ch * 4, 0);
    } catch (...) {
        return ALHIOS_ERR_OOM;
    }

    int cap = job.tile_cap > 0 ? job.tile_cap : kDefaultTileCap;
    if (job.spec->tile_cap > 0) cap = std::min(cap, job.spec->tile_cap);
    cap = std::max(cap, 16);
    int margin = job.spec->margin;
    if (cap <= 2 * margin) margin = std::max(0, (cap - 16) / 2);
    const int step = cap - 2 * margin;
    const int tiles_x = job.w <= cap ? 1 : 1 + (job.w - cap + step - 1) / step;
    const int tiles_y = job.h <= cap ? 1 : 1 + (job.h - cap + step - 1) / step;
    const int total = tiles_x * tiles_y;
    // Feather band: ~32 target px into the left/top overlap (upstream).
    const int feather_src =
        std::min(margin, std::max(1, (int)std::ceil(32.0 / job.scale)));

    int done = 0;
    for (int ty = 0; ty < tiles_y; ty++) {
        for (int tx = 0; tx < tiles_x; tx++) {
            if (job.cancel && *job.cancel) return ALHIOS_CANCELLED;
            const int x0 = tx * step, y0 = ty * step;
            const int tw = std::min(cap, job.w - x0);
            const int th = std::min(cap, job.h - y0);

            // --- infer one tile -> tile_rgba (tw*native x th*native)
            std::vector<uint8_t> tile_rgba((size_t)tw * native * th * native * 4);
            if (job.spec->residual) {
                const int pre = job.spec->prepad;
                const int pw = tw + 2 * pre + (tw & 1);
                const int ph = th + 2 * pre + (th & 1);
                ncnn::Mat in(pw, ph, 3);
                for (int c = 0; c < 3; c++) {
                    float* plane = in.channel(c);
                    for (int y = 0; y < ph; y++) {
                        int sy = y0 + reflect101(y - pre, th);
                        const uint8_t* row = job.in + (size_t)sy * job.w * 4;
                        float* dst = plane + (size_t)y * pw;
                        for (int x = 0; x < pw; x++) {
                            int sx = x0 + reflect101(x - pre, tw);
                            dst[x] = row[sx * 4 + c] / 255.f;
                        }
                    }
                }
                ncnn::Mat res;
                if (!run_net(entry, {{entry.in_name.c_str(), in}}, res))
                    return ALHIOS_ERR_INFER;
                if (res.c != 3 || res.w < tw * 4 || res.h < th * 4 ||
                    !mat_finite(res))
                    return ALHIOS_ERR_INFER;
                // final = clamp(nearest4x(src) + residual top-left 4w x 4h)
                for (int y = 0; y < th * 4; y++) {
                    const uint8_t* srow =
                        job.in + (size_t)(y0 + (y >> 2)) * job.w * 4;
                    uint8_t* drow = &tile_rgba[(size_t)y * tw * 4 * 4];
                    for (int x = 0; x < tw * 4; x++) {
                        const uint8_t* sp = srow + (x0 + (x >> 2)) * 4;
                        uint8_t* dp = drow + x * 4;
                        for (int c = 0; c < 3; c++) {
                            float v = sp[c] / 255.f +
                                      res.channel(c)[(size_t)y * res.w + x];
                            dp[c] = clamp_byte(
                                std::max(0.f, std::min(1.f, v)) * 255.f);
                        }
                        dp[3] = 255;
                    }
                }
            } else {
                ncnn::Mat in =
                    rgba_region_to_mat(job.in, job.w, x0, y0, tw, th);
                ncnn::Mat outm;
                if (!run_net(entry, {{entry.in_name.c_str(), in}}, outm))
                    return ALHIOS_ERR_INFER;
                if (outm.c != 3 || outm.w != tw * native ||
                    outm.h != th * native || !mat_finite(outm))
                    return ALHIOS_ERR_INFER;
                for (int y = 0; y < outm.h; y++) {
                    uint8_t* drow = &tile_rgba[(size_t)y * outm.w * 4];
                    for (int x = 0; x < outm.w; x++) {
                        uint8_t* dp = drow + x * 4;
                        for (int c = 0; c < 3; c++)
                            dp[c] = clamp_byte(
                                outm.channel(c)[(size_t)y * outm.w + x] *
                                255.f);
                        dp[3] = 255;
                    }
                }
            }

            // --- composite keep-region (+ feather into left/top overlap)
            const int keep_l = tx > 0 ? margin : 0;
            const int keep_t = ty > 0 ? margin : 0;
            const int keep_r = tx == tiles_x - 1 ? tw : tw - margin;
            const int keep_b = ty == tiles_y - 1 ? th : th - margin;
            const int draw_l = std::max(0, keep_l - (tx > 0 ? feather_src : 0));
            const int draw_t = std::max(0, keep_t - (ty > 0 ? feather_src : 0));
            const int dx0 = (x0 + draw_l) * native;
            const int dy0 = (y0 + draw_t) * native;
            const int dx1 = (x0 + keep_r) * native;
            const int dy1 = (y0 + keep_b) * native;
            const int seam_x = (x0 + keep_l) * native;
            const int seam_y = (y0 + keep_t) * native;
            // capture old bands before overwriting
            std::vector<uint8_t> old_top, old_left;
            if (total > 1 && ty > 0 && seam_y > dy0) {
                old_top.resize((size_t)(dx1 - dx0) * (seam_y - dy0) * 4);
                for (int y = dy0; y < seam_y; y++)
                    std::memcpy(&old_top[(size_t)(y - dy0) * (dx1 - dx0) * 4],
                                &canvas[((size_t)y * cw + dx0) * 4],
                                (size_t)(dx1 - dx0) * 4);
            }
            if (total > 1 && tx > 0 && seam_x > dx0) {
                int ly0 = std::max(dy0, seam_y);
                old_left.resize((size_t)(seam_x - dx0) * (dy1 - ly0) * 4);
                for (int y = ly0; y < dy1; y++)
                    std::memcpy(
                        &old_left[(size_t)(y - ly0) * (seam_x - dx0) * 4],
                        &canvas[((size_t)y * cw + dx0) * 4],
                        (size_t)(seam_x - dx0) * 4);
            }
            const int tile_w_px = tw * native;
            for (int y = dy0; y < dy1; y++) {
                const uint8_t* srow =
                    &tile_rgba[((size_t)(y - y0 * native) * tile_w_px +
                                draw_l * native) * 4];
                std::memcpy(&canvas[((size_t)y * cw + dx0) * 4], srow,
                            (size_t)(dx1 - dx0) * 4);
            }
            // linear feather blend (upstream BlendFeather weights)
            if (!old_top.empty()) {
                float den = std::max(1, seam_y - dy0);
                for (int y = dy0; y < seam_y; y++) {
                    float wgt = (y + 0.5f - dy0) / den;
                    if (wgt >= 1.f) continue;
                    float keep = 1.f - wgt;
                    uint8_t* row = &canvas[((size_t)y * cw + dx0) * 4];
                    const uint8_t* orow =
                        &old_top[(size_t)(y - dy0) * (dx1 - dx0) * 4];
                    for (int x = 0; x < dx1 - dx0; x++)
                        for (int c = 0; c < 3; c++)
                            row[x * 4 + c] = clamp_byte(
                                row[x * 4 + c] * wgt + orow[x * 4 + c] * keep);
                }
            }
            if (!old_left.empty()) {
                int ly0 = std::max(dy0, seam_y);
                float den = std::max(1, seam_x - dx0);
                for (int y = ly0; y < dy1; y++) {
                    uint8_t* row = &canvas[((size_t)y * cw + dx0) * 4];
                    const uint8_t* orow =
                        &old_left[(size_t)(y - ly0) * (seam_x - dx0) * 4];
                    for (int x = dx0; x < seam_x; x++) {
                        float wgt = (x + 0.5f - dx0) / den;
                        if (wgt >= 1.f) continue;
                        float keep = 1.f - wgt;
                        uint8_t* p = row + (x - dx0) * 4;
                        const uint8_t* op = orow + (x - dx0) * 4;
                        for (int c = 0; c < 3; c++)
                            p[c] = clamp_byte(p[c] * wgt + op[c] * keep);
                    }
                }
            }

            done++;
            if (job.progress) *job.progress = (float)done / total;
        }
    }
    if (job.cancel && *job.cancel) return ALHIOS_CANCELLED;

    const int ow = job.w * job.scale, oh = job.h * job.scale;
    bicubic_rgba(canvas.data(), cw, ch, job.out, ow, oh);

    // Alpha: upstream restores source alpha scaled to output size, RGB
    // zeroed where alpha == 0; opaque input stays 255.
    bool has_alpha = false;
    for (size_t i = 3; i < (size_t)job.w * job.h * 4; i += 4)
        if (job.in[i] != 255) { has_alpha = true; break; }
    if (has_alpha) {
        std::vector<uint8_t> alpha_in((size_t)job.w * job.h * 4);
        for (size_t i = 0; i < (size_t)job.w * job.h; i++) {
            uint8_t a = job.in[i * 4 + 3];
            alpha_in[i * 4] = alpha_in[i * 4 + 1] = alpha_in[i * 4 + 2] = a;
            alpha_in[i * 4 + 3] = 255;
        }
        std::vector<uint8_t> alpha_out((size_t)ow * oh * 4);
        bicubic_rgba(alpha_in.data(), job.w, job.h, alpha_out.data(), ow, oh);
        for (size_t i = 0; i < (size_t)ow * oh; i++) {
            uint8_t a = alpha_out[i * 4];
            job.out[i * 4 + 3] = a;
            if (a == 0)
                job.out[i * 4] = job.out[i * 4 + 1] = job.out[i * 4 + 2] = 0;
        }
    }
    if (job.progress) *job.progress = 1.f;
    return ALHIOS_OK;
}

// ------------------------------------------------------------------ RIFE

// RifePolicy.Plan (64-bit process assumed, as on iOS).
void rife_plan(int width, int height, int quality, bool half, int& w,
               int& h) {
    if (half) {
        const long max_pixels = 2100000;
        const int max_side = 1920;
        w = width;
        h = height;
        long pixels = (long)width * height;
        if ((long)w * h > max_pixels || std::max(w, h) > max_side) {
            double scale = std::sqrt((double)max_pixels / (double)pixels);
            double side_scale = (double)max_side / std::max(width, height);
            if (side_scale < scale) scale = side_scale;
            w = std::max(32, (int)std::floor(width * scale) & ~1);
            h = std::max(32, (int)std::floor(height * scale) & ~1);
            while (((long)w * h > max_pixels || std::max(w, h) > max_side) &&
                   !(w == 32 && h == 32)) {
                w = std::max(32, (w - 2) & ~1);
                h = std::max(32, (h - 2) & ~1);
            }
        }
        return;
    }
    long pixels = (long)width * height;
    long limit = quality == 1 ? 320000 : 600000;
    int divisor = (quality == 1 || pixels > 2200000) ? 2 : 1;
    w = width;
    h = height;
    auto padded = [&]() {
        return (long)((w + 63) & ~63) * ((h + 63) & ~63);
    };
    if (divisor > 1 || padded() > limit || std::max(w, h) > 2048) {
        divisor = std::max(2, divisor);
        do {
            w = std::max(32, (width / divisor) & ~1);
            h = std::max(32, (height / divisor) & ~1);
            divisor++;
        } while (padded() > limit || std::max(w, h) > 2048);
    }
}

// RGBA8 -> planar RGB Mat, replicate-edge padded to wp x hp (ToPadded).
ncnn::Mat rgba_to_padded_mat(const uint8_t* rgba, int w, int h, int wp,
                             int hp) {
    ncnn::Mat m(wp, hp, 3);
    for (int c = 0; c < 3; c++) {
        float* plane = m.channel(c);
        for (int y = 0; y < hp; y++) {
            int sy = std::min(y, h - 1);
            const uint8_t* row = rgba + (size_t)sy * w * 4;
            float* dst = plane + (size_t)y * wp;
            for (int x = 0; x < w; x++) dst[x] = row[x * 4 + c] / 255.f;
            for (int x = w; x < wp; x++) dst[x] = dst[w - 1];
        }
    }
    return m;
}

int rife_with_net(NetEntry& entry, bool half, float t, const uint8_t* in0,
                  const uint8_t* in1, int w, int h, uint8_t* out,
                  const volatile int* cancel) {
    // w/h here are the quality-plan sizes chosen by the caller.
    const int align = half ? 64 : 32;
    for (int attempt = 0; attempt < 2; attempt++) {
        int a = attempt == 0 ? align : 64;
        if (attempt == 1 && align >= 64) break;
        if (cancel && *cancel) return ALHIOS_CANCELLED;
        int wp = (w + a - 1) / a * a;
        int hp = (h + a - 1) / a * a;
        ncnn::Mat m0 = rgba_to_padded_mat(in0, w, h, wp, hp);
        ncnn::Mat m1 = rgba_to_padded_mat(in1, w, h, wp, hp);
        int tw = half ? wp / 2 : wp;
        int th = half ? hp / 2 : hp;
        ncnn::Mat mt(tw, th, 1);
        float* tp = mt.channel(0);
        std::fill(tp, tp + (size_t)tw * th, t);
        ncnn::Mat outm;
        if (!run_net(entry, {{"in0", m0}, {"in1", m1}, {"in2", mt}}, outm))
            return ALHIOS_ERR_INFER;
        if (outm.c != 3 || outm.w < w || outm.h < h) return ALHIOS_ERR_INFER;
        if (!mat_finite(outm)) {
            // Upstream: 32-align invalid output retries once at 64.
            if (attempt == 0 && align < 64) continue;
            return ALHIOS_ERR_INFER;
        }
        for (int y = 0; y < h; y++) {
            uint8_t* drow = out + (size_t)y * w * 4;
            for (int x = 0; x < w; x++) {
                uint8_t* dp = drow + x * 4;
                for (int c = 0; c < 3; c++)
                    dp[c] = clamp_byte(
                        outm.channel(c)[(size_t)y * outm.w + x] * 255.f);
                dp[3] = 255;
            }
        }
        return ALHIOS_OK;
    }
    return ALHIOS_ERR_INFER;
}

} // namespace

// ------------------------------------------------------------------- ABI

extern "C" {

void alhios_set_model_dir(const char* path) {
    std::lock_guard<std::mutex> lk(g_mu);
    g_model_dir = path ? path : "";
    g_nets.clear();
    g_gpu_dead.clear();
}

void alhios_set_backend(int backend) {
    std::lock_guard<std::mutex> lk(g_mu);
    if (backend < 0 || backend > 2) backend = 0;
    if (backend != g_backend_mode) {
        g_backend_mode = backend;
        g_nets.clear();
        g_gpu_dead.clear();
    }
}

int alhios_backend_active(void) { return g_backend_active.load(); }

void alhios_set_threads(int threads) {
    std::lock_guard<std::mutex> lk(g_mu);
    if (threads < 0) threads = 0;
    if (threads != g_threads) {
        g_threads = threads;
        g_nets.clear(); // thread count is baked into net options
    }
}

void alhios_reset_sessions(void) {
    std::lock_guard<std::mutex> lk(g_mu);
    g_nets.clear();
    g_gpu_dead.clear();
    g_backend_active = 0;
}

int alhios_photo_model_native_scale(int model) {
    if (model < 0 || model > 5) return 0;
    return 4; // every ModelList entry is native 4x (x2 graphs are variants)
}

int alhios_upscale_rgba(int kind, int model, int scale, int tile_cap,
                        const uint8_t* in_rgba, int w, int h,
                        uint8_t* out_rgba, const volatile int* cancel,
                        volatile float* progress) {
    if (!in_rgba || !out_rgba || w <= 0 || h <= 0) return ALHIOS_ERR_ARG;
    if (scale < 2 || scale > 4) return ALHIOS_ERR_ARG;
    if (kind == 0) {
        if (model < 0 || model > 5) return ALHIOS_ERR_ARG;
    } else if (kind == 1) {
        if (model < 0 || model > 5 || model == 3 || model == 4) return ALHIOS_ERR_ARG;
    } else {
        return ALHIOS_ERR_ARG;
    }
    if (cancel && *cancel) return ALHIOS_CANCELLED;
    if (progress) *progress = 0.f;

    const ModelSpec& spec = kPhotoModels[model];
    UpscaleJob job;
    job.spec = &spec;
    job.param_rel = spec.param;
    job.bin_rel = spec.bin;
    job.native = 4;
    job.scale = scale;
    job.tile_cap = tile_cap;
    job.in = in_rgba;
    job.w = w;
    job.h = h;
    job.out = out_rgba;
    job.cancel = cancel;
    job.progress = progress;
    // Native 2x graph when target is exactly 2 (upstream GetRunnerAsync):
    // anime has an x2 param for both kinds; general only for video.
    // Otherwise run native 4x and bicubic to the target factor.
    if (scale == 2 && spec.x2_param) {
        job.param_rel = spec.x2_param;
        job.bin_rel = spec.x2_bin;
        job.native = 2;
    } else if (scale == 2 && kind == 1 && model == 2) {
        job.param_rel = "upx/lsdir_compact_r3_video_x2.ncnn.param";
        job.bin_rel = spec.bin;
        job.native = 2;
    } else if (scale == 2 && kind == 1 && model == 0) {
        job.param_rel = kGeneralVideoX2Param;
        job.bin_rel = spec.bin;
        job.native = 2;
    }

    try {
        for (int attempt = 0; attempt < 2; attempt++) {
            int err = ALHIOS_OK;
            auto entry = get_net(job.param_rel, job.bin_rel, false,
                                 spec.residual, &err);
            if (!entry) return err;
            int rc = upscale_with_net(*entry, job);
            if (rc == ALHIOS_ERR_INFER && entry->gpu && attempt == 0) {
                // GPU inference failed: remember, evict, redo on CPU.
                mark_gpu_dead_and_evict(job.param_rel);
                continue;
            }
            return rc;
        }
        return ALHIOS_ERR_INFER;
    } catch (const std::bad_alloc&) {
        return ALHIOS_ERR_OOM;
    } catch (...) {
        return ALHIOS_ERR_INFER;
    }
}

int alhios_rife_rgba(int model, int quality, int half_res_flow, float t,
                     const uint8_t* in0_rgba, const uint8_t* in1_rgba, int w,
                     int h, uint8_t* out_rgba,
                     const volatile int* cancel) {
    if (!in0_rgba || !in1_rgba || !out_rgba || w <= 0 || h <= 0)
        return ALHIOS_ERR_ARG;
    if (model < 0 || model > 1) return ALHIOS_ERR_ARG;
    if (!(t > 0.f && t < 1.f)) return ALHIOS_ERR_ARG;
    if (cancel && *cancel) return ALHIOS_CANCELLED;
    // Upstream endpoint shortcut.
    if (t <= 0.0001f || t >= 0.9999f) {
        std::memcpy(out_rgba, t <= 0.0001f ? in0_rgba : in1_rgba,
                    (size_t)w * h * 4);
        return ALHIOS_OK;
    }
    const bool half = half_res_flow != 0;
    const RifeSpec& spec = kRifeModels[model];
    const char* param_rel = half ? spec.half_param : spec.param;

    // Quality plan: quality 1 = upstream fast preset (smaller flow
    // input), 0 = standard. (Header comment says "1 = high"; the values
    // actually flowing from the Dart spec mirror upstream InterpQuality,
    // where 1 shrinks — see report. Half-res flow uses its own plan.)
    int plan_w, plan_h;
    rife_plan(w, h, quality == 1 ? 1 : 0, half, plan_w, plan_h);

    try {
        std::vector<uint8_t> buf0, buf1, buf_out;
        const uint8_t* src0 = in0_rgba;
        const uint8_t* src1 = in1_rgba;
        uint8_t* dst = out_rgba;
        if (plan_w != w || plan_h != h) {
            buf0.resize((size_t)plan_w * plan_h * 4);
            buf1.resize((size_t)plan_w * plan_h * 4);
            buf_out.resize((size_t)plan_w * plan_h * 4);
            bicubic_rgba(in0_rgba, w, h, buf0.data(), plan_w, plan_h);
            bicubic_rgba(in1_rgba, w, h, buf1.data(), plan_w, plan_h);
            src0 = buf0.data();
            src1 = buf1.data();
            dst = buf_out.data();
        }
        for (int attempt = 0; attempt < 2; attempt++) {
            int err = ALHIOS_OK;
            auto entry = get_net(param_rel, spec.bin, true, false, &err);
            if (!entry) return err;
            int rc = rife_with_net(*entry, half, t, src0, src1, plan_w,
                                   plan_h, dst, cancel);
            if (rc == ALHIOS_ERR_INFER && entry->gpu && attempt == 0) {
                mark_gpu_dead_and_evict(param_rel);
                continue;
            }
            if (rc != ALHIOS_OK) return rc;
            break;
        }
        if (dst != out_rgba)
            bicubic_rgba(dst, plan_w, plan_h, out_rgba, w, h);
        // Alpha: video frames are opaque upstream (FrameFromPadded 255).
        for (size_t i = 3; i < (size_t)w * h * 4; i += 4) out_rgba[i] = 255;
        return ALHIOS_OK;
    } catch (const std::bad_alloc&) {
        return ALHIOS_ERR_OOM;
    } catch (...) {
        return ALHIOS_ERR_INFER;
    }
}

} // extern "C"
