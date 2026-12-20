namespace PKHeXiOS;

/// <summary>Small code-only UI helpers (no XAML, to keep the build simple).</summary>
public static class Ui
{
	public static readonly Color Bg = Color.FromArgb("#0F1428");
	public static readonly Color Card = Color.FromArgb("#1B2242");
	public static readonly Color Accent = Color.FromArgb("#3D7BFF");
	public static readonly Color Text = Colors.White;
	public static readonly Color SubText = Color.FromArgb("#AAB4D6");

	public static Label Label(string text, double size = 16, bool bold = false, Color? color = null) => new()
	{
		Text = text,
		FontSize = size,
		FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
		TextColor = color ?? Text,
	};

	public static Button Button(string text, Color? bg = null) => new()
	{
		Text = text,
		BackgroundColor = bg ?? Accent,
		TextColor = Colors.White,
		CornerRadius = 10,
		Padding = new Thickness(14, 10),
		FontSize = 16,
	};

	public static Entry Entry(string text = "", string placeholder = "", Keyboard? keyboard = null) => new()
	{
		Text = text,
		Placeholder = placeholder,
		PlaceholderColor = SubText,
		TextColor = Text,
		BackgroundColor = Card,
		Keyboard = keyboard ?? Keyboard.Default,
	};

	public static Picker Picker(IEnumerable<string> items, int selectedIndex = 0)
	{
		var picker = new Picker
		{
			TextColor = Text,
			BackgroundColor = Card,
			ItemsSource = items.ToList(),
		};
		if (picker.Items.Count > 0)
			picker.SelectedIndex = Math.Clamp(selectedIndex, 0, picker.Items.Count - 1);
		return picker;
	}

	public static VerticalStackLayout PageLayout() => new()
	{
		Padding = new Thickness(16),
		Spacing = 12,
	};

	public static Frame CardFrame(View content) => new()
	{
		Content = content,
		BackgroundColor = Card,
		BorderColor = Colors.Transparent,
		CornerRadius = 12,
		Padding = new Thickness(14, 10),
		HasShadow = false,
	};
}
