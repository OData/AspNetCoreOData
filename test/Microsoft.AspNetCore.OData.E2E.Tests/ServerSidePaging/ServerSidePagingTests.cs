//-----------------------------------------------------------------------------
// <copyright file="ServerSidePagingTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml;
using Microsoft.AspNetCore.OData.E2E.Tests.Extensions;
using Microsoft.AspNetCore.OData.TestCommon;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData;
using Microsoft.OData.Edm;
using Microsoft.OData.Edm.Csdl;
using Microsoft.OData.ModelBuilder;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Microsoft.AspNetCore.OData.E2E.Tests.ServerSidePaging;

public class ServerSidePagingTests : WebApiTestBase<ServerSidePagingTests>
{
    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 5)]
    public async Task LongPagePreferencePreservesConfiguredPaging(bool leadingZeroes, int expectedCount)
    {
        using var client = CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/prefix/ServerSidePagingCustomers");
        string value = leadingZeroes ? new string('0', 4096) + "2" : new string('9', 4096);
        request.Headers.TryAddWithoutValidation("Prefer", "odata.maxpagesize=" + value);
        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = JObject.Parse(text);
        Assert.Equal(expectedCount, Assert.IsType<JArray>(body["value"]).Count);
        Assert.EndsWith("ServerSidePagingCustomers?$skip=" + expectedCount, (string)body["@odata.nextLink"]);
    }

    [Theory]
    [InlineData("note=\"maxpagesize=1\", maxpagesize=2", 2)]
    [InlineData("note=\"maxpagesize=1\", odata.maxpagesize=2", 2)]
    [InlineData("note=\"maxpagesize=1\"", 5)]
    [InlineData("maxpagesize=9", 5)]
    [InlineData("odata.maxpagesize=2, maxpagesize=3", 3)]
    [InlineData("maxpagesize=3, odata.maxpagesize=2", 3)]
    [InlineData("maxpagesize=0, odata.maxpagesize=2", 5)]
    [InlineData("maxpagesize=invalid, odata.maxpagesize=2", 2)]
    [InlineData("notmaxpagesize=2", 5)]
    [InlineData("note= maxpagesize=2", 5)]
    [InlineData("note=\"a\\\"maxpagesize=1\", maxpagesize=2", 2)]
    [InlineData(null, 5)]
    public async Task QuotedPagePreference_PreservesActualHttpPageAndNextLink(string preference, int expectedCount)
    {
        using var client = CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/prefix/ServerSidePagingCustomers");
        if (preference != null)
        {
            request.Headers.TryAddWithoutValidation("Prefer", preference);
        }

        using var response = await client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = JObject.Parse(text);
        Assert.Equal(expectedCount, Assert.IsType<JArray>(body["value"]).Count);
        string nextLink = (string)body["@odata.nextLink"];
        Assert.EndsWith("ServerSidePagingCustomers?$skip=" + expectedCount, nextLink);
        using var nextRequest = new HttpRequestMessage(HttpMethod.Get, nextLink);
        using var nextResponse = await client.SendAsync(nextRequest);
        Assert.Equal(HttpStatusCode.OK, nextResponse.StatusCode);
        var nextBody = JObject.Parse(await nextResponse.Content.ReadAsStringAsync());
        Assert.Equal(7 - expectedCount, Assert.IsType<JArray>(nextBody["value"]).Count);
        Assert.Null(nextBody["@odata.nextLink"]);
    }

    [Fact]
    public async Task QuotedPagePreference_EmptyValueIsRejectedByOutputFormatter()
    {
        using var client = CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/prefix/ServerSidePagingCustomers");
        request.Headers.TryAddWithoutValidation("Prefer", "maxpagesize=, odata.maxpagesize=2");
        var exception = await Assert.ThrowsAsync<ODataException>(() => client.SendAsync(request));
        Assert.Contains("Prefer", exception.Message);
        Assert.Contains("maxpagesize=", exception.Message);
    }

    [Theory]
    [InlineData("maxpagesize=2", 2)]
    [InlineData("odata.maxpagesize=2", 2)]
    [InlineData("", 5)]
    [InlineData(null, 5)]
    public async Task QuotedPagePreference_WithLongPreference_PreservesActualHttpPageAndNextLink(string maxpagesize, int expectedCount)
    {
        string preference = "note=\"" + new string('x', 4096) + "maxpagesize=4\"";
        if (!String.IsNullOrEmpty(maxpagesize))
        {
            preference += ", " + maxpagesize;
        }

        using var client = CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/prefix/ServerSidePagingCustomers");
        request.Headers.TryAddWithoutValidation("Prefer", preference);
        using var response = await client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = JObject.Parse(text);
        Assert.Equal(expectedCount, Assert.IsType<JArray>(body["value"]).Count);
        Assert.EndsWith("ServerSidePagingCustomers?$skip=" + expectedCount, (string)body["@odata.nextLink"]);
    }

    [Theory]
    [InlineData("maxpagesize=2")]
    [InlineData("odata.maxpagesize=2")]
    public async Task QuotedPagePreference_InLaterHeaderValue_PreservesActualHttpPageAndNextLink(string preference)
    {
        using var client = CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/prefix/ServerSidePagingCustomers");
        request.Headers.TryAddWithoutValidation("Prefer", "note=\"maxpagesize=1\"");
        request.Headers.TryAddWithoutValidation("Prefer", preference);
        Assert.Equal(new[] { "note=\"maxpagesize=1\"", preference }, request.Headers.GetValues("Prefer"));
        using var response = await client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = JObject.Parse(text);
        Assert.Equal(2, Assert.IsType<JArray>(body["value"]).Count);
        Assert.EndsWith("ServerSidePagingCustomers?$skip=2", (string)body["@odata.nextLink"]);
    }

    public ServerSidePagingTests(WebApiTestFixture<ServerSidePagingTests> fixture)
        : base(fixture)
    {
    }

    // following the Fixture convention.
    protected static void UpdateConfigureServices(IServiceCollection services)
    {
        IEdmModel edmModel = GetEdmModel();
        services.ConfigureControllers(
            typeof(ServerSidePagingCustomersController),
            typeof(ServerSidePagingCustomersWithoutPagesizeController),
            typeof(ServerSidePagingEmployeesController),
            typeof(ContainmentPagingCustomersController),
            typeof(ContainmentPagingCompanyController),
            typeof(NoContainmentPagingCustomersController),
            typeof(UntypedPagingCustomerOrdersController),
            typeof(ContainmentPagingMenusController),
            typeof(ContainmentPagingRibbonController),
            typeof(CollectionPagingCustomersController));
        services.AddControllers().AddOData(opt => opt.Expand().OrderBy().Select().SetMaxTop(null).AddRouteComponents("{a}", edmModel));
    }

    protected static IEdmModel GetEdmModel()
    {
        ODataModelBuilder builder = new ODataConventionModelBuilder();
        builder.EntitySet<ServerSidePagingOrder>("ServerSidePagingOrders").EntityType.HasRequired(d => d.ServerSidePagingCustomer);
        builder.EntitySet<ServerSidePagingCustomer>("ServerSidePagingCustomers").EntityType.HasMany(d => d.ServerSidePagingOrders);
        builder.EntitySet<ServerSidePagingCustomerWithoutPagesize>("ServerSidePagingCustomersWithoutPagesize");
        builder.EntitySet<ContainmentPagingCustomer>("ContainmentPagingCustomers");
        builder.Singleton<ContainmentPagingCustomer>("ContainmentPagingCompany");
        builder.EntitySet<NoContainmentPagingCustomer>("NoContainmentPagingCustomers");
        builder.EntitySet<UntypedPagingCustomerOrder>("UntypedPagingCustomerOrders");
        builder.EntitySet<NoContainmentPagingOrder>("NoContainmentPagingOrders");
        builder.EntitySet<NoContainmentPagingOrderItem>("NoContainmentPagingOrderItems");
        builder.EntitySet<ContainmentPagingMenu>("ContainmentPagingMenus");
        builder.EntitySet<ContainmentPagingPanel>("ContainmentPagingPanels");
        builder.Singleton<ContainmentPagingMenu>("ContainmentPagingRibbon");
        builder.EntitySet<CollectionPagingCustomer>("CollectionPagingCustomers");

        var getEmployeesHiredInPeriodFunction = builder.EntitySet<ServerSidePagingEmployee>(
            "ServerSidePagingEmployees").EntityType.Collection.Function("GetEmployeesHiredInPeriod");
        getEmployeesHiredInPeriodFunction.Parameter(typeof(DateTime), "fromDate");
        getEmployeesHiredInPeriodFunction.Parameter(typeof(DateTime), "toDate");
        getEmployeesHiredInPeriodFunction.ReturnsCollectionFromEntitySet<ServerSidePagingEmployee>("ServerSidePagingEmployees");

        return builder.GetEdmModel();
    }

    [Fact]
    public async Task ValidNextLinksGenerated()
    {
        // Arrange
        string requestUri = "/prefix/ServerSidePagingCustomers?$expand=ServerSidePagingOrders";
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        HttpClient client = CreateClient();

        // Act
        HttpResponseMessage response = await client.SendAsync(request);
        string content = await response.Content.ReadAsStringAsync();

        // Assert
        // Customer 1 => 6 Orders, Customer 2 => 5 Orders, Customer 3 => 4 Orders, ...
        // NextPageLink will be expected on the Customers collection as well as
        // the Orders child collection on Customer 1
        using (JsonDocument document = JsonDocument.Parse(content))
        {
            bool found = document.RootElement.TryGetProperty("value", out JsonElement value);
            Assert.True(found);

            foreach (JsonElement item in value.EnumerateArray())
            {
                found = item.TryGetProperty("Id", out JsonElement id);
                Assert.True(found);

                // only the Orders child collection on Customer 1
                bool odersNextLink = item.TryGetProperty("ServerSidePagingOrders@odata.nextLink", out JsonElement ordersNextLink);
                int idValue = id.GetInt32();
                if (idValue == 1)
                {
                    Assert.True(odersNextLink);
                    Assert.Equal("http://localhost/prefix/ServerSidePagingCustomers/1/ServerSidePagingOrders?$skip=5", ordersNextLink.GetString());
                }
                else
                {
                    Assert.False(odersNextLink);
                }
            }

            bool nextLinkFound = document.RootElement.TryGetProperty("@odata.nextLink", out JsonElement nextLink);
            Assert.True(nextLinkFound);
            Assert.Equal("http://localhost/prefix/ServerSidePagingCustomers?$expand=ServerSidePagingOrders&$skip=5", nextLink.GetString());
        }
    }

    [Theory]
    [InlineData("maxpagesize=0")]
    [InlineData("odata.maxpagesize=0")]
    public async Task PreferMaxPageSizeZero_DoesNotBypassServerDrivenPaging(string preferValue)
    {
        // Arrange
        // A client must not be able to disable [EnableQuery(PageSize = 5)] by sending Prefer: maxpagesize=0.
        // The response must remain paged (5 items + nextLink), not return the entire collection.
        string requestUri = "/prefix/ServerSidePagingCustomers";
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.TryAddWithoutValidation("Prefer", preferValue);
        HttpClient client = CreateClient();

        // Act
        HttpResponseMessage response = await client.SendAsync(request);
        string content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using (JsonDocument document = JsonDocument.Parse(content))
        {
            bool found = document.RootElement.TryGetProperty("value", out JsonElement value);
            Assert.True(found);
            Assert.Equal(5, value.GetArrayLength());

            bool nextLinkFound = document.RootElement.TryGetProperty("@odata.nextLink", out JsonElement nextLink);
            Assert.True(nextLinkFound);
            Assert.Equal("http://localhost/prefix/ServerSidePagingCustomers?$skip=5", nextLink.GetString());
        }
    }

    [Theory]
    [InlineData("maxpagesize=2")]
    [InlineData("odata.maxpagesize=2")]
    public async Task PreferMaxPageSizeSmallerThanServerPageSizeButNotZero_DoesBypassServerDrivenPaging(string preferValue)
    {
        // Arrange
        // A client can bypass [EnableQuery(PageSize = 5)] by sending Prefer: maxpagesize=2. Where 2 is smaller than the server page size of 5.
        // The response must return only 2 item and a nextLink.
        string requestUri = "/prefix/ServerSidePagingCustomers";
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.TryAddWithoutValidation("Prefer", preferValue);
        HttpClient client = CreateClient();
        // Act
        HttpResponseMessage response = await client.SendAsync(request);
        string content = await response.Content.ReadAsStringAsync();
        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using (JsonDocument document = JsonDocument.Parse(content))
        {
            bool found = document.RootElement.TryGetProperty("value", out JsonElement value);
            Assert.True(found);
            Assert.Equal(2, value.GetArrayLength());
            bool nextLinkFound = document.RootElement.TryGetProperty("@odata.nextLink", out JsonElement nextLink);
            Assert.True(nextLinkFound);
            Assert.Equal("http://localhost/prefix/ServerSidePagingCustomers?$skip=2", nextLink.GetString());
        }
    }

    [Theory]
    [InlineData("maxpagesize=6")]
    [InlineData("odata.maxpagesize=6")]
    public async Task PreferMaxPageSizeLargerThanServerPageSize_DoesNotBypassServerDrivenPaging(string preferValue)
    {
        // Arrange
        // A client must not be able to bypass [EnableQuery(PageSize = 5)] by sending Prefer: maxpagesize=6. Where 6 is larger than the server page size of 5.
        // The response must remain paged (5 items + nextLink), not return the entire collection.
        string requestUri = "/prefix/ServerSidePagingCustomers";
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.TryAddWithoutValidation("Prefer", preferValue);
        HttpClient client = CreateClient();
        // Act
        HttpResponseMessage response = await client.SendAsync(request);
        string content = await response.Content.ReadAsStringAsync();
        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using (JsonDocument document = JsonDocument.Parse(content))
        {
            bool found = document.RootElement.TryGetProperty("value", out JsonElement value);
            Assert.True(found);
            Assert.Equal(5, value.GetArrayLength());
            bool nextLinkFound = document.RootElement.TryGetProperty("@odata.nextLink", out JsonElement nextLink);
            Assert.True(nextLinkFound);
            Assert.Equal("http://localhost/prefix/ServerSidePagingCustomers?$skip=5", nextLink.GetString());
        }
    }

    [Theory]
    [InlineData("maxpagesize")]
    [InlineData("odata.maxpagesize")]
    public async Task BareMaxPageSizePreference_DoesNotCause500_AndServerPagingApplies(string preferValue)
    {
        // Arrange
        // A client must not be able to bypass [EnableQuery(PageSize = 5)] by sending Prefer: maxpagesize. Where no value is specified.
        // It should not cause a 500 error, and the server page size of 5 should still apply.
        string requestUri = "/prefix/ServerSidePagingCustomers";
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.TryAddWithoutValidation("Prefer", preferValue);
        HttpClient client = CreateClient();

        // Act
        HttpResponseMessage response = await client.SendAsync(request);
        string content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using (JsonDocument document = JsonDocument.Parse(content))
        {
            bool found = document.RootElement.TryGetProperty("value", out JsonElement value);
            Assert.True(found);
            Assert.Equal(5, value.GetArrayLength());
        }
    }

    [Fact]
    public async Task ClientCanOwerwritePageSizeLowerThanPageSize()
    {
        // Arrange
        string requestUri = "/prefix/ServerSidePagingCustomers";
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.Add("Prefer", "maxpagesize=1");
        HttpClient client = CreateClient();

        // Act
        HttpResponseMessage response = await client.SendAsync(request);
        string content = await response.Content.ReadAsStringAsync();

        using (JsonDocument document = JsonDocument.Parse(content))
        {
            bool found = document.RootElement.TryGetProperty("value", out JsonElement value);
            Assert.True(found);

            bool nextLinkFound = document.RootElement.TryGetProperty("@odata.nextLink", out JsonElement nextLink);
            Assert.True(nextLinkFound);
            Assert.Equal("http://localhost/prefix/ServerSidePagingCustomers?$skip=1", nextLink.GetString());
        }
    }

    [Fact]
    public async Task ClientCanNotOwerwritePageSizeGreaterThanPageSize()
    {
        // Arrange
        string requestUri = "/prefix/ServerSidePagingCustomers";
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.Add("Prefer", "maxpagesize=8");
        HttpClient client = CreateClient();

        // Act
        HttpResponseMessage response = await client.SendAsync(request);
        string content = await response.Content.ReadAsStringAsync();

        using (JsonDocument document = JsonDocument.Parse(content))
        {
            bool found = document.RootElement.TryGetProperty("value", out JsonElement value);
            Assert.True(found);

            bool nextLinkFound = document.RootElement.TryGetProperty("@odata.nextLink", out JsonElement nextLink);
            Assert.True(nextLinkFound);
            Assert.Equal("http://localhost/prefix/ServerSidePagingCustomers?$skip=5", nextLink.GetString());
        }
    }

    [Fact]
    public async Task ClientCanSetMaxPageSizeIfNoPageSize()
    {
        // Arrange
        string requestUri = "/prefix/ServerSidePagingCustomersWithoutPagesize";
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.Add("Prefer", "maxpagesize=1");
        HttpClient client = CreateClient();

        // Act
        HttpResponseMessage response = await client.SendAsync(request);
        string content = await response.Content.ReadAsStringAsync();

        using (JsonDocument document = JsonDocument.Parse(content))
        {
            bool found = document.RootElement.TryGetProperty("value", out JsonElement value);
            Assert.True(found);

            bool nextLinkFound = document.RootElement.TryGetProperty("@odata.nextLink", out JsonElement nextLink);
            Assert.True(nextLinkFound);
            Assert.Equal("http://localhost/prefix/ServerSidePagingCustomersWithoutPagesize?$skip=1", nextLink.GetString());
        }
    }

    [Fact]
    public async Task VerifyParametersInNextPageLinkInEdmFunctionResponseBodyAreInSameCaseAsInRequestUrl()
    {
        // Arrange
        var requestUri = "/prefix/ServerSidePagingEmployees/" +
            "GetEmployeesHiredInPeriod(fromDate=@fromDate,toDate=@toDate)" +
            "?@fromDate=2023-01-07T00:00:00%2B00:00&@toDate=2023-05-07T00:00:00%2B00:00";
        var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        var client = CreateClient();

        // Act
        var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Contains("\"@odata.nextLink\":", content);
        Assert.Contains(
            "/prefix/ServerSidePagingEmployees/GetEmployeesHiredInPeriod(fromDate=@fromDate,toDate=@toDate)" +
            "?%40fromDate=2023-01-07T00%3A00%3A00%2B00%3A00&%40toDate=2023-05-07T00%3A00%3A00%2B00%3A00&$skip=3",
            content);
    }

    [Fact]
    public async Task VerifyExpectedNextLinksGeneratedForNestedExpandInContainmentScenario()
    {
        // Arrange
        var requestUri = "/prefix/ContainmentPagingCustomers?$expand=Orders($expand=Items)";
        var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        var client = CreateClient();

        // Act
        var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Contains("/prefix/ContainmentPagingCustomers/1/Orders/1/Items?$skip=2", content);
        Assert.Contains("/prefix/ContainmentPagingCustomers/1/Orders/2/Items?$skip=2", content);
        Assert.Contains("/prefix/ContainmentPagingCustomers/1/Orders?$expand=Items&$skip=2", content);

        Assert.Contains("/prefix/ContainmentPagingCustomers/2/Orders/4/Items?$skip=2", content);
        Assert.Contains("/prefix/ContainmentPagingCustomers/2/Orders/5/Items?$skip=2", content);
        Assert.Contains("/prefix/ContainmentPagingCustomers/2/Orders?$expand=Items&$skip=2", content);

        Assert.Contains("/prefix/ContainmentPagingCustomers?$expand=Orders", content);
    }

    [Fact]
    public async Task VerifyExpectedNextLinksGeneratedForContainedNavigationPropertyAsODataPathSegment()
    {
        // Arrange
        var requestUri = "/prefix/ContainmentPagingCustomers/2/Orders?$expand=Items";
        var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        var client = CreateClient();

        // Act
        var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Contains("/prefix/ContainmentPagingCustomers/2/Orders/4/Items?$skip=2", content);
        Assert.Contains("/prefix/ContainmentPagingCustomers/2/Orders/5/Items?$skip=2", content);
        Assert.Contains("/prefix/ContainmentPagingCustomers/2/Orders?$expand=Items&$skip=2", content);
    }

    [Fact]
    public async Task VerifyExpectedNextLinksGeneratedForContainedNavigationPropertyInSingletonScenario()
    {
        // Arrange
        var requestUri = "/prefix/ContainmentPagingCompany?$expand=Orders($expand=Items)";
        var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        var client = CreateClient();

        // Act
        var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Contains("/prefix/ContainmentPagingCompany/Orders/1/Items?$skip=2", content);
        Assert.Contains("/prefix/ContainmentPagingCompany/Orders/2/Items?$skip=2", content);
        Assert.Contains("/prefix/ContainmentPagingCompany/Orders?$expand=Items&$skip=2", content);
    }

    [Fact]
    public async Task VerifyExpectedNextLinksGeneratedForContainedNavigationPropertyAsODataPathSegmentInSingletonScenario()
    {
        // Arrange
        var requestUri = "/prefix/ContainmentPagingCompany/Orders?$expand=Items";
        var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        var client = CreateClient();

        // Act
        var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Contains("/prefix/ContainmentPagingCompany/Orders/1/Items?$skip=2", content);
        Assert.Contains("/prefix/ContainmentPagingCompany/Orders/2/Items?$skip=2", content);
    }

    [Fact]
    public async Task VerifyExpectedNextLinksGeneratedForNestedExpandInNoContainmentScenario()
    {
        // Arrange
        var requestUri = "/prefix/NoContainmentPagingCustomers?$expand=Orders($expand=Items)";
        var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        var client = CreateClient();

        // Act
        var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Contains("/prefix/NoContainmentPagingOrders/1/Items?$skip=2", content);
        Assert.Contains("/prefix/NoContainmentPagingOrders/2/Items?$skip=2", content);
        Assert.Contains("/prefix/NoContainmentPagingCustomers/1/Orders?$expand=Items&$skip=2", content);

        Assert.Contains("/prefix/NoContainmentPagingOrders/4/Items?$skip=2", content);
        Assert.Contains("/prefix/NoContainmentPagingOrders/5/Items?$skip=2", content);
        Assert.Contains("/prefix/NoContainmentPagingCustomers/2/Orders?$expand=Items&$skip=2", content);

        Assert.Contains("/prefix/NoContainmentPagingCustomers?$expand=Orders", content);
    }

    [Fact]
    public async Task VerifyExpectedNextLinksGeneratedForNestedExpandUntypedOrders()
    {
        // Arrange
        var requestUri = "/prefix/UntypedPagingCustomerOrders?$expand=Orders";
        var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        var client = CreateClient();

        // Act
        var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Contains("/prefix/UntypedPagingCustomerOrders/1/Orders?$skip=2", content);
        Assert.Contains("/prefix/UntypedPagingCustomerOrders/2/Orders?$skip=2", content);
        Assert.Contains("/prefix/UntypedPagingCustomerOrders/3/Orders?$skip=2", content);
    }

    [Fact]
    public async Task VerifyExpectedNextLinksGeneratedForNonContainedNavigationPropertyAsODataPathSegment()
    {
        // Arrange
        var requestUri = "/prefix/NoContainmentPagingCustomers/2/Orders?$expand=Items";
        var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        var client = CreateClient();

        // Act
        var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Contains("/prefix/NoContainmentPagingOrders/4/Items?$skip=2", content);
        Assert.Contains("/prefix/NoContainmentPagingOrders/5/Items?$skip=2", content);
        Assert.Contains("/prefix/NoContainmentPagingCustomers/2/Orders?$expand=Items&$skip=2", content);
    }

    [Fact]
    public async Task VerifyExpectedNextLinksGeneratedForContainedNavigationPropertyDeclaredOnDerivedType()
    {
        // Arrange
        var extendedMenuTypeName = typeof(ContainmentPagingExtendedMenu).FullName;
        var extendedTabTypeName = typeof(ContainedPagingExtendedTab).FullName;
        var extendedItemTypeName = typeof(ContainedPagingExtendedItem).FullName;
        var menusResourcePath = "/prefix/ContainmentPagingMenus";
        var menu1ResourcePath = $"/prefix/ContainmentPagingMenus/1/{extendedMenuTypeName}";
        var menu2ResourcePath = $"/prefix/ContainmentPagingMenus/2/{extendedMenuTypeName}";

        var requestUri = $"{menusResourcePath}?$expand={extendedMenuTypeName}/Tabs($expand={extendedTabTypeName}/Items($expand={extendedItemTypeName}/Notes))";
        var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        var client = CreateClient();

        // Act
        var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Contains($"{menu1ResourcePath}/Tabs/1/{extendedTabTypeName}/Items/1/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{menu1ResourcePath}/Tabs/1/{extendedTabTypeName}/Items/2/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{menu1ResourcePath}/Tabs/1/{extendedTabTypeName}/Items?$expand={extendedItemTypeName}%2FNotes&$skip=2", content);
        Assert.Contains($"{menu1ResourcePath}/Tabs/2/{extendedTabTypeName}/Items/4/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{menu1ResourcePath}/Tabs/2/{extendedTabTypeName}/Items/5/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{menu1ResourcePath}/Tabs/2/{extendedTabTypeName}/Items?$expand={extendedItemTypeName}%2FNotes&$skip=2", content);
        Assert.Contains($"{menu1ResourcePath}/Tabs?$expand={extendedTabTypeName}%2FItems%28%24expand%3D{extendedItemTypeName}%2FNotes%29&$skip=2", content);

        Assert.Contains($"{menu2ResourcePath}/Tabs/4/{extendedTabTypeName}/Items/10/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{menu2ResourcePath}/Tabs/4/{extendedTabTypeName}/Items/11/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{menu2ResourcePath}/Tabs/4/{extendedTabTypeName}/Items?$expand={extendedItemTypeName}%2FNotes&$skip=2", content);
        Assert.Contains($"{menu2ResourcePath}/Tabs/5/{extendedTabTypeName}/Items/13/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{menu2ResourcePath}/Tabs/5/{extendedTabTypeName}/Items/14/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{menu2ResourcePath}/Tabs/5/{extendedTabTypeName}/Items?$expand={extendedItemTypeName}%2FNotes&$skip=2", content);
        Assert.Contains($"{menu2ResourcePath}/Tabs?$expand={extendedTabTypeName}%2FItems%28%24expand%3D{extendedItemTypeName}%2FNotes%29&$skip=2", content);
    }

    [Fact]
    public async Task VerifyExpectedNextLinksGeneratedForContainedNavigationPropertyDeclaredOnDerivedTypeAsODataPathSegment()
    {
        // Arrange
        var extendedMenuTypeName = typeof(ContainmentPagingExtendedMenu).FullName;
        var extendedTabTypeName = typeof(ContainedPagingExtendedTab).FullName;
        var extendedItemTypeName = typeof(ContainedPagingExtendedItem).FullName;
        var menu1ResourcePath = $"/prefix/ContainmentPagingMenus/1/{extendedMenuTypeName}";

        var requestUri = $"{menu1ResourcePath}/Tabs?$expand={extendedTabTypeName}/Items($expand={extendedItemTypeName}/Notes)";
        var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        var client = CreateClient();

        // Act
        var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Contains($"{menu1ResourcePath}/Tabs/1/{extendedTabTypeName}/Items/1/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{menu1ResourcePath}/Tabs/1/{extendedTabTypeName}/Items/2/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{menu1ResourcePath}/Tabs/1/{extendedTabTypeName}/Items?$expand={extendedItemTypeName}%2FNotes&$skip=2", content);
        Assert.Contains($"{menu1ResourcePath}/Tabs/2/{extendedTabTypeName}/Items/4/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{menu1ResourcePath}/Tabs/2/{extendedTabTypeName}/Items/5/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{menu1ResourcePath}/Tabs/2/{extendedTabTypeName}/Items?$expand={extendedItemTypeName}%2FNotes&$skip=2", content);
        Assert.Contains($"{menu1ResourcePath}/Tabs?$expand={extendedTabTypeName}%2FItems%28%24expand%3D{extendedItemTypeName}%2FNotes%29&$skip=2", content);
    }

    [Fact]
    public async Task VerifyExpectedNextLinksGeneratedForContainedNavigationPropertyDeclaredOnDerivedTypeInSingletonScenario()
    {
        // Arrange
        var extendedMenuTypeName = typeof(ContainmentPagingExtendedMenu).FullName;
        var extendedTabTypeName = typeof(ContainedPagingExtendedTab).FullName;
        var extendedItemTypeName = typeof(ContainedPagingExtendedItem).FullName;
        var ribbonResourcePath = $"/prefix/ContainmentPagingRibbon";

        var requestUri = $"{ribbonResourcePath}?$expand={extendedMenuTypeName}/Tabs($expand={extendedTabTypeName}/Items($expand={extendedItemTypeName}/Notes))";
        var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        var client = CreateClient();

        // Act
        var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Contains($"{ribbonResourcePath}/{extendedMenuTypeName}/Tabs/1/{extendedTabTypeName}/Items/1/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{ribbonResourcePath}/{extendedMenuTypeName}/Tabs/1/{extendedTabTypeName}/Items/2/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{ribbonResourcePath}/{extendedMenuTypeName}/Tabs/1/{extendedTabTypeName}/Items?$expand={extendedItemTypeName}%2FNotes&$skip=2", content);
        Assert.Contains($"{ribbonResourcePath}/{extendedMenuTypeName}/Tabs/2/{extendedTabTypeName}/Items/4/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{ribbonResourcePath}/{extendedMenuTypeName}/Tabs/2/{extendedTabTypeName}/Items/5/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{ribbonResourcePath}/{extendedMenuTypeName}/Tabs/2/{extendedTabTypeName}/Items?$expand={extendedItemTypeName}%2FNotes&$skip=2", content);
        Assert.Contains($"{ribbonResourcePath}/{extendedMenuTypeName}/Tabs?$expand={extendedTabTypeName}%2FItems%28%24expand%3D{extendedItemTypeName}%2FNotes%29&$skip=2", content);
    }

    [Fact]
    public async Task VerifyExpectedNextLinksGeneratedForContainedNavigationPropertyDeclaredOnDerivedTypeAsODataPathSegmentInSingletonScenario()
    {
        // Arrange
        var extendedMenuTypeName = typeof(ContainmentPagingExtendedMenu).FullName;
        var extendedTabTypeName = typeof(ContainedPagingExtendedTab).FullName;
        var extendedItemTypeName = typeof(ContainedPagingExtendedItem).FullName;
        var ribbonResourcePath = $"/prefix/ContainmentPagingRibbon/{extendedMenuTypeName}";

        var requestUri = $"{ribbonResourcePath}/Tabs?$expand={extendedTabTypeName}/Items($expand={extendedItemTypeName}/Notes)";
        var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        var client = CreateClient();

        // Act
        var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Contains($"{ribbonResourcePath}/Tabs/1/{extendedTabTypeName}/Items/1/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{ribbonResourcePath}/Tabs/1/{extendedTabTypeName}/Items/2/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{ribbonResourcePath}/Tabs/1/{extendedTabTypeName}/Items?$expand={extendedItemTypeName}%2FNotes&$skip=2", content);
        Assert.Contains($"{ribbonResourcePath}/Tabs/2/{extendedTabTypeName}/Items/4/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{ribbonResourcePath}/Tabs/2/{extendedTabTypeName}/Items/5/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"{ribbonResourcePath}/Tabs/2/{extendedTabTypeName}/Items?$expand={extendedItemTypeName}%2FNotes&$skip=2", content);
        Assert.Contains($"{ribbonResourcePath}/Tabs?$expand={extendedTabTypeName}%2FItems%28%24expand%3D{extendedItemTypeName}%2FNotes%29&$skip=2", content);
    }

    [Fact]
    public async Task VerifyExpectedNextLinksGeneratedForNonContainedNavigationPropertyDeclaredOnDerivedType()
    {
        // Arrange
        var extendedMenuTypeName = typeof(ContainmentPagingExtendedMenu).FullName;
        var extendedPanelTypeName = typeof(ContainmentPagingExtendedPanel).FullName;
        var extendedItemTypeName = typeof(ContainedPagingExtendedItem).FullName;
        var menusResourcePath = $"/prefix/ContainmentPagingMenus";
        var menu1ResourcePath = $"/prefix/ContainmentPagingMenus/1/{extendedMenuTypeName}";
        var menu2ResourcePath = $"/prefix/ContainmentPagingMenus/2/{extendedMenuTypeName}";

        var requestUri = $"{menusResourcePath}?$expand={extendedMenuTypeName}/Panels($expand={extendedPanelTypeName}/Items($expand={extendedItemTypeName}/Notes))";
        var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        var client = CreateClient();

        // Act
        var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Contains($"/prefix/ContainmentPagingPanels/1/{extendedPanelTypeName}/Items/1/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"/prefix/ContainmentPagingPanels/1/{extendedPanelTypeName}/Items/2/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"/prefix/ContainmentPagingPanels/1/{extendedPanelTypeName}/Items?$expand={extendedItemTypeName}%2FNotes&$skip=2", content);
        Assert.Contains($"/prefix/ContainmentPagingPanels/2/{extendedPanelTypeName}/Items/4/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"/prefix/ContainmentPagingPanels/2/{extendedPanelTypeName}/Items/5/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"/prefix/ContainmentPagingPanels/2/{extendedPanelTypeName}/Items?$expand={extendedItemTypeName}%2FNotes&$skip=2", content);
        Assert.Contains($"{menu1ResourcePath}/Panels?$expand={extendedPanelTypeName}%2FItems%28%24expand%3D{extendedItemTypeName}%2FNotes%29&$skip=2", content);

        Assert.Contains($"/prefix/ContainmentPagingPanels/4/{extendedPanelTypeName}/Items/10/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"/prefix/ContainmentPagingPanels/4/{extendedPanelTypeName}/Items/11/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"/prefix/ContainmentPagingPanels/4/{extendedPanelTypeName}/Items?$expand={extendedItemTypeName}%2FNotes&$skip=2", content);
        Assert.Contains($"/prefix/ContainmentPagingPanels/5/{extendedPanelTypeName}/Items/13/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"/prefix/ContainmentPagingPanels/5/{extendedPanelTypeName}/Items/14/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"/prefix/ContainmentPagingPanels/5/{extendedPanelTypeName}/Items?$expand={extendedItemTypeName}%2FNotes&$skip=2", content);
        Assert.Contains($"{menu2ResourcePath}/Panels?$expand={extendedPanelTypeName}%2FItems%28%24expand%3D{extendedItemTypeName}%2FNotes%29&$skip=2", content);
    }

    [Fact]
    public async Task VerifyExpectedNextLinksGeneratedForNonContainedNavigationPropertyDeclaredOnDerivedTypeAsODataPathSegment()
    {
        // Arrange
        var extendedMenuTypeName = typeof(ContainmentPagingExtendedMenu).FullName;
        var extendedPanelTypeName = typeof(ContainmentPagingExtendedPanel).FullName;
        var extendedItemTypeName = typeof(ContainedPagingExtendedItem).FullName;
        var menu1ResourcePath = $"/prefix/ContainmentPagingMenus/1/{extendedMenuTypeName}";

        var requestUri = $"{menu1ResourcePath}/Panels?$expand={extendedPanelTypeName}/Items($expand={extendedItemTypeName}/Notes)";
        var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        var client = CreateClient();

        // Act
        var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Contains($"/prefix/ContainmentPagingPanels/1/{extendedPanelTypeName}/Items/1/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"/prefix/ContainmentPagingPanels/1/{extendedPanelTypeName}/Items/2/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"/prefix/ContainmentPagingPanels/1/{extendedPanelTypeName}/Items?$expand={extendedItemTypeName}%2FNotes&$skip=2", content);
        Assert.Contains($"/prefix/ContainmentPagingPanels/2/{extendedPanelTypeName}/Items/4/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"/prefix/ContainmentPagingPanels/2/{extendedPanelTypeName}/Items/5/{extendedItemTypeName}/Notes?$skip=2", content);
        Assert.Contains($"/prefix/ContainmentPagingPanels/2/{extendedPanelTypeName}/Items?$expand={extendedItemTypeName}%2FNotes&$skip=2", content);
        Assert.Contains($"{menu1ResourcePath}/Panels?$expand={extendedPanelTypeName}%2FItems%28%24expand%3D{extendedItemTypeName}%2FNotes%29&$skip=2", content);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?$select=Tags,Categories,Locations")]
    public async Task VerifyServerSidePagingNotAppliedToNonEntityCollections(string url)
    {
        // Arrange
        var requestUri = $"/prefix/CollectionPagingCustomers{url}";
        var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        var client = CreateClient();

        // Act
        var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsObject<JObject>();

        // Assert
        var pageResult = content.GetValue("value") as JArray;
        Assert.NotNull(pageResult);
        Assert.Equal(2, pageResult.Count);

        foreach (JObject item in pageResult)
        {
            var tags = item.GetValue("Tags") as JArray;
            Assert.NotNull(tags);
            Assert.Equal(3, tags.Count);

            var categories = item.GetValue("Categories") as JArray;
            Assert.NotNull(categories);
            Assert.Equal(3, categories.Count);

            var locations = item.GetValue("Locations") as JArray;
            Assert.NotNull(locations);
            Assert.Equal(3, locations.Count);
        }
    }

    [Fact]
    public async Task VerifyClientSidePagingAppliedToNonEntityCollections()
    {
        // Arrange
        var requestUri = "/prefix/CollectionPagingCustomers?$select=Tags($skip=1;$top=1),Categories($skip=1;$top=1),Locations($skip=1;$top=1)";
        var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        var client = CreateClient();

        // Act
        var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsObject<JObject>();

        // Assert
        var pageResult = content.GetValue("value") as JArray;
        Assert.NotNull(pageResult);
        Assert.Equal(2, pageResult.Count);

        JObject page;
        string tag;
        CollectionPagingCategory? category;
        CollectionPagingLocation location;

        page = pageResult[0] as JObject;
        tag = Assert.Single(page.GetValue("Tags")).ToObject<string>();
        category = Assert.Single(page.GetValue("Categories")).ToObject<CollectionPagingCategory?>();
        location = Assert.Single(page.GetValue("Locations")).ToObject<CollectionPagingLocation>();

        Assert.Equal("Gen-Z", tag);
        Assert.Equal(CollectionPagingCategory.Wholesaler, category);
        Assert.NotNull(location);
        Assert.Equal("Street 12", location.Street);

        page = pageResult[1] as JObject;
        tag = Assert.Single(page.GetValue("Tags")).ToObject<string>();
        category = Assert.Single(page.GetValue("Categories")).ToObject<CollectionPagingCategory?>();
        location = Assert.Single(page.GetValue("Locations")).ToObject<CollectionPagingLocation>();

        Assert.Equal("Gen-Z", tag);
        Assert.Equal(CollectionPagingCategory.Wholesaler, category);
        Assert.NotNull(location);
        Assert.Equal("Street 22", location.Street);
    }
}

public class SkipTokenPagingTests : WebApiTestBase<SkipTokenPagingTests>
{
    public SkipTokenPagingTests(WebApiTestFixture<SkipTokenPagingTests> fixture)
        : base(fixture)
    {
    }

    // following the Fixture convention.
    protected static void UpdateConfigureServices(IServiceCollection services)
    {
        IEdmModel model = GetEdmModel();
        services.ConfigureControllers(
            typeof(SkipTokenPagingS1CustomersController),
            typeof(SkipTokenPagingS2CustomersController),
            typeof(SkipTokenPagingS3CustomersController),
            typeof(SkipTokenPagingS4CustomersController));
        services.AddControllers().AddOData(opt => opt.Expand().OrderBy().SkipToken().AddRouteComponents("{a}", model));
    }

    protected static IEdmModel GetEdmModel()
    {
        ODataModelBuilder builder = new ODataConventionModelBuilder();
        builder.EntitySet<SkipTokenPagingCustomer>("SkipTokenPagingS1Customers");
        builder.EntitySet<SkipTokenPagingCustomer>("SkipTokenPagingS2Customers");
        builder.EntitySet<SkipTokenPagingCustomer>("SkipTokenPagingS3Customers");
        builder.EntitySet<SkipTokenPagingCustomer>("SkipTokenPagingS4Customers");

        return builder.GetEdmModel();
    }

    [Theory]
    [InlineData("")]
    [InlineData("%20")]
    public async Task EmptySkipToken_ReturnsBadRequest(string skipToken)
    {
        // Arrange
        HttpClient client = CreateClient();
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, "/prefix/SkipTokenPagingS1Customers?$skiptoken=" + skipToken);

        // Act
        HttpResponseMessage response = await client.SendAsync(request);
        string content = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("The value for OData query '$skiptoken' cannot be empty.", content);
    }

    [Fact]
    public async Task VerifySkipTokenPagingOrderedByNullableProperty()
    {
        HttpClient client = CreateClient();
        HttpRequestMessage request;
        HttpResponseMessage response;
        JObject content;
        JArray pageResult;

        // NOTE: Using a loop in this test (as opposed to parameterized tests using xunit Theory attribute)
        // is intentional. The next-link in one response is used in the next request
        // so we need to control the execution order (unlike Theory attribute where order is random)
        var skipTokenTestData = new List<(int, decimal?, int, decimal?)>
        {
            (1, null, 3, null),
            (5, null, 2, 2),
            (7, 5, 9, 25),
            (4, 30, 6, 35)
        };

        string requestUri = "/prefix/SkipTokenPagingS1Customers?$orderby=CreditLimit";

        foreach (var testData in skipTokenTestData)
        {
            int idAt0 = testData.Item1;
            decimal? creditLimitAt0 = testData.Item2;
            int idAt1 = testData.Item3;
            decimal? creditLimitAt1 = testData.Item4;

            // Arrange
            request = new HttpRequestMessage(HttpMethod.Get, requestUri);
            string skipToken = string.Concat("$skiptoken=CreditLimit-", creditLimitAt1 != null ? creditLimitAt1.ToString() : "null", ",Id-", idAt1);

            // Act
            response = await client.SendAsync(request);
            content = await response.Content.ReadAsObject<JObject>();

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            pageResult = content["value"] as JArray;
            Assert.NotNull(pageResult);
            Assert.Equal(2, pageResult.Count);
            Assert.Equal(idAt0, (pageResult[0] as JObject)["Id"].ToObject<int>());
            Assert.Equal(creditLimitAt0, (pageResult[0] as JObject)["CreditLimit"].ToObject<decimal?>());
            Assert.Equal(idAt1, (pageResult[1] as JObject)["Id"].ToObject<int>());
            Assert.Equal(creditLimitAt1, (pageResult[1] as JObject)["CreditLimit"].ToObject<decimal?>());

            string nextPageLink = content["@odata.nextLink"].ToObject<string>();
            Assert.NotNull(nextPageLink);
            Assert.EndsWith("/prefix/SkipTokenPagingS1Customers?$orderby=CreditLimit&" + skipToken, nextPageLink);

            requestUri = nextPageLink;
        }

        // Fetch last page
        request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        response = await client.SendAsync(request);

        content = await response.Content.ReadAsObject<JObject>();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        pageResult = content["value"] as JArray;
        Assert.NotNull(pageResult);
        Assert.Single(pageResult);
        Assert.Equal(8, (pageResult[0] as JObject)["Id"].ToObject<int>());
        Assert.Equal(50, (pageResult[0] as JObject)["CreditLimit"].ToObject<decimal?>());
        Assert.Null(content.GetValue("@odata.nextLink"));
    }

    [Fact]
    public async Task VerifySkipTokenPagingOrderedByNullablePropertyDescending()
    {
        HttpClient client = CreateClient();
        HttpRequestMessage request;
        HttpResponseMessage response;
        JObject content;
        JArray pageResult;

        // NOTE: Using a loop in this test (as opposed to parameterized tests using xunit Theory attribute)
        // is intentional. The next-link in one response is used in the next request
        // so we need to control the execution order (unlike Theory attribute where order is random)
        var skipTokenTestData = new List<(int, decimal?)>
        {
            (6, 35),
            (9, 25),
            (2, 2),
            (3, null)
        };

        string requestUri = "/prefix/SkipTokenPagingS1Customers?$orderby=CreditLimit desc";

        foreach (var testData in skipTokenTestData)
        {
            int idAt1 = testData.Item1;
            decimal? creditLimitAt1 = testData.Item2;

            // Arrange
            request = new HttpRequestMessage(HttpMethod.Get, requestUri);
            string skipToken = string.Concat("$skiptoken=CreditLimit-", creditLimitAt1 != null ? creditLimitAt1.ToString() : "null", ",Id-", idAt1);

            // Act
            response = await client.SendAsync(request);
            content = await response.Content.ReadAsObject<JObject>();

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            pageResult = content["value"] as JArray;
            Assert.NotNull(pageResult);
            Assert.Equal(2, pageResult.Count);
            Assert.Equal(idAt1, (pageResult[1] as JObject)["Id"].ToObject<int>());
            Assert.Equal(creditLimitAt1, (pageResult[1] as JObject)["CreditLimit"].ToObject<decimal?>());

            string nextPageLink = content["@odata.nextLink"].ToObject<string>();
            Assert.NotNull(nextPageLink);
            Assert.EndsWith("/prefix/SkipTokenPagingS1Customers?$orderby=CreditLimit%20desc&" + skipToken, nextPageLink);

            requestUri = nextPageLink;
        }

        // Fetch last page
        request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        response = await client.SendAsync(request);

        content = await response.Content.ReadAsObject<JObject>();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        pageResult = content["value"] as JArray;
        Assert.NotNull(pageResult);
        Assert.Single(pageResult);
        Assert.Equal(5, (pageResult[0] as JObject)["Id"].ToObject<int>());
        Assert.Null((pageResult[0] as JObject)["CreditLimit"].ToObject<decimal?>());
        Assert.Null(content.GetValue("@odata.nextLink"));
    }

    [Fact]
    public async Task VerifySkipTokenPagingOrderedByNonNullablePropertyThenByNullableProperty()
    {
        HttpClient client = CreateClient();
        HttpRequestMessage request;
        HttpResponseMessage response;
        JObject content;
        JArray pageResult;

        // NOTE: Using a loop in this test (as opposed to parameterized tests using xunit Theory attribute)
        // is intentional. The next-link in one response is used in the next request
        // so we need to control the execution order (unlike Theory attribute where order is random)
        var skipTokenTestData = new List<(int, string, decimal?)>
        {
            (2, "B", null),
            (6, "C", null),
            (11, "F", 35),
        };

        string requestUri = "/prefix/SkipTokenPagingS2Customers?$orderby=Grade,CreditLimit";

        foreach (var testData in skipTokenTestData)
        {
            int idAt3 = testData.Item1;
            string gradeAt3 = testData.Item2;
            decimal? creditLimitAt3 = testData.Item3;

            // Arrange
            request = new HttpRequestMessage(HttpMethod.Get, requestUri);
            string skipToken = string.Concat("$skiptoken=Grade-%27", gradeAt3, "%27,CreditLimit-", creditLimitAt3 != null ? creditLimitAt3.ToString() : "null", ",Id-", idAt3);

            // Act
            response = await client.SendAsync(request);
            content = await response.Content.ReadAsObject<JObject>();

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            pageResult = content["value"] as JArray;
            Assert.NotNull(pageResult);
            Assert.Equal(4, pageResult.Count);
            Assert.Equal(idAt3, (pageResult[3] as JObject)["Id"].ToObject<int>());
            Assert.Equal(gradeAt3, (pageResult[3] as JObject)["Grade"].ToObject<string>());
            Assert.Equal(creditLimitAt3, (pageResult[3] as JObject)["CreditLimit"].ToObject<decimal?>());

            string nextPageLink = content["@odata.nextLink"].ToObject<string>();
            Assert.NotNull(nextPageLink);
            Assert.EndsWith("/prefix/SkipTokenPagingS2Customers?$orderby=Grade%2CCreditLimit&" + skipToken, nextPageLink);

            requestUri = nextPageLink;
        }

        // Fetch last page
        request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        response = await client.SendAsync(request);

        content = await response.Content.ReadAsObject<JObject>();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        pageResult = content["value"] as JArray;
        Assert.NotNull(pageResult);
        Assert.Single(pageResult);
        Assert.Equal(13, (pageResult[0] as JObject)["Id"].ToObject<int>());
        Assert.Equal("F", (pageResult[0] as JObject)["Grade"].ToObject<string>());
        Assert.Equal(55, (pageResult[0] as JObject)["CreditLimit"].ToObject<decimal?>());
        Assert.Null(content.GetValue("@odata.nextLink"));
    }

    [Fact]
    public async Task VerifySkipTokenPagingOrderedByNullablePropertyThenByNonNullableProperty()
    {
        HttpClient client = CreateClient();
        HttpRequestMessage request;
        HttpResponseMessage response;
        JObject content;
        JArray pageResult;

        // NOTE: Using a loop in this test (as opposed to parameterized tests using xunit Theory attribute)
        // is intentional. The next-link in one response is used in the next request
        // so we need to control the execution order (unlike Theory attribute where order is random)
        var skipTokenTestData = new List<(int, string, decimal?)>
        {
            (6, "C", null),
            (5, "A", 30),
            (10, "D", 50),
        };

        string requestUri = "/prefix/SkipTokenPagingS2Customers?$orderby=CreditLimit,Grade";

        foreach (var testData in skipTokenTestData)
        {
            int idAt3 = testData.Item1;
            string gradeAt3 = testData.Item2;
            decimal? creditLimitAt3 = testData.Item3;

            // Arrange
            request = new HttpRequestMessage(HttpMethod.Get, requestUri);
            string skipToken = string.Concat("$skiptoken=CreditLimit-", creditLimitAt3 != null ? creditLimitAt3.ToString() : "null", ",Grade-%27", gradeAt3, "%27", ",Id-", idAt3);

            // Act
            response = await client.SendAsync(request);
            content = await response.Content.ReadAsObject<JObject>();

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            pageResult = content["value"] as JArray;
            Assert.NotNull(pageResult);
            Assert.Equal(4, pageResult.Count);
            Assert.Equal(idAt3, (pageResult[3] as JObject)["Id"].ToObject<int>());
            Assert.Equal(gradeAt3, (pageResult[3] as JObject)["Grade"].ToObject<string>());
            Assert.Equal(creditLimitAt3, (pageResult[3] as JObject)["CreditLimit"].ToObject<decimal?>());

            string nextPageLink = content["@odata.nextLink"].ToObject<string>();
            Assert.NotNull(nextPageLink);
            Assert.EndsWith("/prefix/SkipTokenPagingS2Customers?$orderby=CreditLimit%2CGrade&" + skipToken, nextPageLink);

            requestUri = nextPageLink;
        }

        // Fetch last page
        request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        response = await client.SendAsync(request);

        content = await response.Content.ReadAsObject<JObject>();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        pageResult = content["value"] as JArray;
        Assert.NotNull(pageResult);
        Assert.Single(pageResult);
        Assert.Equal(13, (pageResult[0] as JObject)["Id"].ToObject<int>());
        Assert.Equal("F", (pageResult[0] as JObject)["Grade"].ToObject<string>());
        Assert.Equal(55, (pageResult[0] as JObject)["CreditLimit"].ToObject<decimal?>());
        Assert.Null(content.GetValue("@odata.nextLink"));
    }

    [Fact]
    public async Task VerifySkipTokenPagingOrderedByNullableDateTimeProperty()
    {
        HttpClient client = CreateClient();
        HttpRequestMessage request;
        HttpResponseMessage response;
        JObject content;
        JArray pageResult;

        // NOTE: Using a loop in this test (as opposed to parameterized tests using xunit Theory attribute)
        // is intentional. The next-link in one response is used in the next request
        // so we need to control the execution order (unlike Theory attribute where order is random)
        var skipTokenTestData = new List<(int, DateTime?, int, DateTime?)>
        {
            (1, null, 3, null),
            (5, null, 2, new DateTime(2023, 1, 2)),
            (7, new DateTime(2023, 1, 5), 9, new DateTime(2023, 1, 25)),
            (4, new DateTime(2023, 1, 30), 6, new DateTime(2023, 2, 4))
        };

        string requestUri = "/prefix/SkipTokenPagingS3Customers?$orderby=CustomerSince";

        foreach (var testData in skipTokenTestData)
        {
            int idAt0 = testData.Item1;
            DateTime? customerSinceAt0 = testData.Item2;
            int idAt1 = testData.Item3;
            DateTime? customerSinceAt1 = testData.Item4;

            // Arrange
            request = new HttpRequestMessage(HttpMethod.Get, requestUri);
            string skipTokenStart = string.Concat(
                "$skiptoken=CustomerSince-",
                customerSinceAt1 != null ? customerSinceAt1.Value.ToString("yyyy-MM-dd") : "null");
            string skipTokenEnd = string.Concat(",Id-", idAt1);

            // Act
            response = await client.SendAsync(request);
            content = await response.Content.ReadAsObject<JObject>();

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            pageResult = content["value"] as JArray;
            Assert.NotNull(pageResult);
            Assert.Equal(2, pageResult.Count);
            Assert.Equal(idAt0, (pageResult[0] as JObject)["Id"].ToObject<int>());
            Assert.Equal(customerSinceAt0, (pageResult[0] as JObject)["CustomerSince"].ToObject<DateTime?>());
            Assert.Equal(idAt1, (pageResult[1] as JObject)["Id"].ToObject<int>());
            Assert.Equal(customerSinceAt1, (pageResult[1] as JObject)["CustomerSince"].ToObject<DateTime?>());

            string nextPageLink = content["@odata.nextLink"].ToObject<string>();
            Assert.NotNull(nextPageLink);
            Assert.Contains("/prefix/SkipTokenPagingS3Customers?$orderby=CustomerSince&" + skipTokenStart, nextPageLink);
            Assert.EndsWith(skipTokenEnd, nextPageLink);

            requestUri = nextPageLink;
        }

        // Fetch last page
        request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        response = await client.SendAsync(request);

        content = await response.Content.ReadAsObject<JObject>();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        pageResult = content["value"] as JArray;
        Assert.NotNull(pageResult);
        Assert.Single(pageResult);
        Assert.Equal(8, (pageResult[0] as JObject)["Id"].ToObject<int>());
        Assert.Equal(new DateTime(2023, 2, 19), (pageResult[0] as JObject)["CustomerSince"].ToObject<DateTime?>());
        Assert.Null(content.GetValue("@odata.nextLink"));
    }

    [Fact]
    public async Task VerifySkipTokenPagingOrderedByNullableDateTimePropertyDescending()
    {
        HttpClient client = CreateClient();
        HttpRequestMessage request;
        HttpResponseMessage response;
        JObject content;
        JArray pageResult;

        // NOTE: Using a loop in this test (as opposed to parameterized tests using xunit Theory attribute)
        // is intentional. The next-link in one response is used in the next request
        // so we need to control the execution order (unlike Theory attribute where order is random)
        var skipTokenTestData = new List<(int, DateTime?)>
        {
            (6, new DateTime(2023, 2, 4)),
            (9, new DateTime(2023, 1, 25)),
            (2, new DateTime(2023, 1, 2)),
            (3, null)
        };

        string requestUri = "/prefix/SkipTokenPagingS3Customers?$orderby=CustomerSince desc";

        foreach (var testData in skipTokenTestData)
        {
            int idAt1 = testData.Item1;
            DateTime? customerSinceAt1 = testData.Item2;

            // Arrange
            request = new HttpRequestMessage(HttpMethod.Get, requestUri);
            string skipTokenStart = string.Concat(
                "$skiptoken=CustomerSince-",
                customerSinceAt1 != null ? customerSinceAt1.Value.ToString("yyyy-MM-dd") : "null");
            string skipTokenEnd = string.Concat(",Id-", idAt1);

            // Act
            response = await client.SendAsync(request);
            content = await response.Content.ReadAsObject<JObject>();

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            pageResult = content["value"] as JArray;
            Assert.NotNull(pageResult);
            Assert.Equal(2, pageResult.Count);
            Assert.Equal(idAt1, (pageResult[1] as JObject)["Id"].ToObject<int>());
            Assert.Equal(customerSinceAt1, (pageResult[1] as JObject)["CustomerSince"].ToObject<DateTime?>());

            string nextPageLink = content["@odata.nextLink"].ToObject<string>();
            Assert.NotNull(nextPageLink);
            Assert.Contains("/prefix/SkipTokenPagingS3Customers?$orderby=CustomerSince%20desc&" + skipTokenStart, nextPageLink);
            Assert.EndsWith(skipTokenEnd, nextPageLink);

            requestUri = nextPageLink;
        }

        // Fetch last page
        request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        response = await client.SendAsync(request);

        content = await response.Content.ReadAsObject<JObject>();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        pageResult = content["value"] as JArray;
        Assert.NotNull(pageResult);
        Assert.Single(pageResult);
        Assert.Equal(5, (pageResult[0] as JObject)["Id"].ToObject<int>());
        Assert.Null((pageResult[0] as JObject)["CustomerSince"].ToObject<DateTime?>());
        Assert.Null(content.GetValue("@odata.nextLink"));
    }

    public static TheoryData<string, int, bool?, int, bool?> NullableBoolAscendingPageData =>
        new TheoryData<string, int, bool?, int, bool?>
        {
            { "/prefix/SkipTokenPagingS4Customers?$orderby=IsVerified", 1, null, 3, null },
            { "/prefix/SkipTokenPagingS4Customers?$orderby=IsVerified&$skiptoken=IsVerified-null,Id-3", 5, null, 2, false },
            { "/prefix/SkipTokenPagingS4Customers?$orderby=IsVerified&$skiptoken=IsVerified-false,Id-2", 7, false, 4, true },
            { "/prefix/SkipTokenPagingS4Customers?$orderby=IsVerified&$skiptoken=IsVerified-true,Id-4", 6, true, 8, true },
        };

    [Theory]
    [MemberData(nameof(NullableBoolAscendingPageData))]
    public async Task VerifySkipTokenPagingOrderedByNullableBoolProperty(string requestUri, int idAt0, bool? isVerifiedAt0, int idAt1, bool? isVerifiedAt1)
    {
        HttpClient client = CreateClient();
        HttpResponseMessage response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, requestUri));
        JObject content = await response.Content.ReadAsObject<JObject>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JArray pageResult = content["value"] as JArray;
        Assert.NotNull(pageResult);
        Assert.Equal(2, pageResult.Count);
        Assert.Equal(idAt0, (pageResult[0] as JObject)["Id"].ToObject<int>());
        Assert.Equal(isVerifiedAt0, (pageResult[0] as JObject)["IsVerified"].ToObject<bool?>());
        Assert.Equal(idAt1, (pageResult[1] as JObject)["Id"].ToObject<int>());
        Assert.Equal(isVerifiedAt1, (pageResult[1] as JObject)["IsVerified"].ToObject<bool?>());

        string expectedSkipToken = "$skiptoken=IsVerified-" +
            (isVerifiedAt1 != null ? isVerifiedAt1.Value.ToString().ToLowerInvariant() : "null") +
            ",Id-" + idAt1;
        string nextPageLink = content["@odata.nextLink"].ToObject<string>();
        Assert.NotNull(nextPageLink);
        Assert.EndsWith("/prefix/SkipTokenPagingS4Customers?$orderby=IsVerified&" + expectedSkipToken, nextPageLink);
    }

    [Fact]
    public async Task VerifySkipTokenPagingOrderedByNullableBoolProperty_LastPage()
    {
        HttpClient client = CreateClient();
        HttpResponseMessage response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get,
            "/prefix/SkipTokenPagingS4Customers?$orderby=IsVerified&$skiptoken=IsVerified-true,Id-8"));
        JObject content = await response.Content.ReadAsObject<JObject>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JArray pageResult = content["value"] as JArray;
        Assert.NotNull(pageResult);
        Assert.Single(pageResult);
        Assert.Equal(9, (pageResult[0] as JObject)["Id"].ToObject<int>());
        Assert.True((pageResult[0] as JObject)["IsVerified"].ToObject<bool?>());
        Assert.Null(content.GetValue("@odata.nextLink"));
    }

    public static TheoryData<string, int, bool?> NullableBoolDescendingPageData =>
        new TheoryData<string, int, bool?>
        {
            { "/prefix/SkipTokenPagingS4Customers?$orderby=IsVerified%20desc", 6, true },
            { "/prefix/SkipTokenPagingS4Customers?$orderby=IsVerified%20desc&$skiptoken=IsVerified-true,Id-6", 9, true },
            { "/prefix/SkipTokenPagingS4Customers?$orderby=IsVerified%20desc&$skiptoken=IsVerified-true,Id-9", 7, false },
            { "/prefix/SkipTokenPagingS4Customers?$orderby=IsVerified%20desc&$skiptoken=IsVerified-false,Id-7", 3, null },
        };

    [Theory]
    [MemberData(nameof(NullableBoolDescendingPageData))]
    public async Task VerifySkipTokenPagingOrderedByNullableBoolPropertyDescending(string requestUri, int idAt1, bool? isVerifiedAt1)
    {
        HttpClient client = CreateClient();
        HttpResponseMessage response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, requestUri));
        JObject content = await response.Content.ReadAsObject<JObject>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JArray pageResult = content["value"] as JArray;
        Assert.NotNull(pageResult);
        Assert.Equal(2, pageResult.Count);
        Assert.Equal(idAt1, (pageResult[1] as JObject)["Id"].ToObject<int>());
        Assert.Equal(isVerifiedAt1, (pageResult[1] as JObject)["IsVerified"].ToObject<bool?>());

        string expectedSkipToken = "$skiptoken=IsVerified-" +
            (isVerifiedAt1 != null ? isVerifiedAt1.Value.ToString().ToLowerInvariant() : "null") +
            ",Id-" + idAt1;
        string nextPageLink = content["@odata.nextLink"].ToObject<string>();
        Assert.NotNull(nextPageLink);
        Assert.EndsWith("/prefix/SkipTokenPagingS4Customers?$orderby=IsVerified%20desc&" + expectedSkipToken, nextPageLink);
    }

    [Fact]
    public async Task VerifySkipTokenPagingOrderedByNullableBoolPropertyDescending_LastPage()
    {
        HttpClient client = CreateClient();
        HttpResponseMessage response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get,
            "/prefix/SkipTokenPagingS4Customers?$orderby=IsVerified%20desc&$skiptoken=IsVerified-null,Id-3"));
        JObject content = await response.Content.ReadAsObject<JObject>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JArray pageResult = content["value"] as JArray;
        Assert.NotNull(pageResult);
        Assert.Single(pageResult);
        Assert.Equal(5, (pageResult[0] as JObject)["Id"].ToObject<int>());
        Assert.Null((pageResult[0] as JObject)["IsVerified"].ToObject<bool?>());
        Assert.Null(content.GetValue("@odata.nextLink"));
    }
}

