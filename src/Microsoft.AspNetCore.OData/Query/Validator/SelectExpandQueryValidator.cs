//-----------------------------------------------------------------------------
// <copyright file="SelectExpandQueryValidator.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using System.Linq;
using Microsoft.AspNetCore.OData.Edm;
using Microsoft.OData;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Microsoft.OData.ModelBuilder.Config;
using Microsoft.OData.UriParser;
using Microsoft.OData.UriParser.Aggregation;

namespace Microsoft.AspNetCore.OData.Query.Validator;

/// <summary>
/// Represents a validator used to validate a <see cref="SelectExpandQueryOption" /> based on the <see cref="ODataValidationSettings"/>.
/// </summary>
public class SelectExpandQueryValidator : ISelectExpandQueryValidator
{
    /// <summary>
    /// Validates a <see cref="SelectExpandQueryOption" />.
    /// </summary>
    /// <param name="selectExpandQueryOption">The $select and $expand query.</param>
    /// <param name="validationSettings">The validation settings.</param>
    public virtual void Validate(SelectExpandQueryOption selectExpandQueryOption, ODataValidationSettings validationSettings)
    {
        if (selectExpandQueryOption == null)
        {
            throw Error.ArgumentNull(nameof(selectExpandQueryOption));
        }

        if (validationSettings == null)
        {
            throw Error.ArgumentNull(nameof(validationSettings));
        }

        // Resolve the effective projection item limit: the endpoint (ODataValidationSettings) value overrides the
        // global DefaultQueryConfigurations value, which overrides the built-in default. A non-positive value disables the check.
        int maxSelectExpandNodeCount = validationSettings.MaxSelectExpandNodeCount
            ?? selectExpandQueryOption.Context?.DefaultQueryConfigurations?.MaxSelectExpandNodeCount
            ?? ODataValidationSettings.DefaultMaxSelectExpandNodeCount;

        SelectExpandValidatorContext validatorContext = new SelectExpandValidatorContext
        {
            SelectExpand = selectExpandQueryOption,
            Context = selectExpandQueryOption.Context,
            ValidationSettings = validationSettings,
            Property = selectExpandQueryOption.Context.TargetProperty,
            StructuredType = selectExpandQueryOption.Context.TargetStructuredType,
            CurrentDepth = 0
        };

        // A single counter is shared across every level of the projection tree (SelectExpandValidatorContext.Clone
        // copies it by reference) so the whole $select/$expand tree is counted once. A non-positive limit disables the check.
        validatorContext.InitializeSelectExpandNodeCount(maxSelectExpandNodeCount);

        ValidateSelectExpand(selectExpandQueryOption.SelectExpandClause, validatorContext);

        if (validationSettings.MaxExpansionDepth > 0)
        {
            if (selectExpandQueryOption.LevelsMaxLiteralExpansionDepth < 0)
            {
                selectExpandQueryOption.LevelsMaxLiteralExpansionDepth = validationSettings.MaxExpansionDepth;
            }
            else if (selectExpandQueryOption.LevelsMaxLiteralExpansionDepth > validationSettings.MaxExpansionDepth)
            {
                throw new ODataException(Error.Format(
                    SRResources.InvalidExpansionDepthValue,
                    "LevelsMaxLiteralExpansionDepth",
                    "MaxExpansionDepth"));
            }

            ValidateDepth(selectExpandQueryOption.SelectExpandClause, validationSettings.MaxExpansionDepth);
        }
    }

    /// <summary>
    /// Attempts to validate the <see cref="SelectExpandQueryOption"/>.
    /// </summary>
    /// <param name="selectExpandQueryOption">The $select and $expand query.</param>
    /// <param name="validationSettings">The validation settings.</param>
    /// <param name="validationErrors">Contains a collection of validation errors encountered, or an empty collection if validation succeeds.</param>
    /// <returns><see langword="true"/> if the validation succeeded; otherwise, <see langword="false"/>.</returns>
    public virtual bool TryValidate(SelectExpandQueryOption selectExpandQueryOption, ODataValidationSettings validationSettings, out IEnumerable<string> validationErrors)
    {
        try
        {
            Validate(selectExpandQueryOption, validationSettings);
        }
        catch (Exception exception) when (QueryValidatorHelpers.IsValidationException(exception))
        {
            validationErrors = new[] { exception.Message };
            return false;
        }

        validationErrors = Array.Empty<string>();
        return true;
    }

