using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace BatteryLens.Core;

/// <summary>
/// Reads the internal batteries Windows exposes, one entry per battery device, using the
/// documented battery interfaces: SetupAPI enumeration of the battery device interface class
/// and the IOCTL_BATTERY_QUERY_TAG / QUERY_INFORMATION / QUERY_STATUS control codes.
/// Needs no administrator rights.
/// </summary>
public sealed class WindowsBatteryDataSource : IBatteryDataSource
{
    public string Description => "Real hardware";

    public bool IsSimulated => false;

    // Batteries that answered on the previous read, and those that said "not ready" once since.
    private readonly object _gate = new();
    private HashSet<string> _answered = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _notReadyOnce = new(StringComparer.OrdinalIgnoreCase);

    public Task<BatterySnapshot> ReadAsync(CancellationToken cancellationToken) =>
        Task.Run(() => Read(cancellationToken), cancellationToken);

    private BatterySnapshot Read(CancellationToken ct)
    {
        var results = new List<BatteryReadResult>();
        var answered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var notReady = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> previous, notReadyBefore;
        lock (_gate) { previous = _answered; notReadyBefore = _notReadyOnce; }

        foreach (var path in EnumerateDevicePaths())
        {
            ct.ThrowIfCancellationRequested();
            var id = path.ToLowerInvariant();
            try
            {
                // One battery failing must not stop the others from being read.
                var reading = ReadDevice(path, out var wasNotReady);
                if (reading is not null)
                {
                    results.Add(new BatteryReadResult(id, reading, null));
                    answered.Add(id);
                }
                else if (wasNotReady && previous.Contains(id) && !notReadyBefore.Contains(id))
                {
                    // Right after resume a driver can briefly answer "not ready" or an empty
                    // slot. Keep the battery, marked stale, for one read; if it says the same
                    // again it really is gone (an empty bay) and is removed.
                    results.Add(new BatteryReadResult(id, null, "The battery was not ready."));
                    answered.Add(id);
                    notReady.Add(id);
                }
            }
            catch (Exception ex)
            {
                results.Add(new BatteryReadResult(id, null, ex.Message));
                if (previous.Contains(id)) answered.Add(id);
            }
        }
        lock (_gate) { _answered = answered; _notReadyOnce = notReady; }
        return new BatterySnapshot(results, ReadSystemPower());
    }

    // ---- Enumeration -------------------------------------------------------------------

