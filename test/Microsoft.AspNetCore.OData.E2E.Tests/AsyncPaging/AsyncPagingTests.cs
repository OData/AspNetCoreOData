//-----------------------------------------------------------------------------
// <copyright file="AsyncPagingTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
//------------------------------------------------------------------------------

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OData.Batch;
using Microsoft.AspNetCore.OData.TestCommon;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Microsoft.AspNetCore.OData.E2E.Tests.AsyncPaging;

public class AsyncPagingTests : WebApiTestBase<AsyncPagingTests>
{
    public AsyncPagingTests(WebApiTestFixture<AsyncPagingTests> fixture) : base(fixture) { }

    protected static void UpdateConfigureServices(IServiceCollection services)
    {
        var builder = new ODataConventionModelBuilder();
        builder.Namespace = "NS";
        foreach (string name in new[] { "Rows", "PrefetchRows", "LargePrefetchRows", "IgnoredTopRows", "AppendedRows", "ProjectedRows", "LegacyProjectedRows", "PrefetchStreamRows", "BorrowedStreamRows", "SnapshotStreamRows", "TypedRows", "ObjectRows", "AsyncOnlyRows", "MemoryRows", "LegacyRows", "FalseRows", "SyncRows", "NoPageRows", "StreamRows", "ActionStreamRows", "FilteredStreamRows", "OwnedStreamRows", "QueryableStreamRows", "ComposedRows", "BufferedRows", "OwnedRows", "PageRows" })
        {
            builder.EntitySet<AsyncPagingRow>(name);
        }

        builder.EntitySet<AsyncPagingOrder>("Orders");
        builder.EntityType<AsyncPagingRow>().Collection.Function("Ids").ReturnsCollection<int>();
        builder.EntitySet<ModelPagedRow>("ModelRows");
        builder.EntitySet<AutoExpandedPagingRow>("AutoExpandedStreamRows");
        builder.EntitySet<AutoSelectedPagingRow>("AutoSelectedStreamRows");
        IEdmModel model = builder.GetEdmModel();
        model.SetAnnotationValue(model.SchemaElements.OfType<IEdmEntityType>().Single(type => type.Name == nameof(ModelPagedRow)), new Microsoft.OData.ModelBuilder.Config.ModelBoundQuerySettings { PageSize = 3 });
        var autoSelectSettings = new Microsoft.OData.ModelBuilder.Config.ModelBoundQuerySettings();
        autoSelectSettings.SelectConfigurations[nameof(AutoSelectedPagingRow.Name)] = SelectExpandType.Automatic;
        model.SetAnnotationValue(model.SchemaElements.OfType<IEdmEntityType>().Single(type => type.Name == nameof(AutoSelectedPagingRow)), autoSelectSettings);
        services.AddSingleton<AsyncPagingStore>();
        services.AddHttpContextAccessor();
        services.AddSingleton<AsyncPagingCommandInterceptor>();
        services.AddSingleton(_ =>
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();
            return connection;
        });
        services.AddDbContext<AsyncPagingContext>((provider, options) => options.UseSqlite(provider.GetRequiredService<SqliteConnection>()).AddInterceptors(provider.GetRequiredService<AsyncPagingCommandInterceptor>()));
        services.ConfigureControllers(typeof(AsyncPagingController), typeof(AsyncPagingDiagnosticsController));
        services.AddControllers().AddOData(options => options.EnableQueryFeatures().AddRouteComponents("async", model, new DefaultODataBatchHandler()));
    }

    protected static void UpdateConfigure(IApplicationBuilder app)
    {
        using (var scope = app.ApplicationServices.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AsyncPagingContext>();
            context.Database.EnsureCreated();
            context.Rows.AddRange(Enumerable.Range(1, 5).Select(i => new AsyncPagingRow
            {
                Id = i,
                Name = "Row" + i,
                Orders = Enumerable.Range(1, 3).Select(j => new AsyncPagingOrder { Id = i * 10 + j }).ToList()
            }));
            context.SaveChanges();
        }

        app.UseODataBatching();
        app.UseRouting();
        app.UseEndpoints(endpoints => endpoints.MapControllers());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task EffectiveTopAvoidsOversizedPrefetchAllocation(int top)
    {
        using var client = CreateClient();
        using var buffers = new PagingBufferListener();
        using var response = await client.GetAsync($"async/LargePrefetchRows?$top={top}&requireAsync=true&tag={Guid.NewGuid()}");
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var body = JObject.Parse(text);
        Assert.Equal(Enumerable.Range(1, top), body["value"].Select(row => (int)row["Id"]));
        Assert.Null(body["@odata.nextLink"]);
        Assert.Equal(0, Volatile.Read(ref buffers.Rents));
    }

    [Theory]
    [InlineData("IgnoredTopRows", 0, 1)]
    [InlineData("IgnoredTopRows", 1, 1)]
    [InlineData("AppendedRows", 0, 2)]
    [InlineData("AppendedRows", 1, 1)]
    public async Task PrefetchAllocationLimitDoesNotOverrideCustomComposition(string endpoint, int top, int first)
    {
        using var client = CreateClient();
        using var buffers = new PagingBufferListener();
        using var response = await client.GetAsync($"async/{endpoint}?$top={top}&requireAsync=true&tag={Guid.NewGuid()}");
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var body = JObject.Parse(text);
        Assert.Equal(new[] { first, first + 1 }, body["value"].Select(row => (int)row["Id"]));
        Assert.Equal(endpoint == "IgnoredTopRows" ? 1 : 0, Volatile.Read(ref buffers.Rents));
    }

    [Theory]
    [InlineData("ProjectedRows")]
    [InlineData("LegacyProjectedRows")]
    public async Task PrimitiveProjectionOverrideKeepsSynchronousPaging(string endpoint)
    {
        using var client = CreateClient();
        string tag = Guid.NewGuid().ToString();
        string url = $"async/{endpoint}?$top=3&tag={tag}";
        var names = new List<string>();
        int pages = 0;
        while (url != null)
        {
            using var response = await client.GetAsync(url);
            string text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, text);
            var body = JObject.Parse(text);
            names.AddRange(body["value"].Values<string>());
            url = (string)body["@odata.nextLink"];
            if (url != null)
            {
                Assert.Contains("$skip=2", url);
                Assert.Contains("$top=1", url);
            }

            Assert.InRange(++pages, 1, 2);
        }

        Assert.Equal(new[] { "Row1", "Row2", "Row3" }, names);
        Assert.Equal(2, pages);
        var stats = JObject.Parse(await client.GetStringAsync("async-paging/stats/" + tag));
        Assert.Equal(0, (int)stats["asyncCommands"]);
        Assert.True((int)stats["syncCommands"] > 0);
    }

    [Fact]
    public async Task StreamQueryOverrideCountSegmentReturnsScalar()
    {
        using var client = CreateClient();
        string tag = Guid.NewGuid().ToString();
        using var response = await client.GetAsync($"async/QueryableStreamRows/$count?$filter=Id ge 3&tag={tag}");
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        Assert.Equal("3", text);
        var stats = JObject.Parse(await client.GetStringAsync("async-paging/stats/" + tag));
        Assert.Equal(1, (int)stats["queryHooks"]);
        Assert.Equal(0, (int)stats["enumerators"]);
        Assert.Equal(0, (int)stats["asyncCommands"]);
        Assert.True((int)stats["syncCommands"] > 0);
    }

    [Theory]
    [InlineData("Rows")]
    [InlineData("TypedRows")]
    [InlineData("ObjectRows")]
    [InlineData("AsyncOnlyRows")]
    [InlineData("PrefetchRows")]
    public async Task QueryablePagesExecuteAsynchronouslyAndFollowContinuation(string endpoint)
    {
        using var client = CreateClient();
        string tag = Guid.NewGuid().ToString();
        string url = $"async/{endpoint}?tag={tag}&requireAsync=true";
        var keys = new List<int>();
        int pages = 0;
        while (url != null)
        {
            using var response = await client.GetAsync(url);
            string text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, text);
            var body = JObject.Parse(text);
            var values = (JArray)body["value"];
            Assert.InRange(values.Count, 1, 2);
            keys.AddRange(values.Select(row => (int)row["Id"]));
            Assert.Null(body["@odata.count"]);
            url = (string)body["@odata.nextLink"];
            if (url != null)
            {
                Assert.Contains("$skiptoken=", url);
                Assert.Contains("tag=" + tag, url);
            }

            pages++;
            Assert.InRange(pages, 1, 3);
        }

        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, keys);
        Assert.Equal(3, pages);
        var stats = JObject.Parse(await client.GetStringAsync("async-paging/stats/" + tag));
        Assert.Equal(0, (int)stats["syncCommands"]);
        Assert.Equal(3, (int)stats["asyncCommands"]);
        Assert.All(stats["commands"], command => Assert.Contains("LIMIT", (string)command));
        Assert.Contains(3, stats["limits"].Values<int>());
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(1, 1, false)]
    [InlineData(2, 2, false)]
    [InlineData(3, 2, true)]
    public async Task QueryableBoundariesDoNotInventNextLinks(int limit, int count, bool hasNext)
    {
        using var client = CreateClient();
        using var response = await client.GetAsync($"async/Rows?$filter=Id le {limit}&requireAsync=true&tag={Guid.NewGuid()}");
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var body = JObject.Parse(text);
        Assert.Equal(count, ((JArray)body["value"]).Count);
        Assert.Equal(hasNext, body["@odata.nextLink"] != null);
    }

    [Fact]
    public async Task QueryCompositionAndRemainingTopSurviveContinuation()
    {
        using var client = CreateClient();
        string url = $"async/Rows?$filter=Id ge 2&$orderby=Id desc&$skip=1&$top=3&requireAsync=true&tag={Guid.NewGuid()}";
        using var response = await client.GetAsync(url);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var body = JObject.Parse(text);
        Assert.Equal(new[] { 4, 3 }, body["value"].Select(row => (int)row["Id"]));
        string next = (string)body["@odata.nextLink"];
        Assert.Contains("$top=1", next);
        using var lastResponse = await client.GetAsync(next);
        string lastText = await lastResponse.Content.ReadAsStringAsync();
        Assert.True(lastResponse.StatusCode == HttpStatusCode.OK, lastText);
        var last = JObject.Parse(lastText);
        Assert.Equal(new[] { 2 }, last["value"].Select(row => (int)row["Id"]));
        Assert.Null(last["@odata.nextLink"]);
    }

    [Theory]
    [InlineData("Rows", false)]
    [InlineData("TypedRows", false)]
    [InlineData("ObjectRows", false)]
    [InlineData("Rows", true)]
    [InlineData("TypedRows", true)]
    [InlineData("ObjectRows", true)]
    public async Task AggregationPreservesODataFormattingAndContinuation(string endpoint, bool grouped)
    {
        using var client = CreateClient();
        string tag = Guid.NewGuid().ToString();
        string apply = grouped ? "groupby((Name))" : "aggregate(Id with sum as Total)";
        string url = $"async/{endpoint}?$apply={apply}&requireAsync=true&tag={tag}";
        var names = new List<string>();
        int pages = 0;
        while (url != null)
        {
            using var response = await client.GetAsync(url);
            string text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, text);
            Assert.Contains("odata.metadata=", response.Content.Headers.ContentType.ToString());
            var body = JObject.Parse(text);
            Assert.NotNull(body["@odata.context"]);
            if (grouped)
            {
                Assert.InRange(((JArray)body["value"]).Count, 1, 2);
                names.AddRange(body["value"].Select(row => (string)row["Name"]));
            }
            else
            {
                Assert.Single(body["value"]);
                Assert.Equal(15, (int)body["value"][0]["Total"]);
            }

            url = (string)body["@odata.nextLink"];
            pages++;
            Assert.InRange(pages, 1, 3);
        }

        Assert.Equal(grouped ? new[] { "Row1", "Row2", "Row3", "Row4", "Row5" } : Array.Empty<string>(), names);
        Assert.Equal(grouped ? 3 : 1, pages);
        var stats = JObject.Parse(await client.GetStringAsync("async-paging/stats/" + tag));
        Assert.Equal(pages, (int)stats["asyncCommands"]);
        Assert.Equal(0, (int)stats["syncCommands"]);
    }

    [Fact]
    public async Task ProjectionRetainsAsyncProviderAndContinuationKeys()
    {
        using var client = CreateClient();
        using var response = await client.GetAsync($"async/AsyncOnlyRows?$select=Name&requireAsync=true&tag={Guid.NewGuid()}");
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var body = JObject.Parse(text);
        Assert.Equal(new[] { "Row1", "Row2" }, body["value"].Select(row => (string)row["Name"]));
        Assert.Null(body["value"][0]["Id"]);
        using var nextResponse = await client.GetAsync((string)body["@odata.nextLink"]);
        string nextText = await nextResponse.Content.ReadAsStringAsync();
        Assert.True(nextResponse.StatusCode == HttpStatusCode.OK, nextText);
        Assert.Equal(new[] { "Row3", "Row4" }, JObject.Parse(nextText)["value"].Select(row => (string)row["Name"]));
    }

    [Theory]
    [InlineData("Rows", "$expand=Orders($count=true)", 2, true)]
    [InlineData("MemoryRows", "$expand=Orders($count=true)", 2, true)]
    [InlineData("MemoryRows", "$expand=Orders($top=1;$count=true)", 1, false)]
    public async Task ParentAsyncPagingPreservesExpandedCounts(string endpoint, string query, int orderCount, bool nestedNext)
    {
        using var client = CreateClient();
        using var response = await client.GetAsync($"async/{endpoint}?{query}&tag={Guid.NewGuid()}");
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var body = JObject.Parse(text);
        Assert.Equal(2, ((JArray)body["value"]).Count);
        Assert.NotNull(body["@odata.nextLink"]);
        foreach (var row in body["value"])
        {
            Assert.Equal(3, (int)row["Orders@odata.count"]);
            Assert.Equal(orderCount, ((JArray)row["Orders"]).Count);
            Assert.Equal(nestedNext, row["Orders@odata.nextLink"] != null);
        }
    }

    [Fact]
    public async Task UnpagedExpandedCountRetainsZeroPageSizeConstructorBehavior()
    {
        using var client = CreateClient();
        using var response = await client.GetAsync("async/NoPageRows?$expand=Orders($count=true)");
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var body = JObject.Parse(text);
        Assert.Equal(5, ((JArray)body["value"]).Count);
        Assert.Null(body["@odata.nextLink"]);
        foreach (var row in body["value"])
        {
            Assert.Equal(3, (int)row["Orders@odata.count"]);
            Assert.Equal(3, ((JArray)row["Orders"]).Count);
            Assert.Null(row["Orders@odata.nextLink"]);
        }
    }

    [Fact]
    public async Task CountSegmentKeepsLegacyCountResponse()
    {
        using var client = CreateClient();
        using var response = await client.GetAsync("async/Rows/$count?$filter=Id gt 1");
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        Assert.Equal("4", text);
    }

    [Fact]
    public async Task PrimitiveCollectionUsesItsExistingSynchronousSerializer()
    {
        using var client = CreateClient();
        using var response = await client.GetAsync("async/Rows/NS.Ids()");
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        Assert.Equal(new[] { 1, 2 }, JObject.Parse(text)["value"].Values<int>());
    }

    [Theory]
    [InlineData("LegacyRows", 2)]
    [InlineData("FalseRows", 2)]
    [InlineData("SyncRows", 2)]
    [InlineData("NoPageRows", 5)]
    [InlineData("ModelRows", 3)]
    public async Task CompatibilityAndModelBoundPageSizeArePreserved(string endpoint, int expectedCount)
    {
        using var client = CreateClient();
        using var response = await client.GetAsync("async/" + endpoint);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var body = JObject.Parse(text);
        Assert.Equal(Enumerable.Range(1, expectedCount), body["value"].Select(row => (int)row["Id"]));
        Assert.Equal(expectedCount < 5, body["@odata.nextLink"] != null);
    }

    [Fact]
    public async Task RequestedCountKeepsLegacyExecutionAndFilteredTotal()
    {
        using var client = CreateClient();
        string tag = Guid.NewGuid().ToString();
        using var response = await client.GetAsync($"async/Rows?$filter=Id gt 1&$count=true&tag={tag}");
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var body = JObject.Parse(text);
        Assert.Equal(4, (int)body["@odata.count"]);
        Assert.Equal(new[] { 2, 3 }, body["value"].Select(row => (int)row["Id"]));
        var stats = JObject.Parse(await client.GetStringAsync("async-paging/stats/" + tag));
        Assert.Equal(0, (int)stats["asyncCommands"]);
        Assert.True((int)stats["syncCommands"] > 0);
    }

    [Theory]
    [InlineData("StreamRows", "plain")]
    [InlineData("StreamRows", "generic")]
    [InlineData("StreamRows", "typed")]
    [InlineData("ActionStreamRows", "plain")]
    public async Task BareAsyncStreamsUseWorkingOffsetLinks(string endpoint, string variant)
    {
        using var client = CreateClient();
        string tag = Guid.NewGuid().ToString();
        string url = $"async/{endpoint}?tag={tag}&variant={variant}&$top=3";
        using var response = await client.GetAsync(url);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var body = JObject.Parse(text);
        Assert.Equal(new[] { 1, 2 }, body["value"].Select(row => (int)row["Id"]));
        string next = (string)body["@odata.nextLink"];
        Assert.Contains("$skip=2", next);
        Assert.DoesNotContain("$skiptoken", next);
        Assert.Contains("$top=1", next);
        using var lastResponse = await client.GetAsync(next);
        string lastText = await lastResponse.Content.ReadAsStringAsync();
        Assert.True(lastResponse.StatusCode == HttpStatusCode.OK, lastText);
        var last = JObject.Parse(lastText);
        Assert.Equal(new[] { 3 }, last["value"].Select(row => (int)row["Id"]));
        Assert.Null(last["@odata.nextLink"]);
        var stats = JObject.Parse(await client.GetStringAsync("async-paging/stats/" + tag));
        Assert.Equal(2, (int)stats["enumerators"]);
        Assert.Equal(2, (int)stats["disposals"]);
        Assert.Equal(6, (int)stats["reads"]);
    }

    [Theory]
    [InlineData("BorrowedStreamRows")]
    [InlineData("SnapshotStreamRows")]
    public async Task BorrowedRowsAndOwnedSnapshotsPreservePaging(string endpoint)
    {
        using var client = CreateClient();
        string tag = Guid.NewGuid().ToString();
        string url = $"async/{endpoint}?$top=4&tag={tag}";
        var ids = new List<int>();
        int pages = 0;
        while (url != null)
        {
            using var response = await client.GetAsync(url);
            string text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, text);
            var body = JObject.Parse(text);
            Assert.NotNull(body["@odata.context"]);
            Assert.Equal(Enumerable.Range(pages * 2 + 1, 2), body["value"].Select(row => (int)row["Id"]));
            Assert.Equal(Enumerable.Range(pages * 2 + 1, 2).Select(id => "Row" + id), body["value"].Select(row => (string)row["Name"]));
            ids.AddRange(body["value"].Select(row => (int)row["Id"]));
            url = (string)body["@odata.nextLink"];
            if (url != null)
            {
                Assert.Contains("$skip=2", url);
                Assert.Contains("$top=2", url);
                Assert.DoesNotContain("$skiptoken", url);
            }

            Assert.InRange(++pages, 1, 2);
        }

        Assert.Equal(new[] { 1, 2, 3, 4 }, ids);
        Assert.Equal(2, pages);
        var stats = JObject.Parse(await client.GetStringAsync("async-paging/stats/" + tag));
        Assert.Equal(7, (int)stats["reads"]);
        Assert.Equal(2, (int)stats["enumerators"]);
        Assert.Equal(2, (int)stats["disposals"]);
    }

    [Fact]
    public async Task StreamQueryOverrideFiltersBeforePagingAndRunsOnEveryPage()
    {
        using var client = CreateClient();
        string tag = Guid.NewGuid().ToString();
        using var response = await client.GetAsync("async/FilteredStreamRows?tag=" + tag);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var first = JObject.Parse(text);
        Assert.Equal(new[] { 3, 4 }, first["value"].Select(row => (int)row["Id"]));
        string next = (string)first["@odata.nextLink"];
        Assert.Contains("$skip=2", next);
        using var lastResponse = await client.GetAsync(next);
        string lastText = await lastResponse.Content.ReadAsStringAsync();
        Assert.True(lastResponse.StatusCode == HttpStatusCode.OK, lastText);
        var last = JObject.Parse(lastText);
        Assert.Equal(new[] { 5 }, last["value"].Select(row => (int)row["Id"]));
        Assert.Null(last["@odata.nextLink"]);
        var stats = JObject.Parse(await client.GetStringAsync("async-paging/stats/" + tag));
        Assert.Equal(2, (int)stats["queryHooks"]);
        Assert.Equal(2, (int)stats["enumerators"]);
        Assert.Equal(2, (int)stats["disposals"]);
    }

    [Fact]
    public async Task StreamQueryOverrideCanOwnPagingWithoutCallingBase()
    {
        using var client = CreateClient();
        string tag = Guid.NewGuid().ToString();
        using var response = await client.GetAsync("async/OwnedStreamRows?tag=" + tag);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var body = JObject.Parse(text);
        Assert.Equal(new[] { 3, 4, 5 }, body["value"].Select(row => (int)row["Id"]));
        Assert.Null(body["@odata.nextLink"]);
        var stats = JObject.Parse(await client.GetStringAsync("async-paging/stats/" + tag));
        Assert.Equal(1, (int)stats["queryHooks"]);
        Assert.Equal(1, (int)stats["enumerators"]);
        Assert.Equal(1, (int)stats["disposals"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StreamQueryOverrideCanProvideAQueryable(bool count)
    {
        using var client = CreateClient();
        string tag = Guid.NewGuid().ToString();
        string url = $"async/QueryableStreamRows?$filter=Id ge 3&$count={count.ToString().ToLowerInvariant()}&tag={tag}" + (count ? "" : "&requireAsync=true");
        var keys = new List<int>();
        int pages = 0;
        while (url != null)
        {
            using var response = await client.GetAsync(url);
            string text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, text);
            var body = JObject.Parse(text);
            keys.AddRange(body["value"].Select(row => (int)row["Id"]));
            Assert.Equal(count ? (long?)3 : null, (long?)body["@odata.count"]);
            url = (string)body["@odata.nextLink"];
            if (url != null)
            {
                Assert.Contains("$skiptoken=", url);
            }

            pages++;
            Assert.InRange(pages, 1, 2);
        }

        Assert.Equal(new[] { 3, 4, 5 }, keys);
        Assert.Equal(2, pages);
        var stats = JObject.Parse(await client.GetStringAsync("async-paging/stats/" + tag));
        Assert.Equal(pages, (int)stats["queryHooks"]);
        Assert.Equal(0, (int)stats["enumerators"]);
        Assert.Equal(count ? 0 : pages, (int)stats["asyncCommands"]);
        Assert.Equal(count, (int)stats["syncCommands"] > 0);
    }

    [Theory]
    [InlineData("AutoExpandedStreamRows")]
    [InlineData("AutoSelectedStreamRows")]
    public async Task AutomaticStreamProjectionsAreRejectedBeforeEnumeration(string endpoint)
    {
        using var client = CreateClient();
        string tag = Guid.NewGuid().ToString();
        using var response = await client.GetAsync($"async/{endpoint}?tag={tag}");
        string text = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Microsoft.OData.ODataException", (string)JObject.Parse(text)["error"]["innererror"]["type"]);
        var stats = JObject.Parse(await client.GetStringAsync("async-paging/stats/" + tag));
        Assert.Equal(0, (int)stats["enumerators"]);
        Assert.Equal(0, (int)stats["reads"]);
    }

    [Theory]
    [InlineData("$filter=Id gt 1")]
    [InlineData("$orderby=Id")]
    [InlineData("$select=Name")]
    [InlineData("$expand=Orders")]
    [InlineData("$count=true")]
    [InlineData("$skiptoken=Id-2")]
    [InlineData("$skip=-1")]
    [InlineData("$top=-1")]
    public async Task UnsupportedStreamQueriesFailBeforeEnumeration(string query)
    {
        using var client = CreateClient();
        string tag = Guid.NewGuid().ToString();
        using var response = await client.GetAsync($"async/StreamRows?tag={tag}&{query}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var stats = JObject.Parse(await client.GetStringAsync("async-paging/stats/" + tag));
        Assert.Equal(0, (int)stats["enumerators"]);
    }

    [Theory]
    [InlineData("ComposedRows", 2, 3, true)]
    [InlineData("BufferedRows", 1, 2, true)]
    [InlineData("OwnedRows", 1, 0, false)]
    public async Task ExistingQueryOverridesRemainInControl(string endpoint, int first, int second, bool hasNext)
    {
        using var client = CreateClient();
        using var response = await client.GetAsync("async/" + endpoint);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var body = JObject.Parse(text);
        Assert.Equal(second == 0 ? new[] { first } : new[] { first, second }, body["value"].Select(row => (int)row["Id"]));
        Assert.Equal(hasNext, body["@odata.nextLink"] != null);
    }

    [Fact]
    public async Task ApplicationPageAnnotationsAreNotReplaced()
    {
        using var client = CreateClient();
        var body = JObject.Parse(await client.GetStringAsync("async/PageRows"));
        Assert.Equal(25, (int)body["@odata.count"]);
        Assert.Equal("http://localhost/async/PageRows?next=custom", (string)body["@odata.nextLink"]);
        Assert.Equal(new[] { 9 }, body["value"].Select(row => (int)row["Id"]));
    }

    [Fact]
    public async Task ParallelRequestsDoNotSharePageState()
    {
        using var client = CreateClient();
        string firstTag = Guid.NewGuid().ToString();
        string secondTag = Guid.NewGuid().ToString();
        using var firstRequest = new HttpRequestMessage(HttpMethod.Get, $"async/StreamRows?tag={firstTag}");
        firstRequest.Headers.TryAddWithoutValidation("Prefer", "odata.maxpagesize=1");
        using var secondRequest = new HttpRequestMessage(HttpMethod.Get, $"async/StreamRows?tag={secondTag}");
        var responses = await Task.WhenAll(client.SendAsync(firstRequest), client.SendAsync(secondRequest));
        using var firstResponse = responses[0];
        using var secondResponse = responses[1];
        var first = JObject.Parse(await firstResponse.Content.ReadAsStringAsync());
        var second = JObject.Parse(await secondResponse.Content.ReadAsStringAsync());
        Assert.Single(first["value"]);
        Assert.Equal(2, ((JArray)second["value"]).Count);
        Assert.Contains("$skip=1", (string)first["@odata.nextLink"]);
        Assert.Contains("$skip=2", (string)second["@odata.nextLink"]);
    }

    [Fact]
    public async Task BatchSubresponsesKeepIndependentAsyncPaging()
    {
        using var client = CreateClient();
        var payload = new JObject
        {
            ["requests"] = new JArray(
                new JObject { ["id"] = "1", ["method"] = "GET", ["url"] = "StreamRows?tag=" + Guid.NewGuid(), ["headers"] = new JObject { ["Prefer"] = "odata.maxpagesize=1" } },
                new JObject { ["id"] = "2", ["method"] = "GET", ["url"] = "StreamRows?tag=" + Guid.NewGuid() })
        };
        using var response = await client.PostAsync("async/$batch", new StringContent(payload.ToString(), Encoding.UTF8, "application/json"));
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var responses = (JArray)JObject.Parse(text)["responses"];
        Assert.Equal(2, responses.Count);
        Assert.All(responses, item => Assert.Equal(200, (int)item["status"]));
        Assert.Single(responses[0]["body"]["value"]);
        Assert.Equal(2, ((JArray)responses[1]["body"]["value"]).Count);
        Assert.Contains("$skip=1", (string)responses[0]["body"]["@odata.nextLink"]);
        Assert.Contains("$skip=2", (string)responses[1]["body"]["@odata.nextLink"]);
    }

    [Fact]
    public async Task StreamingWritesDataBeforeTheSourceCanComplete()
    {
        using var client = CreateClient();
        string tag = Guid.NewGuid().ToString();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var response = await client.GetAsync($"async/StreamRows?tag={tag}&gated=true", HttpCompletionOption.ResponseHeadersRead, cancellation.Token);
        using var stream = await response.Content.ReadAsStreamAsync();
        var buffer = new byte[1024];
        int read = await stream.ReadAsync(buffer, cancellation.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(read > 0);
        var stats = JObject.Parse(await client.GetStringAsync("async-paging/stats/" + tag));
        Assert.Equal(0, (int)stats["disposals"]);
        using var release = await client.PostAsync("async-paging/release/" + tag, null);
        Assert.Equal(HttpStatusCode.NoContent, release.StatusCode);
        await stream.CopyToAsync(Stream.Null, cancellation.Token);
        var completed = JObject.Parse(await client.GetStringAsync("async-paging/stats/" + tag));
        Assert.Equal(1, (int)completed["disposals"]);
        Assert.Equal(3, (int)completed["reads"]);
    }

    [Theory]
    [InlineData("StreamRows")]
    [InlineData("PrefetchStreamRows")]
    public async Task RequestCancellationReachesAndDisposesTheSource(string endpoint)
    {
        using var client = CreateClient();
        string tag = Guid.NewGuid().ToString();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Task<HttpResponseMessage> pending = client.GetAsync($"async/{endpoint}?tag={tag}&gated=true", cancellation.Token);
        JObject stats = null;
        for (int attempt = 0; attempt < 100; attempt++)
        {
            stats = JObject.Parse(await client.GetStringAsync("async-paging/stats/" + tag));
            if ((int)stats["reads"] >= 2)
            {
                break;
            }

            await Task.Delay(20);
        }

        Assert.Equal(2, (int)stats["reads"]);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => { using var response = await pending; });
        for (int attempt = 0; attempt < 100; attempt++)
        {
            stats = JObject.Parse(await client.GetStringAsync("async-paging/stats/" + tag));
            if ((int)stats["disposals"] == 1)
            {
                break;
            }

            await Task.Delay(20);
        }

        Assert.True((bool)stats["canceled"]);
        Assert.Equal(1, (int)stats["disposals"]);
    }

    [Theory]
    [InlineData("PrefetchRows")]
    [InlineData("PrefetchStreamRows")]
    public async Task PrefetchPreservesRemainingTopAndContinuation(string endpoint)
    {
        using var client = CreateClient();
        string tag = Guid.NewGuid().ToString();
        string url = $"async/{endpoint}?$top=3&tag={tag}&requireAsync=true";
        var ids = new List<int>();
        int pages = 0;
        while (url != null)
        {
            using var response = await client.GetAsync(url);
            string text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, text);
            var body = JObject.Parse(text);
            ids.AddRange(body["value"].Select(row => (int)row["Id"]));
            url = (string)body["@odata.nextLink"];
            if (url != null) Assert.Contains("$top=1", url);
            Assert.InRange(++pages, 1, 2);
        }

        Assert.Equal(new[] { 1, 2, 3 }, ids);
        Assert.Equal(2, pages);
        var stats = JObject.Parse(await client.GetStringAsync("async-paging/stats/" + tag));
        Assert.Equal(0, (int)stats["syncCommands"]);
        if (endpoint == "PrefetchRows")
        {
            Assert.Equal(2, (int)stats["asyncCommands"]);
        }
        else
        {
            Assert.Equal(6, (int)stats["reads"]);
            Assert.Equal(2, (int)stats["disposals"]);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task SourceFailuresDoNotBecomeSuccessfulPages(int faultAt)
    {
        using var client = CreateClient();
        string tag = Guid.NewGuid().ToString();
        Exception exception = await Record.ExceptionAsync(async () => { using var response = await client.GetAsync($"async/StreamRows?tag={tag}&faultAt={faultAt}"); });
        Assert.NotNull(exception);
        Assert.Contains("Async paging source failed", exception.ToString());
        var stats = JObject.Parse(await client.GetStringAsync("async-paging/stats/" + tag));
        Assert.Equal(1, (int)stats["disposals"]);
    }

    private sealed class PagingBufferListener : EventListener
    {
        private readonly int _poolId = ArrayPool<AsyncPagingRow>.Shared.GetHashCode();
        public int Rents;

        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name == "System.Buffers.ArrayPoolEventSource") EnableEvents(eventSource, EventLevel.Verbose);
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            // BufferRented payload: buffer ID, buffer size, pool ID, bucket ID.
            if (eventData.EventId == 1 && eventData.Payload?.Count >= 3 && eventData.Payload[2] is int poolId && poolId == _poolId)
            {
                Interlocked.Increment(ref Rents);
            }
        }
    }
}
