//-----------------------------------------------------------------------------
// <copyright file="QueryNodeRestrictionValidator.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using Microsoft.AspNetCore.OData.Edm;
using Microsoft.OData;
using Microsoft.OData.Edm;
using Microsoft.OData.UriParser;
using Microsoft.OData.UriParser.Aggregation;
using System.Collections.Generic;

namespace Microsoft.AspNetCore.OData.Query.Validator;

/// <summary>
/// Walks the query nodes referenced by <c>$apply</c> (groupby/aggregate/compute) and top-level
/// <c>$compute</c> expressions and rejects any property that the model marks as not filterable or
/// configures as not selectable, so those properties are enforced consistently with how they are
/// enforced for <c>$filter</c> and <c>$select</c>. The same walk also enforces the operator and
/// function allow-lists and the node-count limit from <see cref="ODataValidationSettings"/>, so those
/// limits apply to the groupby/aggregate/compute/$compute expressions exactly as they do to <c>$filter</c>.
/// </summary>
internal static class QueryNodeRestrictionValidator
{
    /// <summary>
    /// Validates a single <see cref="QueryNode"/> and its descendants.
    /// </summary>
    /// <param name="node">The query node to validate. A <c>null</c> node is a no-op.</param>
    /// <param name="context">The query context used to resolve the model and query configurations.</param>
    /// <param name="validationSettings">
    /// The validation settings whose operator/function allow-lists and node-count/depth limits are enforced.
    /// </param>
    internal static void Validate(QueryNode node, ODataQueryContext context, ODataValidationSettings validationSettings)
    {
        ValidateAndGetPathContext(
            node,
            context,
            validationSettings,
            new PathContext(context.TargetProperty, context.TargetStructuredType));
    }

    internal static PathContext ValidateAndGetPathContext(
        QueryNode node,
        ODataQueryContext context,
        ODataValidationSettings validationSettings,
        PathContext pathContext)
    {
        // A FilterValidatorContext carries the same node-count / function-call-depth / lambda-depth
        // bookkeeping used by $filter, so the compute/aggregate/groupby walk enforces MaxNodeCount,
        // MaxFunctionCallDepth and MaxAnyAllExpressionDepth identically.
        FilterValidatorContext validatorContext = new FilterValidatorContext
        {
            Context = context,
            ValidationSettings = validationSettings,
            Property = context.TargetProperty,
            StructuredType = context.TargetStructuredType,
            CurrentDepth = 0
        };

        return Validate(node, validatorContext, pathContext, rangeVariablePaths: null);
    }

    /// <summary>
    /// Validates only model property restrictions in an already-parsed nested <see cref="ApplyClause"/>.
    /// </summary>
    /// <param name="applyClause">The nested apply clause to validate.</param>
    /// <param name="context">The nested query context.</param>
    /// <param name="validationSettings">The settings whose existing nested-expression depth policy is preserved.</param>
    internal static void ValidatePropertyRestrictions(
        ApplyClause applyClause,
        ODataQueryContext context,
        ODataValidationSettings validationSettings)
    {
        if (applyClause == null)
        {
            return;
        }

        RestrictionValidationContext validationContext = new RestrictionValidationContext(
            context,
            checkFilterable: true,
            checkSelectable: true,
            checkSortable: false);
            PathContext pathContext = new PathContext(context.TargetProperty, context.TargetStructuredType);

        foreach (TransformationNode transformation in applyClause.Transformations)
        {
            ValidatePropertyRestrictions(
                transformation,
                validationContext,
                validationSettings,
                pathContext);
        }
    }

    private static void ValidatePropertyRestrictions(
        TransformationNode transformation,
        RestrictionValidationContext validationContext,
        ODataValidationSettings validationSettings,
        PathContext pathContext)
    {
        switch (transformation?.Kind)
        {
            case TransformationNodeKind.Filter:
                FilterTransformationNode filterTransformation = (FilterTransformationNode)transformation;
                QueryValidatorHelpers.ValidateAnyAllExpressionDepth(
                    filterTransformation.FilterClause.Expression,
                    validationSettings);
                RestrictionValidationContext filterValidationContext = new RestrictionValidationContext(
                    validationContext.Context,
                    checkFilterable: true,
                    checkSelectable: false,
                    checkSortable: false);
                ValidatePropertyRestrictions(
                    filterTransformation.FilterClause.Expression,
                    filterValidationContext,
                    pathContext,
                    rangeVariablePaths: null);
                break;

            case TransformationNodeKind.GroupBy:
                GroupByTransformationNode groupByTransformation = (GroupByTransformationNode)transformation;
                foreach (GroupByPropertyNode groupingProperty in groupByTransformation.GroupingProperties)
                {
                    ValidatePropertyRestrictions(
                        groupingProperty,
                        validationContext,
                        validationSettings,
                        pathContext);
                }

                ValidatePropertyRestrictions(
                    groupByTransformation.ChildTransformations,
                    validationContext,
                    validationSettings,
                    pathContext);
                break;

            case TransformationNodeKind.Aggregate:
                AggregateTransformationNode aggregateTransformation = (AggregateTransformationNode)transformation;
                foreach (AggregateExpressionBase expression in aggregateTransformation.AggregateExpressions)
                {
                    ValidatePropertyRestrictions(
                        expression,
                        validationContext,
                        validationSettings,
                        pathContext);
                }

                break;

            case TransformationNodeKind.Compute:
                ComputeTransformationNode computeTransformation = (ComputeTransformationNode)transformation;
                foreach (ComputeExpression expression in computeTransformation.Expressions)
                {
                    QueryValidatorHelpers.ValidateAnyAllExpressionDepth(
                        expression.Expression,
                        validationSettings);
                    ValidatePropertyRestrictions(
                        expression.Expression,
                        validationContext,
                        pathContext,
                        rangeVariablePaths: null);
                }

                break;
        }
    }

