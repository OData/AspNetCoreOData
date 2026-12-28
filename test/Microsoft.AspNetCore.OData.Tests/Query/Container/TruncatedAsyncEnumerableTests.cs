//-----------------------------------------------------------------------------
// <copyright file="TruncatedAsyncEnumerableTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Query.Container;
using Xunit;

namespace Microsoft.AspNetCore.OData.Tests.Query.Container;

public class TruncatedAsyncEnumerableTests
{
    [Theory]
    [InlineData(0, 0, false, 1)]
    [InlineData(1, 1, false, 2)]
    [InlineData(2, 2, false, 3)]
    [InlineData(3, 2, true, 3)]
    [InlineData(100, 2, true, 3)]
    public async Task EnumerationIsLazyBoundedAndDisposes(int size, int expectedCount, bool truncated, int reads)
    {
        var source = new ObservedSource(size);
        var page = new TruncatedAsyncEnumerable<int>(source, 2, false, 0, null);
        Assert.Equal(0, source.Enumerators);
        Assert.False(page.IsCompleted);

        var values = new List<int>();
        await foreach (int value in page)
        {
            values.Add(value);
        }

        Assert.Equal(expectedCount, values.Count);
        for (int i = 0; i < values.Count; i++)
        {
            Assert.Equal(i + 1, values[i]);
        }

        Assert.Equal(truncated, page.IsTruncated);
        Assert.True(page.IsCompleted);
        Assert.Equal(1, source.Enumerators);
        Assert.Equal(reads, source.Reads);
        Assert.Equal(1, source.Disposals);
        Assert.Throws<InvalidOperationException>(() => page.GetAsyncEnumerator());
        Assert.Equal(1, source.Enumerators);
    }

    [Theory]
    [InlineData(0, 0, 0, false, 0)]
    [InlineData(1, 1, 1, false, 2)]
    [InlineData(1, 2, 2, false, 3)]
    [InlineData(1, 3, 2, true, 4)]
    [InlineData(10, 3, 0, false, 6)]
    public async Task OffsetAndTopAreAppliedBeforeLookahead(long skip, long top, int expectedCount, bool truncated, int reads)
    {
        var source = new ObservedSource(5);
        var page = new TruncatedAsyncEnumerable<int>(source, 2, true, skip, top);
        var values = new List<int>();

        await foreach (int value in page)
        {
            values.Add(value);
        }

        Assert.Equal(expectedCount, values.Count);
        if (values.Count > 0)
        {
            Assert.Equal(skip + 1, values[0]);
        }

        Assert.True(page.UseOffsetPaging);
        Assert.True(page.IsCompleted);
        Assert.Equal(truncated, page.IsTruncated);
        Assert.Equal(reads, source.Reads);
        Assert.Equal(top == 0 ? 0 : 1, source.Disposals);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(64)]
    public async Task CancellationBeforeEnumerationDoesNotOpenSource(int bufferSize)
    {
        var source = new ObservedSource(5);
        var page = new TruncatedAsyncEnumerable<int>(source, 2, false, 0, null, bufferSize);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await using var enumerator = page.GetAsyncEnumerator(cancellation.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => { await enumerator.MoveNextAsync(); });

        Assert.Equal(0, source.Enumerators);
        Assert.False(page.IsCompleted);
    }

    [Fact]
    public async Task CancellationAfterYieldDoesNotAdvanceTheSourceAgain()
    {
        using var cancellation = new CancellationTokenSource();
        var source = new GatedSource();
        var page = new TruncatedAsyncEnumerable<int>(source, 2, false, 0, null);
        await using var cursor = page.GetAsyncEnumerator(cancellation.Token);
        ValueTask<bool> first = cursor.MoveNextAsync();
        var pending = await source.Pending.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(first.IsCompleted);
        pending.SetResult(true);
        Assert.True(await first);
        Assert.Equal(1, cursor.Current);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await cursor.MoveNextAsync());

