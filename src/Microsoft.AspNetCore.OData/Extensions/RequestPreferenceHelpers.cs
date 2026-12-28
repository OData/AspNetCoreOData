//-----------------------------------------------------------------------------
// <copyright file="RequestPreferenceHelpers.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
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
                // A parsed maxpagesize takes precedence, including zero (which is ignored rather than falling back).
                // Only an absent or unparseable maxpagesize allows fallback to odata.maxpagesize.
                pageSize = GetMaxPageSize(preferences, ODataMaxPageSize);
            }

            // Preferred max page size is only honored when it is a positive integer.
            // A value of 0 (or any non-positive value) is not a meaningful page size; ignore it
            return pageSize > 0;
        }

        return false;
    }

    private static int GetMaxPageSize(StringValues preferences, string preferenceHeaderName)
    {
        const int Failed = -1;
        // Repeated Prefer headers can produce multiple values; search them in order.
        foreach (string preference in preferences)
        {
            if (String.IsNullOrEmpty(preference))
            {
                continue;
            }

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

    // Returns the index of the first preference token outside quoted strings, or -1 when it is absent.
    private static int IndexOfPreferenceName(string preference, string preferenceHeaderName)
    {
        bool inQuotes = false;
        // Only the start of a header value or an unquoted comma can begin a preference; whitespace is ignored.
        bool atPreferenceStart = true;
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
                atPreferenceStart = false;
            }
            else if (c == ',')
            {
                atPreferenceStart = true;
            }
            else if (!Char.IsWhiteSpace(c))
            {
                if (atPreferenceStart && preference.AsSpan(i).StartsWith(preferenceHeaderName, StringComparison.OrdinalIgnoreCase))
                {
                    int end = i + preferenceHeaderName.Length;
                    // Reject longer names, but retain the existing handling of bare tokens and parameter separators.
                    if (end == preference.Length || preference[end] is '=' or ',' or ';' || Char.IsWhiteSpace(preference[end]))
                    {
                        return i;
                    }
                }

                atPreferenceStart = false;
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
