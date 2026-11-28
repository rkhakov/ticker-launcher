using TickerLauncher.Core.Text;
using Xunit;

namespace TickerLauncher.Ib.Tests;

public class ConnectionTests
{
    [Fact]
    public async Task Launch_sends_stock_only_and_updates_display_group()
    {
        using var server = new FakeTwsServer(Catalog());
        await using var connection = Connection(server.Port);

        connection.Start();
        Assert.True(await Until(() => connection.State == LinkState.Connected));

        var result = await connection.LaunchAsync("aapl");

        Assert.True(result.Ok);
        Assert.Equal("AAPL", result.Symbol);
        Assert.Equal(1, result.Group);
        Assert.Equal(265598, result.ConId);
        Assert.Equal("265598@SMART", result.ContractInfo);
        Assert.Equal("APPLE INC", result.LongName);
        Assert.Equal("NASDAQ", result.PrimaryExchange);

        var request = Assert.Single(server.ContractRequests, item => item.Symbol == "AAPL");
        Assert.Equal("AAPL", request.Symbol);
        Assert.Equal("STK", request.SecType);
        Assert.Equal("SMART", request.Exchange);
        Assert.Equal("USD", request.Currency);
        Assert.True(result.Confirmed);
        var sub = Assert.Single(server.Subscriptions, item => item.GroupId == 1);
        var update = Assert.Single(server.Updates, item => item.Applied);
        Assert.Equal(sub.ReqId, update.ReqId);
        Assert.Equal(1, update.Group);
        Assert.Equal("265598@SMART", update.ContractInfo);
        Assert.All(server.RawMessageIds, id => Assert.True(id > IBApi.Constants.PROTOBUF_MSG_ID));
        Assert.DoesNotContain((int)IBApi.OutgoingMessages.PlaceOrder, server.LogicalMessageIds);
        Assert.DoesNotContain((int)IBApi.OutgoingMessages.ExerciseOptions, server.LogicalMessageIds);
        Assert.Equal(IBApi.Constants.MaxVersion, server.ServerVersion);
    }

    [Fact]
    public async Task Concurrent_launches_into_new_groups_do_not_break_the_link()
    {
        // Only group 1 exists at connect, so every launch below subscribes a new group
        // (writes the subscription map) while the pump thread publishes group updates.
        // Launches run one at a time; this checks the pump side and the order of results.
        using var server = new FakeTwsServer(Catalog(), groups: "1");
        await using var connection = Connection(server.Port);
        connection.Start();
        Assert.True(await Until(() => connection.State == LinkState.Connected));

        var launches = Enumerable.Range(2, 6)
            .Select(group => Task.Run(() => connection.LaunchAsync(group + (group % 2 == 0 ? " aapl" : " msft"))))
            .ToArray();
        var results = await Task.WhenAll(launches);

        Assert.All(results, result => Assert.True(result.Ok, result.Message));
        Assert.Equal(LinkState.Connected, connection.State);
        Assert.Equal(Enumerable.Range(1, 7), connection.DisplayGroups.Select(row => row.GroupId));
    }

    [Fact]
    public async Task Two_launches_into_one_group_both_confirm_and_the_later_one_stays()
    {
        // A group has one subscription request id. Launches that overlap on it would take each
        // other's confirmation, and their updates could reach TWS in either order.
        using var server = new FakeTwsServer(Catalog());
        await using var connection = Connection(server.Port);
        connection.Start();
        Assert.True(await Until(() => connection.State == LinkState.Connected));

        var first = connection.LaunchAsync("aapl");
        var second = connection.LaunchAsync("msft");
        var results = await Task.WhenAll(first, second);

        Assert.All(results, result => Assert.True(result.Confirmed, result.Message));
        Assert.Equal("272093@SMART", server.Updates.Last(update => update.Applied).ContractInfo);
    }

