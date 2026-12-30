using System;
using System.IO;
using Rnnoise;

class TestLoader
{
    static void Main()
    {
        Console.WriteLine("Testing RnnoiseModel...");
        
        // Find blob file
        string blobPath = null;
        string searchDir = AppDomain.CurrentDomain.BaseDirectory;
        
        // Search in parent directories
        for (int i = 0; i < 3; i++)
        {
            string testPath = Path.Combine(searchDir, "Rnnoise", "rnnoise_standard.bin");
            if (File.Exists(testPath))
            {
                blobPath = testPath;
                break;
            }
            testPath = Path.Combine(searchDir, "rnnoise_standard.bin");
            if (File.Exists(testPath))
            {
                blobPath = testPath;
                break;
            }
            searchDir = Directory.GetParent(searchDir).FullName;
        }
        
        if (blobPath == null)
        {
            Console.WriteLine("ERROR: Cannot find rnnoise_standard.bin");
            Environment.Exit(1);
        }
        
        Console.WriteLine("Found blob: " + blobPath);
        
        // Test loading
        try
        {
            var model = RnnoiseModel.LoadFromFile(blobPath);
            Console.WriteLine("Loaded model: " + model.ModelName);
            Console.WriteLine("Array count: " + model.ArrayCount);
            
            var names = model.GetArrayNames();
            Console.WriteLine("First 10 arrays:");
            for (int i = 0; i < Math.Min(10, names.Length); i++)
            {
                var arr = model.GetArray(names[i]);
                Console.WriteLine("  " + names[i] + ": type=" + arr.Type + ", size=" + arr.Size);
            }
            
            model.Dispose();
            Console.WriteLine("SUCCESS: Model loaded and disposed");
        }
        catch (Exception ex)
        {
            Console.WriteLine("ERROR: " + ex.Message);
            Environment.Exit(1);
        }
        
        // Test invalid file
        try
        {
            var model = RnnoiseModel.LoadFromFile(Path.Combine(Path.GetTempPath(), "nonexistent.bin"));
            Console.WriteLine("ERROR: Should have thrown");
            Environment.Exit(1);
        }
        catch (FileNotFoundException)
        {
            Console.WriteLine("SUCCESS: Invalid file rejected");
        }
    }
}
