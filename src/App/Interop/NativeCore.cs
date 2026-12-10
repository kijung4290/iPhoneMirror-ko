using System.Runtime.InteropServices;
using IPhoneMirror.App.Localization;
using IPhoneMirror.App.Services;

namespace IPhoneMirror.App.Interop;

internal enum NativeResult : int
{
    Ok = 0,
    BufferTooSmall = -3,
    TransportUnavailable = -4,
    DeviceNotFound = -6,
    CaptureBackendUnavailable = -7,
    SessionAlreadyExists = -8,
    DriverSafetyBlocked = -9,
    UsbConfigurationNotReady = -10,
    SessionTeardownFailed = -11,
    UsbConfigurationRestoreWarning = -12,
}

internal readonly record struct NativeSessionCreateResult(
    bool Success, ulong Handle, int ErrorCode, string Message);

internal sealed class UsbDeviceRefreshDeferredException(string message)
    : InvalidOperationException(message);

internal sealed class UsbConfigurationRestoreWarningException(
    string message, int errorCode) : InvalidOperationException(message)
{
    internal int ErrorCode { get; } = errorCode;
}

internal enum ConnectionState : int
{
    Disconnected,
    UsbPresentNoMux,
    Connected,
    Paired,
    Ready,
    Error,
}

internal enum CaptureState : int
{
    Idle,
    ActivatingUsb,
    WaitingForDevice,
    Handshaking,
    Streaming,
    Stopping,
    Stopped,
    Error,
}

internal enum CaptureFailureKind : int
{
    None,
    UsbConnection,
    SessionCreation,
    Driver,
    VideoStream,
    InvalidVideoDimensions,
    NoVideoFrames,
    SystemClosed,
    DeviceDisconnected,
    Timeout,
    ExistingSession,
    ChildProcessExited,
    Unknown = 100,
}

internal enum CaptureFailureStage : int
{
    None,
    UsbPreflight,
    UsbActivation,
    DeviceReenumeration,
    InterfaceOpen,
    QuickTimeHandshake,
    VideoStream,
    Decoder,
    SessionTeardown,
    DeviceDiscovery,
}

internal enum MonitorHdrCapability : uint
{
    Unknown,
    Sdr,
    Hdr,
}

internal enum DecoderSwitchState : uint
{
    Applied,
    Pending,
    Failed,
}

internal enum DecoderRuntimeMode : uint
{
    Unknown,
    Hardware,
    Software,
    External,
}

internal enum MediaCastCommand : uint
{
    None,
    Play,
    Stop,
    Pause,
    Resume,
    Seek,
    Volume,
}

[Flags]
internal enum MediaCastFlags : uint
{
    None = 0,
    MuteSpecified = 1,
    Muted = 2,
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct NativeDeviceInfo
{
    public uint StructSize;
    public uint ApiVersion;
    public uint DeviceId;
    public uint MuxPort;
    public ConnectionState State;
    public int UsbConnected;
    public int PairRecordPresent;
    public int LockdownAccessible;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Udid;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string ProductType;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string OsVersion;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string ConnectionType;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 192)] public string Status;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct NativeEnvironmentInfo
{
    public uint StructSize;
    public uint ApiVersion;
    public int ServiceInstalled;
    public int ServiceRunning;
    public int StandardMuxAvailable;
    public int CaptureMuxAvailable;
    public uint PhysicalAppleUsbDevices;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 512)] public string Diagnostic;
    public int LibUsbRuntimeAvailable;
    public int UsbDkBackendAvailable;
    public uint LibUsbAppleDevices;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string LibUsbVersion;
    public int UsbDkBackendKnown;
    public int LibUsbAppleDevicesKnown;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct NativeCaptureStatus
{
    public uint StructSize;
    public uint ApiVersion;
    public CaptureState State;
    public uint Width;
    public uint Height;
    public double Fps;
    public double LatencyMs;
    public ulong VideoFrames;
    public ulong AudioPackets;
    public uint AudioSampleRate;
    public uint AudioChannels;
    public CaptureFailureKind FailureKind;
    public CaptureFailureStage FailureStage;
    public int ErrorCode;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 192)] public string Message;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeVideoOutputStatus
{
    public uint StructSize;
    public uint ApiVersion;
    public MonitorHdrCapability MonitorHdrCapability;
    public int SourceHdrKnown;
    public int SourceHdr;
    public int ActualHdrSurface;
    public int HdrEffective;
    public uint RequestedColorOutputPreference;
    public uint RequestedDecoderPreference;
    public uint AppliedDecoderPreference;
    public DecoderSwitchState DecoderSwitchState;
    public DecoderRuntimeMode DecoderRuntimeMode;
    public ulong RequestedDecoderGeneration;
    public ulong AppliedDecoderGeneration;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeVideoFrameInfo
{
    public uint StructSize;
    public uint ApiVersion;
    public uint Width;
    public uint Height;
    public uint Stride;
    public uint PixelFormat;
    public long Timestamp100Ns;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeAudioPacketInfo
{
    public uint StructSize;
    public uint ApiVersion;
    public ulong Sequence;
    public uint SampleRate;
    public ushort Channels;
    public ushort BitsPerSample;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeCaptureOptions
{
    public uint StructSize;
    public uint ApiVersion;
    public uint RequestedWidth;
    public uint RequestedHeight;
    public uint TargetFps;
    public int PlayAudio;
    public float AudioVolume;
    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 5)] public uint[] Reserved;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct NativeMediaCastRequest
{
    public uint StructSize;
    public uint ApiVersion;
    public ulong CommandId;
    public MediaCastCommand Command;
    public uint Reserved;
    public double Duration;
    public double StartPosition;
    public double Volume;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 16384)] public string Url;
}

public sealed record VideoFrame(uint Width, uint Height, uint Stride, long Timestamp100Ns, byte[] Pixels);
internal sealed record Nv12VideoFrame(uint Width, uint Height, uint Stride,
    long Timestamp100Ns, byte[] Pixels);
