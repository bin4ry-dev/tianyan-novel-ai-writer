using System.Windows;
using System.Windows.Controls;
using global::TY.Framework.UI.Chat;
using global::TY.Framework.UI.Shell;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public sealed class MessageTemplateProbeTests(ITestOutputHelper output)
{
    [Fact(Explicit = true)]
    public void ReportTemplateConstructionAndSlotReuse()
    {
        ProbeReport report = new("D6 对话模板构建与实际外壳缓存入口");
        UIThread.Run(() =>
        {
            ResourceDictionary first = report.Measure("D6 首次模板字典构建", MessageTemplateSelector.Templates);
            Assert.IsType<DataTemplate>(first[MessageTemplateSelector.ThinkingKey]);
            int constructed = 0;
            ChatSlot slot = new(() =>
            {
                constructed++;
                UserControl page = new();
                page.Resources.MergedDictionaries.Add(MessageTemplateSelector.Templates());

                return page;
            });
            object? page = slot.Page;

            for (int index = 0; index < 100; index++)
            {
                Assert.Same(page, slot.Page);
            }

            Assert.Equal(1, constructed);
            report.Count("D6 同一外壳100次读取页面构建次数", constructed);

            for (int round = 0; round <= report.Repeat; round++)
            {
                report.Warming = round == 0;
                ResourceDictionary next = report.Measure("D6 单独重复创建字典仅作定位", MessageTemplateSelector.Templates);
                Assert.IsType<DataTemplate>(next[MessageTemplateSelector.AssistantKey]);
            }

            report.Output("D6 外壳语义", "同一外壳复用页面，模板随页面仅构建一次");
        });
        report.Write(output);
    }
}
