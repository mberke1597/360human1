using Human360.Mobile.Core.ViewModels;
using Human360.Mobile.Services;

namespace Human360.Mobile.Pages;

public partial class AddMeasurementPage : ContentPage
{
	public AddMeasurementPage(AddMeasurementViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = viewModel;
	}

	private async void OnSeeHistoryClicked(object? sender, EventArgs e)
	{
		ViewModel.AddAnotherCommand.Execute(null);
		await Shell.Current.GoToAsync("//history");
	}

	private async void OnBackHomeClicked(object? sender, EventArgs e)
	{
		ViewModel.AddAnotherCommand.Execute(null);
		await Shell.Current.GoToAsync("//today");
	}

	private AddMeasurementViewModel ViewModel => (AddMeasurementViewModel)BindingContext;

	protected override void OnAppearing()
	{
		base.OnAppearing();
		// Subscribe only while the page is on screen, so a hidden tab never reacts to focus requests.
		ViewModel.ErrorFieldFocusRequested -= OnErrorFieldFocusRequested;
		ViewModel.ErrorFieldFocusRequested += OnErrorFieldFocusRequested;
		ViewModel.ConsentFlowRequested -= OnConsentFlowRequested;
		ViewModel.ConsentFlowRequested += OnConsentFlowRequested;
		// Shell keeps tab pages alive, so the previous scroll offset would survive; always open at the top.
		Dispatcher.Dispatch(() => FormScroll.ScrollToAsync(0, 0, false));
		ViewModel.LoadCommand.Execute(null);
		if (ViewModel.IsSaved) SavedHeading.SetSemanticFocus();
	}

	protected override void OnDisappearing()
	{
		ViewModel.ErrorFieldFocusRequested -= OnErrorFieldFocusRequested;
		ViewModel.ConsentFlowRequested -= OnConsentFlowRequested;
		base.OnDisappearing();
	}

	private async void OnConsentFlowRequested(object? sender, (int ElderId, string ElderName) e)
	{
		if (await Flows.GiveConsentAsync(e.ElderId, e.ElderName)) ViewModel.ConsentGiven();
	}

	/// <summary>After a failed save: scroll to the first field with an error and move screen-reader focus there.</summary>
	private void OnErrorFieldFocusRequested(object? sender, FormField field)
	{
		// The heading is what scrolls into view (so the label and its error show together);
		// text fields take the screen-reader focus themselves, other fields their heading.
		(VisualElement scrollTarget, VisualElement focusTarget)? targets = field switch
		{
			FormField.Type => ((VisualElement)TypeHeading, TypeHeading),
			FormField.Value => (ValueHeading, ValueEntry),
			FormField.SecondaryValue => (SecondaryHeading, SecondaryEntry),
			FormField.HealthStatus => (HealthHeading, HealthHeading),
			FormField.Note => (NoteHeading, NoteEditor),
			FormField.MeasuredAt => (TimeHeading, ViewModel.UseCustomTime ? TimeDatePicker : TimeSwitch),
			_ => null,
		};

		Dispatcher.Dispatch(async () =>
		{
			try
			{
				if (targets is not var (scrollTarget, focusTarget) || !IsShown(scrollTarget) || !IsShown(focusTarget))
				{
					// Nothing to go to (e.g. a server error for a field that is hidden): the status line says it.
					StatusLabel.SetSemanticFocus();
					return;
				}

				await FormScroll.ScrollToAsync(scrollTarget, ScrollToPosition.Start, true);
				focusTarget.SetSemanticFocus();
			}
			catch (Exception ex)
			{
				// Scrolling and focus are conveniences; they must never crash the app (async void context).
				System.Diagnostics.Debug.WriteLine($"Focus on error field failed: {ex.Message}");
			}
		});
	}

	/// <summary>True when the element and every ancestor are visible.</summary>
	private static bool IsShown(VisualElement element)
	{
		for (Element? e = element; e is not null; e = e.Parent)
		{
			if (e is VisualElement { IsVisible: false }) return false;
		}
		return true;
	}
}
