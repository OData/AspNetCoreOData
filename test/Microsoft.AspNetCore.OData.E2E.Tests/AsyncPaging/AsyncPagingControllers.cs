//-----------------------------------------------------------------------------
// <copyright file="AsyncPagingControllers.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
//------------------------------------------------------------------------------

using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Results;
using Microsoft.AspNetCore.OData.Routing.Controllers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData.ModelBuilder;

namespace Microsoft.AspNetCore.OData.E2E.Tests.AsyncPaging;

public class AsyncPagingRow
{
    public int Id { get; set; }
    public string Name { get; set; }
    public ICollection<AsyncPagingOrder> Orders { get; set; } = new List<AsyncPagingOrder>();
}

public class AsyncPagingOrder
{
    public int Id { get; set; }
    public int AsyncPagingRowId { get; set; }
}

public class ModelPagedRow
{
    public int Id { get; set; }
    public string Name { get; set; }
}

public class AutoExpandedPagingRow
{
    public int Id { get; set; }
    [AutoExpand]
    public ICollection<AsyncPagingOrder> Orders { get; set; }
}

public class AutoSelectedPagingRow
{
    public int Id { get; set; }
    public string Name { get; set; }
}

public class AsyncPagingContext : DbContext
{
    public AsyncPagingContext(DbContextOptions<AsyncPagingContext> options) : base(options) { }
    public DbSet<AsyncPagingRow> Rows { get; set; }
}

public sealed class AsyncPagingObservation
{
    public int AsyncCommands { get; set; }
    public int SyncCommands { get; set; }
    public List<string> Commands { get; } = new List<string>();
    public List<int> Limits { get; } = new List<int>();
    public int Enumerators { get; set; }
    public int Reads { get; set; }
    public int Disposals { get; set; }
    public int QueryHooks { get; set; }
    public bool Canceled { get; set; }
    internal TaskCompletionSource<bool> Release { get; } = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
}

public sealed class AsyncPagingStore
{
    public ConcurrentDictionary<string, AsyncPagingObservation> Requests { get; } = new ConcurrentDictionary<string, AsyncPagingObservation>();
}

public sealed class AsyncPagingCommandInterceptor : DbCommandInterceptor
{
    private readonly IHttpContextAccessor _accessor;
    private readonly AsyncPagingStore _store;

    public AsyncPagingCommandInterceptor(IHttpContextAccessor accessor, AsyncPagingStore store)
    {
        _accessor = accessor;
        _store = store;
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        HttpContext context = _accessor.HttpContext;
        if (context?.Request.Query.TryGetValue("tag", out var tag) == true)
        {
            var observation = _store.Requests.GetOrAdd(tag.ToString(), _ => new AsyncPagingObservation());
            observation.SyncCommands++;
            if (context.Request.Query.ContainsKey("requireAsync"))
            {
                throw new InvalidOperationException("Synchronous query execution is not allowed in this test.");
            }
        }

        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        HttpContext context = _accessor.HttpContext;
        if (context?.Request.Query.TryGetValue("tag", out var tag) == true)
        {
            var observation = _store.Requests.GetOrAdd(tag.ToString(), _ => new AsyncPagingObservation());
            observation.AsyncCommands++;
            observation.Commands.Add(command.CommandText);
            foreach (DbParameter parameter in command.Parameters)
            {
                if (parameter.Value is int limit)
                {
                    observation.Limits.Add(limit);
                }
            }
        }

        return new ValueTask<InterceptionResult<DbDataReader>>(result);
    }
}

public class AsyncPagingController : ODataController
{
    private readonly AsyncPagingContext _context;
    private readonly AsyncPagingStore _store;

    public AsyncPagingController(AsyncPagingContext context, AsyncPagingStore store)
    {
        _context = context;
        _store = store;
    }

    [EnableQuery(PageSize = 2, EnableAsyncPaging = true)]
    [HttpGet("async/Rows")]
    [HttpGet("async/Rows/$count")]
    public IQueryable<AsyncPagingRow> Get() => _context.Rows;

    [EnableQuery(PageSize = 2, EnableAsyncPaging = true, AsyncPagingBufferSize = 64)]
    [HttpGet("async/PrefetchRows")]
    public IQueryable<AsyncPagingRow> Prefetch() => _context.Rows;

