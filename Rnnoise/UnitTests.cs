using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace Rnnoise
{
    /// <summary>
    /// Offline unit/integration tests for the RNNoise port (M2-3 / M3).
    /// Run: Rnnoise\TestLoader.exe unit Rnnoise\rnnoise_standard.bin ..\rnnoise-research\reference\testdata
    /// </summary>
    public static class UnitTests
    {
        private static int _fail;
        private static int _pass;

        private static void Check(string name, bool ok, string detail)
        {
            if (ok) _pass++; else _fail++;
            Console.WriteLine((ok ? "PASS" : "FAIL") + " | " + name + " | " + detail);
        }

        private static short[] ReadPcm(string path)
        {
            byte[] b = File.ReadAllBytes(path);
            short[] s = new short[b.Length / 2];
            for (int i = 0; i < s.Length; i++) s[i] = BitConverter.ToInt16(b, i * 2);
            return s;
        }

        public static int Run(string modelPath, string dataDir)
        {
            _fail = 0; _pass = 0;
            RnnoiseModel model = RnnoiseModel.LoadFromFile(modelPath);
            Console.WriteLine("== RNNoise unit tests ==");
            Console.WriteLine("model: " + Path.GetFileName(modelPath) + " arrays=" + model.ArrayCount);

            TestFft();
            TestSilenceShortcut(model);
            TestFirstFrameLatency(model, dataDir);
            TestResetDeterminism(model, dataDir);
            TestStage(model, dataDir);
            TestGolden(model, dataDir);
            TestVad(model, dataDir);
            TestModelIntegrity(modelPath);
            TestPerformance(model, dataDir);

            Console.WriteLine(string.Format("== summary: {0} passed, {1} failed ==", _pass, _fail));
            return _fail == 0 ? 0 : 1;
        }

        // 1. FFT vs naive DFT (normalised by 1/N) and inverse round-trip.
        private static void TestFft()
        {
            const int N = 960;
            Random r = new Random(1234);
            float[] sig = new float[N];
            for (int i = 0; i < N; i++) sig[i] = (float)(r.NextDouble() * 2.0 - 1.0);
            Cpx[] x = new Cpx[N], y = new Cpx[N], z = new Cpx[N];
            for (int i = 0; i < N; i++) x[i] = new Cpx(sig[i], 0f);
            RnnFft.Forward(x, y);
            double maxErr = 0.0;
            for (int k = 0; k < 480; k++)
            {
                double re = 0, im = 0;
                for (int n = 0; n < N; n++)
                {
                    double ang = -2.0 * Math.PI * k * n / N;
                    re += sig[n] * Math.Cos(ang);
                    im += sig[n] * Math.Sin(ang);
                }
                re /= N; im /= N;
                double er = Math.Abs(y[k].r - re), ei = Math.Abs(y[k].i - im);
                if (er > maxErr) maxErr = er;
                if (ei > maxErr) maxErr = ei;
            }
            Check("FFT vs naive DFT", maxErr < 1e-5, string.Format("max normalized error = {0:E3} (threshold 1e-5)", maxErr));

            RnnFft.Inverse(y, z);
            double rt = 0.0;
            for (int i = 0; i < N; i++)
            {
                double e = Math.Max(Math.Abs(z[i].r - sig[i]), Math.Abs(z[i].i));
                if (e > rt) rt = e;
            }
            Check("FFT round-trip", rt < 1e-4, string.Format("max abs error = {0:E3} (threshold 1e-4)", rt));
        }

        // 2. Digital silence hits the E < 0.04 shortcut: zero output, zero VAD.
        private static void TestSilenceShortcut(RnnoiseModel model)
        {
            RnnoiseDenoiser d = new RnnoiseDenoiser(model);
            float[] fin = new float[480], fout = new float[480];
            bool zero = true;
            float maxVad = 0f;
            for (int f = 0; f < 10; f++)
            {
                float v = d.ProcessFrame(fin, fout);
                if (v > maxVad) maxVad = v;
                for (int i = 0; i < 480; i++) if (fout[i] != 0f) zero = false;
            }
            Check("silence shortcut", zero && maxVad == 0f, "10 zero frames -> output all zero=" + zero + ", max VAD=" + maxVad);
        }

        // 3. One-frame algorithmic latency: frame 0 is synthesised from an all-zero delayed spectrum.
        private static void TestFirstFrameLatency(RnnoiseModel model, string dataDir)
        {
            string dir = dataDir;
            short[] pcm = ReadPcm(Path.Combine(dir, "noise.pcm"));
            RnnoiseDenoiser d = new RnnoiseDenoiser(model);
            float[] fin = new float[480], fout = new float[480];
            for (int i = 0; i < 480; i++) fin[i] = pcm[i];
            float vad0 = d.ProcessFrame(fin, fout);
            bool zero = true;
            for (int i = 0; i < 480; i++) if (fout[i] != 0f) zero = false;
            Check("first-frame latency", zero, "frame 0 output all zero=" + zero + " (VAD=" + vad0.ToString("F3") + ")");
            // frame 1 must already carry audio (delayed frame 0, denoised)
            for (int i = 0; i < 480; i++) fin[i] = pcm[480 + i];
            d.ProcessFrame(fin, fout);
            double e = 0;
            for (int i = 0; i < 480; i++) e += fout[i] * fout[i];
            Check("second frame carries audio", e > 0, "frame 1 energy = " + e.ToString("F1"));
        }

        // 4. Reset() restores a clean state bit-for-bit (same as a fresh instance).
        private static void TestResetDeterminism(RnnoiseModel model, string dataDir)
        {
            short[] pcm = ReadPcm(Path.Combine(dataDir, "noise.pcm"));
            RnnoiseDenoiser d = new RnnoiseDenoiser(model);
            float[] fin = new float[480], fout = new float[480];
            float[] first = new float[20 * 480];
            float[] v1 = new float[20];
            for (int f = 0; f < 20; f++)
            {
                for (int i = 0; i < 480; i++) fin[i] = pcm[f * 480 + i];
                v1[f] = d.ProcessFrame(fin, fout);
                Array.Copy(fout, 0, first, f * 480, 480);
            }
            d.Reset();
            bool same = true;
            for (int f = 0; f < 20 && same; f++)
            {
                for (int i = 0; i < 480; i++) fin[i] = pcm[f * 480 + i];
                float v = d.ProcessFrame(fin, fout);
                if (v != v1[f]) same = false;
                for (int i = 0; i < 480; i++) if (fout[i] != first[f * 480 + i]) same = false;
            }
            Check("reset determinism", same, "20 frames identical after Reset() = " + same);
        }

        // 5. DenoiseStage: arbitrary framesToWrite sequences produce exactly the same samples as a direct frame loop.
        private static void TestStage(RnnoiseModel model, string dataDir)
        {
            string dir = dataDir;
            short[] pcm = ReadPcm(Path.Combine(dir, "noise.pcm"));
            int total = 6000;
            float[] input = new float[total];
            for (int i = 0; i < total; i++) input[i] = pcm[i];
            RnnoiseDenoiser direct = new RnnoiseDenoiser(model);
            float[] dfin = new float[480], dfout = new float[480];
            List<float> expect = new List<float>(total);
            for (int f = 0; f < total / 480; f++)
            {
                Array.Copy(input, f * 480, dfin, 0, 480);
                direct.ProcessFrame(dfin, dfout);
                expect.AddRange(dfout);
            }
            DenoiseStage stage = new DenoiseStage(model);
            int[] pattern = new int[] { 480, 960, 333, 511, 1000, 480, 731, 37, 1440, 18, 480, 960 };
            int pos = 0, pat = 0, inPos = 0;
            float[] mono = new float[1500];
            List<float> got = new List<float>(total);
            bool overflow = false;
                while (pos < total && inPos + 480 <= total)
                {
                int fw = Math.Min(pattern[pat % pattern.Length], total - pos);
                pat++;
                int toGenerate = fw - stage.Available;
                int chunks = toGenerate > 0 ? (toGenerate + 479) / 480 : 0;
                if (inPos + chunks * 480 > total) break;
                try
                {
                    for (int c = 0; c < chunks; c++)
                    {
                        // input is consumed by generated frames, not by framesToWrite
                        Array.Copy(input, inPos, stage.InputFrame, 0, 480);
                        inPos += 480;
                        stage.ProcessFrame();
                    }
                }
                catch (InvalidOperationException) { overflow = true; break; }
                stage.Read(mono, 0, fw);
                for (int i = 0; i < fw; i++) got.Add(mono[i]);
                pos += fw;
                if (stage.Available >= 480) { overflow = true; break; }
            }
            int cmp = Math.Min(got.Count, expect.Count);
            bool same = !overflow && cmp > 0;
            if (same)
                for (int i = 0; i < cmp; i++) if (got[i] != expect[i]) { same = false; break; }
            Check("DenoiseStage FIFO/chunking", same, "framesToWrite pattern {480,960,333,511,1000,480,731,37,1440,18,...} -> identical to direct loop = " + same + ", compared=" + cmp + ", leftover=" + stage.Available);

            // Toggle: Reset() clears FIFO and state; next output equals a fresh stage.
            stage.Reset();
            DenoiseStage fresh = new DenoiseStage(model);
            bool eq = stage.Available == 0;
            float[] a = new float[480], b = new float[480];
            for (int f = 0; f < 5; f++)
            {
                Array.Copy(input, f * 480, stage.InputFrame, 0, 480);
                stage.ProcessFrame();
                stage.Read(a, 0, 480);
                Array.Copy(input, f * 480, fresh.InputFrame, 0, 480);
                fresh.ProcessFrame();
                fresh.Read(b, 0, 480);
                for (int i = 0; i < 480; i++) if (a[i] != b[i]) eq = false;
            }
            Check("DenoiseStage reset", eq, "after Reset() identical to fresh stage = " + eq);
        }

        // 6. End-to-end against the C golden vectors (int16 domain).
        private static void TestGolden(RnnoiseModel model, string dataDir)
        {
            string dir = dataDir;
            foreach (string name in new string[] { "noise", "sweep", "silence" })
            {
                string inp = Path.Combine(dir, name + ".pcm");
                string refp = Path.Combine(dir, name + "_out.pcm");
                if (!File.Exists(inp) || !File.Exists(refp)) { Check("golden " + name, false, "missing files in " + dir); continue; }
                short[] input = ReadPcm(inp), refOut = ReadPcm(refp);
                RnnoiseDenoiser d = new RnnoiseDenoiser(model);
                float[] fin = new float[480], fout = new float[480];
                int frames = input.Length / 480;
                int mismatch = 0, maxDiff = 0, nan = 0;
                double refE = 0, errE = 0;
                int n = 0;
                for (int f = 0; f < frames; f++)
                {
                    for (int i = 0; i < 480; i++) fin[i] = input[f * 480 + i];
                    d.ProcessFrame(fin, fout);
                    if (f == 0) continue;
                    for (int i = 0; i < 480; i++)
                    {
                        if (float.IsNaN(fout[i]) || float.IsInfinity(fout[i])) nan++;
                        short got = (short)fout[i];
                        int r = refOut[(f - 1) * 480 + i];
                        int diff = got - r;
                        if (diff != 0) mismatch++;
                        if (Math.Abs(diff) > maxDiff) maxDiff = Math.Abs(diff);
                        refE += (double)r * r;
                        errE += (double)diff * diff;
                        n++;
                    }
                }
                double snr = errE == 0 ? 999.0 : 10 * Math.Log10(refE / errE);
                bool ok;
                if (name == "silence") ok = (mismatch == 0 && nan == 0);
                else if (name == "sweep") ok = (maxDiff <= 2 && snr >= 60.0 && nan == 0);
                else ok = (maxDiff <= 2 && snr >= 30.0 && nan == 0);
                Check("golden " + name, ok, string.Format("frames={0} mismatch={1}/{2} ({3:P2}) maxAbsDiff={4} LSB SNR={5:F2} dB nonFinite={6}", frames, mismatch, n, (double)mismatch / n, maxDiff, snr, nan));
            }
        }

        // 6b. VAD probability vs C reference (float32 dumps, calibrated in DECISIONS.md ADR-001).
        private static void TestVad(RnnoiseModel model, string dataDir)
        {
            foreach (string name in new string[] { "noise", "sweep", "silence" })
            {
                string inp = Path.Combine(dataDir, name + ".pcm");
                string vadp = Path.Combine(dataDir, name + "_vad.f32");
                if (!File.Exists(inp) || !File.Exists(vadp))
                {
                    Check("VAD " + name, false, "missing " + vadp);
                    continue;
                }
                byte[] vb = File.ReadAllBytes(vadp);
                float[] refVad = new float[vb.Length / 4];
                for (int i = 0; i < refVad.Length; i++) refVad[i] = BitConverter.ToSingle(vb, i * 4);
                short[] input = ReadPcm(inp);
                RnnoiseDenoiser d = new RnnoiseDenoiser(model);
                float[] fin = new float[480], fout = new float[480];
                int frames = Math.Min(input.Length / 480, refVad.Length);
                float maxDiff = 0f;
                int nonFinite = 0;
                for (int f = 0; f < frames; f++)
                {
                    for (int i = 0; i < 480; i++) fin[i] = input[f * 480 + i];
                    float vad = d.ProcessFrame(fin, fout);
                    if (float.IsNaN(vad) || float.IsInfinity(vad)) { nonFinite++; continue; }
                    float diff = Math.Abs(vad - refVad[f]);
                    if (diff > maxDiff) maxDiff = diff;
                }
                Check("VAD " + name, maxDiff <= 2e-3f && nonFinite == 0,
                    string.Format("frames={0} maxAbsDiff={1:E3} (calibrated threshold 2e-3) nonFinite={2}",
                        frames, maxDiff, nonFinite));
            }
        }

        // 7. Loader must reject corrupt blobs instead of producing garbage.
        private static void TestModelIntegrity(string modelPath)
        {
            byte[] good = File.ReadAllBytes(modelPath);
            string tmp1 = Path.Combine(Path.GetTempPath(), "rnnoise_trunc_" + Guid.NewGuid().ToString("N") + ".bin");
            string tmp2 = Path.Combine(Path.GetTempPath(), "rnnoise_badmagic_" + Guid.NewGuid().ToString("N") + ".bin");
            try
            {
                using (FileStream fs = File.Create(tmp1)) fs.Write(good, 0, 100);
                bool threw1 = false;
                try { RnnoiseModel.LoadFromFile(tmp1); } catch (Exception) { threw1 = true; }
                Check("reject truncated blob", threw1, "100-byte truncation throws=" + threw1);

                byte[] bad = (byte[])good.Clone();
                bad[0] = (byte)'X';
                File.WriteAllBytes(tmp2, bad);
                bool threw2 = false;
                try { RnnoiseModel.LoadFromFile(tmp2); } catch (Exception) { threw2 = true; }
                Check("reject bad magic", threw2, "corrupted magic throws=" + threw2);
            }
            finally
            {
                try { File.Delete(tmp1); } catch { }
                try { File.Delete(tmp2); } catch { }
            }
        }

        // 8. Offline speed: average ms per 480-sample frame (< 3 ms budget).
        private static void TestPerformance(RnnoiseModel model, string dataDir)
        {
            string dir = dataDir;
            short[] pcm = ReadPcm(Path.Combine(dir, "sweep.pcm"));
            int frames = pcm.Length / 480;
            float[] fin = new float[480], fout = new float[480];
            // warm-up
            RnnoiseDenoiser w = new RnnoiseDenoiser(model);
            for (int f = 0; f < frames; f++)
            {
                for (int i = 0; i < 480; i++) fin[i] = pcm[f * 480 + i];
                w.ProcessFrame(fin, fout);
            }
            int reps = 5;
            double best = double.MaxValue;
            for (int r = 0; r < reps; r++)
            {
                RnnoiseDenoiser d = new RnnoiseDenoiser(model);
                Stopwatch sw = Stopwatch.StartNew();
                for (int f = 0; f < frames; f++)
                {
                    for (int i = 0; i < 480; i++) fin[i] = pcm[f * 480 + i];
                    d.ProcessFrame(fin, fout);
                }
                sw.Stop();
                double per = sw.Elapsed.TotalMilliseconds / frames;
                if (per < best) best = per;
            }
            Check("performance", best < 3.0, string.Format("avg {0:F3} ms/frame over {1} frames (budget 3.0 ms, realtime factor {2:F1}x)", best, frames, 10.0 / best));
        }
    }
}
