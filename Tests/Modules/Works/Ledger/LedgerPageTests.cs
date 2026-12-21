using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.UI;
using global::TY.Tests.Framework.UI.Dialogs;
using Xunit;

namespace TY.Tests.Modules.Works.Ledger;

public class LedgerPageTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public Task EveryRowKeepsTheSharedEdgesInsideItsCard()
    {
        return UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem work = await fixture.CreateAsync(Token);

            fixture.Scope.Activate(work.Id, work.Title);

            WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.VolumeKey,
                null,
                null,
                Token))!;

            WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.ChapterKey,
                volume.Id,
                null,
                Token))!;

            fixture.Manuscript.TryWrite(work.Id, chapter.Id, "他把刀放回架上，屋里安静下来。");

            WorkEntityRow prop = fixture.Entities.Append(
                work.Id,
                WorkLedger.PropKind,
                "玄铁剑",
                chapter.Id,
                WorkEntityOrigin.Declared);

            WorkLedgerEntry entry = new() { Chapter = chapter.Id };

            entry.Fields["Prop"] = JsonSerializer.SerializeToElement(prop.Id);
            entry.Fields["Status"] = JsonSerializer.SerializeToElement("在鞘中");

            fixture.Ledger.Commit(
                work.Id,
                volume.Id,
                new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
                {
                    [WorkLedger.PropsKey] = [entry]
                });

            LedgerViewModel viewModel = new(
                fixture.Scope,
                fixture.Ledger,
                fixture.Entities,
                fixture.Memory,
                fixture.Issues,
                fixture.Vectors,
                fixture.EntityVectors,
                fixture.Manuscript,
                fixture.Storage,
                fixture.Structure,
                fixture.Runs,
                fixture.Revisions,
                new RecordingInput(),
                new RecordingConfirm());

            await PageSpacing.CheckAsync(new LedgerPage(viewModel), viewModel.LoadCommand);
        });
    }
}
