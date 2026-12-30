using System;
using System.IO;

namespace Rnnoise
{
    /// <summary>
    /// Loads and validates RNNoise weight blob (DNNw format).
    /// </summary>
    public sealed class RnnoiseModel : IDisposable
    {
        public const int FrameSize = 480;
        public const int SampleRate = 48000;
        
        private readonly string _modelName;
        private readonly WeightArray[] _arrays;
        private bool _disposed;
        
        // Weight types (from nnet.h)
        private const int WEIGHT_TYPE_FLOAT = 0;
        private const int WEIGHT_TYPE_INT = 1;
        private const int WEIGHT_TYPE_INT8 = 3;
        private const int WEIGHT_BLOB_VERSION = 0;
        private const int WEIGHT_BLOCK_SIZE = 64;
        
        public struct WeightArray
        {
            public string Name;
            public int Type;
            public int Size;
            public byte[] Data;
        }
        
        public RnnoiseModel(string modelName, WeightArray[] arrays)
        {
            if (modelName == null) throw new ArgumentNullException("modelName");
            if (arrays == null) throw new ArgumentNullException("arrays");
            _modelName = modelName;
            _arrays = arrays;
            _disposed = false;
        }
        
        public string ModelName
        {
            get { return _modelName; }
        }
        
        /// <summary>
        /// Load model from embedded resource.
        /// </summary>
        public static RnnoiseModel LoadFromResource(string resourceName)
        {
            using (var stream = typeof(RnnoiseModel).Assembly.GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                    throw new InvalidOperationException("Resource not found: " + resourceName);
                
                return ParseBlob(stream, resourceName);
            }
        }
        
        /// <summary>
        /// Load model from file.
        /// </summary>
        public static RnnoiseModel LoadFromFile(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("Model file not found: " + path);
            
            using (var stream = File.OpenRead(path))
            {
                return ParseBlob(stream, Path.GetFileName(path));
            }
        }
        
        private static RnnoiseModel ParseBlob(Stream stream, string modelName)
        {
            var arrays = new System.Collections.Generic.List<WeightArray>();
            
            while (stream.Position < stream.Length)
            {
                // Read header (64 bytes)
                var header = new byte[WEIGHT_BLOCK_SIZE];
                int bytesRead = stream.Read(header, 0, WEIGHT_BLOCK_SIZE);
                if (bytesRead != WEIGHT_BLOCK_SIZE)
                    throw new InvalidDataException("Incomplete header at position " + stream.Position);
                
                // Parse header
                string magic = System.Text.Encoding.ASCII.GetString(header, 0, 4);
                Console.WriteLine("DEBUG: magic = '" + magic + "' bytes: " + BitConverter.ToString(header, 0, 4)); if (magic != "DNNw")
                    throw new InvalidDataException("Invalid magic: " + magic);
                
                int version = BitConverter.ToInt32(header, 4);
                if (version != WEIGHT_BLOB_VERSION)
                    throw new InvalidDataException("Unsupported version: " + version);
                
                int type = BitConverter.ToInt32(header, 8);
                int size = BitConverter.ToInt32(header, 12);
                int blockSize = BitConverter.ToInt32(header, 16);
                string name = System.Text.Encoding.ASCII.GetString(header, 20, 44).TrimEnd('\0');
                
                // Calculate byte size based on type
                int byteSize;
                if (type == WEIGHT_TYPE_FLOAT || type == WEIGHT_TYPE_INT)
                    byteSize = size * 4;
                else if (type == WEIGHT_TYPE_INT8)
                    byteSize = size;
                else
                    byteSize = size;
                
                // Read data
                var data = new byte[byteSize];
                bytesRead = stream.Read(data, 0, byteSize);
                if (bytesRead != byteSize)
                    throw new InvalidDataException("Incomplete data for array: " + name);
                
                // Skip padding
                int padding = blockSize - byteSize;
                if (padding > 0)
                {
                    var pad = new byte[padding];
                    stream.Read(pad, 0, padding);
                }
                
                arrays.Add(new WeightArray
                {
                    Name = name,
                    Type = type,
                    Size = size,
                    Data = data
                });
            }
            
            return new RnnoiseModel(modelName, arrays.ToArray());
        }
        
        /// <summary>
        /// Get weight array by name.
        /// </summary>
        public WeightArray GetArray(string name)
        {
            foreach (var arr in _arrays)
            {
                if (arr.Name == name)
                    return arr;
            }
            throw new InvalidOperationException("Array not found: " + name);
        }
        
        /// <summary>
        /// Get float array as float[].
        /// </summary>
        public float[] GetFloatArray(string name)
        {
            var arr = GetArray(name);
            if (arr.Type != WEIGHT_TYPE_FLOAT)
                throw new InvalidDataException("Array is not float type: " + name);
            
            var result = new float[arr.Size / 4];
            Buffer.BlockCopy(arr.Data, 0, result, 0, arr.Data.Length);
            return result;
        }
        
        /// <summary>
        /// Get int array as int[].
        /// </summary>
        public int[] GetIntArray(string name)
        {
            var arr = GetArray(name);
            if (arr.Type != WEIGHT_TYPE_INT)
                throw new InvalidDataException("Array is not int type: " + name);
            
            var result = new int[arr.Size / 4];
            Buffer.BlockCopy(arr.Data, 0, result, 0, arr.Data.Length);
            return result;
        }
        
        /// <summary>
        /// Get int8 array as sbyte[].
        /// </summary>
        public sbyte[] GetInt8Array(string name)
        {
            var arr = GetArray(name);
            if (arr.Type != WEIGHT_TYPE_INT8)
                throw new InvalidDataException("Array is not int8 type: " + name);
            
            var result = new sbyte[arr.Size];
            Buffer.BlockCopy(arr.Data, 0, result, 0, arr.Data.Length);
            return result;
        }
        
        /// <summary>
        /// Get array count.
        /// </summary>
        public int ArrayCount
        {
            get { return _arrays.Length; }
        }
        
        /// <summary>
        /// Get array names.
        /// </summary>
        public string[] GetArrayNames()
        {
            var names = new string[_arrays.Length];
            for (int i = 0; i < _arrays.Length; i++)
                names[i] = _arrays[i].Name;
            return names;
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
