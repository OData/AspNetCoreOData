//-----------------------------------------------------------------------------
// <copyright file="QueryBinderTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using Microsoft.AspNetCore.OData.Edm;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Query.Container;
using Microsoft.AspNetCore.OData.TestCommon;
using Microsoft.AspNetCore.OData.Tests.Models;
using Microsoft.OData.ModelBuilder;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.AspNetCore.OData.Query.Expressions;
using Microsoft.AspNetCore.OData.Query.Wrapper;
using Microsoft.AspNetCore.OData.Tests.Commons;
using Microsoft.OData.Edm;
using Microsoft.OData.UriParser;
using Moq;
using Xunit;

namespace Microsoft.AspNetCore.OData.Tests.Query.Expressions
{
    /// <summary>
    /// Tests to QueryBinder
    /// </summary>
    public class QueryBinderTests
    {
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FlattenedMemberInitializersPreserveTypesAndProjectionReuse(bool legacy)
    {
        var input = Expression.Parameter(typeof(int), "input");
        var properties = new List<NamedPropertyExpression>();
        var expectedTypes = new Dictionary<string, Type>();
        var expectedValues = new Dictionary<string, object[]>();
        for (int i = 0; i < 16; i++)
        {
            string name = "P" + i;
            Expression value;
            if (i % 2 == 0)
            {
                Expression[] childValues =
                {
                    Expression.Add(input, Expression.Constant(i * 10)),
                    Expression.Convert(Expression.Add(input, Expression.Constant(i)), typeof(decimal)),
                    Expression.Constant(null, typeof(string)),
                    Expression.Negate(input)
                };
                object[][] childExpected =
                {
                    new object[] { 1 + i * 10, 2 + i * 10 },
                    new object[] { (decimal)(1 + i), (decimal)(2 + i) },
                    new object[] { null, null },
                    new object[] { -1, -2 }
                };
                var children = new List<NamedPropertyExpression>();
                for (int child = 0; child < childValues.Length; child++)
                {
                    string childName = "C" + child;
                    children.Add(new NamedPropertyExpression(Expression.Constant(childName), Expression.Convert(childValues[child], typeof(object))));
                    expectedTypes.Add(name + "\\" + childName, childValues[child].Type);
                    expectedValues.Add(name + "\\" + childName, childExpected[child]);
                }

                value = Expression.MemberInit(Expression.New(typeof(GroupByWrapper)), Expression.Bind(typeof(GroupByWrapper).GetProperty("GroupByContainer"), AggregationPropertyContainer.CreateNextNamedPropertyContainer(children)));
                expectedTypes.Add(name, typeof(GroupByWrapper));
            }
            else
            {
                value = Expression.Convert(Expression.Add(input, Expression.Constant(i * 100)), typeof(object));
                expectedTypes.Add(name, typeof(int));
                expectedValues.Add(name, new object[] { 1 + i * 100, 2 + i * 100 });
            }

            properties.Add(new NamedPropertyExpression(Expression.Constant(name), value));
        }

        var body = Expression.MemberInit(Expression.New(typeof(GroupByWrapper)), Expression.Bind(typeof(GroupByWrapper).GetProperty("Container"), AggregationPropertyContainer.CreateNextNamedPropertyContainer(properties)));
        var selector = Expression.Lambda<Func<int, GroupByWrapper>>(body, input);
        Func<int, GroupByWrapper> factory = selector.Compile();
        GroupByWrapper[] rows = { factory(1), factory(2) };
        Assert.NotSame(rows[0], rows[1]);
        for (int i = 0; i < 16; i += 2)
        {
            string name = "P" + i;
            expectedValues.Add(name, new[] { rows[0].Values[name], rows[1].Values[name] });
        }

        IQueryable<GroupByWrapper> query = new[] { 1, 2 }.AsQueryable().Select(selector).Where(wrapper => true);
        var parameter = Expression.Parameter(typeof(GroupByWrapper), "wrapper");
        var model = new EdmModel();
        var settings = new ODataQuerySettings { HandleNullPropagation = HandleNullPropagationOption.False };
        IDictionary<string, Expression> map;
        if (legacy)
        {
            var binder = new MyExpressionBinder(model, settings);
            binder.BaseQuery = query;
            map = binder.GetFlattenedProperties(parameter);
        }
        else
        {
            var context = new QueryBinderContext(model, settings, typeof(GroupByWrapper));
            map = QueryBinder.GetFlattenedProperties(parameter, context, query);
        }

        Assert.Equal(48, map.Count);
        Assert.Equal(expectedTypes.Keys.OrderBy(name => name), map.Keys.OrderBy(name => name));
        foreach (KeyValuePair<string, Type> expected in expectedTypes)
        {
            Assert.Equal(expected.Value, map[expected.Key].Type);
            var read = Expression.Lambda<Func<GroupByWrapper, object>>(Expression.Convert(map[expected.Key], typeof(object)), parameter).Compile();
            for (int row = 0; row < rows.Length; row++)
            {
                if (expected.Value == typeof(GroupByWrapper))
                {
                    Assert.Same(expectedValues[expected.Key][row], read(rows[row]));
                }
                else
                {
                    Assert.Equal(expectedValues[expected.Key][row], read(rows[row]));
                }
            }
        }

        var pending = new Stack<MemberInitExpression>();
        var bindingsByType = new Dictionary<Type, string[]>();
        pending.Push(body);
        int initializerCount = 0;
        while (pending.Count != 0)
        {
            MemberInitExpression node = pending.Pop();
            if (typeof(AggregationPropertyContainer).IsAssignableFrom(node.Type))
            {
                initializerCount++;
                string[] names = node.Bindings.Select(binding => binding.Member.Name).OrderBy(name => name).ToArray();
                if (bindingsByType.ContainsKey(node.Type))
                {
                    Assert.Equal(bindingsByType[node.Type], names);
                }
                else
                {
                    bindingsByType.Add(node.Type, names);
                }
            }

            foreach (MemberAssignment binding in node.Bindings.OfType<MemberAssignment>())
            {
                MemberInitExpression child = binding.Expression as MemberInitExpression;
                if (child != null)
                {
                    pending.Push(child);
                }
            }
        }

        Assert.Equal(48, initializerCount);
        Assert.Equal(6, bindingsByType.Count);
        var pairs = new Stack<Tuple<AggregationPropertyContainer, AggregationPropertyContainer>>();
        pairs.Push(Tuple.Create(rows[0].Container, rows[1].Container));
        int runtimeCount = 0;
        while (pairs.Count != 0)
        {
            Tuple<AggregationPropertyContainer, AggregationPropertyContainer> pair = pairs.Pop();
            Assert.NotNull(pair.Item1);
            Assert.NotNull(pair.Item2);
            Assert.NotSame(pair.Item1, pair.Item2);
            Assert.Equal(pair.Item1.Name, pair.Item2.Name);
            runtimeCount++;
            if (pair.Item1.Next != null)
            {
                pairs.Push(Tuple.Create((AggregationPropertyContainer)pair.Item1.Next, (AggregationPropertyContainer)pair.Item2.Next));
            }

            if (pair.Item1.Next1 != null)
            {
                pairs.Push(Tuple.Create(pair.Item1.Next1, pair.Item2.Next1));
            }

            GroupByWrapper nested = pair.Item1.Value as GroupByWrapper;
            if (nested != null)
            {
                GroupByWrapper other = Assert.IsType<GroupByWrapper>(pair.Item2.Value);
                Assert.NotSame(nested, other);
                pairs.Push(Tuple.Create(nested.GroupByContainer, other.GroupByContainer));
            }
        }

        Assert.Equal(48, runtimeCount);
    }

