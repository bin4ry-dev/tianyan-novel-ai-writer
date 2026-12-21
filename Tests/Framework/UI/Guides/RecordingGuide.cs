using System.Collections.Generic;
using global::TY.Framework.UI.Guides;

namespace TY.Tests.Framework.UI.Guides;

public sealed class RecordingGuide : IGuide
{
    public List<GuideTopic> Shown { get; } = [];

    public void Show(GuideTopic topic)
    {
        Shown.Add(topic);
    }
}
