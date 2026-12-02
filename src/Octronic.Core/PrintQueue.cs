namespace Octronic.Core;

public enum JobState { PendingApproval, Approved, Dispatching, Submitted, DispatchUncertain, Cancelled }
public sealed record PrintOptions(string Paper, int Copies, ColorMode Color, string DestinationQueue);
public sealed record PrintJob(Guid Id, string Source, string DocumentName, string ArtifactId,
    PrintOptions Options, Quote Quote, JobState State, string? ApprovedBy, DateTimeOffset? ApprovedAt,
    string? SpoolerJobId);
public sealed record AuditEvent(Guid JobId, string Actor, JobState State, DateTimeOffset At);
public sealed record DispatchReceipt(string SpoolerJobId);

// Implement only in the trusted service. Never accept raw printer data from an operator endpoint.
public interface IPrintDispatcher
{
    Task<DispatchReceipt> SubmitAsync(PrintJob approvedJob, CancellationToken cancellationToken);
}
public sealed class DisabledDispatcher : IPrintDispatcher
{
    public Task<DispatchReceipt> SubmitAsync(PrintJob approvedJob, CancellationToken cancellationToken)
        => throw new InvalidOperationException("Physical dispatch is not configured.");
}

// In-memory reference implementation. Persistence and caller authentication are mandatory before deployment.
public sealed class PrintQueue
{
    private readonly object gate = new();
    private readonly Dictionary<Guid, PrintJob> jobs = new();
    private readonly List<AuditEvent> events = new();
    private readonly HashSet<string> destinations;
    private readonly IPrintDispatcher dispatcher;

    public PrintQueue(IEnumerable<string> allowedPhysicalQueues, IPrintDispatcher dispatcher)
    {
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        destinations = new HashSet<string>(allowedPhysicalQueues, StringComparer.OrdinalIgnoreCase);
        if (destinations.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Invalid destination.");
    }
    public PrintJob Capture(string source, string documentName, string artifactId, PrintOptions options,
        Tariff tariff, IEnumerable<PageAnalysis> pages, PricingMode pricing)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentName);
        ArgumentException.ThrowIfNullOrWhiteSpace(artifactId);
        if (!destinations.Contains(options.DestinationQueue))
            throw new ArgumentException("Destination is not managed.");
        if (!string.Equals(options.Paper, tariff.Paper, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Tariff does not match paper.");
        var quote = PricingEngine.Calculate(tariff, pages, options.Copies, options.Color, pricing);
        var job = new PrintJob(Guid.NewGuid(), source, documentName, artifactId, options, quote,
            JobState.PendingApproval, null, null, null);
        lock (gate) { Save(job, source); }
        return job;
    }
    public PrintJob Get(Guid id) { lock (gate) return jobs[id]; }
    public IReadOnlyList<AuditEvent> Audit() { lock (gate) return events.ToArray(); }
    public PrintJob Approve(Guid id, string operatorId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operatorId);
        lock (gate)
        {
            var job = Require(id, JobState.PendingApproval) with {
                State = JobState.Approved, ApprovedBy = operatorId, ApprovedAt = DateTimeOffset.UtcNow
            };
            Save(job, operatorId); return job;
        }
    }
    public PrintJob Cancel(Guid id, string operatorId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operatorId);
        lock (gate)
        {
            var job = jobs[id];
            if (job.State is not (JobState.PendingApproval or JobState.Approved))
                throw new InvalidOperationException("Job cannot be cancelled in this state.");
            job = job with { State = JobState.Cancelled };
            Save(job, operatorId); return job;
        }
    }
    public async Task<PrintJob> DispatchAsync(Guid id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        PrintJob approved;
        lock (gate)
        {
            approved = Require(id, JobState.Approved);
            Save(approved with { State = JobState.Dispatching }, "dispatcher");
        }
        try
        {
            var receipt = await dispatcher.SubmitAsync(approved, cancellationToken).ConfigureAwait(false);
            ArgumentException.ThrowIfNullOrWhiteSpace(receipt.SpoolerJobId);
            lock (gate)
            {
                var submitted = approved with { State = JobState.Submitted, SpoolerJobId = receipt.SpoolerJobId };
                Save(submitted, "dispatcher"); return submitted;
            }
        }
        catch
        {
            // An exception does not establish that nothing was sent. Never retry automatically.
            lock (gate) Save(approved with { State = JobState.DispatchUncertain }, "dispatcher");
            throw;
        }
    }
    private PrintJob Require(Guid id, JobState expected)
    {
        var job = jobs[id];
        if (job.State != expected) throw new InvalidOperationException($"Expected {expected}, got {job.State}.");
        return job;
    }
    private void Save(PrintJob job, string actor)
    {
        jobs[job.Id] = job;
        events.Add(new AuditEvent(job.Id, actor, job.State, DateTimeOffset.UtcNow));
    }
}
