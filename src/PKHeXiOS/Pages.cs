using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Graphics;
using PKHeX.Core;

namespace PKHeXiOS;

/// <summary>Shared flows: import/export save, editor opening, add Pokémon.</summary>
public static class Flows
{
	public static async Task ImportSaveAsync(Page page)
	{
		try
		{
			var result = await FilePicker.Default.PickAsync(new PickOptions
			{
				PickerTitle = "选择存档文件",
				FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
				{
					{ DevicePlatform.iOS, new[] { "public.data" } },
					{ DevicePlatform.Android, new[] { "*/*" } },
				}),
			});
			if (result is null)
				return;
			using var stream = await result.OpenReadAsync();
			using var ms = new MemoryStream();
			await stream.CopyToAsync(ms);
			var data = ms.ToArray();

			// Single .pk file? Offer to place it in the box instead.
			var pk = SaveSession.ImportPk(data);
			if (pk is not null && pk.Species != 0 && data.Length < 4096)
			{
				bool place = await page.DisplayAlert("单只宝可梦文件",
					$"检测到 {Names.Species(pk.Species)} 的单只文件，选择写入位置吗？", "选择位置", "取消");
				if (place)
				{
					await page.Navigation.PushAsync(new SlotPickerPage("写入到…", 0, async slot =>
					{
						SaveSession.SetSlot(slot, pk);
						await page.DisplayAlert("已写入", $"{Names.Species(pk.Species)} 已写入{slot.Describe()}。", "好");
					}));
				}
				return;
			}

			var error = SaveSession.Load(data, result.FileName);
			if (error is not null)
				await page.DisplayAlert("无法加载存档", error, "好");
			else
				await page.DisplayAlert("导入成功",
					$"{Names.VersionName(SaveSession.Save!.Version)} · 训练家 {SaveSession.Save.OT}\n原始备份已保存在 App 内。", "好");
		}
		catch (Exception ex)
		{
			await page.DisplayAlert("导入失败", ex.Message, "好");
		}
	}

	public static async Task ExportSaveAsync(Page page)
	{
		try
		{
			var bytes = SaveSession.ExportBytes();
			var path = Path.Combine(FileSystem.CacheDirectory, SaveSession.FileName);
			await File.WriteAllBytesAsync(path, bytes);
			await Share.Default.RequestAsync(new ShareFileRequest
			{
				Title = "导出存档",
				File = new ShareFile(path),
			});
			SaveSession.Edited = false;
		}
		catch (Exception ex)
		{
			await page.DisplayAlert("导出失败", ex.Message, "好");
		}
	}

	/// <summary>
	/// 保存PKM： export a single Pokémon as a .pk* file via the share
	/// sheet. Callable from the editor / box / party / save pages.
	/// </summary>
	public static async Task ExportPkAsync(Page page, PKM pk)
	{
		try
		{
			var bytes = SaveSession.ExportPkBytes(pk);
			// pk.FileName embeds nickname/OT text; strip anything that
			// can't go in a file name so the share sheet always opens.
			var name = pk.FileName;
			foreach (var c in Path.GetInvalidFileNameChars())
				name = name.Replace(c, '_');
			if (string.IsNullOrWhiteSpace(name))
				name = $"pokemon.{pk.Extension}";
			var path = Path.Combine(FileSystem.CacheDirectory, name);
			await File.WriteAllBytesAsync(path, bytes);
			await Share.Default.RequestAsync(new ShareFileRequest
			{
				Title = "导出宝可梦",
				File = new ShareFile(path),
			});
		}
		catch (Exception ex)
		{
			await page.DisplayAlert("导出失败", ex.Message, "好");
		}
	}

	/// <summary>Open editor for an existing slot.</summary>
	public static async Task EditSlotAsync(Page page, SlotRef slot)
	{
		var pk = SaveSession.SafeGetSlot(slot);
		if (pk is null)
			return;
		await page.Navigation.PushAsync(new EditPage(pk, slot.IsParty ? "保存到队伍" : "写入盒子", edited =>
		{
			SaveSession.SetSlot(slot, edited);
			return Task.FromResult(true);
		}, slot.IsParty));
	}

	/// <summary>
	/// Open editor for a new/generated PKM. With an explicit target slot it
	/// writes there; otherwise 写入盒子 opens the slot picker so the user
	/// chooses the exact box/slot (never a random/first-empty slot).
	/// </summary>
	public static async Task EditNewAsync(Page page, PKM pk, SlotRef? target = null)
	{
		await page.Navigation.PushAsync(new EditPage(pk, "写入盒子", async edited =>
		{
			if (target is { } slot)
			{
				SaveSession.SetSlot(slot, edited);
				await page.DisplayAlert("已写入", $"{Names.Species(edited.Species)} 已写入{slot.Describe()}。", "好");
				return true;
			}
			await page.Navigation.PushAsync(new SlotPickerPage("写入到…", 0, async picked =>
			{
				SaveSession.SetSlot(picked, edited);
				await page.DisplayAlert("已写入", $"{Names.Species(edited.Species)} 已写入{picked.Describe()}。", "好");
				// Picker already popped itself; now pop the editor underneath.
				await page.Navigation.PopAsync();
			}));
			return false; // keep editor open under the picker
		}));
	}

	/// <summary>新增宝可梦： species picker with generation filter, then editor.</summary>
	public static async Task AddPokemonAsync(Page page, SlotRef? target = null)
	{
		await page.Navigation.PushAsync(new SpeciesPickerPage(async species =>
		{
			var pk = SaveSession.CreateBlank(species);
			await EditNewAsync(page, pk, target);
		}));
	}
}

/// <summary>Species picker with generation chips + search （新增宝可梦）.</summary>
public sealed class SpeciesPickerPage : ContentPage
{
	private readonly Func<ushort, Task> _onPick;
	private readonly VerticalStackLayout _list = new() { Spacing = 8 };
	private readonly HorizontalStackLayout _chips = new() { Spacing = 8, Padding = new Thickness(0, 4) };
	private readonly Entry _search;
	private int _generation; // 0 = all

	public SpeciesPickerPage(Func<ushort, Task> onPick)
	{
		_onPick = onPick;
		Title = "新增宝可梦";
		Ui.ApplyPageTheme(this);

		_search = Ui.Entry("", "搜索种类 / 编号，如 皮卡丘、25");
		_search.TextChanged += (_, _) => Refresh();

		var layout = Ui.PageLayout();
		layout.Add(_search);
		layout.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = _chips });
		layout.Add(_list);
		layout.Add(Ui.Label("也可以从相遇数据库 / 配信数据库生成合法来源的宝可梦。", 13, color: Ui.Sub));
		Content = new ScrollView { Content = layout };
		RefreshChips();
		Refresh();
	}

	private void RefreshChips()
	{
		_chips.Children.Clear();
		for (int gen = 0; gen <= 9; gen++)
		{
			int captured = gen;
			var chip = Ui.Chip(gen == 0 ? "全部" : $"{gen}代", gen == _generation);
			chip.Clicked += (_, _) =>
			{
				_generation = captured;
				RefreshChips();
				Refresh();
			};
			_chips.Add(chip);
		}
	}

	private void Refresh()
	{
		_list.Children.Clear();
		var sav = SaveSession.EnsureLoaded();
		int max = Math.Min((int)sav.MaxSpeciesID, Names.Zh.specieslist.Length - 1);
		var query = (_search.Text ?? "").Trim();
		int shown = 0;
		for (ushort i = 1; i <= max && shown < 150; i++)
		{
			if (_generation != 0 && Names.GenerationOfSpecies(i) != _generation)
				continue;
			var name = Names.Species(i);
			if (query.Length > 0 && !name.Contains(query, StringComparison.OrdinalIgnoreCase) && i.ToString() != query)
				continue;
			shown++;

			var row = new HorizontalStackLayout { Spacing = 12 };
			row.Add(Ui.PokemonSprite(i, false, 48));
			var texts = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
			texts.Add(Ui.Label(name, 16));
			texts.Add(Ui.Label($"#{i:0000} · 第{Names.GenerationOfSpecies(i)}世代", 13, color: Ui.Sub));
			row.Add(texts);
			var spacer = new BoxView { WidthRequest = 1, Color = Colors.Transparent, HorizontalOptions = LayoutOptions.FillAndExpand };
			row.Add(spacer);
			var create = Ui.Button("新建", primary: true, small: true);
			create.VerticalOptions = LayoutOptions.Center;
			ushort species = i;
			create.Clicked += async (_, _) =>
			{
				await Navigation.PopAsync();
				await _onPick(species);
			};
			row.Add(create);
			_list.Add(Ui.CardView(row, 10));
		}
		if (shown == 0)
			_list.Add(Ui.Label("没有匹配的种类。", 14, color: Ui.Sub));
		else if (shown >= 150)
			_list.Add(Ui.Label("只显示前 150 条，请输入关键词缩小范围。", 13, color: Ui.Sub));
	}
}

/// <summary>数据库： 相遇数据库 / 配信数据库 with filters + autocomplete.</summary>
public sealed class DatabaseView : ContentView
{
	private readonly Page _page;
	private readonly VerticalStackLayout _list = new() { Spacing = 8 };
	private readonly VerticalStackLayout _suggestions = new() { Spacing = 6 };
	private readonly HorizontalStackLayout _tabs = new() { Spacing = 8 };
	private readonly Entry _search;
	private readonly Button _filterButton;
	private int _tab; // 0 encounter, 1 gift
	private Names.DbFilters _filters = new();
	private CancellationTokenSource? _debounce;
	private int _searchGeneration;
	private bool _resetting;

