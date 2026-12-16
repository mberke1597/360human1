using Human360.Mobile.Controls;
using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Pages;

public partial class HistoryPage : ContentPage
{
	public HistoryPage(HistoryViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = viewModel;
		_chart.FontScale = DeviceFontScale();
		ChartView.Drawable = _chart;
		viewModel.PropertyChanged += OnViewModelPropertyChanged;
#if !DEBUG
		// Release: the badge is not in the visual tree at all (nothing for a screen reader to find).
		if (DatabaseBadge.Parent is Grid header) header.Children.Remove(DatabaseBadge);
#endif
	}

	private readonly RangeChartDrawable _chart = new();

	private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
	{
		if (e.PropertyName != nameof(HistoryViewModel.Chart)) return;
		_chart.Model = ViewModel.Chart;
		ChartView.Invalidate();
	}

	/// <summary>Android's font scale (Settings, Display, Font size); 1 elsewhere. Canvas text does not follow it by itself.</summary>
	private static float DeviceFontScale()
	{
#if ANDROID
		return Android.App.Application.Context.Resources?.Configuration?.FontScale ?? 1f;
#else
		return 1f;
#endif
	}

	private HistoryViewModel ViewModel => (HistoryViewModel)BindingContext;

	protected override void OnAppearing()
	{
		base.OnAppearing();
		// The font size can change while the app is in the background; read it each time the tab opens.
		_chart.FontScale = DeviceFontScale();
		ChartView.Invalidate();
		// Shell keeps tab pages alive, so the previous scroll offset would survive; always open at the top.
		Dispatcher.Dispatch(() =>
		{
			if (ViewModel.Items.Count > 0) HistoryList.ScrollTo(0, position: ScrollToPosition.Start, animate: false);
		});
		ViewModel.LoadCommand.Execute(null);
	}
}
