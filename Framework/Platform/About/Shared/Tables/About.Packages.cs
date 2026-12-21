using System.Collections.Generic;

namespace TY.Framework.Platform.About;

public sealed record AboutPackage(string Name, string Version, string License, string Purpose);

public static class AboutPackages
{
    public static IReadOnlyList<AboutPackage> All { get; } =
    [
        new AboutPackage("Microsoft.Extensions.DependencyInjection", "10.0.11", "MIT", AboutText.PurposeDependencyInjection),
        new AboutPackage("Microsoft.Extensions.Logging", "10.0.11", "MIT", AboutText.PurposeLoggingAbstractions),
        new AboutPackage("CommunityToolkit.Mvvm", "8.4.2", "MIT", AboutText.PurposeMvvm),
        new AboutPackage("Notification.Wpf", "11.0.0", "MIT", AboutText.PurposeToast),
        new AboutPackage("H.NotifyIcon.Wpf", "2.4.1", "MIT", AboutText.PurposeTray),
        new AboutPackage("MdXaml", "1.27.0", "MIT", AboutText.PurposeMarkdown),
        new AboutPackage("AvalonEdit", "6.3.0.90", "MIT", AboutText.PurposeVirtualText),
        new AboutPackage("gong-wpf-dragdrop", "4.0.0", "BSD 3-Clause", AboutText.PurposeDragDrop),
        new AboutPackage("Serilog", "4.4.0", "Apache-2.0", AboutText.PurposeSerilog),
        new AboutPackage("Serilog.Extensions.Logging", "10.0.0", "Apache-2.0", AboutText.PurposeSerilogBridge),
        new AboutPackage("Serilog.Sinks.File", "7.0.0", "Apache-2.0", AboutText.PurposeSerilogFile),
        new AboutPackage("Serilog.Sinks.Async", "2.1.0", "Apache-2.0", AboutText.PurposeSerilogAsync),
        new AboutPackage("Serilog.Sinks.Console", "6.1.1", "Apache-2.0", AboutText.PurposeSerilogConsole),
        new AboutPackage("Microsoft.Extensions.AI", "10.9.0", "MIT", AboutText.PurposeAiMiddleware),
        new AboutPackage("Microsoft.Extensions.AI.OpenAI", "10.9.0", "MIT", AboutText.PurposeAiOpenAI),
        new AboutPackage("OpenAI", "2.12.0", "MIT", AboutText.PurposeOpenAI),
        new AboutPackage("Anthropic", "12.44.0", "MIT", AboutText.PurposeAnthropic),
        new AboutPackage("Google.GenAI", "1.20.0", "Apache-2.0", AboutText.PurposeGemini),
        new AboutPackage("Microsoft.Agents.AI", "1.19.0", "MIT", AboutText.PurposeAgents),
        new AboutPackage("Microsoft.Agents.AI.Workflows", "1.19.0", "MIT", AboutText.PurposeWorkflows),
        new AboutPackage("System.Threading.RateLimiting", "10.0.11", "MIT", AboutText.PurposeRateLimiting),
        new AboutPackage("Microsoft.Data.Sqlite", "10.0.11", "MIT", AboutText.PurposeSqlite),
        new AboutPackage("Microsoft.ML.OnnxRuntime", "1.25.1", "MIT", AboutText.PurposeOnnxRuntime),
        new AboutPackage("Microsoft.ML.Tokenizers", "2.0.0", "MIT", AboutText.PurposeTokenizers),
        new AboutPackage("AngleSharp", "1.8.2", "MIT", AboutText.PurposeHtmlParsing),
        new AboutPackage("SmartReader", "0.11.1", "Apache-2.0", AboutText.PurposeReadability)
    ];
}
