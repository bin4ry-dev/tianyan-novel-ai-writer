using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.Platform.Network;

public static class NetworkText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Framework.Platform.Network.Resources.NetworkText");

    public static string NavigationTitle => Manager.Text();

    public static string SectionProxy => Manager.Text();

    public static string FieldProxyMode => Manager.Text();

    public static string HintProxyMode => Manager.Text();

    public static string ModeSystem => Manager.Text();

    public static string ModeNone => Manager.Text();

    public static string ModeManual => Manager.Text();

    public static string FieldProxyServer => Manager.Text();

    public static string HintProxyServer => Manager.Text();

    public static string AccessProxyProtocol => Manager.Text();

    public static string AccessProxyHost => Manager.Text();

    public static string AccessProxyPort => Manager.Text();

    public static string ProtocolHttp => Manager.Text();

    public static string ProtocolHttps => Manager.Text();

    public static string ProtocolSocks4 => Manager.Text();

    public static string ProtocolSocks4a => Manager.Text();

    public static string ProtocolSocks5 => Manager.Text();

    public static string FieldProxyAuthentication => Manager.Text();

    public static string HintProxyAuthentication => Manager.Text();

    public static string SystemProxyNone => Manager.Text();

    public static string AuthNone => Manager.Text();

    public static string AuthWindows => Manager.Text();

    public static string AuthUserName => Manager.Text();

    public static string FieldProxyUserName => Manager.Text();

    public static string FieldProxyPassword => Manager.Text();

    public static string HintProxyPassword => Manager.Text();

    public static string FieldBypass => Manager.Text();

    public static string HintBypass => Manager.Text();

    public static string CheckBypassLocal => Manager.Text();

    public static string SectionResilience => Manager.Text();

    public static string FieldConnectTimeout => Manager.Text();

    public static string HintConnectTimeout => Manager.Text();

    public static string FieldRequestTimeout => Manager.Text();

    public static string HintRequestTimeout => Manager.Text();

    public static string FieldRetryCount => Manager.Text();

    public static string HintRetryCount => Manager.Text();

    public static string FieldBackoff => Manager.Text();

    public static string HintBackoff => Manager.Text();

    public static string BackoffFixed => Manager.Text();

    public static string BackoffExponential => Manager.Text();

    public static string BackoffJitter => Manager.Text();

    public static string FieldRetryDelay => Manager.Text();

    public static string HintRetryDelay => Manager.Text();

    public static string SectionConnection => Manager.Text();

    public static string FieldMaxConnections => Manager.Text();

    public static string HintMaxConnections => Manager.Text();

    public static string FieldHttpVersion => Manager.Text();

    public static string HintHttpVersion => Manager.Text();

    public static string VersionHttp11 => Manager.Text();

    public static string VersionHttp20 => Manager.Text();

    public static string FieldConnectionLifetime => Manager.Text();

    public static string HintConnectionLifetime => Manager.Text();

    public static string FieldCertificates => Manager.Text();

    public static string CheckAllowUntrusted => Manager.Text();

    public static string HintAllowUntrusted => Manager.Text();

    public static string SectionDiagnostics => Manager.Text();

    public static string FieldTestUrl => Manager.Text();

    public static string HintTest => Manager.Text();

    public static string ButtonTest => Manager.Text();

    public static string FieldEffectiveProxy => Manager.Text();

    public static string ProbeRunning => Manager.Text();

    public static string ProbeTimedOut => Manager.Text();

    public static string StatusTestCanceled => Manager.Text();

    public static string StatusPasswordFailed => Manager.Text();

    public static string NotifySavedTitle => Manager.Text();

    public static string ValidationProxyHost => Manager.Text();

    public static string ValidationProxyPort => Manager.Text();

    public static string ValidationTimeout => Manager.Text();

    public static string ValidationRetry => Manager.Text();

    public static string ValidationConnection => Manager.Text();

    public static string ValidationTestUrl => Manager.Text();

    public static string ProbeSucceeded(int status, long milliseconds)
    {
        return Manager.Format(nameof(ProbeSucceeded), status, milliseconds);
    }

    public static string ProbeFailed(string reason)
    {
        return Manager.Format(nameof(ProbeFailed), reason);
    }

    public static string NotifySavedMessage(string proxy)
    {
        return Manager.Format(nameof(NotifySavedMessage), proxy);
    }

    public static string SystemProxyUsing(string proxy)
    {
        return Manager.Format(nameof(SystemProxyUsing), proxy);
    }
}