    [EnableQuery(PageSize = 100000, EnableAsyncPaging = true, AsyncPagingBufferSize = 100000)]
    [HttpGet("async/LargePrefetchRows")]
    public IQueryable<AsyncPagingRow> LargePrefetch() => _context.Rows;

    [IgnoredTopAsyncQuery]
    [HttpGet("async/IgnoredTopRows")]
    public IQueryable<AsyncPagingRow> IgnoredTop() => _context.Rows;

    [AppendedAsyncQuery]
    [HttpGet("async/AppendedRows")]
    public IQueryable<AsyncPagingRow> Appended() => _context.Rows;

    [PrimitiveProjectionAsyncQuery]
    [HttpGet("async/ProjectedRows")]
    public IActionResult Projected() => Ok(_context.Rows);

    [PrimitiveProjectionAsyncQuery(EnableAsyncPaging = false)]
    [HttpGet("async/LegacyProjectedRows")]
    public IActionResult LegacyProjected() => Ok(_context.Rows);

    [EnableQuery(PageSize = 2, EnableAsyncPaging = true)]
    [HttpGet("async/Rows/NS.Ids()")]
    public IQueryable<int> Ids() => _context.Rows.Select(row => row.Id);

    [EnableQuery(PageSize = 2, EnableAsyncPaging = true)]
    [HttpGet("async/TypedRows")]
    public ActionResult<IQueryable<AsyncPagingRow>> Typed() => Ok(_context.Rows);

    [EnableQuery(PageSize = 2, EnableAsyncPaging = true)]
    [HttpGet("async/ObjectRows")]
    public IActionResult Object() => Ok(_context.Rows);

    [EnableQuery(PageSize = 2, EnableAsyncPaging = true)]
    [HttpGet("async/AsyncOnlyRows")]
    public IQueryable<AsyncPagingRow> AsyncOnly() => new AsyncOnlyQueryable<AsyncPagingRow>(_context.Rows);

    [EnableQuery(PageSize = 2, EnableAsyncPaging = true)]
    [HttpGet("async/MemoryRows")]
    public IQueryable<AsyncPagingRow> Memory() => new AsyncOnlyQueryable<AsyncPagingRow>(Enumerable.Range(1, 5).Select(i => new AsyncPagingRow
    {
        Id = i,
        Name = "Row" + i,
        Orders = Enumerable.Range(1, 3).Select(j => new AsyncPagingOrder { Id = i * 10 + j }).ToList()
    }).AsQueryable());

    [EnableQuery(PageSize = 2)]
    [HttpGet("async/LegacyRows")]
    public IQueryable<AsyncPagingRow> Legacy() => _context.Rows;

    [EnableQuery(PageSize = 2, EnableAsyncPaging = false, AsyncPagingBufferSize = 64)]
    [HttpGet("async/FalseRows")]
    public IQueryable<AsyncPagingRow> ExplicitFalse() => _context.Rows;

    [EnableQuery(EnableAsyncPaging = true)]
    [HttpGet("async/NoPageRows")]
    public IQueryable<AsyncPagingRow> NoPage() => _context.Rows;

    [EnableQuery(PageSize = 2, EnableAsyncPaging = true)]
    [HttpGet("async/SyncRows")]
    public IQueryable<AsyncPagingRow> Sync() => Enumerable.Range(1, 5).Select(i => new AsyncPagingRow { Id = i, Name = "Row" + i }).AsQueryable();

    [ComposingAsyncQuery]
    [HttpGet("async/ComposedRows")]
    public IQueryable<AsyncPagingRow> Composed() => _context.Rows;

    [BufferedAsyncQuery]
    [HttpGet("async/BufferedRows")]
    public IQueryable<AsyncPagingRow> Buffered() => _context.Rows;

    [OwnedAsyncQuery]
    [HttpGet("async/OwnedRows")]
    public IQueryable<AsyncPagingRow> Owned() => _context.Rows;

    [EnableQuery(EnableAsyncPaging = true)]
    [HttpGet("async/PageRows")]
    public IActionResult Page() => Ok(new PageResult<AsyncPagingRow>(new[] { new AsyncPagingRow { Id = 9 } }, new Uri("http://localhost/async/PageRows?next=custom"), 25));

