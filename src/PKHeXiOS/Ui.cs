using System.IO.Compression;
using System.Runtime.CompilerServices;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Storage;
using PKHeX.Core;

namespace PKHeXiOS;


/// <summary>
/// Button-shaped Border+Label with a tap gesture. Deliberately NOT
/// a MAUI Button: on iOS that is a UIButton, whose title/color
/// changes cross-dissolve (old and new text ghost over each other
/// ~0.25 s) even inside PerformWithoutAnimation on this build.
/// A UILabel paints the new text in one frame, so every control
/// whose text or selected color changes on a switch (bag 一键
/// 添加/删除「分类」, box label, chips, nav, dex toggles) uses
/// this instead. Static-text buttons keep using Ui.Button.
/// </summary>
public sealed class TapButton : Border
{
	private readonly Label _label;
	private bool _selected;
	private Color? _activeColor;
	private readonly (Color Light, Color Dark) _unselectedBg;
	private readonly (Color Light, Color Dark) _unselectedText;

	public event EventHandler? Clicked;
	public event EventHandler? Pressed;

	public TapButton(string text, bool primary = false, bool small = false, bool chip = false)
	{
		_unselectedBg = chip ? Ui.Card : Ui.Card2;
		_unselectedText = Ui.Text;
		StrokeThickness = 0;
		StrokeShape = new RoundRectangle { CornerRadius = chip ? 10 : small ? 8 : 12 };
		Padding = chip ? new Thickness(12, 7) : small ? new Thickness(10, 6) : new Thickness(14, 10);
		_label = new Label
		{
			Text = text,
			FontSize = small || chip ? 14 : 16,
			FontAttributes = chip ? FontAttributes.None : FontAttributes.Bold,
			HorizontalTextAlignment = TextAlignment.Center,
			VerticalTextAlignment = TextAlignment.Center,
			LineBreakMode = LineBreakMode.NoWrap,
			InputTransparent = true,
		};
		Content = _label;
		if (primary)
		{
			BackgroundColor = Ui.Accent;
			_label.TextColor = Colors.White;
		}
		else
		{
			this.Themed(VisualElement.BackgroundColorProperty, _unselectedBg);
			_label.Themed(Label.TextColorProperty, _unselectedText);
		}
		var tap = new TapGestureRecognizer();
		tap.Tapped += (_, _) =>
		{
			if (IsEnabled)
				Clicked?.Invoke(this, EventArgs.Empty);
		};
		GestureRecognizers.Add(tap);
		var pointer = new PointerGestureRecognizer();
		pointer.PointerPressed += (_, _) =>
		{
			if (IsEnabled)
				Pressed?.Invoke(this, EventArgs.Empty);
		};
		GestureRecognizers.Add(pointer);
	}

	public string Text
	{
		get => _label.Text;
		set { if (_label.Text != value) _label.Text = value; }
	}

	public double FontSize
	{
		get => _label.FontSize;
		set => _label.FontSize = value;
	}

	public FontAttributes FontAttributes
	{
		get => _label.FontAttributes;
		set => _label.FontAttributes = value;
	}

	public Color TextColor
	{
		get => _label.TextColor;
		set => _label.TextColor = value;
	}

	public LineBreakMode LineBreakMode
	{
		get => _label.LineBreakMode;
		set => _label.LineBreakMode = value;
	}

	public new bool IsEnabled
	{
		get => base.IsEnabled;
		set
		{
			base.IsEnabled = value;
			Opacity = value ? 1 : 0.45;
		}
	}

	public void SetSelected(bool selected, Color? activeColor = null)
	{
		if (_selected == selected && _activeColor == activeColor)
			return;
		_selected = selected;
		_activeColor = activeColor;
		if (selected)
		{
			BackgroundColor = activeColor ?? Ui.Accent;
			_label.TextColor = Colors.White;
		}
		else
		{
			this.Themed(VisualElement.BackgroundColorProperty, _unselectedBg);
			_label.Themed(Label.TextColorProperty, _unselectedText);
		}
	}

