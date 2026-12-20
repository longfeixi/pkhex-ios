using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Storage;

namespace PKHeXiOS;

/// <summary>
/// Code-only UI helpers. White/light theme following system dark mode
/// (approved preview), red accent, cards. No XAML.
/// </summary>
public static class Ui
{
	public static readonly Color Accent = Color.FromArgb("#EE4250");
	public static readonly Color Blue = Color.FromArgb("#007AFF");
	public static readonly Color Green = Color.FromArgb("#34C759");
	public static readonly Color Gold = Color.FromArgb("#F5A600");

	// Light / dark pairs
	public static readonly (Color Light, Color Dark) Bg = (Color.FromArgb("#F4F6FA"), Color.FromArgb("#0F1420"));
	public static readonly (Color Light, Color Dark) Card = (Colors.White, Color.FromArgb("#1A2233"));
	public static readonly (Color Light, Color Dark) Card2 = (Color.FromArgb("#EEF1F7"), Color.FromArgb("#212B40"));
	public static readonly (Color Light, Color Dark) Line = (Color.FromArgb("#DEE4EE"), Color.FromArgb("#34415C"));
	public static readonly (Color Light, Color Dark) Text = (Color.FromArgb("#181E2C"), Color.FromArgb("#F0F4FF"));
	public static readonly (Color Light, Color Dark) Sub = (Color.FromArgb("#6E7890"), Color.FromArgb("#96A3BE"));

	public static T Themed<T>(this T view, BindableProperty property, (Color Light, Color Dark) colors)
		where T : BindableObject
	{
		view.SetAppThemeColor(property, colors.Light, colors.Dark);
		return view;
	}

	public static Label Label(string text, double size = 16, bool bold = false, (Color, Color)? color = null)
	{
		var label = new Label
		{
			Text = text,
			FontSize = size,
			FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
			LineBreakMode = LineBreakMode.TailTruncation,
		};
		label.Themed(Microsoft.Maui.Controls.Label.TextColorProperty, color ?? Text);
		return label;
	}

	public static Button Button(string text, bool primary = false, bool small = false)
	{
		var button = new Button
		{
			Text = text,
			CornerRadius = small ? 8 : 12,
			Padding = small ? new Thickness(10, 6) : new Thickness(14, 10),
			FontSize = small ? 14 : 16,
			FontAttributes = FontAttributes.Bold,
		};
		if (primary)
		{
			button.BackgroundColor = Accent;
			button.TextColor = Colors.White;
		}
		else
		{
			button.Themed(VisualElement.BackgroundColorProperty, Card2);
			button.Themed(Microsoft.Maui.Controls.Button.TextColorProperty, Text);
		}
		return button;
	}

	public static Entry Entry(string text = "", string placeholder = "", Keyboard? keyboard = null)
	{
		var entry = new Entry
		{
			Text = text,
			Placeholder = placeholder,
			Keyboard = keyboard ?? Keyboard.Default,
			FontSize = 16,
		};
		entry.Themed(Microsoft.Maui.Controls.Entry.TextColorProperty, Text);
		entry.Themed(Microsoft.Maui.Controls.Entry.PlaceholderColorProperty, Sub);
		entry.Themed(VisualElement.BackgroundColorProperty, Card);
		return entry;
	}

	public static Border CardView(View content, double padding = 14)
	{
		var border = new Border
		{
			Content = content,
			StrokeThickness = 1,
			StrokeShape = new RoundRectangle { CornerRadius = 16 },
			Padding = padding,
		};
		border.Themed(VisualElement.BackgroundColorProperty, Card);
		border.Themed(Border.StrokeProperty, Line);
		return border;
	}

