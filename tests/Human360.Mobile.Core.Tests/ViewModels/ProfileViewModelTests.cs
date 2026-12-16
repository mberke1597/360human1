using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Formatting;
using Human360.Mobile.Core.Session;
using Human360.Mobile.Core.Tests.Support;
using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Core.Tests.ViewModels;

public sealed class ProfileViewModelTests
{
    private static async Task<(ProfileViewModel Vm, FakeHumanApi Api, SessionService Session, FakeTokenStore Store)> Build(
        bool profileComplete = false, SignInMethod method = SignInMethod.Google, string? suggested = "Ayşe Demir", string? email = "ayse@example.com")
    {
        var api = new FakeHumanApi();
        api.Me = new Me(7, null, email, null, false, profileComplete, []);
        var store = new FakeTokenStore();
        var session = new SessionService(new WeakReferenceMessenger(), null, null, api, store);
        await session.CompleteSignInAsync(TestData.Tokens, default, method, suggested);
        return (new ProfileViewModel(api, session), api, session, store);
    }

    [Fact]
    public async Task Incomplete_profile_after_sign_in_needs_the_profile_screen()
    {
        var (_, _, session, _) = await Build();
        Assert.True(session.IsSignedIn);
        Assert.True(session.NeedsProfile);
    }

    [Fact]
    public async Task Complete_profile_goes_straight_to_the_tabs()
    {
        var (_, _, session, _) = await Build(profileComplete: true);
        Assert.False(session.NeedsProfile);
    }

    [Fact]
    public async Task Google_prefills_the_name_with_a_hint_and_shows_the_method_card()
    {
        var (vm, _, _, _) = await Build();
        Assert.Equal("Ayşe Demir", vm.FullName);
        Assert.True(vm.ShowNameHint);
        Assert.Equal("Google ile giriş yapıldı", vm.MethodText);
        Assert.Equal("ayse@example.com", vm.Email);
        Assert.Equal("Google hesabınızdaki adı yazdık; değiştirebilirsiniz.", ProfileViewModel.GoogleNameHint);
    }

    [Fact]
    public async Task Email_sign_in_has_an_empty_name_and_no_hint()
    {
        var (vm, _, _, _) = await Build(method: SignInMethod.Email, suggested: null);
        Assert.Equal(string.Empty, vm.FullName);
        Assert.False(vm.ShowNameHint);
        Assert.Equal("E-posta ile giriş yapıldı", vm.MethodText);
    }

    [Theory]
    [InlineData("A")]
    [InlineData("   ")]
    [InlineData("")]
    public async Task A_short_name_is_refused_without_saving(string name)
    {
        var (vm, api, session, _) = await Build();
        vm.FullName = name;
        vm.PhoneInput = "532 123 45 67";
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal(ProfileViewModel.NameError, vm.NameErrorMessage);
        Assert.Empty(api.ProfileUpdates);
        Assert.True(session.NeedsProfile);
    }

    [Fact]
    public async Task A_name_over_80_characters_is_refused()
    {
        var (vm, api, _, _) = await Build();
        vm.FullName = new string('a', 81);
        vm.PhoneInput = "5321234567";
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.NotNull(vm.NameErrorMessage);
        Assert.Empty(api.ProfileUpdates);
    }

    [Theory]
    [InlineData("")]
    [InlineData("432 123 45 67")]
    [InlineData("532 123 45")]
    [InlineData("0212 123 45 67")]
    public async Task A_bad_phone_is_refused(string phone)
    {
        var (vm, api, _, _) = await Build();
        vm.PhoneInput = phone;
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal(ProfileViewModel.PhoneError, vm.PhoneErrorMessage);
        Assert.Empty(api.ProfileUpdates);
    }

    [Theory]
    [InlineData("532 123 45 67")]
    [InlineData("0532 123 45 67")]
    [InlineData("+90 532 123 45 67")]
    [InlineData("(532) 123-4567")]
    public async Task A_valid_phone_is_normalised_and_the_name_collapsed_then_the_app_moves_on(string phone)
    {
        var (vm, api, session, _) = await Build();
        vm.FullName = "  Ayşe   Demir ";
        vm.PhoneInput = phone;
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal([("Ayşe Demir", "+905321234567")], api.ProfileUpdates);
        Assert.False(session.NeedsProfile);
        Assert.Equal("+905321234567", session.PhoneNumber);
        Assert.Equal("Ayşe Demir", session.Profile!.FullName);
    }

    [Fact]
    public async Task Server_field_errors_are_shown_on_the_fields()
    {
        var (vm, api, session, _) = await Build();
        vm.PhoneInput = "5321234567";
        api.ProfileFailure = new ApiValidationException("x", new Dictionary<string, string[]> { ["phone"] = ["Telefon numarası gerekli."] });
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Telefon numarası gerekli.", vm.PhoneErrorMessage);
        Assert.True(session.NeedsProfile);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task An_unreachable_server_shows_a_connection_message_and_keeps_the_form()
    {
        var (vm, api, session, _) = await Build();
        vm.PhoneInput = "5321234567";
        api.ProfileFailure = new ApiUnavailableException();
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal(AccountSignInViewModel.UnreachableMessage, vm.ErrorMessage);
        Assert.True(session.NeedsProfile);
    }

    [Fact]
    public async Task Another_account_signs_out_and_wipes_the_tokens()
    {
        var (vm, api, session, store) = await Build();
        await vm.SignOutCommand.ExecuteAsync(null);
        Assert.False(session.IsSignedIn);
        Assert.False(session.NeedsProfile);
        Assert.Null(store.Current);
        Assert.Equal(1, api.SignOutCalls);
    }

    [Theory]
    [InlineData("+905321234567", "5321234567")]
    [InlineData("905321234567", "5321234567")]
    [InlineData("05321234567", "5321234567")]
    [InlineData("5321234567", "5321234567")]
    [InlineData("4321234567", null)]
    [InlineData("12345", null)]
    [InlineData(null, null)]
    public void Turkish_phone_national_digits(string? input, string? expected) =>
        Assert.Equal(expected, TurkishPhone.TryNational(input));
}
