//-----------------------------------------------------------------------------
// <copyright file="QueryBinderTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using Microsoft.AspNetCore.OData.Edm;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Query.Container;
using Microsoft.AspNetCore.OData.Query.Expressions;
using Microsoft.AspNetCore.OData.Query.Wrapper;
using Microsoft.AspNetCore.OData.TestCommon;
using Microsoft.AspNetCore.OData.Tests.Commons;
using Microsoft.AspNetCore.OData.Tests.Models;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Microsoft.OData.UriParser;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Xunit;

namespace Microsoft.AspNetCore.OData.Tests.Query.Expressions;

/// <summary>
/// Tests to QueryBinder
/// </summary>
public class QueryBinderTests
{
    #region Create the model
    private static readonly IEdmModel TestModel = BuildAndGetEdmModel();
    #endregion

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

    public static TheoryDataSet<List<QueryNode>> BindSingleResourceFunctionCallNodeForEntityTypeCasting_Data
    {
        get
        {
            // Get the entity type for the Manager entity -> Manager is derived from Employee
            var managerType = GetEntityTypeFor("Microsoft.AspNetCore.OData.Tests.Models.Manager");

            // Create a ResourceRangeVariableReferenceNode for the Employee entity
            var employeeNode = CreateEmployeeRangeVariableReferenceNode();

            return new TheoryDataSet<List<QueryNode>>()
            {
                {
                    // Create a ConstantNode to cast Employee to Microsoft.AspNetCore.OData.Tests.Models.Manager
                    // This represents the quoted type parameter for cast function. For example: cast('Microsoft.AspNetCore.OData.Tests.Models.Manager')
                    new List<QueryNode>()
                    {
                        employeeNode,
                        new ConstantNode("Microsoft.AspNetCore.OData.Tests.Models.Manager")
                    }
                },
                {
                    // Create a SingleResourceCastNode to cast Employee to Microsoft.AspNetCore.OData.Tests.Models.Manager
                    // This represents the unquoted type parameter for cast function. For example: cast(Microsoft.AspNetCore.OData.Tests.Models.Manager)
                    new List<QueryNode>()
                    {
                        employeeNode,
                        new SingleResourceCastNode(employeeNode as SingleResourceNode, managerType)
                    }
                }
            };
        }
    }

    [Theory]
    [MemberData(nameof(BindSingleResourceFunctionCallNodeForEntityTypeCasting_Data))]
    public void BindSingleResourceFunctionCallNode_CastingEntityType_ReturnsExpression(List<QueryNode> parameters)
    {
        // Arrange
        var binder = new MyQueryBinder();

        // Create the type reference and navigation source
        var collectionNode = MockCollectionResourceNode.CreateFakeNodeForEmployee();

        // Create the SingleResourceFunctionCallNode
        var node = new SingleResourceFunctionCallNode("cast", parameters, collectionNode.ItemStructuredType, collectionNode.NavigationSource);

        var employeeType = GetEntityTypeFor("Microsoft.AspNetCore.OData.Tests.Models.Employee");

        // Create an instance of QueryBinderContext using the real model and settings
        Type clrType = TestModel.GetClrType(employeeType);
        var context = new QueryBinderContext(TestModel, new ODataQuerySettings(), clrType);

        // Get the entity type for the Manager entity -> Manager is derived from Employee
        var managerType = GetEntityTypeFor("Microsoft.AspNetCore.OData.Tests.Models.Manager");

        // Act
        Expression expression = binder.BindSingleResourceFunctionCallNode(node, context);

        // Assert
        Assert.NotNull(expression);
        // cast($it, 'Microsoft.AspNetCore.OData.Tests.Models.Manager') where $it is the Employee entity
        Assert.Equal("($it As Manager)", expression.ToString());
        Assert.Equal("Microsoft.AspNetCore.OData.Tests.Models.Manager", expression.Type.ToString());
        Assert.Equal(typeof(Manager), expression.Type);
        Assert.Equal(ExpressionType.TypeAs, expression.NodeType);
        Assert.Equal(employeeType.FullName(), (expression as UnaryExpression).Operand.Type.FullName);
        Assert.Equal(managerType.FullName(), (expression as UnaryExpression).Type.FullName);
    }

