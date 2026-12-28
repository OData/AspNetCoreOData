//-----------------------------------------------------------------------------
// <copyright file="DeltaKeyUpdateTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Batch;
using Microsoft.AspNetCore.OData.Deltas;
using Microsoft.AspNetCore.OData.Routing.Controllers;
using Microsoft.AspNetCore.OData.TestCommon;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData.ModelBuilder;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Microsoft.AspNetCore.OData.E2E.Tests.Validation;

public partial class DeltaKeyUpdateTests : WebApiTestBase<DeltaKeyUpdateTests>
{
    public DeltaKeyUpdateTests(WebApiTestFixture<DeltaKeyUpdateTests> fixture) : base(fixture)
    {
    }

    protected static void UpdateConfigureServices(IServiceCollection services)
    {
        ODataConventionModelBuilder builder = new ODataConventionModelBuilder();
        builder.EntitySet<DeltaKeyCustomer>("DeltaKeyCustomers");
        builder.EntitySet<DeltaKeyCustomer>("DeltaKeyDetachedCustomers");
        builder.EntitySet<DeltaKeyCustomer>("DeltaKeyTrackedCustomers");
        builder.EntitySet<DeltaKeyCustomer>("DeltaKeyUpsertCustomers");
        builder.EntitySet<DeltaKeyCustomer>("DeltaKeyPostDeltaCustomers");
        builder.EntitySet<DeltaKeyOrderLine>("DeltaKeyOrderLines").EntityType.HasKey(line => new { line.OrderId, line.LineNo });

        services.AddSingleton<DeltaKeyUpdateStore>();
        services.AddSingleton<SqliteConnection>(_ =>
        {
            SqliteConnection connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();
            return connection;
        });
        services.AddDbContext<DeltaKeyUpdateContext>((provider, options) => options.UseSqlite(provider.GetRequiredService<SqliteConnection>()));
        services.ConfigureControllers(typeof(DeltaKeyCustomersController), typeof(DeltaKeyDetachedCustomersController), typeof(DeltaKeyTrackedCustomersController), typeof(DeltaKeyUpsertCustomersController), typeof(DeltaKeyPostDeltaCustomersController), typeof(DeltaKeyOrderLinesController), typeof(DeltaKeyUpdateDataController));
        services.AddControllers().AddOData(options =>
        {
            options.EnableContinueOnErrorHeader = true;
            options.AddRouteComponents("odata", builder.GetEdmModel(), new DefaultODataBatchHandler());
        });
    }

    protected static void UpdateConfigure(IApplicationBuilder app)
    {
        app.UseODataBatching();
        app.UseRouting();
        app.UseEndpoints(endpoints => endpoints.MapControllers());
    }

