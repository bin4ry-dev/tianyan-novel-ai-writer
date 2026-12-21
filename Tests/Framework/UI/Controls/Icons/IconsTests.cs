using System;
using System.Windows;
using System.Windows.Media;
using global::TY.Framework.UI.Icons;
using Xunit;

namespace TY.Tests.Framework.UI.Icons;

public class IconsTests
{
    [Fact]
    public void EveryIconKeyResolvesToADrawing()
    {
        TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ResourceDictionary icons = new()
            {
                Source = new Uri("pack://application:,,,/天衍;component/Framework/UI/Controls/Icons/Icons.xaml")
            };

            string[] imageKeys =
            [
                IconKeys.Library,
                IconKeys.Settings,
                IconKeys.Appearance,
                IconKeys.File,
                IconKeys.Config,
                IconKeys.Notification,
                IconKeys.About,
                IconKeys.Font,
                IconKeys.Language,
                IconKeys.Window,
                IconKeys.Backup,
                IconKeys.Cleanup,
                IconKeys.Network,
                IconKeys.Lens,
                IconKeys.Cards,
                IconKeys.Globe,
                IconKeys.Person,
                IconKeys.Banner,
                IconKeys.Pin,
                IconKeys.Branch,
                IconKeys.Document,
                IconKeys.Books,
                IconKeys.Page,
                IconKeys.Grid,
                IconKeys.Think,
                IconKeys.Pen,
                IconKeys.Trash
            ];

            foreach (string key in imageKeys)
            {
                Assert.True(icons.Contains(key), $"图标资源缺失：{key}");
                Assert.IsType<DrawingImage>(icons[key]);
            }

            foreach (string key in new[] { IconKeys.WindowMaximize, IconKeys.WindowRestore, IconKeys.WindowPin, IconKeys.Guide })
            {
                Assert.True(icons.Contains(key), $"图标资源缺失：{key}");
                Assert.IsAssignableFrom<Geometry>(icons[key]);
            }
        });
    }

    [Fact]
    public void NavigationEntriesUseDistinctIcons()
    {
        Assert.NotEqual(IconKeys.Appearance, IconKeys.File);
        Assert.NotEqual(IconKeys.Library, IconKeys.Settings);
    }
}
