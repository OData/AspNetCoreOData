//-----------------------------------------------------------------------------
// <copyright file="ValidationTestHelper.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.TestCommon;
using Microsoft.AspNetCore.OData.Tests.Models;
using Microsoft.AspNetCore.OData.Tests.Query.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Microsoft.OData.ModelBuilder.Config;
using System;
using System.Linq;

namespace Microsoft.AspNetCore.OData.Tests.Query.Validator;

internal static class ValidationTestHelper
{
    internal static ODataQueryContext CreateCustomerContext()
    {
        return CreateCustomerContext(true);
    }

    internal static ODataQueryContext CreateCustomerContext(bool setRequestContainer)
    {
        ODataQueryContext context = new ODataQueryContext(GetCustomersModel(), typeof(QueryCompositionCustomer), null);
        if (setRequestContainer)
        {
            context.RequestContainer = new MockServiceProvider();
        }

        context.DefaultQueryConfigurations.EnableOrderBy = true;
        context.DefaultQueryConfigurations.MaxTop = null;
        return context;
    }

    internal static ODataQueryContext CreateCustomerContext(Action<IServiceCollection> setupAction, Action<DefaultQueryConfigurations> config = null)
    {
        ODataQueryContext context = new ODataQueryContext(GetCustomersModel(), typeof(QueryCompositionCustomer), null);
        context.RequestContainer = new MockServiceProvider(setupAction);

        config?.Invoke(context.DefaultQueryConfigurations);
        return context;
    }

    internal static ODataQueryContext CreateProductContext()
    {
        return new ODataQueryContext(GetProductsModel(), typeof(Product));
    }

    internal static ODataQueryContext CreateDerivedProductsContext()
    {
        ODataQueryContext context = new ODataQueryContext(GetDerivedProductsModel(), typeof(Product), null);
        context.RequestContainer = new MockServiceProvider();
        context.DefaultQueryConfigurations.EnableFilter = true;
        return context;
    }

    internal static ODataQueryContext CreatePathScopedRestrictionContext(bool restrictFilter, bool restrictSelect)
    {
        var builder = new ODataConventionModelBuilder();
        builder.EntitySet<PathScopedRestrictionRoot>("PathScopedRestrictionRoots");
        builder.EntitySet<PathScopedRestrictionTarget>("PathScopedRestrictionTargets");
        IEdmModel model = builder.GetEdmModel();

        IEdmEntityType rootType = model.SchemaElements.OfType<IEdmEntityType>()
            .Single(type => type.Name == nameof(PathScopedRestrictionRoot));
        IEdmNavigationProperty restrictedPath = rootType.NavigationProperties()
            .Single(property => property.Name == nameof(PathScopedRestrictionRoot.Restricted));
        var navigationSettings = new ModelBoundQuerySettings();
        if (restrictFilter)
        {
            navigationSettings.FilterConfigurations.Add(nameof(PathScopedRestrictionTarget.Value), false);
        }

        if (restrictSelect)
        {
            navigationSettings.SelectConfigurations.Add(
                nameof(PathScopedRestrictionTarget.Value),
                SelectExpandType.Disabled);
        }

        model.SetAnnotationValue(restrictedPath, navigationSettings);

        IEdmProperty detailsPath = rootType.FindProperty(nameof(PathScopedRestrictionRoot.Details));
        var complexSettings = new ModelBoundQuerySettings();
        complexSettings.FilterConfigurations.Add(nameof(PathScopedRestrictionComplex.Value), false);
        model.SetAnnotationValue(detailsPath, complexSettings);

        var context = new ODataQueryContext(model, typeof(PathScopedRestrictionRoot), null);
        context.DefaultQueryConfigurations.EnableFilter = true;
        context.DefaultQueryConfigurations.EnableSelect = true;
        return context;
    }

    private static IEdmModel GetCustomersModel()
    {
        ODataConventionModelBuilder builder = new ODataConventionModelBuilder();
        builder.EntitySet<QueryCompositionCustomer>("Customer");
        builder.EntityType<QueryCompositionCustomerBase>();
        return builder.GetEdmModel();
    }

    private static IEdmModel GetProductsModel()
    {
        var builder = GetProductsBuilder();
        return builder.GetEdmModel();
    }

    private static IEdmModel GetDerivedProductsModel()
    {
        var builder = GetProductsBuilder();
        builder.EntitySet<Product>("Product");
        builder.EntityType<DerivedProduct>().DerivesFrom<Product>();
        builder.EntityType<DerivedCategory>().DerivesFrom<Category>();
        return builder.GetEdmModel();
    }

    private static ODataConventionModelBuilder GetProductsBuilder()
    {
        ODataConventionModelBuilder builder = new ODataConventionModelBuilder();
        builder.EntitySet<Product>("Product");
        return builder;
    }

    private class PathScopedRestrictionRoot
    {
        public int Id { get; set; }
        public PathScopedRestrictionTarget Restricted { get; set; }
        public PathScopedRestrictionTarget Allowed { get; set; }
        public PathScopedRestrictionComplex Details { get; set; }
        public PathScopedRestrictionComplex OtherDetails { get; set; }
    }

    private class PathScopedRestrictionTarget
    {
        public int Id { get; set; }
        public string Value { get; set; }
        public string Other { get; set; }
    }

    private class PathScopedRestrictionComplex
    {
        public string Value { get; set; }
        public string Other { get; set; }
    }
}
