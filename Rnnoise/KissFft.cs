using System;

namespace Rnnoise
{
    /// <summary>Complex value used by the ported RNNoise DSP code.</summary>
    public struct Cpx
    {
        public float r;
        public float i;

        public Cpx(float r, float i) { this.r = r; this.i = i; }
    }

    /// <summary>
    /// Faithful port of RNNoise's rnn_fft_c / rnn_ifft_c / rnn_fft_impl
    /// (kiss_fft.c + rnnoise_tables.c, float build). The transform is a
    /// fixed 960-point mixed-radix FFT: factors 5, 3, 4, 4, 4 (L = 5).
    /// Forward transform includes the 1/960 scaling (st->scale), the inverse
    /// does not (matching rnn_ifft_c).
    /// </summary>
    public static class RnnFft
    {
        public const int N = 960;
        private const float Scale = 0.0010416667f; // rnn_kfft.scale = 1/960

        // Factors from rnn_kfft: {5,192, 3,64, 4,16, 4,4, 4,1}
        // fstride[i] = product of radices before stage i: 1, 5, 15, 60, 240.

        private static void Mul(out Cpx m, Cpx a, Cpx b)
        {
            m.r = a.r * b.r - a.i * b.i;
            m.i = a.r * b.i + a.i * b.r;
        }

        private static Cpx Tw(int index)
        {
            float[] t = Tables.Twiddles;
            return new Cpx(t[2 * index], t[2 * index + 1]);
        }

        /// <summary>rnn_fft_c: forward transform, includes 1/nfft scaling.</summary>
        public static void Forward(Cpx[] fin, Cpx[] fout)
        {
            int[] bitrev = Tables.Bitrev;
            for (int i = 0; i < N; i++)
            {
                Cpx x = fin[i];
                fout[bitrev[i]].r = Scale * x.r;
                fout[bitrev[i]].i = Scale * x.i;
            }
            Impl(fout);
        }

        /// <summary>rnn_ifft_c: inverse transform, no scaling.</summary>
        public static void Inverse(Cpx[] fin, Cpx[] fout)
        {
            int[] bitrev = Tables.Bitrev;
            for (int i = 0; i < N; i++)
                fout[bitrev[i]] = fin[i];
            for (int i = 0; i < N; i++)
                fout[i].i = -fout[i].i;
            Impl(fout);
            for (int i = 0; i < N; i++)
                fout[i].i = -fout[i].i;
        }

        /// <summary>rnn_fft_impl: in-place butterflies on bit-reversed data.</summary>
        public static void Impl(Cpx[] F)
        {
            // for (i = L-1; i >= 0; i--) with L = 5
            // i=4: p=4, fstride=240, m=1,  N=240, mm=4
            // i=3: p=4, fstride=60,  m=4,  N=60,  mm=16
            // i=2: p=4, fstride=15,  m=16, N=15,  mm=64
            // i=1: p=3, fstride=5,   m=64, N=5,   mm=192
            // i=0: p=5, fstride=1,   m=192,N=1,   mm=1
            Bfly4(F, 240, 1, 240, 4);
            Bfly4(F, 60, 4, 60, 16);
            Bfly4(F, 15, 16, 15, 64);
            Bfly3(F, 5, 64, 5, 192);
            Bfly5(F, 1, 192, 1, 1);
        }

        // kf_bfly4(Fout, fstride, st, m, N, mm)
        private static void Bfly4(Cpx[] F, int fstride, int m, int N, int mm)
        {
            if (m == 1)
            {
                for (int i = 0; i < N; i++)
                {
                    int p = i * mm;
                    Cpx scratch0, scratch1;
                    scratch0.r = F[p].r - F[p + 2].r;
                    scratch0.i = F[p].i - F[p + 2].i;
                    F[p].r = F[p].r + F[p + 2].r;
                    F[p].i = F[p].i + F[p + 2].i;
                    scratch1.r = F[p + 1].r + F[p + 3].r;
                    scratch1.i = F[p + 1].i + F[p + 3].i;
                    F[p + 2].r = F[p].r - scratch1.r;
                    F[p + 2].i = F[p].i - scratch1.i;
                    F[p].r = F[p].r + scratch1.r;
                    F[p].i = F[p].i + scratch1.i;
                    scratch1.r = F[p + 1].r - F[p + 3].r;
                    scratch1.i = F[p + 1].i - F[p + 3].i;
                    F[p + 1].r = scratch0.r + scratch1.i;
                    F[p + 1].i = scratch0.i - scratch1.r;
                    F[p + 3].r = scratch0.r - scratch1.i;
                    F[p + 3].i = scratch0.i + scratch1.r;
                }
            }
            else
            {
                int m2 = 2 * m;
                int m3 = 3 * m;
                Cpx[] scratch = new Cpx[6];
                for (int i = 0; i < N; i++)
                {
                    int beg = i * mm;
                    int tw1 = 0, tw2 = 0, tw3 = 0;
                    for (int j = 0; j < m; j++)
                    {
                        int p = beg + j;
                        Mul(out scratch[0], F[p + m], Tw(tw1));
                        Mul(out scratch[1], F[p + m2], Tw(tw2));
                        Mul(out scratch[2], F[p + m3], Tw(tw3));
                        scratch[5].r = F[p].r - scratch[1].r;
                        scratch[5].i = F[p].i - scratch[1].i;
                        F[p].r = F[p].r + scratch[1].r;
                        F[p].i = F[p].i + scratch[1].i;
                        scratch[3].r = scratch[0].r + scratch[2].r;
                        scratch[3].i = scratch[0].i + scratch[2].i;
                        scratch[4].r = scratch[0].r - scratch[2].r;
                        scratch[4].i = scratch[0].i - scratch[2].i;
                        F[p + m2].r = F[p].r - scratch[3].r;
                        F[p + m2].i = F[p].i - scratch[3].i;
                        tw1 += fstride;
                        tw2 += fstride * 2;
                        tw3 += fstride * 3;
                        F[p].r = F[p].r + scratch[3].r;
                        F[p].i = F[p].i + scratch[3].i;
                        F[p + m].r = scratch[5].r + scratch[4].i;
                        F[p + m].i = scratch[5].i - scratch[4].r;
                        F[p + m3].r = scratch[5].r - scratch[4].i;
                        F[p + m3].i = scratch[5].i + scratch[4].r;
                    }
                }
            }
        }

