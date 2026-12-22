//-----------------------------------------------------------------------------
// <copyright file="DeltaTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OData.Deltas;
using Microsoft.AspNetCore.OData.Formatter;
using Microsoft.AspNetCore.OData.TestCommon;
using Microsoft.AspNetCore.OData.Tests.Commons;
using Microsoft.AspNetCore.OData.Tests.Models;
using Microsoft.OData.Edm;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using Xunit;

namespace Microsoft.AspNetCore.OData.Tests.Deltas;

public class DeltaTest
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ApplyDynamicChanges_AllowsDictionaryPropertyClearedDuringMaterialization(bool put, bool clearProperty)
    {
        var delta = new Delta<OpenDeltaEntity>(typeof(OpenDeltaEntity), null, typeof(OpenDeltaEntity).GetProperty(nameof(OpenDeltaEntity.DynamicProperties)));
        var child = new Delta<AddressEntity>();
        child.TrySetPropertyValue("City", "Incoming");
        delta.TrySetPropertyValue("Office", child);
        var instance = delta.GetInstance();
        int clears = 0;
        var dictionary = new ClearingDynamicDictionary
        {
            ["Office"] = child,
            OnClear = () =>
            {
                clears++;
                if (clearProperty)
                {
                    instance.DynamicProperties = null;
                }
            }
        };
        instance.DynamicProperties = dictionary;

        var exception = Record.Exception(() =>
        {
            if (put)
            {
                delta.Put(instance);
            }
            else
            {
                delta.Patch(instance);
            }
        });

        Assert.Null(exception);
        Assert.Equal(put && !clearProperty ? 2 : 1, clears);
        Assert.Same(child.GetInstance(), dictionary["Office"]);
        Assert.Equal("Incoming", ((AddressEntity)dictionary["Office"]).City);
        if (clearProperty)
        {
            Assert.Null(instance.DynamicProperties);
        }
        else
        {
            Assert.Same(dictionary, instance.DynamicProperties);
        }

        instance.DynamicProperties = dictionary;
        dictionary.OnClear = null;
        child.TrySetPropertyValue("City", "Later");
        var target = new OpenDeltaEntity();
        if (put)
        {
            delta.Put(target);
        }
        else
        {
            delta.Patch(target);
        }

        Assert.Same(child.GetInstance(), target.DynamicProperties["Office"]);
        Assert.Equal("Later", ((AddressEntity)target.DynamicProperties["Office"]).City);
    }

    [Fact]
    public void Ctor_ThrowsArgumentNull_StructuralType()
    {
        ExceptionAssert.ThrowsArgumentNull(() => new Delta<Base>(structuralType: null), "structuralType");
    }

    [Fact]
    public void Ctor_ThrowsInvalidOperation_If_EntityType_IsNotAssignable_To_TEntityType()
    {
        ExceptionAssert.Throws<InvalidOperationException>(
            () => new Delta<Derived>(typeof(AnotherDerived)),
            "The actual entity type 'Microsoft.AspNetCore.OData.Tests.Deltas.DeltaTest+AnotherDerived' is not assignable to the expected type 'Microsoft.AspNetCore.OData.Tests.Deltas.DeltaTest+Derived'.");
    }

    [Fact]
    public void Can_Declare_A_Delta_Of_An_AbstractClass()
    {
        Delta<AbstractBase> abstractDelta = null;
        Assert.Null(abstractDelta);
    }

    public static IEnumerable<object[]> DeltaModelPropertyNamesData
    {
        get
        {
            MethodInfo getDefaultValue = typeof(DeltaTest).GetMethod("GetDefaultValue");

            IEnumerable<object[]> defaultValues = typeof(DeltaModel).GetProperties().Select(p => new[] { p.Name, getDefaultValue.MakeGenericMethod(p.PropertyType).Invoke(obj: null, parameters: null) });
            return defaultValues.Concat(new object[][]
            {
                new object[] { "StringProperty" , "42" },
                new object[] { "ComplexModelProperty", new ComplexModel { ComplexIntProperty = 42, ComplexNullableIntProperty = null } },
                new object[] { "CollectionProperty", new Collection<int> { 1, 2, 3 }}
            });
        }
    }

    [Fact]
    public async ValueTask BindAsync_ThrowsArgumentNull_ForInputs()
    {
        // Arrange & Act & Assert
        ArgumentNullException exception = await ExceptionAssert.ThrowsAsync<ArgumentNullException>(async () => await Delta<Base>.BindAsync(null, null), "httpContext", false, true);
        Assert.Equal("The parameter cannot be null. (Parameter 'httpContext')", exception.Message);

        // Arrange & Act & Assert
        HttpContext httpContext = new DefaultHttpContext();
        await ExceptionAssert.ThrowsAsync<ArgumentNullException>(async () => await Delta<Base>.BindAsync(httpContext, null));
        Assert.Equal("The parameter cannot be null. (Parameter 'parameter')", exception.Message);
    }

    [Fact]
    public void TryGetPropertyValue_ThrowsArgumentNull_original()
    {
        // Arrange & Act
        Delta<Base> delta = new Delta<Base>();
        ExceptionAssert.ThrowsArgumentNull(() => delta.TryGetPropertyValue(null, out _), "name");
    }

    [Fact]
    public void TryGetPropertyType_ThrowsArgumentNull_original()
    {
        // Arrange & Act
        Delta<Base> delta = new Delta<Base>();
        ExceptionAssert.ThrowsArgumentNull(() => delta.TryGetPropertyType(null, out _), "name");
    }

    [Fact]
    public void TryGetNestedPropertyValue_ThrowsArgumentNull_original()
    {
        // Arrange & Act
        Delta<Base> delta = new Delta<Base>();
        ExceptionAssert.ThrowsArgumentNull(() => delta.TryGetNestedPropertyValue(null, out _), "name");
    }

    [Theory]
    [MemberData(nameof(DeltaModelPropertyNamesData))]
    public void RoundTrip_Properties(string propertyName, object value)
    {
        Delta<DeltaModel> delta = new Delta<DeltaModel>();

        Assert.True(delta.TryGetPropertyType(propertyName, out _));

        Assert.True(delta.TrySetPropertyValue(propertyName, value));

        object retrievedValue;
        delta.TryGetPropertyValue(propertyName, out retrievedValue);
        Assert.Equal(value, retrievedValue);
    }

    [Fact]
    public void RoundTrip_Properties_InDynamicContainer()
    {
        // Arrange
        Type dynamicType = typeof(AddressWithDynamicContainer);
        PropertyInfo dynamicDictionaryPropertyinfo = dynamicType.GetProperty("Dynamics");
        Delta<AddressWithDynamicContainer> delta = new Delta<AddressWithDynamicContainer>(
            dynamicType, null, dynamicDictionaryPropertyinfo);

        // Act & Assert
        string propertyName = "DynamicPropertyName";
        Assert.False(delta.TryGetPropertyType(propertyName, out _));

        // Act & Assert
        object value = 42;
        Assert.True(delta.TrySetPropertyValue(propertyName, value));

        // Act & Assert
        object retrievedValue;
        delta.TryGetPropertyValue(propertyName, out retrievedValue);
        Assert.Equal(value, retrievedValue);
    }

    [Fact]
    public void TrySetPropertyValue_ThrowsArgumentNull_name()
    {
        // Arrange & Act
        Delta<CustomerEntity> delta = new Delta<CustomerEntity>();
        ExceptionAssert.ThrowsArgumentNull(() => delta.TrySetPropertyValue(null, "Invalid"), "name");
    }

    [Fact]
    public void TrySetPropertyValue_ReturnsTrue_AndTracksChange_WhenInt64ValueSetOnInt32Property()
    {
        // Arrange - simulates a boxed Int64 value arriving for an Int32 property (e.g. from JSON deserialization)
        Delta<DeltaModel> delta = new Delta<DeltaModel>();
        long int64Value = 42L;

        // Act
        bool result = delta.TrySetPropertyValue("IntProperty", int64Value);

        // Assert
        Assert.True(result, "TrySetPropertyValue should return true when an Int64 value can be coerced to the Int32 property type.");
        Assert.Contains("IntProperty", delta.GetChangedPropertyNames());
        delta.TryGetPropertyValue("IntProperty", out object retrievedValue);
        Assert.Equal(42, retrievedValue);
    }

    [Fact]
    public void TrySetPropertyValue_ReturnsTrue_AndTracksChange_WhenInt64ValueSetOnNullableInt32Property()
    {
        // Arrange - simulates a boxed Int64 value arriving for a nullable Int32 property
        Delta<DeltaModel> delta = new Delta<DeltaModel>();
        long int64Value = 42L;

        // Act
        bool result = delta.TrySetPropertyValue("NullableIntProperty", int64Value);

        // Assert
        Assert.True(result, "TrySetPropertyValue should return true when an Int64 value can be coerced to the nullable Int32 property type.");
        Assert.Contains("NullableIntProperty", delta.GetChangedPropertyNames());
        delta.TryGetPropertyValue("NullableIntProperty", out object retrievedValue);
        Assert.Equal((int?)42, retrievedValue);
    }

    [Fact]
    public void TrySetPropertyValue_ThrowsInvalidOperation_IfDynamicContainerWithoutSetter()
    {
        // Arrange
        Type dynamicType = typeof(AddressWithDynamicContainer);
        PropertyInfo dynamicDictionaryPropertyinfo = dynamicType.GetProperty("NonSetDynamics");
        Delta<AddressWithDynamicContainer> delta = new Delta<AddressWithDynamicContainer>(
            dynamicType, null, dynamicDictionaryPropertyinfo);

        // Act
        Action test = () => delta.TrySetPropertyValue("AnyDynamicName", 42);

        // Assert
        ExceptionAssert.Throws<InvalidOperationException>(test,
            "The dynamic dictionary property 'NonSetDynamics' of type 'Microsoft.AspNetCore.OData.Tests.Deltas.DeltaTest+AddressWithDynamicContainer' cannot be set. The dynamic property dictionary must have a setter.");
    }

    [Fact]
    public void CanGetChangedPropertyNames()
    {
        dynamic delta = new Delta<AddressEntity>();
        IDelta idelta = delta as IDelta;
        // modify in the way we expect the formatter too.
        idelta.TrySetPropertyValue("City", "Sammamish");
        Assert.Single(idelta.GetChangedPropertyNames());
        Assert.Equal("City", idelta.GetChangedPropertyNames().Single());
        Assert.Equal(4, idelta.GetUnchangedPropertyNames().Count());

        // read the property back
        object city;
        Assert.True(idelta.TryGetPropertyValue("City", out city));
        Assert.Equal("Sammamish", city);

        // modify the way people will through custom code
        delta.StreetAddress = "23213 NE 15th Ct";
        string[] mods = idelta.GetChangedPropertyNames().ToArray();
        Assert.Equal(2, mods.Length);
        Assert.Contains("StreetAddress", mods);
        Assert.Contains("City", mods);
        Assert.Equal("23213 NE 15th Ct", delta.StreetAddress);
        Assert.Equal(3, idelta.GetUnchangedPropertyNames().Count());
    }

    [Fact]
    public void CanGetChangedNestedPropertyNames()
    {
        dynamic deltaCustomer = new Delta<CustomerEntity>();
        IDelta ideltaCustomer = deltaCustomer as IDelta;

        AddressEntity Address = new AddressEntity();
        Address.ID = 42;
        Address.StreetAddress = "23213 NE 15th Ct";
        Address.City = "Sammamish";
        Address.State = "WA";
        Address.ZipCode = 98074;

        // modify in the way we expect the formatter too.
        ideltaCustomer.TrySetPropertyValue("Address", Address);
        Assert.Single(ideltaCustomer.GetChangedPropertyNames());
        Assert.Equal("Address", ideltaCustomer.GetChangedPropertyNames().Single());
        Assert.Equal(3, ideltaCustomer.GetUnchangedPropertyNames().Count());

        // read the property back
        Assert.True(ideltaCustomer.TryGetPropertyValue("Address", out object address));
        Assert.Equal(Address, address);

        // read the instance
        CustomerEntity instance = deltaCustomer.GetInstance();
        Assert.Equal(Address, instance.Address);
    }

    [Fact]
    public void CanGetChangedNestedDeltaPropertyNames()
    {
        dynamic deltaCustomer = new Delta<CustomerEntity>();
        IDelta ideltaCustomer = deltaCustomer as IDelta;

        dynamic deltaAddress = new Delta<AddressEntity>();
        IDelta ideltaAddress = deltaAddress as IDelta;

        // modify
        ideltaAddress.TrySetPropertyValue("City", "Sammamish");
        ideltaAddress.TrySetPropertyValue("StreetAddress", "23213 NE 15th Ct");
        Assert.Equal(3, ideltaAddress.GetUnchangedPropertyNames().Count());
        string[] mods = ideltaAddress.GetChangedPropertyNames().ToArray();
        Assert.Equal(2, mods.Length);
        Assert.Contains("StreetAddress", mods);
        Assert.Contains("City", mods);
        Assert.Equal("23213 NE 15th Ct", deltaAddress.StreetAddress);
        Assert.Equal("Sammamish", deltaAddress.City);

        // read the property back
        Assert.True(ideltaAddress.TryGetPropertyValue("City", out var city));
        Assert.Equal("Sammamish", city);
        Assert.True(ideltaAddress.TryGetPropertyValue("StreetAddress", out var streetAddress));
        Assert.Equal("23213 NE 15th Ct", streetAddress);

        // modify the nested property
        ideltaCustomer.TrySetPropertyValue("Address", ideltaAddress);
        Assert.Single(ideltaCustomer.GetChangedPropertyNames());
        Assert.Equal("Address", ideltaCustomer.GetChangedPropertyNames().Single());
        Assert.Equal(3, ideltaCustomer.GetUnchangedPropertyNames().Count());

        // read the nested property back
        Assert.True(ideltaCustomer.TryGetPropertyValue("Address", out dynamic nestedAddress));
        Assert.IsAssignableFrom<Delta<AddressEntity>>(nestedAddress);
        Assert.Equal("Sammamish", nestedAddress.City);
        Assert.Equal("23213 NE 15th Ct", nestedAddress.StreetAddress);
    }

    [Fact]
    public void CannotGetChangedNestedDeltaPropertyNames()
    {
        dynamic deltaCustomer = new Delta<CustomerEntity>();
        IDelta ideltaCustomer = deltaCustomer as IDelta;

        AddressEntity address = new AddressEntity();

        // modify
        address.City = "Sammamish";
        address.StreetAddress = "23213 NE 15th Ct";

        // modify the nested property
        ideltaCustomer.TrySetPropertyValue("Address", address);
        Assert.Single(ideltaCustomer.GetChangedPropertyNames());
        Assert.Equal("Address", ideltaCustomer.GetChangedPropertyNames().Single());
        Assert.Equal(3, ideltaCustomer.GetUnchangedPropertyNames().Count());

        // read the not nested property back using legacy API
        Assert.True(ideltaCustomer.TryGetPropertyValue("Address", out dynamic deltaAddressEntity));
        Assert.IsAssignableFrom<AddressEntity>(deltaAddressEntity);
        AddressEntity addressEntity = deltaAddressEntity as AddressEntity;
        Assert.Equal("23213 NE 15th Ct", addressEntity.StreetAddress);
        Assert.Equal("Sammamish", addressEntity.City);

        // read the not nested property back using nested API
        Assert.False(deltaCustomer.TryGetNestedPropertyValue("Address", out dynamic deltaNestedAddress));
    }

    [Fact]
    public void CanGetChangedPropertyNamesButOnlyUpdatable()
    {
        dynamic delta = new Delta<AddressEntity>();
        IDelta idelta = delta as IDelta;
        // modify in the way we expect the formatter too.
        idelta.TrySetPropertyValue("City", "Sammamish");
        Assert.Single(idelta.GetChangedPropertyNames());
        Assert.Equal("City", idelta.GetChangedPropertyNames().Single());
        Assert.Equal(4, idelta.GetUnchangedPropertyNames().Count());

        // read the property back
        object city;
        Assert.True(idelta.TryGetPropertyValue("City", out city));
        Assert.Equal("Sammamish", city);

        // limit updatable properties
        delta.UpdatableProperties.Clear();
        delta.UpdatableProperties.Add("City");
        delta.UpdatableProperties.Add("StreetAddress");

        // modify the way people will through custom code
        delta.StreetAddress = "23213 NE 15th Ct";
        string[] mods = idelta.GetChangedPropertyNames().ToArray();
        Assert.Equal(2, mods.Length);
        Assert.Contains("StreetAddress", mods);
        Assert.Contains("City", mods);
        Assert.Equal("23213 NE 15th Ct", delta.StreetAddress);
        Assert.Empty(idelta.GetUnchangedPropertyNames());

        // try to modify an un-updatable property
        idelta.TrySetPropertyValue("State", "IA");
        mods = idelta.GetChangedPropertyNames().ToArray();
        Assert.Equal(2, mods.Length);
        Assert.Contains("StreetAddress", mods);
        Assert.Contains("City", mods);
        Assert.Null(delta.State);
        Assert.Empty(idelta.GetUnchangedPropertyNames());

        // limit a property that has been updated
        delta.UpdatableProperties.Remove("StreetAddress");
        mods = idelta.GetChangedPropertyNames().ToArray();
        Assert.Single(mods);
        Assert.Contains("City", mods);
        Assert.Null(delta.State);
        Assert.Empty(idelta.GetUnchangedPropertyNames());

        // enable a property that has not been updated
        delta.UpdatableProperties.Add("State");
        mods = idelta.GetChangedPropertyNames().ToArray();
        Assert.Single(mods);
        Assert.Contains("City", mods);
        Assert.Null(delta.State);
        Assert.Single(idelta.GetUnchangedPropertyNames());
        Assert.Equal("State", idelta.GetUnchangedPropertyNames().Single());

        // enable a property that doesn't exist
        delta.UpdatableProperties.Add("Bogus");
        mods = idelta.GetChangedPropertyNames().ToArray();
        Assert.Single(mods);
        Assert.Contains("City", mods);
        Assert.Null(delta.State);
        Assert.Single(idelta.GetUnchangedPropertyNames());
        Assert.Equal("State", idelta.GetUnchangedPropertyNames().Single());

        // set a property that doesn't exist
        Assert.False(delta.TrySetPropertyValue("Bogus", "Bad"));
        mods = idelta.GetChangedPropertyNames().ToArray();
        Assert.Single(mods);
        Assert.Contains("City", mods);
        Assert.Null(delta.State);
        Assert.Single(idelta.GetUnchangedPropertyNames());
        Assert.Equal("State", idelta.GetUnchangedPropertyNames().Single());
    }

    [Fact]
    public void CanReadUnmodifiedDefaultValuesFromDelta()
    {
        dynamic patch = new Delta<AddressEntity>();
        Assert.Equal(0, patch.ID);
        Assert.Null(patch.City);
        Assert.Null(patch.State);
        Assert.Null(patch.StreetAddress);
        Assert.Equal(0, patch.ZipCode);
    }

    [Fact]
    public void CannotSetNestedDeltaPropertyBadName()
    {
        dynamic deltaCustomer = new Delta<CustomerEntity>();
        IDelta ideltaCustomer = deltaCustomer as IDelta;

        dynamic deltaAddress = new Delta<AddressEntity>();
        IDelta ideltaAddress = deltaAddress as IDelta;

        // Nested Delta with bad name
        Assert.False(ideltaCustomer.TrySetPropertyValue("Bogus", ideltaAddress));

        // Nested Delta with good name, but not updatable
        deltaCustomer.UpdatableProperties.Clear();
        Assert.False(ideltaCustomer.TrySetPropertyValue("Address", ideltaAddress));
    }

    [Fact]
    public void CannotSetNestedDeltaPropertyNameTwice()
    {
        dynamic deltaCustomer = new Delta<CustomerEntity>();
        IDelta ideltaCustomer = deltaCustomer as IDelta;

        dynamic deltaAddress = new Delta<AddressEntity>();
        IDelta ideltaAddress = deltaAddress as IDelta;

        // modify the nested property
        ideltaCustomer.TrySetPropertyValue("Address", ideltaAddress);
        Assert.Single(ideltaCustomer.GetChangedPropertyNames());
        Assert.Equal("Address", ideltaCustomer.GetChangedPropertyNames().Single());
        Assert.Equal(3, ideltaCustomer.GetUnchangedPropertyNames().Count());

        // modify again
        Assert.False(ideltaCustomer.TrySetPropertyValue("Address", ideltaAddress));
    }

    [Fact]
    public void CanPatch()
    {
        AddressEntity original = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };

        dynamic delta = new Delta<AddressEntity>();
        delta.City = "Sammamish";
        delta.StreetAddress = "23213 NE 15th Ct";

        delta.Patch(original);
        // unchanged
        Assert.Equal(1, original.ID);
        Assert.Equal(98074, original.ZipCode);
        Assert.Equal("WA", original.State);
        // changed
        Assert.Equal("Sammamish", original.City);
        Assert.Equal("23213 NE 15th Ct", original.StreetAddress);
    }

    [Fact]
    public void CanPatch_OpenType()
    {
        // Arrange
        SimpleOpenAddress address = new SimpleOpenAddress
        {
            City = "City",
            Street = "Street",
            Properties = new Dictionary<string, object>
            {
                { "IntProp", 9 },
                { "ListProp", new List<int> {1, 2, 3} }
            }
        };

        PropertyInfo propertyInfo = typeof(SimpleOpenAddress).GetProperty("Properties");
        Delta<SimpleOpenAddress> delta = new Delta<SimpleOpenAddress>(typeof(SimpleOpenAddress), null, propertyInfo);
        delta.TrySetPropertyValue("City", "ChangedCity");
        delta.TrySetPropertyValue("IntProp", 1);

        // Act
        delta.Patch(address);

        // Assert
        // unchanged
        Assert.Equal("Street", address.Street);
        Assert.Equal(new List<int> { 1, 2, 3 }, address.Properties["ListProp"]);

        // changed
        Assert.Equal("ChangedCity", address.City);
        Assert.Equal(1, address.Properties["IntProp"]);
    }

    [Fact]
    public void CanPatchNestedProperty()
    {
        AddressEntity originalAddress = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };
        CustomerEntity originalCustomer = new CustomerEntity { ID = 7, FirstName = "Bob", LastName = "Smith", Address = originalAddress };

        dynamic deltaCustomer = new Delta<CustomerEntity>();

        dynamic deltaAddress = new Delta<AddressEntity>();
        deltaAddress.City = "Sammamish";
        deltaAddress.StreetAddress = "23213 NE 15th Ct";

        deltaCustomer.Address = deltaAddress;

        deltaCustomer.Patch(originalCustomer);
        // unchanged
        Assert.Equal(7, originalCustomer.ID);
        Assert.Equal("Bob", originalCustomer.FirstName);
        Assert.Equal("Smith", originalCustomer.LastName);
        Assert.Equal(1, originalCustomer.Address.ID);
        Assert.Equal(98074, originalCustomer.Address.ZipCode);
        Assert.Equal("WA", originalCustomer.Address.State);
        // changed
        Assert.Equal("Sammamish", originalCustomer.Address.City);
        Assert.Equal("23213 NE 15th Ct", originalCustomer.Address.StreetAddress);
    }

    [Fact]
    public void CanPatchNestedPropertyNullOriginal()
    {
        AddressEntity originalAddress = null;
        CustomerEntity originalCustomer = new CustomerEntity { ID = 7, FirstName = "Bob", LastName = "Smith", Address = originalAddress };

        dynamic deltaCustomer = new Delta<CustomerEntity>();

        dynamic deltaAddress = new Delta<AddressEntity>();
        deltaAddress.City = "Sammamish";
        deltaAddress.StreetAddress = "23213 NE 15th Ct";

        deltaCustomer.Address = deltaAddress;

        deltaCustomer.Patch(originalCustomer);
        // unchanged
        Assert.Equal(7, originalCustomer.ID);
        Assert.Equal("Bob", originalCustomer.FirstName);
        Assert.Equal("Smith", originalCustomer.LastName);
        Assert.Equal(0, originalCustomer.Address.ID);
        Assert.Equal(0, originalCustomer.Address.ZipCode);
        Assert.Null(originalCustomer.Address.State);
        // changed
        Assert.Equal("Sammamish", originalCustomer.Address.City);
        Assert.Equal("23213 NE 15th Ct", originalCustomer.Address.StreetAddress);
    }

    [Fact]
    public void Patch_DoesNotCopyNestedResource_WhenNestedPropertyRemovedFromUpdatableProperties()
    {
        // Arrange
        dynamic originalAddress = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };
        dynamic originalCustomer = new CustomerEntity { ID = 7, FirstName = "Bob", LastName = "Smith", Address = originalAddress };

        dynamic deltaCustomer = new Delta<CustomerEntity>();
        deltaCustomer.FirstName = "Alice";

        dynamic deltaAddress = new Delta<AddressEntity>();
        deltaAddress.City = "Sammamish";
        deltaAddress.StreetAddress = "23213 NE 15th Ct";
        deltaCustomer.Address = deltaAddress;

        deltaCustomer.UpdatableProperties.Remove("Address");

        // Act
        deltaCustomer.Patch(originalCustomer);

        // Assert - the nested resource is left exactly as it was
        Assert.Same(originalAddress, originalCustomer.Address);
        Assert.Equal(1, originalCustomer.Address.ID);
        Assert.Equal("Redmond", originalCustomer.Address.City);
        Assert.Equal("WA", originalCustomer.Address.State);
        Assert.Equal("21110 NE 44th St", originalCustomer.Address.StreetAddress);
        Assert.Equal(98074, originalCustomer.Address.ZipCode);

        // Assert - properties still in the list are applied
        Assert.Equal("Alice", originalCustomer.FirstName);
        Assert.Equal("Smith", originalCustomer.LastName);
    }

    [Theory]
    [InlineData(false, true, "remove")]
    [InlineData(true, true, "remove")]
    [InlineData(false, false, "remove")]
    [InlineData(true, false, "remove")]
    [InlineData(false, true, "clear")]
    [InlineData(true, true, "clear")]
    [InlineData(false, false, "clear")]
    [InlineData(true, false, "clear")]
    [InlineData(false, true, "multiple")]
    [InlineData(true, true, "multiple")]
    [InlineData(false, true, "readd")]
    [InlineData(true, true, "readd")]
    [InlineData(false, true, "default")]
    [InlineData(true, true, "default")]
    public void ApplyNestedChanges_HonorsCurrentChildProperties(bool put, bool nullChild, string mode)
    {
        var original = new CustomerEntity { FirstName = "Original", Address = nullChild ? null : new AddressEntity { City = "Redmond", State = "OR", ZipCode = 1 } };
        var delta = new Delta<CustomerEntity>();
        var address = new Delta<AddressEntity>();
        Assert.True(delta.TrySetPropertyValue("FirstName", "Updated"));
        Assert.True(address.TrySetPropertyValue("City", "Sammamish"));
        Assert.True(address.TrySetPropertyValue("State", "WA"));
        Assert.True(address.TrySetPropertyValue("ZipCode", 98074));
        Assert.True(delta.TrySetPropertyValue("Address", address));
        if (mode == "clear")
        {
            address.UpdatableProperties.Clear();
        }
        else if (mode != "default")
        {
            address.UpdatableProperties.Remove("City");
            if (mode == "multiple")
            {
                address.UpdatableProperties.Remove("State");
            }
            else if (mode == "readd")
            {
                address.UpdatableProperties.Add("City");
            }
        }

        if (put)
        {
            delta.Put(original);
        }
        else
        {
            delta.Patch(original);
        }

        bool copyCity = mode == "default" || mode == "readd";
        Assert.Equal("Updated", original.FirstName);
        Assert.NotNull(original.Address);
        Assert.Equal(copyCity ? "Sammamish" : nullChild ? null : "Redmond", original.Address.City);
        Assert.Equal(mode == "clear" || mode == "multiple" ? nullChild ? null : "OR" : "WA", original.Address.State);
        Assert.Equal(mode == "clear" ? nullChild ? 0 : 1 : 98074, original.Address.ZipCode);
        Assert.Equal("Sammamish", address.GetInstance().City);
        if (nullChild && copyCity)
        {
            Assert.Same(address.GetInstance(), original.Address);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ApplyNestedChanges_PreservesValuesForReaddedNames(bool put)
    {
        var delta = new Delta<CustomerEntity>();
        var address = new Delta<AddressEntity>();
        address.TrySetPropertyValue("City", "Sammamish");
        address.TrySetPropertyValue("State", null);
        delta.TrySetPropertyValue("Address", address);
        address.UpdatableProperties.Remove("City");
        var first = new CustomerEntity();
        var second = new CustomerEntity();

        if (put)
        {
            delta.Put(first);
        }
        else
        {
            delta.Patch(first);
        }

        address.UpdatableProperties.Add("City");
        if (put)
        {
            delta.Put(second);
        }
        else
        {
            delta.Patch(second);
        }

        Assert.Null(first.Address.City);
        Assert.Null(first.Address.State);
        Assert.Equal("Sammamish", second.Address.City);
        Assert.Null(second.Address.State);
        Assert.NotSame(first.Address, second.Address);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ApplyNestedChanges_ExaminesDescendantsBeforeReusingAnInstance(bool put)
    {
        var delta = new Delta<DeepCompanyEntity>();
        var department = new Delta<DeepDepartmentEntity>();
        var location = new Delta<DeepLocationEntity>();
        location.TrySetPropertyValue("City", "Bellevue");
        location.TrySetPropertyValue("Building", "Building 42");
        department.TrySetPropertyValue("Location", location);
        delta.TrySetPropertyValue("Department", department);
        var first = new DeepCompanyEntity();
        delta.Patch(first);
        location.UpdatableProperties.Remove("Building");
        var second = new DeepCompanyEntity();

        if (put)
        {
            delta.Put(second);
        }
        else
        {
            delta.Patch(second);
        }

        Assert.Equal("Bellevue", second.Department.Location.City);
        Assert.Null(second.Department.Location.Building);
        Assert.Equal("Building 42", first.Department.Location.Building);
        Assert.Equal("Building 42", location.GetInstance().Building);
        Assert.NotSame(first.Department, second.Department);
        Assert.NotSame(first.Department.Location, second.Department.Location);
    }

    [Fact]
    public void ApplyNestedChanges_FiltersOnlyTheConfiguredChild()
    {
        var delta = new Delta<MultiAddressCustomerEntity>();
        var home = new Delta<AddressEntity>();
        var work = new Delta<AddressEntity>();
        home.TrySetPropertyValue("City", "Sammamish");
        home.TrySetPropertyValue("State", "WA");
        work.TrySetPropertyValue("City", "Bellevue");
        home.UpdatableProperties.Remove("City");
        delta.TrySetPropertyValue("HomeAddress", home);
        delta.TrySetPropertyValue("WorkAddress", work);
        var original = new MultiAddressCustomerEntity();

        delta.Patch(original);

        Assert.Null(original.HomeAddress.City);
        Assert.Equal("WA", original.HomeAddress.State);
        Assert.Equal("Bellevue", original.WorkAddress.City);
        Assert.Same(work.GetInstance(), original.WorkAddress);
    }

    [Fact]
    public void ApplyNestedChanges_PreservesTheDerivedChildType()
    {
        var delta = new Delta<CustomerEntity>();
        var address = new Delta<AddressEntity>(typeof(DerivedAddressEntity));
        address.TrySetPropertyValue("City", "Sammamish");
        address.TrySetPropertyValue("Region", "Northwest");
        address.UpdatableProperties.Remove("City");
        delta.TrySetPropertyValue("Address", address);
        var original = new CustomerEntity();

        delta.Patch(original);

        var result = Assert.IsType<DerivedAddressEntity>(original.Address);
        Assert.Null(result.City);
        Assert.Equal("Northwest", result.Region);
    }

    [Theory]
    [InlineData(false, false, "scalar")]
    [InlineData(true, false, "scalar")]
    [InlineData(false, true, "scalar")]
    [InlineData(true, true, "scalar")]
    [InlineData(false, false, "null")]
    [InlineData(true, false, "null")]
    [InlineData(false, true, "null")]
    [InlineData(true, true, "null")]
    [InlineData(false, false, "object")]
    [InlineData(true, false, "object")]
    [InlineData(false, true, "object")]
    [InlineData(true, true, "object")]
    [InlineData(false, false, "delta")]
    [InlineData(true, false, "delta")]
    [InlineData(false, true, "delta")]
    [InlineData(true, true, "delta")]
    [InlineData(false, false, "custom")]
    [InlineData(true, false, "custom")]
    [InlineData(false, true, "custom")]
    [InlineData(true, true, "custom")]
    [InlineData(false, false, "readd")]
    [InlineData(true, false, "readd")]
    [InlineData(false, true, "readd")]
    [InlineData(true, true, "readd")]
    public void ApplyDynamicChanges_HonorsBackingDictionaryReplacements(bool put, bool afterMaterialization, string mode)
    {
        PropertyInfo dynamicProperty = typeof(OpenDeltaEntity).GetProperty(nameof(OpenDeltaEntity.DynamicProperties));
        var delta = new Delta<OpenDeltaEntity>(typeof(OpenDeltaEntity), null, dynamicProperty);
        var originalChild = new Delta<AddressEntity>();
        var sibling = new Delta<AddressEntity>();
        originalChild.TrySetPropertyValue("City", "Stale");
        originalChild.TrySetPropertyValue("State", "Stale state");
        sibling.TrySetPropertyValue("City", "Restricted sibling");
        sibling.TrySetPropertyValue("State", "Sibling state");
        sibling.UpdatableProperties.Remove("City");
        delta.TrySetPropertyValue("Office", originalChild);
        delta.TrySetPropertyValue("Sibling", sibling);
        delta.TrySetPropertyValue("Neighbor", "retained");

        AddressEntity oldMaterializedChild = null;
        if (afterMaterialization)
        {
            delta.Patch(delta.GetInstance());
            oldMaterializedChild = Assert.IsType<AddressEntity>(delta.GetInstance().DynamicProperties["Office"]);
        }

        IDictionary<string, object> backingDictionary = delta.GetInstance().DynamicProperties;
        var replacementObject = new AddressEntity { City = "Replacement object", State = "Replacement state", ZipCode = 7 };
        var replacementDelta = new Delta<AddressEntity>();
        replacementDelta.TrySetPropertyValue("City", "Replacement delta");
        replacementDelta.TrySetPropertyValue("State", "Ignored state");
        replacementDelta.UpdatableProperties.Remove("State");
        var replacementCustomDelta = new OpaqueAddressDelta();
        replacementCustomDelta.TrySetPropertyValue("City", "Replacement custom");
        object replacement;
        if (mode == "scalar")
        {
            replacement = 42;
        }
        else if (mode == "null")
        {
            replacement = null;
        }
        else if (mode == "delta")
        {
            replacement = replacementDelta;
        }
        else if (mode == "custom")
        {
            replacement = replacementCustomDelta;
        }
        else
        {
            replacement = replacementObject;
        }

        if (mode == "readd")
        {
            backingDictionary.Remove("Office");
        }

        backingDictionary["Office"] = replacement;
        var first = new OpenDeltaEntity();
        if (put)
        {
            delta.Put(first);
        }
        else
        {
            delta.Patch(first);
        }

        Assert.Equal("retained", first.DynamicProperties["Neighbor"]);
        var firstSibling = Assert.IsType<AddressEntity>(first.DynamicProperties["Sibling"]);
        Assert.Null(firstSibling.City);
        Assert.Equal("Sibling state", firstSibling.State);
        Assert.Equal("Stale", originalChild.GetInstance().City);
        if (oldMaterializedChild != null)
        {
            Assert.Equal("Stale", oldMaterializedChild.City);
            Assert.Equal("Stale state", oldMaterializedChild.State);
        }

        if (mode == "null")
        {
            Assert.False(first.DynamicProperties.ContainsKey("Office"));
        }
        else if (mode == "scalar")
        {
            Assert.Equal(42, first.DynamicProperties["Office"]);
        }
        else if (mode == "object" || mode == "readd")
        {
            Assert.Same(replacementObject, first.DynamicProperties["Office"]);
        }
        else if (mode == "delta")
        {
            var firstOffice = Assert.IsType<AddressEntity>(first.DynamicProperties["Office"]);
            Assert.Equal("Replacement delta", firstOffice.City);
            Assert.Null(firstOffice.State);
        }
        else
        {
            Assert.Equal("Replacement custom", Assert.IsType<AddressEntity>(first.DynamicProperties["Office"]).City);
        }

        if (mode == "delta")
        {
            delta.Patch(delta.GetInstance());
            replacementDelta.Clear();
            replacementDelta.TrySetPropertyValue("City", "Replacement current");
        }

        var second = new OpenDeltaEntity();
        if (put)
        {
            delta.Put(second);
        }
        else
        {
            delta.Patch(second);
        }

        Assert.Equal("retained", second.DynamicProperties["Neighbor"]);
        var secondSibling = Assert.IsType<AddressEntity>(second.DynamicProperties["Sibling"]);
        Assert.Null(secondSibling.City);
        Assert.Equal("Sibling state", secondSibling.State);
        if (mode == "null")
        {
            Assert.False(second.DynamicProperties.ContainsKey("Office"));
        }
        else if (mode == "scalar")
        {
            Assert.Equal(42, second.DynamicProperties["Office"]);
        }
        else if (mode == "object" || mode == "readd")
        {
            Assert.Same(replacementObject, second.DynamicProperties["Office"]);
        }
        else if (mode == "delta")
        {
            var secondOffice = Assert.IsType<AddressEntity>(second.DynamicProperties["Office"]);
            Assert.Equal("Replacement current", secondOffice.City);
            Assert.Null(secondOffice.State);
        }
        else
        {
            Assert.Equal("Replacement custom", Assert.IsType<AddressEntity>(second.DynamicProperties["Office"]).City);
        }
    }

    [Theory]
    [InlineData(false, "default")]
    [InlineData(true, "default")]
    [InlineData(false, "remove")]
    [InlineData(true, "remove")]
    [InlineData(false, "multiple")]
    [InlineData(true, "multiple")]
    [InlineData(false, "clear")]
    [InlineData(true, "clear")]
    [InlineData(false, "readd")]
    [InlineData(true, "readd")]
    [InlineData(false, "primitive")]
    [InlineData(true, "primitive")]
    [InlineData(false, "null")]
    [InlineData(true, "null")]
    public void ApplyDynamicChanges_HonorsCurrentSelections(bool put, string mode)
    {
        var dynamicProperty = typeof(OpenDeltaEntity).GetProperty(nameof(OpenDeltaEntity.DynamicProperties));
        var delta = new Delta<OpenDeltaEntity>(typeof(OpenDeltaEntity), null, dynamicProperty);
        var child = new Delta<AddressEntity>();
        child.TrySetPropertyValue("City", "Sammamish");
        child.TrySetPropertyValue("State", "WA");
        child.TrySetPropertyValue("ZipCode", 98074);
        delta.TrySetPropertyValue("Office", child);
        delta.TrySetPropertyValue("Neighbor", "retained");
        if (mode == "clear")
        {
            child.UpdatableProperties.Clear();
        }
        else if (mode == "remove" || mode == "multiple" || mode == "readd")
        {
            child.UpdatableProperties.Remove("City");
            if (mode == "multiple")
            {
                child.UpdatableProperties.Remove("State");
            }
            else if (mode == "readd")
            {
                child.UpdatableProperties.Add("City");
            }
        }
        else if (mode == "primitive")
        {
            delta.TrySetPropertyValue("Office", 42);
        }
        else if (mode == "null")
        {
            delta.TrySetPropertyValue("Office", null);
        }

        var original = new OpenDeltaEntity { DynamicProperties = new Dictionary<string, object> { ["Neighbor"] = "original" } };
        if (put)
        {
            delta.Put(original);
        }
        else
        {
            delta.Patch(original);
        }

        Assert.Equal("retained", original.DynamicProperties["Neighbor"]);
        if (mode == "null")
        {
            Assert.False(original.DynamicProperties.ContainsKey("Office"));
        }
        else if (mode == "primitive")
        {
            Assert.Equal(42, original.DynamicProperties["Office"]);
        }
        else
        {
            var office = Assert.IsType<AddressEntity>(original.DynamicProperties["Office"]);
            Assert.Equal(mode == "default" || mode == "readd" ? "Sammamish" : null, office.City);
            Assert.Equal(mode == "clear" || mode == "multiple" ? null : "WA", office.State);
            Assert.Equal(mode == "clear" ? 0 : 98074, office.ZipCode);
            Assert.Equal("Sammamish", child.GetInstance().City);
            Assert.Equal(mode == "default" || mode == "readd", ReferenceEquals(child.GetInstance(), office));
        }
    }

    [Theory]
    [InlineData(false, false, "current")]
    [InlineData(true, false, "current")]
    [InlineData(false, true, "current")]
    [InlineData(true, true, "current")]
    [InlineData(false, false, "empty")]
    [InlineData(true, false, "empty")]
    [InlineData(false, true, "empty")]
    [InlineData(true, true, "empty")]
    [InlineData(false, false, "single")]
    [InlineData(true, false, "single")]
    [InlineData(false, true, "single")]
    [InlineData(true, true, "single")]
    [InlineData(false, false, "multiple")]
    [InlineData(true, false, "multiple")]
    [InlineData(false, true, "multiple")]
    [InlineData(true, true, "multiple")]
    [InlineData(false, false, "repeated")]
    [InlineData(true, false, "repeated")]
    [InlineData(false, true, "repeated")]
    [InlineData(true, true, "repeated")]
    public void ApplyDynamicChanges_UsesCurrentChildAfterClear(bool put, bool includeSecondChild, string mode)
    {
        var dynamicProperty = typeof(OpenDeltaEntity).GetProperty(nameof(OpenDeltaEntity.DynamicProperties));
        var delta = new Delta<OpenDeltaEntity>(typeof(OpenDeltaEntity), null, dynamicProperty);
        var office = new Delta<AddressEntity>();
        var branch = new Delta<AddressEntity>();
        office.TrySetPropertyValue("City", "Original office");
        office.TrySetPropertyValue("State", "WA");
        office.TrySetPropertyValue("ZipCode", 98074);
        branch.TrySetPropertyValue("City", "Original branch");
        branch.TrySetPropertyValue("State", "BC");
        branch.TrySetPropertyValue("ZipCode", 111);
        delta.TrySetPropertyValue("Office", office);
        if (includeSecondChild)
        {
            delta.TrySetPropertyValue("Branch", branch);
        }

        delta.TrySetPropertyValue("Neighbor", "retained");
        delta.Patch(delta.GetInstance());
        AddressEntity materializedOffice = office.GetInstance();
        AddressEntity materializedBranch = branch.GetInstance();
        if (mode != "current")
        {
            office.Clear();
            if (includeSecondChild)
            {
                branch.Clear();
            }
        }

        Assert.Equal(mode == "current", ReferenceEquals(materializedOffice, office.GetInstance()));
        if (includeSecondChild)
        {
            Assert.Equal(mode == "current", ReferenceEquals(materializedBranch, branch.GetInstance()));
        }

        if (mode == "single")
        {
            office.TrySetPropertyValue("City", "Current office");
            branch.TrySetPropertyValue("City", "Current branch");
        }
        else if (mode == "multiple")
        {
            office.TrySetPropertyValue("City", "Current office");
            office.TrySetPropertyValue("State", "Current office state");
            office.TrySetPropertyValue("ZipCode", 123);
            branch.TrySetPropertyValue("City", "Current branch");
            branch.TrySetPropertyValue("State", "Current branch state");
            branch.TrySetPropertyValue("ZipCode", 321);
        }
        else if (mode == "repeated")
        {
            office.TrySetPropertyValue("City", "Intermediate office");
            office.TrySetPropertyValue("State", "Intermediate office state");
            office.Clear();
            office.TrySetPropertyValue("City", "Final office");
            office.TrySetPropertyValue("ZipCode", 456);
            branch.TrySetPropertyValue("City", "Intermediate branch");
            branch.TrySetPropertyValue("State", "Intermediate branch state");
            branch.Clear();
            branch.TrySetPropertyValue("City", "Final branch");
            branch.TrySetPropertyValue("ZipCode", 654);
        }

        var first = new OpenDeltaEntity();
        var second = new OpenDeltaEntity();
        if (put)
        {
            delta.Put(first);
            delta.Put(second);
        }
        else
        {
            delta.Patch(first);
            delta.Patch(second);
        }

        if (mode != "current")
        {
            Assert.Equal("Original office", materializedOffice.City);
            Assert.Equal("WA", materializedOffice.State);
            Assert.Equal(98074, materializedOffice.ZipCode);
            if (includeSecondChild)
            {
                Assert.Equal("Original branch", materializedBranch.City);
                Assert.Equal("BC", materializedBranch.State);
                Assert.Equal(111, materializedBranch.ZipCode);
            }
        }

        foreach (OpenDeltaEntity target in new[] { first, second })
        {
            Assert.Equal("retained", target.DynamicProperties["Neighbor"]);
            var currentOffice = Assert.IsType<AddressEntity>(target.DynamicProperties["Office"]);
            Assert.Same(office.GetInstance(), currentOffice);
            Assert.Equal(mode == "current" ? "Original office" : mode == "single" || mode == "multiple" ? "Current office" : mode == "repeated" ? "Final office" : null, currentOffice.City);
            Assert.Equal(mode == "current" ? "WA" : mode == "multiple" ? "Current office state" : null, currentOffice.State);
            Assert.Equal(mode == "current" ? 98074 : mode == "multiple" ? 123 : mode == "repeated" ? 456 : 0, currentOffice.ZipCode);
            Assert.NotEqual("Intermediate office", currentOffice.City);
            Assert.NotEqual("Intermediate office state", currentOffice.State);
            if (includeSecondChild)
            {
                var currentBranch = Assert.IsType<AddressEntity>(target.DynamicProperties["Branch"]);
                Assert.Same(branch.GetInstance(), currentBranch);
                Assert.Equal(mode == "current" ? "Original branch" : mode == "single" || mode == "multiple" ? "Current branch" : mode == "repeated" ? "Final branch" : null, currentBranch.City);
                Assert.Equal(mode == "current" ? "BC" : mode == "multiple" ? "Current branch state" : null, currentBranch.State);
                Assert.Equal(mode == "current" ? 111 : mode == "multiple" ? 321 : mode == "repeated" ? 654 : 0, currentBranch.ZipCode);
                Assert.NotEqual("Intermediate branch", currentBranch.City);
                Assert.NotEqual("Intermediate branch state", currentBranch.State);
            }
            else
            {
                Assert.False(target.DynamicProperties.ContainsKey("Branch"));
            }
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ApplyDynamicChanges_ObservesSelectionsAfterRepeatedMaterialization(bool put, bool clear)
    {
        var dynamicProperty = typeof(OpenDeltaEntity).GetProperty(nameof(OpenDeltaEntity.DynamicProperties));
        var root = new Delta<OpenDeltaEntity>(typeof(OpenDeltaEntity), null, dynamicProperty);
        var declaredParent = new Delta<OpenDeltaEntity>(typeof(OpenDeltaEntity), null, dynamicProperty);
        var dynamicParent = new Delta<OpenDeltaEntity>(typeof(OpenDeltaEntity), null, dynamicProperty);
        var declaredChild = new Delta<AddressEntity>();
        var dynamicInDeclaredChild = new Delta<AddressEntity>();
        var dynamicChild = new Delta<AddressEntity>();
        declaredChild.TrySetPropertyValue("City", "Declared");
        declaredChild.TrySetPropertyValue("State", "WA");
        dynamicInDeclaredChild.TrySetPropertyValue("City", "Dynamic in declared");
        dynamicInDeclaredChild.TrySetPropertyValue("State", "WA");
        dynamicChild.TrySetPropertyValue("City", "Dynamic");
        dynamicChild.TrySetPropertyValue("State", "WA");
        declaredParent.TrySetPropertyValue("DynamicChild", dynamicInDeclaredChild);
        dynamicParent.TrySetPropertyValue(nameof(OpenDeltaEntity.DeclaredAddress), declaredChild);
        dynamicParent.TrySetPropertyValue("DynamicChild", dynamicChild);
        root.TrySetPropertyValue(nameof(OpenDeltaEntity.DeclaredOpen), declaredParent);
        root.TrySetPropertyValue("DynamicParent", dynamicParent);
        var first = new OpenDeltaEntity();
        if (put)
        {
            root.Put(first);
        }
        else
        {
            root.Patch(first);
        }

        if (clear)
        {
            declaredChild.UpdatableProperties.Clear();
            dynamicInDeclaredChild.UpdatableProperties.Clear();
            dynamicChild.UpdatableProperties.Clear();
        }
        else
        {
            declaredChild.UpdatableProperties.Remove("City");
            dynamicInDeclaredChild.UpdatableProperties.Remove("City");
            dynamicChild.UpdatableProperties.Remove("City");
        }

        var second = new OpenDeltaEntity();
        if (put)
        {
            root.Put(second);
        }
        else
        {
            root.Patch(second);
        }

        declaredChild.UpdatableProperties.Add("City");
        dynamicInDeclaredChild.UpdatableProperties.Add("City");
        dynamicChild.UpdatableProperties.Add("City");
        var third = new OpenDeltaEntity();
        if (put)
        {
            root.Put(third);
        }
        else
        {
            root.Patch(third);
        }

        var firstParent = Assert.IsType<OpenDeltaEntity>(first.DynamicProperties["DynamicParent"]);
        var secondParent = Assert.IsType<OpenDeltaEntity>(second.DynamicProperties["DynamicParent"]);
        var thirdParent = Assert.IsType<OpenDeltaEntity>(third.DynamicProperties["DynamicParent"]);
        Assert.Equal("Dynamic in declared", Assert.IsType<AddressEntity>(first.DeclaredOpen.DynamicProperties["DynamicChild"]).City);
        Assert.Equal("Declared", firstParent.DeclaredAddress.City);
        Assert.Equal("Dynamic", Assert.IsType<AddressEntity>(firstParent.DynamicProperties["DynamicChild"]).City);
        Assert.Null(Assert.IsType<AddressEntity>(second.DeclaredOpen.DynamicProperties["DynamicChild"]).City);
        Assert.Null(secondParent.DeclaredAddress.City);
        Assert.Null(Assert.IsType<AddressEntity>(secondParent.DynamicProperties["DynamicChild"]).City);
        Assert.Equal(clear ? null : "WA", Assert.IsType<AddressEntity>(second.DeclaredOpen.DynamicProperties["DynamicChild"]).State);
        Assert.Equal(clear ? null : "WA", secondParent.DeclaredAddress.State);
        Assert.Equal(clear ? null : "WA", Assert.IsType<AddressEntity>(secondParent.DynamicProperties["DynamicChild"]).State);
        Assert.Equal("Dynamic in declared", Assert.IsType<AddressEntity>(third.DeclaredOpen.DynamicProperties["DynamicChild"]).City);
        Assert.Equal("Declared", thirdParent.DeclaredAddress.City);
        Assert.Equal("Dynamic", Assert.IsType<AddressEntity>(thirdParent.DynamicProperties["DynamicChild"]).City);
        Assert.Equal("Declared", declaredChild.GetInstance().City);
        Assert.Equal("Dynamic in declared", dynamicInDeclaredChild.GetInstance().City);
        Assert.Equal("Dynamic", dynamicChild.GetInstance().City);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void ApplyNestedChanges_PreservesUnfilteredSiblingInstances(bool put, bool existingParent, bool multipleFilteredBranches)
    {
        var delta = new Delta<SiblingRootEntity>();
        var parent = new Delta<SiblingParentEntity>();
        var filtered = new Delta<AddressEntity>();
        var safe = new Delta<AddressEntity>();
        var secondFiltered = new Delta<AddressEntity>();
        filtered.TrySetPropertyValue("City", "Filtered");
        filtered.TrySetPropertyValue("State", "WA");
        filtered.UpdatableProperties.Remove("City");
        safe.TrySetPropertyValue("City", "Safe");
        secondFiltered.TrySetPropertyValue("City", "Second");
        secondFiltered.UpdatableProperties.Remove("City");
        parent.TrySetPropertyValue(nameof(SiblingParentEntity.Filtered), filtered);
        parent.TrySetPropertyValue(nameof(SiblingParentEntity.Safe), safe);
        if (multipleFilteredBranches)
        {
            parent.TrySetPropertyValue(nameof(SiblingParentEntity.SecondFiltered), secondFiltered);
        }

        delta.TrySetPropertyValue(nameof(SiblingRootEntity.Parent), parent);
        var existing = existingParent ? new SiblingParentEntity { Filtered = new AddressEntity { City = "Original" } } : null;
        var original = new SiblingRootEntity { Parent = existing };
        if (put)
        {
            delta.Put(original);
        }
        else
        {
            delta.Patch(original);
        }

        Assert.Equal(existingParent ? "Original" : null, original.Parent.Filtered.City);
        Assert.Equal("WA", original.Parent.Filtered.State);
        Assert.Same(safe.GetInstance(), original.Parent.Safe);
        Assert.Equal("Safe", original.Parent.Safe.City);
        if (!existingParent)
        {
            Assert.NotSame(parent.GetInstance(), original.Parent);
            Assert.NotSame(filtered.GetInstance(), original.Parent.Filtered);
        }

        if (multipleFilteredBranches)
        {
            Assert.Null(original.Parent.SecondFiltered.City);
            Assert.NotSame(secondFiltered.GetInstance(), original.Parent.SecondFiltered);
        }
    }

    [Fact]
    public void ApplyNestedChanges_UsesReferenceIdentityForReuseClassification()
    {
        var dynamicProperty = typeof(OpenDeltaEntity).GetProperty(nameof(OpenDeltaEntity.DynamicProperties));
        var delta = new Delta<OpenDeltaEntity>(typeof(OpenDeltaEntity), null, dynamicProperty);
        var filtered = new EqualDelta<AddressEntity>();
        var safe = new EqualDelta<AddressEntity>();
        filtered.TrySetPropertyValue("City", "Filtered");
        filtered.UpdatableProperties.Remove("City");
        safe.TrySetPropertyValue("City", "Safe");
        delta.TrySetPropertyValue("Filtered", filtered);
        delta.TrySetPropertyValue("Safe", safe);
        var original = new OpenDeltaEntity();

        delta.Patch(original);

        Assert.Null(Assert.IsType<AddressEntity>(original.DynamicProperties["Filtered"]).City);
        Assert.NotSame(filtered.GetInstance(), original.DynamicProperties["Filtered"]);
        Assert.Same(safe.GetInstance(), original.DynamicProperties["Safe"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ApplyNestedChanges_PreservesSafeInstancesAlongABoundedDeepChain(bool existingParents)
    {
        const int depth = 16;
        var deltas = Enumerable.Range(0, depth).Select(_ => new Delta<ChainEntity>()).ToArray();
        var safeDeltas = Enumerable.Range(0, depth).Select(_ => new Delta<AddressEntity>()).ToArray();
        for (int index = 0; index < depth; index++)
        {
            safeDeltas[index].TrySetPropertyValue("City", $"Safe {index}");
            if (existingParents && index == 0)
            {
                safeDeltas[index].UpdatableProperties.Remove("City");
            }

            if (index + 1 < depth)
            {
                deltas[index].TrySetPropertyValue(nameof(ChainEntity.Next), deltas[index + 1]);
            }

            deltas[index].TrySetPropertyValue(nameof(ChainEntity.Safe), safeDeltas[index]);
        }

        deltas[depth - 1].TrySetPropertyValue(nameof(ChainEntity.Value), 17);
        deltas[depth - 1].UpdatableProperties.Remove(nameof(ChainEntity.Value));
        var original = new ChainEntity();
        if (existingParents)
        {
            var existing = original;
            for (int index = 1; index < depth; index++)
            {
                existing.Next = new ChainEntity();
                existing = existing.Next;
            }

            existing.Value = 42;
        }

        deltas[0].Patch(original);

        var current = original;
        for (int index = 0; index < depth; index++)
        {
            if (existingParents && index == 0)
            {
                Assert.NotSame(safeDeltas[index].GetInstance(), current.Safe);
                Assert.Null(current.Safe.City);
            }
            else
            {
                Assert.Same(safeDeltas[index].GetInstance(), current.Safe);
                Assert.Equal($"Safe {index}", current.Safe.City);
            }
            Assert.Equal(existingParents && index == depth - 1 ? 42 : 0, current.Value);
            current = current.Next;
        }

        Assert.Null(current);
        Assert.Equal(17, deltas[depth - 1].GetInstance().Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ApplyDynamicChanges_PreservesOpaqueDeltaCompatibility(bool useBaseSubclass)
    {
        var dynamicProperty = typeof(OpenDeltaEntity).GetProperty(nameof(OpenDeltaEntity.DynamicProperties));
        var delta = new Delta<OpenDeltaEntity>(typeof(OpenDeltaEntity), null, dynamicProperty);
        IDelta opaque = useBaseSubclass ? new OpaqueBaseAddressDelta() : new OpaqueAddressDelta();
        opaque.TrySetPropertyValue("City", "Opaque");
        delta.TrySetPropertyValue("Office", opaque);
        var original = new OpenDeltaEntity();

        delta.Patch(original);

        Assert.Equal("Opaque", Assert.IsType<AddressEntity>(original.DynamicProperties["Office"]).City);
    }

    [Theory]
    [InlineData(false, "null")]
    [InlineData(true, "null")]
    [InlineData(false, "primitive")]
    [InlineData(true, "primitive")]
    [InlineData(false, "replace")]
    [InlineData(true, "replace")]
    [InlineData(false, "clear")]
    [InlineData(true, "clear")]
    public void ApplyDynamicChanges_DiscardsReplacedTrackingAfterMaterialization(bool put, string mode)
    {
        var dynamicProperty = typeof(OpenDeltaEntity).GetProperty(nameof(OpenDeltaEntity.DynamicProperties));
        var root = new Delta<OpenDeltaEntity>(typeof(OpenDeltaEntity), null, dynamicProperty);
        var parent = new Delta<OpenDeltaEntity>(typeof(OpenDeltaEntity), null, dynamicProperty);
        var child = new Delta<AddressEntity>();
        child.TrySetPropertyValue("City", "Original child");
        parent.TrySetPropertyValue("Office", child);
        root.TrySetPropertyValue("Parent", parent);
        root.Patch(new OpenDeltaEntity());
        child.UpdatableProperties.Clear();
        if (mode == "clear")
        {
            parent.Clear();
        }
        else if (mode == "replace")
        {
            var replacement = new Delta<AddressEntity>();
            replacement.TrySetPropertyValue("City", "Replacement");
            parent.TrySetPropertyValue("Office", replacement);
        }
        else
        {
            parent.TrySetPropertyValue("Office", mode == "null" ? null : (object)42);
        }

        parent.TrySetPropertyValue("Neighbor", "retained");
        var original = new OpenDeltaEntity();
        if (put)
        {
            root.Put(original);
        }
        else
        {
            root.Patch(original);
        }

        var result = Assert.IsType<OpenDeltaEntity>(original.DynamicProperties["Parent"]);
        Assert.Equal("retained", result.DynamicProperties["Neighbor"]);
        if (mode == "clear" || mode == "null")
        {
            Assert.False(result.DynamicProperties.ContainsKey("Office"));
        }
        else if (mode == "primitive")
        {
            Assert.Equal(42, result.DynamicProperties["Office"]);
        }
        else
        {
            Assert.Equal("Replacement", Assert.IsType<AddressEntity>(result.DynamicProperties["Office"]).City);
        }
    }

    [Fact]
    public void ApplyDynamicChanges_PreservesDeltaSubclassCopyChangedValues()
    {
        PropertyInfo dynamicProperty = typeof(OpenDeltaEntity).GetProperty(nameof(OpenDeltaEntity.DynamicProperties));
        var delta = new Delta<OpenDeltaEntity>(typeof(OpenDeltaEntity), null, dynamicProperty);
        var child = new CustomCopyAddressDelta();
        Assert.True(child.TrySetPropertyValue("City", "Framework"));
        Assert.True(delta.TrySetPropertyValue("Office", child));
        var target = new OpenDeltaEntity();

        delta.Patch(target);

        Assert.Equal("Custom", Assert.IsType<AddressEntity>(target.DynamicProperties["Office"]).City);
    }

    [Theory]
    [InlineData(false, "initial")]
    [InlineData(true, "initial")]
    [InlineData(false, "materialized")]
    [InlineData(true, "materialized")]
    [InlineData(false, "cleared")]
    [InlineData(true, "cleared")]
    [InlineData(false, "readded")]
    [InlineData(true, "readded")]
    public void ApplyDynamicChanges_InvokesSubclassCopyAfterMaterialization(bool put, string mode)
    {
        PropertyInfo dynamicProperty = typeof(OpenDeltaEntity).GetProperty(nameof(OpenDeltaEntity.DynamicProperties));
        var delta = new Delta<OpenDeltaEntity>(typeof(OpenDeltaEntity), null, dynamicProperty);
        var firstChild = new Delta<AddressEntity>();
        firstChild.TrySetPropertyValue("City", "First");
        delta.TrySetPropertyValue("First", firstChild);
        var child = new CustomCopyAddressDelta();
        child.TrySetPropertyValue("City", "Incoming");
        delta.TrySetPropertyValue("Office", child);
        delta.TrySetPropertyValue("Neighbor", "Kept");
        if (mode != "initial")
        {
            delta.Patch(delta.GetInstance());
        }
        if (mode == "cleared")
        {
            child.Clear();
        }
        else if (mode == "readded")
        {
            delta.TrySetPropertyValue("Office", null);
            delta.TrySetPropertyValue("Office", child);
        }
        child.TrySetPropertyValue("City", "Later");
        var first = new OpenDeltaEntity();
        var second = new OpenDeltaEntity();

        if (put)
        {
            delta.Put(first);
        }
        else
        {
            delta.Patch(first);
        }
        Assert.Equal("Custom", Assert.IsType<AddressEntity>(first.DynamicProperties["Office"]).City);
        child.TrySetPropertyValue("City", "LaterAgain");
        if (put)
        {
            delta.Put(second);
        }
        else
        {
            delta.Patch(second);
        }

        Assert.Equal("Custom", Assert.IsType<AddressEntity>(second.DynamicProperties["Office"]).City);
        Assert.Equal("First", Assert.IsType<AddressEntity>(first.DynamicProperties["First"]).City);
        Assert.Equal("First", Assert.IsType<AddressEntity>(second.DynamicProperties["First"]).City);
        Assert.Equal("Kept", second.DynamicProperties["Neighbor"]);
    }

    [Fact]
    public void ApplyDynamicChanges_ClassifiesDirectDeltaReplacementAfterNonDeltaValue()
    {
        PropertyInfo dynamicProperty = typeof(OpenDeltaEntity).GetProperty(nameof(OpenDeltaEntity.DynamicProperties));
        var root = new Delta<OpenDeltaEntity>(typeof(OpenDeltaEntity), null, dynamicProperty);
        var parent = new Delta<OpenDeltaEntity>(typeof(OpenDeltaEntity), null, dynamicProperty);
        var replacement = new Delta<AddressEntity>();
        parent.TrySetPropertyValue("Office", 42);
        replacement.TrySetPropertyValue("City", "Replacement");
        replacement.TrySetPropertyValue("State", "Restricted");
        replacement.UpdatableProperties.Remove("State");
        parent.GetInstance().DynamicProperties["Office"] = replacement;
        root.TrySetPropertyValue("Parent", parent);
        var original = new OpenDeltaEntity();

        root.Patch(original);

        var result = Assert.IsType<OpenDeltaEntity>(original.DynamicProperties["Parent"]);
        var office = Assert.IsType<AddressEntity>(result.DynamicProperties["Office"]);
        Assert.Equal("Replacement", office.City);
        Assert.Null(office.State);
        Assert.NotSame(parent.GetInstance(), result);
        Assert.NotSame(replacement.GetInstance(), office);
    }

    [Fact]
    public void Patch_DoesNotSetNestedResource_WhenNestedPropertyRemovedFromUpdatableProperties_AndOriginalIsNull()
    {
        // Arrange
        dynamic originalCustomer = new CustomerEntity { ID = 7, FirstName = "Bob", LastName = "Smith", Address = null };

        dynamic deltaCustomer = new Delta<CustomerEntity>();

        dynamic deltaAddress = new Delta<AddressEntity>();
        deltaAddress.City = "Sammamish";
        deltaAddress.StreetAddress = "23213 NE 15th Ct";
        deltaCustomer.Address = deltaAddress;

        deltaCustomer.UpdatableProperties.Remove("Address");

        // Act
        deltaCustomer.Patch(originalCustomer);

        // Assert - the nested resource is not created
        Assert.Null(originalCustomer.Address);
    }

    [Fact]
    public void Patch_DoesNotCopyNestedResource_WhenUpdatablePropertiesCleared()
    {
        // Arrange
        dynamic originalAddress = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };
        dynamic originalCustomer = new CustomerEntity { ID = 7, FirstName = "Bob", LastName = "Smith", Address = originalAddress };

        dynamic deltaCustomer = new Delta<CustomerEntity>();
        deltaCustomer.FirstName = "Alice";
        deltaCustomer.LastName = "Johnson";

        dynamic deltaAddress = new Delta<AddressEntity>();
        deltaAddress.City = "Sammamish";
        deltaCustomer.Address = deltaAddress;

        deltaCustomer.UpdatableProperties.Clear();

        // Act
        deltaCustomer.Patch(originalCustomer);

        // Assert - nothing is copied
        Assert.Same(originalAddress, originalCustomer.Address);
        Assert.Equal("Redmond", originalCustomer.Address.City);
        Assert.Equal("Bob", originalCustomer.FirstName);
        Assert.Equal("Smith", originalCustomer.LastName);
    }

    [Fact]
    public void Patch_CopiesNestedResource_WhenNestedPropertyReAddedToUpdatableProperties()
    {
        // Arrange
        dynamic originalAddress = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };
        dynamic originalCustomer = new CustomerEntity { ID = 7, FirstName = "Bob", LastName = "Smith", Address = originalAddress };

        dynamic deltaCustomer = new Delta<CustomerEntity>();

        dynamic deltaAddress = new Delta<AddressEntity>();
        deltaAddress.City = "Sammamish";
        deltaAddress.StreetAddress = "23213 NE 15th Ct";
        deltaCustomer.Address = deltaAddress;

        deltaCustomer.UpdatableProperties.Remove("Address");
        deltaCustomer.UpdatableProperties.Add("Address");

        // Act
        deltaCustomer.Patch(originalCustomer);

        // Assert - changed nested values are copied
        Assert.Equal("Sammamish", originalCustomer.Address.City);
        Assert.Equal("23213 NE 15th Ct", originalCustomer.Address.StreetAddress);
        // unchanged nested values stay
        Assert.Equal("WA", originalCustomer.Address.State);
        Assert.Equal(98074, originalCustomer.Address.ZipCode);
    }

    [Fact]
    public void Patch_CopiesOnlyNestedResource_WhenUpdatablePropertiesLimitedToNestedProperty()
    {
        // Arrange
        dynamic originalAddress = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };
        dynamic originalCustomer = new CustomerEntity { ID = 7, FirstName = "Bob", LastName = "Smith", Address = originalAddress };

        dynamic deltaCustomer = new Delta<CustomerEntity>();
        deltaCustomer.FirstName = "Alice";

        dynamic deltaAddress = new Delta<AddressEntity>();
        deltaAddress.City = "Sammamish";
        deltaCustomer.Address = deltaAddress;

        deltaCustomer.UpdatableProperties.Clear();
        deltaCustomer.UpdatableProperties.Add("Address");

        // Act
        deltaCustomer.Patch(originalCustomer);

        // Assert - the nested resource is copied
        Assert.Equal("Sammamish", originalCustomer.Address.City);
        // Assert - the scalar property left out of the list is not copied
        Assert.Equal("Bob", originalCustomer.FirstName);
    }

    [Fact]
    public void Put_DoesNotCopyNestedResource_WhenNestedPropertyRemovedFromUpdatableProperties()
    {
        // Arrange
        dynamic originalAddress = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };
        dynamic originalCustomer = new CustomerEntity { ID = 7, FirstName = "Bob", LastName = "Smith", Address = originalAddress };

        dynamic deltaCustomer = new Delta<CustomerEntity>();

        dynamic deltaAddress = new Delta<AddressEntity>();
        deltaAddress.City = "Sammamish";
        deltaAddress.StreetAddress = "23213 NE 15th Ct";
        deltaCustomer.Address = deltaAddress;

        deltaCustomer.UpdatableProperties.Remove("Address");

        // Act
        deltaCustomer.Put(originalCustomer);

        // Assert - the nested resource is neither copied nor reset
        Assert.Same(originalAddress, originalCustomer.Address);
        Assert.Equal("Redmond", originalCustomer.Address.City);
        Assert.Equal("WA", originalCustomer.Address.State);
        Assert.Equal("21110 NE 44th St", originalCustomer.Address.StreetAddress);
        Assert.Equal(98074, originalCustomer.Address.ZipCode);
    }

    [Fact]
    public void Patch_CopiesOnlyAllowedNestedResource_WhenOneOfMultipleNestedPropertiesRemoved()
    {
        // Arrange
        dynamic originalHome = new AddressEntity { ID = 1, City = "Redmond", StreetAddress = "21110 NE 44th St" };
        dynamic originalWork = new AddressEntity { ID = 2, City = "Bellevue", StreetAddress = "15700 NE 39th St" };
        dynamic originalCustomer = new MultiAddressCustomerEntity { ID = 7, HomeAddress = originalHome, WorkAddress = originalWork };

        dynamic deltaCustomer = new Delta<MultiAddressCustomerEntity>();

        dynamic deltaHome = new Delta<AddressEntity>();
        deltaHome.City = "Sammamish";
        deltaCustomer.HomeAddress = deltaHome;

        dynamic deltaWork = new Delta<AddressEntity>();
        deltaWork.City = "Kirkland";
        deltaCustomer.WorkAddress = deltaWork;

        // Only HomeAddress is removed from the updatable list; WorkAddress stays
        deltaCustomer.UpdatableProperties.Remove("HomeAddress");

        // Act
        deltaCustomer.Patch(originalCustomer);

        // Assert - the removed nested resource is left exactly as it was
        Assert.Same(originalHome, originalCustomer.HomeAddress);
        Assert.Equal("Redmond", originalCustomer.HomeAddress.City);
        Assert.Equal("21110 NE 44th St", originalCustomer.HomeAddress.StreetAddress);

        // Assert - the nested resource still in the list is updated
        Assert.Equal("Kirkland", originalCustomer.WorkAddress.City);
        Assert.Equal("15700 NE 39th St", originalCustomer.WorkAddress.StreetAddress);
    }

    [Fact]
    public void GetChangedPropertyNames_ExcludesNestedResource_WhenNestedPropertyRemovedFromUpdatableProperties()
    {
        // Arrange
        dynamic deltaCustomer = new Delta<CustomerEntity>();
        deltaCustomer.FirstName = "Alice";

        dynamic deltaAddress = new Delta<AddressEntity>();
        deltaAddress.City = "Sammamish";
        deltaCustomer.Address = deltaAddress;

        // both are reported as changed initially
        var initialChangedPropertyNames = (IEnumerable<string>)deltaCustomer.GetChangedPropertyNames();
        Assert.Contains("Address", initialChangedPropertyNames);
        Assert.Contains("FirstName", initialChangedPropertyNames);

        // Act
        deltaCustomer.UpdatableProperties.Remove("Address");

        // Assert
        var changedPropertyNames = (IEnumerable<string>)deltaCustomer.GetChangedPropertyNames();
        Assert.DoesNotContain("Address", changedPropertyNames);
        Assert.Contains("FirstName", changedPropertyNames);
    }

    [Fact]
    public void GetUnchangedPropertyNames_ExcludesNestedResource_WhenNestedPropertyRemovedFromUpdatableProperties()
    {
        // Arrange
        dynamic deltaCustomer = new Delta<CustomerEntity>();

        dynamic deltaAddress = new Delta<AddressEntity>();
        deltaAddress.City = "Sammamish";
        deltaCustomer.Address = deltaAddress;

        // Act
        deltaCustomer.UpdatableProperties.Remove("Address");

        // Assert - the removed nested resource is reported as neither changed nor unchanged
        var changedPropertyNames = (IEnumerable<string>)deltaCustomer.GetChangedPropertyNames();
        var unchangedPropertyNames = (IEnumerable<string>)deltaCustomer.GetUnchangedPropertyNames();
        Assert.DoesNotContain("Address", changedPropertyNames);
        Assert.DoesNotContain("Address", unchangedPropertyNames);
    }

    [Fact]
    public void Put_CopiesNestedResource_WhenNestedPropertyInUpdatableProperties()
    {
        // Arrange
        var originalAddress = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };
        var originalCustomer = new CustomerEntity { ID = 7, FirstName = "Bob", LastName = "Smith", Address = originalAddress };

        dynamic deltaCustomer = new Delta<CustomerEntity>();

        dynamic deltaAddress = new Delta<AddressEntity>();
        deltaAddress.City = "Sammamish";
        deltaCustomer.Address = deltaAddress;

        // Act - Address is left in the updatable list
        deltaCustomer.Put(originalCustomer);

        // Assert - the nested change is applied
        Assert.Equal("Sammamish", originalCustomer.Address.City);
    }

    [Fact]
    public void TryGetPropertyValue_StillReturnsNestedDelta_AfterNestedPropertyRemovedFromUpdatableProperties()
    {
        // Arrange
        dynamic deltaCustomer = new Delta<CustomerEntity>();
        IDelta ideltaCustomer = deltaCustomer as IDelta;

        dynamic deltaAddress = new Delta<AddressEntity>();
        deltaAddress.City = "Sammamish";
        deltaCustomer.Address = deltaAddress;

        // Act - remove the nested resource from the updatable list
        deltaCustomer.UpdatableProperties.Remove("Address");

        // Assert - the raw nested value is still retrievable (removal gates apply/enumeration, not Get)
        Assert.True(ideltaCustomer.TryGetPropertyValue("Address", out object address));
        Assert.IsAssignableFrom<Delta<AddressEntity>>(address);

        // Assert - but it is excluded from the changed set
        Assert.DoesNotContain("Address", ideltaCustomer.GetChangedPropertyNames());
    }

    [Fact]
    public void GetDeltaNestedNavigationProperties_ReturnsNestedResource_WhenNothingRemovedFromUpdatableProperties()
    {
        // Arrange
        dynamic deltaCustomer = new Delta<CustomerEntity>();
        IDelta ideltaCustomer = deltaCustomer as IDelta;

        dynamic deltaAddress = new Delta<AddressEntity>();
        deltaAddress.City = "Sammamish";
        deltaCustomer.Address = deltaAddress;

        // Act - common case: nothing trimmed
        var nested = ideltaCustomer.GetDeltaNestedNavigationProperties();

        // Assert - the nested resource is exposed
        Assert.True(nested.ContainsKey("Address"));
    }

    [Fact]
    public void GetDeltaNestedNavigationProperties_ExcludesNestedResource_WhenNestedPropertyRemovedFromUpdatableProperties()
    {
        // Arrange
        dynamic deltaCustomer = new Delta<CustomerEntity>();
        IDelta ideltaCustomer = deltaCustomer as IDelta;

        dynamic deltaAddress = new Delta<AddressEntity>();
        deltaAddress.City = "Sammamish";
        deltaCustomer.Address = deltaAddress;

        // present before trimming
        Assert.True(ideltaCustomer.GetDeltaNestedNavigationProperties().ContainsKey("Address"));

        // Act - remove the nested resource from the updatable list
        deltaCustomer.UpdatableProperties.Remove("Address");

        // Assert - excluded from the nested-resource accessor, consistent with GetChangedPropertyNames
        Assert.False(ideltaCustomer.GetDeltaNestedNavigationProperties().ContainsKey("Address"));
        Assert.DoesNotContain("Address", ideltaCustomer.GetChangedPropertyNames());
    }

    [Fact]
    public void Patch_HonorsInnerUpdatableProperties_WhenNestedResourceTrimmedAtInnerLevel()
    {
        // Arrange - two levels of nesting: Company -> Department -> Location
        var originalLocation = new DeepLocationEntity { ID = 1, City = "Redmond", Building = "Building 1" };
        var originalDepartment = new DeepDepartmentEntity { ID = 1, Name = "Engineering", Location = originalLocation };
        var originalCompany = new DeepCompanyEntity { ID = 1, Name = "Contoso", Department = originalDepartment };

        dynamic deltaCompany = new Delta<DeepCompanyEntity>();
        deltaCompany.Name = "Contoso Ltd";

        dynamic deltaDepartment = new Delta<DeepDepartmentEntity>();
        deltaDepartment.Name = "Research";

        dynamic deltaLocation = new Delta<DeepLocationEntity>();
        deltaLocation.City = "Bellevue";
        deltaLocation.Building = "Building 42";
        deltaDepartment.Location = deltaLocation;

        deltaCompany.Department = deltaDepartment;

        // Trim the innermost nested resource on the INNER (Department) delta
        deltaDepartment.UpdatableProperties.Remove("Location");

        // Act
        deltaCompany.Patch(originalCompany);

        // Assert - outer and middle scalar changes are applied
        Assert.Equal("Contoso Ltd", originalCompany.Name);
        Assert.Equal("Research", originalCompany.Department.Name);

        // Assert - the innermost nested resource is left unchanged (inner trim honored through recursion)
        Assert.Same(originalLocation, originalCompany.Department.Location);
        Assert.Equal("Redmond", originalCompany.Department.Location.City);
        Assert.Equal("Building 1", originalCompany.Department.Location.Building);
    }

    [Fact]
    public void Patch_AppliesDeeplyNestedChanges_WhenInnerUpdatablePropertiesUntrimmed()
    {
        // Arrange - two levels of nesting, nothing trimmed
        var originalLocation = new DeepLocationEntity { ID = 1, City = "Redmond", Building = "Building 1" };
        var originalDepartment = new DeepDepartmentEntity { ID = 1, Name = "Engineering", Location = originalLocation };
        var originalCompany = new DeepCompanyEntity { ID = 1, Name = "Contoso", Department = originalDepartment };

        dynamic deltaCompany = new Delta<DeepCompanyEntity>();

        dynamic deltaDepartment = new Delta<DeepDepartmentEntity>();

        dynamic deltaLocation = new Delta<DeepLocationEntity>();
        deltaLocation.City = "Bellevue";
        deltaDepartment.Location = deltaLocation;

        deltaCompany.Department = deltaDepartment;

        // Act
        deltaCompany.Patch(originalCompany);

        // Assert - the innermost change is applied through two levels of recursion
        Assert.Equal("Bellevue", originalCompany.Department.Location.City);
        // untouched innermost value stays
        Assert.Equal("Building 1", originalCompany.Department.Location.Building);
    }

    [Fact]
    public void TestDelta_IgnoresUnmapped()
    {
        //Arrange
        var delta = new Delta<NewCustomerUnmapped>();

        //Act
        var properties = delta.GetUnchangedPropertyNames().ToList();

        //Assert
        Assert.Equal(3, properties.Count);
        Assert.Equal("Id", properties.First());
        Assert.Equal("City", properties[1]);
        Assert.Equal("State", properties[2]);
    }

    [Fact]
    public void TestDelta_IgnoredMember()
    {
        //Arrange
        var delta = new Delta<NewCustomerDataContract>();

        //Act
        var properties = delta.GetUnchangedPropertyNames().ToList();

        //Assert
        Assert.Equal(2, properties.Count);
        Assert.Equal("Name", properties[0]);
        Assert.Equal("Street", properties[1]);
    }

    [Fact]
    public void CanPut_OpenType()
    {
        // Arrange
        SimpleOpenAddress address = new SimpleOpenAddress
        {
            City = "City",
            Street = "Street",
            Properties = new Dictionary<string, object>
            {
                { "IntProp", 9 },
                { "ListProp", new List<int> {1, 2, 3} }
            }
        };

        PropertyInfo propertyInfo = typeof(SimpleOpenAddress).GetProperty("Properties");
        Delta<SimpleOpenAddress> delta = new Delta<SimpleOpenAddress>(typeof(SimpleOpenAddress), null, propertyInfo);
        delta.TrySetPropertyValue("City", "ChangedCity");
        delta.TrySetPropertyValue("IntProp", 1);

        // Act
        delta.Put(address);

        // Assert
        Assert.Equal("ChangedCity", address.City);
        Assert.Null(address.Street);
        Assert.Equal(1, address.Properties["IntProp"]);
        Assert.False(address.Properties.ContainsKey("ListProp"));
    }

    [Fact]
    public void CopyUnchangedValues_ThrowsArgumentNull_original()
    {
        // Arrange & Act
        Delta<Base> delta = new Delta<Base>();
        ExceptionAssert.ThrowsArgumentNull(() => delta.CopyUnchangedValues(null), "original");
    }

    [Fact]
    public void CopyChangedValues_ThrowsArgumentNull_original()
    {
        // Arrange & Act
        Delta<Base> delta = new Delta<Base>();
        ExceptionAssert.ThrowsArgumentNull(() => delta.CopyChangedValues(null), "original");
    }

    [Fact]
    public void CanCopyUnchangedValues()
    {
        AddressEntity original = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };

        dynamic delta = new Delta<AddressEntity>();
        delta.City = "Sammamish";
        delta.StreetAddress = "23213 NE 15th Ct";
        Delta<AddressEntity> idelta = delta as Delta<AddressEntity>;
        idelta.CopyUnchangedValues(original);
        // unchanged values have been reset to defaults
        Assert.Equal(0, original.ID);
        Assert.Equal(0, original.ZipCode);
        Assert.Null(original.State);
        // changed values have been left unmodified
        Assert.Equal("Redmond", original.City);
        Assert.Equal("21110 NE 44th St", original.StreetAddress);
    }

    [Fact]
    public void CanPut()
    {
        AddressEntity original = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };

        dynamic delta = new Delta<AddressEntity>();
        delta.City = "Sammamish";
        delta.StreetAddress = "23213 NE 15th Ct";
        Delta<AddressEntity> idelta = delta as Delta<AddressEntity>;
        idelta.Put(original);

        // unchanged values have been reset to defaults
        Assert.Equal(0, original.ID);
        Assert.Equal(0, original.ZipCode);
        Assert.Null(original.State);
        // changed values have been updated to values in delta
        Assert.Equal("Sammamish", original.City);
        Assert.Equal("23213 NE 15th Ct", original.StreetAddress);
    }

    [Fact]
    public void CanClear()
    {
        dynamic delta = new Delta<AddressEntity>();
        delta.StreetAddress = "Test";
        IDelta idelta = delta as IDelta;
        Assert.Single(idelta.GetChangedPropertyNames());
        idelta.Clear();
        Assert.Empty(idelta.GetChangedPropertyNames());
    }

    [Fact]
    public void CanCreateDeltaOfDerivedTypes()
    {
        Delta<Base> delta = new Delta<Base>(typeof(Derived));
        Assert.IsType<Derived>(delta.GetInstance());
    }

    [Fact]
    public void CanChangeDerivedClassProperties()
    {
        // Arrange
        dynamic delta = new Delta<Base>(typeof(Derived));

        // Act
        delta.DerivedInt = 10;

        // Assert
        Assert.Equal(delta.GetChangedPropertyNames(), new[] { "DerivedInt" });
    }

    [Fact]
    public void Patch_Patches_DerivedTypeProperties()
    {
        // Arrange
        dynamic delta = new Delta<Base>(typeof(Derived));
        delta.DerivedInt = 42;
        Derived derived = new Derived();

        // Act
        delta.Patch(derived);

        // Assert
        Assert.Equal(42, derived.DerivedInt);
        Assert.Equal(0, derived.BaseInt);
        Assert.Null(derived.BaseString);
        Assert.Null(derived.DerivedString);
    }

    [Fact]
    public void Put_Clears_DerivedTypeProperties()
    {
        // Arrange
        dynamic delta = new Delta<Base>(typeof(Derived));
        delta.DerivedInt = 24;
        Derived derived = new Derived { BaseInt = 42, DerivedInt = 0, BaseString = "42", DerivedString = "42" };

        // Act
        delta.Put(derived);

        // Assert
        Assert.Equal(24, derived.DerivedInt);
        Assert.Equal(0, derived.BaseInt);
        Assert.Null(derived.BaseString);
        Assert.Null(derived.DerivedString);
    }

    [Fact]
    public void Put_DoesNotClear_PropertiesNotOnEntityType()
    {
        // Arrange
        dynamic delta = new Delta<Base>(typeof(Derived));
        delta.DerivedInt = 24;
        DerivedDerived derived = new DerivedDerived { BaseInt = 42, DerivedInt = 0, BaseString = "42", DerivedString = "42", DerivedDerivedInt = 42, DerivedDerivedString = "42" };

        // Act
        delta.Put(derived);

        // Assert
        Assert.Equal("42", derived.DerivedDerivedString);
        Assert.Equal(42, derived.DerivedDerivedInt);
    }

    [Fact]
    public void Put_DoesNotClear_NonUpdatableProperties()
    {
        // Arrange
        string expectedString = "hello, world";
        int expectedInt = 24;
        Delta<Base> delta = new Delta<Base>(typeof(Base), new[] { "BaseInt" });
        delta.TrySetPropertyValue("BaseInt", expectedInt);

        Base entity = new Base { BaseInt = 42, BaseString = expectedString };

        // Act
        delta.Put(entity);

        // Assert
        Assert.Equal(expectedInt, entity.BaseInt);
        Assert.Equal(expectedString, entity.BaseString);
    }

    [Fact]
    public void Put_DoesNotClear_ChangedNonUpdatableProperties()
    {
        // Arrange
        string expectedString = "hello, world";
        int expectedInt = 24;
        Delta<Base> delta = new Delta<Base>(typeof(Base));
        delta.TrySetPropertyValue("BaseInt", expectedInt);
        delta.UpdatableProperties.Clear();
        delta.UpdatableProperties.Add("BaseInt");

        Base entity = new Base { BaseInt = 42, BaseString = expectedString };

        // Act
        delta.Put(entity);

        // Assert
        Assert.Equal(expectedInt, entity.BaseInt);
        Assert.Equal(expectedString, entity.BaseString);
    }

    [Fact]
    public void Patch_DoesNotSet_ChangedUpdatableProperties()
    {
        AddressEntity original = new AddressEntity { ID = 1, City = "Redmond", State = "WA", StreetAddress = "21110 NE 44th St", ZipCode = 98074 };

        dynamic delta = new Delta<AddressEntity>();
        delta.City = "Sammamish";
        delta.StreetAddress = "23213 NE 15th Ct";

        IDelta idelta = delta as IDelta;
        string[] mods = idelta.GetChangedPropertyNames().ToArray();
        Assert.Equal(2, mods.Length);
        Assert.Contains("StreetAddress", mods);
        Assert.Contains("City", mods);

        delta.UpdatableProperties.Clear();
        delta.UpdatableProperties.Add("City");

        delta.Patch(original);
        // unchanged
        Assert.Equal(1, original.ID);
        Assert.Equal("WA", original.State);
        Assert.Equal("21110 NE 44th St", original.StreetAddress);
        Assert.Equal(98074, original.ZipCode);
        // changed
        Assert.Equal("Sammamish", original.City);

        Assert.Equal(delta.GetChangedPropertyNames(), new[] { "City" });
    }

    [Fact]
    public void Patch_ClearsAndAddsTo_CollectionPropertiesWithNoSetter()
    {
        // Arrange
        dynamic delta = new Delta<DeltaModelWithCollection>();
        delta.CollectionPropertyWithoutSet = new[] { 1, 2, 3 };
        DeltaModelWithCollection model = new DeltaModelWithCollection { CollectionPropertyWithoutSet = { 42 } };

        // Act
        delta.Patch(model);

        // Assert
        Assert.Equal(new[] { 1, 2, 3 }, model.CollectionPropertyWithoutSet);
    }

    [Fact]
    public void Delta_Fails_IfCollectionPropertyDoesNotHaveSetAndHasNullValue()
    {
        // Arrange
        dynamic delta = new Delta<InvalidDeltaModel>();

        // Act & Assert
        ExceptionAssert.Throws<SerializationException>(
            () => delta.CollectionPropertyWithoutSetAndNullValue = new[] { "1" },
            "The property 'CollectionPropertyWithoutSetAndNullValue' on type 'Microsoft.AspNetCore.OData.Tests.Deltas.DeltaTest+InvalidD" +
            "eltaModel' returned a null value. The input stream contains collection items which cannot be added if " +
            "the instance is null.");
    }

    [Fact]
    public void Delta_Fails_IfCollectionPropertyDoesNotHaveSetAndClear()
    {
        // Arrange
        dynamic delta = new Delta<InvalidDeltaModel>();

        // Act & Assert
        ExceptionAssert.Throws<SerializationException>(
            () => delta.CollectionPropertyWithoutSetAndClear = new[] { "1" },
            "The type 'System.Int32[]' of the property 'CollectionPropertyWithoutSetAndClear' on type 'Microsoft." +
            "AspNetCore.OData.Tests.Deltas.DeltaTest+InvalidDeltaModel' does not have a Clear method. Consider using a collection type" +
            " that does have a Clear method, such as IList<T> or ICollection<T>.");
    }

    [Fact]
    public void Patch_UnRelatedType_Throws_Argument()
    {
        // Arrange
        Delta<Base> delta = new Delta<Base>(typeof(Derived));
        AnotherDerived unrelatedEntity = new AnotherDerived();

        // Act & Assert
        ExceptionAssert.ThrowsArgument(
            () => delta.Patch(unrelatedEntity),
            "original",
            "Cannot use Delta of type 'Microsoft.AspNetCore.OData.Tests.Deltas.DeltaTest+Derived' on an entity of type 'Microsoft.AspNetCore.OData.Tests.Deltas.DeltaTest+AnotherDerived'.");
    }

    [Fact]
    public void Put_UnRelatedType_Throws_Argument()
    {
        // Arrange
        Delta<Base> delta = new Delta<Base>(typeof(Derived));
        AnotherDerived unrelatedEntity = new AnotherDerived();

        // Act & Assert
        ExceptionAssert.ThrowsArgument(
            () => delta.Put(unrelatedEntity),
            "original",
            "Cannot use Delta of type 'Microsoft.AspNetCore.OData.Tests.Deltas.DeltaTest+Derived' on an entity of type 'Microsoft.AspNetCore.OData.Tests.Deltas.DeltaTest+AnotherDerived'.");
    }

    [Fact]
    public void CopyChangedValues_UnRelatedType_Throws_Argument()
    {
        // Arrange
        Delta<Base> delta = new Delta<Base>(typeof(Derived));
        AnotherDerived unrelatedEntity = new AnotherDerived();

        // Act & Assert
        ExceptionAssert.ThrowsArgument(
            () => delta.CopyChangedValues(unrelatedEntity),
            "original",
            "Cannot use Delta of type 'Microsoft.AspNetCore.OData.Tests.Deltas.DeltaTest+Derived' on an entity of type 'Microsoft.AspNetCore.OData.Tests.Deltas.DeltaTest+AnotherDerived'.");
    }

    [Fact]
    public void CopyUnchangedValues_UnRelatedType_Throws_Argument()
    {
        // Arrange
        Delta<Base> delta = new Delta<Base>(typeof(Derived));
        AnotherDerived unrelatedEntity = new AnotherDerived();

        // Act & Assert
        ExceptionAssert.ThrowsArgument(
            () => delta.CopyUnchangedValues(unrelatedEntity),
            "original",
            "Cannot use Delta of type 'Microsoft.AspNetCore.OData.Tests.Deltas.DeltaTest+Derived' on an entity of type 'Microsoft.AspNetCore.OData.Tests.Deltas.DeltaTest+AnotherDerived'.");
    }

    public static TheoryDataSet<string, string, object> ODataFormatter_Can_Read_Delta_DataSet
        => new TheoryDataSet<string, string, object>()
            {
                { "IntProperty", "23", 23 },
                { "LongProperty", String.Format(CultureInfo.InvariantCulture, "'{0}'", Int64.MaxValue), Int64.MaxValue }, // longs are serialized as strings in odata json
                { "LongProperty", String.Format(CultureInfo.InvariantCulture, "'{0}'", Int64.MinValue), Int64.MinValue }, // longs are serialized as strings in odata json
                { "NullableIntProperty", "null", null },
                { "BoolProperty", "true", true },
                { "NullableBoolProperty", "null", null },
                // TODO: Investigate how to add support for DataTime in webapi.odata, ODataLib v4 does not support it.
                // { "DateTimeProperty", "'1992-01-01'", new DateTime(1992, 1, 1) },
                { "DateTimeOffsetProperty", "'1992-01-01'", new DateTimeOffset(new DateTime(1992, 1, 1)) },
                { "NullableDateTimeOffsetProperty", "'1992-01-01'", new DateTimeOffset(new DateTime(1992, 1, 1)) },
                { "NullableDateTimeOffsetProperty", "null", null },
                { "DateProperty", "'1997-07-01'", new Date(1997, 7, 1) },
                { "NullableDateProperty", "null", null },
                { "TimeOfDayProperty", "'10:11:12.0130000'", new TimeOfDay(10, 11, 12, 13) },
                { "NullableTimeOfDayProperty", "null", null },
                { "StringProperty", "'42'", "42" },
                { "ComplexModelProperty", "{ 'ComplexIntProperty' : 42 }", new ComplexModel { ComplexIntProperty = 42 } },
                { "CollectionProperty", "[ 1, 2, 3 ]", new Collection<int> { 1, 2, 3} },
                { "ComplexModelCollectionProperty", "[ { 'ComplexIntProperty' : 42 } ]", new Collection<ComplexModel> { new ComplexModel { ComplexIntProperty = 42 } } }
            };

    public static TheoryDataSet<Type> TypedDelta_Returns_Correct_ExpectedClrType_And_ActualType_DataSet
        => new TheoryDataSet<Type>()
            {
                { typeof(SimpleOpenCustomer) },
                { typeof(SimpleVipCustomer) }
            };

    [Theory]
    [MemberData(nameof(TypedDelta_Returns_Correct_ExpectedClrType_And_ActualType_DataSet))]
    public void TypedDelta_Returns_Correct_ExpectedClrType_And_ActualType(Type actualType)
    {
        // Arrange
        ITypedDelta delta = new Delta<SimpleOpenCustomer>(actualType);

        // Act
        Type actualActualType = delta.StructuredType;
        Type actualExpectedType = delta.ExpectedClrType;

        // Assert
        Assert.Equal(typeof(SimpleOpenCustomer), actualExpectedType);
        Assert.Equal(actualType, actualActualType);
    }

    public static T GetDefaultValue<T>()
    {
        return default;
    }

    private class DeltaModel
    {
        public int IntProperty { get; set; }

        public int? NullableIntProperty { get; set; }

        public long LongProperty { get; set; }

        public long? NullableLongProperty { get; set; }

        public bool BoolProperty { get; set; }

        public bool? NullableBoolProperty { get; set; }

        public Guid GuidProperty { get; set; }

        public Guid? NullableGuidProperty { get; set; }

        public DateTimeOffset DateTimeOffsetProperty { get; set; }

        public DateTimeOffset? NullableDateTimeOffsetProperty { get; set; }

        public Date DateProperty { get; set; }

        public Date? NullableDateProperty { get; set; }

        public TimeOfDay TimeOfDayProperty { get; set; }

        public TimeOfDay? NullableTimeOfDayProperty { get; set; }

        public string StringProperty { get; set; }

        public ComplexModel ComplexModelProperty { get; set; }

        public Collection<int> CollectionProperty { get; set; }

        public Collection<ComplexModel> ComplexModelCollectionProperty { get; set; }
    }

    private class DeltaModelWithCollection
    {
        public DeltaModelWithCollection()
        {
            CollectionPropertyWithoutSet = new Collection<int>();
            ComplexModelCollectionPropertyWithOutSet = new Collection<ComplexModel>();
        }

        public Collection<int> CollectionPropertyWithoutSet { get; private set; }

        public Collection<ComplexModel> ComplexModelCollectionPropertyWithOutSet { get; private set; }
    }

    private class InvalidDeltaModel
    {
        public InvalidDeltaModel()
        {
            CollectionPropertyWithoutSetAndClear = new int[0];
        }

        public IEnumerable<int> CollectionPropertyWithoutSetAndNullValue { get; private set; }

        public IEnumerable<int> CollectionPropertyWithoutSetAndClear { get; private set; }
    }

    private class ComplexModel
    {
        public int ComplexIntProperty { get; set; }

        public int? ComplexNullableIntProperty { get; set; }

        public override bool Equals(object obj)
        {
            ComplexModel model = obj as ComplexModel;

            if (model == null)
            {
                return false;
            }

            return ComplexIntProperty == model.ComplexIntProperty && ComplexNullableIntProperty == model.ComplexNullableIntProperty;
        }

        public override int GetHashCode()
        {
            throw new NotImplementedException();
        }
    }

    private abstract class AbstractBase
    {
    }

    private class Base
    {
        public int BaseInt { get; set; }

        public string BaseString { get; set; }
    }

    private class Derived : Base
    {
        public int DerivedInt { get; set; }

        public string DerivedString { get; set; }
    }

    private class DerivedDerived : Derived
    {
        public int DerivedDerivedInt { get; set; }

        public string DerivedDerivedString { get; set; }
    }

    private class AnotherDerived : Base
    {
    }

    [DataContract(Namespace = "com.contoso", Name = "DeltaModelAlias")]
    private class DeltaModelWithAlias
    {
        [DataMember(Name = "StringPropertyAlias")]
        public string StringProperty { get; set; }

        [DataMember(Name = "ComplexModelPropertyAlias")]
        public ComplexModelWithAlias ComplexModelProperty { get; set; }

        [DataMember(Name = "CollectionPropertyAlias")]
        public Collection<int> CollectionProperty { get; set; }

        [DataMember(Name = "ComplexModelCollectionPropertyAlias")]
        public Collection<ComplexModelWithAlias> ComplexModelCollectionProperty { get; set; }
    }

    [DataContract(Namespace = "com.contoso", Name = "ComplexModelAlias")]
    private class ComplexModelWithAlias
    {
        [DataMember(Name = "ComplexIntPropertyAlias")]
        public int ComplexIntProperty { get; set; }

        [DataMember(Name = "ComplexNullableIntPropertyAlias")]
        public int? ComplexNullableIntProperty { get; set; }

        public override bool Equals(object obj)
        {
            ComplexModelWithAlias model = obj as ComplexModelWithAlias;

            if (model == null)
            {
                return false;
            }

            return ComplexIntProperty == model.ComplexIntProperty && ComplexNullableIntProperty == model.ComplexNullableIntProperty;
        }

        public override int GetHashCode()
        {
            throw new NotImplementedException();
        }
    }

    public class CustomerEntity
    {
        public int ID { get; set; }

        public string FirstName { get; set; }

        public string LastName { get; set; }

        public AddressEntity Address { get; set; }
    }

    public class MultiAddressCustomerEntity
    {
        public int ID { get; set; }

        public AddressEntity HomeAddress { get; set; }

        public AddressEntity WorkAddress { get; set; }
    }

    public class AddressEntity : IEquatable<AddressEntity>
    {
        public int ID { get; set; }

        public string StreetAddress { get; set; }

        public string City { get; set; }

        public string State { get; set; }

        public int ZipCode { get; set; }

        public override bool Equals(object obj)
        {
            return Equals(obj as AddressEntity);
        }

        public bool Equals(AddressEntity other)
        {
            if (other is null)
            {
                return false;
            }

            if (Object.ReferenceEquals(other, this))
            {
                return true;
            }

            return ID == other.ID &&
                   StreetAddress == other.StreetAddress &&
                   City == other.City &&
                   State == other.State &&
                   ZipCode == other.ZipCode;
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(ID, StreetAddress, City, State, ZipCode);
        }
    }

    public class DerivedAddressEntity : AddressEntity
    {
        public string Region { get; set; }
    }

    public class AddressWithDynamicContainer
    {
        public int ID { get; set; }

        public string City { get; set; }

        public IDictionary<string, object> Dynamics { get; set; }

        public IDictionary<string, object> NonSetDynamics { get; }
    }

    public class DeepCompanyEntity
    {
        public int ID { get; set; }

        public string Name { get; set; }

        public DeepDepartmentEntity Department { get; set; }
    }

    public class DeepDepartmentEntity
    {
        public int ID { get; set; }

        public string Name { get; set; }

        public DeepLocationEntity Location { get; set; }
    }

    public class DeepLocationEntity
    {
        public int ID { get; set; }

        public string City { get; set; }

        public string Building { get; set; }
    }

    public class ClearingDynamicDictionary : Dictionary<string, object>, IDictionary<string, object>
    {
        public Action OnClear { get; set; }

        public new void Clear()
        {
            base.Clear();
            OnClear?.Invoke();
        }
    }

    public class OpenDeltaEntity
    {
        public AddressEntity DeclaredAddress { get; set; }

        public OpenDeltaEntity DeclaredOpen { get; set; }

        public IDictionary<string, object> DynamicProperties { get; set; }
    }

    public class SiblingRootEntity
    {
        public SiblingParentEntity Parent { get; set; }
    }

    public class SiblingParentEntity
    {
        public AddressEntity Filtered { get; set; }

        public AddressEntity Safe { get; set; }

        public AddressEntity SecondFiltered { get; set; }
    }

    public class ChainEntity
    {
        public int Value { get; set; }

        public ChainEntity Next { get; set; }

        public AddressEntity Safe { get; set; }
    }

    public class EqualDelta<TEntity> : Delta<TEntity> where TEntity : class
    {
        public override bool Equals(object obj)
        {
            return obj is EqualDelta<TEntity>;
        }

        public override int GetHashCode()
        {
            return 0;
        }
    }

    public class CustomCopyAddressDelta : Delta<AddressEntity>
    {
        public new void CopyChangedValues(AddressEntity original)
        {
            original.City = "Custom";
        }
    }

    public class OpaqueAddressDelta : IDelta
    {
        private readonly Delta<AddressEntity> _inner = new Delta<AddressEntity>();

        public DeltaItemKind Kind => _inner.Kind;

        public void Clear() => _inner.Clear();

        public bool TrySetPropertyValue(string name, object value) => _inner.TrySetPropertyValue(name, value);

        public bool TryGetPropertyValue(string name, out object value) => _inner.TryGetPropertyValue(name, out value);

        public bool TryGetPropertyType(string name, out Type type) => _inner.TryGetPropertyType(name, out type);

        public IEnumerable<string> GetChangedPropertyNames() => _inner.GetChangedPropertyNames();

        public IEnumerable<string> GetUnchangedPropertyNames() => _inner.GetUnchangedPropertyNames();

        public IDictionary<string, object> GetDeltaNestedNavigationProperties() => _inner.GetDeltaNestedNavigationProperties();

        public AddressEntity GetInstance() => _inner.GetInstance();

        public void CopyChangedValues(AddressEntity original) => _inner.CopyChangedValues(original);
    }

    public class OpaqueBaseAddressDelta : Delta
    {
        private readonly OpaqueAddressDelta _inner = new OpaqueAddressDelta();

        public override DeltaItemKind Kind => _inner.Kind;

        public override void Clear() => _inner.Clear();

        public override bool TrySetPropertyValue(string name, object value) => _inner.TrySetPropertyValue(name, value);

        public override bool TryGetPropertyValue(string name, out object value) => _inner.TryGetPropertyValue(name, out value);

        public override bool TryGetPropertyType(string name, out Type type) => _inner.TryGetPropertyType(name, out type);

        public override IEnumerable<string> GetChangedPropertyNames() => _inner.GetChangedPropertyNames();

        public override IEnumerable<string> GetUnchangedPropertyNames() => _inner.GetUnchangedPropertyNames();

        public override IDictionary<string, object> GetDeltaNestedNavigationProperties() => _inner.GetDeltaNestedNavigationProperties();

        public AddressEntity GetInstance() => _inner.GetInstance();

        public void CopyChangedValues(AddressEntity original) => _inner.CopyChangedValues(original);
    }
}
