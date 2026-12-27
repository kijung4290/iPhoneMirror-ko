namespace IPhoneMirror.App.Services;

/// <summary>
/// Capability snapshot of the default Windows Bluetooth adapter used for BLE HID.
/// Dual-mode adapters without Classic Secure Connections (CTKD) cannot derive a
/// BLE bond from a Classic (BR/EDR) pairing, so iOS stays stuck on Classic audio.
/// </summary>
internal sealed record BluetoothAdapterCapabilities(bool IsPresent,
    bool IsLowEnergySupported, bool IsPeripheralRoleSupported,
    bool AreLowEnergySecureConnectionsSupported,
    bool AreClassicSecureConnectionsSupported,
    bool IsAdvertisementOffloadSupported)
{
    internal static BluetoothAdapterCapabilities Unknown { get; } =
        new(false, false, false, false, true, false);
}

/// <summary>
/// An iPhone/iPad that Windows has a Bluetooth bond with. <see cref="IsClassicOnly"/>
/// marks a call/audio (BR/EDR) bond without any LE bond: the phone then treats the
/// PC as an already-paired computer and never connects to the HID service.
/// </summary>
internal sealed record BluetoothPhonePairing(string Id, string Name, bool IsConnected,
    bool PairedBeforeAdvertising, bool IsHidSubscribed, DateTimeOffset FirstSeenAt,
    bool IsClassicOnly = false);

/// <summary>Snapshot of the Bluetooth HID pairing progress.</summary>
internal sealed record BluetoothPairingDiagnostics(bool IsAdvertising,
    DateTimeOffset? AdvertisingStartedAt, int SubscribedClientCount,
    IReadOnlyList<BluetoothPhonePairing> PairedPhones,
    BluetoothAdapterCapabilities? Adapter = null)
{
    internal static BluetoothPairingDiagnostics Empty { get; } =
        new(false, null, 0, [], BluetoothAdapterCapabilities.Unknown);

    internal bool HasLimitedClassicSecureConnections =>
        Adapter is { IsPresent: true, AreClassicSecureConnectionsSupported: false };

    /// <summary>
    /// A phone is bonded with Windows but has not subscribed to the HID
    /// reports, and either the bond predates the HID service or enough time
    /// has passed that it will not subscribe by itself.
    /// </summary>
    internal IReadOnlyList<BluetoothPhonePairing> StalePairings(TimeSpan grace) =>
        SubscribedClientCount > 0 ? [] : PairedPhones.Where(phone => !phone.IsHidSubscribed &&
            (phone.PairedBeforeAdvertising ||
             DateTimeOffset.Now - phone.FirstSeenAt > grace)).ToArray();
}
