using PKHeX.Core;

namespace PKHeXiOS;

public class EditPage : ContentPage
{
	private readonly SlotRef _slot;
	private readonly PKM _pk;

	private readonly Entry _nickname;
	private readonly Entry _level;
	private readonly Picker _nature;
	private readonly Picker _statAlignment;
	private readonly Picker _ability;
	private readonly List<int> _abilityOptions = new(); // ability IDs; -1 = keep current
	private readonly Entry[] _ivs = new Entry[6];
	private readonly Entry[] _evs = new Entry[6];
	private readonly Entry[] _moves = new Entry[4];
	private readonly Label _legality = Ui.Label("", 14, color: Ui.SubText);

	private static readonly string[] StatNames = { "HP", "攻击", "防御", "特攻", "特防", "速度" };
	// PKM IV/EV property order used below: HP, ATK, DEF, SPA, SPD, SPE

	public EditPage(SlotRef slot)
	{
		_slot = slot;
		_pk = SaveSession.GetSlot(slot);
		Title = Names.Species(_pk.Species);
		BackgroundColor = Ui.Bg;

		_nickname = Ui.Entry(_pk.Nickname, "昵称");
		_level = Ui.Entry(_pk.CurrentLevel.ToString(), "1-100", Keyboard.Numeric);
		_nature = Ui.Picker(Names.Natures, (int)_pk.Nature);
		_statAlignment = Ui.Picker(Names.Natures, (int)_pk.StatAlignment);
		_statAlignment.IsEnabled = _pk.Format >= 8;

		// Ability options from the species' personal data
		var abilityLabels = new List<string>();
		try
		{
			var pi = _pk.PersonalInfo;
			for (int i = 0; i < pi.AbilityCount; i++)
			{
				int id = pi.GetAbilityAtIndex(i);
				if (_abilityOptions.Contains(id))
					continue;
				_abilityOptions.Add(id);
				var kind = i == 0 ? "特性1" : i == 1 ? "特性2" : "隐藏特性";
				abilityLabels.Add($"{Names.Ability(id)}（{kind}）");
			}
		}
		catch { /* fall through to keep-current only */ }

		int abilityIndex = _abilityOptions.IndexOf(_pk.Ability);
		if (abilityIndex < 0)
		{
			_abilityOptions.Insert(0, -1);
			abilityLabels.Insert(0, $"{Names.Ability(_pk.Ability)}（当前）");
			abilityIndex = 0;
		}
		_ability = Ui.Picker(abilityLabels, abilityIndex);

		int[] ivValues = { _pk.IV_HP, _pk.IV_ATK, _pk.IV_DEF, _pk.IV_SPA, _pk.IV_SPD, _pk.IV_SPE };
		int[] evValues = { _pk.EV_HP, _pk.EV_ATK, _pk.EV_DEF, _pk.EV_SPA, _pk.EV_SPD, _pk.EV_SPE };
		for (int i = 0; i < 6; i++)
		{
			_ivs[i] = Ui.Entry(ivValues[i].ToString(), "0-31", Keyboard.Numeric);
			_evs[i] = Ui.Entry(evValues[i].ToString(), "0-252", Keyboard.Numeric);
		}

		ushort[] moveIds = { _pk.Move1, _pk.Move2, _pk.Move3, _pk.Move4 };
		for (int i = 0; i < 4; i++)
			_moves[i] = Ui.Entry(moveIds[i] == 0 ? "" : Names.Move(moveIds[i]), "招式名或ID，留空=无");

		var shiny = _pk.IsShiny ? " · ★闪光" : "";
		var header = Ui.Label(
			$"{Names.Species(_pk.Species)}（#{_pk.Species}）{shiny}\n{_slot.Describe()} · 第 {_pk.Format} 世代格式",
			18, bold: true);

		var checkButton = Ui.Button("检查合法性", Ui.Card);
		checkButton.Clicked += async (_, _) =>
		{
			if (await ApplyAsync())
				ShowLegality();
		};

		var saveButton = Ui.Button("保存修改");
		saveButton.Clicked += async (_, _) =>
		{
			if (!await ApplyAsync())
				return;
			try
			{
				SaveSession.SetSlot(_slot, _pk);
			}
			catch (Exception ex)
			{
				await DisplayAlert("保存失败", ex.Message, "好");
				return;
			}
			await DisplayAlert("已保存", "修改已写入存档（内存中）。回到主页点「导出存档」导出文件。", "好");
			await Navigation.PopAsync();
		};

		var layout = Ui.PageLayout();
		layout.Add(header);
		layout.Add(Field("昵称", _nickname));
		layout.Add(Field("等级", _level));
		layout.Add(Field("性格", _nature));
		if (_pk.Format >= 8)
			layout.Add(Field("能力修正性格（薄荷）", _statAlignment));
		layout.Add(Field("特性", _ability));
		layout.Add(Ui.Label("个体值 IV（0-31）", 15, bold: true));
		layout.Add(StatGrid(_ivs));
		layout.Add(Ui.Label("努力值 EV（每项 0-252，总和 ≤510）", 15, bold: true));
		layout.Add(StatGrid(_evs));
		layout.Add(Ui.Label("招式（填中文名或 ID）", 15, bold: true));
		for (int i = 0; i < 4; i++)
			layout.Add(Field($"招式 {i + 1}", _moves[i]));
		layout.Add(checkButton);
		layout.Add(_legality);
		layout.Add(saveButton);

		Content = new ScrollView { Content = layout };
		ShowLegality();
	}

