//-----------------------------------------------------------------------------
// <copyright file="IApplyQueryValidator.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System.Collections.Generic;

namespace Microsoft.AspNetCore.OData.Query.Validator;

/// <summary>
/// Provide the interface used to validate an <see cref="ApplyQueryOption"/>
/// based on the <see cref="ODataValidationSettings"/>.
/// </summary>
public interface IApplyQueryValidator
{
    /// <summary>
    /// Validates the OData query.
    /// </summary>
    /// <param name="applyQueryOption">The $apply query.</param>
    /// <param name="validationSettings">The validation settings.</param>
    void Validate(ApplyQueryOption applyQueryOption, ODataValidationSettings validationSettings);

    /// <summary>
    /// Attempts to validate the <see cref="ApplyQueryOption" />.
    /// </summary>
    /// <param name="applyQueryOption">The $apply query.</param>
    /// <param name="validationSettings">The validation settings.</param>
    /// <param name="validationErrors">Contains a collection of validation errors encountered, or an empty collection if validation succeeds.</param>
    /// <returns><see langword="true"/> if the validation succeeded; otherwise, <see langword="false"/>.</returns>
    bool TryValidate(ApplyQueryOption applyQueryOption, ODataValidationSettings validationSettings, out IEnumerable<string> validationErrors)
        => QueryValidatorHelpers.TryValidate(() => Validate(applyQueryOption, validationSettings), out validationErrors);
}
