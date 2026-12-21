using System.Linq;
using TY.Framework.UI.Documents;

namespace TY.Modules.Works;

public sealed class PackagingPages
{
    public const string TabId = "Packaging";

    private readonly DocumentTabHost _documents;

    private readonly PackagingViewModel _viewModel;

    public PackagingPages(DocumentTabHost documents, PackagingViewModel viewModel)
    {
        _documents = documents;
        _viewModel = viewModel;
    }

    public DocumentTab Open()
    {
        if (_documents.Tabs.FirstOrDefault(tab => tab.Id == TabId) is { } opened)
        {
            _documents.Activate(opened);

            return opened;
        }

        return _documents.Open(
            TabId,
            WorksText.LeafPackage,
            new PackagingPage(_viewModel),
            () => WorksGuides.Package);
    }

    public DocumentTab Open(WorkPackageReport report)
    {
        _viewModel.Expect(report);

        if (Showing() && _documents.ActiveTab is { } shown)
        {
            Reload();

            return shown;
        }

        return Open();
    }

    public void Settle(WorkPackageReport report)
    {
        if (!Showing())
        {
            return;
        }

        _viewModel.Expect(report);

        Reload();
    }

    private bool Showing()
    {
        return _documents.ActiveTab?.Id == TabId;
    }

    private void Reload()
    {
        if (_viewModel.LoadCommand.CanExecute(null))
        {
            _viewModel.LoadCommand.Execute(null);
        }
    }
}