    private static List<string> EnumerateDevicePaths()
    {
        var paths = new List<string>();
        var guid = Native.GUID_DEVCLASS_BATTERY;
        var set = Native.SetupDiGetClassDevsW(ref guid, IntPtr.Zero, IntPtr.Zero, Native.DIGCF_PRESENT | Native.DIGCF_DEVICEINTERFACE);
        if (set == Native.INVALID_HANDLE_VALUE) return paths;

        try
        {
            for (uint index = 0; index < 64; index++)
            {
                var data = new Native.SP_DEVICE_INTERFACE_DATA { cbSize = (uint)Marshal.SizeOf<Native.SP_DEVICE_INTERFACE_DATA>() };
                if (!Native.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, index, ref data))
                    break; // ERROR_NO_MORE_ITEMS

                Native.SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out var required, IntPtr.Zero);
                if (required == 0) continue;

                var buffer = Marshal.AllocHGlobal((int)required);
                try
                {
                    // SP_DEVICE_INTERFACE_DETAIL_DATA_W.cbSize: 8 on 64-bit, 6 on 32-bit.
                    Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
                    if (Native.SetupDiGetDeviceInterfaceDetailW(set, ref data, buffer, required, out _, IntPtr.Zero))
                    {
                        var path = Marshal.PtrToStringUni(buffer + 4);
                        if (!string.IsNullOrEmpty(path)) paths.Add(path);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }
        finally
        {
            Native.SetupDiDestroyDeviceInfoList(set);
        }
        return paths;
    }

    // ---- One device ---------------------------------------------------------------------

    /// <returns>The reading, or null when the device or its battery is gone.</returns>
    /// <param name="notReady">True when null came from "not ready" or an empty slot (tag 0),
    /// which can be momentary, rather than from the device no longer existing.</param>
    private static BatteryReading? ReadDevice(string path, out bool notReady)
    {
        notReady = false;
        using var handle = Native.CreateFileW(path, Native.GENERIC_READ | Native.GENERIC_WRITE,
            Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE, IntPtr.Zero, Native.OPEN_EXISTING,
            Native.FILE_ATTRIBUTE_NORMAL, IntPtr.Zero);

        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            if (IsGone(error)) { notReady = error is Native.ERROR_NOT_READY or Native.ERROR_BAD_UNIT; return null; }
            throw new Win32Exception(error);
        }

        // The tag identifies the battery currently in this slot. Zero means the slot is empty.
        var wait = new byte[4];
        var tagBytes = new byte[4];
        if (!Native.DeviceIoControl(handle, Native.IOCTL_BATTERY_QUERY_TAG, wait, wait.Length, tagBytes, tagBytes.Length, out _, IntPtr.Zero))
        {
            var error = Marshal.GetLastWin32Error();
            if (IsGone(error)) { notReady = error is Native.ERROR_NOT_READY or Native.ERROR_BAD_UNIT; return null; }
            throw new Win32Exception(error);
        }
        var tag = BinaryPrimitives.ReadUInt32LittleEndian(tagBytes);
        if (tag == 0)
        {
            notReady = true;
            return null;
        }

        // BATTERY_INFORMATION (36 bytes) is required; everything else is optional.
        var info = new byte[36];
        if (!QueryInformation(handle, tag, Native.BatteryInformation, info, out var infoLength, out var infoError) || infoLength < 36)
        {
            if (IsGone(infoError)) { notReady = infoError is Native.ERROR_NOT_READY or Native.ERROR_BAD_UNIT; return null; }
            throw new Win32Exception(infoError == 0 ? Native.ERROR_GEN_FAILURE : infoError);
        }

        var capabilities = BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(0));
        var isSystemBattery = (capabilities & Native.BATTERY_SYSTEM_BATTERY) != 0;
        var isShortTerm = (capabilities & Native.BATTERY_IS_SHORT_TERM) != 0;
        if (!isSystemBattery || isShortTerm) return null; // UPS and similar fail-safe units

        var chemistry = Encoding.ASCII.GetString(info, 8, 4).TrimEnd('\0', ' ').Trim();

