using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Pages;

public partial class ConsentFlowPage : ContentPage
{
	public ConsentFlowPage(ConsentFlowViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = viewModel;
		viewModel.PropertyChanged += (_, e) =>
		{
			// Move the screen reader to the new step heading.
			if (e.PropertyName == nameof(ConsentFlowViewModel.Step)) Dispatcher.Dispatch(() => Heading.SetSemanticFocus());
			if (e.PropertyName == nameof(ConsentFlowViewModel.ErrorMessage) && viewModel.ErrorMessage is not null)
				Dispatcher.Dispatch(() => StatusLabel.SetSemanticFocus());
		};
	}

	public ConsentFlowViewModel ViewModel => (ConsentFlowViewModel)BindingContext;

	/// <summary>Raised when the system removed the page without the view model closing it.</summary>
	public event EventHandler? Closed;

	/// <summary>The hardware back button goes one step back; it never records a consent.</summary>
	protected override bool OnBackButtonPressed()
	{
		ViewModel.BackCommand.Execute(null);
		return true;
	}

	protected override void OnDisappearing()
	{
		base.OnDisappearing();
		if (Navigation.NavigationStack.LastOrDefault() != this) Closed?.Invoke(this, EventArgs.Empty);
	}

	private void OnAcknowledgeLabelTapped(object? sender, TappedEventArgs e) => ViewModel.NoticeAcknowledged = !ViewModel.NoticeAcknowledged;

	private void OnAttestationLabelTapped(object? sender, TappedEventArgs e) => ViewModel.AttestationConfirmed = !ViewModel.AttestationConfirmed;
}
