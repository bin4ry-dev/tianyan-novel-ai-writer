using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Modules.Works;

public sealed class WorksWriteProbeTests(ITestOutputHelper output)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task CompareDownstreamMarkingWithTheOriginalTraversal()
    {
        ProbeReport report = new("引用遍历与索引提交");

        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry place = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.PlaceKey, null, null, Token))!;

        for (int index = 0; index < 60; index++)
        {
            WorkIndexEntry plot = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.PlotKey, null, null, Token))!;

            await fixture.Entries.WriteAsync(work.Id, WorkDomains.PlotKey, plot.Id, new Dictionary<string, JsonElement>
            {
                ["Place"] = WorkPlaceholders.Word(place.Id)
            }, token: Token);
        }

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;

            foreach (WorkIndexEntry row in fixture.Storage.Entries(work.Id, WorkDomains.PlotKey))
            {
                fixture.Revisions.Settle(work.Id, WorkDomains.PlotKey, row.Id);
            }

            fixture.Store.Reads.Clear();
            fixture.Store.Writes.Clear();

            int marked = report.Measure("C1 标记六十个下游", () => fixture.Revisions.MarkDownstream(work.Id, WorkDomains.PlaceKey, place.Id, Token));

            report.Count("C1 读盘次数", fixture.Store.Reads.Count);
            report.Count("C1 写盘次数", fixture.Store.Writes.Count);
            report.Output("C1 标记范围与数量", marked + "|" + string.Join(";", fixture.Revisions.Pending(work.Id).Select(row => row.DomainKey + ":" + row.EntryId)));
        }

        report.Write(output);
    }

    [Fact(Explicit = true)]
    public async Task CompareDraftSwitchingWithTheOriginalSynchronousPath()
    {
        ProbeReport report = new("会话草稿切换");

        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        ConversationRow session = await fixture.Sessions.CreateAsync(work.Id, "草稿", string.Empty, string.Empty, Token);
        ConversationRecord record = new();

        for (int index = 0; index < 80; index++)
        {
            record.Notes.Add(new ConversationNote
            {
                Kind = ConversationNoteKinds.Assistant,
                Body = new string('文', 1600),
                Id = "message-" + index
            });
        }

        fixture.Sessions.SaveTranscript(work.Id, session.Id, record);

        using ConversationDrafts drafts = new(fixture.Sessions, fixture.Scope, new RecordingLogger<ConversationDrafts>());

        await UIThread.RunAsync(async () =>
        {
            for (int round = 0; round <= report.Repeat; round++)
            {
                report.Warming = round == 0;

                foreach (bool original in round % 2 == 0 ? new[] { true, false } : new[] { false, true })
                {
                    string text = "草稿-" + round + "-" + original;
                    string name = original ? "C12 改前" : "C12 现在";
                    fixture.Store.Reads.Clear();
                    long ui = 0;

                    ConversationSnapshot snapshot = await report.MeasureAsync(name, async () =>
                    {
                        long started = Stopwatch.GetTimestamp();

                        if (original)
                        {
                            fixture.Sessions.SaveTranscriptDraft(work.Id, session.Id, text, []);
                            fixture.Sessions.Transcript(work.Id, session.Id);
                            ui = Stopwatch.GetTimestamp() - started;
                        }
                        else
                        {
                            drafts.Queue(work.Id, session.Id, text, []);
                            ui = Stopwatch.GetTimestamp() - started;
                            await drafts.WaitAsync(Token);
                        }

                        return await fixture.Sessions.SnapshotAsync(work.Id, session.Id, token: Token);
                    });

                    Assert.Equal(text, snapshot.Record.Draft);
                    Assert.Equal(80, snapshot.Record.Notes.Count);
                    Assert.All(snapshot.Record.Notes, note => Assert.Equal(new string('文', 1600), note.Body));
                    report.Count(name + " 界面同步耗时毫秒", 1000d * ui / Stopwatch.Frequency);
                    report.Count(name + " 转录读取次数", fixture.Store.Reads.Count);
                    report.Output("C12 历史消息数与正文长度", snapshot.Record.Notes.Count + "|" + snapshot.Record.Notes.Sum(note => note.Body.Length));
                }
            }
        });

        report.Write(output);
    }
}
