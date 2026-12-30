// Offline policy test for M4-2: model availability, 48 kHz gating, toggle
// status text, and DenoiseStage underrun/overflow/reset guards.
// Compiled by build.ps1 -IncludeTests with ApogeeMicBridge.cs + Rnnoise sources.
using System;
using System.Reflection;
using Rnnoise;

namespace BridgePolicyTest
{
    static class Program
    {
        private static int _failed;

        private static void Check(string name, bool ok, string detail)
        {
            Console.WriteLine((ok ? "PASS" : "FAIL") + " | " + name + " | " + detail);
            if (!ok) _failed++;
        }

        private static void SetField(object obj, string name, object value)
        {
            FieldInfo f = typeof(ApogeeMicBridge.AudioBridgeEngine).GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (f == null) throw new Exception("missing field " + name);
            f.SetValue(obj, value);
        }

        static int Main()
        {
            Console.WriteLine("== M4-2 bridge policy tests ==");
            var eng = new ApogeeMicBridge.AudioBridgeEngine(null);
            Check("embedded model loaded", eng.DenoiseAvailable, "DenoiseAvailable=" + eng.DenoiseAvailable);
            Check("denoise enabled by default", eng.DenoiseEnabled, "DenoiseEnabled=" + eng.DenoiseEnabled);

            SetField(eng, "_targetSampleRate", 48000);
            Check("48 kHz active ON", eng.DenoiseActive && eng.DenoiseStatusText == "Denoise ON",
                eng.DenoiseStatusText + " active=" + eng.DenoiseActive);
            eng.DenoiseEnabled = false;
            Check("48 kHz toggle OFF", !eng.DenoiseActive && eng.DenoiseStatusText == "Denoise OFF",
                eng.DenoiseStatusText + " active=" + eng.DenoiseActive);
            eng.DenoiseEnabled = true;
            Check("48 kHz toggle back ON", eng.DenoiseActive && eng.DenoiseStatusText == "Denoise ON",
                eng.DenoiseStatusText);

            SetField(eng, "_targetSampleRate", 44100);
            Check("44.1 kHz bypass gating", !eng.DenoiseActive && eng.DenoiseStatusText == "Denoise N/A (48 kHz only)",
                eng.DenoiseStatusText + " active=" + eng.DenoiseActive);
            SetField(eng, "_targetSampleRate", 96000);
            Check("96 kHz bypass gating", !eng.DenoiseActive && eng.DenoiseStatusText == "Denoise N/A (48 kHz only)",
                eng.DenoiseStatusText + " active=" + eng.DenoiseActive);
            SetField(eng, "_targetSampleRate", 48000);

            SetField(eng, "_denoiseModel", null);
            Check("missing model → bypass", !eng.DenoiseAvailable && !eng.DenoiseActive &&
                eng.DenoiseStatusText == "Denoise N/A (model unavailable)", eng.DenoiseStatusText);

            // DenoiseStage guards
            var model = RnnoiseModel.LoadFromResource("rnnoise_standard.bin");
            var stage = new DenoiseStage(model, 960);
            bool threwShortRead = false;
            try { stage.Read(new float[10], 0, 10); } catch (ArgumentOutOfRangeException) { threwShortRead = true; }
            Check("FIFO underrun read rejected", threwShortRead, "Read(10) on empty FIFO throws");
            stage.ProcessFrame();
            stage.ProcessFrame();
            stage.Read(new float[960], 0, 960);
            Check("FIFO exact drain", stage.Available == 0, "Available=" + stage.Available);
            bool threwOverflow = false;
            stage.ProcessFrame();
            stage.ProcessFrame();
            try { stage.ProcessFrame(); } catch (InvalidOperationException) { threwOverflow = true; }
            Check("FIFO overflow guarded", threwOverflow, "3rd frame without Read throws");
            stage.Reset();
            Check("FIFO reset clears state", stage.Available == 0 && stage.LastVad == 0f,
                "Available=" + stage.Available + " LastVad=" + stage.LastVad);

            Console.WriteLine("== summary: " + (_failed == 0 ? "ALL PASS" : _failed + " FAILED") + " ==");
            return _failed == 0 ? 0 : 1;
        }
    }
}
