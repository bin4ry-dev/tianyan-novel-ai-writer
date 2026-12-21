using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Serilog.Events;
using Serilog.Parsing;

namespace TY.Framework.Platform.Logging;

public sealed partial class LogPrivacy
{
    public const string Hidden = "[已隐藏]";

    private const int TemplateLimit = 2048;

    private const int ScannedFrames = 200;

    private const BindingFlags DeclaredMethods =
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly string[] PlumbingNamespaces =
    [
        "System.Runtime.CompilerServices",
        "System.Runtime.ExceptionServices",
        "System.Threading",
        "System.Threading.Tasks",
        "System.Threading.Tasks.Sources"
    ];

    private static readonly MessageTemplate SafeTemplate = new MessageTemplateParser().Parse("{Diagnostic:l}");

    private static readonly HashSet<string> Measurements = new(StringComparer.OrdinalIgnoreCase)
    {
        "Count", "Total", "Bytes", "Length", "Size", "Elapsed", "Duration", "Seconds", "Milliseconds",
        "Minutes", "Hours", "Days", "Attempt", "Attempts", "Limit", "Status", "StatusCode", "ExitCode",
        "Input", "Output", "Cached", "Tokens", "Rounds", "Calls", "Same", "Dropped", "Skipped",
        "Retained", "Deleted", "Remaining", "Completed", "Ordinal", "Index", "Width", "Height",
        "Dimension", "Dimensions", "Threads", "Items", "Steps", "Done", "Expected", "Actual",
        "Produced", "Existing", "New", "Before", "After", "Version", "Current", "Timeout", "Retries"
    };

    private static readonly string[] SensitiveNames =
        ["key", "token", "secret", "password", "credential", "account", "license", "cookie", "authorization"];

    private readonly ConditionalWeakTable<Exception, FailureStamp> _failures = new();

