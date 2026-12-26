//-----------------------------------------------------------------------------
// <copyright file="LinkGeneratorHelpersTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OData.Extensions;
using Microsoft.AspNetCore.OData.Tests.Commons;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData;
using Microsoft.OData.Edm;
using Microsoft.OData.UriParser;
using Xunit;

namespace Microsoft.AspNetCore.OData.Tests.Extensions;

public class LinkGeneratorHelpersTests
{
    [Fact]
    public void CreateODataLink_ThrowsArgumentNull_Request()
    {
        // Arrange & Act & Assert
        HttpRequest request = null;
        ExceptionAssert.ThrowsArgumentNull(() => request.CreateODataLink(), "request");
    }

    [Theory]
    [InlineData("")]
    [InlineData("odata")]
    public void CreateODataLinkReturnsODataLinksAsExpected(string prefix)
    {
        // Arrange
        string baseAddress = "http://localhost:8080/";
        HttpRequest request = RequestFactory.Create("Get", baseAddress, opt => opt.AddRouteComponents(prefix, EdmCoreModel.Instance));
        request.ODataFeature().RoutePrefix = prefix;

        // Act
        string odataLink = request.CreateODataLink();

        // Assert
        Assert.Equal(baseAddress + prefix, odataLink);
    }

    [Theory]
    [InlineData("")]
    [InlineData("odata")]
    public void CreateODataLinkWithODataSegmentsReturnsODataLinksAsExpected(string prefix)
    {
        // Arrange
        string baseAddress = "http://localhost:8080/";
        HttpRequest request = RequestFactory.Create("Get", baseAddress, opt => opt.AddRouteComponents(prefix, EdmCoreModel.Instance));
        request.ODataFeature().RoutePrefix = prefix;

        // Act
        string odataLink = request.CreateODataLink(MetadataSegment.Instance);

        // Assert
        if (prefix == "")
        {
            Assert.Equal($"{baseAddress}$metadata", odataLink);
        }
        else
        {
            Assert.Equal($"{baseAddress}{prefix}/$metadata", odataLink);
        }
    }

    [Theory]
    [InlineData("A%2FB%23C%3FD%25", "A/B#C?D%")]
    [InlineData("A%09B%0DC%0AD", "A\tB\rC\nD")]
    [InlineData("a@b", "a@b")]
    public void CreateODataLink_PreservesFilterBeforeBoundAction(string encoded, string expected)
    {
        // Arrange & Act
        var (link, path) = RoundTripFilter($"Customers/$filter(Name eq '{encoded}')/NS.UpgradeAll");

        // Assert
        Assert.Contains(encoded, link);
        var filter = Assert.IsType<FilterSegment>(path[1]);
        var expression = Assert.IsType<BinaryOperatorNode>(filter.Expression);
        Assert.Equal(expected, Assert.IsType<ConstantNode>(expression.Right).Value);
        Assert.Equal("NS.UpgradeAll", path.LastSegment.Identifier);
    }

    [Theory]
    [InlineData("10 sub (5 sub 2)", BinaryOperatorKind.Subtract)]
    [InlineData("24 div (6 mul 2)", BinaryOperatorKind.Multiply)]
    public void CreateODataLink_PreservesFilterOperatorGrouping(string arithmetic, BinaryOperatorKind innerOperator)
    {
        // Arrange & Act
        var (_, path) = RoundTripFilter($"Customers/$filter(ID eq {arithmetic})");

        // Assert
        var comparison = Assert.IsType<BinaryOperatorNode>(Assert.IsType<FilterSegment>(path[1]).Expression);
        var right = comparison.Right is ConvertNode convert ? convert.Source : comparison.Right;
        var operation = Assert.IsType<BinaryOperatorNode>(right);
        Assert.Equal(innerOperator, Assert.IsType<BinaryOperatorNode>(operation.Right).OperatorKind);
    }

    [Theory]
    [InlineData("Customers/$filter(@p)?@p=true", "@p")]
    [InlineData("Customers/$filter(ID eq @p)?@p=1", "@p")]
    [InlineData("Customers/$filter(Orders%2Fany(o:o%2FAmount eq @p))?@p=1", "@p")]
    [InlineData("Customers/$filter(Orders%2F$count($filter=Amount gt @p) gt 0)?@p=1", "$count")]
    [InlineData("Customers/$filter(Orders%2F$count($search=blue) gt 0)", "$count")]
    public void CreateODataLink_RejectsFiltersThatWouldLoseInformation(string value, string expected)
    {
        // Arrange
        var model = new Models.CustomersModelWithInheritance().Model;
        ODataPath path = new ODataUriParser(model, new Uri(value, UriKind.Relative)).ParsePath();
        HttpRequest request = RequestFactory.Create("Get", "http://localhost/odata/", opt => opt.AddRouteComponents("odata", model));

        // Act & Assert
        var exception = Assert.Throws<ODataException>(() => request.CreateODataLink(new List<ODataPathSegment>(path)));
        Assert.Contains(expected, exception.Message);
    }

    [Fact]
    public void CreateODataLink_PreservesResourceOperandInFilter()
    {
        // Arrange & Act
        var (_, path) = RoundTripFilter("Customers/$filter($it ne null)");

        // Assert
        var comparison = Assert.IsType<BinaryOperatorNode>(Assert.IsType<FilterSegment>(path[1]).Expression);
        Assert.Equal(BinaryOperatorKind.NotEqual, comparison.OperatorKind);
        Assert.Equal("$it", Assert.IsType<ResourceRangeVariableReferenceNode>(comparison.Left).Name);
    }

