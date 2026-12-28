//-----------------------------------------------------------------------------
// <copyright file="AsyncPagingBackpressureTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Routing.Controllers;
using Microsoft.AspNetCore.OData.TestCommon;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData.ModelBuilder;
using Newtonsoft.Json;
using Xunit;
using Xunit.Abstractions;

namespace Microsoft.AspNetCore.OData.E2E.Tests.AsyncPaging;

public class AsyncPagingBackpressureTests
{
    private readonly ITestOutputHelper _output;
    public AsyncPagingBackpressureTests(ITestOutputHelper output) => _output = output;

    [Theory]
    [InlineData(1, false, false)]
    [InlineData(64, false, false)]
    [InlineData(1, true, false)]
    [InlineData(64, true, false)]
    [InlineData(1, true, true)]
    [InlineData(64, true, true)]
    public async Task TcpBackpressureStopsReadsAndSupportsResumeOrDisconnect(int bufferSize, bool disconnect, bool resumeBeforeDisconnect)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var observation = new BackpressureObservation();
        var model = new ODataConventionModelBuilder();
        model.EntitySet<BackpressureRow>("Rows");
        model.EntitySet<BackpressureRow>("PrefetchRows");
        using var host = new WebHostBuilder().UseKestrel(options =>
        {
            options.Listen(IPAddress.Loopback, 0);
            options.Limits.MaxResponseBufferSize = 1024;
        }).ConfigureServices(services =>
        {
            services.AddSingleton(observation);
            services.ConfigureControllers(typeof(BackpressurePagingController));
            services.AddControllers().AddOData(options => options.EnableQueryFeatures().AddRouteComponents("pressure", model.GetEdmModel()));
        }).Configure(app =>
        {
            app.Use(async (context, next) =>
            {
                context.Response.Body = new ObservedResponseStream(context.Response.Body, observation);
                await next();
            });
            app.UseRouting();
            app.UseEndpoints(endpoints => endpoints.MapControllers());
        }).Build();
        await host.StartAsync(timeout.Token);
        string address = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses.Single();
        Socket socket = null;
        using var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectCallback = async (context, token) =>
            {
                socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { ReceiveBufferSize = 1024, NoDelay = true };
                await socket.ConnectAsync(context.DnsEndPoint, token);
                return new NetworkStream(socket, ownsSocket: true);
            }
        };
        using var client = new HttpClient(handler);
        string endpoint = bufferSize == 1 ? "Rows" : "PrefetchRows";
        using var response = await client.GetAsync($"{address}/pressure/{endpoint}?$top=257", HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();

        // A write that remains pending while the client is not reading proves actual transport backpressure.
        Task blocked;
        do
        {
            blocked = await observation.PendingWrites.Reader.ReadAsync(timeout.Token);
        }
        while (await Task.WhenAny(blocked, Task.Delay(300, timeout.Token)) == blocked);
        int stalledReads = Volatile.Read(ref observation.Reads);
        Assert.InRange(stalledReads, bufferSize, 255);
        Assert.False(blocked.IsCompleted);
        await Task.Delay(300, timeout.Token);
        Assert.False(blocked.IsCompleted);
        Assert.Equal(stalledReads, Volatile.Read(ref observation.Reads));
        Assert.True(Volatile.Read(ref observation.SuspendedReads) > 0);
        _output.WriteLine($"Buffer={bufferSize}, disconnect={disconnect}, stalled at {stalledReads}/257 reads with a pending TCP write.");

        if (disconnect)
        {
            if (resumeBeforeDisconnect)
            {
                socket.ReceiveBufferSize = 262144;
                Stream body = await response.Content.ReadAsStreamAsync(timeout.Token);
                byte[] buffer = new byte[8192];
                while (Volatile.Read(ref observation.Reads) == stalledReads)
                {
                    Assert.NotEqual(0, await body.ReadAsync(buffer, timeout.Token));
                }

                Assert.False(observation.SourceCancellationToken.IsCancellationRequested);
                _output.WriteLine($"Client resumed before disconnect; source advanced to {Volatile.Read(ref observation.Reads)} reads without cancellation.");
            }

            socket.Dispose();
            Assert.True(await observation.Disposed.Task.WaitAsync(timeout.Token));
            Assert.True(observation.SourceCancellationToken.IsCancellationRequested);
            int disposedReads = Volatile.Read(ref observation.Reads);
            _output.WriteLine($"Source canceled and disposed at {disposedReads} reads.");
            Assert.Equal(1, Volatile.Read(ref observation.Disposals));
            // Closing the client socket is not synchronized with server cancellation; in-flight writes may resume first.
            Assert.InRange(disposedReads, stalledReads, 256);
        }
        else
        {
            socket.ReceiveBufferSize = 262144;
            using var reader = new JsonTextReader(new StreamReader(await response.Content.ReadAsStreamAsync(timeout.Token)));
            var ids = new List<int>();
            string nextLink = null;
            while (await reader.ReadAsync(timeout.Token))
            {
                if (reader.TokenType != JsonToken.PropertyName) continue;
                string property = (string)reader.Value;
                if (property == "Id")
                {
                    Assert.True(await reader.ReadAsync(timeout.Token));
                    ids.Add(Convert.ToInt32(reader.Value));
                }
                else if (property == "@odata.nextLink")
                {
                    Assert.True(await reader.ReadAsync(timeout.Token));
                    nextLink = (string)reader.Value;
                }
            }

            Assert.Equal(Enumerable.Range(1, 256), ids);
            Assert.Contains("$skip=256", nextLink);
            Assert.Contains("$top=1", nextLink);
            Assert.Equal(257, Volatile.Read(ref observation.Reads));
            Assert.False(await observation.Disposed.Task.WaitAsync(timeout.Token));
            Assert.False(observation.SourceCancellationToken.IsCancellationRequested);
            Assert.Equal(1, Volatile.Read(ref observation.Disposals));
        }

        await host.StopAsync(timeout.Token);
    }
}

