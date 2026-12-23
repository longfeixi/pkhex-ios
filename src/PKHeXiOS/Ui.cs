using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Storage;
using PKHeX.Core;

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
	// Row tints: legally obtainable / learnable = light green,
	// illegal / not learnable = light red (marks + move record lists).
	public static readonly (Color Light, Color Dark) LegalBg = (Color.FromArgb("#D9F2DF"), Color.FromArgb("#173D24"));
	public static readonly (Color Light, Color Dark) IllegalBg = (Color.FromArgb("#FBE0E0"), Color.FromArgb("#4A1E22"));

	// Uniform LARGE sprite display sizes (pt). Every Pokémon sprite is
	// rendered in a fixed square box of exactly this size with
	// AspectFit (see SpriteImage), so base sprites (96x96 PokeAPI
	// canvas) and form sprites (68x56 PKHeX canvas) occupy the same
	// display box regardless of source PNG dimensions. BoxSpriteSize
	// ~fills a 6-column box cell's width on a phone (the circled
	// Arceus in the user's screenshot is the size standard).
	public const double BoxSpriteSize = 56;
	public const double PartySpriteSize = 72;
	public const double DetailSpriteSize = 72;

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
	private static readonly Dictionary<string, Task<ImageSource?>> SpriteInFlight = new();

	public static Image SpriteImage(string? packagePath, double size, string? fallbackPath = null)
	{
		// Fixed square display box + AspectFit: the rendered size is
		// identical for every species/form even though source PNGs
		// differ (96x96 base vs 68x56 form artwork). InputTransparent
		// so a scroll/drag starting on the sprite reaches the cell
		// gestures and the ScrollView instead of stopping on the image.
		var image = new Image
		{
			WidthRequest = size,
			HeightRequest = size,
			Aspect = Aspect.AspectFit,
			HorizontalOptions = LayoutOptions.Center,
			VerticalOptions = LayoutOptions.Center,
			InputTransparent = true,
		};
		if (packagePath is not null)
			_ = LoadSpriteAsync(image, packagePath, fallbackPath);
		return image;
	}

	public static Image PokemonSprite(ushort species, bool shiny, double size)
		=> PokemonSprite(species, shiny, size, 0);

	/// <summary>
	/// Form-aware sprite. Form artwork is embedded (FormSprites,
	/// original PKHeX b_{id}-{form}, incl. Eternal Floette 670-5) and
	/// rendered in the exact same fixed display box as base sprites —
	/// no form text label is overlaid anywhere. Forms without embedded
	/// artwork try sprites/{id}-{form}.png, then fall back to base.
	/// </summary>
	public static Image PokemonSprite(ushort species, bool shiny, double size, byte form)
	{
		if (species == 0)
			return SpriteImage(null, size);
		string suffix = shiny ? "s" : "";
		string normal = $"sprites/{species}{suffix}.png";
		// Form sprites: original PKHeX b_{id}-{form} artwork embedded
		// (Eternal Floette 670-5, megas, regionals, etc.) so every form
		// matches its original instead of the base form.
		if (form > 0 && FormSprites.Base64.TryGetValue($"{species}-{form}{suffix}", out var b64))
		{
			var img = SpriteImage(null, size);
			img.Source = ImageSource.FromStream(() => new MemoryStream(Convert.FromBase64String(b64)));
			return img;
		}
		if (form > 0)
			return SpriteImage($"sprites/{species}-{form}{suffix}.png", size, normal);
		return SpriteImage(normal, size);
	}

	public static Image ItemSprite(int itemId, double size = 36)
	{
		var slug = Names.ItemSlug(itemId);
		// Mega stones （超进化石） must always show bottom-right like desktop;
		// newer Z-A stones may lack a PokeAPI sprite, fall back to a
		// generic mega-stone icon so the badge is never invisible.
		string? fallback = slug is not null && (slug.Contains("ite") || slug.Contains("mega"))
			? "items/charizardite-x.png" : "items/rare-candy.png";
		return SpriteImage(slug is null ? fallback : $"items/{slug}.png", size, fallback);
	}

	public static Image BallSprite(int ball, double size = 32)
	{
		var slug = Names.BallSlug(ball);
		return SpriteImage(slug is null ? null : $"items/{slug}.png", size);
	}

	private static async Task LoadSpriteAsync(Image image, string path, string? fallbackPath = null)
	{
		try
		{
			var source = await GetSpriteSourceAsync(path);
			if (source is null && fallbackPath is not null)
				source = await GetSpriteSourceAsync(fallbackPath);
			if (source is not null)
				MainThread.BeginInvokeOnMainThread(() => image.Source = source);
		}
		catch
		{
			// missing sprite -> placeholder (empty)
		}
	}

	/// <summary>
	/// Cached sprite source; concurrent requests for the same path share
	/// one package-file read instead of racing duplicate loads (bag/box
	/// grids request many sprites at once).
	/// </summary>
	private static Task<ImageSource?> GetSpriteSourceAsync(string path)
	{
		lock (SpriteCache)
		{
			if (SpriteCache.TryGetValue(path, out var cached))
				return Task.FromResult(cached);
			if (SpriteInFlight.TryGetValue(path, out var inFlight))
				return inFlight;
			var task = LoadSpriteSourceAsync(path);
			SpriteInFlight[path] = task;
			return task;
		}
	}

	private static async Task<ImageSource?> LoadSpriteSourceAsync(string path)
	{
		ImageSource? source = null;
		try
		{
			using var stream = await FileSystem.OpenAppPackageFileAsync(path);
			using var ms = new MemoryStream();
			await stream.CopyToAsync(ms);
			var bytes = ms.ToArray();
			source = ImageSource.FromStream(() => new MemoryStream(bytes));
		}
		catch
		{
			source = null; // missing sprite -> placeholder (empty)
		}
		lock (SpriteCache)
		{
			SpriteCache[path] = source;
			SpriteInFlight.Remove(path);
		}
		return source;
	}
}

