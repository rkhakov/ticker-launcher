using System.Collections.Concurrent;
using IBApi;
using TickerLauncher.Core.Contracts;
using TickerLauncher.Core.Reconnect;
using TickerLauncher.Core.Text;
using TickerLauncher.Core.Ticker;

namespace TickerLauncher.Ib;

public enum LinkState
{
    Disconnected = 0,
    Connecting,
    Connected
}

public sealed record DisplayGroupRow(int GroupId, string ContractInfo, string Symbol);

public sealed record LaunchResult(
    bool Ok,
    string Symbol,
    int Group,
    int ConId,
    string ContractInfo,
    LaunchError Error,
    string Message,
    bool Confirmed = false,
    string LongName = "",
    string PrimaryExchange = "")
{
    public static LaunchResult Fail(LaunchError error, string? detail = null) =>
        new(false, "", 0, 0, "", error, UserText.For(error, detail));
}

public sealed record SelfTestReport(
    bool Connected,
    bool AaplIsUsStock,
    int AaplConId,
    string AaplPrimary,
    IReadOnlyList<int> DisplayGroups,
    LaunchError Error,
    string Detail);

public sealed class TwConnectionOptions
{
    public string Host { get; init; } = "127.0.0.1";

    public int Port { get; init; } = 7497;

    public int ClientId { get; init; } = 77;

    public int DefaultGroup { get; init; } = 1;

    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);

    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(8);

    public TimeSpan UpdateSettle { get; init; } = TimeSpan.FromMilliseconds(250);

    public TimeSpan GroupConfirmTimeout { get; init; } = TimeSpan.FromSeconds(1);

    public Func<int, bool, TimeSpan>? Backoff { get; init; }
}

/// <summary>
/// Talks to TWS through the official C# client (EClientSocket / EReader / EWrapper).
/// Market-data and order calls are never issued. Display-group changes use
/// queryDisplayGroups, subscribeToGroupEvents and updateDisplayGroup only.
/// </summary>
public sealed class TwConnection : IAsyncDisposable
{
    private readonly object _gate = new();
    // One launch at a time: launches into one group share its subscription's request id, so overlapping
    // ones would take each other's confirmation, and their updates could reach TWS in either order.
    private readonly SemaphoreSlim _launches = new(1, 1);
    private TwConnectionOptions _options;
    private LiveLink? _link;
    private CancellationTokenSource? _loopCts;
    private CancellationTokenSource? _delayCts;
    private Task? _loop;
    private int _generation;
    private volatile bool _immediateRetry;

    public TwConnection(TwConnectionOptions options) => _options = options;

    public LinkState State { get; private set; } = LinkState.Disconnected;

    public LaunchError LastConnectError { get; private set; } = LaunchError.None;

    public string LastConnectDetail { get; private set; } = "";

    public int Generation => _generation;

    public event Action<LinkState>? StateChanged;

    public event Action<string>? ApiTrace;

    /// <summary>A TWS callback threw on the pump thread. Raised there; the app logs it as an error.</summary>
    public event Action<string>? ApiError;

    public event Action? DisplayGroupsChanged;

    public IReadOnlyList<DisplayGroupRow> DisplayGroups
    {
        get
        {
            lock (_gate)
                return _groups.ToArray();
        }
    }

    private List<DisplayGroupRow> _groups = [];

    public void UpdateOptions(TwConnectionOptions options)
    {
        LiveLink? drop = null;
        lock (_gate)
        {
            var endpointChanged = !string.Equals(_options.Host, options.Host, StringComparison.OrdinalIgnoreCase)
                || _options.Port != options.Port
                || _options.ClientId != options.ClientId;
            _options = options;
            if (endpointChanged)
            {
                _immediateRetry = true;
                drop = _link;
            }
        }

        drop?.Disconnect();
        if (drop != null)
            CancelDelay();
    }

