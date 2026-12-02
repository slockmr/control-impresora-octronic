using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

const int maxBytes = 100 * 1024 * 1024;
const string uri = "ipp://127.0.0.1:8631/ipp/print";
string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Octronic", "IppLab", "Captures");
Directory.CreateDirectory(root);
var jobs = new Dictionary<int, Job>();
var gate = new SemaphoreSlim(1);
int nextId = 0;
string[] formats = ["application/pdf", "image/pwg-raster", "image/jpeg"];
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(k => {
    k.ListenLocalhost(8631);
    k.Limits.MaxRequestBodySize = maxBytes + 65536;
});
var app = builder.Build();
app.MapGet("/health", () => Results.Json(new { mode = "capture-only", captures = root }));
app.MapPost("/ipp/print", async (HttpContext ctx) =>
{
    if (!string.Equals(ctx.Request.ContentType?.Split(';')[0], "application/ipp", StringComparison.OrdinalIgnoreCase))
        return Results.StatusCode(415);
    using var buffer = new MemoryStream();
    try { await ctx.Request.Body.CopyToAsync(buffer, ctx.RequestAborted); }
    catch (BadHttpRequestException) { return Results.StatusCode(413); }
    if (buffer.Length > maxBytes + 65536L) return Results.StatusCode(413);
    Request req;
    try { req = Request.Parse(buffer.ToArray()); }
    catch (InvalidDataException) { return Results.BadRequest("Malformed IPP request."); }
    Console.WriteLine($"IPP operation 0x{req.Operation:X4}, request {req.Id}");
    await gate.WaitAsync(ctx.RequestAborted);
    try
    {
        var response = new Reply(req);
        if (req.Major is < 1 or > 2 || (req.Major == 2 && req.Minor > 0))
            return Send(new Reply(req, 0x0503));
        int? jobId = req.Int("job-id");
        if (jobId == null && Uri.TryCreate(req.Text("job-uri"), UriKind.Absolute, out var jobUri) &&
            int.TryParse(jobUri.Segments.LastOrDefault(), out int parsed)) jobId = parsed;
        Job? existing = jobId.HasValue ? jobs.GetValueOrDefault(jobId.Value) : null;
        string format = req.Text("document-format") ?? "application/octet-stream";
        if (format != "application/octet-stream" && !formats.Contains(format) &&
            req.Operation is 2 or 4 or 5 or 6)
            return Send(new Reply(req, 0x040A));
        switch (req.Operation)
        {
            case 0x000B:
                response.Group(4);
                response.String(0x42, "printer-name", "OCTRONIC IPP Lab");
                response.String(0x41, "printer-info", "OCTRONIC capture only");
                response.String(0x41, "printer-make-and-model", "OCTRONIC IPP Lab");
                response.String(0x45, "printer-uri-supported", uri);
                response.String(0x45, "printer-uuid", "urn:uuid:8eb5b629-1b0b-4fb0-9fd2-cc620704a7cb");
                response.String(0x44, "uri-authentication-supported", "none");
                response.String(0x44, "uri-security-supported", "none");
                response.String(0x44, "ipp-versions-supported", "1.1", "2.0");
                response.Ints(0x23, "operations-supported", 2,4,5,6,8,9,10,11);
                response.Ints(0x23, "printer-state", 3);
                response.String(0x44, "printer-state-reasons", "none");
                response.Bool("printer-is-accepting-jobs", jobs.Count < 100);
                response.Ints(0x21, "queued-job-count", jobs.Values.Count(j => j.State == 4 || j.State == 3));
                response.Ints(0x21, "printer-up-time", Math.Max(1, (int)(Environment.TickCount64 / 1000 % int.MaxValue)));
                response.String(0x47, "charset-configured", "utf-8");
                response.String(0x47, "charset-supported", "utf-8", "us-ascii");
                response.String(0x48, "natural-language-configured", "en");
                response.String(0x48, "generated-natural-language-supported", "en");
                response.String(0x49, "document-format-default", "application/pdf");
                response.String(0x49, "document-format-supported", formats);
                response.String(0x44, "compression-supported", "none");
                response.Bool("color-supported", true);
                response.Bool("multiple-document-jobs-supported", false);
                response.String(0x44, "print-color-mode-supported", "monochrome", "color");
                response.String(0x44, "print-color-mode-default", "color");
                response.String(0x44, "media-supported", "na_letter_8.5x11in", "iso_a4_210x297mm");
                response.String(0x44, "media-default", "na_letter_8.5x11in");
                response.String(0x44, "sides-supported", "one-sided");
                response.String(0x44, "sides-default", "one-sided");
                response.Ints(0x21, "copies-default", 1);
                response.Range("copies-supported", 1, 99);
                response.Ints(0x23, "print-quality-supported", 4);
                response.Ints(0x23, "print-quality-default", 4);
                response.Ints(0x23, "orientation-requested-supported", 3,4);
                response.Ints(0x23, "orientation-requested-default", 3);
                response.Resolution("printer-resolution-supported", 300);
                response.Resolution("printer-resolution-default", 300);
                response.Resolution("pwg-raster-document-resolution-supported", 300);
                response.String(0x44, "pwg-raster-document-type-supported", "srgb_8", "sgray_8");
                response.String(0x44, "pwg-raster-document-sheet-back", "normal");
                response.String(0x44, "job-hold-until-supported", "indefinite", "no-hold");
                response.String(0x44, "job-hold-until-default", "indefinite");
                break;
            case 4: // Validate-Job
                break;
            case 5: // Create-Job
            case 2: // Print-Job
                if (jobs.Count >= 100) return Send(new Reply(req, 0x0507));
                if (req.Operation == 2 && !Identify(req.Document, format, out format))
                    return Send(new Reply(req, 0x040A));
                var j = new Job(++nextId, Guid.NewGuid().ToString("N"), req.Text("job-name") ?? "Document");
                if (req.Operation == 2) await Capture(j, req, format);
                jobs.Add(j.Id, j);
                JobAttributes(response, j);
                break;
            case 6: // Send-Document (single document)
                if (existing == null) return Send(new Reply(req, 0x0406));
                if (existing.State != 3 || req.Bool("last-document") != true)
                    return Send(new Reply(req, 0x0404));
                if (!Identify(req.Document, format, out format)) return Send(new Reply(req, 0x040A));
                await Capture(existing, req, format);
                JobAttributes(response, existing);
                break;
            case 8:
                if (existing == null) return Send(new Reply(req, 0x0406));
                existing.State = 7; // retained artifact stays on disk; no output is possible.
                break;
            case 9:
                if (existing == null) return Send(new Reply(req, 0x0406));
                JobAttributes(response, existing);
                break;
            case 10:
                foreach (var job in jobs.Values) JobAttributes(response, job);
                break;
            default:
                return Send(new Reply(req, 0x0501));
        }
        return Send(response);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine(ex.GetType().Name);
        return Send(new Reply(req, 0x0500));
    }
    finally { gate.Release(); }
});

