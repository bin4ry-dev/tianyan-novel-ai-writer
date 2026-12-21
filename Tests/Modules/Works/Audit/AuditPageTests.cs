using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Modules.Works.Audit;

public class AuditPageTests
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

            WorkIndexEntry first = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.ChapterKey,
                volume.Id,
                null,
                Token))!;

            WorkIndexEntry second = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.ChapterKey,
                volume.Id,
                null,
                Token))!;

            fixture.Manuscript.TryWrite(work.Id, first.Id, "山门前的雪停了，他抬头看向石阶尽头。");
            fixture.Manuscript.TryWrite(work.Id, second.Id, "客栈的灯芯爆了一下，桌上的茶已经凉透。");

            WorkEntityRow secret = fixture.Entities.Append(
                work.Id,
                WorkLedger.SecretKind,
                "旧年的约定",
                first.Id,
                WorkEntityOrigin.Declared);

            Commit(fixture, work.Id, volume.Id, first.Id, secret.Id, "Revealed");
            Commit(fixture, work.Id, volume.Id, second.Id, secret.Id, "Hidden");

            AuditViewModel viewModel = fixture.ViewModelAudit();

            await viewModel.SweepCommand.ExecuteAsync(null);

            await PageSpacing.CheckAsync(new AuditPage(viewModel), viewModel.LoadCommand);
        });
    }

    private static void Commit(
        WorksFixture fixture,
        string workId,
        string volumeId,
        string chapterId,
        string secretId,
        string status)
    {
        WorkLedgerEntry entry = new() { Chapter = chapterId };

        entry.Fields["Secret"] = WorkPlaceholders.Word(secretId);
        entry.Fields["Status"] = WorkPlaceholders.Word(status);

        fixture.Ledger.Commit(
            workId,
            volumeId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.SecretsKey] = [entry]
            });
    }
}
