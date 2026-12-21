using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public sealed class WorksDefaultsTests : IDisposable
{
    private readonly string _root;

    private readonly StoragePathHelper _paths;

    public WorksDefaultsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍作品重置测试-" + Guid.NewGuid().ToString("N"));
        _paths = new StoragePathHelper(_root, true);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private ServiceProvider Provider()
    {
        ServiceCollection services = new();

        services.AddSingleton<IStoragePathHelper>(_paths);
        services.AddSingleton<IJsonStore, JsonStore>();
        services.AddWorks();

        return services.BuildServiceProvider();
    }

    [Fact]
    public void WorksRegistersOneResetScopeUnderItsStoragePathNamedAfterTheBusiness()
    {
        using ServiceProvider provider = Provider();

        DefaultsScope scope = Assert.Single(provider.GetServices<DefaultsScope>());

        Assert.Equal(WorkLayout.FeaturePath, scope.Key);
        Assert.Equal(WorksText.NavigationTitle, scope.DisplayName);
    }

    [Fact]
    public void TheApprovalGateTheAgentsAskIsTheSameInstanceTheResetClears()
    {
        using ServiceProvider provider = Provider();

        Assert.Same(
            provider.GetRequiredService<WorkApprovalStore>(),
            provider.GetRequiredService<IAgentApprovalStore>());
    }

    [Fact]
    public async Task ResettingWorksPutsTheGenerationParametersBackAndForgetsThePermanentApproval()
    {
        using ServiceProvider provider = Provider();

        WorkWordGateStore gates = provider.GetRequiredService<WorkWordGateStore>();
        WorkApprovalStore approvals = provider.GetRequiredService<WorkApprovalStore>();
        IAgentApprovalStore asked = provider.GetRequiredService<IAgentApprovalStore>();

        gates.Save(new WorkWordGates
        {
            ProseChecked = false,
            PolishChecked = false,
            ProseFloor = 40,
            ProseCeiling = 200,
            PolishFloor = 80,
            PolishCeiling = 120
        });
        approvals.Remember();

        int revision = gates.Revision;

        await provider.GetServices<DefaultsScope>().Single().ResetAsync();

        Assert.Equal(new WorkWordGates(), gates.Current);
        Assert.True(gates.Revision > revision, "重置之后版本号没动，模型那边会继续读旧区间");
        Assert.Equal(new WorkWordGates(), new WorkWordGateStore(_paths, new JsonStore()).Current);

        Assert.False(approvals.Permanent);
        Assert.False(asked.Permanent);
        Assert.False(File.Exists(approvals.FilePath));
        Assert.False(new WorkApprovalStore(_paths, new JsonStore()).Permanent);
    }
}
