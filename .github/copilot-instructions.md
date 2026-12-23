# Copilot instructions for ASP.NET Core OData

These instructions guide GitHub Copilot code review and code generation in
`OData/AspNetCoreOData`. They complement `README.md`, `.github/PULL_REQUEST_TEMPLATE.md`,
`tool/build.props`, project settings, and applicable analyzer/formatting configuration.

## Repository overview

ASP.NET Core OData integrates OData with ASP.NET Core. The shipping projects are:

- `src/Microsoft.AspNetCore.OData`: routing, model binding, query validation/composition,
  serialization/deserialization, results, dependency injection, and batch handling.
- `src/Microsoft.AspNetCore.OData.NewtonsoftJson`: Newtonsoft.Json integration.

On `dev-10.x`, both shipping projects target `net10.0`. This line consumes ODataLib 9.x and
ModelBuilder 3.x as package dependencies, not source projects. Check `Directory.Packages.props` for
versions and compatibility ranges; do not assume AspNetCoreOData and ODataLib major versions match.
Confirm the target branch and each affected project's frameworks before proposing APIs or upgrades.

## What to focus on in code review

Confirm the problem, root cause, previous behavior, intended behavior, scope, and user-visible
impact against the implementation and tests, not just the PR description. Compare the base and
proposed implementations; inspect intermediate revisions when they explain a changed assumption.

Trace the affected request through route matching, model binding, query parsing/validation,
query composition, provider execution, materialization, serialization, and the HTTP response,
as applicable. Inspect callers, overrides, interfaces, shared helpers, and alternate entry points.
Check where models, restrictions, options, cancellation, and request state are propagated.
Ask which previously valid scenario could now fail, and which invalid scenario could now succeed.

Prioritize high-confidence findings in these areas:

- **Correctness**: incorrect logic, null/default assumptions, ordering dependencies, swallowed
  exceptions, partial mutation, and state/configuration changes that escape their intended scope.
- **Public API**: check public/protected changes against `PublicAPI.Shipped.txt` and
  `PublicAPI.Unshipped.txt` in the affected project directory. Preserve shipped source, binary,
  inheritance, and extensibility contracts; do not edit shipped entries to conceal a breaking change.
- **Behavioral compatibility**: check route selection, model binding, query defaults, validation,
  exception contracts, HTTP status, headers, payload shape, and wire compatibility. An unchanged
  method signature does not prove compatibility. Preserve compatible defaults and let consuming
  applications own application-specific policy.
- **Routing and binding**: distinguish conventional, attribute, and supported minimal-API paths.
  Check multiple route prefixes/models, key-as-segment versus parenthesized keys, aliases, casts,
  navigation, functions/actions, and model-bound parameter types where affected.
- **Query semantics**: check `[EnableQuery]`, direct `ODataQueryOptions` use, and minimal-API query
  handling where relevant. Check validation before execution and propagation through nested
  `$select`, `$expand`, `$filter`, `$orderby`, `$apply`, `$compute`, `$count`, and `$search`.
  Cover EDM base/derived, open/complex types, collections, and navigation, not just isolated options.
- **Provider behavior**: distinguish `IQueryable` expression construction from execution.
  Check provider translation, deferred execution, multiple enumeration, null semantics, and
  unexpected client-side evaluation. In-memory success does not prove EF/relational translation.
- **Paging and output**: preserve configured page sizes, stable ordering, counts, next links,
  skip tokens, preferences, and projection. Verify relevant content negotiation, metadata levels,
  request deserialization, and response serialization across affected formatter integrations.
- **Batch and delta**: check subrequest scopes, dependency/order handling, changeset behavior,
  partial failures, and delta property tracking where affected. Do not promise transactions or
  rollback that the hosting application/provider does not implement.
- **Security and limits**: treat query text, paths, headers, and bodies as untrusted. Check
  validation/restriction bypasses, depth/node/count limits, recursive EDM structures, large batch
  bodies, expensive expressions, memory amplification, and sensitive error details. Distinguish
  library protections from application authorization, query policy, and server request limits.

