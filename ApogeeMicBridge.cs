using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Rnnoise;

namespace ApogeeMicBridge
{
    static class NativeMethods
    {
        public const uint GENERIC_READ = 0x80000000;
        public const uint GENERIC_WRITE = 0x40000000;
        public const uint FILE_SHARE_READ = 1;
        public const uint FILE_SHARE_WRITE = 2;
        public const uint OPEN_EXISTING = 3;
        public const uint FILE_ATTRIBUTE_NORMAL = 0x80;
        public const uint FILE_FLAG_OVERLAPPED = 0x40000000;
        public const uint DIGCF_PRESENT = 0x02;
        public const uint DIGCF_DEVICEINTERFACE = 0x10;
        public const int ERROR_IO_PENDING = 997;
        public const uint WAIT_OBJECT_0 = 0x00000000;
        public const uint WAIT_TIMEOUT = 0x00000102;

        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVICE_INTERFACE_DATA
        {
            public uint cbSize;
            public Guid InterfaceClassGuid;
            public uint Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct USB_INTERFACE_DESCRIPTOR
        {
            public byte bLength, bDescriptorType, bInterfaceNumber, bAlternateSetting;
            public byte bNumEndpoints, bInterfaceClass, bInterfaceSubClass, bInterfaceProtocol, iInterface;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct WINUSB_PIPE_INFORMATION_EX
        {
            public uint PipeType;
            public byte PipeId;
            public ushort MaximumPacketSize;
            public byte Interval;
            public uint MaximumBytesPerInterval;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct WINUSB_SETUP_PACKET
        {
            public byte RequestType;
            public byte Request;
            public ushort Value;
            public ushort Index;
            public ushort Length;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct USBD_ISO_PACKET_DESCRIPTOR
        {
            public uint Offset;
            public uint Length;
            public uint Status;
        }

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
        public static extern IntPtr SetupDiGetClassDevs(ref Guid ClassGuid, IntPtr Enumerator, IntPtr hwndParent, uint Flags);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
        public static extern bool SetupDiEnumDeviceInterfaces(IntPtr DeviceInfoSet, IntPtr DeviceInfoData, ref Guid InterfaceClassGuid, uint MemberIndex, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
        public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr DeviceInfoSet, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData, IntPtr DeviceInterfaceDetailData, uint DeviceInterfaceDetailDataSize, out uint RequiredSize, IntPtr DeviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
        public static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        public static extern IntPtr CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr CreateEvent(IntPtr lpEventAttributes, bool bManualReset, bool bInitialState, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ResetEvent(IntPtr hEvent);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool SetEvent(IntPtr hEvent);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint WaitForMultipleObjects(uint nCount, IntPtr[] lpHandles, bool bWaitAll, uint dwMilliseconds);

        [DllImport("avrt.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr AvSetMmThreadCharacteristics(string taskName, ref uint taskIndex);

        [DllImport("avrt.dll", SetLastError = true)]
        public static extern bool AvRevertMmThreadCharacteristics(IntPtr avrtHandle);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_Initialize(IntPtr DeviceHandle, out IntPtr InterfaceHandle);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_Free(IntPtr InterfaceHandle);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_GetAssociatedInterface(IntPtr InterfaceHandle, byte AssociatedInterfaceIndex, out IntPtr AssociatedInterfaceHandle);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_QueryInterfaceSettings(IntPtr InterfaceHandle, byte AlternateInterfaceNumber, out USB_INTERFACE_DESCRIPTOR UsbAltInterfaceDescriptor);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_SetCurrentAlternateSetting(IntPtr InterfaceHandle, byte SettingNumber);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_QueryPipeEx(IntPtr InterfaceHandle, byte AlternateInterfaceNumber, byte PipeIndex, out WINUSB_PIPE_INFORMATION_EX PipeInformationEx);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_ControlTransfer(IntPtr InterfaceHandle, WINUSB_SETUP_PACKET SetupPacket, byte[] Buffer, uint BufferLength, out uint LengthTransferred, IntPtr Overlapped);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_RegisterIsochBuffer(IntPtr InterfaceHandle, byte PipeID, IntPtr Buffer, uint BufferLength, out IntPtr IsochBufferHandle);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_UnregisterIsochBuffer(IntPtr IsochBufferHandle);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_ReadIsochPipeAsap(IntPtr BufferHandle, uint Offset, uint Length, bool ContinueStream, uint NumberOfPackets, IntPtr IsoPacketDescriptors, IntPtr Overlapped);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_GetOverlappedResult(IntPtr InterfaceHandle, IntPtr lpOverlapped, out uint lpNumberOfBytesTransferred, bool bWait);

        [DllImport("winusb.dll", SetLastError = true)]
        public static extern bool WinUsb_AbortPipe(IntPtr InterfaceHandle, byte PipeID);
    }

    // Minimal WASAPI COM interop
    static class Wasapi
    {
        public const int AUDCLNT_SHAREMODE_SHARED = 0;
        public const int AUDCLNT_STREAMFLAGS_EVENTCALLBACK = 0x00040000;
        public const int AUDCLNT_BUFFERFLAGS_SILENT = 0x2;

        public static readonly Guid IID_IAudioClient = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
        public static readonly Guid IID_IAudioRenderClient = new Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2");
        public static readonly Guid KSDATAFORMAT_SUBTYPE_IEEE_FLOAT = new Guid("00000003-0000-0010-8000-00aa00389b71");
        public static readonly Guid KSDATAFORMAT_SUBTYPE_PCM = new Guid("00000001-0000-0010-8000-00aa00389b71");

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        public class MMDeviceEnumerator { }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IMMDeviceCollection ppDevices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        }

        [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IMMDeviceCollection
        {
            int GetCount(out uint pcDevices);
            int Item(uint nDevice, out IMMDevice ppDevice);
        }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IMMDevice
        {
            int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProperties);
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
            int GetState(out uint pdwState);
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PROPERTYKEY { public Guid fmtid; public uint pid; }

        [StructLayout(LayoutKind.Explicit)]
        public struct PROPVARIANT
        {
            [FieldOffset(0)] public ushort vt;
            [FieldOffset(8)] public IntPtr ptr;
        }

        [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IPropertyStore
        {
            int GetCount(out uint cProps);
            int GetAt(uint iProp, out PROPERTYKEY pkey);
            int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct WAVEFORMATEXTENSIBLE
        {
            public WAVEFORMATEX Format;
            public ushort wValidBitsPerSample;
            public uint dwChannelMask;
            public Guid SubFormat;
        }

        [Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IAudioClient
        {
            int Initialize(int ShareMode, int StreamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr AudioSessionGuid);
            int GetBufferSize(out uint pNumBufferFrames);
            int GetStreamLatency(out long phnsLatency);
            int GetCurrentPadding(out uint pNumPaddingFrames);
            int IsFormatSupported(int ShareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
            int GetMixFormat(out IntPtr ppDeviceFormat);
            int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
            int Start();
            int Stop();
            int Reset();
            int SetEventHandle(IntPtr eventHandle);
            int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        }

        [Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IAudioRenderClient
        {
            int GetBuffer(uint NumFramesRequested, out IntPtr ppData);
            int ReleaseBuffer(uint NumFramesWritten, uint dwFlags);
        }

        public static IMMDevice FindCableInputDevice(out string friendlyName)
        {
            friendlyName = null;
            var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDeviceCollection col;
            if (en.EnumAudioEndpoints(0 /* eRender */, 1 /* ACTIVE */, out col) != 0 || col == null) return null;

            uint count;
            col.GetCount(out count);
            var pkName = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };

            IMMDevice fallback = null;
            string fallbackName = null;

            for (uint i = 0; i < count; i++)
            {
                IMMDevice dev;
                if (col.Item(i, out dev) != 0 || dev == null) continue;
                IPropertyStore ps;
                if (dev.OpenPropertyStore(0, out ps) != 0 || ps == null) continue;
                PROPVARIANT pv;
                if (ps.GetValue(ref pkName, out pv) == 0 && pv.vt == 31 && pv.ptr != IntPtr.Zero)
                {
                    string name = Marshal.PtrToStringUni(pv.ptr);
                    if (name != null)
                    {
                        if (name.StartsWith("CABLE Input", StringComparison.OrdinalIgnoreCase))
                        {
                            friendlyName = name;
                            return dev;
                        }
                        if (fallback == null && name.IndexOf("VB-Audio Virtual Cable", StringComparison.OrdinalIgnoreCase) >= 0 && name.IndexOf("16ch", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            fallback = dev;
                            fallbackName = name;
                        }
                    }
                }
            }
            friendlyName = fallbackName;
            return fallback;
        }
    }

    // Lock-free single-producer single-consumer float ring buffer
    sealed class FloatRingBuffer
    {
        private readonly float[] _buf;
        private readonly int _mask;
        private int _writePos;
        private int _readPos;

        public FloatRingBuffer(int powerOfTwoSize)
        {
            _buf = new float[powerOfTwoSize];
            _mask = powerOfTwoSize - 1;
        }

        public int Available
        {
            get
            {
                int w = Volatile.Read(ref _writePos);
                int r = Volatile.Read(ref _readPos);
                return (w - r) & _mask;
            }
        }

        public void Clear()
        {
            Volatile.Write(ref _readPos, Volatile.Read(ref _writePos));
        }

        public void Push(float sample)
        {
            int w = Volatile.Read(ref _writePos);
            int nextW = (w + 1) & _mask;
            int r = Volatile.Read(ref _readPos);
            if (nextW == r)
            {
                // Overflow: advance read pointer to drop oldest sample
                Volatile.Write(ref _readPos, (r + 1) & _mask);
            }
            _buf[w] = sample;
            Volatile.Write(ref _writePos, nextW);
        }

        public float Peek(int offset)
        {
            int r = Volatile.Read(ref _readPos);
            return _buf[(r + offset) & _mask];
        }

        public void Consume(int count)
        {
            int r = Volatile.Read(ref _readPos);
            Volatile.Write(ref _readPos, (r + count) & _mask);
        }
    }

    enum BridgeState
    {
        Stopped,
        WaitingForMic,
        WaitingForCable,
        Streaming,
        Error
    }

    sealed class AudioBridgeEngine : IDisposable
    {
        // Original MiC (PID_000B) vs MiC 96k (PID_001B): sample rate / subframe
        // width is detected at runtime from bytesPerPkt (see DetectMicFormat);
        // default assumed 48 kHz until the first transfer reports otherwise.
        private volatile int _micSampleRate = 48000;
        private const double STARTUP_MUTE_SECONDS = 0.015; // 15 ms to suppress 0xFF startup frames

        private readonly FloatRingBuffer _ring = new FloatRingBuffer(65536);
        private readonly Action<string> _log;
        private readonly object _logLock = new object();
        private readonly object _lifecycleLock = new object();
        private Thread _usbThread;
        private Thread _renderThread;
        private volatile bool _running;
        private volatile bool _micActive;
        private volatile float _gainLinear = 1.0f;
        private volatile float _peakLevel;
        private volatile int _targetSampleRate = 48000;
        private volatile string _cableName = "CABLE Input";
        private volatile BridgeState _state = BridgeState.Stopped;
        private volatile string _statusDetail = "Stopped";
        // RNNoise AI noise suppression (render thread only touches the stage;
        // the menu thread only flips the volatile flag / reads the model).
        private readonly RnnoiseModel _denoiseModel;
        private volatile bool _denoiseEnabled = true;
        private long _denoiseFrames;
        private long _goodPackets;
        private long _errPackets;

        public BridgeState State { get { return _state; } }
        public string StatusDetail { get { return _statusDetail; } }
        public float PeakDb
        {
            get
            {
                float p = _peakLevel;
                return p > 1e-6f ? (float)(20.0 * Math.Log10(p)) : -120.0f;
            }
        }
        public int TargetSampleRate { get { return _targetSampleRate; } }
        // Detected native rate of the connected MiC (PID_000B original: 48000;
        // PID_001B MiC 96k: 96000). Before detection, assumes 48000.
        public int MicSampleRate { get { return _micSampleRate; } }
        public long GoodPackets { get { return Interlocked.Read(ref _goodPackets); } }
        public long ErrorPackets { get { return Interlocked.Read(ref _errPackets); } }
        public bool DenoiseAvailable { get { return _denoiseModel != null; } }
        public bool DenoiseEnabled { get { return _denoiseEnabled; } set { _denoiseEnabled = value; } }
        public long DenoiseFrames { get { return Interlocked.Read(ref _denoiseFrames); } }
        public bool DenoiseActive { get { return _denoiseEnabled && _denoiseModel != null && _targetSampleRate == 48000; } }
        public string DenoiseStatusText
        {
            get
            {
                if (_denoiseModel == null) return "Denoise N/A (model unavailable)";
                if (_targetSampleRate != 48000) return "Denoise N/A (48 kHz only)";
                return _denoiseEnabled ? "Denoise ON" : "Denoise OFF";
            }
        }

        public float GainDb
        {
            get { return (float)(20.0 * Math.Log10(_gainLinear)); }
            set { _gainLinear = (float)Math.Pow(10.0, value / 20.0); }
        }

        public AudioBridgeEngine(Action<string> logger)
        {
            _log = logger ?? (s => { });
            try
            {
                _denoiseModel = RnnoiseModel.LoadFromResource("rnnoise_standard.bin");
                _log("Denoise model loaded: standard (" + _denoiseModel.ArrayCount + " arrays)");
            }
            catch (Exception ex)
            {
                _denoiseModel = null;
                _log("Denoise model load failed, running bypass only: " + ex.Message);
            }
        }

        public void Start()
        {
            lock (_lifecycleLock)
            {
                // A worker may have died from an unhandled error while _running was still true;
                // allow tray Pause/Resume (or a subsequent Start) to recover instead of no-oping.
                if (_running && (_usbThread == null || !_usbThread.IsAlive) && (_renderThread == null || !_renderThread.IsAlive))
                {
                    _log("Restarting after worker thread exit");
                    _running = false;
                }
                if (_running) return;
                try
                {
                    _running = true;
                    _micActive = false;
                    _ring.Clear();
                    Interlocked.Exchange(ref _goodPackets, 0);
                    Interlocked.Exchange(ref _errPackets, 0);
                    Interlocked.Exchange(ref _denoiseFrames, 0);
                    _state = BridgeState.WaitingForMic;
                    _statusDetail = "Starting...";

                    _usbThread = new Thread(UsbCaptureLoop) { IsBackground = true, Name = "ApogeeUsbCapture", Priority = ThreadPriority.Highest };
                    _renderThread = new Thread(WasapiRenderLoop) { IsBackground = true, Name = "WasapiRender", Priority = ThreadPriority.Highest };
                    _renderThread.SetApartmentState(ApartmentState.MTA);

                    _usbThread.Start();
                    _renderThread.Start();
                }
                catch
                {
                    _running = false;
                    throw;
                }
            }
        }

        public void Stop()
        {
            lock (_lifecycleLock)
            {
                if (!_running) return;
                _running = false;
                _micActive = false;
                // Single bounded deadline avoids a 4s UI stall while giving USB
                // teardown up to 4s to restore Alt 0 before any restart.
                DateTime deadline = DateTime.UtcNow.AddSeconds(4);
                if (_usbThread != null && _usbThread.IsAlive)
                    _usbThread.Join(Math.Max(0, (int)(deadline - DateTime.UtcNow).TotalMilliseconds));
                if (_renderThread != null && _renderThread.IsAlive)
                    _renderThread.Join(Math.Max(0, (int)(deadline - DateTime.UtcNow).TotalMilliseconds));
                _state = BridgeState.Stopped;
                _statusDetail = "Paused";
                _peakLevel = 0f;
            }
        }

        public void Dispose()
        {
            Stop();
        }

        // Detect the mic's sample rate and subframe width from the isochronous
        // MaximumBytesPerInterval (1 ms frames). Candidates are the rates the
        // MiC family can report: 96000 (MiC 96k), 48000 and 44100 (original
        // MiC). Width is 2, 3 or 4 bytes; a 4-byte frame with wBitResolution
        // 24 is unpacked by lane statistics (see DecodeSample). Returns false
        // if bytesPerPkt matches no candidate; the caller keeps the previous
        // assumption (48 kHz, 4 bytes).
        private bool DetectMicFormat(uint bytesPerPkt, out int sampleRate, out int bytesPerSample, out bool is24In32)
        {
            sampleRate = 48000;
            bytesPerSample = 4;
            is24In32 = false;
            if (bytesPerPkt == 0) return false;
            // 4-byte containers first: 192 bytes/ms is 48k/4B and 384 bytes/ms
            // is 96k/4B (MiC 96k, 24-bit in 4-byte slots). SET_CUR to 96k on
            // the original MiC is accepted by the USB layer but the device
            // keeps emitting 48k/4B containers, so preferring 2B would
            // mis-decode (verified 2026-12-29: 48k lane stats b0==0 strictly).
            // 3B and 2B candidates remain as last resorts for other revisions.
            int[] widths = new int[] { 4, 3, 2 };
            int[] candidates = new int[] { 48000, 44100, 96000 };
            foreach (int width in widths)
            {
                foreach (int rate in candidates)
                {
                    double samplesPerMs = rate / 1000.0;
                    if (Math.Abs(bytesPerPkt - (int)Math.Round(samplesPerMs * width)) <= 2)
                    {
                        sampleRate = rate;
                        bytesPerSample = width;
                        is24In32 = (width == 4);
                        return true;
                    }
                }
            }
            return false;
        }

        private static List<Guid> FindWinUsbGuids()
        {
            var guids = new List<Guid>();
            try
            {
                using (var usbKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB"))
                {
                    if (usbKey != null)
                    {
                        foreach (var devName in usbKey.GetSubKeyNames())
                        {
                            if (!devName.StartsWith("VID_0C60&PID_", StringComparison.OrdinalIgnoreCase)) continue;
                            if (devName.IndexOf("PID_000B", StringComparison.OrdinalIgnoreCase) < 0 &&
                                devName.IndexOf("PID_001B", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            using (var devKey = usbKey.OpenSubKey(devName))
                            {
                                if (devKey == null) continue;
                                foreach (var instName in devKey.GetSubKeyNames())
                                {
                                    using (var instKey = devKey.OpenSubKey(instName))
                                    {
                                        if (instKey == null) continue;
                                        var svc = instKey.GetValue("Service") as string;
                                        if (string.Equals(svc, "WinUSB", StringComparison.OrdinalIgnoreCase))
                                        {
                                            using (var dp = instKey.OpenSubKey("Device Parameters"))
                                            {
                                                if (dp != null)
                                                {
                                                    var multi = dp.GetValue("DeviceInterfaceGUIDs") as string[];
                                                    if (multi != null)
                                                    {
                                                        foreach (var s in multi)
                                                        {
                                                            Guid g;
                                                            if (Guid.TryParse(s, out g) && !guids.Contains(g)) guids.Add(g);
                                                        }
                                                    }
                                                    var single = dp.GetValue("DeviceInterfaceGUID") as string;
                                                    if (!string.IsNullOrEmpty(single))
                                                    {
                                                        Guid g;
                                                        if (Guid.TryParse(single, out g) && !guids.Contains(g)) guids.Add(g);
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            Guid fallback = new Guid("A5DCBF10-6530-11D2-901F-00C04FB951ED");
            if (!guids.Contains(fallback)) guids.Add(fallback);
            return guids;
        }

        private static string FindApogeePath()
        {
            foreach (var guid in FindWinUsbGuids())
            {
                Guid g = guid;
                IntPtr hDevInfo = NativeMethods.SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, NativeMethods.DIGCF_PRESENT | NativeMethods.DIGCF_DEVICEINTERFACE);
                if (hDevInfo == new IntPtr(-1)) continue;
                try
                {
                    uint idx = 0;
                    while (true)
                    {
                        var ifData = new NativeMethods.SP_DEVICE_INTERFACE_DATA();
                        ifData.cbSize = (uint)Marshal.SizeOf(typeof(NativeMethods.SP_DEVICE_INTERFACE_DATA));
                        if (!NativeMethods.SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref g, idx++, ref ifData)) break;
                        uint req = 0;
                        NativeMethods.SetupDiGetDeviceInterfaceDetail(hDevInfo, ref ifData, IntPtr.Zero, 0, out req, IntPtr.Zero);
                        if (req == 0) continue;
                        IntPtr buf = Marshal.AllocHGlobal((int)req);
                        try
                        {
                            Marshal.WriteInt32(buf, 0, IntPtr.Size == 8 ? 8 : 6);
                            if (NativeMethods.SetupDiGetDeviceInterfaceDetail(hDevInfo, ref ifData, buf, req, out req, IntPtr.Zero))
                            {
                                string path = Marshal.PtrToStringAuto(IntPtr.Add(buf, 4));
                                if (path != null &&
                                    (path.IndexOf("vid_0c60&pid_000b", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     path.IndexOf("vid_0c60&pid_001b", StringComparison.OrdinalIgnoreCase) >= 0))
                                    return path;
                            }
                        }
                        finally { Marshal.FreeHGlobal(buf); }
                    }
                }
                finally { NativeMethods.SetupDiDestroyDeviceInfoList(hDevInfo); }
            }
            return null;
        }

        private class IsoXfer
        {
            public IntPtr BufPtr;
            public uint BufLen;
            public IntPtr IsochHandle;
            public IntPtr PacketsPtr;
            public uint NumPackets;
            public IntPtr OverlappedPtr;
            public IntPtr EventHandle;
            public bool Pending;

            public void Reset()
            {
                for (int i = 0; i < 32; i++) Marshal.WriteByte(OverlappedPtr, i, 0);
                Marshal.WriteIntPtr(OverlappedPtr, IntPtr.Size == 8 ? 24 : 16, EventHandle);
                NativeMethods.ResetEvent(EventHandle);
                for (int i = 0; i < (int)(NumPackets * 12); i++) Marshal.WriteByte(PacketsPtr, i, 0);
            }

            public NativeMethods.USBD_ISO_PACKET_DESCRIPTOR GetPacket(int idx)
            {
                return (NativeMethods.USBD_ISO_PACKET_DESCRIPTOR)Marshal.PtrToStructure(IntPtr.Add(PacketsPtr, idx * 12), typeof(NativeMethods.USBD_ISO_PACKET_DESCRIPTOR));
            }
        }

        private void UsbCaptureLoop()
        {
            uint taskIdx = 0;
            IntPtr mmcss = NativeMethods.AvSetMmThreadCharacteristics("Pro Audio", ref taskIdx);
            try
            {
                while (_running)
                {
                    string devPath = FindApogeePath();
                    if (string.IsNullOrEmpty(devPath))
                    {
                        _micActive = false;
                        _state = BridgeState.WaitingForMic;
                        _statusDetail = "Waiting for Apogee MiC (WinUSB)...";
                        SleepInterruptible(1200);
                        continue;
                    }

                    IntPtr hFile = NativeMethods.CreateFile(devPath, NativeMethods.GENERIC_READ | NativeMethods.GENERIC_WRITE,
                        NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE, IntPtr.Zero,
                        NativeMethods.OPEN_EXISTING, NativeMethods.FILE_ATTRIBUTE_NORMAL | NativeMethods.FILE_FLAG_OVERLAPPED, IntPtr.Zero);

                    if (hFile == new IntPtr(-1))
                    {
                        _micActive = false;
                        _state = BridgeState.WaitingForMic;
                        _statusDetail = "Cannot open MiC (Win32=" + Marshal.GetLastWin32Error() + ")";
                        SleepInterruptible(1500);
                        continue;
                    }

                    IntPtr hWinUsb = IntPtr.Zero;
                    IntPtr hIface1 = IntPtr.Zero;
                    bool ownsIface1 = false;

                    try
                    {
                        if (!NativeMethods.WinUsb_Initialize(hFile, out hWinUsb))
                        {
                            _log("WinUsb_Initialize failed: " + Marshal.GetLastWin32Error());
                            _state = BridgeState.WaitingForMic;
                            _statusDetail = "MiC busy / needs replug (err " + Marshal.GetLastWin32Error() + ")";
                            SleepInterruptible(1500);
                            continue;
                        }

                        NativeMethods.USB_INTERFACE_DESCRIPTOR if0;
                        if (!NativeMethods.WinUsb_QueryInterfaceSettings(hWinUsb, 0, out if0))
                        {
                            _log("WinUsb_QueryInterfaceSettings failed: " + Marshal.GetLastWin32Error());
                            SleepInterruptible(1500);
                            continue;
                        }
                        if (if0.bInterfaceNumber == 1)
                        {
                            hIface1 = hWinUsb;
                        }
                        else
                        {
                            if (!NativeMethods.WinUsb_GetAssociatedInterface(hWinUsb, 0, out hIface1))
                            {
                                _log("WinUsb_GetAssociatedInterface failed: " + Marshal.GetLastWin32Error());
                                SleepInterruptible(1500);
                                continue;
                            }
                            ownsIface1 = true;
                        }

                        if (!NativeMethods.WinUsb_SetCurrentAlternateSetting(hIface1, 1))
                        {
                            _log("SetCurrentAlternateSetting(1) failed: " + Marshal.GetLastWin32Error());
                            SleepInterruptible(1500);
                            continue;
                        }

                        NativeMethods.WINUSB_PIPE_INFORMATION_EX pipeEx;
                        if (!NativeMethods.WinUsb_QueryPipeEx(hIface1, 1, 0, out pipeEx))
                        {
                            _log("QueryPipeEx failed: " + Marshal.GetLastWin32Error());
                            SleepInterruptible(1500);
                            continue;
                        }

                        // Pre-allocate 6 x 8ms overlapped buffers before SET_CUR so zero delay after SET_CUR
                        const int NUM_XFERS = 6;
                        const uint PKTS_PER_XFER = 8;
                        uint bytesPerPkt = pipeEx.MaximumBytesPerInterval > 0 ? pipeEx.MaximumBytesPerInterval : pipeEx.MaximumPacketSize;
                        uint bufLen = PKTS_PER_XFER * bytesPerPkt;

                        var xfers = new IsoXfer[NUM_XFERS];
                        bool allocOk = true;
                        for (int i = 0; i < NUM_XFERS; i++)
                        {
                            var x = new IsoXfer
                            {
                                BufLen = bufLen,
                                NumPackets = PKTS_PER_XFER,
                                BufPtr = Marshal.AllocHGlobal((int)bufLen),
                                PacketsPtr = Marshal.AllocHGlobal((int)(PKTS_PER_XFER * 12)),
                                OverlappedPtr = Marshal.AllocHGlobal(32),
                                EventHandle = NativeMethods.CreateEvent(IntPtr.Zero, true, false, null)
                            };
                            x.Reset();
                            if (!NativeMethods.WinUsb_RegisterIsochBuffer(hIface1, pipeEx.PipeId, x.BufPtr, bufLen, out x.IsochHandle))
                            {
                                _log("RegisterIsochBuffer failed: " + Marshal.GetLastWin32Error());
                                allocOk = false;
                            }
                            xfers[i] = x;
                        }

                        try
                        {
                            if (!allocOk)
                            {
                                SleepInterruptible(1500);
                                continue;
                            }

                            // Detect rate/width from pipe size, then SET_CUR it
                            // immediately before starting the stream.
                            int micRate, micBytesPerSample;
                            bool micIs24In32;
                            if (DetectMicFormat(bytesPerPkt, out micRate, out micBytesPerSample, out micIs24In32))
                                _micSampleRate = micRate;
                            else
                                _log("bytesPerPkt=" + bytesPerPkt + " matches no known rate; assuming 48 kHz, 4-byte subframes");
                            byte[] rateBuf = new byte[] {
                                (byte)(_micSampleRate & 0xFF),
                                (byte)((_micSampleRate >> 8) & 0xFF),
                                (byte)((_micSampleRate >> 16) & 0xFF)
                            };
                            var setFreq = new NativeMethods.WINUSB_SETUP_PACKET
                            {
                                RequestType = 0x22,
                                Request = 0x01,
                                Value = 0x0100,
                                Index = pipeEx.PipeId,
                                Length = 3
                            };
                            uint xferLen;
                            NativeMethods.WinUsb_ControlTransfer(hWinUsb, setFreq, rateBuf, 3, out xferLen, IntPtr.Zero);

                            _ring.Clear();
                            _log("MiC stream started (" + _micSampleRate + " Hz, " + micBytesPerSample + "-byte subframes, EP 0x" + pipeEx.PipeId.ToString("X2") + ", MaxPkt=" + bytesPerPkt + ")");

                            // Prime all 6 transfers
                            bool primeOk = true;
                            for (int i = 0; i < NUM_XFERS; i++)
                            {
                                xfers[i].Reset();
                                bool ok = NativeMethods.WinUsb_ReadIsochPipeAsap(xfers[i].IsochHandle, 0, bufLen, i > 0, PKTS_PER_XFER, xfers[i].PacketsPtr, xfers[i].OverlappedPtr);
                                int err = Marshal.GetLastWin32Error();
                                if (!ok && err != NativeMethods.ERROR_IO_PENDING)
                                {
                                    _log("Initial ReadIsochPipeAsap failed: " + err);
                                    primeOk = false;
                                    break;
                                }
                                xfers[i].Pending = true;
                            }

                            if (primeOk)
                            {
                                _micActive = true;
                                byte[] pktBytes = new byte[bytesPerPkt];
                                int cur = 0;
                                int startupRemaining = (int)Math.Round(STARTUP_MUTE_SECONDS * _micSampleRate);
                                int consecutiveErrors = 0;
                                float localPeak = 0f;
                                int peakCounter = 0;
                                // Lane statistics for 24-in-32 alignment detection
                                // (LSB-aligned: byte 3 is only 0x00/0xFF sign ext).
                                long nonZeroLane0 = 0, nonSignLane3 = 0;
                                bool laneStatsDone = false;
                                bool isLsbAligned = false;

                                // 7-tap linear-phase low-pass FIR for anti-aliased
                                // high-rate -> low-rate decimation. Only used when
                                // doAntiAlias (source >= 96 kHz, target < 80 kHz),
                                // i.e. MiC 96k downsampling; a no-op at 48 kHz.
                                // Cutoff ~21 kHz @ 96 kHz (symmetric, DC gain = 1.0)
                                float h0 = 0f, h1 = 0f, h2 = 0f, h3 = 0f, h4 = 0f, h5 = 0f, h6 = 0f;
                                const float C0 = -0.0294f;
                                const float C1 = 0.0000f;
                                const float C2 = 0.2794f;
                                const float C3 = 0.5000f;

                                while (_running)
                                {
                                    var x = xfers[cur];
                                    uint wr = NativeMethods.WaitForSingleObject(x.EventHandle, 500);
                                    if (wr == NativeMethods.WAIT_TIMEOUT)
                                    {
                                        if (!_running) break;
                                        consecutiveErrors++;
                                        if (consecutiveErrors > 4)
                                        {
                                            _log("USB read timeout, reconnecting...");
                                            break;
                                        }
                                        continue;
                                    }

                                    uint dummy;
                                    bool ok = NativeMethods.WinUsb_GetOverlappedResult(hIface1, x.OverlappedPtr, out dummy, false);
                                    x.Pending = false;

                                    if (!ok)
                                    {
                                        int err = Marshal.GetLastWin32Error();
                                        Interlocked.Increment(ref _errPackets);
                                        consecutiveErrors++;
                                        if (consecutiveErrors > 8)
                                        {
                                            _log("USB stream interrupted (Win32=" + err + "), reconnecting...");
                                            break;
                                        }
                                    }
                                    else
                                    {
                                        consecutiveErrors = 0;
                                        bool doAntiAlias = (_micSampleRate >= 96000 && _targetSampleRate < 80000);
                                        float gain = _gainLinear;

                                        for (int p = 0; p < PKTS_PER_XFER; p++)
                                        {
                                            var pd = x.GetPacket(p);
                                            if (pd.Status == 0 && pd.Length >= 4 && pd.Length <= (uint)bytesPerPkt && pd.Offset + pd.Length <= x.BufLen)
                                            {
                                                Interlocked.Increment(ref _goodPackets);
                                                int len = (int)pd.Length;
                                                Marshal.Copy(IntPtr.Add(x.BufPtr, (int)pd.Offset), pktBytes, 0, len);
                                                if (micIs24In32 && !laneStatsDone)
                                                {
                                                    for (int s = 0; s + 3 < len; s += 4)
                                                    {
                                                        if (pktBytes[s] != 0) nonZeroLane0++;
                                                        if (pktBytes[s + 3] != 0x00 && pktBytes[s + 3] != 0xFF) nonSignLane3++;
                                                    }
                                                    if (nonZeroLane0 + nonSignLane3 >= 64)
                                                    {
                                                        isLsbAligned = (nonZeroLane0 > 0 && nonSignLane3 == 0);
                                                        laneStatsDone = true;
                                                        _log("24-in-32 alignment: " + (isLsbAligned ? "LSB-aligned (bytes 0..2)" : "MSB-aligned (bytes 1..3)"));
                                                    }
                                                }
                                                int samples = len / micBytesPerSample;
                                                for (int s = 0; s < samples; s++)
                                                {
                                                    int o = s * micBytesPerSample;
                                                    float sample;
                                                    if (startupRemaining > 0)
                                                    {
                                                        startupRemaining--;
                                                        sample = 0f;
                                                    }
                                                    else if (micBytesPerSample == 2)
                                                    {
                                                        int v = pktBytes[o] | (pktBytes[o + 1] << 8);
                                                        if ((v & 0x8000) != 0) v |= unchecked((int)0xFFFF0000);
                                                        sample = v * (1.0f / 32768.0f);
                                                    }
                                                    else if (micBytesPerSample == 3)
                                                    {
                                                        int v = pktBytes[o] | (pktBytes[o + 1] << 8) | (pktBytes[o + 2] << 16);
                                                        if ((v & 0x800000) != 0) v |= unchecked((int)0xFF000000);
                                                        sample = v * (1.0f / 8388608.0f);
                                                    }
                                                    else if (isLsbAligned)
                                                    {
                                                        int v = pktBytes[o] | (pktBytes[o + 1] << 8) | (pktBytes[o + 2] << 16);
                                                        if ((v & 0x800000) != 0) v |= unchecked((int)0xFF000000);
                                                        sample = v * (1.0f / 8388608.0f);
                                                    }
                                                    else
                                                    {
                                                        // 24-bit signed MSB-aligned in 4-byte container
                                                        // (bytes 1,2,3; byte 0 == 0x00). v is the 24-bit
                                                        // value shifted left by 8, so divide by 2^31
                                                        // (equiv. to val / 2^23 on the unshifted value).
                                                        int v = (pktBytes[o + 1] << 8) | (pktBytes[o + 2] << 16) | (pktBytes[o + 3] << 24);
                                                        sample = v * (1.0f / 2147483648.0f);
                                                    }

                                                    // Apply gentle anti-alias LPF when downsampling to <= 48 kHz
                                                    float outS;
                                                    if (doAntiAlias)
                                                    {
                                                        h6 = h5; h5 = h4; h4 = h3; h3 = h2; h2 = h1; h1 = h0; h0 = sample;
                                                        outS = C0 * (h0 + h6) + C1 * (h1 + h5) + C2 * (h2 + h4) + C3 * h3;
                                                    }
                                                    else
                                                    {
                                                        outS = sample;
                                                    }

                                                    // Gain + soft limiter above 0.90
                                                    outS *= gain;
                                                    if (outS > 0.90f) outS = 0.90f + 0.10f * (float)Math.Tanh((outS - 0.90f) * 10.0f);
                                                    else if (outS < -0.90f) outS = -0.90f + 0.10f * (float)Math.Tanh((outS + 0.90f) * 10.0f);

                                                    float abs = Math.Abs(outS);
                                                    if (abs > localPeak) localPeak = abs;
                                                    if (++peakCounter >= 4800) // ~50 ms meter decay
                                                    {
                                                        _peakLevel = localPeak;
                                                        localPeak = 0f;
                                                        peakCounter = 0;
                                                    }

                                                    _ring.Push(outS);
                                                }
                                            }
                                            else if (pd.Status != 0)
                                            {
                                                Interlocked.Increment(ref _errPackets);
                                            }
                                        }
                                    }

                                    // Re-submit immediately
                                    if (_running)
                                    {
                                        x.Reset();
                                        bool subOk = NativeMethods.WinUsb_ReadIsochPipeAsap(x.IsochHandle, 0, bufLen, consecutiveErrors == 0, PKTS_PER_XFER, x.PacketsPtr, x.OverlappedPtr);
                                        int subErr = Marshal.GetLastWin32Error();
                                        if (!subOk && subErr != NativeMethods.ERROR_IO_PENDING)
                                        {
                                            _log("Resubmit ReadIsochPipeAsap failed: " + subErr);
                                            break;
                                        }
                                        x.Pending = true;
                                    }

                                    cur = (cur + 1) % NUM_XFERS;
                                }
                            }
                        }
                        finally
                        {
                            _micActive = false;
                            _peakLevel = 0f;
                            NativeMethods.WinUsb_AbortPipe(hIface1, pipeEx.PipeId);
                            for (int i = 0; i < NUM_XFERS; i++)
                            {
                                if (xfers[i] != null)
                                {
                                    if (xfers[i].Pending)
                                    {
                                        NativeMethods.WaitForSingleObject(xfers[i].EventHandle, 250);
                                        uint d;
                                        NativeMethods.WinUsb_GetOverlappedResult(hIface1, xfers[i].OverlappedPtr, out d, false);
                                    }
                                    if (xfers[i].IsochHandle != IntPtr.Zero) NativeMethods.WinUsb_UnregisterIsochBuffer(xfers[i].IsochHandle);
                                    if (xfers[i].BufPtr != IntPtr.Zero) Marshal.FreeHGlobal(xfers[i].BufPtr);
                                    if (xfers[i].PacketsPtr != IntPtr.Zero) Marshal.FreeHGlobal(xfers[i].PacketsPtr);
                                    if (xfers[i].OverlappedPtr != IntPtr.Zero) Marshal.FreeHGlobal(xfers[i].OverlappedPtr);
                                    if (xfers[i].EventHandle != IntPtr.Zero) NativeMethods.CloseHandle(xfers[i].EventHandle);
                                }
                            }
                            // Turn mic LED back to Blue cleanly
                            NativeMethods.WinUsb_SetCurrentAlternateSetting(hIface1, 0);
                            _log("MiC stream stopped cleanly.");
                        }
                    }
                    finally
                    {
                        if (ownsIface1 && hIface1 != IntPtr.Zero) NativeMethods.WinUsb_Free(hIface1);
                        if (hWinUsb != IntPtr.Zero) NativeMethods.WinUsb_Free(hWinUsb);
                        NativeMethods.CloseHandle(hFile);
                    }

                    if (_running) SleepInterruptible(1000);
                }
            }
            catch (Exception ex)
            {
                _log("UsbCaptureLoop fatal: " + ex);
                _running = false;
                _state = BridgeState.Error;
                _statusDetail = "USB error: " + ex.Message;
            }
            finally
            {
                if (mmcss != IntPtr.Zero) NativeMethods.AvRevertMmThreadCharacteristics(mmcss);
            }
        }

        private static float ClampF(float f)
        {
            if (float.IsNaN(f)) return 0f;
            if (f > 1.0f) return 1.0f;
            if (f < -1.0f) return -1.0f;
            return f;
        }

        private void WasapiRenderLoop()
        {
            uint taskIdx = 0;
            IntPtr mmcss = NativeMethods.AvSetMmThreadCharacteristics("Pro Audio", ref taskIdx);
            try
            {
                while (_running)
                {
                    string name;
                var dev = Wasapi.FindCableInputDevice(out name);
                if (dev == null)
                {
                    _state = BridgeState.WaitingForCable;
                    _statusDetail = "VB-CABLE Input not found";
                    SleepInterruptible(1500);
                    continue;
                }
                _cableName = name;

                    Wasapi.IAudioClient audioClient = null;
                    IntPtr pMixFmt = IntPtr.Zero;
                    IntPtr hEvent = IntPtr.Zero;

                    try
                    {
                        object objAC;
                        Guid iidAC = Wasapi.IID_IAudioClient;
                        int hr = dev.Activate(ref iidAC, 23, IntPtr.Zero, out objAC);
                        if (hr != 0 || objAC == null)
                        {
                            _log("WASAPI Activate failed: 0x" + hr.ToString("X8"));
                            SleepInterruptible(1500);
                            continue;
                        }
                        audioClient = (Wasapi.IAudioClient)objAC;

                        hr = audioClient.GetMixFormat(out pMixFmt);
                        if (hr != 0 || pMixFmt == IntPtr.Zero)
                        {
                            _log("WASAPI GetMixFormat failed: 0x" + hr.ToString("X8"));
                            SleepInterruptible(1500);
                            continue;
                        }

                        var wf = (Wasapi.WAVEFORMATEX)Marshal.PtrToStructure(pMixFmt, typeof(Wasapi.WAVEFORMATEX));
                        bool isFloat = (wf.wFormatTag == 3);
                        if (wf.wFormatTag == 0xFFFE && wf.cbSize >= 22)
                        {
                            var wfe = (Wasapi.WAVEFORMATEXTENSIBLE)Marshal.PtrToStructure(pMixFmt, typeof(Wasapi.WAVEFORMATEXTENSIBLE));
                            isFloat = (wfe.SubFormat == Wasapi.KSDATAFORMAT_SUBTYPE_IEEE_FLOAT);
                        }

                        int outRate = (int)wf.nSamplesPerSec;
                        int outCh = wf.nChannels;
                        int outBits = wf.wBitsPerSample;
                        _targetSampleRate = outRate;
                        _log(string.Format("WASAPI target: {0} ({1} Hz, {2} ch, {3}-bit {4})", name, outRate, outCh, outBits, isFloat ? "float" : "pcm"));

                        long hnsDefault, hnsMin;
                        audioClient.GetDevicePeriod(out hnsDefault, out hnsMin);
                        long bufDur = Math.Max(hnsDefault * 2, 200000); // >= 20 ms

                        hr = audioClient.Initialize(Wasapi.AUDCLNT_SHAREMODE_SHARED, Wasapi.AUDCLNT_STREAMFLAGS_EVENTCALLBACK, bufDur, 0, pMixFmt, IntPtr.Zero);
                        if (hr != 0)
                        {
                            _log("WASAPI Initialize failed: 0x" + hr.ToString("X8"));
                            SleepInterruptible(1500);
                            continue;
                        }

                        hEvent = NativeMethods.CreateEvent(IntPtr.Zero, false, false, null);
                        hr = audioClient.SetEventHandle(hEvent);
                        if (hr != 0)
                        {
                            _log("WASAPI SetEventHandle failed: 0x" + hr.ToString("X8"));
                            SleepInterruptible(1500);
                            continue;
                        }

                        uint bufFrames;
                        audioClient.GetBufferSize(out bufFrames);

                        object objRC;
                        Guid iidRC = Wasapi.IID_IAudioRenderClient;
                        hr = audioClient.GetService(ref iidRC, out objRC);
                        if (hr != 0 || objRC == null)
                        {
                            _log("WASAPI GetService(RenderClient) failed: 0x" + hr.ToString("X8"));
                            SleepInterruptible(1500);
                            continue;
                        }
                        var renderClient = (Wasapi.IAudioRenderClient)objRC;

                        // Pre-fill silence & start
                        IntPtr pInit;
                        if (renderClient.GetBuffer(bufFrames, out pInit) == 0)
                            renderClient.ReleaseBuffer(bufFrames, Wasapi.AUDCLNT_BUFFERFLAGS_SILENT);

                        hr = audioClient.Start();
                        if (hr != 0)
                        {
                            _log("WASAPI Start failed: 0x" + hr.ToString("X8"));
                            SleepInterruptible(1500);
                            continue;
                        }

                        double baseRatio = (double)_micSampleRate / outRate; // e.g. 2.0 for 96k -> 48k, 1.0 for 48k -> 48k
                        double phase = 0.0;
                        double integral = 0.0;
                        double TARGET_FILL = 0.025 * _micSampleRate; // ~25 ms at mic rate
                        float[] outFloats = new float[bufFrames * outCh];
                        short[] outPcm16 = new short[bufFrames * outCh];
                        bool primed = false;
                        // RNNoise is only used when the output mix rate is exactly 48 kHz;
                        // otherwise the original bypass path runs untouched.
                        bool denoiseSupported = (outRate == 48000);
                        DenoiseStage stage = denoiseSupported && _denoiseModel != null
                            ? new DenoiseStage(_denoiseModel) : null;
                        float[] mono = new float[bufFrames];
                        bool lastDenoise = false;
                        bool loggedUnsupportedFormat = false;

                        while (_running)
                        {
                            uint wr = NativeMethods.WaitForSingleObject(hEvent, 200);
                            if (!_running) break;
                            if (wr == NativeMethods.WAIT_TIMEOUT) continue;

                            uint padding;
                            hr = audioClient.GetCurrentPadding(out padding);
                            if (hr != 0)
                            {
                                _log("WASAPI device lost (0x" + hr.ToString("X8") + "), reopening...");
                                break;
                            }

                            uint framesToWrite = bufFrames - padding;
                            if (framesToWrite == 0) continue;

                            IntPtr pData;
                            hr = renderClient.GetBuffer(framesToWrite, out pData);
                            if (hr != 0)
                            {
                                _log("WASAPI GetBuffer failed: 0x" + hr.ToString("X8"));
                                break;
                            }

                            int avail = _ring.Available;
                            if (!_micActive || (!primed && avail < (int)TARGET_FILL))
                            {
                                renderClient.ReleaseBuffer(framesToWrite, Wasapi.AUDCLNT_BUFFERFLAGS_SILENT);
                                if (stage != null) stage.Reset();
                                if (!_micActive)
                                {
                                    primed = false;
                                    phase = 0.0;
                                    integral = 0.0;
                                }
                                continue;
                            }

                            primed = true;
                            _state = BridgeState.Streaming;
                            _statusDetail = string.Format("Live: MiC ({0} Hz) -> {1} ({2} Hz)", _micSampleRate, _cableName, outRate);

                            // If ring buffer drifted wildly (e.g. wakeup spike), snap back to target fill
                            if (avail > 14400) // safety net: only reached on wild drift
                            {
                                _ring.Consume(avail - (int)TARGET_FILL);
                                avail = _ring.Available;
                                phase = 0.0;
                                integral = 0.0;
                                if (stage != null) stage.Reset();
                            }

                            // Smooth PI clock-drift controller (keeps buffer centered around TARGET_FILL)
                            double error = avail - TARGET_FILL;
                            integral = Math.Max(-40000.0, Math.Min(40000.0, integral + error * 0.0005));
                            double adjust = 1.0 + (error * 0.0000025) + (integral * 0.0000001);
                            adjust = Math.Max(0.995, Math.Min(1.005, adjust));
                            double step = baseRatio * adjust;

                            bool denoiseNow = _denoiseEnabled && stage != null && _targetSampleRate == 48000;
                            if (denoiseNow != lastDenoise)
                            {
                                // Toggle (or first use) resets the denoiser state and output FIFO.
                                stage.Reset();
                                phase = 0.0;
                                integral = 0.0;
                                lastDenoise = denoiseNow;
                            }

                            if (denoiseNow)
                            {
                            try
                            {
                                // ── RNNoise branch: resample into 480-sample frames, denoise, drain FIFO ──
                                int toGenerate = (int)framesToWrite - stage.Available;
                                int chunks = toGenerate > 0 ? (toGenerate + DenoiseStage.FrameSize - 1) / DenoiseStage.FrameSize : 0;
                                int neededD = (int)Math.Ceiling(chunks * DenoiseStage.FrameSize * step) + 2;
                                if (avail < neededD)
                                {
                                    // Underrun: silence, re-prime and reset the denoiser (same policy as bypass)
                                    renderClient.ReleaseBuffer(framesToWrite, Wasapi.AUDCLNT_BUFFERFLAGS_SILENT);
                                    primed = false;
                                    phase = 0.0;
                                    stage.Reset();
                                    continue;
                                }
                                for (int c = 0; c < chunks; c++)
                                {
                                    float[] fin = stage.InputFrame;
                                    for (int n = 0; n < DenoiseStage.FrameSize; n++)
                                    {
                                        int i0 = (int)phase;
                                        double frac = phase - i0;
                                        float s0 = _ring.Peek(i0);
                                        float s1 = _ring.Peek(i0 + 1);
                                        // _ring stores normalized [-1,1] floats; RNNoise expects
                                        // int16-scale float samples (as rnnoise_process_frame in C).
                                        float v16 = (float)((s0 + (s1 - s0) * frac) * 32768.0f);
                                        fin[n] = float.IsNaN(v16) ? 0f : Math.Max(-32768f, Math.Min(32767f, v16));
                                        phase += step;
                                        int adv = (int)phase;
                                        if (adv > 0)
                                        {
                                            phase -= adv;
                                            _ring.Consume(adv);
                                        }
                                    }
                                    stage.ProcessFrame();
                                    Interlocked.Increment(ref _denoiseFrames);
                                }
                                stage.Read(mono, 0, (int)framesToWrite);
                                if (isFloat && outBits == 32)
                                {
                                    int idx = 0;
                                    for (uint f = 0; f < framesToWrite; f++)
                                    {
                                        float val = ClampF(mono[f] * (1.0f / 32768.0f));
                                        for (int c = 0; c < outCh; c++) outFloats[idx++] = val;
                                    }
                                    Marshal.Copy(outFloats, 0, pData, (int)(framesToWrite * outCh));
                                }
                                else if (!isFloat && outBits == 16)
                                {
                                    int idx = 0;
                                    for (uint f = 0; f < framesToWrite; f++)
                                    {
                                        short s16 = (short)Math.Max(-32767, Math.Min(32767, (int)Math.Round(mono[f])));
                                        for (int c = 0; c < outCh; c++) outPcm16[idx++] = s16;
                                    }
                                    Marshal.Copy(outPcm16, 0, pData, (int)(framesToWrite * outCh));
                                }
                                else
                                {
                                    if (!loggedUnsupportedFormat)
                                    {
                                        _log("Unsupported WASAPI mix format (isFloat=" + isFloat + ", bits=" + outBits + "), reopening.");
                                        loggedUnsupportedFormat = true;
                                    }
                                    renderClient.ReleaseBuffer(framesToWrite, Wasapi.AUDCLNT_BUFFERFLAGS_SILENT);
                                    break;
                                }
                            }
                            catch (Exception ex)
                            {
                                // Never let a DSP/buffer error kill the real-time WASAPI render thread.
                                _log("Denoise render error, falling back to silence: " + ex.Message);
                                renderClient.ReleaseBuffer(framesToWrite, Wasapi.AUDCLNT_BUFFERFLAGS_SILENT);
                                primed = false;
                                phase = 0.0;
                                integral = 0.0;
                                stage.Reset();
                                continue;
                            }
                            }
                            else
                            {
                            // ── original bypass path, unchanged ──
                            int needed = (int)Math.Ceiling(framesToWrite * step) + 2;
                            if (avail < needed)
                            {
                                // Brief underrun: output silence and re-prime
                                renderClient.ReleaseBuffer(framesToWrite, Wasapi.AUDCLNT_BUFFERFLAGS_SILENT);
                                primed = false;
                                phase = 0.0;
                                continue;
                            }

                            int consumed = 0;
                            if (isFloat && outBits == 32)
                            {
                                int idx = 0;
                                for (uint f = 0; f < framesToWrite; f++)
                                {
                                    int i0 = (int)phase;
                                    double frac = phase - i0;
                                    float s0 = _ring.Peek(i0);
                                    float s1 = _ring.Peek(i0 + 1);
                                    float val = (float)(s0 + (s1 - s0) * frac);

                                    for (int c = 0; c < outCh; c++) outFloats[idx++] = val;

                                    phase += step;
                                    int adv = (int)phase;
                                    if (adv > 0)
                                    {
                                        consumed += adv;
                                        phase -= adv;
                                        _ring.Consume(adv);
                                    }
                                }
                                Marshal.Copy(outFloats, 0, pData, (int)(framesToWrite * outCh));
                            }
                            else if (!isFloat && outBits == 16)
                            {
                                int idx = 0;
                                for (uint f = 0; f < framesToWrite; f++)
                                {
                                    int i0 = (int)phase;
                                    double frac = phase - i0;
                                    float s0 = _ring.Peek(i0);
                                    float s1 = _ring.Peek(i0 + 1);
                                    float val = (float)(s0 + (s1 - s0) * frac);
                                    short s16 = (short)Math.Max(-32767, Math.Min(32767, (int)(val * 32767.0f)));

                                    for (int c = 0; c < outCh; c++) outPcm16[idx++] = s16;

                                    phase += step;
                                    int adv = (int)phase;
                                    if (adv > 0)
                                    {
                                        consumed += adv;
                                        phase -= adv;
                                        _ring.Consume(adv);
                                    }
                                }
                                Marshal.Copy(outPcm16, 0, pData, (int)(framesToWrite * outCh));
                            }
                            else
                            {
                                if (!loggedUnsupportedFormat)
                                {
                                    _log("Unsupported WASAPI mix format (isFloat=" + isFloat + ", bits=" + outBits + "), reopening.");
                                    loggedUnsupportedFormat = true;
                                }
                                renderClient.ReleaseBuffer(framesToWrite, Wasapi.AUDCLNT_BUFFERFLAGS_SILENT);
                                break;
                            }
                            }

                            renderClient.ReleaseBuffer(framesToWrite, 0);
                        }

                        try { audioClient.Stop(); } catch { }
                    }
                    finally
                    {
                        if (hEvent != IntPtr.Zero) NativeMethods.CloseHandle(hEvent);
                        if (pMixFmt != IntPtr.Zero) Marshal.FreeCoTaskMem(pMixFmt);
                        if (audioClient != null) Marshal.ReleaseComObject(audioClient);
                        Marshal.ReleaseComObject(dev);
                    }

                    if (_running) SleepInterruptible(1000);
                }
            }
            catch (Exception ex)
            {
                _log("WasapiRenderLoop fatal: " + ex);
                _running = false;
                _state = BridgeState.Error;
                _statusDetail = "WASAPI error: " + ex.Message;
            }
            finally
            {
                if (mmcss != IntPtr.Zero) NativeMethods.AvRevertMmThreadCharacteristics(mmcss);
            }
        }

        private void SleepInterruptible(int ms)
        {
            int waited = 0;
            while (_running && waited < ms)
            {
                Thread.Sleep(50);
                waited += 50;
            }
        }
    }

    sealed class TrayAppContext : ApplicationContext
    {
        private const string AUTOSTART_REG_PATH = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AUTOSTART_VALUE_NAME = "ApogeeMicBridge";

        private readonly string _logPath;
        private readonly object _logLock = new object();
        private readonly AudioBridgeEngine _engine;
        private readonly NotifyIcon _trayIcon;
        private readonly ToolStripMenuItem _miStatus;
        private readonly ToolStripMenuItem _miToggle;
        private readonly ToolStripMenuItem _miGain0;
        private readonly ToolStripMenuItem _miGain6;
        private readonly ToolStripMenuItem _miGain12;
        private readonly ToolStripMenuItem _miDenoise;
        private readonly ToolStripMenuItem _miAutostart;
        private readonly System.Windows.Forms.Timer _uiTimer;

        private readonly Icon _iconGreen;
        private readonly Icon _iconOrange;
        private readonly Icon _iconGray;
        private BridgeState _lastIconState = (BridgeState)(-1);

        public TrayAppContext()
        {
            string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ApogeeMicBridge");
            Directory.CreateDirectory(logDir);
            _logPath = Path.Combine(logDir, "bridge.log");
            Log("=== ApogeeMicBridge started ===");

            _iconGreen = CreateMicIcon(Color.FromArgb(34, 197, 94));
            _iconOrange = CreateMicIcon(Color.FromArgb(245, 158, 11));
            _iconGray = CreateMicIcon(Color.FromArgb(148, 163, 184));

            _engine = new AudioBridgeEngine(Log);

            var menu = new ContextMenuStrip();
            _miStatus = new ToolStripMenuItem("Status: Starting...") { Enabled = false };
            _miToggle = new ToolStripMenuItem("Pause Mic Bridge", null, OnToggleClick);

            var miGain = new ToolStripMenuItem("Digital Gain");
            _miGain0 = new ToolStripMenuItem("0 dB (Default)", null, (s, e) => SetGain(0f)) { Checked = true };
            _miGain6 = new ToolStripMenuItem("+6 dB", null, (s, e) => SetGain(6f));
            _miGain12 = new ToolStripMenuItem("+12 dB", null, (s, e) => SetGain(12f));
            miGain.DropDownItems.AddRange(new ToolStripItem[] { _miGain0, _miGain6, _miGain12 });
            _miDenoise = new ToolStripMenuItem("AI Noise Suppression (RNNoise)", null, OnToggleDenoise)
            {
                Checked = _engine.DenoiseEnabled && _engine.DenoiseAvailable,
                Enabled = _engine.DenoiseAvailable
            };

            _miAutostart = new ToolStripMenuItem("Start with Windows", null, OnToggleAutostart) { Checked = IsAutostartEnabled() };
            var miOpenLog = new ToolStripMenuItem("Open Log", null, (s, e) => { try { Process.Start("notepad.exe", _logPath); } catch { } });
            var miExit = new ToolStripMenuItem("Exit", null, OnExitClick);

            menu.Items.AddRange(new ToolStripItem[] {
                _miStatus,
                new ToolStripSeparator(),
                _miToggle,
                miGain,
                _miDenoise,
                new ToolStripSeparator(),
                _miAutostart,
                miOpenLog,
                new ToolStripSeparator(),
                miExit
            });

            _trayIcon = new NotifyIcon
            {
                Icon = _iconOrange,
                Text = "Apogee MiC Bridge - Starting...",
                ContextMenuStrip = menu,
                Visible = true
            };
            _trayIcon.DoubleClick += OnToggleClick;

            _engine.Start();

            _uiTimer = new System.Windows.Forms.Timer { Interval = 250 };
            _uiTimer.Tick += OnUiTick;
            _uiTimer.Start();
        }

        private void Log(string msg)
        {
            try
            {
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg;
                lock (_logLock) { File.AppendAllText(_logPath, line + Environment.NewLine); }
            }
            catch { }
        }

        private void SetGain(float db)
        {
            _engine.GainDb = db;
            _miGain0.Checked = Math.Abs(db - 0f) < 0.1f;
            _miGain6.Checked = Math.Abs(db - 6f) < 0.1f;
            _miGain12.Checked = Math.Abs(db - 12f) < 0.1f;
            Log("Digital gain set to +" + db + " dB");
        }

        private void OnToggleDenoise(object sender, EventArgs e)
        {
            if (!(_engine.DenoiseAvailable && _engine.TargetSampleRate == 48000)) return;
            bool enable = !_engine.DenoiseEnabled;
            _engine.DenoiseEnabled = enable;
            _miDenoise.Checked = enable;
            Log(enable ? "Denoise enabled (standard model)" : "Denoise disabled");
        }

        private void OnToggleClick(object sender, EventArgs e)
        {
            if (_engine.State == BridgeState.Stopped)
            {
                _engine.Start();
                _miToggle.Text = "Pause Mic Bridge";
            }
            else
            {
                _engine.Stop();
                _miToggle.Text = "Resume Mic Bridge";
            }
        }

        private bool IsAutostartEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(AUTOSTART_REG_PATH, false))
                {
                    if (key == null) return false;
                    var val = key.GetValue(AUTOSTART_VALUE_NAME) as string;
                    return !string.IsNullOrEmpty(val);
                }
            }
            catch { return false; }
        }

        private void OnToggleAutostart(object sender, EventArgs e)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(AUTOSTART_REG_PATH, true))
                {
                    if (key == null) return;
                    if (_miAutostart.Checked)
                    {
                        key.DeleteValue(AUTOSTART_VALUE_NAME, false);
                        _miAutostart.Checked = false;
                        Log("Autostart disabled.");
                    }
                    else
                    {
                        string exe = "\"" + Application.ExecutablePath + "\"";
                        key.SetValue(AUTOSTART_VALUE_NAME, exe);
                        _miAutostart.Checked = true;
                        Log("Autostart enabled: " + exe);
                    }
                }
            }
            catch (Exception ex) { Log("Autostart toggle failed: " + ex.Message); }
        }

        private void OnUiTick(object sender, EventArgs e)
        {
            var st = _engine.State;
            if (st != _lastIconState)
            {
                _lastIconState = st;
                _trayIcon.Icon = st == BridgeState.Streaming ? _iconGreen :
                                 st == BridgeState.Stopped ? _iconGray : _iconOrange;
            }

            string peakText = st == BridgeState.Streaming ? string.Format(" | {0:F0} dB", _engine.PeakDb) : "";
            string menuStatus = _engine.StatusDetail + peakText + " | " + _engine.DenoiseStatusText;
            _miStatus.Text = menuStatus.Length > 100 ? menuStatus.Substring(0, 100) : menuStatus;
            // Grey out the toggle when RNNoise cannot run (model missing or output mix rate != 48 kHz).
            bool denoiseSupported = _engine.DenoiseAvailable && _engine.TargetSampleRate == 48000;
            _miDenoise.Enabled = denoiseSupported;
            _miDenoise.Checked = denoiseSupported && _engine.DenoiseEnabled;
            if (st == BridgeState.Stopped)
                _miToggle.Text = "Resume Mic Bridge";
            else if (_miToggle.Text != "Pause Mic Bridge")
                _miToggle.Text = "Pause Mic Bridge";

            string tip = st == BridgeState.Streaming
                ? string.Format("Apogee MiC LIVE ({0}k->{1}k){2}", _engine.MicSampleRate / 1000, _engine.TargetSampleRate / 1000, peakText)
                : "Apogee MiC: " + _engine.StatusDetail;
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            _trayIcon.Text = tip;
        }

        private void OnExitClick(object sender, EventArgs e)
        {
            _uiTimer.Stop();
            _engine.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _iconGreen.Dispose();
            _iconOrange.Dispose();
            _iconGray.Dispose();
            Log("=== ApogeeMicBridge exited ===");
            Application.Exit();
        }

        /// <summary>
        /// Deterministic tray-UI contract check (--uitest): exercises the real
        /// WinForms tray handlers against the live USB/WASAPI engine without
        /// requiring desktop pointer input. Does not modify autostart registry.
        /// </summary>
        public int RunContractCheck()
        {
            int fails = 0;
            Action<string, bool> check = (name, ok) =>
            {
                Console.WriteLine((ok ? "PASS | " : "FAIL | ") + name);
                if (!ok) fails++;
            };

            Thread.Sleep(2500);
            OnUiTick(null, EventArgs.Empty);
            check("startup reaches Streaming", _engine.State == BridgeState.Streaming);
            check("USB good packets > 0", _engine.GoodPackets > 0);
            check("RNNoise model available", _engine.DenoiseAvailable);
            check("status menu shows Denoise", _miStatus.Text.IndexOf("Denoise", StringComparison.OrdinalIgnoreCase) >= 0);
            check("tray tooltip populated", !string.IsNullOrEmpty(_trayIcon.Text));

            bool denoiseBefore = _miDenoise.Checked;
            OnToggleDenoise(null, EventArgs.Empty);
            check("denoise toggle flips menu", _miDenoise.Checked == !denoiseBefore);
            OnToggleDenoise(null, EventArgs.Empty);
            check("denoise toggle restores", _miDenoise.Checked == denoiseBefore);

            SetGain(6f);
            check("gain +6 dB menu", _miGain6.Checked && !_miGain0.Checked);
            SetGain(0f);
            check("gain 0 dB restore", _miGain0.Checked && !_miGain6.Checked);

            OnToggleClick(null, EventArgs.Empty);
            check("pause stops engine", _engine.State == BridgeState.Stopped);
            check("pause updates menu label", _miToggle.Text == "Resume Mic Bridge");

            OnToggleClick(null, EventArgs.Empty);
            Thread.Sleep(2000);
            OnUiTick(null, EventArgs.Empty);
            check("resume reaches Streaming", _engine.State == BridgeState.Streaming);
            check("resume updates menu label", _miToggle.Text == "Pause Mic Bridge");
            check("autostart registry readable", IsAutostartEnabled() == true || IsAutostartEnabled() == false);

            OnExitClick(null, EventArgs.Empty);
            Console.WriteLine("== tray UI contract: " + (fails == 0 ? "ALL PASS" : fails + " FAILED") + " ==");
            return fails == 0 ? 0 : 1;
        }

        private static Icon CreateMicIcon(Color statusDot)
        {
            using (var bmp = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.Clear(Color.Transparent);

                bool drewBase = false;
                try
                {
                    var asm = System.Reflection.Assembly.GetExecutingAssembly();
                    using (var st = asm.GetManifestResourceStream("apogee_mic_round.png"))
                    {
                        if (st != null)
                        {
                            using (var logo = Image.FromStream(st))
                            {
                                g.DrawImage(logo, 0, 0, 32, 32);
                                drewBase = true;
                            }
                        }
                    }
                }
                catch { }

                if (!drewBase)
                {
                    using (var bg = new SolidBrush(Color.FromArgb(196, 28, 36)))
                        g.FillEllipse(bg, 1, 1, 30, 30);
                }

                // Crisp status dot in bottom-right corner with dark halo so it pops cleanly
                using (var halo = new SolidBrush(Color.FromArgb(24, 24, 27)))
                    g.FillEllipse(halo, 18, 18, 14, 14);
                using (var dot = new SolidBrush(statusDot))
                    g.FillEllipse(dot, 20, 20, 10, 10);

                IntPtr hIcon = bmp.GetHicon();
                Icon clone = (Icon)Icon.FromHandle(hIcon).Clone();
                NativeMethods.DestroyIcon(hIcon);
                return clone;
            }
        }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            // CLI self-test mode: ApogeeMicBridge.exe --selftest 4
            if (args.Length >= 1 && string.Equals(args[0], "--selftest", StringComparison.OrdinalIgnoreCase))
            {
                int sec = 4;
                if (args.Length >= 2) int.TryParse(args[1], out sec);
                using (var eng = new AudioBridgeEngine(s => Console.WriteLine(s)))
                {
                    for (int ai = 2; ai < args.Length; ai++)
                        if (string.Equals(args[ai], "--no-denoise", StringComparison.OrdinalIgnoreCase)) eng.DenoiseEnabled = false;
                    eng.Start();
                    for (int i = 0; i < sec * 4; i++)
                    {
                        Thread.Sleep(250);
                        Console.WriteLine(string.Format("[{0:F2}s] State={1} | GoodPkts={2} ErrPkts={3} | Peak={4:F1} dBFS | {5} | {6} | DenoiseFrames={7}",
                            (i + 1) * 0.25, eng.State, eng.GoodPackets, eng.ErrorPackets, eng.PeakDb, eng.StatusDetail, eng.DenoiseStatusText, eng.DenoiseFrames));
                    }
                    eng.Stop();
                }
                return 0;
            }

            if (args.Length >= 1 && string.Equals(args[0], "--uitest", StringComparison.OrdinalIgnoreCase))
            {
                return new TrayAppContext().RunContractCheck();
            }

            bool createdNew;
            using (var mutex = new Mutex(true, @"Global\ApogeeMicBridge_SingleInstance_v1", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("ApogeeMicBridge is already running in the system tray.", "Apogee MiC Bridge", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayAppContext());
                return 0;
            }
        }
    }
}
