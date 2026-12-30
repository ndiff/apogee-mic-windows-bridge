using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

// Records `seconds` of audio from a capture endpoint (default: CABLE Output)
// as a 48 kHz / 16-bit PCM WAV and prints per-second RMS so speech can be
// checked against the silence baseline. .NET Framework 4.0 + WinRT P/Invoke.
class CableRecord
{
    [DllImport("ole32.dll", SetLastError = true)]
    static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);
    [DllImport("ole32.dll")]
    static extern void CoUninitialize();
    [DllImport("winmm.dll", SetLastError = true)]
    static extern uint timeBeginPeriod(uint uPeriod);
    [DllImport("winmm.dll")]
    static extern uint timeEndPeriod(uint uPeriod);

    const int CLSCTX_ALL = 0x17;
    const uint COINIT_APARTMENTTHREADED = 0x2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PROPERTYKEY { public Guid fmtid; public int pid; }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumerator { }

    static readonly Guid IID_IAudioClient = new Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    static readonly Guid IID_IAudioCaptureClient = new Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
    static readonly Guid PKEY_AudioEndpoint_FriendlyName = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0");

    // IID values below are taken verbatim from the running CableVerify tool,
    // which already enumerates endpoints successfully on this machine.
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IMMDeviceCollection ppDevices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
    }

    [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        int GetCount(out uint pcDevices);
        int Item(uint nDevice, out IMMDevice ppDevice);
    }

    [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProps);
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppwstrId);
        int GetState(out uint pdwState);
    }

    [StructLayout(LayoutKind.Explicit)]
    struct PROPVARIANT
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr ptr;
    }

    [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        int GetCount(out uint cProps);
        int GetAt(uint iProp, out PROPERTYKEY pkey);
        int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct WAVEFORMATEX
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
    struct WAVEFORMATEXTENSIBLE
    {
        public WAVEFORMATEX Format;
        public ushort wValidBitsPerSample;
        public uint dwChannelMask;
        public Guid SubFormat;
    }

    [Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig]
        int Initialize(int ShareMode, int StreamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr AudioSessionGuid);
        [PreserveSig] int GetBufferSize(out uint pNumBufferFrames);
        [PreserveSig] int GetStreamLatency(out long phnsLatency);
        [PreserveSig] int GetCurrentPadding(out uint pNumPaddingFrames);
        [PreserveSig]
        int IsFormatSupported(int ShareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
        [PreserveSig] int GetMixFormat(out IntPtr ppDeviceFormat);
        [PreserveSig] int GetDevicePeriod(out long hnsDefault, out long hnsMin);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr eventHandle);
        [PreserveSig]
        int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317")]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr ppData, out uint pNumFrames, out int pdwFlags, out long pTimeStamp, out long pqpcTimeStamp);
        [PreserveSig] int ReleaseBuffer(uint numFramesReleased);
        [PreserveSig] int GetNextPacketSize(out uint pPacketSize);
    }

    const int EDataFlowRender = 0, EDataFlowCapture = 1;
    const int DEVICE_STATE_ACTIVE = 0x1;
    const int AUDCLNT_SHAREMODE_SHARED = 0;
    const int AUDCLNT_STREAMFLAGS_EVENTCALLBACK = 0x00040000;
    const int AUDCLNT_BUFFERFLAGS_SILENT = 0x2; // matches CableVerify (0x2 in this vtable build)

    static string ReadStringProp(IPropertyStore ps, Guid fmtid, int pid)
    {
        var key = new PROPERTYKEY { fmtid = fmtid, pid = pid };
        PROPVARIANT pv;
        if (ps.GetValue(ref key, out pv) == 0 && pv.vt == 31 && pv.ptr != IntPtr.Zero)
            return Marshal.PtrToStringUni(pv.ptr);
        return null;
    }

    static IMMDevice FindEndpoint(int dataFlow, string nameFilter)
    {
        var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(typeof(MMDeviceEnumerator));
        IMMDeviceCollection devices;
        if (enumerator.EnumAudioEndpoints(dataFlow, DEVICE_STATE_ACTIVE, out devices) != 0)
            throw new Exception("EnumAudioEndpoints failed");
        uint count;
        devices.GetCount(out count);
        for (uint i = 0; i < count; i++)
        {
            IMMDevice dev;
            if (devices.Item(i, out dev) != 0) continue;
            IPropertyStore ps;
            if (dev.OpenPropertyStore(0, out ps) != 0) continue;
            string name = ReadStringProp(ps, PKEY_AudioEndpoint_FriendlyName, 14);
            if (name != null && name.IndexOf(nameFilter, StringComparison.OrdinalIgnoreCase) >= 0)
                return dev;
        }
        return null;
    }

    [STAThread]
    static int Main(string[] args)
    {
        Console.WriteLine("CableRecord starting, args=" + args.Length);
        int seconds = args.Length >= 1 ? int.Parse(args[0]) : 8;
        string filter = args.Length >= 2 ? args[1] : "CABLE Output";
        string outPath = args.Length >= 3 ? args[2] : @"mic-test-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".wav";

        Console.WriteLine("initializing COM...");
        try { CoInitializeEx(IntPtr.Zero, COINIT_APARTMENTTHREADED); }
        catch (Exception ex) { Console.Error.WriteLine("CoInitializeEx threw: " + ex.GetType().Name); return 98; }
        Console.WriteLine("COM initialized");
        try { timeBeginPeriod(1); } catch (Exception ex) { Console.Error.WriteLine("timeBeginPeriod threw: " + ex.GetType().Name); }
        try
        {
            var dev = FindEndpoint(EDataFlowCapture, filter);
            if (dev == null) { Console.WriteLine("ERROR: capture endpoint '" + filter + "' not found"); return 2; }

            Guid iidAC = IID_IAudioClient;
            object objAC;
            if (dev.Activate(ref iidAC, CLSCTX_ALL, IntPtr.Zero, out objAC) != 0)
            { Console.WriteLine("ERROR: Activate(IAudioClient) failed"); return 3; }
            var ac = (IAudioClient)objAC;

            IntPtr pMix;
            if (ac.GetMixFormat(out pMix) != 0) { Console.WriteLine("ERROR: GetMixFormat failed"); return 4; }
            var wf = (WAVEFORMATEXTENSIBLE)Marshal.PtrToStructure(pMix, typeof(WAVEFORMATEXTENSIBLE));
            Marshal.FreeCoTaskMem(pMix);
            bool isFloat = (wf.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71"));
            Console.WriteLine(string.Format("MixFormat: {0} Hz, {1} ch, {2}-bit (tag 0x{3:X}, float={4})",
                wf.Format.nSamplesPerSec, wf.Format.nChannels, wf.Format.wBitsPerSample, wf.Format.wFormatTag, isFloat));

            long hnsDefault, hnsMin;
            ac.GetDevicePeriod(out hnsDefault, out hnsMin);
            Console.WriteLine(string.Format("Device period: default={0} min={1} (hns)", hnsDefault, hnsMin));
            // Same parameters as the working CableVerify probe.
            long bufDur = Math.Max(hnsDefault * 2, 200000);
            IntPtr pMix2;
            ac.GetMixFormat(out pMix2);
            int hr = ac.Initialize(AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_EVENTCALLBACK,
                bufDur, 0, pMix2, IntPtr.Zero);
            Marshal.FreeCoTaskMem(pMix2);
            if (hr != 0) { Console.WriteLine("ERROR: Initialize hr=0x" + hr.ToString("X8")); return 5; }

            IntPtr evt = IntPtr.Zero;
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            {
                evt = CreateEvent(IntPtr.Zero, false, false, null);
                if (evt == IntPtr.Zero) { Console.WriteLine("ERROR: CreateEvent"); return 6; }
                ac.SetEventHandle(evt);
            }

            Guid iidCap = IID_IAudioCaptureClient;
            object objCap;
            if (ac.GetService(ref iidCap, out objCap) != 0) { Console.WriteLine("ERROR: GetService(IAudioCaptureClient) failed"); return 7; }
            var cc = (IAudioCaptureClient)objCap;

            uint bufSize; ac.GetBufferSize(out bufSize);
            Console.WriteLine("Buffer size: " + bufSize + " frames, capturing " + seconds + "s -> " + outPath);
            ac.Start();

            // Collect raw buffers; convert to 16-bit PCM mono (channel 0) in memory.
            var samples = new List<short>();
            var perSecond = new List<double>();
            double sumSq = 0; int cnt = 0;
            long targetFrames = (long)wf.Format.nSamplesPerSec * seconds;
            long got = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (got < targetFrames)
            {
                uint pkt;
                if (cc.GetNextPacketSize(out pkt) != 0) break;
                if (pkt == 0) { System.Threading.Thread.Sleep(1); continue; }
                IntPtr pData; uint frames; int flags; long ts, qpc;
                if (cc.GetBuffer(out pData, out frames, out flags, out ts, out qpc) != 0) break;
                if (flags != AUDCLNT_BUFFERFLAGS_SILENT && isFloat && wf.Format.wBitsPerSample == 32)
                {
                    for (uint f = 0; f < frames; f++)
                    {
                        byte[] b4 = new byte[4];
                        Marshal.Copy(IntPtr.Add(pData, (int)(f * wf.Format.nBlockAlign)), b4, 0, 4);
                        float v = BitConverter.ToSingle(b4, 0);
                        short s16 = (short)Math.Max(-32768, Math.Min(32767, v * 32767.0f));
                        samples.Add(s16);
                        sumSq += (double)v * v; cnt++;
                    }
                }
                else if (flags != AUDCLNT_BUFFERFLAGS_SILENT && !isFloat && wf.Format.wBitsPerSample == 16)
                {
                    for (uint f = 0; f < frames; f++)
                    {
                        short v = Marshal.ReadInt16(pData, (int)(f * wf.Format.nBlockAlign));
                        samples.Add(v);
                        double nd = v / 32768.0; sumSq += nd * nd; cnt++;
                    }
                }
                got += frames;
                cc.ReleaseBuffer(frames);
            }
            ac.Stop();
            CloseHandle(evt);
            Console.WriteLine(string.Format("Captured {0} frames ({1:F1}s, elapsed {2:F1}s)", got, got / (double)wf.Format.nSamplesPerSec, sw.Elapsed.TotalSeconds));

            // Per-second RMS from stored samples
            int perSec = (int)wf.Format.nSamplesPerSec;
            for (int sec = 0; sec * perSec < samples.Count; sec++)
            {
                double ss = 0; int c = 0;
                for (int i = sec * perSec; i < (sec + 1) * perSec && i < samples.Count; i++) { double d = samples[i] / 32768.0; ss += d * d; c++; }
                double rms = c > 0 ? Math.Sqrt(ss / c) : 0;
                Console.WriteLine(string.Format("  second {0}: RMS {1:F1} dBFS ({2} samples)", sec, rms > 0 ? 20 * Math.Log10(rms) : -144.0, c));
            }
            double overall = cnt > 0 ? Math.Sqrt(sumSq / cnt) : 0;
            Console.WriteLine(string.Format("Overall RMS: {0:F1} dBFS", overall > 0 ? 20 * Math.Log10(overall) : -144.0));

            // Write WAV: 48k/16-bit/mono header (44 bytes)
            using (var fs = new FileStream(outPath, FileMode.Create))
            {
                byte[] hdr = new byte[44];
                Encoding.ASCII.GetBytes("RIFF", 0, 4, hdr, 0);
                BitConverter.GetBytes(36 + samples.Count * 2).CopyTo(hdr, 4);
                Encoding.ASCII.GetBytes("WAVE", 0, 4, hdr, 8);
                Encoding.ASCII.GetBytes("fmt ", 0, 4, hdr, 12);
                BitConverter.GetBytes(16).CopyTo(hdr, 16);
                BitConverter.GetBytes((ushort)1).CopyTo(hdr, 20); // PCM
                BitConverter.GetBytes((ushort)1).CopyTo(hdr, 22); // mono
                BitConverter.GetBytes(wf.Format.nSamplesPerSec).CopyTo(hdr, 24);
                BitConverter.GetBytes(wf.Format.nSamplesPerSec * 2).CopyTo(hdr, 28);
                BitConverter.GetBytes((ushort)2).CopyTo(hdr, 32);
                BitConverter.GetBytes((ushort)16).CopyTo(hdr, 34);
                Encoding.ASCII.GetBytes("data", 0, 4, hdr, 36);
                BitConverter.GetBytes(samples.Count * 2).CopyTo(hdr, 40);
                fs.Write(hdr, 0, hdr.Length);
                byte[] data = new byte[samples.Count * 2];
                for (int i = 0; i < samples.Count; i++) BitConverter.GetBytes(samples[i]).CopyTo(data, i * 2);
                fs.Write(data, 0, data.Length);
            }
            Console.WriteLine("WAV written: " + outPath + " (" + new FileInfo(outPath).Length + " bytes)");
            return 0;
        }
        catch (Exception ex)
        {
            try { Console.Error.WriteLine("CAUGHT " + ex.GetType().Name); } catch { }
            try { Console.Error.WriteLine("CAUGHT message: " + ex.Message); } catch { }
            try { Console.Error.WriteLine("CAUGHT stack: " + ex.StackTrace); } catch { }
            return 99;
        }
        finally
        {
            try { timeEndPeriod(1); } catch { }
            try { CoUninitialize(); } catch { }
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr CreateEvent(IntPtr lpEventAttributes, bool bManualReset, bool bInitialState, string lpName);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CloseHandle(IntPtr hObject);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);
}