	public DatabaseView(Page page)
	{
		_page = page;
		_search = Ui.Entry("", "搜索宝可梦 / 地点 / 活动名");
		_search.TextChanged += (_, _) =>
		{
			if (_resetting)
				return;
			RefreshSuggestions();
			DebounceSearch();
		};
		_search.Completed += async (_, _) => await SearchAsync();

		var layout = Ui.PageLayout();
		// Title row + 手动重置： state is kept across bottom-tab switches
		// (MainPage caches this view); only this button clears it.
		var titleRow = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Auto),
			},
			ColumnSpacing = 8,
		};
		var title = Ui.Label("数据库", 26, bold: true);
		title.VerticalTextAlignment = TextAlignment.Center;
		titleRow.Add(title, 0, 0);
		var reset = Ui.Button("手动重置", small: true);
		reset.VerticalOptions = LayoutOptions.Center;
		reset.Clicked += (_, _) => ResetState();
		titleRow.Add(reset, 1, 0);
		layout.Add(titleRow);
		// 图鉴编辑 / 插件入口 (also reachable as PokedexEditorPage /
		// PluginsPage for the settings page to push directly).
		var toolRow = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
			},
			ColumnSpacing = 8,
		};
		var dexButton = Ui.Button("图鉴编辑", small: true);
		dexButton.Clicked += async (_, _) =>
			await _page.Navigation.PushAsync(new PokedexEditorPage());
		toolRow.Add(dexButton, 0, 0);
		var pluginButton = Ui.Button("插件", small: true);
		pluginButton.Clicked += async (_, _) =>
			await _page.Navigation.PushAsync(new PluginsPage());
		toolRow.Add(pluginButton, 1, 0);
		layout.Add(toolRow);
		layout.Add(_tabs);
		// 查询条件 prominent at the very top (above search + results):
		// full-width primary button so it can't be missed.
		_filterButton = Ui.Button("⚙ 查询条件：任意 ›", primary: true);
		_filterButton.HorizontalOptions = LayoutOptions.Fill;
		_filterButton.HeightRequest = 52;
		_filterButton.FontSize = 17;
		_filterButton.Clicked += async (_, _) =>
		{
			await _page.Navigation.PushAsync(new DbFilterPage(_tab == 0, _filters, async filters =>
			{
				_filters = filters;
				RefreshFilterButton();
				await SearchAsync();
			}));
		};
		layout.Add(_filterButton);
		var searchRow = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
			ColumnSpacing = 8,
		};
		searchRow.Add(_search, 0, 0);
		var searchButton = Ui.Button("搜索", primary: true, small: true);
		searchButton.Clicked += async (_, _) => await SearchAsync();
		searchRow.Add(searchButton, 1, 0);
		layout.Add(searchRow);
		layout.Add(_suggestions);
		layout.Add(_list);
		Content = new ScrollView { Content = layout };
		RefreshTabs();
		RefreshFilterButton();
		ShowHint();
	}

	/// <summary>
	/// 手动重置： back to defaults (encounter tab, no filters, empty
	/// search, no results). This is the ONLY way database state clears —
	/// leaving/returning via the bottom nav keeps everything as-is.
	/// </summary>
	private void ResetState()
	{
		Ui.Haptic();
		_debounce?.Cancel();
		_searchGeneration++; // drop any in-flight search results
		_tab = 0;
		_filters = new Names.DbFilters();
		_resetting = true;
		_search.Text = "";
		_resetting = false;
		_suggestions.Children.Clear();
		RefreshTabs();
		RefreshFilterButton();
		ShowHint();
	}

	private void RefreshFilterButton()
		=> _filterButton.Text = $"⚙ 查询条件：{_filters.Describe()} ›";

	private void RefreshTabs()
	{
		_tabs.Children.Clear();
		for (int i = 0; i < 2; i++)
		{
			int index = i;
			var chip = Ui.Chip(i == 0 ? "相遇数据库" : "配信数据库", i == _tab);
			chip.Clicked += async (_, _) =>
			{
				_tab = index;
				RefreshTabs();
				if ((_search.Text ?? "").Trim().Length > 0 || !_filters.IsDefault)
					await SearchAsync();
				else
					ShowHint();
			};
			_tabs.Add(chip);
		}
	}

	private void ShowHint()
	{
		_list.Children.Clear();
		_list.Add(Ui.Label(_tab == 0
			? "输入宝可梦名字（会实时联想并搜索），查询它在全部世代/版本中的合法相遇（野生/传说/蛋/配信），点生成进入编辑页，再选择写入位置。"
			: "输入宝可梦名字或活动名搜索全部配信，点生成带配信信息进入编辑页，再选择写入位置。", 14, color: Ui.Sub));
	}

	private void RefreshSuggestions()
	{
		_suggestions.Children.Clear();
		var query = (_search.Text ?? "").Trim();
		if (query.Length == 0)
			return;
		foreach (var species in Names.SpeciesSuggestions(query, 8))
		{
			var row = new HorizontalStackLayout { Spacing = 10 };
			row.Add(Ui.PokemonSprite(species, false, 36));
			var label = Ui.Label($"{Names.Species(species)}  #{species:0000}", 15);
			label.VerticalTextAlignment = TextAlignment.Center;
			row.Add(label);
			var card = Ui.CardView(row, 8);
			var tap = new TapGestureRecognizer();
			var captured = species;
			tap.Tapped += async (_, _) =>
			{
				_search.Text = Names.Species(captured);
				_suggestions.Children.Clear();
				await SearchAsync();
			};
			card.GestureRecognizers.Add(tap);
			_suggestions.Add(card);
		}
	}

	private void DebounceSearch()
	{
		_debounce?.Cancel();
		var cts = new CancellationTokenSource();
		_debounce = cts;
		_ = Task.Run(async () =>
		{
			try
			{
				await Task.Delay(700, cts.Token);
				if (!cts.IsCancellationRequested)
					MainThread.BeginInvokeOnMainThread(async () => await SearchAsync());
			}
			catch (TaskCanceledException) { }
		});
	}

	private async Task SearchAsync()
	{
		var query = (_search.Text ?? "").Trim();
		if (query.Length == 0 && _filters.Species == 0)
		{
			ShowHint();
			return;
		}
		int generation = ++_searchGeneration;
		_list.Children.Clear();
		_list.Add(Ui.Label("搜索中…", 14, color: Ui.Sub));
		try
		{
			if (_tab == 0)
				await SearchEncountersAsync(query, generation);
			else
				await SearchGiftsAsync(query, generation);
		}
		catch (Exception ex)
		{
			if (generation != _searchGeneration)
				return;
			_list.Children.Clear();
			_list.Add(Ui.Label($"搜索失败：{ex.Message}", 14, color: Ui.Sub));
		}
	}

	private async Task SearchEncountersAsync(string query, int generation)
	{
		var filters = _filters.Clone();
		var species = filters.Species != 0
			? new List<ushort> { filters.Species }
			: Names.SpeciesSuggestions(query, 6);
		if (species.Count == 0)
		{
			_list.Children.Clear();
			_list.Add(Ui.Label("没有匹配的宝可梦名字。", 14, color: Ui.Sub));
			return;
		}
		var results = await Task.Run(() => Names.SearchEncounters(species, filters));
		if (generation != _searchGeneration)
			return;

		_list.Children.Clear();
		if (results.Count == 0)
		{
			_list.Add(Ui.Label("没有找到相遇数据。试试放宽查询条件。", 14, color: Ui.Sub));
			return;
		}
		_list.Add(Ui.Label($"共 {results.Count} 条（全部世代）", 13, color: Ui.Sub));
		foreach (var enc in results)
		{
			var captured = enc;
			bool alpha = Names.IsAlphaEncounter(enc);
			var title = $"{Names.Species(enc.Species)}{(enc.Shiny == Shiny.Never ? "" : enc.Shiny == Shiny.Random ? " ☆" : " ★")}{(alpha ? " · 头目" : "")}";
			var subtitle = string.Join("\n", Names.EncounterDetailLines(enc));
			_list.Add(ResultCard(enc.Species, enc.Shiny is Shiny.Always or Shiny.AlwaysStar or Shiny.AlwaysSquare, title, subtitle, async () =>
			{
				try
				{
					// Full legal fixups: alpha/plus/fateful/tracker/ribbons/marks
					// (+ HOME shiny Volcanion data), not just alpha+plus.
					var pk = Names.GenerateLegal(captured, SaveSession.EnsureLoaded());
					await Flows.EditNewAsync(_page, pk);
				}
				catch (Exception ex)
				{
					await _page.DisplayAlert("生成失败", ex.Message, "好");
				}
			}, alpha));
		}
	}

	private async Task SearchGiftsAsync(string query, int generation)
	{
		var filters = _filters.Clone();
		var matches = await Task.Run(() => Names.SearchGifts(query, filters));
		if (generation != _searchGeneration)
			return;

		_list.Children.Clear();
		if (matches.Count == 0)
		{
			_list.Add(Ui.Label("没有找到配信数据。试试放宽查询条件。", 14, color: Ui.Sub));
			return;
		}
		_list.Add(Ui.Label($"共 {matches.Count} 条（配信库共 {Names.AllGifts().Count} 条）", 13, color: Ui.Sub));
		foreach (var gift in matches)
		{
			var captured = gift;
			bool alpha = Names.IsAlphaEncounter(gift);
			var title = $"{Names.Species(gift.Species)}{(gift.Shiny == Shiny.Never ? "" : gift.Shiny == Shiny.Random ? " ☆" : " ★")}{(alpha ? " · 头目" : "")}";
			var subtitle = string.Join("\n", Names.GiftDetailLines(gift));
			_list.Add(ResultCard(gift.Species, gift.Shiny is Shiny.Always or Shiny.AlwaysStar or Shiny.AlwaysSquare, title, subtitle, async () =>
			{
				try
				{
					// Full legal fixups: alpha/plus/fateful/tracker/ribbons/marks
					// (+ HOME shiny Volcanion data), not just alpha+plus.
					var pk = Names.GenerateLegal(captured, SaveSession.EnsureLoaded());
					await Flows.EditNewAsync(_page, pk);
				}
				catch (Exception ex)
				{
					await _page.DisplayAlert("生成失败", ex.Message, "好");
				}
			}, alpha));
		}
	}

	private Border ResultCard(ushort species, bool shiny, string title, string subtitle, Func<Task> onGenerate, bool alpha = false)
	{
		var texts = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
		texts.Add(Ui.Label(title, 16, bold: true));
		var sub = Ui.Label(subtitle, 13, color: Ui.Sub);
		sub.LineBreakMode = LineBreakMode.WordWrap;
		texts.Add(sub);

		var generate = Ui.Button("生成", primary: true, small: true);
		generate.WidthRequest = 72;
		generate.VerticalOptions = LayoutOptions.Center;
		generate.Clicked += async (_, _) => await onGenerate();

		var grid = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Auto),
			},
			ColumnSpacing = 12,
		};
		var spriteArea = new Grid { WidthRequest = 56, HeightRequest = 56 };
		var sprite = Ui.PokemonSprite(species, shiny, 56);
		sprite.HorizontalOptions = LayoutOptions.Center;
		sprite.VerticalOptions = LayoutOptions.Center;
		spriteArea.Add(sprite);
		if (alpha)
			spriteArea.Add(BadgeIcons.BadgeImage(BadgeIcons.Alpha));
		grid.Add(spriteArea, 0, 0);
		grid.Add(texts, 1, 0);
		grid.Add(generate, 2, 0);
		return Ui.CardView(grid, 12);
	}
}

/// <summary>
/// 查询条件 dialog (pkhex.cn style): 闪光/蛋 tri-state, species, moves 1-4,
/// source version, include egg/gift toggles, 确定/重置条件/取消.
/// </summary>
public sealed class DbFilterPage : ContentPage
{
	private readonly bool _encounter;
	private readonly Names.DbFilters _filters;
	private readonly Func<Names.DbFilters, Task> _onApply;
	private readonly VerticalStackLayout _layout = Ui.PageLayout();

	public DbFilterPage(bool encounter, Names.DbFilters current, Func<Names.DbFilters, Task> onApply)
	{
		_encounter = encounter;
		_filters = current.Clone();
		_onApply = onApply;
		Title = encounter ? "相遇数据库 · 查询条件" : "配信数据库 · 查询条件";
		Ui.ApplyPageTheme(this);
		Content = new ScrollView { Content = _layout };
		Refresh();
	}

