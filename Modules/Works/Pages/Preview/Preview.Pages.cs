using System.Linq;
using TY.Framework.UI.Documents;

namespace TY.Modules.Works;

public sealed class PreviewPages
{
    public const string TabId = "Preview";

    private readonly DocumentTabHost _documents;

    private readonly PreviewViewModel _viewModel;

    public PreviewPages(DocumentTabHost documents, PreviewViewModel viewModel)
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
            WorksText.LeafPreview,
            new PreviewPage(_viewModel),
            () => WorksGuides.Preview);
    }
}
