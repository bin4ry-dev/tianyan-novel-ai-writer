using TY.Framework.UI.Guides;

namespace TY.Framework.Platform.Network;

public static class NetworkGuides
{
    public static GuideTopic Page => new(
        NetworkText.NavigationTitle,
        [
            new GuideNote(NetworkText.FieldProxyMode, NetworkText.HintProxyMode),
            new GuideNote(NetworkText.FieldProxyServer, NetworkText.HintProxyServer),
            new GuideNote(NetworkText.FieldProxyAuthentication, NetworkText.HintProxyAuthentication),
            new GuideNote(NetworkText.FieldProxyPassword, NetworkText.HintProxyPassword),
            new GuideNote(NetworkText.FieldBypass, NetworkText.HintBypass),
            new GuideNote(NetworkText.FieldConnectTimeout, NetworkText.HintConnectTimeout),
            new GuideNote(NetworkText.FieldRequestTimeout, NetworkText.HintRequestTimeout),
            new GuideNote(NetworkText.FieldRetryCount, NetworkText.HintRetryCount),
            new GuideNote(NetworkText.FieldBackoff, NetworkText.HintBackoff),
            new GuideNote(NetworkText.FieldRetryDelay, NetworkText.HintRetryDelay),
            new GuideNote(NetworkText.FieldMaxConnections, NetworkText.HintMaxConnections),
            new GuideNote(NetworkText.FieldHttpVersion, NetworkText.HintHttpVersion),
            new GuideNote(NetworkText.FieldConnectionLifetime, NetworkText.HintConnectionLifetime),
            new GuideNote(NetworkText.FieldCertificates, NetworkText.HintAllowUntrusted),
            new GuideNote(NetworkText.FieldTestUrl, NetworkText.HintTest)
        ]);
}
