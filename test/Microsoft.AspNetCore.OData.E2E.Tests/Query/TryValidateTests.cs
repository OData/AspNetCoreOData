//-----------------------------------------------------------------------------
// <copyright file="TryValidateTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.E2E.Tests.MinimalApis;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Query.Validator;
using Microsoft.AspNetCore.OData.Routing.Controllers;
using Microsoft.AspNetCore.OData.TestCommon;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Microsoft.AspNetCore.OData.E2E.Tests.Query;

public class TryValidateTests : WebODataTestBase<TryValidateTests.Startup>
{
    public class Startup : TestStartupBase
    {
        private IEdmModel _model;

        public override void ConfigureServices(IServiceCollection services)
        {
            var builder = new ODataConventionModelBuilder();
            builder.EntitySet<MiniTodo>("TryValidateTodos");
            builder.EntitySet<MiniTask>("Tasks");
            _model = builder.GetEdmModel();

            services.ConfigureControllers(typeof(TryValidateTodosController));
            services.AddSingleton<IMiniTodoTaskRepository, MiniTodoTaskInMemoryRepository>();
            services.AddControllers().AddOData(options => options.AddRouteComponents("odata", _model).EnableQueryFeatures(2));
        }

        public override void Configure(IApplicationBuilder app, IWebHostEnvironment env)
        {
            app.UseRouting();
            app.UseEndpoints(endpoints =>
            {
                endpoints.MapControllers();
                endpoints.MapGet("minimal/todos", object (IMiniTodoTaskRepository repository, ODataQueryOptions<MiniTodo> options) =>
                {
                    var settings = new ODataValidationSettings
                    {
                        AllowedQueryOptions = AllowedQueryOptions.Skip | AllowedQueryOptions.Top | AllowedQueryOptions.Filter | AllowedQueryOptions.OrderBy | AllowedQueryOptions.Count | AllowedQueryOptions.Select | AllowedQueryOptions.Expand,
                        MaxSkip = 1, MaxTop = 2, MaxNodeCount = 10
                    };
                    if (!options.TryValidate(settings, out IEnumerable<string> errors))
                    {
                        return TypedResults.BadRequest(new { errors });
                    }

                    return options.ApplyTo(repository.GetTodos().AsQueryable());
                }).WithODataModel(_model).WithODataResult().WithODataOptions(options => options.EnableAll().SetMaxTop(2));
            });
        }
    }

    public TryValidateTests(WebODataTestFixture<Startup> fixture)
        : base(fixture)
    {
    }