    [GeneratedRegex(@"[a-z][a-z0-9+.-]*://|www\.|(?:[a-z0-9-]+\.)+(?:[a-z]{2,63}|[0-9]{1,3})(?:[/:?#\s]|$)|(?:[0-9]{1,3}\.){3}[0-9]{1,3}|\[[0-9a-f:]{3,}\]|(?:localhost|[a-z0-9_-]{2,}:\d{2,5})|[a-z]:[\\/]|\\\\|[\\/][a-z0-9._-]+[\\/]|sk-[a-z0-9_-]{6,}|\bbearer\s+\S+|(?:password|api[_ -]?key|access[_ -]?token|token|key|secret|authorization|cookie|endpoint|url|uri|host|domain|site|地址|站点|端点|密码|密钥|令牌|卡密)\s*[:=：]\s*\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex PrivateLiteral();

    public LogEvent Protect(LogEvent original)
    {
        LogText text = new(LogLimits.EventCharacters);

        if (IsApplication(original)
            && original.MessageTemplate.Text.Length <= TemplateLimit
            && !PrivateLiteral().IsMatch(original.MessageTemplate.Text))
        {
            foreach (MessageTemplateToken token in original.MessageTemplate.Tokens)
            {
                if (text.Full)
                {
                    break;
                }

                switch (token)
                {
                    case TextToken literal:
                        text.Append(literal.Text.ReplaceLineEndings(" "));
                        break;
                    case PropertyToken property:
                        text.Append(Value(original, property.PropertyName));
                        break;
                }
            }
        }
        else
        {
            text.Append("日志消息已省略（隐私保护）");
        }

        if (original.Exception is { } exception)
        {
            bool stack = original.Level >= LogEventLevel.Error
                && Interlocked.Exchange(ref _failures.GetValue(Root(exception), static _ => new FailureStamp()).Written, 1) == 0;

            text.Append(Environment.NewLine);
            text.Append(ExceptionText(exception, stack, LogLimits.EventCharacters / 2, LogLimits.LogStackFrames));
        }

        return new LogEvent(original.Timestamp, original.Level, null, SafeTemplate,
            [new LogEventProperty("Diagnostic", new ScalarValue(text.ToString()))]);
    }

    public static string ExceptionSummary(Exception exception)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{Metadata(exception.GetType().FullName)}，错误码 {exception.HResult}");
    }

    public static string ExceptionText(
        Exception exception,
        bool includeStack = true,
        int limit = LogLimits.EventCharacters,
        int frames = LogLimits.ReportStackFrames)
    {
        LogText text = new(Math.Clamp(limit, 128, LogLimits.EventCharacters));
        Exception? walked = exception;

        for (int depth = 0; walked is not null && depth < 4; depth++, walked = walked.InnerException)
        {
            if (depth == 0)
            {
                text.Append(Describe(walked));
            }
            else if (!text.TryAppendLine("内部异常：" + Describe(walked)))
            {
                break;
            }

            if (includeStack && !AppendFrames(text, walked, frames))
            {
                break;
            }
        }

        return text.ToString();
    }

    private static string Describe(Exception exception)
    {
        string summary = ExceptionSummary(exception);

        return exception switch
        {
            HttpRequestException http => string.Concat(
                summary,
                http.HttpRequestError is HttpRequestError.Unknown
                    ? string.Empty
                    : string.Create(CultureInfo.InvariantCulture, $"，网络分类 {http.HttpRequestError}"),
                http.StatusCode is { } status
                    ? string.Create(CultureInfo.InvariantCulture, $"，HTTP 状态 {(int)status}")
                    : string.Empty),
            SocketException socket => string.Create(
                CultureInfo.InvariantCulture,
                $"{summary}，套接字错误码 {socket.ErrorCode}"),
            _ => summary
        };
    }

    private static bool AppendFrames(LogText text, Exception exception, int limit)
    {
        StackTrace trace = new(exception, false);
        List<string> frames = [];
        bool omitted = false;

        for (int index = 0; index < Math.Min(trace.FrameCount, ScannedFrames); index++)
        {
            if (trace.GetFrame(index)?.GetMethod() is not { } method || !Visible(method))
            {
                continue;
            }

            MethodBase logical = Logical(method);
            string frame = string.Concat(Metadata(logical.DeclaringType?.FullName), ".", Metadata(logical.Name));

            if (frames.Count > 0 && frames[^1] == frame)
            {
                continue;
            }

            if (frames.Count == limit)
            {
                omitted = true;

                break;
            }

            frames.Add(frame);
        }

        foreach (string frame in frames)
        {
            if (!text.TryAppendLine("   " + frame))
            {
                return false;
            }
        }

        return !omitted || text.TryAppendLine("   （其余调用帧已省略）");
    }

    private static MethodBase Logical(MethodBase method)
    {
        if (method.DeclaringType is not { DeclaringType: { } owner } machine)
        {
            return method;
        }

        try
        {
            if (!machine.IsDefined(typeof(CompilerGeneratedAttribute), false)
                || !(machine.IsAssignableTo(typeof(IAsyncStateMachine)) || machine.IsAssignableTo(typeof(IEnumerator))))
            {
                return method;
            }

            foreach (MethodInfo candidate in owner.GetMethods(DeclaredMethods))
            {
                foreach (StateMachineAttribute attribute in candidate.GetCustomAttributes<StateMachineAttribute>(false))
                {
                    if (attribute.StateMachineType == machine)
                    {
                        return candidate;
                    }
                }
            }
        }
        catch (Exception failure) when (failure is TypeLoadException or IOException or BadImageFormatException or NotSupportedException or CustomAttributeFormatException)
        {
            return method;
        }

        return method;
    }

    private static bool Visible(MethodBase method)
    {
        if (method.DeclaringType?.Namespace is { } space && Array.IndexOf(PlumbingNamespaces, space) >= 0)
        {
            return false;
        }

        try
        {
            return (method.MethodImplementationFlags & MethodImplAttributes.AggressiveInlining) == 0
                && !method.IsDefined(typeof(StackTraceHiddenAttribute), false)
                && method.DeclaringType?.IsDefined(typeof(StackTraceHiddenAttribute), false) != true;
        }
        catch (Exception failure) when (failure is TypeLoadException or IOException or BadImageFormatException or NotSupportedException)
        {
            return true;
        }
    }

    private static bool IsApplication(LogEvent logEvent)
    {
        return logEvent.Properties.TryGetValue("SourceContext", out LogEventPropertyValue? context)
            && context is ScalarValue { Value: string source }
            && source.StartsWith("TY.", StringComparison.Ordinal);
    }

    private static string Value(LogEvent original, string name)
    {
        if (!original.Properties.TryGetValue(name, out LogEventPropertyValue? property)
            || property is not ScalarValue { Value: { } value })
        {
            return Hidden;
        }

        if (value is bool flag && !SensitiveName(name))
        {
            return flag ? "true" : "false";
        }

        if (value is Enum enumeration && !SensitiveName(name) && Enum.IsDefined(enumeration.GetType(), enumeration))
        {
            return Enum.GetName(enumeration.GetType(), enumeration) ?? Hidden;
        }

        if (!Measurements.Contains(name))
        {
            return Hidden;
        }

        return value switch
        {
            byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal =>
                ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture),
            _ => Hidden
        };
    }

    private static bool SensitiveName(string name)
    {
        foreach (string part in SensitiveNames)
        {
            if (name.Contains(part, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static Exception Root(Exception exception)
    {
        for (int depth = 0; depth < 8 && exception.InnerException is { } inner; depth++)
        {
            exception = inner;
        }

        return exception;
    }

    private static string Metadata(string? value)
    {
        if (value is null || value.Length > 256)
        {
            return Hidden;
        }

        foreach (char character in value)
        {
            if (!char.IsLetterOrDigit(character) && character is not ('.' or '_' or '+' or '`' or '<' or '>'))
            {
                return Hidden;
            }
        }

        return value;
    }

    private sealed class FailureStamp
    {
        public int Written;
    }
}

internal sealed class LogText(int capacity)
{
    private readonly StringBuilder _text = new(Math.Min(capacity, 512));

    private bool _truncated;

    public bool Full => _text.Length >= capacity - 8;

    public void Append(string value)
    {
        int count = Math.Min(value.Length, Math.Max(0, capacity - 8 - _text.Length));

        if (count > 0 && char.IsHighSurrogate(value[count - 1]))
        {
            count--;
        }

        _text.Append(value.AsSpan(0, count));
        _truncated |= count < value.Length;
    }

    public bool TryAppendLine(string line)
    {
        if (_text.Length + Environment.NewLine.Length + line.Length > capacity - 8)
        {
            _truncated = true;

            return false;
        }

        _text.Append(Environment.NewLine).Append(line);

        return true;
    }

    public override string ToString()
    {
        return _truncated ? _text.ToString() + "[已截断]" : _text.ToString();
    }
}