## Performance and allocations

- Classify work as hot path (per request/item/node), cold path (startup/model/route building), or
  both. Identify work moved into frequently executed loops or repeated provider queries.
- Check allocation size, frequency, and lifetime: strings, temporary collections, LINQ/enumerators,
  closures, boxing, expression trees, copies, reflection, and retained buffers or object graphs.
  Distinguish startup/model caching from per-request costs.
- Check repeated parsing/model traversal, collection scans, locks/contention, recursion, and
  quadratic or worse growth. Estimate complexity where meaningful.
- Reuse existing span/memory and pooling patterns when they safely remove meaningful work. Check
  ownership and buffer return on failure. Caches need bounds, correct lifetimes, model/options-aware
  keys, concurrency safety, and invalidation; never cache request-specific values globally.
- Support performance concerns with a concrete repeated path, complexity argument, or measurement.
  Do not suggest micro-optimizations without impact or invent benchmark results.
- For a PR presented as a performance improvement, require reproducible before/after benchmark
  evidence. Reuse an existing suitable harness or add a focused benchmark when none covers the
  operation. `sample/BenchmarkServer` is a service workload, not proof of measured improvement.
- Compare the base and proposed implementations using the same Release configuration, runtime,
  hardware, inputs, and settings. Record revisions, command/workload, environment, timings,
  variability, and allocated bytes per operation where relevant. Include representative input
  sizes and affected sync/async paths; keep correctness and input validation equivalent.
- Separate startup, request processing, and database/network costs. For HTTP measurements, record
  concurrency and provider/data setup; for focused benchmarks, exclude unrelated setup/I/O.
  Explain throughput/allocation tradeoffs and regressions. If results are missing or inconclusive,
  leave the claim unverified. Do not require benchmarks for unrelated formatting or routine fixes.

## Async, state, and failure behavior

- Where sync and async paths exist, trace both for equivalent results, validation, exceptions,
  cancellation, and disposal. Do not invent async APIs for sync-only query parsing/validation.
- Propagate request cancellation to downstream operations that accept it. Avoid `.Result`,
  `.Wait()`, and blocking I/O in async request paths. Check response-started behavior when failure
  or cancellation occurs during streaming; do not attempt a second incompatible response.
- Analyze null, empty, malformed, partially valid, duplicate, unsupported, boundary, very large,
  and deeply nested inputs. Check exceptions from query providers, serializers, callbacks, and I/O;
  determine whether failure type, timing, HTTP status, or observable output changes.
- On success, failure, and cancellation, release owned resources and registrations, return pooled
  buffers, and preserve host/caller ownership. Dispose request/response streams only according to
  the existing contract; a stream received from `HttpContext` is not automatically library-owned.
- Check partial mutations/output, cleanup, and retry/re-execution using the same instance where
  supported. A successful request with a fresh instance does not prove recovery on reuse.
- Inspect shared/static state, reused filter attributes, mutable options/caches, and lazy
  initialization. Check route/request service scopes and disposal; do not capture scoped services,
  `HttpContext`, models from another route, or request-specific state in long-lived objects.
- Assess concurrency against supported contracts, not an assumption that all objects are thread-safe.
  Establish whether validation can be bypassed, a path can repeat, or state can leak between requests.

## Coding conventions to enforce

Apply these rules to new or changed code, not as a reason to rewrite unrelated files. Follow
applicable project configuration first; where it leaves a choice, use these conventions and the
surrounding file's established style. Do not assume ODataLib's configuration files exist here.

### C# types, naming, and layout

- **Explicit types in `src/`**: do not introduce `var`, including in `foreach`, `using`, and `out`
  declarations. Use the actual type even when the initializer is obvious. Avoid anonymous types
  that force `var`; use an appropriate existing or named type when needed. This does not ban `var`
  in tests/samples or require changing untouched declarations.