    public void ReconnectNow()
    {
        _immediateRetry = true;
        _link?.Disconnect();
        CancelDelay();
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_loop != null)
                return;
            _loopCts = new CancellationTokenSource();
            _loop = Task.Run(() => RunAsync(_loopCts.Token));
        }
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? cts;
        Task? loop;
        lock (_gate)
        {
            cts = _loopCts;
            loop = _loop;
            _loopCts = null;
            _loop = null;
        }

        if (cts == null)
        {
            _link?.Disconnect();
            return;
        }

        cts.Cancel();
        _link?.Disconnect();
        try
        {
            if (loop != null)
                await loop.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        cts.Dispose();
        SetState(LinkState.Disconnected);
    }

    /// <summary>
    /// Shows the ticker in its display group. Launches run one after another, in the order they were made.
    /// Cancelling one that has not reached TWS yet throws <see cref="OperationCanceledException"/> and sends
    /// nothing; once its update is sent, it still waits for its own confirmation, so a later launch into the
    /// same group never takes that confirmation for its own.
    /// </summary>
    public async Task<LaunchResult> LaunchAsync(string raw, CancellationToken cancellationToken = default)
    {
        if (!TickerParser.TryParse(raw, _options.DefaultGroup, out var parsed, out var parseError))
            return LaunchResult.Fail(UserText.FromTicker(parseError));

        await _launches.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await LaunchOneAsync(parsed, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _launches.Release();
        }
    }

    private async Task<LaunchResult> LaunchOneAsync(ParsedTicker parsed, CancellationToken cancellationToken)
    {
        var options = _options;
        if (!await WaitUntilAsync(() => IsLive(), options.RequestTimeout, cancellationToken).ConfigureAwait(false))
            return LaunchResult.Fail(LastConnectError == LaunchError.None ? LaunchError.NotConnected : LastConnectError);

        var link = _link;
        if (link == null)
            return LaunchResult.Fail(LaunchError.NotConnected);

        IReadOnlyList<ContractCandidate> rows;
        try
        {
            rows = await link.RequestStocksAsync(parsed.Symbol, options.RequestTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (TryUnwrap(ex, out var failure))
        {
            cancellationToken.ThrowIfCancellationRequested();
            return LaunchResult.Fail(failure.Error, failure.Detail);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var selection = StockContractSelector.Select(parsed.Symbol, rows);
        if (!selection.Ok || selection.Contract == null)
        {
            var error = selection.Error == SelectionError.NotAStock ? LaunchError.NotAStock : LaunchError.NotFound;
            return LaunchResult.Fail(error);
        }

        var contractInfo = DisplayGroupFormat.ForSmart(selection.Contract.ConId);
        bool confirmed;
        try
        {
            confirmed = await link.ShowInGroupAsync(parsed.DisplayGroup, contractInfo, selection.Contract.ConId, options.RequestTimeout, options.GroupConfirmTimeout, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (TryUnwrap(ex, out var failure))
        {
            return LaunchResult.Fail(failure.Error, failure.Detail);
        }

        var message = confirmed
            ? $"TWS подтвердил {selection.Contract.Symbol} в группе {parsed.DisplayGroup}"
            : $"TWS не подтвердил — окна не привязаны к группе {parsed.DisplayGroup}?";
        return new LaunchResult(true, selection.Contract.Symbol, parsed.DisplayGroup, selection.Contract.ConId, contractInfo, LaunchError.None, message, confirmed,
            selection.Contract.LongName, selection.Contract.PrimaryExchange);
    }

    /// <summary>
    /// Connects if needed, resolves AAPL as a stock and lists display groups.
    /// Does not subscribe, does not call updateDisplayGroup, does not place orders.
    /// </summary>
    public async Task<SelfTestReport> SelfTestAsync(CancellationToken cancellationToken = default)
    {
        var options = _options;
        if (!await WaitUntilAsync(() => IsLive(), options.ConnectTimeout + options.RequestTimeout, cancellationToken).ConfigureAwait(false))
        {
            var error = LastConnectError == LaunchError.None ? LaunchError.NotConnected : LastConnectError;
            return new SelfTestReport(false, false, 0, "", [], error, UserText.For(error));
        }

        var link = _link;
        if (link == null)
            return new SelfTestReport(false, false, 0, "", [], LaunchError.NotConnected, UserText.For(LaunchError.NotConnected));

        try
        {
            var rows = await link.RequestStocksAsync("AAPL", options.RequestTimeout, cancellationToken).ConfigureAwait(false);
            var selection = StockContractSelector.Select("AAPL", rows);
            var groups = await link.QueryGroupsAsync(options.RequestTimeout, cancellationToken).ConfigureAwait(false);
            if (!selection.Ok || selection.Contract == null)
            {
                var error = selection.Error == SelectionError.NotAStock ? LaunchError.NotAStock : LaunchError.NotFound;
                return new SelfTestReport(true, false, 0, "", groups, error, UserText.For(error));
            }

            return new SelfTestReport(
                true,
                true,
                selection.Contract.ConId,
                selection.Contract.PrimaryExchange,
                groups,
                LaunchError.None,
                "");
        }
        catch (Exception ex) when (TryUnwrap(ex, out var failure))
        {
            return new SelfTestReport(IsLive(), false, 0, "", [], failure.Error, UserText.For(failure.Error, failure.Detail));
        }
    }

    private static bool TryUnwrap(Exception exception, out LaunchFailedException failure)
    {
        if (exception is LaunchFailedException direct)
        {
            failure = direct;
            return true;
        }

        if (exception is AggregateException aggregate && aggregate.InnerException is LaunchFailedException inner)
        {
            failure = inner;
            return true;
        }

        failure = null!;
        return false;
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private bool IsLive()
    {
        var link = _link;
        return link != null && link.Socket.IsConnected() && State == LinkState.Connected;
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        var attempt = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            SetState(LinkState.Connecting);
            var outcome = await ConnectOnceAsync(cancellationToken).ConfigureAwait(false);
            if (outcome == LaunchError.None)
            {
                attempt = 0;
                LastConnectError = LaunchError.None;
                Interlocked.Increment(ref _generation);
                SetState(LinkState.Connected);
                var link = _link;
                if (link != null)
                {
                    try
                    {
                        await link.Closed.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    LastConnectDetail = string.IsNullOrWhiteSpace(link.SocketFault)
                        ? "connection closed by TWS"
                        : "connection closed: " + link.SocketFault;
                }
            }
            else
            {
                LastConnectError = outcome;
                SetState(LinkState.Disconnected);
            }

            if (cancellationToken.IsCancellationRequested)
                break;

            SetState(LinkState.Disconnected);
            var backoff = _options.Backoff ?? ReconnectBackoff.Delay;
            var delay = _immediateRetry ? TimeSpan.Zero : backoff(attempt, outcome == LaunchError.ClientIdInUse);
            _immediateRetry = false;
            attempt++;
            var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _delayCts = delayCts;
            try
            {
                await Task.Delay(delay, delayCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                _immediateRetry = true;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            finally
            {
                if (ReferenceEquals(_delayCts, delayCts))
                    _delayCts = null;
                delayCts.Dispose();
            }
        }
    }

    private async Task<LaunchError> ConnectOnceAsync(CancellationToken cancellationToken)
    {
        var options = _options;
        var link = new LiveLink();
        var connectTask = Task.Run(() =>
        {
            try
            {
                link.Socket.eConnect(options.Host, options.Port, options.ClientId);
            }
            catch (Exception ex)
            {
                link.NoteLocalFailure(ex.Message);
            }
        }, CancellationToken.None);

        var finished = await Task.WhenAny(connectTask, Task.Delay(options.ConnectTimeout, cancellationToken)).ConfigureAwait(false);
        if (finished != connectTask)
        {
            link.Disconnect();
            try
            {
                await connectTask.ConfigureAwait(false);
            }
            catch
            {
                // The socket close unblocks eConnect.
            }

            LastConnectDetail = cancellationToken.IsCancellationRequested
                ? "connect cancelled"
                : $"timeout opening {options.Host}:{options.Port} before TWS accepted the socket";
            return cancellationToken.IsCancellationRequested ? LaunchError.NotConnected : LaunchError.Timeout;
        }

        await connectTask.ConfigureAwait(false);
        if (!link.Socket.IsConnected())
        {
            link.Disconnect();
            if (link.SawClientIdInUse)
            {
                LastConnectDetail = "clientId " + options.ClientId + " is already in use (326). " + Describe(link);
                return LaunchError.ClientIdInUse;
            }

            LastConnectDetail = "socket refused or API disabled on " + options.Host + ":" + options.Port + ". " + Describe(link);
            return LaunchError.ConnectionRefused;
        }

        // Official sample: create the reader only after the version handshake.
        // https://interactivebrokers.github.io/tws-api/connection.html
        var reader = new EReader(link.Socket, link.Signal);
        reader.Start();
        var pump = new Thread(() =>
        {
            while (link.Socket.IsConnected())
            {
                link.Signal.waitForSignal();
                Drain(reader.processMsgs, link.Signal, ex => ApiError?.Invoke("tws pump: " + ex));
            }
        })
        {
            IsBackground = true,
            Name = "TickerLauncher.TwsPump"
        };
        pump.Start();

        var ready = await Task.WhenAny(
            link.NextValidId.Task,
            link.Fatal.Task,
            link.Closed.Task,
            Task.Delay(options.ConnectTimeout, cancellationToken)).ConfigureAwait(false);

        if (!link.NextValidId.Task.IsCompletedSuccessfully)
        {
            // The reader can signal a reset before the pump decodes the frame already queued.
            await Task.WhenAny(link.Fatal.Task, Task.Delay(400, cancellationToken)).ConfigureAwait(false);
        }

        if (link.SawClientIdInUse || (link.Fatal.Task.IsCompletedSuccessfully && link.Fatal.Task.Result.Code == 326))
        {
            link.Disconnect();
            LastConnectDetail = "clientId " + options.ClientId + " is already in use (326). " + Describe(link);
            return LaunchError.ClientIdInUse;
        }

        if (ready != link.NextValidId.Task || !link.NextValidId.Task.IsCompletedSuccessfully)
        {
            link.Disconnect();
            if (cancellationToken.IsCancellationRequested)
            {
                LastConnectDetail = "connect cancelled";
                return LaunchError.NotConnected;
            }

            LastConnectDetail = "handshake timeout waiting for nextValidId on " + options.Host + ":" + options.Port
                + ". TWS may be showing Accept incoming connection. " + Describe(link);
            return link.SawClientIdInUse ? LaunchError.ClientIdInUse : LaunchError.Timeout;
        }

        link.Trace = line => ApiTrace?.Invoke(line);
        link.GroupsPublished = PublishGroups;
        try
        {
            await link.WatchAllGroupsAsync(_options.DefaultGroup, _options.RequestTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ApiTrace?.Invoke("watch groups failed: " + ex.Message);
        }

        lock (_gate)
            _link = link;
        LastConnectDetail = "connected, nextValidId received";
        return LaunchError.None;
    }

    /// <summary>
    /// Decodes the queued messages. EReader.processMsgs has no handler of its own: an exception from an
    /// EWrapper callback on this background thread would end the process, so it is caught here.
    /// processMsgs stops at that message, and the ones queued after it would wait until TWS sends
    /// another, so the pump is signalled again to decode them now.
    /// </summary>
    internal static void Drain(Action processMsgs, EReaderSignal signal, Action<Exception> fault)
    {
        try
        {
            processMsgs();
        }
        catch (Exception ex)
        {
            signal.issueSignal();
            try
            {
                fault(ex);
            }
            catch
            {
                // Logging must not take the pump down either.
            }
        }
    }

    private void PublishGroups(IReadOnlyList<DisplayGroupRow> rows)
    {
        lock (_gate)
            _groups = rows.ToList();
        DisplayGroupsChanged?.Invoke();
    }

    private static string Describe(LiveLink link)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(link.SocketFault))
            parts.Add("socket: " + link.SocketFault);
        if (link.Fatal.Task.IsCompletedSuccessfully)
            parts.Add("api " + link.Fatal.Task.Result.Code + ": " + link.Fatal.Task.Result.Message);
        return parts.Count == 0 ? "no api error text" : string.Join("; ", parts);
    }

    private void CancelDelay()
    {
        try
        {
            _delayCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void SetState(LinkState state)
    {
        if (State == state)
            return;
        State = state;
        StateChanged?.Invoke(state);
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> ready, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var started = Environment.TickCount64;
        while (!ready())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Environment.TickCount64 - started > timeout.TotalMilliseconds)
                return false;
            await Task.Delay(20, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    private sealed class LaunchFailedException : Exception
    {
        public LaunchFailedException(LaunchError error, string? detail = null) : base(detail ?? error.ToString())
        {
            Error = error;
            Detail = detail;
        }

        public LaunchError Error { get; }

        public string? Detail { get; }
    }

    private sealed class LiveLink : DefaultEWrapper
    {
        private readonly object _send = new();
        private readonly ConcurrentDictionary<int, ContractWait> _contracts = new();
        private readonly ConcurrentDictionary<int, TaskCompletionSource<string>> _groupLists = new();
        private readonly ConcurrentDictionary<int, TaskCompletionSource<(int Code, string Message)>> _requestErrors = new();
        private int _nextId = 1000;
        private readonly Dictionary<int, GroupSub> _subs = new();
        private readonly ConcurrentDictionary<int, TaskCompletionSource<string>> _nextUpdate = new();

        public LiveLink()
        {
            Signal = new EReaderMonitorSignal();
            Socket = new EClientSocket(this, Signal);
            NextValidId = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            Closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Fatal = new TaskCompletionSource<(int Code, string Message)>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public EReaderSignal Signal { get; }

        public EClientSocket Socket { get; }

        public TaskCompletionSource<int> NextValidId { get; }

        public TaskCompletionSource<bool> Closed { get; }

        public TaskCompletionSource<(int Code, string Message)> Fatal { get; }

        public bool SawClientIdInUse { get; private set; }

        public void NoteLocalFailure(string message) => Fatal.TrySetResult((502, message));

        public void Disconnect()
        {
            try
            {
                if (Socket.IsConnected())
                    Socket.eDisconnect();
            }
            catch
            {
                // Already closed.
            }

            Closed.TrySetResult(true);
            FailPending();
        }

        public async Task<IReadOnlyList<ContractCandidate>> RequestStocksAsync(string symbol, TimeSpan timeout, CancellationToken cancellationToken)
        {
            var id = NextRequestId();
            var wait = new ContractWait();
            _contracts[id] = wait;
            var errors = ArmError(id);
            var contract = new Contract
            {
                Symbol = symbol,
                SecType = "STK",
                Exchange = "SMART",
                Currency = "USD"
            };

            lock (_send)
                Socket.reqContractDetails(id, contract);

            var completed = await Task.WhenAny(wait.Done.Task, errors.Task, Task.Delay(timeout, cancellationToken)).ConfigureAwait(false);
            _contracts.TryRemove(id, out _);
            _requestErrors.TryRemove(id, out _);
            if (completed == errors.Task)
            {
                var error = errors.Task.Result;
                if (error.Code == 200)
                    return wait.Items;
                throw new LaunchFailedException(LaunchError.Api, error.Message);
            }

            if (completed != wait.Done.Task)
                throw new LaunchFailedException(LaunchError.Timeout);

            return wait.Done.Task.Result;
        }

        public async Task<IReadOnlyList<int>> QueryGroupsAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            var id = NextRequestId();
            var wait = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            _groupLists[id] = wait;
            var errors = ArmError(id);
            lock (_send)
                Socket.queryDisplayGroups(id);

            var completed = await Task.WhenAny(wait.Task, errors.Task, Task.Delay(timeout, cancellationToken)).ConfigureAwait(false);
            _groupLists.TryRemove(id, out _);
            _requestErrors.TryRemove(id, out _);
            if (completed == errors.Task)
                throw new LaunchFailedException(LaunchError.Api, errors.Task.Result.Message);
            if (completed != wait.Task)
                throw new LaunchFailedException(LaunchError.Timeout);

            return ParseGroups(wait.Task.Result);
        }

        public async Task WatchAllGroupsAsync(int preferredGroup, TimeSpan timeout, CancellationToken cancellationToken)
        {
            var groups = await QueryGroupsAsync(timeout, cancellationToken).ConfigureAwait(false);
            Trace?.Invoke("queryDisplayGroups -> " + (groups.Count == 0 ? "(empty)" : string.Join("|", groups)));
            foreach (var group in groups)
                await EnsureSubscribedAsync(group, timeout, cancellationToken).ConfigureAwait(false);
            if (preferredGroup is >= 1 and <= 7 && !groups.Contains(preferredGroup))
                await EnsureSubscribedAsync(preferredGroup, timeout, cancellationToken).ConfigureAwait(false);
        }

        /// <param name="beforeSend">Cancels the launch up to the moment the update is sent. After that it is not
        /// cancellable: the update reaches TWS, and its echo must be taken by this launch, not the next one.</param>
        public async Task<bool> ShowInGroupAsync(int group, string contractInfo, int conId, TimeSpan timeout, TimeSpan confirmTimeout, CancellationToken beforeSend)
        {
            // A subscription that is cancelled halfway would be left on TWS, so it always completes.
            var sub = await EnsureSubscribedAsync(group, timeout, CancellationToken.None).ConfigureAwait(false);
            beforeSend.ThrowIfCancellationRequested();
            var cancellationToken = CancellationToken.None;
            var wait = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            _nextUpdate[sub.RequestId] = wait;
            var errors = ArmError(sub.RequestId);
            Trace?.Invoke($"updateDisplayGroup({sub.RequestId}, {contractInfo}) group={group}");
            lock (_send)
                Socket.updateDisplayGroup(sub.RequestId, contractInfo);

            // Docs: updateDisplayGroup has no success reply. The subscription's displayGroupUpdated
            // fires again when the selected contract in that group changes.
            var settled = await Task.WhenAny(wait.Task, errors.Task, Task.Delay(confirmTimeout, cancellationToken)).ConfigureAwait(false);
            _requestErrors.TryRemove(sub.RequestId, out _);
            _nextUpdate.TryRemove(sub.RequestId, out _);
            if (settled == errors.Task)
                throw new LaunchFailedException(LaunchError.Api, errors.Task.Result.Message);
            if (settled != wait.Task)
            {
                Trace?.Invoke($"display group {group} was not confirmed within {confirmTimeout.TotalSeconds:0.#}s");
                return false;
            }

            var echoed = wait.Task.Result ?? "";
            var confirmed = echoed.Contains(conId.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
            Trace?.Invoke(confirmed
                ? $"display group {group} confirmed {echoed}"
                : $"display group {group} echoed '{echoed}', expected conId {conId}");
            return confirmed;
        }

        private async Task<GroupSub> EnsureSubscribedAsync(int group, TimeSpan timeout, CancellationToken cancellationToken)
        {
            var reqId = NextRequestId();
            var sub = new GroupSub(group, reqId);
            lock (_subs)
            {
                if (_subs.TryGetValue(group, out var existing))
                    return existing;
                _subs[group] = sub;
            }
            var updated = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            _nextUpdate[reqId] = updated;
            var errors = ArmError(reqId);
            Trace?.Invoke($"subscribeToGroupEvents({reqId}, {group})");
            lock (_send)
                Socket.subscribeToGroupEvents(reqId, group);

            var completed = await Task.WhenAny(updated.Task, errors.Task, Task.Delay(timeout, cancellationToken)).ConfigureAwait(false);
            _requestErrors.TryRemove(reqId, out _);
            _nextUpdate.TryRemove(reqId, out _);
            if (completed == errors.Task)
            {
                RemoveSub(group, sub);
                throw new LaunchFailedException(LaunchError.Api, errors.Task.Result.Message);
            }

            if (completed != updated.Task)
            {
                RemoveSub(group, sub);
                throw new LaunchFailedException(LaunchError.Timeout, $"subscribeToGroupEvents({reqId}, {group}) timed out");
            }

            sub.ContractInfo = updated.Task.Result ?? "";
            Publish();
            return sub;
        }

        public override void nextValidId(int orderId) => NextValidId.TrySetResult(orderId);

        public override void connectionClosed()
        {
            Closed.TrySetResult(true);
            FailPending();
        }

        public override void error(Exception e)
        {
            // A socket reset often arrives in the same beat as a queued 326.
            // Leave Fatal for that API error; connectionClosed covers the drop.
            SocketFault = e.Message;
        }

        public string? SocketFault { get; private set; }

        public Action<string>? Trace { get; set; }

        public Action<IReadOnlyList<DisplayGroupRow>>? GroupsPublished { get; set; }

        public override void error(int id, long errorTime, int errorCode, string errorMsg, string advancedOrderRejectJson)
        {
            Trace?.Invoke($"error({id}, {errorCode}, {errorMsg})");
            if (IsInformational(errorCode))
                return;

            if (errorCode == 326)
            {
                SawClientIdInUse = true;
                Fatal.TrySetResult((326, errorMsg));
            }

            if (_requestErrors.TryGetValue(id, out var pending))
                pending.TrySetResult((errorCode, errorMsg ?? ""));

            if (errorCode == 200 && _contracts.TryGetValue(id, out var contracts))
                contracts.Done.TrySetResult(contracts.Items);
        }

        public override void contractDetails(int reqId, ContractDetails contractDetails)
        {
            if (!_contracts.TryGetValue(reqId, out var wait) || contractDetails?.Contract == null)
                return;

            var contract = contractDetails.Contract;
            wait.Items.Add(new ContractCandidate(
                contract.ConId,
                contract.Symbol ?? "",
                contract.SecType ?? "",
                contract.Currency ?? "",
                contract.Exchange ?? "",
                contract.PrimaryExch ?? "",
                contract.LocalSymbol ?? "",
                contractDetails.LongName ?? ""));
        }

        public override void contractDetailsEnd(int reqId)
        {
            if (_contracts.TryGetValue(reqId, out var wait))
                wait.Done.TrySetResult(wait.Items);
        }

        public override void displayGroupList(int reqId, string groups)
        {
            Trace?.Invoke($"displayGroupList({reqId}, {groups})");
            if (_groupLists.TryGetValue(reqId, out var wait))
                wait.TrySetResult(groups ?? "");
        }

        public override void displayGroupUpdated(int reqId, string contractInfo)
        {
            var info = contractInfo ?? "";
            Trace?.Invoke($"displayGroupUpdated({reqId}, {info})");
            if (_nextUpdate.TryRemove(reqId, out var wait))
                wait.TrySetResult(info);

            GroupSub? sub = null;
            lock (_subs)
            {
                sub = _subs.Values.FirstOrDefault(item => item.RequestId == reqId);
            }

            if (sub == null)
                return;

            sub.ContractInfo = info;
            Publish();
            if (TryParseConId(info, out var conId))
                _ = ResolveSymbolAsync(sub, conId);
        }

        private async Task ResolveSymbolAsync(GroupSub sub, int conId)
        {
            try
            {
                var rows = await RequestByConIdAsync(conId, TimeSpan.FromSeconds(4), CancellationToken.None).ConfigureAwait(false);
                var match = rows.FirstOrDefault();
                if (match == null || string.IsNullOrWhiteSpace(match.Symbol))
                    return;
                sub.Symbol = match.Symbol;
                Publish();
            }
            catch (Exception ex)
            {
                Trace?.Invoke("conId " + conId + " lookup failed: " + ex.Message);
            }
        }

        private async Task<IReadOnlyList<ContractCandidate>> RequestByConIdAsync(int conId, TimeSpan timeout, CancellationToken cancellationToken)
        {
            var id = NextRequestId();
            var wait = new ContractWait();
            _contracts[id] = wait;
            var errors = ArmError(id);
            var contract = new Contract { ConId = conId, Exchange = "SMART" };
            lock (_send)
                Socket.reqContractDetails(id, contract);
            var completed = await Task.WhenAny(wait.Done.Task, errors.Task, Task.Delay(timeout, cancellationToken)).ConfigureAwait(false);
            _contracts.TryRemove(id, out _);
            _requestErrors.TryRemove(id, out _);
            if (completed == wait.Done.Task)
                return wait.Done.Task.Result;
            return [];
        }

        private void RemoveSub(int group, GroupSub sub)
        {
            lock (_subs)
            {
                if (_subs.TryGetValue(group, out var current) && ReferenceEquals(current, sub))
                    _subs.Remove(group);
            }
        }

        private void Publish()
        {
            // _subs is written from pool threads (EnsureSubscribedAsync) and read here on the
            // TWS pump thread. Snapshot under the lock so enumeration never races a write.
            List<DisplayGroupRow> rows;
            long version;
            lock (_subs)
            {
                rows = _subs.Values
                    .OrderBy(item => item.GroupId)
                    .Select(item => new DisplayGroupRow(item.GroupId, item.ContractInfo, item.Symbol))
                    .ToList();
                version = ++_snapshotVersion;
            }

            // Two threads can publish at once. Drop a snapshot that is older than the one
            // already delivered, so a stale list never overwrites a newer one.
            lock (_publishGate)
            {
                if (version <= _publishedVersion)
                    return;
                _publishedVersion = version;
                GroupsPublished?.Invoke(rows);
            }
        }

        private readonly object _publishGate = new();
        private long _snapshotVersion;
        private long _publishedVersion;

        private static bool TryParseConId(string contractInfo, out int conId)
        {
            conId = 0;
            if (string.IsNullOrWhiteSpace(contractInfo) || contractInfo.Equals("none", StringComparison.OrdinalIgnoreCase))
                return false;
            var at = contractInfo.IndexOf('@');
            var head = at > 0 ? contractInfo[..at] : contractInfo;
            return int.TryParse(head, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out conId) && conId > 0;
        }

        private sealed class GroupSub(int groupId, int requestId)
        {
            public int GroupId { get; } = groupId;
            public int RequestId { get; } = requestId;
            public string ContractInfo { get; set; } = "";
            public string Symbol { get; set; } = "";
        }

        private int NextRequestId() => Interlocked.Increment(ref _nextId);

        private TaskCompletionSource<(int Code, string Message)> ArmError(int id)
        {
            var source = new TaskCompletionSource<(int Code, string Message)>(TaskCreationOptions.RunContinuationsAsynchronously);
            _requestErrors[id] = source;
            return source;
        }

        private void FailPending()
        {
            foreach (var wait in _contracts.Values)
                wait.Done.TrySetException(new LaunchFailedException(LaunchError.NotConnected));
            foreach (var wait in _groupLists.Values)
                wait.TrySetException(new LaunchFailedException(LaunchError.NotConnected));
            foreach (var wait in _nextUpdate.Values)
                wait.TrySetException(new LaunchFailedException(LaunchError.NotConnected));
        }

        private static IReadOnlyList<int> ParseGroups(string groups)
        {
            if (string.IsNullOrWhiteSpace(groups))
                return [];

            var parsed = new List<int>();
            foreach (var piece in groups.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (int.TryParse(piece, out var group) && group is >= 1 and <= 7 && !parsed.Contains(group))
                    parsed.Add(group);
            }

            return parsed;
        }

        private static bool IsInformational(int code) => code is 1100 or 1101 or 1102 or 2103 or 2104 or 2105 or 2106 or 2107 or 2108 or 2119 or 2150 or 2158 or 2176;

        private sealed class ContractWait
        {
            public List<ContractCandidate> Items { get; } = [];

            public TaskCompletionSource<IReadOnlyList<ContractCandidate>> Done { get; } =
                new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
}