    [Theory]
    [InlineData("DeltaKeyCustomers", "{\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyCustomers", "{\"Id\":1,\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyCustomers", "{\"Id\":2,\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyCustomers", "{\"Id\":3,\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyCustomers", "{\"Id\":0,\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyCustomers", "{\"Id\":-2147483648,\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyCustomers", "{\"Id\":2147483647,\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyCustomers", "{\"Id\":2}", "Original", 10)]
    [InlineData("DeltaKeyCustomers", "{\"@odata.id\":\"DeltaKeyCustomers(2)\",\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyCustomers", "{\"@odata.id\":\"http://localhost/odata/DeltaKeyCustomers(2)\",\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyCustomers", "{\"@odata.id\":\"DeltaKeyCustomers(2)\",\"Id\":1,\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyCustomers", "{}", "Original", 10)]
    [InlineData("DeltaKeyCustomers", "{\"Name\":null}", null, 10)]
    [InlineData("DeltaKeyDetachedCustomers", "{\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyDetachedCustomers", "{\"Id\":1,\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyDetachedCustomers", "{\"Id\":2,\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyDetachedCustomers", "{\"Id\":3,\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyDetachedCustomers", "{\"Id\":0,\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyDetachedCustomers", "{\"Id\":-2147483648,\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyDetachedCustomers", "{\"Id\":2147483647,\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyDetachedCustomers", "{\"Id\":2}", "Original", 10)]
    [InlineData("DeltaKeyDetachedCustomers", "{\"@odata.id\":\"DeltaKeyDetachedCustomers(2)\",\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyDetachedCustomers", "{\"@odata.id\":\"http://localhost/odata/DeltaKeyDetachedCustomers(2)\",\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyDetachedCustomers", "{\"@odata.id\":\"DeltaKeyDetachedCustomers(2)\",\"Id\":1,\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyDetachedCustomers", "{}", "Original", 10)]
    [InlineData("DeltaKeyDetachedCustomers", "{\"Name\":null}", null, 10)]
    [InlineData("DeltaKeyTrackedCustomers", "{\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyTrackedCustomers", "{\"Id\":2,\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    [InlineData("DeltaKeyTrackedCustomers", "{\"@odata.id\":\"DeltaKeyTrackedCustomers(2)\",\"Name\":\"Updated\",\"Price\":15}", "Updated", 15)]
    public async Task Patch_PreservesEntityIdentityAndUpdatesWritableProperties(string entitySet, string payload, string expectedName, int expectedPrice)
    {
        using var client = CreateClient();
        using var reset = await client.PostAsync("delta-key-updates/reset", null);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Patch, $"odata/{entitySet}(1)");
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();
        using var originalResponse = await client.GetAsync($"odata/{entitySet}(1)");
        var originalContent = await originalResponse.Content.ReadAsStringAsync();
        using var otherResponse = await client.GetAsync($"odata/{entitySet}(2)");
        var otherContent = await otherResponse.Content.ReadAsStringAsync();
        using var collectionResponse = await client.GetAsync($"odata/{entitySet}");
        var collectionContent = await collectionResponse.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {content}");
        var result = JObject.Parse(content);
        Assert.True((int)result["Id"] == 1, $"PATCH: {content}; GET(1): {originalResponse.StatusCode} {originalContent}; GET(2): {otherResponse.StatusCode} {otherContent}; Collection: {collectionContent}");
        Assert.Equal(expectedName, (string)result["Name"]);
        Assert.Equal(expectedPrice, (int)result["Price"]);
        Assert.True(originalResponse.StatusCode == HttpStatusCode.OK, originalContent);
        var original = JObject.Parse(originalContent);
        Assert.Equal(1, (int)original["Id"]);
        Assert.Equal(expectedName, (string)original["Name"]);
        Assert.Equal(expectedPrice, (int)original["Price"]);
        Assert.True(otherResponse.StatusCode == HttpStatusCode.OK, otherContent);
        var other = JObject.Parse(otherContent);
        Assert.Equal(2, (int)other["Id"]);
        Assert.Equal("Other", (string)other["Name"]);
        Assert.Equal(20, (int)other["Price"]);
        Assert.True(collectionResponse.StatusCode == HttpStatusCode.OK, collectionContent);
        var customers = (JArray)JObject.Parse(collectionContent)["value"];
        Assert.Equal(2, customers.Count);
        Assert.Single(customers.Where(customer => (int)customer["Id"] == 1));
        Assert.Single(customers.Where(customer => (int)customer["Id"] == 2));
    }

