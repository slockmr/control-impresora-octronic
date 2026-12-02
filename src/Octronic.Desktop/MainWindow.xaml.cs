using System.Globalization;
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

    public MainWindow()
    {
        InitializeComponent();
        Refresh();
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
            foreach (string dir in Directory.EnumerateDirectories(root, "*.ready").OrderByDescending(Directory.GetLastWriteTimeUtc).Take(100))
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
        ColorBox.SelectedIndex = item.Color == "monochrome" ? 1 : 0;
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
                rendered.Add(new RenderedPage(analysis, bitmap));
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
        finally { busy = false; JobsList.IsEnabled = RefreshButton.IsEnabled = true; }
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

    private void Quote_Click(object sender, RoutedEventArgs e)
    {
        if (busy || selected is null || rendered.Count == 0) return;
        if (!int.TryParse(CopiesBox.Text, out int copies) || copies is < 1 or > 999)
        { StatusText.Text = "Introduce entre 1 y 999 copias."; return; }
        string paper = PaperBox.SelectedIndex == 1 ? "A4" : "Carta";
        var color = ColorBox.SelectedIndex == 1 ? ColorMode.Monochrome : ColorMode.Color;
        var mode = ModeBox.SelectedIndex == 0 ? PricingMode.Fixed : PricingMode.Coverage;
        var tariff = new Tariff("demo-v1", paper, 1m, 4m,
            [new(10, 1m), new(100, 2m)], [new(10, 3m), new(30, 5m), new(60, 8m), new(100, 12m)]);
        var quote = PricingEngine.Calculate(tariff, rendered.Select(p => p.Analysis), copies, color, mode);
        TotalText.Text = quote.Total.ToString("C2", CultureInfo.GetCultureInfo("es-MX")) + " MXN";
        DetailsText.Text = $"{quote.Pages.Count} páginas × {copies} copias · {paper} · tarifa de prueba";
        PagesGrid.ItemsSource = quote.Pages.Select(p => new Row(p.Number, p.IsColor ? "Color" : "B/N", p.CoveragePercent, p.UnitPrice.ToString("F2"))).ToList();
        PagesGrid.SelectedIndex = 0;
        StatusText.Text = "Cotización experimental; no guardada, no autorizada y no enviada a impresión.";
    }

    private void Page_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (PagesGrid.SelectedItem is Row row && row.Number >= 1 && row.Number <= rendered.Count)
            Preview.Source = rendered[row.Number - 1].Image;
    }

    private sealed record Capture(string Path, string Name, string Format, string Hash, int? Copies, string? Media, string? Color)
    {
        public string Label => Name + " · " + (Format == "application/pdf" ? "PDF" : Format);
    }
    private sealed record RenderedPage(PageAnalysis Analysis, BitmapSource Image);
    private sealed record Row(int Number, string Kind, decimal Coverage, string Price);
}
