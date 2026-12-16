//-----------------------------------------------------------------------------
// <copyright file="ODataQueryValidatorTest.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.OData.Extensions;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Query.Validator;
using Microsoft.AspNetCore.OData.TestCommon;
using Microsoft.AspNetCore.OData.Tests.Commons;
using Microsoft.AspNetCore.OData.Tests.Extensions;
using Microsoft.AspNetCore.OData.Tests.Query.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData;
using Microsoft.OData.UriParser;
using Moq;
using Xunit;

namespace Microsoft.AspNetCore.OData.Tests.Query.Validator;

public class ODataQueryValidatorTest
{
    private ODataQueryValidator _validator;
    private ODataQueryContext _context;

    public ODataQueryValidatorTest()
    {
        _validator = new ODataQueryValidator();
        _context = ValidationTestHelper.CreateCustomerContext(false);
        _context.DefaultQueryConfigurations.EnableFilter = true;
        _context.DefaultQueryConfigurations.EnableSelect = true;
        _context.DefaultQueryConfigurations.EnableExpand = true;
        _context.DefaultQueryConfigurations.EnableCount = true;
        _context.DefaultQueryConfigurations.EnableSkipToken = true;
    }

    public static TheoryDataSet<AllowedQueryOptions, string, string> SupportedQueryOptions
    {
        get
        {
            return new TheoryDataSet<AllowedQueryOptions, string, string>
            {
                { AllowedQueryOptions.Count, "$count=true", "Count" },
                { AllowedQueryOptions.Expand, "$expand=Contacts", "Expand" },
                { AllowedQueryOptions.Filter, "$filter=Name eq 'Name'", "Filter" },
                { AllowedQueryOptions.Format, "$format=json", "Format" },
                { AllowedQueryOptions.OrderBy, "$orderby=Name", "OrderBy" },
                { AllowedQueryOptions.Select, "$select=Name", "Select" },
                { AllowedQueryOptions.Skip, "$skip=5", "Skip" },
                { AllowedQueryOptions.Top, "$top=10", "Top" },
                { AllowedQueryOptions.Apply, "$apply=groupby((Name))", "Apply" },
                { AllowedQueryOptions.Compute, "$compute=AmountSpent mul 2 as DoubleAmount", "Compute" },
                { AllowedQueryOptions.Search, "$search=text", "Search" },
                { AllowedQueryOptions.SkipToken, "$skiptoken=__skip__", "SkipToken" },
            };
        }
    }

    public static TheoryDataSet<AllowedQueryOptions, string, string> UnsupportedQueryOptions
    {
        get
        {
            return new TheoryDataSet<AllowedQueryOptions, string, string>
            {
                { AllowedQueryOptions.DeltaToken, "$deltatoken=__delta__", "DeltaToken" },
            };
        }
    }

    [Fact]
    public void ValidateThrowsOnNullOption()
    {
        ExceptionAssert.Throws<ArgumentNullException>(() =>
            _validator.Validate(null, new ODataValidationSettings()));
    }

    [Fact]
    public void TryValidate_ReturnsFalseAndErrors_WhenOptionsIsNull()
    {
        // Arrange & Act
        var result = _validator.TryValidate(null, new ODataValidationSettings(), out IEnumerable<string> errors);

        // Assert
        Assert.False(result);
        Assert.NotNull(errors);
        Assert.Equal("Value cannot be null. (Parameter 'options')", errors.First());
    }

    [Fact]
    public void ValidateThrowsOnNullSettings()
    {
        var message = RequestFactory.Create();

        ExceptionAssert.Throws<ArgumentNullException>(() =>
            _validator.Validate(new ODataQueryOptions(_context, message), null));
    }

    [Fact]
    public void TryValidate_ReturnsFalseAndErrors_WhenValidationSettingsIsNull()
    {
        // Arrange
        var message = RequestFactory.Create();

        // Act
        var result = _validator.TryValidate(new ODataQueryOptions(_context, message), null, out IEnumerable<string> errors);

        // Assert
        Assert.False(result);
        Assert.NotNull(errors);
        Assert.Equal("Value cannot be null. (Parameter 'validationSettings')", errors.First());
    }

    [Fact]
    public void QueryOptionDataSets_CoverAllValues()
    {
        // Arrange
        // Get all values in the AllowedQueryOptions enum.
        var values = new HashSet<AllowedQueryOptions>(
            Enum.GetValues(typeof(AllowedQueryOptions)).Cast<AllowedQueryOptions>());

        var groupValues = new[]
        {
            AllowedQueryOptions.All,
            AllowedQueryOptions.None,
            AllowedQueryOptions.Supported,
        };
        var dataSets = SupportedQueryOptions.Concat(UnsupportedQueryOptions);

        // Act
        // Remove the group items.
        foreach (var allowed in groupValues)
        {
            values.Remove(allowed);
        }

        // Remove the individual items.
        foreach (var allowed in dataSets.Select(item => (AllowedQueryOptions)(item[0])))
        {
            values.Remove(allowed);
        }

        // Assert
        // Should have nothing left.
        Assert.Empty(values);
    }

