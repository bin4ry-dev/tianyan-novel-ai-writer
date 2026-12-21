namespace TY.Framework.Common.Contracts;

public sealed record PickedDocument(string Name, string Text);

public interface IDocumentPicker
{
    bool TryPick(out PickedDocument? document);
}
