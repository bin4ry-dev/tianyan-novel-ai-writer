using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Appearance.Typography;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Framework.Appearance.Typography;

public sealed class TypographyProbeTests(ITestOutputHelper output)
{
    [Fact(Explicit = true)]
    public void ReportFontPreviewAndResourceReplacement()
    {
        ProbeReport report = new("D13 字体预览和真实动态资源更新");
        UIThread.Run(() =>
        {
            using Process process = Process.GetCurrentProcess();
            process.Refresh();
            long before = process.PrivateMemorySize64;
            IReadOnlyList<FontChoice> families = report.Measure("D13 首次系统字体列表", TypographyService.AvailableFamilies);
            process.Refresh();
            report.Count("D13 枚举后私有提交增加字节", process.PrivateMemorySize64 - before);
            report.Count("D13 字体候选数量", families.Count);
            FrameworkElementFactory text = new(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(FontChoice.Name)));
            text.SetBinding(TextBlock.FontFamilyProperty, new System.Windows.Data.Binding(nameof(FontChoice.Preview)));
            FrameworkElementFactory panel = new(typeof(VirtualizingStackPanel));
            panel.SetValue(VirtualizingPanel.VirtualizationModeProperty, VirtualizationMode.Recycling);
            ComboBox box = new()
            {
                ItemsSource = families,
                ItemTemplate = new DataTemplate { VisualTree = text },
                ItemsPanel = new ItemsPanelTemplate(panel),
                MaxDropDownHeight = 320,
                Width = 260
            };
            Window window = new() { Width = 400, Height = 500, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, Content = box };
            string root = Path.Combine(Path.GetTempPath(), "天衍字体探针-" + Guid.NewGuid().ToString("N"));

            try
            {
                window.Show();
                window.UpdateLayout();
                report.Measure("D13 首次打开带自身字体预览的下拉", () =>
                {
                    box.IsDropDownOpen = true;
                    window.UpdateLayout();
                    box.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);

                    return true;
                });
                int realized = Enumerable.Range(0, families.Count).Count(index => box.ItemContainerGenerator.ContainerFromIndex(index) is not null);
                Assert.InRange(realized, 1, Math.Max(1, families.Count / 2));
                report.Count("D13 首次实际实例化字体项", realized);
                process.Refresh();
                report.Count("D13 展开后私有提交增加字节", process.PrivateMemorySize64 - before);
                box.IsDropDownOpen = false;
                TypographyService service = new(new TypographyOptionsStore(new StoragePathHelper(root, true), new JsonStore()), NullLogger<TypographyService>.Instance);
                StackPanel surface = new();

                for (int index = 0; index < 100; index++)
                {
                    TextBlock label = new() { Text = "字体字号动态资源预览" };
                    label.SetResourceReference(TextBlock.FontFamilyProperty, TypographyScale.FamilyKey);
                    label.SetResourceReference(TextBlock.FontSizeProperty, TypographyScale.BaseKey);
                    label.SetResourceReference(TextBlock.FontWeightProperty, TypographyScale.WeightKey);
                    surface.Children.Add(label);
                }

                window.Content = surface;
                service.Merge(surface.Resources.MergedDictionaries, new TypographyOptions());
                window.UpdateLayout();

                for (int round = 0; round <= report.Repeat; round++)
                {
                    report.Warming = round == 0;
                    report.Measure("D13 100处绑定切换字号整份字典及布局", () =>
                    {
                        foreach (double size in new[] { 13d, 18d, 14d })
                        {
                            service.Merge(surface.Resources.MergedDictionaries, new TypographyOptions { Size = size });
                            window.UpdateLayout();
                        }

                        return true;
                    });
                    Assert.All(surface.Children.Cast<TextBlock>(), label => Assert.Equal(14, label.FontSize));
                    Assert.Single(surface.Resources.MergedDictionaries);
                }

                report.Output("D13 保留预览和字号输出", "自身字体预览；末字号14；资源字典一份");
            }
            finally
            {
                box.IsDropDownOpen = false;
                window.Close();

                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        });
        report.Write(output);
    }
}
