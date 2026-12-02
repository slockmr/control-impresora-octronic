using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace Octronic.Desktop;

public partial class AdminWindow : Window
{
    private readonly string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Octronic", "IppLab", "Captures");
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<CaptureRow> waiting = new();
    private bool reviewing;
    private bool first = true;
    private MainWindow? activeReview;

    public AdminWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => { Scan(); timer.Start(); };
        Closed += (_, _) => { timer.Stop(); activeReview?.Close(); };
        timer.Tick += (_, _) => Scan();
    }

    private void Scan()
    {
        try
        {
            Directory.CreateDirectory(root);
            var captures = new List<CaptureRow>();
            foreach (var dir in Directory.EnumerateDirectories(root, "*.ready").OrderBy(Directory.GetLastWriteTimeUtc))
            {
                try
                {
                    using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "metadata.json")));
                    var obj = json.RootElement;
                    string name = obj.GetProperty("Name").GetString() ?? "Documento";
                    string format = obj.GetProperty("Format").GetString() ?? "";
                    string? filename = format switch { "application/pdf" => "document.pdf", "image/jpeg" => "document.jpg", "image/pwg-raster" => "document.pwg", _ => null };
                    if (filename is null || !File.Exists(Path.Combine(dir, filename))) continue;
                    var row = new CaptureRow(Path.Combine(dir, filename), name, format, Directory.GetLastWriteTime(dir).ToString("dd/MM HH:mm"), "Capturado");
                    captures.Add(row);
                    if (seen.Add(dir) && !first) waiting.Enqueue(row);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException) { }
            }
            first = false;
            var previous = (CapturesGrid.SelectedItem as CaptureRow)?.Path;
            var current = captures.AsEnumerable().Reverse().Take(100).ToArray();
            if (CapturesGrid.ItemsSource is not CaptureRow[] existing || !existing.SequenceEqual(current))
            {
                CapturesGrid.ItemsSource = current;
                CapturesGrid.SelectedItem = current.FirstOrDefault(x => x.Path == previous);
            }
            Status.Text = $"{captures.Count} capturas · {waiting.Count} revisiones nuevas en espera. Las tarifas y la configuración definitiva aún están en desarrollo.";
            OpenNext();
        }
        catch (Exception ex) { Status.Text = "Error de bandeja: " + ex.Message; }
    }
    private void OpenNext()
    {
        if (!reviewing && waiting.TryDequeue(out var row)) Open(row);
    }
    private void Open(CaptureRow row)
    {
        if (reviewing) return;
        reviewing = true;
        try
        {
            var window = new MainWindow(row.Path);
            activeReview = window;
            window.Closed += (_, _) => { activeReview = null; reviewing = false; };
            window.Show();
            window.Activate();
        }
        catch (Exception ex) { reviewing = false; activeReview = null; Status.Text = "No se pudo abrir revisión: " + ex.Message; }
    }
    private void Review_Click(object sender, RoutedEventArgs e)
    {
        if (CapturesGrid.SelectedItem is CaptureRow row) Open(row);
    }
    private void Review_DoubleClick(object sender, MouseButtonEventArgs e) => Review_Click(sender, e);
    private void Refresh_Click(object sender, RoutedEventArgs e) => Scan();
    private void Printers_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var printers = PrinterChoice.Enumerate();
            MessageBox.Show(this, printers.Count == 0 ? "No hay colas físicas candidatas instaladas." :
                string.Join(Environment.NewLine, printers.Select(x => x.Name + " · " + x.Driver)),
                "Impresoras candidatas (sin autorización de despacho)");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Inventario"); }
    }
    private sealed record CaptureRow(string Path, string Name, string Format, string Date, string State);
}