    [Fact]
    public async Task A_launch_cancelled_while_it_waits_for_TWS_sends_nothing()
    {
        using var server = new FakeTwsServer(Catalog());
        await using var connection = Connection(server.Port);
        using var cancel = new CancellationTokenSource();
        var abandoned = connection.LaunchAsync("aapl", cancel.Token); // not started yet: it waits for the link

        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned);
        connection.Start();
        Assert.True(await Until(() => connection.State == LinkState.Connected));
        var result = await connection.LaunchAsync("msft");

        Assert.True(result.Confirmed, result.Message);
        Assert.DoesNotContain(server.Updates, update => update.ContractInfo == "265598@SMART");
    }

    [Fact]
    public async Task A_launch_cancelled_during_its_contract_lookup_sends_nothing()
    {
        using var server = new FakeTwsServer(Catalog()) { HoldContractEnd = new ManualResetEventSlim(false) };
        await using var connection = Connection(server.Port);
        connection.Start();
        Assert.True(await Until(() => connection.State == LinkState.Connected));
        using var cancel = new CancellationTokenSource();

        var abandoned = connection.LaunchAsync("aapl", cancel.Token);
        Assert.True(await Until(() => Snapshot(server.ContractRequests).Any(request => request.Symbol == "AAPL")));
        cancel.Cancel();
        server.HoldContractEnd.Set();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned);
        Assert.DoesNotContain(Snapshot(server.Updates), update => update.ContractInfo == "265598@SMART");
    }

    [Fact]
    public async Task A_launch_cancelled_after_its_update_was_sent_keeps_its_own_confirmation()
    {
        // Its echo is on the way. If it stopped waiting, the next launch into the group would take that echo.
        using var server = new FakeTwsServer(Catalog()) { HoldUpdateEcho = new ManualResetEventSlim(false) };
        await using var connection = Connection(server.Port);
        connection.Start();
        Assert.True(await Until(() => connection.State == LinkState.Connected));
        using var cancel = new CancellationTokenSource();

        var first = connection.LaunchAsync("aapl", cancel.Token);
        Assert.True(await Until(() => Snapshot(server.Updates).Any(update => update.ContractInfo == "265598@SMART")));
        cancel.Cancel();
        var second = connection.LaunchAsync("msft");
        server.HoldUpdateEcho.Set();

        var sent = await first;
        var next = await second;
        Assert.True(sent.Confirmed, sent.Message);
        Assert.Equal(265598, sent.ConId);
        Assert.True(next.Confirmed, next.Message);
        Assert.Equal("272093@SMART", Snapshot(server.Updates).Last(update => update.Applied).ContractInfo);
    }

    // The server thread adds to these lists; a copy is enough for polling.
    private static List<T> Snapshot<T>(List<T> items) => items.ToList();

    [Fact]
    public async Task A_callback_that_throws_is_logged_as_an_error_and_the_link_keeps_working()
    {
        using var server = new FakeTwsServer(Catalog());
        await using var connection = Connection(server.Port);
        var errors = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var thrown = 0;
        // ApiTrace runs inside the callback on the pump thread, so a throwing subscriber throws there.
        connection.ApiTrace += line =>
        {
            if (line.StartsWith("displayGroupList(", StringComparison.Ordinal) && Interlocked.Exchange(ref thrown, 1) == 0)
                throw new InvalidOperationException("subscriber");
        };
        connection.ApiError += errors.Enqueue;

        connection.Start();
        Assert.True(await Until(() => connection.State == LinkState.Connected));
        var result = await connection.LaunchAsync("aapl");

        Assert.True(result.Confirmed, result.Message);
        Assert.Contains(errors, line => line.StartsWith("tws pump:", StringComparison.Ordinal) && line.Contains("subscriber", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Ambiguous_symbol_picks_primary_stock_and_group_prefix()
    {
        using var server = new FakeTwsServer(Catalog());
        await using var connection = Connection(server.Port);
        connection.Start();
        Assert.True(await Until(() => connection.State == LinkState.Connected));

        var result = await connection.LaunchAsync("2 msft");

        Assert.True(result.Ok);
        Assert.Equal(272093, result.ConId);
        Assert.Equal("272093@SMART", result.ContractInfo);
        Assert.Equal(2, result.Group);
        var sub = Assert.Single(server.Subscriptions, item => item.GroupId == 2);
        var update = Assert.Single(server.Updates, item => item.Applied && item.Group == 2);
        Assert.Equal(sub.ReqId, update.ReqId);
        Assert.Equal("272093@SMART", update.ContractInfo);
        Assert.True(result.Confirmed);
        Assert.DoesNotContain(server.Updates, update => update.ContractInfo.StartsWith("888001", StringComparison.Ordinal));
        Assert.Contains(server.ContractRequests, request => request.Symbol == "MSFT" && request.SecType == "STK");
    }

    [Fact]
    public async Task Options_only_result_is_rejected_without_a_group_update()
    {
        using var server = new FakeTwsServer(Catalog());
        await using var connection = Connection(server.Port);
        connection.Start();
        Assert.True(await Until(() => connection.State == LinkState.Connected));

        var result = await connection.LaunchAsync("OPTX");

        Assert.False(result.Ok);
        Assert.Equal(LaunchError.NotAStock, result.Error);
        Assert.Empty(server.Updates);
        Assert.Equal("STK", Assert.Single(server.ContractRequests).SecType);
    }

    [Fact]
    public async Task Unknown_symbol_is_not_found()
    {
        using var server = new FakeTwsServer(Catalog());
        await using var connection = Connection(server.Port);
        connection.Start();
        Assert.True(await Until(() => connection.State == LinkState.Connected));

        var result = await connection.LaunchAsync("ZZZZ");

        Assert.Equal(LaunchError.NotFound, result.Error);
        Assert.Empty(server.Updates);
    }

    [Fact]
    public async Task Self_test_checks_aapl_and_groups_without_changing_them()
    {
        using var server = new FakeTwsServer(Catalog());
        await using var connection = Connection(server.Port);
        connection.Start();
        Assert.True(await Until(() => connection.State == LinkState.Connected));

        var report = await connection.SelfTestAsync();

        Assert.True(report.Connected);
        Assert.True(report.AaplIsUsStock);
        Assert.Equal(265598, report.AaplConId);
        Assert.Equal("NASDAQ", report.AaplPrimary);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7 }, report.DisplayGroups);
        Assert.Empty(server.Updates);
        Assert.DoesNotContain((int)IBApi.OutgoingMessages.PlaceOrder, server.LogicalMessageIds);
        Assert.DoesNotContain((int)IBApi.OutgoingMessages.UpdateDisplayGroup, server.LogicalMessageIds);
    }

    [Fact]
    public async Task Reconnects_after_the_socket_drops()
    {
        using var server = new FakeTwsServer(Catalog());
        await using var connection = Connection(server.Port);
        connection.Start();
        Assert.True(await Until(() => connection.Generation == 1 && connection.State == LinkState.Connected));

        server.Drop();
        Assert.True(await Until(() => connection.Generation >= 2 && connection.State == LinkState.Connected));

        var result = await connection.LaunchAsync("IBM");
        Assert.True(result.Ok);
        Assert.Equal("8314@SMART", result.ContractInfo);
    }

    [Fact]
    public async Task Client_id_in_use_is_reported_and_recovers()
    {
        using var server = new FakeTwsServer(Catalog()) { RejectClientId = true };
        await using var connection = Connection(server.Port);
        connection.Start();
        var sawClientId = await Until(() => connection.LastConnectError == LaunchError.ClientIdInUse);
        Assert.True(sawClientId,
            $"last={connection.LastConnectError} state={connection.State} starts={server.StartApiClientIds.Count} messages={string.Join(",", server.LogicalMessageIds)}");
        Assert.Empty(server.ContractRequests);
        Assert.DoesNotContain((int)IBApi.OutgoingMessages.PlaceOrder, server.LogicalMessageIds);

        server.RejectClientId = false;
        Assert.True(await Until(() => connection.State == LinkState.Connected && connection.Generation >= 1));
    }

    [Fact]
    public async Task Closed_port_is_a_connection_failure()
    {
        var port = ReserveClosedPort();
        await using var connection = Connection(port);
        connection.Start();

        var failed = await Until(() =>
            connection.LastConnectError is LaunchError.ConnectionRefused or LaunchError.Timeout);
        Assert.True(failed, $"last={connection.LastConnectError} state={connection.State}");
        Assert.NotEqual(LinkState.Connected, connection.State);
    }

    [Fact]
    public void Vendored_client_documents_the_display_group_format()
    {
        var root = FindRepoRoot();
        var client = File.ReadAllText(Path.Combine(root, "third_party", "twsapi", "client", "EClient.cs"));
        Assert.Contains("8314@SMART", client);
        Assert.Contains("void updateDisplayGroup(int requestId, string contractInfo)", client);
        Assert.Contains("void reqContractDetails(int reqId, Contract contract)", client);
        Assert.Equal("API_Version=1050.02", File.ReadAllText(Path.Combine(root, "third_party", "twsapi", "API_VersionNum.txt")).Trim());
    }

    [Fact]
    public void Application_sources_do_not_place_orders()
    {
        var root = FindRepoRoot();
        var roots = new[]
        {
            Path.Combine(root, "src", "TickerLauncher.Core"),
            Path.Combine(root, "src", "TickerLauncher.Ib"),
            Path.Combine(root, "src", "TickerLauncher.App")
        };
        var forbidden = new[] { "placeOrder(", "reqGlobalCancel(", "exerciseOptions(", "reqMktData(" };
        foreach (var directory in roots.Where(Directory.Exists))
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                var text = File.ReadAllText(file);
                foreach (var token in forbidden)
                    Assert.DoesNotContain(token, text);
            }
        }
    }

    private static TwConnection Connection(int port) => new(new TwConnectionOptions
    {
        Host = "127.0.0.1",
        Port = port,
        ClientId = 77,
        DefaultGroup = 1,
        ConnectTimeout = TimeSpan.FromSeconds(2),
        RequestTimeout = TimeSpan.FromSeconds(3),
        UpdateSettle = TimeSpan.FromMilliseconds(40),
        Backoff = (_, _) => TimeSpan.FromMilliseconds(40)
    });

    private static List<FakeInstrument> Catalog() =>
    [
        new(265598, "AAPL", "STK", "USD", "SMART", "NASDAQ", "APPLE INC"),
        new(8314, "IBM", "STK", "USD", "SMART", "NYSE", "INTL BUSINESS MACHINES"),
        new(272093, "MSFT", "STK", "USD", "SMART", "NASDAQ", "MICROSOFT CORP"),
        new(999001, "MSFT", "STK", "USD", "SMART", "NYSE", "MICROSOFT OTHER"),
        new(888001, "MSFT", "OPT", "USD", "SMART", "", "MSFT OPTION"),
        new(777001, "OPTX", "OPT", "USD", "SMART", "", "CALL"),
        new(777002, "OPTX", "WAR", "USD", "SMART", "", "WARRANT")
    ];

    private static async Task<bool> Until(Func<bool> ready)
    {
        var start = Environment.TickCount64;
        while (!ready())
        {
            if (Environment.TickCount64 - start > 8000)
                return false;
            await Task.Delay(20);
        }

        return true;
    }

    private static int ReserveClosedPort()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        try
        {
            using var probe = new System.Net.Sockets.TcpClient();
            var connect = probe.ConnectAsync(System.Net.IPAddress.Loopback, port);
            if (connect.Wait(TimeSpan.FromMilliseconds(300)) && probe.Connected)
                return 1;
        }
        catch (AggregateException)
        {
            return port;
        }
        catch (System.Net.Sockets.SocketException)
        {
            return port;
        }

        return port;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "TickerLauncher.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("repo root");
    }
}