    /// <summary>
    /// Validates all select and expand items in $select and $expand.
    /// For example, ~/Customers?$expand=Nav($expand=subNav;$select=Prop;$top=2)&amp;$select=Addresses($select=City;$top=1)
    /// </summary>
    /// <param name="selectExpandClause">The $select and $expand clause.</param>
    /// <param name="validatorContext">The validator context.</param>
    protected virtual void ValidateSelectExpand(SelectExpandClause selectExpandClause, SelectExpandValidatorContext validatorContext)
    {
        if (selectExpandClause == null)
        {
            return;
        }

        foreach (SelectItem selectItem in selectExpandClause.SelectedItems)
        {
            // $levels repeats this $expand node and its subtree once per level, so count and validate it through
            // a context weighted by that level count. Sibling items keep the unweighted context.
            long levels = GetProjectionLevels(selectItem, validatorContext);
            SelectExpandValidatorContext itemContext = validatorContext.WithProjectionWeightForLevels(levels);

            itemContext.IncrementSelectExpandNodeCount();

            if (selectItem is ExpandedNavigationSelectItem expandedSelectItem)
            {
                // $expand=Nav
                ValidateExpandedNavigationSelectItem(expandedSelectItem, itemContext);
            }
            else if (selectItem is ExpandedCountSelectItem expandedCountSelectItem)
            {
                // $expand=Nav/$count
                ValidateExpandedCountSelectItem(expandedCountSelectItem, itemContext);
            }
            else if (selectItem is PathSelectItem pathSelectItem)
            {
                // $select=Prop
                ValidatePathSelectItem(pathSelectItem, itemContext);
            }
            else if (selectItem is WildcardSelectItem wildCardSelectItem)
            {
                // $select=*
                ValidateWildcardSelectItem(wildCardSelectItem, itemContext);
            }
            else if (selectItem is NamespaceQualifiedWildcardSelectItem namespaceQualifiedWildcardSelectItem)
            {
                // $select=NS.*
                ValidateNamespaceQualifiedWildcardSelectItem(namespaceQualifiedWildcardSelectItem, itemContext);
            }
            else if (selectItem is ExpandedReferenceSelectItem referSelectItem) // Let ExpandedReferenceSelectItem be the last one.
            {
                // $expand=Nav/$ref
                ValidateExpandedReferenceSelectItem(referSelectItem, itemContext);
            }
        }
    }

    /// <summary>
    /// Returns the number of times $levels repeats this item (1 when it is not a $levels $expand). Only $expand is levels-expanded.
    /// $levels=max resolves to MaxExpansionDepth, and counted levels are capped at MaxExpansionDepth because the depth validator already rejects anything deeper.
    /// </summary>
    /// <param name="selectItem">The select item to evaluate.</param>
    /// <param name="validatorContext">The validator context.</param>
    /// <returns>The number of times $levels repeats this item.</returns>
    private static long GetProjectionLevels(SelectItem selectItem, SelectExpandValidatorContext validatorContext)
    {
        if (selectItem is ExpandedNavigationSelectItem expandItem && expandItem.LevelsOption != null)
        {
            int maxExpansionDepth = validatorContext.ValidationSettings.MaxExpansionDepth;
            long levels = expandItem.LevelsOption.IsMaxLevel ? maxExpansionDepth : expandItem.LevelsOption.Level;

            if (maxExpansionDepth > 0 && levels > maxExpansionDepth)
            {
                levels = maxExpansionDepth;
            }

            return levels > 1 ? levels : 1;
        }

        return 1;
    }