    [Theory]
    [InlineData("{\"Note\":\"Updated\"}", "Updated")]
    [InlineData("{\"LineNo\":2,\"Note\":\"Updated\"}", "Updated")]
    [InlineData("{\"OrderId\":2,\"Note\":\"Updated\"}", "Updated")]
    [InlineData("{\"OrderId\":2,\"LineNo\":2,\"Note\":\"Updated\"}", "Updated")]
    [InlineData("{\"OrderId\":1,\"LineNo\":1,\"Note\":\"Updated\"}", "Updated")]
    [InlineData("{\"@odata.id\":\"DeltaKeyOrderLines(LineNo=2,OrderId=2)\",\"Note\":\"Updated\"}", "Updated")]
    public async Task Patch_PreservesEveryCompositeKeyComponent(string payload, string expectedNote)
    {
        using var client = CreateClient();
        using var reset = await client.PostAsync("delta-key-updates/reset", null);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Patch, "odata/DeltaKeyOrderLines(LineNo=1,OrderId=1)");
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();
        using var originalResponse = await client.GetAsync("odata/DeltaKeyOrderLines(LineNo=1,OrderId=1)");
        var originalContent = await originalResponse.Content.ReadAsStringAsync();
        using var otherResponse = await client.GetAsync("odata/DeltaKeyOrderLines(LineNo=2,OrderId=2)");
        var otherContent = await otherResponse.Content.ReadAsStringAsync();
        using var collectionResponse = await client.GetAsync("odata/DeltaKeyOrderLines");
        var collectionContent = await collectionResponse.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {content}");
        var result = JObject.Parse(content);
        Assert.True((int)result["OrderId"] == 1 && (int)result["LineNo"] == 1, $"PATCH: {content}; GET(1,1): {originalResponse.StatusCode} {originalContent}; GET(2,2): {otherResponse.StatusCode} {otherContent}; Collection: {collectionContent}");
        Assert.Equal(expectedNote, (string)result["Note"]);
        Assert.True(originalResponse.StatusCode == HttpStatusCode.OK, originalContent);
        var original = JObject.Parse(originalContent);
        Assert.Equal(1, (int)original["OrderId"]);
        Assert.Equal(1, (int)original["LineNo"]);
        Assert.Equal(expectedNote, (string)original["Note"]);
        Assert.True(otherResponse.StatusCode == HttpStatusCode.OK, otherContent);
        var other = JObject.Parse(otherContent);
        Assert.Equal(2, (int)other["OrderId"]);
        Assert.Equal(2, (int)other["LineNo"]);
        Assert.Equal("Other", (string)other["Note"]);
        Assert.True(collectionResponse.StatusCode == HttpStatusCode.OK, collectionContent);
        var lines = (JArray)JObject.Parse(collectionContent)["value"];
        Assert.Equal(2, lines.Count);
        Assert.Single(lines.Where(line => (int)line["OrderId"] == 1 && (int)line["LineNo"] == 1));
        Assert.Single(lines.Where(line => (int)line["OrderId"] == 2 && (int)line["LineNo"] == 2));
    }

    [Theory]
    [InlineData("DeltaKeyCustomers", "{\"Id\":2,\"Name\":\"Replaced\"}", "Replaced")]
    [InlineData("DeltaKeyCustomers", "{\"Id\":1,\"Name\":\"Replaced\"}", "Replaced")]
    [InlineData("DeltaKeyCustomers", "{\"Id\":-2147483648,\"Name\":\"Replaced\"}", "Replaced")]
    [InlineData("DeltaKeyCustomers", "{\"Id\":2147483647,\"Name\":\"Replaced\"}", "Replaced")]
    [InlineData("DeltaKeyCustomers", "{\"Name\":\"Replaced\"}", "Replaced")]
    [InlineData("DeltaKeyCustomers", "{\"Id\":2}", null)]
    [InlineData("DeltaKeyCustomers", "{}", null)]
    [InlineData("DeltaKeyDetachedCustomers", "{\"Id\":2,\"Name\":\"Replaced\"}", "Replaced")]
    [InlineData("DeltaKeyDetachedCustomers", "{\"Id\":-2147483648,\"Name\":\"Replaced\"}", "Replaced")]
    [InlineData("DeltaKeyDetachedCustomers", "{\"Id\":2147483647,\"Name\":\"Replaced\"}", "Replaced")]
    [InlineData("DeltaKeyDetachedCustomers", "{\"Name\":\"Replaced\"}", "Replaced")]
    [InlineData("DeltaKeyDetachedCustomers", "{}", null)]
    [InlineData("DeltaKeyTrackedCustomers", "{\"Id\":2,\"Name\":\"Replaced\"}", "Replaced")]
    [InlineData("DeltaKeyTrackedCustomers", "{\"Name\":\"Replaced\"}", "Replaced")]
    [InlineData("DeltaKeyTrackedCustomers", "{}", null)]
    public async Task Put_PreservesIdentityAndResetsOmittedWritableProperties(string entitySet, string payload, string expectedName)
    {
        using var client = CreateClient();
        using var reset = await client.PostAsync("delta-key-updates/reset", null);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        using var body = new StringContent(payload, Encoding.UTF8, "application/json");

        using var response = await client.PutAsync($"odata/{entitySet}(1)", body);
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        using var storedResponse = await client.GetAsync($"odata/{entitySet}(1)");
        var storedContent = await storedResponse.Content.ReadAsStringAsync();
        Assert.True(storedResponse.StatusCode == HttpStatusCode.OK, storedContent);
        var stored = JObject.Parse(storedContent);
        Assert.Equal(1, (int)stored["Id"]);
        Assert.Equal(expectedName, (string)stored["Name"]);
        Assert.Equal(0, (int)stored["Price"]);
        using var otherResponse = await client.GetAsync($"odata/{entitySet}(2)");
        var other = JObject.Parse(await otherResponse.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, otherResponse.StatusCode);
        Assert.Equal("Other", (string)other["Name"]);
        Assert.Equal(20, (int)other["Price"]);
    }

    [Theory]
    [InlineData("{\"OrderId\":2,\"LineNo\":2,\"Note\":\"Replaced\"}", "Replaced")]
    [InlineData("{\"OrderId\":1,\"LineNo\":1}", null)]
    [InlineData("{\"Note\":\"Replaced\"}", "Replaced")]
    [InlineData("{}", null)]
    public async Task Put_PreservesCompositeIdentity(string payload, string expectedNote)
    {
        using var client = CreateClient();
        using var reset = await client.PostAsync("delta-key-updates/reset", null);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        using var body = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await client.PutAsync("odata/DeltaKeyOrderLines(LineNo=1,OrderId=1)", body);
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        using var storedResponse = await client.GetAsync("odata/DeltaKeyOrderLines(LineNo=1,OrderId=1)");
        Assert.Equal(HttpStatusCode.OK, storedResponse.StatusCode);
        var stored = JObject.Parse(await storedResponse.Content.ReadAsStringAsync());
        Assert.Equal(1, (int)stored["OrderId"]);
        Assert.Equal(1, (int)stored["LineNo"]);
        Assert.Equal(expectedNote, (string)stored["Note"]);
        using var otherResponse = await client.GetAsync("odata/DeltaKeyOrderLines(LineNo=2,OrderId=2)");
        Assert.Equal(HttpStatusCode.OK, otherResponse.StatusCode);
        Assert.Equal("Other", (string)JObject.Parse(await otherResponse.Content.ReadAsStringAsync())["Note"]);
    }

    [Fact]
    public async Task Patch_OriginalKeyRemainsAddressableForSubsequentUpdatesAndDelete()
    {
        using var client = CreateClient();
        using var reset = await client.PostAsync("delta-key-updates/reset", null);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        using var firstBody = new StringContent("{\"Id\":2,\"Name\":\"First\"}", Encoding.UTF8, "application/json");
        using var first = await client.PatchAsync("odata/DeltaKeyCustomers(1)", firstBody);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var nextBody = new StringContent("{\"Name\":\"Second\"}", Encoding.UTF8, "application/json");
        using var next = await client.PatchAsync("odata/DeltaKeyCustomers(1)", nextBody);
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
        using var stored = await client.GetAsync("odata/DeltaKeyCustomers(1)");
        Assert.Equal("Second", (string)JObject.Parse(await stored.Content.ReadAsStringAsync())["Name"]);
        using var deleted = await client.DeleteAsync("odata/DeltaKeyCustomers(1)");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var missing = await client.GetAsync("odata/DeltaKeyCustomers(1)");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using var other = await client.GetAsync("odata/DeltaKeyCustomers(2)");
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        Assert.Equal("Other", (string)JObject.Parse(await other.Content.ReadAsStringAsync())["Name"]);
    }

    [Fact]
    public async Task Patch_ApplicationInitializesMissingEntityIdentityFromRoute()
    {
        using var client = CreateClient();
        using var reset = await client.PostAsync("delta-key-updates/reset", null);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        using var body = new StringContent("{\"Id\":2,\"Name\":\"Created\",\"Price\":30}", Encoding.UTF8, "application/json");
        using var response = await client.PatchAsync("odata/DeltaKeyUpsertCustomers(3)", body);
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        using var stored = await client.GetAsync("odata/DeltaKeyCustomers(3)");
        Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
        var customer = JObject.Parse(await stored.Content.ReadAsStringAsync());
        Assert.Equal(3, (int)customer["Id"]);
        Assert.Equal("Created", (string)customer["Name"]);
        using var other = await client.GetAsync("odata/DeltaKeyCustomers(2)");
        Assert.Equal("Other", (string)JObject.Parse(await other.Content.ReadAsStringAsync())["Name"]);
    }

    [Theory]
    [InlineData("PATCH", "DeltaKeyCustomers", "")]
    [InlineData("PATCH", "DeltaKeyCustomers", "null")]
    [InlineData("PATCH", "DeltaKeyCustomers", "{\"Id\":null}")]
    [InlineData("PATCH", "DeltaKeyCustomers", "{\"Id\":\"not-a-number\",\"Name\":\"Updated\"}")]
    [InlineData("PATCH", "DeltaKeyCustomers", "{\"Id\":2,")]
    [InlineData("PATCH", "DeltaKeyCustomers", "{\"Unknown\":\"value\"}")]
    [InlineData("PATCH", "DeltaKeyCustomers", "{\"Id\":2147483648}")]
    [InlineData("PATCH", "DeltaKeyCustomers", "{\"Id\":-2147483649}")]
    [InlineData("PATCH", "DeltaKeyDetachedCustomers", "")]
    [InlineData("PATCH", "DeltaKeyDetachedCustomers", "null")]
    [InlineData("PATCH", "DeltaKeyDetachedCustomers", "{\"Id\":null}")]
    [InlineData("PATCH", "DeltaKeyDetachedCustomers", "{\"Id\":\"not-a-number\",\"Name\":\"Updated\"}")]
    [InlineData("PATCH", "DeltaKeyDetachedCustomers", "{\"Id\":2,")]
    [InlineData("PATCH", "DeltaKeyTrackedCustomers", "{\"Id\":null}")]
    [InlineData("PUT", "DeltaKeyCustomers", "")]
    [InlineData("PUT", "DeltaKeyCustomers", "null")]
    [InlineData("PUT", "DeltaKeyCustomers", "{\"Id\":null}")]
    [InlineData("PUT", "DeltaKeyCustomers", "{\"Id\":\"not-a-number\",\"Name\":\"Updated\"}")]
    [InlineData("PUT", "DeltaKeyCustomers", "{\"Id\":2,")]
    [InlineData("PUT", "DeltaKeyCustomers", "{\"Unknown\":\"value\"}")]
    [InlineData("PUT", "DeltaKeyCustomers", "{\"Id\":2147483648}")]
    [InlineData("PUT", "DeltaKeyCustomers", "{\"Id\":-2147483649}")]
    [InlineData("PUT", "DeltaKeyCustomers", "{\"Id\":2,\"Price\":\"not-a-number\"}")]
    [InlineData("PUT", "DeltaKeyDetachedCustomers", "")]
    [InlineData("PUT", "DeltaKeyDetachedCustomers", "null")]
    [InlineData("PUT", "DeltaKeyDetachedCustomers", "{\"Id\":null}")]
    [InlineData("PUT", "DeltaKeyDetachedCustomers", "{\"Id\":\"not-a-number\",\"Name\":\"Updated\"}")]
    [InlineData("PUT", "DeltaKeyDetachedCustomers", "{\"Id\":2,")]
    [InlineData("PUT", "DeltaKeyTrackedCustomers", "{\"Id\":null}")]
    [InlineData("PUT", "DeltaKeyTrackedCustomers", "{\"Id\":2,\"Price\":\"not-a-number\"}")]
    public async Task Update_InvalidPayloadDoesNotChangeStoredEntities(string method, string entitySet, string payload)
    {
        using var client = CreateClient();
        using var reset = await client.PostAsync("delta-key-updates/reset", null);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        using var request = new HttpRequestMessage(new HttpMethod(method), $"odata/{entitySet}(1)");
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();
        using var originalResponse = await client.GetAsync($"odata/{entitySet}(1)");
        var originalContent = await originalResponse.Content.ReadAsStringAsync();
        using var otherResponse = await client.GetAsync($"odata/{entitySet}(2)");
        var otherContent = await otherResponse.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, content);
        Assert.True(originalResponse.StatusCode == HttpStatusCode.OK, originalContent);
        var original = JObject.Parse(originalContent);
        Assert.Equal(1, (int)original["Id"]);
        Assert.Equal("Original", (string)original["Name"]);
        Assert.Equal(10, (int)original["Price"]);
        Assert.True(otherResponse.StatusCode == HttpStatusCode.OK, otherContent);
        var other = JObject.Parse(otherContent);
        Assert.Equal(2, (int)other["Id"]);
        Assert.Equal("Other", (string)other["Name"]);
        Assert.Equal(20, (int)other["Price"]);
    }

    [Theory]
    [InlineData("PATCH", "DeltaKeyCustomers")]
    [InlineData("PUT", "DeltaKeyCustomers")]
    [InlineData("PATCH", "DeltaKeyDetachedCustomers")]
    [InlineData("PUT", "DeltaKeyDetachedCustomers")]
    [InlineData("PATCH", "DeltaKeyTrackedCustomers")]
    [InlineData("PUT", "DeltaKeyTrackedCustomers")]
    public async Task Update_MissingRouteEntityDoesNotSelectPayloadIdentity(string method, string entitySet)
    {
        using var client = CreateClient();
        using var reset = await client.PostAsync("delta-key-updates/reset", null);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        using var request = new HttpRequestMessage(new HttpMethod(method), $"odata/{entitySet}(3)");
        request.Content = new StringContent("{\"Id\":2,\"Name\":\"Updated\",\"Price\":15}", Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.NotFound, content);
        using var collectionResponse = await client.GetAsync($"odata/{entitySet}");
        Assert.Equal(HttpStatusCode.OK, collectionResponse.StatusCode);
        var customers = (JArray)JObject.Parse(await collectionResponse.Content.ReadAsStringAsync())["value"];
        Assert.Equal(2, customers.Count);
        var original = Assert.Single(customers.Where(customer => (int)customer["Id"] == 1));
        Assert.Equal("Original", (string)original["Name"]);
        Assert.Equal(10, (int)original["Price"]);
        var other = Assert.Single(customers.Where(customer => (int)customer["Id"] == 2));
        Assert.Equal("Other", (string)other["Name"]);
        Assert.Equal(20, (int)other["Price"]);
    }

    [Theory]
    [InlineData("DeltaKeyCustomers")]
    [InlineData("DeltaKeyDetachedCustomers")]
    public async Task Post_AcceptsTheSuppliedKeyForANewEntity(string entitySet)
    {
        using var client = CreateClient();
        using var reset = await client.PostAsync("delta-key-updates/reset", null);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        using var payload = new StringContent("{\"Id\":3,\"Name\":\"Created\",\"Price\":30}", Encoding.UTF8, "application/json");
        using var response = await client.PostAsync($"odata/{entitySet}", payload);
        var content = await response.Content.ReadAsStringAsync();
        using var storedResponse = await client.GetAsync($"odata/{entitySet}(3)");
        var storedContent = await storedResponse.Content.ReadAsStringAsync();
        using var collectionResponse = await client.GetAsync($"odata/{entitySet}");
        var collectionContent = await collectionResponse.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.Created, content);
        var result = JObject.Parse(content);
        Assert.Equal(3, (int)result["Id"]);
        Assert.Equal("Created", (string)result["Name"]);
        Assert.Equal(30, (int)result["Price"]);
        Assert.True(storedResponse.StatusCode == HttpStatusCode.OK, storedContent);
        var stored = JObject.Parse(storedContent);
        Assert.Equal(3, (int)stored["Id"]);
        Assert.Equal("Created", (string)stored["Name"]);
        Assert.Equal(30, (int)stored["Price"]);
        Assert.True(collectionResponse.StatusCode == HttpStatusCode.OK, collectionContent);
        Assert.Equal(3, ((JArray)JObject.Parse(collectionContent)["value"]).Count);
    }
}

