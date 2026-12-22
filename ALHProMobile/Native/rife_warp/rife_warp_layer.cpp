// rife_warp_layer.cpp — ncnn C++ custom layer "rife.Warp" with native Vulkan path.
//
// MIT-licensed algorithm and Vulkan shader ported from TNTwise/rife-ncnn-vulkan
// (warp.cpp / warp.comp, Copyright (c) 2020 nihui; Practical-RIFE Copyright (c) 2021 hzwer).
// CPU fallback lives in rife_warp_core.c (pthreads) and keeps the original C/stat API.
//
// Why this is a C++ ncnn::Layer instead of the C-API ncnn_layer_t wrapper:
//   ncnn's C API struct __ncnn_layer_t only exposes CPU forward callbacks, so a
//   C-API custom layer can never run on Vulkan (ncnn would download->CPU->upload
//   with a submit_and_wait for every one of the 14 warps per frame).
//   The prebuilt ncnn 1.0.20260526 libncnn.so exports the C++ ncnn::Layer/Net/
//   Pipeline/VkMat/VkCompute symbols (verified with llvm-nm), so we link directly
//   against the same libncnn.so and register a real ncnn::Layer. The exported C
//   entry rife_warp_register(ncnn_net_t) keeps the existing C# P/Invoke contract
//   by unwrapping ncnn_net_t->pthis (ncnn::Net*).
//
// Shader storage/arithmetic type follows ncnn::compile_spirv_module(opt), so the
// same layer runs on both GPU fp16 and GPU fp32 nets (plus CPU if Vulkan is off).

#include "rife_warp_core.h"
#include "warp_shader_gen.h"

#include "c_api.h"
#include "layer.h"
#include "net.h"
#include "pipeline.h"

#include <string.h>

namespace {

class RifeWarp : public ncnn::Layer
{
public:
    RifeWarp()
        : bilinear(2), pipeline_warp(0)
    {
        support_vulkan = true;
        support_packing = false;
        support_vulkan_packing = false;
        support_inplace = false;
        one_blob_only = false;
    }

    virtual ~RifeWarp()
    {
        delete pipeline_warp;
        pipeline_warp = 0;
    }

    virtual int load_param(const ncnn::ParamDict& pd)
    {
        bilinear = pd.get(0, 2);
        return 0;
    }

    virtual int create_pipeline(const ncnn::Option& opt)
    {
#if NCNN_VULKAN
        if (!vkdev)
            return 0;

        std::vector<uint32_t> spirv;
        if (get_warp_spirv(opt, spirv) != 0)
            return -1;

        pipeline_warp = new ncnn::Pipeline(vkdev);
        pipeline_warp->set_optimal_local_size_xyz();

        std::vector<ncnn::vk_specialization_type> specializations(0);
        int ret = pipeline_warp->create(spirv.data(), spirv.size() * 4, specializations);
        if (ret != 0)
        {
            delete pipeline_warp;
            pipeline_warp = 0;
            return ret;
        }
#endif
        (void)opt;
        return 0;
    }

    virtual int destroy_pipeline(const ncnn::Option& opt)
    {
        (void)opt;
        delete pipeline_warp;
        pipeline_warp = 0;
        return 0;
    }

    virtual int forward(const std::vector<ncnn::Mat>& bottom_blobs, std::vector<ncnn::Mat>& top_blobs, const ncnn::Option& opt) const
    {
        if (bottom_blobs.size() < 2 || top_blobs.empty())
            return -1;

        const ncnn::Mat& image_blob = bottom_blobs[0];
        const ncnn::Mat& flow_blob = bottom_blobs[1];
        if (image_blob.dims != 3 || flow_blob.dims != 3)
            return -1;

        const int w = image_blob.w;
        const int h = image_blob.h;
        const int channels = image_blob.c;
        if (w <= 0 || h <= 0 || channels <= 0)
            return -1;
        if (flow_blob.w != w || flow_blob.h != h || flow_blob.c < 2)
            return -1;
        if (image_blob.elempack != 1 || flow_blob.elempack != 1)
            return -1;
        if (image_blob.elemsize != 4u || flow_blob.elemsize != 4u)
            return -1;

        ncnn::Mat& top_blob = top_blobs[0];
        top_blob.create(w, h, channels, (size_t)4u, opt.blob_allocator);
        if (top_blob.empty())
            return -100;

        const float* image = (const float*)image_blob.data;
        const float* flow = (const float*)flow_blob.data;
        rife_warp_cpu_planes(image, image_blob.cstep,
                             flow, flow + flow_blob.cstep,
                             (float*)top_blob.data, top_blob.cstep,
                             w, h, channels);
        return 0;
    }

#if NCNN_VULKAN
    virtual int forward(const std::vector<ncnn::VkMat>& bottom_blobs, std::vector<ncnn::VkMat>& top_blobs, ncnn::VkCompute& cmd, const ncnn::Option& opt) const
    {
        if (!pipeline_warp)
            return -1;
        if (bottom_blobs.size() < 2 || top_blobs.empty())
            return -1;

        const ncnn::VkMat& image_blob = bottom_blobs[0];
        const ncnn::VkMat& flow_blob = bottom_blobs[1];
        if (image_blob.dims != 3 || flow_blob.dims != 3)
            return -1;

        const int w = image_blob.w;
        const int h = image_blob.h;
        const int channels = image_blob.c;
        const size_t elemsize = image_blob.elemsize;
        const int elempack = image_blob.elempack;
        if (w <= 0 || h <= 0 || channels <= 0)
            return -1;
        if (elempack != 1)
            return -1;
        if (flow_blob.w != w || flow_blob.h != h || flow_blob.c < 2 || flow_blob.elempack != 1 || flow_blob.elemsize != elemsize)
            return -1;

        ncnn::VkMat& top_blob = top_blobs[0];
        top_blob.create(w, h, channels, elemsize, elempack, opt.blob_vkallocator);
        if (top_blob.empty())
            return -100;

        std::vector<ncnn::VkMat> bindings(3);
        bindings[0] = image_blob;
        bindings[1] = flow_blob;
        bindings[2] = top_blob;

        std::vector<ncnn::vk_constant_type> constants(4);
        constants[0].i = top_blob.w;
        constants[1].i = top_blob.h;
        constants[2].i = top_blob.c;
        constants[3].i = (int)top_blob.cstep;

        cmd.record_pipeline(pipeline_warp, bindings, constants, top_blob);
        return 0;
    }
#endif

private:
    int bilinear;
    ncnn::Pipeline* pipeline_warp;
};

ncnn::Layer* rife_warp_layer_creator(void* userdata)
{
    (void)userdata;
    return new RifeWarp();
}

void rife_warp_layer_destroyer(ncnn::Layer* layer, void* userdata)
{
    (void)userdata;
    delete layer;
}

} // namespace

extern "C" {

#define RW_EXPORT __attribute__((visibility("default")))

RW_EXPORT int rife_warp_register(ncnn_net_t net_c)
{
    if (!net_c)
        return -1;
    ncnn::Net* net = (ncnn::Net*)((__ncnn_net_t*)net_c)->pthis;
    if (!net)
        return -1;
    net->register_custom_layer("rife.Warp", rife_warp_layer_creator, rife_warp_layer_destroyer, (void*)0);
    return 0;
}

RW_EXPORT const char* rife_warp_build_tag(void)
{
    return "2026-12-21a C-core+C++layer(vulkan warp fp16+fp32)";
}

} // extern "C"
