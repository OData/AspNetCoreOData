//-----------------------------------------------------------------------------
// <copyright file="DeltaNestedUpdatablePropertiesTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Net;
using System.Net.Http;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Deltas;
using Microsoft.AspNetCore.OData.Routing.Controllers;
using Microsoft.AspNetCore.OData.TestCommon;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData.ModelBuilder;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Microsoft.AspNetCore.OData.E2E.Tests.Validation;

public class DeltaNestedUpdatablePropertiesTests : WebApiTestBase<DeltaNestedUpdatablePropertiesTests>
{
    public DeltaNestedUpdatablePropertiesTests(WebApiTestFixture<DeltaNestedUpdatablePropertiesTests> fixture) : base(fixture)
    {
    }

    protected static void UpdateConfigureServices(IServiceCollection services)
    {
        ODataConventionModelBuilder builder = new ODataConventionModelBuilder();
        builder.EntitySet<DeltaNullCustomer>("DeltaNullCustomers");
        services.ConfigureControllers(typeof(DeltaNullCustomersController));
        services.AddControllers().AddOData(options => options.AddRouteComponents("odata", builder.GetEdmModel()));
    }

    [Theory]
    [InlineData("PATCH", 0, "Sammamish", "WA", 98074)]
    [InlineData("PUT", 0, "Sammamish", "WA", 98074)]
    [InlineData("PATCH", 1, null, "WA", 98074)]
    [InlineData("PUT", 1, null, "WA", 98074)]
    [InlineData("PATCH", 2, null, null, 0)]
    [InlineData("PUT", 2, null, null, 0)]
    [InlineData("PATCH", 3, "Sammamish", "WA", 98074)]
    [InlineData("PUT", 3, "Sammamish", "WA", 98074)]
    [InlineData("PATCH", 4, null, null, 98074)]
    [InlineData("PUT", 4, null, null, 98074)]
    [InlineData("PATCH", 6, "Redmond", "WA", 98074)]
    [InlineData("PUT", 6, "Redmond", "WA", 98074)]
    public async Task ApplyNestedChanges_HonorsTheConfiguredChildProperties(string method, int mode, string city, string state, int zipCode)
    {
        using var client = CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), $"odata/DeltaNullCustomers({mode})");
        request.Content = new StringContent("{\"FirstName\":\"Updated\",\"Address\":{\"City\":\"Sammamish\",\"State\":\"WA\",\"ZipCode\":98074}}", Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        var result = JObject.Parse(content);
        Assert.Equal("Updated", (string)result["FirstName"]);
        Assert.Equal(city, (string)result["Address"]["City"]);
        Assert.Equal(state, (string)result["Address"]["State"]);
        Assert.Equal(zipCode, (int)result["Address"]["ZipCode"]);
    }

    [Theory]
    [InlineData("PATCH", "{\"FirstName\":\"Updated\",\"Address\":null}")]
    [InlineData("PUT", "{\"FirstName\":\"Updated\",\"Address\":null}")]
    [InlineData("PATCH", "{\"FirstName\":\"Updated\"}")]
    [InlineData("PUT", "{\"FirstName\":\"Updated\"}")]
    public async Task ApplyNestedChanges_PreservesANullOrOmittedChild(string method, string payload)
    {
        using var client = CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), "odata/DeltaNullCustomers(1)");
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        var result = JObject.Parse(content);
        Assert.Equal("Updated", (string)result["FirstName"]);
        Assert.Equal(JTokenType.Null, result["Address"].Type);
    }

    [Theory]
    [InlineData("PATCH", 110)]
    [InlineData("PUT", 110)]
    [InlineData("PATCH", 111)]
    [InlineData("PUT", 111)]
    public async Task ApplyDynamicChanges_AllowsDictionaryPropertyClearedDuringMaterializationOverHttp(string method, int key)
    {
        using var client = CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), $"odata/DeltaNullCustomers({key})");
        request.Content = new StringContent("{\"Office\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"Incoming\"}}", Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        Assert.True(response.IsSuccessStatusCode, content);
        var result = JObject.Parse(content);
        Assert.Equal("Later", (string)result["Office"]["City"]);
    }

    [Theory]
    [InlineData("PATCH", 100)]
    [InlineData("PUT", 100)]
    [InlineData("PATCH", 101)]
    [InlineData("PUT", 101)]
    [InlineData("PATCH", 102)]
    [InlineData("PUT", 102)]
    [InlineData("PATCH", 103)]
    [InlineData("PUT", 103)]
    public async Task ApplyDynamicChanges_InvokesSubclassCopyAfterMaterializationOverHttp(string method, int key)
    {
        using var client = CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), $"odata/DeltaNullCustomers({key})");
        request.Content = new StringContent("{\"First\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"First\"},\"Office\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"Incoming\"}}", Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        Assert.True(response.IsSuccessStatusCode, content);
        var result = JObject.Parse(content);
        Assert.Equal("Custom", (string)result["Office"]["City"]);
        Assert.Equal("First", (string)result["First"]["City"]);
    }

    [Theory]
    [InlineData("PATCH", 70, "scalar")]
    [InlineData("PUT", 70, "scalar")]
    [InlineData("PATCH", 80, "scalar")]
    [InlineData("PUT", 80, "scalar")]
    [InlineData("PATCH", 71, "null")]
    [InlineData("PUT", 71, "null")]
    [InlineData("PATCH", 81, "null")]
    [InlineData("PUT", 81, "null")]
    [InlineData("PATCH", 72, "object")]
    [InlineData("PUT", 72, "object")]
    [InlineData("PATCH", 82, "object")]
    [InlineData("PUT", 82, "object")]
    [InlineData("PATCH", 73, "delta")]
    [InlineData("PUT", 73, "delta")]
    [InlineData("PATCH", 83, "delta")]
    [InlineData("PUT", 83, "delta")]
    [InlineData("PATCH", 74, "custom")]
    [InlineData("PUT", 74, "custom")]
    [InlineData("PATCH", 84, "custom")]
    [InlineData("PUT", 84, "custom")]
    [InlineData("PATCH", 75, "readd")]
    [InlineData("PUT", 75, "readd")]
    [InlineData("PATCH", 85, "readd")]
    [InlineData("PUT", 85, "readd")]
    public async Task ApplyDynamicChanges_HonorsBackingDictionaryReplacementsOverHttp(string method, int key, string mode)
    {
        const string payload = "{\"Office\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"Stale\",\"State\":\"Stale state\",\"ZipCode\":1},\"Sibling\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"Restricted sibling\",\"State\":\"Sibling state\",\"ZipCode\":2},\"Neighbor\":\"retained\"}";
        using var client = CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), $"odata/DeltaNullCustomers({key})");
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request);
        string content = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        JObject result = JObject.Parse(content);
        Assert.Equal("retained", (string)result["Neighbor"]);
        Assert.Null((string)result["Sibling"]["City"]);
        Assert.Equal("Sibling state", (string)result["Sibling"]["State"]);
        if (mode == "null")
        {
            Assert.Null(result["Office"]);
        }
        else if (mode == "scalar")
        {
            Assert.Equal(JTokenType.Integer, result["Office"].Type);
            Assert.Equal(42, (int)result["Office"]);
        }
        else if (mode == "object" || mode == "readd")
        {
            Assert.Equal("Replacement object", (string)result["Office"]["City"]);
            Assert.Equal("Replacement state", (string)result["Office"]["State"]);
            Assert.Equal(7, (int)result["Office"]["ZipCode"]);
        }
        else if (mode == "delta")
        {
            Assert.Equal("Replacement delta", (string)result["Office"]["City"]);
            Assert.Null((string)result["Office"]["State"]);
            Assert.Equal(9, (int)result["Office"]["ZipCode"]);
        }
        else
        {
            Assert.Equal("Replacement custom", (string)result["Office"]["City"]);
            Assert.Equal("Custom state", (string)result["Office"]["State"]);
            Assert.Equal(11, (int)result["Office"]["ZipCode"]);
        }
    }

    [Theory]
    [InlineData("PATCH", 10, "{\"Office\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"Sammamish\",\"State\":\"WA\",\"ZipCode\":98074},\"Neighbor\":\"retained\"}", "Sammamish", "WA", 98074, true)]
    [InlineData("PUT", 10, "{\"Office\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"Sammamish\",\"State\":\"WA\",\"ZipCode\":98074},\"Neighbor\":\"retained\"}", "Sammamish", "WA", 98074, true)]
    [InlineData("PATCH", 11, "{\"Office\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"Sammamish\",\"State\":\"WA\",\"ZipCode\":98074},\"Neighbor\":\"retained\"}", null, "WA", 98074, true)]
    [InlineData("PUT", 11, "{\"Office\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"Sammamish\",\"State\":\"WA\",\"ZipCode\":98074},\"Neighbor\":\"retained\"}", null, "WA", 98074, true)]
    [InlineData("PATCH", 12, "{\"Office\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"Sammamish\",\"State\":\"WA\",\"ZipCode\":98074},\"Neighbor\":\"retained\"}", null, null, 98074, true)]
    [InlineData("PUT", 12, "{\"Office\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"Sammamish\",\"State\":\"WA\",\"ZipCode\":98074},\"Neighbor\":\"retained\"}", null, null, 98074, true)]
    [InlineData("PATCH", 13, "{\"Office\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"Sammamish\",\"State\":\"WA\",\"ZipCode\":98074},\"Neighbor\":\"retained\"}", null, null, 0, true)]
    [InlineData("PUT", 13, "{\"Office\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"Sammamish\",\"State\":\"WA\",\"ZipCode\":98074},\"Neighbor\":\"retained\"}", null, null, 0, true)]
    [InlineData("PATCH", 14, "{\"Office\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"Sammamish\",\"State\":\"WA\",\"ZipCode\":98074},\"Neighbor\":\"retained\"}", "Sammamish", "WA", 98074, true)]
    [InlineData("PUT", 14, "{\"Office\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"Sammamish\",\"State\":\"WA\",\"ZipCode\":98074},\"Neighbor\":\"retained\"}", "Sammamish", "WA", 98074, true)]
    [InlineData("PATCH", 15, "{\"Office\":null,\"Neighbor\":\"retained\"}", null, null, 0, false)]
    [InlineData("PUT", 15, "{\"Office\":null,\"Neighbor\":\"retained\"}", null, null, 0, false)]
    [InlineData("PATCH", 16, "{\"Neighbor\":\"retained\"}", "Original", "OR", 1, true)]
    [InlineData("PUT", 16, "{\"Neighbor\":\"retained\"}", null, null, 0, false)]
    public async Task ApplyDynamicChanges_HonorsCurrentSelectionsOverHttp(string method, int mode, string payload, string city, string state, int zipCode, bool hasOffice)
    {
        using var client = CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), $"odata/DeltaNullCustomers({mode})");
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        var result = JObject.Parse(content);
        Assert.Equal("retained", (string)result["Neighbor"]);
        Assert.Equal(hasOffice, result["Office"] != null);
        if (hasOffice)
        {
            Assert.Equal(city, (string)result["Office"]["City"]);
            Assert.Equal(state, (string)result["Office"]["State"]);
            Assert.Equal(zipCode, (int)result["Office"]["ZipCode"]);
        }
    }

    [Theory]
    [InlineData("PATCH", 30, "object", null, "WA", 98074)]
    [InlineData("PUT", 30, "object", null, "WA", 98074)]
    [InlineData("PATCH", 31, "object", null, null, 0)]
    [InlineData("PUT", 31, "object", null, null, 0)]
    [InlineData("PATCH", 32, "object", "Sammamish", "WA", 98074)]
    [InlineData("PUT", 32, "object", "Sammamish", "WA", 98074)]
    [InlineData("PATCH", 33, "scalar", null, null, 0)]
    [InlineData("PUT", 33, "scalar", null, null, 0)]
    [InlineData("PATCH", 34, "absent", null, null, 0)]
    [InlineData("PUT", 34, "absent", null, null, 0)]
    [InlineData("PATCH", 35, "object", "Original", "OR", 1)]
    [InlineData("PUT", 35, "absent", null, null, 0)]
    public async Task ApplyDynamicChanges_ObservesSelectionsAndReplacementsAfterMaterializationOverHttp(string method, int mode, string kind, string city, string state, int zipCode)
    {
        const string payload = "{\"Office\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"Sammamish\",\"State\":\"WA\",\"ZipCode\":98074},\"Neighbor\":\"retained\"}";
        using var client = CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), $"odata/DeltaNullCustomers({mode})");
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        var result = JObject.Parse(content);
        Assert.Equal("retained", (string)result["Neighbor"]);
        if (kind == "absent")
        {
            Assert.Null(result["Office"]);
        }
        else if (kind == "scalar")
        {
            Assert.Equal(42, (int)result["Office"]);
        }
        else
        {
            Assert.Equal(city, (string)result["Office"]["City"]);
            Assert.Equal(state, (string)result["Office"]["State"]);
            Assert.Equal(zipCode, (int)result["Office"]["ZipCode"]);
        }
    }

    [Theory]
    [InlineData("PATCH", 0, false)]
    [InlineData("PUT", 0, false)]
    [InlineData("PATCH", 0, true)]
    [InlineData("PUT", 0, true)]
    [InlineData("PATCH", 1, false)]
    [InlineData("PUT", 1, false)]
    [InlineData("PATCH", 1, true)]
    [InlineData("PUT", 1, true)]
    [InlineData("PATCH", 2, false)]
    [InlineData("PUT", 2, false)]
    [InlineData("PATCH", 2, true)]
    [InlineData("PUT", 2, true)]
    [InlineData("PATCH", 3, false)]
    [InlineData("PUT", 3, false)]
    [InlineData("PATCH", 3, true)]
    [InlineData("PUT", 3, true)]
    [InlineData("PATCH", 4, false)]
    [InlineData("PUT", 4, false)]
    [InlineData("PATCH", 4, true)]
    [InlineData("PUT", 4, true)]
    public async Task ApplyDynamicChanges_UsesCurrentChildAfterClearOverHttp(string method, int mode, bool includeSecondChild)
    {
        string payload = includeSecondChild
            ? "{\"Office\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"Original office\",\"State\":\"WA\",\"ZipCode\":98074},\"Branch\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"Original branch\",\"State\":\"BC\",\"ZipCode\":111},\"Neighbor\":\"retained\"}"
            : "{\"Office\":{\"@odata.type\":\"#Microsoft.AspNetCore.OData.E2E.Tests.Validation.DeltaNullAddress\",\"City\":\"Original office\",\"State\":\"WA\",\"ZipCode\":98074},\"Neighbor\":\"retained\"}";
        int key = 40 + mode + (includeSecondChild ? 5 : 0);
        using var client = CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), $"odata/DeltaNullCustomers({key})");
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        var result = JObject.Parse(content);
        Assert.Equal("retained", (string)result["Neighbor"]);
        Assert.Equal("True", response.Headers.GetValues("X-Office-Current").Single());
        Assert.Equal((mode != 0).ToString(), response.Headers.GetValues("X-Office-Replaced").Single());
        Assert.Equal(mode == 0 ? "Original office" : mode == 2 || mode == 3 ? "Current office" : mode == 4 ? "Final office" : null, (string)result["Office"]["City"]);
        Assert.Equal(mode == 0 ? "WA" : mode == 3 ? "Current office state" : null, (string)result["Office"]["State"]);
        Assert.Equal(mode == 0 ? 98074 : mode == 3 ? 123 : mode == 4 ? 456 : 0, (int)result["Office"]["ZipCode"]);
        Assert.NotEqual("Intermediate office", (string)result["Office"]["City"]);
        Assert.NotEqual("Intermediate office state", (string)result["Office"]["State"]);
        Assert.Equal(includeSecondChild, result["Branch"] != null);
        if (includeSecondChild)
        {
            Assert.Equal("True", response.Headers.GetValues("X-Branch-Current").Single());
            Assert.Equal((mode != 0).ToString(), response.Headers.GetValues("X-Branch-Replaced").Single());
            Assert.Equal(mode == 0 ? "Original branch" : mode == 2 || mode == 3 ? "Current branch" : mode == 4 ? "Final branch" : null, (string)result["Branch"]["City"]);
            Assert.Equal(mode == 0 ? "BC" : mode == 3 ? "Current branch state" : null, (string)result["Branch"]["State"]);
            Assert.Equal(mode == 0 ? 111 : mode == 3 ? 321 : mode == 4 ? 654 : 0, (int)result["Branch"]["ZipCode"]);
            Assert.NotEqual("Intermediate branch", (string)result["Branch"]["City"]);
            Assert.NotEqual("Intermediate branch state", (string)result["Branch"]["State"]);
        }
    }

    [Theory]
    [InlineData("PATCH", 20, "Safe", true)]
    [InlineData("PUT", 20, "Safe", true)]
    [InlineData("PATCH", 21, "Safe", true)]
    [InlineData("PUT", 21, "Safe", true)]
    [InlineData("PATCH", 22, "Safe", true)]
    [InlineData("PUT", 22, "Safe", true)]
    public async Task ApplyNestedChanges_PreservesUnfilteredSiblingInstancesOverHttp(string method, int mode, string safeCity, bool safeReused)
    {
        const string payload = "{\"Parent\":{\"Filtered\":{\"City\":\"Filtered\",\"State\":\"WA\"},\"Safe\":{\"City\":\"Safe\"},\"SecondFiltered\":{\"City\":\"Second\"}}}";
        using var client = CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), $"odata/DeltaNullCustomers({mode})");
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        var result = JObject.Parse(content);
        Assert.Equal(mode == 20 ? "Filtered" : null, (string)result["Parent"]["Filtered"]["City"]);
        Assert.Equal("WA", (string)result["Parent"]["Filtered"]["State"]);
        Assert.Equal(safeCity, (string)result["Parent"]["Safe"]["City"]);
        Assert.Equal(mode == 22 ? null : "Second", (string)result["Parent"]["SecondFiltered"]["City"]);
        Assert.Equal(safeReused.ToString(), response.Headers.GetValues("X-Safe-Reused").Single());
    }
}

