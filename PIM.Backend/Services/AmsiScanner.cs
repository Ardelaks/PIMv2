using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace PIMExplorer.Services;

public enum AmsiResult
{
    Clean = 0,
    NotDetected = 1,
    BlockedByAdmin = 16384,
    Detected = 32768,
    Error = -1
}

public class AmsiScanner
{
    private readonly ILogger<AmsiScanner> _logger;

    [DllImport("Amsi.dll", EntryPoint = "AmsiInitialize", CallingConvention = CallingConvention.StdCall)]
    private static extern int AmsiInitialize([MarshalAs(UnmanagedType.LPWStr)] string appName, out IntPtr amsiContext);

    [DllImport("Amsi.dll", EntryPoint = "AmsiUninitialize", CallingConvention = CallingConvention.StdCall)]
    private static extern void AmsiUninitialize(IntPtr amsiContext);

    [DllImport("Amsi.dll", EntryPoint = "AmsiScanBuffer", CallingConvention = CallingConvention.StdCall)]
    private static extern int AmsiScanBuffer(
        IntPtr amsiContext,
        byte[] buffer,
        uint length,
        [MarshalAs(UnmanagedType.LPWStr)] string contentName,
        IntPtr session,
        out int result);

    public AmsiScanner(ILogger<AmsiScanner> logger)
    {
        _logger = logger;
    }

    public virtual bool IsThreatDetected(byte[] data, string contentName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        IntPtr amsiContext = IntPtr.Zero;
        try
        {
            int hr = AmsiInitialize("PIM_Antivirus_Gateway", out amsiContext);
            if (hr != 0)
            {
                _logger.LogWarning("AmsiInitialize zwrócił kod błędu hr = 0x{Hr:X8}", hr);
                return false;
            }

            int amsiResult;
            hr = AmsiScanBuffer(amsiContext, data, (uint)data.Length, contentName, IntPtr.Zero, out amsiResult);
            if (hr != 0)
            {
                _logger.LogWarning("AmsiScanBuffer zwrócił kod błędu hr = 0x{Hr:X8}", hr);
                return false;
            }

            // AMSI_RESULT_DETECTED (32768) lub AMSI_RESULT_BLOCKED_BY_ADMIN (16384..20479)
            if (amsiResult >= 32768 || (amsiResult >= 16384 && amsiResult <= 20479))
            {
                _logger.LogWarning("AMSI wykryło zagrożenie w przesyłanej zawartości: ContentName={ContentName}, Result={Result}", contentName, amsiResult);
                return true;
            }

            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas wykonywania skanu AMSI dla pliku {ContentName}", contentName);
            return false;
        }
        finally
        {
            if (amsiContext != IntPtr.Zero)
            {
                AmsiUninitialize(amsiContext);
            }
        }
    }
}
