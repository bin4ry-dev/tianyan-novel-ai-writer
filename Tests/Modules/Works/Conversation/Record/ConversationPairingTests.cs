using System.Collections.Generic;
using System.Linq;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public class ConversationPairingTests
{
    [Fact]
    public void ARecordThatLinesUpKeepsEveryIdentityItAlreadyHad()
    {
        List<ConversationNote> notes =
        [
            Said("u1", "第一问"),
            Answered("a1", "第一答")
        ];

        ConversationPairs pairs = ConversationPairing.Pair(
            notes,
            [Spoke("u1", "第一问"), Replied("a1", "第一答")]);

        Assert.True(pairs.Anchored);
        Assert.False(pairs.Behind);
        Assert.Equal(0, pairs.Realigned);
        Assert.Empty(pairs.Identities);
        Assert.Empty(pairs.Holes);
    }

    [Fact]
    public void ANoteWearingSomeoneElsesIdentityIsHandedTheRightOne()
    {
        List<ConversationNote> notes =
        [
            Said("u1", "第一问"),
            Answered("a1", "第一答"),
            Said("a1", "第二问"),
            Answered("u1", "第二答")
        ];

        ConversationPairs pairs = ConversationPairing.Pair(
            notes,
            [
                Spoke("u1", "第一问"),
                Replied("a1", "第一答"),
                Spoke("u2", "第二问"),
                Replied("a2", "第二答")
            ]);

        pairs.Apply(notes);

        Assert.Equal(2, pairs.Realigned);
        Assert.Equal(["u1", "a1", "u2", "a2"], notes.Select(note => note.Id));
        Assert.Empty(pairs.Holes);
        Assert.False(pairs.Behind);
    }

    [Fact]
    public void ANoteWithNoIdentityAtAllIsMatchedByWhatItSays()
    {
        List<ConversationNote> notes =
        [
            Said(string.Empty, "第一问"),
            Answered(string.Empty, "第一答")
        ];

        ConversationPairs pairs = ConversationPairing.Pair(
            notes,
            [Spoke("u1", "第一问"), Replied("a1", "第一答")]);

        pairs.Apply(notes);

        Assert.Equal(0, pairs.Realigned);
        Assert.Equal(["u1", "a1"], notes.Select(note => note.Id));
    }

    [Fact]
    public void ATurnMissingFromTheMiddleOfTheHistoryIsReportedWithThePlaceItBelongs()
    {
        List<ConversationNote> notes =
        [
            Said("u1", "第一问"),
            Answered("a1", "第一答"),
            Said("u2", "中间那一问"),
            Said("u3", "第三问"),
            Answered("a3", "第三答")
        ];

        ConversationPairs pairs = ConversationPairing.Pair(
            notes,
            [
                Spoke("u1", "第一问"),
                Replied("a1", "第一答"),
                Spoke("u3", "第三问"),
                Replied("a3", "第三答")
            ]);

        pairs.Apply(notes);

        GenerationGap gap = Assert.Single(pairs.Gaps());

        Assert.Equal("u3", gap.BeforeId);
        Assert.Equal("中间那一问", Assert.Single(gap.Messages).Body);
        Assert.True(pairs.Anchored);
        Assert.False(pairs.Behind);
    }

    [Fact]
    public void ATurnMissingFromTheEndOfTheHistoryIsReportedAsATailToAppend()
    {
        List<ConversationNote> notes =
        [
            Said("u1", "第一问"),
            Answered("a1", "第一答"),
            Said("u2", "最后那一问"),
            Answered("a2", "最后那一答")
        ];

        ConversationPairs pairs = ConversationPairing.Pair(
            notes,
            [Spoke("u1", "第一问"), Replied("a1", "第一答")]);

        pairs.Apply(notes);

        GenerationGap gap = Assert.Single(pairs.Gaps());

        Assert.Equal(string.Empty, gap.BeforeId);
        Assert.Equal(["最后那一问", "最后那一答"], gap.Messages.Select(message => message.Body));
    }

    [Fact]
    public void ARecordThatSharesNothingWithTheHistoryIsNotTreatedAsAGapToFill()
    {
        List<ConversationNote> notes =
        [
            Said("x1", "只在记录里的问"),
            Answered("x2", "只在记录里的答")
        ];

        ConversationPairs pairs = ConversationPairing.Pair(
            notes,
            [Spoke("m1", "会话记得的问"), Replied("m2", "会话记得的答")]);

        Assert.False(pairs.Anchored);
        Assert.Empty(pairs.Gaps());
    }

    [Fact]
    public void AHistoryThatRanOnPastTheRecordIsCalledOutAsAhead()
    {
        List<ConversationNote> notes =
        [
            Said("u1", "第一问"),
            Answered("a1", "第一答")
        ];

        ConversationPairs pairs = ConversationPairing.Pair(
            notes,
            [
                Spoke("u1", "第一问"),
                Replied("a1", "第一答"),
                Spoke("u2", "第二问"),
                Replied("a2", "第二答")
            ]);

        Assert.True(pairs.Anchored);
        Assert.True(pairs.Behind);
    }

    [Fact]
    public void AnAnswerTheRecordNeverSawIsAlsoCalledOutAsAhead()
    {
        List<ConversationNote> notes = [Said("u1", "第一问")];

        ConversationPairs pairs = ConversationPairing.Pair(
            notes,
            [Spoke("u1", "第一问"), Replied("a1", "记录没赶上的答")]);

        Assert.True(pairs.Behind);
    }

    [Fact]
    public void ATurnThatEndedOnToolsWithNoReplyIsNotMistakenForAnAheadHistory()
    {
        List<ConversationNote> notes = [Said("u1", "拆这本书")];

        ConversationPairs pairs = ConversationPairing.Pair(
            notes,
            [Spoke("u1", "拆这本书"), Replied("a1", string.Empty)]);

        Assert.True(pairs.Anchored);
        Assert.False(pairs.Behind);
        Assert.Empty(pairs.Gaps());
    }

    [Fact]
    public void AQuestionCarryingAnAttachmentStillLinesUpWithWhatWentToTheModel()
    {
        ConversationNote note = Said("u1", "看看这个\n已带附件：设定.txt");

        note.Attachments.Add(new ConversationNoteAttachment { Name = "设定.txt", Text = "门派三家" });

        List<ConversationNote> notes = [note];

        ConversationPairs pairs = ConversationPairing.Pair(
            notes,
            [Spoke("u1", "看看这个\n\n[Attachment: 设定.txt]\n门派三家")]);

        Assert.True(pairs.Anchored);
        Assert.Empty(pairs.Gaps());
        Assert.Equal(0, pairs.Realigned);
    }

    [Fact]
    public void TwoQuestionsThatReadAlmostTheSameDoNotStealEachOthersIdentity()
    {
        List<ConversationNote> notes =
        [
            Said(string.Empty, "生成第一章"),
            Said(string.Empty, "现在生成第一章")
        ];

        ConversationPairs pairs = ConversationPairing.Pair(
            notes,
            [Spoke("u1", "生成第一章"), Spoke("u2", "现在生成第一章")]);

        pairs.Apply(notes);

        Assert.Equal(["u1", "u2"], notes.Select(note => note.Id));
        Assert.Empty(pairs.Gaps());
    }

    [Fact]
    public void PairingTheSameRecordASecondTimeChangesNothingFurther()
    {
        List<ConversationNote> notes =
        [
            Said("a1", "第一问"),
            Answered("u1", "第一答")
        ];

        IReadOnlyList<GenerationMessage> history = [Spoke("u1", "第一问"), Replied("a1", "第一答")];

        ConversationPairing.Pair(notes, history).Apply(notes);

        ConversationPairs again = ConversationPairing.Pair(notes, history);

        Assert.Equal(0, again.Realigned);
        Assert.Empty(again.Identities);
        Assert.Empty(again.Holes);
    }

    [Fact]
    public void AGapKeepsItsFreshIdentityWhenPairedTwiceSoItIsNeverFilledTwice()
    {
        List<ConversationNote> notes =
        [
            Said("u1", "第一问"),
            Answered("a1", "第一答"),
            Said(string.Empty, "缺的那一问")
        ];

        IReadOnlyList<GenerationMessage> history = [Spoke("u1", "第一问"), Replied("a1", "第一答")];

        ConversationPairs first = ConversationPairing.Pair(notes, history);

        first.Apply(notes);

        string assigned = notes[2].Id;

        Assert.NotEmpty(assigned);

        ConversationPairs second = ConversationPairing.Pair(notes, history);

        second.Apply(notes);

        Assert.Equal(assigned, notes[2].Id);
        Assert.Equal(0, second.Realigned);
    }

    [Fact]
    public void TheFieldRecordThatLostOneTurnIsRealignedAndTheLostTurnIsPlacedBackWhereItBelongs()
    {
        List<ConversationNote> notes =
        [
            Said("d196de0b", "http://www.xheiyan.org/kongbufusu/   拆这本"),
            Said("651e787a", "素材1个，世界观2个，角色4个"),
            Answered(string.Empty, "计划已全部跑完"),
            Said("f7fa7acc", "生成第一章"),
            Answered("chatcmpl-bcd6", "第一章没能生成"),
            Said("a75ccd01", "已经打包过了，现在生成第一章"),
            Said("7c7f8572", "现在生成第一章")
        ];

        IReadOnlyList<GenerationMessage> history =
        [
            Spoke("d196de0b", "http://www.xheiyan.org/kongbufusu/   拆这本"),
            Spoke("651e787a", "素材1个，世界观2个，角色4个"),
            Replied("chatcmpl-bcd6", "计划已全部跑完"),
            Spoke("a75ccd01", "生成第一章"),
            Replied("chatcmpl-bd01", "第一章没能生成"),
            Spoke("6f9e6c76", "现在生成第一章")
        ];

        ConversationPairs pairs = ConversationPairing.Pair(notes, history);

        pairs.Apply(notes);

        Assert.Equal("d196de0b", notes[0].Id);
        Assert.Equal("651e787a", notes[1].Id);
        Assert.Equal("chatcmpl-bcd6", notes[2].Id);
        Assert.Equal("a75ccd01", notes[3].Id);
        Assert.Equal("chatcmpl-bd01", notes[4].Id);
        Assert.Equal("6f9e6c76", notes[6].Id);

        Assert.NotEmpty(notes[5].Id);
        Assert.DoesNotContain(notes[5].Id, history.Select(message => message.Id));

        GenerationGap gap = Assert.Single(pairs.Gaps());

        Assert.Equal("6f9e6c76", gap.BeforeId);
        Assert.Equal("已经打包过了，现在生成第一章", Assert.Single(gap.Messages).Body);

        Assert.True(pairs.Anchored);
        Assert.False(pairs.Behind);
    }

    [Fact]
    public void AnInterruptedTurnIsMendedWithWhatTheAuthorSaidNotWithAToolResultThatNeverCameBack()
    {
        ConversationNote interrupted = new() { Kind = ConversationNoteKinds.Activity };

        interrupted.Steps.Add(new ConversationNoteStep
        {
            Kind = ConversationStepKinds.Tool,
            Name = "Manuscript",
            Arguments = "{\"scopeId\":\"Chapter-0001\"}",
            Body = "query, scopeId, final"
        });

        List<ConversationNote> notes =
        [
            Said("u1", "第一问"),
            Answered("a1", "第一答"),
            Said("u2", "已经打包过了，现在生成第一章"),
            interrupted,
            Said("u3", "现在生成第一章")
        ];

        ConversationPairs pairs = ConversationPairing.Pair(
            notes,
            [Spoke("u1", "第一问"), Replied("a1", "第一答"), Spoke("u3", "现在生成第一章")]);

        pairs.Apply(notes);

        GenerationGap gap = Assert.Single(pairs.Gaps());

        GenerationMessage spoken = Assert.Single(gap.Messages);

        Assert.Equal(GenerationRoles.User, spoken.Role);
        Assert.Equal("已经打包过了，现在生成第一章", spoken.Body);
    }

    [Fact]
    public void ALostAnswerIsMendedWithItsWordsButWithoutTheToolsItRan()
    {
        ConversationNote ran = new() { Kind = ConversationNoteKinds.Activity };

        ran.Steps.Add(new ConversationNoteStep
        {
            Kind = ConversationStepKinds.Tool,
            Name = GenerationTools.List,
            Body = "Character-0001 沈砚"
        });

        List<ConversationNote> notes =
        [
            Said("u1", "第一问"),
            Said("u2", "列一下角色"),
            ran,
            Answered("a2", "列好了"),
            Said("u3", "第三问")
        ];

        ConversationPairs pairs = ConversationPairing.Pair(
            notes,
            [Spoke("u1", "第一问"), Spoke("u3", "第三问")]);

        pairs.Apply(notes);

        GenerationGap gap = Assert.Single(pairs.Gaps());

        Assert.Equal(["列一下角色", "列好了"], gap.Messages.Select(message => message.Body));
        Assert.All(gap.Messages, message => Assert.Empty(message.Steps));
    }

    [Fact]
    public void AMendedAnswerCarriesTheThinkingThatLedToIt()
    {
        ConversationNote thought = new() { Kind = ConversationNoteKinds.Activity, Thought = true };

        thought.Steps.Add(new ConversationNoteStep
        {
            Kind = ConversationStepKinds.Note,
            Body = "作者问的是角色数，先列再答",
            Seconds = 6
        });

        List<ConversationNote> notes =
        [
            Said("u1", "第一问"),
            Answered("a1", "第一答"),
            Said("u2", "现在有几个角色"),
            thought,
            Answered("a2", "现在有四个"),
            Said("u3", "第三问")
        ];

        ConversationPairs pairs = ConversationPairing.Pair(
            notes,
            [Spoke("u1", "第一问"), Replied("a1", "第一答"), Spoke("u3", "第三问")]);

        pairs.Apply(notes);

        GenerationGap gap = Assert.Single(pairs.Gaps());

        Assert.Equal(["现在有几个角色", "现在有四个"], gap.Messages.Select(message => message.Body));

        GenerationMessage kept = Assert.Single(
            gap.Messages,
            message => message.Role == GenerationRoles.Assistant);

        Assert.Equal("作者问的是角色数，先列再答", kept.Reasoning);
        Assert.Equal(6, kept.ThoughtSeconds);
    }

    [Fact]
    public void ThinkingThatNeverReachedAnAnswerIsLeftInTheRecordAndNotHandedToTheModel()
    {
        ConversationNote thought = new() { Kind = ConversationNoteKinds.Activity, Thought = true };

        thought.Steps.Add(new ConversationNoteStep
        {
            Kind = ConversationStepKinds.Note,
            Body = "作者说已经打包过了，重试一次正文",
            Seconds = 6
        });

        List<ConversationNote> notes =
        [
            Said("u1", "第一问"),
            Answered("a1", "第一答"),
            Said("u2", "已经打包过了，现在生成第一章"),
            thought,
            Said("u3", "现在生成第一章")
        ];

        ConversationPairs pairs = ConversationPairing.Pair(
            notes,
            [Spoke("u1", "第一问"), Replied("a1", "第一答"), Spoke("u3", "现在生成第一章")]);

        pairs.Apply(notes);

        GenerationGap gap = Assert.Single(pairs.Gaps());

        Assert.Equal("已经打包过了，现在生成第一章", Assert.Single(gap.Messages).Body);
    }

    [Fact]
    public void ASubDomainsThinkingIsNotPassedOffAsTheMainModelsOwn()
    {
        ConversationNote ran = new() { Kind = ConversationNoteKinds.Activity, Thought = true };

        ran.Steps.Add(new ConversationNoteStep { Kind = ConversationStepKinds.Note, Body = "主对话的思考" });
        ran.Steps.Add(new ConversationNoteStep { Kind = ConversationStepKinds.Tool, Name = "Manuscript" });
        ran.Steps.Add(new ConversationNoteStep
        {
            Kind = ConversationStepKinds.Note,
            Name = "Manuscript",
            Body = "正文域自己的思考"
        });

        IReadOnlyList<GenerationMessage> replayed = ConversationOutbound.Replayable(
            [Said("u1", "写第一章"), ran, Answered("a1", "写好了")]);

        GenerationMessage answered = Assert.Single(
            replayed,
            message => message.Role == GenerationRoles.Assistant);

        Assert.Equal("主对话的思考", answered.Reasoning);
    }

    [Fact]
    public void TwoAnswersWhoseIdentitiesWereCrossedByTheOldPairingAreHandedBackByWhatTheySay()
    {
        List<ConversationNote> notes =
        [
            Said("u1", "第一问"),
            Answered("a-second", "先说的那句"),
            Answered("a-first", "后说的那句")
        ];

        ConversationPairs pairs = ConversationPairing.Pair(
            notes,
            [
                Spoke("u1", "第一问"),
                Replied("a-first", "先说的那句"),
                Replied("a-second", "后说的那句")
            ]);

        pairs.Apply(notes);

        Assert.Equal(["u1", "a-first", "a-second"], notes.Select(note => note.Id));
        Assert.Equal(2, pairs.Realigned);
    }

    [Fact]
    public void AnAnswerWhoseWordsChangedOnTheWayInStillKeepsTheIdentityItAlreadyHad()
    {
        List<ConversationNote> notes =
        [
            Said("u1", "第一问"),
            Answered("a1", "流式时的样子"),
            Answered("a2", "第二句")
        ];

        ConversationPairs pairs = ConversationPairing.Pair(
            notes,
            [
                Spoke("u1", "第一问"),
                Replied("a1", "落盘后的样子"),
                Replied("a2", "第二句")
            ]);

        Assert.Equal(0, pairs.Realigned);
        Assert.Empty(pairs.Identities);
    }

    [Fact]
    public void AGapWhoseAnchorHasNoIdentityIsLeftAloneRatherThanTackedOntoTheEnd()
    {
        List<ConversationNote> notes =
        [
            Said("u1", "第一问"),
            Said("u2", "中间那一问"),
            Said("u3", "第三问")
        ];

        ConversationPairs pairs = ConversationPairing.Pair(
            notes,
            [Spoke("u1", "第一问"), Spoke(string.Empty, "第三问")]);

        Assert.True(pairs.Anchored);
        Assert.Empty(pairs.Gaps());
    }

    private static ConversationNote Said(string id, string body)
    {
        return new ConversationNote { Kind = ConversationNoteKinds.User, Id = id, Body = body };
    }

    private static ConversationNote Answered(string id, string body)
    {
        return new ConversationNote { Kind = ConversationNoteKinds.Assistant, Id = id, Body = body };
    }

    private static GenerationMessage Spoke(string id, string body)
    {
        return new GenerationMessage(GenerationRoles.User, body) { Id = id };
    }

    private static GenerationMessage Replied(string id, string body)
    {
        return new GenerationMessage(GenerationRoles.Assistant, body) { Id = id };
    }
}