    public static TheoryDataSet<List<QueryNode>> BindSingleResourceFunctionCallNodeForPropertyCasting_Data
    {
        get
        {
            var workAddressType = GetEdmComplexTypeFor("Microsoft.AspNetCore.OData.Tests.Models.WorkAddress");

            // Create a ResourceRangeVariableReferenceNode for the Employee entity
            var employeeNode = CreateEmployeeRangeVariableReferenceNode();

            // Create a SingleComplexNode for the Location property of the Person entity
            var locationProperty = GetEdmPropertyFor("Microsoft.AspNetCore.OData.Tests.Models.Employee", "Location");
            var locationNode = new SingleComplexNode(employeeNode as SingleResourceNode, locationProperty);

            return new TheoryDataSet<List<QueryNode>>()
            {
                {
                    // Create a ConstantNode to cast Location to NS.WorkAddress
                    // This represents the quoted type parameter for cast function. For example: cast($it.Location, 'Microsoft.AspNetCore.OData.Tests.Models.WorkAddress')
                    new List<QueryNode>()
                    {
                        // First parameter is the Location property
                        locationNode, 
                        // Second parameter is the ConstantNode
                        new ConstantNode("Microsoft.AspNetCore.OData.Tests.Models.WorkAddress")
                    }
                },
                {
                    // Create a SingleResourceCastNode to cast Location to Microsoft.AspNetCore.OData.Tests.Models.WorkAddress
                    // This represents the unquoted type parameter for cast function. For example: cast($it.Location, Microsoft.AspNetCore.OData.Tests.Models.WorkAddress)
                    new List<QueryNode>()
                    {
                        locationNode,
                        new SingleResourceCastNode(locationNode, workAddressType)
                    }
                }
            };
        }
    }

    [Theory]
    [MemberData(nameof(BindSingleResourceFunctionCallNodeForPropertyCasting_Data))]
    public void BindSingleResourceFunctionCallNode_PropertyCasting_ReturnsExpression(List<QueryNode> parameters)
    {
        // Arrange
        var binder = new MyQueryBinder();

        // Create the type reference and navigation source
        var employeeType = GetEntityTypeFor("Microsoft.AspNetCore.OData.Tests.Models.Employee");
        var employeeTypeRef = GetEntityTypeReferenceFor(employeeType);
        var collectionNode = MockCollectionResourceNode.CreateFakeNodeForEmployee();

        var addressType = GetEdmComplexTypeFor("Microsoft.AspNetCore.OData.Tests.Models.Address");
        var workAddressType = GetEdmComplexTypeFor("Microsoft.AspNetCore.OData.Tests.Models.WorkAddress");

        // Create a ResourceRangeVariableReferenceNode for the Employee entity
        var rangeVariable = new ResourceRangeVariable("$it", employeeTypeRef, collectionNode);
        var employeeNode = new ResourceRangeVariableReferenceNode(rangeVariable.Name, rangeVariable) as SingleValueNode;

        // Create a SingleComplexNode for the Location property of the Person entity
        var locationProperty = GetEdmPropertyFor("Microsoft.AspNetCore.OData.Tests.Models.Employee", "Location");
        var locationNode = new SingleComplexNode(employeeNode as SingleResourceNode, locationProperty);

        // Create the SingleResourceFunctionCallNode
        var node = new SingleResourceFunctionCallNode("cast", parameters, collectionNode.ItemStructuredType, collectionNode.NavigationSource);

        // Create an instance of QueryBinderContext using the real model and settings
        Type clrType = TestModel.GetClrType(employeeType);
        var context = new QueryBinderContext(TestModel, new ODataQuerySettings(), clrType);

        // Act
        Expression expression = binder.BindSingleResourceFunctionCallNode(node, context);

        // Assert
        Assert.NotNull(expression);
        // cast($it.Location, 'Microsoft.AspNetCore.OData.Tests.Models.WorkAddress') where $it is the Employee entity
        Assert.Equal("($it.Location As WorkAddress)", expression.ToString());
        Assert.Equal("Microsoft.AspNetCore.OData.Tests.Models.WorkAddress", expression.Type.ToString());
        Assert.Equal("Location", ((expression as UnaryExpression).Operand as MemberExpression).Member.Name);
        Assert.Equal(typeof(WorkAddress), expression.Type);
        Assert.Equal(ExpressionType.TypeAs, expression.NodeType);
        Assert.Equal(workAddressType.FullName(), (expression as UnaryExpression).Type.FullName);
        Assert.Equal(addressType.FullName(), (expression as UnaryExpression).Operand.Type.FullName);
    }

