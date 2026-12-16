//-----------------------------------------------------------------------------
// <copyright file="ODataQueryValidator.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.OData.Extensions;
using Microsoft.OData;

namespace Microsoft.AspNetCore.OData.Query.Validator;

/// <summary>
/// Represents a validator used to validate OData queries based on the <see cref="ODataValidationSettings"/>.
/// </summary>
public class ODataQueryValidator : IODataQueryValidator
{
    private readonly bool _validateIsOverridden;

    /// <summary>
    /// Initializes a new instance of the <see cref="ODataQueryValidator"/> class.
    /// </summary>
    public ODataQueryValidator()
    {
        // Preserve existing custom validation without caching application types or sharing request state.
        _validateIsOverridden = GetType() != typeof(ODataQueryValidator) && new Action<ODataQueryOptions, ODataValidationSettings>(Validate).Method.DeclaringType != typeof(ODataQueryValidator);
    }

    /// <summary>
    /// Validates the OData query.
    /// </summary>
    /// <param name="options">The OData query to validate.</param>
    /// <param name="validationSettings">The validation settings.</param>
    public virtual void Validate(ODataQueryOptions options, ODataValidationSettings validationSettings)
    {
        if (options == null)
        {
            throw Error.ArgumentNull("options");
        }

        if (validationSettings == null)
        {
            throw Error.ArgumentNull("validationSettings");
        }

        // Validate each query options
        if (options.Compute != null)
        {
            ValidateQueryOptionAllowed(AllowedQueryOptions.Compute, validationSettings.AllowedQueryOptions);
            options.Compute.Validate(validationSettings);
        }

        if (options.Apply?.ApplyClause != null)
        {
            ValidateQueryOptionAllowed(AllowedQueryOptions.Apply, validationSettings.AllowedQueryOptions);
            options.Apply.Validate(validationSettings);
        }

        if (options.Skip != null)
        {
            ValidateQueryOptionAllowed(AllowedQueryOptions.Skip, validationSettings.AllowedQueryOptions);
            options.Skip.Validate(validationSettings);
        }

        if (options.Top != null)
        {
            ValidateQueryOptionAllowed(AllowedQueryOptions.Top, validationSettings.AllowedQueryOptions);
            options.Top.Validate(validationSettings);
        }

        if (options.OrderBy != null)
        {
            ValidateQueryOptionAllowed(AllowedQueryOptions.OrderBy, validationSettings.AllowedQueryOptions);
            options.OrderBy.Validate(validationSettings);
        }

        if (options.Filter != null)
        {
            ValidateQueryOptionAllowed(AllowedQueryOptions.Filter, validationSettings.AllowedQueryOptions);
            options.Filter.Validate(validationSettings);
        }

        if (options.Search != null)
        {
            ValidateQueryOptionAllowed(AllowedQueryOptions.Search, validationSettings.AllowedQueryOptions);
            options.Search.Validate(validationSettings);
        }

        if (options.Count != null || options.Request.IsCountRequest())
        {
            ValidateQueryOptionAllowed(AllowedQueryOptions.Count, validationSettings.AllowedQueryOptions);

            if (options.Count != null)
            {
                options.Count.Validate(validationSettings);
            }
        }

        if (options.SkipToken != null)
        {
            ValidateQueryOptionAllowed(AllowedQueryOptions.SkipToken, validationSettings.AllowedQueryOptions);
            options.SkipToken.Validate(validationSettings);
        }

        if (options.RawValues.Expand != null)
        {
            ValidateNotEmptyOrWhitespace(options.RawValues.Expand);
            ValidateQueryOptionAllowed(AllowedQueryOptions.Expand, validationSettings.AllowedQueryOptions);
        }

        if (options.RawValues.Select != null)
        {
            ValidateNotEmptyOrWhitespace(options.RawValues.Select);
            ValidateQueryOptionAllowed(AllowedQueryOptions.Select, validationSettings.AllowedQueryOptions);
        }

        if (options.SelectExpand != null)
        {
            options.SelectExpand.Validate(validationSettings);
        }

        if (options.RawValues.Format != null)
        {
            ValidateQueryOptionAllowed(AllowedQueryOptions.Format, validationSettings.AllowedQueryOptions);
        }

        if (options.RawValues.SkipToken != null)
        {
            ValidateQueryOptionAllowed(AllowedQueryOptions.SkipToken, validationSettings.AllowedQueryOptions);
        }

        if (options.RawValues.DeltaToken != null)
        {
            ValidateQueryOptionAllowed(AllowedQueryOptions.DeltaToken, validationSettings.AllowedQueryOptions);
        }
    }

