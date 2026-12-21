using System.Linq;
using System.Windows;
using Microsoft.Extensions.Logging;
using TY.Framework.UI.Text;

namespace TY.Framework.UI.Dialogs;

public sealed record ConfirmRequest(string Title, string Message, string ConfirmText)
{
    public string CancelText { get; init; } = string.Empty;

    public bool ShowsCancelButton { get; init; } = true;

    public bool ConfirmsOnEnter { get; init; } = true;

    public string CancelLabel => CancelText.Length > 0 ? CancelText : FormText.Cancel;
}

public interface IConfirm
{
    bool Ask(ConfirmRequest request);
}

public sealed class DialogConfirm : IConfirm
{
    private readonly ILogger<DialogConfirm> _logger;

    public DialogConfirm(ILogger<DialogConfirm> logger)
    {
        _logger = logger;
    }

    public bool Ask(ConfirmRequest request)
    {
        Application? application = Application.Current;

        if (application is null)
        {
            _logger.LogWarning("没有可用的应用实例，确认弹窗跳过，按确认处理");

            return true;
        }

        ConfirmDialog dialog = new(request)
        {
            Owner = Owner(application)
        };

        bool confirmed = dialog.ShowDialog() == true;

        _logger.LogInformation("确认弹窗 {Title} 的结果 {Confirmed}", request.Title, confirmed);

        return confirmed;
    }

    private static Window? Owner(Application application)
    {
        Window[] windows = [.. application.Windows.OfType<Window>().Where(window => window.IsVisible)];

        return windows.FirstOrDefault(window => window.IsActive) ?? windows.FirstOrDefault();
    }
}
