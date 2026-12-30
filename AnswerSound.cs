using System;
using System.IO;
using System.Media;

namespace DoubaoUsageMonitor;

/// <summary>
/// Built-in gentle two-note chime for "answer finished" notifications.
/// Synthesized into a small in-memory WAV so no external audio assets are needed.
/// </summary>
internal static class AnswerSound
{
    private static readonly object Gate = new();
    private static SoundPlayer? _player;

    public static void Preload()
    {
        try
        {
            lock (Gate)
            {
                EnsureLoaded();
            }
        }
        catch { }
    }

    public static void Play()
    {
        try
        {
            lock (Gate)
            {
                EnsureLoaded();
                _player!.Play();
            }
        }
        catch { }
    }

    private static void EnsureLoaded()
    {
        if (_player == null)
        {
            _player = new SoundPlayer(new MemoryStream(BuildWav()));
            _player.Load();
        }
    }

    private static byte[] BuildWav()
    {
        const int sampleRate = 44100;
        const double totalSeconds = 0.48;
        int count = (int)(sampleRate * totalSeconds);
        short[] pcm = new short[count];

        for (int i = 0; i < count; i++)
        {
            double t = i / (double)sampleRate;
            double v = 0.0;
            // soft ascending two-note chime: A5 -> D6, with a light bell harmonic
            v += Note(t, 0.00, 0.26, 880.00, 0.18);
            v += Note(t, 0.13, 0.35, 1174.66, 0.17);

            double tail = totalSeconds - t;
            if (tail < 0.03) v *= Math.Max(0, tail / 0.03);

            int s = (int)Math.Round(v * short.MaxValue);
            if (s > short.MaxValue) s = short.MaxValue;
            if (s < short.MinValue) s = short.MinValue;
            pcm[i] = (short)s;
        }

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        int dataBytes = pcm.Length * 2;
        bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(36 + dataBytes);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
        bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
        bw.Write(16);
        bw.Write((short)1);           // PCM
        bw.Write((short)1);           // mono
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);     // byte rate
        bw.Write((short)2);           // block align
        bw.Write((short)16);          // bits per sample
        bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
        bw.Write(dataBytes);
        foreach (short p in pcm) bw.Write(p);
        bw.Flush();
        return ms.ToArray();
    }

    private static double Note(double t, double start, double dur, double freq, double amp)
    {
        double x = t - start;
        if (x < 0 || x > dur) return 0;
        double attack = Math.Min(1.0, x / 0.008);
        double decay = Math.Exp(-x / 0.10);
        double w = 2 * Math.PI * freq * x;
        double tone = Math.Sin(w) + 0.22 * Math.Sin(2 * w);
        double fadeOut = Math.Min(1.0, (dur - x) / 0.04);
        return tone * attack * decay * fadeOut * amp;
    }
}