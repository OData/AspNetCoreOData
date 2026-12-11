//-----------------------------------------------------------------------------
// <copyright file="AggregationPropertyContainerTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using Microsoft.AspNetCore.OData.Query.Container;
using Microsoft.AspNetCore.OData.Query.Wrapper;
using Moq;
using Xunit;

namespace Microsoft.AspNetCore.OData.Tests.Query.Container
{

public class AggregationPropertyContainerTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(127)]
    public void ProjectionPreservesValuesAndOrderWithBalancedDepth(int count)
    {
        var properties = new List<NamedPropertyExpression>();
        for (int i = 0; i < count; i++)
        {
            properties.Add(new NamedPropertyExpression(Expression.Constant("P" + i), Expression.Constant(i, typeof(object))));
        }

        var expression = AggregationPropertyContainer.CreateNextNamedPropertyContainer(properties);
        if (count == 0)
        {
            Assert.Null(expression);
            return;
        }

        var container = Expression.Lambda<Func<AggregationPropertyContainer>>(expression).Compile()();
        var values = container.ToDictionary(new IdentityPropertyMapper());
        Assert.Equal(Enumerable.Range(0, count).Reverse().Select(i => "P" + i), values.Keys);
        for (int i = 0; i < count; i++)
        {
            Assert.Equal(i, values["P" + i]);
            var parameter = Expression.Parameter(typeof(AggregationPropertyContainer), "container");
            var access = AggregationPropertyContainer.CreatePropertyAccess(parameter, i, count);
            var read = Expression.Lambda<Func<AggregationPropertyContainer, object>>(Expression.Property(access, "Value"), parameter).Compile();
            Assert.Equal(i, read(container));
        }

        var pending = new Stack<KeyValuePair<MemberInitExpression, int>>();
        pending.Push(new KeyValuePair<MemberInitExpression, int>(Assert.IsType<MemberInitExpression>(expression), 1));
        int depth = 0;
        while (pending.Count != 0)
        {
            var node = pending.Pop();
            depth = Math.Max(depth, node.Value);
            foreach (var binding in node.Key.Bindings.OfType<MemberAssignment>())
            {
                if (binding.Expression is MemberInitExpression child)
                {
                    pending.Push(new KeyValuePair<MemberInitExpression, int>(child, node.Value + 1));
                }
            }
        }

        int maximumDepth = 0;
        for (int remaining = count; remaining != 0; remaining /= 2)
        {
            maximumDepth++;
        }

        Assert.True(depth <= maximumDepth, $"Depth {depth} exceeds {maximumDepth} for {count} properties.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(511)]
    public void EnumeratedPropertyAccessesMatchIndexedAccessesAndShareEdges(int count)
    {
        ParameterExpression container = Expression.Parameter(typeof(AggregationPropertyContainer), "container");
        Expression[] accesses = AggregationPropertyContainer.EnumeratePropertyAccesses(container, count).ToArray();

        Assert.Equal(count, accesses.Length);
        var edges = new HashSet<Expression>();
        for (int position = 0; position < accesses.Length; position++)
        {
            Expression expected = AggregationPropertyContainer.CreatePropertyAccess(container, count - position - 1, count);
            Assert.Equal(expected.Type, accesses[position].Type);
            Assert.Equal(expected.ToString(), accesses[position].ToString());

            Expression current = accesses[position];
            while (current != container)
            {
                if (current is UnaryExpression conversion)
                {
                    current = conversion.Operand;
                    continue;
                }

                MemberExpression edge = Assert.IsAssignableFrom<MemberExpression>(current);
                Assert.True(edge.Member.Name == "Next" || edge.Member.Name == "Next1");
                edges.Add(edge);
                current = edge.Expression;
            }
        }

        Assert.Equal(Math.Max(0, count - 1), edges.Count);
    }

    [Fact]
    public void EnumeratedPropertyAccessesCompileMixedValuesAndKeepEnumeratorStateIndependent()
    {
        var properties = new List<NamedPropertyExpression>();
        object[] expected = new object[17];
        for (int i = 0; i < expected.Length; i++)
        {
            Expression value;
            if (i % 4 == 0)
            {
                expected[i] = new GroupByWrapper { Container = new AggregationPropertyContainer { Name = "Child", Value = i } };
                value = Expression.Constant(expected[i], typeof(GroupByWrapper));
            }
            else if (i % 4 == 1)
            {
                expected[i] = DBNull.Value;
                value = Expression.Constant(DBNull.Value, typeof(object));
            }
            else if (i % 4 == 2)
            {
                value = Expression.Constant(null, typeof(object));
            }
            else
            {
                expected[i] = i;
                value = Expression.Constant(i, typeof(object));
            }

            properties.Add(new NamedPropertyExpression(Expression.Constant("P" + i), value));
        }

        Expression initializer = AggregationPropertyContainer.CreateNextNamedPropertyContainer(properties);
        AggregationPropertyContainer runtimeContainer = Expression.Lambda<Func<AggregationPropertyContainer>>(initializer).Compile()();
        ParameterExpression parameter = Expression.Parameter(typeof(AggregationPropertyContainer), "container");
        IEnumerable<Expression> enumerable = AggregationPropertyContainer.EnumeratePropertyAccesses(parameter, expected.Length);
        using (IEnumerator<Expression> first = enumerable.GetEnumerator())
        using (IEnumerator<Expression> second = enumerable.GetEnumerator())
        {
            Assert.True(first.MoveNext());
            Assert.True(first.MoveNext());
            Assert.True(second.MoveNext());
            Assert.Equal(AggregationPropertyContainer.CreatePropertyAccess(parameter, 15, 17).ToString(), first.Current.ToString());
            Assert.Equal(AggregationPropertyContainer.CreatePropertyAccess(parameter, 16, 17).ToString(), second.Current.ToString());
            Assert.NotSame(first.Current, second.Current);
        }

        IEnumerator<Expression> early = enumerable.GetEnumerator();
        Assert.True(early.MoveNext());
        early.Dispose();

        Expression[] accesses = enumerable.ToArray();
        Assert.Equal(expected.Length, accesses.Length);
        for (int position = 0; position < accesses.Length; position++)
        {
            Expression value = Expression.Property(
                Expression.Convert(accesses[position], typeof(AggregationPropertyContainer)),
                "Value");
            object actual = Expression.Lambda<Func<AggregationPropertyContainer, object>>(value, parameter).Compile()(runtimeContainer);
            object expectedValue = expected[expected.Length - position - 1];
            if (expectedValue is GroupByWrapper)
            {
                Assert.Same(expectedValue, actual);
            }
            else
            {
                Assert.Equal(expectedValue, actual);
            }
        }
    }

    [Fact]
    public void ProjectionPreservesNestedAndNullValuesAcrossBranches()
    {
        var properties = new List<NamedPropertyExpression>();
        for (int i = 0; i < 15; i++)
        {
            Expression value = i % 3 == 0 ? Expression.Constant(new GroupByWrapper { Container = new AggregationPropertyContainer { Name = "Child", Value = i } }) : Expression.Constant(i % 3 == 1 ? DBNull.Value : null, typeof(object));
            properties.Add(new NamedPropertyExpression(Expression.Constant("P" + i), value));
        }

        var expression = AggregationPropertyContainer.CreateNextNamedPropertyContainer(properties);
        var container = Expression.Lambda<Func<AggregationPropertyContainer>>(expression).Compile()();
        var values = container.ToDictionary(new IdentityPropertyMapper());
        Assert.Equal(15, values.Count);
        for (int i = 0; i < 15; i++)
        {
            if (i % 3 == 0)
            {
                Assert.Equal(i, Assert.IsType<GroupByWrapper>(values["P" + i]).Values["Child"]);
            }
            else
            {
                Assert.Null(values["P" + i]);
            }
        }
    }

    [Fact]
    public void ProjectionPreservesNullAndDuplicateNameBehavior()
    {
        var properties = new List<NamedPropertyExpression>
        {
            new NamedPropertyExpression(Expression.Constant("Null"), Expression.Constant(null, typeof(object))),
            new NamedPropertyExpression(Expression.Constant("DatabaseNull"), Expression.Constant(DBNull.Value, typeof(object))),
            new NamedPropertyExpression(Expression.Constant("Value"), Expression.Constant(7, typeof(object)))
        };
        var expression = AggregationPropertyContainer.CreateNextNamedPropertyContainer(properties);
        var container = Expression.Lambda<Func<AggregationPropertyContainer>>(expression).Compile()();
        var values = container.ToDictionary(new IdentityPropertyMapper());
        Assert.Null(values["Null"]);
        Assert.Null(values["DatabaseNull"]);
        Assert.Equal(7, values["Value"]);
        properties.Add(new NamedPropertyExpression(Expression.Constant("Value"), Expression.Constant(8, typeof(object))));
        expression = AggregationPropertyContainer.CreateNextNamedPropertyContainer(properties);
        container = Expression.Lambda<Func<AggregationPropertyContainer>>(expression).Compile()();
        Assert.Throws<ArgumentException>(() => container.ToDictionary(new IdentityPropertyMapper()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ProjectionPreservesCrossBranchFailureOrder(bool duplicateFirst)
    {
        string[] names = { "P0", duplicateFirst ? "" : "D", duplicateFirst ? "D" : "", null, "D", "P5", "P6" };
        var properties = new List<NamedPropertyExpression>();
        for (int i = 0; i < names.Length; i++)
        {
            object value = i == 6 ? DBNull.Value : i == 5 ? null : (object)i;
            properties.Add(new NamedPropertyExpression(Expression.Constant(names[i], typeof(string)), Expression.Constant(value, typeof(object))));
        }

        Expression expression = AggregationPropertyContainer.CreateNextNamedPropertyContainer(properties);
        AggregationPropertyContainer container = Expression.Lambda<Func<AggregationPropertyContainer>>(expression).Compile()();
        var visited = new List<string>();
        var mapper = new Mock<IPropertyMapper>();
        mapper.Setup(item => item.MapProperty(It.IsAny<string>())).Returns((string name) =>
        {
            visited.Add(name);
            return name;
        });
        var partial = new Dictionary<string, object> { { "Seed", 42 } };
        if (duplicateFirst)
        {
            Assert.Throws<ArgumentException>(() => container.ToDictionaryCore(partial, mapper.Object, true));
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => container.ToDictionaryCore(partial, mapper.Object, true));
        }

        Assert.Equal(new[] { "P6", "P5", "D", duplicateFirst ? "D" : "" }, visited);
        Assert.Equal(4, partial.Count);
        Assert.Equal(42, partial["Seed"]);
        Assert.Null(partial["P6"]);
        Assert.Null(partial["P5"]);
        Assert.Equal(4, partial["D"]);
        Assert.False(partial.ContainsKey("P0"));
        container.Next1.Name = "P2";
        ((AggregationPropertyContainer)container.Next1.Next).Name = "P1";
        visited.Clear();
        Dictionary<string, object> recovered = container.ToDictionary(mapper.Object);
        Assert.Equal(new[] { "P6", "P5", "D", "P2", "P1", "P0" }, visited);
        Assert.Equal(6, recovered.Count);
        Assert.Null(recovered["P6"]);
        Assert.Null(recovered["P5"]);
        Assert.Equal(4, recovered["D"]);
        Assert.Equal(2, recovered["P2"]);
        Assert.Equal(1, recovered["P1"]);
        Assert.Equal(0, recovered["P0"]);
        Assert.Equal(4, partial.Count);
        Assert.Equal(4, partial["D"]);
    }
}
}
