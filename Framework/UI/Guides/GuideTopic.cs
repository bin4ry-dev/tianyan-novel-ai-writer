using System.Collections.Generic;

namespace TY.Framework.UI.Guides;

public sealed record GuideNote(string Title, string Body);

public sealed record GuideTopic(string Title, IReadOnlyList<GuideNote> Notes)
{
    public bool IsEmpty => Notes.Count == 0;
}
