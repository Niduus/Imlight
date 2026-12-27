using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Imlight.Setup;

internal interface IWaveOutNative {
    uint Open(out IntPtr phwo, uint uDeviceID, IntPtr pwfx, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);
    uint PrepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);
    uint Write(IntPtr hwo, IntPtr pwh, uint cbwh);
    uint UnprepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);
    uint Reset(IntPtr hwo);
    uint Close(IntPtr hwo);
    uint ReadHeaderFlags(IntPtr pwh);
}

internal sealed class WaveOutAudioSink : IDisposable {

    internal const int BUFFER_COUNT = 4;
    internal const int BUFFER_FRAMES = 960;
    internal const double BUFFER_DURATION_MS = (BUFFER_FRAMES * 1000.0) / PolyphonicAudioMixer.OUTPUT_SAMPLE_RATE;
    internal const double QUEUED_DEPTH_MS = BUFFER_COUNT * BUFFER_DURATION_MS;
    private const int IDLE_CLOSE_MS = 5000;
    private const int DEFAULT_JOIN_TIMEOUT_MS = 1500;
    private const uint CALLBACK_EVENT = 0x00050000;
    internal const uint WHDR_DONE = 0x00000001;
    internal const uint WHDR_PREPARED = 0x00000002;
    internal const uint WAVERR_STILLPLAYING = 33;
    private const uint WAVE_MAPPER = unchecked((uint)-1);

    [StructLayout(LayoutKind.Sequential)]
    internal struct WAVEFORMATEX {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct WAVEHDR {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    internal static IWaveOutNative CreateDelegateNative(
        Func<uint> onOpen,
        Func<int, uint> onPrepare,
        Func<int, uint> onWrite,
        Func<int, uint> onUnprepare,
        Func<uint> onReset,
        Func<uint> onClose,
        Func<uint> onReadFlags)
        => new DelegateWaveOutNative(onOpen, onPrepare, onWrite, onUnprepare, onReset, onClose, onReadFlags);

    private sealed class DelegateWaveOutNative(
        Func<uint> onOpen,
        Func<int, uint> onPrepare,
        Func<int, uint> onWrite,
        Func<int, uint> onUnprepare,
        Func<uint> onReset,
        Func<uint> onClose,
        Func<uint> onReadFlags) : IWaveOutNative {
        private int _prepCalls;
        private int _writeCalls;
        private int _unprepCalls;
        public uint Open(out IntPtr phwo, uint uDeviceID, IntPtr pwfx, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen) {
            var res = onOpen();
            phwo = res == 0 ? new IntPtr(0x1234) : IntPtr.Zero;
            return res;
        }
        public uint PrepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh) => onPrepare(Interlocked.Increment(ref _prepCalls));
        public uint Write(IntPtr hwo, IntPtr pwh, uint cbwh) => onWrite(Interlocked.Increment(ref _writeCalls));
        public uint UnprepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh) => onUnprepare(Interlocked.Increment(ref _unprepCalls));
        public uint Reset(IntPtr hwo) => onReset();
        public uint Close(IntPtr hwo) => onClose();
        public uint ReadHeaderFlags(IntPtr pwh) => onReadFlags();
    }

