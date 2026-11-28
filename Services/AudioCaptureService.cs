using System.Numerics;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace OWHudVisualizer.Services;

/// <summary>
/// Captures real-time system audio via WASAPI Loopback and computes a smooth,
/// AGC-normalized logarithmic frequency spectrum tailored for the OW2 symmetric waveform.
/// </summary>
public class AudioCaptureService : IDisposable
{
    private const int FftSize = 2048;
    private const int SpectrumBands = 48;

    private readonly object _lock = new();
    private readonly float[] _ringBuffer = new float[FftSize];
    private int _ringPos;
    private readonly float[] _hannWindow = new float[FftSize];
    private readonly Complex[] _fftBuffer = new Complex[FftSize];
    private readonly float[] _smoothedBands = new float[SpectrumBands];
    private readonly float[] _outputBands = new float[SpectrumBands];

    private WasapiLoopbackCapture? _capture;
    private int _sampleRate = 48000;
    private float _agcPeak = 0.08f;
    private float _energyLevel;
    private long _lastAudioTicks;
    private bool _disposed;

    public float Sensitivity { get; set; } = 1.25f;
    public float Smoothing { get; set; } = 0.72f;
    public bool IsReceivingAudio => (DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastAudioTicks)) < TimeSpan.FromMilliseconds(400).Ticks && _energyLevel > 0.002f;
    public float EnergyLevel => _energyLevel;

    public AudioCaptureService()
    {
        for (int i = 0; i < FftSize; i++)
        {
            _hannWindow[i] = 0.5f * (1f - MathF.Cos(2f * MathF.PI * i / (FftSize - 1)));
        }
    }

    public void Start()
    {
        try
        {
            Stop();
            _capture = new WasapiLoopbackCapture();
            _sampleRate = _capture.WaveFormat.SampleRate;
            _capture.DataAvailable += OnDataAvailable;
            _capture.RecordingStopped += OnRecordingStopped;
            _capture.StartRecording();
        }
        catch
        {
            // Audio device might be unavailable; retry gracefully later
        }
    }

    public void Stop()
    {
        if (_capture != null)
        {
            try
            {
                _capture.DataAvailable -= OnDataAvailable;
                _capture.RecordingStopped -= OnRecordingStopped;
                _capture.StopRecording();
                _capture.Dispose();
            }
            catch { }
            _capture = null;
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (_disposed) return;
        // Re-attach if default audio output device changed
        Task.Delay(1200).ContinueWith(_ =>
        {
            if (!_disposed) Start();
        });
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0 || _capture == null) return;

        var wf = _capture.WaveFormat;
        int channels = Math.Max(1, wf.Channels);
        int bytesPerSample = wf.BitsPerSample / 8;
        if (bytesPerSample <= 0) return;

        int frameSize = channels * bytesPerSample;
        int frames = e.BytesRecorded / frameSize;
        if (frames <= 0) return;

        float peak = 0f;

        lock (_lock)
        {
            for (int f = 0; f < frames; f++)
            {
                float mono = 0f;
                int offset = f * frameSize;

                if (wf.Encoding == WaveFormatEncoding.IeeeFloat && bytesPerSample == 4)
                {
                    for (int c = 0; c < channels; c++)
                        mono += BitConverter.ToSingle(e.Buffer, offset + c * 4);
                    mono /= channels;
                }
                else if (bytesPerSample == 2)
                {
                    for (int c = 0; c < channels; c++)
                        mono += BitConverter.ToInt16(e.Buffer, offset + c * 2) / 32768f;
                    mono /= channels;
                }

                float abs = MathF.Abs(mono);
                if (abs > peak) peak = abs;

                _ringBuffer[_ringPos] = mono;
                _ringPos = (_ringPos + 1) % FftSize;
            }
        }

        if (peak > 0.0004f)
        {
            Interlocked.Exchange(ref _lastAudioTicks, DateTime.UtcNow.Ticks);
        }
    }

    /// <summary>
    /// Computes the latest 48-band spectrum (0..100 integers) for streaming to the HUD.
    /// </summary>
    public int[] SampleSpectrum()
    {
        bool silent = (DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastAudioTicks)) > TimeSpan.FromMilliseconds(220).Ticks;

        lock (_lock)
        {
            if (silent)
            {
                _energyLevel *= 0.82f;
                for (int i = 0; i < SpectrumBands; i++)
                {
                    _smoothedBands[i] *= 0.78f;
                    _outputBands[i] = _smoothedBands[i];
                }
                return ConvertToIntArray(_outputBands);
            }

            int pos = _ringPos;
            for (int i = 0; i < FftSize; i++)
            {
                float s = _ringBuffer[(pos + i) % FftSize] * _hannWindow[i];
                _fftBuffer[i] = new Complex(s, 0);
            }
        }

        ComputeFftInPlace(_fftBuffer);

        int half = FftSize / 2;
        float minFreq = 42f;
        float maxFreq = MathF.Min(13500f, _sampleRate * 0.45f);
        float logMin = MathF.Log10(minFreq);
        float logMax = MathF.Log10(maxFreq);

        float framePeak = 0.0001f;
        float sumEnergy = 0f;
        Span<float> rawBands = stackalloc float[SpectrumBands];

        for (int b = 0; b < SpectrumBands; b++)
        {
            float t0 = (float)b / SpectrumBands;
            float t1 = (float)(b + 1) / SpectrumBands;
            float f0 = MathF.Pow(10f, logMin + (logMax - logMin) * t0);
            float f1 = MathF.Pow(10f, logMin + (logMax - logMin) * t1);

            int bin0 = Math.Clamp((int)(f0 * FftSize / _sampleRate), 1, half - 1);
            int bin1 = Math.Clamp((int)(f1 * FftSize / _sampleRate), bin0, half - 1);

            float maxMag = 0f;
            for (int k = bin0; k <= bin1; k++)
            {
                float mag = (float)_fftBuffer[k].Magnitude / (FftSize * 0.5f);
                if (mag > maxMag) maxMag = mag;
            }

            // Gentle treble compensation so highs sparkle like the OW2 reference
            float tilt = 0.72f + 0.85f * t0;
            float val = MathF.Pow(maxMag * tilt, 0.68f);
            rawBands[b] = val;
            if (val > framePeak) framePeak = val;
            sumEnergy += val;
        }

        // Smooth Automatic Gain Control (AGC)
        if (framePeak > _agcPeak)
            _agcPeak = _agcPeak * 0.65f + framePeak * 0.35f;
        else
            _agcPeak = MathF.Max(0.035f, _agcPeak * 0.992f + framePeak * 0.008f);

        float norm = (1f / MathF.Max(0.04f, _agcPeak)) * Math.Clamp(Sensitivity, 0.3f, 3.0f);
        float smooth = Math.Clamp(Smoothing, 0.1f, 0.92f);
        float attack = 1f - smooth * 0.55f; // snappy rise
        float decay = 1f - smooth;          // silky fall

        for (int b = 0; b < SpectrumBands; b++)
        {
            // Light neighbor blending for organic waveform silhouette
            float prev = b > 0 ? rawBands[b - 1] : rawBands[b];
            float next = b < SpectrumBands - 1 ? rawBands[b + 1] : rawBands[b];
            float blended = rawBands[b] * 0.68f + (prev + next) * 0.16f;
            float target = Math.Clamp(blended * norm, 0f, 1f);

            float cur = _smoothedBands[b];
            _smoothedBands[b] = target > cur
                ? cur + (target - cur) * attack
                : cur + (target - cur) * decay;
            _outputBands[b] = _smoothedBands[b];
        }

        _energyLevel = Math.Clamp((sumEnergy / SpectrumBands) * norm, 0f, 1f);
        return ConvertToIntArray(_outputBands);
    }

    private static int[] ConvertToIntArray(float[] bands)
    {
        var result = new int[bands.Length];
        for (int i = 0; i < bands.Length; i++)
            result[i] = Math.Clamp((int)MathF.Round(bands[i] * 100f), 0, 100);
        return result;
    }

    private static void ComputeFftInPlace(Complex[] buffer)
    {
        int n = buffer.Length;
        int bits = (int)Math.Log2(n);

        for (int j = 1, i = 0; j < n; j++)
        {
            int bit = n >> 1;
            for (; (i & bit) != 0; bit >>= 1) i ^= bit;
            i ^= bit;
            if (j < i) (buffer[j], buffer[i]) = (buffer[i], buffer[j]);
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2.0 * Math.PI / len;
            var wlen = new Complex(Math.Cos(ang), Math.Sin(ang));
            for (int i = 0; i < n; i += len)
            {
                var w = Complex.One;
                int half = len >> 1;
                for (int j = 0; j < half; j++)
                {
                    var u = buffer[i + j];
                    var v = buffer[i + j + half] * w;
                    buffer[i + j] = u + v;
                    buffer[i + j + half] = u - v;
                    w *= wlen;
                }
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        Stop();
    }
}
