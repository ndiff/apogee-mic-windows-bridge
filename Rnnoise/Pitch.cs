using System;

namespace Rnnoise
{
    /// <summary>
    /// Pitch analysis ported from C (pitch.c).
    /// </summary>
    public sealed class Pitch : IDisposable
    {
        private readonly int _sampleRate;
        private readonly int _frameSize;
        private readonly int _maxPitch;
        private bool _disposed;
        
        // Pitch state
        private readonly float[] _y;
        private readonly float[] _xcorr;
        private readonly float[] _prefilter;
        private readonly float[] _unfiltered;
        private readonly float[] _err;
        
        // Pitch detection state
        private int _lag;
        private float _pitchGain;
        private float _combFilterState;
        
        public Pitch(int sampleRate, int frameSize)
        {
            _sampleRate = sampleRate;
            _frameSize = frameSize;
            _maxPitch = sampleRate / 40; // Minimum 40 Hz
            
            _y = new float[frameSize * 2];
            _xcorr = new float[_maxPitch];
            _prefilter = new float[frameSize];
            _unfiltered = new float[frameSize];
            _err = new float[frameSize];
            
            _disposed = false;
        }
        
        public int Lag
        {
            get { return _lag; }
        }
        
        public float PitchGain
        {
            get { return _pitchGain; }
        }
        
        /// <summary>
        /// Analyze pitch for a frame.
        /// </summary>
        public void Analyze(float[] input, int length)
        {
            if (input.Length < length)
                throw new ArgumentException("Input array too small");
            
            // Copy input to working buffer
            Array.Copy(input, _y, length);
            
            // Apply pre-filter
            ApplyPrefilter(_y, length);
            
            // Calculate autocorrelation
            CalculateAutocorrelation(length);
            
            // Find best pitch
            FindBestPitch(length);
        }
        
        private void ApplyPrefilter(float[] x, int length)
        {
            // Simple pre-filter for pitch analysis
            float prev = 0;
            for (int i = 0; i < length; i++)
            {
                float filtered = x[i] - 0.97f * prev;
                _prefilter[i] = filtered;
                prev = filtered;
            }
        }
        
        private void CalculateAutocorrelation(int length)
        {
            // Calculate autocorrelation for pitch detection
            for (int lag = 0; lag < _maxPitch; lag++)
            {
                float sum = 0;
                for (int i = lag; i < length; i++)
                {
                    sum += _prefilter[i] * _prefilter[i - lag];
                }
                _xcorr[lag] = sum;
            }
        }
        
        private void FindBestPitch(int length)
        {
            // Find pitch with maximum correlation
            float bestCorr = 0;
            int bestLag = 0;
            
            for (int lag = 0; lag < _maxPitch; lag++)
            {
                if (_xcorr[lag] > bestCorr)
                {
                    bestCorr = _xcorr[lag];
                    bestLag = lag;
                }
            }
            
            _lag = bestLag;
            _pitchGain = bestCorr;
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