app.Run();

IResult Send(Reply r) => Results.Bytes(r.Finish(), "application/ipp");
void JobAttributes(Reply r, Job j)
{
    r.Group(2);
    r.Ints(0x21, "job-id", j.Id);
    r.String(0x45, "job-uri", uri + "/" + j.Id);
    r.String(0x45, "job-printer-uri", uri);
    r.String(0x42, "job-name", j.Name);
    r.Ints(0x23, "job-state", j.State);
    r.String(0x44, "job-state-reasons", j.State == 4 ? "job-hold-until-specified" : j.State == 7 ? "job-canceled-by-user" : "job-incoming");
}
async Task Capture(Job job, Request req, string format)
{
    string partial = Path.Combine(root, job.Key + ".partial");
    Directory.CreateDirectory(partial);
    try
    {
        string ext = format == "application/pdf" ? ".pdf" : format == "image/jpeg" ? ".jpg" : ".pwg";
        await File.WriteAllBytesAsync(Path.Combine(partial, "document" + ext), req.Document);
        await File.WriteAllTextAsync(Path.Combine(partial, "metadata.json"), JsonSerializer.Serialize(new {
            job.Id, job.Name, Format = format, State = "CapturedForReview", CapturedUtc = DateTimeOffset.UtcNow,
            Copies = req.Int("copies"), Media = req.Text("media"), Color = req.Text("print-color-mode"),
            Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(req.Document))
        }));
        Directory.Move(partial, Path.Combine(root, job.Key + ".ready"));
        job.State = 4;
        Console.WriteLine($"Captured job {job.Id}: {req.Document.Length} bytes ({format}); held.");
    }
    catch { if (Directory.Exists(partial)) Directory.Delete(partial, true); throw; }
}
bool Identify(byte[] bytes, string declared, out string actual)
{
    actual = bytes.AsSpan().StartsWith("%PDF-"u8) ? "application/pdf" :
        bytes.AsSpan().StartsWith("RaS2"u8) ? "image/pwg-raster" :
        bytes.AsSpan().StartsWith(new byte[] { 255,216,255 }) ? "image/jpeg" : "";
    return bytes.Length <= maxBytes && actual.Length > 0 &&
        (declared == "application/octet-stream" || declared == actual);
}