    [Theory]
    [MemberData(nameof(SupportedQueryOptions))]
    [MemberData(nameof(UnsupportedQueryOptions))]
    public void AllowedQueryOptions_SucceedIfAllowed(AllowedQueryOptions allow, string query, string unused)
    {
        // Arrange
        var message = RequestFactory.Create("Get", "http://localhost/?" + query, setupAction: null);
        ODataQueryOptions option = new ODataQueryOptions(_context, message);
        ODataValidationSettings settings = new ODataValidationSettings()
        {
            AllowedQueryOptions = allow,
        };

        // Act & Assert
        Assert.NotNull(unused);
        ExceptionAssert.DoesNotThrow(() => _validator.Validate(option, settings));
    }

    [Theory]
    [MemberData(nameof(SupportedQueryOptions))]
    [MemberData(nameof(UnsupportedQueryOptions))]
    public void AllowedQueryOptions_ThrowIfNotAllowed(AllowedQueryOptions exclude, string query, string optionName)
    {
        // Arrange
        var message = RequestFactory.Create("Get", "http://localhost/?" + query, setupAction: null);
        var option = new ODataQueryOptions(_context, message);
        var expectedMessage = string.Format(
            "Query option '{0}' is not allowed. " +
            "To allow it, set the 'AllowedQueryOptions' property on EnableQueryAttribute or QueryValidationSettings.",
            optionName);
        var settings = new ODataValidationSettings()
        {
            AllowedQueryOptions = AllowedQueryOptions.All & ~exclude,
        };

        // Act & Assert
        ExceptionAssert.Throws<ODataException>(() => _validator.Validate(option, settings), expectedMessage);
    }

    [Theory]
    [MemberData(nameof(SupportedQueryOptions))]
    [MemberData(nameof(UnsupportedQueryOptions))]
    public void AllowedQueryOptions_ThrowIfNoneAllowed(AllowedQueryOptions unused, string query, string optionName)
    {
        // Arrange
        var message = RequestFactory.Create("Get", "http://localhost/?" + query, setupAction: null);
        var option = new ODataQueryOptions(_context, message);
        var expectedMessage = string.Format(
            "Query option '{0}' is not allowed. " +
            "To allow it, set the 'AllowedQueryOptions' property on EnableQueryAttribute or QueryValidationSettings.",
            optionName);
        var settings = new ODataValidationSettings()
        {
            AllowedQueryOptions = AllowedQueryOptions.None,
        };

        // Act & Assert
        Assert.NotEqual(unused, settings.AllowedQueryOptions);
        ExceptionAssert.Throws<ODataException>(() => _validator.Validate(option, settings), expectedMessage);
    }

    [Theory]
    [MemberData(nameof(SupportedQueryOptions))]
    [MemberData(nameof(UnsupportedQueryOptions))]
    public void TryValidate_ReturnsFalseAndErrors_WhenQueryOptionIsNotAllowed(AllowedQueryOptions unused, string query, string optionName)
    {
        // Arrange
        var message = RequestFactory.Create("Get", "http://localhost/?" + query, setupAction: null);
        var option = new ODataQueryOptions(_context, message);
        var expectedMessage = string.Format(
            "Query option '{0}' is not allowed. " +
            "To allow it, set the 'AllowedQueryOptions' property on EnableQueryAttribute or QueryValidationSettings.",
            optionName);
        var settings = new ODataValidationSettings()
        {
            AllowedQueryOptions = AllowedQueryOptions.None,
        };

        // Act
        var result = _validator.TryValidate(option, settings, out IEnumerable<string> errors);

        // Assert
        Assert.NotEqual(unused, settings.AllowedQueryOptions);

        Assert.False(result);
        Assert.NotEmpty(errors);
        Assert.Equal(expectedMessage, errors.First());
    }

    [Theory]
    [InlineData(AllowedQueryOptions.Filter, "$filter=Name eq 'Name'", "Filter", "Name")]
    [InlineData(AllowedQueryOptions.Expand, "$expand=Contacts", "Expand", "Contacts")]
    [InlineData(AllowedQueryOptions.Select, "$select=Name", "Select", "Name")]
    public void TryValidate_ReturnsOnlyNotAllowedError_WhenQueryOptionNotAllowedAndPropertyRestricted(AllowedQueryOptions unused, string query, string optionName, string propertyName)
    {
        // Arrange
        var message = RequestFactory.Create("Get", "http://localhost/?" + query, setupAction: null);
        var option = new ODataQueryOptions(_context, message);
        var settings = new ODataValidationSettings()
        {
            AllowedQueryOptions = AllowedQueryOptions.None,
        };

        // Act
        var result = _validator.TryValidate(option, settings, out IEnumerable<string> errors);

        // Assert
        Assert.NotEqual(unused, settings.AllowedQueryOptions);

        // A disallowed option must not reach its property validator.
        Assert.False(result);
        Assert.Single(errors);
        Assert.Equal($"Query option '{optionName}' is not allowed. To allow it, set the 'AllowedQueryOptions' property on EnableQueryAttribute or QueryValidationSettings.", errors.First());
        Assert.DoesNotContain(errors, e => e.Contains($"The property '{propertyName}'"));
    }

    [Theory]
    [MemberData(nameof(SupportedQueryOptions))]
    public void SupportedQueryOptions_SucceedIfGroupAllowed(AllowedQueryOptions unused, string query, string unusedName)
    {
        // Arrange
        var message = RequestFactory.Create("Get", "http://localhost/?" + query, setupAction: null);
        ODataQueryOptions option = new ODataQueryOptions(_context, message);
        ODataValidationSettings settings = new ODataValidationSettings()
        {
            AllowedQueryOptions = AllowedQueryOptions.Supported,
        };

        // Act & Assert
        Assert.NotEqual(unused, settings.AllowedQueryOptions);
        Assert.NotNull(unusedName);
        ExceptionAssert.DoesNotThrow(() => _validator.Validate(option, settings));
    }

