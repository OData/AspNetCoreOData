//-----------------------------------------------------------------------------
// <copyright file="RequestPreferenceHelpers.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Microsoft.AspNetCore.OData.Extensions;

internal static class RequestPreferenceHelpers
{
    public const string PreferHeaderName = "Prefer";
    public const string ReturnContentHeaderValue = "return=representation";
    public const string ReturnNoContentHeaderValue = "return=minimal";
    public const string ODataMaxPageSize = "odata.maxpagesize";
    public const string MaxPageSize = "maxpagesize";

    internal static bool RequestPrefersReturnContent(IHeaderDictionary headers)
    {
        StringValues preferences;
        if (headers.TryGetValue(PreferHeaderName, out preferences))
        {
            return (preferences.FirstOrDefault(s => s.IndexOf(ReturnContentHeaderValue, StringComparison.OrdinalIgnoreCase) >= 0) != null);
        }
        return false;
    }

    internal static bool RequestPrefersReturnNoContent(IHeaderDictionary headers)
    {
        StringValues preferences;
        if (headers.TryGetValue(PreferHeaderName, out preferences))
        {
            return (preferences.FirstOrDefault(s => s.IndexOf(ReturnNoContentHeaderValue, StringComparison.OrdinalIgnoreCase) >= 0) != null);
        }
        return false;
    }

    internal static bool RequestPrefersMaxPageSize(IHeaderDictionary headers, out int pageSize)
    {
        pageSize = -1;
        StringValues preferences;
        if (headers.TryGetValue(PreferHeaderName, out preferences))
        {
            pageSize = GetMaxPageSize(preferences, MaxPageSize);
            if (pageSize < 0)
            {
                // maxpagesize supersedes odata.maxpagesize, so only fall back to odata.maxpagesize
                // when no maxpagesize preference was supplied.
                pageSize = GetMaxPageSize(preferences, ODataMaxPageSize);
            }

            // Preferred max page size is only honored when it is a positive integer.
            // A value of 0 (or any non-positive value) is not a meaningful page size; ignore it
            return pageSize > 0;
        }

        return false;
    }

    private static int GetMaxPageSize(IEnumerable<string> preferences, string preferenceHeaderName)
    {
        const int Failed = -1;
        foreach (string preference in preferences)
        {
            int matchIndex = IndexOfPreferenceName(preference, preferenceHeaderName);
            if (matchIndex < 0)
            {
                continue;
            }

            int index = matchIndex + preferenceHeaderName.Length;
            int start = index;
            int length = 0;
            // A bare token (e.g. "Prefer: maxpagesize" with no "=value"), should not throw
            if (index < preference.Length && preference[index++] == '=')
            {
                start = index;
                while (index < preference.Length && Char.IsDigit(preference[index]))
                {
                    index++;
                }

                length = index - start;
            }

            int pageSize = -1;
            // Preserve the existing digit boundary and culture-sensitive parsing, including custom signs.
            if (Int32.TryParse(preference.AsSpan(start, length), out pageSize))
            {
                return pageSize;
            }

            return Failed;
        }

        return Failed;
    }

    // Returns the index of the first occurrence of the preference name that is not part of a quoted-string value,
    // or -1 when the name only appears inside quoted strings.
    private static int IndexOfPreferenceName(string preference, string preferenceHeaderName)
    {
        bool inQuotes = false;
        for (int i = 0; i < preference.Length; i++)
        {
            char c = preference[i];
            if (inQuotes)
            {
                if (c == '\\')
                {
                    // Skip the escaped character so an escaped quote does not end the quoted string.
                    i++;
                }
                else if (c == '"')
                {
                    inQuotes = false;
                }
            }
            else if (c == '"')
            {
                inQuotes = true;
            }
            else if (preference.AsSpan(i).StartsWith(preferenceHeaderName, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    internal static string GetRequestPreferHeader(IHeaderDictionary headers)
    {
        StringValues values;
        if (headers.TryGetValue(PreferHeaderName, out values))
        {
            // If there are many "Prefer" headers, pick up the first one.
            return values.FirstOrDefault();
        }

        return null;
    }
}
