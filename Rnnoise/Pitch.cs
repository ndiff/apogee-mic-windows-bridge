using System;

namespace Rnnoise
{
    /// <summary>
    /// Faithful float port of RNNoise's pitch analysis:
    /// pitch.c (rnn_pitch_downsample, rnn_pitch_xcorr, rnn_pitch_search,
    /// rnn_remove_doubling, find_best_pitch, celt_fir5) and
    /// celt_lpc.c (rnn_autocorr, rnn_lpc). All arithmetic is single
    /// precision in the same order as the C code.
    /// </summary>
    public static class PitchDsp
    {
        // -------- celt_lpc.c --------

        /// <summary>rnn_lpc (float build).</summary>
        public static void Lpc(float[] lpc, float[] ac, int p)
        {
            for (int i = 0; i < p; i++) lpc[i] = 0;
            float error = ac[0];
            if (ac[0] != 0)
            {
                for (int i = 0; i < p; i++)
                {
                    float rr = 0;
                    for (int j = 0; j < i; j++)
                        rr += lpc[j] * ac[i - j];
                    rr += ac[i + 1];
                    float r = -rr / error;
                    lpc[i] = r;
                    for (int j = 0; j < (i + 1) >> 1; j++)
                    {
                        float tmp1 = lpc[j];
                        float tmp2 = lpc[i - 1 - j];
                        lpc[j] = tmp1 + r * tmp2;
                        lpc[i - 1 - j] = tmp2 + r * tmp1;
                    }
                    error = error - (r * r) * error;
                    if (error < .001f * ac[0])
                        break;
                }
            }
        }

        /// <summary>rnn_autocorr with overlap = 0 (float build).</summary>
        public static void Autocorr(float[] x, float[] ac, int lag, int n)
        {
            int fastN = n - lag;
            PitchXcorr(x, 0, x, 0, ac, fastN, lag + 1);
            for (int k = 0; k <= lag; k++)
            {
                float d = 0;
                for (int i = k + fastN; i < n; i++)
                    d += x[i] * x[i - k];
                ac[k] += d;
            }
        }

        // -------- pitch.c --------

        /// <summary>rnn_pitch_xcorr: xcorr[i] = sum_j x[j]*y[i+j], sequential accumulation.</summary>
        public static void PitchXcorr(float[] x, int xo, float[] y, int yo, float[] xcorr, int len, int maxPitch)
        {
            for (int i = 0; i < maxPitch; i++)
            {
                float sum = 0;
                for (int j = 0; j < len; j++)
                    sum += x[xo + j] * y[yo + i + j];
                xcorr[i] = sum;
            }
        }

        public static float InnerProd(float[] x, int xo, float[] y, int yo, int n)
        {
            float xy = 0;
            for (int i = 0; i < n; i++)
                xy += x[xo + i] * y[yo + i];
            return xy;
        }

        private static void DualInnerProd(float[] x, int xo, float[] y1, int y1o, float[] y2, int y2o, int n,
                                          out float xy1, out float xy2)
        {
            float a = 0, b = 0;
            for (int i = 0; i < n; i++)
            {
                a += x[xo + i] * y1[y1o + i];
                b += x[xo + i] * y2[y2o + i];
            }
            xy1 = a;
            xy2 = b;
        }

        private static void Fir5(float[] x, float[] num, float[] y, int N, float[] mem)
        {
            float num0 = num[0], num1 = num[1], num2 = num[2], num3 = num[3], num4 = num[4];
            float mem0 = mem[0], mem1 = mem[1], mem2 = mem[2], mem3 = mem[3], mem4 = mem[4];
            for (int i = 0; i < N; i++)
            {
                float sum = x[i];
                sum += num0 * mem0;
                sum += num1 * mem1;
                sum += num2 * mem2;
                sum += num3 * mem3;
                sum += num4 * mem4;
                mem4 = mem3;
                mem3 = mem2;
                mem2 = mem1;
                mem1 = mem0;
                mem0 = x[i];
                y[i] = sum;
            }
            mem[0] = mem0; mem[1] = mem1; mem[2] = mem2; mem[3] = mem3; mem[4] = mem4;
        }