	/// <summary>Bottom-nav style: transparent bg, accent/sub text.</summary>
	public void SetNavSelected(bool selected)
	{
		BackgroundColor = Colors.Transparent;
		FontAttributes = selected ? FontAttributes.Bold : FontAttributes.None;
		if (selected)
			_label.TextColor = Ui.Accent;
		else
			_label.Themed(Label.TextColorProperty, Ui.Sub);
	}
}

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

	// Desktop small-icon style (v0.3.17, user-approved preview; retrigger build):
	// outer layout boxes below stay stable, but Pokemon artwork is
	// rendered at PokemonArtworkScale of the box, centered, so corner
	// badges sit in the margin instead of covering the Pokemon.
	// Uniform sprite display boxes (pt). Every Pokémon sprite is
	// rendered in a fixed square box of exactly this size with
	// AspectFit (see SpriteImage). A fixed box alone is NOT enough:
	// base sprites sit on a 96x96 PokeAPI canvas with varying
	// transparent padding and form sprites on a 68x56 PKHeX canvas
	// whose actual artwork is often only ~28x27, so forms rendered
	// tiny next to a normal Arceus. Pokémon sprite PNGs are therefore
	// trimmed to their alpha bounding box and integer-upscaled
	// before display (PokemonPngTrim), so the artwork itself — not
	// the canvas — fills the box for every species/form, in the box
	// grid and the editor alike. BoxSpriteSize ~fills a 6-column box
	// cell's width on a phone (the circled Arceus in the user's
	// screenshot is the size standard).
	public const double BoxSpriteSize = 56;
	public const double PartySpriteSize = 72;
	public const double DetailSpriteSize = 72;
	public const double PokemonArtworkScale = 0.70;

	public static T Themed<T>(this T view, BindableProperty property, (Color Light, Color Dark) colors)
		where T : BindableObject
	{
		view.SetAppThemeColor(property, colors.Light, colors.Dark);
		return view;
	}

	/// <summary>Color a themed pair resolves to right now.</summary>
	public static Color ThemedColor((Color Light, Color Dark) colors)
		=> Application.Current?.RequestedTheme == AppTheme.Dark ? colors.Dark : colors.Light;

	/// <summary>
	/// Scroll a ScrollView to the top synchronously. The async
	/// ScrollToAsync lands a frame (or 30 ms) after the content was
	/// swapped, so a category switch first painted at the old offset
	/// with the new shorter list, then jumped to the top — the bag
	/// switch flicker. Setting the native offset in the same pass,
	/// before rows update, paints exactly once at the top.
	/// </summary>
	public static void ScrollToTopInstant(ScrollView scroll)
	{
#if IOS
		if (scroll.Handler?.PlatformView is UIKit.UIScrollView native)
		{
			native.SetContentOffset(CoreGraphics.CGPoint.Empty, false);
			return;
		}
#endif
		_ = scroll.ScrollToAsync(0, 0, false);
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

	public static TapButton TapButton(string text, bool primary = false, bool small = false)
		=> new(text, primary, small);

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

	/// <summary>Recolor an existing chip in place (no rebuild flicker).
	/// Active color defaults to the red accent; pass Ui.Green for
	/// state toggles that read as on/off (dex 见/捕/闪).</summary>
	public static void SetChipSelected(TapButton chip, bool selected, Color? activeColor = null)
		=> chip.SetSelected(selected, activeColor);

	public static TapButton Chip(string text, bool selected)
	{
		var chip = new TapButton(text, chip: true);
		if (selected)
			chip.SetSelected(true);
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
	// Trimmed PNG bytes per package path, kept beside the
	// StreamImageSource so iOS can assign a decoded UIImage
	// synchronously (see TrySetNativeSprite).
	private static readonly Dictionary<string, byte[]> SpriteBytesCache = new();
#if IOS
	private static readonly Dictionary<string, UIKit.UIImage> NativeSpriteCache = new();
#endif
	private static readonly ConditionalWeakTable<Image, StrongBox<string>> SpriteKeys = new();
	private static readonly Dictionary<string, Task<ImageSource?>> SpriteInFlight = new();
	// Trimmed/upscaled embedded form-sprite PNG bytes, by form key
	// ("{species}-{form}[s]"); decoded+trimmed once, then reused by
	// every box cell / editor header showing that form.
	private static readonly Dictionary<string, byte[]> FormSpriteCache = new();
	private static readonly Dictionary<string, ImageSource> FormSourceCache = new();
	// Per-Image sprite request generation: when an existing Image is
	// re-pointed at another sprite (e.g. dex 闪 toggle), a slower async
	// load for the previous request must not overwrite the newer one.
	// Weak keys: discarded Images (box grid rebuilds) don't leak.
	private static readonly ConditionalWeakTable<Image, StrongBox<int>> SpriteGenerations = new();

	private static int NextSpriteGeneration(Image image)
	{
		var box = SpriteGenerations.GetOrCreateValue(image);
		lock (box)
			return ++box.Value;
	}

	private static bool IsCurrentSpriteGeneration(Image image, int generation)
	{
		if (!SpriteGenerations.TryGetValue(image, out var box))
			return false;
		lock (box)
			return box.Value == generation;
	}

	/// <summary>Synchronous cache hit (no async placeholder flash).</summary>
	private static bool TryGetCachedSource(string path, out ImageSource? source)
	{
		lock (SpriteCache)
			return SpriteCache.TryGetValue(path, out source);
	}

	/// <summary>
	/// Warm the sprite cache for Pokémon about to be shown (adjacent
	/// boxes), off the UI thread and one at a time, so switching boxes
	/// hits the synchronous cache instead of flashing placeholders.
	/// </summary>
	public static void PreloadPokemonSprites(IEnumerable<(ushort Species, bool Shiny, byte Form)> items,
		int delayMs = 350)
	{
		var paths = new List<string>();
		foreach (var (species, shiny, form) in items)
		{
			if (species == 0) continue;
			string suffix = shiny ? "s" : "";
			string path = form > 0 ? $"sprites_hd/{species}-{form}{suffix}.png" : $"sprites_hd/{species}{suffix}.png";
			if (!paths.Contains(path) && !TryGetCachedSource(path, out _))
				paths.Add(path);
		}
		if (paths.Count == 0) return;
		_ = Task.Run(async () =>
		{
			// Let the visible box finish painting first.
			if (delayMs > 0)
				await Task.Delay(delayMs);
			foreach (var path in paths)
			{
				await GetSpriteSourceAsync(path);
				WarmNativeSprite(path);
			}
		});
	}

	/// <summary>Warm item-icon cache (bag pouches) off UI thread.</summary>
	public static void PreloadItemSprites(IEnumerable<int> itemIds)
	{
		var paths = new List<string>();
		foreach (var id in itemIds)
		{
			var slug = Names.ItemSlug(id);
			if (slug is null) continue;
			string path = $"items/{slug}.png";
			if (!paths.Contains(path) && !TryGetCachedSource(path, out _))
				paths.Add(path);
		}
		if (paths.Count == 0) return;
		_ = Task.Run(async () =>
		{
			await Task.Delay(250);
			foreach (var path in paths)
			{
				await GetSpriteSourceAsync(path);
				WarmNativeSprite(path);
			}
		});
	}

	private static byte[] GetFormSpriteBytes(string formKey, string b64)
	{
		lock (FormSpriteCache)
		{
			if (FormSpriteCache.TryGetValue(formKey, out var cached))
				return cached;
			byte[] bytes;
			try
			{
				var raw = Convert.FromBase64String(b64);
				bytes = PokemonPngTrim.TrimAndUpscale(raw, smooth: true) ?? raw;
			}
			catch
			{
				bytes = Array.Empty<byte>(); // corrupt embed -> blank, never crash
			}
			FormSpriteCache[formKey] = bytes;
			return bytes;
		}
	}

	/// <summary>
	/// Assign an already-decoded sprite to the native image view
	/// synchronously, bypassing MAUI's asynchronous StreamImageSource
	/// load. That async load is the remaining box/bag switch flicker:
	/// cells and rows were already reused and the bytes already
	/// cached, but every Source change still blanked the Image for a
	/// frame while iOS re-decoded the stream. A cached UIImage set
	/// directly on the UIImageView paints in the same frame as the
	/// label/text updates around it — switch is one atomic paint.
	/// Returns false when there is no native view yet (control not
	/// in the tree), so callers fall back to Source assignment.
	/// </summary>
	private static bool TrySetNativeSprite(Image image, string key, byte[] bytes)
	{
#if IOS
		if (image.Handler?.PlatformView is not UIKit.UIImageView view)
			return false;
		UIKit.UIImage? native;
		lock (NativeSpriteCache)
		{
			if (!NativeSpriteCache.TryGetValue(key, out native))
			{
				native = UIKit.UIImage.LoadFromData(Foundation.NSData.FromArray(bytes));
				if (native is null)
					return false;
				// Bound the decoded-image cache; box+bag working set
				// is a few hundred small sprites.
				if (NativeSpriteCache.Count > 1200)
					NativeSpriteCache.Clear();
				NativeSpriteCache[key] = native;
			}
		}
		var current = SpriteKeys.GetOrCreateValue(image);
		if (current.Value == key && ReferenceEquals(view.Image, native))
			return true;
		// Clearing Source cancels any pending async stream load that
		// could otherwise land later and overwrite this sprite.
		if (image.Source is not null)
			image.Source = null;
		view.Image = native;
		current.Value = key;
		return true;
#else
		return false;
#endif
	}

	/// <summary>Decode a cached sprite into the native cache ahead of
	/// the switch that will show it (adjacent boxes / bag pouches).</summary>
	private static void WarmNativeSprite(string path)
	{
#if IOS
		byte[]? bytes;
		lock (SpriteCache)
			SpriteBytesCache.TryGetValue(path, out bytes);
		if (bytes is null)
			return;
		lock (NativeSpriteCache)
		{
			if (NativeSpriteCache.ContainsKey(path))
				return;
			var native = UIKit.UIImage.LoadFromData(Foundation.NSData.FromArray(bytes));
			if (native is not null)
			{
				if (NativeSpriteCache.Count > 1200)
					NativeSpriteCache.Clear();
				NativeSpriteCache[path] = native;
			}
		}
#endif
	}

	/// <summary>Clear an Image completely (native + MAUI source).</summary>
	private static void ClearSprite(Image image)
	{
		SpriteKeys.GetOrCreateValue(image).Value = "";
#if IOS
		if (image.Handler?.PlatformView is UIKit.UIImageView view)
			view.Image = null;
#endif
		if (image.Source is not null)
			image.Source = null;
	}

	/// <summary>Cache-hit sprite assignment: native synchronous when
	/// possible, otherwise the cached ImageSource.</summary>
	private static bool TrySetCachedSprite(Image image, string path, ImageSource cached)
	{
		byte[]? bytes;
		lock (SpriteCache)
			SpriteBytesCache.TryGetValue(path, out bytes);
		if (bytes is not null && TrySetNativeSprite(image, path, bytes))
			return true;
		if (!ReferenceEquals(image.Source, cached))
			image.Source = cached;
		SpriteKeys.GetOrCreateValue(image).Value = path;
		return true;
	}

	public static Image SpriteImage(string? packagePath, double size, string? fallbackPath = null, double artworkScale = 1)
	{
		// Fixed square display box + AspectFit. For Pokémon sprites
		// the PNG is alpha-trimmed first (see PokemonPngTrim), so the
		// artwork fills this box uniformly; item/ball sprites are
		// shown untrimmed. InputTransparent so a scroll/drag starting
		// on the sprite reaches the cell gestures and the ScrollView
		// instead of stopping on the image.
		var image = new Image
		{
			WidthRequest = size * artworkScale,
			HeightRequest = size * artworkScale,
			Aspect = Aspect.AspectFit,
			HorizontalOptions = LayoutOptions.Center,
			VerticalOptions = LayoutOptions.Center,
			InputTransparent = true,
		};
		if (packagePath is not null)
		{
			// Cached hit (incl. known-missing -> fallback): set now,
			// no blank-then-pop flash on every grid rebuild.
			if (TryGetCachedSource(packagePath, out var cached) && cached is not null)
				image.Source = cached;
			else if (TryGetCachedSource(packagePath, out _) && fallbackPath is not null
				&& TryGetCachedSource(fallbackPath, out var fb) && fb is not null)
				image.Source = fb;
			else
				_ = LoadSpriteAsync(image, packagePath, fallbackPath, NextSpriteGeneration(image));
		}
		return image;
	}

	public static Image PokemonSprite(ushort species, bool shiny, double size)
		=> PokemonSprite(species, shiny, size, 0);

	/// <summary>
	/// Form-aware sprite, HD first. Build-time downloaded artwork
	/// (DownloadHdSprites.py + HdSpriteMap.txt, PokeAPI official-artwork
	/// with HOME fallback, downscaled to 256px) lives in the package as
	/// sprites_hd/{id}[-{form}][s].png for every species and 412 forms
	/// incl. shiny (Arceus Steel 493-8, Eternal Floette 670-5, ZA megas).
	/// Fallback chain, so a missing/failed HD download never blanks a
	/// sprite: HD exact form+shiny -> embedded pixel form sprite
	/// (FormSprites, original PKHeX b_{id}-{form}; still the only source
	/// for PLA Lord/Lady forms, Arceus Legend, Scatterbug/Spewpa
	/// patterns) -> HD exact form non-shiny (shiny-locked starter
	/// Pikachu/Eevee have no shiny artwork) -> package pixel form ->
	/// HD base -> package pixel base -> non-shiny base. Everything is
	/// alpha-trimmed (PokemonPngTrim) into the same fixed display box,
	/// so HD and pixel sprites render at one uniform size.
	/// </summary>
	public static Image PokemonSprite(ushort species, bool shiny, double size, byte form)
	{
		var img = SpriteImage(null, size, artworkScale: PokemonArtworkScale);
		SetPokemonSprite(img, species, shiny, form);
		return img;
	}

	/// <summary>
	/// Point an EXISTING Image at a Pokémon sprite, reusing the control
	/// (and its decoded native image) instead of swapping in a new
	/// Image — a fresh Image re-decodes even a cached StreamImageSource
	/// asynchronously, which is the white-flash/reload seen when a dex
	/// row updated. Cache hits are applied synchronously in this call;
	/// on a miss the previous sprite stays visible until the new one
	/// loads (never blanked), and a generation guard drops stale async
	/// completions if the image is re-pointed again meanwhile.
	/// </summary>
	public static void SetPokemonSprite(Image image, ushort species, bool shiny, byte form = 0)
	{
		int generation = NextSpriteGeneration(image);
		if (species == 0)
		{
			ClearSprite(image);
			return;
		}
		var steps = SpriteSteps(species, shiny, form);
		// Synchronous cache walk: use the first step already known to
		// exist when every earlier step is known missing (or is the
		// embedded form sprite, whose source is cached too). This
		// covers fallback sprites, not just the HD exact hit.
		foreach (var (path, stepFormKey, _) in steps)
		{
			if (path is not null)
			{
				if (!TryGetCachedSource(path, out var cached))
					break; // unknown yet: async chain decides in order
				if (cached is not null)
				{
					TrySetCachedSprite(image, path, cached);
					return;
				}
			}
			else if (stepFormKey is not null)
			{
				lock (FormSourceCache)
				{
					if (FormSourceCache.TryGetValue(stepFormKey, out var formSource))
					{
						byte[]? formBytes;
						lock (FormSpriteCache)
							FormSpriteCache.TryGetValue(stepFormKey, out formBytes);
						if (formBytes is null || !TrySetNativeSprite(image, "form:" + stepFormKey, formBytes))
						{
							if (!ReferenceEquals(image.Source, formSource))
								image.Source = formSource;
							SpriteKeys.GetOrCreateValue(image).Value = "form:" + stepFormKey;
						}
						return;
					}
				}
				break;
			}
		}
		_ = LoadSpriteChainAsync(image, steps, generation);
	}

	private static List<(string? Path, string? FormKey, string? B64)> SpriteSteps(
		ushort species, bool shiny, byte form)
	{
		string suffix = shiny ? "s" : "";
		string hdExact = form > 0
			? $"sprites_hd/{species}-{form}{suffix}.png"
			: $"sprites_hd/{species}{suffix}.png";
		var steps = new List<(string? Path, string? FormKey, string? B64)>();
		void AddPath(string path)
		{
			if (!steps.Exists(s => s.Path == path))
				steps.Add((path, null, null));
		}
		AddPath(hdExact);
		string formKey = $"{species}-{form}{suffix}";
		if (form > 0 && FormSprites.Base64.TryGetValue(formKey, out var b64))
			steps.Add((null, formKey, b64));
		if (shiny)
			AddPath(form > 0 ? $"sprites_hd/{species}-{form}.png" : $"sprites_hd/{species}.png");
		if (form > 0)
		{
			AddPath($"sprites/{species}-{form}{suffix}.png");
			AddPath($"sprites_hd/{species}{suffix}.png");
		}
		AddPath($"sprites/{species}{suffix}.png");
		if (shiny)
		{
			AddPath($"sprites_hd/{species}.png");
			AddPath($"sprites/{species}.png");
		}
		return steps;
	}

	private static async Task LoadSpriteChainAsync(
		Image image, List<(string? Path, string? FormKey, string? B64)> steps, int generation)
	{
		try
		{
			foreach (var (path, formKey, b64) in steps)
			{
				ImageSource? source = null;
				byte[]? nativeBytes = null;
				string nativeKey = "";
				if (path is not null)
				{
					source = await GetSpriteSourceAsync(path);
					lock (SpriteCache)
						SpriteBytesCache.TryGetValue(path, out nativeBytes);
					nativeKey = path;
				}
				else if (formKey is not null && b64 is not null)
				{
					lock (FormSourceCache)
						FormSourceCache.TryGetValue(formKey, out source);
					if (source is null)
					{
						// Base64 decode + PNG trim off the UI thread.
						var bytes = await Task.Run(() => GetFormSpriteBytes(formKey, b64));
						if (bytes.Length > 0)
						{
							nativeBytes = bytes;
							nativeKey = "form:" + formKey;
							source = ImageSource.FromStream(() => new MemoryStream(bytes));
							lock (FormSourceCache)
								FormSourceCache[formKey] = source;
						}
					}
				}
				if (source is not null)
				{
					// Only the latest request for this Image may set
					// its source; the old sprite stayed up meanwhile.
					var readySource = source;
					var readyBytes = nativeBytes;
					var readyKey = nativeKey;
					MainThread.BeginInvokeOnMainThread(() =>
					{
						if (!IsCurrentSpriteGeneration(image, generation))
							return;
						if (readyBytes is null || !TrySetNativeSprite(image, readyKey, readyBytes))
						{
							if (!ReferenceEquals(image.Source, readySource))
								image.Source = readySource;
							SpriteKeys.GetOrCreateValue(image).Value = readyKey;
						}
					});
					return;
				}
			}
		}
		catch
		{
			// missing sprite -> placeholder (empty)
		}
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

	/// <summary>
	/// Point an EXISTING Image at an item icon, reusing the control:
	/// replacing the Image on every bag pocket switch re-decoded the
	/// icon and flashed blank. Cache hits apply synchronously; on a
	/// miss the previous icon stays until the new one loads.
	/// </summary>
	public static void SetItemSprite(Image image, int itemId)
	{
		var slug = Names.ItemSlug(itemId);
		string? fallback = slug is not null && (slug.Contains("ite") || slug.Contains("mega"))
			? "items/charizardite-x.png" : "items/rare-candy.png";
		string path = slug is null ? fallback : $"items/{slug}.png";
		int generation = NextSpriteGeneration(image);
		if (TryGetCachedSource(path, out var cached) && cached is not null)
		{
			TrySetCachedSprite(image, path, cached);
			return;
		}
		if (TryGetCachedSource(path, out _) && TryGetCachedSource(fallback, out var fb) && fb is not null)
		{
			TrySetCachedSprite(image, fallback, fb);
			return;
		}
		_ = LoadSpriteAsync(image, path, fallback, generation);
	}

	/// <summary>Point an EXISTING Image at a package sprite path, reusing
	/// the control (cache hits synchronous, previous image stays on miss).</summary>
	public static void SetSpritePath(Image image, string? path)
	{
		int generation = NextSpriteGeneration(image);
		if (path is null) { ClearSprite(image); return; }
		if (TryGetCachedSource(path, out var cached) && cached is not null)
		{
			TrySetCachedSprite(image, path, cached);
			return;
		}
		_ = LoadSpriteAsync(image, path, null, generation);
	}

	private static async Task LoadSpriteAsync(Image image, string path, string? fallbackPath = null,
		int generation = 0)
	{
		try
		{
			var source = await GetSpriteSourceAsync(path);
			string readyKey = path;
			if (source is null && fallbackPath is not null)
			{
				source = await GetSpriteSourceAsync(fallbackPath);
				readyKey = fallbackPath;
			}
			if (source is not null)
			{
				byte[]? readyBytes;
				lock (SpriteCache)
					SpriteBytesCache.TryGetValue(readyKey, out readyBytes);
				var readySource = source;
				MainThread.BeginInvokeOnMainThread(() =>
				{
					if (generation != 0 && !IsCurrentSpriteGeneration(image, generation))
						return;
					if (readyBytes is null || !TrySetNativeSprite(image, readyKey, readyBytes))
					{
						if (!ReferenceEquals(image.Source, readySource))
							image.Source = readySource;
						SpriteKeys.GetOrCreateValue(image).Value = readyKey;
					}
				});
			}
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
			// HD item icons first (v0.3.18): PokeAPI items/ mixes tiny
			// 30px pixel sprites (old mega stones, balls, berries...)
			// with 160px Z-A/SV art. DownloadHdItems.py fetches HD bag
			// sprites into items_hd/{slug}.png at build time; preferring
			// them here covers every surface that asks for items/... —
			// bag, held-item badge, detail card, editor header/pickers,
			// donut berries — with the old sprite as fallback.
			byte[]? bytes = null;
			if (path.StartsWith("items/", StringComparison.Ordinal))
			{
				try
				{
					using var hd = await FileSystem.OpenAppPackageFileAsync(
						"items_hd/" + path["items/".Length..]);
					using var hdMs = new MemoryStream();
					await hd.CopyToAsync(hdMs);
					if (hdMs.Length > 0)
						bytes = hdMs.ToArray();
				}
				catch { /* no HD icon: fall through to items/ */ }
			}
			if (bytes is null)
			{
				using var stream = await FileSystem.OpenAppPackageFileAsync(path);
				using var ms = new MemoryStream();
				await stream.CopyToAsync(ms);
				bytes = ms.ToArray();
			}
			// Pokémon and item sprites: trim transparent padding
			// and integer-upscale so the artwork fills the fixed
			// display box like the circled normal Arceus. Item sprites
			// need this too: PokeAPI item art sits on a 30x30 canvas
			// with the actual icon often only ~14x14 (mega stones),
			// so untrimmed a held mega stone rendered at half the
			// alpha badge's size and looked blurry/small in every
			// version. Trimmed+upscaled, the icon itself fills the
			// same badge box as alpha/shiny/tera. HD artwork has
			// soft semi-transparent edges, so its alpha bounding box
			// uses a small threshold instead of >0 (a faint halo
			// would otherwise shrink the artwork in the box).
			// PNG decode/trim/re-encode is CPU work: never on the UI
			// thread (30 sprites at once = visible stutter on box switch).
			if (path.StartsWith("sprites_hd/", StringComparison.Ordinal))
				bytes = await Task.Run(() => PokemonPngTrim.TrimAndUpscale(bytes, alphaThreshold: 16)) ?? bytes;
			else if (path.StartsWith("sprites/", StringComparison.Ordinal)
				|| path.StartsWith("items/", StringComparison.Ordinal))
				// Smooth (bilinear) upscale, not nearest-neighbor:
				// mega stones / item icons / pixel-source Pokemon must
				// not look pixelated at badge or bag size (v0.3.17).
				bytes = await Task.Run(() => PokemonPngTrim.TrimAndUpscale(bytes, smooth: true)) ?? bytes;
			source = ImageSource.FromStream(() => new MemoryStream(bytes));
			lock (SpriteCache)
				SpriteBytesCache[path] = bytes;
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

	/// <summary>
	/// Pure C# PNG alpha-trim + nearest-neighbor integer upscale for
	/// Pokémon sprites (no platform image APIs, no trimming-config
	/// impact). Decodes non-interlaced PNGs of color types 0 (gray),
	/// 2 (RGB), 3 (palette, incl. tRNS), 4 (gray+alpha) and 6 (RGBA)
	/// at bit depths 8/16 and, where the format allows, 1/2/4;
	/// crops to the alpha bounding box with 1px padding; upscales by
	/// the smallest integer factor that makes the larger dimension
	/// at least 112px (factor capped at 16); re-encodes as RGBA PNG.
	/// Returns null on any failure (interlaced, corrupt, fully
	/// transparent, ...) so callers fall back to the original bytes.
	/// </summary>
	private static class PokemonPngTrim
	{
		private const int TargetMaxDimension = 112;
		private const int MaxFactor = 16;
		private const int MaxPixels = 4 * 1024 * 1024;

		public static byte[]? TrimAndUpscale(byte[] png, int alphaThreshold = 0, bool smooth = false)
		{
			try
			{
				return TrimAndUpscaleCore(png, alphaThreshold, smooth);
			}
			catch
			{
				return null; // any decode/encode failure -> original sprite
			}
		}

		private static byte[]? TrimAndUpscaleCore(byte[] png, int alphaThreshold, bool smooth)
		{
			if (png.Length < 8
				|| png[0] != 0x89 || png[1] != (byte)'P' || png[2] != (byte)'N' || png[3] != (byte)'G'
				|| png[4] != 0x0D || png[5] != 0x0A || png[6] != 0x1A || png[7] != 0x0A)
				return null;

			int width = 0, height = 0, bitDepth = 0, colorType = -1;
			byte[]? palette = null;
			byte[]? trns = null;
			using var idat = new MemoryStream();
			bool sawIhdr = false;
			int pos = 8;
			while (pos + 8 <= png.Length)
			{
				uint length = ReadBE32(png, pos);
				if (length > png.Length || pos + 12 + (long)length > png.Length)
					return null;
				int len = (int)length;
				int data = pos + 8;
				if (ChunkIs(png, pos + 4, "IHDR"))
				{
					if (len != 13)
						return null;
					width = (int)ReadBE32(png, data);
					height = (int)ReadBE32(png, data + 4);
					bitDepth = png[data + 8];
					colorType = png[data + 9];
					// Compression / filter methods must be 0; interlaced
					// (Adam7) sprites fall back to the original bytes.
					if (png[data + 10] != 0 || png[data + 11] != 0 || png[data + 12] != 0)
						return null;
					sawIhdr = true;
				}
				else if (ChunkIs(png, pos + 4, "PLTE"))
				{
					palette = png.AsSpan(data, len).ToArray();
				}
				else if (ChunkIs(png, pos + 4, "tRNS"))
				{
					trns = png.AsSpan(data, len).ToArray();
				}
				else if (ChunkIs(png, pos + 4, "IDAT"))
				{
					idat.Write(png, data, len);
				}
				else if (ChunkIs(png, pos + 4, "IEND"))
				{
					break;
				}
				pos += 12 + len;
			}

			if (!sawIhdr || width <= 0 || height <= 0 || (long)width * height > MaxPixels)
				return null;
			int channels = colorType switch
			{
				0 => 1,
				2 => 3,
				3 => 1,
				4 => 2,
				6 => 4,
				_ => 0,
			};
			if (channels == 0 || idat.Length == 0)
				return null;
			bool depthOk = colorType switch
			{
				0 => bitDepth is 1 or 2 or 4 or 8 or 16,
				3 => bitDepth is 1 or 2 or 4 or 8,
				_ => bitDepth is 8 or 16,
			};
			if (!depthOk)
				return null;
			if (colorType == 3 && (palette is null || palette.Length < 3 || palette.Length % 3 != 0))
				return null;

			// Inflate IDAT (zlib stream) and undo per-row filters.
			int rowBytes = (int)(((long)width * channels * bitDepth + 7) / 8);
			long rawLength = (long)(rowBytes + 1) * height;
			if (rawLength > 64L * 1024 * 1024)
				return null;
			var raw = new byte[rawLength];
			idat.Position = 0;
			using (var zlib = new ZLibStream(idat, CompressionMode.Decompress))
			{
				int read = 0;
				while (read < raw.Length)
				{
					int n = zlib.Read(raw, read, raw.Length - read);
					if (n == 0)
						break;
					read += n;
				}
				if (read != raw.Length)
					return null;
			}
			var scan = new byte[rowBytes * height];
			int bpp = Math.Max(1, (channels * bitDepth + 7) / 8);
			for (int y = 0; y < height; y++)
			{
				int src = y * (rowBytes + 1);
				int dst = y * rowBytes;
				int filter = raw[src];
				if (filter > 4)
					return null;
				for (int i = 0; i < rowBytes; i++)
				{
					int a = i >= bpp ? scan[dst + i - bpp] : 0;
					int b = y > 0 ? scan[dst - rowBytes + i] : 0;
					int c = y > 0 && i >= bpp ? scan[dst - rowBytes + i - bpp] : 0;
					int predictor = filter switch
					{
						0 => 0,
						1 => a,
						2 => b,
						3 => (a + b) / 2,
						_ => Paeth(a, b, c),
					};
					scan[dst + i] = (byte)(raw[src + 1 + i] + predictor);
				}
			}

			// tRNS transparent sample values (gray / RGB), compared
			// against raw samples at the PNG's own bit depth.
			int trnsGray = -1, trnsR = -1, trnsG = -1, trnsB = -1;
			if (trns is not null && colorType == 0 && trns.Length >= 2)
				trnsGray = (trns[0] << 8) | trns[1];
			if (trns is not null && colorType == 2 && trns.Length >= 6)
			{
				trnsR = (trns[0] << 8) | trns[1];
				trnsG = (trns[2] << 8) | trns[3];
				trnsB = (trns[4] << 8) | trns[5];
			}

			// Convert to RGBA8. HD artwork is RGBA8: copy scanlines
			// directly (256x256 per sprite, grids load many at once).
			var rgba = new byte[width * height * 4];
			if (colorType == 6 && bitDepth == 8)
			{
				Buffer.BlockCopy(scan, 0, rgba, 0, rgba.Length);
				for (int i = 3; i < rgba.Length; i += 4)
				{
					if (rgba[i] == 0)
						rgba[i - 3] = rgba[i - 2] = rgba[i - 1] = 0;
				}
			}
			else for (int y = 0; y < height; y++)
			{
				int row = y * rowBytes;
				for (int x = 0; x < width; x++)
				{
					byte r, g, b, a;
					switch (colorType)
					{
						case 0:
						{
							int v = Sample(scan, row, x, 0, channels, bitDepth);
							r = g = b = To8(v, bitDepth);
							a = v == trnsGray ? (byte)0 : (byte)255;
							break;
						}
						case 2:
						{
							int vr = Sample(scan, row, x, 0, channels, bitDepth);
							int vg = Sample(scan, row, x, 1, channels, bitDepth);
							int vb = Sample(scan, row, x, 2, channels, bitDepth);
							r = To8(vr, bitDepth);
							g = To8(vg, bitDepth);
							b = To8(vb, bitDepth);
							a = vr == trnsR && vg == trnsG && vb == trnsB ? (byte)0 : (byte)255;
							break;
						}
						case 3:
						{
							int index = Sample(scan, row, x, 0, channels, bitDepth);
							if (index * 3 + 2 >= palette!.Length)
								return null;
							r = palette[index * 3];
							g = palette[index * 3 + 1];
							b = palette[index * 3 + 2];
							a = trns is not null && index < trns.Length ? trns[index] : (byte)255;
							break;
						}
						case 4:
						{
							r = g = b = To8(Sample(scan, row, x, 0, channels, bitDepth), bitDepth);
							a = To8(Sample(scan, row, x, 1, channels, bitDepth), bitDepth);
							break;
						}
						default: // 6
						{
							r = To8(Sample(scan, row, x, 0, channels, bitDepth), bitDepth);
							g = To8(Sample(scan, row, x, 1, channels, bitDepth), bitDepth);
							b = To8(Sample(scan, row, x, 2, channels, bitDepth), bitDepth);
							a = To8(Sample(scan, row, x, 3, channels, bitDepth), bitDepth);
							break;
						}
					}
					if (a == 0)
						r = g = b = 0; // no color bleed from transparent pixels when scaled
					int o = (y * width + x) * 4;
					rgba[o] = r;
					rgba[o + 1] = g;
					rgba[o + 2] = b;
					rgba[o + 3] = a;
				}
			}

			// Alpha bounding box.
			int minX = width, minY = height, maxX = -1, maxY = -1;
			for (int y = 0; y < height; y++)
			{
				for (int x = 0; x < width; x++)
				{
					if (rgba[(y * width + x) * 4 + 3] <= alphaThreshold)
						continue;
					if (x < minX) minX = x;
					if (x > maxX) maxX = x;
					if (y < minY) minY = y;
					if (y > maxY) maxY = y;
				}
			}
			if (maxX < 0)
				return null; // fully transparent -> original

			// Crop with 1px padding (clamped to the canvas).
			minX = Math.Max(0, minX - 1);
			minY = Math.Max(0, minY - 1);
			maxX = Math.Min(width - 1, maxX + 1);
			maxY = Math.Min(height - 1, maxY + 1);
			int cropW = maxX - minX + 1;
			int cropH = maxY - minY + 1;

			int maxDim = Math.Max(cropW, cropH);
			int factor = Math.Max(1, (TargetMaxDimension + maxDim - 1) / maxDim);
			if (factor > MaxFactor)
				factor = MaxFactor;
			while (factor > 1 && (long)cropW * factor * cropH * factor > MaxPixels)
				factor--;
			if (factor == 1 && cropW == width && cropH == height)
				return null; // already fills its canvas -> original
			// HD artwork that already fills >=94% of both canvas
			// dimensions is uniform enough; skip the decode/re-encode
			// cost of cropping a few px (256px sprites, grid loads).
			if (factor == 1 && cropW * 100 >= width * 94 && cropH * 100 >= height * 94)
				return null;

			// Upscale into filtered scanlines. Smooth mode uses
			// premultiplied-alpha bilinear sampling so small item /
			// mega-stone icons render clear and smooth instead of
			// blocky nearest-neighbor pixels.
			int outW = cropW * factor;
			int outH = cropH * factor;
			var outRaw = new byte[(outW * 4 + 1) * outH];
			for (int oy = 0; oy < outH; oy++)
			{
				int dst = oy * (outW * 4 + 1); // filter byte stays 0
				for (int ox = 0; ox < outW; ox++)
				{
					int d = dst + 1 + ox * 4;
					if (!smooth || factor == 1)
					{
						int sy = minY + oy / factor;
						int sx = minX + ox / factor;
						int s = (sy * width + sx) * 4;
						outRaw[d] = rgba[s];
						outRaw[d + 1] = rgba[s + 1];
						outRaw[d + 2] = rgba[s + 2];
						outRaw[d + 3] = rgba[s + 3];
						continue;
					}
					double fx = minX + (ox + 0.5) / factor - 0.5;
					double fy = minY + (oy + 0.5) / factor - 0.5;
					int x0 = Math.Clamp((int)Math.Floor(fx), minX, maxX);
					int y0 = Math.Clamp((int)Math.Floor(fy), minY, maxY);
					int x1 = Math.Min(x0 + 1, maxX);
					int y1 = Math.Min(y0 + 1, maxY);
					double tx = Math.Clamp(fx - x0, 0, 1);
					double ty = Math.Clamp(fy - y0, 0, 1);
					double aSum = 0, rSum = 0, gSum = 0, bSum = 0;
					for (int yy = 0; yy < 2; yy++)
					for (int xx = 0; xx < 2; xx++)
					{
						double w = (xx == 0 ? 1 - tx : tx) * (yy == 0 ? 1 - ty : ty);
						int s = (((yy == 0 ? y0 : y1) * width) + (xx == 0 ? x0 : x1)) * 4;
						double a = rgba[s + 3] / 255.0;
						aSum += w * a;
						rSum += w * a * rgba[s];
						gSum += w * a * rgba[s + 1];
						bSum += w * a * rgba[s + 2];
					}
					outRaw[d + 3] = (byte)Math.Clamp(Math.Round(aSum * 255), 0, 255);
					if (aSum > 0.001)
					{
						outRaw[d] = (byte)Math.Clamp(Math.Round(rSum / aSum), 0, 255);
						outRaw[d + 1] = (byte)Math.Clamp(Math.Round(gSum / aSum), 0, 255);
						outRaw[d + 2] = (byte)Math.Clamp(Math.Round(bSum / aSum), 0, 255);
					}
				}
			}

			// Encode RGBA PNG. Large (HD) outputs use Fastest: the
			// bytes are transient display data, and Optimal on a
			// 256x256 RGBA buffer is the slowest part of a grid load.
			using var compressed = new MemoryStream();
			var level = (long)outW * outH > 40000
				? CompressionLevel.Fastest : CompressionLevel.Optimal;
			using (var zlib = new ZLibStream(compressed, level, leaveOpen: true))
				zlib.Write(outRaw, 0, outRaw.Length);
			using var pngOut = new MemoryStream();
			pngOut.Write(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
			var ihdr = new byte[13];
			WriteBE32(ihdr, 0, (uint)outW);
			WriteBE32(ihdr, 4, (uint)outH);
			ihdr[8] = 8; // bit depth
			ihdr[9] = 6; // color type RGBA
			WriteChunk(pngOut, "IHDR", ihdr);
			WriteChunk(pngOut, "IDAT", compressed.ToArray());
			WriteChunk(pngOut, "IEND", Array.Empty<byte>());
			return pngOut.ToArray();
		}

		private static int Sample(byte[] scan, int row, int x, int channel, int channels, int bitDepth)
		{
			if (bitDepth == 8)
				return scan[row + (x * channels + channel)];
			if (bitDepth == 16)
			{
				int o = row + (x * channels + channel) * 2;
				return (scan[o] << 8) | scan[o + 1];
			}
			// Sub-byte depths only occur with a single channel
			// (gray / palette), packed MSB-first.
			int bitPos = x * bitDepth;
			int shift = 8 - bitDepth - (bitPos % 8);
			return (scan[row + bitPos / 8] >> shift) & ((1 << bitDepth) - 1);
		}

		private static byte To8(int value, int bitDepth) => bitDepth switch
		{
			8 => (byte)value,
			16 => (byte)(value >> 8),
			_ => (byte)(value * 255 / ((1 << bitDepth) - 1)),
		};

		private static int Paeth(int a, int b, int c)
		{
			int p = a + b - c;
			int pa = Math.Abs(p - a);
			int pb = Math.Abs(p - b);
			int pc = Math.Abs(p - c);
			if (pa <= pb && pa <= pc)
				return a;
			return pb <= pc ? b : c;
		}

		private static bool ChunkIs(byte[] png, int offset, string type)
			=> png[offset] == (byte)type[0] && png[offset + 1] == (byte)type[1]
				&& png[offset + 2] == (byte)type[2] && png[offset + 3] == (byte)type[3];

		private static uint ReadBE32(byte[] bytes, int offset)
			=> ((uint)bytes[offset] << 24) | ((uint)bytes[offset + 1] << 16)
				| ((uint)bytes[offset + 2] << 8) | bytes[offset + 3];

		private static void WriteBE32(byte[] bytes, int offset, uint value)
		{
			bytes[offset] = (byte)(value >> 24);
			bytes[offset + 1] = (byte)(value >> 16);
			bytes[offset + 2] = (byte)(value >> 8);
			bytes[offset + 3] = (byte)value;
		}

		private static void WriteChunk(Stream stream, string type, byte[] data)
		{
			var header = new byte[8];
			WriteBE32(header, 0, (uint)data.Length);
			for (int i = 0; i < 4; i++)
				header[4 + i] = (byte)type[i];
			stream.Write(header, 0, header.Length);
			stream.Write(data, 0, data.Length);
			var crcBytes = new byte[4];
			WriteBE32(crcBytes, 0, Crc32(type, data));
			stream.Write(crcBytes, 0, crcBytes.Length);
		}

		private static readonly uint[] CrcTable = BuildCrcTable();

		private static uint[] BuildCrcTable()
		{
			var table = new uint[256];
			for (uint n = 0; n < 256; n++)
			{
				uint c = n;
				for (int k = 0; k < 8; k++)
					c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
				table[n] = c;
			}
			return table;
		}

		private static uint Crc32(string type, byte[] data)
		{
			uint c = 0xFFFFFFFFu;
			for (int i = 0; i < 4; i++)
				c = CrcTable[(c ^ (byte)type[i]) & 0xFF] ^ (c >> 8);
			foreach (byte b in data)
				c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
			return c ^ 0xFFFFFFFFu;
		}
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
public sealed record PickerItem(int Id, string Title, string? Subtitle = null, string? SpritePath = null, ushort Species = 0, bool Shiny = false, int ItemId = 0, bool Highlight = false, int Category = -1);

/// <summary>
/// retrigger v0.3.16 #2 (runner capacity)
/// Searchable list picker page (species / moves / items / locations...).
/// Performance: rows are pooled and reused (never rebuilt per keystroke),
/// search is debounced, matching uses precomputed search text, rows
/// render in batches of 24 with HD sprites (row controls reused,\n/// cache hits synchronous, first rows preloaded) and auto-append
/// on scroll (prefetched before the bottom), so every result is
/// reachable by scrolling — no "只显示前 24 条" cutoff — while
/// tapping 宝可梦/招式 in database filters still reacts at once.
/// </summary>
public sealed class PickerPage : ContentPage
{
	private readonly PickerItem[] _items;
	private readonly string[] _searchText;
	private readonly Func<PickerItem, Task> _onPick;
	private readonly VerticalStackLayout _list = new() { Spacing = 8 };
	private readonly Entry _search;
	private readonly Label _footer = Ui.Label("", 13, color: Ui.Sub);
	private readonly List<Row> _rows = new();
	private bool _onlyHighlight;
	private int _category; // 0 = 全部, else PickerItem.Category
	private bool _filled;
	private CancellationTokenSource? _debounce;
	private const int MaxRows = 24;
	private ScrollView? _scroll;
	private List<int> _filtered = [];
	private int _shown;
	private bool _appending;
	private bool _picking;

	private sealed class Row
	{
		public required Border Card;
		public required Grid Layout;
		public required Image Sprite;
		public required Label Title;
		public required Label Subtitle;
		public PickerItem? Item;
		public string SpriteKey = "";
	}

	public PickerPage(string title, IReadOnlyList<PickerItem> items, Func<PickerItem, Task> onPick, string searchHint = "搜索名称 / 编号", IReadOnlyList<string>? categories = null)
	{
		Title = title;
		// Highlight-first once (only when needed); search text once.
		_items = items.Any(i => i.Highlight)
			? items.OrderByDescending(i => i.Highlight).ToArray()
			: items.ToArray();
		_searchText = _items.Select(i => $"{i.Title}\n{i.Id}\n{i.Subtitle}").ToArray();
		_onPick = onPick;
		Ui.ApplyPageTheme(this);
		// HD picker sprites without the old pixel tradeoff: warm the
		// first rows' HD artwork in the background while the page
		// pushes, so opening/searching hits the synchronous cache.
		Ui.PreloadPokemonSprites(_items.Where(i => i.Species > 0).Take(72)
			.Select(i => (i.Species, i.Shiny, (byte)0)), delayMs: 0);
		Ui.PreloadItemSprites(_items.Where(i => i.ItemId > 0).Take(72).Select(i => i.ItemId));

		_search = Ui.Entry("", searchHint);
		_search.TextChanged += (_, _) => DebounceRefresh();

		var layout = Ui.PageLayout();
		layout.Add(_search);
		if (categories is { Count: > 1 })
		{
			// Bag-like category tabs (v0.3.19, held-item picker): same
			// horizontal chip row as the bag pouches, no scrollbar,
			// chips recolored in place so switching is instant.
			// Index 0 is 全部; item Category values match chip indexes.
			// Id 0 （无） stays visible in every category (see Refresh).
			var chips = new HorizontalStackLayout { Spacing = 8, Padding = new Thickness(0, 4) };
			var buttons = new List<TapButton>();
			for (int i = 0; i < categories.Count; i++)
			{
				int index = i;
				var chip = Ui.Chip(categories[i], i == 0);
				chip.Clicked += (_, _) =>
				{
					if (_category == index)
						return;
					_category = index;
					for (int j = 0; j < buttons.Count; j++)
						Ui.SetChipSelected(buttons[j], j == index);
					Refresh();
				};
				buttons.Add(chip);
				chips.Add(chip);
			}
			layout.Add(new ScrollView
			{
				Orientation = ScrollOrientation.Horizontal,
				HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
				Content = chips,
			});
		}
		if (_items.Any(i => i.Highlight))
		{
			var filterRow = new HorizontalStackLayout { Spacing = 8 };
			var all = Ui.Chip("全部招式", true);
			var only = Ui.Chip("仅可学", false);
			void SetFilter(bool onlyHighlight)
			{
				_onlyHighlight = onlyHighlight;
				all.SetSelected(!onlyHighlight);
				only.SetSelected(onlyHighlight, Ui.Green);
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
		_footer.IsVisible = false;
		layout.Add(_footer);
		_scroll = new ScrollView { Content = layout };
		_scroll.Scrolled += (_, _) => MaybeAppendMore();
		Content = _scroll;
	}

	protected override void OnAppearing()
	{
		base.OnAppearing();
		if (_filled)
			return;
		_filled = true;
		// Let the push transition start before building rows/sprites.
		Refresh();
	}

	private void DebounceRefresh()
	{
		_debounce?.Cancel();
		var cts = new CancellationTokenSource();
		_debounce = cts;
		_ = Task.Run(async () =>
		{
			try
			{
				await Task.Delay(80, cts.Token);
				if (!cts.IsCancellationRequested)
					MainThread.BeginInvokeOnMainThread(Refresh);
			}
			catch (TaskCanceledException) { }
		});
	}

	private Row CreateRow()
	{
		var sprite = Ui.SpriteImage(null, 44);
		var title = Ui.Label("", 16);
		var subtitle = Ui.Label("", 13, color: Ui.Sub);
		var texts = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
		texts.Add(title);
		texts.Add(subtitle);
		// Grid so long titles (TM names) truncate inside the Star
		// column instead of overflowing the card (same fix as bag rows).
		var layout = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Star),
			},
			ColumnSpacing = 12,
		};
		layout.Add(sprite, 0, 0);
		layout.Add(texts, 1, 0);
		var card = Ui.CardView(layout, 10);
		var row = new Row { Card = card, Layout = layout, Sprite = sprite, Title = title, Subtitle = subtitle };
		var tap = new TapGestureRecognizer();
		tap.Tapped += async (_, _) =>
		{
			// Guard double-taps: a second tap during the pop used to
			// pop the page underneath too, leaving a black screen.
			if (_picking || row.Item is not { } item)
				return;
			_picking = true;
			_search.Unfocus();
			try
			{
				await Navigation.PopAsync();
				await _onPick(item);
			}
			catch (Exception ex)
			{
				var host = Application.Current?.Windows.FirstOrDefault()?.Page;
				if (host is not null)
					await host.DisplayAlert("选择失败", ex.Message, "好");
			}
		};
		card.GestureRecognizers.Add(tap);
		_rows.Add(row);
		_list.Add(card);
		return row;
	}

	private void UpdateRow(Row row, PickerItem item)
	{
		row.Item = item;
		row.Card.IsVisible = true;
		row.Title.Text = item.Title;
		row.Title.FontAttributes = item.Highlight ? FontAttributes.Bold : FontAttributes.None;
		if (item.Highlight)
			row.Title.TextColor = Ui.Green;
		else
			row.Title.Themed(Label.TextColorProperty, Ui.Text);
		row.Subtitle.Text = item.Subtitle ?? "";
		row.Subtitle.IsVisible = item.Subtitle is not null;

		string key = item.Species > 0 ? $"p{item.Species}/{(item.Shiny ? 1 : 0)}"
			: item.ItemId > 0 ? $"i{item.ItemId}"
			: item.SpritePath ?? "";
		row.Sprite.IsVisible = key.Length > 0;
		if (key == row.SpriteKey)
			return;
		row.SpriteKey = key;
		if (key.Length == 0)
			return;
		// HD artwork (user: database picker must not be pixel style),
		// reusing the row's existing Image: replacing the control per
		// row re-decoded and flashed; SetPokemonSprite applies cache
		// hits synchronously and keeps the old sprite on a miss.
		if (item.Species > 0)
			Ui.SetPokemonSprite(row.Sprite, item.Species, item.Shiny);
		else if (item.ItemId > 0)
			Ui.SetItemSprite(row.Sprite, item.ItemId);
		else
			Ui.SetSpritePath(row.Sprite, item.SpritePath);
	}

	private void Refresh()
	{
		_debounce?.Cancel();
		var query = (_search.Text ?? "").Trim();
		_filtered = [];
		for (int i = 0; i < _items.Length; i++)
		{
			var item = _items[i];
			if (_onlyHighlight && !item.Highlight && item.Id != 0)
				continue;
			if (_category > 0 && item.Category != _category && item.Id != 0)
				continue;
			if (query.Length > 0
				&& !_searchText[i].Contains(query, StringComparison.OrdinalIgnoreCase))
				continue;
			_filtered.Add(i);
		}
		_shown = 0;
		AppendBatch();
		_footer.IsVisible = _filtered.Count == 0;
		_footer.Text = "没有匹配的结果。";
		// New search/category starts at the top; then fill tall screens.
		Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(30), async () =>
		{
			try { if (_scroll is not null) await _scroll.ScrollToAsync(0, 0, false); }
			catch { }
			MaybeAppendMore();
		});
	}

	/// <summary>Render the next batch of filtered rows, reusing pooled rows.</summary>
	private void AppendBatch()
	{
		int target = Math.Min(_shown + MaxRows, _filtered.Count);
		for (int i = _shown; i < target; i++)
		{
			var row = i < _rows.Count ? _rows[i] : CreateRow();
			UpdateRow(row, _items[_filtered[i]]);
		}
		for (int i = target; i < _rows.Count; i++)
		{
			_rows[i].Item = null;
			_rows[i].Card.IsVisible = false;
		}
		_shown = target;
	}

	/// <summary>
	/// Scroll auto-load: append the next batch well before the user
	/// reaches the bottom, one batch per frame at most, so the full
	/// list scrolls with no cutoff and no waiting.
	/// </summary>
	private void MaybeAppendMore()
	{
		if (_appending || _scroll is null || _shown >= _filtered.Count)
			return;
		double remaining = _scroll.ContentSize.Height - (_scroll.ScrollY + _scroll.Height);
		if (remaining > 1800)
			return;
		_appending = true;
		try { AppendBatch(); }
		finally { _appending = false; }
		if (_shown < _filtered.Count)
			Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(16), MaybeAppendMore);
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
	private bool _picking;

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
		TapButton Chevron(string glyph)
		{
			var button = Ui.TapButton(glyph, small: true);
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
		var label = Ui.TapButton(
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
			if (_picking) return;
			var occupant = SaveSession.SafeGetSlot(slotRef);
			if (_confirmOverwrite && occupant is not null)
			{
				bool overwrite = await DisplayAlert("覆盖确认",
					$"{slotRef.Describe()}已有{Names.Species(occupant.Species)}（Lv.{occupant.CurrentLevel}），覆盖写入吗？",
					"覆盖写入", "取消");
				if (!overwrite)
					return;
			}
			_picking = true;
			Ui.Haptic();
			await Navigation.PopAsync();
			try
			{
				await _onPick(slotRef);
			}
			catch (Exception ex)
			{
				// Unguarded, a write failure here (e.g. cross-generation
				// format mismatch) crashed the whole app.
				var host = Application.Current?.Windows.FirstOrDefault()?.Page ?? this;
				await host.DisplayAlert("写入失败", ex.Message, "好");
			}
		};
		cell.GestureRecognizers.Add(tap);
		return cell;
	}
}