    private static void ValidatePropertyRestrictions(
        GroupByPropertyNode groupingProperty,
        RestrictionValidationContext validationContext,
        ODataValidationSettings validationSettings,
        PathContext pathContext)
    {
        if (groupingProperty == null)
        {
            return;
        }

        if (groupingProperty.Expression != null)
        {
            QueryValidatorHelpers.ValidateAnyAllExpressionDepth(
                groupingProperty.Expression,
                validationSettings);
            ValidatePropertyRestrictions(
                groupingProperty.Expression,
                validationContext,
                pathContext,
                rangeVariablePaths: null);
        }

        if (groupingProperty.ChildTransformations == null)
        {
            return;
        }

        foreach (GroupByPropertyNode child in groupingProperty.ChildTransformations)
        {
            ValidatePropertyRestrictions(
                child,
                validationContext,
                validationSettings,
                pathContext);
        }
    }

    private static void ValidatePropertyRestrictions(
        AggregateExpressionBase aggregateExpression,
        RestrictionValidationContext validationContext,
        ODataValidationSettings validationSettings,
        PathContext pathContext)
    {
        if (aggregateExpression is AggregateExpression expression)
        {
            QueryValidatorHelpers.ValidateAnyAllExpressionDepth(
                expression.Expression,
                validationSettings);
            ValidatePropertyRestrictions(
                expression.Expression,
                validationContext,
                pathContext,
                rangeVariablePaths: null);
            return;
        }

        if (aggregateExpression is AggregateCollectionExpression collectionExpression)
        {
            QueryValidatorHelpers.ValidateAnyAllExpressionDepth(
                collectionExpression.Expression,
                validationSettings);
            ValidatePropertyRestrictions(
                collectionExpression.Expression,
                validationContext,
                pathContext,
                rangeVariablePaths: null);
            return;
        }

        EntitySetAggregateExpression entitySetExpression =
            (EntitySetAggregateExpression)aggregateExpression;
            QueryValidatorHelpers.ValidateAnyAllExpressionDepth(entitySetExpression.Expression, validationSettings);
            PathContext entitySetPath = ValidatePropertyRestrictions(
                entitySetExpression.Expression,
                validationContext,
                pathContext,
                rangeVariablePaths: null);
        if (entitySetExpression.Children == null)
        {
            return;
        }

        foreach (AggregateExpressionBase child in entitySetExpression.Children)
        {
            ValidatePropertyRestrictions(
                child,
                validationContext,
                validationSettings,
                entitySetPath);
        }
    }

    /// <summary>
    /// Validates only the property restrictions in a parsed query expression.
    /// </summary>
    /// <remarks>
    /// This traversal intentionally does not apply operator/function allow-lists, node-count limits,
    /// function-call depth limits, or lambda-depth limits. Callers that already validate those policies
    /// can enforce property restrictions without broadening the policies for their query option.
    /// </remarks>
    /// <param name="node">The query node to validate. A <c>null</c> node is a no-op.</param>
    /// <param name="context">The query context used to resolve the model and query configurations.</param>
    /// <param name="checkFilterable">Whether to enforce filterability restrictions.</param>
    /// <param name="checkSelectable">Whether to enforce selectability restrictions.</param>
    /// <param name="checkSortable">Whether to enforce sortability restrictions.</param>
    internal static void ValidatePropertyRestrictions(
        QueryNode node,
        ODataQueryContext context,
        bool checkFilterable = true,
        bool checkSelectable = true,
        bool checkSortable = false)
    {
        ValidatePropertyRestrictions(
            node,
            context,
            new PathContext(context.TargetProperty, context.TargetStructuredType),
            null,
            checkFilterable,
            checkSelectable,
            checkSortable);
    }

    private static PathContext ValidatePropertyRestrictions(
        QueryNode node,
        RestrictionValidationContext validationContext,
        PathContext pathContext,
        Dictionary<ResourceRangeVariable, PathContext> rangeVariablePaths)
    {
        return ValidatePropertyRestrictions(
            node,
            validationContext.Context,
            pathContext,
            rangeVariablePaths,
            validationContext.CheckFilterable,
            validationContext.CheckSelectable,
            validationContext.CheckSortable);
    }

