using System.Runtime.InteropServices;

namespace ALHProMobile.Services;

internal static class NcnnNative
{
	private const string Lib = "ncnn";

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern nint ncnn_option_create();

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern void ncnn_option_destroy(nint opt);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern void ncnn_option_set_use_vulkan_compute(nint opt, int enable);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern int ncnn_option_get_use_vulkan_compute(nint opt);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern void ncnn_option_set_num_threads(nint opt, int num_threads);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern void ncnn_option_set_use_local_pool_allocator(nint opt, int enable);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern void ncnn_option_set_use_fp16_packed(nint opt, int enable);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern void ncnn_option_set_use_fp16_storage(nint opt, int enable);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern void ncnn_option_set_use_fp16_arithmetic(nint opt, int enable);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern nint ncnn_pipelinecache_create(int device_index);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern void ncnn_pipelinecache_destroy(nint pipelinecache);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern int ncnn_pipelinecache_load(nint pipelinecache, string path);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern int ncnn_pipelinecache_save(nint pipelinecache, string path);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern void ncnn_option_set_pipeline_cache(nint opt, nint pipelinecache);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl, EntryPoint = "_ZN4ncnn13get_cpu_countEv")]
	internal static extern int ncnn_get_cpu_count();

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl, EntryPoint = "_ZN4ncnn17get_big_cpu_countEv")]
	internal static extern int ncnn_get_big_cpu_count();

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl, EntryPoint = "_ZN4ncnn26get_physical_big_cpu_countEv")]
	internal static extern int ncnn_get_physical_big_cpu_count();

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl, EntryPoint = "_ZN4ncnn13get_gpu_countEv")]
	internal static extern int ncnn_get_gpu_count();

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern nint ncnn_net_create();

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern void ncnn_net_destroy(nint net);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern nint ncnn_net_get_option(nint net);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern int ncnn_net_load_param(nint net, string path);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern int ncnn_net_load_model(nint net, string path);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern int ncnn_net_get_input_count(nint net);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern int ncnn_net_get_output_count(nint net);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern nint ncnn_net_get_input_name(nint net, int i);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern nint ncnn_net_get_output_name(nint net, int i);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern void ncnn_net_set_vulkan_device(nint net, int device_index);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern nint ncnn_mat_create_1d(int w, nint allocator);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern nint ncnn_mat_create_3d(int w, int h, int c, nint allocator);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern void ncnn_mat_destroy(nint mat);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern nint ncnn_mat_get_data(nint mat);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern int ncnn_mat_get_dims(nint mat);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern int ncnn_mat_get_w(nint mat);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern int ncnn_mat_get_h(nint mat);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern int ncnn_mat_get_c(nint mat);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern int ncnn_mat_get_elempack(nint mat);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern nuint ncnn_mat_get_elemsize(nint mat);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern nuint ncnn_mat_get_cstep(nint mat);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern void ncnn_convert_packing(nint src, out nint dst, int elempack, nint opt);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern nint ncnn_extractor_create(nint net);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern void ncnn_extractor_destroy(nint ex);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern int ncnn_extractor_input(nint ex, string name, nint mat);

	[DllImport("ncnn", CallingConvention = CallingConvention.Cdecl)]
	internal static extern int ncnn_extractor_extract(nint ex, string name, out nint mat);
}
