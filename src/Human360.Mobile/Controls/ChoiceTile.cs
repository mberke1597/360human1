using System.Windows.Input;
using Microsoft.Maui.Controls.Shapes;

namespace Human360.Mobile.Controls;

/// <summary>
/// A tappable, single-choice tile (measurement type, overall status, history filter chip).
/// TalkBack announces it as a radio button with its checked state ("Seçili" / "Seçili değil"); a plain
/// Border with a TapGestureRecognizer announces neither a role nor a state on .NET 10 Android
/// (dotnet/maui #40625, #31483; see reports/Mobile architecture and charts.md, section 4).
/// Selected: CoralText fill with white text; not selected: white with a Secondary outline (3:1 UI shape).
/// </summary>
public sealed class ChoiceTile : ContentView
{
	public static readonly BindableProperty TextProperty = BindableProperty.Create(
		nameof(Text), typeof(string), typeof(ChoiceTile), string.Empty,
		propertyChanged: (b, _, _) => ((ChoiceTile)b).OnTextChanged());

	public static readonly BindableProperty IsSelectedProperty = BindableProperty.Create(
		nameof(IsSelected), typeof(bool), typeof(ChoiceTile), false,
		propertyChanged: (b, _, _) => ((ChoiceTile)b).OnIsSelectedChanged());

	public static readonly BindableProperty CommandProperty = BindableProperty.Create(
		nameof(Command), typeof(ICommand), typeof(ChoiceTile), null);

	public static readonly BindableProperty CommandParameterProperty = BindableProperty.Create(
		nameof(CommandParameter), typeof(object), typeof(ChoiceTile), null);

	public static readonly BindableProperty CornerRadiusProperty = BindableProperty.Create(
		nameof(CornerRadius), typeof(double), typeof(ChoiceTile), 14.0,
		propertyChanged: (b, _, _) => ((ChoiceTile)b).OnCornerRadiusChanged());

	/// <summary>Touch target height for older users; the tile grows with its text (no fixed height).</summary>
	public const double MinimumTouchHeight = 56;

	private readonly Border _border;
	private readonly Label _label;

	public ChoiceTile()
	{
		MinimumHeightRequest = MinimumTouchHeight;
		VerticalOptions = LayoutOptions.Start;

		_label = new Label
		{
			HorizontalTextAlignment = TextAlignment.Center,
			VerticalTextAlignment = TextAlignment.Center,
			FontSize = 17,
			FontFamily = "FigtreeSemiBold",
		};
		// The tile itself carries the description and role; the inner label must not be a second stop.
		AutomationProperties.SetIsInAccessibleTree(_label, false);

		_border = new Border
		{
			StrokeThickness = 1,
			Padding = new Thickness(10, 6),
			MinimumHeightRequest = MinimumTouchHeight,
			StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(CornerRadius) },
			Content = _label,
		};
		var tap = new TapGestureRecognizer();
		tap.Tapped += (_, _) => Activate();
		_border.GestureRecognizers.Add(tap);

		// The tile itself is the single screen-reader stop; neither the border nor its label may be a second one.
		AutomationProperties.SetIsInAccessibleTree(_border, false);

		Content = _border;
		ApplyColors();
		HandlerChanging += (_, e) => ChoiceTileAccessibility.Detach(e.OldHandler);
		HandlerChanged += (_, _) => ChoiceTileAccessibility.Attach(this);
	}

	public string Text
	{
		get => (string)GetValue(TextProperty);
		set => SetValue(TextProperty, value);
	}

	public bool IsSelected
	{
		get => (bool)GetValue(IsSelectedProperty);
		set => SetValue(IsSelectedProperty, value);
	}

	public ICommand? Command
	{
		get => (ICommand?)GetValue(CommandProperty);
		set => SetValue(CommandProperty, value);
	}

	public object? CommandParameter
	{
		get => GetValue(CommandParameterProperty);
		set => SetValue(CommandParameterProperty, value);
	}

	public double CornerRadius
	{
		get => (double)GetValue(CornerRadiusProperty);
		set => SetValue(CornerRadiusProperty, value);
	}

	/// <summary>Runs the command. Called by a tap and by the screen reader's "activate" action.</summary>
	internal void Activate()
	{
		if (Command is { } command && command.CanExecute(CommandParameter)) command.Execute(CommandParameter);
	}

	private void OnTextChanged()
	{
		_label.Text = Text;
		// Description is what TalkBack speaks; SemanticProperties.Description on a ContentView sets the node's content description.
		SemanticProperties.SetDescription(this, Text);
	}

	private void OnIsSelectedChanged()
	{
		ApplyColors();
		ChoiceTileAccessibility.NotifyStateChanged(this);
	}

	private void OnCornerRadiusChanged() =>
		_border.StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(CornerRadius) };

	private void ApplyColors()
	{
		_border.BackgroundColor = IsSelected ? Resource("CoralText") : Resource("Surface");
		_border.Stroke = new SolidColorBrush(IsSelected ? Resource("CoralText") : Resource("Secondary"));
		_label.TextColor = IsSelected ? Resource("Surface") : Resource("Ink");
	}

	private static Color Resource(string key) =>
		Application.Current?.Resources.TryGetValue(key, out var value) == true && value is Color color
			? color
			: Colors.Transparent;
}