        [Fact]
        public void Bind_ThrowsArgumentNull_ForInputs()
        {
            // Arrange
            QueryBinder binder = new MyQueryBinder();
            QueryNode node = new Mock<QueryNode>().Object;

            // Act & Assert
            ExceptionAssert.ThrowsArgumentNull(() => binder.Bind(null, null), "node");
            ExceptionAssert.ThrowsArgumentNull(() => binder.Bind(node, null), "context");
        }

        [Fact]
        public void Bind_ThrowsNotSupported_ForNotAcceptNode()
        {
            // Arrange
            QueryBinder binder = new MyQueryBinder();
            Mock<QueryNode> node = new Mock<QueryNode>();
            node.Setup(c => c.Kind).Returns(QueryNodeKind.None);

            // Act & Assert
            ExceptionAssert.Throws<NotSupportedException>(() => binder.Bind(node.Object, new QueryBinderContext()),
                "Binding OData QueryNode of kind 'None' is not supported by 'QueryBinder'.");
        }

        [Fact]
        public void BindCollectionNode_ThrowsNotSupported_ForNotAcceptNode()
        {
            // Arrange
            QueryBinder binder = new MyQueryBinder();
            Mock<CollectionNode> node = new Mock<CollectionNode>();
            node.Setup(c => c.Kind).Returns(QueryNodeKind.None);

            // Act & Assert
            ExceptionAssert.Throws<NotSupportedException>(() => binder.BindCollectionNode(node.Object, new QueryBinderContext()),
                "Binding OData QueryNode of kind 'None' is not supported by 'QueryBinder'.");
        }

