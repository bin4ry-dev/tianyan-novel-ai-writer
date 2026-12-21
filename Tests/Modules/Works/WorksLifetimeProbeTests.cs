using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works;

public sealed class WorksLifetimeProbeTests(ITestOutputHelper output)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task ReportRepeatedWorkSwitchesIncludingTheCostOfReloadingEvictedData()
    {
        ProbeReport report = new("切作品后的缓存释放与重新读取");
        using WorksFixture fixture = new();
        List<WorkItem> works = [];

        for (int index = 0; index < 8; index++)
        {
            WorkItem work = await fixture.CreateAsync(Token);
            works.Add(work);
            WorkIndexEntry? volume = await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, null, null, Token);
            Assert.NotNull(volume);

            List<WorkLedgerEntry> entries = [];

            for (int chapter = 1; chapter <= 60; chapter++)
            {
                WorkLedgerEntry entry = new() { Chapter = "Chapter-" + chapter.ToString("D4") };
                entry.Fields[WorkLedger.CharacterField] = WorkPlaceholders.Word("Character-0001");
                entry.Fields[WorkLedger.KeyEventField] = WorkPlaceholders.Word(new string('文', 500));
                entries.Add(entry);
            }

            fixture.Ledger.Commit(work.Id, volume.Id, new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>
            {
                [WorkLedger.CharacterStatesKey] = entries
            });
        }

        foreach (WorkItem work in works)
        {
            fixture.Ledger.Read(work.Id);
        }

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;
            fixture.Store.Reads.Clear();

            string signature = report.Measure("C16 连续切换八部作品并读取账本", () =>
            {
                List<string> results = [];

                foreach (WorkItem work in works)
                {
                    fixture.Scope.Activate(work.Id, work.Title);
                    WorkLedgerState state = fixture.Ledger.State(work.Id, WorkLedger.CharacterStatesKey);
                    results.Add(work.Id + ":" + string.Join(";", state.History.Select(entry =>
                        entry.Chapter + ":" + WorkLedgerStore.Text(entry, WorkLedger.KeyEventField))));
                }

                return string.Join("\n", results);
            });

            report.Count("C16 切回的重新读取次数", fixture.Store.Reads.Count);
            report.Output("C16 各作品完整账本", signature);
        }

        report.Write(output);

        if (int.TryParse(Environment.GetEnvironmentVariable("TY_HEAP_WAIT_SECONDS"), out int seconds) && seconds > 0)
        {
            output.WriteLine($"堆采集窗口：进程 {Environment.ProcessId}，等待 {seconds} 秒");
            await Task.Delay(TimeSpan.FromSeconds(seconds), Token);
            GC.KeepAlive(fixture);
        }
    }
}
