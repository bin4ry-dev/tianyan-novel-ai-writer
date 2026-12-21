using System.Linq;
using System.Windows;
using Microsoft.Extensions.Logging;

namespace TY.Framework.UI.Guides;

public interface IGuide
{
    void Show(GuideTopic topic);
}

public sealed class DialogGuide : IGuide
{
    private readonly ILogger<DialogGuide> _logger;

    public DialogGuide(ILogger<DialogGuide> logger)
    {
        _logger = logger;
    }

    public void Show(GuideTopic topic)
    {
        if (topic.IsEmpty)
        {
            _logger.LogWarning("功能介绍是空的，不弹窗：{Topic}", topic.Title);

            return;
        }

        Application? application = Application.Current;

        if (application is null)
        {
            _logger.LogWarning("没有可用的应用实例，功能介绍弹窗跳过");

            return;
        }

        GuideDialog dialog = new(topic)
        {
            Owner = Owner(application)
        };

        _logger.LogInformation("打开功能介绍 {Topic}，共 {Count} 条", topic.Title, topic.Notes.Count);

        dialog.ShowDialog();
    }

    private static Window? Owner(Application application)
    {
        Window[] windows = [.. application.Windows.OfType<Window>().Where(window => window.IsVisible)];

        return windows.FirstOrDefault(window => window.IsActive) ?? windows.FirstOrDefault();
    }
}