    [Fact]
    public void BindSingleResourceFunctionCallNode_ThrowsNotSupported_ForNotAcceptParameterQueryNode()
    {
        // Arrange
        var binder = new MyQueryBinder();

        // Create the type reference and navigation source
        var employeeType = GetEntityTypeFor("Microsoft.AspNetCore.OData.Tests.Models.Employee");
        var employeeTypeRef = GetEntityTypeReferenceFor(employeeType);
        var collectionNode = MockCollectionResourceNode.CreateFakeNodeForEmployee();

        // Get the entity type for the Manager entity -> Manager is derived from Employee
        var managerType = GetEntityTypeFor("Microsoft.AspNetCore.OData.Tests.Models.Manager");

        // Create a ResourceRangeVariableReferenceNode for the Employee entity
        var rangeVariable = new ResourceRangeVariable("$it", employeeTypeRef, collectionNode);
        var employeeNode = new ResourceRangeVariableReferenceNode(rangeVariable.Name, rangeVariable) as SingleValueNode;

        // Create a SingleValuePropertyAccessNode for the EmployeeID property of the Person entity
        var employeeIDProperty = GetEdmPropertyFor("Microsoft.AspNetCore.OData.Tests.Models.Employee", "EmployeeID");
        var employeeIDNode = new SingleValuePropertyAccessNode(employeeNode, employeeIDProperty);

        // Create ConvertNode that is not SingleResourceNode or ConstantNode
        var edmTypeReference = EdmCoreModel.Instance.FindDeclaredType("Edm.Int32").ToEdmTypeReference(false);
        var convertNode = new ConvertNode(employeeIDNode, edmTypeReference);

        // Create the parameters list
        var parameters = new List<QueryNode>()
        {
            employeeNode, // First parameter is the Person entity,
            convertNode // Second parameter is the ConvertNode
        };

        // Create the SingleResourceFunctionCallNode
        var node = new SingleResourceFunctionCallNode("cast", parameters, collectionNode.ItemStructuredType, collectionNode.NavigationSource);

        // Create an instance of QueryBinderContext using the real model and settings
        Type clrType = TestModel.GetClrType(employeeType);
        var context = new QueryBinderContext(TestModel, new ODataQuerySettings(), clrType);

        // Act & Assert
        ExceptionAssert.Throws<NotSupportedException>(() => binder.BindSingleResourceFunctionCallNode(node, context),
            "Binding OData QueryNode of kind 'Convert' is not supported by 'BindSingleResourceCastFunctionCall'.");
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

    [Fact]
    public void GetFullPropertyPath_WithSingleComplexNode()
    {
        // Arrange
        Mock<IEdmStructuredTypeReference> structuredType = new Mock<IEdmStructuredTypeReference>();
        Mock<IEdmNavigationSource> navigationSource = new Mock<IEdmNavigationSource>();
        ResourceRangeVariable rangeVariable = new ResourceRangeVariable("$it", structuredType.Object, navigationSource.Object);
        ResourceRangeVariableReferenceNode source = new ResourceRangeVariableReferenceNode("$it", rangeVariable);

        Mock<IEdmComplexTypeReference> type = new Mock<IEdmComplexTypeReference>();

        Mock<IEdmProperty> property = new Mock<IEdmProperty>();
        property.Setup(p => p.Name).Returns("Address");
        property.Setup(p => p.PropertyKind).Returns(EdmPropertyKind.Structural);
        property.Setup(p => p.Type).Returns(type.Object);

        SingleComplexNode node = new SingleComplexNode(source, property.Object);

        // Act
        string fullPropertyPath = QueryBinder.GetFullPropertyPath(node);

        // Assert
        Assert.Equal("Address", fullPropertyPath);
    }

    [Fact]
    public void GetFullPropertyPath_WithSingleValuePropertyAccessNode()
    {
        // Arrange
        Mock<IEdmStructuredTypeReference> structuredType = new Mock<IEdmStructuredTypeReference>();
        Mock<IEdmNavigationSource> navigationSource = new Mock<IEdmNavigationSource>();
        ResourceRangeVariable rangeVariable = new ResourceRangeVariable("$it", structuredType.Object, navigationSource.Object);
        ResourceRangeVariableReferenceNode source = new ResourceRangeVariableReferenceNode("$it", rangeVariable);

        Mock<IEdmTypeReference> type = new Mock<IEdmTypeReference>();

        Mock<IEdmProperty> property = new Mock<IEdmProperty>();
        property.Setup(p => p.Name).Returns("ZipCode");
        property.Setup(p => p.PropertyKind).Returns(EdmPropertyKind.Structural);
        property.Setup(p => p.Type).Returns(type.Object);

        SingleValuePropertyAccessNode node = new SingleValuePropertyAccessNode(source, property.Object);

        // Act
        string fullPropertyPath = QueryBinder.GetFullPropertyPath(node);

        // Assert
        Assert.Equal("ZipCode", fullPropertyPath);
    }

    [Fact]
    public void GetFullPropertyPath_WithSingleNavigationNode()
    {
        // Arrange
        Mock<IEdmStructuredTypeReference> structuredType = new Mock<IEdmStructuredTypeReference>();
        Mock<IEdmNavigationSource> navigationSource = new Mock<IEdmNavigationSource>();
        ResourceRangeVariable rangeVariable = new ResourceRangeVariable("$it", structuredType.Object, navigationSource.Object);
        ResourceRangeVariableReferenceNode source = new ResourceRangeVariableReferenceNode("$it", rangeVariable);

        Mock<IEdmEntityTypeReference> type = new Mock<IEdmEntityTypeReference>();

        Mock<IEdmNavigationProperty> property = new Mock<IEdmNavigationProperty>();
        property.Setup(p => p.Name).Returns("Address");
        property.Setup(p => p.Type).Returns(type.Object);

        Mock<IEdmPathExpression> bindingPath = new Mock<IEdmPathExpression>();

        SingleNavigationNode node = new SingleNavigationNode(source, property.Object, bindingPath.Object);

        // Act
        string fullPropertyPath = QueryBinder.GetFullPropertyPath(node);

        // Assert
        Assert.Equal("Address", fullPropertyPath);
    }

    [Fact]
    public void GetFullPropertyPath_WithSingleValueOpenPropertyAccess()
    {
        // Arrange
        Mock<IEdmStructuredTypeReference> structuredType = new Mock<IEdmStructuredTypeReference>();
        Mock<IEdmNavigationSource> navigationSource = new Mock<IEdmNavigationSource>();
        ResourceRangeVariable rangeVariable = new ResourceRangeVariable("$it", structuredType.Object, navigationSource.Object);
        ResourceRangeVariableReferenceNode source = new ResourceRangeVariableReferenceNode("$it", rangeVariable);

        SingleValueOpenPropertyAccessNode node = new SingleValueOpenPropertyAccessNode(source, "ZipCode");

        // Act
        string fullPropertyPath = QueryBinder.GetFullPropertyPath(node);

        // Assert
        Assert.Equal("ZipCode", fullPropertyPath);
    }

    [Fact]
    public void GetFullPropertyPath_WithSingleValuePropertyAccessNodeInSingleComplexNode()
    {
        // Arrange
        Mock<IEdmStructuredTypeReference> structuredType = new Mock<IEdmStructuredTypeReference>();
        Mock<IEdmNavigationSource> navigationSource = new Mock<IEdmNavigationSource>();
        ResourceRangeVariable rangeVariable = new ResourceRangeVariable("$it", structuredType.Object, navigationSource.Object);
        ResourceRangeVariableReferenceNode source = new ResourceRangeVariableReferenceNode("$it", rangeVariable);

        Mock<IEdmComplexTypeReference> complexType = new Mock<IEdmComplexTypeReference>();

        Mock<IEdmProperty> complexProperty = new Mock<IEdmProperty>();
        complexProperty.Setup(p => p.Name).Returns("Address");
        complexProperty.Setup(p => p.PropertyKind).Returns(EdmPropertyKind.Structural);
        complexProperty.Setup(p => p.Type).Returns(complexType.Object);

        SingleComplexNode complexNode = new SingleComplexNode(source, complexProperty.Object);

        Mock<IEdmTypeReference> type = new Mock<IEdmTypeReference>();

        Mock<IEdmProperty> property = new Mock<IEdmProperty>();
        property.Setup(p => p.Name).Returns("ZipCode");
        property.Setup(p => p.PropertyKind).Returns(EdmPropertyKind.Structural);
        property.Setup(p => p.Type).Returns(type.Object);

        SingleValuePropertyAccessNode node = new SingleValuePropertyAccessNode(complexNode, property.Object);

        // Act
        string fullPropertyPath = QueryBinder.GetFullPropertyPath(node);

        // Assert
        Assert.Equal("Address\\ZipCode", fullPropertyPath);
    }

    [Fact]
    public void GetFullPropertyPath_WithSingleValueOpenPropertyAccessNodeInSingleComplexNode()
    {
        // Arrange
        Mock<IEdmStructuredTypeReference> structuredType = new Mock<IEdmStructuredTypeReference>();
        Mock<IEdmNavigationSource> navigationSource = new Mock<IEdmNavigationSource>();
        ResourceRangeVariable rangeVariable = new ResourceRangeVariable("$it", structuredType.Object, navigationSource.Object);
        ResourceRangeVariableReferenceNode source = new ResourceRangeVariableReferenceNode("$it", rangeVariable);

        Mock<IEdmComplexTypeReference> complexType = new Mock<IEdmComplexTypeReference>();

        Mock<IEdmProperty> complexProperty = new Mock<IEdmProperty>();
        complexProperty.Setup(p => p.Name).Returns("Address");
        complexProperty.Setup(p => p.PropertyKind).Returns(EdmPropertyKind.Structural);
        complexProperty.Setup(p => p.Type).Returns(complexType.Object);

        SingleComplexNode complexNode = new SingleComplexNode(source, complexProperty.Object);

        SingleValueOpenPropertyAccessNode node = new SingleValueOpenPropertyAccessNode(complexNode, "ZipCode");

        // Act
        string fullPropertyPath = QueryBinder.GetFullPropertyPath(node);

        // Assert
        Assert.Equal("Address\\ZipCode", fullPropertyPath);
    }
    #region ResourceConstantNode / CollectionConstantNode (ODL 9.0)

    [Fact]
    public void BindResourceConstantNode_ThrowsArgumentNull_ForInputs()
    {
        // Arrange
        QueryBinder binder = new MyQueryBinder();
        ResourceConstantNode node = new ResourceConstantNode(GetAddressTypeReference());

        // Act & Assert
        ExceptionAssert.ThrowsArgumentNull(() => binder.BindResourceConstantNode(null, null), "node");
        ExceptionAssert.ThrowsArgumentNull(() => binder.BindResourceConstantNode(node, null), "context");
    }

    [Fact]
    public void BindResourceConstantNode_ConstructsClrObject_FromProperties()
    {
        // Arrange
        QueryBinder binder = new MyQueryBinder();
        IEdmComplexTypeReference addressTypeRef = GetAddressTypeReference();
        ResourceConstantNode node = new ResourceConstantNode(addressTypeRef);
        node.Properties.Add(new KeyValuePair<string, QueryNode>("Street", Const("NE 24th St.", EdmCoreModel.Instance.GetString(true))));
        node.Properties.Add(new KeyValuePair<string, QueryNode>("City", Const("Redmond", EdmCoreModel.Instance.GetString(true))));
        node.Properties.Add(new KeyValuePair<string, QueryNode>("HouseNumber", Const(42, EdmCoreModel.Instance.GetInt32(false))));

        QueryBinderContext context = new QueryBinderContext(TestModel, new ODataQuerySettings(), typeof(Employee));

        // Act
        Expression expression = binder.BindResourceConstantNode(node, context);

        // Assert
        Assert.Equal(ExpressionType.MemberInit, expression.NodeType);
        Address address = (Address)Expression.Lambda(expression).Compile().DynamicInvoke();
        Assert.NotNull(address);
        Assert.Equal("NE 24th St.", address.Street);
        Assert.Equal("Redmond", address.City);
        Assert.Equal(42, address.HouseNumber);
    }

    [Fact]
    public void BindResourceConstantNode_BuildsDictionary_ForUntypedResourceLiteral()
    {
        // Arrange - an untyped resource literal (null ExpectedStructuredType) is materialized into a dictionary.
        QueryBinder binder = new MyQueryBinder();
        ResourceConstantNode node = new ResourceConstantNode(null);
        node.Properties.Add(new KeyValuePair<string, QueryNode>("Name", Const("John", EdmCoreModel.Instance.GetString(true))));
        node.Properties.Add(new KeyValuePair<string, QueryNode>("Age", Const(30, EdmCoreModel.Instance.GetInt32(false))));
        node.Properties.Add(new KeyValuePair<string, QueryNode>("@odata.type", Const("#Some.Type", EdmCoreModel.Instance.GetString(true))));

        QueryBinderContext context = new QueryBinderContext(TestModel, new ODataQuerySettings(), typeof(Employee));

        // Act
        Expression expression = binder.BindResourceConstantNode(node, context);

        // Assert - annotation keys (starting with '@') are excluded.
        Dictionary<string, object> values = (Dictionary<string, object>)Expression.Lambda(expression).Compile().DynamicInvoke();
        Assert.Equal(2, values.Count);
        Assert.Equal("John", values["Name"]);
        Assert.Equal(30, values["Age"]);
    }

    [Fact]
    public void BindCollectionConstantNode_BuildsListOfResources_FromItems()
    {
        // Arrange
        QueryBinder binder = new MyQueryBinder();
        IEdmComplexTypeReference addressTypeRef = GetAddressTypeReference();

        ResourceConstantNode first = new ResourceConstantNode(addressTypeRef);
        first.Properties.Add(new KeyValuePair<string, QueryNode>("City", Const("Redmond", EdmCoreModel.Instance.GetString(true))));

        ResourceConstantNode second = new ResourceConstantNode(addressTypeRef);
        second.Properties.Add(new KeyValuePair<string, QueryNode>("City", Const("Seattle", EdmCoreModel.Instance.GetString(true))));

        EdmCollectionTypeReference collectionTypeRef = new EdmCollectionTypeReference(new EdmCollectionType(addressTypeRef));
        CollectionConstantNode node = new CollectionConstantNode(collectionTypeRef);
        node.Items.Add(first);
        node.Items.Add(second);

        QueryBinderContext context = new QueryBinderContext(TestModel, new ODataQuerySettings(), typeof(Employee));

        // Act
        Expression expression = binder.BindCollectionConstantNode(node, context);

        // Assert
        List<Address> addresses = (List<Address>)Expression.Lambda(expression).Compile().DynamicInvoke();
        Assert.Equal(2, addresses.Count);
        Assert.Equal("Redmond", addresses[0].City);
        Assert.Equal("Seattle", addresses[1].City);
    }

    [Fact]
    public void BindCollectionConstantNode_BuildsEmptyListOfResources_ForEmptyItems()
    {
        // Arrange
        QueryBinder binder = new MyQueryBinder();
        IEdmComplexTypeReference addressTypeRef = GetAddressTypeReference();
        EdmCollectionTypeReference collectionTypeRef = new EdmCollectionTypeReference(new EdmCollectionType(addressTypeRef));
        CollectionConstantNode node = new CollectionConstantNode(collectionTypeRef);

        QueryBinderContext context = new QueryBinderContext(TestModel, new ODataQuerySettings(), typeof(Employee));

        // Act
        Expression expression = binder.BindCollectionConstantNode(node, context);

        // Assert
        List<Address> addresses = (List<Address>)Expression.Lambda(expression).Compile().DynamicInvoke();
        Assert.Empty(addresses);
    }

    [Fact]
    public void BindCollectionConstantNode_BuildsListOfPrimitives_FromConstantItems()
    {
        // Arrange
        QueryBinder binder = new MyQueryBinder();
        EdmCollectionTypeReference collectionTypeRef = new EdmCollectionTypeReference(new EdmCollectionType(EdmCoreModel.Instance.GetInt32(false)));
        CollectionConstantNode node = new CollectionConstantNode(collectionTypeRef);
        node.Items.Add(Const(1, EdmCoreModel.Instance.GetInt32(false)));
        node.Items.Add(Const(2, EdmCoreModel.Instance.GetInt32(false)));
        node.Items.Add(Const(3, EdmCoreModel.Instance.GetInt32(false)));

        QueryBinderContext context = new QueryBinderContext(TestModel, new ODataQuerySettings(), typeof(Employee));

        // Act
        Expression expression = binder.BindCollectionConstantNode(node, context);

        // Assert
        List<int> values = (List<int>)Expression.Lambda(expression).Compile().DynamicInvoke();
        Assert.Equal(new[] { 1, 2, 3 }, values);
    }

    [Fact]
    public void BindCollectionConstantNode_BuildsListWithMixedResourceAndNullItems()
    {
        // Arrange - Items contains a ResourceConstantNode and a null ConstantNode.
        QueryBinder binder = new MyQueryBinder();
        IEdmComplexTypeReference addressTypeRef = GetAddressTypeReference();

        ResourceConstantNode resource = new ResourceConstantNode(addressTypeRef);
        resource.Properties.Add(new KeyValuePair<string, QueryNode>("City", Const("Redmond", EdmCoreModel.Instance.GetString(true))));

        EdmCollectionTypeReference collectionTypeRef = new EdmCollectionTypeReference(new EdmCollectionType(addressTypeRef));
        CollectionConstantNode node = new CollectionConstantNode(collectionTypeRef);
        node.Items.Add(resource);
        node.Items.Add(new ConstantNode(null, "null", addressTypeRef));

        QueryBinderContext context = new QueryBinderContext(TestModel, new ODataQuerySettings(), typeof(Employee));

        // Act
        Expression expression = binder.BindCollectionConstantNode(node, context);

        // Assert
        List<Address> addresses = (List<Address>)Expression.Lambda(expression).Compile().DynamicInvoke();
        Assert.Equal(2, addresses.Count);
        Assert.Equal("Redmond", addresses[0].City);
        Assert.Null(addresses[1]);
    }

    [Fact]
    public void BindCollectionConstantNode_BuildsNestedListOfCollections_FromNestedItems()
    {
        // Arrange - Items contains nested CollectionConstantNode instances (collection of collections).
        QueryBinder binder = new MyQueryBinder();
        IEdmTypeReference int32 = EdmCoreModel.Instance.GetInt32(false);
        EdmCollectionTypeReference innerCollectionTypeRef = new EdmCollectionTypeReference(new EdmCollectionType(int32));
        EdmCollectionTypeReference outerCollectionTypeRef = new EdmCollectionTypeReference(new EdmCollectionType(innerCollectionTypeRef));

        CollectionConstantNode inner1 = new CollectionConstantNode(innerCollectionTypeRef);
        inner1.Items.Add(Const(1, int32));
        inner1.Items.Add(Const(2, int32));

        CollectionConstantNode inner2 = new CollectionConstantNode(innerCollectionTypeRef);
        inner2.Items.Add(Const(3, int32));

        CollectionConstantNode outer = new CollectionConstantNode(outerCollectionTypeRef);
        outer.Items.Add(inner1);
        outer.Items.Add(inner2);

        QueryBinderContext context = new QueryBinderContext(TestModel, new ODataQuerySettings(), typeof(Employee));

        // Act
        Expression expression = binder.BindCollectionConstantNode(outer, context);

        // Assert - the outer list contains two inner integer lists.
        System.Collections.IList outerList = (System.Collections.IList)Expression.Lambda(expression).Compile().DynamicInvoke();
        Assert.Equal(2, outerList.Count);
        Assert.Equal(new[] { 1, 2 }, ((IEnumerable<int>)outerList[0]).ToArray());
        Assert.Equal(new[] { 3 }, ((IEnumerable<int>)outerList[1]).ToArray());
    }

    [Fact]
    public void BindCollectionConstantNode_BuildsHeterogeneousList_ForUntypedCollectionWithMixedItemKinds()
    {
        // Arrange - an untyped collection literal such as [1, {"Name":"John"}, [2, 3]] whose Items contain a
        // ConstantNode, a ResourceConstantNode and a nested CollectionConstantNode.
        QueryBinder binder = new MyQueryBinder();
        IEdmTypeReference int32 = EdmCoreModel.Instance.GetInt32(false);

        ResourceConstantNode resource = new ResourceConstantNode(null);
        resource.Properties.Add(new KeyValuePair<string, QueryNode>("Name", Const("John", EdmCoreModel.Instance.GetString(true))));

        EdmCollectionTypeReference innerCollectionTypeRef = new EdmCollectionTypeReference(new EdmCollectionType(int32));
        CollectionConstantNode inner = new CollectionConstantNode(innerCollectionTypeRef);
        inner.Items.Add(Const(2, int32));
        inner.Items.Add(Const(3, int32));

        EdmCollectionTypeReference untypedCollectionTypeRef = new EdmCollectionTypeReference(new EdmCollectionType(EdmCoreModel.Instance.GetUntyped()));
        CollectionConstantNode node = new CollectionConstantNode(untypedCollectionTypeRef);
        node.Items.Add(Const(1, int32));
        node.Items.Add(resource);
        node.Items.Add(inner);

        QueryBinderContext context = new QueryBinderContext(TestModel, new ODataQuerySettings(), typeof(Employee));

        // Act
        Expression expression = binder.BindCollectionConstantNode(node, context);

        // Assert
        System.Collections.IList list = (System.Collections.IList)Expression.Lambda(expression).Compile().DynamicInvoke();
        Assert.Equal(3, list.Count);
        Assert.Equal(1, list[0]);
        Dictionary<string, object> dictionary = Assert.IsType<Dictionary<string, object>>(list[1]);
        Assert.Equal("John", dictionary["Name"]);
        Assert.Equal(new[] { 2, 3 }, ((IEnumerable<int>)list[2]).ToArray());
    }

    private static IEdmComplexTypeReference GetAddressTypeReference()
    {
        IEdmComplexType addressType = GetEdmComplexTypeFor("Microsoft.AspNetCore.OData.Tests.Models.Address");
        Assert.NotNull(addressType);
        return new EdmComplexTypeReference(addressType, true);
    }

    private static ConstantNode Const(object value, IEdmTypeReference typeReference)
    {
        return new ConstantNode(value, value?.ToString(), typeReference);
    }

    #endregion

    private static SingleValueNode CreateEmployeeRangeVariableReferenceNode()
    {
        // Create the type reference and navigation source
        var employeeType = GetEntityTypeFor("Microsoft.AspNetCore.OData.Tests.Models.Employee");
        var employeeTypeRef = GetEntityTypeReferenceFor(employeeType);
        var collectionNode = MockCollectionResourceNode.CreateFakeNodeForEmployee();

        // Create a ResourceRangeVariableReferenceNode for the Employee entity
        var rangeVariable = new ResourceRangeVariable("$it", employeeTypeRef, collectionNode);
        return new ResourceRangeVariableReferenceNode(rangeVariable.Name, rangeVariable);
    }

    #region Helper methods
    public static IEdmEntityType GetEntityTypeFor(string entityQualifiedName)
    {
        return TestModel.FindDeclaredType(entityQualifiedName) as IEdmEntityType;
    }

    public static IEdmComplexType GetEdmComplexTypeFor(string complexTypeQualifiedName)
    {
        return TestModel.FindDeclaredType(complexTypeQualifiedName) as IEdmComplexType;
    }

    public static IEdmEntityTypeReference GetEntityTypeReferenceFor(IEdmEntityType entityType)
    {
        return new EdmEntityTypeReference(entityType, false);
    }

    public static IEdmProperty GetEdmPropertyFor(string entityQualifiedName, string propertyName)
    {
        return GetEntityTypeFor(entityQualifiedName).FindProperty(propertyName);
    }

    public static IEdmEntitySet GetEntitySetFor(string entityName)
    {
        return TestModel.EntityContainer.FindEntitySet(entityName);
    }

    private static IEdmModel BuildAndGetEdmModel()
    {
        var builder = new ODataConventionModelBuilder();
        builder.Namespace = "Microsoft.AspNetCore.OData.Tests.Models";
        builder.EntitySet<Employee>("Employees");
        builder.ComplexType<Address>();
        builder.ComplexType<WorkAddress>();
        builder.EntitySet<Manager>("Managers");

        return builder.GetEdmModel();
    }
    #endregion


    [Theory]
    [InlineData(0)]
    [InlineData(null)]
    public void MakeCustomFunctionCall_StaticMethod_ShouldCreateCorrectExpression(int? value)
    {
        // Arrange
        MethodInfo methodInfo = typeof(TestCustomFunctionCall).GetMethod(nameof(TestCustomFunctionCall.StaticCustomMethod));
        Expression[] arguments = { Expression.Constant(value, typeof(int?)) };

        // Act
        Expression result = ExpressionBinderHelper.MakeCustomFunctionCall(methodInfo, arguments);

        // Assert
        Assert.NotNull(result);
        Assert.IsAssignableFrom<MethodCallExpression>(result);
        var methodCall = (MethodCallExpression)result;
        Assert.Equal(methodInfo, methodCall.Method);
        Assert.Equal(arguments, methodCall.Arguments);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(null)]
    public void MakeCustomFunctionCall_InstanceMethod_ShouldCreateCorrectExpression(int? value)
    {
        // Arrange
        MethodInfo methodInfo = typeof(TestCustomFunctionCall).GetMethod(nameof(TestCustomFunctionCall.InstanceCustomMethod));
        Expression instance = Expression.Constant(new TestCustomFunctionCall());
        Expression[] arguments = { instance, Expression.Constant(value, typeof(int?)) };

        // Act
        Expression result = ExpressionBinderHelper.MakeCustomFunctionCall(methodInfo, arguments);

        // Assert
        Assert.NotNull(result);
        Assert.IsAssignableFrom<MethodCallExpression>(result);
        var methodCall = (MethodCallExpression)result;
        Assert.Equal(methodInfo, methodCall.Method);
        Assert.Equal(arguments.Skip(1), methodCall.Arguments);
        Assert.Equal(instance, methodCall.Object);
    }
}


internal class TestCustomFunctionCall
{
    public static void StaticCustomMethod(int? x) { }
    public void InstanceCustomMethod(int? x) { }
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

#region Mock Single Entity Node
public class MockSingleEntityNode : SingleEntityNode
{
    private readonly IEdmEntityTypeReference entityTypeReference;
    private readonly IEdmEntitySetBase entitySet;

