using System;

namespace ALHProMobile.Services;

public static partial class VideoService
{
	internal static VideoUpscalePlan PrepareUpscale(int width, int height, double scale, int model, int fps)
	{
		if (MemoryGuard.Constrained) TrimIdleInference();
		var check = MediaFrameIO.CreateVideoSizeCheck(fps);
		Func<int,int,bool>? slower = null;
		bool originalRequest = true;
		bool AllowSlow(int w, int h)
		{
			bool first = originalRequest;
			originalRequest = false;
			if (fps > 24 && (slower ??= MediaFrameIO.CreateVideoSizeCheck(24))?.Invoke(w,h) == true) return true;
			return first && w == Math.Round(width * scale / 2) * 2 && h == Math.Round(height * scale / 2) * 2 &&
				MediaFrameIO.TryRequestedSize(w,h);
		}
		return VideoUpscalePolicy.Plan(width, height, scale, fps, MemoryGuard.AvailableBytes(),
			Environment.Is64BitProcess, UpscaleService.VideoModel(model).X2Param.Length > 0, check,
			check != null ? AllowSlow : null, SoftwareHevc.Available);
	}

	private static VideoUpscalePlan ResolveUpscale(VideoOptions opt, int width, int height, int fps, int model)
	{
		var plan = opt.UpscalePlan;
		if (plan == null)
		{
			plan = PrepareUpscale(width, height, opt.UpscaleScale, model, fps);
			if (plan.NeedsApproval)
				throw new InvalidOperationException(plan.Adjustment + "。请在视频超分页重新确认尺寸。");
			opt.UpscalePlan = plan;
		}
		if (plan.SourceW != width || plan.SourceH != height || plan.Scale != opt.UpscaleScale)
			throw new InvalidOperationException("原片尺寸或超分倍率发生变化，请重新添加视频。");
		return plan;
	}
}
