using System.Collections.Generic;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Launching;

namespace TY.Tests.Framework.Common.Helpers.Launching;

public sealed class RecordingLinkLauncher : ILinkLauncher
{
    public List<string> Opened { get; } = [];

    public bool Fails { get; init; }

    public Task<bool> TryOpenAsync(string url)
    {
        Opened.Add(url);

        return Task.FromResult(!Fails);
    }
}