    /// <summary>
    /// Validates one $expand. For example, ~/Customers?$expand=Nav($expand=subNav;$select=Prop;$top=2)
    /// </summary>
    /// <param name="expandItem">One $expand clause.</param>
    /// <param name="validatorContext">The validator context.</param>
    /// <exception cref="ODataException">The thrown exception.</exception>
    protected virtual void ValidateExpandedNavigationSelectItem(ExpandedNavigationSelectItem expandItem, SelectExpandValidatorContext validatorContext)
    {
        if (expandItem == null)
        {
            return;
        }

        if (validatorContext.RemainingDepth != null && validatorContext.RemainingDepth <= 0)
        {
            throw new ODataException(
                Error.Format(SRResources.MaxExpandDepthExceeded, validatorContext.CurrentDepth, "MaxExpansionDepth"));
        }

        ODataValidationSettings validationSettings = validatorContext.ValidationSettings;
        int currentDepth = validatorContext.CurrentDepth;

        // if validationSettings.MaxExpansionDepth <= 0, It means to disable the maximum expansion depth check.
        // if currentDepth (starting 0) is bigger than max depth, throw exception.
        if (validationSettings.MaxExpansionDepth > 0 && currentDepth > validationSettings.MaxExpansionDepth)
        {
            throw new ODataException(Error.Format(SRResources.MaxExpandDepthExceeded, validationSettings.MaxExpansionDepth, "MaxExpansionDepth"));
        }

        // $expand=a/b/NS.C/NavProp
        NavigationPropertySegment navigationSegment = (NavigationPropertySegment)expandItem.PathToNavigationProperty.LastSegment;
        IEdmNavigationProperty property = navigationSegment.NavigationProperty;

        IEdmModel edmModel = validatorContext.Context.Model;
        // Check the "old" NotExpandable configuration on the property. Could be remove later.
        if (EdmHelpers.IsNotExpandable(property, edmModel))
        {
            throw new ODataException(Error.Format(SRResources.NotExpandablePropertyUsedInExpand, property.Name));
        }

        int? remainDepth = validatorContext.RemainingDepth;
        // Check the "new" model query configuation on the type and property.
        // The following logic looks weird (I copied from existing codes with small changes).
        // TODO: We should combine them (old/new) together and figure out a whole solution for the query configuration on the model.
        bool isExpandable;
        ExpandConfiguration expandConfiguration;
        isExpandable = EdmHelpers.IsExpandable(property.Name, validatorContext.Property, validatorContext.StructuredType, edmModel, out expandConfiguration);
        if (isExpandable)
        {
            int maxDepth = expandConfiguration.MaxDepth;
            if (maxDepth > 0 && (validatorContext.RemainingDepth == null || maxDepth < validatorContext.RemainingDepth))
            {
                remainDepth = maxDepth;
            }
        }
        else if (!isExpandable)
        {
            if (!validatorContext.Context.DefaultQueryConfigurations.EnableExpand ||
                (expandConfiguration != null && expandConfiguration.ExpandType == SelectExpandType.Disabled))
            {
                throw new ODataException(Error.Format(SRResources.NotExpandablePropertyUsedInExpand, property.Name));
            }
        }

        // Move to next level within $expand. First, let's update the applied property and related structured type.
        SelectExpandValidatorContext subValidatorContext = validatorContext.Clone();
        subValidatorContext.Property = property;
        subValidatorContext.StructuredType = property.ToEntityType();
        subValidatorContext.CurrentDepth = validatorContext.CurrentDepth + 1;
        subValidatorContext.RemainingDepth = remainDepth != null ? remainDepth - 1 : null;

        // Validate the nested $select and $expand within $expand
        ValidateSelectExpand(expandItem.SelectAndExpand, subValidatorContext);

        // Validate the nested $filter within $expand
        ValidateNestedFilter(expandItem.FilterOption, subValidatorContext);

        // Validate the nested $orderby within $expand
        ValidateNestedOrderby(expandItem.OrderByOption, subValidatorContext);

        // Validate the nested $top within $expand
        ValidateNestedTop(expandItem.TopOption, subValidatorContext);

        // Validate the nested $skip within $expand
        ValidateNestedSkip(expandItem.SkipOption, subValidatorContext);

        // Validate the nested $count within $expand
        ValidateNestedCount(expandItem.CountOption, subValidatorContext);

        // Validate the nested $search within $expand
        ValidateNestedSearch(expandItem.SearchOption, subValidatorContext);

        // Validate the nested $levels within $expand
        ValidateNestedLevels(expandItem.LevelsOption, subValidatorContext);

        // Validate the nested $compute within $expand
        ValidateNestedCompute(expandItem.ComputeOption, subValidatorContext);

        // Validate the nested $apply within $expand
        ValidateNestedApply(expandItem.ApplyOption, subValidatorContext);
    }

