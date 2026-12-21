using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works;

public sealed class WorksLedgerCacheProbeTests(ITestOutputHelper output)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task ReportReadingBothLedgerViewsAndReleasingOldWorks()
    {
        ProbeReport report = new("账本共享读取与释放");
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        for (int volume = 0; volume < 6; volume++)
        {
            WorkIndexEntry row = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, null, null, Token))!;
            List<WorkLedgerEntry> entries = [];

            for (int chapter = 1; chapter <= 50; chapter++)
            {
                WorkLedgerEntry entry = new() { Chapter = "Chapter-" + (volume * 50 + chapter).ToString("D4") };
                entry.Fields[WorkLedger.CharacterField] = WorkPlaceholders.Word("Character-0001");
                entry.Fields[WorkLedger.KeyEventField] = WorkPlaceholders.Word(new string('文', 500));
                entries.Add(entry);
            }

            fixture.Ledger.Commit(work.Id, row.Id, new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>
            {
                [WorkLedger.CharacterStatesKey] = entries
            });
        }

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;
            fixture.Storage.Forget();
            fixture.Store.Reads.Clear();

            string signature = report.Measure("C6 300章读取历史与汇总", () =>
            {
                var trail = fixture.Ledger.Trail(work.Id)[WorkLedger.CharacterStatesKey];
                var states = fixture.Ledger.Read(work.Id)[WorkLedger.CharacterStatesKey];

                return string.Join(";", trail.Select(row => row.Chapter + ":" + WorkLedgerStore.Text(row, WorkLedger.KeyEventField)))
                    + "|" + string.Join(";", states.History.Select(row => row.Chapter));
            });

            report.Count("C6 读取次数", fixture.Store.Reads.Count);
            report.Output("C6 完整历史与汇总", signature);
        }

        var all = fixture.Ledger.Trail(work.Id)[WorkLedger.CharacterStatesKey];
        var folded = fixture.Ledger.Read(work.Id)[WorkLedger.CharacterStatesKey].History;
        report.Count("C6 两视图中独立行实例数", all.Concat(folded).Distinct(ReferenceEqualityComparer.Instance).Count());
        report.Count("C6 历史行数", all.Count);
        report.Write(output);

        if (int.TryParse(Environment.GetEnvironmentVariable("TY_HEAP_WAIT_SECONDS"), out int seconds) && seconds > 0)
        {
            output.WriteLine($"堆采集窗口：进程 {Environment.ProcessId}，等待 {seconds} 秒");
            await Task.Delay(TimeSpan.FromSeconds(seconds), Token);
            GC.KeepAlive(fixture);
            GC.KeepAlive(all);
            GC.KeepAlive(folded);
        }
    }
}
