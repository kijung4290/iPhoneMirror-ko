using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Foundation;
using Windows.Security.Cryptography;
using Windows.Storage.Streams;

namespace IPhoneMirror.App.Services;

/// <summary>
/// Exposes the Windows Bluetooth radio as a standard BLE HID mouse/keyboard.
/// iOS consumes this as a normal pointer device when AssistiveTouch is enabled.
/// </summary>
internal sealed class BluetoothHidMouseService : IAsyncDisposable
{
    internal const int ReportMapVersion = BluetoothHidProtocol.ReportMapVersion;
    private static readonly Guid HidServiceUuid = GattServiceUuids.HumanInterfaceDevice;
    private static readonly Guid ReportUuid = GattCharacteristicUuids.Report;
    private static readonly Guid BootKeyboardInputUuid =
        Guid.Parse("00002a22-0000-1000-8000-00805f9b34fb");
    private static readonly Guid BootMouseInputUuid =
        Guid.Parse("00002a33-0000-1000-8000-00805f9b34fb");
    private static readonly Guid ReportReferenceUuid = Guid.Parse("00002908-0000-1000-8000-00805f9b34fb");
    private static readonly byte[] HidInformation = [0x11, 0x01, 0x00, 0x03];
    private static readonly byte[] DefaultProtocolMode = [0x01];
    private static readonly TimeSpan NotificationTimeout = TimeSpan.FromSeconds(2);
    // A native WinRT notification may outlive this managed watchdog. Keep a
    // realistic BLE window so brief connection-interval jitter does not poison
    // an otherwise healthy link, while still dropping stale motion quickly.
    private static readonly TimeSpan MouseNotificationTimeout = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan MouseNotificationLogInterval = TimeSpan.FromSeconds(1);
    // Report 1 is keyboard and report 2 is mouse. Keeping both reports in one
    // HID service lets iOS expose pointer and keyboard input from one pairing.
    private static readonly byte[] ReportMap =
    [
        0x05, 0x01, 0x09, 0x06, 0xA1, 0x01, 0x85, 0x01,
        0x05, 0x07, 0x19, 0xE0, 0x29, 0xE7, 0x15, 0x00, 0x25, 0x01,
        0x75, 0x01, 0x95, 0x08, 0x81, 0x02, 0x75, 0x08, 0x95, 0x01,
        0x81, 0x01, 0x75, 0x08, 0x95, 0x06, 0x15, 0x00, 0x25, 0x65,
        0x05, 0x07, 0x19, 0x00, 0x29, 0x65, 0x81, 0x00, 0xC0,
        0x05, 0x01, 0x09, 0x02, 0xA1, 0x01, 0x85, 0x02, 0x09, 0x01,
        0xA1, 0x00, 0x05, 0x09, 0x19, 0x01, 0x29, 0x05, 0x15, 0x00,
        0x25, 0x01, 0x75, 0x01, 0x95, 0x05, 0x81, 0x02, 0x75, 0x03,
        0x95, 0x01, 0x81, 0x01, 0x05, 0x01, 0x09, 0x30, 0x09, 0x31,
        0x16, 0x01, 0x80, 0x26, 0xFF, 0x7F, 0x75, 0x10, 0x95, 0x02,
        0x81, 0x06, 0x09, 0x38, 0x15, 0x81, 0x25, 0x7F, 0x75, 0x08,
        0x95, 0x01, 0x81, 0x06,
        0x85, 0x03,
        0x09, 0x48, 0x15, 0x00, 0x25, 0x0A, 0x75, 0x08, 0x95, 0x01,
        0xB1, 0x02, 0xC0, 0xC0,
        0x05, 0x0C, 0x09, 0x01, 0xA1, 0x01, 0x85, 0x04,
        0x15, 0x00, 0x26, 0xFF, 0x03, 0x75, 0x10, 0x95, 0x01,
        0x0A, 0x9D, 0x02, 0x81, 0x02, 0xC0,
        // Navigation controls are separate from the Globe/Fn modifier report.
        // This mirrors standard external-keyboard Consumer Control usages used
        // by iPadOS for Back and Menu/recent-tasks.
        0x05, 0x0C, 0x09, 0x01, 0xA1, 0x01, 0x85, 0x05,
        0x15, 0x00, 0x25, 0x01, 0x75, 0x01, 0x95, 0x0D,
        0x0A, 0x24, 0x02, 0x09, 0x40, 0x0A, 0x23, 0x02,
        0x0A, 0xAE, 0x01, 0x0A, 0x21, 0x02, 0x81, 0x02,
        0x95, 0x03, 0x75, 0x01, 0x81, 0x03, 0xC0
    ];

    private const ushort GlobeKeyboardLayoutUsage = 0x029D;
    private const ushort NavigationMenu = 0x0002;
    private static readonly TimeSpan AppSwitcherDoublePressInterval =
        TimeSpan.FromMilliseconds(100);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SemaphoreSlim _mouseNotificationTransportGate = new(1, 1);
    private readonly object _notificationChannelSync = new();
    private NotificationChannel _notificationChannel = new();
    private NotificationChannel _mouseNotificationChannel = new();
    private readonly SemaphoreSlim _targetClientGate = new(1, 1);
    private readonly SemaphoreSlim _clientRefreshGate = new(1, 1);
    private readonly object _clientRefreshTrackingSync = new();
    private readonly object _mousePumpSync = new();
    private readonly BluetoothClientRouteTable _clientRoutes = new();
    private readonly ConcurrentDictionary<byte, byte[]> _lastReports = new();
    private readonly ConcurrentDictionary<string, ClientState> _clientStates =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, GattSession> _clientSessions =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _clientConnectedAt =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<Task, byte> _clientRefreshTasks = new();
    private GattServiceProvider? _provider;
    private GattLocalCharacteristic? _mouseReport;
    private GattLocalCharacteristic? _keyboardReport;
    private GattLocalCharacteristic? _consumerReport;
    private GattLocalCharacteristic? _navigationReport;
    private GattLocalCharacteristic? _bootMouseInput;
    private GattLocalCharacteristic? _bootKeyboardInput;
    private GattLocalCharacteristic? _protocolModeCharacteristic;
    private GattLocalCharacteristic? _wheelResolutionCharacteristic;
    private TaskCompletionSource<bool>? _advertisingStarted;
    private TaskCompletionSource<bool>? _advertisingStopped;
    private TaskCompletionSource<bool>? _clientConnected;
    private Task? _mousePumpTask;
    private byte[]? _pendingMouseReport;
    private long _pendingMouseReportTimestamp;
    private readonly Queue<byte[]> _mousePriorityReports = new();
    private readonly Queue<(byte ReportId, byte[] Report, TaskCompletionSource<bool> Completion)>
        _keyboardPriorityReports = new();
    private bool _mousePumpRunning;
    private bool _mousePumpStopping;
    private byte _lastQueuedMouseButtons;
    private int _transportFailed;
    private int _advertisingStopRequested;
    private int _advertisingStartupInProgress;
    private int _disposed;
    private long _lastMouseNotificationLogTimestamp;
    private DateTimeOffset? _advertisingStartedAt;
    private BluetoothAdapterCapabilities _adapterCapabilities =
        BluetoothAdapterCapabilities.Unknown;
    // LE phones that were already bonded with Windows when the HID service
    // was published. iOS caches the PC's GATT database at pairing time, so a
    // bond created before the HID service existed usually never subscribes.
    private readonly ConcurrentDictionary<string, byte> _phonesPairedBeforeAdvertising =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _phonePairingSeenAt =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> LoggedGattReads =
        new(StringComparer.OrdinalIgnoreCase);
    private string? _targetClientId;
    private string? _targetDeviceUdid;
    private string? _targetDeviceName;
    private string? _preferredClientId;
    private int _routeGeneration;

    public bool IsAdvertising => _provider?.AdvertisementStatus is
        GattServiceProviderAdvertisementStatus.Started or
        GattServiceProviderAdvertisementStatus.StartedWithoutAllAdvertisementData;
    public bool IsConnected => Volatile.Read(ref _transportFailed) == 0 &&
        IsMouseConnected;
    internal bool IsMouseReady => IsConnected;
    public int WheelResolutionMultiplier => GetTargetClientState()?.WheelResolutionMultiplier ?? 1;
    private bool IsMouseConnected => HasTargetSubscriber(_mouseReport) ||
        HasTargetSubscriber(_bootMouseInput);
    private bool HasAnySubscriber => HasSubscribers(_mouseReport) ||
        HasSubscribers(_bootMouseInput) || HasSubscribers(_keyboardReport) ||
        HasSubscribers(_consumerReport) || HasSubscribers(_navigationReport) ||
        HasSubscribers(_bootKeyboardInput);
    public string SuggestedDeviceName { get; } = Environment.MachineName;
    public string Status { get; private set; } = "Bluetooth control is off";
    public string? Error { get; private set; }

    public event EventHandler? StatusChanged;
    internal string? TargetClientId => Volatile.Read(ref _targetClientId);
    internal bool IsTargetClientConnected => IsMouseConnected;

    private string ClientConnectionStatus => IsConnected
        ? "A selected Bluetooth HID client is connected."
        : HasAnySubscriber
            ? "Bluetooth clients are connected; waiting for the selected iPhone/iPad."
            : "Bluetooth HID control is advertising; waiting for a client.";

