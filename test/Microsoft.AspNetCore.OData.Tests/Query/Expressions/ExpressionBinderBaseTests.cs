//-----------------------------------------------------------------------------
// <copyright file="ExpressionBinderBaseTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Runtime.Serialization;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Query.Expressions;
using Microsoft.OData;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Microsoft.OData.UriParser;
using Xunit;
using TestModels = Microsoft.AspNetCore.OData.Tests.Models;

namespace Microsoft.AspNetCore.OData.Tests.Query.Expressions
{
    /// <summary>
    /// Tests to ExpressionBinderBase binder.
    /// </summary>
    public class ExpressionBinderBaseTests
    {
        [Theory]
        [InlineData("isof(Microsoft.AspNetCore.OData.Tests.Models.DerivedProduct)")]
        [InlineData("isof('Microsoft.AspNetCore.OData.Tests.Models.DerivedProduct')")]
        [InlineData("isof($it, Microsoft.AspNetCore.OData.Tests.Models.DerivedProduct)")]
        [InlineData("isof($it, 'Microsoft.AspNetCore.OData.Tests.Models.DerivedProduct')")]
        public void LegacyIsofBindsQuotedAndUnquotedStructuredTypes(string filter)
        {
            var builder = new ODataConventionModelBuilder();
            builder.EntitySet<TestModels.Product>("Products");
            builder.EntityType<TestModels.DerivedProduct>();
            var model = builder.GetEdmModel();
            var entitySet = model.EntityContainer.FindEntitySet("Products");
            var parser = new ODataQueryOptionParser(model, entitySet.EntityType(), entitySet, new Dictionary<string, string> { { "$filter", filter } });
            var node = Assert.IsType<SingleValueFunctionCallNode>(parser.ParseFilter().Expression);
            var parameter = Expression.Parameter(typeof(TestModels.Product), "$it");
            var binder = new MyExpressionBinder(model, new ODataQuerySettings()) { CurrentParameter = parameter };
            var expression = binder.BindSingleValueFunctionCallNode(node);
            var predicate = Expression.Lambda<Func<TestModels.Product, bool>>(expression, parameter).Compile();
            Assert.True(predicate(new TestModels.DerivedProduct()));
            Assert.False(predicate(new TestModels.Product()));
        }

        [Fact]
        public void RetrieveClrTypeForConstant_WorksForEnum()
        {
            var builder = new ODataConventionModelBuilder();
            builder.ComplexType<Address>();
            var model = builder.GetEdmModel();
            var enumType = model.SchemaElements.OfType<IEdmEnumType>().First();
            var enumTypeRef = new EdmEnumTypeReference(enumType, true);

            MyExpressionBinder binder = new MyExpressionBinder(model, new ODataQuerySettings());
            object enumValue = new ODataEnumValue("low");
            Type type = binder.RetrieveClrTypeForConstant(enumTypeRef, ref enumValue);
            Assert.NotNull(type);
            Assert.Equal(typeof(Level), type);
            Assert.Equal(Level.Low, enumValue);
        }

        public class Address
        {
            public Level Level { get; set; }
        }

        [DataContract(Name = "level")]
        public enum Level
        {
            [EnumMember(Value = "low")]
            Low,

            [EnumMember(Value = "veryhigh")]
            High
        }
    }

    public class MyExpressionBinder : ExpressionBinderBase
    {
        public MyExpressionBinder(IEdmModel model, ODataQuerySettings querySettings) : base(model, querySettings)
        {
        }

        internal ParameterExpression CurrentParameter { get; set; }

        protected override ParameterExpression Parameter => CurrentParameter ?? throw new NotImplementedException();

        public override Expression Bind(QueryNode node)
        {
            if (node is ResourceRangeVariableReferenceNode)
            {
                return Parameter;
            }

            throw new NotImplementedException();
        }
    }
}