        var reading = new BatteryReading
        {
            RelativeUnits = (capabilities & Native.BATTERY_CAPACITY_RELATIVE) != 0,
            Chemistry = chemistry.Length == 0 ? null : chemistry,
            DesignCapacity = Known(BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(12))),
            FullChargeCapacity = Known(BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(16))),
            CriticalThreshold = Known(BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(20))),
            LowThreshold = Known(BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(24))),
            CycleCount = Known(BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(32))),
            Name = QueryString(handle, tag, Native.BatteryDeviceName),
            Manufacturer = QueryString(handle, tag, Native.BatteryManufactureName),
            SerialNumber = QueryString(handle, tag, Native.BatterySerialNumber),
            ManufactureDate = QueryManufactureDate(handle, tag),
            TemperatureCelsius = QueryTemperature(handle, tag),
            DeviceEstimatedRuntime = QueryEstimatedTime(handle, tag),
        };

        // BATTERY_WAIT_STATUS in (tag, timeout 0 = answer now), BATTERY_STATUS out.
        var waitStatus = new byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(waitStatus.AsSpan(0), tag);
        var status = new byte[16];
        if (Native.DeviceIoControl(handle, Native.IOCTL_BATTERY_QUERY_STATUS, waitStatus, waitStatus.Length, status, status.Length, out var statusLength, IntPtr.Zero)
            && statusLength >= 16)
        {
            var rate = BinaryPrimitives.ReadInt32LittleEndian(status.AsSpan(12));
            reading = reading with
            {
                Power = (PowerFlags)(BinaryPrimitives.ReadUInt32LittleEndian(status.AsSpan(0)) & 0xF),
                RemainingCapacity = Known(BinaryPrimitives.ReadUInt32LittleEndian(status.AsSpan(4))),
                VoltageMillivolts = Known(BinaryPrimitives.ReadUInt32LittleEndian(status.AsSpan(8))),
                Rate = rate == Native.BATTERY_UNKNOWN_RATE ? null : rate,
            };
        }
        else if (Marshal.GetLastWin32Error() is var statusError && IsGone(statusError))
        {
            notReady = statusError is Native.ERROR_NOT_READY or Native.ERROR_BAD_UNIT;
            return null;
        }

        return reading;
    }

    /// <summary>0xFFFFFFFF is the documented "unknown" value for capacities and voltage.</summary>
    private static long? Known(uint value) => value == Native.BATTERY_UNKNOWN ? null : value;

    private static bool IsGone(int error) => error is
        Native.ERROR_FILE_NOT_FOUND or Native.ERROR_PATH_NOT_FOUND or Native.ERROR_DEV_NOT_EXIST or
        Native.ERROR_NO_SUCH_DEVICE or Native.ERROR_DEVICE_NOT_CONNECTED or Native.ERROR_DEVICE_REMOVED or
        Native.ERROR_BAD_UNIT or Native.ERROR_NOT_READY;

    private static bool QueryInformation(SafeFileHandle handle, uint tag, int level, byte[] output, out int length, out int error)
    {
        // BATTERY_QUERY_INFORMATION { ULONG BatteryTag; int InformationLevel; LONG AtRate; }
        var query = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(query.AsSpan(0), tag);
        BinaryPrimitives.WriteInt32LittleEndian(query.AsSpan(4), level);
        var ok = Native.DeviceIoControl(handle, Native.IOCTL_BATTERY_QUERY_INFORMATION, query, query.Length, output, output.Length, out length, IntPtr.Zero);
        error = ok ? 0 : Marshal.GetLastWin32Error();
        return ok;
    }

    private static string? QueryString(SafeFileHandle handle, uint tag, int level)
    {
        var buffer = new byte[1024];
        if (!QueryInformation(handle, tag, level, buffer, out var length, out _) || length < 2) return null;
        var text = Encoding.Unicode.GetString(buffer, 0, length - (length % 2));
        var end = text.IndexOf('\0');
        if (end >= 0) text = text[..end];
        text = text.Trim();
        return text.Length == 0 ? null : text;
    }

    private static DateOnly? QueryManufactureDate(SafeFileHandle handle, uint tag)
    {
        // BATTERY_MANUFACTURE_DATE { UCHAR Day; UCHAR Month; USHORT Year; }
        var buffer = new byte[4];
        if (!QueryInformation(handle, tag, Native.BatteryManufactureDate, buffer, out var length, out _) || length < 4) return null;
        int day = buffer[0], month = buffer[1], year = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(2));
        if (year < 1980 || year > 2200 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return null;
        return new DateOnly(year, month, day);
    }

    private static double? QueryTemperature(SafeFileHandle handle, uint tag)
    {
        // Tenths of a kelvin. Zero kelvin is not a reading.
        var buffer = new byte[4];
        if (!QueryInformation(handle, tag, Native.BatteryTemperature, buffer, out var length, out _) || length < 4) return null;
        var tenthsKelvin = BinaryPrimitives.ReadUInt32LittleEndian(buffer);
        if (tenthsKelvin == 0 || tenthsKelvin == Native.BATTERY_UNKNOWN) return null;
        var celsius = tenthsKelvin / 10.0 - 273.15;
        return celsius is < -100 or > 200 ? null : celsius;
    }

    private static TimeSpan? QueryEstimatedTime(SafeFileHandle handle, uint tag)
    {
        var buffer = new byte[4];
        if (!QueryInformation(handle, tag, Native.BatteryEstimatedTime, buffer, out var length, out _) || length < 4) return null;
        var seconds = BinaryPrimitives.ReadUInt32LittleEndian(buffer);
        return seconds == Native.BATTERY_UNKNOWN ? null : TimeSpan.FromSeconds(seconds);
    }

    // ---- Overall system charge ------------------------------------------------------------

    private static SystemPower? ReadSystemPower()
    {
        if (!Native.GetSystemPowerStatus(out var s)) return null;
        var hasBattery = (s.BatteryFlag & 128) == 0 && s.BatteryFlag != 255;
        return new SystemPower(
            s.BatteryLifePercent <= 100 ? s.BatteryLifePercent : null,
            s.ACLineStatus switch { 0 => false, 1 => true, _ => null },
            hasBattery);
    }

    // ---- P/Invoke -----------------------------------------------------------------------

    private static class Native
    {
        public static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);
        public static Guid GUID_DEVCLASS_BATTERY = new("72631e54-78a4-11d0-bcf7-00aa00b7b32a");

        public const uint DIGCF_PRESENT = 0x02;
        public const uint DIGCF_DEVICEINTERFACE = 0x10;

        public const uint GENERIC_READ = 0x80000000;
        public const uint GENERIC_WRITE = 0x40000000;
        public const uint FILE_SHARE_READ = 1;
        public const uint FILE_SHARE_WRITE = 2;
        public const uint OPEN_EXISTING = 3;
        public const uint FILE_ATTRIBUTE_NORMAL = 0x80;

        public const uint IOCTL_BATTERY_QUERY_TAG = 0x00294040;
        public const uint IOCTL_BATTERY_QUERY_INFORMATION = 0x00294044;
        public const uint IOCTL_BATTERY_QUERY_STATUS = 0x0029404C;

        // BATTERY_QUERY_INFORMATION_LEVEL
        public const int BatteryInformation = 0;
        public const int BatteryTemperature = 2;
        public const int BatteryEstimatedTime = 3;
        public const int BatteryDeviceName = 4;
        public const int BatteryManufactureDate = 5;
        public const int BatteryManufactureName = 6;
        public const int BatterySerialNumber = 8;

        public const uint BATTERY_SYSTEM_BATTERY = 0x80000000;
        public const uint BATTERY_CAPACITY_RELATIVE = 0x40000000;
        public const uint BATTERY_IS_SHORT_TERM = 0x20000000;
        public const uint BATTERY_UNKNOWN = 0xFFFFFFFF;
        public const int BATTERY_UNKNOWN_RATE = unchecked((int)0x80000000);

        public const int ERROR_FILE_NOT_FOUND = 2;
        public const int ERROR_PATH_NOT_FOUND = 3;
        public const int ERROR_BAD_UNIT = 20;
        public const int ERROR_NOT_READY = 21;
        public const int ERROR_GEN_FAILURE = 31;
        public const int ERROR_DEV_NOT_EXIST = 55;
        public const int ERROR_NO_SUCH_DEVICE = 433;
        public const int ERROR_DEVICE_NOT_CONNECTED = 1167;
        public const int ERROR_DEVICE_REMOVED = 1617;

        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVICE_INTERFACE_DATA
        {
            public uint cbSize;
            public Guid InterfaceClassGuid;
            public uint Flags;
            public UIntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public uint BatteryLifeTime;
            public uint BatteryFullLifeTime;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeviceIoControl(SafeFileHandle device, uint ioControlCode, byte[] inBuffer, int inBufferSize, byte[] outBuffer, int outBufferSize, out int bytesReturned, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);
    }
}
