//-----------------------------------------------------------------------------
// <copyright file="ApplyQueryValidatorTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Query.Validator;
using Microsoft.AspNetCore.OData.Tests.Commons;
using Microsoft.AspNetCore.OData.Tests.Query.Models;
using Microsoft.OData;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Microsoft.OData.ModelBuilder.Config;
using Microsoft.OData.UriParser;
using Xunit;

namespace Microsoft.AspNetCore.OData.Tests.Query.Validator;

/// <summary>
/// Unit tests for <see cref="ApplyQueryValidator"/>.
/// The <c>filter</c> transformation is validated with the same rules as <c>$filter</c> (full parity,
/// tied to the model's <see cref="DefaultQueryConfigurations.EnableFilter"/> switch). The
/// <c>groupby</c>, <c>aggregate</c> and <c>compute</c> transformations are selective: they reject only
/// properties that the model explicitly restricts (a not-filterable attribute or a not-selectable
/// model-bound configuration), so a property that is not explicitly restricted keeps validating
/// regardless of the global enable switches.
/// </summary>
public class ApplyQueryValidatorTests
{
    private readonly ApplyQueryValidator _validator = new ApplyQueryValidator();

    [Theory]
    [InlineData("filter(Category/QueryableProducts/any(a:a/Category/EnumerableProducts/any(b:b/ProductName eq 'x')) in (true))")]
    [InlineData("compute(cast(Category/QueryableProducts/$count($filter=Category/EnumerableProducts/any(a:a/Category/EnumerableProducts/any(b:b/ProductName eq 'x'))),Edm.Int64) as Total)")]
    [InlineData("aggregate(cast(Category/QueryableProducts/$count($filter=Category/EnumerableProducts/all(a:a/Category/EnumerableProducts/any(b:b/ProductName eq 'x'))),Edm.Int64) with sum as Total)")]
    [InlineData("groupby((ProductName),aggregate(cast(Category/QueryableProducts/$count($filter=Category/EnumerableProducts/any(a:a/Category/EnumerableProducts/all(b:b/ProductName eq 'x'))),Edm.Int64) with sum as Total))")]
    [InlineData("compute(Category/QueryableProducts/any(a:a/Category/EnumerableProducts/$count($filter=Category/QueryableProducts/any(b:b/ProductName eq 'x')) gt 0) as Flag)")]
    public void AnyAllExpressionDepth_ApplyChecksFilterOperandsAndCountFilters(string expression)
    {
        var context = ValidationTestHelper.CreateDerivedProductsContext();
        var option = new ApplyQueryOption(expression, context);

        var error = Assert.Throws<ODataException>(() => _validator.Validate(option, new ODataValidationSettings()));

        Assert.Contains("The Any/All nesting limit of '1' has been exceeded.", error.Message);
        _validator.Validate(option, new ODataValidationSettings { MaxAnyAllExpressionDepth = 2 });
    }

    private const string NotFilterableMessage =
        "The property 'NotFilterableProperty' cannot be used in the $filter query option.";

    #region Argument validation

    [Fact]
    public void Validate_ThrowsArgumentNull_ForNullApplyQueryOption()
    {
        // Arrange & Act & Assert
        ExceptionAssert.ThrowsArgumentNull(
            () => _validator.Validate(null, new ODataValidationSettings()), "applyQueryOption");
    }

    [Fact]
    public void Validate_ThrowsArgumentNull_ForNullValidationSettings()
    {
        // Arrange
        var apply = new ApplyQueryOption("groupby((Name))", CreateContext());

        // Act & Assert
        ExceptionAssert.ThrowsArgumentNull(() => _validator.Validate(apply, null), "validationSettings");
    }

    #endregion

    #region TryValidate reports errors instead of throwing

    [Fact]
    public void TryValidate_ReturnsValidationError_ForNullApplyQueryOption()
    {
        // Arrange & Act
        var result = _validator.TryValidate(null, new ODataValidationSettings(), out IEnumerable<string> validationErrors);

        // Assert
        Assert.False(result);
        Assert.Single(validationErrors);
        Assert.Equal("Value cannot be null. (Parameter 'applyQueryOption')", validationErrors.First());
    }

    [Fact]
    public void TryValidate_ReturnsValidationError_ForNullValidationSettings()
    {
        // Arrange
        var option = new ApplyQueryOption("groupby((Name))", CreateContext());

        // Act
        var result = _validator.TryValidate(option, null, out IEnumerable<string> validationErrors);

        // Assert
        Assert.False(result);
        Assert.Single(validationErrors);
        Assert.Equal("Value cannot be null. (Parameter 'validationSettings')", validationErrors.First());
    }

    [Fact]
    public void TryValidate_ReturnsFalseAndError_WithoutThrowing_ForRestrictedProperty()
    {
        // Arrange - a not-filterable property referenced through compute is rejected without throwing.
        var option = new ApplyQueryOption("compute(NotFilterableProperty eq 'x' as F)", CreateContext());

        // Act
        var result = _validator.TryValidate(option, new ODataValidationSettings(), out IEnumerable<string> validationErrors);

        // Assert
        Assert.False(result);
        Assert.Single(validationErrors);
        Assert.Equal(NotFilterableMessage, validationErrors.First());
    }

    [Fact]
    public void TryValidate_ReturnsTrueAndNoErrors_ForUnrestrictedApply()
    {
        // Arrange
        var option = new ApplyQueryOption("groupby((Name),aggregate(AmountSpent with sum as Total))", CreateContext());

        // Act
        var result = _validator.TryValidate(option, new ODataValidationSettings(), out IEnumerable<string> validationErrors);

        // Assert
        Assert.True(result);
        Assert.Empty(validationErrors);
    }