public class DeltaKeyCustomer
{
    public int Id { get; set; }

    public string Name { get; set; }

    public int Price { get; set; }
}

public class DeltaKeyOrderLine
{
    public int OrderId { get; set; }

    public int LineNo { get; set; }

    public string Note { get; set; }
}

public class DeltaKeyUpdateStore
{
    public List<DeltaKeyCustomer> Customers { get; } = new List<DeltaKeyCustomer>();

    public List<DeltaKeyOrderLine> OrderLines { get; } = new List<DeltaKeyOrderLine>();
}

public class DeltaKeyUpdateContext : DbContext
{
    public DeltaKeyUpdateContext(DbContextOptions<DeltaKeyUpdateContext> options) : base(options)
    {
    }

    public DbSet<DeltaKeyCustomer> Customers { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DeltaKeyCustomer>().Property(customer => customer.Id).ValueGeneratedNever();
    }
}

public class DeltaKeyUpdateDataController : ControllerBase
{
    private readonly DeltaKeyUpdateStore _store;
    private readonly DeltaKeyUpdateContext _context;

    public DeltaKeyUpdateDataController(DeltaKeyUpdateStore store, DeltaKeyUpdateContext context)
    {
        _store = store;
        _context = context;
    }

    [HttpPost("delta-key-updates/reset")]
    public IActionResult Reset()
    {
        _store.Customers.Clear();
        _store.Customers.Add(new DeltaKeyCustomer { Id = 1, Name = "Original", Price = 10 });
        _store.Customers.Add(new DeltaKeyCustomer { Id = 2, Name = "Other", Price = 20 });
        _store.OrderLines.Clear();
        _store.OrderLines.Add(new DeltaKeyOrderLine { OrderId = 1, LineNo = 1, Note = "Original" });
        _store.OrderLines.Add(new DeltaKeyOrderLine { OrderId = 2, LineNo = 2, Note = "Other" });
        _context.Database.EnsureCreated();
        _context.Customers.ExecuteDelete();
        _context.Customers.Add(new DeltaKeyCustomer { Id = 1, Name = "Original", Price = 10 });
        _context.Customers.Add(new DeltaKeyCustomer { Id = 2, Name = "Other", Price = 20 });
        _context.SaveChanges();
        return NoContent();
    }
}