	private void Refresh()
	{
		_layout.Children.Clear();
		_layout.Add(Ui.Label(_encounter ? "相遇数据库" : "配信数据库", 22, bold: true));

		_layout.Add(TriStateRow("闪光", _filters.ShinyOnly, v => { _filters.ShinyOnly = v; Refresh(); }));
		_layout.Add(TriStateRow("蛋", _filters.EggOnly, v => { _filters.EggOnly = v; Refresh(); }));

		_layout.Add(Ui.ValueRow("宝可梦",
			_filters.Species == 0 ? "任意" : Names.Species(_filters.Species), async () =>
		{
			var items = new List<PickerItem> { new(0, "任意") };
			int max = Names.Zh.specieslist.Length - 1;
			for (ushort i = 1; i <= max; i++)
				items.Add(new PickerItem(i, Names.Species(i), $"#{i:0000}", Species: i));
			await Navigation.PushAsync(new PickerPage("选择宝可梦", items, item =>
			{
				_filters.Species = (ushort)item.Id;
				Refresh();
				return Task.CompletedTask;
			}));
		}));

		for (int i = 0; i < 4; i++)
		{
			int index = i;
			_layout.Add(Ui.ValueRow($"招式{index + 1}",
				_filters.Moves[index] == 0 ? "任意" : Names.Move(_filters.Moves[index]), async () =>
			{
				var items = new List<PickerItem> { new(0, "任意") };
				int max = Names.Zh.movelist.Length - 1;
				for (ushort m = 1; m <= max; m++)
				{
					if (!string.IsNullOrEmpty(Names.Zh.movelist[m]))
						items.Add(new PickerItem(m, Names.Move(m), $"#{m}"));
				}
				await Navigation.PushAsync(new PickerPage($"选择招式{index + 1}", items, item =>
				{
					_filters.Moves[index] = (ushort)item.Id;
					Refresh();
					return Task.CompletedTask;
				}));
			}));
		}

		_layout.Add(Ui.ValueRow("来源版本",
			_filters.Version is { } v ? Names.VersionName(v) : "任意", async () =>
		{
			var items = new List<PickerItem> { new(-1, "任意") };
			items.AddRange(Names.TemplateVersions.Select(t => new PickerItem((int)t.Version, t.Label)));
			await Navigation.PushAsync(new PickerPage("选择来源版本", items, item =>
			{
				_filters.Version = item.Id < 0 ? null : (GameVersion)item.Id;
				Refresh();
				return Task.CompletedTask;
			}));
		}));

		if (_encounter)
		{
			_layout.Add(SwitchRow("宝可梦的蛋", _filters.IncludeEgg, v => _filters.IncludeEgg = v));
			_layout.Add(SwitchRow("宝可梦的配信", _filters.IncludeGift, v => _filters.IncludeGift = v));
		}

		var buttons = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
			},
			ColumnSpacing = 10,
		};
		var confirm = Ui.Button("确定", primary: true);
		confirm.Clicked += async (_, _) =>
		{
			await Navigation.PopAsync();
			await _onApply(_filters.Clone());
		};
		var reset = Ui.Button("重置条件");
		reset.Clicked += (_, _) =>
		{
			var fresh = new Names.DbFilters();
			_filters.ShinyOnly = fresh.ShinyOnly;
			_filters.EggOnly = fresh.EggOnly;
			_filters.Species = fresh.Species;
			_filters.Moves = fresh.Moves;
			_filters.Version = fresh.Version;
			_filters.IncludeEgg = fresh.IncludeEgg;
			_filters.IncludeGift = fresh.IncludeGift;
			Refresh();
		};
		var cancel = Ui.Button("取消");
		cancel.Clicked += async (_, _) => await Navigation.PopAsync();
		buttons.Add(confirm, 0, 0);
		buttons.Add(reset, 1, 0);
		buttons.Add(cancel, 2, 0);
		_layout.Add(buttons);
	}

	private Border TriStateRow(string label, bool? value, Action<bool?> set)
	{
		var row = new HorizontalStackLayout { Spacing = 8 };
		void AddChip(string text, bool? chipValue)
		{
			var chip = Ui.Chip(text, value == chipValue);
			chip.Clicked += (_, _) => set(chipValue);
			row.Add(chip);
		}
		AddChip("任意", null);
		AddChip("是", true);
		AddChip("否", false);
		return Ui.Row(label, row);
	}

	private Border SwitchRow(string label, bool value, Action<bool> set)
	{
		var sw = new Switch { IsToggled = value, OnColor = Ui.Accent };
		sw.Toggled += (_, e) => set(e.Value);
		return Ui.Row(label, sw);
	}
}

/// <summary>
/// 背包： pouches with matching item icons, counts, add/delete, plus the
/// Z-A 甜甜圈 section (auto-shown only for SAV9ZA).
///
/// Performance: the old version built up to 200 rows (each with sprite +
/// entry + buttons) synchronously on open and rebuilt ALL of them on
/// every quantity edit — opening lagged, and editing a count froze
/// (RefreshList clearing the list re-fired Entry.Unfocused, which
/// re-entered SetCount/RefreshList). Now: construction is deferred to
/// Loaded, rows render in lazy batches of <see cref="PageSize"/> with a
/// 加载更多 footer, search is debounced, sprites share in-flight loads
/// (Ui cache), and quantity edits update the row in place.
///
/// Persistence (root cause of "quantity edits / 一键添加 don't stick"):
/// <c>SaveFile.Inventory</c> is <c>=> new PlayerBag…(this)</c> in every
/// generation — EACH access parses a brand-new bag from the save bytes,
/// and pouch/item edits only reach the save when that SAME instance is
/// written back via <c>bag.CopyTo(sav)</c>. The old code mutated items
/// from one instance, then Persist() evaluated <c>Bag</c> again and
/// copied a fresh, unmutated instance over the save — a no-op that
/// silently discarded every edit (visible as soon as MainPage rebuilt
/// BagView on the next tab switch). Fix: cache ONE bag instance per
/// loaded save, mutate + CopyTo that instance immediately on every
/// edit, and re-read a fresh bag from the save whenever the tab is
/// shown again (Loaded) or after bulk operations, so the list always
/// shows exactly what is in the save.
/// </summary>
public sealed class BagView : ContentView
{
	private const int PageSize = 40;
	/// <summary>一键添加所有道具 target quantity (clamped per pouch/item max).</summary>
	private const int AddAllQuantity = 995;

	private readonly Page _page;
	private readonly VerticalStackLayout _list = new() { Spacing = 8 };
	private readonly HorizontalStackLayout _pouchChips = new() { Spacing = 8, Padding = new Thickness(0, 4) };
	private readonly Entry _search;
	private readonly Button _addAllButton;
	private readonly Button _deleteAllButton;
	private InventoryType _pouch = InventoryType.Items;
	private bool _showDonuts;
	private int _donutIndex;
	private int _donutFilter; // 0 all, 1 occupied, 2 empty
	private int _donutShown = 30;
	private bool _initialized;
	private List<int> _filteredSlots = [];
	private int _shownCount;
	private View? _footer;
	private CancellationTokenSource? _searchCts;
	// The one bag instance whose edits Persist() writes back (see above).
	private PlayerBag? _bag;
	private SaveFile? _bagSave;
	private bool _suppressSearch;
	// True while RefreshList clears rows: the resulting Entry.Unfocused
	// must not commit a half-typed value from a row being torn down.
	private bool _suppressEntryCommit;
	// Commit delegate of the quantity entry currently being edited, so
	// leaving the tab (Unloaded) flushes it even if Unfocused never fires.
	private Action? _pendingFlush;

	private static readonly Dictionary<InventoryType, string> PouchNames = new()
	{
		[InventoryType.Items] = "道具",
		[InventoryType.Balls] = "精灵球",
		[InventoryType.Medicine] = "药品",
		[InventoryType.Berries] = "树果",
		[InventoryType.KeyItems] = "重要道具",
		[InventoryType.TMHMs] = "招式学习器",
		[InventoryType.BattleItems] = "战斗道具",
		[InventoryType.MailItems] = "邮件",
		[InventoryType.PCItems] = "电脑道具",
		[InventoryType.FreeSpace] = "自由空间",
		[InventoryType.ZCrystals] = "Z纯晶",
		[InventoryType.Candy] = "糖果",
		[InventoryType.Treasure] = "贵重道具",
		[InventoryType.Ingredients] = "食材",
		[InventoryType.MegaStones] = "超级石",
	};

	public BagView(Page page)
	{
		_page = page;
		_search = Ui.Entry("", "搜索道具");
		_search.TextChanged += (_, _) =>
		{
			if (!_suppressSearch)
				DebouncedSearch();
		};

		var layout = Ui.PageLayout();
		var header = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
		};
		header.Add(Ui.Label("背包", 26, bold: true), 0, 0);
		var add = Ui.Button("添加道具", primary: true, small: true);
		add.Clicked += async (_, _) => await AddItemAsync();
		header.Add(add, 1, 0);
		layout.Add(header);

