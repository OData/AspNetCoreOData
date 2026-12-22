//-----------------------------------------------------------------------------
// <copyright file="QueryBinder.Case.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.AspNetCore.OData.Edm;
using Microsoft.AspNetCore.OData.Query.Container;
using Microsoft.OData;
using Microsoft.OData.Edm;
using Microsoft.OData.UriParser;

namespace Microsoft.AspNetCore.OData.Query.Expressions;

public abstract partial class QueryBinder
{
    private static readonly MethodInfo DateOnlyFromDateTime = typeof(DateOnly).GetMethod(nameof(DateOnly.FromDateTime));
    private static readonly MethodInfo TimeOnlyFromTimeSpan = typeof(TimeOnly).GetMethod(nameof(TimeOnly.FromTimeSpan));

    /// <summary>
    /// Binds a 'case' function with compatible scalar results to a LINQ <see cref="Expression"/>.
    /// </summary>
    /// <param name="node">The query node to bind.</param>
    /// <param name="context">The query binder context.</param>
    /// <returns>The first matching result, or null if no condition matches.</returns>
    protected virtual Expression BindCase(SingleValueFunctionCallNode node, QueryBinderContext context)
    {
        CheckArgumentNull(node, context, ClrCanonicalFunctions.CaseFunctionName);

        QueryNode[] arguments = node.Parameters.ToArray();
        if (arguments.Length is 0 || arguments.Length % 2 is not 0)
        {
            throw new ODataException(SRResources.CaseRequiresConditionResultPairs);
        }

        Expression[] values = new Expression[arguments.Length / 2];
        for (int index = 0; index < values.Length; index++)
        {
            values[index] = BindCaseResult(arguments[index * 2 + 1], context);
        }

        // Null-only results have no type. The null constant keeps them composable with other cases and functions.
        Type resultType = GetCaseResultType(values, context);
        Expression result = resultType is null ? NullConstant : Expression.Constant(null, resultType);

        // Nest the pairs in reverse order so evaluation stops at the first true condition.
        for (int index = arguments.Length - 2; index is >= 0; index -= 2)
        {
            Expression condition = Bind(arguments[index], context);
            if (condition is ConstantExpression { Value: null })
            {
                // A null condition never matches.
                continue;
            }

            if (condition.Type == typeof(bool?))
            {
                condition = Expression.Equal(condition, Expression.Constant((bool?)true, typeof(bool?)));
            }
            else if (condition.Type != typeof(bool))
            {
                throw new ODataException(SRResources.CaseRequiresBooleanConditions);
            }

            if (resultType is null)
            {
                continue;
            }

            Expression value = values[index / 2];
            if (value is ConstantExpression { Value: null })
            {
                value = Expression.Constant(null, resultType);
            }
            else if (resultType == typeof(DateTime?) && ExpressionBinderHelper.IsType<DateTimeOffset>(value.Type))
            {
                value = ConvertCaseResultToDateTime(value, context);
            }
            else if (value.Type != resultType)
            {
                value = Expression.Convert(value, resultType);
            }

            result = Expression.Condition(condition, value, result);
        }

        return result;
    }

    private Expression BindCaseResult(QueryNode node, QueryBinderContext context)
    {
        Expression value = Bind(node, context);
        IEdmTypeReference edmType = (node as SingleValueNode)?.TypeReference;
        if (edmType is null)
        {
            return value;
        }

        // Values such as date(Timestamp) and time(Timestamp) are bound to the whole timestamp, which comparisons
        // truncate. A case result has no such comparison, so convert it to the type that EDM declares.
        ODataQuerySettings settings = context.QuerySettings;
        Type valueType = Nullable.GetUnderlyingType(value.Type) ?? value.Type;
        if (edmType.IsDateOnly() && ExpressionBinderHelper.IsDateOrOffset(valueType))
        {
            Expression date = ExpressionBinderHelper.MakeFunctionCall(valueType.GetProperty(nameof(DateTime.Date)), settings, value);
            return ExpressionBinderHelper.MakeFunctionCall(DateOnlyFromDateTime, settings, date);
        }

        if (edmType.IsTimeOnly() && (ExpressionBinderHelper.IsDateOrOffset(valueType) || ExpressionBinderHelper.IsTimeSpan(valueType)))
        {
            Expression time = ExpressionBinderHelper.IsTimeSpan(valueType)
                ? value
                : ExpressionBinderHelper.MakeFunctionCall(valueType.GetProperty(nameof(DateTime.TimeOfDay)), settings, value);
            return ExpressionBinderHelper.MakeFunctionCall(TimeOnlyFromTimeSpan, settings, time);
        }

        return value;
    }

