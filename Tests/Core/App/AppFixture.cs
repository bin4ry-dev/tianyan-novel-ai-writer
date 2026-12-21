using System.Runtime.CompilerServices;
using global::TY.Tests.Framework.UI;
using Xunit;

[assembly: AssemblyFixture(typeof(TY.Tests.Core.App.AppFixture))]

namespace TY.Tests.Core.App;

public sealed class AppFixture
{
    public AppFixture()
    {
        UIThread.Run(() => RuntimeHelpers.RunClassConstructor(typeof(global::TY.App).TypeHandle));
    }
}