    private sealed class WinMmWaveOutNative : IWaveOutNative {
        public uint Open(out IntPtr phwo, uint uDeviceID, IntPtr pwfx, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen)
            => waveOutOpen(out phwo, uDeviceID, pwfx, dwCallback, dwInstance, fdwOpen);
        public uint PrepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh) => waveOutPrepareHeader(hwo, pwh, cbwh);
        public uint Write(IntPtr hwo, IntPtr pwh, uint cbwh) => waveOutWrite(hwo, pwh, cbwh);
        public uint UnprepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh) => waveOutUnprepareHeader(hwo, pwh, cbwh);
        public uint Reset(IntPtr hwo) => waveOutReset(hwo);
        public uint Close(IntPtr hwo) => waveOutClose(hwo);
        public uint ReadHeaderFlags(IntPtr pwh) => Marshal.PtrToStructure<WAVEHDR>(pwh).dwFlags;
    }

    private sealed class PinnedBuffer : IDisposable {
        public readonly short[] Samples;
        public readonly GCHandle SamplesHandle;
        public readonly IntPtr HeaderPtr;
        public bool InFlight;
        public bool Prepared;
        public bool Disposed;

        public PinnedBuffer() {
            Samples = new short[BUFFER_FRAMES * PolyphonicAudioMixer.OUTPUT_CHANNELS];
            SamplesHandle = GCHandle.Alloc(Samples, GCHandleType.Pinned);
            HeaderPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WAVEHDR>());
            WriteHeader(0);
        }

        public void WriteHeader(uint flags) {
            var hdr = new WAVEHDR {
                lpData = SamplesHandle.AddrOfPinnedObject(),
                dwBufferLength = (uint)(Samples.Length * sizeof(short)),
                dwFlags = flags,
            };
            Marshal.StructureToPtr(hdr, HeaderPtr, false);
        }

        public void Dispose() {
            if (Disposed) {
                return;
            }

            Disposed = true;
            if (SamplesHandle.IsAllocated) {
                SamplesHandle.Free();
            }

            if (HeaderPtr != IntPtr.Zero) {
                Marshal.FreeHGlobal(HeaderPtr);
            }
        }
    }

    private readonly PolyphonicAudioMixer _mixer;
    private readonly IWaveOutNative _native;
    private readonly int _idleCloseMs;
    private readonly int _joinTimeoutMs;
    private readonly object _stateGate = new();
    private readonly AutoResetEvent _wakeSignal = new(false);
    private readonly EventWaitHandle _waveDoneEvent = new(false, EventResetMode.AutoReset);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private Thread? _thread;
    private IntPtr _hWaveOut = IntPtr.Zero;
    private PinnedBuffer[]? _buffers;
    // WinMM may retain the callback event after a failed waveOutClose. Keep a
    // quarantined event strongly rooted for process lifetime; never reopen that sink.
    private static readonly System.Collections.Concurrent.ConcurrentBag<EventWaitHandle> s_quarantinedCallbacks = new();
    private volatile bool _quarantined;
    internal bool IsQuarantined => _quarantined;
    private volatile bool _disposed;
    private volatile bool _flushRequested;
    private long _lastTriggerTicks;

    internal double LastOnsetLatencyMs { get; private set; }
    internal double ColdStartOpenMs { get; private set; }
    internal int UnderrunCount { get; private set; }
    internal long BuffersWritten { get; private set; }
    internal int PrepareErrorCount { get; private set; }
    internal int WriteErrorCount { get; private set; }
    internal int ResetErrorCount { get; private set; }
    internal int UnprepareErrorCount { get; private set; }
    internal int CloseErrorCount { get; private set; }
    internal int LeakedBuffersOnDriverOwnershipCount { get; private set; }
    internal int DisposedBuffersCount { get; private set; }
    internal bool ThreadJoinTimedOut { get; private set; }
    internal bool HandlesDisposed { get; private set; }
    internal bool DeviceFailed { get; private set; }
    internal bool IsDeviceOpen => _hWaveOut != IntPtr.Zero;

    internal WaveOutAudioSink(PolyphonicAudioMixer mixer)
        : this(mixer, new WinMmWaveOutNative(), IDLE_CLOSE_MS, DEFAULT_JOIN_TIMEOUT_MS) {
    }

    internal WaveOutAudioSink(PolyphonicAudioMixer mixer, IWaveOutNative native, int idleCloseMs = IDLE_CLOSE_MS, int joinTimeoutMs = DEFAULT_JOIN_TIMEOUT_MS) {
        _mixer = mixer;
        _native = native;
        _idleCloseMs = Math.Max(20, idleCloseMs);
        _joinTimeoutMs = Math.Max(20, joinTimeoutMs);
    }

    internal void NotifyAudioActive() {
        if (_disposed || _quarantined) {
            return;
        }

        if (_native is WinMmWaveOutNative && !OperatingSystem.IsWindows()) {
            return;
        }

        Volatile.Write(ref _lastTriggerTicks, _clock.ElapsedTicks);
        EnsureThreadStarted();
        _wakeSignal.Set();
    }

    internal void FlushImmediate() {
        _mixer.ClearAllImmediate();
        _flushRequested = true;
        if (!_disposed) {
            _wakeSignal.Set();
        }
    }

    private void EnsureThreadStarted() {
        lock (_stateGate) {
            if (_disposed || _quarantined || _thread is not null) {
                return;
            }

            _thread = new Thread(PumpLoop) {
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal,
                Name = "Ahziael Audio Mixer",
            };
            _thread.Start();
        }
    }

    private void PumpLoop() {
        var waits = new WaitHandle[] { _wakeSignal, _waveDoneEvent };
        var idleSinceMs = _clock.ElapsedMilliseconds;
        var inBurst = false;

        try {
            while (!_disposed && !_quarantined) {
                if (_flushRequested) {
                    _flushRequested = false;
                    ResetDeviceImmediate();
                    inBurst = false;
                    idleSinceMs = _clock.ElapsedMilliseconds;
                }

                if (_mixer.HasActiveAudio) {
                    if (!EnsureDeviceOpen()) {
                        _mixer.ClearAllImmediate();
                        WaitHandle.WaitAny(waits, 50);
                        continue;
                    }

                    var filledAny = PumpAvailableBuffers(ref inBurst);
                    idleSinceMs = _clock.ElapsedMilliseconds;
                    if (!filledAny) {
                        WaitHandle.WaitAny(waits, 15);
                    }
                }
                else {
                    if (_hWaveOut != IntPtr.Zero) {
                        ReclaimCompletedBuffers();
                        if (!AnyInFlight()) {
                            inBurst = false;
                            if (_clock.ElapsedMilliseconds - idleSinceMs >= _idleCloseMs) {
                                CloseDevice();
                            }
                        }

                        WaitHandle.WaitAny(waits, 25);
                    }
                    else {
                        inBurst = false;
                        _wakeSignal.WaitOne(200);
                    }
                }
            }
        }
        catch (Exception) {
            DeviceFailed = true;
        }
        finally {
            CloseDevice();
        }
    }

    private bool EnsureDeviceOpen() {
        if (_quarantined) return false;
        if (_hWaveOut != IntPtr.Zero) {
            return true;
        }

        var openStart = _clock.Elapsed;
        var format = new WAVEFORMATEX {
            wFormatTag = 1,
            nChannels = PolyphonicAudioMixer.OUTPUT_CHANNELS,
            nSamplesPerSec = PolyphonicAudioMixer.OUTPUT_SAMPLE_RATE,
            wBitsPerSample = 16,
            nBlockAlign = PolyphonicAudioMixer.OUTPUT_CHANNELS * 2,
            nAvgBytesPerSec = PolyphonicAudioMixer.OUTPUT_SAMPLE_RATE * PolyphonicAudioMixer.OUTPUT_CHANNELS * 2,
            cbSize = 0,
        };

        var fmtPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WAVEFORMATEX>());
        uint res;
        IntPtr handle;
        try {
            Marshal.StructureToPtr(format, fmtPtr, false);
            res = _native.Open(
                out handle,
                WAVE_MAPPER,
                fmtPtr,
                _waveDoneEvent.SafeWaitHandle.DangerousGetHandle(),
                IntPtr.Zero,
                CALLBACK_EVENT);
        }
        finally {
            Marshal.FreeHGlobal(fmtPtr);
        }

        if (res != 0 || handle == IntPtr.Zero) {
            DeviceFailed = true;
            return false;
        }

        _hWaveOut = handle;
        DeviceFailed = false;
        var buffers = new PinnedBuffer[BUFFER_COUNT];
        var hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
        for (var i = 0; i < BUFFER_COUNT; i++) {
            buffers[i] = new PinnedBuffer();
            var prepRes = _native.PrepareHeader(_hWaveOut, buffers[i].HeaderPtr, hdrSize);
            if (prepRes != 0) {
                PrepareErrorCount++;
                DeviceFailed = true;
                _buffers = buffers;
                CloseDevice();
                return false;
            }

            buffers[i].Prepared = true;
        }

        _buffers = buffers;
        ColdStartOpenMs = (_clock.Elapsed - openStart).TotalMilliseconds;
        return true;
    }

    private bool PumpAvailableBuffers(ref bool inBurst) {
        if (_buffers is null || _hWaveOut == IntPtr.Zero) {
            return false;
        }

        ReclaimCompletedBuffers();
        var inFlightBefore = CountInFlight();
        if (inBurst && inFlightBefore == 0) {
            UnderrunCount++;
        }

        var filledAny = false;
        var hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
        for (var i = 0; i < _buffers.Length; i++) {
            var buf = _buffers[i];
            if (buf.InFlight) {
                continue;
            }

            if (!_mixer.HasActiveAudio) {
                break;
            }

            _mixer.RenderFrames(buf.Samples, BUFFER_FRAMES);
            var res = _native.Write(_hWaveOut, buf.HeaderPtr, hdrSize);
            if (res != 0) {
                WriteErrorCount++;
                DeviceFailed = true;
                CloseDevice();
                return false;
            }

            buf.InFlight = true;
            BuffersWritten++;
            filledAny = true;
            inBurst = true;

            var trig = Volatile.Read(ref _lastTriggerTicks);
            if (trig > 0) {
                var elapsedMs = (_clock.ElapsedTicks - trig) * 1000.0 / Stopwatch.Frequency;
                if (elapsedMs >= 0 && elapsedMs < 500) {
                    LastOnsetLatencyMs = elapsedMs;
                }

                Volatile.Write(ref _lastTriggerTicks, 0);
            }
        }

        return filledAny;
    }

    private void ReclaimCompletedBuffers() {
        if (_buffers is null) {
            return;
        }

        for (var i = 0; i < _buffers.Length; i++) {
            var buf = _buffers[i];
            if (buf is not null && buf.InFlight && (_native.ReadHeaderFlags(buf.HeaderPtr) & WHDR_DONE) != 0) {
                buf.InFlight = false;
            }
        }
    }

    private int CountInFlight() {
        if (_buffers is null) {
            return 0;
        }

        var count = 0;
        for (var i = 0; i < _buffers.Length; i++) {
            if (_buffers[i] is { InFlight: true }) {
                count++;
            }
        }

        return count;
    }

    private bool AnyInFlight() => CountInFlight() > 0;

    private void ResetDeviceImmediate() {
        if (_hWaveOut == IntPtr.Zero) {
            return;
        }

        var res = _native.Reset(_hWaveOut);
        if (res != 0) {
            ResetErrorCount++;
            DeviceFailed = true;
        }

        if (_buffers is not null) {
            for (var i = 0; i < _buffers.Length; i++) {
                var buf = _buffers[i];
                if (buf is null) {
                    continue;
                }

                if (res == 0 || (_native.ReadHeaderFlags(buf.HeaderPtr) & WHDR_DONE) != 0) {
                    buf.InFlight = false;
                }
            }
        }
    }

    private void CloseDevice() {
        if (_quarantined || _hWaveOut == IntPtr.Zero) {
            return;
        }

        var handle = _hWaveOut;
        var hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
        try {
            var resetRes = _native.Reset(handle);
            if (resetRes != 0) {
                ResetErrorCount++;
                DeviceFailed = true;
            }

            if (_buffers is not null) {
                for (var i = 0; i < _buffers.Length; i++) {
                    var buf = _buffers[i];
                    if (buf is null) {
                        continue;
                    }

                    var safeToFree = !buf.Prepared;
                    if (buf.Prepared) {
                        uint unprepRes = WAVERR_STILLPLAYING;
                        for (var attempt = 0; attempt < 5; attempt++) {
                            unprepRes = _native.UnprepareHeader(handle, buf.HeaderPtr, hdrSize);
                            if (unprepRes == 0) {
                                buf.Prepared = false;
                                buf.InFlight = false;
                                safeToFree = true;
                                break;
                            }

                            if (unprepRes != WAVERR_STILLPLAYING) {
                                break;
                            }

                            _waveDoneEvent.WaitOne(10);
                        }

                        if (!safeToFree) {
                            UnprepareErrorCount++;
                            LeakedBuffersOnDriverOwnershipCount++;
                            DeviceFailed = true;
                        }
                    }

                    if (safeToFree) {
                        buf.Dispose();
                        DisposedBuffersCount++;
                    }
                }

                _buffers = null;
            }

            uint closeRes = WAVERR_STILLPLAYING;
            for (var attempt = 0; attempt < 3; attempt++) {
                closeRes = _native.Close(handle);
                if (closeRes == 0) {
                    break;
                }

                if (closeRes != WAVERR_STILLPLAYING) {
                    break;
                }

                _waveDoneEvent.WaitOne(10);
            }

            if (closeRes != 0) {
                CloseErrorCount++;
                QuarantineDevice();
            }
            else {
                _hWaveOut = IntPtr.Zero;
            }
        }
        catch (Exception) {
            QuarantineDevice();
        }
    }

    private void QuarantineDevice() {
        if (_quarantined) return;
        DeviceFailed = true;
        s_quarantinedCallbacks.Add(_waveDoneEvent);
        _quarantined = true;
        _mixer.ClearAllImmediate();
    }

    public void Dispose() {
        if (_disposed) {
            return;
        }

        _disposed = true;
        _mixer.ClearAllImmediate();
        _flushRequested = true;
        _wakeSignal.Set();

        Thread? thread;
        lock (_stateGate) {
            thread = _thread;
            _thread = null;
        }

        var exited = true;
        if (thread is not null && thread.IsAlive) {
            exited = thread.Join(_joinTimeoutMs);
        }

        if (exited) {
            _wakeSignal.Dispose();
            if (!_quarantined) {
                _waveDoneEvent.Dispose();
                HandlesDisposed = true;
            }
        }
        else {
            ThreadJoinTimedOut = true;
            HandlesDisposed = false;
        }
    }

    [DllImport("winmm.dll", SetLastError = false)]
    private static extern uint waveOutOpen(
        out IntPtr phwo,
        uint uDeviceID,
        IntPtr pwfx,
        IntPtr dwCallback,
        IntPtr dwInstance,
        uint fdwOpen);

    [DllImport("winmm.dll", SetLastError = false)]
    private static extern uint waveOutPrepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);

    [DllImport("winmm.dll", SetLastError = false)]
    private static extern uint waveOutWrite(IntPtr hwo, IntPtr pwh, uint cbwh);

    [DllImport("winmm.dll", SetLastError = false)]
    private static extern uint waveOutUnprepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);

    [DllImport("winmm.dll", SetLastError = false)]
    private static extern uint waveOutReset(IntPtr hwo);

    [DllImport("winmm.dll", SetLastError = false)]
    private static extern uint waveOutClose(IntPtr hwo);

}
