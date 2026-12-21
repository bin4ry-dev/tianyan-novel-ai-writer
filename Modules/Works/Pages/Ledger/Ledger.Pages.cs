using System.Linq;
using TY.Framework.UI.Documents;

namespace TY.Modules.Works;

public sealed class LedgerPages
{
    public const string TabId = "Ledger";

    private readonly DocumentTabHost _documents;

    private readonly LedgerViewModel _viewModel;

    public LedgerPages(DocumentTabHost documents, LedgerViewModel viewModel)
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
            WorksLedgerText.LeafTracking,
            new LedgerPage(_viewModel),
            () => WorksGuides.Tracking);
    }
}
