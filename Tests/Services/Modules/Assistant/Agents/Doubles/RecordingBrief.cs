using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public sealed class RecordingBrief : IAgentBrief
{
    public List<string> Said { get; } = [];

    public ValueTask<IReadOnlyList<string>> RecentAsync(string workId, int limit, CancellationToken token)
    {
        return ValueTask.FromResult<IReadOnlyList<string>>([.. Said]);
    }
}