public class SkipTokenPagingEdgeCaseTests : WebApiTestBase<SkipTokenPagingEdgeCaseTests>
{
    public SkipTokenPagingEdgeCaseTests(WebApiTestFixture<SkipTokenPagingEdgeCaseTests> fixture)
        : base(fixture)
    {
    }

    // following the Fixture convention.
    protected static void UpdateConfigureServices(IServiceCollection services)
    {
        IEdmModel model = GetEdmModel();
        services.ConfigureControllers(
            typeof(SkipTokenPagingEdgeCase1CustomersController));
        services.AddControllers().AddOData(opt => opt.Expand().OrderBy().SkipToken().AddRouteComponents("{a}", model));
    }

    protected static IEdmModel GetEdmModel()
    {
        var csdl = "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
            "<edmx:Edmx Version=\"4.0\" xmlns:edmx=\"http://docs.oasis-open.org/odata/ns/edmx\">" +
            "<edmx:DataServices>" +
            "<Schema Namespace=\"" + typeof(SkipTokenPagingEdgeCase1Customer).Namespace + "\" xmlns=\"http://docs.oasis-open.org/odata/ns/edm\">" +
            "<EntityType Name=\"SkipTokenPagingEdgeCase1Customer\">" +
            "<Key>" +
            "<PropertyRef Name=\"Id\" />" +
            "</Key>" +
            "<Property Name=\"Id\" Type=\"Edm.Int32\" Nullable=\"false\" />" +
            "<Property Name=\"CreditLimit\" Type=\"Edm.Decimal\" Scale=\"Variable\" Nullable=\"false\" />" + // Property is nullable on CLR type
            "</EntityType>" +
            "</Schema>" +
            "<Schema Namespace=\"Default\" xmlns=\"http://docs.oasis-open.org/odata/ns/edm\">" +
            "<EntityContainer Name=\"Container\">" +
            "<EntitySet Name=\"SkipTokenPagingEdgeCase1Customers\" EntityType=\"" + typeof(SkipTokenPagingEdgeCase1Customer).FullName + "\" />" +
            "</EntityContainer>" +
            "</Schema>" +
            "</edmx:DataServices>" +
            "</edmx:Edmx>";

        IEdmModel model;

        using (var memoryStream = new MemoryStream(Encoding.UTF8.GetBytes(csdl)))
        using (var reader = XmlReader.Create(memoryStream))
        {
            model = CsdlReader.Parse(reader);
        }

        return model;
    }