    [Theory]
    [MemberData(nameof(SupportedQueryOptions))]
    public void TryValidate_ReturnsTrue_WhenQueryOptionIsAllowed(AllowedQueryOptions unused, string query, string unusedName)
    {
        // Arrange
        var message = RequestFactory.Create("Get", "http://localhost/?" + query, setupAction: null);
        var option = new ODataQueryOptions(_context, message);
        var settings = new ODataValidationSettings()
        {
            AllowedQueryOptions = AllowedQueryOptions.Supported,
        };

        IEnumerable<string> errors;

        // Act
        var result = _validator.TryValidate(option, settings, out errors);

        // Act & Assert
        Assert.NotEqual(unused, settings.AllowedQueryOptions);
        Assert.NotNull(unusedName);
        Assert.True(result);
        Assert.Empty(errors);
    }

    [Theory]
    [MemberData(nameof(SupportedQueryOptions))]
    public void SupportedQueryOptions_ThrowIfGroupNotAllowed(AllowedQueryOptions unused, string query, string optionName)
    {
        // Arrange
        var message = RequestFactory.Create("Get", "http://localhost/?" + query, setupAction: null);
        var option = new ODataQueryOptions(_context, message);
        var expectedMessage = string.Format(
            "Query option '{0}' is not allowed. " +
            "To allow it, set the 'AllowedQueryOptions' property on EnableQueryAttribute or QueryValidationSettings.",
            optionName);
        var settings = new ODataValidationSettings()
        {
            AllowedQueryOptions = AllowedQueryOptions.All & ~AllowedQueryOptions.Supported,
        };

        // Act & Assert
        Assert.NotEqual(unused, settings.AllowedQueryOptions);
        ExceptionAssert.Throws<ODataException>(() => _validator.Validate(option, settings), expectedMessage);
    }

    [Theory]
    [MemberData(nameof(SupportedQueryOptions))]
    public void SupportedQueryOptions_ReturnsFalseWithValidationError_IfGroupNotAllowed(AllowedQueryOptions unused, string query, string optionName)
    {
        // Arrange
        var message = RequestFactory.Create("Get", "http://localhost/?" + query, setupAction: null);
        var option = new ODataQueryOptions(_context, message);
        var expectedMessage = string.Format(
            "Query option '{0}' is not allowed. " +
            "To allow it, set the 'AllowedQueryOptions' property on EnableQueryAttribute or QueryValidationSettings.",
            optionName);
        var settings = new ODataValidationSettings()
        {
            AllowedQueryOptions = AllowedQueryOptions.All & ~AllowedQueryOptions.Supported,
        };

        // Act & Assert
        Assert.NotEqual(unused, settings.AllowedQueryOptions);

        var result = _validator.TryValidate(option, settings, out IEnumerable<string> errors);
        Assert.False(result);
        Assert.Equal(expectedMessage, errors?.First());
    }

    [Theory]
    [InlineData(AllowedQueryOptions.Filter, "$filter=Name eq 'Name'", "Filter", "Name")]
    [InlineData(AllowedQueryOptions.Expand, "$expand=Contacts", "Expand", "Contacts")]
    [InlineData(AllowedQueryOptions.Select, "$select=Name", "Select", "Name")]
    public void SupportedQueryOptions_ReturnsOnlyNotAllowedError_IfGroupNotAllowedAndPropertyRestricted(AllowedQueryOptions unused, string query, string optionName, string propertyName)
    {
        // Arrange
        var message = RequestFactory.Create("Get", "http://localhost/?" + query, setupAction: null);
        var option = new ODataQueryOptions(_context, message);
        var settings = new ODataValidationSettings()
        {
            AllowedQueryOptions = AllowedQueryOptions.All & ~AllowedQueryOptions.Supported,
        };

        // Act & Assert
        Assert.NotEqual(unused, settings.AllowedQueryOptions);

        var result = _validator.TryValidate(option, settings, out IEnumerable<string> errors);
        Assert.False(result);
        Assert.Single(errors);
        Assert.Equal($"Query option '{optionName}' is not allowed. To allow it, set the 'AllowedQueryOptions' property on EnableQueryAttribute or QueryValidationSettings.", errors.First());
        Assert.DoesNotContain(errors, e => e.Contains($"The property '{propertyName}'"));
    }

    [Theory]
    [MemberData(nameof(UnsupportedQueryOptions))]
    public void UnsupportedQueryOptions_SucceedIfGroupAllowed(AllowedQueryOptions unused, string query, string unusedName)
    {
        // Arrange
        var message = RequestFactory.Create("Get", "http://localhost/?" + query, setupAction: null);
        ODataQueryOptions option = new ODataQueryOptions(_context, message);
        ODataValidationSettings settings = new ODataValidationSettings()
        {
            AllowedQueryOptions = AllowedQueryOptions.All & ~AllowedQueryOptions.Supported,
        };

        // Act & Assert
        Assert.Equal(unused, settings.AllowedQueryOptions); //Equal because only Delta token is unsupported.
        Assert.NotNull(unusedName);
        ExceptionAssert.DoesNotThrow(() => _validator.Validate(option, settings));
    }

