// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Net;
using System.Net.Sockets;

namespace Core.Telemetry.Tests;

public class LocalCollectorTests
{
    [Fact]
    public void IsListening_IsTrue_WhenTheCollectorPortAcceptsConnections()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            // Generous: a busy CI runner can take seconds to schedule the connect.
            Assert.True(LocalCollector.IsListening(new Uri($"http://127.0.0.1:{port}"), TimeSpan.FromSeconds(10)));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void IsListening_IsFalse_WhenNothingListensOnThePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        Assert.False(LocalCollector.IsListening(new Uri($"http://127.0.0.1:{port}"), LocalCollector.ProbeTimeout));
    }
}
