using System.Windows.Input;

namespace TY.Framework.UI.Chat;

public sealed record ComposerAction(string Name, string Pick, ICommand Command);