public class DeltaKeyCustomersController : ODataController
{
    private readonly DeltaKeyUpdateStore _store;

    public DeltaKeyCustomersController(DeltaKeyUpdateStore store)
    {
        _store = store;
    }

    public IActionResult Get() => Ok(_store.Customers);

    public IActionResult Get(int key)
    {
        DeltaKeyCustomer customer = _store.Customers.FirstOrDefault(item => item.Id == key);
        return customer == null ? NotFound() : Ok(customer);
    }

    public IActionResult Put(int key, [FromBody] Delta<DeltaKeyCustomer> patch)
    {
        if (!ModelState.IsValid || patch == null)
        {
            return BadRequest(ModelState);
        }

        DeltaKeyCustomer customer = _store.Customers.FirstOrDefault(item => item.Id == key);
        if (customer == null)
        {
            return NotFound();
        }

        patch.Put(customer);
        return Ok(customer);
    }

    public IActionResult Delete(int key)
    {
        DeltaKeyCustomer customer = _store.Customers.FirstOrDefault(item => item.Id == key);
        if (customer == null)
        {
            return NotFound();
        }

        _store.Customers.Remove(customer);
        return NoContent();
    }

    public IActionResult Patch(int key, [FromBody] Delta<DeltaKeyCustomer> patch)
    {
        if (!ModelState.IsValid || patch == null)
        {
            return BadRequest(ModelState);
        }

        DeltaKeyCustomer customer = _store.Customers.FirstOrDefault(item => item.Id == key);
        if (customer == null)
        {
            return NotFound();
        }

        patch.Patch(customer);
        return Ok(customer);
    }