    #endregion

    #region groupby / aggregate / compute reject explicitly restricted (not-filterable) properties

    [Theory]
    [InlineData("groupby((NotFilterableProperty))")]
    [InlineData("groupby((NonFilterableProperty))")]
    [InlineData("groupby((Id,NotFilterableProperty))")]
    [InlineData("groupby((Address/NotFilterableProperty))")]
    public void Validate_Throws_ForRestrictedPropertyInGroupBy(string apply)
    {
        // Arrange
        var option = new ApplyQueryOption(apply, CreateContext());

        // Act & Assert
        ExceptionAssert.Throws<ODataException>(() => _validator.Validate(option, new ODataValidationSettings()));
    }

    [Theory]
    [InlineData("aggregate(NotFilterableProperty with countdistinct as R)")]
    [InlineData("aggregate(NonFilterableProperty with countdistinct as R)")]
    [InlineData("groupby((Id),aggregate(NotFilterableProperty with countdistinct as R))")]
    [InlineData("aggregate(Contacts/$count($filter=NotFilterableProperty eq 'x') with sum as R)")]
    public void Validate_Throws_ForRestrictedPropertyInAggregate(string apply)
    {
        // Arrange
        var option = new ApplyQueryOption(apply, CreateContext());

        // Act & Assert - both [NotFilterable] and [NonFilterable] properties are rejected.
        ExceptionAssert.Throws<ODataException>(() => _validator.Validate(option, new ODataValidationSettings()));
    }

    [Theory]
    [InlineData("compute(NotFilterableProperty eq 'x' as F)")]
    [InlineData("compute(length(NotFilterableProperty) as L)")]
    [InlineData("compute(Name eq 'a' or NotFilterableProperty eq 'b' as F)")]
    [InlineData("compute(Address/NotFilterableProperty eq 'x' as F)")]
    [InlineData("compute(Contacts/$count($filter=NotFilterableProperty eq 'x') as C)")]
    public void Validate_Throws_ForRestrictedPropertyInCompute(string apply)
    {
        // Arrange
        var option = new ApplyQueryOption(apply, CreateContext());

        // Act & Assert
        ExceptionAssert.Throws<ODataException>(
            () => _validator.Validate(option, new ODataValidationSettings()), NotFilterableMessage);
    }

    [Fact]
    public void Validate_Throws_ForRestrictedPropertyInEntitySetAggregate()
    {
        // Arrange - aggregate over a navigation collection where the inner property is restricted.
        var option = new ApplyQueryOption("aggregate(Contacts(NotFilterableProperty with countdistinct as R))", CreateContext());

        // Act & Assert
        ExceptionAssert.Throws<ODataException>(
            () => _validator.Validate(option, new ODataValidationSettings()), NotFilterableMessage);
    }

    [Fact]
    public void Validate_Throws_ForRestrictedPropertyInsideAnyLambdaBody()
    {
        // Arrange - the restricted property is referenced only inside the any(...) lambda body.
        var option = new ApplyQueryOption("compute(Contacts/any(c: c/NotFilterableProperty ne null) as HasRestricted)", CreateContext());

        // Act & Assert
        ExceptionAssert.Throws<ODataException>(
            () => _validator.Validate(option, new ODataValidationSettings()), NotFilterableMessage);
    }

    [Fact]
    public void Validate_Throws_ForRestrictedPropertyInsideAllLambdaBody()
    {
        // Arrange - the restricted property is referenced only inside the all(...) lambda body; this
        // guards the all(...) body being walked the same way as the any(...) body.
        var option = new ApplyQueryOption("compute(Contacts/all(c: c/NotFilterableProperty ne null) as AllRestricted)", CreateContext());

        // Act & Assert
        ExceptionAssert.Throws<ODataException>(
            () => _validator.Validate(option, new ODataValidationSettings()), NotFilterableMessage);
    }

    [Fact]
    public void Validate_Throws_ForRestrictedPropertyThroughSingleNavigation()
    {
        // Arrange - restricted property reached through a single-valued navigation.
        var option = new ApplyQueryOption("compute(RelationshipManager/NotFilterableProperty eq 'x' as F)", CreateContext());

        // Act & Assert
        ExceptionAssert.Throws<ODataException>(
            () => _validator.Validate(option, new ODataValidationSettings()), NotFilterableMessage);
    }

    #endregion

    #region groupby / aggregate / compute are a no-op for unrestricted properties (default, unconfigured context)

    // The context leaves EnableFilter/EnableSelect at their framework defaults (false). These cases
    // prove the groupby/aggregate/compute walk is selective: an unrestricted property keeps validating
    // without error even though nothing enabled filter or select globally.
    [Theory]
    [InlineData("groupby((Name))")]
    [InlineData("groupby((Id))")]
    [InlineData("groupby((Name,Id))")]
    [InlineData("groupby((Address/City))")]
    [InlineData("groupby((Name),aggregate(AmountSpent with sum as Total))")]
    [InlineData("aggregate(AmountSpent with sum as Total)")]
    [InlineData("aggregate($count as Count)")]
    [InlineData("aggregate(Contacts/$count($filter=Name eq 'x') with sum as R)")]
    [InlineData("aggregate(Contacts(Name with countdistinct as R))")]
    [InlineData("compute(AmountSpent mul 2 as Double)")]
    [InlineData("compute(length(Name) as L)")]
    [InlineData("compute(Contacts/any(c: c/Name ne null) as HasNamed)")]
    [InlineData("compute(Contacts/all(c: c/Name ne null) as AllNamed)")]
    [InlineData("compute(RelationshipManager/Name eq 'x' as F)")]
    [InlineData("compute(Contacts/$count($filter=Name eq 'x') as C)")]
    public void Validate_DoesNotThrow_ForUnrestrictedPropertyInGroupByAggregateCompute(string apply)
    {
        // Arrange
        var option = new ApplyQueryOption(apply, CreateContext());

        // Act & Assert
        ExceptionAssert.DoesNotThrow(() => _validator.Validate(option, new ODataValidationSettings()));
    }

