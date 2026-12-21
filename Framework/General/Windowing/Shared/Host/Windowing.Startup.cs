using System;
using System.IO;
using System.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace TY.Framework.General.Windowing;

public sealed record StartupEntryState(bool CanChange, bool IsEnabled, bool IsCurrent);

public interface IStartupEntry
{
    StartupEntryState Read();

    bool TrySet(bool enabled);
}

public sealed class RegistryStartupEntry : IStartupEntry
{
    public const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";

    public const string ValueName = "天衍";

    private readonly ILogger<RegistryStartupEntry> _logger;

    public RegistryStartupEntry(ILogger<RegistryStartupEntry> logger)
    {
        _logger = logger;
    }

    public static string? Executable => Environment.ProcessPath;

    public static string? Command => Executable is null ? null : "\"" + Executable + "\"";

    public StartupEntryState Read()
    {
        string? command = Command;
        string? stored = ReadStored();

        return new StartupEntryState(
            command is not null,
            stored is not null,
            stored is not null && command is not null && string.Equals(stored, command, StringComparison.OrdinalIgnoreCase));
    }

    public bool TrySet(bool enabled)
    {
        if (Command is not string command)
        {
            _logger.LogWarning("取不到可执行文件路径，开机自启项未改动");

            return false;
        }

        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);

            if (key is null)
            {
                _logger.LogWarning("打不开当前用户的启动项注册表键，开机自启项未改动");

                return false;
            }

            if (enabled)
            {
                key.SetValue(ValueName, command, RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, false);
            }

            _logger.LogInformation("开机自启改为 {Enabled}，命令 {Command}", enabled, command);

            return true;
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            _logger.LogWarning(exception, "写入开机自启项失败，注册表不可写");

            return false;
        }
    }

    private string? ReadStored()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath);

            return key?.GetValue(ValueName) as string;
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            _logger.LogWarning(exception, "读取开机自启项失败，注册表不可读");

            return null;
        }
    }

    private static bool IsExpected(Exception exception)
    {
        return exception is UnauthorizedAccessException or SecurityException or IOException;
    }
}
