namespace TY.Framework.Common.Contracts;

public interface IAppRestart
{
    bool CanRestart { get; }

    void Request();
}
