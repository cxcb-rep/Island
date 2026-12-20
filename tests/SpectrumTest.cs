using System;
using System.IO;
using System.Media;
using System.Threading;

class SpectrumTest
{
    static int[] tones = { 75, 190, 490, 1250, 3300, 7500 };
    static int Peak(double[] a)
    {
        int max = 0;
        for (int i = 1; i < a.Length; i++) if (a[i] > a[max]) max = i;
        return max;
    }
    static void Main(string[] args)
    {
        double[] a = new double[6];
        foreach (int rate in new[] {44100,48000,96000,192000})
        {
            var fft = new SpectrumBands(rate);
            for (int b = 0; b < 6; b++)
            {
                for (int i = 0; i < rate/10; i++)
                {
                    double s = .1 * Math.Sin(2 * Math.PI * tones[b] * i / rate);
                    fft.Add(s, -s);
                }
                fft.Calculate(a);
                if (Peak(a) != b || a[b] < .45) throw new Exception("Tone " + tones[b]);
            }
            for (int i = 0; i < rate/10; i++) fft.Add(0,0);
            fft.Calculate(a);
            if (a[Peak(a)] != 0) throw new Exception("Silence");
        }
        Console.WriteLine("24 tones and silence OK");
        if (args.Length == 0) return;
        var loop = new OutputSpectrum();
        loop.Enable(true);
        if (args[0] == "--monitor")
        {
            for (int i = 0; i < 12; i++)
            {
                Thread.Sleep(1000);
                lock (loop.Levels) Array.Copy(loop.Levels,a,6);
                Console.WriteLine(string.Join(" ", Array.ConvertAll(a, x=>x.ToString("F3"))));
            }
            loop.Close();
            return;
        }
        Thread.Sleep(8000);
        foreach (int hz in new[] {190, 3300})
        {
            using (var stream = new MemoryStream())
            {
                var writer = new BinaryWriter(stream);
                writer.Write(0x46464952); writer.Write(36+48000); writer.Write(0x45564157);
                writer.Write(0x20746d66); writer.Write(16); writer.Write(0x00010001);
                writer.Write(48000); writer.Write(96000); writer.Write(0x00100002);
                writer.Write(0x61746164); writer.Write(48000);
                for (int i=0;i<24000;i++)
                    writer.Write((short)(400 * Math.Sin(2*Math.PI*hz*i/48000) * Math.Min(1,Math.Min(i,23999-i)/1200.0)));
                stream.Position = 0;
                using (var player = new SoundPlayer(stream))
                {
                    player.Load(); player.Play(); Thread.Sleep(340);
                    lock (loop.Levels) Array.Copy(loop.Levels,a,6);
                    Console.WriteLine(hz + " " + string.Join(" ", Array.ConvertAll(a, x=>x.ToString("F4"))));
                    Thread.Sleep(360);
                }
            }
        }
        loop.Enable(false);
        Thread.Sleep(150);
        loop.Close();
        Console.WriteLine("Stopped " + loop.Levels[Peak(loop.Levels)]);
    }
}