sealed class Job(int id, string key, string name)
{
    public int Id { get; } = id;
    public string Key { get; } = key;
    public string Name { get; } = name;
    public int State { get; set; } = 3;
}

sealed class Request
{
    public byte Major, Minor;
    public ushort Operation;
    public int Id;
    public byte[] Document = [];
    private readonly Dictionary<string, byte[]> attributes = new(StringComparer.Ordinal);
    public string? Text(string key) => attributes.TryGetValue(key, out var v) ? Encoding.UTF8.GetString(v) : null;
    public int? Int(string key) => attributes.TryGetValue(key, out var v) && v.Length == 4 ? BinaryPrimitives.ReadInt32BigEndian(v) : null;
    public bool? Bool(string key) => attributes.TryGetValue(key, out var v) && v.Length == 1 ? v[0] != 0 : null;
    public static Request Parse(byte[] b)
    {
        if (b.Length < 9) throw new InvalidDataException();
        var r = new Request { Major = b[0], Minor = b[1], Operation = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(2)), Id = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(4)) };
        int p = 8;
        string name = "";
        int group = 0, depth = 0;
        while (p < b.Length && p < 65536)
        {
            byte tag = b[p++];
            if (tag == 3 && depth == 0) { r.Document = b[p..]; return r; }
            if (tag <= 15) { group = tag; name = ""; continue; }
            int nl = ReadLength();
            if (p + nl > b.Length) throw new InvalidDataException();
            if (nl > 0) name = Encoding.UTF8.GetString(b, p, nl);
            p += nl;
            int vl = ReadLength();
            if (p + vl > b.Length || p + vl > 65536) throw new InvalidDataException();
            if (depth == 0 && (group == 1 || group == 2) && name.Length > 0 && tag != 0x34)
                r.attributes.TryAdd(name, b.AsSpan(p, vl).ToArray());
            if (tag == 0x34) depth++;
            if (tag == 0x37) depth--;
            if (depth < 0 || depth > 16) throw new InvalidDataException();
            p += vl;
        }
        throw new InvalidDataException();
        int ReadLength()
        {
            if (p + 2 > b.Length) throw new InvalidDataException();
            int v = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(p)); p += 2; return v;
        }
    }
}
sealed class Reply
{
    private readonly MemoryStream stream = new();
    public Reply(Request request, ushort status = 0)
    {
        stream.WriteByte(request.Major); stream.WriteByte(request.Minor);
        U16(status); I32(request.Id);
        Group(1); String(0x47, "attributes-charset", "utf-8");
        String(0x48, "attributes-natural-language", "en");
    }
    public void Group(byte tag) => stream.WriteByte(tag);
    private void U16(int value) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, checked((ushort)value)); stream.Write(b); }
    private void I32(int value) => stream.Write(Number(value));
    private static byte[] Number(int value) { byte[] b = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, value); return b; }
    private void Attr(byte tag, string name, byte[] value)
    {
        var n = Encoding.UTF8.GetBytes(name); stream.WriteByte(tag); U16(n.Length); stream.Write(n); U16(value.Length); stream.Write(value);
    }
    public void String(byte tag, string name, params string[] values) { foreach (var v in values) { Attr(tag, name, Encoding.UTF8.GetBytes(v)); name = ""; } }
    public void Ints(byte tag, string name, params int[] values) { foreach (int v in values) { Attr(tag, name, Number(v)); name = ""; } }
    public void Bool(string name, bool value) => Attr(0x22, name, [value ? (byte)1 : (byte)0]);
    public void Range(string name, int min, int max) => Attr(0x33, name, [..Number(min), ..Number(max)]);
    public void Resolution(string name, int dpi) => Attr(0x32, name, [..Number(dpi), ..Number(dpi), 3]);
    public byte[] Finish() { stream.WriteByte(3); return stream.ToArray(); }
}