        Assert.Equal(1, source.Reads);
        Assert.False(source.Pending.Reader.TryRead(out _));
        Assert.Equal(1, source.Disposals);
        Assert.False(page.IsCompleted);
        Assert.False(page.IsTruncated);
    }

    [Fact]
    public async Task CancellationReachesSourceAndDisposesIt()
    {
        var source = new ObservedSource(5);
        var page = new TruncatedAsyncEnumerable<int>(source, 2, false, 0, null);
        using var cancellation = new CancellationTokenSource();
        await using var enumerator = page.GetAsyncEnumerator(cancellation.Token);
        Assert.True(await enumerator.MoveNextAsync());
        Assert.Equal(cancellation.Token, source.Token);
        Assert.Throws<InvalidOperationException>(() => page.GetAsyncEnumerator());
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => { await enumerator.MoveNextAsync(); });

        Assert.Equal(1, source.Disposals);
        Assert.False(page.IsCompleted);
        Assert.False(page.IsTruncated);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task FaultsIncludingLookaheadDoNotCompleteThePage(int faultAt)
    {
        var source = new ObservedSource(5) { FaultAt = faultAt };
        var page = new TruncatedAsyncEnumerable<int>(source, 2, false, 0, null);

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (int value in page)
            {
                Assert.InRange(value, 1, 2);
            }
        });

        Assert.Equal(1, source.Disposals);
        Assert.False(page.IsCompleted);
    }

    [Fact]
    public async Task EarlyDisposalDoesNotReadLookaheadOrComplete()
    {
        var source = new ObservedSource(5);
        var page = new TruncatedAsyncEnumerable<int>(source, 2, false, 0, null);
        var enumerator = page.GetAsyncEnumerator();
        Assert.True(await enumerator.MoveNextAsync());

        await enumerator.DisposeAsync();

        Assert.Equal(1, source.Reads);
        Assert.Equal(1, source.Disposals);
        Assert.False(page.IsCompleted);
        Assert.False(page.IsTruncated);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(64)]
    public async Task CancellationWhileSkippingIsObserved(int bufferSize)
    {
        using var cancellation = new CancellationTokenSource();
        var source = new ObservedSource(100) { OnRead = read => { if (read == 2) cancellation.Cancel(); } };
        var page = new TruncatedAsyncEnumerable<int>(source, 2, true, 50, null, bufferSize);
        await using var enumerator = page.GetAsyncEnumerator(cancellation.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => { await enumerator.MoveNextAsync(); });

        Assert.Equal(2, source.Reads);
        Assert.Equal(1, source.Disposals);
        Assert.False(page.IsCompleted);
    }

    [Fact]
    public async Task DisposalFailureDoesNotMarkTheResponseCompleted()
    {
        var source = new ObservedSource(5) { FailDisposal = true };
        var page = new TruncatedAsyncEnumerable<int>(source, 2, false, 0, null);

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (int value in page)
            {
                Assert.InRange(value, 1, 2);
            }
        });

        Assert.Equal(1, source.Disposals);
        Assert.False(page.IsCompleted);
    }

    [Fact]
    public void ArgumentsAndDefaultFlagPreserveTheCompatibilityBoundary()
    {
        Assert.False(new EnableQueryAttribute().EnableAsyncPaging);
        var source = new ObservedSource(5);
        Assert.Throws<ArgumentNullException>(() => new TruncatedAsyncEnumerable<int>(null, 2, false, 0, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TruncatedAsyncEnumerable<int>(source, 0, false, 0, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TruncatedAsyncEnumerable<int>(source, -1, false, 0, null));
        Assert.Throws<OverflowException>(() => new TruncatedAsyncEnumerable<int>(source, int.MaxValue, false, 0, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TruncatedAsyncEnumerable<int>(source, 2, true, -1, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TruncatedAsyncEnumerable<int>(source, 2, true, 0, -1));
        Assert.Equal(0, source.Enumerators);
        Assert.Equal(1, new EnableQueryAttribute().AsyncPagingBufferSize);
        Assert.Throws<ArgumentOutOfRangeException>(() => new EnableQueryAttribute { AsyncPagingBufferSize = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new TruncatedAsyncEnumerable<int>(source, 2, false, 0, null, 0));
    }

    [Theory]
    [InlineData(0, 0, false, 1, 2)]
    [InlineData(1, 1, false, 2, 64)]
    [InlineData(2, 2, false, 3, 64)]
    [InlineData(3, 2, true, 3, 2)]
    [InlineData(100, 2, true, 3, int.MaxValue)]
    public async Task PrefetchRemainsLazyAndBounded(int size, int count, bool truncated, int reads, int bufferSize)
    {
        var source = new ObservedSource(size);
        var page = new TruncatedAsyncEnumerable<int>(source, 2, false, 0, null, bufferSize);
        await using var cursor = page.GetAsyncEnumerator();
        Assert.Equal(0, source.Enumerators);
        var values = new List<int>();
        while (await cursor.MoveNextAsync())
        {
            values.Add(cursor.Current);
        }

        Assert.Equal(count, values.Count);
        for (int i = 0; i < values.Count; i++) Assert.Equal(i + 1, values[i]);
        Assert.Equal(reads, source.Reads);
        Assert.Equal(truncated, page.IsTruncated);
        Assert.True(page.IsCompleted);
        Assert.Equal(1, source.Disposals);
    }

    [Theory]
    [InlineData(1, 0, 0, 0)]
    [InlineData(1, 1, 1, 2)]
    [InlineData(1, 2, 2, 3)]
    [InlineData(1, 3, 2, 4)]
    [InlineData(10, 3, 0, 6)]
    public async Task PrefetchDoesNotReadPastSkipTopOrLookahead(long skip, long top, int count, int reads)
    {
        var source = new ObservedSource(5);
        var page = new TruncatedAsyncEnumerable<int>(source, 2, true, skip, top, 64);
        var values = new List<int>();
        await foreach (int value in page) values.Add(value);
        Assert.Equal(count, values.Count);
        Assert.Equal(reads, source.Reads);
        Assert.Equal(top == 0 ? 0 : 1, source.Disposals);
        Assert.True(page.IsCompleted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrefetchAwaitsRealReadsAndDisposalBeforeCompleting(bool cancelDuringDisposal)
    {
        using var cancellation = new CancellationTokenSource();
        var source = new GatedSource { BlockDisposal = true };
        var page = new TruncatedAsyncEnumerable<int>(source, 2, false, 0, null, 64);
        await using var cursor = page.GetAsyncEnumerator(cancellation.Token);
        try
        {
            ValueTask<bool> first = cursor.MoveNextAsync();
            Assert.False(first.IsCompleted);
            for (int read = 0; read < 3; read++)
            {
                var pending = await source.Pending.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
                Assert.False(first.IsCompleted);
                pending.SetResult(true);
            }

            Assert.True(await first);
            Assert.Equal(1, cursor.Current);
            Assert.True(await cursor.MoveNextAsync());
            Assert.Equal(2, cursor.Current);
            Assert.Equal(3, source.Reads);
            Assert.False(source.Pending.Reader.TryRead(out _));
            ValueTask<bool> finish = cursor.MoveNextAsync();
            await source.Disposing.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(finish.IsCompleted);
            Assert.False(page.IsCompleted);
            if (cancelDuringDisposal) cancellation.Cancel();
            source.ReleaseDisposal.SetResult(true);
            if (cancelDuringDisposal)
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await finish);
                Assert.False(page.IsCompleted);
            }
            else
            {
                Assert.False(await finish);
                Assert.True(page.IsCompleted);
            }

            Assert.True(page.IsTruncated);
            Assert.Equal(1, source.Disposals);
        }
        finally
        {
            source.ReleaseDisposal.TrySetResult(true);
        }
    }

    [Fact]
    public async Task CancellationWhileFillingDisposesThePendingSource()
    {
        using var cancellation = new CancellationTokenSource();
        var source = new GatedSource();
        var page = new TruncatedAsyncEnumerable<int>(source, 4, false, 0, null, 3);
        await using var cursor = page.GetAsyncEnumerator(cancellation.Token);
        ValueTask<bool> move = cursor.MoveNextAsync();
        var first = await source.Pending.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        first.SetResult(true);
        await source.Pending.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await move);
        Assert.Equal(2, source.Reads);
        Assert.Equal(1, source.Disposals);
        Assert.False(page.IsCompleted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PausedOrCanceledConsumerDoesNotStartAnotherBatch(bool cancel)
    {
        using var cancellation = new CancellationTokenSource();
        var source = new ObservedSource(100);
        var page = new TruncatedAsyncEnumerable<int>(source, 8, false, 0, null, 3);
        var cursor = page.GetAsyncEnumerator(cancellation.Token);
        Assert.True(await cursor.MoveNextAsync());
        Assert.Equal(3, source.Reads);
        if (cancel)
        {
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await cursor.MoveNextAsync());
        }

        await cursor.DisposeAsync();
        Assert.Equal(3, source.Reads);
        Assert.Equal(1, source.Disposals);
        Assert.False(page.IsCompleted);
    }

    [Theory]
    [InlineData(1, false, 2, 64, 0)]
    [InlineData(3, false, 2, 64, 0)]
    [InlineData(0, true, 2, 64, 2)]
    [InlineData(3, false, 4, 2, 2)]
    public async Task PrefetchFaultsDoNotCompleteOrPublishBufferedValues(int faultAt, bool failDisposal, int pageSize, int bufferSize, int expectedEmitted)
    {
        var source = new ObservedSource(5) { FaultAt = faultAt, FailDisposal = failDisposal };
        var page = new TruncatedAsyncEnumerable<int>(source, pageSize, false, 0, null, bufferSize);
        int emitted = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (int value in page) emitted++;
        });
        Assert.Equal(expectedEmitted, emitted);
        Assert.Equal(1, source.Disposals);
        Assert.False(page.IsCompleted);
    }

    private sealed class GatedSource : IAsyncEnumerable<int>, IAsyncEnumerator<int>
    {
        private CancellationToken _token;
        public Channel<TaskCompletionSource<bool>> Pending { get; } = Channel.CreateUnbounded<TaskCompletionSource<bool>>();
        public TaskCompletionSource<bool> Disposing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> ReleaseDisposal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool BlockDisposal { get; set; }
        public int Reads { get; private set; }
        public int Disposals { get; private set; }
        public int Current { get; private set; }
        public IAsyncEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            _token = cancellationToken;
            return this;
        }
        public async ValueTask<bool> MoveNextAsync()
        {
            Reads++;
            var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Pending.Writer.TryWrite(pending);
            bool result = await pending.Task.WaitAsync(_token);
            if (result) Current++;
            return result;
        }
        public async ValueTask DisposeAsync()
        {
            Disposals++;
            Disposing.TrySetResult(true);
            if (BlockDisposal) await ReleaseDisposal.Task;
        }
    }

    private sealed class ObservedSource : IAsyncEnumerable<int>, IAsyncEnumerator<int>
    {
        private readonly int _size;

        public ObservedSource(int size) => _size = size;

        public int Current => Reads;
        public int Reads { get; private set; }
        public int Enumerators { get; private set; }
        public int Disposals { get; private set; }
        public int FaultAt { get; set; }
        public Action<int> OnRead { get; set; }
        public bool FailDisposal { get; set; }
        public CancellationToken Token { get; private set; }

        public IAsyncEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            Enumerators++;
            Token = cancellationToken;
            return this;
        }

        public async ValueTask<bool> MoveNextAsync()
        {
            await Task.Yield();
            Token.ThrowIfCancellationRequested();
            Reads++;
            OnRead?.Invoke(Reads);
            if (Reads == FaultAt)
            {
                throw new InvalidOperationException("Source failure");
            }

            return Reads <= _size;
        }

        public ValueTask DisposeAsync()
        {
            Disposals++;
            if (FailDisposal)
            {
                throw new InvalidOperationException("Disposal failure");
            }

            return default;
        }
    }
}
