using System.Collections.Generic;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;

namespace TY.Tests.Framework.Common.Contracts;

public sealed class RecordingClipboard : IClipboard
{
    public List<string> Texts { get; } = [];

    public bool Fails { get; init; }

    public Task<bool> TrySetTextAsync(string text)
    {
        Texts.Add(text);

        return Task.FromResult(!Fails);
    }
}