public class DeltaNullCustomer
{
    public int Id { get; set; }
    public string FirstName { get; set; }
    public DeltaNullAddress Address { get; set; }
    public DeltaSiblingParent Parent { get; set; }
    public IDictionary<string, object> DynamicProperties { get; set; }
}

public class DeltaNullAddress
{
    public string City { get; set; }
    public string State { get; set; }
    public int ZipCode { get; set; }
}

public class ClearingDeltaDynamicDictionary : Dictionary<string, object>, IDictionary<string, object>
{
    public Action OnClear { get; set; }

    public new void Clear()
    {
        base.Clear();
        OnClear?.Invoke();
    }
}

public class DeltaSiblingParent
{
    public DeltaNullAddress Filtered { get; set; }
    public DeltaNullAddress Safe { get; set; }
    public DeltaNullAddress SecondFiltered { get; set; }
}

public class DeltaNullCustomersController : ODataController
{
    [HttpPatch("odata/DeltaNullCustomers({key})")]
    [HttpPut("odata/DeltaNullCustomers({key})")]
    public IActionResult Apply(int key, [FromBody] Delta<DeltaNullCustomer> delta)
    {
        DeltaNullCustomer original = new DeltaNullCustomer
        {
            Id = key,
            Address = key == 6 ? new DeltaNullAddress { City = "Redmond", State = "OR", ZipCode = 1 } : null,
            DynamicProperties = new Dictionary<string, object>
            {
                ["Office"] = new DeltaNullAddress { City = "Original", State = "OR", ZipCode = 1 },
                ["Neighbor"] = "original"
            }
        };
        if (delta.TryGetPropertyValue("Address", out object value) && value is Delta<DeltaNullAddress> address)
        {
            if (key == 2)
            {
                address.UpdatableProperties.Clear();
            }
            else if (key != 0)
            {
                address.UpdatableProperties.Remove("City");
                if (key == 3)
                {
                    address.UpdatableProperties.Add("City");
                }
                else if (key == 4)
                {
                    address.UpdatableProperties.Remove("State");
                }
            }
        }

        if (delta.TryGetPropertyValue("Office", out object officeValue) && officeValue is Delta<DeltaNullAddress> office)
        {
            if (key == 110 || key == 111)
            {
                DeltaNullCustomer instance = delta.GetInstance();
                int clears = 0;
                ClearingDeltaDynamicDictionary dictionary = new ClearingDeltaDynamicDictionary
                {
                    ["Office"] = office,
                    OnClear = () =>
                    {
                        clears++;
                        if (key == 111)
                        {
                            instance.DynamicProperties = null;
                        }
                    }
                };
                instance.DynamicProperties = dictionary;
                Exception exception = Record.Exception(() =>
                {
                    if (HttpMethods.IsPut(Request.Method))
                    {
                        delta.Put(instance);
                    }
                    else
                    {
                        delta.Patch(instance);
                    }
                });
                if (exception != null || clears != (HttpMethods.IsPut(Request.Method) && key == 110 ? 2 : 1) || !ReferenceEquals(dictionary["Office"], office.GetInstance()) ||
                    (key == 111 ? instance.DynamicProperties != null : !ReferenceEquals(instance.DynamicProperties, dictionary)))
                {
                    return BadRequest("Dictionary materialization did not complete as expected.");
                }

                instance.DynamicProperties = dictionary;
                dictionary.OnClear = null;
                office.TrySetPropertyValue("City", "Later");
            }
            else if (key >= 100 && key <= 103)
            {
                var custom = new CustomCopyDeltaNullAddress();
                custom.TrySetPropertyValue("City", "Incoming");
                delta.TrySetPropertyValue("Office", custom);
                if (key != 100)
                {
                    delta.Patch(delta.GetInstance());
                }
                if (key == 102)
                {
                    custom.Clear();
                }
                else if (key == 103)
                {
                    delta.TrySetPropertyValue("Office", null);
                    delta.TrySetPropertyValue("Office", custom);
                }
                custom.TrySetPropertyValue("City", "Later");
            }
            else if (key >= 70 && key <= 85)
            {
                delta.TryGetPropertyValue("Sibling", out object siblingValue);
                Delta<DeltaNullAddress> sibling = siblingValue as Delta<DeltaNullAddress>;
                if (key >= 80)
                {
                    delta.Patch(delta.GetInstance());
                }

                sibling.UpdatableProperties.Remove("City");
                IDictionary<string, object> backingDictionary = delta.GetInstance().DynamicProperties;
                int mode = key % 10;
                object replacement;
                if (mode == 0)
                {
                    replacement = 42;
                }
                else if (mode == 1)
                {
                    replacement = null;
                }
                else if (mode == 3)
                {
                    var replacementDelta = new Delta<DeltaNullAddress>();
                    replacementDelta.TrySetPropertyValue("City", "Replacement delta");
                    replacementDelta.TrySetPropertyValue("State", "Ignored state");
                    replacementDelta.TrySetPropertyValue("ZipCode", 9);
                    replacementDelta.UpdatableProperties.Remove("State");
                    replacement = replacementDelta;
                }
                else if (mode == 4)
                {
                    var replacementDelta = new CompatibleDeltaNullAddressDelta();
                    replacementDelta.TrySetPropertyValue("City", "Replacement custom");
                    replacementDelta.TrySetPropertyValue("State", "Custom state");
                    replacementDelta.TrySetPropertyValue("ZipCode", 11);
                    replacement = replacementDelta;
                }
                else
                {
                    replacement = new DeltaNullAddress { City = "Replacement object", State = "Replacement state", ZipCode = 7 };
                }

                if (mode == 5)
                {
                    backingDictionary.Remove("Office");
                }

                backingDictionary["Office"] = replacement;
            }
            else if (key >= 40 && key <= 49)
            {
                Delta<DeltaNullAddress> branch = null;
                if (delta.TryGetPropertyValue("Branch", out object branchValue))
                {
                    branch = branchValue as Delta<DeltaNullAddress>;
                }

                delta.Patch(delta.GetInstance());
                DeltaNullAddress materializedOffice = office.GetInstance();
                DeltaNullAddress materializedBranch = branch?.GetInstance();
                int mode = (key - 40) % 5;
                if (mode != 0)
                {
                    office.Clear();
                    branch?.Clear();
                }

                if (mode == 2)
                {
                    office.TrySetPropertyValue("City", "Current office");
                    branch?.TrySetPropertyValue("City", "Current branch");
                }
                else if (mode == 3)
                {
                    office.TrySetPropertyValue("City", "Current office");
                    office.TrySetPropertyValue("State", "Current office state");
                    office.TrySetPropertyValue("ZipCode", 123);
                    branch?.TrySetPropertyValue("City", "Current branch");
                    branch?.TrySetPropertyValue("State", "Current branch state");
                    branch?.TrySetPropertyValue("ZipCode", 321);
                }
                else if (mode == 4)
                {
                    office.TrySetPropertyValue("City", "Intermediate office");
                    office.TrySetPropertyValue("State", "Intermediate office state");
                    office.Clear();
                    office.TrySetPropertyValue("City", "Final office");
                    office.TrySetPropertyValue("ZipCode", 456);
                    if (branch != null)
                    {
                        branch.TrySetPropertyValue("City", "Intermediate branch");
                        branch.TrySetPropertyValue("State", "Intermediate branch state");
                        branch.Clear();
                        branch.TrySetPropertyValue("City", "Final branch");
                        branch.TrySetPropertyValue("ZipCode", 654);
                    }
                }

                original.DynamicProperties.Remove("Office");
                delta.TrySetPropertyValue("Neighbor", "retained");
                if (HttpMethods.IsPut(Request.Method))
                {
                    delta.Put(original);
                }
                else
                {
                    delta.Patch(original);
                }

                Response.Headers["X-Office-Current"] = ReferenceEquals(office.GetInstance(), original.DynamicProperties["Office"]).ToString();
                Response.Headers["X-Office-Replaced"] = (!ReferenceEquals(materializedOffice, office.GetInstance())).ToString();
                if (branch != null)
                {
                    Response.Headers["X-Branch-Current"] = ReferenceEquals(branch.GetInstance(), original.DynamicProperties["Branch"]).ToString();
                    Response.Headers["X-Branch-Replaced"] = (!ReferenceEquals(materializedBranch, branch.GetInstance())).ToString();
                }

                return Ok(original);
            }
            else if (key >= 30 && key <= 35)
            {
                delta.Patch(delta.GetInstance());
                if (key == 30 || key == 32)
                {
                    office.UpdatableProperties.Remove("City");
                    if (key == 32)
                    {
                        office.UpdatableProperties.Add("City");
                    }
                }
                else if (key == 31)
                {
                    office.UpdatableProperties.Clear();
                }
                else if (key == 35)
                {
                    delta.Clear();
                    delta.TrySetPropertyValue("Neighbor", "retained");
                }
                else
                {
                    delta.TrySetPropertyValue("Office", key == 34 ? null : (object)42);
                }
            }
            else if (key == 13)
            {
                office.UpdatableProperties.Clear();
            }
            else if (key != 10)
            {
                office.UpdatableProperties.Remove("City");
                if (key == 12)
                {
                    office.UpdatableProperties.Remove("State");
                }
                else if (key == 14)
                {
                    office.UpdatableProperties.Add("City");
                }
            }
        }

        Delta<DeltaNullAddress> safe = null;
        if (delta.TryGetPropertyValue("Parent", out object parentValue) && parentValue is Delta<DeltaSiblingParent> parent)
        {
            parent.TryGetPropertyValue("Filtered", out object filteredValue);
            parent.TryGetPropertyValue("Safe", out object safeValue);
            parent.TryGetPropertyValue("SecondFiltered", out object secondFilteredValue);
            Delta<DeltaNullAddress> filtered = filteredValue as Delta<DeltaNullAddress>;
            safe = safeValue as Delta<DeltaNullAddress>;
            Delta<DeltaNullAddress> secondFiltered = secondFilteredValue as Delta<DeltaNullAddress>;
            if (key == 21 || key == 22)
            {
                filtered.UpdatableProperties.Remove("City");
            }

            if (key == 22)
            {
                secondFiltered.UpdatableProperties.Remove("City");
            }
        }

        if (HttpMethods.IsPut(Request.Method))
        {
            delta.Put(original);
        }
        else
        {
            delta.Patch(original);
        }

        if (safe != null)
        {
            Response.Headers["X-Safe-Reused"] = ReferenceEquals(safe.GetInstance(), original.Parent.Safe).ToString();
        }

        return Ok(original);
    }
}