    internal async Task<bool> WaitForConnectionAsync(TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (IsMouseConnected) return true;
        var waiter = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _clientConnected = waiter;
        if (IsMouseConnected) waiter.TrySetResult(true);
        try
        {
            var completed = await Task.WhenAny(waiter.Task,
                Task.Delay(timeout, cancellationToken)).ConfigureAwait(false);
            return completed == waiter.Task && await waiter.Task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            if (ReferenceEquals(_clientConnected, waiter)) _clientConnected = null;
        }
    }

    public async Task<bool> StartAsync(string targetDeviceUdid,
        string? targetDeviceName = null,
        bool preserveExistingBinding = false,
        string? preferredClientId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetDeviceUdid);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await BeginTargetRouteAsync(targetDeviceUdid, targetDeviceName,
                clearPreviousBinding: !IsAdvertising && !preserveExistingBinding,
                preferredClientId).ConfigureAwait(false);
            if (IsAdvertising && Volatile.Read(ref _advertisingStopRequested) == 0)
            {
                await RefreshTargetClientAsync().ConfigureAwait(false);
                return true;
            }
            if (IsAdvertising)
            {
                StopAndClearProviderState();
                await BeginTargetRouteAsync(targetDeviceUdid, targetDeviceName,
                    preferredClientId: preferredClientId).ConfigureAwait(false);
            }
            var adapter = await BluetoothAdapter.GetDefaultAsync();
            _adapterCapabilities = CaptureAdapterCapabilities(adapter);
            if (adapter is null || !adapter.IsLowEnergySupported)
            {
                SetStatus("This Bluetooth adapter cannot act as a BLE peripheral.",
                    "The Bluetooth adapter does not support Bluetooth Low Energy.");
                return false;
            }
            // Some Windows Bluetooth drivers report IsPeripheralRoleSupported
            // as false even though GattServiceProvider can advertise. Treat
            // CreateAsync/StartAdvertising as the authoritative test.
            SetStatus(adapter.IsPeripheralRoleSupported
                ? "Bluetooth adapter supports BLE peripheral mode."
                : "Trying BLE peripheral mode on this Bluetooth adapter.", null);

            if (_provider is null)
            {
                var result = await GattServiceProvider.CreateAsync(HidServiceUuid);
                if (result.Error != BluetoothError.Success || result.ServiceProvider is null)
                {
                    SetStatus("Could not create the Bluetooth HID service.",
                        $"GattServiceProvider.CreateAsync returned {result.Error}.");
                    return false;
                }

                _provider = result.ServiceProvider;
                _provider.AdvertisementStatusChanged += OnAdvertisementStatusChanged;
                await CreateCharacteristicsAsync(_provider.Service);
            }

