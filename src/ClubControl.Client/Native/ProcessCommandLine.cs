using System;
using System.Runtime.InteropServices;

namespace ClubControl.Client.Native;

/// <summary>What a running program was started with. Tested on Windows in ClubControl.Server.Tests, because nothing else there tests the client.</summary>
public static class ProcessCommandLine
{
    private const int ProcessQueryLimitedInformation = 0x1000;
    private const int ProcessCommandLineInformation = 60; // since Windows 8.1

    /// <summary>The whole command line, or null when Windows does not tell.</summary>
    public static string? Of(int processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero)
            return null;

        var buffer = IntPtr.Zero;
        try
        {
            // The first call only says how much room it takes: a description of the text, and the text itself behind it.
            NtQueryInformationProcess(handle, ProcessCommandLineInformation, IntPtr.Zero, 0, out var size);
            if (size <= 0)
                return null;

            buffer = Marshal.AllocHGlobal(size);
            if (NtQueryInformationProcess(handle, ProcessCommandLineInformation, buffer, size, out _) != 0)
                return null;

            var text = Marshal.PtrToStructure<UnicodeString>(buffer);
            return text.Buffer == IntPtr.Zero ? null : Marshal.PtrToStringUni(text.Buffer, text.Length / 2);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            CloseHandle(handle);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length, MaximumLength;
        public IntPtr Buffer;
    }

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(int access, bool inherit, int processId);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(IntPtr process, int what, IntPtr buffer, int size, out int needed);
}