        /// <summary>rnn_pitch_downsample, C = 1. x_lp receives len/2 samples.</summary>
        public static void PitchDownsample(float[] x, float[] x_lp, int len)
        {
            float[] ac = new float[5];
            float tmp = 1.0f;
            float[] lpc = new float[4];
            float[] mem = new float[5];
            float[] lpc2 = new float[5];
            float c1 = 0.8f;
            int half = len >> 1;
            for (int i = 1; i < half; i++)
                x_lp[i] = 0.5f * (0.5f * (x[2 * i - 1] + x[2 * i + 1]) + x[2 * i]);
            x_lp[0] = 0.5f * (0.5f * x[1] + x[0]);
            Autocorr(x_lp, ac, 4, half);
            ac[0] *= 1.0001f;
            for (int i = 1; i <= 4; i++)
                ac[i] -= ac[i] * (.008f * i) * (.008f * i);
            Lpc(lpc, ac, 4);
            for (int i = 0; i < 4; i++)
            {
                tmp = 0.9f * tmp;
                lpc[i] = lpc[i] * tmp;
            }
            lpc2[0] = lpc[0] + 0.8f;
            lpc2[1] = lpc[1] + c1 * lpc[0];
            lpc2[2] = lpc[2] + c1 * lpc[1];
            lpc2[3] = lpc[3] + c1 * lpc[2];
            lpc2[4] = c1 * lpc[3];
            Fir5(x_lp, lpc2, x_lp, half, mem);
        }

        private static void FindBestPitch(float[] xcorr, int xo, float[] y, int yo, int len, int maxPitch, int[] bestPitch)
        {
            float Syy = 1;
            float[] bestNum = new float[2] { -1, -1 };
            float[] bestDen = new float[2] { 0, 0 };
            bestPitch[0] = 0;
            bestPitch[1] = 1;
            for (int j = 0; j < len; j++)
                Syy += y[yo + j] * y[yo + j];
            for (int i = 0; i < maxPitch; i++)
            {
                if (xcorr[xo + i] > 0)
                {
                    float xcorr16 = xcorr[xo + i] * 1e-12f;
                    float num = xcorr16 * xcorr16;
                    if (num * bestDen[1] > bestNum[1] * Syy)
                    {
                        if (num * bestDen[0] > bestNum[0] * Syy)
                        {
                            bestNum[1] = bestNum[0];
                            bestDen[1] = bestDen[0];
                            bestPitch[1] = bestPitch[0];
                            bestNum[0] = num;
                            bestDen[0] = Syy;
                            bestPitch[0] = i;
                        }
                        else
                        {
                            bestNum[1] = num;
                            bestDen[1] = Syy;
                            bestPitch[1] = i;
                        }
                    }
                }
                Syy += y[yo + i + len] * y[yo + i + len] - y[yo + i] * y[yo + i];
                if (Syy < 1) Syy = 1;
            }
        }

        /// <summary>rnn_pitch_search: x_lp is the downsampled signal, y the 2x downsampled buffer.</summary>
        public static void PitchSearch(float[] x_lp, int xo, float[] y, int len, int maxPitch, out int pitch)
        {
            int lag = len + maxPitch;
            float[] x_lp4 = new float[len >> 2];
            float[] y_lp4 = new float[lag >> 2];
            float[] xcorr = new float[maxPitch >> 1];
            int[] bestPitch = new int[2];
            for (int j = 0; j < (len >> 2); j++)
                x_lp4[j] = x_lp[xo + 2 * j];
            for (int j = 0; j < (lag >> 2); j++)
                y_lp4[j] = y[2 * j];
            PitchXcorr(x_lp4, 0, y_lp4, 0, xcorr, len >> 2, maxPitch >> 2);
            FindBestPitch(xcorr, 0, y_lp4, 0, len >> 2, maxPitch >> 2, bestPitch);
            for (int i = 0; i < (maxPitch >> 1); i++)
            {
                xcorr[i] = 0;
                if (Math.Abs(i - 2 * bestPitch[0]) > 2 && Math.Abs(i - 2 * bestPitch[1]) > 2)
                    continue;
                float sum = InnerProd(x_lp, xo, y, i, len >> 1);
                if (sum < -1) sum = -1;
                xcorr[i] = sum;
            }
            FindBestPitch(xcorr, 0, y, 0, len >> 1, maxPitch >> 1, bestPitch);
            int offset = 0;
            if (bestPitch[0] > 0 && bestPitch[0] < (maxPitch >> 1) - 1)
            {
                float a = xcorr[bestPitch[0] - 1];
                float b = xcorr[bestPitch[0]];
                float c = xcorr[bestPitch[0] + 1];
                if ((c - a) > 0.7f * (b - a))
                    offset = 1;
                else if ((a - c) > 0.7f * (b - c))
                    offset = -1;
            }
            pitch = 2 * bestPitch[0] - offset;
        }

