using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace ALHProMobile.Services;

// OpenMP 将调用线程登记为 root。不能让临时线程池线程退出后再由另一条线程
// 重新初始化拓扑。固定唯一入口，网络内部仍按设备核数并行。
internal static class InferenceThread
{
	private static readonly BlockingCollection<Action> Queue = new();
	private static readonly Thread Worker = new(() =>
	{
		while (true) Queue.Take().Invoke();
	}) { IsBackground = true, Name = "ALH ncnn" };

	static InferenceThread() => Worker.Start();

	internal static T Invoke<T>(Func<T> operation)
	{
		if (Thread.CurrentThread == Worker) return operation();
		var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
		Queue.Add(() =>
		{
			try { result.SetResult(operation()); }
			catch (Exception error) { result.SetException(error); }
		});
		return result.Task.GetAwaiter().GetResult();
	}
}
