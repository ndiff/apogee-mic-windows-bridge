using System;
using System.Diagnostics;
using Rnnoise;

class TestComponents
{
    static void Main()
    {
        Console.WriteLine("Testing M2-1 components...");
        
        // Test KissFft
        Console.WriteLine("\n=== Testing KissFft ===");
        try
        {
            var fft = new KissFft(512);
            Console.WriteLine("KissFft created, Nfft: " + fft.Nfft);
            
            var real = new float[512];
            var imag = new float[512];
            
            // Fill with test signal
            for (int i = 0; i < 480; i++)
            {
                real[i] = (float)Math.Sin(2.0 * Math.PI * 440.0 * i / 48000.0);
                imag[i] = 0;
            }
            
            var sw = Stopwatch.StartNew();
            fft.Forward(real, imag);
            sw.Stop();
            Console.WriteLine("Forward FFT time: " + sw.Elapsed.TotalMilliseconds + " ms");
            
            sw.Restart();
            fft.Inverse(real, imag);
            sw.Stop();
            Console.WriteLine("Inverse FFT time: " + sw.Elapsed.TotalMilliseconds + " ms");
            
            fft.Dispose();
            Console.WriteLine("SUCCESS: KissFft test passed");
        }
        catch (Exception ex)
        {
            Console.WriteLine("ERROR: " + ex.Message);
            Environment.Exit(1);
        }
        
        // Test Pitch
        Console.WriteLine("\n=== Testing Pitch ===");
        try
        {
            var pitch = new Pitch(48000, 480);
            Console.WriteLine("Pitch created, Lag: " + pitch.Lag);
            
            var input = new float[512];
            for (int i = 0; i < 480; i++)
            {
                input[i] = (float)Math.Sin(2.0 * Math.PI * 200.0 * i / 48000.0);
            }
            
            var sw = Stopwatch.StartNew();
            pitch.Analyze(input, 480);
            sw.Stop();
            Console.WriteLine("Pitch analysis time: " + sw.Elapsed.TotalMilliseconds + " ms");
            Console.WriteLine("Detected lag: " + pitch.Lag);
            Console.WriteLine("Pitch gain: " + pitch.PitchGain);
            
            pitch.Dispose();
            Console.WriteLine("SUCCESS: Pitch test passed");
        }
        catch (Exception ex)
        {
            Console.WriteLine("ERROR: " + ex.Message);
            Environment.Exit(1);
        }
        
        // Test Tables
        Console.WriteLine("\n=== Testing Tables ===");
        try
        {
            Console.WriteLine("Sine table length: " + Tables.SineTable.Length);
            Console.WriteLine("Log2 table length: " + Tables.Log2Table.Length);
            Console.WriteLine("Exp table length: " + Tables.ExpTable.Length);
            
            Console.WriteLine("SUCCESS: Tables test passed");
        }
        catch (Exception ex)
        {
            Console.WriteLine("ERROR: " + ex.Message);
            Environment.Exit(1);
        }
        
        // Test Vec
        Console.WriteLine("\n=== Testing Vec ===");
        try
        {
            var W = new float[10 * 5];
            var x = new float[5];
            var b = new float[10];
            var y = new float[10];
            
            // Fill with test data
            for (int i = 0; i < W.Length; i++) W[i] = 0.1f;
            for (int i = 0; i < x.Length; i++) x[i] = 1.0f;
            for (int i = 0; i < b.Length; i++) b[i] = 0.0f;
            
            var sw = Stopwatch.StartNew();
            Vec.MatVec(y, W, x, b, 10, 5);
            sw.Stop();
            Console.WriteLine("MatVec time: " + sw.Elapsed.TotalMilliseconds + " ms");
            Console.WriteLine("y[0]: " + y[0]);
            
            Console.WriteLine("SUCCESS: Vec test passed");
        }
        catch (Exception ex)
        {
            Console.WriteLine("ERROR: " + ex.Message);
            Environment.Exit(1);
        }
        
        Console.WriteLine("\n=== ALL TESTS PASSED ===");
    }
}