        [Fact]
        public void BindSingleValueNode_ThrowsNotSupported_ForNotAcceptNode()
        {
            // Arrange
            QueryBinder binder = new MyQueryBinder();
            Mock<SingleValueNode> node = new Mock<SingleValueNode>();
            node.Setup(c => c.Kind).Returns(QueryNodeKind.None);

            // Act & Assert
            ExceptionAssert.Throws<NotSupportedException>(() => binder.BindSingleValueNode(node.Object, new QueryBinderContext()),
                "Binding OData QueryNode of kind 'None' is not supported by 'QueryBinder'.");
        }

        [Fact]
        public void BindRangeVariable_ThrowsArgumentNull_ForInputs()
        {
            // Arrange
            QueryBinder binder = new MyQueryBinder();
            RangeVariable variable = new Mock<RangeVariable>().Object;

            // Act & Assert
            ExceptionAssert.ThrowsArgumentNull(() => binder.BindRangeVariable(null, null), "rangeVariable");
            ExceptionAssert.ThrowsArgumentNull(() => binder.BindRangeVariable(variable, null), "context");
        }

        [Fact]
        public void BindSingleResourceFunctionCallNode_ThrowsNotSupported_ForNotAcceptNode()
        {
            // Arrange
            QueryBinder binder = new MyQueryBinder();
            Mock<IEdmStructuredTypeReference> typeRef = new Mock<IEdmStructuredTypeReference>();
            Mock<IEdmNavigationSource> navSource = new Mock<IEdmNavigationSource>();
            SingleResourceFunctionCallNode node = new SingleResourceFunctionCallNode("anyUnknown", null, typeRef.Object, navSource.Object);

            // Act & Assert
            ExceptionAssert.Throws<NotSupportedException>(() => binder.BindSingleResourceFunctionCallNode(node, new QueryBinderContext()),
                "Unknown function 'anyUnknown'.");
        }

        [Fact]
        public void BindSingleValueFunctionCallNode_ThrowsArgumentNull_ForInputs()
        {
            // Arrange
            QueryBinder binder = new MyQueryBinder();
            Mock<IEdmType> type = new Mock<IEdmType>();
            type.Setup(t => t.TypeKind).Returns(EdmTypeKind.Primitive);
            Mock<IEdmTypeReference> typeRef = new Mock<IEdmTypeReference>();
            typeRef.Setup(t => t.Definition).Returns(type.Object);
            SingleValueFunctionCallNode node = new SingleValueFunctionCallNode("any", null, typeRef.Object);

            // Act & Assert
            ExceptionAssert.ThrowsArgumentNull(() => binder.BindSingleValueFunctionCallNode(null, null), "node");
            ExceptionAssert.ThrowsArgumentNull(() => binder.BindSingleValueFunctionCallNode(node, null), "context");
        }

        [Fact]
        public void GetDynamicSingleValuedPropertyContainer_ThrowsArgumentNull_ForNullArguments()
        {
            // Arrange
            Mock<SingleValueNode> singleValueNode = new Mock<SingleValueNode>();
            SingleValueOpenPropertyAccessNode node = new SingleValueOpenPropertyAccessNode(singleValueNode.Object, "dynamic");

            // Act & Assert
            ExceptionAssert.ThrowsArgumentNull(() => MyQueryBinder.GetDynamicPropertyContainerInternal((SingleValueOpenPropertyAccessNode)null, null), "openNode");
            ExceptionAssert.ThrowsArgumentNull(() => MyQueryBinder.GetDynamicPropertyContainerInternal(node, null), "context");
        }

        [Fact]
        public void GetDynamicSingleValuedPropertyContainer_ThrowsNotSupported_ForEdmTypeNotEntityTypeOrComplexType()
        {
            // Arrange
            Mock<IEdmType> type = new Mock<IEdmType>();
            type.Setup(t => t.TypeKind).Returns(EdmTypeKind.Primitive);
            Mock<IEdmTypeReference> typeRef = new Mock<IEdmTypeReference>();
            typeRef.Setup(t => t.Definition).Returns(type.Object);

            Mock<SingleValueNode> singleValueNode = new Mock<SingleValueNode>();
            singleValueNode.Setup(s => s.TypeReference).Returns(typeRef.Object);
            SingleValueOpenPropertyAccessNode node = new SingleValueOpenPropertyAccessNode(singleValueNode.Object, "dynamic");

            // Act & Assert
            ExceptionAssert.Throws<NotSupportedException>(() => MyQueryBinder.GetDynamicPropertyContainerInternal(node, new QueryBinderContext()),
                "Binding OData QueryNode of kind 'SingleValueOpenPropertyAccess' is not supported by 'QueryBinder'.");
        }