    [Fact]
    public void CreateODataLink_PreservesOpenCollectionInFilter()
    {
        // Arrange & Act
        var (_, path) = RoundTripFilter("Orders/$filter(Amount in DynamicAmounts)");

        // Assert
        var expression = Assert.IsType<InNode>(Assert.IsType<FilterSegment>(path[1]).Expression);
        var values = Assert.IsType<CollectionOpenPropertyAccessNode>(expression.Right);
        Assert.Equal("DynamicAmounts", values.Name);
        Assert.Equal(EdmPrimitiveTypeKind.Int32, values.ItemType.PrimitiveKind());
    }

    [Fact]
    public void CreateODataLink_PreservesCompoundLeftOperandOfIn()
    {
        // Arrange & Act
        var (_, path) = RoundTripFilter("Customers/$filter((ID add 1) in (2,3))");

        // Assert
        var expression = Assert.IsType<InNode>(Assert.IsType<FilterSegment>(path[1]).Expression);
        Assert.Equal(BinaryOperatorKind.Add, Assert.IsType<BinaryOperatorNode>(expression.Left).OperatorKind);
    }

    [Fact]
    public void CreateODataLink_PreservesKeyAsSegmentAfterFilter()
    {
        // Arrange & Act
        var (_, path) = RoundTripFilter("Customers/$filter(ID gt 1)/3");

        // Assert
        Assert.IsType<FilterSegment>(path[1]);
        var key = Assert.IsType<KeySegment>(path.LastSegment);
        Assert.Equal(3, Assert.Single(key.Keys).Value);
    }

    private static (string Link, ODataPath Path) RoundTripFilter(string value)
    {
        var model = new Models.CustomersModelWithInheritance().Model;
        var root = new Uri("http://localhost:8080/odata/");
        HttpRequest request = RequestFactory.Create("Post", root.AbsoluteUri, opt => opt.AddRouteComponents("odata", model));
        request.ODataFeature().RoutePrefix = "odata";
        var parser = new ODataUriParser(model, new Uri(value, UriKind.Relative)) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash };
        string link = request.CreateODataLink(new List<ODataPathSegment>(parser.ParsePath()));
        var roundTrip = new ODataUriParser(model, root, new Uri(link)) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash };
        return (link, roundTrip.ParsePath());
    }

    [Theory]
    [InlineData("v1")]
    [InlineData("v2")]
    [InlineData("anything")]
    public void CreateODataLinkReturnsODataLinksWithTemplateAsExpected(string value)
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddOptions();
        services.AddRouting(); // because want to use "TemplateBinderFactory"
        IServiceProvider sp = services.BuildServiceProvider();

        string baseAddress = "http://localhost:8080/";
        string prefix = "odata{version}";
        HttpRequest request = RequestFactory.Create("Get", baseAddress, opt => opt.AddRouteComponents(prefix, EdmCoreModel.Instance));
        request.ODataFeature().RoutePrefix = prefix;
        request.RouteValues = new RouteValueDictionary(new { version = value });
        request.HttpContext.RequestServices = sp; // global level SP

        // Act
        string odataLink = request.CreateODataLink();

        // Assert
        Assert.Equal(baseAddress + $"odata{value}", odataLink);
    }

    [Theory]
    [InlineData("v1")]
    [InlineData("v2")]
    [InlineData("anything")]
    public void CreateODataLinkWithODataSegmentsReturnsODataLinksWithTemplateAsExpected(string value)
    {
        // Arrange
        IServiceCollection services = new ServiceCollection();
        services.AddOptions();
        services.AddRouting(); // because want to use "TemplateBinderFactory"
        IServiceProvider sp = services.BuildServiceProvider();

        string baseAddress = "http://localhost:8080/";
        string prefix = "odata{version}";
        HttpRequest request = RequestFactory.Create("Get", baseAddress, opt => opt.AddRouteComponents(prefix, EdmCoreModel.Instance));
        request.ODataFeature().RoutePrefix = prefix;
        request.RouteValues = new RouteValueDictionary(new { version = value });
        request.HttpContext.RequestServices = sp; // global level SP

        // Act
        string odataLink = request.CreateODataLink(MetadataSegment.Instance);

        // Assert
        Assert.Equal($"{baseAddress}odata{value}/$metadata", odataLink);
    }
}

internal static class EndpointFactory
{
    public static RouteEndpoint CreateRouteEndpoint(
        string template,
        object defaults = null,
        object policies = null,
        object requiredValues = null,
        int order = 0,
        string displayName = null,
        params object[] metadata)
    {
        var routePattern = RoutePatternFactory.Parse(template, defaults, policies, requiredValues);

        return CreateRouteEndpoint(routePattern, order, displayName, metadata);
    }

    public static RouteEndpoint CreateRouteEndpoint(
        RoutePattern routePattern = null,
        int order = 0,
        string displayName = null,
        IList<object> metadata = null)
    {
        return new RouteEndpoint(
            TestConstants.EmptyRequestDelegate,
            routePattern,
            order,
            new EndpointMetadataCollection(metadata ?? Array.Empty<object>()),
            displayName);
    }
}

public static class TestConstants
{
    internal static readonly RequestDelegate EmptyRequestDelegate = (context) => Task.CompletedTask;
}
