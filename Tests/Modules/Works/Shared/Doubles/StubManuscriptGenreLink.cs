using System.Collections.Generic;
using global::TY.Framework.Common.Contracts;

namespace TY.Tests.Modules.Works;

public sealed class StubManuscriptGenreLink : IManuscriptGenreLink
{
    public List<string> Enabled { get; } = [];

    public void Enable(string genreKey)
    {
        Enabled.Add(genreKey);
    }
}
