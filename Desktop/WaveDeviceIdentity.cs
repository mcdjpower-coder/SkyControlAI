using System.Runtime.InteropServices;

internal static class WaveDeviceIdentity
{
    public static string Read(int deviceNumber, bool input)
    {
        const uint queryInterface = 0x080C, queryInterfaceSize = 0x080D;
        var sizeBuffer = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            Marshal.WriteInt32(sizeBuffer, 0);
            if (Message(queryInterfaceSize, sizeBuffer, 0) != 0) return "";
            int size = Marshal.ReadInt32(sizeBuffer);
            if (size is < 2 or > 16384) return "";
            var idBuffer = Marshal.AllocHGlobal(size);
            try
            {
                if (Message(queryInterface, idBuffer, size) != 0) return "";
                return (Marshal.PtrToStringUni(idBuffer, size / 2) ?? "").TrimEnd('\0');
            }
            finally { Marshal.FreeHGlobal(idBuffer); }
        }
        finally { Marshal.FreeHGlobal(sizeBuffer); }

        uint Message(uint message, nint buffer, nint size) => input
            ? waveInMessage(deviceNumber, message, buffer, size) : waveOutMessage(deviceNumber, message, buffer, size);
    }

    [DllImport("winmm.dll")] private static extern uint waveInMessage(nint device, uint message, nint first, nint second);
    [DllImport("winmm.dll")] private static extern uint waveOutMessage(nint device, uint message, nint first, nint second);
}