    private static PathContext ValidatePropertyRestrictions(
        QueryNode node,
        ODataQueryContext context,
        PathContext pathContext,
        Dictionary<ResourceRangeVariable, PathContext> rangeVariablePaths,
        bool checkFilterable,
        bool checkSelectable,
        bool checkSortable)
    {
        if (node == null)
        {
            return pathContext;
        }

        switch (node.Kind)
        {
            case QueryNodeKind.BinaryOperator:
                BinaryOperatorNode binaryOperatorNode = (BinaryOperatorNode)node;
                ValidatePropertyRestrictions(binaryOperatorNode.Left, context, pathContext, rangeVariablePaths, checkFilterable, checkSelectable, checkSortable);
                ValidatePropertyRestrictions(binaryOperatorNode.Right, context, pathContext, rangeVariablePaths, checkFilterable, checkSelectable, checkSortable);
                break;

            case QueryNodeKind.UnaryOperator:
                return ValidatePropertyRestrictions(
                    ((UnaryOperatorNode)node).Operand,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);

            case QueryNodeKind.Convert:
                return ValidatePropertyRestrictions(
                    ((ConvertNode)node).Source,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);

            case QueryNodeKind.ResourceRangeVariableReference:
                ResourceRangeVariable resourceRangeVariable = ((ResourceRangeVariableReferenceNode)node).RangeVariable;
                return rangeVariablePaths != null
                    && rangeVariablePaths.TryGetValue(resourceRangeVariable, out PathContext rangeVariablePath)
                    ? rangeVariablePath
                    : new PathContext(
                        pathContext.Property,
                        resourceRangeVariable.StructuredTypeReference.StructuredDefinition());

            case QueryNodeKind.SingleValuePropertyAccess:
                SingleValuePropertyAccessNode singleValuePropertyAccessNode = (SingleValuePropertyAccessNode)node;
                PathContext singlePropertyPath = ValidatePropertyRestrictions(
                    singleValuePropertyAccessNode.Source,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                CheckPropertyRestrictions(
                    singleValuePropertyAccessNode.Property,
                    singlePropertyPath,
                    context,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                return singlePropertyPath;

            case QueryNodeKind.CollectionPropertyAccess:
                CollectionPropertyAccessNode collectionPropertyAccessNode = (CollectionPropertyAccessNode)node;
                PathContext collectionPropertyPath = ValidatePropertyRestrictions(
                    collectionPropertyAccessNode.Source,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                CheckPropertyRestrictions(
                    collectionPropertyAccessNode.Property,
                    collectionPropertyPath,
                    context,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                return collectionPropertyPath;

            case QueryNodeKind.SingleValueOpenPropertyAccess:
                return ValidatePropertyRestrictions(
                    ((SingleValueOpenPropertyAccessNode)node).Source,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);

            case QueryNodeKind.CollectionOpenPropertyAccess:
                return ValidatePropertyRestrictions(
                    ((CollectionOpenPropertyAccessNode)node).Source,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);

            case QueryNodeKind.SingleComplexNode:
                SingleComplexNode singleComplexNode = (SingleComplexNode)node;
                PathContext singleComplexPath = ValidatePropertyRestrictions(
                    singleComplexNode.Source,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                CheckPropertyRestrictions(
                    singleComplexNode.Property,
                    singleComplexPath,
                    context,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                return new PathContext(singleComplexNode.Property, GetStructuredType(singleComplexNode.Property));

            case QueryNodeKind.CollectionComplexNode:
                CollectionComplexNode collectionComplexNode = (CollectionComplexNode)node;
                PathContext collectionComplexPath = ValidatePropertyRestrictions(
                    collectionComplexNode.Source,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                CheckPropertyRestrictions(
                    collectionComplexNode.Property,
                    collectionComplexPath,
                    context,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                return new PathContext(collectionComplexNode.Property, GetStructuredType(collectionComplexNode.Property));

            case QueryNodeKind.AggregatedCollectionPropertyNode:
                AggregatedCollectionPropertyNode aggregatedCollectionPropertyNode = (AggregatedCollectionPropertyNode)node;
                PathContext aggregatedPropertyPath = ValidatePropertyRestrictions(
                    aggregatedCollectionPropertyNode.Source,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                CheckPropertyRestrictions(
                    aggregatedCollectionPropertyNode.Property,
                    aggregatedPropertyPath,
                    context,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                return aggregatedPropertyPath;

            case QueryNodeKind.SingleNavigationNode:
                SingleNavigationNode singleNavigationNode = (SingleNavigationNode)node;
                PathContext singleNavigationPath = ValidatePropertyRestrictions(
                    singleNavigationNode.Source,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                CheckPropertyRestrictions(
                    singleNavigationNode.NavigationProperty,
                    singleNavigationPath,
                    context,
                    checkFilterable,
                    checkSelectable: false,
                    checkSortable: checkSortable);
                return new PathContext(
                    singleNavigationNode.NavigationProperty,
                    singleNavigationNode.NavigationProperty.ToEntityType());

            case QueryNodeKind.CollectionNavigationNode:
                CollectionNavigationNode collectionNavigationNode = (CollectionNavigationNode)node;
                PathContext collectionNavigationPath = ValidatePropertyRestrictions(
                    collectionNavigationNode.Source,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                CheckPropertyRestrictions(
                    collectionNavigationNode.NavigationProperty,
                    collectionNavigationPath,
                    context,
                    checkFilterable,
                    checkSelectable: false,
                    checkSortable: checkSortable);
                return new PathContext(
                    collectionNavigationNode.NavigationProperty,
                    collectionNavigationNode.NavigationProperty.ToEntityType());

            case QueryNodeKind.SingleValueFunctionCall:
                SingleValueFunctionCallNode singleValueFunctionCallNode = (SingleValueFunctionCallNode)node;
                PathContext singleValueFunctionPath = ValidatePropertyRestrictions(
                    singleValueFunctionCallNode.Source,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                ValidatePropertyRestrictionParameters(
                    singleValueFunctionCallNode.Parameters,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                return singleValueFunctionPath;

            case QueryNodeKind.CollectionFunctionCall:
                CollectionFunctionCallNode collectionFunctionCallNode = (CollectionFunctionCallNode)node;
                PathContext collectionValueFunctionPath = ValidatePropertyRestrictions(
                    collectionFunctionCallNode.Source,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                ValidatePropertyRestrictionParameters(
                    collectionFunctionCallNode.Parameters,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                return collectionValueFunctionPath;

            case QueryNodeKind.SingleResourceFunctionCall:
                SingleResourceFunctionCallNode singleResourceFunctionCallNode = (SingleResourceFunctionCallNode)node;
                PathContext singleFunctionPath = ValidatePropertyRestrictions(
                    singleResourceFunctionCallNode.Source,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                ValidatePropertyRestrictionParameters(
                    singleResourceFunctionCallNode.Parameters,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                return new PathContext(
                    singleFunctionPath.Property,
                    singleResourceFunctionCallNode.StructuredTypeReference?.StructuredDefinition());

            case QueryNodeKind.CollectionResourceFunctionCall:
                CollectionResourceFunctionCallNode collectionResourceFunctionCallNode = (CollectionResourceFunctionCallNode)node;
                PathContext collectionFunctionPath = ValidatePropertyRestrictions(
                    collectionResourceFunctionCallNode.Source,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                ValidatePropertyRestrictionParameters(
                    collectionResourceFunctionCallNode.Parameters,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                return new PathContext(
                    collectionFunctionPath.Property,
                    collectionResourceFunctionCallNode.ItemStructuredType?.StructuredDefinition());

            case QueryNodeKind.NamedFunctionParameter:
                return ValidatePropertyRestrictions(
                    ((NamedFunctionParameterNode)node).Value,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);

            case QueryNodeKind.Any:
                AnyNode anyNode = (AnyNode)node;
                PathContext anySourcePath = ValidatePropertyRestrictions(
                    anyNode.Source,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                Dictionary<ResourceRangeVariable, PathContext> anyPaths =
                    rangeVariablePaths ?? new Dictionary<ResourceRangeVariable, PathContext>();
                ResourceRangeVariable anyRangeVariable = anyNode.CurrentRangeVariable as ResourceRangeVariable;
                if (anyRangeVariable != null)
                {
                    anyPaths.Add(anyRangeVariable, anySourcePath);
                }

                try
                {
                    if (anyNode.Body != null && anyNode.Body.Kind != QueryNodeKind.Constant)
                    {
                        ValidatePropertyRestrictions(
                            anyNode.Body,
                            context,
                            anySourcePath,
                            anyPaths,
                            checkFilterable,
                            checkSelectable,
                            checkSortable);
                    }
                }
                finally
                {
                    if (anyRangeVariable != null)
                    {
                        anyPaths.Remove(anyRangeVariable);
                    }
                }

                break;

            case QueryNodeKind.All:
                AllNode allNode = (AllNode)node;
                PathContext allSourcePath = ValidatePropertyRestrictions(
                    allNode.Source,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                Dictionary<ResourceRangeVariable, PathContext> allPaths =
                    rangeVariablePaths ?? new Dictionary<ResourceRangeVariable, PathContext>();
                ResourceRangeVariable allRangeVariable = allNode.CurrentRangeVariable as ResourceRangeVariable;
                if (allRangeVariable != null)
                {
                    allPaths.Add(allRangeVariable, allSourcePath);
                }

                try
                {
                    ValidatePropertyRestrictions(
                        allNode.Body,
                        context,
                        allSourcePath,
                        allPaths,
                        checkFilterable,
                        checkSelectable,
                        checkSortable);
                }
                finally
                {
                    if (allRangeVariable != null)
                    {
                        allPaths.Remove(allRangeVariable);
                    }
                }

                break;

            case QueryNodeKind.SingleResourceCast:
                SingleResourceCastNode singleResourceCastNode = (SingleResourceCastNode)node;
                PathContext singleCastPath = ValidatePropertyRestrictions(
                    singleResourceCastNode.Source,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                return new PathContext(
                    singleCastPath.Property,
                    singleResourceCastNode.TypeReference.Definition as IEdmStructuredType);

            case QueryNodeKind.CollectionResourceCast:
                CollectionResourceCastNode collectionResourceCastNode = (CollectionResourceCastNode)node;
                PathContext collectionCastPath = ValidatePropertyRestrictions(
                    collectionResourceCastNode.Source,
                    context,
                    pathContext,
                    rangeVariablePaths,
                    checkFilterable,
                    checkSelectable,
                    checkSortable);
                return new PathContext(
                    collectionCastPath.Property,
                    collectionResourceCastNode.ItemType.Definition as IEdmStructuredType);

            case QueryNodeKind.In:
                InNode inNode = (InNode)node;
                ValidatePropertyRestrictions(inNode.Left, context, pathContext, rangeVariablePaths, checkFilterable, checkSelectable, checkSortable);
                ValidatePropertyRestrictions(inNode.Right, context, pathContext, rangeVariablePaths, checkFilterable, checkSelectable, checkSortable);
                break;

            case QueryNodeKind.Count:
                if (node is CountNode countNode)
                {
                    if (countNode.Source == null)
                    {
                        return pathContext;
                    }

                    PathContext countSourcePath = ValidatePropertyRestrictions(
                        countNode.Source,
                        context,
                        pathContext,
                        rangeVariablePaths,
                        checkFilterable,
                        checkSelectable,
                        checkSortable);
                    if (countNode.FilterClause != null)
                    {
                        Dictionary<ResourceRangeVariable, PathContext> filterPaths =
                            rangeVariablePaths ?? new Dictionary<ResourceRangeVariable, PathContext>();
                        ResourceRangeVariable filterRangeVariable =
                            countNode.FilterClause.RangeVariable as ResourceRangeVariable;
                        if (filterRangeVariable != null)
                        {
                            filterPaths.Add(filterRangeVariable, countSourcePath);
                        }

                        try
                        {
                            ValidatePropertyRestrictions(
                                countNode.FilterClause.Expression,
                                context,
                                countSourcePath,
                                filterPaths,
                                checkFilterable,
                                checkSelectable,
                                checkSortable);
                        }
                        finally
                        {
                            if (filterRangeVariable != null)
                            {
                                filterPaths.Remove(filterRangeVariable);
                            }
                        }
                    }

                    if (countNode.SearchClause != null)
                    {
                        ValidatePropertyRestrictions(
                            countNode.SearchClause.Expression,
                            context,
                            countSourcePath,
                            rangeVariablePaths,
                            checkFilterable,
                            checkSelectable,
                            checkSortable);
                    }

                    if (countNode.Source is CollectionNavigationNode countNavigation)
                    {
                        if (EdmHelpers.IsNotCountable(
                            countNavigation.NavigationProperty,
                            countNavigation.NavigationProperty.ToEntityType(),
                            context.Model,
                            enableCount: true))
                        {
                            throw new ODataException(Error.Format(
                                SRResources.NotCountablePropertyUsedForCount,
                                countNavigation.NavigationProperty.Name));
                        }
                    }
                    else if (countSourcePath.Property != null)
                    {
                        if (EdmHelpers.IsNotCountable(
                            countSourcePath.Property,
                            countSourcePath.StructuredType,
                            context.Model,
                            enableCount: true))
                        {
                            throw new ODataException(Error.Format(
                                SRResources.NotCountablePropertyUsedForCount,
                                countSourcePath.Property.Name));
                        }
                    }

                    return countSourcePath;
                }

                break;

            default:
                break;
        }

        return pathContext;
    }

    private static void ValidatePropertyRestrictionParameters(
        IEnumerable<QueryNode> parameters,
        ODataQueryContext context,
        PathContext pathContext,
        Dictionary<ResourceRangeVariable, PathContext> rangeVariablePaths,
        bool checkFilterable,
        bool checkSelectable,
        bool checkSortable)
    {
        foreach (QueryNode parameter in parameters)
        {
            ValidatePropertyRestrictions(
                parameter,
                context,
                pathContext,
                rangeVariablePaths,
                checkFilterable,
                checkSelectable,
                checkSortable);
        }
    }

    private static PathContext Validate(
        QueryNode node,
        FilterValidatorContext validatorContext,
        PathContext pathContext,
        Dictionary<ResourceRangeVariable, PathContext> rangeVariablePaths)
    {
        if (node == null)
        {
            return pathContext;
        }

        ODataQueryContext context = validatorContext.Context;
        ODataValidationSettings validationSettings = validatorContext.ValidationSettings;

        // Count every visited node against MaxNodeCount, consistent with $filter.
        validatorContext.IncrementNodeCount();

        switch (node.Kind)
        {
            case QueryNodeKind.BinaryOperator:
                BinaryOperatorNode binaryOperatorNode = (BinaryOperatorNode)node;
                FilterQueryValidator.ValidateBinaryOperatorAllowed(binaryOperatorNode, validationSettings);
                Validate(binaryOperatorNode.Left, validatorContext, pathContext, rangeVariablePaths);
                Validate(binaryOperatorNode.Right, validatorContext, pathContext, rangeVariablePaths);
                break;

            case QueryNodeKind.UnaryOperator:
                UnaryOperatorNode unaryOperatorNode = (UnaryOperatorNode)node;
                FilterQueryValidator.ValidateUnaryOperatorAllowed(unaryOperatorNode, validationSettings);
                return Validate(unaryOperatorNode.Operand, validatorContext, pathContext, rangeVariablePaths);

            case QueryNodeKind.Convert:
                return Validate(((ConvertNode)node).Source, validatorContext, pathContext, rangeVariablePaths);

            case QueryNodeKind.ResourceRangeVariableReference:
                ResourceRangeVariable resourceRangeVariable = ((ResourceRangeVariableReferenceNode)node).RangeVariable;
                return rangeVariablePaths != null
                    && rangeVariablePaths.TryGetValue(resourceRangeVariable, out PathContext rangeVariablePath)
                    ? rangeVariablePath
                    : new PathContext(
                        pathContext.Property,
                        resourceRangeVariable.StructuredTypeReference.StructuredDefinition());

            case QueryNodeKind.SingleValuePropertyAccess:
                SingleValuePropertyAccessNode singleValuePropertyAccessNode = (SingleValuePropertyAccessNode)node;
                PathContext singlePropertyPath = Validate(
                    singleValuePropertyAccessNode.Source,
                    validatorContext,
                    pathContext,
                    rangeVariablePaths);
                CheckProperty(singleValuePropertyAccessNode.Property, singlePropertyPath, context, checkSelectable: true);
                return singlePropertyPath;

            case QueryNodeKind.CollectionPropertyAccess:
                CollectionPropertyAccessNode collectionPropertyAccessNode = (CollectionPropertyAccessNode)node;
                PathContext collectionPropertyPath = Validate(
                    collectionPropertyAccessNode.Source,
                    validatorContext,
                    pathContext,
                    rangeVariablePaths);
                CheckProperty(collectionPropertyAccessNode.Property, collectionPropertyPath, context, checkSelectable: true);
                return collectionPropertyPath;

            case QueryNodeKind.SingleValueOpenPropertyAccess:
                return Validate(
                    ((SingleValueOpenPropertyAccessNode)node).Source,
                    validatorContext,
                    pathContext,
                    rangeVariablePaths);

            case QueryNodeKind.CollectionOpenPropertyAccess:
                return Validate(
                    ((CollectionOpenPropertyAccessNode)node).Source,
                    validatorContext,
                    pathContext,
                    rangeVariablePaths);

            case QueryNodeKind.SingleComplexNode:
                SingleComplexNode singleComplexNode = (SingleComplexNode)node;
                PathContext singleComplexPath = Validate(singleComplexNode.Source, validatorContext, pathContext, rangeVariablePaths);
                CheckProperty(singleComplexNode.Property, singleComplexPath, context, checkSelectable: true);
                return new PathContext(singleComplexNode.Property, GetStructuredType(singleComplexNode.Property));

            case QueryNodeKind.CollectionComplexNode:
                CollectionComplexNode collectionComplexNode = (CollectionComplexNode)node;
                PathContext collectionComplexPath = Validate(collectionComplexNode.Source, validatorContext, pathContext, rangeVariablePaths);
                CheckProperty(collectionComplexNode.Property, collectionComplexPath, context, checkSelectable: true);
                return new PathContext(collectionComplexNode.Property, GetStructuredType(collectionComplexNode.Property));

            case QueryNodeKind.AggregatedCollectionPropertyNode:
                AggregatedCollectionPropertyNode aggregatedCollectionPropertyNode = (AggregatedCollectionPropertyNode)node;
                PathContext aggregatedPropertyPath = Validate(
                    aggregatedCollectionPropertyNode.Source,
                    validatorContext,
                    pathContext,
                    rangeVariablePaths);
                CheckProperty(aggregatedCollectionPropertyNode.Property, aggregatedPropertyPath, context, checkSelectable: true);
                return aggregatedPropertyPath;

            case QueryNodeKind.SingleNavigationNode:
                SingleNavigationNode singleNavigationNode = (SingleNavigationNode)node;
                PathContext singleNavigationPath = Validate(singleNavigationNode.Source, validatorContext, pathContext, rangeVariablePaths);
                CheckProperty(singleNavigationNode.NavigationProperty, singleNavigationPath, context, checkSelectable: false);
                return new PathContext(
                    singleNavigationNode.NavigationProperty,
                    singleNavigationNode.NavigationProperty.ToEntityType());

            case QueryNodeKind.CollectionNavigationNode:
                CollectionNavigationNode collectionNavigationNode = (CollectionNavigationNode)node;
                PathContext collectionNavigationPath = Validate(collectionNavigationNode.Source, validatorContext, pathContext, rangeVariablePaths);
                CheckProperty(collectionNavigationNode.NavigationProperty, collectionNavigationPath, context, checkSelectable: false);
                return new PathContext(
                    collectionNavigationNode.NavigationProperty,
                    collectionNavigationNode.NavigationProperty.ToEntityType());

            case QueryNodeKind.SingleValueFunctionCall:
                SingleValueFunctionCallNode singleValueFunctionCallNode = (SingleValueFunctionCallNode)node;
                PathContext singleValueFunctionPath = Validate(
                    singleValueFunctionCallNode.Source,
                    validatorContext,
                    pathContext,
                    rangeVariablePaths);
                ValidateFunctionCall(
                    singleValueFunctionCallNode.Name,
                    singleValueFunctionCallNode.Parameters,
                    validatorContext,
                    pathContext,
                    rangeVariablePaths);
                return singleValueFunctionPath;

            case QueryNodeKind.CollectionFunctionCall:
                CollectionFunctionCallNode collectionFunctionCallNode = (CollectionFunctionCallNode)node;
                PathContext collectionValueFunctionPath = Validate(
                    collectionFunctionCallNode.Source,
                    validatorContext,
                    pathContext,
                    rangeVariablePaths);
                ValidateFunctionCall(
                    collectionFunctionCallNode.Name,
                    collectionFunctionCallNode.Parameters,
                    validatorContext,
                    pathContext,
                    rangeVariablePaths);
                return collectionValueFunctionPath;

            case QueryNodeKind.SingleResourceFunctionCall:
                SingleResourceFunctionCallNode singleResourceFunctionCallNode = (SingleResourceFunctionCallNode)node;
                PathContext singleFunctionPath = Validate(singleResourceFunctionCallNode.Source, validatorContext, pathContext, rangeVariablePaths);
                ValidateFunctionCall(singleResourceFunctionCallNode.Name, singleResourceFunctionCallNode.Parameters, validatorContext, pathContext, rangeVariablePaths);
                return new PathContext(singleFunctionPath.Property, singleResourceFunctionCallNode.StructuredTypeReference?.StructuredDefinition());

            case QueryNodeKind.CollectionResourceFunctionCall:
                CollectionResourceFunctionCallNode collectionResourceFunctionCallNode = (CollectionResourceFunctionCallNode)node;
                PathContext collectionFunctionPath = Validate(collectionResourceFunctionCallNode.Source, validatorContext, pathContext, rangeVariablePaths);
                ValidateFunctionCall(collectionResourceFunctionCallNode.Name, collectionResourceFunctionCallNode.Parameters, validatorContext, pathContext, rangeVariablePaths);
                return new PathContext(collectionFunctionPath.Property, collectionResourceFunctionCallNode.ItemStructuredType?.StructuredDefinition());

            case QueryNodeKind.NamedFunctionParameter:
                return Validate(
                    ((NamedFunctionParameterNode)node).Value,
                    validatorContext,
                    pathContext,
                    rangeVariablePaths);

            case QueryNodeKind.Any:
                AnyNode anyNode = (AnyNode)node;
                FilterQueryValidator.ValidateFunctionAllowed("any", validationSettings);
                validatorContext.EnterLambda();
                try
                {
                    PathContext sourcePath = Validate(anyNode.Source, validatorContext, pathContext, rangeVariablePaths);
                    Dictionary<ResourceRangeVariable, PathContext> lambdaPaths =
                        rangeVariablePaths ?? new Dictionary<ResourceRangeVariable, PathContext>();
                    ResourceRangeVariable currentRangeVariable = anyNode.CurrentRangeVariable as ResourceRangeVariable;
                    if (currentRangeVariable != null)
                    {
                        lambdaPaths.Add(currentRangeVariable, sourcePath);
                    }

                    try
                    {
                        if (anyNode.Body != null && anyNode.Body.Kind != QueryNodeKind.Constant)
                        {
                            Validate(anyNode.Body, validatorContext, sourcePath, lambdaPaths);
                        }
                    }
                    finally
                    {
                        if (currentRangeVariable != null)
                        {
                            lambdaPaths.Remove(currentRangeVariable);
                        }
                    }
                }
                finally
                {
                    validatorContext.ExitLambda();
                }

                break;

            case QueryNodeKind.All:
                AllNode allNode = (AllNode)node;
                FilterQueryValidator.ValidateFunctionAllowed("all", validationSettings);
                validatorContext.EnterLambda();
                try
                {
                    PathContext sourcePath = Validate(allNode.Source, validatorContext, pathContext, rangeVariablePaths);
                    Dictionary<ResourceRangeVariable, PathContext> lambdaPaths =
                        rangeVariablePaths ?? new Dictionary<ResourceRangeVariable, PathContext>();
                    ResourceRangeVariable currentRangeVariable = allNode.CurrentRangeVariable as ResourceRangeVariable;
                    if (currentRangeVariable != null)
                    {
                        lambdaPaths.Add(currentRangeVariable, sourcePath);
                    }

                    try
                    {
                        Validate(allNode.Body, validatorContext, sourcePath, lambdaPaths);
                    }
                    finally
                    {
                        if (currentRangeVariable != null)
                        {
                            lambdaPaths.Remove(currentRangeVariable);
                        }
                    }
                }
                finally
                {
                    validatorContext.ExitLambda();
                }

                break;

            case QueryNodeKind.SingleResourceCast:
                SingleResourceCastNode singleResourceCastNode = (SingleResourceCastNode)node;
                PathContext singleCastPath = Validate(singleResourceCastNode.Source, validatorContext, pathContext, rangeVariablePaths);
                return new PathContext(singleCastPath.Property, singleResourceCastNode.TypeReference.Definition as IEdmStructuredType);

            case QueryNodeKind.CollectionResourceCast:
                CollectionResourceCastNode collectionResourceCastNode = (CollectionResourceCastNode)node;
                PathContext collectionCastPath = Validate(collectionResourceCastNode.Source, validatorContext, pathContext, rangeVariablePaths);
                return new PathContext(collectionCastPath.Property, collectionResourceCastNode.ItemType.Definition as IEdmStructuredType);

            case QueryNodeKind.In:
                InNode inNode = (InNode)node;
                Validate(inNode.Left, validatorContext, pathContext, rangeVariablePaths);
                Validate(inNode.Right, validatorContext, pathContext, rangeVariablePaths);
                break;

            case QueryNodeKind.Count:
                // A real CountNode ($count over a collection) exposes a Source to walk. The virtual
                // $count used inside aggregate($count as ...) reports the same Count kind but has no
                // underlying property to restrict, so it is left as a no-op.
                if (node is CountNode countNode)
                {
                    if (countNode.Source == null)
                    {
                        return pathContext;
                    }

                    PathContext sourcePath = Validate(countNode.Source, validatorContext, pathContext, rangeVariablePaths);
                    if (countNode.FilterClause != null)
                    {
                        QueryValidatorHelpers.ValidateAnyAllExpressionDepth(
                            countNode.FilterClause.Expression,
                            validatorContext.ValidationSettings);
                        Dictionary<ResourceRangeVariable, PathContext> filterPaths =
                            rangeVariablePaths ?? new Dictionary<ResourceRangeVariable, PathContext>();
                        ResourceRangeVariable filterRangeVariable =
                            countNode.FilterClause.RangeVariable as ResourceRangeVariable;
                        if (filterRangeVariable != null)
                        {
                            filterPaths.Add(filterRangeVariable, sourcePath);
                        }

                        try
                        {
                            Validate(countNode.FilterClause.Expression, validatorContext, sourcePath, filterPaths);
                        }
                        finally
                        {
                            if (filterRangeVariable != null)
                            {
                                filterPaths.Remove(filterRangeVariable);
                            }
                        }
                    }

                    if (countNode.SearchClause != null)
                    {
                        Validate(countNode.SearchClause.Expression, validatorContext, sourcePath, rangeVariablePaths);
                    }

                    if (countNode.Source is CollectionNavigationNode countNavigation)
                    {
                        if (EdmHelpers.IsNotCountable(
                            countNavigation.NavigationProperty,
                            countNavigation.NavigationProperty.ToEntityType(),
                            validatorContext.Context.Model,
                            enableCount: true))
                        {
                            throw new ODataException(Error.Format(
                                SRResources.NotCountablePropertyUsedForCount,
                                countNavigation.NavigationProperty.Name));
                        }
                    }
                    else if (sourcePath.Property != null &&
                             EdmHelpers.IsNotCountable(
                                 sourcePath.Property,
                                 sourcePath.StructuredType,
                                 validatorContext.Context.Model,
                                 enableCount: true))
                    {
                        throw new ODataException(Error.Format(
                            SRResources.NotCountablePropertyUsedForCount,
                            sourcePath.Property.Name));
                    }

                    return sourcePath;
                }

                break;

            default:
                break;
        }

        return pathContext;
    }

    private static void ValidateFunctionCall(
        string functionName,
        IEnumerable<QueryNode> parameters,
        FilterValidatorContext validatorContext,
        PathContext pathContext,
        Dictionary<ResourceRangeVariable, PathContext> rangeVariablePaths)
    {
        // Enforce the function allow-list and the function-call depth limit, consistent with $filter.
        FilterQueryValidator.ValidateFunctionAllowed(functionName, validatorContext.ValidationSettings);
        validatorContext.EnterFunctionCall();
        try
        {
            foreach (QueryNode parameter in parameters)
            {
                Validate(parameter, validatorContext, pathContext, rangeVariablePaths);
            }
        }
        finally
        {
            validatorContext.ExitFunctionCall();
        }
    }

    private static void CheckProperty(
        IEdmProperty property,
        PathContext pathContext,
        ODataQueryContext context,
        bool checkSelectable)
    {
        if (property == null)
        {
            return;
        }

        IEdmModel model = context.Model;

        // Enforce only the explicit, per-property restrictions ([NotFilterable]/[NotSelectable] and
        // model-bound disabled configurations) by passing the enable flags as true. This keeps the
        // groupby/aggregate/compute walk selective: a property that is not explicitly restricted stays
        // available regardless of the global EnableFilter/EnableSelect switches, so enabling this
        // validation is a no-op for unconfigured properties.
        if (EdmHelpers.IsNotFilterable(
            property,
            pathContext.Property,
            pathContext.StructuredType,
            model,
            enableFilter: true))
        {
            throw new ODataException(Error.Format(SRResources.NotFilterablePropertyUsedInFilter, property.Name));
        }

        if (checkSelectable && EdmHelpers.IsNotSelectable(
            property,
            pathContext.Property,
            pathContext.StructuredType,
            model,
            enableSelect: true))
        {
            throw new ODataException(Error.Format(SRResources.NotSelectablePropertyUsedInSelect, property.Name));
        }
    }

    private static void CheckPropertyRestrictions(
        IEdmProperty property,
        PathContext pathContext,
        ODataQueryContext context,
        bool checkFilterable,
        bool checkSelectable,
        bool checkSortable)
    {
        if (property == null)
        {
            return;
        }

        IEdmModel model = context.Model;
        if (checkFilterable && EdmHelpers.IsNotFilterable(
            property,
            pathContext.Property,
            pathContext.StructuredType,
            model,
            enableFilter: true))
        {
            throw new ODataException(Error.Format(SRResources.NotFilterablePropertyUsedInFilter, property.Name));
        }

        if (checkSelectable && EdmHelpers.IsNotSelectable(
            property,
            pathContext.Property,
            pathContext.StructuredType,
            model,
            enableSelect: true))
        {
            throw new ODataException(Error.Format(SRResources.NotSelectablePropertyUsedInSelect, property.Name));
        }

        if (checkSortable && EdmHelpers.IsNotSortable(
            property,
            pathContext.Property,
            pathContext.StructuredType,
            model,
            enableOrderBy: true))
        {
            throw new ODataException(Error.Format(SRResources.NotSortablePropertyUsedInOrderBy, property.Name));
        }
    }

    private static IEdmStructuredType GetStructuredType(IEdmProperty property)
    {
        IEdmTypeReference type = property.Type;
        if (type.IsCollection())
        {
            type = type.AsCollection().ElementType();
        }

        return type.Definition as IEdmStructuredType;
    }

    internal readonly struct PathContext
    {
        public PathContext(IEdmProperty property, IEdmStructuredType structuredType)
        {
            Property = property;
            StructuredType = structuredType;
        }

        public IEdmProperty Property { get; }

        public IEdmStructuredType StructuredType { get; }
    }

    private readonly struct RestrictionValidationContext
    {
        internal RestrictionValidationContext(
            ODataQueryContext context,
            bool checkFilterable,
            bool checkSelectable,
            bool checkSortable)
        {
            Context = context;
            CheckFilterable = checkFilterable;
            CheckSelectable = checkSelectable;
            CheckSortable = checkSortable;
        }

        internal ODataQueryContext Context { get; }

        internal bool CheckFilterable { get; }

        internal bool CheckSelectable { get; }

        internal bool CheckSortable { get; }
    }
}