    /// <summary>
    /// Validates one expand count. For example, ~/Customers?$expand=Nav/$count
    /// </summary>
    /// <param name="expandCountItem">The expand count item.</param>
    /// <param name="validatorContext">The validator context.</param>
    protected virtual void ValidateExpandedCountSelectItem(ExpandedCountSelectItem expandCountItem, SelectExpandValidatorContext validatorContext)
    {
        ValidateExpandedReferenceOptions(expandCountItem, validatorContext);
    }

    /// <summary>
    /// Validates one expand reference. For example, ~/Customers?$expand=Nav/$ref
    /// </summary>
    /// <param name="expandReferItem">The expand reference item.</param>
    /// <param name="validatorContext">The validator context.</param>
    protected virtual void ValidateExpandedReferenceSelectItem(ExpandedReferenceSelectItem expandReferItem, SelectExpandValidatorContext validatorContext)
    {
        if (expandReferItem == null)
        {
            return;
        }

        ValidateExpandedReferenceOptions(expandReferItem, validatorContext);
    }

    private void ValidateExpandedReferenceOptions(ExpandedReferenceSelectItem expandReferItem, SelectExpandValidatorContext validatorContext)
    {
        if (expandReferItem == null)
        {
            return;
        }

        ValidateExpandedExpressionDepth(expandReferItem, validatorContext);
        SelectExpandValidatorContext referenceContext = validatorContext.Clone();
        if (expandReferItem.PathToNavigationProperty.LastSegment is NavigationPropertySegment navigationSegment)
        {
            referenceContext.Property = navigationSegment.NavigationProperty;
            referenceContext.StructuredType = navigationSegment.NavigationProperty.ToEntityType();
            if (expandReferItem is ExpandedCountSelectItem)
            {
                ValidateExpandedCountability(navigationSegment.NavigationProperty, referenceContext);
            }
            ValidateExpandedNavigationProperty(navigationSegment.NavigationProperty, validatorContext);
        }

        if (expandReferItem.FilterOption == null &&
            expandReferItem.OrderByOption == null &&
            expandReferItem.ComputeOption == null &&
            expandReferItem.ApplyOption == null)
        {
            return;
        }

        ODataQueryContext queryContext = CreateNestedQueryContext(referenceContext);
        QueryNodeRestrictionValidator.ValidatePropertyRestrictions(
            expandReferItem.FilterOption?.Expression, queryContext, checkFilterable: true, checkSelectable: false);

        for (OrderByClause orderBy = expandReferItem.OrderByOption; orderBy != null; orderBy = orderBy.ThenBy)
        {
            QueryNodeRestrictionValidator.ValidatePropertyRestrictions(
                orderBy.Expression, queryContext, checkFilterable: false, checkSelectable: false, checkSortable: true);
        }

        ValidateComputePropertyRestrictions(expandReferItem.ComputeOption, queryContext);
        ValidateNestedApply(expandReferItem.ApplyOption, referenceContext);
    }

    private static void ValidateExpandedExpressionDepth(ExpandedReferenceSelectItem expandItem, SelectExpandValidatorContext validatorContext)
    {
        if (expandItem != null)
        {
            // $ref and $count use their own validation methods, so check their expression options here.
            QueryValidatorHelpers.ValidateAnyAllExpressionDepth(expandItem.FilterOption?.Expression, validatorContext.ValidationSettings);
            QueryValidatorHelpers.ValidateAnyAllExpressionDepth(expandItem.OrderByOption, validatorContext.ValidationSettings);
            QueryValidatorHelpers.ValidateAnyAllExpressionDepth(expandItem.ComputeOption, validatorContext.ValidationSettings);
        }
    }

