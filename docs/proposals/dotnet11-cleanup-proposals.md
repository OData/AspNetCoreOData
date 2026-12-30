# ASP.NET Core OData cleanup and .NET 11 proposals

## Review first

| Proposal | Change and value | Main review question |
| --- | --- | --- |
| [1. Cancellation](#asp-1) | Pass request tokens through response I/O and `/$query` reads; stop abandoned work. | Does cancellation retain the correct error and stream ownership? |
| [2. Failure cleanup](#asp-2) | Release owned buffers and deserialization resources when operations fail. | Can cleanup run without masking the original failure? |
| [3. Paging isolation](#asp-3) | Keep model-derived page sizes in request-local settings. | Can a reused filter retain a previous model's page size? |
| [4. Service scopes](#asp-4) | Use consistent request scopes across Minimal API result/binding/batch paths. | Who owns each provider and when is it disposed? |
| [9. .NET 11 compatibility](#asp-9) | Exercise the existing package on .NET 11 with relational query workloads. | Are translation, paging, and runtime behavior unchanged? |

## Next decisions

| Proposal | Change and value | Main review question |
| --- | --- | --- |
| [5. Model sharing](#asp-5) | Share inferred models only when configuration is endpoint-stable. | Does a callback depend on the current request? |
| [6. Reflection setup](#asp-6) | Reuse collection setup and hoist Delta attribute discovery. | Are overload selection and mutable state preserved? |
| [7. Negotiation](#asp-7) | Avoid modifying supplied media types; align headers with serialization. | Do headers describe the actual representation? |
| [8. Feed sequencing](#asp-8) | Share sync/async setup without materializing feeds. | Are enumeration, counts, and next-link timing unchanged? |
| [10. OpenAPI](#asp-10) | Describe OData envelopes from the EDM at endpoint construction. | Does the schema match actual projected/paged responses? |
| [11. Binding/results](#asp-11) | Keep failed binding and explicit non-OData results out of query composition. | Are original status, body, and handler invocation preserved? |
| [12. Async validation](#asp-12) | Demonstrate opt-in .NET 11 application-model validation. | Does custom binding participate without duplicate/PATCH validation? |
| [13. Compression](#asp-13) | Exercise .NET 11 compression with streaming and body limits. | Are decompressed limits and failure responses correct? |

## Evidence and examples

## Core cleanup

<a name="asp-1"></a>
<details>
<summary><strong>1. Propagate cancellation through response I/O and POST /$query</strong></summary>


Batch response copying checks cancellation before a tokenless copy; formatter
copy/flush also omit tokens. Query-body parsing reads without a token and
translates every read exception to `ODataException`. Pass `RequestAborted` to
supported overloads and preserve request cancellation instead of reporting
malformed query input. These APIs already exist on .NET 10:
[CopyToAsync](https://learn.microsoft.com/en-us/dotnet/api/system.io.stream.copytoasync?view=net-10.0),
[FlushAsync](https://learn.microsoft.com/en-us/dotnet/api/system.io.stream.flushasync?view=net-10.0),
and [ReadToEndAsync](https://learn.microsoft.com/en-us/dotnet/api/system.io.streamreader.readtoendasync?view=net-10.0).

Proposed replacements inside the existing methods:

```csharp
await context.Response.Body.CopyToAsync(
    stream, context.RequestAborted).ConfigureAwait(false);

// Formatter helper: keep its existing source-null check.
await source.CopyToAsync(
    response.Body, response.HttpContext.RequestAborted).ConfigureAwait(false);
await response.Body.FlushAsync(
    response.HttpContext.RequestAborted).ConfigureAwait(false);
```

For the parser, retain UTF-8, disabled BOM detection, and `leaveOpen: true`:

```csharp
return await reader.ReadToEndAsync(request.HttpContext.RequestAborted)
    .ConfigureAwait(false);
```

Place this branch before the existing general catch:

```csharp
catch (OperationCanceledException)
    when (request.HttpContext.RequestAborted.IsCancellationRequested)
{
    throw;
}
```

Cancel before and during copy/read/flush using blocking, cancellation-aware
streams; assert token delivery, unchanged successful bytes/query text, and
existing ordinary-error translation. Batch context creation reuses non-excluded
features: verify outer cancellation in a real host. Custom streams may ignore
tokens; never write a second error payload after the response starts.

Sources: [batch copy](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Batch/ODataBatchResponseItem.cs#L50-L63), [formatter copy/flush](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Formatter/ODataOutputFormatter.cs#L424-L432), [query parser](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/DefaultODataQueryRequestParser.cs#L39-L66), [batch contexts](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Batch/ODataBatchReaderExtensions.cs#L293-L351).

</details>

<a name="asp-2"></a>
<details>
<summary><strong>2. Close owned resources on failed buffering and deserialization</strong></summary>


Batch reconstruction allocates a destination `MemoryStream` before an awaited
copy and transfers it only afterward. Batch response code releases
`ODataBatchStream` after a successful copy. Minimal parameter binding and MVC
input formatting dispose collected resources only after a successful read.
Make transfer explicit and move owned-resource cleanup to failure-safe paths.
Also audit Minimal binding's broad catch for cancellation and quota failures
before translating ordinary binding errors.

Inject copy, deserializer, cancellation, and cleanup failures; establish which
resources were actually registered/owned and preserve the original failure
where cleanup also throws. Verify seekable subrequest bodies and exactly-once
cleanup after transfer. Do not dispose host-owned streams, replace intentional
batch buffering with pooling/disk I/O without evidence, or infer a retained-memory
leak from this control-flow observation.

Sources: [batch buffering](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Batch/ODataBatchReaderExtensions.cs#L210-L224), [response cleanup](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Batch/ODataBatchResponseItem.cs#L52-L63), [Minimal binding](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Extensions/HttpContextExtensions.cs#L249-L278), [MVC input formatting](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Formatter/ODataInputFormatter.cs#L129-L149).

</details>

<a name="asp-3"></a>
<details>
<summary><strong>3. Keep model-bound paging out of shared filter settings</strong></summary>


Registration stores a configured filter instance. Post-handler processing writes
derived paging into `QuerySettings.ModelBoundPageSize`, without clearing it when
the next model has no page size. Characterize reuse, then use request-local
effective settings for derived values rather than retaining them in endpoint
configuration. Preserve custom filters and explicit `PageSize` precedence.

Reuse one filter sequentially and concurrently across models with different page
sizes, including a model without one. Assert configured defaults, counts, page
contents, and followed next links. Establish observable impact before calling
this state-retention path a reproduced request-isolation bug.

Sources: [registration](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/ODataEndpointConventionBuilderExtensions.cs#L91-L100), [paging state](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQueryEndpointFilter.cs#L181-L233).

</details>

<a name="asp-4"></a>
<details>
<summary><strong>4. Unify Minimal API provider ownership and request scopes</strong></summary>


Endpoint metadata lazily builds/stores a route provider. Request-provider
resolution creates a scope, while result-only serialization can assign the
metadata provider directly; Minimal batch parsing creates another scope.
Define one ownership contract for endpoint-created roots, caller-supplied
providers, and request scopes. Characterize result-only, query-filter,
bound-parameter, and batch paths before unifying resolution or coordinating
initialization; avoid resolving scoped serializers from a root.

Disposable scoped/singleton probes should establish service identities and
disposal on success, failure, cancellation, and shutdown. Test parallel first
access and externally assigned providers. Preserve intentional route-component
containers; never dispose caller-owned roots or substitute a global provider.

Sources: [metadata provider](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/ODataMiniMetadata.cs#L68-L117), [request scope](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Extensions/HttpContextExtensions.cs#L198-L221), [result services](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Results/ODataResult.cs#L108-L120), [batch scope](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Batch/DefaultODataBatchHandler.cs#L113-L129).

</details>

<a name="asp-5"></a>
<details>
<summary><strong>5. Define when inferred endpoint models may be shared</strong></summary>


Model resolution prefers explicit models, invokes parameter/service
`IODataModelConfiguration` with `HttpContext`, then stores the inferred model in
endpoint metadata. Distinguish endpoint-stable configuration from request-dependent
callbacks. Prefer explicit models; coordinate construction only where sharing is
valid, making model identity and cold-start work predictable without global
CLR-type caching.

Test multiple endpoints using the same CLR type, parameter overrides, concurrent
first requests, and callbacks using request services/context. Preserve explicit-model
precedence and provider/model consistency from proposal 4; freezing a
context-dependent callback changes application behavior.

Source: [model resolution and caching](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Extensions/HttpContextExtensions.cs#L111-L166).

</details>

<a name="asp-6"></a>
<details>
<summary><strong>6. Reuse reflection setup, not mutable collection or Delta state</strong></summary>


Collection mutation duplicates Add-method lookup; non-`IList` mutation allocates
an invocation array per item. Delta already caches accessors but repeats type-level
`DataContractAttribute` discovery inside its property predicate. Factor collection
resolution while keeping contextual errors; hoist Delta's attribute inspection
within the existing cache factory. Profile non-`IList` mutation before adding a
typed adapter/cache. Keep changed values and caller-specific names instance-local.

Preserve array rejection, exact overload selection, primitive/null conversion,
throwing Add/Clear, inheritance, ignore attributes, read-only collections, and
dynamic dictionaries. Measure cold Delta discovery separately from per-item
mutation; retain reflection fallback rather than requiring dynamic code.

Sources: [collection mutation](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Formatter/Deserialization/CollectionDeserializationHelper.cs#L27-L130), [Delta discovery](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Deltas/DeltaOfT.cs#L839-L866).

</details>

<a name="asp-7"></a>
<details>
<summary><strong>7. Avoid mutating negotiation inputs; align declared and actual headers</strong></summary>


MVC header preparation adds `odata.metadata=minimal` to its input media type
*before* copying it. Minimal result writing parses an existing content type for
serialization, then writes bare `application/json` to the response. Evaluate
copying before modification in MVC; characterize whether Minimal headers describe
the selected representation, then reconcile intentional differences. Share only
equivalent logic, not MVC negotiation policy.

Reuse a media-type instance and verify no caller-visible mutation. Compare
headers/bodies for explicit content types, `$format`, metadata levels, IEEE754
parameters, charset, and OData versions across both paths. Preserve defaults and
document deliberately different behavior.

Sources: [MVC header preparation](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Formatter/ODataOutputFormatter.cs#L303-L339), [Minimal result headers](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Results/ODataResult.cs#L106-L138).

</details>

<a name="asp-8"></a>
<details>
<summary><strong>8. Share resource-set sequencing without losing streaming</strong></summary>


Resource-set serialization duplicates setup and deferred next-link finalization
across `IEnumerable` and `IAsyncEnumerable`; async enumeration already uses
`WithCancellation`. Share small helpers and contract tests while retaining
separate streaming loops, reducing one-sided fixes without materialization or
manufactured async adapters.

Empty/nonempty/page-boundary feeds must enumerate once, dispose enumerators on
failure, preserve cancellation/counts/next links, and write the next link after
items for `odata.streaming=true`.

Source: [resource-set serialization](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Formatter/Serialization/ODataResourceSetSerializer.cs#L118-L189).

</details>

## .NET 11 consumption and integration

<a name="asp-9"></a>
<details>
<summary><strong>9. Validate the existing package on .NET 11 before retargeting</strong></summary>


Core targets `net10.0`. Query composition orders aggregation, compute parsing,
filter/search, count, and stable ordering; null propagation and correlated
buffering are provider-sensitive. Run a .NET 11 consumer matrix against the
current asset and retain a .NET 10 reference. Reuse a small query corpus across
controllers, direct options, and Minimal filters, preserving their validation
setup. Record SDK/runtime, package graph, OS/architecture, and deployment mode.

Include nested select/expand/filter, aggregation/compute, nullable keys, count
with paging, followed next links, and supported application joins. Verify
translation, execution, shape, and query counts with a relational provider;
LINQ-to-Objects alone is insufficient. No Join regression is established.

[Runtime changes](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime)
include new hardware baselines and Runtime Async. Shared-framework-only ASP.NET
Core libraries already [enable Runtime Async](https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-11?view=aspnetcore-11.0#runtime-async-enabled-for-shared-framework-libraries):
test cancellation, disposal, exception stacks, and `AsyncLocal` flow without a
new OData compiler switch. Official [Native AOT guidance](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/native-aot?view=aspnetcore-11.0#review-aspnet-core-and-native-aot-compatibility)
lists OData as **unsupported**; Minimal API support is not OData AOT support.

Sources: [core project](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Microsoft.AspNetCore.OData.csproj#L1-L33), [query composition](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQueryOptions.cs#L360-L465), [provider settings](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQuerySettings.cs#L88-L122).

</details>

<a name="asp-10"></a>
<details>
<summary><strong>10. Describe OData response envelopes at endpoint construction</strong></summary>


`WithODataResult` wraps POCOs after execution and passes explicit `IResult`
through. The existing OpenAPI sample serializes 2.0/3.0 documents independently
of the framework generator. Prototype opt-in construction-time metadata/document
transformations using configured EDM and result shapes. A CLR array schema does
not describe this representative complete-entity feed:

```json
{
  "@odata.context": "https://localhost/odata/$metadata#Products",
  "value": [{ "Id": 1, "Name": "Tea" }]
}
```

A limited application-side bridge using the existing
[Produces<T> API](https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.http.openapiroutehandlerbuilderextensions.produces?view=aspnetcore-10.0):

```csharp
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

public static class ProductEndpointDocumentation
{
    public static RouteHandlerBuilder DescribeProducts(RouteHandlerBuilder endpoint)
    {
        return endpoint.Produces<ProductFeedSchema>(
            StatusCodes.Status200OK, "application/json");
    }
}

public sealed class ProductFeedSchema
{
    [JsonPropertyName("@odata.context")]
    public string? Context { get; init; }
    [JsonPropertyName("value")]
    public required IReadOnlyList<ProductSchema> Value { get; init; }
}

public sealed class ProductSchema
{
    [JsonPropertyName("Id")]
    public int Id { get; init; }
    [JsonPropertyName("Name")]
    public string? Name { get; init; }
}
```

Apply the helper to an already configured product endpoint: it documents only
that shape and does not change serialization. Explicit JSON names protect the
documentation model from application naming policies.

Compare documents with actual entity, collection, projection, count/paging,
error, and IEEE754 payloads before broadening the schema. Preserve explicit
`IResult` behavior and query policy. The .NET 11 generator
[defaults to OpenAPI 3.2](https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-11?view=aspnetcore-11.0#openapi-32-by-default);
select `OpenApiSpecVersion.OpenApi3_1` for incompatible tooling. Do not silently
change the separate sample's document-version contract.

Sources: [runtime wrapping](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/ODataEndpointConventionBuilderExtensions.cs#L145-L177), [OpenAPI sample](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/sample/ODataRoutingSample/OpenApi/ODataOpenApiMiddleware.cs#L77-L118).

</details>

<a name="asp-11"></a>
<details>
<summary><strong>11. Keep Minimal binding failures and explicit results out of query composition</strong></summary>


The query filter runs pre/post-handler processing; post-processing unwraps
`ODataResult` but has no general `IResult` pass-through check. .NET 11
[runs filters even after binding fails](https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-11?view=aspnetcore-11.0#endpoint-filters-observe-parameter-binding-failures)
when filters are configured. Characterize failed-binding invocation and explicit
`Results.BadRequest`, `NotFound`, and custom results with query strings present.
Keep non-OData/failure results out of composition while retaining query
application to OData wrappers; custom error bodies should be opt-in.

Malformed route/query/body inputs must retain failure status and never run
business handlers or become success-shaped results. Test filter order and
development/production: `ThrowOnBadRequest` affects whether filters observe a
400 or an exception. Custom OData binding can throw its own exception; not every
binding failure becomes a framework 400.

Sources: [filter invocation](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQueryEndpointFilter.cs#L64-L106), [post-processing](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQueryEndpointFilter.cs#L166-L211).

</details>

<a name="asp-12"></a>
<details>
<summary><strong>12. Demonstrate opt-in asynchronous request-model validation</strong></summary>


OData query validation is synchronous and runs before the handler. .NET 11
[Minimal API async validation](https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-11?view=aspnetcore-11.0#async-validation-for-minimal-apis)
supports `AsyncValidationAttribute` and `IAsyncValidatableObject` through
`Microsoft.Extensions.Validation`. Add an application sample for awaited
database/service rules on OData-bound models. Keep business/model validation
distinct from query syntax, restrictions, and complexity validation.

Verify actual custom-binding participation, validator order, scoped services,
cancellation, failure bodies, and opt-out behavior. Delta/PATCH must distinguish
omitted from explicit-null properties and avoid duplicate validation. Do not
replace the synchronous query-validator extension contract or invent async parsing.

Source: [query validation hook](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQueryEndpointFilter.cs#L129-L157).

</details>

<a name="asp-13"></a>
<details>
<summary><strong>13. Check compression/decompression against streaming and body limits</strong></summary>


Endpoint body enforcement uses endpoint/server quotas or a fallback stream;
POST `/$query` reads its body before changing the method to GET. .NET 11 adds
[default zstd providers](https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-11?view=aspnetcore-11.0#zstandard-response-compression-and-request-decompression)
when compression/decompression middleware is registered; response compression
[always adds Vary: Accept-Encoding](https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-11?view=aspnetcore-11.0#response-compression-always-emits-vary-accept-encoding).
Add application cases with actual middleware order, not a library compressor.
Verify decompressed-body limits for entity writes, batch, and `/$query`, plus
compressed streaming response fidelity.

Cover known/unknown lengths, below/at/above decompressed limits, invalid/truncated
compressed bodies, cancellation, and unchanged uncompressed payload meaning.
[Decompression limits](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/middleware/request-decompression?view=aspnetcore-11.0#request-size-limits)
can throw `InvalidOperationException`, unlike OData's 413 quota exception:
characterize error/status handling, especially the broad catches in proposals
1-2. Preserve strict application limits and distinguish compressed wire length
from decompressed length; no existing bypass is asserted.

Sources: [body enforcement](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/ODataEndpointConventionBuilderExtensions.cs#L286-L401), [query transformation](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQueryRequestMiddleware.cs#L77-L107).

Examples are proposals, not executed implementations; performance benefits require measurement.
</details>
