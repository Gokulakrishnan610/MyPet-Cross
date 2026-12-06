using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Org.BouncyCastle.Tls;

namespace Rova.Core;

/// <summary>Manages models for the host. Implemented by the Windows app on top of Ollama.</summary>
public interface IModelService
{
    IReadOnlyList<ModelInfo> Entries { get; }
    RuntimeInfo Info { get; }
    string? Download(string name);
    void CancelDownload(string name);
    string? Delete(string name);
    Task RefreshAsync();
}

public delegate Task StreamingTask(string prompt, Action<string> onText, CancellationToken cancel);

/// <summary>The Windows side of RovaLink: pairing, a TLS 1.3 server and the job queue. It mirrors Mac Rova's MacCompanion.</summary>
public sealed class LinkHost : IDisposable
{
    private readonly object _gate = new();
    private readonly List<Job> _jobs = new();
    private readonly Dictionary<string, (LinkAction Action, CancellationTokenSource Cancel)> _workers = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _session;
    private Pairing? _pairing;
    private RovaTls.Identity? _identity;
    private int _revision;
    private int _connections;
    private bool _allowControl;
    private byte[]? _snapshot;
    private readonly Advertiser _advertiser = new();

    public event Action? Changed;

    public string Status { get; private set; } = "Sharing is off";
    /// <summary>The last reason a connection was dropped. Shown in diagnostics, never sent to clients.</summary>
    public string? LastConnectionError { get; private set; }
    public string PairingCode => _pairing?.Code ?? "";
    public string ComputerName { get; set; } = Environment.MachineName;
    /// <summary>The QR link. It carries this computer's private addresses as a fallback for Wi-Fi that blocks discovery.</summary>
    public string PairingLink => _pairing is null ? "" : Rova.Core.PairingLink.Make(_pairing, ComputerName, LocalAddresses(), Port);

