using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.UI.Controls;
using TY.Framework.UI.Text;

namespace TY.Framework.Platform.Network;

public partial class NetworkViewModel : ObservableObject
{
    private static readonly string[] Derived =
    [
        nameof(Status),
        nameof(IsBusy),
        nameof(Validation),
        nameof(ShowsServer),
        nameof(ShowsAuthentication),
        nameof(ShowsUserName),
        nameof(EffectiveProxy)
    ];

    private readonly NetworkService _service;

    private readonly NetworkOptionsStore _store;

    private readonly INetworkProbe _probe;

    private readonly IStorageShell _shell;

    private readonly INotifier _notifier;

    private NetworkOptions _saved;

    private string _savedPassword = string.Empty;

    private string _systemProxy = NetworkText.ModeSystem;

    public NetworkViewModel(
        NetworkService service,
        NetworkOptionsStore store,
        INetworkProbe probe,
        IStorageShell shell,
        INotifier notifier)
    {
        _service = service;
        _store = store;
        _probe = probe;
        _shell = shell;
        _notifier = notifier;
        _saved = service.Stored;

        Load(_saved);
    }

    public IReadOnlyList<Choice<ProxyMode>> AvailableModes => ProxyModes.Choices;

    public IReadOnlyList<Choice<ProxyProtocol>> AvailableProtocols => ProxyProtocols.Choices;

    public IReadOnlyList<Choice<ProxyAuthentication>> AvailableAuthentications => ProxyAuthentications.Choices;

    public IReadOnlyList<Choice<RetryBackoff>> AvailableBackoffs => NetworkRetries.Choices;

    public IReadOnlyList<Choice<HttpProtocolVersion>> AvailableVersions => HttpProtocolVersions.Choices;

    public string OptionsFilePath => _store.FilePath;

    public bool ShowsServer => ProxyModes.NeedsServer(ProxyMode);

    public bool ShowsAuthentication => ProxyModes.NeedsAuthentication(ProxyMode);

    public bool ShowsUserName => ShowsAuthentication && ProxyAuthentications.NeedsUserName(ProxyAuthentication);

