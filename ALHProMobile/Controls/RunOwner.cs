using System.Threading;

namespace ALHProMobile.Controls;

public static class RunOwner
{
	public static CancellationTokenSource? Cts { get; set; }

	public static void Cancel()
	{
		Cts?.Cancel();
	}
}
