using System;

namespace Imlight.Setup;

internal sealed class PolyphonicAudioMixer {

    internal const int OUTPUT_SAMPLE_RATE = 48000;
    internal const int OUTPUT_CHANNELS = 2;
    internal const int MAX_VOICES = 6;
    private const int DRAIN_SLOTS = 2;
    private const int DEFAULT_STEAL_FADE_FRAMES = 576;
    private const double NOMINAL_HEADROOM = 0.85;
    private const double LIMITER_THRESHOLD = 0.86;
    private const double LIMITER_HEADROOM = 0.12;

    private struct VoiceSlot {
        public bool Active;
        public UiSoundCue Cue;
        public UiSoundCategory Category;
        public int Priority;
        public float[] Samples;
        public int SourceChannels;
        public int SourceFrames;
        public double ReadPos;
        public double StepRate;
        public double Gain;
        public long Order;
        public int FadeTotalFrames;
        public int FadeRemainingFrames;
    }

    private readonly object _gate = new();
    private readonly VoiceSlot[] _voices = new VoiceSlot[MAX_VOICES];
    private readonly VoiceSlot[] _drains = new VoiceSlot[DRAIN_SLOTS];
    private long _nextOrder;
    private int _drainCursor;

    internal int ActiveVoiceCount {
        get {
            lock (_gate) {
                var count = 0;
                for (var i = 0; i < _voices.Length; i++) {
                    if (_voices[i].Active) {
                        count++;
                    }
                }

                return count;
            }
        }
    }

    internal bool HasActiveAudio {
        get {
            lock (_gate) {
                for (var i = 0; i < _voices.Length; i++) {
                    if (_voices[i].Active) {
                        return true;
                    }
                }

                for (var i = 0; i < _drains.Length; i++) {
                    if (_drains[i].Active) {
                        return true;
                    }
                }

                return false;
            }
        }
    }

    internal int StealCount { get; private set; }
    internal int DropCount { get; private set; }

    internal static float[] DecodePcm16Normalized(byte[] wav, int dataOffset, int dataLength, int channels) {
        var totalSamples = dataLength / 2;
        var result = new float[totalSamples];
        var pos = dataOffset;
        for (var i = 0; i < totalSamples; i++) {
            var sample = (short)(wav[pos] | (wav[pos + 1] << 8));
            result[i] = sample / 32768.0f;
            pos += 2;
        }

        return result;
    }

    internal bool Trigger(
        UiSoundCue cue,
        UiSoundCategory category,
        int priority,
        float[] samples,
        int sourceSampleRate,
        int sourceChannels,
        double gain,
        double pitchFactor) {
        if (samples.Length == 0 || sourceSampleRate <= 0 || sourceChannels is not (1 or 2) || gain <= 0.0005) {
            return false;
        }

        var sourceFrames = samples.Length / sourceChannels;
        if (sourceFrames <= 0) {
            return false;
        }

        var clampedPitch = Math.Clamp(pitchFactor, 0.85, 1.15);
        var stepRate = (sourceSampleRate / (double)OUTPUT_SAMPLE_RATE) * clampedPitch;

        lock (_gate) {
            var targetIdx = -1;
            for (var i = 0; i < _voices.Length; i++) {
                if (!_voices[i].Active) {
                    targetIdx = i;
                    break;
                }
            }

            if (targetIdx < 0) {
                var victimIdx = -1;
                var victimPriority = int.MaxValue;
                var victimOrder = long.MaxValue;
                for (var i = 0; i < _voices.Length; i++) {
                    var v = _voices[i];
                    if (v.Priority > priority) {
                        continue;
                    }

                    if (v.Priority < victimPriority || (v.Priority == victimPriority && v.Order < victimOrder)) {
                        victimPriority = v.Priority;
                        victimOrder = v.Order;
                        victimIdx = i;
                    }
                }

                if (victimIdx < 0) {
                    DropCount++;
                    return false;
                }

                var stolen = _voices[victimIdx];
                stolen.FadeTotalFrames = DEFAULT_STEAL_FADE_FRAMES;
                stolen.FadeRemainingFrames = DEFAULT_STEAL_FADE_FRAMES;
                _drains[_drainCursor] = stolen;
                _drainCursor = (_drainCursor + 1) % _drains.Length;
                targetIdx = victimIdx;
                StealCount++;
            }

            _voices[targetIdx] = new VoiceSlot {
                Active = true,
                Cue = cue,
                Category = category,
                Priority = priority,
                Samples = samples,
                SourceChannels = sourceChannels,
                SourceFrames = sourceFrames,
                ReadPos = 0.0,
                StepRate = stepRate,
                Gain = Math.Clamp(gain, 0.0, 1.0),
                Order = ++_nextOrder,
                FadeTotalFrames = 0,
                FadeRemainingFrames = 0,
            };
            return true;
        }
    }