    public string EffectiveProxy => NetworkProxies.Describe(Compose(), _systemProxy);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsServer))]
    [NotifyPropertyChangedFor(nameof(ShowsAuthentication))]
    [NotifyPropertyChangedFor(nameof(ShowsUserName))]
    [NotifyPropertyChangedFor(nameof(EffectiveProxy))]
    private ProxyMode _proxyMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffectiveProxy))]
    private ProxyProtocol _proxyProtocol;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffectiveProxy))]
    private string _proxyHost = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffectiveProxy))]
    private int _proxyPort;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsUserName))]
    private ProxyAuthentication _proxyAuthentication;

    [ObservableProperty]
    private string _proxyUserName = string.Empty;

    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    private string _bypass = string.Empty;

    [ObservableProperty]
    private bool _bypassLocal;

    [ObservableProperty]
    private int _connectTimeoutSeconds;

    [ObservableProperty]
    private int _requestTimeoutSeconds;

    [ObservableProperty]
    private int _retryCount;

    [ObservableProperty]
    private RetryBackoff _backoff;

    [ObservableProperty]
    private int _retryDelayMilliseconds;

    [ObservableProperty]
    private int _maxConnectionsPerServer;

    [ObservableProperty]
    private HttpProtocolVersion _version;

    [ObservableProperty]
    private int _connectionLifetimeMinutes;

    [ObservableProperty]
    private bool _allowUntrustedCertificates;

    [ObservableProperty]
    private string _testUrl = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _status = string.Empty;

    public string? Validation
    {
        get
        {
            if (ProxyMode == ProxyMode.Manual && ProxyHost.Trim().Length == 0)
            {
                return NetworkText.ValidationProxyHost;
            }

            if (Outside(ProxyPort, NetworkOptions.MinimumPort, NetworkOptions.MaximumPort))
            {
                return NetworkText.ValidationProxyPort;
            }

            if (Outside(ConnectTimeoutSeconds, NetworkOptions.MinimumTimeoutSeconds, NetworkOptions.MaximumTimeoutSeconds)
                || Outside(RequestTimeoutSeconds, NetworkOptions.MinimumTimeoutSeconds, NetworkOptions.MaximumTimeoutSeconds)
                || RequestTimeoutSeconds < ConnectTimeoutSeconds)
            {
                return NetworkText.ValidationTimeout;
            }

            if (Outside(RetryCount, NetworkOptions.MinimumRetryCount, NetworkOptions.MaximumRetryCount)
                || Outside(RetryDelayMilliseconds, NetworkOptions.MinimumRetryDelayMilliseconds, NetworkOptions.MaximumRetryDelayMilliseconds))
            {
                return NetworkText.ValidationRetry;
            }

            if (Outside(MaxConnectionsPerServer, NetworkOptions.MinimumConnections, NetworkOptions.MaximumConnections)
                || Outside(ConnectionLifetimeMinutes, NetworkOptions.MinimumLifetimeMinutes, NetworkOptions.MaximumLifetimeMinutes))
            {
                return NetworkText.ValidationConnection;
            }

            return NetworkOptions.IsProbeUrl(TestUrl) ? null : NetworkText.ValidationTestUrl;
        }
    }

    [RelayCommand]
    private async Task Refresh()
    {
        bool edited = Edited();

        _saved = _service.Stored;

        if (!edited)
        {
            Load(_saved);
        }

        string password = await Task.Run(() => _service.TryReadPassword(out string plain) ? plain : string.Empty);
        bool untouched = !edited && !Edited();

        _savedPassword = password;

        if (untouched)
        {
            Password = password;
        }

        await ResolveSystemProxy();

        SaveCommand.NotifyCanExecuteChanged();

        Status = Edited() ? FormText.StatusUnsaved : string.Empty;
    }

    private bool Edited()
    {
        return Compose() != _saved || Password != _savedPassword;
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        bool encrypted = await _service.SaveAsync(Compose(), Password);

        _saved = _service.Stored;
        _savedPassword = encrypted ? Password : _savedPassword;

        SaveCommand.NotifyCanExecuteChanged();

        Status = encrypted ? FormText.StatusSaved : NetworkText.StatusPasswordFailed;

        _notifier.Show(
            encrypted ? NotificationLevel.Success : NotificationLevel.Warning,
            NetworkText.NotifySavedTitle,
            NetworkText.NotifySavedMessage(_service.EffectiveProxy));
    }

    [RelayCommand]
    private void Reset()
    {
        Load(new NetworkOptions());

        Password = string.Empty;
        Status = FormText.StatusReset;
    }

    [RelayCommand(CanExecute = nameof(CanTest), IncludeCancelCommand = true)]
    private async Task Test(CancellationToken token)
    {
        IsBusy = true;
        Status = NetworkText.ProbeRunning;

        try
        {
            await ResolveSystemProxy();

            NetworkProbeResult result = await _probe.RunAsync(Compose(), Password, token);

            Status = result.Describe();
        }
        catch (OperationCanceledException)
        {
            Status = NetworkText.StatusTestCanceled;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task OpenConfigDirectory()
    {
        if (!await _shell.TryOpenDirectoryAsync(_store.DirectoryPath))
        {
            Status = FormText.OpenConfigDirectoryFailed;
        }
    }

    private bool CanSave()
    {
        return Validation is null && (Compose() != _saved || Password != _savedPassword);
    }

    private bool CanTest()
    {
        return !IsBusy;
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs args)
    {
        base.OnPropertyChanged(args);

        if (args.PropertyName is null || Array.IndexOf(Derived, args.PropertyName) >= 0)
        {
            return;
        }

        OnPropertyChanged(nameof(Validation));
        SaveCommand.NotifyCanExecuteChanged();

        Status = CanSave() ? FormText.StatusUnsaved : string.Empty;
    }

    private async Task ResolveSystemProxy()
    {
        if (ProxyMode != ProxyMode.System)
        {
            return;
        }

        string target = TestUrl;

        _systemProxy = await Task.Run(() => NetworkProxies.DescribeSystem(target));

        OnPropertyChanged(nameof(EffectiveProxy));
    }

    private void Load(NetworkOptions options)
    {
        ProxyMode = options.ProxyMode;
        ProxyProtocol = options.ProxyProtocol;
        ProxyHost = options.ProxyHost;
        ProxyPort = options.ProxyPort;
        ProxyAuthentication = options.ProxyAuthentication;
        ProxyUserName = options.ProxyUserName;
        Bypass = options.Bypass;
        BypassLocal = options.BypassLocal;
        ConnectTimeoutSeconds = options.ConnectTimeoutSeconds;
        RequestTimeoutSeconds = options.RequestTimeoutSeconds;
        RetryCount = options.RetryCount;
        Backoff = options.Backoff;
        RetryDelayMilliseconds = options.RetryDelayMilliseconds;
        MaxConnectionsPerServer = options.MaxConnectionsPerServer;
        Version = options.Version;
        ConnectionLifetimeMinutes = options.ConnectionLifetimeMinutes;
        AllowUntrustedCertificates = options.AllowUntrustedCertificates;
        TestUrl = options.TestUrl;
    }

    private NetworkOptions Compose()
    {
        return new NetworkOptions
        {
            ProxyMode = ProxyMode,
            ProxyProtocol = ProxyProtocol,
            ProxyHost = ProxyHost.Trim(),
            ProxyPort = ProxyPort,
            ProxyAuthentication = ProxyAuthentication,
            ProxyUserName = ProxyUserName.Trim(),
            ProxyPasswordCipher = _saved.ProxyPasswordCipher,
            Bypass = Bypass.Trim(),
            BypassLocal = BypassLocal,
            ConnectTimeoutSeconds = ConnectTimeoutSeconds,
            RequestTimeoutSeconds = RequestTimeoutSeconds,
            RetryCount = RetryCount,
            Backoff = Backoff,
            RetryDelayMilliseconds = RetryDelayMilliseconds,
            MaxConnectionsPerServer = MaxConnectionsPerServer,
            Version = Version,
            ConnectionLifetimeMinutes = ConnectionLifetimeMinutes,
            AllowUntrustedCertificates = AllowUntrustedCertificates,
            TestUrl = TestUrl.Trim()
        };
    }

    private static bool Outside(int value, int minimum, int maximum)
    {
        return value < minimum || value > maximum;
    }
}
