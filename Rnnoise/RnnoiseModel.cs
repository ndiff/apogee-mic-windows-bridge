using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace Rnnoise
{
    /// <summary>One fully connected layer as stored in the RNNoise weight blob.</summary>
    public sealed class LinearLayer
    {
        public int NbInputs;
        public int NbOutputs;
        public float[] Weights; // float_weights: weights[j*NbOutputs + i], j = input index
        public float[] Bias;
        public float[] Diag;    // recurrent diagonal (GRU recurrent layers only)
        public int[] Idx;       // sparse 8x4 block index (GRU layers use the sparse float path)
    }

    /// <summary>All layers of the RNNoise network, using the float weight path.</summary>
    public sealed class RnnoiseModel : IDisposable
    {
        public const int FrameSize = 480;
        public const int SampleRate = 48000;

        public LinearLayer Conv1;
        public LinearLayer Conv2;
        public LinearLayer Gru1Input, Gru1Recurrent;
        public LinearLayer Gru2Input, Gru2Recurrent;
        public LinearLayer Gru3Input, Gru3Recurrent;
        public LinearLayer DenseOut;
        public LinearLayer VadDense;

        private readonly string _modelName;
        private readonly Dictionary<string, WeightArray> _arrays = new Dictionary<string, WeightArray>();
        private bool _disposed;

        private const int WeightTypeFloat = 0;
        private const int WeightTypeInt = 1;
        private const int WeightBlobVersion = 0;

        public struct WeightArray
        {
            public string Name;
            public int Type;
            public int Size; // bytes
            public byte[] Data;
        }

        private RnnoiseModel(string modelName)
        {
            _modelName = modelName;
        }

        public string ModelName { get { return _modelName; } }
        public int ArrayCount { get { return _arrays.Count; } }

        public static RnnoiseModel LoadFromResource(string resourceName)
        {
            using (Stream stream = typeof(RnnoiseModel).Assembly.GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                    throw new InvalidOperationException("Resource not found: " + resourceName);
                // Buffer the embedded blob so its SHA-256 can be verified before parsing.
                byte[] raw;
                using (MemoryStream ms = new MemoryStream())
                {
                    stream.CopyTo(ms);
                    raw = ms.ToArray();
                }
                string actual = BitConverter.ToString(SHA256.Create().ComputeHash(raw)).Replace("-", "");
                if (!string.Equals(actual, ExpectedStandardSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Embedded model SHA-256 mismatch: " + actual);
                using (MemoryStream ms = new MemoryStream(raw, false))
                {
                    return ParseBlob(ms, resourceName);
                }
            }
        }

        /// <summary>SHA-256 of Rnnoise/rnnoise_standard.bin as packed by tools/rnnoise_pack.py.</summary>
        public const string ExpectedStandardSha256 = "40DD6423B946AAAE33F7DFA9FA798F787A1D56478E8F5E07B5328C696E9048B2";

        public static RnnoiseModel LoadFromFile(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("Model file not found: " + path);
            using (FileStream stream = File.OpenRead(path))
            {
                return ParseBlob(stream, Path.GetFileName(path));
            }
        }

        private static RnnoiseModel ParseBlob(Stream stream, string modelName)
        {
            RnnoiseModel model = new RnnoiseModel(modelName);
            byte[] header = new byte[64];
            while (stream.Position < stream.Length)
            {
                int got = ReadFully(stream, header, 64);
                if (got != 64)
                    throw new InvalidDataException("Incomplete weight header at offset " + stream.Position);
                string magic = System.Text.Encoding.ASCII.GetString(header, 0, 4);
                if (magic != "DNNw")
                    throw new InvalidDataException("Invalid weight magic: " + magic);
                int version = BitConverter.ToInt32(header, 4);
                if (version != WeightBlobVersion)
                    throw new InvalidDataException("Unsupported weight blob version: " + version);
                int type = BitConverter.ToInt32(header, 8);
                int size = BitConverter.ToInt32(header, 12);      // bytes
                int blockSize = BitConverter.ToInt32(header, 16); // padded bytes
                string name = System.Text.Encoding.ASCII.GetString(header, 20, 44).TrimEnd('\0');
                if (size < 0 || blockSize < size)
                    throw new InvalidDataException("Bad sizes for weight array: " + name);

                byte[] data = new byte[size];
                if (ReadFully(stream, data, size) != size)
                    throw new InvalidDataException("Incomplete data for weight array: " + name);
                int pad = blockSize - size;
                if (pad > 0)
                {
                    byte[] skip = new byte[pad];
                    if (ReadFully(stream, skip, pad) != pad)
                        throw new InvalidDataException("Incomplete padding for weight array: " + name);
                }
                WeightArray wa = new WeightArray();
                wa.Name = name;
                wa.Type = type;
                wa.Size = size;
                wa.Data = data;
                if (model._arrays.ContainsKey(name))
                    throw new InvalidDataException("Duplicate weight array: " + name);
                model._arrays.Add(name, wa);
            }
            model.InitLayers();
            return model;
        }

        private static int ReadFully(Stream s, byte[] buf, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = s.Read(buf, total, count - total);
                if (n <= 0) break;
                total += n;
            }
            return total;
        }

        private float[] FloatArray(string name, int expectedFloats)
        {
            WeightArray wa;
            if (!_arrays.TryGetValue(name, out wa))
                throw new InvalidDataException("Missing weight array: " + name);
            if (wa.Type != WeightTypeFloat)
                throw new InvalidDataException("Weight array is not float: " + name);
            if (wa.Size != expectedFloats * 4)
                throw new InvalidDataException("Unexpected size for " + name + ": " + wa.Size + " bytes, expected " + (expectedFloats * 4));
            float[] result = new float[expectedFloats];
            Buffer.BlockCopy(wa.Data, 0, result, 0, wa.Size);
            return result;
        }

        private int[] IntArray(string name, int expectedInts)
        {
            WeightArray wa;
            if (!_arrays.TryGetValue(name, out wa))
                throw new InvalidDataException("Missing weight array: " + name);
            if (wa.Type != WeightTypeInt)
                throw new InvalidDataException("Weight array is not int: " + name);
            if (wa.Size != expectedInts * 4)
                throw new InvalidDataException("Unexpected size for " + name + ": " + wa.Size + " bytes, expected " + (expectedInts * 4));
            int[] result = new int[expectedInts];
            Buffer.BlockCopy(wa.Data, 0, result, 0, wa.Size);
            return result;
        }

        private LinearLayer MakeLayer(string prefix, int nbInputs, int nbOutputs, bool hasDiag, bool hasIdx, Func<string, int, float[]> get)
        {
            LinearLayer l = new LinearLayer();
            l.NbInputs = nbInputs;
            l.NbOutputs = nbOutputs;
            l.Weights = get(prefix + "_weights_float", nbInputs * nbOutputs);
            l.Bias = get(prefix + "_bias", nbOutputs);
            if (hasDiag)
                l.Diag = get(prefix + "_weights_diag", 3 * nbInputs);
            if (hasIdx)
                l.Idx = IntArray(prefix + "_weights_idx", SparseIdxCount(prefix));
            return l;
        }

        // weights_idx is stored as a plain int array whose length is not derivable
        // from the header alone; take the element count from the loaded blob.
        private int SparseIdxCount(string prefix)
        {
            WeightArray wa;
            if (!_arrays.TryGetValue(prefix + "_weights_idx", out wa))
                throw new InvalidDataException("Missing weight array: " + prefix + "_weights_idx");
            return wa.Size / 4;
        }

        private void InitLayers()
        {
            Func<string, int, float[]> get = FloatArray;
            Conv1 = MakeLayer("conv1", 195, 128, false, false, get);
            Conv2 = MakeLayer("conv2", 384, 384, false, false, get);
            Gru1Input = MakeLayer("gru1_input", 384, 1152, false, true, get);
            Gru1Recurrent = MakeLayer("gru1_recurrent", 384, 1152, true, true, get);
            Gru2Input = MakeLayer("gru2_input", 384, 1152, false, true, get);
            Gru2Recurrent = MakeLayer("gru2_recurrent", 384, 1152, true, true, get);
            Gru3Input = MakeLayer("gru3_input", 384, 1152, false, true, get);
            Gru3Recurrent = MakeLayer("gru3_recurrent", 384, 1152, true, true, get);
            DenseOut = MakeLayer("dense_out", 1536, 32, false, false, get);
            VadDense = MakeLayer("vad_dense", 1536, 1, false, false, get);
        }

        public void Dispose()
        {
            _disposed = true;
        }
    }

    /// <summary>Recurrent state of the RNNoise network (one frame step).</summary>
    public sealed class RnnState
    {
        public float[] Conv1State = new float[130];
        public float[] Conv2State = new float[256];
        public float[] Gru1State = new float[384];
        public float[] Gru2State = new float[384];
        public float[] Gru3State = new float[384];

        public void Reset()
        {
            Array.Clear(Conv1State, 0, Conv1State.Length);
            Array.Clear(Conv2State, 0, Conv2State.Length);
            Array.Clear(Gru1State, 0, Gru1State.Length);
            Array.Clear(Gru2State, 0, Gru2State.Length);
            Array.Clear(Gru3State, 0, Gru3State.Length);
        }
    }

    /// <summary>
    /// Float-path network math (nnet.c / nnet_arch.h / vec_avx.h).
    /// sgemv accumulates sequentially over the input index, exactly like the
    /// scalar loop in vec_avx.h; activations use the same Padé approximations
    /// as vec_avx.h (tanh4_approx / sigmoid4_approx) with an exact reciprocal
    /// in place of the SSE rcp approximation.
    /// </summary>
    public static class Vec
    {
        public static void Sgemv(float[] outv, float[] weights, int rows, int cols, float[] x)
        {
            for (int i = 0; i < rows; i++)
            {
                float sum = 0;
                for (int j = 0; j < cols; j++)
                    sum += weights[j * rows + i] * x[j];
                outv[i] = sum;
            }
        }

        /// <summary>
        /// sparse_sgemv8x4 (vec_avx.h): for every group of 8 output rows, idx
        /// lists column blocks; each block id covers inputs id..id+3 and 32
        /// packed weights (8 rows x 4 columns). Lanes accumulate in (block, k) order.
        /// </summary>
        public static void SparseSgemv8x4(float[] outv, float[] weights, int[] idx, int rows, float[] x)
        {
            int p = 0, wp = 0;
            float[] acc = new float[8];
            for (int i = 0; i < rows; i += 8)
            {
                for (int m = 0; m < 8; m++) acc[m] = 0;
                int cols = idx[p++];
                for (int j = 0; j < cols; j++)
                {
                    int id = idx[p++];
                    for (int k = 0; k < 4; k++)
                    {
                        float xv = x[id + k];
                        for (int m = 0; m < 8; m++) acc[m] += weights[wp + 8 * k + m] * xv;
                    }
                    wp += 32;
                }
                for (int m = 0; m < 8; m++) outv[i + m] = acc[m];
            }
        }

        public static void ComputeLinear(LinearLayer l, float[] output, float[] input)
        {
            int M = l.NbInputs;
            int N = l.NbOutputs;
            if (l.Weights != null && l.Idx != null)
                SparseSgemv8x4(output, l.Weights, l.Idx, N, input);
            else if (l.Weights != null)
                Sgemv(output, l.Weights, N, M, input);
            else
                Array.Clear(output, 0, N);
            if (l.Bias != null)
            {
                for (int i = 0; i < N; i++)
                    output[i] += l.Bias[i];
            }
            if (l.Diag != null)
            {
                for (int i = 0; i < M; i++)
                {
                    output[i] += l.Diag[i] * input[i];
                    output[i + M] += l.Diag[i + M] * input[i];
                    output[i + 2 * M] += l.Diag[i + 2 * M] * input[i];
                }
            }
        }

        // tanh4_approx from vec_avx.h (no FMA contraction assumed for the mul/add pairs).
        public static float Tanh(float x)
        {
            float X2 = x * x;
            float num = (0.60863042f * X2 + 96.39235687f) * X2 + 952.52801514f;
            float den = (11.88600922f * X2 + 413.36801147f) * X2 + 952.72399902f;
            num = num * x;
            float r = num * (1.0f / den);
            if (r > 1f) r = 1f;
            if (r < -1f) r = -1f;
            return r;
        }

        // sigmoid4_approx from vec_avx.h.
        public static float Sigmoid(float x)
        {
            float X2 = x * x;
            float num = (0.00950985f * X2 + 6.02452230f) * X2 + 238.13200378f;
            float den = (0.74287558f * X2 + 103.34200287f) * X2 + 952.72399902f;
            num = num * x;
            float r = num * (1.0f / den) + 0.5f;
            if (r > 1f) r = 1f;
            if (r < 0f) r = 0f;
            return r;
        }

        public static void TanhArray(float[] x, int n)
        {
            for (int i = 0; i < n; i++) x[i] = Tanh(x[i]);
        }

        public static void SigmoidArray(float[] x, int n)
        {
            for (int i = 0; i < n; i++) x[i] = Sigmoid(x[i]);
        }

        public static void ComputeGenericDense(LinearLayer layer, float[] output, float[] input, bool sigmoid)
        {
            ComputeLinear(layer, output, input);
            if (sigmoid) SigmoidArray(output, layer.NbOutputs);
            else TanhArray(output, layer.NbOutputs);
        }

        public static void ComputeGenericGru(LinearLayer inputWeights, LinearLayer recurrentWeights, float[] state, float[] input)
        {
            int N = recurrentWeights.NbInputs; // 384
            float[] zrh = new float[3 * N];
            float[] recur = new float[3 * N];
            ComputeLinear(inputWeights, zrh, input);
            ComputeLinear(recurrentWeights, recur, state);
            for (int i = 0; i < 2 * N; i++)
                zrh[i] += recur[i];
            SigmoidArray(zrh, 2 * N);
            float[] z = new float[N];
            Array.Copy(zrh, 0, z, 0, N);
            for (int i = 0; i < N; i++)
                zrh[2 * N + i] += recur[2 * N + i] * zrh[N + i];
            TanhArrayInPlace(zrh, 2 * N, N);
            for (int i = 0; i < N; i++)
            {
                float h = zrh[2 * N + i];
                h = z[i] * state[i] + (1 - z[i]) * h;
                state[i] = h;
            }
        }

        private static void TanhArrayInPlace(float[] a, int offset, int n)
        {
            for (int i = 0; i < n; i++) a[offset + i] = Tanh(a[offset + i]);
        }

        public static void ComputeGenericConv1d(LinearLayer layer, float[] output, float[] mem, float[] input, int inputSize)
        {
            int nbInputs = layer.NbInputs;
            int nbOutputs = layer.NbOutputs;
            float[] tmp = new float[nbInputs];
            if (nbInputs != inputSize)
            {
                int keep = nbInputs - inputSize;
                Array.Copy(mem, 0, tmp, 0, keep);
                Array.Copy(input, 0, tmp, keep, inputSize);
            }
            else
            {
                Array.Copy(input, 0, tmp, 0, inputSize);
            }
            ComputeLinear(layer, output, tmp);
            TanhArray(output, nbOutputs);
            if (nbInputs != inputSize)
            {
                int keep = nbInputs - inputSize;
                Array.Copy(tmp, inputSize, mem, 0, keep);
            }
        }

        /// <summary>rnn.c compute_rnn: gains[32] and vad probability.</summary>
        public static float ComputeRnn(RnnoiseModel model, RnnState st, float[] gains, float[] input)
        {
            float[] tmp = new float[1024];
            float[] cat = new float[1536];
            ComputeGenericConv1d(model.Conv1, tmp, st.Conv1State, input, 65);
            ComputeGenericConv1d(model.Conv2, cat, st.Conv2State, tmp, 128);
            ComputeGenericGru(model.Gru1Input, model.Gru1Recurrent, st.Gru1State, cat);
            ComputeGenericGru(model.Gru2Input, model.Gru2Recurrent, st.Gru2State, st.Gru1State);
            ComputeGenericGru(model.Gru3Input, model.Gru3Recurrent, st.Gru3State, st.Gru2State);
            Array.Copy(st.Gru1State, 0, cat, 384, 384);
            Array.Copy(st.Gru2State, 0, cat, 768, 384);
            Array.Copy(st.Gru3State, 0, cat, 1152, 384);
            ComputeLinear(model.DenseOut, gains, cat);
            SigmoidArray(gains, 32);
            float[] vad = new float[1];
            ComputeLinear(model.VadDense, vad, cat);
            vad[0] = Sigmoid(vad[0]);
            return vad[0];
        }
    }
}
