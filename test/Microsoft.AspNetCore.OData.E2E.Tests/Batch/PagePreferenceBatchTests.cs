//-----------------------------------------------------------------------------
// <copyright file="PagePreferenceBatchTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OData.Batch;
using Microsoft.AspNetCore.OData.E2E.Tests.Commons;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Routing.Controllers;
using Microsoft.AspNetCore.OData.TestCommon;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData;
using Microsoft.OData.ModelBuilder;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Microsoft.AspNetCore.OData.E2E.Tests.Batch;

public class PagePreferenceBatchTests : WebApiTestBase<PagePreferenceBatchTests>
{
    public PagePreferenceBatchTests(WebApiTestFixture<PagePreferenceBatchTests> fixture) : base(fixture)
    {
    }

    protected static void UpdateConfigureServices(IServiceCollection services)
    {
        var builder = new ODataConventionModelBuilder();
        builder.EntitySet<PagePreferenceRow>("PagePreferenceRows");
        services.ConfigureControllers(typeof(PagePreferenceRowsController));
        services.AddControllers().AddOData(options => options.EnableQueryFeatures().AddRouteComponents("queries", builder.GetEdmModel(), new DefaultODataBatchHandler()));
    }

    protected static void UpdateConfigure(IApplicationBuilder app)
    {
        app.UseODataBatching();
        app.UseRouting();
        app.UseEndpoints(endpoints => endpoints.MapControllers());
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 5)]
    [InlineData(2, 5)]
    [InlineData(3, 5)]
    public async Task PagePreferencePreservesCountsAndNextLinks(int kind, int expectedCount)
    {
        using var client = CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "queries/PagePreferenceRows");
        if (kind != 3)
        {
            string value = kind == 0 ? new string('0', 4096) + "2" : new string(kind == 1 ? '9' : 'x', 4096);
            request.Headers.TryAddWithoutValidation("Prefer", "maxpagesize=" + value);
        }

        using var response = await client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = JObject.Parse(text);
        Assert.Equal(expectedCount, Assert.IsType<JArray>(body["value"]).Count);
        Assert.EndsWith("PagePreferenceRows?$skiptoken=Id-" + expectedCount, (string)body["@odata.nextLink"]);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    public async Task BatchInnerPreferencesRemainRequestLocal(bool json, bool multiple, bool quoted)
    {
        string preference = "maxpagesize=" + new string('0', 4096) + "2";
        if (quoted)
        {
            preference = "note=\"maxpagesize=1\", " + preference;
        }

        string payload;
        if (json)
        {
            var requests = new JArray(new JObject
            {
                ["id"] = "1",
                ["method"] = "GET",
                ["url"] = "PagePreferenceRows",
                ["headers"] = new JObject { ["Prefer"] = preference }
            });
            if (multiple)
            {
                requests.Add(new JObject { ["id"] = "2", ["method"] = "GET", ["url"] = "PagePreferenceRows" });
            }

            payload = new JObject { ["requests"] = requests }.ToString();
        }
        else
        {
            payload = "--batch_query\r\nContent-Type: application/http\r\nContent-Transfer-Encoding: binary\r\n\r\nGET PagePreferenceRows HTTP/1.1\r\nPrefer: " + preference + "\r\nAccept: application/json\r\n\r\n";
            if (multiple)
            {
                payload += "\r\n--batch_query\r\nContent-Type: application/http\r\nContent-Transfer-Encoding: binary\r\n\r\nGET PagePreferenceRows HTTP/1.1\r\nAccept: application/json\r\n\r\n";
            }

            payload += "\r\n--batch_query--\r\n";
        }

        using var client = CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "queries/$batch");
        request.Headers.TryAddWithoutValidation("Prefer", "note=\"maxpagesize=1\"");
        request.Content = new StringContent(payload, Encoding.UTF8);
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(json ? "application/json" : "multipart/mixed; boundary=batch_query");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var stream = await response.Content.ReadAsStreamAsync();
        using var reader = new ODataMessageReader((IODataResponseMessage)new ODataMessageWrapper(stream, response.Content.Headers), new ODataMessageReaderSettings { BaseUri = new Uri(client.BaseAddress, "queries/") });
        var batch = reader.CreateODataBatchReader();
        int operations = 0;
        while (batch.Read())
        {
            if (batch.State == ODataBatchReaderState.Operation)
            {
                var operation = batch.CreateOperationResponseMessage();
                Assert.Equal(200, operation.StatusCode);
                using var bodyReader = new StreamReader(operation.GetStream());
                var body = JObject.Parse(await bodyReader.ReadToEndAsync());
                var rows = Assert.IsType<JArray>(body["value"]);
                if (operations == 0)
                {
                    Assert.Equal(2, rows.Count);
                    Assert.NotNull(body["@odata.nextLink"]);
                }
                else
                {
                    Assert.Equal(5, rows.Count);
                    Assert.NotNull(body["@odata.nextLink"]);
                }

                operations++;
            }
        }

        Assert.Equal(multiple ? 2 : 1, operations);
    }
}

public class PagePreferenceRow
{
    public int Id { get; set; }

    public int Amount { get; set; }

    public string Category { get; set; }
}

public class PagePreferenceRowsController : ODataController
{
    [EnableQuery(PageSize = 5)]
    public IQueryable<PagePreferenceRow> Get()
    {
        return Enumerable.Range(1, 7).Select(i => new PagePreferenceRow { Id = i, Amount = i, Category = i % 2 == 0 ? "B" : "A" }).AsQueryable();
    }
}
