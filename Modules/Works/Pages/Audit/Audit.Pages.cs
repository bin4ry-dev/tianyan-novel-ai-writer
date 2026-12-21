using System.Linq;
using TY.Framework.UI.Documents;

namespace TY.Modules.Works;

public sealed class AuditPages
{
    public const string TabId = "Audit";

    private readonly DocumentTabHost _documents;

    private readonly AuditViewModel _viewModel;

    public AuditPages(DocumentTabHost documents, AuditViewModel viewModel)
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
            WorksText.LeafAudit,
            new AuditPage(_viewModel),
            () => WorksGuides.Audit);
    }
}
