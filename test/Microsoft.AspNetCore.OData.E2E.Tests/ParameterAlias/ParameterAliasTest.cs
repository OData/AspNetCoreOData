//-----------------------------------------------------------------------------
// <copyright file="ParameterAliasTest.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.OData.E2E.Tests.Extensions;
using Microsoft.AspNetCore.OData.TestCommon;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Microsoft.AspNetCore.OData.E2E.Tests.ParameterAlias
{
    public class ParameterAliasTest : WebApiTestBase<ParameterAliasTest>
    {
        public ParameterAliasTest(WebApiTestFixture<ParameterAliasTest> fixture)
            :base(fixture)
        {
        }

        protected static void UpdateConfigureServices(IServiceCollection services)
        {
            services.ConfigureControllers(typeof(TradesController));

            services.AddControllers().AddOData(opt => opt.Count().Filter().OrderBy().Expand().SetMaxTop(null)
                .AddRouteComponents(GetModel()));
        }

        private static IEdmModel GetModel()
        {
            ODataConventionModelBuilder builder = new ODataConventionModelBuilder();
            EntitySetConfiguration<Trade> tradesConfiguration = builder.EntitySet<Trade>("Trades");

            //Add bound function
            var boundFunction = tradesConfiguration.EntityType.Collection.Function("GetTradingVolume");
            boundFunction.Parameter<string>("productName");
            boundFunction.Parameter<CountryOrRegion>("PortingCountryOrRegion");
            boundFunction.Returns<long?>();

            //Add bound function
            boundFunction = tradesConfiguration.EntityType.Collection.Function("GetTopTrading");
            boundFunction.Parameter<string>("productName");
            boundFunction.ReturnsFromEntitySet<Trade>("Trades");
            boundFunction.IsComposable = true;

            //Add unbound function
            var unboundFunction = builder.Function("GetTradeByCountry");
            unboundFunction.Parameter<CountryOrRegion>("PortingCountryOrRegion");
            unboundFunction.ReturnsCollectionFromEntitySet<Trade>("Trades");

            builder.Namespace = typeof(CountryOrRegion).Namespace;

           return builder.GetEdmModel();
        }

        #region Test
        [Fact]
        public async Task ParameterAliasInFunctionCall()
        {
            //Unbound function
            string query = "/GetTradeByCountry(PortingCountryOrRegion=@p1)?@p1=Microsoft.AspNetCore.OData.E2E.Tests.ParameterAlias.CountryOrRegion'USA'";
            HttpClient client = CreateClient();

            HttpResponseMessage response = await client.GetAsync(query);
            var json = await response.Content.ReadAsObject<JObject>();
            var result = json["value"] as JArray;
            Assert.Equal(3, result.Count);

            //Bound function
            string requestUri = "/Trades/Microsoft.AspNetCore.OData.E2E.Tests.ParameterAlias.GetTradingVolume(productName=@p1,PortingCountryOrRegion=@p2)?@p1='Rice'&@p2=Microsoft.AspNetCore.OData.E2E.Tests.ParameterAlias.CountryOrRegion'USA'";
            response = await client.GetAsync(requestUri);
            json = await response.Content.ReadAsObject<JObject>();
            Assert.Equal(1000, (long)json["value"]);
        }

        [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(32)]
    public async Task FunctionRoute_ResolvesChainedParameterAliases(int count)
    {
        var query = new StringBuilder("/Trades/Microsoft.AspNetCore.OData.E2E.Tests.ParameterAlias.GetTradingVolume(productName=@p0,PortingCountryOrRegion=Microsoft.AspNetCore.OData.E2E.Tests.ParameterAlias.CountryOrRegion'USA')?");
        for (int index = 0; index < count; index++)
        {
            if (index > 0)
            {
                query.Append('&');
            }

            query.Append("@p").Append(index).Append('=');
            query.Append(index + 1 == count ? "'Rice'" : "@p" + (index + 1));
        }

        using var client = CreateClient();
        using var response = await client.GetAsync(query.ToString());
        var json = await response.Content.ReadAsObject<JObject>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1000, (long)json["value"]);
    }

    [Theory]
    [InlineData("@p0=@missing")]
    [InlineData("@p0=@p0")]
    [InlineData("@p0=@p1&@p1=@p0")]
    public async Task FunctionRoute_RejectsUnresolvedParameterAliases(string query)
    {
        using var client = CreateClient();

        var exception = await Assert.ThrowsAsync<ODataException>(
            () => client.GetAsync("/Trades/Microsoft.AspNetCore.OData.E2E.Tests.ParameterAlias.GetTradingVolume(productName=@p0,PortingCountryOrRegion=Microsoft.AspNetCore.OData.E2E.Tests.ParameterAlias.CountryOrRegion'USA')?" + query));

        Assert.Contains(query.Contains("@missing") ? "Missing the parameter alias '@missing'" : "The parameter alias '@p0' is in an infinite loop.", exception.Message);
    }

    [Theory]
        [InlineData("?$filter=contains(@p1, @p2)&@p1=Description&@p2='Export'", 3)]   //Reference property and primitive type
        [InlineData("?@p1=startswith(Description,'Import')&$filter=@p1", 3)]  //Reference expression
        [InlineData("?$filter=TradingVolume eq @p1", 1)]  //Reference nullable value
        public async Task ParameterAliasInFilter(string queryOption, int expectedResult)
        {
            string requestBaseUri = "/Trades";
            HttpClient client = CreateClient();

            HttpResponseMessage response = await client.GetAsync(requestBaseUri + queryOption);

            var json = await response.Content.ReadAsObject<JObject>();
            var result = json["value"] as JArray;
            Assert.Equal(expectedResult, result.Count);
        }

        [Theory]
        [InlineData("?$orderby=@p1&@p1=PortingCountryOrRegion", "Australia")]
        [InlineData("?$orderby=ProductName,@p2 desc,PortingCountryOrRegion desc&@p2=TradingVolume", "USA")]
        public async Task ParameterAliasInOrderby(string queryOption, string expectedPortingCountry)
        {
            string requestBaseUri = "/Trades";
            HttpClient client = CreateClient();

            HttpResponseMessage response = await client.GetAsync(requestBaseUri + queryOption);

            var json = await response.Content.ReadAsObject<JObject>();
            var result = json["value"] as JArray;
            Assert.Equal(expectedPortingCountry, result.First["PortingCountryOrRegion"]);
            Assert.Equal("Corn", result.First["ProductName"]);
            Assert.Equal(8000, result.First["TradingVolume"]);
        }

        [Theory]
        //Use multi times in different place
        [InlineData("/GetTradeByCountry(PortingCountryOrRegion=@p1)?@p1=Microsoft.AspNetCore.OData.E2E.Tests.ParameterAlias.CountryOrRegion'USA'&$filter=PortingCountryOrRegion eq @p1 and @p2 gt 1000&$orderby=@p2&@p2=TradingVolume", 1, 0)]
        //Reference property under complex type
        [InlineData("/Trades?$filter=@p1 gt 0&$orderby=@p1&@p1=TradeLocation/ZipCode", 3, 1)]
        public async Task MiscParameterAlias(string queryUri, int expectedEntryCount, int expectedZipCode)
        {
            HttpClient client = CreateClient();

            HttpResponseMessage response = await client.GetAsync(queryUri);

            var json = await response.Content.ReadAsObject<JObject>();
            var result = json["value"] as JArray;
            Assert.Equal(expectedEntryCount, result.Count);
            Assert.Equal(expectedZipCode, result.First["TradeLocation"]["ZipCode"]);
        }

        [Fact]
        public async Task ParameterAliasWithUnresolvedPathSegment()
        {
            HttpClient client = CreateClient();

            var queryUri = "/Trades/Microsoft.AspNetCore.OData.E2E.Tests.ParameterAlias.GetTopTrading(productName=@p1)/unknown?@p1='Corn'";
            var response = await client.GetAsync(queryUri);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

            //var json = await response.Content.ReadAsObject<JObject>();
            //Assert.Equal("Corn", (string)json["value"]);
        }
        #endregion
    }
}
