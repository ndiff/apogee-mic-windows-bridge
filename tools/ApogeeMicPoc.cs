using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace ApogeeMicPoc
{
    class Program
    {
        const uint GENERIC_READ = 0x80000000;
        const uint GENERIC_WRITE = 0x40000000;
        const uint FILE_SHARE_READ = 1;
        const uint FILE_SHARE_WRITE = 2;
        const uint OPEN_EXISTING = 3;
        const uint FILE_ATTRIBUTE_NORMAL = 0x80;
        const uint FILE_FLAG_OVERLAPPED = 0x40000000;
        const uint DIGCF_PRESENT = 0x02;
        const uint DIGCF_DEVICEINTERFACE = 0x10;
        const int ERROR_IO_PENDING = 997;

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
            public byte bLength;
            public byte bDescriptorType;
            public byte bInterfaceNumber;
            public byte bAlternateSetting;
            public byte bNumEndpoints;
            public byte bInterfaceClass;
            public byte bInterfaceSubClass;
            public byte bInterfaceProtocol;
            public byte iInterface;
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

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
        static extern IntPtr SetupDiGetClassDevs(ref Guid ClassGuid, IntPtr Enumerator, IntPtr hwndParent, uint Flags);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
        static extern bool SetupDiEnumDeviceInterfaces(IntPtr DeviceInfoSet, IntPtr DeviceInfoData, ref Guid InterfaceClassGuid, uint MemberIndex, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)]
        static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr DeviceInfoSet, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData, IntPtr DeviceInterfaceDetailData, uint DeviceInterfaceDetailDataSize, out uint RequiredSize, IntPtr DeviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        static extern IntPtr CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr CreateEvent(IntPtr lpEventAttributes, bool bManualReset, bool bInitialState, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool ResetEvent(IntPtr hEvent);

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
        static extern bool WinUsb_ReadIsochPipe(IntPtr BufferHandle, uint Offset, uint Length, ref uint FrameNumber, uint NumberOfPackets, IntPtr IsoPacketDescriptors, IntPtr Overlapped);

        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_GetCurrentFrameNumber(IntPtr InterfaceHandle, out uint CurrentFrameNumber, out long TimeStamp);

        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_GetOverlappedResult(IntPtr InterfaceHandle, IntPtr lpOverlapped, out uint lpNumberOfBytesTransferred, bool bWait);

        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_ResetPipe(IntPtr InterfaceHandle, byte PipeID);

        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_AbortPipe(IntPtr InterfaceHandle, byte PipeID);

        static List<Guid> FindWinUsbGuidsFromRegistry()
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
                                        Console.WriteLine("Registry: " + devName + "\\" + instName + " Service=" + svc);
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
            catch (Exception ex)
            {
                Console.WriteLine("Registry lookup warning: " + ex.Message);
            }

            Guid usbDevGuid = new Guid("A5DCBF10-6530-11D2-901F-00C04FB951ED");
            if (!guids.Contains(usbDevGuid)) guids.Add(usbDevGuid);
            return guids;
        }

        static string FindApogeeDevicePath(List<Guid> guids)
        {
            foreach (var guid in guids)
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
                            Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetail(hDevInfo, ref ifData, buf, req, out req, IntPtr.Zero))
                        {
                            string path = Marshal.PtrToStringAuto(IntPtr.Add(buf, 4));
                            if (path != null &&
                                (path.IndexOf("vid_0c60&pid_000b", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 path.IndexOf("vid_0c60&pid_001b", StringComparison.OrdinalIgnoreCase) >= 0))
                            {
                                Console.WriteLine("Found WinUSB device path via GUID " + g + ":\n  " + path);
                                return path;
                            }
                        }
                        }
                        finally
                        {
                            Marshal.FreeHGlobal(buf);
                        }
                    }
                }
                finally
                {
                    SetupDiDestroyDeviceInfoList(hDevInfo);
                }
            }
            return null;
        }

        class IsoTransfer
        {
            public IntPtr BufferPtr;
            public uint BufferLen;
            public IntPtr IsochHandle;
            public IntPtr PacketsPtr;
            public uint NumPackets;
            public IntPtr OverlappedPtr;
            public IntPtr EventHandle;
            public bool Pending;

            public void ResetOverlapped()
            {
                for (int i = 0; i < 32; i++) Marshal.WriteByte(OverlappedPtr, i, 0);
                // On x64, OVERLAPPED.hEvent is at offset 24 (Internal=8, InternalHigh=8, Offset=4, OffsetHigh=4)
                Marshal.WriteIntPtr(OverlappedPtr, IntPtr.Size == 8 ? 24 : 16, EventHandle);
                ResetEvent(EventHandle);
                for (int i = 0; i < (int)(NumPackets * 12); i++) Marshal.WriteByte(PacketsPtr, i, 0);
            }

            public USBD_ISO_PACKET_DESCRIPTOR GetPacket(int index)
            {
                return (USBD_ISO_PACKET_DESCRIPTOR)Marshal.PtrToStructure(IntPtr.Add(PacketsPtr, index * 12), typeof(USBD_ISO_PACKET_DESCRIPTOR));
            }
        }

        static void WriteWav(string path, int sampleRate, int bitsPerSample, byte[] pcmBytes)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var bw = new BinaryWriter(fs))
            {
                short channels = 1;
                short blockAlign = (short)(channels * (bitsPerSample / 8));
                int byteRate = sampleRate * blockAlign;
                bw.Write(new char[] { 'R', 'I', 'F', 'F' });
                bw.Write(36 + pcmBytes.Length);
                bw.Write(new char[] { 'W', 'A', 'V', 'E' });
                bw.Write(new char[] { 'f', 'm', 't', ' ' });
                bw.Write(16);
                bw.Write((short)1); // PCM
                bw.Write(channels);
                bw.Write(sampleRate);
                bw.Write(byteRate);
                bw.Write(blockAlign);
                bw.Write((short)bitsPerSample);
                bw.Write(new char[] { 'd', 'a', 't', 'a' });
                bw.Write(pcmBytes.Length);
                bw.Write(pcmBytes);
            }
        }

        static int Main(string[] args)
        {
            int sampleRate = 48000;
            int durationSec = 3;
            string outDir = AppDomain.CurrentDomain.BaseDirectory;

            if (args.Length >= 1) int.TryParse(args[0], out sampleRate);
            if (args.Length >= 2) int.TryParse(args[1], out durationSec);

            Console.WriteLine("=== Apogee MiC (PID_000B REV_0202 / PID_001B REV_0201) WinUSB Isochronous Capture PoC ===");
            Console.WriteLine("Target: " + sampleRate + " Hz, " + durationSec + " seconds");
            Console.WriteLine("WINUSB_PIPE_INFORMATION_EX size = " + Marshal.SizeOf(typeof(WINUSB_PIPE_INFORMATION_EX)));

            var guids = FindWinUsbGuidsFromRegistry();
            string path = FindApogeeDevicePath(guids);
            if (string.IsNullOrEmpty(path))
            {
                Console.WriteLine("ERROR: Could not find an Apogee MiC bound to WinUSB.");
                Console.WriteLine("Make sure Zadig bound WinUSB to the MiC (VID_0C60 PID_000B for the original MiC, PID_001B for MiC 96k).");
                return 1;
            }

            IntPtr hFile = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (hFile == new IntPtr(-1))
            {
                Console.WriteLine("ERROR: CreateFile failed: Win32=" + Marshal.GetLastWin32Error());
                return 2;
            }

            IntPtr hWinUsb = IntPtr.Zero;
            IntPtr hIface1 = IntPtr.Zero;
            bool ownsIface1 = false;

            try
            {
                if (!WinUsb_Initialize(hFile, out hWinUsb))
                {
                    Console.WriteLine("ERROR: WinUsb_Initialize failed: Win32=" + Marshal.GetLastWin32Error());
                    return 3;
                }

                USB_INTERFACE_DESCRIPTOR if0Desc;
                if (WinUsb_QueryInterfaceSettings(hWinUsb, 0, out if0Desc))
                {
                    Console.WriteLine(string.Format("Primary interface: num={0}, alt={1}, eps={2}, class=0x{3:X2}/0x{4:X2}",
                        if0Desc.bInterfaceNumber, if0Desc.bAlternateSetting, if0Desc.bNumEndpoints, if0Desc.bInterfaceClass, if0Desc.bInterfaceSubClass));
                }

                if (if0Desc.bInterfaceNumber == 1)
                {
                    hIface1 = hWinUsb;
                }
                else
                {
                    if (!WinUsb_GetAssociatedInterface(hWinUsb, 0, out hIface1))
                    {
                        Console.WriteLine("ERROR: WinUsb_GetAssociatedInterface(0) failed: Win32=" + Marshal.GetLastWin32Error());
                        return 4;
                    }
                    ownsIface1 = true;
                }

                USB_INTERFACE_DESCRIPTOR if1Alt1;
                if (WinUsb_QueryInterfaceSettings(hIface1, 1, out if1Alt1))
                {
                    Console.WriteLine(string.Format("Streaming interface alt 1: num={0}, alt={1}, eps={2}, class=0x{3:X2}/0x{4:X2}",
                        if1Alt1.bInterfaceNumber, if1Alt1.bAlternateSetting, if1Alt1.bNumEndpoints, if1Alt1.bInterfaceClass, if1Alt1.bInterfaceSubClass));
                }

                if (!WinUsb_SetCurrentAlternateSetting(hIface1, 1))
                {
                    Console.WriteLine("ERROR: WinUsb_SetCurrentAlternateSetting(1) failed: Win32=" + Marshal.GetLastWin32Error());
                    return 5;
                }
                Console.WriteLine("Activated Interface 1 Alternate Setting 1.");

                WINUSB_PIPE_INFORMATION_EX pipeEx;
                if (!WinUsb_QueryPipeEx(hIface1, 1, 0, out pipeEx))
                {
                    Console.WriteLine("ERROR: WinUsb_QueryPipeEx failed: Win32=" + Marshal.GetLastWin32Error());
                    return 6;
                }
                Console.WriteLine(string.Format("Pipe 0: PipeId=0x{0:X2}, Type={1}, MaxPkt={2}, Interval={3}, MaxBytesPerInterval={4}",
                    pipeEx.PipeId, pipeEx.PipeType, pipeEx.MaximumPacketSize, pipeEx.Interval, pipeEx.MaximumBytesPerInterval));

                // Zero-fill with sentinel 0xAA to prove received bytes actually came from USB
                const int NUM_XFERS = 4;
                const uint PACKETS_PER_XFER = 16;
                uint bytesPerPacket = pipeEx.MaximumBytesPerInterval > 0 ? pipeEx.MaximumBytesPerInterval : pipeEx.MaximumPacketSize;
                uint bufLen = PACKETS_PER_XFER * bytesPerPacket;

                var xfers = new IsoTransfer[NUM_XFERS];
                for (int i = 0; i < NUM_XFERS; i++)
                {
                    var x = new IsoTransfer();
                    x.BufferLen = bufLen;
                    x.NumPackets = PACKETS_PER_XFER;
                    x.BufferPtr = Marshal.AllocHGlobal((int)bufLen);
                    for (int k = 0; k < (int)bufLen; k++) Marshal.WriteByte(x.BufferPtr, k, 0xAA);
                    x.PacketsPtr = Marshal.AllocHGlobal((int)(PACKETS_PER_XFER * 12));
                    x.OverlappedPtr = Marshal.AllocHGlobal(32);
                    x.EventHandle = CreateEvent(IntPtr.Zero, true, false, null);
                    x.ResetOverlapped();
                    if (!WinUsb_RegisterIsochBuffer(hIface1, pipeEx.PipeId, x.BufferPtr, bufLen, out x.IsochHandle))
                    {
                        Console.WriteLine("ERROR: WinUsb_RegisterIsochBuffer[" + i + "] failed: Win32=" + Marshal.GetLastWin32Error());
                        return 7;
                    }
                    xfers[i] = x;
                }

                // Set sample rate IMMEDIATELY before starting isochronous reads (no sleep!)
                byte[] rateBuf = new byte[3];
                rateBuf[0] = (byte)(sampleRate & 0xFF);
                rateBuf[1] = (byte)((sampleRate >> 8) & 0xFF);
                rateBuf[2] = (byte)((sampleRate >> 16) & 0xFF);

                var setFreq = new WINUSB_SETUP_PACKET
                {
                    RequestType = 0x22,
                    Request = 0x01,
                    Value = 0x0100,
                    Index = pipeEx.PipeId,
                    Length = 3
                };
                uint xferLen;
                if (!WinUsb_ControlTransfer(hWinUsb, setFreq, rateBuf, 3, out xferLen, IntPtr.Zero))
                {
                    Console.WriteLine("WARNING: SET_CUR sample rate failed: Win32=" + Marshal.GetLastWin32Error());
                }
                else
                {
                    Console.WriteLine("SET_CUR sample rate = " + sampleRate + " Hz succeeded (" + xferLen + " bytes).");
                    // Note: on the original MiC (PID_000B) a 96 kHz request is
                    // accepted but the device still emits 48 kHz / 4-byte
                    // frames (verified 2026-12-29). Width inference below
                    // uses the requested rate as an assumption only; check
                    // bytesPerPacket against rate x width before trusting
                    // the resulting WAV header rate.
                }

                var rawAudio = new MemoryStream(sampleRate * 4 * (durationSec + 1));
                int totalTransfersNeeded = (durationSec * 1000) / (int)PACKETS_PER_XFER + 2;
                int submitted = 0;
                int completed = 0;
                long goodPackets = 0;
                long errorPackets = 0;
                long zeroLenPackets = 0;
                uint lastErrStatus = 0;
                int failLogCount = 0;

                Console.WriteLine("Recording for " + durationSec + " seconds... SPEAK INTO THE MIC NOW!");

                try
                {
                    // Prime queue
                    for (int i = 0; i < NUM_XFERS; i++)
                    {
                        xfers[i].ResetOverlapped();
                        bool cont = (submitted > 0);
                        bool ok = WinUsb_ReadIsochPipeAsap(xfers[i].IsochHandle, 0, bufLen, cont, PACKETS_PER_XFER, xfers[i].PacketsPtr, xfers[i].OverlappedPtr);
                        int err = Marshal.GetLastWin32Error();
                        if (!ok && err != ERROR_IO_PENDING)
                        {
                            Console.WriteLine("ERROR: Initial ReadIsochPipeAsap[" + i + "] failed: Win32=" + err);
                            return 8;
                        }
                        xfers[i].Pending = true;
                        submitted++;
                    }

                    byte[] copyScratch = new byte[bytesPerPacket];
                    int cur = 0;
                    while (completed < totalTransfersNeeded)
                    {
                        var x = xfers[cur];
                        uint dummy;
                        bool gotOk = WinUsb_GetOverlappedResult(hIface1, x.OverlappedPtr, out dummy, true);
                        int gotErr = Marshal.GetLastWin32Error();
                        x.Pending = false;
                        completed++;

                        if (!gotOk)
                        {
                            if (failLogCount < 3)
                            {
                                Console.WriteLine(string.Format("WARNING: GetOverlappedResult failed on xfer {0}: Win32={1}", completed - 1, gotErr));
                                for (int p = 0; p < PACKETS_PER_XFER; p++)
                                {
                                    var pd = x.GetPacket(p);
                                    if (p < 8 || pd.Length > 0)
                                    {
                                        Console.WriteLine(string.Format("  p[{0}]: off={1}, len={2}, st=0x{3:X8}", p, pd.Offset, pd.Length, pd.Status));
                                        if (pd.Length > 0 && pd.Offset + pd.Length <= x.BufferLen)
                                        {
                                            goodPackets++;
                                            Marshal.Copy(IntPtr.Add(x.BufferPtr, (int)pd.Offset), copyScratch, 0, (int)pd.Length);
                                            rawAudio.Write(copyScratch, 0, (int)pd.Length);
                                            if (p < 2)
                                            {
                                                Console.Write("    hex[0..31]: ");
                                                for (int b = 0; b < Math.Min(32, (int)pd.Length); b++) Console.Write(copyScratch[b].ToString("X2") + " ");
                                                Console.WriteLine();
                                            }
                                        }
                                    }
                                }
                                failLogCount++;
                            }
                            if (failLogCount >= 3) break;
                        }
                        else
                        {
                            for (int p = 0; p < PACKETS_PER_XFER; p++)
                            {
                                var pd = x.GetPacket(p);
                                if (pd.Status == 0)
                                {
                                    if (pd.Length > 0 && pd.Offset + pd.Length <= x.BufferLen)
                                    {
                                        goodPackets++;
                                        Marshal.Copy(IntPtr.Add(x.BufferPtr, (int)pd.Offset), copyScratch, 0, (int)pd.Length);
                                        rawAudio.Write(copyScratch, 0, (int)pd.Length);
                                    }
                                    else
                                    {
                                        zeroLenPackets++;
                                    }
                                }
                                else
                                {
                                    errorPackets++;
                                    lastErrStatus = pd.Status;
                                }
                            }
                        }

                        if (submitted < totalTransfersNeeded)
                        {
                            x.ResetOverlapped();
                            bool ok = WinUsb_ReadIsochPipeAsap(x.IsochHandle, 0, bufLen, true, PACKETS_PER_XFER, x.PacketsPtr, x.OverlappedPtr);
                            int err = Marshal.GetLastWin32Error();
                            if (!ok && err != ERROR_IO_PENDING)
                            {
                                Console.WriteLine("WARNING: Resubmit ReadIsochPipeAsap failed: Win32=" + err);
                                break;
                            }
                            x.Pending = true;
                            submitted++;
                        }

                        cur = (cur + 1) % NUM_XFERS;
                    }
                    // Quick sanity check if Asap fails: try single explicit-frame WinUsb_ReadIsochPipe
                    if (goodPackets == 0)
                    {
                        uint fnum; long fts;
                        if (WinUsb_GetCurrentFrameNumber(hWinUsb, out fnum, out fts))
                        {
                            uint startFrame = fnum + 20;
                            Console.WriteLine("Trying fallback WinUsb_ReadIsochPipe at explicit frame " + startFrame + " (8 packets)...");
                            var x0 = xfers[0];
                            x0.ResetOverlapped();
                            uint len8 = 8 * bytesPerPacket;
                            bool ok8 = WinUsb_ReadIsochPipe(x0.IsochHandle, 0, len8, ref startFrame, 8, x0.PacketsPtr, x0.OverlappedPtr);
                            int err8 = Marshal.GetLastWin32Error();
                            Console.WriteLine("  ReadIsochPipe submit ok=" + ok8 + " err=" + err8 + " nextFrame=" + startFrame);
                            if (ok8 || err8 == ERROR_IO_PENDING)
                            {
                                uint d8;
                                bool g8 = WinUsb_GetOverlappedResult(hIface1, x0.OverlappedPtr, out d8, true);
                                int ge8 = Marshal.GetLastWin32Error();
                                Console.WriteLine("  ReadIsochPipe result ok=" + g8 + " err=" + ge8 + " bytes=" + d8);
                                for (int p = 0; p < 8; p++)
                                {
                                    var pd = x0.GetPacket(p);
                                    Console.WriteLine(string.Format("    pkt[{0}]: off={1}, len={2}, status=0x{3:X8}", p, pd.Offset, pd.Length, pd.Status));
                                }
                            }
                        }
                    }
                }
                finally
                {
                    WinUsb_AbortPipe(hIface1, pipeEx.PipeId);
                    for (int i = 0; i < NUM_XFERS; i++)
                    {
                        if (xfers[i] != null)
                        {
                            if (xfers[i].Pending)
                            {
                                uint dummy;
                                WinUsb_GetOverlappedResult(hIface1, xfers[i].OverlappedPtr, out dummy, true);
                            }
                            if (xfers[i].IsochHandle != IntPtr.Zero) WinUsb_UnregisterIsochBuffer(xfers[i].IsochHandle);
                            if (xfers[i].BufferPtr != IntPtr.Zero) Marshal.FreeHGlobal(xfers[i].BufferPtr);
                            if (xfers[i].PacketsPtr != IntPtr.Zero) Marshal.FreeHGlobal(xfers[i].PacketsPtr);
                            if (xfers[i].OverlappedPtr != IntPtr.Zero) Marshal.FreeHGlobal(xfers[i].OverlappedPtr);
                            if (xfers[i].EventHandle != IntPtr.Zero) CloseHandle(xfers[i].EventHandle);
                        }
                    }
                    WinUsb_SetCurrentAlternateSetting(hIface1, 0);
                }

                byte[] raw = rawAudio.ToArray();
                Console.WriteLine();
                Console.WriteLine("=== CAPTURE SUMMARY ===");
                Console.WriteLine(string.Format("Packets: good={0}, zeroLen={1}, err={2} (lastErr=0x{3:X8})", goodPackets, zeroLenPackets, errorPackets, lastErrStatus));
                Console.WriteLine(string.Format("Total raw bytes: {0}", raw.Length));

                if (raw.Length == 0)
                {
                    Console.WriteLine("NO AUDIO DATA RECEIVED.");
                    return 9;
                }

                // Infer sample width from the isochronous packet size: at 1 ms
                // intervals, bytesPerPacket = samplesPerMs * bytesPerSample.
                // 48k: 48 samples/ms (96 bytes=2B, 144 bytes=3B, 192 bytes=4B)
                // 44.1k: 44.1 samples/ms (88/132/176 bytes) - packet sizes are
                // rounded up by the host, so use the requested rate to decide.
                double samplesPerMs = sampleRate / 1000.0;
                int bytesPerSample = 4;
                int expected = (int)Math.Round(samplesPerMs * 4);
                if (Math.Abs(bytesPerPacket - (int)Math.Round(samplesPerMs * 2)) <= 2) bytesPerSample = 2;
                else if (Math.Abs(bytesPerPacket - (int)Math.Round(samplesPerMs * 3)) <= 2) bytesPerSample = 3;
                else if (Math.Abs(bytesPerPacket - expected) <= 2) bytesPerSample = 4;
                else bytesPerSample = (int)Math.Round((double)bytesPerPacket / samplesPerMs);
                if (bytesPerSample < 2 || bytesPerSample > 4) bytesPerSample = 4;
                Console.WriteLine(string.Format("Inferred sample width: {0} bytes (bytesPerPacket={1}, rate={2} Hz)", bytesPerSample, bytesPerPacket, sampleRate));

                int numSamples = raw.Length / bytesPerSample;
                Console.WriteLine(string.Format("Samples: {0} (~{1:F2} sec at {2} Hz)", numSamples, (double)numSamples / sampleRate, sampleRate));

                // For 4-byte containers, detect 24-bit alignment by lane statistics.
                // Case A (MSB-aligned, e.g. S32_LE): byte 0 always 0x00, bytes 1..3 hold signed 24-bit
                // Case B (LSB-aligned, e.g. S24_32LE): byte 3 always 0x00/0xFF (sign ext), bytes 0..2 hold signed 24-bit
                bool is24In32 = (bytesPerSample == 4);
                bool isLsbAligned = false;
                if (is24In32)
                {
                    long[] nonZeroLane = new long[4];
                    long nonSignLane3 = 0;
                    for (int i = 0; i < numSamples; i++)
                    {
                        int o = i * 4;
                        if (raw[o] != 0) nonZeroLane[0]++;
                        if (raw[o + 1] != 0) nonZeroLane[1]++;
                        if (raw[o + 2] != 0) nonZeroLane[2]++;
                        if (raw[o + 3] != 0) nonZeroLane[3]++;
                        if (raw[o + 3] != 0x00 && raw[o + 3] != 0xFF) nonSignLane3++;
                    }
                    isLsbAligned = (nonZeroLane[0] > 0 && nonSignLane3 == 0);
                    Console.WriteLine(string.Format("24-in-32 lane stats: b0={0} b1={1} b2={2} b3={3} (b3 not 00/FF: {4}) -> {5}",
                        nonZeroLane[0], nonZeroLane[1], nonZeroLane[2], nonZeroLane[3], nonSignLane3,
                        isLsbAligned ? "LSB-aligned (bytes 0..2)" : "MSB-aligned (bytes 1..3)"));
                }

                double sumSq = 0;
                double peak = 0;
                byte[] outPcm;
                int outBits;
                if (bytesPerSample == 2)
                {
                    // 16-bit PCM, little-endian. Write WAV directly.
                    outBits = 16;
                    outPcm = new byte[numSamples * 2];
                    for (int i = 0; i < numSamples; i++)
                    {
                        short v = (short)(raw[i * 2] | (raw[i * 2 + 1] << 8));
                        outPcm[i * 2] = raw[i * 2];
                        outPcm[i * 2 + 1] = raw[i * 2 + 1];
                        double norm = v / 32768.0;
                        sumSq += norm * norm;
                        if (Math.Abs(norm) > peak) peak = Math.Abs(norm);
                    }
                }
                else if (bytesPerSample == 3)
                {
                    // 24-bit PCM, little-endian.
                    outBits = 24;
                    outPcm = new byte[numSamples * 3];
                    for (int i = 0; i < numSamples; i++)
                    {
                        int o = i * 3;
                        int val = raw[o] | (raw[o + 1] << 8) | (raw[o + 2] << 16);
                        if ((val & 0x800000) != 0) val |= unchecked((int)0xFF000000);
                        outPcm[o] = raw[o];
                        outPcm[o + 1] = raw[o + 1];
                        outPcm[o + 2] = raw[o + 2];
                        double norm = val / 8388608.0;
                        sumSq += norm * norm;
                        if (Math.Abs(norm) > peak) peak = Math.Abs(norm);
                    }
                }
                else
                {
                    // 4-byte container: either 24-in-32 (detected) or true 32-bit.
                    outBits = 24;
                    outPcm = new byte[numSamples * 3];
                    for (int i = 0; i < numSamples; i++)
                    {
                        int o = i * 4;
                        byte s0, s1, s2;
                        if (isLsbAligned)
                        {
                            s0 = raw[o]; s1 = raw[o + 1]; s2 = raw[o + 2];
                        }
                        else
                        {
                            s0 = raw[o + 1]; s1 = raw[o + 2]; s2 = raw[o + 3];
                        }
                        outPcm[i * 3] = s0;
                        outPcm[i * 3 + 1] = s1;
                        outPcm[i * 3 + 2] = s2;
                        int val = s0 | (s1 << 8) | (s2 << 16);
                        if ((val & 0x800000) != 0) val |= unchecked((int)0xFF000000);
                        double norm = val / 8388608.0;
                        sumSq += norm * norm;
                        if (Math.Abs(norm) > peak) peak = Math.Abs(norm);
                    }
                }

                double rms = Math.Sqrt(sumSq / Math.Max(1, numSamples));
                double rmsDb = rms > 0 ? 20.0 * Math.Log10(rms) : -144.0;
                double peakDb = peak > 0 ? 20.0 * Math.Log10(peak) : -144.0;
                Console.WriteLine(string.Format("Audio level: Peak = {0:F1} dBFS, RMS = {1:F1} dBFS ({2}-bit output)", peakDb, rmsDb, outBits));

                string wavPath = Path.Combine(outDir, "mic_test.wav");
                WriteWav(wavPath, sampleRate, outBits, outPcm);
                Console.WriteLine("Saved WAV: " + wavPath);
                return 0;
            }
            finally
            {
                if (ownsIface1 && hIface1 != IntPtr.Zero) WinUsb_Free(hIface1);
                if (hWinUsb != IntPtr.Zero) WinUsb_Free(hWinUsb);
                CloseHandle(hFile);
            }
        }
    }
}
