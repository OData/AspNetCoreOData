//-----------------------------------------------------------------------------
// <copyright file="RequestPreferenceHelpersTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OData.Extensions;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace Microsoft.AspNetCore.OData.Tests.Extensions;

public class RequestPreferenceHelpersTests
{
    [Theory]
    [InlineData("", false, -1)]
    [InlineData("maxpagesize=", false, -1)]
    [InlineData("maxpagesize=0", false, 0)]
    [InlineData("maxpagesize=1", true, 1)]
    [InlineData("maxpagesize=2147483647", true, int.MaxValue)]
    [InlineData("maxpagesize=2147483648", false, -1)]
    [InlineData("maxpagesize=12.4", true, 12)]
    [InlineData("maxpagesize=12text", true, 12)]
    [InlineData("maxpagesize=+2", false, -1)]
    [InlineData("maxpagesize= 2", false, -1)]
    [InlineData("maxpagesize=\u0661", false, -1)]
    [InlineData("MAXPAGESIZE=2", true, 2)]
    [InlineData("odata.maxpagesize=3", true, 3)]
    [InlineData("maxpagesize=0,odata.maxpagesize=3", false, 0)]
    public void PageSizePreferencePreservesNumericPrefix(string preference, bool expected, int expectedSize)
    {
        var headers = new HeaderDictionary { ["Prefer"] = preference };
        Assert.Equal(expected, RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int size));
        Assert.Equal(expectedSize, size);
    }

    [Theory]
    [InlineData("note=\"maxpagesize=1\", maxpagesize=500", 500)]
    [InlineData("note=\"maxpagesize=1\", odata.maxpagesize=500", 500)]
    [InlineData("note=\"maxpagesize=500\", maxpagesize=7", 7)]
    [InlineData("maxpagesize=500, note=\"maxpagesize=1\"", 500)]
    [InlineData("note=\"a, maxpagesize=1\", maxpagesize=500", 500)]
    [InlineData("note=\"a\\\"maxpagesize=1\", maxpagesize=500", 500)]
    public void PageSizePreferenceIgnoresNameInsideQuotedString(string preference, int expectedSize)
    {
        var headers = new HeaderDictionary { ["Prefer"] = preference };
        Assert.True(RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int size));
        Assert.Equal(expectedSize, size);
    }

    [Theory]
    [InlineData("note=\"maxpagesize=1\"")]
    [InlineData("note=\"odata.maxpagesize=1\"")]
    [InlineData("note=\"maxpagesize=1\", note2=\"maxpagesize=2\"")]
    public void PageSizePreferenceReturnsFalse_WhenNameOnlyAppearsInsideQuotedString(string preference)
    {
        var headers = new HeaderDictionary { ["Prefer"] = preference };
        Assert.False(RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int size));
        Assert.Equal(-1, size);
    }

    [Fact]
    public void PageSizePreferenceFindsValue_InLaterPreferHeaderValue()
    {
        var headers = new HeaderDictionary
        {
            ["Prefer"] = new StringValues(new[] { "note=\"maxpagesize=1\"", "maxpagesize=500" })
        };
        Assert.True(RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int size));
        Assert.Equal(500, size);
    }

    [Fact]
    public void PageSizePreferencePreservesCurrentCultureSigns()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            culture.NumberFormat.PositiveSign = "1";
            culture.NumberFormat.NegativeSign = "\u0661";
            CultureInfo.CurrentCulture = culture;
            var headers = new HeaderDictionary { ["Prefer"] = "maxpagesize=123" };
            Assert.True(RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int size));
            Assert.Equal(23, size);
            headers["Prefer"] = "maxpagesize=\u06612";
            Assert.False(RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out size));
            Assert.Equal(-1, size);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void PageSizePreferenceDoesNotAllocateDigitStrings()
    {
        var headers = new HeaderDictionary { ["Prefer"] = "maxpagesize=" + new string('0', 4096) + "7" };
        Assert.True(RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out _));
        long before = GC.GetAllocatedBytesForCurrentThread();
        bool result = RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int size);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(result);
        Assert.Equal(7, size);
        Assert.True(allocated < 4096, $"Allocated {allocated} bytes.");
    }

    [Fact]
    public void RequestPrefersMaxPageSize_ReturnsFalse_WithPreferHeader()
    {
        // Arrange
        HeaderDictionary headers = new HeaderDictionary();

        // Act & Assert
        Assert.False(RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out _));
    }

    [Theory]
    [InlineData("maxpagesize=5")]
    [InlineData("odata.maxpagesize=5")]
    public void RequestPrefersMaxPageSize_ReturnsPageSize_WithPreferValue(string preferValue)
    {
        // Arrange
        HeaderDictionary headers = new HeaderDictionary(
            new Dictionary<string, StringValues>(StringComparer.OrdinalIgnoreCase)
            {
                { "Prefer", preferValue }
            });

        // Act & Assert
        Assert.True(RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int pageSize));
        Assert.Equal(5, pageSize);
    }

    [Theory]
    [InlineData("maxpagesize=0")]
    [InlineData("odata.maxpagesize=0")]
    public void RequestPrefersMaxPageSize_ReturnsFalse_WhenPreferredMaxPageSizeIsZero(string preferValue)
    {
        // Arrange
        // A client-supplied max page size of 0 must not be treated as a valid preference.
        HeaderDictionary headers = new HeaderDictionary(
            new Dictionary<string, StringValues>(StringComparer.OrdinalIgnoreCase)
            {
                { "Prefer", preferValue }
            });

        // Act & Assert
        Assert.False(RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int pageSize));
        Assert.Equal(0, pageSize);
    }

    [Theory]
    [InlineData("maxpagesize")]
    [InlineData("odata.maxpagesize")]
    [InlineData("maxpagesize=")]
    [InlineData("odata.maxpagesize=")]
    public void RequestPrefersMaxPageSize_ReturnsFalse_AndDoesNotThrow_ForMalformedPreference(string preferValue)
    {
        // Arrange
        // A bare token (no "=value") or a trailing "=" with no digits must not throw
        // (reliability: previously an IndexOutOfRangeException surfaced as an unhandled 500).
        HeaderDictionary headers = new HeaderDictionary(
            new Dictionary<string, StringValues>(StringComparer.OrdinalIgnoreCase)
            {
                { "Prefer", preferValue }
            });

        // Act & Assert
        Assert.False(RequestPreferenceHelpers.RequestPrefersMaxPageSize(headers, out int pageSize));
        Assert.Equal(-1, pageSize);
    }
}