    #endregion

    #region filter transformation keeps full $filter parity

    [Fact]
    public void Validate_Throws_ForRestrictedPropertyInFilterTransformation()
    {
        // Arrange - filter is validated as $filter, so the restricted property is rejected.
        var option = new ApplyQueryOption("filter(NotFilterableProperty eq 'x')", CreateFilterEnabledContext());

        // Act & Assert
        ExceptionAssert.Throws<ODataException>(
            () => _validator.Validate(option, new ODataValidationSettings()), NotFilterableMessage);
    }

    [Fact]
    public void Validate_DoesNotThrow_ForUnrestrictedPropertyInFilterTransformation_WhenFilterEnabled()
    {
        // Arrange - when the model enables filter, an unrestricted property validates through filter().
        var option = new ApplyQueryOption("filter(Name eq 'x')", CreateFilterEnabledContext());

        // Act & Assert
        ExceptionAssert.DoesNotThrow(() => _validator.Validate(option, new ODataValidationSettings()));
    }

    [Fact]
    public void Validate_Throws_ForFilterTransformation_MirrorsDollarFilterWhenFilterNotEnabled()
    {
        // Arrange - the same unrestricted property inside filter() is rejected when the model does not
        // enable filter, exactly as $filter=Name would be. This documents that filter() follows $filter
        // parity while groupby((Name)) on the identical context is a no-op (see the no-op theory above).
        var context = CreateContext();
        var filterOption = new ApplyQueryOption("filter(Name eq 'x')", context);
        var groupByOption = new ApplyQueryOption("groupby((Name))", context);

        // Act & Assert
        ExceptionAssert.Throws<ODataException>(
            () => _validator.Validate(filterOption, new ODataValidationSettings()),
            "The property 'Name' cannot be used in the $filter query option.");
        ExceptionAssert.DoesNotThrow(() => _validator.Validate(groupByOption, new ODataValidationSettings()));
    }

    #endregion

    #region Chained transformations

    [Fact]
    public void Validate_Throws_WhenRestrictedPropertyAppearsInLaterTransformation()
    {
        // Arrange - the first transformation is allowed; the restricted property is in the second.
        var option = new ApplyQueryOption("filter(Name eq 'x')/groupby((NotFilterableProperty))", CreateFilterEnabledContext());

        // Act & Assert
        ExceptionAssert.Throws<ODataException>(
            () => _validator.Validate(option, new ODataValidationSettings()), NotFilterableMessage);
    }

    #endregion

    #region groupby / aggregate / compute enforce operator, function and node-count limits

    // These cases prove that the operator / function allow-lists and the node-count limit from
    // ODataValidationSettings are enforced for the groupby/aggregate/compute transformations, not just
    // for filter(). The referenced properties (Name/AmountSpent) are unrestricted, so only the
    // operator/function/complexity limit can be the cause of the rejection.

    [Fact]
    public void Validate_Throws_ForDisallowedFunctionInCompute()
    {
        // Arrange - length(...) is used but AllowedFunctions excludes Length.
        var option = new ApplyQueryOption("compute(length(Name) as L)", CreateContext());
        var settings = new ODataValidationSettings { AllowedFunctions = AllowedFunctions.AllFunctions & ~AllowedFunctions.Length };

        // Act & Assert
        ExceptionAssert.Throws<ODataException>(
            () => _validator.Validate(option, settings),
            "Function 'length' is not allowed. To allow it, set the 'AllowedFunctions' property on EnableQueryAttribute or QueryValidationSettings.");
    }

    [Fact]
    public void Validate_Throws_ForDisallowedArithmeticOperatorInCompute()
    {
        // Arrange - 'mul' is used but AllowedArithmeticOperators excludes Multiply.
        var option = new ApplyQueryOption("compute(AmountSpent mul 2 as Double)", CreateContext());
        var settings = new ODataValidationSettings { AllowedArithmeticOperators = AllowedArithmeticOperators.All & ~AllowedArithmeticOperators.Multiply };

        // Act & Assert
        ExceptionAssert.Throws<ODataException>(
            () => _validator.Validate(option, settings),
            "Arithmetic operator 'Multiply' is not allowed. To allow it, set the 'AllowedArithmeticOperators' property on EnableQueryAttribute or QueryValidationSettings.");
    }

    [Fact]
    public void Validate_Throws_ForDisallowedLogicalOperatorInCompute()
    {
        // Arrange - 'eq' is used but AllowedLogicalOperators excludes Equal.
        var option = new ApplyQueryOption("compute(Name eq 'x' as Flag)", CreateContext());
        var settings = new ODataValidationSettings { AllowedLogicalOperators = AllowedLogicalOperators.All & ~AllowedLogicalOperators.Equal };

        // Act & Assert
        ExceptionAssert.Throws<ODataException>(
            () => _validator.Validate(option, settings),
            "Logical operator 'Equal' is not allowed. To allow it, set the 'AllowedLogicalOperators' property on EnableQueryAttribute or QueryValidationSettings.");
    }