	private static VerticalStackLayout Field(string label, View control)
	{
		var stack = new VerticalStackLayout { Spacing = 4 };
		stack.Add(Ui.Label(label, 14, color: Ui.SubText));
		stack.Add(control);
		return stack;
	}

	private static Grid StatGrid(Entry[] entries)
	{
		var grid = new Grid { ColumnSpacing = 8, RowSpacing = 4 };
		for (int i = 0; i < 6; i++)
			grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
		grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
		grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
		for (int i = 0; i < 6; i++)
		{
			var label = Ui.Label(StatNames[i], 13, color: Ui.SubText);
			label.HorizontalTextAlignment = TextAlignment.Center;
			grid.Add(label, i, 0);
			entries[i].HorizontalTextAlignment = TextAlignment.Center;
			grid.Add(entries[i], i, 1);
		}
		return grid;
	}

	/// <summary>Apply form values onto the detached PKM object. False = validation failed.</summary>
	private async Task<bool> ApplyAsync()
	{
		try
		{
			if (!int.TryParse(_level.Text, out int level) || level < 1 || level > 100)
			{
				await DisplayAlert("等级无效", "等级必须是 1-100 的整数。", "好");
				return false;
			}

			// Gen1/2 use 0-15 DVs and large Stat Exp instead of IV/EV ranges
			int ivMax = _pk.Format <= 2 ? 15 : 31;
			int evMax = _pk.Format <= 2 ? 65535 : 252;
			var ivs = new int[6];
			var evs = new int[6];
			for (int i = 0; i < 6; i++)
			{
				if (!int.TryParse(_ivs[i].Text, out ivs[i]) || ivs[i] < 0 || ivs[i] > ivMax)
				{
					await DisplayAlert("个体值无效", $"{StatNames[i]} IV 必须是 0-{ivMax}。", "好");
					return false;
				}
				if (!int.TryParse(_evs[i].Text, out evs[i]) || evs[i] < 0 || evs[i] > evMax)
				{
					await DisplayAlert("努力值无效", $"{StatNames[i]} EV 必须是 0-{evMax}。", "好");
					return false;
				}
			}
			if (_pk.Format > 2 && evs.Sum() > 510)
			{
				await DisplayAlert("努力值超限", $"EV 总和 {evs.Sum()} 超过 510。", "好");
				return false;
			}

			var moves = new ushort[4];
			for (int i = 0; i < 4; i++)
			{
				var parsed = Names.ParseMove(_moves[i].Text ?? "");
				if (parsed is null)
				{
					await DisplayAlert("招式无法识别", $"「{_moves[i].Text}」不是已知的招式名或 ID。", "好");
					return false;
				}
				moves[i] = parsed.Value;
			}

			// Nickname: empty restores the species name (CommonEdits handles
			// trash bytes / not-nicknamed flags per generation)
			var nick = (_nickname.Text ?? "").Trim();
			if (nick.Length > _pk.MaxStringLengthNickname)
				nick = nick[.._pk.MaxStringLengthNickname];
			_pk.SetNickname(nick);

			_pk.CurrentLevel = (byte)level;
			var nature = (Nature)Math.Clamp(_nature.SelectedIndex, 0, 24);
			if (_pk.Format >= 8)
			{
				_pk.Nature = nature;
				_pk.StatAlignment = (Nature)Math.Clamp(_statAlignment.SelectedIndex, 0, 24);
			}
			else
			{
				// Handles PID-derived nature in Gen3/4
				_pk.SetNature(nature);
			}

			int abilityChoice = _ability.SelectedIndex >= 0 && _ability.SelectedIndex < _abilityOptions.Count
				? _abilityOptions[_ability.SelectedIndex]
				: -1;
			if (abilityChoice >= 0 && abilityChoice != _pk.Ability)
				_pk.SetAbility(abilityChoice); // fixes AbilityNumber / PID quirks

			_pk.IV_HP = ivs[0]; _pk.IV_ATK = ivs[1]; _pk.IV_DEF = ivs[2];
			_pk.IV_SPA = ivs[3]; _pk.IV_SPD = ivs[4]; _pk.IV_SPE = ivs[5];
			_pk.EV_HP = evs[0]; _pk.EV_ATK = evs[1]; _pk.EV_DEF = evs[2];
			_pk.EV_SPA = evs[3]; _pk.EV_SPD = evs[4]; _pk.EV_SPE = evs[5];

			_pk.Move1 = moves[0]; _pk.Move2 = moves[1]; _pk.Move3 = moves[2]; _pk.Move4 = moves[3];
			_pk.HealPP();
			_pk.ResetPartyStats();
			_pk.RefreshChecksum();
			return true;
		}
		catch (Exception ex)
		{
			await DisplayAlert("应用修改失败", ex.Message, "好");
			return false;
		}
	}

	private void ShowLegality()
	{
		try
		{
			var sav = SaveSession.Save;
			var origin = _slot.IsParty ? StorageSlotType.Party : StorageSlotType.Box;
			var la = sav is null
				? new LegalityAnalysis(_pk, origin)
				: new LegalityAnalysis(_pk, sav.Personal, origin);
			_legality.Text = la.Valid
				? "合法性：✓ 通过"
				: $"合法性：✗ 未通过（{la.Results.Count(r => !r.Valid)} 项问题，详细原因请在 PC 版 PKHeX 查看）";
			_legality.TextColor = la.Valid ? Color.FromArgb("#4ADE80") : Color.FromArgb("#F87171");
		}
		catch (Exception ex)
		{
			_legality.Text = $"合法性检查失败：{ex.Message}";
		}
	}
}
