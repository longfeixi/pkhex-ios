using Microsoft.Maui.ApplicationModel.DataTransfer;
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
					var pk = captured.ConvertToPKM(SaveSession.EnsureLoaded());
					Names.ApplyEncounterAlpha(pk, captured);
					Names.ApplyLegalPlusFlags(pk);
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
					var pk = captured.ConvertToPKM(SaveSession.EnsureLoaded());
					Names.ApplyEncounterAlpha(pk, captured);
					Names.ApplyLegalPlusFlags(pk);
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
			if (za.Donuts.GetDonut(i).MillisecondsSince1970 != 0)
				donutCount++;
		}
		_list.Add(Ui.Label("Z-A 甜甜圈（存档级，立即生效）", 18, bold: true));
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

		var donutButtons = new Grid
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
		var clearDonuts = Ui.Button("清空甜甜圈", small: true);
		clearDonuts.Clicked += async (_, _) => await ConfirmDonuts("清空甜甜圈",
			"清空全部甜甜圈。",
			() =>
			{
				for (int i = 0; i < DonutPocket9a.MaxCount; i++)
					za.Donuts.GetDonut(i).Clear();
			});
		donutButtons.Add(shinyDonuts, 0, 0);
		donutButtons.Add(randomDonuts, 1, 0);
		donutButtons.Add(clearDonuts, 2, 0);
		_list.Add(donutButtons);

		// ---- 定做 (custom donut data) ----
		_donutIndex = Math.Clamp(_donutIndex, 0, DonutPocket9a.MaxCount - 1);
		var donut = za.Donuts.GetDonut(_donutIndex);
		_list.Add(Ui.Label("定做甜甜圈", 16, bold: true));
		_list.Add(Ui.ValueRow("甜甜圈位置", $"第 {_donutIndex + 1} 个", async () =>
		{
			var items = new List<PickerItem>(DonutPocket9a.MaxCount);
			for (int i = 0; i < DonutPocket9a.MaxCount; i++)
			{
				var d = za.Donuts.GetDonut(i);
				items.Add(new PickerItem(i, $"第 {i + 1} 个",
					d.MillisecondsSince1970 == 0
						? "空位"
						: $"{d.Stars} 星 · {d.Calories} 千卡 · 口味 {d.FlavorCount} 种"));
			}
			await _page.Navigation.PushAsync(new PickerPage("选择甜甜圈位置", items, picked =>
			{
				_donutIndex = picked.Id;
				RefreshList();
				return Task.CompletedTask;
			}, "搜索编号"));
		}));

		var summary = donut.MillisecondsSince1970 == 0
			? "空位：选择口味/树果后即定做写入。"
			: $"{donut.Stars} 星 · {donut.Calories} 千卡 · 等级提升 +{donut.LevelBoost}";
		var summaryLabel = Ui.Label(summary, 13, color: Ui.Sub);
		summaryLabel.LineBreakMode = LineBreakMode.WordWrap;
		_list.Add(summaryLabel);

		ulong[] CurrentFlavors() => [donut.Flavor0, donut.Flavor1, donut.Flavor2];
		ushort[] CurrentBerries() =>
			[donut.Berry1, donut.Berry2, donut.Berry3, donut.Berry4,
			 donut.Berry5, donut.Berry6, donut.Berry7, donut.Berry8];

		void Apply(ulong[] flavors, ushort[] berries, ushort berryName, ushort spriteIndex)
		{
			try
			{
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
					items.Add(new PickerItem(berry.Item, Names.Item(berry.Item), $"#{berry.Item}", ItemId: berry.Item));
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
					Apply(CurrentFlavors(), berries, donut.BerryName, donut.Donut);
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

		var note = Ui.Label("定做修改立即写入存档（星级/热量/等级提升按树果自动重算），导出存档后生效。", 12, color: Ui.Sub);
		note.LineBreakMode = LineBreakMode.WordWrap;
		_list.Add(note);
	}
}
