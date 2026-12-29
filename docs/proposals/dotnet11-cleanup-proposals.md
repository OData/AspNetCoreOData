> **DRAFT - DISCUSSION ONLY - DO NOT MERGE**

# ASP.NET Core OData cleanup and .NET 11 proposals

This is a source-backed catalog for deciding which cleanup and .NET 11
integration investigations deserve separate implementation proposals. It is not
an implementation plan approved for execution. **These proposals are not
implemented, compiled, tested, or benchmarked. All expected benefits are
unmeasured.** Keep any PR containing this document draft and discussion-only;
DO NOT MERGE.

## Baseline and boundaries

- Date: 2026-12-29.
- Repository: OData/AspNetCoreOData, `dev-10.x`.
- Inspected base: `133a80c2e012eb5d7c66e028da691617ea6a7b85`.
- Source evidence comes only from this worktree. Every source link below pins
  that exact commit, not a moving branch or the older starting document.
- Both shipping projects target `net10.0`:
  [core project, line 4](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Microsoft.AspNetCore.OData.csproj#L4)
  and [Newtonsoft.Json project, line 4](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData.NewtonsoftJson/Microsoft.AspNetCore.OData.NewtonsoftJson.csproj#L4).
  [Central dependency properties, lines 3-12](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/Directory.Packages.props#L3-L12)
  specify ODataLib 9.1.2 with an upper bound below 10, ModelBuilder 3.0.0 with
  an upper bound below 4, and MVC Newtonsoft.Json 8.0.17. These version numbers
  alone establish neither incompatibility nor a dependency defect.
- The workspace starting document, `dotnet11-improvement-proposals.md`,
  supplied the cancellation and OpenAPI starting ideas. Its older commit links
  and its other-repository proposals are not evidence for this catalog.

There are **21 opportunities: 13 framework-independent cleanups (C01-C13) and
8 .NET 11 feature/compatibility investigations (N01-N08)**. Minimal APIs already
exist here. No Join regression, vulnerability, cache leak, or provider-lifetime
failure is asserted. Where a concern needs reproduction, it is explicitly a
hypothesis.

### Compatibility rules for every proposal

Preserve shipped public/protected APIs, override dispatch, public defaults,
exception contracts, wire formats, enabled query options, ordering, paging,
and application-owned policy. Do not silently add validation, caching, telemetry
export, query limits, or global compiler switches. Maintain explicit `IResult`
pass-through and existing `DateOnly`/`TimeOnly` behavior.

First evaluate existing packages in .NET 11 applications; do not assume adopting
the SDK requires retargeting the library or dropping `net10.0`. Any new
target-specific asset or public API needs separate approval and API-baseline
review. ODataLib and ModelBuilder are package dependencies here; their
implementations were not inspected.

### Priority and effort

P1 means investigate first, P2 means a useful follow-up, and P3 means exploratory.
S means a localized change, M means several interacting paths, and L means a
cross-cutting integration. These are relative estimates, not schedules.
Acceptance criteria below are proposed future gates, not completed validation.

## Framework-independent cleanup catalog

### C01 - Carry cancellation through response copy and flush

- **Kind / priority / effort:** Cleanup; P1 / S-M; no .NET 11 dependency.
- **Current evidence:** [Batch response, lines 50-63](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Batch/ODataBatchResponseItem.cs#L50-L63)
  checks cancellation once and then uses tokenless `CopyToAsync`.
  [Formatter helper, lines 424-432](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Formatter/ODataOutputFormatter.cs#L424-L432)
  copies and flushes without a token.
- **Action:** Pass the appropriate request-aborted token to supported copy and
  flush overloads; trace outer-batch cancellation into synthetic contexts.
  Keep stream ownership and cleanup explicit when copying fails.
- **Expected benefit, unmeasured:** Stop avoidable response work after disconnect.
- **Compatibility risk:** Earlier cancellation changes failure timing; arbitrary
  custom streams may ignore tokens. Never replace an already-started response
  with a second error payload.
- **Acceptance:** Cancellation before and during a write reaches the destination
  and flush; success bytes remain identical; success, cancellation, and write
  failure preserve owned-stream cleanup in ordinary and batch responses.

### C02 - Preserve cancellation while reading a POST /$query body

- **Kind / priority / effort:** Cleanup; P1 / S; no .NET 11 dependency.
- **Current evidence:** [Default query parser, lines 39-66](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/DefaultODataQueryRequestParser.cs#L39-L66)
  uses tokenless `ReadToEndAsync` and translates all exceptions to `ODataException`.
- **Action:** Use the existing request token for body reading and distinguish
  request cancellation from parse/read errors before the broad translation.
  Retain UTF-8, no BOM detection, and leave-open behavior.
- **Expected benefit, unmeasured:** More predictable aborted-request behavior
  and less unnecessary body reading.
- **Compatibility risk:** Cancellation would no longer look like the existing
  generic parse error. Agree on host-visible handling without changing ordinary
  malformed-body errors or exposing read exception details.
- **Acceptance:** A blocking cancellation-aware input observes the exact request
  token; cancellation stays cancellation; normal read failures retain the
  established error; successful query text and input-stream ownership match.

### C03 - Make batch body buffering an explicit ownership boundary

- **Kind / priority / effort:** Cleanup; P2 / M; no .NET 11 dependency.
- **Current evidence:** [Batch operation reconstruction, lines 210-224](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Batch/ODataBatchReaderExtensions.cs#L210-L224)
  intentionally copies reader-owned content into a `MemoryStream`, then assigns
  it to the synthetic request. The source copy already accepts cancellation.
- **Action:** Isolate buffer construction and ownership transfer, dispose a
  not-yet-transferred destination on failure, and document who disposes the
  transferred stream. Only evaluate a replaceable buffering strategy after
  profiling large representative batches.
- **Expected benefit, unmeasured:** Easier failure-path reasoning and potentially
  lower peak memory if a compatible strategy proves worthwhile.
- **Compatibility risk:** The reader stream cannot simply escape its lifetime.
  Disk spilling or pooling changes deployment and disposal assumptions; neither
  is authorized by this proposal. No leak is demonstrated here.
- **Acceptance:** Verify readable, seekable subrequest bodies, length/position,
  failure before transfer, cancellation, and exactly-once owned-resource cleanup
  across operations and changesets.

### C04 - Simplify synchronous work behind ValueTask hooks

- **Kind / priority / effort:** Cleanup; P2 / S-M; no .NET 11 dependency.
- **Current evidence:** [Query filter, lines 129-157](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQueryEndpointFilter.cs#L129-L157)
  ends synchronous validation with `await ValueTask.CompletedTask`;
  [lines 166-211](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQueryEndpointFilter.cs#L166-L211)
  await completed result values after synchronous query composition.
- **Action:** Extract synchronous cores and evaluate returning completed
  `ValueTask` values directly without changing the public virtual signatures.
  Preserve fault delivery through the returned awaitable if required.
- **Expected benefit, unmeasured:** Clearer async boundaries; any allocation or
  throughput improvement needs measurement.
- **Compatibility risk:** Removing `async` can make exceptions throw before an
  awaitable is returned. Derived overrides and caller behavior must not change.
- **Acceptance:** Compare direct invocation and awaiting on success/failure;
  verify override dispatch, validation order, and payloads. Do not add fake async
  query parsing or `Task.Run`.

### C05 - Separate configured query settings from request-derived settings

- **Kind / priority / effort:** Cleanup investigation; P1 / M; framework-independent.
- **Current evidence:** [Endpoint registration, lines 91-100](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/ODataEndpointConventionBuilderExtensions.cs#L91-L100)
  registers a configured filter instance. [Query filter, lines 181-190](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQueryEndpointFilter.cs#L181-L190)
  obtains model-bound paging, and [lines 214-233](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQueryEndpointFilter.cs#L214-L233)
  assign it to `QuerySettings.ModelBoundPageSize`.
- **Action:** Characterize reuse with different model-bound page settings; if
  warranted, copy configured settings into request-local effective settings and
  thread those through composition instead of retaining derived values.
- **Expected benefit, unmeasured:** Clearer distinction between endpoint policy
  and request state. Cross-request impact is a hypothesis, not a reproduced bug.
- **Compatibility risk:** Custom filters can read or mutate the exposed settings.
  Preserve configuration precedence and extensibility.
- **Acceptance:** Sequential and concurrent requests with distinct model settings
  retain their own paging/count/next-link behavior and leave configured defaults
  unchanged; otherwise retain current behavior and document the evidence.

### C06 - Define Minimal API provider and scope ownership

- **Kind / priority / effort:** Cleanup investigation; P1 / M-L; framework-independent.
- **Current evidence:** [Minimal metadata, lines 68-87](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/ODataMiniMetadata.cs#L68-L87)
  lazily stores a provider; [lines 87-117](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/ODataMiniMetadata.cs#L87-L117)
  construct route services. [Batch handler, lines 113-129](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Batch/DefaultODataBatchHandler.cs#L113-L129)
  explicitly creates and stores a scope for minimal metadata.
- **Action:** Document and test creation, concurrent first access, request scope,
  shutdown disposal, and externally supplied provider ownership. Introduce an
  explicit owner only if characterization establishes a gap.
- **Expected benefit, unmeasured:** More maintainable lifetime contracts; no
  duplicate-provider race or undisposed-scope defect is claimed as demonstrated.
- **Compatibility risk:** Route-component providers are intentional. Do not
  replace them with a global root provider or dispose caller-owned providers.
- **Acceptance:** Disposable scoped/singleton probes establish intended identities
  and disposal on normal requests, batch failure, cancellation, and host shutdown,
  including parallel initialization and custom provider assignment.

### C07 - Make inferred model caching policy explicit

- **Kind / priority / effort:** Cleanup investigation; P1 / M-L; framework-independent.
- **Current evidence:** [Context model resolution, lines 111-166](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Extensions/HttpContextExtensions.cs#L111-L166)
  prefers request/endpoint models, invokes parameter- or service-provided
  `IODataModelConfiguration` with `HttpContext`, then stores the inferred model
  in endpoint metadata.
- **Action:** Specify which model configuration is endpoint-stable versus
  request-dependent. Prefer explicitly configured endpoint models; evaluate
  coordinated lazy construction only for a documented stable configuration.
  Do not globally memoize by CLR type.
- **Expected benefit, unmeasured:** Predictable cold-start work and model identity.
  Incorrect sharing or redundant construction remains a hypothesis.
- **Compatibility risk:** A callback can inspect request services or context;
  freezing it earlier or changing cache keys can change application behavior.
- **Acceptance:** Characterize explicit and inferred models, multiple endpoints
  using the same CLR type, parameter configuration, concurrent first requests,
  and a context-dependent callback before selecting any new policy.

### C08 - Reuse collection mutation metadata without changing collection semantics

- **Kind / priority / effort:** Cleanup; P2 / M; no .NET 11 dependency.
- **Current evidence:** [Collection deserialization, lines 27-110](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Formatter/Deserialization/CollectionDeserializationHelper.cs#L27-L110)
  repeats Add-method resolution in two overloads; non-`IList` items use
  `MethodInfo.Invoke` and an argument array per item.
  [Lines 117-130](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Formatter/Deserialization/CollectionDeserializationHelper.cs#L117-L130)
  resolve and invoke Clear separately.
- **Action:** Factor method resolution from contextual error construction;
  profile a reusable typed mutation adapter for non-`IList` collections with
  reflection fallback and an explicitly owned cache if needed.
- **Expected benefit, unmeasured:** Less duplicated resolution logic and potentially
  less per-item reflection overhead on large collections.
- **Compatibility risk:** Preserve array rejection, primitive conversion, exact
  Add overload selection, and exception translation; no mandatory dynamic-code path.
- **Acceptance:** Cover list/set/custom collections, arrays, missing methods,
  conversion/nulls, throwing Add/Clear, and large inputs; benchmark only affected
  paths against unchanged behavior.

### C09 - Consolidate Delta property-discovery setup

- **Kind / priority / effort:** Cleanup; P3 / S-M; no .NET 11 dependency.
- **Current evidence:** [Delta initialization, lines 839-866](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Deltas/DeltaOfT.cs#L839-L866)
  caches property accessors by structured type but repeats type-level
  `DataContractAttribute` discovery inside the property predicate, then derives
  instance-specific updatable names.
- **Action:** Build one immutable property-discovery description per existing
  cache entry, hoisting type-level attribute inspection out of the predicate.
  Keep caller-provided updatable properties and changed values instance-local.
- **Expected benefit, unmeasured:** Simpler cold-path discovery and clearer
  separation of reusable metadata from Delta state, not a claimed hot-path win.
- **Compatibility risk:** Preserve inherited property handling, ignore attributes,
  read-only collections, duplicate-name behavior, and dynamic dictionary exclusion.
- **Acceptance:** Existing plus focused inherited/attribute/open-type cases yield
  identical permitted properties and patch outcomes on fresh and reused instances.
  Measure cold discovery separately from warm Delta creation.

### C10 - Clarify formatter versus Minimal API content negotiation

- **Kind / priority / effort:** Cleanup/characterization; P2 / M; framework-independent.
- **Current evidence:** [Formatter header handling, lines 303-339](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Formatter/ODataOutputFormatter.cs#L303-L339)
  adds minimal-metadata parameters and copies media types.
  [Minimal result, lines 106-138](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Results/ODataResult.cs#L106-L138)
  parses response content type and separately writes response headers.
- **Action:** Record a compatibility matrix for content type, metadata level,
  IEEE754 representation, charset, and OData version. Extract only genuinely
  equivalent header-parsing/formatting logic after that characterization.
- **Expected benefit, unmeasured:** Fewer divergent maintenance paths and clearer
  documentation of intentional differences.
- **Compatibility risk:** Sharing code must not silently force MVC negotiation
  rules onto minimal endpoints or mutate shared media-type configuration.
- **Acceptance:** Compare actual response headers and bodies for both entry points,
  explicit application headers, `$format`, and supported metadata/numeric forms;
  existing differences stay documented unless separately approved.

### C11 - Precompute Newtonsoft.Json projection property mappings

- **Kind / priority / effort:** Cleanup; P2 / M; no .NET 11 dependency.
- **Current evidence:** [Property mapper, lines 43-97](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData.NewtonsoftJson/JsonPropertyNameMapper.cs#L43-L97)
  searches EDM properties and reads CLR attributes per mapping call;
  [projection converter, lines 75-85](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData.NewtonsoftJson/JSelectExpandWrapperConverter.cs#L75-L85)
  serializes through the mapper provider.
- **Action:** Profile repeated projected entities, then evaluate an immutable
  name/ignore lookup owned by the mapper or model lifecycle. Preserve custom
  mapper providers; do not introduce a process-global property-name cache.
- **Expected benefit, unmeasured:** Less repeated model traversal/reflection in
  projection-heavy Newtonsoft.Json serialization.
- **Compatibility risk:** Models, inherited properties, annotations, and mapping
  policies differ. Preserve missing-property errors and `JsonIgnore`/`JsonProperty`
  precedence rather than imposing another serializer's naming rules.
- **Acceptance:** Equal projected payloads for renamed/ignored/inherited properties
  across two models using the same CLR type, custom providers, and parallel
  requests; justify retained cache memory against measured work avoided.

### C12 - Share resource-set sequencing while retaining both enumeration paths

- **Kind / priority / effort:** Cleanup; P2 / M; no .NET 11 dependency.
- **Current evidence:** [Resource-set serializer, lines 118-189](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Formatter/Serialization/ODataResourceSetSerializer.cs#L118-L189)
  has parallel synchronous-enumeration and asynchronous-enumeration implementations,
  including duplicated deferred next-link sequencing. Async enumeration already
  uses `WithCancellation`.
- **Action:** Share small setup/finalization helpers and contract tests where they
  reduce real duplication; retain separate streaming loops and the existing
  cancellation behavior instead of adapting everything through materialization.
- **Expected benefit, unmeasured:** Lower chance of future count/next-link/streaming
  fixes updating only one path.
- **Compatibility risk:** Next links deliberately appear after items for streaming
  compatibility. Over-abstraction can alter timing, enumerate twice, or allocate.
- **Acceptance:** Equal payload meaning for empty/nonempty/page-boundary feeds,
  exactly one enumeration, token delivery, enumerator disposal on failure, and
  unchanged next-link placement with `odata.streaming=true`.

### C13 - Consolidate provider-sensitive query contract cases

- **Kind / priority / effort:** Cleanup of validation infrastructure; P1 / M-L;
  not a new .NET 11 query feature.
- **Current evidence:** [Query composition, lines 360-465](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQueryOptions.cs#L360-L465)
  orders aggregation, compute parsing, filtering, search, counting, and stable
  ordering; [query settings, lines 88-122](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQuerySettings.cs#L88-L122)
  expose null-propagation, parameterization, and correlated-buffering choices.
- **Action:** Inventory existing coverage and extract a small reusable scenario
  corpus for controllers, direct options, and minimal query filters. Exercise
  supported relational-provider translation as well as LINQ-to-Objects before
  expression refactors or runtime upgrades.
- **Expected benefit, unmeasured:** More actionable compatibility evidence and less
  duplicated scenario setup. This is not a claim that existing coverage is absent.
- **Compatibility risk:** Test unification can hide entry-point differences;
  preserve their individual setup and expected policy.
- **Acceptance:** Include nested select/expand/filter, count plus paging, nullable
  keys, aggregation/compute, and joined application queries where supported.
  Assert translated execution, result shape, and query counts; no Join regression
  is established by this proposal.

## .NET 11 feature and compatibility catalog

### N01 - Establish .NET 11 consumption before considering retargeting

- **Kind / priority / effort:** .NET 11 compatibility; P1 / M.
- **Current evidence:** [Core target and references, lines 1-33](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Microsoft.AspNetCore.OData.csproj#L1-L33),
  [Newtonsoft.Json target/references, lines 1-35](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData.NewtonsoftJson/Microsoft.AspNetCore.OData.NewtonsoftJson.csproj#L1-L35),
  and [central versions, lines 3-30](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/Directory.Packages.props#L3-L30)
  establish the current framework/package boundary.
- **Action:** Propose a separate .NET 11 consumer matrix for both shipping packages
  and supported entry points, recording SDK, runtime, hosting OS/architecture,
  package graph, and framework-dependent versus other supported deployment modes.
  Check the MVC Newtonsoft.Json dependency deliberately, not by blanket upgrade.
- **Expected benefit, unmeasured:** Early, attributable compatibility feedback
  without gratuitous framework or dependency churn.
- **Compatibility risk:** New runtime/hosting/hardware requirements can affect
  deployments independently of library code. Retargeting can unnecessarily
  exclude existing consumers.
- **Acceptance:** Preserve a passing .NET 10 reference matrix and document .NET 11
  request/payload/API-baseline results before proposing assets or dependency changes.
  See platform references R1 and R2.

### N02 - Describe OData payloads in .NET 11 OpenAPI documents

- **Kind / priority / effort:** .NET 11 integration feature plus schema cleanup;
  P1 / L.
- **Current evidence:** [Runtime result wrapping, lines 145-177](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/ODataEndpointConventionBuilderExtensions.cs#L145-L177)
  wraps POCO results after execution and passes `IResult` through.
  [Result type, lines 25-48](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Results/ODataResult.cs#L25-L48)
  implements runtime result contracts.
  [Existing sample, lines 77-118](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/sample/ODataRoutingSample/OpenApi/ODataOpenApiMiddleware.cs#L77-L118)
  already serializes OpenAPI 2.0/3.0 documents.
- **Action:** Prototype opt-in endpoint-construction metadata/document transformation
  from the configured EDM and result shape. Distinguish the old sample's version
  choices from the framework generator's .NET 11 default of OpenAPI 3.2; allow
  explicit 3.1 for downstream tooling.
- **Expected benefit, unmeasured:** More faithful client-generation contracts.
- **Compatibility risk:** A static CLR schema cannot universally represent
  `$select`, `$expand`, `$apply`, or representation parameters. Runtime wrapper
  creation alone does not attach construction-time metadata.
- **Acceptance:** Compare generated 3.1/3.2 documents with real collection/entity,
  projected, paged/count, error, and IEEE754 payloads; retain explicit `IResult`
  behavior and application query policy. See example 3 and R3.

### N03 - Offer optional asynchronous request-model validation integration

- **Kind / priority / effort:** .NET 11 feature integration; P2 / M-L.
- **Current evidence:** [Query validator, lines 20-45](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/Validator/ODataQueryValidator.cs#L20-L45)
  validates query options synchronously; [query filter, lines 129-157](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQueryEndpointFilter.cs#L129-L157)
  invokes that validation before the handler.
- **Action:** Evaluate a .NET 11 application sample using opt-in
  `Microsoft.Extensions.Validation` async model validation alongside OData-bound
  request models. Explicitly separate model/business validation from OData query
  syntax, restrictions, and complexity validation.
- **Expected benefit, unmeasured:** Applications can await database/service-backed
  rules without blocking request threads.
- **Compatibility risk:** Existing MVC, Delta/PATCH, and minimal binding paths
  need not all participate identically. Do not validate omitted Delta properties
  as though they were full replacements, double-run validators, or replace the
  synchronous query-validator extension contract.
- **Acceptance:** Opt-in cases demonstrate ordering, scoped services, cancellation,
  async failure payloads, and omitted-versus-null PATCH behavior. Opt-out requests
  retain existing behavior and incur no remote validation. See R4.

### N04 - Characterize filters observing Minimal API binding failures

- **Kind / priority / effort:** .NET 11 compatibility and opt-in error integration;
  P1 / M.
- **Current evidence:** [Query-filter invocation, lines 64-106](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQueryEndpointFilter.cs#L64-L106)
  performs pre/post-handler work; [result wrapper, lines 150-173](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/ODataEndpointConventionBuilderExtensions.cs#L150-L173)
  conditionally wraps returned values.
- **Action:** Test the .NET 11 binding-failure filter behavior, then offer an
  application-selected OData error adapter only if desired. Separate the
  framework's changed filter invocation from opting into a new error-body policy.
- **Expected benefit, unmeasured:** More predictable malformed-parameter responses
  and an optional consistent application error format.
- **Compatibility risk:** A failed bind must not execute business handlers or be
  converted to success. Preserve application exception handling and development
  `ThrowOnBadRequest` policy; do not globally turn it off.
- **Acceptance:** Malformed route/query/body parameters retain failure status,
  handlers are not called, and filters do not compose a query over an error.
  Exercise development/production and both opt-in/opt-out adapter paths. See R5.

### N05 - Integrate diagnostics with native ASP.NET Core tracing

- **Kind / priority / effort:** .NET 11 observability integration; P2 / M.
- **Current evidence:** [Query execution seam, lines 242-250](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQueryEndpointFilter.cs#L242-L250)
  composes options; [result writing, lines 120-132](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Results/ODataResult.cs#L120-L132)
  provides a separate serialization boundary.
- **Action:** Document consumption of the native `Microsoft.AspNetCore` activity
  source first. Evaluate optional OData child activities for composition and
  serialization, distinguishing expression construction from provider execution.
  Avoid creating another HTTP server span.
- **Expected benefit, unmeasured:** Better attribution of request costs and failures
  with less duplicated instrumentation.
- **Compatibility risk:** Payload/query text and high-cardinality values do not
  belong in default tags. Exporters, sampling, and diagnostic policy remain
  application-owned; adding spans can add overhead.
- **Acceptance:** One server span per request, correct child relationships under
  supported hosting/batch flows, no default raw query or entity values, and
  documented measured overhead with and without listeners. See R6.

### N06 - Demonstrate application-owned dynamic output-cache policy selection

- **Kind / priority / effort:** .NET 11 opt-in application integration; P3 / L.
- **Current evidence:** [Count and ordering composition, lines 415-465](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Query/ODataQueryOptions.cs#L415-L465)
  and [result content/version handling, lines 106-138](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Results/ODataResult.cs#L106-L138)
  identify response-shaping inputs an application must consider.
- **Action:** Build a separate opt-in sample using .NET 11
  `IOutputCachePolicyProvider` to select named policies dynamically. It selects
  policies, not a replacement output-cache storage provider. Start with a
  narrowly scoped public GET endpoint and an application-owned invalidation rule.
- **Expected benefit, unmeasured:** Reuse explicitly cacheable representations and
  adapt policy selection without embedding application policy in OData.
- **Compatibility risk:** Model, tenant, authorization, query text, content
  negotiation, and version can change results. Cache isolation/invalidation
  concerns here are design hypotheses, not a demonstrated existing defect.
  Do not cache writes, batch, or authenticated output by default.
- **Acceptance:** Approved vary/exclusion matrix, no cross-policy/model/tenant
  reuse, correct invalidation and paging/count responses, and unchanged uncached
  behavior when not registered. See example 4 and R7.

### N07 - Evaluate Runtime Async only in an isolated supported configuration

- **Kind / priority / effort:** .NET 11 experimental adoption evaluation; P3 / M.
- **Current evidence:** [Async resource-set enumeration, lines 156-189](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Formatter/Serialization/ODataResourceSetSerializer.cs#L156-L189)
  and [batch response async cleanup, lines 40-63](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Batch/ODataBatchResponseItem.cs#L40-L63)
  offer concrete suspension/cancellation/disposal workloads.
- **Action:** Compare ordinary compilation and an explicitly enabled Runtime
  Async configuration in a separate `net11.0` experiment after N01. Retain the
  ordinary build; do not enable it globally in shared properties or samples.
- **Expected benefit, unmeasured:** Potential diagnostic, code-size, or throughput
  improvements; none is assumed from the platform feature alone.
- **Compatibility risk:** Runtime Async has WebAssembly limitations; a successful
  server workload does not establish support for all runtimes, deployment modes,
  dependent libraries, or debugging/profiling tools.
- **Acceptance:** Declare the supported runtime/architecture/deployment matrix,
  verify exception/cancellation/cleanup equivalence and diagnostics, and publish
  reproducible measurements before considering any production adoption. See R2/R8.

### N08 - Define a limited trimming/dynamic-code support boundary

- **Kind / priority / effort:** .NET 11 compatibility investigation, not a promise
  of new universal NativeAOT support; P3 / L.
- **Current evidence:** [Property accessor construction, lines 93-123](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Common/PropertyHelper.cs#L93-L123)
  closes generic methods/types and creates delegates; [collection construction,
  lines 133-182](https://github.com/OData/AspNetCoreOData/blob/133a80c2e012eb5d7c66e028da691617ea6a7b85/src/Microsoft.AspNetCore.OData/Formatter/Deserialization/CollectionDeserializationHelper.cs#L133-L182)
  uses runtime generic construction and reflection.
- **Action:** Propose a small explicit-EDM, known-model Minimal API consumer for
  future trimming diagnostics. Trace warnings through this library and package
  dependencies; evaluate narrowly scoped annotations, explicit registrations,
  or generated accessors only where the trace supports them.
- **Expected benefit, unmeasured:** An honest documented supported subset and
  actionable diagnostics rather than blanket compatibility claims.
- **Compatibility risk:** Preserving one reflected member does not make arbitrary
  models, MVC, Newtonsoft.Json, providers, or dependent packages AOT-compatible.
  Do not silence warnings globally or require generation for existing users.
- **Acceptance:** Document tested subset, warnings and blockers, functional
  serialization/binding results, dependency constraints, and deployment mode
  before claiming any trimming or NativeAOT support. No publish was run here.
  See R9.

## Four detailed current/proposed examples

### Example 1 - A client disconnects during response copying (C01)

**Current:** The batch copy checks once before starting. If the destination
blocks and the request is aborted later, the copy invocation itself has no token.
The formatter's copy and flush have the same tokenless boundary.
Evidence is the two pinned C01 source ranges.

**Proposed in-context batch invocation:**

```csharp
await context.Response.Body.CopyToAsync(
    stream, context.RequestAborted).ConfigureAwait(false);
```

**Proposed replacement of the existing formatter helper:**

```csharp
private static async Task CopyStreamAsync(Stream source, HttpResponse response)
{
    CancellationToken cancellationToken = response.HttpContext.RequestAborted;

    if (source != null)
    {
        await source.CopyToAsync(
            response.Body, cancellationToken).ConfigureAwait(false);
    }

    await response.Body.FlushAsync(cancellationToken).ConfigureAwait(false);
}
```

This is a proposal fragment in the existing class, requiring
`System.Threading` for `CancellationToken`, not a new public API or compiled
sample. The helper still flushes when source is null unless cancellation
interrupts it. The batch invocation alone does not establish outer-token
propagation or cleanup after a failed copy.

**Observable gate:** A test destination signals that its first write has begun;
abort the request at that point. Assert cancellation/token delivery, stream
ownership, and no success-shaped replacement response. Repeat without aborting
and compare response bytes. No performance number is predicted.

### Example 2 - Cancellation is not malformed query syntax (C02)

**Current:** `ParseAsync` creates a leave-open UTF-8 reader, reads without a
request token, and catches everything as `CannotParseQueryRequestPayload`.
The pinned C02 source is the complete relevant read/error boundary.

**Proposed in-context changes, not a new parser contract:**

```csharp
return await reader.ReadToEndAsync(request.HttpContext.RequestAborted)
    .ConfigureAwait(false);
```

Before the existing general `catch`, evaluate a cancellation-preserving branch:

```csharp
catch (OperationCanceledException)
    when (request.HttpContext.RequestAborted.IsCancellationRequested)
{
    throw;
}
```

These fragments require `System` for the exception type if not already imported.
They retain the existing translation for a non-request-cancellation failure;
they do not authorize altering content-type recognition, encoding, query limits,
or percent-decoding.

**Observable gate:** For `/$query` with a slow reader, abort after reading starts
and confirm cancellation escapes rather than the generic parse error. A separate
stream that throws an ordinary I/O error must still produce the established
OData exception. Verify valid text is unchanged and the request body stays open.

### Example 3 - An EDM collection is not simply a CLR array (N02)

**Current:** `WithODataResult` creates the wrapper only after execution.
The construction-time description of a CLR product collection does not, by
that fact alone, describe an OData envelope. This is an integration opportunity,
not an observed generated-document failure. See the pinned N02 sources.

For a complete-entity product collection, a representative payload is:

```json
{
  "@odata.context": "https://localhost/odata/$metadata#Products",
  "value": [
    { "Id": 1, "Name": "Tea" }
  ]
}
```

**Proposed application-side bridge:** This complete helper describes that limited
shape using existing endpoint metadata APIs. Pass an already configured OData
product endpoint to `DescribeProducts`; it does not register services or change
serialization.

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

This example has not been compiled. Explicit property names prevent ordinary
application JSON naming policy from renaming these documentation properties.
It is not a schema for projections, `$apply`, arbitrary numeric representations,
count/paging annotations, or all OData versions.

**Proposed library direction:** Generate appropriate endpoint metadata from the
configured EDM and declared result shape during endpoint construction, not by
expecting a runtime-created wrapper to be discovered automatically.
Keep .NET 11's OpenAPI 3.2 default available, with explicit 3.1 selection for
incompatible tooling; do not silently change the older sample's output contract.

**Observable gate:** Compare real HTTP payloads against generated 3.1 and 3.2
documents for the declared scope, then add projection/paging/error coverage
before widening claims. Explicit `IResult` values remain unwrapped.

### Example 4 - Dynamic cache policy is an application decision (N06)

**Current:** Query composition can change count, order, and paging, while
serialization depends on representation/version settings. The pinned N06
sources establish these inputs; they do not prove an existing output-cache
configuration is faulty or that OData provides one.

**Proposed scenario:** An application explicitly selects a named public-catalog
GET policy through `IOutputCachePolicyProvider`. The provider can resolve policy
configuration dynamically, but policy selection alone does not supply a complete
cache key or invalidation strategy.

| Request difference | Proposed application rule to validate |
| --- | --- |
| `$select=Id` versus `$select=Id,Name` | Different representations must not share an entry. |
| `$count=true` or a different page/skip token | Preserve the corresponding annotations and next links. |
| Metadata level, IEEE754 parameter, or OData version | Vary or exclude when these change the response. |
| Different route model, service root, or tenant | Isolate entries or exclude caching. |
| Authorization-dependent response | Exclude initially; require an explicit reviewed policy before widening scope. |
| Entity update after a cached read | Invalidate under the application's data/version policy. |
| POST, PATCH, batch, or an endpoint without opt-in | Do not enroll it through this sample. |

These are proposed acceptance cases, not a complete list of cache dimensions.
Do not normalize OData query strings for cache reuse without proving semantic
equivalence. Use the same requests against uncached execution as the reference;
demonstrate invalidation and isolation before reporting any hit-rate or latency
benefit.

## Decision sequence and future verification

1. Agree on behavior boundaries and select individual proposals; this draft
   authorizes none of them.
2. Start with C01/C02 cancellation characterization, C05-C07 state/lifetime
   characterization, and N01 consumption compatibility. These have concrete
   boundaries without requiring a new broad platform integration.
3. Use C13's provider scenarios when changing expression construction or testing
   .NET 11 consumption. In-memory success alone cannot establish relational
   translation, query counts, or absence of client evaluation.
4. Prototype N02 independently of retargeting decisions. Keep N03-N08 opt-in
   integrations or bounded investigations with application policy left intact.
5. Before any performance claim, compare pinned before/after revisions with the
   same Release configuration, SDK/runtime, hardware, provider/data, input sizes,
   concurrency, and settings. Report startup separately from warm requests,
   latency/throughput and allocated bytes, variability, and regressions. Reflection
   caching, pooling, Runtime Async, or shorter code is not itself a measurement.
6. Map approved behavioral changes to existing/focused component and HTTP tests,
   including alternate entry points, custom services/overrides, cancellation,
   disposal, errors after response start, and unchanged default policy.

## Official platform references

Platform descriptions below are separate from repository evidence. Consult the
versioned documentation when implementing; API availability in .NET 11 does not
make it usable in the current `net10.0` library asset.

- **R1 - ASP.NET Core in .NET 11:**
  <https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-11?view=aspnetcore-11.0>
- **R2 - .NET 11 runtime, including hardware requirements and Runtime Async:**
  <https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime>
- **R3 - OpenAPI 3.2 default and explicit earlier-version selection:**
  <https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-11?view=aspnetcore-11.0#openapi-32-by-default>
- **R4 - Async validation for Minimal APIs:**
  <https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-11?view=aspnetcore-11.0#async-validation-for-minimal-apis>
- **R5 - Endpoint filters observing parameter-binding failures:**
  <https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-11?view=aspnetcore-11.0#endpoint-filters-observe-parameter-binding-failures>
- **R6 - Native ASP.NET Core OpenTelemetry tracing:**
  <https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-11?view=aspnetcore-11.0#native-opentelemetry-tracing-for-aspnet-core>
- **R7 - Dynamic output-cache policy selection:**
  <https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-11?view=aspnetcore-11.0#ioutputcachepolicyprovider-interface>
- **R8 - Runtime Async execution model and limitations:**
  <https://learn.microsoft.com/en-us/dotnet/csharp/asynchronous-programming/runtime-async>
- **R9 - ASP.NET Core NativeAOT support boundaries:**
  <https://learn.microsoft.com/en-us/aspnet/core/fundamentals/native-aot?view=aspnetcore-11.0>

## Work performed for this draft

Read applicable instructions, inspected the pinned worktree source and official
platform references, and authored this document only. No product/test files,
dependency versions, public API baselines, or build settings were changed.
No builds, tests, or benchmarks were performed. Publication of this discussion
PR changes Markdown only. Source inspection is not execution evidence. A subsequent
implementation PR needs its own approval, verification, and merge decision;
this discussion-only draft is **NOT TO MERGE**.
