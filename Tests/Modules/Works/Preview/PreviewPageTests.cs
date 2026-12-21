using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Modules.Works.Preview;

public class PreviewPageTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public Task EveryRowKeepsTheSharedEdgesInsideItsCard()
    {
        return UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem work = await fixture.CreateAsync(Token);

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

            await fixture.Entries.WriteAsync(
                work.Id,
                WorkDomains.ChapterKey,
                chapter.Id,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(1)
                },
                "第一章",
                null,
                Token);

            await fixture.PackAsync(work.Id, Token);

            fixture.Scope.Activate(work.Id, work.Title);

            PreviewViewModel viewModel = fixture.ViewModelPreview();

            await PageSpacing.CheckAsync(new PreviewPage(viewModel), viewModel.LoadCommand);
        });
    }
}