        [Fact]
        public void GetDynamicSingleValuedPropertyContainer_ThrowsNotSupported_ForNonOpenEdmType()
        {
            // Arrange
            Mock<IEdmEntityType> edmType = new Mock<IEdmEntityType>();
            edmType.Setup(t => t.TypeKind).Returns(EdmTypeKind.Entity);
            edmType.Setup(t => t.IsOpen).Returns(false);
            edmType.Setup(t => t.Namespace).Returns("Ns");
            edmType.Setup(t => t.Name).Returns("NonOpenEdmType");
            Mock<IEdmTypeReference> typeRef = new Mock<IEdmTypeReference>();
            typeRef.Setup(t => t.Definition).Returns(edmType.Object);

            Mock<SingleValueNode> singleValueNode = new Mock<SingleValueNode>();
            singleValueNode.Setup(s => s.TypeReference).Returns(typeRef.Object);
            SingleValueOpenPropertyAccessNode node = new SingleValueOpenPropertyAccessNode(singleValueNode.Object, "dynamic");

            // Act & Assert
            ExceptionAssert.Throws<NotSupportedException>(() => MyQueryBinder.GetDynamicPropertyContainerInternal(node, new QueryBinderContext()),
                "The type 'Ns.NonOpenEdmType' must be an open type. The dynamic properties container property is only expected on open types.");
        }

        [Fact]
        public void GetDynamicCollectionValuedPropertyContainer_ThrowsException_ForNullArguments()
        {
            // Arrange
            Mock<SingleValueNode> singleValueNode = new Mock<SingleValueNode>();
            CollectionOpenPropertyAccessNode node = new CollectionOpenPropertyAccessNode(singleValueNode.Object, "dynamic");

            // Act & Assert
            ExceptionAssert.ThrowsArgumentNull(() => MyQueryBinder.GetDynamicPropertyContainerInternal((CollectionOpenPropertyAccessNode)null, null), "openCollectionNode");
            ExceptionAssert.ThrowsArgumentNull(() => MyQueryBinder.GetDynamicPropertyContainerInternal(node, null), "context");
        }

        [Fact]
        public void GetDynamicCollectionValuedPropertyContainer_ThrowsNotSupported_ForEdmTypeNotEntityTypeOrComplexType()
        {
            // Arrange
            Mock<IEdmType> type = new Mock<IEdmType>();
            type.Setup(t => t.TypeKind).Returns(EdmTypeKind.Primitive);
            Mock<IEdmTypeReference> typeRef = new Mock<IEdmTypeReference>();
            typeRef.Setup(t => t.Definition).Returns(type.Object);

            Mock<SingleValueNode> singleValueNode = new Mock<SingleValueNode>();
            singleValueNode.Setup(s => s.TypeReference).Returns(typeRef.Object);
            CollectionOpenPropertyAccessNode node = new CollectionOpenPropertyAccessNode(singleValueNode.Object, "dynamic");

            // Act & Assert
            ExceptionAssert.Throws<NotSupportedException>(() => MyQueryBinder.GetDynamicPropertyContainerInternal(node, new QueryBinderContext()),
                "Binding OData QueryNode of kind 'CollectionOpenPropertyAccess' is not supported by 'QueryBinder'.");
        }

        [Fact]
        public void GetDynamicCollectionValuedPropertyContainer_ThrowsNotSupported_ForNonOpenEdmType()
        {
            // Arrange
            Mock<IEdmEntityType> edmType = new Mock<IEdmEntityType>();
            edmType.Setup(t => t.TypeKind).Returns(EdmTypeKind.Entity);
            edmType.Setup(t => t.IsOpen).Returns(false);
            edmType.Setup(t => t.Namespace).Returns("Ns");
            edmType.Setup(t => t.Name).Returns("NonOpenEdmType");
            Mock<IEdmTypeReference> typeRef = new Mock<IEdmTypeReference>();
            typeRef.Setup(t => t.Definition).Returns(edmType.Object);

            Mock<SingleValueNode> singleValueNode = new Mock<SingleValueNode>();
            singleValueNode.Setup(s => s.TypeReference).Returns(typeRef.Object);
            CollectionOpenPropertyAccessNode node = new CollectionOpenPropertyAccessNode(singleValueNode.Object, "dynamic");

            // Act & Assert
            ExceptionAssert.Throws<NotSupportedException>(() => MyQueryBinder.GetDynamicPropertyContainerInternal(node, new QueryBinderContext()),
                "The type 'Ns.NonOpenEdmType' must be an open type. The dynamic properties container property is only expected on open types.");
        }
    }

    public class MyQueryBinder : QueryBinder
    {
        internal static PropertyInfo GetDynamicPropertyContainerInternal(SingleValueOpenPropertyAccessNode openNode, QueryBinderContext context)
        {
            return GetDynamicPropertyContainer(openNode, context);
        }

        internal static PropertyInfo GetDynamicPropertyContainerInternal(CollectionOpenPropertyAccessNode openCollectionNode, QueryBinderContext context)
        {
            return GetDynamicPropertyContainer(openCollectionNode, context);
        }
    }
}
