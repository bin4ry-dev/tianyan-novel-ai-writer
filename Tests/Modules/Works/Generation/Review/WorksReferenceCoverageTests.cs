using System.Collections.Generic;
using System.Linq;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksReferenceCoverageTests
{
    private static WorkSchemas Schemas => new(new RecordingLogger<WorkSchemas>());

    [Fact]
    public void EveryDomainThatCanHoldAReferenceIsCoveredAndTheRestAreNot()
    {
        List<string> carrying = [];
        List<string> bare = [];

        foreach (WorkDomainRow domain in WorkDomains.Indexed)
        {
            (WorkSchemas.Referencing(domain.Key) ? carrying : bare).Add(domain.Key);
        }

        Assert.Equal(
            [
                WorkDomains.MaterialKey,
                WorkDomains.CharacterKey,
                WorkDomains.FactionKey,
                WorkDomains.PlaceKey,
                WorkDomains.PlotKey,
                WorkDomains.OutlineKey,
                WorkDomains.ChapterKey,
                WorkDomains.BlueprintKey
            ],
            carrying);

        Assert.Equal([WorkDomains.AnalysisKey, WorkDomains.WorldKey, WorkDomains.VolumeKey], bare);

        foreach (string key in carrying)
        {
            Assert.Contains(Schemas.Lines.References!, Schemas.Instructions(key), global::System.StringComparison.Ordinal);
        }

        foreach (string key in bare)
        {
            Assert.DoesNotContain(
                Schemas.Lines.References!,
                Schemas.Instructions(key),
                global::System.StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AllTwentyThreeReferenceCellsNameTheDomainTheyPointAtAndSayIdentifiersOnly()
    {
        List<string> cells = [];

        foreach (WorkDomainRow domain in WorkDomains.Indexed)
        {
            Walk(domain.Key, null, WorkFields.For(domain.Key), cells);
        }

        Assert.Equal(23, cells.Count);
    }

    private static void Walk(
        string domainKey,
        string? tableKey,
        IReadOnlyList<WorkFieldRow> rows,
        List<string> cells)
    {
        foreach (WorkFieldRow row in rows)
        {
            if (row.Kind == WorkFieldKind.Reference)
            {
                Assert.NotNull(row.ReferenceDomainKey);
                Assert.NotNull(WorkDomains.Find(row.ReferenceDomainKey));

                cells.Add(tableKey is null
                    ? string.Concat(domainKey, ".", row.Key)
                    : string.Concat(domainKey, ".", tableKey, ".", row.Key));
            }

            Walk(domainKey, row.Key, row.Children, cells);
        }
    }

    [Fact]
    public void EveryReferenceCellPointingAtAFreelyAuthoredDomainHasSomewhereElseToPutProse()
    {
        Dictionary<string, string> escapes = new(StringComparer.Ordinal)
        {
            ["Faction.Leader"] = "MemberTraits",
            ["Faction.CoreMembers"] = "MemberTraits",
            ["Faction.Allies"] = "RelationNotes",
            ["Faction.Enemies"] = "RelationNotes",
            ["Faction.Competitors"] = "RelationNotes",
            ["Place.Faction"] = "FactionNote",
            ["Character.Relations.Target"] = "Note",
            ["Chapter.CharacterChanges.Character"] = "Change"
        };

        foreach ((string cell, string escape) in escapes)
        {
            string[] parts = cell.Split('.');
            string domainKey = parts[0];

            WorkFieldRow? landing = parts.Length == 2
                ? WorkFields.Find(domainKey, escape)
                : WorkFields.Find(domainKey, parts[1])?.Children
                    .FirstOrDefault(child => child.Key == escape);

            Assert.NotNull(landing);
            Assert.Equal(WorkFieldKind.Text, landing!.Kind);
            Assert.Equal(WorkFieldFill.Generated, landing.Fill);
        }
    }
}
