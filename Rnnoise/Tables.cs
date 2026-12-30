using System;

namespace Rnnoise
{
    /// <summary>
    /// Lookup tables for RNNoise (ported from C tables).
    /// </summary>
    public static class Tables
    {
        /// <summary>
        /// Sine table for pitch analysis.
        /// </summary>
        public static readonly float[] SineTable = GenerateSineTable(256);
        
        /// <summary>
        /// Log2 table for fast logarithm calculation.
        /// </summary>
        public static readonly float[] Log2Table = GenerateLog2Table(256);
        
        /// <summary>
        /// Exp table for fast exponential calculation.
        /// </summary>
        public static readonly float[] ExpTable = GenerateExpTable(256);
        
        private static float[] GenerateSineTable(int size)
        {
            var table = new float[size];
            for (int i = 0; i < size; i++)
            {
                table[i] = (float)Math.Sin(2.0 * Math.PI * i / size);
            }
            return table;
        }
        
        private static float[] GenerateLog2Table(int size)
        {
            var table = new float[size];
            for (int i = 1; i < size; i++)
            {
                table[i] = (float)Math.Log(i) / (float)Math.Log(2.0);
            }
            return table;
        }
        
        private static float[] GenerateExpTable(int size)
        {
            var table = new float[size];
            for (int i = 0; i < size; i++)
            {
                table[i] = (float)Math.Exp((double)i / size * 10.0);
            }
            return table;
        }
    }
    
    /// <summary>
    /// Vector operations for RNNoise (ported from C nnet.c).
    /// </summary>
    public static class Vec
    {
        /// <summary>
        /// Matrix-vector multiplication: y = W * x + b
        /// </summary>
        public static void MatVec(float[] y, float[] W, float[] x, float[] b, int rows, int cols)
        {
            for (int i = 0; i < rows; i++)
            {
                float sum = b != null ? b[i] : 0;
                for (int j = 0; j < cols; j++)
                {
                    sum += W[i * cols + j] * x[j];
                }
                y[i] = sum;
            }
        }
        
        /// <summary>
        /// GRU cell operation.
        /// </summary>
        public static void GruCell(float[] h, float[] x, float[] W, float[] U, float[] b, int hiddenSize, int inputSize)
        {
            // Reset gate
            var resetGate = new float[hiddenSize];
            MatVec(resetGate, W, x, b, hiddenSize, inputSize);
            
            var resetGateU = new float[hiddenSize];
            MatVec(resetGateU, U, h, null, hiddenSize, hiddenSize);
            
            for (int i = 0; i < hiddenSize; i++)
            {
                resetGate[i] = Sigmoid(resetGate[i] + resetGateU[i]);
            }
            
            // Update gate
            var updateGate = new float[hiddenSize];
            MatVec(updateGate, W, x, b, hiddenSize, inputSize);
            MatVec(updateGate, U, h, null, hiddenSize, hiddenSize);
            
            for (int i = 0; i < hiddenSize; i++)
            {
                updateGate[i] = Sigmoid(updateGate[i]);
            }
            
            // New state
            var newState = new float[hiddenSize];
            for (int i = 0; i < hiddenSize; i++)
            {
                float resetFactor = resetGate[i];
                float updateFactor = updateGate[i];
                float candidate = Tanh(W[i * inputSize] * x[0] + U[i * hiddenSize] * h[0]);
                newState[i] = (1 - updateFactor) * candidate + updateFactor * h[i];
            }
            
            Array.Copy(newState, h, hiddenSize);
        }
        
        private static float Sigmoid(float x)
        {
            return 1.0f / (1.0f + (float)Math.Exp(-x));
        }
        
        private static float Tanh(float x)
        {
            return (float)Math.Tanh(x);
        }
    }
}
