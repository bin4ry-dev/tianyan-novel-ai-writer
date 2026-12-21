using System.Collections.Generic;
using global::TY.Framework.UI.Dialogs;

namespace TY.Tests.Framework.UI.Dialogs;

public sealed class RecordingInput : IInput
{
    public List<InputRequest> Asked { get; } = new();

    public string? Answer { get; set; }

    public string? Ask(InputRequest request)
    {
        Asked.Add(request);

        return Answer;
    }
}