    public MockSingleEntityNode(IEdmEntityTypeReference entityTypeReference, IEdmEntitySetBase entitySet)
    {
        this.entityTypeReference = entityTypeReference;
        this.entitySet = entitySet;
    }

    public override IEdmTypeReference TypeReference
    {
        get { return this.entityTypeReference; }
    }

    public override IEdmNavigationSource NavigationSource
    {
        get { return this.entitySet; }
    }

    public override IEdmStructuredTypeReference StructuredTypeReference
    {
        get { return this.entityTypeReference; }
    }

    public override IEdmEntityTypeReference EntityTypeReference
    {
        get { return this.entityTypeReference; }
    }

    public static MockSingleEntityNode CreateFakeNodeForEmployee()
    {
        var employeeType = QueryBinderTests.GetEntityTypeFor("Microsoft.AspNetCore.OData.Tests.Models.Employee");
        return new MockSingleEntityNode(QueryBinderTests.GetEntityTypeReferenceFor(employeeType), QueryBinderTests.GetEntitySetFor("Employees"));
    }
}
#endregion

#region Mock Collection Resource Node
public class MockCollectionResourceNode : CollectionResourceNode
{
    private readonly IEdmStructuredTypeReference structuredTypeReference;
    private readonly IEdmNavigationSource navigationSource;
    private readonly IEdmTypeReference typeReference;
    private readonly IEdmCollectionTypeReference collectionTypeReference;

    public MockCollectionResourceNode(IEdmStructuredTypeReference structuredTypeReference, IEdmNavigationSource navigationSource, IEdmTypeReference typeReference)
    {
        this.structuredTypeReference = structuredTypeReference;
        this.navigationSource = navigationSource;
        this.typeReference = typeReference;
        this.collectionTypeReference = typeReference.AsCollection();
    }

    public override IEdmStructuredTypeReference ItemStructuredType => structuredTypeReference;

    public override IEdmNavigationSource NavigationSource => navigationSource;

    public override IEdmTypeReference ItemType => typeReference;

    public override IEdmCollectionTypeReference CollectionType => collectionTypeReference;

    public static MockCollectionResourceNode CreateFakeNodeForEmployee()
    {
        var singleEntityNode = MockSingleEntityNode.CreateFakeNodeForEmployee();
        return new MockCollectionResourceNode(
            singleEntityNode.EntityTypeReference, singleEntityNode.NavigationSource, singleEntityNode.EntityTypeReference);
    }
}
#endregion
