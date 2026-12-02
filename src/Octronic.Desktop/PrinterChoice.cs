using System.Printing;
using System.Printing.Interop;
using System.Runtime.InteropServices;

namespace Octronic.Desktop;

internal sealed record PrinterChoice(string Name, string Driver)
{
    public string Label => Name;
    public static IReadOnlyList<PrinterChoice> Enumerate()
    {
        using var server = new LocalPrintServer();
        var result = new List<PrinterChoice>();
        foreach (var queue in server.GetPrintQueues(new[] { EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections }))
        {
            using (queue)
            {
                string name = queue.FullName;
                string driver = queue.QueueDriver.Name;
                string identity = name + " " + driver;
                // Conservative exclusion of known virtual queues. Remaining queues are candidates, not a verified allowlist.
                if (new[] {"Octronic", "Print to PDF", "OneNote", "XPS Document", "Fax", "PDFCreator", "Virtual Print Class", "Adobe PDF"}.Any(s => identity.Contains(s, StringComparison.OrdinalIgnoreCase))) continue;
                result.Add(new PrinterChoice(name, driver));
            }
        }
        return result.OrderBy(x => x.Name).ToArray();
    }

    // DM_IN_BUFFER | DM_OUT_BUFFER | DM_IN_PROMPT. No DM_UPDATE: do not modify global defaults.
    public static PrintTicket? ShowPreferences(string printer, IntPtr owner, PrintTicket input)
    {
        if (!OpenPrinter(printer, out IntPtr handle, IntPtr.Zero))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        IntPtr buffer = IntPtr.Zero;
        try
        {
            using var converter = new PrintTicketConverter(printer, 1);
            byte[] original = converter.ConvertPrintTicketToDevMode(input, BaseDevModeType.UserDefault);
            int size = DocumentProperties(owner, handle, printer, IntPtr.Zero, IntPtr.Zero, 0);
            if (size <= 0 || size > 1024 * 1024 || original.Length > size) throw new InvalidOperationException("Invalid driver settings size.");
            buffer = Marshal.AllocHGlobal(size);
            Marshal.Copy(new byte[size], 0, buffer, size);
            Marshal.Copy(original, 0, buffer, original.Length);
            int result = DocumentProperties(owner, handle, printer, buffer, buffer, 2 | 4 | 8);
            if (result == 2) return null;
            if (result != 1) throw new InvalidOperationException("Driver rejected preferences.");
            var bytes = new byte[size];
            Marshal.Copy(buffer, bytes, 0, size);
            return converter.ConvertDevModeToPrintTicket(bytes);
        }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            ClosePrinter(handle);
        }
    }
    [DllImport("winspool.drv", EntryPoint="OpenPrinterW", CharSet=CharSet.Unicode, SetLastError=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenPrinter(string printer, out IntPtr handle, IntPtr defaults);
    [DllImport("winspool.drv", EntryPoint="DocumentPropertiesW", CharSet=CharSet.Unicode, SetLastError=true)]
    private static extern int DocumentProperties(IntPtr hwnd, IntPtr printer, string device, IntPtr output, IntPtr input, int mode);
    [DllImport("winspool.drv", SetLastError=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClosePrinter(IntPtr handle);
}
