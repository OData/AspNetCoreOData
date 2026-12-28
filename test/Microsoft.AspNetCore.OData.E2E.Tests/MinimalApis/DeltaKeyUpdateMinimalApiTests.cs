//-----------------------------------------------------------------------------
// <copyright file="DeltaKeyUpdateMinimalApiTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OData.Deltas;
using Microsoft.AspNetCore.OData.TestCommon;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Microsoft.OData.UriParser;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Microsoft.AspNetCore.OData.E2E.Tests.MinimalApis;

public class DeltaKeyUpdateMinimalApiTests : IClassFixture<MinimalTestFixture<DeltaKeyUpdateMinimalApiTests>>
{
    private readonly MinimalTestFixture<DeltaKeyUpdateMinimalApiTests> _fixture;

    public DeltaKeyUpdateMinimalApiTests(MinimalTestFixture<DeltaKeyUpdateMinimalApiTests> fixture)
    {
        _fixture = fixture;
    }

    protected static void ConfigureAPIs(WebApplication app)
    {
        var builder = new ODataConventionModelBuilder();
        builder.EntitySet<DeltaKeyMiniCustomer>("Customers");
        var model = builder.GetEdmModel();
        foreach (var route in new[] { "explicit", "default" })
        {
            var endpoint = app.MapMethods($"{route}/customers/{{id}}", new[] { "PATCH", "PUT", "POST" }, (HttpContext context, int id, Delta<DeltaKeyMiniCustomer> delta) =>
            {
                var target = new DeltaKeyMiniCustomer { Id = id, Name = "Original", ParentId = 10 };
                if (HttpMethods.IsPut(context.Request.Method))
                {
                    delta.Put(target);
                }
                else
                {
                    delta.Patch(target);
                }

                return Microsoft.AspNetCore.Http.Results.Json(new { target.Id, target.Name, target.ParentId, BackingId = delta.GetInstance().Id, Changed = delta.GetChangedPropertyNames(), Updatable = delta.UpdatableProperties, Unchanged = delta.GetUnchangedPropertyNames() }, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = null });
            }).WithODataModel(model).WithODataBaseAddressFactory(_ => new Uri("http://localhost/"));

            if (route == "explicit")
            {
                endpoint.WithODataPathFactory((context, type) =>
                {
                    var customers = model.FindDeclaredEntitySet("Customers");
                    var keys = new Dictionary<string, object> { ["Id"] = int.Parse((string)context.Request.RouteValues["id"]) };
                    return new ODataPath(new EntitySetSegment(customers), new KeySegment(keys, customers.EntityType, customers));
                });
            }
            else
            {
                endpoint.WithODataPathFactory((context, type) => ODataMiniMetadata.DefaultPathFactory(context, typeof(DeltaKeyMiniCustomer)));
            }
        }

