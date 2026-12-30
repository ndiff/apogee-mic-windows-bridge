using System;

namespace Rnnoise
{
    /// <summary>
    /// Streaming adapter used inside the WASAPI render thread: accumulates
    /// exactly 480 input samples, runs one RNNoise frame and exposes the
    /// denoised samples through an output FIFO so any framesToWrite (not just
    /// multiples of 480) can be served without allocating.
    /// Not thread-safe; owned by the render thread only.
    /// </summary>
    public sealed class DenoiseStage : IDisposable
    {
        public const int FrameSize = 480;
        private const int DefaultCapacity = 4096; // > any realistic WASAPI bufFrames + one frame

        private readonly RnnoiseDenoiser _denoiser;
        private readonly float[] _inputFrame = new float[FrameSize];
        private readonly float[] _outputFrame = new float[FrameSize];
        private readonly float[] _fifo;
        private int _head;  // read position
        private int _count; // samples available

        public DenoiseStage(RnnoiseModel model)
            : this(model, DefaultCapacity)
        {
        }

        public DenoiseStage(RnnoiseModel model, int capacity)
        {
            if (model == null) throw new ArgumentNullException("model");
            if (capacity < FrameSize * 2) throw new ArgumentOutOfRangeException("capacity");
            _denoiser = new RnnoiseDenoiser(model);
            _fifo = new float[capacity];
        }

        /// <summary>Samples currently readable from the FIFO.</summary>
        public int Available { get { return _count; } }

        /// <summary>Preallocated 480-sample input frame; write samples here then call ProcessFrame().</summary>
        public float[] InputFrame { get { return _inputFrame; } }

        /// <summary>VAD probability returned by the most recent ProcessFrame().</summary>
        public float LastVad { get; private set; }

        /// <summary>Clears the FIFO, the partial input frame and the denoiser state.</summary>
        public void Reset()
        {
            _head = 0;
            _count = 0;
            Array.Clear(_inputFrame, 0, FrameSize);
            Array.Clear(_outputFrame, 0, FrameSize);
            _denoiser.Reset();
            LastVad = 0f;
        }

        /// <summary>Runs RNNoise on InputFrame and pushes 480 denoised samples into the FIFO.</summary>
        public void ProcessFrame()
        {
            if (_count + FrameSize > _fifo.Length)
                throw new InvalidOperationException("DenoiseStage FIFO overflow (read before generating more frames)");
            LastVad = _denoiser.ProcessFrame(_inputFrame, _outputFrame);
            int tail = (_head + _count) % _fifo.Length;
            for (int i = 0; i < FrameSize; i++)
            {
                _fifo[tail] = _outputFrame[i];
                tail++;
                if (tail == _fifo.Length) tail = 0;
            }
            _count += FrameSize;
        }

        /// <summary>Copies count samples out of the FIFO. Caller must ensure Available &gt;= count.</summary>
        public void Read(float[] dest, int destOffset, int count)
        {
            if (count < 0 || count > _count) throw new ArgumentOutOfRangeException("count");
            int head = _head;
            int cap = _fifo.Length;
            for (int i = 0; i < count; i++)
            {
                dest[destOffset + i] = _fifo[head];
                head++;
                if (head == cap) head = 0;
            }
            _head = head;
            _count -= count;
        }

        public void Dispose()
        {
            _denoiser.Dispose();
        }
    }
}
