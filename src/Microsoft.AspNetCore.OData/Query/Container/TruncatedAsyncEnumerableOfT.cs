//-----------------------------------------------------------------------------
// <copyright file="TruncatedAsyncEnumerableOfT.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
//------------------------------------------------------------------------------

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.AspNetCore.OData.Query.Container;

internal sealed class TruncatedAsyncEnumerable<T> : IAsyncEnumerable<T>, IAsyncPagingResult
{
    private readonly IAsyncEnumerable<T> _source;
    private readonly long _skip;
    private readonly long? _top;
    private readonly int _bufferSize;
    private int _enumerated;

    public TruncatedAsyncEnumerable(IAsyncEnumerable<T> source, int pageSize, bool useOffsetPaging, long skip, long? top, int bufferSize = 1)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (pageSize < 1)
        {
            throw Error.ArgumentMustBeGreaterThanOrEqualTo(nameof(pageSize), pageSize, 1);
        }

        if (skip < 0)
        {
            throw Error.ArgumentMustBeGreaterThanOrEqualTo(nameof(skip), skip, 0);
        }

        if (top < 0)
        {
            throw Error.ArgumentMustBeGreaterThanOrEqualTo(nameof(top), top, 0);
        }

        if (bufferSize < 1)
        {
            throw Error.ArgumentMustBeGreaterThanOrEqualTo(nameof(bufferSize), bufferSize, 1);
        }

        _ = checked(pageSize + 1);
        _source = source;
        _skip = skip;
        _top = top;
        _bufferSize = Math.Min(bufferSize, pageSize + 1);
        PageSize = pageSize;
        UseOffsetPaging = useOffsetPaging;
    }

    public int PageSize { get; }

    public bool IsTruncated { get; private set; }

    public bool IsCompleted { get; private set; }

    public bool UseOffsetPaging { get; }

    public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _enumerated, 1) != 0)
        {
            throw Error.InvalidOperation(SRResources.AsyncPagingAlreadyEnumerated);
        }

        return (_bufferSize == 1 ? Enumerate(cancellationToken) : EnumerateBuffered(cancellationToken)).GetAsyncEnumerator();
    }

    private async IAsyncEnumerable<T> Enumerate([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long remaining = _top ?? long.MaxValue;
        if (remaining == 0)
        {
            IsCompleted = true;
            yield break;
        }

        long skipped = 0;
        int count = 0;
        await foreach (T item in _source.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (skipped < _skip)
            {
                skipped++;
                continue;
            }

            if (count == PageSize)
            {
                IsTruncated = true;
                break;
            }

            yield return item;
            cancellationToken.ThrowIfCancellationRequested();
            count++;
            if (--remaining == 0)
            {
                break;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        IsCompleted = true;
    }

    private async IAsyncEnumerable<T> EnumerateBuffered([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_top == 0)
        {
            IsCompleted = true;
            yield break;
        }

        IAsyncEnumerator<T> cursor = _source.GetAsyncEnumerator(cancellationToken);
        await using (cursor.ConfigureAwait(false))
        {
            bool exhausted = false;
            for (long skipped = 0; skipped < _skip; skipped++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!await cursor.MoveNextAsync().ConfigureAwait(false))
                {
                    exhausted = true;
                    break;
                }
            }

            if (!exhausted)
            {
                int remaining = (int)Math.Min((long)PageSize + 1, _top ?? long.MaxValue);
                int capacity = Math.Min(_bufferSize, remaining);
                T[] buffer = ArrayPool<T>.Shared.Rent(capacity);
                try
                {
                    int emitted = 0;
                    while (remaining > 0)
                    {
                        int target = Math.Min(capacity, remaining);
                        int count = 0;
                        while (count < target)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if (!await cursor.MoveNextAsync().ConfigureAwait(false))
                            {
                                break;
                            }

                            cancellationToken.ThrowIfCancellationRequested();
                            buffer[count++] = cursor.Current;
                        }

                        remaining -= count;
                        for (int index = 0; index < count; index++)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if (emitted == PageSize)
                            {
                                IsTruncated = true;
                                remaining = 0;
                                break;
                            }

                            T item = buffer[index];
                            buffer[index] = default;
                            yield return item;
                            emitted++;
                        }

                        if (count < target)
                        {
                            break;
                        }
                    }
                }
                finally
                {
                    ArrayPool<T>.Shared.Return(buffer, RuntimeHelpers.IsReferenceOrContainsReferences<T>());
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        IsCompleted = true;
    }
}