    [Theory]
    [MemberData(nameof(UnsupportedQueryOptions))]
    public void UnsupportedQueryOptions_ThrowIfGroupNotAllowed(AllowedQueryOptions unused, string query, string optionName)
    {
        // Arrange
        var message = RequestFactory.Create("Get", "http://localhost/?" + query, setupAction: null);
        var option = new ODataQueryOptions(_context, message);
        var expectedMessage = string.Format(
            "Query option '{0}' is not allowed. " +
            "To allow it, set the 'AllowedQueryOptions' property on EnableQueryAttribute or QueryValidationSettings.",
            optionName);
        var settings = new ODataValidationSettings()
        {
            AllowedQueryOptions = AllowedQueryOptions.Supported,
        };

        // Act & Assert
        Assert.NotEqual(unused, settings.AllowedQueryOptions);
        ExceptionAssert.Throws<ODataException>(() => _validator.Validate(option, settings), expectedMessage);
    }

    [Theory]
    [MemberData(nameof(UnsupportedQueryOptions))]
    public void UnsupportedQueryOptions_ReturnsFalseWithValidationError_IfGroupNotAllowed(AllowedQueryOptions unused, string query, string optionName)
    {
        // Arrange
        var message = RequestFactory.Create("Get", "http://localhost/?" + query, setupAction: null);
        var option = new ODataQueryOptions(_context, message);
        var expectedMessage = string.Format(
            "Query option '{0}' is not allowed. " +
            "To allow it, set the 'AllowedQueryOptions' property on EnableQueryAttribute or QueryValidationSettings.",
            optionName);
        var settings = new ODataValidationSettings()
        {
            AllowedQueryOptions = AllowedQueryOptions.Supported,
        };

        // Act & Assert
        Assert.NotEqual(unused, settings.AllowedQueryOptions);

        var result = _validator.TryValidate(option, settings, out IEnumerable<string> errors);
        Assert.False(result);
        Assert.Single(errors);
        Assert.Equal(expectedMessage, errors.First());
    }

    [Fact]
    public void Validate_ValidatesSelectExpandQueryOption_IfItIsNotNull()
    {
        // Arrange
        var message = RequestFactory.Create("Get", "http://localhost/?$expand=Contacts/Contacts", setupAction: null);
        ODataQueryOptions option = new ODataQueryOptions(_context, message);

        Mock<SelectExpandQueryValidator> selectExpandValidator = new Mock<SelectExpandQueryValidator>();
        option.SelectExpand.Validator = selectExpandValidator.Object;
        ODataValidationSettings settings = new ODataValidationSettings();

        // Act
        _validator.Validate(option, settings);

        // Assert
        selectExpandValidator.Verify(v => v.Validate(option.SelectExpand, settings), Times.Once());
    }


    [Theory]
    [InlineData("$select=")]
    [InlineData("$select=  ")]
    [InlineData("$expand=")]
    [InlineData("$expand=  ")]
    [InlineData("$select=   &$expand=  &")]
    public void Validate_ValidatesNotEmptyOrWhitespaceSelectExpandQueryOption_IfEmptyOrWhitespace(string query)
    {
        var expectedMessage = "'select' and 'expand' cannot be empty or whitespace. Omit the parameter from the query if it is not used.";
            
        // Arrange
        var message = RequestFactory.Create("Get", $"http://localhost/?{query}", setupAction: null);
        ODataQueryOptions option = new ODataQueryOptions(_context, message);
        ODataValidationSettings settings = new ODataValidationSettings();

        // Act & Assert
        ExceptionAssert.Throws<ODataException>(() => _validator.Validate(option, settings), expectedMessage);
    }

    [Theory]
    [MemberData(nameof(SupportedQueryOptions))]
    public void TryValidate_IndividualOptions_ReturnSuccessOrNullSettingsErrors(AllowedQueryOptions queryOption, string query, string unusedName)
    {
        var request = RequestFactory.Create("Get", "http://localhost/?" + query, setupAction: null);
        var options = new ODataQueryOptions(_context, request);

        foreach (ODataValidationSettings settings in new[] { new ODataValidationSettings(), null })
        {
            IEnumerable<string> errors;
            bool result = queryOption switch
            {
                AllowedQueryOptions.Apply => options.Apply.TryValidate(settings, out errors),
                AllowedQueryOptions.Compute => options.Compute.TryValidate(settings, out errors),
                AllowedQueryOptions.Count => options.Count.TryValidate(settings, out errors),
                AllowedQueryOptions.Expand or AllowedQueryOptions.Select => options.SelectExpand.TryValidate(settings, out errors),
                AllowedQueryOptions.Filter => options.Filter.TryValidate(settings, out errors),
                AllowedQueryOptions.OrderBy => options.OrderBy.TryValidate(settings, out errors),
                AllowedQueryOptions.Search => options.Search.TryValidate(settings, out errors),
                AllowedQueryOptions.Skip => options.Skip.TryValidate(settings, out errors),
                AllowedQueryOptions.SkipToken => options.SkipToken.TryValidate(settings, out errors),
                AllowedQueryOptions.Top => options.Top.TryValidate(settings, out errors),
                AllowedQueryOptions.Format => options.TryValidate(settings, out errors),
                _ => throw new ArgumentOutOfRangeException(nameof(queryOption))
            };

            Assert.Equal(settings != null, result);
            if (settings == null)
            {
                Assert.Contains("validationSettings", Assert.Single(errors));
            }
            else
            {
                Assert.Empty(errors);
            }
        }
    }