    public static IReadOnlyList<string> LocalAddresses()
    {
        try
        {
            return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up
                            && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.Address.ToString()).Where(Rova.Core.PairingLink.IsPrivateIPv4).Distinct().Take(4).ToList();
        }
        catch { return Array.Empty<string>(); }
    }

    private List<string> CapabilityList()
    {
        var list = new List<string> { "chat", "screen" };
        if (Search is not null) list.Add("search");
        if (Automate is not null) list.Add("agent");
        if (Models is not null) list.Add("models");
        return list;
    }
    public int Port => (_listener?.LocalEndpoint as IPEndPoint)?.Port ?? 0;
    public bool Sharing => _listener is not null;

    public StreamingTask? Chat { get; set; }
    public StreamingTask? Automate { get; set; }
    public Func<string, CancellationToken, Task<string>>? Search { get; set; }
    public IModelService? Models { get; set; }

    /// <summary>The computer's owner must switch this on for each sharing session before a phone can run the agent.</summary>
    public bool AllowControl
    {
        get => _allowControl;
        set { _allowControl = value; Changed?.Invoke(); }
    }

    /// <summary>When a phone last asked for the screen. The app captures frames only while this is recent.</summary>
    public DateTime LastSnapshotRequest { get; private set; } = DateTime.MinValue;

    public byte[]? Snapshot
    {
        get { lock (_gate) return _snapshot; }
        set { lock (_gate) _snapshot = value; }
    }

    public IReadOnlyList<Job> Jobs
    {
        get { lock (_gate) return _jobs.Select(Copy).ToList(); }
    }

    private static Job Copy(Job j) => new() { Id = j.Id, Action = j.Action, Prompt = j.Prompt, State = j.State, Result = j.Result };

    public async Task StartAsync()
    {
        if (_listener is not null) return;
        Status = "Preparing a secure connection…";
        Changed?.Invoke();
        _identity = await Task.Run(() => RovaTls.CreateIdentity());
        _pairing = Pairing.Create(_identity.Fingerprint);
        _session = new CancellationTokenSource();
        var listener = new TcpListener(IPAddress.IPv6Any, 0);
        listener.Server.DualMode = true;
        listener.Start();
        _listener = listener;
        try { _advertiser.Start(ComputerName, Port); }
        catch (Exception e) { LastConnectionError = "Discovery could not start: " + e.Message; }
        Status = "Ready to connect · expires in one hour";
        Changed?.Invoke();
        var session = _session.Token;
        _ = Task.Run(() => AcceptLoop(listener, _pairing, _identity, session));
        _ = Task.Delay(TimeSpan.FromHours(1), session).ContinueWith(t => { if (!t.IsCanceled) Stop(); });
    }

    public void Stop()
    {
        _session?.Cancel();
        _advertiser.Stop();
        try { _listener?.Stop(); } catch { }
        _listener = null;
        _pairing = null;
        _identity = null;
        lock (_gate)
        {
            foreach (var worker in _workers.Values) worker.Cancel.Cancel();
            _workers.Clear();
            _jobs.Clear();
            _snapshot = null;
        }
        _allowControl = false;
        Status = "Sharing is off";
        Changed?.Invoke();
    }

    public void Dispose() => Stop();

    public void ClearFinished()
    {
        lock (_gate) _jobs.RemoveAll(j => !j.Active);
        Changed?.Invoke();
    }

    private async Task AcceptLoop(TcpListener listener, Pairing pairing, RovaTls.Identity identity, CancellationToken session)
    {
        while (!session.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(session); }
            catch { return; }
            if (Interlocked.Increment(ref _connections) > 8) { Interlocked.Decrement(ref _connections); client.Close(); continue; }
            _ = Task.Run(() => Serve(client, pairing, identity)).ContinueWith(_ => Interlocked.Decrement(ref _connections));
        }
    }

    private void Serve(TcpClient client, Pairing pairing, RovaTls.Identity identity)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var registration = deadline.Token.Register(() => { try { client.Close(); } catch { } });
        try
        {
            client.NoDelay = true;
            var protocol = new TlsServerProtocol(client.GetStream());
            protocol.Accept(new RovaTls.Server(identity));
            var stream = protocol.Stream;
            var request = Frames.ReadAsync<Request>(stream, deadline.Token).GetAwaiter().GetResult();
            // A wrong secret closes the connection without a reply.
            if (!CryptographicOperations.FixedTimeEquals(request.Token, pairing.Token)) return;
            var reply = Handle(request);
            reply.AllowsControl = _allowControl;
            reply.Capabilities = CapabilityList();
            lock (_gate) reply.Revision = ++_revision;
            Frames.WriteAsync(stream, reply, deadline.Token).GetAwaiter().GetResult();
            try { protocol.Close(); } catch { }
        }
        catch (Exception e)
        {
            // A rejected or disconnected client has no effect on queued work.
            LastConnectionError = e.ToString();
        }
        finally { client.Close(); }
    }

    private Reply Handle(Request request)
    {
        if (request.Version != RovaLink.Version) return new Reply { Error = "Update Rova on both devices." };
        switch (request.Operation)
        {
            case Operation.Status:
                break;
            case Operation.Snapshot:
                LastSnapshotRequest = DateTime.UtcNow;
                return new Reply { Snapshot = Snapshot };
            case Operation.Models:
            case Operation.PullModel:
            case Operation.CancelModel:
            case Operation.DeleteModel:
                return HandleModels(request);
            case Operation.Cancel:
                lock (_gate)
                {
                    var job = _jobs.FirstOrDefault(j => j.Id == request.Id && j.Active);
                    if (job is not null) { job.State = JobState.Cancelled; CancelWorker(job.Id); }
                }
                break;
            case Operation.RemoveJob:
                lock (_gate)
                {
                    var job = _jobs.FirstOrDefault(j => j.Id == request.Id);
                    if (job is not null) { if (job.Active) CancelWorker(job.Id); _jobs.Remove(job); }
                }
                break;
            case Operation.ClearJobs:
                lock (_gate)
                {
                    var everything = request.Prompt == "all";
                    foreach (var job in _jobs.Where(j => everything && j.Active)) CancelWorker(job.Id);
                    _jobs.RemoveAll(j => everything || !j.Active);
                }
                break;
            case Operation.Submit:
                var problem = Submit(request);
                if (problem is not null) return new Reply { Jobs = Jobs.ToList(), Error = problem };
                break;
        }
        Schedule();
        Changed?.Invoke();
        return new Reply { Jobs = Jobs.ToList() };
    }

    private void CancelWorker(string id)
    {
        if (_workers.TryGetValue(id, out var worker)) worker.Cancel.Cancel();
    }

    private string? Submit(Request request)
    {
        var prompt = request.Prompt ?? "";
        if (request.Id is null || request.Action is null || string.IsNullOrWhiteSpace(prompt)
            || System.Text.Encoding.UTF8.GetByteCount(prompt) > (request.Action == LinkAction.Search ? 450 : 4000))
            return "Enter a shorter request.";
        var action = request.Action.Value;
        if (action == LinkAction.OpenApp && !RovaLink.SupportedApps.Contains(prompt)) return "Select a supported app.";
        if (action == LinkAction.Automate && !_allowControl)
            return "Turn on “Allow my phone to control this computer” in Rova’s Computer Connection window.";
        lock (_gate)
        {
            if (_jobs.Any(j => j.Id == request.Id)) return null;
            if (_jobs.Count >= 12) return "This session has 12 tasks. Start a new session for more.";
            _jobs.Add(new Job { Id = request.Id, Action = action, Prompt = prompt,
                                State = action == LinkAction.OpenApp ? JobState.AwaitingApproval : JobState.Queued });
        }
        return null;
    }

    private Reply HandleModels(Request request)
    {
        var models = Models;
        if (models is null) return new Reply { Error = "Models are unavailable on this computer." };
        var name = request.Prompt ?? "";
        string? problem = null;
        switch (request.Operation)
        {
            case Operation.PullModel: problem = models.Download(name); break;
            case Operation.CancelModel: models.CancelDownload(name); break;
            case Operation.DeleteModel: problem = models.Delete(name); break;
        }
        _ = models.RefreshAsync();
        return new Reply { Jobs = Jobs.ToList(), Models = models.Entries.ToList(), Runtime = models.Info, Error = problem };
    }

    /// <summary>Approves or declines an app-open request from the phone. The Windows app calls this from its own window.</summary>
    public void ReviewApp(string id, bool approved, Func<string, bool> open)
    {
        lock (_gate)
        {
            var job = _jobs.FirstOrDefault(j => j.Id == id && j.State == JobState.AwaitingApproval && j.Action == LinkAction.OpenApp);
            if (job is null) return;
            if (!approved) { job.State = JobState.Cancelled; }
            else if (open(job.Prompt)) { job.State = JobState.Complete; job.Result = $"Windows accepted the request to open {job.Prompt}."; }
            else { job.State = JobState.Failed; job.Result = "This computer could not open that app."; }
        }
        Changed?.Invoke();
    }

    private void Schedule()
    {
        List<Job> start;
        lock (_gate)
        {
            start = new List<Job>();
            foreach (var job in _jobs.Where(j => j.State == JobState.Queued))
            {
                var limit = job.Action is LinkAction.Chat or LinkAction.Automate ? 1 : 2;
                var running = _workers.Values.Count(w => w.Action == job.Action) + start.Count(s => s.Action == job.Action);
                if (running >= limit) continue;
                job.State = JobState.Running;
                start.Add(job);
            }
            foreach (var job in start) _workers[job.Id] = (job.Action, new CancellationTokenSource());
        }
        foreach (var job in start) _ = Task.Run(() => Run(Copy(job)));
    }

    private void Update(string id, Action<Job> change)
    {
        lock (_gate)
        {
            var job = _jobs.FirstOrDefault(j => j.Id == id && j.Active);
            if (job is not null) change(job);
        }
        Changed?.Invoke();
    }

    private async Task Run(Job job)
    {
        CancellationTokenSource cancel;
        lock (_gate) cancel = _workers[job.Id].Cancel;
        var session = _pairing;
        try
        {
            switch (job.Action)
            {
                case LinkAction.Chat:
                    if (Chat is null) throw new LinkException("Chat is unavailable.");
                    await Chat(job.Prompt, chunk => Update(job.Id, j => j.Result = Trim(j.Result + chunk, 3000, keepStart: true)), cancel.Token);
                    break;
                case LinkAction.Automate:
                    if (Automate is null || !_allowControl) throw new LinkException("The agent is not allowed right now.");
                    await Automate(job.Prompt, text => Update(job.Id, j => j.Result = Trim(text, 3500, keepStart: false)), cancel.Token);
                    break;
                case LinkAction.Search:
                    if (Search is null) throw new LinkException("Search is unavailable.");
                    var text = await Search(job.Prompt, cancel.Token);
                    Update(job.Id, j => j.Result = Trim(text, 3000, keepStart: true));
                    break;
            }
            cancel.Token.ThrowIfCancellationRequested();
            if (_pairing == session) Update(job.Id, j => j.State = JobState.Complete);
        }
        catch (Exception e)
        {
            var cancelled = cancel.IsCancellationRequested || e is OperationCanceledException;
            if (_pairing == session)
                Update(job.Id, j => { j.State = cancelled ? JobState.Cancelled : JobState.Failed; if (!cancelled) j.Result = e.Message; });
        }
        finally
        {
            lock (_gate) _workers.Remove(job.Id);
            Schedule();
        }
    }

    private static string Trim(string text, int max, bool keepStart) =>
        text.Length <= max ? text : (keepStart ? text[..max] : text[^max..]);
}
