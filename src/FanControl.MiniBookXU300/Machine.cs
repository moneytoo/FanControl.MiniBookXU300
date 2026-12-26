using System;
using System.Runtime.InteropServices;
using System.Text;

namespace FanControl.MiniBookXU300;

internal static class Machine
{
    private const string SupportedProduct = "MiniBook X";

    private const int LocalMachine = unchecked((int)0x80000002);
    private const uint StringValue = 2;

    public static bool IsSupported(out string product)
    {
        var value = new StringBuilder(128);
        int size = value.Capacity * sizeof(char);
        int error = RegGetValue(new IntPtr(LocalMachine), @"HARDWARE\DESCRIPTION\System\BIOS", "SystemProductName", StringValue, IntPtr.Zero, value, ref size);
        product = error == 0 ? value.ToString().Trim() : "unknown";
        return product.Equals(SupportedProduct, StringComparison.OrdinalIgnoreCase);
    }

    [DllImport("advapi32.dll", EntryPoint = "RegGetValueW", CharSet = CharSet.Unicode)]
    private static extern int RegGetValue(IntPtr key, string subKey, string name, uint flags, IntPtr type, StringBuilder data, ref int size);
}
