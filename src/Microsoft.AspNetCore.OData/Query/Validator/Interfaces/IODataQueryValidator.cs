//-----------------------------------------------------------------------------
// <copyright file="IODataQueryValidator.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System.Collections.Generic;

namespace Microsoft.AspNetCore.OData.Query.Validator;

/// <summary>
/// Provide the interface used to validate a <see cref="ODataQueryOptions"/>
/// based on the <see cref="ODataValidationSettings"/>.
/// </summary>
public interface IODataQueryValidator
{
    /// <summary>
    /// Validates the <see cref="ODataQueryOptions" />.
    /// </summary>
    /// <param name="options">The OData query options to validate.</param>
    /// <param name="validationSettings">The validation settings.</param>
    void Validate(ODataQueryOptions options, ODataValidationSettings validationSettings);

    /// <summary>
    /// Attempts to validate the <see cref="ODataQueryOptions" />.
    /// </summary>
    /// <param name="options">The OData query options to validate.</param>
    /// <param name="validationSettings">The validation settings.</param>
    /// <param name="validationErrors">When this method returns, contains a collection of validation errors encountered, or an empty collection if validation succeeds.</param>
    /// <returns>True if the validation succeeded; otherwise, false.</returns>
    bool TryValidate(ODataQueryOptions options, ODataValidationSettings validationSettings, out IEnumerable<string> validationErrors)
        => QueryValidatorHelpers.TryValidate(() => Validate(options, validationSettings), out validationErrors);
}
