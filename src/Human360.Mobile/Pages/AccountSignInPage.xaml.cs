using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Pages;

public partial class AccountSignInPage : ContentPage
{
	private readonly IServiceProvider _services;

	public AccountSignInPage(AccountSignInViewModel viewModel, IServiceProvider services)
	{
		InitializeComponent();
		_services = services;
		BindingContext = viewModel;
		NameEntry.Completed += (_, _) => EmailEntry.Focus();
		EmailEntry.Completed += (_, _) => PasswordEntry.Focus();
		PasswordEntry.Completed += (_, _) => ViewModel.SubmitCommand.Execute(null);
		NoticeButton.Clicked += async (_, _) => await Navigation.PushAsync(_services.GetRequiredService<AccountNoticePage>());
		viewModel.PropertyChanged += (_, e) =>
		{
			if (e.PropertyName == nameof(AccountSignInViewModel.Mode)) Heading.SetSemanticFocus();
		};
	}

	private AccountSignInViewModel ViewModel => (AccountSignInViewModel)BindingContext;
}
