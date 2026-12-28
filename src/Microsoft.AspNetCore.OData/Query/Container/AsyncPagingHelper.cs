//-----------------------------------------------------------------------------
// <copyright file="AsyncPagingHelper.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;

namespace Microsoft.AspNetCore.OData.Query.Container;

internal static class AsyncPagingHelper
{
    internal static bool SupportsAsync(IQueryable query)
    {
        return !query.ElementType.IsValueType && typeof(IAsyncEnumerable<>).MakeGenericType(query.ElementType).IsInstanceOfType(query);
    }

    internal static object Create(object source, Type elementType, int pageSize, bool useOffsetPaging = false, long skip = 0, long? top = null, int bufferSize = 1)
    {
        _ = checked(pageSize + 1);
        return Activator.CreateInstance(typeof(TruncatedAsyncEnumerable<>).MakeGenericType(elementType), source, pageSize, useOffsetPaging, skip, top, bufferSize);
    }
}