    internal void FadeOutCategory(UiSoundCategory category, double fadeMs = 10.0) {
        var fadeFrames = Math.Max(1, (int)Math.Round(OUTPUT_SAMPLE_RATE * Math.Clamp(fadeMs, 1.0, 50.0) / 1000.0));
        lock (_gate) {
            for (var i = 0; i < _voices.Length; i++) {
                if (_voices[i].Active && _voices[i].Category == category) {
                    if (_voices[i].FadeRemainingFrames <= 0 || _voices[i].FadeRemainingFrames > fadeFrames) {
                        _voices[i].FadeTotalFrames = fadeFrames;
                        _voices[i].FadeRemainingFrames = fadeFrames;
                    }
                }
            }
        }
    }

    internal void ClearAllImmediate() {
        lock (_gate) {
            Array.Clear(_voices);
            Array.Clear(_drains);
        }
    }

    internal void ResetStatsForTests() {
        lock (_gate) {
            StealCount = 0;
            DropCount = 0;
        }
    }

    internal bool RenderFramesArray(short[] outputInterleavedStereo, int frameCount) => RenderFrames(outputInterleavedStereo, frameCount);

    internal bool RenderFrames(Span<short> outputInterleavedStereo, int frameCount) {
        if (frameCount <= 0 || outputInterleavedStereo.Length < frameCount * OUTPUT_CHANNELS) {
            return false;
        }

        lock (_gate) {
            var anyActive = false;
            for (var f = 0; f < frameCount; f++) {
                var sumL = 0.0;
                var sumR = 0.0;

                for (var i = 0; i < _voices.Length; i++) {
                    if (_voices[i].Active) {
                        MixVoiceFrame(ref _voices[i], ref sumL, ref sumR);
                        if (_voices[i].Active) {
                            anyActive = true;
                        }
                    }
                }

                for (var i = 0; i < _drains.Length; i++) {
                    if (_drains[i].Active) {
                        MixVoiceFrame(ref _drains[i], ref sumL, ref sumR);
                        if (_drains[i].Active) {
                            anyActive = true;
                        }
                    }
                }

                var outL = SoftLimit(sumL * NOMINAL_HEADROOM);
                var outR = SoftLimit(sumR * NOMINAL_HEADROOM);
                var idx = f * OUTPUT_CHANNELS;
                outputInterleavedStereo[idx] = (short)Math.Clamp((int)Math.Round(outL * 32767.0), short.MinValue, short.MaxValue);
                outputInterleavedStereo[idx + 1] = (short)Math.Clamp((int)Math.Round(outR * 32767.0), short.MinValue, short.MaxValue);
            }

            return anyActive;
        }
    }

    private static void MixVoiceFrame(ref VoiceSlot voice, ref double sumL, ref double sumR) {
        var pos = voice.ReadPos;
        var i1 = (int)Math.Floor(pos);
        if (i1 >= voice.SourceFrames) {
            voice.Active = false;
            return;
        }

        var env = 1.0;
        if (voice.FadeTotalFrames > 0) {
            if (voice.FadeRemainingFrames <= 0) {
                voice.Active = false;
                return;
            }

            env = voice.FadeRemainingFrames / (double)voice.FadeTotalFrames;
            voice.FadeRemainingFrames--;
            if (voice.FadeRemainingFrames <= 0) {
                voice.Active = false;
            }
        }

        var t = pos - i1;
        var i0 = i1 > 0 ? i1 - 1 : 0;
        var i2 = i1 + 1 < voice.SourceFrames ? i1 + 1 : voice.SourceFrames - 1;
        var i3 = i1 + 2 < voice.SourceFrames ? i1 + 2 : voice.SourceFrames - 1;
        var gain = voice.Gain * env;

        if (voice.SourceChannels == 1) {
            var v = CubicHermite(voice.Samples[i0], voice.Samples[i1], voice.Samples[i2], voice.Samples[i3], t) * gain;
            sumL += v;
            sumR += v;
        }
        else {
            var vL = CubicHermite(voice.Samples[i0 * 2], voice.Samples[i1 * 2], voice.Samples[i2 * 2], voice.Samples[i3 * 2], t) * gain;
            var vR = CubicHermite(voice.Samples[i0 * 2 + 1], voice.Samples[i1 * 2 + 1], voice.Samples[i2 * 2 + 1], voice.Samples[i3 * 2 + 1], t) * gain;
            sumL += vL;
            sumR += vR;
        }

        voice.ReadPos = pos + voice.StepRate;
        if (voice.ReadPos >= voice.SourceFrames) {
            voice.Active = false;
        }
    }

    private static double CubicHermite(float y0, float y1, float y2, float y3, double t) {
        var t2 = t * t;
        var t3 = t2 * t;
        return 0.5 * (
            (2.0 * y1)
            + (-y0 + y2) * t
            + (2.0 * y0 - 5.0 * y1 + 4.0 * y2 - y3) * t2
            + (-y0 + 3.0 * y1 - 3.0 * y2 + y3) * t3);
    }

    internal static double SoftLimit(double x) {
        var abs = Math.Abs(x);
        if (abs <= LIMITER_THRESHOLD) {
            return x;
        }

        var limited = LIMITER_THRESHOLD + LIMITER_HEADROOM * Math.Tanh((abs - LIMITER_THRESHOLD) / LIMITER_HEADROOM);
        return x < 0.0 ? -limited : limited;
    }

}
