using Microsoft.AspNetCore.Components.Forms;
using TransmissionManager.Web.Pages;

namespace TransmissionManager.Web.Tests.Pages;

[Parallelizable(ParallelScope.All)]
internal sealed class AddTorrentPageTests
{
    [Test]
    public async Task AddTorrentAsync_WhenValidationFaults_SaysTheFormCouldNotBeValidated()
    {
        var page = new TestAddTorrentPage();
        var editContext = new EditContext(new object());
        editContext.OnValidationRequested += static (_, e) =>
            e.AddAsyncValidator(static _ => Task.FromException(new InvalidOperationException()));

        await page.AddTorrentAsync(editContext).ConfigureAwait(false);

        Assert.That(page.CurrentMessage, Does.Contain("could not be validated"));
    }

    private sealed class TestAddTorrentPage : AddTorrentPage
    {
        public string CurrentMessage => Message;
    }
}
