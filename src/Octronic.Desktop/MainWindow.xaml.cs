using System.Globalization;
using System.Printing;
using System.Windows.Interop;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Octronic.Core;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Octronic.Desktop;

public partial class MainWindow : Window
{
    private readonly string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Octronic", "IppLab", "Captures");
    private readonly List<RenderedPage> rendered = new();
    private Capture? selected;
    private bool busy;
    private bool initialized;
    private bool updating;
    private PrintTicket? driverTicket;
    private OutputColor? monoOutput;
    private bool supportsColor;
    private readonly string capturePath;

    public MainWindow(string path)
    {
        capturePath = path;
        InitializeComponent();
        initialized = true;
        Loaded += (_, _) => { LoadPrinters(); Refresh(); };
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Refresh();
    private void Refresh()
    {
        if (busy) return;
        Clear();
        try
        {
            Directory.CreateDirectory(root);
            var entries = new List<Capture>();
            int skipped = 0;
            foreach (string dir in new[] { Path.GetDirectoryName(capturePath)! })
            {
                try
                {
                    using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "metadata.json")));
                    var obj = json.RootElement;
                    string format = Read(obj, "Format") ?? "unknown";
                    string? filename = format switch { "application/pdf" => "document.pdf", "image/jpeg" => "document.jpg", "image/pwg-raster" => "document.pwg", _ => null };
                    if (filename is null || !File.Exists(Path.Combine(dir, filename))) { skipped++; continue; }
                    int? copies = obj.TryGetProperty("Copies", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out int number) ? number : null;
                    entries.Add(new Capture(Path.Combine(dir, filename), Read(obj, "Name") ?? "Documento",
                        format, Read(obj, "Sha256") ?? "", copies, Read(obj, "Media"), Read(obj, "Color")));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { skipped++; }
            }
            JobsList.ItemsSource = entries;
            JobsList.SelectedItem = entries.FirstOrDefault(x => string.Equals(x.Path, capturePath, StringComparison.OrdinalIgnoreCase));
            CountText.Text = $"{entries.Count} documentos · {skipped} omitidos";
            StatusText.Text = "Bandeja local · Actualiza después de imprimir. Máximo 100 capturas visibles.";
        }
        catch (Exception ex) { StatusText.Text = "No se pudo leer la bandeja: " + ex.Message; }
    }

    private static string? Read(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private void Clear()
    {
        selected = null;
        rendered.Clear();
        Preview.Source = null;
        PagesGrid.ItemsSource = null;
        QuoteButton.IsEnabled = false;
        TotalText.Text = "— MXN";
        DetailsText.Text = "";
        DocumentText.Text = "Selecciona un trabajo";
    }

    private async void Job_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (busy) return;
        Clear();
        if (JobsList.SelectedItem is not Capture item) return;
        selected = item;
        busy = true;
        JobsList.IsEnabled = RefreshButton.IsEnabled = false;
        DocumentText.Text = item.Name;
        CopiesBox.Text = item.Copies is >= 1 and <= 999 ? item.Copies.Value.ToString(CultureInfo.InvariantCulture) : "1";
        PaperBox.SelectedIndex = item.Media == "iso_a4_210x297mm" ? 1 : 0;
        if (item.Color == "monochrome" || (PrinterBox.SelectedItem is PrinterChoice && !supportsColor)) MonoChoice.IsChecked = true;
        else ColorChoice.IsChecked = true;
        StatusText.Text = "Verificando y analizando documento...";
        try
        {
            if (item.Format != "application/pdf") throw new NotSupportedException("Este laboratorio solo analiza PDF; la captura original se conserva.");
            if (new FileInfo(item.Path).Length > 100L * 1024 * 1024) throw new InvalidDataException("PDF demasiado grande.");
            await using (var input = File.OpenRead(item.Path))
            {
                var digest = Convert.ToHexString(await SHA256.HashDataAsync(input));
                if (!string.Equals(digest, item.Hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("El hash no coincide con la captura.");
            }
            var file = await StorageFile.GetFileFromPathAsync(item.Path);
            var pdf = await PdfDocument.LoadFromFileAsync(file);
            if (pdf.PageCount is 0 or > 50) throw new InvalidDataException("El laboratorio permite hasta 50 páginas por PDF.");
            for (uint i = 0; i < pdf.PageCount; i++)
            {
                StatusText.Text = $"Analizando página {i + 1} de {pdf.PageCount}...";
                using var page = pdf.GetPage(i);
                using var stream = new InMemoryRandomAccessStream();
                var size = page.Size;
                if (size.Width <= 0 || size.Height <= 0 || !double.IsFinite(size.Width) || !double.IsFinite(size.Height))
                    throw new InvalidDataException("Tamaño de página inválido.");
                double scale = 800d / Math.Max(size.Width, size.Height);
                await page.RenderToStreamAsync(stream, new PdfPageRenderOptions {
                    DestinationWidth = (uint)Math.Max(1, Math.Round(size.Width * scale)),
                    DestinationHeight = (uint)Math.Max(1, Math.Round(size.Height * scale)),
                    BackgroundColor = new Windows.UI.Color { A = 255, R = 255, G = 255, B = 255 }
                });
                if (stream.Size is 0 or > 16000000) throw new InvalidDataException("Render inválido.");
                stream.Seek(0);
                using var reader = new DataReader(stream);
                uint length = (uint)stream.Size;
                if (await reader.LoadAsync(length) != length) throw new EndOfStreamException();
                byte[] bytes = new byte[length];
                reader.ReadBytes(bytes);
                using var memory = new MemoryStream(bytes);
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = memory;
                bitmap.EndInit();
                bitmap.Freeze();
                var analysis = Analyze(bitmap, (int)i + 1);
                var gray = new FormatConvertedBitmap(bitmap, PixelFormats.Gray8, null, 0);
                gray.Freeze();
                rendered.Add(new RenderedPage(analysis, bitmap, Analyze(gray, (int)i + 1), gray));
            }
            QuoteButton.IsEnabled = true;
            Preview.Source = rendered[0].Image;
            PagesGrid.ItemsSource = rendered.Select(p => new Row(p.Analysis.Number, p.Analysis.HasColor ? "Color" : "B/N", p.Analysis.CoveragePercent, "—")).ToList();
            PagesGrid.SelectedIndex = 0;
            DetailsText.Text = $"{rendered.Count} páginas · Copias recibidas: {item.Copies?.ToString() ?? "no informado"}";
            StatusText.Text = "PDF verificado. Confirma opciones y calcula la cotización; no se enviará a imprimir.";
        }
        catch (Exception ex)
        {
            Clear();
            DocumentText.Text = item.Name;
            StatusText.Text = "No se pudo analizar: " + ex.Message;
        }
        finally { busy = false; JobsList.IsEnabled = RefreshButton.IsEnabled = true; if (rendered.Count > 0) Requote(); }
    }

    private static PageAnalysis Analyze(BitmapSource bitmap, int page)
    {
        var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        int stride = checked(converted.PixelWidth * 4);
        byte[] bytes = new byte[checked(stride * converted.PixelHeight)];
        converted.CopyPixels(bytes, stride, 0);
        long nonWhite = 0, colored = 0, total = (long)converted.PixelWidth * converted.PixelHeight;
        for (int i = 0; i < bytes.Length; i += 4)
        {
            int a = bytes[i + 3];
            int b = (bytes[i] * a + 255 * (255 - a)) / 255;
            int g = (bytes[i + 1] * a + 255 * (255 - a)) / 255;
            int r = (bytes[i + 2] * a + 255 * (255 - a)) / 255;
            int min = Math.Min(r, Math.Min(g, b)), max = Math.Max(r, Math.Max(g, b));
            if (min < 243) nonWhite++;
            if (min < 243 && max - min >= 18) colored++;
        }
        // Area fraction, not actual ink consumption. Thresholds are experimental.
        return new PageAnalysis(page, colored * 2000 >= total, Math.Round(nonWhite * 100m / total, 2));
    }

    private void Quote_Click(object sender, RoutedEventArgs e) => Requote();
    private void Requote()
    {
        if (busy || selected is null || rendered.Count == 0) return;
        if (!int.TryParse(CopiesBox.Text, out int copies) || copies is < 1 or > 999)
        { TotalText.Text = "— MXN"; StatusText.Text = "Introduce entre 1 y 999 copias."; return; }
        if (PaperBox.SelectedIndex < 0 || (PrinterBox.SelectedItem is PrinterChoice && (!supportsColor && !monoOutput.HasValue))) { TotalText.Text = "— MXN"; return; }
        string paper = PaperBox.SelectedIndex == 1 ? "A4" : "Carta";
        var color = MonoChoice.IsChecked == true ? ColorMode.Monochrome : ColorMode.Color;
        var mode = ModeBox.SelectedIndex == 0 ? PricingMode.Fixed : PricingMode.Coverage;
        var tariff = new Tariff("demo-v1", paper, 1m, 4m,
            [new(10, 1m), new(100, 2m)], [new(10, 3m), new(30, 5m), new(60, 8m), new(100, 12m)]);
        var quote = PricingEngine.Calculate(tariff, rendered.Select(p => color == ColorMode.Monochrome ? p.MonoAnalysis : p.Analysis), copies, color, mode);
        TotalText.Text = quote.Total.ToString("C2", CultureInfo.GetCultureInfo("es-MX")) + " MXN";
        DetailsText.Text = $"{quote.Pages.Count} páginas × {copies} copias · {paper} · tarifa de prueba";
        int previousPage = PagesGrid.SelectedIndex;
        PagesGrid.ItemsSource = quote.Pages.Select(p => new Row(p.Number, p.IsColor ? "Color" : "B/N", p.CoveragePercent, p.UnitPrice.ToString("F2"))).ToList();
        PagesGrid.SelectedIndex = Math.Clamp(previousPage, 0, rendered.Count - 1);
        ShowPage(PagesGrid.SelectedIndex);
        StatusText.Text = "Cotización experimental; no guardada, no autorizada y no enviada a impresión.";
    }

    private void Page_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (PagesGrid.SelectedItem is Row row && row.Number >= 1 && row.Number <= rendered.Count)
            ShowPage(row.Number - 1);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void ShowPage(int index)
    {
        if (index >= 0 && index < rendered.Count)
            Preview.Source = MonoChoice.IsChecked == true ? rendered[index].Gray : rendered[index].Image;
    }
    private void Options_Changed(object sender, RoutedEventArgs e)
    {
        if (!initialized || updating || busy) return;
        if (PrinterBox.SelectedItem is PrinterChoice && !supportsColor && ColorChoice.IsChecked == true)
        {
            updating = true;
            MonoChoice.IsChecked = true;
            updating = false;
        }
        if (rendered.Count > 0) Requote();
    }
    private void LoadPrinters()
    {
        try
        {
            PrinterBox.ItemsSource = PrinterChoice.Enumerate();
            if (PrinterBox.Items.Count > 0) PrinterBox.SelectedIndex = 0;
            else CapabilityText.Text = "No hay impresoras físicas candidatas. Puedes revisar el PDF en modo de prueba.";
        }
        catch (Exception ex) { CapabilityText.Text = "No se pudieron enumerar impresoras: " + ex.Message; }
    }
    private void Printer_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!initialized) return;
        driverTicket = null; monoOutput = null; supportsColor = false;
        PreferencesButton.IsEnabled = false;
        if (PrinterBox.SelectedItem is not PrinterChoice printer) return;
        updating = true;
        try
        {
            using var server = new LocalPrintServer();
            using var queue = new PrintQueue(server, printer.Name);
            var caps = queue.GetPrintCapabilities();
            supportsColor = caps.OutputColorCapability.Contains(OutputColor.Color);
            monoOutput = caps.OutputColorCapability.Contains(OutputColor.Grayscale) ? OutputColor.Grayscale :
                caps.OutputColorCapability.Contains(OutputColor.Monochrome) ? OutputColor.Monochrome : null;
            driverTicket = queue.UserPrintTicket ?? queue.DefaultPrintTicket;
            ColorChoice.IsEnabled = supportsColor;
            MonoChoice.IsEnabled = monoOutput.HasValue;
            if (!supportsColor && monoOutput.HasValue) MonoChoice.IsChecked = true;
            else if (supportsColor && !monoOutput.HasValue) ColorChoice.IsChecked = true;
            CapabilityText.Text = supportsColor && monoOutput.HasValue ? "Color y blanco y negro disponibles." :
                supportsColor ? "Solo color declarado por el controlador." :
                monoOutput.HasValue ? "Impresora monocromática: conversión automática a B/N." : "Modo de color no confirmado por el controlador; no se permite despacho.";
            PreferencesButton.IsEnabled = driverTicket is not null;
        }
        catch (Exception ex)
        {
            ColorChoice.IsEnabled = MonoChoice.IsEnabled = false;
            CapabilityText.Text = "Capacidades no confirmadas: " + ex.Message;
        }
        finally { updating = false; }
        if (rendered.Count > 0) Requote();
    }
    private void Preferences_Click(object sender, RoutedEventArgs e)
    {
        if (PrinterBox.SelectedItem is not PrinterChoice printer || driverTicket is null) return;
        try
        {
            var input = driverTicket.Clone();
            if (MonoChoice.IsChecked == true && monoOutput.HasValue) input.OutputColor = monoOutput;
            else if (supportsColor) input.OutputColor = OutputColor.Color;
            if (int.TryParse(CopiesBox.Text, out int copies) && copies is >= 1 and <= 999) input.CopyCount = copies;
            var result = PrinterChoice.ShowPreferences(printer.Name, new WindowInteropHelper(this).Handle, input);
            if (result is null) return;
            driverTicket = result;
            updating = true;
            try
            {
                if (result.OutputColor is OutputColor.Monochrome or OutputColor.Grayscale || !supportsColor) MonoChoice.IsChecked = true;
                else if (result.OutputColor == OutputColor.Color) ColorChoice.IsChecked = true;
                if (result.CopyCount is >= 1 and <= 999) CopiesBox.Text = result.CopyCount.Value.ToString(CultureInfo.InvariantCulture);
                if (result.PageMediaSize?.PageMediaSizeName == PageMediaSizeName.NorthAmericaLetter) PaperBox.SelectedIndex = 0;
                else if (result.PageMediaSize?.PageMediaSizeName == PageMediaSizeName.ISOA4) PaperBox.SelectedIndex = 1;
                else if (result.PageMediaSize is not null) PaperBox.SelectedIndex = -1;
            }
            finally { updating = false; }
            Requote();
            if (PaperBox.SelectedIndex < 0) StatusText.Text = "Papel nativo fuera de las tarifas de prueba: no hay cotización válida.";
            else StatusText.Text = "Preferencias nativas leídas para esta revisión; no se guardan en Windows ni se envían trabajos.";
        }
        catch (Exception ex) { StatusText.Text = "Preferencias no disponibles: " + ex.Message; }
    }

    private sealed record Capture(string Path, string Name, string Format, string Hash, int? Copies, string? Media, string? Color)
    {
        public string Label => Name + " · " + (Format == "application/pdf" ? "PDF" : Format);
    }
    private sealed record RenderedPage(PageAnalysis Analysis, BitmapSource Image, PageAnalysis MonoAnalysis, BitmapSource Gray);
    private sealed record Row(int Number, string Kind, decimal Coverage, string Price);
}
