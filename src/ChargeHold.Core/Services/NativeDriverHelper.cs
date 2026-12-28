using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ChargeHold.Core.Services;

/// <summary>
/// Safe P/Invoke helper for talking to OEM kernel power drivers
/// (ASUS \\.\ATKACPI, Lenovo ThinkPad \\.\IBMPmDrv, Lenovo IdeaPad/Legion \\.\EnergyDrv).
/// </summary>
public static class NativeDriverHelper
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        byte[]? lpInBuffer,
        uint nInBufferSize,
        byte[]? lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    public static bool DeviceExists(string devicePath)
    {
        try
        {
            using var handle = OpenDevice(devicePath, readWrite: false);
            return !handle.IsInvalid;
        }
        catch
        {
            return false;
        }
    }

    public static SafeFileHandle OpenDevice(string devicePath, bool readWrite = true)
    {
        uint access = readWrite ? (GENERIC_READ | GENERIC_WRITE) : GENERIC_READ;
        var handle = CreateFileW(
            devicePath,
            access,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero,
            OPEN_EXISTING,
            FILE_ATTRIBUTE_NORMAL,
            IntPtr.Zero);

        if (handle.IsInvalid && readWrite)
        {
            handle.Dispose();
            // Some OEM drivers only allow access=0 or read-only query
            handle = CreateFileW(
                devicePath,
                0,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_ATTRIBUTE_NORMAL,
                IntPtr.Zero);
        }

        return handle;
    }

    public static bool SendIoControl(
        string devicePath,
        uint ioctlCode,
        byte[]? inputBuffer,
        byte[]? outputBuffer,
        out uint bytesReturned)
    {
        bytesReturned = 0;
        try
        {
            using var handle = OpenDevice(devicePath, readWrite: true);
            if (handle.IsInvalid)
            {
                return false;
            }

            return DeviceIoControl(
                handle,
                ioctlCode,
                inputBuffer,
                (uint)(inputBuffer?.Length ?? 0),
                outputBuffer,
                (uint)(outputBuffer?.Length ?? 0),
                out bytesReturned,
                IntPtr.Zero);
        }
        catch
        {
            return false;
        }
    }
}