        private static float ComputePitchGain(float xy, float xx, float yy)
        {
            return xy / (float)Math.Sqrt(1 + xx * yy);
        }

        private static readonly int[] secondCheck = { 0, 0, 3, 2, 3, 2, 5, 2, 3, 2, 3, 2, 5, 2, 3, 2 };

        /// <summary>
        /// rnn_remove_doubling. x points at the 1728-sample pitch buffer base;
        /// the C pointer arithmetic x += maxperiod/2 is handled via offsets.
        /// </summary>
        public static float RemoveDoubling(float[] x, int maxperiod, int minperiod, int N, ref int T0ref, int prev_period, float prev_gain)
        {
            int minperiod0 = minperiod;
            maxperiod /= 2;
            minperiod /= 2;
            T0ref /= 2;
            prev_period /= 2;
            N /= 2;
            int xo = maxperiod; // x += maxperiod
            if (T0ref >= maxperiod)
                T0ref = maxperiod - 1;
            int T = T0ref;
            int T0 = T0ref;
            float xx, xy, yy, xy2;
            float[] yy_lookup = new float[maxperiod + 1];
            DualInnerProd(x, xo, x, xo, x, xo - T0, N, out xx, out xy);
            yy_lookup[0] = xx;
            yy = xx;
            for (int i = 1; i <= maxperiod; i++)
            {
                yy = yy + x[xo - i] * x[xo - i] - x[xo + N - i] * x[xo + N - i];
                yy_lookup[i] = Math.Max(0, yy);
            }
            yy = yy_lookup[T0];
            float best_xy = xy;
            float best_yy = yy;
            float g = ComputePitchGain(xy, xx, yy);
            float g0 = g;
            for (int k = 2; k <= 15; k++)
            {
                int T1 = (2 * T0 + k) / (2 * k);
                int T1b;
                if (T1 < minperiod)
                    break;
                if (k == 2)
                {
                    if (T1 + T0 > maxperiod)
                        T1b = T0;
                    else
                        T1b = T0 + T1;
                }
                else
                {
                    T1b = (2 * secondCheck[k] * T0 + k) / (2 * k);
                }
                DualInnerProd(x, xo, x, xo - T1, x, xo - T1b, N, out xy, out xy2);
                xy = 0.5f * (xy + xy2);
                yy = 0.5f * (yy_lookup[T1] + yy_lookup[T1b]);
                float g1 = ComputePitchGain(xy, xx, yy);
                float cont;
                if (Math.Abs(T1 - prev_period) <= 1)
                    cont = prev_gain;
                else if (Math.Abs(T1 - prev_period) <= 2 && 5 * k * k < T0)
                    cont = 0.5f * prev_gain;
                else
                    cont = 0;
                float thresh;
                if (T1 < 3 * minperiod)
                    thresh = Math.Max(0.4f, 0.85f * g0 - cont);
                else if (T1 < 2 * minperiod)
                    thresh = Math.Max(0.5f, 0.9f * g0 - cont);
                else
                    thresh = Math.Max(0.3f, 0.7f * g0 - cont);
                if (g1 > thresh)
                {
                    best_xy = xy;
                    best_yy = yy;
                    T = T1;
                    g = g1;
                }
            }
            best_xy = Math.Max(0, best_xy);
            float pg;
            if (best_yy <= best_xy)
                pg = 1.0f;
            else
                pg = best_xy / (best_yy + 1);
            float[] xcorr = new float[3];
            for (int k = 0; k < 3; k++)
                xcorr[k] = InnerProd(x, xo, x, xo - (T + k - 1), N);
            int offset = 0;
            if ((xcorr[2] - xcorr[0]) > 0.7f * (xcorr[1] - xcorr[0]))
                offset = 1;
            else if ((xcorr[0] - xcorr[2]) > 0.7f * (xcorr[1] - xcorr[2]))
                offset = -1;
            if (pg > g)
                pg = g;
            T0ref = 2 * T + offset;
            if (T0ref < minperiod0)
                T0ref = minperiod0;
            return pg;
        }
    }
}
