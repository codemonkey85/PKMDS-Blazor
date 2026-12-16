using MudBlazor.Services;

namespace Pkmds.Tests;

public sealed class RetroArchSaveImportTests
{
    [Theory]
    [InlineData("23525A4950760123000002000000080000000000")]
    [InlineData("23525A4950760223000002000000080000000000")]
    public async Task CompressedSave_ShowsRetroArchExportInstructions(string header)
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        var provider = context.Render<MudDialogProvider>();
        var dialogService = context.Services.GetRequiredService<IDialogService>();
        var data = Convert.FromHexString(header);

        var warning = provider.InvokeAsync(async () =>
        {
            var showedWarning = await RetroArchSaveImport.ShowWarningIfCompressedAsync(data, dialogService);
            showedWarning.Should().BeTrue();
        });

        provider.WaitForAssertion(() => provider.Markup.Should()
            .Contain("Compressed RetroArch save")
            .And.Contain("Save File: Compression")
            .And.Contain("SaveRAM Compression")
            .And.Contain("upload the newly written .srm file"));
        await provider.Find(".mud-dialog-actions button").ClickAsync(new MouseEventArgs());
        await warning;
    }

    [Theory]
    [InlineData("23525A4950760223")] // Truncated header.
    [InlineData("23525A4950760323000002000000080000000000")] // Unknown version.
    [InlineData("23525A4950760223000000000000080000000000")] // No chunk size.
    [InlineData("23525A4950760223000002000000000000000000")] // No total size.
    [InlineData("0000000000000000000002000000080000000000")] // Missing signature.
    public void OtherData_IsNotDetectedAsRetroArchCompression(string header)
    {
        RetroArchSaveImport.IsCompressed(Convert.FromHexString(header)).Should().BeFalse();
    }
}
