namespace TY.Framework.UI.Controls;

public sealed record Choice<T>(string Name, T Value)
{
    public override string ToString()
    {
        return Name;
    }
}