    [Fact]
    public void Validate_Throws_ForDisallowedArithmeticOperatorInAggregate()
    {
        // Arrange - the aggregate expression itself contains 'mul', which is disallowed.
        var option = new ApplyQueryOption("aggregate(AmountSpent mul 2 with sum as Total)", CreateContext());
        var settings = new ODataValidationSettings { AllowedArithmeticOperators = AllowedArithmeticOperators.All & ~AllowedArithmeticOperators.Multiply };

        // Act & Assert
        ExceptionAssert.Throws<ODataException>(
            () => _validator.Validate(option, settings),
            "Arithmetic operator 'Multiply' is not allowed. To allow it, set the 'AllowedArithmeticOperators' property on EnableQueryAttribute or QueryValidationSettings.");
    }

    [Fact]
    public void Validate_Throws_WhenNodeCountExceededInCompute()
    {
        // Arrange - a small MaxNodeCount is exceeded by the compute expression tree.
        var option = new ApplyQueryOption("compute(AmountSpent mul 2 as Double)", CreateContext());
        var settings = new ODataValidationSettings { MaxNodeCount = 1 };

        // Act & Assert
        ExceptionAssert.Throws<ODataException>(
            () => _validator.Validate(option, settings),
            "The node count limit of '1' has been exceeded. To increase the limit, set the 'MaxNodeCount' property on EnableQueryAttribute or ODataValidationSettings.");
    }

    [Fact]
    public void Validate_EmptyAnyPreservesFilterNodeCountBoundary()
    {
        ODataQueryContext context = CreateContext();
        context.DefaultQueryConfigurations.EnableFilter = true;
        var settings = new ODataValidationSettings { MaxNodeCount = 3 };
        var filter = new FilterQueryOption("Contacts/any()", context);
        var apply = new ApplyQueryOption("compute(Contacts/any() as Flag)", context);

        new FilterQueryValidator().Validate(filter, settings);
        _validator.Validate(apply, settings);
    }

    [Fact]
    public void Validate_EmptyAnyRejectsAtLowerNodeCountBoundary()
    {
        ODataQueryContext context = CreateContext();
        context.DefaultQueryConfigurations.EnableFilter = true;
        var settings = new ODataValidationSettings { MaxNodeCount = 2 };
        var filter = new FilterQueryOption("Contacts/any()", context);
        var apply = new ApplyQueryOption("compute(Contacts/any() as Flag)", context);

        ODataException filterError = Assert.Throws<ODataException>(
            () => new FilterQueryValidator().Validate(filter, settings));
        ODataException applyError = Assert.Throws<ODataException>(
            () => _validator.Validate(apply, settings));

        Assert.Contains("node count limit", filterError.Message);
        Assert.Contains("node count limit", applyError.Message);
    }

    [Theory]
    [InlineData("compute(length(Name) as L)")]
    [InlineData("compute(AmountSpent mul 2 as Double)")]
    [InlineData("compute(Name eq 'x' as Flag)")]
    [InlineData("aggregate(AmountSpent mul 2 with sum as Total)")]
    public void Validate_DoesNotThrow_ForOperatorFunctionOrNodeCount_WhenLimitsPermit(string apply)
    {
        // Arrange - default settings allow every function/operator and set MaxNodeCount to 100, so the
        // same expressions that the restrictive settings above reject validate cleanly here. This guards
        // against the new enforcement producing false rejections under permissive limits.
        var option = new ApplyQueryOption(apply, CreateContext());

        // Act & Assert
        ExceptionAssert.DoesNotThrow(() => _validator.Validate(option, new ODataValidationSettings()));
    }

    #endregion

    #region Not-selectable (model-bound) properties in groupby

    [Fact]
    public void Validate_Throws_ForNotSelectablePropertyInGroupBy()
    {
        // Arrange
        var option = new ApplyQueryOption("groupby((RestrictedName))", CreateNotSelectableContext());

        // Act & Assert
        ExceptionAssert.Throws<ODataException>(
            () => _validator.Validate(option, new ODataValidationSettings()),
            "The property 'RestrictedName' cannot be used in the $select query option.");
    }

    [Fact]
    public void Validate_DoesNotThrow_ForSelectablePropertyInGroupBy()
    {
        // Arrange
        var option = new ApplyQueryOption("groupby((AllowedName))", CreateNotSelectableContext());

        // Act & Assert
        ExceptionAssert.DoesNotThrow(() => _validator.Validate(option, new ODataValidationSettings()));
    }

    [Theory]
    [InlineData("groupby((Restricted/Value))")]
    [InlineData("aggregate(Restricted/Value with countdistinct as R)")]
    [InlineData("compute(Restricted/Value eq 'x' as F)")]
    [InlineData("compute(tolower(Restricted/Value) eq 'x' as F)")]
    [InlineData("compute(Allowed/Value eq 'x' as First,Restricted/Value eq 'y' as Second)")]
    [InlineData("groupby((Details/Value))")]
    public void Validate_Throws_ForPathScopedNotFilterablePropertyInApply(string apply)
    {
        var context = ValidationTestHelper.CreatePathScopedRestrictionContext(
            restrictFilter: true,
            restrictSelect: false);

        var error = Assert.Throws<ODataException>(
            () => _validator.Validate(new ApplyQueryOption(apply, context), new ODataValidationSettings()));

        Assert.Contains("cannot be used in the $filter query option", error.Message);
    }

    [Theory]
    [InlineData("groupby((Allowed/Value))")]
    [InlineData("aggregate(Allowed/Value with countdistinct as R)")]
    [InlineData("compute(Allowed/Value eq 'x' as F)")]
    [InlineData("compute(tolower(Allowed/Value) eq 'x' as F)")]
    [InlineData("groupby((Restricted/Other))")]
    [InlineData("compute(Restricted/Other eq 'x' as First,Allowed/Value eq 'y' as Second)")]
    [InlineData("groupby((OtherDetails/Value))")]
    public void Validate_DoesNotThrow_ForPathScopedUnrestrictedPropertyInApply(string apply)
    {
        var context = ValidationTestHelper.CreatePathScopedRestrictionContext(
            restrictFilter: true,
            restrictSelect: false);

        _validator.Validate(new ApplyQueryOption(apply, context), new ODataValidationSettings());
    }

