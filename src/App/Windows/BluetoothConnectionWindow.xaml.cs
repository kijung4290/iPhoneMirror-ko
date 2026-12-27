using System.Windows;
using System.Windows.Threading;
using IPhoneMirror.App.Services;

namespace IPhoneMirror.App.Windows;

public partial class BluetoothConnectionWindow : Wpf.Ui.Controls.FluentWindow
{
    // How long a freshly paired phone may stay unsubscribed before the window
    // recommends a clean re-pair. iOS normally subscribes within a few seconds.
    private static readonly TimeSpan SubscriptionGrace = TimeSpan.FromSeconds(20);

    private readonly string _targetName;
    private readonly string _pcName;
    private readonly Func<Task<IReadOnlyList<BluetoothClientInfo>>> _refresh;
    private readonly Func<string, bool> _unbind;
    private readonly Func<Task<BluetoothPairingDiagnostics>> _diagnostics;
    private readonly Func<IReadOnlyCollection<string>, Task<int>> _removePairings;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private BluetoothPairingDiagnostics _last = BluetoothPairingDiagnostics.Empty;
    private bool _polling;
    private bool _selecting;
    private bool _autoAdvanced;
    private bool _resetting;

    private BluetoothConnectionWindow(Window owner, string targetName, string pcName,
        Func<Task<IReadOnlyList<BluetoothClientInfo>>> refresh, Func<string, bool> unbind,
        Func<Task<BluetoothPairingDiagnostics>> diagnostics,
        Func<IReadOnlyCollection<string>, Task<int>> removePairings)
    {
        Owner = owner; _targetName = targetName; _pcName = pcName; _refresh = refresh; _unbind = unbind;
        _diagnostics = diagnostics; _removePairings = removePairings;
        InitializeComponent();
        StepsText.Text =
            "1) 아이폰: 설정 → 손쉬운 사용 → 터치 → AssistiveTouch 켜기\n" +
            $"2) 아이폰: 설정 → Bluetooth에 이미 \"{_pcName}\"가 있으면 (i) → \"이 기기 지우기\"\n" +
            "3) PC: Windows 설정 → Bluetooth 창이 열려 있다면 닫아 두기 (열려 있으면 마우스 대신 일반 통화·음악용으로 붙을 수 있음)\n" +
            $"4) 이 창을 연 상태에서 아이폰 설정 → 손쉬운 사용 → 터치 → AssistiveTouch → 기기 → Bluetooth 기기(또는 설정 → Bluetooth → 기타 기기)에서 \"{_pcName}\" 탭\n" +
            "5) 아이폰과 Windows 양쪽에 뜨는 페어링 요청을 모두 \"페어링/연결\"로 수락하면 기기 선택 창이 자동으로 열립니다";
        Render(_last);
        _timer.Tick += async (_, _) => await PollAsync();
        Loaded += async (_, _) => { await PollAsync(); _timer.Start(); };
        Closed += (_, _) => _timer.Stop();
    }

    internal static string? Show(Window owner, string targetName, string pcName,
        Func<Task<IReadOnlyList<BluetoothClientInfo>>> refresh, Func<string, bool> unbind,
        Func<Task<BluetoothPairingDiagnostics>> diagnostics,
        Func<IReadOnlyCollection<string>, Task<int>> removePairings)
    {
        var window = new BluetoothConnectionWindow(owner, targetName, pcName, refresh, unbind,
            diagnostics, removePairings);
        return window.ShowDialog() == true ? window.Tag as string : null;
    }

    private async Task PollAsync()
    {
        if (_polling || !IsLoaded) return;
        _polling = true;
        try
        {
            _last = await _diagnostics();
            if (!IsLoaded) return;
            Render(_last);
            if (_last.SubscribedClientCount == 0)
            {
                _autoAdvanced = false;
            }
            else if (!_autoAdvanced && !_selecting)
            {
                _autoAdvanced = true;
                await SelectClientAsync();
            }
        }
        catch (Exception error)
        {
            DiagnosticLogger.Exception("bluetooth", "pairing_window_poll_failed", error);
        }
        finally { _polling = false; }
    }

