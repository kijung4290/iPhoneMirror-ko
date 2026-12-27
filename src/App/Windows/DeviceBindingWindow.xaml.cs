using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using IPhoneMirror.App.Models;
using IPhoneMirror.App.Services;
using IPhoneMirror.App.ViewModels;

namespace IPhoneMirror.App.Windows;

public sealed class ProfileListItem : INotifyPropertyChanged
{
    internal ProfileListItem(DeviceBindingProfile profile) => Profile = profile;
    internal DeviceBindingProfile Profile { get; private set; }
    public Guid Id => Profile.Id;
    public string DisplayName => Profile.DisplayName;
    public string DeviceName => FirstMeaningful(Profile.WiredIdentity?.DeviceName,
        Profile.AirPlayIdentity?.DeviceName, Profile.BluetoothIdentity?.DeviceName,
        Profile.DisplayName);
    public string ModelName => FirstMeaningful((Profile.WiredIdentity?.Fingerprint ??
        Profile.AirPlayIdentity?.Fingerprint ?? Profile.DeviceFingerprint)?.ProductName,
        (Profile.WiredIdentity?.Fingerprint ?? Profile.AirPlayIdentity?.Fingerprint ??
        Profile.DeviceFingerprint)?.ProductType, "모델 정보 확인 대기 중");
    internal void Update(DeviceBindingProfile profile) { Profile = profile; PropertyChanged?.Invoke(this, new(null)); }
    public event PropertyChangedEventHandler? PropertyChanged;
    private static string FirstMeaningful(params string?[] values) => values.FirstOrDefault(value =>
        !string.IsNullOrWhiteSpace(value))?.Trim() ?? "이름 없는 기기";
}

public partial class DeviceBindingWindow : Wpf.Ui.Controls.FluentWindow, INotifyPropertyChanged
{
    private readonly MainViewModel _viewModel;
    private readonly DeviceBindingManager _manager = DeviceBindingManager.Shared;
    private readonly ObservableCollection<DeviceViewModel> _sourceDevices;
    private ProfileListItem? _selectedProfile;
    private DeviceViewModel? _selectedWiredDevice;
    private DeviceViewModel? _selectedAirPlayDevice;
    private BluetoothClientInfo? _selectedBluetoothClient;
    private bool _bluetoothConnecting;

    public ObservableCollection<ProfileListItem> Profiles { get; } = [];
    public ObservableCollection<BluetoothClientInfo> BluetoothClients { get; } = [];
    public IReadOnlyList<DeviceViewModel> WiredDevices => _sourceDevices.Where(device =>
        !device.IsWireless && !device.IsMediaCast).ToArray();
    public IReadOnlyList<DeviceViewModel> AirPlayDevices => _sourceDevices.Where(device =>
        device.IsWireless && !device.IsMediaCast).ToArray();
    public ProfileListItem? SelectedProfile { get => _selectedProfile; set { _selectedProfile = value; SynchronizeSelectedDevices(); NotifyAll(); } }
    public DeviceViewModel? SelectedWiredDevice { get => _selectedWiredDevice; set { _selectedWiredDevice = value; Notify(nameof(CanBindWired)); } }
    public DeviceViewModel? SelectedAirPlayDevice { get => _selectedAirPlayDevice; set { _selectedAirPlayDevice = value; Notify(nameof(CanBindAirPlay)); } }
    public BluetoothClientInfo? SelectedBluetoothClient { get => _selectedBluetoothClient; set { _selectedBluetoothClient = value; Notify(nameof(CanBindBluetooth)); } }
    private DeviceBindingProfile? Profile => SelectedProfile?.Profile;
    public string ProfileTitle => Profile?.DisplayName ?? "기기 프로필 선택";
    public string WiredStatus => Profile?.WiredIdentity is null ? "바인딩 안 됨" : IsWiredConnected ? "바인딩됨 · 연결됨" : "바인딩됨 · 현재 사용 불가";
    public string WiredIdentity => Profile?.WiredIdentity?.Udid ?? "";
    public string AirPlayStatus => Profile?.AirPlayIdentity is null ? "바인딩 안 됨" : IsAirPlayCurrent ? "바인딩됨 · 미러링 중" : "바인딩됨 · 현재 사용 불가";
    public string AirPlayIdentity => Profile?.AirPlayIdentity?.StableId ?? "";
    public string BluetoothStatus => Profile?.BluetoothIdentity is null ? "바인딩 안 됨" : BluetoothClients.Any(client => string.Equals(client.Id, Profile.BluetoothIdentity.StableId, StringComparison.OrdinalIgnoreCase)) ? "바인딩됨 · 연결됨" : "바인딩됨 · 연결 끊김";
    public string BluetoothIdentity => Profile?.BluetoothIdentity?.StableId ?? "";
    public bool HasWiredBinding => Profile?.WiredIdentity is not null;
    public bool HasAirPlayBinding => Profile?.AirPlayIdentity is not null;
    public bool HasBluetoothBinding => Profile?.BluetoothIdentity is not null;
    public bool CanEditWired => Profile is not null && !HasWiredBinding;
    public bool CanEditAirPlay => Profile is not null && !HasAirPlayBinding;
    public bool CanBindWired => CanEditWired && SelectedWiredDevice is not null;
    public bool CanBindAirPlay => CanEditAirPlay && SelectedAirPlayDevice is not null;
    public bool CanBindBluetooth => Profile is not null && SelectedBluetoothClient is not null;
    public bool CanConnectBluetooth => Profile is not null && !_bluetoothConnecting;
    public string BluetoothConnectButtonText => _bluetoothConnecting ? "블루투스 준비 중..." : "기기 연결";
    public string PcBluetoothNameText => $"이 PC의 블루투스 표시 이름: {Environment.MachineName}";
    private bool IsWiredConnected => Profile?.WiredIdentity is { } wired && WiredDevices.Any(device => DeviceViewModel.UdidEquals(device.Udid, wired.Udid));
    private bool IsAirPlayCurrent => Profile?.AirPlayIdentity is { } airPlay && AirPlayDevices.Any(device => DeviceViewModel.UdidEquals(device.Udid, airPlay.StableId));

