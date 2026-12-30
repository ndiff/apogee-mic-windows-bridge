using System;

namespace Rnnoise
{
    /// <summary>
    /// Faithful port of RNNoise's denoise.c (float build): biquad high-pass,
    /// STFT analysis, band features, pitch search, pitch filter, gain
    /// smoothing and overlap-add synthesis. One call to ProcessFrame handles
    /// exactly 480 samples at 48 kHz mono. Input/output are int16-scale
    /// floats (as in the C reference); output lags input by one frame.
    /// </summary>
    public sealed class RnnoiseDenoiser : IDisposable
    {
        public const int FrameSize = 480;
        public const int WindowSize = 960;
        public const int FreqSize = 481;
        public const int NBands = 32;
        public const int NFeatures = 65;
        public const int PitchMinPeriod = 60;
        public const int PitchMaxPeriod = 768;
        public const int PitchFrameSize = 960;
        public const int PitchBufSize = 1728;

        private static readonly float[] a_hp = { -1.99599f, 0.99600f };
        private static readonly float[] b_hp = { -2f, 1f };
        private static readonly float DctScale = (float)Math.Sqrt(2.0 / 22.0);

        private readonly RnnoiseModel _model;
        private bool _disposed;

        // ---- DenoiseState (zero-initialised, like memset(st,0,sizeof(*st))) ----
        private readonly float[] _analysisMem = new float[FrameSize];
        private readonly float[] _synthesisMem = new float[FrameSize];
        private readonly float[] _pitchBuf = new float[PitchBufSize];
        private readonly float[] _memHpX = new float[2];
        private int _lastPeriod;
        private float _lastGain;
        private readonly Cpx[] _delayedX = new Cpx[FreqSize];
        private readonly Cpx[] _delayedP = new Cpx[FreqSize];
        private readonly float[] _delayedEx = new float[NBands];
        private readonly float[] _delayedEp = new float[NBands];
        private readonly float[] _delayedExp = new float[NBands];
        private readonly float[] _lastg = new float[NBands];
        private readonly RnnState _rnn = new RnnState();

        // ---- reusable work buffers (contents are always overwritten per frame) ----
        private readonly Cpx[] _X = new Cpx[FreqSize];
        private readonly Cpx[] _P = new Cpx[FreqSize];
        private readonly float[] _x = new float[FrameSize];
        private readonly float[] _Ex = new float[NBands];
        private readonly float[] _Ep = new float[NBands];
        private readonly float[] _Exp = new float[NBands];
        private readonly float[] _features = new float[NFeatures];
        private readonly float[] _g = new float[NBands];
        private readonly float[] _gf = new float[FreqSize];
        private readonly float[] _p = new float[WindowSize];
        private readonly float[] _pitchLocal = new float[PitchBufSize >> 1];
        private readonly float[] _ly = new float[NBands];
        private readonly Cpx[] _fftIn = new Cpx[WindowSize];
        private readonly Cpx[] _fftOut = new Cpx[WindowSize];
        private readonly float[] _tmpX = new float[WindowSize];

        public RnnoiseDenoiser(RnnoiseModel model)
        {
            if (model == null) throw new ArgumentNullException("model");
            _model = model;
            Reset();
        }

        /// <summary>Zero all state, equivalent to a fresh rnnoise_create().</summary>
        public void Reset()
        {
            Array.Clear(_analysisMem, 0, _analysisMem.Length);
            Array.Clear(_synthesisMem, 0, _synthesisMem.Length);
            Array.Clear(_pitchBuf, 0, _pitchBuf.Length);
            Array.Clear(_memHpX, 0, _memHpX.Length);
            _lastPeriod = 0;
            _lastGain = 0;
            Array.Clear(_delayedX, 0, _delayedX.Length);
            Array.Clear(_delayedP, 0, _delayedP.Length);
            Array.Clear(_delayedEx, 0, _delayedEx.Length);
            Array.Clear(_delayedEp, 0, _delayedEp.Length);
            Array.Clear(_delayedExp, 0, _delayedExp.Length);
            Array.Clear(_lastg, 0, _lastg.Length);
            _rnn.Reset();
        }