    [Theory]
    [InlineData("odata/TryValidateTodos", "", new[] { 1, 2, 3, 4 })]
    [InlineData("minimal/todos", "", new[] { 1, 2, 3, 4 })]
    [InlineData("odata/TryValidateTodos", "$top=0", new int[0])]
    [InlineData("minimal/todos", "$top=0", new int[0])]
    [InlineData("odata/TryValidateTodos", "$skip=1&$top=2", new[] { 2, 3 })]
    [InlineData("minimal/todos", "$skip=1&$top=2", new[] { 2, 3 })]
    public async Task TryValidate_EmptyAndBoundaryQueries_ReturnExpectedEntities(string endpoint, string query, int[] expectedIds)
    {
        using HttpResponseMessage response = await Client.GetAsync($"{endpoint}?{query}");
        JObject payload = JObject.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expectedIds, payload["value"].Select(value => (int)value["Id"]));
        Assert.Null(payload["errors"]);
    }

    [Theory]
    [InlineData("odata/TryValidateTodos")]
    [InlineData("minimal/todos")]
    public async Task TryValidate_CombinedValidOptions_AreAppliedToTheResponse(string endpoint)
    {
        using HttpResponseMessage response = await Client.GetAsync($"{endpoint}?$filter=Id gt 1&$orderby=Id desc&$skip=1&$top=1&$count=true&$select=Id,Title,Id");
        JObject payload = JObject.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, (int)payload["@odata.count"]);
        JObject todo = Assert.IsType<JObject>(Assert.Single(payload["value"]));
        Assert.Equal(3, (int)todo["Id"]);
        Assert.Equal("Shopping", (string)todo["Title"]);
        Assert.Equal(new[] { "Id", "Title" }, todo.Properties().Select(property => property.Name).OrderBy(name => name));
    }

    [Theory]
    [InlineData("odata/TryValidateTodos")]
    [InlineData("minimal/todos")]
    public async Task TryValidate_CollectionFilterAndExpansion_ReturnExpectedNestedEntities(string endpoint)
    {
        using HttpResponseMessage response = await Client.GetAsync($"{endpoint}?$filter=Tasks/any(t:t/Priority eq 3)&$expand=Tasks&$select=Id,Tasks");
        JObject payload = JObject.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JToken todo = Assert.Single(payload["value"]);
        Assert.Equal(3, (int)todo["Id"]);
        Assert.Equal(new[] { 31, 32 }, todo["Tasks"].Select(task => (int)task["Id"]));
    }

    [Theory]
    [InlineData("odata/TryValidateTodos")]
    [InlineData("minimal/todos")]
    public async Task TryValidate_MultipleFailures_ReturnEachIndependentErrorInOrder(string endpoint)
    {
        using HttpResponseMessage skipResponse = await Client.GetAsync($"{endpoint}?$skip=2");
        using HttpResponseMessage topResponse = await Client.GetAsync($"{endpoint}?$top=3");
        using HttpResponseMessage filterResponse = await Client.GetAsync($"{endpoint}?$filter=Id eq");
        using HttpResponseMessage response = await Client.GetAsync($"{endpoint}?$skip=2&$top=3&$filter=Id eq");
        JObject skipPayload = JObject.Parse(await skipResponse.Content.ReadAsStringAsync());
        JObject topPayload = JObject.Parse(await topResponse.Content.ReadAsStringAsync());
        JObject filterPayload = JObject.Parse(await filterResponse.Content.ReadAsStringAsync());
        JObject payload = JObject.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, skipResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, topResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, filterResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(new[] { (string)Assert.Single(skipPayload["errors"]), (string)Assert.Single(topPayload["errors"]), (string)Assert.Single(filterPayload["errors"]) }, payload["errors"].Values<string>());
        Assert.Null(payload["value"]);
    }

    [Theory]
    [InlineData("odata/TryValidateTodos", "$top=3&$filter=MissingProperty eq 1", 2)]
    [InlineData("minimal/todos", "$top=3&$filter=MissingProperty eq 1", 2)]
    [InlineData("odata/TryValidateTodos", "$top=3&$filter=Id eq 1&$filter=Id eq 2", 2)]
    [InlineData("minimal/todos", "$top=3&$filter=Id eq 1&$filter=Id eq 2", 2)]
    [InlineData("odata/TryValidateTodos", "$top=3&$orderby=MissingProperty", 2)]
    [InlineData("minimal/todos", "$top=3&$orderby=MissingProperty", 2)]
    [InlineData("odata/TryValidateTodos", "$top=3&$expand=Tasks($select=MissingProperty)", 2)]
    [InlineData("minimal/todos", "$top=3&$expand=Tasks($select=MissingProperty)", 2)]
    // Existing count validation checks countability; parsing the value is deferred until ApplyTo.
    [InlineData("odata/TryValidateTodos", "$top=3&$count=invalid", 1)]
    [InlineData("minimal/todos", "$top=3&$count=invalid", 1)]
    [InlineData("odata/TryValidateTodos", "$top=3&$skip=-1", 2)]
    [InlineData("minimal/todos", "$top=3&$skip=-1", 2)]
    [InlineData("odata/TryValidateTodos", "$top=2147483648&$skip=2", 2)]
    [InlineData("minimal/todos", "$top=2147483648&$skip=2", 2)]
    public async Task TryValidate_PartiallyValidMalformedAndNestedQueries_PreserveValidationSemantics(string endpoint, string query, int expectedErrorCount)
    {
        using HttpResponseMessage response = await Client.GetAsync($"{endpoint}?{query}");
        JObject payload = JObject.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(expectedErrorCount, payload["errors"].Count());
        Assert.All(payload["errors"].Values<string>(), error => Assert.False(string.IsNullOrWhiteSpace(error)));
        Assert.Contains(payload["errors"].Values<string>(), error => error.Contains("top", StringComparison.OrdinalIgnoreCase));
        Assert.Null(payload["value"]);
    }

    [Theory]
    [InlineData("odata/TryValidateTodos")]
    [InlineData("minimal/todos")]
    public async Task TryValidate_DisallowedMalformedOptions_ReturnOnePermissionErrorPerOption(string endpoint)
    {
        using HttpResponseMessage response = await Client.GetAsync($"{endpoint}?$compute=invalid&$apply=invalid&$search=invalid&$skiptoken=invalid&$select=Id");
        JObject payload = JObject.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(new[] { "Compute", "Apply", "Search", "SkipToken" }, payload["errors"].Values<string>().Select(error => error.Split('\'')[1]));
        Assert.All(payload["errors"].Values<string>(), error => Assert.Contains("not allowed", error));
        Assert.Null(payload["value"]);
    }

    [Theory]
    [InlineData("odata/TryValidateTodos", false)]
    [InlineData("minimal/todos", false)]
    [InlineData("odata/TryValidateTodos", true)]
    [InlineData("minimal/todos", true)]
    public async Task TryValidate_LargeAndDeepFilters_ReturnBoundedErrorsAndAllowNextRequest(string endpoint, bool deep)
    {
        string filter = deep ? new string('(', 200) + "true" + new string(')', 200) : string.Join(" or ", Enumerable.Repeat("Id eq 1", 2000));
        using HttpResponseMessage response = await Client.GetAsync($"{endpoint}?$top=3&$filter={Uri.EscapeDataString(filter)}");
        JObject payload = JObject.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(2, payload["errors"].Count());
        Assert.Null(payload["value"]);

        using HttpResponseMessage retry = await Client.GetAsync($"{endpoint}?$filter=Id eq 1&$top=1");
        JObject retryPayload = JObject.Parse(await retry.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(1, (int)Assert.Single(retryPayload["value"])["Id"]);
        Assert.Null(retryPayload["errors"]);
    }

    [Theory]
    [InlineData("odata/TryValidateTodos")]
    [InlineData("minimal/todos")]
    public async Task TryValidate_ConcurrentRequests_DoNotShareErrorsOrValidationState(string endpoint)
    {
        Task<HttpResponseMessage> topTask = Client.GetAsync($"{endpoint}?$top=3");
        Task<HttpResponseMessage> skipTask = Client.GetAsync($"{endpoint}?$skip=2");
        Task<HttpResponseMessage> validTask = Client.GetAsync($"{endpoint}?$filter=Id eq 2&$top=1");
        await Task.WhenAll(topTask, skipTask, validTask);
        using HttpResponseMessage topResponse = await topTask;
        using HttpResponseMessage skipResponse = await skipTask;
        using HttpResponseMessage validResponse = await validTask;
        JObject topPayload = JObject.Parse(await topResponse.Content.ReadAsStringAsync());
        JObject skipPayload = JObject.Parse(await skipResponse.Content.ReadAsStringAsync());
        JObject validPayload = JObject.Parse(await validResponse.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, topResponse.StatusCode);
        Assert.Contains("Top", (string)Assert.Single(topPayload["errors"]));
        Assert.Equal(HttpStatusCode.BadRequest, skipResponse.StatusCode);
        Assert.Contains("Skip", (string)Assert.Single(skipPayload["errors"]));
        Assert.Equal(HttpStatusCode.OK, validResponse.StatusCode);
        Assert.Equal(2, (int)Assert.Single(validPayload["value"])["Id"]);
        Assert.Null(validPayload["errors"]);
    }
}

public class TryValidateTodosController : ODataController
{
    private readonly IMiniTodoTaskRepository _repository;

    public TryValidateTodosController(IMiniTodoTaskRepository repository)
    {
        _repository = repository;
    }

    public IActionResult Get(ODataQueryOptions<MiniTodo> options)
    {
        var settings = new ODataValidationSettings
        {
            AllowedQueryOptions = AllowedQueryOptions.Skip | AllowedQueryOptions.Top | AllowedQueryOptions.Filter | AllowedQueryOptions.OrderBy | AllowedQueryOptions.Count | AllowedQueryOptions.Select | AllowedQueryOptions.Expand,
            MaxSkip = 1, MaxTop = 2, MaxNodeCount = 10
        };
        if (!options.TryValidate(settings, out IEnumerable<string> errors))
        {
            return BadRequest(new { errors });
        }

        return Ok(options.ApplyTo(_repository.GetTodos().AsQueryable()));
    }
}
