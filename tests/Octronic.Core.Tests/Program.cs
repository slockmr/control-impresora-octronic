using Octronic.Core;

var tariff = new Tariff("demo-v1", "Carta", 1m, 4m,
    [new(10, 1m), new(100, 2m)], [new(10, 3m), new(30, 5m), new(100, 12m)]);
PageAnalysis[] pages = [new(1, false, 5), new(2, true, 10), new(3, true, 30)];
var options = new PrintOptions("Carta", 2, ColorMode.Color, "Physical");
var adapter = new FakeDispatcher();
var queue = new PrintQueue(["Physical"], adapter);
var job = queue.Capture("PC", "sample", "artifact-1", options, tariff, pages, PricingMode.Coverage);
Check(job.Quote.Total == 18m, "coverage pricing per page and copies");
Check(PricingEngine.Calculate(tariff, pages, 2, ColorMode.Color, PricingMode.Fixed).Total == 18m, "fixed pricing");
Check(PricingEngine.Calculate(tariff, pages, 1, ColorMode.Monochrome, PricingMode.Coverage).Total == 4m, "monochrome bands");
Check(PricingEngine.Calculate(tariff, [new(1, true, 10.01m)], 1, ColorMode.Color, PricingMode.Coverage).Total == 5m, "band boundary");
await Throws<InvalidOperationException>(() => queue.DispatchAsync(job.Id));
Check(adapter.Calls == 0, "no dispatch without approval");
queue.Approve(job.Id, "operator");
await Throws<InvalidOperationException>(() => Task.FromResult(queue.Approve(job.Id, "operator")));
var submitted = await queue.DispatchAsync(job.Id);
Check(submitted.State == JobState.Submitted && submitted.SpoolerJobId == "test-1", "submitted receipt");
await Throws<InvalidOperationException>(() => queue.DispatchAsync(job.Id));
Check(adapter.Calls == 1, "no duplicate dispatch");
Check(queue.Audit().Count == 4, "audit of capture, approval, dispatch and submission");
var cancelled = queue.Capture("PC2", "sample", "artifact-2", options, tariff, pages, PricingMode.Fixed);
queue.Cancel(cancelled.Id, "operator");
await Throws<InvalidOperationException>(() => queue.DispatchAsync(cancelled.Id));
await Throws<ArgumentException>(() => Task.FromResult(queue.Capture("PC", "sample", "artifact-3", options with { DestinationQueue = "unmanaged" }, tariff, pages, PricingMode.Fixed)));
await Throws<ArgumentOutOfRangeException>(() => Task.FromResult(PricingEngine.Calculate(tariff, [new(1, true, 101)], 1, ColorMode.Color, PricingMode.Coverage)));
var disabled = new PrintQueue(["Physical"], new DisabledDispatcher());
var uncertain = disabled.Capture("PC", "sample", "artifact-4", options, tariff, pages, PricingMode.Fixed);
disabled.Approve(uncertain.Id, "operator");
await Throws<InvalidOperationException>(() => disabled.DispatchAsync(uncertain.Id));
Check(disabled.Get(uncertain.Id).State == JobState.DispatchUncertain, "failed dispatch needs reconciliation");
await Throws<InvalidOperationException>(() => disabled.DispatchAsync(uncertain.Id));
Console.WriteLine("All core checks passed.");

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception("Failed: " + name);
    Console.WriteLine("PASS: " + name);
}
static async Task Throws<T>(Func<Task> action) where T : Exception
{
    try { await action(); } catch (T) { return; }
    throw new Exception("Expected " + typeof(T).Name);
}
sealed class FakeDispatcher : IPrintDispatcher
{
    public int Calls { get; private set; }
    public Task<DispatchReceipt> SubmitAsync(PrintJob approvedJob, CancellationToken cancellationToken)
    {
        if (approvedJob.State != JobState.Approved) throw new InvalidOperationException();
        Calls++;
        return Task.FromResult(new DispatchReceipt("test-1"));
    }
}
