using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using TY.Framework.UI.Documents;

namespace TY.Framework.UI.Navigation;

public sealed class NavigationPanelFactory
{
    private readonly IEnumerable<NavigationLeaf> _leaves;

    private readonly IEnumerable<NavigationGroup> _businesses;

    private readonly DocumentTabHost _documents;

    private readonly ILogger<NavigationPanelViewModel> _logger;

    public NavigationPanelFactory(
        IEnumerable<NavigationLeaf> leaves,
        IEnumerable<NavigationGroup> businesses,
        DocumentTabHost documents,
        ILogger<NavigationPanelViewModel> logger)
    {
        _leaves = leaves;
        _businesses = businesses;
        _documents = documents;
        _logger = logger;
    }

    public NavigationPanelViewModel CreateViewModel(
        string title,
        IReadOnlyCollection<string> groupKeys,
        bool expandBusinesses)
    {
        NavigationPanelViewModel viewModel = new(
            title,
            _leaves.Where(leaf => groupKeys.Contains(leaf.GroupKey)),
            _businesses.Where(business => groupKeys.Contains(business.ParentKey)),
            _documents,
            _logger);

        if (!expandBusinesses)
        {
            return viewModel;
        }

        foreach (NavigationGroup group in viewModel.Groups)
        {
            group.IsExpanded = true;

            foreach (NavigationGroup business in group.Children.OfType<NavigationGroup>())
            {
                business.IsExpanded = true;
            }
        }

        return viewModel;
    }

    public NavigationPanel Create(
        string title,
        IReadOnlyCollection<string> groupKeys,
        bool expandBusinesses)
    {
        return new NavigationPanel(CreateViewModel(title, groupKeys, expandBusinesses));
    }
}
