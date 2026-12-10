//-----------------------------------------------------------------------------
// <copyright file="ComputeNameConsistencyTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Routing.Controllers;
using Microsoft.AspNetCore.OData.TestCommon;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData.ModelBuilder;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Microsoft.AspNetCore.OData.E2E.Tests.DollarCompute
{

public class ComputeNameConsistencyTests : WebApiTestBase<ComputeNameConsistencyTests>
{
    public ComputeNameConsistencyTests(WebApiTestFixture<ComputeNameConsistencyTests> fixture) : base(fixture)
    {
    }

    protected static void UpdateConfigureServices(IServiceCollection services)
    {
        var builder = new ODataConventionModelBuilder();
        builder.EntitySet<ComputeNameRow>("ComputeNameRows");
        services.ConfigureControllers(typeof(ComputeNameRowsController));
        services.AddControllers().AddOData(options => options.EnableQueryFeatures().AddRouteComponents("queries", builder.GetEdmModel()));
    }

    protected static void UpdateConfigure(IApplicationBuilder app)
    {
        app.UseRouting();
        app.UseEndpoints(endpoints => endpoints.MapControllers());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(8)]
    public async Task ComputeChainsPreserveEarlierAndLatestValues(int count)
    {
        string apply = string.Join("/", Enumerable.Range(0, count).Select(i => "compute(" + (i == 0 ? "Amount" : "C" + (i - 1)) + " add 1 as C" + i + ")"));
        using var client = CreateClient();
        for (int run = 0; run < 2; run++)
        {
            using var response = await client.GetAsync("queries/ComputeNameRows?$apply=" + Uri.EscapeDataString(apply) + "&$orderby=Id&$select=" + (count == 1 ? "Id,C0" : "Id,C0,C" + (count - 1)));
            string text = await response.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var rows = Assert.IsType<JArray>(JObject.Parse(text)["value"]);
            Assert.Equal(5, rows.Count);
            foreach (var row in rows)
            {
                int id = (int)row["Id"];
                Assert.Equal(id + 1, (int)row["C0"]);
                Assert.Equal(id + count, (int)row["C" + (count - 1)]);
            }
        }
    }

}

public class ComputeNameRow
{
    public int Id { get; set; }

    public int Amount { get; set; }

    public string Category { get; set; }
}

public class ComputeNameRowsController : ODataController
{
    [EnableQuery(PageSize = 5)]
    public IQueryable<ComputeNameRow> Get()
    {
        return Enumerable.Range(1, 7).Select(i => new ComputeNameRow { Id = i, Amount = i, Category = i % 2 == 0 ? "B" : "A" }).AsQueryable();
    }
}
}