	/// <summary>Label on the left, control/value on the right, inside a card row.</summary>
	public static Border Row(string label, View right)
	{
		var grid = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
			ColumnSpacing = 10,
		};
		var text = Label(label, 15, color: Sub);
		text.VerticalTextAlignment = TextAlignment.Center;
		grid.Add(text, 0, 0);
		right.HorizontalOptions = LayoutOptions.End;
		right.VerticalOptions = LayoutOptions.Center;
		grid.Add(right, 1, 0);
		return CardView(grid, 12);
	}

	/// <summary>Tappable value row (shows current value + chevron).</summary>
	public static Border ValueRow(string label, string value, Func<Task> onTap, View? leading = null)
	{
		var right = new HorizontalStackLayout { Spacing = 6 };
		if (leading is not null)
			right.Add(leading);
		var valueLabel = Label(value, 15);
		valueLabel.VerticalTextAlignment = TextAlignment.Center;
		right.Add(valueLabel);
		var chevron = Label("›", 18, color: Sub);
		chevron.VerticalTextAlignment = TextAlignment.Center;
		right.Add(chevron);

		var row = Row(label, right);
		var tap = new TapGestureRecognizer();
		tap.Tapped += async (_, _) => await onTap();
		row.GestureRecognizers.Add(tap);
		return row;
	}

	public static Button Chip(string text, bool selected)
	{
		var chip = new Button
		{
			Text = text,
			CornerRadius = 10,
			Padding = new Thickness(12, 7),
			FontSize = 14,
			FontAttributes = selected ? FontAttributes.Bold : FontAttributes.None,
		};
		if (selected)
		{
			chip.BackgroundColor = Accent;
			chip.TextColor = Colors.White;
		}
		else
		{
			chip.Themed(VisualElement.BackgroundColorProperty, Card);
			chip.Themed(Microsoft.Maui.Controls.Button.TextColorProperty, Text);
		}
		return chip;
	}

	public static VerticalStackLayout PageLayout() => new()
	{
		Padding = new Thickness(16),
		Spacing = 10,
	};

	public static void ApplyPageTheme(ContentPage page)
		=> page.Themed(VisualElement.BackgroundColorProperty, Bg);

	public static void Haptic()
	{
		try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); }
		catch { /* simulator / unsupported */ }
	}

	// ---- Sprites (downloaded at CI time into Resources/Raw, see workflow) ----

	private static readonly Dictionary<string, ImageSource?> SpriteCache = new();

	public static Image SpriteImage(string? packagePath, double size)
	{
		var image = new Image
		{
			WidthRequest = size,
			HeightRequest = size,
			Aspect = Aspect.AspectFit,
		};
		if (packagePath is not null)
			_ = LoadSpriteAsync(image, packagePath);
		return image;
	}

	public static Image PokemonSprite(ushort species, bool shiny, double size)
		=> SpriteImage(species == 0 ? null : $"sprites/{species}{(shiny ? "s" : "")}.png", size);

	public static Image ItemSprite(int itemId, double size = 36)
	{
		var slug = Names.ItemSlug(itemId);
		return SpriteImage(slug is null ? null : $"items/{slug}.png", size);
	}

	public static Image BallSprite(int ball, double size = 32)
	{
		var slug = Names.BallSlug(ball);
		return SpriteImage(slug is null ? null : $"items/{slug}.png", size);
	}

	private static async Task LoadSpriteAsync(Image image, string path)
	{
		try
		{
			if (!SpriteCache.TryGetValue(path, out var source))
			{
				using var stream = await FileSystem.OpenAppPackageFileAsync(path);
				using var ms = new MemoryStream();
				await stream.CopyToAsync(ms);
				var bytes = ms.ToArray();
				source = ImageSource.FromStream(() => new MemoryStream(bytes));
				SpriteCache[path] = source;
			}
			if (source is not null)
				MainThread.BeginInvokeOnMainThread(() => image.Source = source);
		}
		catch
		{
			SpriteCache[path] = null; // missing sprite -> placeholder (empty)
		}
	}
}

/// <summary>
/// Thick draggable value bar with NO thumb circle (approved preview):
/// drag anywhere on the bar to change the value, haptic tick per step.
/// </summary>
public sealed class ValueBar : ContentView
{
	private readonly Border _track;
	private readonly BoxView _fill;
	private readonly int _min;
	private readonly int _max;
	private int _value;
	private double _panStartValue;

	public event Action<int>? ValueChanged;

	public int Value
	{
		get => _value;
		set
		{
			var clamped = Math.Clamp(value, _min, _max);
			if (clamped == _value)
			{
				UpdateFill();
				return;
			}
			_value = clamped;
			UpdateFill();
			ValueChanged?.Invoke(_value);
		}
	}