    [EnableQuery(PageSize = 2, EnableAsyncPaging = true)]
    [HttpGet("async/StreamRows")]
    public IAsyncEnumerable<AsyncPagingRow> Stream(string tag, int size = 5, string variant = "plain", bool gated = false, int faultAt = 0)
    {
        var observation = _store.Requests.GetOrAdd(tag ?? Guid.NewGuid().ToString(), _ => new AsyncPagingObservation());
        IAsyncEnumerable<AsyncPagingRow> source = new ObservedPagingStream(size, observation, gated, faultAt);
        return variant == "generic" ? Forward(source) : variant == "typed" ? ForwardTyped(source) : source;
    }

    [EnableQuery(PageSize = 2, EnableAsyncPaging = true, AsyncPagingBufferSize = 64)]
    [HttpGet("async/PrefetchStreamRows")]
    public IAsyncEnumerable<AsyncPagingRow> PrefetchStream(string tag, bool gated = false) => Stream(tag, gated: gated);

    [EnableQuery(PageSize = 2, EnableAsyncPaging = true)]
    [HttpGet("async/BorrowedStreamRows")]
    public IAsyncEnumerable<AsyncPagingRow> BorrowedStream(string tag)
    {
        var observation = _store.Requests.GetOrAdd(tag ?? Guid.NewGuid().ToString(), _ => new AsyncPagingObservation());
        return new ObservedPagingStream(5, observation, false, 0, reuseRow: true);
    }

    [EnableQuery(PageSize = 2, EnableAsyncPaging = true, AsyncPagingBufferSize = 64)]
    [HttpGet("async/SnapshotStreamRows")]
    public IAsyncEnumerable<AsyncPagingRow> SnapshotStream(string tag) => BorrowedStream(tag).Select(row => new AsyncPagingRow { Id = row.Id, Name = row.Name });

    [EnableQuery(PageSize = 2, EnableAsyncPaging = true)]
    [HttpGet("async/ActionStreamRows")]
    public ActionResult<IAsyncEnumerable<AsyncPagingRow>> ActionStream(string tag) => Ok(Stream(tag));

    [FilteringAsyncStreamQuery]
    [HttpGet("async/FilteredStreamRows")]
    public IAsyncEnumerable<AsyncPagingRow> FilteredStream(string tag) => Stream(tag);

    [FilteringAsyncStreamQuery(CallBase = false)]
    [HttpGet("async/OwnedStreamRows")]
    public IAsyncEnumerable<AsyncPagingRow> OwnedStream(string tag) => Stream(tag);

    [QueryableAsyncStreamQuery]
    [HttpGet("async/QueryableStreamRows")]
    [HttpGet("async/QueryableStreamRows/$count")]
    public IAsyncEnumerable<AsyncPagingRow> QueryableStream(string tag) => Stream(tag);

    [EnableQuery(PageSize = 2, EnableAsyncPaging = true)]
    [HttpGet("async/AutoExpandedStreamRows")]
    public async IAsyncEnumerable<AutoExpandedPagingRow> AutoExpandedStream(string tag, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (AsyncPagingRow row in Stream(tag).WithCancellation(cancellationToken))
        {
            yield return new AutoExpandedPagingRow { Id = row.Id, Orders = row.Orders };
        }
    }

    [EnableQuery(PageSize = 2, EnableAsyncPaging = true)]
    [HttpGet("async/AutoSelectedStreamRows")]
    public async IAsyncEnumerable<AutoSelectedPagingRow> AutoSelectedStream(string tag, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (AsyncPagingRow row in Stream(tag).WithCancellation(cancellationToken))
        {
            yield return new AutoSelectedPagingRow { Id = row.Id, Name = row.Name };
        }
    }

    [HttpGet("async/ModelRows")]
    [EnableQuery(EnableAsyncPaging = true)]
    public IQueryable<ModelPagedRow> ModelBound() => _context.Rows.Select(row => new ModelPagedRow { Id = row.Id, Name = row.Name });

    private static async IAsyncEnumerable<T> Forward<T>(IAsyncEnumerable<T> source, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (T item in source.WithCancellation(cancellationToken))
        {
            yield return item;
        }
    }