    private void ValidateExpandedNavigationProperty(
        IEdmNavigationProperty property,
        SelectExpandValidatorContext validatorContext)
    {
        IEdmModel edmModel = validatorContext.Context.Model;
        if (EdmHelpers.IsNotExpandable(property, edmModel))
        {
            throw new ODataException(Error.Format(SRResources.NotExpandablePropertyUsedInExpand, property.Name));
        }

        ExpandConfiguration expandConfiguration;
        if (!EdmHelpers.IsExpandable(
            property.Name,
            validatorContext.Property,
            validatorContext.StructuredType,
            edmModel,
            out expandConfiguration) &&
            (!validatorContext.Context.DefaultQueryConfigurations.EnableExpand ||
             (expandConfiguration != null &&
              expandConfiguration.ExpandType == SelectExpandType.Disabled)))
        {
            throw new ODataException(Error.Format(SRResources.NotExpandablePropertyUsedInExpand, property.Name));
        }
    }

    private static void ValidateExpandedCountability(
        IEdmNavigationProperty property,
        SelectExpandValidatorContext validatorContext)
    {
        if (EdmHelpers.IsNotCountable(
            property,
            property.ToEntityType(),
            validatorContext.Context.Model,
            enableCount: true))
        {
            throw new ODataException(Error.Format(
                SRResources.NotCountablePropertyUsedForCount,
                property.Name));
        }
    }

    /// <summary>
    /// Validates $select. For example, ~/Customers?$select=Prop($select=SubProp;$top=2)
    /// </summary>
    /// <param name="pathSelectItem">The $select item.</param>
    /// <param name="validatorContext">The validator context.</param>
    /// <exception cref="ODataException">The thrown exception.</exception>
    protected virtual void ValidatePathSelectItem(PathSelectItem pathSelectItem, SelectExpandValidatorContext validatorContext)
    {
        if (pathSelectItem == null)
        {
            return;
        }

        IEdmModel edmModel = validatorContext.Context.Model;
        bool enableSelect = validatorContext.Context.DefaultQueryConfigurations.EnableSelect;
        ODataPathSegment segment = pathSelectItem.SelectedPath.LastSegment;

        IEdmProperty property = validatorContext.Property;
        IEdmStructuredType structuredType = validatorContext.StructuredType;

        if (segment is NavigationPropertySegment navigationPropertySegment)
        {
            IEdmNavigationProperty navProperty = navigationPropertySegment.NavigationProperty;
            if (EdmHelpers.IsNotNavigable(navProperty, edmModel))
            {
                throw new ODataException(Error.Format(SRResources.NotNavigablePropertyUsedInNavigation, navProperty.Name));
            }

            property = navProperty;
            structuredType = navProperty.ToEntityType();
        }
        else if (segment is PropertySegment propertySegment)
        {
            if (EdmHelpers.IsNotSelectable(propertySegment.Property, property, structuredType, edmModel, enableSelect))
            {
                throw new ODataException(Error.Format(SRResources.NotSelectablePropertyUsedInSelect, propertySegment.Property.Name));
            }

            property = propertySegment.Property;
            structuredType = propertySegment.Property.Type.ToStructuredType();
        }
        else
        {
            return;
        }

        // Move to next level within $select. Let's update the applied property and related structured type.
        SelectExpandValidatorContext subValidatorContext = validatorContext.Clone();
        subValidatorContext.Property = property;
        subValidatorContext.StructuredType = structuredType;
        subValidatorContext.CurrentDepth = validatorContext.CurrentDepth + 1;

        // Validate the nested $select within $select
        ValidateSelectExpand(pathSelectItem.SelectAndExpand, subValidatorContext);

        // Validate the nested $filter within $select
        ValidateNestedFilter(pathSelectItem.FilterOption, subValidatorContext);

        // Validate the nested $orderby within $select
        ValidateNestedOrderby(pathSelectItem.OrderByOption, subValidatorContext);

        // Validate the nested $top within $select
        ValidateNestedTop(pathSelectItem.TopOption, subValidatorContext);

        // Validate the nested $skip within $select
        ValidateNestedSkip(pathSelectItem.SkipOption, subValidatorContext);

        // Validate the nested $count within $select
        ValidateNestedCount(pathSelectItem.CountOption, subValidatorContext);

        // Validate the nested $search within $select
        ValidateNestedSearch(pathSelectItem.SearchOption, subValidatorContext);

        // Validate the nested $compute within $select
        ValidateNestedCompute(pathSelectItem.ComputeOption, subValidatorContext);
    }

