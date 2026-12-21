using global::TY.Framework.Common.Contracts;

namespace TY.Tests.Modules.Works;

public sealed class StubPromptCatalog : IPromptCatalog
{
    public int Revision { get; set; }

    public string Body { get; set; } = string.Empty;

    public int Words { get; set; }

    public string ForDomain(string domainKey)
    {
        return Body;
    }

    public int TargetWords(string domainKey)
    {
        return Words;
    }
}
