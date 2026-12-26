using Microsoft.Maui.ApplicationModel.DataTransfer;
#if IOS
using CoreGraphics;
using UIKit;
#endif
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
			await ImportDataAsync(page, ms.ToArray(), result.FileName);
		}
		catch (Exception ex)
		{
			await page.DisplayAlert("导入失败", ex.Message, "好");
		}
	}

	public static async Task ImportDataAsync(Page page, byte[] data, string fileName)
	{
		try
		{

			// Single .pk file? Offer to place it in the box instead.
			var pk = SaveSession.ImportPk(data, fileName);
			if (pk is not null && pk.Species != 0 && data.Length < 4096)
			{
				bool place = await page.DisplayAlert("单只宝可梦文件",
					$"检测到 {Names.Species(pk.Species)} 的单只文件，选择写入位置吗？", "选择位置", "取消");
				if (place)
				{
					await page.Navigation.PushAsync(new SlotPickerPage("写入到…", 0, async slot =>
					{
						SaveSession.SetSlot(slot, pk);
						(page as MainPage)?.ShowImportedBox(slot.Box);
						await page.DisplayAlert("已写入", $"{Names.Species(pk.Species)} 已写入{slot.Describe()}。", "好");
					}));
				}
				return;
			}

			// Desktop box .bin (boxdata/pcdata): load into boxes of
			// the current save instead of treating it as a save file.
			if (SaveSession.DetectBoxBinary(data) is { } boxBin)
			{
				var sav = SaveSession.EnsureLoaded();
				if (boxBin.Boxes == 1)
				{
					await page.Navigation.PushAsync(new BoxOverviewPage(0, box =>
					{
						_ = ImportBoxBinAsync(page, data, boxBin, box);
					}, title: "选择导入到的盒子",
						hintText: "这是盒子 .bin 文件（1 个盒子），选择要覆盖写入的盒子。"));
				}
				else
				{
					bool ok = await page.DisplayAlert("盒子 .bin 文件",
						$"检测到 {boxBin.Boxes} 个盒子的数据，将覆盖当前存档的盒子 1–{boxBin.Boxes}（共 {sav.BoxCount} 个盒子）。继续吗？",
						"覆盖导入", "取消");
					if (ok)
						await ImportBoxBinAsync(page, data, boxBin, 0);
				}
				return;
			}

			var error = SaveSession.Load(data, fileName);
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

	private static async Task ImportBoxBinAsync(Page page, byte[] data,
		SaveSession.BoxBinaryInfo info, int startBox)
	{
		try
		{
			var (imported, skipped) = SaveSession.ImportBoxBinary(data, info, startBox);
			// Refresh realtime: jump to the first imported box so the
			// result is visible immediately, no manual box switch.
			(page as MainPage)?.ShowImportedBox(startBox);
			await page.DisplayAlert("盒子 .bin 已导入",
				$"已写入盒子 {startBox + 1}–{startBox + info.Boxes}，共 {imported} 只宝可梦" +
				(skipped > 0 ? $"，{skipped} 只无法转换已跳过" : "") +
				"。记得导出存档保存。", "好");
		}
		catch (Exception ex)
		{
			await page.DisplayAlert("盒子 .bin 导入失败", ex.Message, "好");
		}
	}

	public static async Task ExportSaveAsync(Page page)
	{
		try
		{
			var bytes = SaveSession.ExportBytes();
			// Single main file only, never a zip: dedicated folder so a
			// stale archive from an older export can't be shared instead.
			var dir = Path.Combine(FileSystem.CacheDirectory, "export-save");
			Directory.CreateDirectory(dir);
			foreach (var stale in Directory.GetFiles(dir))
				try { File.Delete(stale); } catch { }
			var path = Path.Combine(dir, SaveSession.ExportFileName);
			await File.WriteAllBytesAsync(path, bytes);
			await Share.Default.RequestAsync(new ShareFileRequest
			{
				Title = "导出存档",
				File = new ShareFile(path, "application/octet-stream"),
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
		var current = slot;
		await page.Navigation.PushAsync(new EditPage(pk, slot.IsParty ? "保存到队伍" : "写入盒子", edited =>
		{
			SaveSession.SetSlot(current, edited);
			return Task.FromResult(true);
		}, slot.IsParty, slot, changed => current = changed));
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
	private CancellationTokenSource? _searchCts;
	private bool _picking;
	private readonly List<TapButton> _chipButtons = new();
	private readonly List<(Border Card, Image Sprite, Label Name, Label Sub, ushort Species)> _rows = new();
	private readonly Label _footer = Ui.Label("", 13, color: Ui.Sub);

	public SpeciesPickerPage(Func<ushort, Task> onPick)
	{
		_onPick = onPick;
		Title = "新增宝可梦";
		Ui.ApplyPageTheme(this);

		_search = Ui.Entry("", "搜索种类 / 编号，如 皮卡丘、25");
		// Debounced: rebuilding up to 150 sprite rows per keystroke stuttered.
		_search.TextChanged += (_, _) =>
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
							Refresh();
					});
				}
				catch (TaskCanceledException) { }
			});
		};

		var layout = Ui.PageLayout();
		layout.Add(_search);
		layout.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never, Content = _chips });
		layout.Add(_list);
		layout.Add(_footer);
		layout.Add(Ui.Label("也可以从相遇数据库 / 配信数据库生成合法来源的宝可梦。", 13, color: Ui.Sub));
		Content = new ScrollView { Content = layout };
		RefreshChips();
		Refresh();
	}

	private void RefreshChips()
	{
		if (_chipButtons.Count == 0)
		{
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
				_chipButtons.Add(chip);
				_chips.Add(chip);
			}
			return;
		}
		for (int gen = 0; gen < _chipButtons.Count; gen++)
			Ui.SetChipSelected(_chipButtons[gen], gen == _generation);
	}
	private void Refresh()
	{
		// Pooled rows updated in place (HD sprite control reused):
		// clearing/rebuilding up to 150 rows per keystroke/chip tap
		// flashed blank and re-decoded every sprite.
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
			if (shown >= _rows.Count)
			{
				var sprite = Ui.PokemonSprite(i, false, 48);
				var nameLabel = Ui.Label(name, 16);
				var subLabel = Ui.Label("", 13, color: Ui.Sub);
				var texts = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
				texts.Add(nameLabel);
				texts.Add(subLabel);
				var create = Ui.Button("新建", primary: true, small: true);
				create.VerticalOptions = LayoutOptions.Center;
				int rowIndex = _rows.Count;
				create.Clicked += async (_, _) =>
				{
					if (_picking) return;
					_picking = true;
					_search.Unfocus();
					await Navigation.PopAsync();
					await _onPick(_rows[rowIndex].Species);
				};
				var row = new Grid
				{
					ColumnDefinitions =
					{
						new ColumnDefinition(GridLength.Auto),
						new ColumnDefinition(GridLength.Star),
						new ColumnDefinition(GridLength.Auto),
					},
					ColumnSpacing = 12,
				};
				row.Add(sprite, 0, 0);
				row.Add(texts, 1, 0);
				row.Add(create, 2, 0);
				var card = Ui.CardView(row, 10);
				_rows.Add((card, sprite, nameLabel, subLabel, i));
				_list.Add(card);
			}
			var entry = _rows[shown];
			_rows[shown] = (entry.Card, entry.Sprite, entry.Name, entry.Sub, i);
			entry.Card.IsVisible = true;
			entry.Name.Text = name;
			entry.Sub.Text = $"#{i:0000} · 第{Names.GenerationOfSpecies(i)}世代";
			Ui.SetPokemonSprite(entry.Sprite, i, false);
			shown++;
		}
		for (int i = shown; i < _rows.Count; i++)
			_rows[i].Card.IsVisible = false;
		_footer.Text = shown == 0 ? "没有匹配的种类。"
			: shown >= 150 ? "只显示前 150 条，请输入关键词缩小范围。" : "";
		_footer.IsVisible = _footer.Text.Length > 0;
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
	private readonly TapButton _filterButton;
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
		_filterButton = Ui.TapButton("⚙ 查询条件：任意 ›", primary: true);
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
		foreach (var r in _suggestionRows) r.Card.IsVisible = false;
		RefreshTabs();
		RefreshFilterButton();
		ShowHint();
	}

	private void RefreshFilterButton()
		=> _filterButton.Text = $"⚙ 查询条件：{_filters.Describe()} ›";

	private readonly List<TapButton> _tabButtons = new();
	private void RefreshTabs()
	{
		if (_tabButtons.Count == 0)
		{
			for (int i = 0; i < 2; i++)
			{
				int index = i;
				var chip = Ui.Chip(i == 0 ? "相遇数据库" : "配信数据库", i == _tab);
				chip.Clicked += async (_, _) =>
				{
					if (_tab == index) return;
					_tab = index;
					RefreshTabs();
					if ((_search.Text ?? "").Trim().Length > 0 || !_filters.IsDefault)
						await SearchAsync();
					else
						ShowHint();
				};
				_tabButtons.Add(chip);
				_tabs.Add(chip);
			}
			return;
		}
		for (int i = 0; i < _tabButtons.Count; i++)
			Ui.SetChipSelected(_tabButtons[i], i == _tab);
	}

	private void ShowHint()
	{
		_list.Children.Clear();
		_list.Add(Ui.Label(_tab == 0
			? "输入宝可梦名字（会实时联想并搜索），查询它在全部世代/版本中的合法相遇（野生/传说/蛋/配信），点生成进入编辑页，再选择写入位置。"
			: "输入宝可梦名字或活动名搜索全部配信，点生成带配信信息进入编辑页，再选择写入位置。", 14, color: Ui.Sub));
	}

	private readonly List<(Border Card, Image Sprite, Label Label, ushort Species)> _suggestionRows = new();
	private void RefreshSuggestions()
	{
		var query = (_search.Text ?? "").Trim();
		var species = query.Length == 0 ? new List<ushort>() : Names.SpeciesSuggestions(query, 8);
		for (int i = 0; i < species.Count; i++)
		{
			if (i >= _suggestionRows.Count)
			{
				var sprite = Ui.PokemonSprite(species[i], false, 36);
				var label = Ui.Label("", 15);
				label.VerticalTextAlignment = TextAlignment.Center;
				var row = new HorizontalStackLayout { Spacing = 10 };
				row.Add(sprite);
				row.Add(label);
				var card = Ui.CardView(row, 8);
				int rowIndex = _suggestionRows.Count;
				var tap = new TapGestureRecognizer();
				tap.Tapped += async (_, _) =>
				{
					_search.Text = Names.Species(_suggestionRows[rowIndex].Species);
					foreach (var r in _suggestionRows) r.Card.IsVisible = false;
					await SearchAsync();
				};
				card.GestureRecognizers.Add(tap);
				_suggestionRows.Add((card, sprite, label, species[i]));
				_suggestions.Add(card);
			}
			var entry = _suggestionRows[i];
			_suggestionRows[i] = (entry.Card, entry.Sprite, entry.Label, species[i]);
			entry.Card.IsVisible = true;
			entry.Label.Text = $"{Names.Species(species[i])}  #{species[i]:0000}";
			Ui.SetPokemonSprite(entry.Sprite, species[i], false);
		}
		for (int i = species.Count; i < _suggestionRows.Count; i++)
			_suggestionRows[i].Card.IsVisible = false;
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
		// Keep previous results visible while searching: clearing to
		// a lone 搜索中… blanked the page (reads as black/flicker).
		if (_list.Children.Count == 0)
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
			}, alpha, enc.IsEgg));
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
			}, alpha, gift.IsEgg));
		}
	}

	private Border ResultCard(ushort species, bool shiny, string title, string subtitle, Func<Task> onGenerate, bool alpha = false, bool egg = false)
	{
		var texts = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
		var titleRow = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
		titleRow.Add(Ui.Label(title, 16, bold: true));
		if (egg)
		{
			var eggIcon = BadgeIcons.BadgeImage(BadgeIcons.Egg, 18);
			eggIcon.HorizontalOptions = LayoutOptions.Start;
			eggIcon.VerticalOptions = LayoutOptions.Center;
			titleRow.Add(eggIcon);
			titleRow.Add(Ui.Label("蛋生", 13, bold: true));
		}
		texts.Add(titleRow);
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
	private bool _built;
	private Label? _speciesValue;
	private readonly Label?[] _moveValues = new Label?[4];
	private Label? _versionValue;
	private readonly Dictionary<string, List<TapButton>> _triChips = new();
	private Switch? _eggSwitch;
	private Switch? _giftSwitch;

	// Species/move picker items are identical every time the filter
	// page opens; build the ~1000-row lists once, not on every tap.
	private static List<PickerItem>? _speciesItems;
	private static List<PickerItem>? _moveItems;

	private static List<PickerItem> SpeciesItems()
	{
		if (_speciesItems is not null)
			return _speciesItems;
		var items = new List<PickerItem> { new(0, "任意") };
		int max = Names.Zh.specieslist.Length - 1;
		for (ushort i = 1; i <= max; i++)
			items.Add(new PickerItem(i, Names.Species(i), $"#{i:0000}", Species: i));
		return _speciesItems = items;
	}

	private static List<PickerItem> MoveItems()
	{
		if (_moveItems is not null)
			return _moveItems;
		var items = new List<PickerItem> { new(0, "任意") };
		int max = Names.Zh.movelist.Length - 1;
		for (ushort m = 1; m <= max; m++)
		{
			if (!string.IsNullOrEmpty(Names.Zh.movelist[m]))
				items.Add(new PickerItem(m, Names.Move(m), $"#{m}"));
		}
		return _moveItems = items;
	}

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

	// Built once, updated in place: returning from the species/move
	// picker used to clear+rebuild the whole page during the pop
	// transition, which left a black/blank screen on device.
	private void Refresh()
	{
		if (_built) { UpdateValues(); return; }
		_built = true;
		_layout.Add(Ui.Label(_encounter ? "相遇数据库" : "配信数据库", 22, bold: true));
		_layout.Add(TriStateRow("闪光", () => _filters.ShinyOnly, v => _filters.ShinyOnly = v));
		_layout.Add(TriStateRow("蛋", () => _filters.EggOnly, v => _filters.EggOnly = v));
		_layout.Add(ValueRow("宝可梦", out _speciesValue, async () =>
		{
			await Navigation.PushAsync(new PickerPage("选择宝可梦", SpeciesItems(), item =>
			{
				_filters.Species = (ushort)item.Id;
				UpdateValues();
				return Task.CompletedTask;
			}));
		}));
		for (int i = 0; i < 4; i++)
		{
			int index = i;
			_layout.Add(ValueRow($"招式{index + 1}", out _moveValues[index], async () =>
			{
				await Navigation.PushAsync(new PickerPage($"选择招式{index + 1}", MoveItems(), item =>
				{
					_filters.Moves[index] = (ushort)item.Id;
					UpdateValues();
					return Task.CompletedTask;
				}));
			}));
		}
		_layout.Add(ValueRow("来源版本", out _versionValue, async () =>
		{
			var items = new List<PickerItem> { new(-1, "任意") };
			items.AddRange(Names.TemplateVersions.Select(t => new PickerItem((int)t.Version, t.Label)));
			await Navigation.PushAsync(new PickerPage("选择来源版本", items, item =>
			{
				_filters.Version = item.Id < 0 ? null : (GameVersion)item.Id;
				UpdateValues();
				return Task.CompletedTask;
			}));
		}));
		if (_encounter)
		{
			_layout.Add(SwitchRow("宝可梦的蛋", _filters.IncludeEgg, v => _filters.IncludeEgg = v, out _eggSwitch));
			_layout.Add(SwitchRow("宝可梦的配信", _filters.IncludeGift, v => _filters.IncludeGift = v, out _giftSwitch));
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
			UpdateValues();
		};
		var cancel = Ui.Button("取消");
		cancel.Clicked += async (_, _) => await Navigation.PopAsync();
		buttons.Add(confirm, 0, 0);
		buttons.Add(reset, 1, 0);
		buttons.Add(cancel, 2, 0);
		_layout.Add(buttons);
		UpdateValues();
	}

	private Border ValueRow(string label, out Label valueLabel, Func<Task> onTap)
	{
		valueLabel = Ui.Label("任意", 15);
		valueLabel.VerticalTextAlignment = TextAlignment.Center;
		var right = new HorizontalStackLayout { Spacing = 6 };
		right.Add(valueLabel);
		var chevron = Ui.Label("›", 18, color: Ui.Sub);
		chevron.VerticalTextAlignment = TextAlignment.Center;
		right.Add(chevron);
		var row = Ui.Row(label, right);
		var tap = new TapGestureRecognizer();
		tap.Tapped += async (_, _) => await onTap();
		row.GestureRecognizers.Add(tap);
		return row;
	}

	private void UpdateValues()
	{
		if (_speciesValue is not null)
			_speciesValue.Text = _filters.Species == 0 ? "任意" : Names.Species(_filters.Species);
		for (int i = 0; i < 4; i++)
			if (_moveValues[i] is not null)
				_moveValues[i]!.Text = _filters.Moves[i] == 0 ? "任意" : Names.Move(_filters.Moves[i]);
		if (_versionValue is not null)
			_versionValue.Text = _filters.Version is { } v ? Names.VersionName(v) : "任意";
		RecolorTri("闪光", _filters.ShinyOnly);
		RecolorTri("蛋", _filters.EggOnly);
		if (_eggSwitch is not null && _eggSwitch.IsToggled != _filters.IncludeEgg)
			_eggSwitch.IsToggled = _filters.IncludeEgg;
		if (_giftSwitch is not null && _giftSwitch.IsToggled != _filters.IncludeGift)
			_giftSwitch.IsToggled = _filters.IncludeGift;
	}

	private void RecolorTri(string label, bool? value)
	{
		if (!_triChips.TryGetValue(label, out var chips)) return;
		bool?[] values = { null, true, false };
		for (int i = 0; i < chips.Count; i++)
			Ui.SetChipSelected(chips[i], value == values[i]);
	}

	private Border TriStateRow(string label, Func<bool?> get, Action<bool?> set)
	{
		var row = new HorizontalStackLayout { Spacing = 8 };
		var chips = new List<TapButton>();
		_triChips[label] = chips;
		void AddChip(string text, bool? chipValue)
		{
			var chip = Ui.Chip(text, get() == chipValue);
			chip.Clicked += (_, _) => { set(chipValue); RecolorTri(label, get()); };
			chips.Add(chip);
			row.Add(chip);
		}
		AddChip("任意", null);
		AddChip("是", true);
		AddChip("否", false);
		return Ui.Row(label, row);
	}

	private Border SwitchRow(string label, bool value, Action<bool> set, out Switch sw)
	{
		sw = new Switch { IsToggled = value, OnColor = Ui.Accent };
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
/// Loaded, rows render in lazy batches of <see cref="PageSize"/> that
/// auto-append on scroll (no 加载更多 button; next batch prefetches
/// well before the bottom so scrolling never waits), search is
/// debounced, sprites share in-flight loads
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
	private const int PageSize = 24;
	/// <summary>一键添加所有道具 target quantity (clamped per pouch/item max).</summary>
	private const int AddAllQuantity = 995;

	private readonly Page _page;
	private readonly VerticalStackLayout _list = new() { Spacing = 8 };
	private readonly HorizontalStackLayout _pouchChips = new() { Spacing = 8, Padding = new Thickness(0, 4) };
	private readonly Entry _search;
	private readonly TapButton _addAllButton;
	private readonly TapButton _addCategoryButton;
	private readonly TapButton _deleteAllButton;
	private readonly TapButton _deleteCategoryButton;
	private InventoryType _pouch = InventoryType.Items;
	private bool _showDonuts;
	private int _donutIndex;
	private int _donutFilter; // 0 all, 1 occupied, 2 empty
	private int _donutShown = 30;
	private bool _initialized;
	private List<int> _filteredSlots = [];
	private int _shownCount;
	private Label? _listHeader;
	private ScrollView? _scroll;
	private bool _appending;
	private bool _pendingScrollTop;
	private readonly List<BagRow> _rowPool = new();
	private readonly Dictionary<InventoryType, TapButton> _chipPool = new();
	private TapButton? _donutChip;
	private string _chipSignature = "";
	private InventoryPouch? _footerPouch;

	private sealed class BagRow
	{
		public required Border Card;
		public required Grid Layout;
		public required Image Sprite;
		public required Label Name;
		public required Entry CountEntry;
		public InventoryPouch? Pouch;
		public InventoryItem? Item;
		public PlayerBag? BagRef;
		public int ItemId = -1;
		public bool Applying;
		public Action? Commit;
	}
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

	internal static readonly Dictionary<InventoryType, string> PouchNames = new()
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

		// Header pinned ABOVE the scroll area (own grid row): title,
		// 一键添加/删除 2x2, category chips and search never move on
		// a category switch. They used to live inside the ScrollView,
		// so switching category collapsed the list height, clamped
		// the scroll offset and jumped the buttons in/out of view —
		// the reported 一键添加「道具」/「树果」 flicker. Only the
		// item list below scrolls now.
		var layout = new VerticalStackLayout
		{
			Padding = new Thickness(16, 16, 16, 8),
			Spacing = 10,
		};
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
		_addCategoryButton = Ui.TapButton("一键添加本类", small: true);
		_addCategoryButton.Clicked += async (_, _) => await AddCategoryItemsAsync();
		bulkButtons.Add(_addCategoryButton, 0, 0);
		_addAllButton = Ui.TapButton("一键添加所有道具", small: true);
		_addAllButton.Clicked += async (_, _) => await AddAllItemsAsync();
		bulkButtons.Add(_addAllButton, 1, 0);
		// 2x2: left = this category add/delete, right = all add/delete.
		_deleteCategoryButton = Ui.TapButton("一键删除本类", small: true);
		_deleteCategoryButton.Clicked += async (_, _) => await DeleteCategoryItemsAsync();
		bulkButtons.Add(_deleteCategoryButton, 0, 1);
		_deleteAllButton = Ui.TapButton("一键删除道具", small: true);
		_deleteAllButton.Clicked += async (_, _) => await DeleteAllItemsAsync();
		bulkButtons.Add(_deleteAllButton, 1, 1);
		bulkButtons.RowSpacing = 8;
		// Fixed height: changing the category name in the button text
		// must not resize/redraw the 2x2 block on pocket switch.
		foreach (var b in new[] { _addCategoryButton, _addAllButton, _deleteCategoryButton, _deleteAllButton })
		{
			b.HeightRequest = 40;
			b.LineBreakMode = LineBreakMode.NoWrap;
		}
		layout.Add(bulkButtons);

		layout.Add(new ScrollView
		{
			Orientation = ScrollOrientation.Horizontal,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
			Content = _pouchChips,
			HeightRequest = 40,
		});
		// Fixed-height host: hiding search on the donut pocket must
		// not change the pinned header height and shift the list.
		_search.HeightRequest = 44;
		var searchHost = new Grid { HeightRequest = 44 };
		searchHost.Add(_search);
		layout.Add(searchHost);

		var listLayout = new VerticalStackLayout
		{
			Padding = new Thickness(16, 8, 16, 16),
			Spacing = 10,
		};
		_list.Add(Ui.Label("加载中…", 14, color: Ui.Sub));
		listLayout.Add(_list);
		listLayout.Add(Ui.Label("点数量可直接输入（超上限自动钳制）· 双击删除单个道具", 13, color: Ui.Sub));
		_scroll = new ScrollView { Content = listLayout };
		var root = new Grid
		{
			RowDefinitions =
			{
				new RowDefinition(GridLength.Auto),
				new RowDefinition(GridLength.Star),
			},
		};
		root.Add(layout, 0, 0);
		root.Add(_scroll, 0, 1);
		// Auto-load: append the next batch as the user approaches the
		// bottom — all items reachable by scrolling, no 加载更多 tap.
		_scroll.Scrolled += (_, _) => MaybeAppendMore();
		Content = root;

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
		_pendingScrollTop = true;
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
					{
						_pendingScrollTop = true;
						RefreshList();
					}
				});
			}
			catch (TaskCanceledException) { }
		});
	}

	private void RefreshPouches()
	{
		IReadOnlyList<InventoryPouch> pouches;
		try { pouches = Bag.Pouches; }
		catch { pouches = []; }
		if (pouches.Count > 0 && pouches.All(p => p.Type != _pouch))
			_pouch = pouches[0].Type;
		// Chips are pooled: switching pocket only recolors them.
		// Rebuilding every chip + 40 rows on each tap was the ~1.2s
		// pocket-switch delay.
		string signature = string.Join(",", pouches.Select(p => (int)p.Type)) + (IsZA ? "|donut" : "");
		if (signature != _chipSignature)
		{
			_chipSignature = signature;
			_chipPool.Clear();
			_donutChip = null;
			_pouchChips.Children.Clear();
			foreach (var pouch in pouches)
			{
				var type = pouch.Type;
				var chip = Ui.Chip(PouchNames.GetValueOrDefault(type, type.ToString()), false);
				chip.Clicked += (_, _) =>
				{
					if (!_showDonuts && _pouch == type) return;
					Ui.Haptic();
					_showDonuts = false;
					_pouch = type;
					_pendingScrollTop = true;
					RefreshPouches();
					RefreshList();
				};
				_chipPool[type] = chip;
				_pouchChips.Add(chip);
			}
			if (IsZA)
			{
				_donutChip = Ui.Chip("甜甜圈", false);
				_donutChip.Clicked += (_, _) =>
				{
					if (_showDonuts) return;
					Ui.Haptic();
					_showDonuts = true;
					RefreshPouches();
					RefreshList();
				};
				_pouchChips.Add(_donutChip);
			}
			// Warm every pouch's icons in background so the next
			// pocket switch hits the synchronous sprite cache.
			try
			{
				Ui.PreloadItemSprites(pouches.SelectMany(p => p.Items)
					.Where(i => i.Index > 0 && i.Count > 0).Select(i => i.Index));
			}
			catch { }
		}
		string addText = _showDonuts
			? "一键添加本类"
			: $"一键添加「{PouchNames.GetValueOrDefault(_pouch, _pouch.ToString())}」";
		if (_addCategoryButton.Text != addText)
			_addCategoryButton.Text = addText;
		string deleteText = _showDonuts
			? "一键删除本类"
			: $"一键删除「{PouchNames.GetValueOrDefault(_pouch, _pouch.ToString())}」";
		if (_deleteCategoryButton.Text != deleteText)
			_deleteCategoryButton.Text = deleteText;
		foreach (var (type, chip) in _chipPool)
			Ui.SetChipSelected(chip, !_showDonuts && type == _pouch);
		if (_donutChip is not null)
			Ui.SetChipSelected(_donutChip, _showDonuts);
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
		if (_search.IsVisible == _showDonuts)
			_search.IsVisible = !_showDonuts;
		// Back to the top in the same pass, before any row changes:
		// painting the new category at the old offset and scrolling
		// up 30 ms later was a visible jump-flash on every switch.
		if (_pendingScrollTop && _scroll is not null)
		{
			_pendingScrollTop = false;
			Ui.ScrollToTopInstant(_scroll);
		}
		_suppressEntryCommit = true;
		_pendingFlush = null;
		try
		{
			// Remove only non-pooled views (donut section / messages);
			// pooled item rows stay in the tree and are reused.
			var keep = new HashSet<View>(_rowPool.Select(r => (View)r.Card));
			if (_listHeader is not null) keep.Add(_listHeader);
			foreach (var child in _list.Children.ToList())
			{
				if (!keep.Contains(child))
					_list.Children.Remove(child);
			}
		}
		finally { _suppressEntryCommit = false; }

		if (_showDonuts && SaveSession.Save is SAV9ZA za)
		{
			HideRows(0);
			if (_listHeader is not null) _listHeader.IsVisible = false;
			BuildDonutSection(za);
			return;
		}

		InventoryPouch pouch;
		try { pouch = Bag.GetPouch(_pouch); }
		catch
		{
			HideRows(0);
			ShowHeader("这个版本/模板没有可编辑的背包数据。");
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
				&& !Names.ItemDisplayName(_bagSave, item.Index).Contains(query, StringComparison.OrdinalIgnoreCase))
				continue;
			_filteredSlots.Add(i);
		}

		if (_filteredSlots.Count == 0)
		{
			HideRows(0);
			ShowHeader(query.Length > 0
				? "没有匹配的道具。"
				: "这个口袋是空的，点「添加道具」或「一键添加所有道具」添加。");
			return;
		}

		ShowHeader(query.Length > 0
			? $"匹配 {_filteredSlots.Count} 种道具"
			: $"本口袋共 {_filteredSlots.Count} 种道具");
		_shownCount = 0;
		AppendRows(pouch);
		// Tall screen / short first batch: keep filling until the
		// content is scrollable or every item is shown.
		Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(50), MaybeAppendMore);
	}

	/// <summary>
	/// Scroll auto-load (virtualized batches): when less than ~2
	/// screens of content remain below, append the next pooled batch
	/// ahead of the user reaching the bottom, so all items show by
	/// scrolling with no 加载更多 button and no waiting. One batch
	/// per frame at most; re-checks after layout settles.
	/// </summary>
	private void MaybeAppendMore()
	{
		if (_appending || _showDonuts || _scroll is null || _footerPouch is null
			|| _shownCount >= _filteredSlots.Count)
			return;
		double remaining = _scroll.ContentSize.Height - (_scroll.ScrollY + _scroll.Height);
		if (remaining > 1800)
			return;
		_appending = true;
		try { AppendRows(_footerPouch); }
		finally { _appending = false; }
		if (_shownCount < _filteredSlots.Count)
			Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(16), MaybeAppendMore);
	}

	private void ShowHeader(string text)
	{
		if (_listHeader is null)
		{
			_listHeader = Ui.Label("", 13, color: Ui.Sub);
			_listHeader.HeightRequest = 20;
		}
		if (_listHeader.Text != text)
			_listHeader.Text = text;
		if (!_listHeader.IsVisible)
			_listHeader.IsVisible = true;
		if (!_list.Children.Contains(_listHeader))
			_list.Children.Insert(0, _listHeader);
		else if (_list.Children.IndexOf(_listHeader) != 0)
		{
			_list.Children.Remove(_listHeader);
			_list.Children.Insert(0, _listHeader);
		}
	}

	private void HideRows(int from)
	{
		_suppressEntryCommit = true;
		try
		{
			for (int i = from; i < _rowPool.Count; i++)
			{
				if (_rowPool[i].Card.IsVisible)
					_rowPool[i].Card.IsVisible = false;
				_rowPool[i].Item = null;
			}
		}
		finally { _suppressEntryCommit = false; }
	}

	/// <summary>Render next batch reusing pooled rows (scroll auto-load).</summary>
	private void AppendRows(InventoryPouch pouch)
	{
		_footerPouch = pouch;
		int target = Math.Min(_shownCount + PageSize, _filteredSlots.Count);
		_suppressEntryCommit = true;
		try
		{
			for (int i = _shownCount; i < target; i++)
			{
				var row = i < _rowPool.Count ? _rowPool[i] : CreateRow();
				UpdateRow(row, pouch, _filteredSlots[i]);
				if (!_list.Children.Contains(row.Card))
					_list.Add(row.Card);
			}
			HideRows(target);
		}
		finally { _suppressEntryCommit = false; }
		_shownCount = target;
	}

	private BagRow CreateRow()
	{
		// Grid, not HorizontalStackLayout: a stack measures the name at
		// its full single-line width, so long names (真空波 · 招式学习器
		// 150) pushed −/count/＋ off the right edge of the card. Here
		// the name takes only the Star column (wrapping to a second
		// line when needed) and the quantity controls keep fixed,
		// fully visible sizes on every screen width.
		var sprite = Ui.SpriteImage(null, 36);
		sprite.VerticalOptions = LayoutOptions.Center;
		var name = Ui.Label("", 15);
		name.VerticalTextAlignment = TextAlignment.Center;
		name.VerticalOptions = LayoutOptions.Center;
		name.LineBreakMode = LineBreakMode.WordWrap;
		name.MaxLines = 2;
		var minus = Ui.Button("−", small: true);
		minus.WidthRequest = 40;
		minus.HeightRequest = 40;
		minus.Padding = 0;
		minus.FontSize = 18;
		minus.VerticalOptions = LayoutOptions.Center;
		var countEntry = Ui.Entry("", "", Keyboard.Numeric);
		countEntry.WidthRequest = 60;
		countEntry.HeightRequest = 40;
		countEntry.FontSize = 15;
		countEntry.HorizontalTextAlignment = TextAlignment.Center;
		countEntry.VerticalOptions = LayoutOptions.Center;
		var plus = Ui.Button("＋", small: true);
		plus.WidthRequest = 40;
		plus.HeightRequest = 40;
		plus.Padding = 0;
		plus.FontSize = 18;
		plus.VerticalOptions = LayoutOptions.Center;
		var layout = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Auto),
			},
			ColumnSpacing = 8,
		};
		layout.Add(sprite, 0, 0);
		layout.Add(name, 1, 0);
		layout.Add(minus, 2, 0);
		layout.Add(countEntry, 3, 0);
		layout.Add(plus, 4, 0);
		var card = Ui.CardView(layout, 10);
		// Fixed row height: a name wrapping to 2 lines in one
		// category and 1 line in another changed every row height
		// and re-laid-out the whole list on switch (jump-flash).
		card.HeightRequest = 66;
		var row = new BagRow { Card = card, Layout = layout, Sprite = sprite, Name = name, CountEntry = countEntry };
		row.Commit = () =>
		{
			try
			{
				if (row.Item is null) return;
				if (long.TryParse((countEntry.Text ?? "").Trim(), out var v))
					SetCount(row, (int)Math.Clamp(v, 0, int.MaxValue));
				else if (row.Item.Index != 0)
					countEntry.Text = row.Item.Count.ToString();
			}
			finally
			{
				if (ReferenceEquals(_pendingFlush, row.Commit))
					_pendingFlush = null;
			}
		};
		minus.Clicked += (_, _) => { Ui.Haptic(); if (row.Item is not null) SetCount(row, row.Item.Count - 1); };
		plus.Clicked += (_, _) => { Ui.Haptic(); if (row.Item is not null) SetCount(row, row.Item.Count + 1); };
		countEntry.Focused += (_, _) => _pendingFlush = row.Commit;
		countEntry.TextChanged += (_, _) =>
		{
			if (!row.Applying && countEntry.IsFocused)
				_pendingFlush = row.Commit;
		};
		countEntry.Completed += (_, _) => row.Commit?.Invoke();
		countEntry.Unfocused += (_, _) =>
		{
			if (!row.Applying && !_suppressEntryCommit)
				row.Commit?.Invoke();
		};
		var doubleTap = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
		doubleTap.Tapped += async (_, _) =>
		{
			if (row.Item is null) return;
			bool delete = await _page.DisplayAlert("删除道具", $"删除 {Names.ItemDisplayName(_bagSave, row.Item.Index)} ×{row.Item.Count}？", "删除", "取消");
			if (delete)
				SetCount(row, 0);
		};
		card.GestureRecognizers.Add(doubleTap);
		_rowPool.Add(row);
		return row;
	}

	private void UpdateRow(BagRow row, InventoryPouch pouch, int slotIndex)
	{
		var item = pouch.Items[slotIndex];
		row.Pouch = pouch;
		row.Item = item;
		row.BagRef = _bag;
		if (!row.Card.IsVisible)
			row.Card.IsVisible = true;
		string name = Names.ItemDisplayName(_bagSave, item.Index);
		if (row.Name.Text != name)
			row.Name.Text = name;
		string count = item.Count.ToString();
		if (row.CountEntry.Text != count)
			row.CountEntry.Text = count;
		if (row.ItemId != item.Index)
		{
			row.ItemId = item.Index;
			// Reuse the row's Image: swapping in a fresh Image per
			// pocket switch re-decoded every icon and flashed blank.
			Ui.SetItemSprite(row.Sprite, item.Index);
		}
	}

	private void SetCount(BagRow row, int count)
	{
		var item = row.Item;
		var pouch = row.Pouch;
		var bag = row.BagRef;
		if (row.Applying || item is null || pouch is null || bag is null
			|| !ReferenceEquals(bag, _bag))
			return;
		row.Applying = true;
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
				row.Card.IsVisible = false;
				row.Item = null;
				row.ItemId = -1;
				return;
			}
			item.Count = count;
			Persist();
			row.CountEntry.Text = item.Count.ToString();
		}
		catch (Exception ex)
		{
			item.Index = oldIndex;
			item.Count = oldCount;
			try { row.CountEntry.Text = oldCount.ToString(); } catch { }
			_ = _page.DisplayAlert("数量保存失败", ex.Message, "好");
		}
		finally
		{
			row.Applying = false;
		}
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

		// Same obtainable-in-this-version, variant-deduped list as
		// 一键添加所有道具 (GetItems alone includes unobtainable IDs).
		var legalIds = Names.LegalBagItems(Bag, _pouch,
			_bagSave?.Version ?? GameVersion.Any, (byte)(_bagSave?.Gender ?? 0));
		var items = legalIds
			.Where(id => id > 0 && id < Names.Zh.itemlist.Length && !string.IsNullOrEmpty(Names.Zh.itemlist[id]))
			.Select(id => new PickerItem(id, Names.ItemDisplayName(_bagSave, id), $"#{id}", ItemId: id))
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

	/// <summary>Ask the one-click quantity (default 995); null = cancelled.</summary>
	private async Task<int?> PromptAddQuantityAsync(string title)
	{
		var input = await _page.DisplayPromptAsync(title,
			"每种道具添加的数量（上限不足的按上限，如重要道具/招式学习器/超级石为 1）：",
			"添加", "取消", initialValue: AddAllQuantity.ToString(),
			maxLength: 6, keyboard: Keyboard.Numeric);
		if (input is null)
			return null;
		if (!int.TryParse(input.Trim(), out var qty) || qty <= 0)
		{
			await _page.DisplayAlert(title, "数量请输入大于 0 的整数。", "好");
			return null;
		}
		return Math.Clamp(qty, 1, 999999);
	}

	private async Task AddCategoryItemsAsync()
	{
		EnsureInitialized();
		Ui.Haptic();
		if (_showDonuts)
		{
			await _page.DisplayAlert("一键添加本类",
				"甜甜圈不是道具分类，请先切换到精灵球/道具/树果等分类再一键添加。", "好");
			return;
		}
		var category = PouchNames.GetValueOrDefault(_pouch, _pouch.ToString());
		var quantity = await PromptAddQuantityAsync($"一键添加「{category}」");
		if (quantity is null)
			return;
		await AddItemsCoreAsync(_pouch, quantity.Value,
			$"一键添加「{category}」");
	}

	private async Task AddAllItemsAsync()
	{
		EnsureInitialized();
		Ui.Haptic();
		var quantity = await PromptAddQuantityAsync("一键添加所有道具");
		if (quantity is null)
			return;
		await AddItemsCoreAsync(null, quantity.Value, "一键添加所有道具");
	}

	/// <summary>
	/// One-click add: a single category (pouch) when
	/// <paramref name="onlyPouch"/> is set, otherwise every pouch.
	/// Only items legally obtainable in this version, variant-deduped,
	/// at the user-chosen quantity clamped per item max.
	/// </summary>
	private async Task AddItemsCoreAsync(InventoryType? onlyPouch,
		int quantity, string title)
	{
		_addAllButton.IsEnabled = false;
		_addCategoryButton.IsEnabled = false;
		_deleteAllButton.IsEnabled = false;
			_deleteCategoryButton.IsEnabled = false;
		var busyButton = onlyPouch is null ? _addAllButton : _addCategoryButton;
		var busyText = busyButton.Text;
		busyButton.Text = "添加中…";
		_list.IsEnabled = false;
		try
		{
			FlushPendingEdit();
			var bag = Bag;
			var (pouches, _, errors) = await Task.Run(() =>
				Names.AddAllItems(bag,
					_bagSave?.Version ?? GameVersion.Any,
					(byte)(_bagSave?.Gender ?? 0), onlyPouch, quantity));
			Persist();

			_showDonuts = false;
			ClearSearch();
			InvalidateBag();
			RefreshPouches();
			RefreshList();
			int total = 0;
			try
			{
				total = onlyPouch is { } only
					? Bag.GetPouch(only).Count
					: Bag.Pouches.Sum(p => p.Count);
			}
			catch { }
			await _page.DisplayAlert(title,
				$"完成：{(onlyPouch is null ? $"{pouches} 个口袋共 " : "本类共 ")}{total} 种道具，数量 {quantity}（上限不足的按上限）。{(errors > 0 ? $"（{errors} 个口袋处理失败，已跳过）" : "")}",
				"好");
		}
		catch (Exception ex)
		{
			await _page.DisplayAlert("添加失败", ex.Message, "好");
		}
		finally
		{
			_addAllButton.IsEnabled = true;
			_addCategoryButton.IsEnabled = true;
			_deleteAllButton.IsEnabled = true;
			_deleteCategoryButton.IsEnabled = true;
			busyButton.Text = busyText;
			RefreshPouches();
			_list.IsEnabled = true;
		}
	}

	private async Task DeleteCategoryItemsAsync()
	{
		EnsureInitialized();
		Ui.Haptic();
		if (_showDonuts)
		{
			await _page.DisplayAlert("一键删除本类",
				"甜甜圈不是道具分类，请先切换到精灵球/道具/树果等分类再一键删除（甜甜圈在下方编辑器里清空）。", "好");
			return;
		}
		var category = PouchNames.GetValueOrDefault(_pouch, _pouch.ToString());
		bool go = await _page.DisplayAlert($"一键删除「{category}」",
			$"删除「{category}」口袋的全部道具，其他口袋不动。此操作无法撤销，继续吗？",
			"删除本类", "取消");
		if (!go)
			return;
		_addAllButton.IsEnabled = false;
		_addCategoryButton.IsEnabled = false;
		_deleteAllButton.IsEnabled = false;
		_deleteCategoryButton.IsEnabled = false;
		var busyText = _deleteCategoryButton.Text;
		_deleteCategoryButton.Text = "删除中…";
		_list.IsEnabled = false;
		try
		{
			FlushPendingEdit();
			var pouch = Bag.Pouches.FirstOrDefault(x => x.Type == _pouch);
			int removed = pouch?.Count ?? 0;
			pouch?.RemoveAll();
			Persist();
			ClearSearch();
			InvalidateBag();
			RefreshPouches();
			RefreshList();
			await _page.DisplayAlert($"一键删除「{category}」",
				$"完成：已删除「{category}」{removed} 种道具。", "好");
		}
		catch (Exception ex)
		{
			await _page.DisplayAlert("删除失败", ex.Message, "好");
		}
		finally
		{
			_addAllButton.IsEnabled = true;
			_addCategoryButton.IsEnabled = true;
			_deleteAllButton.IsEnabled = true;
			_deleteCategoryButton.IsEnabled = true;
			_deleteCategoryButton.Text = busyText;
			RefreshPouches();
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
		_addCategoryButton.IsEnabled = false;
		_deleteAllButton.IsEnabled = false;
			_deleteCategoryButton.IsEnabled = false;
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
			_addCategoryButton.IsEnabled = true;
			_deleteAllButton.IsEnabled = true;
			_deleteCategoryButton.IsEnabled = true;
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
/// 图鉴编辑： split by regional / DLC dex sections (tabs, e.g. SV
/// 帕底亚/北上乡/蓝莓学园/其他, SwSh 伽勒尔/铠之孤岛/王冠雪原/其他;
/// 其他 = HOME/previous-gen species in no regional dex, national
/// order; 全国 last where the game has one) with regional
/// numbering (#001 format) and order, per-section counts, 一键完成本图鉴
/// + 获得全部图鉴, and real writes to the save's dex flags —
/// seen/caught/shiny seen per species (green when active), tap a row
/// to multi-select it (whole-row red border) + batch modify.
/// 锁闪 species (no legitimate shiny up to this game) cannot gain
/// shiny-seen from one-click or the manual 闪 toggle. 清空图鉴
/// clears every state including shiny-seen. The list is a native
/// CollectionView with cell recycling: section switches and fast
/// scrolling only build/update the visible rows, never hundreds of
/// cards at once (the old ScrollView + append-60-cards design
/// stuttered on switch and on long scrolls).
/// Gender/form/language flags are written by each generation's own
/// entry-all logic (see Names.SetDexFlags).
/// </summary>
public sealed class PokedexEditorPage : ContentPage
{
	private readonly VerticalStackLayout _header = Ui.PageLayout();
	private readonly VerticalStackLayout _tools = new() { Spacing = 8 };
	private bool _toolsExpanded;
	private readonly CollectionView _list;
	private readonly Entry _search;
	private readonly HashSet<(ushort Species, byte Form)> _selected = [];
	private int _filter; // 0 all, 1 unseen, 2 uncaught, 3 selected
	private int _sectionIndex;
	private bool _completeShiny = true;
	private CancellationTokenSource? _searchCts;
	private List<Names.DexSection>? _sections;
	private SaveFile? _sectionsSav;
	private List<Names.DexEntry> _filtered = [];
	private Label? _countsLabel;
	private Label? _sectionLabel;
	private Label? _listLabel;
	private readonly List<TapButton> _sectionChips = [];
	private readonly List<TapButton> _filterChips = [];
	// Recycled cells created so far (~visible window), so bulk ops /
	// select-all refresh only those rows in place.
	private readonly List<DexCell> _cells = [];
	private ContentView? _headerHost;
	private sealed class DexHeaderMarker { }
	private static readonly DexHeaderMarker HeaderMarker = new();
	// Cached dex counts: full scan only on page build / bulk ops;
	// a single 见捕闪 toggle adjusts them by delta (ApplyDexDelta).
	private int _seenTotal, _caughtTotal, _speciesTotal;
	private List<(int Seen, int Caught, int Shiny, int Total)> _sectionCounts = [];
	private List<Dictionary<(ushort, byte), int>> _sectionSpeciesCounts = [];
	private HashSet<ushort> _dexSpeciesSet = [];
	private bool _countsValid;
	private int _chipSectionApplied = -1;

	public PokedexEditorPage()
	{
		Title = "图鉴编辑";
		Ui.ApplyPageTheme(this);
		_search = Ui.Entry("", "搜索种类 / 编号");
		_search.TextChanged += (_, _) =>
		{
			_searchCts?.Cancel();
			var cts = _searchCts = new CancellationTokenSource();
			_ = Task.Run(async () =>
			{
				try
				{
					await Task.Delay(180, cts.Token);
					MainThread.BeginInvokeOnMainThread(() =>
					{
						if (!cts.IsCancellationRequested)
							RefreshList(scrollTop: true);
					});
				}
				catch (TaskCanceledException) { }
			});
		};
		_header.HorizontalOptions = LayoutOptions.Fill;
		_header.VerticalOptions = LayoutOptions.Start;
		_header.Padding = new Thickness(16, 12, 16, 8);
		_header.Spacing = 8;
		_list = new CollectionView
		{
			SelectionMode = SelectionMode.None,
			// Fixed row height (DexCell card) + no item spacing:
			// iOS never re-measures rows mid-scroll/switch, which
			// was part of the flicker.
			ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical)
				{ ItemSpacing = 0 },
			ItemTemplate = new DexTemplateSelector(this),
		};
		// Whole-page scroll: the header is the FIRST ITEM of the
		// list (not a supplementary header, not a fixed sibling),
		// so swiping from the expanded 一键/批量 panel scrolls the
		// whole page into the dex rows instead of leaving only a
		// small strip of rows visible under a fixed header. As a
		// real item it is measured in flow — it cannot be sized
		// ~0/overlapped or scrolled past on section switches the
		// way the supplementary header was; scroll-top lands on it.
		Content = _list;
		Refresh();
		// Warm shiny-lock cache + neighbouring sections' sprites off
		// the UI thread; refresh visible rows once locks are known so
		// 锁闪 闪 buttons disable without any tap-time search.
		var sav = Sav;
		_ = Names.PreloadDexShinyAvailability(sav).ContinueWith(_ =>
			MainThread.BeginInvokeOnMainThread(() => RefreshRenderedRows()));
		PreloadSectionSprites();
	}

	private SaveFile Sav => SaveSession.EnsureLoaded();

	private List<Names.DexSection> Sections
	{
		get
		{
			var sav = Sav;
			if (_sections is null || !ReferenceEquals(_sectionsSav, sav))
			{
				_sections = Names.DexSections(sav);
				_sectionsSav = sav;
				_sectionIndex = Math.Clamp(_sectionIndex, 0, Math.Max(0, _sections.Count - 1));
			}
			return _sections;
		}
	}

	private Names.DexSection CurrentSection => Sections[_sectionIndex];

	private void PreloadSectionSprites()
	{
		try
		{
			var items = new List<(ushort, bool, byte)>();
			for (int i = 0; i < Sections.Count; i++)
			{
				int take = i == _sectionIndex ? 48 : 36;
				foreach (var entry in Sections[i].Entries.Take(take))
					items.Add((entry.Species,
						Names.GetDexState(Sav, entry.Species, entry.Form).ShinySeen, entry.Form));
			}
			Ui.PreloadPokemonSprites(items, delayMs: 150);
		}
		catch { /* preload only */ }
	}

	private static Label WrapLabel(string text, double size, bool bold = false,
		(Color, Color)? color = null)
	{
		var label = Ui.Label(text, size, bold, color);
		label.LineBreakMode = LineBreakMode.WordWrap;
		return label;
	}

	private void Refresh()
	{
		_header.Children.Clear();
		_tools.Children.Clear();
		_sectionChips.Clear();
		_filterChips.Clear();
		_chipSectionApplied = -1;
		var sav = Sav;
		var titleRow = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Auto),
			},
			ColumnSpacing = 8,
		};
		var title = Ui.Label("图鉴编辑", 24, bold: true);
		title.VerticalOptions = LayoutOptions.Center;
		titleRow.Add(title, 0, 0);
		// 一键/批量 controls live in a collapsible panel so the
		// fixed header stays compact and the list keeps most of
		// the screen; expanding only pushes the list down.
		var toolsToggle = Ui.TapButton(
			_toolsExpanded ? "一键 / 批量 ▾" : "一键 / 批量 ▸", small: true);
		toolsToggle.Clicked += (_, _) =>
		{
			_toolsExpanded = !_toolsExpanded;
			_tools.IsVisible = _toolsExpanded;
			toolsToggle.Text = _toolsExpanded ? "一键 / 批量 ▾" : "一键 / 批量 ▸";
			// Header is list item 0: re-measure its cell height so
			// expanding pushes rows down instead of overlapping.
			Dispatcher.Dispatch(() =>
			{
				if (_headerHost is null)
					return;
				double width = _list.Width > 0 ? _list.Width : 390;
				_headerHost.HeightRequest =
					_header.Measure(width, double.PositiveInfinity).Height;
			});
		};
		titleRow.Add(toolsToggle, 1, 0);
		_header.Add(titleRow);
		if (!sav.HasPokeDex)
		{
			_header.Add(Ui.Label("此版本没有图鉴数据。", 15, color: Ui.Sub));
			_list.ItemsSource = new List<object> { HeaderMarker };
			return;
		}
		_countsLabel = WrapLabel("", 14, color: Ui.Sub);
		// Reserve two lines: count text must never grow the
		// header after it has been measured (overlap guard).
		_countsLabel.MinimumHeightRequest = 20;
		_header.Add(_countsLabel);

		// Regional / DLC dex tabs (horizontal scroll, no scrollbar):
		// name + caught/total per section.
		var tabs = new HorizontalStackLayout { Spacing = 8 };
		for (int i = 0; i < Sections.Count; i++)
		{
			int captured = i;
			var chip = Ui.Chip(Sections[i].Name, i == _sectionIndex);
			chip.Clicked += (_, _) =>
			{
				if (_sectionIndex == captured)
					return;
				_sectionIndex = captured;
				UpdateCountsLabels();
				RefreshList(scrollTop: true);
				PreloadSectionSprites();
			};
			_sectionChips.Add(chip);
			tabs.Add(chip);
		}
		_header.Add(new ScrollView
		{
			Orientation = ScrollOrientation.Horizontal,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
			Content = tabs,
		});
		// Counts wrap to a second line instead of truncating
		// （闪光见过 10… was unreadable).
		_sectionLabel = WrapLabel("", 14, bold: true);
		_sectionLabel.MinimumHeightRequest = 20;
		_header.Add(_sectionLabel);
		_tools.Add(WrapLabel(
			Names.GetDexState(sav, CurrentSection.Entries.FirstOrDefault()?.Species ?? 1).Note,
			12, color: Ui.Sub));
		RefreshCounts();

		var shinySwitch = new Switch { IsToggled = _completeShiny, OnColor = Ui.Accent };
		shinySwitch.Toggled += (_, e) => _completeShiny = e.Value;
		_tools.Add(Ui.Row("一键完成含闪光（锁闪除外）", shinySwitch));

		// 2x2: left = this dex complete/clear, right = all complete/clear.
		var bulk = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Star),
			},
			ColumnSpacing = 8,
			RowSpacing = 8,
		};
		var completeSection = Ui.TapButton("完成本图鉴", primary: true, small: true);
		completeSection.Clicked += async (_, _) =>
		{
			var section = CurrentSection;
			bool go = await DisplayAlert($"完成{section.Name}图鉴",
				$"将{section.Name}图鉴全部 {section.Entries.Count} 种写为见过+捕获（性别/形态/语言一并写入{(_completeShiny ? "，含闪光见过，锁闪的种类不给闪光" : "")}）。继续吗？",
				"完成本图鉴", "取消");
			if (!go)
				return;
			completeSection.IsEnabled = false;
			completeSection.Text = "写入中…";
			var message = await Task.Run(() => Names.CompleteDexSection(Sav, section, _completeShiny));
			SaveSession.Edited = true;
			completeSection.IsEnabled = true;
			completeSection.Text = "完成本图鉴";
			RefreshCounts();
			RefreshRowsAfterBulk();
			await DisplayAlert($"完成{section.Name}图鉴", message, "好");
		};
		bulk.Add(completeSection, 0, 0);
		var complete = Ui.TapButton("获得全部图鉴", small: true);
		complete.Clicked += async (_, _) =>
		{
			bool go = await DisplayAlert("获得全部图鉴",
				$"将本作全部种类写为见过+捕获（性别/形态/语言一并写入{(_completeShiny ? "，含闪光见过，锁闪的种类不给闪光" : "")}）。继续吗？",
				"获得全部", "取消");
			if (!go)
				return;
			complete.IsEnabled = false;
			complete.Text = "写入中…";
			var message = await Task.Run(() => Names.CompleteDex(Sav, _completeShiny));
			SaveSession.Edited = true;
			complete.IsEnabled = true;
			complete.Text = "获得全部图鉴";
			RefreshCounts();
			RefreshRowsAfterBulk();
			await DisplayAlert("获得全部图鉴", message, "好");
		};
		bulk.Add(complete, 1, 0);
		var clear = Ui.TapButton("清空全部图鉴", small: true);
		clear.Clicked += async (_, _) =>
		{
			if (!await DisplayAlert("清空全部图鉴",
				"清空全部见过/捕获/闪光见过及性别/形态/语言标记，图鉴回到未见过状态（拥有的宝可梦不受影响）。继续吗？",
				"清空", "取消"))
				return;
			clear.IsEnabled = false;
			clear.Text = "清空中…";
			var message = await Task.Run(() => Names.ClearDex(Sav));
			SaveSession.Edited = true;
			_selected.Clear();
			clear.IsEnabled = true;
			clear.Text = "清空全部图鉴";
			RefreshCounts();
			RefreshRowsAfterBulk();
			await DisplayAlert("清空全部图鉴", message, "好");
		};
		bulk.Add(clear, 1, 1);
		// 清空本图鉴 only when the game has several dex sections
		// (single-dex games like LGPE don't need it).
		if (Sections.Count > 1)
		{
			var clearSection = Ui.TapButton("清空本图鉴", small: true);
			clearSection.Clicked += async (_, _) =>
			{
				var section = CurrentSection;
				if (!await DisplayAlert($"清空{section.Name}图鉴",
					$"清空{section.Name}图鉴全部 {section.Entries.Count} 种的见过/捕获/闪光见过及性别/形态/语言标记（与其他图鉴共有的种类会同步清空）。继续吗？",
					"清空本图鉴", "取消"))
					return;
				clearSection.IsEnabled = false;
				clearSection.Text = "清空中…";
				var message = await Task.Run(() => Names.ClearDexSection(Sav, section));
				SaveSession.Edited = true;
				clearSection.IsEnabled = true;
				clearSection.Text = "清空本图鉴";
				RefreshCounts();
				RefreshRowsAfterBulk();
				await DisplayAlert($"清空{section.Name}图鉴", message, "好");
			};
			bulk.Add(clearSection, 0, 1);
		}
		_tools.Add(bulk);

		_header.Add(_search);
		var filterRow = new HorizontalStackLayout { Spacing = 8 };
		string[] filters = ["全部", "未见过", "未捕获", "已选"];
		for (int f = 0; f < filters.Length; f++)
		{
			int captured = f;
			var chip = Ui.Chip(filters[f], _filter == f);
			chip.Clicked += (_, _) =>
			{
				if (_filter == captured)
					return;
				_filter = captured;
				for (int i = 0; i < _filterChips.Count; i++)
					Ui.SetChipSelected(_filterChips[i], i == _filter);
				RefreshList(scrollTop: true);
			};
			_filterChips.Add(chip);
			filterRow.Add(chip);
		}
		_header.Add(filterRow);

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
			foreach (var entry in _filtered)
				_selected.Add((entry.Species, entry.Form));
			RefreshRenderedSelection();
			UpdateCountsLabels();
		};
		selectRow.Add(selectAll, 0, 0);
		var selectNone = Ui.Button("取消全选", small: true);
		selectNone.Clicked += (_, _) =>
		{
			_selected.Clear();
			RefreshRenderedSelection();
			UpdateCountsLabels();
		};
		selectRow.Add(selectNone, 1, 0);
		_tools.Add(selectRow);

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
		void AddBatch(int col, string label, bool? seenV, bool? caughtV, bool? shinyV, bool? alphaV = null)
		{
			var button = Ui.Button(label, small: true);
			button.Clicked += async (_, _) =>
			{
				if (_selected.Count == 0)
				{
					await DisplayAlert("批量修改", "先点整行选中种类（或全选）。", "好");
					return;
				}
				var targets = _selected.Select(x => new Names.DexEntry(x.Species, x.Species, x.Form)).ToList();
				button.IsEnabled = false;
				var message = await Task.Run(() =>
					Names.SetDexBatch(Sav, targets, seenV, caughtV, shinyV, alphaV));
				SaveSession.Edited = true;
				button.IsEnabled = true;
				RefreshCounts();
				if (_filter is 1 or 2)
					RefreshList(scrollTop: false);
				else
					RefreshRenderedRows(targets);
				await DisplayAlert("批量修改", message, "好");
			};
			batchRow.Add(button, col, 0);
		}
		AddBatch(0, "见过", true, null, null);
		AddBatch(1, "捕获", null, true, null);
		AddBatch(2, "闪光", true, null, true);
		AddBatch(3, "清除选中", false, false, false, alphaV: false);
		_tools.Add(batchRow);
		if (sav is SAV8LA or SAV9ZA)
		{
			var alphaRow = new Grid
			{
				ColumnDefinitions =
				{
					new ColumnDefinition(GridLength.Star),
					new ColumnDefinition(GridLength.Star),
				},
				ColumnSpacing = 8,
			};
			// Reuse batch logic via a second row built the same way.
			void AddAlphaBatch(int col, string label, bool alphaV)
			{
				var button = Ui.Button(label, small: true);
				button.Clicked += async (_, _) =>
				{
					if (_selected.Count == 0)
					{
						await DisplayAlert("批量修改", "先点整行选中种类（或全选）。", "好");
						return;
					}
					var targets = _selected.Select(x =>
						new Names.DexEntry(x.Species, x.Species, x.Form)).ToList();
					button.IsEnabled = false;
					var message = await Task.Run(() =>
						Names.SetDexBatch(Sav, targets, null, null, null, alphaV));
					SaveSession.Edited = true;
					button.IsEnabled = true;
					RefreshCounts();
					RefreshRenderedRows(targets);
					await DisplayAlert("批量修改", message, "好");
				};
				alphaRow.Add(button, col, 0);
			}
			AddAlphaBatch(0, "头目", true);
			AddAlphaBatch(1, "清除头目", false);
			_tools.Add(alphaRow);
		}

		_listLabel = WrapLabel("", 13, color: Ui.Sub);
		_listLabel.MinimumHeightRequest = 36;
		_tools.Add(_listLabel);
		_tools.IsVisible = _toolsExpanded;
		_header.Add(_tools);
		RefreshList(scrollTop: false);
	}

	/// <summary>
	/// Full dex-count scan into the cache + label update. Only on page
	/// build and bulk ops; single-row taps/toggles go through
	/// UpdateCountsLabels / ApplyDexDelta with no scan and no rebuild.
	/// </summary>
	private void RefreshCounts()
	{
		var sav = Sav;
		var all = Names.DexSpecies(sav);
		_dexSpeciesSet = new HashSet<ushort>(all);
		_speciesTotal = all.Count;
		_seenTotal = 0;
		_caughtTotal = 0;
		var states = new Dictionary<(ushort, byte), Names.DexState>();
		foreach (var sp in all)
		{
			var st = Names.GetDexState(sav, sp);
			if (st.Seen) _seenTotal++;
			if (st.Caught) _caughtTotal++;
		}
		_sectionCounts = [];
		_sectionSpeciesCounts = [];
		foreach (var section in Sections)
		{
			int seen = 0, caught = 0, shiny = 0;
			foreach (var entry in section.Entries)
			{
				var key = (entry.Species, entry.Form);
				if (!states.TryGetValue(key, out var st))
					states[key] = st = Names.GetDexState(sav, entry.Species, entry.Form);
				if (st.Seen) seen++;
				if (st.Caught) caught++;
				if (st.ShinySeen) shiny++;
			}
			_sectionCounts.Add((seen, caught, shiny, section.Entries.Count));
			var map = new Dictionary<(ushort, byte), int>();
			foreach (var entry in section.Entries)
			{
				var key = (entry.Species, entry.Form);
				map[key] = map.GetValueOrDefault(key) + 1;
			}
			_sectionSpeciesCounts.Add(map);
		}
		_countsValid = true;
		UpdateCountsLabels();
	}

	private static void SetLabelText(Label? label, string text)
	{
		if (label is not null && label.Text != text)
			label.Text = text;
	}

	/// <summary>Re-render header/tab/section counts from cache only.</summary>
	private void UpdateCountsLabels()
	{
		if (!_countsValid)
			return;
		var sav = Sav;
		SetLabelText(_countsLabel,
			$"{Names.VersionName(sav.Version)} · 见 {_seenTotal}/{_speciesTotal} · 捕 {_caughtTotal}/{_speciesTotal} · 已选 {_selected.Count}");
		for (int i = 0; i < Sections.Count && i < _sectionChips.Count
			&& i < _sectionCounts.Count; i++)
		{
			string text = $"{Sections[i].Name} {_sectionCounts[i].Caught}/{_sectionCounts[i].Total}";
			if (_sectionChips[i].Text != text)
				_sectionChips[i].Text = text;
		}
		if (_chipSectionApplied != _sectionIndex)
		{
			for (int i = 0; i < _sectionChips.Count; i++)
				Ui.SetChipSelected(_sectionChips[i], i == _sectionIndex);
			_chipSectionApplied = _sectionIndex;
		}
		if (_sectionIndex < _sectionCounts.Count)
		{
			var c = _sectionCounts[_sectionIndex];
			SetLabelText(_sectionLabel,
				$"{CurrentSection.Name}：见 {c.Seen}/{c.Total} · 捕 {c.Caught}/{c.Total}"
				+ (sav.Generation >= 5 ? $" · 闪 {c.Shiny}/{c.Total}" : ""));
		}
	}

	/// <summary>
	/// Adjust cached counts for one species' flag change (a species
	/// shared by several sections counts in each, like the save's
	/// single flag set does). No species scan, no list rebuild.
	/// </summary>
	private void ApplyDexDelta(ushort species, byte form, Names.DexState before, Names.DexState after)
	{
		if (!_countsValid)
		{
			RefreshCounts();
			return;
		}
		int dSeen = (after.Seen ? 1 : 0) - (before.Seen ? 1 : 0);
		int dCaught = (after.Caught ? 1 : 0) - (before.Caught ? 1 : 0);
		int dShiny = (after.ShinySeen ? 1 : 0) - (before.ShinySeen ? 1 : 0);
		if (dSeen == 0 && dCaught == 0 && dShiny == 0)
			return;
		if (form == 0 && _dexSpeciesSet.Contains(species))
		{
			_seenTotal += dSeen;
			_caughtTotal += dCaught;
		}
		for (int i = 0; i < _sectionSpeciesCounts.Count; i++)
		{
			if (!_sectionSpeciesCounts[i].TryGetValue((species, form), out int n))
				continue;
			var c = _sectionCounts[i];
			_sectionCounts[i] = (c.Seen + dSeen * n, c.Caught + dCaught * n,
				c.Shiny + dShiny * n, c.Total);
		}
		UpdateCountsLabels();
	}

	private void RefreshRenderedRows(IEnumerable<Names.DexEntry>? entries = null)
	{
		if (entries is null)
		{
			foreach (var cell in _cells)
				cell.Refresh();
		}
		else
		{
			var set = entries.Select(e => (e.Species, e.Form)).ToHashSet();
			foreach (var cell in _cells)
				if (set.Contains((cell.Species, cell.Form)))
					cell.Refresh();
		}
	}

	private void RefreshRenderedSelection()
	{
		foreach (var cell in _cells)
			cell.RefreshSelection();
	}

	/// <summary>
	/// After a bulk dex write: refresh visible rows in place; under
	/// 未见过/未捕获 the filter membership itself changed, so only
	/// then rebind the list.
	/// </summary>
	private void RefreshRowsAfterBulk()
	{
		if (_filter is 1 or 2)
			RefreshList(scrollTop: false);
		else
			RefreshRenderedRows();
	}

	private List<Names.DexEntry> FilteredEntries()
	{
		var sav = Sav;
		var query = (_search.Text ?? "").Trim().TrimStart('#', '0');
		var result = new List<Names.DexEntry>();
		foreach (var entry in CurrentSection.Entries)
		{
			if (query.Length > 0
				&& !Names.Species(entry.Species).Contains(query, StringComparison.OrdinalIgnoreCase)
				&& !Names.FormName(entry.Species, entry.Form, sav.Context).Contains(query, StringComparison.OrdinalIgnoreCase)
				&& entry.Number.ToString() != query
				&& entry.Species.ToString() != query)
				continue;
			if (_filter == 3 && !_selected.Contains((entry.Species, entry.Form)))
				continue;
			if (_filter is 1 or 2)
			{
				var st = Names.GetDexState(sav, entry.Species, entry.Form);
				if (_filter == 1 && st.Seen)
					continue;
				if (_filter == 2 && st.Caught)
					continue;
			}
			result.Add(entry);
		}
		return result;
	}

	private void RefreshList(bool scrollTop)
	{
		if (!Sav.HasPokeDex)
			return;
		_filtered = FilteredEntries();
		SetLabelText(_listLabel,
			$"{CurrentSection.Name}共 {_filtered.Count} 条（点行多选，点见/捕/闪{(Sav is SAV8LA or SAV9ZA ? "/头" : "")}写入）");
		// Native recycling: only the visible window of cells is
		// created/rebound, however long the section is. Header is
		// item 0 so the whole page scrolls as one.
		var items = new List<object>(_filtered.Count + 1) { HeaderMarker };
		items.AddRange(_filtered);
		_list.ItemsSource = items;
		if (scrollTop)
		{
			ScrollListToTop();
			// Again after layout: an ItemsSource swap can restore
			// the old offset during the native layout pass.
			Dispatcher.Dispatch(ScrollListToTop);
		}
	}

	/// <summary>
	/// Scroll back to the very top: item 0 is the header, so a
	/// section/filter switch lands on the header, never past it.
	/// </summary>
	private void ScrollListToTop()
	{
		try
		{
#if IOS
			if (_list.Handler?.PlatformView is UICollectionView cv)
			{
				cv.SetContentOffset(
					new CGPoint(-cv.ContentInset.Left, -cv.ContentInset.Top), false);
				return;
			}
#endif
			_list.ScrollTo(0, position: ScrollToPosition.Start, animate: false);
		}
		catch { /* list not laid out yet */ }
	}

	/// <summary>
	/// One recycled dex row. Created once by the CollectionView and
	/// rebound to a new entry on scroll/section switch; updates touch
	/// only what changed and never swap the sprite Image control
	/// (a fresh Image re-decodes and flashes white).
	/// </summary>
	private sealed class DexTemplateSelector : DataTemplateSelector
	{
		private readonly PokedexEditorPage _page;
		private readonly DataTemplate _headerTemplate;
		private readonly DataTemplate _entryTemplate;
		public DexTemplateSelector(PokedexEditorPage page)
		{
			_page = page;
			_headerTemplate = new DataTemplate(() =>
			{
				if (_page._header.Parent is ContentView old)
					old.Content = null;
				var host = new ContentView { Content = _page._header };
				_page._headerHost = host;
				return host;
			});
			_entryTemplate = new DataTemplate(() =>
			{
				var cell = new DexCell(_page);
				_page._cells.Add(cell);
				return cell.View;
			});
		}
		protected override DataTemplate OnSelectTemplate(object item, BindableObject container)
			=> item is DexHeaderMarker ? _headerTemplate : _entryTemplate;
	}

	private sealed class DexCell
	{
		private readonly PokedexEditorPage _page;
		private readonly Border _card;
		private readonly Grid _grid;
		private readonly Image _sprite;
		private readonly Label _title;
		private readonly HorizontalStackLayout _buttons;
		private readonly TapButton _seenChip;
		private readonly TapButton _caughtChip;
		private readonly TapButton _shinyChip;
		private readonly TapButton _alphaChip;
		private bool _lastSeen, _lastCaught, _lastShiny, _lastAlpha, _spriteShiny;
		private bool? _lastSelected, _lastShinyVisible, _lastShinyEnabled,
			_lastAlphaVisible, _lastStorage;

		public View View => _card;
		public ushort Species { get; private set; }
		public byte Form { get; private set; }

		public DexCell(PokedexEditorPage page)
		{
			_page = page;
			_grid = new Grid
			{
				ColumnDefinitions =
				{
					new ColumnDefinition(GridLength.Auto),
					new ColumnDefinition(GridLength.Star),
					new ColumnDefinition(GridLength.Auto),
				},
				ColumnSpacing = 10,
			};
			_sprite = Ui.PokemonSprite(25, false, 44);
			_grid.Add(_sprite, 0, 0);
			_title = Ui.Label("", 15);
			_title.LineBreakMode = LineBreakMode.TailTruncation;
			_title.VerticalOptions = LayoutOptions.Center;
			_title.VerticalTextAlignment = TextAlignment.Center;
			_grid.Add(_title, 1, 0);
			_buttons = new HorizontalStackLayout
			{
				Spacing = 6,
				VerticalOptions = LayoutOptions.Center,
			};
			_seenChip = Ui.Chip("见", false);
			_caughtChip = Ui.Chip("捕", false);
			_shinyChip = Ui.Chip("闪", false);
			_alphaChip = Ui.Chip("头", false);
			_buttons.Add(_seenChip);
			_buttons.Add(_caughtChip);
			_buttons.Add(_shinyChip);
			_buttons.Add(_alphaChip);
			_grid.Add(_buttons, 2, 0);
			_card = Ui.CardView(_grid, 10);
			_card.Margin = new Thickness(16, 4);
			// Fixed height: recycled rows never change size on
			// bind/scroll, so the list cannot jump or flicker.
			_card.HeightRequest = 66;
			// Constant thickness, color only on select/deselect:
			// changing StrokeThickness relayouts the list (flicker).
			_card.StrokeThickness = 2;
			_card.BindingContextChanged += (_, _) =>
			{
				if (_card.BindingContext is Names.DexEntry entry)
					Bind(entry);
			};

			var tap = new TapGestureRecognizer();
			tap.Tapped += (_, e) =>
			{
				if (Species == 0)
					return;
				var pos = e.GetPosition(_card);
				if (pos is { } p && _buttons.Width > 0
					&& p.X >= _grid.Bounds.X + _buttons.Bounds.X - 6
					&& p.Y >= _grid.Bounds.Y + _buttons.Bounds.Y - 6
					&& p.Y <= _grid.Bounds.Y + _buttons.Bounds.Y + _buttons.Height + 6)
					return;
				if (!_page._selected.Remove((Species, Form)))
					_page._selected.Add((Species, Form));
				RefreshSelection();
				_page.UpdateCountsLabels();
			};
			_card.GestureRecognizers.Add(tap);
			_seenChip.Clicked += (_, _) => Toggle(!_lastSeen, null, null);
			_caughtChip.Clicked += (_, _) => Toggle(null, !_lastCaught, null);
			_shinyChip.Clicked += (_, _) => Toggle(null, null, !_lastShiny);
			_alphaChip.Clicked += (_, _) => Toggle(null, null, null, !_lastAlpha);
			_shinyChip.Pressed += (_, _) =>
			{
				if (Species != 0)
					Ui.PreloadPokemonSprites([(Species, !_spriteShiny, Form)], delayMs: 0);
			};
		}

		private void Bind(Names.DexEntry entry)
		{
			Species = entry.Species;
			Form = entry.Form;
			string formLabel = Form != 0
				? $"（{Names.FormName(Species, Form, _page.Sav.Context)}）" : "";
			_title.Text = $"#{entry.Number:000} {Names.Species(Species)}{formLabel}";
			_lastSelected = null;
			_lastShinyVisible = null;
			_lastShinyEnabled = null;
			_lastAlphaVisible = null;
			_lastStorage = null;
			var st = Names.GetDexState(_page.Sav, Species, Form);
			// Force chip/sprite state for the new species even when
			// the booleans happen to match the recycled row's old one.
			_lastSeen = !st.Seen;
			_lastCaught = !st.Caught;
			_lastShiny = !st.ShinySeen;
			_lastAlpha = !st.AlphaSeen;
			_spriteShiny = !st.ShinySeen;
			ApplyState(st);
			RefreshSelection();
		}

		public void Refresh()
		{
			if (Species == 0)
				return;
			ApplyState(Names.GetDexState(_page.Sav, Species, Form));
			RefreshSelection();
		}

		private void ApplyState(Names.DexState st)
		{
			if (st.Seen != _lastSeen)
			{
				_lastSeen = st.Seen;
				Ui.SetChipSelected(_seenChip, st.Seen, Ui.Green);
			}
			if (st.Caught != _lastCaught)
			{
				_lastCaught = st.Caught;
				Ui.SetChipSelected(_caughtChip, st.Caught, Ui.Green);
			}
			if (st.ShinySeen != _lastShiny)
			{
				_lastShiny = st.ShinySeen;
				Ui.SetChipSelected(_shinyChip, st.ShinySeen, Ui.Green);
			}
			if (_lastShinyVisible != st.SupportsShiny)
			{
				_lastShinyVisible = st.SupportsShiny;
				_shinyChip.IsVisible = st.SupportsShiny;
			}
			// 锁闪： 闪 cannot be manually selected. Cache-only probe
			// on bind (no search stall); the page refreshes rows once
			// the background preload finishes, and SetDexFlags enforces
			// the lock even before that.
			bool shinyEnabled = st.HasStorage && (!st.SupportsShiny
				|| !Names.TryDexShinyAvailable(_page.Sav, Species, out bool available)
				|| available);
			if (_lastShinyEnabled != shinyEnabled)
			{
				_lastShinyEnabled = shinyEnabled;
				_shinyChip.IsEnabled = shinyEnabled;
				_shinyChip.Opacity = shinyEnabled ? 1 : 0.35;
			}
			if (st.AlphaSeen != _lastAlpha)
			{
				_lastAlpha = st.AlphaSeen;
				Ui.SetChipSelected(_alphaChip, st.AlphaSeen, Ui.Green);
			}
			if (_lastAlphaVisible != st.SupportsAlpha)
			{
				_lastAlphaVisible = st.SupportsAlpha;
				_alphaChip.IsVisible = st.SupportsAlpha;
			}
			if (_lastStorage != st.HasStorage)
			{
				_lastStorage = st.HasStorage;
				// SwSh 其他: no dex storage in this game at all.
				_seenChip.IsEnabled = _caughtChip.IsEnabled = st.HasStorage;
				_alphaChip.IsEnabled = st.HasStorage;
				_title.Opacity = st.HasStorage ? 1 : 0.45;
				if (!st.HasStorage && !_title.Text.Contains("不收录"))
					_title.Text += "（本作图鉴不收录）";
			}
			if (st.ShinySeen != _spriteShiny)
			{
				_spriteShiny = st.ShinySeen;
				Ui.SetPokemonSprite(_sprite, Species, st.ShinySeen, Form);
			}
		}

		public void RefreshSelection()
		{
			if (Species == 0)
				return;
			bool selected = _page._selected.Contains((Species, Form));
			if (_lastSelected == selected)
				return;
			_lastSelected = selected;
			_title.FontAttributes = selected
				? FontAttributes.Bold : FontAttributes.None;
			if (selected)
				_card.Stroke = Ui.Accent;
			else
				_card.Themed(Border.StrokeProperty, Ui.Line);
		}

		private void Toggle(bool? seenV, bool? caughtV, bool? shinyV, bool? alphaV = null)
		{
			if (Species == 0)
				return;
			// Synchronous in-memory flag write on the UI thread, then
			// this row + count delta only.
			var before = Names.GetDexState(_page.Sav, Species, Form);
			Names.SetDexFlags(_page.Sav, Species, seenV, caughtV, shinyV, Form, alphaV);
			SaveSession.Edited = true;
			var after = Names.GetDexState(_page.Sav, Species, Form);
			ApplyState(after);
			_page.ApplyDexDelta(Species, Form, before, after);
		}
	}
}

/// <summary>
/// 插件： AutoMod-style 一键自动合法 (slot picker → Names.AutoLegalize).
/// </summary>
public sealed class PluginsPage : ContentPage
{
	private readonly VerticalStackLayout _layout = Ui.PageLayout();
	private readonly Label _result;

	public PluginsPage()
	{
		Title = "插件";
		Ui.ApplyPageTheme(this);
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

		_layout.Add(Ui.CardView(_result, 12));
		var limits = Ui.Label("限制说明：AutoMod 为尽力修复，不保证所有非法来源都能完全合法。", 12, color: Ui.Sub);
		limits.LineBreakMode = LineBreakMode.WordWrap;
		_layout.Add(limits);
	}
}
