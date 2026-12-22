#nullable enable
using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ALHProMobile.Services;

/// <summary>One policy for new records, earlier versions' logs and both Android output routes.</summary>
internal static partial class LogPrivacy
{
    // Reject the entire record. A filename or a provider error can contain spaces,
    // separators and even line breaks, so replacing the last path segment is unsafe.
    private const int MaxLine = 8192;
    private const RegexOptions Options = RegexOptions.IgnorePatternWhitespace |
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // Generate the matchers at build time. Android must not interpret a large
    // regex for each progress message, or compile one while reporting a crash.
    [GeneratedRegex("""
        :// | \\ | %(?:2f|5c|3a|40|25) | (?:^|[\s:：="'(\[])/[^\s/]
        | /(?:data|storage|sdcard|mnt|home|users|tmp|private|system|proc|var|cache|files)/
        | (?:content|file|mailto|tel|sms|https?):[^\s] | [\w.+-]@[\w-]+\.
        | \.(?:mp4|m4v|mkv|webm|avi|mov|mpe?g|mp3|aac|m4a|wav|3gp|flv|wmv|m2?ts|gif|jpe?g|png|heif|heic|webp|img|avif|dng|tiff?|bmp|raw|log|txt|zip|json)(?![a-z0-9])
        """, Options, 100)]
    private static partial Regex FileOrAddress();

    [GeneratedRegex("""
        (?:文件名|文件路径|路径|输入文件|输出文件|日志文件|设备|开始处理|作业开始|作业完成|作业取消|作业已取消|已清理未完成的输出|图片失败|退回系统解码)\s*[:：=]
        | (?:没能加入队列|读取视频信息失败)\( | \[作业\].*·\s*输入\s | ·\s*输入\s.+\s·
        | (?:姓名|昵称|手机号?|电话|邮箱|身份证|账号|用户名|序列号|设备名|设备标识|口令|密钥|密码|令牌|微信号?|QQ号?)["']?\s*[:：=]
        | wxid_[a-z0-9]+ | (?:authorization|bearer|cookie|token|passw(?:or)?d|api[_-]?key|secret|signature|android[_ -]?id|device[_ -]?(?:id|name)|ssid|imei|imsi|serial(?:number)?|user[_-]?(?:name|id)?|file[_-]?name|path|email|phone|full[_-]?name|display[_-]?name)(?:["']?\s*[:=：]|\s+\S+)
        """, Options, 100)]
    private static partial Regex PrivateField();

    [GeneratedRegex("""
        (?:\d{1,3}\.){3}\d{1,3} | (?:[0-9a-f]{2}[:-]){5}[0-9a-f]{2}
        | (?:[0-9a-f]{1,4}:){4,} | [0-9a-f]{1,4}::[0-9a-f:]
        | (?:\d[ -]?){11} | [0-9a-f]{24} | [0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}
        """, Options, 100)]
    private static partial Regex Identifier();

    internal static bool IsSafe(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLine ||
            text.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0) return false;
        try { return !FileOrAddress().IsMatch(text) && !PrivateField().IsMatch(text) && !Identifier().IsMatch(text); }
        catch (RegexMatchTimeoutException) { return false; }
    }

    // Do not forward unframed continuation lines from historical exceptions or
    // partial records at the start of a rotated file.
    internal static bool IsStoredRecord(string line) =>
        ((line.Length > 10 && line[0] == '[' && line[3] == ':' && line[6] == ':' &&
          (line[9] == ']' || (line.Length > 13 && line[9] == '.' && line[13] == ']'))) ||
         line.StartsWith("===== 应用启动 ", StringComparison.Ordinal) ||
         line.StartsWith("[日志轮转]", StringComparison.Ordinal)) && IsSafe(line);

    internal static string FilterText(string text)
    {
        var result = new StringBuilder();
        using var lines = new StringReader(text);
        while (lines.ReadLine() is string line)
            if (IsSafe(line)) result.AppendLine(line);
        return result.ToString().TrimEnd();
    }

    // Bound memory even if an old log contains a very long native exception.
    // Keep the destination owned by ContentResolver and never fall back to a raw copy.
    internal static void Export(Stream source, Stream destination)
    {
        using var reader = new StreamReader(source, Encoding.UTF8, true, 8192, leaveOpen: true);
        using var writer = new StreamWriter(destination, new UTF8Encoding(false), 8192, leaveOpen: true);
        char[] chunk = new char[8192];
        var row = new StringBuilder(256);
        bool overflow = false;
        int read;
        while ((read = reader.Read(chunk, 0, chunk.Length)) > 0)
        {
            for (int i = 0; i < read; i++)
            {
                char c = chunk[i];
                if (c == '\n')
                {
                    if (!overflow)
                    {
                        string line = row.ToString().TrimEnd('\r');
                        if (IsStoredRecord(line)) writer.WriteLine(line);
                    }
                    row.Clear();
                    overflow = false;
                }
                else if (row.Length < MaxLine) row.Append(c);
                else overflow = true;
            }
        }
        // The app always appends a newline. An unterminated last line may be a
        // concurrent write with the identifying extension or URL still missing.
    }
}
