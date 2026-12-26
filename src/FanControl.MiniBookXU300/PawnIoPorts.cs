using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace FanControl.MiniBookXU300;

/// <summary>EC ports through the PawnIO driver and its signed LpcACPIEC module.</summary>
internal sealed class PawnIoPorts : IDisposable
{
    private const string DevicePath = @"\\?\GLOBALROOT\Device\PawnIO";
    private const string ModuleResource = "LpcACPIEC.bin";
    private const int FunctionNameLength = 32;

    private const uint DeviceType = 41394u << 16;
    private const uint IoctlLoadBinary = DeviceType | (0x821 << 2);
    private const uint IoctlExecute = DeviceType | (0x841 << 2);

    private const uint GenericReadWrite = 0xC0000000;
    private const uint ShareReadWrite = 0x3;
    private const uint OpenExisting = 3;
    private const uint AttributeNormal = 0x80;

    private readonly SafeFileHandle _device;

    public PawnIoPorts()
    {
        byte[] module = LoadModule();
        _device = CreateFile(DevicePath, GenericReadWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, AttributeNormal, IntPtr.Zero);
        if (_device.IsInvalid)
            throw new IOException($"opening PawnIO failed (error {Marshal.GetLastWin32Error()}); PawnIO and administrator rights are required");

        if (!DeviceIoControl(_device, IoctlLoadBinary, module, module.Length, null, 0, out _, IntPtr.Zero))
        {
            int error = Marshal.GetLastWin32Error();
            _device.Dispose();
            throw new IOException($"loading the LpcACPIEC module failed (error {error})");
        }
    }

    public byte In(byte port) => (byte)Execute("ioctl_pio_read", [port], 1)[0];

    public void Out(byte port, byte value) => Execute("ioctl_pio_write", [port, value], 0);

    public void Dispose() => _device.Dispose();

    private static byte[] LoadModule()
    {
        using Stream resource = typeof(PawnIoPorts).Assembly.GetManifestResourceStream(ModuleResource);
        using var buffer = new MemoryStream();
        resource.CopyTo(buffer);
        return buffer.ToArray();
    }

    private long[] Execute(string function, long[] input, int outputCount)
    {
        var inBuffer = new byte[FunctionNameLength + input.Length * sizeof(long)];
        Encoding.ASCII.GetBytes(function, 0, function.Length, inBuffer, 0);
        Buffer.BlockCopy(input, 0, inBuffer, FunctionNameLength, input.Length * sizeof(long));
        var outBuffer = new byte[outputCount * sizeof(long)];

        if (!DeviceIoControl(_device, IoctlExecute, inBuffer, inBuffer.Length, outBuffer, outBuffer.Length, out int returned, IntPtr.Zero))
            throw new IOException($"{function} failed (error {Marshal.GetLastWin32Error()})");
        if (returned < outBuffer.Length)
            throw new IOException($"{function} returned {returned} bytes");

        var output = new long[outputCount];
        Buffer.BlockCopy(outBuffer, 0, output, 0, outBuffer.Length);
        return output;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, byte[]? output, int outputSize, out int returned, IntPtr overlapped);
}