		var bulkButtons = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
			},
			ColumnSpacing = 8,
		};
		_addAllButton = Ui.Button("一键添加所有道具", small: true);
		_addAllButton.Clicked += async (_, _) => await AddAllItemsAsync();
		bulkButtons.Add(_addAllButton, 0, 0);
		_deleteAllButton = Ui.Button("一键删除道具", small: true);
		_deleteAllButton.Clicked += async (_, _) => await DeleteAllItemsAsync();
		bulkButtons.Add(_deleteAllButton, 1, 0);
		layout.Add(bulkButtons);

		layout.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = _pouchChips });
		layout.Add(_search);
		_list.Add(Ui.Label("加载中…", 14, color: Ui.Sub));
		layout.Add(_list);
		layout.Add(Ui.Label("点数量可直接输入（超上限自动钳制）· 双击删除单个道具", 13, color: Ui.Sub));
		Content = new ScrollView { Content = layout };

		// Defer pouch parsing + row building until the tab is on screen,
		// so switching to 背包 paints the header immediately. Loaded
		// fires again when a cached view returns to the tree, and then
		// the list is rebuilt from the save (see RefreshFromSave).
		Loaded += (_, _) => RefreshFromSave();
		// Leaving the tab with a half-typed quantity: commit it now,
		// Unfocused is not guaranteed to fire on view removal.
		Unloaded += (_, _) => FlushPendingEdit();
	}

	/// <summary>
	/// The cached bag for the currently loaded save. NEVER re-evaluate
	/// <c>sav.Inventory</c> for edits: each access is a new instance
	/// parsed from the save bytes (see class summary).
	/// </summary>
	private PlayerBag Bag
	{
		get
		{
			var sav = SaveSession.EnsureLoaded();
			if (_bag is null || !ReferenceEquals(_bagSave, sav))
			{
				_bag = sav.Inventory;
				_bagSave = sav;
			}
			return _bag;
		}
	}

	private bool IsZA => SaveSession.Save is SAV9ZA;

	/// <summary>Drop the cached bag so the next read re-parses the save.</summary>
	private void InvalidateBag()
	{
		_bag = null;
		_bagSave = null;
	}

	private void EnsureInitialized()
	{
		if (_initialized)
			return;
		_initialized = true;
		RefreshPouches();
		RefreshList();
	}

	/// <summary>
	/// Tab shown (first time or returning): flush any pending quantity
	/// edit, then rebuild pouches + list from a fresh read of the save,
	/// so what is displayed is exactly what will be exported.
	/// </summary>
	private void RefreshFromSave()
	{
		FlushPendingEdit();
		InvalidateBag();
		_initialized = true;
		RefreshPouches();
		RefreshList();
	}

	private void FlushPendingEdit()
	{
		var flush = _pendingFlush;
		_pendingFlush = null;
		flush?.Invoke();
	}

	private void ClearSearch()
	{
		if (string.IsNullOrEmpty(_search.Text))
			return;
		_suppressSearch = true;
		_search.Text = "";
		_suppressSearch = false;
	}

	private void DebouncedSearch()
	{
		_searchCts?.Cancel();
		var cts = _searchCts = new CancellationTokenSource();
		_ = Task.Run(async () =>
		{
			try
			{
				await Task.Delay(250, cts.Token);
				MainThread.BeginInvokeOnMainThread(() =>
				{
					if (!cts.IsCancellationRequested)
						RefreshList();
				});
			}
			catch (TaskCanceledException) { }
		});
	}

	private void RefreshPouches()
	{
		_pouchChips.Children.Clear();
		IReadOnlyList<InventoryPouch> pouches;
		try { pouches = Bag.Pouches; }
		catch { pouches = []; } // e.g. PLA blank template inventory throws
		if (pouches.Count > 0 && pouches.All(p => p.Type != _pouch))
			_pouch = pouches[0].Type;
		foreach (var pouch in pouches)
		{
			var type = pouch.Type;
			var chip = Ui.Chip(PouchNames.GetValueOrDefault(type, type.ToString()),
				!_showDonuts && type == _pouch);
			chip.Clicked += (_, _) =>
			{
				_showDonuts = false;
				_pouch = type;
				RefreshPouches();
				RefreshList();
			};
			_pouchChips.Add(chip);
		}
		// 甜甜圈： Z-A only, auto-shown (no version selector).
		if (IsZA)
		{
			var donutChip = Ui.Chip("甜甜圈", _showDonuts);
			donutChip.Clicked += (_, _) =>
			{
				_showDonuts = true;
				RefreshPouches();
				RefreshList();
			};
			_pouchChips.Add(donutChip);
		}
	}

	/// <summary>
	/// Write the cached (mutated) bag instance back into the save,
	/// immediately. Throws on failure so callers can revert/alert
	/// instead of showing an edit that never reached the save.
	/// </summary>
	private void Persist()
	{
		if (_bag is null)
			return;
		var sav = SaveSession.EnsureLoaded();
		if (!ReferenceEquals(_bagSave, sav))
			throw new InvalidOperationException("存档已切换，背包数据已过期，请重新打开背包页。");
		_bag.CopyTo(sav);
		SaveSession.Edited = true;
	}

	private void RefreshList()
	{
		_search.IsVisible = !_showDonuts;
		// Tearing rows down unfocuses quantity entries; their Unfocused
		// handlers must not commit into rows that are going away.
		_suppressEntryCommit = true;
		_pendingFlush = null;
		try { _list.Children.Clear(); }
		finally { _suppressEntryCommit = false; }
		_footer = null;
		if (_showDonuts && SaveSession.Save is SAV9ZA za)
		{
			BuildDonutSection(za);
			return;
		}

		InventoryPouch pouch;
		try { pouch = Bag.GetPouch(_pouch); }
		catch
		{
			_list.Add(Ui.Label("这个版本/模板没有可编辑的背包数据。", 14, color: Ui.Sub));
			return;
		}

		var query = (_search.Text ?? "").Trim();
		_filteredSlots = [];
		for (int i = 0; i < pouch.Items.Length; i++)
		{
			var item = pouch.Items[i];
			if (item.Index == 0 || item.Count <= 0)
				continue;
			if (query.Length > 0
				&& !Names.Item(item.Index).Contains(query, StringComparison.OrdinalIgnoreCase))
				continue;
			_filteredSlots.Add(i);
		}

		if (_filteredSlots.Count == 0)
		{
			_list.Add(Ui.Label(query.Length > 0
				? "没有匹配的道具。"
				: "这个口袋是空的，点「添加道具」或「一键添加所有道具」添加。", 14, color: Ui.Sub));
			return;
		}

		_list.Add(Ui.Label(query.Length > 0
			? $"匹配 {_filteredSlots.Count} 种道具"
			: $"本口袋共 {_filteredSlots.Count} 种道具", 13, color: Ui.Sub));
		_shownCount = 0;
		AppendRows(pouch);
	}

	/// <summary>Render the next batch of rows; footer offers 加载更多.</summary>
	private void AppendRows(InventoryPouch pouch)
	{
		if (_footer is not null)
		{
			_list.Children.Remove(_footer);
			_footer = null;
		}
		int target = Math.Min(_shownCount + PageSize, _filteredSlots.Count);
		for (int i = _shownCount; i < target; i++)
			_list.Add(ItemRow(pouch, _filteredSlots[i]));
		_shownCount = target;

		if (_shownCount < _filteredSlots.Count)
		{
			var more = Ui.Button($"加载更多（已显示 {_shownCount} / {_filteredSlots.Count}）", small: true);
			more.Clicked += (_, _) => AppendRows(pouch);
			_footer = more;
			_list.Add(more);
		}
	}

	private Border ItemRow(InventoryPouch pouch, int slotIndex)
	{
		var item = pouch.Items[slotIndex];
		var row = new HorizontalStackLayout { Spacing = 12 };
		row.Add(Ui.ItemSprite(item.Index, 40));
		var name = Ui.Label(Names.Item(item.Index), 16);
		name.VerticalTextAlignment = TextAlignment.Center;
		row.Add(name);
		row.Add(new BoxView { WidthRequest = 1, Color = Colors.Transparent, HorizontalOptions = LayoutOptions.FillAndExpand });

		var minus = Ui.Button("−", small: true);
		var countEntry = Ui.Entry(item.Count.ToString(), "", Keyboard.Numeric);
		countEntry.WidthRequest = 76;
		countEntry.HorizontalTextAlignment = TextAlignment.Center;
		var plus = Ui.Button("＋", small: true);

		Border? card = null;
		bool applying = false;
		// The bag instance this row's item belongs to. If the cache was
		// invalidated (bulk op / tab re-shown) this row is stale and
		// must not write into the superseded instance.
		var bag = _bag;

		// In-place update only. Rebuilding the list here used to freeze
		// the page: clearing children unfocuses the entry, whose
		// Unfocused handler re-entered this code recursively. The edit
		// is written through to the save immediately (Persist copies
		// the SAME bag instance back), and the entry text is always
		// rewritten to the clamped, stored value.
		void SetCount(int count)
		{
			if (applying || bag is null || !ReferenceEquals(bag, _bag))
				return;
			applying = true;
			int oldIndex = item.Index;
			int oldCount = item.Count;
			try
			{
				int max;
				try { max = Math.Max(bag.GetMaxCount(pouch.Type, item.Index), 0); }
				catch { max = Math.Max(pouch.MaxCount, 0); }
				count = Math.Clamp(count, 0, max);
				if (count == 0)
				{
					item.Clear();
					Persist();
					if (card is not null)
						_list.Children.Remove(card);
					return;
				}
				item.Count = count;
				Persist();
				// Clamp display refresh: typing 50000 shows the stored
				// max (e.g. 999 / 1), never the raw typed text.
				countEntry.Text = item.Count.ToString();
			}
			catch (Exception ex)
			{
				// Write-back failed: revert item + display so the UI
				// never shows an edit that is not in the save.
				item.Index = oldIndex;
				item.Count = oldCount;
				try { countEntry.Text = oldCount.ToString(); } catch { }
				_ = _page.DisplayAlert("数量保存失败", ex.Message, "好");
			}
			finally
			{
				applying = false;
			}
		}

		// Commit whatever is typed in the entry (Completed / Unfocused /
		// tab-leaving flush). long.TryParse so huge input clamps to the
		// pouch max instead of failing to parse and silently reverting.
		Action? commitEntry = null;
		commitEntry = () =>
		{
			try
			{
				if (long.TryParse((countEntry.Text ?? "").Trim(), out var v))
					SetCount((int)Math.Clamp(v, 0, int.MaxValue));
				else if (item.Index != 0)
					countEntry.Text = item.Count.ToString();
			}
			finally
			{
				if (ReferenceEquals(_pendingFlush, commitEntry))
					_pendingFlush = null;
			}
		};

		minus.Clicked += (_, _) => { Ui.Haptic(); SetCount(item.Count - 1); };
		plus.Clicked += (_, _) => { Ui.Haptic(); SetCount(item.Count + 1); };
		countEntry.Focused += (_, _) => _pendingFlush = commitEntry;
		countEntry.TextChanged += (_, _) =>
		{
			if (!applying && countEntry.IsFocused)
				_pendingFlush = commitEntry;
		};
		countEntry.Completed += (_, _) => commitEntry?.Invoke();
		countEntry.Unfocused += (_, _) =>
		{
			if (!applying && !_suppressEntryCommit)
				commitEntry?.Invoke();
		};

		row.Add(minus);
		row.Add(countEntry);
		row.Add(plus);

		card = Ui.CardView(row, 10);
		var doubleTap = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
		doubleTap.Tapped += async (_, _) =>
		{
			bool delete = await _page.DisplayAlert("删除道具", $"删除 {Names.Item(item.Index)} ×{item.Count}？", "删除", "取消");
			if (delete)
				SetCount(0);
		};
		card.GestureRecognizers.Add(doubleTap);
		return card;
	}

	private async Task AddItemAsync()
	{
		EnsureInitialized();
		if (_showDonuts)
		{
			_showDonuts = false;
			RefreshPouches();
			RefreshList();
		}
		InventoryPouch pouch;
		try { pouch = Bag.GetPouch(_pouch); }
		catch { return; }

		var legalIds = Bag.Info.GetItems(_pouch).ToArray();
		var items = legalIds
			.Where(id => id > 0 && id < Names.Zh.itemlist.Length && !string.IsNullOrEmpty(Names.Zh.itemlist[id]))
			.Select(id => new PickerItem(id, Names.Item(id), $"#{id}", ItemId: id))
			.ToList();
		if (items.Count == 0)
		{
			await _page.DisplayAlert("无可添加道具", "这个口袋没有可添加的道具。", "好");
			return;
		}

		await _page.Navigation.PushAsync(new PickerPage("添加道具", items, async picked =>
		{
			try
			{
				// Merge into existing slot if present, else first empty slot.
				// pouch belongs to the cached bag; Persist writes that
				// same instance back (a fresh sav.Inventory would not).
				var existing = pouch.Items.FirstOrDefault(it => it.Index == picked.Id && it.Count > 0);
				if (existing is not null)
				{
					int max;
					try { max = Math.Max(Bag.GetMaxCount(pouch.Type, picked.Id), 1); }
					catch { max = Math.Max(pouch.MaxCount, 1); }
					existing.Count = Math.Min(existing.Count + 1, max);
				}
				else
				{
					var empty = pouch.Items.FirstOrDefault(it => it.Index == 0 || it.Count <= 0);
					if (empty is null)
					{
						await _page.DisplayAlert("口袋已满", "没有空位了。", "好");
						return;
					}
					empty.Index = picked.Id;
					empty.SetNewDetails(1);
				}
				Persist();
			}
			catch (Exception ex)
			{
				await _page.DisplayAlert("添加失败", ex.Message, "好");
			}
			// Re-read from the save so the list shows what is actually
			// stored (CopyTo may clean illegal slots in some gens), and
			// clear any search filter that would hide the added item.
			// Current pouch selection is kept.
			ClearSearch();
			InvalidateBag();
			RefreshPouches();
			RefreshList();
		}));
	}

	private async Task AddAllItemsAsync()
	{
		EnsureInitialized();
		Ui.Haptic();
		bool go = await _page.DisplayAlert("一键添加所有道具",
			$"将所有口袋填入该口袋可合法持有的全部道具，数量 {AddAllQuantity}（上限不足 {AddAllQuantity} 的按上限，如重要道具/招式学习器/超级石为 1）。口袋装不下时只填能装下的部分。继续吗？",
			"添加", "取消");
		if (!go)
			return;

		_addAllButton.IsEnabled = false;
		_deleteAllButton.IsEnabled = false;
		_addAllButton.Text = "添加中…";
		_list.IsEnabled = false;
		try
		{
			FlushPendingEdit();
			// Mutate the cached instance and Persist() that same
			// instance. (Old bug: Persist copied a FRESH sav.Inventory
			// over the save, discarding everything added here.)
			var bag = Bag;
			var (pouches, _, errors) = await Task.Run(() =>
			{
				// Names.AddAllItems fills via GiveAllItems(bag) at each
				// item's max count; normalize afterwards to exactly
				// min(995, GetMaxCount) per item.
				var result = Names.AddAllItems(bag);
				foreach (var pouch in bag.Pouches)
				{
					if (pouch.Type is InventoryType.None or InventoryType.FreeSpace)
						continue;
					foreach (var item in pouch.Items)
					{
						if (item.Index == 0 || item.Count <= 0)
							continue;
						int max;
						try { max = bag.GetMaxCount(pouch.Type, item.Index); }
						catch { continue; }
						int target = Math.Min(AddAllQuantity, max);
						if (target <= 0)
							item.Clear(); // e.g. Z-A Cherished Ring: max 0, never held
						else
							item.Count = target;
					}
				}
				return result;
			});
			Persist();

			// Show the result: leave the donut section, clear any
			// search filter that would hide items, keep the current
			// pouch selected, and rebuild from a fresh read of the
			// save so the list (and the count below) is the truth.
			_showDonuts = false;
			ClearSearch();
			InvalidateBag();
			RefreshPouches();
			RefreshList();
			int total = 0;
			try { total = Bag.Pouches.Sum(p => p.Count); } catch { }
			await _page.DisplayAlert("一键添加所有道具",
				$"完成：{pouches} 个口袋共 {total} 种道具，数量 {AddAllQuantity}（上限不足的按上限）。{(errors > 0 ? $"（{errors} 个口袋处理失败，已跳过）" : "")}",
				"好");
		}
		catch (Exception ex)
		{
			await _page.DisplayAlert("添加失败", ex.Message, "好");
		}
		finally
		{
			_addAllButton.IsEnabled = true;
			_deleteAllButton.IsEnabled = true;
			_addAllButton.Text = "一键添加所有道具";
			_list.IsEnabled = true;
		}
	}

	private async Task DeleteAllItemsAsync()
	{
		EnsureInitialized();
		Ui.Haptic();
		bool go = await _page.DisplayAlert("一键删除道具",
			"删除背包所有口袋的全部道具（包括重要道具、招式学习器、超级石；不含甜甜圈）。此操作无法撤销，继续吗？",
			"全部删除", "取消");
		if (!go)
			return;

		_addAllButton.IsEnabled = false;
		_deleteAllButton.IsEnabled = false;
		_deleteAllButton.Text = "删除中…";
		_list.IsEnabled = false;
		try
		{
			FlushPendingEdit();
			var bag = Bag;
			int removed = 0, errors = 0;
			foreach (var pouch in bag.Pouches)
			{
				if (pouch.Type is InventoryType.None or InventoryType.FreeSpace)
					continue;
				try
				{
					removed += pouch.Count;
					pouch.RemoveAll();
				}
				catch { errors++; }
			}
			Persist();

			_showDonuts = false;
			ClearSearch();
			InvalidateBag();
			RefreshPouches();
			RefreshList();
			await _page.DisplayAlert("一键删除道具",
				$"完成：已删除 {removed} 种道具。{(errors > 0 ? $"（{errors} 个口袋处理失败，已跳过）" : "")}",
				"好");
		}
		catch (Exception ex)
		{
			await _page.DisplayAlert("删除失败", ex.Message, "好");
		}
		finally
		{
			_addAllButton.IsEnabled = true;
			_deleteAllButton.IsEnabled = true;
			_deleteAllButton.Text = "一键删除道具";
			_list.IsEnabled = true;
		}
	}

	// ---- Z-A 甜甜圈 (moved from 体貌； save-level, Z-A only) ----

	private void BuildDonutSection(SAV9ZA za)
	{
		try
		{
			BuildDonutSectionCore(za);
		}
		catch (Exception ex)
		{
			_list.Add(Ui.Label($"甜甜圈数据无法读取：{ex.Message}", 14, color: Ui.Sub));
		}
	}

	private void BuildDonutSectionCore(SAV9ZA za)
	{
		int donutCount = 0;
		for (int i = 0; i < DonutPocket9a.MaxCount; i++)
		{
			if (Names.DonutIsOccupied(za.Donuts.GetDonut(i)))
				donutCount++;
		}
		_list.Add(Ui.Label("Z-A 甜甜圈编辑器（存档级，立即生效）", 18, bold: true));
		_list.Add(Ui.Row("甜甜圈数量", Ui.Label($"{donutCount} / {DonutPocket9a.MaxCount}", 15)));

		async Task ConfirmDonuts(string title, string message, Action action)
		{
			Ui.Haptic();
			if (!await _page.DisplayAlert(title, message, "确定", "取消"))
				return;
			try
			{
				action();
				SaveSession.Edited = true;
				RefreshList();
			}
			catch (Exception ex)
			{
				await _page.DisplayAlert("操作失败", ex.Message, "好");
			}
		}

		// ---- 批量操作 ----
		var batch1 = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
			},
			ColumnSpacing = 8,
		};
		var shinyDonuts = Ui.Button("填满闪光甜甜圈", small: true);
		shinyDonuts.Clicked += async (_, _) => await ConfirmDonuts("填满闪光甜甜圈",
			"将甜甜圈口袋全部填为闪光模板（覆盖现有甜甜圈）。",
			() => za.Donuts.SetAllAsShinyTemplate());
		var randomDonuts = Ui.Button("随机 Lv3 甜甜圈", small: true);
		randomDonuts.Clicked += async (_, _) => await ConfirmDonuts("随机 Lv3 甜甜圈",
			"将甜甜圈口袋全部填为随机 Lv3 口味（覆盖现有甜甜圈）。",
			() => za.Donuts.SetAllRandomLv3());
		var clearDonuts = Ui.Button("清空全部", small: true);
		clearDonuts.Clicked += async (_, _) => await ConfirmDonuts("清空全部甜甜圈",
			"清空全部甜甜圈。",
			() =>
			{
				for (int i = 0; i < DonutPocket9a.MaxCount; i++)
					za.Donuts.GetDonut(i).Clear();
			});
		batch1.Add(shinyDonuts, 0, 0);
		batch1.Add(randomDonuts, 1, 0);
		batch1.Add(clearDonuts, 2, 0);
		_list.Add(batch1);

		var batch2 = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
			},
			ColumnSpacing = 8,
		};
		var compress = Ui.Button("整理（去除空位）", small: true);
		compress.Clicked += async (_, _) => await ConfirmDonuts("整理甜甜圈",
			"把已有甜甜圈移到前面，空位排到最后。",
			() =>
			{
				// Own compress: DonutPocket9a.Compress keys off
				// Donut9a.IsEmpty, whose definition is inverted in
				// this Core version, so it would drop occupied slots.
				var kept = new List<byte[]>();
				for (int i = 0; i < DonutPocket9a.MaxCount; i++)
				{
					var d = za.Donuts.GetDonut(i);
					if (Names.DonutIsOccupied(d))
						kept.Add(Names.DonutToBytes(d));
				}
				for (int i = 0; i < DonutPocket9a.MaxCount; i++)
				{
					var d = za.Donuts.GetDonut(i);
					if (i < kept.Count)
						kept[i].CopyTo(d.Data);
					else
						d.Clear();
				}
				_donutIndex = 0;
			});
		var exportAll = Ui.Button("导出全部", small: true);
		exportAll.Clicked += async (_, _) => await ExportDonutsAsync(za, all: true);
		var importDonuts = Ui.Button("导入甜甜圈", small: true);
		importDonuts.Clicked += async (_, _) => await ImportDonutsAsync(za);
		batch2.Add(compress, 0, 0);
		batch2.Add(exportAll, 1, 0);
		batch2.Add(importDonuts, 2, 0);
		_list.Add(batch2);

		// ---- 列表（全部/已有/空位，分页）----
		var filterRow = new HorizontalStackLayout { Spacing = 8 };
		string[] filterNames = ["全部", "已有", "空位"];
		for (int f = 0; f < 3; f++)
		{
			int capturedFilter = f;
			var chip = Ui.Chip(filterNames[f], _donutFilter == f);
			chip.Clicked += (_, _) =>
			{
				_donutFilter = capturedFilter;
				_donutShown = 30;
				RefreshList();
			};
			filterRow.Add(chip);
		}
		_list.Add(filterRow);

		var indices = new List<int>();
		for (int i = 0; i < DonutPocket9a.MaxCount; i++)
		{
			bool occupied = Names.DonutIsOccupied(za.Donuts.GetDonut(i));
			if (_donutFilter == 1 && !occupied)
				continue;
			if (_donutFilter == 2 && occupied)
				continue;
			indices.Add(i);
		}
		foreach (int i in indices.Take(_donutShown))
		{
			int captured = i;
			var d = za.Donuts.GetDonut(i);
			var texts = new VerticalStackLayout { Spacing = 1 };
			texts.Add(Ui.Label($"{(i == _donutIndex ? "✓ " : "")}第 {i + 1} 个", 15, bold: i == _donutIndex));
			var sub = Ui.Label(Names.DonutSummary(d), 12, color: Ui.Sub);
			sub.LineBreakMode = LineBreakMode.WordWrap;
			texts.Add(sub);
			var card = Ui.CardView(texts, 10);
			var tap = new TapGestureRecognizer();
			tap.Tapped += (_, _) =>
			{
				_donutIndex = captured;
				Ui.Haptic();
				RefreshList();
			};
			card.GestureRecognizers.Add(tap);
			_list.Add(card);
		}
		if (indices.Count > _donutShown)
		{
			var more = Ui.Button($"加载更多（已显示 {_donutShown} / {indices.Count}）", small: true);
			more.Clicked += (_, _) =>
			{
				_donutShown += 30;
				RefreshList();
			};
			_list.Add(more);
		}

		// ---- 当前甜甜圈编辑（桌面版式：雷达 + 星级/饱腹/提升 + 口味 + 树果）----
		_donutIndex = Math.Clamp(_donutIndex, 0, DonutPocket9a.MaxCount - 1);
		var donut = za.Donuts.GetDonut(_donutIndex);
		_list.Add(Ui.Label($"定做甜甜圈 · 第 {_donutIndex + 1} 个", 16, bold: true));
		var summaryLabel = Ui.Label(Names.DonutIsOccupied(donut)
			? Names.DonutSummary(donut)
			: "空位：选择口味/树果后即定做写入。", 13, color: Ui.Sub);
		summaryLabel.LineBreakMode = LineBreakMode.WordWrap;
		_list.Add(summaryLabel);

		// 五味雷达图
		var profile = Names.DonutFlavorProfile(donut);
		_list.Add(Ui.CardView(new GraphicsView
		{
			Drawable = new DonutRadarDrawable(profile),
			HeightRequest = 250,
		}, 8));
		_list.Add(Ui.Label(
			string.Join(" · ", Names.DonutTasteNames.Select((n, i) => $"{n} {profile[i]}")),
			13, color: Ui.Sub));

		ulong[] CurrentFlavors() => [donut.Flavor0, donut.Flavor1, donut.Flavor2];
		ushort[] CurrentBerries() =>
			[donut.Berry1, donut.Berry2, donut.Berry3, donut.Berry4,
			 donut.Berry5, donut.Berry6, donut.Berry7, donut.Berry8];

		void Apply(ulong[] flavors, ushort[] berries, ushort berryName, ushort spriteIndex)
		{
			try
			{
				// 名称树果必须是 8 颗树果之一，否则游戏显示异常。
				if (berryName == 0 || !berries.Contains(berryName))
					berryName = berries.FirstOrDefault(b => b != 0);
				var target = za.Donuts.GetDonut(_donutIndex);
				Names.ApplyCustomDonut(target, flavors, berries, berryName, spriteIndex);
				SaveSession.Edited = true;
				Ui.Haptic();
				RefreshList();
			}
			catch (Exception ex)
			{
				_ = _page.DisplayAlert("定做失败", ex.Message, "好");
			}
		}

		// 星级 / 饱腹（千卡）/ 等级提升：默认按树果重算，也可手动覆盖。
		_list.Add(Ui.ValueRow("星级", $"{donut.Stars} 星", async () =>
		{
			var items = Enumerable.Range(0, 6)
				.Select(i => new PickerItem(i, $"{i} 星")).ToList();
			await _page.Navigation.PushAsync(new PickerPage("选择星级", items, picked =>
			{
				var target = za.Donuts.GetDonut(_donutIndex);
				target.Stars = (byte)picked.Id;
				EnsureDonutTimestamp(target);
				SaveSession.Edited = true;
				RefreshList();
				return Task.CompletedTask;
			}));
		}));
		_list.Add(DonutNumberRow("饱腹（千卡）", donut.Calories, 0, 9999, v =>
		{
			var target = za.Donuts.GetDonut(_donutIndex);
			target.Calories = (ushort)v;
			EnsureDonutTimestamp(target);
			SaveSession.Edited = true;
		}));
		_list.Add(DonutNumberRow("等级提升", donut.LevelBoost, 0, 255, v =>
		{
			var target = za.Donuts.GetDonut(_donutIndex);
			target.LevelBoost = (byte)v;
			EnsureDonutTimestamp(target);
			SaveSession.Edited = true;
		}));

		for (int slot = 0; slot < 3; slot++)
		{
			int captured = slot;
			ulong hash = CurrentFlavors()[slot];
			_list.Add(Ui.ValueRow($"口味 {slot + 1}",
				Names.DonutFlavorName(Names.DonutFlavorIndex(hash)), async () =>
			{
				var items = new List<PickerItem> { new(-1, "（无）") };
				for (int i = 0; i < DonutInfo.Flavors.Count; i++)
					items.Add(new PickerItem(i, Names.DonutFlavorName(i), DonutInfo.Flavors[i].Name));
				await _page.Navigation.PushAsync(new PickerPage($"选择口味 {captured + 1}", items, picked =>
				{
					var flavors = CurrentFlavors();
					flavors[captured] = picked.Id < 0 ? 0 : DonutInfo.Flavors[picked.Id].Hash;
					Apply(flavors, CurrentBerries(), donut.BerryName, donut.Donut);
					return Task.CompletedTask;
				}));
			}));
		}

		List<PickerItem> BerryItems()
		{
			var items = new List<PickerItem> { new(0, "（无）") };
			foreach (var berry in DonutInfo.Berries)
			{
				if (items.All(i => i.Id != berry.Item))
					items.Add(new PickerItem(berry.Item, Names.Item(berry.Item),
						$"辣{berry.Spicy} 涩{berry.Fresh} 甜{berry.Sweet} 苦{berry.Bitter} 酸{berry.Sour} · +{berry.Boost}级 · {berry.Calories}千卡",
						ItemId: berry.Item));
			}
			return items;
		}

		_list.Add(Ui.ValueRow("名称树果", Names.Item(donut.BerryName), async () =>
			await _page.Navigation.PushAsync(new PickerPage("选择名称树果", BerryItems(), picked =>
			{
				Apply(CurrentFlavors(), CurrentBerries(), (ushort)picked.Id, donut.Donut);
				return Task.CompletedTask;
			})),
			leading: donut.BerryName > 0 ? Ui.ItemSprite(donut.BerryName, 32) : null));

		for (int slot = 0; slot < 8; slot++)
		{
			int captured = slot;
			ushort berry = CurrentBerries()[slot];
			_list.Add(Ui.ValueRow($"树果 {slot + 1}", Names.Item(berry), async () =>
				await _page.Navigation.PushAsync(new PickerPage($"选择树果 {captured + 1}", BerryItems(), picked =>
				{
					var berries = CurrentBerries();
					berries[captured] = (ushort)picked.Id;
					// 样式跟随第一颗树果的甜甜圈图（桌面版行为），名称树果同理。
					ushort sprite = donut.Donut;
					ushort nameBerry = donut.BerryName;
					if (captured == 0 && picked.Id > 0
						&& DonutInfo.TryGetBerry((ushort)picked.Id, out var detail))
					{
						sprite = detail.Donut;
						nameBerry = (ushort)picked.Id;
					}
					Apply(CurrentFlavors(), berries, nameBerry, sprite);
					return Task.CompletedTask;
				})),
				leading: berry > 0 ? Ui.ItemSprite(berry, 32) : null));
		}

		var donutNames = Names.Zh.donutName;
		if (donutNames.Length > 0)
		{
			_list.Add(Ui.ValueRow("甜甜圈样式",
				donut.Donut < donutNames.Length && !string.IsNullOrEmpty(donutNames[donut.Donut])
					? donutNames[donut.Donut] : $"样式 #{donut.Donut}", async () =>
			{
				var items = Enumerable.Range(0, donutNames.Length)
					.Select(i => new PickerItem(i,
						string.IsNullOrEmpty(donutNames[i]) ? $"样式 #{i}" : donutNames[i], $"#{i}"))
					.ToList();
				await _page.Navigation.PushAsync(new PickerPage("选择甜甜圈样式", items, picked =>
				{
					Apply(CurrentFlavors(), CurrentBerries(), donut.BerryName, (ushort)picked.Id);
					return Task.CompletedTask;
				}));
			}));
		}

		// ---- 当前甜甜圈操作 ----
		var actions = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
			},
			ColumnSpacing = 8,
			RowDefinitions =
			{
				new RowDefinition(GridLength.Auto),
				new RowDefinition(GridLength.Auto),
			},
			RowSpacing = 8,
		};
		var cloneAll = Ui.Button("复制到全部", small: true);
		cloneAll.Clicked += async (_, _) => await ConfirmDonuts("复制到全部",
			$"把第 {_donutIndex + 1} 个甜甜圈复制到全部 {DonutPocket9a.MaxCount} 个位置（覆盖）。",
			() => Names.CloneDonutToRange(za, _donutIndex, 0, DonutPocket9a.MaxCount));
		actions.Add(cloneAll, 0, 0);
		var cloneRange = Ui.Button("批量复制…", small: true);
		cloneRange.Clicked += async (_, _) =>
		{
			var starts = Enumerable.Range(0, DonutPocket9a.MaxCount)
				.Select(i => new PickerItem(i, $"从第 {i + 1} 个开始")).ToList();
			await _page.Navigation.PushAsync(new PickerPage("批量复制 · 起始位置", starts, async startPick =>
			{
				var ends = Enumerable.Range(startPick.Id, DonutPocket9a.MaxCount - startPick.Id)
					.Select(i => new PickerItem(i, $"到第 {i + 1} 个为止")).ToList();
				await _page.Navigation.PushAsync(new PickerPage("批量复制 · 结束位置", ends, async endPick =>
				{
					await ConfirmDonuts("批量复制",
						$"把第 {_donutIndex + 1} 个复制到第 {startPick.Id + 1}–{endPick.Id + 1} 个（覆盖）。",
						() => Names.CloneDonutToRange(za, _donutIndex, startPick.Id, endPick.Id + 1));
				}, "搜索编号"));
			}, "搜索编号"));
		};
		actions.Add(cloneRange, 1, 0);
		var resetOne = Ui.Button("重置当前", small: true);
		resetOne.Clicked += async (_, _) => await ConfirmDonuts("重置当前甜甜圈",
			$"清空第 {_donutIndex + 1} 个甜甜圈。",
			() => za.Donuts.GetDonut(_donutIndex).Clear());
		actions.Add(resetOne, 2, 0);
		var exportOne = Ui.Button("导出当前", small: true);
		exportOne.Clicked += async (_, _) => await ExportDonutsAsync(za, all: false);
		actions.Add(exportOne, 0, 1);
		var recalc = Ui.Button("按树果重算", small: true);
		recalc.Clicked += (_, _) =>
		{
			var target = za.Donuts.GetDonut(_donutIndex);
			target.RecalculateDonutStats();
			EnsureDonutTimestamp(target);
			SaveSession.Edited = true;
			RefreshList();
		};
		actions.Add(recalc, 1, 1);
		_list.Add(actions);

		var note = Ui.Label("定做修改立即写入存档（星级/饱腹/等级提升默认按树果重算，也可手动覆盖），导出存档后生效。导入支持单个 .donut（72 字节）或全部导出文件。", 12, color: Ui.Sub);
		note.LineBreakMode = LineBreakMode.WordWrap;
		_list.Add(note);
	}

	private static void EnsureDonutTimestamp(Donut9a donut)
	{
		if (donut.MillisecondsSince1970 != 0)
			return;
		var now = DateTime.Now;
		donut.MillisecondsSince1970 = (ulong)(now - Donut9a.Epoch).TotalMilliseconds;
		try { donut.DateTime1900.Timestamp = now; } catch { }
	}

	private Border DonutNumberRow(string label, int value, int min, int max, Action<int> set)
	{
		var entry = Ui.Entry(value.ToString(), label, Keyboard.Numeric);
		entry.WidthRequest = 110;
		entry.HorizontalTextAlignment = TextAlignment.End;
		void Commit()
		{
			if (long.TryParse((entry.Text ?? "").Trim(), out var v))
			{
				int clamped = (int)Math.Clamp(v, min, max);
				set(clamped);
				entry.Text = clamped.ToString();
			}
			else
			{
				entry.Text = value.ToString();
			}
		}
		entry.Completed += (_, _) => Commit();
		entry.Unfocused += (_, _) => Commit();
		return Ui.Row(label, entry);
	}

	private async Task ExportDonutsAsync(SAV9ZA za, bool all)
	{
		try
		{
			byte[] bytes;
			string name;
			if (all)
			{
				using var ms = new MemoryStream();
				for (int i = 0; i < DonutPocket9a.MaxCount; i++)
					ms.Write(Names.DonutToBytes(za.Donuts.GetDonut(i)));
				bytes = ms.ToArray();
				name = "donuts-all.donuts";
			}
			else
			{
				bytes = Names.DonutToBytes(za.Donuts.GetDonut(_donutIndex));
				name = $"donut-{_donutIndex + 1}.donut";
			}
			var path = Path.Combine(FileSystem.CacheDirectory, name);
			await File.WriteAllBytesAsync(path, bytes);
			await Share.Default.RequestAsync(new ShareFileRequest
			{
				Title = all ? "导出全部甜甜圈" : "导出甜甜圈",
				File = new ShareFile(path),
			});
		}
		catch (Exception ex)
		{
			await _page.DisplayAlert("导出失败", ex.Message, "好");
		}
	}

	private async Task ImportDonutsAsync(SAV9ZA za)
	{
		try
		{
			var result = await FilePicker.Default.PickAsync(new PickOptions
			{
				PickerTitle = "选择甜甜圈文件（.donut / .donuts）",
				FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
				{
					{ DevicePlatform.iOS, new[] { "public.data" } },
					{ DevicePlatform.Android, new[] { "*/*" } },
				}),
			});
			if (result is null)
				return;
			using var stream = await result.OpenReadAsync();
			using var ms = new MemoryStream();
			await stream.CopyToAsync(ms);
			var data = ms.ToArray();
			int records = data.Length / Donut9a.Size;
			if (records == 0)
			{
				await _page.DisplayAlert("导入失败",
					$"文件太小（{data.Length} 字节），单个甜甜圈记录为 {Donut9a.Size} 字节。", "好");
				return;
			}
			bool go = await _page.DisplayAlert("导入甜甜圈",
				records >= DonutPocket9a.MaxCount
					? $"文件含 {records} 条记录，将覆盖全部甜甜圈。继续吗？"
					: $"文件含 {records} 条记录，将从第 {_donutIndex + 1} 个开始依次写入（覆盖）。继续吗？",
				"导入", "取消");
			if (!go)
				return;
			int start = records >= DonutPocket9a.MaxCount ? 0 : _donutIndex;
			int written = 0;
			for (int r = 0; r < records && start + r < DonutPocket9a.MaxCount; r++)
			{
				if (Names.TryImportDonut(za.Donuts.GetDonut(start + r),
					data.AsSpan(r * Donut9a.Size, Donut9a.Size)))
					written++;
			}
			SaveSession.Edited = true;
			RefreshList();
			await _page.DisplayAlert("导入完成", $"已写入 {written} 个甜甜圈（导出存档后生效）。", "好");
		}
		catch (Exception ex)
		{
			await _page.DisplayAlert("导入失败", ex.Message, "好");
		}
	}
}