    [Fact]
    public void TryValidate_CollectsIndependentErrors_WithoutChangingValidate()
    {
        var request = RequestFactory.Create("Get", "http://localhost/?$skip=3&$top=4&$filter=Name eq", setupAction: null);
        var options = new ODataQueryOptions(_context, request);
        var settings = new ODataValidationSettings { MaxSkip = 1, MaxTop = 2 };

        var originalError = Assert.Throws<ODataException>(() => _validator.Validate(options, settings));
        var result = _validator.TryValidate(options, settings, out IEnumerable<string> errors);

        Assert.False(result);
        Assert.Equal(3, errors.Count());
        Assert.Equal(originalError.Message, errors.First());
        Assert.Contains("Top", errors.ElementAt(1));
    }

    [Fact]
    public void TryValidate_MergesSearchCountAndSkipTokenErrors_InOrder()
    {
        var request = RequestFactory.Create("Get", "http://localhost/?$search=term&$count=true&$skiptoken=Id-1", setupAction: null);
        var settings = new ODataValidationSettings();
        var searchValidator = new Mock<ISearchQueryValidator>(MockBehavior.Strict);
        var countValidator = new Mock<ICountQueryValidator>(MockBehavior.Strict);
        var skipTokenValidator = new Mock<ISkipTokenQueryValidator>(MockBehavior.Strict);
        request.ODataFeature().Services = new MockServiceProvider(services => services.AddSingleton(searchValidator.Object).AddSingleton(skipTokenValidator.Object));
        var options = new ODataQueryOptions(_context, request);
        searchValidator.Setup(value => value.Validate(options.Search, settings)).Throws(new ODataException("search failure"));
        countValidator.Setup(value => value.Validate(options.Count, settings)).Throws(new InvalidOperationException("count failure"));
        skipTokenValidator.Setup(value => value.Validate(options.SkipToken, settings)).Throws(new ODataException("skip-token failure"));
        options.Count.Validator = countValidator.Object;

        Assert.False(_validator.TryValidate(options, settings, out IEnumerable<string> errors));
        Assert.Equal(new[] { "search failure", "count failure", "skip-token failure" }, errors);
        searchValidator.Verify(value => value.Validate(options.Search, settings), Times.Once());
        countValidator.Verify(value => value.Validate(options.Count, settings), Times.Once());
        skipTokenValidator.Verify(value => value.Validate(options.SkipToken, settings), Times.Once());
        searchValidator.VerifyNoOtherCalls();
        countValidator.VerifyNoOtherCalls();
        skipTokenValidator.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("$select=%20&$expand=Contacts")]
    [InlineData("$expand=%20&$select=Name")]
    public void TryValidate_RejectsWhitespaceProjection_WithoutInvokingItsValidator(string query)
    {
        var request = RequestFactory.Create("Get", "http://localhost/?" + query, setupAction: null);
        var options = new ODataQueryOptions(_context, request);
        var validator = new Mock<ISelectExpandQueryValidator>(MockBehavior.Strict);
        options.SelectExpand.Validator = validator.Object;

        Assert.False(_validator.TryValidate(options, new ODataValidationSettings(), out IEnumerable<string> errors));
        Assert.Contains("cannot be empty or whitespace", Assert.Single(errors));
        validator.VerifyNoOtherCalls();
    }

    [Fact]
    public void TryValidate_PreservesApplyParsing_WhenItsValidatorIsDisabled()
    {
        var request = RequestFactory.Create("Get", "http://localhost/?$apply=filter(Name eq)&$top=2", setupAction: null);
        var options = new ODataQueryOptions(_context, request);
        options.Apply.Validator = null;
        var settings = new ODataValidationSettings { MaxTop = 1 };
        ODataException expected = Assert.Throws<ODataException>(() => _validator.Validate(options, settings));

        Assert.False(_validator.TryValidate(options, settings, out IEnumerable<string> errors));
        Assert.Equal(2, errors.Count());
        Assert.Equal(expected.Message, errors.First());
        Assert.Contains("Top", errors.Last());
    }

    [Fact]
    public void TryValidate_ReportsEveryDisallowedOptionOnce_WithoutParsingOrCallingValidators()
    {
        var request = RequestFactory.Create("Get", "http://localhost/?$compute=invalid&$apply=invalid&$skip=invalid&$top=invalid&$orderby=invalid&$filter=invalid&$search=invalid&$count=invalid&$skiptoken=invalid&$expand=invalid&$select=invalid&$format=invalid&$deltatoken=invalid", setupAction: null);
        var options = new ODataQueryOptions(_context, request);
        var selectExpandValidator = new Mock<ISelectExpandQueryValidator>(MockBehavior.Strict);
        options.SelectExpand.Validator = selectExpandValidator.Object;
        var settings = new ODataValidationSettings { AllowedQueryOptions = AllowedQueryOptions.None };

        var result = _validator.TryValidate(options, settings, out IEnumerable<string> errors);

        Assert.False(result);
        Assert.Equal(new[] { "Compute", "Apply", "Skip", "Top", "OrderBy", "Filter", "Search", "Count", "SkipToken", "Expand", "Select", "Format", "DeltaToken" }, errors.Select(error => error.Split('\'')[1]));
        selectExpandValidator.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("")]
    [InlineData("$filter=Name eq 'x'&$orderby=Id&$skip=0&$top=1&$count=true")]
    [InlineData("$filter=Contacts/any(c:c/Name eq 'x')&$orderby=Id")]
    [InlineData("$filter=Name eq 'x'&$select=Name,Name")]
    [InlineData("$compute=AmountSpent mul 2 as DoubleAmount&$filter=DoubleAmount gt 5&$orderby=DoubleAmount&$select=Name,DoubleAmount")]
    [InlineData("$apply=groupby((Name),aggregate(AmountSpent with sum as Total))&$orderby=Name")]
    [InlineData("$filter=Contacts/any(c:c/Name eq 'x')&$expand=Contacts&$select=Name")]
    [InlineData("$skiptoken=Id-1&$count=true&$skip=1&$top=1&$format=json")]
    public void TryValidate_AcceptsEmptyValidAndDuplicateProjectionInput(string query)
    {
        var request = RequestFactory.Create("Get", "http://localhost/?" + query, setupAction: null);
        var options = new ODataQueryOptions(_context, request);

        bool result = _validator.TryValidate(options, new ODataValidationSettings(), out IEnumerable<string> errors);

        Assert.True(result, string.Join(Environment.NewLine, errors));
        Assert.Empty(errors);
    }

