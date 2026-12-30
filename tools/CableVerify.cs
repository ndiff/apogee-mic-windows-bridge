// End-to-end verification: captures N seconds from "CABLE Output"
// (the eCapture endpoint VB-CABLE exposes) and reports level stats.
// Used to prove the bridge is actually pushing live audio into the
// virtual cable. Exit 0 if RMS is in a sane range (not silence, not
// full-scale garbage); 1 otherwise.
using System;
using System.IO;
using System.Runtime.InteropServices;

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

[Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAudioCaptureClient
{
    [PreserveSig] int GetBuffer(out IntPtr ppData, out uint pNumFramesRead, out int pdwFlags, out long pTime, out long pQPCPosition);
    [PreserveSig] int ReleaseBuffer(uint NumFramesRead);
    [PreserveSig] int GetNextPacketSize(out uint pNumFramesInNextPacket);
}

public static class CableVerify
{
    static readonly Guid IID_IAudioClient = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    static readonly Guid IID_IAudioCaptureClient = new Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
    static readonly Guid IID_IAudioRenderClient = new Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2");
    const int AUDCLNT_SHAREMODE_SHARED = 0;
    const int AUDCLNT_BUFFERFLAGS_SILENT = 0x2;

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr CreateEvent(IntPtr attrs, bool manualReset, bool initialState, string name);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint WaitForSingleObject(IntPtr handle, uint ms);

    static string FriendlyName(IMMDevice dev)
    {
        IPropertyStore ps;
        if (dev.OpenPropertyStore(0, out ps) != 0) return null;
        var pk = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
        PROPVARIANT pv;
        if (ps.GetValue(ref pk, out pv) == 0 && pv.vt == 31 && pv.ptr != IntPtr.Zero)
            return Marshal.PtrToStringUni(pv.ptr);
        return null;
    }

    [STAThread]
    public static int Main(string[] args)
    {
        try { return RealMain(args); }
        catch (Exception ex)
        {
            Console.WriteLine("UNHANDLED EXCEPTION: " + ex.GetType().FullName + ": " + ex.Message);
            return 99;
        }
    }

    // Activate + Initialize on a named endpoint, then probe which service
    // (capture / render) it actually offers. Diagnostic only.
    static void ProbeDirection(IMMDeviceEnumerator en, int flow, string prefix)
    {
        IMMDeviceCollection col;
        if (en.EnumAudioEndpoints(flow, 1, out col) != 0 || col == null) { Console.WriteLine(string.Format("probe flow={0}: enum failed", flow)); return; }
        uint n; col.GetCount(out n);
        for (uint i = 0; i < n; i++)
        {
            IMMDevice dev;
            if (col.Item(i, out dev) != 0 || dev == null) continue;
            string name = FriendlyName(dev);
            if (name == null || !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            Console.WriteLine(string.Format("PROBE flow={0} '{1}'", flow, name));
            // Variants: (shareMode, flags, setEventHandleBeforeGetService)
            int[][] variants = new int[][] {
                new int[] { 0, 0x00040000, 1 }, // shared + EVENTCALLBACK + SetEventHandle
                new int[] { 0, 0x00040000, 0 }, // shared + EVENTCALLBACK
                new int[] { 0, 0, 0 },          // shared, no flags
                new int[] { 3, 0, 0 },          // exclusive, no flags
            };
            for (int attempt = 0; attempt < variants.Length; attempt++)
            {
                int shareMode = variants[attempt][0];
                int flags = variants[attempt][1];
                bool setEvent = variants[attempt][2] == 1;
                object oAC; Guid iidAC = IID_IAudioClient;
                int hr = dev.Activate(ref iidAC, 23, IntPtr.Zero, out oAC);
                if (hr != 0 || oAC == null) { Console.WriteLine("  Activate hr=0x" + hr.ToString("X8")); break; }
                var pac = (IAudioClient)oAC;
                IntPtr pMix;
                if (pac.GetMixFormat(out pMix) != 0) { Console.WriteLine("  GetMixFormat failed"); break; }
                long d, m; pac.GetDevicePeriod(out d, out m);
                // Copy the mix format into our own CoTaskMem buffer before Initialize.
                int fmtSize = ((WAVEFORMATEX)Marshal.PtrToStructure(pMix, typeof(WAVEFORMATEX))).cbSize + 18;
                IntPtr pFmtCopy = Marshal.AllocCoTaskMem(fmtSize);
                byte[] fmtBytes = new byte[fmtSize];
                Marshal.Copy(pMix, fmtBytes, 0, fmtSize);
                Marshal.Copy(fmtBytes, 0, pFmtCopy, fmtSize);
                IntPtr pClosest = IntPtr.Zero;
                int ifsHr = pac.IsFormatSupported(shareMode, pFmtCopy, out pClosest);
                if (pClosest != IntPtr.Zero) Marshal.FreeCoTaskMem(pClosest);
                Console.WriteLine(string.Format("  {0} IsFormatSupported(mixCopy) hr=0x{1:X8}", attempt, ifsHr));
                try { hr = pac.Initialize(shareMode, flags, Math.Max(d * 2, 200000), 0, pFmtCopy, IntPtr.Zero); }
                catch (Exception iex) { Console.WriteLine("  Initialize THREW: " + iex.GetType().FullName + ": " + iex.Message); Marshal.FreeCoTaskMem(pMix); Marshal.FreeCoTaskMem(pFmtCopy); continue; }
                string tag = string.Format("[v{0} share={1} flags=0x{2:X4} setEv={3}]", attempt, shareMode, flags, setEvent);
                Console.WriteLine(string.Format("  {0} Initialize hr=0x{1:X8}", tag, hr));
                if (hr != 0) { Marshal.FreeCoTaskMem(pMix); continue; }
                if (setEvent)
                {
                    IntPtr hEv = CreateEvent(IntPtr.Zero, false, false, null);
                    Console.WriteLine(string.Format("  {0} SetEventHandle hr=0x{1:X8}", tag, pac.SetEventHandle(hEv)));
                }
                object oCap = null; Guid iidCap = IID_IAudioCaptureClient;
                Console.WriteLine("  iidCap raw bytes: " + BitConverter.ToString(iidCap.ToByteArray()));
                int chr = pac.GetService(ref iidCap, out oCap);
                Console.WriteLine(string.Format("  {0} GetService(CaptureClient) hr=0x{1:X8} objNull={2}", tag, chr, oCap == null));
                Marshal.FreeCoTaskMem(pMix);
                Marshal.FreeCoTaskMem(pFmtCopy);
            }
        }
    }

    static int RealMain(string[] args)
    {
        int seconds = 3;
        int parsedSec;
        if (args.Length >= 1 && int.TryParse(args[0], out parsedSec)) seconds = parsedSec;
        var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        ProbeDirection(en, 0 /* eRender */, "CABLE Input");
        ProbeDirection(en, 1 /* eCapture */, "CABLE Output");
        ProbeDirection(en, 1 /* eCapture */, "CABLE Input");
        ProbeDirection(en, 1 /* eCapture */, "麦克风阵列");
        ProbeDirection(en, 1 /* eCapture */, "回音消除话筒");

        IMMDeviceCollection col;
        int hr = en.EnumAudioEndpoints(1 /* eCapture */, 1 /* ACTIVE */, out col);
        if (hr != 0 || col == null) { Console.WriteLine("EnumAudioEndpoints(eCapture) failed: 0x" + hr.ToString("X8")); return 2; }
        uint count; col.GetCount(out count);
        IMMDevice target = null; string targetName = null;
        for (uint i = 0; i < count; i++)
        {
            IMMDevice dev;
            if (col.Item(i, out dev) != 0 || dev == null) continue;
            string name = FriendlyName(dev);
            Console.WriteLine(" capture endpoint: " + (name ?? "(unnamed)"));
            if (name != null && name.StartsWith("CABLE Output", StringComparison.OrdinalIgnoreCase))
            { target = dev; targetName = name; break; }
        }
        if (target == null) { Console.WriteLine("ERROR: 'CABLE Output' capture endpoint not found"); return 2; }
        Console.WriteLine("Using: " + targetName);

        object objAC;
        Guid iidAC = IID_IAudioClient;
        try { hr = target.Activate(ref iidAC, 23, IntPtr.Zero, out objAC); }
        catch (Exception ae) { Console.WriteLine("Activate THREW: " + ae.GetType().FullName + ": " + ae.Message); return 6; }
        if (hr != 0 || objAC == null) { Console.WriteLine("Activate failed: 0x" + hr.ToString("X8")); return 3; }
        Console.WriteLine(string.Format("Activate hr=0x{0:X8} objNull={1} type={2}", hr, objAC == null, objAC == null ? "-" : objAC.GetType().FullName));
        IAudioClient ac;
        try { ac = (IAudioClient)objAC; }
        catch (InvalidCastException ice) { Console.WriteLine("IAudioClient CAST FAILED: " + ice.Message); return 5; }
        IntPtr pMix = IntPtr.Zero;
        hr = ac.GetMixFormat(out pMix);
        if (hr != 0 || pMix == IntPtr.Zero) { Console.WriteLine("GetMixFormat failed: 0x" + hr.ToString("X8")); return 3; }
        var wf = (WAVEFORMATEX)Marshal.PtrToStructure(pMix, typeof(WAVEFORMATEX));
        bool isFloat = (wf.wFormatTag == 3);
        if (wf.wFormatTag == 0xFFFE && wf.cbSize >= 22)
        {
            var wfe = (WAVEFORMATEXTENSIBLE)Marshal.PtrToStructure(pMix, typeof(WAVEFORMATEXTENSIBLE));
            isFloat = (wfe.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71"));
        }
        Console.WriteLine(string.Format("MixFormat: {0} Hz, {1} ch, {2}-bit {3}", wf.nSamplesPerSec, wf.nChannels, wf.wBitsPerSample, isFloat ? "float" : "pcm"));
        long hnsDefault, hnsMin;
        hr = ac.GetDevicePeriod(out hnsDefault, out hnsMin);
        Console.WriteLine(string.Format("GetDevicePeriod hr=0x{0:X8} default={1} min={2}", hr, hnsDefault, hnsMin));
        long bufDur = Math.Max(hnsDefault * 2, 200000);
        hr = ac.Initialize(AUDCLNT_SHAREMODE_SHARED, 0x00040000 /* EVENTCALLBACK */, bufDur, 0, pMix, IntPtr.Zero);
        Console.WriteLine(string.Format("Initialize hr=0x{0:X8} bufDur={1}", hr, bufDur));
        if (hr != 0) { Console.WriteLine("Initialize failed: 0x" + hr.ToString("X8")); return 4; }
        IntPtr hEvent = CreateEvent(IntPtr.Zero, false, false, null);
        Console.WriteLine("CreateEvent handle=" + hEvent);
        hr = ac.SetEventHandle(hEvent);
        Console.WriteLine(string.Format("SetEventHandle hr=0x{0:X8}", hr));
        // Probe both service interfaces to learn the endpoint's true direction.
        object probeObj = null;
        Guid iidCap = IID_IAudioCaptureClient;
        try { int phr = ac.GetService(ref iidCap, out probeObj); Console.WriteLine(string.Format("GetService(CaptureClient) probe hr=0x{0:X8} objNull={1}", phr, probeObj == null)); }
        catch (Exception pe) { Console.WriteLine("GetService(CaptureClient) THREW: " + pe.GetType().FullName + ": " + pe.Message); return 6; }
        probeObj = null;
        Guid iidRen = IID_IAudioRenderClient;
        try { int phr = ac.GetService(ref iidRen, out probeObj); Console.WriteLine(string.Format("GetService(RenderClient) probe hr=0x{0:X8} objNull={1}", phr, probeObj == null)); }
        catch (Exception pe) { Console.WriteLine("GetService(RenderClient) THREW: " + pe.GetType().FullName + ": " + pe.Message); return 6; }
        uint probeSize;
        try { hr = ac.GetBufferSize(out probeSize); Console.WriteLine(string.Format("GetBufferSize probe hr=0x{0:X8} size={1}", hr, probeSize)); }
        catch (Exception be) { Console.WriteLine("GetBufferSize THREW: " + be.GetType().FullName + ": " + be.Message); return 6; }
        object objCC = null;
        Guid iidCC = IID_IAudioCaptureClient;
        Console.WriteLine("calling GetService(CaptureClient)...");
        try { hr = ac.GetService(ref iidCC, out objCC); }
        catch (Exception ge) { Console.WriteLine("GetService THREW: " + ge.GetType().FullName + ": " + ge.Message); return 6; }
        Console.WriteLine(string.Format("GetService(CaptureClient) hr=0x{0:X8} objNull={1}", hr, objCC == null));
        if (hr != 0 || objCC == null) { Console.WriteLine("GetService(CaptureClient) failed: 0x" + hr.ToString("X8")); return 4; }
        IAudioCaptureClient cc;
        try { cc = (IAudioCaptureClient)objCC; }
        catch (InvalidCastException ice) { Console.WriteLine("CAST FAILED: " + ice.Message); return 5; }
        uint bufFrames; ac.GetBufferSize(out bufFrames);
        hr = ac.Start();
        if (hr != 0) { Console.WriteLine("Start failed: 0x" + hr.ToString("X8")); return 4; }

        double sumSq = 0; double peak = 0; long total = 0; long silentFrames = 0;
        double deadline = Environment.TickCount + seconds * 1000;
        while (Environment.TickCount < deadline)
        {
            WaitForSingleObject(hEvent, 200);
            uint next;
            while (cc.GetNextPacketSize(out next) == 0 && next > 0)
            {
                IntPtr pData; uint frames; int flags; long t; long qpc;
                if (cc.GetBuffer(out pData, out frames, out flags, out t, out qpc) != 0) break;
                if (flags == AUDCLNT_BUFFERFLAGS_SILENT) silentFrames += frames;
                int bytesPerSample = wf.wBitsPerSample / 8;
                for (uint f = 0; f < frames; f++)
                {
                    double norm;
                    if (isFloat)
                    {
                        float[] chs = new float[wf.nChannels];
                        for (ushort c = 0; c < wf.nChannels; c++)
                        {
                            byte[] b4 = new byte[4];
                            Marshal.Copy(IntPtr.Add(pData, (int)(f * wf.nBlockAlign + c * 4)), b4, 0, 4);
                            chs[c] = BitConverter.ToSingle(b4, 0);
                        }
                        norm = chs[0];
                    }
                    else if (wf.wBitsPerSample == 16)
                    {
                        short v = (short)Marshal.ReadInt16(pData, (int)(f * wf.nBlockAlign));
                        norm = v / 32768.0;
                    }
                    else
                    {
                        norm = 0;
                    }
                    sumSq += norm * norm; total++;
                    if (Math.Abs(norm) > peak) peak = Math.Abs(norm);
                }
                cc.ReleaseBuffer(frames);
            }
        }
        ac.Stop();
        double rms = total > 0 ? Math.Sqrt(sumSq / total) : 0;
        double rmsDb = rms > 0 ? 20 * Math.Log10(rms) : -144.0;
        double peakDb = peak > 0 ? 20 * Math.Log10(peak) : -144.0;
        Console.WriteLine(string.Format("Captured {0} frames ({1:F1}s) from CABLE Output", total, total / (double)wf.nSamplesPerSec));
        Console.WriteLine(string.Format("RMS={0:F1} dBFS  Peak={1:F1} dBFS  silentFrames={2}", rmsDb, peakDb, silentFrames));
        if (total == 0) { Console.WriteLine("FAIL: no frames captured"); return 1; }
        if (rmsDb < -90) { Console.WriteLine("FAIL: essentially silent - bridge may not be pushing audio"); return 1; }
        if (rmsDb > -3) { Console.WriteLine("FAIL: near full scale constantly - suspicious / possible garbage"); return 1; }
        Console.WriteLine("PASS: live audio flowing through the virtual cable");
        return 0;
    }
}