    internal DeviceBindingWindow(Window owner, ObservableCollection<DeviceViewModel> devices, MainViewModel viewModel)
    {
        Owner = owner; _sourceDevices = devices; _viewModel = viewModel;
        _sourceDevices.CollectionChanged += OnDevicesChanged;
        Closed += (_, _) => _sourceDevices.CollectionChanged -= OnDevicesChanged;
        CreateProfilesForConnectedUsbDevices();
        SynchronizeProfiles();
        DataContext = this; InitializeComponent();
        _ = RefreshBluetoothClientsAsync();
    }

    private void AddAirPlayProfileClick(object sender, RoutedEventArgs e)
    {
        var device = AirPlayDeviceSelectionWindow.Show(this, AirPlayDevices);
        if (device is not null) CreateProfile(device);
    }

    private void CreateProfile(DeviceViewModel device)
    {
        var result = _manager.CreateProfileFromIdentity(device.DisplayName,
            device.IsWireless ? DeviceIdentityType.AirPlay : DeviceIdentityType.Wired,
            device.Udid, GetFingerprint(device));
        if (!result.Success || result.Profile is null)
        {
            MessageBox.Show(this, result.Error ?? "기기 프로필을 생성할 수 없습니다.", "기기 바인더",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        SynchronizeProfiles();
        SelectedProfile = Profiles.FirstOrDefault(item => item.Id == result.Profile.Id);
    }

    private void RenameProfileClick(object sender, RoutedEventArgs e)
    {
        SelectProfileFromMenu(sender);
        if (Profile is null) return;
        var name = Microsoft.VisualBasic.Interaction.InputBox("기기 프로필 이름을 입력하세요", "기기 이름 변경", Profile.DisplayName);
        if (_manager.RenameProfile(Profile.Id, name)) SynchronizeProfiles();
    }

    private void DeleteProfileClick(object sender, RoutedEventArgs e)
    {
        SelectProfileFromMenu(sender);
        if (Profile is null || MessageBox.Show(this, "이 기기 프로필을 삭제하면 바인딩된 USB, AirPlay 및 Bluetooth 식별 정보가 모두 해제됩니다. 계속할까요?", "기기 프로필 삭제", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        if (_manager.DeleteProfile(Profile.Id)) { SynchronizeProfiles(); SelectedProfile = Profiles.FirstOrDefault(); }
    }

    private void BindWiredClick(object sender, RoutedEventArgs e) => BindCurrent(DeviceIdentityType.Wired, SelectedWiredDevice);
    private void BindAirPlayClick(object sender, RoutedEventArgs e) => BindCurrent(DeviceIdentityType.AirPlay, SelectedAirPlayDevice);
    private void BindCurrent(DeviceIdentityType type, DeviceViewModel? device)
    {
        if (Profile is null || device is null) return;
        var result = _manager.Bind(Profile.Id, type, device.Udid, device.DisplayName, GetFingerprint(device));
        if (!result.Success && result.Compatibility is DeviceBindingCompatibility.Compatible or DeviceBindingCompatibility.Unknown &&
            MessageBox.Show(this, result.Error + "\n\n같은 실제 기기가 맞나요?", "기기 바인딩 확인", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            result = _manager.Bind(Profile.Id, type, device.Udid, device.DisplayName, GetFingerprint(device), true);
        if (result.Success) SynchronizeProfiles();
    }

    private async void ConnectBluetoothClick(object sender, RoutedEventArgs e)
    {
        if (Profile is null)
        {
            MessageBox.Show(this, "먼저 왼쪽 목록에서 기기 프로필을 선택하거나, USB 또는 AirPlay로 아이폰을 연결하세요.", "Bluetooth 연결",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var profileId = Profile.Id;
        var profileName = Profile.DisplayName;
        var target = IsAirPlayCurrent && !IsWiredConnected
            ? Profile.AirPlayIdentity?.StableId
            : Profile.WiredIdentity?.Udid ?? Profile.AirPlayIdentity?.StableId;
        if (string.IsNullOrWhiteSpace(target))
        {
            MessageBox.Show(this, "먼저 이 프로필에 USB 또는 AirPlay 기기를 바인딩하세요.", "Bluetooth 연결",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _bluetoothConnecting = true;
        Notify(nameof(CanConnectBluetooth));
        Notify(nameof(BluetoothConnectButtonText));
        var started = false;
        try
        {
            started = await _viewModel.StartBluetoothPeripheralForConfigurationAsync(target);
            if (!started)
            {
                var detail = string.IsNullOrWhiteSpace(_viewModel.BluetoothPeripheralStatus)
                    ? string.Empty
                    : $"\n\n세부 상태: {_viewModel.BluetoothPeripheralStatus}";
                MessageBox.Show(this, $"Bluetooth HID 연결을 시작할 수 없습니다. PC의 Bluetooth가 켜져 있는지 확인하세요.{detail}", "Bluetooth 연결",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var clientId = BluetoothConnectionWindow.Show(this, profileName, Environment.MachineName,
                _viewModel.GetReverseBluetoothClientsAsync, _viewModel.UnbindBluetoothControlBinding,
                _viewModel.GetBluetoothPairingDiagnosticsAsync,
                _viewModel.RemoveBluetoothWindowsPairingsAsync);
            if (!string.IsNullOrWhiteSpace(clientId))
            {
                var subscribedClients = await _viewModel.GetReverseBluetoothClientsAsync();
                var matchedClient = subscribedClients.FirstOrDefault(client =>
                    string.Equals(client.Id, clientId, StringComparison.OrdinalIgnoreCase));
                var clientName = string.IsNullOrWhiteSpace(matchedClient?.Name)
                    ? clientId
                    : matchedClient!.Name;
                var result = _manager.Bind(profileId, DeviceIdentityType.Bluetooth, clientId,
                    clientName, null, userConfirmed: true);
                if (result.Success)
                {
                    SynchronizeProfiles();
                }
                else
                {
                    MessageBox.Show(this, result.Error ?? "Bluetooth 기기 바인딩을 저장할 수 없습니다.", "Bluetooth 연결",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }
        catch (Exception error)
        {
            MessageBox.Show(this, $"Bluetooth 연결 중 오류가 발생했습니다: {error.Message}", "Bluetooth 연결",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            if (started)
                await _viewModel.StopBluetoothPeripheralConfigurationAsync();
            _bluetoothConnecting = false;
            await RefreshBluetoothClientsAsync();
        }
    }
    private void UnbindWiredClick(object sender, RoutedEventArgs e) => Unbind(DeviceIdentityType.Wired);
    private void UnbindAirPlayClick(object sender, RoutedEventArgs e) => Unbind(DeviceIdentityType.AirPlay);
    private void UnbindBluetoothClick(object sender, RoutedEventArgs e) => Unbind(DeviceIdentityType.Bluetooth);
    private void Unbind(DeviceIdentityType type) { if (Profile is not null && _manager.Unbind(Profile.Id, type)) SynchronizeProfiles(); }
    private async Task RefreshBluetoothClientsAsync()
    {
        BluetoothClients.Clear();
        foreach (var client in await _viewModel.GetReverseBluetoothClientsAsync()) BluetoothClients.Add(client);
        SynchronizeSelectedDevices();
        NotifyAll();
    }

    private void CreateProfilesForConnectedUsbDevices()
    {
        foreach (var device in WiredDevices)
        {
            if (_manager.FindByIdentity(DeviceIdentityType.Wired, device.Udid) is null)
                _manager.CreateProfileFromIdentity(device.DisplayName, DeviceIdentityType.Wired, device.Udid, GetFingerprint(device));
        }
    }

    private void SynchronizeProfiles()
    {
        var profiles = _manager.Profiles;
        foreach (var item in Profiles.ToArray())
        {
            var profile = profiles.FirstOrDefault(candidate => candidate.Id == item.Id);
            if (profile is null) Profiles.Remove(item); else item.Update(profile);
        }
        foreach (var profile in profiles.Where(profile => Profiles.All(item => item.Id != profile.Id))) Profiles.Add(new ProfileListItem(profile));
        if (_selectedProfile is null || !Profiles.Contains(_selectedProfile))
        {
            _selectedProfile = Profiles.FirstOrDefault();
            SynchronizeSelectedDevices();
            Notify(nameof(SelectedProfile));
        }
        NotifyAll();
    }

    private void SynchronizeSelectedDevices()
    {
        _selectedWiredDevice = Profile?.WiredIdentity is { } wired
            ? WiredDevices.FirstOrDefault(device => DeviceViewModel.UdidEquals(device.Udid, wired.Udid)) : null;
        _selectedAirPlayDevice = Profile?.AirPlayIdentity is { } airPlay
            ? AirPlayDevices.FirstOrDefault(device => DeviceViewModel.UdidEquals(device.Udid, airPlay.StableId)) : null;
        _selectedBluetoothClient = Profile?.BluetoothIdentity is { } bluetooth
            ? BluetoothClients.FirstOrDefault(client => string.Equals(client.Id, bluetooth.StableId,
                StringComparison.OrdinalIgnoreCase)) : null;
    }

    private void SelectProfileFromMenu(object sender)
    {
        if (sender is MenuItem { DataContext: ProfileListItem item }) SelectedProfile = item;
    }
    private static DeviceFingerprint GetFingerprint(DeviceViewModel device) => new(device.ProductType, device.ModelDisplay, null, null, device.OsVersion);
    private void CloseClick(object sender, RoutedEventArgs e) => Close();
    private void OnDevicesChanged(object? sender, NotifyCollectionChangedEventArgs e) => Dispatcher.InvokeAsync(() => { CreateProfilesForConnectedUsbDevices(); SynchronizeProfiles(); Notify(nameof(WiredDevices)); Notify(nameof(AirPlayDevices)); });
    private void NotifyAll() { Notify(nameof(ProfileTitle)); Notify(nameof(WiredStatus)); Notify(nameof(WiredIdentity)); Notify(nameof(AirPlayStatus)); Notify(nameof(AirPlayIdentity)); Notify(nameof(BluetoothStatus)); Notify(nameof(BluetoothIdentity)); Notify(nameof(HasWiredBinding)); Notify(nameof(HasAirPlayBinding)); Notify(nameof(HasBluetoothBinding)); Notify(nameof(CanEditWired)); Notify(nameof(CanEditAirPlay)); Notify(nameof(CanBindWired)); Notify(nameof(CanBindAirPlay)); Notify(nameof(CanBindBluetooth)); Notify(nameof(CanConnectBluetooth)); Notify(nameof(BluetoothConnectButtonText)); }
    private void Notify([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    public event PropertyChangedEventHandler? PropertyChanged;
}