    private static async IAsyncEnumerable<AsyncPagingRow> ForwardTyped(IAsyncEnumerable<AsyncPagingRow> source, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (AsyncPagingRow item in source.WithCancellation(cancellationToken))
        {
            yield return item;
        }
    }
}

public class AsyncPagingDiagnosticsController : ControllerBase
{
    private readonly AsyncPagingStore _store;

    public AsyncPagingDiagnosticsController(AsyncPagingStore store) => _store = store;

    [HttpGet("async-paging/stats/{tag}")]
    public IActionResult Stats(string tag) => Ok(_store.Requests.TryGetValue(tag, out var observation) ? observation : new AsyncPagingObservation());

    [HttpPost("async-paging/release/{tag}")]
    public IActionResult Release(string tag)
    {
        _store.Requests[tag].Release.TrySetResult(true);
        return NoContent();
    }
}

public sealed class ObservedPagingStream : IAsyncEnumerable<AsyncPagingRow>
{
    private readonly int _size;
    private readonly AsyncPagingObservation _observation;
    private readonly bool _gated;
    private readonly int _faultAt;
    private readonly bool _reuseRow;

    public ObservedPagingStream(int size, AsyncPagingObservation observation, bool gated, int faultAt, bool reuseRow = false)
    {
        _size = size;
        _observation = observation;
        _gated = gated;
        _faultAt = faultAt;
        _reuseRow = reuseRow;
    }

    public async IAsyncEnumerator<AsyncPagingRow> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        _observation.Enumerators++;
        var reusedRow = _reuseRow ? new AsyncPagingRow() : null;
        try
        {
            for (int id = 1; id <= _size; id++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _observation.Reads++;
                if (_gated && id == 2)
                {
                    await _observation.Release.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
                }

                if (id == _faultAt)
                {
                    throw new InvalidOperationException("Async paging source failed.");
                }

                await Task.Yield();
                var row = reusedRow ?? new AsyncPagingRow();
                row.Id = id;
                row.Name = _gated ? new string('x', 131072) : "Row" + id;
                yield return row;
            }
        }
        finally
        {
            _observation.Canceled = cancellationToken.IsCancellationRequested;
            _observation.Disposals++;
        }
    }
}

public sealed class AsyncOnlyQueryable<T> : IOrderedQueryable<T>, IAsyncEnumerable<T>
{
    private readonly IQueryable<T> _query;

    public AsyncOnlyQueryable(IQueryable<T> query) => _query = query;
    public Type ElementType => typeof(T);
    public Expression Expression => _query.Expression;
    public IQueryProvider Provider => new AsyncOnlyProvider(_query.Provider);
    public IEnumerator<T> GetEnumerator() => throw new InvalidOperationException("Synchronous enumeration is not allowed.");
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) => _query is IAsyncEnumerable<T> source ? source.GetAsyncEnumerator(cancellationToken) : Enumerate(cancellationToken).GetAsyncEnumerator();

    private async IAsyncEnumerable<T> Enumerate([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (T item in _query)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return item;
        }
    }

    private sealed class AsyncOnlyProvider : IQueryProvider
    {
        private readonly IQueryProvider _provider;
        public AsyncOnlyProvider(IQueryProvider provider) => _provider = provider;
        public IQueryable CreateQuery(Expression expression)
        {
            IQueryable query = _provider.CreateQuery(expression);
            return (IQueryable)Activator.CreateInstance(typeof(AsyncOnlyQueryable<>).MakeGenericType(query.ElementType), query);
        }

        public IQueryable<TElement> CreateQuery<TElement>(Expression expression) => new AsyncOnlyQueryable<TElement>(_provider.CreateQuery<TElement>(expression));
        public object Execute(Expression expression) => throw new InvalidOperationException("Synchronous execution is not allowed.");
        public TResult Execute<TResult>(Expression expression) => throw new InvalidOperationException("Synchronous execution is not allowed.");
    }
}

public class ComposingAsyncQueryAttribute : EnableQueryAttribute
{
    public ComposingAsyncQueryAttribute()
    {
        EnableAsyncPaging = true;
        PageSize = 2;
    }