    [Fact]
    public void Validate_Throws_ForPathScopedNotSelectablePropertyInApply()
    {
        var context = ValidationTestHelper.CreatePathScopedRestrictionContext(
            restrictFilter: false,
            restrictSelect: true);
        var option = new ApplyQueryOption("groupby((Restricted/Value))", context);

        var error = Assert.Throws<ODataException>(() => _validator.Validate(option, new ODataValidationSettings()));

        Assert.Contains("cannot be used in the $select query option", error.Message);
    }

    [Fact]
    public void Validate_EntitySetAggregateChildrenInheritNavigationPath()
    {
        var builder = new ODataConventionModelBuilder { Namespace = "NS" };
        builder.EntitySet<ContextRoot>("Roots");
        builder.EntitySet<RestrictedAggregateSource>("RestrictedAggregateSources");
        builder.EntitySet<AllowedAggregateSource>("AllowedAggregateSources");
        IEdmModel model = builder.GetEdmModel();
        IEdmEntityType restrictedSourceType = model.SchemaElements.OfType<IEdmEntityType>().Single(type => type.Name == nameof(RestrictedAggregateSource));
        var settings = new ModelBoundQuerySettings();
        settings.FilterConfigurations.Add(nameof(RestrictedAggregateSource.Value), false);
        model.SetAnnotationValue(restrictedSourceType, settings);
        var context = new ODataQueryContext(model, typeof(ContextRoot), null);
        context.DefaultQueryConfigurations.EnableFilter = true;
        context.DefaultQueryConfigurations.EnableSelect = true;

        var error = Assert.Throws<ODataException>(() => _validator.Validate(new ApplyQueryOption("aggregate(RestrictedAggregateSources(Value with countdistinct as Total))", context), new ODataValidationSettings()));

        Assert.Contains("cannot be used in the $filter query option", error.Message);
        _validator.Validate(new ApplyQueryOption("aggregate(AllowedAggregateSources(Value with countdistinct as Total))", context), new ODataValidationSettings());
    }

    [Fact]
    public void Validate_ResourceFunctionCallsUseSourcePathAndResultType()
    {
        var builder = new ODataConventionModelBuilder { Namespace = "NS" };
        builder.EntitySet<ContextRoot>("Roots");
        builder.EntitySet<ContextSource>("Sources");
        builder.EntitySet<RestrictedFunctionResult>("RestrictedFunctionResults");
        builder.EntitySet<AllowedFunctionResult>("AllowedFunctionResults");
        builder.EntityType<ContextSource>().Function("GetRestrictedResult").ReturnsFromEntitySet<RestrictedFunctionResult>("RestrictedFunctionResults");
        builder.EntityType<ContextSource>().Function("GetAllowedResult").ReturnsFromEntitySet<AllowedFunctionResult>("AllowedFunctionResults").Parameter<string>("value").Optional();
        IEdmModel model = builder.GetEdmModel();
        IEdmEntityType rootType = model.SchemaElements.OfType<IEdmEntityType>().Single(type => type.Name == nameof(ContextRoot));
        IEdmNavigationProperty restrictedSource = rootType.NavigationProperties().Single(property => property.Name == nameof(ContextRoot.RestrictedSource));
        var pathSettings = new ModelBoundQuerySettings();
        pathSettings.FilterConfigurations.Add(nameof(AllowedFunctionResult.PathValue), false);
        pathSettings.FilterConfigurations.Add(nameof(ContextSource.Value), false);
        model.SetAnnotationValue(restrictedSource, pathSettings);
        IEdmEntityType restrictedResultType = model.SchemaElements.OfType<IEdmEntityType>().Single(type => type.Name == nameof(RestrictedFunctionResult));
        var typeSettings = new ModelBoundQuerySettings();
        typeSettings.FilterConfigurations.Add(nameof(RestrictedFunctionResult.TypeValue), false);
        model.SetAnnotationValue(restrictedResultType, typeSettings);
        var rootSettings = new ModelBoundQuerySettings();
        rootSettings.FilterConfigurations.Add(nameof(ContextRoot.RestrictedValue), false);
        model.SetAnnotationValue(rootType, rootSettings);
        var context = new ODataQueryContext(model, typeof(ContextRoot), null);
        context.DefaultQueryConfigurations.EnableFilter = true;
        context.DefaultQueryConfigurations.EnableSelect = true;

        var pathError = Assert.Throws<ODataException>(() => _validator.Validate(new ApplyQueryOption("compute(RestrictedSource/NS.GetAllowedResult()/PathValue eq 'x' as Flag)", context), new ODataValidationSettings()));
        var typeError = Assert.Throws<ODataException>(() => _validator.Validate(new ApplyQueryOption("compute(AllowedSource/NS.GetRestrictedResult()/TypeValue eq 'x' as Flag)", context), new ODataValidationSettings()));
        var argumentError = Assert.Throws<ODataException>(() => _validator.Validate(new ApplyQueryOption("compute(AllowedSource/NS.GetAllowedResult(value=RestrictedSource/Value)/PathValue eq 'x' as Flag)", context), new ODataValidationSettings()));
        var rootArgumentError = Assert.Throws<ODataException>(() => _validator.Validate(new ApplyQueryOption("compute(AllowedSource/NS.GetAllowedResult(value=RestrictedValue)/PathValue eq 'x' as Flag)", context), new ODataValidationSettings()));

        Assert.Contains("cannot be used in the $filter query option", pathError.Message);
        Assert.Contains("cannot be used in the $filter query option", typeError.Message);
        Assert.Contains("cannot be used in the $filter query option", argumentError.Message);
        Assert.Contains("cannot be used in the $filter query option", rootArgumentError.Message);
        _validator.Validate(new ApplyQueryOption("compute(AllowedSource/NS.GetAllowedResult()/PathValue eq 'x' as Flag)", context), new ODataValidationSettings());
        _validator.Validate(new ApplyQueryOption("compute(AllowedSource/NS.GetAllowedResult(value=AllowedSource/Value)/PathValue eq 'x' as Flag)", context), new ODataValidationSettings());
    }

