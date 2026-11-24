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

public sealed record CapturedContractRequest(int ReqId, string Symbol, string SecType, string Exchange, string Currency);

public sealed record CapturedUpdate(int Group, string ContractInfo);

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
    private int _activeGroup;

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

    public List<int> RawMessageIds { get; } = [];

    public List<int> LogicalMessageIds { get; } = [];

    public List<CapturedContractRequest> ContractRequests { get; } = [];

    public List<int> Subscriptions { get; } = [];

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
                    if (RejectStartApi(client, stream, proto))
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
                    OnUpdate(proto);
                    break;
                case OutgoingMessages.UnsubscribeFromGroupEvents:
                    _activeGroup = 0;
                    break;
            }
        }
    }

    private bool RejectStartApi(TcpClient client, NetworkStream stream, byte[] proto)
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

        // Half-close after the 326 frame. An immediate Close() on Windows can RST
        // and drop the error before the official client reads it.
        Send(stream, IncomingMessage.Error, new ErrorMessage
        {
            Id = -1,
            ErrorTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ErrorCode = 326,
            ErrorMsg = "Unable to connect as the client id is already in use. Retry with a unique client id."
        });
        try
        {
            client.Client.Shutdown(SocketShutdown.Send);
        }
        catch (SocketException)
        {
        }

        var until = Environment.TickCount64 + 2000;
        while (Environment.TickCount64 < until)
        {
            try
            {
                if (client.Client.Poll(50_000, SelectMode.SelectRead) && client.Client.Available == 0)
                    break;
            }
            catch (SocketException)
            {
                break;
            }

            Thread.Sleep(20);
        }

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
            contract.HasCurrency ? contract.Currency : "");
        lock (_gate)
            ContractRequests.Add(captured);

        foreach (var instrument in _catalog)
        {
            if (!string.Equals(instrument.Symbol, captured.Symbol, StringComparison.OrdinalIgnoreCase))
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
        var group = request.HasGroupId ? request.GroupId : 0;
        _activeGroup = group;
        lock (_gate)
            Subscriptions.Add(group);
        Send(stream, IncomingMessage.DisplayGroupUpdated, new DisplayGroupUpdated
        {
            ReqId = request.HasReqId ? request.ReqId : -1,
            ContractInfo = ""
        });
    }

    private void OnUpdate(byte[] proto)
    {
        var request = UpdateDisplayGroupRequest.Parser.ParseFrom(proto);
        lock (_gate)
            Updates.Add(new CapturedUpdate(_activeGroup, request.HasContractInfo ? request.ContractInfo : ""));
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
