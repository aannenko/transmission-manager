using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace TransmissionManager.Api.Common.Attributes;

/// <summary>
/// Specifies that a value must match a regular expression before the match times out.
/// </summary>
/// <remarks>
/// A derived pattern must match any value it accepts well within the 50-millisecond match timeout,
/// so a value whose match times out is treated as invalid rather than as a fault.
/// </remarks>
public abstract class TimeLimitedRegularExpressionAttribute : RegularExpressionAttribute
{
    /// <summary>Initializes a validator for <paramref name="pattern"/>.</summary>
    /// <param name="pattern">The regular expression a valid value must match.</param>
    protected TimeLimitedRegularExpressionAttribute([StringSyntax(StringSyntaxAttribute.Regex)] string pattern)
        : base(pattern)
    {
        MatchTimeoutInMilliseconds = 50;
    }

    /// <summary>Determines whether the value matches the pattern before the match times out.</summary>
    /// <param name="value">The value to check.</param>
    /// <returns>
    /// <see langword="true"/> if the value is <see langword="null"/>, empty or matches the pattern;
    /// <see langword="false"/> if it does not match or its match times out.
    /// </returns>
    public sealed override bool IsValid(object? value)
    {
        try
        {
            return base.IsValid(value);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
