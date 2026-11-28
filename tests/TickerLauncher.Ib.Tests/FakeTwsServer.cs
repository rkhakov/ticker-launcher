using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Google.Protobuf;
using IBApi;
using IBApi.protobuf;

namespace TickerLauncher.Ib.Tests;

public sealed record FakeInstrument(
    int ConId,
    string Symbol,
    string SecType,
    string Currency,
    string Exchange,
    string PrimaryExchange,
    string LongName);

public sealed record CapturedContractRequest(int ReqId, string Symbol, string SecType, string Exchange, string Currency, int ConId = 0);

public sealed record CapturedSubscription(int ReqId, int GroupId);

public sealed record CapturedUpdate(int ReqId, int Group, string ContractInfo, bool Applied);

/// <summary>
/// In-process stand-in for TWS. Framing follows the official C# client:
/// EClient.sendConnectRequest, EDecoder.ProcessConnectAck, and the protobuf
/// path in EDecoder.ProcessIncomingMessage (message id + 200, then the payload
/// EClient writes in reqContractDataProtoBuf / queryDisplayGroupsProtoBuf /
/// subscribeToGroupEventsProtoBuf / updateDisplayGroupProtoBuf).
/// </summary>
public sealed class FakeTwsServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly Thread _thread;
    private readonly List<FakeInstrument> _catalog;
    private readonly object _gate = new();
    private TcpClient? _client;
    private volatile bool _stop;

    public FakeTwsServer(IEnumerable<FakeInstrument> catalog, string groups = "1|2|3|4|5|6|7")
    {
        _catalog = catalog.ToList();
        Groups = groups;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _thread = new Thread(AcceptLoop) { IsBackground = true, Name = "FakeTws" };
        _thread.Start();
    }

    public int Port { get; }

    public int ServerVersion { get; } = Constants.MaxVersion;

    public string Groups { get; set; }

    public bool RejectClientId { get; set; }

    /// <summary>While set and not signalled, contractDetailsEnd waits: a contract lookup stays in flight.</summary>
    public ManualResetEventSlim? HoldContractEnd { get; set; }

    /// <summary>While set and not signalled, the echo of updateDisplayGroup waits: the update is sent, not yet confirmed.</summary>
    public ManualResetEventSlim? HoldUpdateEcho { get; set; }

    public List<int> RawMessageIds { get; } = [];

    public List<int> LogicalMessageIds { get; } = [];

    public List<CapturedContractRequest> ContractRequests { get; } = [];

    public List<CapturedSubscription> Subscriptions { get; } = [];

    private readonly Dictionary<int, int> _subscriptionByRequest = new();

    public List<CapturedUpdate> Updates { get; } = [];

    public List<int> StartApiClientIds { get; } = [];

    public void Drop()
    {
        lock (_gate)
        {
            try
            {
                _client?.Close();
            }
            catch
            {
                // Already gone.
            }

            _client = null;
        }
    }

    public void Dispose()
    {
        _stop = true;
        Drop();
        _listener.Stop();
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    private void AcceptLoop()
    {
        while (!_stop)
        {
            TcpClient client;
            try
            {
                client = _listener.AcceptTcpClient();
            }
            catch
            {
                if (_stop)
                    return;
                continue;
            }

            client.NoDelay = true;
            lock (_gate)
                _client = client;

            try
            {
                Handle(client);
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or InvalidDataException)
            {
                // Peer dropped or the test closed the socket.
            }
            finally
            {
                try
                {
                    client.Close();
                }
                catch
                {
                    // Ignore.
                }
            }
        }
    }

    private void Handle(TcpClient client)
    {
        var stream = client.GetStream();
        var preamble = ReadExact(stream, 4);
        if (Encoding.ASCII.GetString(preamble, 0, 3) != "API")
            throw new InvalidDataException("Handshake does not start with API.");

        var helloLength = ReadBeInt(stream);
        _ = ReadExact(stream, helloLength);
        SendConnectAck(stream);

        // TcpClient.Connected is stale on Windows until an I/O poll, so the read loop
        // ends on EOF instead of trusting that flag.
        while (!_stop)
        {
            int length;
            try
            {
                length = ReadBeInt(stream);
            }
            catch (EndOfStreamException)
            {
                return;
            }

            if (length <= 0 || length > Constants.MaxMsgSize)
                throw new InvalidDataException("Bad frame length " + length);

            var body = ReadExact(stream, length);
            if (body.Length < 4)
                continue;

            var rawId = BinaryPrimitives.ReadInt32BigEndian(body);
            var logical = rawId > Constants.PROTOBUF_MSG_ID ? rawId - Constants.PROTOBUF_MSG_ID : rawId;
            var proto = body.AsSpan(4).ToArray();
            lock (_gate)
            {
                RawMessageIds.Add(rawId);
                LogicalMessageIds.Add(logical);
            }

            switch ((OutgoingMessages)logical)
            {
                case OutgoingMessages.StartApi:
                    if (RejectStartApi(stream, proto))
                        return;
                    break;
                case OutgoingMessages.RequestContractData:
                    OnContract(stream, proto);
                    break;
                case OutgoingMessages.QueryDisplayGroups:
                    OnQueryGroups(stream, proto);
                    break;
                case OutgoingMessages.SubscribeToGroupEvents:
                    OnSubscribe(stream, proto);
                    break;
                case OutgoingMessages.UpdateDisplayGroup:
                    OnUpdate(stream, proto);
                    break;
                case OutgoingMessages.UnsubscribeFromGroupEvents:
                    OnUnsubscribe(proto);
                    break;
            }
        }
    }

    private bool RejectStartApi(NetworkStream stream, byte[] proto)
    {
        var request = StartApiRequest.Parser.ParseFrom(proto);
        lock (_gate)
            StartApiClientIds.Add(request.HasClientId ? request.ClientId : -1);

        if (!RejectClientId)
        {
            Send(stream, IncomingMessage.ManagedAccounts, new ManagedAccounts { AccountsList = "DU1234567" });
            Send(stream, IncomingMessage.NextValidId, new NextValidId { OrderId = 1 });
            return false;
        }

        // Keep the socket open long enough for the client to read the frame.
        // Shutdown/Close immediately after the write becomes an RST on Windows
        // and the 326 never reaches EDecoder.
        Send(stream, IncomingMessage.Error, new ErrorMessage
        {
            Id = -1,
            ErrorTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ErrorCode = 326,
            ErrorMsg = "Unable to connect as the client id is already in use. Retry with a unique client id."
        });
        Thread.Sleep(700);
        return true;
    }

    private void OnContract(NetworkStream stream, byte[] proto)
    {
        var request = ContractDataRequest.Parser.ParseFrom(proto);
        var contract = request.Contract ?? new IBApi.protobuf.Contract();
        var captured = new CapturedContractRequest(
            request.HasReqId ? request.ReqId : -1,
            contract.HasSymbol ? contract.Symbol : "",
            contract.HasSecType ? contract.SecType : "",
            contract.HasExchange ? contract.Exchange : "",
            contract.HasCurrency ? contract.Currency : "",
            contract.HasConId ? contract.ConId : 0);
        lock (_gate)
            ContractRequests.Add(captured);

        foreach (var instrument in _catalog)
        {
            var symbolMatch = captured.Symbol.Length > 0
                && string.Equals(instrument.Symbol, captured.Symbol, StringComparison.OrdinalIgnoreCase);
            var conIdMatch = captured.ConId > 0 && instrument.ConId == captured.ConId;
            if (!symbolMatch && !conIdMatch)
                continue;

            Send(stream, IncomingMessage.ContractData, new ContractData
            {
                ReqId = captured.ReqId,
                Contract = new IBApi.protobuf.Contract
                {
                    ConId = instrument.ConId,
                    Symbol = instrument.Symbol,
                    SecType = instrument.SecType,
                    Currency = instrument.Currency,
                    Exchange = instrument.Exchange,
                    PrimaryExch = instrument.PrimaryExchange
                },
                ContractDetails = new IBApi.protobuf.ContractDetails
                {
                    LongName = instrument.LongName,
                    ValidExchanges = "SMART"
                }
            });
        }

        HoldContractEnd?.Wait(TimeSpan.FromSeconds(10));
        Send(stream, IncomingMessage.ContractDataEnd, new ContractDataEnd { ReqId = captured.ReqId });
    }

    private void OnQueryGroups(NetworkStream stream, byte[] proto)
    {
        var request = QueryDisplayGroupsRequest.Parser.ParseFrom(proto);
        var reqId = request.HasReqId ? request.ReqId : -1;
        Send(stream, IncomingMessage.DisplayGroupList, new DisplayGroupList { ReqId = reqId, Groups = Groups });
    }

    private void OnSubscribe(NetworkStream stream, byte[] proto)
    {
        var request = SubscribeToGroupEventsRequest.Parser.ParseFrom(proto);
        var reqId = request.HasReqId ? request.ReqId : -1;
        var group = request.HasGroupId ? request.GroupId : 0;
        lock (_gate)
        {
            _subscriptionByRequest[reqId] = group;
            Subscriptions.Add(new CapturedSubscription(reqId, group));
        }

        // Official callback: displayGroupUpdated fires once after subscribeToGroupEvents.
        Send(stream, IncomingMessage.DisplayGroupUpdated, new DisplayGroupUpdated
        {
            ReqId = reqId,
            ContractInfo = ""
        });
    }

    private void OnUnsubscribe(byte[] proto)
    {
        var request = UnsubscribeFromGroupEventsRequest.Parser.ParseFrom(proto);
        var reqId = request.HasReqId ? request.ReqId : -1;
        lock (_gate)
            _subscriptionByRequest.Remove(reqId);
    }

    private void OnUpdate(NetworkStream stream, byte[] proto)
    {
        var request = UpdateDisplayGroupRequest.Parser.ParseFrom(proto);
        var reqId = request.HasReqId ? request.ReqId : -1;
        var info = request.HasContractInfo ? request.ContractInfo : "";
        int group;
        var applied = false;
        lock (_gate)
        {
            // The IB sample passes the subscribeToGroupEvents reqId into updateDisplayGroup.
            applied = _subscriptionByRequest.TryGetValue(reqId, out group);
            Updates.Add(new CapturedUpdate(reqId, applied ? group : 0, info, applied));
        }

        if (!applied)
            return;

        HoldUpdateEcho?.Wait(TimeSpan.FromSeconds(10));
        Send(stream, IncomingMessage.DisplayGroupUpdated, new DisplayGroupUpdated
        {
            ReqId = reqId,
            ContractInfo = info
        });
    }

    private void SendConnectAck(NetworkStream stream)
    {
        // EDecoder.ProcessConnectAck reads a null-terminated server version, then the time string.
        var payload = new List<byte>();
        payload.AddRange(Encoding.ASCII.GetBytes(ServerVersion.ToString()));
        payload.Add(0);
        payload.AddRange(Encoding.ASCII.GetBytes("20261124 00:00:00"));
        payload.Add(0);
        WriteFrame(stream, payload.ToArray());
    }

    private static void Send(NetworkStream stream, IncomingMessage message, IMessage protobuf)
    {
        var proto = protobuf.ToByteArray();
        var body = new byte[4 + proto.Length];
        BinaryPrimitives.WriteInt32BigEndian(body.AsSpan(0, 4), (int)message + Constants.PROTOBUF_MSG_ID);
        proto.CopyTo(body.AsSpan(4));
        WriteFrame(stream, body);
    }

    private static void WriteFrame(NetworkStream stream, byte[] body)
    {
        var packet = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(0, 4), body.Length);
        body.CopyTo(packet.AsSpan(4));
        stream.Write(packet, 0, packet.Length);
        stream.Flush();
    }

    private static int ReadBeInt(NetworkStream stream)
    {
        var bytes = ReadExact(stream, 4);
        return BinaryPrimitives.ReadInt32BigEndian(bytes);
    }

    private static byte[] ReadExact(NetworkStream stream, int count)
    {
        var buffer = new byte[count];
        var offset = 0;
        while (offset < count)
        {
            var read = stream.Read(buffer, offset, count - offset);
            if (read == 0)
                throw new EndOfStreamException();
            offset += read;
        }

        return buffer;
    }
}