    [Fact]
    public async Task VerifySkipTokenPagingForPropertyNullableOnClrTypeButNotNullableOnEdmType()
    {
        HttpClient client = CreateClient();
        HttpRequestMessage request;
        HttpResponseMessage response;
        JObject content;
        JArray pageResult;

        // NOTE: Using a loop in this test (as opposed to parameterized tests using xunit Theory attribute)
        // is intentional. The next-link in one response is used in the next request
        // so we need to control the execution order (unlike Theory attribute where order is random)
        var skipTokenTestData = new List<(int, decimal?, int, decimal?)>
        {
            (2, 2, 7, 5),
            (9, 25, 4, 30),
        };

        string requestUri = "/prefix/SkipTokenPagingEdgeCase1Customers?$orderby=CreditLimit";

        foreach (var testData in skipTokenTestData)
        {
            int idAt0 = testData.Item1;
            decimal? creditLimitAt0 = testData.Item2;
            int idAt1 = testData.Item3;
            decimal? creditLimitAt1 = testData.Item4;

            // Arrange
            request = new HttpRequestMessage(HttpMethod.Get, requestUri);
            string skipToken = string.Concat("$skiptoken=CreditLimit-", creditLimitAt1 != null ? creditLimitAt1.ToString() : "null", ",Id-", idAt1);

            // Act
            response = await client.SendAsync(request);
            content = await response.Content.ReadAsObject<JObject>();

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            pageResult = content["value"] as JArray;
            Assert.NotNull(pageResult);
            Assert.Equal(2, pageResult.Count);
            Assert.Equal(idAt0, (pageResult[0] as JObject)["Id"].ToObject<int>());
            Assert.Equal(creditLimitAt0, (pageResult[0] as JObject)["CreditLimit"].ToObject<decimal?>());
            Assert.Equal(idAt1, (pageResult[1] as JObject)["Id"].ToObject<int>());
            Assert.Equal(creditLimitAt1, (pageResult[1] as JObject)["CreditLimit"].ToObject<decimal?>());

            string nextPageLink = content["@odata.nextLink"].ToObject<string>();
            Assert.NotNull(nextPageLink);
            Assert.EndsWith("/prefix/SkipTokenPagingEdgeCase1Customers?$orderby=CreditLimit&" + skipToken, nextPageLink);

            requestUri = nextPageLink;
        }

        // Fetch last page
        request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        response = await client.SendAsync(request);

        content = await response.Content.ReadAsObject<JObject>();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        pageResult = content["value"] as JArray;
        Assert.NotNull(pageResult);
        Assert.Single(pageResult);
        Assert.Equal(6, (pageResult[0] as JObject)["Id"].ToObject<int>());
        Assert.Equal(35, (pageResult[0] as JObject)["CreditLimit"].ToObject<decimal?>());
        Assert.Null(content.GetValue("@odata.nextLink"));
    }
}
