using System.Windows;
using System.Windows.Media;

namespace TY.Framework.UI.Icons;

public static class IconKeys
{
    public const string Library = "LibraryIcon";

    public const string Settings = "SettingsIcon";

    public const string Appearance = "AppearanceIcon";

    public const string File = "FileIcon";

    public const string Config = "ConfigIcon";

    public const string Notification = "NotificationIcon";

    public const string AppIcon = "pack://application:,,,/天衍;component/Framework/UI/Controls/Icons/App/app.ico";

    public const string WindowMaximize = "WindowMaximizeGeometry";

    public const string WindowRestore = "WindowRestoreGeometry";

    public const string WindowPin = "WindowPinGeometry";

    public const string TreeExpander = "TreeExpanderGeometry";

    public const string Guide = "GuideGeometry";

    public const string More = "MoreGeometry";

    public const string Copy = "CopyGeometry";

    public const string Delete = "DeleteGeometry";

    public const string About = "AboutIcon";

    public const string Font = "FontIcon";

    public const string Language = "LanguageIcon";

    public const string Window = "WindowIcon";

    public const string Backup = "BackupIcon";

    public const string Cleanup = "CleanupIcon";

    public const string Network = "NetworkIcon";

    public const string Update = "UpdateIcon";

    public const string Reset = "ResetIcon";

    public const string Assistant = "AssistantIcon";

    public const string Lens = "LensIcon";

    public const string Cards = "CardsIcon";

    public const string Globe = "GlobeIcon";

    public const string Person = "PersonIcon";

    public const string Banner = "BannerIcon";

    public const string Pin = "PinIcon";

    public const string Branch = "BranchIcon";

    public const string Document = "DocumentIcon";

    public const string Books = "BooksIcon";

    public const string Page = "PageIcon";

    public const string Grid = "GridIcon";

    public const string Think = "ThinkIcon";

    public const string Pen = "PenIcon";

    public const string Trash = "TrashIcon";

    public static ImageSource? Resolve(string? key)
    {
        if (string.IsNullOrEmpty(key) || Application.Current is null)
        {
            return null;
        }

        return Application.Current.TryFindResource(key) as ImageSource;
    }
}
