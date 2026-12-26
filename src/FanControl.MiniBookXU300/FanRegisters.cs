using System;
using System.IO;

namespace FanControl.MiniBookXU300;

/// <summary>
/// EC fan registers of the MiniBook X. Every EC write of this project goes through
/// <see cref="SetManual"/> and <see cref="WriteDuty"/>.
/// Register map: https://github.com/ishad0w/minibookx-ctl/blob/main/docs/hardware/ec.md
/// </summary>
internal sealed class FanRegisters(AcpiEc ec) : IDisposable
{
    public const int MaxDuty = 74;
    private const int MinDuty = 32;

    private const byte Period = 0x4A;
    private const byte Duty = 0x4B;
    private const byte Control = 0x4F;
    private const byte Temperature = 0x70;
    private const byte RpmHigh = 0x76;
    private const byte RpmLow = 0x77;

    private const byte ManualFlag = 0x40;
    private const int ExpectedPeriod = 91;
    private const int MinTemperature = 5;
    private const int MaxTemperature = 110;

    /// <summary>Converts 0-100 % to a duty: 0 stops the fan, the rest maps to 32-74, rounded up.</summary>
    public static int DutyFromPercent(float percent)
    {
        if (float.IsNaN(percent) || percent >= 100f) return MaxDuty;
        if (percent < 0.5f) return 0;
        double duty = MinDuty + (MaxDuty - MinDuty) * percent / 100.0;
        return Math.Min(MaxDuty, (int)Math.Ceiling(duty - 1e-3));
    }

    public static float PercentFromDuty(int duty) => duty == 0 ? 0f : (duty - MinDuty) * 100f / (MaxDuty - MinDuty);

    /// <summary>Throws if the EC contents contradict the register map.</summary>
    public void CheckLayout()
    {
        int period = ReadStable(Period);
        if (period != ExpectedPeriod)
            throw new IOException("unexpected PWM period " + period);
        int duty = ReadStable(Duty);
        if (duty > MaxDuty)
            throw new IOException("unexpected duty " + duty);
    }

    public bool IsManual() => (ReadStable(Control) & ManualFlag) != 0;

    /// <summary>Switches between manual and firmware control. All other bits keep their value.</summary>
    public void SetManual(bool manual)
    {
        byte current = ReadStable(Control);
        byte value = (byte)(manual ? current | ManualFlag : current & ~ManualFlag);
        if (value != current) ec.Write(Control, value);
        if (IsManual() != manual)
            throw new IOException("the manual flag kept its old value");
    }

    public int ReadDuty() => ReadStable(Duty);

    public void WriteDuty(int duty)
    {
        if (!IsValidDuty(duty)) throw new ArgumentOutOfRangeException(nameof(duty));
        for (int attempt = 0; attempt < 3; attempt++)
        {
            ec.Write(Duty, (byte)duty);
            if (ReadStable(Duty) == duty) return;
        }
        throw new IOException("the duty register kept its old value");
    }

    public int ReadTemperature()
    {
        int temperature = ec.Read(Temperature);
        if (!IsPlausible(temperature)) temperature = ReadStable(Temperature);
        if (!IsPlausible(temperature)) throw new IOException("implausible temperature " + temperature);
        return temperature;
    }

    /// <summary>Returns false if the high byte changed between the two reads.</summary>
    public bool TryReadRpm(out int rpm)
    {
        byte high = ec.Read(RpmHigh);
        byte low = ec.Read(RpmLow);
        rpm = high << 8 | low;
        return ec.Read(RpmHigh) == high;
    }

    public void Dispose() => ec.Dispose();

    private static bool IsValidDuty(int duty) => duty == 0 || (duty >= MinDuty && duty <= MaxDuty);

    private static bool IsPlausible(int temperature) => temperature >= MinTemperature && temperature <= MaxTemperature;

    // An answer meant for the Windows EC driver can arrive in place of ours, so a value counts after two equal reads.
    private byte ReadStable(byte register)
    {
        byte previous = ec.Read(register);
        for (int i = 0; i < 6; i++)
        {
            byte value = ec.Read(register);
            if (value == previous) return value;
            previous = value;
        }
        throw new IOException($"unstable reads from register 0x{register:X2}");
    }
}