- **Formatting**: preserve encoding and line endings, use consistent four-space C# indentation,
  braces on their own lines, and braces around new control-flow bodies, following project rules.
  Remove trailing whitespace and unused imports without reformatting unrelated code.
- **Namespaces and imports**: follow the project's namespace structure, import placement, and
  qualification style. Existing product files use file-scoped namespaces; do not convert them
  to ODataLib's block-scoped style or introduce global imports as part of an unrelated fix.
- **Naming**: use descriptive names, PascalCase for types/methods/properties, and camelCase for
  parameters/locals. Preserve existing field and `this.` conventions. Use `Async` for new
  task-returning asynchronous methods, consistent with inherited/public contracts.
- **Readable expressions**: avoid nested conditional expressions and hidden side effects. Use named
  constants for meaningful repeated limits/flags, not helpers that hide an obvious expression.
- **Scope and mutability**: use the narrowest necessary accessibility and local scope. Prefer
  `readonly` fields for references that do not change; this does not make their values immutable.
  Do not add setters, virtual members, or public types without need.

### Async and framework APIs

- **`ConfigureAwait(false)`**: inspect each added/changed `Task`/`ValueTask` await in reusable
  product (`src/`) library code, including cleanup. Require `await operation.ConfigureAwait(false)`;
  do not require it in tests/samples. Follow any applicable analyzer settings, but do not assume
  ODataLib's CA2007 severity applies in this repository.
- **Async implementation**: avoid `async void` except where an existing event contract requires it.
  Do not use fire-and-forget work or `Task.Run` to disguise synchronous library I/O. Observe failures
  and preserve cancellation. Do not await a `ValueTask` more than once or add unnecessary `AsTask()`.
- **Culture**: use explicit comparisons for protocol identifiers, with ordinal case sensitivity
  chosen by the OData contract. Use invariant formatting/parsing for wire values; preserve existing
  localization for user-visible resource messages. Do not change semantics just to select an overload.
- **Framework/dependency support**: use APIs available on all target frameworks of the changed
  project. Preserve this line's ODataLib 9.x/ModelBuilder 3.x compatibility and existing
  `System.DateOnly`/`System.TimeOnly` mappings across binding, query expressions, and serialization.
  Do not reintroduce the removed `Microsoft.OData.Edm.Date`/`TimeOfDay` structs from older branches.
  Update package versions in `Directory.Packages.props`, using existing central properties/ranges
  rather than unrelated per-project overrides.
- **ASP.NET Core integration**: use existing DI registration, options, logging, model binding, and
  result/formatter patterns. Do not create ad hoc root service providers to resolve application
  services; preserve intentional route-component providers. Do not use static request state or
  bypass configured validators/services to make a local path succeed.

### Validation, errors, and data handling

- **Argument checks**: use existing `Error`/validation helpers where appropriate and preserve
  exception types and parameter names. Use `nameof`; do not replace public input validation with
  `Debug.Assert`.
- **Exception handling**: do not swallow failures, return success-shaped defaults, or use exceptions
  for ordinary parsing control flow. Catch only failures handled or translated correctly. Use
  `throw;` when rethrowing the current exception. Preserve cancellation and established HTTP error
  translation rather than turning validation failures into 500s or cancellation into success.
- **Resources**: use the affected project's `Properties/SRResources.resx` and existing `Error`
  helpers. Keep resource placeholders and contractual messages accurate; do not hand-edit generated
  designers or expose sensitive input in errors/logs.
- **Nulls and casts**: follow project settings and contracts. Do not hide nulls with `!`, replace
  required validation with `?.`, or add unchecked casts just to silence the compiler.
- **Collections and expressions**: preserve comparer, ordering, and duplicate semantics. Avoid
  repeated enumeration and accidental materialization of deferred/streamed results. Check that
  new expression nodes remain translatable by supported query providers.
- **Encoding and bounds**: reuse URI/header/JSON helpers. Do not decode input twice or concatenate
  unescaped protocol values. Validate offsets, lengths, and arithmetic before indexing or allocating.
