using System;
using System.IO;
using System.Text;

namespace Rnnoise
{
    /// <summary>
    /// Trace harness: mirrors rnnoise-research/debug/dump.c line for line so the
    /// C# intermediate values can be diffed against the C reference.
    /// Usage: Debug.exe &lt;model.bin&gt; &lt;input.pcm&gt; &lt;out.txt&gt;
    /// </summary>
    internal static class DebugProgram
    {
        private static int Main(string[] args)
        {
            if (args.Length < 3) { Console.WriteLine("usage: Debug.exe <model.bin> <input.pcm> <out.txt>"); return 2; }
            RnnoiseModel model = RnnoiseModel.LoadFromFile(args[0]);
            RnnoiseDenoiser st = new RnnoiseDenoiser(model);
            byte[] b = File.ReadAllBytes(args[1]);
            int n = b.Length / 2;
            short[] input = new short[n];
            for (int i = 0; i < n; i++) input[i] = BitConverter.ToInt16(b, i * 2);
            int frames = n / 480;
            float[] fin = new float[480];
            float[] fout = new float[480];
            StringBuilder sb = new StringBuilder();
            for (int f = 0; f < frames; f++)
            {
                for (int i = 0; i < 480; i++) fin[i] = input[f * 480 + i];
                float vad = st.ProcessFrame(fin, fout);
                float[] Ex = st.TraceEx, Ep = st.TraceEp, Exp = st.TraceExp, feat = st.TraceFeatures, g = st.TraceG, gf = st.TraceGf;
                sb.AppendFormat("f{0} Ex[0..2]={1:R},{2:R},{3:R} Ep0={4:R} Exp0={5:R} Exp3={6:R}\n", f, Ex[0], Ex[1], Ex[2], Ep[0], Exp[0], Exp[3]);
                sb.AppendFormat("f{0} feat={1:R},{2:R},{3:R},{4:R},{5:R},{6:R} pitch={7:R}\n", f, feat[0], feat[1], feat[2], feat[3], feat[4], feat[63], feat[64]);
                sb.AppendFormat("f{0} g={1:R},{2:R},{3:R},{4:R},{5:R},{6:R},{7:R},{8:R}\n", f, g[0], g[1], g[2], g[3], g[4], g[5], g[6], g[7]);
                sb.AppendFormat("f{0} vad={1:R}\n", f, vad);
                sb.AppendFormat("f{0} gf={1:R},{2:R},{3:R},{4:R}\n", f, gf[0], gf[1], gf[2], gf[100]);
                sb.AppendFormat("f{0} out={1:R},{2:R},{3:R},{4:R}\n", f, fout[0], fout[1], fout[2], fout[3]);
                Cpx[] dx = st.TraceDelayedX;
                sb.AppendFormat("f{0} delayedX={1:R},{2:R},{3:R},{4:R}\n", f, dx[0].r, dx[0].i, dx[1].r, dx[1].i);
            }
            File.WriteAllText(args[2], sb.ToString(), new UTF8Encoding(false));
            return 0;
        }
    }
}
