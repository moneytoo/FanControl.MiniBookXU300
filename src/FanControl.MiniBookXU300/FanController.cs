using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace FanControl.MiniBookXU300;

/// <summary>
/// Holds the fan at the requested duty and returns it to firmware control when the EC fails.
/// Public methods are thread-safe. Times are in seconds.
/// </summary>
internal sealed class FanController(AcpiEc ec, Action<string> log) : IDisposable
{
    private const double TemperatureInterval = 3;
    private const double RpmIntervalRunning = 2;
    private const double RpmIntervalStopped = 5;
    private const double OwnershipInterval = 5;
    private const double TemperatureTimeout = 12;
    private const double LogInterval = 60;

    private readonly FanRegisters _registers = new(ec);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly object _lock = new();
    private readonly Dictionary<string, double> _lastLogged = new();

    private bool _open;
    private bool _releasePending;
    private int? _requested;
    private int? _applied;

    private double _lastTemperature;
    private double _nextTemperature;
    private double _nextRpm;
    private double _nextOwnershipCheck;
    private double _retryAt;

    public int? Temperature { get; private set; }
    public int? Rpm { get; private set; }
    public bool IsHeld { get; private set; }

    /// <summary>The applied value in percent, or null under firmware control.</summary>
    public float? AppliedPercent => IsHeld && _applied is int duty ? FanRegisters.PercentFromDuty(duty) : null;

    /// <summary>Verifies the register map. Throws <see cref="IOException"/> on a mismatch.</summary>
    public void Open()
    {
        lock (_lock)
        {
            _registers.CheckLayout();
            Temperature = _registers.ReadTemperature();
            _open = true;
            _lastTemperature = Now;
            if (!_registers.IsManual()) return;
            log("manual mode was left on by another process");
            Release();
        }
    }

    /// <summary>Requests a fan speed. It stays in effect until <see cref="Reset"/> or <see cref="Close"/>.</summary>
    public void Set(float percent)
    {
        lock (_lock)
        {
            if (!_open) return;
            _requested = FanRegisters.DutyFromPercent(percent);
            Apply();
        }
    }

    /// <summary>Returns the fan to firmware control.</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _requested = null;
            if (IsHeld || _releasePending) Release();
        }
    }

    /// <summary>Reads the sensors, checks the fan and applies the requested duty. Called once per second.</summary>
    public void Update()
    {
        lock (_lock)
        {
            if (!_open) return;
            double now = Now;
            if (_releasePending) Release();
            try
            {
                ReadSensors(now);
                if (IsHeld && now >= _nextOwnershipCheck)
                {
                    _nextOwnershipCheck = now + OwnershipInterval;
                    CheckOwnership();
                }
            }
            catch (IOException ex)
            {
                LogThrottled("read", "reading the EC failed: " + ex.Message);
            }

            if (Temperature.HasValue && now - _lastTemperature > TemperatureTimeout)
            {
                Temperature = null;
                Rpm = null;
                if (IsHeld) Fail($"temperature unavailable for {TemperatureTimeout} s", 30);
            }
            Apply();
        }
    }

    /// <summary>Returns the fan to firmware control and ignores further requests. Falls back to full speed if the EC refuses.</summary>
    public void Close()
    {
        lock (_lock)
        {
            _requested = null;
            _open = false;
            for (int i = 0; i < 3 && (IsHeld || _releasePending); i++) Release();
            if (!_releasePending) return;
            try
            {
                _registers.WriteDuty(FanRegisters.MaxDuty);
                log("returning to firmware control failed; the fan is set to full speed");
            }
            catch (IOException ex)
            {
                log("returning to firmware control failed: " + ex.Message);
            }
        }
    }

    public void Dispose()
    {
        Close();
        _registers.Dispose();
    }

    private double Now => _clock.Elapsed.TotalSeconds;

    private void ReadSensors(double now)
    {
        if (now >= _nextTemperature)
        {
            _nextTemperature = now + TemperatureInterval;
            Temperature = _registers.ReadTemperature();
            _lastTemperature = now;
        }
        if (now >= _nextRpm)
        {
            _nextRpm = now + (IsHeld && _applied == 0 ? RpmIntervalStopped : RpmIntervalRunning);
            if (_registers.TryReadRpm(out int rpm)) Rpm = rpm;
        }
    }

    private void Apply()
    {
        if (_requested is not int target || !Temperature.HasValue || _releasePending || Now < _retryAt) return;
        try
        {
            if (!IsHeld) Take();
            if (target == _applied) return;
            _registers.WriteDuty(target);
            _applied = target;
        }
        catch (IOException ex)
        {
            Fail("setting the duty failed: " + ex.Message, 10);
        }
    }

    private void Take()
    {
        _registers.CheckLayout();
        IsHeld = true; // set first: a failed write may still have reached the EC
        _applied = null;
        _registers.SetManual(true);
        _nextOwnershipCheck = Now + OwnershipInterval;
        log("manual control on");
    }

    private void Release()
    {
        _releasePending = true;
        IsHeld = false;
        _applied = null;
        try
        {
            _registers.SetManual(false);
            _releasePending = false;
            log("firmware control on");
        }
        catch (IOException ex)
        {
            LogThrottled("release", "returning to firmware control failed, retrying: " + ex.Message);
        }
    }

    private void Fail(string reason, double retryAfter)
    {
        log(reason);
        _retryAt = Now + retryAfter;
        Release();
    }

    private void CheckOwnership()
    {
        if (!_registers.IsManual())
        {
            LogThrottled("mode", "the EC left manual mode");
            IsHeld = false;
            _applied = null;
        }
        else if (_applied.HasValue && _registers.ReadDuty() != _applied)
        {
            LogThrottled("duty", "the EC changed the duty");
            _applied = null;
        }
    }

    private void LogThrottled(string key, string message)
    {
        double now = Now;
        if (_lastLogged.TryGetValue(key, out double last) && now - last < LogInterval) return;
        _lastLogged[key] = now;
        log(message);
    }
}