/// <summary>五味雷达图（辣/涩/甜/苦/酸），GraphicsView 绘制。</summary>
public sealed class DonutRadarDrawable : IDrawable
{
	private readonly int[] _values;

	public DonutRadarDrawable(int[] values) => _values = values;

	public void Draw(ICanvas canvas, RectF dirtyRect)
	{
		float cx = dirtyRect.Center.X;
		float cy = dirtyRect.Center.Y;
		float radius = Math.Min(dirtyRect.Width, dirtyRect.Height) / 2f - 34f;
		if (radius <= 10)
			return;
		int max = Math.Max(100, _values.DefaultIfEmpty(0).Max());
		// 网格五边形（25/50/75/100%）+ 轴线
		for (int ring = 1; ring <= 4; ring++)
		{
			var path = new PathF();
			for (int i = 0; i < 5; i++)
			{
				var (x, y) = Point(cx, cy, radius * ring / 4f, i);
				if (i == 0) path.MoveTo(x, y); else path.LineTo(x, y);
			}
			path.Close();
			canvas.StrokeColor = Colors.Gray.WithAlpha(0.35f);
			canvas.StrokeSize = 1;
			canvas.DrawPath(path);
		}
		for (int i = 0; i < 5; i++)
		{
			var (x, y) = Point(cx, cy, radius, i);
			canvas.StrokeColor = Colors.Gray.WithAlpha(0.5f);
			canvas.DrawLine(cx, cy, x, y);
			var (lx, ly) = Point(cx, cy, radius + 18f, i);
			canvas.FontSize = 14;
			canvas.FontColor = Colors.Gray;
			canvas.DrawString($"{Names.DonutTasteNames[i]} {_values[i]}",
				lx - 30, ly - 9, 60, 18, HorizontalAlignment.Center, VerticalAlignment.Center);
		}
		// 数据多边形
		var data = new PathF();
		for (int i = 0; i < 5; i++)
		{
			float r = radius * Math.Clamp(_values[i] / (float)max, 0.04f, 1f);
			var (x, y) = Point(cx, cy, r, i);
			if (i == 0) data.MoveTo(x, y); else data.LineTo(x, y);
		}
		data.Close();
		canvas.FillColor = Ui.Accent.WithAlpha(0.30f);
		canvas.FillPath(data);
		canvas.StrokeColor = Ui.Accent;
		canvas.StrokeSize = 2;
		canvas.DrawPath(data);
		for (int i = 0; i < 5; i++)
		{
			float r = radius * Math.Clamp(_values[i] / (float)max, 0.04f, 1f);
			var (x, y) = Point(cx, cy, r, i);
			canvas.FillColor = Ui.Accent;
			canvas.FillCircle(x, y, 3.5f);
		}
	}

