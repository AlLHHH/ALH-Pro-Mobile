using ALHProMobile.Services;

namespace ALHProMobile.Views;

/// <summary>
/// 「视频超分」独立页面。路由 VideoSuperResPage(见 AppShell)。
/// 只处理视频超分(固定 2 倍输出),有自己的选片列表、参数、校验与任务状态;
/// 与「视频补帧」平级,互不切换。图片放大仍由 UpscalePage 负责,两者互不影响。
/// </summary>
public sealed class VideoSuperResPage : VideoJobPageBase
{
	public VideoSuperResPage()
		: base(VideoJobKind.Upscale)
	{
	}
}
