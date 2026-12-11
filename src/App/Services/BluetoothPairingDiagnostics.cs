namespace IPhoneMirror.App.Services;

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
    IReadOnlyList<BluetoothPhonePairing> PairedPhones)
{
    internal static BluetoothPairingDiagnostics Empty { get; } =
        new(false, null, 0, []);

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