- **Resource ownership**: use `using`/`await using` or `finally` for owned resources. Preserve
  leave-open and DI scope disposal contracts. Keep spans within valid lifetimes and do not read
  buffers after returning them to a pool.

### Maintainability and change hygiene

- **Reuse and complexity**: look for existing helpers, validators, and matching entry points before
  adding logic. Avoid duplicated fixes, unnecessary abstractions, unrelated refactoring, and hidden
  side effects. Comment non-obvious invariants, not the obvious actions.
- **Documentation**: keep XML comments, parameter/return/exception descriptions, and `cref` references
  accurate. Update affected examples when route/configuration or observable behavior changes.
- **Generated files**: change the owning template/generator when applicable, not just its output.
  Preserve existing copyright/license headers.
- **New-file copyright**: every new C# file, including tests, must start with this repository's
  header before imports/namespaces. Replace `EnableQueryAttribute.cs` with the actual file name,
  updating it on rename. Use equivalent existing headers/comment syntax for other source formats.
  Ensure generators emit the header; do not replace this .NET Foundation header with ODataLib's
  Microsoft copyright header.

  ```csharp
  //-----------------------------------------------------------------------------
  // <copyright file="EnableQueryAttribute.cs" company=".NET Foundation">
  //      Copyright (c) .NET Foundation and Contributors. All rights reserved.
  //      See License.txt in the project root for license information.
  // </copyright>
  //------------------------------------------------------------------------------
  ```

- **Diagnostics**: fix newly introduced build/analyzer warnings. Do not disable checks, weaken tests,
  or change global build settings merely to make a local change pass. Necessary suppressions must
  be narrow and explain why the diagnostic does not apply.
- **Performance claims**: follow the benchmark-evidence requirements above. A span, cache, pool,
  `ValueTask`, or shorter implementation is not itself proof of a performance improvement.

## Tests

Every changed behavior needs existing or added coverage, even when the PR changes no test files.
Use xUnit and existing repository fixtures:

- `test/Microsoft.AspNetCore.OData.Tests`: component/query/routing/formatter tests.
- `test/Microsoft.AspNetCore.OData.E2E.Tests`: full-request tests.
- `test/Microsoft.AspNetCore.OData.NewtonsoftJson.Tests`: Newtonsoft.Json-specific tests.
- `test/Microsoft.AspNetCore.OData.TestCommon`: shared fixtures/helpers.

Keep tests near related cases and match project namespaces/naming. Use existing or added tests at
the levels needed to prove the behavior; add another level when it protects a distinct failure,
not merely to satisfy a list. A Core parser test alone does not prove this repository's HTTP flow.

- **Real requests**: use existing `WebApiTestBase`/host fixtures and configured controllers or
  supported minimal endpoints. Exercise actual routing, binding, validation, query execution,
  formatters, and responses as relevant. Check status and meaningful body/header values, projected
  properties, counts, errors, and next links; status alone is not proof of correct query behavior.
- **Meaningful regressions**: ask whether the test fails with the original bug or a wrong fix.
  Do not reimplement the fix in setup. Public-path/HTTP tests must not bypass the relevant pipeline
  with pre-populated internal state, mocks, or unrelated options. Internal-state setup is valid
  in focused unit tests when it does not bypass the behavior under test.
- **Host/provider differences**: cover supported entry points and formatter/provider combinations
  affected by the change. Use a suitable relational-provider test for translation-sensitive fixes;
  do not claim in-memory EF or LINQ-to-Objects proves SQL translation.
- **Paging/batch/state**: follow next links and check subsequent pages where affected. Check batch
  failures and valid requests after invalid ones. Use the same instance when supported reuse is
  the behavior at risk, rather than proving recovery only with fresh objects.

### Applicable coverage checklist

Map changed behaviors to tests. Determine whether each relevant scenario is covered, missing, or
not applicable, with a reason; report concrete gaps rather than demand every possible combination.