    private void Render(BluetoothPairingDiagnostics state)
    {
        const string ok = "✓", wait = "…", bad = "!";
        AdvertisingMark.Text = state.IsAdvertising ? ok : bad;
        AdvertisingText.Text = state.IsAdvertising
            ? $"PC가 \"{_pcName}\" 이름으로 Bluetooth 마우스 신호를 보내는 중"
            : "PC의 Bluetooth 신호가 꺼져 있습니다. 창을 닫고 \"기기 연결\"을 다시 누르세요.";

        var phones = state.PairedPhones;
        PairingMark.Text = phones.Count > 0 ? ok : wait;
        PairingText.Text = phones.Count == 0
            ? "아이폰과 PC의 Bluetooth 페어링을 기다리는 중"
            : "Windows에 페어링된 기기: " + string.Join(", ", phones.Select(phone =>
                $"{(string.IsNullOrWhiteSpace(phone.Name) ? "이름 없는 기기" : phone.Name)}" +
                $" ({(phone.IsConnected ? "연결됨" : "연결 안 됨")}" +
                $"{(phone.IsClassicOnly ? " · 통화·음악용 연결만 있음" : "")})"));

        HidMark.Text = state.SubscribedClientCount > 0 ? ok : wait;
        HidText.Text = state.SubscribedClientCount > 0
            ? $"아이폰이 PC를 마우스로 인식했습니다 ({state.SubscribedClientCount}대)"
            : "아이폰이 PC를 마우스(HID)로 인식하기를 기다리는 중";

        AdapterWarningPanel.Visibility = state.SubscribedClientCount == 0 &&
            state.HasLimitedClassicSecureConnections
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (AdapterWarningPanel.Visibility == Visibility.Visible)
        {
            AdapterWarningText.Text =
                "현재 PC의 Bluetooth 어댑터는 Classic Secure Connections(CTKD)를 지원하지 않습니다. " +
                "아이폰이 일반 통화·음악용(Classic)으로 먼저 연결되면 마우스(BLE HID)로 자동 전환되지 않을 수 있습니다.\n" +
                "• Windows 설정 → Bluetooth 창을 닫고, 아이폰의 \"AssistiveTouch → 기기 → Bluetooth 기기\"에서 연결해 보세요.\n" +
                "• 계속 통화·음악용으로만 연결된다면 Intel/Realtek Bluetooth 5.x 어댑터 또는 유선 제어를 사용해 주세요.";
        }

        var stale = state.StalePairings(SubscriptionGrace);
        StalePanel.Visibility = stale.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (stale.Count > 0)
        {
            var beforeAdvertising = stale.Any(phone => phone.PairedBeforeAdvertising);
            var classicOnly = stale.Any(phone => phone.IsClassicOnly);
            StaleText.Text = (classicOnly
                    ? "이 아이폰은 Windows와 통화·음악용 Bluetooth로만 연결되어 있습니다. 이 상태에서는 아이폰이 PC를 이미 연결된 컴퓨터로 여겨 마우스 기능에 연결하지 않습니다."
                    : beforeAdvertising
                    ? "이 아이폰은 PC가 마우스 신호를 보내기 전에 페어링되어, 아이폰이 PC를 일반 컴퓨터(통화·음악용)로 기억하고 있습니다."
                    : "페어링은 되었지만 아이폰이 PC의 마우스 기능에 연결하지 않았습니다.") +
                "\n\n해결 순서:\n" +
                "① 아래 \"Windows 쪽 페어링 초기화\"를 누릅니다.\n" +
                $"② 아이폰 설정 → Bluetooth → \"{_pcName}\" (i) → \"이 기기 지우기\"\n" +
                "③ 아이폰 Bluetooth를 껐다 켭니다.\n" +
                $"④ 이 창을 닫지 말고, 아이폰 \"기타 기기\" 목록의 \"{_pcName}\"를 아이폰에서 탭해 다시 페어링합니다.\n" +
                "※ Windows \"휴대폰과 연결\" 앱으로 아이폰을 연결하면 이 문제가 다시 생깁니다.";
        }
        ResetPairingButton.IsEnabled = !_resetting && stale.Count > 0;
        NextButton.IsEnabled = !_selecting && state.SubscribedClientCount > 0;
        FooterText.Text = state.SubscribedClientCount > 0
            ? "\"다음\"을 눌러 이 프로필에 연결할 기기를 선택하세요."
            : "아이폰이 마우스로 인식되면 \"다음\"이 활성화됩니다.";
    }

    private async void ResetPairingClick(object sender, RoutedEventArgs e)
    {
        var stale = _last.StalePairings(SubscriptionGrace);
        if (stale.Count == 0 || _resetting) return;
        var names = string.Join(", ", stale.Select(phone => phone.Name).Distinct());
        if (MessageBox.Show(this,
                $"Windows에서 \"{names}\"의 Bluetooth 페어링을 삭제합니다.\n" +
                "이 PC에서 아이폰 통화·음악·휴대폰과 연결 기능도 함께 해제됩니다. 계속할까요?",
                "페어링 초기화", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        _resetting = true;
        ResetPairingButton.IsEnabled = false;
        try
        {
            var removed = await _removePairings(stale.Select(phone => phone.Id).ToArray());
            MessageBox.Show(this, removed > 0
                    ? $"Windows 쪽 페어링을 삭제했습니다.\n\n이제 아이폰 설정 → Bluetooth → \"{_pcName}\" (i) → \"이 기기 지우기\"를 한 뒤, " +
                      $"이 창을 연 상태에서 \"기타 기기\"의 \"{_pcName}\"를 아이폰에서 탭해 다시 페어링하세요."
                    : "삭제할 Windows 페어링을 찾지 못했습니다. Windows 설정 → Bluetooth 및 장치에서 아이폰을 직접 제거해 주세요.",
                "페어링 초기화", MessageBoxButton.OK,
                removed > 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception error)
        {
            DiagnosticLogger.Exception("bluetooth", "pairing_reset_failed", error);
            MessageBox.Show(this, $"페어링을 삭제하지 못했습니다: {error.Message}", "페어링 초기화",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _resetting = false;
            await PollAsync();
        }
    }

    private async void NextClick(object sender, RoutedEventArgs e) => await SelectClientAsync();

    private async Task SelectClientAsync()
    {
        if (_selecting) return;
        _selecting = true;
        NextButton.IsEnabled = false;
        try
        {
            var clients = await _refresh();
            if (!IsLoaded) return;
            if (clients.Count == 0)
            {
                MessageBox.Show(this,
                    "아직 아이폰이 PC를 마우스로 인식하지 않았습니다. 위 상태 안내를 따라 페어링을 완료해 주세요.",
                    "Bluetooth 연결", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var selected = BluetoothClientBindingWindow.Show(this, _targetName, clients, null, _refresh, _unbind);
            if (string.IsNullOrWhiteSpace(selected)) return;
            Tag = selected;
            DialogResult = true;
        }
        finally
        {
            _selecting = false;
            if (IsLoaded) Render(_last);
        }
    }

    private void CancelClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