    /// <summary>
    /// Attempts to validate independent query options and collects their validation errors.
    /// </summary>
    /// <param name="options">The OData query to validate.</param>
    /// <param name="validationSettings">The settings used for validation.</param>
    /// <param name="validationErrors">Contains the first error from each invalid independent query option, or an empty collection if validation succeeds.</param>
    /// <returns>True if validation is successful; otherwise, false.</returns>
    /// <remarks>An override of <see cref="Validate"/> is invoked instead of the default error aggregation.</remarks>
    public virtual bool TryValidate(ODataQueryOptions options, ODataValidationSettings validationSettings, out IEnumerable<string> validationErrors)
    {
        if (_validateIsOverridden || options == null || validationSettings == null)
        {
            try
            {
                Validate(options, validationSettings);
            }
            catch (Exception exception) when (QueryValidatorHelpers.IsValidationException(exception))
            {
                validationErrors = new[] { exception.Message };
                return false;
            }

            validationErrors = Array.Empty<string>();
            return true;
        }

        List<string> errors = null;
        if (options.Compute != null && TryValidateQueryOptionAllowed(AllowedQueryOptions.Compute, validationSettings.AllowedQueryOptions, ref errors) && !options.Compute.TryValidate(validationSettings, out IEnumerable<string> computeErrors))
        {
            (errors ??= new List<string>()).AddRange(computeErrors);
        }

        if (options.Apply != null && TryValidateQueryOptionAllowed(AllowedQueryOptions.Apply, validationSettings.AllowedQueryOptions, ref errors))
        {
            try
            {
                // Parse the shared clause even when the option's validator is disabled.
                if (options.Apply.ApplyClause != null && !options.Apply.TryValidate(validationSettings, out IEnumerable<string> applyErrors))
                {
                    (errors ??= new List<string>()).AddRange(applyErrors);
                }
            }
            catch (Exception exception) when (QueryValidatorHelpers.IsValidationException(exception))
            {
                (errors ??= new List<string>()).Add(exception.Message);
            }
        }

        if (options.Skip != null && TryValidateQueryOptionAllowed(AllowedQueryOptions.Skip, validationSettings.AllowedQueryOptions, ref errors) && !options.Skip.TryValidate(validationSettings, out IEnumerable<string> skipErrors))
        {
            (errors ??= new List<string>()).AddRange(skipErrors);
        }

        if (options.Top != null && TryValidateQueryOptionAllowed(AllowedQueryOptions.Top, validationSettings.AllowedQueryOptions, ref errors) && !options.Top.TryValidate(validationSettings, out IEnumerable<string> topErrors))
        {
            (errors ??= new List<string>()).AddRange(topErrors);
        }

        if (options.OrderBy != null && TryValidateQueryOptionAllowed(AllowedQueryOptions.OrderBy, validationSettings.AllowedQueryOptions, ref errors) && !options.OrderBy.TryValidate(validationSettings, out IEnumerable<string> orderByErrors))
        {
            (errors ??= new List<string>()).AddRange(orderByErrors);
        }

        if (options.Filter != null && TryValidateQueryOptionAllowed(AllowedQueryOptions.Filter, validationSettings.AllowedQueryOptions, ref errors) && !options.Filter.TryValidate(validationSettings, out IEnumerable<string> filterErrors))
        {
            (errors ??= new List<string>()).AddRange(filterErrors);
        }

        if (options.Search != null && TryValidateQueryOptionAllowed(AllowedQueryOptions.Search, validationSettings.AllowedQueryOptions, ref errors) && !options.Search.TryValidate(validationSettings, out IEnumerable<string> searchErrors))
        {
            (errors ??= new List<string>()).AddRange(searchErrors);
        }

        if ((options.Count != null || options.Request.IsCountRequest()) && TryValidateQueryOptionAllowed(AllowedQueryOptions.Count, validationSettings.AllowedQueryOptions, ref errors) && options.Count != null && !options.Count.TryValidate(validationSettings, out IEnumerable<string> countErrors))
        {
            (errors ??= new List<string>()).AddRange(countErrors);
        }

        if ((options.SkipToken != null || options.RawValues.SkipToken != null) && TryValidateQueryOptionAllowed(AllowedQueryOptions.SkipToken, validationSettings.AllowedQueryOptions, ref errors) && options.SkipToken != null && !options.SkipToken.TryValidate(validationSettings, out IEnumerable<string> skipTokenErrors))
        {
            (errors ??= new List<string>()).AddRange(skipTokenErrors);
        }

        bool validateExpand = TryValidateSelectExpandQueryOption(options.RawValues.Expand, AllowedQueryOptions.Expand, validationSettings.AllowedQueryOptions, ref errors);
        bool validateSelect = TryValidateSelectExpandQueryOption(options.RawValues.Select, AllowedQueryOptions.Select, validationSettings.AllowedQueryOptions, ref errors);
        if (validateSelect && validateExpand && options.SelectExpand != null && !options.SelectExpand.TryValidate(validationSettings, out IEnumerable<string> selectExpandErrors))
        {
            (errors ??= new List<string>()).AddRange(selectExpandErrors);
        }

        if (options.RawValues.Format != null)
        {
            TryValidateQueryOptionAllowed(AllowedQueryOptions.Format, validationSettings.AllowedQueryOptions, ref errors);
        }

        if (options.RawValues.DeltaToken != null)
        {
            TryValidateQueryOptionAllowed(AllowedQueryOptions.DeltaToken, validationSettings.AllowedQueryOptions, ref errors);
        }

        validationErrors = errors is null ? Array.Empty<string>() : errors;
        return errors is null;
    }

