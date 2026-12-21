using System.Collections.Generic;
using TY.Framework.UI.Chat;
using TY.Framework.UI.Menus;

namespace TY.Modules.Works;

public static class ConversationTuneMenu
{
    public static IReadOnlyList<MenuEntry> Build(ConversationQuick quick)
    {
        return
        [
            MenuChoices.Nested(
                ChatText.Thinking,
                quick.Thinkings,
                quick.Thinking,
                quick.PickThinkingCommand,
                quick.CanEditThinking) with
            {
                IsExpanded = quick.IsGroupExpanded(ChatText.Thinking)
            },
            MenuChoices.Nested(
                ChatText.Tier,
                quick.Tiers,
                quick.Tier,
                quick.PickTierCommand,
                quick.CanEditTier) with
            {
                IsExpanded = quick.IsGroupExpanded(ChatText.Tier)
            },
            MenuChoices.Nested(
                ChatText.Effort,
                quick.Efforts,
                quick.Effort,
                quick.PickEffortCommand,
                quick.CanEditEffort) with
            {
                IsExpanded = quick.IsGroupExpanded(ChatText.Effort)
            },
            MenuChoices.Switch(
                ChatText.Fast,
                quick.Fast,
                quick.PickFastCommand,
                quick.CanEditFast) with
            {
                Parameter = NextFast(quick.Fast.Value)
            }
        ];
    }

    private static bool? NextFast(bool? current)
    {
        return current switch
        {
            true => false,
            false => null,
            _ => true
        };
    }
}
