using System.Collections.Generic;

namespace TY.Framework.Common.Contracts;

public interface IPromptCatalog
{
    int Revision { get; }

    string ForDomain(string domainKey);

    int TargetWords(string domainKey);
}

public sealed record PromptDomainInfo(string Key, string Name);

public interface IPromptDomainCatalog
{
    IReadOnlyList<PromptDomainInfo> Domains { get; }
}

public interface IManuscriptGenreLink
{
    void Enable(string genreKey);
}