            var advertising = new GattServiceProviderAdvertisingParameters
            {
                IsConnectable = true,
                IsDiscoverable = true,
            };
            Interlocked.Exchange(ref _advertisingStopRequested, 0);
            Interlocked.Exchange(ref _transportFailed, 0);
            _lastReports.Clear();
            TrackSubscribedClients();
            await SnapshotPairedPhonesAsync().ConfigureAwait(false);
            _advertisingStarted = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            Task completed;
            Interlocked.Exchange(ref _advertisingStartupInProgress, 1);
            try
            {
                _provider.StartAdvertising(advertising);
                completed = await Task.WhenAny(_advertisingStarted.Task,
                    Task.Delay(TimeSpan.FromSeconds(5), cancellationToken));
            }
            finally
            {
                Interlocked.Exchange(ref _advertisingStartupInProgress, 0);
            }
            // Windows (Intel/MediaTek stacks) can report Stopped/Aborted with
            // error=Success while it replaces the advertisement, right before
            // Started. That transition must not leave the transport poisoned.
            if (IsAdvertising) Interlocked.Exchange(ref _transportFailed, 0);
            _advertisingStartedAt = DateTimeOffset.Now;
            DiagnosticLogger.Info("bluetooth", "hid_advertising_started",
                ("status", (object?)_provider.AdvertisementStatus.ToString()),
                ("paired_phones_before_start", (object?)_phonesPairedBeforeAdvertising.Count),
                ("classic_only_phones", (object?)_phonesPairedBeforeAdvertising.Keys.Count(IsClassicDeviceId)),
                ("peripheral_supported", (object?)_adapterCapabilities.IsPeripheralRoleSupported),
                ("le_sc", (object?)_adapterCapabilities.AreLowEnergySecureConnectionsSupported),
                ("classic_sc", (object?)_adapterCapabilities.AreClassicSecureConnectionsSupported),
                ("adv_offload", (object?)_adapterCapabilities.IsAdvertisementOffloadSupported));
            if (completed != _advertisingStarted.Task || !IsAdvertising)
            {
                StopAndClearProviderState();
                SetStatus("Bluetooth HID control did not start advertising.",
                    "The Bluetooth stack did not report an advertising state.");
                return false;
            }
            SetStatus($"Bluetooth HID control is advertising ({_provider.AdvertisementStatus}).",
                null);
            await RefreshTargetClientAsync().ConfigureAwait(false);
            return true;
        }
        catch (Exception error)
        {
            StopAndClearProviderState();
            SetStatus("Bluetooth HID control could not start.", error.Message);
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task StopAsync()
    {
        RetireNotificationChannel();
        Task? mousePump;
        lock (_mousePumpSync)
        {
            _mousePumpStopping = true;
            _pendingMouseReport = null;
            _pendingMouseReportTimestamp = 0;
            _mousePriorityReports.Clear();
            while (_keyboardPriorityReports.Count > 0)
                _keyboardPriorityReports.Dequeue().Completion.TrySetCanceled();
            mousePump = _mousePumpTask;
        }
        if (mousePump is not null)
            await mousePump.ConfigureAwait(false);
        lock (_mousePumpSync)
        {
            _mousePumpStopping = false;
            _mousePumpTask = null;
        }
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!await StopAdvertisingSessionAsync().ConfigureAwait(false))
                StopAndClearProviderState();
            SetStatus("Bluetooth control is off", null);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task SendMouseAsync(int dx, int dy, byte buttons = 0, int wheel = 0)
    {
        var x = (short)Math.Clamp(dx, short.MinValue + 1, short.MaxValue);
        var y = (short)Math.Clamp(dy, short.MinValue + 1, short.MaxValue);
        var encodedWheel = Math.Clamp(wheel, -127, 127);
        if (!IsAdvertising || Volatile.Read(ref _transportFailed) != 0)
            return Task.CompletedTask;
        byte[] report =
        [buttons, (byte)(x & 0xFF), (byte)((x >> 8) & 0xFF),
            (byte)(y & 0xFF), (byte)((y >> 8) & 0xFF),
            unchecked((byte)(sbyte)encodedWheel)];
        lock (_mousePumpSync)
        {
            if (buttons != _lastQueuedMouseButtons)
            {
                QueuePendingMotionBeforePriorityReport();
                _lastQueuedMouseButtons = buttons;
                _mousePriorityReports.Enqueue(report);
            }
            else if (wheel != 0)
            {
                QueuePendingMotionBeforePriorityReport();
                _mousePriorityReports.Enqueue(report);
            }
            else
            {
                // NotifyValueAsync can take longer than a BLE connection
                // interval. Retain all relative movement until the pump can
                // send it instead of replacing it with the latest packet.
                _pendingMouseReport = BluetoothMouseReportCoalescer
                    .MergePendingMotion(_pendingMouseReport, report);
                _pendingMouseReportTimestamp = Stopwatch.GetTimestamp();
            }
            _lastReports[2] = report;
            if (_mousePumpRunning) return Task.CompletedTask;
            _mousePumpRunning = true;
            _mousePumpTask = PumpReportsAsync();
        }
        return Task.CompletedTask;
    }

    private void QueuePendingMotionBeforePriorityReport()
    {
        // Never move historical pointer travel into the priority queue. If the
        // GATT stack is stalled, that movement is already stale and replaying
        // it after a button or wheel event causes seconds of visible drift.
        _pendingMouseReport = null;
        _pendingMouseReportTimestamp = 0;
    }

    private async Task PumpReportsAsync()
    {
        while (true)
        {
            byte[]? report = null;
            byte reportId = 2;
            TaskCompletionSource<bool>? completion = null;
            lock (_mousePumpSync)
            {
                if (_mousePumpStopping)
                {
                    _mousePumpRunning = false;
                    return;
                }
                // Keyboard state changes are latency-sensitive. Always drain
                // them before coalesced mouse motion so pointer traffic cannot
                // starve key presses or releases.
                if (_keyboardPriorityReports.Count > 0)
                {
                    var item = _keyboardPriorityReports.Dequeue();
                    report = item.Report;
                    completion = item.Completion;
                    reportId = item.ReportId;
                }
                else if (_mousePriorityReports.Count > 0)
                {
                    report = _mousePriorityReports.Dequeue();
                }
                else if (_pendingMouseReport is not null)
                {
                    report = _pendingMouseReport;
                    _pendingMouseReport = null;
                    var queuedAt = _pendingMouseReportTimestamp;
                    _pendingMouseReportTimestamp = 0;
                    if (queuedAt != 0 &&
                        (Stopwatch.GetTimestamp() - queuedAt) * 1000.0 /
                            Stopwatch.Frequency > 100)
                    {
                        report = null;
                    }
                }
                else
                {
                    _mousePumpRunning = false;
                    return;
                }
            }
            if (report is null)
                continue;
            try
            {
                var sent = await SendReportAsync(reportId, report).ConfigureAwait(false);
                if (sent) completion?.TrySetResult(true);
                else
                {
                    completion?.TrySetException(new IOException(
                        "The selected Bluetooth HID client is not available."));
                    // NotifyValueAsync may continue in the Windows Bluetooth
                    // stack after its await times out. Drop stale motion so
                    // delayed packets cannot replay as pointer drift, but if
                    // a button release just failed while the link is still up,
                    // schedule one brief release retry so iOS never stays stuck
                    // holding a click.
                    var retryRelease = reportId == 2 && report.Length > 0 && report[0] == 0 &&
                        IsConnected && Volatile.Read(ref _transportFailed) == 0;
                    lock (_mousePumpSync)
                    {
                        _pendingMouseReport = null;
                        _pendingMouseReportTimestamp = 0;
                        _mousePriorityReports.Clear();
                        _mousePumpRunning = false;
                    }
                    if (retryRelease)
                        _ = RetryMouseButtonReleaseAsync();
                    return;
                }

            }
            catch (Exception error)
            {
                completion?.TrySetException(error);
            }
        }
    }

    internal async Task ReleaseAllAsync()
    {
        Task? mousePump;
        lock (_mousePumpSync)
        {
            _pendingMouseReport = null;
            _pendingMouseReportTimestamp = 0;
            _mousePriorityReports.Clear();
            _lastQueuedMouseButtons = 0;
            while (_keyboardPriorityReports.Count > 0)
                _keyboardPriorityReports.Dequeue().Completion.TrySetCanceled();
            mousePump = _mousePumpTask;
        }
        if (mousePump is not null)
            await mousePump.ConfigureAwait(false);
        _ = await SendReportAsync(2, new byte[6]).ConfigureAwait(false);
        _ = await SendReportAsync(1, new byte[8]).ConfigureAwait(false);
        _ = await SendReportAsync(4, [0, 0]).ConfigureAwait(false);
        _ = await SendReportAsync(5, [0, 0]).ConfigureAwait(false);
    }

    internal Task<bool> CalibrateAsync(string targetDeviceUdid,
        CancellationToken cancellationToken = default)
    {
        var generation = Volatile.Read(ref _routeGeneration);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Mouse reports are relative. There is no absolute center to
            // calibrate, and sending 0x8001 as a supposed center value is
            // interpreted as -32767 by the HID report map, causing the cursor
            // to fly across the iPhone on every connection.
            return Task.FromResult(IsCurrentRoute(targetDeviceUdid, generation) && IsMouseReady);
        }
        catch (OperationCanceledException) { return Task.FromResult(false); }
    }

    internal async Task<IReadOnlyList<BluetoothClientInfo>>
        GetSubscribedClientInfosAsync()
    {
        string[] clientIds;
        await _targetClientGate.WaitAsync().ConfigureAwait(false);
        try
        {
            clientIds = EnumerateSubscribedClients()
                .Select(client => client.Session.DeviceId.Id)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        finally { _targetClientGate.Release(); }

        // Only clients that subscribed to a HID input report can be
        // controlled. The previous fallback asked connected phones whether
        // *they* host a HID service, which an iPhone never does, and its
        // uncached GATT query opened extra Windows-initiated connections.
        // Phones that are paired but not subscribed are reported through
        // GetPairingDiagnosticsAsync instead.
        var clients = new List<BluetoothClientInfo>(clientIds.Length);
        foreach (var id in clientIds)
        {
            var name = await GetClientNameAsync(id).ConfigureAwait(false);
            var address = string.Empty;
            try
            {
                using var device = await BluetoothLEDevice.FromIdAsync(id);
                if (device is not null)
                    address = device.BluetoothAddress.ToString("X12");
            }
            catch { }
            clients.Add(new BluetoothClientInfo(id, name, address,
                _clientConnectedAt.TryGetValue(id, out var connectedAt)
                    ? connectedAt : DateTimeOffset.Now));
        }
        return clients;
    }

    /// <summary>
    /// Describes how far the iPhone/iPad got: bonded with Windows, connected,
    /// and subscribed to the HID reports. Used by the pairing window so the
    /// user can see why control is not available yet.
    /// </summary>
    internal async Task<BluetoothPairingDiagnostics> GetPairingDiagnosticsAsync()
    {
        string[] subscribed = [];
        if (await _targetClientGate.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false))
        {
            try
            {
                subscribed = EnumerateSubscribedClients()
                    .Select(client => client.Session.DeviceId.Id)
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
            catch (Exception error)
            {
                DiagnosticLogger.ExceptionOnce("bluetooth-diagnostics-subscribers",
                    "bluetooth", "pairing_diagnostics_subscribers_failed", error);
            }
            finally { _targetClientGate.Release(); }
        }

        var phones = new List<BluetoothPhonePairing>();
        var pairedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var phone in await FindPairedPhonesAsync().ConfigureAwait(false))
        {
            pairedIds.Add(phone.Id);
            var seenAt = _phonePairingSeenAt.GetOrAdd(phone.Id, _ => DateTimeOffset.Now);
            phones.Add(new BluetoothPhonePairing(phone.Id, phone.Name, phone.Connected,
                _phonesPairedBeforeAdvertising.ContainsKey(phone.Id),
                subscribed.Contains(phone.Id, StringComparer.OrdinalIgnoreCase), seenAt,
                phone.ClassicOnly));
        }
        // A phone that is no longer bonded will create a fresh bond (and a
        // fresh GATT cache) the next time it pairs.
        foreach (var id in _phonesPairedBeforeAdvertising.Keys)
            if (!pairedIds.Contains(id)) _phonesPairedBeforeAdvertising.TryRemove(id, out _);
        foreach (var id in _phonePairingSeenAt.Keys)
            if (!pairedIds.Contains(id)) _phonePairingSeenAt.TryRemove(id, out _);

        var adapterCapabilities = _adapterCapabilities;
        if (!adapterCapabilities.IsPresent)
        {
            try
            {
                adapterCapabilities = CaptureAdapterCapabilities(
                    await BluetoothAdapter.GetDefaultAsync());
                _adapterCapabilities = adapterCapabilities;
            }
            catch { }
        }

        return new BluetoothPairingDiagnostics(IsAdvertising, _advertisingStartedAt,
            subscribed.Length, phones, adapterCapabilities);
    }

    private static BluetoothAdapterCapabilities CaptureAdapterCapabilities(
        BluetoothAdapter? adapter) => adapter is null
        ? BluetoothAdapterCapabilities.Unknown
        : new BluetoothAdapterCapabilities(
            IsPresent: true,
            IsLowEnergySupported: adapter.IsLowEnergySupported,
            IsPeripheralRoleSupported: adapter.IsPeripheralRoleSupported,
            AreLowEnergySecureConnectionsSupported: adapter.AreLowEnergySecureConnectionsSupported,
            AreClassicSecureConnectionsSupported: adapter.AreClassicSecureConnectionsSupported,
            IsAdvertisementOffloadSupported: adapter.IsAdvertisementOffloadSupported);

    private async Task SnapshotPairedPhonesAsync()
    {
        _phonesPairedBeforeAdvertising.Clear();
        foreach (var phone in await FindPairedPhonesAsync().ConfigureAwait(false))
            _phonesPairedBeforeAdvertising[phone.Id] = 0;
    }

    private static async Task<IReadOnlyList<(string Id, string Name, bool Connected, bool ClassicOnly)>>
        FindPairedPhonesAsync()
    {
        var phones = new List<(string Id, string Name, bool Connected, bool ClassicOnly)>();
        try
        {
            var paired = await DeviceInformation.FindAllAsync(
                BluetoothLEDevice.GetDeviceSelectorFromPairingState(true));
            foreach (var information in paired)
            {
                try
                {
                    using var device = await BluetoothLEDevice.FromIdAsync(information.Id);
                    if (device is null || !LooksLikePhone(device)) continue;
                    phones.Add((device.DeviceId, device.Name ?? information.Name ?? string.Empty,
                        device.ConnectionStatus == BluetoothConnectionStatus.Connected, false));
                }
                catch { }
            }
        }
        catch (Exception error)
        {
            DiagnosticLogger.ExceptionOnce("bluetooth-diagnostics-paired",
                "bluetooth", "paired_phone_enumeration_failed", error);
        }

        // A phone paired from Windows (calls/audio, "Phone Link") only has a
        // Classic bond. iOS then remembers the PC as a computer and never opens
        // the LE HID service, so it must be reported for a clean re-pair too.
        try
        {
            var leNames = new HashSet<string>(phones.Select(phone => phone.Name),
                StringComparer.OrdinalIgnoreCase);
            var classic = await DeviceInformation.FindAllAsync(
                BluetoothDevice.GetDeviceSelectorFromPairingState(true));
            foreach (var information in classic)
            {
                try
                {
                    using var device = await BluetoothDevice.FromIdAsync(information.Id);
                    if (device is null) continue;
                    var name = device.Name ?? information.Name ?? string.Empty;
                    if (leNames.Contains(name) || !LooksLikeClassicPhone(device, name)) continue;
                    phones.Add((device.DeviceId, name,
                        device.ConnectionStatus == BluetoothConnectionStatus.Connected, true));
                }
                catch { }
            }
        }
        catch (Exception error)
        {
            DiagnosticLogger.ExceptionOnce("bluetooth-diagnostics-paired-classic",
                "bluetooth", "classic_phone_enumeration_failed", error);
        }
        return phones;
    }

    private static bool IsClassicDeviceId(string id) =>
        !id.StartsWith("BluetoothLE#", StringComparison.OrdinalIgnoreCase);

    private static bool LooksLikeClassicPhone(BluetoothDevice device, string name) =>
        device.ClassOfDevice?.MajorClass == BluetoothMajorClass.Phone ||
        name.Contains("iPhone", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("iPad", StringComparison.OrdinalIgnoreCase);

    private static bool LooksLikePhone(BluetoothLEDevice device)
    {
        var category = device.Appearance?.Category ?? 0;
        if (category == BluetoothLEAppearanceCategories.HumanInterfaceDevice ||
            category == BluetoothLEAppearanceCategories.Watch ||
            category == BluetoothLEAppearanceCategories.HeartRate)
            return false;
        if (category == BluetoothLEAppearanceCategories.Phone) return true;
        var name = device.Name ?? string.Empty;
        return name.Contains("iPhone", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("iPad", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Removes the Windows-side bonds (BLE and Classic) of the given phones so
    /// the phone can pair again while the HID service is published. Ids may be
    /// LE or Classic device ids.
    /// </summary>
    internal async Task<int> RemoveWindowsPairingsAsync(IReadOnlyCollection<string> deviceIds)
    {
        var removed = 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in deviceIds)
        {
            try
            {
                var information = await DeviceInformation.CreateFromIdAsync(id);
                if (!string.IsNullOrWhiteSpace(information?.Name)) names.Add(information.Name);
                if (information?.Pairing.IsPaired == true)
                {
                    var result = await information.Pairing.UnpairAsync();
                    DiagnosticLogger.Info("bluetooth", "windows_pairing_removed",
                        ("transport", IsClassicDeviceId(id) ? "classic" : "le"),
                        ("client", AppLog.Device(id)),
                        ("status", result.Status.ToString()));
                    if (result.Status is DeviceUnpairingResultStatus.Unpaired or
                        DeviceUnpairingResultStatus.AlreadyUnpaired) removed++;
                }
            }
            catch (Exception error)
            {
                DiagnosticLogger.Exception("bluetooth", "windows_pairing_remove_failed", error,
                    ("transport", IsClassicDeviceId(id) ? "classic" : "le"));
            }
            _phonesPairedBeforeAdvertising.TryRemove(id, out _);
            _phonePairingSeenAt.TryRemove(id, out _);
        }

        // The same phone also has a Classic (BR/EDR) bond that Windows uses
        // for calls/audio; it re-creates the LE bond through key derivation
        // if it is left behind.
        try
        {
            var classic = await DeviceInformation.FindAllAsync(
                BluetoothDevice.GetDeviceSelectorFromPairingState(true));
            foreach (var information in classic)
            {
                if (!names.Contains(information.Name ?? string.Empty)) continue;
                try
                {
                    var result = await information.Pairing.UnpairAsync();
                    DiagnosticLogger.Info("bluetooth", "windows_pairing_removed",
                        ("transport", "classic"), ("client", AppLog.Device(information.Id)),
                        ("status", result.Status.ToString()));
                    if (result.Status == DeviceUnpairingResultStatus.Unpaired) removed++;
                }
                catch (Exception error)
                {
                    DiagnosticLogger.Exception("bluetooth", "windows_pairing_remove_failed",
                        error, ("transport", "classic"));
                }
            }
        }
        catch (Exception error)
        {
            DiagnosticLogger.Exception("bluetooth", "classic_pairing_enumeration_failed", error);
        }
        return removed;
    }

    internal async Task<bool> BindTargetClientAsync(string clientId)
    {
        await _targetClientGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!IsAdvertising || string.IsNullOrWhiteSpace(_targetDeviceUdid))
                return false;
            var clientIds = EnumerateSubscribedClients()
                .Select(client => client.Session.DeviceId.Id).ToArray();
            if (!_clientRoutes.SetBinding(_targetDeviceUdid, clientId, clientIds))
                return false;
            Volatile.Write(ref _targetClientId, clientId);
            AdvanceRouteGeneration();
            return true;
        }
        finally { _targetClientGate.Release(); }
    }

    public Task SendKeyboardAsync(byte modifiers, IReadOnlyCollection<byte> usages)
    {
        if (!IsAdvertising) return Task.CompletedTask;
        var report = new byte[8];
        report[0] = modifiers;
        var index = 2;
        foreach (var usage in usages.Take(6)) report[index++] = usage;
        var completion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_mousePumpSync)
        {
            if (_mousePumpStopping) return Task.CompletedTask;
            _keyboardPriorityReports.Enqueue((1, report, completion));
            if (!_mousePumpRunning)
            {
                _mousePumpRunning = true;
                _mousePumpTask = PumpReportsAsync();
            }
        }
        return completion.Task;
    }

    private Task SendConsumerAsync(ushort usage)
    {
        if (!IsAdvertising) return Task.CompletedTask;
        var report = new[] { (byte)(usage & 0xFF), (byte)(usage >> 8) };
        var completion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_mousePumpSync)
        {
            if (_mousePumpStopping) return Task.CompletedTask;
            _keyboardPriorityReports.Enqueue((4, report, completion));
            if (!_mousePumpRunning)
            {
                _mousePumpRunning = true;
                _mousePumpTask = PumpReportsAsync();
            }
        }
        return completion.Task;
    }

    private Task SendNavigationAsync(ushort controls)
    {
        if (!IsAdvertising) return Task.CompletedTask;
        var report = new[] { (byte)(controls & 0xFF), (byte)(controls >> 8) };
        var completion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_mousePumpSync)
        {
            if (_mousePumpStopping) return Task.CompletedTask;
            _keyboardPriorityReports.Enqueue((5, report, completion));
            if (!_mousePumpRunning)
            {
                _mousePumpRunning = true;
                _mousePumpTask = PumpReportsAsync();
            }
        }
        return completion.Task;
    }

    internal async Task SendIphoneSystemShortcutAsync(byte keyboardUsage)
    {
        Exception? failure = null;
        try
        {
            // Queue both pressed reports before awaiting either notification.
            // iPadOS recognizes Globe/Fn shortcuts only while the keyboard-layout
            // consumer control and keyboard usage overlap.
            var modifierPressed = SendConsumerAsync(GlobeKeyboardLayoutUsage);
            var keyPressed = SendKeyboardAsync(0, [keyboardUsage]);
            await Task.WhenAll(modifierPressed, keyPressed).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            failure = error;
        }

        try
        {
            var keyReleased = SendKeyboardAsync(0, []);
            var modifierReleased = SendConsumerAsync(0);
            await Task.WhenAll(keyReleased, modifierReleased).ConfigureAwait(false);
        }
        catch (Exception error) { failure ??= error; }

        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    internal async Task SendIphoneAppSwitcherAsync()
    {
        await SendNavigationControlAsync(NavigationMenu).ConfigureAwait(false);
        await Task.Delay(AppSwitcherDoublePressInterval).ConfigureAwait(false);
        await SendNavigationControlAsync(NavigationMenu).ConfigureAwait(false);
    }

    private async Task SendNavigationControlAsync(ushort controls)
    {
        Exception? failure = null;
        try { await SendNavigationAsync(controls).ConfigureAwait(false); }
        catch (Exception error) { failure = error; }
        try { await SendNavigationAsync(0).ConfigureAwait(false); }
        catch (Exception error) { failure ??= error; }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private async Task CreateCharacteristicsAsync(GattLocalService service)
    {
        _protocolModeCharacteristic = await CreateCharacteristicAsync(service,
            GattCharacteristicUuids.ProtocolMode,
            GattCharacteristicProperties.Read | GattCharacteristicProperties.Write,
            DefaultProtocolMode);
        _protocolModeCharacteristic.WriteRequested += OnProtocolModeWriteRequested;
        _protocolModeCharacteristic.ReadRequested += (sender, args) =>
            RespondToReadAsync(args, () => GetProtocolModeValue(args), "protocol_mode");
        _wheelResolutionCharacteristic = await CreateFeatureCharacteristicAsync(service);

        var hidInfo = await CreateCharacteristicAsync(service,
            GattCharacteristicUuids.HidInformation,
            GattCharacteristicProperties.Read, HidInformation);
        hidInfo.ReadRequested += (_, args) => RespondToReadAsync(args, () => HidInformation,
            "hid_information");
        _ = hidInfo;
        var reportMap = await CreateCharacteristicAsync(service,
            GattCharacteristicUuids.ReportMap,
            GattCharacteristicProperties.Read, ReportMap);
        reportMap.ReadRequested += (_, args) => RespondToReadAsync(args, () => ReportMap,
            "report_map");
        _ = reportMap;
        var controlPoint = await CreateCharacteristicAsync(service,
            GattCharacteristicUuids.HidControlPoint,
            GattCharacteristicProperties.WriteWithoutResponse, [0x00]);
        controlPoint.WriteRequested += OnControlPointWriteRequested;

        _keyboardReport = await CreateReportCharacteristicAsync(service, 0x01);
        _mouseReport = await CreateReportCharacteristicAsync(service, 0x02);
        _consumerReport = await CreateReportCharacteristicAsync(service, 0x04);
        _navigationReport = await CreateReportCharacteristicAsync(service, 0x05);
        _bootKeyboardInput = await CreateCharacteristicAsync(service,
            BootKeyboardInputUuid,
            GattCharacteristicProperties.Read | GattCharacteristicProperties.Notify,
            [0, 0, 0, 0, 0, 0, 0, 0]);
        _bootMouseInput = await CreateCharacteristicAsync(service,
            BootMouseInputUuid,
            GattCharacteristicProperties.Read | GattCharacteristicProperties.Notify,
            [0, 0, 0]);
        _keyboardReport.ReadRequested += (_, args) => RespondToReadAsync(args,
            () => GetLastReport(1, [0, 0, 0, 0, 0, 0, 0, 0]));
        _consumerReport.ReadRequested += (_, args) => RespondToReadAsync(args,
            () => GetLastReport(4, [0, 0]));
        _navigationReport.ReadRequested += (_, args) => RespondToReadAsync(args,
            () => GetLastReport(5, [0, 0]));
        _mouseReport.ReadRequested += (_, args) => RespondToReadAsync(args,
            () => GetLastReport(2, [0, 0, 0, 0, 0, 0]));
        _bootKeyboardInput.ReadRequested += (_, args) => RespondToReadAsync(args,
            () => GetLastReport(1, [0, 0, 0, 0, 0, 0, 0, 0]));
        _bootMouseInput.ReadRequested += (_, args) => RespondToReadAsync(args,
            () => ToBootMouseReport(GetLastReport(2, [0, 0, 0, 0, 0, 0])));
        _mouseReport.SubscribedClientsChanged += OnSubscribedClientsChanged;
        _keyboardReport.SubscribedClientsChanged += OnSubscribedClientsChanged;
        _consumerReport.SubscribedClientsChanged += OnSubscribedClientsChanged;
        _navigationReport.SubscribedClientsChanged += OnSubscribedClientsChanged;
        _bootMouseInput.SubscribedClientsChanged += OnSubscribedClientsChanged;
        _bootKeyboardInput.SubscribedClientsChanged += OnSubscribedClientsChanged;
    }

    private static async Task<GattLocalCharacteristic> CreateCharacteristicAsync(
        GattLocalService service, Guid uuid, GattCharacteristicProperties properties,
        byte[] value)
    {
        var parameters = new GattLocalCharacteristicParameters
        {
            CharacteristicProperties = properties,
            // Do not set StaticValue on readable characteristics that register
            // ReadRequested handlers: WinRT serves StaticValue directly and
            // bypasses ReadRequested, breaking dynamic ProtocolMode / wheel
            // multiplier reads and hid_gatt_read diagnostics.
            ReadProtectionLevel = properties.HasFlag(GattCharacteristicProperties.Read)
                ? GattProtectionLevel.EncryptionRequired : GattProtectionLevel.Plain,
            WriteProtectionLevel = properties.HasFlag(GattCharacteristicProperties.Write) ||
                properties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse)
                ? GattProtectionLevel.EncryptionRequired : GattProtectionLevel.Plain,
        };
        _ = value;
        var result = await service.CreateCharacteristicAsync(uuid, parameters);
        if (result.Error != BluetoothError.Success || result.Characteristic is null)
            throw new InvalidOperationException($"Could not create HID characteristic {uuid}: {result.Error}");
        return result.Characteristic;
    }

    private static async Task<GattLocalCharacteristic> CreateReportCharacteristicAsync(
        GattLocalService service, byte reportId)
    {
        var characteristic = await CreateCharacteristicAsync(service, ReportUuid,
            GattCharacteristicProperties.Read | GattCharacteristicProperties.Notify,
            reportId == 1 ? [0, 0, 0, 0, 0, 0, 0, 0] :
                reportId is 4 or 5 ? [0, 0] : [0, 0, 0, 0, 0, 0]);
        var descriptor = new GattLocalDescriptorParameters
        {
            StaticValue = CryptographicBuffer.CreateFromByteArray([reportId, 0x01]),
            ReadProtectionLevel = GattProtectionLevel.EncryptionRequired,
            WriteProtectionLevel = GattProtectionLevel.EncryptionRequired,
        };
        var result = await characteristic.CreateDescriptorAsync(ReportReferenceUuid, descriptor);
        if (result.Error != BluetoothError.Success)
            throw new InvalidOperationException($"Could not create HID report descriptor: {result.Error}");
        return characteristic;
    }

    private async Task<bool> SendReportAsync(byte reportId, byte[] report,
        string? expectedTargetDeviceUdid = null, int? expectedGeneration = null)
    {
        GattLocalCharacteristic? characteristic = null;
        GattSubscribedClient? target = null;
        byte[]? payload = null;
        string? routeDeviceUdid = null;
        string? routeClientId = null;
        var routeGeneration = 0;
        await _targetClientGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!IsAdvertising) return false;
            routeDeviceUdid = _targetDeviceUdid;
            if (string.IsNullOrWhiteSpace(routeDeviceUdid)) return false;
            if (expectedTargetDeviceUdid is not null &&
                (!string.Equals(routeDeviceUdid, expectedTargetDeviceUdid,
                    StringComparison.OrdinalIgnoreCase) ||
                 expectedGeneration != Volatile.Read(ref _routeGeneration)))
                return false;
            routeGeneration = Volatile.Read(ref _routeGeneration);
            _lastReports[reportId] = report;
            if (reportId == 2)
            {
                characteristic = SelectTargetCharacteristic(_mouseReport,
                    _bootMouseInput);
                target = FindTargetSubscriber(characteristic);
                if (target is null) return false;
                var state = GetClientState(target.Session.DeviceId.Id);
                if (state.ProtocolMode == 0 &&
                    ReferenceEquals(characteristic, _mouseReport) &&
                    HasTargetSubscriber(_bootMouseInput))
                {
                    characteristic = _bootMouseInput;
                    target = FindTargetSubscriber(characteristic);
                }
                payload = ReferenceEquals(characteristic, _bootMouseInput)
                    ? ToBootMouseReport(report) : report;
            }
            else if (reportId == 1)
            {
                characteristic = SelectTargetCharacteristic(_keyboardReport,
                    _bootKeyboardInput);
                target = FindTargetSubscriber(characteristic);
                if (target is null) return false;
                var state = GetClientState(target.Session.DeviceId.Id);
                if (state.ProtocolMode == 0 && ReferenceEquals(characteristic, _keyboardReport) &&
                    HasTargetSubscriber(_bootKeyboardInput))
                {
                    characteristic = _bootKeyboardInput;
                    target = FindTargetSubscriber(characteristic);
                }
                payload = report;
            }
            else if (reportId == 4)
            {
                characteristic = _consumerReport;
                target = FindTargetSubscriber(characteristic);
                if (target is null) return false;
                payload = report;
            }
            else if (reportId == 5)
            {
                characteristic = _navigationReport;
                target = FindTargetSubscriber(characteristic);
                if (target is null) return false;
                payload = report;
            }
            else return false;
            routeClientId = target!.Session.DeviceId.Id;
        }
        finally
        {
            _targetClientGate.Release();
        }
        return await NotifyReportAsync(reportId, characteristic, payload!, target!,
            routeDeviceUdid!, routeGeneration, routeClientId!,
            reportId == 2 ? MouseNotificationTimeout : NotificationTimeout)
            .ConfigureAwait(false);
    }

    private bool IsCurrentRoute(string targetDeviceUdid, int generation) =>
        Volatile.Read(ref _routeGeneration) == generation &&
        string.Equals(_targetDeviceUdid, targetDeviceUdid,
            StringComparison.OrdinalIgnoreCase) && IsAdvertising;

    private async Task<bool> NotifyReportAsync(byte reportId,
        GattLocalCharacteristic? characteristic,
        byte[] report, GattSubscribedClient targetClient, string expectedDeviceUdid,
        int expectedGeneration, string expectedClientId, TimeSpan timeout)
    {
        if (characteristic is null ||
            !IsCurrentRouteForClient(expectedDeviceUdid, expectedGeneration,
                expectedClientId)) return false;
        NotificationChannel channel;
        var isMouse = reportId == 2;
        lock (_notificationChannelSync)
        {
            channel = isMouse ? _mouseNotificationChannel : _notificationChannel;
            channel.Enter();
        }
        bool CheckNotificationResult(GattClientNotificationResult result)
        {
            if (NotificationSucceeded(result.Status, result.BytesSent, report.Length,
                    result.ProtocolError))
                return true;
            var failure = new IOException(
                $"Bluetooth HID notification failed: status={result.Status}, bytes={result.BytesSent}/{report.Length}, protocol_error={result.ProtocolError}.");
            if (isMouse)
            {
                LogMouseNotificationIssue("mouse_notification_failed",
                    result.Status.ToString(), result.BytesSent, report.Length, result.ProtocolError);
                if (!channel.Cancellation.IsCancellationRequested &&
                    result.Status is GattCommunicationStatus.Unreachable or
                        GattCommunicationStatus.AccessDenied)
                    MarkNotificationFailure(channel, failure);
            }
            else if (!channel.Cancellation.IsCancellationRequested)
            {
                MarkNotificationFailure(channel, failure);
            }
            return false;
        }
        try
        {
            if (!IsCurrentRouteForClient(expectedDeviceUdid, expectedGeneration,
                    expectedClientId)) return false;
            var buffer = CryptographicBuffer.CreateFromByteArray(report);
            bool acquired;
            try
            {
                acquired = isMouse
                    ? await _mouseNotificationTransportGate.WaitAsync(timeout,
                        channel.Cancellation.Token).ConfigureAwait(false)
                    : await channel.Gate.WaitAsync(timeout,
                        channel.Cancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            if (!acquired)
            {
                if (isMouse)
                {
                    LogMouseNotificationIssue("mouse_notification_gate_timeout",
                        "GateTimeout", 0, report.Length, null);
                }
                else
                {
                    MarkNotificationFailure(channel,
                        new TimeoutException("The Bluetooth HID notification gate timed out."));
                }
                return false;
            }
            var gateReleased = false;
            try
            {
                if (!IsCurrentRouteForClient(expectedDeviceUdid, expectedGeneration,
                        expectedClientId)) return false;
                if (isMouse)
                {
                    // Do not cancel the native WinRT mouse notification directly;
                    // retain the single transport slot until the native operation
                    // actually completes so delayed packets never overlap newer ones.
                    var notifyTask = characteristic.NotifyValueAsync(buffer, targetClient).AsTask();
                    if (!await WaitForMouseNotificationAsync(notifyTask, timeout,
                            channel.Cancellation.Token).ConfigureAwait(false))
                    {
                        gateReleased = true;
                        _ = ReleaseMouseNotificationGateAsync(notifyTask);
                        if (!channel.Cancellation.IsCancellationRequested)
                            LogMouseNotificationIssue("mouse_notification_timeout",
                                "Timeout", 0, report.Length, null);
                        return false;
                    }
                    var mouseResult = await notifyTask.ConfigureAwait(false);
                    return CheckNotificationResult(mouseResult);
                }
                using var notificationTimeout = CancellationTokenSource.CreateLinkedTokenSource(
                    channel.Cancellation.Token);
                notificationTimeout.CancelAfter(timeout);
                try
                {
                    var result = await characteristic.NotifyValueAsync(buffer, targetClient)
                        .AsTask(notificationTimeout.Token).ConfigureAwait(false);
                    return CheckNotificationResult(result);
                }
                catch (OperationCanceledException) when (notificationTimeout.IsCancellationRequested)
                {
                    if (!channel.Cancellation.IsCancellationRequested)
                        MarkNotificationFailure(channel, new TimeoutException(
                            "The Bluetooth HID notification timed out."));
                    return false;
                }
            }
            finally
            {
                if (!gateReleased)
                {
                    if (isMouse) _mouseNotificationTransportGate.Release();
                    else channel.Gate.Release();
                }
            }
        }
        catch (Exception error)
        {
            if (!channel.Cancellation.IsCancellationRequested)
                MarkNotificationFailure(channel, error);
            return false;
        }
        finally { channel.Exit(); }
    }

    internal static bool NotificationSucceeded(GattCommunicationStatus status, ushort bytesSent,
        int expectedBytes, byte? protocolError = null) =>
        status == GattCommunicationStatus.Success && protocolError is null &&
        bytesSent == expectedBytes;

    private static async Task<bool> WaitForMouseNotificationAsync(Task notification,
        TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            await notification.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException) when (!notification.IsCompleted) { return false; }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return false; }
    }

    private async Task ReleaseMouseNotificationGateAsync(Task notifyTask)
    {
        try { await notifyTask.ConfigureAwait(false); }
        catch (Exception) { }
        finally
        {
            try { _mouseNotificationTransportGate.Release(); }
            catch (ObjectDisposedException) { }
        }
    }

    private async Task RetryMouseButtonReleaseAsync()
    {
        try
        {
            await Task.Delay(20).ConfigureAwait(false);
            if (!IsConnected || Volatile.Read(ref _transportFailed) != 0) return;
            _ = await SendReportAsync(2, new byte[6]).ConfigureAwait(false);
        }
        catch { }
    }

    private void LogMouseNotificationIssue(string eventName, string status,
        int bytesSent, int expectedBytes, byte? protocolError)
    {
        var now = Stopwatch.GetTimestamp();
        var last = Interlocked.Read(ref _lastMouseNotificationLogTimestamp);
        if (last != 0 && (now - last) * 1000.0 / Stopwatch.Frequency <
                MouseNotificationLogInterval.TotalMilliseconds) return;
        Interlocked.Exchange(ref _lastMouseNotificationLogTimestamp, now);
        DiagnosticLogger.ReverseControlWarning("bluetooth", eventName,
            ("status", status), ("bytes", $"{bytesSent}/{expectedBytes}"),
            ("protocol_error", protocolError));
    }

    private bool IsCurrentRouteForClient(string deviceUdid, int generation,
        string clientId) => IsCurrentRoute(deviceUdid, generation) &&
        string.Equals(Volatile.Read(ref _targetClientId), clientId,
            StringComparison.OrdinalIgnoreCase);

    private void MarkNotificationFailure(NotificationChannel channel,
        Exception error)
    {
        RetireNotificationChannel(channel);
        Interlocked.Exchange(ref _transportFailed, 1);
        SetStatus("Bluetooth HID control disconnected.", error.Message);
    }

    private void AdvanceRouteGeneration()
    {
        Interlocked.Increment(ref _routeGeneration);
        RetireNotificationChannel();
    }

    private void RetireNotificationChannel(NotificationChannel? expected = null)
    {
        NotificationChannel[] retired;
        lock (_notificationChannelSync)
        {
            if (expected is not null && ReferenceEquals(_notificationChannel, expected))
            {
                retired = [_notificationChannel];
                _notificationChannel = new NotificationChannel();
            }
            else if (expected is not null && ReferenceEquals(_mouseNotificationChannel, expected))
            {
                retired = [_mouseNotificationChannel];
                _mouseNotificationChannel = new NotificationChannel();
            }
            else if (expected is not null)
            {
                retired = [expected];
            }
            else
            {
                retired = [_notificationChannel, _mouseNotificationChannel];
                _notificationChannel = new NotificationChannel();
                _mouseNotificationChannel = new NotificationChannel();
            }
        }
        foreach (var channel in retired) channel.Retire();
    }

    private byte[] GetLastReport(byte reportId, byte[] fallback) =>
        _lastReports.TryGetValue(reportId, out var report) ? report : fallback;

    private static byte[] ToBootMouseReport(byte[] report)
    {
        if (report.Length < 5) return [0, 0, 0];
        var x = (short)(report[1] | report[2] << 8);
        var y = (short)(report[3] | report[4] << 8);
        return
        [
            (byte)(report[0] & 0x07),
            unchecked((byte)(sbyte)Math.Clamp(x, sbyte.MinValue, sbyte.MaxValue)),
            unchecked((byte)(sbyte)Math.Clamp(y, sbyte.MinValue, sbyte.MaxValue)),
        ];
    }

    private void StopAndClearProviderState(bool clearProvider = true)
    {
        AdvanceRouteGeneration();
        BeginStopAdvertisingSession();
        if (clearProvider && _provider is not null)
        {
            _provider.AdvertisementStatusChanged -= OnAdvertisementStatusChanged;
            _provider = null;
            _mouseReport = null;
            _keyboardReport = null;
            _consumerReport = null;
            _navigationReport = null;
            _bootMouseInput = null;
            _bootKeyboardInput = null;
            _protocolModeCharacteristic = null;
            _wheelResolutionCharacteristic = null;
        }
        DetachClientSessions();
        _clientStates.Clear();
        _clientRoutes.Clear();
        Volatile.Write(ref _targetClientId, null);
        _targetDeviceUdid = null;
    }

    private async Task<bool> StopAdvertisingSessionAsync()
    {
        var stopped = BeginStopAdvertisingSession();
        if (stopped is null) return true;
        try
        {
            var completed = await Task.WhenAny(stopped.Task,
                Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
            return completed == stopped.Task && await stopped.Task.ConfigureAwait(false);
        }
        finally
        {
            if (ReferenceEquals(_advertisingStopped, stopped))
                _advertisingStopped = null;
        }
    }

    private TaskCompletionSource<bool>? BeginStopAdvertisingSession()
    {
        AdvanceRouteGeneration();
        Interlocked.Exchange(ref _advertisingStopRequested, 1);
        _advertisingStarted?.TrySetResult(false);
        _advertisingStarted = null;
        _advertisingStopped?.TrySetResult(false);
        _advertisingStopped = null;
        _clientConnected?.TrySetResult(false);
        _clientConnected = null;
        _clientRoutes.EndTarget();
        Volatile.Write(ref _targetClientId, null);
        _targetDeviceUdid = null;
        _targetDeviceName = null;
        _preferredClientId = null;
        Interlocked.Exchange(ref _transportFailed, 0);
        _lastReports.Clear();
        if (!IsAdvertising)
        {
            return null;
        }
        var stopped = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _advertisingStopped = stopped;
        try { _provider?.StopAdvertising(); }
        catch
        {
            stopped.TrySetResult(false);
        }
        return stopped;
    }

    private void OnAdvertisementStatusChanged(GattServiceProvider sender,
        GattServiceProviderAdvertisementStatusChangedEventArgs args)
    {
        if (!ReferenceEquals(sender, _provider)) return;
        if (args.Status == GattServiceProviderAdvertisementStatus.Started ||
            args.Status == GattServiceProviderAdvertisementStatus.StartedWithoutAllAdvertisementData)
        {
            if (Volatile.Read(ref _advertisingStopRequested) != 0) return;
            Interlocked.Exchange(ref _transportFailed, 0);
            _advertisingStarted?.TrySetResult(true);
            SetStatus($"Bluetooth HID control is advertising ({args.Status}).", null);
        }
        else if (args.Status is GattServiceProviderAdvertisementStatus.Stopped or
                 GattServiceProviderAdvertisementStatus.Aborted)
        {
            if (Volatile.Read(ref _advertisingStopRequested) != 0)
            {
                _advertisingStopped?.TrySetResult(true);
                return;
            }
            if (Volatile.Read(ref _advertisingStartupInProgress) != 0) return;
            if (IsAdvertising) return;
            Interlocked.Exchange(ref _transportFailed, 1);
            SetStatus("Bluetooth HID control stopped unexpectedly.", args.Error.ToString());
        }
    }

    private void OnSubscribedClientsChanged(GattLocalCharacteristic sender, object args)
    {
        // This handler runs on the WinRT GATT callback thread. Reading
        // SubscribedClients re-entrantly from that thread can fail with
        // RPC_E_CANTCALLOUT_ININPUTSYNCCALL, so the refresh runs on the pool.
        TrackClientRefresh(() => Task.Run(async () =>
        {
            LogSubscriptionSnapshot(sender);
            await RefreshSubscribedClientsAsync(sender).ConfigureAwait(false);
        }));
    }

    private void LogSubscriptionSnapshot(GattLocalCharacteristic sender)
    {
        try
        {
            var clients = sender.SubscribedClients
                .Select(client => AppLog.Device(client.Session.DeviceId.Id))
                .ToArray();
            DiagnosticLogger.Info("bluetooth", "hid_subscription_changed",
                ("report", GetReportName(sender)),
                ("subscribers", clients.Length),
                ("clients", string.Join('|', clients)));
        }
        catch (Exception error)
        {
            DiagnosticLogger.ExceptionOnce("bluetooth-hid-subscription-log",
                "bluetooth", "hid_subscription_log_failed", error);
        }
    }

    private async Task RefreshSubscribedClientsAsync(GattLocalCharacteristic sender)
    {
        await _clientRefreshGate.WaitAsync().ConfigureAwait(false);
        try
        {
            TrackSubscribedClients();
            await RefreshTargetClientAsync().ConfigureAwait(false);
            if (!IsCurrentCharacteristic(sender)) return;
            if (HasTargetInputSubscriber())
                Interlocked.Exchange(ref _transportFailed, 0);
            var connected = IsConnected;
            if (IsMouseConnected) _clientConnected?.TrySetResult(true);
            SetStatus(connected
                    ? $"Selected iPhone/iPad subscribed to the {GetReportName(sender)}."
                    : HasAnySubscriber
                        ? Volatile.Read(ref _targetClientId) is null
                            ? "Multiple Bluetooth clients are connected; waiting for the selected iPhone/iPad."
                            : "The selected Bluetooth client is connected; waiting for its HID mouse report."
                        : "Bluetooth HID control is advertising; waiting for a client.",
                null);
            // Do not probe a freshly subscribed iPhone with synthetic zero
            // notifications: iOS/Windows may still be completing GATT CCCD
            // setup when this callback runs, and a premature notification
            // timeout would poison a healthy connection.
        }
        catch (Exception error)
        {
            SetStatus("Could not identify the selected Bluetooth client.", error.Message);
        }
        finally
        {
            _clientRefreshGate.Release();
        }
    }

    private static bool HasSubscribers(GattLocalCharacteristic? characteristic)
    {
        try
        {
            return characteristic?.SubscribedClients?.Count > 0;
        }
        catch (Exception)
        {
            // WinRT can reject a synchronous SubscribedClients call while its
            // Bluetooth service is processing a callback (RPC_E_CANTCALLOUT_ININPUTSYNCCALL).
            // Treat the snapshot as unavailable; never let it escape through a
            // WPF property getter and destabilize the dispatcher.
            return false;
        }
    }

    private bool IsCurrentCharacteristic(GattLocalCharacteristic characteristic) =>
        ReferenceEquals(characteristic, _mouseReport) ||
        ReferenceEquals(characteristic, _keyboardReport) ||
        ReferenceEquals(characteristic, _consumerReport) ||
        ReferenceEquals(characteristic, _navigationReport) ||
        ReferenceEquals(characteristic, _bootMouseInput) ||
        ReferenceEquals(characteristic, _bootKeyboardInput);

    private bool HasTargetSubscriber(GattLocalCharacteristic? characteristic) =>
        FindTargetSubscriber(characteristic) is not null;

    private bool HasTargetInputSubscriber() => HasTargetSubscriber(_mouseReport) ||
        HasTargetSubscriber(_keyboardReport) || HasTargetSubscriber(_bootMouseInput) ||
        HasTargetSubscriber(_bootKeyboardInput) || HasTargetSubscriber(_consumerReport) ||
        HasTargetSubscriber(_navigationReport);

    private GattSubscribedClient? FindTargetSubscriber(
        GattLocalCharacteristic? characteristic)
    {
        var targetClientId = Volatile.Read(ref _targetClientId);
        if (characteristic is null || string.IsNullOrWhiteSpace(targetClientId))
            return null;
        try
        {
            return characteristic.SubscribedClients.FirstOrDefault(client =>
                string.Equals(client.Session.DeviceId.Id, targetClientId,
                    StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private GattLocalCharacteristic? SelectTargetCharacteristic(
        GattLocalCharacteristic? reportCharacteristic,
        GattLocalCharacteristic? bootCharacteristic)
    {
        // The report and boot characteristics each have their own
        // GattSubscribedClient object. Select the characteristic first, then
        // pass that characteristic's client to NotifyValueAsync; passing a
        // client obtained from another characteristic can fail on Windows.
        if (FindTargetSubscriber(reportCharacteristic) is not null)
            return reportCharacteristic;
        if (FindTargetSubscriber(bootCharacteristic) is not null)
            return bootCharacteristic;
        return null;
    }

    private async Task RefreshTargetClientAsync()
    {
        string? targetName;
        int generation;
        string[] clientIds;
        await _targetClientGate.WaitAsync().ConfigureAwait(false);
        try
        {
            generation = Volatile.Read(ref _routeGeneration);
            targetName = _targetDeviceName;
            clientIds = EnumerateSubscribedClients()
                .Select(client => client.Session.DeviceId.Id)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        finally
        {
            _targetClientGate.Release();
        }

        var clients = new List<(string Id, string Name)>(clientIds.Length);
        foreach (var clientId in clientIds)
            clients.Add((clientId, await GetClientNameAsync(clientId).ConfigureAwait(false)));

        await _targetClientGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (generation != Volatile.Read(ref _routeGeneration)) return;
            var refreshedClientId = _clientRoutes.Refresh(clients, targetName, _preferredClientId);
            if (!string.Equals(refreshedClientId, _targetClientId,
                    StringComparison.OrdinalIgnoreCase))
            {
                AdvanceRouteGeneration();
                Volatile.Write(ref _targetClientId, refreshedClientId);
            }
        }
        finally
        {
            _targetClientGate.Release();
        }
    }

    private async Task BeginTargetRouteAsync(string targetDeviceUdid,
        string? targetDeviceName = null,
        bool clearPreviousBinding = false,
        string? preferredClientId = null)
    {
        await _targetClientGate.WaitAsync().ConfigureAwait(false);
        try
        {
            AdvanceRouteGeneration();
            var clientIds = EnumerateSubscribedClients()
                .Select(client => client.Session.DeviceId.Id)
                .ToArray();
            _clientRoutes.BeginTarget(targetDeviceUdid, clientIds, clearPreviousBinding);
            _targetDeviceUdid = targetDeviceUdid;
            _targetDeviceName = targetDeviceName;
            _preferredClientId = preferredClientId;
            Volatile.Write(ref _targetClientId,
                _clientRoutes.Refresh(clientIds.Select(id => (id, string.Empty)),
                    targetDeviceName, preferredClientId));
        }
        finally
        {
            _targetClientGate.Release();
        }
    }

    private static async Task<string> GetClientNameAsync(string clientId)
    {
        try
        {
            using var device = await BluetoothLEDevice.FromIdAsync(clientId);
            if (!string.IsNullOrWhiteSpace(device?.Name)) return device.Name;
        }
        catch { }
        try
        {
            var information = await DeviceInformation.CreateFromIdAsync(clientId);
            return information?.Name ?? string.Empty;
        }
        catch { return string.Empty; }
    }

    private IEnumerable<GattSubscribedClient> EnumerateSubscribedClients()
    {
        foreach (var characteristic in new[]
                 { _mouseReport, _keyboardReport, _consumerReport,
                   _navigationReport,
                   _bootMouseInput, _bootKeyboardInput })
        {
            if (characteristic is null) continue;
            foreach (var client in characteristic.SubscribedClients)
                yield return client;
        }
    }

    private void TrackSubscribedClients()
    {
        foreach (var client in EnumerateSubscribedClients())
        {
            var id = client.Session.DeviceId.Id;
            if (string.IsNullOrWhiteSpace(id)) continue;
            _ = GetClientState(id);
            if (_clientSessions.TryGetValue(id, out var existing) &&
                ReferenceEquals(existing, client.Session))
                continue;
            if (existing is not null)
            {
                existing.SessionStatusChanged -= OnGattSessionStatusChanged;
                _clientSessions.TryRemove(id, out _);
            }
            _clientSessions[id] = client.Session;
            _clientConnectedAt[id] = DateTimeOffset.Now;
            client.Session.SessionStatusChanged += OnGattSessionStatusChanged;
        }
    }

    private void OnGattSessionStatusChanged(GattSession sender,
        GattSessionStatusChangedEventArgs args)
    {
        if (Volatile.Read(ref _disposed) != 0 ||
            args.Status != GattSessionStatus.Closed) return;
        DiagnosticLogger.Info("bluetooth", "hid_session_closed",
            ("client", AppLog.Device(sender.DeviceId?.Id)), ("error", args.Error));
        TrackClientRefresh(() => Task.Run(RefreshClosedSessionAsync));
    }

    private void TrackClientRefresh(Func<Task> factory)
    {
        lock (_clientRefreshTrackingSync)
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;
            var task = factory();
            if (task.IsCompleted)
                return;
            _clientRefreshTasks.TryAdd(task, 0);
            _ = task.ContinueWith(completed =>
            {
                lock (_clientRefreshTrackingSync)
                    _clientRefreshTasks.TryRemove(completed, out _);
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private async Task DrainClientRefreshesAsync()
    {
        while (!_clientRefreshTasks.IsEmpty)
            await Task.WhenAll(_clientRefreshTasks.Keys.ToArray()).ConfigureAwait(false);
    }

    private async Task RefreshClosedSessionAsync()
    {
        await _clientRefreshGate.WaitAsync().ConfigureAwait(false);
        try
        {
            foreach (var pair in _clientSessions.ToArray())
            {
                if (pair.Value.SessionStatus == GattSessionStatus.Closed &&
                    _clientSessions.TryRemove(pair.Key, out var removed))
                {
                    _clientConnectedAt.TryRemove(pair.Key, out _);
                    removed.SessionStatusChanged -= OnGattSessionStatusChanged;
                }
            }
            TrackSubscribedClients();
            await RefreshTargetClientAsync().ConfigureAwait(false);
            if (Volatile.Read(ref _disposed) == 0)
            {
                SetStatus(IsConnected
                        ? "A selected Bluetooth HID client is connected."
                        : HasAnySubscriber
                            ? "Bluetooth clients are connected; waiting for the selected iPhone/iPad."
                            : "Bluetooth HID control is advertising; waiting for a client.",
                    null);
                if (!IsConnected) _clientConnected?.TrySetResult(false);
            }
        }
        catch (Exception error)
        {
            SetStatus("Could not refresh Bluetooth clients after disconnect.", error.Message);
        }
        finally
        {
            _clientRefreshGate.Release();
        }
    }

    private void DetachClientSessions()
    {
        foreach (var session in _clientSessions.Values)
            session.SessionStatusChanged -= OnGattSessionStatusChanged;
        _clientSessions.Clear();
        _clientConnectedAt.Clear();
    }

    private ClientState GetClientState(string clientId) =>
        _clientStates.GetOrAdd(clientId, static _ => new ClientState());

    private ClientState? GetTargetClientState()
    {
        var targetId = Volatile.Read(ref _targetClientId);
        return string.IsNullOrWhiteSpace(targetId) ? null :
            _clientStates.TryGetValue(targetId, out var state) ? state : null;
    }

    private byte[] GetProtocolModeValue(GattReadRequestedEventArgs args)
    {
        var id = args.Session?.DeviceId?.Id;
        return string.IsNullOrWhiteSpace(id)
            ? DefaultProtocolMode.ToArray()
            : [GetClientState(id).ProtocolMode];
    }

    private string GetReportName(GattLocalCharacteristic characteristic) =>
        ReferenceEquals(characteristic, _mouseReport) ? "HID mouse report" :
        ReferenceEquals(characteristic, _bootMouseInput) ? "HID boot mouse report" :
        ReferenceEquals(characteristic, _bootKeyboardInput) ? "HID boot keyboard report" :
        ReferenceEquals(characteristic, _consumerReport) ? "HID consumer-control report" :
        ReferenceEquals(characteristic, _navigationReport) ? "HID navigation-control report" :
        "HID keyboard report";

    private void OnProtocolModeWriteRequested(GattLocalCharacteristic sender,
        GattWriteRequestedEventArgs args) => _ = RunGattCallbackAsync(
        () => args.GetDeferral(), async () =>
        {
            var request = await args.GetRequestAsync();
            if (request is not null)
            {
                using var reader = DataReader.FromBuffer(request.Value);
                if (request.Value.Length > 0)
                {
                    var mode = reader.ReadByte();
                    if (mode is 0x00 or 0x01)
                    {
                        var id = args.Session?.DeviceId?.Id;
                        if (!string.IsNullOrWhiteSpace(id))
                            GetClientState(id).ProtocolMode = mode;
                    }
                }
                request.Respond();
            }
        }, "protocol_mode_write");

    private void OnWheelResolutionWriteRequested(GattLocalCharacteristic sender,
        GattWriteRequestedEventArgs args) => _ = RunGattCallbackAsync(
        () => args.GetDeferral(), async () =>
        {
            var request = await args.GetRequestAsync();
            if (request is not null)
            {
                using var reader = DataReader.FromBuffer(request.Value);
                if (request.Value.Length > 0)
                {
                    var multiplier = (byte)Math.Clamp((int)reader.ReadByte(), 1, 10);
                    var id = args.Session?.DeviceId?.Id;
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        GetClientState(id).WheelResolutionMultiplier = multiplier;
                        if (string.Equals(id, Volatile.Read(ref _targetClientId),
                                StringComparison.OrdinalIgnoreCase))
                            SetStatus($"HID wheel resolution multiplier set to {multiplier}.", null);
                    }
                }
                request.Respond();
            }
        }, "wheel_resolution_write");

    private async Task<GattLocalCharacteristic> CreateFeatureCharacteristicAsync(
        GattLocalService service)
    {
        var characteristic = await CreateCharacteristicAsync(service, ReportUuid,
            GattCharacteristicProperties.Read | GattCharacteristicProperties.Write |
                GattCharacteristicProperties.WriteWithoutResponse,
            [1]);
        var descriptor = new GattLocalDescriptorParameters
        {
            StaticValue = CryptographicBuffer.CreateFromByteArray([3, 0x02]),
            ReadProtectionLevel = GattProtectionLevel.EncryptionRequired,
            WriteProtectionLevel = GattProtectionLevel.EncryptionRequired,
        };
        var result = await characteristic.CreateDescriptorAsync(ReportReferenceUuid, descriptor);
        if (result.Error != BluetoothError.Success)
            throw new InvalidOperationException($"Could not create HID wheel feature descriptor: {result.Error}");
        characteristic.ReadRequested += (_, args) => RespondToReadAsync(args,
            () => GetWheelResolutionValue(args));
        characteristic.WriteRequested += OnWheelResolutionWriteRequested;
        return characteristic;
    }

    private byte[] GetWheelResolutionValue(GattReadRequestedEventArgs args)
    {
        var id = args.Session?.DeviceId?.Id;
        return string.IsNullOrWhiteSpace(id) ? [1] :
            [GetClientState(id).WheelResolutionMultiplier];
    }

    private static void OnControlPointWriteRequested(GattLocalCharacteristic sender,
        GattWriteRequestedEventArgs args) => _ = RunGattCallbackAsync(
        () => args.GetDeferral(), async () =>
        {
            var request = await args.GetRequestAsync();
            request?.Respond();
        }, "control_point_write");

    private static void RespondToReadAsync(GattReadRequestedEventArgs args,
        Func<byte[]> valueFactory, string characteristic = "report") => _ = RunGattCallbackAsync(
        () => args.GetDeferral(), async () =>
        {
            var client = AppLog.Device(args.Session?.DeviceId?.Id);
            if (LoggedGattReads.TryAdd($"{client}|{characteristic}", 0))
                DiagnosticLogger.Info("bluetooth", "hid_gatt_read",
                    ("characteristic", characteristic), ("client", client));
            var request = await args.GetRequestAsync();
            request?.RespondWithValue(CryptographicBuffer.CreateFromByteArray(valueFactory()));
        }, "characteristic_read");

    private static async Task RunGattCallbackAsync(Func<Deferral> getDeferral,
        Func<Task> callback, string operation)
    {
        Deferral? deferral = null;
        try
        {
            deferral = getDeferral();
            await callback().ConfigureAwait(false);
        }
        catch (Exception error)
        {
            LogGattCallbackFailure(operation, error);
        }
        finally
        {
            if (deferral is not null)
            {
                try { deferral.Complete(); }
                catch (Exception error)
                {
                    LogGattCallbackFailure(operation + "_complete", error);
                }
            }
        }
    }

    private static void LogGattCallbackFailure(string operation, Exception error) =>
        DiagnosticLogger.ExceptionOnce(
            $"bluetooth-hid-gatt-{operation}-{error.GetType().FullName}",
            "bluetooth", "gatt_callback_failed", error,
            ("operation", operation));

    private void SetStatus(string status, string? error)
    {
        Status = status;
        Error = error;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    public async ValueTask DisposeAsync()
    {
        lock (_clientRefreshTrackingSync)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            Volatile.Write(ref _disposed, 1);
        }
        await StopAsync().ConfigureAwait(false);
        await DrainClientRefreshesAsync().ConfigureAwait(false);
        await _gate.WaitAsync().ConfigureAwait(false);
        try { StopAndClearProviderState(); }
        finally { _gate.Release(); }
        RetireNotificationChannel();
        _mouseNotificationTransportGate.Dispose();
        _clientRefreshGate.Dispose();
        _targetClientGate.Dispose();
        _gate.Dispose();
    }

    private sealed class ClientState
    {
        public byte ProtocolMode = 0x01;
        public byte WheelResolutionMultiplier = 1;
    }

    private sealed class NotificationChannel
    {
        internal SemaphoreSlim Gate { get; } = new(1, 1);
        internal CancellationTokenSource Cancellation { get; } = new();
        private int _active;
        private int _retired;
        private int _disposed;

        internal void Enter() => Interlocked.Increment(ref _active);

        internal void Exit()
        {
            if (Interlocked.Decrement(ref _active) == 0)
                DisposeWhenIdle();
        }

        internal void Retire()
        {
            if (Interlocked.Exchange(ref _retired, 1) == 0)
            {
                try { Cancellation.Cancel(); }
                catch (Exception) { }
            }
            DisposeWhenIdle();
        }

        private void DisposeWhenIdle()
        {
            if (Volatile.Read(ref _retired) == 0 ||
                Volatile.Read(ref _active) != 0 ||
                Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            Gate.Dispose();
            Cancellation.Dispose();
        }
    }
}