/// <summary>
/// Thick draggable value bar with NO thumb circle (approved preview):
/// drag anywhere on the bar to change the value, haptic tick per step.
///
/// Fill rendering: the fill lives in a proportional (star) grid column,
/// ratio : 1-ratio, so it is sized by layout itself. The previous
/// WidthRequest = track.Width * ratio approach depended on SizeChanged
/// timing: a bar created already at max (IV 31, or right after 一键6V
/// rebuild) could keep WidthRequest 0 and render empty, while EV bars
/// only looked right after a drag re-ran UpdateFill post-layout.
/// </summary>
public sealed class ValueBar : ContentView
{
	private readonly Border _track;
	private readonly Grid _grid;
	private readonly int _min;
	private readonly int _max;
	private int _value;
	private double _panStartValue;

	public event Action<int>? ValueChanged;

	/// <summary>
	/// Optional dynamic ceiling consulted on every set (EV total cap):
	/// the value stops at min(Max, DynamicMax()) while dragging.
	/// </summary>
	public Func<int>? DynamicMax { get; set; }

	/// <summary>
	/// False locks the bar against tap/drag (hyper-trained IV fixed at
	/// 31 until 极限特训 is cancelled). Display value is unaffected.
	/// </summary>
	public bool Editable { get; set; } = true;

	private int EffectiveMax => DynamicMax is null
		? _max
		: Math.Clamp(DynamicMax(), _min, _max);

	public int Value
	{
		get => _value;
		set
		{
			var clamped = Math.Clamp(value, _min, EffectiveMax);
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
		HeightRequest = height;

		var fill = new BoxView
		{
			Color = fillColor,
			HorizontalOptions = LayoutOptions.Fill,
			VerticalOptions = LayoutOptions.Fill,
			CornerRadius = height / 2,
		};
		_grid = new Grid { ColumnSpacing = 0 };
		_grid.Add(fill, 0, 0);
		_track = new Border
		{
			Content = _grid,
			StrokeThickness = 0,
			StrokeShape = new RoundRectangle { CornerRadius = height / 2 },
			HeightRequest = height,
			Padding = 0,
		};
		_track.Themed(VisualElement.BackgroundColorProperty, Ui.Card2);
		Content = _track;
		UpdateFill();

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
		if (!Editable)
			return;
		int before = _value;
		Value = newValue;
		if (_value != before)
			Ui.Haptic();
	}

	private void UpdateFill()
	{
		double ratio = Names.BarFillRatio(_value, _min, _max);
		// Proportional columns: layout sizes the fill, no WidthRequest
		// and no dependence on the track's measured width.
		_grid.ColumnDefinitions.Clear();
		_grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(ratio, GridUnitType.Star)));
		_grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1 - ratio, GridUnitType.Star)));
	}
}

/// <summary>One selectable row in a picker.</summary>
public sealed record PickerItem(int Id, string Title, string? Subtitle = null, string? SpritePath = null, ushort Species = 0, bool Shiny = false, int ItemId = 0, bool Highlight = false);