    public IActionResult Post([FromBody] DeltaKeyCustomer customer)
    {
        if (!ModelState.IsValid || customer == null)
        {
            return BadRequest(ModelState);
        }

        _store.Customers.Add(customer);
        return Created(customer);
    }
}

public class DeltaKeyPostDeltaCustomersController : ODataController
{
    private readonly DeltaKeyUpdateStore _store;

    public DeltaKeyPostDeltaCustomersController(DeltaKeyUpdateStore store)
    {
        _store = store;
    }

    public IActionResult Post([FromBody] Delta<DeltaKeyCustomer> delta)
    {
        if (!ModelState.IsValid || delta == null)
        {
            return BadRequest(ModelState);
        }

        DeltaKeyCustomer customer = delta.GetInstance();
        _store.Customers.Add(customer);
        return Created(customer);
    }
}

public class DeltaKeyUpsertCustomersController : ODataController
{
    private readonly DeltaKeyUpdateStore _store;

    public DeltaKeyUpsertCustomersController(DeltaKeyUpdateStore store)
    {
        _store = store;
    }

    public IActionResult Patch(int key, [FromBody] Delta<DeltaKeyCustomer> patch)
    {
        if (!ModelState.IsValid || patch == null)
        {
            return BadRequest(ModelState);
        }

        DeltaKeyCustomer customer = _store.Customers.FirstOrDefault(item => item.Id == key);
        if (customer == null)
        {
            customer = new DeltaKeyCustomer { Id = key };
            _store.Customers.Add(customer);
        }

        patch.Patch(customer);
        return Ok(customer);
    }
}

