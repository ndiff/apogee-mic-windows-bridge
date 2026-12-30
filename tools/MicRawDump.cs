using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

// One-shot WinUSB diagnostic: open the MiC's WinUSB interface, alternate
// setting 1, SET_CUR 48 kHz, grab a few isochronous transfers and dump the
// raw packet bytes + lane statistics to stdout. Read-only with respect to
// audio routing: it does not touch WASAPI.
//
// Status (2026-12-30): UNVERIFIED on hardware in the fork development
// round. The bridge's format conclusions (48 kHz, 4-byte, MSB-aligned
// 24-in-32) rest on the lane statistics printed by this style of probe
// and on the live bridge; this file has not itself been run end-to-end.
// Treat its output as diagnostic aid, not as established fact.
static class MicRawDump
{
    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVICE_INTERFACE_DATA
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct USB_INTERFACE_DESCRIPTOR
    {
        public byte bLength, bDescriptorType, bInterfaceNumber, bAlternateSetting;
        public byte bNumEndpoints, bInterfaceClass, bInterfaceSubClass, bInterfaceProtocol, iInterface;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WINUSB_PIPE_INFORMATION_EX
    {
        public uint PipeType;
        public byte PipeId;
        public ushort MaximumPacketSize;
        public byte Interval;
        public uint MaximumBytesPerInterval;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct WINUSB_SETUP_PACKET
    {
        public byte RequestType;
        public byte Request;
        public ushort Value;
        public ushort Index;
        public ushort Length;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct USBD_ISO_PACKET_DESCRIPTOR
    {
        public uint Offset;
        public uint Length;
        public uint Status;
    }

    const uint DIGCF_PRESENT = 0x2;
    const uint DIGCF_DEVICEINTERFACE = 0x10;
    const uint GENERIC_READ = 0x80000000;
    const uint GENERIC_WRITE = 0x40000000;
    const uint FILE_SHARE_READ = 0x1;
    const uint FILE_SHARE_WRITE = 0x2;
    const uint OPEN_EXISTING = 0x3;
    const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    const int ERROR_IO_PENDING = 997;
    const uint WAIT_OBJECT_0 = 0x0;
    const uint WAIT_TIMEOUT = 0x102;

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
    static extern IntPtr SetupDiGetClassDevs(ref Guid ClassGuid, IntPtr Enumerator, IntPtr hwndParent, uint Flags);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
    static extern bool SetupDiEnumDeviceInterfaces(IntPtr DeviceInfoSet, IntPtr DeviceInfoData, ref Guid InterfaceClassGuid, uint MemberIndex, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
    static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr DeviceInfoSet, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData, IntPtr DeviceInterfaceDetailData, uint DeviceInterfaceDetailDataSize, out uint RequiredSize, IntPtr DeviceInfoData);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
    static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    static extern IntPtr CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr hObject);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr CreateEvent(IntPtr lpEventAttributes, bool bManualReset, bool bInitialState, string lpName);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool ResetEvent(IntPtr hEvent);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [DllImport("winusb.dll", SetLastError = true)]
    static extern bool WinUsb_Initialize(IntPtr DeviceHandle, out IntPtr InterfaceHandle);
    [DllImport("winusb.dll", SetLastError = true)]
    static extern bool WinUsb_Free(IntPtr InterfaceHandle);
    [DllImport("winusb.dll", SetLastError = true)]
    static extern bool WinUsb_GetAssociatedInterface(IntPtr InterfaceHandle, byte AssociatedInterfaceIndex, out IntPtr AssociatedInterfaceHandle);
    [DllImport("winusb.dll", SetLastError = true)]
    static extern bool WinUsb_QueryInterfaceSettings(IntPtr InterfaceHandle, byte AlternateInterfaceNumber, out USB_INTERFACE_DESCRIPTOR UsbAltInterfaceDescriptor);
    [DllImport("winusb.dll", SetLastError = true)]
    static extern bool WinUsb_SetCurrentAlternateSetting(IntPtr InterfaceHandle, byte SettingNumber);
    [DllImport("winusb.dll", SetLastError = true)]
    static extern bool WinUsb_QueryPipeEx(IntPtr InterfaceHandle, byte AlternateInterfaceNumber, byte PipeIndex, out WINUSB_PIPE_INFORMATION_EX PipeInformationEx);
    [DllImport("winusb.dll", SetLastError = true)]
    static extern bool WinUsb_ControlTransfer(IntPtr InterfaceHandle, WINUSB_SETUP_PACKET SetupPacket, byte[] Buffer, uint BufferLength, out uint LengthTransferred, IntPtr Overlapped);
    [DllImport("winusb.dll", SetLastError = true)]
    static extern bool WinUsb_RegisterIsochBuffer(IntPtr InterfaceHandle, byte PipeID, IntPtr Buffer, uint BufferLength, out IntPtr IsochBufferHandle);
    [DllImport("winusb.dll", SetLastError = true)]
    static extern bool WinUsb_UnregisterIsochBuffer(IntPtr IsochBufferHandle);
    [DllImport("winusb.dll", SetLastError = true)]
    static extern bool WinUsb_ReadIsochPipeAsap(IntPtr BufferHandle, uint Offset, uint Length, bool ContinueStream, uint NumberOfPackets, IntPtr IsoPacketDescriptors, IntPtr Overlapped);
    [DllImport("winusb.dll", SetLastError = true)]
    static extern bool WinUsb_GetOverlappedResult(IntPtr InterfaceHandle, IntPtr lpOverlapped, out uint lpNumberOfBytesTransferred, bool bWait);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool Kernel32_GetOverlappedResult(IntPtr hFile, IntPtr lpOverlapped, out uint lpNumberOfBytesTransferred, bool bWait);
    [DllImport("winusb.dll", SetLastError = true)]
    static extern bool WinUsb_AbortPipe(IntPtr InterfaceHandle, byte PipeID);

    static List<Guid> FindWinUsbGuids()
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
                                                    foreach (var s in multi) { Guid g; if (Guid.TryParse(s, out g) && !guids.Contains(g)) guids.Add(g); }
                                                var single = dp.GetValue("DeviceInterfaceGUID") as string;
                                                if (!string.IsNullOrEmpty(single)) { Guid g; if (Guid.TryParse(single, out g) && !guids.Contains(g)) guids.Add(g); }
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
        catch (Exception ex) { Console.WriteLine("FindWinUsbGuids exception: " + ex.Message); }
        Guid fallback = new Guid("A5DCBF10-6530-11D2-901F-00C04FB951ED");
        if (!guids.Contains(fallback)) guids.Add(fallback);
        return guids;
    }

    static string FindApogeePath()
    {
        foreach (var guid in FindWinUsbGuids())
        {
            Guid g = guid;
            IntPtr hDevInfo = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (hDevInfo == new IntPtr(-1)) continue;
            try
            {
                uint idx = 0;
                while (true)
                {
                    var ifData = new SP_DEVICE_INTERFACE_DATA();
                    ifData.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                    if (!SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref g, idx++, ref ifData)) break;
                    uint req = 0;
                    SetupDiGetDeviceInterfaceDetail(hDevInfo, ref ifData, IntPtr.Zero, 0, out req, IntPtr.Zero);
                    if (req == 0) continue;
                    IntPtr buf = Marshal.AllocHGlobal((int)req);
                    try
                    {
                        Marshal.WriteInt32(buf, 0, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetail(hDevInfo, ref ifData, buf, req, out req, IntPtr.Zero))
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
            finally { SetupDiDestroyDeviceInfoList(hDevInfo); }
        }
        return null;
    }

    static void ResetOverlapped(IntPtr ov, IntPtr evt)
    {
        for (int i = 0; i < 32; i++) Marshal.WriteByte(ov, i, 0);
        Marshal.WriteIntPtr(ov, IntPtr.Size == 8 ? 24 : 16, evt);
        ResetEvent(evt);
    }

    static string Hex(byte[] b, int off, int len)
    {
        var parts = new List<string>();
        for (int i = 0; i < len; i++) parts.Add(b[off + i].ToString("X2"));
        return string.Join(" ", parts);
    }

    static int Main(string[] args)
    {
        int transfersToGrab = args.Length > 0 ? int.Parse(args[0]) : 3;
        string devPath = FindApogeePath();
        Console.WriteLine("DevicePath: " + (devPath ?? "(not found)"));
        if (string.IsNullOrEmpty(devPath)) return 2;

        IntPtr hFile = CreateFile(devPath, GENERIC_READ | GENERIC_WRITE,
            FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero,
            OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (hFile == new IntPtr(-1)) { Console.WriteLine("CreateFile failed: " + Marshal.GetLastWin32Error()); return 3; }

        IntPtr hWinUsb = IntPtr.Zero, hIface1 = IntPtr.Zero;
        bool ownsIface1 = false;
        try
        {
            if (!WinUsb_Initialize(hFile, out hWinUsb)) { Console.WriteLine("WinUsb_Initialize failed: " + Marshal.GetLastWin32Error()); return 4; }
            USB_INTERFACE_DESCRIPTOR if0;
            WinUsb_QueryInterfaceSettings(hWinUsb, 0, out if0);
            Console.WriteLine(string.Format("Interface 0: number={0} alt={1} endpoints={2} class={3} subclass={4} protocol={5}",
                if0.bInterfaceNumber, if0.bAlternateSetting, if0.bNumEndpoints, if0.bInterfaceClass, if0.bInterfaceSubClass, if0.bInterfaceProtocol));
            if (if0.bInterfaceNumber == 1) hIface1 = hWinUsb;
            else
            {
                if (!WinUsb_GetAssociatedInterface(hWinUsb, 0, out hIface1)) { Console.WriteLine("GetAssociatedInterface failed: " + Marshal.GetLastWin32Error()); return 5; }
                ownsIface1 = true;
            }
            if (!WinUsb_SetCurrentAlternateSetting(hIface1, 1)) { Console.WriteLine("SetCurrentAlternateSetting(1) failed: " + Marshal.GetLastWin32Error()); return 6; }
            WINUSB_PIPE_INFORMATION_EX pipeEx;
            if (!WinUsb_QueryPipeEx(hIface1, 1, 0, out pipeEx)) { Console.WriteLine("QueryPipeEx failed: " + Marshal.GetLastWin32Error()); return 7; }
            Console.WriteLine(string.Format("Pipe: type={0} id=0x{1:X2} maxPacketSize={2} interval={3} maxBytesPerInterval={4}",
                pipeEx.PipeType, pipeEx.PipeId, pipeEx.MaximumPacketSize, pipeEx.Interval, pipeEx.MaximumBytesPerInterval));

            // SET_CUR 48 kHz, same as the bridge
            uint xferLen;
            byte[] rateBuf = new byte[] { (byte)(48000 & 0xFF), (byte)((48000 >> 8) & 0xFF), (byte)((48000 >> 16) & 0xFF) };
            var setFreq = new WINUSB_SETUP_PACKET { RequestType = 0x22, Request = 0x01, Value = 0x0100, Index = pipeEx.PipeId, Length = 3 };
            bool scOk = WinUsb_ControlTransfer(hWinUsb, setFreq, rateBuf, 3, out xferLen, IntPtr.Zero);
            Console.WriteLine("SET_CUR 48kHz ok=" + scOk + " err=" + Marshal.GetLastWin32Error() + " transferred=" + xferLen);

            const int PKTS = 8;
            uint bytesPerPkt = pipeEx.MaximumBytesPerInterval > 0 ? pipeEx.MaximumBytesPerInterval : pipeEx.MaximumPacketSize;
            uint bufLen = PKTS * bytesPerPkt;
            IntPtr bufPtr = Marshal.AllocHGlobal((int)bufLen);
            IntPtr packetsPtr = Marshal.AllocHGlobal((int)(PKTS * 12));
            IntPtr ovPtr = Marshal.AllocHGlobal(32);
            IntPtr evt = CreateEvent(IntPtr.Zero, true, false, null);
            IntPtr isoHandle;
            try
            {
                if (!WinUsb_RegisterIsochBuffer(hIface1, pipeEx.PipeId, bufPtr, bufLen, out isoHandle))
                { Console.WriteLine("RegisterIsochBuffer failed: " + Marshal.GetLastWin32Error()); return 8; }
                try
                {
                    int grabbed = 0;
                    long totalNonZeroLane0 = 0, totalNonSignLane3 = 0, totalSamples = 0;
                    double sumSq = 0; double peak = 0;
                    while (grabbed < transfersToGrab)
                    {
                        ResetOverlapped(ovPtr, evt);
                        for (int i = 0; i < (int)(PKTS * 12); i++) Marshal.WriteByte(packetsPtr, i, 0);
                        bool ok = WinUsb_ReadIsochPipeAsap(isoHandle, 0, bufLen, false, PKTS, packetsPtr, ovPtr);
                        int err = Marshal.GetLastWin32Error();
                        Console.WriteLine(string.Format("  ReadIsochPipeAsap ok={0} err={1} hWinUsb=0x{2:X} hIface1=0x{3:X} iso=0x{4:X} evt=0x{5:X} bufLen={6}",
                            ok, err, hWinUsb.ToInt64(), hIface1.ToInt64(), isoHandle.ToInt64(), evt.ToInt64(), bufLen));
                        if (!ok && err != ERROR_IO_PENDING) { Console.WriteLine("ReadIsochPipeAsap failed: " + err); break; }
                        uint wr = WaitForSingleObject(evt, 3000);
                        Console.WriteLine("  WaitForSingleObject wr=0x" + wr.ToString("X8"));
                        if (wr != WAIT_OBJECT_0) { Console.WriteLine("Wait timeout (wr=" + wr + ")"); break; }
                        byte[] ovDump = new byte[32]; Marshal.Copy(ovPtr, ovDump, 0, 32);
                        Console.WriteLine("  OVERLAPPED bytes 0..31: " + BitConverter.ToString(ovDump));
                        uint dummy;
                        bool gorOk = WinUsb_GetOverlappedResult(hIface1, ovPtr, out dummy, false);
                        Console.WriteLine("  WinUsb_GetOverlappedResult(hIface1) ok=" + gorOk + " err=" + Marshal.GetLastWin32Error() + " bytes=" + dummy);
                        if (!gorOk)
                        {
                            uint dummy2;
                            bool gor2 = WinUsb_GetOverlappedResult(hWinUsb, ovPtr, out dummy2, false);
                            Console.WriteLine("  WinUsb_GetOverlappedResult(hWinUsb) ok=" + gor2 + " err=" + Marshal.GetLastWin32Error() + " bytes=" + dummy2);
                        }
                        // NOTE: WinUsb_GetOverlappedResult returns 87 for this
                        // interface handle on this system; the packet descriptors
                        // are already filled once the event fires, so read them
                        // directly (same as a successful GetOverlappedResult would).
                        Console.WriteLine("--- Transfer " + grabbed + " ---");
                        for (int p = 0; p < PKTS; p++)
                        {
                            var pd = (USBD_ISO_PACKET_DESCRIPTOR)Marshal.PtrToStructure(
                                IntPtr.Add(packetsPtr, p * 12), typeof(USBD_ISO_PACKET_DESCRIPTOR));
                            Console.WriteLine(string.Format("  pkt {0}: Offset={1} Length={2} Status=0x{3:X8}", p, pd.Offset, pd.Length, pd.Status));
                            if (pd.Status == 0 && pd.Length >= 4 && pd.Offset + pd.Length <= bufLen)
                            {
                                byte[] pktBytes = new byte[bytesPerPkt];
                                Marshal.Copy(IntPtr.Add(bufPtr, (int)pd.Offset), pktBytes, 0, (int)pd.Length);
                                Console.WriteLine("    first 16 bytes: " + Hex(pktBytes, 0, Math.Min(16, (int)pd.Length)));
                                Console.WriteLine("    first 4 subframes: " +
                                    Hex(pktBytes, 0, Math.Min(16, (int)pd.Length)));
                                for (int s = 0; s + 3 < (int)pd.Length; s += 4)
                                {
                                    if (pktBytes[s] != 0) totalNonZeroLane0++;
                                    if (pktBytes[s + 3] != 0x00 && pktBytes[s + 3] != 0xFF) totalNonSignLane3++;
                                    totalSamples++;
                                    // MSB-aligned decode
                                    int v = (pktBytes[s + 1] << 8) | (pktBytes[s + 2] << 16) | (pktBytes[s + 3] << 24);
                                    double sample = v / 2147483648.0;
                                    sumSq += sample * sample;
                                    if (Math.Abs(sample) > peak) peak = Math.Abs(sample);
                                }
                            }
                        }
                        grabbed++;
                    }
                    Console.WriteLine("=== Summary ===");
                    Console.WriteLine(string.Format("transfers grabbed: {0}", grabbed));
                    Console.WriteLine(string.Format("samples (4-byte subframes): {0}", totalSamples));
                    Console.WriteLine(string.Format("nonZeroLane0: {0}  nonSignLane3: {1}", totalNonZeroLane0, totalNonSignLane3));
                    double rms = totalSamples > 0 ? Math.Sqrt(sumSq / totalSamples) : 0;
                    Console.WriteLine(string.Format("MSB-aligned RMS={0:F1} dBFS  Peak={1:F1} dBFS",
                        rms > 0 ? 20 * Math.Log10(rms) : -144.0,
                        peak > 0 ? 20 * Math.Log10(peak) : -144.0));
                }
                finally { WinUsb_UnregisterIsochBuffer(isoHandle); }
            }
            finally
            {
                Marshal.FreeHGlobal(bufPtr);
                Marshal.FreeHGlobal(packetsPtr);
                Marshal.FreeHGlobal(ovPtr);
                CloseHandle(evt);
            }
        }
        finally
        {
            if (ownsIface1 && hIface1 != IntPtr.Zero) WinUsb_Free(hIface1);
            if (hWinUsb != IntPtr.Zero) WinUsb_Free(hWinUsb);
            CloseHandle(hFile);
        }
        return 0;
    }
}
