using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Pages;

public partial class ProfilePage : ContentPage
{
	public ProfilePage(ProfileViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = viewModel;
	}
}
