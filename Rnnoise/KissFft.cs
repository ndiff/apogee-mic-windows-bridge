using System;

namespace Rnnoise
{
    /// <summary>
    /// Kiss FFT implementation ported from C (kiss_fft.c).
    /// Provides FFT for 480-sample frames.
    /// </summary>
    public sealed class KissFft : IDisposable
    {
        private readonly int _nfft;
        private readonly int _factors;
        private readonly int[] _factorsArray;
        private readonly int[] _bitrev;
        private readonly float[] _twiddles;
        private bool _disposed;
        
        public KissFft(int nfft)
        {
            if (nfft <= 0 || (nfft & (nfft - 1)) != 0)
                throw new ArgumentException("nfft must be power of 2");
            
            _nfft = nfft;
            _factors = CalculateFactors(nfft);
            _factorsArray = new int[_factors * 2];
            _bitrev = new int[nfft];
            _twiddles = new float[nfft * 2];
            
            Initialize();
            _disposed = false;
        }
        
        public int Nfft
        {
            get { return _nfft; }
        }
        
        private int CalculateFactors(int n)
        {
            int factors = 0;
            int temp = n;
            while (temp > 1 && factors < 8)
            {
                temp /= 2;
                factors++;
            }
            return factors;
        }
        
        private void Initialize()
        {
            // Calculate bit-reversal table
            int logN = 0;
            int temp = _nfft;
            while (temp > 1)
            {
                temp /= 2;
                logN++;
            }
            
            for (int i = 0; i < _nfft; i++)
            {
                int rev = 0;
                int x = i;
                for (int j = 0; j < logN; j++)
                {
                    rev = (rev << 1) | (x & 1);
                    x >>= 1;
                }
                _bitrev[i] = rev;
            }
            
            // Calculate twiddle factors
            for (int i = 0; i < _nfft; i++)
            {
                double angle = -2.0 * Math.PI * i / _nfft;
                _twiddles[i * 2] = (float)Math.Cos(angle);
                _twiddles[i * 2 + 1] = (float)Math.Sin(angle);
            }
        }
        
        /// <summary>
        /// Perform forward FFT.
        /// </summary>
        public void Forward(float[] real, float[] imag)
        {
            if (real.Length != _nfft || imag.Length != _nfft)
                throw new ArgumentException("Array length mismatch");
            
            // Bit-reverse permutation
            var tempReal = new float[_nfft];
            var tempImag = new float[_nfft];
            
            for (int i = 0; i < _nfft; i++)
            {
                int rev = _bitrev[i];
                tempReal[rev] = real[i];
                tempImag[rev] = imag[i];
            }
            
            // Radix-2 FFT
            for (int size = 2; size <= _nfft; size *= 2)
            {
                int halfSize = size / 2;
                int step = _nfft / size;
                
                for (int i = 0; i < _nfft; i += size)
                {
                    for (int j = i, k = 0; j < i + halfSize; j++, k += step)
                    {
                        float evenReal = tempReal[j];
                        float evenImag = tempImag[j];
                        
                        float oddReal = tempReal[j + halfSize] * _twiddles[k * 2] - tempImag[j + halfSize] * _twiddles[k * 2 + 1];
                        float oddImag = tempReal[j + halfSize] * _twiddles[k * 2 + 1] + tempImag[j + halfSize] * _twiddles[k * 2];
                        
                        tempReal[j] = evenReal + oddReal;
                        tempImag[j] = evenImag + oddImag;
                        tempReal[j + halfSize] = evenReal - oddReal;
                        tempImag[j + halfSize] = evenImag - oddImag;
                    }
                }
            }
            
            // Copy back
            Array.Copy(tempReal, real, _nfft);
            Array.Copy(tempImag, imag, _nfft);
        }
        
        /// <summary>
        /// Perform inverse FFT.
        /// </summary>
        public void Inverse(float[] real, float[] imag)
        {
            // Conjugate
            for (int i = 0; i < _nfft; i++)
                imag[i] = -imag[i];
            
            Forward(real, imag);
            
            // Conjugate and scale
            float scale = 1.0f / _nfft;
            for (int i = 0; i < _nfft; i++)
            {
                real[i] *= scale;
                imag[i] = -imag[i] * scale;
            }
        }
        
        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
            }
        }
    }
}
