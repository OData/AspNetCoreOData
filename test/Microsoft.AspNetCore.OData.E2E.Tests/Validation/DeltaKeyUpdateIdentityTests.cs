//-----------------------------------------------------------------------------
// <copyright file="DeltaKeyUpdateIdentityTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Deltas;
using Microsoft.AspNetCore.OData.Routing.Controllers;
using Microsoft.AspNetCore.OData.TestCommon;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData.ModelBuilder;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Microsoft.AspNetCore.OData.E2E.Tests.Validation;

public class DeltaKeyUpdateIdentityTests : WebApiTestBase<DeltaKeyUpdateIdentityTests>
{
    public DeltaKeyUpdateIdentityTests(WebApiTestFixture<DeltaKeyUpdateIdentityTests> fixture) : base(fixture)
    {
    }

    protected static void UpdateConfigureServices(IServiceCollection services)
    {
        var builder = new ODataConventionModelBuilder { Namespace = "DeltaKeyModel" };
        var entity = builder.EntitySet<DeltaKeyIdentity>("DeltaKeyIdentities").EntityType;
        entity.HasKey(item => item.Code);
        entity.Property(item => item.Code).Name = "Identity";
        builder.EntityType<DeltaKeyDerivedIdentity>().DerivesFrom<DeltaKeyIdentity>();
        builder.EntitySet<DeltaKeyIdentityChild>("DeltaKeyIdentityChildren");
        builder.EntitySet<DeltaKeyIdentityOther>("DeltaKeyIdentityOthers").EntityType.HasKey(item => item.ParentId);
        services.ConfigureControllers(typeof(DeltaKeyIdentitiesController));
        services.AddControllers().AddOData(options => options.AddRouteComponents("odata", builder.GetEdmModel(), Microsoft.OData.ODataVersion.V401, null));
    }

    [Theory]
    [InlineData("PATCH", "{\"Identity\":\"other\",\"Name\":\"Updated\",\"ParentId\":2}", "Updated", 2)]
    [InlineData("PATCH", "{\"Identity\":\"original\",\"Name\":\"Updated\",\"ParentId\":2}", "Updated", 2)]
    [InlineData("PATCH", "{\"Identity\":\"\",\"Name\":\"Updated\",\"ParentId\":2}", "Updated", 2)]
    [InlineData("PATCH", "{\"@odata.type\":\"#DeltaKeyModel.DeltaKeyDerivedIdentity\",\"Identity\":\"other\",\"Name\":\"Updated\",\"ParentId\":2,\"Extra\":\"Derived\"}", "Updated", 2)]
    [InlineData("PUT", "{\"Identity\":\"other\",\"Name\":\"Updated\",\"ParentId\":2}", "Updated", 2)]
    [InlineData("PUT", "{\"@odata.type\":\"#DeltaKeyModel.DeltaKeyDerivedIdentity\",\"Identity\":\"other\",\"Name\":\"Updated\",\"ParentId\":2,\"Extra\":\"Derived\"}", "Updated", 2)]
    [InlineData("PUT", "{\"Name\":\"Updated\",\"ParentId\":2}", "Updated", 2)]
    [InlineData("PUT", "{}", null, 0)]
    [InlineData("PATCH", "{}", "Original", 10)]
    [InlineData("PATCH", "{\"Name\":null}", null, 10)]
    public async Task Update_PreservesMappedInheritedStringKeyAndWritableLookalikes(string method, string payload, string expectedName, int expectedParentId)
    {
        using var client = CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), "odata/DeltaKeyIdentities('original')");
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        var result = JObject.Parse(content);
        Assert.Equal("original", (string)result["Code"]);
        Assert.Null((string)result["BackingCode"]);
        Assert.Equal(expectedName, (string)result["Name"]);
        Assert.Equal(expectedParentId, (int)result["ParentId"]);
        Assert.DoesNotContain("Code", result["Changed"].Values<string>());
        Assert.DoesNotContain("Code", result["Updatable"].Values<string>());
        Assert.DoesNotContain("Code", result["Unchanged"].Values<string>());
        Assert.Contains("ParentId", result["Updatable"].Values<string>());
        if (payload.Contains("\"Extra\""))
        {
            Assert.Equal("Derived", (string)result["Extra"]);
        }
    }

    [Theory]
    [InlineData("PATCH", "{\"Identity\":\"other\",\"Label\":\"Dynamic\",\"Child\":{\"Id\":42,\"Name\":\"Nested\"}}", "4.0", "Dynamic")]
    [InlineData("PATCH", "{\"Identity\":\"other\",\"Child\":{\"@odata.id\":\"DeltaKeyIdentityChildren(42)\"}}", "4.0", null)]
    [InlineData("PATCH", "{\"Identity\":\"other\",\"Child@odata.bind\":\"DeltaKeyIdentityChildren(42)\"}", "4.0", null)]
    [InlineData("PATCH", "{\"Identity\":\"other\",\"Child\":{\"@id\":\"DeltaKeyIdentityChildren(42)\"}}", "4.01", null)]
    [InlineData("PUT", "{\"Identity\":\"other\",\"Label\":\"Dynamic\",\"Child\":{\"Id\":42,\"Name\":\"Nested\"}}", "4.0", "Dynamic")]
    [InlineData("PUT", "{\"Identity\":\"other\",\"Child\":{\"@odata.id\":\"DeltaKeyIdentityChildren(42)\"}}", "4.0", null)]
    [InlineData("PUT", "{\"Identity\":\"other\",\"Child@odata.bind\":\"DeltaKeyIdentityChildren(42)\"}", "4.0", null)]
    [InlineData("PUT", "{\"Identity\":\"other\",\"Child\":{\"@id\":\"DeltaKeyIdentityChildren(42)\"}}", "4.01", null)]
    public async Task Update_PreservesRelatedIdentityAndOpenProperties(string method, string payload, string version, string expectedLabel)
    {
        using var client = CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), "odata/DeltaKeyIdentities('original')");
        request.Headers.Add("OData-Version", version);
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        var result = JObject.Parse(content);
        Assert.Equal("original", (string)result["Code"]);
        Assert.Equal(42, (int)result["ChildId"]);
        Assert.Equal(expectedLabel, (string)result["Label"]);
        Assert.Contains("Id", result["ChildChanged"].Values<string>());
    }

    [Theory]
    [InlineData("PATCH")]
    [InlineData("PUT")]
    public async Task Update_RootIdentityDoesNotPopulateWritablePropertyFromAnotherEntitySet(string method)
    {
        using var client = CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), "odata/DeltaKeyIdentities('original')");
        request.Content = new StringContent("{\"@odata.id\":\"DeltaKeyIdentityOthers(42)\",\"Name\":\"Updated\"}", Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request);
        var content = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        var result = JObject.Parse(content);
        Assert.Equal("original", (string)result["Code"]);
        Assert.Equal("Updated", (string)result["Name"]);
        Assert.Equal(method == "PUT" ? 0 : 10, (int)result["ParentId"]);
        Assert.DoesNotContain("ParentId", result["Changed"].Values<string>());
        Assert.DoesNotContain("Code", result["Changed"].Values<string>());
    }
}