        // kf_bfly3(Fout, fstride, st, m, N, mm)
        private static void Bfly3(Cpx[] F, int fstride, int m, int N, int mm)
        {
            int m2 = 2 * m;
            Cpx[] scratch = new Cpx[5];
            Cpx epi3 = Tw(fstride * m);
            for (int i = 0; i < N; i++)
            {
                int beg = i * mm;
                int tw1 = 0, tw2 = 0;
                int k = m;
                do
                {
                    int p = beg;
                    Mul(out scratch[1], F[p + m], Tw(tw1));
                    Mul(out scratch[2], F[p + m2], Tw(tw2));
                    scratch[3].r = scratch[1].r + scratch[2].r;
                    scratch[3].i = scratch[1].i + scratch[2].i;
                    scratch[0].r = scratch[1].r - scratch[2].r;
                    scratch[0].i = scratch[1].i - scratch[2].i;
                    tw1 += fstride;
                    tw2 += fstride * 2;
                    F[p + m].r = F[p].r - 0.5f * scratch[3].r;
                    F[p + m].i = F[p].i - 0.5f * scratch[3].i;
                    scratch[0].r = scratch[0].r * epi3.i;
                    scratch[0].i = scratch[0].i * epi3.i;
                    F[p].r = F[p].r + scratch[3].r;
                    F[p].i = F[p].i + scratch[3].i;
                    F[p + m2].r = F[p + m].r + scratch[0].i;
                    F[p + m2].i = F[p + m].i - scratch[0].r;
                    F[p + m].r = F[p + m].r - scratch[0].i;
                    F[p + m].i = F[p + m].i + scratch[0].r;
                    beg++;
                } while (--k != 0);
            }
        }

        // kf_bfly5(Fout, fstride, st, m, N, mm)
        private static void Bfly5(Cpx[] F, int fstride, int m, int N, int mm)
        {
            Cpx[] scratch = new Cpx[13];
            Cpx ya = Tw(fstride * m);
            Cpx yb = Tw(fstride * 2 * m);
            for (int i = 0; i < N; i++)
            {
                int f0 = i * mm;
                int f1 = f0 + m;
                int f2 = f0 + 2 * m;
                int f3 = f0 + 3 * m;
                int f4 = f0 + 4 * m;
                for (int u = 0; u < m; u++)
                {
                    scratch[0] = F[f0];
                    Mul(out scratch[1], F[f1], Tw(u * fstride));
                    Mul(out scratch[2], F[f2], Tw(2 * u * fstride));
                    Mul(out scratch[3], F[f3], Tw(3 * u * fstride));
                    Mul(out scratch[4], F[f4], Tw(4 * u * fstride));
                    scratch[7].r = scratch[1].r + scratch[4].r;
                    scratch[7].i = scratch[1].i + scratch[4].i;
                    scratch[10].r = scratch[1].r - scratch[4].r;
                    scratch[10].i = scratch[1].i - scratch[4].i;
                    scratch[8].r = scratch[2].r + scratch[3].r;
                    scratch[8].i = scratch[2].i + scratch[3].i;
                    scratch[9].r = scratch[2].r - scratch[3].r;
                    scratch[9].i = scratch[2].i - scratch[3].i;
                    F[f0].r = F[f0].r + (scratch[7].r + scratch[8].r);
                    F[f0].i = F[f0].i + (scratch[7].i + scratch[8].i);
                    scratch[5].r = scratch[0].r + (scratch[7].r * ya.r + scratch[8].r * yb.r);
                    scratch[5].i = scratch[0].i + (scratch[7].i * ya.r + scratch[8].i * yb.r);
                    scratch[6].r = scratch[10].i * ya.i + scratch[9].i * yb.i;
                    scratch[6].i = -(scratch[10].r * ya.i + scratch[9].r * yb.i);
                    F[f1].r = scratch[5].r - scratch[6].r;
                    F[f1].i = scratch[5].i - scratch[6].i;
                    F[f4].r = scratch[5].r + scratch[6].r;
                    F[f4].i = scratch[5].i + scratch[6].i;
                    scratch[11].r = scratch[0].r + (scratch[7].r * yb.r + scratch[8].r * ya.r);
                    scratch[11].i = scratch[0].i + (scratch[7].i * yb.r + scratch[8].i * ya.r);
                    scratch[12].r = scratch[9].i * ya.i - scratch[10].i * yb.i;
                    scratch[12].i = scratch[10].r * yb.i - scratch[9].r * ya.i;
                    F[f2].r = scratch[11].r + scratch[12].r;
                    F[f2].i = scratch[11].i + scratch[12].i;
                    F[f3].r = scratch[11].r - scratch[12].r;
                    F[f3].i = scratch[11].i - scratch[12].i;
                    f0++; f1++; f2++; f3++; f4++;
                }
            }
        }
    }
}