public class DeltaKeyDetachedCustomersController : ODataController
{
    private readonly DeltaKeyUpdateContext _context;

    public DeltaKeyDetachedCustomersController(DeltaKeyUpdateContext context)
    {
        _context = context;
    }

    public IActionResult Get() => Ok(_context.Customers.AsNoTracking());

    public IActionResult Put(int key, [FromBody] Delta<DeltaKeyCustomer> patch)
    {
        if (!ModelState.IsValid || patch == null)
        {
            return BadRequest(ModelState);
        }

        DeltaKeyCustomer customer = _context.Customers.AsNoTracking().FirstOrDefault(item => item.Id == key);
        if (customer == null)
        {
            return NotFound();
        }

        patch.Put(customer);
        _context.Update(customer);
        _context.SaveChanges();
        _context.Entry(customer).State = EntityState.Detached;
        return Ok(customer);
    }

    public IActionResult Get(int key)
    {
        DeltaKeyCustomer customer = _context.Customers.AsNoTracking().FirstOrDefault(item => item.Id == key);
        return customer == null ? NotFound() : Ok(customer);
    }

    public IActionResult Patch(int key, [FromBody] Delta<DeltaKeyCustomer> patch)
    {
        if (!ModelState.IsValid || patch == null)
        {
            return BadRequest(ModelState);
        }

        DeltaKeyCustomer customer = _context.Customers.AsNoTracking().FirstOrDefault(item => item.Id == key);
        if (customer == null)
        {
            return NotFound();
        }

        patch.Patch(customer);
        _context.Update(customer);
        _context.SaveChanges();
        _context.Entry(customer).State = EntityState.Detached;
        return Ok(customer);
    }

