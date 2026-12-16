namespace Human360.Mobile.Controls;

/// <summary>
/// Marks a view as a polite live region on Android, so TalkBack speaks its text whenever it changes.
/// SemanticScreenReader.Announce alone is not enough: Android 16 deprecates the announcement event it sends.
/// Usage: <c>controls:LiveRegion.IsPolite="True"</c> on a Label that stays in the layout.
/// </summary>
public static class LiveRegion
{
	public static readonly BindableProperty IsPoliteProperty = BindableProperty.CreateAttached(
		"IsPolite", typeof(bool), typeof(LiveRegion), false, propertyChanged: OnIsPoliteChanged);

	public static bool GetIsPolite(BindableObject view) => (bool)view.GetValue(IsPoliteProperty);

	public static void SetIsPolite(BindableObject view, bool value) => view.SetValue(IsPoliteProperty, value);

	private static void OnIsPoliteChanged(BindableObject bindable, object oldValue, object newValue)
	{
		if (bindable is not VisualElement element) return;

		element.HandlerChanged -= OnHandlerChanged;
		element.HandlerChanged += OnHandlerChanged;
		Apply(element);
	}

	private static void OnHandlerChanged(object? sender, EventArgs e)
	{
		if (sender is VisualElement element) Apply(element);
	}

	private static void Apply(VisualElement element)
	{
#if ANDROID
		if (element.Handler?.PlatformView is Android.Views.View view)
		{
			view.AccessibilityLiveRegion = GetIsPolite(element)
				? Android.Views.AccessibilityLiveRegion.Polite
				: Android.Views.AccessibilityLiveRegion.None;
		}
#endif
	}
}
