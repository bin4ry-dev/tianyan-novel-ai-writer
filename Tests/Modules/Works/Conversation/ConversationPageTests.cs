using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using Microsoft.Extensions.DependencyInjection;
using global::TY.Framework.UI.Chat;
using global::TY.Framework.UI.Menus;
using global::TY.Framework.UI.Shell;
using global::TY.Framework.UI.Trees;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public class ConversationPageTests
{
    [Fact]
    public void TheShellSlotIsFilledByTheWorksBusinessAndBuildsItsPageLazily()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            IServiceProvider provider = global::TY.Bootstrap.DependencyInjection.Build();

            ChatSlot slot = provider.GetRequiredService<ChatSlot>();

            Assert.True(slot.IsFilled);
            Assert.IsType<ConversationPage>(slot.Page);
            Assert.Same(slot.Page, slot.Page);
        });
    }

    [Fact]
    public void AnEmptySlotStillLetsTheShellComeUp()
    {
        Assert.False(ChatSlot.Empty.IsFilled);
        Assert.Null(ChatSlot.Empty.Page);
    }

    [Fact]
    public void ThePageCarriesTheThreeSectionsAndTheComposer()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            IServiceProvider provider = global::TY.Bootstrap.DependencyInjection.Build();

            Stopwatch clock = Stopwatch.StartNew();

            ConversationPage page = provider.GetRequiredService<ConversationPage>();

            clock.Stop();

            Assert.NotNull(page.Content);
            Assert.IsType<ConversationViewModel>(page.DataContext);
            Assert.True(clock.ElapsedMilliseconds < 400, $"首次构造 {clock.ElapsedMilliseconds} 毫秒");

            Grid layout = Assert.IsType<Grid>(page.Content);

            Assert.Equal(3, layout.RowDefinitions.Count);
            Assert.Contains(layout.Children.Cast<object>(), child => child is ComposerBar);
            Assert.NotNull(page.FindName("StatusStrip"));
        });
    }

    [Fact]
    public void TheHeaderCarriesTheConversationsPickerAndTheActionsButton()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            IServiceProvider provider = global::TY.Bootstrap.DependencyInjection.Build();

            ConversationPage page = provider.GetRequiredService<ConversationPage>();

            Grid layout = Assert.IsType<Grid>(page.Content);
            Border header = layout.Children.OfType<Border>().First();
            Grid bar = Assert.IsType<Grid>(header.Child);

            ToggleButton picker = Assert.IsType<ToggleButton>(page.FindName("ConversationsToggle"));

            Assert.Equal(ChatText.Conversations, AutomationProperties.GetName(picker));
            Assert.False(picker.IsChecked);

            Popup popup = bar.Children.OfType<Popup>().Single(open => open.PlacementTarget == picker);

            Assert.False(popup.IsOpen);

            Border surface = Assert.IsType<Border>(popup.Child);
            Grid panel = Assert.IsType<Grid>(surface.Child);

            Assert.Equal(0, panel.MinHeight);

            TreeList tree = panel.Children.OfType<TreeList>().Single();

            Assert.NotNull(tree.NodeTemplate);
            Assert.True(ContextMenuHost.GetSelectsOnRightClick(surface));

            TextBlock empty = panel.Children.OfType<TextBlock>().Single();

            Assert.Equal(WorksText.StatusConversationEmpty, empty.Text);
            Assert.False(empty.IsHitTestVisible);

            Button actions = Assert.IsType<Button>(page.FindName("ConversationMenuButton"));

            Assert.Equal(WorksText.AccessConversationMenu, AutomationProperties.GetName(actions));

            ConversationViewModel viewModel = Assert.IsType<ConversationViewModel>(page.DataContext);

            Assert.NotEmpty(viewModel.Catalog.Menu);
        });
    }

    [Fact]
    public void ThePlanButtonStaysOutOfSightUntilAPlanIsRunning()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            IServiceProvider provider = global::TY.Bootstrap.DependencyInjection.Build();

            ConversationPage page = provider.GetRequiredService<ConversationPage>();

            ToggleButton plan = Assert.IsType<ToggleButton>(page.FindName("PlanToggle"));

            Assert.Equal(WorksPlanText.AccessPlanCard, AutomationProperties.GetName(plan));
            Assert.False(plan.IsChecked);

            ConversationViewModel viewModel = Assert.IsType<ConversationViewModel>(page.DataContext);

            Assert.False(viewModel.PlanBar.HasPlan);
            Assert.Equal(string.Empty, viewModel.PlanBar.Count);
            Assert.False(viewModel.PlanBar.IsOpen);

            Grid layout = Assert.IsType<Grid>(page.Content);
            Border header = layout.Children.OfType<Border>().First();
            Grid bar = Assert.IsType<Grid>(header.Child);

            Popup popup = bar.Children.OfType<Popup>().Single(open => open.PlacementTarget == plan);

            Assert.False(popup.IsOpen);
            Assert.False(popup.StaysOpen);
        });
    }

    [Fact]
    public void BothPlanPopupButtonsReachTheirCommandsOnceThePopupOpens()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            IServiceProvider provider = global::TY.Bootstrap.DependencyInjection.Build();

            ConversationPage page = provider.GetRequiredService<ConversationPage>();
            ConversationViewModel viewModel = Assert.IsType<ConversationViewModel>(page.DataContext);

            System.Windows.Window window = new()
            {
                Width = 480,
                Height = 600,
                Left = -20000,
                Top = -20000,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStyle = System.Windows.WindowStyle.None,
                Content = page
            };

            try
            {
                window.Show();
                window.UpdateLayout();

                viewModel.PlanBar.IsOpen = true;

                window.UpdateLayout();

                Button locate = Assert.IsType<Button>(page.FindName("PlanLocate"));
                Button act = Assert.IsType<Button>(page.FindName("PlanAct"));

                Assert.Same(viewModel.PlanBar.LocateCommand, locate.Command);
                Assert.Same(viewModel.ActCommand, act.Command);
            }
            finally
            {
                viewModel.PlanBar.IsOpen = false;

                window.Close();
            }
        });
    }

    [Fact]
    public void TheMarkdownEngineRendersTheBlocksAWriterActuallyUses()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Stopwatch first = Stopwatch.StartNew();

            Assert.NotNull(ChatDocuments.Render("# 标题"));

            first.Stop();

            Stopwatch again = Stopwatch.StartNew();

            Assert.NotNull(ChatDocuments.Render("正文段落\n\n- 一\n- 二\n\n> 引用\n\n```csharp\nint 数 = 1;\n```"));

            again.Stop();

            Assert.Null(ChatDocuments.Render(string.Empty));
        });
    }
}