    public IActionResult Post([FromBody] DeltaKeyCustomer customer)
    {
        if (!ModelState.IsValid || customer == null)
        {
            return BadRequest(ModelState);
        }

        _context.Customers.Add(customer);
        _context.SaveChanges();
        _context.Entry(customer).State = EntityState.Detached;
        return Created(customer);
    }
}

public class DeltaKeyTrackedCustomersController : ODataController
{
    private readonly DeltaKeyUpdateContext _context;

    public DeltaKeyTrackedCustomersController(DeltaKeyUpdateContext context)
    {
        _context = context;
    }

    public IActionResult Get() => Ok(_context.Customers.AsNoTracking());

    public IActionResult Put(int key, [FromBody] Delta<DeltaKeyCustomer> patch)
    {
        if (!ModelState.IsValid || patch == null)
        {
            return BadRequest(ModelState);
        }

        DeltaKeyCustomer customer = _context.Customers.FirstOrDefault(item => item.Id == key);
        if (customer == null)
        {
            return NotFound();
        }

        patch.Put(customer);
        _context.SaveChanges();
        return Ok(customer);
    }

    public IActionResult Get(int key)
    {
        DeltaKeyCustomer customer = _context.Customers.AsNoTracking().FirstOrDefault(item => item.Id == key);
        return customer == null ? NotFound() : Ok(customer);
    }

    public IActionResult Patch(int key, [FromBody] Delta<DeltaKeyCustomer> patch)
    {
        if (!ModelState.IsValid || patch == null)
        {
            return BadRequest(ModelState);
        }

        DeltaKeyCustomer customer = _context.Customers.FirstOrDefault(item => item.Id == key);
        if (customer == null)
        {
            return NotFound();
        }

        patch.Patch(customer);
        _context.SaveChanges();
        return Ok(customer);
    }
}

public class DeltaKeyOrderLinesController : ODataController
{
    private readonly DeltaKeyUpdateStore _store;

    public DeltaKeyOrderLinesController(DeltaKeyUpdateStore store)
    {
        _store = store;
    }

    public IActionResult Get() => Ok(_store.OrderLines);

    public IActionResult Put(int keyOrderId, int keyLineNo, [FromBody] Delta<DeltaKeyOrderLine> patch)
    {
        if (!ModelState.IsValid || patch == null)
        {
            return BadRequest(ModelState);
        }

        DeltaKeyOrderLine line = _store.OrderLines.FirstOrDefault(item => item.OrderId == keyOrderId && item.LineNo == keyLineNo);
        if (line == null)
        {
            return NotFound();
        }

        patch.Put(line);
        return Ok(line);
    }

    public IActionResult Get(int keyOrderId, int keyLineNo)
    {
        DeltaKeyOrderLine line = _store.OrderLines.FirstOrDefault(item => item.OrderId == keyOrderId && item.LineNo == keyLineNo);
        return line == null ? NotFound() : Ok(line);
    }

    public IActionResult Patch(int keyOrderId, int keyLineNo, [FromBody] Delta<DeltaKeyOrderLine> patch)
    {
        if (!ModelState.IsValid || patch == null)
        {
            return BadRequest(ModelState);
        }

        DeltaKeyOrderLine line = _store.OrderLines.FirstOrDefault(item => item.OrderId == keyOrderId && item.LineNo == keyLineNo);
        if (line == null)
        {
            return NotFound();
        }

        patch.Patch(line);
        return Ok(line);
    }
}
