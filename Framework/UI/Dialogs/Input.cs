using System.Linq;
using System.Windows;
using Microsoft.Extensions.Logging;

namespace TY.Framework.UI.Dialogs;

public sealed record InputRequest(string Title, string Label, string Value, string ConfirmText);

public interface IInput
{
    string? Ask(InputRequest request);
}

public sealed class DialogInput : IInput
{
    private readonly ILogger<DialogInput> _logger;

    public DialogInput(ILogger<DialogInput> logger)
    {
        _logger = logger;
    }

    public string? Ask(InputRequest request)
    {
        Application? application = Application.Current;

        if (application is null)
        {
            _logger.LogWarning("没有可用的应用实例，输入弹窗跳过");

            return null;
        }

        InputDialog dialog = new(request)
        {
            Owner = Owner(application)
        };

        if (dialog.ShowDialog() != true)
        {
            _logger.LogInformation("输入弹窗 {Title} 被取消", request.Title);

            return null;
        }

        return dialog.Value;
    }

    private static Window? Owner(Application application)
    {
        Window[] windows = [.. application.Windows.OfType<Window>().Where(window => window.IsVisible)];

        return windows.FirstOrDefault(window => window.IsActive) ?? windows.FirstOrDefault();
    }
}