    /// <summary>
    /// Validates $select wildcard. For example, ~/Customers?$select=*
    /// </summary>
    /// <param name="wildCardSelectItem">The wildcard select item.</param>
    /// <param name="validatorContext">The validator context.</param>
    /// <exception cref="ODataException">The thrown exception.</exception>
    protected virtual void ValidateWildcardSelectItem(WildcardSelectItem wildCardSelectItem, SelectExpandValidatorContext validatorContext)
    {
        if (wildCardSelectItem == null)
        {
            return;
        }

        IEdmStructuredType structuredType = validatorContext.StructuredType;
        IEdmModel edmModel = validatorContext.Context.Model;
        IEdmProperty pathProperty = validatorContext.Property;

        foreach (var property in structuredType.StructuralProperties())
        {
            if (EdmHelpers.IsNotSelectable(property, pathProperty, structuredType, edmModel,
                validatorContext.Context.DefaultQueryConfigurations.EnableSelect))
            {
                throw new ODataException(Error.Format(SRResources.NotSelectablePropertyUsedInSelect, property.Name));
            }
        }
    }

    /// <summary>
    /// Validates $select namespace wildcard. For example, ~/Customers?$select=NS.*
    /// </summary>
    /// <param name="namespaceQualifiedWildcardSelectItem">The namespace wildcard select item.</param>
    /// <param name="validatorContext">The validator context.</param>
    /// <exception cref="ODataException">The thrown exception.</exception>
    protected virtual void ValidateNamespaceQualifiedWildcardSelectItem(
        NamespaceQualifiedWildcardSelectItem namespaceQualifiedWildcardSelectItem,
        SelectExpandValidatorContext validatorContext)
    {
        // So far, No default validation logic here.
    }

    /// <summary>
    /// Validates $filter within $select or $expand
    /// </summary>
    /// <param name="filterClause">The nested $filter clause.</param>
    /// <param name="validatorContext">The validator context.</param>
    protected virtual void ValidateNestedFilter(FilterClause filterClause, SelectExpandValidatorContext validatorContext)
    {
        if (filterClause == null)
        {
            return;
        }

        // It seems the query validator interface should take the AST as input, but now we have the XXXQueryOption.
        // Here's the workaround, we should change it later.
        IFilterQueryValidator filterValidator = validatorContext.Context.GetFilterQueryValidator();

        ODataQueryContext queryContext = new ODataQueryContext
        {
            Request = validatorContext.Context.Request,
            RequestContainer = validatorContext.Context.RequestContainer,
            Model = validatorContext.Context.Model,
            TargetProperty = validatorContext.Property,
            TargetStructuredType = validatorContext.StructuredType
        };

        FilterQueryOption filterQueryOption = new FilterQueryOption(queryContext, filterClause);

        filterValidator.Validate(filterQueryOption, validatorContext.ValidationSettings);
    }

    /// <summary>
    /// Validates $orderby within $select or $expand
    /// </summary>
    /// <param name="orderByClause">The nested $orderby clause.</param>
    /// <param name="validatorContext">The validator context.</param>
    protected virtual void ValidateNestedOrderby(OrderByClause orderByClause, SelectExpandValidatorContext validatorContext)
    {
        if (orderByClause != null)
        {
            // Include ThenBy entries in the depth check before applying the existing model checks.
            QueryValidatorHelpers.ValidateAnyAllExpressionDepth(orderByClause, validatorContext.ValidationSettings);
            // TODO: OrderByModelLimitationsValidator is used already. but we should use IOrderbyQueryValidator to validate.
            // Should change it later.
            OrderByModelLimitationsValidator orderByQueryValidator =
               new OrderByModelLimitationsValidator(validatorContext.Context, validatorContext.Context.DefaultQueryConfigurations.EnableOrderBy);

            orderByQueryValidator.TryValidate(validatorContext.Property, validatorContext.StructuredType, orderByClause, false);
        }
    }

