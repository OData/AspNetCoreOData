//-----------------------------------------------------------------------------
// <copyright file="IAsyncPagingResult.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
//------------------------------------------------------------------------------

namespace Microsoft.AspNetCore.OData.Query.Container;

internal interface IAsyncPagingResult
{
    int PageSize { get; }

    bool IsTruncated { get; }

    bool IsCompleted { get; }

    bool UseOffsetPaging { get; }
}