	private static (float X, float Y) Point(float cx, float cy, float r, int i)
	{
		double angle = -Math.PI / 2 + i * 2 * Math.PI / 5;
		return (cx + r * (float)Math.Cos(angle), cy + r * (float)Math.Sin(angle));
	}
}

/// <summary>
/// 图鉴编辑： real writes to the save's dex flags — seen/caught/shiny
/// seen per species, multi-select + batch modify, 获得全部图鉴 /
/// 清空图鉴. Gender/form/language flags are written by each
/// generation's own entry-all logic (see Names.SetDexFlags).
/// </summary>
public sealed class PokedexEditorPage : ContentPage
{
	private readonly VerticalStackLayout _layout = Ui.PageLayout();
	private readonly VerticalStackLayout _list = new() { Spacing = 8 };
	private readonly Entry _search;
	private readonly HashSet<ushort> _selected = [];
	private int _filter; // 0 all, 1 unseen, 2 uncaught, 3 selected
	private int _shown = 60;
	private bool _completeShiny;

	public PokedexEditorPage()
	{
		Title = "图鉴编辑";
		Ui.ApplyPageTheme(this);
		_search = Ui.Entry("", "搜索种类 / 编号");
		_search.TextChanged += (_, _) => { _shown = 60; RefreshList(); };
		Content = new ScrollView { Content = _layout };
		Refresh();
	}

