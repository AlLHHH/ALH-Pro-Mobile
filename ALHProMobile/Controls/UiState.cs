using Microsoft.Maui.Controls;

namespace ALHProMobile.Controls;

public static class UiState
{
	public static void Set(VisualElement el, bool on)
	{
		el.Opacity = (on ? 1.0 : 0.38);
		el.InputTransparent = !on;
		el.IsEnabled = on;
	}
}