public class CustomCopyDeltaNullAddress : Delta<DeltaNullAddress>
{
    public new void CopyChangedValues(DeltaNullAddress original)
    {
        original.City = "Custom";
    }
}

public class CompatibleDeltaNullAddressDelta : IDelta
{
    private readonly Delta<DeltaNullAddress> _inner = new Delta<DeltaNullAddress>();

    public DeltaItemKind Kind => _inner.Kind;

    public void Clear() => _inner.Clear();

    public bool TrySetPropertyValue(string name, object value) => _inner.TrySetPropertyValue(name, value);

    public bool TryGetPropertyValue(string name, out object value) => _inner.TryGetPropertyValue(name, out value);

    public bool TryGetPropertyType(string name, out Type type) => _inner.TryGetPropertyType(name, out type);

    public IEnumerable<string> GetChangedPropertyNames() => _inner.GetChangedPropertyNames();

    public IEnumerable<string> GetUnchangedPropertyNames() => _inner.GetUnchangedPropertyNames();

    public IDictionary<string, object> GetDeltaNestedNavigationProperties() => _inner.GetDeltaNestedNavigationProperties();

    public DeltaNullAddress GetInstance() => _inner.GetInstance();

    public void CopyChangedValues(DeltaNullAddress original) => _inner.CopyChangedValues(original);
}