internal sealed record AudioPacket(ulong Sequence, uint SampleRate,
    ushort Channels, ushort BitsPerSample, byte[] Pcm);
internal sealed record MediaCastRequest(ulong CommandId, MediaCastCommand Command,
    MediaCastFlags Flags, string Url, double Duration, double StartPosition,
    double Volume);

internal sealed class NativeCore : IDisposable
{
    private const string Library = "iPhoneMirror.Core";
    private bool _initialized;
    private byte[]? _frameBuffer;
    private byte[]? _outputFrameBuffer;
    private byte[]? _outputNv12FrameBuffer;
    private byte[]? _outputAudioBuffer;

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_initialize();

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern void im_shutdown();

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl,
        CharSet = CharSet.Unicode)]
    private static extern int im_log_message(
        [MarshalAs(UnmanagedType.LPWStr)] string message);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_refresh_devices([Out] NativeDeviceInfo[]? devices, ref uint count);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_refresh_devices_ex([Out] NativeDeviceInfo[]? devices,
        ref uint count, int refreshMetadata);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int im_wireless_receiver_start(
        [MarshalAs(UnmanagedType.LPWStr)] string receiverName,
        [MarshalAs(UnmanagedType.LPWStr)] string hostPath);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int im_wireless_receiver_start_ex(
        [MarshalAs(UnmanagedType.LPWStr)] string receiverName,
        [MarshalAs(UnmanagedType.LPWStr)] string hostPath,
        uint width, uint height, uint frameRate);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern void im_wireless_receiver_stop();

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_wireless_receiver_get_status(out int running, out int ready);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_refresh_wireless_devices(
        [Out] NativeDeviceInfo[]? devices, ref uint count);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int im_media_cast_receiver_start(
        [MarshalAs(UnmanagedType.LPWStr)] string receiverName,
        [MarshalAs(UnmanagedType.LPWStr)] string hostPath);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern void im_media_cast_receiver_stop();
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_media_cast_receiver_get_status(out int running, out int ready);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_media_cast_get_request(ref NativeMediaCastRequest request);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_media_cast_set_playback_state(
        ulong commandId, double duration, double position, double rate);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_media_cast_request_stop();

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_get_environment(ref NativeEnvironmentInfo environment);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int im_is_libusb0_device_available(
        [MarshalAs(UnmanagedType.LPWStr)] string udid, out int available);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int im_start_capture([MarshalAs(UnmanagedType.LPWStr)] string udid);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int im_start_capture_ex(
        [MarshalAs(UnmanagedType.LPWStr)] string udid, int playAudio);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_stop_capture();

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_set_audio_enabled(int enabled);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_set_audio_volume(float volume);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_set_video_preferences(uint width, uint height, uint maxFps);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_get_capture_status(ref NativeCaptureStatus status);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_copy_latest_video_frame(
        ref NativeVideoFrameInfo info, [Out] byte[]? buffer, ref uint bufferSize);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_attach_preview_window(nint hwnd);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern void im_detach_preview_window();

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_force_preview_refresh();

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_set_preview_corner_profile(float normalizedRadius, float curveExponent);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int im_session_create([MarshalAs(UnmanagedType.LPWStr)] string udid,
        ref NativeCaptureOptions options, out ulong handle);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int im_wireless_session_create(
        [MarshalAs(UnmanagedType.LPWStr)] string deviceId,
        ref NativeCaptureOptions options, out ulong handle);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_session_stop(ulong handle);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern void im_session_destroy(ulong handle);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_session_get_status(ulong handle, ref NativeCaptureStatus status);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_session_get_video_output_status(ulong handle, nint hwnd,
        ref NativeVideoOutputStatus status);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_session_attach_preview(ulong handle, nint hwnd);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern void im_session_detach_preview(ulong handle, nint hwnd);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_session_set_video_preferences(ulong handle, uint width, uint height, uint fps);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_session_set_pipeline_preferences(ulong handle,
        uint decoderPreference, uint colorOutputPreference);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_session_set_image_adjustments(ulong handle,
        float brightness, float contrast, float saturation, float gamma);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_session_set_audio_enabled(ulong handle, int enabled);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_session_set_audio_volume(ulong handle, float volume);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_session_set_corner_profile(ulong handle, float radius, float exponent);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_session_copy_latest_video_frame(ulong handle,
        ref NativeVideoFrameInfo info, [Out] byte[]? buffer, ref uint bufferSize,
        uint maxWidth, uint maxHeight);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_session_copy_latest_video_frame_nv12(ulong handle,
        ref NativeVideoFrameInfo info, [Out] byte[]? buffer, ref uint bufferSize,
        uint outputWidth, uint outputHeight);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_session_copy_next_audio_packet(ulong handle,
        ulong afterSequence, ref NativeAudioPacketInfo info, [Out] byte[]? buffer,
        ref uint bufferSize);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_session_force_preview_refresh(ulong handle);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_session_get_latest_video_timestamp(ulong handle,
        out long timestamp100Ns);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_session_set_window_corner_profile(ulong handle, nint hwnd,
        float radius, float exponent);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern int im_session_set_window_rotation(ulong handle, nint hwnd,
        int quarterTurns);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint im_last_error();

    private static long _selectedPreviewSession;
    private static nint _selectedPreviewWindow;
    private static readonly object PreviewSelectionGate = new();

    internal static void SelectPreviewSession(ulong handle)
    {
        lock (PreviewSelectionGate)
        {
            var previous = unchecked((ulong)_selectedPreviewSession);
            if (previous == handle) return;

            // Release the HWND before publishing its new owner. Flip-model
            // swap chains cannot overlap on the same window, even briefly.
            if (_selectedPreviewWindow != 0)
            {
                if (previous != 0)
                    im_session_detach_preview(previous, _selectedPreviewWindow);
                else
                    im_detach_preview_window();
            }
            else if (previous == 0 && handle != 0)
            {
                im_detach_preview_window();
            }

            _selectedPreviewSession = unchecked((long)handle);
        }
    }

    internal static bool AttachPreviewWindow(nint hwnd)
    {
        if (hwnd == 0) return false;
        lock (PreviewSelectionGate)
        {
            var handle = unchecked((ulong)_selectedPreviewSession);
            var attached = handle != 0 ? im_session_attach_preview(handle, hwnd) == 0
                : im_attach_preview_window(hwnd) == 0;
            if (attached) _selectedPreviewWindow = hwnd;
            return attached;
        }
    }

    internal static void DetachPreviewWindow()
    {
        lock (PreviewSelectionGate)
        {
            var handle = unchecked((ulong)_selectedPreviewSession);
            if (handle != 0 && _selectedPreviewWindow != 0)
                im_session_detach_preview(handle, _selectedPreviewWindow);
            else im_detach_preview_window();
            _selectedPreviewWindow = 0;
        }
    }

    internal static bool AttachDevicePreview(ulong handle, nint hwnd) =>
        handle != 0 && hwnd != 0 && im_session_attach_preview(handle, hwnd) == 0;

    internal static void DetachDevicePreview(ulong handle, nint hwnd)
    {
        if (handle != 0 && hwnd != 0) im_session_detach_preview(handle, hwnd);
    }

    internal static bool SetDeviceWindowCornerProfile(ulong handle, nint hwnd,
        double radius, double exponent) => handle != 0 && hwnd != 0 &&
        im_session_set_window_corner_profile(handle, hwnd,
            Math.Clamp((float)radius, 0, 0.5f), Math.Clamp((float)exponent, 1.5f, 8)) == 0;

    internal static bool SetDeviceWindowRotation(ulong handle, nint hwnd, int turns) =>
        handle != 0 && hwnd != 0 && im_session_set_window_rotation(handle, hwnd, turns) == 0;

    internal static bool ForcePreviewRefresh()
    {
        try
        {
            lock (PreviewSelectionGate)
            {
                var handle = unchecked((ulong)_selectedPreviewSession);
                return (handle != 0 ? im_session_force_preview_refresh(handle)
                    : im_force_preview_refresh()) == 0;
            }
        }
        catch (EntryPointNotFoundException error)
        {
            DiagnosticLogger.ExceptionOnce("native-force-refresh", "native",
                "force_refresh_entrypoint_missing", error);
            return false;
        }
    }

    internal static bool ForceDevicePreviewRefresh(ulong handle)
    {
        if (handle == 0) return false;
        try { return im_session_force_preview_refresh(handle) == 0; }
        catch (Exception error) when (error is EntryPointNotFoundException or
                                      DllNotFoundException)
        {
            DiagnosticLogger.ExceptionOnce("native-session-force-refresh", "native",
                "session_force_refresh_unavailable", error);
            return false;
        }
    }

    internal static bool SetPreviewCornerProfile(double normalizedRadius, double curveExponent)
    {
        try
        {
            var handle = unchecked((ulong)Interlocked.Read(ref _selectedPreviewSession));
            if (handle != 0) return SetDeviceCornerProfile(handle, normalizedRadius, curveExponent);
            return im_set_preview_corner_profile(
                Math.Clamp((float)normalizedRadius, 0.0f, 0.5f),
                Math.Clamp((float)curveExponent, 1.5f, 8.0f)) == 0;
        }
        catch (EntryPointNotFoundException error)
        {
            // A mismatched older native DLL should keep rendering with its
            // historical iPhone curve instead of crashing the GUI.
            DiagnosticLogger.ExceptionOnce("native-corner-profile", "native",
                "corner_profile_entrypoint_missing", error);
            return false;
        }
    }

    public NativeCore()
    {
        var result = im_initialize();
        if (result != 0) throw new InvalidOperationException(GetLastError(
            LocalizationService.Get("NativeCoreInitFailed")));
        _initialized = true;
    }

    public NativeEnvironmentInfo GetEnvironment()
    {
        var info = new NativeEnvironmentInfo
        {
            StructSize = (uint)Marshal.SizeOf<NativeEnvironmentInfo>(),
            Diagnostic = string.Empty,
            LibUsbVersion = string.Empty,
        };
        var result = im_get_environment(ref info);
        if (result != 0) throw new InvalidOperationException(GetLastError(
            LocalizationService.Get("ReadEnvironmentFailed")));
        info.Diagnostic = TranslateNativeMessage(info.Diagnostic);
        return info;
    }

    /// <summary>
    /// Checks whether libusb0 can enumerate and open this exact iPhone serial.
    /// Call only after an explicit wired-capture action: even this read-only
    /// enumeration enters the legacy kernel filter and can bugcheck an
    /// incompatible driver stack. It never changes the active USB
    /// configuration or driver state.
    /// </summary>
    public bool IsLibUsb0DeviceAvailable(string udid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(udid);
        var result = im_is_libusb0_device_available(udid, out var available);
        if (result != 0)
            throw new InvalidOperationException(GetLastError(
                LocalizationService.Get("ReadEnvironmentFailed")));
        return available != 0;
    }

    public IReadOnlyList<NativeDeviceInfo> GetDevices(bool refreshMetadata = false)
    {
        // usbmux is live state: another iPhone can appear or disappear between
        // the count query and the fill call. Retry a changed-size snapshot and
        // return only the entries actually written by the native core.
        for (var attempt = 0; attempt < 3; ++attempt)
        {
            uint count = 0;
            var result = im_refresh_devices_ex(null, ref count,
                refreshMetadata ? 1 : 0);
            if (result == (int)NativeResult.UsbConfigurationNotReady)
                throw new UsbDeviceRefreshDeferredException(GetLastError(
                    LocalizationService.Get("EnumerateDevicesFailed")));
            if (result != 0) throw new InvalidOperationException(GetLastError(
                LocalizationService.Get("EnumerateDevicesFailed")));
            if (count == 0) return [];

            var devices = new NativeDeviceInfo[count];
            for (var i = 0; i < devices.Length; i++)
            {
                devices[i].StructSize = (uint)Marshal.SizeOf<NativeDeviceInfo>();
                devices[i].Udid = string.Empty;
                devices[i].Name = string.Empty;
                devices[i].ProductType = string.Empty;
                devices[i].OsVersion = string.Empty;
                devices[i].ConnectionType = string.Empty;
                devices[i].Status = string.Empty;
            }
            var capacity = count;
            result = im_refresh_devices_ex(devices, ref capacity,
                refreshMetadata ? 1 : 0);
            if (result == (int)NativeResult.BufferTooSmall) continue;
            if (result == (int)NativeResult.UsbConfigurationNotReady)
                throw new UsbDeviceRefreshDeferredException(GetLastError(
                    LocalizationService.Get("ReadDeviceInfoFailed")));
            if (result != 0) throw new InvalidOperationException(GetLastError(
                LocalizationService.Get("ReadDeviceInfoFailed")));
            var countRead = checked((int)Math.Min(capacity, (uint)devices.Length));
            for (var i = 0; i < countRead; i++)
                devices[i].Status = TranslateNativeMessage(devices[i].Status);
            return devices.Take(countRead).ToArray();
        }

        throw new InvalidOperationException(LocalizationService.Get("EnumerateDevicesFailed"));
    }

    public (bool Success, string Message) StartWirelessReceiver(
        string receiverName, string hostPath, uint width, uint height, uint frameRate)
    {
        var result = im_wireless_receiver_start_ex(
            receiverName, hostPath, width, height, frameRate);
        return result == 0
            ? (true, LocalizationService.Get("WirelessReady"))
            : (false, GetLastError(LocalizationService.Get("WirelessReceiverMissing")));
    }

    public (bool Running, bool Ready) GetWirelessReceiverStatus()
    {
        var result = im_wireless_receiver_get_status(out var running, out var ready);
        return result == 0 ? (running != 0, ready != 0) : (false, false);
    }

    public void StopWirelessReceiver() => im_wireless_receiver_stop();

    public (bool Success, string Message) StartMediaCastReceiver(
        string receiverName, string hostPath)
    {
        var result = im_media_cast_receiver_start(receiverName, hostPath);
        return result == 0
            ? (true, LocalizationService.Get("MediaCastReady"))
            : (false, GetLastError(LocalizationService.Get("MediaCastReceiverMissing")));
    }

    public (bool Running, bool Ready) GetMediaCastReceiverStatus()
    {
        var result = im_media_cast_receiver_get_status(out var running, out var ready);
        return result == 0 ? (running != 0, ready != 0) : (false, false);
    }

    public MediaCastRequest? GetMediaCastRequest()
    {
        var request = new NativeMediaCastRequest
        {
            StructSize = (uint)Marshal.SizeOf<NativeMediaCastRequest>(),
            Url = string.Empty,
        };
        return im_media_cast_get_request(ref request) == 0 &&
            request.Command != MediaCastCommand.None
            ? new(request.CommandId, request.Command,
                (MediaCastFlags)request.Reserved, request.Url,
                request.Duration, request.StartPosition, request.Volume)
            : null;
    }

    public bool SetMediaCastPlaybackState(ulong commandId,
        double duration, double position, double rate) =>
        im_media_cast_set_playback_state(commandId, duration, position, rate) == 0;

    public (bool Success, string Message) RequestMediaCastStop()
    {
        var result = im_media_cast_request_stop();
        return result == 0
            ? (true, LocalizationService.Get("MediaCastStopped"))
            : (false, GetLastError(LocalizationService.Get(
                "MediaCastStopRequestFailed")));
    }

    public bool WriteLog(string message)
    {
        if (!_initialized || string.IsNullOrWhiteSpace(message)) return false;
        try
        {
            return im_log_message(message) == 0;
        }
        catch (EntryPointNotFoundException error)
        {
            DiagnosticLogger.ExceptionOnce("native-log-entrypoint", "native",
                "log_entrypoint_missing", error);
            return false;
        }
    }

    public void StopMediaCastReceiver() => im_media_cast_receiver_stop();

    public IReadOnlyList<NativeDeviceInfo> GetWirelessDevices()
    {
        for (var attempt = 0; attempt < 3; ++attempt)
        {
            uint count = 0;
            var result = im_refresh_wireless_devices(null, ref count);
            if (result != 0) throw new InvalidOperationException(GetLastError(
                LocalizationService.Get("EnumerateDevicesFailed")));
            if (count == 0) return [];

            var devices = new NativeDeviceInfo[count];
            for (var i = 0; i < devices.Length; ++i)
            {
                devices[i].StructSize = (uint)Marshal.SizeOf<NativeDeviceInfo>();
                devices[i].Udid = string.Empty;
                devices[i].Name = string.Empty;
                devices[i].ProductType = string.Empty;
                devices[i].OsVersion = string.Empty;
                devices[i].ConnectionType = string.Empty;
                devices[i].Status = string.Empty;
            }
            var capacity = count;
            result = im_refresh_wireless_devices(devices, ref capacity);
            if (result == (int)NativeResult.BufferTooSmall) continue;
            if (result != 0) throw new InvalidOperationException(GetLastError(
                LocalizationService.Get("EnumerateDevicesFailed")));
            var countRead = checked((int)Math.Min(capacity, (uint)devices.Length));
            for (var i = 0; i < countRead; i++)
                devices[i].Status = TranslateNativeMessage(devices[i].Status);
            return devices.Take(countRead).ToArray();
        }
        throw new InvalidOperationException(LocalizationService.Get("EnumerateDevicesFailed"));
    }

    public (bool Success, string Message) StartCapture(string udid, bool playAudio = true)
    {
        var result = im_start_capture_ex(udid, playAudio ? 1 : 0);
        return result == 0
            ? (true, LocalizationService.Get("CaptureStarted"))
            : (false, GetLastError(LocalizationService.Get("CannotStartCapture")));
    }

    public NativeSessionCreateResult CreateDeviceSession(string udid,
        uint width, uint height, uint fps, bool playAudio, double volume,
        uint usbWidth = 0, uint usbHeight = 0, uint usbProjectionMode = 0,
        uint decoderPreference = 0, uint colorOutputPreference = 0)
    {
        var options = new NativeCaptureOptions
        {
            StructSize = (uint)Marshal.SizeOf<NativeCaptureOptions>(),
            ApiVersion = 18,
            RequestedWidth = width,
            RequestedHeight = height,
            TargetFps = fps,
            PlayAudio = playAudio ? 1 : 0,
            AudioVolume = Math.Clamp((float)volume, 0, 1),
            Reserved = new uint[5],
        };
        options.Reserved[0] = usbWidth;
        options.Reserved[1] = usbHeight;
        options.Reserved[2] = Math.Min(usbProjectionMode, 2U);
        options.Reserved[3] = Math.Min(decoderPreference, 2U);
        options.Reserved[4] = Math.Min(colorOutputPreference, 2U);
        var result = im_session_create(udid, ref options, out var handle);
        return result == 0
            ? new(true, handle, 0, LocalizationService.Get("CaptureStarted"))
            : new(false, 0, result,
                GetLastError(LocalizationService.Get("CannotStartCapture")));
    }

    public NativeSessionCreateResult CreateWirelessSession(
        string deviceId, uint width, uint height, uint fps,
        bool playAudio, double volume)
    {
        var options = new NativeCaptureOptions
        {
            StructSize = (uint)Marshal.SizeOf<NativeCaptureOptions>(),
            ApiVersion = 18,
            RequestedWidth = width,
            RequestedHeight = height,
            TargetFps = fps,
            PlayAudio = playAudio ? 1 : 0,
            AudioVolume = Math.Clamp((float)volume, 0, 1),
            Reserved = new uint[5],
        };
        var result = im_wireless_session_create(deviceId, ref options, out var handle);
        return result == 0
            ? new(true, handle, 0, LocalizationService.Get("CaptureStarted"))
            : new(false, 0, result,
                GetLastError(LocalizationService.Get("CannotStartCapture")));
    }

    public void StopDeviceSession(ulong handle)
    {
        if (handle == 0) return;
        var result = im_session_stop(handle);
        if (result == 0) return;
        var message = GetLastError(
            $"{LocalizationService.Get("StopFailedFormat")} (error {result})");
        if (result == (int)NativeResult.UsbConfigurationRestoreWarning)
            throw new UsbConfigurationRestoreWarningException(message, result);
        throw new InvalidOperationException(message);
    }

    public void DestroyDeviceSession(ulong handle)
    {
        if (handle != 0) im_session_destroy(handle);
    }

    public NativeCaptureStatus GetDeviceSessionStatus(ulong handle)
    {
        var status = new NativeCaptureStatus
        {
            StructSize = (uint)Marshal.SizeOf<NativeCaptureStatus>(),
            Message = string.Empty,
        };
        var result = im_session_get_status(handle, ref status);
        if (result != 0) throw new InvalidOperationException(GetLastError(
            LocalizationService.Get("ReadCaptureStatusFailed")));
        status.Message = TranslateNativeMessage(status.Message);
        return status;
    }

    public long GetDeviceSessionLatestFrameTimestamp(ulong handle)
    {
        if (handle == 0) return 0;
        try
        {
            return im_session_get_latest_video_timestamp(handle,
                out var timestamp) == 0 ? timestamp : 0;
        }
        catch (Exception error) when (error is EntryPointNotFoundException or
                                      DllNotFoundException)
        {
            DiagnosticLogger.ExceptionOnce("native-session-frame-timestamp", "native",
                "session_frame_timestamp_unavailable", error);
            return 0;
        }
    }

    public bool TryGetDeviceVideoOutputStatus(ulong handle,
        out NativeVideoOutputStatus status)
    {
        status = new NativeVideoOutputStatus
        {
            StructSize = (uint)Marshal.SizeOf<NativeVideoOutputStatus>(),
        };
        if (handle == 0) return false;
        try
        {
            // Decoder state belongs to the capture session, not to whichever
            // HWND currently owns its preview. Passing no HWND deliberately
            // avoids treating a detached, hidden, or transitioning preview as
            // an unavailable decoder and leaving the UI at "detecting".
            return im_session_get_video_output_status(handle, 0, ref status) == 0;
        }
        catch (Exception error) when (error is EntryPointNotFoundException or
                                      DllNotFoundException)
        {
            DiagnosticLogger.ExceptionOnce("native-video-output-status", "native",
                "video_output_status_unavailable", error);
            return false;
        }
    }

    public (bool Success, string Message) SetDeviceVideoPreferences(ulong handle,
        uint width, uint height, uint fps)
    {
        var result = im_session_set_video_preferences(handle, width, height, fps);
        return result == 0 ? (true, LocalizationService.Get("VideoPreferencesApplied"))
            : (false, GetLastError(LocalizationService.Get("VideoPreferencesUpdateFailed")));
    }

    public (bool Success, string Message) SetDevicePipelinePreferences(ulong handle,
        uint decoderPreference, uint colorOutputPreference)
    {
        if (handle == 0) return (false, LocalizationService.Get("VideoPreferencesUpdateFailed"));
        try
        {
            var result = im_session_set_pipeline_preferences(handle,
                Math.Min(decoderPreference, 2U), Math.Min(colorOutputPreference, 2U));
            return result == 0
                ? (true, LocalizationService.Get("VideoPreferencesApplied"))
                : (false, GetLastError(LocalizationService.Get("VideoPreferencesUpdateFailed")));
        }
        catch (Exception error) when (error is EntryPointNotFoundException or DllNotFoundException)
        {
            DiagnosticLogger.ExceptionOnce("native-pipeline-preferences", "native",
                "pipeline_preferences_unavailable", error);
            return (false, error.Message);
        }
    }

    public (bool Success, string Message) SetDeviceImageAdjustments(ulong handle,
        double brightness, double contrast, double saturation, double gamma)
    {
        if (handle == 0)
            return (false, LocalizationService.Get("VideoPreferencesUpdateFailed"));
        try
        {
            var result = im_session_set_image_adjustments(handle,
                Math.Clamp((float)brightness / 100.0f, -1.0f, 1.0f),
                Math.Clamp((float)contrast / 100.0f, 0.0f, 2.0f),
                Math.Clamp((float)saturation / 100.0f, 0.0f, 2.0f),
                Math.Clamp((float)gamma / 100.0f, 0.5f, 2.0f));
            return result == 0
                ? (true, LocalizationService.Get("ImageAdjustmentsApplied"))
                : (false, GetLastError(LocalizationService.Get(
                    "ImageAdjustmentsUpdateFailed")));
        }
        catch (Exception error) when (error is EntryPointNotFoundException or
                                      DllNotFoundException)
        {
            DiagnosticLogger.ExceptionOnce("native-image-adjustments", "native",
                "image_adjustments_unavailable", error);
            return (false, error.Message);
        }
    }

    public void SetDeviceAudioEnabled(ulong handle, bool enabled)
    {
        if (im_session_set_audio_enabled(handle, enabled ? 1 : 0) != 0)
            throw new InvalidOperationException(GetLastError(LocalizationService.Get("AudioStateUpdateFailed")));
    }

    public void SetDeviceAudioVolume(ulong handle, double volume)
    {
        if (im_session_set_audio_volume(handle, Math.Clamp((float)volume, 0, 1)) != 0)
            throw new InvalidOperationException(GetLastError(LocalizationService.Get("AudioVolumeUpdateFailed")));
    }

    internal static bool SetDeviceCornerProfile(ulong handle, double radius, double exponent) =>
        handle != 0 && im_session_set_corner_profile(handle,
            Math.Clamp((float)radius, 0, 0.5f), Math.Clamp((float)exponent, 1.5f, 8)) == 0;

    public void StopCapture() => im_stop_capture();

    public (bool Success, string Message) SetAudioEnabled(bool enabled)
    {
        try
        {
            var result = im_set_audio_enabled(enabled ? 1 : 0);
            return result == 0
                ? (true, LocalizationService.Get(enabled ? "AudioPlaybackEnabled" : "AudioPlaybackMuted"))
                : (false, GetLastError(LocalizationService.Get("AudioStateUpdateFailed")));
        }
        catch (EntryPointNotFoundException error)
        {
            DiagnosticLogger.ExceptionOnce("native-audio-toggle", "native",
                "audio_toggle_entrypoint_missing", error);
            return (false, LocalizationService.Get("AudioToggleUnsupported"));
        }
    }

    public (bool Success, string Message) SetAudioVolume(double volume)
    {
        try
        {
            var normalized = Math.Clamp((float)volume, 0.0f, 1.0f);
            var result = im_set_audio_volume(normalized);
            return result == 0
                ? (true, LocalizationService.Format("AudioVolumeFormat", normalized * 100))
                : (false, GetLastError(LocalizationService.Get("AudioVolumeUpdateFailed")));
        }
        catch (EntryPointNotFoundException error)
        {
            DiagnosticLogger.ExceptionOnce("native-audio-volume", "native",
                "audio_volume_entrypoint_missing", error);
            return (false, LocalizationService.Get("AudioVolumeUnsupported"));
        }
    }

    public (bool Success, string Message) SetVideoPreferences(uint width, uint height, uint maxFps)
    {
        try
        {
            var result = im_set_video_preferences(width, height, maxFps);
            return result == 0
                ? (true, LocalizationService.Get("VideoPreferencesApplied"))
                : (false, GetLastError(LocalizationService.Get("VideoPreferencesUpdateFailed")));
        }
        catch (EntryPointNotFoundException error)
        {
            DiagnosticLogger.ExceptionOnce("native-video-preferences", "native",
                "video_preferences_entrypoint_missing", error);
            return (false, LocalizationService.Get("VideoPreferencesUnsupported"));
        }
    }

    public NativeCaptureStatus GetCaptureStatus()
    {
        var status = new NativeCaptureStatus
        {
            StructSize = (uint)Marshal.SizeOf<NativeCaptureStatus>(),
            Message = string.Empty,
        };
        var result = im_get_capture_status(ref status);
        if (result != 0) throw new InvalidOperationException(GetLastError(
            LocalizationService.Get("ReadCaptureStatusFailed")));
        status.Message = TranslateNativeMessage(status.Message);
        return status;
    }

    public VideoFrame? GetLatestVideoFrame()
    {
        var info = new NativeVideoFrameInfo { StructSize = (uint)Marshal.SizeOf<NativeVideoFrameInfo>() };
        uint size = (uint)(_frameBuffer?.Length ?? 0);
        var handle = unchecked((ulong)Interlocked.Read(ref _selectedPreviewSession));
        var result = handle != 0
            ? im_session_copy_latest_video_frame(handle, ref info, _frameBuffer, ref size, 0, 0)
            : im_copy_latest_video_frame(ref info, _frameBuffer, ref size);
        if (result == (int)NativeResult.BufferTooSmall)
        {
            _frameBuffer = new byte[size];
            info.StructSize = (uint)Marshal.SizeOf<NativeVideoFrameInfo>();
            result = handle != 0
                ? im_session_copy_latest_video_frame(handle, ref info, _frameBuffer, ref size, 0, 0)
                : im_copy_latest_video_frame(ref info, _frameBuffer, ref size);
        }
        if (result != 0 || _frameBuffer is null) return null;
        return new VideoFrame(info.Width, info.Height, info.Stride, info.Timestamp100Ns, _frameBuffer);
    }

    internal VideoFrame? GetDeviceOutputFrame(ulong handle, uint width, uint height)
    {
        if (handle == 0) return null;
        var info = new NativeVideoFrameInfo
        {
            StructSize = (uint)Marshal.SizeOf<NativeVideoFrameInfo>(),
        };
        uint size = (uint)(_outputFrameBuffer?.Length ?? 0);
        var result = im_session_copy_latest_video_frame(handle, ref info,
            _outputFrameBuffer, ref size, width, height);
        if (result == (int)NativeResult.BufferTooSmall)
        {
            _outputFrameBuffer = new byte[size];
            info.StructSize = (uint)Marshal.SizeOf<NativeVideoFrameInfo>();
            result = im_session_copy_latest_video_frame(handle, ref info,
                _outputFrameBuffer, ref size, width, height);
        }
        if (result != 0 || _outputFrameBuffer is null) return null;
        return new VideoFrame(info.Width, info.Height, info.Stride,
            info.Timestamp100Ns, _outputFrameBuffer);
    }

    internal Nv12VideoFrame? GetDeviceOutputNv12Frame(ulong handle, uint width,
        uint height)
    {
        if (handle == 0) return null;
        var info = new NativeVideoFrameInfo
        {
            StructSize = (uint)Marshal.SizeOf<NativeVideoFrameInfo>(),
        };
        uint size = (uint)(_outputNv12FrameBuffer?.Length ?? 0);
        var result = im_session_copy_latest_video_frame_nv12(handle, ref info,
            _outputNv12FrameBuffer, ref size, width, height);
        if (result == (int)NativeResult.BufferTooSmall)
        {
            _outputNv12FrameBuffer = new byte[size];
            info.StructSize = (uint)Marshal.SizeOf<NativeVideoFrameInfo>();
            result = im_session_copy_latest_video_frame_nv12(handle, ref info,
                _outputNv12FrameBuffer, ref size, width, height);
        }
        if (result != 0 || _outputNv12FrameBuffer is null ||
            info.PixelFormat != 2)
            return null;
        return new Nv12VideoFrame(info.Width, info.Height, info.Stride,
            info.Timestamp100Ns, _outputNv12FrameBuffer);
    }

    internal AudioPacket? GetDeviceOutputAudioPacket(ulong handle,
        ulong afterSequence)
    {
        if (handle == 0) return null;
        var info = new NativeAudioPacketInfo
        {
            StructSize = (uint)Marshal.SizeOf<NativeAudioPacketInfo>(),
        };
        uint size = (uint)(_outputAudioBuffer?.Length ?? 0);
        var result = im_session_copy_next_audio_packet(handle, afterSequence,
            ref info, _outputAudioBuffer, ref size);
        if (result == (int)NativeResult.BufferTooSmall)
        {
            _outputAudioBuffer = new byte[size];
            info.StructSize = (uint)Marshal.SizeOf<NativeAudioPacketInfo>();
            result = im_session_copy_next_audio_packet(handle, afterSequence,
                ref info, _outputAudioBuffer, ref size);
        }
        if (result == (int)NativeResult.CaptureBackendUnavailable) return null;
        if (result != 0 || _outputAudioBuffer is null || size == 0) return null;
        return new AudioPacket(info.Sequence, info.SampleRate, info.Channels,
            info.BitsPerSample, _outputAudioBuffer.AsSpan(0, checked((int)size)).ToArray());
    }

    private static string GetLastError(string fallback)
    {
        var pointer = im_last_error();
        if (pointer == 0) return fallback;
        var text = Marshal.PtrToStringUni(pointer);
        return string.IsNullOrEmpty(text) ? fallback : TranslateNativeMessage(text);
    }

    private static string TranslateNativeMessage(string text)
    {
        if (string.IsNullOrEmpty(text) ||
            !LocalizationService.EffectiveCulture.TwoLetterISOLanguageName.Equals(
                "ko", StringComparison.OrdinalIgnoreCase))
            return text;

        var translated = text;
        foreach (var (source, target) in NativeKoreanReplacements)
        {
            if (translated.Contains(source, StringComparison.Ordinal))
                translated = translated.Replace(source, target, StringComparison.Ordinal);
        }
        return translated;
    }

    private static readonly (string Source, string Target)[] NativeKoreanReplacements =
    [
        ("投屏停止时未确认 Apple USB 设备恢复普通配置；已释放投屏资源，请重新插拔数据线后再试", "미러링 중지 시 Apple USB 기기의 일반 구성 복원을 확인하지 못했습니다. 리소스는 해제되었으므로 케이블을 다시 연결해 시도하세요."),
        ("未检测到 Apple Mobile Device Support。请安装 Apple Devices 或 iTunes 驱动；有线采集还需要兼容的 USB 过滤驱动。", "Apple Mobile Device Support를 찾을 수 없습니다. Apple Devices 또는 iTunes 드라이버를 설치하세요. 유선 캡처에는 호환 USB 필터 드라이버도 필요합니다."),
        ("Apple Devices 已安装，但后台 USB 服务尚未运行。连接并解锁 iPhone 后应自动启动；若未启动请打开 Apple Devices 修复。", "Apple Devices가 설치되어 있지만 백그라운드 USB 서비스가 실행 중이 아닙니다. iPhone을 연결하고 잠금 해제하면 자동으로 시작되며, 시작되지 않으면 Apple Devices를 열어 복구하세요."),
        ("Apple 配对通道和 libusb 设备枚举可用；开始投屏时将验证隐藏配置访问权限。", "Apple 페어링 채널과 libusb 기기 열거를 사용할 수 있습니다. 미러링 시작 시 숨겨진 구성 접근 권한을 확인합니다."),
        ("Apple 配对通道可用；连接 iPhone 后将检测直接 QuickTime USB 后端。", "Apple 페어링 채널을 사용할 수 있습니다. iPhone 연결 후 직접 QuickTime USB 백엔드를 감지합니다."),
        ("Apple 配对通道与 libusb0 直接采集后端已就绪。", "Apple 페어링 채널과 libusb0 직접 캡처 백엔드가 준비되었습니다."),
        ("，UsbDk 后端尚未探测（开始投屏时才会访问 USB 后端）。", ", UsbDk 백엔드는 아직 탐색되지 않았습니다 (미러링 시작 시 USB 백엔드에 접근)."),
        (" libusb0 运行库文件存在；设备枚举将在开始投屏时进行。", " libusb0 런타임 파일이 확인되었습니다. 기기 열거는 미러링 시작 시 진행됩니다."),
        ("已连接；设备信息可读，配对记录未确认", "연결됨 (기기 정보 읽기 가능, 페어링 기록 미확인)"),
        ("设备已连接，但 Lockdown 拒绝访问：", "기기가 연결되었지만 Lockdown 접근이 거부되었습니다: "),
        ("等待 Apple 设备以 QuickTime 配置重新连接", "Apple 기기가 QuickTime 구성으로 재연결되기를 기다리는 중"),
        ("Apple USB 配置正在切换；本次设备刷新已跳过", "Apple USB 구성 전환 중이므로 이번 기기 새로고침을 건너뛰었습니다"),
        ("Apple USB 服务存在，但 usbmux 端口不可用。", "Apple USB 서비스는 있지만 usbmux 포트를 사용할 수 없습니다."),
        ("已连接 QuickTime 端点，等待 PING", "QuickTime 엔드포인트 연결됨 · PING 대기 중"),
        ("画面帧率不可用，正在重新连接投屏", "화면 프레임률을 사용할 수 없어 미러링을 재연결하는 중"),
        ("核心已在预览初始化期间关闭", "미리보기 초기화 중 코어가 종료되었습니다"),
        ("投屏停止时 USB 资源恢复失败", "미러링 중지 중 USB 리소스 복원 실패"),
        ("正在激活 QuickTime USB 配置", "QuickTime USB 구성 활성화 중"),
        ("已配对；请解锁 iPhone 后重试", "페어링됨 · iPhone 잠금을 해제하고 다시 시도하세요"),
        ("已配对，正在验证设备会话", "페어링됨 · 기기 세션 확인 중"),
        ("等待在 iPhone 上信任此电脑", "iPhone에서 '이 컴퓨터 신뢰' 승인 대기 중"),
        ("Windows 采集 usbmuxd 已就绪。", "Windows 캡처 usbmuxd가 준비되었습니다."),
        (" libusb 用户态运行库不可用。", " libusb 사용자 모드 런타임을 사용할 수 없습니다."),
        ("USB 后端无法打开所选 iPhone：", "USB 백엔드가 선택한 iPhone을 열 수 없습니다: "),
        ("D3D11 预览初始化失败：", "D3D11 미리보기 초기화 실패: "),
        ("EnvironmentInfo 结构版本不匹配", "EnvironmentInfo 구조체 버전 불일치"),
        ("CaptureStatus 结构版本不匹配", "CaptureStatus 구조체 버전 불일치"),
        ("VideoFrameInfo 结构版本不匹配", "VideoFrameInfo 구조체 버전 불일치"),
        ("NV12/P010 缩放视频帧布局无效", "NV12/P010 크기 조정 비디오 프레임 레이아웃이 올바르지 않음"),
        ("NV12/P010 视频帧布局无效", "NV12/P010 비디오 프레임 레이아웃이 올바르지 않음"),
        ("当前没有已连接的预览窗口", "현재 연결된 미리보기 창이 없습니다"),
        ("本地渲染尺寸或帧率参数无效", "로컬 렌더링 크기 또는 프레임률 매개변수가 올바르지 않습니다"),
        ("音量必须位于 0.0 到 1.0 之间", "볼륨은 0.0에서 1.0 사이여야 합니다"),
        ("正在等待首个解码视频帧", "첫 번째 디코딩 비디오 프레임 대기 중"),
        ("初始化核心时发生未知错误", "코어 초기화 중 알 수 없는 오류가 발생했습니다"),
        ("刷新 Apple 设备时发生异常", "Apple 기기 새로고침 중 예외가 발생했습니다"),
        ("读取驱动环境时发生异常", "드라이버 환경 읽기 중 예외가 발생했습니다"),
        ("CaptureOptions 参数无效", "CaptureOptions 매개변수가 올바르지 않습니다"),
        ("，UsbDk 后端可用。", ", UsbDk 백엔드 사용 가능."),
        ("，UsbDk 后端不可用。", ", UsbDk 백엔드 사용 불가."),
        ("当前没有投屏会话", "현재 활성 미러링 세션이 없습니다"),
        ("设备列表缓冲区不足", "기기 목록 버퍼가 부족합니다"),
        ("缩放视频帧参数无效", "크기 조정 비디오 프레임 매개변수가 올바르지 않습니다"),
        ("缩放视频帧尺寸过大", "크기 조정 비디오 프레임 크기가 너무 큽니다"),
        ("初始化 Winsock 失败", "Winsock 초기화 실패"),
        ("视频时间戳指针无效", "비디오 타임스탬프 포인터가 올바르지 않습니다"),
        ("预览窗口句柄无效", "미리보기 창 핸들이 올바르지 않습니다"),
        ("预览圆角参数无效", "미리보기 모서리 둥글기 매개변수가 올바르지 않습니다"),
        ("视频帧尺寸过大", "비디오 프레임 크기가 너무 큽니다"),
        ("已连接并已配对", "연결 및 페어링 완료"),
        ("必须选择 iPhone", "iPhone을 선택해야 합니다"),
        ("count 不能为空", "count는 비어 있을 수 없습니다"),
        ("核心尚未初始化", "코어가 아직 초기화되지 않았습니다"),
        ("正在停止投屏", "미러링 중지 중"),
        ("USB 已连接", "USB 연결됨"),
        ("投屏已停止", "미러링 중지됨"),
        ("投屏已取消", "미러링 취소됨"),
        ("采集失败：", "캡처 실패: "),
        (" 已加载", " 로드됨"),
        ("等待设备", "기기 대기 중"),
        ("未知错误", "알 수 없는 오류"),
        ("投屏中", "미러링 중"),
    ];

    public void Dispose()
    {
        if (!_initialized) return;
        im_shutdown();
        _initialized = false;
    }
}
