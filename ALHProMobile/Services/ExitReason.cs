namespace ALHProMobile.Services;

internal static class ExitReason
{
    internal static bool Matches(int pid, long start, int exitPid, long timestamp)
        => pid > 0 && pid == exitPid && start > 0 && timestamp >= start;

    internal static bool StartupFailure(int pid, long start, int exitPid, long timestamp, int reason)
        => reason is 4 or 5 or 6 && Matches(pid, start, exitPid, timestamp) && timestamp - start <= 15000;

    internal static bool StartupFailure(string previous, IEnumerable<(int Pid, long Time, int Reason)> exits)
    {
        var fields = previous.Split(',');
        return fields.Length == 2 && int.TryParse(fields[0], out var pid) &&
            long.TryParse(fields[1], out var start) &&
            exits.Any(e => StartupFailure(pid, start, e.Pid, e.Time, e.Reason));
    }

    internal static string Summary(int code, string reason) => code switch
    {
        3 => "系统内存不足",
        4 or 5 => "应用或原生组件崩溃",
        6 => "应用无响应",
        10 or 11 => "用户或系统请求停止",
        14 => "系统冻结机制终止",
        17 => "超出系统内存限制",
        13 when reason.Contains("MemoryLimiter") => "超出系统内存限制",
        _ => reason
    };

    internal static string Label(int reason, string description) => reason switch
    {
        1 => "REASON_EXIT_SELF",
        2 => "REASON_SIGNALED",
        3 => "REASON_LOW_MEMORY",
        4 => "REASON_CRASH",
        5 => "REASON_CRASH_NATIVE",
        6 => "REASON_ANR",
        9 => "REASON_EXCESSIVE_RESOURCE_USAGE",
        10 => "REASON_USER_REQUESTED",
        11 => "REASON_USER_STOPPED",
        13 when description.Contains("MemoryLimiter:AnonSwap") => "REASON_OTHER/MemoryLimiter",
        13 => "REASON_OTHER",
        14 => "REASON_FREEZER",
        15 => "REASON_PACKAGE_STATE_CHANGE",
        16 => "REASON_PACKAGE_UPDATED",
        17 => "REASON_MEMORY_LIMITER",
        _ => "其他系统原因"
    };
}
