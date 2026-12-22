using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile;

/// <summary>
/// Zero-allocation 44.1 kHz mono PCM synthesizer shared by Android (<c>AudioTrack</c>) and
/// iOS (<c>AVAudioEngine</c>/<c>AVAudioPlayerNode</c>) device feature services.
/// </summary>
public static class MobileSynthAudioGenerator
{
    /// <summary>Standard CD-quality mono PCM sample rate (44.1 kHz).</summary>
    public const int SampleRate = 44_100;

    /// <summary>Total sample count for the one-shot 3-note chime preset (600 ms = 26,460 samples).</summary>
    public const int ChimeSampleCount = (SampleRate / 5) * 3;

    /// <summary>Exact seamless 2.0-second loop length for the 8-note melody preset (88,200 samples).</summary>
    public const int MelodyLoopSampleCount = (SampleRate / 4) * 8;

    /// <summary>Exact seamless 4.0-second loop length for the breathing ambient Cmaj7 chord pad (176,400 samples).</summary>
    public const int AmbientPadLoopSampleCount = SampleRate * 4;

    private static readonly float[] s_melodyNotesHz =
    [
        523.25f, // C5
        659.25f, // E5
        783.99f, // G5
        1046.50f, // C6
        783.99f, // G5
        659.25f, // E5
        587.33f, // D5
        659.25f  // E5
    ];

    private static readonly float[] s_padChordHz = [261.63f, 329.63f, 392.00f, 493.88f]; // Cmaj7
    private static readonly float[] s_chimeNotesHz = [659.25f, 987.77f, 1318.51f]; // E5 -> B5 -> E6

    /// <summary>Returns the canonical pre-rendered buffer length in samples for <paramref name="preset"/>.</summary>
    public static int GetCanonicalSampleCount(MobileAudioPreset preset) => preset switch
    {
        MobileAudioPreset.Chime => ChimeSampleCount,
        MobileAudioPreset.AmbientPad => AmbientPadLoopSampleCount,
        _ => MelodyLoopSampleCount
    };

    /// <summary>Fills <paramref name="destination"/> with normalized float32 PCM samples in <c>[-1, 1]</c>.</summary>
    public static void FillFloatSamples(MobileAudioPreset preset, Span<float> destination, long startSampleIndex = 0)
    {
        if (destination.IsEmpty)
        {
            return;
        }

        switch (preset)
        {
            case MobileAudioPreset.Chime:
                FillChimeFloat(destination, startSampleIndex);
                break;
            case MobileAudioPreset.AmbientPad:
                FillAmbientPadFloat(destination, startSampleIndex);
                break;
            default:
                FillMelodyFloat(destination, startSampleIndex);
                break;
        }
    }

    /// <summary>Fills <paramref name="destination"/> with signed 16-bit PCM samples.</summary>
    public static void FillPcm16Samples(MobileAudioPreset preset, Span<short> destination, long startSampleIndex = 0)
    {
        if (destination.IsEmpty)
        {
            return;
        }

        const int stackChunk = 512;
        Span<float> tmp = stackalloc float[stackChunk];
        var offset = 0;
        while (offset < destination.Length)
        {
            var count = Math.Min(stackChunk, destination.Length - offset);
            var slice = tmp.Slice(0, count);
            FillFloatSamples(preset, slice, startSampleIndex + offset);
            for (var i = 0; i < count; i++)
            {
                destination[offset + i] = (short)Math.Clamp((int)(slice[i] * short.MaxValue), short.MinValue, short.MaxValue);
            }

            offset += count;
        }
    }

    private static void FillMelodyFloat(Span<float> dst, long startSampleIndex)
    {
        const int noteSamples = SampleRate / 4; // 250ms per note
        const float gain = 18_000f / short.MaxValue;
        for (var i = 0; i < dst.Length; i++)
        {
            var globalIdx = startSampleIndex + i;
            var noteIdx = (int)((globalIdx / noteSamples) % s_melodyNotesHz.Length);
            if (noteIdx < 0)
            {
                noteIdx += s_melodyNotesHz.Length;
            }

            var posInNote = (int)(globalIdx % noteSamples);
            if (posInNote < 0)
            {
                posInNote += noteSamples;
            }

            var tNote = (float)posInNote / noteSamples;
            var env = tNote < 0.04f ? (tNote / 0.04f) : MathF.Exp(-(tNote - 0.04f) * 3.8f);
            var freq = s_melodyNotesHz[noteIdx];
            var t = (float)globalIdx / SampleRate;
            var wave = (0.72f * MathF.Sin(2f * MathF.PI * freq * t))
                     + (0.22f * MathF.Sin(2f * MathF.PI * freq * 2f * t))
                     + (0.06f * MathF.Sin(2f * MathF.PI * freq * 3f * t));
            dst[i] = Math.Clamp(wave * env * gain, -1f, 1f);
        }
    }

    private static void FillAmbientPadFloat(Span<float> dst, long startSampleIndex)
    {
        const float gain = 14_000f / short.MaxValue;
        for (var i = 0; i < dst.Length; i++)
        {
            var globalIdx = startSampleIndex + i;
            var t = (float)globalIdx / SampleRate;
            // 0.5 Hz LFO completes exactly 2 full cycles across the 4.0s loop buffer for click-free looping.
            var lfo = 0.65f + (0.35f * MathF.Sin(2f * MathF.PI * 0.5f * t));
            var sum = 0f;
            for (var n = 0; n < s_padChordHz.Length; n++)
            {
                sum += MathF.Sin(2f * MathF.PI * s_padChordHz[n] * t);
            }

            dst[i] = Math.Clamp((sum / s_padChordHz.Length) * lfo * gain, -1f, 1f);
        }
    }

    private static void FillChimeFloat(Span<float> dst, long startSampleIndex)
    {
        const int noteLen = SampleRate / 5; // 200ms per note
        const float gain = 20_000f / short.MaxValue;
        for (var i = 0; i < dst.Length; i++)
        {
            var idx = startSampleIndex + i;
            if (idx < 0 || idx >= ChimeSampleCount)
            {
                dst[i] = 0f;
                continue;
            }

            var nIdx = Math.Min(s_chimeNotesHz.Length - 1, (int)(idx / noteLen));
            var localT = (float)(idx % noteLen) / noteLen;
            var env = localT < 0.03f ? (localT / 0.03f) : MathF.Exp(-(localT - 0.03f) * 4.5f);
            var t = (float)idx / SampleRate;
            var freq = s_chimeNotesHz[nIdx];
            var wave = (0.8f * MathF.Sin(2f * MathF.PI * freq * t))
                     + (0.2f * MathF.Sin(2f * MathF.PI * freq * 2f * t));
            dst[i] = Math.Clamp(wave * env * gain, -1f, 1f);
        }
    }
}
