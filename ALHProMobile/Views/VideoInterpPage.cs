using ALHProMobile.Services;

namespace ALHProMobile.Views;

/// <summary>
/// 「视频补帧」独立页面。路由 VideoInterpPage(见 AppShell)。
/// 只处理补帧(含可选去重/转场),有自己的选片列表、参数、校验与任务状态;
/// 与「视频超分」平级,互不切换,也不存在旧的「视频处理」混合入口。
/// </summary>
public sealed class VideoInterpPage : VideoJobPageBase
{
	public VideoInterpPage()
		: base(VideoJobKind.Interpolate)
	{
	}
}