    // DateTime properties hold values in the configured time zone, so literals can be converted to match them as
    // comparisons do. A DateTimeOffset property has no conversion that query providers translate reliably.
    private static Expression ConvertCaseResultToDateTime(Expression value, QueryBinderContext context)
    {
        if (value is ConditionalExpression conditional)
        {
            return Expression.Condition(
                conditional.Test,
                ConvertCaseResultToDateTime(conditional.IfTrue, context),
                ConvertCaseResultToDateTime(conditional.IfFalse, context));
        }

        if (value is UnaryExpression { NodeType: ExpressionType.Convert } convert)
        {
            return ConvertCaseResultToDateTime(convert.Operand, context);
        }

        if (value is ConstantExpression { Value: null })
        {
            return Expression.Constant(null, typeof(DateTime?));
        }

        object constant = value is ConstantExpression literal ? literal.Value : ExpressionBinderHelper.ExtractParameterizedConstant(value);
        if (constant is not DateTimeOffset timestamp)
        {
            throw new ODataException(SRResources.CaseRequiresCompatibleResults);
        }

        object converted = EdmPrimitiveHelper.ConvertPrimitiveValue(timestamp, typeof(DateTime), context.QuerySettings.TimeZone);
        Expression dateTime = context.QuerySettings.EnableConstantParameterization
            ? LinqParameterContainer.Parameterize(typeof(DateTime), converted)
            : Expression.Constant(converted, typeof(DateTime));
        return Expression.Convert(dateTime, typeof(DateTime?));
    }

    // Returns the nullable common type, or null when every result is null.
    private static Type GetCaseResultType(Expression[] values, QueryBinderContext context)
    {
        // ODataLib can report Edm.Untyped for compatible values with different nullability.
        // Infer from the bound expressions to preserve their scalar CLR type for query providers.
        Type resultType = null;
        IODataTypeMapper mapper = context.Model.GetTypeMapper();
        foreach (Expression value in values)
        {
            if (value is ConstantExpression { Value: null })
            {
                continue;
            }

            Type valueType = Nullable.GetUnderlyingType(value.Type) ?? value.Type;
            IEdmTypeReference edmType = mapper.GetEdmTypeReference(context.Model, valueType);
            if (edmType is not { Definition.TypeKind: EdmTypeKind.Primitive or EdmTypeKind.Enum })
            {
                throw new ODataException(SRResources.CaseRequiresScalarResults);
            }

            if (resultType is null || resultType == valueType)
            {
                resultType = valueType;
                continue;
            }

            if (ExpressionBinderHelper.IsDateOrOffset(resultType) && ExpressionBinderHelper.IsDateOrOffset(valueType))
            {
                resultType = typeof(DateTime);
                continue;
            }

            int resultRank = GetCaseNumericRank(resultType);
            int valueRank = GetCaseNumericRank(valueType);
            if (resultRank is 0 || valueRank is 0)
            {
                throw new ODataException(SRResources.CaseRequiresCompatibleResults);
            }

            resultType = resultRank is <= 4 && valueRank is <= 4
                ? typeof(int)
                : resultRank >= valueRank ? resultType : valueType;
        }

        return resultType is null ? null : ExpressionBinderHelper.ToNullable(resultType);
    }

    private static int GetCaseNumericRank(Type type) => type.IsEnum ? 0 : Type.GetTypeCode(type) switch
    {
        TypeCode.Byte => 1,
        TypeCode.SByte => 2,
        TypeCode.Int16 => 3,
        TypeCode.Int32 => 4,
        TypeCode.Int64 => 5,
        TypeCode.Decimal => 6,
        TypeCode.Single => 7,
        TypeCode.Double => 8,
        _ => 0,
    };
}