    /// <summary>
    /// Validates $top within $select or $expand
    /// </summary>
    /// <param name="topOption">The nested $top clause.</param>
    /// <param name="validatorContext">The validator context.</param>
    protected virtual void ValidateNestedTop(long? topOption, SelectExpandValidatorContext validatorContext)
    {
        if (topOption != null)
        {
            Contract.Assert(topOption.Value <= Int32.MaxValue);

            IEdmModel edmModel = validatorContext.Context.Model;
            IEdmProperty property = validatorContext.Property;
            IEdmStructuredType structuredType = validatorContext.StructuredType;
            DefaultQueryConfigurations configs = validatorContext.Context.DefaultQueryConfigurations;

            int maxTop;
            if (EdmHelpers.IsTopLimitExceeded(property, structuredType, edmModel, (int)topOption.Value, configs, out maxTop))
            {
                throw new ODataException(Error.Format(SRResources.SkipTopLimitExceeded, maxTop, AllowedQueryOptions.Top, topOption.Value));
            }
        }
    }

    /// <summary>
    /// Validates $skip within $select or $expand
    /// </summary>
    /// <param name="skipOption">The nested $skip clause.</param>
    /// <param name="validatorContext">The validator context.</param>
    protected virtual void ValidateNestedSkip(long? skipOption, SelectExpandValidatorContext validatorContext)
    {
        // Nothing here.
    }

    /// <summary>
    /// Validates $count within $select or $expand
    /// </summary>
    /// <param name="countOption">The nested $count clause.</param>
    /// <param name="validatorContext">The validator context.</param>
    protected virtual void ValidateNestedCount(bool? countOption, SelectExpandValidatorContext validatorContext)
    {
        if (countOption != null && countOption.Value)
        {
            IEdmModel edmModel = validatorContext.Context.Model;
            IEdmProperty property = validatorContext.Property;
            IEdmStructuredType structuredType = validatorContext.StructuredType;
            DefaultQueryConfigurations configs = validatorContext.Context.DefaultQueryConfigurations;

            if (EdmHelpers.IsNotCountable(property, structuredType, edmModel, configs.EnableCount))
            {
                throw new ODataException(Error.Format(SRResources.NotCountablePropertyUsedForCount, property.Name));
            }
        }
    }

    /// <summary>
    /// Validates $levels within $expand
    /// </summary>
    /// <param name="levelsClause">The nested $levels clause.</param>
    /// <param name="validatorContext">The validator context.</param>
    protected virtual void ValidateNestedLevels(LevelsClause levelsClause, SelectExpandValidatorContext validatorContext)
    {
        if (levelsClause == null)
        {
            return;
        }

        IEdmModel edmModel = validatorContext.Context.Model;
        int depth = validatorContext.ValidationSettings.MaxExpansionDepth;
        IEdmProperty property = validatorContext.Property;
        //Contract.Assert(property != null); // $levels only on navigation property ?
        int currentDepth = validatorContext.CurrentDepth;

        ExpandConfiguration expandConfiguration;
        bool isExpandable = EdmHelpers.IsExpandable(property.Name, property, validatorContext.StructuredType, edmModel, out expandConfiguration);
        if (isExpandable)
        {
            int maxDepth = expandConfiguration.MaxDepth;
            if (maxDepth > 0 && maxDepth < depth)
            {
                depth = maxDepth;
            }

            if ((depth == 0 && levelsClause.IsMaxLevel) || (depth < levelsClause.Level))
            {
                throw new ODataException(Error.Format(SRResources.MaxExpandDepthExceeded, currentDepth + depth, "MaxExpansionDepth"));
            }
        }
        else
        {
            if (!validatorContext.Context.DefaultQueryConfigurations.EnableExpand ||
                (expandConfiguration != null && expandConfiguration.ExpandType == SelectExpandType.Disabled))
            {
                throw new ODataException(Error.Format(SRResources.NotExpandablePropertyUsedInExpand, property.Name));
            }
        }
    }

    /// <summary>
    /// Validates $search within $select or $expand
    /// </summary>
    /// <param name="searchClause">The nested $search clause.</param>
    /// <param name="validatorContext">The validator context.</param>
    protected virtual void ValidateNestedSearch(SearchClause searchClause, SelectExpandValidatorContext validatorContext)
    {
        // Add logics here to verify nested $search. So far, No default validation logic here.
    }

