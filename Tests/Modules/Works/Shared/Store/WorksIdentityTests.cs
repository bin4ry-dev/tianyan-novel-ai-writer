using System.Collections.Generic;
using System.Linq;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksIdentityTests
{
    [Fact]
    public void IdsAreThePrefixAndFourPaddedDigits()
    {
        Assert.Equal("Work-0001", WorkIdentity.Compose(WorkIdentity.WorkPrefix, 1));
        Assert.Equal("Character-0042", WorkIdentity.Compose("Character", 42));
        Assert.Equal("Chapter-1234", WorkIdentity.Compose("Chapter", 1234));
    }

    [Theory]
    [InlineData("Work-0001", 1)]
    [InlineData("Work-0009", 9)]
    [InlineData("Work-9999", 9999)]
    [InlineData("Work-10000", 10000)]
    [InlineData("Work-123456789", 123456789)]
    public void ValidIdsParseBackToTheirNumber(string id, int expected)
    {
        Assert.True(WorkIdentity.TryParse(id, WorkIdentity.WorkPrefix, out int number));
        Assert.Equal(expected, number);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Work")]
    [InlineData("Work-1")]
    [InlineData("Work-00001")]
    [InlineData("Work_0001")]
    [InlineData("Work-000a")]
    [InlineData("Work-0000")]
    [InlineData("work-0001")]
    [InlineData("Character-0001")]
    [InlineData("Work-01000")]
    [InlineData("Work-1234567890")]
    public void AnythingElseIsRejected(string id)
    {
        Assert.False(WorkIdentity.IsValid(id, WorkIdentity.WorkPrefix));
    }

    [Fact]
    public void NullIsRejectedWithoutThrowing()
    {
        Assert.False(WorkIdentity.IsValid(null, WorkIdentity.WorkPrefix));
    }

    [Fact]
    public void TheNextNumberIsOneAboveTheHighestSeen()
    {
        string[] existing = ["Work-0001", "Work-0003", "Work-0002"];

        Assert.Equal(4, WorkIdentity.NextNumber(existing, WorkIdentity.WorkPrefix));
    }

    [Fact]
    public void NumbersAreNeverReusedAfterAGap()
    {
        string[] afterDeletingTheMiddleOne = ["Work-0001", "Work-0003"];

        Assert.Equal("Work-0004", WorkIdentity.NextId(afterDeletingTheMiddleOne, WorkIdentity.WorkPrefix));
    }

    [Fact]
    public void ComposeAndParseAgreeOnBothSidesOfTheFourDigitWidth()
    {
        foreach (int number in (int[])[1, 999, 9999, 10000, 99999, 1000000])
        {
            string id = WorkIdentity.Compose(WorkIdentity.WorkPrefix, number);

            Assert.True(WorkIdentity.TryParse(id, WorkIdentity.WorkPrefix, out int parsed), id);
            Assert.Equal(number, parsed);
            Assert.True(WorkIdentity.Looks(id), id);
        }
    }

    [Fact]
    public void AnEmptySequenceStartsAtOne()
    {
        Assert.Equal("Work-0001", WorkIdentity.NextId([], WorkIdentity.WorkPrefix));
    }

    [Fact]
    public void ForeignPrefixesDoNotCountTowardsTheNextNumber()
    {
        List<string?> mixed = ["Character-0009", null, "Work-0002", "Chapter-0100"];

        Assert.Equal("Work-0003", WorkIdentity.NextId(mixed, WorkIdentity.WorkPrefix));
    }

    [Fact]
    public void EveryDomainKeyMakesAValidPrefix()
    {
        foreach (WorkDomainRow domain in WorkDomains.All)
        {
            string id = WorkIdentity.Compose(domain.Key, 7);

            Assert.True(WorkIdentity.IsValid(id, domain.Key));
            Assert.False(WorkIdentity.IsValid(id, WorkIdentity.WorkPrefix));
        }
    }

    [Fact]
    public void DomainKeysDoNotCollideAsPrefixes()
    {
        foreach (WorkDomainRow domain in WorkDomains.All)
        {
            string id = WorkIdentity.Compose(domain.Key, 1);

            IEnumerable<WorkDomainRow> others = WorkDomains.All.Where(row => row.Key != domain.Key);

            Assert.All(others, other => Assert.False(WorkIdentity.IsValid(id, other.Key)));
        }
    }
}
