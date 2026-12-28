# Opt-in asynchronous paging

`EnableAsyncPaging` lets MVC OData actions enumerate server-driven pages asynchronously when their query provider supports `IAsyncEnumerable<T>`. It defaults to `false`: existing applications keep their current execution behavior and public collection APIs.

## Enable it on an action

For an existing OData controller returning a database query, enable the flag alongside your page size:

```csharp
[EnableQuery(PageSize = 100, EnableAsyncPaging = true)]
public IQueryable<Product> Get()
{
    return dbContext.Products;
}
```

The action must be served by the MVC OData formatter. Configure it through your existing controller, model, and `AddOData` registration. You can also set the property on a controller's query attribute or an `EnableQueryAttribute` registered as an MVC filter; do not install multiple query filters for the same action.

### Optional bounded prefetch

`AsyncPagingBufferSize` defaults to `1`, preserving pull-by-pull enumeration without a buffer. You can explicitly opt into larger batches:

```csharp
[EnableQuery(PageSize = 100, EnableAsyncPaging = true, AsyncPagingBufferSize = 64)]
public IQueryable<Product> Get()
{
    return dbContext.Products;
}
```

The value must be positive. The iterator rents one reusable buffer, caps each fill by the remaining page-plus-lookahead and `$top` limit, and returns it on completion, failure, cancellation, or early disposal. The pool may rent a larger array; its physical length never increases the read-ahead limit. For bare streams, `$skip` is consumed before filling the buffer.

Reads are sequential and demand-driven, not performed by a background producer. A slow client eventually stops further fills when response writes encounter backpressure, although the hosting and network layers also buffer data. Cancellation is checked between source reads and buffered items.

Larger buffers can improve throughput by grouping reads and serialization, but can delay first bytes with genuinely asynchronous sources and move a source failure ahead of buffered output. They do not reduce database I/O latency or release a reader early. Choose a size using your provider, payload, and client workload; setting a size alone does nothing when `EnableAsyncPaging` is `false`.

#### Stable-item requirement

Prefetch buffers **object references, not snapshots**. Your source must not reuse or mutate a returned object, return it to a pool, or invalidate its serialized values/resources while later items are being prefetched. Keep those values valid and unchanged until serialization consumes them; values used for continuation must also remain valid until the next link is generated.

A repeatable, stably ordered stream is not sufficient if it reuses one mutable row object. With page size `2`, reading a third row into that same object before serialization can change the first page from IDs `[1,2]` to `[3,3]`.

For bare streams with borrowed or reused rows, leave `AsyncPagingBufferSize` at `1`, so each row is serialized before advancing the source, or project each row into an application-owned stable snapshot **before** prefetch. Copy any borrowed mutable property values or resources that serialization needs as well; a shallow copy may still share them. The library does not clone items or take ownership of application resources.

Request the collection as usual and follow the returned `@odata.nextLink` unchanged. The final page has no next link, including when its length exactly equals the configured page size.

Filtering, ordering, projection, and other supported query options remain provider-side. The provider receives a limit of at most the page size plus one. The extra item determines whether another page exists; it is not returned to the client or used as the continuation key. No separate existence query is issued.

## Compatibility and scope

| Situation | Execution |
|---|---|
| Flag omitted or `false` | Existing behavior |
| Async-capable queryable of entity or complex reference types with a configured or model-bound page size | Page read asynchronously during serialization |
| Primitive collections | Existing execution and collection serializer |
| Synchronous queryable or enumerable | Existing synchronous execution |
| No effective page size | Existing behavior; the flag does not create a limit |
| `$count=true` or `/$count` | Existing execution; asynchronous count is not introduced |
| Expanded child collections | Existing child paging and count behavior |
| Direct `ODataQueryOptions.ApplyTo` / `LimitResults` calls | Existing synchronous API contracts |
| Minimal APIs and ordinary non-OData JSON endpoints | Unchanged |

`TruncatedCollection<T>` still inherits from `List<T>` and retains its constructors and inherited members. The async paging response is a separate internal type, not a replacement public collection.

## Bare async streams

An action returning only `IAsyncEnumerable<T>`, rather than a queryable provider, can opt into offset paging with `$skip` and `$top`. The application must provide a repeatable, stably ordered stream across requests. Skipping consumes the preceding items, so a database queryable is generally preferable for large offsets.

These streams cannot apply `$filter`, `$orderby`, `$search`, `$apply`, `$compute`, `$select`, `$expand`, `$count=true`, or `$skiptoken`. This restriction includes automatic select and expand settings configured on the model. Unsupported effective query options return a query-validation error before the source is enumerated, rather than silently dropping a model-configured projection.

Stream continuation links use `$skip` even when queryable endpoints use skip tokens. Standard validation limits still apply.

## Cancellation, errors, and resource lifetime

Enumeration receives the request cancellation token and disposes its source asynchronously on completion, failure, or disconnect. A source must cooperate with cancellation to interrupt an outstanding read.

The flag changes execution timing: database and enumeration failures can happen during serialization, after response headers or part of the body have been sent. The library propagates failures rather than returning a successful partial page, retrying synchronously, or promising an HTTP error status that can no longer be written.

Streaming can keep a database reader and connection open while a slow client receives data. Measure connection lifetime as well as allocations and request throughput before enabling it broadly. Count-bearing requests and nested query execution are not claimed to be fully asynchronous.

## Custom query attributes

Existing virtual `ApplyQuery` hooks are still invoked, including the object overload for bare async streams. With the flag enabled, the normal base hook composes the query without eagerly materializing a page; the MVC execution path finalizes paging after the hook returns. A stream override can filter the async source before paging or supply a queryable through the base queryable hook; the final result determines which paging and query-composition capabilities apply.

If a subclass deliberately materializes the base result, that subclass owns the resulting synchronous work. If it returns a synchronous query, paging uses the existing implementation. An override that does not invoke the base hook retains ownership of its query and paging decisions.

## Roll back

Set `EnableAsyncPaging = false` or remove the property. No collection-type migration or query-provider replacement is required.
