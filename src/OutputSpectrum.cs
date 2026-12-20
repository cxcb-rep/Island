using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

// One capture stream for the overlay and its settings preview.
sealed class OutputSpectrum
{
    readonly AutoResetEvent changed = new AutoResetEvent(false);
    volatile bool enabled, closed;
    Thread worker;
    internal readonly double[] Levels = new double[6];

    public void Enable(bool value)
    {
        if (closed || enabled == value) return;
        enabled = value;
        if (worker == null)
        {
            worker = new Thread(Run) { IsBackground = true, Name = "Island WASAPI" };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
        }
        changed.Set();
    }

    public void Close()
    {
        closed = true;
        changed.Set();
        if (worker != null) worker.Join(350);
    }

    void Clear() { lock (Levels) Array.Clear(Levels, 0, Levels.Length); }

    void Run()
    {
        while (!closed)
        {
            if (!enabled) { changed.WaitOne(); continue; }
            try { Capture(); }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                Clear();
                if (enabled && !closed) changed.WaitOne(1500);
            }
            Clear();
        }
    }

    static void Release(object obj) { if (obj != null) Marshal.ReleaseComObject(obj); }

    static string DefaultId(Devices devices)
    {
        Device device;
        devices.GetDefaultAudioEndpoint(0, 1, out device);
        try { string id; device.GetId(out id); return id; }
        finally { Release(device); }
    }

    void Capture()
    {
        var devices = (Devices)Activator.CreateInstance(Type.GetTypeFromCLSID(
            new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
        Device device = null;
        Client client = null;
        Reader reader = null;
        IntPtr format = IntPtr.Zero;
        try
        {
            devices.GetDefaultAudioEndpoint(0, 1, out device); // render, multimedia
            string id;
            device.GetId(out id);
            Guid iid = typeof(Client).GUID;
            device.Activate(ref iid, 23, IntPtr.Zero, out client);
            client.GetMixFormat(out format);
            int tag = (ushort)Marshal.ReadInt16(format);
            int channels = Marshal.ReadInt16(format, 2), rate = Marshal.ReadInt32(format, 4);
            int stride = Marshal.ReadInt16(format, 12), bits = Marshal.ReadInt16(format, 14);
            if (tag == 65534 && Marshal.ReadInt16(format, 16) >= 22)
                tag = Marshal.ReadInt32(format, 24);
            bool floating = tag == 3 && bits == 32;
            if (channels < 1 || rate < 8000 || stride != channels * (bits / 8) ||
                !(floating || (tag == 1 && (bits == 16 || bits == 24 || bits == 32))))
                throw new NotSupportedException("Unsupported WASAPI format");
            client.Initialize(0, 0x20000, 1000000, 0, format, IntPtr.Zero); // shared loopback
            iid = typeof(Reader).GUID;
            client.GetService(ref iid, out reader);
            var fft = new SpectrumBands(rate);
            var buffer = new byte[rate / 8 * stride];
            var timer = Stopwatch.StartNew();
            long last = 0, check = 0;
            client.Start();
            while (enabled && !closed)
            {
                if (timer.ElapsedMilliseconds - check >= 1000)
                {
                    if (DefaultId(devices) != id) break;
                    check = timer.ElapsedMilliseconds;
                }
                bool received = false;
                uint frames;
                while (enabled && !closed)
                {
                    reader.GetNextPacketSize(out frames);
                    if (frames == 0) break;
                    IntPtr data;
                    uint flags;
                    reader.GetBuffer(out data, out frames, out flags, IntPtr.Zero, IntPtr.Zero);
                    try
                    {
                        if ((flags & 1) != 0) fft.Reset();
                        bool silent = (flags & 2) != 0;
                        if (!silent) Marshal.Copy(data, buffer, 0, checked((int)frames * stride));
                        for (int j = 0; j < frames; j++)
                        {
                            int offset = j * stride;
                            double l = silent ? 0 : Sample(buffer, offset, floating, bits);
                            double r = silent || channels < 2 ? l : Sample(buffer, offset + bits / 8, floating, bits);
                            fft.Add(l, r);
                        }
                        received |= frames != 0;
                    }
                    finally { reader.ReleaseBuffer(frames); }
                }
                if (received)
                {
                    last = timer.ElapsedMilliseconds;
                    fft.Calculate(Levels);
                }
                else if (timer.ElapsedMilliseconds - last > 80) { Clear(); fft.Reset(); }
                changed.WaitOne(16);
            }
            client.Stop();
        }
        finally
        {
            if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format);
            Release(reader); Release(client); Release(device); Release(devices);
        }
    }

    static double Sample(byte[] b, int i, bool floating, int bits)
    {
        if (floating) return BitConverter.ToSingle(b, i);
        if (bits == 16) return BitConverter.ToInt16(b, i) / 32768.0;
        if (bits == 24) return ((b[i] << 8) | (b[i+1] << 16) | (b[i+2] << 24)) / 2147483648.0;
        return BitConverter.ToInt32(b, i) / 2147483648.0;
    }

    // COM slot order follows mmdeviceapi.h and audioclient.h.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Devices
    {
        void EnumAudioEndpoints();
        void GetDefaultAudioEndpoint(int flow, int role, out Device device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Device
    {
        void Activate(ref Guid iid, int context, IntPtr args, out Client client);
        void OpenPropertyStore();
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Client
    {
        void Initialize(int mode, uint flags, long duration, long period, IntPtr format, IntPtr session);
        void GetBufferSize();
        void GetStreamLatency();
        void GetCurrentPadding();
        void IsFormatSupported();
        void GetMixFormat(out IntPtr format);
        void GetDevicePeriod();
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle();
        void GetService(ref Guid iid, out Reader reader);
    }
    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Reader
    {
        void GetBuffer(out IntPtr data, out uint frames, out uint flags, IntPtr devicePos, IntPtr time);
        void ReleaseBuffer(uint frames);
        void GetNextPacketSize(out uint frames);
    }
}

sealed class SpectrumBands
{
    readonly int n;
    readonly double[] left, right, real, imag, window, cos, sin;
    readonly int[] reverse, band;
    readonly double[] power = new double[6];
    int next;

    public SpectrumBands(int rate)
    {
        n = rate > 96000 ? 8192 : rate > 48000 ? 4096 : 2048;
        left = new double[n]; right = new double[n];
        real = new double[n]; imag = new double[n];
        window = new double[n]; cos = new double[n]; sin = new double[n];
        reverse = new int[n]; band = new int[n/2];
        int[] edges = { 120, 300, 800, 2000, 5000 };
        for (int i = 0; i < n; i++)
        {
            double angle = 2 * Math.PI * i / n;
            cos[i] = Math.Cos(angle); sin[i] = -Math.Sin(angle);
            window[i] = .5 - .5 * cos[i];
            reverse[i] = (reverse[i >> 1] >> 1) | ((i & 1) * (n >> 1));
            if (i < n/2)
                foreach (int edge in edges) if (i * (double)rate / n >= edge) band[i]++;
        }
    }

    public void Reset() { Array.Clear(left, 0, n); Array.Clear(right, 0, n); }
    public void Add(double l, double r)
    {
        left[next] = l; right[next] = r;
        next = (next + 1) & (n - 1);
    }

    public void Calculate(double[] levels)
    {
        // Pack stereo into one complex FFT. Sum mirrored bins so opposite phases don't cancel.
        for (int i = 0; i < n; i++)
        {
            int j = (next + i) & (n - 1);
            real[reverse[i]] = left[j] * window[i];
            imag[reverse[i]] = right[j] * window[i];
        }
        for (int step = 1; step < n; step *= 2)
        {
            int stride = n / (2 * step);
            for (int start = 0; start < n; start += 2 * step)
                for (int j = 0; j < step; j++)
                {
                    int a = start + j, b = a + step, k = j * stride;
                    double x = cos[k]*real[b] - sin[k]*imag[b];
                    double y = sin[k]*real[b] + cos[k]*imag[b];
                    real[b] = real[a] - x; imag[b] = imag[a] - y;
                    real[a] += x; imag[a] += y;
                }
        }
        Array.Clear(power, 0, 6);
        for (int i = 1; i < n/2; i++)
        {
            int j = n - i;
            power[band[i]] += real[i]*real[i] + imag[i]*imag[i] + real[j]*real[j] + imag[j]*imag[j];
        }
        lock (levels)
            for (int i = 0; i < 6; i++)
            {
                double db = 10 * Math.Log10(power[i] / (.375 * n * n) + 1e-12);
                double level = Math.Max(0, Math.Min(1, (db + 68 + i * 1.6) / 60));
                levels[i] = double.IsNaN(level) ? 0 : level * level;
            }
    }
}
