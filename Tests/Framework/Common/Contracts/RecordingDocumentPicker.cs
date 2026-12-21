using global::TY.Framework.Common.Contracts;

namespace TY.Tests.Framework.Common.Contracts;

public sealed class RecordingDocumentPicker : IDocumentPicker
{
    public PickedDocument? Document { get; init; }

    public bool TryPick(out PickedDocument? document)
    {
        document = Document;

        return Document is not null;
    }
}
