namespace TransmissionManager.TorrentSources.Tests;

[Parallelizable(ParallelScope.All)]
internal sealed class ExceptionExtensionsTests
{
    [Test]
    public void IsUndecodableContent_WhenInvalidOperationExceptionIsNotTheDecoders_ReturnsFalse()
    {
        InvalidOperationException exception;
        try
        {
            throw new InvalidOperationException();
        }
        catch (InvalidOperationException e)
        {
            exception = e;
        }

        Assert.That(exception.IsUndecodableContent(), Is.False);
    }
}
