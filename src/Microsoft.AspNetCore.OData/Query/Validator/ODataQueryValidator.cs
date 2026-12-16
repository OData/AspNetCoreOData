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
        try
        {
            if (options.Compute != null)
            {
                ValidateQueryOptionAllowed(AllowedQueryOptions.Compute, validationSettings.AllowedQueryOptions);
                options.Compute.Validate(validationSettings);
            }
        }
        catch (Exception exception) when (QueryValidatorHelpers.IsValidationException(exception))
        {
            (errors ??= new List<string>()).Add(exception.Message);
        }

        try
        {
            if (options.Apply != null)
            {
                ValidateQueryOptionAllowed(AllowedQueryOptions.Apply, validationSettings.AllowedQueryOptions);
                if (options.Apply.ApplyClause != null)
                {
                    options.Apply.Validate(validationSettings);
                }
            }
        }
        catch (Exception exception) when (QueryValidatorHelpers.IsValidationException(exception))
        {
            (errors ??= new List<string>()).Add(exception.Message);
        }

        try
        {
            if (options.Skip != null)
            {
                ValidateQueryOptionAllowed(AllowedQueryOptions.Skip, validationSettings.AllowedQueryOptions);
                options.Skip.Validate(validationSettings);
            }
        }
        catch (Exception exception) when (QueryValidatorHelpers.IsValidationException(exception))
        {
            (errors ??= new List<string>()).Add(exception.Message);
        }

        try
        {
            if (options.Top != null)
            {
                ValidateQueryOptionAllowed(AllowedQueryOptions.Top, validationSettings.AllowedQueryOptions);
                options.Top.Validate(validationSettings);
            }
        }
        catch (Exception exception) when (QueryValidatorHelpers.IsValidationException(exception))
        {
            (errors ??= new List<string>()).Add(exception.Message);
        }

        try
        {
            if (options.OrderBy != null)
            {
                ValidateQueryOptionAllowed(AllowedQueryOptions.OrderBy, validationSettings.AllowedQueryOptions);
                options.OrderBy.Validate(validationSettings);
            }
        }
        catch (Exception exception) when (QueryValidatorHelpers.IsValidationException(exception))
        {
            (errors ??= new List<string>()).Add(exception.Message);
        }

        try
        {
            if (options.Filter != null)
            {
                ValidateQueryOptionAllowed(AllowedQueryOptions.Filter, validationSettings.AllowedQueryOptions);
                options.Filter.Validate(validationSettings);
            }
        }
        catch (Exception exception) when (QueryValidatorHelpers.IsValidationException(exception))
        {
            (errors ??= new List<string>()).Add(exception.Message);
        }

        try
        {
            if (options.Search != null)
            {
                ValidateQueryOptionAllowed(AllowedQueryOptions.Search, validationSettings.AllowedQueryOptions);
                options.Search.Validate(validationSettings);
            }
        }
        catch (Exception exception) when (QueryValidatorHelpers.IsValidationException(exception))
        {
            (errors ??= new List<string>()).Add(exception.Message);
        }

        try
        {
            if (options.Count != null || options.Request.IsCountRequest())
            {
                ValidateQueryOptionAllowed(AllowedQueryOptions.Count, validationSettings.AllowedQueryOptions);
                options.Count?.Validate(validationSettings);
            }
        }
        catch (Exception exception) when (QueryValidatorHelpers.IsValidationException(exception))
        {
            (errors ??= new List<string>()).Add(exception.Message);
        }

        try
        {
            if (options.SkipToken != null || options.RawValues.SkipToken != null)
            {
                ValidateQueryOptionAllowed(AllowedQueryOptions.SkipToken, validationSettings.AllowedQueryOptions);
                options.SkipToken?.Validate(validationSettings);
            }
        }
        catch (Exception exception) when (QueryValidatorHelpers.IsValidationException(exception))
        {
            (errors ??= new List<string>()).Add(exception.Message);
        }

        bool validateSelectExpand = true;
        try
        {
            if (options.RawValues.Expand != null)
            {
                ValidateNotEmptyOrWhitespace(options.RawValues.Expand);
                ValidateQueryOptionAllowed(AllowedQueryOptions.Expand, validationSettings.AllowedQueryOptions);
            }
        }
        catch (Exception exception) when (QueryValidatorHelpers.IsValidationException(exception))
        {
            (errors ??= new List<string>()).Add(exception.Message);
            validateSelectExpand = false;
        }

        try
        {
            if (options.RawValues.Select != null)
            {
                ValidateNotEmptyOrWhitespace(options.RawValues.Select);
                ValidateQueryOptionAllowed(AllowedQueryOptions.Select, validationSettings.AllowedQueryOptions);
            }
        }
        catch (Exception exception) when (QueryValidatorHelpers.IsValidationException(exception))
        {
            (errors ??= new List<string>()).Add(exception.Message);
            validateSelectExpand = false;
        }

        try
        {
            // The combined clause cannot be validated after either prerequisite is rejected.
            if (validateSelectExpand && options.SelectExpand != null)
            {
                options.SelectExpand.Validate(validationSettings);
            }
        }
        catch (Exception exception) when (QueryValidatorHelpers.IsValidationException(exception))
        {
            (errors ??= new List<string>()).Add(exception.Message);
        }

        try
        {
            if (options.RawValues.Format != null)
            {
                ValidateQueryOptionAllowed(AllowedQueryOptions.Format, validationSettings.AllowedQueryOptions);
            }
        }
        catch (Exception exception) when (QueryValidatorHelpers.IsValidationException(exception))
        {
            (errors ??= new List<string>()).Add(exception.Message);
        }

        try
        {
            if (options.RawValues.DeltaToken != null)
            {
                ValidateQueryOptionAllowed(AllowedQueryOptions.DeltaToken, validationSettings.AllowedQueryOptions);
            }
        }
        catch (Exception exception) when (QueryValidatorHelpers.IsValidationException(exception))
        {
            (errors ??= new List<string>()).Add(exception.Message);
        }

        validationErrors = errors is null ? Array.Empty<string>() : errors;
        return errors is null;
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