        private static void ComputeBandEnergy(float[] bandE, Cpx[] X)
        {
            int[] e = Tables.Eband20ms;
            float[] sum = new float[NBands + 2];
            for (int i = 0; i < NBands + 1; i++)
            {
                int bandSize = e[i + 1] - e[i];
                for (int j = 0; j < bandSize; j++)
                {
                    float frac = (float)j / bandSize;
                    float tmp = X[e[i] + j].r * X[e[i] + j].r;
                    tmp += X[e[i] + j].i * X[e[i] + j].i;
                    sum[i] += (1 - frac) * tmp;
                    sum[i + 1] += frac * tmp;
                }
            }
            sum[1] = (sum[0] + sum[1]) * 2 / 3;
            sum[NBands] = (sum[NBands] + sum[NBands + 1]) * 2 / 3;
            for (int i = 0; i < NBands; i++)
                bandE[i] = sum[i + 1];
        }

        private static void ComputeBandCorr(float[] bandE, Cpx[] X, Cpx[] P)
        {
            int[] e = Tables.Eband20ms;
            float[] sum = new float[NBands + 2];
            for (int i = 0; i < NBands + 1; i++)
            {
                int bandSize = e[i + 1] - e[i];
                for (int j = 0; j < bandSize; j++)
                {
                    float frac = (float)j / bandSize;
                    float tmp = X[e[i] + j].r * P[e[i] + j].r;
                    tmp += X[e[i] + j].i * P[e[i] + j].i;
                    sum[i] += (1 - frac) * tmp;
                    sum[i + 1] += frac * tmp;
                }
            }
            sum[1] = (sum[0] + sum[1]) * 2 / 3;
            sum[NBands] = (sum[NBands] + sum[NBands + 1]) * 2 / 3;
            for (int i = 0; i < NBands; i++)
                bandE[i] = sum[i + 1];
        }

        private static void InterpBandGain(float[] g, float[] bandE)
        {
            int[] e = Tables.Eband20ms;
            Array.Clear(g, 0, FreqSize);
            for (int i = 1; i < NBands; i++)
            {
                int bandSize = e[i + 1] - e[i];
                for (int j = 0; j < bandSize; j++)
                {
                    float frac = (float)j / bandSize;
                    g[e[i] + j] = (1 - frac) * bandE[i - 1] + frac * bandE[i];
                }
            }
            for (int j = 0; j < e[1]; j++) g[j] = bandE[0];
            for (int j = e[NBands]; j < e[NBands + 1]; j++) g[j] = bandE[NBands - 1];
        }

        private static void Dct(float[] output, int outOff, float[] input)
        {
            float[] t = Tables.DctTable;
            for (int i = 0; i < NBands; i++)
            {
                float sum = 0;
                for (int j = 0; j < NBands; j++)
                    sum += input[j] * t[j * NBands + i];
                output[outOff + i] = sum * DctScale;
            }
        }

        private void ForwardTransform(Cpx[] output, float[] input)
        {
            for (int i = 0; i < WindowSize; i++)
                _fftIn[i] = new Cpx(input[i], 0);
            RnnFft.Forward(_fftIn, _fftOut);
            for (int i = 0; i < FreqSize; i++)
                output[i] = _fftOut[i];
        }

        private void InverseTransform(float[] output, Cpx[] input)
        {
            _fftIn[0] = input[0];
            for (int i = 1; i < FreqSize; i++)
                _fftIn[i] = input[i];
            for (int i = FreqSize; i < WindowSize; i++)
                _fftIn[i] = new Cpx(input[WindowSize - i].r, -input[WindowSize - i].i);
            RnnFft.Forward(_fftIn, _fftOut);
            output[0] = 960 * _fftOut[0].r;
            for (int i = 1; i < WindowSize; i++)
                output[i] = 960 * _fftOut[WindowSize - i].r;
        }

        private static void ApplyWindow(float[] x)
        {
            float[] w = Tables.HalfWindow;
            for (int i = 0; i < FrameSize; i++)
            {
                x[i] *= w[i];
                x[WindowSize - 1 - i] *= w[i];
            }
        }