	public ValueBar(int min, int max, int value, Color fillColor, double height = 22)
	{
		_min = min;
		_max = max;
		_value = Math.Clamp(value, min, max);

		_fill = new BoxView
		{
			Color = fillColor,
			HorizontalOptions = LayoutOptions.Start,
			VerticalOptions = LayoutOptions.Fill,
			CornerRadius = height / 2,
			WidthRequest = 0,
		};
		var grid = new Grid();
		grid.Add(_fill);
		_track = new Border
		{
			Content = grid,
			StrokeThickness = 0,
			StrokeShape = new RoundRectangle { CornerRadius = height / 2 },
			HeightRequest = height,
			Padding = 0,
		};
		_track.Themed(VisualElement.BackgroundColorProperty, Ui.Card2);
		Content = _track;

		_track.SizeChanged += (_, _) => UpdateFill();

		var pan = new PanGestureRecognizer();
		pan.PanUpdated += (_, e) =>
		{
			if (_track.Width <= 0)
				return;
			switch (e.StatusType)
			{
				case GestureStatus.Started:
					_panStartValue = _value;
					break;
				case GestureStatus.Running:
					double delta = e.TotalX / _track.Width * (_max - _min);
					SetFromDrag((int)Math.Round(_panStartValue + delta));
					break;
			}
		};
		GestureRecognizers.Add(pan);

		var tap = new TapGestureRecognizer();
		tap.Tapped += (_, e) =>
		{
			var pos = e.GetPosition(_track);
			if (pos is null || _track.Width <= 0)
				return;
			double ratio = Math.Clamp(pos.Value.X / _track.Width, 0, 1);
			SetFromDrag(_min + (int)Math.Round(ratio * (_max - _min)));
		};
		GestureRecognizers.Add(tap);
	}

	private void SetFromDrag(int newValue)
	{
		int before = _value;
		Value = newValue;
		if (_value != before)
			Ui.Haptic();
	}

	private void UpdateFill()
	{
		if (_track.Width <= 0)
			return;
		double ratio = _max == _min ? 0 : (double)(_value - _min) / (_max - _min);
		_fill.WidthRequest = Math.Max(ratio > 0 ? 14 : 0, _track.Width * ratio);
	}
}

/// <summary>One selectable row in a picker.</summary>
public sealed record PickerItem(int Id, string Title, string? Subtitle = null, string? SpritePath = null, ushort Species = 0, bool Shiny = false, int ItemId = 0);

/// <summary>Searchable list picker page (species / moves / items / locations...).</summary>
public sealed class PickerPage : ContentPage
{
	private readonly IReadOnlyList<PickerItem> _items;
	private readonly Func<PickerItem, Task> _onPick;
	private readonly VerticalStackLayout _list = new() { Spacing = 8 };
	private readonly Entry _search;
	private const int MaxRows = 150;

	public PickerPage(string title, IReadOnlyList<PickerItem> items, Func<PickerItem, Task> onPick, string searchHint = "搜索名称 / 编号")
	{
		Title = title;
		_items = items;
		_onPick = onPick;
		Ui.ApplyPageTheme(this);

		_search = Ui.Entry("", searchHint);
		_search.TextChanged += (_, _) => Refresh();

		var layout = Ui.PageLayout();
		layout.Add(_search);
		layout.Add(_list);
		Content = new ScrollView { Content = layout };
		Refresh();
	}

	private void Refresh()
	{
		_list.Children.Clear();
		var query = (_search.Text ?? "").Trim();
		var matches = _items
			.Where(i => query.Length == 0
				|| i.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
				|| i.Id.ToString() == query
				|| (i.Subtitle?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
			.Take(MaxRows + 1)
			.ToList();

		foreach (var item in matches.Take(MaxRows))
		{
			var row = new HorizontalStackLayout { Spacing = 12 };
			if (item.Species > 0)
				row.Add(Ui.PokemonSprite(item.Species, item.Shiny, 44));
			else if (item.ItemId > 0)
				row.Add(Ui.ItemSprite(item.ItemId, 40));
			else if (item.SpritePath is not null)
				row.Add(Ui.SpriteImage(item.SpritePath, 40));

			var texts = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
			texts.Add(Ui.Label(item.Title, 16));
			if (item.Subtitle is not null)
				texts.Add(Ui.Label(item.Subtitle, 13, color: Ui.Sub));
			row.Add(texts);

			var card = Ui.CardView(row, 10);
			var tap = new TapGestureRecognizer();
			var captured = item;
			tap.Tapped += async (_, _) =>
			{
				await Navigation.PopAsync();
				await _onPick(captured);
			};
			card.GestureRecognizers.Add(tap);
			_list.Add(card);
		}

		if (matches.Count > MaxRows)
			_list.Add(Ui.Label($"只显示前 {MaxRows} 条，请输入关键词缩小范围。", 13, color: Ui.Sub));
		else if (matches.Count == 0)
			_list.Add(Ui.Label("没有匹配的结果。", 14, color: Ui.Sub));
	}
}
