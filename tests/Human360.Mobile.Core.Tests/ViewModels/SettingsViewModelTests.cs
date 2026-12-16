using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Core.Tests.ViewModels;

public sealed class SettingsViewModelTests
{
    private static LicenseItem Only(SettingsViewModel vm) => Assert.Single(vm.Licenses);

    [Fact]
    public void Lists_the_bundled_font_licence_and_a_neutral_about_text()
    {
        var vm = new SettingsViewModel(_ => Task.FromResult("x"));

        Assert.Equal("licenses/OFL-Figtree.txt", Only(vm).AssetPath);
        Assert.DoesNotContain("teşhis", vm.AboutText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task First_expand_reads_the_text_once_and_toggle_hides_and_shows_it_again()
    {
        var reads = 0;
        var vm = new SettingsViewModel(_ => { reads++; return Task.FromResult("Licence body"); });
        var item = Only(vm);

        await vm.ToggleLicenseCommand.ExecuteAsync(item);
        Assert.True(item.IsExpanded);
        Assert.Equal("Licence body", item.DisplayText);
        Assert.Equal("Lisansı gizle", item.ToggleText);

        await vm.ToggleLicenseCommand.ExecuteAsync(item);
        Assert.False(item.IsExpanded);
        Assert.Equal("Lisansı göster", item.ToggleText);

        await vm.ToggleLicenseCommand.ExecuteAsync(item);
        Assert.True(item.IsExpanded);
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task A_failed_read_shows_the_message_without_caching_it_and_the_next_expand_retries()
    {
        var reads = 0;
        var vm = new SettingsViewModel(_ =>
        {
            reads++;
            return reads == 1 ? throw new FileNotFoundException() : Task.FromResult("Licence body");
        });
        var item = Only(vm);

        await vm.ToggleLicenseCommand.ExecuteAsync(item);

        Assert.True(item.IsExpanded);
        Assert.Null(item.Text);
        Assert.Equal(SettingsViewModel.LicenseUnavailableText, item.ErrorText);
        Assert.Equal(SettingsViewModel.LicenseUnavailableText, item.DisplayText);

        await vm.ToggleLicenseCommand.ExecuteAsync(item); // collapse
        Assert.False(item.IsExpanded);
        await vm.ToggleLicenseCommand.ExecuteAsync(item); // expand again: reads again

        Assert.Equal(2, reads);
        Assert.Equal("Licence body", item.Text);
        Assert.Null(item.ErrorText);
        Assert.Equal("Licence body", item.DisplayText);
    }

    [Fact]
    public async Task A_loader_that_throws_on_every_call_keeps_failing_without_crashing()
    {
        var reads = 0;
        var vm = new SettingsViewModel(_ => { reads++; throw new IOException("denied"); });
        var item = Only(vm);

        await vm.ToggleLicenseCommand.ExecuteAsync(item);
        await vm.ToggleLicenseCommand.ExecuteAsync(item);
        await vm.ToggleLicenseCommand.ExecuteAsync(item);

        Assert.Equal(2, reads);
        Assert.Null(item.Text);
        Assert.Equal(SettingsViewModel.LicenseUnavailableText, item.DisplayText);
    }

    [Fact]
    public async Task A_null_item_does_nothing()
    {
        var vm = new SettingsViewModel(_ => throw new InvalidOperationException("must not be called"));

        await vm.ToggleLicenseCommand.ExecuteAsync(null);
    }
}
