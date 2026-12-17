//-----------------------------------------------------------------------------
// <copyright file="ApplyQueryValidationEdmModel.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System.Linq;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;

namespace Microsoft.AspNetCore.OData.E2E.Tests.ApplyQueryValidation;

/// <summary>
/// Builds the EDM model for the apply/compute query validation tests and marks
/// <see cref="ApplyValidationItem.NotSelectableName"/> as not selectable through the entity type's
/// model-bound query settings, mirroring how existing tests configure non-selectable properties.
/// </summary>
public static class ApplyQueryValidationEdmModel
{
    public static IEdmModel GetEdmModel()
    {
        var builder = new ODataConventionModelBuilder();
        builder.EntitySet<ApplyValidationItem>("ApplyValidationItems").HasManyBinding(item => item.Related, "ApplyValidationItems");
        builder.EntitySet<ApplyValidationItem>("RestrictedLimitItems");
        builder.EntitySet<ApplyValidationItem>("DepthValidationItems").HasManyBinding(item => item.Related, "DepthValidationItems");
        builder.EntitySet<ApplyValidationItem>("DepthTwoValidationItems").HasManyBinding(item => item.Related, "DepthTwoValidationItems");
        builder.EntitySet<ApplyValidationItem>("DepthValidationCollectionShapes").HasManyBinding(item => item.Related, "DepthValidationCollectionShapes");
        builder.EntitySet<ApplyValidationPathData>("ApplyValidationPathData");
        builder.EntityType<ApplyValidationDerivedItem>().DerivesFrom<ApplyValidationItem>();
        builder.EntityType<ApplyValidationItem>().Function("Evaluate").Returns<string>().Parameter<string>("value");
        builder.EntityType<ApplyValidationItem>().Function("Identity")
            .ReturnsFromEntitySet<ApplyValidationItem>("ApplyValidationItems");
        var model = builder.GetEdmModel();

        var entityType = model.SchemaElements.OfType<IEdmEntityType>().Single(t => t.Name == nameof(ApplyValidationItem));
        var settings = new Microsoft.OData.ModelBuilder.Config.ModelBoundQuerySettings();
        settings.SelectConfigurations.Add(nameof(ApplyValidationItem.NotSelectableName), SelectExpandType.Disabled);
        settings.FilterConfigurations.Add(nameof(ApplyValidationItem.PathRestrictedValue), false);
        model.SetAnnotationValue(entityType, settings);

        var restrictedPath = entityType.NavigationProperties()
            .Single(property => property.Name == nameof(ApplyValidationItem.RestrictedPath));
        var pathSettings = new Microsoft.OData.ModelBuilder.Config.ModelBoundQuerySettings();
        pathSettings.FilterConfigurations.Add(nameof(ApplyValidationPathData.Value), false);
        pathSettings.SelectConfigurations.Add(
            nameof(ApplyValidationPathData.Value),
            SelectExpandType.Disabled);
        model.SetAnnotationValue(restrictedPath, pathSettings);

        var pathRestrictedRelated = entityType.NavigationProperties()
            .Single(property => property.Name == nameof(ApplyValidationItem.PathRestrictedRelated));
        var collectionPathSettings = new Microsoft.OData.ModelBuilder.Config.ModelBoundQuerySettings();
        collectionPathSettings.FilterConfigurations.Add(nameof(ApplyValidationItem.Name), false);
        model.SetAnnotationValue(pathRestrictedRelated, collectionPathSettings);

        var pathFunctionSource = entityType.NavigationProperties()
            .Single(property => property.Name == nameof(ApplyValidationItem.PathFunctionSource));
        model.SetAnnotationValue(pathFunctionSource, collectionPathSettings);

        var derivedType = model.SchemaElements.OfType<IEdmEntityType>()
            .Single(type => type.Name == nameof(ApplyValidationDerivedItem));
        var derivedSettings = new Microsoft.OData.ModelBuilder.Config.ModelBoundQuerySettings();
        derivedSettings.FilterConfigurations.Add(nameof(ApplyValidationDerivedItem.DerivedRestricted), false);
        model.SetAnnotationValue(derivedType, derivedSettings);

        var restrictedResultPath = entityType.NavigationProperties()
            .Single(property => property.Name == nameof(ApplyValidationItem.RestrictedResultPath));
        var resultPathSettings = new Microsoft.OData.ModelBuilder.Config.ModelBoundQuerySettings();
        resultPathSettings.FilterConfigurations.Add(nameof(ApplyValidationItem.Name), false);
        model.SetAnnotationValue(restrictedResultPath, resultPathSettings);

        var restrictedLambda = entityType.NavigationProperties()
            .Single(property => property.Name == nameof(ApplyValidationItem.RestrictedLambda));
        model.SetAnnotationValue(restrictedLambda, resultPathSettings);

        return model;
    }
}
