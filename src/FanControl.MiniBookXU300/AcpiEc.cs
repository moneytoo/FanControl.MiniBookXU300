using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace FanControl.MiniBookXU300;

/// <summary>
/// ACPI embedded controller read/write protocol.
/// Adapted from FanControl.AXB35, Copyright (c) 2026 Hardware Busters, MIT License.
/// </summary>
/// <remarks>
/// Global\Access_EC serialises access with other monitoring tools. The Windows EC driver
/// works outside that mutex, so a transaction starts on an idle EC and backs off when an
/// EC event arrives.
/// </remarks>
internal sealed class AcpiEc : IDisposable
{
    private const string MutexName = @"Global\Access_EC";

    private const byte DataPort = 0x62;
    private const byte CommandPort = 0x66;

    private const byte OutputBufferFull = 0x01;
    private const byte InputBufferFull = 0x02;
    private const byte BurstMode = 0x10;
    private const byte SciEventPending = 0x20;

    private const byte ReadCommand = 0x80;
    private const byte WriteCommand = 0x81;

    private const int MaxAttempts = 5;
    private const int MaxStaleBytes = 4;
    private const int MutexTimeoutMs = 2000;
    private const int HandshakeTimeoutMs = 100;
    private const int IdleTimeoutMs = 20;
    private const int RestingBitMs = 100;
    private static readonly long IdleTicks = Stopwatch.Frequency / 5000; // 200 us
    private static readonly long RestingBitTicks = RestingBitMs * Stopwatch.Frequency / 1000;

    private readonly PawnIoPorts _ports = new();
    private readonly Mutex _mutex = new(false, MutexName);
    private byte _busyMask = InputBufferFull | OutputBufferFull | BurstMode | SciEventPending;

    public byte Read(byte register) => Execute(() =>
    {
        _ports.Out(CommandPort, ReadCommand);
        WaitForInputBuffer();
        ThrowIfEventPending();
        _ports.Out(DataPort, register);
        WaitForOutputBuffer();
        return _ports.In(DataPort);
    });

    public void Write(byte register, byte value) => Execute(() =>
    {
        _ports.Out(CommandPort, WriteCommand);
        WaitForInputBuffer();
        ThrowIfEventPending();
        _ports.Out(DataPort, register);
        WaitForInputBuffer();
        ThrowIfEventPending();
        _ports.Out(DataPort, value);
        WaitForInputBuffer();
        return 0;
    });

    public void Dispose()
    {
        _ports.Dispose();
        _mutex.Dispose();
    }

    private byte Execute(Func<byte> transaction)
    {
        for (int attempt = 1; ; attempt++)
        {
            // A transaction preempted halfway would keep every other EC user waiting.
            ThreadPriority priority = Thread.CurrentThread.Priority;
            Thread.CurrentThread.Priority = ThreadPriority.Highest;
            try
            {
                Lock();
                try
                {
                    WaitForIdle();
                    return transaction();
                }
                catch (IOException) when (attempt < MaxAttempts)
                {
                    // Another attempt follows.
                }
                finally
                {
                    _mutex.ReleaseMutex();
                }
            }
            finally
            {
                Thread.CurrentThread.Priority = priority;
            }
            Thread.Sleep(2);
        }
    }

    private void Lock()
    {
        try
        {
            if (!_mutex.WaitOne(MutexTimeoutMs))
                throw new IOException("timed out waiting for " + MutexName);
        }
        catch (AbandonedMutexException)
        {
            // The previous owner exited while holding the mutex. Ownership has passed to this thread.
        }
    }

    /// <summary>Returns once the EC has been idle for 200 us.</summary>
    private void WaitForIdle()
    {
        Stopwatch clock = Stopwatch.StartNew();
        long idleSince = -1;
        long restingSince = 0;
        byte resting = 0;
        int staleBytes = 0;

        while (true)
        {
            byte status = _ports.In(CommandPort);
            long now = clock.ElapsedTicks;
            byte busy = (byte)(status & _busyMask);

            if (busy == 0)
            {
                resting = 0;
                if (idleSince < 0) idleSince = now;
                else if (now - idleSince >= IdleTicks) return;
                continue;
            }
            idleSince = -1;

            // A burst or event bit that stays set for 100 ms is the EC's resting state. Ignore it from now on.
            byte candidate = (byte)(busy & (BurstMode | SciEventPending));
            if (candidate != resting)
            {
                resting = candidate;
                restingSince = now;
            }
            else if (candidate != 0 && now - restingSince >= RestingBitTicks)
            {
                _busyMask = (byte)(_busyMask & ~candidate);
                resting = 0;
                clock.Restart();
                continue;
            }

            if (clock.ElapsedMilliseconds < (candidate != 0 ? 3 * RestingBitMs : IdleTimeoutMs))
                continue;

            // An answer left in the output buffer for 20 ms has lost its reader. Discard it.
            if (busy == OutputBufferFull && staleBytes++ < MaxStaleBytes)
            {
                _ports.In(DataPort);
                resting = 0;
                clock.Restart();
                continue;
            }
            throw new IOException($"EC busy (status 0x{status:X2})");
        }
    }

    private void ThrowIfEventPending()
    {
        byte status = _ports.In(CommandPort);
        if ((status & ((_busyMask & SciEventPending) | OutputBufferFull)) != 0)
            throw new IOException($"EC event pending (status 0x{status:X2})");
    }

    private void WaitForInputBuffer() => WaitForStatus(InputBufferFull, 0);

    private void WaitForOutputBuffer() => WaitForStatus(OutputBufferFull, OutputBufferFull);

    // Busy-waits on purpose: during a sleep the Windows EC driver could collect the answer.
    private void WaitForStatus(byte mask, byte expected)
    {
        Stopwatch clock = Stopwatch.StartNew();
        while ((_ports.In(CommandPort) & mask) != expected)
        {
            if (clock.ElapsedMilliseconds > HandshakeTimeoutMs)
                throw new IOException("EC handshake timed out");
        }
    }
}