    /// <summary>
    /// Validates $compute within $expand
    /// </summary>
    /// <param name="computeClause">The nested $compute clause.</param>
    /// <param name="validatorContext">The validator context.</param>
    protected virtual void ValidateNestedCompute(ComputeClause computeClause, SelectExpandValidatorContext validatorContext)
    {
        if (computeClause == null)
        {
            return;
        }

        // Nested compute must check lambda depth even though it does not use the top-level compute validator.
        QueryValidatorHelpers.ValidateAnyAllExpressionDepth(computeClause, validatorContext.ValidationSettings);
        ValidateComputePropertyRestrictions(computeClause, CreateNestedQueryContext(validatorContext));
    }

    private static void ValidateComputePropertyRestrictions(ComputeClause computeClause, ODataQueryContext queryContext)
    {
        if (computeClause == null)
        {
            return;
        }

        foreach (ComputeExpression computeExpression in computeClause.ComputedItems)
        {
            QueryNodeRestrictionValidator.ValidatePropertyRestrictions(computeExpression.Expression, queryContext);
        }
    }

    private static ODataQueryContext CreateNestedQueryContext(SelectExpandValidatorContext validatorContext)
    {
        return new ODataQueryContext
        {
            Request = validatorContext.Context.Request,
            RequestContainer = validatorContext.Context.RequestContainer,
            Model = validatorContext.Context.Model,
            TargetProperty = validatorContext.Property,
            TargetStructuredType = validatorContext.StructuredType
        };
    }

    /// <summary>
    /// Validates $apply within $expand
    /// </summary>
    /// <param name="applyClause">The nested $apply clause.</param>
    /// <param name="validatorContext">The validator context.</param>
    protected virtual void ValidateNestedApply(ApplyClause applyClause, SelectExpandValidatorContext validatorContext)
    {
        if (applyClause == null)
        {
            return;
        }

        ODataQueryContext queryContext = CreateNestedQueryContext(validatorContext);
        QueryNodeRestrictionValidator.ValidatePropertyRestrictions(
            applyClause,
            queryContext,
            validatorContext.ValidationSettings);
    }

    private static void ValidateDepth(SelectExpandClause selectExpand, int maxDepth)
    {
        // do a DFS to see if there is any node that is too deep.
        Stack<Tuple<int, SelectExpandClause>> nodesToVisit = new Stack<Tuple<int, SelectExpandClause>>();
        nodesToVisit.Push(Tuple.Create(0, selectExpand));
        while (nodesToVisit.Count > 0)
        {
            Tuple<int, SelectExpandClause> tuple = nodesToVisit.Pop();
            int currentDepth = tuple.Item1;
            SelectExpandClause currentNode = tuple.Item2;

            ExpandedNavigationSelectItem[] expandItems = currentNode.SelectedItems.OfType<ExpandedNavigationSelectItem>().ToArray();

            if (expandItems.Length > 0 &&
                ((currentDepth == maxDepth &&
                expandItems.Any(expandItem =>
                    expandItem.LevelsOption == null ||
                    expandItem.LevelsOption.IsMaxLevel ||
                    expandItem.LevelsOption.Level != 0)) ||
                expandItems.Any(expandItem =>
                    expandItem.LevelsOption != null &&
                    !expandItem.LevelsOption.IsMaxLevel &&
                    (expandItem.LevelsOption.Level > Int32.MaxValue ||
                    expandItem.LevelsOption.Level + currentDepth > maxDepth))))
            {
                throw new ODataException(
                    Error.Format(SRResources.MaxExpandDepthExceeded, maxDepth, "MaxExpansionDepth"));
            }

            foreach (ExpandedNavigationSelectItem expandItem in expandItems)
            {
                int depth = currentDepth + 1;

                if (expandItem.LevelsOption != null && !expandItem.LevelsOption.IsMaxLevel)
                {
                    // Add the value of $levels for next depth.
                    depth = depth + (int)expandItem.LevelsOption.Level - 1;
                }

                nodesToVisit.Push(Tuple.Create(depth, expandItem.SelectAndExpand));
            }
        }
    }
}
