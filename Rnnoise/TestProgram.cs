using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Rnnoise
{
    /// <summary>
    /// Offline harness: runs the C# denoiser on the golden PCM vectors generated
    /// by the C reference (reference/testdata/*.pcm, *_out.pcm) and reports the
    /// difference against the reference output. Also measures throughput.
    ///
    /// Usage:
    ///   TestLoader.exe golden  &lt;model.bin&gt; &lt;testdataDir&gt;
    ///   TestLoader.exe bench   &lt;model.bin&gt; &lt;input.pcm&gt;
    ///   TestLoader.exe stream  &lt;model.bin&gt; &lt;input.pcm&gt;   (writes input_out.pcm next to it)
    /// </summary>
    internal static class TestProgram
    {
        private static int Main(string[] args)
        {
            try
            {
                Console.OutputEncoding = Encoding.UTF8;
            }
            catch { }
            if (args.Length < 3)
            {
                Console.WriteLine("usage: TestLoader.exe golden|bench|stream <model.bin> <path>");
                return 2;
            }
            string mode = args[0];
            string modelPath = args[1];
            string path = args[2];
            if (mode == "golden") return Golden(modelPath, path);
            if (mode == "bench") return Bench(modelPath, path);
            if (mode == "stream") return StreamMode(modelPath, path);
            if (mode == "floats") return Floats(modelPath, path, args.Length > 3 ? args[3] : null);
            if (mode == "unit") return UnitTests.Run(modelPath, path);
            Console.WriteLine("unknown mode " + mode);
            return 2;
        }

        // Dumps every frame's float output and VAD probability for direct
        // float-domain comparison with the C reference (ref_float.c).
        private static int Floats(string modelPath, string inputPath, string vadPath)
        {
            RnnoiseModel model = RnnoiseModel.LoadFromFile(modelPath);
            short[] input = ReadPcm(inputPath);
            RnnoiseDenoiser den = new RnnoiseDenoiser(model);
            int n = input.Length / RnnoiseDenoiser.FrameSize;
            float[] fin = new float[RnnoiseDenoiser.FrameSize];
            float[] fout = new float[RnnoiseDenoiser.FrameSize];
            List<byte> ob = new List<byte>(n * RnnoiseDenoiser.FrameSize * 4);
            List<byte> vb = new List<byte>(n * 4);
            for (int f = 0; f < n; f++)
            {
                int off = f * RnnoiseDenoiser.FrameSize;
                for (int i = 0; i < RnnoiseDenoiser.FrameSize; i++) fin[i] = input[off + i];
                float vad = den.ProcessFrame(fin, fout);
                for (int i = 0; i < RnnoiseDenoiser.FrameSize; i++) ob.AddRange(BitConverter.GetBytes(fout[i]));
                vb.AddRange(BitConverter.GetBytes(vad));
            }
            File.WriteAllBytes(inputPath + ".cs_out.f32", ob.ToArray());
            if (vadPath != null) File.WriteAllBytes(vadPath, vb.ToArray());
            Console.WriteLine("frames=" + n);
            return 0;
        }

        private static short[] ReadPcm(string path)
        {
            byte[] b = File.ReadAllBytes(path);
            short[] s = new short[b.Length / 2];
            for (int i = 0; i < s.Length; i++) s[i] = BitConverter.ToInt16(b, i * 2);
            return s;
        }

        private static short[] Denoise(RnnoiseModel model, short[] input, out int frames, out float[] vads)
        {
            RnnoiseDenoiser den = new RnnoiseDenoiser(model);
            int n = input.Length / RnnoiseDenoiser.FrameSize;
            frames = n;
            List<short> o = new List<short>(Math.Max(0, (n - 1) * RnnoiseDenoiser.FrameSize));
            List<float> v = new List<float>(n);
            float[] fin = new float[RnnoiseDenoiser.FrameSize];
            float[] fout = new float[RnnoiseDenoiser.FrameSize];
            for (int f = 0; f < n; f++)
            {
                int off = f * RnnoiseDenoiser.FrameSize;
                for (int i = 0; i < RnnoiseDenoiser.FrameSize; i++) fin[i] = input[off + i];
                float vad = den.ProcessFrame(fin, fout);
                v.Add(vad);
                if (f == 0) continue; // C reference drops the first output frame (latency 1)
                for (int i = 0; i < RnnoiseDenoiser.FrameSize; i++) o.Add((short)fout[i]);
            }
            vads = v.ToArray();
            return o.ToArray();
        }

        private static int Golden(string modelPath, string dir)
        {
            RnnoiseModel model = RnnoiseModel.LoadFromFile(modelPath);
            Console.WriteLine("model: " + modelPath);
            int files = 0;
            string[] inputs = Directory.GetFiles(dir, "*.pcm");
            Array.Sort(inputs, StringComparer.OrdinalIgnoreCase);
            foreach (string inp in inputs)
            {
                string name = Path.GetFileNameWithoutExtension(inp);
                if (name.EndsWith("_out")) continue;
                string refPath = Path.Combine(dir, name + "_out.pcm");
                if (!File.Exists(refPath)) continue;
                files++;
                short[] input = ReadPcm(inp);
                short[] refOut = ReadPcm(refPath);
                int frames;
                float[] vads;
                Stopwatch sw = Stopwatch.StartNew();
                short[] got = Denoise(model, input, out frames, out vads);
                sw.Stop();
                int n = Math.Min(got.Length, refOut.Length);
                int exact = 0, mismatch = 0, maxDiff = 0, firstBad = -1;
                double refE = 0, errE = 0;
                for (int i = 0; i < n; i++)
                {
                    int d = got[i] - refOut[i];
                    if (d == 0) { exact++; }
                    else { mismatch++; if (firstBad < 0) firstBad = i; }
                    int ad = Math.Abs(d);
                    if (ad > maxDiff) maxDiff = ad;
                    refE += (double)refOut[i] * refOut[i];
                    errE += (double)d * d;
                }
                double snr = errE == 0 ? double.PositiveInfinity : 10 * Math.Log10((refE + 1e-12) / errE);
                Console.WriteLine(string.Format(
                    "{0,-8} frames={1} samples={2}/{3} exact={4} mismatch={5} ({6:P3}) maxAbsDiff={7} SNR={8:F2}dB firstBad={9} time={10:F1}ms vad[min,mean,max]=[{11:F3},{12:F3},{13:F3}]",
                    name, frames, got.Length, refOut.Length, exact, mismatch, (double)mismatch / Math.Max(1, n), maxDiff,
                    double.IsInfinity(snr) ? 999.0 : snr, firstBad, sw.Elapsed.TotalMilliseconds,
                    Min(vads), Mean(vads), Max(vads)));
            }
            if (files == 0) { Console.WriteLine("no golden pairs found in " + dir); return 1; }
            return 0;
        }

        private static int Bench(string modelPath, string inputPath)
        {
            RnnoiseModel model = RnnoiseModel.LoadFromFile(modelPath);
            short[] input = ReadPcm(inputPath);
            int frames = input.Length / RnnoiseDenoiser.FrameSize;
            // warm-up
            int f2; float[] v;
            Denoise(model, input, out f2, out v);
            int reps = 5;
            Stopwatch sw = Stopwatch.StartNew();
            for (int r = 0; r < reps; r++) Denoise(model, input, out f2, out v);
            sw.Stop();
            double ms = sw.Elapsed.TotalMilliseconds / reps;
            double audioMs = frames * 10.0;
            Console.WriteLine(string.Format(
                "model={0} frames={1} avg={2:F2}ms per {1} frames ({3:F3}ms/frame) realtime factor={4:F1}x (audio {5}ms)",
                Path.GetFileName(modelPath), frames, ms, ms / frames, audioMs / ms, audioMs));
            return 0;
        }

        private static int StreamMode(string modelPath, string inputPath)
        {
            RnnoiseModel model = RnnoiseModel.LoadFromFile(modelPath);
            short[] input = ReadPcm(inputPath);
            int frames; float[] vads;
            short[] got = Denoise(model, input, out frames, out vads);
            string outPath = Path.ChangeExtension(inputPath, ".cs_out.pcm");
            byte[] b = new byte[got.Length * 2];
            Buffer.BlockCopy(got, 0, b, 0, b.Length);
            File.WriteAllBytes(outPath, b);
            Console.WriteLine("wrote " + outPath + " frames=" + frames);
            return 0;
        }

        private static float Min(float[] a) { float m = float.MaxValue; foreach (float x in a) if (x < m) m = x; return m; }
        private static float Max(float[] a) { float m = float.MinValue; foreach (float x in a) if (x > m) m = x; return m; }
        private static float Mean(float[] a) { double s = 0; foreach (float x in a) s += x; return (float)(s / Math.Max(1, a.Length)); }
    }
}

