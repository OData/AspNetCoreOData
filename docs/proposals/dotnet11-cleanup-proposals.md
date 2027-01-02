# ASP.NET Core OData: focused improvements

| Proposal | Value | Main check |
| --- | --- | --- |
| 1. Request cancellation | Stop response copying and query-body reads after disconnect. | Preserve cancellation, ordinary errors, and stream ownership. |
| 2. Failure cleanup | Release owned buffers and deserialization resources on failure. | Do not mask the original error or dispose host-owned streams. |
| 3. Paging isolation | Keep model-derived page sizes out of shared filter settings. | Reused filters must not carry paging between requests/models. |
| 4. Minimal API scopes and models | Keep service lifetimes and inferred-model sharing consistent. | Never resolve scoped services from a root or freeze request-dependent models. |
| 5. Content negotiation | Make headers describe the selected serialization. | Preserve defaults and avoid mutating caller-supplied media types. |
| 6. Explicit results and binding failures | Avoid applying OData queries to non-OData/error results. | Preserve original status/body and handler invocation rules. |
| 7. .NET 11 compatibility | Validate the existing package before retargeting. | Exercise real relational query translation and paging. |

## Evidence and checks

<details>
<summary>1. Request cancellation</summary>

[Batch copying][batch-copy] and [formatter copy/flush][formatter-copy] omit tokens; [query-body parsing][query-parser] translates all read exceptions. Pass `RequestAborted` to supported I/O overloads and let request cancellation escape the generic parse-error catch. Test cancellation before/during I/O and unchanged successful output.

Proposed batch invocation:

```csharp
await context.Response.Body.CopyToAsync(stream, context.RequestAborted).ConfigureAwait(false);
```

</details>

<details>
<summary>2. Failure cleanup</summary>

[Batch buffering][batch-buffer] transfers its allocated stream only after copying; [Minimal binding][binding] and [MVC input formatting][input] clean collected resources after successful reading. Make ownership transfer explicit and use failure-safe cleanup. Inject copy/read/disposal failures and preserve the primary exception.

</details>

<details>
<summary>3. Paging isolation</summary>

[Endpoint filter processing][paging] writes model-derived paging into shared `QuerySettings`. Characterize reuse, then use request-local effective settings. Compare different models, a model without a page size, explicit `PageSize`, concurrent requests, counts, and followed next links.

</details>

<details>
<summary>4. Minimal API scopes and models</summary>

[Request resolution][scope] creates a scope, while [result-only serialization][result] can use the metadata root directly. Unify request-service ownership without disposing caller-owned providers. [Model inference][models] caches models produced by callbacks receiving `HttpContext`: share only endpoint-stable models. Test service identities/disposal, parallel initialization, explicit models, and request-dependent callbacks.

</details>

<details>
<summary>5. Content negotiation</summary>

[MVC preparation][negotiation] modifies the media type before copying it; [Minimal results][result] can serialize using parameters but emit bare `application/json`. Copy before modifying and reconcile headers with actual output. Check metadata levels, IEEE754, charset, `$format`, OData versions, and reused media-type instances.

</details>

<details>
<summary>6. Explicit results and binding failures</summary>

[Query post-processing][post-processing] unwraps `ODataResult` without a general non-OData `IResult` pass-through. Characterize `BadRequest`, `NotFound`, custom results, and [.NET 11 binding-failure filter invocation][binding-change]. Preserve OData wrapper query handling; do not turn binding failures into successful handler execution.

</details>

<details>
<summary>7. .NET 11 compatibility</summary>

Run a .NET 11 consumer against the existing `net10.0` package and retain a .NET 10 baseline. Exercise [query composition][queries] through controllers and Minimal APIs with a relational provider: nested select/expand/filter, aggregation, nullable values, counts, and paging. Record actual SDK/runtime and package assets. Minimal API support does not establish NativeAOT support.

</details>

Examples are proposals, not executed implementations.

[batch-copy]: https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Batch/ODataBatchResponseItem.cs#L50-L63
[formatter-copy]: https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Formatter/ODataOutputFormatter.cs#L424-L432
[query-parser]: https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/DefaultODataQueryRequestParser.cs#L39-L66
[batch-buffer]: https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Batch/ODataBatchReaderExtensions.cs#L210-L224
[binding]: https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Extensions/HttpContextExtensions.cs#L249-L278
[input]: https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Formatter/ODataInputFormatter.cs#L129-L149
[paging]: https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQueryEndpointFilter.cs#L181-L233
[scope]: https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Extensions/HttpContextExtensions.cs#L198-L221
[result]: https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Results/ODataResult.cs#L106-L138
[models]: https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Extensions/HttpContextExtensions.cs#L111-L166
[negotiation]: https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Formatter/ODataOutputFormatter.cs#L303-L339
[post-processing]: https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQueryEndpointFilter.cs#L166-L211
[binding-change]: https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-11?view=aspnetcore-11.0#endpoint-filters-observe-parameter-binding-failures
[queries]: https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQueryOptions.cs#L360-L465
