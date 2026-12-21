using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.UI.Chat;

public static class ChatText
{
    public const string Separator = "、";

    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.UI.Chat.Resources.ChatText");

    public static string Send => Manager.Text();

    public static string Conversations => Manager.Text();

    public static string Stop => Manager.Text();

    public static string Mode => Manager.Text();

    public static string Model => Manager.Text();

    public static string ModelAuto => Manager.Text();

    public static string ModelNone => Manager.Text();

    public static string NoticeModelAuto => Manager.Text();

    public static string Approve => Manager.Text();

    public static string Reject => Manager.Text();

    public static string ApproveMore => Manager.Text();

    public static string ApproveCurrent => Manager.Text();

    public static string ApproveGlobal => Manager.Text();

    public static string ApprovePermanent => Manager.Text();

    public static string Usage => Manager.Text();

    public static string Quick => Manager.Text();

    public static string QuickShared => Manager.Text();

    public static string QuickModel => Manager.Text();

    public static string Gates => Manager.Text();

    public static string Attach => Manager.Text();

    public static string AttachPick => Manager.Text();

    public static string GateProse => Manager.Text();

    public static string GatePolish => Manager.Text();

    public static string GateFloor => Manager.Text();

    public static string GateCeiling => Manager.Text();

    public static string GateWords => Manager.Text();

    public static string NoneGateTarget => Manager.Text();

    public static string SummaryGateProse(string target, string floor, string ceiling)
    {
        return Manager.Format(nameof(SummaryGateProse), target, floor, ceiling);
    }

    public static string SummaryGatePolish(int floor, int ceiling)
    {
        return Manager.Format(nameof(SummaryGatePolish), floor, ceiling);
    }

    public static string ValidationGateRange(int lowest, int highest)
    {
        return Manager.Format(nameof(ValidationGateRange), lowest, highest);
    }

    public static string ValidationGateOrder => Manager.Text();

    public static string StatusGateSaveFailed => Manager.Text();

    public static string Edit => Manager.Text();

    public static string Primary => Manager.Text();

    public static string Fallback => Manager.Text();

    public static string PurposeChat => Manager.Text();

    public static string PurposeStructured => Manager.Text();

    public static string PurposePolish => Manager.Text();

    public static string RoleChatPrimary => Manager.Text();

    public static string RoleChatFallback => Manager.Text();

    public static string RoleStructuredPrimary => Manager.Text();

    public static string RoleStructuredFallback => Manager.Text();

    public static string RolePolishPrimary => Manager.Text();

    public static string RolePolishFallback => Manager.Text();

    public static string Thinking => Manager.Text();

    public static string Effort => Manager.Text();

    public static string Tier => Manager.Text();

    public static string Fast => Manager.Text();

    public static string Default => Manager.Text();

    public static string SwitchOn => Manager.Text();

    public static string SwitchOff => Manager.Text();

    public static string Unset => Manager.Text();

    public static string FollowChat => Manager.Text();

    public static string NoticeTuningRole(string role)
    {
        return Manager.Format(nameof(NoticeTuningRole), role);
    }

    public static string ModeStep => Manager.Text();

    public static string ModePlan => Manager.Text();

    public static string Reasoning => Manager.Text();

    public static string Me => Manager.Text();

    public static string Aide => Manager.Text();

    public static string AccessMessages => Manager.Text();

    public static string AccessPlanSteps => Manager.Text();

    public static string StatusTodoPending => Manager.Text();

    public static string StatusTodoRunning => Manager.Text();

    public static string StatusTodoDone => Manager.Text();

    public static string StatusTodoPartial => Manager.Text();

    public static string StatusTodoStopped => Manager.Text();

    public static string StatusTodoSkipped => Manager.Text();

    public static string AccessComposer => Manager.Text();

    public static string AccessExpand => Manager.Text();

    public static string AccessCopy => Manager.Text();

    public static string AccessCopySelection => Manager.Text();

    public static string AccessSelectAll => Manager.Text();

    public static string AccessDelete => Manager.Text();

    public static string AccessResize => Manager.Text();

    public static string AccessReference => Manager.Text();

    public static string AccessRemoveReference => Manager.Text();

    public static string AccessRemoveAttachment => Manager.Text();

    public static string AccessExpanded => Manager.Text();

    public static string AccessCollapsed => Manager.Text();

    public static string OpenEntry => Manager.Text();

    public static string Placeholder => Manager.Text();

    public static string StatusEmpty => Manager.Text();

    public static string StatusCancelled => Manager.Text();

    public static string StatusRunning => Manager.Text();

    public static string StatusThinking => Manager.Text();

    public static string StatusApproved => Manager.Text();

    public static string StatusRejected => Manager.Text();

    public static string StatusCopyFailed => Manager.Text();

    public static string SummaryCompacted => Manager.Text();

    public static string StatusFailed => Manager.Text();

    public static string StatusRetrying => Manager.Text();

    public static string NoticeApproval(string name)
    {
        return Manager.Format(nameof(NoticeApproval), name);
    }

    public static string NoticeApproveCurrent => Manager.Text();

    public static string NoticeApproveGlobal => Manager.Text();

    public static string NoticeApprovePermanent => Manager.Text();

    public static string NoticeReferenceLimit(int limit)
    {
        return Manager.Format(nameof(NoticeReferenceLimit), limit);
    }

    public static string SummaryUsage(string usage)
    {
        return Manager.Format(nameof(SummaryUsage), usage);
    }

    public static string PreviousGroup => Manager.Text();

    public static string NextGroup => Manager.Text();

    public static string SummaryEntryGroup(int current, int total)
    {
        return Manager.Format(nameof(SummaryEntryGroup), current, total);
    }

    public static string SummaryModelTuned(string model)
    {
        return Manager.Format(nameof(SummaryModelTuned), model);
    }

    public static string SummaryModelNoThinking(string model)
    {
        return Manager.Format(nameof(SummaryModelNoThinking), model);
    }

    public static string SummaryModelThinksAlways(string model)
    {
        return Manager.Format(nameof(SummaryModelThinksAlways), model);
    }

    public static string Searched => Manager.Text();

    public static string SummaryTool(string name)
    {
        return Manager.Format(nameof(SummaryTool), name);
    }

    public static string Thought => Manager.Text();

    public static string SummaryTimes(int count)
    {
        return Manager.Format(nameof(SummaryTimes), count);
    }

    public static string SummarySeconds(int seconds)
    {
        return seconds > 0 ? Manager.Format(nameof(SummarySeconds), seconds) : string.Empty;
    }

    public static string SummaryReasoned(int seconds)
    {
        return seconds > 0 ? Manager.Format(nameof(SummaryReasoned), seconds) : Reasoning;
    }

    public static string SummaryWaited(int seconds)
    {
        return seconds > 0 ? Manager.Format(nameof(SummaryWaited), seconds) : SummaryNotThought;
    }

    public static string SummaryNotThought => Manager.Text();

    public static string NoticeThoughtWithheld => Manager.Text();

    public static string NoticeThoughtAbsent => Manager.Text();

    public static string SummaryActed(int count)
    {
        return Manager.Format(nameof(SummaryActed), count);
    }
}
