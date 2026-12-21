using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksSeamTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheVolumeSeamIsThePriorVolumeEndingState()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = fixture.Structure.Declare(work.Id, WorkDomains.VolumeKey, "第一卷")!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.VolumeKey,
            volume.Id,
            new Dictionary<string, JsonElement>
            {
                [WorkSeam.VolumeEndingField] = WorkPlaceholders.Word("主角跌入深渊")
            },
            null,
            null,
            Token);

        WorkSeam seam = new(fixture.Storage, fixture.Entries);

        Assert.Equal("主角跌入深渊", seam.For(work.Id, WorkDomains.VolumeKey, null));
    }

    [Fact]
    public async Task NoPriorUnitYieldsNoSeam()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkSeam seam = new(fixture.Storage, fixture.Entries);

        Assert.Equal(string.Empty, seam.For(work.Id, WorkDomains.VolumeKey, null));
    }
}
