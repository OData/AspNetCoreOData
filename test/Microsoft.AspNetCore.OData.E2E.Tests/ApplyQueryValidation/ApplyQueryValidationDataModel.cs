//-----------------------------------------------------------------------------
// <copyright file="ApplyQueryValidationDataModel.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System.Collections.Generic;
using System.Linq;
using Microsoft.OData.ModelBuilder;

namespace Microsoft.AspNetCore.OData.E2E.Tests.ApplyQueryValidation
{
    /// <summary>
    /// The entity used by the apply/compute query validation tests. It carries allowed properties
    /// (<see cref="Name"/>, <see cref="Amount"/>), a not-filterable string and numeric property
    /// (<see cref="RestrictedName"/>, <see cref="RestrictedAmount"/>) and a property that is configured
    /// as not selectable through model-bound query settings (<see cref="NotSelectableName"/>).
    /// </summary>
    public class ApplyValidationItem
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public int Amount { get; set; }
        public string PathRestrictedValue { get; set; }

        // Configured as not selectable via model-bound query settings in the EDM model.
        public string NotSelectableName { get; set; }

        [NotFilterable]
        public string RestrictedName { get; set; }

        [NotFilterable]
        public int RestrictedAmount { get; set; }

        public ApplyValidationPathData RestrictedPath { get; set; }
        public ApplyValidationPathData AllowedPath { get; set; }
        public ApplyValidationItem PathFunctionSource { get; set; }
        public ApplyValidationItem CastSource { get; set; }
        [NotFilterable]
        public ApplyValidationItem RestrictedFunctionSource { get; set; }
        public IList<ApplyValidationItem> PathRestrictedRelated { get; set; }

        // A self-referencing collection so entity-set aggregates (aggregate(Related(... with ...)))
        // can be exercised end-to-end.
        public IList<ApplyValidationItem> Related { get; set; }
    }

    /// <summary>
    /// A deterministic in-memory data source for <see cref="ApplyValidationItem"/>.
    /// </summary>
    public static class ApplyValidationDataSource
    {
        private static readonly List<ApplyValidationItem> Data = BuildData();

        private static List<ApplyValidationItem> BuildData()
        {
            var item1 = new ApplyValidationItem
            {
                Id = 1,
                Name = "Alpha",
                Amount = 10,
                NotSelectableName = "S1",
                RestrictedName = "R1",
                RestrictedAmount = 100,
                RestrictedPath = new ApplyValidationPathData { Id = 11, Value = "restricted-alpha", Other = "A1" },
                AllowedPath = new ApplyValidationPathData { Id = 21, Value = "allowed-alpha", Other = "A2" }
            };
            var item2 = new ApplyValidationItem
            {
                Id = 2,
                Name = "Beta",
                Amount = 20,
                NotSelectableName = "S2",
                RestrictedName = "R2",
                RestrictedAmount = 200,
                RestrictedPath = new ApplyValidationPathData { Id = 12, Value = "restricted-beta", Other = "B1" },
                AllowedPath = new ApplyValidationPathData { Id = 22, Value = "allowed-beta", Other = "B2" }
            };
            var item3 = new ApplyValidationItem
            {
                Id = 3,
                Name = "Alpha",
                Amount = 30,
                NotSelectableName = "S3",
                RestrictedName = "R3",
                RestrictedAmount = 300,
                RestrictedPath = new ApplyValidationPathData { Id = 13, Value = "restricted-gamma", Other = "C1" },
                AllowedPath = new ApplyValidationPathData { Id = 23, Value = "allowed-gamma", Other = "C2" }
            };

            item1.Related = new List<ApplyValidationItem> { item2, item3 };
            item2.Related = new List<ApplyValidationItem> { item3 };
            item3.Related = new List<ApplyValidationItem> { item1 };

            return new List<ApplyValidationItem> { item1, item2, item3 };
        }

        public static IQueryable<ApplyValidationItem> Items => Data.AsQueryable();
    }

    public class ApplyValidationPathData
    {
        public int Id { get; set; }
        public string Value { get; set; }
        public string Other { get; set; }
    }

    public class ApplyValidationDerivedItem : ApplyValidationItem
    {
        public string DerivedRestricted { get; set; }
    }

    public static class DepthValidationDataSource
    {
        private static readonly List<ApplyValidationItem> Data;

        static DepthValidationDataSource()
        {
            var nullCollection = new ApplyValidationItem { Id = 1, Name = "Null", Amount = 10 };
            var emptyCollection = new ApplyValidationItem { Id = 2, Name = "Empty", Amount = 20, Related = new List<ApplyValidationItem>() };
            var singleCollection = new ApplyValidationItem { Id = 3, Name = "Single", Amount = 30, Related = new List<ApplyValidationItem> { emptyCollection } };
            var multipleCollection = new ApplyValidationItem { Id = 4, Name = "Multiple", Amount = 40, Related = new List<ApplyValidationItem> { emptyCollection, singleCollection } };
            var cyclicCollection = new ApplyValidationItem { Id = 5, Name = "Cyclic", Amount = 50 };
            cyclicCollection.Related = new List<ApplyValidationItem> { cyclicCollection, multipleCollection };

            Data = new List<ApplyValidationItem> { nullCollection, emptyCollection, singleCollection, multipleCollection, cyclicCollection };
        }

        public static IQueryable<ApplyValidationItem> Items => Data.Where(item => item.Id >= 3).AsQueryable();

        public static IQueryable<ApplyValidationItem> CollectionShapeItems => Data.AsQueryable();
    }
}
