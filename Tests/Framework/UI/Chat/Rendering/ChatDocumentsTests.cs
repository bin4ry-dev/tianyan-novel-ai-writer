using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using global::TY.Framework.Appearance.Typography;
using global::TY.Framework.UI.Chat;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class ChatDocumentsTests
{
    private const string Body = "正文 hello\n\n`code`";

    [Fact]
    public void TheRenderedBodyFollowsTheGlobalFontInsteadOfTheMarkdownDefault()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody view = new();
            Window window = Offscreen(view);

            try
            {
                window.Show();
                view.Markdown = Body;
                window.UpdateLayout();

                FlowDocument document = view.Document;
                Assert.Equal(TypographyScale.DefaultFamily, document.FontFamily.Source);
                Assert.NotEqual("Georgia", document.FontFamily.Source);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void TheMarkdownEngineOnItsOwnPicksAFontThatIsNotTheGlobalOne()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            FlowDocument document = Assert.IsType<FlowDocument>(ChatDocuments.Render(Body));

            Assert.NotEqual(TypographyScale.DefaultFamily, document.FontFamily.Source);
        });
    }

    private static Window Offscreen(FrameworkElement content)
    {
        Window window = new()
        {
            Width = 600,
            Height = 400,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            Content = content
        };

        window.Resources.MergedDictionaries.Add(TypographyScale.CreateResources(new TypographyOptions()));
        window.SetResourceReference(Control.FontFamilyProperty, TypographyScale.FamilyKey);

        return window;
    }
}
