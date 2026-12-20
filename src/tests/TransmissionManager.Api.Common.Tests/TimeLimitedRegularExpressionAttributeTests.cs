using TransmissionManager.Api.Common.Attributes;

namespace TransmissionManager.Api.Common.Tests;

[Parallelizable(ParallelScope.All)]
internal sealed class TimeLimitedRegularExpressionAttributeTests
{
    [Test]
    public void IsValid_WhenTheMatchTimesOut_ReturnsFalse()
    {
        var attribute = new BacktrackingAttribute();

        var isValid = attribute.IsValid(new string('a', 30) + "!");

        Assert.That(isValid, Is.False);
    }

    // The value matches the second alternative, so only a timeout can reject it: the first
    // alternative's nested quantifiers backtrack exponentially before the second is tried.
    private sealed class BacktrackingAttribute() : TimeLimitedRegularExpressionAttribute("^((a+)+$|.*!$)");
}