	private SaveFile Sav => SaveSession.EnsureLoaded();

	private void Refresh()
	{
		_layout.Children.Clear();
		var sav = Sav;
		_layout.Add(Ui.Label("图鉴编辑", 24, bold: true));
		if (!sav.HasPokeDex)
		{
			_layout.Add(Ui.Label("此版本没有图鉴数据。", 15, color: Ui.Sub));
			return;
		}
		var all = Names.DexSpecies(sav);
		int seen = 0, caught = 0, shiny = 0;
		foreach (var sp in all)
		{
			var st = Names.GetDexState(sav, sp);
			if (st.Seen) seen++;
			if (st.Caught) caught++;
			if (st.ShinySeen) shiny++;
		}
		_layout.Add(Ui.Label(
			$"{Names.VersionName(sav.Version)} · 见过 {seen}/{all.Count} · 捕获 {caught}/{all.Count}"
			+ (sav.Generation >= 5 ? $" · 闪光见过 {shiny}/{all.Count}" : "")
			+ $" · 已选 {_selected.Count}",
			14, color: Ui.Sub));
		_layout.Add(Ui.Label(Names.GetDexState(sav, all.FirstOrDefault()).Note, 12, color: Ui.Sub));

		var shinySwitch = new Switch { IsToggled = _completeShiny, OnColor = Ui.Accent };
		shinySwitch.Toggled += (_, e) => _completeShiny = e.Value;
		_layout.Add(Ui.Row("获得全部时包含闪光见过", shinySwitch));

		var bulk = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
			},
			ColumnSpacing = 8,
		};
		var complete = Ui.Button("获得全部图鉴", primary: true, small: true);
		complete.Clicked += async (_, _) =>
		{
			bool go = await DisplayAlert("获得全部图鉴",
				$"将本作全部种类写为见过+捕获（性别/形态/语言一并写入{(_completeShiny ? "，含闪光见过" : "")}）。继续吗？",
				"获得全部", "取消");
			if (!go)
				return;
			complete.IsEnabled = false;
			complete.Text = "写入中…";
			var message = await Task.Run(() => Names.CompleteDex(Sav, _completeShiny));
			SaveSession.Edited = true;
			Refresh();
			await DisplayAlert("获得全部图鉴", message, "好");
		};
		bulk.Add(complete, 0, 0);
		var clear = Ui.Button("清空图鉴", small: true);
		clear.Clicked += async (_, _) =>
		{
			if (!await DisplayAlert("清空图鉴", "清空全部见过/捕获/闪光标记。继续吗？", "清空", "取消"))
				return;
			var message = await Task.Run(() => Names.ClearDex(Sav));
			SaveSession.Edited = true;
			_selected.Clear();
			Refresh();
			await DisplayAlert("清空图鉴", message, "好");
		};
		bulk.Add(clear, 1, 0);
		_layout.Add(bulk);

		_layout.Add(_search);
		var filterRow = new HorizontalStackLayout { Spacing = 8 };
		string[] filters = ["全部", "未见过", "未捕获", "已选"];
		for (int f = 0; f < filters.Length; f++)
		{
			int captured = f;
			var chip = Ui.Chip(filters[f], _filter == f);
			chip.Clicked += (_, _) =>
			{
				_filter = captured;
				_shown = 60;
				Refresh();
			};
			filterRow.Add(chip);
		}
		_layout.Add(filterRow);

		var selectRow = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
			},
			ColumnSpacing = 8,
		};
		var selectAll = Ui.Button("全选（当前筛选）", small: true);
		selectAll.Clicked += (_, _) =>
		{
			foreach (var sp in FilteredSpecies())
				_selected.Add(sp);
			Refresh();
		};
		selectRow.Add(selectAll, 0, 0);
		var selectNone = Ui.Button("取消全选", small: true);
		selectNone.Clicked += (_, _) =>
		{
			_selected.Clear();
			Refresh();
		};
		selectRow.Add(selectNone, 1, 0);
		_layout.Add(selectRow);

		var batchRow = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
			},
			ColumnSpacing = 8,
		};
		void AddBatch(int col, string label, bool? seenV, bool? caughtV, bool? shinyV)
		{
			var button = Ui.Button(label, small: true);
			button.Clicked += async (_, _) =>
			{
				if (_selected.Count == 0)
				{
					await DisplayAlert("批量修改", "先勾选种类（或全选）。", "好");
					return;
				}
				var targets = _selected.ToList();
				var message = await Task.Run(() =>
					Names.SetDexBatch(Sav, targets, seenV, caughtV, shinyV));
				SaveSession.Edited = true;
				Refresh();
				await DisplayAlert("批量修改", message, "好");
			};
			batchRow.Add(button, col, 0);
		}
		AddBatch(0, "设为见过", true, null, null);
		AddBatch(1, "设为捕获", true, true, null);
		AddBatch(2, "闪光见过", true, null, true);
		AddBatch(3, "清除选中", false, false, false);
		_layout.Add(batchRow);

		_layout.Add(_list);
		RefreshList();
	}

	private List<ushort> FilteredSpecies()
	{
		var sav = Sav;
		var query = (_search.Text ?? "").Trim();
		var result = new List<ushort>();
		foreach (var sp in Names.DexSpecies(sav))
		{
			if (query.Length > 0
				&& !Names.Species(sp).Contains(query, StringComparison.OrdinalIgnoreCase)
				&& sp.ToString() != query)
				continue;
			if (_filter == 3 && !_selected.Contains(sp))
				continue;
			if (_filter is 1 or 2)
			{
				var st = Names.GetDexState(sav, sp);
				if (_filter == 1 && st.Seen)
					continue;
				if (_filter == 2 && st.Caught)
					continue;
			}
			result.Add(sp);
		}
		return result;
	}

	private void RefreshList()
	{
		_list.Children.Clear();
		var sav = Sav;
		if (!sav.HasPokeDex)
			return;
		var filtered = FilteredSpecies();
		_list.Add(Ui.Label($"共 {filtered.Count} 种（点见/捕/闪直接写入存档）", 13, color: Ui.Sub));
		foreach (var sp in filtered.Take(_shown))
		{
			ushort species = sp;
			var st = Names.GetDexState(sav, sp);
			var grid = new Grid
			{
				ColumnDefinitions =
				{
					new ColumnDefinition(GridLength.Auto),
					new ColumnDefinition(GridLength.Star),
					new ColumnDefinition(GridLength.Auto),
				},
				ColumnSpacing = 10,
			};
			grid.Add(Ui.PokemonSprite(sp, st.ShinySeen, 44), 0, 0);
			var texts = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
			texts.Add(Ui.Label($"{Names.Species(sp)}  #{sp:0000}", 15, bold: _selected.Contains(sp)));
			texts.Add(Ui.Label(
				$"见过 {(st.Seen ? "✓" : "✗")} · 捕获 {(st.Caught ? "✓" : "✗")}"
				+ (st.SupportsShiny ? $" · 闪光 {(st.ShinySeen ? "✓" : "✗")}" : ""),
				12, color: Ui.Sub));
			grid.Add(texts, 1, 0);

			var buttons = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
			var pick = Ui.Chip(_selected.Contains(sp) ? "✓选" : "选", _selected.Contains(sp));
			pick.Clicked += (_, _) =>
			{
				if (!_selected.Remove(species))
					_selected.Add(species);
				Refresh();
			};
			buttons.Add(pick);
			void AddToggle(string label, bool on, Func<Task> toggle)
			{
				var chip = Ui.Chip(label, on);
				chip.Clicked += async (_, _) =>
				{
					await toggle();
					SaveSession.Edited = true;
					Refresh();
				};
				buttons.Add(chip);
			}
			AddToggle("见", st.Seen, () => Task.Run(() =>
				Names.SetDexFlags(Sav, species, !st.Seen, null, null)));
			AddToggle("捕", st.Caught, () => Task.Run(() =>
				Names.SetDexFlags(Sav, species, null, !st.Caught, null)));
			if (st.SupportsShiny)
				AddToggle("闪", st.ShinySeen, () => Task.Run(() =>
					Names.SetDexFlags(Sav, species, null, null, !st.ShinySeen)));
			grid.Add(buttons, 2, 0);
			_list.Add(Ui.CardView(grid, 10));
		}
		if (filtered.Count > _shown)
		{
			var more = Ui.Button($"加载更多（已显示 {_shown} / {filtered.Count}）", small: true);
			more.Clicked += (_, _) =>
			{
				_shown += 60;
				RefreshList();
			};
			_list.Add(more);
		}
	}
}

