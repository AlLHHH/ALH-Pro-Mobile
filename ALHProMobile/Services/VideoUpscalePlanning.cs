using System;

namespace ALHProMobile.Services;

public static partial class VideoService
{
	internal static VideoUpscalePlan PrepareUpscale(int width, int height, double scale, int model, int fps, int videoCodec = 0)
	{
		if (MemoryGuard.Constrained) TrimIdleInference();
		var check = MediaFrameIO.CreateVideoSizeCheck(fps, videoCodec);
		// Configure/Start can succeed on an unsupported geometry and return striped
		// frames. A lower nominal rate is eligible only on a declared geometry.
		var slower = check != null && fps > 24 ? MediaFrameIO.CreateVideoSizeCheck(24, videoCodec) : null;
		var m = UpscaleService.VideoModel(model);
		scale = Math.Clamp(scale, 1.0, m.NativeScale);
		return VideoUpscalePolicy.Plan(width, height, scale, fps, MemoryGuard.AvailableBytes(),
			Environment.Is64BitProcess, m.X2Param.Length > 0, check,
			slower, VideoExportEncoding.AllowsCodec(videoCodec, VideoExportEncoding.Hevc) && SoftwareHevc.Available,
			largeWorkspace: m.LargeWorkspace);
	}

	private static VideoUpscalePlan ResolveUpscale(VideoOptions opt, int width, int height, int fps, int model)
	{
		double requestedScale = Math.Clamp(opt.UpscaleScale, 1.0, UpscaleService.VideoModel(model).NativeScale);
		var plan = opt.UpscalePlan;
		if (plan == null)
		{
			plan = PrepareUpscale(width, height, requestedScale, model, fps, opt.VideoCodec);
			if (plan.NeedsApproval)
				throw new InvalidOperationException(plan.Adjustment + "。请在视频超分页重新确认尺寸。");
			opt.UpscalePlan = plan;
		}
		if (plan.SourceW != width || plan.SourceH != height || plan.Scale != requestedScale)
			throw new InvalidOperationException("原片尺寸或超分倍率发生变化，请重新添加视频。");
		return plan;
	}
}
