using System.Threading.Tasks;

namespace TY.Framework.Common.Contracts;

public interface IClipboard
{
    Task<bool> TrySetTextAsync(string text);
}
