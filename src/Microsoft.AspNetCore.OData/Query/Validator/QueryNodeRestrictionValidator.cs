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
using System.Collections.Generic;

namespace Microsoft.AspNetCore.OData.Query.Validator
{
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
                        PathContext sourcePath = Validate(countNode.Source, validatorContext, pathContext, rangeVariablePaths);
                        if (countNode.FilterClause != null)
                        {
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
    }
}
