"""Independent CPU probe: run ApogeeMicBridge.exe --selftest N and read GetProcessTimes."""
import ctypes
import os
import subprocess
import sys
import time

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def cpu_ms(pid):
    k32 = ctypes.windll.kernel32
    handle = k32.OpenProcess(0x1000, False, pid)  # PROCESS_QUERY_LIMITED_INFORMATION
    if not handle:
        return None
    creation, exit_, kernel, user = (ctypes.c_ulonglong() for _ in range(4))
    ok = k32.GetProcessTimes(handle, ctypes.byref(creation), ctypes.byref(exit_),
                             ctypes.byref(kernel), ctypes.byref(user))
    k32.CloseHandle(handle)
    return (kernel.value + user.value) / 10000.0 if ok else None


def main():
    sec = int(sys.argv[1]) if len(sys.argv) > 1 else 10
    args = [os.path.join(REPO, "ApogeeMicBridge.exe"), "--selftest", str(sec)]
    if len(sys.argv) > 2 and sys.argv[2] == "--no-denoise":
        args.append("--no-denoise")
    t0 = time.perf_counter()
    p = subprocess.Popen(args, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    samples = []
    last = None
    while p.poll() is None:
        c = cpu_ms(p.pid)
        if c is not None:
            samples.append((time.perf_counter() - t0, c))
            last = c
        time.sleep(0.5)
    wall = time.perf_counter() - t0
    end = cpu_ms(p.pid)
    if end is None:
        end = last or 0.0
    print(f"pid={p.pid} wall={wall:.2f}s cpu_ms={end:.1f} pct_one_core={100*end/(wall*1000):.2f}% "
          f"samples={len(samples)} last_samples={samples[-3:]}")


if __name__ == "__main__":
    main()