    [Fact]
    public void TryValidate_AcceptsExplicitlyAllowedDeltaToken()
    {
        var request = RequestFactory.Create("Get", "http://localhost/?$deltatoken=token", setupAction: null);
        var options = new ODataQueryOptions(_context, request);
        var settings = new ODataValidationSettings { AllowedQueryOptions = AllowedQueryOptions.DeltaToken };

        _validator.Validate(options, settings);
        Assert.True(_validator.TryValidate(options, settings, out IEnumerable<string> errors));
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("$filter=Name eq")]
    [InlineData("$filter=MissingProperty eq 1")]
    [InlineData("$filter=Name eq 'x'&$filter=Name eq 'y'")]
    [InlineData("$skip=1&$skip=2")]
    [InlineData("$filter=Contacts/any(c:c/Contacts/any(d:d/Name ne null))")]
    [InlineData("$expand=Contacts($expand=Contacts($expand=Contacts))")]
    [InlineData("$expand=Contacts($filter=NotFilterableProperty eq 'x')")]
    [InlineData("$compute=NotFilterableProperty as Value")]
    [InlineData("$compute=AmountSpent mul as DoubleAmount&$filter=Name eq 'x'")]
    [InlineData("$apply=filter(Name eq)&$orderby=Name")]
    [InlineData("$apply=filter(NotFilterableProperty eq 'x')")]
    [InlineData("$select=  ")]
    [InlineData("$expand=")]
    public void TryValidate_CollectsNestedMalformedAndRestrictedErrors_WithIndependentFailures(string query)
    {
        var request = RequestFactory.Create("Get", "http://localhost/?$top=3&" + query, setupAction: null);
        var options = new ODataQueryOptions(_context, request);
        var settings = new ODataValidationSettings { MaxTop = 1 };

        Assert.False(_validator.TryValidate(options, settings, out IEnumerable<string> errors));
        Assert.Equal(2, errors.Count());
        Assert.All(errors, error => Assert.False(string.IsNullOrEmpty(error)));
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("2147483647", true)]
    [InlineData("2147483648", false)]
    [InlineData("-1", false)]
    [InlineData("invalid", false)]
    public void TryValidate_RespectsNumericBoundaries(string top, bool expected)
    {
        var request = RequestFactory.Create("Get", "http://localhost/?$top=" + top, setupAction: null);
        var options = new ODataQueryOptions(_context, request);
        var settings = new ODataValidationSettings { MaxTop = int.MaxValue };

        Assert.Equal(expected, _validator.TryValidate(options, settings, out IEnumerable<string> errors));
        Assert.Equal(expected ? 0 : 1, errors.Count());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryValidate_BoundsLargeAndDeepInputFailures(bool deep)
    {
        _context.DefaultQueryConfigurations.EnableFilter = true;
        string filter = deep ? new string('(', 200) + "true" + new string(')', 200) : string.Join(" or ", Enumerable.Repeat("Name eq 'x'", 2000));
        var request = RequestFactory.Create("Get", "http://localhost/?$top=2&$filter=" + Uri.EscapeDataString(filter), setupAction: null);
        var options = new ODataQueryOptions(_context, request);
        var settings = new ODataValidationSettings { MaxTop = 1, MaxNodeCount = 10 };

        Assert.False(_validator.TryValidate(options, settings, out IEnumerable<string> errors));
        Assert.Equal(2, errors.Count());
    }

    [Fact]
    public void TryValidate_RetriesOncePerOption_WithoutRetainingEarlierErrors()
    {
        var request = RequestFactory.Create("Get", "http://localhost/?$skip=2&$top=2", setupAction: null);
        var options = new ODataQueryOptions(_context, request);
        var skipValidator = new Mock<ISkipQueryValidator>(MockBehavior.Strict);
        var topValidator = new Mock<ITopQueryValidator>(MockBehavior.Strict);
        var settings = new ODataValidationSettings();
        skipValidator.SetupSequence(validator => validator.Validate(options.Skip, settings)).Throws(new ODataException("skip failure")).Pass();
        topValidator.SetupSequence(validator => validator.Validate(options.Top, settings)).Throws(new ODataException("top failure")).Pass();
        options.Skip.Validator = skipValidator.Object;
        options.Top.Validator = topValidator.Object;

        Assert.False(_validator.TryValidate(options, settings, out IEnumerable<string> firstErrors));
        Assert.True(_validator.TryValidate(options, settings, out IEnumerable<string> secondErrors));

        Assert.Equal(new[] { "skip failure", "top failure" }, firstErrors);
        Assert.Empty(secondErrors);
        skipValidator.Verify(validator => validator.Validate(options.Skip, settings), Times.Exactly(2));
        topValidator.Verify(validator => validator.Validate(options.Top, settings), Times.Exactly(2));
        skipValidator.VerifyNoOtherCalls();
        topValidator.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryValidate_PropagatesCancellation_WithoutCallingLaterValidators(bool taskCanceled)
    {
        var request = RequestFactory.Create("Get", "http://localhost/?$skip=2&$top=2&$filter=Name eq 'x'", setupAction: null);
        var options = new ODataQueryOptions(_context, request);
        var topValidator = new Mock<ITopQueryValidator>(MockBehavior.Strict);
        var filterValidator = new Mock<IFilterQueryValidator>(MockBehavior.Strict);
        var settings = new ODataValidationSettings { MaxSkip = 1 };
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        OperationCanceledException exception = taskCanceled ? new TaskCanceledException("canceled", null, cancellation.Token) : new OperationCanceledException(cancellation.Token);
        topValidator.Setup(validator => validator.Validate(options.Top, settings)).Throws(exception);
        options.Top.Validator = topValidator.Object;
        options.Filter.Validator = filterValidator.Object;

        Assert.Same(exception, Record.Exception(() => _validator.TryValidate(options, settings, out _)));
        Assert.Equal(cancellation.Token, exception.CancellationToken);
        topValidator.Verify(validator => validator.Validate(options.Top, settings), Times.Once());
        filterValidator.VerifyNoOtherCalls();
    }

    [Fact]
    public void TryValidate_SharedValidator_DoesNotMixConcurrentRequests()
    {
        var model = _context.Model;

        Parallel.For(1, 25, index =>
        {
            var context = new ODataQueryContext(model, typeof(QueryCompositionCustomer));
            context.DefaultQueryConfigurations.MaxTop = null;
            var request = RequestFactory.Create("Get", $"http://localhost/?$top={index}", setupAction: null);
            var options = new ODataQueryOptions(context, request);
            var settings = new ODataValidationSettings { MaxTop = index - 1 };
            string expected = Assert.Throws<ODataException>(() => _validator.Validate(options, settings)).Message;

            Assert.False(_validator.TryValidate(options, settings, out IEnumerable<string> errors));
            Assert.Equal(expected, Assert.Single(errors));
        });
    }

    [Theory]
    [InlineData("")]
    [InlineData("$skip=1&$top=1")]
    public void TryValidate_ValidWarmRequest_DoesNotAddAllocationsToValidate(string query)
    {
        var request = RequestFactory.Create("Get", "http://localhost/?" + query, setupAction: null);
        var options = new ODataQueryOptions(_context, request);
        var settings = new ODataValidationSettings();
        _validator.TryValidate(options, settings, out _);
        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int index = 0; index < 100; index++)
        {
            _validator.Validate(options, settings);
        }

        long baseline = GC.GetAllocatedBytesForCurrentThread() - before;
        before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 100; index++)
        {
            _validator.TryValidate(options, settings, out _);
        }

        Assert.Equal(baseline, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Theory]
    [MemberData(nameof(FilterQueryValidatorTests.HandledValidationExceptions), MemberType = typeof(FilterQueryValidatorTests))]
    public void TryValidate_CollectsDownstreamValidationFailures_WithoutRevalidatingOnEnumeration(Exception exception)
    {
        var request = RequestFactory.Create("Get", "http://localhost/?$skip=1&$top=1", setupAction: null);
        var options = new ODataQueryOptions(_context, request);
        var settings = new ODataValidationSettings();
        var skipValidator = new Mock<ISkipQueryValidator>(MockBehavior.Strict);
        var topValidator = new Mock<ITopQueryValidator>(MockBehavior.Strict);
        skipValidator.Setup(validator => validator.Validate(options.Skip, settings)).Throws(exception);
        topValidator.Setup(validator => validator.Validate(options.Top, settings)).Throws(new ODataException("top failure"));
        options.Skip.Validator = skipValidator.Object;
        options.Top.Validator = topValidator.Object;

        Assert.False(_validator.TryValidate(options, settings, out IEnumerable<string> errors));
        Assert.Equal(new[] { exception.Message, "top failure" }, errors);
        Assert.Equal(new[] { exception.Message, "top failure" }, errors);
        skipValidator.Verify(validator => validator.Validate(options.Skip, settings), Times.Once());
        topValidator.Verify(validator => validator.Validate(options.Top, settings), Times.Once());
        skipValidator.VerifyNoOtherCalls();
        topValidator.VerifyNoOtherCalls();
    }

    [Fact]
    public void TryValidate_PropagatesUnexpectedDownstreamFailure_AndAllowsRetry()
    {
        var request = RequestFactory.Create("Get", "http://localhost/?$skip=2&$top=2", setupAction: null);
        var options = new ODataQueryOptions(_context, request);
        var settings = new ODataValidationSettings { MaxSkip = 1 };
        var topValidator = new Mock<ITopQueryValidator>(MockBehavior.Strict);
        var exception = new FormatException("downstream failure");
        topValidator.SetupSequence(validator => validator.Validate(options.Top, settings)).Throws(exception).Pass();
        options.Top.Validator = topValidator.Object;

        Assert.Same(exception, Assert.Throws<FormatException>(() => _validator.TryValidate(options, settings, out _)));
        Assert.False(_validator.TryValidate(options, settings, out IEnumerable<string> errors));
        Assert.Single(errors);
        topValidator.Verify(validator => validator.Validate(options.Top, settings), Times.Exactly(2));
    }

    [Fact]
    public void TryValidate_DoesNotBypassCustomValidateOverride()
    {
        var request = RequestFactory.Create("Get", "http://localhost/?$top=1", setupAction: null);
        var options = new ODataQueryOptions(_context, request);
        var settings = new ODataValidationSettings();
        var validator = new Mock<ODataQueryValidator> { CallBase = true };
        validator.Setup(value => value.Validate(options, settings)).Throws(new ODataException("custom policy"));

        Assert.False(validator.Object.TryValidate(options, settings, out IEnumerable<string> errors));
        Assert.Equal("custom policy", Assert.Single(errors));
        validator.Verify(value => value.Validate(options, settings), Times.Once());
    }

    [Fact]
    public void TryValidate_InheritedImplementation_StillCollectsIndependentErrors()
    {
        var request = RequestFactory.Create("Get", "http://localhost/?$skip=2&$top=2", setupAction: null);
        var options = new ODataQueryOptions(_context, request);
        var settings = new ODataValidationSettings { MaxSkip = 1, MaxTop = 1 };
        var validator = new InheritedODataQueryValidator();

        Assert.False(validator.TryValidate(options, settings, out IEnumerable<string> errors));
        Assert.Equal(2, errors.Count());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryValidate_ValidatesCombinedProjectionOnce_WithOrWithoutIndependentFailure(bool independentFailure)
    {
        var request = RequestFactory.Create("Get", $"http://localhost/?$top={(independentFailure ? 2 : 1)}&$select=Name&$expand=Contacts", setupAction: null);
        var options = new ODataQueryOptions(_context, request);
        var settings = new ODataValidationSettings { MaxTop = 1 };
        var validator = new Mock<ISelectExpandQueryValidator>(MockBehavior.Strict);
        validator.Setup(value => value.Validate(options.SelectExpand, settings)).Throws(new ODataException("projection failure"));
        options.SelectExpand.Validator = validator.Object;

        Assert.False(_validator.TryValidate(options, settings, out IEnumerable<string> errors));
        Assert.Equal(independentFailure ? 2 : 1, errors.Count());
        Assert.Equal("projection failure", errors.Last());
        validator.Verify(value => value.Validate(options.SelectExpand, settings), Times.Once());
        validator.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryValidate_DoesNotBypassCountPathRestrictions_WhenPathIsAssignedAfterConstruction(bool allowCount)
    {
        var request = RequestFactory.Create("Get", "http://localhost/Customers/$count?$top=2", setupAction: null);
        var options = new ODataQueryOptions(_context, request);
        request.ODataFeature().Path = new ODataPath(CountSegment.Instance);
        var settings = new ODataValidationSettings { AllowedQueryOptions = AllowedQueryOptions.Top | (allowCount ? AllowedQueryOptions.Count : AllowedQueryOptions.None), MaxTop = 1 };

        Assert.False(_validator.TryValidate(options, settings, out IEnumerable<string> errors));
        Assert.Null(options.Count);
        Assert.Equal(allowCount ? 1 : 2, errors.Count());
        if (!allowCount)
        {
            Assert.Contains("Query option 'Count' is not allowed.", errors.Last());
        }
    }

    [Theory]
    [InlineData("Id gt 0")]
    [InlineData("cast('Microsoft.AspNetCore.OData.Tests.Query.Models.QueryCompositionCustomer')/Name eq 'x'")]
    public void TryValidate_SupportsBasePropertiesAndDerivedTypeCasts(string filter)
    {
        var context = new ODataQueryContext(_context.Model, typeof(QueryCompositionCustomerBase));
        context.DefaultQueryConfigurations.EnableFilter = true;
        var request = RequestFactory.Create("Get", "http://localhost/?$filter=" + Uri.EscapeDataString(filter), setupAction: null);
        var options = new ODataQueryOptions(context, request);

        Assert.True(_validator.TryValidate(options, new ODataValidationSettings(), out IEnumerable<string> errors));
        Assert.Empty(errors);
    }

    [Fact]
    public void TryValidate_DelegatesToValidate()
    {
        // Arrange
        var validator = new CountingODataQueryValidator();
        var message = RequestFactory.Create();
        var option = new ODataQueryOptions(_context, message);

        // Act
        var result = validator.TryValidate(option, new ODataValidationSettings(), out IEnumerable<string> errors);

        // Assert
        Assert.True(result);
        Assert.Empty(errors);
        Assert.Equal(1, validator.ValidateCallCount); // TryValidate ran Validate exactly once
    }

    private class CountingODataQueryValidator : ODataQueryValidator
    {
        public int ValidateCallCount { get; private set; }

        public override void Validate(ODataQueryOptions options, ODataValidationSettings validationSettings)
        {
            ValidateCallCount++;
            base.Validate(options, validationSettings);
        }
    }

    private class InheritedODataQueryValidator : ODataQueryValidator
    {
    }
}
