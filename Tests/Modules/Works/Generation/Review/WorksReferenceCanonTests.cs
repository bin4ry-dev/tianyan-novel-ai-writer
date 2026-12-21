using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksReferenceCanonTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AKnownIdAndAUniqueNameBothResolveWhileAmbiguousOrUnknownDoNot()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry zhao = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭")!;

        WorkReferenceCanon canon = new(fixture.Storage);

        Assert.Equal(zhao.Id, canon.Canonical(work.Id, WorkDomains.CharacterKey, zhao.Id));
        Assert.Equal(zhao.Id, canon.Canonical(work.Id, WorkDomains.CharacterKey, "林昭"));
        Assert.Null(canon.Canonical(work.Id, WorkDomains.CharacterKey, "查无此人"));

        fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭");

        Assert.Null(canon.Canonical(work.Id, WorkDomains.CharacterKey, "林昭"));
    }

    [Fact]
    public async Task NormalizeRewritesASingleReferenceNameToIdAndLeavesTheUnresolvableAlone()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry leader = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭")!;

        WorkReferenceCanon canon = new(fixture.Storage);
        WorkFieldRow row = WorkFields.Find(WorkDomains.FactionKey, "Leader")!;

        Assert.Equal(leader.Id, canon.Normalize(work.Id, row, WorkPlaceholders.Word("林昭")).GetString());
        Assert.Equal("查无此人", canon.Normalize(work.Id, row, WorkPlaceholders.Word("查无此人")).GetString());
    }

    [Fact]
    public async Task NormalizeRewritesEachResolvableNameInAMultiReference()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry one = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭")!;
        WorkIndexEntry two = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "沈砚")!;

        WorkReferenceCanon canon = new(fixture.Storage);
        WorkFieldRow row = WorkFields.Find(WorkDomains.FactionKey, "CoreMembers")!;

        JsonElement value = Element("[\"林昭\",\"" + two.Id + "\",\"鬼影\"]");
        JsonElement normalized = canon.Normalize(work.Id, row, value);

        string[] members = [.. normalized.EnumerateArray().Select(item => item.GetString() ?? string.Empty)];

        Assert.Equal([one.Id, two.Id, "鬼影"], members);
    }

    [Fact]
    public async Task NormalizeRewritesReferenceChildrenInsideATable()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry mentor = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "林昭")!;

        WorkReferenceCanon canon = new(fixture.Storage);
        WorkFieldRow row = WorkFields.Find(WorkDomains.CharacterKey, "Relations")!;

        JsonElement value = Element(
            "[{\"Target\":\"林昭\",\"Type\":\"师父\",\"Emotion\":\"敬重\",\"Note\":\"授业恩师\"}]");

        JsonElement normalized = canon.Normalize(work.Id, row, value);

        JsonElement relation = normalized[0];

        Assert.Equal(mentor.Id, relation.GetProperty("Target").GetString());
        Assert.Equal("师父", relation.GetProperty("Type").GetString());
    }

    private static JsonElement Element(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);

        return document.RootElement.Clone();
    }
}