public class BackpressureRow
{
    public int Id { get; set; }
    public string Payload { get; set; }
}

public sealed class BackpressureObservation
{
    public int Reads;
    public int SuspendedReads;
    public int Disposals;
    public CancellationToken SourceCancellationToken;
    public TaskCompletionSource<bool> Disposed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Channel<Task> PendingWrites { get; } = Channel.CreateUnbounded<Task>();
}

public class BackpressurePagingController : ODataController
{
    private readonly BackpressureObservation _observation;
    public BackpressurePagingController(BackpressureObservation observation) => _observation = observation;

    [EnableQuery(PageSize = 256, EnableAsyncPaging = true)]
    [HttpGet("pressure/Rows")]
    public IAsyncEnumerable<BackpressureRow> Get() => Stream();

    [EnableQuery(PageSize = 256, EnableAsyncPaging = true, AsyncPagingBufferSize = 64)]
    [HttpGet("pressure/PrefetchRows")]
    public IAsyncEnumerable<BackpressureRow> Prefetch() => Stream();

    private async IAsyncEnumerable<BackpressureRow> Stream([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        _observation.SourceCancellationToken = cancellationToken;
        string payload = new string('x', 65536);
        try
        {
            for (int id = 1; id <= 1000; id++)
            {
                Task pending = Task.Delay(2, cancellationToken);
                if (!pending.IsCompleted) Interlocked.Increment(ref _observation.SuspendedReads);
                await pending;
                Interlocked.Increment(ref _observation.Reads);
                yield return new BackpressureRow { Id = id, Payload = payload };
            }
        }
        finally
        {
            Interlocked.Increment(ref _observation.Disposals);
            _observation.Disposed.TrySetResult(cancellationToken.IsCancellationRequested);
        }
    }
}

internal sealed class ObservedResponseStream : Stream
{
    private readonly Stream _inner;
    private readonly BackpressureObservation _observation;
    public ObservedResponseStream(Stream inner, BackpressureObservation observation)
    {
        _inner = inner;
        _observation = observation;
    }
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Flush() => _inner.Flush();
    public override Task FlushAsync(CancellationToken cancellationToken)
    {
        Task pending = _inner.FlushAsync(cancellationToken);
        if (!pending.IsCompleted) _observation.PendingWrites.Writer.TryWrite(pending);
        return pending;
    }
    public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ValueTask pending = _inner.WriteAsync(buffer, cancellationToken);
        if (pending.IsCompletedSuccessfully) return pending;
        Task task = pending.AsTask();
        _observation.PendingWrites.Writer.TryWrite(task);
        return new ValueTask(task);
    }
}
