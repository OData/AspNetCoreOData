//-----------------------------------------------------------------------------
// <copyright file="AggregationProjectionConsistencyTests.cs" company=".NET Foundation">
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

namespace Microsoft.AspNetCore.OData.E2E.Tests.DollarApply
{

public class AggregationProjectionConsistencyTests : WebApiTestBase<AggregationProjectionConsistencyTests>
{
    public AggregationProjectionConsistencyTests(WebApiTestFixture<AggregationProjectionConsistencyTests> fixture) : base(fixture)
    {
    }

    protected static void UpdateConfigureServices(IServiceCollection services)
    {
        var builder = new ODataConventionModelBuilder();
        builder.EntitySet<AggregationProjectionRow>("AggregationProjectionRows");
        services.ConfigureControllers(typeof(AggregationProjectionRowsController));
        services.AddControllers().AddOData(options => options.EnableQueryFeatures().AddRouteComponents("queries", builder.GetEdmModel()));
    }

    protected static void UpdateConfigure(IApplicationBuilder app)
    {
        app.UseRouting();
        app.UseEndpoints(endpoints => endpoints.MapControllers());
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(7, false)]
    [InlineData(15, false)]
    [InlineData(3, true)]
    [InlineData(7, true)]
    public async Task AggregationPreservesEveryAliasAndFollowOnAccess(int count, bool grouped)
    {
        string aggregates = string.Join(",", Enumerable.Range(0, count).Select(i => "Amount with sum as A" + i));
        string apply = grouped ? "groupby((Category),aggregate(" + aggregates + "))" : "aggregate(" + aggregates + ")";
        using var client = CreateClient();
        using var response = await client.GetAsync("queries/AggregationProjectionRows?$apply=" + Uri.EscapeDataString(apply) + "&$filter=A" + (count - 1) + "%20gt%2010&$orderby=A" + (count / 2) + "%20desc");
        string text = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = Assert.IsType<JArray>(JObject.Parse(text)["value"]);
        Assert.Equal(grouped ? 2 : 1, rows.Count);
        for (int row = 0; row < rows.Count; row++)
        {
            int expected = grouped ? (row == 0 ? 16 : 12) : 28;
            for (int alias = 0; alias < count; alias++)
            {
                Assert.Equal(expected, (int)rows[row]["A" + alias]);
            }
        }
    }

}

public class AggregationProjectionRow
{
    public int Id { get; set; }

    public int Amount { get; set; }

    public string Category { get; set; }
}

public class AggregationProjectionRowsController : ODataController
{
    [EnableQuery(PageSize = 5)]
    public IQueryable<AggregationProjectionRow> Get()
    {
        return Enumerable.Range(1, 7).Select(i => new AggregationProjectionRow { Id = i, Amount = i, Category = i % 2 == 0 ? "B" : "A" }).AsQueryable();
    }
}
}
