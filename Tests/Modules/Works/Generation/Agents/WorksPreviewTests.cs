using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksPreviewTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ANonProseApprovalSpellsOutTheFieldNamesTheTargetAndTheRequest()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry character = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        JsonElement arguments = Arguments(
            $"{{\"query\":\"写一个反派法师\",\"entryId\":\"{character.Id}\",\"Identity\":\"魔道宗主\"}}");

        string preview = fixture.Domain(WorkDomains.CharacterKey).Preview(work.Id, arguments);

        Assert.Contains(WorksFieldsText.FieldCharacterIdentity, preview, StringComparison.Ordinal);
        Assert.Contains("魔道宗主", preview, StringComparison.Ordinal);
        Assert.Contains(character.Title, preview, StringComparison.Ordinal);
        Assert.Contains("写一个反派法师", preview, StringComparison.Ordinal);

        Assert.DoesNotContain("Identity", preview, StringComparison.Ordinal);
        Assert.DoesNotContain("entryId", preview, StringComparison.Ordinal);
        Assert.DoesNotContain("query", preview, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProseApprovalSaysItTouchesTheProseAndNamesTheChapterWithoutAnyFieldList()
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

        JsonElement arguments = Arguments(
            $"{{\"query\":\"接着往下写\",\"scopeId\":\"{chapter.Id}\",\"proceed\":true}}");

        string preview = fixture.Domain(WorkDomains.ManuscriptKey).Preview(work.Id, arguments);

        Assert.Contains(WorksText.PreviewProse, preview, StringComparison.Ordinal);
        Assert.Contains(chapter.Title, preview, StringComparison.Ordinal);
        Assert.Contains("接着往下写", preview, StringComparison.Ordinal);
        Assert.DoesNotContain("scopeId", preview, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFieldFlattenIsTheOneSharedWithTheCards()
    {
        WorkFieldRow? row = WorkFields.Find(WorkDomains.CharacterKey, "Identity");

        Assert.NotNull(row);

        JsonElement value = Arguments("{\"v\":\"魔道宗主\"}").GetProperty("v");

        Assert.Equal("魔道宗主", WorkFieldText.Flatten(row, value));
    }

    private static JsonElement Arguments(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);

        return document.RootElement.Clone();
    }
}