/// <summary>
/// 插件： AutoMod-style 一键自动合法 (slot picker → Names.AutoLegalize),
/// TeraFinder-like SV raid seed list + exact seed generation, and
/// SeedFinder-like seed scan / per-Pokémon seed info. Limits are
/// stated in-page: PKHeX.Core does not expose the full raid table
/// publicly, so seed scans are per-species.
/// </summary>
public sealed class PluginsPage : ContentPage
{
	private readonly VerticalStackLayout _layout = Ui.PageLayout();
	private readonly Entry _seedEntry;
	private readonly Entry _speciesEntry;
	private readonly Label _result;
	private bool _scanShiny;
	private int _scanMinPerfect = 4;

	public PluginsPage()
	{
		Title = "插件";
		Ui.ApplyPageTheme(this);
		_seedEntry = Ui.Entry("", "种子（十六进制，如 1A2B3C4D）");
		_speciesEntry = Ui.Entry("", "种类名 / 编号，如 皮卡丘、25");
		_result = Ui.Label("", 13, color: Ui.Sub);
		_result.LineBreakMode = LineBreakMode.WordWrap;
		Content = new ScrollView { Content = _layout };
		Refresh();
	}

	private SaveFile Sav => SaveSession.EnsureLoaded();

	private void Refresh()
	{
		_layout.Children.Clear();
		_layout.Add(Ui.Label("插件", 24, bold: true));

		// ---- AutoMod ----
		_layout.Add(Ui.Label("一键自动合法（AutoMod 式）", 17, bold: true));
		_layout.Add(Ui.Label("选一只宝可梦：先原地修正招式/缎带/证章/命运标记/HOME追踪/加强招式，不行再按合法相遇重新生成并保留种类、形态、闪光、性别、性格、个体、努力、等级、昵称、携带道具。", 13, color: Ui.Sub));
		var autoButton = Ui.Button("选择宝可梦并自动合法", primary: true);
		autoButton.Clicked += async (_, _) =>
		{
			await Navigation.PushAsync(new SlotPickerPage("选择要修复的宝可梦", 0, async slot =>
			{
				var pk = SaveSession.SafeGetSlot(slot);
				if (pk is null)
					return;
				_result.Text = "修复中…";
				var (fixedPk, message) = await Task.Run(() =>
					Names.AutoLegalize(pk, Sav, slot.IsParty));
				_result.Text = message;
				if (fixedPk is not null
					&& await DisplayAlert("一键自动合法", message + "\n写回原位置吗？", "写回", "取消"))
				{
					SaveSession.SetSlot(slot, fixedPk);
					_result.Text = message + "（已写回）";
				}
			}, slotEnabled: pk => pk is not null, confirmOverwrite: false,
				hint: "点一只宝可梦进行自动合法修复。"));
		};
		_layout.Add(autoButton);

		// ---- Seed info ----
		var seedInfoButton = Ui.Button("查看宝可梦种子信息", small: true);
		seedInfoButton.Clicked += async (_, _) =>
		{
			await Navigation.PushAsync(new SlotPickerPage("选择宝可梦", 0, slot =>
			{
				var pk = SaveSession.SafeGetSlot(slot);
				if (pk is not null)
					_result.Text = string.Join("\n", Names.SeedInfoLines(pk));
				return Task.CompletedTask;
			}, slotEnabled: pk => pk is not null, confirmOverwrite: false,
				hint: "点一只宝可梦查看 PID/EC/种子信息。"));
		};
		_layout.Add(seedInfoButton);

		// ---- TeraFinder ----
		_layout.Add(Ui.Label("太晶团战（TeraFinder 式）", 17, bold: true));
		var raids = Names.ListTeraRaids(Sav);
		if (Sav is SAV9SV)
		{
			_layout.Add(Ui.Label($"当前存档团战水晶 {raids.Count} 个（点一个填入种子）：", 13, color: Ui.Sub));
			foreach (var raid in raids.Take(30))
			{
				var captured = raid;
				_layout.Add(Ui.ValueRow(
					$"{raid.Map} #{raid.Index + 1} · {raid.Content}",
					$"种子 {raid.Seed:X8}", () =>
					{
						_seedEntry.Text = captured.Seed.ToString("X8");
						Ui.Haptic();
						return Task.CompletedTask;
					}));
			}
			if (raids.Count > 30)
				_layout.Add(Ui.Label($"只显示前 30 个，共 {raids.Count} 个。", 12, color: Ui.Sub));
		}
		else
		{
			_layout.Add(Ui.Label("当前存档不是朱/紫，没有太晶团战水晶列表；仍可用下方种子生成/扫描（按朱/紫数据）。", 13, color: Ui.Sub));
		}
		_layout.Add(_speciesEntry);
		_layout.Add(_seedEntry);
		var teraButton = Ui.Button("按种子生成团战宝可梦", primary: true);
		teraButton.Clicked += async (_, _) => await GenerateTeraAsync();
		_layout.Add(teraButton);

		// ---- SeedFinder ----
		_layout.Add(Ui.Label("种子扫描（SeedFinder 式）", 17, bold: true));
		var shinySwitch = new Switch { IsToggled = _scanShiny, OnColor = Ui.Accent };
		shinySwitch.Toggled += (_, e) => _scanShiny = e.Value;
		_layout.Add(Ui.Row("只找闪光", shinySwitch));
		var perfectRow = new HorizontalStackLayout { Spacing = 8 };
		perfectRow.Add(Ui.Label("最少满个体", 14, color: Ui.Sub));
		for (int n = 0; n <= 6; n++)
		{
			int captured = n;
			var chip = Ui.Chip(n.ToString(), _scanMinPerfect == n);
			chip.Clicked += (_, _) =>
			{
				_scanMinPerfect = captured;
				Refresh();
			};
			perfectRow.Add(chip);
		}
		_layout.Add(perfectRow);
		var scanButton = Ui.Button("从种子开始扫描 20000 个", small: true);
		scanButton.Clicked += async (_, _) =>
		{
			var species = ResolveSpecies();
			if (species == 0)
			{
				await DisplayAlert("种子扫描", "先输入种类名或编号。", "好");
				return;
			}
			uint start = ParseSeed();
			scanButton.IsEnabled = false;
			_result.Text = "扫描中…";
			var lines = await Task.Run(() => Names.SearchTeraSeeds(
				species, Sav, start, 20000, _scanShiny, _scanMinPerfect));
			_result.Text = string.Join("\n", lines);
			scanButton.IsEnabled = true;
		};
		_layout.Add(scanButton);

		_layout.Add(Ui.CardView(_result, 12));
		var limits = Ui.Label("限制说明：桌面 TeraFinder/SeedFinder 的全地图团战表与奖励表在 PKHeX.Core 中未公开，这里按种类查团战相遇并用种子精确生成（个体/性格/闪光/太晶属性与游戏一致），种子扫描为单种类范围扫描。AutoMod 为尽力修复，不保证所有非法来源都能完全合法。", 12, color: Ui.Sub);
		limits.LineBreakMode = LineBreakMode.WordWrap;
		_layout.Add(limits);
	}

	private ushort ResolveSpecies()
	{
		var query = (_speciesEntry.Text ?? "").Trim();
		if (query.Length == 0)
			return 0;
		if (ushort.TryParse(query, out var id) && id >= 1)
			return id;
		return Names.SpeciesSuggestions(query, 1).FirstOrDefault();
	}

	private uint ParseSeed()
	{
		var text = (_seedEntry.Text ?? "").Trim();
		if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
			text = text[2..];
		return uint.TryParse(text, System.Globalization.NumberStyles.HexNumber,
			System.Globalization.CultureInfo.InvariantCulture, out var seed) ? seed : 0;
	}

	private async Task GenerateTeraAsync()
	{
		var species = ResolveSpecies();
		if (species == 0)
		{
			await DisplayAlert("太晶团战", "先输入种类名或编号。", "好");
			return;
		}
		uint seed = ParseSeed();
		_result.Text = "查找团战相遇…";
		var encounters = await Task.Run(() => Names.FindTeraEncounters(species));
		// Prefer encounters this seed can actually roll.
		var matching = encounters.Where(e =>
		{
			try { return e.CanBeEncountered(seed); }
			catch { return false; }
		}).ToList();
		var choices = matching.Count > 0 ? matching : encounters;
		if (choices.Count == 0)
		{
			_result.Text = $"{Names.Species(species)} 没有太晶团战相遇数据。";
			return;
		}
		_result.Text = matching.Count > 0
			? $"种子 {seed:X8} 可刷出 {matching.Count} 种团战档位，选一个生成。"
			: $"种子 {seed:X8} 与该种类的团战档位不匹配（星级/权重），仍可按所选档位生成预览。";
		var items = choices.Select((e, i) => new PickerItem(i,
			Names.TeraEncounterLabel(e),
			string.Join(" / ", new[] { e.Moves.Move1, e.Moves.Move2, e.Moves.Move3, e.Moves.Move4 }
				.Where(m => m != 0).Select(Names.Move)),
			Species: species)).ToList();
		await Navigation.PushAsync(new PickerPage("选择团战档位", items, async picked =>
		{
			var enc = choices[picked.Id];
			var pk = await Task.Run(() => Names.GenerateTeraFromSeed(enc, Sav, seed));
			_result.Text = string.Join("\n", Names.SeedInfoLines(pk));
			await Flows.EditNewAsync(this, pk);
		}));
	}
}