        private void FrameAnalysis(Cpx[] X, float[] Ex, float[] input, int inOff)
        {
            float[] x = _tmpX;
            Array.Copy(_analysisMem, 0, x, 0, FrameSize);
            for (int i = 0; i < FrameSize; i++) x[FrameSize + i] = input[inOff + i];
            Array.Copy(input, inOff, _analysisMem, 0, FrameSize);
            ApplyWindow(x);
            ForwardTransform(X, x);
            ComputeBandEnergy(Ex, X);
        }

        /// <summary>rnn_compute_frame_features. Returns true when the frame is silent.</summary>
        private bool ComputeFrameFeatures(Cpx[] X, Cpx[] P, float[] Ex, float[] Ep, float[] Exp, float[] features, float[] input, int inOff)
        {
            FrameAnalysis(X, Ex, input, inOff);
            // RNN_MOVE(pitch_buf, &pitch_buf[480], 1728-480); then copy new frame at the end.
            Array.Copy(_pitchBuf, FrameSize, _pitchBuf, 0, PitchBufSize - FrameSize);
            Array.Copy(input, inOff, _pitchBuf, PitchBufSize - FrameSize, FrameSize);
            PitchDsp.PitchDownsample(_pitchBuf, _pitchLocal, PitchBufSize);
            int pitchIndex;
            PitchDsp.PitchSearch(_pitchLocal, PitchMaxPeriod >> 1, _pitchLocal, PitchFrameSize,
                PitchMaxPeriod - 3 * PitchMinPeriod, out pitchIndex);
            pitchIndex = PitchMaxPeriod - pitchIndex;
            float gain = PitchDsp.RemoveDoubling(_pitchLocal, PitchMaxPeriod, PitchMinPeriod, PitchFrameSize,
                ref pitchIndex, _lastPeriod, _lastGain);
            _lastPeriod = pitchIndex;
            _lastGain = gain;
            for (int i = 0; i < WindowSize; i++)
                _p[i] = _pitchBuf[PitchBufSize - WindowSize - pitchIndex + i];
            ApplyWindow(_p);
            ForwardTransform(P, _p);
            ComputeBandEnergy(Ep, P);
            ComputeBandCorr(Exp, X, P);
            for (int i = 0; i < NBands; i++)
                Exp[i] = (float)(Exp[i] / Math.Sqrt(.001 + (double)(Ex[i] * Ep[i])));
            Dct(features, NBands, Exp);
            features[2 * NBands] = .01f * (pitchIndex - 300);
            float logMax = -2;
            float follow = -2;
            float E = 0;
            for (int i = 0; i < NBands; i++)
            {
                _ly[i] = (float)Math.Log10(1e-2 + Ex[i]);
                float a = follow - 1.5f;
                float b = _ly[i] > a ? _ly[i] : a;
                float c = logMax - 7;
                _ly[i] = c > b ? c : b;
                float d = follow - 1.5f;
                logMax = logMax > _ly[i] ? logMax : _ly[i];
                follow = d > _ly[i] ? d : _ly[i];
                E += Ex[i];
            }
            if (E < 0.04)
            {
                Array.Clear(features, 0, NFeatures);
                return true;
            }
            Dct(features, 0, _ly);
            features[0] -= 12;
            features[1] -= 4;
            return false;
        }

        private void FrameSynthesis(float[] output, int outOff, Cpx[] y)
        {
            float[] x = _tmpX;
            InverseTransform(x, y);
            ApplyWindow(x);
            for (int i = 0; i < FrameSize; i++)
                output[outOff + i] = x[i] + _synthesisMem[i];
            Array.Copy(x, FrameSize, _synthesisMem, 0, FrameSize);
        }

        private static void Biquad(float[] y, float[] mem, float[] x, int xOff, float[] b, float[] a, int N)
        {
            for (int i = 0; i < N; i++)
            {
                float xi = x[xOff + i];
                float yi = xi + mem[0];
                mem[0] = (float)(mem[1] + (b[0] * (double)xi - a[0] * (double)yi));
                mem[1] = (float)(b[1] * (double)xi - a[1] * (double)yi);
                y[i] = yi;
            }
        }