        app.MapPatch("customers", (DeltaSet<DeltaKeyMiniCustomer> delta) =>
        {
            var customers = delta.Select(item =>
            {
                var customer = Assert.IsType<Delta<DeltaKeyMiniCustomer>>(item);
                return new { customer.GetInstance().Id, Changed = customer.GetChangedPropertyNames() };
            });
            return Microsoft.AspNetCore.Http.Results.Json(customers, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = null });
        }).WithODataModel(model).WithODataVersion(Microsoft.OData.ODataVersion.V401).WithODataBaseAddressFactory(_ => new Uri("http://localhost/"))
            .WithODataPathFactory((context, type) => ODataMiniMetadata.DefaultPathFactory(context, typeof(DeltaKeyMiniCustomer)));
    }

    [Theory]
    [InlineData("explicit", "PATCH", "{\"Id\":2,\"Name\":\"Updated\"}", "Updated", 10)]
    [InlineData("default", "PATCH", "{\"Id\":2,\"Name\":\"Updated\"}", "Updated", 10)]
    [InlineData("explicit", "PUT", "{\"Id\":2,\"Name\":\"Updated\"}", "Updated", 0)]
    [InlineData("default", "PUT", "{\"Id\":2,\"Name\":\"Updated\"}", "Updated", 0)]
    [InlineData("explicit", "PATCH", "{\"Id\":1,\"Name\":\"Updated\"}", "Updated", 10)]
    [InlineData("default", "PATCH", "{\"Id\":1,\"Name\":\"Updated\"}", "Updated", 10)]
    [InlineData("explicit", "PATCH", "{\"Id\":2}", "Original", 10)]
    [InlineData("default", "PATCH", "{\"Id\":2}", "Original", 10)]
    [InlineData("explicit", "PUT", "{}", null, 0)]
    [InlineData("default", "PUT", "{}", null, 0)]
    [InlineData("explicit", "PATCH", "{}", "Original", 10)]
    [InlineData("default", "PATCH", "{}", "Original", 10)]
    [InlineData("explicit", "PATCH", "{\"@odata.id\":\"Customers(2)\",\"Name\":\"Updated\"}", "Updated", 10)]
    [InlineData("default", "PATCH", "{\"@odata.id\":\"Customers(2)\",\"Name\":\"Updated\"}", "Updated", 10)]
    [InlineData("explicit", "PUT", "{\"@odata.id\":\"http://localhost/Customers(2)\",\"Name\":\"Updated\"}", "Updated", 0)]
    [InlineData("default", "PUT", "{\"@odata.id\":\"http://localhost/Customers(2)\",\"Name\":\"Updated\"}", "Updated", 0)]
    [InlineData("explicit", "PATCH", "{\"ParentId\":2,\"Name\":\"Updated\"}", "Updated", 2)]
    [InlineData("default", "PATCH", "{\"ParentId\":2,\"Name\":\"Updated\"}", "Updated", 2)]
    public async Task Update_PreservesRouteIdentityAndExcludesKeyTracking(string route, string method, string payload, string expectedName, int expectedParentId)
    {
        using var client = _fixture.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), $"{route}/customers/1");
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        var result = JObject.Parse(content);
        Assert.Equal(1, (int)result["Id"]);
        Assert.Equal(0, (int)result["BackingId"]);
        Assert.Equal(expectedName, (string)result["Name"]);
        Assert.Equal(expectedParentId, (int)result["ParentId"]);
        Assert.DoesNotContain("Id", result["Changed"].Values<string>());
        Assert.DoesNotContain("Id", result["Updatable"].Values<string>());
        Assert.DoesNotContain("Id", result["Unchanged"].Values<string>());
        Assert.Contains("ParentId", result["Updatable"].Values<string>());
    }

    [Theory]
    [InlineData("explicit")]
    [InlineData("default")]
    public async Task Post_DeltaRetainsPayloadIdentity(string route)
    {
        using var client = _fixture.CreateClient();
        using var body = new StringContent("{\"Id\":2,\"Name\":\"Created\"}", Encoding.UTF8, "application/json");
        using var response = await client.PostAsync($"{route}/customers/1", body);
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        var result = JObject.Parse(content);
        Assert.Equal(2, (int)result["Id"]);
        Assert.Equal(2, (int)result["BackingId"]);
        Assert.Contains("Id", result["Changed"].Values<string>());
    }

    [Theory]
    [InlineData("{\"@context\":\"http://localhost/$metadata#Customers/$delta\",\"value\":[{\"Id\":42,\"Name\":\"Child\"}]}", new[] { 42 })]
    [InlineData("{\"@context\":\"http://localhost/$metadata#Customers/$delta\",\"value\":[{\"@odata.id\":\"Customers(42)\",\"Name\":\"Child\"}]}", new[] { 42 })]
    [InlineData("{\"@context\":\"http://localhost/$metadata#Customers/$delta\",\"value\":[{\"Id\":42,\"Name\":\"First\"},{\"@odata.id\":\"Customers(43)\",\"Name\":\"Second\"}]}", new[] { 42, 43 })]
    public async Task CollectionDelta_RetainsItemIdentity(string payload, int[] expectedIds)
    {
        using var client = _fixture.CreateClient();
        using var body = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await client.PatchAsync("customers", body);
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        var results = JArray.Parse(content);
        Assert.Equal(expectedIds, results.Select(result => (int)result["Id"]));
        Assert.All(results, result => Assert.Contains("Id", result["Changed"].Values<string>()));
    }
}

public class DeltaKeyMiniCustomer
{
    public int Id { get; set; }

    public string Name { get; set; }

    public int ParentId { get; set; }
}