    [Fact]
    public void Validate_PrimitiveFunctionCallsValidateRestrictedSource()
    {
        var builder = new ODataConventionModelBuilder { Namespace = "NS" };
        builder.EntitySet<ContextRoot>("Roots");
        builder.EntitySet<ContextSource>("Sources");
        builder.EntityType<ContextSource>().Function("GetValue").Returns<string>();
        IEdmModel model = builder.GetEdmModel();
        IEdmEntityType rootType = model.SchemaElements.OfType<IEdmEntityType>().Single(type => type.Name == nameof(ContextRoot));
        var settings = new ModelBoundQuerySettings();
        settings.FilterConfigurations.Add(nameof(ContextRoot.RestrictedSource), false);
        model.SetAnnotationValue(rootType, settings);
        var context = new ODataQueryContext(model, typeof(ContextRoot), null);
        context.DefaultQueryConfigurations.EnableFilter = true;
        context.DefaultQueryConfigurations.EnableSelect = true;

        var error = Assert.Throws<ODataException>(
            () => _validator.Validate(
                new ApplyQueryOption("compute(RestrictedSource/NS.GetValue() eq 'x' as Flag)", context),
                new ODataValidationSettings()));

        Assert.Contains("cannot be used in the $filter query option", error.Message);
        _validator.Validate(
            new ApplyQueryOption("compute(AllowedSource/NS.GetValue() eq 'x' as Flag)", context),
            new ODataValidationSettings());
    }

    [Fact]
    public void Validate_CountFiltersUseCollectionNavigationPath()
    {
        var builder = new ODataConventionModelBuilder { Namespace = "NS" };
        builder.EntitySet<ContextRoot>("Roots");
        builder.EntitySet<ContextSource>("Sources");
        IEdmModel model = builder.GetEdmModel();
        IEdmEntityType rootType = model.SchemaElements.OfType<IEdmEntityType>().Single(type => type.Name == nameof(ContextRoot));
        IEdmNavigationProperty restrictedSources = rootType.NavigationProperties().Single(property => property.Name == nameof(ContextRoot.RestrictedSources));
        var settings = new ModelBoundQuerySettings();
        settings.FilterConfigurations.Add(nameof(ContextSource.Value), false);
        model.SetAnnotationValue(restrictedSources, settings);
        var context = new ODataQueryContext(model, typeof(ContextRoot), null);
        context.DefaultQueryConfigurations.EnableFilter = true;
        context.DefaultQueryConfigurations.EnableSelect = true;

        var error = Assert.Throws<ODataException>(() => _validator.Validate(
            new ApplyQueryOption("compute(RestrictedSources/$count($filter=Value eq 'x') as Total)", context),
            new ODataValidationSettings()));

        Assert.Contains("cannot be used in the $filter query option", error.Message);
        _validator.Validate(
            new ApplyQueryOption("compute(AllowedSources/$count($filter=Value eq 'x') as Total)", context),
            new ODataValidationSettings());
    }

    [Fact]
    public void Validate_NestedLambdaOuterVariableUsesItsOwnNavigationPath()
    {
        var builder = new ODataConventionModelBuilder { Namespace = "NS" };
        builder.EntitySet<ContextRoot>("Roots");
        builder.EntitySet<ContextSource>("Sources");
        IEdmModel model = builder.GetEdmModel();
        IEdmEntityType rootType = model.SchemaElements.OfType<IEdmEntityType>().Single(type => type.Name == nameof(ContextRoot));
        IEdmNavigationProperty restrictedSources = rootType.NavigationProperties().Single(property => property.Name == nameof(ContextRoot.RestrictedSources));
        var settings = new ModelBoundQuerySettings();
        settings.FilterConfigurations.Add(nameof(ContextSource.Value), false);
        model.SetAnnotationValue(restrictedSources, settings);
        var context = new ODataQueryContext(model, typeof(ContextRoot), null);
        context.DefaultQueryConfigurations.EnableFilter = true;
        context.DefaultQueryConfigurations.EnableSelect = true;

        var validationSettings = new ODataValidationSettings { MaxAnyAllExpressionDepth = 2 };
        var error = Assert.Throws<ODataException>(() => _validator.Validate(new ApplyQueryOption("compute(RestrictedSources/any(outer:outer/Children/any(inner:outer/Value eq 'x')) as Flag)", context), validationSettings));
        var allError = Assert.Throws<ODataException>(() => _validator.Validate(new ApplyQueryOption("compute(RestrictedSources/all(outer:outer/Children/all(inner:outer/Value eq 'x')) as Flag)", context), validationSettings));

        Assert.Contains("cannot be used in the $filter query option", error.Message);
        Assert.Contains("cannot be used in the $filter query option", allError.Message);
        _validator.Validate(new ApplyQueryOption("compute(AllowedSources/any(outer:outer/Children/any(inner:outer/Value eq 'x')) as Flag)", context), validationSettings);
        _validator.Validate(new ApplyQueryOption("compute(AllowedSources/all(outer:outer/Children/all(inner:outer/Value eq 'x')) as Flag)", context), validationSettings);
    }