        private static void PitchFilter(Cpx[] X, Cpx[] P, float[] Ex, float[] Ep, float[] Exp, float[] g)
        {
            float[] r = new float[NBands];
            float[] rf = new float[FreqSize];
            float[] newE = new float[NBands];
            float[] norm = new float[NBands];
            float[] normf = new float[FreqSize];
            for (int i = 0; i < NBands; i++)
            {
                if (Exp[i] > g[i])
                {
                    r[i] = 1;
                }
                else
                {
                    float e2 = Exp[i] * Exp[i];
                    float g2 = g[i] * g[i];
                    r[i] = e2 * (1 - g2) / (.001f + g2 * (1 - e2));
                }
                float v = r[i];
                if (v > 1) v = 1;
                if (v < 0) v = 0;
                r[i] = (float)Math.Sqrt(v);
                r[i] = (float)(r[i] * Math.Sqrt(Ex[i] / (1e-8 + Ep[i])));
            }
            InterpBandGain(rf, r);
            for (int i = 0; i < FreqSize; i++)
            {
                X[i].r += rf[i] * P[i].r;
                X[i].i += rf[i] * P[i].i;
            }
            ComputeBandEnergy(newE, X);
            for (int i = 0; i < NBands; i++)
                norm[i] = (float)Math.Sqrt(Ex[i] / (1e-8 + newE[i]));
            InterpBandGain(normf, norm);
            for (int i = 0; i < FreqSize; i++)
            {
                X[i].r *= normf[i];
                X[i].i *= normf[i];
            }
        }

        /// <summary>
        /// rnnoise_process_frame(st, out, in). input[inOff..+480) and output[outOff..+480)
        /// are int16-scale float samples. Returns the VAD probability in [0,1].
        /// </summary>
        public float ProcessFrame(float[] input, int inOff, float[] output, int outOff)
        {
            float[] features = _features;
            float[] g = _g;
            float[] gf = _gf;
            Cpx[] X = _X;
            Cpx[] P = _P;
            float[] Ex = _Ex, Ep = _Ep, Exp = _Exp;
            float vadProb = 0;
            Biquad(_x, _memHpX, input, inOff, b_hp, a_hp, FrameSize);
            bool silence = ComputeFrameFeatures(X, P, Ex, Ep, Exp, features, _x, 0);
            if (!silence)
            {
                vadProb = Vec.ComputeRnn(_model, _rnn, g, features);
                PitchFilter(_delayedX, _delayedP, _delayedEx, _delayedEp, _delayedExp, g);
                for (int i = 0; i < NBands; i++)
                {
                    float alpha = .6f;
                    if (g[i] < alpha * _lastg[i]) g[i] = alpha * _lastg[i];
                    float lg = g[i] * (_delayedEx[i] + 1e-3f) / (Ex[i] + 1e-3f);
                    _lastg[i] = lg < 1f ? lg : 1f;
                }
                InterpBandGain(gf, g);
                for (int i = 0; i < FreqSize; i++)
                {
                    _delayedX[i].r *= gf[i];
                    _delayedX[i].i *= gf[i];
                }
            }
            FrameSynthesis(output, outOff, _delayedX);
            Array.Copy(X, _delayedX, FreqSize);
            Array.Copy(P, _delayedP, FreqSize);
            Array.Copy(Ex, _delayedEx, NBands);
            Array.Copy(Ep, _delayedEp, NBands);
            Array.Copy(Exp, _delayedExp, NBands);
            return vadProb;
        }

        public float ProcessFrame(float[] input, float[] output)
        {
            return ProcessFrame(input, 0, output, 0);
        }

        // ---- internal state accessors used by the offline trace harness (Debug.cs) ----
        internal float[] TraceFeatures { get { return _features; } }
        internal float[] TraceG { get { return _g; } }
        internal float[] TraceGf { get { return _gf; } }
        internal float[] TraceEx { get { return _Ex; } }
        internal float[] TraceEp { get { return _Ep; } }
        internal float[] TraceExp { get { return _Exp; } }
        internal Cpx[] TraceDelayedX { get { return _delayedX; } }
        internal float[] TraceLastg { get { return _lastg; } }

        public void Dispose()
        {
            _disposed = true;
        }
    }
}