    public override IQueryable ApplyQuery(IQueryable queryable, ODataQueryOptions queryOptions) => base.ApplyQuery(queryable, queryOptions).Cast<AsyncPagingRow>().Where(row => row.Id > 1);
}

public class BufferedAsyncQueryAttribute : EnableQueryAttribute
{
    public BufferedAsyncQueryAttribute()
    {
        EnableAsyncPaging = true;
        PageSize = 2;
    }

    public override IQueryable ApplyQuery(IQueryable queryable, ODataQueryOptions queryOptions) => base.ApplyQuery(queryable, queryOptions).Cast<AsyncPagingRow>().ToList().AsQueryable();
}

public class PrimitiveProjectionAsyncQueryAttribute : EnableQueryAttribute
{
    public PrimitiveProjectionAsyncQueryAttribute()
    {
        EnableAsyncPaging = true;
        PageSize = 2;
    }

    public override IQueryable ApplyQuery(IQueryable queryable, ODataQueryOptions queryOptions) => base.ApplyQuery(queryable, queryOptions).Cast<AsyncPagingRow>().Select(row => row.Name);
}

public class IgnoredTopAsyncQueryAttribute : EnableQueryAttribute
{
    public IgnoredTopAsyncQueryAttribute()
    {
        EnableAsyncPaging = true;
        PageSize = 2;
        AsyncPagingBufferSize = 64;
    }

    public override IQueryable ApplyQuery(IQueryable queryable, ODataQueryOptions queryOptions) => queryOptions.ApplyTo(queryable, new ODataQuerySettings { PageSize = PageSize }, AllowedQueryOptions.Top);
}

public class AppendedAsyncQueryAttribute : EnableQueryAttribute
{
    public AppendedAsyncQueryAttribute()
    {
        EnableAsyncPaging = true;
        PageSize = 2;
        AsyncPagingBufferSize = 64;
    }

    public override IQueryable ApplyQuery(IQueryable queryable, ODataQueryOptions queryOptions) => base.ApplyQuery(queryable, queryOptions).Cast<AsyncPagingRow>().Concat(queryable.Cast<AsyncPagingRow>().Where(row => row.Id > 1));
}

public class OwnedAsyncQueryAttribute : EnableQueryAttribute
{
    public OwnedAsyncQueryAttribute()
    {
        EnableAsyncPaging = true;
        PageSize = 2;
    }

    public override IQueryable ApplyQuery(IQueryable queryable, ODataQueryOptions queryOptions) => queryable.Cast<AsyncPagingRow>().Take(1);
}

public class FilteringAsyncStreamQueryAttribute : EnableQueryAttribute
{
    public bool CallBase { get; set; } = true;

    public FilteringAsyncStreamQueryAttribute()
    {
        EnableAsyncPaging = true;
        PageSize = 2;
    }

    public override object ApplyQuery(object entity, ODataQueryOptions queryOptions)
    {
        var store = queryOptions.Request.HttpContext.RequestServices.GetRequiredService<AsyncPagingStore>();
        store.Requests[queryOptions.Request.Query["tag"].ToString()].QueryHooks++;
        return Filter((IAsyncEnumerable<AsyncPagingRow>)(CallBase ? base.ApplyQuery(entity, queryOptions) : entity));
    }

    private static async IAsyncEnumerable<AsyncPagingRow> Filter(IAsyncEnumerable<AsyncPagingRow> source, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (AsyncPagingRow row in source.WithCancellation(cancellationToken))
        {
            if (row.Id >= 3)
            {
                yield return row;
            }
        }
    }
}

public class QueryableAsyncStreamQueryAttribute : EnableQueryAttribute
{
    public QueryableAsyncStreamQueryAttribute()
    {
        EnableAsyncPaging = true;
        PageSize = 2;
    }

    public override object ApplyQuery(object entity, ODataQueryOptions queryOptions)
    {
        var services = queryOptions.Request.HttpContext.RequestServices;
        services.GetRequiredService<AsyncPagingStore>().Requests[queryOptions.Request.Query["tag"].ToString()].QueryHooks++;
        return base.ApplyQuery(services.GetRequiredService<AsyncPagingContext>().Rows.Where(row => row.Id >= 2), queryOptions);
    }
}