    private static bool TryValidateQueryOptionAllowed(AllowedQueryOptions queryOption, AllowedQueryOptions allowed, ref List<string> errors)
    {
        if ((queryOption & allowed) != AllowedQueryOptions.None)
        {
            return true;
        }

        (errors ??= new List<string>()).Add(Error.Format(SRResources.NotAllowedQueryOption, queryOption, "AllowedQueryOptions"));
        return false;
    }

    private static bool TryValidateSelectExpandQueryOption(string rawValue, AllowedQueryOptions queryOption, AllowedQueryOptions allowed, ref List<string> errors)
    {
        if (rawValue == null)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(rawValue))
        {
            (errors ??= new List<string>()).Add(SRResources.SelectExpandEmptyOrWhitespace);
            return false;
        }

        return TryValidateQueryOptionAllowed(queryOption, allowed, ref errors);
    }

    private static void ValidateQueryOptionAllowed(AllowedQueryOptions queryOption, AllowedQueryOptions allowed)
    {
        if ((queryOption & allowed) == AllowedQueryOptions.None)
        {
            throw new ODataException(Error.Format(SRResources.NotAllowedQueryOption, queryOption, "AllowedQueryOptions"));
        }
    }

    private static void ValidateNotEmptyOrWhitespace(string rawValue)
    {
        if (rawValue != null && string.IsNullOrWhiteSpace(rawValue))
        {
            throw new ODataException(SRResources.SelectExpandEmptyOrWhitespace);
        }
    }
}