- Primary success path and original regression, including the minimal failing HTTP request.
- Sync/async success and failure, cancellation, and disposal when both paths exist; shared test
  infrastructure that proves both is sufficient.
- Null/empty, malformed/partially valid, duplicate, unsupported, and invalid combinations.
- Values below/at/above relevant limits, very large input, nesting, deep nesting, and stable
  rejection at configured depth/node/size limits.
- Base/derived and open/complex types, collections, navigation, and combined/nested query options.
- Route-specific/global/per-action settings and validator propagation where affected.
- Downstream/provider failures, exception/HTTP error contracts, partial state/output, cleanup,
  supported retry/re-execution, and cross-request isolation.
- Compatibility with previously valid routes/inputs, defaults, payloads, and alternate entry points.
- Relevant denial-of-service, hot-path, and allocation regression coverage.

## Library version bumps and API baselines

- For a PR that bumps this repository's own library version, inspect `PublicAPI.Unshipped.txt`
  in every released project directory, not only API files changed in the PR. Each file must be
  empty of pending API entries after every version bump, including preview/RC bumps and the
  final release.
- If an Unshipped file contains pending entries, move them into that project's
  `PublicAPI.Shipped.txt` as the shipped baseline for the new release version. Preserve the existing
  analyzer-compatible format, required directives, and previously shipped APIs. Do not delete
  pending entries merely to empty the file or move entries between projects.
- **Same-major releases**: when shipping pending APIs, the target minor version must be higher
  than the last stable release on that release line, with build/patch `0`; for example,
  `10.0.1` becomes `10.1.0`. A patch-only release must not ship new APIs.
- **Major releases**: an explicitly approved major-version increase satisfies the new-API version
  requirement; the minor version may reset to `0` (for example, `10.0.1` becomes `11.0.0`).
  Do not demand an additional minor increase or suggest a major release without approval.
- **Preview/RC releases**: for a release introducing APIs, compare the selected numeric version
  with the previous stable release, not merely the previous commit or preview. Once a valid
  minor/major target is selected,
  `10.0.0-preview.4` can become `10.0.0-preview.5`, `10.0.0-rc.1`, then `10.0.0` without another
  minor increase. Move any newly pending API entries to Shipped on each bump; keep build/patch `0`.
  If the release baseline or target cannot be established, ask for clarification rather than guess.
- In `tool/builder.versions.settings.targets`, check `VersionMajor`, `VersionMinor`,
  `VersionBuild`, and `VersionRelease` against the approved target. The build/patch reset concerns
  `VersionBuild`, not the date-based `VersionRevision` or preview sequence.
  Check that the resulting package version and shipped API baseline describe the same release.
- If there are no pending APIs, this rule does not require a minor bump. Dependency-only updates
  in `Directory.Packages.props` do not trigger this repository's API-shipping step. Moving entries
  to Shipped does not authorize breaking changes; follow compatibility rules and the approved plan.

## Pull request expectations and review style

- Keep changes focused and explain the issue, observable behavior, and relevant coverage.
  Follow `.github/PULL_REQUEST_TEMPLATE.md` for repository-specific CI notes.
- During code review, report findings only; do not edit files, apply fixes, commit, or push.
- Raise high-confidence issues, including violations of the explicit conventions above on changed
  code. Do not invent subjective style rules or duplicate existing analyzer/CI comments.
- Ground findings in reachable code, contracts, or tests. Distinguish verified facts from inferred
  risks and unknowns. Report issues introduced or worsened by the PR, not unrelated baseline bugs.
- Use simple, concise comments at the relevant changed line: explain the affected scenario,
  concrete impact, severity, and a suggested fix/test. Distinguish defects from missing coverage.
- Never claim tests, builds, reverse-fix checks, or benchmarks ran without execution evidence.
  Separate inspection from observed results, new failures from baseline failures, and ODataLib
  behavior from verified ASP.NET Core routing/query/formatter behavior.