    [Fact]
    public void Validate_ResourceCastsUseTargetTypeAndPreserveNavigationPath()
    {
        var builder = new ODataConventionModelBuilder { Namespace = "NS" };
        builder.EntitySet<ContextRoot>("Roots");
        builder.EntitySet<BaseResource>("Resources");
        builder.EntityType<DerivedResource>().DerivesFrom<BaseResource>();
        IEdmModel model = builder.GetEdmModel();
        IEdmEntityType rootType = model.SchemaElements.OfType<IEdmEntityType>().Single(type => type.Name == nameof(ContextRoot));
        IEdmNavigationProperty restrictedResource = rootType.NavigationProperties().Single(property => property.Name == nameof(ContextRoot.RestrictedResource));
        IEdmNavigationProperty restrictedResources = rootType.NavigationProperties().Single(property => property.Name == nameof(ContextRoot.RestrictedResources));
        var singlePathSettings = new ModelBoundQuerySettings();
        singlePathSettings.FilterConfigurations.Add(nameof(DerivedResource.PathValue), false);
        model.SetAnnotationValue(restrictedResource, singlePathSettings);
        var collectionPathSettings = new ModelBoundQuerySettings();
        collectionPathSettings.FilterConfigurations.Add(nameof(DerivedResource.PathValue), false);
        model.SetAnnotationValue(restrictedResources, collectionPathSettings);
        IEdmEntityType derivedType = model.SchemaElements.OfType<IEdmEntityType>().Single(type => type.Name == nameof(DerivedResource));
        var typeSettings = new ModelBoundQuerySettings();
        typeSettings.FilterConfigurations.Add(nameof(DerivedResource.TypeValue), false);
        model.SetAnnotationValue(derivedType, typeSettings);
        var context = new ODataQueryContext(model, typeof(ContextRoot), null);
        context.DefaultQueryConfigurations.EnableFilter = true;
        context.DefaultQueryConfigurations.EnableSelect = true;

        var singlePathError = Assert.Throws<ODataException>(() => _validator.Validate(new ApplyQueryOption("compute(RestrictedResource/NS.DerivedResource/PathValue eq 'x' as Flag)", context), new ODataValidationSettings()));
        var collectionPathError = Assert.Throws<ODataException>(() => _validator.Validate(new ApplyQueryOption("compute(RestrictedResources/NS.DerivedResource/any(resource:resource/PathValue eq 'x') as Flag)", context), new ODataValidationSettings()));
        var singleTypeError = Assert.Throws<ODataException>(() => _validator.Validate(new ApplyQueryOption("compute(AllowedResource/NS.DerivedResource/TypeValue eq 'x' as Flag)", context), new ODataValidationSettings()));
        var collectionTypeError = Assert.Throws<ODataException>(() => _validator.Validate(new ApplyQueryOption("compute(AllowedResources/NS.DerivedResource/any(resource:resource/TypeValue eq 'x') as Flag)", context), new ODataValidationSettings()));

        Assert.Contains("cannot be used in the $filter query option", singlePathError.Message);
        Assert.Contains("cannot be used in the $filter query option", collectionPathError.Message);
        Assert.Contains("cannot be used in the $filter query option", singleTypeError.Message);
        Assert.Contains("cannot be used in the $filter query option", collectionTypeError.Message);
        _validator.Validate(new ApplyQueryOption("compute(AllowedResource/NS.DerivedResource/PathValue eq 'x' as First,AllowedResources/NS.DerivedResource/any(resource:resource/PathValue eq 'x') as Second)", context), new ODataValidationSettings());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Validate_CountFilterOpenPropertyPreservesAnyAllDepth(bool collection)
    {
        var context = ValidationTestHelper.CreateCustomerContext();
        FilterQueryOption option = new FilterQueryOption(
            "Contacts/any(a:a/Contacts/any(b:b/Name eq 'x'))",
            context);
        AnyNode nested = Assert.IsType<AnyNode>(option.FilterClause.Expression);
        SingleValueNode filterExpression;
        if (collection)
        {
            CollectionOpenPropertyAccessNode collectionOpenProperty =
                new CollectionOpenPropertyAccessNode(nested, "Values");
            filterExpression = new AnyNode(new Collection<RangeVariable>(), null)
            {
                Source = collectionOpenProperty,
                Body = new ConstantNode(true)
            };
        }
        else
        {
            filterExpression = new SingleValueOpenPropertyAccessNode(nested, "Value");
        }

        var filter = new FilterClause(filterExpression, option.FilterClause.RangeVariable);
        var count = new CountNode((CollectionNode)nested.Source, filter, null);

        var error = Assert.Throws<ODataException>(
            () => QueryNodeRestrictionValidator.Validate(
                count,
                context,
                new ODataValidationSettings()));

        Assert.Contains("Any/All nesting limit", error.Message);
    }

    #endregion

    #region Virtual Validate can be overridden by a derived validator

    [Fact]
    public void Validate_IsInvoked_OnDerivedValidator_AndBaseEnforcementStillRuns()
    {
        // Arrange
        var validator = new TrackingApplyQueryValidator();
        var option = new ApplyQueryOption("groupby((NotFilterableProperty))", CreateContext());

        // Act & Assert - the override runs and the base enforcement is still applied.
        ExceptionAssert.Throws<ODataException>(() => validator.Validate(option, new ODataValidationSettings()));
        Assert.Equal(1, validator.ValidateCallCount);
    }

    [Fact]
    public void Validate_CanBeFullyReplaced_ByDerivedValidator()
    {
        // Arrange - a derived validator that does not call base replaces the enforcement entirely.
        var validator = new NoOpApplyQueryValidator();
        var option = new ApplyQueryOption("groupby((NotFilterableProperty))", CreateContext());

        // Act & Assert
        ExceptionAssert.DoesNotThrow(() => validator.Validate(option, new ODataValidationSettings()));
    }

    #endregion

    [Fact]
    public void Validate_Throws_WhenFunctionCallDepthExceeded()
    {
        var builder = new ODataConventionModelBuilder();
        builder.EntitySet<QueryCompositionCustomer>("Customers");
        var context = new ODataQueryContext(builder.GetEdmModel(), typeof(QueryCompositionCustomer), null);
        var option = new ApplyQueryOption("compute(tolower(toupper(Name)) as Normalized)", context);
        var settings = new ODataValidationSettings { MaxFunctionCallDepth = 1 };

        var exception = Assert.Throws<ODataException>(() => _validator.Validate(option, settings));

        Assert.Contains("MaxFunctionCallDepth", exception.Message);
    }

    [Theory]
    [InlineData("compute(tolower(toupper(Name)) as Normalized)", 2)]
    [InlineData("compute(tolower(Name) as Lower,toupper(Name) as Upper)", 1)]
    public void Validate_DoesNotThrow_WhenFunctionCallDepthPermits(string apply, int maxFunctionCallDepth)
    {
        var builder = new ODataConventionModelBuilder();
        builder.EntitySet<QueryCompositionCustomer>("Customers");
        var context = new ODataQueryContext(builder.GetEdmModel(), typeof(QueryCompositionCustomer), null);
        var option = new ApplyQueryOption(apply, context);
        var settings = new ODataValidationSettings { MaxFunctionCallDepth = maxFunctionCallDepth };

        _validator.Validate(option, settings);
    }

    #region Helpers

    // Context over QueryCompositionCustomer, which carries the [NotFilterable]/[NonFilterable]
    // properties and unrestricted Name/Id/AmountSpent. EnableFilter/EnableSelect are left at their
    // framework defaults (false), so the no-op cases prove the walk does not depend on those switches.
    private static ODataQueryContext CreateContext()
    {
        return ValidationTestHelper.CreateCustomerContext();
    }

    // Same model, but with filtering enabled so the filter() parity cases exercise an enabled model.
    private static ODataQueryContext CreateFilterEnabledContext()
    {
        var context = ValidationTestHelper.CreateCustomerContext();
        context.DefaultQueryConfigurations.EnableFilter = true;
        context.DefaultQueryConfigurations.EnableSelect = true;
        return context;
    }

    // Context where RestrictedName is configured as not selectable via model-bound query settings.
    // EnableSelect is left false to show the model-bound configuration is honored on its own.
    private static ODataQueryContext CreateNotSelectableContext()
    {
        var builder = new ODataConventionModelBuilder();
        builder.EntitySet<ApplyRestrictionModel>("ApplyRestrictionModels");
        var model = builder.GetEdmModel();

        var entityType = model.SchemaElements.OfType<IEdmEntityType>().Single(t => t.Name == nameof(ApplyRestrictionModel));
        var settings = new ModelBoundQuerySettings();
        settings.SelectConfigurations.Add(nameof(ApplyRestrictionModel.RestrictedName), SelectExpandType.Disabled);
        model.SetAnnotationValue(entityType, settings);

        return new ODataQueryContext(model, typeof(ApplyRestrictionModel), null);
    }

    private class ApplyRestrictionModel
    {
        public int Id { get; set; }
        public string AllowedName { get; set; }
        public string RestrictedName { get; set; }
    }

    private class ContextRoot
    {
        public int Id { get; set; }
        public string RestrictedValue { get; set; }
        public ContextSource RestrictedSource { get; set; }
        public ContextSource AllowedSource { get; set; }
        public IList<ContextSource> RestrictedSources { get; set; }
        public IList<ContextSource> AllowedSources { get; set; }
        public IList<RestrictedAggregateSource> RestrictedAggregateSources { get; set; }
        public IList<AllowedAggregateSource> AllowedAggregateSources { get; set; }
        public BaseResource RestrictedResource { get; set; }
        public BaseResource AllowedResource { get; set; }
        public IList<BaseResource> RestrictedResources { get; set; }
        public IList<BaseResource> AllowedResources { get; set; }
    }

    private class ContextSource
    {
        public int Id { get; set; }
        public string Value { get; set; }
        public IList<ContextSource> Children { get; set; }
    }

    private class RestrictedAggregateSource
    {
        public int Id { get; set; }
        public string Value { get; set; }
    }

    private class AllowedAggregateSource
    {
        public int Id { get; set; }
        public string Value { get; set; }
    }

    private class RestrictedFunctionResult
    {
        public int Id { get; set; }
        public string TypeValue { get; set; }
    }

    private class AllowedFunctionResult
    {
        public int Id { get; set; }
        public string PathValue { get; set; }
    }

    private class BaseResource
    {
        public int Id { get; set; }
    }

    private class DerivedResource : BaseResource
    {
        public string PathValue { get; set; }
        public string TypeValue { get; set; }
    }

    private sealed class TrackingApplyQueryValidator : ApplyQueryValidator
    {
        public int ValidateCallCount { get; private set; }

        public override void Validate(ApplyQueryOption applyQueryOption, ODataValidationSettings validationSettings)
        {
            ValidateCallCount++;
            base.Validate(applyQueryOption, validationSettings);
        }
    }

    private sealed class NoOpApplyQueryValidator : ApplyQueryValidator
    {
        public override void Validate(ApplyQueryOption applyQueryOption, ODataValidationSettings validationSettings)
        {
            // Intentionally does not call base: a derived validator can fully replace the behavior.
        }
    }

    #endregion
}
