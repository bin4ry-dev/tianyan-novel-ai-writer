using System.Threading.Tasks;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Chat;

namespace TY.Modules.Works;

public sealed class ConversationActions
{
    private readonly IClipboard _clipboard;

    public ConversationActions(IClipboard clipboard)
    {
        _clipboard = clipboard;
    }

    public async Task<string?> CopyAsync(ChatBubble? bubble)
    {
        return await CopyTextAsync(bubble?.Body);
    }

    public async Task<string?> CopyTextAsync(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return await _clipboard.TrySetTextAsync(text) ? null : ChatText.StatusCopyFailed;
    }
}
