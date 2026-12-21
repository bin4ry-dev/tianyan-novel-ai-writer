using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using global::TY.Framework.UI.Controls;
using Xunit;

namespace TY.Tests.Framework.UI.Styles;

public class InputsTests
{
    [Fact]
    public void ImplicitStylesCoverTheInputControls()
    {
        TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ResourceDictionary inputs = new()
            {
                Source = new Uri("pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/Inputs.xaml")
            };

            foreach (Type type in new[] { typeof(TextBox), typeof(PasswordBox), typeof(Button), typeof(ComboBox) })
            {
                Style style = Assert.IsType<Style>(inputs[type]);

                Assert.Equal(type, style.TargetType);
                Assert.Contains(style.Setters.OfType<Setter>(), setter => setter.Property == Control.TemplateProperty);
                Assert.Contains(style.Setters.OfType<Setter>(), setter => setter.Property == Control.BackgroundProperty);
            }
        });
    }

    [Fact]
    public void ComboBoxesKeepEqualCompactInsetsAroundContentAndChevron()
    {
        TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ResourceDictionary inputs = new()
            {
                Source = new Uri("pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/Inputs.xaml")
            };

            ComboBox box = new()
            {
                Style = (Style)inputs[typeof(ComboBox)],
                ItemsSource = new[] { "单步" },
                SelectedIndex = 0
            };

            Assert.Equal(new Thickness(8, 0, 8, 0), box.Padding);
            Assert.True(box.ApplyTemplate());

            System.Windows.Shapes.Path chevron = Assert.IsType<System.Windows.Shapes.Path>(box.Template.FindName("Chevron", box));

            Assert.Equal(new Thickness(0, 0, 8, 0), chevron.Margin);
        });
    }

    [Fact]
    public void ATextBoxCanCarryAPlaceholderThatVanishesOnceSomethingIsTyped()
    {
        TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ResourceDictionary inputs = new()
            {
                Source = new Uri("pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/Inputs.xaml")
            };

            TextBox box = new() { Style = (Style)inputs[typeof(TextBox)] };

            PlaceholderHelper.SetPlaceholder(box, "搜索");

            Assert.True(box.ApplyTemplate());

            TextBlock hint = Assert.IsType<TextBlock>(box.Template.FindName("Placeholder", box));

            Assert.Equal("搜索", hint.Text);
            Assert.Equal(Visibility.Visible, hint.Visibility);

            box.Text = "gpt";

            Assert.Equal(Visibility.Collapsed, hint.Visibility);
        });
    }

    [Fact]
    public void APlaceholderIsEmptyUntilSomebodySetsIt()
    {
        TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Assert.Equal(string.Empty, PlaceholderHelper.GetPlaceholder(new TextBox()));
        });
    }

    [Fact]
    public void APasswordBoxCarriesThatSamePlaceholderAndDropsItOnceSomethingIsTyped()
    {
        TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            PasswordBoxHelper.WatchEmptiness();

            ResourceDictionary inputs = new()
            {
                Source = new Uri("pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/Inputs.xaml")
            };

            PasswordBox box = new() { Style = (Style)inputs[typeof(PasswordBox)] };

            PlaceholderHelper.SetPlaceholder(box, "密码");

            Assert.True(box.ApplyTemplate());

            TextBlock hint = Assert.IsType<TextBlock>(box.Template.FindName("Placeholder", box));

            Assert.Equal("密码", hint.Text);
            Assert.Equal(Visibility.Visible, hint.Visibility);

            box.Password = "hunter2hunter";

            Assert.Equal(Visibility.Collapsed, hint.Visibility);

            box.Password = string.Empty;

            Assert.Equal(Visibility.Visible, hint.Visibility);
        });
    }
}
