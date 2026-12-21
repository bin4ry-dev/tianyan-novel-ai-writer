using System.Collections.Generic;
using global::TY.Framework.UI.Dialogs;

namespace TY.Tests.Framework.UI.Dialogs;

public sealed class RecordingConfirm : IConfirm
{
    public List<ConfirmRequest> Asked { get; } = new();

    public bool Answer { get; set; } = true;

    public bool Ask(ConfirmRequest request)
    {
        Asked.Add(request);

        return Answer;
    }
}
