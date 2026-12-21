using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using TY.Framework.UI.Controls;

namespace TY.Modules.Works;

public sealed class SheetFieldTemplates : DataTemplateSelector
{
    public const string TextKey = "SheetTextTemplate";

    public const string NumberKey = "SheetNumberTemplate";

    public const string ChoiceKey = "SheetChoiceTemplate";

    public const string LinksKey = "SheetLinksTemplate";

    public const string ReferenceOneKey = "SheetReferenceOneTemplate";

    public const string TableKey = "SheetTableTemplate";

    public const string ReadOnlyKey = "SheetReadOnlyTemplate";

    public const string ReadOnlyLineKey = "SheetReadOnlyLineTemplate";

    public const string LineKey = "SheetLineTemplate";

    public static string KeyFor(SheetField field)
    {
        return field.Kind switch
        {
            WorkFieldKind.Table => TableKey,
            WorkFieldKind.Reference when field.Multiple => LinksKey,
            WorkFieldKind.Reference => ReferenceOneKey,
            _ when field.IsReadOnly && field.SingleLine => ReadOnlyLineKey,
            _ when field.IsReadOnly => ReadOnlyKey,
            WorkFieldKind.Choice => ChoiceKey,
            WorkFieldKind.Number => NumberKey,
            WorkFieldKind.Text when field.SingleLine => LineKey,
            _ => TextKey
        };
    }

    public override DataTemplate? SelectTemplate(object item, DependencyObject container)
    {
        if (item is not SheetField field || container is not FrameworkElement element)
        {
            return null;
        }

        return element.TryFindResource(KeyFor(field)) as DataTemplate;
    }
}

public sealed class SheetReadingTemplates : DataTemplateSelector
{
    public const string ValueKey = "SheetReadValueTemplate";

    public const string ArticleKey = "SheetReadArticleTemplate";

    public const string TableKey = "SheetReadTableTemplate";

    public static string KeyFor(SheetField field)
    {
        return field.Kind switch
        {
            WorkFieldKind.Table => TableKey,
            _ when field.IsArticle => ArticleKey,
            _ => ValueKey
        };
    }

    public override DataTemplate? SelectTemplate(object item, DependencyObject container)
    {
        if (item is not SheetField field || container is not FrameworkElement element)
        {
            return null;
        }

        return element.TryFindResource(KeyFor(field)) as DataTemplate;
    }
}

public partial class SheetPage : UserControl
{
    public const int TickSeconds = 1;

    public const double ArticleFloor = 120;

    public const double FallbackGap = 12;

    private readonly SheetViewModel _viewModel;

    private readonly DispatcherTimer _timer;

    private FrameworkElement? _anchor;

    public SheetPage(SheetViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel;
        DataContext = viewModel;

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(TickSeconds)
        };

        _timer.Tick += OnTick;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        PageRoot.SizeChanged += OnPageResized;
    }

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (!_viewModel.IsReadOnly)
        {
            _timer.Start();
        }
    }

    private void OnPageResized(object sender, SizeChangedEventArgs args)
    {
        Align();
    }

    private void Align()
    {
        if (_anchor is not { IsVisible: true } box || !_viewModel.IsWriting)
        {
            return;
        }

        PageRoot.UpdateLayout();

        double chrome = Panel.ActualHeight - Article.ActualHeight;

        if (chrome <= 0)
        {
            return;
        }

        double wanted = PageRoot.ActualHeight - Bottom(box) - Gap(box) - chrome - Panel.Margin.Bottom;

        Article.Height = Math.Max(ArticleFloor, wanted);

        PageRoot.UpdateLayout();

        Settle(box);
    }

    private void Settle(FrameworkElement box)
    {
        if (Scroller() is not { } scroller)
        {
            return;
        }

        double drift = Bottom(box) + Gap(box) - Top();

        if (Math.Abs(drift) < 1)
        {
            return;
        }

        scroller.ScrollToVerticalOffset(scroller.VerticalOffset + drift);
        PageRoot.UpdateLayout();
    }

    private double Bottom(FrameworkElement box)
    {
        return box.TransformToAncestor(PageRoot).Transform(new Point(0, box.ActualHeight)).Y;
    }

    private double Top()
    {
        return Panel.TransformToAncestor(PageRoot).Transform(default).Y;
    }

    private static double Gap(FrameworkElement box)
    {
        for (DependencyObject? walk = box; walk is not null; walk = VisualTreeHelper.GetParent(walk))
        {
            if (walk is FormFlowPanel flow)
            {
                return flow.RowSpacing;
            }
        }

        return FallbackGap;
    }

    private ScrollViewer? Scroller()
    {
        return Descendant<ScrollViewer>(EditorBody);
    }

    private static TFound? Descendant<TFound>(DependencyObject root)
        where TFound : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);

        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is TFound found)
            {
                return found;
            }

            if (Descendant<TFound>(child) is { } deeper)
            {
                return deeper;
            }
        }

        return null;
    }

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        _timer.Stop();

        if (!_viewModel.IsReadOnly)
        {
            _viewModel.Flush();
        }
    }

    private void OnTick(object? sender, EventArgs args)
    {
        if (_viewModel.IdleCommand.CanExecute(null))
        {
            _viewModel.IdleCommand.Execute(null);
        }
    }

    private void OnArticleFocused(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: SheetField field })
        {
            return;
        }

        _viewModel.WriteCommand.Execute(field);

        if (!_viewModel.IsWriting)
        {
            return;
        }

        _anchor = sender as FrameworkElement;

        Dispatcher.InvokeAsync(
            () =>
            {
                Align();

                Article.Focus();
                Article.CaretIndex = Article.Text.Length;
            },
            DispatcherPriority.Input);
    }
}
