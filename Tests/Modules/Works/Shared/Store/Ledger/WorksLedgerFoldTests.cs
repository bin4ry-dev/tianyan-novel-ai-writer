using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksLedgerFoldTests
{
    private const string Hero = "Character-0001";

    [Fact]
    public void EachCellKeepsItsLatestDeclaredValueSoABarePatchNeverWipesTheState()
    {
        WorkLedgerRow partition = WorkLedger.Find(WorkLedger.CharacterStatesKey)!;

        WorkLedgerFolded folded = Assert.Single(WorkLedgerFold.Of(
            partition,
            [
                Row(1, ("Character", Hero), ("Level", "筑基"), ("Mood", "平静")),
                Row(2, ("Character", Hero), ("Mood", "愤怒")),
                Row(3, ("Character", Hero), (WorkLedger.ImportanceField, "Normal"))
            ]));

        Assert.Equal(Hero, folded.Entity);
        Assert.Equal("筑基", WorkLedgerStore.Text(folded.Entry, "Level"));
        Assert.Equal("愤怒", WorkLedgerStore.Text(folded.Entry, "Mood"));
        Assert.Equal(Chapter(2), folded.Entry.Chapter);
        Assert.Equal(3, folded.Rows.Count);
    }

    [Fact]
    public void AMomentaryCellComesOnlyFromTheLastDeclaredRowSoAnOldEventNeverRidesOnNewState()
    {
        WorkLedgerRow partition = WorkLedger.Find(WorkLedger.CharacterStatesKey)!;

        WorkLedgerFolded folded = Assert.Single(WorkLedgerFold.Of(
            partition,
            [
                Row(1, ("Character", Hero), ("Mood", "悲恸"), (WorkLedger.KeyEventField, "师父战死")),
                Row(9, ("Character", Hero), ("Mood", "平静"))
            ]));

        Assert.Equal("平静", WorkLedgerStore.Text(folded.Entry, "Mood"));
        Assert.False(folded.Entry.Fields.ContainsKey(WorkLedger.KeyEventField));
        Assert.Equal(Chapter(9), folded.Entry.Chapter);
    }

    [Fact]
    public void AbilitiesFoldIntoWhatIsStillHeldAndWhatHasBeenLost()
    {
        WorkLedgerRow partition = WorkLedger.Find(WorkLedger.CharacterStatesKey)!;

        WorkLedgerFolded folded = Assert.Single(WorkLedgerFold.Of(
            partition,
            [
                Row(1, ("Character", Hero), (WorkLedger.GainedAbilitiesField, new[] { "御剑", "火诀" })),
                Row(2, ("Character", Hero), (WorkLedger.LostAbilitiesField, new[] { "火诀" })),
                Row(3, ("Character", Hero), (WorkLedger.GainedAbilitiesField, new[] { "雷法" })),
                Row(4, ("Character", Hero), (WorkLedger.LostAbilitiesField, new[] { "御剑" })),
                Row(5, ("Character", Hero), (WorkLedger.GainedAbilitiesField, new[] { "御剑" }))
            ]));

        Assert.Equal(["雷法", "御剑"], Words(folded.Entry, WorkLedger.GainedAbilitiesField));
        Assert.Equal(["火诀"], Words(folded.Entry, WorkLedger.LostAbilitiesField));
    }

    [Fact]
    public void RelationsKeepTheLatestRowPerTargetWithTheFreshestFirst()
    {
        WorkLedgerRow partition = WorkLedger.Find(WorkLedger.CharacterStatesKey)!;

        WorkLedgerFolded folded = Assert.Single(WorkLedgerFold.Of(
            partition,
            [
                Row(1, ("Character", Hero), (WorkLedger.RelationsField, Json(
                    "[{\"Target\":\"Character-0002\",\"Relation\":\"师徒\"},{\"Target\":\"Character-0003\",\"Relation\":\"同门\"}]"))),
                Row(2, ("Character", Hero), (WorkLedger.RelationsField, Json(
                    "[{\"Target\":\"Character-0002\",\"Relation\":\"反目\"}]")))
            ]));

        JsonElement relations = folded.Entry.Fields[WorkLedger.RelationsField];

        Assert.Equal(
            ["Character-0002:反目", "Character-0003:同门"],
            relations.EnumerateArray().Select(item =>
                item.GetProperty(WorkLedger.TargetField).GetString() + ":" + item.GetProperty("Relation").GetString()));
    }

    [Fact]
    public void KnowersAccumulateAcrossEveryRowOfTheSecret()
    {
        WorkLedgerRow partition = WorkLedger.Find(WorkLedger.SecretsKey)!;

        WorkLedgerFolded folded = Assert.Single(WorkLedgerFold.Of(
            partition,
            [
                Row(1, ("Secret", "Secret-0001"), (WorkLedger.KnowersField, new[] { Hero }), ("Status", "Hidden")),
                Row(4, ("Secret", "Secret-0001"), (WorkLedger.KnowersField, new[] { "Character-0002", Hero }))
            ]));

        Assert.Equal([Hero, "Character-0002"], Words(folded.Entry, WorkLedger.KnowersField));
        Assert.Equal("Hidden", WorkLedgerStore.Text(folded.Entry, "Status"));
    }

    [Fact]
    public void AnOverdueFlagRowNeverHidesWhatTheForeshadowActuallyIsOrWhenItIsDue()
    {
        WorkLedgerRow partition = WorkLedger.Find(WorkLedger.ForeshadowingsKey)!;

        WorkLedgerFolded folded = Assert.Single(WorkLedgerFold.Of(
            partition,
            [
                Row(
                    3,
                    ("Foreshadow", "Plot-0001"),
                    (WorkLedger.ActionField, WorkLedger.Setup),
                    (WorkLedger.DueField, 12),
                    (WorkLedger.KeyEventField, "剑匣上的裂纹")),
                Row(
                    13,
                    ("Foreshadow", "Plot-0001"),
                    (WorkLedger.OverdueField, WorkLedger.Late),
                    (WorkLedger.ImportanceField, "Important"))
            ]));

        Assert.Equal(WorkLedger.Setup, WorkLedgerStore.Text(folded.Entry, WorkLedger.ActionField));
        Assert.Equal(12, folded.Entry.Fields[WorkLedger.DueField].GetInt32());
        Assert.Equal(WorkLedger.Late, WorkLedgerStore.Text(folded.Entry, WorkLedger.OverdueField));
        Assert.Equal("剑匣上的裂纹", WorkLedgerStore.Text(folded.Entry, WorkLedger.KeyEventField));
        Assert.Equal(Chapter(3), folded.Entry.Chapter);
        Assert.False(WorkLedgerFold.Closed(partition, folded.Entry));
    }

    [Fact]
    public void AZeroDueChapterNeverOverwritesARealOne()
    {
        WorkLedgerRow partition = WorkLedger.Find(WorkLedger.PledgesKey)!;

        WorkLedgerFolded folded = Assert.Single(WorkLedgerFold.Of(
            partition,
            [
                Row(1, ("Pledge", "Pledge-0001"), ("Status", "Active"), (WorkLedger.DueField, 30)),
                Row(5, ("Pledge", "Pledge-0001"), ("Condition", "护送到城"), (WorkLedger.DueField, 0))
            ]));

        Assert.Equal(30, folded.Entry.Fields[WorkLedger.DueField].GetInt32());
        Assert.Equal("护送到城", WorkLedgerStore.Text(folded.Entry, "Condition"));
    }

    [Fact]
    public void OnlyTheClosingRungOfALadderClosesTheThread()
    {
        WorkLedgerRow conflicts = WorkLedger.Find(WorkLedger.ConflictsKey)!;
        WorkLedgerRow pledges = WorkLedger.Find(WorkLedger.PledgesKey)!;
        WorkLedgerRow places = WorkLedger.Find(WorkLedger.CharacterPlacesKey)!;

        Assert.True(WorkLedgerFold.Closed(conflicts, Row(1, ("Conflict", "Plot-0001"), ("Status", "Resolved"))));
        Assert.False(WorkLedgerFold.Closed(conflicts, Row(1, ("Conflict", "Plot-0001"), ("Status", "Climax"))));
        Assert.True(WorkLedgerFold.Closed(pledges, Row(1, ("Pledge", "Pledge-0001"), ("Status", "Fulfilled"))));
        Assert.False(WorkLedgerFold.Closed(pledges, Row(1, ("Pledge", "Pledge-0001"), ("Status", "Broken"))));
        Assert.False(WorkLedgerFold.Closed(places, Row(1, ("Character", Hero), ("To", "Place-0001"))));
    }

    [Fact]
    public void APartitionWithoutAnEntityHasNothingToFold()
    {
        Assert.Empty(WorkLedgerFold.Of(
            WorkLedger.Find(WorkLedger.TimelineKey)!,
            [Row(1, ("Period", "开元元年"))]));
    }

    [Fact]
    public void TheLineRendersListsAbilitiesAndRelationsInsteadOfDroppingThem()
    {
        WorkLedgerRow partition = WorkLedger.Find(WorkLedger.CharacterStatesKey)!;
        Dictionary<string, string> names = new(StringComparer.Ordinal) { [Hero] = "林昭" };

        string line = WorkLedgerLines.Line(
            Row(
                1,
                ("Character", Hero),
                (WorkLedger.NameField, "林昭"),
                (WorkLedger.GainedAbilitiesField, new[] { "御剑", "雷法" }),
                (WorkLedger.RelationsField, Json("[{\"Target\":\"Character-0002\",\"Relation\":\"师徒\",\"TrustDelta\":5}]"))),
            partition,
            names,
            240);

        Assert.StartsWith("林昭（" + Hero + "）", line, StringComparison.Ordinal);
        Assert.Contains("GainedAbilities=御剑、雷法", line, StringComparison.Ordinal);
        Assert.Contains("Relations={Target=Character-0002 Relation=师徒 TrustDelta=5}", line, StringComparison.Ordinal);
        Assert.DoesNotContain(WorkLedger.NameField + "=", line, StringComparison.Ordinal);
    }

    [Fact]
    public void AClosedThreadRendersOnlyItsOutcome()
    {
        WorkLedgerRow partition = WorkLedger.Find(WorkLedger.PledgesKey)!;

        WorkLedgerFolded folded = Assert.Single(WorkLedgerFold.Of(
            partition,
            [
                Row(1, ("Pledge", "Pledge-0001"), ("Status", "Active"), ("Condition", "护送到城"), ("Consequence", "失信")),
                Row(8, ("Pledge", "Pledge-0001"), ("Status", "Fulfilled"), (WorkLedger.KeyEventField, "平安入城"))
            ]));

        string line = WorkLedgerLines.Line(
            folded.Entry,
            partition,
            new Dictionary<string, string>(StringComparer.Ordinal),
            240,
            WorkLedgerFold.Closed(partition, folded.Entry));

        Assert.Contains("Status=Fulfilled", line, StringComparison.Ordinal);
        Assert.Contains("KeyEvent=平安入城", line, StringComparison.Ordinal);
        Assert.DoesNotContain("Condition=", line, StringComparison.Ordinal);
        Assert.DoesNotContain("Consequence=", line, StringComparison.Ordinal);
    }

    private static string Chapter(int number)
    {
        return WorkIdentity.Compose(WorkDomains.ChapterKey, number);
    }

    private static WorkLedgerEntry Row(int chapter, params (string Key, object Value)[] cells)
    {
        WorkLedgerEntry entry = new() { Chapter = Chapter(chapter) };

        foreach ((string key, object value) in cells)
        {
            entry.Fields[key] = value switch
            {
                int number => WorkPlaceholders.Number(number),
                string[] words => WorkPlaceholders.Words(words),
                JsonElement element => element,
                _ => WorkPlaceholders.Word(value.ToString()!)
            };
        }

        return entry;
    }

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);

        return document.RootElement.Clone();
    }

    private static IReadOnlyList<string> Words(WorkLedgerEntry entry, string key)
    {
        return [.. entry.Fields[key].EnumerateArray().Select(item => item.GetString()!)];
    }
}