public class DeltaKeyIdentity
{
    public string Code { get; set; }

    public string Name { get; set; }

    public int ParentId { get; set; }

    public DeltaKeyIdentityChild Child { get; set; }

    public IDictionary<string, object> Properties { get; set; } = new Dictionary<string, object>();
}

public class DeltaKeyDerivedIdentity : DeltaKeyIdentity
{
    public string Extra { get; set; }
}

public class DeltaKeyIdentityChild
{
    public int Id { get; set; }

    public string Name { get; set; }
}

public class DeltaKeyIdentityOther
{
    public int ParentId { get; set; }
}

public class DeltaKeyIdentitiesController : ODataController
{
    public IActionResult Patch(string key, [FromBody] Delta<DeltaKeyIdentity> delta)
    {
        if (!ModelState.IsValid || delta == null)
        {
            return BadRequest(ModelState);
        }

        DeltaKeyIdentity target = delta.StructuredType == typeof(DeltaKeyDerivedIdentity) ? new DeltaKeyDerivedIdentity() : new DeltaKeyIdentity();
        target.Code = key;
        target.Name = "Original";
        target.ParentId = 10;
        delta.Patch(target);
        delta.TryGetPropertyValue("Child", out object childValue);
        Delta<DeltaKeyIdentityChild> child = childValue as Delta<DeltaKeyIdentityChild>;
        target.Properties.TryGetValue("Label", out object label);
        return new JsonResult(new { target.Code, target.Name, target.ParentId, BackingCode = delta.GetInstance().Code, Changed = delta.GetChangedPropertyNames(), Updatable = delta.UpdatableProperties, Unchanged = delta.GetUnchangedPropertyNames(), ChildId = child?.GetInstance().Id, ChildChanged = child?.GetChangedPropertyNames(), Label = label, Extra = (target as DeltaKeyDerivedIdentity)?.Extra }, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = null });
    }

    public IActionResult Put(string key, [FromBody] Delta<DeltaKeyIdentity> delta)
    {
        if (!ModelState.IsValid || delta == null)
        {
            return BadRequest(ModelState);
        }

        DeltaKeyIdentity target = delta.StructuredType == typeof(DeltaKeyDerivedIdentity) ? new DeltaKeyDerivedIdentity() : new DeltaKeyIdentity();
        target.Code = key;
        target.Name = "Original";
        target.ParentId = 10;
        delta.Put(target);
        delta.TryGetPropertyValue("Child", out object childValue);
        Delta<DeltaKeyIdentityChild> child = childValue as Delta<DeltaKeyIdentityChild>;
        target.Properties.TryGetValue("Label", out object label);
        return new JsonResult(new { target.Code, target.Name, target.ParentId, BackingCode = delta.GetInstance().Code, Changed = delta.GetChangedPropertyNames(), Updatable = delta.UpdatableProperties, Unchanged = delta.GetUnchangedPropertyNames(), ChildId = child?.GetInstance().Id, ChildChanged = child?.GetChangedPropertyNames(), Label = label, Extra = (target as DeltaKeyDerivedIdentity)?.Extra }, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = null });
    }
}