/// <summary>Searchable list picker page (species / moves / items / locations...).</summary>
public sealed class PickerPage : ContentPage
{
	private readonly IReadOnlyList<PickerItem> _items;
	private readonly Func<PickerItem, Task> _onPick;
	private readonly VerticalStackLayout _list = new() { Spacing = 8 };
	private readonly Entry _search;
	private bool _onlyHighlight;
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
		if (items.Any(i => i.Highlight))
		{
			var filterRow = new HorizontalStackLayout { Spacing = 8 };
			var all = Ui.Chip("全部招式", true);
			var only = Ui.Chip("仅可学", false);
			void SetFilter(bool onlyHighlight)
			{
				_onlyHighlight = onlyHighlight;
				all.BackgroundColor = onlyHighlight ? Colors.Transparent : Ui.Accent;
				only.BackgroundColor = onlyHighlight ? Ui.Green : Colors.Transparent;
				Refresh();
			}
			all.Clicked += (_, _) => SetFilter(false);
			only.Clicked += (_, _) => SetFilter(true);
			filterRow.Add(all);
			filterRow.Add(only);
			var hint = Ui.Label("绿色 = 这只宝可梦能合法学会", 12, color: Ui.Sub);
			hint.VerticalTextAlignment = TextAlignment.Center;
			filterRow.Add(hint);
			layout.Add(filterRow);
		}
		layout.Add(_list);
		Content = new ScrollView { Content = layout };
		Refresh();
	}

	private void Refresh()
	{
		_list.Children.Clear();
		var query = (_search.Text ?? "").Trim();
		var matches = _items
			.Where(i => !_onlyHighlight || i.Highlight || i.Id == 0)
			.Where(i => query.Length == 0
				|| i.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
				|| i.Id.ToString() == query
				|| (i.Subtitle?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
			.OrderByDescending(i => i.Highlight)
			.Take(MaxRows + 1)
			.ToList();

		foreach (var item in matches.Take(MaxRows))
		{
			var row = new HorizontalStackLayout { Spacing = 12 };
			if (item.Species > 0)
				row.Add(Ui.PokemonSprite(item.Species, item.Shiny, 52));
			else if (item.ItemId > 0)
				row.Add(Ui.ItemSprite(item.ItemId, 40));
			else if (item.SpritePath is not null)
				row.Add(Ui.SpriteImage(item.SpritePath, 40));

			var texts = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
			var titleLabel = Ui.Label(item.Highlight ? item.Title : item.Title, 16, bold: item.Highlight);
			if (item.Highlight)
				titleLabel.TextColor = Ui.Green;
			texts.Add(titleLabel);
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


/// <summary>
/// 盒子位置选择（分页）： prev/next box paging exactly like the home
/// box page (big chevrons, 盒子 X/N label, tap label to jump), one
/// 6x5 slot grid per box — never one long list of every box.
/// Default mode = write target (occupied slots confirm overwrite).
/// Party swap/move-in passes confirmOverwrite: false plus a
/// slotEnabled predicate (swap: occupied only); disabled slots are
/// dimmed and not tappable.
/// </summary>
public sealed class SlotPickerPage : ContentPage
{
	private readonly Func<SlotRef, Task> _onPick;
	private readonly Func<PKM?, bool>? _slotEnabled;
	private readonly bool _confirmOverwrite;
	private readonly string _hint;
	private readonly VerticalStackLayout _layout = Ui.PageLayout();
	private int _box;

	public SlotPickerPage(string title, int startBox, Func<SlotRef, Task> onPick,
		Func<PKM?, bool>? slotEnabled = null, bool confirmOverwrite = true,
		string hint = "点一个位置写入；已有宝可梦的位置会先确认覆盖。用 ‹ › 翻盒子。")
	{
		Title = title;
		_onPick = onPick;
		_slotEnabled = slotEnabled;
		_confirmOverwrite = confirmOverwrite;
		_hint = hint;
		_box = startBox;
		Ui.ApplyPageTheme(this);
		_layout.Padding = new Thickness(12, 16, 12, 16);
		Content = new ScrollView { Content = _layout };
		Refresh();
	}

	private void Refresh()
	{
		var sav = SaveSession.EnsureLoaded();
		_box = Math.Clamp(_box, 0, Math.Max(0, sav.BoxCount - 1));
		_layout.Children.Clear();
		_layout.Add(Ui.Label(Title, 20, bold: true));
		var hint = Ui.Label(_hint, 13, color: Ui.Sub);
		hint.LineBreakMode = LineBreakMode.WordWrap;
		_layout.Add(hint);

		// Same selector as the home box page: 52x44 chevrons, label same height.
		Button Chevron(string glyph)
		{
			var button = Ui.Button(glyph, small: true);
			button.WidthRequest = 52;
			button.HeightRequest = 44;
			button.FontSize = 36;
			button.Padding = new Thickness(0);
			button.VerticalOptions = LayoutOptions.Center;
			return button;
		}

		var prev = Chevron("‹");
		prev.Clicked += (_, _) =>
		{
			if (sav.BoxCount > 0)
				_box = (_box - 1 + sav.BoxCount) % sav.BoxCount;
			Ui.Haptic();
			Refresh();
		};
		string boxName = "";
		try
		{
			if (sav is IBoxDetailNameRead named)
				boxName = named.GetBoxName(_box);
		}
		catch { /* default name only */ }
		var label = Ui.Button(
			(string.IsNullOrWhiteSpace(boxName) ? $"盒子 {_box + 1} / {sav.BoxCount}" : $"盒子 {_box + 1} / {sav.BoxCount} · {boxName}") + " ▾",
			small: true);
		label.HeightRequest = 44;
		label.FontSize = 16;
		label.Padding = new Thickness(14, 0);
		label.VerticalOptions = LayoutOptions.Center;
		// Tap the box title: HOME-style green numbered cube grid
		// (BoxOverviewPage), never a text list of boxes.
		label.Clicked += async (_, _) =>
		{
			Ui.Haptic();
			await Navigation.PushAsync(new BoxOverviewPage(_box, box =>
			{
				_box = box;
				Refresh();
			}));
		};
		var next = Chevron("›");
		next.Clicked += (_, _) =>
		{
			if (sav.BoxCount > 0)
				_box = (_box + 1) % sav.BoxCount;
			Ui.Haptic();
			Refresh();
		};
		var selector = new HorizontalStackLayout
		{
			Spacing = 6,
			HorizontalOptions = LayoutOptions.Center,
			VerticalOptions = LayoutOptions.Center,
		};
		selector.Add(prev);
		selector.Add(label);
		selector.Add(next);
		_layout.Add(selector);

		int columns = sav.BoxSlotCount % 6 == 0 ? 6 : 5;
		int rows = (int)Math.Ceiling(sav.BoxSlotCount / (double)columns);
		var grid = new Grid { ColumnSpacing = 4, RowSpacing = 4 };
		for (int c = 0; c < columns; c++)
			grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		for (int r = 0; r < rows; r++)
			grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

		for (int slot = 0; slot < sav.BoxSlotCount; slot++)
		{
			var slotRef = new SlotRef(false, _box, slot);
			var pk = SaveSession.SafeGetSlot(slotRef);
			grid.Add(Cell(slotRef, pk), slot % columns, slot / columns);
		}
		_layout.Add(grid);
	}

	private Border Cell(SlotRef slotRef, PKM? pk)
	{
		bool enabled = _slotEnabled?.Invoke(pk) ?? true;
		var stack = new VerticalStackLayout { Spacing = 0, Padding = new Thickness(2), InputTransparent = true };
		if (pk is null)
		{
			var plus = Ui.Label("+", 24, color: Ui.Sub);
			plus.HorizontalTextAlignment = TextAlignment.Center;
			plus.HeightRequest = Ui.BoxSpriteSize;
			plus.VerticalTextAlignment = TextAlignment.Center;
			stack.Add(plus);
			stack.Add(Ui.Label(" ", 11, color: Ui.Sub));
		}
		else
		{
			var sprite = BadgeIcons.BadgedSprite(pk, Ui.BoxSpriteSize);
			sprite.HorizontalOptions = LayoutOptions.Center;
			stack.Add(sprite);
			var level = Ui.Label(pk.IsEgg ? "蛋" : $"Lv.{pk.CurrentLevel}", 11, color: Ui.Sub);
			level.HorizontalTextAlignment = TextAlignment.Center;
			stack.Add(level);
		}

		var cell = new Border
		{
			Content = stack,
			StrokeThickness = 1,
			StrokeShape = new RoundRectangle { CornerRadius = 12 },
			Padding = 2,
			HeightRequest = 78,
			Opacity = enabled ? 1 : 0.35,
		};
		cell.Themed(VisualElement.BackgroundColorProperty, Ui.Card);
		cell.Themed(Border.StrokeProperty, Ui.Line);
		if (!enabled)
			return cell;

		var tap = new TapGestureRecognizer();
		tap.Tapped += async (_, _) =>
		{
			var occupant = SaveSession.SafeGetSlot(slotRef);
			if (_confirmOverwrite && occupant is not null)
			{
				bool overwrite = await DisplayAlert("覆盖确认",
					$"{slotRef.Describe()}已有{Names.Species(occupant.Species)}（Lv.{occupant.CurrentLevel}），覆盖写入吗？",
					"覆盖写入", "取消");
				if (!overwrite)
					return;
			}
			Ui.Haptic();
			await Navigation.PopAsync();
			await _onPick(slotRef);
		};
		cell.GestureRecognizers.Add(tap);
		return cell;
	}
}
